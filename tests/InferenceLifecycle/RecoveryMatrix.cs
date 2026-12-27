using ALHProMobile.Services;
using System.Text;

internal static partial class RegressionMatrix
{
    static void PhotoPlans()
    {
        foreach (var mode in Enum.GetValues<BlurRepairMode>())
        foreach (int scale in new[] { 2, 3, 4 })
        foreach (var (w,h) in new[] { (1,1), (57,31), (690,549), (1915,3421), (8192,4352) })
        foreach (double edge in new[] { double.NaN, -1, 0, 3.2, 7, double.PositiveInfinity })
        {
            var p = BlurPreScalePolicy.Plan(w,h,scale,mode,edge);
            var rotated = BlurPreScalePolicy.Plan(h,w,scale,mode,edge);
            Require(p.OutputWidth == rotated.OutputHeight && p.OutputHeight == rotated.OutputWidth &&
                    p.OutputWidth is > 0 and <= 4096 && p.OutputHeight is > 0 and <= 4096,
                    $"size cap {w}x{h}, {scale}, {mode}, {edge}");
            Require(p.DesiredOutputWidth == w * scale && p.DesiredOutputHeight == h * scale &&
                p.OutputCapped == (Math.Max(w,h) * scale > 4096), "pre-scale altered desired canvas");
            Require(double.IsFinite(p.EdgeWidthPx) && p.EdgeWidthPx >= 0 &&
                (mode != BlurRepairMode.Off || !p.ApplyPreScale), "repair setting violated");
        }
    }

    static void BlurPool()
    {
        var rng = new Random(808);
        var fixtures = new[] { (1,65), (57,3), (79,31), (1024,15), (1025,17), (1321,273) }.Select(size =>
        {
            var (w,h) = size;
            byte[] pixels = new byte[w*h];
            rng.NextBytes(pixels);
            return (w,h,pixels,expected: BlurPreScalePolicy.EstimateBlurWidth(pixels,w,h));
        }).ToArray();
        Parallel.For(0, 72, new ParallelOptions {MaxDegreeOfParallelism = 4}, i =>
        {
            var (w,h,pixels,expected) = fixtures[i % fixtures.Length];
            Require(BlurPreScalePolicy.EstimateBlurWidth(pixels,w,h) == expected, "cross-image sample leaked");
            Require(BlurPreScalePolicy.EstimateBlurWidth(new byte[w*h],w,h) == 0, "flat frame contaminated");
        });
        foreach (var (w,h) in new[] { (0,1), (1,-1), (2,2), (65536,1), (int.MaxValue,int.MaxValue) })
            Require(BlurPreScalePolicy.EstimateBlurWidth([1,2,3],w,h) == 0, "malformed input accepted");
    }

    static void RestoreLuma()
    {
        const int stride = 43, w = 9, h = 9;
        foreach (int value in new[] { 100, 120, 255 })
        {
            var bgra = Enumerable.Repeat((byte)100, stride*h).ToArray();
            var gray = Enumerable.Repeat((byte)100, w*h).ToArray();
            gray[4*w+4] = (byte)value;
            BlurPreScalePolicy.RestoreLuma(bgra, stride, w, h, gray, default);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < stride; x++)
            {
                int delta = bgra[y*stride+x] - 100;
                if (x%4 == 3 || x < 8 || x >= 4*(w-2) || y < 2 || y >= h-2 || value == 100)
                    Require(delta == 0, "alpha, constant surface, border or stride changed");
                Require(Math.Abs(delta) <= 12, "sharpen overshoot");
            }
            Require((bgra[4*stride+16] > 100) == (value == 120), "contrast guard");
            Reject<OperationCanceledException>(() => BlurPreScalePolicy.RestoreLuma(bgra, stride,w,h,gray,new CancellationToken(true)));
            Reject<ArgumentException>(() => BlurPreScalePolicy.RestoreLuma(bgra, w*4-1,w,h,gray,default));
        }
    }

    static void Progress()
    {
        for (int flags = 0; flags < 8; flags++)
        foreach (int frames in new[] { 0, 1, 9, 12000, 500000 })
        foreach (int factor in new[] { 2, 3, 4 })
        {
            var plan = ProgressPlan.ForVideo((flags&1)>0,(flags&2)>0,(flags&4)>0,frames,24,factor);
            double prev = 0;
            for (int tick = -1; tick <= 1001; tick++)
            {
                double value = plan.Warp(tick / 10d);
                Require(value + 1e-10 >= prev && value <= 100.000001, "progress moved backwards");
                prev = value;
            }
            Require(prev == 100 && plan.Warp(0) == 0, "progress endpoints");
        }
    }

    static void Eta()
    {
        var eta = new ProgressEta();
        eta.Report(0,0);
        eta.Report(10,5);
        Require(eta.RemainingSeconds(5) == null, "early unstable ETA");
        eta.Report(20,10);
        eta.Report(90,4);
        eta.Report(double.NaN,12);
        Require(eta.RemainingSeconds(12) == 40, "bad progress sample");
        eta.Report(80,40);
        eta.Report(100,50);
        Require(eta.RemainingSeconds(50) == 0, "finished ETA");
        eta.Reset();
        eta.Report(95,0);
        eta.Report(95,12);
        Require(eta.RemainingSeconds(12) == null, "previous batch rate leaked");
    }

    static void LogExport()
    {
        string[] privateLines = ["content://photos/private", "私密照片.HEIC", "wifi ssid=private",
            "file%3a%2f%2fprivate", "姓名：private", "a@private.example", "/sdcard/private",
            "private" + new string('a', 9000)];
        string text = "orphaned line\r\n" + new string('界',2726) + "\n" +
            string.Join("\r\n", privateLines.Select(p => "[08:00:00] · 信息 " + p)) +
            "\r\n[09:00:00.123] · 信息 输出 60 fps\r\n[09:00:01] · 信息 partial";
        using var src = new MemoryStream(Encoding.UTF8.GetBytes(text));
        using var dst = new MemoryStream();
        LogPrivacy.Export(src,dst);
        Require(src.CanRead && dst.CanWrite && Encoding.UTF8.GetString(dst.ToArray()).Trim() ==
                "[09:00:00.123] [信息] 输出 60 fps", "export missed telemetry or exposed private/partial record");
    }

    static void LogPages()
    {
        var tail = new TaskLogTail();
        string[] pages = ["图片放大","视频补帧","视频超分"];
        for (int page = 0; page < pages.Length; page++)
        {
            tail.Observe($"[10:00:00] · 明细 ===== 2026-12-27 · {pages[page]} =====");
            for (int i = 0; i < 30; i++) tail.Observe($"[10:00:00] · 信息 {page}-{i}");
            tail.Observe("[10:00:01] · 信息 [操作] hidden");
            tail.Observe(page == 1 ? "===== 应用启动 1.1.3 =====" : TaskLogTail.End);
            tail.Observe("[10:00:02] · 信息 orphan");
        }
        var view = tail.Snapshot();
        tail.Finish();
        for (int page = 0; page < 3; page++)
            Require(view[page].Split('\n').SequenceEqual(Enumerable.Range(25,5).Select(i => $"[10:00:00] {page}-{i}")),
                    "cross-page log leak");
    }

    static void LogThrottle()
    {
        foreach (int step in new[] { 0, 8, 33, 199, 200, 201, 3000 })
        {
            var log = new FrameLogThrottle();
            int prev = 0, omitted = 0;
            for (int n = 1; n <= 529; n++)
            {
                bool sampled = log.ShouldLog(n * step,n,529);
                Require(sampled == (n == 1 || n == 529 || (n-prev >= 10 && (n-prev)*step >= 2000)), "cadence");
                if (!sampled) continue;
                int count = log.TakeSuppressedSinceLog();
                Require(count == n-prev-1 && log.TakeSuppressedSinceLog() == 0, "lost or duplicate count");
                omitted += count;
                prev = n;
            }
            Require(log.SuppressedTotal == omitted && log.Written + omitted == 529, "counter total");
        }
    }

    static async Task Pause()
    {
        var ct = new CancellationTokenSource();
        using var entered = new CountdownEvent(4);
        int initial = JobHost.ControlChanges;
        JobHost.Eta = "old";
        try
        {
            JobPause.Set(true);
            JobPause.Set(true);
            Require(JobHost.ControlChanges == initial+1 && JobHost.Eta == "" && !JobForegroundService.Awake, "duplicate pause");
            Task[] tasks = Enumerable.Range(0,4).Select(i => Task.Factory.StartNew(() =>
            {
                entered.Signal();
                JobPause.Wait(i == 0 ? ct.Token : default);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Require(entered.Wait(TimeSpan.FromSeconds(4)), "waiter startup");
            ct.Cancel();
            try { await tasks[0].WaitAsync(TimeSpan.FromSeconds(3)); throw new Exception("cancellation lost"); }
            catch (OperationCanceledException) { }
            Require(tasks.Skip(1).All(t => !t.IsCompleted) && JobPause.Paused, "another task escaped pause");
            JobPause.Reset();
            await Task.WhenAll(tasks.Skip(1));
            JobPause.Reset();
            Require(JobForegroundService.Awake && !JobPause.Paused && JobHost.ControlChanges == initial+2,
                    "stale pause after next batch");
            Reject<OperationCanceledException>(() => JobPause.Wait(ct.Token));
        }
        finally { JobPause.Reset(); ct.Dispose(); }
    }

    sealed class Scope : IDisposable
    {
        public int Count;
        public void Dispose() => Interlocked.Increment(ref Count);
    }

    static async Task ConcurrentStart()
    {
        var owner = new Scope();
        var run = new BatchLifetime(owner);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int> first = run.RunAsync(() => release.Task);
        try
        {
            try { await run.RunAsync(() => Task.FromResult(0)); throw new Exception("started twice"); }
            catch (InvalidOperationException) { }
            Require(owner.Count == 0, "scope released while first job active");
        }
        finally { release.TrySetResult(123); }
        Require(await first == 123 && owner.Count == 1, "released incorrectly");
    }

    sealed class ShortStream(byte[] input, string stage) : MemoryStream(input)
    {
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken ct)
            => stage == "read" && Position > 0 ? Task.FromException<int>(new IOException(stage)) :
                base.ReadAsync(buffer,offset,Math.Min(count,137),ct);
    }

    sealed class TestOutput(string stage) : MemoryStream
    {
        public bool Flushed;
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken ct)
            => stage == "write" && Position > 0 ? Task.FromException(new IOException(stage)) :
                base.WriteAsync(buffer,offset,count,ct);
        public override Task FlushAsync(CancellationToken ct)
        {
            if (stage == "flush") throw new IOException(stage);
            Flushed = true;
            return base.FlushAsync(ct);
        }
    }

    static async Task Copy(string stage)
    {
        var input = new byte[82017];
        new Random(73).NextBytes(input);
        using var src = new ShortStream(input, stage);
        using var dest = new TestOutput(stage);
        using var cancel = new CancellationTokenSource();
        int reported = 0;
        try
        {
            await BatchLifetime.CopyAsync(src,dest,cancel.Token,n =>
            {
                reported += n;
                if (stage == "cancel") cancel.Cancel();
                if (stage == "progress") throw new IOException(stage);
            });
            Require(stage == "complete" && dest.Flushed && reported == input.Length, "false success");
        }
        catch (IOException error) when (stage != "complete" && error.Message == stage) { }
        catch (OperationCanceledException) when (stage == "cancel") { }
        Require(src.CanRead && dest.CanWrite && reported == dest.Length &&
            dest.ToArray().AsSpan().SequenceEqual(input.AsSpan(0,reported)), "progress does not describe written bytes");
        if (stage is "read" or "write" or "cancel" or "progress")
            Require(reported == 137 && !dest.Flushed, "failed copy kept writing");
        if (stage == "flush") Require(reported == input.Length && !dest.Flushed, "flush failed too early");
    }
}
