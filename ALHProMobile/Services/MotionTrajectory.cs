using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// Register an ALH phase near each endpoint. Flow determines the path,
// but all colours along it come from that one real frame. In particular,
// an occluded eye or strand cannot be painted by an invented contour.
internal sealed class MotionTrajectory
{
    private const int Step = 24;
    private const int MaskStep = 8;
    private readonly int width, height, cols, rows, maskCols, maskRows;
    private readonly record struct Match(int X, int Y, int Weight);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Vector(int X, int Y);
    private readonly Match[] matches;
    private readonly Vector[] field;
    private readonly byte[] activity, expanded;
    // CPU-only interpolation cells. Keep the GPU mask and Q8 vectors unchanged.
    private readonly uint[] cells;
    private bool hasActivity, hasMotion;
    internal bool HasActivity => hasActivity;
    internal bool HasMotion => hasMotion;
    // Read-only views, valid until the next Track / Measure. GPU uses
    // std430 ivec2 (signed Q8), followed by a separate packed byte mask.
    internal ReadOnlySpan<byte> Vectors => MemoryMarshal.AsBytes(field.AsSpan());
    internal ReadOnlySpan<byte> Activity => activity;
    internal int Size => width * height * 3 / 2;

    // Need a full 5x5 neighbourhood for motion consensus.
    internal static bool Fits(int w, int h) => Math.Min(w, h) >= 5 * Step;

    internal MotionTrajectory(int w, int h)
    {
        width = w;
        height = h;
        cols = (w+Step-1)/Step;
        rows = (h+Step-1)/Step;
        maskCols = (w+MaskStep-1)/MaskStep;
        maskRows = (h+MaskStep-1)/MaskStep;
        matches = new Match[cols*rows];
        field = new Vector[cols*rows];
        activity = new byte[maskCols*maskRows];
        expanded = new byte[activity.Length];
        cells = new uint[activity.Length];
    }

    // Static protection is a continuous patch weight. A per-pixel gate on
    // the endpoint difference can cut holes through a moving silhouette.
    internal void Measure(byte[] a, byte[] b, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (a.AsSpan(0, width*height).SequenceEqual(b.AsSpan(0, width*height)))
        {
            Array.Clear(activity);
            hasActivity = false;
            return;
        }
        int peak = 0;
        for (int y = 0; y < maskRows; y++)
        {
            token.ThrowIfCancellationRequested();
            int top = Math.Min(height-MaskStep, y*MaskStep);
            for (int x = 0; x < maskCols; x++)
            {
                int left = Math.Min(width-MaskStep, x*MaskStep);
                int total = 0, low = 255, high = 0;
                for (int j = top; j < top+MaskStep; j+=2)
                for (int i = j*width+left; i < j*width+left+MaskStep; i+=2)
                {
                    total += Math.Clamp(Math.Abs(a[i]-b[i])-3, 0, 32);
                    low = Math.Min(low, Math.Min(a[i],b[i]));
                    high = Math.Max(high, Math.Max(a[i],b[i]));
                }
                // Tag persistent, textured patches (such as captions). A
                // matching flat patch may still lie on the object's path.
                int value = total == 0 && high-low > 16 ? 1 : Math.Clamp((total-12)*2, 0, 255);
                activity[y*maskCols+x] = (byte)value;
                peak = Math.Max(peak, value);
            }
        }
        // A mask containing only protected patches (1) and zeros cannot
        // reach the feather threshold, even with all 16 weights present.
        hasActivity = peak > 1;
        if (!hasActivity)
        {
            Array.Clear(activity);
            return;
        }

        // Slide three vertical columns across each row. Repeating the edge
        // is equivalent to clipping the max and clamping the weighted sum.
        for (int y = 0; y < maskRows; y++)
        {
            int first = y*maskCols, last = first+maskCols-1;
            int up = y == 0 ? 0 : maskCols, down = y+1 == maskRows ? 0 : maskCols;
            int MaxColumn(int i) => Math.Max(activity[i-up], Math.Max(activity[i], activity[i+down]));
            int centre = MaxColumn(first), left = centre;
            for (int i = first; i <= last; i++)
            {
                int right = MaxColumn(Math.Min(i+1,last));
                expanded[i] = (byte)Math.Max(centre, Math.Max(left,right));
                left = centre;
                centre = right;
            }
        }
        for (int y = 0; y < maskRows; y++)
        {
            int first = y*maskCols, last = first+maskCols-1;
            int up = y == 0 ? 0 : maskCols, down = y+1 == maskRows ? 0 : maskCols;
            int Column(int i) => expanded[i-up]+2*expanded[i]+expanded[i+down];
            int centre = Column(first), left = centre;
            for (int i = first; i <= last; i++)
            {
                int right = Column(Math.Min(i+1,last));
                int total = left+2*centre+right;
                activity[i] = activity[i] == 1 || total < 32 ? (byte)0 : (byte)((total+8)>>4);
                left = centre;
                centre = right;
            }
        }
        for (int y = 0; y < maskRows; y++)
        {
            int last = (y+1)*maskCols-1, down = y+1 == maskRows ? 0 : maskCols;
            for (int i = y*maskCols; i <= last; i++)
            {
                int j = Math.Min(i+1,last);
                cells[i] = (uint)(activity[i] | activity[j]<<8 | activity[i+down]<<16 | activity[j+down]<<24);
            }
        }
    }

    // A sparse, overlapping luma patch. Use the previous two fits as
    // candidates only; every offset must improve this patch's own error.
    private Match Fit(byte[] src, byte[] taps, int phase, int col, int row, int search)
    {
        const int radius = 16;
        int cx = Math.Clamp(col*Step + Step/2, radius, width-radius);
        int cy = Math.Clamp(row*Step + Step/2, radius, height-radius);
        int origin = (cy-radius+2)*width + cx-radius+2;
        int best = int.MaxValue, mx = 0, my = 0;
        void Try(int dx, int dy)
        {
            if (Math.Abs(dx) >= 2*search || Math.Abs(dy) >= 2*search) return;
            if (cx+dx < radius || cx+dx > width-radius ||
                cy+dy < radius || cy+dy > height-radius) return;
            int sum = 2*(Math.Abs(dx)+Math.Abs(dy));
            int offset = phase+dy*width+dx;
            for (int j = 0; j < 8 && sum < best; j++)
            {
                int p = origin + j*4*width;
                for (int i = p; i < p+32; i+=4)
                    sum += Math.Min(80, Math.Abs(src[i]-taps[i+offset]));
            }
            if (sum < best) (best,mx,my) = (sum,dx,dy);
        }
        Try(0,0);
        int baseline = best;
        if (baseline < 64*2) return default;
        int index = row*cols+col;
        if (col > 0)
        {
            var left = matches[index-1];
            if (left.Weight > 0) Try(left.X,left.Y);
        }
        if (row > 0)
        {
            var above = matches[index-cols];
            if (above.Weight > 0) Try(above.X,above.Y);
        }
        for (int step = search; step > 0 && best > 32; step >>= 1)
        {
            int x = mx, y = my;
            for (int dy = -step; dy <= step; dy += step)
            for (int dx = -step; dx <= step; dx += step)
                if (dx != 0 || dy != 0) Try(x+dx, y+dy);
        }
        int gain = baseline-best;
        if (gain < 64 || gain*5 < baseline) return default;
        return new(mx, my, Math.Min(gain, 800) * 256 / (baseline+best));
    }

    // Robust local consensus. Inconsistent motion shortens the trajectory
    // instead of jumping to a different part of the subject.
    private Vector Smooth(int col, int row, double scale, int limit)
    {
        int vx = 0, vy = 0, confidence = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int sx = 0, sy = 0, total = 0;
            for (int y = Math.Max(0,row-2); y <= Math.Min(rows-1,row+2); y++)
            for (int x = Math.Max(0,col-2); x <= Math.Min(cols-1,col+2); x++)
            {
                var m = matches[y*cols+x];
                if (m.Weight == 0) continue;
                int weight = m.Weight*(3-Math.Abs(col-x))*(3-Math.Abs(row-y));
                if (pass != 0)
                    weight = weight*16/(3+Math.Abs(m.X-vx)+Math.Abs(m.Y-vy));
                sx += weight*m.X;
                sy += weight*m.Y;
                total += weight;
            }
            if (total == 0) return default;
            if (pass == 0)
            {
                vx = sx/total;
                vy = sy/total;
                confidence = Math.Min(256,total/4);
                continue;
            }
            double factor = scale*confidence/total;
            double length = Math.Sqrt((double)sx*sx + (double)sy*sy)*factor/256;
            // Round off excessive displacement before it spans multiple
            // features. A soft knee avoids a visible step as speed varies.
            factor /= Math.Sqrt(1+length*length/(limit*limit));
            return new((int)Math.Round(sx*factor),(int)Math.Round(sy*factor));
        }
        return default;
    }

    internal void Track(byte[] src, byte[] taps, int phase, double scale, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (src.AsSpan(0, width*height).SequenceEqual(taps.AsSpan(phase, width*height)))
        {
            Array.Clear(field);
            hasMotion = false;
            return;
        }
        int search = Math.Max(width,height) >= 800 ? 16 : 4;
        int limit = Math.Clamp(Math.Max(width,height)/28, 12, 44);
        int weights = 0;
        for (int y = 0; y < rows; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < cols; x++)
            {
                var match = Fit(src, taps, phase, x, y, search);
                matches[y*cols+x] = match;
                weights |= match.Weight;
            }
        }
        // Fit reads only earlier entries from this pass. Stale matches
        // never participate when a preceding identical frame skipped Fit.
        hasMotion = weights != 0 && scale != 0;
        if (!hasMotion)
        {
            Array.Clear(field);
            return;
        }
        for (int y = 0; y < rows; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < cols; x++)
                field[y*cols+x] = Smooth(x, y, scale, limit);
        }
    }

    // Interpolate direction, not rendered blocks. Q8 coordinates keep
    // the same path in full-resolution luma and half-resolution chroma.
    private Vector At(int x, int y)
    {
        int gx = Math.Max(0,x-Step/2), gy = Math.Max(0,y-Step/2);
        int c = gx/Step, r = gy/Step;
        int i = r*cols+c, j = c+1 < cols ? i+1 : i;
        int down = r+1 < rows ? cols : 0;
        int fx = gx%Step, fy = gy%Step;
        var a = field[i]; var b = field[j]; var d = field[i+down]; var e = field[j+down];
        int Mix(int s, int t, int u, int v) =>
            ((s*(Step-fx)+t*fx)*(Step-fy)+(u*(Step-fx)+v*fx)*fy)/(Step*Step);
        return new(Mix(a.X,b.X,d.X,e.X),Mix(a.Y,b.Y,d.Y,e.Y));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Active(int x, int y)
    {
        int gx = Math.Max(0,x-MaskStep/2), gy = Math.Max(0,y-MaskStep/2);
        uint cell = cells[(gy/MaskStep)*maskCols+gx/MaskStep];
        if (cell == 0) return 0;
        if (cell == uint.MaxValue) return 255;
        int fx = gx%MaskStep, fy = gy%MaskStep;
        // Two independent horizontal blends in 16-bit lanes (max 8*255).
        int pair = (int)(cell & 0x00ff00ff)*(MaskStep-fx) + (int)((cell>>8) & 0x00ff00ff)*fx;
        return ((pair & 65535)*(MaskStep-fy)+(pair>>16)*fy)/(MaskStep*MaskStep);
    }

    [DllImport("alhpix", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int alh_motion_sample_rows(
        byte* src, int srcLength, byte* dest, int destLength, int w, int h,
        Vector* vectors, int count, uint* mask, int maskCount, int first, int end);

    private static volatile bool nativeUnavailable;

    // The existing worker budget owns the stripes. Split each again so even
    // a large 4K frame has cancellation points inside the native pass.
    internal unsafe bool TryNativeSample(byte[] src, byte[] dest, int workers, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsAndroid() || nativeUnavailable || !hasMotion || !hasActivity ||
            src == dest || src.Length < Size || dest.Length < Size) return false;
        int failed = 0;
        void Stripe(int part)
        {
            int first = height/2*part/workers*2, end = height/2*(part+1)/workers*2;
            try
            {
                fixed (byte* input = src, output = dest)
                fixed (Vector* vectors = field)
                fixed (uint* mask = cells)
                {
                    for (int y = first; y < end && Volatile.Read(ref failed) == 0; y += 64)
                    {
                        token.ThrowIfCancellationRequested();
                        if (alh_motion_sample_rows(input, src.Length, output, dest.Length,
                            width, height, vectors, field.Length, mask, cells.Length, y, Math.Min(y+64,end)) != 0)
                            Interlocked.Exchange(ref failed, 1);
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                nativeUnavailable = true;
                Interlocked.Exchange(ref failed, 1);
            }
        }
        if (workers == 1) Stripe(0);
        else Parallel.For(0, workers, new ParallelOptions
        {
            CancellationToken = token, MaxDegreeOfParallelism = workers
        }, Stripe);
        token.ThrowIfCancellationRequested();
        // A failed stripe invalidates the entire pass. The caller rewrites all
        // three planes with the original managed implementation on failure.
        return failed == 0;
    }

    internal void SampleFrame(byte[] src, byte[] dest, int workers, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!hasActivity || !hasMotion)
        {
            src.AsSpan(0, width*height+2*(width/2)*(height/2)).CopyTo(dest);
            return;
        }
        void Stripe(int part)
        {
            int start = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                int divisor = plane == 0 ? 1 : 2;
                int w = width / divisor, h = height / divisor;
                int end = h * (part + 1) / workers;
                for (int y = h * part / workers; y < end; y++)
                {
                    token.ThrowIfCancellationRequested();
                    int i = start + y * w;
                    for (int x = 0; x < w; x++, i++)
                        dest[i] = (byte)Sample(src, i, x, y, divisor);
                }
                start += w * h;
            }
        }
        if (workers == 1) Stripe(0);
        else Parallel.For(0, workers, new ParallelOptions
        {
            CancellationToken = token, MaxDegreeOfParallelism = workers
        }, Stripe);
    }

    // Include the end of each plane (I420 planes need not be word-aligned)
    // and vary the interior checks on every dispatch.
    internal bool CheckSamples(byte[] src, byte[] dest, int iteration)
    {
        int start = 0;
        uint seed = (uint)iteration;
        for (int plane = 0; plane < 3; plane++)
        {
            int divisor = plane == 0 ? 1 : 2, w = width / divisor, area = w * (height / divisor);
            int h = height / divisor;
            for (int k = 0; k < 75; k++)
            {
                seed = unchecked(seed * 1664525 + 1013904223);
                int pos = k switch
                {
                    0 => 0,
                    1 => area - 1,
                    < 66 => (int)(seed % (uint)area),
                    // Keep deterministic coverage of all nine interior regions,
                    // including the exact centre even on 4K and chroma planes.
                    _ => ((k - 66) / 3 + 1) * h / 4 * w + ((k - 66) % 3 + 1) * w / 4
                };
                int i = start + pos;
                if (dest[i] != Sample(src, i, pos % w, pos / w, divisor)) return false;
            }
            start += area;
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Sample(byte[] src, int i, int x, int y, int divisor)
    {
        if (!hasActivity || !hasMotion) return src[i];
        int alpha = Active(x*divisor,y*divisor);
        return alpha == 0 ? src[i] : Trace(src,i,x,y,divisor,alpha);
    }

    private int Trace(byte[] src, int i, int x, int y, int divisor, int alpha)
    {
        var v = At(x*divisor,y*divisor);
        int dx = -v.X/divisor, dy = -v.Y/divisor;
        int extent = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (extent < 32) return src[i];
        int steps = Math.Min(22, (extent+255)>>8);
        int w = width/divisor, h = height/divisor;
        int sx = dx/steps, sy = dy/steps;
        // Signed integer division truncates toward zero at both stages.
        int px = sx/2, py = sy/2;
        int sum = 0, weight = steps*(steps+1)/2;
        int margin = (extent>>8)+2;
        bool inside = x>=margin && x<w-margin && y>=margin && y<h-margin;
        for (int wk = steps; wk > 0; wk--, px+=sx, py+=sy)
        {
            int xx = px>>8, yy = py>>8;
            if (!inside && ((uint)(x+xx) >= (uint)(w-1) || (uint)(y+yy) >= (uint)(h-1)))
            {
                weight -= wk*(wk+1)/2;
                break;
            }
            int p = i + yy*w + xx, u = px & 255, t = py & 255;
            int a = src[p], b = src[p+w];
            int top = (a<<8)+(src[p+1]-a)*u;
            int bottom = (b<<8)+(src[p+w+1]-b)*u;
            sum += (((top<<8)+(bottom-top)*t+32768)>>16)*wk;
        }
        if (weight == 0) return src[i];
        int blurred = (sum+weight/2)/weight;
        return alpha == 255 ? blurred : (src[i]*(255-alpha) + blurred*alpha+127)/255;
    }
}
