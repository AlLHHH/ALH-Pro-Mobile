using System;
using System.Buffers;
using System.Threading;

namespace ALHProMobile.Services;

// Frame-local corrections. Never edit the source bitmap or the reuse cache.
internal static class AnimeReconstruction
{
    // C4F32_DS works on luminance. Narrow a soft transition before inference
    // only when three successive slopes agree. A step, a single weak gradient
    // and a local extremum should not produce a second outline.
    internal static void PrepareEdges(Span<float> rgb, int width, int height, CancellationToken token)
    {
        if (width <= 0 || height <= 0 || checked(width * height * 3) > rgb.Length)
            throw new ArgumentException("动漫超分输入平面长度不足");
        token.ThrowIfCancellationRequested();
        if (width < 5 || height < 5) return;
        int plane = width * height;
        var rows = ArrayPool<float>.Shared.Rent(checked(width * 5));
        try
        {
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                int row = y % 5 * width;
                for (int x = 0, i = y * width; x < width; x++, i++)
                    rows[row + x] = 255f * (.2126f * rgb[i] + .7152f * rgb[i + plane] + .0722f * rgb[i + 2 * plane]);
                if (y < 4) continue;
                int up2 = (y - 4) % 5 * width, up = (y - 3) % 5 * width;
                int center = (y - 2) % 5 * width, down = (y - 1) % 5 * width;
                for (int x = 2, i = (y - 2) * width + 2; x < width - 2; x++, i++)
                {
                    int p = center + x;
                    float v = rows[p], l = rows[p - 1], r = rows[p + 1], t = rows[up + x], b = rows[down + x];
                    float dx = Shoulder(rows[p - 2], l, v, r, rows[p + 2]);
                    float dy = Shoulder(rows[up2 + x], t, v, b, rows[row + x]);
                    if (dx + dy == 0) continue;
                    float contrast = Math.Max(Math.Abs(l - r), Math.Abs(t - b));
                    float strength = Math.Clamp((175 - contrast) / 80f, .15f, 1f);
                    float delta = Math.Clamp(.8f * (dx + dy) * strength, -14f, 14f) / 255f;
                    // Keep hue and stay within gamut, including saturated colors.
                    float red = rgb[i], green = rgb[i + plane], blue = rgb[i + 2 * plane];
                    delta = Math.Clamp(delta, -Math.Min(red, Math.Min(green, blue)),
                        1f - Math.Max(red, Math.Max(green, blue)));
                    rgb[i] = red + delta;
                    rgb[i + plane] = green + delta;
                    rgb[i + 2 * plane] = blue + delta;
                }
            }
        }
        finally { ArrayPool<float>.Shared.Return(rows); }
    }

    private static float Shoulder(float ll, float l, float v, float r, float rr)
    {
        float a = v - l, b = r - v;
        if (a * b <= 0) return 0;
        bool left = Math.Abs(a) > Math.Abs(b);
        float peak = Math.Abs(left ? a : b);
        if (peak <= 5) return 0;
        float outer = left ? l - ll : rr - r;
        float support = Math.Min(Math.Abs(left ? b : a), a > 0 ? outer : -outer);
        float excess = support - (.13f * peak + 1);
        if (excess <= 0) return 0;
        float weight = Math.Min(1, excess * 6.4f / (peak + 4)) * Math.Min(1, (peak - 5) / 16);
        return Math.Clamp((a - b) * .25f * weight, (Math.Min(l, r) - v) * .65f, (Math.Max(l, r) - v) * .65f);
    }

    // AnimeVideoV3: project the model output back to the source grid once.
    // Keep the existing luma response and independently bound color drift.
    private readonly record struct Correction(int B, int G, int R)
    {
        public static Correction Blend(Correction a, Correction b, int wa, int wb) =>
            new(a.B * wa + b.B * wb, a.G * wa + b.G * wb, a.R * wa + b.R * wb);
    }

    private static int Chroma(int diff) => Math.Clamp(diff - Math.Clamp(diff, -2, 2), -10, 10);

    private static byte Shift(byte value, int correction, int divisor)
    {
        if (Math.Abs(correction) < divisor / 2) return value;
        int delta = (correction + (correction > 0 ? divisor / 2 : -divisor / 2)) / divisor;
        return (byte)Math.Clamp(value + delta, 0, 255);
    }

    internal static void Apply(ReadOnlySpan<byte> source, int sourceStride, int width, int height,
        Span<byte> output, int outputStride, int scale, CancellationToken token)
    {
        if (scale is < 2 or > 4 || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale));
        int ow = checked(width * scale), oh = checked(height * scale);
        if (sourceStride < checked(width * 4) || outputStride < checked(ow * 4) ||
            source.Length < checked((height - 1) * sourceStride + width * 4) ||
            output.Length < checked((oh - 1) * outputStride + ow * 4))
            throw new ArgumentException("动漫超分像素行长度不足");

        // Compute both source rows before changing their output pixels. The
        // previous row is kept until its last bilinear contribution is used.
        var buffer = ArrayPool<Correction>.Shared.Rent(checked(width + 2 * ow));
        try
        {
            var errors = buffer.AsSpan(2 * ow, width);
            int step = scale * 2, denominator = step * step * 5;
            int computed = -1;
            for (int y = 0; y < oh; y++)
            {
                token.ThrowIfCancellationRequested();
                int fy = Math.Clamp(2 * y + 1 - scale, 0, (height - 1) * step);
                int top = fy / step, bottom = Math.Min(top + 1, height - 1);
                while (computed < bottom)
                {
                    int sy = ++computed;
                    var input = source.Slice(sy * sourceStride, width * 4);
                    for (int x = 0; x < width; x++)
                    {
                        int sum = 0, blue = 0, green = 0, red = 0;
                        int minLuma = 255, maxLuma = 0;
                        for (int j = 0; j < scale; j++)
                        {
                            int pos = (sy * scale + j) * outputStride + x * scale * 4;
                            for (int k = 0; k < scale; k++, pos += 4)
                            {
                                int yVal = Luma(output, pos);
                                sum += yVal;
                                if (yVal < minLuma) minLuma = yVal;
                                if (yVal > maxLuma) maxLuma = yVal;
                                blue += output[pos];
                                green += output[pos + 1];
                                red += output[pos + 2];
                            }
                        }
                        int area = scale * scale;
                        int difference = Luma(input, x * 4) - (sum + area / 2) / area;
                        // 若模型已在块内重建清晰轮廓，不再用亮度回拉柔化细线；
                        // 仅在低对比/被抹平区域保留平滑衰减的亮度恢复，同时保留色度防偏色。
                        int contrast = maxLuma - minLuma;
                        int luma = 0;
                        if (contrast < 18)
                        {
                            int raw = Math.Clamp(difference - Math.Clamp(difference, -6, 6), -22, 22);
                            luma = raw * (18 - contrast) / 18;
                        }
                        int p = x * 4;
                        errors[x] = new Correction(
                            luma + Chroma(input[p] - (blue + area / 2) / area - difference),
                            luma + Chroma(input[p + 1] - (green + area / 2) / area - difference),
                            luma + Chroma(input[p + 2] - (red + area / 2) / area - difference));
                    }
                    var row = buffer.AsSpan((sy & 1) * ow, ow);
                    for (int x = 0; x < ow; x++)
                    {
                        int fx = Math.Clamp(2 * x + 1 - scale, 0, (width - 1) * step);
                        int left = fx / step, weight = fx - left * step;
                        row[x] = Correction.Blend(errors[left], errors[Math.Min(left + 1, width - 1)], step - weight, weight);
                    }
                }
                var a = buffer.AsSpan((top & 1) * ow, ow);
                var b = buffer.AsSpan((bottom & 1) * ow, ow);
                var dest = output.Slice(y * outputStride, ow * 4);
                int mix = fy - top * step;
                for (int x = 0; x < ow; x++)
                {
                    var v = Correction.Blend(a[x], b[x], step - mix, mix);
                    if ((v.B | v.G | v.R) == 0) continue;
                    int p = x * 4;
                    dest[p] = Shift(dest[p], v.B * 4, denominator);
                    dest[p+1] = Shift(dest[p+1], v.G * 4, denominator);
                    dest[p+2] = Shift(dest[p+2], v.R * 4, denominator);
                }
            }
        }
        finally { ArrayPool<Correction>.Shared.Return(buffer); }
    }

    private static int Luma(ReadOnlySpan<byte> bgra, int p) =>
        (29 * bgra[p] + 150 * bgra[p+1] + 77 * bgra[p+2] + 128) >> 8;
}
