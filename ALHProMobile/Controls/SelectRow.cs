using System;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

/// <summary>
/// 一行「标签 + 当前值 + ›」的只读选择行，用于替代原生 Picker 的丑陋弹窗入口。
/// 点击只负责触发 <see cref="Tapped"/>，具体弹出什么由调用方决定。
/// </summary>
public class SelectRow : ContentView
{
	public const string ChevronStyleId = "ALHSelectRowChevron";

	private const double RowHeight = 52.0;

	private const double RowRadius = 12.0;

	private const double RowInset = 14.0;

	private const double DisabledOpacity = 0.45;

	private const double PressScale = 0.985;

	private const double PressOpacity = 0.8;

	private readonly Label _titleLabel;

	private readonly Label _valueLabel;

	private readonly Label _chevron;

	private readonly Border _frame;

	public static readonly BindableProperty TitleProperty = BindableProperty.Create(
		nameof(Title),
		typeof(string),
		typeof(SelectRow),
		string.Empty,
		propertyChanged: OnTitleChanged);

	public static readonly BindableProperty ValueTextProperty = BindableProperty.Create(
		nameof(ValueText),
		typeof(string),
		typeof(SelectRow),
		string.Empty,
		propertyChanged: OnValueTextChanged);

	public static readonly BindableProperty IsRowEnabledProperty = BindableProperty.Create(
		nameof(IsRowEnabled),
		typeof(bool),
		typeof(SelectRow),
		true,
		propertyChanged: OnIsRowEnabledChanged);

	public string Title
	{
		get
		{
			return (string)GetValue(TitleProperty) ?? string.Empty;
		}
		set
		{
			SetValue(TitleProperty, value);
		}
	}

	public string ValueText
	{
		get
		{
			return (string)GetValue(ValueTextProperty) ?? string.Empty;
		}
		set
		{
			SetValue(ValueTextProperty, value);
		}
	}

	public bool IsRowEnabled
	{
		get
		{
			return (bool)GetValue(IsRowEnabledProperty);
		}
		set
		{
			SetValue(IsRowEnabledProperty, value);
		}
	}

	public event EventHandler? Tapped;

	public SelectRow()
	{
		_titleLabel = new Label
		{
			Text = string.Empty,
			FontSize = 14.0,
			TextColor = Theme("TextPrimary", "#F2F3F5"),
			MaxLines = 1,
			LineBreakMode = LineBreakMode.TailTruncation,
			VerticalOptions = LayoutOptions.Center,
			VerticalTextAlignment = TextAlignment.Center
		};
		_valueLabel = new Label
		{
			Text = string.Empty,
			FontSize = 13.5,
			TextColor = Theme("TextTertiary", "#8A9099"),
			MaxLines = 1,
			LineBreakMode = LineBreakMode.TailTruncation,
			HorizontalTextAlignment = TextAlignment.End,
			VerticalOptions = LayoutOptions.Center,
			VerticalTextAlignment = TextAlignment.Center
		};
		_chevron = new Label
		{
			StyleId = ChevronStyleId,
			Text = "›",
			FontSize = 16.0,
			TextColor = Theme("TextQuaternary", "#68707A"),
			MaxLines = 1,
			LineBreakMode = LineBreakMode.NoWrap,
			LineHeight = 1.0,
			HorizontalTextAlignment = TextAlignment.End,
			VerticalOptions = LayoutOptions.Center,
			VerticalTextAlignment = TextAlignment.Center
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 8.0,
			Padding = new Thickness(RowInset, 0.0)
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.6, GridUnitType.Star)));
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
		grid.Children.Add(_titleLabel);
		grid.Children.Add(_valueLabel);
		grid.Children.Add(_chevron);
		Grid.SetColumn(_titleLabel, 0);
		Grid.SetColumn(_valueLabel, 1);
		Grid.SetColumn(_chevron, 2);
		_frame = new Border
		{
			BackgroundColor = Theme("Surface2", "#202226"),
			Stroke = Theme("HairlineSoft", "#26292E"),
			StrokeThickness = 1.0,
			StrokeShape = new RoundRectangle
			{
				CornerRadius = new CornerRadius(RowRadius)
			},
			Padding = new Thickness(0.0),
			HeightRequest = RowHeight,
			Content = grid
		};
		HeightRequest = RowHeight;
		HorizontalOptions = LayoutOptions.Fill;
		VerticalOptions = LayoutOptions.Center;
		Content = _frame;
		TapGestureRecognizer tap = new TapGestureRecognizer();
		tap.Tapped += OnRowTapped;
		GestureRecognizers.Add(tap);
		ApplyEnabledState();
	}

	private static void OnTitleChanged(BindableObject bindable, object oldValue, object newValue)
	{
		SelectRow row = (SelectRow)bindable;
		if (row._titleLabel != null)
		{
			row._titleLabel.Text = newValue as string ?? string.Empty;
		}
	}

	private static void OnValueTextChanged(BindableObject bindable, object oldValue, object newValue)
	{
		SelectRow row = (SelectRow)bindable;
		if (row._valueLabel != null)
		{
			row._valueLabel.Text = newValue as string ?? string.Empty;
		}
	}

	private static void OnIsRowEnabledChanged(BindableObject bindable, object oldValue, object newValue)
	{
		((SelectRow)bindable).ApplyEnabledState();
	}

	private void ApplyEnabledState()
	{
		try
		{
			Opacity = IsRowEnabled ? 1.0 : DisabledOpacity;
		}
		catch
		{
		}
	}

	private void OnRowTapped(object sender, TappedEventArgs e)
	{
		if (!IsRowEnabled)
		{
			return;
		}
		EventHandler? handler = Tapped;
		handler?.Invoke(this, EventArgs.Empty);
		PlayPressFeedback();
	}

	private int _pressVersion;

	private async void PlayPressFeedback()
	{
		// 快速连点时旧动画被 Cancel 后仍会走到各自的 finally；用版本号确保只有最后一次
		// 动画负责把 Opacity/Scale 复位，避免两次动画互相踩状态造成闪烁或停在半透明。
		int version = ++_pressVersion;
		try
		{
			this.CancelAnimations();
			await Task.WhenAll(this.ScaleTo(PressScale, 70u, Easing.CubicOut), this.FadeTo(PressOpacity, 70u, Easing.CubicOut));
			if (version != _pressVersion)
			{
				return;
			}
			await Task.WhenAll(this.ScaleTo(1.0, 110u, Easing.CubicOut), this.FadeTo(1.0, 110u, Easing.CubicOut));
		}
		catch
		{
		}
		finally
		{
			if (version == _pressVersion)
			{
				Opacity = IsRowEnabled ? 1.0 : DisabledOpacity;
				Scale = 1.0;
			}
		}
	}

	private static Color Theme(string key, string fallbackHex)
	{
		try
		{
			ResourceDictionary resources = Application.Current?.Resources;
			if (resources != null && resources.TryGetValue(key, out object value) && value is Color color)
			{
				return color;
			}
		}
		catch
		{
		}
		return Color.FromArgb(fallbackHex);
	}
}
