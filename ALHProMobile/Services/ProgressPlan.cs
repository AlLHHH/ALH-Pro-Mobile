using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

public sealed class ProgressPlan
{
	private readonly List<(double RawFrom, double RawTo, double WFrom, double WTo)> _seg = new List<(double, double, double, double)>();

	public static ProgressPlan ForVideo(bool dedup, bool interp, bool upscale, int srcFrames, int srcFps, int interpFactor)
	{
		int num = Math.Max(2, interpFactor);
		int num2 = (dedup ? Math.Max(1, (int)Math.Round((double)srcFrames * 0.45)) : srcFrames);
		int num3 = (interp ? Math.Max(1, num2 * num) : num2);
		List<(double, double, double)> list = new List<(double, double, double)> { (1.0, 29.0, (double)srcFrames * 1.0) };
		if (dedup)
		{
			list.Add((31.0, 39.0, (double)srcFrames * 0.15));
		}
		if (interp || upscale)
		{
			double num4 = 0.0;
			if (interp)
			{
				num4 += (double)num2 * (double)num * 6.0;
			}
			if (upscale)
			{
				num4 += (double)num3 * 8.0;
			}
			list.Add((40.0, 90.0, num4));
		}
		list.Add((90.0, 100.0, (double)num3 * 1.2));
		double num5 = 0.0;
		foreach (var item in list)
		{
			num5 += Math.Max(1.0, item.Item3);
		}
		ProgressPlan progressPlan = new ProgressPlan();
		double num6 = 0.0;
		foreach (var item2 in list)
		{
			double num7 = Math.Max(1.0, item2.Item3) / num5 * 100.0;
			progressPlan._seg.Add((item2.Item1, item2.Item2, num6, num6 + num7));
			num6 += num7;
		}
		return progressPlan;
	}

	public double Warp(double rawPct)
	{
		if (_seg.Count == 0)
		{
			return rawPct;
		}
		if (rawPct <= _seg[0].RawFrom)
		{
			return _seg[0].WFrom;
		}
		List<(double RawFrom, double RawTo, double WFrom, double WTo)> seg = _seg;
		if (rawPct >= seg[seg.Count - 1].RawTo)
		{
			return 100.0;
		}
		foreach (var item in _seg)
		{
			if (rawPct >= item.RawFrom && rawPct <= item.RawTo)
			{
				double num = (rawPct - item.RawFrom) / Math.Max(1E-06, item.RawTo - item.RawFrom);
				return item.WFrom + num * (item.WTo - item.WFrom);
			}
			if (rawPct < item.RawFrom)
			{
				return item.WFrom;
			}
		}
		return 100.0;
	}
}
