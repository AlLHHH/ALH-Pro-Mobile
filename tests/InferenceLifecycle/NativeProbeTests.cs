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

namespace ALHProMobile.Services
{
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
        internal static void Run(Action<bool, string> check)
        {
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
                check(!NativeProbe.HasNpu && NativeProbe.TryGetNpuSnapshot().Pending,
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
