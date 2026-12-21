using System;
using System.CodeDom.Compiler;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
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
using Microsoft.Maui.Controls.Xaml.Internals;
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

	private bool _winResumedHooked;

	private int _busyUiPending;

	private bool _logDetailLoading;

	private bool _logCopying;

	private bool _logSharing;

	private bool _cleaning;

	private int _cacheLabelSeq;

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

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid GpuRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private CheckBox GpuAccelCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid KeepRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private CheckBox KeepScreenCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid ShowLogRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private CheckBox ShowLogCheck;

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

	/// <summary>
	/// 官方赞赏码原图位于 Resources/Images/zanshang.jpg（同时作为 AndroidAsset 映射到 assets/zanshang.jpg 供保存相册）。
	/// 若未来某些派生构建未包含该图，将此开关置为 false 即可自动隐藏图片卡片并回退到「爱发电主页」。
	/// </summary>
	private const bool SponsorImageAvailable = true;

	private (VisualElement Row, VisualElement Ctl)[] LockRows => new(VisualElement, VisualElement)[5]
	{
		(GpuRow, GpuAccelCheck),
		(KeepRow, KeepScreenCheck),
		(ShowLogRow, ShowLogCheck),
		(StoreBtnRow, CleanCacheBtn),
		(StoreBtnRow, ResetBtn)
	};

	public SettingsPage()
	{
		InitializeComponent();
		ApplySponsorAssetFallback();
		VersionLabel.Text = "v" + AppInfo.Current.VersionString;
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
	}

	private void RefreshRows()
	{
		_rowsRefreshed = true;
		KeepScreenCheck.IsChecked = AppSettings.KeepScreenOn;
		ShowLogCheck.IsChecked = AppSettings.ShowLogPanel;
		int perfGear = AppSettings.PerfGear;
		PerfGearSlider.Value = perfGear;
		UpdatePerfGearUi(perfGear);
		GpuAccelCheck.IsChecked = AppSettings.GpuAccelerate;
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
		// 处理期间 JobHost.Report 每报一次进度就会触发 Changed；只保留一个待执行刷新，避免设置页空转占主线程。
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
		if (!_winResumedHooked && base.Window != null)
		{
			_winResumedHooked = true;
			base.Window.Resumed += delegate
			{
				RefreshBatteryRow();
			};
		}
		JobHost.Changed += JobStateChanged;
		ApplyBusyUi();
	}

	protected override void OnDisappearing()
	{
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
			"ai" => ("GPU 加速", "开启后,超分与补帧都在 GPU 上运行,速度明显快于只用 CPU。\n\n机型不满足、或这一趟算出的结果不正确时,会停下并说明原因,不会悄悄改用 CPU 把手机占死。\n\n关掉本项即为只用 CPU:兼容性最好,速度最慢。"), 
			"keep" => ("处理期间保持亮屏", "处理时不自动息屏。息屏会被系统限制后台算力甚至暂停任务 —— 视频、大图动辄几十分钟,建议保持开启。"), 
			"speed" => ("性能调整", "选择应用退到后台时(被其他应用覆盖或锁屏)让出多少算力。三档都不影响前台:前台以及分屏 / 小窗任何时候都以最高速度运行。\n\n· 保守:转入后台后主动让路,以保证其他应用流畅运行为先;处理耗时会增加。\n· 均衡(默认):按机身散热的余量自动决定,余量充足时不降速。\n· 全速:前后台都以最高速度运行,以尽快完成为先;机身温度与耗电会相应升高。\n\n为什么要让路:持续满载会让系统触发降频,处理速度反而逐渐下降;长期高温也影响电池寿命。适度让路能让机身温度与处理速度都更稳定。\n\n修改立即生效,正在运行的任务自下一帧起按新档位。"), 
			_ => ("说明", "该设置项的详细说明暂缺。"), 
		};
		ShowInfo(title, text);
	}

	private void ShowInfo(string title, string text)
	{
		InfoTitleLabel.Text = title;
		InfoBodyLabel.Text = text;
		InfoOverlay.IsVisible = true;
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
		ShowInfo("开源许可", "ALH Pro 的所有处理都在本机完成,不上传任何数据。本应用包含下列第三方开源组件,按各自的上游许可证分发:\n\n运行时与图形\n· .NET MAUI — MIT License\n· SkiaSharp — MIT License\n· ncnn — BSD-3-Clause License\n\nAI 模型与算法\n· Real-ESRGAN(超分)— BSD-3-Clause License\n· RIFE(视频补帧)— MIT License\n· ALH-Frame v4.3(光流补帧)— Apache License 2.0\n\n系统能力\n· 视频解码 / 编码:Android MediaCodec · MediaExtractor · MediaMuxer\n\n上述项目的版权归各自作者所有。");
	}

	private async void GpuAccelCheck_Changed(object sender, CheckedChangedEventArgs e)
	{
		AppSettings.GpuAccelerate = e.Value;
		if (e.Value && !_rowsRefreshed)
		{
			await DisplayAlert("已开启 GPU 加速", "超分与补帧都会优先走 GPU。\n\n· 补帧先试半精度,不过就自动退到全精度再判一次,两档都不过才停 —— 日志里会写清是哪一档没过。\n\n· 每帧推理后会扫一遍数值,坏帧不会进成片。\n\n关掉本开关会改用 CPU:一帧几十秒,视频任务基本跑不完。", "知道了");
		}
	}

	private void KeepScreenCheck_Changed(object sender, CheckedChangedEventArgs e)
	{
		if (!_rowsRefreshed)
		{
			AppSettings.KeepScreenOn = e.Value;
		}
	}

	private void ShowLogCheck_Changed(object sender, CheckedChangedEventArgs e)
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
		Color color = DV.Primary;
		Color color2 = DV.TextTertiary;
		Gear1Label.TextColor = ((gear == 1) ? color : color2);
		Gear2Label.TextColor = ((gear == 2) ? color : color2);
		Gear3Label.TextColor = ((gear == 3) ? color : color2);
		Gear1Label.FontAttributes = ((gear == 1) ? FontAttributes.Bold : FontAttributes.None);
		Gear2Label.FontAttributes = ((gear == 2) ? FontAttributes.Bold : FontAttributes.None);
		Gear3Label.FontAttributes = ((gear == 3) ? FontAttributes.Bold : FontAttributes.None);
		Label perfGearHint = PerfGearHint;
		perfGearHint.Text = gear switch
		{
			1 => "前台保持最高速度;转入后台后主动大幅降低占用,以保证其他应用流畅运行为先,处理耗时相应增加", 
			3 => "前台与后台均保持最高速度运行,以尽快完成为先;机身温度与耗电会相应升高", 
			_ => "前台保持最高速度;后台在机身温度升高时适度降低占用,处理速度与系统流畅度兼顾", 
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
		SponsorOverlay.IsVisible = true;
	}

	/// <summary>
	/// 无真实赞赏码原件时的安全兜底:不显示破图,收藏图卡片的白色空框也一并隐藏,
	/// 弹层只留文字说明与「爱发电主页」真实入口。有原件(SponsorImageAvailable=true)时什么也不做。
	/// </summary>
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
			// 扫目录/删残留放到后台线程，避免文件多时点一下卡住整页；期间按钮置灰防重入。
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
		// 视频临时目录里可能有成百上千帧，递归统计放后台，并带上序号：旧的统计结果回来时不能覆盖新值。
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
		if (await DisplayAlert("恢复默认设置", "将全部设置项恢复为出厂默认,包括:GPU 加速、处理期间保持亮屏、性能调整、补帧质量档、AI 结果直接送编码器;超分档位在各处理页上,同样会回到默认。\n\n其中「GPU 加速」的默认是开启,「性能调整」的默认是均衡档。\n\n日志、缓存与内置模型不受影响。\n\n是否确认恢复默认?", "恢复默认", "取消"))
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
			LogFileLabel.Text = "日志已保存至本地 · " + text + "(超过 30 MB 时自动删除最早的 20 MB)" + text2;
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
			// 读 2000 行日志尾 + 环境信息是磁盘/文本重活：移到后台线程，期间按钮给出“读取中…”反馈并防重入。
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
			LogOverlay.IsVisible = true;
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
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder2);
			handler.AppendLiteral("生成时间: ");
			handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss.fff");
			stringBuilder3.AppendLine(ref handler);
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 最近错误 ----------");
			try
			{
				stringBuilder.AppendLine(AppDebug.RecentErrorsText());
			}
			catch
			{
				stringBuilder.AppendLine("(读取失败)");
			}
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 最近操作 ----------");
			try
			{
				stringBuilder.AppendLine(AppDebug.RecentActionsText());
			}
			catch
			{
				stringBuilder.AppendLine("(读取失败)");
			}
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 环境 ----------");
			try
			{
				stringBuilder.AppendLine(AppDebug.EnvironmentBlock());
			}
			catch
			{
				stringBuilder.AppendLine("(环境信息读取失败)");
			}
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("---------- 当前设置 ----------");
			try
			{
				stringBuilder.AppendLine(AppSettings.SnapshotText());
			}
			catch
			{
				stringBuilder.AppendLine("(设置读取失败)");
			}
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
			try
			{
				StringBuilder stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder4 = stringBuilder2;
				StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(12, 2, stringBuilder2);
				handler.AppendLiteral("(生成详情失败: ");
				handler.AppendFormatted(ex.GetType().Name);
				handler.AppendLiteral(": ");
				handler.AppendFormatted(ex.Message);
				handler.AppendLiteral(")");
				stringBuilder4.AppendLine(ref handler);
			}
			catch
			{
			}
		}
		return stringBuilder.ToString();
	}

	private void LogFilterBtn_Clicked(object sender, EventArgs e)
	{
		_logFilter = FilterOf(sender as Button);
		PaintLogFilters();
		RenderLogDetail();
		ScrollLogToEndAsync();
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
		Button[] array = new Button[3] { LogFilterAllBtn, LogFilterErrBtn, LogFilterOpBtn };
		foreach (Button obj in array)
		{
			bool flag = FilterOf(obj) == _logFilter;
			obj.TextColor = (flag ? DV.Primary : DV.TextSecondary);
			obj.BorderColor = (flag ? DV.Primary : DV.Hairline);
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
			BatteryCard.IsVisible = !flag;
			if (!flag)
			{
				BatteryStatusLabel.Text = "灭屏或切到后台后,系统可能把处理掐断。加入白名单即可解除这一限制。";
			}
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
			string logPath = AppDebug.LogPath;
			string text = $"ALHPro-日志-{AppInfo.Current.VersionString}-{DateTime.Now:yyyyMMdd-HHmmss}.log";
			string text2 = System.IO.Path.Combine(FileSystem.CacheDirectory, text);
			// 日志文件最大 30MB，Flush + Copy 放后台，避免点“分享”时主线程卡顿。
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
				// 复用已生成好的详情（不再在 UI 线程同步读 2000 行）；确实没有时才后台重新拼一份。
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
				await DisplayAlert("已复制", $"诊断信息已复制到剪贴板(共 {text.Split('\n').Length} 行)。\n" + "内容包含:设备与环境信息、当前设置项、最近 2000 行日志,可直接发送给开发者用于问题定位。", "确定");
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
	[MemberNotNull("GpuRow")]
	[MemberNotNull("GpuAccelCheck")]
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

		// ---- 页面级样式：key 全部保留（页面 StaticResource 仍可解析），只把属性升到 Design V2 ----
		Style sectionStyle = new Style(typeof(Label));
		sectionStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 13.0 });
		sectionStyle.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
		sectionStyle.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = DV.TextSecondary });
		Resources.Add("SectionTitle", sectionStyle);

		Style subStyle = new Style(typeof(Label));
		subStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 12.0 });
		subStyle.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
		subStyle.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = DV.TextTertiary });
		Resources.Add("SubTitle", subStyle);

		Style rowStyle = new Style(typeof(Label));
		rowStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 14.0 });
		rowStyle.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = DV.TextPrimary });
		rowStyle.Setters.Add(new Setter { Property = View.VerticalOptionsProperty, Value = LayoutOptions.Center });
		rowStyle.Setters.Add(new Setter { Property = Label.LineBreakModeProperty, Value = LineBreakMode.TailTruncation });
		Resources.Add("RowLabel", rowStyle);

		Style hintStyle = new Style(typeof(Label));
		hintStyle.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 12.0 });
		hintStyle.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = DV.TextTertiary });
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
		helpStyle.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = DV.Surface2 });
		helpStyle.Setters.Add(new Setter { Property = Button.TextColorProperty, Value = DV.TextTertiary });
		helpStyle.Setters.Add(new Setter { Property = Button.BorderWidthProperty, Value = 0.0 });
		helpStyle.Setters.Add(new Setter { Property = View.VerticalOptionsProperty, Value = LayoutOptions.Center });
		helpStyle.Setters.Add(new Setter { Property = View.HorizontalOptionsProperty, Value = LayoutOptions.Center });
		Resources.Add("HelpBtn", helpStyle);

		// 常规操作 = BtnSecondary（Surface2 + 1px Hairline）；破坏性操作 = BtnDanger（软底红字）。
		Resources.Add("ActionBtn", DV.CreateSecondaryButtonStyle());
		Resources.Add("DangerActionBtn", DV.CreateDangerButtonStyle());
		Resources.Add("ValueBtn", DV.CreateSecondaryButtonStyle());
		Resources.Add("ToggleBtn", DV.CreateGhostButtonStyle());

		Style actionStyle = (Style)Resources["ActionBtn"];
		Style dangerStyle = (Style)Resources["DangerActionBtn"];
		Style primaryStyle = DV.CreatePrimaryButtonStyle();

		// ---- 构造辅助：卡片 / 行 / 分隔线 / 按钮 ----
		static Border SurfaceCard()
		{
			return new Border
			{
				BackgroundColor = DV.Surface1,
				Stroke = new SolidColorBrush(Colors.Transparent),
				StrokeThickness = 0.0,
				StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusLarge) },
				Padding = new Thickness(0.0, 6.0, 0.0, 8.0),
				Margin = new Thickness(16.0, 0.0, 16.0, 0.0)
			};
		}

		VerticalStackLayout CardBody(Border card, string title)
		{
			VerticalStackLayout body = new VerticalStackLayout { Spacing = 0.0 };
			if (!string.IsNullOrEmpty(title))
			{
				body.Children.Add(new Label
				{
					Text = title,
					Style = sectionStyle,
					Margin = new Thickness(16.0, 10.0, 16.0, 4.0)
				});
			}
			card.Content = body;
			return body;
		}

		static BoxView Divider()
		{
			BoxView line = DV.MakeHairline();
			line.Margin = new Thickness(16.0, 0.0, 16.0, 0.0);
			return line;
		}

		static Grid SettingRow(View label, View control)
		{
			Grid row = new Grid
			{
				ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)),
				ColumnSpacing = 10.0,
				Padding = new Thickness(16.0, 0.0, 16.0, 0.0),
				MinimumHeightRequest = DV.HeightRow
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
				hint.Margin = new Thickness(16.0, 0.0, 16.0, 12.0);
				block.Children.Add(hint);
			}
			return block;
		}

		static Border OverlayPanel()
		{
			return new Border
			{
				BackgroundColor = DV.Surface1,
				Stroke = new SolidColorBrush(Colors.Transparent),
				StrokeThickness = 0.0,
				StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusSheet) },
				Padding = new Thickness(20.0, 18.0),
				Margin = new Thickness(2.0),
				VerticalOptions = LayoutOptions.Fill
			};
		}

		Button HelpBtn(string key)
		{
			Button btn = new Button { Style = (Style)Resources["HelpBtn"], StyleId = "ALHCircleHelpBtn", CommandParameter = key };
			btn.SetValue(SemanticProperties.DescriptionProperty, key switch
			{
				"ai" => "GPU 加速说明", 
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
			Button btn = new Button { Text = text, Style = actionStyle };
			DV.AttachPressFeedback(btn);
			return btn;
		}

		Button DangerBtn(string text)
		{
			Button btn = new Button { Text = text, Style = dangerStyle };
			DV.AttachPressFeedback(btn);
			return btn;
		}

		Button PrimaryBtn(string text)
		{
			Button btn = new Button { Text = text, Style = primaryStyle };
			DV.AttachPressFeedback(btn);
			return btn;
		}

		Button FilterBtn(string text)
		{
			Button btn = new Button
			{
				Text = text,
				FontSize = DV.FontCaption,
				HeightRequest = 32.0,
				Padding = new Thickness(14.0, 0.0),
				CornerRadius = (int)DV.RadiusSmall,
				BackgroundColor = DV.Surface2,
				BorderColor = DV.Hairline,
				BorderWidth = 1.0,
				TextColor = DV.TextSecondary
			};
			DV.AttachPressFeedback(btn);
			return btn;
		}

		// ---- 页面骨架 ----
		Title = "设置";
		BackgroundColor = DV.AppBg;
		Shell.SetNavBarIsVisible(this, false);

		Grid root = new Grid
		{
			RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)),
			RowSpacing = 10.0,
			BackgroundColor = DV.AppBg
		};

		// ---- 页头：仅统一品牌「AP 徽标 + ALH Pro」，整行点按打开官网（不再显示页面名/副标题） ----
		// Padding.Top 与图片放大/视频补帧/视频超分三页统一为 12dp，切换 4 个主 Tab 顶栏 0 像素跳动。
		VerticalStackLayout header = new VerticalStackLayout
		{
			Padding = new Thickness(16.0, 12.0, 16.0, 0.0)
		};

		HorizontalStackLayout brandRow = new HorizontalStackLayout();
		Image brandIcon = new Image();
		Label brandLabel = new Label();
		brandRow.Children.Add(brandIcon);
		brandRow.Children.Add(brandLabel);
		BrandHeader.Configure(brandRow, brandIcon, brandLabel, this);
		header.Children.Add(brandRow);

		// ---- 滚动内容 ----
		ScrollView scroll = new ScrollView { VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		VerticalStackLayout content = new VerticalStackLayout
		{
			Spacing = 12.0,
			Padding = new Thickness(0.0, 2.0, 0.0, 28.0)
		};

		BusyBanner = new Border
		{
			IsVisible = false,
			BackgroundColor = DV.Surface2,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(14.0, 10.0),
			Margin = new Thickness(16.0, 0.0, 16.0, 0.0)
		};
		BusyBannerText = new Label
		{
			Text = "",
			FontSize = DV.FontCaption,
			TextColor = DV.TextSecondary,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		BusyBanner.Content = BusyBannerText;
		content.Children.Add(BusyBanner);

		// ===== 卡片 1：赞赏支持（置顶展示无损赞赏码 + 保存/爱发电入口） =====
		Border sponsorTopCard = SurfaceCard();
		VerticalStackLayout sponsorTopBody = CardBody(sponsorTopCard, "赞赏支持");
		content.Children.Add(sponsorTopCard);

		sponsorTopBody.Children.Add(new Label
		{
			Text = "完全免费、无广告、纯本地运行，不上传任何数据。\n若它帮到了你，欢迎自愿支持后续更新与维护。",
			FontSize = DV.FontCaption,
			TextColor = DV.TextSecondary,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.45,
			Margin = new Thickness(16.0, 4.0, 16.0, 0.0)
		});

		SponsorInlineImg = new Image
		{
			Source = SponsorImageAvailable ? ImageSource.FromFile("zanshang.jpg") : null,
			WidthRequest = 188.0,
			HeightRequest = 188.0,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			InputTransparent = true
		};
		SponsorInlineCard = new Border
		{
			BackgroundColor = Colors.White,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14.0) },
			Padding = new Thickness(10.0),
			HorizontalOptions = LayoutOptions.Center,
			Margin = new Thickness(16.0, 10.0, 16.0, 6.0),
			IsVisible = SponsorImageAvailable,
			Content = SponsorInlineImg
		};
		SponsorInlineCard.SetValue(SemanticProperties.DescriptionProperty, "官方赞赏码");
		SponsorInlineCard.SetValue(SemanticProperties.HintProperty, "点按可放大查看赞赏码与自愿支持声明");
		TapGestureRecognizer sponsorInlineTap = new TapGestureRecognizer();
		sponsorInlineTap.Tapped += SponsorBtn_Clicked;
		SponsorInlineCard.GestureRecognizers.Add(sponsorInlineTap);
		sponsorTopBody.Children.Add(SponsorInlineCard);

		sponsorTopBody.Children.Add(new Label
		{
			Text = SponsorImageAvailable ? "点按赞赏码可放大查看，完全自愿且与功能无关" : "赞赏码未随包提供，可通过下方入口自愿支持作者",
			FontSize = DV.FontCaption,
			TextColor = DV.TextTertiary,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap,
			Margin = new Thickness(16.0, 0.0, 16.0, 4.0)
		});

		Grid sponsorTopActions = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 10.0,
			Padding = new Thickness(16.0, 8.0, 16.0, 8.0)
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

		// ===== 卡片 2：性能与加速 =====
		Border perfCard = SurfaceCard();
		VerticalStackLayout perfBody = CardBody(perfCard, "性能与加速");
		content.Children.Add(perfCard);

		GpuAccelCheck = new CheckBox { IsChecked = true, Color = DV.Primary, VerticalOptions = LayoutOptions.Center };
		GpuAccelCheck.CheckedChanged += GpuAccelCheck_Changed;
		GpuRow = SettingRow(new Label { Text = "GPU 加速", Style = rowStyle }, GpuAccelCheck);
		Button gpuHelp = HelpBtn("ai");
		Grid.SetColumn(gpuHelp, 2);
		GpuRow.Children.Add(gpuHelp);
		perfBody.Children.Add(Block(GpuRow, new Label
		{
			Text = "用于超分与 RIFE 补帧，设备不支持时回退 CPU。ALH Frame 使用 CPU。",
			Style = hintStyle
		}));
		perfBody.Children.Add(Divider());

		KeepScreenCheck = new CheckBox { IsChecked = true, Color = DV.Primary, VerticalOptions = LayoutOptions.Center };
		KeepScreenCheck.CheckedChanged += KeepScreenCheck_Changed;
		KeepRow = SettingRow(new Label { Text = "处理期间保持亮屏", Style = rowStyle }, KeepScreenCheck);
		Button keepHelp = HelpBtn("keep");
		Grid.SetColumn(keepHelp, 2);
		KeepRow.Children.Add(keepHelp);
		perfBody.Children.Add(Block(KeepRow, new Label
		{
			Text = "避免息屏后系统降频,长任务建议保持开启。",
			Style = hintStyle
		}));
		perfBody.Children.Add(Divider());

		// 性能调整：标题行 + 滑杆 + 三档标签 + 说明
		Grid perfGearRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 10.0,
			Padding = new Thickness(16.0, 12.0, 16.0, 0.0)
		};
		perfGearRow.Children.Add(new Label { Text = "性能调整", Style = rowStyle });
		Button speedHelp = HelpBtn("speed");
		Grid.SetColumn(speedHelp, 1);
		perfGearRow.Children.Add(speedHelp);

		PerfGearSlider = new Slider
		{
			Minimum = 1.0,
			Maximum = 3.0,
			Value = 2.0,
			MinimumTrackColor = DV.Primary,
			MaximumTrackColor = DV.Surface3,
			ThumbColor = DV.TextPrimary,
			Margin = new Thickness(12.0, 0.0, 12.0, 0.0),
			HeightRequest = 32.0
		};
		PerfGearSlider.ValueChanged += PerfGearSlider_Changed;
		PerfGearSlider.DragCompleted += PerfGearSlider_DragCompleted;

		Grid gearRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			Margin = new Thickness(18.0, 0.0, 18.0, 0.0)
		};
		Gear1Label = new Label { Text = "保守", FontSize = DV.FontCaption, TextColor = DV.TextTertiary, HorizontalTextAlignment = TextAlignment.Start };
		Gear2Label = new Label { Text = "均衡", FontSize = DV.FontCaption, TextColor = DV.TextTertiary, HorizontalTextAlignment = TextAlignment.Center };
		Gear3Label = new Label { Text = "全速", FontSize = DV.FontCaption, TextColor = DV.TextTertiary, HorizontalTextAlignment = TextAlignment.End };
		gearRow.Children.Add(Gear1Label);
		Grid.SetColumn(Gear2Label, 1);
		gearRow.Children.Add(Gear2Label);
		Grid.SetColumn(Gear3Label, 2);
		gearRow.Children.Add(Gear3Label);

		PerfGearHint = new Label
		{
			Text = "前台满速;后台按机身温度适度让路",
			Style = hintStyle,
			Margin = new Thickness(16.0, 2.0, 16.0, 12.0)
		};

		VerticalStackLayout perfGearBlock = new VerticalStackLayout { Spacing = 4.0 };
		perfGearBlock.Children.Add(perfGearRow);
		perfGearBlock.Children.Add(PerfGearSlider);
		perfGearBlock.Children.Add(gearRow);
		perfGearBlock.Children.Add(PerfGearHint);
		perfBody.Children.Add(perfGearBlock);

		// 后台限制提示（仅在未加入白名单时出现）
		BatteryStatusLabel = new Label
		{
			Text = "",
			FontSize = DV.FontCaption,
			TextColor = DV.TextSecondary,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		Button batteryBtn = new Button
		{
			Text = "不再限制后台",
			FontSize = DV.FontCaption,
			HeightRequest = 36.0,
			Padding = new Thickness(14.0, 0.0),
			CornerRadius = (int)DV.RadiusSmall,
			BackgroundColor = Colors.Transparent,
			BorderColor = DV.Warning,
			BorderWidth = 1.0,
			TextColor = DV.Warning,
			HorizontalOptions = LayoutOptions.Start
		};
		batteryBtn.Clicked += BatteryBtn_Clicked;
		DV.AttachPressFeedback(batteryBtn);

		VerticalStackLayout batteryBody = new VerticalStackLayout { Spacing = 6.0 };
		batteryBody.Children.Add(new Label
		{
			Text = "后台运行受限",
			FontSize = DV.FontLabel,
			FontAttributes = FontAttributes.Bold,
			TextColor = DV.Warning
		});
		batteryBody.Children.Add(BatteryStatusLabel);
		batteryBody.Children.Add(batteryBtn);

		BatteryCard = new Border
		{
			IsVisible = false,
			BackgroundColor = DV.WithAlpha(DV.Warning, 0.12),
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(14.0, 12.0),
			Margin = new Thickness(16.0, 0.0, 16.0, 14.0),
			Content = batteryBody
		};
		perfBody.Children.Add(BatteryCard);

		// ===== 卡片 3：存储与日志 =====
		Border storeCard = SurfaceCard();
		VerticalStackLayout storeBody = CardBody(storeCard, "存储与日志");
		content.Children.Add(storeCard);

		Grid cacheRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 10.0,
			Padding = new Thickness(16.0, 0.0, 16.0, 0.0),
			MinimumHeightRequest = 52.0
		};
		cacheRow.Children.Add(new Label { Text = "缓存占用", Style = rowStyle });
		CacheSizeLabel = new Label
		{
			Text = "—",
			FontSize = DV.FontBody,
			TextColor = DV.TextTertiary,
			VerticalOptions = LayoutOptions.Center
		};
		Grid.SetColumn(CacheSizeLabel, 1);
		cacheRow.Children.Add(CacheSizeLabel);
		storeBody.Children.Add(cacheRow);

		storeBody.Children.Add(new Label
		{
			Text = "运行日志",
			Style = subStyle,
			Margin = new Thickness(16.0, 12.0, 16.0, 6.0)
		});

		LogView = new Label
		{
			Text = "暂无日志",
			FontSize = 11.5,
			TextColor = DV.TextTertiary,
			FontFamily = "monospace",
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.35,
			MaxLines = 4
		};
		Border logPreview = new Border
		{
			BackgroundColor = DV.Surface2,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(12.0, 10.0),
			Margin = new Thickness(16.0, 0.0, 16.0, 8.0),
			Content = LogView
		};
		storeBody.Children.Add(logPreview);

		Grid logActions = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(16.0, 0.0, 16.0, 8.0)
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

		LogFileLabel = new Label
		{
			Text = "",
			Style = hintStyle,
			Margin = new Thickness(16.0, 0.0, 16.0, 12.0)
		};
		storeBody.Children.Add(LogFileLabel);

		storeBody.Children.Add(Divider());

		ShowLogCheck = new CheckBox { IsChecked = true, Color = DV.Primary, VerticalOptions = LayoutOptions.Center };
		ShowLogCheck.CheckedChanged += ShowLogCheck_Changed;
		ShowLogRow = SettingRow(new Label { Text = "显示运行日志", Style = rowStyle }, ShowLogCheck);
		storeBody.Children.Add(Block(ShowLogRow, new Label
		{
			Text = "在处理页底部显示实时日志;关闭后仍会写入本地日志文件。",
			Style = hintStyle
		}));

		storeBody.Children.Add(Divider());

		StoreBtnRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 10.0,
			Padding = new Thickness(16.0, 10.0, 16.0, 6.0)
		};
		CleanCacheBtn = DangerBtn("清理缓存");
		CleanCacheBtn.Clicked += CleanBtn_Clicked;
		StoreBtnRow.Children.Add(CleanCacheBtn);
		ResetBtn = DangerBtn("恢复默认设置");
		ResetBtn.Clicked += ResetBtn_Clicked;
		Grid.SetColumn(ResetBtn, 1);
		StoreBtnRow.Children.Add(ResetBtn);
		storeBody.Children.Add(StoreBtnRow);

		storeBody.Children.Add(new Label
		{
			Text = "「清理缓存」删除残留临时文件;「恢复默认设置」仅重置设置项,不影响日志、缓存与模型。",
			Style = hintStyle,
			Margin = new Thickness(16.0, 0.0, 16.0, 12.0)
		});

		// ===== 卡片 4：关于与说明 =====
		Border aboutCard = SurfaceCard();
		VerticalStackLayout aboutBody = CardBody(aboutCard, "关于与说明");
		content.Children.Add(aboutCard);

		// 设备简况从旧页头副标题移到「关于与说明」卡片内，保留查看芯片/内存/性能档的入口，页头只留统一品牌。
		DeviceInfoLabel = new Label
		{
			Text = "读取中…",
			FontSize = DV.FontCaption,
			TextColor = DV.TextTertiary,
			MaxLines = 1,
			LineBreakMode = LineBreakMode.TailTruncation,
			VerticalOptions = LayoutOptions.Center
		};
		Grid deviceRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 6.0,
			Padding = new Thickness(16.0, 0.0),
			MinimumHeightRequest = 44.0
		};
		deviceRow.Children.Add(DeviceInfoLabel);
		Label deviceMore = new Label
		{
			Text = "详情 ›",
			FontSize = DV.FontCaption,
			TextColor = DV.TextTertiary,
			VerticalOptions = LayoutOptions.Center
		};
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
			ColumnSpacing = 10.0,
			Padding = new Thickness(16.0, 0.0, 16.0, 0.0),
			MinimumHeightRequest = 52.0
		};
		versionRow.Children.Add(new Label { Text = "版本", Style = rowStyle });
		VersionLabel = new Label
		{
			Text = "v1.0",
			FontSize = DV.FontBody,
			TextColor = DV.Primary,
			VerticalOptions = LayoutOptions.Center
		};
		Grid.SetColumn(VersionLabel, 1);
		versionRow.Children.Add(VersionLabel);
		aboutBody.Children.Add(versionRow);

		Grid linksRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 8.0,
			Padding = new Thickness(16.0, 8.0, 16.0, 6.0)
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

		aboutBody.Children.Add(new Label
		{
			Text = "全部本地处理,不上传数据;模型内置,无在线下载。",
			Style = hintStyle,
			Margin = new Thickness(16.0, 2.0, 16.0, 10.0)
		});

		scroll.Content = content;
		Grid.SetRow(scroll, 1);
		root.Children.Add(scroll);
		root.Children.Add(header);

		// ===== 日志详情弹层 =====
		LogOverlay = new Grid
		{
			IsVisible = false,
			BackgroundColor = DV.OverlayMask,
			Padding = new Thickness(18.0)
		};
		Grid.SetRowSpan(LogOverlay, 2);
		TapGestureRecognizer logOverlayTap = new TapGestureRecognizer();
		logOverlayTap.Tapped += LogOverlay_Tapped;
		LogOverlay.GestureRecognizers.Add(logOverlayTap);

		Border logPanel = OverlayPanel();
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
		logGrid.Children.Add(new Label
		{
			Text = "日志详情",
			FontSize = DV.FontTitle,
			FontAttributes = FontAttributes.Bold,
			TextColor = DV.TextPrimary
		});

		LogPathLabel = new Label
		{
			Text = "",
			FontSize = 11.5,
			TextColor = DV.TextTertiary,
			LineBreakMode = LineBreakMode.WordWrap
		};
		Grid.SetRow(LogPathLabel, 1);
		logGrid.Children.Add(LogPathLabel);

		LogDetailView = new Label
		{
			Text = "",
			FontSize = 11.0,
			TextColor = DV.TextSecondary,
			FontFamily = "monospace",
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.4
		};
		LogDetailScroll = new ScrollView { MinimumHeightRequest = 96.0, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		LogDetailScroll.Content = LogDetailView;
		Border logDetailPanel = new Border
		{
			BackgroundColor = DV.Surface2,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(12.0, 10.0),
			Content = LogDetailScroll
		};
		Grid.SetRow(logDetailPanel, 2);
		logGrid.Children.Add(logDetailPanel);

		Grid filterRow = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto)),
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
		Grid.SetColumn(LogBottomBtn, 4);
		filterRow.Children.Add(LogBottomBtn);
		Grid.SetRow(filterRow, 3);
		logGrid.Children.Add(filterRow);

		Grid logFooter = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)),
			ColumnSpacing = 10.0
		};
		Button copyLogBtn = PrimaryBtn("复制");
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

		// ===== 说明弹层 =====
		InfoOverlay = new Grid
		{
			IsVisible = false,
			BackgroundColor = DV.OverlayMask,
			Padding = new Thickness(18.0)
		};
		Grid.SetRowSpan(InfoOverlay, 2);
		TapGestureRecognizer infoOverlayTap = new TapGestureRecognizer();
		infoOverlayTap.Tapped += InfoOverlay_Tapped;
		InfoOverlay.GestureRecognizers.Add(infoOverlayTap);

		Border infoPanel = OverlayPanel();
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
			TextColor = DV.TextPrimary,
			LineBreakMode = LineBreakMode.WordWrap
		};
		infoGrid.Children.Add(InfoTitleLabel);

		InfoBodyLabel = new Label
		{
			Text = "",
			FontSize = DV.FontBody,
			TextColor = DV.TextSecondary,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		};
		InfoScroll = new ScrollView { MinimumHeightRequest = 120.0, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
		InfoScroll.Content = InfoBodyLabel;
		Border infoBodyPanel = new Border
		{
			BackgroundColor = DV.Surface2,
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(14.0, 12.0),
			Content = InfoScroll
		};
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
			BackgroundColor = DV.OverlayMask,
			Padding = new Thickness(18.0)
		};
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
			Stroke = new SolidColorBrush(Colors.Transparent),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DV.RadiusMedium) },
			Padding = new Thickness(8.0),
			HorizontalOptions = LayoutOptions.Center,
			IsVisible = SponsorImageAvailable,
			Content = SponsorImg
		};

		VerticalStackLayout sponsorBody = new VerticalStackLayout { Spacing = 10.0 };
		sponsorBody.Children.Add(new Label
		{
			Text = "感谢使用 ALH Pro",
			FontSize = 18.0,
			FontAttributes = FontAttributes.Bold,
			TextColor = DV.TextPrimary,
			HorizontalTextAlignment = TextAlignment.Center
		});
		sponsorBody.Children.Add(new Label
		{
			Text = "本软件完全免费,所有处理都在本机完成,不上传任何数据。\n若它对你有帮助,欢迎自愿打赏 —— 你的支持将用于软件的后续更新与维护,也能让作者更持续地投入这个项目。",
			FontSize = DV.FontCaption,
			TextColor = DV.TextSecondary,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		});
		sponsorBody.Children.Add(sponsorImageCard);
		sponsorBody.Children.Add(new Label
		{
			Text = SponsorImageAvailable ? "赞赏码 · 完全自愿,与功能无关" : "赞赏码图片未随包提供 · 可通过「爱发电主页」自愿支持作者",
			FontSize = DV.FontCaption,
			TextColor = DV.TextTertiary,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap
		});
		sponsorBody.Children.Add(Divider());
		sponsorBody.Children.Add(new Label
		{
			Text = "声明",
			FontSize = DV.FontCaption,
			FontAttributes = FontAttributes.Bold,
			TextColor = DV.TextPrimary
		});
		sponsorBody.Children.Add(new Label
		{
			Text = "· 打赏为自愿赠与,不构成任何商品或服务的交易;不会解锁、提升或延长任何功能,未赞助的用户享有完全相同的功能与更新。\n· 打赏不构成对更新时限、功能范围或专属支持的承诺;完成后不支持退款或撤销,不提供发票及其他对价凭证。",
			FontSize = DV.FontCaption,
			TextColor = DV.TextTertiary,
			LineBreakMode = LineBreakMode.WordWrap,
			LineHeight = 1.5
		});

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

		// ---- x:Name 语义名注册（与旧 XAML 一致，供运行期查找与回归核对） ----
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
		Name("GpuRow", GpuRow);
		Name("GpuAccelCheck", GpuAccelCheck);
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