using System;
using System.Threading;
using System.Threading.Tasks;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

/// <summary>
/// 主标签页统一品牌页头：仅「AP 徽标 + ALH Pro」，整行可点按打开官网。
/// 视觉、无障碍语义、轻按压反馈与防重复触发集中在同一处，页面只传入既有控件与宿主 Page；
/// 独立二级页（如启动协议页）不套用本页头，保留自己的返回/协议布局。
/// </summary>
public static class BrandHeader
{
	public const string Title = "ALH Pro";
	public const double IconSize = 28.0;
	public const double IconInnerSize = 26.0;
	public const double IconCornerRadius = 7.0;
	public const double IconBorderThickness = 1.0;
	/// <summary>纯黑 AP 图标在深黑 #0E0F11 页底上的 1dp 暗灰细描边，清晰界定左边界并与下方卡片左沿齐平。</summary>
	public const string IconBorderHex = "#2C3038";
	public static readonly Color IconBorderColor = Color.FromArgb(IconBorderHex);
	public const string IconFrameStyleId = "ALHBrandHeaderIconFrame";
	public const string TitleStyleId = "ALHBrandHeaderTitle";
	public const double Spacing = 8.0;
	public const double MinTouchHeight = 44.0;
	public const string AccessibilityDescription = "ALH Pro 官网，点按打开";
	public const string AccessibilityHint = "在浏览器中打开 ALH Pro 官网";

	public static void Configure(HorizontalStackLayout row, Image icon, Label label, Page owner)
	{
		if (row == null || owner == null)
		{
			return;
		}
		row.IsVisible = true;
		row.Spacing = Spacing;
		row.HeightRequest = MinTouchHeight;
		row.MinimumHeightRequest = MinTouchHeight;
		row.HorizontalOptions = LayoutOptions.Fill;
		row.VerticalOptions = LayoutOptions.Center;
		row.BackgroundColor = Colors.Transparent;
		// 页面模板可能先挂了旧手势/标记：统一清掉，保证只保留这里的一组品牌手势与语义。
		row.GestureRecognizers.Clear();

		Border iconFrame = null;
		if (icon != null)
		{
			icon.IsVisible = true;
			icon.Source = ImageSource.FromFile("logo.png");
			icon.WidthRequest = IconInnerSize;
			icon.HeightRequest = IconInnerSize;
			icon.Aspect = Aspect.AspectFit;
			icon.VerticalOptions = LayoutOptions.Center;
			icon.HorizontalOptions = LayoutOptions.Center;
			icon.InputTransparent = true;

			if (row.Children.Count > 0 && row.Children[0] is Border existingFrame && ReferenceEquals(existingFrame.Content, icon))
			{
				iconFrame = existingFrame;
			}
			else
			{
				if (icon.Parent is Border oldBorder && ReferenceEquals(oldBorder.Content, icon))
				{
					oldBorder.Content = null;
				}
				iconFrame = new Border();
			}
			iconFrame.StyleId = IconFrameStyleId;
			iconFrame.IsVisible = true;
			iconFrame.WidthRequest = IconSize;
			iconFrame.HeightRequest = IconSize;
			iconFrame.BackgroundColor = Colors.Black;
			iconFrame.Stroke = new SolidColorBrush(IconBorderColor);
			iconFrame.StrokeThickness = IconBorderThickness;
			iconFrame.StrokeShape = new RoundRectangle
			{
				CornerRadius = new CornerRadius(IconCornerRadius)
			};
			iconFrame.Padding = new Thickness(0.0);
			iconFrame.VerticalOptions = LayoutOptions.Center;
			iconFrame.HorizontalOptions = LayoutOptions.Start;
			iconFrame.InputTransparent = true;
		}
		if (label != null)
		{
			label.StyleId = TitleStyleId;
			label.IsVisible = true;
			label.Text = Title;
			label.FontSize = DesignV2.FontNav;
			label.FontAttributes = FontAttributes.Bold;
			label.TextColor = DesignV2.TextPrimary;
			label.VerticalOptions = LayoutOptions.Center;
			label.VerticalTextAlignment = TextAlignment.Center;
			label.LineHeight = 1.0;
			label.LineBreakMode = LineBreakMode.NoWrap;
			label.InputTransparent = true;
		}

		// 确保容器里严格按 [iconFrame(含 icon), label] 顺序挂载且不重复：
		// UpscalePage / VideoJobPageBase 传入空 row，SettingsPage 可能已先手动 Add，这里统一收口。
		int expectedCount = (iconFrame != null ? 1 : 0) + (label != null ? 1 : 0);
		bool childrenMatched = row.Children.Count == expectedCount;
		if (childrenMatched)
		{
			int idx = 0;
			if (iconFrame != null && (!ReferenceEquals(row.Children[idx++], iconFrame) || !ReferenceEquals(iconFrame.Content, icon)))
			{
				childrenMatched = false;
			}
			if (label != null && !ReferenceEquals(row.Children[idx++], label))
			{
				childrenMatched = false;
			}
		}
		if (!childrenMatched)
		{
			row.Children.Clear();
			if (iconFrame != null)
			{
				if (!ReferenceEquals(iconFrame.Content, icon))
				{
					iconFrame.Content = icon;
				}
				row.Children.Add(iconFrame);
			}
			if (label != null)
			{
				row.Children.Add(label);
			}
		}

		row.SetValue(SemanticProperties.DescriptionProperty, AccessibilityDescription);
		row.SetValue(SemanticProperties.HintProperty, AccessibilityHint);

		int opening = 0;
		TapGestureRecognizer tap = new TapGestureRecognizer();
		tap.Tapped += async delegate(object sender, TappedEventArgs e)
		{
			if (Interlocked.Exchange(ref opening, 1) != 0)
			{
				return;
			}
			try
			{
				PlayPressFeedback(row);
				await AppLinks.OpenAsync(owner, AppLinks.Website);
			}
			catch
			{
				// AppLinks 已捕获浏览器/弹窗异常；这里只守护 async void 事件边界，避免双击或页面销毁时崩溃。
			}
			finally
			{
				Interlocked.Exchange(ref opening, 0);
			}
		};
		row.GestureRecognizers.Add(tap);
	}

	private static void PlayPressFeedback(VisualElement row)
	{
		try
		{
			row.CancelAnimations();
			_ = AnimatePressFeedbackAsync(row);
		}
		catch
		{
		}
	}

	private static async Task AnimatePressFeedbackAsync(VisualElement row)
	{
		try
		{
			await row.ScaleTo(0.97, 70, Easing.CubicOut);
			await row.ScaleTo(1.0, 110, Easing.CubicOut);
		}
		catch
		{
		}
	}
}
