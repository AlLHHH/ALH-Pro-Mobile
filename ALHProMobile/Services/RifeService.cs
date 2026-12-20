using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class RifeService
{
	private static NcnnNet? _ncnn;

	private static readonly object _ncnnLock = new object();

	private static volatile bool _ncnnBroken;

	private static int _padAlign = 32;

	private static volatile bool _forceCpu;

	private static NcnnNet? _ncnnCpu;

	private static int _inFlight;

	private static readonly List<NcnnNet> _retired = new List<NcnnNet>();

	private static bool _cfgCaptured;

	/// <summary>推理期间收到过 ResetSession:等最后一个使用者退出时再真正换网(与 UpscaleService 同一口径)。</summary>
	private static bool _pendingReset;

	private static int _cfgQuality;

	private static bool _cfgSkipSimilar;

	private static double _cfgThreshold;

	private static long _statSame;

	private static long _statSimilar;

	private static long _statRan;

	private static int _cfgLogged;

	[ThreadStatic]
	private static float[]? _padA;

	[ThreadStatic]
	private static float[]? _padB;

	private const int SimilarScale = 64;

	private static int QualityWanted
	{
		get
		{
			if (!_cfgCaptured)
			{
				return AppSettings.InterpQuality;
			}
			return _cfgQuality;
		}
	}

	private static bool SkipSimilarWanted
	{
		get
		{
			if (!_cfgCaptured)
			{
				return AppSettings.InterpSkipSimilar;
			}
			return _cfgSkipSimilar;
		}
	}

	private static double ThresholdWanted
	{
		get
		{
			if (!_cfgCaptured)
			{
				return AppSettings.InterpSimilarThreshold;
			}
			return _cfgThreshold;
		}
	}

	public static void ResetSession()
	{
		lock (_ncnnLock)
		{
			if (Volatile.Read(in _inFlight) != 0)
			{
				// 还有补帧推理在跑(视频作业的某一对帧 / 其它调用方):这里只登记,等最后一个使用者退出时再换网。
				// 绝不把正在推理的 net 挪走更不在这里释放它 —— 那是 native 层 use-after-free(直接 SIGSEGV)。
				_pendingReset = true;
				return;
			}
			DropNetsLocked();
		}
		FlushRetired();
	}

	/// <summary>调用方必须已持有 _ncnnLock,且确认没有任何推理在使用这些网。</summary>
	private static void DropNetsLocked()
	{
		if (_ncnn != null)
		{
			_retired.Add(_ncnn);
			_ncnn = null;
		}
		if (_ncnnCpu != null)
		{
			_retired.Add(_ncnnCpu);
			_ncnnCpu = null;
		}
		_ncnnBroken = false;
		_padAlign = 32;
		_forceCpu = false;
		_cfgCaptured = false;
	}

	/// <summary>是否还有补帧推理在使用常驻网络。作业收尾据此判断能否安全释放(不误杀并行使用者)。</summary>
	public static bool AnyInFlight => Volatile.Read(in _inFlight) != 0;

	/// <summary>
	/// 本进程里补帧是否已因 GPU 异常降级到 CPU 或判不可用。只作内存状态，ResetSession 会清零；
	/// 作业收尾据此放弃“保留网络复用”，让下一作业有机会重新探测/恢复 GPU。
	/// </summary>
	public static bool IsBackendDegraded
	{
		get
		{
			lock (_ncnnLock)
			{
				return _forceCpu || _ncnnBroken;
			}
		}
	}

	private static void EnterInfer()
	{
		Interlocked.Increment(ref _inFlight);
	}

	private static void LeaveInfer()
	{
		if (Interlocked.Decrement(ref _inFlight) != 0)
		{
			return;
		}
		lock (_ncnnLock)
		{
			if (_pendingReset && Volatile.Read(in _inFlight) == 0)
			{
				_pendingReset = false;
				DropNetsLocked();
			}
		}
		FlushRetired();
	}

	private static void FlushRetired()
	{
		if (Volatile.Read(in _inFlight) != 0)
		{
			return;
		}
		NcnnNet[] array;
		lock (_ncnnLock)
		{
			if (_retired.Count == 0)
			{
				return;
			}
			array = _retired.ToArray();
			_retired.Clear();
		}
		NcnnNet[] array2 = array;
		foreach (NcnnNet ncnnNet in array2)
		{
			try
			{
				ncnnNet.Dispose();
			}
			catch
			{
			}
		}
		AppDebug.LogD($"释放退役 RIFE 网 {array.Length} 张");
	}

	public static async Task InterpAsync(SKBitmap img0, SKBitmap img1, float time, string outputPng, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken))
	{
		bool jpeg = outputPng.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
		await Task.Run(delegate
		{
			ct.ThrowIfCancellationRequested();
			progress?.Report((5, "补帧 1/1"));
			EnterInfer();
			try
			{
				RunCoreNcnn(GetNcnn(), img0, img1, time, outputPng, jpeg, QualityWanted);
			}
			finally
			{
				LeaveInfer();
			}
		}, ct);
	}

	private static NcnnNet GetCpuNcnn()
	{
		lock (_ncnnLock)
		{
			if (_ncnnCpu != null)
			{
				return _ncnnCpu;
			}
			bool num = AppSettings.InterpModel == 1;
			string assetName = (num ? "models/video/rife46.param" : "models/video/rife413_flownet.param");
			string assetName2 = (num ? "models/video/rife46.bin" : "models/video/rife413_flownet.bin");
			string result = MobileModels.EnsureAsync(assetName).GetAwaiter().GetResult();
			string result2 = MobileModels.EnsureAsync(assetName2).GetAwaiter().GetResult();
			NcnnNet ncnnNet = NcnnNet.Create(result, result2, RifeThreads(), wantVulkan: false, registerRifeWarp: true);
			AppDebug.Log("补帧运行在:CPU(本趟由 GPU 降级)");
			AppDebug.LogD("补帧模型(ncnn RIFE,走 CPU 降级): " + ncnnNet.Note);
			return _ncnnCpu = ncnnNet;
		}
	}

	private static NcnnNet GetNcnn()
	{
		lock (_ncnnLock)
		{
			if (_ncnn != null)
			{
				return _ncnn;
			}
			bool num = AppSettings.InterpModel == 1;
			string assetName = (num ? "models/video/rife46.param" : "models/video/rife413_flownet.param");
			string assetName2 = (num ? "models/video/rife46.bin" : "models/video/rife413_flownet.bin");
			string param = MobileModels.EnsureAsync(assetName).GetAwaiter().GetResult();
			string bin = MobileModels.EnsureAsync(assetName2).GetAwaiter().GetResult();
			AppDebug.LogModelFiles(num ? "补帧 RIFE 4.6(高质量)" : "补帧 RIFE 4.13(ncnn)", param, bin);
			bool verified2;
			if (!AppSettings.GpuAccelerate)
			{
				return _ncnn = Build(wantVulkan: false, gpuFp16: true, out verified2);
			}
			string text = null;
			bool[] array = new bool[2] { true, false };
			foreach (bool flag in array)
			{
				try
				{
					bool verified3;
					NcnnNet ncnnNet = Build(wantVulkan: true, flag, out verified3);
					if (!verified3 && flag)
					{
						AppDebug.Log("⚠ 补帧:半精度这档没法验证(CPU 参考帧不可用),不冒险用,改试关半精度");
						try
						{
							ncnnNet.Dispose();
						}
						catch
						{
						}
						continue;
					}
					if (!verified3)
					{
						AppDebug.Log("⚠ 补帧:全精度这档也没法对拍,按最保守的全精度档继续(逐帧仍做数值体检)");
					}
					return _ncnn = ncnnNet;
				}
				catch (Exception ex)
				{
					text = ex.Message.Split('\n')[0];
					AppDebug.LogD($"补帧 GPU(fp16={(flag ? "开" : "关")}) 没过({ex.GetType().Name}: {text})");
					if (flag)
					{
						AppDebug.Log("⚠ 补帧:半精度这一档没过,改试关半精度");
					}
				}
			}
			throw new InvalidOperationException("补帧用不了:GPU 半精度与全精度两档都没过(" + text + ")。「日志 → 详情」的「最近错误」里有逐档原因。");
			NcnnNet Build(bool wantVulkan, bool gpuFp16, out bool verified)
			{
				NcnnNet ncnnNet2 = null;
				verified = !wantVulkan;
				try
				{
					ncnnNet2 = NcnnNet.Create(param, bin, RifeThreads(), wantVulkan, registerRifeWarp: true, gpuFp16);
					ProbeInterp(ncnnNet2);
					if (wantVulkan)
					{
						verified = QualifyGpu(ncnnNet2, param, bin, gpuFp16);
					}
					string text2 = ((!wantVulkan) ? "CPU" : (gpuFp16 ? "GPU(半精度)" : "GPU(关半精度)"));
					AppDebug.Log("补帧运行在:" + text2);
					AppDebug.LogD("补帧模型(ncnn RIFE 4.13,走 " + text2 + "): " + ncnnNet2.Note);
					return ncnnNet2;
				}
				catch
				{
					try
					{
						ncnnNet2?.Dispose();
					}
					catch
					{
					}
					throw;
				}
			}
		}
	}

	private static bool QualifyGpu(NcnnNet gpuNet, string param, string bin, bool fp16)
	{
		float[] input = GpuQualify.MakeInput(320, 320);
		NcnnNet ncnnNet = null;
		try
		{
			ncnnNet = NcnnNet.Create(param, bin, RifeThreads(), wantVulkan: false, registerRifeWarp: true);
			float[] array = Run(ncnnNet);
			float[] array2 = Run(gpuNet);
			string text = GpuQualify.Inspect(array);
			if (text != null)
			{
				AppDebug.LogD($"补帧:CPU 参考帧本身不合格({text}),本趟跳过像素对拍 — {320}×{320} 探针");
				AppDebug.Log("⚠ 补帧:CPU 参考帧自己就出无效数值(" + text + "),这一档无法对拍");
				return false;
			}
			string text2 = GpuQualify.Inspect(array2);
			if (text2 != null)
			{
				throw new InvalidOperationException("GPU 补帧探针输出不合格:" + text2);
			}
			if (!GpuQualify.Compare(array, array2, fp16, out string detail))
			{
				throw new InvalidOperationException("GPU 补帧与 CPU 对不上:" + detail);
			}
			AppDebug.LogD($"补帧判定通过:{detail}({320}×{320} 探针) — {gpuNet.Note}");
			return true;
		}
		catch (InvalidOperationException)
		{
			throw;
		}
		catch (Exception ex2)
		{
			AppDebug.LogD($"补帧:{320}×{320} 探针跑不起来({ex2.GetType().Name}: {ex2.Message.Split('\n')[0]}),这一档无法对拍");
			return false;
		}
		finally
		{
			try
			{
				ncnnNet?.Dispose();
			}
			catch
			{
			}
		}
		float[] Run(NcnnNet n)
		{
			int outW;
			int outH;
			int outC;
			return n.RunMulti(new string[3] { "in0", "in1", "in2" }, new float[3][]
			{
				input,
				input,
				new float[1] { 0.5f }
			}, new int[3] { 320, 320, 1 }, new int[3] { 320, 320, 1 }, new int[3] { 3, 3, 1 }, out outW, out outH, out outC);
		}
	}

	private static void ProbeInterp(NcnnNet net)
	{
		float[] array = new float[3072];
		int outW;
		int outH;
		int outC;
		float[] array2 = net.RunMulti(new string[3] { "in0", "in1", "in2" }, new float[3][]
		{
			array,
			array,
			new float[1] { 0.5f }
		}, new int[3] { 32, 32, 1 }, new int[3] { 32, 32, 1 }, new int[3] { 3, 3, 1 }, out outW, out outH, out outC);
		if (outC != 3 || outW != 32 || outH != 32 || array2.Length != outW * outH * outC)
		{
			throw new InvalidOperationException($"探测输出形状不对:{outW}×{outH}×{outC},长度 {array2.Length}");
		}
	}

	private static int RifeThreads()
	{
		return DeviceCapabilities.RifeThreads;
	}

	public static void InterpPair(string leftPath, string rightPath, float time, string outPath)
	{
		using SKBitmap left = FrameTools.Decode(leftPath);
		using SKBitmap right = FrameTools.Decode(rightPath);
		InterpPair(left, right, time, outPath);
	}

	public static void InterpPair(SKBitmap left, SKBitmap right, float time, string outPath)
	{
		EnterInfer();
		try
		{
			InterpCoreBits(left, right, time, outPath, jpeg: true);
		}
		finally
		{
			LeaveInfer();
		}
	}

	public static string ConfigSummary()
	{
		try
		{
			int qualityWanted = QualityWanted;
			return $"模型 {((AppSettings.InterpModel == 1) ? "RIFE 4.6 高质量" : "RIFE 4.13 均衡")} · 质量档 {((qualityWanted == 1) ? "快速(半分辨率)" : "标准(全分辨率)")} · 近似跳过 {(SkipSimilarWanted ? $"开(阈值 {ThresholdWanted:0.##}/255)" : "关")} · 线程 {RifeThreads()}({DeviceCapabilities.RifeThreadsNote})";
		}
		catch
		{
			return "质量档 未知";
		}
	}

	public static void BeginRun()
	{
		ResetStats();
		try
		{
			_cfgQuality = AppSettings.InterpQuality;
			_cfgSkipSimilar = AppSettings.InterpSkipSimilar;
			_cfgThreshold = AppSettings.InterpSimilarThreshold;
			_cfgCaptured = true;
		}
		catch
		{
			_cfgCaptured = false;
		}
	}

	public static (long same, long similar, long ran) StatsSnapshot()
	{
		return (same: Interlocked.Read(ref _statSame), similar: Interlocked.Read(ref _statSimilar), ran: Interlocked.Read(ref _statRan));
	}

	public static void ResetStats()
	{
		Interlocked.Exchange(ref _statSame, 0L);
		Interlocked.Exchange(ref _statSimilar, 0L);
		Interlocked.Exchange(ref _statRan, 0L);
		Interlocked.Exchange(ref _cfgLogged, 0);
	}

	private static void LogConfigOnce(int w, int h)
	{
		if (Interlocked.Exchange(ref _cfgLogged, 1) == 1)
		{
			return;
		}
		try
		{
			int qualityWanted = QualityWanted;
			int num = ((qualityWanted == 1) ? HalfDim(w) : w);
			int num2 = ((qualityWanted == 1) ? HalfDim(h) : h);
			AppDebug.LogD($"补帧配置: 质量档={((qualityWanted == 1) ? "快速(半分辨率)" : "标准(全分辨率)")} · RIFE 输入 {num}×{num2}(源 {w}×{h},补边后 {(num + _padAlign - 1) / _padAlign * _padAlign}×{(num2 + _padAlign - 1) / _padAlign * _padAlign}) · 近似跳过={(SkipSimilarWanted ? $"开(阈值 {ThresholdWanted:0.##}/255)" : "关")} · 后端={(AppSettings.GpuAccelerate ? "ncnn GPU" : "ncnn CPU")} · 线程 {RifeThreads()}");
		}
		catch
		{
		}
	}

	private static SKBitmap? RunCoreNcnn(NcnnNet net, SKBitmap img0, SKBitmap img1, float time, string? outputPath, bool jpeg, int quality)
	{
		if (time <= 0.0001f)
		{
			if (outputPath == null)
			{
				return img0.Copy();
			}
			if (jpeg)
			{
				FrameTools.SaveJpeg(img0, outputPath);
			}
			else
			{
				FrameTools.SavePng(img0, outputPath);
			}
			return null;
		}
		if (time >= 0.9999f)
		{
			if (outputPath == null)
			{
				return img1.Copy();
			}
			if (jpeg)
			{
				FrameTools.SaveJpeg(img1, outputPath);
			}
			else
			{
				FrameTools.SavePng(img1, outputPath);
			}
			return null;
		}
		int width = img0.Width;
		int height = img0.Height;
		SKBitmap sKBitmap = null;
		SKBitmap sKBitmap2 = null;
		try
		{
			if (quality == 1)
			{
				sKBitmap = HalfSize(img0);
				sKBitmap2 = HalfSize(img1);
				img0 = sKBitmap;
				img1 = sKBitmap2;
			}
			int w = img0.Width;
			int h = img0.Height;
			int padAlign = _padAlign;
			int ow3;
			int oh3;
			int oc3;
			float[] array = Infer(padAlign, out ow3, out oh3, out oc3);
			if (oc3 != 3)
			{
				throw new InvalidOperationException($"ncnn 补帧输出通道数异常: {oc3}");
			}
			string text = GpuQualify.Inspect(array);
			if (text != null && padAlign < 64 && text.Contains("无效数值"))
			{
				AppDebug.LogD($"补帧:{padAlign} 对齐时整幅无效({text}),按 64 对齐重试一次");
				array = Infer(64, out ow3, out oh3, out oc3);
				if (oc3 != 3)
				{
					throw new InvalidOperationException($"ncnn 补帧输出通道数异常: {oc3}");
				}
				text = GpuQualify.Inspect(array);
				if (text == null)
				{
					_padAlign = 64;
					AppDebug.Log($"补帧:本趟改按 64 对齐({w}×{h} 在 32 对齐下出无效数值,64 对齐正常)");
				}
			}
			if (text != null)
			{
				throw new InvalidOperationException("补帧输出不合格:" + text);
			}
			using (SKBitmap sKBitmap3 = FrameFromPadded(array, ow3, oh3, w, h))
			{
				if (w == width && h == height)
				{
					if (outputPath == null)
					{
						return sKBitmap3.Copy();
					}
					if (jpeg)
					{
						FrameTools.SaveJpeg(sKBitmap3, outputPath);
					}
					else
					{
						FrameTools.SavePng(sKBitmap3, outputPath);
					}
				}
				else
				{
					using SKBitmap sKBitmap4 = ScaleTo(sKBitmap3, width, height);
					if (outputPath == null)
					{
						return sKBitmap4.Copy();
					}
					if (jpeg)
					{
						FrameTools.SaveJpeg(sKBitmap4, outputPath);
					}
					else
					{
						FrameTools.SavePng(sKBitmap4, outputPath);
					}
				}
			}
			float[] Infer(int align, out int ow2, out int oh2, out int oc2)
			{
				int num = (w + align - 1) / align * align;
				int num2 = (h + align - 1) / align * align;
				float[] array2 = ToPadded(img0, w, h, num, num2, ref _padA);
				float[] array3 = ToPadded(img1, w, h, num, num2, ref _padB);
				float[] array4 = new float[1] { time };
				return net.RunMulti(new string[3] { "in0", "in1", "in2" }, new float[3][] { array2, array3, array4 }, new int[3] { num, num, 1 }, new int[3] { num2, num2, 1 }, new int[3] { 3, 3, 1 }, out ow2, out oh2, out oc2);
			}
		}
		finally
		{
			sKBitmap?.Dispose();
			sKBitmap2?.Dispose();
		}
		return null;
	}

	public static SKBitmap? InterpBitmap(SKBitmap img0, SKBitmap img1, float time)
	{
		EnterInfer();
		try
		{
			return InterpCoreBits(img0, img1, time, null, jpeg: true);
		}
		finally
		{
			LeaveInfer();
		}
	}

	private unsafe static float[] ToPadded(SKBitmap bmp, int w, int h, int wp, int hp, ref float[]? scratch)
	{
		SKBitmap sKBitmap = null;
		nint pixels;
		int rowBytes;
		bool flag;
		// 解码出来的帧通常已经是 BGRA/RGBA 且不透明。以前无条件再建一张 BGRA 位图并整帧复制,
		// 补帧每一对帧白拷两次(1080p 约 16MB)。行宽/通道方向对得上就直接读原图。
		if ((bmp.ColorType == SKColorType.Bgra8888 || bmp.ColorType == SKColorType.Rgba8888) && bmp.AlphaType == SKAlphaType.Opaque && bmp.Info.RowBytes == w * 4)
		{
			PerfCounters.RifeCopySkipped();
			pixels = bmp.GetPixels();
			rowBytes = bmp.Info.RowBytes;
			flag = bmp.ColorType == SKColorType.Rgba8888;
		}
		else
		{
			sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
			bmp.CopyTo(sKBitmap, SKColorType.Bgra8888);
			pixels = sKBitmap.GetPixels();
			rowBytes = sKBitmap.Info.RowBytes;
			flag = false;
		}
		try
		{
			int num = 3 * wp * hp;
			float[] array = scratch;
			if (array == null || array.Length != num)
			{
				array = (scratch = new float[num]);
			}
			long plane = (long)hp * (long)wp;
			int bands = Math.Min(Math.Max(1, Environment.ProcessorCount), hp);
			GCHandle gCHandle = GCHandle.Alloc(array, GCHandleType.Pinned);
			try
			{
				byte* sp = (byte*)pixels;
				float* dp = (float*)((IntPtr)gCHandle.AddrOfPinnedObject()).ToPointer();
				int num2 = (flag ? 0 : 2);
				int num3 = (flag ? 2 : 0);
				Parallel.For(0, bands, delegate(int band)
				{
					int num4 = (int)((long)hp * (long)band / bands);
					int num5 = (int)((long)hp * (long)(band + 1) / bands);
					for (int i = num4; i < num5; i++)
					{
						int num6 = ((i < h) ? i : (h - 1));
						byte* ptr = sp + (long)num6 * (long)rowBytes;
						float* ptr2 = dp + (long)i * (long)wp;
						float* ptr3 = ptr2 + plane;
						float* ptr4 = ptr3 + plane;
						for (int j = 0; j < w; j++)
						{
							byte* ptr5 = ptr + (long)j * 4L;
							ptr2[j] = (float)(int)ptr5[num2] / 255f;
							ptr3[j] = (float)(int)ptr5[1] / 255f;
							ptr4[j] = (float)(int)ptr5[num3] / 255f;
						}
						float num7 = ptr2[w - 1];
						float num8 = ptr3[w - 1];
						float num9 = ptr4[w - 1];
						for (int k = w; k < wp; k++)
						{
							ptr2[k] = num7;
							ptr3[k] = num8;
							ptr4[k] = num9;
						}
					}
				});
			}
			finally
			{
				gCHandle.Free();
			}
			return array;
		}
		finally
		{
			sKBitmap?.Dispose();
		}
	}

	private unsafe static SKBitmap FrameFromPadded(float[] outp, int ow, int oh, int w, int h)
	{
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		long plane = (long)oh * (long)ow;
		int n = Math.Min(w, ow);
		nint pixels = sKBitmap.GetPixels();
		int bands = Math.Min(Math.Max(1, Environment.ProcessorCount), h);
		GCHandle gCHandle = GCHandle.Alloc(outp, GCHandleType.Pinned);
		try
		{
			byte* p0 = (byte*)pixels;
			float* s = (float*)((IntPtr)gCHandle.AddrOfPinnedObject()).ToPointer();
			Parallel.For(0, bands, delegate(int band)
			{
				int num = (int)((long)h * (long)band / bands);
				int num2 = (int)((long)h * (long)(band + 1) / bands);
				for (int i = num; i < num2; i++)
				{
					float* ptr = s + (long)i * (long)ow;
					byte* ptr2 = p0 + (long)i * (long)w * 4;
					for (int j = 0; j < n; j++)
					{
						byte* num3 = ptr2 + (long)j * 4L;
						*num3 = (byte)Math.Clamp((int)Math.Round(ptr[2 * plane + j] * 255f), 0, 255);
						num3[1] = (byte)Math.Clamp((int)Math.Round(ptr[plane + j] * 255f), 0, 255);
						num3[2] = (byte)Math.Clamp((int)Math.Round(ptr[j] * 255f), 0, 255);
						num3[3] = byte.MaxValue;
					}
					for (int k = n; k < w; k++)
					{
						byte* ptr3 = ptr2 + (long)k * 4L;
						*ptr3 = (ptr3[1] = (ptr3[2] = 0));
						ptr3[3] = byte.MaxValue;
					}
				}
			});
			return sKBitmap;
		}
		finally
		{
			gCHandle.Free();
		}
	}
	private static SKBitmap? InterpCoreBits(SKBitmap img0, SKBitmap img1, float time, string? outputPath, bool jpeg)
	{
		NativeProbe.RequireNcnn();
		int qualityWanted = QualityWanted;
		bool skipSimilarWanted = SkipSimilarWanted;
		double thresholdWanted = ThresholdWanted;
		double? num = (skipSimilarWanted ? SmallGrayDiff(img0, img1) : ((double?)null));
		if (num.HasValue && num.Value <= thresholdWanted)
		{
			LogConfigOnce(img0.Width, img0.Height);
			if (num.Value <= 0.0001)
			{
				Interlocked.Increment(ref _statSame);
			}
			else
			{
				Interlocked.Increment(ref _statSimilar);
			}
			if (outputPath == null)
			{
				return img0.Copy();
			}
			if (jpeg)
			{
				FrameTools.SaveJpeg(img0, outputPath);
			}
			else
			{
				FrameTools.SavePng(img0, outputPath);
			}
			return null;
		}
		if (!num.HasValue && SamePixels(img0, img1))
		{
			LogConfigOnce(img0.Width, img0.Height);
			Interlocked.Increment(ref _statSame);
			if (outputPath == null)
			{
				return img0.Copy();
			}
			if (jpeg)
			{
				FrameTools.SaveJpeg(img0, outputPath);
			}
			else
			{
				FrameTools.SavePng(img0, outputPath);
			}
			return null;
		}
		LogConfigOnce(img0.Width, img0.Height);
		if (_ncnnBroken)
		{
			throw new InvalidOperationException("补帧不可用:ncnn 这条路此前已判失败(见上方日志)。重启应用或切换「GPU 加速」可重试。");
		}
		try
		{
			SKBitmap? result = RunCoreNcnn(_forceCpu ? GetCpuNcnn() : GetNcnn(), img0, img1, time, outputPath, jpeg, qualityWanted);
			Interlocked.Increment(ref _statRan);
			return result;
		}
		catch (Exception ex) when (IsOneShotFailure(ex))
		{
			AppDebug.Log($"⚠ 这一对帧写不出来({ex.GetType().Name}: {ex.Message.Split('\n')[0]}),不影响后端选择");
			throw;
		}
		catch (Exception ex2)
		{
			if (!_forceCpu && AppSettings.GpuAccelerate && ex2 is InvalidOperationException)
			{
				_forceCpu = true;
				AppDebug.Log("⚠ 补帧:GPU 这一帧算出无效数值,本趟改用 CPU 补帧(慢一些,但画面是真的插出来的)");
				try
				{
					SKBitmap? result2 = RunCoreNcnn(GetCpuNcnn(), img0, img1, time, outputPath, jpeg, qualityWanted);
					Interlocked.Increment(ref _statRan);
					return result2;
				}
				catch (Exception ex3)
				{
					ex2 = ex3;
				}
			}
			_ncnnBroken = true;
			throw new InvalidOperationException("补帧失败(" + ex2.GetType().Name + "): " + ex2.Message.Split('\n')[0], ex2);
		}
	}

	private static bool IsOneShotFailure(Exception ex)
	{
		if (ex is IOException || ex is UnauthorizedAccessException || ex is OutOfMemoryException || ex is ArgumentException)
		{
			return true;
		}
		return false;
	}

	private static int HalfDim(int v)
	{
		return Math.Max(32, (v / 2) & -2);
	}

	private static SKBitmap ScaleTo(SKBitmap src, int w, int h)
	{
		SKImageInfo sKImageInfo = new SKImageInfo(Math.Max(1, w), Math.Max(1, h), src.ColorType, src.AlphaType);
		return src.Resize(sKImageInfo, SKFilterQuality.Medium) ?? throw new InvalidOperationException($"帧缩放失败: {src.Width}×{src.Height} → {w}×{h}");
	}

	private static SKBitmap HalfSize(SKBitmap src)
	{
		return ScaleTo(src, HalfDim(src.Width), HalfDim(src.Height));
	}

	private static double? SmallGrayDiff(SKBitmap a, SKBitmap b)
	{
		try
		{
			if (a.Width != b.Width || a.Height != b.Height)
			{
				return null;
			}
			if (a.ColorType != b.ColorType || a.AlphaType != b.AlphaType)
			{
				return null;
			}
			int bytesPerPixel = a.Info.BytesPerPixel;
			int rowBytes = a.RowBytes;
			if (bytesPerPixel < 3 || rowBytes != b.RowBytes)
			{
				return null;
			}
			ReadOnlySpan<byte> pixelSpan = a.GetPixelSpan();
			ReadOnlySpan<byte> pixelSpan2 = b.GetPixelSpan();
			int width = a.Width;
			int height = a.Height;
			if (pixelSpan.Length < (long)rowBytes * (long)height || pixelSpan2.Length < (long)rowBytes * (long)height)
			{
				return null;
			}
			int num = Math.Max(1, width / 64);
			int num2 = Math.Max(1, height / 64);
			long num3 = 0L;
			int num4 = 0;
			for (int i = 0; i < 64; i++)
			{
				int num5 = i * num2;
				if (num5 >= height)
				{
					break;
				}
				int num6 = num5 * rowBytes;
				for (int j = 0; j < 64; j++)
				{
					int num7 = j * num;
					if (num7 >= width)
					{
						break;
					}
					int num8 = num6 + num7 * bytesPerPixel;
					int num9 = pixelSpan[num8] * 77 + pixelSpan[num8 + 1] * 151 + pixelSpan[num8 + 2] * 28 >> 8;
					int num10 = pixelSpan2[num8] * 77 + pixelSpan2[num8 + 1] * 151 + pixelSpan2[num8 + 2] * 28 >> 8;
					num3 += Math.Abs(num9 - num10);
					num4++;
				}
			}
			return (num4 == 0) ? ((double?)null) : new double?((double)num3 / (double)num4);
		}
		catch
		{
			return null;
		}
	}

	private static bool SamePixels(SKBitmap a, SKBitmap b)
	{
		try
		{
			if (a.Width != b.Width || a.Height != b.Height || a.ColorType != b.ColorType)
			{
				return false;
			}
			ReadOnlySpan<byte> pixelSpan = a.GetPixelSpan();
			ReadOnlySpan<byte> pixelSpan2 = b.GetPixelSpan();
			if (pixelSpan.Length == 0 || pixelSpan.Length != pixelSpan2.Length)
			{
				return false;
			}
			return pixelSpan.SequenceEqual(pixelSpan2);
		}
		catch
		{
			return false;
		}
	}
}
