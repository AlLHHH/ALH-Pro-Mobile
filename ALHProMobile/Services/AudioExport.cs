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
    // Android 14's MP4 writer records negative packet times in an edit list.
    // Older muxers can reject negative timestamps.
    internal static bool CanTrimPreroll => OperatingSystem.IsAndroidVersionAtLeast(34);
    internal static int AddTrack(MediaMuxer mux, MediaFormat? source, MovPcmTrack? mov, bool isIso, out bool transcode, out string note)
    {
        string mime = mov?.Description ?? source!.GetString("mime") ?? "";
        int rate = mov?.AacRate ?? source!.GetInteger("sample-rate");
        int channels = mov?.Channels ?? source!.GetInteger("channel-count");
        if (rate <= 0 || channels is < 1 or > 32) throw new IOException("无效的音频采样率或声道数");
        transcode = mov != null || !AudioPolicy.CanCopy(mime, source!.ContainsKey("csd-0"),
            source.ContainsKey("is-adts") && source.GetInteger("is-adts") != 0);
        if (!transcode)
        {
            note = $"直通 AAC {rate}Hz {channels}声道";
            return mux.AddTrack(source!);
        }
        if (mov == null && AudioPolicy.IsRawPcmMime(mime))
        {
            int? Optional(string key) => source!.ContainsKey(key) ? source.GetInteger(key) : null;
            if (!AudioPolicy.CanDecodeRawPcmFallback(mime, Optional("bits-per-sample"),
                Optional("pcm-encoding"), Optional("pcm-big-endian"), isIso))
                throw new IOException("无法确认原片 PCM 位深或字节顺序，已停止导出以免产生杂音。");
        }
        int target = Math.Min(2, channels);
        using var format = MediaFormat.CreateAudioFormat(Aac, rate, target);
        // AudioSpecificConfig for the AAC-LC stream, needed before the video muxer starts.
        using var config = ByteBuffer.Wrap(AudioPolicy.AacConfig(rate, target));
        format.SetByteBuffer("csd-0", config);
        note = $"{mime} 转 AAC {rate}Hz {target}声道";
        return mux.AddTrack(format);
    }

    internal static void FinishTrack(MediaMuxer mux, int track, long previous, long last, long durationUs, int encodedRate = 0)
    {
        bool trim = encodedRate > 0 ? AudioPolicy.PartialEncodedPacket(last, durationUs, encodedRate)
                                    : AudioPolicy.EndsInsidePacket(previous, last, durationUs);
        if (!trim) return;
        using var eos = new MediaCodec.BufferInfo();
        using var empty = ByteBuffer.AllocateDirect(1);
        eos.Set(0, 0, durationUs, End);
        mux.WriteSampleData(track, empty, eos);
    }

    // Own each codec as soon as creation succeeds. Creating the other codec
    // or allocating a BufferInfo can still fail before Configure.
    private sealed class CodecOwner(MediaCodec codec) : IDisposable
    {
        internal MediaCodec Value { get; } = codec;
        public void Dispose()
        {
            try { Value.Stop(); } catch { }
            try { Value.Release(); } catch { }
            finally { Value.Dispose(); }
        }
    }

    static CodecOwner StartEncoder(MediaFormat format)
    {
        CodecOwner Start(MediaCodec? codec)
        {
            var owner = new CodecOwner(codec ?? throw new IOException("没有可用的 AAC 编码器"));
            try
            {
                owner.Value.Configure(format, null, null, MediaCodecConfigFlags.Encode);
                owner.Value.Start();
                return owner;
            }
            catch { owner.Dispose(); throw; }
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            try { return Start(MediaCodec.CreateByCodecName(AudioPolicy.SoftwareAac)); }
            catch (Exception ex) when (ex is Java.Lang.Throwable or IOException)
            {
                AppDebug.LogD("系统软件 AAC 编码器不可用，尝试设备默认编码器");
            }
        }
        return Start(MediaCodec.CreateEncoderByType(Aac));
    }

    internal static int Convert(MediaMuxer mux, int track, MediaExtractor source, int sourceTrack,
        long startUs, long durationUs, CancellationToken token, MovPcmTrack? mov)
    {
        using var input = mov == null ? source.GetTrackFormat(sourceTrack) : null;
        int rate = mov?.AacRate ?? input!.GetInteger("sample-rate");
        int channels = mov?.Channels ?? input!.GetInteger("channel-count");
        int target = Math.Min(2, channels);
        int[]? labels = mov?.ChannelLabels;
        using var output = MediaFormat.CreateAudioFormat(Aac, rate, target);
        output.SetInteger("aac-profile", 2);
        output.SetInteger("bitrate", Math.Min(target * 96000, rate * target * 3));
        using var encoderOwner = StartEncoder(output);
        var encoder = encoderOwner.Value;
        string codec = encoder.Name ?? "";
        int delay = AudioPolicy.DelayFrames(codec, null);
        using var encoded = new MediaCodec.BufferInfo();
        long previous = -1, last = -1, next = 0, firstInput = -1, submitted = 0, packet = 0;
        long endUs = durationUs, shiftUs = 0;
        bool editList = CanTrimPreroll;
        int written = 0;
        long deadline = Android.OS.SystemClock.UptimeMillis() + 15000;
        void Progress() => deadline = Android.OS.SystemClock.UptimeMillis() + 15000;
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (JobPause.Paused)
            {
                JobPause.Wait(token);
                Progress();
            }
            if (Android.OS.SystemClock.UptimeMillis() > deadline) throw new TimeoutException("音频转码超时");
        }
        bool Drain(long wait)
        {
            Check();
            int index = encoder.DequeueOutputBuffer(encoded, wait);
            if (index == (int)MediaCodecInfoState.OutputFormatChanged)
            {
                using var actual = encoder.OutputFormat;
                if (actual.GetInteger("channel-count") != target || actual.GetInteger("sample-rate") != rate)
                    throw new IOException("设备更改了 AAC 采样率或声道数，已停止导出。");
                if (actual.ContainsKey("encoder-delay") && packet == 0)
                    delay = AudioPolicy.DelayFrames(codec, actual.GetInteger("encoder-delay"));
            }
            if (index < 0) return false;
            try
            {
                if (encoded.Size > 0 && (encoded.Flags & Config) == 0)
                {
                    Progress();
                    if (packet == 0 && encoded.PresentationTimeUs >= firstInput - 2)
                        shiftUs = AudioPolicy.AacTime(delay, rate);
                    // MOV PCM is contiguous. Derive its PTS from sample counts
                    // so that small input chunks cannot cause AAC packet jitter.
                    long pts = mov != null && codec == AudioPolicy.SoftwareAac
                        ? checked(firstInput + AudioPolicy.AacTime(packet * AudioPolicy.AacFrames - delay, rate))
                        : checked(encoded.PresentationTimeUs - shiftUs);
                    packet++;
                    if (pts is >= -2 and <= 2) pts = 0;
                    if (written != 0) pts = Math.Max(last + 1, pts);
                    if (pts < endUs && AudioPolicy.CanWritePreroll(pts, rate, editList))
                    {
                        using var data = encoder.GetOutputBuffer(index) ?? throw new IOException("缺少 AAC 数据");
                        encoded.Set(encoded.Offset, encoded.Size, pts, encoded.Flags);
                        try { mux.WriteSampleData(track, data, encoded); }
                        catch (Java.Lang.IllegalArgumentException) when (pts < 0 && written == 0)
                        {
                            editList = false;
                            return false;
                        }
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
        void Feed(byte[] scratch, int frames, long sourceUs)
        {
            Check();
            long pts = checked(sourceUs - startUs);
            // Exclude every sample whose start is before video zero. Bound
            // timestamps before multiplying so malformed PTS cannot wrap.
            if (pts >= durationUs || pts <= -(frames * 1000000L + rate - 1) / rate) return;
            int skip = pts < 0 ? (int)((-pts * rate + 999999) / 1000000) : 0;
            if (channels > target) AudioPolicy.Downmix(scratch, frames, channels, target, labels);
            for (int offset = skip; offset < frames;)
            {
                long time = Math.Max(next, checked(pts + (long)offset * 1000000 / rate));
                if (time >= durationUs) break;
                int index = GetInput();
                using var dst = encoder.GetInputBuffer(index) ?? throw new IOException("缺少 AAC 输入缓冲");
                dst.Clear();
                int n = Math.Min(frames - offset, dst.Remaining() / (target * 2));
                long remainingUs = durationUs - time;
                if (remainingUs <= (long)n * 1000000 / rate)
                    n = (int)((remainingUs * rate + 999999) / 1000000);
                if (n <= 0) throw new IOException("AAC 输入缓冲不足");
                if (firstInput < 0) firstInput = time;
                dst.Put(scratch, offset * target * 2, n * target * 2);
                encoder.QueueInputBuffer(index, 0, n * target * 2, time, MediaCodecBufferFlags.None);
                submitted += n;
                next = time + Math.Min(remainingUs, (long)n * 1000000 / rate);
                offset += n;
                Progress();
                if (Drain(0)) throw new IOException("AAC 编码器提前结束");
            }
        }

        if (mov != null)
        {
            mov.DecodeForAac(Feed, token, startUs, durationUs);
        }
        else
        {
            string mime = input!.GetString("mime")!;
            using var decoderOwner = new CodecOwner(MediaCodec.CreateDecoderByType(mime) ??
                throw new IOException($"没有可用的 {mime} 音频解码器"));
            var decoder = decoderOwner.Value;
            using var decoded = new MediaCodec.BufferInfo();
            byte[] scratch = Array.Empty<byte>();
            source.SelectTrack(sourceTrack);
            try { source.SeekTo(0, MediaExtractorSeekTo.PreviousSync); } catch { }
            decoder.Configure(input, null, null, MediaCodecConfigFlags.None);
            decoder.Start();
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
                        int size = source.SampleTrackIndex < 0 || checked(stamp - startUs) >= durationUs ? -1 : source.ReadSampleData(dst, 0);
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
                    labels = channels > 2 && pcm.ContainsKey("channel-mask")
                        ? AudioPolicy.AndroidChannelLabels(pcm.GetInteger("channel-mask"), channels) : null;
                }
                if (index < 0) continue;
                try
                {
                    done = (decoded.Flags & End) != 0;
                    if (decoded.Size > 0 && (decoded.Flags & Config) == 0)
                    {
                        using var data = decoder.GetOutputBuffer(index) ?? throw new IOException("音频解码失败");
                        data.Position(decoded.Offset);
                        int size = decoded.Size, frameBytes = channels * 2;
                        if (size % frameBytes != 0 || size > data.Remaining() || size > 8 * 1024 * 1024)
                            throw new IOException("音频解码数据不完整");
                        if (scratch.Length < size) scratch = new byte[size];
                        data.Get(scratch, 0, size);
                        Feed(scratch, size / frameBytes, decoded.PresentationTimeUs);
                        Progress();
                    }
                }
                finally { decoder.ReleaseOutputBuffer(index, false); }
            }
        }
        if (submitted == 0) return 0;
        // Flush the delayed tail, including a partial final LC packet. Do not
        // lengthen short source tracks or publish the added silence.
        endUs = Math.Min(next, durationUs);
        int flush = AudioPolicy.FlushFrames(submitted, delay);
        byte[] zeros = new byte[AudioPolicy.AacFrames * target * 2];
        for (int sent = 0; sent < flush;)
        {
            int index = GetInput();
            using var dst = encoder.GetInputBuffer(index) ?? throw new IOException("缺少 AAC 输入缓冲");
            dst.Clear();
            int count = Math.Min(Math.Min(flush - sent, AudioPolicy.AacFrames), dst.Remaining() / (target * 2));
            if (count <= 0) throw new IOException("AAC 输入缓冲不足");
            dst.Put(zeros, 0, count * target * 2);
            encoder.QueueInputBuffer(index, 0, count * target * 2, next + AudioPolicy.AacTime(sent, rate), MediaCodecBufferFlags.None);
            sent += count;
            Progress();
            if (Drain(0)) throw new IOException("AAC 编码器提前结束");
        }
        encoder.QueueInputBuffer(GetInput(), 0, 0, next + AudioPolicy.AacTime(flush, rate), End);
        while (!Drain(10000)) { }
        if (last < 0) return 0;
        if (mov != null && codec == AudioPolicy.SoftwareAac && endUs - last > AudioPolicy.AacTime(AudioPolicy.AacFrames, rate) + 2)
            throw new IOException("AAC 编码器未完整输出原片声音。");
        FinishTrack(mux, track, previous, last, endUs, rate);
        AppDebug.LogD($"AAC {AudioPolicy.SafeCodecLabel(codec)} · 输入 {submitted} 帧，延迟 {delay} 帧，收尾 {flush} 帧");
        return written;
    }
}
