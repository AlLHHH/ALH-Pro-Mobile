using System;
using System.Numerics;

namespace ALHProMobile.Services;

public static class GpuQualify
{
	public const int ProbeSide = 257;

	public static float[] MakeInput(int w, int h)
	{
		float[] array = new float[3 * w * h];
		Random random = new Random(1234);
		for (int i = 0; i < h; i++)
		{
			for (int j = 0; j < w; j++)
			{
				float num = (float)i / (float)Math.Max(1, h - 1);
				float num2 = (float)j / (float)Math.Max(1, w - 1);
				for (int k = 0; k < 3; k++)
				{
					float num3 = num2 * 0.7f + num * 0.3f;
					num3 = num3 * (0.6f + 0.2f * (float)k) + (float)(random.NextDouble() * 0.04 - 0.02);
					array[k * w * h + i * w + j] = Math.Clamp(num3, 0f, 1f);
				}
			}
		}
		return array;
	}

	internal static bool PreferGpu(double cpuFirst, double cpuSecond, double gpuFirst, double gpuSecond, double threshold)
	{
		if (!double.IsFinite(threshold) || threshold < 1.0) return false;
		if (!double.IsFinite(cpuFirst + cpuSecond + gpuFirst + gpuSecond)) return false;
		if (cpuFirst <= 0.0 || cpuSecond <= 0.0 || gpuFirst <= 0.0 || gpuSecond <= 0.0) return false;
		if (gpuFirst >= cpuFirst || gpuSecond >= cpuSecond) return false;
		return (cpuFirst + cpuSecond) / (gpuFirst + gpuSecond) >= threshold;
	}

	internal static bool PreferGpuVideo(double cpuFirst, double cpuSecond, double gpuFirst, double gpuSecond, double threshold)
	{
		if (!double.IsFinite(threshold) || threshold < 0.90) return false;
		if (!double.IsFinite(cpuFirst + cpuSecond + gpuFirst + gpuSecond)) return false;
		if (cpuFirst <= 0.0 || cpuSecond <= 0.0 || gpuFirst <= 0.0 || gpuSecond <= 0.0) return false;
		if (gpuFirst > cpuFirst * 1.05 || gpuSecond > cpuSecond * 1.05) return false;
		return (cpuFirst + cpuSecond) / (gpuFirst + gpuSecond) >= threshold;
	}

	public static bool Compare(float[]? a, float[]? b, bool halfPrecision, out string detail)
	{
		if (a == null || b == null)
		{
			detail = "缺少对比数据";
			return false;
		}
		if (a.Length != b.Length)
		{
			detail = $"长度不同 {a.Length} vs {b.Length}";
			return false;
		}
		double num = 0.0;
		double num2 = 0.0;
		double num3 = 0.0;
		bool flag = false;
		for (int i = 0; i < a.Length; i++)
		{
			if (float.IsNaN(a[i]) || float.IsInfinity(a[i]) || float.IsNaN(b[i]) || float.IsInfinity(b[i]))
			{
				flag = true;
			}
			double num4 = Math.Abs(a[i] - b[i]);
			if (num4 > num)
			{
				num = num4;
			}
			num2 += num4;
			num3 += num4 * num4;
		}
		double num5 = num2 / (double)a.Length;
		double num6 = 10.0 * Math.Log10(1.0 / (num3 / (double)a.Length + 1E-12));
		detail = $"最大差 {num:0.###e+0} 平均差 {num5:0.###e+0} PSNR {num6:0.0} dB" + (flag ? "(含 NaN/Inf)" : "");
		detail += (halfPrecision ? " · 档位 fp16(门槛 最大差≤0.2 · 平均差≤1e-2)" : " · 档位 fp32(门槛 最大差≤0.05 · 平均差≤1e-3 · PSNR≥35dB)");
		if (flag)
		{
			return false;
		}
		if (!halfPrecision)
		{
			if (num <= 0.05 && num5 <= 0.001)
			{
				return num6 >= 35.0;
			}
			return false;
		}
		if (num <= 0.2)
		{
			return num5 <= 0.01;
		}
		return false;
	}

	internal static bool NormalTile(ReadOnlySpan<float> values)
	{
		int width = Vector<float>.Count, i = 0;
		var lo = new Vector<float>(float.PositiveInfinity);
		var hi = new Vector<float>(float.NegativeInfinity);
		var limit = new Vector<float>(2f);
		for (; i <= values.Length - width; i += width)
		{
			var block = new Vector<float>(values.Slice(i, width));
			if (!Vector.LessThanOrEqualAll(Vector.Abs(block), limit)) return false;
			lo = Vector.Min(lo, block);
			hi = Vector.Max(hi, block);
		}
		float min = float.PositiveInfinity, max = float.NegativeInfinity;
		for (int k = 0; k < width; k++)
		{
			min = Math.Min(min, lo[k]);
			max = Math.Max(max, hi[k]);
		}
		for (; i < values.Length; i++)
		{
			float v = values[i];
			if (!(Math.Abs(v) <= 2f)) return false;
			min = Math.Min(min, v);
			max = Math.Max(max, v);
		}
		return min < max;
	}

	public static string? Inspect(float[]? x) => InspectTile(x.AsSpan());

	internal static string? InspectTile(ReadOnlySpan<float> x)
	{
		if (x.IsEmpty)
		{
			return "没有数据";
		}
		// Preserve detailed scalar diagnostics on all exceptional values.
		if (Vector.IsHardwareAccelerated && x.Length >= 128 && NormalTile(x)) return null;
		float num = x[0];
		float num2 = x[0];
		float num3 = x[0];
		bool flag = true;
		int num4 = 0;
		int num5 = 0;
		for (int i = 0; i < x.Length; i++)
		{
			float num6 = x[i];
			if (float.IsNaN(num6) || float.IsInfinity(num6))
			{
				num4++;
				continue;
			}
			if (num6 != 0f)
			{
				num5++;
			}
			if (num6 != num)
			{
				flag = false;
			}
			if (i > 0)
			{
				if (num6 < num2)
				{
					num2 = num6;
				}
				if (num6 > num3)
				{
					num3 = num6;
				}
			}
		}
		if (num4 > 0)
		{
			return $"出现无效数值(NaN/Inf){num4}/{x.Length} 个";
		}
		if (num5 == 0)
		{
			return "整片全是 0(等于一帧黑:输出没落回来,或半精度下溢)";
		}
		if (flag)
		{
			return $"整片同一个值 {num:0.####}(推理没有产出内容)";
		}
		if (num2 < -2f || num3 > 2f)
		{
			return $"数值超出正常范围(最小 {num2:0.####} 最大 {num3:0.####},应在 0~1)";
		}
		return null;
	}

	/// <summary>
	/// Real-CUGAN 残差输出检查：必须有限、非全 0、范围 [-2,2]；允许整片同一非零常量
	/// （纯色输入时残差可能近似常量）。不能把残差直接当图像用 Inspect 的“同值即坏”判定。
	/// </summary>
	public static string? InspectResidual(float[]? x) => InspectResidualTile(x.AsSpan());

	internal static string? InspectResidualTile(ReadOnlySpan<float> x)
	{
		if (x.IsEmpty)
		{
			return "残差没有数据";
		}
		float min = x[0];
		float max = x[0];
		int bad = 0;
		int nonZero = 0;
		for (int i = 0; i < x.Length; i++)
		{
			float v = x[i];
			if (float.IsNaN(v) || float.IsInfinity(v))
			{
				bad++;
				continue;
			}
			if (v != 0f)
			{
				nonZero++;
			}
			if (i > 0)
			{
				if (v < min) min = v;
				if (v > max) max = v;
			}
		}
		if (bad > 0)
		{
			return $"残差出现无效数值(NaN/Inf){bad}/{x.Length} 个";
		}
		if (nonZero == 0)
		{
			return "残差整片全是 0(模型没有产出残差内容)";
		}
		if (min < -2f || max > 2f)
		{
			return $"残差超出正常范围(最小 {min:0.####} 最大 {max:0.####},应在 -2~2)";
		}
		return null;
	}
}
