using System;
using ALHProMobile.Controls;
using System.ComponentModel;
using ALHProMobile.Resources.Styles;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Widget;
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
/// Android Shell 渲染器：
///   1. 保留 AlhBottomNavAppearanceTracker 四态 ColorStateList 兜底（满足既有图标着色与契约）；
///   2. 覆写 CreateShellItemRenderer，将底部贴边 TabBar 替换为悬浮于页面内容之上的
///      <see cref="LiquidGlassTabBarView"/>（轻量悬浮条 + 平滑指示胶囊 + 页面内容穿透）。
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

	protected override IShellItemRenderer CreateShellItemRenderer(ShellItem shellItem)
	{
		return new AlhFloatingShellItemRenderer(this);
	}
}

/// <summary>
/// 悬浮底栏 ShellItem 渲染器：
///   - 用 InsetFrame 统一消费真实系统 inset（状态栏/刘海、手势条或三键导航、输入法），
///     避免系统栏遮挡与重复留白；
///   - 隐藏默认贴底 BottomNavigationView，使页面内容 ScrollView 完整延伸至内容区底部；
///   - 在多 Tab 壳底部悬空叠加 LiquidGlassTabBarView（左右 16dp、底 8dp、高 56dp），
///     系统导航 inset 由 InsetFrame 另算，页面底部为统一预留的 80dp 滚动余量；
///   - 协议页（单 ShellSection / TabBarIsVisible=false）自动不挂载或隐藏悬空条。
/// </summary>
public sealed class AlhFloatingShellItemRenderer : ShellItemRenderer
{
	private LiquidGlassTabBarView? _floatingBar;
	private Android.Views.View? _nativeBottomBar;

	public AlhFloatingShellItemRenderer(IShellContext shellContext)
		: base(shellContext)
	{
	}

	public override Android.Views.View OnCreateView(LayoutInflater inflater, ViewGroup container, Bundle savedInstanceState)
	{
		Android.Views.View baseView = base.OnCreateView(inflater, container, savedInstanceState);
		Context? ctx = Context ?? baseView?.Context;
		if (baseView == null || ctx == null)
		{
			return baseView;
		}

		// 所有 Shell 页面都经 InsetFrame 统一消费真实系统 inset（顶部状态栏/刘海、底部手势条或三键导航、输入法），
		// 避免内容或悬浮栏被系统栏遮挡，也避免和页面自身留白重复叠加。
		FrameLayout wrapper = new InsetFrame(ctx);
		wrapper.SetClipChildren(false);
		wrapper.SetClipToPadding(false);
		wrapper.LayoutParameters = new ViewGroup.LayoutParams(
			ViewGroup.LayoutParams.MatchParent,
			ViewGroup.LayoutParams.MatchParent);
		wrapper.AddView(baseView, new FrameLayout.LayoutParams(
			ViewGroup.LayoutParams.MatchParent,
			ViewGroup.LayoutParams.MatchParent));

		// 只有多 Tab 壳（TabBar，4 个主页面）才挂载悬浮导航条；协议页等独立路由保持全屏干净。
		if (ShellItem == null || ShellItem.Items.Count < 2)
		{
			return wrapper;
		}

		// 隐藏默认贴底的 BottomNavigationView，让页面内容完整延伸到内容区底部。
		_nativeBottomBar = FindBottomNavigationView(baseView);
		if (_nativeBottomBar != null)
		{
			_nativeBottomBar.Visibility = ViewStates.Gone;
			// 部分 MAUI 版本把 BottomNavigationView 放在一个底部容器 FrameLayout 里，如果该容器只有它一个子项则一并折叠
			if (_nativeBottomBar.Parent is ViewGroup parentGroup && parentGroup != baseView && parentGroup.ChildCount == 1)
			{
				parentGroup.Visibility = ViewStates.Gone;
			}
		}

		float density = ctx.Resources?.DisplayMetrics?.Density ?? 3f;
		int barHeight = (int)Math.Round(DesignV2.NavHeight * density);
		int marginH = (int)Math.Round(16f * density);
		int marginBottom = (int)Math.Round(DesignV2.NavBottomGap * density);

		LiquidGlassTabBarView glassBar = new LiquidGlassTabBarView(ctx);
		glassBar.TabSelected += OnFloatingTabSelected;
		FrameLayout.LayoutParams barLp = new FrameLayout.LayoutParams(
			ViewGroup.LayoutParams.MatchParent,
			barHeight)
		{
			Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal,
			LeftMargin = marginH,
			RightMargin = marginH,
			BottomMargin = marginBottom
		};
		wrapper.AddView(glassBar, barLp);
		_floatingBar = glassBar;
		ModalLayer.Changed += SyncBarVisibility;

		SyncSelectedIndex(animate: false);
		SyncBarVisibility();

		return wrapper;
	}

	private void OnFloatingTabSelected(int index)
	{
		try
		{
			if (_floatingBar?.Visibility != ViewStates.Visible || ModalLayer.Blocks(Shell.Current?.CurrentPage) || ShellItem == null || index < 0 || index >= ShellItem.Items.Count)
			{
				return;
			}
			ShellSection target = ShellItem.Items[index];
			if (target != null && !ReferenceEquals(ShellItem.CurrentItem, target))
			{
				ShellItem.CurrentItem = target;
			}
		}
		catch
		{
		}
	}

	protected override void OnShellItemPropertyChanged(object sender, PropertyChangedEventArgs e)
	{
		base.OnShellItemPropertyChanged(sender, e);
		if (e.PropertyName == ShellItem.CurrentItemProperty.PropertyName)
		{
			SyncSelectedIndex(animate: true);
			SyncBarVisibility();
		}
		else if (e.PropertyName == Shell.TabBarIsVisibleProperty.PropertyName)
		{
			SyncBarVisibility();
		}
	}

	protected override void OnShellSectionPropertyChanged(object sender, PropertyChangedEventArgs e)
	{
		base.OnShellSectionPropertyChanged(sender, e);
		if (e.PropertyName == Shell.TabBarIsVisibleProperty.PropertyName)
		{
			SyncBarVisibility();
		}
	}

	private void SyncSelectedIndex(bool animate)
	{
		if (_floatingBar == null || ShellItem == null || ShellItem.CurrentItem == null)
		{
			return;
		}
		int idx = ShellItem.Items.IndexOf(ShellItem.CurrentItem);
		if (idx >= 0)
		{
			_floatingBar.SetSelectedIndex(idx, animate);
		}
	}

	private void SyncBarVisibility()
	{
		try
		{
			if (_nativeBottomBar != null)
			{
				_nativeBottomBar.Visibility = ViewStates.Gone;
			}
			if (_floatingBar == null || ShellItem == null)
			{
				return;
			}
			bool visible = Shell.GetTabBarIsVisible(ShellItem);
			if (ShellItem.CurrentItem is ShellSection section)
			{
				visible = visible && Shell.GetTabBarIsVisible(section);
				if (section.CurrentItem is ShellContent content)
				{
					visible = visible && Shell.GetTabBarIsVisible(content);
				}
			}
			visible &= !ModalLayer.Blocks(Shell.Current?.CurrentPage);
			_floatingBar.Enabled = visible;
			_floatingBar.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
		}
		catch
		{
		}
	}

	private static Android.Views.View? FindBottomNavigationView(Android.Views.View root)
	{
		if (root is BottomNavigationView)
		{
			return root;
		}
		if (root is ViewGroup group)
		{
			for (int i = 0; i < group.ChildCount; i++)
			{
				Android.Views.View? child = group.GetChildAt(i);
				if (child != null)
				{
					Android.Views.View? found = FindBottomNavigationView(child);
					if (found != null)
					{
						return found;
					}
				}
			}
		}
		return null;
	}

	// 只补系统栏真正覆盖到当前窗口的那一部分 inset：如果父布局已经因 decor-fitted 让出空间，
	// 这里计算出的重叠为 0，不会重复留白。Padding 同时作用于页面内容与悬浮栏，二者始终同步上移。
	private sealed class InsetFrame : FrameLayout
	{
		private readonly int[] _location = new int[2];
		private WindowInsets? _pendingInsets;
		public InsetFrame(Context context) : base(context) { }

		public override WindowInsets OnApplyWindowInsets(WindowInsets insets)
		{
			_pendingInsets = insets;
			UpdatePadding(RootWindowInsets ?? insets);
			return base.OnApplyWindowInsets(insets);
		}

		protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
		{
			WindowInsets? insets = RootWindowInsets ?? _pendingInsets;
			if (insets != null)
			{
				UpdatePadding(insets);
			}
			base.OnLayout(changed, left, top, right, bottom);
		}

		private void UpdatePadding(WindowInsets insets)
		{
			if (Height <= 0 || RootView is not { Height: > 0 } decor) return;
			int topInset;
			int bottomInset;
			if (OperatingSystem.IsAndroidVersionAtLeast(30))
			{
				// 通知栏下拉手势区比状态栏更高，不应再次推低页头。
				var system = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
				topInset = system.Top;
				// 悬浮栏自带底距，只补手势区超过「导航栏 + 底距」的部分。
				int gap = (int)Math.Round(DesignV2.NavBottomGap * (Resources?.DisplayMetrics?.Density ?? 1f));
				int gesture = insets.GetInsets(WindowInsets.Type.MandatorySystemGestures()).Bottom;
				bottomInset = Math.Max(Math.Max(system.Bottom, gesture - gap), insets.GetInsets(WindowInsets.Type.Ime()).Bottom);
			}
			else
			{
				topInset = Math.Max(insets.StableInsetTop, insets.SystemWindowInsetTop);
				bottomInset = Math.Max(insets.StableInsetBottom, insets.SystemWindowInsetBottom);
				if (OperatingSystem.IsAndroidVersionAtLeast(28))
				{
					DisplayCutout? cutout = insets.DisplayCutout;
					if (cutout != null)
					{
						topInset = Math.Max(topInset, cutout.SafeInsetTop);
						bottomInset = Math.Max(bottomInset, cutout.SafeInsetBottom);
					}
				}
			}
			GetLocationInWindow(_location);
			int topGap = Math.Max(0, _location[1]);
			int bottomGap = Math.Max(0, decor.Height - _location[1] - Height);
			int top = Math.Clamp(topInset - topGap, 0, Math.Max(0, topInset));
			int bottom = Math.Clamp(bottomInset - bottomGap, 0, Math.Max(0, bottomInset));
			if (top != PaddingTop || bottom != PaddingBottom)
			{
				SetPadding(0, top, 0, bottom);
				// 在本次布局后重测子视图，避免运行中切换三键与手势导航时使用旧尺寸。
				if (IsInLayout) Post(RequestLayout);
			}
		}
	}

	public override void OnDestroyView()
	{
		ModalLayer.Changed -= SyncBarVisibility;
		if (_floatingBar != null)
		{
			_floatingBar.TabSelected -= OnFloatingTabSelected;
			_floatingBar = null;
		}
		_nativeBottomBar = null;
		base.OnDestroyView();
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
		base.SetAppearance(bottomView, appearance);
		int selected = ToArgb(appearance?.EffectiveTabBarForegroundColor, SelectedFallback);
		int title = ToArgb(appearance?.EffectiveTabBarTitleColor, TitleFallback);
		int unselected = ToArgb(appearance?.EffectiveTabBarUnselectedColor, UnselectedFallback);
		int disabled = ToArgb(appearance?.EffectiveTabBarDisabledColor, DisabledFallback);
		ApplyTintLists(bottomView, selected, title, unselected, disabled);
		// 确保原生贴底栏保持隐藏，由悬浮底栏接管展示
		bottomView.Visibility = ViewStates.Gone;
	}

	public override void ResetAppearance(BottomNavigationView bottomView)
	{
		if (bottomView == null)
		{
			return;
		}
		bottomView.SetBackgroundColor(BackgroundFallback);
		ApplyTintLists(bottomView, SelectedFallback, TitleFallback, UnselectedFallback, DisabledFallback);
		bottomView.Visibility = ViewStates.Gone;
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
