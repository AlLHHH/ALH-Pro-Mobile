using System;
using System.Text;
using ALHProMobile.Services;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Java.Lang;
using Microsoft.Maui;

namespace ALHProMobile;

[Activity(Theme = "@style/ALH.MainActivity", Icon = "@mipmap/appicon", RoundIcon = "@mipmap/appicon_round", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = (ConfigChanges.Density | ConfigChanges.Orientation | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode))]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		try
		{
			base.OnCreate(savedInstanceState);
		}
		catch (System.Exception ex)
		{
			try
			{
				CrashCatcher.Record("MainActivity.OnCreate(base.OnCreate)", ex);
			}
			catch
			{
			}
			throw;
		}
		try
		{
			CrashCatcher.ShowLastCrashIfAny();
		}
		catch
		{
		}
		try
		{
			if (Build.VERSION.SdkInt >= BuildVersionCodes.Lollipop)
			{
				Android.Graphics.Color color = Android.Graphics.Color.ParseColor("#0E0F11");
				((Activity)(object)this).Window.SetStatusBarColor(color);
				if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
				{
					((Activity)(object)this).Window.SetNavigationBarColor(color);
					try
					{
						Class[] array = new Class[1] { Java.Lang.Boolean.Type };
						Java.Lang.Object[] array2 = new Java.Lang.Object[1] { Java.Lang.Boolean.False };
						((Activity)(object)this).Window.Class.GetMethod("setNavigationBarContrastEnforced", array)?.Invoke(((Activity)(object)this).Window, array2);
					}
					catch
					{
					}
				}
				if (OperatingSystem.IsAndroidVersionAtLeast(30))
				{
					((Activity)(object)this).Window.InsetsController?.SetSystemBarsAppearance(0, 24);
				}
				else if (OperatingSystem.IsAndroidVersionAtLeast(26))
				{
					SystemUiFlags systemUiFlags = ((Activity)(object)this).Window.DecorView.SystemUiFlags;
					systemUiFlags &= ~(SystemUiFlags.LightNavigationBar | SystemUiFlags.LightStatusBar);
					((Activity)(object)this).Window.DecorView.SystemUiFlags = systemUiFlags;
				}
			}
			((Activity)(object)this).Window?.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.ParseColor("#0E0F11")));
		}
		catch (System.Exception ex2)
		{
			try
			{
				CrashCatcher.Record("MainActivity.OnCreate(状态栏配色)", ex2, markPending: false);
			}
			catch
			{
			}
		}
		try
		{
			((Activity)(object)this).Window?.DecorView?.Post(delegate
			{
				try
				{
					AppDebug.LogD("[窗口] " + WindowProbe());
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}

	private string WindowProbe()
	{
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		try
		{
			DisplayMetrics displayMetrics = new DisplayMetrics();
			(((Context)(object)this).GetSystemService("window") as IWindowManager)?.DefaultDisplay?.GetRealMetrics(displayMetrics);
			Add("屏幕", $"{displayMetrics.WidthPixels}×{displayMetrics.HeightPixels}(密度 {displayMetrics.Density:0.##})");
			Android.Views.View view = ((Activity)(object)this).Window?.DecorView?.FindViewById(16908290);
			if (view != null && view.Width > 0)
			{
				int[] array = new int[2];
				view.GetLocationOnScreen(array);
				Add("内容区", $"{view.Width}×{view.Height},顶 {array[1]}px,底部留白 {displayMetrics.HeightPixels - array[1] - view.Height}px");
			}
			WindowManagerFlags? windowManagerFlags = ((Activity)(object)this).Window?.Attributes?.Flags;
			if (windowManagerFlags.HasValue)
			{
				Add("可涂系统栏", ((windowManagerFlags.Value & WindowManagerFlags.DrawsSystemBarBackgrounds) == WindowManagerFlags.DrawsSystemBarBackgrounds) ? "是" : "否");
			}
			if (Build.VERSION.SdkInt >= BuildVersionCodes.Lollipop && ((Activity)(object)this).Window != null)
			{
				Add("导航栏/状态栏", $"#{((Activity)(object)this).Window.NavigationBarColor:X8}/#{((Activity)(object)this).Window.StatusBarColor:X8}");
			}
			Add("安卓", $"API {Build.VERSION.SdkInt}");
		}
		catch (System.Exception ex)
		{
			Add("探测", "失败(" + ex.GetType().Name + ")");
		}
		return sb.ToString();
		void Add(string k, string v)
		{
			if (sb.Length > 0)
			{
				sb.Append(" · ");
			}
			sb.Append(k).Append(": ").Append(v);
		}
	}

	protected override void OnResume()
	{
		base.OnResume();
		JobThrottle.Resumed = true;
		try
		{
			AppDebug.LogD("[生命周期] 回到前台 · " + JobThrottle.PowerStateText);
		}
		catch
		{
		}
	}

	protected override void OnPause()
	{
		JobThrottle.Resumed = false;
		try
		{
			AppDebug.LogD("[生命周期] 切到后台 · " + JobThrottle.PowerStateText);
		}
		catch
		{
		}
		base.OnPause();
	}
}
