using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ALHProMobile.Services;

internal static class Program
{
    private const long Us = 1000000L;
    private static string _root = "";
    private static int _pass;
    private static int _fail;
    private static readonly List<string> _failures = new();

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: ALH.TimebaseServiceTests <repo-root>");
            return 2;
        }
        _root = Path.GetFullPath(args[0]);
        if (!Directory.Exists(Path.Combine(_root, "ALHProMobile", "Services")))
        {
            Console.Error.WriteLine("repo root does not contain ALHProMobile/Services: " + _root);
            return 2;
        }
        Console.WriteLine("root = " + _root);
        Run("timebase.reported8fps2xCase", TestReported8FpsCase);
        Run("timebase.dedupOnOff30fps2x", TestDedupOnOff30Fps2x);
        Run("timebase.30fps3xAnd4xTailPadding", Test30Fps3x4x);
        Run("timebase.dedupSkippedFramesNoInterp", TestDedupSkipsNoInterp);
        Run("timebase.nonInteger23976_2x", TestNonInteger23976);
        Run("timebase.nonInteger2997DefaultAndLongRun", TestNonInteger2997);
        Run("timebase.multiBatchContinuity", TestMultiBatch);
        Run("timebase.vfrAndSingleFrameEdges", TestVfrAndEdges);
        Run("wiring.mediaFrameIO", TestMediaFrameIOWiring);
        Run("wiring.videoService", TestVideoServiceWiring);
        Run("wiring.logcatUnconditional", TestLogcatUnconditional);
        Console.WriteLine();
        Console.WriteLine($"SUMMARY: {_pass}/{_pass + _fail} passed, {_fail} failed");
        if (_fail > 0)
        {
            foreach (var f in _failures) Console.WriteLine("  " + f);
            return 1;
        }
        return 0;
    }

    private static void Run(string name, Action body)
    {
        try
        {
            body();
            _pass++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _fail++;
            string line = name + " -> " + ex.Message;
            _failures.Add(line);
            Console.WriteLine("[FAIL] " + line);
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    private static void Eq<T>(T actual, T expected, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            throw new Exception($"{what}: got {actual}, want {expected}");
    }

    // ───────────────────────── simulation of production feed + muxer ─────────────────────────

    private sealed class SimResult
    {
        public List<long> FedPtsUs { get; init; } = new();
        public List<long> TailPtsUs { get; init; } = new();
        public List<long> AllPtsUs { get; init; } = new();
        public List<long> SampleDurUs { get; init; } = new();
        public long ContentEndUs { get; init; }
        public long MuxEndUs { get; init; }
        public int FedFrames => FedPtsUs.Count;
        public int TailFrames => TailPtsUs.Count;
        public int OutputFrames => AllPtsUs.Count;
    }

    /// <summary>
    /// 复刻 FrameEncodeSession 的喂帧方式（OpenCore 首帧 PTS=0，首帧时长在首个 FeedBatch 计入，后续逐帧 Commit；
    /// 可分批），再套用观测到的 MediaMuxer/MPEG4Writer 样本时长模型：中间样本时长=到下一 PTS 的差，
    /// 最后一个样本时长沿用上一段间隔（因此容器结束=末 PTS+末间隔）。
    /// </summary>
    private static SimResult Simulate(double fpsTimeline, double fpsKey, int frameCount, IReadOnlyList<double>? durations, int batchSize = 0)
    {
        int n = durations?.Count ?? frameCount;
        var state = new FrameTimebaseState(fpsTimeline, fpsKey);
        state.NoteAlreadyQueuedFirst(0L);
        var fed = new List<long> { 0L };
        if (n > 0)
        {
            int bs = batchSize > 0 ? batchSize : n;
            int pos = 0;
            bool firstBatch = true;
            while (pos < n)
            {
                int len = Math.Min(bs, n - pos);
                double[]? slice = durations?.Skip(pos).Take(len).ToArray();
                int start = 0;
                if (firstBatch)
                {
                    state.BeginAfterFirstAlreadyQueued(slice);
                    firstBatch = false;
                    start = 1;
                }
                for (int i = start; i < len; i++)
                {
                    long pts = state.PeekNextPtsUs();
                    state.Commit(slice, i);
                    fed.Add(pts);
                }
                pos += len;
            }
        }
        var tail = state.PlanTailHold();
        var all = new List<long>(fed);
        all.AddRange(tail);
        var durs = new List<long>();
        for (int i = 0; i + 1 < all.Count; i++) durs.Add(all[i + 1] - all[i]);
        if (all.Count >= 2)
        {
            durs.Add(all[^1] - all[^2]); // last sample repeats previous interval
        }
        else if (all.Count == 1)
        {
            durs.Add(state.EndUs); // single-sample muxer behavior is not relied on; expose intended hold
        }
        long muxEnd = 0;
        for (int i = 0; i < all.Count; i++)
        {
            muxEnd = all[i] + durs[i];
        }
        return new SimResult
        {
            FedPtsUs = fed,
            TailPtsUs = tail,
            AllPtsUs = all,
            SampleDurUs = durs,
            ContentEndUs = state.EndUs,
            MuxEndUs = muxEnd
        };
    }

    private static void AssertAligned(SimResult sim, string what, long toleranceUs = 2)
    {
        Assert(sim.FedPtsUs.Count > 0, what + ": no fed frames");
        Eq(sim.FedPtsUs[0], 0L, what + ": first frame PTS must be 0");
        for (int i = 1; i < sim.AllPtsUs.Count; i++)
            Assert(sim.AllPtsUs[i] > sim.AllPtsUs[i - 1], $"{what}: PTS not strictly increasing at {i} ({sim.AllPtsUs[i - 1]} -> {sim.AllPtsUs[i]})");
        Eq(sim.TailPtsUs.Count, sim.TailFrames, what + ": tail count");
        Eq(sim.OutputFrames, sim.FedFrames + sim.TailFrames, what + ": output frame count");
        Eq(sim.SampleDurUs.Count, sim.OutputFrames, what + ": sample duration count");
        long sumDur = sim.SampleDurUs.Sum();
        Eq(sumDur, sim.MuxEndUs, what + ": sum(sample durations) must equal container end");
        Assert(Math.Abs(sim.MuxEndUs - sim.ContentEndUs) <= toleranceUs,
            $"{what}: container end {sim.MuxEndUs}us vs intended {sim.ContentEndUs}us (diff {sim.MuxEndUs - sim.ContentEndUs}us)");
        Assert(sim.FedPtsUs[^1] < sim.ContentEndUs, what + ": last fed frame PTS must be before content end");
        Assert(sim.AllPtsUs[^1] < sim.ContentEndUs, what + ": tail PTS must stay before content end/EOS timestamp");
    }

    private static double[] Uniform(int count, double value, double tail = double.NaN)
    {
        var d = new double[count + (double.IsNaN(tail) ? 0 : 1)];
        for (int i = 0; i < count; i++) d[i] = value;
        if (!double.IsNaN(tail)) d[count] = tail;
        return d;
    }

    private static void AssertUniformPts(SimResult sim, long expectedStepUs, string what)
    {
        for (int i = 1; i < sim.AllPtsUs.Count; i++)
        {
            long step = sim.AllPtsUs[i] - sim.AllPtsUs[i - 1];
            Assert(Math.Abs(step - expectedStepUs) <= 1, $"{what}: PTS step at {i} = {step}us, want ~{expectedStepUs}us");
        }
        for (int i = 0; i < sim.SampleDurUs.Count - 1; i++)
            Assert(Math.Abs(sim.SampleDurUs[i] - expectedStepUs) <= 1, $"{what}: sample dur at {i} = {sim.SampleDurUs[i]}us, want ~{expectedStepUs}us");
        Assert(Math.Abs(sim.SampleDurUs[^1] - expectedStepUs) <= 1, $"{what}: last sample dur = {sim.SampleDurUs[^1]}us, want ~{expectedStepUs}us");
    }

    // ───────────────────────── tests ─────────────────────────

    private static void TestReported8FpsCase()
    {
        // 候选 build39 实测：8fps/8 帧/1s 源，ALH 2x + 去重智能（0 去重）：
        // 7 对×2 帧（每帧 62.5ms）+ 尾帧（保持 125ms）= 15 个内容帧，合计 1.000s。
        var durations = Uniform(14, 0.0625, 0.125);
        Eq(durations.Length, 15, "fed content durations");
        Eq(durations.Sum(), 1.0, "durable content sum");

        foreach (bool dedupOn in new[] { false, true })
        {
            var sim = Simulate(16, 16, durations.Length, durations);
            string tag = dedupOn ? "dedup-on" : "dedup-off";
            Console.WriteLine($"    8fps 2x {tag}: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} tailPts=[{string.Join(",", sim.TailPtsUs)}] muxEnd={sim.MuxEndUs}us contentEnd={sim.ContentEndUs}us");
            Eq(sim.FedFrames, 15, tag + ": fed frames");
            Eq(sim.TailFrames, 1, tag + ": exactly one on-grid tail hold frame");
            Eq(sim.TailPtsUs[0], 937500L, tag + ": tail hold PTS must be 0.9375s (midpoint of 125ms hold)");
            Eq(sim.OutputFrames, 16, tag + ": actual output frame count (15 content + 1 hold)");
            Eq(sim.ContentEndUs, 1000000L, tag + ": intended content end");
            Eq(sim.MuxEndUs, 1000000L, tag + ": container end must be exact 1.000000s");
            AssertAligned(sim, tag, 0);
            AssertUniformPts(sim, 62500, tag);
            Eq(sim.SampleDurUs[^1], 62500L, tag + ": last sample duration");
        }

        // 旧行为（测试侧模拟，不参与生产）：隐藏尾帧放在 presentationUs-1000 = 0.999s
        var fed = new List<long>();
        var oldPts = new List<long>();
        var state = new FrameTimebaseState(16, 16);
        state.NoteAlreadyQueuedFirst(0);
        state.BeginAfterFirstAlreadyQueued(durations);
        fed.Add(0);
        for (int i = 1; i < durations.Length; i++) { fed.Add(state.PeekNextPtsUs()); state.Commit(durations, i); }
        oldPts.AddRange(fed);
        oldPts.Add(state.EndUs - 1000); // 旧 Finish: Math.Max(0, presentationUs - 1000)
        var oldDurs = new List<long>();
        for (int i = 0; i + 1 < oldPts.Count; i++) oldDurs.Add(oldPts[i + 1] - oldPts[i]);
        oldDurs.Add(oldPts[^1] - oldPts[^2]);
        long oldEnd = oldPts[^1] + oldDurs[^1];
        Console.WriteLine($"    old hidden tail: fed={fed.Count} fileFrames={oldPts.Count} lastPts={oldPts[^1]}us dur={oldDurs[^1]}us muxEnd={oldEnd}us (+{oldEnd - 1000000}us)");
        Eq(oldPts.Count, 16, "old: 15 logged + 1 hidden = 16 in container");
        Eq(oldEnd, 1123000L, "old: reproduces ffprobe 1.123s (+123ms)");
        Assert(oldEnd - 1000000L == 123000L, "old: +123ms reproduced");
        Assert(state.PlanTailHold().Count == 1 && state.PlanTailHold()[0] == 937500L, "new plan must be on grid 0.9375s, not 0.999s");
        // 修复前 App 日志写的 15 内容帧与容器 16 帧不一致；修复后 OutputFrames=16 与容器一致
        Assert(fed.Count + state.PlanTailHold().Count == oldPts.Count, "new accounting matches container frame count");
    }

    private static void TestDedupOnOff30Fps2x()
    {
        // 去重关/开（无删除）：30fps 1s → 29 对×2 + 尾 = 59 内容帧 + 1 保持 = 60 帧。
        var normal = Uniform(58, 1.0 / 60.0, 1.0 / 30.0);
        var off = Simulate(60, 60, normal.Length, normal);
        var on = Simulate(60, 60, normal.Length, normal);
        foreach (var (name, sim) in new[] { ("dedup-off", off), ("dedup-on", on) })
        {
            Console.WriteLine($"    30fps 2x {name}: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} muxEnd={sim.MuxEndUs}us");
            Eq(sim.ContentEndUs, 1000000, name + ": content end");
            Eq(sim.OutputFrames, 60, name + ": 30fps*2*1s = 60 frames");
            Eq(sim.TailFrames, 1, name + ": 1 tail hold frame");
            Assert(Math.Abs(sim.MuxEndUs - 1000000) <= 1, name + $": container ~1.000000s, got {sim.MuxEndUs}us");
            AssertAligned(sim, name, 1);
            AssertUniformPts(sim, 16667, name); // 1/60s = 16666.67us
        }

        // 去重开且静态源被删到只留首尾（kept=[0,29]），2x 补帧：pair 跨度 29/30s，nk=58 帧 + 尾 1/30s
        var staticKept2x = Uniform(58, 1.0 / 60.0, 1.0 / 30.0);
        var staticSim = Simulate(60, 60, staticKept2x.Length, staticKept2x);
        Console.WriteLine($"    30fps 2x dedup-on static(kept 0,29): fed={staticSim.FedFrames} tail={staticSim.TailFrames} out={staticSim.OutputFrames} muxEnd={staticSim.MuxEndUs}us");
        Eq(staticSim.OutputFrames, 60, "dedup static 2x output frame count");
        Eq(staticSim.TailFrames, 1, "dedup static 2x tail hold");
        AssertAligned(staticSim, "dedup static 2x", 1);
        Assert(Math.Abs(staticSim.MuxEndUs - 1000000) <= 1, "dedup static 2x container end");
    }

    private static void Test30Fps3x4x()
    {
        foreach (int factor in new[] { 3, 4 })
        {
            int pairFrames = 29 * factor;
            var d = Uniform(pairFrames, 1.0 / (30.0 * factor), 1.0 / 30.0);
            var sim = Simulate(30.0 * factor, 30 * factor, d.Length, d);
            Console.WriteLine($"    30fps {factor}x: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} tailPts=[{string.Join(",", sim.TailPtsUs)}] muxEnd={sim.MuxEndUs}us");
            Eq(sim.OutputFrames, 30 * factor, $"{factor}x output frames");
            Eq(sim.TailFrames, factor - 1, $"{factor}x tail hold frames");
            AssertAligned(sim, $"{factor}x", 1);
            AssertUniformPts(sim, (long)Math.Round(1000000.0 / (30.0 * factor)), $"{factor}x");
        }
    }

    private static void TestDedupSkipsNoInterp()
    {
        // 去重开、不补帧、静态画面只留首尾：帧 0 占 29/30s，尾帧应保持 1/30s。
        // 旧 Finish 若补在 0.999s：样本时长 [0.9667, 0.0323, 0.0323] → 容器 1.0313s；不补则末帧沿用 0.9667s → 2.0s。
        var d = new[] { 29.0 / 30.0, 1.0 / 30.0 };
        var sim = Simulate(30, 30, d.Length, d);
        Console.WriteLine($"    dedup skip no-interp: fed={sim.FedFrames} tail={sim.TailFrames} pts=[{string.Join(",", sim.AllPtsUs)}] durs=[{string.Join(",", sim.SampleDurUs)}] muxEnd={sim.MuxEndUs}us");
        Eq(sim.FedFrames, 2, "dedup static fed/content frames");
        Eq(sim.TailFrames, 1, "dedup static tail needs 1 hold frame (prev interval 0.9667s != hold 0.0333s)");
        Eq(sim.AllPtsUs.Count, 3, "dedup static output frames");
        AssertAligned(sim, "dedup skip no-interp", 1);
        Assert(sim.AllPtsUs[1] == 966667L || sim.AllPtsUs[1] == 966666L, $"frame 1 PTS should be ~29/30s, got {sim.AllPtsUs[1]}");
        Assert(Math.Abs(sim.MuxEndUs - 1000000) <= 1, "dedup skip container end");
        Eq(sim.TailPtsUs[0], (sim.AllPtsUs[1] + 1000000) / 2, "tail hold midpoint");
        Assert(sim.TailPtsUs[0] > sim.AllPtsUs[1] && sim.TailPtsUs[0] < 1000000, "tail hold strictly inside final hold");

        // 去重关、不补帧、30fps 正常 30 帧：末帧保持=正常间隔，不需要补帧（输出仍 30 帧）
        var off = Simulate(30, 30, 30, Uniform(30, 1.0 / 30.0));
        Eq(off.FedFrames, 30, "dedup off fed");
        Eq(off.TailFrames, 0, "dedup off normal fixed-fps needs no extra frame");
        Eq(off.OutputFrames, 30, "dedup off output frames");
        AssertAligned(off, "dedup off no-interp", 2);
        Assert(Math.Abs(off.MuxEndUs - 1000000) <= 2, "dedup off container end");
    }

    private static void TestNonInteger23976()
    {
        const double srcFps = 24000.0 / 1001.0; // 23.976...
        int srcFrames = 24;
        double interval = 1.0 / srcFps;
        double total = srcFrames * interval;
        int outFpsInt = (int)Math.Round(srcFps * 2.0); // 48
        Eq(outFpsInt, 48, "rounded integer key fps");
        var d = new double[(srcFrames - 1) * 2 + 1];
        for (int i = 0; i < (srcFrames - 1) * 2; i++) d[i] = interval / 2.0;
        d[^1] = interval;
        var sim = Simulate(48, 48, d.Length, d);
        Console.WriteLine($"    23.976 2x: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} contentEnd={sim.ContentEndUs}us muxEnd={sim.MuxEndUs}us");
        Eq(sim.FedFrames, 47, "23.976 fed");
        Eq(sim.TailFrames, 1, "23.976 tail hold");
        Eq(sim.OutputFrames, 48, "23.976 24 frames * 2x = 48 output frames");
        AssertAligned(sim, "23.976 2x", 2);
        long expectedEnd = FrameTimebase.ToUs(total);
        Assert(Math.Abs(sim.ContentEndUs - expectedEnd) <= 1, $"content end {sim.ContentEndUs} vs {expectedEnd}");
        double avgFps = sim.OutputFrames / (sim.MuxEndUs / 1000000.0);
        Console.WriteLine($"    avg_frame_rate(computed)={avgFps:0.####} target 2x={srcFps * 2.0:0.####}");
        Assert(Math.Abs(avgFps - srcFps * 2.0) < 0.01, $"avg fps {avgFps} should match 2x source {srcFps * 2}");
        long step = (long)Math.Round(interval / 2.0 * 1000000.0);
        AssertUniformPts(sim, step, "23.976 2x");

        // 29.97 2x（key fps 取整 60）
        const double fps2997 = 30000.0 / 1001.0;
        double iv = 1.0 / fps2997;
        var d2 = new double[(30 - 1) * 2 + 1];
        for (int i = 0; i < (30 - 1) * 2; i++) d2[i] = iv / 2.0;
        d2[^1] = iv;
        var sim2 = Simulate(60, 60, d2.Length, d2);
        Console.WriteLine($"    29.97 2x: fed={sim2.FedFrames} tail={sim2.TailFrames} out={sim2.OutputFrames} contentEnd={sim2.ContentEndUs}us muxEnd={sim2.MuxEndUs}us");
        Eq(sim2.OutputFrames, 60, "29.97 2x output frames");
        AssertAligned(sim2, "29.97 2x", 2);
        double avg2 = sim2.OutputFrames / (sim2.MuxEndUs / 1000000.0);
        Assert(Math.Abs(avg2 - 2.0 * fps2997) < 0.02, $"29.97 avg fps {avg2}");
    }

    private static void TestNonInteger2997()
    {
        const double fps = 30000.0 / 1001.0;
        // 不传逐帧时长（去重关+补帧关的固定帧率路径）：默认步长必须用 double 倒数，不能截断成 33366us。
        var sim = Simulate(fps, (int)Math.Round(fps), 30, null);
        Console.WriteLine($"    29.97 default step: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} lastPts={sim.FedPtsUs[^1]} muxEnd={sim.MuxEndUs}us contentEnd={sim.ContentEndUs}us");
        Eq(sim.OutputFrames, 30, "29.97 default output frames");
        Eq(sim.TailFrames, 0, "29.97 default should not add spurious tail frame");
        long expectedEnd = FrameTimebase.ToUs(30.0 / fps);
        Assert(Math.Abs(sim.ContentEndUs - expectedEnd) <= 1, $"default timeline end {sim.ContentEndUs} vs {expectedEnd}");
        AssertAligned(sim, "29.97 default", 2);
        Assert(Math.Abs(sim.MuxEndUs - expectedEnd) <= 2, $"container end {sim.MuxEndUs} vs {expectedEnd}");
        Eq(sim.FedPtsUs[29], FrameTimebase.ToUs(29.0 / fps), "last frame PTS exact rounding");

        // 长片累计误差：修复前 (long)(1e6/29.97)=33366 截断步长逐帧累计会短 ~76ms/h；修复后端点精确到 μs。
        int frames = 108000; // 1h @29.97
        var state = new FrameTimebaseState(fps, 30);
        state.NoteAlreadyQueuedFirst(0);
        state.BeginAfterFirstAlreadyQueued(null);
        for (int i = 1; i < frames; i++) state.Commit(null, i);
        long expectedLong = FrameTimebase.ToUs(frames / fps);
        long oldTruncated = (long)frames * 33366L;
        long drift = expectedLong - oldTruncated;
        Console.WriteLine($"    29.97 1h: newEnd={state.EndUs}us expected={expectedLong}us oldTruncatedEnd={oldTruncated}us driftOld={drift}us");
        Assert(Math.Abs(state.EndUs - expectedLong) <= 1, $"long-run end {state.EndUs} vs {expectedLong}");
        Assert(drift > 50000L, $"old truncated step should drift >50ms/h, got {drift}us");
    }

    private static void TestMultiBatch()
    {
        var d = Uniform(58, 1.0 / 60.0, 1.0 / 30.0);
        var single = Simulate(60, 60, d.Length, d);
        foreach (int bs in new[] { 7, 16, 37 })
        {
            var batched = Simulate(60, 60, d.Length, d, bs);
            Eq(batched.FedFrames, single.FedFrames, $"batch {bs} fed");
            Eq(batched.TailFrames, single.TailFrames, $"batch {bs} tail");
            Eq(batched.OutputFrames, single.OutputFrames, $"batch {bs} output");
            Eq(batched.MuxEndUs, single.MuxEndUs, $"batch {bs} mux end");
            Assert(batched.FedPtsUs.SequenceEqual(single.FedPtsUs), $"batch {bs}: fed PTS drifted across batch boundary");
            Assert(batched.TailPtsUs.SequenceEqual(single.TailPtsUs), $"batch {bs}: tail PTS differs");
        }
        // 8fps 2x 分批（模拟多批 pipeline）同样得到 0.9375 尾帧
        var d8 = Uniform(14, 0.0625, 0.125);
        var b8 = Simulate(16, 16, d8.Length, d8, 4);
        Eq(b8.OutputFrames, 16, "8fps batched output frames");
        Eq(b8.MuxEndUs, 1000000, "8fps batched container end");
        Eq(b8.TailPtsUs[0], 937500, "8fps batched tail PTS");
    }

    private static void TestVfrAndEdges()
    {
        // VFR 不等间隔：最后一帧保持远大于/小于上一间隔都应让容器精确收在内容总时长
        double[][] vfr =
        {
            new[] { 0.10, 0.16, 0.09, 0.25 },
            new[] { 0.04, 0.04, 0.04, 0.04, 0.10 },
            new[] { 0.20, 0.05, 0.05, 0.05, 0.05, 0.02 },
        };
        foreach (var d in vfr)
        {
            var sim = Simulate(30, 30, d.Length, d);
            Console.WriteLine($"    vfr [{string.Join(",", d)}]: fed={sim.FedFrames} tail={sim.TailFrames} out={sim.OutputFrames} tailPts=[{string.Join(",", sim.TailPtsUs)}] muxEnd={sim.MuxEndUs} contentEnd={sim.ContentEndUs}");
            AssertAligned(sim, "vfr", 2);
        }
        // 仅 1 个内容帧（极端去重/短边）：不能依赖“上一间隔”，仍要能补出精确末尾
        var one = Simulate(16, 16, 1, new[] { 0.125 });
        Console.WriteLine($"    single fed frame: fed={one.FedFrames} tail={one.TailFrames} out={one.OutputFrames} pts=[{string.Join(",", one.AllPtsUs)}] muxEnd={one.MuxEndUs}us contentEnd={one.ContentEndUs}us");
        AssertAligned(one, "single fed frame", 2);
        Eq(one.FedFrames, 1, "single fed");
        Assert(one.TailFrames >= 1, "single fed frame needs tail to express hold");
        // 极小保持（1ms）仍应正确对分，不应卡死或产生无效 PTS
        var tiny = Simulate(30, 30, 2, new[] { 0.5, 0.001 });
        AssertAligned(tiny, "tiny hold", 2);
        Eq(tiny.TailFrames, 1, "tiny hold needs one split frame");
    }

    // ───────────────────────── source wiring ─────────────────────────

    private static string Flat(string s) => Regex.Replace(s, @"\s+", "");

    private static string Src(params string[] rel) => File.ReadAllText(Path.Combine(new[] { _root }.Concat(rel).ToArray()));

    private static void TestMediaFrameIOWiring()
    {
        string mf = Src("ALHProMobile", "Services", "MediaFrameIO.cs");
        string f = Flat(mf);
        Assert(f.Contains("newFrameTimebaseState(fpsTimeline,_fps)"), "FrameEncodeSession must use FrameTimebaseState");
        Assert(f.Contains("varpixels=toYuv();") &&
               f.Contains("_software.Write(pixels,_timebase.PeekNextPtsUs(),_muxer,_trackIndex,_bufferInfo,ct);_timebase.Commit(durations,i);"), "Software encoding must write the planned PTS before committing");
        Assert(f.Contains("QueuePixels(num,toYuv(),planarOffset,_timebase.PeekNextPtsUs());CommitHardwareFrame(durations,i,ct);") &&
               f.Contains("_encoder.QueueInputBuffer(index,0,size,ptsUs,MediaCodecBufferFlags.None);") &&
               f.Contains("CommitHardwareFrame(IReadOnlyList<double>?durations,inti,CancellationTokenct){_timebase.Commit(durations,i);"), "Hardware encoding must queue the planned PTS before committing");
        Assert(f.Contains("_timebase.Skip(durations,i)"), "SkipFrame must advance timeline without adding a sample");
        Assert(f.Contains("_timebase.BeginAfterFirstAlreadyQueued(durations)"), "first batch must advance by first frame duration");
        Assert(f.Contains("_timebase.NoteAlreadyQueuedFirst(0L)"), "OpenCore first frame must seed timeline PTS 0");
        Assert(f.Contains("List<long>tailPlan=_timebase.PlanTailHold();"), "Finish must use planned tail hold PTS");
        Assert(f.Contains("QueuePixels(num,array,-1,tailPlan[t]);") &&
               f.Contains("_software.Write(array,tailPlan[t],_muxer,_trackIndex,_bufferInfo,ct);"), "Both encoders must queue tail holds at planned PTS");
        Assert(!f.Contains("presentationUs-1000") && !mf.Contains("尾部补 1 帧") && !f.Contains("Math.Max(0L,presentationUs-1000)"), "old off-grid hidden tail frame at presentationUs-1000 must be removed");
        Assert(!f.Contains("_presentationUs") && !f.Contains("_stepUs") && !f.Contains("AdvanceTimeline"), "old truncating timeline fields/helpers must be removed");
        Assert(f.Contains("publicintTailHoldFrames=>_tailHoldFrames;"), "TailHoldFrames property must be exposed");
        Assert(f.Contains("publicintOutputFrames=>FedFrames+_tailHoldFrames;"), "OutputFrames property must include tail hold frames");
        Assert(f.Contains("_tailHoldFrames++"), "queueing tail frame must increment count");
        Assert(f.Contains("_encoder.QueueInputBuffer(eosIndex,0,0,presentationUs,MediaCodecBufferFlags.EndOfStream)"), "EOS must use content end timestamp");
        Assert(f.Contains("WriteAudioSamples(_muxer,_audioTrackIndex,_audioEx,_audioSrcTrack,_audioOriginUs,presentationUs,ct)"), "audio trim must account for source origin and content end timestamp");
        Assert(mf.Contains("public void Finish(string? lastFrame, CancellationToken ct)"), "Finish signature must stay unchanged");
    }

    private static void TestVideoServiceWiring()
    {
        string vid = Src("ALHProMobile", "Services", "VideoService.cs");
        string f = Flat(vid);
        Assert(f.Contains("enc.Finish(null,ct);"), "main path Finish call");
        Assert(f.Contains("intcontentFrames=enc.FedFrames;inttailHoldFrames=enc.TailHoldFrames;intoutputFrames=enc.OutputFrames;"), "main path must capture real output frame accounting");
        Assert(f.Contains("时长表:内容{contentFrames}帧+尾保持补{tailHoldFrames}帧={outputFrames}输出帧"), "duration table must include tail hold frame count");
        Assert(f.Contains("LogPhase(\"合帧\",msEncode,outputFrames)"), "encode phase log must report actual output frames");
        Assert(f.Contains("流水线完成:源帧{totalSrc}·输出帧{outputFrames}"), "batch summary must report actual output frames");
        Assert(f.Contains("·{totalSrc}源帧→{outputFrames}输出帧"), "final total log must report actual output frames (not 15 when file has 16)");
        Assert(f.Contains("BoundedFlow.Run<VideoBuffer,VideoPacket>") && f.Contains("enc.FeedBorrowed(") && f.Contains("→{outputFrames}输出帧"), "passthrough path must report actual output frames");
        // 旧日志仅按内容帧计输出（与容器帧数不一致）
        Assert(!f.Contains("·{totalSrc}源帧→{emitted}输出帧"), "stale emitted-only output count must be gone");
        Assert(!f.Contains("流水线完成:源帧{totalSrc}·输出帧{emitted}"), "stale batch emitted-only count must be gone");
        // 去重开关与时间轴时长表逻辑保持
        Assert(f.Contains("DedupSessiondedup=(opt.Dedup?newDedupSession(opt,srcFps):null);"), "dedup off passthrough wiring must remain");
        Assert(f.Contains("span.Append(lastDelta,next.Keep,dedup?.GridStep??1,") &&
               f.Contains("vfrActive?FrameTimebase.TrackTail(") &&
               f.Contains("for(inti=0;i<factor;i++)SubmitEmit(left,tail/factor,i==factor-1);"), "Preserve dropped intervals and distribute the VFR tail over all output slots");
        Assert(f.Contains("enc.Finish(null,ct);") && f.Contains("frame.Planes,packet.Duration,packet.Last,token"), "passthrough Finish call");
        // FrameEncodeSession.Open 的音频参数仍为 input（结构回归依赖）
        foreach (Match m in Regex.Matches(vid, @"FrameEncodeSession\.Open\((?<args>[^;]*?)\)"))
        {
            Assert(m.Groups["args"].Value.Contains("input"), "FrameEncodeSession.Open call must keep audioSource=input");
        }
    }

    private static void TestLogcatUnconditional()
    {
        string dbg = Src("ALHProMobile", "Services", "AppDebug.cs");
        string f = Flat(dbg);
        Assert(dbg.Contains("Android.Util.Log.Debug(\"ALHPro\", line)"), "AppDebug.Log must unconditionally emit ALHPro logcat tag");
        Assert(!Regex.IsMatch(dbg, @"#\s*(if|else|endif)"), "AppDebug must not have #if Release/Debug guard around logcat");
        Assert(f.Contains("publicstaticvoidLogD(stringmsg){Log(msg,LogTarget.Detail);}"), "LogD must route through Log (same logcat path)");
        Assert(dbg.Contains("public static void Log(string msg, LogTarget target = LogTarget.Ui)"), "Log signature");
        Assert(f.Contains("boolvisible=target==LogTarget.Ui||IsWarnOrError(line);") &&
               f.Contains("try{if(visible)Android.Util.Log.Info(\"ALHPro\",line);elseAndroid.Util.Log.Debug(\"ALHPro\",line);}catch{}"), "Release must log visible lines at Info and details at Debug without propagating logcat failures");
    }
}
