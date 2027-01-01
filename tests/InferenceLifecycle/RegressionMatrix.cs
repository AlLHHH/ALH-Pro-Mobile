using ALHProMobile.Services;
using System.Runtime.InteropServices;

// Declarative cases with their own inputs. A broken case must not hide later failures.
internal static partial class RegressionMatrix
{
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    public static async Task Run()
    {
        List<Exception> failures = [];
        async Task Case(string name, Func<Task> test)
        {
            try
            {
                await test().WaitAsync(TimeSpan.FromSeconds(15));
                Console.WriteLine("PASS " + name);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"FAIL {name}: {e}");
                failures.Add(new Exception(name, e));
            }
        }
        Task Sync(string name, Action test) => Case(name, () => { test(); return Task.CompletedTask; });

        foreach (var (num, den) in new[] { (8, 1), (24_000, 1001), (30_000, 1001), (60_000, 1001), (120, 1) })
            await Sync($"timeline {num}/{den} across chunk boundaries", () => Timeline(num, den));
        await Sync("VFR gaps, invalid timestamps, restart and saturation", ClockEdges);
        await Sync("container end reconstructed from the final two sample timestamps", Tail);
        foreach (int format in new[] { PlaneLayout.I420, PlaneLayout.Nv12 })
            await Sync($"planar crop format {format} with padding and truncated chroma", () => Crop(format));
        foreach (int step in new[] { 1, 2, 3, 4 })
            await Sync($"flexible plane stride {step} write guards and pack", () => Planes(step));
        await Sync("AAC-LC rate table, mono and stereo signaling", AudioRates);
        await Sync("downmix impulses, full scale and channel isolation", AudioMix);
        await Sync("audio trim boundaries and discontinuities", AudioTail);
        await Sync("codec watchdog first frame, drain deadline and publication", Codec);
        await Sync("RIFE scratch reuse across recycled frames and resolutions", PairIdentity);
        await Sync("luma guard on fades, tiny details and corrupt flat frames", Luma);
        await Sync("blur planning and transposed sizes for each repair setting", PhotoPlans);
        await Sync("pooled blur buffers under concurrent and malformed inputs", BlurPool);
        await Sync("luma recovery preserves alpha, padding and the high-contrast edge guard", RestoreLuma);
        await Sync("weighted progress continuity for every processing combination", Progress);
        await Sync("ETA warm-up, stale samples and a second batch", Eta);
        await Sync("legacy log export across byte boundaries with partial writes", LogExport);
        await Sync("task log bounded history and page isolation after restart", LogPages);
        await Sync("diagnostics sampling over different input cadences", LogThrottle);
        await Case("pause, cancel one waiter, resume the rest and clear wake state", Pause);
        await Case("two simultaneous starts own exactly one scope", ConcurrentStart);
        foreach (string stage in new[] { "read", "write", "flush", "progress", "cancel", "complete" })
            await Case($"media copy {stage} with short reads", () => Copy(stage));
        if (failures.Count > 0) throw new AggregateException(failures);
    }

    static void Timeline(int num, int den)
    {
        // Compare accumulated double seconds with integer rational timestamps.
        var state = new FrameTimebaseState((double)num / den, 1);
        state.NoteAlreadyQueuedFirst(0);
        state.BeginAfterFirstAlreadyQueued(null);
        int sent = 1;
        for (int i = 1; i <= 180_000; i++)
        {
            long expected = ((long)i * den * 1_000_000 + num / 2) / num;
            Require(Math.Abs(state.PeekNextPtsUs() - expected) <= 1, $"PTS drift at {i}");
            long last = state.LastQueuedPtsUs;
            if (i % 37 < 4)
            {
                state.Skip(null, i % 13);
                Require(last == state.LastQueuedPtsUs, "skipped frame was queued");
            }
            else
            {
                state.Commit(null, i % 13);
                Require(state.LastQueuedPtsUs > last, "PTS repeated");
                sent++;
            }
        }
        Require(state.QueuedFrames == sent, "incorrect queue count");
    }

    static void ClockEdges()
    {
        var state = new FrameTimebaseState(double.NaN, 25);
        double[] intervals = [0, .0000001, double.NaN, double.PositiveInfinity, -1, .94];
        state.NoteAlreadyQueuedFirst(0);
        state.BeginAfterFirstAlreadyQueued(intervals);
        Require(state.TimelineFps == 25 && state.NextPtsUs == 40000, "fallback rate");
        for (int i = 1; i < intervals.Length; i++)
        {
            long before = state.NextPtsUs;
            state.Commit(intervals, i);
            Require(state.NextPtsUs > before, "non-increasing VFR");
        }
        Require(state.EndUs == 1_100_000, "invalid durations compressed a pause");
        state.Reset();
        Require(state.QueuedFrames == 0 && state.EndUs == 0 && state.PlanTailHold().Count == 0, "reset left timing data");
        Reject<InvalidOperationException>(() => state.BeginAfterFirstAlreadyQueued([double.MaxValue]));
        Require(FrameTimebase.SourceStep(9000, 8000, .04, true) == .04 &&
            FrameTimebase.TrackTail(500000, 800000, 1100000, .04) == .2, "nonzero source origin");
    }

    static void Tail()
    {
        var rng = new Random(7133);
        foreach (double rate in new[] { 8, 23.976, 59.94, 120, double.NaN })
        for (int i = 0; i < 2500; i++)
        {
            long pts = rng.NextInt64(0, 8_000_000_000);
            long total = pts + rng.Next(2, 10_000_000);
            long previous = rng.Next(0, 1_000_000);
            var tail = FrameTimebase.PlanTailHoldPtsUs(pts, total, previous, rate, 30);
            Require(tail.Count < 64, "unbounded hold");
            foreach (long value in tail)
            {
                Require(value > pts && value < total, $"tail order at seed 7133, index {i}");
                previous = value - pts;
                pts = value;
            }
            Require(Math.Abs(pts + previous - total) <= 2, "MP4 duration drift");
        }
    }

    static void Crop(int format)
    {
        var random = new Random(935);
        for (int i = 0; i < 100; i++)
        {
            int w = 2 * random.Next(1, 36), h = 2 * random.Next(1, 28);
            int left = 2 * random.Next(5), top = 2 * random.Next(4);
            int stride = w + left + 2 * random.Next(7), slice = top + h + 2 * random.Next(5);
            int area = stride * slice;
            var input = new byte[area * 3 / 2];
            random.NextBytes(input);
            byte[] output = new byte[w * h * 3 / 2];
            var expected = new List<byte>();
            int last = 0;
            for (int channel = 0; channel < 3; channel++)
            {
                int scale = channel == 0 ? 1 : 2;
                for (int y = top / scale; y < (top + h) / scale; y++)
                for (int x = left / scale; x < (left + w) / scale; x++)
                {
                    last = channel == 0 ? y * stride + x : format == PlaneLayout.Nv12
                        ? area + y * stride + 2 * x + channel - 1
                        : area + (channel - 1) * area / 4 + y * stride / 2 + x;
                    expected.Add(input[last]);
                }
            }
            void Decode(int length) => PlaneLayout.FromDecoder(input.AsSpan(0, length), format, stride, slice,
                left, top, w, h, output);
            Decode(last + 1);
            Require(output.SequenceEqual(expected), $"luma or chroma shifted on crop {i}");
            Array.Fill(output, (byte)73);
            Reject<InvalidOperationException>(() => Decode(last));
            Require(output.All(x => x == 73), "truncated frame partially written");
        }
    }

    static void Planes(int step)
    {
        foreach (int width in new[] { 1, 2, 17, 63 })
        foreach (int height in new[] { 1, 9, 58 })
        foreach (int padding in new[] { 0, 1, 16 })
        {
            int stride = width * step + padding, length = (height - 1) * stride + (width - 1) * step + 1;
            var plane = Enumerable.Repeat((byte)255, length + 5).ToArray();
            byte[] input = Enumerable.Range(0, width * height).Select(n => (byte)(n % 251)).ToArray();
            PlaneLayout.WritePlane(input, width, height, plane.AsSpan(2, length), stride, step);
            var decoded = new byte[input.Length];
            PlaneLayout.Pack(plane.AsSpan(2, length), stride, step, width, height, decoded);
            Require(decoded.SequenceEqual(input) && plane.Count(v => v != 255) == input.Length &&
                    plane[0] == 255 && plane[1] == 255 && plane[^3] == 255, "row padding overwritten");
            Reject<InvalidOperationException>(() => PlaneLayout.WritePlane(input, width, height, plane.AsSpan(2, length - 1), stride, step));
            Reject<InvalidOperationException>(() => PlaneLayout.Pack(plane.AsSpan(2, length - 1), stride, step, width, height, decoded));
        }
    }

    static void AudioRates()
    {
        int[] rates = [96000,88200,64000,48000,44100,32000,24000,22050,16000,12000,11025,8000,7350];
        for (int i = 0; i < rates.Length; i++)
        for (int channels = 1; channels <= 2; channels++)
        {
            byte[] config = AudioPolicy.AacConfig(rates[i], channels);
            int bits = (config[0] << 8) | config[1];
            Require(config.Length == 2 && bits >> 11 == 2 && ((bits >> 7) & 15) == i &&
                ((bits >> 3) & 15) == channels && (bits & 7) == 0, "invalid ASC");
        }
        Reject<IOException>(() => AudioPolicy.AacConfig(44099, 2));
        Reject<ArgumentOutOfRangeException>(() => AudioPolicy.AacConfig(44100, 6));
    }

    static void AudioMix()
    {
        foreach (int channels in new[] { 2, 3, 4, 6, 8 })
        {
            short[] samples = new short[channels * 4];
            samples[0] = short.MaxValue;
            samples[channels + 1] = short.MinValue;
            if (channels >= 6) samples[channels * 2 + 3] = short.MaxValue;
            Array.Fill(samples, short.MaxValue, channels * 3, channels);
            byte[] data = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
            // 只有声道布局明确标记了低频通道，才期待第 4 路静音。
            AudioPolicy.Downmix(data, 4, channels, 2, channels switch
            {
                6 => [1, 2, 3, 4, 5, 6],
                8 => [1, 2, 3, 4, 5, 6, 33, 34],
                _ => null
            });
            var mixed = MemoryMarshal.Cast<byte, short>(data);
            Require(mixed[0] > 0 && mixed[1] == 0 && mixed[2] == 0 && mixed[3] < 0 &&
                    mixed[4] == 0 && mixed[5] == 0 && mixed[6] >= 32766 && mixed[7] >= 32766,
                    $"channel or level regression for {channels} inputs");
            if (channels >= 6)
            {
                var unlabeled = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
                AudioPolicy.Downmix(unlabeled, 4, channels, 2);
                var fallback = MemoryMarshal.Cast<byte, short>(unlabeled);
                Require(fallback[4] > 0 && fallback[4] == fallback[5] &&
                        fallback[6] >= 32766 && fallback[7] >= 32766,
                        $"unlabeled channel or level regression for {channels} inputs");
            }
            data = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
            AudioPolicy.Downmix(data, 4, channels, 1);
            mixed = MemoryMarshal.Cast<byte, short>(data);
            Require(mixed[0] == short.MaxValue / channels && mixed[1] == short.MinValue / channels &&
                    mixed[3] == short.MaxValue, "mono overflow");
        }
    }

    static void AudioTail()
    {
        foreach (long offset in new long[] { -1, 0, 1, 249, 250, 21332, 21333, 21334 })
            Require(AudioPolicy.EndsInsidePacket(1, 21334, 21334 + offset) == (offset >= 250 && offset < 21333),
                $"audio trim {offset}");
        Require(!AudioPolicy.EndsInsidePacket(0, 150001, 151000) &&
                !AudioPolicy.EndsInsidePacket(-1, 48000, 49000), "gap mistaken for one packet");
    }

    static void Codec()
    {
        var deadline = new CodecDeadline(150, true, false);
        Require(!deadline.Expired(30149) && deadline.Expired(30150), "startup deadline");
        deadline.Output(20000);
        Require(!deadline.Expired(39999) && deadline.Expired(40000), "interframe watchdog");
        deadline.EndInput(25000);
        deadline.Output(39000);
        Require(!deadline.Expired(39999) && deadline.Expired(40000), "drain deadline extended");
        for (int i = 0; i < 7; i++)
            Reject<InvalidOperationException>(() => CodecDeadline.RequireComplete((i & 1)>0, (i & 2)>0, (i & 4)>0));
        CodecDeadline.RequireComplete(true, true, true);
        Reject<OperationCanceledException>(() => CodecDeadline.Check(new CancellationToken(true), 9, 1, "export"));
    }

    static void PairIdentity()
    {
        var a = new object();
        var b = new object();
        var first = new RifeInputStamp(new(a, b), 190, 107, 192, 128);
        var next = first with { Pair = new(b, a) };
        Require(first.CanReuse(first) && !first.CanReuse(first with { Pair = new(a, b) }) &&
            first.CanAdvance(next) && !first.CanAdvance(first), "frame token confused with recycled pixels");
        Require(!first.CanAdvance(next with { PaddedW = 224 }) && !first.CanAdvance(next with { H = 106 }) &&
            !default(RifeInputStamp).CanReuse(default), "stale geometry reused");
    }

    static void Luma()
    {
        foreach (int length in new[] { 1, 257, 32768 })
        {
            var left = Enumerable.Repeat((byte)16, length).ToArray();
            var right = Enumerable.Repeat((byte)236, length).ToArray();
            var mid = Enumerable.Repeat((byte)126, length).ToArray();
            Require(InterpolationPolicy.ValidLuma(mid,left,right,.5f), "valid fade rejected");
            left[^1]++;
            Require(!InterpolationPolicy.ValidLuma(mid,left,right,.5f) || length == 1, "detail lost at final pixel");
            Require(!InterpolationPolicy.ValidLuma(mid.AsSpan(1),left,right,.5f), "incomplete output");
        }
    }
}
