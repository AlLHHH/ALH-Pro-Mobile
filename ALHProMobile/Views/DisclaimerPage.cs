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
	internal const string OfficialGroup = "767832870";
	internal static readonly (string Head, string Body, bool Important)[] Sections =
	{
		("一、请先备份原件", "请先备份重要文件，预留存储空间，长视频建议先试一小段。应用会另存结果。确认画面、声音和时长正常后，再决定是否删除原件。\n\n软件缺陷、设备兼容性问题、存储不足或系统结束后台任务，都可能导致处理失败、文件损坏或数据丢失。任务中断后，未保存的进度可能无法恢复。", true),
		("二、设备负荷与后台运行", "超分和补帧会持续使用处理器、内存和存储空间，可能增加耗电和发热，引起卡顿或降频。「全速」会关闭应用自身的温控调速，系统仍可限制性能。设备异常发热或出现温度警告时，请停止处理并按系统提示操作。\n\n后台运行和通知权限可按需开启。即使已开启，系统仍可能中断任务。", false),
		("三、处理结果的局限", "超分和修复可能生成原片中不存在的细节。补帧、去重和转码可能产生重影、漏帧、色差、压缩损失或音画偏差。请保留原件，不要仅凭处理结果判断真实细节或作出重要决定。", false),
		("四、素材与他人权益", "请仅处理有权使用的图片、视频和音频，尊重著作权、肖像权及个人隐私。不得利用本软件伪造证据、冒充他人或传播违法内容。", false),
		("五、导出免责声明", "导出不代表获得素材授权。发布或商用前，请确认已取得所需许可。", false),
		("六、本地处理与日志隐私", "你选择的素材在设备上处理，处理过程不向开发者上传素材。临时文件可在任务结束后通过「清理缓存」清理。保存到相册的成品可能被设备上的同步服务备份。\n\n诊断日志在本机记录处理参数、系统环境、耗时和错误类型，自动过滤可识别的文件名、路径和敏感字段。日志过大时会移除较早的记录。关闭「显示运行日志」只隐藏界面显示。仅在你主动分享或导出时，才会将过滤后的副本交给你选择的应用或存储位置。", false),
		("七、联网与第三方服务", "本地处理无需联网。启用自动检查后，应用在启动时和前台使用期间每两小时检查一次版本。自动或手动检查时，应用会连接 GitHub 查询版本，对方可接收 IP 地址等网络请求信息。可在设置中开启「不再提示更新」关闭自动检查。\n\n下载由浏览器完成。选择镜像会访问第三方 gh-proxy.com，请对照官方发布页核对安装包。访问官网、赞赏平台或分享文件时，相关服务按各自的条款处理信息。赞赏完全自愿。", false),
		("八、开源许可与品牌", "软件源码采用 GNU GPL 第 3 版（GPL-3.0），允许商业使用。分发原版或修改版时，请按许可证保留声明并履行相应的源码提供义务。仅在本地修改和使用，无需向公众发布源码。\n\n开源许可不授予冒用官方名称、图标或赞赏码的权利。第三方组件与模型各自适用相应许可。许可原文及第三方声明见 github.com/AlLHHH/ALH-Pro-Mobile。", false),
		("九、责任限制与用户权利", "本软件按现状提供，无法保证在所有设备上持续运行、处理成功或满足特定用途。因使用或无法使用本软件发生损失时，责任依适用法律确定。开发者仅在法律允许的范围内限制责任。\n\n本声明不排除或限制依法不得免除或限制的责任，包括造成人身损害，或因故意、重大过失造成财产损失的责任。你依法享有的权利不受影响。", true),
		("十、查阅、更新与反馈", $"可在「设置」中重新查阅本协议。重要条款变更后，应用会再次提示你阅读并确认。如有疑问或需要解释，请通过官方Q群 {OfficialGroup} 联系开发者。", false)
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
		var sections = Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			var item = sections[i];
			VerticalStackLayout section = new VerticalStackLayout
			{
				Spacing = 6.0
			};
			section.Add(MkLabel(item.Head, 14.5, "TextPrimary", bold: true));
			section.Add(MkLabel(item.Body, 14.0, item.Important ? "TextPrimary" : "TextSecondary", bold: item.Important, lineHeight: 1.55));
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

	private async void Agree_Clicked(object sender, EventArgs e)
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
			_agreeing = false;
			await DisplayAlert("未能保存选择", "请检查设备存储空间后重试。", "知道了");
			return;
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
