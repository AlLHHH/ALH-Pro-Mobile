using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ALHProMobile.Controls;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Resources.Styles;

/// <summary>页面尺寸、交互动效与浅深主题共用的样式资源。</summary>
public class DesignV2 : ResourceDictionary
{
	// ───────────────────────── 暗色基线常量（兼容测试与默认底栏回退） ─────────────────────────
	public const string AppBgHex = "#000000";
	public const string Surface1Hex = "#161616";
	public const string Surface2Hex = "#232323";
	public const string Surface3Hex = "#303030";
	public const string HairlineHex = "#303030";
	/// <summary>胶囊/输入框的柔和描边：与 Hairline 同色，供 PillGroup/SelectRow 复用。</summary>
	public const string HairlineSoftHex = "#303030";
	public const string PrimaryHex = "#FFFFFF";
	public const string PrimaryPressedHex = "#DDDDDD";
	public const string PrimarySoftHex = "#24FFFFFF";
	public const string TextPrimaryHex = "#FFFFFF";
	public const string TextSecondaryHex = "#BDBDBD";
	public const string TextTertiaryHex = "#A0A0A0";
	/// <summary>禁用态文字：保持高辨识度对比度 ≥ 3.5:1。</summary>
	public const string TextDisabledHex = "#858585";
	/// <summary>方向箭头等四阶弱提示。</summary>
	public const string TextQuaternaryHex = "#999999";
	/// <summary>危险色：保证 DangerSoft 底上的 14.5sp 按钮文字达到 4.5:1。</summary>
	public const string DangerHex = "#F5F5F5";
	public const string DangerSoftHex = "#29FFFFFF";
	public const string SuccessHex = "#EEEEEE";
	public const string WarningHex = "#DDDDDD";
	public const string WarningSoftHex = "#22FFFFFF";
	public const string OverlayMaskHex = "#99000000";

	// ───────────────────────── 浅色 色系（Light Theme · 极简克制高级感） ─────────────────────────
	public const string LightAppBgHex = "#F7F7F7";
	public const string LightSurface1Hex = "#FFFFFF";
	public const string LightSurface2Hex = "#F1F1F1";
	public const string LightSurface3Hex = "#E5E5E5";
	public const string LightCardStrokeHex = "#EAEAEA";
	public const string LightHairlineHex = "#EFEFEF";
	public const string LightHairlineSoftHex = "#E6E6E6";
	public const string LightPrimaryHex = "#000000";
	public const string LightPrimaryPressedHex = "#262626";
	public const string LightPrimarySoftHex = "#17000000";
	public const string LightTextPrimaryHex = "#000000";
	public const string LightTextSecondaryHex = "#484848";
	public const string LightTextTertiaryHex = "#676767";
	public const string LightTextDisabledHex = "#858585";
	public const string LightTextQuaternaryHex = "#858585";
	public const string LightDangerHex = "#111111";
	public const string LightDangerSoftHex = "#16000000";
	public const string LightSuccessHex = "#222222";
	public const string LightWarningHex = "#303030";
	public const string LightWarningSoftHex = "#16000000";
	public const string LightOverlayMaskHex = "#66000000";

	// ───────────────────────── 静态只读暗色 Color 实例（保持向后兼容） ─────────────────────────
	public static readonly Color AppBg = Color.FromArgb(AppBgHex);
	public static readonly Color Surface1 = Color.FromArgb(Surface1Hex);
	public static readonly Color Surface2 = Color.FromArgb(Surface2Hex);
	public static readonly Color Surface3 = Color.FromArgb(Surface3Hex);
	public static readonly Color Hairline = Color.FromArgb(HairlineHex);
	public static readonly Color HairlineSoft = Color.FromArgb(HairlineSoftHex);
	public static readonly Color Primary = Color.FromArgb(PrimaryHex);
	public static readonly Color PrimaryPressed = Color.FromArgb(PrimaryPressedHex);
	public static readonly Color PrimarySoft = Color.FromArgb(PrimarySoftHex);
	public static readonly Color TextPrimary = Color.FromArgb(TextPrimaryHex);
	public static readonly Color TextSecondary = Color.FromArgb(TextSecondaryHex);
	public static readonly Color TextTertiary = Color.FromArgb(TextTertiaryHex);
	public static readonly Color TextDisabled = Color.FromArgb(TextDisabledHex);
	public static readonly Color TextQuaternary = Color.FromArgb(TextQuaternaryHex);
	public static readonly Color Danger = Color.FromArgb(DangerHex);
	public static readonly Color DangerSoft = Color.FromArgb(DangerSoftHex);
	public static readonly Color Success = Color.FromArgb(SuccessHex);
	public static readonly Color Warning = Color.FromArgb(WarningHex);
	public static readonly Color WarningSoft = Color.FromArgb(WarningSoftHex);
	public static readonly Color OverlayMask = Color.FromArgb(OverlayMaskHex);

	// ───────────────────────── 浅色静态 Color 实例 ─────────────────────────
	public static readonly Color LightAppBg = Color.FromArgb(LightAppBgHex);
	public static readonly Color LightSurface1 = Color.FromArgb(LightSurface1Hex);
	public static readonly Color LightSurface2 = Color.FromArgb(LightSurface2Hex);
	public static readonly Color LightSurface3 = Color.FromArgb(LightSurface3Hex);
	public static readonly Color LightCardStroke = Color.FromArgb(LightCardStrokeHex);
	public static readonly Color LightHairline = Color.FromArgb(LightHairlineHex);
	public static readonly Color LightHairlineSoft = Color.FromArgb(LightHairlineSoftHex);
	public static readonly Color LightPrimary = Color.FromArgb(LightPrimaryHex);
	public static readonly Color LightPrimaryPressed = Color.FromArgb(LightPrimaryPressedHex);
	public static readonly Color LightPrimarySoft = Color.FromArgb(LightPrimarySoftHex);
	public static readonly Color LightTextPrimary = Color.FromArgb(LightTextPrimaryHex);
	public static readonly Color LightTextSecondary = Color.FromArgb(LightTextSecondaryHex);
	public static readonly Color LightTextTertiary = Color.FromArgb(LightTextTertiaryHex);
	public static readonly Color LightTextDisabled = Color.FromArgb(LightTextDisabledHex);
	public static readonly Color LightTextQuaternary = Color.FromArgb(LightTextQuaternaryHex);
	public static readonly Color LightDanger = Color.FromArgb(LightDangerHex);
	public static readonly Color LightDangerSoft = Color.FromArgb(LightDangerSoftHex);
	public static readonly Color LightSuccess = Color.FromArgb(LightSuccessHex);
	public static readonly Color LightWarning = Color.FromArgb(LightWarningHex);
	public static readonly Color LightWarningSoft = Color.FromArgb(LightWarningSoftHex);
	public static readonly Color LightOverlayMask = Color.FromArgb(LightOverlayMaskHex);

	// ───────────────────────── 当前活跃双主题状态与便捷属性 ─────────────────────────
	private static bool _isDark = true;

	/// <summary>当前生效是否为深色主题（与系统深浅色实时同步）。</summary>
	public static bool IsDarkTheme => _isDark;

	/// <summary>主题切换广播（UI 线程触发），供自定义控件、液态玻璃底栏、状态栏刷新。</summary>
	public static event Action<bool>? ThemeChanged;

	public static Color CurAppBg => _isDark ? AppBg : LightAppBg;
	public static Color CurSurface1 => _isDark ? Surface1 : LightSurface1;
	public static Color CurSurface2 => _isDark ? Surface2 : LightSurface2;
	public static Color CurSurface3 => _isDark ? Surface3 : LightSurface3;
	public static Color CurCardStroke => _isDark ? Hairline : LightCardStroke;
	public static Color CurHairline => _isDark ? Color.FromArgb("#292929") : LightHairline;
	public static Color CurHairlineSoft => _isDark ? HairlineSoft : LightHairlineSoft;
	public static Color CurPrimary => _isDark ? Primary : LightPrimary;
	public static Color CurPrimaryPressed => _isDark ? PrimaryPressed : LightPrimaryPressed;
	public static Color CurPrimarySoft => _isDark ? PrimarySoft : LightPrimarySoft;
	public static Color CurTextPrimary => _isDark ? TextPrimary : LightTextPrimary;
	public static Color CurTextSecondary => _isDark ? TextSecondary : LightTextSecondary;
	public static Color CurTextTertiary => _isDark ? TextTertiary : LightTextTertiary;
	public static Color CurTextDisabled => _isDark ? TextDisabled : LightTextDisabled;
	public static Color CurTextQuaternary => _isDark ? TextQuaternary : LightTextQuaternary;
	public static Color CurDanger => _isDark ? Danger : LightDanger;
	public static Color CurDangerSoft => _isDark ? DangerSoft : LightDangerSoft;
	public static Color CurSuccess => _isDark ? Success : LightSuccess;
	public static Color CurWarning => _isDark ? Warning : LightWarning;
	public static Color CurWarningSoft => _isDark ? WarningSoft : LightWarningSoft;
	public static Color CurOverlayMask => _isDark ? OverlayMask : LightOverlayMask;
	public static Color CurOnPrimary => _isDark ? Colors.Black : Colors.White;
	public static Color CurPillActiveBg => _isDark ? Color.FromArgb("#434347") : LightSurface1;
	public static Color CurPillActiveStroke => _isDark ? Color.FromArgb("#56565B") : LightHairlineSoft;
	public static Color CurBrandIconBorder => _isDark ? Color.FromArgb("#343434") : Color.FromArgb("#DDDDDD");
	public static Color CurIconBadgeBg => _isDark ? Color.FromArgb("#2B2B2B") : Color.FromArgb("#EFEFEF");

	// ───────────────────────── 字阶（6 级，禁用 10/11sp） ─────────────────────────
	public const double FontCaption = 12.0;
	public const double FontLabel = 13.0;
	public const double FontBody = 14.0;
	public const double FontButtonSm = 14.5;
	public const double FontButton = 15.5;
	public const double FontTitle = 17.0;
	public const double FontNav = 20.0;
	public const double FontDisplay = 24.0;

	// ───────────────────────── 圆角（大圆角体系） ─────────────────────────
	public const double RadiusSmall = 10.0;
	public const double RadiusMedium = 14.0;
	public const double RadiusLarge = 18.0;
	public const double RadiusSheet = 24.0;

	// ───────────────────────── 间距（4pt 网格） ─────────────────────────
	public const double Space4 = 4.0;
	public const double Space8 = 8.0;
	public const double Space12 = 12.0;
	public const double Space16 = 16.0;
	public const double Space24 = 24.0;
	public const double Space32 = 32.0;

	/// <summary>底部液态玻璃悬空条下方防遮挡滚动安全余量（56dp 条 + 8dp 底距 + 16dp 内容间距）。</summary>
	public const double NavHeight = 56;
	public const double NavBottomGap = 8;
	public const double FloatingBarBottomPadding = NavHeight + NavBottomGap + Space16;
	public const double CardInset = 14;

	// ───────────────────────── 控件高度 ─────────────────────────
	public const double HeightChip = 48.0;
	public const double HeightButtonSm = 48.0;
	public const double HeightButton = 52.0;
	public const double HeightRow = 48.0;
	public const double HeightFab = 52.0;

	private static DesignV2? _activeInstance;

	public DesignV2()
	{
		PopulateDictionary(this, isDark: true);
		_activeInstance = this;
	}

	private static void PopulateDictionary(ResourceDictionary dict, bool isDark)
	{
		Color appBg = isDark ? AppBg : LightAppBg;
		Color s1 = isDark ? Surface1 : LightSurface1;
		Color s2 = isDark ? Surface2 : LightSurface2;
		Color s3 = isDark ? Surface3 : LightSurface3;
		Color cardStroke = isDark ? Hairline : LightCardStroke;
		Color hairline = isDark ? Color.FromArgb("#292929") : LightHairline;
		Color hairlineSoft = isDark ? HairlineSoft : LightHairlineSoft;
		Color primary = isDark ? Primary : LightPrimary;
		Color primaryPressed = isDark ? PrimaryPressed : LightPrimaryPressed;
		Color primarySoft = isDark ? PrimarySoft : LightPrimarySoft;
		Color tp = isDark ? TextPrimary : LightTextPrimary;
		Color ts = isDark ? TextSecondary : LightTextSecondary;
		Color tt = isDark ? TextTertiary : LightTextTertiary;
		Color td = isDark ? TextDisabled : LightTextDisabled;
		Color tq = isDark ? TextQuaternary : LightTextQuaternary;
		Color danger = isDark ? Danger : LightDanger;
		Color dangerSoft = isDark ? DangerSoft : LightDangerSoft;
		Color success = isDark ? Success : LightSuccess;
		Color warning = isDark ? Warning : LightWarning;
		Color warningSoft = isDark ? WarningSoft : LightWarningSoft;
		Color mask = isDark ? OverlayMask : LightOverlayMask;
		Color brandBorder = isDark ? Color.FromArgb("#343434") : Color.FromArgb("#DCDCDC");

		dict["AppBg"] = appBg;
		dict["Surface1"] = s1;
		dict["Surface2"] = s2;
		dict["Surface3"] = s3;
		dict["CardBg"] = s1;
		dict["CardBorder"] = cardStroke;
		dict["CardStroke"] = cardStroke;
		dict["Hairline"] = isDark ? Hairline : LightHairline;
		dict["HairlineDivider"] = hairline;
		dict["HairlineSoft"] = hairlineSoft;
		dict["Primary"] = primary;
		dict["OnPrimary"] = isDark ? Colors.Black : Colors.White;
		dict["PrimaryPressed"] = primaryPressed;
		dict["PrimarySoft"] = primarySoft;
		dict["TextPrimary"] = tp;
		dict["TextSecondary"] = ts;
		dict["TextTertiary"] = tt;
		dict["TextDisabled"] = td;
		dict["TextQuaternary"] = tq;
		dict["TextBody"] = ts;
		dict["Danger"] = danger;
		dict["DangerSoft"] = dangerSoft;
		dict["Success"] = success;
		dict["Warning"] = warning;
		dict["WarningSoft"] = warningSoft;
		dict["OverlayMask"] = mask;
		dict["BrandIconBorder"] = brandBorder;
		dict["IconBadgeBg"] = isDark ? Color.FromArgb("#2B2B2B") : Color.FromArgb("#EFEFEF");

		// Brush 键供 Border.Stroke 动态绑定（MAUI Border.Stroke 类型为 Brush）
		dict["CardStrokeBrush"] = new SolidColorBrush(cardStroke);
		dict["HairlineBrush"] = new SolidColorBrush(hairline);
		dict["HairlineSoftBrush"] = new SolidColorBrush(hairlineSoft);
		dict["PrimaryBrush"] = new SolidColorBrush(primary);
		dict["BrandIconBorderBrush"] = new SolidColorBrush(brandBorder);
		dict["WarningSoftBrush"] = new SolidColorBrush(warningSoft);
	}

	/// <summary>切换当前浅/深主题并立即推送到全站 DynamicResource 与监听控件。</summary>
	public static void ApplyTheme(bool isDark)
	{
		_isDark = isDark;
		try
		{
			if (_activeInstance != null)
			{
				PopulateDictionary(_activeInstance, isDark);
			}
			ResourceDictionary? appRes = Application.Current?.Resources;
			if (appRes != null)
			{
				PopulateDictionary(appRes, isDark);
			}
		}
		catch
		{
		}
		try
		{
			if (ThemeChanged is { } handlers)
			{
				foreach (Action<bool> refresh in handlers.GetInvocationList())
				{
					try { refresh(isDark); }
					catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
				}
			}
		}
		catch
		{
		}
	}

	/// <summary>从当前应用主题动态取色。</summary>
	public static Color Resolve(string key, Color fallback)
	{
		try
		{
			ResourceDictionary? resources = Application.Current?.Resources;
			if (resources != null && resources.TryGetValue(key, out object value) && value is Color c)
			{
				return c;
			}
		}
		catch
		{
		}
		return fallback;
	}

	// ───────────────────────── 卡片与按钮动态主题绑定辅助 ─────────────────────────

	public static Border CreateCard(double paddingH = Space16, double paddingV = 14.0)
	{
		Border card = new Border
		{
			StrokeThickness = 1.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(RadiusLarge) },
			Padding = new Thickness(paddingH, paddingV)
		};
		BindCardTheme(card);
		return card;
	}

	// ───────────────────────── 附加语义主题键（热切换 100% 同步，绕开 MAUI DynamicResource 局部不刷新问题） ─────────────────────────
	public static readonly BindableProperty BgThemeKeyProperty = BindableProperty.CreateAttached("BgThemeKey", typeof(string), typeof(DesignV2), null);
	public static readonly BindableProperty StrokeThemeKeyProperty = BindableProperty.CreateAttached("StrokeThemeKey", typeof(string), typeof(DesignV2), null);
	public static readonly BindableProperty TextThemeKeyProperty = BindableProperty.CreateAttached("TextThemeKey", typeof(string), typeof(DesignV2), null);
	public static readonly BindableProperty BorderColorThemeKeyProperty = BindableProperty.CreateAttached("BorderColorThemeKey", typeof(string), typeof(DesignV2), null);

	public static Color ResolveCurrent(string key)
	{
		return key switch
		{
			"AppBg" => CurAppBg,
			"Surface1" => CurSurface1,
			"Surface2" => CurSurface2,
			"Surface3" => CurSurface3,
			"CardBg" => CurSurface1,
			"CardBorder" => CurCardStroke,
			"CardStroke" => CurCardStroke,
			"Hairline" => CurCardStroke,
			"HairlineDivider" => CurHairline,
			"HairlineSoft" => CurHairlineSoft,
			"Primary" => CurPrimary,
			"OnPrimary" => CurOnPrimary,
			"PrimaryPressed" => CurPrimaryPressed,
			"PrimarySoft" => CurPrimarySoft,
			"TextPrimary" => CurTextPrimary,
			"TextSecondary" => CurTextSecondary,
			"TextTertiary" => CurTextTertiary,
			"TextDisabled" => CurTextDisabled,
			"TextQuaternary" => CurTextQuaternary,
			"TextBody" => CurTextSecondary,
			"Danger" => CurDanger,
			"DangerSoft" => CurDangerSoft,
			"Success" => CurSuccess,
			"Warning" => CurWarning,
			"WarningSoft" => CurWarningSoft,
			"OverlayMask" => CurOverlayMask,
			"BrandIconBorder" => CurBrandIconBorder,
			"IconBadgeBg" => CurIconBadgeBg,
			_ => CurTextPrimary
		};
	}

	public static void BindBg(VisualElement? el, string key)
	{
		if (el == null) return;
		el.SetValue(BgThemeKeyProperty, key);
		el.BackgroundColor = ResolveCurrent(key);
		el.SetDynamicResource(VisualElement.BackgroundColorProperty, key);
	}

	public static void BindText(Label? lbl, string key)
	{
		if (lbl == null) return;
		lbl.SetValue(TextThemeKeyProperty, key);
		lbl.TextColor = ResolveCurrent(key);
		lbl.SetDynamicResource(Label.TextColorProperty, key);
	}

	public static void BindStroke(Border? border, string key)
	{
		if (border == null) return;
		border.SetValue(StrokeThemeKeyProperty, key);
		border.Stroke = new SolidColorBrush(ResolveCurrent(key));
	}

	/// <summary>卡外分组小标题：清爽留白，统一所有页面分区层级。</summary>
	public static Label CreateSectionHeader(string text, double leftMargin = 0.0)
	{
		Label lbl = new Label
		{
			Text = text,
			FontSize = FontLabel,
			FontAttributes = FontAttributes.Bold,
			Margin = new Thickness(leftMargin, 4.0, 0.0, 0.0)
		};
		BindText(lbl, "TextTertiary");
		return lbl;
	}

	/// <summary>给任意 Border 绑定 卡片双主题动态外观（纯白/深炭 + 1dp 极淡柔边 + 轻弥散微影）。</summary>
	public static void BindCardTheme(Border? card, double radius = RadiusLarge)
	{
		if (card == null)
		{
			return;
		}
		card.StrokeThickness = 1.0;
		card.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(radius) };
		BindBg(card, "Surface1");
		BindStroke(card, "CardStroke");
		card.Shadow = new Shadow
		{
			Brush = new SolidColorBrush(Color.FromArgb("#13000000")),
			Offset = new Point(0, 2),
			Radius = 8f,
			Opacity = _isDark ? 0.0f : 0.28f
		};
	}

	/// <summary>给二级内嵌块绑定双主题（Surface2 + 1dp HairlineSoft）。</summary>
	public static void BindSubBlockTheme(Border? block, double radius = RadiusMedium)
	{
		if (block == null)
		{
			return;
		}
		block.StrokeThickness = 1.0;
		block.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(radius) };
		BindBg(block, "Surface2");
		BindStroke(block, "HairlineSoft");
	}

	/// <summary>递归同步页面树内全部已绑定语义键的控件色、描边、BoxView 分隔线与卡片投影（热切浅/深 100% 彻底刷新）。</summary>
	public static void TrackPage<T>(T page, Action<T>? after = null) where T : Page
	{
		var weak = new WeakReference<T>(page);
		void Refresh(bool dark)
		{
			if (!weak.TryGetTarget(out var target)) { ThemeChanged -= Refresh; return; }
			RefreshCardShadows(target, dark);
			after?.Invoke(target);
		}
		ThemeChanged += Refresh;
	}

	public static void RefreshCardShadows(IVisualTreeElement? root, bool isDark)
	{
		if (root == null)
		{
			return;
		}
		try
		{
			if (root is BindableObject bo)
			{
				if (bo.GetValue(BgThemeKeyProperty) is string bgKey && root is VisualElement ve)
				{
					ve.BackgroundColor = ResolveCurrent(bgKey);
				}
				if (bo.GetValue(StrokeThemeKeyProperty) is string strokeKey && root is Border sb)
				{
					sb.Stroke = new SolidColorBrush(ResolveCurrent(strokeKey));
				}
				if (bo.GetValue(TextThemeKeyProperty) is string txtKey)
				{
					Color c = ResolveCurrent(txtKey);
					if (root is Label lbl) lbl.TextColor = c;
					else if (root is Button btn) btn.TextColor = c;
				}
				if (bo.GetValue(BorderColorThemeKeyProperty) is string bcKey && root is Button b2)
				{
					b2.BorderColor = ResolveCurrent(bcKey);
				}
			}
			if (root is BoxView bv && Math.Abs(bv.HeightRequest - 1.0) < 0.05)
			{
				bv.Color = CurHairline;
			}
			if (root is Border b && b.Shadow != null)
			{
				b.Shadow.Opacity = isDark ? 0.0f : 0.28f;
			}
			foreach (IVisualTreeElement child in root.GetVisualChildren())
			{
				RefreshCardShadows(child, isDark);
			}
		}
		catch
		{
		}
	}

	private static void SizeAction(Button button, double height)
	{
		button.HorizontalOptions = LayoutOptions.Fill;
		button.MinimumHeightRequest = height;
		button.HeightRequest = -1;
		button.Padding = new Thickness(8, 8);
		button.CornerRadius = (int)(height / 2);
		button.LineBreakMode = LineBreakMode.WordWrap;
	}

	/// <summary>将按钮设为双主题自适应的主按钮（Primary + 反色文字 + 弹簧按压）。</summary>
	public static void ApplyPrimaryButton(Button? btn, double height = HeightButton, double fontSize = FontButton)
	{
		if (btn == null) return;
		btn.Style = CreatePrimaryButtonStyle();
		SizeAction(btn, height);
		btn.FontSize = fontSize;
		btn.FontAttributes = FontAttributes.Bold;
		btn.BorderWidth = 0.0;
		btn.SetValue(TextThemeKeyProperty, "OnPrimary");
		btn.TextColor = CurOnPrimary;
		BindBg(btn, "Primary");
		AttachPressFeedback(btn);
	}

	/// <summary>将按钮设为双主题自适应的次级按钮（Surface2 + 1dp 柔边 + TextPrimary）。</summary>
	public static void ApplySecondaryButton(Button? btn, double height = HeightButtonSm, double fontSize = FontButtonSm)
	{
		if (btn == null) return;
		btn.Style = CreateSecondaryButtonStyle();
		SizeAction(btn, height);
		btn.FontSize = fontSize;
		btn.BorderWidth = 1.0;
		BindBg(btn, "Surface2");
		btn.SetValue(TextThemeKeyProperty, "TextPrimary");
		btn.TextColor = CurTextPrimary;
		btn.SetValue(BorderColorThemeKeyProperty, "HairlineSoft");
		btn.BorderColor = CurHairlineSoft;
		AttachPressFeedback(btn);
	}

	/// <summary>将按钮设为双主题自适应的危险软底按钮（DangerSoft + Danger）。</summary>
	public static void ApplyDangerButton(Button? btn, double height = HeightButtonSm, double fontSize = FontButtonSm)
	{
		if (btn == null) return;
		btn.Style = CreateDangerButtonStyle();
		SizeAction(btn, height);
		btn.FontSize = fontSize;
		btn.FontAttributes = FontAttributes.Bold;
		btn.BorderWidth = 0.0;
		BindBg(btn, "DangerSoft");
		btn.SetValue(TextThemeKeyProperty, "Danger");
		btn.TextColor = CurDanger;
		AttachPressFeedback(btn);
	}

	/// <summary>将按钮设为双主题自适应的幽灵按钮（透明 + 1dp 柔边）。</summary>
	public static void ApplyGhostButton(Button? btn, double height = HeightButtonSm, double fontSize = FontButtonSm)
	{
		if (btn == null) return;
		btn.Style = CreateGhostButtonStyle();
		SizeAction(btn, height);
		btn.FontSize = fontSize;
		btn.BackgroundColor = Colors.Transparent;
		btn.BorderWidth = 1.0;
		btn.SetValue(TextThemeKeyProperty, "TextSecondary");
		btn.TextColor = CurTextSecondary;
		btn.SetValue(BorderColorThemeKeyProperty, "HairlineSoft");
		btn.BorderColor = CurHairlineSoft;
		AttachPressFeedback(btn);
	}

	// ───────────────────────── 按钮 / 卡片样式工厂（VisualState 仅用 Opacity/Scale，不锁死单主题色） ─────────────────────────

	public static Style CreatePrimaryButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = CurPrimary });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = CurOnPrimary });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButton });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButton });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.Bold });
		style.Setters.Add(CreatePrimaryButtonStates());
		return style;
	}

	public static Setter CreatePrimaryButtonStates()
	{
		return OpacityButtonStates(pressScale: true);
	}

	public static Style CreateSecondaryButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = CurSurface2 });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = CurTextPrimary });
		style.Setters.Add(new Setter { Property = Button.BorderColorProperty, Value = CurHairlineSoft });
		style.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 1.0 });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(OpacityButtonStates(pressScale: false));
		return style;
	}

	public static Style CreateGhostButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Colors.Transparent });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = CurTextSecondary });
		style.Setters.Add(new Setter { Property = Button.BorderColorProperty, Value = CurHairlineSoft });
		style.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 1.0 });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.None });
		style.Setters.Add(OpacityButtonStates(pressScale: false));
		return style;
	}

	public static Style CreateDangerButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = CurDangerSoft });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = CurDanger });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.Bold });
		style.Setters.Add(OpacityButtonStates(pressScale: false));
		return style;
	}

	public static Style CreateCardStyle()
	{
		Style style = new Style(typeof(Border));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = CurSurface1 });
		style.Setters.Add(new Setter { Property = Border.StrokeProperty, Value = new SolidColorBrush(CurCardStroke) });
		style.Setters.Add(new Setter { Property = Border.StrokeThicknessProperty, Value = 1.0 });
		style.Setters.Add(new Setter { Property = Border.PaddingProperty, Value = new Thickness(Space16) });
		style.Setters.Add(new Setter { Property = Border.StrokeShapeProperty, Value = new RoundRectangle { CornerRadius = new CornerRadius(RadiusLarge) } });
		return style;
	}

	public static Style CreateInteractiveCardStyle()
	{
		Style style = CreateCardStyle();
		style.Setters.Add(CardStates());
		return style;
	}

	// ───────────────────────── 动效辅助（保留契约并接入物理弹簧） ─────────────────────────

	private static readonly ConditionalWeakTable<VisualElement, object> PressFeedbackAttached = new ConditionalWeakTable<VisualElement, object>();
	private static readonly ConditionalWeakTable<VisualElement, object> PageEnterPlayed = new ConditionalWeakTable<VisualElement, object>();

	public static void AttachPressFeedback(VisualElement view)
	{
		if (view == null || !(view is Button || view is ImageButton))
		{
			return;
		}
		lock (PressFeedbackAttached)
		{
			if (PressFeedbackAttached.TryGetValue(view, out _))
			{
				return;
			}
			PressFeedbackAttached.Add(view, PressFeedbackAttached);
		}
		if (view is Button button)
		{
			button.Pressed += OnPressDown;
			button.Released += OnPressUp;
		}
		else if (view is ImageButton imageButton)
		{
			imageButton.Pressed += OnPressDown;
			imageButton.Released += OnPressUp;
		}
	}

	private static async void OnPressDown(object sender, EventArgs e)
	{
		if (sender is VisualElement element && element.IsEnabled && !SpringMotion.IsReducedMotion())
		{
			try
			{
				element.CancelAnimations();
				await element.ScaleTo(PressScale, PressMs, Easing.CubicOut);
			}
			catch
			{
			}
		}
	}

	private static async void OnPressUp(object sender, EventArgs e)
	{
		if (sender is VisualElement element)
		{
			if (SpringMotion.IsReducedMotion())
			{
				element.Scale = 1.0;
				return;
			}
			try
			{
				element.CancelAnimations();
				await element.ScaleTo(1.0, SpringMotion.PressReleaseMs, SpringMotion.SpringSnappy);
			}
			catch
			{
			}
		}
	}

	private const double PressScale = 0.97;
	private const uint PressMs = 75;

	public static async void AnimatePageEnter(VisualElement root, double translateY = 6.0)
	{
		if (root == null)
		{
			return;
		}
		lock (PageEnterPlayed)
		{
			if (PageEnterPlayed.TryGetValue(root, out _))
			{
				return;
			}
			PageEnterPlayed.Add(root, PageEnterPlayed);
		}
		if (SpringMotion.IsReducedMotion())
		{
			root.Opacity = 1.0;
			root.TranslationY = 0.0;
			return;
		}
		bool completed = false;
		try
		{
			root.Opacity = 0.0;
			root.TranslationY = translateY;
			await Task.WhenAll(root.FadeTo(1.0, EnterMs, SpringMotion.SpringOut), root.TranslateTo(0.0, 0.0, EnterMs, SpringMotion.SpringOut));
			completed = true;
		}
		catch
		{
			try
			{
				root.Opacity = 1.0;
				root.TranslationY = 0.0;
			}
			catch
			{
			}
		}
		finally
		{
			if (!completed)
			{
				lock (PageEnterPlayed)
				{
					PageEnterPlayed.Remove(root);
				}
			}
		}
	}

	private const uint EnterMs = 360;

	/// <summary>1px 动态主题水平分隔线，卡内分层用。</summary>
	public static BoxView MakeHairline()
	{
		BoxView line = new BoxView
		{
			HeightRequest = 1.0,
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Center
		};
		line.SetDynamicResource(BoxView.ColorProperty, "HairlineDivider");
		return line;
	}

	/// <summary>给任意颜色套一个透明度（#AARRGGBB 的 0~1 alpha）。</summary>
	public static Color WithAlpha(Color color, double alpha)
	{
		if (color == null)
		{
			return Colors.Transparent;
		}
		return new Color(color.Red, color.Green, color.Blue, (float)Math.Clamp(alpha, 0.0, 1.0));
	}

	// ───────────────────────── 内部：VisualState 组装（不锁死色值，完美支持实时换肤） ─────────────────────────

	private static Setter OpacityButtonStates(bool pressScale)
	{
		VisualStateGroup group = new VisualStateGroup { Name = "CommonStates" };

		VisualState normal = new VisualState { Name = "Normal" };
		normal.Setters.Add(new Setter { Property = VisualElement.OpacityProperty, Value = 1.0 });
		if (pressScale)
		{
			normal.Setters.Add(new Setter { Property = VisualElement.ScaleProperty, Value = 1.0 });
		}
		group.States.Add(normal);

		VisualState pressed = new VisualState { Name = "Pressed" };
		pressed.Setters.Add(new Setter { Property = VisualElement.OpacityProperty, Value = 0.86 });
		if (pressScale)
		{
			pressed.Setters.Add(new Setter { Property = VisualElement.ScaleProperty, Value = PressScale });
		}
		group.States.Add(pressed);

		VisualState disabled = new VisualState { Name = "Disabled" };
		disabled.Setters.Add(new Setter { Property = VisualElement.OpacityProperty, Value = 0.42 });
		group.States.Add(disabled);

		VisualStateGroupList list = new VisualStateGroupList { group };
		return new Setter { Property = VisualStateManager.VisualStateGroupsProperty, Value = list };
	}

	private static Setter CardStates()
	{
		VisualStateGroup group = new VisualStateGroup { Name = "CommonStates" };

		VisualState normal = new VisualState { Name = "Normal" };
		normal.Setters.Add(new Setter { Property = VisualElement.OpacityProperty, Value = 1.0 });
		group.States.Add(normal);

		VisualState pressed = new VisualState { Name = "Pressed" };
		pressed.Setters.Add(new Setter { Property = VisualElement.OpacityProperty, Value = 0.88 });
		group.States.Add(pressed);

		VisualStateGroupList list = new VisualStateGroupList { group };
		return new Setter { Property = VisualStateManager.VisualStateGroupsProperty, Value = list };
	}
}
