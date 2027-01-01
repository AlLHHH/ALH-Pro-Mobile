using System.Buffers.Binary;
using System.Text;
using ALHProMobile.Services;

internal static class MovPcmTests
{
    static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    static byte[] U32(params uint[] values)
    {
        byte[] data = new byte[4 * values.Length];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(i * 4), values[i]);
        return data;
    }

    static byte[] Box(string type, params byte[][] children)
    {
        byte[] data = Join(children);
        return Join(U32((uint)data.Length + 8), Encoding.ASCII.GetBytes(type), data);
    }

    // Two chunks separated by unrelated movie bytes. QuickTime v1 reports
    // 16 in its legacy field even for 24-bit and floating point samples.
    static byte[] Movie(string tag, byte[] pcm, bool little = false, bool wide = false,
        uint offset = 0, bool edit = false, uint? badSize = null, bool duplicate = false)
    {
        uint bytes = (uint)pcm.Length / 4;
        var header = U32(0, 1, tag == "lpcm" ? 2u << 16 : tag is "ipcm" or "fpcm" ? 0 : 1u << 16, 0,
            (2u << 16) + (bytes == 1 ? 8u : 16u), 0, 48000u << 16);
        byte[] description = tag == "lpcm"
            ? Box(tag, header, U32(72, 0x40e77000, 0, 2, 0x7f000000, bytes * 8, 12, 2 * bytes, 1))
            : tag is "ipcm" or "fpcm"
            ? Box(tag, header, Box("pcmC", U32(0), new byte[] { (byte)(little ? 1 : 0), (byte)(bytes * 8) }))
            : Box(tag, header, U32(1, bytes, bytes * 2, 2),
                Box("wave", Box("enda", new byte[]{0, little ? (byte)1 : (byte)0})));
        uint pos = offset == 0 ? 8 : offset, pos2 = pos + 2 * bytes + 5;
        byte[] table = Box("stbl", Box("stsd", U32(0, 1), description),
            Box("stts", U32(0, 1, 2, 1)), Box("stsc", U32(0, 1, 1, 1, 1)),
            Box("stsz", U32(0, badSize ?? bytes * 2, 2)),
            wide ? Box("co64", U32(0, 2, 0, pos, 0, pos2)) : Box("stco", U32(0, 2, pos, pos2)));
        byte[] mdia = Box("mdia", Box("hdlr", U32(0, 0, 0x736f756e)), Box("mdhd", U32(0, 0, 0, 48000)), Box("minf", table));
        byte[] track = Box("trak", Box("tkhd", U32(0, 0, 0, 12)), mdia,
            edit ? Box("edts", Box("elst", U32(0, 2, 480, uint.MaxValue, 65536, 1, 1, 65536))) : []);
        return Join(Box("mdat", pcm[..(pcm.Length / 2)], new byte[5], pcm[(pcm.Length / 2)..]),
            Box("moov", Box("mvhd", U32(0, 0, 0, 48000)), track, duplicate ? track : []));
    }

    // Real v2 rate, interleaved PCM16. Optional extra audio tracks expose
    // the difference between missing audio and ambiguous track selection.
    static byte[] LinearMovie(byte[] data, int rate, int channels, byte[]? chan = null, int other = 0)
    {
        uint count = (uint)(data.Length / (2 * channels));
        var hz = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(hz, rate);
        var entry = Box("lpcm", U32(0, 1, 2u << 16, 0, (3u << 16) + 16, 0, 65536, 72),
            hz, U32((uint)channels, 0x7f000000, 16, 12, (uint)channels * 2, 1), chan ?? []);
        var table = Box("stbl", Box("stsd", U32(0, 1), entry),
            Box("stts", U32(0, 1, count, 1)), Box("stsc", U32(0, 1, 1, count, 1)),
            Box("stsz", U32(0, (uint)channels * 2, count)), Box("stco", U32(0, 1, 8)));
        byte[] Track(uint id, byte[] stbl) => Box("trak", Box("tkhd", U32(0, 0, 0, id)),
            Box("mdia", Box("hdlr", U32(0, 0, 0x736f756e)), Box("mdhd", U32(0, 0, 0, (uint)rate)), Box("minf", stbl)));
        var secondary = Track(13, Box("stbl", Box("stsd", U32(0, 1), Box("mp4a", new byte[28]))));
        return Join(Box("mdat", data), Box("moov", other < 0 ? secondary : [], Track(12, table), other > 0 ? secondary : []));
    }

    static void RetrieverTimeline(Action<bool, string> check)
    {
        var pts = FrameTimebase.CollectRetrieverPts(
            Enumerable.Range(0, 120000).Select(i => i * 1000000L / 30), 0, default);
        check(pts.Count == 120000 && pts[100000] == 3333333333L && pts[^1] == 3999966666L &&
              FrameTimebase.TrackTail(4000000000L, pts[0], pts[^1], 0) < .034,
              "Retriever without frame count must retain timestamps after frame 100000");
        check(FrameTimebase.CollectRetrieverPts([0, 80, 40], 3, default, 3).SequenceEqual([0L, 40L, 80L]),
              "Exact index limit is valid at EOF, including reordered frames");
        static IEnumerable<long> Broken()
        {
            yield return 0;
            yield return 40;
            throw new IOException("read failed");
        }
        void Reject(IEnumerable<long> input, int declared = 0)
        {
            try { FrameTimebase.CollectRetrieverPts(input, declared, default, 3); }
            catch (IOException) { return; }
            throw new Exception("Incomplete retriever index accepted");
        }
        Reject([0, 40, 80, 120]);
        Reject([0, 40], 3);
        Reject([]);
        Reject(Broken());
        using var stop = new CancellationTokenSource();
        IEnumerable<long> Interrupted()
        {
            yield return 0;
            stop.Cancel();
            yield return 40;
            throw new Exception("Timestamp scan continued after cancellation");
        }
        try
        {
            FrameTimebase.CollectRetrieverPts(Interrupted(), 0, stop.Token);
            throw new Exception("Cancelled scan returned a partial index");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Console.WriteLine("PASS retriever long timeline, bounded index, early EOF, read errors and cancellation");
    }

    public static void Run(Action<bool,string> check)
    {
        RetrieverTimeline(check);
        foreach (var codec in new[] { "c2.android.aac.encoder", "OMX.google.aac.encoder", "c2.mtk.aac.encoder" })
        {
            string line = $"AAC {AudioPolicy.SafeCodecLabel(codec)} · 输入 48000 帧，延迟 2048 帧，收尾 2176 帧";
            check(LogPrivacy.IsSafe(line) && !LogPrivacy.IsSafe("AAC " + codec), "AAC log label passes unmodified privacy rules");
        }
        foreach (var mime in new[] { "audio/raw", "AUDIO/PCM", "audio/x-pcm" })
        {
            check(AudioPolicy.IsRawPcmMime(mime) &&
                  !AudioPolicy.CanDecodeRawPcmFallback(mime, null, null, null, true) &&
                  !AudioPolicy.CanDecodeRawPcmFallback(mime, 16, 2, 0, true) &&
                  AudioPolicy.CanDecodeRawPcmFallback(mime, 16, 2, 0, false) &&
                  !AudioPolicy.CanDecodeRawPcmFallback(mime, 24, 2, 0, false) &&
                  !AudioPolicy.CanDecodeRawPcmFallback(mime, 16, 4, 0, false) &&
                  !AudioPolicy.CanDecodeRawPcmFallback(mime, 16, 2, 1, false),
                  "Unconfirmed raw track must not be guessed from ISO extractor: " + mime);
        }
        check(!AudioPolicy.IsRawPcmMime(null) && AudioPolicy.CanDecodeRawPcmFallback(AudioPolicy.Aac, null, null, null, true),
              "Compressed audio unaffected");
        check(AudioPolicy.CopyPacketTime(1000000, 2000000, null, out _) == -1000000 &&
              !AudioPolicy.CanWritePreroll(-1000000, 48000, true) &&
              AudioPolicy.CopyPacketTime(42667, 50000, null, out _) == -7333 &&
              AudioPolicy.CanWritePreroll(-7333, 48000, true) &&
              !AudioPolicy.CanWritePreroll(-7333, 48000, false) &&
              AudioPolicy.CopyPacketTime(49999, 50000, -1, out _) == null &&
              AudioPolicy.CopyPacketTime(64000, 50000, -7333, out _) == 14000 &&
              AudioPolicy.CopyPacketTime(64000, 50000, 14000, out bool fixedPts) == 14001 && fixedPts,
              "AAC keeps one origin, accepts bounded preroll and never promotes it to zero");
        foreach (int channels in new[] {5, 6, 7, 8})
        {
            (short left, short right) Mix(int position, int[]? labels = null)
            {
                byte[] data = new byte[channels * 2];
                for (int i = 0; i < channels; ++i)
                    if (position == i || position < 0)
                        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2 * i), short.MaxValue);
                AudioPolicy.Downmix(data, 1, channels, 2, labels);
                return (BinaryPrimitives.ReadInt16LittleEndian(data), BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(2)));
            }
            int ls = channels == 5 ? 3 : 4;
            check(Mix(ls) is (> 0, 0) && Mix(ls + 1) is (0, > 0) && Mix(-1) is (>= 32766, >= 32766),
                  $"Surround placement and full-scale stereo gain for {channels} channels");
            if (channels >= 6)
            {
                var fourth = Mix(3);
                check(fourth.left > 0 && fourth.left == fourth.right && fourth.left < Mix(2).left,
                      $"Unknown {channels}-channel layout retains a quieter fourth channel on both sides");
                int[] layout = channels switch
                {
                    6 => [1, 2, 3, 4, 5, 6],
                    7 => [1, 2, 3, 4, 5, 6, 9],
                    _ => [1, 2, 3, 4, 5, 6, 33, 34]
                };
                check(Mix(3, layout) == (0, 0), $"Declared LFE excluded for {channels} channels");
            }
            if (channels == 7) check(Mix(6).left > 0 && Mix(6).left == Mix(6).right,
                  "6.1 rear centre split equally");
        }
        Console.WriteLine("PASS AAC diagnostics, raw PCM layout safeguards and 5–8 channel routing");
        // 96 kHz, odd-length chunks, low tone left, ultrasonic tone right.
        // A naïve 2:1 drop would turn 36 kHz into a loud 12 kHz whistle.
        var filtered = new List<short>();
        var filter = new MovPcmTrack.HalfRatePcm(2, 48000, 12700, (b, n, pts) =>
        {
            check(pts == 12700 + filtered.Count * 500000L / 48000, "Resampling moved the audio timeline");
            for (int i = 0; i < 2 * n; i++)
                filtered.Add(BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(i * 2)));
        });
        int frames = 0;
        foreach (int size in new[] { 1, 17, 4077, 8, 4096, 1024 })
        {
            var input = new byte[size * 4];
            for (int i = 0; i < size; i++, frames++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(i * 4), Tone(1000, frames));
                BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(i * 4 + 2), Tone(36000, frames));
            }
            filter.Push(input, size);
        }
        filter.Finish();
        check(filtered.Count == 2 * ((frames + 1) / 2), "Lost partial PCM block");
        check(Enumerable.Range(16, filtered.Count / 2 - 32).All(i =>
            Math.Abs(filtered[2 * i] - Tone(1000, 2 * i)) < 5 && Math.Abs((int)filtered[2 * i + 1]) < 5),
            "High-rate resampling introduced aliasing or an audible discontinuity");
        static short Tone(int hz, int i) => (short)Math.Round(20000 * Math.Sin(2 * Math.PI * hz * i / 96000));

        string file = Path.GetTempFileName();
        try
        {
            MovPcmTrack? Open(byte[] data, int? id = 12)
            {
                File.WriteAllBytes(file, data);
                return MovPcmTrack.Find(file, id, default);
            }
            var full = new short[] { 0x1234, -32768, 32767, -1 };
            void Verify(byte[] data, short[] expected, long start = 0)
            {
                var track = Open(data, null)!;
                check(track.Rate == 48000 && track.Channels == 2, "PCM rate and channels");
                var result = new List<short>();
                track.Decode((b, n, pts) =>
                {
                    check(pts == start + (long)result.Count * 500000 / 48000, "PCM sample time");
                    for (int i = 0; i < 2 * n; i++)
                        result.Add(BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(2 * i)));
                }, default);
                check(result.SequenceEqual(expected), "Wrong PCM values for " + track.Description);
            }
            var little = new byte[]{0x34,0x12,0,128,255,127,255,255};
            File.WriteAllBytes(file, Movie("mp4a", little));
            check(MovPcmTrack.Find(file, null, default, out bool container, out bool hasAudio) == null &&
                container && hasAudio, "An unrecognized sound track is not a silent movie");
            File.WriteAllBytes(file, Box("moov", Box("trak", Box("mdia", Box("hdlr", U32(0, 0, 0x76696465))))));
            check(MovPcmTrack.Find(file, null, default, out container, out hasAudio) == null &&
                container && !hasAudio, "A video-only movie remains eligible");
            foreach (int other in new[] {-1, 1})
            {
                var mixedMovie = LinearMovie(little, 48000, 2, other: other);
                try { Open(mixedMovie, null); throw new Exception("Ambiguous audio silently accepted"); }
                catch (IOException e) { check(e.Message.Contains("音轨"), "Report ambiguous audio"); }
                check(Open(mixedMovie, 12)?.Channels == 2 && Open(mixedMovie, 13) == null, "Honor the selected track ID");
            }
            foreach (int hz in new[] { 48000, 64000, 88200, 96000 })
            {
                byte[] raw = new byte[10001 * 4];
                for (int i = 0; i < raw.Length; i++) raw[i] = (byte)((i * 17 + i / 37) & 255);
                var track = Open(LinearMovie(raw, hz, 2))!;
                int rate = hz == 48000 ? hz : hz / 2;
                check(track.AacRate == rate, "MOV AAC target rate");
                var all = new List<byte>();
                track.DecodeForAac((b, n, _) => all.AddRange(b[..(4 * n)]), default);
                check(all.Count == 4 * (hz == 48000 ? 10001 : 5001), "Complete odd PCM tail");
                const long start = 24013, duration = 34311;
                int first = (int)((start * rate + 999999) / 1000000);
                int limit = (int)(((start + duration) * rate + 999999) / 1000000);
                var window = new List<byte>();
                track.DecodeForAac((b, n, pts) =>
                {
                    check(pts == (first + window.Count / 4) * 1000000L / rate, "PCM window PTS drift");
                    window.AddRange(b[..(4 * n)]);
                }, default, start, duration);
                check(window.SequenceEqual(all.Skip(first * 4).Take((limit - first) * 4)),
                    "Bounded decode must match a full decode including filter edges");
                track.DecodeForAac((_, _, _) => throw new Exception("Audio moved into a disjoint window"),
                    default, 2000000, 1000000);
            }
            int[] explicitOrder = [1, 2, 5, 3, 6, 4];
            var descriptions = Box("chan", U32(0, 0, 0, 6),
                Join(explicitOrder.Select(x => U32((uint)x, 0, 0, 0, 0)).ToArray()));
            var surround = new byte[24];
            BinaryPrimitives.WriteInt16LittleEndian(surround.AsSpan(6), 20000);
            BinaryPrimitives.WriteInt16LittleEndian(surround.AsSpan(22), 20000);
            var multichannel = Open(LinearMovie(surround, 48000, 6, descriptions))!;
            check(multichannel.ChannelLabels!.SequenceEqual(explicitOrder), "MOV explicit speaker order");
            multichannel.Decode((b, n, _) =>
            {
                AudioPolicy.Downmix(b, n, 6, 2, multichannel.ChannelLabels);
                short left = BinaryPrimitives.ReadInt16LittleEndian(b);
                check(n == 2 && left > 0 && left == BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(2)) &&
                    BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4)) == 0, "Centre retained and LFE removed");
            }, default);
            check(Open(LinearMovie(surround, 48000, 6, Box("chan", U32(0, (124u << 16) | 6, 0, 0))))!
                .ChannelLabels!.SequenceEqual(new[] {3, 1, 2, 5, 6, 4}), "MOV MPEG 5.1 D order");
            check(Open(LinearMovie(surround, 48000, 6, Box("chan", U32(0, 0x10000, 0x3f, 0))))!
                .ChannelLabels!.SequenceEqual(new[] {1, 2, 3, 4, 5, 6}), "MOV channel bitmap");
            check(AudioPolicy.AndroidChannelLabels(0x3c, 4)!.SequenceEqual(new[] {1, 2, 3, 4}) &&
                AudioPolicy.AndroidChannelLabels(0x3c, 6) == null, "Android 3.1 channel mask and count");
            check(AudioPolicy.PartialEncodedPacket(128000, 128125, 8000) &&
                AudioPolicy.PartialEncodedPacket(0, 21, 48000) &&
                !AudioPolicy.PartialEncodedPacket(0, 128000, 8000) &&
                !AudioPolicy.PartialEncodedPacket(-1, 128, 8000), "Exact sub-millisecond encoded tails only");
            Verify(Movie("sowt", little, true), full);
            Verify(Movie("twos", U32(0x12348000,0x7fffffff), wide:true), full);
            Verify(Movie("raw ", [0,128,129,255]), [-32768,0,256,32512]);
            Verify(Movie("sowt", [0,128,129,255], true), [0,-32768,-32512,-256]);
            Verify(Movie("in24", [0x12,0x34,17,128,0,13,127,255,3,255,255,1]), full);
            var extended = new byte[]{19,0x34,0x12,17,0,128,0,255,127,44,255,255};
            Verify(Movie("in24", extended, true, true), full);
            Verify(Movie("lpcm", extended), full);
            Verify(Movie("ipcm", extended, true), full);
            Verify(Movie("ipcm", U32(0x12348000,0x7fffffff)), full);
            Verify(Movie("fpcm", U32(0x3f000000,0xbf800000,0x7fc00000,0x40000000)), [16384,-32768,0,32767]);
            Verify(Movie("in32", U32(0x12340000,0x80000000,0x7fffffff,0xffffffff)), full);
            Verify(Movie("fl32", U32(0x3f000000,0xbf800000,0x7fc00000,0x40000000)), [16384,-32768,0,32767]);
            Verify(Movie("sowt", little, true, edit:true), [32767,-1], 10000);
            check(Open(Movie("mp4a", little)) == null && Open(Movie("sowt",little,true), 13) == null,
                "Do not replace other audio tracks");
            check(MovPcmTrack.Find(file, 13, default, out bool iso) == null && iso &&
                  !AudioPolicy.CanDecodeRawPcmFallback("audio/raw", 16, 2, 0, iso),
                  "Track mismatch must retain ISO identity and reject extractor's default 16-bit claim");
            File.WriteAllBytes(file, "RIFF0000WAVE"u8.ToArray());
            check(MovPcmTrack.Find(file, null, default, out iso) == null && !iso, "Non-ISO input remains eligible");
            var overflow = Movie("lpcm", extended);
            int desc = overflow.AsSpan().IndexOf("lpcm"u8);
            BinaryPrimitives.WriteUInt32BigEndian(overflow.AsSpan(desc + 4 + 28 + 12), uint.MaxValue);
            try { Open(overflow); throw new Exception("Out-of-range channel count accepted"); }
            catch (IOException e) { check(e.Message.Contains("PCM"), "MOV layout overflow is actionable"); }
            foreach (var bad in new[] {Movie("sowt", little, true, offset:4),
                         Movie("sowt", little, true, offset:99999), Movie("in24",extended,badSize:4),
                         Movie("sowt", little, true, duplicate:true), Movie("fpcm", extended)})
            {
                bool rejected = false;
                try { Open(bad)!.Decode((_,_,_) => { }, default); }
                catch (IOException) { rejected = true; }
                check(rejected,"Untrusted PCM offsets or layout accepted");
            }
            var cancelled = Open(Movie("sowt", little, true))!;
            try
            {
                cancelled.Decode((_,_,_) => throw new Exception("PCM supplied after cancel"), new CancellationToken(true));
                throw new Exception("Missing PCM cancellation");
            }
            catch (OperationCanceledException) { }
            check(AudioPolicy.DelayFrames(AudioPolicy.SoftwareAac, null) == 2048 &&
                  AudioPolicy.DelayFrames(AudioPolicy.SoftwareAac, 0) == 0 &&
                  AudioPolicy.DelayFrames("vendor", null) == 0 &&
                  AudioPolicy.DelayFrames("vendor", 1024) == 1024 &&
                  AudioPolicy.DelayFrames("vendor", 20000) == 0, "AAC delay belongs to the selected encoder");
            foreach (int rate in new[] { 8000, 16000, 44100, 48000, 96000 })
            {
                check(AudioPolicy.CanWritePreroll(AudioPolicy.AacTime(-2048, rate), rate, true) &&
                      !AudioPolicy.CanWritePreroll(-1, rate, false) &&
                      !AudioPolicy.CanWritePreroll(-2000000, rate, true), "AAC preroll bounds");
                foreach (long n in new long[] { 1, 1023, 1024, 1025, rate, 1234567890 })
                {
                    int pad = AudioPolicy.FlushFrames(n, 2048);
                    check(pad >= 2048 && pad < 3072 && (n + pad) % 1024 == 0, "AAC incomplete final access unit");
                    long frame = n + pad - 2048;
                    check(AudioPolicy.AacTime(frame - 1024, rate) < AudioPolicy.AacTime(n, rate) &&
                          AudioPolicy.AacTime(n, rate) <= AudioPolicy.AacTime(frame, rate), "AAC tail truncation");
                }
            }
            check(AudioPolicy.FlushFrames(0,2048)==0 && AudioPolicy.FlushFrames(48000,2048)==2176 &&
                  AudioPolicy.AacTime(-2048,48000)==-42667, "AAC one-second boundary");
            Console.WriteLine("PASS MOV/ISO PCM sample conversion, byte order, chunk offsets, edit list, selection, AAC priming, tail and cancellation");
        }
        finally { File.Delete(file); }
    }
}
