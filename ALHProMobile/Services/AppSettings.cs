using System;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class AppSettings
{
	private const string KeyKeepScreen = "keep_screen_on";

	private const string KeyShowLog = "show_log_panel";

	private const string KeyDisclaimer = "disclaimer_accepted";

	private const int DisclaimerRev = 2;

	private const string KeyKeepFullSpeed = "keep_full_speed";

	private const string KeyPerfGear = "perf_gear";

	private const string KeyGpuAccelerate = "gpu_accelerate";

	private const string KeyUpscaleModel = "upscale_model";

	private const string KeyVideoModel = "video_model";

	private const string KeyInterpQuality = "interp_quality";

	private const string KeyInterpSkipSimilar = "interp_skip_similar";

	private const string KeyInterpSimilarThreshold = "interp_similar_thr";

	private const string KeyInterpModel = "interp_model";

	private const string KeyInterpEngine = "interp_engine";

	private const string KeyAlhTier = "alh_tier";

	private const string KeyAiMemoryPipe = "ai_memory_pipe";

	private const string KeyRifeMsPerMPix = "rife_ms_per_mpix";

	private const string KeyRifeMsNote = "rife_ms_note";

	private const string KeyAlhMsPerMPix = "alh_ms_per_mpix";

	private const string KeyAlhMsNote = "alh_ms_note";

	public static bool KeepScreenOn
	{
		get
		{
			return Preferences.Default.Get("keep_screen_on", true);
		}
		set
		{
			Preferences.Default.Set("keep_screen_on", value);
		}
	}

	public static bool ShowLogPanel
	{
		get
		{
			return Preferences.Default.Get("show_log_panel", true);
		}
		set
		{
			if (Preferences.Default.Get("show_log_panel", true) == value)
			{
				return;
			}
			Preferences.Default.Set("show_log_panel", value);
			try
			{
				AppSettings.ShowLogChanged?.Invoke(value);
			}
			catch
			{
			}
		}
	}

	public static string DisclaimerAccepted
	{
		get
		{
			return Preferences.Default.Get("disclaimer_accepted", "");
		}
		set
		{
			Preferences.Default.Set("disclaimer_accepted", value ?? "");
		}
	}

	public static int PerfGear
	{
		get
		{
			int num = 0;
			try
			{
				num = Preferences.Default.Get("perf_gear", 0);
			}
			catch
			{
			}
			if (num >= 1 && num <= 3)
			{
				return num;
			}
			try
			{
				return Preferences.Default.Get("keep_full_speed", false) ? 3 : 2;
			}
			catch
			{
				return 2;
			}
		}
		set
		{
			int num = ((value < 1) ? 1 : ((value > 3) ? 3 : value));
			try
			{
				Preferences.Default.Set("perf_gear", num);
			}
			catch
			{
			}
		}
	}

	public static bool GpuAccelerate
	{
		get
		{
			try
			{
				if (Preferences.Default.ContainsKey("gpu_accelerate"))
				{
					return Preferences.Default.Get("gpu_accelerate", true);
				}
				return Preferences.Default.Get("ai_runtime", 2) == 2;
			}
			catch
			{
				return true;
			}
		}
		set
		{
			if (Preferences.Default.Get("gpu_accelerate", true) != value)
			{
				Preferences.Default.Set("gpu_accelerate", value);
				UpscaleService.ResetSession();
				RifeService.ResetSession();
			}
		}
	}

	public static int UpscaleModel
	{
		get
		{
			return Preferences.Default.Get("upscale_model", 1);
		}
		set
		{
			if (Preferences.Default.Get("upscale_model", 1) != value)
			{
				Preferences.Default.Set("upscale_model", value);
				UpscaleService.ResetSession();
			}
		}
	}

	public static int VideoModel
	{
		get
		{
			if (!Preferences.Default.ContainsKey("video_model"))
			{
				return Math.Clamp(Preferences.Default.Get("upscale_model", 1), 0, 1);
			}
			return Math.Clamp(Preferences.Default.Get("video_model", 1), 0, 1);
		}
		set
		{
			int num = Math.Clamp(value, 0, 1);
			if (!Preferences.Default.ContainsKey("video_model") || Preferences.Default.Get("video_model", 1) != num)
			{
				Preferences.Default.Set("video_model", num);
				UpscaleService.ResetSession();
			}
		}
	}

	public static int InterpQuality
	{
		get
		{
			return Preferences.Default.Get("interp_quality", 0);
		}
		set
		{
			if (Preferences.Default.Get("interp_quality", 0) != value)
			{
				Preferences.Default.Set("interp_quality", value);
				RifeService.ResetSession();
			}
		}
	}

	public static bool InterpSkipSimilar
	{
		get
		{
			return Preferences.Default.Get("interp_skip_similar", true);
		}
		set
		{
			Preferences.Default.Set("interp_skip_similar", value);
		}
	}

	public static double InterpSimilarThreshold
	{
		get
		{
			return Preferences.Default.Get("interp_similar_thr", 1.0);
		}
		set
		{
			Preferences.Default.Set("interp_similar_thr", Math.Clamp(value, 0.0, 32.0));
		}
	}

	public static int InterpModel
	{
		get
		{
			return Preferences.Default.Get("interp_model", 0);
		}
		set
		{
			if (Preferences.Default.Get("interp_model", 0) != value)
			{
				Preferences.Default.Set("interp_model", value);
				RifeService.ResetSession();
			}
		}
	}

	public static int InterpEngine
	{
		get
		{
			return Preferences.Default.Get("interp_engine", 0);
		}
		set
		{
			Preferences.Default.Set("interp_engine", Math.Clamp(value, 0, 1));
		}
	}

	public static int AlhTier
	{
		get
		{
			// 老版本可能写过越界值(或整型损坏),读的时候也夹一次,避免把非法档位传给原生层。
			return Math.Clamp(Preferences.Default.Get("alh_tier", 1), 0, 2);
		}
		set
		{
			Preferences.Default.Set("alh_tier", Math.Clamp(value, 0, 2));
		}
	}

	public static bool AiMemoryPipe
	{
		get
		{
			return Preferences.Default.Get("ai_memory_pipe", true);
		}
		set
		{
			Preferences.Default.Set("ai_memory_pipe", value);
		}
	}

	public static double RifeMsPerMPix
	{
		get
		{
			return Preferences.Default.Get("rife_ms_per_mpix", 0.0);
		}
		set
		{
			Preferences.Default.Set("rife_ms_per_mpix", value);
		}
	}

	public static string RifeMsNote
	{
		get
		{
			return Preferences.Default.Get("rife_ms_note", "");
		}
		set
		{
			Preferences.Default.Set("rife_ms_note", value);
		}
	}

	/// <summary>ALH Frame 的实测耗时(ms/百万像素)。和 RIFE 分开存,避免两条引擎互相污染诊断数据。</summary>
	public static double AlhMsPerMPix
	{
		get
		{
			return Preferences.Default.Get("alh_ms_per_mpix", 0.0);
		}
		set
		{
			Preferences.Default.Set("alh_ms_per_mpix", value);
		}
	}

	/// <summary>ALH 测速记录的分辨率/档位附注(键值与 RifeMsNote 分开)。</summary>
	public static string AlhMsNote
	{
		get
		{
			return Preferences.Default.Get("alh_ms_note", "");
		}
		set
		{
			Preferences.Default.Set("alh_ms_note", value);
		}
	}

	public static event Action<bool>? ShowLogChanged;

	public static bool NeedsDisclaimer()
	{
		try
		{
			string text = DisclaimerAccepted;
			int num = text.IndexOf('(');
			if (num > 0)
			{
				text = text.Substring(0, num);
			}
			return text != DisclaimerStamp();
		}
		catch
		{
			return true;
		}
	}

	public static string DisclaimerStamp()
	{
		try
		{
			return $"{DisclaimerRev}:{AppInfo.Current.VersionString}";
		}
		catch
		{
			return "unknown";
		}
	}

	public static string PerfGearName(int gear)
	{
		return gear switch
		{
			1 => "保守", 
			3 => "全速", 
			_ => "均衡", 
		};
	}

	public static void ResetToDefaults()
	{
		string[] array = new string[19]
		{
			"keep_screen_on", "show_log_panel", "perf_gear", "keep_full_speed", "gpu_accelerate", "upscale_model", "video_model", "interp_quality", "interp_model", "interp_skip_similar",
			"interp_similar_thr", "ai_memory_pipe", "interp_engine", "alh_tier", "rife_ms_per_mpix", "rife_ms_note", "alh_ms_per_mpix", "alh_ms_note", "gpu_accel"
		};
		foreach (string text in array)
		{
			try
			{
				Preferences.Default.Remove(text);
			}
			catch
			{
			}
		}
		try
		{
			UpscaleService.ResetSession();
		}
		catch
		{
		}
		try
		{
			RifeService.ResetSession();
		}
		catch
		{
		}
		try
		{
			AppSettings.ShowLogChanged?.Invoke(ShowLogPanel);
		}
		catch
		{
		}
	}

	public static string SnapshotText()
	{
		StringBuilder sb = new StringBuilder();
		try
		{
			L("超分模型(图片页): " + UpscaleService.Current.Label);
		}
		catch
		{
			L("超分模型(图片页): 未知");
		}
		try
		{
			L("超分模型(视频页): " + ((VideoModel == 0) ? "通用 general-x4v3" : "动漫/视频 animevideov3"));
		}
		catch
		{
			L("超分模型(视频页): 未知");
		}
		try
		{
			L("GPU 加速: " + (GpuAccelerate ? "开(ncnn Vulkan;超分与补帧吃这一档)" : "关(ncnn CPU)"));
		}
		catch
		{
			L("GPU 加速: 未知");
		}
		try
		{
			L("视频 AI 中间帧: " + (AiMemoryPipe ? "内存直通(超分/增强/补帧产物都不落 JPEG,逐帧喂编码器)" : "落中间 JPEG(手动关闭)"));
		}
		catch
		{
		}
		try
		{
			L($"线程与分块: ncnn 线程 {DeviceCapabilities.NcnnThreads} · 补帧线程 {DeviceCapabilities.RifeThreads}({DeviceCapabilities.RifeThreadsNote}) · ALH 线程 {DeviceCapabilities.AlhThreads}(大核预算) · 分块 {DeviceCapabilities.TileInput}");
		}
		catch
		{
		}
		try
		{
			string text = NcnnNet.WarpBuildTag();
			L("补帧 warp 层: " + (text ?? "本次启动尚未加载,执行一次补帧后再查看"));
		}
		catch
		{
		}
		try
		{
			L("NNAPI 路线: 不支持 —— 实测慢 7.3 倍,且安卓 15 起已废弃");
		}
		catch
		{
		}
		try
		{
			L("处理期间保持亮屏: " + (KeepScreenOn ? "开" : "关"));
		}
		catch
		{
		}
		try
		{
			L("运行日志面板: " + (ShowLogPanel ? "显示" : "不显示"));
		}
		catch
		{
		}
		try
		{
			L($"性能调整: {PerfGearName(PerfGear)}({PerfGear} 档) —— 只决定退到后台后的降速幅度,前台不受影响");
		}
		catch
		{
		}
		try
		{
			L("后台保活(开工瞬间,随后每 15 秒心跳): " + JobHost.KeepAliveText);
		}
		catch
		{
		}
		try
		{
			bool flag = InterpEngine == 1;
			L("补帧算法: " + (flag ? ("ALH Frame · " + AlhFlowService.BuildTag()) : "RIFE · ncnn 神经网络"));
			if (flag)
			{
				L($"ALH 档位: {AlhFlowService.TierName(AlhTier)} · 线程 {AlhFlowService.Threads} · Pro 可用性 {(DeviceCapabilities.CanRunAlhPro ? "通过" : "偏低(弹确认)")}");
				L("ALH 档位说明: " + AlhFlowService.TierHint(AlhTier));
				L($"ALH 三档: {AlhFlowService.TierName(0)} / {AlhFlowService.TierName(1)} / {AlhFlowService.TierName(2)}");
				L("ALH 实测: " + ((AlhMsPerMPix > 0.0) ? $"{AlhMsPerMPix:0.##} ms/百万像素 · {AlhMsNote}" : "尚无记录(跑一次 ALH 补帧后写入)"));
			}
			else
			{
				L("补帧质量档: " + ((InterpQuality == 1) ? "快速(半分辨率)" : "标准(全分辨率)"));
				L("补帧近似跳过: " + (InterpSkipSimilar ? $"开(阈值 {InterpSimilarThreshold:0.##}/255)" : "关"));
				L($"补帧线程: {DeviceCapabilities.RifeThreads}(= {DeviceCapabilities.RifeThreadsNote},无手动档) · 补帧为串行(无并行档)");
			}
		}
		catch
		{
			L("补帧设置: 未知");
		}
		return sb.ToString().TrimEnd();
		void L(string s)
		{
			try
			{
				sb.AppendLine(s);
			}
			catch
			{
			}
		}
	}
}
