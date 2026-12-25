using System;

namespace ALHProMobile.Services;

// Total RAM alone is a poor predictor of the time a single Vulkan dispatch
// occupies the graphics queue. Bound the work submitted between cancel points.
internal enum AdrenoClass { Other, Standard, High }

internal sealed class AdrenoTilePolicy
{
    internal static AdrenoClass Identify(string soc, string hardware)
    {
        var id = (soc + " " + hardware).ToUpperInvariant();
        var parts = id.Split(new[] { ' ', '/', '-', '_', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);
        bool found = false;
        bool namedAdreno = id.Contains("ADRENO", StringComparison.Ordinal);
        foreach (var part in parts)
        {
            if (namedAdreno && part is "830" or "840" or "850" or "ADRENO830" or "ADRENO840" or "ADRENO850")
                return AdrenoClass.High;
            if (part.Length >= 6 && part.StartsWith("SM", StringComparison.Ordinal) &&
                int.TryParse(part.AsSpan(2, 4), out int chip) && chip is >= 4000 and < 10000)
                return chip >= 8300 ? AdrenoClass.High : AdrenoClass.Standard;
            if (part is "QTI" or "QCOM" or "QUALCOMM" or "ADRENO" or "SNAPDRAGON" ||
                part.StartsWith("MSM8", StringComparison.Ordinal) || part.StartsWith("SDM", StringComparison.Ordinal))
                found = true;
        }
        return found ? AdrenoClass.Standard : AdrenoClass.Other;
    }

    internal static int Cap(AdrenoClass device, int upper, bool heavy, bool fp32, long? free)
    {
        if (device == AdrenoClass.Other) return upper;
        bool spacious = device == AdrenoClass.High && free >= 2048 * InferenceMemoryPolicy.MiB;
        int cap = heavy ? (spacious ? 384 : 288) : (spacious ? 448 : 352);
        if (fp32 || free == null || free < 1024 * InferenceMemoryPolicy.MiB) cap = Math.Min(cap, 256);
        return Math.Min(upper, cap);
    }

    // Observe completed calls only. Apply changes on the next canvas, never in
    // the middle of a frame where reused and feathered rectangles already exist.
    internal int Limit { get; private set; } = int.MaxValue;
    int slowCalls;
    internal bool Observe(int edge, double milliseconds)
    {
        if (edge <= 192 || edge > Limit || !double.IsFinite(milliseconds) || milliseconds < 1500)
        {
            slowCalls = 0;
            return false;
        }
        if (++slowCalls < 2 && milliseconds < 4000) return false;
        slowCalls = 0;
        Limit = Math.Max(192, (edge * 3 / 4) & ~15);
        return true;
    }

    internal static bool Interrupted(long since, long now) =>
        since > 0 && now >= since && now - since < 24 * 60 * 60;
}
