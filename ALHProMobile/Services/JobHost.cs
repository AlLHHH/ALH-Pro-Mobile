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

		private bool _done;

		public Scope(string name)
		{
			_name = name;
		}

		public void Dispose()
		{
			if (_done)
			{
				return;
			}
			_done = true;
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
					_title = "";
					try
					{
						JobForegroundService.StopForSession(session);
					}
					catch (Exception ex)
					{
						AppDebug.Log("前台服务停止失败: " + ex.Message);
					}
				}
			}
			AppDebug.LogD($"[前台服务] 任务「{_name}」结束登记(剩余 {_depth} 个)");
			if (flag)
			{
				AppDebug.LogD("[保活·收尾] " + KeepAliveText);
				JobPause.Reset();
				StopHeartbeat();
				Pct = 0;
				Msg = "";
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

	private static int _unitCur = -1;

	private static int _unitMax = -1;

	private static long _barMille = -1L;

	private static int _lastPct = -1;

	private static DateTime _etaAt = DateTime.MinValue;

	private static Timer? _beat;

	private static long _beatSeen;

	private static DateTime _lastNotify = DateTime.MinValue;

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

	public static string StateText => Msg + ((string.IsNullOrEmpty(EtaText) || DateTime.Now - _etaAt > TimeSpan.FromSeconds(20.0)) ? "" : (" · " + EtaText)) + " · " + JobThrottle.GearText + (string.IsNullOrEmpty(Title) ? "" : (" · " + Title));

	public static string? LastStartError { get; private set; }

	public static event Action? Changed;

	public static void SetEta(string text)
	{
		EtaText = text ?? "";
		_etaAt = DateTime.Now;
	}

	public static void PushUnit(long cur, long max)
	{
		if (max > 0)
		{
			_unitCur = (int)((cur >= 0) ? Math.Min(cur, 2147483647L) : 0);
			_unitMax = (int)Math.Min(max, 2147483647L);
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

	internal static void StopFromNotification(long session)
	{
		Action? stop;
		lock (_gate) stop = session != 0 && session == _session ? _stop : null;
		try { stop?.Invoke(); }
		catch (Exception ex) { AppDebug.LogD("停止请求已过期 " + ex.Message); }
	}

	public static IDisposable Begin(string title, Action? stop = null)
	{
		bool flag;
		lock (_gate)
		{
			flag = ++_depth == 1;
			if (flag)
			{
				_session = JobForegroundService.NextSessionId();
				_stop = stop;
				// 新会话给重拉冷却一个起点，避免服务尚在 onStartCommand 履约的毫秒窗口内被 Report 重复重拉。
				_rearmAt = Environment.TickCount64;
			}
			_title = title;
			JobPause.Reset();
			Msg = "开始…";
			Pct = 0;
			EtaText = "";
			_etaAt = DateTime.MinValue;
			_unitCur = -1;
			_unitMax = -1;
			_barMille = -1L;
			_lastPct = -1;
			if (flag)
			{
				Reports = 0;
				LastReportAt = DateTime.MinValue;
				_beatSeen = 0L;
				StartHeartbeat();
			}
			AppDebug.LogD($"[前台服务] 登记任务「{title}」(当前 {_depth} 个进行中)");
			if (flag)
			{
				StartService(title, _session);
			}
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
			_beat = new Timer(delegate
			{
				try
				{
					long num = Reports;
					long value = num - _beatSeen;
					_beatSeen = num;
					AppDebug.LogD($"[保活] {KeepAliveText} · 本段 +{value} 次");
				}
				catch
				{
				}
			}, null, TimeSpan.FromSeconds(15.0), TimeSpan.FromSeconds(15.0));
		}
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
		if (_depth <= 0)
		{
			return;
		}
		Pct = Math.Clamp(pct, 0, 100);
		if (!string.IsNullOrEmpty(msg))
		{
			Msg = msg;
		}
		RaiseChanged();
		Reports++;
		LastReportAt = DateTime.Now;
		if (!JobForegroundService.InForegroundState)
		{
			RearmService();
		}
		int num = Volatile.Read(in _unitCur);
		int num2 = Volatile.Read(in _unitMax);
		long num3 = (long)Pct * 1000L + ((num2 > 0) ? Math.Clamp((long)num * 1000L / num2, 0L, 999L) : 0);
		if (Pct >= 100)
		{
			num3 = 100000L;
		}
		if (_lastPct >= 0 && Pct < _lastPct - 50)
		{
			_barMille = -1L;
		}
		_lastPct = Pct;
		if (num3 < _barMille)
		{
			num3 = _barMille;
		}
		else
		{
			_barMille = num3;
		}
		DateTime utcNow = DateTime.UtcNow;
		if (Pct < 100 && (utcNow - _lastNotify).TotalMilliseconds < 1000.0)
		{
			return;
		}
		_lastNotify = utcNow;
		try
		{
			JobForegroundService.Update(StateText, Pct, num3, 100000L);
		}
		catch
		{
		}
	}

	private static void RearmService()
	{
		lock (_gate)
		{
			if (_depth <= 0 || _session == 0L)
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
				AppDebug.Log("⚠ 通知权限未授予:前台服务通知不会显示,退到后台更容易被系统冻结");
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
			AppDebug.Log("⚠ 前台服务启动失败(后台可能被系统限速/挂起,建议保持应用在前台): " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
		}
	}
}
