using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal static class NativeProbe
{
	private static int _ncnn = -1;

	private static int _alh = -1;

	private static int _npuBridge = -1;

	private static readonly object ProbeGate = new();
	private static Task<(NpuRuntimeKind Kind, string Detail)>? _probe;
	private static long _probeDeadline;

	internal static string NativeLibraryDir
	{
		get
		{
			try
			{
				return Android.App.Application.Context?.ApplicationInfo?.NativeLibraryDir ?? "";
			}
			catch
			{
				return "";
			}
		}
	}

	public static bool HasNpuBridge => Check("alhnpu", ref _npuBridge, "alh_npu_probe_ex");

	public static bool HasNpu => ProbeNpu().Kind != NpuRuntimeKind.None;

	internal static bool HasNpuForJob(CancellationToken ct, bool manualNpu = false) => ProbeNpu(ct, manualNpu).Kind != NpuRuntimeKind.None;

	internal static bool NpuProbeOverdue
	{
		get
		{
			lock (ProbeGate) return _probe is { IsCompleted: false } && Environment.TickCount64 >= _probeDeadline;
		}
	}

	public static bool HasQnnNpu => HasNpu;

	internal static NpuRuntimeKind ActiveNpuKind => TryGetNpuSnapshot().Kind;

	internal static string ActiveNpuLabel => NpuPolicy.RuntimeLabel(ActiveNpuKind);

	public static string NpuStatusDetail => TryGetNpuSnapshot().Detail;

	// A driver can terminate the process even on a worker. Resetting the
	// preferences only invalidates completed work and never loads a driver.
	public static void ResetNpuProbe()
	{
		lock (ProbeGate)
		{
			if (_probe is { IsCompleted: true }) _probe = null;
		}
	}

	/// <summary>自动批处理按需探测，复用仍在运行的任务。</summary>
	public static void WarmupNpuProbeAsync()
	{
		lock (ProbeGate) GetOrStartProbeLocked(manualNpu: false);
	}

	private static Task<(NpuRuntimeKind Kind, string Detail)>? GetOrStartProbeLocked(bool manualNpu)
	{
		// 先恢复旧记录，手动重试也不覆盖上一轮未恢复的标记。
		if (UpscaleNpuWatch.IsCrashBlocked() && !manualNpu) return null;
		if (_probe != null) return _probe;
		_probeDeadline = Environment.TickCount64 + 1500;
		return _probe = Task.Factory.StartNew(ProbeNpuCore, CancellationToken.None,
			TaskCreationOptions.LongRunning, TaskScheduler.Default);
	}

	/// <summary>非阻塞读取当前 NPU 探测快照，供冷启动 init 与轮询 status 使用。</summary>
	public static (bool Ready, NpuRuntimeKind Kind, string Detail, bool Pending) TryGetNpuSnapshot()
	{
		Task<(NpuRuntimeKind Kind, string Detail)>? task;
		lock (ProbeGate)
		{
			task = _probe;
		}
		if (task == null) return (false, NpuRuntimeKind.None, "尚未检测 NPU", false);
		if (!task.IsCompleted)
			return (false, NpuRuntimeKind.None, "NPU 驱动探测中…", true);
		if (!task.IsCompletedSuccessfully)
			return (true, NpuRuntimeKind.None, "NPU 检测失败", false);
		var res = task.GetAwaiter().GetResult();
		return (true, res.Kind, res.Detail, false);
	}

	// One in-flight native probe, even if the driver stalls. All callers share
	// the deadline and can observe late completion without unloading the driver.
	private static (NpuRuntimeKind Kind, string Detail) ProbeNpu(CancellationToken ct = default, bool manualNpu = false)
	{
		ct.ThrowIfCancellationRequested();
		Task<(NpuRuntimeKind Kind, string Detail)> task;
		int wait;
		lock (ProbeGate)
		{
			var current = GetOrStartProbeLocked(manualNpu);
			if (current == null) return (NpuRuntimeKind.None, "上次 NPU 中断，自动模式暂用 GPU/CPU");
			task = current;
			wait = (int)Math.Max(0L, _probeDeadline - Environment.TickCount64);
		}
		if (!task.IsCompleted && (wait == 0 || !task.Wait(wait, ct)))
			return (NpuRuntimeKind.None, "NPU 驱动探测仍在后台进行，暂用 GPU/CPU");
		return task.GetAwaiter().GetResult();
	}

	private static (NpuRuntimeKind Kind, string Detail) ProbeNpuCore()
	{
		try
		{
			if (NcnnCpu.IsEmulatorVulkanBlocked)
				return (NpuRuntimeKind.None, "模拟器不支持 NPU，使用 CPU");
			// 先用系统公开的芯片信息过滤，避免麒麟及旧天玑进入驱动探测或 NNAPI 回退。
			int api = (int)Android.OS.Build.VERSION.SdkInt;
			string soc = api >= 31 ? $"{Android.OS.Build.SocManufacturer} {Android.OS.Build.SocModel}" : "";
			string hw = Android.OS.Build.Hardware, board = Android.OS.Build.Board;
			if (NpuPolicy.IsKirinProbeBlocked(soc, hw, board))
			{
				const string reason = "麒麟兼容模式，跳过 NPU 探测，使用 GPU/CPU";
				AppDebug.Log(reason);
				return (NpuRuntimeKind.None, reason);
			}
			if (NpuPolicy.IsMediaTekHardware(soc, hw, board) && !NpuPolicy.IsMediaTekLiteRtEligible(api, soc, hw, board))
				return (NpuRuntimeKind.None, "旧天玑或 Android 12 及以下联发科平台已禁用 NPU，改用 GPU/CPU");
			// 标记归实际工作线程所有，等待方取消或超时不会提前解除。
			using var watch = new UpscaleNpuWatch(UpscaleNpuWatch.ProbeKey);
			if (!HasNpuBridge)
				return (NpuRuntimeKind.None, $"当前 ABI({Abi})未携带 libalhnpu.so 桥接库");
			string dir = NativeLibraryDir;
			byte[] info = new byte[512];
			int ok = NpuNative.alh_npu_probe_ex(dir, out int kindRaw, info, info.Length);
			string msg = NpuNet.ReadUtf8Z(info);
			NpuRuntimeKind kind = (ok == 1 && Enum.IsDefined(typeof(NpuRuntimeKind), kindRaw))
				? (NpuRuntimeKind)kindRaw
				: NpuRuntimeKind.None;
			string detail = msg.Length > 0 ? msg : (kind != NpuRuntimeKind.None ? $"可用（{NpuPolicy.RuntimeLabel(kind)}）" : "不可用");
			AppDebug.Log(kind != NpuRuntimeKind.None ? ("NPU: " + detail) : ("NPU 未启用: " + detail));
			return (kind, detail);
		}
		catch (Exception ex)
		{
			return (NpuRuntimeKind.None, "探测异常: " + ex.GetType().Name);
		}
	}

	public static string Abi
	{
		get
		{
			Architecture processArchitecture = RuntimeInformation.ProcessArchitecture;
			return processArchitecture switch
			{
				Architecture.Arm64 => "arm64-v8a", 
				Architecture.Arm => "armeabi-v7a", 
				Architecture.X64 => "x86_64", 
				Architecture.X86 => "x86", 
				_ => processArchitecture.ToString().ToLowerInvariant(), 
			};
		}
	}

	public static bool HasNcnn => Check("ncnn", ref _ncnn, null);

	// The app extracts its native libraries. Don't dlopen an optional engine
	// merely to populate the picker. VideoService still verifies the export
	// before use and falls back to RIFE if loading fails.
	internal static bool AlhInstalled
	{
		get
		{
			int status = Volatile.Read(ref _alh);
			if (status >= 0) return status == 0;
			var dir = NativeLibraryDir;
			return dir.Length != 0 && System.IO.File.Exists(System.IO.Path.Combine(dir, "libalhift.so"));
		}
	}

	/// <summary>
	/// ALH Frame 原生库是否真的可用:能加载 libalhift.so **且**能解析 alh_build_tag 导出。
	/// 只探测一次并缓存结果(结果只可能是"这个 ABI 包里没有/装错了"),全程不抛未捕获异常,
	/// 供 UI 在开始前禁用引擎、以及 VideoService 一次性回退 RIFE 使用。
	/// </summary>
	public static bool HasAlh => Check("alhift", ref _alh, "alh_build_tag");

	public static bool Ready(out string why)
	{
		if (!HasNcnn)
		{
			why = "这台设备(" + Abi + ")没有对应的 AI 库,超分与补帧用不了";
			return false;
		}
		why = "";
		return true;
	}

	public static void RequireNcnn()
	{
		if (!HasNcnn)
		{
			throw new InvalidOperationException("本机 ncnn 库加载不了(" + Abi + "),超分用不了");
		}
	}

	public static void RequireAlh()
	{
		if (!HasAlh)
		{
			throw new InvalidOperationException("本机 ALH Frame 库加载不了(" + Abi + "),补帧用不了");
		}
	}

	/// <summary>ncnn 里的 OpenMP 运行时在 x86_64 模拟器上会 __kmp_debug_assert 直接 abort
	/// (__kmp_affinity_initialize:拿不到 CPU 亲和性拓扑)。必须在**第一次并行区**之前把这些
	/// 环境开关设好:关掉亲和性绑定、把线程数钉在可用核数以内。</summary>
	private static readonly Lazy<bool> EnvReady = new(PrepareEnv);

	[DllImport("libc", SetLastError = true)]
	private static extern int setenv(string name, string value, int overwrite);

	private static bool PrepareEnv()
	{
		int cores = Math.Max(1, Environment.ProcessorCount);
		string[] names = new string[4] { "KMP_AFFINITY", "OMP_NUM_THREADS", "OMP_PROC_BIND", "KMP_BLOCKTIME" };
		string[] vals = new string[4] { "disabled", cores.ToString(), "false", "0" };
		for (int i = 0; i < names.Length; i++)
		{
			try { setenv(names[i], vals[i], 1); } catch { }
		}
		return true;
	}

	private static bool Check(string name, ref int state, string? requiredExport)
	{
		if (Volatile.Read(ref state) >= 0)
		{
			return state == 0;
		}
		_ = EnvReady.Value;
		bool flag;
		try
		{
			flag = NativeLibrary.TryLoad(name, typeof(NativeProbe).Assembly, null, out var handle);
			if (flag && handle != IntPtr.Zero)
			{
				// 只加载成功还不够:换库时曾出现过符号缺失,这里顺手确认关键导出能否解析。
				try { flag = requiredExport == null || NativeLibrary.TryGetExport(handle, requiredExport, out _); }
				finally { NativeLibrary.Free(handle); }
			}
		}
		catch
		{
			flag = false;
		}
		Volatile.Write(ref state, flag ? 0 : 1);
		AppDebug.Log(flag ? ("原生库 " + name + ": 可用") : $"⚠ 原生库 {name}: 这个 ABI({Abi})的包里没有对应的 .so{(requiredExport == null ? "" : " 或缺少 " + requiredExport + " 导出")},相关功能直接停用");
		return flag;
	}
}
