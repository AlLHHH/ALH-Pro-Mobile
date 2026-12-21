using Android.App;
using Android.Content;

namespace ALHProMobile.Services;

internal static class MemoryGuard
{
	// Native heaps do not count towards the managed heap limit. Leave the system low-memory reserve untouched.
	internal static void Require(long estimate, string stage)
	{
		var manager = Android.App.Application.Context.GetSystemService(Context.ActivityService) as ActivityManager;
		if (manager == null) return;
		using var info = new ActivityManager.MemoryInfo();
		manager.GetMemoryInfo(info);
		long available = info.AvailMem - info.Threshold;
		if (info.LowMemory || (info.AvailMem > 0 && available < estimate) ||
			(!Environment.Is64BitProcess && estimate > (640L << 20)))
			throw new InvalidOperationException($"{stage}预计需要 {estimate >> 20} MB，当前内存不足，请降低分辨率或关闭其他应用");
	}
}
