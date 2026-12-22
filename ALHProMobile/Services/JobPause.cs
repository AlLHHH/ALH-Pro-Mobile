using System;
using System.Threading;

namespace ALHProMobile.Services;

public static class JobPause
{
	private static volatile bool _paused;

	private static long _pauseStart;

	private static long _pausedMs;

	private static readonly ManualResetEventSlim Gate = new ManualResetEventSlim(initialState: true);

	private static readonly object _sync = new object();

	public static bool Paused => _paused;

	public static double PausedSeconds
	{
		get
		{
			if (!_paused || _pauseStart <= 0)
			{
				return 0.0;
			}
			return (double)(Environment.TickCount64 - _pauseStart) / 1000.0;
		}
	}

	public static long TotalPausedMs
	{
		get { lock (_sync) return _pausedMs + (_paused ? Environment.TickCount64 - _pauseStart : 0); }
	}

	public static void Set(bool paused)
	{
		bool flag;
		lock (_sync)
		{
			flag = paused != _paused;
			if (flag)
			{
				_paused = paused;
				if (paused)
				{
					_pauseStart = Environment.TickCount64;
					Gate.Reset();
				}
				else
				{
					if (_pauseStart > 0)
					{
						_pausedMs += Environment.TickCount64 - _pauseStart;
						_pauseStart = 0L;
					}
					Gate.Set();
				}
			}
		}
		if (flag)
		{
			// Paused workers stop reporting frames. Refresh without waiting for a heartbeat.
			JobHost.NotifyControlChange();
			if (paused)
			{
				JobHost.SetEta("");
				JobForegroundService.PauseWakeLock();
			}
			else
			{
				JobForegroundService.ResumeWakeLock();
			}
		}
	}

	public static void Reset()
	{
		Set(paused: false);
	}

	public static void Wait(CancellationToken ct)
	{
		if (_paused)
		{
			while (_paused)
			{
				ct.ThrowIfCancellationRequested();
				Gate.Wait(50);
				ct.ThrowIfCancellationRequested();
			}
		}
	}
}
