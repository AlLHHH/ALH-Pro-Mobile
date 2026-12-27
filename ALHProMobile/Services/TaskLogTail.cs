using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

// The existing privacy-filtered log is the only persistent copy. Rebuild the
// last five UI lines for each tool from its session header, never from a
// filename or an unscoped line at the beginning of a truncated log.
internal sealed class TaskLogTail
{
    internal const string End = "===== 任务结束 =====";
    private readonly Queue<string>[] _lines = { new(), new(), new(), new() };
    private int _current = -1;

    // Caller holds AppDebug's lock and passes only previously screened records.
    internal void Observe(string line)
    {
        if (line.StartsWith("===== 应用启动 ", StringComparison.Ordinal) ||
            line.EndsWith(End, StringComparison.Ordinal))
        {
            _current = -1;
            return;
        }
        if (line.Contains("] · 明细 ===== ", StringComparison.Ordinal))
        {
            int page = line.EndsWith(" · 图片放大 =====", StringComparison.Ordinal) ? 0 :
                line.EndsWith(" · 视频补帧 =====", StringComparison.Ordinal) ? 1 :
                line.EndsWith(" · 视频超分 =====", StringComparison.Ordinal) ? 2 :
                line.EndsWith(" · 运动模糊 =====", StringComparison.Ordinal) ? 3 : -1;
            if (page >= 0)
            {
                _current = page;
                _lines[page].Clear();
            }
            return;
        }
        // Old builds wrote UI actions before opening the next task, and did
        // not have an explicit end marker. Keep those actions in the full log.
        if (_current < 0 || line.Contains("] · 信息 [操作]", StringComparison.Ordinal) ||
            !(line.Contains("] · 信息 ", StringComparison.Ordinal) ||
            line.Contains("] ⚠ 警告 ", StringComparison.Ordinal) ||
            line.Contains("] ❌ 错误 ", StringComparison.Ordinal))) return;
        var items = _lines[_current];
        if (items.Count >= 5) items.Dequeue();
        items.Enqueue(line);
        if (line.Contains("] · 信息 ===== 图片放大结束", StringComparison.Ordinal) ||
            line.Contains("] · 信息 ===== 视频补帧批量结束", StringComparison.Ordinal) ||
            line.Contains("] · 信息 ===== 视频超分批量结束", StringComparison.Ordinal) ||
            line.Contains("] · 信息 ===== 运动模糊批量结束", StringComparison.Ordinal))
            Finish();
    }

    internal void Finish() => _current = -1;

    // Keep the diagnostic file and its session markers intact. Only compact
    // the text rendered in the app, including logs saved by earlier builds.
    internal static string Display(string text) =>
        (text ?? "").Replace("] · 信息 ", "] ").Replace(" · ", "  ").Replace('·', ' ');

    internal string[] Snapshot() => Array.ConvertAll(_lines, lines => Display(string.Join("\n", lines)));
}
