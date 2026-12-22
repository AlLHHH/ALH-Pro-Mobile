using System;

	using System.Threading;

namespace ALHProMobile.Services;

internal static class NcnnCpu
{
	private static readonly object _gate = new object();

	private static bool _tried;

	private static int _big = -1;

	private static int _emulatorVulkan = -1;

	/// <summary>
	/// Android 模拟器上的 ncnn Vulkan 已知不稳定（SwiftShader/透传驱动会在建网/推理时挂起甚至带崩模拟器进程，
	/// 见 ACCEL_PLAN.md）。真机不受影响；模拟器上统一安全回退 CPU，绝不允许把模拟器探针挂死/闪退。
	/// </summary>
	public static bool IsEmulatorVulkanBlocked
	{
		get
		{
			int cached = Volatile.Read(ref _emulatorVulkan);
			if (cached >= 0)
			{
				return cached == 1;
			}
			bool blocked;
			try
			{
				string combined = ((Android.OS.Build.Fingerprint ?? "") + "|" + (Android.OS.Build.Model ?? "") + "|" + (Android.OS.Build.Hardware ?? "") + "|" + (Android.OS.Build.Product ?? "") + "|" + (Android.OS.Build.Device ?? "") + "|" + (Android.OS.Build.Brand ?? "")).ToLowerInvariant();
				blocked = combined.Contains("generic") || combined.Contains("ranchu") || combined.Contains("goldfish") || combined.Contains("emulator") || combined.Contains("sdk_gphone") || combined.Contains("vbox") || combined.Contains("qemu");
			}
			catch
			{
				blocked = false;
			}
			Interlocked.Exchange(ref _emulatorVulkan, blocked ? 1 : 0);
			return blocked;
		}
	}

	public static void EnsureProbed()
	{
		if (_tried)
		{
			return;
		}
		lock (_gate)
		{
			if (_tried)
			{
				return;
			}
			_tried = true;
			try
			{
				_big = NcnnNative.ncnn_get_physical_big_cpu_count();
				AppDebug.LogD("[ncnn] " + $"核数 总{NcnnNative.ncnn_get_cpu_count()} 大核{NcnnNative.ncnn_get_big_cpu_count()}" + $"(物理{_big}) · 亲和交给系统(绑核已删,见 NcnnCpu 说明)");
			}
			catch (Exception ex)
			{
				AppDebug.Log("⚠ ncnn 核数读取失败(按系统默认线程数继续执行):" + ex.Message.Split('\n')[0]);
			}
		}
	}

	public static int PhysicalBigCores()
	{
		EnsureProbed();
		if (_big <= 0)
		{
			return -1;
		}
		return _big;
	}

	public static int VulkanDeviceCount()
	{
		try
		{
			return NcnnNative.ncnn_get_gpu_count();
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ ncnn Vulkan 设备数读取失败:" + ex.Message.Split('\n')[0]);
			return -1;
		}
	}
}
