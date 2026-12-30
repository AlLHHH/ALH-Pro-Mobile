using System;
using System.Diagnostics;
using System.Threading;

namespace ALHProMobile.Services;

// Called only by VideoService's render stage. The existing bounded encoder
// queue owns the output after SubmitEmit retains it.
internal sealed class MotionBlurRenderer : IDisposable
{
    private readonly MotionBlurSettings settings;
    private readonly MotionExposure exposure;
    private byte[]? convertedA, convertedB;
    private bool convertedNext;
    private long pairs, generated, skipped, flowTicks, exposureTicks;

    internal MotionBlurRenderer(MotionBlurSettings settings, int w, int h)
    {
        this.settings = settings;
        bool requested = settings.HighQuality && AppSettings.InferenceBackend == InferenceBackendMode.Gpu;
        exposure = new MotionExposure(w, h, settings, settings.HighQuality ? AlhFlowService.Threads : 1)
        {
            Gpu = MotionGpuRoute.Eligible(settings, w, h, requested)
                ? new MotionGpuRoute(() => new MotionGles(w, h), () => MemoryGuard.Constrained ||
                    !MemoryGuard.CanPipeline((long)w * h * 8 + (64L << 20)), s => AppDebug.Log(s))
                : null
        };
        if (requested && exposure.Gpu == null)
            AppDebug.Log("运动模糊 · 当前画面尺寸使用 CPU 轨迹采样");
    }

    public void Dispose()
    {
        exposure.Gpu?.Dispose();
        if (pairs == 0) return;
        double ms = 1000.0 / Stopwatch.Frequency / pairs;
        AppDebug.Log($"运动模糊 · {pairs} 对 · ALH 实算 {generated} 张，省去 {skipped} 张 · 每对平均光流与中间帧 {flowTicks*ms:0.00} ms，轨迹与合成 {exposureTicks*ms:0.00} ms · 原生 CPU 采样 {exposure.NativeCpuSamples} 次");
    }

    private static byte[] Convert(VideoBuffer frame, ref byte[]? scratch)
    {
        if (frame.Planes != null) return frame.Planes;
        return scratch = MediaFrameIO.SkiaToPlanar420(frame.Bitmap!, scratch,
            frame.Matrix.Yk == 0 ? MediaFrameIO.ColorMat.Default : frame.Matrix);
    }

    internal void Render(VideoBuffer left, VideoBuffer? right, byte[] output,
        double intervalRatio, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] a = convertedNext ? convertedA! : Convert(left, ref convertedA);
        convertedNext = false;
        if (right == null)
        {
            if (settings.HighQuality) AlhFlowService.BreakSequence();
            exposure.Finish(a, output, token);
            return;
        }
        byte[] b = Convert(right, ref convertedB);
        if (right.Planes == null)
        {
            (convertedA, convertedB) = (convertedB, convertedA);
            convertedNext = true;
        }

        if (!settings.HighQuality)
        {
            JobMetrics.Infer("CPU", left.W, left.H, () =>
            {
                exposure.Fast(a, b, output, intervalRatio, token);
                return true;
            });
            return;
        }

        var plan = exposure.Plan(AlhFlowService.MaxPairFrames(left.W, left.H), intervalRatio);
        var times = plan.Times;
        int accepted = 0;
        bool continuous = false;
        long started = Stopwatch.GetTimestamp(), sampling = 0;
        AlhFlowService.InterpPair(null!, null!, times.Length + 1, null!,
            onPlanar: (index, bytes, offset) =>
            {
                token.ThrowIfCancellationRequested();
                if (++accepted == times.Length && AlhFlowService.SupportsExposureTimes)
                {
                    long tracking = Stopwatch.GetTimestamp();
                    continuous = exposure.Accumulate(a, b, output, bytes, plan, token);
                    sampling = Stopwatch.GetTimestamp() - tracking;
                }
                return true;
            }, rawA: a, rawB: b, rawW: left.W, rawH: left.H, phases: times,
            // Tracking and its guards read Y only. Small images integrate
            // the actual I420 samples and still require their chroma planes.
            motionLumaOnly: MotionTrajectory.Fits(left.W, left.H));
        if (!AlhFlowService.SupportsExposureTimes)
            throw new InvalidOperationException("当前 ALH 内核不支持曝光时间采样，请使用快速算法");
        // Never shift time or mix an invalid luminance sample into a frame.
        if (accepted != times.Length) exposure.Finish(a, output, token);
        // Do not seed the next native pair with a rejected warp.
        if (!continuous) AlhFlowService.BreakSequence();
        if (accepted == times.Length)
        {
            pairs++;
            generated += times.Length;
            skipped += plan.FullCount - times.Length;
            flowTicks += Stopwatch.GetTimestamp() - started - sampling;
            exposureTicks += sampling;
        }
    }
}
