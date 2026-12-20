using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace ALHProMobile.Controls;

[XamlFilePath("Controls\\PillGroup.xaml")]
public class PillGroup : ContentView
{
	private const double PillHeight = 36.0;

	private const double PillCornerRadius = 10.0;

	private const double PillFontSize = 13.5;

	private const double PillGap = 8.0;

	private const double PressScale = 0.96;

	private const uint PressMs = 70u;

	private readonly List<Button> _buttons = new List<Button>();

	private readonly HashSet<int> _disabled = new HashSet<int>();

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private FlexLayout Pills;

	public int SelectedIndex { get; private set; }

	public IReadOnlyList<string> Options { get; private set; } = Array.Empty<string>();

	public int CountOptions => _buttons.Count;

	public event Action? SelectionChanged;

	public event Action<int>? DisabledTapped;

	public PillGroup()
	{
		InitializeComponent();
	}

	public void SetOptions(IEnumerable<string> options)
	{
		Pills.Clear();
		_buttons.Clear();
		_disabled.Clear();
		SelectedIndex = -1;
		Options = options.ToList();
		int num = 0;
		foreach (string option in Options)
		{
			int idx = num;
			Button button = new Button
			{
				Text = option,
				FontSize = PillFontSize,
				FontAttributes = FontAttributes.None,
				HeightRequest = PillHeight,
				Padding = new Thickness(14.0, 0.0),
				CornerRadius = (int)PillCornerRadius,
				BackgroundColor = Theme("Surface2", "#202226"),
				TextColor = Theme("TextSecondary", "#A8ADB5"),
				BorderColor = Theme("HairlineSoft", "#26292E"),
				BorderWidth = 1.0,
				Margin = new Thickness(0.0, 2.0, PillGap, 2.0),
				HorizontalOptions = LayoutOptions.Start,
				VerticalOptions = LayoutOptions.Center
			};
			button.Clicked += delegate
			{
				if (_disabled.Contains(idx))
				{
					this.DisabledTapped?.Invoke(idx);
				}
				else
				{
					Select(idx);
				}
			};
			button.Pressed += delegate
			{
				if (!_disabled.Contains(idx))
				{
					Press(button, PressScale);
				}
			};
			button.Released += delegate
			{
				Press(button, 1.0);
			};
			_buttons.Add(button);
			Pills.Children.Add(button);
			num++;
		}
		if (_buttons.Count > 0)
		{
			Select(0);
		}
	}

	public void Disable(int index)
	{
		if (index >= 0 && index < _buttons.Count && _disabled.Add(index))
		{
			Paint(index);
		}
	}

	public void Enable(int index)
	{
		if (index >= 0 && index < _buttons.Count && _disabled.Remove(index))
		{
			// 一次 RefreshSelection 即可把该胶囊从禁用色恢复为选中/未选中色，避免重复 Paint。
			RefreshSelection();
		}
	}

	private void Paint(int i)
	{
		Button button = _buttons[i];
		if (_disabled.Contains(i))
		{
			button.BackgroundColor = Theme("Surface1", "#17181B");
			button.TextColor = Theme("TextDisabled", "#606670");
			button.BorderColor = Theme("Surface2", "#202226");
			button.FontAttributes = FontAttributes.None;
		}
		else if (i == SelectedIndex)
		{
			button.BackgroundColor = Theme("PrimarySoft", "#244C8DFF");
			button.TextColor = Theme("Primary", "#4C8DFF");
			button.BorderColor = Theme("Primary", "#4C8DFF");
			button.FontAttributes = FontAttributes.Bold;
		}
		else
		{
			button.BackgroundColor = Theme("Surface2", "#202226");
			button.TextColor = Theme("TextSecondary", "#A8ADB5");
			button.BorderColor = Theme("HairlineSoft", "#26292E");
			button.FontAttributes = FontAttributes.None;
		}
	}

	private void RefreshSelection()
	{
		for (int i = 0; i < _buttons.Count; i++)
		{
			Paint(i);
		}
	}

	public void Select(int index)
	{
		if (index < 0 || index >= _buttons.Count || index == SelectedIndex || _disabled.Contains(index))
		{
			return;
		}
		SelectedIndex = index;
		RefreshSelection();
		this.SelectionChanged?.Invoke();
	}

	private static void Press(View pill, double scale)
	{
		try
		{
			pill.CancelAnimations();
			_ = pill.ScaleTo(scale, PressMs, Easing.CubicOut);
		}
		catch
		{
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

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("Pills")]
	private void InitializeComponent()
	{
		FlexLayout flexLayout = new FlexLayout();
		PillGroup pillGroup;
		NameScope nameScope = (NameScope)(NameScope.GetNameScope(pillGroup = this) ?? new NameScope());
		NameScope.SetNameScope(pillGroup, nameScope);
		flexLayout.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("Pills", (object)flexLayout);
		if (flexLayout.StyleId == null)
		{
			flexLayout.StyleId = "Pills";
		}
		Pills = flexLayout;
		flexLayout.SetValue(FlexLayout.WrapProperty, FlexWrap.Wrap);
		flexLayout.SetValue(FlexLayout.AlignItemsProperty, FlexAlignItems.Center);
		flexLayout.SetValue(FlexLayout.JustifyContentProperty, FlexJustify.Start);
		pillGroup.SetValue(ContentView.ContentProperty, flexLayout);
	}
}
