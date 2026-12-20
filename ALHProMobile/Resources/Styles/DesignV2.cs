using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Resources.Styles;

/// <summary>
/// Design Tokens V2 —— 全站唯一真源（暗色单主题）。
///
/// 落地方式：
///   App.InitializeComponent() 里按 Colors → Styles → DesignV2 的顺序合并字典，
///   DesignV2 最后合并，语义色以本文件为准（同名 key 后加优先）。
///
/// 公开内容分三类，Wave 2 页面可直接引用：
///   1. 颜色：静态只读 <see cref="Color"/> 字段（C# 用）+ 同名 ResourceDictionary key（XAML/StaticResource 用）；
///   2. 尺寸常量：字阶、圆角、间距、控件高度（const，编译期内联，零开销）；
///   3. 样式工厂 + 动效辅助：CreateXxxStyle() / AttachPressFeedback() / AnimatePageEnter() / MakeHairline()。
///
/// 约束：本文件不依赖任何其它 ResourceDictionary 在构造期提供 key，
///       因此可以被 App 在任意顺序合并（但保持“最后合并”才能覆盖旧色值）。
/// </summary>
public class DesignV2 : ResourceDictionary
{
	// ───────────────────────── 颜色 Token（hex） ─────────────────────────
	public const string AppBgHex = "#0E0F11";
	public const string Surface1Hex = "#17181B";
	public const string Surface2Hex = "#202226";
	public const string Surface3Hex = "#2A2D32";
	public const string HairlineHex = "#26292E";
	/// <summary>胶囊/输入框的柔和描边：与 Hairline 同色，供 PillGroup/SelectRow 复用。</summary>
	public const string HairlineSoftHex = "#26292E";
	public const string PrimaryHex = "#4C8DFF";
	public const string PrimaryPressedHex = "#3A73DA";
	public const string PrimarySoftHex = "#244C8DFF";
	public const string TextPrimaryHex = "#F2F3F5";
	public const string TextSecondaryHex = "#A8ADB5";
	public const string TextTertiaryHex = "#8A9099";
	/// <summary>禁用态文字：比旧兜底 #606670 提亮，Surface1/2 上均 ≥ 3.5:1。</summary>
	public const string TextDisabledHex = "#6E7783";
	/// <summary>方向箭头等四阶弱提示：比旧兜底 #68707A 提亮，Surface2 上 ≥ 4:1。</summary>
	public const string TextQuaternaryHex = "#7A838F";
	/// <summary>危险色：比旧 #E5484D 提亮，保证 DangerSoft 底上的 14.5sp 按钮文字达到 4.5:1。</summary>
	public const string DangerHex = "#F25A5E";
	public const string DangerSoftHex = "#29E5484D";
	public const string SuccessHex = "#3FB950";
	public const string WarningHex = "#D29922";
	public const string OverlayMaskHex = "#99000000";

	// ───────────────────────── 颜色 Token（Color 实例） ─────────────────────────
	/// <summary>页面底：#0E0F11，比旧 #121212 更中性、更沉。</summary>
	public static readonly Color AppBg = Color.FromArgb(AppBgHex);
	/// <summary>卡片 / 区块底（取代旧 CardBg）。</summary>
	public static readonly Color Surface1 = Color.FromArgb(Surface1Hex);
	/// <summary>卡内二级块、输入框、未选中胶囊。</summary>
	public static readonly Color Surface2 = Color.FromArgb(Surface2Hex);
	/// <summary>按压态、滑轨、分隔。</summary>
	public static readonly Color Surface3 = Color.FromArgb(Surface3Hex);
	/// <summary>只在必须分层时用的 1px 描边。</summary>
	public static readonly Color Hairline = Color.FromArgb(HairlineHex);
	public static readonly Color HairlineSoft = Color.FromArgb(HairlineSoftHex);
	/// <summary>品牌蓝，仅用于主操作 / 选中 / 进度。</summary>
	public static readonly Color Primary = Color.FromArgb(PrimaryHex);
	public static readonly Color PrimaryPressed = Color.FromArgb(PrimaryPressedHex);
	/// <summary>Primary @ 14%：选中胶囊底、焦点环。</summary>
	public static readonly Color PrimarySoft = Color.FromArgb(PrimarySoftHex);
	public static readonly Color TextPrimary = Color.FromArgb(TextPrimaryHex);
	public static readonly Color TextSecondary = Color.FromArgb(TextSecondaryHex);
	public static readonly Color TextTertiary = Color.FromArgb(TextTertiaryHex);
	public static readonly Color TextDisabled = Color.FromArgb(TextDisabledHex);
	public static readonly Color TextQuaternary = Color.FromArgb(TextQuaternaryHex);
	public static readonly Color Danger = Color.FromArgb(DangerHex);
	/// <summary>Danger @ 16%：危险按钮软底（不再整块纯红）。</summary>
	public static readonly Color DangerSoft = Color.FromArgb(DangerSoftHex);
	public static readonly Color Success = Color.FromArgb(SuccessHex);
	public static readonly Color Warning = Color.FromArgb(WarningHex);
	/// <summary>弹层遮罩 #000 @ 60%（旧 84.7% 死黑）。</summary>
	public static readonly Color OverlayMask = Color.FromArgb(OverlayMaskHex);

	// ───────────────────────── 字阶（6 级，禁用 10/11sp） ─────────────────────────
	/// <summary>说明文字 12sp。</summary>
	public const double FontCaption = 12.0;
	/// <summary>控件标签 / 滑杆名 13sp。</summary>
	public const double FontLabel = 13.0;
	/// <summary>正文、列表主行 14sp。</summary>
	public const double FontBody = 14.0;
	/// <summary>次级按钮文字 14.5sp。</summary>
	public const double FontButtonSm = 14.5;
	/// <summary>主按钮文字 15.5sp。</summary>
	public const double FontButton = 15.5;
	/// <summary>卡片标题、弹层标题 17sp。</summary>
	public const double FontTitle = 17.0;
	/// <summary>页面标题 20sp。</summary>
	public const double FontNav = 20.0;
	/// <summary>协议页大标题 24sp。</summary>
	public const double FontDisplay = 24.0;

	// ───────────────────────── 圆角（4 档） ─────────────────────────
	/// <summary>缩略图、小控件。</summary>
	public const double RadiusSmall = 8.0;
	/// <summary>按钮、胶囊容器。</summary>
	public const double RadiusMedium = 12.0;
	/// <summary>卡片。</summary>
	public const double RadiusLarge = 16.0;
	/// <summary>弹层、底部面板。</summary>
	public const double RadiusSheet = 24.0;

	// ───────────────────────── 间距（4pt 网格） ─────────────────────────
	public const double Space4 = 4.0;
	public const double Space8 = 8.0;
	public const double Space12 = 12.0;
	public const double Space16 = 16.0;
	public const double Space24 = 24.0;
	public const double Space32 = 32.0;

	// ───────────────────────── 控件高度（4 档） ─────────────────────────
	/// <summary>胶囊 / 分段条 36。</summary>
	public const double HeightChip = 36.0;
	/// <summary>次级按钮、弹层按钮 44。</summary>
	public const double HeightButtonSm = 44.0;
	/// <summary>主按钮 48。</summary>
	public const double HeightButton = 48.0;
	/// <summary>列表行 56。</summary>
	public const double HeightRow = 56.0;
	/// <summary>悬浮主操作 52。</summary>
	public const double HeightFab = 52.0;

	public DesignV2()
	{
		// 与 __XamlGeneratedCode__/__TypeAE4E2B8286A23EE8.cs（Colors 字典）同名同值。
		// 本字典最后合并，Wave 3 以后若只改这里，全站立即生效。
		Add("AppBg", AppBg);
		Add("Surface1", Surface1);
		Add("Surface2", Surface2);
		Add("Surface3", Surface3);
		Add("Hairline", Hairline);
		Add("HairlineSoft", HairlineSoft);
		Add("Primary", Primary);
		Add("PrimaryPressed", PrimaryPressed);
		Add("PrimarySoft", PrimarySoft);
		Add("TextPrimary", TextPrimary);
		Add("TextSecondary", TextSecondary);
		Add("TextTertiary", TextTertiary);
		Add("TextDisabled", TextDisabled);
		Add("TextQuaternary", TextQuaternary);
		Add("Danger", Danger);
		Add("DangerSoft", DangerSoft);
		Add("Success", Success);
		Add("Warning", Warning);
		Add("OverlayMask", OverlayMask);
	}

	// ───────────────────────── 按钮 / 卡片样式工厂 ─────────────────────────
	// 说明：__XamlGeneratedCode__/__Type99F7817A903C8A76.cs 里的 BtnPrimary / BtnSecondary /
	//       BtnGhost / BtnDanger / Card / CardInteractive 六个 key 就是调用这些工厂注册的，
	//       页面也可以直接 new Button { Style = DesignV2.CreatePrimaryButtonStyle() }。

	/// <summary>主操作按钮：h48 / r12 / Primary 填充 / 白字 15.5sp Semibold / 按压变色+微缩 / 禁用转 Surface2。</summary>
	public static Style CreatePrimaryButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Primary });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = Colors.White });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButton });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButton });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.Bold });
		style.Setters.Add(CreatePrimaryButtonStates());
		return style;
	}

	/// <summary>
	/// 主按钮的 CommonStates（Normal / Pressed：PrimaryPressed + scale 0.97 / Disabled：Surface2 + TextTertiary）。
	/// 返回可直接塞进 <c>Style.Setters</c> 的 Setter；CardBtn 就靠它补上按压态（旧样式没有 Pressed）。
	/// </summary>
	public static Setter CreatePrimaryButtonStates()
	{
		return ButtonStates(Primary, Colors.White, PrimaryPressed, Colors.White, Surface2, TextTertiary, pressScale: true);
	}

	/// <summary>次级按钮：h44 / r12 / Surface2 填充 / 1px Hairline / TextPrimary 14.5sp。</summary>
	public static Style CreateSecondaryButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Surface2 });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = TextPrimary });
		style.Setters.Add(new Setter { Property = Button.BorderColorProperty, Value = Hairline });
		style.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 1.0 });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(ButtonStates(Surface2, TextPrimary, Surface3, TextPrimary, Surface2, TextTertiary, pressScale: false));
		return style;
	}

	/// <summary>幽灵按钮：h44 / r12 / 透明 / 1px Hairline / TextSecondary 14.5sp。</summary>
	public static Style CreateGhostButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Colors.Transparent });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = TextSecondary });
		style.Setters.Add(new Setter { Property = Button.BorderColorProperty, Value = Hairline });
		style.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 1.0 });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.None });
		style.Setters.Add(ButtonStates(Colors.Transparent, TextSecondary, Surface2, TextPrimary, Colors.Transparent, TextTertiary, pressScale: false));
		return style;
	}

	/// <summary>危险按钮：h44 / r12 / DangerSoft 软底 / Danger 红字 14.5sp（不再整块刺眼红）。</summary>
	public static Style CreateDangerButtonStyle()
	{
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = DangerSoft });
		style.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = Danger });
		style.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = (int)RadiusMedium });
		style.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = FontButtonSm });
		style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = HeightButtonSm });
		style.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.Bold });
		style.Setters.Add(ButtonStates(DangerSoft, Danger, Surface2, Danger, Surface2, TextTertiary, pressScale: false));
		return style;
	}

	/// <summary>卡片：Surface1 + r16 + padding16 + 默认无描边（分层靠 Surface 层级，不靠描边）。</summary>
	public static Style CreateCardStyle()
	{
		Style style = new Style(typeof(Border));
		style.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Surface1 });
		style.Setters.Add(new Setter { Property = Border.StrokeProperty, Value = new SolidColorBrush(Colors.Transparent) });
		style.Setters.Add(new Setter { Property = Border.StrokeThicknessProperty, Value = 0.0 });
		style.Setters.Add(new Setter { Property = Border.PaddingProperty, Value = new Thickness(Space16) });
		style.Setters.Add(new Setter { Property = Border.StrokeShapeProperty, Value = new RoundRectangle { CornerRadius = new CornerRadius(RadiusLarge) } });
		return style;
	}

	/// <summary>可点卡片：Surface1 + r16 + 1px Hairline，按压时 Surface2。</summary>
	public static Style CreateInteractiveCardStyle()
	{
		Style style = CreateCardStyle();
		style.Setters.Add(new Setter { Property = Border.StrokeProperty, Value = new SolidColorBrush(Hairline) });
		style.Setters.Add(new Setter { Property = Border.StrokeThicknessProperty, Value = 1.0 });
		style.Setters.Add(CardStates(Surface1, Surface2));
		return style;
	}

	// ───────────────────────── 动效辅助 ─────────────────────────

	// 幂等标记：同一控件重复调用 AttachPressFeedback 只挂一次事件；
	// 用弱表保存，页面/按钮释放后可被 GC 回收，不会像静态字典那样钉住视图。
	private static readonly ConditionalWeakTable<VisualElement, object> PressFeedbackAttached = new ConditionalWeakTable<VisualElement, object>();
	private static readonly ConditionalWeakTable<VisualElement, object> PageEnterPlayed = new ConditionalWeakTable<VisualElement, object>();

	/// <summary>
	/// 给按钮挂 70~90ms ScaleTo(0.97, CubicOut) 的柔和按压反馈（按下缩、松手回）。
	/// 只处理 Button / ImageButton：Border、Grid 等容器不注入手势识别器，避免和页面自身的 Tap 逻辑打架
	/// （容器需要按压反馈时，请在其自带 TapGestureRecognizer 的 Tapped 前后自行调用 ScaleTo）。
	/// 对同一实例重复调用是幂等的；只监听 Pressed/Released，不再额外监听 Clicked（旧实现每次点击会
	/// 连跑两次回弹动画，快速连点时会互相打断造成抖动）。
	/// </summary>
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
		if (sender is VisualElement element && element.IsEnabled)
		{
			try
			{
				element.CancelAnimations();
				await element.ScaleTo(PressScale, PressMs, Easing.CubicOut);
			}
			catch
			{
				// 取消/页面销毁时动画任务可能被中止，不能把异常抛回 UI 线程。
			}
		}
	}

	private static async void OnPressUp(object sender, EventArgs e)
	{
		if (sender is VisualElement element)
		{
			try
			{
				element.CancelAnimations();
				await element.ScaleTo(1.0, PressMs + 20, Easing.CubicOut);
			}
			catch
			{
			}
		}
	}

	private const double PressScale = 0.97;
	private const uint PressMs = 90;

	/// <summary>
	/// 页面入场：Opacity 0→1 + 从 (0, translateY) 归位，180ms CubicOut。
	/// 只在首帧调用一次；别在列表刷新里调用（那是旧的 90ms 闪屏廉价感来源）。
	/// 同一根视图重复调用会被忽略（幂等），动画异常时自动落到终态并允许重试。
	/// </summary>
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
		bool completed = false;
		try
		{
			root.Opacity = 0.0;
			root.TranslationY = translateY;
			await Task.WhenAll(root.FadeTo(1.0, EnterMs, Easing.CubicOut), root.TranslateTo(0.0, 0.0, EnterMs, Easing.CubicOut));
			completed = true;
		}
		catch
		{
			// 动画失败不能影响页面可用性：直接落到终态。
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

	private const uint EnterMs = 180;

	/// <summary>1px Hairline(#26292E) 水平分隔线，卡内分层用（替代嵌套 Border）。</summary>
	public static BoxView MakeHairline()
	{
		return new BoxView
		{
			Color = Hairline,
			HeightRequest = 1.0,
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Center
		};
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

	// ───────────────────────── 内部：VisualState 组装 ─────────────────────────

	private static Setter ButtonStates(Color normalBackground, Color normalText, Color pressedBackground, Color pressedText, Color disabledBackground, Color disabledText, bool pressScale)
	{
		VisualStateGroup group = new VisualStateGroup { Name = "CommonStates" };

		VisualState normal = new VisualState { Name = "Normal" };
		normal.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = normalBackground });
		normal.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = normalText });
		if (pressScale)
		{
			normal.Setters.Add(new Setter { Property = VisualElement.ScaleProperty, Value = 1.0 });
		}
		group.States.Add(normal);

		VisualState pressed = new VisualState { Name = "Pressed" };
		pressed.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = pressedBackground });
		pressed.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = pressedText });
		if (pressScale)
		{
			pressed.Setters.Add(new Setter { Property = VisualElement.ScaleProperty, Value = PressScale });
		}
		group.States.Add(pressed);

		VisualState disabled = new VisualState { Name = "Disabled" };
		disabled.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = disabledBackground });
		disabled.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = disabledText });
		group.States.Add(disabled);

		VisualStateGroupList list = new VisualStateGroupList { group };
		return new Setter { Property = VisualStateManager.VisualStateGroupsProperty, Value = list };
	}

	private static Setter CardStates(Color normalBackground, Color pressedBackground)
	{
		VisualStateGroup group = new VisualStateGroup { Name = "CommonStates" };

		VisualState normal = new VisualState { Name = "Normal" };
		normal.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = normalBackground });
		group.States.Add(normal);

		VisualState pressed = new VisualState { Name = "Pressed" };
		pressed.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = pressedBackground });
		group.States.Add(pressed);

		VisualStateGroupList list = new VisualStateGroupList { group };
		return new Setter { Property = VisualStateManager.VisualStateGroupsProperty, Value = list };
	}
}
