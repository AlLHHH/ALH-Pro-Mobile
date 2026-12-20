using System;

namespace ALHProMobile.Services;

/// <summary>
/// 去重用的轻量帧样本：固定缩到 160×90 的亮度网格 + 16×9 的平均色块。
/// 纯托管、不依赖 Android/Skia，生产端从解码后的位图填充，隔离测试可直接从合成 ARGB 像素构造。
/// </summary>
internal sealed class DedupSample
{
	public const int Width = 160;

	public const int Height = 90;

	public const int Span = Width * Height;

	public const int ColorCols = 16;

	public const int ColorRows = 9;

	public const int ColorCell = 10;

	public readonly byte[] Gray = new byte[Span];

	// 16×9 个 10×10 像素块的平均 RGB（每块 3 字节）。
	public readonly byte[] Color = new byte[ColorCols * ColorRows * 3];

	public bool Valid { get; private set; }

	/// <summary>pixels 必须是 160×90 的 ARGB(8888) 像素（长度至少 14400）；失败返回 Valid=false 的样本。</summary>
	public static DedupSample FromArgb(int[]? pixels)
	{
		DedupSample dedupSample = new DedupSample();
		if (pixels == null || pixels.Length < Span)
		{
			return dedupSample;
		}
		for (int i = 0; i < Span; i++)
		{
			int num = pixels[i];
			int num2 = (num >> 16) & 0xFF;
			int num3 = (num >> 8) & 0xFF;
			int num4 = num & 0xFF;
			dedupSample.Gray[i] = (byte)((77 * num2 + 150 * num3 + 29 * num4) >> 8);
		}
		for (int rows = 0; rows < ColorRows; rows++)
		{
			for (int cols = 0; cols < ColorCols; cols++)
			{
				int sumR = 0;
				int sumG = 0;
				int sumB = 0;
				int baseY = rows * ColorCell;
				int baseX = cols * ColorCell;
				for (int dy = 0; dy < ColorCell; dy++)
				{
					int rowBase = (baseY + dy) * Width + baseX;
					for (int dx = 0; dx < ColorCell; dx++)
					{
						int num5 = pixels[rowBase + dx];
						sumR += (num5 >> 16) & 0xFF;
						sumG += (num5 >> 8) & 0xFF;
						sumB += num5 & 0xFF;
					}
				}
				int cell = (rows * ColorCols + cols) * 3;
				dedupSample.Color[cell] = (byte)(sumR / 100);
				dedupSample.Color[cell + 1] = (byte)(sumG / 100);
				dedupSample.Color[cell + 2] = (byte)(sumB / 100);
			}
		}
		dedupSample.Valid = true;
		return dedupSample;
	}
}

/// <summary>帧间比较的完整指标，既用于判定也便于测试直接检查触发原因。</summary>
internal readonly struct DedupMetrics
{
	public double MeanAbs { get; init; }

	public double MeanSigned { get; init; }

	public bool GlobalShift { get; init; }

	public bool LocalChange { get; init; }

	public double MaxBlockMad { get; init; }

	public double MedianBlockMad { get; init; }

	public int ActiveBlocks { get; init; }

	public double MaxColorBlockDelta { get; init; }

	public double MedianColorBlockDelta { get; init; }

	public double Ssim { get; init; }

	public bool GlobalGrayShift { get; init; }

	public bool GlobalColorShift { get; init; }

	public bool LocalGrayChange { get; init; }

	public bool LocalColorChange { get; init; }
}

/// <summary>
/// 去重安全护栏：只把“真正近似重复”的两帧判为可省略。宁可少删，绝不删掉真实变化。
/// 三类保护始终优先于相似度阈值：
///   1) 全局亮度/色彩淡变（像素差方向高度一致，而不是随机噪声）；
///   2) 局部变化（4×4 灰块均值差或 16×9 色块差明显高于本帧的噪声中位数：字幕出现、局部物体移动等）；
///   3) 全帧平均差 / 块 SSIM——阈值可由手动“帧差+SSIM”选项覆盖，但永远不能绕过前两项保护。
/// 块自适应阈值用中位数估计噪声底，既不会把均匀静态噪声当成“局部变化”，也不会漏掉小面积高对比变化。
/// </summary>
internal static class DedupGuard
{
	public const double AutoMeanTol = 4.0;

	public const double AutoSsimTol = 0.9;

	private const double GlobalMeanMin = 0.25;

	// 平均色块按整数均值存储(0..255 截断),静态彩色噪声会带来约 0.5 灰阶的截断偏移;
	// 因此全局色偏阈值略高,避免把静止噪声误判成色度淡变(真正的色度淡变每帧至少 +1)。
	private const double GlobalColorMeanMin = 0.75;

	private const double GlobalChangedMin = 0.10;

	private const double GlobalCoherentMin = 0.65;

	private const double GrayBlockActiveFloor = 2.0;

	private const double GrayBlockMaxFloor = 4.0;

	private const double ColorBlockDeltaMin = 4.0;

	private const int GrayBlock = 4;

	private const int SsimBlock = 16;

	public static double ClampMeanTol(double v)
	{
		return Math.Clamp(v, 0.5, 10.0);
	}

	public static double ClampSsimTol(double v)
	{
		return Math.Clamp(v, 0.9, 0.999);
	}

	public static DedupMetrics Analyze(DedupSample a, DedupSample b)
	{
		if (!a.Valid || !b.Valid)
		{
			return new DedupMetrics
			{
				MeanAbs = double.MaxValue
			};
		}
		byte[] gray = a.Gray;
		byte[] gray2 = b.Gray;
		long sumAbs = 0L;
		long sumSigned = 0L;
		int pos = 0;
		int neg = 0;
		for (int i = 0; i < DedupSample.Span; i++)
		{
			int d = gray2[i] - gray[i];
			if (d >= 1)
			{
				pos++;
			}
			else if (d <= -1)
			{
				neg++;
			}
			sumAbs += Math.Abs(d);
			sumSigned += d;
		}
		double meanAbs = (double)sumAbs / (double)DedupSample.Span;
		double meanSigned = (double)sumSigned / (double)DedupSample.Span;
		int changed = pos + neg;
		double changedFrac = (double)changed / (double)DedupSample.Span;
		double coherent = ((changed > 0) ? ((double)Math.Max(pos, neg) / (double)changed) : 0.0);
		bool globalGray = Math.Abs(meanSigned) >= GlobalMeanMin && changedFrac >= GlobalChangedMin && coherent >= GlobalCoherentMin;
		bool globalColor = ColorGlobalShift(a.Color, b.Color);

		// 4×4 块平均绝对差：先求全帧块差的中位数作为噪声底，再找显著高于噪声底的局部块。
		double[] blockMads = new double[((DedupSample.Height + GrayBlock - 1) / GrayBlock) * ((DedupSample.Width + GrayBlock - 1) / GrayBlock)];
		int blockIndex = 0;
		double maxBlock = 0.0;
		for (int row = 0; row < DedupSample.Height; row += GrayBlock)
		{
			int rows = Math.Min(GrayBlock, DedupSample.Height - row);
			for (int col = 0; col < DedupSample.Width; col += GrayBlock)
			{
				int cols = Math.Min(GrayBlock, DedupSample.Width - col);
				int blockSum = 0;
				for (int dy = 0; dy < rows; dy++)
				{
					int rowBase = (row + dy) * DedupSample.Width + col;
					for (int dx = 0; dx < cols; dx++)
					{
						blockSum += Math.Abs(gray2[rowBase + dx] - gray[rowBase + dx]);
					}
				}
				double blockMad = (double)blockSum / (double)(rows * cols);
				blockMads[blockIndex++] = blockMad;
				if (blockMad > maxBlock)
				{
					maxBlock = blockMad;
				}
			}
		}
		double medianBlock = Median(blockMads, blockIndex);
		double activeThreshold = Math.Max(GrayBlockActiveFloor, medianBlock * 2.0 + 0.75);
		double strongThreshold = Math.Max(GrayBlockMaxFloor, medianBlock * 2.5 + 1.0);
		int activeBlocks = 0;
		for (int i = 0; i < blockIndex; i++)
		{
			if (blockMads[i] >= activeThreshold)
			{
				activeBlocks++;
			}
		}
		bool localGray = activeBlocks >= 2 || maxBlock >= strongThreshold;

		// 16×9 平均色块差：均匀色偏（淡变）由全局方向保护处理，局部色块差显著高于中位噪声才算局部变化。
		int colorCells = a.Color.Length / 3;
		double[] colorDeltas = new double[colorCells];
		double maxColorDelta = 0.0;
		for (int cell = 0; cell < colorCells; cell++)
		{
			int o = cell * 3;
			int delta = Math.Abs(b.Color[o] - a.Color[o]) + Math.Abs(b.Color[o + 1] - a.Color[o + 1]) + Math.Abs(b.Color[o + 2] - a.Color[o + 2]);
			colorDeltas[cell] = delta;
			if (delta > maxColorDelta)
			{
				maxColorDelta = delta;
			}
		}
		double medianColorDelta = Median(colorDeltas, colorCells);
		double colorThreshold = Math.Max(ColorBlockDeltaMin, medianColorDelta * 2.0 + 2.0);
		bool localColor = maxColorDelta >= colorThreshold;

		return new DedupMetrics
		{
			MeanAbs = meanAbs,
			MeanSigned = meanSigned,
			GlobalGrayShift = globalGray,
			GlobalColorShift = globalColor,
			GlobalShift = globalGray || globalColor,
			MaxBlockMad = maxBlock,
			MedianBlockMad = medianBlock,
			ActiveBlocks = activeBlocks,
			MaxColorBlockDelta = maxColorDelta,
			MedianColorBlockDelta = medianColorDelta,
			LocalGrayChange = localGray,
			LocalColorChange = localColor,
			LocalChange = localGray || localColor,
			Ssim = BlockSsim(gray, gray2)
		};
	}

	private static double Median(double[] values, int count)
	{
		if (count <= 0)
		{
			return 0.0;
		}
		double[] copy = new double[count];
		Array.Copy(values, copy, count);
		Array.Sort(copy);
		int mid = count / 2;
		if ((count & 1) == 1)
		{
			return copy[mid];
		}
		return (copy[mid - 1] + copy[mid]) * 0.5;
	}

	private static bool ColorGlobalShift(byte[] a, byte[] b)
	{
		int blocks = a.Length / 3;
		if (blocks <= 0)
		{
			return false;
		}
		int[] sum = new int[3];
		int[] pos = new int[3];
		int[] neg = new int[3];
		for (int i = 0; i < a.Length; i += 3)
		{
			for (int c = 0; c < 3; c++)
			{
				int d = b[i + c] - a[i + c];
				sum[c] += d;
				if (d >= 1)
				{
					pos[c]++;
				}
				else if (d <= -1)
				{
					neg[c]++;
				}
			}
		}
		for (int c = 0; c < 3; c++)
		{
			double mean = (double)sum[c] / (double)blocks;
			int changed = pos[c] + neg[c];
			double changedFrac = (double)changed / (double)blocks;
			double coherent = ((changed > 0) ? ((double)Math.Max(pos[c], neg[c]) / (double)changed) : 0.0);
			if (Math.Abs(mean) >= GlobalColorMeanMin && changedFrac >= GlobalChangedMin && coherent >= GlobalCoherentMin)
			{
				return true;
			}
		}
		return false;
	}

	public static bool IsDuplicate(DedupSample? a, DedupSample? b, double meanTol, double ssimTol)
	{
		if (a == null || b == null || !a.Valid || !b.Valid)
		{
			return false;
		}
		DedupMetrics m = Analyze(a, b);
		if (m.GlobalShift || m.LocalChange)
		{
			return false;
		}
		return m.MeanAbs <= meanTol && m.Ssim >= ssimTol;
	}

	private static double BlockSsim(byte[] a, byte[] b)
	{
		double total = 0.0;
		int count = 0;
		for (int row = 0; row < DedupSample.Height; row += SsimBlock)
		{
			for (int col = 0; col < DedupSample.Width; col += SsimBlock)
			{
				int endRow = Math.Min(DedupSample.Height, row + SsimBlock);
				int endCol = Math.Min(DedupSample.Width, col + SsimBlock);
				long sumA = 0L;
				long sumB = 0L;
				long sumAA = 0L;
				long sumBB = 0L;
				long sumAB = 0L;
				int n = 0;
				for (int y = row; y < endRow; y++)
				{
					int rowBase = y * DedupSample.Width;
					for (int x = col; x < endCol; x++)
					{
						int va = a[rowBase + x];
						int vb = b[rowBase + x];
						sumA += va;
						sumB += vb;
						sumAA += va * va;
						sumBB += vb * vb;
						sumAB += va * vb;
						n++;
					}
				}
				if (n > 0)
				{
					double meanA = (double)sumA / (double)n;
					double meanB = (double)sumB / (double)n;
					double varA = (double)sumAA / (double)n - meanA * meanA;
					double varB = (double)sumBB / (double)n - meanB * meanB;
					double cov = (double)sumAB / (double)n - meanA * meanB;
					const double c1 = 6.5025;
					const double c2 = 58.5225;
					total += (2.0 * meanA * meanB + c1) * (2.0 * cov + c2) / ((meanA * meanA + meanB * meanB + c1) * (varA + varB + c2));
					count++;
				}
			}
		}
		return ((count > 0) ? (total / (double)count) : 0.0);
	}
}

/// <summary>
/// 一次去重会话的纯决策器（不读盘、不依赖 Android），由 VideoService.DedupSession 逐帧调用。
///
/// 行为：
///   · 首帧、末帧永远保留（头尾与输出时基不丢）；
///   · “拍数/手动帧率”grid 模式：按 step 保留基准帧，但**非基准帧只要不是上一保留帧的近似重复就必须保留**
///     （正常运动、淡变、字幕、局部变化、混合节奏都会触发），保留后把下一基准重新锚到 index+step；
///   · 逐帧模式（智能退回/手动帧差+SSIM）：只省略上一保留帧的近似重复帧；
///   · 任何被省略的帧都严格近似于它前面的保留帧，绝不按固定间隔盲删变化帧。
/// </summary>
internal sealed class DedupPlanner
{
	private readonly bool _grid;

	private readonly int _step;

	private readonly double _meanTol;

	private readonly double _ssimTol;

	private int _nextGrid;

	private DedupSample? _lastKept;

	public bool UsesGrid => _grid;

	public double MeanTol => _meanTol;

	public double SsimTol => _ssimTol;

	public int NextGridIndex => _nextGrid;

	public DedupPlanner(bool grid, int step, bool manualSsim, double sadThr, double ssimThr, int firstGridIndex)
	{
		_step = Math.Max(1, step);
		_grid = grid;
		_meanTol = (manualSsim ? DedupGuard.ClampMeanTol(sadThr) : DedupGuard.AutoMeanTol);
		_ssimTol = (manualSsim ? DedupGuard.ClampSsimTol(ssimThr) : DedupGuard.AutoSsimTol);
		_nextGrid = ((_grid && _step > 1) ? Math.Max(1, firstGridIndex) : 1);
	}

	public bool ShouldKeep(int index, DedupSample sample, bool isFirstFrame, bool isLastFrame, out string reason)
	{
		if (isFirstFrame)
		{
			_lastKept = sample;
			if (_grid && _nextGrid <= index)
			{
				_nextGrid = index + _step;
			}
			reason = "首帧";
			return true;
		}
		if (isLastFrame)
		{
			_lastKept = sample;
			if (_grid)
			{
				_nextGrid = index + _step;
			}
			reason = "末帧";
			return true;
		}
		bool gridSlot = _grid && index >= _nextGrid;
		if (gridSlot)
		{
			// 网格基准帧无条件保留(静态停格按手动/拍数节奏留帧的既有语义);非基准帧才需要做内容保护。
			_lastKept = sample;
			_nextGrid = index + _step;
			reason = "拍数基准";
			return true;
		}
		bool duplicate = _lastKept != null && DedupGuard.IsDuplicate(_lastKept, sample, _meanTol, _ssimTol);
		if (!duplicate)
		{
			_lastKept = sample;
			if (_grid)
			{
				_nextGrid = index + _step;
			}
			reason = "变化帧";
			return true;
		}
		reason = "近似重复";
		return false;
	}
}
