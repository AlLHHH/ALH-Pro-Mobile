#nullable enable
using System;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

/// <summary>
/// 纯托管 NHWC 像素布局转换工具：供 LiteRT（天玑 / Google Tensor）直接跳过 NCHW 中间转置，
/// 一步完成 Reflect101 预填充与 BGRA/RGBA ↔ NHWC float32 往返。
/// 无 Android / Skia 依赖，直接纳入 InferenceLifecycle 单测。
/// </summary>
internal static class NhwcPixelLayout
{
    private static readonly float[] ByteToFloat01 = BuildByteToFloat01();

    private static float[] BuildByteToFloat01()
    {
        float[] lut = new float[256];
        for (int i = 0; i < 256; i++)
        {
            lut[i] = i / 255f;
        }
        return lut;
    }

    internal static int Reflect101Index(int i, int n)
    {
        if (n <= 1)
        {
            return 0;
        }
        if ((uint)i < (uint)n) return i;
        long period = 2L * (n - 1);
        long m = i % period;
        if (m < 0)
        {
            m += period;
        }
        if (m >= n)
        {
            m = period - m;
        }
        return (int)m;
    }

    internal static unsafe void BgraToNhwcPadded(
        byte* srcBase,
        int srcStride,
        bool isRgba,
        int rawW,
        int rawH,
        int padL,
        int padT,
        int dstW,
        int dstH,
        float[] dstNhwc)
    {
        if (rawW <= 0 || rawH <= 0 || dstW <= 0 || dstH <= 0)
            throw new ArgumentOutOfRangeException(nameof(dstW), "NHWC 转换尺寸必须大于 0");
        if (srcBase == null)
            throw new ArgumentNullException(nameof(srcBase));
        if (srcStride < 4L * rawW || padL < 0 || padT < 0)
            throw new ArgumentException("NHWC 源行跨度或填充无效");
        int required = checked(dstW * dstH * 3);
        if (dstNhwc.Length < required)
            throw new ArgumentException($"NHWC 目标缓冲不足: {dstNhwc.Length} < {required}", nameof(dstNhwc));

        int rOff = isRgba ? 0 : 2;
        int bOff = isRgba ? 2 : 0;
        int start = Math.Min(padL, dstW);
        int end = start + Math.Min(rawW, dstW - start);
        int border = start + (dstW - end);
        int[] xmap = border == 0 ? Array.Empty<int>() : new int[border];
        for (int x = 0; x < start; x++)
            xmap[x] = Reflect101Index(x - padL, rawW) * 4;
        for (int x = end; x < dstW; x++)
            xmap[start + (x - end)] = Reflect101Index(x - padL, rawW) * 4;
        float[] lut = ByteToFloat01;
        int bands = Math.Min(Math.Max(1, Environment.ProcessorCount), dstH);
        Parallel.For(0, bands, band =>
        {
            int y0 = (int)((long)dstH * band / bands);
            int y1 = (int)((long)dstH * (band + 1) / bands);
            fixed (float* pLut = lut)
            fixed (float* pDst = dstNhwc)
            fixed (int* pXmap = xmap)
            {
                for (int y = y0; y < y1; y++)
                {
                    byte* srcRow = srcBase + (long)Reflect101Index(y - padT, rawH) * srcStride;
                    float* dstPtr = pDst + (long)y * dstW * 3L;
                    for (int x = 0; x < start; x++)
                    {
                        byte* p = srcRow + pXmap[x];
                        dstPtr[0] = pLut[p[rOff]];
                        dstPtr[1] = pLut[p[1]];
                        dstPtr[2] = pLut[p[bOff]];
                        dstPtr += 3;
                    }
                    byte* pixel = srcRow;
                    for (int x = start; x < end; x++, pixel += 4)
                    {
                        dstPtr[0] = pLut[pixel[rOff]];
                        dstPtr[1] = pLut[pixel[1]];
                        dstPtr[2] = pLut[pixel[bOff]];
                        dstPtr += 3;
                    }
                    for (int x = start; x < border; x++)
                    {
                        byte* p = srcRow + pXmap[x];
                        dstPtr[0] = pLut[p[rOff]];
                        dstPtr[1] = pLut[p[1]];
                        dstPtr[2] = pLut[p[bOff]];
                        dstPtr += 3;
                    }
                }
            }
        });
    }

    internal static unsafe void NhwcToBgraRegion(
        float[] nhwc,
        int planeW,
        int planeH,
        byte* dstBase,
        int dstStride,
        int dstX,
        int dstY,
        int srcX,
        int srcY,
        int copyW,
        int copyH)
    {
        if (copyW <= 0 || copyH <= 0)
        {
            return;
        }
        if (dstBase == null)
            throw new ArgumentNullException(nameof(dstBase));
        if (planeW <= 0 || planeH <= 0 || srcX < 0 || srcY < 0 || dstX < 0 || dstY < 0 ||
            dstStride < ((long)dstX + copyW) * 4 || dstY > int.MaxValue - copyH ||
            srcX > planeW - copyW || srcY > planeH - copyH ||
            nhwc.Length < checked(planeW * planeH * 3))
        {
            throw new InvalidOperationException("NHWC 分块超出画布范围");
        }

        int bands = Math.Min(Math.Max(1, Environment.ProcessorCount), copyH);
        Parallel.For(0, bands, band =>
        {
            int y0 = (int)((long)copyH * band / bands);
            int y1 = (int)((long)copyH * (band + 1) / bands);
            fixed (float* pSrc = nhwc)
            {
                for (int ry = y0; ry < y1; ry++)
                {
                    float* srcPtr = pSrc + ((long)(srcY + ry) * planeW + srcX) * 3L;
                    byte* dstPtr = dstBase + (long)(dstY + ry) * dstStride + (long)dstX * 4L;
                    for (int rx = 0; rx < copyW; rx++)
                    {
                        dstPtr[0] = (byte)Math.Clamp((int)Math.Round(srcPtr[2] * 255f), 0, 255);
                        dstPtr[1] = (byte)Math.Clamp((int)Math.Round(srcPtr[1] * 255f), 0, 255);
                        dstPtr[2] = (byte)Math.Clamp((int)Math.Round(srcPtr[0] * 255f), 0, 255);
                        dstPtr[3] = byte.MaxValue;
                        srcPtr += 3;
                        dstPtr += 4;
                    }
                }
            }
        });
    }

    internal static void NhwcToNchw(ReadOnlySpan<float> nhwc, int w, int h, float[] nchw)
    {
        if (w <= 0 || h <= 0)
            throw new ArgumentOutOfRangeException(nameof(w), "布局转换尺寸必须大于 0");
        int plane = checked(w * h);
        int total = checked(plane * 3);
        if (nhwc.Length < total)
            throw new ArgumentException($"NHWC 输入长度不足: {nhwc.Length} < {total}", nameof(nhwc));
        if (nchw.Length < total)
            throw new ArgumentException($"NCHW 输出长度不足: {nchw.Length} < {total}", nameof(nchw));

        var r = nchw.AsSpan(0, plane);
        var g = nchw.AsSpan(plane, plane);
        var b = nchw.AsSpan(plane * 2, plane);
        for (int i = 0, src = 0; i < plane; i++, src += 3)
        {
            r[i] = nhwc[src];
            g[i] = nhwc[src + 1];
            b[i] = nhwc[src + 2];
        }
    }
}
