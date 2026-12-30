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
        TestWarpConfidence(check);
        TestTrajectory(check);
        TestExposurePlans(check);
        TestGpuSampling(check);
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

    private static void TestWarpConfidence(Action<bool, string> check)
    {
        // Exercise partial cells on both axes (including a 1-pixel chroma tail).
        const int w = 98, h = 98, area = w*h, size = area*3/2, center = 48*w+48;
        var a = Enumerable.Repeat((byte)128, size).ToArray();
        var b = (byte[])a.Clone();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y*w+x;
            a[i] = (byte)(x < 48 ? 40 : 200);
            b[i] = (byte)(240-a[i]);
            if (Math.Abs(x-48) <= 5) a[i] = b[i] = 40;
            if (x == 32) a[i] = b[i] = 225;
        }
        foreach (int direction in new[] { 0, 1, 2 })
        foreach (int rate in new[] { 50, 100 })
        {
            var state = new MotionExposure(w,h,new(1,rate,100,direction));
            int count = state.Phases(6,1).Length;
            byte[] good = new byte[size*count], result = new byte[size], tail = new byte[size];
            for (int k = 0; k < count; k++)
            {
                var tap = good.AsSpan(k*size, size);
                tap.Fill(128);
                // Retain contrast in the warp. A flat plane is a different
                // failure mode caught by the existing lost-subject guard.
                for (int y = 0; y < h; y++)
                    tap.Slice(y*w, w).Fill((byte)(y < h/3 ? 60 : 190));
                if (k == 0 || k == count-1)
                {
                    (k == 0 ? a : b).CopyTo(tap);
                    tap[center-16] = 130;
                }
                // A chroma warp over a completely stationary plane.
                tap[area+24*w/2+24] = 245;
            }
            check(state.Accumulate(a,b,result,good,count,default), "Coherent crossing was rejected");
            state.Finish(b,tail,default);
            check((result[center] > 50) == (direction != 1) && (tail[center] > 50) == (direction != 0),
                "Overlapping moving colours froze a hard seam");
            check(result[center-16] == 225 && tail[center-16] == 225 &&
                  result.AsSpan(area).SequenceEqual(a.AsSpan(area)) && tail.AsSpan(area).SequenceEqual(b.AsSpan(area)),
                "Fixed hairline or stationary chroma leaked in moving texture");

            // Both middle samples shatter, despite the same background.
            // Keep the good half on this frame, carry nothing into the next.
            var broken = (byte[])good.Clone();
            foreach (int k in new[] { (count-1)/2, count/2 })
                for (int i = 0; i < area; i++)
                    broken[k*size+i] = (byte)(((i%w/2 + i/w/2) & 1) == 0 ? 16 : 235);
            state.Accumulate(a,b,result,good,count,default);
            check(!state.Accumulate(b,a,result,broken,count,default), "Fragmented warp accepted");
            check(result.SequenceEqual(tail), "Rejected warp discarded previous valid exposure");
            state.Finish(a,tail,default);
            check(tail.SequenceEqual(a), "Rejected warp leaked across the cut");
            if (direction == 2)
            {
                good.AsSpan(count/2*size, size).CopyTo(broken.AsSpan(count/2*size));
                check(state.Accumulate(a,b,result,broken,count,default), "A single noisy tap rejected the pair");
                state.Finish(b,tail,default);
            }
        }
        Console.WriteLine("PASS ALH wide crossings, stationary strokes and chroma, fragmented warp and cut history");
    }

    private static void TestExposurePlans(Action<bool, string> check)
    {
        int cases = 0;
        foreach (int direction in new[] { 0, 1, 2 })
        foreach (int capacity in new[] { 2, 3, 4, 6 })
        foreach (int rate in new[] { 1, 35, 50, 60, 61, 64, 65, 80, 100 })
        {
            const int w = 128, h = 122, size = w*h*3/2;
            var settings = new MotionBlurSettings(1,rate,73,direction);
            var reference = new MotionExposure(w,h,settings);
            var reduced = new MotionExposure(w,h,settings);
            byte[] Frame(int x)
            {
                var f = new byte[size];
                for (int i=0; i<size; i++)
                    f[i] = (byte)(40+((i%w+x)/6 + i/w/9)%3*65);
                return f;
            }
            byte[] a = Frame(0), left = new byte[size], right = new byte[size];
            int step = 0;
            foreach (double ratio in new[] { 1.0, .5, .9, 1.0 })
            {
                var full = reference.Phases(capacity,ratio);
                var plan = reduced.Plan(capacity,ratio);
                check(ReferenceEquals(plan.Times,reduced.Plan(capacity,ratio).Times),
                    "Constant cadence recreated the native phase table");
                check(plan.FullCount == full.Length && full.AsSpan(plan.First,plan.Times.Length).SequenceEqual(plan.Times)
                    && plan.First <= (full.Length-1)/2 && plan.First+plan.Times.Length > full.Length/2,
                    "Missing exposure guard or changed original phase time");
                if (ratio == 1 && capacity >= 4 && direction == 2 && (rate == 64 || rate == 65))
                    check(plan.Times.Length == (rate == 64 ? 2 : 4),
                        $"Unexpected two-sided sampling threshold at {rate}%");
                if (ratio == 1 && capacity >= 4 && (rate == 50 || rate == 100))
                    check(plan.Times.Length == (direction == 2 ? 2 : 1)*(rate == 50 ? 1 : 2),
                        $"Unexpected native sample count at {rate}%, direction {direction}");
                var b = Frame((step+1)*8);
                var taps = full.SelectMany(t => Frame(step*8+(int)Math.Round(t*8))).ToArray();
                var compact = taps.AsSpan(plan.First*size,plan.Times.Length*size).ToArray();
                // Motion-only probes write Y in each I420 slot. Poison both unused
                // planes, including the last slot, to detect an accidental chroma read.
                for (int i = 0; i < plan.Times.Length; i++)
                    compact.AsSpan(i*size+w*h, size-w*h).Fill((byte)((i+step)%2==0 ? 0 : 255));
                bool accepted = reference.Accumulate(a,b,left,taps,full.Length,default,ratio);
                bool selected = reduced.Accumulate(a,b,right,compact,plan,default);
                check(accepted == selected && left.SequenceEqual(right),
                    $"Sparse phases changed pair {step} at {rate}%, direction {direction}, capacity {capacity}");
                a = b;
                step++;
                cases++;
            }
            reference.Finish(a,left,default);
            reduced.Finish(a,right,default);
            check(left.SequenceEqual(right), "Exposure history diverged after a cadence change");
        }
        var small = new MotionExposure(118,120,new(1,50,100,2));
        check(small.Plan(6,1).Times.Length == 6, "Per-pixel mode lost samples");
        Console.WriteLine($"PASS {cases} sparse exposure vs dense pairs, VFR, clipping and tail");
    }

    private sealed class FakeDevice(string failure) : IMotionDevice
    {
        internal int Calls, Releases;
        public void Sample(MotionTrajectory paths, byte[] source, byte[] destination, CancellationToken token)
        {
            Calls++;
            if (Calls == 2 && failure == "cancel") throw new OperationCanceledException();
            if (Calls == 2 && failure == "partial")
            {
                destination.AsSpan(0, paths.Size / 2).Fill(255);
                throw new TimeoutException();
            }
            paths.SampleFrame(source, destination, 1, token);
            if (Calls == 1 && failure == "wrong") destination[1241] ^= 1;
            if (Calls == 2 && failure == "later") destination[paths.Size-1] ^= 1;
            if (Calls == 2 && failure == "centre") destination[105*386+193] ^= 1;
        }
        public void Dispose() => Releases++;
    }

    private static void TestGpuSampling(Action<bool, string> check)
    {
        const int w = 386, h = 210, area = w*h, size = area*3/2;
        var opts = new MotionBlurSettings(1, 100, 73, 2);
        check(MotionGpuRoute.Eligible(opts, w, h, true) &&
              !MotionGpuRoute.Eligible(opts, w, h, false) &&
              !MotionGpuRoute.Eligible(new(0, 100, 100, 0), w, h, true) &&
              !MotionGpuRoute.Eligible(new(1, 100, 0, 1), w, h, true) &&
              !MotionGpuRoute.Eligible(opts, 118, h, true) &&
              !MotionGpuRoute.Eligible(opts, 385, h, true) &&
              !MotionGpuRoute.Eligible(opts, 5120, 2880, true), "Unexpected GLES eligibility");

        static byte[] Frame(int shift)
        {
            var bytes = new byte[size];
            for (int i = 0; i < area; i++)
                bytes[i] = (byte)(40 + ((i%w+shift)/7 + i/w/5)%5*32);
            for (int i = area; i < size; i++) bytes[i] = (byte)(50 + ((i+shift/2)%17)*8);
            return bytes;
        }

        var still = Frame(0);
        var grid = new MotionTrajectory(w,h);
        grid.Measure(still,still,default);
        check(grid.Vectors.Length == 17*9*8 && grid.Activity.Length == 49*27 &&
            grid.Size % 4 == 2, "I420 and compute buffer layout");
        using (var idle = new MotionGpuRoute(() => throw new Exception("Unexpected driver probe"),
            () => false, _ => throw new Exception("Unexpected device activity")))
        {
            var dest = new byte[size];
            check(idle.TrySample(grid, still, dest, 2, default) && dest.SequenceEqual(still),
                "No GPU initialization on stills");
        }

        foreach (int direction in new[] { 0, 1, 2 })
        foreach (var fault in new[] { "none", "wrong", "later", "centre", "partial", "memory", "init", "cancel" })
        {
            var gpu = new FakeDevice(fault);
            var logs = new List<string>();
            using var route = new MotionGpuRoute(
                () => fault == "init" ? throw new NotSupportedException() : gpu,
                () => fault == "memory" && gpu.Calls > 0, logs.Add);
            var settings = new MotionBlurSettings(1, 100, 73, direction);
            var cpu = new MotionExposure(w,h,settings,3);
            var hybrid = new MotionExposure(w,h,settings,3) { Gpu = route };
            var expected = new byte[size];
            var result = new byte[size+8];
            result.AsSpan(size).Fill(111);
            var a = still;
            bool canceled = false;
            for (int step = 0; step < 3; step++)
            {
                var b = Frame((step+1)*8);
                var times = cpu.Phases(6,1);
                var taps = times.SelectMany(t => Frame(step*8 + (int)Math.Round(t*8))).ToArray();
                check(cpu.Accumulate(a,b,expected,taps,times.Length,default), "Unexpected cut in GPU fixture");
                try { hybrid.Accumulate(a,b,result,taps,times.Length,default); }
                catch (OperationCanceledException) { canceled = true; break; }
                check(expected.AsSpan().SequenceEqual(result.AsSpan(0,size)) && result.Skip(size).All(v=>v==111),
                    $"GPU fallback leaked or changed a plane ({fault}, direction {direction}, pair {step})");
                a = b;
            }
            if (!canceled)
            {
                cpu.Finish(a,expected,default);
                hybrid.Finish(a,result,default);
                check(result.AsSpan(0,size).SequenceEqual(expected), "GPU altered shutter history");
            }
            route.Dispose();
            check(canceled == (fault == "cancel") && gpu.Releases == (fault == "init" ? 0 : 1),
                $"GPU cancellation / disposal ({fault}, {direction})");
            int calls = fault switch { "none" => direction == 2 ? 6 : 3, "init" => 0,
                "wrong" or "memory" => 1, _ => 2 };
            check(gpu.Calls == calls && logs.Any(line => line.Contains("回退")) == (fault is not ("none" or "cancel")),
                $"GPU selection or repeated probe ({fault}, {direction}, {gpu.Calls} calls)");
        }
        Console.WriteLine("PASS 24 GPU sampling, cancellation, partial-write fallback and history checks");
    }

    private static void TestTrajectory(Action<bool, string> check)
    {
        // Partial cells, an object crossing several blocks and a stationary
        // caption. The native phases contain a false line and saturated U/V.
        const int w = 386, h = 210, area = w*h, size = area*3/2;
        static byte[] Frame(int left)
        {
            var frame = Enumerable.Repeat((byte)128, size).ToArray();
            frame.AsSpan(0,area).Fill(42);
            for (int y = 12; y < 26; y++)
            for (int x = 20; x < w-20; x++)
                frame[y*w+x] = (byte)(x%8 < 4 ? 206 : 52);
            for (int y = 60; y < 178; y++)
            for (int x = left; x < left+90; x++)
                frame[y*w+x] = (byte)(172 + ((x-left)/9 + y/7)%2*24);
            return frame;
        }

        var a = Frame(101);
        var b = Frame(113);
        var c = Frame(125);
        foreach (int direction in new[] { 0, 1, 2 })
        {
            int Process(int rate, int budget, out byte[] mid)
            {
                var state = new MotionExposure(w,h,new(1,rate,100,direction),budget);
                var times = state.Phases(6,1);
                check(times.Length == (direction == 2 ? 4 : 3) &&
                    times.Zip(times.Skip(1)).All(p => p.First < p.Second), "Wrong trajectory probes");
                var output = new byte[size];
                for (int step = 0; step <= 1; step++)
                {
                    var taps = times.SelectMany(t => Frame(101 + step*12 + (int)Math.Round(t*12))).ToArray();
                    for (int k = 0; k < times.Length; k++)
                    {
                        taps.AsSpan(k*size+area,area/2).Fill(255);
                        for (int y = 60; y < 178; y++) taps[k*size+y*w+157] = 0;
                    }
                    check(state.Accumulate(step==0 ? a : b,step==0 ? b : c,output,taps,times.Length,default),
                        "Coherent motion rejected");
                }
                check(output.AsSpan(0,30*w).SequenceEqual(b.AsSpan(0,30*w)), "Static caption moved");
                check(output.AsSpan(area).SequenceEqual(b.AsSpan(area)), "Invented U/V reached the output");
                int forward = 0, back = 0;
                for (int y = 80; y < 160; y++)
                {
                    check(output[y*w+157] >= 172, "Synthesized stripe appeared inside the object");
                    for (int dx = 0; dx < 12; dx++)
                    {
                        forward += output[y*w+203+dx] - 42;
                        back += output[y*w+112-dx] - 42;
                    }
                }
                check((forward > 0) == (direction != 1) && (back > 0) == (direction != 0),
                    $"Trajectory direction {direction}, rate {rate}, energies {forward}/{back}");
                mid = output;
                state.Finish(c,new byte[size],default);
                output = new byte[size];
                state.Finish(a,output,default);
                check(output.SequenceEqual(a), "Trajectory crossed a reset");
                return forward + back;
            }
            int shortTrail = Process(50,1,out _);
            int longTrail = Process(100,1,out var serial);
            Process(100,3,out var parallel);
            check(serial.SequenceEqual(parallel), "Row scheduling changed exposure");
            check(longTrail > shortTrail, "Full exposure did not extend travel");
        }

        Console.WriteLine("PASS ALH original-frame trails, phase and row budgets, corrupt luma/chroma, caption and history");
    }

    private static void TestFlowReversal(Action<bool, string> check)
    {
        var rng = new Random(902);
        int cases = 0;
        foreach ((int w, int h) in new[] { (2,2), (2,18), (34,2), (18,14), (96,54), (34,34), (98,98), (120,122), (246,142) })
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
