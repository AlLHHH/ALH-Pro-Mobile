#nullable enable
using System;
using System.Globalization;

namespace ALHProMobile.Services;

internal enum NpuVendor
{
    None = 0,
    QualcommHtp = 1,
    MediaTekApu = 2,
    GoogleTensor = 3,
    SamsungExynos = 4,
    XiaomiXring = 5,
    HuaweiKirin = 6,
    Other = 7
}

internal enum NpuRuntimeKind
{
    None = 0,
    QualcommQnnHtp = 1,
    MediaTekLiteRt = 2,
    GoogleTensorLiteRt = 3,
    AndroidNnapiAccelerator = 4
}

/// <summary>
/// Android 全芯片 NPU（高通 QNN HTP / 联发科天玑 LiteRT / Google Tensor LiteRT / NNAPI 硬件加速器）
/// 调度、静态分块对齐、测速门槛与缓存策略。纯托管无 Android 依赖，直接纳入 InferenceLifecycle 单测。
/// </summary>
internal static class NpuPolicy
{
    internal const string CacheHeader = "ALHNPU2";
    internal const double SpeedupThreshold = 1.05;
    internal const double VideoSpeedupThreshold = 0.98;
    internal const long CrashCooldownSeconds = 7L * 24 * 60 * 60;
    private const long MiB = 1024L * 1024L;

    private static readonly string[] LegacyMediaTek = { "MT6891", "MT6893", "MT6889", "MT6885", "MT6873", "MT6877", "MT6853", "MT6833" };

    // 麒麟设备曾在枚举 NPU 后发生原生崩溃。各系统版本统一按芯片识别，
    // 旧系统没有 SoC 字段时使用硬件和主板标识，不按手机品牌屏蔽。
    internal static bool IsKirinProbeBlocked(string? soc, string? hardware, string? board) =>
        IdentifyVendor(soc ?? "", $"{hardware} {board}") == NpuVendor.HuaweiKirin;

    internal static bool IsMediaTekHardware(string? soc, string? hardware, string? board = null)
    {
        string id = $"{soc} {hardware} {board}".ToUpperInvariant();
        return id.Contains("MEDIATEK") || id.Contains("DIMENSITY") || id.Contains("MTK") ||
               id.Contains("MT6") || id.Contains("MT8");
    }

    internal static bool IsMediaTekLiteRtEligible(int apiLevel, string? soc, string? hardware, string? board = null)
    {
        if (apiLevel > 0 && apiLevel < 33) return false;
        string id = $"{soc} {hardware} {board}".ToUpperInvariant();
        foreach (string legacy in LegacyMediaTek)
        {
            if (id.Contains(legacy, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    internal static bool IsCrashBlocked(long blockedAtUnixSec, string? blockedVersion, long nowUnixSec, string? currentVersion)
    {
        if (blockedAtUnixSec <= 0 || nowUnixSec < blockedAtUnixSec || nowUnixSec - blockedAtUnixSec >= CrashCooldownSeconds)
            return false;
        if (!string.IsNullOrEmpty(blockedVersion) && !string.IsNullOrEmpty(currentVersion) &&
            !string.Equals(blockedVersion, currentVersion, StringComparison.Ordinal))
            return false;
        return true;
    }

    internal static string RuntimeLabel(NpuRuntimeKind kind) => kind switch
    {
        NpuRuntimeKind.QualcommQnnHtp => "QNN HTP FP16",
        NpuRuntimeKind.MediaTekLiteRt => "天玑 LiteRT-NPU FP16",
        NpuRuntimeKind.GoogleTensorLiteRt => "Google Tensor LiteRT-NPU",
        NpuRuntimeKind.AndroidNnapiAccelerator => "NNAPI-NPU FP16",
        _ => "NPU"
    };

    internal static NpuVendor IdentifyVendor(string soc, string hardware)
    {
        string id = ((soc ?? "") + " " + (hardware ?? "")).ToUpperInvariant();
        if (id.Contains("QUALCOMM", StringComparison.Ordinal) ||
            id.Contains("SNAPDRAGON", StringComparison.Ordinal) ||
            id.Contains("QCOM", StringComparison.Ordinal) ||
            id.Contains("QTI", StringComparison.Ordinal) ||
            id.Contains("ADRENO", StringComparison.Ordinal))
        {
            return NpuVendor.QualcommHtp;
        }
        if (id.Contains("GOOGLE TENSOR", StringComparison.Ordinal) ||
            id.Contains("TENSOR G", StringComparison.Ordinal) ||
            id.Contains("GS201", StringComparison.Ordinal) ||
            id.Contains("ZUMA", StringComparison.Ordinal) ||
            id.Contains("LAGUNA", StringComparison.Ordinal) ||
            id.Contains("MALIBU", StringComparison.Ordinal))
        {
            return NpuVendor.GoogleTensor;
        }
        if (id.Contains("EXYNOS", StringComparison.Ordinal) ||
            id.Contains("S5E", StringComparison.Ordinal))
        {
            return NpuVendor.SamsungExynos;
        }
        if (id.Contains("XRING", StringComparison.Ordinal))
        {
            return NpuVendor.XiaomiXring;
        }
        if (id.Contains("KIRIN", StringComparison.Ordinal) ||
            id.Contains("HISI", StringComparison.Ordinal) ||
            id.Contains("麒麟", StringComparison.Ordinal) ||
            id.Contains("海思", StringComparison.Ordinal))
        {
            return NpuVendor.HuaweiKirin;
        }
        string[] parts = id.Split(new[] { ' ', '/', '-', '_', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            // 部分老平台仅报告 Hi36xx（如 Hi3660）。
            if (part.Length == 6 && part.StartsWith("HI36", StringComparison.Ordinal) &&
                char.IsAsciiDigit(part[4]) && char.IsAsciiDigit(part[5]))
            {
                return NpuVendor.HuaweiKirin;
            }
            if (part.Length >= 6 && part.StartsWith("SM", StringComparison.Ordinal) &&
                int.TryParse(part.AsSpan(2, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int chip) &&
                chip is >= 4000 and < 10000)
            {
                return NpuVendor.QualcommHtp;
            }
            if (part.StartsWith("MSM8", StringComparison.Ordinal) || part.StartsWith("SDM", StringComparison.Ordinal))
            {
                return NpuVendor.QualcommHtp;
            }
            if (part.StartsWith("MT6", StringComparison.Ordinal) || part.StartsWith("MT8", StringComparison.Ordinal))
            {
                return NpuVendor.MediaTekApu;
            }
        }
        if (id.Contains("MEDIATEK", StringComparison.Ordinal) ||
            id.Contains("DIMENSITY", StringComparison.Ordinal) ||
            id.Contains("MTK", StringComparison.Ordinal))
        {
            return NpuVendor.MediaTekApu;
        }
        return id.Trim().Length == 0 ? NpuVendor.None : NpuVendor.Other;
    }

    // 调度与冷启动中断恢复必须使用同一份模型列表。
    private static readonly string[] ModelKeys = {
        "general-x4v3", "animevideov3", "lsdir-r3", "cugan-up4x-denoise3x",
        "realesrgan-x4plus", "artcnn-c4f32-ds", "nomosuni-span", "nomosuni-compact"
    };
    internal static ReadOnlySpan<string> SupportedModelKeys => ModelKeys;
    internal static bool IsSupportedModel(string? modelKey) => Array.IndexOf(ModelKeys, modelKey) >= 0;

    /// <summary>
    /// 从静态档 {128, 192, 256, 384} 中选择安全的 NPU 分块尺寸（保证同一作业只命中单个静态编译图）。
    /// 返回值已按 align 对齐 inner 并含 prepad*2 边界。
    /// </summary>
    internal static int SelectTileSide(
        int desiredCap,
        int modelCap,
        bool isPlus,
        bool residual,
        int prepad,
        int align,
        long? availableBytes,
        int videoTileSize = 0)
    {
        int cap = desiredCap > 0 ? desiredCap : 256;
        int requested = InferenceMemoryPolicy.VideoTileSize(videoTileSize);
        if (requested > 0) cap = Math.Min(cap, requested);
        if (modelCap > 0) cap = Math.Min(cap, modelCap);
        if (isPlus) cap = Math.Min(cap, 192);
        else if (residual) cap = Math.Min(cap, 256);
        else if (availableBytes is null || availableBytes < 1024 * MiB) cap = Math.Min(cap, 192);
        else if (availableBytes < 1536 * MiB) cap = Math.Min(cap, 256);
        else cap = Math.Min(cap, 384);

        int[] tiers = { 384, 256, 192, 128 };
        int chosen = 128;
        foreach (int t in tiers)
        {
            if (t <= cap)
            {
                chosen = t;
                break;
            }
        }
        return AlignPaddedSide(chosen, prepad, align);
    }

    internal static int AlignPaddedSide(int desired, int prepad, int align)
    {
        int a = Math.Max(1, align);
        int pad = Math.Max(0, prepad);
        int inner = Math.Max(a, desired - pad * 2);
        int alignedInner = ((inner + a - 1) / a) * a;
        return pad * 2 + alignedInner;
    }

    internal static bool PreferNpu(
        double cpu1,
        double cpu2,
        double npu1,
        double npu2,
        double? gpuAvg,
        double threshold)
    {
        if (!double.IsFinite(threshold) || threshold < 0.90) return false;
        if (!double.IsFinite(cpu1 + cpu2 + npu1 + npu2)) return false;
        if (cpu1 <= 0 || cpu2 <= 0 || npu1 <= 0 || npu2 <= 0) return false;
        double cpuAvg = (cpu1 + cpu2) * 0.5;
        double npuAvg = (npu1 + npu2) * 0.5;
        if (threshold >= 1.0)
        {
            if (npu1 >= cpu1 || npu2 >= cpu2) return false;
        }
        else
        {
            if (npu1 > cpu1 * 1.05 || npu2 > cpu2 * 1.05) return false;
        }
        if (cpuAvg / npuAvg < threshold) return false;
        if (gpuAvg.HasValue && double.IsFinite(gpuAvg.Value) && gpuAvg.Value > 0)
        {
            if (npuAvg >= gpuAvg.Value) return false;
        }
        return true;
    }

    internal static bool RetryFailedProbe(bool useNpu, double npuMs, string? savedAtUtc, DateTime utcNow, bool explicitNpu)
    {
        if (useNpu || npuMs > 0.0) return false;
        if (explicitNpu) return true;
        if (!DateTime.TryParse(savedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime saved))
            return true;
        TimeSpan age = utcNow - saved.ToUniversalTime();
        return age < TimeSpan.Zero || age >= TimeSpan.FromHours(24);
    }

    internal static bool Interrupted(long sinceUnixSec, long nowUnixSec) =>
        sinceUnixSec > 0 && nowUnixSec >= sinceUnixSec && nowUnixSec - sinceUnixSec < CrashCooldownSeconds;

    internal static string DescribeCacheKey(string key) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(key ?? ""));

    internal static bool PrefersNhwc(NpuRuntimeKind kind) =>
        kind is NpuRuntimeKind.MediaTekLiteRt or NpuRuntimeKind.GoogleTensorLiteRt;

    internal static int EncodePerfMode(bool video, int perfGear) =>
        (Math.Clamp(perfGear, 1, 3) << 4) | (video ? 1 : 0);
}
