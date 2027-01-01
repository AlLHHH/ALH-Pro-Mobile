using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

/// <summary>
/// 视频作业队列:补帧 / 超分作业串行执行(同一时刻只跑一个),负责前台服务、
/// 进度汇总、取消、重试和历史持久化。界面只入队并订阅 <see cref="Changed"/>,
/// 不要再自己 Begin/Report 前台任务。
/// </summary>
public static class VideoJobQueue
{
	private const int MaxHistory = 120;

	private const int ProgressThrottleMs = 200;

	private static readonly object _gate = new object();

	private static readonly List<VideoJob> _jobs = new List<VideoJob>();

	private static readonly Queue<string> _pending = new Queue<string>();

	private static readonly SemaphoreSlim _signal = new SemaphoreSlim(0, int.MaxValue);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true,
		NumberHandling = JsonNumberHandling.AllowReadingFromString
	};

	private static Task _worker;

	private static VideoJob _current;

	private static CancellationTokenSource _currentCts;

	private static bool _loaded;

	public static event Action<VideoJob> Changed;

	public static string HistoryPath => Path.Combine(FileSystem.AppDataDirectory, "video_jobs.json");

	public static bool IsBusy
	{
		get
		{
			lock (_gate)
			{
				return _current != null;
			}
		}
	}

	// No history I/O from trim/cleanup, and no O(n²) scan on the idle timer.
	internal static bool HasWork
	{
		get { lock (_gate) return _current != null || _pending.Count > 0; }
	}

	public static bool IsPaused => JobPause.Paused;

	public static int PendingCount
	{
		get
		{
			EnsureLoaded();
			lock (_gate)
			{
				return _jobs.Count(job => job.State == VideoJobState.Queued);
			}
		}
	}

	public static VideoJob RunningJob
	{
		get
		{
			lock (_gate)
			{
				VideoJob videoJob = _current;
				return (videoJob == null) ? null : videoJob.Clone();
			}
		}
	}

	public static VideoJob Enqueue(VideoJobSpec spec)
	{
		if (spec == null)
		{
			throw new ArgumentNullException(nameof(spec));
		}
		return EnqueueCore(spec, "", 1);
	}

	public static VideoJob Retry(string jobId)
	{
		EnsureLoaded();
		VideoJob videoJob = Find(jobId);
		if (videoJob == null)
		{
			return null;
		}
		if (!videoJob.CanRetry)
		{
			return null;
		}
		VideoJobSpec videoJobSpec = videoJob.Spec.Clone();
		videoJobSpec.OutputPath = File.Exists(videoJob.OutputPath) ? "" : videoJob.OutputPath;
		return EnqueueCore(videoJobSpec, videoJob.Id, videoJob.Attempt + 1);
	}

	private static VideoJob Prepare(VideoJobSpec spec, string retryOf, int attempt)
	{
		EnsureLoaded();
		VideoJobSpec videoJobSpec = spec.Clone().Normalize();
		VideoJob videoJob = new VideoJob();
		videoJob.Id = Guid.NewGuid().ToString("N");
		videoJob.Spec = videoJobSpec;
		videoJob.Attempt = Math.Max(1, attempt);
		videoJob.RetryOfJobId = retryOf ?? "";
		videoJob.State = VideoJobState.Queued;
		videoJob.Progress = 0;
		videoJob.Message = "排队中";
		videoJob.CreatedAt = DateTime.Now;
		if (string.IsNullOrWhiteSpace(videoJobSpec.OutputPath))
		{
			videoJobSpec.OutputPath = VideoJobRunner.DefaultOutputPath(videoJobSpec, videoJob.Id);
		}
		videoJob.OutputPath = videoJobSpec.OutputPath;
		string error = videoJobSpec.Validate();
		if (error.Length > 0)
		{
			throw new ArgumentException(error, nameof(spec));
		}
		return videoJob;
	}

	private static VideoJob EnqueueCore(VideoJobSpec spec, string retryOf, int attempt)
	{
		var job = Prepare(spec, retryOf, attempt);
		Publish(new[] { job });
		return job.Clone();
	}

	// Prepare every item before publishing any of them. A worker cannot see half a batch.
	private static void Publish(VideoJob[] jobs)
	{
		lock (_gate)
		{
			StartWorker();
			foreach (var job in jobs)
			{
				_jobs.Add(job);
				_pending.Enqueue(job.Id);
			}
			TrimLocked();
			SaveLocked();
		}
		_signal.Release(jobs.Length);
		foreach (var job in jobs) Raise(job);
	}

	private sealed record BatchItem(
		CancellationToken Token,
		int Index,
		int Count,
		TaskCompletionSource<VideoJob> Done,
		Func<VideoJob, int, int, CancellationToken, Task>? OnCompleted = null);
	private static readonly Dictionary<string, BatchItem> _completion = new();

	private static void CompleteLocked(VideoJob job)
	{
		if (_completion.Remove(job.Id, out var batch))
			batch.Done.TrySetResult(job.Clone());
	}

	internal static async Task<VideoJob[]> EnqueueBatchAsync(IReadOnlyList<VideoJobSpec> specs,
		Action<VideoJob[]> prepared, CancellationToken ct,
		Func<VideoJob, int, int, CancellationToken, Task>? onCompleted = null)
	{
		if (specs.Count == 0) return Array.Empty<VideoJob>();
		var jobs = specs.Select(spec => Prepare(spec, "", 1)).ToArray();
		ct.ThrowIfCancellationRequested();
		var signals = jobs.Select(_ => new TaskCompletionSource<VideoJob>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
		var ids = jobs.Select(j => j.Id).ToHashSet();
		var snapshot = jobs.Select(j => j.Clone()).ToArray();
		lock (_gate)
		{
			for (int i = 0; i < jobs.Length; i++)
				_completion.Add(jobs[i].Id, new BatchItem(ct, i, jobs.Length, signals[i], onCompleted));
		}
		try
		{
			Publish(jobs);
			using var subscription = ct.Register(() => CancelMatching(job => ids.Contains(job.Id)));
			try { prepared(snapshot); }
			catch (Exception e) { AppDebug.LogD("页面未挂载 " + e.Message); }
			return await Task.WhenAll(signals.Select(signal => signal.Task)).ConfigureAwait(false);
		}
		finally
		{
			lock (_gate)
			{
				foreach (var j in jobs) _completion.Remove(j.Id);
			}
		}
	}

	public static bool Cancel(string jobId)
	{
		EnsureLoaded();
		if (string.IsNullOrEmpty(jobId))
		{
			return false;
		}
		VideoJob videoJob = null;
		CancellationTokenSource cancellationTokenSource = null;
		lock (_gate)
		{
			videoJob = _jobs.FirstOrDefault((VideoJob j) => j.Id == jobId);
			if (videoJob == null)
			{
				return false;
			}
			if (videoJob.State == VideoJobState.Queued)
			{
				videoJob.State = VideoJobState.Canceled;
				videoJob.Message = "已取消(未开始)";
				videoJob.FinishedAt = DateTime.Now;
				videoJob.ElapsedMs = 0L;
				CompleteLocked(videoJob);
			}
			else if (videoJob.State == VideoJobState.Running || videoJob.State == VideoJobState.Paused)
			{
				videoJob.State = VideoJobState.Canceling;
				videoJob.Message = "取消中…";
				cancellationTokenSource = _currentCts;
			}
			else
			{
				return false;
			}
			SaveLocked();
		}
		SignalCancellation(cancellationTokenSource);
		AppDebug.Log(videoJob.Spec.KindName + "作业取消");
		Raise(videoJob);
		return true;
	}

	private static void SignalCancellation(CancellationTokenSource source)
	{
		try { source?.Cancel(); }
		catch (ObjectDisposedException) { } // The worker already completed.
		catch (AggregateException ex) { AppDebug.LogException("作业取消回调失败", ex, 2); }
	}

	public static void CancelAll() => CancelMatching(_ => true);

	private static void CancelMatching(Func<VideoJob, bool> matches)
	{
		EnsureLoaded();
		var changed = new List<VideoJob>();
		CancellationTokenSource current;
		lock (_gate)
		{
			current = _current != null && matches(_current) ? _currentCts : null;
			foreach (var job in _jobs.Where(j => j.IsActive && matches(j)))
			{
				if (job.State == VideoJobState.Queued)
				{
					job.State = VideoJobState.Canceled;
					job.Message = "已取消(未开始)";
					job.FinishedAt = DateTime.Now;
					CompleteLocked(job);
				}
				else { job.State = VideoJobState.Canceling; job.Message = "取消中…"; }
				changed.Add(job.Clone());
			}
			if (changed.Count != 0) SaveLocked();
		}
		SignalCancellation(current);
		foreach (var job in changed) Raise(job);
	}

	public static void Pause()
	{
		EnsureLoaded();
		VideoJob videoJob = null;
		lock (_gate)
		{
			if (_current != null && _current.State == VideoJobState.Running)
			{
				_current.State = VideoJobState.Paused;
				_current.Message = "已暂停";
				videoJob = _current;
				SaveLocked();
			}
		}
		if (videoJob != null)
		{
			JobPause.Set(paused: true);
			Raise(videoJob);
		}
	}

	public static void Resume()
	{
		EnsureLoaded();
		VideoJob videoJob = null;
		lock (_gate)
		{
			if (_current != null && _current.State == VideoJobState.Paused)
			{
				_current.State = VideoJobState.Running;
				_current.Message = "继续处理…";
				videoJob = _current;
				SaveLocked();
			}
		}
		if (videoJob != null || JobPause.Paused)
		{
			JobPause.Set(paused: false);
			Raise(videoJob);
		}
	}

	/// <summary>历史快照,新的在前。</summary>
	public static IReadOnlyList<VideoJob> Jobs
	{
		get
		{
			EnsureLoaded();
			lock (_gate)
			{
				List<VideoJob> list = new List<VideoJob>(_jobs.Count);
				for (int num = _jobs.Count - 1; num >= 0; num--)
				{
					list.Add(_jobs[num].Clone());
				}
				return list;
			}
		}
	}

	public static VideoJob Find(string jobId)
	{
		EnsureLoaded();
		if (string.IsNullOrEmpty(jobId))
		{
			return null;
		}
		lock (_gate)
		{
			VideoJob videoJob = _jobs.FirstOrDefault((VideoJob j) => j.Id == jobId);
			return (videoJob == null) ? null : videoJob.Clone();
		}
	}

	/// <summary>只清掉已结束的历史;正在跑/排队的保留。</summary>
	public static int ClearHistory()
	{
		EnsureLoaded();
		lock (_gate)
		{
			List<VideoJob> list = _jobs.FindAll((VideoJob j) => j.IsTerminal && (j != _current));
			if (list.Count == 0)
			{
				return 0;
			}
			foreach (VideoJob item in list)
			{
				_jobs.Remove(item);
			}
			SaveLocked();
			return list.Count;
		}
	}

	private static void StartWorker()
	{
		lock (_gate)
		{
			if (_worker == null)
			{
				_worker = Task.Run(WorkerLoop);
				_ = _worker.ContinueWith(OnWorkerFaulted, TaskContinuationOptions.NotOnRanToCompletion);
			}
		}
	}

	/// <summary>
	/// 兜底:worker 若因未预料的异常退出,不能留下 _current(界面会永远显示"处理中"),也不能让队列
	/// 从此不再消费。故障回调独占恢复权，完成当前作业后再启动下一位消费者。
	/// </summary>
	private static void OnWorkerFaulted(Task t)
	{
		try
		{
			Exception ex = t.Exception?.GetBaseException() ?? new TaskCanceledException(t);
			lock (_gate)
			{
				if (!ReferenceEquals(_worker, t)) return;
				_worker = null;
				if (_current != null)
				{
					_currentCts?.Dispose();
					_current.State = VideoJobState.Failed;
					_current.Error = "队列内部异常: " + (ex?.GetType().Name ?? "unknown");
					_current.Message = "失败: " + _current.Error;
					_current.FinishedAt = DateTime.Now;
					_current.ElapsedMs = ElapsedMs(_current);
					CompleteLocked(_current);
					_current = null;
					_currentCts = null;
				}
				SaveLocked();
				// Repair at most the signal consumed just before an unexpected failure.
				if (_pending.Count > 0)
				{
					if (_signal.CurrentCount == 0) _signal.Release();
					StartWorker();
				}
			}
			AppDebug.LogException("作业队列 worker 异常退出(已自动恢复)", ex, 2);
		}
		catch (Exception ex2)
		{
			AppDebug.LogD("作业队列恢复失败: " + ex2.GetType().Name);
		}
	}

	private static async Task WorkerLoop()
	{
		while (true)
		{
			await _signal.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
			VideoJob videoJob = null;
			CancellationTokenSource currentCts = null;
			BatchItem batch = null;
			bool batchOwned;
			lock (_gate)
			{
				while (_pending.Count > 0)
				{
					string text = _pending.Dequeue();
					VideoJob videoJob2 = _jobs.FirstOrDefault((VideoJob j) => j.Id == text);
					if (videoJob2 != null && videoJob2.State == VideoJobState.Queued)
					{
						videoJob = videoJob2;
						break;
					}
				}
				if (videoJob == null)
				{
					continue;
				}
				_current = videoJob;
				batchOwned = _completion.TryGetValue(videoJob.Id, out batch);
				currentCts = batchOwned
					? CancellationTokenSource.CreateLinkedTokenSource(batch.Token)
					: new CancellationTokenSource();
				_currentCts = currentCts;
				videoJob.State = JobPause.Paused ? VideoJobState.Paused : VideoJobState.Running;
				videoJob.StartedAt = DateTime.Now;
				videoJob.Progress = 0;
				videoJob.Message = "准备中…";
				videoJob.Error = "";
				videoJob.OutputPath = videoJob.Spec.OutputPath;
				SaveLocked();
			}
			IDisposable disposable = null;
			bool published = false;
			try
			{
				// 摘要只用于日志/历史,绝不能因为 Describe() 抛异常(设置/静态初始化异常)就把 worker 干掉。
				// 放在 try 内 + DescribeSafe 双保险:即使这里出事,作业也只是被判失败,队列继续跑下一个。
				videoJob.OptionsNote = DescribeSafe(videoJob.Spec);
				Raise(videoJob);
				disposable = JobHost.BeginQueueItem(videoJob.Spec.KindName, () => _ = Task.Run(() => Cancel(videoJob.Id)), batchOwned);
				if (disposable != null) await JobHost.RequireForegroundAsync(currentCts.Token).ConfigureAwait(false);
				currentCts.Token.ThrowIfCancellationRequested();
				if (JobHost.LastStartError != null)
				{
					AppDebug.Log("⚠ 作业前台服务没起来(切后台可能被系统冻结): " + JobHost.LastStartError);
				}
				ProgressSink progressSink = new ProgressSink(delegate(int pct, string msg)
				{
					OnProgress(videoJob, pct, msg);
				});
				await VideoJobRunner.RunAsync(videoJob.Spec, videoJob.OutputPath, progressSink, currentCts.Token).ConfigureAwait(continueOnCapturedContext: false);
				published = true;
				VideoJob? readyForSave = null;
				lock (_gate)
				{
					if (videoJob.State == VideoJobState.Canceling) throw new OperationCanceledException(currentCts.Token);
					currentCts.Token.ThrowIfCancellationRequested();
					if (batch?.OnCompleted != null)
					{
						// 保持当前状态为 Running/Paused，使逐条保存到相册期间仍可响应暂停与取消。
						videoJob.Progress = 99;
						videoJob.Message = "正在保存到相册…";
						SaveLocked();
						readyForSave = videoJob.Clone();
					}
				}
				if (readyForSave != null)
				{
					Raise(readyForSave);
					await batch!.OnCompleted!(readyForSave, batch.Index, batch.Count, currentCts.Token).ConfigureAwait(continueOnCapturedContext: false);
				}
				lock (_gate)
				{
					// 保存回调正常返回即已提交。收录确认期间的取消只能停止后续作业。
					if (readyForSave == null)
					{
						if (videoJob.State == VideoJobState.Canceling) throw new OperationCanceledException(currentCts.Token);
						currentCts.Token.ThrowIfCancellationRequested();
					}
					videoJob.State = VideoJobState.Completed;
					videoJob.Progress = 100;
					videoJob.Message = "完成";
					videoJob.FinishedAt = DateTime.Now;
					videoJob.ElapsedMs = ElapsedMs(videoJob);
					SaveLocked();
				}
				AppDebug.Log($"作业完成 · {videoJob.Spec.KindName} · {(double)videoJob.ElapsedMs / 1000.0:0.##} 秒");
			}
			catch (OperationCanceledException) when (currentCts.IsCancellationRequested || videoJob.State == VideoJobState.Canceling)
			{
				lock (_gate)
				{
					videoJob.State = VideoJobState.Canceled;
					videoJob.Message = "已取消";
					videoJob.FinishedAt = DateTime.Now;
					videoJob.ElapsedMs = ElapsedMs(videoJob);
					SaveLocked();
				}
				if (published) VideoJobRunner.TryDeletePartialOutput(videoJob.OutputPath);
				AppDebug.Log(videoJob.Spec.KindName + "作业已取消");
			}
			catch (Exception ex)
			{
				lock (_gate)
				{
					videoJob.State = VideoJobState.Failed;
					videoJob.Error = AppDebug.FailText(ex);
					videoJob.Message = "失败: " + videoJob.Error;
					videoJob.FinishedAt = DateTime.Now;
					videoJob.ElapsedMs = ElapsedMs(videoJob);
					SaveLocked();
				}

				AppDebug.LogException("视频作业失败(" + videoJob.Spec.KindName + ")", ex, 3);
			}
			finally
			{
				try
				{
					disposable?.Dispose();
				}
				catch (Exception ex2)
				{
					AppDebug.LogD("作业前台服务收尾失败: " + ex2.Message.Split('\n')[0]);
				}
				CancellationTokenSource cancellationTokenSource;
				lock (_gate)
				{
					cancellationTokenSource = currentCts;
					_current = null;
					_currentCts = null;
					CompleteLocked(videoJob);
					SaveLocked();
				}
				try
				{
					cancellationTokenSource?.Dispose();
				}
				catch
				{
				}
				Raise(videoJob);
			}
		}
	}

	private static void OnProgress(VideoJob job, int pct, string msg)
	{
		VideoJob videoJob;
		int index, total;
		long tickCount = Environment.TickCount64;
		lock (_gate)
		{
			if (job.State != VideoJobState.Running)
			{
				return;
			}
			int num = Math.Clamp(pct, 0, 100);
			if (num <= job.Progress &&
				(string.IsNullOrEmpty(msg) || tickCount - job.LastProgressTick < ProgressThrottleMs))
			{
				return;
			}
			job.Progress = Math.Max(job.Progress, num);
			if (!string.IsNullOrEmpty(msg))
			{
				job.Message = msg;
			}
			job.LastProgressTick = tickCount;
			videoJob = job.Clone();
			_completion.TryGetValue(job.Id, out var batch);
			total = batch?.Count ?? 0;
			index = batch?.Index ?? 0;
		}
		if (total > 0)
			JobHost.Report(Math.Min(98, (100 * index + videoJob.Progress) / total), $"{index + 1}/{total} {videoJob.Message}");
		else JobHost.Report(videoJob.Progress, videoJob.Message);
		try
		{
			Changed?.Invoke(videoJob);
		}
		catch (Exception ex)
		{
			AppDebug.LogD("作业进度订阅方抛异常(已忽略): " + ex.Message.Split('\n')[0]);
		}
	}

	private static void Raise(VideoJob job)
	{
		if (job == null)
		{
			return;
		}
		VideoJob videoJob = job.Clone();
		try
		{
			Changed?.Invoke(videoJob);
		}
		catch (Exception ex)
		{
			AppDebug.LogD("作业状态订阅方抛异常(已忽略): " + ex.Message.Split('\n')[0]);
		}
	}

	/// <summary>作业摘要(引擎/模型/参数)只用于日志与历史,取不到也不能影响作业本身。</summary>
	private static string DescribeSafe(VideoJobSpec spec)
	{
		try
		{
			return spec?.Describe() ?? "";
		}
		catch (Exception ex)
		{
			AppDebug.LogD("作业摘要生成失败(不影响执行): " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
			return "";
		}
	}

	private static long ElapsedMs(VideoJob job)
	{
		if (job.StartedAt == default(DateTime))
		{
			return 0L;
		}
		DateTime dateTime = ((job.FinishedAt == default(DateTime)) ? DateTime.Now : job.FinishedAt);
		return Math.Max(0L, (long)(dateTime - job.StartedAt).TotalMilliseconds);
	}

	private static void EnsureLoaded()
	{
		lock (_gate)
		{
			if (_loaded)
			{
				return;
			}
			_loaded = true;
			string text = HistoryPath;
			try
			{
				if (!File.Exists(text))
				{
					return;
				}
				string json = File.ReadAllText(text);
				VideoJobHistoryFile videoJobHistoryFile = null;
				try
				{
					videoJobHistoryFile = JsonSerializer.Deserialize<VideoJobHistoryFile>(json, JsonOptions);
				}
				catch (Exception ex)
				{
					AppDebug.LogD("作业历史解析失败,尝试旧格式: " + ex.Message.Split('\n')[0]);
				}
				if (videoJobHistoryFile == null || videoJobHistoryFile.Jobs == null)
				{
					try
					{
						List<VideoJob> list = JsonSerializer.Deserialize<List<VideoJob>>(json, JsonOptions);
						if (list != null)
						{
							videoJobHistoryFile = new VideoJobHistoryFile();
							videoJobHistoryFile.Jobs = list;
						}
					}
					catch
					{
					}
				}
				if (videoJobHistoryFile == null || videoJobHistoryFile.Jobs == null)
				{
					AppDebug.LogD("作业历史无法识别,已留档为 .bak 并重新开始");
					try
					{
						File.Copy(text, text + ".bak", overwrite: true);
					}
					catch
					{
					}
					return;
				}
				bool flag = false;
				if (videoJobHistoryFile.SchemaVersion != VideoJobSpec.CurrentSchemaVersion)
				{
					flag = true;
				}
				foreach (VideoJob job in videoJobHistoryFile.Jobs)
				{
					if (job == null)
					{
						continue;
					}
					if (job.Spec == null)
					{
						job.Spec = new VideoJobSpec();
						flag = true;
					}
					if (string.IsNullOrEmpty(job.Id))
					{
						job.Id = Guid.NewGuid().ToString("N");
						flag = true;
					}
					if (job.Spec.SchemaVersion != VideoJobSpec.CurrentSchemaVersion)
					{
						flag = true;
					}
					job.Spec.Normalize();
					if (string.IsNullOrEmpty(job.OutputPath))
					{
						job.OutputPath = job.Spec.OutputPath;
					}
					if (job.State == VideoJobState.Queued || job.State == VideoJobState.Running || job.State == VideoJobState.Paused || job.State == VideoJobState.Canceling)
					{
						job.State = VideoJobState.Interrupted;
						job.Message = "上次运行被中断(应用重启),可重试";
						flag = true;
					}
					_jobs.Add(job);
				}
				TrimLocked();
				if (flag)
				{
					SaveLocked();
				}
				AppDebug.LogD($"作业历史已加载: {_jobs.Count} 条");
			}
			catch (Exception ex2)
			{
				AppDebug.LogD("作业历史读取失败(不影响新作业): " + ex2.Message.Split('\n')[0]);
			}
		}
	}

	// Single writer. Under load only the newest pending snapshot is needed.
	private static VideoJobHistoryFile? _pendingHistory;
	private static bool _writing;

	private static void SaveLocked()
	{
		var file = new VideoJobHistoryFile { SchemaVersion = VideoJobSpec.CurrentSchemaVersion };
		foreach (var job in _jobs) file.Jobs.Add(job.Clone());
		_pendingHistory = file;
		if (_writing) return;
		_writing = true;
		_ = Task.Run(() =>
		{
			while (true)
			{
				VideoJobHistoryFile snapshot;
				lock (_gate)
				{
					if (_pendingHistory == null) { _writing = false; return; }
					snapshot = _pendingHistory;
					_pendingHistory = null;
				}
				WriteHistory(snapshot);
			}
		});
	}

	private static void WriteHistory(VideoJobHistoryFile videoJobHistoryFile)
	{
		try
		{
			string text = HistoryPath;
			string directory = Path.GetDirectoryName(text);
			if (!string.IsNullOrEmpty(directory))
			{
				Directory.CreateDirectory(directory);
			}
			string contents = JsonSerializer.Serialize(videoJobHistoryFile, JsonOptions);
			string text2 = text + ".tmp";
			File.WriteAllText(text2, contents);
			File.Move(text2, text, overwrite: true);
		}
		catch (Exception ex)
		{
			AppDebug.LogD("作业历史保存失败: " + ex.Message.Split('\n')[0]);
		}
	}

	private static void TrimLocked()
	{
		while (_jobs.Count > MaxHistory)
		{
			int num = _jobs.FindIndex((VideoJob j) => j != _current && j.IsTerminal);
			if (num < 0)
			{
				break;
			}
			_jobs.RemoveAt(num);
		}
	}

	private sealed class ProgressSink : IProgress<(int pct, string msg)>
	{
		private readonly Action<int, string> _sink;

		public ProgressSink(Action<int, string> sink)
		{
			_sink = sink;
		}

		public void Report((int pct, string msg) value)
		{
			try
			{
				_sink(value.pct, value.msg);
			}
			catch
			{
			}
		}
	}
}
