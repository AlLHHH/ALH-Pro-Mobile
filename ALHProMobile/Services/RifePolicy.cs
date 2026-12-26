#nullable enable
using System;

namespace ALHProMobile.Services;

internal enum RifeBackend { Half, Full, Cpu }

// One token per immutable pair, even when the video pool recycles both bitmaps.
// No image references are retained by the scratch-buffer cache.
internal sealed class RifeInputPair
{
    internal readonly object? Left, Right;
    internal bool? Identical;

    internal RifeInputPair(object? left = null, object? right = null, bool? identical = null)
    {
        Left = left;
        Right = right;
        Identical = identical;
    }
}

internal readonly record struct RifeInputStamp(RifeInputPair? Pair, int W, int H, int PaddedW, int PaddedH)
{
    internal bool CanReuse(RifeInputStamp requested) => Pair != null && this == requested;

    internal bool CanAdvance(RifeInputStamp next) =>
        Pair?.Right != null && ReferenceEquals(Pair.Right, next.Pair?.Left) &&
        W == next.W && H == next.H && PaddedW == next.PaddedW && PaddedH == next.PaddedH;
}

internal static class RifePolicy
{
    // Some phones expose identical frequencies for every cluster. Reserve
    // system headroom only for sustained large jobs where the native topology
    // contradicts the total-core estimate. Never raise a smaller budget.
    internal static int Threads(int requested, int nativeBig, int gear, long pixels)
    {
        if (gear >= 3 || pixels < 1_000_000 || nativeBig <= 0 || nativeBig >= requested)
            return requested;
        return Math.Min(requested, Math.Max(2, nativeBig + (gear == 1 ? 1 : 2)));
    }

    internal static string ProbeKey(int threads, int side) => $"|threads={threads}|side={side}";

    // Large half-flow jobs need a more representative CPU/GPU comparison.
    // Both validation networks can coexist, so keep the small probe on tight RAM.
    internal static int BenchmarkSide(bool halfFlow, long pixels, long? available) =>
        !halfFlow ? 320 :
        pixels >= 1_300_000 && available >= (1792L << 20) && Environment.Is64BitProcess ? 896 : 640;

    // Half-res-flow + full-res-original-warp target: keep up to 2.1 MP / long side 1920 at full
    // resolution (flow estimator runs at 1/2 inside the .param). Larger sources are pre-scaled
    // preserving aspect ratio instead of the legacy 960x540-style whole-image shrink.
    internal const long HalfResFlowMaxPixels = 2_100_000;

    internal const int HalfResFlowMaxSide = 1920;

    // Avoid a periodic loss of detail between source and interpolated frames.
    // Standard retains full-resolution flow on small inputs. In Fast mode keep
    // the original reduced flow budget and warp a higher resolution image.
    internal static bool PreferDetail(int w, int h, int quality, long? available)
    {
        if (quality is not (0 or 1) || !Environment.Is64BitProcess || w <= 0 || h <= 0) return false;
        var normal = Plan(w, h, quality);
        if (normal.W == w && normal.H == h) return false;
        var flow = DetailPlan(w, h, quality);
        long allowance = checked((long)w * h * 12 + (32L << 20));
        return flow.W >= normal.W && flow.H >= normal.H &&
            (flow.W > normal.W || flow.H > normal.H) &&
            (quality != 1 || flow.Budget <= normal.Budget) &&
            (available.HasValue ? flow.Budget + allowance <= available.Value : flow.Budget <= normal.Budget);
    }

    // A fast graph estimates flow at half the warp resolution. Bounding both
    // axes to twice the old fast input also bounds its padded feature maps.
    // Explicit half-flow configurations keep their existing independent plan.
    internal static (int W, int H, long Budget) DetailPlan(int width, int height, int quality)
    {
        var flow = Plan(width, height, quality, true);
        if (quality != 1) return flow;
        var fast = Plan(width, height, quality);
        if (flow.W <= 2 * fast.W && flow.H <= 2 * fast.H) return flow;
        double ratio = Math.Min(2d * fast.W / width, 2d * fast.H / height);
        int w = Math.Min(flow.W, Math.Max(32, (int)(width * ratio) & ~1));
        int h = Math.Min(flow.H, Math.Max(32, (int)(height * ratio) & ~1));
        return WarpBudget(width, height, w, h);
    }

    internal static (int W, int H) TimestepSize(int w, int h, bool halfResFlow) =>
        halfResFlow ? (w / 2, h / 2) : (w, h);

    internal static bool ReleaseAfterJob(long budget) => budget >= (768L << 20);

    internal static RifeBackend Next(RifeBackend backend) => backend switch
    {
        RifeBackend.Half => RifeBackend.Full,
        RifeBackend.Full => RifeBackend.Cpu,
        _ => throw new InvalidOperationException("CPU 已是最后一个补帧后端")
    };

    // Budget the larger alignment even when the initial call uses 32.
    internal static (int W, int H, long Budget) Plan(int width, int height, int quality)
    {
        if (width < 1 || height < 1 || width > 16384 || height > 16384)
            throw new InvalidOperationException("RIFE 源尺寸无效或过大");
        long pixels = (long)width * height;
        // A 1920×1088 RIFE 4.13 CPU run reached 3,014,124 KiB RSS on the 4 GiB AVD.
        // Limit even the "standard" preset and allow room for a full precision retry.
        long limit = !Environment.Is64BitProcess ? 196_608 : quality == 1 ? 320_000 : 600_000;
        int divisor = quality == 1 || pixels > 2_200_000 ? 2 : 1;
        int w = width, h = height;
        if (divisor > 1 || Padded() > limit || Math.Max(w, h) > 2048)
        {
            divisor = Math.Max(2, divisor);
            do
            {
                w = Math.Max(32, (width / divisor) & ~1);
                h = Math.Max(32, (height / divisor) & ~1);
                divisor++;
            } while (Padded() > limit || Math.Max(w, h) > 2048);
        }
        // Source window, conversion and codec buffers, both inputs, output,
        // ncnn feature maps and Vulkan staging. Estimate, not a device guarantee.
        return (w, h, checked(pixels * 32 + Padded() * 2048 + (96L << 20)));

        long Padded() => (long)((w + 63) & ~63) * ((h + 63) & ~63);

    }

    /// <summary>
    /// halfResFlow=false 时与旧 Plan 完全一致（零回归）；
    /// halfResFlow=true 时保留/预缩到全分辨率原图 Warp 目标（上限 2.1 MP / 长边 1920），
    /// 卷积工作区按半分辨率（1/4 面积）估算内存预算。
    /// </summary>
    internal static (int W, int H, long Budget) Plan(int width, int height, int quality, bool halfResFlow)
    {
        if (!halfResFlow)
            return Plan(width, height, quality);
        if (width < 1 || height < 1 || width > 16384 || height > 16384)
            throw new InvalidOperationException("RIFE 源尺寸无效或过大");
        long pixels = (long)width * height;
        long maxPixels = !Environment.Is64BitProcess ? 196_608 : HalfResFlowMaxPixels;
        int w = width, h = height;
        if ((long)w * h > maxPixels || Math.Max(w, h) > HalfResFlowMaxSide)
        {
            double scale = Math.Sqrt((double)maxPixels / (double)pixels);
            double sideScale = (double)HalfResFlowMaxSide / (double)Math.Max(width, height);
            if (sideScale < scale)
                scale = sideScale;
            w = Math.Max(32, (int)Math.Floor(width * scale) & ~1);
            h = Math.Max(32, (int)Math.Floor(height * scale) & ~1);
            while (((long)w * h > maxPixels || Math.Max(w, h) > HalfResFlowMaxSide) && !(w == 32 && h == 32))
            {
                w = Math.Max(32, (w - 2) & ~1);
                h = Math.Max(32, (h - 2) & ~1);
            }
        }
        return WarpBudget(width, height, w, h);
    }

    private static (int W, int H, long Budget) WarpBudget(int width, int height, int w, int h)
    {
        long pixels = (long)width * height;
        long paddedFull = (long)((w + 63) & ~63) * ((h + 63) & ~63);
        long budget = checked(pixels * 32 + (paddedFull / 4) * 2048 + (96L << 20));
        return (w, h, budget);
    }
}
