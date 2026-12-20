using System;
using Android.Content.Res;
using Android.Widget;
using AndroidColor = Android.Graphics.Color;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;

namespace ALHProMobile;

/// <summary>
/// Android 原生控件外观统一层（Design Tokens V2）。
/// 页面里不要再给 ProgressBar/Slider/Switch/CheckBox/Entry 写死颜色——
/// 原生控件（Material 的 #009688 开关、teal 复选框、默认灰轨道）与品牌蓝混用，是"粗糙感"的一大来源。
/// 这里一次性把它们对齐到 DesignV2 的同一套色值，页面层面只留布局。
/// 色值与 Resources/Styles/DesignV2.cs 一一对应（Handler 层只能吃 Android 原生 Color：AndroidColor 别名）。
/// </summary>
public static class MauiProgram
{
	// Design V2 色值（Android 原生）
	private static readonly AndroidColor BrandPrimary = AndroidColor.ParseColor("#4C8DFF");
	private static readonly AndroidColor Surface3 = AndroidColor.ParseColor("#2A2D32");
	private static readonly AndroidColor TextPrimary = AndroidColor.ParseColor("#F2F3F5");
	private static readonly AndroidColor TextTertiary = AndroidColor.ParseColor("#8A9099");
	private static readonly AndroidColor TextDisabled = AndroidColor.ParseColor("#6E7783");
	private static readonly AndroidColor Hairline = AndroidColor.ParseColor("#26292E");
	private static readonly AndroidColor White = AndroidColor.ParseColor("#FFFFFF");

	// ColorStateList 静态缓存：Handler 的 Mapper 在每次属性更新时都会整条重跑；
	// 旧实现每次 new 一个原生 ColorStateList 且不释放，进度/滑杆/开关连续刷新时会额外制造 Java 对象。
	// 这里全部复用同一批实例（视图只读引用，不会释放它们）。
	private static readonly ColorStateList PrimaryTint = ColorStateList.ValueOf(BrandPrimary);
	private static readonly ColorStateList TrackTint = ColorStateList.ValueOf(Surface3);
	private static readonly ColorStateList ThumbTint = ColorStateList.ValueOf(TextPrimary);

	// 开关：开 = Primary 轨道 + 白色拇指（旧实现拇指也是 Primary，蓝圆压蓝轨几乎看不出拨块位置）；
	// 关 = Surface3 轨道 + TextTertiary 拇指；禁用 = TextDisabled。
	private static readonly ColorStateList SwitchTrackStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { BrandPrimary, Surface3, Surface3 });
	private static readonly ColorStateList SwitchThumbStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { White, TextTertiary, TextDisabled });

	// 复选框：选中 Primary / 未选 TextTertiary / 禁用 TextDisabled（补上旧实现缺失的禁用态）。
	private static readonly ColorStateList CheckBoxStates = BuildStates(
		new int[3][] { CheckedStates(), EnabledStates(), DisabledStates() },
		new AndroidColor[3] { BrandPrimary, TextTertiary, TextDisabled });

	// 输入框下划线：焦点 Primary / 常态 Hairline / 禁用 Hairline。
	// 旧实现把 StateChecked 当"激活态"用，而 EditText 只会进入 StateFocused，焦点变蓝从未生效。
	private static readonly ColorStateList EntryUnderlineStates = BuildStates(
		new int[3][] { new int[2] { global::Android.Resource.Attribute.StateEnabled, global::Android.Resource.Attribute.StateFocused }, EnabledStates(), DisabledStates() },
		new AndroidColor[3] { BrandPrimary, Hairline, Hairline });

	public static MauiApp CreateMauiApp()
	{
		MauiAppBuilder mauiAppBuilder = MauiApp.CreateBuilder();
		mauiAppBuilder.UseMauiApp<App>();

		// 应用内图标运行时显示：只替换 Shell 的底栏外观跟踪器（见 Platforms/Android/AlhShellRenderer.cs），
		// 让白色 PNG 图标在选中 / 未选中 / 禁用 / 主题重置时始终被显式 ColorStateList 着色。
		mauiAppBuilder.ConfigureMauiHandlers(delegate(IMauiHandlersCollection handlers)
		{
			handlers.AddHandler<Shell, AlhShellRenderer>();
			handlers.AddHandler<AppShell, AlhShellRenderer>();
		});

		// 进度条：Primary 进度 + Surface3 轨道。
		// 页面里的 ProgBar 不要再设 BackgroundColor/Gray900，否则会盖掉这里的轨道色（旧版两处配置在打架）。
		ProgressBarHandler.Mapper.AppendToMapping("ALHProgressV2", delegate(IProgressBarHandler handler, IProgress view)
		{
			Android.Widget.ProgressBar bar = handler.PlatformView;
			if (bar != null)
			{
				bar.ProgressTintList = PrimaryTint;
				bar.ProgressBackgroundTintList = TrackTint;
				bar.IndeterminateTintList = PrimaryTint;
			}
		});

		// 滑杆：已走 Primary / 轨道 Surface3 / 拇指 TextPrimary（SlideRow 里不再单独设色）。
		SliderHandler.Mapper.AppendToMapping("ALHSliderV2", delegate(ISliderHandler handler, ISlider view)
		{
			SeekBar seekBar = handler.PlatformView;
			if (seekBar != null)
			{
				seekBar.ProgressTintList = PrimaryTint;
				seekBar.ProgressBackgroundTintList = TrackTint;
				seekBar.ThumbTintList = ThumbTint;
				seekBar.SplitTrack = false;
			}
		});

		// 开关：开=Primary 轨道 + 白色拇指，关=Surface3 轨道 + TextTertiary 拇指。
		SwitchHandler.Mapper.AppendToMapping("ALHSwitchV2", delegate(ISwitchHandler handler, ISwitch view)
		{
			AndroidX.AppCompat.Widget.SwitchCompat switchView = handler.PlatformView;
			if (switchView != null)
			{
				switchView.TrackTintList = SwitchTrackStates;
				switchView.ThumbTintList = SwitchThumbStates;
			}
		});

		// 复选框：MAUI 默认跟随 Material 主题色（teal #009688），与品牌蓝冲突。
		CheckBoxHandler.Mapper.AppendToMapping("ALHCheckBoxV2", delegate(ICheckBoxHandler handler, ICheckBox view)
		{
			AndroidX.AppCompat.Widget.AppCompatCheckBox checkBox = handler.PlatformView;
			if (checkBox != null)
			{
				checkBox.ButtonTintList = CheckBoxStates;
			}
		});

		// 输入框：正文 TextPrimary / 占位 TextTertiary / 下划线（焦点 Primary，常态 Hairline）。
		EntryHandler.Mapper.AppendToMapping("ALHEntryV2", delegate(IEntryHandler handler, IEntry view)
		{
			AndroidX.AppCompat.Widget.AppCompatEditText editText = handler.PlatformView;
			if (editText != null)
			{
				editText.SetTextColor(TextPrimary);
				editText.SetHintTextColor(TextTertiary);
				editText.BackgroundTintList = EntryUnderlineStates;
			}
		});

		// 标题/选择行右箭头像素级垂直居中：消除 Android TextView 默认 IncludeFontPadding 及无下沉字形导致的光学偏上。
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

		// 按钮像素级居中对齐：
		//   1. 设置页 32dp 圆形「?」帮助按钮：清除 Android MaterialButton 默认 6dp 上下 inset/minSize/fontPadding，
		//      按真实字形包围盒垂直居中，确保「?」正居圆形中心不被挤扁或偏上；
		//   2. 视频页「选择视频」按钮：关闭多余 fontPadding，保证左侧 upload 图标与文字严格中轴对齐。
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

	/// <summary>
	/// 计算真实字形墨迹中心相对于 FontMetrics 盒中心的垂直偏差，用整像素内边距抵消，
	/// 使无 descender 字符（如 "ALH Pro"、"?"、"›"）的视觉中轴与相邻图标/圆形容器精确对齐。
	/// </summary>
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
			// 在 includeFontPadding=false 下，基线距顶为 -fm.Ascent，行盒高度 = fm.Descent - fm.Ascent：
			// 盒中心相对基线 = (fm.Ascent + fm.Descent) / 2；墨迹中心相对基线 = (bounds.Top + bounds.Bottom) / 2。
			// 差值 delta > 0 说明墨迹比盒中心偏上，需增加 top padding（2 * delta）把居中内容下移 delta。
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
