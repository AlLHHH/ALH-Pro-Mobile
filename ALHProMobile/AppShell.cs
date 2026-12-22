using System;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Views;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace ALHProMobile;

/// <summary>
/// 应用导航壳。视频处理从导航源头拆成两个平级入口:
///   「视频补帧」→ VideoInterpPage (route: VideoInterpPage)
///   「视频超分」→ VideoSuperResPage (route: VideoSuperResPage)
/// 旧的「视频处理」混合页(VideoPage 路由 / 页内超分+补帧开关)已移除,
/// 旧路由 "VideoPage" 不再存在;返回与重复进入都由 Shell 标签缓存各自页面实例完成,
/// 两个页面各自保留选片、参数和任务状态。
/// </summary>
public class AppShell : Shell
{
	// 标签栏图标的物理文件名（与 Resources/Images/*.svg 经 Resizetizer 生成的
	// drawable-{mdpi..xxxhdpi}/icon_*.png 一一对应；Android FileImageSource 查找时会去掉扩展名）。
	public const string IconUpxFile = "icon_upx.png";
	public const string IconInterpFile = "icon_interp.png";
	public const string IconUpscaleFile = "icon_upscale.png";
	public const string IconSettingsFile = "icon_settings.png";

	// 路由常量，供启动/测试引用，避免散落字符串写错导致返回空页。
	public const string RouteUpscale = "UpscalePage";
	public const string RouteInterp = "VideoInterpPage";
	public const string RouteSuperRes = "VideoSuperResPage";
	public const string RouteSettings = "SettingsPage";
	public const string RouteDisclaimer = "DisclaimerRoute";

#if ANDROID
	protected override bool OnBackButtonPressed() =>
		Controls.ModalLayer.Dismiss(CurrentPage) || base.OnBackButtonPressed();
#endif

	public AppShell()
	{
		FlyoutBehavior = Microsoft.Maui.FlyoutBehavior.Disabled;
		// 与 AndroidManifest 的 android:label、csproj 的 ApplicationTitle 三处保持一致（都是 "ALH Pro"）。
		Title = "ALH Pro";
		SetValue(Shell.NavBarIsVisibleProperty, false);

		// Design V2 底栏配色（直接取 DesignV2 静态 token，唯一真源，不依赖 AppShell 构造时
		// Application.Current.Resources 是否已经可查，也不受旧 Styles.xaml 隐式 Shell 样式影响）：
		//   背景 Surface1 #17181B，选中图标 Primary #4C8DFF（对比度 5.55:1），
		//   未选中图标/文字 TextTertiary #8A9099（5.52:1），选中标题 TextPrimary #F2F3F5（15.99:1），
		//   禁用态 TextDisabled #6E7783（3.91:1，旧实现未设会退回主题默认色，深色底上可能发灰看不清）。
		// Android 端由 MauiProgram 注册的 AlhShellRenderer / AlhBottomNavAppearanceTracker
		// 把 Foreground/Unselected/Disabled 明确写进 BottomNavigationView 的 ColorStateList，
		// 保证白色图标在选中/未选中/禁用切换时都被正确着色。
		SetValue(Shell.TabBarBackgroundColorProperty, DesignV2.Surface1);
		SetValue(Shell.TabBarForegroundColorProperty, DesignV2.Primary);
		SetValue(Shell.TabBarUnselectedColorProperty, DesignV2.TextTertiary);
		SetValue(Shell.TabBarTitleColorProperty, DesignV2.TextPrimary);
		SetValue(Shell.TabBarDisabledColorProperty, DesignV2.TextDisabled);

		TabBar tabs = new TabBar();
		tabs.Items.Add(Tab("图片放大", IconUpxFile, RouteUpscale, typeof(UpscalePage)));
		tabs.Items.Add(Tab("视频补帧", IconInterpFile, RouteInterp, typeof(VideoInterpPage)));
		tabs.Items.Add(Tab("视频超分", IconUpscaleFile, RouteSuperRes, typeof(VideoSuperResPage)));
		tabs.Items.Add(Tab("设置", IconSettingsFile, RouteSettings, typeof(SettingsPage)));
		Items.Add(tabs);

		// 协议页不在标签栏里,启动时按需跳转(见 App.cs)。
		ShellContent disclaimer = new ShellContent
		{
			Route = RouteDisclaimer,
			ContentTemplate = new DataTemplate(typeof(DisclaimerPage))
		};
		Items.Add(disclaimer);
	}

	private static ShellContent Tab(string title, string icon, string route, Type pageType)
	{
		return new ShellContent
		{
			Title = title,
			Icon = ImageSource.FromFile(icon),
			Route = route,
			ContentTemplate = new DataTemplate(pageType)
		};
	}
}
