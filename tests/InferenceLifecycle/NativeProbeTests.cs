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
        public static string Fingerprint => "phone";
        public static string Model => "test";
        public static string Hardware => "test";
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

        internal static void Run(Action<bool, string> check)
        {
            CheckVulkan(check);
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
                var initial = NativeProbe.TryGetNpuSnapshot();
                check(!initial.Ready && !initial.Pending && NpuNative.Calls == 0,
                    "Opening settings must not query the driver");
                NativeProbe.WarmupNpuProbeAsync();
                check(entered.Wait(TimeSpan.FromSeconds(5)), "No automatic batch probe");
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
                release.Set();
                check(SpinWait.SpinUntil(() => NativeProbe.TryGetNpuSnapshot().Ready, 5000),
                    "Late probe result was not published");
                check(NativeProbe.ActiveNpuKind == NpuRuntimeKind.AndroidNnapiAccelerator && NpuNative.Calls == 1,
                    "Late hardware result was not reused");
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
                Console.WriteLine("PASS real NativeProbe idle, concurrent reset, timeout, late result and driver exception");
            }
            finally
            {
                release.Set();
                NativeProbe.ResetNpuProbe();
                NpuNative.Probe = null;
                bridge.SetValue(null, original);
            }
        }
    }
}
