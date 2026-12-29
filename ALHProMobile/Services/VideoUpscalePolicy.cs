#nullable enable
using System;

namespace ALHProMobile.Services;

// Immutable geometry follows the job all the way to the encoder. No fallback is
// applied by the worker without the user's approval at enqueue time.
internal sealed record VideoUpscalePlan(int SourceW, int SourceH, double Scale, int RequestedW, int RequestedH,
	int W, int H, int EncoderFps, bool MemoryLimited, bool EncoderLimited, long RequiredBytes)
{
	internal bool SoftwareHevc { get; init; }
	internal bool LocalPlayback { get; init; }
	internal bool NeedsApproval => W != RequestedW || H != RequestedH;
	internal long Pixels => (long)W * H;
	internal bool UseX2 => W <= 2 * SourceW && H <= 2 * SourceH;
	internal bool UseX3 => !UseX2 && W <= 3 * SourceW && H <= 3 * SourceH;
	internal string Adjustment => $"{SourceW}×{SourceH} 原片，目标 {RequestedW}×{RequestedH}，可输出 {W}×{H}" +
		(W == SourceW && H == SourceH ? "（仅增强，不放大）" : "") +
		(MemoryLimited && EncoderLimited ? "。内存和编码器受限" : MemoryLimited ? "。可用内存受限" : "。编码器受限");

	internal VideoUpscalePlan? WithDecodedSource(int decodedW, int decodedH)
	{
		if (decodedW == SourceW && decodedH == SourceH) return this;
		if (decodedW < 2 || decodedH < 2 || Math.Abs(decodedW - SourceW) > 16 || Math.Abs(decodedH - SourceH) > 16) return null;
		static int Even(double n) => Math.Max(2, (int)Math.Round(n / 2.0) * 2);
		int nw, nh;
		if (W == SourceW && H == SourceH)
		{
			nw = Math.Min(W, Math.Max(2, decodedW & ~1));
			nh = Math.Min(H, Math.Max(2, decodedH & ~1));
		}
		else
		{
			nw = Math.Clamp(Even(decodedW * ((double)W / SourceW)), 2, Math.Min(W, decodedW * 4));
			nh = Math.Clamp(Even(decodedH * ((double)H / SourceH)), 2, Math.Min(H, decodedH * 4));
		}
		return this with
		{
			SourceW = decodedW,
			SourceH = decodedH,
			RequestedW = Even(decodedW * Scale),
			RequestedH = Even(decodedH * Scale),
			W = nw,
			H = nh,
		};
	}
}

internal static class VideoUpscalePolicy
{
	// Admit 5K/8K and panoramic sources by area. The decoder and the full
	// pipeline peak still have to fit, independent of aspect ratio.
	internal const int MaxInputSide = 16_888;
	internal const long MaxInputPixels = 35_651_584;
	// Stored video IDs 0..2 are shared with photos. Photo ID 4 (x4plus)
	// must never be selected by a video job.
	// Legacy video IDs 3/4 (old light/sharp ArtCNN) both migrate to the single light model.
	// Video IDs 5 and 6 map to photo ModelList indices 6 (NomosUni SPAN) and 7 (2xNomosUni Compact).
	// Video ID 7 maps to photo ModelList index 3 (Real-CUGAN denoise3x).
	internal const int MaxVideoModel = 7;
	internal static int ModelIndex(int value) => Model(value) switch { 3 => 5, 5 => 6, 6 => 7, 7 => 3, var id => id };
	internal static int Model(int value) => value switch { >= 0 and <= 2 => value, 3 or 4 => 3, 5 => 5, 6 => 6, 7 => 7, _ => 0 };
	internal static double MaxScale(int videoModel) => Model(videoModel) == 6 ? 2.0 : 4.0;
	private const long MiB = 1L << 20;

	internal static string? HeavyJobWarning(VideoUpscalePlan plan, double durationSec, int fps, int videoModel)
	{
		long estFrames = durationSec > 0 && double.IsFinite(durationSec)
			? (long)Math.Round(durationSec * Math.Max(1, fps))
			: 0;
		int modelId = Model(videoModel);
		bool heavyModel = modelId is 0 or 7;
		bool over4k = plan.Pixels > 3840L * 2160;
		bool extremeWork = heavyModel && estFrames > 0 &&
			(double)estFrames * plan.Pixels > 12_000_000_000.0;
		if (!over4k && !extremeWork) return null;
		string framesText = estFrames > 0 ? $"约 {estFrames} 帧，" : "";
		return $"高负载提醒：{plan.W}×{plan.H}，{framesText}预计耗时较长且发热明显。建议改用更轻快的「写实 NomosUni SPAN」或「动漫轻量 ArtCNN」，或降低输出倍率后重试。";
	}

	// Peak allowances include native tile/model workspace, decode surfaces,
	// BGRA canvas, YUV scratch, codec buffers and a margin outside the OS reserve.
	internal static long Peak(long source, long output, bool parallel, bool reuse, bool nativeX2)
		=> checked(((nativeX2 ? 272L : 400L) * MiB) + 12 * source + 14 * output
			+ (parallel ? 8 * source + 8 * output + 32 * MiB : 0)
			+ (reuse ? 4 * (source + output) : 0));

	// HEVC Main, up to level 6.2. One reference, no B frames or frame queue.
	internal static bool FitsSoftwareHevc(int w, int h, int fps) =>
		w >= 2 && h >= 2 && ((w | h) & 1) == 0 && w <= 16888 && h <= 16888 &&
		fps is >= 1 and <= 240 && (long)w * h <= 35_651_584 && (long)w * h * fps <= 4_278_190_080L;

	// Additional headroom above the normal bitmap, I420 and muxer budget for
	// the reference, reconstruction, coding trees and per-thread workspaces.
	internal static long HevcReserve(long pixels) => checked(32 * MiB + 12 * pixels);

	// Keep the approved geometry immutable. A compatible alternative must be
	// separately selected and cannot upscale less than the original canvas.
	internal static VideoUpscalePlan? PlaybackAlternative(VideoUpscalePlan target,
		long? available, bool is64Bit, bool hasX2, bool largeWorkspace, Func<int,int,bool> supported)
	{
		if (!target.SoftwareHevc) return null;
		try
		{
			bool Fits(int w, int h) => w <= target.W && h <= target.H && supported(w, h);
			var option = Plan(target.SourceW, target.SourceH, target.Scale, target.EncoderFps,
				available, is64Bit, hasX2, Fits, largeWorkspace: largeWorkspace);
			return option.Pixels < target.Pixels ? option with { LocalPlayback = true } : null;
		}
		catch (InvalidOperationException) { return null; }
	}

	internal static VideoUpscalePlan Plan(int sw, int sh, double scale, int fps, long? available, bool is64Bit,
		bool hasX2, Func<int, int, bool>? supports, Func<int, int, bool>? supportsSlow = null, bool softwareAvailable = false,
		bool largeWorkspace = false)
	{
		if (sw < 2 || sh < 2) throw new InvalidOperationException("无法读取视频尺寸，请检查原片能否正常播放。");
		if (Math.Max(sw, sh) > MaxInputSide || (long)sw * sh > MaxInputPixels)
			throw new InvalidOperationException($"原片为 {sw}×{sh}，视频超分支持长边至 {MaxInputSide} 像素、总像素至 {MaxInputPixels:N0}。");
		if (!double.IsFinite(scale) || scale < 1 || scale > 4 || fps < 1)
			throw new ArgumentOutOfRangeException(nameof(scale), "无效的超分倍率或帧率");
		static int Even(double n) => Math.Max(2, (int)Math.Round(n / 2) * 2);
		int rw = Math.Max((sw + 1) & ~1, Even(sw * scale));
		int rh = Math.Max((sh + 1) & ~1, Even(sh * scale));
		long source = (long)sw * sh;
		long budget = Math.Min(available ?? long.MaxValue, is64Bit ? long.MaxValue : 640 * MiB);
		// Scale the video canvas budget with measured available memory on 64-bit devices.
		// The full model, codec and pipeline peak must still fit independently.
		long maxCanvas = is64Bit && available.HasValue ? budget / 5 : 64L * MiB;
		bool memoryLimited = false, encoderLimited = false;
		VideoUpscalePlan? TrySize(int w, int h)
		{
			long pixels = (long)w * h;
			long peak = Peak(source, pixels, false, false, hasX2 && w <= 2 * sw && h <= 2 * sh)
				+ (largeWorkspace && (w > 3 * sw || h > 3 * sh) ? 256L * MiB : 0L);
			if (pixels * 4 > maxCanvas || peak > budget)
			{
				memoryLimited = true;
				return null;
			}
			int rate = fps;
			bool useSoftware = false;
			if (supports != null && !supports(w, h))
			{
				bool fitsSoftware = softwareAvailable && FitsSoftwareHevc(w, h, fps);
				if (fitsSoftware && peak + HevcReserve(pixels) <= budget)
				{
					peak += HevcReserve(pixels);
					useSoftware = true;
				}
				else if (supportsSlow?.Invoke(w, h) == true)
				{
					// Even this fallback needs a supported geometry and a real stream test.
					rate = Math.Min(fps, 24);
				}
				else
				{
					if (fitsSoftware) memoryLimited = true;
					else encoderLimited = true;
					return null;
				}
			}
			return new VideoUpscalePlan(sw, sh, scale, rw, rh, w, h, rate, memoryLimited, encoderLimited, peak)
				{ SoftwareHevc = useSoftware };
		}
		var exact = TrySize(rw, rh);
		if (exact != null) return exact;

		// Walk macroblock-aligned long edges in descending order. Keep the short
		// edge within one pixel of the source aspect ratio, never below the source.
		bool wide = sw >= sh;
		int max = Math.Max(rw, rh), min = Math.Max(sw, sh);
		for (int edge = (max - 1) & ~15; edge > min; edge -= 16)
		{
			int other = Even(edge * (double)Math.Min(sw, sh) / min);
			if (other < Math.Min(sw, sh) || other > Math.Min(rw, rh)) continue;
			var fit = wide ? TrySize(edge, other) : TrySize(other, edge);
			if (fit != null) return fit;
		}
		var original = TrySize((sw + 1) & ~1, (sh + 1) & ~1);
		if (original != null) return original;
		throw new InvalidOperationException(encoderLimited
			? $"本机视频编码器无法按原片 {sw}×{sh} 或更大尺寸导出，请使用更小的原片。"
			: $"当前内存不足以处理 {sw}×{sh} 原片，请关闭其他应用后重试，或使用更小的原片。");
	}
}

// Export quality shared by interpolation and upscale jobs. 0=low, 1=medium,
// 2=high (default), 3=ultra; legacy HighQuality bool maps to medium/high.
internal static class VideoExportQuality
{
	internal const int Low = 0;
	internal const int Medium = 1;
	internal const int High = 2;
	internal const int Ultra = 3;
	internal const int Default = High;

	internal static int Clamp(int quality) => Math.Clamp(quality, Low, Ultra);

	internal static int ForUpscale(int quality) => quality == Ultra ? Ultra : High;

	internal static bool IsHigh(int quality) => Clamp(quality) >= High;

	internal static int FromLegacy(bool high) => high ? High : Medium;

	internal static string Name(int quality) => Clamp(quality) switch
	{
		Low => "低",
		Medium => "中",
		High => "高",
		_ => "极高",
	};

	internal static double BitrateFactor(int quality) => Clamp(quality) switch
	{
		Low => 0.04,
		Medium => 0.07,
		High => 0.14,
		_ => 0.24,
	};

	// Explicit ExportQuality wins when both fields agree. Inconsistent pairs come
	// from legacy callers mutating HighQuality; archives omit ExportQuality entirely.
	internal static int Resolve(int exportQuality, bool exportSpecified, bool highQuality, bool highSpecified)
	{
		if (exportSpecified && highSpecified)
			return IsHigh(exportQuality) == highQuality ? Clamp(exportQuality) : FromLegacy(highQuality);
		if (exportSpecified) return Clamp(exportQuality);
		if (highSpecified) return FromLegacy(highQuality);
		return Default;
	}

	internal static int SoftwareQp(int quality) => Clamp(quality) switch
	{
		Low => 31, Medium => 26, High => 21, _ => 17,
	};

	// A high-bitrate source can exceed the resolution-only target. Intermediate
	// frames share motion with their neighbours, so reserve less than another
	// whole source bitrate for each extra frame. This is a VBR target, not padding.
	internal static int InterpolationFloor(int sourceBits, int factor, int quality)
	{
		if (sourceBits <= 0 || !IsHigh(quality)) return 0;
		double increment = Clamp(quality) == Ultra ? .35 : .20;
		return (int)Math.Min(int.MaxValue, Math.Round(sourceBits * (1 + increment * (Math.Max(1, factor) - 1))));
	}

	// Preserve headroom for high-detail, high-bitrate sources. Scale by the
	// linear increase, bounded by the output pixel rate to avoid runaway sizes.
	internal static int UpscaleFloor(int sourceBits, long sourcePixels, long outputPixels, int fps, int quality)
	{
		if (sourceBits <= 0 || !IsHigh(quality) || sourcePixels <= 0 || outputPixels < sourcePixels) return 0;
		double ratio = Math.Sqrt((double)outputPixels / sourcePixels);
		double sourceTarget = sourceBits * ratio * (quality == Ultra ? 1.25 : 1);
		double limit = TargetBitrate(outputPixels, fps, quality) * 2d;
		return (int)Math.Min(int.MaxValue, Math.Min(limit, Math.Round(sourceTarget)));
	}

	internal static int TargetBitrate(long px, int fps, int quality)
	{
		int q = Clamp(quality);
		double min = q switch { Low => 1_000_000, Medium => 2_000_000, High => 3_000_000, _ => 4_000_000 };
		return (int)Math.Clamp((double)px * (double)Math.Max(1, fps) * BitrateFactor(q), min, int.MaxValue);
	}
}

// Persisted integer values are shared by Flutter, the queue and MediaCodec.
// Unknown choices from newer archives fall back to automatic selection.
internal static class VideoExportEncoding
{
	internal const string Avc = "video/avc", Hevc = "video/hevc", Av1 = "video/av01";
	internal static int ClampCodec(int codec) => codec is >= 1 and <= 3 ? codec : 0;
	internal static int ClampBitrateMode(int mode) => mode is >= 1 and <= 3 ? mode : 0;
	internal static int ClampBitrateKbps(int kbps) => kbps <= 0 ? 0 : Math.Clamp(kbps, 500, 250_000);
	internal static int ClampKeyFrameSec(int seconds) => seconds <= 0 ? 2 : Math.Min(seconds, 10);

	internal static string CodecMime(int codec) => codec switch
	{
		1 => Avc, 2 => Hevc, 3 => Av1, _ => ""
	};
	internal static string MimeDisplayName(string mime) => mime switch
	{
		Avc => "H.264", Hevc => "H.265", Av1 => "AV1", "" => "自动", _ => mime
	};
	internal static string CodecName(int codec) => MimeDisplayName(CodecMime(codec));
	internal static string BitrateName(int kbps) => kbps <= 0 ? "自动" : $"{ClampBitrateKbps(kbps) / 1000d:0.###} Mbps";
	internal static string KeyFrameSecName(int seconds) => $"{ClampKeyFrameSec(seconds)} 秒";
	internal static string BitrateModeName(int mode) => mode switch
	{
		1 => "动态 VBR", 2 => "恒定 CBR", 3 => "画质优先 CQ", _ => "自动"
	};

	// Stable sort preserves hardware before system software within each MIME.
	internal static int CodecRank(int codec, string mime) => codec switch
	{
		1 => mime == Avc ? 0 : 1,
		2 => mime == Hevc ? 0 : 1,
		3 => mime switch { Av1 => 0, Hevc => 1, _ => 2 },
		_ => 0
	};

	internal static int MapCqQuality(int quality, int lower, int upper)
	{
		if (upper <= lower) return lower;
		return (int)(lower + ((long)upper - lower) * VideoExportQuality.Clamp(quality) / 3);
	}

	internal static int EffectiveBitrate(long px, int fps, int quality, int bitrateFloor, string mime, int bitrateKbps)
	{
		int explicitKbps = ClampBitrateKbps(bitrateKbps);
		if (explicitKbps > 0) return explicitKbps * 1000;
		int q = VideoExportQuality.Clamp(quality);
		int target = VideoExportQuality.TargetBitrate(px, fps, q);
		double factor = mime switch
		{
			Hevc => q == VideoExportQuality.Ultra ? .92 : .82,
			Av1 => q == VideoExportQuality.Ultra ? .85 : .72,
			_ => 1.0
		};
		int minimum = VideoExportQuality.TargetBitrate(0, 1, q);
		return Math.Max(bitrateFloor, Math.Max(minimum, (int)Math.Round(target * factor)));
	}
}

// One buffer per sequential renderer. A tile is fully composited before the
// next inference, so edge tiles may borrow a prefix without retaining a map
// of separate 4x output arrays. Never share this buffer with the encoder.
internal sealed partial class VideoTileBuffer
{
	private float[] storage = Array.Empty<float>();
	private float[] storageAlt = Array.Empty<float>();
	private int activeSlot;
	private float[] input = Array.Empty<float>();
	private float[] inputAlt = Array.Empty<float>();
	private float[] padded = Array.Empty<float>();
	private byte[] top = Array.Empty<byte>(), left = Array.Empty<byte>();
	internal int CpuThreads { get; set; }
	private double inferenceMs;
	private int calls;
	internal double InferenceMs => inferenceMs;
	internal int InferenceCalls => calls;
	internal InferenceTrial? Trial { get; set; }
	internal void StartFrame() { inferenceMs = 0; calls = 0; }
	internal void RecordTile(double elapsedMs) { inferenceMs += elapsedMs; calls++; }
	internal void SwapOutputSlot() => activeSlot ^= 1;
	internal void TrimAlt() { storageAlt = Array.Empty<float>(); inputAlt = Array.Empty<float>(); activeSlot = 0; }
	internal string FrameStats() =>
		$"，分块推理 {calls} 次，含数据传输 {inferenceMs:0} ms，托管工作区 {((long)(input.Length + inputAlt.Length + padded.Length + storage.Length + storageAlt.Length) * 4 + top.Length + left.Length) / 1048576.0:0.#} MiB";
	internal byte[] Feather(bool horizontal, int length)
	{
		ref byte[] strip = ref (horizontal ? ref top : ref left);
		if (strip.Length < length) strip = new byte[length];
		return strip;
	}
	internal readonly TileWindow Window = new();
	internal bool Compact { get; set; }
	internal readonly VideoTileReuse Reuse = new();
	internal bool PoolActive { get; set; }
	internal void Trim()
	{
		input = inputAlt = padded = storage = storageAlt = Array.Empty<float>();
		activeSlot = 0;
		top = left = Array.Empty<byte>();
		Reuse.Clear();
	}
	internal float[] AcquireInput(int length)
	{
		if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
		ref float[] target = ref (activeSlot == 0 ? ref input : ref inputAlt);
		if (target.Length < length) target = new float[length];
		return target;
	}
	internal float[] AcquirePadded(int length)
	{
		if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
		if (padded.Length < length) padded = new float[length];
		return padded;
	}
	// Only exact flat RGB planes qualify. A single differing pixel, even on
	// a padded edge, must run the model. Never inspect the unused array tail.
	internal bool TrySolid(ReadOnlySpan<float> rgb, int pixels, int outputPixels, out float[] result)
	{
		result = Array.Empty<float>();
		if (pixels <= 0 || outputPixels <= 0 || pixels > rgb.Length / 3) return false;
		for (int c = 0; c < 3; c++)
		{
			var plane = rgb.Slice(c * pixels, pixels);
			if (!(plane[0] >= 0f && plane[0] <= 1f) || plane.IndexOfAnyExcept(plane[0]) >= 0) return false;
		}
		result = Acquire(checked(outputPixels * 3));
		for (int c = 0; c < 3; c++)
			result.AsSpan(c * outputPixels, outputPixels).Fill(rgb[c * pixels]);
		return true;
	}

	internal float[] Acquire(int length)
	{
		if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
		ref float[] target = ref (activeSlot == 0 ? ref storage : ref storageAlt);
		if (target.Length < length) target = new float[length];
		return target;
	}
}
