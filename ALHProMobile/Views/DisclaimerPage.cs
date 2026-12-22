using System;
using System.CodeDom.Compiler;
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
	internal static readonly (string Head, string Body)[] Sections = new(string, string)[10]
	{
		("一、使用范围", "ALH Pro 在本机处理你选择的图片和视频，提供超分、补帧和去除重复帧等功能。使用前请阅读以下说明。"),
		("二、素材与隐私", "请只处理你有权使用的素材，尊重他人的著作权、肖像和隐私。请勿利用本软件伪造他人言行或误导他人。"),
		("三、本地处理与日志", "图片和视频在本机处理，结果另存，原片保持不变。运行日志可能包含设备信息、文件名和路径。分享日志时，所选应用和接收方将获得该文件。分享前请检查是否含有敏感信息。同意后，应用启动时会向 GitHub 查询公开版本信息，不上传素材。可在设置中开启「不再提示更新」关闭启动检查。选择镜像下载时，浏览器会连接第三方镜像服务 gh-proxy.com。访问外部网站、赞赏或通过其他应用分享时，请留意相应服务的使用条款和隐私规则。"),
		("四、处理效果", "超分可能生成原片中没有的细节，补帧可能出现重影或运动偏差。请对照原片核实，勿将生成内容视为真实记录。"),
		("五、导出免责声明", "导出不代表获得素材授权。发布或商用前，请确认已取得所需许可。"),
		("六、开源许可、免费分发与二改义务", "本软件本体代码遵循 GNU GPLv3（GNU 通用公共许可证第 3 版）开源协议发布（手机版开源仓库:https://github.com/AlLHHH/ALH-Pro-Mobile,官网:https://alhpro.cn）。允许你原样免费分享、传播本软件安装包,但不得捆绑恶意程序、广告插件或篡改原始安装包。任何基于本软件源码进行的修改与再分发,均须严格遵守 GPLv3 协议,完整公开修改后的源代码并继续沿用 GPLv3 许可。"),
		("七、品牌商标保留与商业双授权", "「ALH Pro」软件名称及「AP」品牌图标与视觉标识仅限官方原版使用,不随开源代码一并授权;未经作者书面授权,不得将上述名称或标识用于任何第三方修改版、二次打包版或派生软件,亦不得冒充官方版本。如需闭源二改、豁免 GPLv3 开源义务或进行商业集成,须通过官网 https://alhpro.cn 联系作者获取书面商业授权。"),
		("八、第三方开源组件与模型", "本软件内置的第三方推理引擎、模型与开源库——包括 ncnn、Real-ESRGAN 系列、4xLSDIRCompactR3、Real-CUGAN、RIFE 4.13 / 4.6、ALH-Frame、.NET MAUI 与 SkiaSharp——均归其各自著作权人所有,并依其各自原开源协议使用,不受本软件 GPLv3 协议的反向限制。"),
		("九、软件使用风险与责任限制", "长时间处理可能导致耗电增加、设备发热、降频或卡顿。软件缺陷、系统限制、设备兼容性及存储空间不足可能导致应用异常退出、任务中断、文件损坏或数据丢失。请事先备份重要资料，保留原件并核对输出。设备出现异常发热时，请暂停处理。\n\n本软件按现状提供，不保证持续可用、完全无误或满足特定用途。对于使用或无法使用本软件所产生的损失，开发者仅在法律允许的范围内免除或限制责任。本声明不排除依法不得免除的责任，包括造成人身损害或因故意、重大过失造成财产损失的责任。"),
		("十、条款更新", "条款更新后，应用会提示你重新阅读并确认。")
	};

	internal static string AgreementText => string.Join("\n\n", Array.ConvertAll(Sections, item => item.Head + "\n" + item.Body));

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
		BodyStack.Clear();
		(string, string)[] sections = Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			(string, string) tuple = sections[i];
			VerticalStackLayout section = new VerticalStackLayout
			{
				Spacing = 6.0
			};
			section.Add(MkLabel(tuple.Item1, 14.5, "TextPrimary", bold: true));
			section.Add(MkLabel(tuple.Item2, 14.0, "TextSecondary", bold: false, lineHeight: 1.55));
			BodyStack.Add(section);
		}
	}

	private static Label MkLabel(string text, double fs, string colorKey, bool bold, double lineHeight = 0.0)
	{
		Label label = new Label
		{
			Text = text,
			FontSize = fs,
			FontAttributes = (bold ? FontAttributes.Bold : FontAttributes.None),
			LineBreakMode = LineBreakMode.WordWrap,
			HorizontalOptions = LayoutOptions.Fill
		};
		label.SetDynamicResource(Label.TextColorProperty, colorKey);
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
		this.SetDynamicResource(VisualElement.BackgroundColorProperty, "AppBg");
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
			Padding = new Thickness(16.0, 12.0, 16.0, 16.0)
		};

		VerticalStackLayout headBlock = new VerticalStackLayout { Spacing = 6.0 };
		Label titleLbl = new Label
		{
			Text = "使用协议与免责声明",
			FontSize = DesignV2.FontNav,
			FontAttributes = FontAttributes.Bold
		};
		titleLbl.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
		headBlock.Add(titleLbl);

		VerLabel = new Label
		{
			Text = "",
			FontSize = DesignV2.FontCaption
		};
		VerLabel.SetDynamicResource(Label.TextColorProperty, "TextTertiary");
		((INameScope)nameScope).RegisterName("VerLabel", VerLabel);
		headBlock.Add(VerLabel);
		page.Add(headBlock);

		Border card = DesignV2.CreateCard(16.0, 16.0);
		BodyStack = new VerticalStackLayout { Spacing = 16.0 };
		((INameScope)nameScope).RegisterName("BodyStack", BodyStack);
		card.Content = BodyStack;
		page.Add(card);

		VerticalStackLayout actions = new VerticalStackLayout
		{
			Spacing = 10.0
		};
		Label tip = new Label
		{
			Text = "点下面的「我已阅读并同意」即表示你接受以上全部条款。",
			FontSize = DesignV2.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		tip.SetDynamicResource(Label.TextColorProperty, "TextTertiary");
		actions.Add(tip);

		Button agreeBtn = new Button { Text = "我已阅读并同意" };
		DesignV2.ApplyPrimaryButton(agreeBtn);
		DesignV2.TrackPage(this);
		agreeBtn.Clicked += Agree_Clicked;
		actions.Add(agreeBtn);

		Button declineBtn = new Button { Text = "不同意，退出" };
		DesignV2.ApplyDangerButton(declineBtn);
		declineBtn.Clicked += Decline_Clicked;
		actions.Add(declineBtn);
		page.Add(actions);

		RootScroll.Content = page;
		Content = RootScroll;
	}
}
