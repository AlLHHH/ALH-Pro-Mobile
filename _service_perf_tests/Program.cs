using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Threading;
using ALHProMobile.Services;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ALH.ServicePerfTests;

/// <summary>
/// 独立、可隔离运行的服务层性能/正确性测试。
/// 只读真实生产源码，用 Roslyn 把相关方法原样切出来配最小桩后编译执行（不复制实现、不改 App 工程、不碰共享 bin/obj）。
/// 覆盖：并行转换自检缓存、逐帧日志节流、作业收尾 GPU 网络保留/释放策略（含失败/取消/降级/新作业接手路径）。
/// </summary>
internal static class Program
{
    private static string _root = "";

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        _root = args.Length > 0 ? Path.GetFullPath(args[0]) : FindRoot() ?? "";
        if (_root.Length == 0)
        {
            Console.Error.WriteLine("Cannot locate repo root. Pass it as the first argument.");
            return 2;
        }
        Console.WriteLine("root = " + _root);
        int passed = 0, failed = 0;
        var results = new List<string>();
        void Run(string name, Action body)
        {
            try
            {
                body();
                passed++;
                results.Add("PASS " + name);
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                failed++;
                results.Add("FAIL " + name + ": " + ex.Message);
                Console.WriteLine("[FAIL] " + name + " — " + ex.Message);
            }
        }

        Run("frameLog.throttleCountsAndBoundaries", TestFrameLogThrottle);
        Run("upscale.enhanceConfigLogOncePerConfig", TestEnhanceConfigLogOnce);
        Run("media.parallelVerifyCacheTimingAndInvalidation", TestParallelVerifyCache);
        Run("media.parallelVerifyFailurePathsInjected", TestParallelVerifyFailurePaths);
        Run("video.idleReleasePolicyAndFailurePaths", TestReleaseIdleNetworksPolicy);
        Run("source.wiringInvariants", TestSourceWiring);
        Run("upscale.backendChoiceThreshold", TestUpscaleBackendChoice);
        Run("upscale.speedupContracts", TestUpscaleSpeedupContracts);

        Console.WriteLine();
        Console.WriteLine($"SUMMARY: {passed}/{passed + failed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ───────────────────────── 1) FrameLogThrottle（直接链接的生产源码） ─────────────────────────

    private static void TestFrameLogThrottle()
    {
        // 改前：每一帧一条 AppDebug.LogD（同步 logcat + AutoFlush），300 帧 = 300 次。
        int Simulate(int frames, int intervalMs, out int written, out List<int> loggedFrames, out int returnedSuppressed)
        {
            var throttle = new FrameLogThrottle();
            written = 0;
            loggedFrames = new List<int>();
            returnedSuppressed = 0;
            for (int i = 1; i <= frames; i++)
            {
                long now = (long)(i - 1) * intervalMs;
                if (throttle.ShouldLog(now, i, frames))
                {
                    written++;
                    loggedFrames.Add(i);
                    returnedSuppressed += throttle.TakeSuppressedSinceLog();
                }
            }
            Assert(written == throttle.Written, "Written 计数不一致");
            Assert(throttle.Seen == frames, "Seen 计数不一致");
            Assert(written + throttle.SuppressedTotal == frames, "写入+省略 != 总帧数");
            Assert(returnedSuppressed == throttle.SuppressedTotal, $"省略汇总不一致 {returnedSuppressed} vs {throttle.SuppressedTotal}");
            Assert(loggedFrames.FirstOrDefault() == 1, "首帧未保留");
            Assert(loggedFrames.LastOrDefault() == frames, "末帧未保留");
            for (int k = 1; k < loggedFrames.Count - 1; k++)
            {
                Assert(loggedFrames[k] - loggedFrames[k - 1] >= 10, $"采样间隔过密：{loggedFrames[k - 1]}→{loggedFrames[k]}");
            }
            return written;
        }

        // 300 帧 × 100ms（30 秒，典型 GPU 超分量级）：改前 300 次 → 采样后应显著下降。
        int wFast = Simulate(300, 100, out int written, out var logged, out _);
        Assert(written == wFast && written <= 20, $"300 帧写了 {written} 条，节流不足");
        Console.WriteLine($"    frameLog fast(300 frames@100ms): legacy=300 writes -> new={written} (~{(1.0 - (double)written / 300.0):P0} fewer); frames=[{string.Join(",", logged.Take(8))}…]");

        // 极快帧（20ms）：2 秒时间窗未到，不能每 10 帧刷屏。
        int wTiny = Simulate(150, 20, out int writtenTiny, out _, out _);
        Assert(writtenTiny <= 3, $"150 帧×20ms 写了 {writtenTiny} 条，过快");
        Console.WriteLine($"    frameLog tiny(150 frames@20ms): legacy=150 writes -> new={writtenTiny}");

        // 慢帧（1000ms）：每 10 帧一次采样，不会退化成逐帧写。
        int wSlow = Simulate(25, 1000, out int writtenSlow, out var loggedSlow, out _);
        Assert(writtenSlow <= 4 && loggedSlow.Contains(1) && loggedSlow.Contains(25), $"25 帧×1000ms 写入 {writtenSlow} 条");
        Console.WriteLine($"    frameLog slow(25 frames@1000ms): legacy=25 writes -> new={writtenSlow}; frames=[{string.Join(",", loggedSlow)}]");

        // 精确边界：第 11 帧（已过 10 帧且 ≥2s）必写；第 6 帧（计数不足）不写。
        var boundary = new FrameLogThrottle();
        var boundaryFrames = new List<int>();
        for (int i = 1; i <= 12; i++)
        {
            // 第 1 帧 t=0；其余每帧 200ms（第 11 帧 t=2000ms 正好满足时间窗）
            long now = (i - 1) * 200L;
            if (boundary.ShouldLog(now, i, 12))
            {
                boundaryFrames.Add(i);
                boundary.TakeSuppressedSinceLog();
            }
        }
        Assert(boundaryFrames.Contains(1) && boundaryFrames.Contains(11) && boundaryFrames.Contains(12), $"边界采样帧=[{string.Join(",", boundaryFrames)}]");
        // 输出帧数超过预估值时 frameNo 会被钳在 frameTotal；"末帧必写"不能因此退化成逐帧写。
        int overrunWrites = 0;
        for (int i = 13; i <= 30; i++)
        {
            if (boundary.ShouldLog((i - 1) * 200L, 12, 12))
            {
                overrunWrites++;
                boundary.TakeSuppressedSinceLog();
            }
        }
        Assert(overrunWrites <= 2, $"超出预估的 {18} 帧里写了 {overrunWrites} 条，末帧标记未一次性生效");
        Console.WriteLine($"    frameLog boundary(12 frames@200ms, last=12): frames=[{string.Join(",", boundaryFrames)}]; overrun(18 extra capped frames) writes={overrunWrites}");
    }

    // ───────────────────────── 1b) UpscaleService.LogEnhanceConfigOnce（真实切片） ─────────────────────────

    private static void TestEnhanceConfigLogOnce()
    {
        var cu = Parse("ALHProMobile/Services/UpscaleService.cs");
        var cls = cu.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.Text == "UpscaleService");
        string[] names = { "_enhanceLogLock", "_enhanceLogSeen", "_enhanceLogKey", "LogEnhanceConfigOnce" };
        var body = string.Join("\n", names.Select(n => Member(cls, n)));
        var source = $@"using System;
using System.Collections.Generic;
using System.Threading;
namespace ALHProMobile.Services {{
    public static class AppDebug {{
        public static readonly List<string> Lines = new List<string>();
        public static void LogD(string? s) {{ lock (Lines) Lines.Add(s ?? string.Empty); }}
    }}
    public static class UpscaleService {{
{body}
    }}
}}";
        var asm = CompileSource(source, "EnhanceLogSlice");
        var svc = asm.GetType("ALHProMobile.Services.UpscaleService")!;
        var dbg = asm.GetType("ALHProMobile.Services.AppDebug")!;
        var lines = (List<string>)dbg.GetField("Lines")!.GetValue(null)!;
        var log = svc.GetMethod("LogEnhanceConfigOnce", BindingFlags.NonPublic | BindingFlags.Static)!;
        void Call(int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur)
        {
            try { log.Invoke(null, new object[] { denoise, clarity, sharpen, unsharp, dehaze, detail, deblur }); }
            catch (TargetInvocationException ex) { throw new Exception("LogEnhanceConfigOnce threw: " + (ex.InnerException?.Message ?? ex.Message)); }
        }
        int CountLines() { lock (lines) return lines.Count; }

        // 旧实现：Enhance 每帧执行一次，7 个后处理强度就写 7 条日志；12 帧=84 条同步 LogD。
        for (int i = 0; i < 12; i++) Call(1, 20, 30, 40, 50, 60, 70);
        int same = CountLines();
        Assert(same == 7, $"同配置 12 次调用应只写 7 条（7 个启用强度各一次），实际 {same}");
        Console.WriteLine($"    enhanceLog same config x12 frames: legacy=84 writes -> new={same} writes");

        // 参数变化必须重新输出新强度（不能错误复用旧配置的日志状态）。
        for (int i = 0; i < 12; i++) Call(1, 20, 30, 40, 50, 61, 70);
        int changed = CountLines();
        Assert(changed == 14, $"改 detail=61 后应新增 7 条，实际总 {changed}");
        for (int i = 0; i < 5; i++) Call(1, 20, 30, 40, 50, 61, 70);
        Assert(CountLines() == 14, "改后配置重复调用又写日志");
        Call(0, 0, 0, 0, 0, 0, 0);
        Assert(CountLines() == 14, "全 0 配置不应写强度日志");
        Call(0, 0, 0, 0, 0, 0, 1);
        Assert(CountLines() == 15, "只启用去模糊应只新增 1 条");
        Console.WriteLine("    enhanceLog config change: +7 once (then silent), all-zero no log, single-step +1 new config");
    }

    // ───────────────────────── 2) MediaFrameIO.VerifyParallelConversions（真实切片） ─────────────────────────

    private static void TestParallelVerifyCache()
    {
        var asm = CompileMediaFrameSlice();
        var type = asm.GetType("ALHProMobile.Services.MediaFrameIO") ?? throw new Exception("MediaFrameIO slice type missing");
        var verify = type.GetMethod("VerifyParallelConversions", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("VerifyParallelConversions missing");
        var convParallel = type.GetProperty("ConvParallel", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("ConvParallel missing");
        var convDegrees = type.GetProperty("ConvDegrees", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("ConvDegrees missing");

        ValueTuple<string, bool> Call()
        {
            try
            {
                return (ValueTuple<string, bool>)verify.Invoke(null, null)!;
            }
            catch (TargetInvocationException ex)
            {
                throw new Exception("VerifyParallelConversions threw: " + (ex.InnerException?.Message ?? ex.Message));
            }
        }

        convParallel.SetValue(null, true);
        convDegrees.SetValue(null, 0); // 用默认 Degrees（桩里 RifeThreads=4 => 4 路）

        var sw = Stopwatch.StartNew();
        var first = Call();
        sw.Stop();
        double firstMs = sw.Elapsed.TotalMilliseconds;
        Assert(first.Item2 && first.Item1.Contains("逐字节一致"), "首次校验未通过：" + first.Item1);

        var sw2 = Stopwatch.StartNew();
        var second = Call();
        var third = Call();
        sw2.Stop();
        double cachedAvgMs = sw2.Elapsed.TotalMilliseconds / 2.0;
        Assert(second.Item2 && second.Item1.Contains("后续作业直接复用"), "第二次未命中缓存：" + second.Item1);
        Assert(third.Item2 && third.Item1.Contains("后续作业直接复用"), "第三次未命中缓存：" + third.Item1);
        Assert(cachedAvgMs <= Math.Max(10.0, firstMs * 0.25), $"缓存命中耗时不够低 first={firstMs:0.###}ms cachedAvg={cachedAvgMs:0.###}ms");
        Console.WriteLine($"    parallelVerify: first={firstMs:0.#}ms (heavy) -> cached avg={cachedAvgMs:0.###}ms ×2; speedup ≈{firstMs / Math.Max(0.0001, cachedAvgMs):0}x");
        Console.WriteLine("    cached text: " + second.Item1);

        // 开关切到串行 → 不应误报复用，应明确说明未启用；再开回来必须重新真跑（缓存已失效）。
        convParallel.SetValue(null, false);
        var serial = Call();
        Assert(serial.Item2 && serial.Item1.Contains("未启用转换并行"), "串行回退文案异常：" + serial.Item1);
        convParallel.SetValue(null, true);
        sw.Restart();
        var afterToggle = Call();
        sw.Stop();
        double afterToggleMs = sw.Elapsed.TotalMilliseconds;
        Assert(afterToggle.Item2 && !afterToggle.Item1.Contains("后续作业直接复用") && afterToggle.Item1.Contains("逐字节一致"), "开关恢复后未重新校验：" + afterToggle.Item1);
        Assert(afterToggleMs > cachedAvgMs, $"开关恢复后耗时应回到真实校验量级 cached={cachedAvgMs:0.###}ms afterToggle={afterToggleMs:0.###}ms");
        Console.WriteLine($"    parallelVerify after ConvParallel false→true: re-ran in {afterToggleMs:0.#}ms (cache invalidated)");

        // 并行度变化（ConvDegrees）不属于同一校验条件，必须重新校验并用新路数。
        convDegrees.SetValue(null, 3);
        var afterDegrees = Call();
        Assert(afterDegrees.Item2 && afterDegrees.Item1.Contains("3 路") && !afterDegrees.Item1.Contains("后续作业直接复用"), "度数变化后未重新校验：" + afterDegrees.Item1);
        var cachedDegrees = Call();
        Assert(cachedDegrees.Item1.Contains("后续作业直接复用"), "度数变化后的二次调用未命中缓存");
        Console.WriteLine("    parallelVerify after ConvDegrees 0→3: re-ran with 3-lane proof, then cached again");
    }

    private static void TestParallelVerifyFailurePaths()
    {
        // 隔离故障注入：只改测试切片里的判定/抛错一行，真实生产缓存/回退逻辑原样编译执行。
        void RunFault(string mode, string expectPassedText, string expectFallbackText)
        {
            var asm = CompileMediaFrameSlice(mode);
            var type = asm.GetType("ALHProMobile.Services.MediaFrameIO")!;
            var verify = type.GetMethod("VerifyParallelConversions", BindingFlags.Public | BindingFlags.Static)!;
            var convParallel = type.GetProperty("ConvParallel", BindingFlags.Public | BindingFlags.Static)!;
            var verifiedCpus = type.GetField("_parallelVerifiedCpus", BindingFlags.NonPublic | BindingFlags.Static)!;
            ValueTuple<string, bool> Call()
            {
                try { return (ValueTuple<string, bool>)verify.Invoke(null, null)!; }
                catch (TargetInvocationException ex) { throw new Exception("faulted verify threw: " + (ex.InnerException?.Message ?? ex.Message)); }
            }
            convParallel.SetValue(null, true);
            var first = Call();
            Assert(!first.Item2 && first.Item1.Contains(expectPassedText), $"[{mode}] 首次故障未按失败返回：{first.Item1}");
            Assert((bool)convParallel.GetValue(null)! == false, $"[{mode}] 失败后 ConvParallel 未自动关闭（应退回串行）");
            Assert((int)verifiedCpus.GetValue(null)! == -1, $"[{mode}] 失败后仍残留通过缓存");
            var second = Call();
            Assert(second.Item2 && second.Item1.Contains(expectFallbackText), $"[{mode}] 失败后再次调用未走串行回退：{second.Item1}");
            // 再次打开并行必须重新校验并再次失败，不能把上次失败/上次成功错误复用。
            convParallel.SetValue(null, true);
            var third = Call();
            Assert(!third.Item2 && third.Item1.Contains(expectPassedText) && !third.Item1.Contains("后续作业直接复用"), $"[{mode}] 重开并行未重新校验：{third.Item1}");
            Console.WriteLine($"    parallelVerify fault[{mode}]: first=FAIL → auto serial; second=serial fallback; re-enable=re-verify FAIL (no cached pass, no persisted failure)");
        }
        RunFault("mismatch", "发现不一致", "未启用转换并行");
        RunFault("throw", "并行一致性自检失败", "未启用转换并行");
    }

    private static Assembly CompileMediaFrameSlice(string? fault = null)
    {
        var cu = Parse("ALHProMobile/Services/MediaFrameIO.cs");
        var mf = cu.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.Text == "MediaFrameIO");
        var colorMat = mf.Members.OfType<StructDeclarationSyntax>().First(s => s.Identifier.Text == "ColorMat").ToFullString();
        string[] names =
        {
            "_convParallel", "_parallelVerifyLock", "_parallelVerifiedCpus", "_parallelVerifiedDegrees", "_parallelVerifiedText",
            "ConvParallel", "ConvDegrees", "Degrees", "RunRows", "YuvRowsToBgra", "YuvRowsDispatch",
            "NativePackedYuv", "Yuv420FromPixels", "VerifyParallelConversions", "MaxDiff"
        };
        var verifySource = Member(mf, "VerifyParallelConversions");
        if (fault == "mismatch")
        {
            Assert(verifySource.Contains("if (num8 == 0L)"), "故障注入点 mismatch 丢失");
            verifySource = verifySource.Replace("if (num8 == 0L)", "if (num8 < 0L)");
        }
        else if (fault == "throw")
        {
            const string anchor = "long num8 = Math.Max(num5, Math.Max(num6, num7));";
            Assert(verifySource.Contains(anchor), "故障注入点 throw 丢失");
            verifySource = verifySource.Replace(anchor, anchor + "\n\t\t\t\tthrow new InvalidOperationException(\"injected fault\");");
        }
        var members = string.Join("\n", names.Where(n => n != "VerifyParallelConversions").Select(n => Member(mf, n))) + "\n" + verifySource;
        var source = $@"using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Android.Media;

namespace Android.Media {{
    public class MediaFormat {{
        public void SetInteger(string key, int value) {{ }}
    }}
}}

namespace ALHProMobile.Services {{
    public static class AppDebug {{ public static void Log(string s) {{ }} }}
    public static class DeviceCapabilities {{
        public static int RifeThreads => 4;
    }}

    public static class MediaFrameIO {{
{colorMat}
{members}
    }}
}}";
        return CompileSource(source, "MediaFrameSlice", "PlaneLayout.cs", "PixFastNative.cs");
    }

    // ───────────────────────── 3) VideoService.ReleaseIdleNetworks（真实切片 + 计数桩） ─────────────────────────

    private static void TestReleaseIdleNetworksPolicy()
    {
        var asm = CompileReleaseSlice();
        var svc = asm.GetType("ALHProMobile.Services.VideoService") ?? throw new Exception("VideoService slice missing");
        var release = svc.GetMethod("ReleaseIdleNetworks", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("ReleaseIdleNetworks missing");
        var fresh = svc.GetMethod("ReleaseIdleNetworksFresh", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("ReleaseIdleNetworksFresh missing");
        var graceField = svc.GetField("IdleReleaseGraceMs", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("IdleReleaseGraceMs missing");

        var ups = asm.GetType("ALHProMobile.Services.UpscaleService")!;
        var rife = asm.GetType("ALHProMobile.Services.RifeService")!;
        var q = asm.GetType("ALHProMobile.Services.VideoJobQueue")!;
        var dbg = asm.GetType("ALHProMobile.Services.AppDebug")!;

        int UpsResets() => (int)ups.GetField("Resets")!.GetValue(null)!;
        int RifeResets() => (int)rife.GetField("Resets")!.GetValue(null)!;
        void SetBool(Type t, string field, bool value) => t.GetField(field)!.SetValue(null, value);
        void SetInt(Type t, string field, int value) => t.GetField(field)!.SetValue(null, value);
        void ResetCounts()
        {
            SetInt(ups, "Resets", 0);
            SetInt(rife, "Resets", 0);
            SetBool(ups, "AnyInFlight", false);
            SetBool(ups, "HasGpuFailure", false);
            SetBool(ups, "HasNpuFailure", false);
            SetBool(rife, "AnyInFlight", false);
            SetBool(rife, "IsBackendDegraded", false);
            SetBool(q, "IsBusy", false);
            SetInt(q, "PendingCount", 0);
            lock (DbgLines(dbg)) DbgLines(dbg).Clear();
        }
        List<string> Logs() { lock (DbgLines(dbg)) return DbgLines(dbg).ToList(); }
        void Invoke(MethodInfo m, params object[] args)
        {
            try { m.Invoke(null, args); }
            catch (TargetInvocationException ex) { throw new Exception(m.Name + " threw: " + (ex.InnerException?.Message ?? ex.Message)); }
        }
        void WaitUntil(Func<bool> cond, string what, int timeoutMs = 2000)
        {
            var sw = Stopwatch.StartNew();
            while (!cond())
            {
                if (sw.ElapsedMilliseconds > timeoutMs) throw new Exception("等待超时：" + what + $" (ups={UpsResets()}, rife={RifeResets()})");
                Thread.Sleep(10);
            }
        }
        // Control only the delay. Run the real lock, scheduling, busy checks
        // and reset code. Scheduler jitter must not consume a 60 ms test window.
        var delays = new System.Collections.Concurrent.BlockingCollection<(int Ms, TaskCompletionSource<bool> Tick)>();
        Func<int, Task> delay = ms =>
        {
            var tick = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            delays.Add((ms, tick));
            return tick.Task;
        };
        svc.GetField("TestDelay")!.SetValue(null, delay);
        Action NextDelay(int expected)
        {
            Assert(delays.TryTake(out var item, 5000), "idle timer was not scheduled");
            Assert(item.Ms == expected, $"idle delay {item.Ms}, expected {expected}");
            return () => item.Tick.SetResult(true);
        }
        void ExpectReleased()
        {
            WaitUntil(() => UpsResets() == 1 && RifeResets() == 1 &&
                Logs().Count(l => l.Contains("队列空闲，释放")) == 1, "单次空闲回收", 5000);
            Assert(delays.Count == 0, "extra release timer after reset");
        }

        graceField.SetValue(null, 60);

        // ---- 场景 A：3 个排队作业连续跑（batch） ----
        // 旧行为：每个作业 finally 都立即 ResetSession -> 3 次重置（每次都要重新 GPU 探测/建网）。
        ResetCounts();
        SetBool(q, "IsBusy", true); SetInt(q, "PendingCount", 2);
        Invoke(release);                         // job1 结束，队列还剩 2 个
        Assert(UpsResets() == 0 && RifeResets() == 0, "队列有后续作业时不应立刻 ResetSession");
        NextDelay(60)();
        var tick = NextDelay(60);
        SetInt(q, "PendingCount", 1);
        Invoke(release);                         // job2 结束，还剩 1 个
        Assert(UpsResets() == 0 && RifeResets() == 0, "队列仍有后续作业时不应立刻 ResetSession");
        SetInt(q, "PendingCount", 0); SetBool(q, "IsBusy", false);
        Invoke(release);                         // job3 结束，队列空了 → 进入空闲宽限
        Assert(UpsResets() == 0 && RifeResets() == 0, "空闲宽限期内不应立刻重置（允许下一作业复用）");
        tick();
        ExpectReleased();
        Assert(UpsResets() == 1 && RifeResets() == 1, "空闲释放不应重复触发");

        Assert(Logs().Any(l => l.Contains("队列空闲，释放")), "缺少空闲释放日志");
        Console.WriteLine($"    release batch(3 queued jobs): legacy=3 immediate resets -> new=0 between jobs, 1 after idle; GPU probe/rebuild windows: 3 → 1 (reset calls per service 3 → 1)");

        // ---- 场景 B：宽限期内新作业接手；定时器不能提前破坏网络，且新作业结束后仍要释放 ----
        ResetCounts();
        graceField.SetValue(null, 80);
        Invoke(release);
        tick = NextDelay(80);
        SetBool(q, "IsBusy", true);
        tick();
        NextDelay(80)();
        tick = NextDelay(80);
        Assert(UpsResets() == 0 && RifeResets() == 0, "新作业运行期间空闲定时器误重置网络");
        Assert(Logs().Count(l => l.Contains("队列空闲，释放")) == 0, "新作业运行期间误报已释放");
        SetBool(q, "IsBusy", false);             // 新作业结束（真实路径会再调 ReleaseIdleNetworks，这里保持已有定时器继续等）
        Invoke(release);
        tick();
        ExpectReleased();
        Console.WriteLine("    release new-job-within-grace: 0 resets during handoff; resets once after new job ends and grace elapses");

        // ---- 场景 C：外部（图片页）正在推理时不抢网；之后再空闲能正常释放 ----
        ResetCounts();
        graceField.SetValue(null, 60);
        SetBool(ups, "AnyInFlight", true);
        Invoke(release);
        Assert(UpsResets() == 0 && RifeResets() == 0, "其它调用方 in-flight 时不应 ResetSession");
        Assert(!(bool)svc.GetField("_idleReleaseScheduled", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!,
            "外部推理占用时不应启动回收计时");
        SetBool(ups, "AnyInFlight", false);
        Invoke(release);
        NextDelay(60)();
        ExpectReleased();
        Console.WriteLine("    release with external in-flight user: skipped safely, then released after idle");

        // ---- 场景 D：GPU 探测失败/补帧降级/作业失败/取消 → 立即 Fresh 重置，绝不把故障状态带到下一作业 ----
        ResetCounts();
        graceField.SetValue(null, 5000); // 故意设很长：能立即重置说明走的是 Fresh 路径而不是宽限定时器
        SetInt(q, "PendingCount", 2);
        SetBool(ups, "HasGpuFailure", true);
        Invoke(release);
        Assert(UpsResets() == 1 && RifeResets() == 1, "超分 GPU 探测失败后应立即重置，不保留故障会话");
        Assert(Logs().Any(l => l.Contains("NPU/GPU 降级或失败")), "缺少 GPU 降级立即释放日志");

        ResetCounts();
        SetInt(q, "PendingCount", 2);
        SetBool(ups, "HasNpuFailure", true);
        Invoke(release);
        Assert(UpsResets() == 1 && RifeResets() == 1, "NPU failure should discard both sessions immediately");

        ResetCounts();
        SetInt(q, "PendingCount", 2);
        SetBool(rife, "IsBackendDegraded", true);
        Invoke(release);
        Assert(UpsResets() == 1 && RifeResets() == 1, "补帧后端降级后应立即重置，避免 _forceCpu 被下一作业继承");
        Assert(Logs().Any(l => l.Contains("NPU/GPU 降级或失败")), "缺少降级日志");

        ResetCounts();
        SetInt(q, "PendingCount", 2);
        Invoke(fresh, "作业失败");
        Assert(UpsResets() == 1 && RifeResets() == 1, "作业失败后的 Fresh 收尾应立即重置");
        Assert(Logs().Any(l => l.Contains("作业失败") && l.Contains("重置当前会话")), "缺少失败重置日志");

        ResetCounts();
        SetInt(q, "PendingCount", 2);
        Invoke(fresh, "任务已取消");
        Assert(UpsResets() == 1 && RifeResets() == 1, "任务取消后的 Fresh 收尾应立即重置");
        Console.WriteLine("    release failure/degraded/cancel: immediate reset (no warm-session reuse of GPU failure; no persistent failure cache)");

        ResetCounts();
        Type memory = asm.GetType("ALHProMobile.Services.MemoryGuard")!;
        var runs = svc.GetField("_inferenceRuns", BindingFlags.NonPublic | BindingFlags.Static)!;
        SetBool(memory, "Constrained", true);
        runs.SetValue(null, 1);
        Invoke(release);
        Assert(UpsResets() == 0 && RifeResets() == 0, "must not trim between two pairs in one clip");
        runs.SetValue(null, 0);
        Invoke(release);
        Assert(UpsResets() == 1 && RifeResets() == 1 && Logs().Any(l => l.Contains("内存压力")), "trim idle networks under pressure");
        SetBool(memory, "Constrained", false);

        // ---- 场景 E：同一次空闲只排一个定时器（防抖） ----
        ResetCounts();
        graceField.SetValue(null, 60);
        Invoke(release);
        Invoke(release);
        Invoke(release);
        NextDelay(60)();
        ExpectReleased();
        Assert(UpsResets() == 1 && RifeResets() == 1, "多次调用 ReleaseIdleNetworks 不应叠加释放");
        Console.WriteLine("    release debounce(3 calls): 1 reset cycle");
    }

    private static List<string> DbgLines(Type dbg) => (List<string>)dbg.GetField("Lines")!.GetValue(null)!;

    private static Assembly CompileReleaseSlice()
    {
        var cu = Parse("ALHProMobile/Services/VideoService.cs");
        var cls = cu.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.Text == "VideoService");
        string[] fields = { "_idleReleaseLock", "_idleReleaseScheduled", "_inferenceRuns", "IdleReleaseGraceMs" };
        string[] methods = { "ReleaseIdleNetworks", "ReleaseIdleNetworksFresh", "TrimIdleInference" };
        var body = string.Join("\n", fields.Select(f => Member(cls, f)).Concat(methods.Select(m => Member(cls, m))));
        Assert(Count(body, "Task.Delay(graceMs)") == 1, "missing idle delay");
        body = body.Replace("Task.Delay(graceMs)", "TestDelay(graceMs)");
        var source = $@"using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services {{
    public static class AppDebug {{
        public static readonly List<string> Lines = new List<string>();
        public static void LogD(string? s) {{ lock (Lines) Lines.Add(s ?? string.Empty); }}
    }}
    public static class UpscaleService {{
        public static bool AnyInFlight;
        public static bool HasGpuFailure, HasNpuFailure;
        public static int Resets;
        public static void ResetSession() {{ Interlocked.Increment(ref Resets); HasGpuFailure = HasNpuFailure = false; }}
    }}
    public static class RifeService {{
        public static bool AnyInFlight;
        public static bool IsBackendDegraded;
        public static int Resets;
        public static void ResetSession() {{ Interlocked.Increment(ref Resets); IsBackendDegraded = false; }}
    }}
    public static class VideoJobQueue {{
        public static volatile bool IsBusy;
        public static volatile int PendingCount;
        public static bool HasWork => IsBusy || PendingCount > 0;
    }}
    public static class DeviceCapabilities {{
        public static class Tier {{ public const int RamMB = 4096; }}
    }}
    public static class MemoryGuard {{
        public static bool Constrained;
    }}
    public static class VideoService {{
        public static Func<int, Task> TestDelay;
{body}
    }}
}}";
        return CompileSource(source, "ReleaseSlice");
    }

    // ───────────────────────── 4) 生产源码接线/未动算法约束（AST/文本断言） ─────────────────────────

    private static void TestSourceWiring()
    {
        var vid = Read("ALHProMobile/Services/VideoService.cs");
        var mf = Read("ALHProMobile/Services/MediaFrameIO.cs");
        var ups = Read("ALHProMobile/Services/UpscaleService.cs");
        var rife = Read("ALHProMobile/Services/RifeService.cs");
        var throttle = Read("ALHProMobile/Services/FrameLogThrottle.cs");

        // 逐帧日志调用点统一为一个，且都经过节流器；进度上报与总/批均值日志仍在。
        Assert(Count(vid, "frameLog.ShouldLog(") == 1, "逐帧日志节流调用点数不是 1");
        Assert(Count(vid, "frameLog.TakeSuppressedSinceLog()") == 1, "省略帧数汇总调用点数不是 1");
        Assert(!vid.Contains("AppDebug.LogD($\"超分 {frameNo}/{frameTotal}", StringComparison.Ordinal), "仍有未节流的超分逐帧日志");
        Assert(!vid.Contains("AppDebug.LogD($\"增强 {frameNo}/{frameTotal}", StringComparison.Ordinal), "仍有未节流的增强逐帧日志");
        Assert(vid.Contains("[帧采样] 总计 {frameLog.Seen} 帧，记录 {frameLog.Written} 条，省略 {frameLog.SuppressedTotal} 条", StringComparison.Ordinal), "缺少帧日志节流合计");
        Assert(vid.Contains("progress?.Report((pct, $\"{stage} 第{current}帧/共{totalEstSafe}帧\"));", StringComparison.Ordinal), "逐帧进度上报被误删");
        Assert(vid.Contains("复用相同帧 {reuseHits}/{emitted}", StringComparison.Ordinal) && vid.Contains("流水线完成: 源帧", StringComparison.Ordinal), "批/阶段汇总诊断日志被误删");
        string enhanceBody = Method(ups, "Enhance");
        Assert(enhanceBody.Contains("LogEnhanceConfigOnce(denoise, clarity, sharpen, unsharp, dehaze, detail, deblur);", StringComparison.Ordinal), "Enhance 未调用按配置去重的强度日志");
        Assert(!enhanceBody.Contains("AppDebug.LogD(", StringComparison.Ordinal), "Enhance 内仍有逐帧同步 AppDebug.LogD");
        Assert(Count(Method(ups, "LogEnhanceConfigOnce"), "AppDebug.LogD(") == 7, "强度日志应覆盖 7 个后处理参数");

        // 作业收尾调用链：失败/取消走 Fresh，成功走可复用宽限；structural 依赖的 ReleaseIdleNetworks() 仍在。
        Assert(vid.Contains("if (jobFailed || ct.IsCancellationRequested)", StringComparison.Ordinal), "缺少失败/取消分支");
        Assert(vid.Contains("ReleaseIdleNetworksFresh(jobFailed ? \"作业失败\" : \"任务已取消\");", StringComparison.Ordinal), "失败/取消未走 Fresh 重置");
        Assert(Count(vid, "ReleaseIdleNetworks();") >= 1, "外层 finally 的 ReleaseIdleNetworks() 调用丢失");
        Assert(vid.Contains("UpscaleService.HasGpuFailure || UpscaleService.HasNpuFailure || RifeService.IsBackendDegraded", StringComparison.Ordinal), "缺少降级/失败检测");
        Assert(vid.Contains("VideoJobQueue.HasWork", StringComparison.Ordinal) && vid.Contains("if (!busy)", StringComparison.Ordinal), "缺少队列待处理时保留网络分支");
        var releaseMethod = Method(vid, "ReleaseIdleNetworks");
        Assert(releaseMethod.Contains("UpscaleService.ResetSession()", StringComparison.Ordinal) && releaseMethod.Contains("RifeService.ResetSession()", StringComparison.Ordinal), "ReleaseIdleNetworks 内缺少 ResetSession 调用（兼容旧结构断言）");

        // 自检缓存：只缓存成功；失败/开关/度数变化清空或重算。
        Assert(mf.Contains("_parallelVerifiedCpus == cpus && _parallelVerifiedDegrees == degrees && _parallelVerifiedText.Length > 0", StringComparison.Ordinal), "缺少成功校验缓存命中条件");
        Assert(mf.Contains("后续作业直接复用", StringComparison.Ordinal), "缺少缓存复用文案");
        Assert(Count(mf, "_convParallel = false;") >= 2, "失败/异常路径未把并行关掉");
        Assert(Count(mf, "_parallelVerifiedCpus = -1;") >= 3, "失败/开关切换未清空校验缓存");
        Assert(mf.Contains("_parallelVerifiedDegrees = -1;", StringComparison.Ordinal), "失败/开关切换未清空度数校验缓存");
        var verify = Method(mf, "VerifyParallelConversions");
        Assert(verify.Contains("_parallelVerifiedCpus = cpus;", StringComparison.Ordinal) && verify.Contains("num8 == 0L", StringComparison.Ordinal), "只有零误差才应写入通过缓存");
        Assert(!mf.Contains("ConvParallel = false;", StringComparison.Ordinal), "VerifyParallelConversions 内不应绕回 setter 造成锁重入/漏清缓存");

        // GPU 失败/降级状态仅作内存标志，ResetSession 清掉；没有落盘持久化。
        Assert(ups.Contains("public static bool HasGpuFailure => _gpuGateDead;", StringComparison.Ordinal), "UpscaleService 缺少 HasGpuFailure");
        Assert(ups.Contains("_gpuGateDead = true;", StringComparison.Ordinal) && ups.Contains("_gpuGateDead = false;", StringComparison.Ordinal), "_gpuGateDead 未设置/清理");
        Assert(rife.Contains("public static bool IsBackendDegraded", StringComparison.Ordinal) && rife.Contains("return _forceCpu || _ncnnBroken;", StringComparison.Ordinal), "RifeService 缺少 IsBackendDegraded");
        Assert(!Regex.IsMatch(ups + rife, @"Preferences\.Default\.(Set|Get)\([^)]*(gpu|probe|dead|degrad)", RegexOptions.IgnoreCase), "探测失败状态被持久化到设置");
        var vidTree = Parse("ALHProMobile/Services/VideoService.cs");
        var process = vidTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "ProcessCoreAsync");
        var outerFinally = process?.Body?.Statements.OfType<TryStatementSyntax>().Select(t => t.Finally).FirstOrDefault(f => f != null)?.ToString() ?? "";
        Assert(process!.ToString().Contains("using var activeRun = new InferenceRun();") &&
               vid.Contains("lock (_idleReleaseLock) _inferenceRuns--;") && outerFinally.Contains("_inferenceRuns == 1") &&
               outerFinally.Contains("ReleaseAfterVideo();"), "release only after the last active inference run");
        Assert(outerFinally.Contains("ReleaseIdleNetworksFresh(", StringComparison.Ordinal) && outerFinally.Contains("jobFailed || ct.IsCancellationRequested", StringComparison.Ordinal), "外层 finally 缺少失败/取消立即释放分支");

        // 保留网络期间命中缓存即提前 return，不进入 GPU 探测/建网；这正是“少一次 ResetSession 就少一轮探测”的代码依据。
        var getRunner = Method(ups, "GetRunnerAsync");
        int upCached = Math.Min(IndexOf(getRunner, "if (_runnerX2 != null && _runnerX2Key == runnerKey && !_runnerX2.NeedsReselect)"), IndexOf(getRunner, "else if (_runner != null && _runnerKey == runnerKey && !_runner.NeedsReselect)"));
        int upProbe = IndexOf(getRunner, "GpuQualify.MakeInput(num, num)");
        Assert(upCached > 0 && upProbe > upCached, "超分 GetRunnerAsync 未在探测前命中缓存");
        var getNcnn = Method(rife, "GetNcnn");
        int rifeCached = IndexOf(getNcnn, "if (_ncnn != null)");
        int rifeProbe = IndexOf(getNcnn, "QualifyGpu(");
        Assert(rifeCached > 0 && rifeProbe > rifeCached, "补帧 GetNcnn 未在探测前命中缓存");
        Assert(rife.Contains("_retired.Add(_ncnn);", StringComparison.Ordinal) && rife.Contains("_ncnn = null;", StringComparison.Ordinal), "RifeService 清理网络路径缺失");

        // 未改去重/补帧算法关键入口。
        Assert(vid.Contains("DedupFrames(", StringComparison.Ordinal) && vid.Contains("private static async Task ProcessCoreAsync", StringComparison.Ordinal), "VideoService 关键入口缺失");
        Assert(rife.Contains("private static bool QualifyGpu(", StringComparison.Ordinal) && rife.Contains("private static NcnnNet GetNcnn(CancellationToken ct, bool fullOnly = false)", StringComparison.Ordinal), "RifeService 探测入口缺失");
        Assert(rife.Contains("public static void BeginRun(int model = -1, int quality = -1)", StringComparison.Ordinal), "RifeService BeginRun 缺失");
        Assert(throttle.Contains("每 10 帧且间隔 ≥ 2 秒", StringComparison.Ordinal), "节流说明缺失");
        Console.WriteLine("    source wiring: shared throttled frame log, release/branch/failure flags/cache guards and algorithm entrypoints all intact");
    }

    // ───────────────────────── 5) build 49 超分提速行为/接线测试 ─────────────────────────

    private static void TestUpscaleBackendChoice()
    {
        var ups = Read("ALHProMobile/Services/UpscaleService.cs");
        Assert(ups.Contains("GpuSpeedupThreshold = 1.08;") && ups.Contains("VideoGpuSpeedupThreshold = 0.98;") &&
            ups.Contains("GpuQualify.PreferGpuVideo(cpuMs1, cpuMs2, gpuMs1, gpuMs2, threshold)") &&
            ups.Contains("GpuQualify.PreferGpu(cpuMs1, cpuMs2, gpuMs1, gpuMs2, GpuSpeedupThreshold)"), "two-sample backend wiring");
        bool Photo(double cpu, double gpu) => GpuQualify.PreferGpu(cpu, cpu, gpu, gpu, 1.08);
        bool Video(double cpu, double gpu) => GpuQualify.PreferGpuVideo(cpu, cpu, gpu, gpu, 0.98);
        Assert(!Photo(107, 100) && Photo(108, 100) && Photo(200, 100), "photo crossover at 1.08x");
        Assert(!GpuQualify.PreferGpu(200, 99, 100, 100, 1.08), "photo requires two wins");
        Assert(!Video(97, 100) && Video(98, 100), "video crossover at 0.98x");
        Assert(!GpuQualify.PreferGpuVideo(200, 100, 100, 106, 0.98), "video rejects a slow outlier");
        foreach (double bad in new[] { 0, -1, double.NaN, double.PositiveInfinity })
            Assert(!Photo(bad, 100) && !Photo(100, bad) && !Video(bad, 100) && !Video(100, bad),
                "invalid timing must never select GPU");
    }

    private static void TestUpscaleSpeedupContracts()
    {
        var ups = Read("ALHProMobile/Services/UpscaleService.cs");
        var upsTree = Parse("ALHProMobile/Services/UpscaleService.cs");
        var upCls = upsTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.Text == "UpscaleService");
        var getRunner = Method(ups, "GetRunnerAsync");
        var ncnnForSize = Method(File.ReadAllText(Path.Combine(_root, "ALHProMobile/Services/UpscaleService.cs")), "NcnnForSize");
        var vid = Read("ALHProMobile/Services/VideoService.cs");
        var proc = Method(vid, "ProcessCoreAsync");
        var ncnnNet = Read("ALHProMobile/Services/NcnnNet.cs");
        var ncnnNative = Read("ALHProMobile/Services/NcnnNative.cs");
        var pipeCache = Read("ALHProMobile/Services/NcnnPipelineCache.cs");

        // P0-1: 重活必须在 Task.Run 内，不得在 GetRunnerAsync 的 await 前同步执行。
        int taskRunAt = IndexOf(getRunner, "Task.Run(() => BuildRunnerAsync(), ct)");
        int ensureAt = IndexOf(getRunner, "MobileModels.EnsureAsync");
        int probeAt = IndexOf(getRunner, "GpuQualify.MakeInput(num, num)");
        Assert(taskRunAt > 0 && ensureAt > taskRunAt && probeAt > taskRunAt, "GetRunnerAsync 的模型 Ensure/探针未移入 Task.Run");
        Assert(getRunner.Contains("ConfigureAwait(continueOnCapturedContext: false)", StringComparison.Ordinal), "GetRunnerAsync 缺少 ConfigureAwait(false)");
        Assert(upCls.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "BuildBackendCacheKey")
               && upCls.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "LoadBackendCache")
               && upCls.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "SaveBackendCacheEntry"),
               "UpscaleService 缺少后端缓存 key/读写方法");
        Assert(ups.Contains("upscale_backend_cache.txt", StringComparison.Ordinal) && ups.Contains("ALHUPX6", StringComparison.Ordinal), "后端缓存文件/格式版本缺失");
        var cacheKey = Method(ups, "BuildBackendCacheKey");
        Assert(getRunner.Contains("ComputeFileFingerprint(ncnnParam)") && getRunner.Contains("ComputeFileFingerprint(text)") &&
               cacheKey.Contains("Append(paramFingerprint)") && cacheKey.Contains("Append(binFingerprint)") &&
               cacheKey.Contains("TryGetNcnnLibFingerprint()") && cacheKey.Contains("Build.Hardware") &&
               cacheKey.Contains("Build.VERSION.SdkInt") && cacheKey.Contains("Append(appVersion)") &&
               cacheKey.Contains("Append(DeviceCapabilities.NcnnThreads)"), "后端缓存 key 未覆盖模型哈希/设备/ncnn/版本/线程数");
        Assert(ups.Contains("超分后端缓存命中", StringComparison.Ordinal) && ups.Contains("超分后端实测: GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms → 选", StringComparison.Ordinal), "缺少后端缓存/实测日志");
        Assert(!ups.Contains("Preferences.Default.Get(\"", StringComparison.Ordinal) && !ups.Contains("Preferences.Default.Set(\"", StringComparison.Ordinal), "UpscaleService 不应把后端缓存写进 Preferences");
        Assert(getRunner.Contains("GPU 探针不可用", StringComparison.Ordinal) && getRunner.Contains("useGpu: false", StringComparison.Ordinal), "GPU 探针失败未回退 CPU");

        // P1-1: 共享/持久化 PipelineCache 接线
        Assert(ncnnForSize.Contains("useSharedPipelineCache: true", StringComparison.Ordinal), "NcnnForSize 未启用共享 PipelineCache");
        Assert(getRunner.Contains("useSharedPipelineCache: true", StringComparison.Ordinal), "GPU 探针 Net 未启用共享 PipelineCache");
        Assert(ncnnNet.Contains("bool useSharedPipelineCache = false", StringComparison.Ordinal) && ncnnNet.Contains("NcnnPipelineCache.GetOrCreate()", StringComparison.Ordinal)
               && ncnnNet.Contains("NcnnPipelineCache.Save()", StringComparison.Ordinal), "NcnnNet 未接入共享 PipelineCache");
        Assert(ncnnNative.Contains("ncnn_pipelinecache_create", StringComparison.Ordinal) && ncnnNative.Contains("ncnn_option_set_pipeline_cache", StringComparison.Ordinal)
               && ncnnNative.Contains("ncnn_pipelinecache_load", StringComparison.Ordinal) && ncnnNative.Contains("ncnn_pipelinecache_save", StringComparison.Ordinal), "NcnnNative 缺少 PipelineCache 绑定");
        Assert(pipeCache.Contains("ncnn_pipelinecache_load", StringComparison.Ordinal) && pipeCache.Contains("ncnn_pipelinecache_save", StringComparison.Ordinal)
               && pipeCache.Contains("TryDelete", StringComparison.Ordinal) && pipeCache.Contains("MaxCacheBytes", StringComparison.Ordinal), "NcnnPipelineCache 缺少加载/保存/损坏回退");

        var compare = proc.IndexOf("source.SamePixels(previousInput)", StringComparison.Ordinal);
        var render = proc.IndexOf("UpscaleService.RenderVideoFrameAsync(source.Bitmap", StringComparison.Ordinal);
        Assert(compare > 0 && render > compare && proc.Contains("previousOutput.Retain()"), "Exact reuse before model");
        Assert(proc.Contains("MaxReuseBitmapBytes") && proc.Contains("previousInput?.Dispose()") && proc.Contains("previousOutput?.Dispose()"), "Bounded cached references");
        Assert(proc.Contains("previousInput = source.Retain()") && proc.Contains("previousOutput = rendered.Retain()") &&
            Read("ALHProMobile/Services/VideoBuffer.cs").Contains(".SequenceEqual("), "Previous frame byte comparison");
        Console.WriteLine("    speedup contracts: Task.Run probe/cache key+file+logs/CPU fallback/pipeline cache/memPipe reuse+dispose all wired");
    }

    // ───────────────────────── helpers ─────────────────────────

    private static SyntaxTree Parse(string relative)
    {
        var path = Path.Combine(_root, relative);
        return CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.CSharp12), path);
    }

    private static string Read(string relative) => File.ReadAllText(Path.Combine(_root, relative));

    private static string Member(ClassDeclarationSyntax cls, string name)
    {
        foreach (var m in cls.Members)
        {
            string? n = m switch
            {
                MethodDeclarationSyntax x => x.Identifier.Text,
                PropertyDeclarationSyntax x => x.Identifier.Text,
                FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
                _ => null
            };
            if (n == name) return m.ToFullString();
        }
        throw new Exception($"{cls.Identifier.Text} 缺少成员 {name}");
    }

    private static string Method(string source, string name)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12));
        var m = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(x => x.Identifier.Text == name);
        return m?.ToFullString() ?? "";
    }

    private static Assembly CompileSource(string source, string name, params string[] dependencies)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12), name + ".g.cs");
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var comp = CSharpCompilation.Create(
            "ALH.ServicePerfTests." + name + "." + Guid.NewGuid().ToString("N"),
            new[] { tree }.Concat(dependencies.Select(file => CSharpSyntaxTree.ParseText(
                "using System; using System.Linq; using System.Collections.Generic;\n" + Read("ALHProMobile/Services/" + file),
                new CSharpParseOptions(LanguageVersion.CSharp12), file))), refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
        using var ms = new MemoryStream();
        var result = comp.Emit(ms);
        if (!result.Success)
        {
            var errors = string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
            throw new Exception("切片编译失败:\n" + errors);
        }
        return AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(ms.ToArray()));
    }

    private static string? FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ALHProMobile", "Services", "MediaFrameIO.cs"))) return dir.FullName;
                dir = dir.Parent;
            }
        }
        return null;
    }

    private static int IndexOf(string s, string needle)
    {
        int i = s.IndexOf(needle, StringComparison.Ordinal);
        return i < 0 ? -1 : i;
    }

    private static int Count(string s, string needle)
    {
        int n = 0, at = 0;
        while ((at = s.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
        return n;
    }

    private static void Assert(bool cond, string message)
    {
        if (!cond) throw new Exception(message);
    }
}
