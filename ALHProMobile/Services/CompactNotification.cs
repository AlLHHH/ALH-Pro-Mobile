using System;

namespace ALHProMobile.Services;

internal static class CompactNotification
{
    internal static string Activity(string title) => title switch
    {
        "视频补帧" or "补帧" => "补帧",
        "视频超分" or "超分" => "超分",
        "运动模糊" => "运动模糊",
        "图片放大" or "图片超分" => "图片放大",
        "去重复帧" => "去重复帧",
        _ => "处理"
    };

    internal static (string Title, string Detail) WithExport(string title, JobMetrics.ExportStats stats, bool paused, bool stopping)
    {
        if (stopping) return (title, "");
        if (!string.IsNullOrEmpty(stats.Output)) title += "   " + stats.Output;
        string detail = stats.Tile ?? "";
        if (!paused && !string.IsNullOrEmpty(stats.Speed))
            detail += (detail.Length == 0 ? "" : "   ") + stats.Speed;
        return (title, detail);
    }

    internal static string Format(string title, string stage, int current, int total, int percent, bool paused, bool stopping)
    {
        string action = stage is "超分" or "补帧" or "增强" or "运动模糊" or "输出" ? stage : Activity(title);
        if (stopping) return action + " 正在停止";
        if (paused) return action + " 已暂停";
        // Video counters are both in source frames, including for 3×/4× interpolation.
        if (total > 0 && current >= 0)
            return $"{action} {Math.Min(current, total)}/{total}";
        return percent <= 0 ? action + " 准备中" : $"{action} {Math.Min(percent, 100)}%";
    }
}
