using ALHProMobile.Services;

internal static class AdaptivePerformanceTests
{
    static void Require(bool pass, string problem)
    {
        if (!pass) throw new InvalidOperationException(problem);
    }

    static long Simulate(int count, int npu, int gpu)
    {
        // Same-sized inputs, independent workers, no contention. Use virtual
        // completions, never wall-clock sleeps or assumptions about ARM speed.
        long[] work = Enumerable.Repeat(1_000_000L, count).ToArray();
        var plan = new PhotoBatchPlan(work, npu, gpu);
        var dispatched = new HashSet<int>();
        long now = 0, a = -1, b = -1;
        while (plan.Count > 0 || a >= 0 || b >= 0)
        {
            if (a == now) { plan.Observe(false, work[0], npu); a = -1; }
            if (b == now) { plan.Observe(true, work[0], gpu); b = -1; }
            if (a < 0 && plan.Count != 0)
            {
                Require(dispatched.Add(plan.TakePrimary(now)), "duplicate primary assignment");
                a = now + npu;
            }
            int idx = b < 0 ? plan.TakeSecondary(now) : -1;
            if (idx >= 0)
            {
                Require(dispatched.Add(idx), "duplicate auxiliary assignment");
                b = now + gpu;
            }
            if (a >= 0 || b >= 0) now = a < 0 ? b : b < 0 ? a : Math.Min(a, b);
        }
        Require(dispatched.Count == count, "lost image");
        return now;
    }

    public static async Task Run()
    {
        foreach (int count in new[] { 2, 3, 4, 5, 6, 8, 10, 12, 20 })
        {
            long best = Enumerable.Range(0, count + 1).Min(i => Math.Max((count - i) * 25, i * 80));
            long actual = Simulate(count, 25, 80);
            Require(actual == best, $"batch {count}, got {actual} instead of {best}");
            Console.WriteLine($"SIM equal work {count} images 25/80 ms: {actual} ms");
        }
        foreach (var gpuMs in new[] { 25, 30, 50, 63, 98, 100, 101, 500 })
        for (int n = 1; n <= 60; n++)
            Require(Simulate(n, 25, gpuMs) <= n * 25, "auxiliary tail exceeded serial budget");

        var mixed = new PhotoBatchPlan([500_000, 8_000_000, 7_000_000], 25, 80);
        Require(mixed.TakePrimary(0) == 1 && mixed.TakeSecondary(0) == 0 && mixed.TakePrimary(40) == 2,
            "size-aware scheduling should let GPU take a small picture");
        var slowed = new PhotoBatchPlan(Enumerable.Repeat(1_000_000L, 5).ToArray(), 30, 30);
        slowed.Observe(false, 1_000_000, 25);
        slowed.Observe(true, 1_000_000, 170);
        slowed.TakePrimary(0);
        Require(slowed.TakeSecondary(0) < 0, "observed throughput must override a fast probe");
        Require(new PhotoBatchPlan([100, 200], double.NaN, 20).TakeSecondary(0) < 0, "invalid probe");
        Require(!PhotoBatchPlan.WorthColdProbe(2_000_000, 25, 180) &&
            PhotoBatchPlan.WorthColdProbe(20_000_000, 25, 180) &&
            PhotoBatchPlan.WorthColdProbe(2_000_000, 25, 0) &&
            !PhotoBatchPlan.WorthColdProbe(2_000_000, double.NaN, 10), "amortize only cold GPU probes");
        Console.WriteLine("PASS dynamic photo dispatch, mixed sizes, convergence and tail cases");

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = new PhotoBatchPlan([1000000, 1000000], 10, 10);
        using var stop = new CancellationTokenSource();
        var cancelled = run.RunAsync(async (idx, gpu) =>
        {
            if (gpu) { started.SetResult(); await finish.Task; }
            else await Task.Delay(Timeout.Infinite, stop.Token);
            return true;
        }, () => true, () => 0, stop.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        stop.Cancel();
        Require(!cancelled.IsCompleted, "early lease release while peer still active");
        finish.SetResult();
        try { await cancelled.WaitAsync(TimeSpan.FromSeconds(2)); throw new Exception("cancellation lost"); }
        catch (OperationCanceledException) { }
        var seen = new List<int>();
        var serial = new PhotoBatchPlan([100, 50, 150], 1, 1);
        await serial.RunAsync((idx, gpu) => {
            Require(!gpu, "secondary ran under pressure");
            seen.Add(idx);
            return Task.FromResult(idx != 2);
        }, () => false, () => 1, CancellationToken.None);
        Require(seen.SequenceEqual(new[] { 2, 0, 1 }), "continue batch after isolated failure");
        Console.WriteLine("PASS dual-worker cancellation, lifetime and isolated photo failures");

        var recovery = new SecondaryRecovery();
        Require(recovery.Allow(false, false, 0) && !recovery.Allow(true, false, 1) &&
            !recovery.Allow(false, true, 10) && !recovery.Allow(false, true, 4009) &&
            !recovery.Allow(false, false, 4010) && !recovery.Allow(false, true, 4020) &&
            recovery.Allow(false, true, 8020), "recovery requires uninterrupted healthy interval");
        var cap = new AdrenoTilePolicy();
        Require(cap.Observe(384, 5000), "emergency shrink");
        for(int i=0;i<12;i++) cap.Observe(288, 120);
        Require(!cap.Recover(0,true) && !cap.Recover(7999,true) && cap.Recover(8000,true)
            && cap.Limit == 320, "gradual Vulkan tile recovery");
        for(int i=0;i<12;i++) cap.Observe(320, 120);
        Require(!cap.Recover(10000,true) && !cap.Recover(19000,false) && !cap.Recover(29000,true),
            "no tile growth under pressure");
        double carry = 0;
        int wait = 0;
        for (int i = 0; i < 100; i++) wait += ThrottlePolicy.PacedDelay(true, 2, .22, 8, ref carry);
        Require(wait is >= 38 and <= 40 && ThrottlePolicy.PacedDelay(true, 2, .8, 8, ref carry) == 0 &&
            carry == 0, "short tiles should pace under heat only");
        Console.WriteLine("PASS sustained speed recovery, thermal pacing and memory hysteresis");

        foreach (var format in new[] { PlaneLayout.I420, PlaneLayout.Nv12 })
        {
            Require(PlaneLayout.DirectEncode(format, false, false, 1920, 1080, 7680), "linear format");
            Require(!PlaneLayout.DirectEncode(format, true, false, 1920, 1080, 7680) &&
                !PlaneLayout.DirectEncode(format, false, true, 1920, 1080, 7680) &&
                !PlaneLayout.DirectEncode(format, false, false, 1920, 1080, 7800) &&
                !PlaneLayout.DirectEncode(format, false, false, 1919, 1080, 7676), "unsafe direct input");
        }
        Require(!PlaneLayout.DirectEncode(PlaneLayout.Flexible, false, false, 640, 480, 2560),
            "flexible input requires Image planes");
        foreach (var (cr, cb) in new[] { (66, 25), (-38, 112), (112, -18), (47, 16), (-26,112), (112,-10) })
        foreach (bool rgba in new[] { true, false })
        {
            var (a, b) = PlaneLayout.Channels(cr, cb, rgba);
            for (int r=0;r<256;++r)
            for (int blue=0;blue<256;++blue)
                Require(a * (rgba ? blue : r) + b * (rgba ? r : blue) == cr * r + cb * blue,
                    "swapped RGB coefficients differ from byte swap");
        }
        Console.WriteLine("PASS direct encoder admission, flexible fallback and exhaustive red/blue permutation");
    }
}
