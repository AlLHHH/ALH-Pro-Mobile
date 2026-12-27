using System.Diagnostics;
using SkiaSharp;
namespace ALHProMobile.Services;

public static partial class VideoService
{
    private static unsafe SKBitmap PadFrame(SKBitmap rgb, VideoPool pool)
    {
        int w = rgb.Width, h = rgb.Height;
        var padded = pool.RentBitmap(checked(w + (w & 1)), checked(h + (h & 1)));
        try
        {
            if (rgb.ColorType != SKColorType.Bgra8888 || padded.GetPixels() == 0 ||
                padded.RowBytes != padded.Width * 4) throw new InvalidOperationException("视频对齐缓冲无效");
            PlaneLayout.PadBgra(rgb.GetPixelSpan(), rgb.RowBytes, w, h,
                new Span<byte>((void*)padded.GetPixels(), checked(padded.RowBytes * padded.Height)));
            padded.NotifyPixelsChanged();
            GC.KeepAlive(rgb);
            return padded;
        }
        catch { padded.Dispose(); throw; }
    }

    private static IEnumerable<VideoBuffer> DecodeFrames(string input, double fps, int total,
        VideoPool pool, bool planar, StreamingDedup? detector, IProgress<(int pct, string msg)>? progress,
        CancellationToken token, bool alignEven)
    {
        var decoder = MediaFrameIO.FrameExtractor.Open(input, fps, total);
        var cache = new Queue<VideoBuffer>();
        bool retriever = !decoder.SequentialMode;
        VideoBuffer? pending = null;
        int index = 0;
        try
        {
            int count = detector?.ProbeCount ?? 0;
            if (count > 0)
            {
                var features = new List<DedupGrayFrame>(count);
                long room = 16L << 20;
                bool replay = false;
                // The smart detector really needs the original first batch.
                // Small clips fit in the bounded prefix. Larger clips replay
                // compressed input rather than spilling full-size frames.
                while (features.Count < count)
                {
                    var f = Read(planar || replay);
                    if (f == null) break;
                    try
                    {
                        features.Add(f.Gray(false, false, out _, out _, out _));
                        room -= f.Planes?.LongLength ?? (long)f.W * f.H * 4;
                        if (!replay && room >= 0 && cache.Count < 48)
                        {
                            cache.Enqueue(f);
                            f = null;
                        }
                        else if (!replay)
                        {
                            replay = true;
                            while (cache.TryDequeue(out var old)) old.Dispose();
                        }
                        if (features.Count % 30 == 0) progress?.Report((1, $"去除重复帧 分析 {features.Count}/{count}"));
                    }
                    finally { f?.Dispose(); }
                }
                if (features.Count == count && !decoder.IsEof) pending = Read(planar);
                bool last = pending == null && decoder.IsEof;
                detector!.Prime(features, last, token);
                AppDebug.LogD($"去重首窗 {features.Count} 帧，{(replay ? "仅保留灰度判据，重读压缩源" : "有界缓存，单遍解码")}，{detector.Summary}");
                features.Clear();
                if (replay)
                {
                    pending?.Dispose();
                    pending = null;
                    decoder.Dispose();
                    index = 0;
                    decoder = retriever ? MediaFrameIO.FrameExtractor.OpenRetriever(input, fps)
                        : MediaFrameIO.FrameExtractor.Open(input, fps, total);
                }
            }
            while (cache.TryDequeue(out var cached))
            {
                try { cached.Keep = detector!.Keep(cached.Index, false, () => throw new InvalidOperationException()); }
                catch { cached.Dispose(); throw; }
                yield return cached;
            }
            pending ??= Read(planar);
            while (pending != null)
            {
                var current = pending;
                pending = null;
                bool delivered = false;
                try
                {
                    if (detector != null)
                    {
                        // Even codecs which return EOS in a separate buffer must
                        // mark the last real frame before the engine decides.
                        pending = Read(planar);
                        current.Keep = detector.Keep(current.Index, pending == null,
                            () => current.Gray(detector.FullLuma, false, out _, out _, out _));
                    }
                    delivered = true;
                    yield return current;
                }
                finally { if (!delivered) current.Dispose(); }
                if (detector == null) pending = Read(planar);
            }
            if (detector != null && index != detector.Seen)
                throw new InvalidOperationException("顺序解码重读帧数不一致");
        }
        finally
        {
            pending?.Dispose();
            while (cache.TryDequeue(out var f)) f.Dispose();
            decoder.Dispose();
        }

        VideoBuffer? Read(bool wantPlanes)
        {
            while (!decoder.IsEof)
            {
                token.ThrowIfCancellationRequested();
                JobPause.Wait(token);
                decoder.MemoryMode = true;
                decoder.RentPlanar = wantPlanes ? pool.RentPlanar : null;
                decoder.RentBitmap = pool.RentBitmap;
                try
                {
                    var batch = decoder.NextBatch("", 1, null, 0, 0, token);
                    if (batch.Count == 0) return null;
                    var decoded = batch[0];
                    if (alignEven && decoded.Bmp is { } rgb && ((rgb.Width | rgb.Height) & 1) != 0)
                    {
                        using (rgb)
                        {
                            var padded = PadFrame(rgb, pool);
                            decoded = decoded with { Bmp = padded, Width = padded.Width, Height = padded.Height };
                            if (index == 0)
                                AppDebug.LogD($"[解码] {rgb.Width}×{rgb.Height} 复制边缘至 {padded.Width}×{padded.Height}，保留完整画面");
                        }
                    }
                    var frame = new VideoBuffer(decoded, decoder, pool);
                    if (frame.Index != index++ || frame.W < 1 || frame.H < 1)
                    {
                        frame.Dispose();
                        throw new InvalidOperationException("解码帧序号或尺寸无效");
                    }
                    try { JobMetrics.Decoded(); }
                    catch { frame.Dispose(); throw; }
                    return frame;
                }
                catch (Exception e) when (decoder.SequentialMode && index == 0 &&
                    e is not (OperationCanceledException or OutOfMemoryException or MemoryBudgetException))
                {
                    AppDebug.Log($"顺序解码首帧不可用，改用内存取图: {e.Message}");
                    decoder.Dispose();
                    retriever = true;
                    decoder = MediaFrameIO.FrameExtractor.OpenRetriever(input, fps);
                }
            }
            return null;
        }
    }

    private static bool StreamCut(VideoBuffer left, VideoBuffer right, double threshold, List<double> history, bool record = true)
    {
        static SceneSample Probe(VideoBuffer f)
        {
            if (f.Scene is { } cached) return cached;
            int r, g, b;
            var gray = f.Bitmap != null ? ProbeBitmap(f.Bitmap, out r, out g, out b)
                : f.Gray(false, true, out r, out g, out b).Data;
            var sample = new SceneSample(gray, r, g, b);
            f.Scene = sample;
            return sample;
        }
        return SceneDetector.Compare(Probe(left), Probe(right), threshold, history, record);
    }
}
