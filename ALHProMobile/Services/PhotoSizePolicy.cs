using System;

namespace ALHProMobile.Services;

internal readonly record struct PhotoSize(int Width, int Height, int InputW, int InputH, int W, int H, bool Limited)
{
    internal int DecodeSide => Math.Max(InputW, InputH);
    internal long InputPixels => (long)InputW * InputH;
}

internal static class PhotoSizePolicy
{
    // Raster output, not a GPU texture. Tall screenshots can be many times
    // longer than 4K without needing more storage than a normal photograph.
    internal const int MaxSide = 32768;
    internal const long MaxBytes = 384L << 20;
    internal static long Budget(long? usable, bool is64Bit, bool parallel = false)
    {
        long ceiling = is64Bit ? MaxBytes : 80L << 20;
        if (!usable.HasValue) return Math.Min(ceiling, 128L << 20);
        // Reserve model and tile workspaces. Allow for the original, alpha,
        // final, enhancement and encoding buffers, separately for each worker.
        long perWorker = Math.Max(0, usable.Value) / (parallel ? 2 : 1);
        return Math.Clamp((perWorker - (192L << 20)) / 5, 8L << 20, ceiling);
    }

    internal static PhotoSize Plan(int w, int h, double scale, long bytes, int side = MaxSide)
    {
        if (w < 1 || h < 1 || !double.IsFinite(scale) || scale < 1 || scale > 4 || bytes < 4)
            throw new ArgumentOutOfRangeException(nameof(w), "图片尺寸、倍率或可用内存无效");
        long pixels = Math.Min(bytes, MaxBytes) / 4;
        int longest = Math.Max(w, h);
        int limit = side <= 0 ? MaxSide : Math.Min(side, MaxSide);
        double ratio = Math.Min((double)limit / longest, Math.Sqrt(pixels / ((double)w * h)));
        (int W, int H) Fit(double requested)
        {
            double factor = Math.Min(requested, ratio);
            int x = Math.Max(1, (int)Math.Round(w * factor));
            int y = Math.Max(1, (int)Math.Round(h * factor));
            // Rounding both axes can push the result just over budget.
            if ((long)x * y > pixels)
            {
                x = Math.Max(1, (int)Math.Floor(w * factor));
                y = Math.Max(1, (int)Math.Floor(h * factor));
                if ((long)x * y > pixels)
                {
                    // An extremely thin side was rounded up to one pixel.
                    x = (int)Math.Min(x, pixels);
                    y = (int)Math.Min(y, pixels);
                }
            }
            return (x, y);
        }
        var input = Fit(1);
        var output = Fit(scale);
        return new(w, h, input.W, input.H, output.W, output.H,
            output.W != Math.Round(w * scale) || output.H != Math.Round(h * scale));
    }

    internal static int SampleSize(int width, int height, int maxSide)
    {
        if (maxSide < 1) throw new ArgumentOutOfRangeException(nameof(maxSide));
        int sample = 1;
        while (sample < 1 << 30 && Math.Max(width, height) > (long)sample * maxSide)
            sample *= 2;
        return sample;
    }
}
