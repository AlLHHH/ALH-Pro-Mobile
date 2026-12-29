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
        TestFlowEdges(check);
        TestMotionTexture(check);
        TestCollapsedFlow(check);
        TestFlowReversal(check);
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

    private static void TestCollapsedFlow(Action<bool, string> check)
    {
        const int w = 192, h = 96, area = w*h, length = area*3/2;
        static byte[] Bands(int lo, int hi)
        {
            var plane = Enumerable.Repeat((byte)128, length).ToArray();
            for (int i = 0; i < area; i++) plane[i] = (byte)((i/16%2 == 0) ? lo : hi);
            return plane;
        }
        var a = Bands(40, 200);
        var b = Bands(200, 40);
        foreach (int direction in new[] { 0, 1, 2 })
        {
            var state = new MotionExposure(w, h, new(1, 100, 100, direction));
            int count = state.Phases(6, 1).Length;
            var result = new byte[length];
            var tail = new byte[length];
            foreach (int mean in new[] { 60, 180 })
            {
                // Intermediate samples have detail but the subject is washed
                // out or darkened relative to both actual video frames.
                var bad = Enumerable.Range(0, count).SelectMany(_ => Bands(mean-8, mean+8)).ToArray();
                state.Accumulate(a, b, result, bad, count, default);
                state.Finish(b, tail, default);
                check(result.SequenceEqual(a) && tail.SequenceEqual(b),
                    $"Collapsed flow affected a frame or its neighbour, direction {direction}");
            }
            var fade = Enumerable.Range(0, count).SelectMany(_ => Bands(119, 121)).ToArray();
            state.Accumulate(a, b, result, fade, count, default);
            state.Finish(b, tail, default);
            check(result.SequenceEqual(a) == (direction == 1) && tail.SequenceEqual(b) == (direction == 0),
                "Legitimate low-contrast transition rejected");
            if (direction == 2)
            {
                var frames = Enumerable.Range(0, count).SelectMany(k =>
                    k == count/2 ? Bands(160, 180) : Bands(119, 121)).ToArray();
                state.Accumulate(a, b, result, frames, count, default);
                check(!result.SequenceEqual(a), "One anomalous middle tap discarded the entire pair");
                var bad = Enumerable.Range(0, count).SelectMany(_ => Bands(165, 175)).ToArray();
                state.Accumulate(b, a, result, bad, count, default);
                state.Finish(a, tail, default);
                check(!result.SequenceEqual(b) && tail.SequenceEqual(a), "Prior valid half shutter lost or bad exposure leaked");
            }
        }
        Console.WriteLine("PASS ALH lost-subject guard, valid fades, half-shutter continuity and history reset");
    }

    private static void TestFlowEdges(Action<bool, string> check)
    {
        const int w=32, h=16, area=w*h, size=area*3/2;
        static byte[] Flat(byte y, byte uv)
        {
            var pixels = Enumerable.Repeat(uv, size).ToArray();
            pixels.AsSpan(0, area).Fill(y);
            return pixels;
        }
        foreach (int direction in new[] { 0, 1, 2 })
        {
            // Inject an isolated dark halo and chroma spike, even at plane seams.
            byte[] a=Flat(180, 106), b=Flat(212, 142), result=new byte[size], tail=new byte[size];
            var state=new MotionExposure(w,h,new(1,100,100,direction));
            int count=state.Phases(6,1).Length;
            byte[] samples=Enumerable.Range(0,count).SelectMany(_ => Flat(196,124)).ToArray();
            foreach(int i in new[] { 0, area-1, area/2+3, area, area+area/4-1, size-1 })
                samples[i] = (byte)(i<area ? 0 : 255);
            state.Accumulate(a,b,result,samples,count,default);
            state.Finish(b,tail,default);
            foreach(var frame in new[]{result,tail})
                check(frame.Take(area).All(v=>v>=180 && v<=212) && frame.Skip(area).All(v=>v>=106 && v<=142),
                    $"Flow halo or chroma overshoot, direction {direction}");
        }
        var left=Flat(32,128);
        var right=Flat(32,128);
        var taps=Enumerable.Range(0,6).SelectMany(_=>Flat(32,128)).ToArray();
        for(int y=0;y<h;y++)
        {
            int row=y*w;
            left[row+4]=right[row+6]=220;
            // A one-pixel moving stroke crosses a pixel whose endpoints agree.
            for(int k=0;k<6;k++) taps[k*size+row+(k<2?4:k<4?5:6)]=220;
            // Three discrete temporal taps otherwise create long quantized bands.
            for(int x=12;x<24;x++)
            {
                right[row+x]=224;
                for(int k=0;k<6;k++) taps[k*size+row+x]=(byte)(x<14+2*k?224:32);
            }
            for(int k=0;k<6;k++) taps[k*size+row+27]=255;
        }
        var effect=new MotionExposure(w,h,new(1,100,100,2));
        var output=new byte[size];
        effect.Accumulate(left,right,output,taps,6,default);
        check(output[5]>50 && output[27]==32, "Thin crossing has a hole or static background leaks");
        check(output[13]>output[14] && output[13]-output[14]<16, "High contrast shutter steps not feathered");
        check(output[11]==32 && output[24]==32 && output.Skip(area).All(p=>p==128),
            "Motion escaped its edge or crossed a plane");
        // A dark stroke passing in front of two lighter surfaces is valid.
        // Hard clamping every sample to its endpoints would erase the stroke.
        var stroke = Enumerable.Range(0,5).SelectMany(_=>Flat(196,128)).ToArray();
        for(int y=0;y<h;y++) stroke[2*size+y*w+12]=24;
        var forward = new MotionExposure(w,h,new(1,100,100,0));
        forward.Accumulate(Flat(180,128),Flat(212,128),output,stroke,5,default);
        check(output[6*w+12]==162, "Supported passing outline clipped to endpoint brightness");
        Console.WriteLine("PASS ALH occlusion, chroma guard, thin crossing and shutter bands");
    }

    private static void TestMotionTexture(Action<bool, string> check)
    {
        const int w=24, h=20, area=w*h, size=area*3/2;
        // Exercise luma and both subsampled planes, including motion next
        // to a static stroke. No global scene rejection on this small frame.
        foreach (int plane in new[] { 0, area, area+area/4 })
        foreach (int direction in new[] { 0, 1, 2 })
        foreach (int blend in new[] { 0, 60, 100 })
        {
            int stride = plane==0 ? w : w/2;
            int center = plane + 4*stride + 5;
            var exposure = new MotionExposure(w,h,new(1,100,blend,direction));
            int count = exposure.Phases(6,1).Length;
            byte[] a = Enumerable.Repeat((byte)80,size).ToArray();
            byte[] b = Enumerable.Repeat((byte)160,size).ToArray();
            byte[] taps = Enumerable.Repeat((byte)120,count*size).ToArray();
            byte[] result = new byte[size], tail = new byte[size];
            void Run()
            {
                exposure.Accumulate(a,b,result,taps,count,default);
                exposure.Finish(b,tail,default);
            }
            int weight = direction==2 ? blend/2 : blend;
            void Verify(int pixel, int forward, int backward, string message)
            {
                int left = a[pixel], right = b[pixel];
                int expectedLeft = direction==1 ? left : left + (forward-left)*weight/100;
                int expectedRight = direction==0 ? right : right + (backward-right)*weight/100;
                check(result[pixel]==expectedLeft && tail[pixel]==expectedRight,
                    $"{message}, plane={plane} direction={direction} blend={blend}");
            }
            // A warp creates a vertical seam, spatially coherent but absent
            // from both source neighbourhoods. Neither exposure may retain it.
            foreach (byte ghost in new byte[] { 16, 235 })
            {
                for (int k=0; k<count; k++)
                    for (int dy=-2; dy<=2; dy++) taps[k*size+center+dy*stride]=ghost;
                Run();
                Verify(center,120,120,"Persistent ALH stripe");
            }
            Array.Fill(taps,(byte)120);
            // An accidental match in moving texture should receive exposure.
            a[center]=b[center]=80;
            Run();
            Verify(center,120,120,"Frozen dot in moving texture");
            // A contiguous original line must remain fixed in all four axes.
            foreach (int step in new[] { 1, stride, stride-1, stride+1 })
            {
                b[center-step]=b[center+step]=80;
                Run();
                Verify(center,80,80,"Stationary stroke leaked");
                b[center-step]=b[center+step]=160;
            }
        }
        Console.WriteLine("PASS ALH persistent bright/dark seams, moving texture, fixed strokes, YUV and blend weights");
    }

    private static void TestFlowReversal(Action<bool, string> check)
    {
        var rng = new Random(902);
        int cases = 0;
        foreach ((int w, int h) in new[] { (2,2), (2,18), (34,2), (18,14), (96,54) })
        foreach (int direction in new[] { 0, 1, 2 })
        foreach (int capacity in new[] { 2, 3, 4, 6 })
        foreach (int rate in new[] { 1, 50, 82, 100 })
        {
            int size = w*h*3/2;
            var a = new byte[size];
            var b = new byte[size];
            rng.NextBytes(a);
            rng.NextBytes(b);
            var original = new MotionExposure(w,h,new(1,rate,73,direction));
            var reverse = new MotionExposure(w,h,new(1,rate,73,direction==2 ? 2 : 1-direction));
            int count = original.Phases(capacity,1).Length;
            var taps = new byte[count*size];
            rng.NextBytes(taps);
            var start = new byte[size];
            var end = new byte[size];
            var reversed = new byte[size];
            var reversedEnd = new byte[size];
            original.Accumulate(a,b,start,taps,count,default);
            original.Finish(b,end,default);
            reverse.Accumulate(b,a,reversed,taps.Chunk(size).Reverse().SelectMany(frame=>frame).ToArray(),count,default);
            reverse.Finish(a,reversedEnd,default);
            check(start.SequenceEqual(reversedEnd) && end.SequenceEqual(reversed),
                $"Flow reversal mismatch at {w}x{h}, direction {direction}, taps {count}, rate {rate}");
            cases++;
        }
        Console.WriteLine($"PASS {cases} ALH reverse-shutter checks including single-column chroma");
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
