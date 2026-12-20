using System;
using Microsoft.Maui.Devices;

namespace ALHProMobile.Services;

public static class ScreenKeeper
{
	private static int _depth;

	public static void Begin()
	{
		_depth++;
		if (_depth > 1)
		{
			AppDebug.Log($"已有亮屏请求生效中,本次仅累加计数(当前 {_depth} 个任务)");
			return;
		}
		try
		{
			bool keepScreenOn = AppSettings.KeepScreenOn;
			DeviceDisplay.Current.KeepScreenOn = keepScreenOn;
			if (keepScreenOn)
			{
				AppDebug.Log("已开启处理期间保持亮屏");
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("保持亮屏设置失败(不影响处理): " + ex.Message);
		}
	}

	public static void End()
	{
		if (_depth > 0)
		{
			_depth--;
		}
		if (_depth > 0)
		{
			return;
		}
		try
		{
			DeviceDisplay.Current.KeepScreenOn = false;
		}
		catch
		{
		}
	}
}
