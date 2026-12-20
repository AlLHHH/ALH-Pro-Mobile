using System;

namespace ALHProMobile.Services;

internal static class NcnnCpu
{
	private static readonly object _gate = new object();

	private static bool _tried;

	private static int _big = -1;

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
