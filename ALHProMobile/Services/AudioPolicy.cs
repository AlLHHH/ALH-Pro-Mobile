using System;
using System.IO;
namespace ALHProMobile.Services;

internal static class AudioPolicy
{
    internal const string Aac = "audio/mp4a-latm";
    internal const string SoftwareAac = "c2.android.aac.encoder";
    internal const int AacFrames = 1024;
    static readonly int[] Rates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };

    internal static bool CanCopy(string mime, bool hasConfig, bool adts) =>
        mime.Equals(Aac, StringComparison.OrdinalIgnoreCase) && hasConfig && !adts;

    // 仅格式化诊断标签，保留原始名称用于判断编码器延迟。
    internal static string SafeCodecLabel(string? codec) =>
        string.IsNullOrWhiteSpace(codec) ? "unknown" : codec.Replace('.', '-');

    internal static bool IsRawPcmMime(string? mime) =>
        string.Equals(mime, "audio/raw", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mime, "audio/pcm", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mime, "audio/x-pcm", StringComparison.OrdinalIgnoreCase);

    // MOV 提取器可能把 24 位报成 16 位。未确认所选原始轨时，不用这个报告值猜测布局。
    internal static bool CanDecodeRawPcmFallback(string? mime, int? bits, int? encoding, int? bigEndian, bool iso) =>
        !IsRawPcmMime(mime) || (!iso && bits is null or 16 && encoding is null or 2 && bigEndian is null or 0);

    // The Android C2 LC encoder returns only complete packets at EOS and
    // starts the first packet at the input PTS, including two priming packets.
    // Do not assume the same delay for a vendor codec.
    internal static int DelayFrames(string codec, int? reported) =>
        reported is >= 0 and <= 8192 ? reported.Value :
        codec == SoftwareAac ? 2 * AacFrames : 0;

    internal static int FlushFrames(long frames, int delay)
    {
        if (frames <= 0) return 0;
        int remainder = (int)((frames % AacFrames + delay) % AacFrames);
        return delay + (AacFrames - remainder) % AacFrames;
    }

    internal static long AacTime(long frame, int rate) =>
        checked(frame * 1000000 + Math.Sign(frame) * (rate / 2)) / rate;

    internal static bool CanWritePreroll(long pts, int rate, bool editList) =>
        pts >= 0 || (editList && rate > 0 && pts >= -AacTime(8192, rate));

    // Keep a single video origin. Never promote duplicate or out-of-order
    // preroll into audible samples while enforcing monotonic mux timestamps.
    internal static long? CopyPacketTime(long sourceUs, long originUs, long? lastUs, out bool adjusted)
    {
        long pts = checked(sourceUs - originUs);
        adjusted = false;
        if (lastUs is not long previous || pts > previous) return pts;
        if (pts < 0) return null;
        adjusted = true;
        return checked(previous + 1);
    }

    // The MP4 muxer otherwise repeats the preceding packet duration.
    // Only shorten a partial packet at the picture boundary. Never lengthen
    // a short source track or infer a frame duration from a discontinuity.
    internal static bool EndsInsidePacket(long previous, long last, long end) =>
        previous >= 0 && last > previous && last - previous <= 150000 &&
        end > last && end - last < last - previous && end - last >= 250;

    // An encoded LC access unit has a known length, even for a one-sample
    // tail. Do not apply the heuristic for copied packets to this case.
    internal static bool PartialEncodedPacket(long last, long end, int rate) =>
        last >= 0 && end > last && rate > 0 && end - last < AacTime(AacFrames, rate) - 1;

    internal static byte[] AacConfig(int rate, int channels)
    {
        int index = Array.IndexOf(Rates, rate);
        if (index < 0) throw new IOException($"暂不支持将 {rate} Hz 音频转成 AAC");
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));
        int asc = (2 << 11) | (index << 7) | (channels << 3);
        return new byte[] { (byte)(asc >> 8), (byte)asc };
    }

    // Core Audio label numbers. The first 18 bitmap positions also match
    // Android output speaker positions after removing its two reserved bits.
    internal static int[]? ChannelBitmap(uint bits, int channels)
    {
        if (bits == 0 || System.Numerics.BitOperations.PopCount(bits) != channels) return null;
        var labels = new int[channels];
        for (int i = 0; i < channels; i++, bits &= bits - 1)
        {
            int bit = System.Numerics.BitOperations.TrailingZeroCount(bits);
            labels[i] = bit < 18 ? bit + 1 : 0;
        }
        return labels;
    }

    internal static int[]? AndroidChannelLabels(int mask, int channels) =>
        mask > 0 && (mask & 3) == 0 ? ChannelBitmap((uint)mask >> 2, channels) : null;

    internal static void Downmix(byte[] buffer, int frames, int channels, int target, int[]? labels = null)
    {
        var pcm = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(buffer.AsSpan());
        if (target == 1)
        {
            for (int i = 0; i < frames; i++)
            {
                int sum = 0;
                for (int c = 0; c < channels; c++) sum += pcm[i * channels + c];
                pcm[i] = (short)(sum / channels);
            }
            return;
        }
        if (labels != null && labels.Length == channels && channels <= 32)
        {
            Span<double> left = stackalloc double[channels], right = stackalloc double[channels];
            double leftSum = 0, rightSum = 0;
            for (int c = 0; c < channels; c++)
            {
                // Unknown positions retain their signal in both channels.
                (double l, double r) = labels[c] switch
                {
                    1 => (1d, 0d), 2 => (0d, 1d),
                    4 or 37 => (0d, 0d), // LFE, LFE2
                    5 or 7 or 10 or 13 or 16 or 33 or 35 => (.707, 0d),
                    6 or 8 or 11 or 15 or 18 or 34 or 36 => (0d, .707),
                    _ => (.707, .707)
                };
                leftSum += left[c] = l;
                rightSum += right[c] = r;
            }
            for (int i = 0; i < frames; i++)
            {
                double l = 0, r = 0;
                for (int c = 0; c < channels; c++)
                {
                    short sample = pcm[i * channels + c];
                    l += sample * left[c];
                    r += sample * right[c];
                }
                pcm[2 * i] = (short)Math.Clamp(l / Math.Max(1, leftSum), short.MinValue, short.MaxValue);
                pcm[2 * i + 1] = (short)Math.Clamp(r / Math.Max(1, rightSum), short.MinValue, short.MaxValue);
            }
            return;
        }
        // 没有布局声明时沿用常见交错顺序。4.0 没有中置，5.0 没有 LFE。
        int pairStart = channels == 4 ? 2 : channels == 5 ? 3 : 4;
        bool rearCenter = channels > pairStart && ((channels - pairStart) & 1) != 0;
        for (int i = 0; i < frames; i++)
        {
            int at = i * channels;
            double l = pcm[at], r = pcm[at + 1], wl = 1, wr = 1;
            for (int c = 2; c < channels; c++)
            {
                // 未声明布局的第 4 路也可能是对白，只对疑似低频通道降权。
                bool possibleLfe = channels >= 6 && c == 3;
                double weight = possibleLfe ? .3535 : .707;
                double sample = pcm[at + c] * weight;
                if (possibleLfe || (c == 2 && channels != 4) || (rearCenter && c == channels - 1))
                { l += sample; r += sample; wl += weight; wr += weight; }
                else if (((c - pairStart) & 1) == 0) { l += sample; wl += .707; }
                else { r += sample; wr += .707; }
            }
            pcm[2 * i] = (short)Math.Clamp(l / wl, short.MinValue, short.MaxValue);
            pcm[2 * i + 1] = (short)Math.Clamp(r / wr, short.MinValue, short.MaxValue);
        }
    }
}
