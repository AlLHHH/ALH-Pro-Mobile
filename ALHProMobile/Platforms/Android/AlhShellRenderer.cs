using System;
using ALHProMobile.Resources.Styles;
using Android.Content;
using Android.Content.Res;
using Google.Android.Material.BottomNavigation;
using Google.Android.Material.Navigation;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Microsoft.Maui.Controls.Platform.Compatibility;
using Microsoft.Maui.Platform;
using AndroidColor = Android.Graphics.Color;
using MauiColor = Microsoft.Maui.Graphics.Color;

namespace ALHProMobile;

/// <summary>
/// 应用内图标运行时显示（Android）—— 只替换 Shell 的底栏外观跟踪器，不改页面/资源。
///
/// 背景与缺陷：
///   1. 标签栏图标是纯白 PNG（Resources/Images/icon_*.svg → drawable-{mdpi..xxxhdpi}/icon_*.png），
///      显示颜色完全依赖 BottomNavigationView 的 ItemIconTintList（ColorStateList）。
///   2. MAUI 8.0.100 的 ShellBottomNavViewAppearanceTracker.ResetAppearance 会把 ItemIconTintList
///      重置为系统主题默认 ColorStateList（浅色主题下是深灰）；某些 ROM/主题切换/导航重建触发 Reset
///      时，白色图标会被染成接近底栏 #17181B 的深色，看起来像"图标缺失"。
///   3. 禁用态若未显式提供 TabBarDisabledColor，也会回落到主题默认色。
///
/// 本处理器只做三件事：
///   · 每次 SetAppearance 在 MAUI 默认实现之后，显式写入 4 态 ColorStateList
///     （禁用 TextDisabled / 选中 Primary / 未选中 TextTertiary；标题选中 TextPrimary）；
///   · ResetAppearance 回落到同一套品牌色而不是系统主题默认色；
///   · 替换 ColorStateList 时释放旧实例，避免重复创建造成 Java 对象堆积。
/// 颜色仍以 DesignV2 十六进制 token 为唯一真源。
/// </summary>
public sealed class AlhShellRenderer : ShellRenderer
{
	public AlhShellRenderer()
	{
	}

	public AlhShellRenderer(Context context)
		: base(context)
	{
	}

	protected override IShellBottomNavViewAppearanceTracker CreateBottomNavViewAppearanceTracker(ShellItem shellItem)
	{
		return new AlhBottomNavAppearanceTracker(this, shellItem);
	}
}

/// <summary>
/// Shell 底栏 ColorStateList 兜底实现。四态顺序遵循 ColorStateList 的"先匹配先生效"：
///   [-StateEnabled]（禁用）→ [StateEnabled, StateChecked]（选中）→ [StateChecked]（部分 ROM 不上报 Enabled）→ 默认（未选中）。
/// </summary>
public sealed class AlhBottomNavAppearanceTracker : ShellBottomNavViewAppearanceTracker
{
	private static readonly int SelectedFallback = AndroidColor.ParseColor(DesignV2.PrimaryHex);
	private static readonly int TitleFallback = AndroidColor.ParseColor(DesignV2.TextPrimaryHex);
	private static readonly int UnselectedFallback = AndroidColor.ParseColor(DesignV2.TextTertiaryHex);
	private static readonly int DisabledFallback = AndroidColor.ParseColor(DesignV2.TextDisabledHex);
	private static readonly AndroidColor BackgroundFallback = AndroidColor.ParseColor(DesignV2.Surface1Hex);

	private ColorStateList _iconTint;
	private ColorStateList _textTint;
	private bool _disposed;

	public AlhBottomNavAppearanceTracker(IShellContext shellContext, ShellItem shellItem)
		: base(shellContext, shellItem)
	{
	}

	public override void SetAppearance(BottomNavigationView bottomView, IShellAppearanceElement appearance)
	{
		if (bottomView == null)
		{
			return;
		}
		// 先走 MAUI 默认实现：背景 reveal 动画、空 appearance 兜底保持原样。
		base.SetAppearance(bottomView, appearance);
		int selected = ToArgb(appearance?.EffectiveTabBarForegroundColor, SelectedFallback);
		int title = ToArgb(appearance?.EffectiveTabBarTitleColor, TitleFallback);
		int unselected = ToArgb(appearance?.EffectiveTabBarUnselectedColor, UnselectedFallback);
		int disabled = ToArgb(appearance?.EffectiveTabBarDisabledColor, DisabledFallback);
		ApplyTintLists(bottomView, selected, title, unselected, disabled);
	}

	public override void ResetAppearance(BottomNavigationView bottomView)
	{
		if (bottomView == null)
		{
			return;
		}
		// 关键：不能调用 base.ResetAppearance（它会回落到浅色/深色主题默认色，白图标可能被染成深灰）。
		bottomView.SetBackgroundColor(BackgroundFallback);
		ApplyTintLists(bottomView, SelectedFallback, TitleFallback, UnselectedFallback, DisabledFallback);
	}

	private void ApplyTintLists(BottomNavigationView bottomView, int selected, int title, int unselected, int disabled)
	{
		int[][] states = new int[4][];
		states[0] = new int[1] { -Android.Resource.Attribute.StateEnabled };
		states[1] = new int[2] { Android.Resource.Attribute.StateEnabled, Android.Resource.Attribute.StateChecked };
		states[2] = new int[1] { Android.Resource.Attribute.StateChecked };
		states[3] = new int[0];
		int[] iconColors = new int[4] { disabled, selected, selected, unselected };
		int[] textColors = new int[4] { disabled, title, title, unselected };

		ColorStateList icon = new ColorStateList(states, iconColors);
		ColorStateList text = new ColorStateList(states, textColors);
		NavigationBarView nav = bottomView;
		ColorStateList oldIcon = _iconTint;
		ColorStateList oldText = _textTint;
		_iconTint = icon;
		_textTint = text;
		nav.ItemIconTintList = icon;
		nav.ItemTextColor = text;
		oldIcon?.Dispose();
		oldText?.Dispose();
	}

	private static int ToArgb(MauiColor color, int fallback)
	{
		if (color == null)
		{
			return fallback;
		}
		try
		{
			return color.ToPlatform().ToArgb();
		}
		catch
		{
			return fallback;
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (!_disposed)
		{
			_disposed = true;
			if (disposing)
			{
				_iconTint?.Dispose();
				_iconTint = null;
				_textTint?.Dispose();
				_textTint = null;
			}
		}
		base.Dispose(disposing);
	}
}
