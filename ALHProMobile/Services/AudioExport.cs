using Android.Media;
using Java.Nio;
using System;
using System.IO;
using System.Threading;

namespace ALHProMobile.Services;

// Android's MP4 muxer does not accept every codec understood by MediaExtractor.
// Use AAC-LC for non-AAC tracks. At most one decoded buffer is held at a time.
internal static class AudioExport
{
    const string Aac = AudioPolicy.Aac;
    const MediaCodecBufferFlags End = MediaCodecBufferFlags.EndOfStream;
    const MediaCodecBufferFlags Config = MediaCodecBufferFlags.CodecConfig;
    internal static int AddTrack(MediaMuxer mux, MediaFormat source, out bool transcode, out string note)
    {
        string mime = source.GetString("mime") ?? "";
        int rate = source.GetInteger("sample-rate");
        int channels = source.GetInteger("channel-count");
        if (rate <= 0 || channels is < 1 or > 32) throw new IOException("无效的音频采样率或声道数");
        transcode = !AudioPolicy.CanCopy(mime, source.ContainsKey("csd-0"),
            source.ContainsKey("is-adts") && source.GetInteger("is-adts") != 0);
        if (!transcode)
        {
            note = $"直通 AAC {rate}Hz {channels}声道";
            return mux.AddTrack(source);
        }
        int target = Math.Min(2, channels);
        using var format = MediaFormat.CreateAudioFormat(Aac, rate, target);
        // AudioSpecificConfig for the AAC-LC stream, needed before the video muxer starts.
        using var config = ByteBuffer.Wrap(AudioPolicy.AacConfig(rate, target));
        format.SetByteBuffer("csd-0", config);
        note = $"{mime} 转 AAC {rate}Hz {target}声道";
        return mux.AddTrack(format);
    }

    internal static void FinishTrack(MediaMuxer mux, int track, long previous, long last, long durationUs)
    {
        if (!AudioPolicy.EndsInsidePacket(previous, last, durationUs)) return;
        using var eos = new MediaCodec.BufferInfo();
        using var empty = ByteBuffer.AllocateDirect(1);
        eos.Set(0, 0, durationUs, End);
        mux.WriteSampleData(track, empty, eos);
    }

    internal static int Convert(MediaMuxer mux, int track, MediaExtractor source, int sourceTrack,
        long startUs, long durationUs, CancellationToken token)
    {
        using var input = source.GetTrackFormat(sourceTrack);
        string mime = input.GetString("mime")!;
        int rate = input.GetInteger("sample-rate"), channels = input.GetInteger("channel-count");
        int target = Math.Min(2, channels);
        using var output = MediaFormat.CreateAudioFormat(Aac, rate, target);
        output.SetInteger("aac-profile", 2);
        output.SetInteger("bitrate", Math.Min(target * 96000, rate * target * 3));
        using var decoder = MediaCodec.CreateDecoderByType(mime) ?? throw new IOException($"没有可用的 {mime} 音频解码器");
        using var encoder = MediaCodec.CreateEncoderByType(Aac) ?? throw new IOException("没有可用的 AAC 编码器");
        using var decoded = new MediaCodec.BufferInfo();
        using var encoded = new MediaCodec.BufferInfo();
        long previous = -1, last = -1, next = 0;
        int written = 0;
        long deadline = Environment.TickCount64 + 15000;
        void Progress() => deadline = Environment.TickCount64 + 15000;
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (JobPause.Paused)
            {
                JobPause.Wait(token);
                Progress();
            }
            if (Environment.TickCount64 > deadline) throw new TimeoutException("音频转码超时");
        }
        bool Drain(long wait)
        {
            Check();
            int index = encoder.DequeueOutputBuffer(encoded, wait);
            if (index < 0) return false;
            try
            {
                Progress();
                if (encoded.Size > 0 && (encoded.Flags & Config) == 0)
                {
                    long pts = Math.Max(last + 1, encoded.PresentationTimeUs);
                    if (pts < durationUs)
                    {
                        using var data = encoder.GetOutputBuffer(index) ?? throw new IOException("缺少 AAC 数据");
                        encoded.Set(encoded.Offset, encoded.Size, pts, encoded.Flags);
                        mux.WriteSampleData(track, data, encoded);
                        previous = last;
                        last = pts;
                        written++;
                        JobMetrics.Audio();
                    }
                }
                return (encoded.Flags & End) != 0;
            }
            finally { encoder.ReleaseOutputBuffer(index, false); }
        }
        int GetInput()
        {
            while (true)
            {
                Check();
                int index = encoder.DequeueInputBuffer(1000);
                if (index >= 0) return index;
                if (Drain(1000)) throw new IOException("AAC 编码器提前结束");
            }
        }
        byte[] scratch = Array.Empty<byte>();
        void Feed(ByteBuffer data, int size, long pts)
        {
            int frameBytes = channels * 2;
            if (size % frameBytes != 0 || size > 8 * 1024 * 1024) throw new IOException("音频解码数据不完整");
            if (scratch.Length < size) scratch = new byte[size];
            data.Get(scratch, 0, size);
            int frames = size / frameBytes;
            if (channels > target) AudioPolicy.Downmix(scratch, frames, channels, target);
            int skip = (int)Math.Min(frames, Math.Max(0L, -pts) * rate / 1000000);
            for (int offset = skip; offset < frames;)
            {
                long time = Math.Max(next, pts + (long)offset * 1000000 / rate);
                if (time >= durationUs) break;
                int index = GetInput();
                using var dst = encoder.GetInputBuffer(index) ?? throw new IOException("缺少 AAC 输入缓冲");
                dst.Clear();
                int n = Math.Min(frames - offset, dst.Remaining() / (target * 2));
                if (n <= 0) throw new IOException("AAC 输入缓冲不足");
                dst.Put(scratch, offset * target * 2, n * target * 2);
                encoder.QueueInputBuffer(index, 0, n * target * 2, time, MediaCodecBufferFlags.None);
                next = time + (long)n * 1000000 / rate;
                offset += n;
                Progress();
                Drain(0);
            }
        }

        try
        {
            source.SelectTrack(sourceTrack);
            try { source.SeekTo(0, MediaExtractorSeekTo.PreviousSync); } catch { }
            decoder.Configure(input, null, null, MediaCodecConfigFlags.None);
            encoder.Configure(output, null, null, MediaCodecConfigFlags.Encode);
            decoder.Start();
            encoder.Start();
            bool sent = false, done = false;
            while (!done)
            {
                Check();
                if (!sent)
                {
                    int idx = decoder.DequeueInputBuffer(1000);
                    if (idx >= 0)
                    {
                        using var dst = decoder.GetInputBuffer(idx) ?? throw new IOException("缺少音频输入缓冲");
                        dst.Clear();
                        long stamp = source.SampleTime;
                        int size = source.SampleTrackIndex < 0 || stamp - startUs >= durationUs ? -1 : source.ReadSampleData(dst, 0);
                        sent = size < 0;
                        decoder.QueueInputBuffer(idx, 0, Math.Max(0, size), sent ? 0 : stamp, sent ? End : MediaCodecBufferFlags.None);
                        if (!sent) source.Advance();
                        Progress();
                    }
                }
                int index = decoder.DequeueOutputBuffer(decoded, sent ? 10000 : 1000);
                if (index == (int)MediaCodecInfoState.OutputFormatChanged)
                {
                    using var pcm = decoder.OutputFormat;
                    channels = pcm.GetInteger("channel-count");
                    if (channels < target || channels > 32 || pcm.GetInteger("sample-rate") != rate ||
                        (pcm.ContainsKey("pcm-encoding") && pcm.GetInteger("pcm-encoding") != 2))
                        throw new IOException("设备返回了不支持的 PCM 音频格式");
                }
                if (index < 0) continue;
                try
                {
                    done = (decoded.Flags & End) != 0;
                    if (decoded.Size > 0 && (decoded.Flags & Config) == 0)
                    {
                        using var data = decoder.GetOutputBuffer(index) ?? throw new IOException("音频解码失败");
                        data.Position(decoded.Offset);
                        Feed(data, decoded.Size, decoded.PresentationTimeUs - startUs);
                    }
                    Progress();
                }
                finally { decoder.ReleaseOutputBuffer(index, false); }
            }
            encoder.QueueInputBuffer(GetInput(), 0, 0, next, End);
            while (!Drain(10000)) { }
            FinishTrack(mux, track, previous, last, durationUs);
            return written;
        }
        finally
        {
            try { decoder.Stop(); } catch { }
            try { encoder.Stop(); } catch { }
            try { decoder.Release(); } catch { }
            try { encoder.Release(); } catch { }
        }
    }
}
