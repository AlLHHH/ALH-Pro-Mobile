using System;
using System.IO;
namespace ALHProMobile.Services;

internal static class AudioPolicy
{
    internal const string Aac = "audio/mp4a-latm";
    static readonly int[] Rates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };

    internal static bool CanCopy(string mime, bool hasConfig, bool adts) =>
        mime.Equals(Aac, StringComparison.OrdinalIgnoreCase) && hasConfig && !adts;

    // The MP4 muxer otherwise repeats the preceding packet duration.
    // Only shorten a partial packet at the picture boundary. Never lengthen
    // a short source track or infer a frame duration from a discontinuity.
    internal static bool EndsInsidePacket(long previous, long last, long end) =>
        previous >= 0 && last > previous && last - previous <= 150000 &&
        end > last && end - last < last - previous && end - last >= 250;

    internal static byte[] AacConfig(int rate, int channels)
    {
        int index = Array.IndexOf(Rates, rate);
        if (index < 0) throw new IOException($"暂不支持将 {rate} Hz 音频转成 AAC");
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));
        int asc = (2 << 11) | (index << 7) | (channels << 3);
        return new byte[] { (byte)(asc >> 8), (byte)asc };
    }

    internal static void Downmix(byte[] buffer, int frames, int channels, int target)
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
        for (int i = 0; i < frames; i++)
        {
            int at = i * channels;
            double l = pcm[at], r = pcm[at + 1], weight = 1;
            for (int c = 2; c < channels; c++)
            {
                if (channels >= 6 && c == 3) continue; // LFE
                double sample = pcm[at + c] * .707;
                if (c == 2 && channels != 4) { l += sample; r += sample; weight += .707; }
                else if ((c & 1) == 0) { l += sample; weight += .707; }
                else r += sample;
            }
            pcm[2 * i] = (short)Math.Clamp(l / weight, short.MinValue, short.MaxValue);
            pcm[2 * i + 1] = (short)Math.Clamp(r / weight, short.MinValue, short.MaxValue);
        }
    }
}
