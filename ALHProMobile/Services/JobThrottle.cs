using System;
using System.Globalization;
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

	private static string? _gearText;

	private static readonly double[] _win = new double[8];

	private static int _winI;

	private static int _winN;

	private static bool _latched;

	private static bool _useCoarse;

	private static double _head = -1.0;

	private static long _headAt;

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
		if (!(ms <= 0.0) && !double.IsNaN(ms) && !(ms > 30000.0))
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
		double head = Headroom();
		LogGearIfChanged(head);
		double ms = BackoffMs(head);
		if (ms <= 0.0)
		{
			_sleptMs = 0.0;
			return;
		}
		try
		{
			await Task.Delay((int)ms, ct).ConfigureAwait(continueOnCapturedContext: false);
			_sleptMs = ms;
		}
		catch (System.OperationCanceledException)
		{
			throw;
		}
		catch
		{
		}
	}

	private static double BackoffMs(double head)
	{
		int perfGear = AppSettings.PerfGear;
		double num = BackoffRatio(perfGear, head);
		if (num <= 0.0)
		{
			return 0.0;
		}
		if (_lastFrameMs <= 0.0)
		{
			return 0.0;
		}
		double num2 = _lastFrameMs * num;
		if (num2 < 120.0)
		{
			return 0.0;
		}
		return Math.Min(num2, (perfGear <= 1) ? 2000 : 1200);
	}

	private static double BackoffRatio(int gear, double head)
	{
		if (Resumed)
		{
			return 0.0;
		}
		if (gear >= 3)
		{
			return 0.0;
		}
		if (gear <= 1)
		{
			return 1.0;
		}
		return Ratio(head);
	}

	private static double Ratio(double head)
	{
		if (!(head < 0.0))
		{
			if (!(head >= 0.6))
			{
				if (head >= 0.3)
				{
					return 0.15;
				}
				return 0.4;
			}
			return 0.0;
		}
		return 0.0;
	}

	private static double Headroom()
	{
		long tickCount = System.Environment.TickCount64;
		if (_head >= 0.0 && tickCount - _headAt < 5000)
		{
			return _head;
		}
		double num = (_useCoarse ? ReadCoarse() : ReadPrecise());
		if (num < 0.0 && !_latched)
		{
			_useCoarse = true;
			num = ReadCoarse();
		}
		if (num >= 0.0)
		{
			_latched = true;
			_head = num;
			_headAt = tickCount;
		}
		else if (tickCount - _headAt > 60000)
		{
			_head = -1.0;
		}
		return _head;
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
			return (double.IsNaN(num) || num < 0.0) ? (-1.0) : Math.Min(1.0, num);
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

	private static void LogGearIfChanged(double head)
	{
		int perfGear = AppSettings.PerfGear;
		double num = BackoffRatio(perfGear, head);
		double num2 = BackoffMs(head);
		string text2 = (GearText = ((num2 > 0.0) ? ((perfGear <= 1) ? "后台降速(保守档)" : $"后台降速 {(int)Math.Round(num * 100.0)}%({((head >= 0.3) ? "接近降频点" : "机身已热")})") : ((!Resumed && num > 0.0) ? ((_lastFrameMs <= 0.0) ? "全速(还没测到帧耗时)" : "全速(单帧耗时太短,无需让路)") : ((!Resumed && perfGear >= 3) ? "全速(已选全速档)" : ((!Resumed && head < 0.0) ? "全速(无法读取散热余量)" : (Resumed ? ((head >= 0.0 && head < 0.3) ? "全速(机身已热,系统正在降频)" : "全速") : "全速(后台·散热余量充足)"))))));
		if (!(text2 == _loggedGear))
		{
			_loggedGear = text2;
			AppDebug.LogD($"[速率] {text2} · 性能调整 {AppSettings.PerfGearName(perfGear)}({perfGear})档 · " + ((num <= 0.0) ? "不等待" : ((num2 > 0.0) ? ("每帧等待 " + num2.ToString("0", CultureInfo.InvariantCulture) + " 毫秒") : ((_lastFrameMs <= 0.0) ? "还没有可参照的帧耗时" : "帧耗时过短,未插入等待"))) + ((head >= 0.0) ? (" · 热余量 " + head.ToString("0.00", CultureInfo.InvariantCulture)) : " · 未读取散热余量"));
		}
	}
}
