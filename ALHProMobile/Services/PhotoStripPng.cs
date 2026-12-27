using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace ALHProMobile.Services;

// Opaque BGRA tile rows -> RGB PNG. A single zlib stream spans all IDAT
// chunks. Keep the unpublished file beside the destination for atomic rename.
internal sealed class PhotoStripPng : IDisposable
{
    private readonly string output, pending;
    private readonly int width, height;
    private FileStream? file;
    private ZLibStream? encoder;
    private byte[]? row;
    private int written;
    private bool committed;

    internal PhotoStripPng(string output, int width, int height)
    {
        this.output = output;
        this.width = width;
        this.height = height;
        pending = output + "." + Guid.NewGuid().ToString("N") + ".part";
    }

    internal bool Started => file != null;

    internal static int WindowHeight(int height, int tileHeight, double verticalScale) =>
        Math.Min(height, checked((int)Math.Ceiling(tileHeight * verticalScale) + 1));

    private void Start()
    {
        row = new byte[checked(width * 3 + 1)];
        row[0] = 1; // PNG Sub, left pixel of the same row only.
        file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
        file.Write(new byte[] {137, 80, 78, 71, 13, 10, 26, 10});
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 2;
        Chunk(file, "IHDR"u8, header);
        encoder = new ZLibStream(new ImageData(file), CompressionLevel.Fastest);
    }

    // nextTop is the absolute first row of the next tile, including its
    // margin. Preserve only the overlap, before feathering any following tile.
    internal void WriteRows(Span<byte> canvas, int stride, int nextTop, int paintedBottom, CancellationToken ct)
    {
        int count = nextTop - written;
        if (stride < checked(width * 4) || count <= 0 || paintedBottom < nextTop ||
            paintedBottom > height || (long)(paintedBottom - written) * stride > canvas.Length || committed)
            throw new InvalidDataException("图片分条行范围异常");
        ct.ThrowIfCancellationRequested();
        if (file == null) Start();
        var data = row!;
        for (int y = 0; y < count; y++)
        {
            ct.ThrowIfCancellationRequested();
            var pixels = canvas.Slice(y * stride, width * 4);
            int r = 0, g = 0, b = 0;
            for (int p = 0, k = 1; p < pixels.Length; p += 4)
            {
                data[k++] = unchecked((byte)(pixels[p+2] - r));
                data[k++] = unchecked((byte)(pixels[p+1] - g));
                data[k++] = unchecked((byte)(pixels[p] - b));
                r = pixels[p+2]; g = pixels[p+1]; b = pixels[p];
            }
            encoder!.Write(data);
        }
        canvas.Slice(count * stride, (paintedBottom - nextTop) * stride).CopyTo(canvas);
        written = nextTop;
    }

    internal void Complete(CancellationToken ct)
    {
        if (file == null || written != height || committed) throw new InvalidDataException("图片分条写入不完整");
        ct.ThrowIfCancellationRequested();
        encoder!.Dispose();
        encoder = null;
        Chunk(file, "IEND"u8, default);
        file.Dispose();
        ct.ThrowIfCancellationRequested();
        File.Move(pending, output, overwrite: true);
        committed = true;
    }

    public void Dispose()
    {
        if (file == null || committed) return;
        try { encoder?.Dispose(); }
        finally
        {
            try { file.Dispose(); }
            finally { File.Delete(pending); }
        }
    }

    private static readonly uint[] CrcTable = CreateCrcTable();
    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c >> 1) ^ ((c & 1) != 0 ? 0xedb88320u : 0u);
            table[i] = c;
        }
        return table;
    }

    private static void Chunk(Stream target, ReadOnlySpan<byte> name, ReadOnlySpan<byte> bytes)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, bytes.Length);
        target.Write(word);
        target.Write(name);
        target.Write(bytes);
        uint crc = uint.MaxValue;
        foreach (byte x in name) crc = (crc >> 8) ^ CrcTable[(crc ^ x) & 255];
        foreach (byte x in bytes) crc = (crc >> 8) ^ CrcTable[(crc ^ x) & 255];
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        target.Write(word);
    }

    private sealed class ImageData(Stream target) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes) => Chunk(target, "IDAT"u8, bytes);
        public override void Flush() => target.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
