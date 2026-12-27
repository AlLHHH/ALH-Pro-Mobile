using System;

namespace ALHProMobile.Services;

// Compare against what was actually sent to the encoder. Natural gradients,
// test bars, black intros and repeated frames are all legitimate input.
internal sealed class FrameSignature
{
    private const int Columns = 16, Rows = 12, Cells = Columns * Rows;
    private readonly byte[] samples = new byte[Cells * 3];

    private static int Area(int w, int h, int length)
    {
        int area = checked(w * h);
        if (w < 2 || h < 2 || ((w | h) & 1) != 0 || length < checked(area + area / 2))
            throw new ArgumentException("校验帧尺寸或像素缓冲不完整");
        return area;
    }

    // Every probe row and column has different luma and chroma. A replicated
    // scanline, a stride error, or swapped UV can survive a timestamp check.
    internal static void FillProbe(Span<byte> buffer, int w, int h, bool nv12)
    {
        int area = Area(w, h, buffer.Length);
        int cw = w / 2, ch = h / 2;
        for (int row = 0; row < Rows; row++)
        {
            int top = row * ch / Rows, bottom = (row + 1) * ch / Rows;
            if (top == bottom) continue;
            var luma = buffer.Slice(top * 2 * w, w);
            var u = buffer.Slice(area + top * (nv12 ? w : cw), nv12 ? w : cw);
            var v = nv12 ? default : buffer.Slice(area + area / 4 + top * cw, cw);
            for (int col = 0; col < Columns; col++)
            {
                int left = col * cw / Columns, right = (col + 1) * cw / Columns;
                int key = (col * 3 + row * 5 + (col ^ row) / 2);
                luma.Slice(2 * left, 2 * (right - left)).Fill((byte)(56 + (key % 4) * 43));
                byte blue = (byte)(((col + row) & 1) == 0 ? 92 : 164);
                byte red = (byte)(((col / 2 + row) & 1) == 0 ? 164 : 92);
                if (nv12)
                    for (int x = left; x < right; x++) { u[2*x] = blue; u[2*x+1] = red; }
                else
                {
                    u.Slice(left, right - left).Fill(blue);
                    v.Slice(left, right - left).Fill(red);
                }
            }
            for (int y = top; y < bottom; y++)
            {
                if (y > top)
                {
                    luma.CopyTo(buffer.Slice(2*y*w, w));
                    u.CopyTo(buffer.Slice(area + y*u.Length, u.Length));
                    if (!nv12) v.CopyTo(buffer.Slice(area + area/4 + y*cw, cw));
                }
                luma.CopyTo(buffer.Slice((2*y+1)*w, w));
            }
        }
    }

    internal FrameSignature(ReadOnlySpan<byte> data, int w, int h, bool nv12)
    {
        int area = Area(w, h, data.Length);
        int cw = w / 2, ch = h / 2;
        int patch = Math.Clamp(Math.Min(cw / Columns, ch / Rows) / 2, 1, 3);
        for (int j = 0; j < Rows; j++)
        for (int i = 0; i < Columns; i++)
        {
            int left = Math.Clamp((2*i+1)*cw/(2*Columns) - patch/2, 0, cw-patch);
            int top = Math.Clamp((2*j+1)*ch/(2*Rows) - patch/2, 0, ch-patch);
            int luma = 0, blue = 0, red = 0;
            for (int y = top; y < top + patch; y++)
            for (int x = left; x < left + patch; x++)
            {
                int p = 2 * (y*w + x);
                luma += data[p] + data[p+1] + data[p+w] + data[p+w+1];
                int uv = area + (y*cw + x) * (nv12 ? 2 : 1);
                blue += data[uv];
                red += data[uv + (nv12 ? 1 : area/4)];
            }
            int k = 3 * (j*Columns + i), n = patch * patch;
            samples[k] = (byte)(luma / (4*n));
            samples[k+1] = (byte)(blue / n);
            samples[k+2] = (byte)(red / n);
        }
    }

    internal bool Matches(FrameSignature decoded, bool probe, out string detail)
    {
        int y = 0, uv = 0, bad = 0;
        for (int k = 0; k < samples.Length; k += 3)
        {
            int dy = Math.Abs(samples[k] - decoded.samples[k]);
            int du = Math.Abs(samples[k+1] - decoded.samples[k+1]);
            int dv = Math.Abs(samples[k+2] - decoded.samples[k+2]);
            y += dy;
            uv += du + dv;
            if (dy > 38 || Math.Max(du, dv) > 36) bad++;
        }
        detail = $"亮度差 {y/(double)Cells:0.0}，色差 {uv/(2.0*Cells):0.0}，异常区域 {bad}/{Cells}";
        // Real images can contain very fine texture at a deliberately low
        // bitrate. Only reject widespread, severe changes on actual footage.
        return probe ? y < 16*Cells && uv < 32*Cells && bad < Cells/5
                     : (y < 29*Cells && uv < 46*Cells) || bad < Cells/3;
    }
}
