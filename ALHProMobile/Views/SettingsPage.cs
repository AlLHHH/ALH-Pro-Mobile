using System;
using System.CodeDom.Compiler;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ALHProMobile.Controls;
using ALHProMobile.Services;
using Android.OS;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
using DV = ALHProMobile.Resources.Styles.DesignV2;

namespace ALHProMobile.Views;

[XamlFilePath("Views\\SettingsPage.xaml")]
public class SettingsPage : ContentPage
{
	private bool _rowsRefreshed;

	private bool? _uiBusy;

	private string _logAll = "";

	private char _logFilter = 'A';

	private Microsoft.Maui.Controls.Window? _batteryWindow;

	private int _busyUiPending;

	private bool _logDetailLoading;

	private bool _logCopying;

	private bool _logSharing;

	private bool _cleaning;

	private int _cacheLabelSeq;

	private bool _themeHooked;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border BusyBanner;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label BusyBannerText;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label DeviceInfoLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border BatteryCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label BatteryStatusLabel;
	private Button _batteryRequest;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout BackendBlock;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup BackendPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup ThemePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid KeepRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Switch KeepScreenCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid ShowLogRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Switch ShowLogCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Slider PerfGearSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label Gear1Label;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label Gear2Label;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label Gear3Label;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label PerfGearHint;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label CacheSizeLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid StoreBtnRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button CleanCacheBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button ResetBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LogFileLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LogView;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label VersionLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button LicenseBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid LogOverlay;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LogPathLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView LogDetailScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LogDetailView;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button LogFilterAllBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button LogFilterErrBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button LogFilterOpBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button LogBottomBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button ClearLogFileBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid InfoOverlay;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label InfoTitleLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView InfoScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label InfoBodyLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid SponsorOverlay;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border SponsorCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Image SponsorImg;

	private Border SponsorInlineCard;

	private Image SponsorInlineImg;

	private Border _logPanel;
	private Border _infoPanel;
	private ScrollView _mainScroll;

	private const bool SponsorImageAvailable = true;

	private const double PageMargin = 16.0;

	private const double CardPadding = DV.CardInset;

	private const double CardSpacing = 12.0;

	private const double CardRadius = 18.0;

	private const double RowMinHeight = 48.0;

	private (VisualElement Row, VisualElement Ctl)[] LockRows => new(VisualElement, VisualElement)[5]
	{
		(BackendBlock, BackendPills),
		(KeepRow, KeepScreenCheck),
		(ShowLogRow, ShowLogCheck),
		(StoreBtnRow, CleanCacheBtn),
		(StoreBtnRow, ResetBtn)
	};

	public SettingsPage()
	{
		InitializeComponent();
		ApplySponsorAssetFallback();
		VersionLabel.Text = AppInfo.Current.VersionString;
		RefreshRows();
		UpdateLogFileLabel();
		UpdateCacheLabel();
		try
		{
			string text = AppDebug.Recent(30);
			if (text.Length > 0)
			{
				LogView.Text = text;
			}
		}
		catch
		{
		}
		HookThemeRefresh();
	}

	private void HookThemeRefresh()
	{
		if (_themeHooked) return;
		_themeHooked = true;
		DV.TrackPage(this, static page =>
		{
			page.UpdatePerfGearUi(AppSettings.PerfGear);
			page.PaintLogFilters();
		});
	}

	private void RefreshRows()
	{
		_rowsRefreshed = true;
		KeepScreenCheck.IsToggled = AppSettings.KeepScreenOn;
		ShowLogCheck.IsToggled = AppSettings.ShowLogPanel;
		int perfGear = AppSettings.PerfGear;
		PerfGearSlider.Value = perfGear;
		UpdatePerfGearUi(perfGear);
		BackendPills.Select((int)AppSettings.InferenceBackend);
		ThemePills.Select((int)AppSettings.ThemeMode);
		DeviceInfoLabel.Text = DeviceSummary();
		_rowsRefreshed = false;
		RefreshBusyUi();
	}

	private void RefreshBusyUi()
	{
		_uiBusy = null;
		ApplyBusyUi();
	}

	private void ApplyBusyUi()
	{
		bool busy = JobHost.Busy;
		if (_uiBusy != busy)
		{
			_uiBusy = busy;
			(VisualElement, VisualElement)[] lockRows = LockRows;
			for (int i = 0; i < lockRows.Length; i++)
			{
				(VisualElement, VisualElement) tuple = lockRows[i];
				var (visualElement, _) = tuple;
				tuple.Item2.IsEnabled = !busy;
				visualElement.Opacity = (busy ? 0.4 : 1.0);
			}
			ClearLogFileBtn.IsEnabled = !busy;
			ClearLogFileBtn.Opacity = (busy ? 0.4 : 1.0);
			if (_cleaning)
			{
				CleanCacheBtn.IsEnabled = false;
			}
			BusyBanner.IsVisible = busy;
			if (busy)
			{
				string title = JobHost.Title;
				BusyBannerText.Text = "正在处理「" + (string.IsNullOrEmpty(title) ? "任务" : title) + "」 · 设置项已暂时锁定,「性能调整」可随时改。";
			}
		}
	}

	private void JobStateChanged()
	{
		if (Interlocked.Exchange(ref _busyUiPending, 1) != 0)
		{
			return;
		}
		try
		{
			MainThread.BeginInvokeOnMainThread(delegate
			{
				Interlocked.Exchange(ref _busyUiPending, 0);
				ApplyBusyUi();
			});
		}
		catch
		{
			Interlocked.Exchange(ref _busyUiPending, 0);
		}
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		UpdateLogFileLabel();
		UpdateCacheLabel();
		RefreshBatteryRow();
		if (_batteryWindow == null && Window != null)
		{
			_batteryWindow = Window;
			_batteryWindow.Activated += BatteryWindowActivated;
		}
		JobHost.Changed += JobStateChanged;
		ApplyBusyUi();
		DV.RefreshCardShadows(this, DV.IsDarkTheme);
		if (_mainScroll != null)
		{
			SpringMotion.AnimateTabEnter(_mainScroll, SpringMotion.LastTabDirection);
		}
	}

	private void BatteryWindowActivated(object? sender, EventArgs e) => RefreshBatteryRow();

	protected override void OnDisappearing()
	{
		if (_batteryWindow != null)
		{
			_batteryWindow.Activated -= BatteryWindowActivated;
			_batteryWindow = null;
		}
		JobHost.Changed -= JobStateChanged;
		base.OnDisappearing();
	}

	private static string DeviceSummary()
	{
		try
		{
			string text = (Build.Manufacturer + " " + Build.Model).Trim();
			string text2 = "";
			try
			{
				text2 = (Build.Hardware ?? "").Trim();
			}
			catch
			{
			}
			DeviceTier tier = DeviceCapabilities.Tier;
			string value = ((tier.RamMB >= 1024) ? $"{(double)tier.RamMB / 1024.0:0.#}GB" : $"{tier.RamMB}MB");
			string text3 = text;
			if (text2.Length > 0)
			{
				text3 = text3 + " · " + text2;
			}
			return text3 + $" · 安卓 {Build.VERSION.Release} · {DeviceCapabilities.CoresText(tier)} · {value}";
		}
		catch
		{
			return "读取失败(点击此行查看详情)";
		}
	}

	private async void DeviceInfo_Tapped(object sender, TappedEventArgs e)
	{
		if (sender is VisualElement ve)
		{
			_ = SpringMotion.PlayTapBounceAsync(ve, 0.98);
		}
		string message;
		try
		{
			message = DeviceCapabilities.DescribeShort();
		}
		catch
		{
			message = "读取失败";
		}
		await DisplayAlert("设备信息", message, "确定");
	}

	private void HelpBtn_Clicked(object sender, EventArgs e)
	{
		var (title, text) = (((sender as Button)?.CommandParameter as string) ?? "") switch
		{
			"ai" => ("推理后端", "自动（默认）：超分与补帧分别在首次运行时于 320×320 探针上实测 GPU(Vulkan) 与 CPU 耗时，GPU 比 CPU 快 20% 以上才选 GPU，结果会落盘缓存；异常会自动安全回退 CPU。\n\nGPU (Vulkan)：手动优先使用 GPU，跳过“GPU 较慢自动改 CPU”的速度比门槛；仍保留半精度→全精度数值对拍，设备没有 Vulkan 设备或数值异常时会安全回退 CPU 并写入日志，驱动异常仍可能中断任务。\n\nCPU：固定使用 CPU，跳过 Vulkan 探测与驱动初始化。\n\nALH Frame 始终使用 CPU，不受这项影响。"),
			"keep" => ("处理期间保持亮屏", "应用在前台处理时防止屏幕自动熄灭。手动锁屏后，前台服务和唤醒锁会尽量维持任务运行。系统仍可能限制后台活动或因内存不足结束进程。\n\n小米 HyperOS 可将应用省电策略设为无限制。一加、OPPO 和 vivo 可检查后台活动或后台高耗电权限。如系统提供自启动和最近任务加锁，可按需开启。具体名称随系统版本变化。"),
			"speed" => ("性能调整", "保守和均衡会根据系统报告的热状态，在超分分块或补帧之间短暂等待，降温后恢复。保守档在后台额外让出算力。全速档关闭应用温控，系统仍可降频。所有档位都保留内存保护。"),
			_ => ("说明", "该设置项的详细说明暂缺。"),
		};
		ShowInfo(title, text);
	}

	private void ShowInfo(string title, string text)
	{
		InfoTitleLabel.Text = title;
		InfoBodyLabel.Text = text;
		SpringMotion.ShowOverlaySpring(InfoOverlay, _infoPanel);
		if (InfoScroll.Content != null)
		{
			InfoScroll.ScrollToAsync(0.0, 0.0, animated: false);
		}
	}

	private void InfoOverlay_Tapped(object? sender, TappedEventArgs e)
	{
		InfoOverlay.IsVisible = false;
	}

	private void InfoClose_Clicked(object? sender, EventArgs e)
	{
		InfoOverlay.IsVisible = false;
	}

	private void LicenseBtn_Clicked(object sender, EventArgs e)
	{
		ShowInfo("开源许可", "ALH Pro 在本机处理图片和视频。本应用包含下列第三方开源组件与模型,按各自的上游许可证分发:\n\n运行时与图形\n· .NET MAUI — MIT License\n· SkiaSharp — MIT License\n· ncnn — BSD-3-Clause License\n\nAI 模型与算法\n· Real-ESRGAN(超分模型 animevideov3 / general-x4v3)— BSD-3-Clause License\n· 4xLSDIRCompactR3(超分模型 lsdir_compact_r3_x4)— CC-BY-4.0 License（作者 Philip Hofmann / Phhofm/models；由上游权重转换为 ncnn 格式；许可链接 https://creativecommons.org/licenses/by/4.0/ ，全文见随附 THIRD_PARTY_NOTICES.md 与 LICENSES/CC-BY-4.0.txt）\n· Real-CUGAN(超分模型 up4x-denoise3x)— MIT License（Real-CUGAN Copyright (c) 2022 bilibili；realcugan-ncnn-vulkan Copyright (c) 2019 nihui；由上游权重转换为 ncnn 格式；MIT 全文见随附 THIRD_PARTY_NOTICES.md）\n· RIFE(视频补帧)— MIT License\n  - TNTwise/rife-ncnn-vulkan（rife-v4.13-lite 模型与 Vulkan 参考实现）Copyright (c) 2020 nihui; MIT License\n  - Practical-RIFE（hzwer/Practical-RIFE）Copyright (c) 2021 hzwer; MIT License\n  - nihui/rife-ncnn-vulkan（算法与 rife.Warp 着色器）Copyright (c) 2020 nihui; MIT License\n  - 本应用的 rife413_flownet.{param,bin} 来自 TNTwise/rife-ncnn-vulkan 的 MIT rife-v4.13-lite 模型；rife413_halfresflow.param 为同一权重派生的半分辨率光流图；librifewarp.so 的 Vulkan rife.Warp 移植自上述 MIT 实现。\n· ALH-Frame v5.0(光流补帧)— Apache License 2.0\n\n系统能力\n· 视频解码 / 编码:Android MediaCodec · MediaExtractor · MediaMuxer\n\n上述项目的版权归各自作者所有；完整许可文本、归属与修改说明见随附 THIRD_PARTY_NOTICES.md。");
	}

	private void BackendPills_SelectionChanged()
	{
		if (_rowsRefreshed)
		{
			return;
		}
		int idx = Math.Clamp(BackendPills.SelectedIndex, 0, 2);
		InferenceBackendMode mode = (InferenceBackendMode)idx;
		if (AppSettings.InferenceBackend == mode)
		{
			return;
		}
		AppSettings.InferenceBackend = mode;
		AppDebug.LogAction("设置:推理后端 → " + AppSettings.InferenceBackendName(mode));
	}

	private void ThemePills_SelectionChanged()
	{
		if (_rowsRefreshed)
		{
			return;
		}
		int idx = Math.Clamp(ThemePills.SelectedIndex, 0, 2);
		AppThemeMode mode = idx switch
		{
			1 => AppThemeMode.Light,
			2 => AppThemeMode.Dark,
			_ => AppThemeMode.System,
		};
		if (AppSettings.ThemeMode == mode)
		{
			return;
		}
		AppSettings.ThemeMode = mode;
		AppDebug.LogAction("设置:主题 → " + AppSettings.ThemeModeName(mode));
	}

	private void KeepScreenCheck_Toggled(object sender, ToggledEventArgs e)
	{
		if (!_rowsRefreshed)
		{
			AppSettings.KeepScreenOn = e.Value;
		}
	}

	private void ShowLogCheck_Toggled(object sender, ToggledEventArgs e)
	{
		if (!_rowsRefreshed)
		{
			AppSettings.ShowLogPanel = e.Value;
		}
	}

	private static int SnapGear(double v)
	{
		if (!(v < 1.5))
		{
			if (!(v > 2.5))
			{
				return 2;
			}
			return 3;
		}
		return 1;
	}

	private void PerfGearSlider_Changed(object sender, ValueChangedEventArgs e)
	{
		int num = SnapGear(e.NewValue);
		UpdatePerfGearUi(num);
		if (!_rowsRefreshed && num != AppSettings.PerfGear)
		{
			AppSettings.PerfGear = num;
		}
	}

	private void PerfGearSlider_DragCompleted(object sender, EventArgs e)
	{
		int num = SnapGear(PerfGearSlider.Value);
		if (Math.Abs(PerfGearSlider.Value - (double)num) > 0.001)
		{
			PerfGearSlider.Value = num;
		}
		UpdatePerfGearUi(num);
		if (!_rowsRefreshed)
		{
			AppSettings.PerfGear = num;
		}
	}

	private void UpdatePerfGearUi(int gear)
	{
		Color color = DV.CurPrimary;
		Color color2 = DV.CurTextTertiary;
		Gear1Label.TextColor = ((gear == 1) ? color : color2);
		Gear2Label.TextColor = ((gear == 2) ? color : color2);
		Gear3Label.TextColor = ((gear == 3) ? color : color2);
		Gear1Label.FontAttributes = ((gear == 1) ? FontAttributes.Bold : FontAttributes.None);
		Gear2Label.FontAttributes = ((gear == 2) ? FontAttributes.Bold : FontAttributes.None);
		Gear3Label.FontAttributes = ((gear == 3) ? FontAttributes.Bold : FontAttributes.None);
		Label perfGearHint = PerfGearHint;
		perfGearHint.Text = gear switch
		{
			1 => "常温前台满速，后台稍慢，过热时主动降速",
			3 => "关闭应用温控，系统仍可能降频",
			_ => "常温前后台满速，过热时适当降速",
		};
	}

	private async void GitHubBtn_Clicked(object sender, EventArgs e)
	{
		await AppLinks.OpenAsync(this, AppLinks.GitHub);
	}

	private async void WebsiteBtn_Clicked(object sender, EventArgs e)
	{
		await AppLinks.OpenWebsiteAsync(this);
	}

	private void SponsorBtn_Clicked(object sender, EventArgs e)
	{
		if (SponsorImageAvailable)
		{
			SponsorImg.Source = "zanshang.jpg";
		}
		double num = DeviceDisplay.Current.MainDisplayInfo.Height / DeviceDisplay.Current.MainDisplayInfo.Density;
		SponsorCard.MaximumHeightRequest = Math.Max(300.0, num - 120.0);
		SpringMotion.ShowOverlaySpring(SponsorOverlay, SponsorCard);
	}

	private void ApplySponsorAssetFallback()
	{
		if (SponsorImageAvailable)
		{
			return;
		}
		try
		{
			SponsorImg.Source = null;
			SponsorImg.IsVisible = false;
			if (SponsorImg.Parent is VisualElement card)
			{
				card.IsVisible = false;
			}
			if (SponsorInlineImg != null)
			{
				SponsorInlineImg.Source = null;
				SponsorInlineImg.IsVisible = false;
			}
			if (SponsorInlineCard != null)
			{
				SponsorInlineCard.IsVisible = false;
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 赞赏码兜底失败: " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	private void SponsorClose_Clicked(object sender, EventArgs e)
	{
		SponsorOverlay.IsVisible = false;
	}

	private void SponsorOverlay_Tapped(object sender, TappedEventArgs e)
	{
		SponsorOverlay.IsVisible = false;
	}

	private async void SponsorIfdian_Clicked(object sender, EventArgs e)
	{
		await AppLinks.OpenAsync(this, AppLinks.Sponsor);
	}

	private async void SponsorSave_Clicked(object sender, EventArgs e)
	{
		if (!SponsorImageAvailable)
		{
			await DisplayAlert("暂不可保存", "本版未随包提供赞赏码图片(找不到官方原件,也不生成替代二维码)。\n如需支持作者,可点「爱发电主页」前往官方页面。", "好");
			return;
		}
		try
		{
			string tmp = System.IO.Path.Combine(FileSystem.CacheDirectory, "zanshang.jpg");
			await using (Stream src = await FileSystem.OpenAppPackageFileAsync("zanshang.jpg"))
			{
				await using FileStream dst = File.Create(tmp);
				await src.CopyToAsync(dst);
			}
			GallerySaver.SaveResult saveResult = await GallerySaver.SaveImageAsync(tmp, $"ALHPro_赞赏码_{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
			await DisplayAlert("已保存", saveResult.InGallery ? "赞赏码已存到相册 Pictures/ALH Pro。" : ("赞赏码已保存:\n" + saveResult.Path), "好");
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 保存赞赏码失败: " + ex.GetType().Name + ": " + ex.Message);
			await DisplayAlert("保存失败", ex.Message, "好");
		}
	}

	private async void CleanBtn_Clicked(object sender, EventArgs e)
	{
		if (_cleaning)
		{
			return;
		}
		_cleaning = true;
		Button button = sender as Button;
		if (button != null)
		{
			button.IsEnabled = false;
			button.Text = "清理中…";
		}
		try
		{
			(int removed, long usedBytes) = await Task.Run(delegate
			{
				int num = Cleanup.CleanCache(null);
				return (num, Cleanup.UsedBytes());
			});
			Interlocked.Increment(ref _cacheLabelSeq);
			SetCacheLabel(usedBytes);
			long num2 = usedBytes;
			string message = ((removed == 0) ? "没有可清理的残留文件。生成时间不足 10 分钟的临时文件会被保留,以免误删正在使用的数据。" : ((num2 > 1048576) ? ($"已清理 {removed} 项,当前仍占用 {(double)num2 / 1048576.0:0.0} MB\n" + "正在处理的任务与生成时间不足 10 分钟的临时文件不会被删除,将在处理结束或下次启动时自动清理。") : $"已清理 {removed} 项残留文件"));
			await DisplayAlert("清理完成", message, "确定");
		}
		catch (Exception ex)
		{
			AppDebug.LogException("SettingsPage.CleanCache", ex);
			await DisplayAlert("清理失败", ex.Message.Split('\n')[0], "确定");
		}
		finally
		{
			_cleaning = false;
			if (button != null)
			{
				button.Text = "清理缓存";
				button.IsEnabled = !JobHost.Busy;
			}
		}
	}

	private void SetCacheLabel(long usedBytes)
	{
		try
		{
			CacheSizeLabel.Text = ((usedBytes >= 1048576) ? $"{(double)usedBytes / 1048576.0:0.0} MB" : $"{usedBytes / 1024} KB");
		}
		catch
		{
			CacheSizeLabel.Text = "—";
		}
	}

	private void UpdateCacheLabel()
	{
		int seq = Interlocked.Increment(ref _cacheLabelSeq);
		try
		{
			_ = Task.Run(delegate
			{
				long usedBytes = 0L;
				try
				{
					usedBytes = Cleanup.UsedBytes();
				}
				catch
				{
				}
				try
				{
					MainThread.BeginInvokeOnMainThread(delegate
					{
						if (Volatile.Read(ref _cacheLabelSeq) == seq)
						{
							SetCacheLabel(usedBytes);
						}
					});
				}
				catch
				{
				}
			});
		}
		catch
		{
			SetCacheLabel(0L);
		}
	}

	private async void ResetBtn_Clicked(object sender, EventArgs e)
	{
		if (await DisplayAlert("恢复默认设置", "将全部设置项恢复为出厂默认,包括:主题、推理后端、处理期间保持亮屏、性能调整、补帧质量档、视频超分并行解码与编码;超分档位在各处理页上,同样会回到默认。\n\n其中「主题」的默认是跟随系统,「推理后端」的默认是自动(首次实测择快并缓存),「性能调整」的默认是均衡档。\n\n日志、缓存与内置模型不受影响。\n\n是否确认恢复默认?", "恢复默认", "取消"))
		{
			AppSettings.ResetToDefaults();
			RefreshRows();
			UpdateCacheLabel();
			AppDebug.Log("设置: 已恢复默认(仅设置项;日志、缓存、模型未删除)");
			await DisplayAlert("已恢复默认", "所有设置项已恢复为默认值。", "确定");
		}
	}

	private void RefreshLogBtn_Clicked(object sender, EventArgs e)
	{
		string text = AppDebug.Recent(30);
		LogView.Text = ((text.Length > 0) ? text : "暂无日志");
		UpdateLogFileLabel();
		UpdateCacheLabel();
	}

	private void UpdateLogFileLabel()
	{
		try
		{
			long fileBytes = AppDebug.FileBytes;
			string text = ((fileBytes >= 1048576) ? $"{(double)fileBytes / 1048576.0:0.0} MB" : $"{fileBytes / 1024} KB");
			string initError = AppDebug.InitError;
			string text2 = ((initError != null) ? (" · ⚠ 无法写入:" + initError) : "");
			LogFileLabel.Text = "本地日志 · " + text + text2;
		}
		catch
		{
			LogFileLabel.Text = "";
		}
	}

	private async void ClearLogFileBtn_Clicked(object sender, EventArgs e)
	{
		if (await DisplayAlert("清理日志", "将永久删除已保存的全部历史日志,删除后无法恢复。\n\n是否清理日志?", "清理", "取消"))
		{
			AppDebug.ClearFile();
			LogView.Text = "日志已清理";
			UpdateLogFileLabel();
			UpdateCacheLabel();
			LogOverlay.IsVisible = false;
		}
	}

	private async void LogDetailBtn_Clicked(object sender, EventArgs e)
	{
		if (_logDetailLoading)
		{
			return;
		}
		_logDetailLoading = true;
		Button button = sender as Button;
		string originalText = button?.Text;
		if (button != null)
		{
			button.IsEnabled = false;
			button.Text = "读取中…";
		}
		try
		{
			string text = await Task.Run(BuildDiagnosticText);
			_logAll = text ?? "";
			_logFilter = 'A';
			PaintLogFilters();
			RenderLogDetail();
			UpdateLogFileLabel();
			try
			{
				long fileBytes = AppDebug.FileBytes;
				string value = ((fileBytes >= 1048576) ? $"{(double)fileBytes / 1048576.0:0.0} MB" : $"{fileBytes / 1024} KB");
				LogPathLabel.Text = $"文件:{AppDebug.LogPath}(当前 {value})";
			}
			catch
			{
				LogPathLabel.Text = "";
			}
			SpringMotion.ShowOverlaySpring(LogOverlay, _logPanel);
			await ScrollLogToEndAsync();
		}
		catch (Exception ex)
		{
			AppDebug.LogException("SettingsPage.LogDetail", ex);
			try
			{
				await DisplayAlert("读取详情失败", ex.Message.Split('\n')[0], "确定");
			}
			catch
			{
			}
		}
		finally
		{
			_logDetailLoading = false;
			if (button != null)
			{
				button.IsEnabled = true;
				button.Text = originalText ?? "详情";
			}
		}
	}

	private static string BuildDiagnosticText()
	{
		StringBuilder stringBuilder = new StringBuilder();
		try
		{
			stringBuilder.AppendLine("========== ALH Pro 诊断详情 ==========");
			stringBuilder.AppendLine($"生成时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 最近错误 ----------");
			try { stringBuilder.AppendLine(AppDebug.RecentErrorsText()); } catch { stringBuilder.AppendLine("(读取失败)"); }
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 最近操作 ----------");
			try { stringBuilder.AppendLine(AppDebug.RecentActionsText()); } catch { stringBuilder.AppendLine("(读取失败)"); }
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 环境 ----------");
			try { stringBuilder.AppendLine(AppDebug.EnvironmentBlock()); } catch { stringBuilder.AppendLine("(环境信息读取失败)"); }
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 当前设置 ----------");
			try { stringBuilder.AppendLine(AppSettings.SnapshotText()); } catch { stringBuilder.AppendLine("(设置读取失败)"); }
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 日志(文件尾部 2000 行) ----------");
			string text = AppDebug.ReadFileTail(2000);
			if (text.Length == 0)
			{
				text = AppDebug.Recent(400);
			}
			stringBuilder.AppendLine((text.Length > 0) ? text : "暂无日志");
		}
		catch (Exception ex)
		{
			try { stringBuilder.AppendLine($"(生成详情失败: {ex.GetType().Name}: {ex.Message})"); } catch { }
		}
		return stringBuilder.ToString();
	}

	private void LogFilterBtn_Clicked(object sender, EventArgs e)
	{
		_logFilter = FilterOf(sender as Button);
		PaintLogFilters();
		RenderLogDetail();
		_ = ScrollLogToEndAsync();
	}

	private static char FilterOf(Button? b)
	{
		string text = b?.Text;
		if (!(text == "错误"))
		{
			if (text == "操作")
			{
				return 'O';
			}
			return 'A';
		}
		return 'E';
	}

	private void PaintLogFilters()
	{
		if (LogFilterAllBtn == null || LogFilterErrBtn == null || LogFilterOpBtn == null)
		{
			return;
		}
		Button[] array = new Button[3] { LogFilterAllBtn, LogFilterErrBtn, LogFilterOpBtn };
		foreach (Button obj in array)
		{
			bool flag = FilterOf(obj) == _logFilter;
			obj.TextColor = (flag ? DV.CurPrimary : DV.CurTextSecondary);
			obj.BorderColor = (flag ? DV.CurPrimary : DV.CurHairlineSoft);
			obj.FontAttributes = (flag ? FontAttributes.Bold : FontAttributes.None);
		}
	}

	private void RenderLogDetail()
	{
		if (_logFilter == 'A' || _logAll.Length == 0)
		{
			LogDetailView.Text = _logAll;
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		int num = 0;
		bool flag = false;
		string[] array = _logAll.Split('\n');
		foreach (string text in array)
		{
			bool flag2 = text.Contains("❌");
			bool flag3 = false;
			if (_logFilter == 'E' && !flag2)
			{
				int num2 = text.IndexOf(']');
				if (num2 >= 0 && num2 + 1 < text.Length)
				{
					string text2 = text.Substring(num2 + 1).TrimStart(' ');
					flag3 = text2.StartsWith("类型:") || text2.StartsWith("消息:") || text2.StartsWith("堆栈:") || text2.StartsWith("内层:");
				}
			}
			bool flag4 = ((_logFilter != 'E') ? text.Contains("[操作]") : (flag2 || (flag && flag3)));
			flag = _logFilter == 'E' && flag4;
			if (flag4)
			{
				stringBuilder.AppendLine(text);
				num++;
			}
		}
		stringBuilder.Insert(0, (_logFilter == 'E') ? $"---------- 只看错误(共 {num} 行)----------\n" : $"---------- 只看用户操作(共 {num} 行)----------\n");
		if (num == 0)
		{
			stringBuilder.AppendLine((_logFilter == 'E') ? "本次运行没有记录到错误。" : "本次运行没有记录到操作。");
		}
		LogDetailView.Text = stringBuilder.ToString();
	}

	private void RefreshBatteryRow()
	{
		try
		{
			bool flag = JobHost.IsBatteryExempt();
			BatteryCard.IsVisible = true;
			_batteryRequest.IsVisible = !flag;
			BatteryStatusLabel.Text = flag
				? "已获电池优化豁免。若仍中断，请在应用详情中检查省电策略。"
				: "申请豁免可减少熄屏中断。也可在应用详情中允许后台活动。";
			BatteryStatusLabel.Text += "\n" + AppDebug.ExitSummary;
		}
		catch
		{
		}
	}

	private async void BatteryBtn_Clicked(object sender, EventArgs e)
	{
		try
		{
			await JobHost.RequestBatteryExemptionAsync();
		}
		catch
		{
		}
	}

	private async Task ScrollLogToEndAsync()
	{
		await Task.Delay(120);
		try
		{
			await LogTail.ScrollToBottomAsync(LogDetailScroll);
		}
		catch
		{
		}
	}

	private async void LogBottomBtn_Clicked(object sender, EventArgs e)
	{
		await ScrollLogToEndAsync();
	}

	private async void ShareLog_Clicked(object sender, EventArgs e)
	{
		if (_logSharing)
		{
			return;
		}
		_logSharing = true;
		Button button = sender as Button;
		string originalText = button?.Text;
		if (button != null)
		{
			button.IsEnabled = false;
			button.Text = "准备中…";
		}
		try
		{
			if (!await DisplayAlert("分享日志", "将分享完整日志，可能包含设备信息、文件名和路径。请确认内容和接收方。", "继续分享", "取消")) return;
			string logPath = AppDebug.LogPath;
			string text = $"ALHPro-日志-{AppInfo.Current.VersionString}-{DateTime.Now:yyyyMMdd-HHmmss}.log";
			string text2 = System.IO.Path.Combine(FileSystem.CacheDirectory, text);
			bool copied = await Task.Run(delegate
			{
				AppDebug.Flush();
				if (!File.Exists(logPath))
				{
					return false;
				}
				File.Copy(logPath, text2, overwrite: true);
				return true;
			});
			if (!copied)
			{
				await DisplayAlert("分享日志", "还没有日志文件。", "知道了");
				return;
			}
			AppDebug.LogAction("设置页:分享日志(" + text + ")");
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "分享日志",
				File = new ShareFile(text2)
			});
		}
		catch (Exception ex)
		{
			AppDebug.LogException("SettingsPage.ShareLog", ex);
			try
			{
				await DisplayAlert("分享失败", ex.Message.Split('\n')[0], "确定");
			}
			catch
			{
			}
		}
		finally
		{
			_logSharing = false;
			if (button != null)
			{
				button.IsEnabled = true;
				button.Text = originalText ?? "分享";
			}
		}
	}

	private void CloseLogBtn_Clicked(object sender, EventArgs e)
	{
		LogOverlay.IsVisible = false;
		_logFilter = 'A';
	}

	private void LogOverlay_Tapped(object sender, TappedEventArgs e)
	{
		LogOverlay.IsVisible = false;
	}

	private async void CopyLogBtn_Clicked(object sender, EventArgs e)
	{
		if (_logCopying)
		{
			return;
		}
		_logCopying = true;
		Button button = sender as Button;
		string originalText = button?.Text;
		if (button != null)
		{
			button.IsEnabled = false;
			button.Text = "复制中…";
		}
		try
		{
			string text = LogDetailView.Text ?? "";
			if (text.Length == 0 || !text.StartsWith("========== ALH Pro 诊断详情", StringComparison.Ordinal))
			{
				if (_logAll.StartsWith("========== ALH Pro 诊断详情", StringComparison.Ordinal))
				{
					text = _logAll;
				}
				else
				{
					text = await Task.Run(BuildDiagnosticText);
				}
			}
			if (text.Length > 0)
			{
				await Clipboard.Default.SetTextAsync(text);
				await DisplayAlert("已复制", $"诊断信息已复制到剪贴板(共 {text.Split('\n').Length} 行)。\n" + "内容包含设备信息、设置和最近的日志。发送前请检查文件名、路径等敏感信息。", "确定");
			}
			else
			{
				await DisplayAlert("提示", "当前没有可复制的日志内容。", "确定");
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogException("SettingsPage.CopyLog", ex);
			try
			{
				await DisplayAlert("复制失败", ex.Message.Split('\n')[0], "确定");
			}
			catch
			{
			}
		}
		finally
		{
			_logCopying = false;
			if (button != null)
			{
				button.IsEnabled = true;
				button.Text = originalText ?? "复制";
			}
		}
	}

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("BusyBanner")]
	[MemberNotNull("BusyBannerText")]
	[MemberNotNull("DeviceInfoLabel")]
	[MemberNotNull("BatteryCard")]
	[MemberNotNull("BatteryStatusLabel")]
	[MemberNotNull("BackendBlock")]
	[MemberNotNull("BackendPills")]
	[MemberNotNull("ThemePills")]
	[MemberNotNull("KeepRow")]
	[MemberNotNull("KeepScreenCheck")]
	[MemberNotNull("ShowLogRow")]
	[MemberNotNull("ShowLogCheck")]
	[MemberNotNull("PerfGearSlider")]
	[MemberNotNull("Gear1Label")]
	[MemberNotNull("Gear2Label")]
	[MemberNotNull("Gear3Label")]
	[MemberNotNull("PerfGearHint")]
	[MemberNotNull("CacheSizeLabel")]
	[MemberNotNull("StoreBtnRow")]
	[MemberNotNull("CleanCacheBtn")]
	[MemberNotNull("ResetBtn")]
	[MemberNotNull("LogFileLabel")]
	[MemberNotNull("LogView")]
	[MemberNotNull("VersionLabel")]
	[MemberNotNull("LicenseBtn")]
	[MemberNotNull("LogOverlay")]
	[MemberNotNull("LogPathLabel")]
	[MemberNotNull("LogDetailScroll")]
	[MemberNotNull("LogDetailView")]
	[MemberNotNull("LogFilterAllBtn")]
	[MemberNotNull("LogFilterErrBtn")]
	[MemberNotNull("LogFilterOpBtn")]
	[MemberNotNull("LogBottomBtn")]
	[MemberNotNull("ClearLogFileBtn")]
	[MemberNotNull("InfoOverlay")]
	[MemberNotNull("InfoTitleLabel")]
	[MemberNotNull("InfoScroll")]
	[MemberNotNull("InfoBodyLabel")]
	[MemberNotNull("SponsorOverlay")]
	[MemberNotNull("SponsorCard")]
	[MemberNotNull("SponsorImg")]
	private void InitializeComponent()
	{
		NameScope nameScope = new NameScope();
		NameScope.SetNameScope(this, nameScope);

		Style sectionStyle = new Style(typeof(Label));
		sectionStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 13.0 });
		sectionStyle.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
		Resources.Add("SectionTitle", sectionStyle);

		Style subStyle = new Style(typeof(Label));
		subStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 12.0 });
		subStyle.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
		Resources.Add("SubTitle", subStyle);

		Style rowStyle = new Style(typeof(Label));
		rowStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 14.0 });
		rowStyle.Setters.Add(new Setter { Property = View.VerticalOptionsProperty, Value = LayoutOptions.Center });
		rowStyle.Setters.Add(new Setter { Property = Label.LineBreakModeProperty, Value = LineBreakMode.TailTruncation });
		Resources.Add("RowLabel", rowStyle);

		Style hintStyle = new Style(typeof(Label));
		hintStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 12.0 });
		hintStyle.Setters.Add(new Setter { Property = Label.LineBreakModeProperty, Value = LineBreakMode.WordWrap });
		hintStyle.Setters.Add(new Setter { Property = Label.MaxLinesProperty, Value = 3 });
		hintStyle.Setters.Add(new Setter { Property = Label.LineHeightProperty, Value = 1.4 });
		Resources.Add("HintLabel", hintStyle);

		Style helpStyle = new Style(typeof(Button));
		helpStyle.Setters.Add(new Setter { Property = Button.TextProperty, Value = "?" });
		helpStyle.Setters.Add(new Setter { Property = Button.FontSizeProperty, Value = 13.0 });
		helpStyle.Setters.Add(new Setter { Property = Button.FontAttributesProperty, Value = FontAttributes.Bold });
		helpStyle.Setters.Add(new Setter { Property = VisualElement.WidthRequestProperty, Value = 32.0 });
		helpStyle.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = 32.0 });
		helpStyle.Setters.Add(new Setter { Property = VisualElement.MinimumWidthRequestProperty, Value = 32.0 });
		helpStyle.Setters.Add(new Setter { Property = VisualElement.MinimumHeightRequestProperty, Value = 32.0 });
		helpStyle.Setters.Add(new Setter { Property = Button.PaddingProperty, Value = new Thickness(0.0) });
		helpStyle.Setters.Add(new Setter { Property = Button.CornerRadiusProperty, Value = 16 });
		helpStyle.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 0.0 });
		helpStyle.Setters.Add(new Setter { Property = View.VerticalOptionsProperty, Value = LayoutOptions.Center });
		helpStyle.Setters.Add(new Setter { Property = View.HorizontalOptionsProperty, Value = LayoutOptions.Center });
		Resources.Add("HelpBtn", helpStyle);

		Resources.Add("ActionBtn", DV.CreateSecondaryButtonStyle());
		Resources.Add("DangerActionBtn", DV.CreateDangerButtonStyle());
		Resources.Add("ValueBtn", DV.CreateSecondaryButtonStyle());
		Resources.Add("ToggleBtn", DV.CreateGhostButtonStyle());

		// ---- 统一辅助工厂（全部走 DynamicResource 双主题响应） ----
		Label MakeRowLabel(string text)
		{
			Label l = new Label { Text = text, Style = rowStyle };
			DV.BindText(l, "TextPrimary");
			return l;
		}

		Label MakeHintLabel(string text)
		{
			Label l = new Label { Text = text, Style = hintStyle };
			DV.BindText(l, "TextTertiary");
			return l;
		}

		static Border SurfaceCard()
		{
			Border card = new Border
			{
				Padding = new Thickness(CardPadding, DV.Space16),
				Margin = new Thickness(0.0)
			};
			DV.BindCardTheme(card, CardRadius);
			return card;
		}

		VerticalStackLayout CardBody(Border card, string title)
		{
			VerticalStackLayout body = new VerticalStackLayout { Spacing = 0.0 };
			card.Content = body;
			return body;
		}

		static Label SectionHeader(string text) => DV.CreateSectionHeader(text);

		static BoxView Divider()
		{
			BoxView line = DV.MakeHairline();
			line.Margin = new Thickness(0.0);
			return line;
		}

		static Grid SettingRow(View label, View control)
		{
			Grid row = new Grid
			{
				ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)),
				ColumnSpacing = 8.0,
				Padding = new Thickness(0.0),
				MinimumHeightRequest = RowMinHeight
			};
			row.Children.Add(label);
			Grid.SetColumn(control, 1);
			row.Children.Add(control);
			return row;
		}

		static VerticalStackLayout Block(View main, Label hint)
		{
			VerticalStackLayout block = new VerticalStackLayout { Spacing = 0.0 };
			block.Children.Add(main);
			if (hint != null)
			{
				hint.Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
				block.Children.Add(hint);
			}
			return block;
		}

		static Border OverlayPanel()
		{
			Border panel = new Border
			{
				Padding = new Thickness(20.0, 18.0),
				Margin = new Thickness(2.0),
				VerticalOptions = LayoutOptions.Fill
			};
			DV.BindCardTheme(panel, DV.RadiusSheet);
			return panel;
		}

		Button HelpBtn(string key)
		{
			Button btn = new Button { Style = (Style)Resources["HelpBtn"], StyleId = "ALHCircleHelpBtn", CommandParameter = key };
			DV.BindBg(btn, "Surface2");
			btn.SetValue(DV.TextThemeKeyProperty, "TextTertiary");
			btn.TextColor = DV.CurTextTertiary;
			btn.SetValue(SemanticProperties.DescriptionProperty, key switch
			{
				"ai" => "推理后端/GPU 加速说明",
				"keep" => "处理期间保持亮屏说明",
				"speed" => "性能调整说明",
				_ => "说明",
			});
			btn.SetValue(SemanticProperties.HintProperty, "打开这条设置的详细说明");
			btn.Clicked += HelpBtn_Clicked;
			DV.AttachPressFeedback(btn);
			return btn;
		}

		Button ActionBtn(string text)
		{
			Button btn = new Button { Text = text };
			DV.ApplySecondaryButton(btn);
			return btn;
		}

		Button DangerBtn(string text)
		{
			Button btn = new Button { Text = text };
			DV.ApplyDangerButton(btn);
			return btn;
		}

		Button PrimaryBtn(string text)
		{
			Button btn = new Button { Text = text };
			DV.ApplyPrimaryButton(btn);
			return btn;
		}

		Button FilterBtn(string text)
		{
			Button btn = new Button
			{
				Text = text,
				FontSize = DV.FontCaption,
				MinimumHeightRequest = 44.0,
				Padding = new Thickness(4.0, 6.0),
				CornerRadius = (int)DV.RadiusSmall,
				BorderWidth = 1.0
			};
			btn.SetDynamicResource(VisualElement.BackgroundColorProperty, "Surface2");
			btn.SetDynamicResource(Button.BorderColorProperty, "HairlineSoft");
			btn.SetDynamicResource(Button.TextColorProperty, "TextSecondary");
			DV.AttachPressFeedback(btn);
			return btn;
		}

		// ---- 页面骨架 ----
		Title = "设置";
		DV.BindBg(this, "AppBg");
		Shell.SetNavBarIsVisible(this, false);

		Grid root = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)),
			RowSpacing = 8.0
		};
		DV.BindBg(root, "AppBg");

		// ---- 顶栏：固定 AP + ALH Pro，与前 3 页 0px 跳动 ----
		VerticalStackLayout header = new VerticalStackLayout
		{
			Padding = new Thickness(PageMargin, 12.0, PageMargin, 0.0)
		};

		HorizontalStackLayout brandRow = new HorizontalStackLayout();
		Image brandIcon = new Image();
		Label brandLabel = new Label();
		brandRow.Children.Add(brandIcon);
		brandRow.Children.Add(brandLabel);
		BrandHeader.Configure(brandRow, brandIcon, brandLabel, this);
		header.Children.Add(brandRow);

		// ---- 滚动内容（贯通到底部液态玻璃悬空条后方，底部留足防遮挡） ----
		ScrollView scroll = new ScrollView { VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		_mainScroll = scroll;
		VerticalStackLayout content = new VerticalStackLayout
		{
			Spacing = CardSpacing,
			Padding = new Thickness(PageMargin, 4.0, PageMargin, DV.FloatingBarBottomPadding)
		};

		BusyBanner = new Border
		{
			IsVisible = false,
			Padding = new Thickness(PageMargin, 12.0),
			Margin = new Thickness(0.0)
		};
		DV.BindSubBlockTheme(BusyBanner, DV.RadiusMedium);
		BusyBannerText = new Label
		{
			Text = "",
			FontSize = DV.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		BusyBannerText.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
		BusyBanner.Content = BusyBannerText;
		content.Children.Add(BusyBanner);

		// ===== 外观 =====
		content.Children.Add(SectionHeader("外观"));
		Border themeCard = SurfaceCard();
		VerticalStackLayout themeBody = CardBody(themeCard, "外观");
		content.Children.Add(themeCard);

		Label themeTitle = MakeRowLabel("主题");
		themeTitle.FontSize = DV.FontLabel;
		themeTitle.FontAttributes = FontAttributes.Bold;
		DV.BindText(themeTitle, "TextSecondary");

		ThemePills = new PillGroup
		{
			HorizontalOptions = LayoutOptions.Fill,
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
		};
		ThemePills.SetOptions(new string[3] { "跟随系统", "浅色", "深色" });
		ThemePills.SelectionChanged += ThemePills_SelectionChanged;
		themeBody.Children.Add(themeTitle);
		themeBody.Children.Add(ThemePills);

		// ===== 性能与加速 =====
		content.Children.Add(SectionHeader("性能与加速"));
		Border perfCard = SurfaceCard();
		VerticalStackLayout perfBody = CardBody(perfCard, "性能与加速");
		content.Children.Add(perfCard);

		BackendBlock = new VerticalStackLayout { Spacing = 6.0 };
		Grid backendHeader = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 6.0, 0.0, 0.0),
			MinimumHeightRequest = RowMinHeight
		};
		backendHeader.Children.Add(MakeRowLabel("推理后端"));
		Button backendHelp = HelpBtn("ai");
		Grid.SetColumn(backendHelp, 1);
		backendHeader.Children.Add(backendHelp);
		BackendBlock.Children.Add(backendHeader);

		BackendPills = new PillGroup
		{
			HorizontalOptions = LayoutOptions.Fill,
			Margin = new Thickness(0.0, 0.0, 0.0, 12.0)
		};
		BackendPills.SetOptions(new string[3] { "自动", "GPU", "CPU" });
		BackendPills.SelectionChanged += BackendPills_SelectionChanged;
		BackendBlock.Children.Add(BackendPills);
		perfBody.Children.Add(BackendBlock);
		perfBody.Children.Add(Divider());

		KeepScreenCheck = new Switch
		{
			IsToggled = true,
			HeightRequest = RowMinHeight,
			MinimumHeightRequest = RowMinHeight,
			WidthRequest = 56.0,
			MinimumWidthRequest = 56.0,
			HorizontalOptions = LayoutOptions.End,
			VerticalOptions = LayoutOptions.Center
		};
		KeepScreenCheck.SetValue(SemanticProperties.DescriptionProperty, "处理期间保持亮屏");
		KeepScreenCheck.SetValue(SemanticProperties.HintProperty, "左右滑动或点按切换开关");
		KeepScreenCheck.Toggled += KeepScreenCheck_Toggled;
		KeepRow = SettingRow(MakeRowLabel("处理期间保持亮屏"), KeepScreenCheck);
		Button keepHelp = HelpBtn("keep");
		Grid.SetColumn(keepHelp, 2);
		KeepRow.Children.Add(keepHelp);
		perfBody.Children.Add(KeepRow);
		perfBody.Children.Add(Divider());

		Grid perfGearRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 12.0, 0.0, 0.0),
			MinimumHeightRequest = RowMinHeight
		};
		perfGearRow.Children.Add(MakeRowLabel("性能调整"));
		Button speedHelp = HelpBtn("speed");
		Grid.SetColumn(speedHelp, 1);
		perfGearRow.Children.Add(speedHelp);

		PerfGearSlider = new Slider
		{
			Minimum = 1.0,
			Maximum = 3.0,
			Value = 2.0,
			Margin = new Thickness(0.0),
			HeightRequest = 32.0
		};
		PerfGearSlider.SetDynamicResource(Slider.MinimumTrackColorProperty, "Primary");
		PerfGearSlider.SetDynamicResource(Slider.MaximumTrackColorProperty, "Surface3");
		PerfGearSlider.SetDynamicResource(Slider.ThumbColorProperty, "Primary");
		PerfGearSlider.ValueChanged += PerfGearSlider_Changed;
		PerfGearSlider.DragCompleted += PerfGearSlider_DragCompleted;

		Grid gearRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			Margin = new Thickness(6.0, 0.0, 6.0, 0.0)
		};
		Gear1Label = new Label { Text = "保守", FontSize = DV.FontCaption, HorizontalTextAlignment = TextAlignment.Start };
		Gear2Label = new Label { Text = "均衡", FontSize = DV.FontCaption, HorizontalTextAlignment = TextAlignment.Center };
		Gear3Label = new Label { Text = "全速", FontSize = DV.FontCaption, HorizontalTextAlignment = TextAlignment.End };
		gearRow.Children.Add(Gear1Label);
		Grid.SetColumn(Gear2Label, 1);
		gearRow.Children.Add(Gear2Label);
		Grid.SetColumn(Gear3Label, 2);
		gearRow.Children.Add(Gear3Label);

		PerfGearHint = MakeHintLabel("");
		PerfGearHint.IsVisible = false;

		VerticalStackLayout perfGearBlock = new VerticalStackLayout { Spacing = 4.0 };
		perfGearBlock.Children.Add(perfGearRow);
		perfGearBlock.Children.Add(PerfGearSlider);
		perfGearBlock.Children.Add(gearRow);
		perfBody.Children.Add(perfGearBlock);

		BatteryStatusLabel = new Label
		{
			Text = "",
			FontSize = DV.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		DV.BindText(BatteryStatusLabel, "TextSecondary");

		Button batteryBtn = _batteryRequest = ActionBtn("不再限制后台");
		batteryBtn.FontSize = DV.FontLabel;
		batteryBtn.Clicked += BatteryBtn_Clicked;

		VerticalStackLayout batteryBody = new VerticalStackLayout { Spacing = 6.0 };
		Label batteryHead = new Label
		{
			Text = "后台运行",
			FontSize = DV.FontLabel,
			FontAttributes = FontAttributes.Bold
		};
		DV.BindText(batteryHead, "Warning");
		batteryBody.Children.Add(batteryHead);
		batteryBody.Children.Add(BatteryStatusLabel);

		Button details = ActionBtn("应用详情");
		details.FontSize = DV.FontLabel;
		details.Clicked += async (_, _) =>
		{
			try
			{
				var context = Android.App.Application.Context;
				using var intent = new Android.Content.Intent(Android.Provider.Settings.ActionApplicationDetailsSettings,
					Android.Net.Uri.Parse("package:" + context.PackageName));
				context.StartActivity(intent.AddFlags(Android.Content.ActivityFlags.NewTask));
			}
			catch
			{
				await DisplayAlert("应用详情", "请在系统设置中打开 ALH Pro 的应用详情，检查电池或省电策略。", "确定");
			}
		};
		var actions = new Grid
		{
			ColumnSpacing = DV.Space8,
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star))
		};
		Grid.SetColumn(details, 1);
		actions.Children.Add(batteryBtn);
		actions.Children.Add(details);
		batteryBody.Children.Add(actions);

		BatteryCard = new Border
		{
			IsVisible = false,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(PageMargin, 12.0),
			Margin = new Thickness(0.0, 12.0, 0.0, 0.0),
			Content = batteryBody
		};
		DV.BindBg(BatteryCard, "WarningSoft");
		perfBody.Children.Add(BatteryCard);

		// ===== 存储与日志 =====
		content.Children.Add(SectionHeader("日志与存储"));
		Border storeCard = SurfaceCard();
		VerticalStackLayout storeBody = CardBody(storeCard, "存储与日志");
		content.Children.Add(storeCard);

		Label logSubTitle = new Label
		{
			Text = "运行日志",
			Style = subStyle,
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
		};
		DV.BindText(logSubTitle, "TextTertiary");
		storeBody.Children.Add(logSubTitle);

		LogView = new Label
		{
			Text = "暂无日志",
			FontSize = 11.5,
			FontFamily = "monospace",
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.35,
			MaxLines = 4
		};
		DV.BindText(LogView, "TextTertiary");
		Border logPreview = new Border
		{
			Padding = new Thickness(12.0, 10.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 12.0),
			Content = LogView
		};
		DV.BindSubBlockTheme(logPreview, DV.RadiusMedium);
		storeBody.Children.Add(logPreview);

		Grid logActions = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 0.0, 0.0, 8.0)
		};
		Button refreshLogBtn = ActionBtn("刷新");
		refreshLogBtn.Clicked += RefreshLogBtn_Clicked;
		logActions.Children.Add(refreshLogBtn);
		Button shareLogBtn = ActionBtn("分享");
		shareLogBtn.Clicked += ShareLog_Clicked;
		Grid.SetColumn(shareLogBtn, 1);
		logActions.Children.Add(shareLogBtn);
		Button logDetailBtn = ActionBtn("详情");
		logDetailBtn.Clicked += LogDetailBtn_Clicked;
		Grid.SetColumn(logDetailBtn, 2);
		logActions.Children.Add(logDetailBtn);
		storeBody.Children.Add(logActions);

		LogFileLabel = MakeHintLabel("");
		LogFileLabel.Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
		storeBody.Children.Add(LogFileLabel);

		storeBody.Children.Add(Divider());

		ShowLogCheck = new Switch
		{
			IsToggled = true,
			HeightRequest = RowMinHeight,
			MinimumHeightRequest = RowMinHeight,
			WidthRequest = 56.0,
			MinimumWidthRequest = 56.0,
			HorizontalOptions = LayoutOptions.End,
			VerticalOptions = LayoutOptions.Center
		};
		ShowLogCheck.SetValue(SemanticProperties.DescriptionProperty, "显示运行日志");
		ShowLogCheck.SetValue(SemanticProperties.HintProperty, "左右滑动或点按切换开关");
		ShowLogCheck.Toggled += ShowLogCheck_Toggled;
		ShowLogRow = SettingRow(MakeRowLabel("显示运行日志"), ShowLogCheck);
		storeBody.Children.Add(ShowLogRow);

		storeBody.Children.Add(Divider());

		Grid cacheRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0),
			MinimumHeightRequest = RowMinHeight
		};
		cacheRow.Children.Add(MakeRowLabel("缓存占用"));
		CacheSizeLabel = new Label
		{
			Text = "—",
			FontSize = DV.FontBody,
			VerticalOptions = LayoutOptions.Center
		};
		DV.BindText(CacheSizeLabel, "TextTertiary");
		Grid.SetColumn(CacheSizeLabel, 1);
		cacheRow.Children.Add(CacheSizeLabel);
		storeBody.Children.Add(cacheRow);

		StoreBtnRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 12.0, 0.0, 0.0)
		};
		CleanCacheBtn = DangerBtn("清理缓存");
		CleanCacheBtn.Clicked += CleanBtn_Clicked;
		StoreBtnRow.Children.Add(CleanCacheBtn);
		ResetBtn = DangerBtn("恢复默认设置");
		ResetBtn.Clicked += ResetBtn_Clicked;
		Grid.SetColumn(ResetBtn, 1);
		StoreBtnRow.Children.Add(ResetBtn);
		storeBody.Children.Add(StoreBtnRow);

		// ===== 赞赏支持（展示无损赞赏码 + 保存/爱发电入口） =====
		content.Children.Add(SectionHeader("赞赏支持"));
		Border sponsorTopCard = SurfaceCard();
		VerticalStackLayout sponsorTopBody = CardBody(sponsorTopCard, "赞赏支持");
		content.Children.Add(sponsorTopCard);

		Label sponsorDesc = new Label
		{
			Text = "免费无广告 · 欢迎自愿支持",
			FontSize = DV.FontCaption,
			HorizontalTextAlignment = TextAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 0.0, 4.0)
		};
		DV.BindText(sponsorDesc, "TextSecondary");
		sponsorTopBody.Children.Add(sponsorDesc);

		SponsorInlineImg = new Image
		{
			Source = SponsorImageAvailable ? ImageSource.FromFile("zanshang.jpg") : null,
			WidthRequest = 160.0,
			HeightRequest = 160.0,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			InputTransparent = true
		};
		SponsorInlineCard = new Border
		{
			BackgroundColor = Colors.White,
			StrokeThickness = 1.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14.0) },
			Padding = new Thickness(8.0),
			HorizontalOptions = LayoutOptions.Center,
			Margin = new Thickness(0.0, 12.0, 0.0, 8.0),
			IsVisible = SponsorImageAvailable,
			Content = SponsorInlineImg
		};
		SponsorInlineCard.SetDynamicResource(Border.StrokeProperty, "CardStrokeBrush");
		SponsorInlineCard.SetValue(SemanticProperties.DescriptionProperty, "官方赞赏码");
		SponsorInlineCard.SetValue(SemanticProperties.HintProperty, "点按可放大查看赞赏码与自愿支持声明");
		TapGestureRecognizer sponsorInlineTap = new TapGestureRecognizer();
		sponsorInlineTap.Tapped += SponsorBtn_Clicked;
		SponsorInlineCard.GestureRecognizers.Add(sponsorInlineTap);
		sponsorTopBody.Children.Add(SponsorInlineCard);

		if (!SponsorImageAvailable)
		{
			Label sponsorSub = new Label
			{
				Text = "赞赏码未随包提供",
				FontSize = DV.FontCaption,
				HorizontalTextAlignment = TextAlignment.Center,
				Margin = new Thickness(0.0, 0.0, 0.0, 4.0)
			};
			DV.BindText(sponsorSub, "TextTertiary");
			sponsorTopBody.Children.Add(sponsorSub);
		}

		Grid sponsorTopActions = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 12.0, 0.0, 0.0)
		};
		Button topSaveSponsorBtn = ActionBtn("保存赞赏码");
		topSaveSponsorBtn.Clicked += SponsorSave_Clicked;
		sponsorTopActions.Children.Add(topSaveSponsorBtn);
		Button topIfdianBtn = PrimaryBtn("爱发电主页");
		topIfdianBtn.HeightRequest = DV.HeightButtonSm;
		topIfdianBtn.FontSize = DV.FontButtonSm;
		topIfdianBtn.Clicked += SponsorIfdian_Clicked;
		Grid.SetColumn(topIfdianBtn, 1);
		sponsorTopActions.Children.Add(topIfdianBtn);
		sponsorTopBody.Children.Add(sponsorTopActions);

		// ===== 关于与说明 =====
		content.Children.Add(SectionHeader("关于与说明"));
		Border aboutCard = SurfaceCard();
		VerticalStackLayout aboutBody = CardBody(aboutCard, "关于与说明");
		content.Children.Add(aboutCard);

		DeviceInfoLabel = new Label
		{
			Text = "读取中…",
			FontSize = DV.FontCaption,
			MaxLines = 1,
			LineBreakMode = LineBreakMode.TailTruncation,
			VerticalOptions = LayoutOptions.Center
		};
		DV.BindText(DeviceInfoLabel, "TextTertiary");

		Grid deviceRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 6.0,
			Padding = new Thickness(0.0),
			MinimumHeightRequest = RowMinHeight
		};
		deviceRow.Children.Add(DeviceInfoLabel);
		Label deviceMore = new Label
		{
			Text = "详情 ›",
			FontSize = DV.FontCaption,
			VerticalOptions = LayoutOptions.Center
		};
		DV.BindText(deviceMore, "TextTertiary");
		Grid.SetColumn(deviceMore, 1);
		deviceRow.Children.Add(deviceMore);
		deviceRow.SetValue(SemanticProperties.DescriptionProperty, "设备简况");
		deviceRow.SetValue(SemanticProperties.HintProperty, "查看芯片、内存与性能档详情");
		TapGestureRecognizer deviceTap = new TapGestureRecognizer();
		deviceTap.Tapped += DeviceInfo_Tapped;
		deviceRow.GestureRecognizers.Add(deviceTap);
		aboutBody.Children.Add(deviceRow);
		aboutBody.Children.Add(Divider());

		Grid versionRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0),
			MinimumHeightRequest = RowMinHeight
		};
		versionRow.Children.Add(MakeRowLabel("版本"));
		VersionLabel = new Label
		{
			Text = "v1.0",
			FontSize = DV.FontBody,
			FontAttributes = FontAttributes.Bold,
			VerticalOptions = LayoutOptions.Center
		};
		DV.BindText(VersionLabel, "Primary");
		Grid.SetColumn(VersionLabel, 1);
		versionRow.Children.Add(VersionLabel);
		aboutBody.Children.Add(versionRow);

		Grid linksRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(0.0, 8.0, 0.0, 0.0)
		};
		Button websiteBtn = ActionBtn("官网");
		websiteBtn.Padding = new Thickness(6.0, 0.0);
		websiteBtn.Clicked += WebsiteBtn_Clicked;
		linksRow.Children.Add(websiteBtn);
		Button githubBtn = ActionBtn("GitHub");
		githubBtn.Padding = new Thickness(6.0, 0.0);
		githubBtn.Clicked += GitHubBtn_Clicked;
		Grid.SetColumn(githubBtn, 1);
		linksRow.Children.Add(githubBtn);
		LicenseBtn = ActionBtn("开源许可");
		LicenseBtn.Padding = new Thickness(6.0, 0.0);
		LicenseBtn.Clicked += LicenseBtn_Clicked;
		Grid.SetColumn(LicenseBtn, 2);
		linksRow.Children.Add(LicenseBtn);
		aboutBody.Children.Add(linksRow);

		Button community = ActionBtn("免费版 QQ 群　" + DisclaimerPage.OfficialGroup);
		community.Margin = new Thickness(0, 8, 0, 0);
		community.Clicked += async (_, _) =>
		{
			try
			{
				await Clipboard.Default.SetTextAsync(DisclaimerPage.OfficialGroup);
				await DisplayAlert("群号已复制", "请在 QQ 中搜索群号 " + DisclaimerPage.OfficialGroup + "。", "知道了");
			}
			catch { await DisplayAlert("免费版 QQ 群", DisclaimerPage.OfficialGroup, "关闭"); }
		};
		aboutBody.Children.Add(community);

		Button agreement = ActionBtn("使用协议与免责声明");
		agreement.Margin = new Thickness(0, 8, 0, 0);
		agreement.Clicked += (_, _) => ShowInfo("使用协议与免责声明", DisclaimerPage.AgreementText);
		aboutBody.Children.Add(agreement);

		scroll.Content = content;
		Grid.SetRow(scroll, 1);
		root.Children.Add(scroll);
		root.Children.Add(header);
		BrandHeader.FloatOver(root, header, scroll, content);

		// ===== 日志详情弹层 =====
		LogOverlay = new Grid
		{
			IsVisible = false,
			Padding = new Thickness(PageMargin, 28.0, PageMargin, 96.0)
		};
		DV.BindBg(LogOverlay, "OverlayMask");
		Grid.SetRowSpan(LogOverlay, 2);
		TapGestureRecognizer logOverlayTap = new TapGestureRecognizer();
		logOverlayTap.Tapped += LogOverlay_Tapped;
		LogOverlay.GestureRecognizers.Add(logOverlayTap);

		Border logPanel = _logPanel = OverlayPanel();
		Grid logGrid = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Star),
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto)),
			RowSpacing = 10.0
		};
		Label logTitle = new Label
		{
			Text = "日志详情",
			FontSize = DV.FontTitle,
			FontAttributes = FontAttributes.Bold
		};
		logTitle.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
		logGrid.Children.Add(logTitle);

		LogPathLabel = new Label
		{
			Text = "",
			FontSize = 11.5,
			LineBreakMode = LineBreakMode.WordWrap
		};
		LogPathLabel.SetDynamicResource(Label.TextColorProperty, "TextTertiary");
		Grid.SetRow(LogPathLabel, 1);
		logGrid.Children.Add(LogPathLabel);

		LogDetailView = new Label
		{
			Text = "",
			FontSize = 11.0,
			FontFamily = "monospace",
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		LogDetailView.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
		LogDetailScroll = new ScrollView { MinimumHeightRequest = 96.0, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		LogDetailScroll.Content = LogDetailView;
		Border logDetailPanel = new Border
		{
			Padding = new Thickness(12.0, 10.0),
			Content = LogDetailScroll
		};
		DV.BindSubBlockTheme(logDetailPanel, DV.RadiusMedium);
		Grid.SetRow(logDetailPanel, 2);
		logGrid.Children.Add(logDetailPanel);

		Grid filterRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(
				new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 6.0
		};
		LogFilterAllBtn = FilterBtn("全部");
		LogFilterAllBtn.Clicked += LogFilterBtn_Clicked;
		filterRow.Children.Add(LogFilterAllBtn);
		LogFilterErrBtn = FilterBtn("错误");
		LogFilterErrBtn.Clicked += LogFilterBtn_Clicked;
		Grid.SetColumn(LogFilterErrBtn, 1);
		filterRow.Children.Add(LogFilterErrBtn);
		LogFilterOpBtn = FilterBtn("操作");
		LogFilterOpBtn.Clicked += LogFilterBtn_Clicked;
		Grid.SetColumn(LogFilterOpBtn, 2);
		filterRow.Children.Add(LogFilterOpBtn);
		LogBottomBtn = FilterBtn("置底");
		LogBottomBtn.Clicked += LogBottomBtn_Clicked;
		Grid.SetColumn(LogBottomBtn, 3);
		filterRow.Children.Add(LogBottomBtn);
		Grid.SetRow(filterRow, 3);
		logGrid.Children.Add(filterRow);

		Grid logFooter = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0
		};
		Button copyLogBtn = PrimaryBtn("复制");
		copyLogBtn.HeightRequest = DV.HeightButtonSm;
		copyLogBtn.FontSize = DV.FontButtonSm;
		copyLogBtn.Clicked += CopyLogBtn_Clicked;
		logFooter.Children.Add(copyLogBtn);
		Button shareLogFooterBtn = ActionBtn("分享");
		shareLogFooterBtn.Clicked += ShareLog_Clicked;
		Grid.SetColumn(shareLogFooterBtn, 1);
		logFooter.Children.Add(shareLogFooterBtn);
		Button closeLogBtn = ActionBtn("关闭");
		closeLogBtn.Clicked += CloseLogBtn_Clicked;
		Grid.SetColumn(closeLogBtn, 2);
		logFooter.Children.Add(closeLogBtn);
		Grid.SetRow(logFooter, 4);
		logGrid.Children.Add(logFooter);

		ClearLogFileBtn = DangerBtn("清理日志");
		ClearLogFileBtn.Clicked += ClearLogFileBtn_Clicked;
		ClearLogFileBtn.HeightRequest = 42.0;
		Grid.SetRow(ClearLogFileBtn, 5);
		logGrid.Children.Add(ClearLogFileBtn);

		logPanel.Content = logGrid;
		LogOverlay.Children.Add(logPanel);
		root.Children.Add(LogOverlay);

		// ===== 说明 / 开源许可弹层 =====
		InfoOverlay = new Grid
		{
			IsVisible = false,
			Padding = new Thickness(PageMargin, 28.0, PageMargin, 96.0)
		};
		DV.BindBg(InfoOverlay, "OverlayMask");
		Grid.SetRowSpan(InfoOverlay, 2);
		TapGestureRecognizer infoOverlayTap = new TapGestureRecognizer();
		infoOverlayTap.Tapped += InfoOverlay_Tapped;
		InfoOverlay.GestureRecognizers.Add(infoOverlayTap);

		Border infoPanel = _infoPanel = OverlayPanel();
		Grid infoGrid = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Star),
				new RowDefinition(GridLength.Auto)),
			RowSpacing = 12.0
		};
		InfoTitleLabel = new Label
		{
			Text = "",
			FontSize = DV.FontTitle,
			FontAttributes = FontAttributes.Bold,
			LineBreakMode = LineBreakMode.WordWrap
		};
		DV.BindText(InfoTitleLabel, "TextPrimary");
		infoGrid.Children.Add(InfoTitleLabel);

		InfoBodyLabel = new Label
		{
			Text = "",
			FontSize = DV.FontBody,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		};
		DV.BindText(InfoBodyLabel, "TextSecondary");
		InfoScroll = new ScrollView { MinimumHeightRequest = 120.0, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		InfoScroll.Content = InfoBodyLabel;
		Border infoBodyPanel = new Border
		{
			Padding = new Thickness(14.0, 12.0),
			Content = InfoScroll
		};
		DV.BindSubBlockTheme(infoBodyPanel, DV.RadiusMedium);
		Grid.SetRow(infoBodyPanel, 1);
		infoGrid.Children.Add(infoBodyPanel);

		Button infoCloseBtn = ActionBtn("关闭");
		infoCloseBtn.Clicked += InfoClose_Clicked;
		Grid.SetRow(infoCloseBtn, 2);
		infoGrid.Children.Add(infoCloseBtn);

		infoPanel.Content = infoGrid;
		InfoOverlay.Children.Add(infoPanel);
		root.Children.Add(InfoOverlay);

		// ===== 赞赏弹层 =====
		SponsorOverlay = new Grid
		{
			IsVisible = false,
			Padding = new Thickness(PageMargin, 28.0, PageMargin, 96.0)
		};
		DV.BindBg(SponsorOverlay, "OverlayMask");
		Grid.SetRowSpan(SponsorOverlay, 2);
		TapGestureRecognizer sponsorOverlayTap = new TapGestureRecognizer();
		sponsorOverlayTap.Tapped += SponsorOverlay_Tapped;
		SponsorOverlay.GestureRecognizers.Add(sponsorOverlayTap);

		SponsorCard = OverlayPanel();
		Grid sponsorGrid = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)),
			RowSpacing = 12.0
		};

		SponsorImg = new Image
		{
			Source = SponsorImageAvailable ? ImageSource.FromFile("zanshang.jpg") : null,
			WidthRequest = 210.0,
			HeightRequest = 210.0,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center
		};
		Border sponsorImageCard = new Border
		{
			BackgroundColor = Colors.White,
			StrokeThickness = 1.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(8.0),
			HorizontalOptions = LayoutOptions.Center,
			IsVisible = SponsorImageAvailable,
			Content = SponsorImg
		};
		sponsorImageCard.SetDynamicResource(Border.StrokeProperty, "CardStrokeBrush");

		VerticalStackLayout sponsorBody = new VerticalStackLayout { Spacing = 10.0 };
		Label spTitle = new Label
		{
			Text = "感谢使用 ALH Pro",
			FontSize = 18.0,
			FontAttributes = FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.Center
		};
		spTitle.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
		sponsorBody.Children.Add(spTitle);

		Label spMsg = new Label
		{
			Text = "本软件免费使用，图片和视频在本机处理。\n若它对你有帮助,欢迎自愿打赏 —— 你的支持将用于软件的后续更新与维护,也能让作者更持续地投入这个项目。",
			FontSize = DV.FontCaption,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		};
		spMsg.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
		sponsorBody.Children.Add(spMsg);
		sponsorBody.Children.Add(sponsorImageCard);

		Label spSub = new Label
		{
			Text = SponsorImageAvailable ? "赞赏码 · 完全自愿,与功能无关" : "赞赏码图片未随包提供 · 可通过「爱发电主页」自愿支持作者",
			FontSize = DV.FontCaption,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap
		};
		spSub.SetDynamicResource(Label.TextColorProperty, "TextTertiary");
		sponsorBody.Children.Add(spSub);
		sponsorBody.Children.Add(Divider());

		Label spDeclHead = new Label
		{
			Text = "声明",
			FontSize = DV.FontCaption,
			FontAttributes = FontAttributes.Bold
		};
		spDeclHead.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
		sponsorBody.Children.Add(spDeclHead);

		Label spDeclBody = new Label
		{
			Text = "· 打赏为自愿赠与,不构成任何商品或服务的交易;不会解锁、提升或延长任何功能,未赞助的用户享有完全相同的功能与更新。\n· 打赏不构成对更新时限、功能范围或专属支持的承诺;完成后不支持退款或撤销,不提供发票及其他对价凭证。",
			FontSize = DV.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		};
		spDeclBody.SetDynamicResource(Label.TextColorProperty, "TextTertiary");
		sponsorBody.Children.Add(spDeclBody);

		ScrollView sponsorScroll = new ScrollView { MinimumHeightRequest = 120.0, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		sponsorScroll.Content = sponsorBody;
		sponsorGrid.Children.Add(sponsorScroll);

		Grid sponsorFooter = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)),
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			RowSpacing = 8.0,
			ColumnSpacing = 8.0
		};
		Button ifdianBtn = PrimaryBtn("爱发电主页");
		ifdianBtn.HeightRequest = DV.HeightButtonSm;
		ifdianBtn.FontSize = DV.FontButtonSm;
		ifdianBtn.Clicked += SponsorIfdian_Clicked;
		Grid.SetColumnSpan(ifdianBtn, 2);
		sponsorFooter.Children.Add(ifdianBtn);
		Button saveSponsorBtn = ActionBtn("保存赞赏码");
		saveSponsorBtn.Clicked += SponsorSave_Clicked;
		Grid.SetRow(saveSponsorBtn, 1);
		sponsorFooter.Children.Add(saveSponsorBtn);
		Button closeSponsorBtn = ActionBtn("关闭");
		closeSponsorBtn.Clicked += SponsorClose_Clicked;
		Grid.SetRow(closeSponsorBtn, 1);
		Grid.SetColumn(closeSponsorBtn, 1);
		sponsorFooter.Children.Add(closeSponsorBtn);
		Grid.SetRow(sponsorFooter, 1);
		sponsorGrid.Children.Add(sponsorFooter);

		SponsorCard.Content = sponsorGrid;
		SponsorOverlay.Children.Add(SponsorCard);
		root.Children.Add(SponsorOverlay);

		Content = root;

		void Name(string name, Element element)
		{
			((INameScope)nameScope).RegisterName(name, element);
			if (element.StyleId == null)
			{
				element.StyleId = name;
			}
		}

		Name("BusyBanner", BusyBanner);
		Name("BusyBannerText", BusyBannerText);
		Name("DeviceInfoLabel", DeviceInfoLabel);
		Name("BatteryCard", BatteryCard);
		Name("BatteryStatusLabel", BatteryStatusLabel);
		Name("BackendBlock", BackendBlock);
		Name("BackendPills", BackendPills);
		Name("ThemePills", ThemePills);
		Name("KeepRow", KeepRow);
		Name("KeepScreenCheck", KeepScreenCheck);
		Name("ShowLogRow", ShowLogRow);
		Name("ShowLogCheck", ShowLogCheck);
		Name("PerfGearSlider", PerfGearSlider);
		Name("Gear1Label", Gear1Label);
		Name("Gear2Label", Gear2Label);
		Name("Gear3Label", Gear3Label);
		Name("PerfGearHint", PerfGearHint);
		Name("CacheSizeLabel", CacheSizeLabel);
		Name("StoreBtnRow", StoreBtnRow);
		Name("CleanCacheBtn", CleanCacheBtn);
		Name("ResetBtn", ResetBtn);
		Name("LogFileLabel", LogFileLabel);
		Name("LogView", LogView);
		Name("VersionLabel", VersionLabel);
		Name("LicenseBtn", LicenseBtn);
		Name("LogOverlay", LogOverlay);
		Name("LogPathLabel", LogPathLabel);
		Name("LogDetailScroll", LogDetailScroll);
		Name("LogDetailView", LogDetailView);
		Name("LogFilterAllBtn", LogFilterAllBtn);
		Name("LogFilterErrBtn", LogFilterErrBtn);
		Name("LogFilterOpBtn", LogFilterOpBtn);
		Name("LogBottomBtn", LogBottomBtn);
		Name("ClearLogFileBtn", ClearLogFileBtn);
		Name("InfoOverlay", InfoOverlay);
		Name("InfoTitleLabel", InfoTitleLabel);
		Name("InfoScroll", InfoScroll);
		Name("InfoBodyLabel", InfoBodyLabel);
		Name("SponsorOverlay", SponsorOverlay);
		Name("SponsorCard", SponsorCard);
		Name("SponsorImg", SponsorImg);
	}
}
