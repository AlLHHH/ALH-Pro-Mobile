#nullable enable
using System;

namespace ALHProMobile.Services;

/// <summary>
/// 三端（NPU / GPU / CPU）统一探针与自动优选策略。
/// 纯托管无 Android 依赖，直接纳入 InferenceLifecycle 单测。
/// </summary>
internal static class BackendProbePolicy
{
    internal const double FastSkipGpuRatio = 1.80;
    internal const double MaxSingleRunProbeMs = 5000.0;

    /// <summary>将探针耗时换算为每百万输入像素毫秒数，便于跨边长（如 384 vs 256）公平对比。</summary>
    internal static double MsPerMPix(double ms, int side)
    {
        if (!double.IsFinite(ms) || ms <= 0.0 || side <= 0)
        {
            return double.NaN;
        }
        double mpix = (double)side * (double)side / 1_000_000.0;
        if (!double.IsFinite(mpix) || mpix <= 0.0)
        {
            return double.NaN;
        }
        return ms / mpix;
    }

    /// <summary>
    /// 自动模式下，当 NPU 数值校验通过且实测显著快于 CPU（默认 ≥1.80×）时，
    /// 无需再额外编译 Vulkan 管线测速 GPU，直接采用 NPU 节省数秒冷启动时间。
    /// </summary>
    internal static bool ShouldSkipGpuProbeAfterNpu(
        double cpuMs,
        double npuMs,
        bool hasVulkan,
        double fastSkipRatio = FastSkipGpuRatio)
    {
        if (!hasVulkan)
        {
            return true;
        }
        if (!double.IsFinite(cpuMs) || !double.IsFinite(npuMs) || !double.IsFinite(fastSkipRatio))
        {
            return false;
        }
        if (cpuMs <= 0.0 || npuMs <= 0.0 || fastSkipRatio < 1.0)
        {
            return false;
        }
        return cpuMs / npuMs >= fastSkipRatio;
    }

    /// <summary>
    /// 当 GPU 归一化耗时有效时，允许 NPU 在不慢于 GPU 超过 5%（视频 10%）范围内优先胜出（更省电防降频）。
    /// 若 GPU 耗时无效，则默认偏向 NPU（由前序 CPU 门槛保证）。
    /// </summary>
    internal static bool PreferNpuOverGpu(double npuMsPerMPix, double gpuMsPerMPix, bool video)
    {
        if (!double.IsFinite(npuMsPerMPix) || npuMsPerMPix <= 0.0)
        {
            return false;
        }
        if (!double.IsFinite(gpuMsPerMPix) || gpuMsPerMPix <= 0.0)
        {
            return true;
        }
        double tolerance = video ? 1.10 : 1.05;
        return npuMsPerMPix <= gpuMsPerMPix * tolerance;
    }

    /// <summary>自动模式下若首次 NPU 推理即超过 5 秒，跳过双轮测速直接回退避免卡顿。</summary>
    internal static bool IsNpuTooSlowForSecondRound(double firstRunMs, bool manualNpu)
    {
        if (manualNpu)
        {
            return false;
        }
        return double.IsFinite(firstRunMs) && firstRunMs > MaxSingleRunProbeMs;
    }
}
