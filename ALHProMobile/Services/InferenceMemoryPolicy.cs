using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

// All figures are working-set estimates, not guaranteed allocations.
internal static class InferenceMemoryPolicy
{
    internal const long MiB = 1L << 20;
    internal static long Usable(long available, long threshold, bool low, long total)
    {
        long reserve = Math.Clamp(total / 32, 96 * MiB, 256 * MiB);
        long maxThreshold = total > 0 ? Math.Clamp(total / 8, 256 * MiB, 640 * MiB) : 512 * MiB;
        long clampedThreshold = Math.Max(0, threshold);
        bool inflatedThreshold = clampedThreshold > maxThreshold;
        if (low && !inflatedThreshold) return 0;
        long effectiveThreshold = inflatedThreshold ? maxThreshold : clampedThreshold;
        long room = Math.Max(0, available - effectiveThreshold - reserve);
        // 部分厂商 ROM 将低内存阈值设得远高于常规安全线（如 6GB 机设为 1.25GB），
        // 触发伪 LowMemory 时按折半预算保守放行，既避免误杀常规任务又保留充足防 OOM 缓冲。
        return low ? room / 2 : room;
    }

    internal static bool TrimRequested(int level) => level is >= 5 and < 20 or >= 40;
    internal static bool Constrained(long? bytes, bool trim) => trim || !bytes.HasValue || bytes < 640 * MiB;
    internal static bool CanPipeline(long? bytes, bool trim, long estimate) =>
        !Constrained(bytes, trim) && bytes - 128 * MiB >= estimate;

    // Stored as input pixels, never as a UI index. Legacy and invalid values mean automatic.
    internal static int VideoTileSize(int size) => size is 128 or 256 or 384 or 512 ? size : 0;

    // A 4x pass materializes a 16x output tensor before the final composite.
    // Keep the tile small enough for the reference picture and the working set
    // of ncnn, including on a 4 GiB phone reporting ample free memory at startup.
    internal static int VideoTileCap(int cap, int nativeScale, long? available, long pixels, bool software, int requested = 0)
    {
        int ceiling = VideoTileSize(requested);
        if (ceiling != 0) cap = Math.Min(cap, ceiling);
        long free = (available ?? 0) - (software ? VideoUpscalePolicy.HevcReserve(pixels) : 0);
        int limit = nativeScale >= 4
            ? free >= 4L * 1024 * MiB ? 640 : free >= 3L * 1024 * MiB ? 512 :
              free >= 1536 * MiB ? 384 : free >= 768 * MiB ? 320 : 256
            : free >= 3L * 1024 * MiB ? 640 : free >= 1536 * MiB ? 512 : 384;
        return Math.Min(limit, cap);
    }

    // Pool only one repeating CPU shape. Do not enable on a 32-bit heap,
    // on an unknown budget, or while Android asks us to release memory.
    // The lower retention threshold avoids invalidating the pool on its own allocation.
    internal static bool UseCpuTilePool(long? available, long estimatedPeak, bool is64Bit, bool trim, bool active)
    {
        if (!is64Bit || trim || !available.HasValue) return false;
        long required = active ? Math.Max(1024 * MiB, estimatedPeak / 2 + 256 * MiB)
                               : Math.Max(1536 * MiB, estimatedPeak + 448 * MiB);
        return available.Value >= required;
    }

    // A device's advertised RAM does not imply that it is currently free.
    // Additional headroom covers codec/native buffers and other foreground apps.
    internal static bool OverlapSoftware(long? available, long peak, bool is64Bit, bool trim) =>
        is64Bit && !trim && available >= Math.Max(3072 * MiB, peak + 1536 * MiB);

    internal static bool DrainEncoder(long? available, bool trim, long pixels, bool software) =>
        trim || !available.HasValue || available < (software ? 1280 : 640) * MiB + 8 * pixels;

    // Larger native workspaces grow quadratically. Keep them well below the
    // single-tile sizes used on GPUs, and fall back early as the phone fills up.
    internal static int CpuPoolCap(long? available, long peak, bool reducedOutput = false, bool active = false) =>
        reducedOutput && (active ? available >= 1536 * MiB : available >= Math.Max(2560 * MiB, peak + 1536 * MiB)) ? 528 :
        (active ? available >= 1280 * MiB : available >= Math.Max(2048 * MiB, peak + 1024 * MiB)) ? 416 : 384;

    // Preserve tile count and full receptive-field borders. Spread the
    // remainder instead of running a large full tile and a narrow sliver.
    // Rows and columns are independent so 16:9 videos also reuse one core shape.
    internal static int BalancedExtent(int length, int cap, int border)
    {
        if (length <= cap) return length;
        int stride = cap - 2 * border;
        int count = 1 + (length - cap + stride - 1) / stride;
        int extent = 2 * border + (length - 2 * border + count - 1) / count;
        return Math.Min(cap, (extent + 1) & ~1);
    }

    internal static bool AllowGpuDoubleBuffer(long? available, bool trim, long extraTileBytes) =>
        !Constrained(available, trim) && extraTileBytes > 0 && extraTileBytes <= 32 * MiB &&
        available.GetValueOrDefault() >= 960 * MiB + extraTileBytes * 2;

    internal static bool AllowAsyncTileComposite(long? available, bool trim, long extraTileBytes, bool npuOrPadded) =>
        npuOrPadded
            ? !Constrained(available, trim) && extraTileBytes > 0 && extraTileBytes <= 48 * MiB &&
              available.GetValueOrDefault() >= 1024 * MiB + extraTileBytes * 2
            : AllowGpuDoubleBuffer(available, trim, extraTileBytes);

    // Reserve at most one output canvas. The encoder owns its own RGB/YUV frame.
    internal static int ReuseLimit(long canvas, long? available, bool trim) =>
        Constrained(available, trim) ? 0 : (int)Math.Min(canvas, Math.Min(96 * MiB, available.GetValueOrDefault() / 16));

    // Include estimated output and intermediate canvases before choosing tile size.
    // And never override the model cap, particularly Real-CUGAN's padding constraints.
    internal static int Tile(int cap, long? bytes, long canvases, bool residual, bool trim)
    {
        long room = bytes.HasValue ? Math.Max(0, bytes.Value - canvases) / MiB : 400;
        if (trim) room = Math.Min(room, 250);
        if (residual) room /= 2;
        int limit = room switch {
            >= 1600 => 768, >= 1050 => 640, >= 700 => 512,
            >= 450 => 384, >= 300 => 320, >= 200 => 256, >= 110 => 192, _ => 128
        };
        return Math.Min(cap, limit);
    }
}

// ncnn sets the worker count when loading the network. Never change global
// affinity or mutate an active network. Test one alternative per video.
internal static class UpscaleCpuPolicy
{
    internal static bool ContinueProbe(double elapsedMs, int initialGear, int gear,
        InferenceTiming start, InferenceTiming now) =>
        elapsedMs is >= 0 and < 4500 && initialGear == gear && start.Eligible && start == now;

    internal static int Candidate(int current, int cores, int gear, bool foreground, long pixels)
    {
        if (gear < 2 || !foreground || pixels < 960L * 540 || cores < 6 ||
            current < 1 || current > cores) return current;
        int ceiling = Math.Min(8, gear >= 3 ? cores : cores - 1);
        if (current + 2 <= ceiling) return current + 2;
        // On uniform cores or a large performance cluster, leave headroom
        // for the decoder and encoder if a smaller team wins consistently.
        return current >= 6 ? current - 2 : current;
    }

    internal static int[] Candidates(int current, int cores, int gear, bool foreground, long pixels)
    {
        if (gear < 2 || !foreground || pixels < 960L * 540 || cores < 6 ||
            current < 1 || current > cores) return Array.Empty<int>();
        var list = new List<int>();
        var seen = new HashSet<int> { current };
        int best = current;
        while (list.Count < 3)
        {
            int next = Candidate(best, cores, gear, true, pixels);
            if (next == best || !seen.Add(next)) break;
            list.Add(next);
            best = next;
        }
        return list.ToArray();
    }

    internal static bool PreferCandidate(double first, double second, double altFirst, double altSecond)
    {
        if (!double.IsFinite(first + second + altFirst + altSecond) ||
            first <= 0 || second <= 0 || altFirst <= 0 || altSecond <= 0) return false;
        return altFirst < first && altSecond < second &&
               altFirst + altSecond <= .90 * (first + second);
    }
}

// One per serial renderer. Never change boundaries halfway through a canvas.
// Decrease immediately; only grow after sustained recovery to avoid cache churn.
internal sealed class TileWindow
{
    internal int Current { get; private set; }
    private long recoveryStart = -1;
    internal int Select(int candidate, long now)
    {
        if (Current == 0 || candidate <= Current)
        {
            Current = candidate;
            recoveryStart = -1;
        }
        else if (recoveryStart < 0) recoveryStart = now;
        else if (now - recoveryStart >= 8000)
        {
            Current = candidate;
            recoveryStart = -1;
        }
        return Current;
    }
}
