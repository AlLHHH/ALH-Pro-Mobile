using System;
using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

public sealed class NcnnNet : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int RegisterFn(nint net);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void SetThreadsFn(int n);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void GetStatsFn(nint calls, nint parallelCalls, nint us, nint megapixels, nint threads);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate nint BuildTagFn();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetFn();

	private nint _net;

	// Only a CPU net serving a pooled video layout retains one input Mat.
	// The net lock and inference thread cover every write and destruction.
	private nint _tileInput;
	private (int Width, int Height) _tileShape;

	private readonly object _runLock = new object();
	private bool _gpuFaulted;

	// ncnn_net_get_option borrows Net::opt. Its owner is _net.
	private readonly nint _opt;

	private readonly string _inName;

	private readonly string _outName;

	private static nint _warpRegister;
	private static readonly object WarpLoadGate = new();

	private static nint _warpSetThreads;

	private static nint _warpGetStats;

	private static nint _warpBuildTag;

	private static nint _warpReset;

	public bool VulkanActive { get; private set; }

	public string Note { get; private set; } = "";

	/// <summary>补帧 RIFE 4.6 模型把 in2(时间步)直接 Concat 进网络特征,必须传 1×H×W 平面;RIFE 4.13 的 in2 是标量。超分模型不用。</summary>
	public bool TimestepPlane { get; private set; }

	private NcnnNet(nint net, nint opt, string inName, string outName, bool vulkan, string note, bool timestepPlane)
	{
		_net = net;
		_opt = opt;
		_inName = inName;
		_outName = outName;
		VulkanActive = vulkan;
		Note = note;
		TimestepPlane = timestepPlane;
	}

	public static NcnnNet Create(string paramPath, string binPath, int threads, bool wantVulkan, bool registerRifeWarp = false, bool gpuFp16 = true, bool timestepPlane = false, bool useSharedPipelineCache = false, bool disableLocalPool = false, bool gpuMixed = false)
		=> InferenceThread.Invoke(() => CreateCore(paramPath, binPath, threads, wantVulkan, registerRifeWarp, gpuFp16, timestepPlane, useSharedPipelineCache, disableLocalPool, gpuMixed));

	private static NcnnNet CreateCore(string paramPath, string binPath, int threads, bool wantVulkan, bool registerRifeWarp = false, bool gpuFp16 = true, bool timestepPlane = false, bool useSharedPipelineCache = false, bool disableLocalPool = false, bool gpuMixed = false)
	{
		NcnnCpu.EnsureProbed();
		bool emulatorBlocked = wantVulkan && NcnnCpu.IsEmulatorVulkanBlocked;
		if (emulatorBlocked)
		{
			// Never touch ncnn's Vulkan driver path on the Android emulator: known to hang/crash qemu.
			try
			{
				AppDebug.LogD("ncnn Vulkan 在 Android 模拟器上不稳定(已知会挂起/崩溃)，本次按 CPU 建网");
			}
			catch
			{
			}
			wantVulkan = false;
		}
		// Never ask ncnn to open a Vulkan device before discovery has succeeded.
		int num2 = wantVulkan ? NcnnCpu.VulkanDeviceCount() : -1;
		wantVulkan &= num2 > 0;
		nint num = NcnnNative.ncnn_net_create();
		if (num == IntPtr.Zero)
		{
			throw new InvalidOperationException("ncnn_net_create 返回空");
		}
		bool flag = false;
		try
		{
			if (registerRifeWarp)
			{
				RegisterRifeWarp(num, threads);
			}
			nint opt = NcnnNative.ncnn_net_get_option(num);
			if (opt == IntPtr.Zero)
			{
				// 拿不到 option 指针后续会往原生空指针里写线程数/GPU 开关,那是直接 SIGSEGV。
				throw new InvalidOperationException("ncnn_net_get_option 返回空");
			}
			NcnnNative.ncnn_option_set_num_threads(opt, Math.Max(1, threads));
			if (disableLocalPool)
			{
				// Real-CUGAN 等大激活模型在 CPU 上若启用 ncnn 本地池分配器，各种尺寸的中间 blob 不会被复用，
				// 实测 352×352 峰值 1.75GB；关闭后峰值降到 ~0.66GB（推理结束后归还给系统）。
				NcnnNative.ncnn_option_set_use_local_pool_allocator(opt, 0);
			}
			if (wantVulkan)
			{
				NcnnNative.ncnn_option_set_use_vulkan_compute(opt, 1);
				if (gpuMixed)
				{
					NcnnNative.ncnn_option_set_use_fp16_storage(opt, 1);
					NcnnNative.ncnn_option_set_use_fp16_arithmetic(opt, 0);
				}
				else if (!gpuFp16)
				{
					NcnnNative.ncnn_option_set_use_fp16_packed(opt, 0);
					NcnnNative.ncnn_option_set_use_fp16_storage(opt, 0);
					NcnnNative.ncnn_option_set_use_fp16_arithmetic(opt, 0);
				}
				flag = NcnnNative.ncnn_option_get_use_vulkan_compute(opt) != 0 && num2 > 0;
				if (!flag) NcnnNative.ncnn_option_set_use_vulkan_compute(opt, 0);
			}
			if (flag && useSharedPipelineCache)
			{
				try
				{
					nint sharedCache = NcnnPipelineCache.GetOrCreate();
					if (sharedCache != IntPtr.Zero)
					{
						NcnnNative.ncnn_option_set_pipeline_cache(opt, sharedCache);
					}
				}
				catch (Exception ex)
				{
					AppDebug.LogD("PipelineCache 绑定失败(忽略): " + ex.GetType().Name);
				}
			}
			int num3 = NcnnNative.ncnn_net_load_param(num, paramPath);
			if (num3 != 0)
			{
				throw new InvalidOperationException($"ncnn_net_load_param 失败({num3}): {paramPath}");
			}
			int num4 = NcnnNative.ncnn_net_load_model(num, binPath);
			if (num4 != 0)
			{
				throw new InvalidOperationException($"ncnn_net_load_model 失败({num4}): {binPath}");
			}
			if (flag) flag = NcnnNative.ncnn_option_get_use_vulkan_compute(opt) != 0;
			if (flag && useSharedPipelineCache)
			{
				try
				{
					NcnnPipelineCache.Save();
				}
				catch (Exception ex2)
				{
					AppDebug.LogD("PipelineCache 落盘失败(忽略): " + ex2.GetType().Name);
				}
			}
			int num5 = NcnnNative.ncnn_net_get_input_count(num);
			int num6 = NcnnNative.ncnn_net_get_output_count(num);
			if (num5 < 1)
			{
				throw new InvalidOperationException("模型没有输入");
			}
			if (num6 < 1)
			{
				throw new InvalidOperationException("模型没有输出");
			}
			string text = Marshal.PtrToStringAnsi(NcnnNative.ncnn_net_get_input_name(num, 0)) ?? "";
			string text2 = Marshal.PtrToStringAnsi(NcnnNative.ncnn_net_get_output_name(num, 0)) ?? "";
			string value = (flag ? $"Vulkan/GPU，可用设备数 {num2}{(gpuMixed ? " fp16存储/fp32计算" : gpuFp16 ? "" : " fp16关")}" : (emulatorBlocked ? "CPU(模拟器禁用Vulkan)" : (wantVulkan ? $"CPU(要的是 GPU,但 ncnn 报可用 Vulkan 设备 {num2} 个)" : "CPU")));
			string note = $"ncnn({value}) 线程{threads} 输入[{text}] 输出[{text2}]/{num6}个";
			return new NcnnNet(num, opt, text, text2, flag, note, timestepPlane);
		}
		catch
		{
			NcnnNative.ncnn_net_destroy(num);
			throw;
		}
	}

	public float[] Run(float[] nchw, int w, int h, int c, out int outW, out int outH, out int outC)
		=> Run(nchw, w, h, c, out outW, out outH, out outC, null);

	internal float[] Run(float[] nchw, int w, int h, int c, out int outW, out int outH, out int outC, VideoTileBuffer? tileBuffer)
	{
		ValidateInput(nchw, w, h, c);
		// 同一张 net 可能被两个用户同时用(视频作业 + 图片放大页):ncnn 的 Extractor/convert_packing
		// 都挂在同一张 net 的 option 上,并发跑会踩原生数据。这里按 net 串行,锁很轻(只包住一次推理)。
		lock (_runLock)
		{
			// A caller already waiting on this net must not enter a failed driver again.
			if (_gpuFaulted) throw new InvalidOperationException("超分 GPU 网络已停用");
			try
			{
				int width = 0, height = 0, channels = 0;
				var output = JobMetrics.Infer(VulkanActive ? "超分 Vulkan" : "超分 CPU", w, h,
					() => InferenceThread.Invoke(() => RunCore(nchw, w, h, c, out width, out height, out channels, tileBuffer)));
				(outW, outH, outC) = (width, height, channels);
				return output;
			}
			catch (Exception ex) when (VulkanActive && ex is InvalidOperationException or ExternalException)
			{
				_gpuFaulted = true;
				throw;
			}
		}
	}

	private float[] RunCore(float[] nchw, int w, int h, int c, out int outW, out int outH, out int outC, VideoTileBuffer? tileBuffer = null)
	{
		outW = (outH = (outC = 0));
		nint net = _net;
		if (net == IntPtr.Zero)
		{
			throw new ObjectDisposedException("NcnnNet");
		}
		nint num = IntPtr.Zero;
		nint mat = IntPtr.Zero;
		nint num2 = IntPtr.Zero;
		try
		{
			bool reuseInput = tileBuffer is { PoolActive: true } && !VulkanActive && c == 3 &&
				w <= 528 && h <= 528 && (_tileInput == 0 || _tileShape == (w, h));
			num = reuseInput && _tileInput != 0 ? _tileInput : NcnnNative.ncnn_mat_create_3d(w, h, c, IntPtr.Zero);
			if (num == IntPtr.Zero)
			{
				throw new InvalidOperationException("ncnn_mat_create_3d 失败");
			}
			if (reuseInput)
			{
				_tileShape = (w, h);
				_tileInput = num;
			}
			WriteMat(num, nchw, w, h, c);
			num2 = NcnnNative.ncnn_extractor_create(net);
			if (num2 == IntPtr.Zero)
			{
				throw new InvalidOperationException("ncnn_extractor_create 失败");
			}
			int num3 = NcnnNative.ncnn_extractor_input(num2, _inName, num);
			if (num3 != 0)
			{
				throw new InvalidOperationException($"ncnn_extractor_input 失败({num3})");
			}
			int num4 = NcnnNative.ncnn_extractor_extract(num2, _outName, out mat);
			if (num4 != 0 || mat == IntPtr.Zero)
			{
				throw new InvalidOperationException($"ncnn_extractor_extract 失败({num4})");
			}
			return ReadMat(mat, out outW, out outH, out outC, tileBuffer: tileBuffer);
		}
		finally
		{
			if (num2 != IntPtr.Zero)
			{
				NcnnNative.ncnn_extractor_destroy(num2);
			}
			if (num != IntPtr.Zero && num != _tileInput)
			{
				NcnnNative.ncnn_mat_destroy(num);
			}
			if (mat != IntPtr.Zero)
			{
				NcnnNative.ncnn_mat_destroy(mat);
			}
		}
	}

	internal static void EnsureWarpLoadedForCache()
	{
		try
		{
			EnsureWarpLoaded();
		}
		catch
		{
		}
	}

	private static void EnsureWarpLoaded()
	{
		lock (WarpLoadGate) LoadWarpLocked();
	}

	private static void LoadWarpLocked()
	{
		if (_warpRegister != IntPtr.Zero)
		{
			return;
		}
		nint handle = NativeLibrary.Load("librifewarp.so");
		try
		{
			nint register = NativeLibrary.GetExport(handle, "rife_warp_register");
			NativeLibrary.TryGetExport(handle, "rife_warp_set_threads", out _warpSetThreads);
			NativeLibrary.TryGetExport(handle, "rife_warp_get_stats", out _warpGetStats);
			NativeLibrary.TryGetExport(handle, "rife_warp_build_tag", out _warpBuildTag);
			NativeLibrary.TryGetExport(handle, "rife_warp_reset_stats", out _warpReset);
			_warpRegister = register;
		}
		catch
		{
			_warpSetThreads = _warpGetStats = _warpBuildTag = _warpReset = 0;
			NativeLibrary.Free(handle);
			throw;
		}
	}

	private static void RegisterRifeWarp(nint net, int threads)
	{
		try
		{
			EnsureWarpLoaded();
		}
		catch (Exception ex)
		{
			throw new InvalidOperationException("librifewarp.so 加载失败: " + ex.Message, ex);
		}
		if (_warpRegister == IntPtr.Zero)
		{
			throw new InvalidOperationException("librifewarp.so 缺 rife_warp_register:补帧模型加载不了");
		}
		try
		{
			if (_warpSetThreads != IntPtr.Zero)
			{
				Marshal.GetDelegateForFunctionPointer<SetThreadsFn>(_warpSetThreads)(Math.Max(1, threads));
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("补帧 warp 层设线程数失败(不影响正确性,退串行):" + ex.GetType().Name);
		}
		int num = Marshal.GetDelegateForFunctionPointer<RegisterFn>(_warpRegister)(net);
		if (num != 0)
		{
			throw new InvalidOperationException($"rife_warp_register 失败({num}):补帧缺 rife.Warp 层,模型加载不了");
		}
	}

	public static void ResetWarpStats()
	{
		if (_warpReset == IntPtr.Zero)
		{
			return;
		}
		try
		{
			Marshal.GetDelegateForFunctionPointer<ResetFn>(_warpReset)();
		}
		catch
		{
		}
	}

	public static string? WarpStatsLine(double interpMs = 0.0)
	{
		if (_warpGetStats == IntPtr.Zero)
		{
			return null;
		}
		nint num = IntPtr.Zero;
		try
		{
			num = Marshal.AllocHGlobal(20);
			Marshal.GetDelegateForFunctionPointer<GetStatsFn>(_warpGetStats)(num, num + 4, num + 8, num + 12, num + 16);
			uint num2 = (uint)Marshal.ReadInt32(num);
			uint value = (uint)Marshal.ReadInt32(num + 4);
			uint num3 = (uint)Marshal.ReadInt32(num + 8);
			uint num4 = (uint)Marshal.ReadInt32(num + 12);
			if (num2 == 0)
			{
				return "RIFE 采样层未记录 CPU 调用";
			}
			double num5 = (double)num3 / 1000.0;
			return $"warp 层(RIFE 采样):{num2} 次 · 并行 {value} 次 · {num5:0.##} ms" + ((interpMs > 0.0) ? $"(占补帧 {num5 * 100.0 / interpMs:0.#}%)" : "") + (num4 > 0 ? $" · 采样约 {num4} MP" : "");
		}
		catch (Exception ex)
		{
			AppDebug.Log("读 warp 层计数失败:" + ex.GetType().Name);
			return null;
		}
		finally
		{
			if (num != IntPtr.Zero)
			{
				Marshal.FreeHGlobal(num);
			}
		}
	}

	public static string? WarpBuildTag()
	{
		if (_warpBuildTag == IntPtr.Zero)
		{
			return null;
		}
		try
		{
			return Marshal.PtrToStringAnsi(Marshal.GetDelegateForFunctionPointer<BuildTagFn>(_warpBuildTag)());
		}
		catch
		{
			return null;
		}
	}

	private static void ValidateInput(float[] data, int w, int h, int c)
	{
		if (w <= 0 || h <= 0 || c <= 0 || w > data.Length / h / c)
			throw new ArgumentException("ncnn 输入尺寸或缓冲区长度无效");
	}

	private static void WriteMat(nint mat, float[] nchw, int w, int h, int c)
	{
		nint num = NcnnNative.ncnn_mat_get_data(mat);
		if (num == IntPtr.Zero)
		{
			throw new InvalidOperationException("输入 Mat 取不到数据指针");
		}
		long num2 = (long)NcnnNative.ncnn_mat_get_cstep(mat);
		int num3 = checked(w * h);
		if (w <= 0 || h <= 0 || c <= 0 || num2 < num3 || nchw.Length < checked(num3 * c))
			throw new InvalidOperationException("ncnn 输入尺寸或通道步长异常");
		if (num2 == num3)
		{
			Marshal.Copy(nchw, 0, num, checked(num3 * c));
			return;
		}
		for (int i = 0; i < c; i++)
		{
			Marshal.Copy(nchw, i * num3, num + checked((nint)(i * num2 * 4)), num3);
		}
	}

	private float[] ReadMat(nint mat, out int ow, out int oh, out int oc, float[]? reuse = null, VideoTileBuffer? tileBuffer = null)
	{
		ow = (oh = (oc = 0));
		nint dst = IntPtr.Zero;
		try
		{
			nint mat2 = mat;
			if (NcnnNative.ncnn_mat_get_elempack(mat) != 1)
			{
				NcnnNative.ncnn_convert_packing(mat, out dst, 1, _opt);
				if (dst == IntPtr.Zero)
				{
					throw new InvalidOperationException($"输出是打包布局(elempack={NcnnNative.ncnn_mat_get_elempack(mat)})且解包失败");
				}
				mat2 = dst;
			}
			ow = NcnnNative.ncnn_mat_get_w(mat2);
			oh = NcnnNative.ncnn_mat_get_h(mat2);
			oc = NcnnNative.ncnn_mat_get_c(mat2);
			int num = NcnnNative.ncnn_mat_get_elempack(mat2);
			ulong num2 = NcnnNative.ncnn_mat_get_elemsize(mat2);
			ulong num3 = NcnnNative.ncnn_mat_get_cstep(mat2);
			nint num4 = NcnnNative.ncnn_mat_get_data(mat2);
			if (num4 == IntPtr.Zero)
			{
				throw new InvalidOperationException("输出在 GPU 上且 C API 无 download 接口(取不到数据)");
			}
			if (num != 1 || num2 != 4)
			{
				throw new InvalidOperationException($"输出不是紧凑 fp32(elempack={num}, elemsize={num2})");
			}
			int num5 = checked(ow * oh);
			if (ow <= 0 || oh <= 0 || oc <= 0 || num3 < (ulong)num5)
				throw new InvalidOperationException("ncnn 输出尺寸或通道步长异常");
			int length = checked(num5 * oc);
			float[] array = tileBuffer?.Acquire(length) ?? (reuse?.Length == length ? reuse : new float[length]);
			if (num3 == (ulong)num5)
			{
				Marshal.Copy(num4, array, 0, length);
			}
			else
			{
				for (int i = 0; i < oc; i++)
				{
					Marshal.Copy(num4 + checked((nint)((long)i * (long)num3 * 4)), array, i * num5, num5);
				}
			}
			return array;
		}
		finally
		{
			if (dst != IntPtr.Zero)
			{
				NcnnNative.ncnn_mat_destroy(dst);
			}
		}
	}

	public float[] RunMulti(string[] names, float[][] data, int[] w, int[] h, int[] c, out int outW, out int outH, out int outC, float[]? reuse = null)
	{
		if (names.Length == 0 || names.Length != data.Length || names.Length != w.Length ||
			names.Length != h.Length || names.Length != c.Length)
			throw new ArgumentException("ncnn 输入列表长度不匹配");
		for (int i = 0; i < names.Length; i++)
		{
			if (string.IsNullOrEmpty(names[i])) throw new ArgumentException("ncnn 输入名称为空");
			ValidateInput(data[i], w[i], h[i], c[i]);
		}
		lock (_runLock)
		{
			int width = 0, height = 0, channels = 0;
			var output = JobMetrics.Infer(VulkanActive ? "RIFE Vulkan" : "RIFE CPU", w[0], h[0],
				() => InferenceThread.Invoke(() => RunMultiCore(names, data, w, h, c, out width, out height, out channels, reuse)));
			(outW, outH, outC) = (width, height, channels);
			return output;
		}
	}

	private float[] RunMultiCore(string[] names, float[][] data, int[] w, int[] h, int[] c, out int outW, out int outH, out int outC, float[]? reuse = null)
	{
		outW = (outH = (outC = 0));
		nint net = _net;
		if (net == IntPtr.Zero)
		{
			throw new ObjectDisposedException("NcnnNet");
		}
		nint[] array = new nint[names.Length];
		nint mat = IntPtr.Zero;
		nint num = IntPtr.Zero;
		try
		{
			for (int i = 0; i < names.Length; i++)
			{
				array[i] = ((c[i] <= 1 && h[i] <= 1) ? NcnnNative.ncnn_mat_create_1d(w[i], IntPtr.Zero) : NcnnNative.ncnn_mat_create_3d(w[i], h[i], c[i], IntPtr.Zero));
				if (array[i] == IntPtr.Zero)
				{
					throw new InvalidOperationException("创建输入 Mat 失败: " + names[i]);
				}
				WriteMat(array[i], data[i], w[i], h[i], c[i]);
			}
			num = NcnnNative.ncnn_extractor_create(net);
			if (num == IntPtr.Zero)
			{
				throw new InvalidOperationException("ncnn_extractor_create 失败");
			}
			for (int j = 0; j < names.Length; j++)
			{
				int num2 = NcnnNative.ncnn_extractor_input(num, names[j], array[j]);
				if (num2 != 0)
				{
					throw new InvalidOperationException($"ncnn_extractor_input({names[j]}) 失败({num2})");
				}
			}
			int num3 = NcnnNative.ncnn_extractor_extract(num, _outName, out mat);
			if (num3 != 0 || mat == IntPtr.Zero)
			{
				throw new InvalidOperationException($"ncnn_extractor_extract 失败({num3})");
			}
			return ReadMat(mat, out outW, out outH, out outC, reuse);
		}
		finally
		{
			if (num != IntPtr.Zero)
			{
				NcnnNative.ncnn_extractor_destroy(num);
			}
			for (int k = 0; k < array.Length; k++)
			{
				if (array[k] != IntPtr.Zero)
				{
					NcnnNative.ncnn_mat_destroy(array[k]);
				}
			}
			if (mat != IntPtr.Zero)
			{
				NcnnNative.ncnn_mat_destroy(mat);
			}
		}
	}

	public void Dispose()
	{
		// 与推理共用一把锁:即使调用方算错了"net 已没人用",也不会在推理中把 net 销毁(原生 use-after-free)。
		lock (_runLock)
		{
			if (_net != IntPtr.Zero)
			{
				try
				{
					InferenceThread.Invoke(() =>
					{
						try
						{
							if (_tileInput != 0) NcnnNative.ncnn_mat_destroy(_tileInput);
						}
						finally
						{
							_tileInput = 0;
							NcnnNative.ncnn_net_destroy(_net);
						}
						return true;
					});
				}
				catch
				{
				}
				_net = IntPtr.Zero;
			}
		}
	}
}
