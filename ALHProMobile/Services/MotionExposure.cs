#nullable enable
using System;
using System.Threading;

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

    internal MotionExposure(int width, int height, MotionBlurSettings settings)
    {
        if (width < 2 || height < 2 || ((width | height) & 1) != 0)
            throw new ArgumentException("运动模糊需要宽高均为偶数的视频");
        this.width = width;
        this.height = height;
        this.settings = settings;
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
        var times = new float[count * sides];
        // If the shutters overlap, both integrations share the same ordered
        // midpoint samples. Never ask the flow kernel to produce duplicates.
        double reach = Math.Min(Reach(intervalRatio), 1.0 / sides);
        for (int i = 0; i < count; i++)
        {
            float t = (float)Tap((i + .5) / count, reach);
            if (settings.Forward) times[i] = t;
            if (settings.Backward) times[times.Length - 1 - i] = 1 - t;
        }
        return times;
    }

    // Fade out tiny changes from codec noise. The static endpoint test is
    // independent of the quality of the flow around a moving silhouette.
    private static int Protect(int source, int sample, int change)
    {
        if (change <= 3) return source;
        if (change >= 11) return sample;
        return source + (sample - source) * (change - 3) / 8;
    }

    private void Store(int i, int a, int b, int ahead, int behind, byte[] output)
    {
        int change = Math.Abs(a - b);
        int delta = hasPast ? past[i] - a : 0;
        if (settings.Forward) delta += Protect(a, ahead, change) - a;
        output[i] = (byte)((a * Scale + delta * weight + Scale / 2) / Scale);
        if (settings.Backward) past[i] = (byte)Protect(b, behind, change);
    }

    // Close a shot with the part that belongs to it. Never mix a cut,
    // seek gap, or last frame with the next shot.
    internal void Finish(byte[] current, byte[] output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (hasPast)
        {
            for (int i = 0; i < size; i++)
                output[i] = (byte)((current[i] * (Scale - weight) + past[i] * weight + Scale / 2) / Scale);
        }
        else current.AsSpan(0, size).CopyTo(output);
        hasPast = false;
    }

    // All samples are borrowed from the same native call in time order.
    // This loop consumes them before ALH can reuse its 64 MiB workspace.
    internal void Accumulate(byte[] a, byte[] b, byte[] output, byte[] samples, int count,
        CancellationToken token, double intervalRatio = 1)
    {
        int sides = settings.Direction == BlurDirection.Both ? 2 : 1;
        if (count < sides || count % sides != 0 || samples.Length < checked(size * count))
            throw new ArgumentException("ALH 运动模糊采样不完整");
        int n = count / sides;
        // For a long exposure, integrate full bins plus the fractional bin at
        // the shutter edge. Both halves can use the same sum at full reach.
        int coverage = sides == 2 ? (int)Math.Round(Reach(intervalRatio) * count * 256) : 0;
        coverage = Math.Max(n * 256, coverage);
        int bins = coverage / 256;
        int fraction = coverage % 256;
        bool shared = sides == 2 && bins == count;
        for (int i = 0; i < size; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            int x = a[i], y = b[i];
            if (Math.Abs(x - y) <= 3)
            {
                Store(i, x, y, x, y, output);
                continue;
            }
            int forward = 0, backward = 0;
            for (int k = 0; k < bins; k++)
            {
                if (settings.Forward) forward += samples[i + k * size];
                if (settings.Backward && !shared)
                    backward += samples[i + (count - k - 1) * size];
            }
            if (shared) backward = forward;
            forward *= 256;
            backward *= 256;
            if (fraction != 0)
            {
                forward += samples[i + bins * size] * fraction;
                backward += samples[i + (count - bins - 1) * size] * fraction;
            }
            Store(i, x, y, (forward + coverage / 2) / coverage, (backward + coverage / 2) / coverage, output);
        }
        hasPast = settings.Backward;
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
