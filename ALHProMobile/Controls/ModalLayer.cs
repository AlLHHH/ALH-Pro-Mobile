using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ALHProMobile.Resources.Styles;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

// UI thread only. Cached pages can finish jobs while another tab is visible.
internal sealed class ModalLayer
{
	private static readonly ConditionalWeakTable<Page, ModalLayer> Layers = new();
	internal static event Action? Changed;
	private readonly List<VisualElement> _stack = new();
	private TaskCompletionSource<string?>? _sheet;

	internal static bool Blocks(Page? page) =>
		page != null && Layers.TryGetValue(page, out var state) && (state._sheet != null || state._stack.Count != 0);

	internal static void Track(VisualElement overlay)
	{
		Element? owner = overlay.Parent;
		while (owner != null && owner is not Page) owner = owner.Parent;
		if (owner is not Page page) return;
		var state = Layers.GetValue(page, _ => new ModalLayer());
		if (state._stack.Contains(overlay)) return;
		state._stack.Add(overlay);
		overlay.PropertyChanged += state.OnVisibility;
		Changed?.Invoke();
	}

	private void OnVisibility(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(VisualElement.IsVisible) || sender is not VisualElement overlay || overlay.IsVisible) return;
		overlay.PropertyChanged -= OnVisibility;
		_stack.Remove(overlay);
		Changed?.Invoke();
	}

	internal static bool Dismiss(Page? page)
	{
		if (page == null || !Layers.TryGetValue(page, out var state)) return false;
		if (state._sheet != null)
		{
			state._sheet.TrySetResult(null);
			return true;
		}
		if (state._stack.Count == 0) return false;
		state._stack[^1].IsVisible = false;
		return true;
	}

	// Keep the picker in the same safe area and theme as the page. The original Picker
	// remains the owner of validation, saved selection and dependent controls.
	internal static async Task<string?> ChooseAsync(Page page, string title, string[] options, string? selected = null)
	{
		if (Blocks(page) || options.Length == 0 || page is not ContentPage { Content: Grid root }) return null;
		var state = Layers.GetValue(page, _ => new ModalLayer());
		var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
		void Cancel(object? sender, EventArgs e) => result.TrySetResult(null);

		var scrim = new BoxView();
		scrim.SetDynamicResource(BoxView.ColorProperty, "OverlayMask");
		var outside = new TapGestureRecognizer();
		outside.Tapped += Cancel;
		scrim.GestureRecognizers.Add(outside);

		var choices = new VerticalStackLayout { Spacing = 4 };
		foreach (var option in options)
		{
			bool active = option == selected;
			var label = new Label
			{
				Text = option, FontSize = DesignV2.FontButton,
				FontAttributes = active ? FontAttributes.Bold : FontAttributes.None,
				VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.WordWrap
			};
			DesignV2.BindText(label, "TextPrimary");
			var mark = new Border
			{
				HeightRequest = 20, WidthRequest = 20, StrokeThickness = active ? 6 : 1.5,
				StrokeShape = new RoundRectangle { CornerRadius = 10 },
				VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center
			};
			DesignV2.BindStroke(mark, active ? "Primary" : "TextQuaternary");
			var line = new Grid
			{
				ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
				ColumnSpacing = 12, InputTransparent = true
			};
			line.Add(label);
			line.Add(mark, 1);
			var row = new Border
			{
				MinimumHeightRequest = 56, Padding = new Thickness(16, 12), StrokeThickness = 0,
				StrokeShape = new RoundRectangle { CornerRadius = 14 }, Content = line
			};
			DesignV2.BindBg(row, active ? "Surface2" : "Surface1");
			SemanticProperties.SetDescription(row, active ? option + "，已选中" : option);
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) => result.TrySetResult(option);
			row.GestureRecognizers.Add(tap);
			choices.Children.Add(row);
		}
		var heading = new Label
		{
			Text = title, FontSize = DesignV2.FontTitle, FontAttributes = FontAttributes.Bold,
			Margin = new Thickness(16, 4, 16, 8)
		};
		DesignV2.BindText(heading, "TextPrimary");
		var cancel = new Button { Text = "取消" };
		DesignV2.ApplySecondaryButton(cancel, DesignV2.HeightRow);
		cancel.Clicked += Cancel;
		var content = new VerticalStackLayout { Spacing = 10 };
		content.Children.Add(heading);
		content.Children.Add(new ScrollView { Content = choices, MaximumHeightRequest = Math.Max(120, root.Height * 0.55) });
		content.Children.Add(cancel);
		var sheet = new Border
		{
			Padding = new Thickness(16, 20, 16, 16), VerticalOptions = LayoutOptions.End,
			StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(24, 24, 0, 0) },
			Content = content
		};
		DesignV2.BindBg(sheet, "Surface1");
		var overlay = new Grid { ZIndex = 100 };
		Grid.SetRowSpan(overlay, Math.Max(1, root.RowDefinitions.Count));
		Grid.SetColumnSpan(overlay, Math.Max(1, root.ColumnDefinitions.Count));
		overlay.Children.Add(scrim);
		overlay.Children.Add(sheet);

		state._sheet = result;
		page.Disappearing += Cancel;
		try
		{
			bool animate = !SpringMotion.IsReducedMotion();
			if (animate)
			{
				scrim.Opacity = 0;
				sheet.TranslationY = 48;
				sheet.Opacity = 0;
			}
			root.Children.Add(overlay);
			Changed?.Invoke();
			if (animate)
			{
				await Task.WhenAll(scrim.FadeTo(1, 300, SpringMotion.SpringOut),
					sheet.TranslateTo(0, 0, SpringMotion.ExpandMs, SpringMotion.SpringOut),
					sheet.FadeTo(1, 240, Easing.CubicOut));
			}
			string? choice = await result.Task;
			if (animate && page.IsLoaded)
			{
				await Task.WhenAll(scrim.FadeTo(0, SpringMotion.CollapseMs, Easing.CubicInOut),
					sheet.TranslateTo(0, 40, SpringMotion.CollapseMs, Easing.CubicInOut),
					sheet.FadeTo(0, SpringMotion.CollapseMs, Easing.CubicInOut));
			}
			return choice;
		}
		finally
		{
			page.Disappearing -= Cancel;
			state._sheet = null;
			root.Children.Remove(overlay);
			Changed?.Invoke();
		}
	}
}
