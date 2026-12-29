using ALHProMobile.Services;

internal static class VideoLumaTests
{
    public static void Run(Action<bool, string> check)
    {
        check(VideoLumaFilter.Create(1920, 1080, 0, true) == null, "Disabled filter should not allocate");
        check(VideoLumaFilter.Create(2, 4, 50, true) == null, "Skip sub-kernel frames");
        check(VideoLumaFilter.Create(4, 32, 50, false) == null && VideoLumaFilter.Create(32, 4, 50, false) == null,
            "Skip frames narrower than the filter");
        var basic = VideoLumaFilter.Create(5, 5, 100, false)!;
        static byte[] EdgeAt(int level, params byte[] row)
        {
            var plane = Enumerable.Range(0, 5).SelectMany(_ => row).ToArray();
            VideoLumaFilter.Create(row.Length, 5, level, false)?.Apply(plane, default);
            return plane[(2*row.Length)..(3*row.Length)];
        }
        // A soft edge gets steeper while its centre and both ends stay put.
        byte[] ramp = [16, 16, 42, 100, 158, 180, 180];
        int Sample(int level) => EdgeAt(level, ramp)[2];
        check(Sample(0) == 42 && Sample(20) == 40 && Sample(50) == 37 &&
              Sample(100) == 33 && Sample(101) == 33, "Adaptive strength landmarks");
        check(EdgeAt(100, ramp).SequenceEqual(new byte[] {16,16,33,100,168,180,180}), "Soft ramp shape");
        foreach (byte[] pattern in new byte[][] {
            [16, 16, 16, 160, 235, 235, 235], [116, 121, 121, 125, 122, 120, 119],
            [16, 235, 16, 235, 16, 235, 16], [10, 25, 40, 55, 70, 85, 100] })
            check(EdgeAt(100, pattern).SequenceEqual(pattern), "Hard contour, grain, alternating pixels or gradient changed");
        TestObliqueEdges(check);
        TestTexture(check);
        TestStrokeStrength(check);
        // Two unequal adjacent strokes activate both base and extra gain.
        // The combined result must respect the endpoints of limited-range Y.
        byte[] bright = [150,150,208,222,150];
        var dark = bright.Select(c => (byte)(251-c)).ToArray();
        check(EdgeAt(100,bright)[2]==235 && EdgeAt(100,dark)[2]==16, "Combined gain exceeded luma range");
        var flat = Enumerable.Repeat((byte)128, 25).ToArray();
        flat[12] = 132;
        var unchanged = flat.ToArray();
        basic.Apply(flat, default);
        check(flat.SequenceEqual(unchanged), "Sharpening must not smooth isolated grain");
        try { basic.Apply(new byte[24], default); throw new Exception("Short plane accepted"); }
        catch (ArgumentException) { }
        try { basic.Apply(flat, new CancellationToken(true)); throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) { }

        var random = new Random(1905);
        foreach (int width in new[] { 5, 7, 16, 33, 194, 1025 })
        foreach (int level in new[] { 1, 20, 39, 40, 41, 50, 69, 70, 71, 85, 99, 100 })
        {
            int height = width <= 7 ? width : 37;
            int area = width * height;
            var original = new byte[area + area/2];
            random.NextBytes(original);
            for (int k=0; k<area/2; k++) original[k] = (byte)(55 + original[k]/3);
            var filter = VideoLumaFilter.Create(width, height, level, false)!;
            var first = original.ToArray();
            filter.Apply(first, default);
            filter.Apply(new byte[area], default);
            var repeat = original.ToArray();
            filter.Apply(repeat, default);
            check(first.SequenceEqual(repeat), "Different preceding frame changed output");
            check(first.AsSpan(area).SequenceEqual(original.AsSpan(area)), "Chroma changed");
            for (int i = 0; i < area; i++)
            {
                if (i < 2*width || i >= area-2*width || i%width < 2 || i%width >= width-2)
                {
                    check(first[i] == original[i], "Unexpected border change");
                    continue;
                }
                int c = original[i], a = original[i-width], b = original[i+width],
                    l = original[i-1], r = original[i+1];
                int min = Math.Min(c, Math.Min(Math.Min(a,b), Math.Min(l,r)));
                int max = Math.Max(c, Math.Max(Math.Max(a,b), Math.Max(l,r)));
                // Evaluate the two separable binomial kernels independently.
                int Blur(int[] taps)
                {
                    int sum = 0, half = taps.Length/2;
                    for (int y=-half; y<=half; y++)
                    for (int x=-half; x<=half; x++)
                        sum += original[i+y*width+x] * taps[y+half] * taps[x+half];
                    return sum;
                }
                double band = Blur(Narrow)/16d - Blur(Wide)/256d;
                int edge = Math.Max(max-min, Math.Abs(a-b)+Math.Abs(l-r));
                double attenuation = Math.Clamp(Math.Min((160-edge)/128d, (max-min-8)/16d), 0, 1);
                double limit = (band < 0 ? c-min : max-c) / 2d;
                double gain = Math.Round(level*2.56)/256;
                double amount = Math.Min(limit, 3*attenuation*Math.Clamp(Math.Abs(band)-.5, 0, 6));
                double extra = 0;
                if (level >= 40)
                {
                    int contrast(int distance) => (c-original[i+distance])*Math.Sign(band);
                    int ridge = Math.Max(Math.Min(contrast(2),contrast(-2)),
                        Math.Min(contrast(2*width),contrast(-2*width)));
                    double continuation = Math.Min(Math.Abs(c-(l+r)/2d),Math.Abs(c-(a+b)/2d));
                    double peak = Math.Floor(ridge-continuation-4);
                    peak = Math.Min(peak, band < 0 ? c-16 : 235-c);
                    peak = Math.Min(peak, Math.Floor((Math.Abs(band)-.5)*8));
                    double strokeGain = Math.Round((level-39)/61d*2*65536)/65536;
                    double upperGain = Math.Round(Math.Max(0,level-70)/30d*2*65536)/65536;
                    extra = Math.Clamp(peak,0,60) * Math.Min(.5,attenuation) * (strokeGain+upperGain);
                }
                int expected = c + Math.Sign(band)*(int)Math.Floor(.5 + amount*gain + extra);
                expected = Math.Clamp(expected, Math.Min(16,min), Math.Max(235,max));
                check(first[i] == expected, "Incorrect band response or stale neighbor");
            }
        }
        var chart = new byte[97*53];
        random.NextBytes(chart);
        var previous = chart.ToArray();
        for (int level=1; level<=100; level++)
        {
            var current = chart.ToArray();
            VideoLumaFilter.Create(97,53,level,false)!.Apply(current,default);
            for (int i=0;i<chart.Length;i++)
            {
                int gain = current[i] - chart[i], prior = previous[i] - chart[i];
                check(gain * prior >= 0 && Math.Abs(gain) >= Math.Abs(prior), "Nonmonotonic sharpness");
            }
            previous = current;
        }
        Console.WriteLine("PASS adaptive video sharpening 0-100, separated stroke strengths, oblique edges, soft detail, grain, chroma, borders and cancellation");
    }

    private static void TestStrokeStrength(Action<bool, string> check)
    {
        const int w = 17, middle = w*w/2;
        foreach (bool vertical in new[] { false, true })
        foreach (int sign in new[] { -1, 1 })
        {
            // Leave 120 levels of headroom in both directions.
            byte ink = (byte)(128-16*sign);
            var source = Enumerable.Repeat((byte)(ink-64*sign),w*w).ToArray();
            var impulse = source.ToArray();
            impulse[middle] = ink;
            var copy = impulse.ToArray();
            VideoLumaFilter.Create(w,w,100,false)!.Apply(copy,default);
            // The existing band-pass moves the four neighbours by 3 here.
            // The new stroke term must leave this response exactly unchanged.
            foreach (int k in new[] { -w, -1, 1, w })
                impulse[middle+k] = (byte)(impulse[middle+k] + 3*sign);
            check(copy.SequenceEqual(impulse), "Added stroke gain to an isolated spike");
            for (int i=-w/2;i<=w/2;i++) source[middle + i*(vertical ? w : 1)] = ink;
            int Change(int level)
            {
                var frame = source.ToArray();
                VideoLumaFilter.Create(w,w,level,false)!.Apply(frame,default);
                return sign*(frame[middle]-ink);
            }
            check(Change(39)==0 && Change(40)==1 && Change(70)==30 && Change(71)==33 &&
                Change(80)==60 && Change(85)==75 && Change(100)==120,
                "Stroke gain starts at 40, increases faster above 70 and doubles the prior peak at 100");
            int previous = Change(39);
            for (int level=40;level<=100;level++)
            {
                int current = Change(level);
                check(current>=previous && current<=previous+(level>70 ? 3 : 1), "Discontinuous stroke boost");
                previous = current;
            }
        }
    }

    private static readonly int[] Narrow = [1,2,1];
    private static readonly int[] Wide = [1,4,6,4,1];

    private static void TestObliqueEdges(Action<bool, string> check)
    {
        // Shift a subpixel slope through different pixel phases. Preserve
        // coverage of high-contrast strokes, including their curved ends.
        const int w = 96;
        var filter = VideoLumaFilter.Create(w, w, 100, false)!;
        foreach (double slope in new[] { .09, .23, .47, .71, .89, -.34 })
        foreach (double phase in new[] { .0, .21, .5, .83 })
        {
            var frame = new byte[w*w];
            for (int y=0; y<w; y++)
            for (int x=0; x<w; x++)
            {
                double d = (x-48 - (y-48)*slope - phase) / Math.Sqrt(1+slope*slope);
                frame[y*w+x] = (byte)Math.Round(24 + 208*Math.Clamp(.5+d/1.2,0,1));
            }
            var original = frame.ToArray();
            filter.Apply(frame, default);
            check(original.SequenceEqual(frame), $"Subpixel coverage changed at slope {slope} phase {phase}");
        }
        var circle = new byte[w*w];
        for (int i=0; i<circle.Length; i++)
        {
            double x=i%w-47.35, y=i/w-47.87;
            circle[i]=(byte)Math.Round(24+208*Math.Clamp(Math.Sqrt(x*x+y*y)-33.5,0,1));
        }
        var copy = circle.ToArray();
        filter.Apply(copy, default);
        check(copy.SequenceEqual(circle), "Aliasing on an antialiased arc");
    }

    private static void TestTexture(Action<bool, string> check)
    {
        const int w = 128;
        var frame = new byte[w*w];
        for (int i=0; i<frame.Length; i++)
            frame[i] = (byte)Math.Round(128 + 20*Math.Cos(2*Math.PI*(i%w)/7.5) + 11*Math.Sin(2*Math.PI*(i/w)/11));
        double Energy(int level)
        {
            var output = frame.ToArray();
            VideoLumaFilter.Create(w, w, level, false)?.Apply(output, default);
            return output.Sum(p => (double)(p-128)*(p-128));
        }
        double baseline = Energy(0), medium = Energy(50), strong = Energy(100);
        check(medium > baseline*1.05 && strong > medium*1.05, "Lost useful texture with edge protection");
    }
}
