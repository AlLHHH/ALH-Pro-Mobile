using System;

namespace ALHProMobile.Services;

internal static class InterpolationPolicy
{
    internal const int Rife = 0;
    internal const int Alh = 1;

    // An unknown index is not permission to opt in to a different engine.
    internal static int Engine(int value, bool hasAlh = true) =>
        hasAlh && value == Alh ? Alh : Rife;

    // Only an explicit legacy sentinel may inherit the global choice.
    internal static int JobEngine(int value) => value == -1 ? -1 : Engine(value);

    // A flat Y plane is legitimate on fades and on equal-luma colour changes.
    // Check all pixels rather than missing detail between fixed sample points.
    internal static bool ValidLuma(ReadOnlySpan<byte> output, ReadOnlySpan<byte> left,
        ReadOnlySpan<byte> right, float phase)
    {
        if (output.IsEmpty || left.Length != output.Length || right.Length != output.Length)
            return false;
        if (output.IndexOfAnyExcept(output[0]) >= 0) return true;
        float expected = left[0] + Math.Clamp(phase, 0.001f, 0.999f) * (right[0] - left[0]);
        return Math.Abs(output[0] - expected) <= 1 &&
            left.IndexOfAnyExcept(left[0]) < 0 && right.IndexOfAnyExcept(right[0]) < 0;
    }
}
