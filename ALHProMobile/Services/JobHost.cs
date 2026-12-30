using System;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;
using Microsoft.Maui.ApplicationModel;

namespace ALHProMobile.Services;

public static class JobHost
{
	private sealed class Scope : IDisposable
	{
		private readonly string _name;

		private int _done;

		public Scope(string name)
		{
			_name = name;
		}

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _done, 1) != 0)
			{
				return;
			}
			bool flag;
			long session = 0L;
			lock (_gate)
			{
				if (_depth > 0)
				{
					_depth--;
				}
				flag = _depth == 0;
				if (flag)
				{
					// 在 JobHost 锁内完成“归零 → 通知服务按会话停止”，避免与紧接着的新任务 Begin 交错：
					// 旧任务的 Stop 只能停它自己的 session，且服务在 startForeground 履约前绝不接受外部 Stop。
					session = _session;
					_session = 0L;
					_stop = null;
					JobMetrics.StageChanged = null;
					_ready?.TrySetResult("已结束");
					_ready = null;
					_pending?.Dispose();
					_pending = null;
					Interlocked.Exchange(ref _stopping, 0);
					_title = "";
					StopHeartbeat();
					Pct = 0;
					Msg = "";
					try
					{
						JobForegroundService.StopForSession(session);
					}
					catch (Exception ex)
					{
						AppDebug.Log("前台服务停止失败: " + ex.Message);
					}
					JobPause.Reset();
				}
			}
			AppDebug.LogD($"[前台服务] 任务「{_name}」结束登记(剩余 {_depth} 个)");
			if (flag)
			{
				AppDebug.LogD("[保活·收尾] " + KeepAliveText);
			}
			RaiseChanged();
		}
	}

	private static int _depth;

	/// <summary>当前活跃任务组的会话 id；每次 _depth 0→1 时分配递增 id，用于隔离旧任务收尾/重拉与新任务。</summary>
	private static long _session;

	private static string _title = "";

	private static readonly object _gate = new object();

	public static string EtaText = "";

	private static string _unitStage = "";

	private static int _unitCur = -1;

	private static int _unitMax = -1;

	private static long _etaAt;

	private static Timer? _beat;

	private static long _flushing;

	private static long _lastNotify;
	private static bool _dirty;
	private static bool _controlChanged;
	private static Timer? _pending;
	private static TaskCompletionSource<string?>? _ready;
	private static long _stopping;

	internal static bool Stopping => Interlocked.Read(ref _stopping) != 0;
	internal static async Task RequireForegroundAsync(CancellationToken ct)
	{
		Task<string?> ready;
		lock (_gate) ready = _ready?.Task ?? throw new InvalidOperationException("任务已结束");
		string? error;
		try { error = await ready.WaitAsync(TimeSpan.FromSeconds(8), ct).ConfigureAwait(false); }
		catch (TimeoutException) { error = "未收到前台服务回执"; }
		ct.ThrowIfCancellationRequested();
		lock (_gate)
		{
			if (error != null || _ready?.Task != ready || !JobForegroundService.InForegroundState)
				throw new InvalidOperationException("无法启用后台保护，请回前台重试 " + error);
		}
	}

	internal static void Acknowledge(long session, string? error)
	{
		lock (_gate)
		{
			if (_session != session || session == 0) return;
			LastStartError = error;
			_ready?.TrySetResult(error);
			if (error == null && Reports > 0) ScheduleLocked(session);
		}
	}

	private static void ScheduleLocked(long owner)
	{
		if (owner == 0 || owner != _session || !JobForegroundService.InForegroundState) return;
		_dirty = true;
		int interval = JobMetrics.NotificationInterval(JobThrottle.Resumed, _controlChanged || JobPause.Paused || Stopping, Pct);
		long due = Math.Max(0, _lastNotify + interval - Environment.TickCount64);
		_pending ??= new Timer(_ =>
		{
			try { Flush(owner); }
			catch (Exception ex) { AppDebug.LogD("进度通知刷新失败 " + ex.GetType().Name); }
		}, null, Timeout.Infinite, Timeout.Infinite);
		_pending.Change(due, Timeout.Infinite);
	}

	internal static void NotifyControlChange(bool stopping = false)
	{
		lock (_gate)
		{
			if (_session == 0 || _depth == 0) return;
			if (stopping) Interlocked.Exchange(ref _stopping, _session);
			_controlChanged = true;
			ScheduleLocked(_session);
		}
	}

	internal static JobMetrics.ExportStats CurrentExport =>
		JobMetrics.Export(Environment.TickCount64, JobPause.TotalPausedMs);

	private static void Flush(long owner)
	{
		string text, detail;
		lock (_gate)
		{
			if (owner != _session || _depth == 0 || !_dirty || !JobForegroundService.InForegroundState) return;
			if (_flushing == owner) return;
			long now = Environment.TickCount64;
			if (now - _lastNotify < 1000) { ScheduleLocked(owner); return; }
			_dirty = false;
			_controlChanged = false;
			_lastNotify = now;
			bool paused = JobPause.Paused, stopping = Stopping;
			string title = CompactNotification.Format(_title, _unitStage, _unitCur, _unitMax, Pct, paused, stopping);
			(text, detail) = CompactNotification.WithExport(title, CurrentExport, paused, stopping);
			_flushing = owner;
		}
		try { JobForegroundService.Update(text, owner, detail); }
		finally
		{
			lock (_gate)
			{
				if (_flushing == owner) _flushing = 0;
				if (_dirty) ScheduleLocked(owner);
			}
		}
	}

	private static long _rearmAt;

	public static bool Busy
	{
		get
		{
			lock (_gate)
			{
				return _depth > 0;
			}
		}
	}

	public static string Title
	{
		get
		{
			lock (_gate)
			{
				return _title;
			}
		}
	}

	public static int Pct { get; private set; }

	public static string Msg { get; private set; } = "";

	internal static string LiveMessage
	{
		get
		{
			lock (_gate) return JobMetrics.LiveFrameMessage(Msg, _unitStage, _unitCur, _unitMax);
		}
	}

	public static int Reports { get; private set; }

	public static DateTime LastReportAt { get; private set; }

	public static string KeepAliveText
	{
		get
		{
			return $"前台服务 {(JobForegroundService.Attached ? "在" : "不在")} · 前台态 {(JobForegroundService.InForegroundState ? "是" : "否")} · 进度已报 {Reports} 次(最后 {At(LastReportAt)}) · 通知已刷 {JobForegroundService.NotifyCalls} 次(最后 {At(JobForegroundService.LastNotifyAt)}) · 持锁 {(JobForegroundService.WakeLockHeld ? "是" : "否")} · 当前 {(JobThrottle.Resumed ? "前台" : "后台")} · {JobThrottle.PowerStateText}" + ((JobForegroundService.LastFailure == null) ? "" : (" · ⚠ " + JobForegroundService.LastFailure));
			static string At(DateTime t)
			{
				if (!(t == DateTime.MinValue))
				{
					return t.ToString("HH:mm:ss");
				}
				return "从未";
			}
		}
	}

	public static string StateText => Msg + ((string.IsNullOrEmpty(EtaText) || SystemClock.ElapsedRealtime() - Interlocked.Read(ref _etaAt) > 20000) ? "" : (" · " + EtaText)) + " · " + JobThrottle.GearText + (string.IsNullOrEmpty(Title) ? "" : (" · " + Title));

	public static string? LastStartError { get; private set; }

	public static event Action? Changed;

	public static void SetEta(string text)
	{
		EtaText = text ?? "";
		Interlocked.Exchange(ref _etaAt, SystemClock.ElapsedRealtime());
	}

	public static void PushUnit(long cur, long max, string stage = "")
	{
		lock (_gate)
		{
			_unitStage = stage;
			_unitMax = max > 0 ? (int)Math.Min(max, int.MaxValue) : -1;
			_unitCur = max > 0 ? (int)Math.Clamp(cur, 0L, _unitMax) : -1;
			ScheduleLocked(_session);
		}
	}

	private static void RaiseChanged()
	{
		try
		{
			JobHost.Changed?.Invoke();
		}
		catch (Exception ex)
		{
			AppDebug.LogD("状态订阅方抛异常(已忽略): " + ex.Message.Split('\n')[0]);
		}
	}

	private static Action? _stop;
	private static long _timedOutSession;

	internal static void StopOnTimeout(long session)
	{
		lock (_gate)
		{
			if (session == 0 || session != _session || session == _timedOutSession) return;
			_timedOutSession = session;
		}
		AppDebug.Log("⚠ 系统前台服务时限已到，正在停止处理");
		StopFromNotification(session);
	}

	internal static void StopFromNotification(long session)
	{
		Action? stop;
		lock (_gate)
		{
			if (session == 0 || session != _session || _stopping == session) return;
			Interlocked.Exchange(ref _stopping, session);
			stop = _stop;
			ScheduleLocked(session);
		}
		// The callback only signals cancellation. History writes and CTS callbacks run off the service thread.
		try { stop?.Invoke(); }
		catch (Exception ex) { AppDebug.LogD("停止请求已过期 " + ex.Message); }
	}

	// MediaBatch owns the service until its final gallery write. A standalone
	// queue operation still gets its own cancellable scope.
	internal static IDisposable? BeginQueueItem(string title, Action stop, bool batchOwned)
	{
		lock (_gate)
		{
			if (_depth != 0 && batchOwned) return null;
			return Begin(title, stop);
		}
	}

	public static IDisposable Begin(string title, Action? stop = null)
	{
		lock (_gate)
		{
			if (_depth != 0) throw new InvalidOperationException("已有任务在处理，请等待当前任务完成");
			_session = JobForegroundService.NextSessionId();
			_depth = 1;
			_stop = stop;
			_ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
			_dirty = false;
			_controlChanged = false;
			_lastNotify = Environment.TickCount64 - 4000;
			JobMetrics.Reset(title);
			long owner = _session;
			JobMetrics.StageChanged = () => { lock (_gate) ScheduleLocked(owner); };
			_rearmAt = Environment.TickCount64;
			_title = title;
			JobPause.Reset();
			Msg = "开始…";
			Pct = 0;
			EtaText = "";
			Interlocked.Exchange(ref _etaAt, 0);
			_unitStage = "";
			_unitCur = -1;
			_unitMax = -1;
			Reports = 0;
			LastReportAt = DateTime.MinValue;
			StartHeartbeat();
			StartService(title, _session);
			AppDebug.LogD($"[前台服务] 登记任务「{title}」");
		}
		RaiseChanged();
		return new Scope(title);
	}

	private static void StartHeartbeat()
	{
		lock (_gate)
		{
			if (_beat != null)
			{
				return;
			}
			long owner = _session;
			long previousElapsed = SystemClock.ElapsedRealtime();
			long previousUptime = SystemClock.UptimeMillis();
			long previousPause = JobPause.TotalPausedMs, previousReports = 0;
			long sleepBase = previousElapsed - previousUptime;
			long lastRenewal = previousElapsed - JobMetrics.SleepRetryMs;
			int running = 0;
			_beat = new Timer(delegate
			{
				if (Interlocked.Exchange(ref running, 1) != 0) return;
				try
				{
					string? delay;
					long value;
					lock (_gate)
					{
						if (owner != _session || _depth == 0) return;
						long now = SystemClock.ElapsedRealtime(), awake = SystemClock.UptimeMillis();
						long pause = JobPause.TotalPausedMs;
						bool interrupted = JobPause.Paused || pause != previousPause || Stopping;
						delay = JobMetrics.HeartbeatGap(now - previousElapsed, awake - previousUptime, interrupted);
						bool renew = JobMetrics.ShouldRenewLock(now - previousElapsed, awake - previousUptime,
							interrupted, now - lastRenewal);
						(previousElapsed, previousUptime, previousPause) = (now, awake, pause);
						value = Reports - previousReports;
						previousReports = Reports;
						if (!JobForegroundService.InForegroundState) RearmService();
						else ScheduleLocked(owner);
						if (JobForegroundService.InForegroundState && !JobPause.Paused && !Stopping &&
							(renew || !JobForegroundService.WakeLockHeld))
						{
							lastRenewal = now;
							JobForegroundService.ResumeWakeLock(owner, renew);
						}
					}
					if (delay != null) AppDebug.LogD(delay);
					long elapsed = SystemClock.ElapsedRealtime(), uptime = SystemClock.UptimeMillis();
					AppDebug.LogD($"[保活] {KeepAliveText} · 控制 {(Stopping ? "正在停止" : JobPause.Paused ? $"暂停中 {JobPause.PausedSeconds:0} 秒" : "运行中")} · {CurrentExport.Tile} · 本段 +{value} 次 · {MemorySample()} session={owner} elapsedRealtime={elapsed} uptimeMillis={uptime} sleepMs={Math.Max(0, elapsed - uptime - sleepBase)} {JobMetrics.Snapshot(true)}");
				}
				catch
				{
				}
				finally { Volatile.Write(ref running, 0); }
			}, null, TimeSpan.FromSeconds(15.0), TimeSpan.FromSeconds(15.0));
		}
	}

	private static string MemorySample()
	{
		try
		{
			foreach (string line in System.IO.File.ReadLines("/proc/self/status"))
				if (line.StartsWith("VmRSS:", StringComparison.Ordinal)) return line.Trim();
		}
		catch { }
		return "RSS 未知";
	}

	private static void StopHeartbeat()
	{
		lock (_gate)
		{
			_beat?.Dispose();
			_beat = null;
		}
	}

	public static void Report(int pct, string msg)
	{
		lock (_gate)
		{
			if (_depth <= 0) return;
			Pct = Math.Clamp(pct, 0, 100);
			if (!string.IsNullOrEmpty(msg)) Msg = msg;
			Reports++;
			LastReportAt = DateTime.Now;
			if (!JobForegroundService.InForegroundState) RearmService();
			ScheduleLocked(_session);
		}
		RaiseChanged();
	}

	private static void RearmService()
	{
		lock (_gate)
		{
			if (_depth <= 0 || _session == 0L || _session == _timedOutSession || Stopping)
			{
				return;
			}
			if (JobForegroundService.InForegroundState)
			{
				return;
			}
			long tickCount = Environment.TickCount64;
			if (tickCount - _rearmAt < 30000)
			{
				return;
			}
			_rearmAt = tickCount;
			AppDebug.LogD("[保活] 前台服务不在了,尝试重新拉起");
			try
			{
				// 重拉沿用当前活跃会话 id：不能新建会话，否则收尾时对不上会话会留下孤儿前台服务/通知。
				JobForegroundService.Start(_title, _session);
				LastStartError = null;
			}
			catch (Exception ex)
			{
				AppDebug.LogD("[保活] 重新拉起失败(后台可能被限制): " + ex.GetType().Name);
			}
		}
	}

	public static async Task<bool> EnsureNotifyPermissionAsync()
	{
		_ = 1;
		try
		{
			PermissionStatus permissionStatus = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
			if (permissionStatus != PermissionStatus.Granted)
			{
				permissionStatus = await Permissions.RequestAsync<Permissions.PostNotifications>();
			}
			bool num = permissionStatus == PermissionStatus.Granted;
			if (!num)
			{
				AppDebug.Log("⚠ 通知权限未授予，通知栏可能看不到处理进度和停止操作");
			}
			return num;
		}
		catch (Exception ex)
		{
			AppDebug.LogD("通知权限查询失败(不影响处理):" + ex.Message.Split('\n')[0]);
			return false;
		}
	}

	public static bool IsBatteryExempt()
	{
		try
		{
			Context context = Android.App.Application.Context;
			return ((PowerManager)context.GetSystemService("power"))?.IsIgnoringBatteryOptimizations(context.PackageName) ?? false;
		}
		catch
		{
			return false;
		}
	}

	public static async Task RequestBatteryExemptionAsync()
	{
		Context context = Android.App.Application.Context;
		try
		{
			Intent intent = new Intent("android.settings.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS", Android.Net.Uri.Parse("package:" + context.PackageName));
			intent.AddFlags(ActivityFlags.NewTask);
			context.StartActivity(intent);
			AppDebug.LogAction("设置页:申请电池优化豁免");
		}
		catch (Exception ex)
		{
			AppDebug.LogD("申请电池优化豁免没打开,改开系统设置页: " + ex.Message.Split('\n')[0]);
			try
			{
				context.StartActivity(new Intent("android.settings.IGNORE_BATTERY_OPTIMIZATION_SETTINGS").AddFlags(ActivityFlags.NewTask));
			}
			catch (Exception ex2)
			{
				AppDebug.Log("⚠ 打不开电池优化设置: " + ex2.Message.Split('\n')[0]);
			}
		}
		await Task.CompletedTask;
	}

	private static void StartService(string title, long session)
	{
		try
		{
			JobForegroundService.Start(title, session);
			LastStartError = null;
		}
		catch (Exception ex)
		{
			LastStartError = ex.GetType().Name + ": " + ex.Message.Split('\n')[0];
			_ready?.TrySetResult(LastStartError);
			AppDebug.Log("⚠ 前台服务启动失败(后台可能被系统限速/挂起,建议保持应用在前台): " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
		}
	}
}
