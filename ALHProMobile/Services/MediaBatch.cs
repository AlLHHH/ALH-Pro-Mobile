using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal sealed record BatchResult(string Message, int Done, int Failed, int Stopped, IReadOnlyList<GallerySaver.SavedMedia>? Outputs = null);

internal static class MediaBatch
{
    internal static Task<BatchResult> Start(string title, bool video, CancellationTokenSource source,
        Func<CancellationToken, Task<(List<string> Files, int Failed, int Stopped)>> process)
    {
        var lifetime = new BatchLifetime(JobHost.Begin(title, () => _ = source.CancelAsync()));
        return lifetime.RunAsync(async () =>
        {
            var ct = source.Token;
            string message = title + "已停止";
            long started = Environment.TickCount64, saveMs = 0;
            IReadOnlyList<GallerySaver.SavedMedia>? outputs = null;
            try
            {
                await JobHost.RequireForegroundAsync(ct).ConfigureAwait(false);
                AppDebug.MarkTask(true);
                JobHost.Report(0, title + "准备中");
                var result = await process(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                int done = result.Files.Count;
                message = $"完成 {done} 个，失败 {result.Failed} 个，停止 {result.Stopped} 个";
                if (done > 0)
                {
                    long saveStart = Environment.TickCount64;
                    try
                    {
                        message += "\n" + await GallerySaver.SaveBatchAsync(result.Files, video, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        saveMs = Environment.TickCount64 - saveStart;
                        outputs = GallerySaver.TakeLastSaved();
                    }
                }
                JobHost.Report(100, "完成");
                return new BatchResult(message, done, result.Failed, result.Stopped, outputs);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                message = title + "已停止";
                if (outputs?.Count > 0) message += $"，已保存 {outputs.Count} 个";
                return new BatchResult(message, outputs?.Count ?? 0, 0, 1, outputs);
            }
            catch (Exception ex)
            {
                AppDebug.LogException(title + "批次", ex);
                message = title + "失败 " + ex.Message.Split('\n')[0];
                if (outputs?.Count > 0) message += $"，已保存 {outputs.Count} 个";
                return new BatchResult(message, outputs?.Count ?? 0, 1, 0, outputs);
            }
            finally
            {
                AppDebug.MarkTask(false);
                // The gallery result can include a second line with a location. Never
                // include it in diagnostics, or the privacy filter discards the summary.
                string status = message.Split('\n')[0];
                AppDebug.Log($"[批次] {title}  {status}  总耗时 {Environment.TickCount64 - started} ms，相册写入 {saveMs} ms");
                AppDebug.LogD(JobMetrics.InferenceSummary());
                AppDebug.LogD("[计数] " + JobMetrics.Snapshot(true));
                StopJobReceiver.NotifyResult(message.Split('\n')[0]);
            }
        });
    }
}
