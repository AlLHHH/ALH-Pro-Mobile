using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

/// <summary>Bounded receipt ledger. Match by timestamp, not delivery order (B frames).</summary>
internal sealed class EncoderContinuity
{
    // Unknown legacy codecs can still be tested at ordinary resolutions.
    // Above 4K require a positive size report or use the bundled encoder.
    internal static bool AllowGeometry(int width, int height, bool? supported) =>
        width >= 2 && height >= 2 && ((width | height) & 1) == 0 &&
        (supported ?? (Math.Max(width, height) <= 4096 && (long)width * height <= 4096L * 2160));

    internal const int ProbeFrames = 8;
    private readonly HashSet<long> pending = new();
    private long lastQueued = -1;
    private int submitted;
    private bool reliable = true;

    internal void Queue(long pts)
    {
        if (!reliable) return;
        if (pts <= lastQueued || pending.Count >= 128)
        {
            reliable = false;
            return;
        }
        pending.Add(pts);
        lastQueued = pts;
        submitted++;
    }

    internal void Receive(long pts)
    {
        if (reliable && !pending.Remove(pts)) reliable = false;
    }

    internal bool Complete(int expected) => reliable && submitted == expected && pending.Count == 0;

    // A count deficit alone does not identify which sample was lost.
    internal bool MissingOnlyFinal(int expected, int written, long finalPts) =>
        reliable && expected > 0 && submitted == expected && written == expected - 1 &&
        pending.Count == 1 && finalPts == lastQueued && pending.Contains(finalPts);

    internal static long ProbePts(int frame, double fps) =>
        FrameTimebase.ToUs(frame / fps);

    internal static bool Compatible(byte[][]? original, byte[][]? replacement)
    {
        if (original == null || replacement == null || original.Length == 0 ||
            original.Length != replacement.Length) return false;
        for (int i = 0; i < original.Length; i++)
            if (original[i].Length == 0 || !original[i].AsSpan().SequenceEqual(replacement[i])) return false;
        return true;
    }
}
