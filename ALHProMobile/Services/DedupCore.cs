using System;
using System.Collections.Generic;
using System.Linq;

namespace ALHProMobile.Services;

/// <summary>
/// 内容帧率(拍数)估计的置信度打分（1:1 移植电脑免费版 AlhPro.Core.ContentFpsConfidence）。
/// 参照系为上中位数 med、离群裁剪 [0.5*med, 2.0*med]、meanGap &lt; 1.2 判连续运动、
/// 相对容差 ±20%(下限 1 帧)、MAD 稳定性、sqrt 覆盖率。全程确定性、无随机数。
/// </summary>
internal static class ContentFpsConfidence
{
	public const double ContinuousMotionMeanGap = 1.2;

	public const double NearToleranceRatio = 0.20;

	public readonly record struct Score(
		double ContentFps,
		int Period,
		double Confidence,
		double MeanGap,
		double MedianGap,
		double MadRelative,
		int NearCount,
		int UsedGaps,
		int TotalGaps,
		bool Continuous);

	public static Score Compute(IReadOnlyList<double>? gaps, double inFps)
	{
		int total = gaps?.Count ?? 0;
		if (total < 3)
		{
			return new Score(inFps, 1, 0.25, 0.0, 0.0, 1.0, 0, 0, total, true);
		}
		List<double> sorted = new List<double>(gaps!);
		sorted.Sort();
		double med = Median(sorted);
		List<double> trimmed = sorted.Where(g => g >= med * 0.5 && g <= med * 2.0).ToList();
		if (trimmed.Count < 3)
		{
			trimmed = sorted;
		}
		double meanGap = trimmed.Average();
		if (meanGap < ContinuousMotionMeanGap)
		{
			return new Score(inFps, 1, 0.25, meanGap, med, 1.0, 0, trimmed.Count, total, true);
		}
		double fc = Math.Clamp(inFps / meanGap, 0.5, inFps);
		int period = (int)Math.Round(meanGap);
		double nearTol = Math.Max(1.0, NearToleranceRatio * med);
		int near = trimmed.Count(g => Math.Abs(g - med) <= nearTol);
		double mad = Median(trimmed.Select(g => Math.Abs(g - med)).ToList());
		double madRel = (med > 0.0) ? (mad / med) : 1.0;
		double stability = Math.Max(0.0, 1.0 - madRel);
		double coverage = Math.Sqrt((double)trimmed.Count / (double)Math.Max(1, total));
		double conf = Math.Clamp((double)near / (double)Math.Max(1, trimmed.Count) * stability * coverage, 0.0, 1.0);
		return new Score(fc, period, conf, meanGap, med, madRel, near, trimmed.Count, total, false);
	}

	/// <summary>上中位数（偶数个取 count/2，与电脑免费版同约定）。</summary>
	public static double Median(IReadOnlyList<double>? values)
	{
		if (values == null || values.Count == 0)
		{
			return 0.0;
		}
		List<double> s = new List<double>(values);
		s.Sort();
		return s[s.Count / 2];
	}
}

/// <summary>
/// 智能检测三档力度缩放（1:1 移植电脑免费版 AlhPro.Core.DedupTier）。
/// 0=均衡(1.0)、1=激进(1.5)、2=保守(0.7)。
/// </summary>
internal static class DedupTier
{
	public const double AggressiveForce = 1.5;

	public const double BalancedForce = 1.0;

	public const double ConservativeForce = 0.7;

	public static double Force(int smartMode) => smartMode switch
	{
		1 => AggressiveForce,
		2 => ConservativeForce,
		_ => BalancedForce
	};

	public static string Name(int smartMode) => smartMode switch
	{
		1 => "激进",
		2 => "保守",
		_ => "均衡"
	};

	public static double ScaleSad(double sadThr, double force) => Math.Clamp(sadThr * force, 1.0, 7.0);

	public static double ScaleSsim(double ssimThr, double force, int smartMode)
		=> Math.Max(1.0 - (1.0 - ssimThr) * force, smartMode == 1 ? 0.985 : (smartMode == 2 ? 0.995 : 0.99));

	public static double ScaleProtect(double protectRatio, double force) => Math.Clamp(protectRatio * force, 0.05, 0.60);

	public static double ScaleSegSad(double segSad, double force) => Math.Clamp(segSad * force, 2.0, 8.0);
}

/// <summary>纯托管灰度帧样本（不依赖 Android/Skia，供所有去重算法与离线单测共享）。</summary>
internal sealed class DedupGrayFrame
{
	public readonly byte[] Data;

	public readonly int Width;

	public readonly int Height;

	public bool Valid => Data != null && Data.Length > 0 && Width > 0 && Height > 0 && Data.Length == Width * Height;

	public static readonly DedupGrayFrame Invalid = new DedupGrayFrame(Array.Empty<byte>(), 0, 0);

	public DedupGrayFrame(byte[] data, int width, int height)
	{
		Data = data ?? Array.Empty<byte>();
		Width = width;
		Height = height;
	}

	/// <summary>从 ARGB(8888) 像素按电脑版 SampleGray(scale=16) 口径下采样 BT.601 灰度。</summary>
	public static DedupGrayFrame FromArgbDownsampled(int[]? pixels, int srcW, int srcH, int scale = 16)
	{
		if (pixels == null || srcW <= 0 || srcH <= 0 || pixels.Length < srcW * srcH)
		{
			return Invalid;
		}
		int step = Math.Max(1, scale);
		int sw = Math.Max(1, srcW / step);
		int sh = Math.Max(1, srcH / step);
		byte[] gray = new byte[sw * sh];
		for (int y = 0; y < sh; y++)
		{
			int sy = Math.Min(srcH - 1, y * step);
			int row = sy * srcW;
			int dstRow = y * sw;
			for (int x = 0; x < sw; x++)
			{
				int sx = Math.Min(srcW - 1, x * step);
				int px = pixels[row + sx];
				int r = (px >> 16) & 0xFF;
				int g = (px >> 8) & 0xFF;
				int b = px & 0xFF;
				gray[dstRow + x] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
			}
		}
		return new DedupGrayFrame(gray, sw, sh);
	}

	/// <summary>从全分辨率或等比解码的 ARGB(8888) 像素直接提取 BT.601 亮度平面（供 mpdecimate 8×8 块等使用）。</summary>
	public static DedupGrayFrame FromArgbFull(int[]? pixels, int w, int h)
	{
		if (pixels == null || w <= 0 || h <= 0 || pixels.Length < w * h)
		{
			return Invalid;
		}
		int len = w * h;
		byte[] gray = new byte[len];
		for (int i = 0; i < len; i++)
		{
			int px = pixels[i];
			int r = (px >> 16) & 0xFF;
			int g = (px >> 8) & 0xFF;
			int b = px & 0xFF;
			gray[i] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
		}
		return new DedupGrayFrame(gray, w, h);
	}
}

/// <summary>内容帧率识别结果（与电脑免费版 ContentFpsInfo 同口径）。</summary>
internal readonly record struct ContentFpsEstimate(
	double Fps,
	int Period,
	double Confidence,
	double MeanGap,
	double MedianGap,
	bool Continuous,
	string Summary);

/// <summary>
/// 电脑免费版去重算法纯托管原语（1:1 对齐 ImgUpscalerUI/VideoService.cs）：
///   · IsCommonContentFps（含 60 与 inFps/1..6、±8% 容差）
///   · AnimeDivisor（一拍二 2.0 / 一拍三 3.0 / 二与三 2.5 / 半拍二 1.6 / 一拍四 4.0）
///   · MeanAbsDiff / BlockSsim(16×16) / FrameMotionStats(4×4)
///   · EstimateContentFpsFromScores（0.02 → 0.01 → 0.005 自适应事件提取）
///   · EstimateGridPhase（高置信三关众数相位对齐）
/// </summary>
internal static class DedupAlgorithms
{
	public const int DefaultScale = 16;

	// A fixed 16-pixel stride leaves only 10x7 samples on a 160x112 clip.
	// Keep the long axis near 96..120 samples on small clips and retain the
	// original stride on HD material. Use the same grid for probing and playback.
	internal static int GrayStep(int width, int height) =>
		Math.Clamp((Math.Max(width, height) + 119) / 120, 1, DefaultScale);

	public const int DefaultWindow = 6;

	public const double DefaultBlockThr = 4.0;

	public const double ManualProtectRatio = 0.10;

	public const double ManualSegSsim = 0.92;

	public const double ManualSegSad = 5.0;

	public const double SmartFallbackProtectBase = 0.30;

	public const double SmartBalancedDropFloor = 0.10;

	public const double SmartAggressiveDropFloor = 0.05;

	public const double ManualContentFpsWarnSad = 3.5;

	public const double SceneFreezeKeepWarnRatio = 0.20;

	public static readonly double[] AnimeDivisors = new double[5] { 2.0, 3.0, 2.5, 1.6, 4.0 };

	public static readonly string[] AnimeLabels = new string[5]
	{
		"去除一拍二",
		"去除一拍三",
		"去除一拍二与一拍三",
		"半拍二",
		"去除一拍四"
	};

	public static double AnimeDivisor(int animeIndex)
	{
		return animeIndex switch
		{
			1 => 3.0,
			2 => 2.5,
			3 => 1.6,
			4 => 4.0,
			_ => 2.0
		};
	}

	public static string AnimeLabel(int animeIndex)
	{
		return animeIndex switch
		{
			1 => "去除一拍三",
			2 => "去除一拍二与一拍三",
			3 => "半拍二",
			4 => "去除一拍四",
			_ => "去除一拍二"
		};
	}

	/// <summary>1:1 对齐电脑免费版 IsCommonContentFps：{8,10,12,15,20,24,30,60} + inFps/(1..6)，容差 ±8%。</summary>
	public static bool IsCommonContentFps(double fps, double inFps)
	{
		if (fps <= 0.0)
		{
			return false;
		}
		double[] common = new double[8] { 8.0, 10.0, 12.0, 15.0, 20.0, 24.0, 30.0, 60.0 };
		for (int i = 0; i < common.Length; i++)
		{
			double c = common[i];
			if (Math.Abs(fps - c) <= c * 0.08)
			{
				return true;
			}
		}
		if (inFps > 0.0)
		{
			for (int n = 1; n <= 6; n++)
			{
				double c = inFps / (double)n;
				if (Math.Abs(fps - c) <= c * 0.08)
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>1:1 对齐电脑免费版 MeanAbsDiff。</summary>
	public static double MeanAbsDiff(byte[] a, byte[] b)
	{
		if (a == null || b == null || a.Length == 0 || a.Length != b.Length)
		{
			return double.MaxValue;
		}
		long sum = 0L;
		for (int i = 0; i < a.Length; i++)
		{
			sum += Math.Abs(a[i] - b[i]);
		}
		return (double)sum / (double)a.Length;
	}

	/// <summary>相邻帧归一化平均绝对亮度差（MAFD ∈ [0,1]，与 scdet/scene 口径一致）。</summary>
	public static double NormalizedMafd(DedupGrayFrame a, DedupGrayFrame b)
	{
		if (!a.Valid || !b.Valid || a.Width != b.Width || a.Height != b.Height)
		{
			return 1.0;
		}
		return Math.Clamp(MeanAbsDiff(a.Data, b.Data) / 255.0, 0.0, 1.0);
	}

	/// <summary>1:1 对齐电脑免费版 BlockSsim（16×16 块，C1=6.5025, C2=58.5225）。</summary>
	public static double BlockSsim(byte[] a, byte[] b, int w, int h)
	{
		if (a == null || b == null || w <= 0 || h <= 0 || a.Length != w * h || b.Length != w * h)
		{
			return 0.0;
		}
		const double C1 = (0.01 * 255.0) * (0.01 * 255.0); // 6.5025
		const double C2 = (0.03 * 255.0) * (0.03 * 255.0); // 58.5225
		const int bs = 16;
		double total = 0.0;
		int blocks = 0;
		for (int by = 0; by < h; by += bs)
		{
			for (int bx = 0; bx < w; bx += bs)
			{
				int bwe = Math.Min(w, bx + bs);
				int bhe = Math.Min(h, by + bs);
				long sumA = 0L;
				long sumB = 0L;
				long sumAA = 0L;
				long sumBB = 0L;
				long sumAB = 0L;
				int n = 0;
				for (int y = by; y < bhe; y++)
				{
					int row = y * w;
					for (int x = bx; x < bwe; x++)
					{
						int va = a[row + x];
						int vb = b[row + x];
						sumA += va;
						sumB += vb;
						sumAA += va * va;
						sumBB += vb * vb;
						sumAB += va * vb;
						n++;
					}
				}
				if (n == 0)
				{
					continue;
				}
				double mA = (double)sumA / (double)n;
				double mB = (double)sumB / (double)n;
				double vA = (double)sumAA / (double)n - mA * mA;
				double vB = (double)sumBB / (double)n - mB * mB;
				double cov = (double)sumAB / (double)n - mA * mB;
				double ssim = (2.0 * mA * mB + C1) * (2.0 * cov + C2) / ((mA * mA + mB * mB + C1) * (vA + vB + C2));
				total += ssim;
				blocks++;
			}
		}
		return (blocks > 0) ? (total / (double)blocks) : 0.0;
	}

	/// <summary>最多 4×4 宏观分块，包含不足整块的右、下边缘。</summary>
	public static (double changedRatio, double avgDiff, double maxDiff) FrameMotionStats(
		byte[] a, byte[] b, int w, int h, double blockThr = DefaultBlockThr)
	{
		if (a == null || b == null || w <= 0 || h <= 0 || a.Length != w * h || b.Length != w * h)
		{
			return (1.0, 255.0, 255.0);
		}
		int blocksX = Math.Min(w, 4);
		int blocksY = Math.Min(h, 4);
		int changed = 0;
		int total = blocksX * blocksY;
		long sum = 0L;
		double max = 0.0;
		for (int by = 0; by < blocksY; by++)
		{
			for (int bx = 0; bx < blocksX; bx++)
			{
				long s = 0L;
				int cnt = 0;
				int x0 = bx * w / blocksX;
				int x1 = (bx + 1) * w / blocksX;
				int y0 = by * h / blocksY;
				int y1 = (by + 1) * h / blocksY;
				for (int y = y0; y < y1; y++)
				{
					int row = y * w;
					for (int x = x0; x < x1; x++)
					{
						s += Math.Abs(a[row + x] - b[row + x]);
						cnt++;
					}
				}
				double d = (cnt > 0) ? ((double)s / (double)cnt) : 0.0;
				sum += s;
				if (d > max)
				{
					max = d;
				}
				if (d > blockThr)
				{
					changed++;
				}
			}
		}
		return ((double)changed / total, (double)sum / a.Length, max);
	}

	// A mouth or eyelid can be only two adjacent samples on the analysis grid.
	// Require spatial support to avoid treating single-pixel noise as motion.
	internal static bool HasLocalMotion(byte[] a, byte[] b, int width)
	{
		const int threshold = 20;
		for (int i = 0; i < a.Length; ++i)
		{
			if (Math.Abs(a[i] - b[i]) < threshold) continue;
			if ((i >= width && Math.Abs(a[i-width] - b[i-width]) >= threshold) ||
				(i % width != 0 && Math.Abs(a[i-1] - b[i-1]) >= threshold)) return true;
		}
		return false;
	}

	/// <summary>逐帧连续计算相邻变化分（不跳帧），与 scdet 语义对齐。</summary>
	public static List<double> ComputeAdjacentScores(IReadOnlyList<DedupGrayFrame> frames)
	{
		if (frames == null || frames.Count < 2)
		{
			return new List<double>();
		}
		List<double> scores = new List<double>(frames.Count - 1);
		for (int i = 1; i < frames.Count; i++)
		{
			scores.Add(NormalizedMafd(frames[i - 1], frames[i]));
		}
		return scores;
	}

	/// <summary>
	/// 1:1 对齐电脑免费版 EstimateContentFpsWithAsync 的事件提取与打分：
	/// 按 0.02 → 0.01 → 0.005 自适应提取变化事件，事件数 &lt; 4 判几乎静止(Fps=0, Conf=0.3)，
	/// 否则交 ContentFpsConfidence.Compute 打分。
	/// </summary>
	public static ContentFpsEstimate EstimateContentFpsFromScores(IReadOnlyList<double> scores, double inFps)
	{
		if (scores == null || scores.Count < 4)
		{
			return new ContentFpsEstimate(0.0, 0, 0.0, 0.0, 0.0, false, "帧数过少,无法估计内容帧率");
		}
		List<int> events = new List<int>();
		double[] thresholds = new double[3] { 0.02, 0.01, 0.005 };
		for (int t = 0; t < thresholds.Length; t++)
		{
			double thr = thresholds[t];
			events.Clear();
			for (int i = 0; i < scores.Count; i++)
			{
				if (scores[i] > thr)
				{
					events.Add(i);
				}
			}
			if (events.Count >= 4)
			{
				break;
			}
		}
		if (events.Count < 4)
		{
			return new ContentFpsEstimate(0.0, 0, 0.3, 0.0, 0.0, false, "素材几乎无变化(整段接近静止)");
		}
		List<double> gaps = new List<double>(events.Count - 1);
		for (int j = 1; j < events.Count; j++)
		{
			gaps.Add(events[j] - events[j - 1]);
		}
		ContentFpsConfidence.Score sc = ContentFpsConfidence.Compute(gaps, inFps);
		if (sc.Continuous)
		{
			return new ContentFpsEstimate(inFps, 1, 0.25, sc.MeanGap, sc.MedianGap, true, "素材几乎连续运动(无保持帧,内容帧率≈输入帧率)");
		}
		string confTxt = (sc.Confidence >= 0.7) ? "高" : ((sc.Confidence >= 0.45) ? "中" : "低");
		return new ContentFpsEstimate(
			sc.ContentFps,
			sc.Period,
			sc.Confidence,
			sc.MeanGap,
			sc.MedianGap,
			false,
			$"内容节奏≈{sc.ContentFps:0.##} fps(间隔≈{sc.MeanGap:0.##} 帧,中位 {sc.MedianGap:0.##} 帧,置信度{confTxt})");
	}

	/// <summary>
	/// 1:1 移植电脑免费版 EstimateGridPhase（高置信三关众数相位对齐）：
	/// 仅近似整拍(st >= 2 且 |step - st| &lt;= 0.35)生效；
	/// 关 1: 大变化事件 >= 3；
	/// 关 2: 事件间隔中位数与 step 差 &lt;= 1.0；
	/// 关 3: 众数相位占比 >= 60%；
	/// 任一不通过则返回 0。
	/// </summary>
	public static int EstimateGridPhase(IReadOnlyList<DedupGrayFrame> frames, double step)
	{
		if (frames == null)
		{
			return 0;
		}
		int st = (int)Math.Round(step);
		if (st < 2 || Math.Abs(step - (double)st) > 0.35)
		{
			return 0;
		}
		int len = frames.Count;
		if (len < st * 3 + 4)
		{
			return 0;
		}
		int w = Math.Min(len - 1, Math.Max(18, st * 10));
		double[] sads = new double[w];
		for (int i = 1; i <= w; i++)
		{
			sads[i - 1] = (frames[i - 1].Valid && frames[i].Valid && frames[i - 1].Data.Length == frames[i].Data.Length)
				? MeanAbsDiff(frames[i - 1].Data, frames[i].Data)
				: 0.0;
		}
		List<double> sorted = sads.OrderBy(v => v).ToList();
		double med = sorted[(sorted.Count - 1) / 2];
		double thrEv = Math.Max(1.4, med * 1.5);
		List<int> evs = new List<int>();
		for (int i = 0; i < w; i++)
		{
			if (sads[i] > thrEv)
			{
				// Difference i compares pictures i and i+1. The new drawing starts at i+1.
				evs.Add(i + 1);
			}
		}
		if (evs.Count < 3)
		{
			return 0;
		}
		List<double> gaps = new List<double>(evs.Count - 1);
		for (int j = 1; j < evs.Count; j++)
		{
			gaps.Add(evs[j] - evs[j - 1]);
		}
		gaps.Sort();
		double gmed = gaps[gaps.Count / 2];
		if (Math.Abs(gmed - step) > 1.0)
		{
			return 0;
		}
		int[] counts = new int[st];
		for (int i = 0; i < evs.Count; i++)
		{
			int ev = evs[i];
			counts[((ev % st) + st) % st]++;
		}
		int best = 0;
		int bestCnt = 0;
		for (int p = 0; p < st; p++)
		{
			if (counts[p] > bestCnt)
			{
				bestCnt = counts[p];
				best = p;
			}
		}
		if ((double)bestCnt / (double)evs.Count < 0.6)
		{
			return 0;
		}
		return best;
	}

	/// <summary>手动-内容帧率采样档位校验：取前 24 对相邻保留帧算 scale=16 灰度 SAD 均值。</summary>
	public static bool CheckManualContentFpsSadWarning(IReadOnlyList<DedupGrayFrame> keptGrays, out double meanSad)
	{
		meanSad = 0.0;
		if (keptGrays == null || keptGrays.Count < 4)
		{
			return false;
		}
		int pairN = 0;
		double sum = 0.0;
		for (int i = 1; i < keptGrays.Count && pairN < 24; i++)
		{
			DedupGrayFrame a = keptGrays[i - 1];
			DedupGrayFrame b = keptGrays[i];
			if (a.Valid && b.Valid && a.Data.Length == b.Data.Length)
			{
				sum += MeanAbsDiff(a.Data, b.Data);
				pairN++;
			}
		}
		if (pairN < 3)
		{
			return false;
		}
		meanSad = sum / (double)pairN;
		return meanSad > ManualContentFpsWarnSad;
	}
}

/// <summary>
/// 统一浮点网格采样游标（1:1 对应电脑版 SegmentContentFpsCoreSync(forceGrid: true)）。
/// 按 double t = ph; t += step; keep (int)Math.Round(t) 推进，跨批维护精确浮点游标，
/// 保证分批处理与整片内存网格 100% 逐帧一致，并强制保留首帧与末帧。
/// </summary>
internal sealed class FloatingGridCursor
{
	private readonly bool _passthrough;

	private readonly double _step;

	private double _nextT;

	public double Step => _step;

	public int Phase { get; }

	public bool IsPassthrough => _passthrough;

	public FloatingGridCursor(double interval, int phase = 0)
	{
		if (!double.IsFinite(interval) || interval <= 1.0)
		{
			_passthrough = true;
			_step = 1.0;
			Phase = 0;
			_nextT = 0.0;
		}
		else
		{
			_passthrough = false;
			_step = interval;
			Phase = Math.Max(0, phase);
			_nextT = Phase;
		}
	}

	public bool ShouldKeep(int globalIndex, bool isFirstFrame, bool isLastFrame)
	{
		if (_passthrough)
		{
			return true;
		}
		bool hit = false;
		while ((int)Math.Round(_nextT) < globalIndex)
		{
			_nextT += _step;
		}
		if ((int)Math.Round(_nextT) == globalIndex)
		{
			hit = true;
			while ((int)Math.Round(_nextT) == globalIndex)
			{
				_nextT += _step;
			}
		}
		return isFirstFrame || isLastFrame || hit;
	}
}

/// <summary>
/// 1:1 移植电脑免费版 DetectDupFramesWithSsim（支持跨批流式状态机）：
///   · scale=16 灰度
///   · 6 帧多参考滑动窗口（跨批保留最近 window*2 帧，比对最近 window 帧）
///   · 16×16 块 SSIM
///   · 4×4 宏观分块 FrameMotionStats（changedRatio &lt; protectRatio；微动防线开时叠加 maxDiff &lt; blockThr*2）
///   · 静止段合并（segSsim &gt; 0 时启用，段长 &gt;= 3 合并）
///   · 强制保留首帧与末帧
/// </summary>
internal sealed class SsimDedupEngine
{
	private readonly double _sadThr;

	private readonly double _ssimThr;

	private readonly double _protectRatio;

	private readonly int _windowSize;

	private readonly double _blockThr;

	private readonly double _segSsim;

	private readonly double _segSad;

	private readonly bool _protectSmallMotion;

	private readonly List<DedupGrayFrame> _window;

	private DedupGrayFrame? _segBase;

	private int _segRun;

	public double SadThr => _sadThr;

	public double SsimThr => _ssimThr;

	public double ProtectRatio => _protectRatio;

	public int WindowSize => _windowSize;

	public double SegSsim => _segSsim;

	public double SegSad => _segSad;

	public bool ProtectSmallMotion => _protectSmallMotion;
	internal bool ExactRepeat { get; private set; }

	public SsimDedupEngine(
		double sadThr,
		double ssimThr,
		double protectRatio = DedupAlgorithms.ManualProtectRatio,
		int window = DedupAlgorithms.DefaultWindow,
		double blockThr = DedupAlgorithms.DefaultBlockThr,
		double segSsim = DedupAlgorithms.ManualSegSsim,
		double segSad = DedupAlgorithms.ManualSegSad,
		bool protectSmallMotion = true)
	{
		_sadThr = Math.Clamp(sadThr, 0.5, 10.0);
		_ssimThr = Math.Clamp(ssimThr, 0.90, 0.999);
		_protectRatio = Math.Clamp(protectRatio, 0.01, 1.0);
		_windowSize = Math.Clamp(window, 1, 12);
		_blockThr = Math.Max(0.5, blockThr);
		_segSsim = segSsim > 0.0 ? Math.Clamp(segSsim, 0.80, 0.999) : 0.0;
		_segSad = Math.Clamp(segSad, 2.0, 10.0);
		_protectSmallMotion = protectSmallMotion;
		_window = new List<DedupGrayFrame>(_windowSize * 2 + 1);
	}

	public bool ShouldKeep(DedupGrayFrame cur, bool isFirstFrame, bool isLastFrame)
	{
		ExactRepeat = false;
		if (!cur.Valid)
		{
			_window.Clear();
			_segBase = null;
			_segRun = 0;
			return true;
		}
		if (isFirstFrame || _window.Count == 0)
		{
			_window.Clear();
			_window.Add(cur);
			_segBase = cur;
			_segRun = 0;
			return true;
		}
		bool isDup = false;
		int start = Math.Max(0, _window.Count - _windowSize);
		for (int k = start; k < _window.Count; k++)
		{
			DedupGrayFrame prev = _window[k];
			if (!prev.Valid || prev.Width != cur.Width || prev.Height != cur.Height)
			{
				continue;
			}
			double sad = DedupAlgorithms.MeanAbsDiff(prev.Data, cur.Data);
			if (sad == 0)
			{
				ExactRepeat = true;
				isDup = true;
				break;
			}
			if (sad < _sadThr)
			{
				double ssim = DedupAlgorithms.BlockSsim(prev.Data, cur.Data, cur.Width, cur.Height);
				if (ssim > _ssimThr)
				{
					(double changedRatio, _, double maxDiff) = DedupAlgorithms.FrameMotionStats(prev.Data, cur.Data, cur.Width, cur.Height, _blockThr);
					if (changedRatio < _protectRatio && (!_protectSmallMotion ||
						(maxDiff < _blockThr * 2.0 && !DedupAlgorithms.HasLocalMotion(prev.Data, cur.Data, cur.Width))))
					{
						isDup = true;
						break;
					}
				}
			}
		}
		if (_segSsim > 0.0 && _segBase != null && _segBase.Valid && _segBase.Width == cur.Width && _segBase.Height == cur.Height)
		{
			double sSad = DedupAlgorithms.MeanAbsDiff(_segBase.Data, cur.Data);
			double sSsim = DedupAlgorithms.BlockSsim(_segBase.Data, cur.Data, cur.Width, cur.Height);
			if (sSad < _segSad && sSsim > _segSsim)
			{
				_segRun++;
				if (_segRun >= 2)
				{
					isDup = true;
				}
			}
			else
			{
				_segBase = cur;
				_segRun = 0;
			}
		}
		// With one reference, compare against the latest retained frame. This
		// preserves A -> B -> A returns and lets slow motion accumulate.
		if (_windowSize != 1 || !isDup) _window.Add(cur);
		if (_window.Count > _windowSize * 2)
		{
			_window.RemoveAt(0);
		}
		if (isLastFrame)
		{
			return true;
		}
		return !isDup;
	}
}

/// <summary>
/// 按 8×8 亮度块判重，边缘不足 8 像素时向内对齐最后一块。
///   · 参数：hi = 64 * Clamp(dedupHi, 4, 24)（默 12）、lo = 64 * Clamp(dedupLo, 2, 10)（默 5）、
///     frac = Clamp(dedupFrac, 0.1, 0.6)（默 0.33）
///   · 对亮度平面按 8×8 块算 SAD：任一块 sad > hi 或 (sad > lo 的块数 > totalBlocks * frac) 即判变化（保留并刷新参考帧）；
///     否则判重复（丢弃且保持原参考帧不变）
///   · 跨批维护当前参考帧，强制保留首帧与末帧
/// </summary>
internal sealed class MpDecimateEngine
{
	private readonly int _hi;

	private readonly int _lo;

	private readonly double _frac;

	private DedupGrayFrame? _ref;

	public int HiRaw { get; }

	public int LoRaw { get; }

	public int HiThreshold => _hi;

	public int LoThreshold => _lo;

	public double Frac => _frac;

	public MpDecimateEngine(int dedupHi = 12, int dedupLo = 5, double dedupFrac = 0.33)
	{
		HiRaw = Math.Clamp(dedupHi, 4, 24);
		LoRaw = Math.Clamp(dedupLo, 2, 10);
		_hi = 64 * HiRaw;
		_lo = 64 * LoRaw;
		_frac = Math.Clamp(dedupFrac, 0.1, 0.6);
	}

	/// <summary>按 vf_mpdecimate.c diff_planes 逻辑判断两帧亮度平面是否重复。</summary>
	public static bool IsDuplicatePlane(DedupGrayFrame reference, DedupGrayFrame current, int hi, int lo, double frac)
	{
		if (!reference.Valid || !current.Valid || reference.Width != current.Width || reference.Height != current.Height)
		{
			return false;
		}
		int w = current.Width;
		int h = current.Height;
		int bxCount = 1 + (w - 1) / 8;
		int byCount = 1 + (h - 1) / 8;
		if (w < 8 || h < 8)
		{
			// 极小图兜底：按单块等效 64 像素缩放 SAD
			double mad = DedupAlgorithms.MeanAbsDiff(reference.Data, current.Data);
			double scaled = mad * 64.0;
			return scaled <= (double)hi && scaled <= (double)lo;
		}
		int totalBlocks = bxCount * byCount;
		int maxLoBlocks = (int)(totalBlocks * frac);
		int loBlocks = 0;
		byte[] refData = reference.Data;
		byte[] curData = current.Data;
		for (int by = 0; by < byCount; by++)
		{
			// Align the last block to the edge, keeping all thresholds in 8x8 units.
			int y0 = Math.Min(by * 8, h - 8);
			for (int bx = 0; bx < bxCount; bx++)
			{
				int x0 = Math.Min(bx * 8, w - 8);
				int sad = 0;
				for (int dy = 0; dy < 8; dy++)
				{
					int row = (y0 + dy) * w + x0;
					for (int dx = 0; dx < 8; dx++)
					{
						sad += Math.Abs(curData[row + dx] - refData[row + dx]);
					}
				}
				if (sad > hi)
				{
					return false;
				}
				if (sad > lo)
				{
					loBlocks++;
					if (loBlocks > maxLoBlocks)
					{
						return false;
					}
				}
			}
		}
		return true;
	}

	public bool ShouldKeep(DedupGrayFrame cur, bool isFirstFrame, bool isLastFrame)
	{
		if (!cur.Valid)
		{
			_ref = null;
			return true;
		}
		if (isFirstFrame || _ref == null)
		{
			_ref = cur;
			return true;
		}
		if (isLastFrame)
		{
			_ref = cur;
			return true;
		}
		bool dup = IsDuplicatePlane(_ref, cur, _hi, _lo, _frac);
		if (!dup)
		{
			_ref = cur;
			return true;
		}
		return false;
	}
}

/// <summary>
/// 纯 C# 1:1 实现电脑免费版 ffmpeg select='eq(n,0)+gt(scene,thr)'：
///   · 按相邻帧归一化平均绝对亮度差（MAFD = MeanAbsDiff / 255.0）计算变化分
///   · 保留首帧、末帧及 score > thr（默认 0.01，范围 0.001~0.5）的帧
///   · 统计保留比例，&lt; 20% 时提供定格告警判定
/// </summary>
internal sealed class SceneThresholdEngine
{
	private readonly double _thr;

	private DedupGrayFrame? _prev;

	public double Threshold => _thr;

	public int TotalSeen { get; private set; }

	public int TotalKept { get; private set; }

	public double KeepRatio => (TotalSeen > 0) ? ((double)TotalKept / (double)TotalSeen) : 1.0;

	public bool IsFreezeWarning => TotalSeen >= 5 && KeepRatio < DedupAlgorithms.SceneFreezeKeepWarnRatio;

	public SceneThresholdEngine(double dedupSceneThr = 0.01)
	{
		_thr = Math.Clamp(dedupSceneThr, 0.001, 0.5);
	}

	public bool ShouldKeep(DedupGrayFrame cur, bool isFirstFrame, bool isLastFrame)
	{
		TotalSeen++;
		if (!cur.Valid)
		{
			_prev = null;
			TotalKept++;
			return true;
		}
		if (isFirstFrame || _prev == null)
		{
			_prev = cur;
			TotalKept++;
			return true;
		}
		double score = DedupAlgorithms.NormalizedMafd(_prev, cur);
		_prev = cur;
		bool keep = isLastFrame || score > _thr;
		if (keep)
		{
			TotalKept++;
		}
		return keep;
	}
}

/// <summary>去重模式配置（纯托管，与 VideoService.VideoOptions 一一对应）。</summary>
internal readonly record struct DedupConfig(
	int Level,
	int SmartMode,
	int AnimeIndex,
	int ManualAlgo,
	double ManualContentFps,
	bool PhaseAlign,
	double SadThr,
	double SsimThr,
	bool ProtectSmallMotion,
	int MpHi,
	int MpLo,
	double MpFrac,
	double SceneThr);

/// <summary>实际执行路径类别（用于日志、测试与补帧倍率口径）。</summary>
internal enum DedupExecutionKind
{
	Passthrough = 0,
	FloatingGrid = 1,
	SsimPerFrame = 2,
	MpDecimate = 3,
	SceneThreshold = 4
}

/// <summary>
/// 统一的纯托管跨批去重调度引擎。
///   · 智能检测（Level=0）：全批连续 scdet 语义估拍数 → 置信门控 → 命中走浮点网格+相位对齐；
///     未命中时：几乎连续运动(Fps&gt;=inFps*0.95) 开启逐帧 SsimDedupEngine 监测后续重复帧（不抽掉前段正常运动帧）；
///     静止片头保留，出现运动后继续逐帧比较。保守档未命中不规则拍数时保留原帧。
///     均衡/激进回退 DedupTier 缩放的 SsimDedupEngine，且删帧占比分别需 &gt;=10% / &gt;=5% 才采用，否则原样保留。
///   · 动漫模式（Level=1）：5 档除数（2.0/3.0/2.5/1.6/4.0）浮点网格 + 可控相位对齐。
///   · 手动模式（Level=2）：
///     0 = 内容帧率采样（浮点步长 + 可控相位对齐 + SAD&gt;3.5 档位告警）
///     1 = 帧差+SSIM 精确去重（与上一保留帧比较，开启微动防线时不合并近静止段）
///     2 = 重复帧检测（mpdecimate 8×8 块）
///     3 = 画面变化阈值（scene MAFD + &lt;20% 定格告警）
/// </summary>
internal sealed class DedupEngineSession
{
	private readonly DedupConfig _cfg;

	private readonly double _srcFps;

	private bool _initialized;

	private FloatingGridCursor? _grid;
	private SsimDedupEngine? _smartGuard;
	private bool _cadenceChanged;
	private bool _awaitingMotion;

	private SsimDedupEngine? _ssim;

	private MpDecimateEngine? _mpDecimate;

	private SceneThresholdEngine? _scene;

	public DedupExecutionKind ExecutionKind { get; private set; }

	public bool UsesGrid => ExecutionKind == DedupExecutionKind.FloatingGrid;

	public double EffectiveFps { get; private set; }

	public double GridStep => _grid?.Step ?? 1.0;

	public int GridPhase => _grid?.Phase ?? 0;

	public string DecisionSummary { get; private set; } = "";

	public string WarningMessage { get; private set; } = "";

	public int TotalSeen { get; private set; }

	public int TotalKept { get; private set; }

	public bool NeedsFullLumaForMpDecimate => _cfg.Level == 2 && _cfg.ManualAlgo == 2;

	public DedupEngineSession(DedupConfig cfg, double srcFps)
	{
		_cfg = cfg;
		_srcFps = (srcFps > 0.5) ? srcFps : 30.0;
		EffectiveFps = _srcFps;
	}

	/// <summary>过滤一批灰度帧，返回保留的批内下标列表（0..batchFrames.Count-1）。</summary>
	public List<int> FilterBatch(IReadOnlyList<DedupGrayFrame> batchFrames, int globalStartIndex, bool isLastBatch)
	{
		if (batchFrames == null || batchFrames.Count == 0)
		{
			return new List<int>();
		}
		return FilterBatch(batchFrames.Count, globalStartIndex, isLastBatch, i => batchFrames[i]);
	}

	/// <summary>按需加载帧的跨批过滤入口：网格模式仅在需要相位对齐/档位告警时解码必要帧，其余路径逐帧解码。</summary>
	public List<int> FilterBatch(
		int count,
		int globalStartIndex,
		bool isLastBatch,
		Func<int, DedupGrayFrame> loadFrame,
		Action<int, int>? onStep = null)
	{
		List<int> keptLocal = new List<int>(Math.Max(0, count));
		if (count <= 0)
		{
			return keptLocal;
		}
		if (!_initialized)
		{
			_initialized = true;
			List<int>? firstBatchResult = InitializeAndFilterFirstBatch(count, globalStartIndex, isLastBatch, loadFrame, onStep);
			if (firstBatchResult != null)
			{
				TotalSeen += count;
				TotalKept += firstBatchResult.Count;
				return firstBatchResult;
			}
		}
		for (int i = 0; i < count; i++)
		{
			int globalIndex = globalStartIndex + i;
			bool isFirstFrame = TotalSeen == 0 && i == 0;
			bool isLastFrame = isLastBatch && i == count - 1;
			bool keep = ExecutionKind switch
			{
				DedupExecutionKind.Passthrough => true,
				DedupExecutionKind.FloatingGrid => _smartGuard != null
					? SmartKeep(loadFrame(i), globalIndex, isFirstFrame, isLastFrame)
					: _grid!.ShouldKeep(globalIndex, isFirstFrame, isLastFrame),
				DedupExecutionKind.SsimPerFrame => KeepCompared(loadFrame(i), isFirstFrame, isLastFrame),
				DedupExecutionKind.MpDecimate => _mpDecimate!.ShouldKeep(loadFrame(i), isFirstFrame, isLastFrame),
				DedupExecutionKind.SceneThreshold => _scene!.ShouldKeep(loadFrame(i), isFirstFrame, isLastFrame),
				_ => true
			};
			if (keep)
			{
				keptLocal.Add(i);
			}
			onStep?.Invoke(i + 1, keptLocal.Count);
		}
		TotalSeen += count;
		TotalKept += keptLocal.Count;

		if (ExecutionKind == DedupExecutionKind.SceneThreshold && isLastBatch && _scene != null && _scene.IsFreezeWarning)
		{
			double keepPct = _scene.KeepRatio * 100.0;
			WarningMessage = $"⚠ 变化阈值 {_scene.Threshold:0.###} 过高:仅保留 {TotalKept}/{TotalSeen} 帧({keepPct:0}% 画面),输出接近静止——建议降低阈值(≤0.05),或改用「内容帧率采样/智能检测」";
		}
		return keptLocal;
	}

	private static DedupGrayFrame[] LoadPhaseProbeFrames(int count, double step, Func<int, DedupGrayFrame> loadFrame)
	{
		DedupGrayFrame[] arr = new DedupGrayFrame[count];
		int st = (int)Math.Round(step);
		if (st < 2 || Math.Abs(step - (double)st) > 0.35 || count < st * 3 + 4)
		{
			for (int i = 0; i < count; i++) arr[i] = DedupGrayFrame.Invalid;
			return arr;
		}
		int w = Math.Min(count - 1, Math.Max(18, st * 10));
		for (int i = 0; i <= w && i < count; i++)
		{
			arr[i] = loadFrame(i);
		}
		for (int i = w + 1; i < count; i++)
		{
			arr[i] = DedupGrayFrame.Invalid;
		}
		return arr;
	}

	private List<int>? InitializeAndFilterFirstBatch(
		int count,
		int globalStartIndex,
		bool isLastBatch,
		Func<int, DedupGrayFrame> loadFrame,
		Action<int, int>? onStep)
	{
		if (_cfg.Level == 0)
		{
			DedupGrayFrame[] batchFrames = new DedupGrayFrame[count];
			for (int i = 0; i < count; i++)
			{
				batchFrames[i] = loadFrame(i);
			}
			return DecideSmart(batchFrames, globalStartIndex, isLastBatch, onStep);
		}
		if (_cfg.Level == 1)
		{
			double div = DedupAlgorithms.AnimeDivisor(_cfg.AnimeIndex);
			int ph = _cfg.PhaseAlign
				? DedupAlgorithms.EstimateGridPhase(LoadPhaseProbeFrames(count, div, loadFrame), div)
				: 0;
			_grid = new FloatingGridCursor(div, ph);
			ExecutionKind = _grid.IsPassthrough ? DedupExecutionKind.Passthrough : DedupExecutionKind.FloatingGrid;
			EffectiveFps = _srcFps / div;
			DecisionSummary = $"动漫模式({DedupAlgorithms.AnimeLabel(_cfg.AnimeIndex)}):步长 {div:0.##},内容帧率≈{EffectiveFps:0.##}fps" + (ph > 0 ? $",相位 {ph}" : "");
			return null;
		}
		// 手动模式（Level == 2）
		switch (_cfg.ManualAlgo)
		{
			case 0:
			{
				if (_cfg.ManualContentFps <= 0.01)
				{
					throw new InvalidOperationException("内容帧率未填写:请先填写素材真实内容帧率");
				}
				double userFc = Math.Clamp(_cfg.ManualContentFps, 1.0, Math.Max(2.0, _srcFps));
				double step = _srcFps / userFc;
				DedupGrayFrame[]? phaseCache = (_cfg.PhaseAlign && step > 1.01)
					? LoadPhaseProbeFrames(count, step, loadFrame)
					: null;
				int ph = (phaseCache != null) ? DedupAlgorithms.EstimateGridPhase(phaseCache, step) : 0;
				_grid = new FloatingGridCursor(step, ph);
				ExecutionKind = _grid.IsPassthrough ? DedupExecutionKind.Passthrough : DedupExecutionKind.FloatingGrid;
				EffectiveFps = userFc;
				DecisionSummary = $"手动-内容帧率采样({userFc:0.##}fps):步长 {step:0.###}" + (ph > 0 ? $",相位 {ph}" : "");
				// 走一次首批筛选并做相邻保留帧 SAD16 > 3.5 的档位校验告警（仅提示不拦截）
				List<int> kept = new List<int>(count);
				List<DedupGrayFrame> keptGrays = new List<DedupGrayFrame>(Math.Min(count, 25));
				for (int i = 0; i < count; i++)
				{
					bool isFirst = i == 0;
					bool isLast = isLastBatch && i == count - 1;
					if (_grid.ShouldKeep(globalStartIndex + i, isFirst, isLast))
					{
						kept.Add(i);
						if (keptGrays.Count < 25)
						{
							DedupGrayFrame g = (phaseCache != null && phaseCache[i].Valid) ? phaseCache[i] : loadFrame(i);
							keptGrays.Add(g);
						}
					}
					onStep?.Invoke(i + 1, kept.Count);
				}
				if (DedupAlgorithms.CheckManualContentFpsSadWarning(keptGrays, out double meanSad))
				{
					WarningMessage = $"⚠ 档位校验:相邻内容帧平均差异 {meanSad:0.#}(较大)——若素材为实拍/高内容帧率,该内容帧率可能把画面抽稀;仍按本次填写处理";
				}
				return kept;
			}
			case 1:
			{
				_ssim = new SsimDedupEngine(
					sadThr: Math.Clamp(_cfg.SadThr, 0.5, 10.0),
					ssimThr: Math.Clamp(_cfg.SsimThr, 0.90, 0.999),
					protectRatio: DedupAlgorithms.ManualProtectRatio,
					// An A-B-A return is motion, even if A appeared in the recent past.
					window: 1,
					blockThr: DedupAlgorithms.DefaultBlockThr,
					segSsim: _cfg.ProtectSmallMotion ? 0 : DedupAlgorithms.ManualSegSsim,
					segSad: DedupAlgorithms.ManualSegSad,
					protectSmallMotion: _cfg.ProtectSmallMotion);
				ExecutionKind = DedupExecutionKind.SsimPerFrame;
				DecisionSummary = $"手动-帧差+SSIM(快筛 {_ssim.SadThr:0.##},相似度 {_ssim.SsimThr:0.###},微动防线 {(_ssim.ProtectSmallMotion ? "开" : "关")})";
				return null;
			}
			case 2:
			{
				_mpDecimate = new MpDecimateEngine(_cfg.MpHi, _cfg.MpLo, _cfg.MpFrac);
				ExecutionKind = DedupExecutionKind.MpDecimate;
				DecisionSummary = $"手动-重复帧检测(变化判线 {_mpDecimate.HiRaw},相似判线 {_mpDecimate.LoRaw},重复比例 {_mpDecimate.Frac:0.##})";
				return null;
			}
			case 3:
			{
				_scene = new SceneThresholdEngine(_cfg.SceneThr);
				ExecutionKind = DedupExecutionKind.SceneThreshold;
				DecisionSummary = $"手动-画面变化阈值(变化阈值 {_scene.Threshold:0.###})";
				return null;
			}
			default:
			{
				ExecutionKind = DedupExecutionKind.Passthrough;
				DecisionSummary = "未知去重算法,原样保留";
				return null;
			}
		}
	}

	private bool KeepCompared(DedupGrayFrame frame, bool first, bool last)
	{
		bool changed = _ssim!.ShouldKeep(frame, first, last);
		if (!_awaitingMotion) return changed;
		// A truly still introduction keeps its original hold, even across probe
		// boundaries. Arm the detector on the first drawing that changes.
		if (changed && !last && frame.Valid) _awaitingMotion = false;
		return true;
	}

	private bool SmartKeep(DedupGrayFrame frame, int index, bool first, bool last)
	{
		bool changed = _smartGuard!.ShouldKeep(frame, first, last);
		if (!frame.Valid) return true;
		if (_cadenceChanged) return changed;
		bool scheduled = _grid!.ShouldKeep(index, first, last);
		if (!scheduled && changed)
		{
			// The first window cannot guarantee a fixed cadence throughout the
			// film. Keep the first off-grid drawing and follow actual changes.
			_cadenceChanged = true;
			DecisionSummary += $"，第{index+1}帧检测到拍点外变化，后续逐帧比较";
			return true;
		}
		// On twos -> on fours is still perfectly aligned. Do not resurrect
		// identical pictures on the old ticks. Keep uncertain on-grid detail.
		return scheduled && (changed || !_smartGuard.ExactRepeat);
	}

	private List<int>? DecideSmart(IReadOnlyList<DedupGrayFrame> batchFrames, int globalStartIndex, bool isLastBatch, Action<int, int>? onStep)
	{
		int smart = Math.Clamp(_cfg.SmartMode, 0, 2);
		string tierName = DedupTier.Name(smart);
		double confGate = smart switch
		{
			1 => 0.35,
			2 => 0.70,
			_ => 0.50
		};
		List<double> scores = DedupAlgorithms.ComputeAdjacentScores(batchFrames);
		ContentFpsEstimate cfInfo = DedupAlgorithms.EstimateContentFpsFromScores(scores, _srcFps);
		bool commonRatio = DedupAlgorithms.IsCommonContentFps(cfInfo.Fps, _srcFps);
		bool adoptedCadence = cfInfo.Fps > 0.5 && cfInfo.Confidence >= confGate && (smart != 2 || commonRatio);

		if (adoptedCadence)
		{
			double smartFc = Math.Clamp(cfInfo.Fps, 1.0, Math.Max(2.0, _srcFps));
			double smartStep = _srcFps / smartFc;
			int ph = (_cfg.PhaseAlign && smartStep > 1.01) ? DedupAlgorithms.EstimateGridPhase(batchFrames, smartStep) : 0;
			_grid = new FloatingGridCursor(smartStep, ph);
			ExecutionKind = _grid.IsPassthrough ? DedupExecutionKind.Passthrough : DedupExecutionKind.FloatingGrid;
			_smartGuard = new SsimDedupEngine(DedupTier.ScaleSad(3.0, DedupTier.Force(smart)),
				DedupTier.ScaleSsim(0.97, DedupTier.Force(smart), smart), window: 1, segSsim: 0.0);
			EffectiveFps = smartFc;
			DecisionSummary = $"智能检测({tierName}):内容帧率≈{smartFc:0.##}fps(步长 {smartStep:0.##},置信 {cfInfo.Confidence:0%})" + (ph > 0 ? $",相位 {ph}" : "");
			// 首批已缓存所有灰度，直接走网格筛选返回，避免二次解码
			List<int> keptGrid = new List<int>(batchFrames.Count);
			for (int i = 0; i < batchFrames.Count; i++)
			{
				if (SmartKeep(batchFrames[i], globalStartIndex + i, i == 0, isLastBatch && i == batchFrames.Count - 1))
				{
					keptGrid.Add(i);
				}
				onStep?.Invoke(i + 1, keptGrid.Count);
			}
			return keptGrid;
		}

		// 未命中拍数时的早退规则（1:1 对齐电脑免费版）
		bool fbStatic = cfInfo.Fps <= 0.5;
		// Fewer than four events cannot establish cadence, but a short AABBCC
		// clip still has distinct drawings and a measurable duplicate ratio.
		if (fbStatic && smart != 2 && scores.Count(score => score > .005) >= 2)
			fbStatic = false;
		bool fbContinuous = !fbStatic && cfInfo.Fps >= _srcFps * 0.95;
		if (fbContinuous)
		{
			// 开头连续运动、后面才出现重复帧/卡顿的片子：不再整段原样放行。
			// 仍按档位缩放 SSIM 防线，只在后续真正出现重复帧时删除；前面连续帧不会被抽掉。
			double contForce = DedupTier.Force(smart);
			double contSad = DedupTier.ScaleSad(3.0, contForce);
			double contSsim = DedupTier.ScaleSsim(0.97, contForce, smart);
			double contProtect = DedupTier.ScaleProtect(DedupAlgorithms.SmartFallbackProtectBase, contForce);
			SsimDedupEngine continuousEngine = new SsimDedupEngine(
				sadThr: contSad,
				ssimThr: contSsim,
				protectRatio: contProtect,
				window: 1,
				blockThr: DedupAlgorithms.DefaultBlockThr,
				segSsim: 0.0,
				segSad: DedupTier.ScaleSegSad(5.0, contForce),
				protectSmallMotion: true);
			List<int> keptContinuous = new List<int>(batchFrames.Count);
			for (int i = 0; i < batchFrames.Count; i++)
			{
				bool isFirst = i == 0;
				bool isLast = isLastBatch && i == batchFrames.Count - 1;
				if (continuousEngine.ShouldKeep(batchFrames[i], isFirst, isLast))
				{
					keptContinuous.Add(i);
				}
				onStep?.Invoke(i + 1, keptContinuous.Count);
			}
			_ssim = continuousEngine;
			ExecutionKind = DedupExecutionKind.SsimPerFrame;
			EffectiveFps = _srcFps * (double)keptContinuous.Count / (double)Math.Max(1, batchFrames.Count);
			DecisionSummary = $"智能检测({tierName}):首批为连续运动，后续逐帧监测重复帧（快筛 {contSad:0.##}/SSIM {contSsim:0.###}/保护 {contProtect:0.##}），重复 {batchFrames.Count - keptContinuous.Count}/{batchFrames.Count}";
			return keptContinuous;
		}
		if (smart == 2 || fbStatic)
		{
			ExecutionKind = DedupExecutionKind.Passthrough;
			EffectiveFps = _srcFps;
			DecisionSummary = smart == 2 && !fbStatic
				? $"智能检测({tierName}):未采用拍数({cfInfo.Summary},置信 {cfInfo.Confidence:0%}),保守档不参与回退,原样保留"
				: $"智能检测({tierName}):素材几乎无变化,原样保留";
			if (fbStatic && !isLastBatch)
			{
				double force = DedupTier.Force(smart);
				_ssim = new SsimDedupEngine(DedupTier.ScaleSad(3, force),
					DedupTier.ScaleSsim(.97, force, smart), window: 1, segSsim: 0);
				_ssim.ShouldKeep(batchFrames[^1], true, false);
				_awaitingMotion = true;
				ExecutionKind = DedupExecutionKind.SsimPerFrame;
				DecisionSummary = $"智能检测({tierName}):保留静止片头，运动开始后逐帧去重";
			}
			List<int> allEarly = new List<int>(batchFrames.Count);
			for (int i = 0; i < batchFrames.Count; i++)
			{
				allEarly.Add(i);
			}
			onStep?.Invoke(batchFrames.Count, allEarly.Count);
			return allEarly;
		}

		// 均衡(0) / 激进(1) 回退 DetectDupFramesWithSsim（通过 DedupTier 缩放四阈值 + 删帧占比下限门控）
		double fbForce = DedupTier.Force(smart);
		double fbSadThr = DedupTier.ScaleSad(3.0, fbForce);
		double fbSsimThr = DedupTier.ScaleSsim(0.97, fbForce, smart);
		double fbProtect = DedupTier.ScaleProtect(DedupAlgorithms.SmartFallbackProtectBase, fbForce);
		double fbSegSad = DedupTier.ScaleSegSad(5.0, fbForce);
		double fbFloor = (smart == 1) ? DedupAlgorithms.SmartAggressiveDropFloor : DedupAlgorithms.SmartBalancedDropFloor;

		SsimDedupEngine fbEngine = new SsimDedupEngine(
			sadThr: fbSadThr,
			ssimThr: fbSsimThr,
			protectRatio: fbProtect,
			window: 1,
			blockThr: DedupAlgorithms.DefaultBlockThr,
			segSsim: 0.0,
			segSad: fbSegSad,
			protectSmallMotion: true);

		List<int> kept = new List<int>(batchFrames.Count);
		int count = batchFrames.Count;
		for (int i = 0; i < count; i++)
		{
			bool isFirst = i == 0;
			bool isLast = isLastBatch && i == count - 1;
			if (fbEngine.ShouldKeep(batchFrames[i], isFirst, isLast))
			{
				kept.Add(i);
			}
			onStep?.Invoke(i + 1, kept.Count);
		}
		int dropped = count - kept.Count;
		double dropRatio = (double)dropped / (double)Math.Max(1, count);
		if (dropped > 0 && dropRatio >= fbFloor)
		{
			_ssim = fbEngine;
			ExecutionKind = DedupExecutionKind.SsimPerFrame;
			EffectiveFps = _srcFps * (double)kept.Count / (double)Math.Max(1, count);
			DecisionSummary = $"智能检测({tierName})回退帧差+SSIM:力度×{fbForce:0.#},快筛 {fbSadThr:0.##}/SSIM {fbSsimThr:0.###}/保护 {fbProtect:0.##},重复 {dropped}/{count}({dropRatio:0%})>=下限 {fbFloor:0%},采用";
			return kept;
		}

		// 删帧占比低于档位下限 → 原样保留，一帧不删
		ExecutionKind = DedupExecutionKind.Passthrough;
		EffectiveFps = _srcFps;
		DecisionSummary = $"智能检测({tierName})回退复核重复 {dropped}/{count}({dropRatio:0%})低于下限 {fbFloor:0%},原样保留";
		List<int> all = new List<int>(count);
		for (int i = 0; i < count; i++)
		{
			all.Add(i);
		}
		return all;
	}
}
