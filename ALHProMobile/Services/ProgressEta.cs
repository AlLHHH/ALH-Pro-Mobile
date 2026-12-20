using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

public sealed class ProgressEta
{
	private readonly object _lock = new object();

	private readonly List<(double T, double Pct)> _samples = new List<(double, double)>();

	private const double WindowSec = 20.0;

	private const double MinSpanSec = 6.0;

	private const double MinPct = 2.0;

	public void Reset()
	{
		lock (_lock)
		{
			_samples.Clear();
		}
	}

	public void Report(double pct, double elapsedSec)
	{
		if (double.IsNaN(pct) || double.IsNaN(elapsedSec))
		{
			return;
		}
		pct = Math.Clamp(pct, 0.0, 100.0);
		lock (_lock)
		{
			if (_samples.Count > 0)
			{
				List<(double T, double Pct)> samples = _samples;
				if (elapsedSec < samples[samples.Count - 1].T)
				{
					return;
				}
			}
			_samples.Add((elapsedSec, pct));
			while (_samples.Count > 2 && elapsedSec - _samples[0].T > 20.0)
			{
				_samples.RemoveAt(0);
			}
		}
	}

	public double? RemainingSeconds(double elapsedSec)
	{
		double num;
		double num2;
		double item;
		lock (_lock)
		{
			if (_samples.Count < 2)
			{
				return null;
			}
			(double, double) tuple = _samples[0];
			List<(double T, double Pct)> samples = _samples;
			(double T, double Pct) tuple2 = samples[samples.Count - 1];
			num = tuple2.T - tuple.Item1;
			num2 = tuple2.Pct - tuple.Item2;
			item = tuple2.Pct;
		}
		if (num < 6.0)
		{
			return null;
		}
		if (item < 2.0)
		{
			return null;
		}
		if (num2 <= 0.01)
		{
			return null;
		}
		double num3 = num2 / num;
		if (num3 <= 0.0)
		{
			return null;
		}
		double num4 = (100.0 - item) / num3;
		if (double.IsNaN(num4) || double.IsInfinity(num4) || num4 < 0.0)
		{
			return null;
		}
		return num4;
	}

	public static string Span(double seconds)
	{
		return Format(seconds).Substring("预计剩余:".Length);
	}

	public static string Format(double? seconds)
	{
		if (!seconds.HasValue)
		{
			return "";
		}
		double value = seconds.Value;
		if (value < 5.0)
		{
			return "预计剩余:不到 5 秒";
		}
		if (value < 60.0)
		{
			return $"预计剩余:约 {value:0} 秒";
		}
		if (value < 3600.0)
		{
			int value2 = (int)(value / 60.0);
			int num = (int)(value % 60.0);
			if (num < 5)
			{
				return $"预计剩余:约 {value2} 分钟";
			}
			return $"预计剩余:约 {value2} 分 {num} 秒";
		}
		double num2 = value / 3600.0;
		if (!(num2 < 10.0))
		{
			return "预计剩余:1 小时以上";
		}
		return $"预计剩余:约 {num2:0.#} 小时";
	}

	public static string FormatElapsed(double seconds)
	{
		if (!(seconds < 60.0))
		{
			int num = (int)(seconds / 60.0);
			int value = (int)(seconds % 60.0);
			if (num < 60)
			{
				return $"已用 {num} 分 {value} 秒";
			}
			return $"已用 {num / 60} 小时 {num % 60} 分";
		}
		return $"已用 {seconds:0} 秒";
	}
}
