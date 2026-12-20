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
			base.UserAppTheme = AppTheme.Dark;			base.MainPage = new AppShell();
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

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private void InitializeComponent()
	{
		// 重建版没有 XAML 文本:XamlC 已经把 Colors/Styles 编成了 ResourceDictionary 子类,
		// 直接实例化挂进 App.Resources 即可(顺序不能反,Styles 依赖 Colors 的键)。
		ResourceDictionary root = new ResourceDictionary();
		// 先把空的根字典挂上去:Styles 里的 {StaticResource Primary} 在**构造时**就要查得到,
		// 等两个字典都建完再赋值会抛 XamlParseException(真机上已实测到这个崩)。
		Resources = root;
		root.MergedDictionaries.Add(new __XamlGeneratedCode__.__TypeAE4E2B8286A23EE8());
		root.MergedDictionaries.Add(new __XamlGeneratedCode__.__Type99F7817A903C8A76());
		// Design Tokens V2 最后合并：AppBg/Surface1-3/Hairline/Primary*/Text* 等语义色以 V2 为准
		// （MAUI 合并字典的查找是后加优先）。旧 key 一个都没删，页面里的 {StaticResource CardBg}/{CardBorder}
		// 等仍能解析，不会抛 XamlParseException。
		root.MergedDictionaries.Add(new DesignV2());
	}
}
