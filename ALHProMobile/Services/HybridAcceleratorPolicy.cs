#nullable enable
using System;

namespace ALHProMobile.Services;

/// <summary>
/// 真异构 NPU + GPU 双引擎并行调度策略（整图级批图 + 视频「超分 + 补帧」阶段级并发）。
/// 纯托管无 Android 依赖，直接纳入 InferenceLifecycle 单测。
/// </summary>
internal static class HybridAcceleratorPolicy
{
    private const long MiB = 1L << 20;

    /// <summary>
    /// 判断批量图片超分是否允许开启 NPU + Vulkan GPU 双引擎并发。
    /// backendMode 对应 AppSettings.InferenceBackend（0 = Auto，其余为手动锁定）。
    /// </summary>
    internal static bool AllowPhotoDualEngine(
        int itemCount,
        int backendMode,
        bool hasNpu,
        bool hasVulkan,
        int perfGear,
        double thermalHeadroom,
        long? availableBytes,
        bool trim,
        bool largeWorkspace)
    {
        if (itemCount < 2 || backendMode != 0 || !hasNpu || !hasVulkan || perfGear < 2)
            return false;
        if (double.IsFinite(thermalHeadroom) && thermalHeadroom >= 0 && thermalHeadroom < 0.45)
            return false;
        long required = (largeWorkspace ? 4096L : 3072L) * MiB;
        return !trim && availableBytes.HasValue && availableBytes.Value >= required;
    }

    /// <summary>
    /// 判断视频「超分 + 补帧」同开时是否允许拆分为 GPU RIFE ∥ NPU 超分 双阶段流水线。
    /// </summary>
    internal static bool AllowVideoDualStage(
        bool upscale,
        bool interpolate,
        bool useAlh,
        bool upscaleUsesNpu,
        bool rifeUsesGpu,
        int perfGear,
        double thermalHeadroom,
        long? availableBytes,
        bool trim,
        long frameBytes)
    {
        if (!upscale || !interpolate || useAlh || !upscaleUsesNpu || !rifeUsesGpu || perfGear < 2)
            return false;
        if (double.IsFinite(thermalHeadroom) && thermalHeadroom >= 0 && thermalHeadroom < 0.35)
            return false;
        if (frameBytes <= 0 || trim || !availableBytes.HasValue)
            return false;
        long required = Math.Max(2048L * MiB, checked(frameBytes * 8L + 1024L * MiB));
        return availableBytes.Value >= required;
    }

    /// <summary>运行中实时检查是否需要收拢回单引擎（控温/省内存/尊重切回保守档）。</summary>
    internal static bool ShouldSuspendSecondary(
        double thermalHeadroom,
        long? availableBytes,
        bool trim,
        int perfGear)
    {
        if (perfGear < 2 || trim || !availableBytes.HasValue)
            return true;
        if (availableBytes.HasValue && availableBytes.Value < 1536L * MiB)
            return true;
        if (double.IsFinite(thermalHeadroom) && thermalHeadroom >= 0 && thermalHeadroom < 0.30)
            return true;
        return false;
    }

    /// <summary>
    /// 异构双引擎辅助 GPU 门槛：防止慢于 NPU 过多的 GPU 参与批处理拖尾
    /// （如天玑 9500 Real-CUGAN 2× 下 NPU 21ms vs GPU 376ms 应拒绝拉慢 GPU）。
    /// </summary>
    internal static bool AllowAuxGpu(
        double npuMsPerMPix,
        double gpuMsPerMPix,
        double maxSlowdownRatio = 4.0)
    {
        if (!double.IsFinite(npuMsPerMPix) || !double.IsFinite(gpuMsPerMPix) || !double.IsFinite(maxSlowdownRatio))
            return false;
        if (npuMsPerMPix <= 0.0 || gpuMsPerMPix <= 0.0 || maxSlowdownRatio < 1.0)
            return false;
        return gpuMsPerMPix <= npuMsPerMPix * maxSlowdownRatio;
    }
}

// One instance per job. Never interrupt an in-flight tile or discard a queued
// frame. Require healthy conditions for two thermal sampling intervals before
// allowing overlap again, so borderline readings do not toggle it each frame.
internal sealed class SecondaryRecovery
{
    private bool paused;
    private long healthySince = -1;

    internal bool Allow(bool stop, bool healthy, long now)
    {
        if (stop)
        {
            paused = true;
            healthySince = -1;
        }
        if (!paused) return true;
        if (!healthy || stop) { healthySince = -1; return false; }
        if (healthySince < 0) healthySince = now;
        if (now - healthySince < 4000) return false;
        paused = false;
        return true;
    }
}
