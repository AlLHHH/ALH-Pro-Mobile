namespace ALHProMobile.Services;

internal static class VideoColorPolicy
{
    // Android ColorUtils can report extended standards when a container
    // specifies the matrix but not the primaries (or vice versa). In particular
    // 71 = ExtendedStart + MatrixBT709 * 7 + PrimariesUnspecified.
    // Do not invent a different matrix for such sources based on their size.
    internal static int Standard(int source, int decoder, int longSide)
    {
        static int Known(int value) => value switch
        {
            1 or 2 or 4 or 6 => value,
            65 or 71 => 1,
            _ => 0
        };
        int standard = Known(source);
        if (standard == 0) standard = Known(decoder);
        return standard == 0 ? (longSide >= 720 ? 1 : 2) : standard;
    }
}

internal static class PlaneLayout
{
    internal const int I420 = 19, Nv12 = 21, Flexible = 0x7f420888;

    // 4:2:0 requires even dimensions. Extend the boundary by a pixel instead
    // of removing a row, shifting the whole image or reading beyond the crop.
    internal static void PadBgra(ReadOnlySpan<byte> source, int stride, int w, int h, Span<byte> result)
    {
        int width = checked(w + (w & 1)), height = checked(h + (h & 1));
        if (w <= 0 || h <= 0 || stride < w * 4L || (h-1L)*stride + w*4L > source.Length ||
            (long)width * height > result.Length / 4)
            throw new InvalidOperationException("奇数尺寸视频边缘缓冲不足");
        int row = width * 4;
        for (int y=0; y<h; y++)
        {
            var dst = result.Slice(y*row, row);
            source.Slice(y*stride, w*4).CopyTo(dst);
            if (width != w) dst.Slice(w*4-4,4).CopyTo(dst[(w*4)..]);
        }
        if (height != h) result.Slice((h-1)*row, row).CopyTo(result[(h*row)..]);
    }

    internal static bool DirectEncode(int format, bool imageInput, bool keep, int w, int h, int stride) =>
        !imageInput && !keep && format is I420 or Nv12 && w > 0 && h > 0 &&
        ((w | h) & 1) == 0 && (long)w * h <= int.MaxValue / 4 && stride == 4L * w;

    // Packed BGRA readers see the opposite channels for RGBA. Remap the
    // matrix once per frame instead of swapping two bytes in every pixel.
    internal static (int r, int b) Channels(int r, int b, bool rgba) => rgba ? (b, r) : (r, b);

    // Flexible is an Image contract. Its backing bytes may be planar or
    // interleaved and must never be filled by assuming a fixed layout.
    internal static int[] EncoderFormats(IList<int> reported) =>
        new[] { Nv12, I420, Flexible }.Where(reported.Contains).ToArray();

    internal static string Describe(int id) => id switch
    {
        I420 => "I420 (19)",
        Nv12 => "NV12 (21)",
        Flexible => "YUV420 Flexible",
        _ => $"格式 {id}"
    };

    // Image.CropRect uses exclusive edges in luma coordinates. The last row
    // of a plane can end immediately after the last visible sample.
    internal static int CropOffset(int left, int top, int w, int h,
        int rowStride, int pixelStride, int remaining)
    {
        long right = (long)left + w - 1, bottom = (long)top + h - 1;
        if (left < 0 || top < 0 || w <= 0 || h <= 0 || right >= int.MaxValue ||
            bottom >= int.MaxValue || pixelStride <= 0 || right * pixelStride >= rowStride ||
            bottom * rowStride + right * pixelStride >= remaining)
            throw new InvalidOperationException("YUV 裁剪范围超出平面或步幅无效");
        return top * rowStride + left * pixelStride;
    }

    internal static void WritePlane(ReadOnlySpan<byte> packed, int w, int h,
        Span<byte> destination, int rowStride, int pixelStride)
    {
        if (w < 1 || h < 1 || pixelStride < 1 || (long)w*h > packed.Length ||
            rowStride <= (w - 1L)*pixelStride ||
            (h - 1L)*rowStride + (w - 1L)*pixelStride >= destination.Length)
            throw new InvalidOperationException("编码器 YUV 平面长度或步幅无效");
        if (pixelStride == 1 && rowStride == w)
        {
            packed[..(w*h)].CopyTo(destination);
            return;
        }
        for (int y = 0; y < h; y++)
        {
            var src = packed.Slice(y*w, w);
            var target = destination[(y*rowStride)..];
            if (pixelStride == 1) src.CopyTo(target);
            else for (int x = 0; x < w; x++) target[x*pixelStride] = src[x];
        }
    }

    // A ByteBuffer fallback is only defined for linear 8-bit 4:2:0 output.
    // The caller supplies the BufferInfo window, starting at its own offset.
    internal static void FromDecoder(ReadOnlySpan<byte> data, int format, int stride, int slice,
        int left, int top, int w, int h, Span<byte> packed)
    {
        if ((format != I420 && format != Nv12) || left < 0 || top < 0 ||
            w <= 0 || h <= 0 || ((left | top | w | h | stride | slice) & 1) != 0 ||
            (long)left + w > stride || (long)top + h > slice ||
            (long)w*h > packed.Length * 2L/3 || (long)stride*slice >= data.Length)
            throw new InvalidOperationException("解码器缓冲布局不适用于 8 位 YUV420");
        int area = w*h, luma = stride*slice;
        int step = format == Nv12 ? 2 : 1;
        int chromaStride = stride / 2 * step;
        long u = luma + (long)top/2*chromaStride + left/2*step;
        long v = u + (step == 2 ? 1 : luma / 4);
        if (v + (h/2-1L)*chromaStride + (w/2-1L)*step >= data.Length)
            throw new InvalidOperationException("解码器 YUV 数据不完整");
        Pack(data[(top*stride+left)..], stride, 1, w, h, packed);
        Pack(data[(int)u..], chromaStride, step, w/2, h/2, packed[area..]);
        Pack(data[(int)v..], chromaStride, step, w/2, h/2, packed[(area+area/4)..]);
    }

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
