using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal sealed record BatchResult(string Message, int Done, int Failed, int Stopped);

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
                    message += "\n" + await GallerySaver.SaveBatchAsync(result.Files, video, ct).ConfigureAwait(false);
                JobHost.Report(100, "完成");
                return new BatchResult(message, done, result.Failed, result.Stopped);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                message = title + "已停止";
                return new BatchResult(message, 0, 0, 1);
            }
            catch (Exception ex)
            {
                AppDebug.LogException(title + "批次", ex);
                message = title + "失败 " + ex.Message.Split('\n')[0];
                return new BatchResult(message, 0, 1, 0);
            }
            finally
            {
                AppDebug.MarkTask(false);
                AppDebug.Log("[批次] " + message + " " + JobMetrics.Snapshot(true));
                StopJobReceiver.NotifyResult(message.Split('\n')[0]);
            }
        });
    }
}
