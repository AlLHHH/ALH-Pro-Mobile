namespace ALHProMobile.Services;

internal static class PlaneLayout
{
    internal static void Pack(ReadOnlySpan<byte> src, int stride, int step, int w, int h, Span<byte> dest)
    {
        if (w < 1 || h < 1 || step < 1 || stride < (w - 1L) * step + 1 ||
            (h - 1L) * stride + (w - 1L) * step >= src.Length || (long)w * h > dest.Length)
            throw new InvalidOperationException("解码器 YUV 平面长度或步幅无效");
        if (step == 1 && stride == w)
        {
            src[..(w * h)].CopyTo(dest);
            return;
        }
        for (int y = 0; y < h; y++)
        {
            var row = src[(y * stride)..];
            var target = dest.Slice(y * w, w);
            if (step == 1) row[..w].CopyTo(target);
            else for (int x = 0; x < w; x++) target[x] = row[x * step];
        }
    }

    internal static void ForEncoder(ReadOnlySpan<byte> src, Span<byte> dest, int luma, bool nv12)
    {
        int q = luma / 4;
        if (luma <= 0 || (luma & 3) != 0 || luma + 2L*q > Math.Min(src.Length, dest.Length))
            throw new InvalidOperationException("I420 缓冲不足");
        if (!nv12) { src[..(luma + 2*q)].CopyTo(dest); return; }
        src[..luma].CopyTo(dest);
        for (int i = 0; i < q; i++)
        {
            dest[luma + 2*i] = src[luma + i];
            dest[luma + 2*i+1] = src[luma + q + i];
        }
    }
}
