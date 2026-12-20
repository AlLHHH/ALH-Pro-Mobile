using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Views;

[XamlFilePath("Views\\DisclaimerPage.xaml")]
public class DisclaimerPage : ContentPage
{
	private static readonly (string Head, string Body)[] Sections = new(string, string)[10]
	{
		("一、这份协议是什么", "「ALH Pro」是一个在你手机上本地运行的文件处理工具:把画面放大、把帧数补多、把重复帧去掉。它不提供内容,只处理你自己选的文件。继续使用即表示你已读过并同意下面全部内容。"),
		("二、素材来源与使用责任", "本软件不附带、不内置、也不替你下载任何影视、图片、音乐素材。你处理的文件全部由你自己提供。素材的来源、版权、肖像权、隐私权,以及你是否取得了授权,都由你负责。拿别人的片子做二次处理再发布,风险由发布者承担。"),
		("三、纯本地离线与隐私", "所有处理都在本机完成:不上传素材,不上报使用数据,不联网下载模型。处理结果只写到你指定的位置,原始文件不会被修改。卸载本软件会一并清掉它自己的临时目录。"),
		("四、超分与补帧的边界", "放大和补帧是在「猜」像素,不是还原真相:它不会让原本模糊的细节变清楚,也不会恢复拍摄时不存在的信息,补出来的中间帧在原片里根本不存在。所以不要把处理结果当成证据、鉴定材料或真实记录使用,也不要用它伪造他人的肖像、声音或言行。"),
		("五、导出的项目", "导出的视频、图片随你处置:自己看、发布、商用都可以,本软件不对你的成果主张任何权利,也不抽成。与此同时,导出内容带来的全部责任也由你承担。日志只留在本机,不会跟着成片一起发出去。"),
		("六、开源许可、免费分发与二改义务", "本软件本体代码遵循 GNU GPLv3（GNU 通用公共许可证第 3 版）开源协议发布（手机版开源仓库:https://github.com/AlLHHH/ALH-Pro-Mobile,官网:https://alhpro.cn）。允许你原样免费分享、传播本软件安装包,但不得捆绑恶意程序、广告插件或篡改原始安装包。任何基于本软件源码进行的修改与再分发,均须严格遵守 GPLv3 协议,完整公开修改后的源代码并继续沿用 GPLv3 许可。"),
		("七、品牌商标保留与商业双授权", "「ALH Pro」软件名称及「AP」品牌图标与视觉标识仅限官方原版使用,不随开源代码一并授权;未经作者书面授权,不得将上述名称或标识用于任何第三方修改版、二次打包版或派生软件,亦不得冒充官方版本。如需闭源二改、豁免 GPLv3 开源义务或进行商业集成,须通过官网 https://alhpro.cn 联系作者获取书面商业授权。"),
		("八、第三方开源组件与模型", "本软件内置的第三方推理引擎、模型与开源库——包括 ncnn、Real-ESRGAN 系列、4xLSDIRCompactR3、RIFE 4.13 / 4.6、ALH-Frame、.NET MAUI 与 SkiaSharp——均归其各自著作权人所有,并依其各自原开源协议使用,不受本软件 GPLv3 协议的反向限制。"),
		("九、免责声明", "本软件按「现状」（AS IS）提供,不承诺处理结果一定符合你的预期,也不承诺适用于任何特定用途。因使用本软件造成的文件损坏、数据丢失、设备发热、耗电或第三方索赔,作者不承担赔偿责任。重要素材请自己留一份备份。"),
		("十、条款更新", "这份协议可能随版本调整。每次条款更新后第一次启动会重新显示,需要重新确认。如果不同意任何一版,请停止使用并卸载。")
	};

	private bool _agreeing;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView RootScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label VerLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout BodyStack;

	public DisclaimerPage()
	{
		InitializeComponent();
		try
		{
			VerLabel.Text = "当前版本 " + AppInfo.Current.VersionString;
		}
		catch
		{
		}
		BuildBody();
	}

	private void BuildBody()
	{
		// 交给原生 Label 按可用宽度换行：窄屏、系统大字体和字体回退都不会像手写估算宽度那样把行尾裁掉，
		// 也省掉了每次 SizeChanged 重建整页文本的开销。LineHeight 对整段同样生效。
		BodyStack.Clear();
		(string, string)[] sections = Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			(string, string) tuple = sections[i];
			string item = tuple.Item1;
			string item2 = tuple.Item2;
			VerticalStackLayout section = new VerticalStackLayout
			{
				Spacing = 6.0
			};
			section.Add(MkLabel(item, 14.5, DesignV2.TextPrimaryHex, bold: true));
			section.Add(MkLabel(item2, 14.5, DesignV2.TextSecondaryHex, bold: false, lineHeight: 1.55));
			BodyStack.Add(section);
		}
	}

	private static Label MkLabel(string text, double fs, string color, bool bold, double lineHeight = 0.0)
	{
		Label label = new Label
		{
			Text = text,
			FontSize = fs,
			TextColor = Color.FromArgb(color),
			FontAttributes = (bold ? FontAttributes.Bold : FontAttributes.None),
			LineBreakMode = LineBreakMode.WordWrap,
			HorizontalOptions = LayoutOptions.Fill
		};
		if (lineHeight > 0.0)
		{
			label.LineHeight = lineHeight;
		}
		return label;
	}

	private void Agree_Clicked(object sender, EventArgs e)
	{
		if (_agreeing)
		{
			return;
		}
		_agreeing = true;
		try
		{
			AppSettings.DisclaimerAccepted = AppSettings.DisclaimerStamp();
			AppDebug.LogAction("启动:同意使用协议");
		}
		catch (Exception ex)
		{
			AppDebug.LogException("DisclaimerPage.Agree", ex);
		}
		try
		{
			Application.Current.MainPage = new AppShell();
		}
		catch (Exception ex2)
		{
			_agreeing = false;
			AppDebug.LogException("DisclaimerPage.Agree(切主界面)", ex2);
		}
	}

	private void Decline_Clicked(object sender, EventArgs e)
	{
		try
		{
			AppDebug.LogAction("启动:不同意使用协议,退出");
		}
		catch
		{
		}
		try
		{
			Application.Current?.Quit();
		}
		catch (Exception ex)
		{
			try
			{
				AppDebug.LogException("DisclaimerPage.Decline", ex);
			}
			catch
			{
			}
		}
		try
		{
			Platform.CurrentActivity?.FinishAndRemoveTask();
		}
		catch
		{
		}
	}

	protected override bool OnBackButtonPressed()
	{
		return true;
	}

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("RootScroll")]
	[MemberNotNull("VerLabel")]
	[MemberNotNull("BodyStack")]
	private void InitializeComponent()
	{
		NameScope nameScope = new NameScope();
		NameScope.SetNameScope(this, nameScope);

		Title = "使用协议";
		BackgroundColor = DesignV2.AppBg;
		Shell.SetNavBarIsVisible(this, false);
		Shell.SetTabBarIsVisible(this, false);

		RootScroll = new ScrollView
		{
			Orientation = ScrollOrientation.Vertical,
			VerticalScrollBarVisibility = ScrollBarVisibility.Never
		};
		((INameScope)nameScope).RegisterName("RootScroll", RootScroll);

		VerticalStackLayout page = new VerticalStackLayout
		{
			Spacing = 16.0,
			Padding = new Thickness(20.0, 20.0, 20.0, 20.0)
		};

		VerticalStackLayout headBlock = new VerticalStackLayout { Spacing = 6.0 };
		headBlock.Add(new Label
		{
			Text = "使用协议与免责声明",
			FontSize = DesignV2.FontDisplay,
			FontAttributes = FontAttributes.Bold,
			TextColor = DesignV2.TextPrimary
		});
		VerLabel = new Label
		{
			Text = "",
			FontSize = DesignV2.FontCaption,
			TextColor = DesignV2.TextTertiary
		};
		((INameScope)nameScope).RegisterName("VerLabel", VerLabel);
		headBlock.Add(VerLabel);
		page.Add(headBlock);

		Border card = new Border
		{
			BackgroundColor = DesignV2.Surface1,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DesignV2.RadiusSheet) },
			Padding = new Thickness(20.0, 18.0)
		};
		BodyStack = new VerticalStackLayout { Spacing = 18.0 };
		((INameScope)nameScope).RegisterName("BodyStack", BodyStack);
		card.Content = BodyStack;
		page.Add(card);

		VerticalStackLayout actions = new VerticalStackLayout
		{
			Spacing = 10.0
		};
		actions.Add(new Label
		{
			Text = "点下面的「我已阅读并同意」即表示你接受以上全部条款。",
			FontSize = DesignV2.FontCaption,
			TextColor = DesignV2.TextTertiary,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		});

		Button agreeBtn = new Button
		{
			Text = "我已阅读并同意",
			FontSize = DesignV2.FontButton,
			FontAttributes = FontAttributes.Bold,
			HeightRequest = DesignV2.HeightButton,
			CornerRadius = (int)DesignV2.RadiusMedium,
			BackgroundColor = DesignV2.Primary,
			TextColor = Colors.White
		};
		agreeBtn.Clicked += Agree_Clicked;
		DesignV2.AttachPressFeedback(agreeBtn);
		actions.Add(agreeBtn);

		Button declineBtn = new Button
		{
			Text = "不同意，退出",
			FontSize = DesignV2.FontButtonSm,
			HeightRequest = DesignV2.HeightButtonSm,
			CornerRadius = (int)DesignV2.RadiusMedium,
			BackgroundColor = Colors.Transparent,
			BorderColor = DesignV2.Hairline,
			BorderWidth = 1.0,
			TextColor = DesignV2.Danger
		};
		declineBtn.Clicked += Decline_Clicked;
		DesignV2.AttachPressFeedback(declineBtn);
		actions.Add(declineBtn);
		page.Add(actions);

		RootScroll.Content = page;
		Content = RootScroll;
	}
}
