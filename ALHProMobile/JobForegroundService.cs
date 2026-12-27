using System;
using System.Threading;
using ALHProMobile.Services;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using AndroidX.Core.App;
using Java.Lang;

namespace ALHProMobile;

/// <summary>
/// 前台任务保活服务（仅负责处理期间的前台通知 + WakeLock）。
///
/// 生命周期约束（Android 12+ / 14 实测）：
///   · startForegroundService() 之后必须在超时前调用 startForeground()；更关键的是，
///     在 startForeground() 履约完成前调用 stopService()/stopSelf() 会让 ActiveServices
///     bringDownServiceLocked() 直接抛 ForegroundServiceDidNotStartInTimeException。
///     短作业（模型缺失约 0.6s 失败）或马上取消时，旧实现“外部 StopService”正好落在这个窗口里。
///   · 因此：启动请求只带 session 身份交给服务；外部 JobHost 只更新“当前想要的 session”
///     （JobForegroundService.Start(title, session) / StopForSession(session)），
///     绝不在履约前 stopService。服务在 onStartCommand 第一件事就是 startForeground()；
///     履约后再看该 session 是否仍是当前会话：是则进入前台并持锁，否则立刻安全 stopSelfResult(startId) 收尾。
///   · 连续启动/旧任务收尾用 session + startId 双重校验：旧 session 的 Stop 不会停掉新 session，
///     StopSelfResult(lastStartId) 在有更新的 start 请求时会被系统拒绝；旧实例的 OnDestroy 也不会
///     清掉新实例的 _self/WakeLock/通知。
///   · 旧任务身份不匹配时不会误停新任务；WakeLock 只在当前活跃会话成功进入前台后获取，
///     并在停止请求/OnDestroy/TryStop 时释放，防止泄漏。
/// </summary>
[Service(Name = "com.alhhh.alhpro.JobForegroundService", Exported = false, Label = "ALH Pro 处理任务")]
public class JobForegroundService : Service
{
	public const string ChannelId = "alh_pro_job";

	/// <summary>Intent extra：区分连续任务/重拉的会话身份。</summary>
	internal const string ExtraSession = "alh_job_session";

	private const int NotificationId = 4101;

	private static readonly object Gate = new object();

	private static JobForegroundService? _self;

	private static string _title = "处理中";

	private static PowerManager.WakeLock? _wl;

	/// <summary>JobHost 当前希望保持前台运行的会话 id；0 表示当前没有任何活跃任务。</summary>
	private static long _desiredSession;

	/// <summary>服务通知/统计计数所属的会话，用于区分新任务与同会话重拉。</summary>
	private static long _statsSession;

	private static long _sessionSeq;

	/// <summary>startForeground 履约标记（仅针对当前服务的 onStartCommand）。</summary>
	private bool _promoted;

	private long _promotedSession;

	private int _lastStartId;

	public static bool WakeLockHeld
	{
		get
		{
			lock (Gate)
			{
				return _wl?.IsHeld ?? false;
			}
		}
	}

	public static bool Attached
	{
		get
		{
			lock (Gate)
			{
				return _self != null;
			}
		}
	}

	private static volatile bool _inForeground;
	public static bool InForegroundState { get => _inForeground; private set => _inForeground = value; }

	public static int NotifyCalls { get; private set; }

	public static DateTime LastNotifyAt { get; private set; }

	public static string? LastFailure { get; private set; }

	public override IBinder? OnBind(Intent? intent)
	{
		return null;
	}

	public override void OnCreate()
	{
		base.OnCreate();
		lock (Gate)
		{
			_self = this;
		}
		EnsureChannel(this);
	}

	public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
	{
		long session = 0L;
		try
		{
			session = intent?.GetLongExtra(ExtraSession, 0L) ?? 0L;
		}
		catch
		{
			session = 0L;
		}

		// 第一步、也是唯一必须无条件完成的事：立刻调用 startForeground() 清掉系统的 fgRequired 义务。
		// 哪怕作业已在 0.6s 内失败、已取消或已是旧会话，也必须先履约再安全自停，绝不把异常吞掉后留待系统超时崩溃。
		Exception? promoteError = null;
		bool promoted = PromoteToForeground(ref promoteError);
		if (!promoted)
		{
			string reason = (promoteError != null) ? shortMsg(promoteError) : "未知错误";
			lock (Gate)
			{
				// A rejected stale start must not stop a newer healthy owner.
				if (!ReferenceEquals(_self, this)) return StartCommandResult.NotSticky;
				if (InForegroundState && _desiredSession != 0 && _promotedSession == _desiredSession)
				{
					_lastStartId = startId;
					return StartCommandResult.NotSticky;
				}
				if (_desiredSession == session)
				{
					InForegroundState = false;
					LastFailure = "没能进入前台态:" + reason;
					ReleaseWakeLockLocked();
				}
			}
			JobHost.Acknowledge(session, reason);
			// Both promotion attempts have failed. Stop only this start request.
			StopRequest(startId);
			AppDebug.Log("⚠ 前台服务未能进入前台状态:后台可能被系统冻结,请保持应用在前台。" + reason);
			return StartCommandResult.NotSticky;
		}

		bool active = false;
		bool stopNow = false;
		lock (Gate)
		{
			_self = this;
			_promoted = true;
			_lastStartId = startId;
			// A late duplicate must not demote a newer already promoted owner.
			if (InForegroundState && _desiredSession != 0 && _promotedSession == _desiredSession)
				session = _desiredSession;
			_promotedSession = session;
			if (session != 0L && _desiredSession == session)
			{
				InForegroundState = true;
				LastFailure = null;
				active = true;
			}
			else
			{
				InForegroundState = false;
				// 已取消（desired=0）或同会话重拉的旧 start：履约后安全自停。
				// 若 desired 是另一个更新的非零会话，则等待它的 start 命令来更新通知，不在这里停掉。
				if (_desiredSession == 0L)
				{
					stopNow = true;
				}
			}
		}

		if (active)
		{
			AppDebug.LogD("[保活] 前台服务已进入前台态 " + (OperatingSystem.IsAndroidVersionAtLeast(35) ? "mediaProcessing" : OperatingSystem.IsAndroidVersionAtLeast(34) ? "specialUse" : "兼容模式"));
			AcquireWakeLock();
			JobHost.Acknowledge(session, null);
		}
		else if (stopNow)
		{
			AppDebug.LogD("[保活] 会话已结束/取消,前台履约完成后立即收尾");
			TryStopIfNoDemand();
		}
		else
		{
			AppDebug.LogD("[保活] 前台履约完成,等待新会话启动命令");
		}
		return StartCommandResult.NotSticky;
	}

	private bool PromoteToForeground(ref Exception? error)
	{
		using Notification? primary = BuildStartupNotification();
		Exception? firstError = null;
		if (primary != null && TryStartForeground(primary, out firstError))
		{
			return true;
		}
		// 主通知被系统拒绝（例如极端情况下自定义资源/样式异常）时，用内置兜底图标的最小通知再履约一次。
		using Notification? fallback = BuildMinimalNotification();
		Exception? secondError = null;
		if (fallback != null && !ReferenceEquals(fallback, primary) && TryStartForeground(fallback, out secondError))
		{
			return true;
		}
		error = secondError ?? firstError;
		return false;
	}

	private bool TryStartForeground(Notification notification, out Exception? error)
	{
		error = null;
		try
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(35))
			{
				// ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROCESSING, added in SDK 35.
				// Never bypass a media-processing timeout by switching to specialUse.
				StartForeground(NotificationId, notification, (ForegroundService)0x2000);
			}
			else if (OperatingSystem.IsAndroidVersionAtLeast(34))
			{
				StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
			}
			else
			{
				StartForeground(NotificationId, notification);
			}
			return true;
		}
		catch (Exception ex)
		{
			error = ex;
			return false;
		}
	}

	private Notification? BuildStartupNotification()
	{
		try
		{
			return MakeNotification(this, null);
		}
		catch (Exception ex)
		{
			try
			{
				AppDebug.Log("通知构建失败(改发最小通知):" + shortMsg(ex));
			}
			catch
			{
			}
			return null;
		}
	}

	private Notification? BuildMinimalNotification()
	{
		try
		{
			string title;
			lock (Gate)
			{
				title = _title;
			}
			return new NotificationCompat.Builder(this, ChannelId)
				.SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)
				.SetSmallIcon(JobNotificationIcons.FallbackSmallIconResId)
				.SetContentTitle(ALHProMobile.Services.CompactNotification.Activity(title) + " 准备中")
				.SetOngoing(true)
				.SetOnlyAlertOnce(true)
				.SetShowWhen(false)
				.SetProgress(100, 0, true)
				.Build();
		}
		catch
		{
			return null;
		}
	}

	// net8-android 的 API 34 引用没有完整的两个 Java 回调，显式导出两个重载。
	[Java.Interop.Export("onTimeout")]
	public void OnTimeout(int startId)
	{
		long session;
		lock (Gate)
		{
			if (!ReferenceEquals(_self, this) || startId != _lastStartId || !_promoted) return;
			session = _promotedSession;
			_promoted = false;
			InForegroundState = false;
			ReleaseWakeLockLocked();
			if (_desiredSession == session) _desiredSession = 0;
		}
		try { JobHost.StopOnTimeout(session); }
		finally { StopRequest(startId); }
	}

	[Java.Interop.Export("onTimeout")]
	public void OnTimeout(int startId, int serviceType) => OnTimeout(startId);

	public override void OnDestroy()
	{
		bool owner;
		int notifyCalls = 0;
		lock (Gate)
		{
			owner = ReferenceEquals(_self, this);
			if (owner)
			{
				_self = null;
				InForegroundState = false;
				LastFailure = null;
				notifyCalls = NotifyCalls;
				_promoted = false;
				ReleaseWakeLockLocked();
				// 只丢弃通知图标缓存引用（不回收 Bitmap，防止通知栏仍持有旧图），下次任务重新解析/加载。
				JobNotificationIcons.Reset();
				try
				{
					StopForeground(StopForegroundFlags.Remove);
				}
				catch
				{
				}
				try
				{
					NotificationManager.FromContext(this)?.Cancel(NotificationId);
				}
				catch
				{
				}
			}
		}
		if (owner)
		{
			try
			{
				AppDebug.LogD($"[保活] 前台服务已停止(本次共刷新通知 {notifyCalls} 次)");
			}
			catch
			{
			}
		}
		base.OnDestroy();
	}

	/// <summary>
	/// 只有当前实例已履约、且已没有任何前台会话需求时才自停；用 StopSelfResult(lastStartId) 保证
	/// 如果系统里已经有更新的 start 请求排队，不会被这次停止误杀（那会导致 fgRequired 未清而崩溃）。
	/// </summary>
	private void TryStopIfNoDemand()
	{
		int startId;
		lock (Gate)
		{
			if (!ReferenceEquals(_self, this) || !_promoted || _desiredSession != 0L)
			{
				return;
			}
			startId = _lastStartId;
			InForegroundState = false;
			ReleaseWakeLockLocked();
		}
		StopRequest(startId);
	}

	private void StopRequest(int startId)
	{
		try
		{
			StopSelfResult(startId);
		}
		catch (Exception ex)
		{
			try
			{
				AppDebug.LogD("[保活] 停止前台服务失败: " + shortMsg(ex));
			}
			catch
			{
			}
		}
	}

	private void AcquireWakeLock(long owner = 0, bool renew = false)
	{
		try
		{
			lock (Gate)
			{
				if (!ReferenceEquals(_self, this) || !_promoted || !InForegroundState || _desiredSession == 0L || _promotedSession != _desiredSession)
				{
					return;
				}
				if (JobPause.Paused || JobHost.Stopping || (owner != 0 && owner != _desiredSession)) return;
				PowerManager.WakeLock? existing = _wl;
				if (!renew && existing != null && existing.IsHeld)
				{
					return;
				}
				PowerManager? powerManager = (PowerManager?)GetSystemService("power");
				if (powerManager == null)
				{
					AppDebug.Log("⚠ 拿不到 PowerManager,灭屏后处理可能被挂起");
					return;
				}
				PowerManager.WakeLock? wakeLock = powerManager.NewWakeLock(WakeLockFlags.Partial, "alh:job");
				if (wakeLock == null)
				{
					AppDebug.Log("⚠ WakeLock 建不起来,灭屏后处理会被挂起");
					return;
				}
				// Keep the previous lock alive if Android refuses the replacement.
				try
				{
					wakeLock.SetReferenceCounted(false);
					wakeLock.Acquire();
					if (!wakeLock.IsHeld) throw new InvalidOperationException("系统未授予唤醒锁");
				}
				catch
				{
					ReleaseLock(wakeLock);
					throw;
				}
				_wl = wakeLock;
				ReleaseLock(existing);
				AppDebug.LogD(renew ? "[保活] 检测到设备休眠，已重新申请 Partial WakeLock" :
					"[保活] 已持 Partial WakeLock(降低熄屏挂起风险)");
			}
		}
		catch (Exception ex)
		{
			try
			{
				AppDebug.Log("⚠ 申请 WakeLock 失败(灭屏后处理会被挂起):" + shortMsg(ex));
			}
			catch
			{
			}
		}
	}

	private static void ReleaseWakeLockLocked()
	{
		var previous = _wl;
		_wl = null;
		ReleaseLock(previous);
	}

	private static void ReleaseLock(PowerManager.WakeLock? wl)
	{
		if (wl == null) return;
		try
		{
			if (wl.IsHeld)
			{
				wl.Release();
				AppDebug.LogD("[保活] 已释放 WakeLock");
			}
		}
		catch (Exception ex)
		{
			try
			{
				AppDebug.Log("释放 WakeLock 失败: " + shortMsg(ex));
			}
			catch
			{
			}
		}
		finally
		{
			try { wl.Dispose(); } catch (Exception) { }
		}
	}

	public static void PauseWakeLock()
	{
		lock (Gate)
		{
			if (JobPause.Paused) ReleaseWakeLockLocked();
		}
	}

	public static void ResumeWakeLock(long owner = 0, bool renew = false)
	{
		JobForegroundService? self;
		lock (Gate)
		{
			if (!InForegroundState || _desiredSession == 0L)
			{
				return;
			}
			self = _self;
			if (self == null || !self._promoted || self._promotedSession != _desiredSession)
			{
				return;
			}
		}
		self.AcquireWakeLock(owner, renew);
	}

	internal static long NextSessionId()
	{
		lock (Gate)
		{
			_sessionSeq++;
			return _sessionSeq;
		}
	}

	/// <summary>兼容旧签名：为独立调用方分配新的会话 id 后启动。</summary>
	public static void Start(string title)
	{
		Start(title, NextSessionId());
	}

	public static void Start(string title, long session)
	{
		if (session == 0L)
		{
			session = NextSessionId();
		}
		Context context = Android.App.Application.Context;
		EnsureChannel(context);
		Intent intent = new Intent(context, Class.FromType(typeof(JobForegroundService)));
		intent.PutExtra(ExtraSession, session);
		lock (Gate)
		{
			if (_desiredSession == session && InForegroundState && _self != null)
			{
				// 同会话已经在前台态（例如 Report 触发的迟到重拉与 OnStartCommand 竞争）：无需重复 StartForegroundService。
				return;
			}
			// 旧会话迟到的启动请求不能覆盖更新的会话。
			if (_desiredSession != 0L && session < _desiredSession)
			{
				return;
			}
			_desiredSession = session;
			_title = (string.IsNullOrWhiteSpace(title) ? "处理中" : title);
			if (_statsSession != session)
			{
				_statsSession = session;
				NotifyCalls = 0;
				LastNotifyAt = DateTime.MinValue;
				LastFailure = null;
			}
			InForegroundState = false;
			// 新任务开始时清掉上一轮的通知图标缓存（每次进度刷新复用同一份图标，避免重复解码/光栅化）。
			JobNotificationIcons.Reset();
		}
		try
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(26))
			{
				context.StartForegroundService(intent);
			}
			else
			{
				context.StartService(intent);
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 请求启动前台服务失败:" + shortMsg(ex));
			JobForegroundService? self = null;
			lock (Gate)
			{
				if (_desiredSession == session)
				{
					// 启动请求没有成功（如后台被限制）：撤销该会话的前台需求，避免留下陈旧期望。
					_desiredSession = 0L;
					InForegroundState = false;
					ReleaseWakeLockLocked();
					self = _self;
				}
			}
			if (self != null)
			{
				self.TryStopIfNoDemand();
			}
			throw;
		}
	}

	/// <summary>只停止指定会话：旧任务收尾时不能误停已经启动的新会话。</summary>
	public static void StopForSession(long session)
	{
		if (session == 0L)
		{
			return;
		}
		JobForegroundService? self;
		lock (Gate)
		{
			if (_desiredSession != session)
			{
				return;
			}
			_desiredSession = 0L;
			InForegroundState = false;
			ReleaseWakeLockLocked();
			self = _self;
		}
		self?.TryStopIfNoDemand();
	}

	/// <summary>兼容旧调用：停止当前任何活跃会话；绝不直接 context.StopService（避免履约前被系统带 down）。</summary>
	public static void Stop()
	{
		JobForegroundService? self;
		lock (Gate)
		{
			_desiredSession = 0L;
			InForegroundState = false;
			ReleaseWakeLockLocked();
			self = _self;
		}
		self?.TryStopIfNoDemand();
	}

	public static void Update(string stateText, long owner, string? detail = null)
	{
		JobForegroundService? self;
		bool ready;
		lock (Gate)
		{
			self = _self;
			if (self == null)
			{
				NoteFailureLocked("服务未挂载,通知刷新被丢弃");
				return;
			}
			ready = (owner == 0 || owner == _desiredSession) && self._promoted && InForegroundState && _desiredSession != 0L && self._promotedSession == _desiredSession;
		}
		if (!ready)
		{
			// 服务正在履约/收尾，通知尚不可用；不记永久失败，下一次进度刷新会再试。
			return;
		}
		try
		{
			NotificationManager? manager = NotificationManager.FromContext(self);
			if (manager == null)
			{
				lock (Gate)
				{
					NoteFailureLocked("通知服务不可用,通知刷新被丢弃");
				}
				return;
			}
			using var notification = MakeNotification(self, stateText, detail);
			lock (Gate)
			{
				// Building a notification can outlive StopForSession or OnDestroy.
				if (!ReferenceEquals(self, _self) || !self._promoted || !InForegroundState ||
					_desiredSession == 0 || self._promotedSession != _desiredSession ||
					(owner != 0 && owner != _desiredSession)) return;
				manager.Notify(NotificationId, notification);
				NotifyCalls++;
				LastNotifyAt = DateTime.Now;
			}
		}
		catch (Exception ex)
		{
			lock (Gate)
			{
				NoteFailureLocked("Notify 抛异常:" + shortMsg(ex));
			}
		}
	}

	private static void NoteFailureLocked(string why)
	{
		if (!(LastFailure == why))
		{
			LastFailure = why;
			try
			{
				AppDebug.LogD("[保活] " + why);
			}
			catch
			{
			}
		}
	}

	private static void EnsureChannel(Context ctx)
	{
		try
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(26))
			{
				NotificationManager notificationManager = NotificationManager.FromContext(ctx);
				NotificationChannel notificationChannel = notificationManager.GetNotificationChannel("alh_pro_job");
				if (notificationChannel == null)
				{
					notificationChannel = new NotificationChannel("alh_pro_job", "处理进度", NotificationImportance.Low)
					{
						Description = "视频/超分处理期间的常驻进度,处理结束自动消失"
					};
					notificationChannel.SetShowBadge(false);
					notificationManager.CreateNotificationChannel(notificationChannel);
				}
			}
		}
		catch (System.Exception ex)
		{
			AppDebug.Log("通知渠道创建失败(不影响处理):" + shortMsg(ex));
		}
	}

	// Progress and completion must return to the same singleTop launcher.
	internal static PendingIntent OpenApp(Context ctx)
	{
#if FLUTTER_UI
		using var intent = new Intent(Intent.ActionMain)
			.SetClassName(ctx, "com.alhhh.alhpro.FlutterHome")
			.AddCategory(Intent.CategoryLauncher);
#else
		using var intent = new Intent(ctx, typeof(MainActivity));
#endif
		intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
		return PendingIntent.GetActivity(ctx, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
	}

	private static Notification MakeNotification(Context ctx, string? stateText, string? detail = null)
	{
		string line = stateText ?? ALHProMobile.Services.CompactNotification.Activity(_title) + " 准备中";
		NotificationCompat.Builder builder = new NotificationCompat.Builder(ctx, "alh_pro_job")
			.SetSmallIcon(JobNotificationIcons.GetSmallIconResId(ctx))
			.SetContentTitle(line)
			.SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)
			.SetOngoing(true)
			.SetOnlyAlertOnce(true)
			.SetShowWhen(false);
		if (!string.IsNullOrEmpty(detail)) builder.SetContentText(detail);
		try
		{
			builder.SetContentIntent(OpenApp(ctx));
			long session = Interlocked.Read(ref _desiredSession);
			if (session != 0)
			{
				var stop = new Intent(ctx, typeof(StopJobReceiver)).PutExtra(ExtraSession, session);
				builder.AddAction(JobNotificationIcons.FallbackSmallIconResId, "停止",
					PendingIntent.GetBroadcast(ctx, unchecked((int)session), stop, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));
			}
		}
		catch
		{
		}
		return builder.Build();
	}

	private static string shortMsg(System.Exception ex)
	{
		return ex.Message.Split('\n')[0];
	}
}
