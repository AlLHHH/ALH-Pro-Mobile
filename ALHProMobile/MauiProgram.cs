using System;
using System.Collections.Generic;
using ALHProMobile.Resources.Styles;
using Android.Content.Res;
using Android.Graphics;
using Android.Widget;
using AndroidColor = Android.Graphics.Color;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;

namespace ALHProMobile;

/// <summary>
/// Android 原生控件外观统一层（浅/深双主题自适应）。
/// 所有 ProgressBar/Slider/Switch/Entry/Image 图标都在此处对齐当前活跃主题，
/// 并支持系统深浅色切换时通过弱引用列表实时重绘，零内存泄漏。
/// </summary>
public static class MauiProgram
{
	// ── 深色主题 Android 原生色 ──
	private static readonly AndroidColor BrandPrimary = AndroidColor.ParseColor(DesignV2.PrimaryHex);
	private static readonly AndroidColor Surface3 = AndroidColor.ParseColor(DesignV2.Surface3Hex);
	private static readonly AndroidColor TextPrimary = AndroidColor.ParseColor(DesignV2.TextPrimaryHex);
	private static readonly AndroidColor TextSecondary = AndroidColor.ParseColor(DesignV2.TextSecondaryHex);
	private static readonly AndroidColor TextTertiary = AndroidColor.ParseColor(DesignV2.TextTertiaryHex);
	private static readonly AndroidColor TextDisabled = AndroidColor.ParseColor(DesignV2.TextDisabledHex);
	private static readonly AndroidColor Hairline = AndroidColor.ParseColor(DesignV2.HairlineHex);
	private static readonly AndroidColor White = AndroidColor.ParseColor("#FFFFFF");

	// ── 浅色主题 Android 原生色 ──
	private static readonly AndroidColor LightBrandPrimary = AndroidColor.ParseColor(DesignV2.LightPrimaryHex);
	private static readonly AndroidColor LightSurface3 = AndroidColor.ParseColor(DesignV2.LightSurface3Hex);
	private static readonly AndroidColor LightTextPrimary = AndroidColor.ParseColor(DesignV2.LightTextPrimaryHex);
	private static readonly AndroidColor LightTextSecondary = AndroidColor.ParseColor(DesignV2.LightTextSecondaryHex);
	private static readonly AndroidColor LightTextTertiary = AndroidColor.ParseColor(DesignV2.LightTextTertiaryHex);
	private static readonly AndroidColor LightTextDisabled = AndroidColor.ParseColor(DesignV2.LightTextDisabledHex);
	private static readonly AndroidColor LightHairline = AndroidColor.ParseColor(DesignV2.LightHairlineSoftHex);

	// ColorStateList 静态缓存（深色）
	private static readonly ColorStateList PrimaryTint = ColorStateList.ValueOf(BrandPrimary);
	private static readonly ColorStateList TrackTint = ColorStateList.ValueOf(Surface3);
	private static readonly ColorStateList ThumbTint = ColorStateList.ValueOf(TextPrimary);

	private static readonly ColorStateList SwitchTrackStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { BrandPrimary, AndroidColor.Rgb(78, 78, 82), Surface3 });
	private static readonly ColorStateList SwitchThumbStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { AndroidColor.Black, White, TextDisabled });

	private static readonly ColorStateList EntryUnderlineStates = BuildStates(
		new int[3][] { new int[2] { global::Android.Resource.Attribute.StateEnabled, global::Android.Resource.Attribute.StateFocused }, EnabledStates(), DisabledStates() },
		new AndroidColor[3] { BrandPrimary, Hairline, Hairline });

	// ColorStateList 静态缓存（浅色）
	private static readonly ColorStateList LightPrimaryTint = ColorStateList.ValueOf(LightBrandPrimary);
	private static readonly ColorStateList LightTrackTint = ColorStateList.ValueOf(LightSurface3);
	private static readonly ColorStateList LightThumbTint = ColorStateList.ValueOf(LightBrandPrimary);

	private static readonly ColorStateList LightSwitchTrackStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { LightBrandPrimary, AndroidColor.Rgb(183, 183, 189), LightSurface3 });
	private static readonly ColorStateList LightSwitchThumbStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { White, White, LightTextDisabled });

	private static readonly ColorStateList LightEntryUnderlineStates = BuildStates(
		new int[3][] { new int[2] { global::Android.Resource.Attribute.StateEnabled, global::Android.Resource.Attribute.StateFocused }, EnabledStates(), DisabledStates() },
		new AndroidColor[3] { LightBrandPrimary, LightHairline, LightHairline });

	// 弱引用追踪已创建原生控件，切换系统深浅色时毫秒级同步换肤
	private static readonly object TrackLock = new object();
	private static readonly List<WeakReference<Android.Views.View>> TrackedViews = new List<WeakReference<Android.Views.View>>();
	private static bool _themeHooked;

	public static MauiApp CreateMauiApp()
	{
		MauiAppBuilder mauiAppBuilder = MauiApp.CreateBuilder();
		mauiAppBuilder.UseMauiApp<App>();

		if (!_themeHooked)
		{
			_themeHooked = true;
			DesignV2.ThemeChanged += OnThemeChanged;
		}

		mauiAppBuilder.ConfigureMauiHandlers(delegate(IMauiHandlersCollection handlers)
		{
			handlers.AddHandler<Shell, AlhShellRenderer>();
			handlers.AddHandler<AppShell, AlhShellRenderer>();
		});

		ProgressBarHandler.Mapper.AppendToMapping("ALHProgressV2", delegate(IProgressBarHandler handler, IProgress view)
		{
			Android.Widget.ProgressBar bar = handler.PlatformView;
			if (bar != null)
			{
				Track(bar);
				ApplyProgressBarTheme(bar, DesignV2.IsDarkTheme);
			}
		});

		SliderHandler.Mapper.AppendToMapping("ALHSliderV2", delegate(ISliderHandler handler, ISlider view)
		{
			SeekBar seekBar = handler.PlatformView;
			if (seekBar != null)
			{
				Track(seekBar);
				ApplySliderTheme(seekBar, DesignV2.IsDarkTheme);
			}
		});

		SwitchHandler.Mapper.AppendToMapping("ALHSwitchV2", delegate(ISwitchHandler handler, ISwitch view)
		{
			AndroidX.AppCompat.Widget.SwitchCompat switchView = handler.PlatformView;
			if (switchView != null)
			{
				// 46×26dp 轨道，拇指周围留 3dp。保留 SwitchCompat 的拖动、键盘与朗读行为。
				switchView.ShowText = false;
				switchView.SplitTrack = false;
				switchView.SwitchMinWidth = (int)Math.Round(46f * (switchView.Resources?.DisplayMetrics?.Density ?? 1f));
				switchView.SetTrackResource(Resource.Drawable.alh_switch_track);
				switchView.SetThumbResource(Resource.Drawable.alh_switch_thumb);
				// 保留 MAUI 的原生状态监听器，在虚拟控件更新后恢复主题。
				if (view is Microsoft.Maui.Controls.Switch toggle)
				{
					toggle.Toggled -= RefreshSwitchAfterToggle;
					toggle.Toggled += RefreshSwitchAfterToggle;
				}
				Track(switchView);
				ApplySwitchTheme(switchView, DesignV2.IsDarkTheme);
			}
		});

		EntryHandler.Mapper.AppendToMapping("ALHEntryV2", delegate(IEntryHandler handler, IEntry view)
		{
			AndroidX.AppCompat.Widget.AppCompatEditText editText = handler.PlatformView;
			if (editText != null)
			{
				Track(editText);
				ApplyEntryTheme(editText, DesignV2.IsDarkTheme);
			}
		});

		// 纯白资源图标在浅色/深色主题下按角色着色（如删除图标 / 品牌强调图标）
		ImageHandler.Mapper.AppendToMapping("ALHImageTintV2", delegate(IImageHandler handler, Microsoft.Maui.IImage view)
		{
			ImageView imageView = handler.PlatformView;
			if (imageView == null || view is not Microsoft.Maui.Controls.Image img)
			{
				return;
			}
			string sid = img.StyleId ?? "";
			if (sid == "ALHDeleteIcon" || sid == "ALHAccentIcon" || sid == "ALHMutedIcon")
			{
				imageView.Tag = new Java.Lang.String(sid);
				Track(imageView);
				ApplyImageTintTheme(imageView, sid, DesignV2.IsDarkTheme);
			}
		});

		// 标题/选择行右箭头像素级垂直居中
		LabelHandler.Mapper.AppendToMapping("ALHLabelAlignV2", delegate(ILabelHandler handler, ILabel view)
		{
			AndroidX.AppCompat.Widget.AppCompatTextView textView = handler.PlatformView;
			if (textView == null || view is not Label lbl)
			{
				return;
			}
			if (lbl.StyleId == Controls.BrandHeader.TitleStyleId)
			{
				textView.SetIncludeFontPadding(false);
				textView.Gravity = Android.Views.GravityFlags.CenterVertical | Android.Views.GravityFlags.Start;
				ApplyOpticalVerticalCenter(textView, lbl.Text ?? Controls.BrandHeader.Title, keepHorizontalPadding: false);
			}
			else if (lbl.StyleId == Controls.SelectRow.ChevronStyleId)
			{
				textView.SetIncludeFontPadding(false);
				textView.Gravity = Android.Views.GravityFlags.CenterVertical | Android.Views.GravityFlags.End;
				ApplyOpticalVerticalCenter(textView, lbl.Text ?? "›", keepHorizontalPadding: false);
			}
		});

		// 按钮像素级居中对齐
		ButtonHandler.Mapper.AppendToMapping("ALHButtonAlignV2", delegate(IButtonHandler handler, IButton view)
		{
			Google.Android.Material.Button.MaterialButton buttonView = handler.PlatformView;
			if (buttonView == null || view is not Microsoft.Maui.Controls.Button btn)
			{
				return;
			}
			if (btn.StyleId == "ALHCircleHelpBtn")
			{
				buttonView.InsetTop = 0;
				buttonView.InsetBottom = 0;
				buttonView.SetMinWidth(0);
				buttonView.SetMinimumWidth(0);
				buttonView.SetMinHeight(0);
				buttonView.SetMinimumHeight(0);
				buttonView.SetIncludeFontPadding(false);
				buttonView.Gravity = Android.Views.GravityFlags.Center;
				buttonView.SetPadding(0, 0, 0, 0);
				ApplyOpticalVerticalCenter(buttonView, btn.Text ?? "?", keepHorizontalPadding: false);
			}
			else if (btn.StyleId == "ALHPickVideoBtn")
			{
				buttonView.SetIncludeFontPadding(false);
				buttonView.Gravity = Android.Views.GravityFlags.Center;
			}
		});

		return mauiAppBuilder.Build();
	}

	private static void Track(Android.Views.View view)
	{
		lock (TrackLock)
		{
			for (int i = TrackedViews.Count - 1; i >= 0; i--)
			{
				if (!TrackedViews[i].TryGetTarget(out Android.Views.View existing) || existing == null || existing.Handle == IntPtr.Zero)
				{
					TrackedViews.RemoveAt(i);
				}
				else if (ReferenceEquals(existing, view))
				{
					return;
				}
			}
			TrackedViews.Add(new WeakReference<Android.Views.View>(view));
		}
	}

	private static void OnThemeChanged(bool isDark)
	{
		List<Android.Views.View> live = new List<Android.Views.View>();
		lock (TrackLock)
		{
			for (int i = TrackedViews.Count - 1; i >= 0; i--)
			{
				if (!TrackedViews[i].TryGetTarget(out Android.Views.View v) || v == null || v.Handle == IntPtr.Zero)
				{
					TrackedViews.RemoveAt(i);
				}
				else
				{
					live.Add(v);
				}
			}
		}
		foreach (Android.Views.View v in live)
		{
			try
			{
				if (v is SeekBar seek) ApplySliderTheme(seek, isDark);
				else if (v is Android.Widget.ProgressBar bar) ApplyProgressBarTheme(bar, isDark);
				else if (v is AndroidX.AppCompat.Widget.SwitchCompat sw) ApplySwitchTheme(sw, isDark);
				else if (v is AndroidX.AppCompat.Widget.AppCompatEditText et) ApplyEntryTheme(et, isDark);
				else if (v is ImageView iv && iv.Tag != null) ApplyImageTintTheme(iv, iv.Tag.ToString(), isDark);
			}
			catch
			{
			}
		}
	}

	private static void ApplyProgressBarTheme(Android.Widget.ProgressBar bar, bool isDark)
	{
		bar.ProgressTintList = isDark ? PrimaryTint : LightPrimaryTint;
		bar.ProgressBackgroundTintList = isDark ? TrackTint : LightTrackTint;
		bar.IndeterminateTintList = isDark ? PrimaryTint : LightPrimaryTint;
	}

	private static void ApplySliderTheme(SeekBar seekBar, bool isDark)
	{
		seekBar.ProgressTintList = isDark ? PrimaryTint : LightPrimaryTint;
		seekBar.ProgressBackgroundTintList = isDark ? TrackTint : LightTrackTint;
		seekBar.ThumbTintList = isDark ? ThumbTint : LightThumbTint;
		seekBar.SplitTrack = false;
	}

	private static void RefreshSwitchAfterToggle(object sender, ToggledEventArgs e)
	{
		if (sender is Microsoft.Maui.Controls.Switch toggle && toggle.Handler?.PlatformView is AndroidX.AppCompat.Widget.SwitchCompat sw)
		{
			sw.Post(() => { if (sw.Handle != IntPtr.Zero) ApplySwitchTheme(sw, DesignV2.IsDarkTheme); });
		}
	}

	private static void ApplySwitchTheme(AndroidX.AppCompat.Widget.SwitchCompat switchView, bool isDark)
	{
		switchView.TrackDrawable?.ClearColorFilter();
		switchView.ThumbDrawable?.ClearColorFilter();
		switchView.TrackTintList = isDark ? SwitchTrackStates : LightSwitchTrackStates;
		switchView.ThumbTintList = isDark ? SwitchThumbStates : LightSwitchThumbStates;
	}

	private static void ApplyEntryTheme(AndroidX.AppCompat.Widget.AppCompatEditText editText, bool isDark)
	{
		editText.SetTextColor(isDark ? TextPrimary : LightTextPrimary);
		editText.SetHintTextColor(isDark ? TextTertiary : LightTextTertiary);
		editText.BackgroundTintList = isDark ? EntryUnderlineStates : LightEntryUnderlineStates;
	}

	private static void ApplyImageTintTheme(ImageView imageView, string role, bool isDark)
	{
		AndroidColor tint = role switch
		{
			"ALHAccentIcon" => isDark ? BrandPrimary : LightBrandPrimary,
			"ALHMutedIcon" => isDark ? TextTertiary : LightTextTertiary,
			_ => isDark ? TextSecondary : LightTextSecondary
		};
		imageView.SetColorFilter(tint, PorterDuff.Mode.SrcIn);
	}

	private static void ApplyOpticalVerticalCenter(TextView textView, string sample, bool keepHorizontalPadding)
	{
		try
		{
			if (textView == null || string.IsNullOrEmpty(sample))
			{
				return;
			}
			Android.Graphics.Paint paint = textView.Paint;
			if (paint == null)
			{
				return;
			}
			Android.Graphics.Rect bounds = new Android.Graphics.Rect();
			paint.GetTextBounds(sample, 0, sample.Length, bounds);
			if (bounds.Height() <= 0)
			{
				return;
			}
			Android.Graphics.Paint.FontMetricsInt fm = paint.GetFontMetricsInt();
			if (fm == null)
			{
				return;
			}
			double boxCenterFromBaseline = (fm.Ascent + fm.Descent) / 2.0;
			double inkCenterFromBaseline = (bounds.Top + bounds.Bottom) / 2.0;
			int shiftPx = Math.Clamp((int)Math.Round(boxCenterFromBaseline - inkCenterFromBaseline), -6, 6);
			int padLeft = keepHorizontalPadding ? textView.PaddingLeft : 0;
			int padRight = keepHorizontalPadding ? textView.PaddingRight : 0;
			if (shiftPx > 0)
			{
				textView.SetPadding(padLeft, shiftPx * 2, padRight, 0);
			}
			else if (shiftPx < 0)
			{
				textView.SetPadding(padLeft, 0, padRight, (-shiftPx) * 2);
			}
			else
			{
				textView.SetPadding(padLeft, 0, padRight, 0);
			}
		}
		catch
		{
		}
	}

	private static int[] CheckedStates()
	{
		return new int[2] { global::Android.Resource.Attribute.StateEnabled, global::Android.Resource.Attribute.StateChecked };
	}

	private static int[] EnabledStates()
	{
		return new int[1] { global::Android.Resource.Attribute.StateEnabled };
	}

	private static int[] DisabledStates()
	{
		return new int[1] { -global::Android.Resource.Attribute.StateEnabled };
	}

	private static ColorStateList BuildStates(int[][] states, AndroidColor[] colors)
	{
		int[] argb = new int[colors.Length];
		for (int i = 0; i < colors.Length; i++)
		{
			argb[i] = colors[i].ToArgb();
		}
		return new ColorStateList(states, argb);
	}
}
