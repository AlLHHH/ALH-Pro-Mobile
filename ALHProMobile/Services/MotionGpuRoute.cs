#nullable enable
using System;
using System.Diagnostics;
using System.Threading;

namespace ALHProMobile.Services;

internal interface IMotionDevice : IDisposable
{
    void Sample(MotionTrajectory paths, byte[] source, byte[] destination, CancellationToken token);
}

// One route per clip, owned by the synchronous video render thread. The
// device can write only a raw half exposure, never the other half or its source.
internal sealed class MotionGpuRoute(Func<IMotionDevice> create, Func<bool> constrained,
    Action<string> log) : IDisposable
{
    private IMotionDevice? device;
    private bool stopped, verified;
    private int used;
    private long elapsedTicks;

    internal static bool Eligible(MotionBlurSettings settings, int w, int h, bool requested) =>
        requested && settings.HighQuality && settings.Active && MotionTrajectory.Fits(w, h) &&
        ((w | h) & 1) == 0 && (long)w * h <= 4096L * 2160 && BitConverter.IsLittleEndian;

    internal bool TrySample(MotionTrajectory paths, byte[] src, byte[] dest, int workers,
        CancellationToken token)
    {
        if (stopped) return false;
        token.ThrowIfCancellationRequested();
        bool cpuReady = false;
        try
        {
            if (constrained())
            {
                Stop("内存余量不足");
                return false;
            }
            if (!verified)
            {
                // A still frame cannot validate trajectory math. Don't even
                // open EGL until there's a real difference to check.
                long start = Stopwatch.GetTimestamp();
                paths.SampleFrame(src, dest, workers, token);
                cpuReady = true;
                double cpuMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (src.AsSpan(0, paths.Size).SequenceEqual(dest.AsSpan(0, paths.Size))) return true;
                token.ThrowIfCancellationRequested();
                start = Stopwatch.GetTimestamp();
                device = create();
                double setupMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                token.ThrowIfCancellationRequested();
                var probe = new byte[paths.Size];
                start = Stopwatch.GetTimestamp();
                device.Sample(paths, src, probe, token);
                token.ThrowIfCancellationRequested();
                double gpuMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (!probe.AsSpan().SequenceEqual(dest.AsSpan(0, paths.Size)))
                {
                    Stop("首个运动样本与 CPU 不一致");
                    return true; // dest already contains the exact CPU result.
                }
                verified = true;
                log($"运动模糊 · GPU 轨迹采样逐字节校验通过 · 初始化 {setupMs:0.0} ms · 首次 GPU 含传输 {gpuMs:0.0} ms，CPU {cpuMs:0.0} ms · ALH 光流使用 CPU");
                return true;
            }
            long dispatch = Stopwatch.GetTimestamp();
            device!.Sample(paths, src, dest, token);
            token.ThrowIfCancellationRequested();
            if (!paths.CheckSamples(src, dest, used))
            {
                Stop("运行中像素抽检失败");
                return false;
            }
            elapsedTicks += Stopwatch.GetTimestamp() - dispatch;
            used++;
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            token.ThrowIfCancellationRequested();
            Stop(e.GetType().Name + " " + e.Message);
            // Before qualification, only the separate probe can be damaged.
            // A later partial readback must be overwritten in full by the CPU.
            return cpuReady;
        }
    }

    private void Stop(string reason)
    {
        log($"运动模糊 · GPU 轨迹采样回退 CPU · {reason}");
        Dispose();
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        try { device?.Dispose(); }
        catch (Exception e) { log("运动模糊 GPU 释放异常 " + e.GetType().Name); }
        device = null;
        if (verified)
        {
            string timing = used == 0 ? "" :
                $" · 平均 {1000.0 * elapsedTicks / Stopwatch.Frequency / used:0.00} ms/次（含传输与抽检）";
            log($"运动模糊 · GPU 已采样 {used} 次（不含首次校验）{timing}");
        }
    }
}
