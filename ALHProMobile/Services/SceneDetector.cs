using System;

namespace ALHProMobile.Services;

internal static class SceneDetector
{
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
