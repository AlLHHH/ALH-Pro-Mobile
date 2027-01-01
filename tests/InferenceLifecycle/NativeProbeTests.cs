using System.Reflection;

// Link the production task, locking, timeout, and snapshot code. Only the
// Android context and device driver are replaced in this host executable.
namespace Android.App
{
    internal static class Application
    {
        public static Context Context => null;
    }
    internal record Context(AppInfo ApplicationInfo);
    internal record AppInfo(string NativeLibraryDir);
}

namespace Android.OS
{
    internal static class Build
    {
        public static string Fingerprint { get; set; } = "phone";
        public static string Model => "test";
        public static string Hardware { get; set; } = "test";
        public static string SocManufacturer { get; set; }
        public static string SocModel { get; set; }
        public static string Board { get; set; }
        public static class VERSION { public static int SdkInt = 35; }
        public static string Product => "test";
        public static string Device => "test";
        public static string Brand => "test";
    }
}

namespace ALHProMobile.Services
{
    internal static class NcnnNative
    {
        internal static Func<int> Count;
        internal static int ncnn_get_gpu_count() => Count();
        internal static int ncnn_get_cpu_count() => 4;
        internal static int ncnn_get_big_cpu_count() => 2;
        internal static int ncnn_get_physical_big_cpu_count() => 2;
    }

    internal static class NpuNet
    {
        internal static string ReadUtf8Z(byte[] bytes) => "";
    }

    internal static class NpuNative
    {
        internal static Func<NpuRuntimeKind> Probe;
        internal static int Calls;

        internal static int alh_npu_probe_ex(string dir, out int kind, byte[] info, int size)
        {
            Interlocked.Increment(ref Calls);
            kind = (int)Probe();
            return kind == 0 ? 0 : 1;
        }
    }

    internal static class NativeProbeTests
    {
        internal static async Task CheckVideoAsync(Action<bool, string> check)
        {
            using var release = new ManualResetEventSlim();
            using var first = new ManualResetEventSlim();
            using var second = new ManualResetEventSlim();
            using var returned = new CountdownEvent(2);
            using var cancel = new CancellationTokenSource();
            int Block(ManualResetEventSlim entered)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(8));
                returned.Signal();
                return 1;
            }
            try
            {
                var longRead = VideoProbe.RunAsync(() => Block(first), cancel.Token);
                check(first.Wait(2000), "Media probe did not start");
                cancel.Cancel();
                try { await longRead.WaitAsync(TimeSpan.FromSeconds(1)); check(false, "Video cancellation swallowed"); }
                catch (OperationCanceledException) { }
                try
                {
                    await VideoProbe.RunAsync(() => Block(second), CancellationToken.None, 100);
                    check(false, "Slow extractor never timed out");
                }
                catch (TimeoutException) { }
                check(second.Wait(2000), "Second probe not started");
                int extra = 0;
                try
                {
                    await VideoProbe.RunAsync(() => ++extra, CancellationToken.None);
                    check(false, "Unbounded extractor backlog");
                }
                catch (TimeoutException) { }
                check(extra == 0, "Busy slots must remain held until native return");
            }
            finally { release.Set(); }
            check(returned.Wait(3000), "Blocked driver did not finish");
            for (int i=0; ; i++)
            {
                try
                {
                    check(await VideoProbe.RunAsync(() => 42, CancellationToken.None) == 42,
                        "Probe did not recover");
                    break;
                }
                catch (TimeoutException) when (i < 50) { await Task.Delay(10); }
            }
            try
            {
                await VideoProbe.RunAsync<int>(() => throw new IOException("test"), CancellationToken.None);
                check(false, "Extractor error swallowed");
            }
            catch (IOException) { }
            check(await VideoProbe.RunAsync(() => 7, CancellationToken.None) == 7, "Slot leaked on error");
            Console.WriteLine("PASS video metadata cancellation, timeout, saturation, late cleanup and retry");
        }

        private static void CheckVulkan(Action<bool, string> check)
        {
            var native = typeof(NativeProbe).GetField("_ncnn", BindingFlags.NonPublic | BindingFlags.Static)!;
            var saved = native.GetValue(null);
            native.SetValue(null, 0);
            int calls = 0;
            using var started = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            NcnnNative.Count = () =>
            {
                Interlocked.Increment(ref calls);
                started.Set();
                if (!finish.Wait(10000)) throw new TimeoutException();
                return 2;
            };
            try
            {
                NcnnCpu.ResetVulkanDeviceCount();
                check(!NcnnCpu.VulkanSnapshot().Started && calls == 0, "Idle Vulkan snapshot started driver");
                NcnnCpu.WarmupVulkan();
                check(started.Wait(5000), "Vulkan warmup failed to start");
                Parallel.For(0, 32, _ =>
                {
                    NcnnCpu.ResetVulkanDeviceCount();
                    NcnnCpu.WarmupVulkan();
                });
                var cpu = Task.Run(() => InferenceThread.Invoke(() => 17));
                check(cpu.Wait(2000) && cpu.Result == 17, "Driver blocked CPU inference queue");
                using var cancel = new CancellationTokenSource(30);
                try { NcnnCpu.VulkanDeviceCount(cancel.Token); check(false, "Canceled Vulkan wait"); }
                catch (OperationCanceledException) { }
                check(NcnnCpu.VulkanDeviceCount() == -1 && NcnnCpu.VulkanSnapshot().TimedOut,
                    "Slow Vulkan probe did not fall back");
                long before = Environment.TickCount64;
                for (int i=0; i<20; i++) check(NcnnCpu.VulkanDeviceCount() == -1, "Vulkan retry");
                check(calls == 1 && Environment.TickCount64-before < 500, "Vulkan waited repeatedly");
                finish.Set();
                check(SpinWait.SpinUntil(() => NcnnCpu.CachedVulkanDeviceCount == 2, 5000)
                    && NcnnCpu.VulkanDeviceCount() == 2 && !NcnnCpu.VulkanSnapshot().TimedOut,
                    "Vulkan late completion lost");
                NcnnCpu.ResetVulkanDeviceCount();
                check(!NcnnCpu.VulkanSnapshot().Started && calls == 1, "Vulkan reset launched a probe");
                NcnnNative.Count = () => throw new InvalidOperationException("broken driver");
                check(NcnnCpu.VulkanDeviceCount() == -1 && !NcnnCpu.VulkanSnapshot().Pending,
                    "Vulkan exception must not block fallback");
                Console.WriteLine("PASS Vulkan timeout, single flight, CPU queue isolation, cancel, late return, reset and failure");
            }
            finally
            {
                finish.Set();
                NcnnCpu.ResetVulkanDeviceCount();
                native.SetValue(null, saved);
                NcnnNative.Count = null;
            }
        }

        // The host suite does not link the Android runner. Check both successful
        // NPU exits and the fallback gate before disk cache reuse or GPU validation.
        private static void CheckManualNpuFallback(Action<bool, string> check)
        {
            string source = File.ReadAllText(Path.Combine("ALHProMobile", "Services", "UpscaleService.cs"));
            int offset = 0;
            foreach (string step in new[]
            {
                "void PrepareVulkan()", "if (!manualGpu && UpscaleGpuWatch.Recover(model.Key))",
                "_gateDead[GateKey(model)]", "if (_gateDead.TryGetValue(GateKey(model)",
                "gateForcedCpu = true;", "return;", "SafeVulkanDeviceCount(ct)",
                "if (!manualNpu) PrepareVulkan();", "if (!gateForcedCpu && !manualNpu)",
                "preCached = LoadBackendCache(autoCacheKey)", "return Save(cachedRunner);",
                "return Save(npuCandidate);", "fallbackFromManualNpu = true;",
                "if (fallbackFromManualNpu) PrepareVulkan();", "if (!gateForcedCpu)",
                "BackendCacheEntry cached =", "if (!hasVulkan)", "wantVulkan: true"
            })
            {
                int next = source.IndexOf(step, offset, StringComparison.Ordinal);
                check(next >= 0, $"Manual NPU fallback must honor GPU recovery in order: {step}");
                offset = next + step.Length;
            }
        }

        internal static void Run(Action<bool, string> check)
        {
            CheckVulkan(check);
            CheckManualNpuFallback(check);
            var prefs = Microsoft.Maui.Storage.Preferences.Default;
            const string prefix = "upscale_npu_inflight_";
            const string driver = prefix + UpscaleNpuWatch.ProbeKey;
            const string reset = "upscale_npu_reset_id";
            var emulator = typeof(NcnnCpu).GetField("_emulatorVulkan", BindingFlags.NonPublic | BindingFlags.Static)!;
            var savedEmulator = emulator.GetValue(null);
            // Simulate an installed bridge, without loading any host library.
            var bridge = typeof(NativeProbe).GetField("_npuBridge", BindingFlags.NonPublic | BindingFlags.Static);
            var original = bridge.GetValue(null);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            bridge.SetValue(null, 0);
            NpuNative.Calls = 0;
            NpuNative.Probe = () =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return NpuRuntimeKind.AndroidNnapiAccelerator;
            };
            try
            {
                NativeProbe.ResetNpuProbe();
                _ = NativeProbe.NpuStatusDetail;
                _ = NativeProbe.ActiveNpuLabel;
                var initial = NativeProbe.TryGetNpuSnapshot();
                check(!initial.Ready && !initial.Pending && NpuNative.Calls == 0,
                    "Opening settings must not query the driver");
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                prefs.Set(prefix + "general-x4v3", now - 30);
                prefs.Set(prefix + "animevideov3", now - 60);
                NativeProbe.WarmupNpuProbeAsync();
                check(!NativeProbe.TryGetNpuSnapshot().Pending && !NativeProbe.TryGetNpuSnapshot().Ready &&
                    !NativeProbe.HasNpuForJob(CancellationToken.None) && NpuNative.Calls == 0 &&
                    prefs.Get("upscale_npu_crash_block_at", 0L) == now - 30 &&
                    prefs.Get(prefix + "animevideov3", 0L) == 0,
                    "Warmup must recover all models before creating a driver task and keep the newest interruption");
                UpscaleNpuWatch.ClearCrashBlock();
                NativeProbe.WarmupNpuProbeAsync();
                check(entered.Wait(TimeSpan.FromSeconds(5)), "No automatic batch probe");
                string originalScope = prefs.Get(driver + "_scope", "");
                check(prefs.Get(driver, 0L) > 0 && originalScope.Length > 0 && !UpscaleNpuWatch.IsCrashBlocked(),
                    "The actual driver call needs its own live marker");
                UpscaleNpuWatch.ClearCrashBlock();
                string currentScope = prefs.Get(driver + "_scope", "");
                check(currentScope != originalScope && currentScope.EndsWith("/" + prefs.Get(reset, "")),
                    "Reset during a running probe must keep its protection");
                Parallel.For(0, 48, i =>
                {
                    NativeProbe.ResetNpuProbe();
                    NativeProbe.WarmupNpuProbeAsync();
                    var state = NativeProbe.TryGetNpuSnapshot();
                    check(state.Pending && !state.Ready, "A running probe was restarted or lost");
                });
                check(NpuNative.Calls == 1, "Concurrent reads duplicated the vendor call");
                using var cancel = new CancellationTokenSource();
                cancel.Cancel();
                try { NativeProbe.HasNpuForJob(cancel.Token); check(false, "Canceled NPU wait"); }
                catch (OperationCanceledException) { }
                check(!NativeProbe.HasNpu && NativeProbe.NpuProbeOverdue && NativeProbe.TryGetNpuSnapshot().Pending,
                    "Slow probe must fall back without discarding the late result");
                check(prefs.Get(driver, 0L) > 0 && !UpscaleNpuWatch.IsCrashBlocked(),
                    "Cancellation and timeout must not dispose a running probe marker");
                release.Set();
                check(SpinWait.SpinUntil(() => NativeProbe.TryGetNpuSnapshot().Ready, 5000),
                    "Late probe result was not published");
                check(NativeProbe.ActiveNpuKind == NpuRuntimeKind.AndroidNnapiAccelerator && NpuNative.Calls == 1,
                    "Late hardware result was not reused");
                check(prefs.Get(driver, 0L) == 0 && prefs.Get(driver + "_scope", "") == "",
                    "Completed probe left a stale marker");
                NativeProbe.ResetNpuProbe();
                var cleared = NativeProbe.TryGetNpuSnapshot();
                check(!cleared.Ready && !cleared.Pending && NpuNative.Calls == 1,
                    "Cache reset started driver discovery");
                NpuNative.Probe = () => throw new InvalidOperationException("driver failed");
                NativeProbe.WarmupNpuProbeAsync();
                check(SpinWait.SpinUntil(() => NativeProbe.TryGetNpuSnapshot().Ready, 5000),
                    "Failed probe stuck in pending state");
                var failed = NativeProbe.TryGetNpuSnapshot();
                check(!failed.Pending && failed.Kind == NpuRuntimeKind.None && NpuNative.Calls == 2,
                    "Failed probe reported as available or retried");
                check(prefs.Get(driver, 0L) == 0, "Managed exception leaked the driver marker");
                NpuNative.Probe = () => NpuRuntimeKind.AndroidNnapiAccelerator;
                NativeProbe.ResetNpuProbe();
                prefs.Set(driver + "_scope", currentScope);
                prefs.Set(driver, now);
                check(!NativeProbe.HasNpuForJob(CancellationToken.None) && NpuNative.Calls == 2 &&
                    UpscaleNpuWatch.IsCrashBlocked(), "An interrupted driver probe must block the next automatic job");
                check(NativeProbe.HasNpuForJob(CancellationToken.None, manualNpu: true) && NpuNative.Calls == 3 &&
                    !NativeProbe.HasNpuForJob(CancellationToken.None), "Manual retry must not undo automatic cooldown");
                NativeProbe.ResetNpuProbe();
                UpscaleNpuWatch.ClearCrashBlock();
                prefs.Set(prefix + "nomosuni-compact_scope", currentScope);
                prefs.Set(prefix + "nomosuni-compact", now);
                check(!UpscaleNpuWatch.CheckBlocked("general-x4v3", out _), "Reset must invalidate another model's old scope");
                using (new UpscaleNpuWatch("animevideov3"))
                {
                    prefs.Set(prefix + "general-x4v3_scope", prefs.Get(prefix + "animevideov3_scope", ""));
                    prefs.Set(prefix + "general-x4v3", now);
                    check(UpscaleNpuWatch.CheckBlocked("lsdir-r3", out bool recovered) && recovered &&
                        prefs.Get(prefix + "animevideov3", 0L) > 0 && prefs.Get(prefix + "general-x4v3", 0L) == 0,
                        "Switching models must recover another model's interruption without consuming a live marker");
                }
                UpscaleNpuWatch.ClearCrashBlock();
                Android.OS.Build.Fingerprint = "generic/sdk_gphone64_x86_64";
                emulator.SetValue(null, -1);
                NativeProbe.WarmupNpuProbeAsync();
                check(SpinWait.SpinUntil(() => NativeProbe.TryGetNpuSnapshot().Ready, 5000) &&
                    NativeProbe.TryGetNpuSnapshot().Kind == NpuRuntimeKind.None && NpuNative.Calls == 3,
                    "Emulator batch should publish unavailable without loading vendor drivers");
                Android.OS.Build.Fingerprint = "phone";
                emulator.SetValue(null, -1);
                check(NpuPolicy.SelectTileSide(768, 0, false, false, 0, 1, 4L << 30, 128) == 128 &&
                    NpuPolicy.SelectTileSide(768, 0, false, false, 0, 1, 4L << 30, 256) == 256 &&
                    NpuPolicy.SelectTileSide(768, 0, false, true, 19, 2, 4L << 30, 128) == 128 &&
                    NpuPolicy.SelectTileSide(768, 0, false, false, 0, 1, 4L << 30, 1) == 384,
                    "Honor explicit video tile ceilings while retaining automatic selection for legacy values");
                Console.WriteLine("PASS NPU cross-model recovery, driver watch lifetime, emulator snapshot and video tile ceilings");
                foreach (var (api, soc, board, blocked) in new[]
                {
                    (31, "MT6891", "", true), (35, "test", "mt6893", true),
                    (32, "Dimensity 9200", "", true), (30, "", "mt6983", true),
                    (33, "MT6983", "", false), (31, "Exynos", "", false)
                })
                {
                    NativeProbe.ResetNpuProbe();
                    Android.OS.Build.VERSION.SdkInt = api;
                    Android.OS.Build.SocModel = soc;
                    Android.OS.Build.Board = board;
                    int before = NpuNative.Calls;
                    check(NativeProbe.HasNpu == !blocked && NpuNative.Calls == before + (blocked ? 0 : 1),
                        $"NPU preflight API {api} {soc} {board} must gate driver calls before NNAPI fallback");
                }
                Console.WriteLine("PASS legacy MediaTek gate before driver invocation, current MediaTek and other vendors unaffected");
                // 1.2.5 日志只报告 Hisilicon Kirin，没有具体型号。即使桥接库存在，
                // 批量预热、重置后手动选择及普通作业都不能触达厂商探测。
                NativeProbe.ResetNpuProbe();
                Android.OS.Build.VERSION.SdkInt = 31;
                Android.OS.Build.SocManufacturer = "Hisilicon";
                Android.OS.Build.SocModel = "Kirin";
                Android.OS.Build.Board = "";
                int kirinCalls = NpuNative.Calls;
                bridge.SetValue(null, -1);
                NativeProbe.WarmupNpuProbeAsync();
                check(SpinWait.SpinUntil(() => NativeProbe.TryGetNpuSnapshot().Ready, 5000) &&
                    !NativeProbe.HasNpuForJob(CancellationToken.None) &&
                    NativeProbe.ActiveNpuKind == NpuRuntimeKind.None &&
                    !NativeProbe.TryGetNpuSnapshot().Pending &&
                    NativeProbe.NpuStatusDetail.Contains("麒麟") && LogPrivacy.IsSafe(NativeProbe.NpuStatusDetail) &&
                    (int)bridge.GetValue(null) == -1 && prefs.Get(driver, 0L) == 0,
                    "Kirin 12 must skip even the bridge load during batch warmup and provide an exportable reason");
                bridge.SetValue(null, 0);
                NativeProbe.ResetNpuProbe();
                check(!NativeProbe.HasNpuForJob(CancellationToken.None, manualNpu: true) &&
                    NpuNative.Calls == kirinCalls && !UpscaleNpuWatch.IsCrashBlocked(),
                    "Manual NPU on Kirin 12 must not bypass the gate or set an interruption marker");
                Android.OS.Build.SocManufacturer = null;
                foreach (var (api, soc, hw, board, blocked) in new[]
                {
                    (31, "Kirin", "", "", true), (31, "", "HiSi", "", true),
                    (32, "unknown", "", "kirin9000", true), (31, "HiSilicon", "", "", true),
                    (33, "Kirin 9000", "hisi", "", true), (30, "", "kirin980", "", true),
                    (24, "", "hi3660", "", true), (28, "", "", "HI3670-board", true),
                    (34, "麒麟 9000S", "", "", true), (35, "海思", "", "", true),
                    (36, "HiSilicon Kirin 9020", "", "", true),
                    (31, "Qualcomm SM8350", "qcom", "", false), (31, "unknown", "", "", false),
                    (30, "", "hi36", "", false), (35, "HUAWEI", "qcom", "", false),
                    (34, "MediaTek MT6989", "mt6989", "", false)
                })
                {
                    NativeProbe.ResetNpuProbe();
                    Android.OS.Build.VERSION.SdkInt = api;
                    Android.OS.Build.SocModel = soc;
                    Android.OS.Build.Hardware = hw;
                    Android.OS.Build.Board = board;
                    int before = NpuNative.Calls;
                    check(NativeProbe.HasNpuForJob(CancellationToken.None) == !blocked &&
                        NpuNative.Calls == before + (blocked ? 0 : 1),
                        $"Kirin gate API {api} {soc} {hw} {board} must preserve other platforms");
                    if (blocked)
                    {
                        NativeProbe.ResetNpuProbe();
                        check(!NativeProbe.HasNpuForJob(CancellationToken.None, manualNpu: true) &&
                            NpuNative.Calls == before && NativeProbe.NpuStatusDetail.Contains("麒麟兼容模式"),
                            $"Kirin manual NPU must skip driver calls across Android versions, API {api}");
                    }
                }
                Console.WriteLine("PASS Kirin across Android versions before bridge load, batch, reset, manual and unaffected devices");
                Console.WriteLine("PASS real NativeProbe idle, concurrent reset, timeout, late result and driver exception");
            }
            finally
            {
                release.Set();
                NativeProbe.ResetNpuProbe();
                Android.OS.Build.Fingerprint = "phone";
                emulator.SetValue(null, savedEmulator);
                prefs.Remove(reset);
                prefs.Remove("upscale_npu_crash_block_at");
                prefs.Remove("upscale_npu_crash_block_ver");
                Android.OS.Build.VERSION.SdkInt = 35;
                Android.OS.Build.SocManufacturer = Android.OS.Build.SocModel = Android.OS.Build.Board = null;
                Android.OS.Build.Hardware = "test";
                NpuNative.Probe = null;
                bridge.SetValue(null, original);
            }
        }
    }
}
