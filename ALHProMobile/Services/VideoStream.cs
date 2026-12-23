using System.Diagnostics;
using SkiaSharp;
namespace ALHProMobile.Services;

public static partial class VideoService
{
    private static IEnumerable<VideoBuffer> DecodeFrames(string input, double fps, int total,
        VideoPool pool, bool planar, StreamingDedup? detector, IProgress<(int pct, string msg)>? progress,
        CancellationToken token)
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
                cached.Keep = detector!.Keep(cached.Index, false, () => throw new InvalidOperationException());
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
                    var frame = new VideoBuffer(batch[0], decoder, pool);
                    if (frame.Index != index++ || frame.W < 1 || frame.H < 1)
                    {
                        frame.Dispose();
                        throw new InvalidOperationException("解码帧序号或尺寸无效");
                    }
                    JobMetrics.Decoded();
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
        static byte[] Probe(VideoBuffer f, out int r, out int g, out int b) =>
            f.Bitmap != null ? ProbeBitmap(f.Bitmap, out r, out g, out b)
                : f.Gray(false, true, out r, out g, out b).Data;
        var a = Probe(left, out int ar, out int ag, out int ab);
        var b = Probe(right, out int br, out int bg, out int bb);
        double delta = MeanAbsDiff(a, b) / 255.0;
        bool cut = SceneDetector.IsCut(threshold, delta, history.Count >= 8 ? Median(history) : 0,
            HistCorr(a, b), Math.Abs(ar-br) + Math.Abs(ag-bg) + Math.Abs(ab-bb));
        if (record)
        {
            history.Add(delta);
            if (history.Count > 30) history.RemoveAt(0);
        }
        return cut;
    }
}
