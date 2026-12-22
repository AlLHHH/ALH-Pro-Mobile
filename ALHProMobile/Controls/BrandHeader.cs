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
/// 支持浅/深双主题自动换肤与弹性按压反馈。
/// </summary>
public static class BrandHeader
{
	public const string Title = "ALH Pro";
	public const double IconSize = 28.0;
	public const double IconInnerSize = 21.0;
	public const double IconCornerRadius = 7.0;
	public const double IconBorderThickness = 1.0;
	public const string IconBorderHex = "#303030";
	public static readonly Color IconBorderColor = Color.FromArgb(IconBorderHex);
	public const string IconFrameStyleId = "ALHBrandHeaderIconFrame";
	public const string TitleStyleId = "ALHBrandHeaderTitle";
	public const double Spacing = 10.0;
	public const double MinTouchHeight = 44.0;
	public const string AccessibilityDescription = "ALH Pro 官网，点按打开";
	public const string AccessibilityHint = "在浏览器中打开 ALH Pro 官网";

	// A separate auto-sized title row keeps scrolling content clear of the status bar.
	public static void FloatOver(Grid root, VerticalStackLayout header, ScrollView scroll, VerticalStackLayout body)
	{
		root.RowSpacing = 0;
		header.Padding = new Thickness(DesignV2.Space16, 0);
		Grid.SetRow(header, 0);
		Grid.SetRow(scroll, 1);
		Grid.SetRowSpan(scroll, 1);
		var p = body.Padding;
		// Keep interactive content above the navigation bar. Android handles the system inset separately.
		scroll.Margin = new Thickness(0, 0, 0, DesignV2.NavHeight + DesignV2.NavBottomGap + DesignV2.Space8);
		body.Padding = new Thickness(p.Left, 4, p.Right, DesignV2.Space8);
	}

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
			DesignV2.BindStroke(iconFrame, "BrandIconBorder");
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
			DesignV2.BindText(label, "TextPrimary");
			label.VerticalOptions = LayoutOptions.Center;
			label.VerticalTextAlignment = TextAlignment.Center;
			label.LineHeight = 1.0;
			label.LineBreakMode = LineBreakMode.NoWrap;
			label.InputTransparent = true;
		}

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
			if (SpringMotion.IsReducedMotion())
			{
				return;
			}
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
			await row.ScaleTo(0.985, SpringMotion.PressDownMs, Easing.CubicOut);
			await row.ScaleTo(1.0, SpringMotion.PressReleaseMs, SpringMotion.SpringSnappy);
		}
		catch
		{
		}
	}
}
