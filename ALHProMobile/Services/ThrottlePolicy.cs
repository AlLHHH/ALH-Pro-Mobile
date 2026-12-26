using System;

namespace ALHProMobile.Services;

internal static class ThrottlePolicy
{
    // Reserve a short window between long GPU submissions for foreground drawing.
    // Time already spent validating and composing the output counts toward it.
    internal static int PhotoGpuGap(bool visible, int gear, double gpuMs, double sinceReturnMs)
    {
        if (!visible || gear >= 3 || !double.IsFinite(gpuMs) || gpuMs < 250 ||
            !double.IsFinite(sinceReturnMs) || sinceReturnMs < 0 || sinceReturnMs >= 16) return 0;
        return 16 - (int)sinceReturnMs;
    }

    internal static double Remaining(double raw) =>
        double.IsFinite(raw) && raw >= 0 ? 1 - Math.Min(1, raw) : -1;

    internal static double Ratio(bool visible, int gear, double remaining)
    {
        if (gear >= 3) return 0;
        // Relative to measured compute time, not video timestamps.
        double pacing = gear <= 1 ? (visible ? .04 : .30) : 0;
        if (!double.IsFinite(remaining) || remaining < 0) return pacing;
        double heat = remaining switch
        {
            <= .05 => gear <= 1 ? .50 : .35,
            <= .18 => gear <= 1 ? .25 : .15,
            < .30 => gear <= 1 ? .12 : .05,
            _ => 0
        };
        return pacing + (1 - pacing) * heat;
    }

    // On fast devices many individual frames need less than one millisecond
    // of pacing. Carry fractions forward instead of rounding every frame to 0.
    internal static int PacedDelay(bool visible, int gear, double remaining, double averageMs, ref double carry)
    {
        double ratio = Ratio(visible, gear, remaining);
        if (ratio <= 0 || !double.IsFinite(averageMs) || averageMs <= 0)
        {
            carry = 0;
            return 0;
        }
        double ms = averageMs * ratio + carry;
        int limit = remaining is >= 0 and <= .18 ? 500 : gear == 1 && !visible ? 300 : 100;
        int delay = !double.IsFinite(ms) || ms < 2 ? 0 : (int)Math.Min(ms, limit);
        carry = ms > 0 && ms < limit ? ms - delay : 0;
        return delay;
    }

    internal static int Delay(bool visible, int gear, double remaining, double averageMs)
    {
        double carry = 0;
        return PacedDelay(visible, gear, remaining, averageMs, ref carry);
    }
}
