using System;
using System.Threading;

namespace ALHProMobile.Services;

internal static class NcnnCpu
{
	private static readonly object _gate = new object();

	private static volatile bool _tried;

	private static int _big = -1;

	private static int _emulatorVulkan = -1;
	private static volatile int _deviceCount = -1;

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
			try
			{
				NativeProbe.RequireNcnn();
				_big = NcnnNative.ncnn_get_physical_big_cpu_count();
				_tried = true;
				AppDebug.LogD("[ncnn] " + $"核数 总{NcnnNative.ncnn_get_cpu_count()} 大核{NcnnNative.ncnn_get_big_cpu_count()}" + $"(物理{_big}) · 线程调度由系统管理");
			}
			catch (Exception ex)
			{
				_tried = true;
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

	/// <summary>非阻塞读取已缓存的 Vulkan 设备数（-1 表示尚未探测完成）。</summary>
	public static int CachedVulkanDeviceCount => IsEmulatorVulkanBlocked ? 0 : _deviceCount;

	// Only called from the idle backend-cache reset. Leave discovery to a job.
	internal static void ResetVulkanDeviceCount() => _deviceCount = -1;

	public static int VulkanDeviceCount()
	{
		if (IsEmulatorVulkanBlocked) return 0;
		int count = _deviceCount;
		if (count >= 0) return count;
		try
		{
			NativeProbe.RequireNcnn();
			return InferenceThread.Invoke(() =>
			{
				if (_deviceCount < 0) _deviceCount = NcnnNative.ncnn_get_gpu_count();
				return _deviceCount;
			});
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ ncnn Vulkan 设备数读取失败:" + ex.Message.Split('\n')[0]);
			return -1;
		}
	}
}
