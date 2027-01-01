using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal sealed record BatchResult(string Message, int Done, int Failed, int Stopped, IReadOnlyList<GallerySaver.SavedMedia>? Outputs = null);

internal static class MediaBatch
{
    // Only for generated cache files. Keep the batch's scratch list as a retry
    // if a provider or codec still holds a file when the item finishes.
    internal sealed class TemporaryOutput(string path) : IDisposable
    {
        public void Dispose()
        {
            try { File.Delete(path); }
            catch (Exception ex) { AppDebug.LogD("临时输出待批末清理 " + ex.GetType().Name); }
        }
    }

    // The two photo workers may finish in either order. The upscaler's 100%
    // marks a local file only. Reserve the last two steps for publication.
    internal sealed class PhotoProgress(int count)
    {
        private readonly object _gate = new();
        private readonly int[] _percent = new int[count];
        private long _sum;
        private int _finished, _saving;

        internal void Compute(int index, int pct, string message)
        {
            if (pct < 100) Update(index, Math.Clamp(pct, 0, 98), message);
        }

        internal void Saving(int index) => Update(index, 99, "正在保存到相册");
        internal void Finish(int index, bool saved) => Update(index, 100, saved ? "已保存" : "处理失败");

        private void Update(int index, int pct, string message)
        {
            lock (_gate)
            {
                int previous = _percent[index];
                if (pct < previous || (pct == previous && pct != 0)) return;
                _percent[index] = pct;
                _sum += pct - previous;
                if (pct == 99) _saving++;
                if (pct == 100)
                {
                    if (previous == 99) _saving--;
                    JobMetrics.StepBatch(++_finished);
                }
                if (_saving > 0) message = "正在保存到相册";
                JobHost.Report((int)Math.Min(99, _sum / _percent.Length), $"{_finished}/{_percent.Length}  {message}");
            }
        }
    }

    internal sealed class BatchPublisher : IDisposable
    {
        private readonly bool _video;
        private readonly string _timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly object _stateGate = new();
        private readonly List<(int Order, GallerySaver.SavedMedia Media)> _saved = new();
        private readonly HashSet<int> _usedSlots = new();
        private int _seq, _outside, _unconfirmed;
        private string _fallbackDir = "";
        private long _saveMs;
        private int _failed;
        private string? _firstFailure;

        internal void RecordFailure(string reason)
        {
            lock (_stateGate)
            {
                _failed++;
                _firstFailure ??= reason?.Split('\n')[0];
            }
        }

        internal int FailedCount { get { lock (_stateGate) return _failed; } }
        internal string? FirstFailure { get { lock (_stateGate) return _firstFailure; } }

        internal BatchPublisher(bool video)
        {
            _video = video;
        }

        internal async Task<GallerySaver.SavedMedia> PublishAsync(
            string filePath,
            CancellationToken ct,
            int? itemIndex = null,
            int totalCount = 0,
            int? progressPct = null)
        {
            ct.ThrowIfCancellationRequested();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                int seq = ++_seq;
                int slot = itemIndex.HasValue ? itemIndex.Value + 1 : seq;
                while (!_usedSlots.Add(slot)) slot = ++_seq;
                string displayName = $"ALHPro_{_timestamp}_{slot:00}" + Path.GetExtension(filePath);
                if (progressPct.HasValue)
                {
                    string status = totalCount > 1 && itemIndex.HasValue
                        ? $"{itemIndex.Value + 1}/{totalCount} 正在保存到相册"
                        : "正在保存到相册";
                    JobMetrics.Stage(status);
                    JobHost.Report(Math.Clamp(progressPct.Value, 0, 99), status);
                }

                long saveStart = Environment.TickCount64;
                GallerySaver.PublishedItem published;
                try
                {
                    published = await GallerySaver.SaveOneAsync(filePath, displayName, _video, ct).ConfigureAwait(false);
                }
                finally
                {
                    long elapsed = Math.Max(0, Environment.TickCount64 - saveStart);
                    lock (_stateGate) _saveMs += elapsed;
                }

                // 一旦 SaveOneAsync 正常返回（已发布至 MediaStore 或落盘私有目录），
                // 即使紧随其后收到取消信号也不得丢弃该条记录。
                lock (_stateGate)
                {
                    _saved.Add((itemIndex ?? (seq - 1), published.Media));
                    if (published.IndexPending) _unconfirmed++;
                    else if (!published.Media.InGallery)
                    {
                        _outside++;
                        if (!string.IsNullOrEmpty(published.FallbackDir)) _fallbackDir = published.FallbackDir;
                    }
                }

                string indexLabel = totalCount > 1 && itemIndex.HasValue
                    ? $"第 {itemIndex.Value + 1}/{totalCount} 项"
                    : "当前项";
                AppDebug.Log(published.IndexPending
                    ? $"[相册] {indexLabel}已保存，等待相册收录确认"
                    : published.Media.InGallery
                        ? $"[相册] {indexLabel}已即时保存到手机相册"
                        : $"[相册] {indexLabel}已保存到应用目录");

                return published.Media;
            }
            finally
            {
                _gate.Release();
            }
        }

        internal int SavedCount
        {
            get { lock (_stateGate) return _saved.Count; }
        }

        internal long SaveMs
        {
            get { lock (_stateGate) return _saveMs; }
        }

        internal IReadOnlyList<GallerySaver.SavedMedia> SnapshotOutputs()
        {
            lock (_stateGate)
                return _saved.OrderBy(item => item.Order).Select(item => item.Media).ToArray();
        }

        internal string FormatSaveNote()
        {
            lock (_stateGate)
            {
                if (_saved.Count == 0) return "";
                if (_outside == 0 && _unconfirmed == 0) return "已保存到手机相册";
                var notes = new List<string>();
                if (_unconfirmed > 0) notes.Add($"{_unconfirmed} 个视频已保存，相册尚未确认收录。");
                if (_outside > 0) notes.Add($"其中 {_outside} 个仅保存到应用目录，其他应用的相册可能看不到。\n{_fallbackDir}");
                if (_video) notes.Add("可点「分享」直接发送视频，无需从相册选择。");
                return string.Join("\n", notes);
            }
        }

        public void Dispose() => _gate.Dispose();
    }

    internal static Task<BatchResult> Start(string title, bool video, CancellationTokenSource source,
        Func<BatchPublisher, CancellationToken, Task<(int Failed, int Stopped)>> process,
        int requested = 0)
    {
        var lifetime = new BatchLifetime(JobHost.Begin(title, () => _ = source.CancelAsync()));
        return lifetime.RunAsync(async () =>
        {
            var ct = source.Token;
            string status = "任务已停止";
            long started = Environment.TickCount64;
            using var publisher = new BatchPublisher(video);
            try
            {
                int failed, stopped;
                string? error = null;
                try
                {
                    await JobHost.RequireForegroundAsync(ct).ConfigureAwait(false);
                    AppDebug.MarkTask(true);
                    JobHost.Report(0, title + "准备中");
                    // A normal return includes the queue's actual terminal states.
                    // Cancellation during index confirmation cannot undo a commit.
                    (failed, stopped) = await process(publisher, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ct.IsCancellationRequested)
                {
                    if (ex is not OperationCanceledException)
                        AppDebug.LogException(title + "批次(取消中)", ex);
                    failed = publisher.FailedCount;
                    stopped = requested > 0 ? Math.Max(0, requested - publisher.SavedCount - failed) : 1;
                }
                catch (Exception ex)
                {
                    AppDebug.LogException(title + "批次", ex);
                    error = ex.Message.Split('\n')[0];
                    // A batch-level fault can affect only items without a committed output.
                    failed = requested > 0 ? Math.Max(0, requested - publisher.SavedCount) : publisher.FailedCount + 1;
                    stopped = 0;
                }

                var outputs = publisher.SnapshotOutputs();
                int done = outputs.Count;
                // Only app-generated counts may reach notifications or summary logs.
                status = stopped > 0
                    ? $"已停止，已保存 {done} 个，失败 {failed} 个，停止 {stopped} 个"
                    : $"完成 {done} 个，失败 {failed} 个，停止 0 个";
                string message = status;
                if (done == 0 && failed > 0) error ??= publisher.FirstFailure;
                if (!string.IsNullOrWhiteSpace(error))
                {
                    string detail = failed > 0 ? title + "失败 " + error : "收尾提示 " + error;
                    message = detail + (done > 0 ? $"，已保存 {done} 个" : "") + "\n" + status;
                }
                if (done > 0)
                {
                    string note = publisher.FormatSaveNote();
                    if (!string.IsNullOrEmpty(note)) message += "\n" + note;
                }
                if (stopped == 0) JobHost.Report(100, failed == 0 ? "完成" : status);
                return new BatchResult(message, done, failed, stopped, outputs);
            }
            finally
            {
                AppDebug.MarkTask(false);
                AppDebug.Log($"[批次] {title}  {status}  总耗时 {Environment.TickCount64 - started} ms，相册写入 {publisher.SaveMs} ms");
                AppDebug.LogD(JobMetrics.InferenceSummary());
                AppDebug.LogD("[计数] " + JobMetrics.Snapshot(true));
                StopJobReceiver.NotifyResult(status);
            }
        });
    }

    internal static Task<BatchResult> Start(string title, bool video, CancellationTokenSource source,
        Func<CancellationToken, Task<(List<string> Files, int Failed, int Stopped)>> process)
    {
        var lifetime = new BatchLifetime(JobHost.Begin(title, () => _ = source.CancelAsync()));
        return lifetime.RunAsync(async () =>
        {
            var ct = source.Token;
            string message = title + "已停止";
            string status = "任务已停止";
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
                status = $"完成 {done} 个，失败 {result.Failed} 个，停止 {result.Stopped} 个";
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
                status = "任务失败，请打开应用查看";
                message = title + "失败 " + ex.Message.Split('\n')[0];
                if (outputs?.Count > 0) message += $"，已保存 {outputs.Count} 个";
                return new BatchResult(message, outputs?.Count ?? 0, 1, 0, outputs);
            }
            finally
            {
                AppDebug.MarkTask(false);
                AppDebug.Log($"[批次] {title}  {status}  总耗时 {Environment.TickCount64 - started} ms，相册写入 {saveMs} ms");
                AppDebug.LogD(JobMetrics.InferenceSummary());
                AppDebug.LogD("[计数] " + JobMetrics.Snapshot(true));
                StopJobReceiver.NotifyResult(status);
            }
        });
    }
}
