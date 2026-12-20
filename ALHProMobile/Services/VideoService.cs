using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using Android.Media;
using Java.Lang;
using Microsoft.Maui.Storage;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class VideoService
{
	public class VideoOptions
	{
		public bool Upscale { get; set; }

		public double UpscaleScale { get; set; } = 2.0;

		/// <summary>-1 = 沿用设置里的「视频模型」;0/1 = 该作业指定模型。补帧作业固定为 -1。</summary>
		public int UpscaleModel { get; set; } = -1;

		public bool Interpolate { get; set; }

		public int InterpFactor { get; set; } = 2;

		/// <summary>-1 = 沿用设置里的补帧引擎;0 = RIFE;1 = ALH Frame。非补帧作业保持 -1。</summary>
		public int InterpEngine { get; set; } = -1;

		/// <summary>-1 = 沿用设置里的 ALH 档位;0 = Lite;1 = 标准;2 = Pro。非补帧作业保持 -1。</summary>
		public int AlhTier { get; set; } = -1;

		public bool SceneCutEnabled { get; set; } = true;

		public int SceneCut { get; set; } = 40;

		public int Denoise { get; set; }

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

		public int DedupFps { get; set; } = 12;

		public int DedupAlgo { get; set; }

		public double DedupSadThr { get; set; } = 3.0;

		public double DedupSsimThr { get; set; } = 0.97;

		public bool DedupPerFrame
		{
			get
			{
				if (DedupLevel != 0)
				{
					if (DedupLevel == 2)
					{
						return DedupAlgo == 1;
					}
					return false;
				}
				return true;
			}
		}

		public int VfrMode { get; set; } = 1;

		public bool HighQuality { get; set; }

		public bool HasEnhance
		{
			get
			{
				if (Denoise <= 0 && Sharpen <= 0 && Clarity <= 0 && Unsharp <= 0 && Dehaze <= 0 && Detail <= 0)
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
		private readonly VideoOptions _opt;

		private readonly double _srcFps;

		private bool _first = true;

		private bool _grid;

		private int _step = 1;

		private int _firstGrid = 1;

		private DedupPlanner? _planner;

		public int Seen;

		public int Kept;

		private bool ManualSsim
		{
			get
			{
				if (_opt.DedupLevel == 2)
				{
					return _opt.DedupAlgo == 1;
				}
				return false;
			}
		}

		private double MeanTol => ManualSsim ? DedupGuard.ClampMeanTol(_opt.DedupSadThr) : DedupGuard.AutoMeanTol;

		private double SsimTol => ManualSsim ? DedupGuard.ClampSsimTol(_opt.DedupSsimThr) : DedupGuard.AutoSsimTol;

		public bool UsesGrid => _grid;

		public string ActualText
		{
			get
			{
				if (_grid)
				{
					return $"按拍数采样(每 {_step} 帧留 1,变化帧保护)";
				}
				return $"逐帧比对(快筛 {MeanTol:0.##} / 相似度 {SsimTol:0.###},淡变/局部变化保护)";
			}
		}

		public DedupSession(VideoOptions opt, double srcFps)
		{
			_opt = opt;
			_srcFps = srcFps;
			_step = 1;
			_firstGrid = 1;
		}

		public List<MediaFrameIO.BatchFrame> Filter(List<MediaFrameIO.BatchFrame> batch, bool isLast, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct, int totalEstSafe = 0)
		{
			List<MediaFrameIO.BatchFrame> kept = new List<MediaFrameIO.BatchFrame>(batch.Count);
			int removedBase = Seen - Kept;
			int seenInBatch = 0;
			long stepT0 = Stopwatch.GetTimestamp();
			if (batch.Count == 0)
			{
				return Done(kept);
			}
			if (_first)
			{
				_first = false;
				Decide(batch, progress, pctBase, pctRange);
			}
			if (_planner == null)
			{
				_planner = new DedupPlanner(_grid, _step, ManualSsim, _opt.DedupSadThr, _opt.DedupSsimThr, _firstGrid);
			}
			for (int i = 0; i < batch.Count; i++)
			{
				ct.ThrowIfCancellationRequested();
				bool isFirstFrame = Seen == 0 && i == 0;
				bool isLastFrame = isLast && i == batch.Count - 1;
				seenInBatch++;
				DedupSample sample = LoadDedupSample(batch[i].Path);
				if (_planner.ShouldKeep(batch[i].Index, sample, isFirstFrame, isLastFrame, out _))
				{
					kept.Add(batch[i]);
				}
				Step(batch[i].Index, i == batch.Count - 1);
			}
			progress?.Report((pctBase + pctRange, "去重完成"));
			return Done(kept);
			List<MediaFrameIO.BatchFrame> Done(List<MediaFrameIO.BatchFrame> k)
			{
				Seen += batch.Count;
				Kept += k.Count;
				return k;
			}
			void Step(int index, bool force)
			{
				if (totalEstSafe > 0 && batch.Count != 0 && (force || Ms(stepT0) >= 150))
				{
					stepT0 = Stopwatch.GetTimestamp();
					string text = $"去重 {Math.Min(index + 1, totalEstSafe)}/{totalEstSafe} · 共去重 {removedBase + seenInBatch - kept.Count} 帧";
					progress?.Report((pctBase + pctRange * seenInBatch / batch.Count, text));
					AppDebug.Log(text);
				}
			}
		}

		private void Decide(List<MediaFrameIO.BatchFrame> batch, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange)
		{
			List<string> list = new List<string>(batch.Count);
			foreach (MediaFrameIO.BatchFrame item3 in batch)
			{
				list.Add(item3.Path);
			}
			int sw;
			if (_opt.DedupLevel == 0)
			{
				progress?.Report((pctBase, "去重:识别拍数"));
				(double fps, double conf, double gap) tuple = EstimateContentFps(list, _srcFps, progress);
				double item = tuple.fps;
				double item2 = tuple.conf;
				sw = _opt.DedupSmart;
				double num = sw switch
				{
					1 => 0.35, 
					2 => 0.7, 
					_ => 0.5, 
				};
				bool flag = IsCommonFps(item, _srcFps);
				if (item <= 0.5 || item2 < num || (_opt.DedupSmart == 2 && !flag))
				{
					progress?.Report((pctBase + pctRange / 2, "未识别出拍数,改用保守去重"));
					AppDebug.LogD($"去重:未识别出稳定拍数({item:0.##}fps · 置信 {item2:0%})→ 改逐帧比对,快筛 {MeanTol:0.##} / 相似度 {SsimTol:0.###}");
					AppDebug.Log("去重:未识别出稳定拍数,改用逐帧比对");
					_grid = false;
				}
				else
				{
					double a = _srcFps / item;
					_step = Math.Max(1, (int)Math.Round(a));
					_grid = true;
					AppDebug.LogD($"去重:识别到稳定拍数,内容帧率 ≈{item:0.##}fps(置信 {item2:0%})· 每 {_step} 帧留 1");
					AppDebug.Log($"去重:识别到稳定拍数,每 {_step} 帧留 1");
				}
			}
			else if (ManualSsim)
			{
				_grid = false;
				AppDebug.LogD($"去重:逐帧比对(帧差快筛 {MeanTol:0.##} / 相似度 {SsimTol:0.###},淡变/局部变化保护)");
				progress?.Report((pctBase, "去重:逐帧比对(帧差+SSIM)"));
			}
			else
			{
				double num2;
				if (_opt.DedupLevel == 2)
				{
					num2 = _opt.DedupFps;
				}
				else
				{
					sw = _opt.DedupAnime;
					num2 = sw switch
					{
						1 => _srcFps / 3.0, 
						2 => _srcFps / 2.5, 
						3 => _srcFps / 1.5, 
						4 => _srcFps / 4.0, 
						_ => _srcFps / 2.0, 
					};
				}
				double num3 = num2;
				_step = Math.Max(1, (int)Math.Round(_srcFps / num3));
				_grid = true;
				AppDebug.Log($"去重:按拍数采样(内容帧率 ≈{num3:0.##}fps)· 每 {_step} 帧留 1");
			}
			// ── 智能档的"拍数"结论必须现场验证 ──────────────────────────────
			// EstimateContentFps 只看 16x16 亮度:整段素材**色相在变但亮度不变**(色卡、
			//   霓虹、纯色切换)时它会把变化当成"没有变化",算出极低的内容帧率,于是每 23 帧
			//   才留 1 帧 —— 实测把 300 帧的素材删成 13 帧,成片成了幻灯片。
			// 判据:隔着 _step 的两帧必须"基本一模一样"才算重复帧;差一点就算假设不成立,
			//   退回逐帧比对(宁可少删,不能删掉画面)。亮度与颜色两个信号都用。
			if (_grid && _opt.DedupLevel == 0 && batch.Count > _step + 2)
			{
				int probes = 0;
				int changed = 0;
				for (int i = 0; i + _step < batch.Count && probes < 24; i += _step)
				{
					int pa, pb;
					byte[] ga = SampleGray(batch[i].Path, 16, out pa, out pb);
					byte[] gb = SampleGray(batch[i + _step].Path, 16, out pa, out pb);
					double luma = MeanAbsDiff(ga, gb);
					AreaProbe(batch[i].Path, 8, 8, out int ar1, out int ag1, out int ab1);
					AreaProbe(batch[i + _step].Path, 8, 8, out int ar2, out int ag2, out int ab2);
					bool colorMoved = ar1 >= 0 && ar2 >= 0 &&
						(Math.Abs(ar1 - ar2) + Math.Abs(ag1 - ag2) + Math.Abs(ab1 - ab2)) >= 24;
					if (luma > 4.0 || colorMoved)
					{
						changed++;
					}
					probes++;
				}
				if (probes > 0 && changed * 2 > probes)
				{
					_grid = false;
					AppDebug.LogD($"去重:每 {_step} 帧采样站不住({changed}/{probes} 组仍有变化)→ 改逐帧比对");
					AppDebug.Log("去重:拍数判断不可靠,改用逐帧比对");
					progress?.Report((pctBase + pctRange / 2, "去重:改用逐帧比对"));
				}
			}
			// 拍数网格的起点:从 0 开始按拍数留帧时,首帧在整段静止时也应保留(旧逻辑取模会漏掉片头并让时基变短)。
			// 这里只找内容真正开始变化的帧作为网格锚点;找不到就按 _step 间隔留基准帧(首帧由规划器强制保留)。
			// 真正的“不删变化帧”由 DedupPlanner 逐帧检查保证:非基准帧只要不是上一保留帧的近似重复就保留并重新锚定。
			_firstGrid = _step;
			if (_grid && _step > 1)
			{
				int probeLimit = Math.Min(batch.Count, 50);
				int sw2;
				int sh2;
				byte[] prevGray = ((probeLimit > 1) ? SampleGray(batch[0].Path, 16, out sw2, out sh2) : null);
				for (int i = 1; i < probeLimit; i++)
				{
					byte[] curGray = SampleGray(batch[i].Path, 16, out sw2, out sh2);
					if (prevGray != null && prevGray.Length > 1 && prevGray.Length == curGray.Length && MeanAbsDiff(prevGray, curGray) > 4.0)
					{
						_firstGrid = i;
						break;
					}
					prevGray = curGray;
				}
			}
			progress?.Report((pctBase + pctRange, "去重完成"));
		}
	}

	private const int DefaultBatchFrames = 2000;

	private const int MinBatchFrames = 4;

	private const long TargetBatchBytes = 629145600L;

	private const int MaxNkPerPair = 12;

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
			await ProcessCoreAsync(input, output, opt, progress, ct);
		}, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private static (long srcPx, long outPx, double scale) ProbeFramePixels(string input, VideoOptions opt)
	{
		int num = 1920;
		int num2 = 1080;
		try
		{
			using MediaMetadataRetriever mediaMetadataRetriever = new MediaMetadataRetriever();
			mediaMetadataRetriever.SetDataSource(input);
			string s = mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoWidth);
			string s2 = mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoHeight);
			if (int.TryParse(s, out var result) && int.TryParse(s2, out var result2) && result > 0 && result2 > 0)
			{
				num = result;
				num2 = result2;
			}
		}
		catch
		{
		}
		long num3 = (long)num * (long)num2;
		if (!opt.Upscale && !opt.HasEnhance)
		{
			return (srcPx: num3, outPx: num3, scale: 1.0);
		}
		if (!opt.Upscale)
		{
			return (srcPx: num3, outPx: num3, scale: 1.0);
		}
		double num4 = opt.ScaleFor(num, num2);
		// 目标尺寸只由“源尺寸 × 倍率”决定(不按整帧内存预算预缩);做不出来就在这里明确拒绝。
		UpscaleService.VideoSizing videoSizing = UpscaleService.PlanVideoTarget(num, num2, num4, opt.UpscaleModel);
		if (videoSizing.Error != null)
		{
			throw new InvalidOperationException(videoSizing.Error);
		}
		return (srcPx: num3, outPx: (long)videoSizing.W * (long)videoSizing.H, scale: num4);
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
		long num = 629145600L;
		if (free > 0)
		{
			num = Math.Min(num, free / 2);
		}
		return (int)Math.Clamp(num / perFramePeak, 4L, 2000L);
	}

	private static long EstimateTempBytes(string input, double dur, double fps, VideoOptions opt, long px, long outPx, int batchFrames, long perFramePeak)
	{
		long num = 0L;
		if (dur > 0.0 && fps > 0.0)
		{
			double a = (opt.Interpolate ? (fps * (double)Math.Max(1, opt.InterpFactor)) : fps);
			int num2 = MediaFrameIO.TargetBitrate(outPx, (int)Math.Max(1.0, Math.Round(a)), opt.HighQuality);
			num = (long)(dur * (double)num2 / 8.0);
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

	private static void TryDeleteDir(string dir)
	{
		try
		{
			if (Directory.Exists(dir))
			{
				Directory.Delete(dir, recursive: true);
			}
		}
		catch (System.Exception ex)
		{
			AppDebug.Log("⚠ 清理目录失败(" + System.IO.Path.GetFileName(dir) + "): " + ex.Message.Split('\n')[0]);
		}
	}

	private static void TryDeleteFile(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch
		{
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
	private static void ReleaseIdleNetworks()
	{
		try
		{
			if (UpscaleService.AnyInFlight || RifeService.AnyInFlight)
			{
				AppDebug.LogD("[资源释放] 还有其它超分/补帧任务在使用同一套网络,本次不释放(由最后一个使用者收尾时释放)");
				return;
			}
			if (UpscaleService.HasGpuFailure || RifeService.IsBackendDegraded)
			{
				// 失败/降级状态只活在本作业内：立刻重置并清掉探测结论，下一作业重新探测，绝不把硬件故障带过去。
				ReleaseIdleNetworksFresh("上一作业出现 GPU 降级/失败");
				return;
			}
			int pending = VideoJobQueue.PendingCount;
			if (pending > 0)
			{
				AppDebug.LogD($"[资源释放] 队列还有 {pending} 个作业待处理:保留常驻超分/RIFE 网络供下一作业直接复用(避免重复 GPU 探测/建网)");
				return;
			}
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
						int graceMs = Math.Max(0, Volatile.Read(ref IdleReleaseGraceMs));
						await Task.Delay(graceMs).ConfigureAwait(continueOnCapturedContext: false);
						bool released = false;
						lock (_idleReleaseLock)
						{
							// 窗口内又有作业接手/其它页面在用：保持“已排程”状态继续等下一个窗口，
							// 这样新作业结束后网络仍会由本定时器按空闲窗口释放，不会因提前 return 而永久滞留。
							bool busy = UpscaleService.AnyInFlight || RifeService.AnyInFlight || VideoJobQueue.IsBusy || VideoJobQueue.PendingCount > 0;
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
							AppDebug.LogD("[资源释放] 队列已空闲,释放常驻超分/RIFE ncnn 网络(下次作业再按需建网/探测)");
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
			AppDebug.LogD($"[资源释放] {reason}:立即释放常驻超分/RIFE 网络并清空探测结论(下一作业重新探测)");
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

	/// <summary>
	/// 复用判断只关心“这两帧的画面是否完全相同”。旧实现先整帧解码再对 8MB 像素做 SHA256,
	/// 随后超分又把同一张图解码一次 —— 每帧白解一次。中间帧都是本进程用固定 JPEG 质量写出的,
	/// 像素相同则文件字节相同,直接哈希文件即可(仍在同一批次里,尺寸天然一致)。
	/// </summary>
	private static byte[]? FramePixelDigest(string path)
	{
		try
		{
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
			byte[] array = SHA256.HashData(fileStream);
			PerfCounters.FrameHashNoDecode();
			return array;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>相邻两对帧共用同一张图:上一对的右帧就是下一对的左帧,取缓存可少解一半 JPEG。</summary>
	private static SKBitmap TakeCachedFrame(ref SKBitmap cache, ref string cachePath, string path)
	{
		if (cache != null && string.Equals(cachePath, path, StringComparison.Ordinal))
		{
			PerfCounters.InterpDecodeReuse();
			SKBitmap sKBitmap = cache;
			cache = null;
			cachePath = null;
			return sKBitmap;
		}
		cache?.Dispose();
		cache = null;
		cachePath = null;
		return FrameTools.Decode(path);
	}

	private static void CacheFrame(ref SKBitmap cache, ref string cachePath, SKBitmap bmp, string path)
	{
		cache?.Dispose();
		cache = bmp;
		cachePath = path;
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
		long tTask = Stopwatch.GetTimestamp();
		AppDebug.LogD("开始处理: " + System.IO.Path.GetFileName(input));
		try
		{
			AppDebug.LogD("参数快照: " + DescribeOptions(opt));
		}
		catch
		{
		}
		try
		{
			AppDebug.LogD("输入文件: " + input + " · " + AppDebug.FileSizeText(input));
		}
		catch
		{
		}
		string workDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"alh_video_{Guid.NewGuid():N}");
		string frameDir = System.IO.Path.Combine(workDir, "frames");
		string carryPath = System.IO.Path.Combine(workDir, "carry.jpg");
		Directory.CreateDirectory(frameDir);
		MediaFrameIO.FrameExtractor extractor = null;
		MediaFrameIO.FrameEncodeSession enc = null;
		double srcFps;
		double srcDur;
		long px;
		int totalEst;
		bool vfrActive;
		int encKeyFps;
		int rotDeg;
		double fpsTimeline;
		long msEncode;
		bool needDurs;
		string tailFramePath;
		int emitted;
		bool jobFailed = false;
		try
		{
			srcFps = 30.0;
			srcDur = 0.0;
			try
			{
				(double, double) obj3 = await ProbeMediaAsync(input).ConfigureAwait(continueOnCapturedContext: false);
				double item = obj3.Item1;
				double item2 = obj3.Item2;
				srcDur = item;
				if (item2 > 0.0)
				{
					srcFps = item2;
				}
				AppDebug.Log($"探测: 时长 {item:0.#} 秒 · 源帧率 {srcFps:0.#}fps");
				progress?.Report((1, $"视频 {item:0.#} 秒 · {srcFps:0.#}fps"));
			}
			catch (System.Exception ex)
			{
				AppDebug.Log("探测失败: " + ex.Message);
				progress?.Report((1, ""));
			}
			(long, long, double) tuple = ProbeFramePixels(input, opt);
			px = tuple.Item1;
			long item3 = tuple.Item2;
			double upScale = tuple.Item3;
			// 逐任务模型:作业里指定(>=0)就用作业的,只有未指定(-1)才读全局「视频模型」设置。
			// 下面两条超分路径(内存直通 / 落盘)与尺寸规划都用这个已解析的序号,不再去读全局设置。
			int upModel = ((opt.UpscaleModel >= 0) ? Math.Clamp(opt.UpscaleModel, 0, UpscaleService.ModelList.Length - 1) : UpscaleService.VideoModelIndex);
			if (opt.Upscale)
			{
				AppDebug.LogD($"超分模型(本作业): {UpscaleService.ModelList[upModel].Label}" + ((opt.UpscaleModel >= 0) ? "(作业指定)" : "(未指定,沿用设置)"));
			}
			long num = FreeBytes();
			long perFramePeak;
			int batchFrames = ChooseBatchFrames(px, item3, opt, num, out perFramePeak);
			totalEst = MediaFrameIO.ProbeFrameCount(input, srcFps);
			int batchEst = Math.Max(1, (int)Math.Ceiling((double)Math.Max(1, totalEst) / (double)batchFrames));
			long need = EstimateTempBytes(input, srcDur, srcFps, opt, px, item3, batchFrames, perFramePeak);
			double value = (double)need / 1073741824.0;
			double value2 = (double)num / 1073741824.0;
			AppDebug.LogD($"分批规模: 每批 {batchFrames} 帧(每源帧峰值约 {(double)perFramePeak / 1048576.0:0.##}MB,单批约 {(double)(batchFrames * perFramePeak) / 1048576.0:0}MB)· 总帧数估 {totalEst}(约 {batchEst} 批)· 峰值预估约 {value:0.##}GB,剩余 {value2:0.##}GB");
			if (num > 0 && (double)need > (double)num * 0.75)
			{
				progress?.Report((0, "空间不足"));
				throw new InvalidOperationException($"临时空间不够:这段视频预计需要约 {value:0.#} GB(已按分批压到最小),当前剩余 {value2:0.#} GB。" + "建议:①设置里点「清理缓存」清掉残留;②关掉 AI 超分(它的中间帧最大)或把超分倍率降一档后重试。");
			}
			bool flag = DetectVfr(input);
			vfrActive = opt.VfrMode == 2 || (opt.VfrMode == 1 && flag);
			if (opt.VfrMode == 1)
			{
				AppDebug.LogD("VFR 自动: " + (flag ? "检测到可变帧率,按真实时间轴" : "未检测到(固定帧率),按平均帧率"));
			}
			else if (flag)
			{
				AppDebug.Log("⚠ 检测到可变帧率(VFR),但「VFR 支持」为关:按平均帧率处理,时间轴可能不准");
			}
			int outFps = (opt.Interpolate ? ((int)Math.Round(srcFps * (double)opt.InterpFactor)) : ((int)Math.Round(srcFps)));
			int outFpsReq = outFps;
			encKeyFps = outFps;
			(int w, int h) tuple2 = MediaFrameIO.ProbeSize(input);
			int item4 = tuple2.w;
			int item5 = tuple2.h;
			int srcW = item4;
			int srcH = item5;
			if (item4 > 0 && item5 > 0)
			{
				int num2;
				int num3;
				if (opt.Upscale)
				{
					// 目标尺寸 = 源尺寸 × 倍率(不预缩、不按 4096 截断);超限时提前明确拒绝。
					UpscaleService.VideoSizing videoSizing = UpscaleService.PlanVideoTarget(item4, item5, upScale, opt.UpscaleModel);
					if (videoSizing.Error != null)
					{
						throw new InvalidOperationException(videoSizing.Error);
					}
					num2 = videoSizing.W;
					num3 = videoSizing.H;
					AppDebug.LogD($"超分尺寸: {videoSizing} · 模型 {UpscaleService.ModelList[videoSizing.ModelIndex].Label} · 画布上限 {(double)UpscaleService.VideoMaxCanvasBytes / 1048576.0:0}MiB");
				}
				else
				{
					if (opt.HasEnhance && Math.Max(item4, item5) > UpscaleService.VideoMaxSourceSide)
					{
						throw new InvalidOperationException($"源视频长边 {Math.Max(item4, item5)}px 超过增强输入上限 {UpscaleService.VideoMaxSourceSide}px:继续会先把源画面缩小(等于静默降画质),已拒绝。请先把源降到 {UpscaleService.VideoMaxSourceSide}px 以内再试。");
					}
					int num4 = item5;
					num3 = num4;
					num2 = item4;
				}
				num2 = Math.Max(2, num2 / 2 * 2);
				num3 = Math.Max(2, num3 / 2 * 2);
				int num5 = MediaFrameIO.MaxEncodableFps(num2, num3);
				if (num5 == 0)
				{
					throw new InvalidOperationException($"目标尺寸 {num2}×{num3} 本机编码器不支持(H.264 常见上限 4096px):请用更小的源分辨率,或把超分倍率调低一档/关掉超分只做增强。源 {item4}×{item5} 不在本机可编码范围内,本版不会静默缩小成能编码的尺寸。");
				}
				if (num5 > 0 && outFps > num5)
				{
					int num6 = Math.Max(1, (int)Math.Round(srcFps));
					int num7 = Math.Max(num5, num6);
					encKeyFps = num5;
					if (!opt.Interpolate)
					{
						AppDebug.Log($"⚠ 目标 {outFps}fps 超出本机 {num2}×{num3} 的编码上限 {num5}fps → 编码器按 {num5}fps 建,时间轴仍按 {outFps}fps(帧数与时长不变)");
					}
					else if (num7 < outFps)
					{
						AppDebug.Log($"⚠ 目标 {outFps}fps 超出本机 {num2}×{num3} 的编码上限 {num5}fps → 降到 {num7}fps;补帧倍数会同步下调,输出视频时长不变");
						outFps = num7;
						encKeyFps = num7;
					}
					else
					{
						AppDebug.Log($"⚠ 本机 {num2}×{num3} 的编码上限 {num5}fps 已低于源帧率 {num6}fps,编码器按 {num5}fps 建,时间轴仍按 {outFps}fps(不丢弃任何帧)");
					}
				}
			}
			rotDeg = MediaFrameIO.ReadRotationDegrees(input);
			fpsTimeline = (opt.Interpolate ? ((double)outFps) : srcFps);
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
				var (value3, value4) = MediaFrameIO.ProbeSize(input);
				AppDebug.LogD($"输入明细: {value3}×{value4} · {srcDur:0.###} 秒 · {srcFps:0.###}fps · 帧数约 {totalEst} · VFR 判定 {(flag ? "是(可变帧率)" : "否")} · VFR 处理 {(vfrActive ? "按真实时间轴" : "按平均帧率")} · 旋转 {rotDeg}° · 输出 {outFps}fps");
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
			progress?.Report((1, "拆帧"));
			AppDebug.LogD("① 拆帧:解码器常驻,一次性顺序解码");
			try
			{
				string text2 = "① 拆帧" + (opt.Dedup ? " → ② 去重" : " → ② 去重(关)") + (opt.Interpolate ? " → ③ 补帧" : " → ③ 补帧(关)") + (opt.Upscale ? " → ④ 超分" : " → ④ 超分(关)") + " → ⑤ 合帧";
				AppDebug.LogD("[阶段顺序] 真实执行顺序(每个批次内重复一遍): " + text2);
				if (opt.Interpolate && opt.Upscale)
				{
					double num8 = Math.Max(2.0, upScale);
					AppDebug.LogD($"[阶段顺序] ③④ 是逐对帧交替执行的:每对帧先补帧(RIFE 跑在原始 {srcW}×{srcH} 上),再对该对帧产出的每一帧做超分(×{upScale:0.##});不是「先补完所有帧、再统一超分」 —— 这是每批内部的固定顺序,没有顺序自适应分支。");
					AppDebug.LogD($"[阶段顺序] 若改成「超分→补帧」:补帧的像素量会变成 ×{num8 * num8}({(double)srcW * num8:0}×{(double)srcH * num8:0}),同档位下补帧耗时预计 ×≈{num8 * num8};本机补帧本来就是全流程大头,所以这一版不提供该开关(改动会牵连尺寸/张量/补边、批大小与峰值估算、左帧复用与中间盘、时长表对照)。");
				}
			}
			catch
			{
			}
			extractor = MediaFrameIO.FrameExtractor.Open(input, srcFps);
			if (!opt.Upscale && !opt.HasEnhance && !opt.Interpolate && !opt.Dedup && extractor.SequentialMode && await RunPassthroughAsync())
			{
				progress?.Report((100, "完成"));
				AppDebug.Log("全部完成(直通通道)");
				return;
			}
			long msExtract = 0L;
			long msDedup = 0L;
			long msInterp = 0L;
			long msUpscale = 0L;
			msEncode = 0L;
			long msEnhance = 0L;
			// 逐帧「超分/增强 第N帧」明细改由节流器放行：首/末帧 + 每10帧且≥2秒采样，末尾写合计。
			FrameLogThrottle frameLog = new FrameLogThrottle();
			int enhanceSteps = UpscaleService.EnhanceStepCount(opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze, opt.Detail, opt.Deblur);
			DedupSession dedup = (opt.Dedup ? new DedupSession(opt, srcFps) : null);
			// 引擎/档位按作业快照优先,快照是 -1 才跟随设置 —— 排队中的作业不会被后来改设置连带改掉。
			int engine = ((opt.InterpEngine >= 0) ? opt.InterpEngine : AppSettings.InterpEngine);
			int tier = Math.Clamp((opt.AlhTier >= 0) ? opt.AlhTier : AppSettings.AlhTier, 0, 2);
			bool useAlh = opt.Interpolate && engine == 1;
			if (useAlh && !NativeProbe.HasAlh)
			{
				// 只在作业开始提示一次,并整趟回退 RIFE;不再让每一对帧都抛异常再被吞掉。
				useAlh = false;
				AppDebug.Log($"⚠ 本机({NativeProbe.Abi})没有可用的 ALH Frame 原生库,本作业自动改用 RIFE;可在补帧页把引擎改回 RIFE 消掉这条提示");
			}
			if (opt.Interpolate)
			{
				AppDebug.LogD($"补帧引擎(本作业): {(useAlh ? ("ALH Frame · " + AlhFlowService.TierName(tier)) : "RIFE")} · 作业快照 engine={opt.InterpEngine}/tier={opt.AlhTier} · 全局设置 {AppSettings.InterpEngine}/{AppSettings.AlhTier}");
				if (useAlh)
				{
					AlhFlowService.BeginRun(tier);
				}
				RifeService.BeginRun();
				NcnnNet.ResetWarpStats();
			}
			needDurs = opt.Dedup || vfrActive || opt.Interpolate;
			if (opt.Interpolate && !opt.Dedup && !vfrActive)
			{
				AppDebug.LogD("时间轴: 本段改由真实时长表排帧(以前补帧走固定步长)—— E1 的切点会对某一对少发 n-1 帧,固定步长下那会让成片变短;按表排则总时长恒等于源片。");
			}
			int n = ((!opt.Interpolate) ? 1 : 0);
			int totalEstSafe = Math.Max(1, totalEst);
			long emitEst = Math.Max(1L, (long)totalEstSafe * (long)Math.Max(1, (!opt.Interpolate) ? 1 : opt.InterpFactor));
			List<long> srcPts = new List<long>();
			List<double> srcDurs = new List<double>();
			string holdPath = null;
			int holdIdx = -1;
			tailFramePath = null;
			List<double> tailDurs = new List<double>();
			emitted = 0;
			int batchNo = 0;
			int totalSrc = 0;
			int reuseHits = 0;
			int interpMadeAll = 0;
			int interpDegradedAll = 0;
			// 4K 等大分辨率下 ALH 单对可出的中间帧数受 64 MiB 缓冲限制;长跨对改走 RIFE,只提示一次。
			bool alhCapNoted = false;
			int cutPairs = 0;
			string cutPrevPath = null;
			byte[] cutPrevGray = null;
			int cutPrevR = -1;
			int cutPrevGc = -1;
			int cutPrevBc = -1;
			long peakDisk = 0L;
			long peakEstBytes = need;
			double emittedDur = 0.0;
			bool memPipe = AppSettings.AiMemoryPipe && (opt.Upscale || opt.HasEnhance);
			if (memPipe)
			{
				AppDebug.LogD("中间帧走内存直通:超分/增强产物不落盘,逐帧送编码器");
			}
			bool pipeInterpWanted = AppSettings.AiMemoryPipe && opt.Interpolate && !opt.Upscale && !opt.HasEnhance;
			while (!extractor.IsEof)
			{
				ct.ThrowIfCancellationRequested();
				int b2 = batchNo;
				try
				{
					long num9 = 0L;
					try
					{
						num9 = Runtime.GetRuntime().TotalMemory() - Runtime.GetRuntime().FreeMemory();
					}
					catch
					{
					}
					AppDebug.LogD($"[内存] 批 {b2 + 1}/{batchEst} 开始: 托管 {GC.GetTotalMemory(forceFullCollection: false) / 1048576}MB · Java 堆 {((num9 > 0) ? (num9 / 1048576).ToString() : "?")}MB");
				}
				catch
				{
				}
				int num10 = SlicePct(1, 29, b2, batchEst);
				int num11 = SlicePct(1, 29, b2 + 1, batchEst);
				int num12 = SlicePct(31, 39, b2, batchEst);
				int num13 = SlicePct(31, 39, b2 + 1, batchEst);
				int aB = SlicePct(90, 100, b2 + 1, batchEst);
				TryDeleteDir(frameDir);
				long timestamp = Stopwatch.GetTimestamp();
				int emitted2 = emitted;
				List<MediaFrameIO.BatchFrame> list;
				try
				{
					list = extractor.NextBatch(frameDir, batchFrames, progress, num10, num11 - num10, ct);
				}
				catch (System.Exception ex3) when (extractor.SequentialMode && extractor.ProducedFrames == 0)
				{
					AppDebug.Log($"⚠ 顺序解码首批取不到画面({ex3.GetType().Name}: {ex3.Message.Split('\n')[0]}),回退逐帧抓取重来");
					extractor.Dispose();
					extractor = MediaFrameIO.FrameExtractor.OpenRetriever(input, srcFps);
					TryDeleteDir(frameDir);
					list = extractor.NextBatch(frameDir, batchFrames, progress, num10, num11 - num10, ct);
				}
				msExtract += Ms(timestamp);
				bool isLast2 = extractor.IsEof;
				if (list.Count == 0 && !isLast2)
				{
					AppDebug.Log("⚠ 本批未提取到帧,跳过");
					continue;
				}
				AppendPts(srcPts, srcDurs, list, srcFps);
				totalSrc += list.Count;
				if (isLast2 && totalSrc < 2)
				{
					throw new InvalidOperationException("视频帧太少,无法处理");
				}
				List<MediaFrameIO.BatchFrame> kept;
				if (dedup != null)
				{
					long timestamp2 = Stopwatch.GetTimestamp();
					kept = dedup.Filter(list, isLast2, progress, num12, num13 - num12, ct, totalEstSafe);
					msDedup += Ms(timestamp2);
					if (list.Count > 0)
					{
						AppDebug.LogD($"去重(第 {b2 + 1} 批): {list.Count} → {kept.Count} 帧({DedupModeName(opt)} · 实走 {(dedup.UsesGrid ? "按拍数采样" : "逐帧比对")})");
					}
				}
				else
				{
					kept = list;
				}
				if (opt.Interpolate && n == 0 && list.Count > 0)
				{
					double num18;
					if (opt.Dedup)
					{
						double num15;
						if (opt.DedupPerFrame)
						{
							double num14 = kept.Count;
							int from = ((kept.Count > 0) ? kept[0].Index : 0);
							List<MediaFrameIO.BatchFrame> list2 = list;
							num15 = num14 / Math.Max(0.001, SumDurs(from, list2[list2.Count - 1].Index + 1, srcDurs, srcFps));
						}
						else
						{
							double num16;
							if (opt.DedupLevel == 2)
							{
								num16 = opt.DedupFps;
							}
							else
							{
								double num17 = srcFps;
								num16 = num17 / opt.DedupAnime switch
								{
									1 => 3.0, 
									2 => 2.5, 
									3 => 1.5, 
									4 => 4.0, 
									_ => 2.0, 
								};
							}
							num15 = num16;
						}
						num18 = num15;
					}
					else
					{
						num18 = srcFps;
					}
					double num19 = num18;
					double num20 = outFps;
					int val = ((outFps < outFpsReq) ? 1 : 2);
					n = Math.Max(val, (int)Math.Round(num20 / Math.Max(1.0, num19)));
					if (n <= 1)
					{
						AppDebug.Log("③ 补帧:帧率已降至源帧率档,不再插帧");
					}
					AppDebug.LogD($"补帧: 内容帧率 {num19:0.#} → 目标 {num20:0.#}fps(平均约 {n} 帧/对 · 每对按自己跨的秒数铺格)");
				}
				if (n == 0)
				{
					n = 1;
				}
				bool flag2 = pipeInterpWanted && n > 1;
				bool memAny = memPipe || flag2;
				if (flag2 && b2 == 0)
				{
					AppDebug.LogD("补帧产物走内存直通:不落盘,逐帧送编码器(省一编一解/输出帧)");
				}
				long bInterp0 = msInterp;
				long bUpscale0 = msUpscale;
				long bEnhance0 = msEnhance;
				int bReuse0 = reuseHits;
				List<string> emit = new List<string>();
				List<double> emitDurs = (needDurs ? new List<double>() : null);
				byte[] upPrevHash = null;
				string upPrevOut = null;
				int value5 = ((holdIdx >= 0 && kept.Count > 0) ? 1 : 0) + Math.Max(0, kept.Count - 1);
				int interpMade = 0;
				if (opt.Interpolate && n > 1)
				{
					AppDebug.LogD($"[批 {b2 + 1}/{batchEst} · 阶段 ③④ 补帧→超分(逐对交替)] 开始(本批 {value5} 对帧 · 补帧跑在原始 {srcW}×{srcH} · {(opt.Upscale ? $"超分 {UpscaleService.ScaleLabel(upScale)}(用户档位 {UpscaleService.ScaleLabel(opt.UpscaleScale)}) 作用于补帧产物" : (opt.HasEnhance ? "超分关 · 补帧产物另跑一趟只增强不放大" : "超分/增强全关"))})");
				}
				else if (opt.Upscale)
				{
					AppDebug.LogD($"[批 {b2 + 1}/{batchEst} · 阶段 ④ 超分(未开补帧)] 开始(逐帧 · {UpscaleService.ScaleLabel(upScale)})");
				}
				long emitPrev = 0L;
				long emitPrevPaused = 0L;
				long gridT0 = Stopwatch.GetTimestamp();
				string lastBeat = "";
				int lastPct = -1;
				List<(string lp, int li, string rp, int ri)> pairs = new List<(string, int, string, int)>();
				if (holdIdx >= 0 && kept.Count > 0)
				{
					pairs.Add((holdPath, holdIdx, kept[0].Path, kept[0].Index));
					holdIdx = -1;
					holdPath = null;
				}
				for (int k = 0; k + 1 < kept.Count; k++)
				{
					pairs.Add((kept[k].Path, kept[k].Index, kept[k + 1].Path, kept[k + 1].Index));
				}
				bool[] isCut = new bool[pairs.Count];
				if (opt.Interpolate && n > 1 && pairs.Count > 0 && opt.SceneCutEnabled)
				{
					double val2 = (double)opt.SceneCut / 100.0;
					List<double> list3 = new List<double>(32);
					for (int l = 0; l < pairs.Count; l++)
					{
						ct.ThrowIfCancellationRequested();
						JobPause.Wait(ct);
						try
						{
							bool num21 = cutPrevGray != null && cutPrevPath == pairs[l].lp;
							int ar = cutPrevR;
							int ag = cutPrevGc;
							int ab = cutPrevBc;
							byte[] array = (num21 ? cutPrevGray : AreaProbe(pairs[l].lp, 32, 32, out ar, out ag, out ab));
							int ar2;
							int ag2;
							int ab2;
							byte[] array2 = AreaProbe(pairs[l].rp, 32, 32, out ar2, out ag2, out ab2);
							cutPrevGray = array2;
							cutPrevPath = pairs[l].rp;
							cutPrevR = ar2;
							cutPrevGc = ag2;
							cutPrevBc = ab2;
							if (array.Length == array2.Length)
							{
								double num22 = MeanAbsDiff(array, array2) / 255.0;
								double num23 = ((list3.Count >= 8) ? Median(list3) : 0.0);
								double val3 = Math.Max(val2, 0.55);
								bool flag3 = num22 >= Math.Max(val3, 1.8 * num23);
								bool flag4 = HistCorr(array, array2) < 0.6;
								bool flag5 = ar >= 0 && ar2 >= 0 && Math.Abs(ar - ar2) + Math.Abs(ag - ag2) + Math.Abs(ab - ab2) >= 150;
								isCut[l] = (flag3 && flag4) || flag5;
								list3.Add(num22);
								if (list3.Count > 30)
								{
									list3.RemoveAt(0);
								}
							}
						}
						catch
						{
						}
					}
				}
				if (opt.Interpolate && n > 1 && pairs.Count > 0)
				{
					if (flag2)
					{
						SKBitmap cachedLeft = null;
						string cachedLeftPath = null;
						try
						{
						for (int m = 0; m < pairs.Count; m++)
						{
							(string lp, int li, string rp, int ri) p = pairs[m];
							ct.ThrowIfCancellationRequested();
							JobPause.Wait(ct);
							ct.ThrowIfCancellationRequested();
							bool flag6 = isCut[m];
							double num24 = (needDurs ? SumDurs(p.li, p.ri, srcDurs, srcFps) : (1.0 / Math.Max(1.0, outFps)));
							double num25 = num24 * (double)outFps;
							bool flag7 = num25 > 12.5;
							if (flag7)
							{
								AppDebug.LogD($"[时间轴] 这一对跨 {num24:0.###}s 需要 {num25:0} 格(> {12}):不插值,按目标帧率复制左帧铺满");
							}
							// 跨度大 = 去重把一长段静止画面并成了一对。这时候不能只出 1 帧(时间轴会垮,
							//   成片变成幻灯片),也不能按 12 格硬塞(每格的时长变成 span/12,帧率对不上);
							//   正确做法是**按目标帧率铺满**:槽位数 = round(span × outFps),每格时长 = 1/outFps,
							//   内容就是左帧复制(两端本来几乎一样,RIFE 插值只会把两者平均成鬼影)。
							int nk = (flag7 ? Math.Max(1, (int)Math.Round(num25)) : Math.Clamp((int)Math.Round(num25), 1, 12));
							double d2 = (needDurs ? (num24 / (double)nk) : 0.0);
							long timestamp3 = Stopwatch.GetTimestamp();
							if (flag6)
							{
								cutPairs++;
							}
							SKBitmap sKBitmap = null;
							SKBitmap sKBitmap2 = null;
							try
							{
								try
								{
									sKBitmap = TakeCachedFrame(ref cachedLeft, ref cachedLeftPath, p.lp);
									if (!flag6 && !flag7 && nk > 1)
									{
										sKBitmap2 = FrameTools.Decode(p.rp);
									}
								}
								catch (System.Exception ex4)
								{
									sKBitmap?.Dispose();
									sKBitmap = null;
									sKBitmap2?.Dispose();
									sKBitmap2 = null;
									AppDebug.Log("⚠ 这一对帧解码失败,退回逐张解码: " + ex4.Message.Split('\n')[0]);
								}
								if (sKBitmap == null)
								{
									throw new InvalidOperationException($"补帧直通:源帧解不出来({p.lp}),这一对 {nk} 格无法产出");
								}
								if (sKBitmap2 == null && !flag6 && !flag7 && nk > 1)
								{
									try
									{
										sKBitmap2 = FrameTools.Decode(p.rp);
									}
									catch
									{
									}
									if (sKBitmap2 == null)
									{
										AppDebug.Log("⚠ 补帧直通:右帧 " + p.rp + " 读不出来,这一对按左帧补齐(落盘路会逐张重解)");
									}
								}
								bool flag8 = useAlh && sKBitmap2 != null && ((sKBitmap.Width | sKBitmap.Height) & 1) == 0 && AlhFlowService.CanInterpPair(sKBitmap.Width, sKBitmap.Height, nk);
								if (useAlh && !flag8 && sKBitmap2 != null)
								{
									if (((sKBitmap.Width | sKBitmap.Height) & 1) == 0)
									{
										if (!alhCapNoted)
										{
											alhCapNoted = true;
											AppDebug.Log($"⚠ ALH Frame 在 {sKBitmap.Width}×{sKBitmap.Height} 下单对最多出 {AlhFlowService.MaxPairFrames(sKBitmap.Width, sKBitmap.Height)} 张中间帧(64 MiB 缓冲上限),这一对要 {nk - 1} 张:这类长跨对改走 RIFE 补帧(不会少帧,也不会写越界)");
										}
									}
									else
									{
										AppDebug.Log($"⚠ 这一对走不了 ALH Frame(源帧 {p.li}/{p.ri}:尺寸为奇数),临时改走 RIFE");
									}
								}
								EmitMemNow(sKBitmap.Copy(), d2);
								if (flag7 || flag6 || nk <= 1 || sKBitmap2 == null)
								{
									for (int num26 = 1; num26 < Math.Max(1, nk); num26++)
									{
										EmitMemNow(sKBitmap.Copy(), d2);
									}
								}
								else
								{
									int got = 0;
									int num27 = 0;
									if (flag8)
									{
										try
										{
											AlhFlowService.InterpPair(sKBitmap, sKBitmap2, nk, (int _) => string.Empty, null, delegate(int i, SKBitmap bmp)
											{
												EmitMemNow(bmp, d2);
												got++;
												ReportFrame("补帧", p.li, p.ri, i, nk, force: false);
											});
										}
										catch (System.Exception ex5) when (!(ex5 is OperationCanceledException) && !(ex5 is IOException) && !(ex5 is ObjectDisposedException))
										{
											interpDegradedAll++;
											if (interpDegradedAll == 1)
											{
												AppDebug.LogException("补帧单对失败,这一格改用源帧(后面的同样处理)", ex5, 2);
											}
											num27 = nk - 1 - got;
										}
									}
									else
									{
										for (int num28 = 1; num28 < nk; num28++)
										{
											SKBitmap sKBitmap3 = null;
											try
											{
												sKBitmap3 = RifeService.InterpBitmap(sKBitmap, sKBitmap2, (float)num28 / (float)nk);											}
											catch (System.Exception ex6) when (!(ex6 is OperationCanceledException))
											{
												interpDegradedAll++;
												if (interpDegradedAll == 1)
												{
													AppDebug.LogException("补帧单对失败,这一格改用源帧(后面的同样处理)", ex6, 2);
												}
											}
											if (sKBitmap3 != null)
											{
												got++;
												EmitMemNow(sKBitmap3, d2);
											}
											else
											{
												num27++;
											}
											ReportFrame("补帧", p.li, p.ri, num28, nk, force: false);
										}
									}
									if (num27 > 0)
									{
										if (got > 0)
										{
											AppDebug.Log($"⚠ ALH Frame 这一对只出了 {got}/{nk - 1} 张过渡帧,其余按源帧补齐");
										}
										for (int num29 = 0; num29 < num27; num29++)
										{
											EmitMemNow((num29 < num27 / 2) ? sKBitmap.Copy() : sKBitmap2.Copy(), d2);
										}
									}
									interpMade += got;
								}
								if (sKBitmap2 != null)
								{
									CacheFrame(ref cachedLeft, ref cachedLeftPath, sKBitmap2, p.rp);
									sKBitmap2 = null;
								}
							}
							finally
							{
								sKBitmap?.Dispose();
								sKBitmap2?.Dispose();
							}
							msInterp += Ms(timestamp3);
							ReportFrame("补帧", p.li, p.ri, nk - 1, nk, force: true);
						}
						}
						finally
						{
							cachedLeft?.Dispose();
						}
					}
					else
					{
						SKBitmap cachedLeft = null;
						string cachedLeftPath = null;
						try
						{
						for (int pi = 0; pi < pairs.Count; pi++)
						{
							(string lp, int li, string rp, int ri) p2 = pairs[pi];
							ct.ThrowIfCancellationRequested();
							JobPause.Wait(ct);
							ct.ThrowIfCancellationRequested();
							bool cutHere = isCut[pi];
							double num30 = (needDurs ? SumDurs(p2.li, p2.ri, srcDurs, srcFps) : (1.0 / Math.Max(1.0, outFps)));
							double num31 = num30 * (double)outFps;
							bool flag9 = num31 > 12.5;
							if (flag9)
							{
								AppDebug.LogD($"[时间轴] 这一对跨 {num30:0.###}s 需要 {num31:0} 格,超过插帧上限 {12}:保持原帧");
							}
							int nk2 = (flag9 ? Math.Max(1, (int)Math.Round(num31)) : Math.Clamp((int)Math.Round(num31), 1, 12));
							double d3 = (needDurs ? (num30 / (double)nk2) : 0.0);
							long tw = Stopwatch.GetTimestamp();
							List<string> outs = new List<string>(nk2 - 1);
							int filled = 0;
							if (cutHere || flag9)
							{
								cutPairs++;
								cachedLeft?.Dispose();
								cachedLeft = null;
								cachedLeftPath = null;
							}
							else
							{
								SKBitmap lBmp = null;
								SKBitmap rBmp = null;
								if (nk2 > 1)
								{
									try
									{
										lBmp = TakeCachedFrame(ref cachedLeft, ref cachedLeftPath, p2.lp);
										rBmp = FrameTools.Decode(p2.rp);
									}
									catch (System.Exception ex7)
									{
										lBmp?.Dispose();
										lBmp = null;
										rBmp?.Dispose();
										rBmp = null;
										AppDebug.Log("⚠ 这一对帧解码失败,退回逐张解码: " + ex7.Message.Split('\n')[0]);
									}
								}
								bool flag10 = useAlh && lBmp != null && rBmp != null && ((lBmp.Width | lBmp.Height) & 1) == 0 && AlhFlowService.CanInterpPair(lBmp.Width, lBmp.Height, nk2);
								if (useAlh && !flag10)
								{
									if (lBmp != null && rBmp != null && ((lBmp.Width | lBmp.Height) & 1) == 0)
									{
										if (!alhCapNoted)
										{
											alhCapNoted = true;
											AppDebug.Log($"⚠ ALH Frame 在 {lBmp.Width}×{lBmp.Height} 下单对最多出 {AlhFlowService.MaxPairFrames(lBmp.Width, lBmp.Height)} 张中间帧(64 MiB 缓冲上限),这一对要 {nk2 - 1} 张:这类长跨对改走 RIFE 补帧(不会少帧,也不会写越界)");
										}
									}
									else
									{
										AppDebug.Log($"⚠ 这一对走不了 ALH Frame(源帧 {p2.li}/{p2.ri}:取帧失败或尺寸为奇数),临时改走 RIFE");
									}
								}
								try
								{
									try
									{
										if (flag10)
										{
											outs.AddRange(AlhFlowService.InterpPair(lBmp, rBmp, nk2, (int i) => System.IO.Path.Combine(frameDir, $"interp_{p2.li}_{i:D2}{".jpg"}"), delegate(int i)
											{
												ReportFrame("补帧", p2.li, p2.ri, i, nk2, force: false);
											}));
											if (outs.Count < nk2 - 1)
											{
												AppDebug.Log($"⚠ ALH Frame 这一对只出了 {outs.Count}/{nk2 - 1} 张过渡帧,其余按源帧补齐");
												int count = outs.Count;
												for (int num32 = count; num32 < nk2 - 1; num32++)
												{
													outs.Add((num32 < (nk2 - 1) / 2) ? p2.lp : p2.rp);
												}
												filled += nk2 - 1 - count;
											}
										}
										else
										{
											for (int num33 = 1; num33 < nk2; num33++)
											{
												string outPath2 = System.IO.Path.Combine(frameDir, $"interp_{p2.li}_{num33:D2}{".jpg"}");
												try
												{
													if (lBmp == null || rBmp == null)
													{
														await InterpOne(p2.lp, p2.rp, (float)num33 / (float)nk2, outPath2).ConfigureAwait(continueOnCapturedContext: false);
													}
													else
													{
														await InterpOneBits(lBmp, rBmp, (float)num33 / (float)nk2, outPath2).ConfigureAwait(continueOnCapturedContext: false);
													}
												}
												catch (System.Exception ex8) when (!(ex8 is OperationCanceledException))
												{
													interpDegradedAll++;
													if (interpDegradedAll == 1)
													{
														AppDebug.LogException("补帧单对失败,这一格改用源帧(后面的同样处理)", ex8, 2);
													}
													outs.Add((num33 <= nk2 / 2) ? p2.lp : p2.rp);
													filled++;
													ReportFrame("补帧", p2.li, p2.ri, num33, nk2, force: false);
													continue;
												}
												outs.Add(outPath2);
												ReportFrame("补帧", p2.li, p2.ri, num33, nk2, force: false);
											}
										}
									}
									catch (System.Exception exAlh) when (!(exAlh is OperationCanceledException))
									{
										// 落盘路以前不接 ALH 的单对异常:一对失败会把整个作业判失败(内存直通路则是退化成源帧)。
										// 这里统一成"这一对按源帧补齐",和 RIFE 路一致;取消仍然原样上抛。
										interpDegradedAll++;
										if (interpDegradedAll == 1)
										{
											AppDebug.LogException("补帧单对失败,这一格改用源帧(后面的同样处理)", exAlh, 2);
										}
										int have = outs.Count;
										for (int num32b = have; num32b < nk2 - 1; num32b++)
										{
											outs.Add((num32b < (nk2 - 1) / 2) ? p2.lp : p2.rp);
										}
										filled += nk2 - 1 - have;
									}
								if (rBmp != null)
								{
									CacheFrame(ref cachedLeft, ref cachedLeftPath, rBmp, p2.rp);
									rBmp = null;
								}
								}
								finally
								{
									lBmp?.Dispose();
									rBmp?.Dispose();
								}
							}
							msInterp += Ms(tw);
							await EmitOne(p2.lp, d3, p2.li).ConfigureAwait(continueOnCapturedContext: false);
							foreach (string item10 in outs)
							{
								await EmitOne(item10, d3, p2.li).ConfigureAwait(continueOnCapturedContext: false);
							}
							if (cutHere || flag9)
							{
								for (int num33 = 1; num33 < nk2; num33++)
								{
									await EmitOne(p2.lp, d3, p2.li).ConfigureAwait(continueOnCapturedContext: false);
								}
							}
							interpMade += outs.Count - filled;
							ReportFrame("补帧", p2.li, p2.ri, nk2 - 1, nk2, force: true);
						}
						}
						finally
						{
							cachedLeft?.Dispose();
						}
					}
				}
				else
				{
					foreach (var p3 in pairs)
					{
						ct.ThrowIfCancellationRequested();
						double dur2 = (needDurs ? (SumDurs(p3.li, p3.ri, srcDurs, srcFps) / (double)n) : 0.0);
						await EmitOne(p3.lp, dur2, p3.li).ConfigureAwait(continueOnCapturedContext: false);
						ReportFrame("输出", p3.li, p3.ri, 0, 1, force: false);
					}
				}
				int num34 = -1;
				string text3 = null;
				if (isLast2)
				{
					if (kept.Count > 0)
					{
						List<MediaFrameIO.BatchFrame> list4 = kept;
						text3 = list4[list4.Count - 1].Path;
						List<MediaFrameIO.BatchFrame> list5 = kept;
						num34 = list5[list5.Count - 1].Index;
					}
					else if (holdIdx >= 0)
					{
						text3 = holdPath;
						num34 = holdIdx;
					}
					if (num34 >= 0)
					{
						double dur3 = (needDurs ? SumDurs(num34, srcPts.Count, srcDurs, srcFps) : 0.0);
						await EmitOne(text3, dur3, num34, asTail: true).ConfigureAwait(continueOnCapturedContext: false);
						if (emit.Count > 0 && tailFramePath == null)
						{
							List<string> list6 = emit;
							tailFramePath = list6[list6.Count - 1];
						}
						num34 = -1;
						text3 = null;
					}
				}
				else if (kept.Count > 0)
				{
					List<MediaFrameIO.BatchFrame> list7 = kept;
					text3 = list7[list7.Count - 1].Path;
					List<MediaFrameIO.BatchFrame> list8 = kept;
					num34 = list8[list8.Count - 1].Index;
				}
				else if (holdIdx >= 0)
				{
					text3 = carryPath;
					num34 = holdIdx;
				}
				try
				{
					int num35 = (memAny ? (emitted - emitted2) : emit.Count);
					interpMadeAll += interpMade;
					if (opt.Interpolate && n > 1)
					{
						long num36 = msInterp - bInterp0;
						AppDebug.LogD($"[批 {b2 + 1}/{batchEst} · 阶段 ③ 补帧] 结束(插帧 {interpMade} 帧 · {(double)num36 / 1000.0:0.##}s · {((interpMade > 0) ? ((double)num36 / (double)interpMade) : 0.0):0.#} ms/帧 · 串行等待口径)");
					}
					if (opt.Upscale)
					{
						long num37 = msUpscale - bUpscale0;
						AppDebug.LogD($"[批 {b2 + 1}/{batchEst} · 阶段 ④ 超分] 结束(已超分帧 {num35} 帧 · {((reuseHits - bReuse0 > 0) ? $"其中复用 {reuseHits - bReuse0} 帧 · " : "")}{(double)num37 / 1000.0:0.##}s · {((num35 > 0) ? ((double)num37 / (double)num35) : 0.0):0.#} ms/帧)");
					}
					else if (opt.HasEnhance)
					{
						long num38 = msEnhance - bEnhance0;
						AppDebug.LogD($"[批 {b2 + 1}/{batchEst} · 阶段 ④ 增强(不放大)] 结束(已增强帧 {num35} 帧 · {(double)num38 / 1000.0:0.##}s · {((num35 > 0) ? ((double)num38 / (double)num35) : 0.0):0.#} ms/帧)");
					}
				}
				catch
				{
				}
				if (emit.Count > 0)
				{
					long timestamp4 = Stopwatch.GetTimestamp();
					if (enc == null)
					{
						progress?.Report((90, "合帧中"));
						AppDebug.LogD("打开编码会话(单遍,全程保持打开):首帧 " + System.IO.Path.GetFileName(emit[0]));
						enc = MediaFrameIO.FrameEncodeSession.Open(emit[0], output, encKeyFps, opt.HighQuality, input, rotDeg, ct, fpsTimeline, extractor.DecodedTags);
					}
					enc.FeedBatch(emit, emitDurs, ct);
					emitted += emit.Count;
					msEncode += Ms(timestamp4);
					progress?.Report((Math.Min(100, aB), $"合帧 第{Math.Min(emitted, emitEst)}帧/共{emitEst}帧"));
				}
				else if (memAny && emitted > 0)
				{
					progress?.Report((Math.Min(100, aB), $"合帧 第{Math.Min(emitted, emitEst)}帧/共{emitEst}帧"));
				}
				try
				{
					long num39 = DirBytes(frameDir);
					long num40 = 0L;
					try
					{
						if (File.Exists(output))
						{
							num40 = new FileInfo(output).Length;
						}
					}
					catch
					{
					}
					peakDisk = Math.Max(peakDisk, num39 + num40);
					AppDebug.LogD($"第 {b2 + 1} 批峰值临时盘: 帧 {AppDebug.SizeText(num39)} + 输出 {AppDebug.SizeText(num40)}(累计峰值 {AppDebug.SizeText(peakDisk)})");
				}
				catch
				{
				}
				if (num34 >= 0 && text3 != null && !string.Equals(text3, carryPath, StringComparison.OrdinalIgnoreCase))
				{
					try
					{
						File.Copy(text3, carryPath, overwrite: true);
					}
					catch (System.Exception ex9)
					{
						AppDebug.Log("⚠ 跨批保留帧拷贝失败,下一批首帧对可能缺少前一帧: " + ex9.Message.Split('\n')[0]);
						num34 = -1;
					}
				}
				if (!isLast2)
				{
					TryDeleteDir(frameDir);
				}
				holdIdx = num34;
				holdPath = ((num34 >= 0) ? carryPath : null);
				batchNo++;
				void EmitMemNow(SKBitmap bmp, double dur, bool asTail = false)
				{
					long totalPausedMs = JobPause.TotalPausedMs;
					JobThrottle.ReportFrameMs((emitPrev == 0L) ? 0 : (Ms(emitPrev) - (totalPausedMs - emitPrevPaused)));
					emitPrevPaused = totalPausedMs;
					emitPrev = Stopwatch.GetTimestamp();
					try
					{
						JobThrottle.WaitAsync(ct).GetAwaiter().GetResult();
					}
					catch
					{
						bmp.Dispose();
						throw;
					}
					FeedOut(bmp, dur, asTail);
					if (needDurs)
					{
						emittedDur += dur;
						tailDurs.Add(dur);
						if (tailDurs.Count > 5)
						{
							tailDurs.RemoveAt(0);
						}
					}
				}
				async Task EmitOne(string path, double dur, int srcIdx, bool asTail = false)
				{
					long totalPausedMs2 = JobPause.TotalPausedMs;
					JobThrottle.ReportFrameMs((emitPrev == 0L) ? 0 : (Ms(emitPrev) - (totalPausedMs2 - emitPrevPaused)));
					emitPrevPaused = totalPausedMs2;
					emitPrev = Stopwatch.GetTimestamp();
					await JobThrottle.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
					SKBitmap mem = null;
					int frameNo = (int)Math.Min(emitted + emit.Count + 1, emitEst);
					int frameTotal = (int)Math.Min(emitEst, 2147483647L);
					string totalTail = ((dedup != null) ? "" : $"/共{frameTotal}帧");
					int framePct = FrameStagePct(emitted, emitEst);
					string stage = ((!opt.Upscale) ? (opt.HasEnhance ? "增强" : "输出") : (opt.Interpolate ? "补帧+超分" : "超分"));
					SubStep progress2 = new SubStep(progress, $"{stage} 第{frameNo}帧{totalTail}", framePct);
					bool reused = false;
					if (opt.Upscale)
					{
						long tu = Stopwatch.GetTimestamp();
						if (memPipe)
						{
							mem = await UpscaleService.UpscaleToBitmapAsync(path, upScale, opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze, opt.Detail, opt.Deblur, progress2, ct, upModel, maxOutputSide: 0, maxComposeBytes: 0).ConfigureAwait(continueOnCapturedContext: false);
						}
						else
						{
							byte[] digest = FramePixelDigest(path);
							if (digest != null && upPrevOut != null && upPrevHash != null && digest.SequenceEqual(upPrevHash))
							{
								emit.Add(upPrevOut);
								emitDurs?.Add(dur);
								reused = true;
								int num56 = reuseHits;
								reuseHits = num56 + 1;
							}
							else
							{
								string upPath = System.IO.Path.Combine(frameDir, $"upsc_{emitted + emit.Count:D6}{".jpg"}");
								await UpscaleService.UpscaleAsync(path, upPath, upScale, opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze, opt.Detail, opt.Deblur, jpeg: true, progress2, ct, upModel, maxOutputSide: 0, maxComposeBytes: 0).ConfigureAwait(continueOnCapturedContext: false);
								path = upPath;
								emit.Add(path);
								emitDurs?.Add(dur);
								upPrevHash = digest;
								upPrevOut = path;
							}
						}
						long num57 = Ms(tu);
						msUpscale += num57;
						JobHost.PushUnit(frameNo, frameTotal);
						progress?.Report((framePct, $"{stage} 第{frameNo}帧{totalTail}"));
						long frameNowMs = Environment.TickCount64;
						if (frameLog.ShouldLog(frameNowMs, frameNo, frameTotal))
						{
							int omittedFrames = frameLog.TakeSuppressedSinceLog();
							string frameLine = (reused ? $"超分 {frameNo}/{frameTotal} · 画面与上一帧完全相同,复用上一次结果" : ($"超分 {frameNo}/{frameTotal} · 本帧 {(double)num57 / 1000.0:0.##} 秒" + ((enhanceSteps > 0) ? $"(含后处理 {enhanceSteps} 步)" : "")));
							if (omittedFrames > 0)
							{
								frameLine += $"（此前省略 {omittedFrames} 帧明细）";
							}
							AppDebug.LogD(frameLine);
						}
					}
					else if (opt.HasEnhance)
					{
						long tu = Stopwatch.GetTimestamp();
						if (memPipe)
						{
							mem = await UpscaleService.EnhanceToBitmapAsync(path, opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze, opt.Detail, opt.Deblur, progress2, ct).ConfigureAwait(continueOnCapturedContext: false);
						}
						else
						{
							string upPath = System.IO.Path.Combine(frameDir, $"ench_{emitted + emit.Count:D6}{".jpg"}");
							await UpscaleService.EnhanceAsync(path, upPath, opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze, opt.Detail, opt.Deblur, jpeg: true, progress2, ct).ConfigureAwait(continueOnCapturedContext: false);
							path = upPath;
							emit.Add(path);
							emitDurs?.Add(dur);
						}
						long num58 = Ms(tu);
						msEnhance += num58;
						progress?.Report((framePct, $"{stage} 第{frameNo}帧{totalTail}"));
						if (frameLog.ShouldLog(Environment.TickCount64, frameNo, frameTotal))
						{
							int omittedFrames = frameLog.TakeSuppressedSinceLog();
							string frameLine = $"增强 {frameNo}/{frameTotal} · 本帧 {(double)num58 / 1000.0:0.##} 秒({enhanceSteps} 步)";
							if (omittedFrames > 0)
							{
								frameLine += $"（此前省略 {omittedFrames} 帧明细）";
							}
							AppDebug.LogD(frameLine);
						}
					}
					else
					{
						emit.Add(path);
						emitDurs?.Add(dur);
					}
					if (mem != null)
					{
						FeedOut(mem, dur, asTail);
					}
					if (needDurs)
					{
						emittedDur += dur;
						tailDurs.Add(dur);
						if (tailDurs.Count > 5)
						{
							tailDurs.RemoveAt(0);
						}
					}
				}
				void ReportFrame(string what, int li, int ri, int j, int of, bool force)
				{
					if (!opt.Upscale && !opt.HasEnhance && (force || Ms(gridT0) >= 150))
					{
						double num54 = ((of <= 1) ? 0.0 : ((double)j / (double)of));
						long val4 = (long)Math.Max(0.0, Math.Round((double)li + (double)(ri - li) * num54));
						int num55 = PctIn(40, 89, Math.Min(val4, totalEstSafe), Math.Max(1, totalEstSafe));
						string text8 = $"{what} 第{Math.Min(li + 1, totalEstSafe)}帧/共{totalEstSafe}帧";
						if (!(text8 == lastBeat) || num55 != lastPct)
						{
							lastBeat = text8;
							lastPct = num55;
							gridT0 = Stopwatch.GetTimestamp();
							JobHost.PushUnit(Math.Min(li + 1, totalEstSafe), totalEstSafe);
							progress?.Report((num55, text8));
						}
					}
				}
			}
			if (enc == null || emitted == 0)
			{
				throw new InvalidOperationException("视频帧太少,无法处理");
			}
			long timestamp5 = Stopwatch.GetTimestamp();
			enc.Finish(tailFramePath, ct);
			msEncode += Ms(timestamp5);
			int contentFrames = enc.FedFrames;
			int tailHoldFrames = enc.TailHoldFrames;
			int outputFrames = enc.OutputFrames;
			if (needDurs)
			{
				AppDebug.LogD($"时长表: 内容 {contentFrames} 帧 + 尾保持补 {tailHoldFrames} 帧 = {outputFrames} 输出帧,内容合计 {emittedDur:0.###} 秒(源 {srcDur:0.###} 秒);差值 {emittedDur - srcDur:+0.000;-0.000;0.000} 秒;末 5 项 " + string.Join(", ", tailDurs.Select((double d) => $"{d * 1000.0:0.#}ms")));
			}
			AppDebug.LogD("音频:" + enc.AudioNote);
			if (enc.AudioNote.Contains("无声", StringComparison.Ordinal) && !enc.AudioNote.Contains("没有音频轨", StringComparison.Ordinal))
			{
				AppDebug.Log("⚠ 输出视频没有声音(源音频没能接进成片)");
			}
			LogPhase("拆帧", msExtract, totalSrc);
			if (dedup != null)
			{
				LogPhase("去重", msDedup, totalSrc);
			}
			if (opt.Interpolate)
			{
				LogPhase("补帧", msInterp, emitted);
				(long, long, long) tuple7 = RifeService.StatsSnapshot();
				long num41 = tuple7.Item3 + tuple7.Item1 + tuple7.Item2;
				AppDebug.LogD($"补帧统计: 共 {num41} 对帧 → 完全相同跳过 {tuple7.Item1},近似跳过 {tuple7.Item2},实际推理 {tuple7.Item3}" + ((num41 > 0) ? $"(跳过占比 {(double)(tuple7.Item1 + tuple7.Item2) * 100.0 / (double)num41:0.#}%)" : "") + (opt.SceneCutEnabled ? $" · 转场切点 {cutPairs} 对不插帧(阈值 {(double)opt.SceneCut / 100.0:0.00})" : " · 转场判定关:未查切点,所有帧对照常插帧"));
				AppDebug.Log($"补帧完成:新增 {interpMadeAll} 帧" + ((tuple7.Item1 + tuple7.Item2 > 0) ? $"(其中 {tuple7.Item1 + tuple7.Item2} 对画面静止,直接沿用前一帧)" : "") + ((interpDegradedAll > 0) ? $";{interpDegradedAll} 格补帧失败,已用源帧顶上(画面会顿一下)" : ""));
			}
			if (opt.Upscale)
			{
				LogPhase("超分", msUpscale, emitted);
				if (reuseHits > 0)
				{
					AppDebug.LogD($"超分复用: {emitted} 帧里有 {reuseHits} 帧的画面与上一帧完全相同,直接沿用上一次的成果({(double)reuseHits * 100.0 / (double)Math.Max(1, emitted):0.#}% 免跑推理)");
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
				double value6 = (double)dedup.Kept / Math.Max(0.001, srcDur);
				AppDebug.Log($"去重完成: 一共 {dedup.Seen} 帧 · 共去重 {num42} 帧" + ((dedup.Seen > 1) ? $"({(double)num42 * 100.0 / (double)dedup.Seen:0.0}%),内容帧率 {srcFps:0.##}→{value6:0.##} fps" : "") + " · 实走 " + dedup.ActualText);
			}
			AppDebug.LogD($"分批完成: {batchNo} 批 · 源帧 {totalSrc} · 输出帧 {outputFrames}" + ((tailHoldFrames > 0) ? $"(内容 {contentFrames} + 尾保持补 {tailHoldFrames})" : ""));
			if (enc.SkippedFrames > 0)
			{
				AppDebug.Log($"⚠ 有 {enc.SkippedFrames} 帧没能喂进编码器:画面少这几帧,时长已按原节奏补齐(不会音画漂移)");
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
				double num45 = ((needDurs || outFps <= 0) ? emittedDur : ((double)emitted / (double)outFps));
				long num46 = MediaFrameIO.ProbeDurationMs(output);
				if (num46 > 0)
				{
					num45 = (double)num46 / 1000.0;
				}
				AppDebug.LogD("===== 视频处理结束 =====");
				if (frameLog.Seen > 0)
				{
					AppDebug.LogD($"帧明细日志: 共 {frameLog.Seen} 帧 · 实写 {frameLog.Written} 条 · 省略 {frameLog.SuppressedTotal} 条(首/末帧及每10帧且≥2秒采样；批均值/阶段汇总/异常日志不受影响)");
				}
				AppDebug.Log($"总耗时: {(double)num43 / 1000.0:0.##} 秒 · 源 {srcDur:0.###} 秒 → 成片 {num45:0.###} 秒(差 {num45 - srcDur:+0.000;-0.000;0.000} 秒)· {totalSrc} 源帧 → {outputFrames} 输出帧" + ((tailHoldFrames > 0) ? $"(内容 {contentFrames} + 尾保持补 {tailHoldFrames})" : "") + $" · {batchNo} 批");
				try
				{
					AppDebug.LogD($"GC(自进程启动): gen0 {GC.CollectionCount(0)} · gen1 {GC.CollectionCount(1)} · gen2 {GC.CollectionCount(2)} · 当前占用 {GC.GetTotalMemory(forceFullCollection: false) / 1024 / 1024} MB");
				}
				catch
				{
				}
				AppDebug.LogD($"输出文件: {output} · {AppDebug.SizeText(num44)} · 平均码率约 {((num45 > 0.0) ? ((double)(num44 * 8) / num45 / 1000000.0) : 0.0):0.##} Mbps");
				AppDebug.LogD($"峰值临时盘: 实测 {AppDebug.SizeText(peakDisk)} / 开工前预估 {AppDebug.SizeText(peakEstBytes)}(单批上限 {batchFrames} 帧)");
				if (opt.Interpolate)
				{
					double num47 = msInterp / Math.Max(1, emitted);
					string engineNow = (useAlh ? (AlhFlowService.ConfigSummary() + " · 作业档位 " + AlhFlowService.TierName(AlhFlowService.ActiveTier)) : RifeService.ConfigSummary());
					AppDebug.LogD($"补帧档位复核: {engineNow} · 实际 {num47:0.#} ms/帧({emitted} 帧)");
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
			progress?.Report((100, "完成"));
			AppDebug.Log("全部完成");
		}
		catch (System.Exception ex10)
		{
			jobFailed = true;
			AppDebug.LogException("VideoService.ProcessCoreAsync", ex10);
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
			try
			{
				extractor?.Dispose();
			}
			catch
			{
			}
			TryDeleteDir(workDir);
			if (jobFailed || ct.IsCancellationRequested)
			{
				ReleaseIdleNetworksFresh(jobFailed ? "作业失败" : "任务已取消");
			}
			else
			{
				ReleaseIdleNetworks();
			}
		}
		static void DisposePtFrames(List<MediaFrameIO.BatchFrame> b)
		{
			foreach (MediaFrameIO.BatchFrame item11 in b)
			{
				try
				{
					item11.Bmp?.Dispose();
				}
				catch
				{
				}
			}
		}
		void FeedOut(SKBitmap bmp, double dur, bool asTail)
		{
			long timestamp9 = Stopwatch.GetTimestamp();
			SKBitmap sKBitmap7 = bmp;
			try
			{
				MediaFrameIO.FrameEncodeSession frameEncodeSession = enc;
				if (frameEncodeSession == null)
				{
					string text6 = System.IO.Path.Combine(frameDir, "head_ai.jpg");
					MediaFrameIO.SaveFrame(sKBitmap7, text6);
					frameEncodeSession = (enc = MediaFrameIO.FrameEncodeSession.Open(text6, output, encKeyFps, opt.HighQuality, input, rotDeg, ct, fpsTimeline, extractor.DecodedTags));
					TryDeleteFile(text6);
					AppDebug.LogD($"打开编码会话(单遍,内存喂帧):首帧 {sKBitmap7.Width}×{sKBitmap7.Height}");
				}
				if (asTail)
				{
					string text7 = System.IO.Path.Combine(frameDir, "tail_ai.jpg");
					MediaFrameIO.SaveFrame(sKBitmap7, text7);
					tailFramePath = text7;
				}
				frameEncodeSession.FeedFrames(new SKBitmap[1] { sKBitmap7 }, (!needDurs) ? null : new double[1] { dur }, ct);
				sKBitmap7 = null;
			}
			finally
			{
				sKBitmap7?.Dispose();
			}
			emitted++;
			msEncode += Ms(timestamp9);
		}
		static Task InterpOne(string lp, string rp, float t, string outPath)
		{
			RifeService.InterpPair(lp, rp, t, outPath);
			return Task.CompletedTask;
		}
		static Task InterpOneBits(SKBitmap lb, SKBitmap rb, float t, string outPath)
		{
			RifeService.InterpPair(lb, rb, t, outPath);
			return Task.CompletedTask;
		}
		void PtRestart()
		{
			extractor.MemoryMode = false;
			if (extractor.ProducedFrames != 0)
			{
				extractor.Dispose();
				extractor = MediaFrameIO.FrameExtractor.Open(input, srcFps);
			}
		}
		async Task<bool> RunPassthroughAsync()
		{
			int ptFrames = Math.Clamp((int)(25165824 / Math.Max(1L, px * 4)), 2, 16);
			extractor.MemoryMode = true;
			AppDebug.LogD($"直通通道:中间帧不落盘 · 每批 {ptFrames} 帧驻留内存(约 {(double)(ptFrames * px * 4) / 1048576.0:0}MB/批,队列 2 批)· 解码与编码并行");
			List<MediaFrameIO.BatchFrame> first = extractor.NextBatch(frameDir, ptFrames, null, 0, 0, ct);
			SKBitmap sKBitmap4 = ((first.Count > 0) ? first[0].Bmp : null);
			if (sKBitmap4 == null)
			{
				DisposePtFrames(first);
				AppDebug.Log("⚠ 直通通道首批未取到内存帧,已改由逐帧落盘方式执行" + ((extractor.ProducedFrames > 0) ? "(已重开解码器,不会漏帧)" : ""));
				PtRestart();
				return false;
			}
			BlockingCollection<(SKBitmap?[] bmps, double[] durs)> q;
			CancellationTokenSource stop;
			List<long> srcPts2;
			List<double> srcDurs2;
			SKBitmap heldBmp;
			int heldIdx;
			string tailPath;
			int totalSrc2;
			if (sKBitmap4.Width % 2 == 0 && sKBitmap4.Height % 2 == 0)
			{
				q = new BlockingCollection<(SKBitmap[], double[])>(2);
				stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
				bool result = default(bool);
				try
				{
					srcPts2 = new List<long>();
					srcDurs2 = new List<double>();
					MediaFrameIO.FrameEncodeSession enc2 = null;
					heldBmp = null;
					heldIdx = -1;
					tailPath = null;
					totalSrc2 = 0;
					long extTicks = 0L;
					double ptDur = 0.0;
					double ptEncMs = 0.0;
					Task prod = Task.Run(delegate
					{
						long timestamp6 = Stopwatch.GetTimestamp();
						try
						{
							Settle(first, extractor.IsEof);
							while (!extractor.IsEof)
							{
								stop.Token.ThrowIfCancellationRequested();
								List<MediaFrameIO.BatchFrame> list9 = extractor.NextBatch(frameDir, ptFrames, null, 0, 0, stop.Token);
								if (list9.Count == 0)
								{
									break;
								}
								Settle(list9, extractor.IsEof);
							}
						}
						catch
						{
							heldBmp?.Dispose();
							heldBmp = null;
							throw;
						}
						finally
						{
							extTicks = Stopwatch.GetTimestamp() - timestamp6;
							q.CompleteAdding();
						}
					});
					try
					{
						foreach (var item12 in q.GetConsumingEnumerable(ct))
						{
							if (enc2 == null)
							{
								SKBitmap sKBitmap5 = item12.bmps.FirstOrDefault((SKBitmap x) => x != null);
								if (sKBitmap5 == null)
								{
									AppDebug.Log("⚠ 拆帧开头几帧没解出来:画面前移一点,时长由编码器按节奏补齐");
									continue;
								}
								string text5 = System.IO.Path.Combine(frameDir, "head_direct.jpg");
								MediaFrameIO.SaveFrame(sKBitmap5, text5);
								progress?.Report((2, "合帧中"));
								enc2 = MediaFrameIO.FrameEncodeSession.Open(text5, output, encKeyFps, opt.HighQuality, input, rotDeg, ct, fpsTimeline, extractor.DecodedTags);
							}
							long timestamp7 = Stopwatch.GetTimestamp();
							try
							{
								enc2.FeedFrames(item12.bmps, vfrActive ? item12.durs : null, ct);
							}
							catch
							{
								SKBitmap[] item6 = item12.bmps;
								foreach (SKBitmap sKBitmap6 in item6)
								{
									try
									{
										sKBitmap6?.Dispose();
									}
									catch
									{
									}
								}
								throw;
							}
							ptEncMs += (double)Ms(timestamp7);
							double[] item7 = item12.durs;
							foreach (double num49 in item7)
							{
								ptDur += num49;
							}
							int fedFrames = enc2.FedFrames;
							int item8 = ((totalEst > 0) ? (1 + (int)(94.0 * Math.Min(1.0, (double)fedFrames / (double)totalEst))) : 5);
							progress?.Report((item8, $"合帧 第{Math.Min(fedFrames, totalEst)}帧/共{totalEst}帧"));
						}
						await prod;
						if (enc2 == null || enc2.FedFrames == 0)
						{
							throw new InvalidOperationException("视频帧太少,无法处理");
						}
						long timestamp8 = Stopwatch.GetTimestamp();
						enc2.Finish(tailPath, ct);
						ptEncMs += (double)Ms(timestamp8);
						string audioNote = enc2.AudioNote;
						int skippedFrames = enc2.SkippedFrames;
						int ptContentFrames = enc2.FedFrames;
						int ptTailHoldFrames = enc2.TailHoldFrames;
						int ptOutputFrames = enc2.OutputFrames;
						enc2.Dispose();
						enc2 = null;
						long num50 = Ms(tTask);
						long num51 = MediaFrameIO.ProbeDurationMs(output);
						if (num51 > 0)
						{
							ptDur = (double)num51 / 1000.0;
						}
						AppDebug.LogD("===== 视频处理结束(直通通道)=====");
						AppDebug.LogD("音频:" + audioNote);
						if (audioNote.Contains("无声", StringComparison.Ordinal) && !audioNote.Contains("没有音频轨", StringComparison.Ordinal))
						{
							AppDebug.Log("⚠ 输出视频没有声音(源音频没能接进成片)");
						}
						if (skippedFrames > 0)
						{
							AppDebug.Log($"⚠ 有 {skippedFrames} 帧没能喂进编码器:画面少这几帧,时长已按原节奏补齐(不会音画漂移)");
						}
						AppDebug.Log($"总耗时: {(double)num50 / 1000.0:0.##} 秒 · 源 {srcDur:0.###} 秒 → 成片 {ptDur:0.###} 秒(差 {ptDur - srcDur:+0.000;-0.000;0.000} 秒)· {totalSrc2} 源帧 → {ptOutputFrames} 输出帧" + ((ptTailHoldFrames > 0) ? $"(内容 {ptContentFrames} + 尾保持补 {ptTailHoldFrames})" : "") + " 中间不落盘");
						AppDebug.LogD($"两条线各自墙钟: 解码 {(double)extTicks / (double)Stopwatch.Frequency:0.##} 秒 · 编码+喂帧 {ptEncMs / 1000.0:0.##} 秒 · 全程落盘帧数 2(首帧探尺寸 + 末帧补时长)");
						result = true;
						return result;
					}
					catch (System.Exception ex11)
					{
						System.Exception ex12 = ex11;
						stop.Cancel();
						try
						{
							await prod;
						}
						catch
						{
						}
						if (!(ex12 is OperationCanceledException) && (enc2 == null || enc2.FedFrames == 0) && !ct.IsCancellationRequested)
						{
							AppDebug.Log($"⚠ 直通通道建会话前失败({ex12.GetType().Name}: {ex12.Message.Split('\n')[0]})" + "→ 退回磁盘路线重跑这一次");
							PtRestart();
							result = false;
							return result;
						}
						ExceptionDispatchInfo.Capture((ex11 as System.Exception) ?? throw ex11).Throw();
					}
					finally
					{
						(SKBitmap[], double[]) item9;
						while (q.TryTake(out item9))
						{
							SKBitmap[] item6 = item9.Item1;
							for (int num52 = 0; num52 < item6.Length; num52++)
							{
								item6[num52]?.Dispose();
							}
						}
						heldBmp?.Dispose();
						try
						{
							q.Dispose();
						}
						catch
						{
						}
						try
						{
							enc2?.Dispose();
						}
						catch
						{
						}
					}
				}
				finally
				{
					if (stop != null)
					{
						((IDisposable)stop).Dispose();
					}
				}
				return result;
			}
			DisposePtFrames(first);
			AppDebug.Log($"⚠ 源尺寸 {sKBitmap4.Width}×{sKBitmap4.Height} 宽高为奇数,编码器要求偶数 → 已退回逐帧落盘路线(解码器已重开)");
			PtRestart();
			return false;
			void Settle(List<MediaFrameIO.BatchFrame> b, bool isLast)
			{
				AppendPts(srcPts2, srcDurs2, b, srcFps);
				totalSrc2 += b.Count;
				List<SKBitmap> list10 = new List<SKBitmap>(b.Count + 1);
				List<double> list11 = new List<double>(b.Count + 1);
				if (heldBmp != null)
				{
					list10.Add(heldBmp);
					list11.Add(SumDurs(heldIdx, heldIdx + 1, srcDurs2, srcFps));
					heldBmp = null;
					heldIdx = -1;
				}
				for (int num53 = 0; num53 < b.Count; num53++)
				{
					SKBitmap bmp2 = b[num53].Bmp;
					bool flag11 = num53 == b.Count - 1;
					if (bmp2 == null)
					{
						list11.Add((flag11 && isLast) ? SumDurs(b[num53].Index, srcPts2.Count, srcDurs2, srcFps) : SumDurs(b[num53].Index, b[num53].Index + 1, srcDurs2, srcFps));
						list10.Add(null);
					}
					else if (flag11 && !isLast)
					{
						heldBmp = bmp2;
						heldIdx = b[num53].Index;
					}
					else
					{
						if (flag11)
						{
							try
							{
								tailPath = System.IO.Path.Combine(frameDir, "tail_direct.jpg");
								MediaFrameIO.SaveFrame(bmp2, tailPath);
							}
							catch (System.Exception ex13)
							{
								tailPath = null;
								AppDebug.Log("⚠ 直通末帧另存失败(成片可能短一帧时长): " + ex13.Message.Split('\n')[0]);
							}
							list11.Add(SumDurs(b[num53].Index, srcPts2.Count, srcDurs2, srcFps));
						}
						else
						{
							list11.Add(SumDurs(b[num53].Index, b[num53].Index + 1, srcDurs2, srcFps));
						}
						list10.Add(bmp2);
					}
				}
				if (list10.Count == 0)
				{
					return;
				}
				try
				{
					q.Add((list10.ToArray(), list11.ToArray()), stop.Token);
				}
				catch
				{
					foreach (SKBitmap item13 in list10)
					{
						item13?.Dispose();
					}
					throw;
				}
			}
		}
	}

	private static void LogPhase(string name, long ms, int frames)
	{
		AppDebug.LogD((frames > 0) ? $"⏱ {name}: {(double)ms / 1000.0:0.##} 秒({frames} 帧)" : $"⏱ {name}: {(double)ms / 1000.0:0.##} 秒");
	}

	private static string DedupModeName(VideoOptions o)
	{
		return o.DedupLevel switch
		{
			0 => "智能", 
			1 => "动漫", 
			_ => (o.DedupAlgo == 1) ? "手动-帧差+SSIM" : "手动-帧率采样", 
		};
	}

	private static string ModelLabelFor(VideoOptions o)
	{
		int num = ((o.UpscaleModel >= 0) ? Math.Clamp(o.UpscaleModel, 0, UpscaleService.ModelList.Length - 1) : UpscaleService.VideoModelIndex);
		return UpscaleService.ModelList[num].Label;
	}

	private static string DescribeOptions(VideoOptions o)
	{
		try
		{
			string value = (o.SceneCutEnabled ? $"转场判定 {o.SceneCut}" : "转场判定 关");
			string text = (o.Dedup ? (o.DedupLevel switch
			{
				2 => (o.DedupAlgo == 1) ? $"开({DedupModeName(o)}/快筛 {o.DedupSadThr:0.##}/相似度 {o.DedupSsimThr:0.###})" : $"开({DedupModeName(o)} {o.DedupFps}fps)", 
				1 => $"开({DedupModeName(o)}/档位 {o.DedupAnime})", 
				_ => $"开({DedupModeName(o)}/策略 {o.DedupSmart})", 
			}) : "关");
			string value2 = text;
			string text5 = (o.Upscale ? ("开(" + UpscaleService.ScaleLabel(o.UpscaleScale) + " · 模型 " + ModelLabelFor(o)) : "关");
			text = $"超分 {text5} · 补帧 {(o.Interpolate ? $"{o.InterpFactor}x · {value}" : "关")} · 去重 {value2}";
			string text2 = (o.HasEnhance ? ($" · 降噪 {((o.Denoise == 0) ? "关" : ((o.Denoise == 1) ? "弱" : ((o.Denoise == 2) ? "中" : "强")))} · 清晰度 {o.Clarity} · 锐化 {o.Sharpen} · 钝化蒙版 {o.Unsharp} · 去雾 {o.Dehaze} · 细节 {o.Detail} · 去模糊 {o.Deblur}" + (o.Upscale ? "" : " · ⚠ 超分关:增强按「只增强不放大」单独跑一趟")) : "");
			string text3 = (o.HighQuality ? "MP4 高质量(码率翻倍)" : "MP4 标准");
			string text4 = o.VfrMode switch
			{
				0 => "关", 
				2 => "始终按真实时间轴", 
				_ => "自动", 
			};
			return text + text2 + " · 导出 " + text3 + " · 输出帧率 自动(源×倍数) · VFR " + text4;
		}
		catch
		{
			return "未知";
		}
	}

	private static long DirBytes(string dir)
	{
		long num = 0L;
		try
		{
			if (!Directory.Exists(dir))
			{
				return 0L;
			}
			string[] files = Directory.GetFiles(dir);
			foreach (string fileName in files)
			{
				try
				{
					num += new FileInfo(fileName).Length;
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
		return num;
	}

	public static async Task<(double dur, double fps)> ProbeMediaAsync(string input)
	{
		try
		{
			return await Task.Run(delegate
			{
				MediaMetadataRetriever mediaMetadataRetriever = new MediaMetadataRetriever();
				try
				{
					mediaMetadataRetriever.SetDataSource(input);
					double result;
					double num = (double.TryParse(mediaMetadataRetriever.ExtractMetadata(MetadataKey.Duration), out result) ? (result / 1000.0) : 0.0);
					double num2 = 0.0;
					string text = mediaMetadataRetriever.ExtractMetadata(MetadataKey.CaptureFramerate);
					if (text != null && double.TryParse(text, out var result2) && result2 > 0.0)
					{
						num2 = result2;
					}
					if (num2 <= 0.0 && num > 0.0 && OperatingSystem.IsAndroidVersionAtLeast(28))
					{
						string text2 = mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoFrameCount);
						if (text2 != null && int.TryParse(text2, out var result3) && result3 > 0)
						{
							double num3 = (double)result3 / num;
							if (num3 >= 1.0 && num3 <= 480.0)
							{
								num2 = num3;
							}
						}
					}
					if (num2 <= 0.0)
					{
						double num4 = MediaFrameIO.ProbeFpsFromDeltas(input);
						if (num4 > 0.0)
						{
							num2 = num4;
							AppDebug.LogD($"帧率兜底 ③:由 PTS 间隔中位数推得 {num2:0.#}fps");
						}
					}
					if (num2 <= 0.0)
					{
						AppDebug.Log("⚠ 未能读取源视频帧率(三种方式均已尝试),按 30fps 处理 —— 若输出视频播放速度异常,原因通常在此");
					}
					return (dur: num, fps: num2);
				}
				finally
				{
					mediaMetadataRetriever.Release();
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch
		{
			return (dur: 0.0, fps: 0.0);
		}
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

	private static (double fps, double conf, double gap) EstimateContentFps(List<string> frames, double srcFps, IProgress<(int pct, string msg)>? progress = null)
	{
		if (frames.Count < 8)
		{
			return (fps: 0.0, conf: 0.3, gap: 0.0);
		}
		int step = Math.Max(1, (frames.Count + 119) / 120);
		List<string> list = ((step == 1) ? frames : frames.Where((string _, int i) => i % step == 0).ToList());
		List<double> list2 = new List<double>();
		int sw;
		int sh;
		byte[] a = SampleGray(list[0], 16, out sw, out sh);
		AppDebug.Log($"去重:识别拍数中,抽样 {list.Count} 帧");
		long timestamp = Stopwatch.GetTimestamp();
		for (int j = 1; j < list.Count; j++)
		{
			byte[] array = SampleGray(list[j], 16, out sw, out sh);
			double num = MeanAbsDiff(a, array);
			list2.Add(Math.Clamp(num / 32.0, 0.0, 1.0));
			a = array;
			if (j % 10 == 0)
			{
				progress?.Report((32 + (int)(1.0 * (double)j / (double)Math.Max(1, list.Count)), "去重:识别拍数"));
			}
			if (Ms(timestamp) >= 1500 || j == list.Count - 1)
			{
				timestamp = Stopwatch.GetTimestamp();
				AppDebug.Log($"去重:识别拍数中 {j}/{list.Count - 1}");
			}
		}
		if (list2.Count < 4)
		{
			return (fps: 0.0, conf: 0.3, gap: 0.0);
		}
		List<int> list3 = new List<int>();
		double[] array2 = new double[3] { 0.02, 0.01, 0.005 };
		foreach (double num2 in array2)
		{
			list3.Clear();
			for (int l = 0; l < list2.Count; l++)
			{
				if (list2[l] > num2)
				{
					list3.Add(l);
				}
			}
			if (list3.Count >= 4)
			{
				break;
			}
		}
		if (list3.Count < 4)
		{
			return (fps: 0.0, conf: 0.3, gap: 0.0);
		}
		List<double> list4 = new List<double>();
		for (int m = 1; m < list3.Count; m++)
		{
			list4.Add(list3[m] - list3[m - 1]);
		}
		list4.Sort();
		double med = list4[list4.Count / 2];
		List<double> list5 = list4.Where((double g) => g >= med * 0.5 && g <= med * 2.0).ToList();
		if (list5.Count < 3)
		{
			list5 = list4;
		}
		double meanGap = list5.Average();
		double num3 = meanGap * (double)step;
		if (num3 < 1.2)
		{
			return (fps: srcFps, conf: 0.25, gap: num3);
		}
		double item = Math.Clamp(srcFps / num3, 0.5, srcFps);
		int num4 = list5.Count((double g) => Math.Abs(g - meanGap) <= 1.0);
		double d = list5.Sum((double g) => (g - meanGap) * (g - meanGap)) / (double)Math.Max(1, list5.Count);
		double num5 = ((meanGap > 0.0) ? (Math.Sqrt(d) / meanGap) : 1.0);
		double item2 = Math.Clamp((double)num4 / (double)Math.Max(1, list5.Count) * Math.Max(0.0, 1.0 - num5) * (double)list5.Count / (double)Math.Max(1, list4.Count), 0.0, 1.0);
		return (fps: item, conf: item2, gap: num3);
	}

	private static bool IsCommonFps(double fps, double srcFps)
	{
		int[] array = new int[7] { 8, 10, 12, 15, 20, 24, 30 };
		foreach (double num in array)
		{
			if (Math.Abs(fps - num) / Math.Max(num, 1.0) < 0.05)
			{
				return true;
			}
		}
		return false;
	}

	private static byte[] SampleGray(string png, int scale, out int sw, out int sh)
	{
		BitmapFactory.Options options = new BitmapFactory.Options
		{
			InJustDecodeBounds = true
		};
		BitmapFactory.DecodeFile(png, options);
		if (options.OutWidth <= 0)
		{
			sw = 1;
			sh = 1;
			return new byte[1];
		}
		int num = 1;
		while (options.OutWidth / (num * 2) >= scale * 2 && options.OutHeight / (num * 2) >= scale * 2)
		{
			num *= 2;
		}
		options = new BitmapFactory.Options
		{
			InSampleSize = num,
			InPreferredConfig = Bitmap.Config.Argb8888
		};
		using Bitmap bitmap = BitmapFactory.DecodeFile(png, options);
		if (bitmap == null)
		{
			sw = 1;
			sh = 1;
			return new byte[1];
		}
		sw = Math.Max(1, bitmap.Width);
		sh = Math.Max(1, bitmap.Height);
		byte[] array = new byte[sw * sh];
		int[] array2 = new int[sw * sh];
		bitmap.GetPixels(array2, 0, sw, 0, 0, sw, sh);
		for (int i = 0; i < array2.Length; i++)
		{
			int num2 = array2[i];
			array[i] = (byte)(77 * ((num2 >> 16) & 0xFF) + 150 * ((num2 >> 8) & 0xFF) + 29 * (num2 & 0xFF) >> 8);
		}
		return array;
	}

	/// <summary>
	/// 去重专用取样:按 2 的幂降采样解码后平滑缩到 160×90,一次填充 DedupSample(亮度 + 平均色块)。
	/// 解码失败返回 Valid=false 的样本,规划器会保守地保留该帧而不是误删。
	/// </summary>
	private static DedupSample LoadDedupSample(string png)
	{
		try
		{
			BitmapFactory.Options bounds = new BitmapFactory.Options
			{
				InJustDecodeBounds = true
			};
			BitmapFactory.DecodeFile(png, bounds);
			if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
			{
				return new DedupSample();
			}
			int sample = 1;
			while (bounds.OutWidth / (sample * 2) >= DedupSample.Width * 2 && bounds.OutHeight / (sample * 2) >= DedupSample.Height * 2)
			{
				sample *= 2;
			}
			BitmapFactory.Options options = new BitmapFactory.Options
			{
				InSampleSize = sample,
				InPreferredConfig = Bitmap.Config.Argb8888
			};
			using Bitmap bitmap = BitmapFactory.DecodeFile(png, options);
			if (bitmap == null)
			{
				return new DedupSample();
			}
			Bitmap scaled = null;
			Bitmap use = bitmap;
			if (bitmap.Width != DedupSample.Width || bitmap.Height != DedupSample.Height)
			{
				scaled = Bitmap.CreateScaledBitmap(bitmap, DedupSample.Width, DedupSample.Height, true);
				if (scaled != null)
				{
					use = scaled;
				}
			}
			try
			{
				if (use.Width != DedupSample.Width || use.Height != DedupSample.Height)
				{
					return new DedupSample();
				}
				int[] pixels = new int[DedupSample.Span];
				use.GetPixels(pixels, 0, DedupSample.Width, 0, 0, DedupSample.Width, DedupSample.Height);
				return DedupSample.FromArgb(pixels);
			}
			finally
			{
				scaled?.Dispose();
			}
		}
		catch
		{
			return new DedupSample();
		}
	}

	private static byte[] AreaGray(string png, int gw, int gh)
	{
		int ar;
		int ag;
		int ab;
		return AreaProbe(png, gw, gh, out ar, out ag, out ab);
	}

	private static byte[] AreaProbe(string png, int gw, int gh, out int ar, out int ag, out int ab)
	{
		ar = (ag = (ab = -1));
		BitmapFactory.Options options = new BitmapFactory.Options
		{
			InJustDecodeBounds = true
		};
		BitmapFactory.DecodeFile(png, options);
		if (options.OutWidth <= 0)
		{
			return new byte[1];
		}
		int num = 1;
		while (options.OutWidth / (num * 2) >= gw * 2 && options.OutHeight / (num * 2) >= gh * 2)
		{
			num *= 2;
		}
		BitmapFactory.Options options2 = new BitmapFactory.Options
		{
			InSampleSize = num,
			InPreferredConfig = Bitmap.Config.Argb8888
		};
		using Bitmap bitmap = BitmapFactory.DecodeFile(png, options2);
		if (bitmap == null)
		{
			return new byte[1];
		}
		using Bitmap bitmap2 = Bitmap.CreateScaledBitmap(bitmap, gw, gh, true);
		if (bitmap2 == null)
		{
			return new byte[1];
		}
		int[] array = new int[gw * gh];
		bitmap2.GetPixels(array, 0, gw, 0, 0, gw, gh);
		byte[] array2 = new byte[array.Length];
		long num2 = 0L;
		long num3 = 0L;
		long num4 = 0L;
		for (int i = 0; i < array.Length; i++)
		{
			int num5 = array[i];
			int num6 = (num5 >> 16) & 0xFF;
			int num7 = (num5 >> 8) & 0xFF;
			int num8 = num5 & 0xFF;
			array2[i] = (byte)(77 * num6 + 150 * num7 + 29 * num8 >> 8);
			num2 += num6;
			num3 += num7;
			num4 += num8;
		}
		ar = (int)(num2 / array.Length);
		ag = (int)(num3 / array.Length);
		ab = (int)(num4 / array.Length);
		return array2;
	}

	private static double Median(List<double> v)
	{
		double[] array = new double[v.Count];
		v.CopyTo(array);
		Array.Sort(array);
		int num = array.Length / 2;
		if ((array.Length & 1) != 1)
		{
			return (array[num - 1] + array[num]) * 0.5;
		}
		return array[num];
	}

	private static double HistCorr(byte[] a, byte[] b)
	{
		if (a.Length != b.Length || a.Length == 0)
		{
			return 1.0;
		}
		Span<int> span = stackalloc int[32];
		Span<int> span2 = stackalloc int[32];
		for (int i = 0; i < a.Length; i++)
		{
			span[a[i] >> 3]++;
			span2[b[i] >> 3]++;
		}
		double num = 0.0;
		double num2 = 0.0;
		for (int j = 0; j < 32; j++)
		{
			num += (double)span[j];
			num2 += (double)span2[j];
		}
		num /= 32.0;
		num2 /= 32.0;
		double num3 = 0.0;
		double num4 = 0.0;
		double num5 = 0.0;
		for (int k = 0; k < 32; k++)
		{
			double num6 = (double)span[k] - num;
			double num7 = (double)span2[k] - num2;
			num3 += num6 * num7;
			num4 += num6 * num6;
			num5 += num7 * num7;
		}
		if (num4 <= 0.0 || num5 <= 0.0)
		{
			return 1.0;
		}
		return num3 / Math.Sqrt(num4 * num5);
	}

	private static double MeanAbsDiff(byte[] a, byte[] b)
	{
		if (a.Length != b.Length)
		{
			return double.MaxValue;
		}
		long num = 0L;
		for (int i = 0; i < a.Length; i++)
		{
			num += Math.Abs(a[i] - b[i]);
		}
		if (a.Length == 0)
		{
			return 0.0;
		}
		return (double)num / (double)a.Length;
	}
}
