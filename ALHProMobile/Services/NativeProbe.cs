using System;
using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

internal static class NativeProbe
{
	private static int _ncnn = -1;

	private static int _alh = -1;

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
	private static bool _envReady;

	[DllImport("libc", SetLastError = true)]
	private static extern int setenv(string name, string value, int overwrite);

	private static void PrepareEnv()
	{
		if (_envReady) return;
		_envReady = true;
		int cores = Math.Max(1, Environment.ProcessorCount);
		string[] names = new string[4] { "KMP_AFFINITY", "OMP_NUM_THREADS", "OMP_PROC_BIND", "KMP_BLOCKTIME" };
		string[] vals = new string[4] { "disabled", cores.ToString(), "false", "0" };
		for (int i = 0; i < names.Length; i++)
		{
			try { setenv(names[i], vals[i], 1); } catch { }
		}
	}

	private static bool Check(string name, ref int state, string? requiredExport)
	{
		if (state >= 0)
		{
			return state == 0;
		}
		PrepareEnv();
		bool flag;
		try
		{
			flag = NativeLibrary.TryLoad(name, typeof(NativeProbe).Assembly, null, out var handle);
			if (flag && handle != IntPtr.Zero)
			{
				// 只加载成功还不够:换库时曾出现过符号缺失,这里顺手确认关键导出能否解析。
				if (requiredExport != null && !NativeLibrary.TryGetExport(handle, requiredExport, out _))
				{
					flag = false;
				}
				NativeLibrary.Free(handle);
			}
		}
		catch
		{
			flag = false;
		}
		state = ((!flag) ? 1 : 0);
		AppDebug.Log(flag ? ("原生库 " + name + ": 可用") : $"⚠ 原生库 {name}: 这个 ABI({Abi})的包里没有对应的 .so{(requiredExport == null ? "" : " 或缺少 " + requiredExport + " 导出")},相关功能直接停用");
		return flag;
	}
}
