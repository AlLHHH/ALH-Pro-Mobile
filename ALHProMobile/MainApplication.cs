using System;
using ALHProMobile.Services;
using Android.App;
using Android.Runtime;
#if FLUTTER_UI
using ApplicationBase = Android.App.Application;
#else
using ApplicationBase = Microsoft.Maui.MauiApplication;
using Microsoft.Maui.Hosting;
#endif

namespace ALHProMobile;

[Application]
public class MainApplication : ApplicationBase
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

#if !FLUTTER_UI
	protected override MauiApp CreateMauiApp()
	{
		return MauiProgram.CreateMauiApp();
	}
#endif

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
#if FLUTTER_UI
			FlutterHostApp.Initialize(this);
#endif
		}
		catch (Exception ex)
		{
			try
			{
				CrashCatcher.Record("MainApplication.OnCreate", ex);
			}
			catch
			{
			}
			throw;
		}
	}
}
