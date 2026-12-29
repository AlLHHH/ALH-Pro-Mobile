using System;
using System.Threading;

namespace ALHProMobile.Services;

// Called only by VideoService's render stage. The existing bounded encoder
// queue owns the output after SubmitEmit retains it.
internal sealed class MotionBlurRenderer
{
    private readonly MotionBlurSettings settings;
    private readonly MotionExposure exposure;
    private byte[]? convertedA, convertedB;
    private bool convertedNext;

    internal MotionBlurRenderer(MotionBlurSettings settings, int w, int h)
    {
        this.settings = settings;
        exposure = new MotionExposure(w, h, settings);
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

        var times = exposure.Phases(AlhFlowService.MaxPairFrames(left.W, left.H), intervalRatio);
        int accepted = 0;
        AlhFlowService.InterpPair(null!, null!, times.Length + 1, null!,
            onPlanar: (index, bytes, offset) =>
            {
                token.ThrowIfCancellationRequested();
                if (++accepted == times.Length && AlhFlowService.SupportsExposureTimes)
                    exposure.Accumulate(a, b, output, bytes, times.Length, token, intervalRatio);
                return true;
            }, rawA: a, rawB: b, rawW: left.W, rawH: left.H, phases: times);
        if (!AlhFlowService.SupportsExposureTimes)
            throw new InvalidOperationException("当前 ALH 内核不支持曝光时间采样，请使用快速算法");
        // Never shift time or mix an invalid luminance sample into a frame.
        if (accepted != times.Length) exposure.Finish(a, output, token);
    }
}
