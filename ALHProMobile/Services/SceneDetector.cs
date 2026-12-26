using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

internal readonly record struct SceneSample(byte[] Gray, int R, int G, int B);

internal static class SceneDetector
{
	internal static bool Compare(SceneSample a, SceneSample b, double threshold, List<double> history, bool record)
	{
		double limit = Math.Clamp(threshold, .2, .8);
		double delta = DedupAlgorithms.MeanAbsDiff(a.Gray, b.Gray) / 255.0;
		int rgb = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
		// Most pairs have little motion. Only build histograms and sort history
		// when these can actually change the decision. Commit history afterward.
		bool cut = rgb >= 375 * limit;
		if (!cut && delta >= limit)
		{
			double median = 0;
			if (history.Count >= 8)
			{
				Span<double> values = stackalloc double[Math.Min(30, history.Count)];
				for (int i = 0; i < values.Length; i++) values[i] = history[history.Count - 1 - i];
				values.Sort();
				median = (values[(values.Length - 1) / 2] + values[values.Length / 2]) * .5;
			}
			if (delta >= 1.8 * median)
				cut = IsCut(limit, delta, median, HistogramCorrelation(a.Gray, b.Gray), rgb);
		}
		if (record)
		{
			if (history.Count == 30) history.RemoveAt(0);
			history.Add(delta);
		}
		return cut;
	}

	private static double HistogramCorrelation(byte[] a, byte[] b)
	{
		if (a.Length == 0 || a.Length != b.Length) return 1;
		Span<int> left = stackalloc int[32], right = stackalloc int[32];
		left.Clear();
		right.Clear();
		for (int i = 0; i < a.Length; i++)
		{
			left[a[i] >> 3]++;
			right[b[i] >> 3]++;
		}
		double mean = a.Length / 32.0, dot = 0, xx = 0, yy = 0;
		for (int i = 0; i < left.Length; i++)
		{
			double x = left[i] - mean, y = right[i] - mean;
			dot += x * y;
			xx += x * x;
			yy += y * y;
		}
		return xx > 0 && yy > 0 ? dot / Math.Sqrt(xx * yy) : 1;
	}

	// Brightness changes require a histogram change as well. A strong colour
	// change can indicate a cut even at equal luma. Preserve the original
	// RGB threshold at the default setting (40), and scale both tests together.
	internal static bool IsCut(double threshold, double lumaDifference, double motionMedian,
		double histogramCorrelation, int rgbDifference)
	{
		double limit = Math.Clamp(threshold, 0.2, 0.8);
		return (lumaDifference >= Math.Max(limit, 1.8 * motionMedian) && histogramCorrelation < 0.6)
			|| rgbDifference >= 375 * limit;
	}
}
