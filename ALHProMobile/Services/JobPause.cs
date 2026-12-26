using System;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

public static class JobPause
{
	private static volatile TaskCompletionSource? _resume;

	private static long _pauseStart;

	private static long _pausedMs;

	private static readonly object _sync = new object();

	public static bool Paused => _resume != null;

	public static double PausedSeconds
	{
		get
		{
			lock (_sync) return Paused ? (Environment.TickCount64 - _pauseStart) / 1000.0 : 0;
		}
	}

	public static long TotalPausedMs
	{
		get { lock (_sync) return _pausedMs + (Paused ? Environment.TickCount64 - _pauseStart : 0); }
	}

	public static void Set(bool paused) => SetCore(paused, reset: false);

	private static void SetCore(bool paused, bool reset)
	{
		long durationMs = 0;
		lock (_sync)
		{
			if (paused == Paused) return;
			if (paused)
			{
				_pauseStart = Environment.TickCount64;
				_resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			}
			else
			{
				var previous = _resume!;
				durationMs = Environment.TickCount64 - _pauseStart;
				_pausedMs += durationMs;
				_resume = null;
				previous.TrySetResult();
			}
		}
		JobHost.NotifyControlChange();
		AppDebug.LogD(paused ? "[任务控制] 已暂停，等待继续或停止" :
			$"[任务控制] {(reset ? "清除暂停状态" : "已继续")} · 本次暂停 {durationMs} ms");
		if (Paused)
		{
			JobHost.SetEta("");
			JobForegroundService.PauseWakeLock();
		}
		else JobForegroundService.ResumeWakeLock();
	}

	public static void Reset()
	{
		SetCore(paused: false, reset: true);
	}

	public static void Wait(CancellationToken ct)
	{
		// A separate signal per pause avoids racing Reset against earlier waiters.
		ct.ThrowIfCancellationRequested();
		while (_resume is { } resume)
		{
			resume.Task.Wait(ct);
			ct.ThrowIfCancellationRequested();
		}
	}
}
