using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace ALHProMobile.Controls;

/// <summary>
/// 统一轻量化物理弹簧动效助手。
/// 性能与无障碍红线：
///   1. 仅动画 GPU 合成属性（TranslationX/Y、Scale/ScaleX/ScaleY、Opacity、Rotation、Progress），
///      绝不在动画帧中修改 Height/Width/Margin/Padding 触发布局重算；
///   2. 尊重系统无障碍「减弱动画 / 关闭动画」（Android ANIMATOR_DURATION_SCALE == 0 时直接落终态）；
///   3. 全部异步动画自带异常吞吐与令牌防竞态，快速连点/页面销毁时绝不闪烁、绝不抛回 UI 线程。
/// </summary>
public static class SpringMotion
{
	// Zero initial velocity and a long, monotonic settle. No overshoot at the ends of a track.
	public static readonly Easing SpringOut = new Easing(t =>
	{
		t = Math.Clamp(t, 0.0, 1.0);
		double remaining = 1 - t;
		return 1 - remaining * remaining * remaining * (1 + 3 * t);
	});

	public static readonly Easing SpringSnappy = Easing.CubicOut;

	/// <summary>丝滑四次方减速曲线（用于页面切换微位移与进度条推进）。</summary>
	public static readonly Easing EaseOutQuart = new Easing(t =>
	{
		if (t <= 0.0) return 0.0;
		if (t >= 1.0) return 1.0;
		double inv = 1.0 - t;
		return 1.0 - inv * inv * inv * inv;
	});

	public const double DefaultPressScale = 0.985;
	public const uint PressDownMs = 105u;
	public const uint PressReleaseMs = 300u;
	public const uint TabEnterMs = 360u;
	public const double TabSlideDp = 12.0;
	public const uint ExpandMs = 360u;
	public const uint CollapseMs = 260u;
	public const uint SlideMs = 340u;

	/// <summary>记录最近一次主 Tab 切换方向（+1 向右切入，-1 向左切入，0 淡入）。</summary>
	public static int LastTabDirection { get; set; }

	private static readonly ConditionalWeakTable<VisualElement, PressGate> PressGates = new();
	private static readonly ConditionalWeakTable<VisualElement, VersionBox> TapVersions = new();

	private sealed class PressGate
	{
		public double PressedScale = DefaultPressScale;
		public int Version;
	}

	private sealed class VersionBox
	{
		public int Version;
	}

	/// <summary>检查系统是否关闭/减弱了动画（Android AnimatorDurationScale &lt;= 0）。</summary>
	public static bool IsReducedMotion()
	{
#if ANDROID
		try
		{
			var ctx = Android.App.Application.Context;
			if (ctx?.ContentResolver != null)
			{
				float scale = Android.Provider.Settings.Global.GetFloat(
					ctx.ContentResolver,
					Android.Provider.Settings.Global.AnimatorDurationScale,
					1.0f);
				return scale <= 0.001f;
			}
		}
		catch
		{
		}
#endif
		return false;
	}

	/// <summary>给按钮挂按下微缩 + 松手弹性回弹（幂等、弱表防泄漏）。</summary>
	public static void AttachPressSpring(VisualElement? view, double pressedScale = DefaultPressScale)
	{
		if (view == null || !(view is Button || view is ImageButton))
		{
			return;
		}
		lock (PressGates)
		{
			if (PressGates.TryGetValue(view, out PressGate existing))
			{
				existing.PressedScale = pressedScale;
				return;
			}
			PressGates.Add(view, new PressGate { PressedScale = pressedScale });
		}
		if (view is Button btn)
		{
			btn.Pressed += OnElementPressed;
			btn.Released += OnElementReleased;
		}
		else if (view is ImageButton imgBtn)
		{
			imgBtn.Pressed += OnElementPressed;
			imgBtn.Released += OnElementReleased;
		}
	}

	private static async void OnElementPressed(object? sender, EventArgs e)
	{
		if (sender is not VisualElement el || !el.IsEnabled)
		{
			return;
		}
		if (IsReducedMotion())
		{
			return;
		}
		double scale = DefaultPressScale;
		int ver = 0;
		lock (PressGates)
		{
			if (PressGates.TryGetValue(el, out PressGate g))
			{
				scale = g.PressedScale;
				ver = ++g.Version;
			}
		}
		try
		{
			el.CancelAnimations();
			await el.ScaleTo(scale, PressDownMs, Easing.CubicOut);
		}
		catch
		{
		}
		finally
		{
			// 仅占位防未用告警
			_ = ver;
		}
	}

	private static async void OnElementReleased(object? sender, EventArgs e)
	{
		if (sender is not VisualElement el)
		{
			return;
		}
		if (IsReducedMotion())
		{
			el.CancelAnimations();
			el.Scale = 1.0;
			return;
		}
		int ver = 0;
		lock (PressGates)
		{
			if (PressGates.TryGetValue(el, out PressGate g))
			{
				ver = ++g.Version;
			}
		}
		try
		{
			el.CancelAnimations();
			await el.ScaleTo(1.0, PressReleaseMs, SpringSnappy);
		}
		catch
		{
		}
		finally
		{
			bool isLatest = true;
			lock (PressGates)
			{
				if (PressGates.TryGetValue(el, out PressGate g))
				{
					isLatest = g.Version == ver;
				}
			}
			if (isLatest)
			{
				try { el.Scale = 1.0; } catch { }
			}
		}
	}

	/// <summary>给 TapGestureRecognizer 驱动的卡片/行播放一次性微缩弹簧回弹反馈（带防竞态版本）。</summary>
	public static async Task PlayTapBounceAsync(VisualElement? view, double pressedScale = DefaultPressScale)
	{
		if (view == null || IsReducedMotion())
		{
			return;
		}
		VersionBox box;
		lock (TapVersions)
		{
			box = TapVersions.GetOrCreateValue(view);
		}
		int ver = Interlocked.Increment(ref box.Version);
		try
		{
			view.CancelAnimations();
			await view.ScaleTo(pressedScale, PressDownMs, Easing.CubicOut);
			if (Volatile.Read(ref box.Version) != ver)
			{
				return;
			}
			await view.ScaleTo(1.0, PressReleaseMs, SpringSnappy);
		}
		catch
		{
		}
		finally
		{
			if (Volatile.Read(ref box.Version) == ver)
			{
				try { view.Scale = 1.0; } catch { }
			}
		}
	}

	/// <summary>主页面切换：轻柔水平微位移（±12dp → 0）+ 淡入（0.85 → 1.0），无闪烁、GPU 合成。</summary>
	public static async void AnimateTabEnter(VisualElement? root, int direction = 0)
	{
		if (root == null)
		{
			return;
		}
		var version = TapVersions.GetOrCreateValue(root);
		int token = ++version.Version;
		if (IsReducedMotion())
		{
			root.CancelAnimations();
			root.Opacity = 1.0;
			root.TranslationX = 0.0;
			return;
		}
		try
		{
			root.CancelAnimations();
			double startX = direction == 0 ? 0.0 : (direction > 0 ? TabSlideDp : -TabSlideDp);
			root.Opacity = 0.85;
			root.TranslationX = startX;
			await Task.WhenAll(
				root.FadeTo(1.0, TabEnterMs, SpringOut),
				root.TranslateTo(0.0, 0.0, TabEnterMs, SpringOut));
		}
		catch
		{
		}
		finally
		{
			if (token == version.Version) try
			{
				root.Opacity = 1.0;
				root.TranslationX = 0.0;
			}
			catch
			{
			}
		}
	}

	/// <summary>折叠面板弹簧展开（仅动画 Opacity/TranslationY/Scale 与箭头 Rotation）。</summary>
	public static async Task ExpandPanelAsync(VisualElement? panel, VisualElement? chevron, int token, Func<int> getLatestToken)
	{
		if (panel == null)
		{
			return;
		}
		if (IsReducedMotion())
		{
			panel.CancelAnimations();
			chevron?.CancelAnimations();
			panel.IsVisible = true;
			panel.Opacity = 1.0;
			panel.TranslationY = 0.0;
			panel.Scale = 1.0;
			if (chevron != null) chevron.Rotation = 90.0;
			return;
		}
		try
		{
			panel.CancelAnimations();
			panel.IsVisible = true;
			panel.Opacity = 0.0;
			panel.TranslationY = -8.0;
			panel.Scale = 0.985;
			Task chevTask = chevron != null ? chevron.RotateTo(90.0, ExpandMs, SpringOut) : Task.CompletedTask;
			await Task.WhenAll(
				panel.FadeTo(1.0, ExpandMs, SpringOut),
				panel.TranslateTo(0.0, 0.0, ExpandMs, SpringOut),
				panel.ScaleTo(1.0, ExpandMs, SpringOut),
				chevTask);
		}
		catch
		{
		}
		finally
		{
			if (getLatestToken() == token)
			{
				try
				{
					panel.Opacity = 1.0;
					panel.TranslationY = 0.0;
					panel.Scale = 1.0;
					if (chevron != null) chevron.Rotation = 90.0;
				}
				catch
				{
				}
			}
		}
	}

	/// <summary>折叠面板柔和收起。</summary>
	public static async Task CollapsePanelAsync(VisualElement? panel, VisualElement? chevron, int token, Func<int> getLatestToken)
	{
		if (panel == null)
		{
			return;
		}
		if (IsReducedMotion())
		{
			panel.CancelAnimations();
			chevron?.CancelAnimations();
			panel.IsVisible = false;
			panel.Opacity = 1.0;
			panel.TranslationY = 0.0;
			panel.Scale = 1.0;
			if (chevron != null) chevron.Rotation = 0.0;
			return;
		}
		try
		{
			panel.CancelAnimations();
			Task chevTask = chevron != null ? chevron.RotateTo(0.0, CollapseMs, SpringOut) : Task.CompletedTask;
			await Task.WhenAll(
				panel.FadeTo(0.0, CollapseMs, SpringOut),
				panel.TranslateTo(0.0, -5.0, CollapseMs, SpringOut),
				chevTask);
		}
		catch
		{
		}
		finally
		{
			if (getLatestToken() == token)
			{
				try
				{
					panel.IsVisible = false;
					panel.Opacity = 1.0;
					panel.TranslationY = 0.0;
					panel.Scale = 1.0;
					if (chevron != null) chevron.Rotation = 0.0;
				}
				catch
				{
				}
			}
		}
	}

	/// <summary>弹层弹性浮现：遮罩柔和淡入 + 卡片轻弹上浮缩放。</summary>
	public static async void ShowOverlaySpring(VisualElement? overlay, VisualElement? card = null)
	{
		if (overlay == null) return;
#if ANDROID
		ModalLayer.Track(overlay);
#endif
		if (IsReducedMotion())
		{
			overlay.CancelAnimations();
			card?.CancelAnimations();
			overlay.Opacity = 1.0;
			overlay.IsVisible = true;
			if (card != null)
			{
				card.Scale = 1.0;
				card.TranslationY = 0.0;
			}
			return;
		}
		try
		{
			overlay.CancelAnimations();
			overlay.Opacity = 0.0;
			overlay.IsVisible = true;
			if (card != null)
			{
				card.CancelAnimations();
				card.Scale = 0.98;
				card.TranslationY = 14.0;
				await Task.WhenAll(
					overlay.FadeTo(1.0, 300u, SpringOut),
					card.ScaleTo(1.0, ExpandMs, SpringOut),
					card.TranslateTo(0.0, 0.0, ExpandMs, SpringOut));
			}
			else
			{
				await overlay.FadeTo(1.0, 300u, SpringOut);
			}
		}
		catch
		{
		}
		finally
		{
			try
			{
				overlay.Opacity = 1.0;
				if (card != null)
				{
					card.Scale = 1.0;
					card.TranslationY = 0.0;
				}
			}
			catch
			{
			}
		}
	}

	/// <summary>水平胶囊指示器弹簧滑移（纯 TranslationX）。</summary>
	public static async Task SlideIndicatorAsync(VisualElement? indicator, double targetX, uint durationMs = SlideMs)
	{
		if (indicator == null) return;
		var version = TapVersions.GetOrCreateValue(indicator);
		int token = ++version.Version;
		indicator.CancelAnimations();
		if (durationMs == 0 || IsReducedMotion())
		{
			indicator.TranslationX = targetX;
			indicator.ScaleX = 1.0;
			return;
		}
		try
		{
			await indicator.TranslateTo(targetX, 0.0, durationMs, SpringOut);
		}
		catch
		{
		}
		finally
		{
			if (version.Version == token) try
			{
				indicator.TranslationX = targetX;
				indicator.ScaleX = 1.0;
			}
			catch
			{
			}
		}
	}
}
