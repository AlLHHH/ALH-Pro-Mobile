using System;
using System.CodeDom.Compiler;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

[XamlFilePath("Controls\\SlideRow.xaml")]
public class SlideRow : ContentView
{
	private const double RowHeight = 42.0;

	private const double LabelWidth = 78.0;

	private const double ValueWidth = 46.0;

	private const double ColumnGap = 10.0;

	private int _decimals;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label TitleLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Slider ValueSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label ValueLabel;

	public int Decimals
	{
		get
		{
			return _decimals;
		}
		set
		{
			_decimals = value;
			ValueLabel.Text = Fmt(ValueSlider.Value);
		}
	}

	public string Title
	{
		get
		{
			return TitleLabel.Text;
		}
		set
		{
			TitleLabel.Text = value;
		}
	}

	public double Minimum
	{
		get
		{
			return ValueSlider.Minimum;
		}
		set
		{
			ValueSlider.Minimum = value;
		}
	}

	public double Value
	{
		get
		{
			return ValueSlider.Value;
		}
		set
		{
			ValueSlider.Value = value;
		}
	}

	public double DefaultValue
	{
		get
		{
			return ValueSlider.Minimum;
		}
		set
		{
			ValueSlider.Value = value;
		}
	}

	public double Maximum
	{
		get
		{
			return ValueSlider.Maximum;
		}
		set
		{
			ValueSlider.Maximum = value;
		}
	}

	public event Action? ValueChanged;

	public SlideRow()
	{
		InitializeComponent();
		ValueSlider.ValueChanged += delegate(object? _, ValueChangedEventArgs e)
		{
			ValueLabel.Text = Fmt(e.NewValue);
			this.ValueChanged?.Invoke();
		};
		ValueLabel.Text = Fmt(ValueSlider.Value);
	}

	private string Fmt(double v)
	{
		if (Decimals > 0)
		{
			return v.ToString("F" + Decimals);
		}
		return ((int)v).ToString();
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

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("TitleLabel")]
	[MemberNotNull("ValueSlider")]
	[MemberNotNull("ValueLabel")]
	private void InitializeComponent()
	{
		Label label = new Label();
		Slider slider = new Slider();
		Label label2 = new Label();
		Grid grid = new Grid();
		SlideRow slideRow;
		NameScope nameScope = (NameScope)(NameScope.GetNameScope(slideRow = this) ?? new NameScope());
		NameScope.SetNameScope(slideRow, nameScope);
		grid.transientNamescope = nameScope;
		label.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("TitleLabel", (object)label);
		if (label.StyleId == null)
		{
			label.StyleId = "TitleLabel";
		}
		slider.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ValueSlider", (object)slider);
		if (slider.StyleId == null)
		{
			slider.StyleId = "ValueSlider";
		}
		label2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ValueLabel", (object)label2);
		if (label2.StyleId == null)
		{
			label2.StyleId = "ValueLabel";
		}
		TitleLabel = label;
		ValueSlider = slider;
		ValueLabel = label2;
		slideRow.SetValue(VisualElement.HeightRequestProperty, RowHeight);
		grid.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(LabelWidth)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(ValueWidth))));
		grid.SetValue(Grid.ColumnSpacingProperty, ColumnGap);
		label.SetValue(Label.TextProperty, "");
		label.SetValue(Label.TextColorProperty, Theme("TextSecondary", "#A8ADB5"));
		label.SetValue(Label.FontSizeProperty, 13.5);
		label.SetValue(Label.MaxLinesProperty, 1);
		label.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
		label.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		grid.Children.Add(label);
		slider.SetValue(Grid.ColumnProperty, 1);
		slider.SetValue(Slider.MinimumProperty, 0.0);
		slider.SetValue(Slider.MaximumProperty, 100.0);
		slider.SetValue(Slider.ValueProperty, 0.0);
		slider.SetValue(Slider.MinimumTrackColorProperty, Theme("Primary", "#4C8DFF"));
		slider.SetValue(Slider.MaximumTrackColorProperty, Theme("Surface3", "#2A2D32"));
		slider.SetValue(Slider.ThumbColorProperty, Theme("TextPrimary", "#F2F3F5"));
		slider.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		slider.SetValue(VisualElement.HeightRequestProperty, 24.0);
		grid.Children.Add(slider);
		label2.SetValue(Grid.ColumnProperty, 2);
		label2.SetValue(Label.TextProperty, "0");
		label2.SetValue(Label.TextColorProperty, Theme("TextTertiary", "#8A9099"));
		label2.SetValue(Label.FontSizeProperty, 12.5);
		label2.SetValue(Label.FontFamilyProperty, "monospace");
		label2.SetValue(Label.MaxLinesProperty, 1);
		label2.SetValue(Label.LineBreakModeProperty, LineBreakMode.NoWrap);
		label2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		label2.SetValue(Label.HorizontalTextAlignmentProperty, TextAlignment.End);
		grid.Children.Add(label2);
		slideRow.SetValue(ContentView.ContentProperty, grid);
	}
}
