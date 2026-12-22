using System;
using ALHProMobile.Controls;
using ALHProMobile.Resources.Styles;
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidColor = Android.Graphics.Color;

namespace ALHProMobile;

/// <summary>
/// 底部悬浮导航条（Android 原生实现）。
/// 透明栏只绘制一个随手指移动的纯色胶囊，松手后请求 Shell 切页。
/// 底距和系统手势区由外层容器统一计算。
/// </summary>
public sealed class LiquidGlassTabBarView : FrameLayout
{
	public readonly record struct TabSpec(string ShortTitle, string FullTitle, string IconDrawableName);

	private static readonly TabSpec[] DefaultTabs =
	{
		new("图片", "图片放大", "icon_upx"),
		new("补帧", "视频补帧", "icon_interp"),
		new("超分", "视频超分", "icon_upscale"),
		new("设置", "设置", "icon_settings")
	};

	private const float BarHeightDp = (float)DesignV2.NavHeight;
	private const float InnerInsetHDp = 0f;
	private const float InnerInsetVDp = 4f;
	private const int SlideDurationMs = (int)SpringMotion.SlideMs;

	private readonly float _density;
	private readonly TabSpec[] _tabs;
	private readonly Android.Views.View _indicatorPill;
	private readonly LinearLayout _itemsRow;
	private readonly LinearLayout[] _itemContainers;
	private readonly ImageView[] _itemIcons;
	private readonly TextView[] _itemLabels;
	private readonly PaintDrawable _indicatorDrawable;
	private readonly int _touchSlop;

	private int _selectedIndex;
	private bool _layoutReady;
	private ValueAnimator? _slideAnimator;
	private int _dragPointerId = -1;
	private float _downX;
	private float _downY;
	private float _dragStartTranslation;
	private float _dragCellWidth;
	private bool _pressing;
	private bool _dragging;
	private int _previewIndex = -1;

	public event Action<int>? TabSelected;

	public int SelectedIndex => _selectedIndex;

	public LiquidGlassTabBarView(Context context, TabSpec[]? tabs = null)
		: base(context)
	{
		_tabs = (tabs != null && tabs.Length > 0) ? tabs : DefaultTabs;
		_density = context.Resources?.DisplayMetrics?.Density ?? 3f;
		_touchSlop = Math.Max(1, ViewConfiguration.Get(context)?.ScaledTouchSlop ?? DpInt(8f));

		SetClipChildren(false);
		SetClipToPadding(false);
		Clickable = true; // 拦截点到悬空条空白处的事件，避免误触背后的滚动项

		Background = null;
		Elevation = 0;
		_indicatorDrawable = new PaintDrawable();
		_indicatorDrawable.SetCornerRadius(Dp(BarHeightDp / 2));
		_indicatorPill = new Android.Views.View(context)
		{
			Background = _indicatorDrawable
		};
		int pillH = DpInt(BarHeightDp - InnerInsetVDp * 2f);
		LayoutParams pillLp = new LayoutParams(DpInt(72f), pillH)
		{
			Gravity = GravityFlags.Start | GravityFlags.CenterVertical
		};
		pillLp.LeftMargin = DpInt(InnerInsetHDp);
		AddView(_indicatorPill, pillLp);

		// 导航项等分可用宽度。
		_itemsRow = new LinearLayout(context)
		{
			Orientation = Orientation.Horizontal
		};
		int padH = DpInt(InnerInsetHDp);
		_itemsRow.SetPadding(padH, 0, padH, 0);
		AddView(_itemsRow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

		_itemContainers = new LinearLayout[_tabs.Length];
		_itemIcons = new ImageView[_tabs.Length];
		_itemLabels = new TextView[_tabs.Length];

		int iconSize = DpInt(20f);
		for (int i = 0; i < _tabs.Length; i++)
		{
			int idx = i;
			TabSpec spec = _tabs[i];

			LinearLayout item = new LinearLayout(context)
			{
				Orientation = Orientation.Vertical,
				Clickable = true,
				Focusable = true,
				ContentDescription = spec.FullTitle
			};
			item.SetGravity(GravityFlags.Center);

			ImageView iv = new ImageView(context);
			iv.SetScaleType(ImageView.ScaleType.FitCenter);
			int resId = ResolveDrawableId(context, spec.IconDrawableName);
			if (resId != 0)
			{
				iv.SetImageResource(resId);
			}
			LinearLayout.LayoutParams iconLp = new LinearLayout.LayoutParams(iconSize, iconSize);
			item.AddView(iv, iconLp);

			TextView tv = new TextView(context)
			{
				Text = spec.ShortTitle,
				Gravity = GravityFlags.Center
			};
			tv.SetTextSize(ComplexUnitType.Sp, 10.5f);
			tv.SetSingleLine(true);
			tv.SetIncludeFontPadding(false);
			LinearLayout.LayoutParams textLp = new LinearLayout.LayoutParams(
				ViewGroup.LayoutParams.WrapContent,
				ViewGroup.LayoutParams.WrapContent)
			{
				TopMargin = DpInt(2.5f)
			};
			item.AddView(tv, textLp);

			item.Touch += (s, e) => OnItemTouch(idx, e);
			item.Click += (s, e) => OnItemClick(idx);

			LinearLayout.LayoutParams cellLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
			_itemsRow.AddView(item, cellLp);

			_itemContainers[i] = item;
			_itemIcons[i] = iv;
			_itemLabels[i] = tv;
		}
	}

	protected override void OnAttachedToWindow()
	{
		base.OnAttachedToWindow();
		DesignV2.ThemeChanged += OnThemeChanged;
		ApplyTheme(DesignV2.IsDarkTheme);
	}

	private void OnThemeChanged(bool isDark)
	{
		if (IsAttachedToWindow) ApplyTheme(isDark);
	}

	protected override void OnDetachedFromWindow()
	{
		DesignV2.ThemeChanged -= OnThemeChanged;
		StopSlide();
		ResetTouchState();
		ResetScale(_indicatorPill);
		_layoutReady = false;
		foreach (var cell in _itemContainers) ResetScale(cell);
		foreach (var icon in _itemIcons) ResetScale(icon);
		base.OnDetachedFromWindow();
	}

	private static void ResetScale(Android.Views.View view)
	{
		view.Animate()?.Cancel();
		view.ScaleX = view.ScaleY = 1f;
	}

	private void StopSlide()
	{
		var anim = _slideAnimator;
		_slideAnimator = null;
		if (anim == null) return;
		anim.RemoveAllUpdateListeners();
		anim.RemoveAllListeners();
		anim.Cancel();
		anim.Dispose();
	}

	public void ApplyTheme(bool isDark)
	{
		try
		{
			_indicatorDrawable.Paint.Color = isDark ? AndroidColor.Rgb(39, 39, 42) : AndroidColor.Rgb(230, 230, 233);
			_indicatorDrawable.InvalidateSelf();
			PaintItems();
		}
		catch
		{
		}
	}

	public void SetSelectedIndex(int index, bool animate)
	{
		if (index < 0 || index >= _tabs.Length)
		{
			return;
		}
		bool changed = index != _selectedIndex;
		_selectedIndex = index;
		PaintItems();
		if (_layoutReady)
		{
			MoveIndicatorTo(_selectedIndex, animate && changed);
		}
	}

	protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
	{
		base.OnLayout(changed, left, top, right, bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || _tabs.Length == 0)
		{
			return;
		}
		float insetH = Dp(InnerInsetHDp);
		float usableW = Math.Max(1f, width - insetH * 2f);
		int cellW = (int)Math.Round(usableW / _tabs.Length);
		int pillH = Math.Max(1, height - DpInt(InnerInsetVDp * 2f));
		bool pillLpChanged = false;
		if (_indicatorPill.LayoutParameters is LayoutParams lp && (lp.Width != cellW || lp.Height != pillH))
		{
			lp.Width = cellW;
			lp.Height = pillH;
			_indicatorPill.LayoutParameters = lp;
			pillLpChanged = true;
		}
		if (!_layoutReady || changed || pillLpChanged)
		{
			_layoutReady = true;
			MoveIndicatorTo(_selectedIndex, animate: false);
		}
	}

	public override bool OnInterceptTouchEvent(MotionEvent ev)
	{
		if (ev == null || !Enabled || !IsShown)
		{
			if (_pressing || _dragging)
			{
				CancelDrag();
			}
			return ev != null && base.OnInterceptTouchEvent(ev);
		}
		switch (ev.ActionMasked)
		{
			case MotionEventActions.Down:
				BeginPress(ev);
				return base.OnInterceptTouchEvent(ev);
			case MotionEventActions.Move:
				if (_pressing && !_dragging)
				{
					int pointerIndex = ev.FindPointerIndex(_dragPointerId);
					if (pointerIndex >= 0)
					{
						float dx = ev.GetX(pointerIndex) - _downX;
						float dy = ev.GetY(pointerIndex) - _downY;
						if (Math.Abs(dx) > _touchSlop && Math.Abs(dx) >= Math.Abs(dy))
						{
							StartDrag(ev.GetX(pointerIndex));
							return true;
						}
					}
				}
				else if (_dragging)
				{
					return true;
				}
				return base.OnInterceptTouchEvent(ev);
			case MotionEventActions.Up:
			case MotionEventActions.Cancel:
				if (!_dragging)
				{
					ResetTouchState(releaseParent: false);
				}
				return base.OnInterceptTouchEvent(ev);
			default:
				return base.OnInterceptTouchEvent(ev);
		}
	}

	public override bool OnTouchEvent(MotionEvent ev)
	{
		if (ev == null)
		{
			return base.OnTouchEvent(ev);
		}
		if (!Enabled || !IsShown)
		{
			if (_pressing || _dragging)
			{
				CancelDrag();
			}
			return base.OnTouchEvent(ev);
		}
		switch (ev.ActionMasked)
		{
			case MotionEventActions.Down:
				if (!_pressing)
				{
					BeginPress(ev);
				}
				return true;
			case MotionEventActions.Move:
				if (!_pressing)
				{
					return base.OnTouchEvent(ev);
				}
				int moveIndex = ev.FindPointerIndex(_dragPointerId);
				if (moveIndex < 0)
				{
					return true;
				}
				if (!_dragging)
				{
					float dx = ev.GetX(moveIndex) - _downX;
					float dy = ev.GetY(moveIndex) - _downY;
					if (Math.Abs(dx) > _touchSlop && Math.Abs(dx) >= Math.Abs(dy))
					{
						StartDrag(ev.GetX(moveIndex));
					}
				}
				if (_dragging)
				{
					UpdateDrag(ev.GetX(moveIndex));
				}
				return true;
			case MotionEventActions.Up:
				if (_dragging)
				{
					int upIndex = ev.FindPointerIndex(_dragPointerId);
					if (upIndex >= 0)
					{
						UpdateDrag(ev.GetX(upIndex));
					}
					CompleteDrag();
				}
				else
				{
					ResetTouchState();
				}
				return true;
			case MotionEventActions.Cancel:
				CancelDrag();
				return true;
			case MotionEventActions.PointerUp:
				if (_dragging && ev.GetPointerId(ev.ActionIndex) == _dragPointerId)
				{
					CancelDrag();
				}
				return true;
			default:
				return _pressing || _dragging || base.OnTouchEvent(ev);
		}
	}

	private void BeginPress(MotionEvent ev)
	{
		_pressing = true;
		_dragging = false;
		_dragPointerId = ev.GetPointerId(0);
		_downX = ev.GetX(0);
		_downY = ev.GetY(0);
		_dragCellWidth = 0f;
	}

	private void StartDrag(float x)
	{
		float cellWidth = GetCellWidth();
		if (cellWidth <= 0f || _tabs.Length == 0)
		{
			return;
		}
		_pressing = true;
		_dragging = true;
		_dragCellWidth = cellWidth;
		StopSlide();
		_dragStartTranslation = _indicatorPill.TranslationX;
		if (!SpringMotion.IsReducedMotion())
		{
			_indicatorPill.Animate()?.ScaleX(1.045f)?.ScaleY(1.07f)?.SetDuration(140)?.Start();
		}
		UpdateDrag(x);
		try
		{
			Parent?.RequestDisallowInterceptTouchEvent(true);
		}
		catch
		{
		}
	}

	private void UpdateDrag(float x)
	{
		if (!_dragging || _dragCellWidth <= 0f || _tabs.Length == 0)
		{
			return;
		}
		float maxTranslation = _dragCellWidth * Math.Max(0, _tabs.Length - 1);
		float translation = _dragStartTranslation + (x - _downX);
		_indicatorPill.TranslationX = Math.Clamp(translation, 0f, maxTranslation);
		int nearest = NearestTab();
		if (_previewIndex != nearest)
		{
			_previewIndex = nearest;
			PaintItems();
		}
	}

	private int NearestTab() => _dragCellWidth <= 0 ? _selectedIndex :
		Math.Clamp((int)MathF.Floor(_indicatorPill.TranslationX / _dragCellWidth + 0.5f), 0, _tabs.Length - 1);

	private void CompleteDrag()
	{
		int targetIndex = NearestTab();
		ResetTouchState();
		if (targetIndex == _selectedIndex || !Enabled || !IsShown)
		{
			MoveIndicatorTo(_selectedIndex, animate: true);
			return;
		}
		OnItemClick(targetIndex);
		// 选择弹层或页面守卫可能拒绝切换，始终以 Shell 实际选中的页面为准。
		if (_selectedIndex != targetIndex)
		{
			MoveIndicatorTo(_selectedIndex, animate: true);
		}
	}

	private void CancelDrag()
	{
		bool wasDragging = _dragging;
		int selectedIndex = _selectedIndex;
		ResetTouchState();
		if (wasDragging)
		{
			MoveIndicatorTo(selectedIndex, animate: true);
		}
	}

	private void ResetTouchState(bool releaseParent = true)
	{
		if (_dragging)
		{
			_previewIndex = -1;
			PaintItems();
			if (SpringMotion.IsReducedMotion()) ResetScale(_indicatorPill);
			else _indicatorPill.Animate()?.ScaleX(1f)?.ScaleY(1f)?.SetDuration(220)?.Start();
		}
		_pressing = false;
		_dragging = false;
		_dragPointerId = -1;
		_dragCellWidth = 0f;
		if (releaseParent)
		{
			try
			{
				Parent?.RequestDisallowInterceptTouchEvent(false);
			}
			catch
			{
			}
		}
	}

	private float GetCellWidth()
	{
		int width = Width;
		if (width <= 0 || _tabs.Length == 0)
		{
			return 0f;
		}
		float insetH = Dp(InnerInsetHDp);
		return Math.Max(1f, (width - insetH * 2f) / _tabs.Length);
	}

	private void OnItemTouch(int index, TouchEventArgs e)
	{
		e.Handled = false;
		if (e.Event == null || index < 0 || index >= _itemContainers.Length)
		{
			return;
		}
		LinearLayout cell = _itemContainers[index];
		if (SpringMotion.IsReducedMotion()) { ResetScale(cell); return; }
		if (e.Event.Action == MotionEventActions.Down)
		{
			cell.Animate()?.Cancel();
			cell.Animate()?.ScaleX(0.97f)?.ScaleY(0.97f)?.SetDuration(SpringMotion.PressDownMs)?.Start();
		}
		else if (e.Event.Action == MotionEventActions.Up || e.Event.Action == MotionEventActions.Cancel)
		{
			cell.Animate()?.ScaleX(1.0f)?.ScaleY(1.0f)?.SetDuration(SpringMotion.PressReleaseMs)?.SetInterpolator(new EaseOutInterpolator())?.Start();
		}
	}

	private void OnItemClick(int index)
	{
		if (index < 0 || index >= _tabs.Length)
		{
			return;
		}
		if (!Enabled || !IsShown) return;
		int oldIndex = _selectedIndex;
		if (index == oldIndex)
		{
			// 点击当前页给一次轻量缩放反馈
			PlayIconBounce(index);
			return;
		}
		SpringMotion.LastTabDirection = index > oldIndex ? 1 : -1;
		TabSelected?.Invoke(index);
		PlayIconBounce(index);
	}

	private void PlayIconBounce(int index)
	{
		if (SpringMotion.IsReducedMotion() || index < 0 || index >= _itemIcons.Length)
		{
			return;
		}
		try
		{
			ImageView iv = _itemIcons[index];
			iv.Animate()?.Cancel();
			iv.ScaleX = 0.9f;
			iv.ScaleY = 0.9f;
			iv.Animate()?.ScaleX(1.0f)?.ScaleY(1.0f)?.SetDuration(SpringMotion.PressReleaseMs)?.SetInterpolator(new EaseOutInterpolator())?.Start();
		}
		catch
		{
		}
	}

	private void MoveIndicatorTo(int index, bool animate)
	{
		int width = Width;
		if (width <= 0 || _tabs.Length == 0)
		{
			return;
		}
		float insetH = Dp(InnerInsetHDp);
		float cellW = (width - insetH * 2f) / _tabs.Length;
		float targetX = cellW * index;

		StopSlide();

		if (!animate || SpringMotion.IsReducedMotion() || Math.Abs(targetX - _indicatorPill.TranslationX) < 0.5f)
		{
			_indicatorPill.TranslationX = targetX;
			return;
		}

		float startX = _indicatorPill.TranslationX;
		ValueAnimator anim = ValueAnimator.OfFloat(0f, 1f);
		// 短距离吸附比整栏滑动更快。松手后从当前速度平顺减速。
		float distance = Math.Abs(targetX - startX) / cellW;
		anim.SetDuration((long)(185 + (SlideDurationMs - 185) * Math.Min(1f, distance)));
		anim.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.35f));
		anim.Update += (_, args) =>
		{
			float raw = args.Animation?.AnimatedFraction ?? 1f;
			_indicatorPill.TranslationX = startX + (targetX - startX) * raw;
		};
		anim.AnimationEnd += (_, _) =>
		{
			_indicatorPill.TranslationX = targetX;
		};
		_slideAnimator = anim;
		anim.Start();
	}

	private void PaintItems()
	{
		bool isDark = DesignV2.IsDarkTheme;
		AndroidColor activeColor = AndroidColor.ParseColor(isDark ? DesignV2.TextPrimaryHex : DesignV2.LightTextPrimaryHex);
		AndroidColor inactiveColor = AndroidColor.ParseColor(isDark ? DesignV2.TextTertiaryHex : DesignV2.LightTextTertiaryHex);

		for (int i = 0; i < _tabs.Length; i++)
		{
			bool selected = i == (_previewIndex >= 0 ? _previewIndex : _selectedIndex);
			AndroidColor c = selected ? activeColor : inactiveColor;
			_itemIcons[i].SetColorFilter(c, PorterDuff.Mode.SrcIn);
			_itemLabels[i].SetTextColor(c);
			_itemLabels[i].SetTypeface(Typeface.Default, selected ? TypefaceStyle.Bold : TypefaceStyle.Normal);
			_itemContainers[i].Selected = i == _selectedIndex;
		}
	}

	private static float EvalSlide(float t)
	{
		if (t <= 0f) return 0f;
		if (t >= 1f) return 1f;
		float inv = 1f - t;
		return 1f - inv * inv * inv * inv;
	}

	private static int ResolveDrawableId(Context ctx, string name)
	{
		try
		{
			if (ctx?.Resources == null || string.IsNullOrEmpty(name))
			{
				return 0;
			}
			return ctx.Resources.GetIdentifier(name, "drawable", ctx.PackageName);
		}
		catch
		{
			return 0;
		}
	}

	private float Dp(float v) => v * _density;
	private int DpInt(float v) => (int)Math.Round(v * _density);

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			DesignV2.ThemeChanged -= OnThemeChanged;
			StopSlide();
		}
		base.Dispose(disposing);
	}

	private sealed class EaseOutInterpolator : Java.Lang.Object, ITimeInterpolator
	{
		public float GetInterpolation(float input) => EvalSlide(input);
	}
}
