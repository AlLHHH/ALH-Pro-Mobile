using System;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.OS;

namespace ALHProMobile.Services;

public static class JobThrottle
{
	public static volatile bool Resumed = true;

	private static double _lastFrameMs;

	private static double _sleptMs;

	private static double _carryMs;
	private static bool _lastVisible;

	private static string? _gearText;

	private static readonly double[] _win = new double[8];

	private static int _winI;

	private static int _winN;

	private static double _head = -1.0;

	private static long _headAt;

	private static volatile int _gear = 2;
	internal static void SetGear(int value) => _gear = Math.Clamp(value, 1, 3);
	internal static int ActiveGear => _gear;
	private static string _loggedGear = "";

	public static string GearText
	{
		get
		{
			return _gearText ?? AppSettings.PerfGearName(AppSettings.PerfGear);
		}
		private set
		{
			_gearText = value;
		}
	}

	public static string PowerStateText
	{
		get
		{
			try
			{
				PowerManager powerManager = Pm();
				if (powerManager == null)
				{
					return "电源状态未知";
				}
				return "屏幕 " + (powerManager.IsInteractive ? "亮" : "灭") + " · 省电 " + (powerManager.IsPowerSaveMode ? "开" : "关");
			}
			catch
			{
				return "电源状态未知";
			}
		}
	}

	public static void ReportFrameMs(double ms)
	{
		if (!(ms <= 0.0) && !double.IsNaN(ms) && !(ms > 300000.0))
		{
			double num = ms - _sleptMs;
			_sleptMs = 0.0;
			if (num < 1.0)
			{
				num = 1.0;
			}
			_win[_winI] = num;
			_winI = (_winI + 1) % _win.Length;
			if (_winN < _win.Length)
			{
				_winN++;
			}
			double num2 = 0.0;
			for (int i = 0; i < _winN; i++)
			{
				num2 += _win[i];
			}
			_lastFrameMs = num2 / (double)_winN;
		}
	}

	public static async Task WaitAsync(CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		_sleptMs = 0;
		bool visible = Resumed;
		int gear = ActiveGear;
		int delay = DelayForWork(gear, visible, _lastFrameMs);
		while (delay > 0 && visible == Resumed && gear == ActiveGear)
		{
			int slice = Math.Min(100, delay);
			await Task.Delay(slice, ct).ConfigureAwait(false);
			_sleptMs += slice;
			delay -= slice;
		}
	}

	// Called outside the ncnn lock on the image/video worker, never on the UI thread.
	internal static void AfterTile(int gear, double elapsedMs, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		bool visible = Resumed;
		int atStart = ActiveGear;
		int delay = DelayForWork(gear, visible, elapsedMs);
		while (delay > 0 && visible == Resumed && atStart == ActiveGear)
		{
			int slice = Math.Min(100, delay);
			if (ct.WaitHandle.WaitOne(slice)) ct.ThrowIfCancellationRequested();
			delay -= slice;
		}
	}

	private static int DelayForWork(int gear, bool visible, double ms)
	{
		// Full speed bypasses both thermal sensors and application throttling.
		double head = gear >= 3 ? -1 : Headroom();
		double ratio = ThrottlePolicy.Ratio(visible, gear, head);
		string state = visible ? "前台" : "后台";
		string text = ratio > 0
			? $"{state}{(head is >= 0 and < .30 ? "温控" : "让速")} · 等待 {ratio:P0}"
			: state + "全速";
		_gearText = text;
		if (_loggedGear != text)
		{
			_loggedGear = text;
			AppDebug.LogD($"[速率] {text} · {AppSettings.PerfGearName(gear)}");
		}
		if (_lastVisible != visible) _carryMs = 0;
		_lastVisible = visible;
		return ThrottlePolicy.PacedDelay(visible, gear, head, ms, ref _carryMs);
	}

	internal static void ResetSamples()
	{
		_gear = AppSettings.PerfGear;
		_lastFrameMs = _sleptMs = _carryMs = 0;
		_winI = _winN = 0;
		_loggedGear = "";
		_gearText = null;
	}

	private static readonly object ThermalLock = new();
	private static double _precise = -1;
	private static long _preciseAt;

	private static double Headroom()
	{
		lock (ThermalLock)
		{
			long now = System.Environment.TickCount64;
			if (_headAt != 0 && now - _headAt < 2000) return _head;
			_headAt = now;
			if (_preciseAt == 0 || now - _preciseAt >= 10000)
			{
				_preciseAt = now;
				_precise = ReadPrecise();
			}
			double coarse = ReadCoarse();
			return _head = _precise < 0 ? coarse : coarse < 0 ? _precise : Math.Min(coarse, _precise);
		}
	}

	private static PowerManager? Pm()
	{
		return Android.App.Application.Context.GetSystemService("power") as PowerManager;
	}

	private static double ReadPrecise()
	{
		if (!OperatingSystem.IsAndroidVersionAtLeast(30))
		{
			return -1.0;
		}
		try
		{
			PowerManager powerManager = Pm();
			if (powerManager == null)
			{
				return -1.0;
			}
			double num = powerManager.GetThermalHeadroom(0);
			return ThrottlePolicy.Remaining(num);
		}
		catch
		{
			return -1.0;
		}
	}

	private static double ReadCoarse()
	{
		if (!OperatingSystem.IsAndroidVersionAtLeast(29))
		{
			return -1.0;
		}
		try
		{
			PowerManager powerManager = Pm();
			if (powerManager == null)
			{
				return -1.0;
			}
			return FromStatus((int)powerManager.CurrentThermalStatus);
		}
		catch
		{
			return -1.0;
		}
	}

	private static double FromStatus(int status)
	{
		switch (status)
		{
		case 0:
		case 1:
			return 0.8;
		case 2:
			return 0.45;
		case 3:
			return 0.15;
		case 4:
		case 5:
		case 6:
			return 0.0;
		default:
			return -1.0;
		}
	}
}
