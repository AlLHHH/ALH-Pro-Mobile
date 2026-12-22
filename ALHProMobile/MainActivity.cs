using System;
using ALHProMobile.Controls;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Android.Animation;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using Microsoft.Maui;

namespace ALHProMobile;

#if FLUTTER_UI
[Activity(Theme = "@style/ALH.MainActivity", Icon = "@mipmap/appicon", RoundIcon = "@mipmap/appicon_round", Name = "com.alhhh.alhpro.ClassicActivity", Exported = false, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = (ConfigChanges.Density | ConfigChanges.Orientation | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode))]
#else
[Activity(Theme = "@style/ALH.MainActivity", Icon = "@mipmap/appicon", RoundIcon = "@mipmap/appicon_round", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = (ConfigChanges.Density | ConfigChanges.Orientation | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode))]
#endif
public class MainActivity : MauiAppCompatActivity
{
	private LaunchRevealOverlay? _launchOverlay;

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
		bool isDark = ResolveDark(Resources?.Configuration);
		try
		{
			if (DesignV2.IsDarkTheme != isDark)
			{
				DesignV2.ApplyTheme(isDark);
			}
		}
		catch
		{
		}
		ApplySystemBars(isDark);
		DesignV2.ThemeChanged += OnAppThemeChanged;
		if (savedInstanceState == null)
		{
			TryPlayLaunchAnimation(isDark);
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

	public override void OnConfigurationChanged(Configuration newConfig)
	{
		base.OnConfigurationChanged(newConfig);
		try
		{
			bool isDark = ResolveDark(newConfig);
			if (DesignV2.IsDarkTheme != isDark)
			{
				DesignV2.ApplyTheme(isDark);
			}
			ApplySystemBars(isDark);
		}
		catch
		{
		}
	}

	protected override void OnDestroy()
	{
		DesignV2.ThemeChanged -= OnAppThemeChanged;
		if (_launchOverlay != null)
		{
			_launchOverlay.Cancel();
			_launchOverlay = null;
		}
		base.OnDestroy();
	}

	private void OnAppThemeChanged(bool isDark)
	{
		try
		{
			RunOnUiThread(() => ApplySystemBars(isDark));
		}
		catch
		{
		}
	}

	// 所有系统深浅模式读取统一经 App.ResolveTheme(bool systemDark) 得出最终深浅色，
	// 使用完整类名避免与 Android.App 命名空间冲突。
	private static bool ResolveDark(Configuration? cfg)
	{
		bool systemDark = cfg != null && (cfg.UiMode & UiMode.NightMask) == UiMode.NightYes;
		return global::ALHProMobile.App.ResolveTheme(systemDark);
	}

	private void ApplySystemBars(bool isDark)
	{
		try
		{
			Android.Views.Window? window = ((Activity)(object)this).Window;
			if (window == null)
			{
				return;
			}
			string bgHex = isDark ? DesignV2.AppBgHex : DesignV2.LightAppBgHex;
			Android.Graphics.Color bg = Android.Graphics.Color.ParseColor(bgHex);
			Android.Graphics.Color transparent = Android.Graphics.Color.Transparent;

			window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);

			if (OperatingSystem.IsAndroidVersionAtLeast(30))
			{
				// 全面屏手势 / 三键导航 / 状态栏统一 edge-to-edge，由原生 InsetFrame 消费真实系统 inset。
				window.SetDecorFitsSystemWindows(false);
				window.SetStatusBarColor(transparent);
				window.SetNavigationBarColor(transparent);
				window.StatusBarContrastEnforced = false;
				window.NavigationBarContrastEnforced = false;
				if (OperatingSystem.IsAndroidVersionAtLeast(28))
				{
					window.NavigationBarDividerColor = transparent;
				}
				int appearanceMask = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
				int appearance = isDark ? 0 : appearanceMask;
				window.InsetsController?.SetSystemBarsAppearance(appearance, appearanceMask);
			}
			else
			{
				Android.Views.View decor = window.DecorView;
				SystemUiFlags flags = decor.SystemUiFlags;
				flags |= SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation;
				flags &= ~(SystemUiFlags.LightStatusBar | SystemUiFlags.LightNavigationBar);
				if (!isDark)
				{
					flags |= SystemUiFlags.LightStatusBar;
					if (OperatingSystem.IsAndroidVersionAtLeast(26))
					{
						flags |= SystemUiFlags.LightNavigationBar;
					}
				}
				decor.SystemUiFlags = flags;
				window.SetStatusBarColor(transparent);
				if (OperatingSystem.IsAndroidVersionAtLeast(26) || isDark)
				{
					window.SetNavigationBarColor(transparent);
				}
				else
				{
					// API 24-25 无法绘制深色导航键，浅色主题使用深色导航栏底保证三键可见。
					window.SetNavigationBarColor(Android.Graphics.Color.Black);
				}
				if (OperatingSystem.IsAndroidVersionAtLeast(29))
				{
					window.StatusBarContrastEnforced = false;
					window.NavigationBarContrastEnforced = false;
				}
				if (OperatingSystem.IsAndroidVersionAtLeast(28))
				{
					window.NavigationBarDividerColor = transparent;
				}
			}

			if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes != null)
			{
				WindowManagerLayoutParams attrs = window.Attributes;
				attrs.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
				window.Attributes = attrs;
			}

			window.SetBackgroundDrawable(new ColorDrawable(bg));
		}
		catch (System.Exception ex2)
		{
			try
			{
				CrashCatcher.Record("MainActivity.ApplySystemBars(状态栏配色)", ex2, markPending: false);
			}
			catch
			{
			}
		}
	}

	private static bool IsReducedMotion()
	{
		try
		{
			return ALHProMobile.Controls.SpringMotion.IsReducedMotion();
		}
		catch
		{
			return false;
		}
	}

	// 轻量启动动效：仅冷启动首帧叠加与系统启动窗同色同字标的轻量层，
	// 异步淡出后自行移除；减少动效时完全不挂载，不阻塞启动也不插入任何等待。
	private void TryPlayLaunchAnimation(bool isDark)
	{
		try
		{
			if (IsReducedMotion())
			{
				return;
			}
			// 与系统启动窗共用整块窗口的中心。内容区可能已扣除了不对称的状态栏和三键导航栏。
			if (((Activity)(object)this).Window?.DecorView is not ViewGroup group)
			{
				return;
			}
			Android.Graphics.Color background = Android.Graphics.Color.ParseColor(isDark ? DesignV2.AppBgHex : DesignV2.LightAppBgHex);
			int markSize = (int)Math.Round(288f * (Resources?.DisplayMetrics?.Density ?? 3f));
			LaunchRevealOverlay overlay = new LaunchRevealOverlay(this, Resource.Drawable.alh_splash_mark, markSize, background);
			group.AddView(overlay, new FrameLayout.LayoutParams(
				ViewGroup.LayoutParams.MatchParent,
				ViewGroup.LayoutParams.MatchParent));
			overlay.BringToFront();
			_launchOverlay = overlay;
			overlay.Play();
		}
		catch
		{
		}
	}

	private sealed class LaunchRevealOverlay : FrameLayout
	{
		private readonly ImageView _mark;
		private ValueAnimator? _animator;
		private bool _finished;

		public LaunchRevealOverlay(Context context, int markRes, int markSizePx, Android.Graphics.Color background)
			: base(context)
		{
			SetBackgroundColor(background);
			Clickable = false;
			Focusable = false;
			FocusableInTouchMode = false;
			_mark = new ImageView(context);
			_mark.SetImageResource(markRes);
			_mark.SetScaleType(ImageView.ScaleType.FitCenter);
			AddView(_mark, new FrameLayout.LayoutParams(markSizePx, markSizePx)
			{
				Gravity = GravityFlags.Center
			});
		}

		public void Play()
		{
			if (_finished)
			{
				return;
			}
			ValueAnimator anim = ValueAnimator.OfFloat(0f, 1f);
			anim.SetDuration(440);
			anim.Update += (_, args) =>
			{
				float raw = args.Animation?.AnimatedFraction ?? 1f;
				// 交接时保持尺寸和中心完全一致，只做淡出。
				Alpha = 1f - raw;
			};
			anim.AnimationEnd += (_, _) =>
			{
				if (ReferenceEquals(_animator, anim))
				{
					_animator = null;
				}
				Finish();
			};
			_animator = anim;
			anim.Start();
		}

		public void Cancel()
		{
			if (_finished)
			{
				return;
			}
			_finished = true;
			StopAnimator();
			RemoveSelf();
		}

		private void Finish()
		{
			if (_finished)
			{
				return;
			}
			_finished = true;
			RemoveSelf();
		}

		private void RemoveSelf()
		{
			if (Parent is ViewGroup parent)
			{
				parent.RemoveView(this);
			}
		}

		private void StopAnimator()
		{
			ValueAnimator? animator = _animator;
			_animator = null;
			if (animator == null)
			{
				return;
			}
			animator.RemoveAllUpdateListeners();
			animator.RemoveAllListeners();
			animator.Cancel();
			animator.Dispose();
		}

		protected override void OnDetachedFromWindow()
		{
			_finished = true;
			StopAnimator();
			base.OnDetachedFromWindow();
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
			Android.Views.View? view = ((Activity)(object)this).Window?.DecorView?.FindViewById(16908290);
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
			Add("主题", DesignV2.IsDarkTheme ? "深色" : "浅色");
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
			bool isDark = ResolveDark(Resources?.Configuration);
			if (isDark != DesignV2.IsDarkTheme)
			{
				DesignV2.ApplyTheme(isDark);
			}
			ApplySystemBars(isDark);
		}
		catch
		{
		}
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
