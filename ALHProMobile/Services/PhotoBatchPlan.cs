#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// Only the dispatcher mutates the pending list. Workers write independent files
// indexed by the original input order, even when large images are started first.
internal sealed class PhotoBatchPlan
{
    private readonly record struct Item(int Index, double Work);
    private readonly List<Item> pending;
    private readonly IReadOnlyList<long> pixels;
    private readonly double[] rate;
    private readonly double[] measured = new double[2];
    private double remaining;
    private long primaryStart;
    private double primaryWork;

    internal PhotoBatchPlan(IReadOnlyList<long> pixels, double npuMsPerMPix, double gpuMsPerMPix)
    {
        this.pixels = pixels;
        rate = [npuMsPerMPix, gpuMsPerMPix];
        pending = pixels.Select((n, i) => new Item(i, Math.Max(1L, n) / 1_000_000d))
            .OrderByDescending(x => x.Work).ToList();
        remaining = pending.Sum(x => x.Work);
    }

    internal int Count => pending.Count;

    // A cold Vulkan qualification has to compute CPU reference tiles too.
    // If those alone cost at least as much as the estimated NPU work, skip
    // probing for this batch. This is never persisted as a driver failure.
    internal static bool WorthColdProbe(long pixels, double npuMsPerMPix, double referenceMs)
        => pixels > 0 && double.IsFinite(npuMsPerMPix) && npuMsPerMPix > 0 &&
           double.IsFinite(referenceMs) && referenceMs >= 0 &&
           pixels * npuMsPerMPix / 1_000_000d > referenceMs;

    internal int TakePrimary(long now)
    {
        if (pending.Count == 0) return -1;
        var item = pending[0];
        pending.RemoveAt(0);
        remaining -= item.Work;
        primaryStart = now;
        primaryWork = item.Work;
        return item.Index;
    }

    internal int TakeSecondary(long now)
    {
        if (pending.Count == 0 || !HybridAcceleratorPolicy.AllowAuxGpu(rate[0], rate[1])) return -1;
        // Compare like with like. A first completed photo includes decode and
        // save time, unlike a kernel probe on the other still-busy processor.
        var costs = measured[0] > 0 && measured[1] > 0 ? measured : rate;
        double active = Math.Max(0, primaryWork * costs[0] - Math.Max(0, now - primaryStart));
        double alone = active + remaining * costs[0];
        double best = alone;
        int pick = -1;
        for (int i = 0; i < pending.Count; ++i)
        {
            double work = pending[i].Work;
            double finish = Math.Max(work * costs[1], alone - work * costs[0]);
            if (finish < best) { best = finish; pick = i; }
            // Costs are sorted. Once the primary is the bottleneck, taking
            // an even smaller job cannot improve the predicted finish.
            if (work * costs[1] <= alone - work * costs[0]) break;
        }
        if (pick < 0) return -1;
        var item = pending[pick];
        pending.RemoveAt(pick);
        remaining -= item.Work;
        return item.Index;
    }

    internal void Observe(bool secondary, long pixels, long elapsedMs)
    {
        if (!secondary) primaryWork = 0;
        if (pixels <= 0 || elapsedMs <= 0) return;
        int i = secondary ? 1 : 0;
        double sample = elapsedMs * 1_000_000d / pixels;
        // A single slow file should not decide the rest of a long batch.
        double prev = measured[i];
        measured[i] = prev <= 0 ? sample : prev + .35 * (Math.Clamp(sample, prev / 3, prev * 3) - prev);
    }

    internal async Task RunAsync(Func<int, bool, Task<bool>> process,
        Func<bool> allowSecondary, Func<long> clock, CancellationToken ct)
    {
        async Task<(int index, long ms)> Run(int index, bool gpu)
        {
            long start = clock();
            bool success = await process(index, gpu).ConfigureAwait(false);
            return (index, success ? clock() - start : 0);
        }
        Task<(int index, long ms)>? first = null, second = null;
        try
        {
            while (Count != 0 || first != null || second != null)
            {
                ct.ThrowIfCancellationRequested();
                if (first is { IsCompleted: true })
                {
                    var done = await first.ConfigureAwait(false);
                    Observe(false, pixels[done.index], done.ms);
                    first = null;
                }
                if (second is { IsCompleted: true })
                {
                    var done = await second.ConfigureAwait(false);
                    Observe(true, pixels[done.index], done.ms);
                    second = null;
                }
                if (first == null && Count > 0) first = Run(TakePrimary(clock()), false);
                if (second == null && Count > 0 && allowSecondary())
                {
                    int next = TakeSecondary(clock());
                    if (next >= 0) second = Run(next, true);
                }
                if (first != null && second != null) await Task.WhenAny(first, second).ConfigureAwait(false);
                else if (first != null || second != null) await (first ?? second!).ConfigureAwait(false);
            }
        }
        finally
        {
            // Keep native model leases and scratch paths alive until both
            // workers have stopped, even when the other worker throws.
            try { if (first != null) await first.ConfigureAwait(false); } catch { }
            try { if (second != null) await second.ConfigureAwait(false); } catch { }
        }
    }
}
