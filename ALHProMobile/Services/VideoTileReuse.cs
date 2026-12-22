#nullable enable
using System;

namespace ALHProMobile.Services;

// One serial renderer owns this cache. It looks ahead by exactly one frame,
// using the decoder's existing pair. Never store an approximate match or a
// feathered rectangle: both can copy old motion into an adjacent changed tile.
internal sealed class VideoTileReuse
{
    private byte[]?[] tiles = Array.Empty<byte[]?>();
    private int layout, bytes, budget;
    internal long Hits { get; private set; }
    internal long Examined { get; private set; }
    internal int Bytes => bytes;
    internal int PeakBytes { get; private set; }

    internal void Clear()
    {
        tiles = Array.Empty<byte[]?>();
        layout = bytes = budget = 0;
    }

    // The source/target, model and backend are immutable within this video job.
    // The dynamic tile edge is the only geometry that can change between frames.
    internal void Begin(int edge, int count, int limit)
    {
        if (count <= 1 || limit <= 0) { Clear(); return; }
        if (edge != layout || count != tiles.Length || limit < bytes)
        {
            Clear();
            tiles = new byte[count][];
            layout = edge;
        }
        budget = limit;
    }

    internal bool Has(int index) => tiles.Length != 0 && tiles[index] != null;

    // Include the entire padded input, including pixels used by convolutions
    // on both sides of a seam. Skip row padding on non-contiguous bitmaps.
    internal static bool SameRegion(ReadOnlySpan<byte> a, int strideA, ReadOnlySpan<byte> b, int strideB,
        int x, int y, int width, int height)
    {
        int size = checked(width * 4);
        int xBytes = checked(x * 4);
        for (int row = y; row < y + height; row++)
            if (!a.Slice(row * strideA + xBytes, size).SequenceEqual(b.Slice(row * strideB + xBytes, size)))
                return false;
        return true;
    }

    // Restore before blending the current neighbours. A hit for consecutive
    // static tiles keeps the same bytes and does not allocate a new buffer.
    internal void Transfer(int index, Span<byte> pixels, int stride, int x, int y,
        int width, int height, bool keep)
    {
        if (tiles.Length == 0) return;
        Examined++;
        var saved = tiles[index];
        int rowBytes = checked(width * 4);
        int size = checked(rowBytes * height);
        int offset = checked(y * stride + x * 4);
        if (saved != null)
        {
            if (saved.Length != size) throw new InvalidOperationException("超分分块尺寸发生变化");
            for (int j = 0; j < height; j++)
                saved.AsSpan(j * rowBytes, rowBytes).CopyTo(pixels.Slice(offset + j * stride, rowBytes));
            Hits++;
            if (!keep)
            {
                tiles[index] = null;
                bytes -= size;
            }
        }
        else if (keep && size <= budget - bytes)
        {
            saved = new byte[size];
            for (int j = 0; j < height; j++)
                pixels.Slice(offset + j * stride, rowBytes).CopyTo(saved.AsSpan(j * rowBytes, rowBytes));
            tiles[index] = saved;
            bytes += size;
            PeakBytes = Math.Max(PeakBytes, bytes);
        }
    }
}
