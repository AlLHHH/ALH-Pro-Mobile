using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class RifeService
{
	private static NcnnNet? _ncnn;

	private static readonly object _ncnnLock = new object();

	private static volatile bool _ncnnBroken;
	private static bool _deferredVulkan;

	private static int _padAlign = 32;

	private static volatile bool _forceCpu;

	private static NcnnNet? _ncnnCpu;

	private static int _inFlight;

	private static readonly List<NcnnNet> _retired = new List<NcnnNet>();

	private static bool _cfgCaptured;

	/// <summary>推理期间收到过 ResetSession:等最后一个使用者退出时再真正换网(与 UpscaleService 同一口径)。</summary>
	private static bool _pendingReset;

	private static int _cfgQuality;

	private static int _cfgModel;

	private static bool _cfgHalfResFlow;

	private static bool _cfgAutoFlow;
	private static int _cfgThreads;
	private static int _cfgProbeSide;
	private static int _cfgWidth, _cfgHeight, _cfgGear;
	private static InferenceBackendMode _cfgBackend;
	private static readonly InferenceHistory History = new(() =>
		Path.Combine(FileSystem.AppDataDirectory, "rife_runtime_v1.txt"));
	private static InferenceTrial? _trial;
	private static InferenceCosts _costs;
	private static InferenceDevice _preferred;
	private static string _timingKey = "";
	private static long _inputHits, _advancedInputs;
	internal static long AdvancedInputs => Interlocked.Read(ref _advancedInputs);
	private static RifeInputStamp _prepared;
	internal static long ReusedInputs => Interlocked.Read(ref _inputHits);

	private static long _statSame;

	private static long _statRan;

	private static int _cfgLogged;

	private static readonly object PairLock = new();

	private static RifeBackend _backend;

	private static float[]? _output;

	private static float[]? _padA;

	private static float[]? _padB;

	private static float[]? _padT;

	// 后端/缓存诊断（ConfigSummary、日志、作业摘要用）
	private static string _backendModeText = "";

	private static string _backendChoiceText = "";

	private static string _activeCacheKey = "";

	private static bool _cacheHit;

	private static double _probeCpuMs;

	private static double _probeGpuMs;

	private const int ProbeSide = 320;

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

	// 选了 rife.cpp 时，ncnn 路径只在它不可用时接手，用均衡模型。
	private static int ModelWanted => (_cfgCaptured ? _cfgModel : AppSettings.InterpModel) == RifeModels.QualityIndex
		? RifeModels.QualityIndex : RifeModels.BalancedIndex;

	private static RifeCppEngine? _rifeCpp;
	private static bool _rifeCppBroken;

	private static bool RifeCppWanted => !_rifeCppBroken && RifeCppEngine.Supported &&
		(_cfgCaptured ? _cfgModel : AppSettings.InterpModel) == RifeModels.RifeCppIndex &&
		AppSettings.InferenceBackend != InferenceBackendMode.Cpu;

	private static bool HalfResFlowRequested => _cfgCaptured ? _cfgHalfResFlow : AppSettings.RifeHalfResFlow;

	internal static (int W, int H, long Budget) PlanForRun(int w, int h)
		=> _cfgCaptured && _cfgAutoFlow ? RifePolicy.DetailPlan(w, h, QualityWanted)
			: RifePolicy.Plan(w, h, QualityWanted, CurrentSpec.HalfResFlow);

	private static string QualityLabel(int quality, bool half) => _cfgAutoFlow
		? quality == 1 ? "快速（保留画面细节）" : "标准（保留画面细节）"
		: half ? "光流模式" : quality == 1 ? "快速（整帧缩小）" : "标准（大图自动缩放）";

	private static RifeModelSpec CurrentSpec => _cfgCaptured && _cfgAutoFlow
		? RifeModels.ByIndex(ModelWanted).WithHalfResFlow(true)
		: RifeModels.Resolve(ModelWanted, HalfResFlowRequested);

	public static int ClearBackendCache()
	{
		int removed = History.Clear();
		try
		{
			string path = BackendCachePath();
			if (File.Exists(path))
			{
				File.Delete(path);
				removed++;
			}
		}
		catch
		{
		}
		ResetSession();
		AppDebug.Log($"已重置补帧推理测速缓存（删除 {removed} 个文件）");
		return removed;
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
		_rifeCpp?.Dispose();
		_rifeCpp = null;
		_rifeCppBroken = false;
		_ncnnBroken = false;
		_deferredVulkan = false;
		_padAlign = 32;
		_forceCpu = false;
		_output = _padA = _padB = _padT = null;
		_prepared = default;
		_cfgThreads = _cfgProbeSide = 0;
		_cfgWidth = _cfgHeight = _cfgGear = 0;
		_trial = null;
		_timingKey = "";
		_cfgCaptured = false;
		_cfgHalfResFlow = false;
		_cfgAutoFlow = false;
		_backend = RifeBackend.Cpu;
		_backendModeText = "";
		_backendChoiceText = "";
		_activeCacheKey = "";
		_cacheHit = false;
		_probeCpuMs = 0.0;
		_probeGpuMs = 0.0;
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

	public static bool IsVulkanActive
	{
		get
		{
			lock (_ncnnLock)
			{
				return _rifeCpp != null || (_ncnn != null && !_forceCpu && !_ncnnBroken && _ncnn.VulkanActive);
			}
		}
	}

	internal static bool PrewarmForDualStage(CancellationToken ct)
	{
		if (RifeCppWanted) return true;
		EnterInfer();
		try
		{
			var net = _forceCpu ? GetCpuNcnn(ct) : GetNcnn(ct);
			return net.VulkanActive;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			AppDebug.LogD($"RIFE 双阶段预热跳过({ex.GetType().Name})");
			return false;
		}
		finally
		{
			LeaveInfer();
		}
	}

	private static void EnterInfer()
	{
		Monitor.Enter(PairLock);
		Interlocked.Increment(ref _inFlight);
	}

	private static void LeaveInfer()
	{
		try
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
		finally { Monitor.Exit(PairLock); }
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
		AppDebug.LogD($"[资源] 释放 RIFE 网络 {array.Length} 个");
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
				InterpCoreBits(img0, img1, time, outputPng, jpeg);
			}
			finally
			{
				LeaveInfer();
			}
		}, ct);
	}

	private static NcnnNet GetCpuNcnn(CancellationToken ct)
	{
		lock (_ncnnLock)
		{
			if (_ncnnCpu != null)
			{
				return _ncnnCpu;
			}
			RifeModelSpec spec = CurrentSpec;
			string param = MobileModels.EnsureAsync(spec.ParamAsset).GetAwaiter().GetResult();
			string bin = MobileModels.EnsureAsync(spec.BinAsset).GetAwaiter().GetResult();
			NcnnNet ncnnNet = CreateNet(spec, param, bin, ct, wantVulkan: false, gpuFp16: true);
			_ncnnCpu = ncnnNet;
			_backend = RifeBackend.Cpu;
			AppDebug.Log("[补帧] GPU 回退至 CPU");
			AppDebug.LogD("补帧模型(ncnn " + spec.Label + ", CPU 回退): " + ncnnNet.Note);
			return _ncnnCpu;
		}
	}

	private static NcnnNet CreateNet(RifeModelSpec spec, string param, string bin, CancellationToken ct, bool wantVulkan, bool gpuFp16)
	{
		ct.ThrowIfCancellationRequested();
		// An fp32 retry must not inherit a pipeline compiled for the rejected fp16 path.
		NcnnNet ncnnNet = NcnnNet.Create(param, bin, RifeThreads(), wantVulkan, registerRifeWarp: true, gpuFp16, timestepPlane: spec.TimestepPlane, useSharedPipelineCache: gpuFp16);
		try
		{
			if (wantVulkan && !ncnnNet.VulkanActive)
			{
				throw new InvalidOperationException("Vulkan 不可用");
			}
			ProbeInterp(ncnnNet, ct, spec.HalfResFlow);
			return ncnnNet;
		}
		catch
		{
			try
			{
				ncnnNet.Dispose();
			}
			catch
			{
			}
			throw;
		}
	}

	private static bool PickForClip(string cacheKey, bool preferGpu, bool tested, bool fp16, int side)
	{
		if (!_cfgCaptured || _cfgBackend != InferenceBackendMode.Auto ||
			_cfgWidth <= 0 || _cfgHeight <= 0 || cacheKey.Length == 0) return preferGpu;
		_timingKey = $"{cacheKey}|tested={tested}/{fp16}";
		_preferred = preferGpu ? InferenceDevice.Gpu : InferenceDevice.Cpu;
		_costs = new InferenceCosts(BackendProbePolicy.MsPerMPix(_probeCpuMs, side),
			tested ? BackendProbePolicy.MsPerMPix(_probeGpuMs, side) : 0);
		_trial = BeginTiming(_cfgWidth, _cfgHeight, _cfgGear, _cfgQuality);
		if (_trial.Device != _preferred)
			AppDebug.Log($"[自动优选] RIFE {_cfgWidth}×{_cfgHeight}，按实帧耗时由 {_preferred} 调整为 {_trial.Device}");
		return _trial.Device == InferenceDevice.Gpu;
	}

	private static InferenceTrial BeginTiming(int w, int h, int gear, int quality) =>
		History.Begin(InferenceHistory.Key(_timingKey, w, h, gear, quality), _preferred, _costs);

	internal static void SaveTiming()
	{
		var trial = _trial;
		_trial = null;
		if (trial is { Count: > 0 } && History.Commit(trial))
			AppDebug.LogD($"[补帧实测] {trial.Device}，有效样本 {trial.Count}，近期中位 {trial.Median():0.#} ms/MPix");
	}

	private static NcnnNet GetNcnn(CancellationToken ct, bool fullOnly = false)
	{
		lock (_ncnnLock)
		{
			if (_ncnn != null)
			{
				return _ncnn;
			}
			RifeModelSpec spec = CurrentSpec;
			string param = MobileModels.EnsureAsync(spec.ParamAsset).GetAwaiter().GetResult();
			string bin = MobileModels.EnsureAsync(spec.BinAsset).GetAwaiter().GetResult();
			AppDebug.LogModelFiles(spec.Label + (spec.HalfResFlow ? "(半分辨率光流)" : ""), param, bin);

			InferenceBackendMode mode = _cfgCaptured ? _cfgBackend : AppSettings.InferenceBackend;
			if (mode == InferenceBackendMode.Npu)
			{
				AppDebug.Log("补帧由 GPU/CPU 自动优选（NPU 专用于超分）");
				mode = InferenceBackendMode.Auto;
			}
			_backendModeText = AppSettings.InferenceBackendName(mode);
			_trial = null;
			_timingKey = "";
			_backendChoiceText = "";
			_activeCacheKey = "";
			_cacheHit = false;
			_probeCpuMs = 0.0;
			_probeGpuMs = 0.0;

			if (mode == InferenceBackendMode.Cpu)
			{
				AppDebug.Log("补帧推理后端=CPU(手动选择，跳过 Vulkan 探测与驱动初始化)");
				NcnnNet cpuNet = CreateNet(spec, param, bin, ct, wantVulkan: false, gpuFp16: true);
				_backend = RifeBackend.Cpu;
				_backendChoiceText = "CPU(手动选择)";
				AppDebug.Log("[补帧后端] CPU(手动选择)");
				AppDebug.LogD("补帧模型(ncnn " + spec.Label + ", CPU): " + cpuNet.Note);
				return _ncnn = cpuNet;
			}

			int devCount = NcnnCpu.VulkanDeviceCount(ct);
			_deferredVulkan = devCount < 0;
			bool emulatorBlocked = NcnnCpu.IsEmulatorVulkanBlocked;
			if (devCount <= 0)
			{
				if (mode == InferenceBackendMode.Gpu)
				{
					AppDebug.Log("⚠ 补帧:推理后端手动选择了 GPU(Vulkan)，但本机没有可用 Vulkan 设备，已切换至 CPU");
				}
				else
				{
					AppDebug.Log("补帧:本机没有可用 Vulkan 设备，改用 CPU");
				}
				NcnnNet cpuNet = CreateNet(spec, param, bin, ct, wantVulkan: false, gpuFp16: true);
				_backend = RifeBackend.Cpu;
				_backendChoiceText = "CPU(无Vulkan回退)";
				AppDebug.Log("[补帧后端] CPU(无 Vulkan 设备)");
				AppDebug.LogD("补帧模型(ncnn " + spec.Label + ",无 Vulkan): " + cpuNet.Note);
				return _ncnn = cpuNet;
			}

			string cacheKey = "";
			try
			{
				cacheKey = BuildBackendCacheKey(spec, mode, param, bin, devCount);
			}
			catch (Exception exKey)
			{
				AppDebug.LogD("补帧后端缓存 key 生成失败(忽略): " + exKey.GetType().Name);
			}
			_activeCacheKey = cacheKey;

			if (!fullOnly && cacheKey.Length > 0)
			{
				RifeBackendCache.Entry? cached = RifeBackendCache.LoadFile(BackendCachePath(), cacheKey);
				if (cached != null && !emulatorBlocked &&
					RifeBackendCache.RetryFailedProbe(cached, DateTime.UtcNow, mode == InferenceBackendMode.Gpu))
				{
					AppDebug.LogD("补帧: 重新检查上次未通过校验的 GPU，执行数值校验");
					cached = null;
				}
				if (cached != null && !(cached.UseGpu && emulatorBlocked))
				{
					_probeCpuMs = cached.CpuMs;
					_probeGpuMs = cached.GpuMs;
					bool pickCachedGpu = PickForClip(cacheKey, cached.UseGpu,
						cached.GpuTested && !emulatorBlocked, cached.GpuFp16, BenchmarkSide(spec));
					if (!pickCachedGpu)
					{
						_cacheHit = true;
						_backend = RifeBackend.Cpu;
						_backendChoiceText = cached.UseGpu ? "CPU（按实帧优选）" : cached.Note ?? "";
						AppDebug.Log($"补帧后端缓存命中: {spec.Label} · CPU · {cached.ProbeSummary()}");
						NcnnNet hitCpu = CreateNet(spec, param, bin, ct, wantVulkan: false, gpuFp16: true);
						AppDebug.Log("[补帧后端] CPU(后端缓存命中)");
						AppDebug.LogD("补帧模型(ncnn " + spec.Label + ",CPU/缓存命中): " + hitCpu.Note);
						return _ncnn = hitCpu;
					}
					try
					{
						NcnnNet hitGpu = CreateNet(spec, param, bin, ct, wantVulkan: true, gpuFp16: cached.GpuFp16);
						_cacheHit = true;
						_backend = cached.GpuFp16 ? RifeBackend.Half : RifeBackend.Full;
						string gpuPrecision = cached.GpuFp16 ? "半精度" : "全精度";
						_backendChoiceText = cached.UseGpu ? cached.Note ?? "" : "GPU（按实帧优选）";
						AppDebug.Log($"补帧后端缓存命中: {spec.Label} · GPU({gpuPrecision}) · {cached.ProbeSummary()}");
						AppDebug.Log("[补帧后端] GPU(" + gpuPrecision + ",后端缓存命中)");
						AppDebug.LogD("补帧模型(ncnn " + spec.Label + ",GPU/缓存命中): " + hitGpu.Note);
						return _ncnn = hitGpu;
					}
					catch (Exception exHit) when (exHit is not OperationCanceledException)
					{
						AppDebug.Log($"⚠ 补帧:后端缓存指向 GPU 但本次建网失败({exHit.GetType().Name}: {exHit.Message.Split('\n')[0]})，作废该缓存条目并重新探测");
						InvalidateBackendCache(cacheKey);
						_trial = null;
						_timingKey = "";
					}
				}
			}

			int side = BenchmarkSide(spec);
			AppDebug.LogD($"RIFE 后端测速 {side}×{side} · 线程 {RifeThreads()}");
			float[] input = GpuQualify.MakeInput(side, side);
			NcnnNet? cpuNet2 = null;
			NcnnNet? gpuNet = null;
			try
			{
				cpuNet2 = CreateNet(spec, param, bin, ct, wantVulkan: false, gpuFp16: true);
				float[] cpuRef = ProbeForward(cpuNet2, input, side, ct);
				string cpuBad = GpuQualify.Inspect(cpuRef);
				if (cpuBad != null)
				{
					throw new InvalidOperationException("CPU 参考帧不合格:" + cpuBad);
				}
				double cpuMs = MeasureProbeMs(cpuNet2, input, side, 2, ct);
				_probeCpuMs = cpuMs;
				if (emulatorBlocked)
				{
					// Android emulator Vulkan (SwiftShader/host passthrough) hangs or kills qemu inside ncnn's
					// Vulkan path. Fall back to CPU safely and still record the ALHRIF1 cache entry so the
					// next process hits the CPU choice without re-probing.
					AppDebug.Log("⚠ 补帧:当前为 Android 模拟器，跳过 GPU 探针并安全回退 CPU（模拟器 Vulkan 在 ncnn 下不稳定，会挂起/崩溃模拟器）");
					if (mode == InferenceBackendMode.Gpu)
					{
						AppDebug.Log("⚠ 补帧:推理后端手动选择了 GPU(Vulkan)，但模拟器 Vulkan 不稳定，已切换至 CPU");
					}
					string emuNote = cpuNet2.Note + " · GPU不可用回退CPU(模拟器禁用Vulkan)";
					SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, emuNote, cpuMs, 0.0, mode == InferenceBackendMode.Gpu ? "GPU(手动)模拟器回退CPU" : "模拟器禁用Vulkan回退CPU");
					_backend = RifeBackend.Cpu;
					_backendChoiceText = $"CPU(模拟器禁用Vulkan回退) · 实测 CPU {cpuMs:0.#}ms";
					AppDebug.Log("[补帧后端] CPU(模拟器禁用Vulkan回退)");
					AppDebug.LogD("补帧模型(ncnn " + spec.Label + ",CPU 模拟器回退): " + cpuNet2.Note);
					NcnnNet emuResult = cpuNet2;
					cpuNet2 = null;
					return _ncnn = emuResult;
				}
				bool useFp16 = true;
				double gpuMs = 0.0;
				bool gpuFaster = false;
				double probeCpuAvg = cpuMs;
				string lastGpuReason = "";
				bool[] precisions = fullOnly ? new bool[1] { false } : new bool[2] { true, false };
				foreach (bool flag in precisions)
				{
					string precLabel = flag ? "半精度" : "全精度";
					NcnnNet? cand = null;
					try
					{
						cand = CreateNet(spec, param, bin, ct, wantVulkan: true, gpuFp16: flag);
						if (!QualifyGpu(cand, cpuNet2, input, cpuRef, side, flag, ct, out string qdetail))
						{
							lastGpuReason = precLabel + " 校验未通过: " + qdetail;
							AppDebug.LogD($"RIFE {spec.Key} {side}×{side} · {lastGpuReason}");
							AppDebug.Log($"⚠ 补帧:GPU({precLabel}) 数值校验未通过，{(flag ? "继续校验 FP32" : "已安全回退 CPU")}");
							continue;
						}
						double cpuMsA = MeasureProbeMs(cpuNet2, input, side, 1, ct);
						gpuMs = MeasureProbeMs(cand, input, side, 1, ct);
						double gpuMsB = MeasureProbeMs(cand, input, side, 1, ct);
						double cpuMsB = MeasureProbeMs(cpuNet2, input, side, 1, ct);
						gpuFaster = GpuQualify.PreferGpu(cpuMsA, cpuMsB, gpuMs, gpuMsB, RifeBackendCache.GpuSpeedupThreshold);
						probeCpuAvg = (cpuMsA + cpuMsB) / 2.0;
						gpuMs = (gpuMs + gpuMsB) / 2.0;
						gpuNet = cand;
						cand = null;
						useFp16 = flag;
						break;
					}
					catch (Exception exProc) when (exProc is not OutOfMemoryException and not OperationCanceledException)
					{
						lastGpuReason = precLabel + " 建网/运行失败: " + exProc.GetType().Name + ": " + exProc.Message.Split('\n')[0];
						AppDebug.LogD($"补帧 GPU({precLabel}) 校验失败({lastGpuReason})");
						if (flag)
						{
							AppDebug.Log("⚠ 补帧:GPU 半精度校验失败，继续校验 FP32");
						}
					}
					finally { cand?.Dispose(); }
				}

				_probeCpuMs = cpuMs;
				if (gpuNet == null)
				{
					string reason = (lastGpuReason.Length > 0) ? lastGpuReason : "GPU 不可用";
					AppDebug.Log("⚠ 补帧:GPU 探针不可用(" + reason + ")，已安全回退 CPU 推理");
					if (mode == InferenceBackendMode.Gpu)
					{
						AppDebug.Log("⚠ 补帧:推理后端手动选择了 GPU(Vulkan)，但本机无可用 Vulkan 或数值校验未通过，已切换至 CPU");
					}
					string fallbackNote = cpuNet2.Note + " · GPU不可用回退CPU · " + reason;
					SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, fallbackNote, cpuMs, 0.0, mode == InferenceBackendMode.Gpu ? "GPU(手动)不可用回退CPU" : "GPU探针失败回退CPU");
					_backend = RifeBackend.Cpu;
					_backendChoiceText = $"CPU(GPU不可用回退) · 实测 CPU {cpuMs:0.#}ms";
					AppDebug.Log("[补帧后端] CPU(GPU 不可用回退)");
					AppDebug.LogD("补帧模型(ncnn " + spec.Label + ",CPU 回退): " + cpuNet2.Note);
					NcnnNet resultCpu = cpuNet2;
					cpuNet2 = null;
					return _ncnn = resultCpu;
				}

				cpuMs = probeCpuAvg;
				_probeCpuMs = cpuMs;
				_probeGpuMs = gpuMs;
				AppDebug.LogD($"补帧后端双轮测速: CPU {cpuMs:0.#} ms，GPU {gpuMs:0.#} ms（{side}×{side}，两轮一致={gpuFaster}）");
				bool pickGpu;
				if (mode == InferenceBackendMode.Gpu)
				{
					pickGpu = true;
				}
				else
				{
					pickGpu = gpuFaster;
				}
				string ratio = (gpuMs > 0.0) ? (cpuMs / gpuMs).ToString("0.00", CultureInfo.InvariantCulture) : "?";
				if (mode == InferenceBackendMode.Gpu)
				{
					AppDebug.Log($"补帧推理后端=GPU(手动): 实测 GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms（GPU/CPU {ratio}×，手动档跳过 {RifeBackendCache.GpuSpeedupThreshold:0.00}× 速度门槛）");
				}
				else
				{
					AppDebug.Log($"补帧后端实测: GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms → 选 {(pickGpu ? "GPU" : "CPU")}（平均加速比 {ratio}×，需两轮均更快且平均 ≥{RifeBackendCache.GpuSpeedupThreshold:0.00}×）");
				}
				string precisionText = useFp16 ? "半精度" : "全精度";
				// A different resolution still needs the original, unbiased probe.
				// A GPU that passed but lost the speed comparison retains its tested precision.
				string measuredNote = pickGpu
					? gpuNet.Note + $" · 实测 GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms"
					: cpuNet2.Note + $" · GPU 未满足双轮测速条件（CPU {cpuMs:0.#} ms，GPU {gpuMs:0.#} ms）";
				SaveBackendCacheEntry(cacheKey, pickGpu, useFp16, measuredNote, cpuMs, gpuMs,
					mode == InferenceBackendMode.Gpu ? "GPU(手动)" : pickGpu ? "GPU(实测更快)" : "GPU 未满足双轮测速条件");
				if (!fullOnly) pickGpu = PickForClip(cacheKey, pickGpu, true, useFp16, side);
				if (pickGpu)
				{
					_backend = useFp16 ? RifeBackend.Half : RifeBackend.Full;
					_backendChoiceText = $"GPU({precisionText}) · 实测 GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms";
					AppDebug.Log("[补帧后端] GPU(" + precisionText + ")");
					AppDebug.LogD("补帧模型(ncnn " + spec.Label + ", GPU(" + precisionText + ")): " + gpuNet.Note);
					NcnnNet resultGpu = gpuNet;
					gpuNet = null;
					return _ncnn = resultGpu;
				}
				else
				{
					_backend = RifeBackend.Cpu;
					_backendChoiceText = $"CPU（自动优选） · 实测 GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms";
					AppDebug.Log("[补帧后端] CPU（自动优选）");
					AppDebug.LogD("补帧模型(ncnn " + spec.Label + ", CPU): " + cpuNet2.Note);
					NcnnNet resultCpu2 = cpuNet2;
					cpuNet2 = null;
					return _ncnn = resultCpu2;
				}
			}
			finally
			{
				try
				{
					gpuNet?.Dispose();
				}
				catch
				{
				}
				try
				{
					cpuNet2?.Dispose();
				}
				catch
				{
				}
			}
		}
	}

	private static bool QualifyGpu(NcnnNet gpuNet, NcnnNet cpuNet, float[] input, float[] cpuOut,
		int side, bool fp16, CancellationToken ct, out string detail)
	{
		try
		{
			// Validate both identical images (regression check) and unequal endpoints
			// at a non-midpoint time. The former alone can hide a broken flow or time input.
			float[] gpuOut = ProbeForward(gpuNet, input, side, ct);
			if (!CompareProbe(cpuOut, gpuOut, fp16, out detail)) return false;
			int motionSide = ProbeSide;
			float[] a = side == motionSide ? input : GpuQualify.MakeInput(motionSide, motionSide);
			var b = new float[a.Length];
			for (int i = 0; i < a.Length; i++)
				b[i] = a[i % motionSide < 4 ? i : i - 4];
			var cpuMotion = ProbeForward(cpuNet, a, motionSide, ct, b, .25f);
			var gpuMotion = ProbeForward(gpuNet, a, motionSide, ct, b, .25f);
			if (!CompareProbe(cpuMotion, gpuMotion, fp16, out var moving))
			{
				detail = "运动帧 t=0.25 " + moving;
				return false;
			}
			AppDebug.LogD($"补帧判定通过: {side}×{side} {detail} · 运动帧 {moving} — {gpuNet.Note}");
			return true;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
		{
			detail = $"{side}×{side} 校验执行失败({ex.GetType().Name}: {ex.Message.Split('\n')[0]})";
			AppDebug.LogD("补帧:" + detail);
			return false;
		}
	}

	private static bool CompareProbe(float[] cpu, float[] gpu, bool fp16, out string detail)
	{
		if (GpuQualify.Inspect(cpu) is string cpuBad) { detail = "CPU 参考帧不合格:" + cpuBad; return false; }
		if (GpuQualify.Inspect(gpu) is string gpuBad) { detail = "GPU 探针输出不合格:" + gpuBad; return false; }
		return GpuQualify.Compare(cpu, gpu, fp16, out detail);
	}

	private static double MeasureProbeMs(NcnnNet net, float[] input, int side, int runs, CancellationToken ct)
	{
		if (runs < 1)
		{
			runs = 1;
		}
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < runs; i++)
		{
			ProbeForward(net, input, side, ct);
		}
		sw.Stop();
		return sw.Elapsed.TotalMilliseconds / (double)runs;
	}

	private static float[] RunPair(NcnnNet net, float[] left, float[] right, int w, int h,
		float time, bool halfResFlow, ref float[]? plane, out int ow, out int oh, out int oc, float[]? reuse = null)
	{
		// in2 used to be produced by Concat → Crop → ×0 → +1 → scalar broadcast.
		// Supply the constant plane directly at the flow network's padded size.
		if (!net.TimestepPlane) throw new InvalidOperationException("补帧图未配置时间平面");
		var (tw, th) = RifePolicy.TimestepSize(w, h, halfResFlow);
		int count = checked(tw * th);
		if (plane == null || plane.Length != count) plane = new float[count];
		// The plane is a read-only input to ncnn and always uniform. For 2×
		// CFR jobs its value stays 0.5 throughout the stream.
		if (plane[0] != time) Array.Fill(plane, time);
		return net.RunMulti(new[] { "in0", "in1", "in2" }, new[] { left, right, plane },
			new[] { w, w, tw }, new[] { h, h, th }, new[] { 3, 3, 1 }, out ow, out oh, out oc, reuse);
	}

	private static float[] ProbeForward(NcnnNet net, float[] input, int side, CancellationToken ct, float[]? right = null, float time = .5f)
	{
		ct.ThrowIfCancellationRequested();
		float[]? plane = null;
		var result = RunPair(net, input, right ?? input, side, side, time, CurrentSpec.HalfResFlow,
			ref plane, out int outW, out int outH, out int outC);
		ct.ThrowIfCancellationRequested();
		if (outC != 3 || outW != side || outH != side || result.Length != outW * outH * outC)
			throw new InvalidOperationException($"探测输出形状不对:{outW}×{outH}×{outC},长度 {result.Length}");
		return result;
	}

	private static void ProbeInterp(NcnnNet net, CancellationToken ct, bool halfResFlow = false)
	{
		// Flow inputs must remain aligned to 32 after the optional 2× downsample.
		int side = halfResFlow ? 64 : 32;
		ProbeForward(net, new float[side * side * 3], side, ct);
	}

	/// <summary>
	/// 半分辨率光流模型:网络内部先缩小 2× 再进入光流网,光流网需要内部(1/2)尺寸为 32 的倍数,
	/// 因此全分辨率输入必须按 64 对齐补边(普通整图模型只需 32 对齐)。
	/// </summary>
	private static int PadAlignFor(bool halfResFlow)
	{
		return halfResFlow ? Math.Max(_padAlign, 64) : _padAlign;
	}

	private static int RifeThreads() => _cfgThreads > 0 ? _cfgThreads : DeviceCapabilities.RifeThreads;

	private static int PixelWorkers()
	{
		int all = Math.Max(1, Environment.ProcessorCount);
		return _cfgThreads > 0 && _cfgThreads < DeviceCapabilities.RifeThreads ? Math.Min(all, _cfgThreads) : all;
	}

	private static int BenchmarkSide(RifeModelSpec spec) =>
		_cfgProbeSide > 0 ? _cfgProbeSide : (spec.HalfResFlow ? ProbeSide * 2 : ProbeSide);

	private static string BackendCachePath()
	{
		return Path.Combine(FileSystem.AppDataDirectory, RifeBackendCache.FileName);
	}

	private static string RuntimeLibFingerprint(string fileName)
	{
		try
		{
			Android.Content.Context context = Android.App.Application.Context;
			string dir = context?.ApplicationInfo?.NativeLibraryDir;
			if (!string.IsNullOrEmpty(dir))
			{
				FileInfo fileInfo = new FileInfo(Path.Combine(dir, fileName));
				if (fileInfo.Exists)
				{
					return fileInfo.Length + ":" + fileInfo.LastWriteTimeUtc.Ticks;
				}
			}
		}
		catch
		{
		}
		return "missing";
	}

	private static string BuildBackendCacheKey(RifeModelSpec spec, InferenceBackendMode mode, string param, string bin, int vulkanDevices)
	{
		string appVersion = "?";
		try
		{
			appVersion = AppInfo.Current.VersionString + "+" + AppInfo.Current.BuildString;
		}
		catch
		{
		}
		string dev = "?";
		string soc = "";
		string sdk = "?";
		string abi = "?";
		try
		{
			dev = Android.OS.Build.Manufacturer + "/" + Android.OS.Build.Model + "/" + Android.OS.Build.Device + "/" + Android.OS.Build.Hardware;
			if (OperatingSystem.IsAndroidVersionAtLeast(31))
			{
				soc = (Android.OS.Build.SocManufacturer + " " + Android.OS.Build.SocModel).Trim();
			}
			sdk = (int)Android.OS.Build.VERSION.SdkInt + "/" + Android.OS.Build.VERSION.Release;
			if (Android.OS.Build.SupportedAbis != null && Android.OS.Build.SupportedAbis.Count > 0 && !string.IsNullOrEmpty(Android.OS.Build.SupportedAbis[0]))
			{
				abi = Android.OS.Build.SupportedAbis[0];
			}
			else
			{
				abi = RuntimeInformation.ProcessArchitecture.ToString();
			}
		}
		catch
		{
		}
		string ncnnFp = RuntimeLibFingerprint("libncnn.so");
		string warpFp = RuntimeLibFingerprint("librifewarp.so");
		string warpTag = "";
		try
		{
			NcnnNet.EnsureWarpLoadedForCache();
			warpTag = NcnnNet.WarpBuildTag() ?? "";
		}
		catch
		{
		}
		string paramFp = RifeBackendCache.ComputeFileFingerprint(param);
		string binFp = RifeBackendCache.ComputeFileFingerprint(bin);
		string modeText = mode == InferenceBackendMode.Gpu ? "gpu" : ((mode == InferenceBackendMode.Cpu) ? "cpu" : "auto");
		return RifeBackendCache.BuildKey(appVersion, dev, soc, sdk, abi, ncnnFp + ":" + warpTag, warpFp, vulkanDevices.ToString(CultureInfo.InvariantCulture), spec.Key, spec.HalfResFlow, paramFp, binFp, modeText)
			+ RifePolicy.ProbeKey(RifeThreads(), BenchmarkSide(spec));
	}

	private static void SaveBackendCacheEntry(string key, bool useGpu, bool gpuFp16, string note, double cpuMs, double gpuMs, string reason)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}
		try
		{
			string savedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
			if (RifeBackendCache.SaveFile(BackendCachePath(), key, useGpu, gpuFp16, note ?? "", cpuMs, gpuMs, savedAt))
			{
				AppDebug.LogD($"[补帧后端缓存] 选择 {(useGpu ? "GPU" : "CPU")}，依据 {reason}");
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("补帧后端缓存写入失败(忽略): " + ex.GetType().Name);
		}
	}

	private static void InvalidateBackendCache(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}
		try
		{
			if (RifeBackendCache.InvalidateFile(BackendCachePath(), key))
			{
				AppDebug.LogD("补帧后端缓存条目已作废（实帧推理回退/异常）");
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("补帧后端缓存作废失败(忽略): " + ex.GetType().Name);
		}
		_cacheHit = false;
	}

	private static void InvalidateActiveBackendCache()
	{
		InvalidateBackendCache(_activeCacheKey);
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
			if (RifeCppWanted)
			{
				return $"模型 rife.cpp · 质量档 {(qualityWanted == 1 ? "快速" : "标准")} · 推理设备 {_rifeCpp?.Gpu ?? "GPU（待加载）"}";
			}
			RifeModelSpec spec = CurrentSpec;
			InferenceBackendMode mode = AppSettings.InferenceBackend;
			string built;
			if (_backendChoiceText.Length > 0)
			{
				string hit = _cacheHit ? " · 缓存命中(跳过探针)" : ((_probeCpuMs > 0.0 || _probeGpuMs > 0.0) ? " · 首次实测" : "");
				built = " · 实际 " + _backendChoiceText + hit;
			}
			else
			{
				built = " · 模型待加载";
			}
			string halfRes = spec.HalfResFlow ? "开" : "关";
			if (_cfgAutoFlow) halfRes += qualityWanted == 1 ? "(快速档自动)" : "(标准档自动)";
			return $"模型 {spec.Label} · 半分辨率光流加速 {halfRes} · TimestepPlane={(spec.HalfResFlow ? "半尺寸平面" : "原尺寸平面")} · 推理后端 {AppSettings.InferenceBackendName(mode)}{built} · 质量档 {QualityLabel(qualityWanted, spec.HalfResFlow)} · 线程 {RifeThreads()}({(RifeThreads() < DeviceCapabilities.RifeThreads ? "按原生大核数与性能模式留出系统余量" : DeviceCapabilities.RifeThreadsNote)})";
		}
		catch
		{
			return "质量档 未知";
		}
	}

	public static void BeginRun(int model = -1, int quality = -1)
	{
		BeginRunCore(model, quality, AppSettings.RifeHalfResFlow ? 1 : 0);
	}

	public static void BeginRun(int model, int quality, int halfResFlow, int w = 0, int h = 0)
	{
		BeginRunCore(model, quality, halfResFlow, w, h);
	}

	private static void BeginRunCore(int model, int quality, int halfResFlow, int w = 0, int h = 0)
	{
		ResetStats();
		try
		{
			int next = model < 0 ? AppSettings.InterpModel : Math.Clamp(model, 0, RifeModels.RifeCppIndex);
			bool nextHalf = halfResFlow < 0 ? AppSettings.RifeHalfResFlow : halfResFlow != 0;
			if (!RifeModels.SupportsHalfResFlow(next))
			{
				nextHalf = false;
			}
			int preset = quality < 0 ? AppSettings.InterpQuality : quality;
			long? available = MemoryGuard.AvailableBytes();
			bool autoFlow = !nextHalf && w > 0 && h > 0 &&
				RifePolicy.PreferDetail(w, h, preset, available);
			long pixels = (long)w * h;
			int requested = DeviceCapabilities.RifeThreads;
			int nativeBig = pixels >= 1_000_000 && JobThrottle.ActiveGear < 3
				? DeviceCapabilities.NcnnThreads : requested;
			int threads = RifePolicy.Threads(requested, nativeBig, JobThrottle.ActiveGear, pixels);
			int side = RifePolicy.BenchmarkSide(nextHalf || autoFlow, pixels, available);
			if (threads < requested)
				AppDebug.LogD($"RIFE 大画面线程 {requested} → {threads} · 原生大核 {nativeBig} · {JobThrottle.GearText}");
			if (autoFlow)
			{
				var detail = RifePolicy.DetailPlan(w, h, preset);
				AppDebug.Log($"RIFE {(preset == 1 ? "快速" : "标准")}档 {w}×{h}，光流估计 {detail.W/2}×{detail.H/2}，画面合成 {detail.W}×{detail.H}");
			}
			int gear = JobThrottle.ActiveGear;
			var backend = AppSettings.InferenceBackend;
			bool changed = _cfgModel != next || _cfgHalfResFlow != nextHalf || _cfgAutoFlow != autoFlow ||
				_cfgThreads != threads || _cfgProbeSide != side || _cfgBackend != backend ||
				(_deferredVulkan && NcnnCpu.CachedVulkanDeviceCount > 0);
			_trial = null;
			// A new clip may change the timing bucket without changing the graph.
			// Keep the warm network when the device and precision still match.
			_prepared = default;
			if (!changed && _ncnn != null && _timingKey.Length != 0 && !_forceCpu && w > 0 && h > 0)
			{
				_trial = BeginTiming(w, h, gear, preset);
				changed = (_trial.Device == InferenceDevice.Gpu) != _ncnn.VulkanActive;
			}
			if (changed)
			{
				ResetSession();
			}
			_cfgGear = gear;
			_cfgBackend = backend;
			_cfgWidth = w;
			_cfgHeight = h;
			_cfgThreads = threads;
			_cfgProbeSide = side;
			_cfgModel = next;
			_cfgQuality = preset;
			_cfgAutoFlow = autoFlow;
			_cfgHalfResFlow = nextHalf;
			_cfgCaptured = true;
		}
		catch
		{
			_cfgCaptured = false;
		}
	}

	public static (long same, long ran) StatsSnapshot()
	{
		return (same: Interlocked.Read(ref _statSame), ran: Interlocked.Read(ref _statRan));
	}

	public static void ResetStats()
	{
		Interlocked.Exchange(ref _statSame, 0L);
		Interlocked.Exchange(ref _statRan, 0L);
		Interlocked.Exchange(ref _inputHits, 0L);
		Interlocked.Exchange(ref _advancedInputs, 0L);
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
			RifeModelSpec spec = CurrentSpec;
			var (num, num2, budget) = PlanForRun(w, h);
			if (num != w || num2 != h)
			{
				if (spec.HalfResFlow)
				{
					AppDebug.Log($"半分辨率光流加速: 全分辨率目标 {w}×{h} → {num}×{num2}（网络内光流按 1/2 分辨率估算），估算 {budget >> 20} MiB");
				}
				else
				{
					AppDebug.Log($"RIFE 安全缩放: {w}×{h} → {num}×{num2}，仅插值帧缩放推理后还原，估算 {budget >> 20} MiB");
				}
			}
			int align = PadAlignFor(spec.HalfResFlow);
			int paddedW = (num + align - 1) / align * align;
			int paddedH = (num2 + align - 1) / align * align;
			AppDebug.LogD($"补帧配置: 模型={spec.Label} · 半分辨率光流加速={(spec.HalfResFlow ? "开" : "关")} · TimestepPlane={(spec.HalfResFlow ? "半尺寸平面" : "原尺寸平面")} · 推理后端={AppSettings.InferenceBackendName(AppSettings.InferenceBackend)} · 质量档={QualityLabel(qualityWanted, spec.HalfResFlow)} · RIFE 输入 {num}×{num2}(源 {w}×{h},补边后 {paddedW}×{paddedH}) · 线程 {RifeThreads()}");
			AppDebug.LogD("补帧后端摘要: " + ConfigSummary());
		}
		catch
		{
		}
	}

	private static SKBitmap? RunCoreNcnn(NcnnNet net, SKBitmap img0, SKBitmap img1, float time, string? outputPath, bool jpeg, int quality, CancellationToken ct, RifeInputPair? pair, bool deferUpscale = false)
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
		SKBitmap? sKBitmap = null;
		SKBitmap? sKBitmap2 = null;
		try
		{
			bool halfResFlow = CurrentSpec.HalfResFlow;
			var plan = _cfgCaptured && _cfgAutoFlow ? RifePolicy.DetailPlan(width, height, quality)
				: RifePolicy.Plan(width, height, quality, halfResFlow);
			int w = plan.W;
			int h = plan.H;
			int padAlign = PadAlignFor(halfResFlow);
			int ow3;
			int oh3;
			int oc3;
			ct.ThrowIfCancellationRequested();
			var stampBefore = _trial != null ? JobThrottle.TimingSnapshot() : default;
			double inferenceMs = 0;
			float[] array = Infer(padAlign, out ow3, out oh3, out oc3);
			ct.ThrowIfCancellationRequested();
			if (oc3 != 3)
			{
				throw new InvalidOperationException($"ncnn 补帧输出通道数异常: {oc3}");
			}
			string? text = GpuQualify.Inspect(array);
			if (text != null && padAlign < 64 && (((w + 31) & 32) != 0 || ((h + 31) & 32) != 0) && text.Contains("无效数值"))
			{
				AppDebug.LogD($"补帧:{padAlign} 对齐时整幅无效({text}),按 64 对齐重试一次");
				array = Infer(64, out ow3, out oh3, out oc3);
				ct.ThrowIfCancellationRequested();
				if (oc3 != 3)
				{
					throw new InvalidOperationException($"ncnn 补帧输出通道数异常: {oc3}");
				}
				text = GpuQualify.Inspect(array);
				if (text == null)
				{
					_padAlign = 64;
					AppDebug.Log($"补帧:切换至 64 像素对齐({w}×{h} 在 32 对齐下出无效数值,64 对齐正常)");
				}
			}
			if (text != null)
			{
				throw new InvalidOperationException("补帧输出不合格:" + text);
			}
			if (ow3 < w || oh3 < h) throw new InvalidOperationException("补帧输出尺寸不足");
			if (_trial is { } trial && width == _cfgWidth && height == _cfgHeight &&
				(trial.Device == InferenceDevice.Gpu) == net.VulkanActive &&
				stampBefore.Accept(JobThrottle.TimingSnapshot(), ct.IsCancellationRequested, 1, 1))
				trial.Observe(inferenceMs, w, h);
			SKBitmap frame = FrameFromPadded(array, ow3, oh3, w, h);
			try
			{
				if (!deferUpscale && (w != width || h != height))
				{
					var scaled = ScaleTo(frame, width, height);
					frame.Dispose();
					frame = scaled;
				}
				if (outputPath == null)
				{
					var owned = frame;
					frame = null;
					return owned;
				}
				if (jpeg) FrameTools.SaveJpeg(frame, outputPath);
				else FrameTools.SavePng(frame, outputPath);
			}
			finally { frame?.Dispose(); }
			float[] Infer(int align, out int ow2, out int oh2, out int oc2)
			{
				int num = (w + align - 1) / align * align;
				int num2 = (h + align - 1) / align * align;
				var stamp = new RifeInputStamp(pair, w, h, num, num2);
				// PairLock protects both scratch planes and their stamp. Invalidate
				// before any write, including alignment retries and partial failures.
				if (_prepared.CanReuse(stamp))
				{
					Interlocked.Increment(ref _inputHits);
				}
				else
				{
					bool advance = _prepared.CanAdvance(stamp) && _padB != null;
					_prepared = default;
					if (advance)
					{
						// A→B, B→C: retain B's exact input tensor, including padding.
						(_padA, _padB) = (_padB, _padA);
						Interlocked.Increment(ref _advancedInputs);
					}
					bool resize = w != width || h != height;
					if (!advance)
					{
						if (resize) sKBitmap ??= ScaleTo(img0, w, h);
						ToPadded(sKBitmap ?? img0, w, h, num, num2, ref _padA);
					}
					if (resize) sKBitmap2 ??= ScaleTo(img1, w, h);
					ct.ThrowIfCancellationRequested();
					ToPadded(sKBitmap2 ?? img1, w, h, num, num2, ref _padB);
					_prepared = stamp;
				}
				ct.ThrowIfCancellationRequested();
				long start = Stopwatch.GetTimestamp();
				_output = RunPair(net, _padA!, _padB!, num, num2, time, halfResFlow,
					ref _padT, out ow2, out oh2, out oc2, _output);
				inferenceMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
				return _output;
			}
		}
		finally
		{
			sKBitmap?.Dispose();
			sKBitmap2?.Dispose();
		}
		return null;
	}

	public static SKBitmap? InterpBitmap(SKBitmap img0, SKBitmap img1, float time, CancellationToken ct = default)
		=> InterpBitmap(img0, img1, time, ct, null, false);

	internal static SKBitmap InterpBitmap(SKBitmap img0, SKBitmap img1, float time, CancellationToken ct, RifeInputPair? pair, bool deferUpscale = false)
	{
		EnterInfer();
		try
		{
			ct.ThrowIfCancellationRequested();
			return InterpCoreBits(img0, img1, time, null, jpeg: true, ct, pair, deferUpscale)!;
		}
		finally
		{
			LeaveInfer();
		}
	}

	private unsafe static float[] ToPadded(SKBitmap bmp, int w, int h, int wp, int hp, ref float[]? scratch)
	{
		if (w <= 0 || h <= 0 || w > int.MaxValue / 4 || w > bmp.Width || h > bmp.Height || wp < w || hp < h)
			throw new InvalidOperationException("补帧输入或填充尺寸无效");
		SKBitmap? sKBitmap = null;
		nint pixels;
		int rowBytes;
		bool flag;
		// 解码出来的帧通常已经是 BGRA/RGBA 且不透明。以前无条件再建一张 BGRA 位图并整帧复制,
		// 补帧每一对帧白拷两次(1080p 约 16MB)。行宽/通道方向对得上就直接读原图。
		if ((bmp.ColorType == SKColorType.Bgra8888 || bmp.ColorType == SKColorType.Rgba8888) && bmp.AlphaType == SKAlphaType.Opaque && bmp.RowBytes >= w * 4)
		{
			PerfCounters.RifeCopySkipped();
			pixels = bmp.GetPixels();
			// Bitmap subsets and decoder buffers can have padding after every row.
			rowBytes = bmp.RowBytes;
			flag = bmp.ColorType == SKColorType.Rgba8888;
		}
		else
		{
			sKBitmap = bmp.Copy(SKColorType.Bgra8888)
				?? throw new InvalidOperationException("补帧输入像素转换失败");
			pixels = sKBitmap.GetPixels();
			rowBytes = sKBitmap.RowBytes;
			flag = false;
		}
		try
		{
			if (pixels == IntPtr.Zero || rowBytes < w * 4)
				throw new InvalidOperationException("补帧输入像素缓冲无效");
			int num = checked(3 * wp * hp);
			float[] array = scratch;
			if (array == null || array.Length != num)
			{
				array = (scratch = new float[num]);
			}
			long plane = (long)hp * (long)wp;
			int bands = Math.Min(PixelWorkers(), hp);
			if (PixFastNative.Available)
			{
				fixed (float* dpFixed = array)
				{
					nint dstPtr = (nint)dpFixed;
					int rgbaFlag = flag ? 1 : 0;
					Parallel.For(0, bands, delegate(int band)
					{
						int y0 = (int)((long)hp * (long)band / bands);
						int y1 = (int)((long)hp * (long)(band + 1) / bands);
						PixFastNative.alh_bgra_to_nchw_rows(pixels, rowBytes, w, h, rgbaFlag, wp, hp, dstPtr, y0, y1);
					});
				}
				return array;
			}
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
			GC.KeepAlive(bmp);
			sKBitmap?.Dispose();
		}
	}

	private unsafe static SKBitmap FrameFromPadded(float[] outp, int ow, int oh, int w, int h)
	{
		if (w <= 0 || h <= 0 || ow < w || oh < h || outp.Length < checked(ow * oh * 3))
			throw new InvalidOperationException("补帧输出尺寸或缓冲区不足");
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		try
		{
			WriteFrame(sKBitmap, outp, ow, oh, w, h);
			return sKBitmap;
		}
		catch
		{
			sKBitmap.Dispose();
			throw;
		}
	}

	private unsafe static void WriteFrame(SKBitmap sKBitmap, float[] outp, int ow, int oh, int w, int h)
	{
		long plane = (long)oh * (long)ow;
		nint pixels = sKBitmap.GetPixels();
		int dstStride = sKBitmap.RowBytes;
		if (pixels == IntPtr.Zero || dstStride < checked(w * 4))
			throw new InvalidOperationException("补帧输出像素缓冲无效");
		int bands = Math.Min(PixelWorkers(), h);
		if (PixFastNative.Available)
		{
			fixed (float* sFixed = outp)
			{
				nint srcPtr = (nint)sFixed;
				Parallel.For(0, bands, delegate(int band)
				{
					int y0 = (int)((long)h * (long)band / bands);
					int y1 = (int)((long)h * (long)(band + 1) / bands);
					PixFastNative.alh_nchw_to_bgra_rows(srcPtr, ow, oh, pixels, dstStride, 0, 0, 0, 0, w, h, 0, y0, y1);
				});
			}
			GC.KeepAlive(sKBitmap);
			return;
		}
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
					byte* ptr2 = p0 + (long)i * dstStride;
					for (int j = 0; j < w; j++)
					{
						byte* num3 = ptr2 + (long)j * 4L;
						*num3 = (byte)Math.Clamp((int)Math.Round(ptr[2 * plane + j] * 255f), 0, 255);
						num3[1] = (byte)Math.Clamp((int)Math.Round(ptr[plane + j] * 255f), 0, 255);
						num3[2] = (byte)Math.Clamp((int)Math.Round(ptr[j] * 255f), 0, 255);
						num3[3] = byte.MaxValue;
					}
				}
			});
		}
		finally
		{
			gCHandle.Free();
			GC.KeepAlive(sKBitmap);
		}
	}

	private static SKBitmap? InterpCoreBits(SKBitmap img0, SKBitmap img1, float time, string? outputPath, bool jpeg, CancellationToken ct = default, RifeInputPair? pair = null, bool deferUpscale = false)
	{
		NativeProbe.RequireNcnn();
		if (!float.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
		if (img0.Width <= 0 || img0.Height <= 0 || img0.Width != img1.Width || img0.Height != img1.Height)
			throw new InvalidOperationException("补帧对尺寸无效或不一致");
		int qualityWanted = QualityWanted;
		bool identical = pair?.Identical ?? SamePixels(img0, img1);
		if (pair != null) pair.Identical = identical;
		if (identical)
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
		if (RifeCppWanted)
		{
			SKBitmap? made = RunRifeCpp(img0, img1, time, pair, qualityWanted == 1);
			if (made != null)
			{
				Interlocked.Increment(ref _statRan);
				if (outputPath == null) return made;
				using (made)
				{
					if (jpeg) FrameTools.SaveJpeg(made, outputPath);
					else FrameTools.SavePng(made, outputPath);
				}
				return null;
			}
		}
		LogConfigOnce(img0.Width, img0.Height);
		if (_ncnnBroken)
		{
			throw new InvalidOperationException("ncnn 补帧初始化失败。重启应用或切换「推理后端」可重试。");
		}
		var plan = PlanForRun(img0.Width, img0.Height);
		// Subsequent pairs reuse the live workspace. Do not require the same
		// peak again on top of the allocator's retained pages.
		if (_statRan == 0) MemoryGuard.Require(plan.Budget, "RIFE");
		else if (_statRan % 8 == 0) MemoryGuard.Require(plan.Budget / 4, "RIFE 运行余量");
		NcnnNet net = _forceCpu ? GetCpuNcnn(ct) : GetNcnn(ct);
		JobMetrics.SetDevice(net.VulkanActive ? "GPU" : "CPU");
		while (true)
		{
			try
			{
				var result = RunCoreNcnn(net, img0, img1, time, outputPath, jpeg, qualityWanted, ct, pair, deferUpscale);
				Interlocked.Increment(ref _statRan);
				return result;
			}
			catch (InvalidOperationException ex) when (net.VulkanActive)
			{
				ct.ThrowIfCancellationRequested();
				var next = RifePolicy.Next(_backend);
				AppDebug.Log($"⚠ RIFE {_backend} 实帧失败({ex.Message})，作废坏缓存并同一对重试 {(next == RifeBackend.Full ? "GPU fp32" : "CPU")}");
				InvalidateActiveBackendCache();
				_trial = null;
				_timingKey = "";
				// PairLock excludes all other pair calls. ResetSession defers while in flight.
				lock (_ncnnLock)
				{
					_ncnn = null;
					net.Dispose();
					_padAlign = 32;
				}
				MemoryGuard.Require(plan.Budget, "RIFE 切换后端");
				if (next == RifeBackend.Full)
				{
					net = GetNcnn(ct, fullOnly: true);
					JobMetrics.SetDevice(net.VulkanActive ? "GPU" : "CPU");
				}
				else
				{
					_forceCpu = true;
					net = GetCpuNcnn(ct);
					JobMetrics.SetDevice(net.VulkanActive ? "GPU" : "CPU");
					SaveBackendCacheEntry(_activeCacheKey, useGpu: false, gpuFp16: true, net.Note + " · 实帧推理失败回退 CPU", _probeCpuMs, 0.0, "实帧异常回退CPU");
					_backendChoiceText = "CPU(实帧异常回退)";
					_cacheHit = false;
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException && !IsOneShotFailure(ex))
			{
				_ncnnBroken = true;
				throw new InvalidOperationException("补帧失败: " + ex.Message, ex);
			}
		}
	}

	/// <summary>rife.cpp 出错时返回 null，本次会话余下的帧改用 ncnn。</summary>
	private static SKBitmap? RunRifeCpp(SKBitmap img0, SKBitmap img1, float time, RifeInputPair? pair, bool fast)
	{
		try
		{
			if (_rifeCpp == null || !_rifeCpp.Fits(img0, fast))
			{
				_rifeCpp?.Dispose();
				_rifeCpp = null;
				string model = MobileModels.EnsureAsync(RifeCppEngine.ModelAsset).GetAwaiter().GetResult();
				_rifeCpp = new RifeCppEngine(model, FileSystem.CacheDirectory, img0.Width, img0.Height, img0.ColorType, fast);
				AppDebug.Log("补帧配置: " + ConfigSummary());
			}
			JobMetrics.SetDevice("GPU");
			return _rifeCpp.Interpolate(img0, img1, time, pair);
		}
		catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
		{
			AppDebug.Log($"⚠ rife.cpp 不可用（{ex.Message}），改用 {RifeModels.Balanced.Label}");
			_rifeCpp?.Dispose();
			_rifeCpp = null;
			_rifeCppBroken = true;
			return null;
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

	private static SKBitmap ScaleTo(SKBitmap src, int w, int h)
	{
		int tw = Math.Max(1, w);
		int th = Math.Max(1, h);
		if (PixFastNative.Available && src.ColorType == SKColorType.Bgra8888 && src.AlphaType == SKAlphaType.Opaque)
		{
			SKBitmap dst = new SKBitmap(new SKImageInfo(tw, th, SKColorType.Bgra8888, SKAlphaType.Opaque));
			nint srcPtr = src.GetPixels();
			nint dstPtr = dst.GetPixels();
			int srcW = src.Width;
			int srcH = src.Height;
			int srcStride = src.RowBytes;
			int dstStride = dst.RowBytes;
			try
			{
				if (srcPtr == 0 || dstPtr == 0 || srcW <= 0 || srcH <= 0 || srcStride < 4L * srcW || dstStride < 4L * tw)
					throw new InvalidOperationException("补帧缩放像素缓冲无效");
				int workers = Math.Clamp(PixelWorkers(), 2, 6);
				int bands = Math.Min(workers, th);
				Parallel.For(0, bands, delegate(int band)
				{
					int y0 = (int)((long)th * band / bands);
					int y1 = (int)((long)th * (band + 1) / bands);
					PixFastNative.alh_resize_bgra_rows(srcPtr, srcW, srcH, srcStride, dstPtr, tw, th, dstStride, y0, y1);
				});
				return dst;
			}
			catch { dst.Dispose(); throw; }
			finally { GC.KeepAlive(src); }
		}
		SKImageInfo sKImageInfo = new SKImageInfo(tw, th, src.ColorType, src.AlphaType);
		return src.Resize(sKImageInfo, SKFilterQuality.Medium) ?? throw new InvalidOperationException($"帧缩放失败: {src.Width}×{src.Height} → {w}×{h}");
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
