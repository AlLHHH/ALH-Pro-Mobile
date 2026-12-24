using SkiaSharp;

namespace ALHProMobile.Services;

// Job-local recycling only. The last reader returns the frame to its owner.
// AI outputs are not pooled because they may be other sizes or formats.
internal sealed class VideoPool : IDisposable
{
    private readonly Stack<SKBitmap> rgb = new();
    private readonly Stack<byte[]> yuv = new();
    private volatile bool compact;
    internal void SetCompact(bool enabled)
    {
        if (enabled == compact) return;
        compact = enabled;
        if (!enabled) return;
        lock (rgb) while (rgb.Count > 1) rgb.Pop().Dispose();
        lock (yuv) while (yuv.Count > 1) yuv.Pop();
    }
    internal SKBitmap RentBitmap(int w, int h)
    {
        lock (rgb)
        {
            while (rgb.TryPop(out var frame))
            {
                if (frame.Width == w && frame.Height == h) return frame;
                frame.Dispose();
            }
        }
        return new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
    }
    internal byte[] RentPlanar(int size)
    {
        lock (yuv)
            while (yuv.TryPop(out var bytes))
                if (bytes.Length == size) return bytes;
        return new byte[size];
    }
    internal void Return(SKBitmap bitmap)
    {
        lock (rgb)
        {
            if (rgb.Count < (compact ? 1 : 3) && bitmap.ColorType == SKColorType.Bgra8888) rgb.Push(bitmap);
            else bitmap.Dispose();
        }
    }
    internal void Return(byte[] planes)
    {
        lock (yuv) if (yuv.Count < (compact ? 1 : 4)) yuv.Push(planes);
    }
    public void Dispose()
    {
        while (rgb.TryPop(out var frame)) frame.Dispose();
        yuv.Clear();
    }
}

internal sealed class VideoBuffer : IDisposable
{
    private int references = 1;
    // This identity follows the immutable decoded picture, never its pooled storage.
    // Only the render stage accesses it, and the ncnn cache never owns the picture.
    private object? rifeIdentity;
    internal object RifeIdentity => rifeIdentity ??= new object();
    private readonly VideoPool? pool;
    internal readonly SKBitmap? Bitmap;
    internal readonly byte[]? Planes;
    internal readonly int W, H, Index;
    internal readonly long Pts, TrackDurationUs;
    internal readonly MediaFrameIO.ColorMat Matrix;
    internal readonly (int Std, int Trc, int Rng) Tags;
    internal bool Keep = true;

    internal VideoBuffer(MediaFrameIO.BatchFrame frame, MediaFrameIO.FrameExtractor decoder, VideoPool pool)
    {
        this.pool = pool;
        Bitmap = frame.Bmp;
        Planes = frame.Planes;
        W = Bitmap?.Width ?? frame.Width;
        H = Bitmap?.Height ?? frame.Height;
        Index = frame.Index;
        Pts = frame.PtsUs;
        TrackDurationUs = decoder.TrackDurationUs;
        Matrix = decoder.Matrix;
        Tags = decoder.DecodedTags;
    }
    internal VideoBuffer(SKBitmap bitmap)
    {
        Bitmap = bitmap ?? throw new InvalidOperationException("AI 输出为空");
        W = bitmap.Width;
        H = bitmap.Height;
    }
    internal VideoBuffer(byte[] planes, int offset, int w, int h, VideoPool pool)
    {
        this.pool = pool;
        W = w; H = h;
        Planes = pool.RentPlanar(checked(w * h * 3 / 2));
        // The native pair workspace is overwritten on the next invocation.
        Buffer.BlockCopy(planes, offset, Planes, 0, Planes.Length);
    }
    internal VideoBuffer Retain()
    {
        Interlocked.Increment(ref references);
        return this;
    }
    public void Dispose()
    {
        if (Interlocked.Decrement(ref references) != 0) return;
        if (Bitmap != null)
        {
            if (pool != null) pool.Return(Bitmap);
            else Bitmap.Dispose();
        }
        if (Planes != null) pool!.Return(Planes);
    }
    internal unsafe bool SamePixels(VideoBuffer previous)
    {
        if (W != previous.W || H != previous.H) return false;
        if (Planes != null) return previous.Planes != null && Planes.AsSpan().SequenceEqual(previous.Planes);
        if (Bitmap == null || previous.Bitmap == null ||
            Bitmap.ColorType != previous.Bitmap.ColorType) return false;
        int row = checked(W * 4);
        var a = (byte*)Bitmap.GetPixels();
        var b = (byte*)previous.Bitmap.GetPixels();
        int strideA = Bitmap.RowBytes, strideB = previous.Bitmap.RowBytes;
        if (strideA == row && strideB == row)
        {
            int bytes = checked(row * H);
            return new ReadOnlySpan<byte>(a, bytes).SequenceEqual(new ReadOnlySpan<byte>(b, bytes));
        }
        for (int i = 0; i < H; i++)
            if (!new ReadOnlySpan<byte>(a + i * strideA, row)
                .SequenceEqual(new ReadOnlySpan<byte>(b + i * strideB, row))) return false;
        return true;
    }

    // Only the sampled pixels are evaluated for dedup and scene probes.
    // I420 stays in its native matrix through interpolation and encoding.
    internal unsafe DedupGrayFrame Gray(bool full, bool scene, out int r, out int g, out int b)
    {
        int step = full ? 1 : DedupAlgorithms.GrayStep(W, H);
        if (full)
            while (Math.Max(W / step, H / step) > 640 && Math.Min(W / (2 * step), H / (2 * step)) >= 16)
                step *= 2;
        int w = scene ? 32 : (W - 1) / step + 1, h = scene ? 32 : (H - 1) / step + 1;
        int samples = full || scene || step == 1 ? 1 : 2;
        var bytes = new byte[checked(w * h)];
        r = g = b = 0;
        byte* ptr = Bitmap == null ? null : (byte*)Bitmap.GetPixels();
        int stride = Bitmap?.RowBytes ?? 0;
        int area = W * H;
        for (int j = 0; j < h; j++)
        {
            int y0 = scene ? (2*j+1) * H / 64 : j * step;
            for (int i = 0; i < w; i++)
            {
                int x0 = scene ? (2*i+1) * W / 64 : i * step;
                // Sample each cell at the centers of its four quadrants. Include
                // the partial cells at the right and bottom edges.
                int sum = 0;
                for (int dy = 0; dy < samples; dy++)
                for (int dx = 0; dx < samples; dx++)
                {
                    int x = samples == 1 ? x0 : Math.Min(W-1, x0 + (2 * dx + 1) * step / 4);
                    int y = samples == 1 ? y0 : Math.Min(H-1, y0 + (2 * dy + 1) * step / 4);
                    int red, green, blue;
                    if (ptr != null)
                    {
                        var p = ptr + y * stride + x * 4;
                        red = p[2]; green = p[1]; blue = p[0];
                    }
                    else
                    {
                        int uv = area + (y / 2) * (W / 2) + x / 2;
                        int l = Matrix.Yk * (Planes![y * W + x] - Matrix.Yo) + 128;
                        int u = Planes[uv] - 128, v = Planes[uv + area / 4] - 128;
                        red = Math.Clamp((l + Matrix.Rv * v) >> 8, 0, 255);
                        green = Math.Clamp((l - Matrix.Gu * u - Matrix.Gv * v) >> 8, 0, 255);
                        blue = Math.Clamp((l + Matrix.Bu * u) >> 8, 0, 255);
                    }
                    if (scene) { r += red; g += green; b += blue; }
                    sum += (77 * red + 150 * green + 29 * blue) >> 8;
                }
                bytes[j*w+i] = (byte)(sum / (samples * samples));
            }
        }
        r /= bytes.Length; g /= bytes.Length; b /= bytes.Length;
        return new DedupGrayFrame(bytes, w, h);
    }
}

internal sealed record VideoPacket(VideoBuffer Frame, double Duration, bool Last, bool RepeatOutput = false) : IDisposable
{
    public void Dispose() => Frame.Dispose();
}
