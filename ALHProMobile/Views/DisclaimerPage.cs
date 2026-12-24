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
		var sections = Agreement.Sections;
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
