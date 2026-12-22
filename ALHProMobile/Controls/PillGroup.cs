using System;
using System.Collections.Generic;
using System.Linq;
using ALHProMobile.Resources.Styles;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

/// <summary>短选项使用等宽分段。长文案使用两列网格，允许文字随系统字号折行。</summary>
public class PillGroup : ContentView
{
	private const double TrackHeight = DesignV2.HeightChip;
	private const double TrackRadius = 16.0;
	private const double TrackPad = 3.0;
	private const double PillHeight = DesignV2.HeightChip;
	private const double PillCornerRadius = 16.0;
	private const double PillFontSize = 13.0;
	private const double PressScale = 0.985;

	private readonly List<Border> _cells = new List<Border>();
	private readonly List<Label> _labels = new List<Label>();
	private readonly HashSet<int> _disabled = new HashSet<int>();

	private bool _segmentedMode;
	private Border? _trackFrame;
	private Grid? _segmentHost;
	private Border? _sliderPill;
	private bool _themeSubscribed;

	public int SelectedIndex { get; private set; } = -1;

	public IReadOnlyList<string> Options { get; private set; } = Array.Empty<string>();

	public int CountOptions => _cells.Count;

	public event Action? SelectionChanged;

	public event Action<int>? DisabledTapped;

	public PillGroup()
	{
		HorizontalOptions = LayoutOptions.Fill;
		EnsureThemeHook();
	}

	private void EnsureThemeHook()
	{
		if (_themeSubscribed)
		{
			return;
		}
		_themeSubscribed = true;
		WeakReference<PillGroup> weak = new WeakReference<PillGroup>(this);
		Action<bool>? handler = null;
		handler = delegate
		{
			if (weak.TryGetTarget(out PillGroup target))
			{
				target.RefreshSelection(animate: false);
#if ANDROID
				// Android 的换行标签会缓存文字样式，换肤时也刷新未切换粗细的按钮。
				foreach (var label in target._labels)
				{
					label.Handler?.UpdateValue(nameof(ILabel.Text));
				}
#endif
			}
			else if (handler != null)
			{
				DesignV2.ThemeChanged -= handler;
			}
		};
		DesignV2.ThemeChanged += handler;
	}

	public void SetOptions(IEnumerable<string> options)
	{
		_cells.Clear();
		_labels.Clear();
		_disabled.Clear();
		_sliderPill = null;
		_segmentHost = null;
		_trackFrame = null;
		SelectedIndex = -1;

		Options = (options ?? Array.Empty<string>()).ToList();
		if (Options.Count == 0)
		{
			Content = null;
			return;
		}

		_segmentedMode = ShouldUseSegmentedTrack(Options);
		if (_segmentedMode)
		{
			BuildSegmentedTrack();
		}
		else
		{
			BuildUniformGrid();
		}

		Select(0);
	}

	private static bool ShouldUseSegmentedTrack(IReadOnlyList<string> items)
	{
		if (items.Count < 2 || items.Count > 4)
		{
			return false;
		}
		double totalUnits = 0.0;
		double maxUnits = 0.0;
		for (int i = 0; i < items.Count; i++)
		{
			double u = VisualUnits(items[i]);
			totalUnits += u;
			if (u > maxUnits) maxUnits = u;
		}
		// 覆盖「通用/动漫/细节/高清」「自动/原尺寸修复/关」「自动/GPU (Vulkan)/CPU」「智能检测/动漫模式/手动模式」
		return totalUnits <= 16.5 && maxUnits <= (items.Count == 4 ? 5.0 : 8.5);
	}

	private static double VisualUnits(string? s)
	{
		if (string.IsNullOrEmpty(s)) return 1.0;
		double u = 0.0;
		foreach (char c in s)
		{
			u += c > 0x7F ? 1.0 : 0.56;
		}
		return Math.Max(1.2, u);
	}

	private void BuildSegmentedTrack()
	{
		int count = Options.Count;
		Grid host = new Grid
		{
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Fill
		};
		for (int i = 0; i < count; i++)
		{
			host.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		}

		// 悬浮高亮滑块胶囊（放最底层，靠 TranslationX 物理弹簧滑移）
		Border slider = new Border
		{
			BackgroundColor = DesignV2.CurPillActiveBg,
			Stroke = new SolidColorBrush(DesignV2.CurPillActiveStroke),
			StrokeThickness = 0.5,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(TrackRadius - TrackPad) },
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Fill,
			InputTransparent = true
		};
		Grid.SetColumn(slider, 0);
		host.Children.Add(slider);

		for (int i = 0; i < count; i++)
		{
			int idx = i;
			Label lbl = new Label
			{
				Text = Options[i],
				FontSize = PillFontSize,
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Center,
				HorizontalTextAlignment = TextAlignment.Center,
				VerticalTextAlignment = TextAlignment.Center,
				MaxLines = 2,
				LineBreakMode = LineBreakMode.WordWrap,
				InputTransparent = true
			};
			Border cell = new Border
			{
				BackgroundColor = Colors.Transparent,
				StrokeThickness = 0.0,
				Padding = new Thickness(2.0, 5.0),
				MinimumHeightRequest = TrackHeight - TrackPad * 2.0,
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Fill,
				Content = lbl
			};
			TapGestureRecognizer tap = new TapGestureRecognizer();
			tap.Tapped += delegate
			{
				OnCellTapped(idx);
			};
			cell.GestureRecognizers.Add(tap);
			Grid.SetColumn(cell, i);
			host.Children.Add(cell);
			_cells.Add(cell);
			_labels.Add(lbl);
		}

		Border track = new Border
		{
			MinimumHeightRequest = TrackHeight,
			Padding = new Thickness(TrackPad),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(TrackRadius) },
			HorizontalOptions = LayoutOptions.Fill,
			Content = host
		};
		DesignV2.BindBg(track, "Surface2");

		_trackFrame = track;
		_segmentHost = host;
		_sliderPill = slider;

		host.SizeChanged += delegate
		{
			PositionSlider(animate: false);
		};
		track.SizeChanged += delegate
		{
			PositionSlider(animate: false);
		};
		host.Loaded += delegate
		{
			PositionSlider(animate: false);
		};

		HorizontalOptions = LayoutOptions.Fill;
		Content = track;
	}

	private void BuildUniformGrid()
	{
		int count = Options.Count;
		int cols = count <= 2 ? count : 2;
		int rows = (int)Math.Ceiling(count / (double)cols);

		Grid grid = new Grid
		{
			ColumnSpacing = 8.0,
			RowSpacing = 8.0,
			HorizontalOptions = LayoutOptions.Fill
		};
		for (int c = 0; c < cols; c++)
		{
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		}
		for (int r = 0; r < rows; r++)
		{
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		}

		for (int i = 0; i < count; i++)
		{
			int idx = i;
			Label lbl = new Label
			{
				Text = Options[i],
				FontSize = 12.5,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
				HorizontalTextAlignment = TextAlignment.Center,
				VerticalTextAlignment = TextAlignment.Center,
				MaxLines = 2,
				LineBreakMode = LineBreakMode.WordWrap,
				InputTransparent = true
			};
			Border cell = new Border
			{
				MinimumHeightRequest = PillHeight,
				Padding = new Thickness(8.0, 6.0),
				StrokeThickness = 1.0,
				StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(PillCornerRadius) },
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Center,
				Content = lbl
			};
			TapGestureRecognizer tap = new TapGestureRecognizer();
			tap.Tapped += delegate
			{
				OnCellTapped(idx);
			};
			cell.GestureRecognizers.Add(tap);

			int r = i / cols;
			int c = i % cols;
			Grid.SetRow(cell, r);
			Grid.SetColumn(cell, c);
			// 若最后一行只剩 1 项，跨两列保持齐整
			if (r == rows - 1 && count % cols == 1 && cols == 2)
			{
				Grid.SetColumnSpan(cell, 2);
			}
			grid.Children.Add(cell);
			_cells.Add(cell);
			_labels.Add(lbl);
		}

		HorizontalOptions = LayoutOptions.Fill;
		Content = grid;
	}

	private void OnCellTapped(int idx)
	{
		if (_disabled.Contains(idx))
		{
			DisabledTapped?.Invoke(idx);
			return;
		}
		if (idx >= 0 && idx < _cells.Count)
		{
			_ = SpringMotion.PlayTapBounceAsync(_cells[idx], PressScale);
		}
		Select(idx);
	}

	public void Disable(int index)
	{
		if (index >= 0 && index < _cells.Count && _disabled.Add(index))
		{
			Paint(index);
		}
	}

	public void Enable(int index)
	{
		if (index >= 0 && index < _cells.Count && _disabled.Remove(index))
		{
			RefreshSelection(animate: false);
		}
	}

	public void Select(int index)
	{
		if (index < 0 || index >= _cells.Count || index == SelectedIndex || _disabled.Contains(index))
		{
			return;
		}
		bool hadPrev = SelectedIndex >= 0;
		SelectedIndex = index;
		RefreshSelection(animate: hadPrev);
		SelectionChanged?.Invoke();
	}

	private void RefreshSelection(bool animate = false)
	{
		if (_segmentedMode && _trackFrame != null)
		{
			_trackFrame.BackgroundColor = Theme("Surface2", DesignV2.Surface2Hex);
			_trackFrame.Stroke = new SolidColorBrush(Theme("HairlineSoft", DesignV2.HairlineSoftHex));
		}
		if (_sliderPill != null)
		{
			_sliderPill.BackgroundColor = DesignV2.CurPillActiveBg;
			_sliderPill.Stroke = new SolidColorBrush(DesignV2.CurPillActiveStroke);
		}
		for (int i = 0; i < _cells.Count; i++)
		{
			Paint(i);
		}
		if (_segmentedMode)
		{
			PositionSlider(animate);
		}
	}

	private void PositionSlider(bool animate)
	{
		if (!_segmentedMode || _sliderPill == null || _segmentHost == null || SelectedIndex < 0 || SelectedIndex >= _cells.Count)
		{
			return;
		}
		double totalW = _segmentHost.Width;
		if (totalW <= 1.0)
		{
			return;
		}
		// 滑块随第一列一同测量，切换时只平移，避免修改宽度引起重排。
		double x = totalW * SelectedIndex / _cells.Count;
		_ = SpringMotion.SlideIndicatorAsync(_sliderPill, x, animate ? SpringMotion.SlideMs : 0u);
	}

	private void Paint(int i)
	{
		if (i < 0 || i >= _cells.Count)
		{
			return;
		}
		Border cell = _cells[i];
		Label lbl = _labels[i];

		if (_segmentedMode)
		{
			cell.BackgroundColor = Colors.Transparent;
			cell.StrokeThickness = 0.0;
			if (_disabled.Contains(i))
			{
				DesignV2.BindText(lbl, "TextDisabled");
				lbl.FontAttributes = FontAttributes.None;
			}
			else if (i == SelectedIndex)
			{
				DesignV2.BindText(lbl, "TextPrimary");
				lbl.FontAttributes = FontAttributes.Bold;
			}
			else
			{
				DesignV2.BindText(lbl, "TextSecondary");
				lbl.FontAttributes = FontAttributes.None;
			}
			return;
		}

		if (_disabled.Contains(i))
		{
			cell.BackgroundColor = Theme("Surface1", DesignV2.Surface1Hex);
			cell.Stroke = new SolidColorBrush(Theme("Surface2", DesignV2.Surface2Hex));
			DesignV2.BindText(lbl, "TextDisabled");
			lbl.FontAttributes = FontAttributes.None;
		}
		else if (i == SelectedIndex)
		{
			cell.BackgroundColor = Theme("PrimarySoft", DesignV2.PrimarySoftHex);
			cell.Stroke = new SolidColorBrush(Theme("Primary", DesignV2.PrimaryHex));
			DesignV2.BindText(lbl, "Primary");
			lbl.FontAttributes = FontAttributes.Bold;
		}
		else
		{
			cell.BackgroundColor = Theme("Surface2", DesignV2.Surface2Hex);
			cell.Stroke = new SolidColorBrush(Theme("HairlineSoft", DesignV2.HairlineSoftHex));
			DesignV2.BindText(lbl, "TextSecondary");
			lbl.FontAttributes = FontAttributes.None;
		}
	}

	private static Color Theme(string key, string fallbackHex)
	{
		try
		{
			ResourceDictionary? resources = Application.Current?.Resources;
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
