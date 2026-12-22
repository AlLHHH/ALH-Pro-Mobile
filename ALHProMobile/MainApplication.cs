using System;
using ALHProMobile.Services;
using Android.App;
using Android.Runtime;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace ALHProMobile;

[Application]
public class MainApplication : MauiApplication
{
	public MainApplication(nint handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
		try
		{
			NcnnEnv.Ensure();
		}
		catch
		{
		}
		try
		{
			CrashCatcher.Install();
		}
		catch
		{
		}
	}

	protected override MauiApp CreateMauiApp()
	{
		return MauiProgram.CreateMauiApp();
	}

	public override void OnTrimMemory(Android.Content.TrimMemory level)
	{
		base.OnTrimMemory(level);
		MemoryGuard.NotifyTrim((int)level);
	}

	public override void OnLowMemory()
	{
		base.OnLowMemory();
		MemoryGuard.NotifyTrim(80);
	}

	public override void OnCreate()
	{
		try
		{
			CrashCatcher.Install();
		}
		catch
		{
		}
		try
		{
			base.OnCreate();
		}
		catch (Exception ex)
		{
			try
			{
				CrashCatcher.Record("MainApplication.OnCreate(base.OnCreate)", ex);
			}
			catch
			{
			}
			throw;
		}
	}
}
