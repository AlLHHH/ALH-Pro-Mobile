using System;

namespace ALHProMobile.Services;

internal static class ThrottlePolicy
{
    internal static double Remaining(double raw) =>
        double.IsFinite(raw) && raw >= 0 ? 1 - Math.Min(1, raw) : -1;

    internal static double Ratio(bool visible, int gear, double remaining)
    {
        if (gear >= 3) return 0;
        double background = !visible && gear <= 1 ? .10 : 0;
        if (!double.IsFinite(remaining) || remaining < 0) return background;
        double heat = remaining switch
        {
            <= .05 => gear <= 1 ? .50 : .35,
            <= .18 => gear <= 1 ? .25 : .15,
            < .30 => gear <= 1 ? .12 : .05,
            _ => 0
        };
        return Math.Max(background, heat);
    }

    internal static int Delay(bool visible, int gear, double remaining, double averageMs)
    {
        double ms = averageMs * Ratio(visible, gear, remaining);
        return !double.IsFinite(ms) || ms < 2 ? 0 : (int)Math.Min(ms, remaining is >= 0 and <= .18 ? 500 : 100);
    }
}