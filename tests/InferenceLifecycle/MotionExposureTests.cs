using ALHProMobile.Services;

internal static class MotionExposureTests
{
    internal static void Run(Action<bool, string> check)
    {
        const int w = 96, h = 64, length = w * h * 3 / 2;
        static byte[] Frame(int x)
        {
            var bytes = Enumerable.Repeat((byte)128, length).ToArray();
            for (int y = 0; y < h; y++)
            for (int i = 0; i < w; i++)
                bytes[y*w+i] = (byte)(y < 10 ? (i%2 == 0 ? 230 : 21) :
                    i >= x && i < x + 24 && y >= 16 && y < 52 ? 210 - (i-x)%8*4 : 25);
            return bytes;
        }

        var a = Frame(24);
        var b = Frame(32);
        var c = Frame(40);
        foreach (var high in new[] { false, true })
        foreach (int direction in new[] { 0, 1, 2 })
        {
            byte[] Process(int rate, int blend)
            {
                var options = new MotionBlurSettings(high ? 1 : 0, rate, blend, direction);
                var state = new MotionExposure(w, h, options);
                var output = new byte[length];
                for (int i = 0; i < 2; i++)
                {
                    var left = i == 0 ? a : b;
                    var right = i == 0 ? b : c;
                    if (high)
                    {
                        var times = state.Phases(6, 1);
                        check(times.SequenceEqual(times.Order()) && times.All(t => t >= 0 && t <= 1), "Time order");
                        var samples = times.SelectMany(t => Frame(24 + i * 8 + (int)Math.Round(t * 8))).ToArray();
                        // A bad flow estimate over a static subtitle must never reach the output.
                        for (int j = 0; j < times.Length; j++) Array.Clear(samples, j*length, 10*w);
                        state.Accumulate(left, right, output, samples, times.Length, default);
                    }
                    else state.Fast(left, right, output, 1, default);
                }
                var tail = new byte[length];
                state.Finish(c, tail, default);
                check(direction == 0 ? tail.SequenceEqual(c) : !tail.SequenceEqual(c), "Tail exposure");
                state.Finish(a, tail, default);
                check(tail.SequenceEqual(a), "No exposure across a cut");
                return output;
            }

            var full = Process(100, 100);
            var half = Process(100, 50);
            var shortTrail = Process(40, 100);
            int Energy(byte[] frame, int x) => Enumerable.Range(20, 28).Sum(y =>
                Enumerable.Range(x, 8).Sum(i => Math.Abs(frame[y*w+i] - b[y*w+i])));
            int Front(byte[] f) => Energy(f, 56);
            int Back(byte[] f) => Energy(f, 24);
            int Total(byte[] f) => Front(f) + Back(f);
            check((Front(full) > 0) == (direction != 1) && (Back(full) > 0) == (direction != 0),
                $"Wrong direction {direction} ALH={high}, front={Front(full)}, back={Back(full)}");
            check(full.AsSpan(0, w * 10).SequenceEqual(a.AsSpan(0, w * 10)) &&
                full.AsSpan(w*h).SequenceEqual(b.AsSpan(w*h)), "Static detail changed");
            check(Total(full) > Total(shortTrail) && Math.Abs(Total(half) * 2 - Total(full)) < 500,
                "Rate and blend must act independently");
            if (direction == 2)
            {
                // The previous full shutter stopped after four of the eight pixels.
                int Far(byte[] f) => Enumerable.Range(20, 28).Sum(y =>
                    Math.Abs(f[y*w+26] - b[y*w+26]) + Math.Abs(f[y*w+61] - b[y*w+61]));
                check(Far(full) > 0 && Far(Process(50, 100)) == 0, $"Extended trails ALH={high}");
            }
            Console.WriteLine($"PASS Motion blur ALH={high} direction={direction} static, reach, mix, tail, cut");
        }

        var bounded = new MotionBlurSettings(5, -10, 123, 7);
        check(!bounded.Active && bounded.Blend == 100 && bounded.Direction == BlurDirection.Both && !bounded.HighQuality,
            "Invalid settings");
        check(!new MotionBlurSettings(1, 25, 0, 1).Active, "Zero blend should bypass processing");
        var effect = new MotionExposure(w, h, new(1, 100, 100, 2));
        var pts = effect.Phases(5, .5);
        check(pts.Length == 4 && pts[1] < .25 && pts[2] > .75, "VFR and memory cap");
        TestExposureRange(check);
        TestWideSearch(check);
        try
        {
            effect.Fast(a, b, new byte[length], 1, new CancellationToken(true));
            throw new InvalidOperationException("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
        var logs = new TaskLogTail();
        logs.Observe("[15:06:12] · 明细 ===== 测试 · 运动模糊 =====");
        logs.Observe("[15:06:13] · 信息 运动模糊 第2帧");
        logs.Finish();
        check(logs.Snapshot()[3].EndsWith("第2帧") && logs.Snapshot()[2] == "", "Log isolation");
        Console.WriteLine("PASS Motion settings, VFR, cancellation, log isolation");
    }

    private static void TestExposureRange(Action<bool, string> check)
    {
        // A uniform ramp has a known integral. Check both ends of an isolated
        // pair, including fractional overlap and low-memory phase counts.
        foreach (int capacity in new[] { 2, 4, 5, 6, 24 })
        {
            int previous = 0;
            for (int rate = 50; rate <= 100; rate++)
            {
                var exposure = new MotionExposure(2, 2, new(1, rate, 100, 2));
                var times = exposure.Phases(capacity, 1);
                check(times.Length <= Math.Min(capacity, 6) &&
                    times.Zip(times.Skip(1)).All(p => p.First < p.Second), "Ordered shared taps");
                var samples = times.SelectMany(t => Enumerable.Repeat((byte)Math.Round(20 + 200*t), 6)).ToArray();
                var start = Enumerable.Repeat((byte)20, 6).ToArray();
                var end = Enumerable.Repeat((byte)220, 6).ToArray();
                var first = new byte[6];
                var last = new byte[6];
                exposure.Accumulate(start, end, first, samples, times.Length, default);
                exposure.Finish(end, last, default);
                check(first[0] >= previous && Math.Abs(first[0] + last[0] - 240) <= 1,
                    $"Coverage discontinuity at {rate}% capacity {capacity}");
                if (rate == 50) check(Math.Abs(first[0] - 33) <= 1, "Keep default exposure");
                if (rate == 75) check(Math.Abs(first[0] - 45) <= 1, "Half-frame reach");
                if (rate == 100) check(first[0] == 70 && last[0] == 170, "Full-frame reach");
                previous = first[0];
            }
        }
        var fwd = new MotionExposure(2, 2, new(1, 100, 100, 0)).Phases(6, 1);
        var back = new MotionExposure(2, 2, new(1, 100, 100, 1)).Phases(6, 1);
        check(fwd.Average() > .55 && fwd.All(t => t > 0 && t < 1) &&
            fwd.Zip(back.Reverse()).All(p => Math.Abs(p.First + p.Second - 1) < 1e-6),
            "Single-sided exposure must be mirrored and stay inside the pair");
        Console.WriteLine("PASS Motion exposure ramp, overlap, phase budget and mirrored taps");
    }

    private static void TestWideSearch(Action<bool, string> check)
    {
        const int w = 1298, h = 62, size = w*h*3/2;
        var left = Enumerable.Repeat((byte)32, size).ToArray();
        var right = (byte[])left.Clone();
        var rng = new Random(18);
        for (int y = 12; y < 48; y++)
        for (int x = 600; x < 684; x++)
            left[y*w+x] = right[y*w+x+32] = (byte)rng.Next(120, 225);
        var state = new MotionExposure(w, h, new(0, 100, 100, 2));
        var result = new byte[size];
        state.Fast(left, right, result, 1, default);
        check(result[30*w+707] > 36, "Fast missed 32px translation");
        state.Finish(right, new byte[size], default);
        var repeated = new byte[size];
        state.Fast(left, right, repeated, 1, default);
        check(result.SequenceEqual(repeated), "Neighbour vectors must not leak across a cut");
        state.Finish(right, repeated, default);
        state.Fast(left, right, repeated, .5, default);
        check(repeated[30*w+707] == 32, "VFR gap should shorten fast exposure");
        Console.WriteLine("PASS Motion wide search, partial blocks, cut reset and VFR gap");
    }
}
