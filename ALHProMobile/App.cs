using System;
using System.CodeDom.Compiler;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Xaml;

namespace ALHProMobile;

[XamlFilePath("App.xaml")]
public class App : Application
{
	public App()
	{
		try
		{
			InitializeComponent();
			// 跟随系统浅/深双主题，并允许设置中覆盖；支持运行期热切换
			base.UserAppTheme = AppTheme.Unspecified;
			bool initialDark = ResolveTheme(IsSystemDarkTheme(base.RequestedTheme));
			DesignV2.ApplyTheme(initialDark);
			base.RequestedThemeChanged += OnRequestedThemeChanged;
			AppSettings.ThemeChanged += OnThemePreferenceChanged;

			base.MainPage = new AppShell();
			if (AppSettings.NeedsDisclaimer())
			{
				base.MainPage.Dispatcher.Dispatch(async delegate
				{
					try
					{
						await Shell.Current.GoToAsync("//DisclaimerRoute", animate: false);
					}
					catch (Exception ex)
					{
						try
						{
							AppDebug.LogException("启动:协议页跳转", ex);
						}
						catch
						{
						}
					}
				});
			}
		}
		catch (Exception ex2)
		{
			try
			{
				CrashCatcher.Record("App 构造函数(InitializeComponent/AppShell)", ex2);
			}
			catch
			{
			}
			throw;
		}
		try
		{
			AppDebug.EnsureInitAtStartup();
		}
		catch
		{
		}
		try
		{
			Cleanup.CleanOnStartup();
		}
		catch
		{
		}
	}

	/// <summary>
	/// 结合用户主题设置与系统深浅色判定最终是否使用深色：
	/// 浅色/深色设置覆盖系统；跟随系统时直接返回 systemDark，切回跟随即恢复系统实时值。
	/// </summary>
	public static bool ResolveTheme(bool systemDark)
	{
		return AppSettings.ThemeMode switch
		{
			AppThemeMode.Light => false,
			AppThemeMode.Dark => true,
			_ => systemDark,
		};
	}

	private static bool IsSystemDarkTheme(AppTheme theme)
	{
		if (theme == AppTheme.Light)
		{
			return false;
		}
		if (theme == AppTheme.Dark)
		{
			return true;
		}
#if ANDROID
		try
		{
			var cfg = Android.App.Application.Context?.Resources?.Configuration;
			if (cfg != null)
			{
				return (cfg.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes;
			}
		}
		catch
		{
		}
#endif
		return false;
	}

	private static bool CurrentSystemDark()
	{
		AppTheme theme = AppTheme.Unspecified;
		try
		{
			theme = Application.Current?.RequestedTheme ?? AppTheme.Unspecified;
		}
		catch
		{
		}
		return IsSystemDarkTheme(theme);
	}

	private static void ApplyResolvedTheme()
	{
		bool isDark = ResolveTheme(CurrentSystemDark());
		if (DesignV2.IsDarkTheme != isDark)
		{
			DesignV2.ApplyTheme(isDark);
		}
	}

	private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
	{
		bool isDark = ResolveTheme(IsSystemDarkTheme(e.RequestedTheme));
		try
		{
			MainThread.BeginInvokeOnMainThread(delegate
			{
				if (DesignV2.IsDarkTheme != isDark) DesignV2.ApplyTheme(isDark);
			});
		}
		catch
		{
		}
	}

	private void OnThemePreferenceChanged(AppThemeMode mode)
	{
		try
		{
			MainThread.BeginInvokeOnMainThread(ApplyResolvedTheme);
		}
		catch
		{
			ApplyResolvedTheme();
		}
	}

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private void InitializeComponent()
	{
		// 重建版没有 XAML 文本:XamlC 已经把 Colors/Styles 编成了 ResourceDictionary 子类,
		// 直接实例化挂进 App.Resources 即可(顺序不能反,Styles 依赖 Colors 的键)。
		ResourceDictionary root = new ResourceDictionary();
		Resources = root;
		root.MergedDictionaries.Add(new __XamlGeneratedCode__.__TypeAE4E2B8286A23EE8());
		root.MergedDictionaries.Add(new __XamlGeneratedCode__.__Type99F7817A903C8A76());
		root.MergedDictionaries.Add(new DesignV2());
	}
}
