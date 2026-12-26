#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ALHProMobile.Services;

// 独立于 AdrenoTilePolicy：专门覆盖联发科天玑 Arm Immortalis / Mali GPU 分块上限与全大核拓扑识别。
internal enum MaliClass { Other, Standard, ImmortalisHigh }

internal static class MaliTilePolicy
{
    internal static MaliClass Identify(string soc, string hardware)
    {
        string id = ((soc ?? "") + " " + (hardware ?? "")).ToUpperInvariant();
        string[] parts = id.Split(new[] { ' ', '/', '-', '_', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);

        // 先排除高通骁龙 / Adreno，避免误判。
        if (id.Contains("QUALCOMM", StringComparison.Ordinal) ||
            id.Contains("ADRENO", StringComparison.Ordinal) ||
            id.Contains("SNAPDRAGON", StringComparison.Ordinal) ||
            parts.Any(p => p is "QTI" or "QCOM" ||
                (p.Length >= 6 && p.StartsWith("SM", StringComparison.Ordinal) &&
                 int.TryParse(p.AsSpan(2, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int chip) &&
                 chip is >= 4000 and < 10000)))
        {
            return MaliClass.Other;
        }

        if (id.Contains("G1-ULTRA", StringComparison.Ordinal) ||
            parts.Any(p => p is "MT6989" or "MT6991" or "MT6993" or "IMMORTALIS" or "G720" or "G925" or "G715" ||
                p.StartsWith("MT6989", StringComparison.Ordinal) ||
                p.StartsWith("MT6991", StringComparison.Ordinal) ||
                p.StartsWith("MT6993", StringComparison.Ordinal) ||
                p.Contains("IMMORTALIS", StringComparison.Ordinal)))
        {
            return MaliClass.ImmortalisHigh;
        }

        if (id.Contains("MEDIATEK", StringComparison.Ordinal) ||
            id.Contains("DIMENSITY", StringComparison.Ordinal) ||
            id.Contains("MALI", StringComparison.Ordinal) ||
            parts.Any(p => p is "MTK" ||
                p.StartsWith("MT68", StringComparison.Ordinal) ||
                p.StartsWith("MT69", StringComparison.Ordinal)))
        {
            return MaliClass.Standard;
        }

        return MaliClass.Other;
    }

    internal static int Cap(MaliClass device, int upper, bool heavy, bool fp32, long? free)
    {
        if (device == MaliClass.Other) return upper;
        bool spacious = device == MaliClass.ImmortalisHigh && free >= 2048 * InferenceMemoryPolicy.MiB;
        int cap = heavy ? (spacious ? 448 : 320) : (spacious ? 512 : 384);
        if (fp32 || free == null || free < 1024 * InferenceMemoryPolicy.MiB) cap = Math.Min(cap, 256);
        return Math.Min(upper, cap);
    }

    /// <summary>识别天玑全大核 SoC（9300/9400/9500/8400 系列）。</summary>
    internal static bool IsAllBigCoreSoc(string soc, string hardware)
    {
        string id = ((soc ?? "") + " " + (hardware ?? "")).ToUpperInvariant();
        return id.Contains("MT6989", StringComparison.Ordinal) ||
               id.Contains("MT6991", StringComparison.Ordinal) ||
               id.Contains("MT6993", StringComparison.Ordinal) ||
               id.Contains("MT6899", StringComparison.Ordinal);
    }

    internal static int CountPerformanceCores(IReadOnlyList<long> maxFreqs, string soc = "", string hardware = "")
    {
        List<long> valid = new List<long>();
        if (maxFreqs != null)
        {
            for (int i = 0; i < maxFreqs.Count; i++)
            {
                if (maxFreqs[i] > 0)
                {
                    valid.Add(maxFreqs[i]);
                }
            }
        }
        if (valid.Count < 2)
        {
            return 0;
        }
        long max = valid.Max();
        long min = valid.Min();
        if (min >= max * 0.90)
        {
            return 0;
        }
        // 全核心均 ≥ 2.4 GHz（天玑 9400/9500、骁龙 8 Elite / 8 Elite Gen 5 等无弱小核集群）。
        if (min >= 2_400_000)
        {
            return 0;
        }
        // 天玑 9300（4×2.0G A720）与天玑 8400（全大核 A725）最低频 ≥ 2.0 GHz，全部视为高性能大核。
        if (IsAllBigCoreSoc(soc, hardware) && min >= 2_000_000)
        {
            return 0;
        }
        int count;
        if (min < max * 0.72)
        {
            // 存在明显能效小核档（如 1+3+4、1+3+2+2）：把所有性能核集群纳入大核预算。
            count = valid.Count(f => f >= max * 0.72 && f > min * 1.12);
        }
        else
        {
            // 传统 4+4 等最低频 < 2.2 GHz 且小核占比 <= 50% 时仍按 0.80 识别大核。
            int minCount = valid.Count(f => f == min);
            if (min < 2_200_000 && minCount * 2 <= valid.Count)
            {
                count = valid.Count(f => f >= max * 0.80);
            }
            else
            {
                return 0;
            }
        }
        if (count <= 0 || count >= valid.Count)
        {
            return 0;
        }
        return count;
    }
}
