using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ALHProMobile.Services;

// QuickTime PCM is already decoded. Some Android extractors omit its audio MIME,
// or report 16-bit samples for other widths. Read the declared layout and the
// original interleaved bytes together: an extractor may already have swapped twos.
internal sealed class MovPcmTrack
{
    readonly record struct Box(string Type, long Start, long End)
    {
        public long Length => End - Start;
    }

    readonly string path;
    readonly Box offsets, mapping;
    readonly List<Box> media;
    readonly int bytes;
    readonly bool big, floating, unsigned8;
    readonly long delayUs, firstFrame, endFrame;
    internal int Rate { get; }
    // Android's AAC encoder may silently substitute 44100 for high rates.
    // Choose the same rate for the muxer, PCM samples and encoder.
    internal int AacRate => Rate is 64000 or 88200 or 96000 ? Rate / 2 : Rate;
    internal int Channels { get; }
    internal int[]? ChannelLabels { get; }
    internal string Description => $"MOV PCM {bytes * 8} 位" +
        (bytes == 1 ? (unsigned8 ? "无符号" : "有符号") : (floating ? "浮点" : "") + (big ? " BE" : " LE"));

    static IOException Invalid() => new("无法确认 MOV 的 PCM 音轨布局或时间轴，请先将原片音频转为 AAC。");
    static int U16(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadUInt16BigEndian(p);
    static uint U32(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadUInt32BigEndian(p);
    static long I64(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadInt64BigEndian(p);

    static byte[] Read(FileStream f, Box box, int size, int offset = 0)
    {
        if (box.Length - offset < size) throw Invalid();
        var data = new byte[size];
        f.Position = box.Start + offset;
        f.ReadExactly(data);
        return data;
    }

    static IEnumerable<Box> Children(FileStream f, Box parent, int skip = 0)
    {
        long pos = parent.Start + skip;
        var header = new byte[8];
        int count = 0;
        while (parent.End - pos >= 8)
        {
            if (++count > 8192) throw Invalid();
            f.Position = pos;
            f.ReadExactly(header);
            long size = U32(header);
            string type = Encoding.ASCII.GetString(header, 4, 4);
            if (size == 1)
            {
                if (parent.End - pos < 16) throw Invalid();
                f.ReadExactly(header);
                size = I64(header);
            }
            else if (size == 0) size = parent.End - pos;
            if (size < f.Position - pos || size > parent.End - pos) throw Invalid();
            yield return new Box(type, f.Position, pos + size);
            pos += size;
        }
    }

    static Box Child(FileStream f, Box parent, string type)
    {
        foreach (var box in Children(f, parent)) if (box.Type == type) return box;
        return default;
    }

    // File names are unreliable: the Android picker stages even MOVs as .mp4.
    // Only invoked for raw/unidentified audio. Never substitute another track
    // for an explicitly selected one or guess between multiple audio tracks.
    internal static MovPcmTrack? Find(string path, int? trackId, CancellationToken token)
        => Find(path, trackId, token, out _);

    internal static MovPcmTrack? Find(string path, int? trackId, CancellationToken token, out bool isIso)
        => Find(path, trackId, token, out isIso, out _);

    internal static MovPcmTrack? Find(string path, int? trackId, CancellationToken token, out bool isIso, out bool hasAudio)
    {
        token.ThrowIfCancellationRequested();
        isIso = false;
        hasAudio = false;
        using var f = File.OpenRead(path);
        if (f.Length < 8) return null;
        var root = new Box("", 0, f.Length);
        string first = Encoding.ASCII.GetString(Read(f, root, 4, 4));
        if (first is not ("ftyp" or "wide" or "mdat" or "moov" or "free" or "skip" or "uuid" or "moof" or "styp" or "sidx")) return null;
        isIso = true;
        Box movie = default, selected = default, table = default, entry = default;
        var media = new List<Box>();
        bool recognized = false;
        try
        {
            foreach (var box in Children(f, root))
            {
                token.ThrowIfCancellationRequested();
                if (box.Type == "moov") movie = box;
                if (box.Type == "mdat") media.Add(box);
            }
            if (movie.Length == 0) return null;
            foreach (var track in Children(f, movie))
            {
                if (track.Type != "trak") continue;
                token.ThrowIfCancellationRequested();
                var mdia = Child(f, track, "mdia");
                var handler = Child(f, mdia, "hdlr");
                if (handler.Length < 12 || U32(Read(f, handler, 4, 8)) != 0x736F756E) continue; // soun
                hasAudio = true;
                if (trackId.HasValue)
                {
                    var tkhd = Child(f, track, "tkhd");
                    int idAt = Read(f, tkhd, 1)[0] == 1 ? 20 : 12;
                    if (U32(Read(f, tkhd, 4, idAt)) != trackId.Value) continue;
                }
                if (selected.Length != 0) throw new IOException("无法确定要保留的音轨，请先选择一条音轨转为 AAC。");
                selected = track;
                table = Child(f, Child(f, mdia, "minf"), "stbl");
                var stsd = Child(f, table, "stsd");
                if (stsd.Length < 8) return null;
                foreach (var desc in Children(f, stsd, 8))
                {
                    if (desc.Type is not ("twos" or "sowt" or "raw " or "in24" or "in32" or "fl32" or "fl64" or "lpcm" or "ipcm" or "fpcm")) continue;
                    recognized = true;
                    if (U32(Read(f, stsd, 4, 4)) != 1 || entry.Length != 0) throw Invalid();
                    entry = desc;
                }
            }
            if (!recognized) return null;
            return new MovPcmTrack(f, path, movie, selected, table, entry, media);
        }
        catch (OverflowException) { throw Invalid(); }
        catch (IOException) when (!hasAudio) { return null; }
    }

    static int[]? ReadChannelLabels(FileStream f, Box entry, int version, int channels)
    {
        foreach (var atom in Children(f, entry, version switch { 2 => 64, 1 => 44, _ => 28 }))
        {
            Box chan = atom.Type == "wave" ? Child(f, atom, "chan") : atom;
            if (chan.Type != "chan") continue;
            var header = Read(f, chan, 16);
            uint tag = U32(header.AsSpan(4));
            if (tag == 0) // UseChannelDescriptions, one 20-byte record per input channel.
            {
                if (U32(header.AsSpan(12)) == 0) return null;
                if (U32(header.AsSpan(12)) != channels) throw Invalid();
                var data = Read(f, chan, 20 * channels, 16);
                var labels = new int[channels];
                for (int i = 0; i < channels; i++)
                    labels[i] = unchecked((int)U32(data.AsSpan(20 * i)));
                return labels;
            }
            if (tag == 0x10000) // UseChannelBitmap
                return AudioPolicy.ChannelBitmap(U32(header.AsSpan(8)), channels) ?? throw Invalid();

            // MPEG A/B/C/D layouts differ by the position of centre and LFE.
            // Preserve unrecognized tagged channels rather than discarding #4.
            int[] labelsByTag = (tag >> 16) switch
            {
                108 => [1, 2, 5, 6],
                113 => [1, 2, 3], 114 => [3, 1, 2],
                115 => [1, 2, 3, 9], 116 => [3, 1, 2, 9],
                117 => [1, 2, 3, 5, 6], 118 => [1, 2, 5, 6, 3],
                119 => [1, 3, 2, 5, 6], 120 => [3, 1, 2, 5, 6],
                121 => [1, 2, 3, 4, 5, 6], 122 => [1, 2, 5, 6, 3, 4],
                123 => [1, 3, 2, 5, 6, 4], 124 => [3, 1, 2, 5, 6, 4],
                125 => [1, 2, 3, 4, 5, 6, 9],
                126 => [1, 2, 3, 4, 5, 6, 7, 8],
                127 => [3, 7, 8, 1, 2, 5, 6, 4],
                128 => [1, 2, 3, 4, 5, 6, 33, 34],
                _ => new int[channels]
            };
            if (labelsByTag.Length != channels) throw Invalid();
            if (labelsByTag[0] == 0) { labelsByTag[0] = 1; labelsByTag[1] = 2; }
            return labelsByTag;
        }
        return null;
    }

    MovPcmTrack(FileStream f, string path, Box movie, Box track, Box table, Box entry, List<Box> media)
    {
        this.path = path;
        this.media = media;
        var desc = Read(f, entry, 28);
        int version = U16(desc.AsSpan(8));
        if (U16(desc.AsSpan(6)) != 1) throw Invalid();
        if (entry.Type is "ipcm" or "fpcm")
        {
            // The legacy sample-size field can say 16 even for float32 or int24.
            // ISO PCM specifies the actual width and byte order in pcmC.
            if (version != 0) throw Invalid();
            Rate = U16(desc.AsSpan(24));
            Channels = U16(desc.AsSpan(16));
            var config = Read(f, Child(f, entry with { Start = entry.Start + 28 }, "pcmC"), 6);
            if (U32(config) != 0 || config[4] > 1) throw Invalid();
            floating = entry.Type == "fpcm";
            big = config[4] == 0;
            if (floating ? config[5] is not (32 or 64) : config[5] is not (16 or 24 or 32)) throw Invalid();
            bytes = config[5] / 8;
        }
        else if (version == 2 && entry.Type == "lpcm")
        {
            var v2 = Read(f, entry, 36, 28);
            double hz = BitConverter.Int64BitsToDouble(I64(v2.AsSpan(4)));
            if (!(hz >= 1 && hz <= 96000 && hz == Math.Truncate(hz))) throw Invalid();
            Rate = (int)hz;
            Channels = checked((int)U32(v2.AsSpan(12)));
            int bits = checked((int)U32(v2.AsSpan(20)));
            uint flags = U32(v2.AsSpan(24));
            floating = (flags & 1) != 0;
            big = (flags & 2) != 0;
            bytes = bits / 8;
            if ((flags & 32) != 0 || (floating ? bits is not (32 or 64) : (flags & 4) == 0 || bits is not (16 or 24 or 32)) ||
                U32(v2.AsSpan(32)) != 1 || U32(v2.AsSpan(28)) != checked(bytes * Channels)) throw Invalid();
        }
        else
        {
            if (version > 1 || entry.Type == "lpcm") throw Invalid();
            Rate = U16(desc.AsSpan(24));
            Channels = U16(desc.AsSpan(16));
            floating = entry.Type is "fl32" or "fl64";
            big = entry.Type != "sowt";
            int bits = entry.Type switch
            {
                "in24" => 24, "fl32" or "in32" => 32, "fl64" => 64,
                _ => U16(desc.AsSpan(18))
            };
            // QuickTime raw is unsigned, while sowt/twos use signed samples
            // even at 8 bits. Treating them alike creates a full-scale jump at zero.
            unsigned8 = entry.Type == "raw ";
            if (unsigned8 ? bits != 8 : bits is not (8 or 16 or 24 or 32 or 64)) throw Invalid();
            bytes = bits / 8;
            if (bytes == 8 && !floating) throw Invalid();
            foreach (var atom in Children(f, entry, version == 1 ? 44 : 28))
            {
                var endian = atom.Type == "wave" ? Child(f, atom, "enda") : atom;
                if (endian.Type == "enda") big = U16(Read(f, endian, 2)) switch { 0 => true, 1 => false, _ => throw Invalid() };
            }
        }
        if (Channels is < 1 or > 32 || Rate <= 0 || media.Count == 0) throw Invalid();
        if (Channels > 2) ChannelLabels = ReadChannelLabels(f, entry, version, Channels);
        var stsz = Read(f, Child(f, table, "stsz"), 12);
        uint samples = U32(stsz.AsSpan(8));
        if (U32(stsz.AsSpan(4)) != Channels * bytes || samples == 0) throw Invalid();
        var times = Read(f, Child(f, table, "stts"), 16);
        var mdhd = Child(f, Child(f, track, "mdia"), "mdhd");
        uint scale = TimeScale(f, mdhd);
        uint delta = U32(times.AsSpan(12));
        if (U32(times.AsSpan(4)) != 1 || U32(times.AsSpan(8)) != samples || (long)Rate * delta != scale) throw Invalid();
        endFrame = samples;
        var edits = Child(f, Child(f, track, "edts"), "elst");
        if (edits.Length > 0)
        {
            var header = Read(f, edits, 8);
            long movieScale = TimeScale(f, Child(f, movie, "mvhd"));
            uint count = U32(header.AsSpan(4));
            if (count is < 1 or > 2 || header[0] > 1) throw Invalid();
            bool wide = header[0] == 1;
            int width = wide ? 20 : 12;
            for (int i = 0; i < count; i++)
            {
                var e = Read(f, edits, width, 8 + i * width);
                long duration = wide ? I64(e) : U32(e);
                long start = wide ? I64(e.AsSpan(8)) : BinaryPrimitives.ReadInt32BigEndian(e.AsSpan(4));
                if (duration < 0 || U32(e.AsSpan(width - 4)) != 65536) throw Invalid();
                if (i == 0 && start == -1 && count == 2)
                    delayUs = checked(duration * 1000000) / movieScale;
                else
                {
                    if (i != count - 1 || start < 0 || start % delta != 0) throw Invalid();
                    firstFrame = start / delta;
                    if (duration > 0)
                        endFrame = Math.Min(samples, checked(firstFrame + (duration * Rate + movieScale - 1) / movieScale));
                }
            }
        }
        if (firstFrame >= endFrame) throw Invalid();
        mapping = Child(f, table, "stsc");
        offsets = Child(f, table, "stco");
        if (offsets.Length == 0) offsets = Child(f, table, "co64");
    }

    static uint TimeScale(FileStream f, Box header)
    {
        uint scale = U32(Read(f, header, 4, Read(f, header, 1)[0] == 1 ? 20 : 12));
        return scale > 0 ? scale : throw Invalid();
    }

    // No whole-track allocation. Bound the index and only read from mdat ranges.
    static byte[] Table(FileStream f, Box box, int stride)
    {
        long count = U32(Read(f, box, 4, 4));
        if (count is < 1 or > 1000000 || count * stride > box.Length - 8) throw Invalid();
        return Read(f, box, (int)count * stride, 8);
    }

    static long SampleTime(long startUs, long frame, int rate)
    {
        try { return checked(startUs + frame * 1000000L / rate); }
        catch (OverflowException) { throw Invalid(); }
    }

    internal void DecodeForAac(Action<byte[], int, long> emit, CancellationToken token,
        long startUs = 0, long durationUs = long.MaxValue)
    {
        token.ThrowIfCancellationRequested();
        if (durationUs <= 0) return;
        long limit = startUs > long.MaxValue - durationUs ? long.MaxValue : startUs + durationUs;
        if (limit <= delayUs) return;
        // Only decode the visible interval. Align the filter to the same even
        // source frames as a full decode, retaining its context on both sides.
        long frames = endFrame - firstFrame;
        long At(long us)
        {
            if (us <= delayUs) return 0;
            long relative = us - delayUs;
            if (relative > frames * 1000000L / Rate) return frames;
            return (relative * Rate + 999999) / 1000000;
        }
        long begin = At(startUs), end = At(limit);
        if (begin >= end) return;
        if (AacRate == Rate) { DecodeRange(emit, token, begin, end); return; }
        long contextStart = Math.Max(0, begin - HalfRatePcm.Radius) & ~1L;
        var filter = new HalfRatePcm(Channels, AacRate, delayUs, emit, contextStart, begin, end);
        DecodeRange((buf, n, _) => filter.Push(buf, n), token, contextStart, Math.Min(frames, end + HalfRatePcm.Radius));
        token.ThrowIfCancellationRequested();
        filter.Finish();
    }

    // Symmetric 63-tap Blackman-windowed half-band filter. Keep the 31-frame
    // lookahead across chunk boundaries and compensate it in the output PTS.
    // Dropping every other input frame without filtering folds ultrasound into audio.
    internal sealed class HalfRatePcm(int channels, int rate, long startUs, Action<byte[], int, long> emit,
        long sourceOffset = 0, long begin = 0, long end = long.MaxValue)
    {
        internal const int Radius = 31;
        static readonly double[] weights = Weights();
        readonly short[] history = new short[64 * channels];
        readonly byte[] output = new byte[2048 * channels * 2];
        long inputFrames, outputFrames;
        int used;

        static double[] Weights()
        {
            var w = new double[Radius + 1];
            w[0] = .5;
            double sum = w[0];
            // Non-centre even taps are zero.
            for (int i = 1; i <= Radius; i += 2)
            {
                double a = Math.PI * i / Radius;
                w[i] = Math.Sin(Math.PI * i / 2) / (Math.PI * i)
                       * (.42 + .5 * Math.Cos(a) + .08 * Math.Cos(2 * a));
                sum += 2 * w[i];
            }
            for (int i = 0; i < w.Length; i++) w[i] /= sum;
            return w;
        }

        internal void Push(byte[] data, int frames)
        {
            var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(data.AsSpan());
            for (int i = 0; i < frames; i++)
            {
                int pos = (int)(inputFrames & 63);
                samples.Slice(i * channels, channels).CopyTo(history.AsSpan(pos * channels, channels));
                long center = inputFrames++ - Radius;
                if (center < 0 || (center & 1) != 0) continue;
                if (sourceOffset + center < begin || sourceOffset + center >= end) continue;
                int mid = (int)(center & 63);
                for (int c = 0; c < channels; c++)
                {
                    double sum = weights[0] * history[mid * channels + c];
                    for (int j = 1; j <= Radius; j += 2)
                        sum += weights[j] * (history[((mid - j) & 63) * channels + c]
                                           + history[((mid + j) & 63) * channels + c]);
                    BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan((used * channels + c) * 2),
                        (short)Math.Clamp(Math.Round(sum), short.MinValue, short.MaxValue));
                }
                if (++used == 2048) Flush();
            }
        }

        void Flush()
        {
            if (used == 0) return;
            emit(output, used, SampleTime(startUs, (begin + 1) / 2 + outputFrames, rate));
            outputFrames += used;
            used = 0;
        }

        internal void Finish()
        {
            Push(new byte[Radius * channels * 2], Radius);
            Flush();
        }
    }

    internal void Decode(Action<byte[], int, long> emit, CancellationToken token) =>
        DecodeRange(emit, token, 0, endFrame - firstFrame);

    void DecodeRange(Action<byte[], int, long> emit, CancellationToken token, long beginOffset, long endOffset)
    {
        long readFrom = firstFrame + beginOffset;
        long readTo = firstFrame + endOffset;
        using var f = File.OpenRead(path);
        int stride = offsets.Type == "co64" ? 8 : 4;
        var chunks = Table(f, offsets, stride);
        var map = Table(f, mapping, 12);
        if (U32(map) != 1) throw Invalid();
        int frameSize = Channels * bytes;
        var raw = new byte[4096 * frameSize];
        var pcm = new byte[4096 * Channels * 2];
        long frame = 0, lastEnd = 0;
        int m = 0, region = 0;
        for (int i = 0; i < chunks.Length / stride; i++)
        {
            token.ThrowIfCancellationRequested();
            if (m + 12 < map.Length && U32(map.AsSpan(m + 12)) == i + 1) m += 12;
            if (U32(map.AsSpan(m + 8)) != 1 ||
                (m + 12 < map.Length && U32(map.AsSpan(m + 12)) <= i + 1)) throw Invalid();
            long count = U32(map.AsSpan(m + 4));
            long pos = stride == 4 ? U32(chunks.AsSpan(i * stride)) : I64(chunks.AsSpan(i * stride));
            while (region < media.Count && pos >= media[region].End) region++;
            if (count == 0 || pos < lastEnd || region >= media.Count || pos < media[region].Start ||
                count * frameSize > media[region].End - pos) throw Invalid();
            lastEnd = pos + count * frameSize;
            long begin = Math.Max(frame, readFrom), end = Math.Min(frame + count, readTo);
            if (begin >= end) { frame += count; continue; }
            f.Position = pos + (begin - frame) * frameSize;
            while (begin < end)
            {
                token.ThrowIfCancellationRequested();
                int n = (int)Math.Min(4096, end - begin);
                f.ReadExactly(raw.AsSpan(0, n * frameSize));
                ToInt16(raw, pcm, n * Channels);
                emit(pcm, n, SampleTime(delayUs, begin - firstFrame, Rate));
                begin += n;
            }
            frame += count;
            if (frame >= readTo) return;
        }
        throw Invalid();
    }

    void ToInt16(byte[] input, byte[] output, int samples)
    {
        if (bytes == 2 && !big) { Buffer.BlockCopy(input, 0, output, 0, samples * 2); return; }
        for (int i = 0; i < samples; i++)
        {
            var src = input.AsSpan(i * bytes, bytes);
            short value;
            if (floating)
            {
                double x = bytes == 4
                    ? BitConverter.Int32BitsToSingle(big ? (int)U32(src) : BinaryPrimitives.ReadInt32LittleEndian(src))
                    : BitConverter.Int64BitsToDouble(big ? I64(src) : BinaryPrimitives.ReadInt64LittleEndian(src));
                value = double.IsFinite(x) ? (short)Math.Clamp(Math.Round(x * 32768), -32768, 32767) : (short)0;
            }
            else if (bytes == 1) value = (short)((unsigned8 ? src[0] - 128 : unchecked((sbyte)src[0])) << 8);
            else value = big ? BinaryPrimitives.ReadInt16BigEndian(src) : BinaryPrimitives.ReadInt16LittleEndian(src[^2..]);
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(2 * i), value);
        }
    }
}
