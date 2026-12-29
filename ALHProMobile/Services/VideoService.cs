using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using Android.Media;
using Java.Lang;
using Microsoft.Maui.Storage;
using SkiaSharp;

namespace ALHProMobile.Services;

public static partial class VideoService
{
	private sealed record UpscaleStageItem(VideoBuffer Frame, double Duration, bool Last, VideoBuffer? Following) : IDisposable
	{
		public void Dispose()
		{
			Frame.Dispose();
			Following?.Dispose();
		}
	}

	public class VideoOptions
	{
		public bool Upscale { get; set; }

		public double UpscaleScale { get; set; } = 2.0;

		internal VideoUpscalePlan? UpscalePlan { get; set; }
		internal VideoSourceInfo? SourceInfo { get; set; }

		/// <summary>-1 = 沿用设置里的「视频模型」;0/1 = 该作业指定模型。补帧作业固定为 -1。</summary>
		public int UpscaleModel { get; set; } = -1;
		public int UpscaleTileSize { get; set; }
		public bool KeepAudio { get; set; } = true;

		internal MotionBlurSettings? Blur { get; set; }

		public bool Interpolate { get; set; }

		public int InterpFactor { get; set; } = 2;

		/// <summary>-1 = 沿用设置里的补帧引擎;0 = RIFE;1 = ALH Frame。非补帧作业保持 -1。</summary>
		public int InterpEngine { get; set; } = -1;

		/// <summary>-1 = 沿用设置里的 ALH 档位;0 = Lite;1 = 标准;2 = Pro。非补帧作业保持 -1。</summary>
		public int AlhTier { get; set; } = -1;
		public int RifeModel { get; set; } = -1;
		public int RifeQuality { get; set; } = -1;
		public int RifeHalfResFlow { get; set; } = -1;

		public bool SceneCutEnabled { get; set; } = true;

		public int SceneCut { get; set; } = 40;

		public int Sharpen { get; set; }

		public int Clarity { get; set; }

		public int Unsharp { get; set; }

		public int Dehaze { get; set; }

		public int Detail { get; set; }

		public int Deblur { get; set; }

		public bool Dedup { get; set; }

		public int DedupLevel { get; set; }

		public int DedupSmart { get; set; }

		public int DedupAnime { get; set; }

		public double DedupFps { get; set; } = 12.0;

		public int DedupAlgo { get; set; }

		public bool DedupPhaseAlign { get; set; } = true;

		public double DedupSadThr { get; set; } = 3.0;

		public double DedupSsimThr { get; set; } = 0.97;

		public bool DedupProtectSmallMotion { get; set; } = true;

		public int DedupHi { get; set; } = 12;

		public int DedupLo { get; set; } = 5;

		public double DedupFrac { get; set; } = 0.33;

		public double DedupSceneThr { get; set; } = 0.01;

		public bool DedupPerFrame
		{
			get
			{
				if (DedupLevel == 0)
				{
					return true;
				}
				if (DedupLevel == 2)
				{
					return DedupAlgo != 0;
				}
				return false;
			}
		}

		public int VfrMode { get; set; } = 1;

		public int VideoCodec { get; set; }
		public int VideoBitrateKbps { get; set; }
		public int VideoBitrateMode { get; set; }
		public int VideoKeyFrameSec { get; set; }

		private int _exportQuality = VideoExportQuality.Default;

		/// <summary>导出质量:0 低 / 1 中 / 2 高 / 3 极高;默认高。</summary>
		public int ExportQuality
		{
			get => Upscale ? VideoExportQuality.ForUpscale(_exportQuality) : _exportQuality;
			set => _exportQuality = VideoExportQuality.Clamp(value);
		}

		/// <summary>旧版两档开关(兼容非 Flutter 调用):true = 高,false = 中(旧标准)。</summary>
		public bool HighQuality
		{
			get => VideoExportQuality.IsHigh(ExportQuality);
			set => _exportQuality = VideoExportQuality.FromLegacy(value);
		}

		public bool HasEnhance
		{
			get
			{
				if (Sharpen <= 0 && Clarity <= 0 && Unsharp <= 0 && Dehaze <= 0 && Detail <= 0)
				{
					return Deblur > 0;
				}
				return true;
			}
		}

		public double ScaleFor(int srcW, int srcH)
		{
			if (!Upscale)
			{
				return 1.0;
			}
			return UpscaleService.ClampScale(UpscaleScale);
		}
	}

	private sealed class SubStep : IProgress<(int pct, string msg)>
	{
		private readonly IProgress<(int pct, string msg)>? _parent;

		private readonly string _head;

		private readonly int _pct;

		public SubStep(IProgress<(int pct, string msg)>? parent, string head, int pct)
		{
			_parent = parent;
			_head = head;
			_pct = pct;
		}

		public void Report((int pct, string msg) v)
		{
			if (_parent != null)
			{
				string text = v.msg ?? "";
				_parent.Report((_pct, text.StartsWith("分块", StringComparison.Ordinal) ? (_head + " · " + text) : _head));
			}
		}
	}

	private sealed class DedupSession
	{
		private readonly DedupEngineSession _engine;

		private bool _loggedDecision;

		public int Seen;

		public int Kept;

		public bool UsesGrid => _engine.UsesGrid;

		public double EffectiveFps => _engine.EffectiveFps;

		public double GridStep => _engine.GridStep;

		public string ActualText => string.IsNullOrEmpty(_engine.DecisionSummary) ? "去除重复帧" : _engine.DecisionSummary;

		internal static DedupConfig Config(VideoOptions opt) => new DedupConfig(
				Level: opt.DedupLevel,
				SmartMode: opt.DedupSmart,
				AnimeIndex: opt.DedupAnime,
				ManualAlgo: opt.DedupAlgo,
				ManualContentFps: opt.DedupFps,
				PhaseAlign: opt.DedupPhaseAlign,
				SadThr: opt.DedupSadThr,
				SsimThr: opt.DedupSsimThr,
				ProtectSmallMotion: opt.DedupProtectSmallMotion,
				MpHi: opt.DedupHi,
				MpLo: opt.DedupLo,
				MpFrac: opt.DedupFrac,
				SceneThr: opt.DedupSceneThr);

		public DedupSession(VideoOptions opt, double srcFps)
		{
			var cfg = Config(opt);
			_engine = new DedupEngineSession(cfg, srcFps);
		}

		internal StreamingDedup Streaming(VideoOptions opt, double fps, int batch) =>
			new StreamingDedup(Config(opt), fps, batch, _engine);

		public List<MediaFrameIO.BatchFrame> Filter(List<MediaFrameIO.BatchFrame> batch, bool isLast, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct, int totalEstSafe = 0)
		{
			List<MediaFrameIO.BatchFrame> kept = new List<MediaFrameIO.BatchFrame>(batch.Count);
			if (batch.Count == 0)
			{
				return kept;
			}
			int removedBase = Seen - Kept;
			int globalStart = batch[0].Index;
			long stepT0 = Stopwatch.GetTimestamp();
			bool useFullLuma = _engine.NeedsFullLumaForMpDecimate;
			if (!_loggedDecision)
			{
				progress?.Report((pctBase, "去除重复帧:分析画面"));
			}
			List<int> keptLocal = _engine.FilterBatch(
				batch.Count,
				globalStart,
				isLast,
				idx =>
				{
					ct.ThrowIfCancellationRequested();
					return useFullLuma ? LoadMpDecimateGray(batch[idx].Path) : LoadScale16Gray(batch[idx].Path);
				},
				(seenInBatch, keptInBatch) =>
				{
					ct.ThrowIfCancellationRequested();
					if (totalEstSafe > 0 && (seenInBatch == batch.Count || Ms(stepT0) >= 150))
					{
						stepT0 = Stopwatch.GetTimestamp();
						int curIdx = batch[Math.Clamp(seenInBatch - 1, 0, batch.Count - 1)].Index;
						string text = $"去除重复帧 {Math.Min(curIdx + 1, totalEstSafe)}/{totalEstSafe} · 已去除 {removedBase + seenInBatch - keptInBatch} 帧";
						progress?.Report((pctBase + pctRange * seenInBatch / batch.Count, text));
						AppDebug.Log(text);
					}
				});
			for (int i = 0; i < keptLocal.Count; i++)
			{
				kept.Add(batch[keptLocal[i]]);
			}
			if (!_loggedDecision && !string.IsNullOrEmpty(_engine.DecisionSummary))
			{
				_loggedDecision = true;
				AppDebug.LogD("去除重复帧:" + _engine.DecisionSummary);
				AppDebug.Log("去除重复帧:" + _engine.DecisionSummary);
			}
			if (!string.IsNullOrEmpty(_engine.WarningMessage))
			{
				AppDebug.Log(_engine.WarningMessage);
				progress?.Report((pctBase + pctRange, _engine.WarningMessage));
			}
			Seen += batch.Count;
			Kept += kept.Count;
			progress?.Report((pctBase + pctRange, "去除重复帧完成"));
			return kept;
		}
	}

	private const int DefaultBatchFrames = 2000;

	private const int MinBatchFrames = 4;

	private const long TargetBatchBytes = 629145600L;

	// P1-4: 内存直通超分相同帧复用保留上一帧输出的上限（36 MiB，覆盖 1080p 2x/4K 等常见画布，超限不保留以控内存）。
	private const long MaxReuseBitmapBytes = 37748736L;

	// 作业全部收尾后不立刻销毁常驻 ncnn 网络：留一个短暂的空闲窗口。
	// 同一队列的下一作业（或用户马上再点开始）可直接命中 UpscaleService/RifeService 里已校验的网络，
	// 不再每个作业重跑 257×257 / 320×320 的 CPU+GPU 探测与建网；窗口过后仍会释放，避免长期占内存。
	// 显式改设置走的 UpscaleService.ResetSession()/RifeService.ResetSession() 不受影响（立即清空）。
	private static readonly object _idleReleaseLock = new object();

	private static bool _idleReleaseScheduled;

	internal static int IdleReleaseGraceMs = 30000;

	public static async Task ProcessAsync(string input, string output, VideoOptions opt, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken))
	{
		await Task.Run(async delegate
		{
			// The muxer deletes its target on failure. Publish a complete file only.
			string destination = Path.GetFullPath(output);
			if (File.Exists(destination) || destination == Path.GetFullPath(input))
				throw new System.IO.IOException("输出文件已存在，请更换保存位置");
			string partial = Path.Combine(Path.GetDirectoryName(destination)!, $"vidout_{Guid.NewGuid():N}.tmp.mp4");
			try
			{
				await ProcessCoreAsync(input, partial, opt, progress, ct).ConfigureAwait(false);
				ct.ThrowIfCancellationRequested();
				if (new FileInfo(partial).Length <= 0)
					throw new InvalidOperationException("处理结束但没有生成有效的输出文件");
				File.Move(partial, destination);
			}
			finally { VideoJobRunner.TryDeletePartialOutput(partial); }
		}, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private static long PerSrcFramePeakBytes(long px, long outPx, VideoOptions opt)
	{
		double num = (double)px * 0.2;
		double num2 = ((!opt.Interpolate) ? 1 : Math.Max(1, opt.InterpFactor));
		double num3 = num;
		num3 += num * (num2 - 1.0);
		if (opt.Upscale)
		{
			num3 += num2 * ((double)outPx * 2.0);
		}
		else if (opt.HasEnhance)
		{
			num3 += num2 * num;
		}
		return (long)num3;
	}

	private static int ChooseBatchFrames(long px, long outPx, VideoOptions opt, long free, out long perFramePeak)
	{
		perFramePeak = Math.Max(1L, PerSrcFramePeakBytes(px, outPx, opt));
		long num = TargetBatchBytes;
		if (free > 0)
		{
			num = Math.Min(num, free / 2);
		}
		return (int)Math.Clamp(num / perFramePeak, (long)MinBatchFrames, (long)DefaultBatchFrames);
	}

	private static long EstimateTempBytes(string input, double dur, double fps, VideoOptions opt, long px, long outPx, int batchFrames, long perFramePeak, int bitrateFloor)
	{
		long num = 0L;
		if (dur > 0.0 && fps > 0.0)
		{
			double a = (opt.Interpolate ? (fps * (double)Math.Max(1, opt.InterpFactor)) : fps);
			int num2 = MediaFrameIO.TargetBitrate(outPx, (int)Math.Max(1.0, Math.Round(a)), opt.ExportQuality);
			int budget = opt.VideoBitrateKbps > 0
				? VideoExportEncoding.ClampBitrateKbps(opt.VideoBitrateKbps) * 1000
				: Math.Max(num2, bitrateFloor);
			num = (long)(dur * budget / 8.0);
		}
		return batchFrames * perFramePeak + num + 67108864;
	}

	private static long FreeBytes()
	{
		try
		{
			return new DriveInfo(FileSystem.CacheDirectory).AvailableFreeSpace;
		}
		catch
		{
			return -1L;
		}
	}

	// RIFE captures its backend for the entire clip. A gap between pairs is not idle.
	private static int _inferenceRuns;
	internal static bool HasActiveRun => Volatile.Read(ref _inferenceRuns) != 0;
	internal sealed class InferenceRun : IDisposable
	{
		private int _disposed;

		internal InferenceRun()
		{
			lock (_idleReleaseLock) _inferenceRuns++;
		}
		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
			lock (_idleReleaseLock) _inferenceRuns--;
			ReleaseIdleNetworks();
		}
	}

	internal static void TrimIdleInference()
	{
		lock (_idleReleaseLock)
		{
			if (_inferenceRuns != 0 || UpscaleService.AnyInFlight || RifeService.AnyInFlight) return;
			ReleaseIdleNetworksFresh("内存压力");
		}
	}

	/// <summary>
	/// 作业收尾时释放常驻的 ncnn 网络(超分分块网 + RIFE),避免退出页面后一直占内存。
	/// 只在确认没有别的使用者时释放:两个服务各自维护 in-flight 计数(图片放大页、另一作业),
	/// 有并发使用者时这里直接跳过;即使刚好在检查后又有人进来,ResetSession 内部也会把释放
	/// 推迟到最后一个使用者退出(锁保护),因此不会误释放正在推理的网。
	///
	/// 性能口径:队列里还有待处理作业、或刚结束后的短暂空闲窗口内有下一作业接手时，不重置网络；
	/// 否则 UpscaleService/RifeService 的 ResetSession 会连同 GPU 探测结果一起清掉，下一作业又要
	/// 重跑 CPU 参考帧 + GPU 探针（且重建全部 ncnn 网络）。只有“确实空闲超过窗口”才真正释放。
	/// 失败/取消的作业同样走这里；窗口内若 GPU 真出问题，仍由各服务的换网/降级/报错路径处理，
	/// 不缓存失败结论。显式改设置调用的 ResetSession 仍立即释放并重新探测。
	/// </summary>
	internal static void ReleaseIdleNetworks()
	{
		try
		{
			lock (_idleReleaseLock)
			{
				// A dual-engine batch retains runners between calls, just like RIFE between pairs.
				if (_inferenceRuns != 0 || UpscaleService.AnyInFlight || RifeService.AnyInFlight) return;
				if (UpscaleService.HasGpuFailure || UpscaleService.HasNpuFailure || RifeService.IsBackendDegraded)
				{
					ReleaseIdleNetworksFresh("上一作业出现 NPU/GPU 降级或失败");
					return;
				}
			}
			if (MemoryGuard.Constrained)
			{
				TrimIdleInference();
				return;
			}
			// Keep one timer even if queued jobs are canceled before they can start.
			lock (_idleReleaseLock)
			{
				if (_idleReleaseScheduled)
				{
					return;
				}
				_idleReleaseScheduled = true;
			}
			_ = Task.Run(async delegate
			{
				try
				{
					while (true)
					{
						int graceMs = Math.Max(1, Volatile.Read(ref IdleReleaseGraceMs));
						if (DeviceCapabilities.Tier.RamMB < 6000) graceMs = Math.Min(graceMs, 5000);
						await Task.Delay(graceMs).ConfigureAwait(continueOnCapturedContext: false);
						bool released = false;
						lock (_idleReleaseLock)
						{
							// 窗口内又有作业接手/其它页面在用：保持“已排程”状态继续等下一个窗口，
							// 这样新作业结束后网络仍会由本定时器按空闲窗口释放，不会因提前 return 而永久滞留。
							bool busy = _inferenceRuns != 0 || UpscaleService.AnyInFlight || RifeService.AnyInFlight || VideoJobQueue.HasWork;
							if (!busy)
							{
								_idleReleaseScheduled = false;
								UpscaleService.ResetSession();
								RifeService.ResetSession();
								released = true;
							}
						}
						if (released)
						{
							AppDebug.LogD("[资源释放] 队列空闲，释放超分与补帧模型");
							return;
						}
					}
				}
				catch (Exception ex)
				{
					lock (_idleReleaseLock)
					{
						_idleReleaseScheduled = false;
					}
					AppDebug.LogD("[资源释放] 释放常驻网络失败(不影响成片): " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
				}
			});
		}
		catch (Exception ex2)
		{
			lock (_idleReleaseLock)
			{
				_idleReleaseScheduled = false;
			}
			AppDebug.LogD("[资源释放] 释放常驻网络失败(不影响成片): " + ex2.GetType().Name + ": " + ex2.Message.Split('\n')[0]);
		}
	}

	/// <summary>失败/取消/GPU 降级后的收尾：不保留常驻网络也不保留探测结论，立即释放，保证下一作业重新探测/恢复。</summary>
	private static void ReleaseIdleNetworksFresh(string reason)
	{
		try
		{
			UpscaleService.ResetSession();
			RifeService.ResetSession();
			AppDebug.LogD($"[资源释放] {reason}:释放推理资源并重置当前会话");
		}
		catch (Exception ex)
		{
			AppDebug.LogD("[资源释放] 释放常驻网络失败(不影响成片): " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
		}
	}

	private static long Ms(long t0)
	{
		return (long)((double)(Stopwatch.GetTimestamp() - t0) * 1000.0 / (double)Stopwatch.Frequency);
	}

	private static int SlicePct(int from, int to, int bi, int btotal)
	{
		int num = to - from;
		if (num <= 0)
		{
			return from;
		}
		return Math.Clamp(from + (int)((double)num * (double)bi / (double)Math.Max(1, btotal)), from, to);
	}

	private static int FrameStagePct(long emitted, long emitEst)
	{
		if (emitEst > 0)
		{
			return PctIn(40, 89, Math.Min(emitted, emitEst), emitEst);
		}
		return 40;
	}

	private static int PctIn(int from, int to, long idx, long total)
	{
		if (to <= from)
		{
			return from;
		}
		double num = ((total <= 0) ? 0.0 : Math.Clamp((double)idx / (double)total, 0.0, 1.0));
		return Math.Clamp(from + (int)((double)(to - from) * num), from, to);
	}

	private static void AppendPts(List<long> srcPts, List<double> srcDurs, List<MediaFrameIO.BatchFrame> batch, double srcFps)
	{
		foreach (MediaFrameIO.BatchFrame item in batch)
		{
			srcPts.Add(item.PtsUs);
		}
		double num = 1.0 / Math.Max(1.0, srcFps);
		for (int i = srcDurs.Count; i + 1 < srcPts.Count; i++)
		{
			double num2 = (double)(srcPts[i + 1] - srcPts[i]) / 1000000.0;
			if (num2 <= 0.0 || num2 > num * 4.0)
			{
				AppDebug.LogD($"[时间轴] 第 {i} 帧时长异常 {num2:0.###}s(标称 {num:0.###}s),按标称计入");
				num2 = num;
			}
			else if (num2 < num * 0.2)
			{
				num2 = num;
			}
			srcDurs.Add(num2);
		}
	}

	private static double SumDurs(int from, int toExclusive, List<double> srcDurs, double srcFps)
	{
		double num = 1.0 / Math.Max(1.0, srcFps);
		double num2 = 0.0;
		for (int i = from; i < toExclusive; i++)
		{
			num2 += ((i < srcDurs.Count) ? srcDurs[i] : num);
		}
		if (!(num2 > 0.0))
		{
			return num;
		}
		return num2;
	}

	private static async Task ProcessCoreAsync(string input, string output, VideoOptions opt, IProgress<(int pct, string msg)>? progress, CancellationToken ct)
	{
		if (MemoryGuard.Constrained) TrimIdleInference();
		using var activeRun = new InferenceRun();
		long tTask = Stopwatch.GetTimestamp();
		long wallStart = Android.OS.SystemClock.ElapsedRealtime();
		long awakeStart = Android.OS.SystemClock.UptimeMillis();
		JobThrottle.ResetSamples();
		AppDebug.LogD("开始处理视频");
		try
		{
			AppDebug.LogD("参数快照: " + DescribeOptions(opt));
		}
		catch
		{
		}
		try
		{
			AppDebug.LogD("输入大小: " + AppDebug.FileSizeText(input));
		}
		catch
		{
		}
		MediaFrameIO.FrameEncodeSession enc = null;
		bool memoryPipe = AppSettings.AiMemoryPipe;
		double srcFps;
		double srcDur;
		long px;
		int totalEst;
		bool vfrActive;
		int encKeyFps;
		int rotDeg;
		double fpsTimeline;
		long msEncode;
		int emitted;
		bool jobFailed = false;
		bool releaseLargeRife = false;
		try
		{
			progress?.Report((0, "正在读取视频信息"));
			var info = opt.SourceInfo is { } prepared && prepared.Path == input
				? prepared
				: await ProbeSourceAsync(input, opt.VideoBitrateKbps <= 0 && VideoExportQuality.IsHigh(opt.ExportQuality), ct)
					.ConfigureAwait(false);
			ct.ThrowIfCancellationRequested();
			srcFps = info.Fps;
			srcDur = info.Duration;
			var tuple2 = (w: info.Width, h: info.Height);
			long trackDurationUs = info.TrackDurationUs;
			AppDebug.Log($"探测: 时长 {srcDur:0.#} 秒 · 源帧率 {srcFps:0.#}fps");
			progress?.Report((1, $"视频 {srcDur:0.#} 秒 · {srcFps:0.#}fps"));
			int upModel = ((opt.UpscaleModel >= 0) ? VideoUpscalePolicy.Model(opt.UpscaleModel) : UpscaleService.VideoModelIndex);
			var target = opt.Upscale
				? ResolveUpscale(opt, tuple2.w, tuple2.h, Math.Max(1, (int)Math.Round(srcFps)), upModel) : null;
			px = (long)(tuple2.w > 0 ? tuple2.w : 1920) * (tuple2.h > 0 ? tuple2.h : 1080);
			long item3 = target?.Pixels ?? px;
			double upScale = target?.Scale ?? 1.0;
			if (opt.Upscale)
			{
				AppDebug.LogD($"超分模型(本作业): {UpscaleService.VideoModel(upModel).Label}" + ((opt.UpscaleModel >= 0) ? "(作业指定)" : "(未指定,沿用设置)"));
			}
			long num = FreeBytes();
			int probeBatch = ChooseBatchFrames(px, item3, opt, num, out _);
			totalEst = info.FrameCount;
			int sourceBits = opt.VideoBitrateKbps <= 0 && (opt.Interpolate || opt.Blur.HasValue || target is { SoftwareHevc: false }) && VideoExportQuality.IsHigh(opt.ExportQuality)
				? info.Bitrate : 0;
			int bitrateFloor = opt.Interpolate
				? VideoExportQuality.InterpolationFloor(sourceBits, opt.InterpFactor, opt.ExportQuality)
				: VideoExportQuality.UpscaleFloor(sourceBits, px, item3, Math.Max(1, (int)Math.Round(srcFps)), opt.ExportQuality);
			if (bitrateFloor > 0)
				AppDebug.LogD($"原片视频码率约 {sourceBits / 1e6:0.##} Mbps，目标码率下限 {bitrateFloor / 1e6:0.##} Mbps，实际码率由编码器决定");
			long need = EstimateTempBytes(input, srcDur, srcFps, opt, px, item3, 0, 0, bitrateFloor);
			double value = (double)need / 1073741824.0;
			double value2 = (double)num / 1073741824.0;
			if (num > 0 && (double)need > (double)num * 0.75)
			{
				progress?.Report((0, "空间不足"));
				throw new InvalidOperationException($"临时空间不够:这段视频预计需要约 {value:0.#} GB(已取消中间帧落盘),当前剩余 {value2:0.#} GB。" + "建议:①设置里点「清理缓存」清掉残留;②关掉 AI 超分(它的中间帧最大)或把超分倍率降一档后重试。");
			}
			vfrActive = opt.Interpolate || opt.VfrMode != 0;
			AppDebug.LogD("流式时间轴:按解码时间戳处理，跳过全片预采样");
			int outFps = (opt.Interpolate ? ((int)Math.Round(srcFps * (double)opt.InterpFactor)) : ((int)Math.Round(srcFps)));
			// Nominal encoder rate never determines the number of interpolation samples.
			encKeyFps = target?.EncoderFps ?? outFps;
			int srcW = tuple2.w, srcH = tuple2.h;
			if (target != null)
				AppDebug.Log($"视频超分 {srcW}×{srcH} → {target.W}×{target.H}，目标 {target.RequestedW}×{target.RequestedH}，画布 {target.Pixels * 4.0 / 1048576:0.#} MiB");
			else if (opt.HasEnhance && Math.Max(srcW, srcH) > UpscaleService.VideoMaxSourceSide)
				throw new InvalidOperationException($"增强输入长边超过 {UpscaleService.VideoMaxSourceSide}px，请先调整原片。");
			fpsTimeline = opt.Interpolate ? srcFps * opt.InterpFactor : srcFps;
			rotDeg = info.Rotation;

			if (Math.Abs(fpsTimeline - (double)outFps) > 0.05)
			{
				AppDebug.LogD($"时间轴帧率 {fpsTimeline:0.###}fps(编码器键记 {outFps}fps,避免整片被拉长/压短)");
			}
			if (rotDeg != 0)
			{
				AppDebug.Log($"源视频带旋转元数据 {rotDeg}°,会写入输出视频(否则竖屏视频将横向显示)");
			}
			try
			{
				var (value3, value4) = (srcW, srcH);
				AppDebug.LogD($"输入明细: {value3}×{value4} · {srcDur:0.###} 秒 · {srcFps:0.###}fps · 帧数约 {totalEst} · VFR 判定 {(vfrActive ? "按解码时间戳" : "关")} · VFR 处理 {(vfrActive ? "按真实时间轴" : "按平均帧率")} · 旋转 {rotDeg}° · 目标帧率 {fpsTimeline:0.###} fps · 编码器帧率参数 {outFps} fps");
			}
			catch
			{
				AppDebug.LogD("输入明细: 读取失败(不影响处理)");
			}
			try
			{
				(string Text, bool Passed) tuple5 = MediaFrameIO.VerifyParallelConversions();
				var (text, _) = tuple5;
				if (tuple5.Passed)
				{
					AppDebug.LogD(text);
				}
				else
				{
					AppDebug.Log("⚠ " + text);
				}
			}
			catch (System.Exception ex2)
			{
				AppDebug.Log("⚠ 并行一致性自检未能运行: " + ex2.GetType().Name);
			}
			long inferenceBudget = 0;
			long msInterp = 0L;
			long msUpscale = 0L;
			msEncode = 0L;
			long msEnhance = 0L;
			// 逐帧「超分/增强 第N帧」明细改由节流器放行：首/末帧 + 每10帧且≥2秒采样，末尾写合计。
			FrameLogThrottle frameLog = new FrameLogThrottle();
			// 引擎/档位按作业快照优先,快照是 -1 才跟随设置 —— 排队中的作业不会被后来改设置连带改掉。
			int engine = opt.InterpEngine == -1 ? AppSettings.InterpEngine : InterpolationPolicy.Engine(opt.InterpEngine);
			int tier = Math.Clamp((opt.AlhTier >= 0) ? opt.AlhTier : AppSettings.AlhTier, 0, 2);
			bool useAlh = opt.Interpolate && engine == InterpolationPolicy.Alh;
			if (useAlh && !NativeProbe.HasAlh)
			{
				// 只在作业开始提示一次,并整趟回退 RIFE;不再让每一对帧都抛异常再被吞掉。
				useAlh = false;
				AppDebug.Log($"⚠ 当前架构 {NativeProbe.Abi} 无可用的 ALH Frame 原生库，切换至 RIFE");
			}
			if (opt.Interpolate)
			{
				AppDebug.LogD($"补帧引擎(本作业): {(useAlh ? ("ALH Frame · " + AlhFlowService.TierName(tier)) : "RIFE")} · 作业快照 engine={opt.InterpEngine}/tier={opt.AlhTier} · 全局设置 {AppSettings.InterpEngine}/{AppSettings.AlhTier}");
				if (useAlh)
				{
					AlhFlowService.BeginRun(tier);
				}
				RifeService.BeginRun(opt.RifeModel, opt.RifeQuality, opt.RifeHalfResFlow, srcW, srcH);

				// RIFE 按补边尺寸估算激活张量。ALH 5.1 继续预留中间帧与原生分配峰值。
				long pixels = checked((long)srcW * srcH);
				if (pixels > 0)
				{
					long estimate = useAlh ? pixels * (tier == 2 ? 96 : 64) + (48L << 20)
						: RifeService.PlanForRun(srcW, srcH).Budget;
					inferenceBudget += estimate;
					MemoryGuard.Require(estimate, "补帧");
					// Large workspaces can hold more than 1 GiB after the last pair.
					// Free them before the next queued job checks its own peak budget.
					releaseLargeRife = !useAlh && RifePolicy.ReleaseAfterJob(estimate);
				}
				NcnnNet.ResetWarpStats();
			}
			if (opt.Blur is { Active: true } blurSettings)
			{
				inferenceBudget = checked(px * (blurSettings.HighQuality ? 72L : 6L) + (32L << 20));
				MemoryGuard.Require(inferenceBudget, "运动模糊");
				if (blurSettings.HighQuality)
				{
					NativeProbe.RequireAlh();
					AlhFlowService.BeginRun(1);
				}
			}
			// Original frames never need a lossy YUV -> RGB -> YUV round trip.
			// Reserve RGB working space for RIFE even when decoding to I420.
			bool planar = (opt.Interpolate || opt.Blur.HasValue) && !opt.Upscale && !opt.HasEnhance && ((srcW | srcH) & 1) == 0;
			bool parallel = !opt.Upscale || memoryPipe;
			bool allowReuse = item3 * 4 <= MaxReuseBitmapBytes;
			long reuseBudget = 0;
			if (target != null)
			{
				var modelSpec = UpscaleService.VideoModel(upModel);
				bool x2 = target.UseX2 && modelSpec.X2Param.Length > 0;
				long largeExtra = modelSpec.LargeWorkspace && !target.UseX2 && !target.UseX3 ? 256L << 20 : 0L;
				long Budget(bool pipeline, bool cache) => inferenceBudget + VideoUpscalePolicy.Peak(px, item3, pipeline, cache, x2)
					+ largeExtra + (target.SoftwareHevc ? VideoUpscalePolicy.HevcReserve(item3) : 0);
				if (target.SoftwareHevc) AppDebug.Log($"系统编码器未支持目标尺寸，使用 HEVC 软件编码保留 {target.W}×{target.H}");
				MemoryGuard.Require(Budget(false, false), "视频超分");
				if (target.SoftwareHevc)
				{
					parallel = parallel && InferenceMemoryPolicy.OverlapSoftware(MemoryGuard.AvailableBytes(),
						Budget(true, true), System.Environment.Is64BitProcess, MemoryGuard.TrimRequested);
					AppDebug.LogD(parallel ? "可用内存充足，软件编码与下一帧推理并行" : "软件编码使用串行滑窗，共用同一帧工作区");
				}
				if (parallel && !MemoryGuard.CanPipeline(Budget(true, false)))
				{
					parallel = false;
					AppDebug.Log("内存余量有限，改用串行滑窗");
				}
				try
				{
					reuseBudget = Budget(parallel, true);
					MemoryGuard.Require(reuseBudget, "连续相同帧复用");
					allowReuse = MemoryGuard.AvailableBytes().HasValue || allowReuse;
				}
				catch (MemoryBudgetException) { allowReuse = false; }
				AppDebug.LogD($"视频超分预计峰值 {Budget(parallel, allowReuse) >> 20} MiB，流水线={parallel}，相同帧复用={allowReuse}");
			}
			else
			{
				long extra = checked((planar && useAlh ? 6L : 16L) * px + 8L * item3 + (32L << 20));
				if (parallel && !MemoryGuard.CanPipeline(checked(inferenceBudget + extra)))
				{
					parallel = false;
					AppDebug.Log("内存余量有限，改用串行滑窗");
				}
				MemoryGuard.Require(checked(inferenceBudget + (planar && useAlh ? 5L : 8L) * px + 4L * item3), "视频滑窗");
			}
			// Allow overlapping work only while memory permits. Each completed
			// encode returns one slot. Under pressure wait for all submitted frames
			// before allocating another canvas. The linked flow token also covers faults.
			using var encoded = parallel && target != null ? new SemaphoreSlim(0) : null;
			using var pool = new VideoPool();
			bool compact = MemoryGuard.Constrained;
			pool.SetCompact(compact);
			if (compact) allowReuse = false;
			if (opt.Dedup && !opt.Interpolate) throw new InvalidOperationException("去除重复帧仅在补帧时可用");
			DedupSession dedup = (opt.Dedup ? new DedupSession(opt, srcFps) : null);
			var detector = dedup?.Streaming(opt, srcFps, probeBatch);
			bool interpolate = opt.Interpolate;
			// Only a pure SR job emits exactly one sample per decoded frame.
			// Its existing one-frame lookahead can avoid retaining unused full outputs.
			bool pairedUpscale = target != null && !interpolate;
			var tileBuffer = opt.Upscale ? new VideoTileBuffer() : null;
			var history = new List<double>(31);
			var tailDurs = new List<double>(5);
			int totalSrc = 0, reuseHits = 0, cutPairs = 0, recoveredCuts = 0, interpMadeAll = 0, interpDegradedAll = 0;
			int totalEstSafe = Math.Max(1, totalEst);
			emitted = 0;
			long emitPrev = 0, emitPrevPaused = 0;
			double emittedDur = 0;
			double nominal = 1.0 / Math.Max(1, srcFps);
			(int Std, int Trc, int Rng) tags = default;
			bool dualStage = false;
			if (opt.Interpolate && opt.Upscale && !useAlh && parallel && target != null)
			{
				bool upscaleUsesNpu = await UpscaleService.PrewarmVideoRunnerUsesNpuAsync(target, upModel, ct, tileBuffer!).ConfigureAwait(continueOnCapturedContext: false);
				bool rifeUsesGpu = upscaleUsesNpu && RifeService.PrewarmForDualStage(ct);
				dualStage = HybridAcceleratorPolicy.AllowVideoDualStage(
					opt.Upscale, opt.Interpolate, useAlh, upscaleUsesNpu, rifeUsesGpu,
					JobThrottle.ActiveGear, JobThrottle.CurrentThermalHeadroom(),
					MemoryGuard.AvailableBytes(refresh: false), MemoryGuard.TrimRequested,
					checked((long)srcW * srcH * 4L));
				if (dualStage)
				{
					AppDebug.Log("[异构并行] 视频「补帧 + 超分」已启用 4 级流水线：硬解 ∥ GPU RIFE ∥ NPU 超分 ∥ 硬编");
				}
			}
			AppDebug.LogD($"视频内存滑窗: {(parallel ? (dualStage ? "解码 ∥ GPU RIFE ∥ NPU 超分 ∥ 编码，队列各 1 帧" : "解码 ∥ 推理 ∥ 编码，队列各 1 帧") : "串行")}，{(planar ? "优先 I420" : "BGRA")}，无中间文件");
			// Display the source timeline rate, including fractional rates and
			// interpolation. Codec throughput limits do not define playback FPS.
			long expectedOutFrames = opt.Interpolate ? Math.Max(1L, (long)totalEstSafe * Math.Max(1, opt.InterpFactor)) : totalEstSafe;
			JobMetrics.BeginVideo(fpsTimeline, Environment.TickCount64, JobPause.TotalPausedMs, expectedOutFrames);
			JobMetrics.Stage("解码");
			JobHost.PushUnit(-1, -1);
			progress?.Report((1, "开始解码"));
			// A failed fourth stage must wake the outer flow, including a paused
			// decoder or a blocked encoder send. Preserve the original error.
			using var pipelineStop = dualStage ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
			ExceptionDispatchInfo? stageFailure = null;
			try
			{
				BoundedFlow.Run<VideoBuffer, VideoPacket>(
					token => DecodeFrames(input, srcFps, totalEst, pool, planar, detector, progress, token, alignEven: target == null),
					Render, Encode, parallel, pipelineStop?.Token ?? ct);
			}
			catch (OperationCanceledException) when (stageFailure != null && !ct.IsCancellationRequested)
			{
				stageFailure.Throw();
				throw;
			}
			if (totalSrc < 2) throw new InvalidOperationException("视频帧太少,无法处理");
			if (detector != null)
			{
				dedup.Seen = detector.Seen;
				dedup.Kept = detector.Kept + recoveredCuts;
				if (recoveredCuts > 0) AppDebug.LogD($"去重保留了 {recoveredCuts} 个原始切点");
				if (!string.IsNullOrEmpty(detector.Warning)) AppDebug.Log(detector.Warning);
			}
			AppDebug.LogD("[帧传输] 内存管线，无中间帧文件");

			void Encode(VideoPacket packet, CancellationToken token)
			{
				long started = Stopwatch.GetTimestamp();
				var frame = packet.Frame;
				enc ??= MediaFrameIO.FrameEncodeSession.Open(null, output, encKeyFps, opt.ExportQuality, input,
					rotDeg, token, fpsTimeline, tags, frame.Bitmap, frame.Planes, frame.W, frame.H,
					target != null, target?.SoftwareHevc == true, bitrateFloor, keepAudio: opt.KeepAudio,
					videoCodec: opt.VideoCodec, bitrateKbps: opt.VideoBitrateKbps,
					bitrateMode: opt.VideoBitrateMode, keyFrameSec: opt.VideoKeyFrameSec,
					localPlayback: target?.LocalPlayback == true,
					sharpen: opt.Sharpen);
				enc.FeedBorrowed(frame.Bitmap, frame.Planes, packet.Duration, packet.Last, token,
					packet.RepeatOutput, packet.CacheOutput);
				msEncode += Ms(started);
				encoded?.Release();
			}

			void Render(IEnumerable<VideoBuffer> frames, Action<VideoPacket> send, CancellationToken token)
			{
				VideoBuffer left = null, previousInput = null, previousOutput = null;
				long lastPts = 0, firstPts = 0;
				double lastDelta = nominal;
				int factor = interpolate ? opt.InterpFactor : 1;
				var span = new InterpolationSpan(factor);
				MotionBlurRenderer? blur = null;
				int lastPct = -1, reportedIndex = -1;
				int completed = 0;
				bool draining = false;
				bool slowHintShown = false;
				int renderedSamples = 0;
				int trimUpscalePending = 0;
				BlockingCollection<UpscaleStageItem>? upscaleQueue = null;
				ManualResetEventSlim? stageDrained = null;
				Task? upscaleWorker = null;
				object stageLock = new();
				int stagePending = 0;
				var secondaryRecovery = new SecondaryRecovery();
				try
				{
					if (dualStage)
					{
						upscaleQueue = new BlockingCollection<UpscaleStageItem>(1);
						stageDrained = new ManualResetEventSlim(true);
						upscaleWorker = Task.Factory.StartNew(ConsumeUpscale, CancellationToken.None,
							TaskCreationOptions.LongRunning, TaskScheduler.Default);
					}
					foreach (var next in frames)
					{
						token.ThrowIfCancellationRequested();
						JobPause.Wait(token);
						int currentTotalSrc = Volatile.Read(ref totalSrc) + 1;
						Volatile.Write(ref totalSrc, currentTotalSrc);
						JobMetrics.Frame(currentTotalSrc);
						bool pressure = MemoryGuard.Constrained;
						if (pressure != compact)
						{
							compact = pressure;
							pool.SetCompact(compact);
							if (compact)
							{
								// The encoder owns a separate retained reference to any queued frame.
								if (dualStage)
								{
									Volatile.Write(ref trimUpscalePending, 1);
								}
								else
								{
									previousInput?.Dispose();
									previousInput = null;
									previousOutput?.Dispose();
									previousOutput = null;
									tileBuffer?.Trim();
								}
								Volatile.Write(ref allowReuse, false);
								AppDebug.Log("可用内存下降，已缩减帧池并释放重复帧缓存");
							}
							else if (pairedUpscale && reuseBudget > 0)
								Volatile.Write(ref allowReuse, MemoryGuard.CanPipeline(reuseBudget));
						}
						MemoryGuard.Require(32L << 20, "视频运行余量", refresh: false);
						if (currentTotalSrc == 1)
						{
							tags = next.Tags;
							firstPts = next.Pts;
							if (opt.Blur is { Active: true } settings)
							{
								long actual = checked((long)next.W * next.H);
								if (actual > px)
									MemoryGuard.Require(checked(actual * (settings.HighQuality ? 90L : 24L) + (64L << 20)), "运动模糊");
								blur = new MotionBlurRenderer(settings, next.W, next.H);
							}
							AppDebug.LogD($"内存首帧就绪: {Ms(tTask)} ms，{next.W}×{next.H}，{(next.Planes == null ? "BGRA" : "I420")}");
							if (target != null && (next.W != target.SourceW || next.H != target.SourceH))
							{
								var adapted = target.WithDecodedSource(next.W, next.H);
								if (adapted != null)
								{
									target = adapted;
									item3 = adapted.Pixels;
									AppDebug.Log($"解码器输出 {next.W}×{next.H}（容器声明 {srcW}×{srcH}），按实际解码尺寸超分至 {target.W}×{target.H}");
								}
							}
						}
						else
						{
							lastDelta = FrameTimebase.SourceStep(lastPts, next.Pts, nominal, vfrActive);
						}
						lastPts = next.Pts;
						if (left != null)
						{
							if (left.W != next.W || left.H != next.H || (left.Planes == null) != (next.Planes == null))
								throw new InvalidOperationException("视频中途变更尺寸或格式，请分段处理");
							// A cadence grid may skip the first frame of a new shot.
							// Restore that exact anchor without polluting the cut history.
							if (!next.Keep && opt.SceneCutEnabled &&
								StreamCut(left, next, opt.SceneCut / 100.0, history, record: false))
							{
								next.Keep = true;
								recoveredCuts++;
							}
							if (!span.Append(lastDelta, next.Keep, dedup?.GridStep ?? 1,
								interpolate && lastDelta > 4 * nominal)) continue;
							if (Volatile.Read(ref emitted) == 0) AppDebug.LogD($"[解码] 首帧对就绪，距作业开始 {Ms(tTask)} ms");
							if (opt.Interpolate && Volatile.Read(ref emitted) > 0) PerfCounters.InterpDecodeReuse();
							Pair(left, next);
							if (!next.Keep) continue;
						}
						left?.ReleaseRifeBitmap();
						left?.Dispose();
						left = next.Retain();
					}
					if (left != null)
					{
						double tail = vfrActive ? FrameTimebase.TrackTail(
							left.TrackDurationUs > 0 ? left.TrackDurationUs : trackDurationUs,
							firstPts, lastPts, lastDelta > nominal * 4 ? nominal : lastDelta) : nominal;
						// Keep the last source picture for its true duration. Emit all
						// factor slots here so the muxer never guesses a VFR tail length.
						if (blur != null)
							Expose(left, null, tail, true);
						else
							for (int i = 0; i < factor; i++)
								SubmitEmit(left, tail / factor, i == factor - 1);
					}
				}
				catch
				{
					// Wake the worker before joining, even if the producer failed during pause.
					pipelineStop?.Cancel();
					throw;
				}
				finally
				{
					try
					{
						upscaleQueue?.CompleteAdding();
						upscaleWorker?.GetAwaiter().GetResult();
					}
					finally
					{
						while (upscaleQueue != null && upscaleQueue.TryTake(out var leftover))
							leftover.Dispose();
						left?.Dispose();
						previousInput?.Dispose();
						previousOutput?.Dispose();
						upscaleQueue?.Dispose();
						stageDrained?.Dispose();
						tileBuffer?.Trim();
					}
				}

				void ConsumeUpscale()
				{
					try
					{
						foreach (var item in upscaleQueue.GetConsumingEnumerable(token))
						{
							try
							{
								using (item) Emit(item.Frame, item.Duration, item.Last, item.Following);
							}
							finally
							{
								lock (stageLock)
								{
									if (--stagePending == 0) stageDrained.Set();
								}
							}
						}
					}
					catch (OperationCanceledException) when (token.IsCancellationRequested) { }
					catch (System.Exception ex)
					{
						Interlocked.CompareExchange(ref stageFailure, ExceptionDispatchInfo.Capture(ex), null);
						pipelineStop!.Cancel();
					}
				}

				void SubmitEmit(VideoBuffer source, double duration, bool last, VideoBuffer following = null)
				{
					if (!dualStage)
					{
						Emit(source, duration, last, following);
						return;
					}
					double head = JobThrottle.CurrentThermalHeadroom();
					long? free = MemoryGuard.AvailableBytes(refresh: false);
					bool trim = MemoryGuard.TrimRequested;
					int gear = JobThrottle.ActiveGear;
					bool stop = HybridAcceleratorPolicy.ShouldSuspendSecondary(head, free, trim, gear)
						|| UpscaleService.HasNpuFailure || RifeService.IsBackendDegraded;
					bool suspend = !secondaryRecovery.Allow(stop,
						HybridAcceleratorPolicy.AllowVideoDualStage(true, true, false, true, true,
							gear, head, free, trim, (long)srcW * srcH * 4), Environment.TickCount64);
					if (suspend) stageDrained!.Wait(token);
					var staged = new UpscaleStageItem(source.Retain(), duration, last, following?.Retain());
					lock (stageLock)
					{
						stagePending++;
						stageDrained!.Reset();
					}
					try
					{
						upscaleQueue!.Add(staged, token);
					}
					catch
					{
						lock (stageLock)
						{
							if (--stagePending == 0) stageDrained!.Set();
						}
						staged.Dispose();
						throw;
					}
					// After Add only the consumer or final drain owns staged. Wait outside
					// the rollback block so the next RIFE pass cannot overlap this upscale.
					if (suspend) stageDrained!.Wait(token);
				}

				void Expose(VideoBuffer a, VideoBuffer? b, double duration, bool last)
				{
					token.ThrowIfCancellationRequested();
					JobPause.Wait(token);
					long started = Stopwatch.GetTimestamp();
					using var result = new VideoBuffer(a.W, a.H, pool);
					blur!.Render(a, b, result.Planes!, nominal / Math.Max(duration, nominal), token);
					msInterp += Ms(started);
					SubmitEmit(result, duration, last);
				}

				void Pair(VideoBuffer a, VideoBuffer b)
				{
					if (blur != null)
					{
						double duration = span.Duration(0);
						bool boundary = duration > 4 * nominal || StreamCut(a, b, opt.SceneCut / 100.0, history);
						if (boundary) cutPairs++;
						Expose(a, boundary || a.SamePixels(b) ? null : b, duration, false);
						return;
					}
					int slots = span.Slots;
					SubmitEmit(a, span.Duration(0), false, pairedUpscale ? b : null);
					if (slots == 1)
					{
						if (useAlh) AlhFlowService.BreakSequence();
						return;
					}
					bool cut = !span.Hold && opt.SceneCutEnabled && StreamCut(a, b, opt.SceneCut / 100.0, history);
					if (cut) cutPairs++;
					// Exact duplicates require no optical flow, but still own every output timestamp.
					if (span.Hold || cut || a.SamePixels(b))
					{
						if (useAlh) AlhFlowService.BreakSequence();
						for (int i = 1; i < slots; i++) SubmitEmit(a, span.Duration(i), false);
						return;
					}
					if (useAlh && ((a.W | a.H) & 1) == 0 && AlhFlowService.CanInterpPair(a.W, a.H, slots))
					{
						long pairStarted = Stopwatch.GetTimestamp();
						int got = 0, cursor = 1;
						// A rejected native frame must not move subsequent frames to
						// earlier timestamps or jump back to the start of the pair.
						void Output(int index, VideoBuffer result)
						{
							while (cursor < index)
							{
								SubmitEmit(got == 0 ? a : result, span.Duration(cursor++), false);
							}
							SubmitEmit(result, span.Duration(cursor++), false);
							got++;
						}
						long start = Stopwatch.GetTimestamp();
						AlhFlowService.InterpPair(a.Bitmap, b.Bitmap, slots, null, null,
							(index, bitmap) =>
							{
								msInterp += Ms(start);
								using var result = new VideoBuffer(bitmap);
								Output(index, result);
								start = Stopwatch.GetTimestamp();
							},
							(index, bytes, offset) =>
							{
								if (a.Planes == null) return false;
								msInterp += Ms(start);
								using var result = new VideoBuffer(bytes, offset, a.W, a.H, pool);
								Output(index, result);
								start = Stopwatch.GetTimestamp();
								return true;
							}, a.Planes, b.Planes, a.W, a.H, span.Phases);
						token.ThrowIfCancellationRequested();
						interpMadeAll += got;
						interpDegradedAll += slots - 1 - got;
						while (cursor < slots) SubmitEmit(got == 0 ? a : b, span.Duration(cursor++), false);
						if (!slowHintShown && !opt.Upscale && opt.Interpolate && got > 0)
						{
							string? advice = JobMetrics.SlowFrameAdvice(Ms(pairStarted), ++renderedSamples, totalEstSafe, upscale: false);
							if (advice != null)
							{
								slowHintShown = true;
								JobMetrics.SetHint(advice);
								AppDebug.Log("[耗时提示] " + advice);
							}
						}
						return;
					}
					// Exceptional ALH spans can exceed the native 64 MiB output cap.
					if (useAlh)
					{
						AlhFlowService.BreakSequence();
						var fallback = RifeService.PlanForRun(a.W, a.H);
						long conversion = checked((long)a.W * a.H * ((a.Planes == null ? 0 : 4) + (b.Planes == null ? 0 : 4)));
						MemoryGuard.Require(checked(conversion + (releaseLargeRife ? fallback.Budget / 4 : fallback.Budget)), "ALH 转 RIFE");
						releaseLargeRife |= RifePolicy.ReleaseAfterJob(fallback.Budget);
					}
					if (useAlh) AppDebug.LogD($"ALH Frame 当前尺寸单对最多 {AlhFlowService.MaxPairFrames(a.W, a.H)} 帧，超限或尺寸不符，切换至 RIFE 补帧");
					// The exact source-plane comparison already excluded duplicates.
					var rgbA = a.RifeBitmap();
					var rgbB = b.RifeBitmap();
					var rifePair = new RifeInputPair(a.RifeIdentity, b.RifeIdentity, false);
					long rifePairStarted = Stopwatch.GetTimestamp();
					for (int i = 1; i < slots; i++)
					{
						token.ThrowIfCancellationRequested();
						JobPause.Wait(token);
						long started = Stopwatch.GetTimestamp();
						using var interpolated = new VideoBuffer(RifeService.InterpBitmap(rgbA, rgbB, span.Phase(i), token, rifePair, deferUpscale: !opt.Upscale && !opt.HasEnhance));
						token.ThrowIfCancellationRequested();
						msInterp += Ms(started);
						SubmitEmit(interpolated, span.Duration(i), false);
						interpMadeAll++;
					}
					if (!slowHintShown && !opt.Upscale && opt.Interpolate && slots > 1)
					{
						string? advice = JobMetrics.SlowFrameAdvice(Ms(rifePairStarted), ++renderedSamples, totalEstSafe, upscale: false);
						if (advice != null)
						{
							slowHintShown = true;
							JobMetrics.SetHint(advice);
							AppDebug.Log("[耗时提示] " + advice);
						}
					}
				}

				void Emit(VideoBuffer source, double duration, bool last, VideoBuffer following = null)
				{
					token.ThrowIfCancellationRequested();
					JobPause.Wait(token);
					if (Interlocked.Exchange(ref trimUpscalePending, 0) != 0)
					{
						previousInput?.Dispose();
						previousInput = null;
						previousOutput?.Dispose();
						previousOutput = null;
						tileBuffer?.Trim();
					}
					long paused = JobPause.TotalPausedMs;
					JobThrottle.ReportFrameMs(emitPrev == 0 ? 0 : Ms(emitPrev) - (paused - emitPrevPaused));
					emitPrevPaused = paused;
					emitPrev = Stopwatch.GetTimestamp();
					// Upscaling is paced by tile; avoid charging a second wait for the same work.
					if (!opt.Upscale) JobThrottle.WaitAsync(token).GetAwaiter().GetResult();
					// The right side is a look-ahead frame. Report the source frame
					// being rendered, not the one already decoded for the next pair.
					Thread.MemoryBarrier();
					int leftIndex = emitted / factor + 1;
					int current = Math.Min(last ? totalSrc : leftIndex, totalEstSafe);
					int currentEmitted = Volatile.Read(ref emitted);
					int pct = PctIn(2, 98, current, totalEstSafe);
					string stage = opt.Blur.HasValue ? "运动模糊" : opt.Upscale ? "超分" : opt.Interpolate ? "补帧" : opt.HasEnhance ? "增强" : "输出";
					JobMetrics.Stage(stage);
					if (current != reportedIndex)
					{
						reportedIndex = current;
						JobHost.PushUnit(current, totalEstSafe, stage);
					}
					if (pct != lastPct || currentEmitted % 30 == 0)
					{
						lastPct = pct;
						progress?.Report((pct, $"{stage} 第{current}帧/共{totalEstSafe}帧"));
					}
					if (opt.Upscale || opt.HasEnhance)
					{
						if (encoded != null)
						{
							bool drain = InferenceMemoryPolicy.DrainEncoder(MemoryGuard.AvailableBytes(false),
								MemoryGuard.TrimRequested, item3, target.SoftwareHevc);
							if (draining != drain)
							{
								draining = drain;
								AppDebug.LogD(drain ? "可用内存下降，等待编码端释放画布" : "可用内存恢复，继续并行编码");
							}
							while (completed < currentEmitted && encoded.Wait(drain ? Timeout.Infinite : 0, token))
								completed++;
						}
						long start = Stopwatch.GetTimestamp();
						if (previousInput != null || following != null) PerfCounters.FrameHashNoDecode();
						bool sameNext = !compact && following != null && source.SamePixels(following);
						bool reuse = pairedUpscale ? previousOutput != null : previousInput != null && source.SamePixels(previousInput);
						if (reuse)
						{
							reuseHits++;
							send(new VideoPacket(previousOutput.Retain(), duration, last, RepeatOutput: opt.Upscale));
							if (pairedUpscale && !sameNext)
							{
								previousOutput.Dispose();
								previousOutput = null;
							}
						}
						else
						{
							previousInput?.Dispose();
							previousInput = null;
							previousOutput?.Dispose();
							previousOutput = null;
							var sub = new SubStep(progress, $"{stage} 第{current}帧", pct);
							using var rendered = new VideoBuffer(UpscaleService.RenderVideoFrameAsync(source.Bitmap,
								opt, upScale, upModel, sub, token, tileBuffer,
								allowReuse && !sameNext ? following?.Bitmap : null,
								planOverride: target).GetAwaiter().GetResult());
							token.ThrowIfCancellationRequested();
							if (target != null && (rendered.W != target.W || rendered.H != target.H))
								throw new InvalidOperationException("超分输出尺寸与确认尺寸不一致，已停止导出。");
							if (pairedUpscale ? sameNext : allowReuse)
							{
								if (!pairedUpscale) previousInput = source.Retain();
								previousOutput = rendered.Retain();
							}
							send(new VideoPacket(rendered.Retain(), duration, last, CacheOutput: previousOutput != null));
						}
						long elapsed = Ms(start);
						if (opt.Upscale)
						{
							msUpscale += elapsed;
							if (!reuse && !slowHintShown)
							{
								string? advice = JobMetrics.SlowFrameAdvice(elapsed, ++renderedSamples, totalEstSafe, upscale: true);
								if (advice != null)
								{
									slowHintShown = true;
									JobMetrics.SetHint(advice);
									AppDebug.Log("[耗时提示] " + advice);
								}
							}
						}
						else msEnhance += elapsed;
						if (frameLog.ShouldLog(Environment.TickCount64, currentEmitted + 1, totalEstSafe))
							AppDebug.LogD(JobMetrics.FrameSample(stage, currentEmitted + 1, elapsed, reuse, frameLog.TakeSuppressedSinceLog()) +
								(reuse ? "" : tileBuffer?.FrameStats()));
					}
					else send(new VideoPacket(source.Retain(), duration, last));
					Volatile.Write(ref emitted, currentEmitted + 1);
					emittedDur += duration;
					tailDurs.Add(duration);
					if (tailDurs.Count > 5) tailDurs.RemoveAt(0);
				}
			}
			if (enc == null || emitted == 0)
			{
				throw new InvalidOperationException("视频帧太少,无法处理");
			}
			long timestamp5 = Stopwatch.GetTimestamp();
			enc.PreserveFrameCount = true;
			JobMetrics.Stage("合并音轨与封装");
			JobHost.PushUnit(-1, -1);
			progress?.Report((99, "合并音轨与封装"));
			enc.Finish(null, ct);
			msEncode += Ms(timestamp5);
			int contentFrames = enc.FedFrames;
			int tailHoldFrames = enc.TailHoldFrames;
			int outputFrames = enc.OutputFrames;
			if (emitted > 0)
			{
				AppDebug.LogD($"时长表: 内容 {contentFrames} 帧 + 尾保持补 {tailHoldFrames} 帧 = {outputFrames} 输出帧,内容合计 {emittedDur:0.###} 秒(源 {srcDur:0.###} 秒);差值 {emittedDur - srcDur:+0.000;-0.000;0.000} 秒;末 5 项 " + string.Join(", ", tailDurs.Select((double d) => $"{d * 1000.0:0.#}ms")));
			}
			AppDebug.LogD("音频:" + enc.AudioNote);
			if (enc.AudioNote.Contains("无声", StringComparison.Ordinal) && !enc.AudioNote.Contains("没有音频轨", StringComparison.Ordinal))
			{
				AppDebug.Log("⚠ 输出视频没有声音(源音轨写入失败)");
			}
			if (opt.Blur.HasValue)
			{
				LogPhase("运动模糊", msInterp, emitted);
				AppDebug.LogD($"运动模糊保护切镜或长停顿 {cutPairs} 次");
			}
			if (opt.Interpolate)
			{
				LogPhase("补帧", msInterp, emitted);
				(long same, long ran) tuple7 = RifeService.StatsSnapshot();
				long num41 = tuple7.ran + tuple7.same;
				if (!useAlh || tuple7.ran > 0)
					AppDebug.LogD($"[RIFE] 推理 {tuple7.ran} 次，帧对内复用 {RifeService.ReusedInputs} 次，相邻帧复用 {RifeService.AdvancedInputs} 次");
				AppDebug.LogD($"RIFE 统计: 共 {num41} 次请求 → 完全相同跳过 {tuple7.same},实际推理 {tuple7.ran}" + ((num41 > 0) ? $"(跳过占比 {(double)tuple7.same * 100.0 / (double)num41:0.#}%)" : "") + (opt.SceneCutEnabled ? $" · 转场切点 {cutPairs} 对不插帧(阈值 {(double)opt.SceneCut / 100.0:0.00})" : " · 转场判定关，静止画面与时间戳停顿保留"));
				AppDebug.Log($"补帧完成:净增 {outputFrames - totalSrc} 帧，实际生成 {interpMadeAll} 张中间画面" + ((tuple7.same > 0) ? $"(其中 {tuple7.same} 对帧完全相同,直接沿用前一帧)" : "") + ((interpDegradedAll > 0) ? $";{interpDegradedAll} 张插值帧生成失败,已回退至源帧" : ""));
			}
			if (opt.Upscale)
			{
				LogPhase("超分", msUpscale, emitted);
				if (tileBuffer?.Reuse.Examined > 0)
				{
					var tiles = tileBuffer.Reuse;
					AppDebug.LogD($"超分分块复用 {tiles.Hits}/{tiles.Examined}，缓存峰值 {tiles.PeakBytes / 1048576.0:0.#} MiB");
				}
				if (reuseHits > 0)
				{
					AppDebug.LogD($"[超分] 复用相同帧 {reuseHits}/{emitted}，复用率 {(double)reuseHits * 100.0 / Math.Max(1, emitted):0.#}%");
				}
			}
			else if (opt.HasEnhance)
			{
				LogPhase("增强(不放大)", msEnhance, emitted);
			}
			LogPhase("合帧", msEncode, outputFrames);
			if (dedup != null && dedup.Seen > 0)
			{
				long num42 = dedup.Seen - dedup.Kept;
				double value6 = dedup.Kept / Math.Max(0.001, emittedDur);
				AppDebug.Log($"[去重] 输入 {dedup.Seen} 帧 · 去除 {num42} 帧" + ((dedup.Seen > 1) ? $"({(double)num42 * 100.0 / (double)dedup.Seen:0.0}%)，源 {srcFps:0.###} fps，平均保留 {value6:0.###} fps（含首尾）" : "") + " · 使用策略 " + dedup.ActualText);
			}
			AppDebug.LogD($"流水线完成: 源帧 {totalSrc} · 输出帧 {outputFrames}" + ((tailHoldFrames > 0) ? $"(内容 {contentFrames} + 尾保持补 {tailHoldFrames})" : ""));
			if (enc.SkippedFrames > 0)
			{
				AppDebug.Log($"⚠ 编码器跳过 {enc.SkippedFrames} 帧，已按原时间轴补偿时长");
			}
			enc.Dispose();
			enc = null;
			try
			{
				long num43 = Ms(tTask);
				long num44 = 0L;
				try
				{
					if (File.Exists(output))
					{
						num44 = new FileInfo(output).Length;
					}
				}
				catch
				{
				}
				double num45 = emittedDur;
				long num46 = 0;
				try
				{
					num46 = await VideoProbe.RunAsync(() => MediaFrameIO.ProbeDurationMs(output), ct, 2000)
						.ConfigureAwait(false);
				}
				catch (System.TimeoutException) { AppDebug.LogD("成片时长读取超时，使用已编码时间轴统计"); }
				if (num46 > 0)
				{
					num45 = (double)num46 / 1000.0;
				}
				AppDebug.LogD("===== 视频处理结束 =====");
				if (frameLog.Seen > 0)
				{
					AppDebug.LogD($"[帧采样] 总计 {frameLog.Seen} 帧，记录 {frameLog.Written} 条，省略 {frameLog.SuppressedTotal} 条");
				}
				long wallMs = Android.OS.SystemClock.ElapsedRealtime() - wallStart;
				long sleepMs = wallMs - (Android.OS.SystemClock.UptimeMillis() - awakeStart);
				if (sleepMs >= 2000)
					AppDebug.Log($"处理期间系统休眠约 {sleepMs / 1000.0:0.#} 秒，可检查后台耗电限制和电池优化设置");
				string elapsedText = sleepMs >= 2000
					? $"总耗时: {wallMs / 1000.0:0.##} 秒（不含系统休眠 {num43 / 1000.0:0.##} 秒）"
					: $"总耗时: {num43 / 1000.0:0.##} 秒";
				AppDebug.Log($"{elapsedText} · 源 {srcDur:0.###} 秒 → 成片 {num45:0.###} 秒(差 {num45 - srcDur:+0.000;-0.000;0.000} 秒)· {totalSrc} 源帧 → {outputFrames} 输出帧" + ((tailHoldFrames > 0) ? $"(内容 {contentFrames} + 尾保持补 {tailHoldFrames})" : ""));
				try
				{
					AppDebug.LogD($"GC(自进程启动): gen0 {GC.CollectionCount(0)} · gen1 {GC.CollectionCount(1)} · gen2 {GC.CollectionCount(2)} · 当前占用 {GC.GetTotalMemory(forceFullCollection: false) / 1024 / 1024} MB");
				}
				catch
				{
				}
				AppDebug.LogD($"输出大小: {AppDebug.SizeText(num44)} · 平均码率约 {((num45 > 0.0) ? ((double)(num44 * 8) / num45 / 1000000.0) : 0.0):0.##} Mbps");
				if (opt.Interpolate)
				{
					double num47 = msInterp / Math.Max(1, emitted);
					string engineNow = (useAlh ? (AlhFlowService.ConfigSummary() + " · 作业档位 " + AlhFlowService.TierName(AlhFlowService.ActiveTier)) : RifeService.ConfigSummary());
					AppDebug.LogD($"[补帧] {engineNow}，输出 {emitted} 帧，插值 {interpMadeAll} 帧，平均每张插值帧 {(interpMadeAll > 0 ? msInterp / (double)interpMadeAll : 0):0.##} ms");
					if (!useAlh)
					{
						try
						{
							string text4 = NcnnNet.WarpStatsLine(msInterp);
							if (text4 != null)
							{
								AppDebug.LogD("补帧内部构成: " + text4 + " · librifewarp.so 版本 " + (NcnnNet.WarpBuildTag() ?? "旧版(无版本导出,多线程未生效)"));
							}
						}
						catch
						{
						}
					}
					if (srcW > 0 && srcH > 0)
					{
						double num48 = num47 / ((double)srcW * (double)srcH / 1000000.0);
						// 按引擎分开存:ALH 不再污染 RIFE 的测速记录(反之亦然)。
						if (useAlh)
						{
							AppSettings.AlhMsPerMPix = num48;
							AppSettings.AlhMsNote = $"{srcW}×{srcH} · 倍率 {opt.InterpFactor}x · {AlhFlowService.TierName(AlhFlowService.ActiveTier)} · {AlhFlowService.BuildTag()}";
						}
						else
						{
							AppSettings.RifeMsPerMPix = num48;
							AppSettings.RifeMsNote = $"{srcW}×{srcH} · {RifeService.ConfigSummary()}";
						}
					}
				}
				AppDebug.LogD("================================");
			}
			catch
			{
			}
			if (!ct.IsCancellationRequested)
			{
				UpscaleService.SaveTiming(tileBuffer);
				if (opt.Interpolate && !useAlh) RifeService.SaveTiming();
			}
			progress?.Report((100, "完成"));
			AppDebug.Log("全部完成");
		}
		catch (System.Exception ex10)
		{
			jobFailed = !(ex10 is OperationCanceledException && ct.IsCancellationRequested);
			if (!jobFailed)
			{
				AppDebug.Log("任务已取消");
			}
			else
			{
				AppDebug.LogException("VideoService.ProcessCoreAsync", ex10);
			}
			throw;
		}
		finally
		{
			try
			{
				enc?.Dispose();
			}
			catch
			{
			}
			JobMetrics.EndVideo();
			if (opt.Interpolate || opt.Blur is { Active: true, HighQuality: true }) AlhFlowService.EndRun();
			lock (_idleReleaseLock)
			{
				if (_inferenceRuns == 1 && !UpscaleService.AnyInFlight && !RifeService.AnyInFlight)
					ReleaseAfterVideo();
			}

			void ReleaseAfterVideo()
			{
				if (jobFailed || ct.IsCancellationRequested)
				{
					ReleaseIdleNetworksFresh(jobFailed ? "作业失败" : "任务已取消");
					return;
				}
				int upModelDone = opt.UpscaleModel >= 0 ? VideoUpscalePolicy.Model(opt.UpscaleModel) : UpscaleService.VideoModelIndex;
				if (opt.UpscalePlan?.SoftwareHevc == true || (opt.Upscale && UpscaleService.VideoModel(upModelDone).LargeWorkspace))
					UpscaleService.ResetSession();
				if (releaseLargeRife)
				{
					RifeService.ResetSession();
					AppDebug.LogD("[资源释放] 大尺寸补帧完成，即时释放 RIFE 网络和工作区");
				}
			}
		}
	}

	private static void LogPhase(string name, long ms, int frames)
	{
		AppDebug.LogD((frames > 0) ? $"[处理阶段] {name} {(double)ms / 1000.0:0.##} 秒({frames} 帧)" : $"[处理阶段] {name} {(double)ms / 1000.0:0.##} 秒");
	}

	private static string DedupModeName(VideoOptions o)
	{
		return o.DedupLevel switch
		{
			0 => "智能检测",
			1 => "动漫模式",
			_ => o.DedupAlgo switch
			{
				1 => "手动-帧差+SSIM",
				2 => "手动-重复帧检测",
				3 => "手动-画面变化阈值",
				_ => "手动-内容帧率采样",
			},
		};
	}

	private static string ModelLabelFor(VideoOptions o)
	{
		int num = ((o.UpscaleModel >= 0) ? VideoUpscalePolicy.Model(o.UpscaleModel) : UpscaleService.VideoModelIndex);
		return UpscaleService.VideoModel(num).Label;
	}

	private static string DescribeOptions(VideoOptions o)
	{
		try
		{
			if (o.Blur is { } blur) return $"运动模糊 · {blur} · 保留源帧率";
			string value = (o.SceneCutEnabled ? $"转场判定 {o.SceneCut}" : "转场判定 关");
			string text = (o.Dedup ? (o.DedupLevel switch
			{
				2 => o.DedupAlgo switch
				{
					1 => $"开({DedupModeName(o)}/快筛 {o.DedupSadThr:0.##}/相似度 {o.DedupSsimThr:0.###}/微动防线 {(o.DedupProtectSmallMotion ? "开" : "关")})",
					2 => $"开({DedupModeName(o)}/变化 {o.DedupHi}/相似 {o.DedupLo}/比例 {o.DedupFrac:0.##})",
					3 => $"开({DedupModeName(o)}/阈值 {o.DedupSceneThr:0.###})",
					_ => $"开({DedupModeName(o)} {o.DedupFps:0.##}fps/相位对齐 {(o.DedupPhaseAlign ? "开" : "关")})",
				},
				1 => $"开({DedupModeName(o)}/{DedupAlgorithms.AnimeLabel(o.DedupAnime)}/相位对齐 {(o.DedupPhaseAlign ? "开" : "关")})",
				_ => $"开({DedupModeName(o)}/{DedupTier.Name(o.DedupSmart)})",
			}) : "关");
			string value2 = text;
			string text5 = (o.Upscale ? ("开(" + UpscaleService.ScaleLabel(o.UpscaleScale) + " · 模型 " + ModelLabelFor(o) + ")") : "关");
			text = $"超分 {text5} · 补帧 {(o.Interpolate ? $"{o.InterpFactor}x · {value}" : "关")} · 去除重复帧 {value2}";
			string text2 = (o.HasEnhance ? ($" · 清晰度 {o.Clarity} · 锐化 {o.Sharpen} · 钝化蒙版 {o.Unsharp} · 去雾 {o.Dehaze} · 细节 {o.Detail} · 去模糊 {o.Deblur}" + (o.Upscale ? "" : " · ⚠ 超分关:增强按「只增强不放大」单独跑一趟")) : "");
			string text3 = "MP4 导出质量 " + VideoExportQuality.Name(o.ExportQuality)
				+ $" · 编码格式 {VideoExportEncoding.CodecName(o.VideoCodec)} · 目标码率 {VideoExportEncoding.BitrateName(o.VideoBitrateKbps)}"
				+ $" · 码率模式 {VideoExportEncoding.BitrateModeName(o.VideoBitrateMode)} · 关键帧间隔 {VideoExportEncoding.KeyFrameSecName(o.VideoKeyFrameSec)}";
			string text4 = o.VfrMode switch
			{
				0 => "关",
				2 => "始终按真实时间轴",
				_ => "自动",
			};
			return text + text2 + " · " + text3 + (o.Interpolate ? " · 输出帧率 源帧率×补帧倍数" : " · 保留源帧率") + " · VFR " + text4;
		}
		catch
		{
			return "未知";
		}
	}

	internal static Task<VideoSourceInfo> ProbeSourceAsync(string input, bool readBitrate, CancellationToken ct)
		=> VideoProbe.RunAsync(() =>
		{
			var size = MediaFrameIO.ProbeSize(input, out long trackDurationUs);
			ct.ThrowIfCancellationRequested();
			var meta = ReadMetadata(input, trackDurationUs, ct);
			ct.ThrowIfCancellationRequested();
			if (meta.fps <= 0) AppDebug.Log("⚠ 无法读取源帧率，按 30 fps 处理，输出节奏可能与原片不同");
			double fps = meta.fps > 0 ? meta.fps : 30;
			int count = meta.frames > 0 ? meta.frames :
				(int)Math.Clamp(Math.Round(meta.dur * fps), 0, int.MaxValue);
			return new VideoSourceInfo(input, size.w, size.h, trackDurationUs, meta.dur, fps, count,
				meta.rotation, readBitrate ? MediaFrameIO.SourceBitrate(input, meta.dur) : 0);
		}, ct);

	public static async Task<(double dur, double fps)> ProbeMediaAsync(string input, long trackDurationUs = 0)
	{
		var meta = await VideoProbe.RunAsync(() => ReadMetadata(input, trackDurationUs, CancellationToken.None),
			CancellationToken.None).ConfigureAwait(false);
		return (meta.dur, meta.fps);
	}

	private static (double dur, double fps, int frames, int rotation) ReadMetadata(
		string input, long trackDurationUs, CancellationToken ct)
	{
		double duration = Math.Max(0, trackDurationUs) / 1000000.0;
		double fps = 0;
		int frames = 0, rotation = 0;
		try
		{
			using var reader = new MediaMetadataRetriever();
			try
			{
				reader.SetDataSource(input);
				ct.ThrowIfCancellationRequested();
				// Video track duration excludes audio priming. Read rotation, rate and
				// frame count through the same retriever instead of reopening the file.
				if (duration <= 0 && long.TryParse(reader.ExtractMetadata(MetadataKey.Duration), out long ms))
					duration = Math.Max(0, ms) / 1000.0;
				if (int.TryParse(reader.ExtractMetadata(MetadataKey.VideoRotation), out int degrees))
					rotation = (degrees % 360 + 360) % 360;
				if (OperatingSystem.IsAndroidVersionAtLeast(28))
					int.TryParse(reader.ExtractMetadata(MetadataKey.VideoFrameCount), out frames);
				if (duration > 0 && frames / duration is >= 1 and <= 480)
					fps = frames / duration;
				else if (double.TryParse(reader.ExtractMetadata(MetadataKey.CaptureFramerate),
					System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
					out double capture) && capture is > 0 and <= 480)
					fps = capture;
			}
			finally { reader.Release(); }
		}
		catch (System.Exception ex) when (ex is not OperationCanceledException)
		{
			AppDebug.LogD("视频元数据读取失败，尝试时间戳：" + ex.GetType().Name);
		}
		ct.ThrowIfCancellationRequested();
		if (fps <= 0)
		{
			double estimate = MediaFrameIO.ProbeFpsFromDeltas(input);
			if (estimate is > 0 and <= 480) fps = estimate;
		}
		return (duration, fps, frames, rotation);
	}

	public static bool DetectVfr(string input)
	{
		try
		{
			List<double> list = MediaFrameIO.SampleFrameDeltasUs(input);
			if (list.Count < 10)
			{
				return false;
			}
			list.Sort();
			double num = list[list.Count / 2];
			if (num <= 0.0)
			{
				return false;
			}
			int num2 = 0;
			foreach (double item in list)
			{
				if (Math.Abs(item - num) > num * 0.25)
				{
					num2++;
				}
			}
			double num3 = (double)num2 / (double)list.Count;
			if (num3 > 0.15)
			{
				AppDebug.LogD($"VFR 判定: 采样 {list.Count} 个间隔,中位数 {num / 1000.0:0.##}ms,偏离占比 {num3:P0} → 可变帧率");
			}
			return num3 > 0.15;
		}
		catch
		{
			return false;
		}
	}

	public static List<string> DedupFrames(List<string> frames, out List<int>? keptIdx, int level = 0, int fps = 12, int smart = 0, int anime = 0, double srcFps = 30.0, IProgress<(int pct, string msg)>? progress = null)
	{
		VideoOptions opt = new VideoOptions
		{
			Dedup = true,
			DedupLevel = level,
			DedupFps = fps,
			DedupSmart = smart,
			DedupAnime = anime
		};
		List<MediaFrameIO.BatchFrame> list = new List<MediaFrameIO.BatchFrame>(frames.Count);
		for (int i = 0; i < frames.Count; i++)
		{
			list.Add(new MediaFrameIO.BatchFrame(i, i, frames[i]));
		}
		List<MediaFrameIO.BatchFrame> list2 = new DedupSession(opt, srcFps).Filter(list, isLast: true, progress, 31, 39, CancellationToken.None);
		if (frames.Count > 0 && list2.Count == 0)
		{
			list2 = new List<MediaFrameIO.BatchFrame> { list[0] };
		}
		keptIdx = new List<int>(list2.Count);
		List<string> list3 = new List<string>(list2.Count);
		foreach (MediaFrameIO.BatchFrame item in list2)
		{
			keptIdx.Add(item.Index);
			list3.Add(item.Path);
		}
		return list3;
	}

	/// <summary>
	/// 按电脑免费版 SampleGray(file, scale=16) 口径加载下采样 BT.601 灰度图：
	/// 优先用 2 的幂 InSampleSize 解码降负载，再步进采样至 origW/16 × origH/16。
	/// </summary>
	private static DedupGrayFrame LoadScale16Gray(string path)
	{
		try
		{
			BitmapFactory.Options bounds = new BitmapFactory.Options
			{
				InJustDecodeBounds = true
			};
			BitmapFactory.DecodeFile(path, bounds);
			int origW = bounds.OutWidth;
			int origH = bounds.OutHeight;
			if (origW <= 0 || origH <= 0)
			{
				return DedupGrayFrame.Invalid;
			}
			int targetW = Math.Max(1, origW / DedupAlgorithms.DefaultScale);
			int targetH = Math.Max(1, origH / DedupAlgorithms.DefaultScale);
			int sample = 1;
			while (sample < DedupAlgorithms.DefaultScale && origW / (sample * 2) >= targetW && origH / (sample * 2) >= targetH)
			{
				sample *= 2;
			}
			BitmapFactory.Options options = new BitmapFactory.Options
			{
				InSampleSize = sample,
				InPreferredConfig = Bitmap.Config.Argb8888
			};
			using Bitmap bitmap = BitmapFactory.DecodeFile(path, options);
			if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
			{
				return DedupGrayFrame.Invalid;
			}
			int bw = bitmap.Width;
			int bh = bitmap.Height;
			int[] pixels = new int[bw * bh];
			bitmap.GetPixels(pixels, 0, bw, 0, 0, bw, bh);
			int remStep = Math.Max(1, DedupAlgorithms.DefaultScale / sample);
			return (remStep <= 1)
				? DedupGrayFrame.FromArgbFull(pixels, bw, bh)
				: DedupGrayFrame.FromArgbDownsampled(pixels, bw, bh, remStep);
		}
		catch
		{
			return DedupGrayFrame.Invalid;
		}
	}

	/// <summary>
	/// 重复帧检测(mpdecimate)专用亮度平面加载：保留 8×8 块结构，长边超过 640 时按 2 的幂降采样防大帧 OOM。
	/// </summary>
	private static DedupGrayFrame LoadMpDecimateGray(string path)
	{
		try
		{
			BitmapFactory.Options bounds = new BitmapFactory.Options
			{
				InJustDecodeBounds = true
			};
			BitmapFactory.DecodeFile(path, bounds);
			int origW = bounds.OutWidth;
			int origH = bounds.OutHeight;
			if (origW <= 0 || origH <= 0)
			{
				return DedupGrayFrame.Invalid;
			}
			int sample = 1;
			while (Math.Max(origW / sample, origH / sample) > 640 && Math.Min(origW / (sample * 2), origH / (sample * 2)) >= 16)
			{
				sample *= 2;
			}
			BitmapFactory.Options options = new BitmapFactory.Options
			{
				InSampleSize = sample,
				InPreferredConfig = Bitmap.Config.Argb8888
			};
			using Bitmap bitmap = BitmapFactory.DecodeFile(path, options);
			if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
			{
				return DedupGrayFrame.Invalid;
			}
			int bw = bitmap.Width;
			int bh = bitmap.Height;
			int[] pixels = new int[bw * bh];
			bitmap.GetPixels(pixels, 0, bw, 0, 0, bw, bh);
			return DedupGrayFrame.FromArgbFull(pixels, bw, bh);
		}
		catch
		{
			return DedupGrayFrame.Invalid;
		}
	}

	private static byte[] ProbeBitmap(SKBitmap source, out int ar, out int ag, out int ab)
	{
		using var thumb = source.Resize(new SKImageInfo(32, 32), SKFilterQuality.Medium)
			?? throw new InvalidOperationException("转场缩略图失败");
		var pixels = thumb.Pixels;
		var gray = new byte[pixels.Length];
		ar = ag = ab = 0;
		for (int i = 0; i < pixels.Length; i++)
		{
			var c = pixels[i];
			ar += c.Red; ag += c.Green; ab += c.Blue;
			gray[i] = (byte)((77 * c.Red + 150 * c.Green + 29 * c.Blue) >> 8);
		}
		ar /= pixels.Length; ag /= pixels.Length; ab /= pixels.Length;
		return gray;
	}
}
