using Android.App;
using Android.Content;
using System.Threading;

namespace ALHProMobile.Services;

internal sealed class MemoryBudgetException(string message) : InvalidOperationException(message);

internal static class MemoryGuard
{
    private static readonly object Gate = new();
    private static long stamp, trimUntil, nextTrim;
    private static long? usable;
    private static int trimming;

    internal static bool TrimRequested => Environment.TickCount64 < Interlocked.Read(ref trimUntil);

    // Only sample ActivityManager periodically on the hot path. Admission checks always refresh.
    internal static long? AvailableBytes(bool refresh = true)
    {
        lock (Gate)
        {
            long now = Environment.TickCount64;
            if (!refresh && stamp != 0 && now - stamp < 500) return usable;
            stamp = now;
            usable = null;
            try
            {
                var manager = Android.App.Application.Context.GetSystemService(Context.ActivityService) as ActivityManager;
                if (manager == null) return null;
                using var info = new ActivityManager.MemoryInfo();
                manager.GetMemoryInfo(info);
                usable = InferenceMemoryPolicy.Usable(info.AvailMem, info.Threshold, info.LowMemory, info.TotalMem);
            }
            catch (Exception) { /* Memory telemetry is optional on some ROMs. */ }
            return usable;
        }
    }

    internal static void NotifyTrim(int level)
    {
        bool pressure = InferenceMemoryPolicy.TrimRequested(level);
        // UI_HIDDEN can release idle networks without throttling a running foreground job.
        if (!pressure && level != 20) return;
        long now = Environment.TickCount64;
        if (pressure) Interlocked.Exchange(ref trimUntil, now + 15000);
        if (now < Interlocked.Read(ref nextTrim) || Interlocked.Exchange(ref trimming, 1) != 0) return;
        Interlocked.Exchange(ref nextTrim, now + 2000);
        _ = Task.Run(() =>
        {
            try
            {
                AvailableBytes();
                VideoService.TrimIdleInference();
            }
            catch (Exception ex) { AppDebug.LogD("内存回收未完成 " + ex.GetType().Name); }
            finally { Volatile.Write(ref trimming, 0); }
        });
    }

    internal static bool Constrained => InferenceMemoryPolicy.Constrained(AvailableBytes(false), TrimRequested);

    internal static bool CanPipeline(long estimate) =>
        (Environment.Is64BitProcess || estimate <= (640L << 20)) &&
        InferenceMemoryPolicy.CanPipeline(AvailableBytes(false), TrimRequested, estimate);

    internal static void Require(long estimate, string stage, bool refresh = true)
    {
        long? avail = AvailableBytes(refresh);
        if (avail < estimate || (!Environment.Is64BitProcess && estimate > (640L << 20)))
        {
            AppDebug.LogD($"[内存预算] {stage} 需 {estimate >> 20}MB，当前可用预算 {(avail ?? 0) >> 20}MB");
            throw new MemoryBudgetException($"{stage}预计需要 {estimate >> 20} MB，当前内存不足，请降低分辨率或关闭其他应用");
        }
    }
}