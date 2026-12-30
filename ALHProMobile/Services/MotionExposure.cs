#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal enum BlurDirection { Forward, Backward, Both }

internal readonly record struct MotionBlurSettings
{
    internal bool HighQuality { get; }
    internal int Rate { get; }
    internal int Blend { get; }
    internal BlurDirection Direction { get; }
    internal bool Active => Rate > 0 && Blend > 0;
    internal bool Forward => Direction != BlurDirection.Backward;
    internal bool Backward => Direction != BlurDirection.Forward;
    internal MotionBlurSettings(int algorithm, int rate, int blend, int direction)
    {
        HighQuality = algorithm == 1;
        Rate = Math.Clamp(rate, 0, 100);
        Blend = Math.Clamp(blend, 0, 100);
        Direction = direction is 0 or 1 ? (BlurDirection)direction : BlurDirection.Both;
    }

    public override string ToString() =>
        $"{(HighQuality ? "高质量 (ALH)" : "快速")} · 模糊率 {Rate}% · 融合效果 {Blend}% · " +
        (Direction switch { BlurDirection.Forward => "向前", BlurDirection.Backward => "向后", _ => "前后" });
}

// A pair contributes the opening half of B's exposure and the closing half
// of A's. Retain only B's contribution, never an already blurred image.
internal sealed class MotionExposure
{
    private readonly MotionBlurSettings settings;
    private readonly int width, height, size;
    private readonly byte[] past;
    private bool hasPast;
    private readonly int weight;
    private const int Scale = 4096;
    private const int Block = 12;
    private readonly int columns, rows;
    private (int X, int Y)[]? motion;

    internal MotionExposure(int width, int height, MotionBlurSettings settings, int threadBudget = 1)
    {
        if (width < 2 || height < 2 || ((width | height) & 1) != 0)
            throw new ArgumentException("运动模糊需要宽高均为偶数的视频");
        this.width = width;
        this.height = height;
        this.settings = settings;
        workers = (long)width * height < 320 * 240 ? 1 : Math.Clamp(threadBudget, 1, 3);
        size = checked(width * height * 3 / 2);
        past = settings.Backward ? new byte[size] : Array.Empty<byte>();
        columns = (width + Block - 1) / Block;
        rows = (height + Block - 1) / Block;
        weight = (settings.Blend * Scale + 50) / 100;
        if (settings.Direction == BlurDirection.Both) weight /= 2;
    }

    // Preserve the half-shutter preset. Above it, progressively expose up to
    // one neighbouring frame on EACH side, without extrapolating through cuts.
    private double Reach(double intervalRatio)
    {
        double rate = settings.Rate * .01 * Math.Clamp(intervalRatio, 0, 1);
        if (settings.Direction != BlurDirection.Both) return rate;
        double extra = Math.Max(0, rate - .5);
        return .5 * rate + 2 * extra * extra;
    }

    // A single-sided shutter already spans the whole pair at 100%. Shift
    // some exposure towards the far end instead of sampling beyond it.
    private double Tap(double t, double reach)
    {
        if (settings.Direction != BlurDirection.Both && reach > .5)
            t += (reach - .5) * t * (1 - t);
        return t * reach;
    }

    internal float[] Phases(int capacity, double intervalRatio)
    {
        int sides = settings.Direction == BlurDirection.Both ? 2 : 1;
        int count = Math.Min(capacity / sides, sides == 2 ? 3 : 5);
        if (count < 1) throw new InvalidOperationException("当前分辨率超出 ALH 运动模糊的内存上限，请选择快速算法");
        bool track = MotionTrajectory.Fits(width, height);
        if (track) count = Math.Min(count, sides == 2 ? 2 : 3);
        var times = new float[count * sides];
        // If the shutters overlap, both integrations share the same ordered
        // midpoint samples. Never ask the flow kernel to produce duplicates.
        double reach = Math.Min(Reach(intervalRatio), 1.0 / sides);
        for (int i = 0; i < count; i++)
        {
            float t = (float)Tap(PhasePosition(i, count, track && sides == 2), reach);
            if (settings.Forward) times[i] = t;
            if (settings.Backward) times[times.Length - 1 - i] = 1 - t;
        }
        return times;
    }

    // The two middle phases protect against disappearing subjects and
    // fragmentation. Trajectory sampling needs only those plus the selected
    // endpoint(s). Keep the original phase grid for exposure length and VFR.
    internal readonly record struct ExposurePlan(float[] Times, int FullCount, int First, double IntervalRatio);
    private ExposurePlan? cachedPlan;
    private int cachedCapacity;

    internal ExposurePlan Plan(int capacity, double intervalRatio)
    {
        if (cachedCapacity == capacity && cachedPlan is { } previous && previous.IntervalRatio == intervalRatio)
            return previous;
        var times = Phases(capacity, intervalRatio);
        int count = times.Length, first = 0, last = count - 1;
        if (MotionTrajectory.Fits(width, height))
        {
            int probe = TrackingProbe(count, intervalRatio).Index;
            first = (count - 1) / 2;
            last = count / 2;
            if (settings.Forward)
            {
                first = Math.Min(first, probe);
                last = Math.Max(last, probe);
            }
            if (settings.Backward)
            {
                first = Math.Min(first, count - 1 - probe);
                last = Math.Max(last, count - 1 - probe);
            }
            if (first != 0 || last != count - 1) times = times[first..(last + 1)];
        }
        var plan = new ExposurePlan(times, count, first, intervalRatio);
        cachedPlan = plan;
        cachedCapacity = capacity;
        return plan;
    }

    // Fade out tiny changes from codec noise. The static endpoint test is
    // independent of the quality of the flow around a moving silhouette.
    private static int Protect(int source, int sample, int change)
    {
        if (change <= 3) return source;
        if (change >= 11) return sample;
        return source + (sample - source) * (change - 3) / 8;
    }

    private void Store(int i, int a, int b, int ahead, int behind, byte[] output, int support = 0)
    {
        int change = Math.Max(support, Math.Abs(a - b));
        int delta = hasPast ? past[i] - a : 0;
        if (settings.Forward) delta += Protect(a, ahead, change) - a;
        output[i] = (byte)((a * Scale + delta * weight + Scale / 2) / Scale);
        if (settings.Backward) past[i] = (byte)Protect(b, behind, change);
    }

    private static readonly Lazy<bool> NativeBlendReady = new(() =>
    {
        try
        {
            if (!NativeLibrary.TryLoad("alhpix", typeof(MotionExposure).Assembly, null, out nint handle) ||
                handle == IntPtr.Zero) return false;
            try { return NativeLibrary.TryGetExport(handle, "alh_motion_blend_i420", out _); }
            finally { NativeLibrary.Free(handle); }
        }
        catch { return false; }
    });

    [DllImport("alhpix", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int alh_motion_blend_i420(
        byte* src, byte* past, byte* output, int size, int flags, int weight);

    private unsafe bool TryNativeBlend(byte[] src, byte[] output, bool includeOutput)
    {
        if (size < 32768 || weight is < 0 or > Scale ||
            src.Length < size || output.Length < size || (hasPast && past.Length < size) ||
            !NativeBlendReady.Value) return false;
        int flags = (hasPast ? 1 : 0) | (includeOutput ? 2 : 0);
        if (flags == 0) return false;
        fixed (byte* pSrc = src, pOut = output, pPast = past)
        {
            return alh_motion_blend_i420(pSrc, hasPast ? pPast : null, pOut, size, flags, weight) == 0;
        }
    }

    // Close a shot with the part that belongs to it. Never mix a cut,
    // seek gap, or last frame with the next shot.
    internal void Finish(byte[] current, byte[] output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (hasPast)
        {
            if (!TryNativeBlend(current, output, includeOutput: false))
            {
                for (int i = 0; i < size; i++)
                    output[i] = (byte)((current[i] * (Scale - weight) + past[i] * weight + Scale / 2) / Scale);
            }
        }
        else current.AsSpan(0, size).CopyTo(output);
        hasPast = false;
    }

    // A thin moving line can pass through a pixel with identical endpoints.
    // Admit it only if the old and new positions straddle this pixel and
    // both expose the same background. Never unlock a stationary region
    // based on the flow estimate alone.
    private static int Crossing(byte[] a, byte[] b, int i, int step, int bg)
    {
        int l = i - step, r = i + step;
        if (Math.Abs(b[l] - bg) <= 6 && Math.Abs(a[r] - bg) <= 6 &&
            Math.Abs(a[l] - b[r]) <= 12) return (a[l] + b[r] + 1) / 2;
        if (Math.Abs(a[l] - bg) <= 6 && Math.Abs(b[r] - bg) <= 6 &&
            Math.Abs(b[l] - a[r]) <= 12) return (b[l] + a[r] + 1) / 2;
        return bg;
    }

    private const int Left = 1, Right = 2, Up = 4, Down = 8;
    private const int Horizontal = 16, Vertical = 32;
    private const int ClampDark = 64, ClampLight = 128, Texture = 256;

    // In moving texture two unrelated endpoints may have almost identical
    // values. Freezing just those pixels leaves dotted outlines. Require
    // motion on at least three sides, with a ramp instead of a hard switch.
    private static int MotionSupport(byte[] a, byte[] b, int i, int stride)
    {
        int l = Math.Abs(a[i-1]-b[i-1]), r = Math.Abs(a[i+1]-b[i+1]);
        int u = Math.Abs(a[i-stride]-b[i-stride]), d = Math.Abs(a[i+stride]-b[i+stride]);
        // The two middle differences in either order. Ignore the strongest
        // outlier and allow one neighbour to match by coincidence.
        int m = Math.Max(Math.Min(l,r), Math.Min(u,d));
        int n = Math.Min(Math.Max(l,r), Math.Max(u,d));
        int support = Math.Min(2*Math.Min(m,n)-3, Math.Max(m,n));
        if (support <= 3) return 0;
        // Keep fixed diagonal strokes even with motion on both sides.
        bool Fixed(int j) => Math.Abs(a[j]-b[j]) <= 3 &&
            Math.Abs(a[j]-a[i]) <= 8 && Math.Abs(b[j]-b[i]) <= 8;
        if ((Fixed(i-stride-1) && Fixed(i+stride+1)) ||
            (Fixed(i-stride+1) && Fixed(i+stride-1))) return 0;
        return support;
    }

    // Two moving surfaces may happen to have the same colour at an
    // endpoint. Require motion in this plane too, not just in the luma
    // cell. Keep a stationary stroke even beside a moving subject.
    private static bool MovingPatch(byte[] a, byte[] b, int i, int stride, bool wide)
    {
        bool Changed(int j) => Math.Abs(a[j]-b[j]) > 5;
        if (!Changed(i-4) && !Changed(i+4) && !Changed(i-4*stride) && !Changed(i+4*stride))
        {
            // Fast pans can overlap a whole lock of hair, not just a
            // single dot. Look farther only in a dense moving region.
            if (!wide || (!Changed(i-12) && !Changed(i+12) &&
                !Changed(i-12*stride) && !Changed(i+12*stride))) return false;
        }
        bool Fixed(int j) => !Changed(j) && Math.Abs(a[j]-a[i]) <= 8 && Math.Abs(b[j]-b[i]) <= 8;
        bool Line(int step) => Fixed(i-step) && Fixed(i+step);
        bool Edge(int j) => Math.Abs(a[j]-a[i]) > 10 && Math.Abs(b[j]-b[i]) > 10;
        if (!Edge(i-1) && !Edge(i+1) && !Edge(i-stride) && !Edge(i+stride)) return true;
        return !Line(1) && !Line(stride) && !Line(stride-1) && !Line(stride+1);
    }

    // Feather phase quantization only within the same moving edge. A
    // neighbour must agree in BOTH original frames, including chroma planes.
    private static int TapValue(byte[] samples, int p, int lo, int hi, int stride, int mask)
    {
        int v = samples[p];
        if (v < lo || v > hi)
        {
            if ((mask & (v < lo ? ClampDark : ClampLight)) != 0)
            {
                // Borrow only from the same edge at the same time. Otherwise
                // a one-pixel ghost can turn into a visible line at lo/hi.
                int total = 0, n = 0;
                void Add(int value)
                {
                    if (value >= lo && value <= hi) { total += value; n++; }
                }
                if ((mask & Left) != 0) Add(samples[p-1]);
                if ((mask & Right) != 0) Add(samples[p+1]);
                if ((mask & Up) != 0) Add(samples[p-stride]);
                if ((mask & Down) != 0) Add(samples[p+stride]);
                return n > 0 ? (total+n/2)/n : Math.Clamp(v, lo, hi);
            }
            if ((mask & Texture) != 0)
            {
                // A real texture can cross the endpoints' intensity interval
                // on a diagonal. Use the same phase, not a blurred neighbour.
                int l=samples[p-1], r=samples[p+1], u=samples[p-stride], d=samples[p+stride];
                if (v < lo)
                    return Math.Max(v, Math.Min(lo, Math.Min(Math.Min(l,r),Math.Min(u,d))));
                return Math.Min(v, Math.Max(hi, Math.Max(Math.Max(l,r),Math.Max(u,d))));
            }
            // A real contour can be darker than both endpoints. Retain it
            // when it continues on both sides in the same temporal slice.
            int spread = 255;
            if ((mask & Horizontal) != 0)
                spread = Math.Max(Math.Abs(samples[p-1]-v), Math.Abs(samples[p+1]-v));
            if ((mask & Vertical) != 0)
                spread = Math.Min(spread, Math.Max(Math.Abs(samples[p-stride]-v), Math.Abs(samples[p+stride]-v)));
            // Fade the correction in to avoid flicker around the threshold.
            if (spread <= 16) return v;
            if (spread < 48)
                return v + (Math.Clamp(v, lo, hi) - v) * (spread - 16) / 32;
            v = Math.Clamp(v, lo, hi);
        }
        if ((mask & (Left | Right | Up | Down)) == 0) return v;
        int sum = v * 8;
        if ((mask & Left) != 0) sum += Math.Clamp((int)samples[p-1], lo, hi) - v;
        if ((mask & Right) != 0) sum += Math.Clamp((int)samples[p+1], lo, hi) - v;
        if ((mask & Up) != 0) sum += Math.Clamp((int)samples[p-stride], lo, hi) - v;
        if ((mask & Down) != 0) sum += Math.Clamp((int)samples[p+stride], lo, hi) - v;
        return (sum + 4) >> 3;
    }

    // A failed warp can erase a rotating subject across a large area without
    // producing a flat frame. Per-pixel halo guards cannot catch that case.
    // Check both central samples symmetrically, on a sparse luma grid.
    private static bool LostSubject(byte[] a, byte[] b, byte[] samples, int area, int left, int right)
    {
        if (area < 1024) return false;
        int step = (area / 8192) | 1;
        long n = 0, change = 0, sumA = 0, sumB = 0, sqA = 0, sqB = 0;
        for (int i = step / 2; i < area; i += step)
        {
            int x = a[i], y = b[i];
            change += Math.Abs(x - y);
            sumA += x; sqA += x*x;
            sumB += y; sqB += y*y;
            n++;
        }
        if (change < 12*n) return false;
        long variance = Math.Min(sqA*n - sumA*sumA, sqB*n - sumB*sumB);
        if (variance < 16*16*n*n) return false;

        // Require a mean outside BOTH originals and a large contrast loss.
        // A normal fade between endpoints or a softened edge alone is valid.
        int Drift(int offset)
        {
            long sum = 0, sq = 0;
            for (int i = step / 2; i < area; i += step)
            {
                // Static pixels are protected during integration. A bad warp
                // over a fixed subtitle must not cancel valid object motion.
                int v = Math.Abs(a[i] - b[i]) <= 3
                    ? (a[i] + b[i] + 1) >> 1 : samples[offset+i];
                sum += v; sq += v*v;
            }
            if ((sq*n - sum*sum)*3 >= variance*2) return 0;
            if (sum > Math.Max(sumA, sumB) + 4*n) return 1;
            if (sum < Math.Min(sumA, sumB) - 4*n) return -1;
            return 0;
        }
        int drift = Drift(left);
        return drift != 0 && (left == right || drift == Drift(right));
    }

    // Evaluate the native warp before integrating it. On a failed match,
    // especially at an occlusion, ALH can invent tiny corners in both
    // middle phases. A moving straight edge by itself is not a corner.
    private const int Cell = 32;
    private readonly record struct Confidence(int Motion, int Risk);
    private Confidence[]? confidence;
    private Confidence[]? scan;

    private int Corner(byte[] plane, int i)
    {
        int v = 2 * plane[i];
        int h = Math.Abs(v - plane[i-2] - plane[i+2]);
        int d = Math.Abs(v - plane[i-2*width] - plane[i+2*width]);
        return Math.Max(0, Math.Min(h, d) - 20);
    }

    private bool IsFragmented(byte[] a, byte[] b, byte[] samples, int count,
        int left, int right, CancellationToken token)
    {
        int cols = (width + Cell - 1) / Cell, rows = (height + Cell - 1) / Cell;
        bool perPixel = !MotionTrajectory.Fits(width, height);
        if (perPixel)
        {
            confidence ??= new Confidence[cols * rows];
            scan ??= new Confidence[width];
        }
        long change = 0, sourceA = 0, sourceB = 0, midA = 0, midB = 0, total = 0;
        int last = (count - 1) * size;
        int sides = settings.Direction == BlurDirection.Both ? 2 : 1;
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            for (int col = 0; col < cols; col++)
            {
                int n = 0, delta = 0, moving = 0, residual = 0, low = 255, high = -255;
                int ca = 0, cb = 0, cl = 0, cr = 0;
                int bottom = Math.Min(height - 2, (row + 1) * Cell);
                int end = Math.Min(width - 2, (col + 1) * Cell);
                for (int y = row * Cell + 2; y < bottom; y += 3)
                for (int x = col * Cell + 2; x < end; x += 3)
                {
                    int i = y * width + x, diff = Math.Abs(a[i] - b[i]);
                    n++;
                    delta += diff;
                    ca += Corner(a, i);
                    cb += Corner(b, i);
                    cl += Corner(samples, left+i);
                    cr += Corner(samples, right+i);
                    if (!perPixel) continue;
                    low = Math.Min(low, a[i] - b[i]);
                    high = Math.Max(high, a[i] - b[i]);
                    moving += Math.Clamp(diff - 5, 0, 24);
                    // Only compare phases at the open end of each shutter.
                    // The far end of a one-sided shutter need not resemble B.
                    if (settings.Forward) residual += Math.Abs(samples[i] - a[i]);
                    if (settings.Backward) residual += Math.Abs(samples[last+i] - b[i]);
                }
                if (n == 0)
                {
                    // A partial last cell may be narrower than the stencil.
                    int nearest = end <= col*Cell+2 ? 1 : cols;
                    if (perPixel) confidence![row*cols+col] = confidence[row*cols+col-nearest];
                    continue;
                }
                change += delta; sourceA += ca; sourceB += cb;
                midA += cl; midB += cr; total += n;
                if (!perPixel) continue;
                // Uniform brightness ramps do not move texture.
                int variation = Math.Max(0, high - low - 8);
                int miss = residual / (n * sides);
                int motion = Math.Clamp(Math.Min(moving * 2 / n - 5, variation), 0, 12);
                int excess = Math.Min(cl, cr) - Math.Max(ca, cb);
                int damage = Math.Clamp(excess * 100 / n - 20, 0, 256);
                int risk = Math.Clamp((Math.Min(miss, variation) - 8) * 8 + damage, 0, 256);
                confidence![row*cols+col] = new(motion, risk);
            }
        }
        // A hard edit on a common background can escape the video cut
        // detector. Require widespread change AND new detail in BOTH
        // middle samples. Do not reject a pan or an ordinary dissolve.
        return change > total * 24 &&
            Math.Min(midA, midB) * 100 > Math.Max(sourceA, sourceB) * 115 + total * 4;
    }

    // Interpolate between cell centres. Y and the subsampled U/V planes
    // share the same confidence field, with no per-frame scratch images.
    private void FillScan(int row, int divisor)
    {
        int cols = (width + Cell - 1) / Cell;
        int rows = (height + Cell - 1) / Cell;
        var grid = confidence!;
        int y = Math.Max(0, row * divisor - Cell / 2);
        int top = (y / Cell) * cols, bottom = Math.Min(top + cols, (rows - 1) * cols);
        int fy = y % Cell;
        Confidence VerticalAt(int c)
        {
            var a = grid[top+c]; var b = grid[bottom+c];
            return new(a.Motion * (Cell-fy) + b.Motion * fy, a.Risk * (Cell-fy) + b.Risk * fy);
        }
        var left = VerticalAt(0);
        for (int c = 0, x = 0; x < width / divisor; c++)
        {
            var right = VerticalAt(Math.Min(c, cols-1));
            int end = Math.Min(width, c * Cell + Cell/2);
            for (; x * divisor < end; x++)
            {
                int fx = x * divisor - c * Cell + Cell/2;
                scan![x] = new((left.Motion*(Cell-fx) + right.Motion*fx + 512) >> 10,
                    (left.Risk*(Cell-fx) + right.Risk*fx + 512) >> 10);
            }
            left = right;
        }
    }

    // Under uncertain flow move exposure towards the current real frame,
    // never towards the other face of the occlusion.
    private static int Anchor(int mean, int source, int nearest, int second, int risk)
    {
        int local = (source + 2 * nearest + second + 2) >> 2;
        return (mean * (256-risk) + local * risk + 128) >> 8;
    }

    private MotionTrajectory? trajectory;
    private readonly int workers;
    internal MotionGpuRoute? Gpu { get; init; }
    internal int NativeCpuSamples { get; private set; }

    // Match the two useful phases of a three-bin half-shutter. A tiny
    // displacement in the nearest bin is often below pixel precision.
    private static double PhasePosition(int i, int count, bool halfShutter) =>
        halfShutter && count == 2 ? (i + 1.5) / 3 : (i + .5) / count;

    private (int Index, double Scale) TrackingProbe(int count, double intervalRatio)
    {
        int sides = settings.Direction == BlurDirection.Both ? 2 : 1;
        int steps = count / sides;
        double reach = Reach(intervalRatio);
        double span = Math.Min(reach, 1.0 / sides);
        double Time(int index) => Tap(PhasePosition(index, steps, sides == 2), span);
        int probe = 0;
        while (probe+1 < steps && Time(probe+1) <= .30) probe++;
        double time = Time(probe);
        return (probe, time > 0 ? reach / time : 0);
    }

    private void IntegrateTrajectories(byte[] a, byte[] b, byte[] output, byte[] samples,
        int count, int first, double intervalRatio, CancellationToken token)
    {
        var paths = trajectory ??= new MotionTrajectory(width, height);
        var (probe, scale) = TrackingProbe(count, intervalRatio);
        paths.Measure(a, b, token);
        if (!paths.HasActivity)
        {
            // No contribution on either side. Close any previous exposure
            // before dropping its history; the native sequence is still valid.
            Finish(a, output, token);
            return;
        }
        if (settings.Forward) paths.Track(a, samples, (probe-first)*size, scale, token);
        // All readers must finish using the previous half shutter before
        // the backward pass overwrites it. Each worker owns whole rows.
        Render(a, false);
        if (!settings.Backward) return;
        paths.Track(b, samples, (count-1-probe-first)*size, scale, token);
        Render(b, true);
        hasPast = true;

        void Render(byte[] src, bool save)
        {
            if (!save && (!settings.Forward || !paths.HasMotion))
            {
                Finish(src, output, token);
                return;
            }
            if (save && !paths.HasMotion)
            {
                src.AsSpan(0, size).CopyTo(past);
                return;
            }
            byte[] dest = save ? past : output;
            bool sampled = Gpu?.TrySample(paths, src, dest, workers, token) == true;
            if (!sampled && paths.TryNativeSample(src, dest, workers, token))
            {
                NativeCpuSamples++;
                sampled = true;
            }
            if (save && sampled) return;
            if (sampled && weight == Scale) return;
            if (sampled && TryNativeBlend(src, output, includeOutput: true)) return;
            void Stripe(int part)
            {
                int start = 0;
                for (int plane = 0; plane < 3; plane++)
                {
                    int divisor = plane == 0 ? 1 : 2;
                    int w = width / divisor, h = height / divisor;
                    int end = h*(part+1)/workers;
                    for (int y = h*part/workers; y < end; y++)
                    {
                        token.ThrowIfCancellationRequested();
                        int i = start+y*w;
                        for (int x = 0; x < w; x++,i++)
                        {
                            if (save)
                                past[i] = (byte)paths.Sample(src,i,x,y,divisor);
                            else
                            {
                                int delta = hasPast ? past[i] - src[i] : 0;
                                delta += (sampled ? output[i] : paths.Sample(src,i,x,y,divisor)) - src[i];
                                output[i] = (byte)((src[i]*Scale + delta*weight + Scale/2)/Scale);
                            }
                        }
                    }
                    start += w*h;
                }
            }
            if (workers == 1) Stripe(0);
            else Parallel.For(0, workers, new ParallelOptions
            {
                CancellationToken = token, MaxDegreeOfParallelism = workers
            }, Stripe);
        }
    }

    // All samples are borrowed from the same native call in time order.
    // This loop consumes them before ALH can reuse its 64 MiB workspace.
    // A false return closes this exposure and invalidates native flow history.
    internal bool Accumulate(byte[] a, byte[] b, byte[] output, byte[] samples, int count,
        CancellationToken token, double intervalRatio = 1) =>
        AccumulateCore(a, b, output, samples, count, 0, count, token, intervalRatio);

    internal bool Accumulate(byte[] a, byte[] b, byte[] output, byte[] samples, ExposurePlan plan,
        CancellationToken token) =>
        AccumulateCore(a, b, output, samples, plan.FullCount, plan.First, plan.Times.Length, token, plan.IntervalRatio);

    private bool AccumulateCore(byte[] a, byte[] b, byte[] output, byte[] samples, int count,
        int firstPhase, int written, CancellationToken token, double intervalRatio)
    {
        int sides = settings.Direction == BlurDirection.Both ? 2 : 1;
        if (count < sides || count % sides != 0 || firstPhase < 0 || written <= 0 || firstPhase > count - written ||
            samples.Length < checked(size * written))
            throw new ArgumentException("ALH 运动模糊采样不完整");
        int n = count / sides;
        // For a long exposure, integrate full bins plus the fractional bin at
        // the shutter edge. Both halves can use the same sum at full reach.
        int coverage = sides == 2 ? (int)Math.Round(Reach(intervalRatio) * count * 256) : 0;
        coverage = Math.Max(n * 256, coverage);
        int bins = coverage / 256;
        int fraction = coverage % 256;
        bool shared = sides == 2 && bins == count;
        int area = width * height;
        int start = 0, end = area, stride = width;
        int middleLeft = ((count - 1) / 2 - firstPhase) * size, middleRight = (count / 2 - firstPhase) * size;
        token.ThrowIfCancellationRequested();
        bool measure = width >= 32 && height >= 32 && count >= 2;
        if (LostSubject(a, b, samples, area, middleLeft, middleRight) ||
            (measure && IsFragmented(a, b, samples, count, middleLeft, middleRight, token)))
        {
            // Keep valid exposure from the previous pair and clear the next
            // one, just as for an invalid luma plane in MotionBlurRenderer.
            Finish(a, output, token);
            return false;
        }
        if (MotionTrajectory.Fits(width, height))
        {
            IntegrateTrajectories(a,b,output,samples,count,firstPhase,intervalRatio,token);
            return true;
        }
        int column = 0;
        for (int i = 0; i < size; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            if (i == end)
            {
                start = end;
                end += area / 4;
                stride = width / 2;
            }
            if (measure && column == 0) FillScan((i-start) / stride, start == 0 ? 1 : 2);
            int col = column++;
            if (column == stride) column = 0;
            Confidence cell = measure ? scan![col] : default;
            int x = a[i], y = b[i];
            int change = Math.Abs(x - y);
            if (change <= 3 && Math.Abs(samples[i+middleLeft] - x) <= 3 &&
                Math.Abs(samples[i+middleRight] - y) <= 3 && cell.Motion <= 3)
            {
                Store(i, x, y, x, y, output);
                continue;
            }
            int lo = Math.Min(x,y), hi = Math.Max(x,y), mask = 0;
            int support = 0;
            bool interior = i >= start+stride && i < end-stride;
            bool moving = cell.Motion >= 8;
            if (!moving && interior && (change < 11 ||
                samples[i+middleLeft] < lo || samples[i+middleLeft] > hi ||
                samples[i+middleRight] < lo || samples[i+middleRight] > hi) &&
                (Math.Abs(samples[i+middleLeft] - x) > 3 || Math.Abs(samples[i+middleRight] - y) > 3))
            {
                if (col > 0 && col < stride-1)
                {
                    support = MotionSupport(a,b,i,stride);
                    if (support > 3) mask |= Texture;
                }
            }
            if (cell.Motion > 3 && change < 11 && support < cell.Motion &&
                col >= 4 && col < stride-4 && i >= start+4*stride && i < end-4*stride &&
                MovingPatch(a, b, i, stride, moving && col >= 12 && col < stride-12 &&
                    i >= start+12*stride && i < end-12*stride))
            {
                support = cell.Motion;
                mask |= Texture;
            }
            bool crossing = change <= 3 && support <= 3;
            if (crossing)
            {
                // Use the same background estimate in either playback direction.
                int bg = (x + y + 1) >> 1;
                int ink = bg;
                if (Math.Abs(samples[i + middleLeft] - bg) >= 12 ||
                    (middleLeft != middleRight && Math.Abs(samples[i + middleRight] - bg) >= 12))
                {
                    if (col > 0 && col < stride - 1) ink = Crossing(a,b,i,1,bg);
                    if (Math.Abs(ink - bg) < 12 && i >= start + stride && i < end - stride)
                        ink = Crossing(a,b,i,stride,bg);
                }
                if (Math.Abs(ink - bg) < 12)
                {
                    Store(i, x, y, x, y, output);
                    continue;
                }
                lo = Math.Min(lo, ink);
                hi = Math.Max(hi, ink);
                support = 11;
            }
            else
            {
                if (col > 0 && col < stride-1) mask |= Horizontal;
                if (interior) mask |= Vertical;
                // A real passing outline can be outside the endpoint range
                // for a few taps. A displaced edge already present at BOTH
                // ends of the shutter needs support in the source frames.
                if (count >= 2)
                {
                    int first = samples[i], last = samples[i+(count-1)*size];
                    bool dark = Math.Max(first,last) < lo-12;
                    bool light = Math.Min(first,last) > hi+12;
                    // A real moving contour can cross the interval and
                    // return. Clamp persistent outliers, not that excursion.
                    if ((dark || light) && (!moving || (Math.Abs(first-last) <= 12 &&
                        Math.Abs(first-samples[i+middleLeft]) <= 12 &&
                        Math.Abs(last-samples[i+middleRight]) <= 12)))
                    {
                        bool Matches(int j) => dark ? Math.Min(a[j],b[j]) < lo-8 : Math.Max(a[j],b[j]) > hi+8;
                        if (!(col > 0 && Matches(i-1)) && !(col < stride-1 && Matches(i+1)) &&
                            !(i >= start+stride && Matches(i-stride)) && !(i < end-stride && Matches(i+stride)))
                            mask |= dark ? ClampDark : ClampLight;
                    }
                }
                if ((!moving && change >= 40) || (mask & (ClampDark | ClampLight)) != 0)
                {
                    bool SameEdge(int j) => Math.Abs(a[j] - x) <= 8 && Math.Abs(b[j] - y) <= 8;
                    if (col > 0 && SameEdge(i-1)) mask |= Left;
                    if (col < stride-1 && SameEdge(i+1)) mask |= Right;
                    if (i >= start+stride && SameEdge(i-stride)) mask |= Up;
                    if (i < end-stride && SameEdge(i+stride)) mask |= Down;
                }
            }
            // A fast object can traverse the full pixel between exposures.
            // Where motion is dense, keep the trajectory continuous instead
            // of clipping it to each pair of endpoint colours.
            bool direct = moving && !crossing && (mask & (ClampDark | ClampLight)) == 0;
            int forward = 0, backward = 0;
            if (direct)
            {
                for (int k = 0; k < bins; k++)
                {
                    if (settings.Forward) forward += samples[i+k*size];
                    if (settings.Backward && !shared) backward += samples[i+(count-k-1)*size];
                }
            }
            else
            {
                for (int k = 0; k < bins; k++)
                {
                    if (settings.Forward) forward += TapValue(samples, i+k*size, lo, hi, stride, mask);
                    if (settings.Backward && !shared)
                        backward += TapValue(samples, i+(count-k-1)*size, lo, hi, stride, mask);
                }
            }
            int Read(int k) => direct ? samples[i+k*size] : TapValue(samples, i+k*size, lo, hi, stride, mask);
            if (shared) backward = forward;
            forward *= 256;
            backward *= 256;
            if (fraction != 0)
            {
                forward += Read(bins) * fraction;
                backward += Read(count-bins-1) * fraction;
            }
            int ahead = (forward + coverage / 2) / coverage;
            int behind = (backward + coverage / 2) / coverage;
            if (cell.Risk > 0 && bins >= 2)
            {
                if (settings.Forward)
                    ahead = Anchor(ahead, x, Read(0), Read(1), cell.Risk);
                if (settings.Backward)
                    behind = Anchor(behind, y, Read(count-1), Read(count-2), cell.Risk);
            }
            Store(i, x, y, ahead, behind, output, support);
        }
        hasPast = settings.Backward;
        return true;
    }

    // Search a sparse luma patch in both directions, sharing one motion
    // vector across Y, U and V. A newly uncovered area often matches only
    // in the reverse search. Prefer short vectors on ambiguous textures.
    private (int X, int Y) Match(byte[] a, byte[] b, int x, int y,
        (int X, int Y) left, (int X, int Y) above)
    {
        const int radius = 6;
        if (width < 2 * radius || height < 2 * radius) return default;
        int cx = Math.Clamp(x, radius, width - radius);
        int cy = Math.Clamp(y, radius, height - radius);
        int Cost(int dx, int dy, bool reverse)
        {
            if (cx + dx < radius || cx + dx > width - radius ||
                cy + dy < radius || cy + dy > height - radius) return int.MaxValue;
            var source = reverse ? b : a;
            var target = reverse ? a : b;
            int sum = 2 * (Math.Abs(dx) + Math.Abs(dy));
            int offset = dy * width + dx;
            for (int row = cy - radius; row < cy + radius; row += 2)
            {
                int p = row * width + cx;
                for (int i = p - radius; i < p + radius; i += 2)
                    sum += Math.Abs(source[i] - target[i + offset]);
            }
            return sum;
        }

        int original = Cost(0, 0, false);
        if (original < 36 * 3) return default;
        // At an occlusion, a blank background can match a nearby blank patch
        // perfectly but says nothing about the moving foreground's direction.
        int Contrast(byte[] plane)
        {
            int lo = 255, hi = 0;
            for (int row = cy - 4; row <= cy + 4; row += 4)
            for (int col = cx - 4; col <= cx + 4; col += 4)
            {
                int value = plane[row * width + col];
                lo = Math.Min(lo, value);
                hi = Math.Max(hi, value);
            }
            return hi - lo;
        }
        int contrastA = Contrast(a), contrastB = Contrast(b);
        int best = original, vx = 0, vy = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 0 ? contrastA <= 8 && contrastB >= 20 : contrastB <= 8 && contrastA >= 20)
                continue;
            int local = original, mx = 0, my = 0;
            // Re-test neighbouring vectors against this patch. This gives a
            // pan a consistent direction without blurring across a still edge.
            void TrySeed((int X, int Y) vector)
            {
                if (vector == default) return;
                int dx = pass == 0 ? vector.X : -vector.X;
                int dy = pass == 0 ? vector.Y : -vector.Y;
                int score = Cost(dx, dy, pass != 0);
                if (score < local) (local, mx, my) = (score, dx, dy);
            }
            TrySeed(left);
            if (above != left) TrySeed(above);
            int stepStart = Math.Max(width, height) >= 1280 ? 16 : 8;
            if (original > 36 * 12 && local > 36 * 6 && Math.Max(width, height) >= 640)
                stepStart *= 2;
            int limit = Math.Max(width, height) >= 1280 ? 63 : 31;
            for (int step = stepStart; step > 0 && local >= 36; step /= 2)
            {
                int ox = mx, oy = my;
                for (int dy = -step; dy <= step; dy += step)
                for (int dx = -step; dx <= step; dx += step)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (Math.Abs(ox + dx) > limit || Math.Abs(oy + dy) > limit) continue;
                    int score = Cost(ox + dx, oy + dy, pass != 0);
                    if (score >= local) continue;
                    local = score;
                    mx = ox + dx;
                    my = oy + dy;
                }
            }
            if (local < best)
            {
                best = local;
                vx = pass == 0 ? mx : -mx;
                vy = pass == 0 ? my : -my;
            }
            if (best < 36) break;
        }
        return best * 5 < original * 4 ? (vx, vy) : default;
    }

    internal void Fast(byte[] a, byte[] b, byte[] output, double intervalRatio, CancellationToken token)
    {
        const int maxTaps = 16;
        double reach = Reach(intervalRatio);
        int area = width * height;
        token.ThrowIfCancellationRequested();
        var field = motion ??= new (int, int)[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            for (int col = 0; col < columns; col++)
            {
                int index = row * columns + col;
                field[index] = Match(a, b, col * Block + Block / 2, row * Block + Block / 2,
                    col == 0 ? default : field[index - 1], row == 0 ? default : field[index - columns]);
            }
        }

        // Smooth the estimated motion, never the image. First form a local
        // consensus, then downweight outliers from ambiguous matches. Keep
        // the field read-only during this pass so edges don't drift per row.
        (int X, int Y) Smooth(int col, int row)
        {
            var center = field[row * columns + col];
            int left = Math.Max(0, col - 2), right = Math.Min(columns - 1, col + 2);
            int top = Math.Max(0, row - 2), bottom = Math.Min(rows - 1, row + 2);
            int mx = 0, my = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int sx = 0, sy = 0, total = 0, count = 0;
                for (int j = top; j <= bottom; j++)
                for (int i = left; i <= right; i++)
                {
                    var v = field[j * columns + i];
                    if (v == default) continue;
                    int spatial = (3 - Math.Abs(i - col)) * (3 - Math.Abs(j - row));
                    int spread = Math.Abs(v.X - mx) + Math.Abs(v.Y - my);
                    int w = pass == 0 ? spatial : spatial * 256 / (8 + spread);
                    sx += v.X * w;
                    sy += v.Y * w;
                    total += w;
                    count++;
                }
                if (count < 3) return center;
                mx = (int)Math.Round((double)sx / total);
                my = (int)Math.Round((double)sy / total);
            }
            return (mx, my);
        }

        for (int y = 0; y < height; y += Block)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x += Block)
            {
                var (dx, dy) = Smooth(x / Block, y / Block);
                Plane(0, 1);
                Plane(area, 2);
                Plane(area + area / 4, 2);

                void Plane(int start, int divisor)
                {
                    int w = width / divisor, h = height / divisor;
                    int xmax = Math.Min(x + Block, width) / divisor;
                    int ymax = Math.Min(y + Block, height) / divisor;
                    // Precompute all taps once per block, including subpixel
                    // coverage for short movements. Keep long trails bounded.
                    double distance = Math.Max(Math.Abs(dx), Math.Abs(dy)) * reach / divisor;
                    int steps = Math.Min(maxTaps, (int)Math.Ceiling(distance));
                    Span<int> offsets = stackalloc int[maxTaps];
                    Span<int> xs = stackalloc int[maxTaps];
                    Span<int> ys = stackalloc int[maxTaps];
                    for (int j = 0; j < steps; j++)
                    {
                        double t = Tap((j + 1.0) / steps, reach) / divisor;
                        if (distance < 1) t /= distance;
                        xs[j] = (int)Math.Round(dx * t);
                        ys[j] = (int)Math.Round(dy * t);
                        offsets[j] = ys[j] * w + xs[j];
                    }
                    bool interior = x / divisor >= Math.Abs(dx) && xmax + Math.Abs(dx) <= w &&
                                    y / divisor >= Math.Abs(dy) && ymax + Math.Abs(dy) <= h;
                    int fraction = (int)Math.Round(Math.Min(1, distance) * 256);
                    for (int row = y / divisor; row < ymax; row++)
                    for (int col = x / divisor; col < xmax; col++)
                    {
                        int i = start + row * w + col;
                        int va = a[i], vb = b[i];
                        if (steps == 0 || Math.Abs(va - vb) <= 3)
                        {
                            Store(i, va, vb, va, vb, output);
                            continue;
                        }
                        int sumA = va, sumB = vb;
                        for (int j = 0; j < steps; j++)
                        {
                            if (settings.Forward)
                                sumA += a[interior ? i - offsets[j] :
                                    start + Math.Clamp(row - ys[j], 0, h - 1) * w + Math.Clamp(col - xs[j], 0, w - 1)];
                            if (settings.Backward)
                                sumB += b[interior ? i + offsets[j] :
                                    start + Math.Clamp(row + ys[j], 0, h - 1) * w + Math.Clamp(col + xs[j], 0, w - 1)];
                        }
                        if (fraction < 256)
                        {
                            sumA = 2 * va + (sumA - 2 * va) * fraction / 256;
                            sumB = 2 * vb + (sumB - 2 * vb) * fraction / 256;
                        }
                        Store(i, va, vb, (sumA + steps / 2) / (steps + 1), (sumB + steps / 2) / (steps + 1), output);
                    }
                }
            }
        }
        hasPast = settings.Backward;
    }
}
