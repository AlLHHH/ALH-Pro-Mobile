using System;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

internal static class NcnnCpu
{
	private static readonly object _gate = new object();

	private static volatile bool _tried;

	private static int _big = -1;

	private static int _emulatorVulkan = -1;
	private static readonly object VulkanGate = new();
	private static Task<int>? _discovery;
	private static long _deadline;
	private static bool _reportedTimeout;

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

	// Enumerating devices touches the vendor loader, but performs no model
	// inference or OpenMP work. Never queue it ahead of CPU inference.
	private static int DiscoverVulkan()
	{
		try
		{
			NativeProbe.RequireNcnn();
			return NcnnNative.ncnn_get_gpu_count();
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ Vulkan 设备探测失败：" + ex.GetType().Name);
			return -1;
		}
	}

	private static Task<int> StartDiscovery()
	{
		// Caller holds VulkanGate. Only one deadline, including batch warmup.
		if (_discovery != null) return _discovery;
		_deadline = Environment.TickCount64 + 1500;
		_reportedTimeout = false;
		return _discovery = Task.Factory.StartNew(DiscoverVulkan, CancellationToken.None,
			TaskCreationOptions.LongRunning, TaskScheduler.Default);
	}

	internal static void WarmupVulkan()
	{
		if (!IsEmulatorVulkanBlocked)
			lock (VulkanGate) StartDiscovery();
	}

	internal static (int Count, bool Started, bool Pending, bool TimedOut) VulkanSnapshot()
	{
		if (IsEmulatorVulkanBlocked) return (0, true, false, false);
		lock (VulkanGate)
		{
			if (_discovery == null) return (-1, false, false, false);
			if (_discovery.IsCompleted)
				return (_discovery.IsCompletedSuccessfully ? _discovery.Result : -1, true, false, false);
			bool late = Environment.TickCount64 >= _deadline;
			return (-1, true, !late, late);
		}
	}

	public static int CachedVulkanDeviceCount => VulkanSnapshot().Count;

	internal static void ResetVulkanDeviceCount()
	{
		lock (VulkanGate)
			if (_discovery is { IsCompleted: true }) _discovery = null;
	}

	public static int VulkanDeviceCount(CancellationToken ct = default)
	{
		ct.ThrowIfCancellationRequested();
		if (IsEmulatorVulkanBlocked) return 0;
		Task<int> task;
		int wait;
		lock (VulkanGate)
		{
			task = StartDiscovery();
			wait = (int)Math.Max(0L, _deadline - Environment.TickCount64);
		}
		if (task.IsCompleted || task.Wait(wait, ct)) return task.GetAwaiter().GetResult();
		lock (VulkanGate)
		{
			if (_reportedTimeout || _discovery != task) return -1;
			_reportedTimeout = true;
		}
		AppDebug.Log("⚠ Vulkan 探测超过 1.5 秒，先使用其他后端，探测结果返回后可复用");
		return -1;
	}
}
