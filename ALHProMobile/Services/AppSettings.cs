using System;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

/// <summary>
/// 推理后端四态（默认自动）：Auto / GPU(Vulkan) / CPU / NPU(高通 QNN HTP / 联发科天玑 LiteRT / Google Tensor LiteRT / NNAPI 硬件加速器)。
/// 遇到未知持久化值时按「自动」安全处理，便于平滑扩展。
/// </summary>
public enum InferenceBackendMode
{
	Auto = 0,
	Gpu = 1,
	Cpu = 2,
	Npu = 3
}

/// <summary>主题偏好：跟随系统（默认）/ 浅色 / 深色；未知持久化值按跟随系统处理。</summary>
public enum AppThemeMode
{
	System = 0,
	Light = 1,
	Dark = 2
}

public static class AppSettings
{
	// Android can restore an older preference with a different Java type.
	// Isolate that key without clearing the user's other settings.
	internal static T ReadPreference<T>(string key, T fallback)
	{
		try { return Preferences.Default.Get(key, fallback); }
		catch (Exception ex) when (ex is InvalidCastException or Java.Lang.ClassCastException)
		{
			return fallback;
		}
	}

	private const string KeyKeepScreen = "keep_screen_on";

	private const string KeyShowLog = "show_log_panel";

	private const string KeyThemeMode = "theme_mode";

	private const string KeyDisclaimer = "disclaimer_accepted";

	private const int DisclaimerRev = 6;

	private const string KeyKeepFullSpeed = "keep_full_speed";

	private const string KeyPerfGear = "perf_gear";

	private const string KeyGpuAccelerate = "gpu_accelerate";

	private const string KeyInferenceBackend = "inference_backend";

	private const string KeyRifeHalfResFlow = "rife_halfres_flow";

	private const string KeyUpscaleModel = "upscale_model";

	private const string KeyBlurRepairMode = "blur_repair_mode";

	private const string KeyVideoModel = "video_model";

	private const string KeyInterpQuality = "interp_quality";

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
			return ReadPreference("keep_screen_on", true);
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
			return ReadPreference("show_log_panel", true);
		}
		set
		{
			if (ReadPreference("show_log_panel", true) == value)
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

	/// <summary>主题模式（默认跟随系统）。切换时持久化并通知运行期即时换肤。</summary>
	public static AppThemeMode ThemeMode
	{
		get
		{
			try
			{
				int stored = Preferences.Default.Get(KeyThemeMode, 0);
				if (stored >= 0 && stored <= 2)
				{
					return (AppThemeMode)stored;
				}
			}
			catch
			{
			}
			return AppThemeMode.System;
		}
		set
		{
			AppThemeMode normalized = (value == AppThemeMode.Light || value == AppThemeMode.Dark) ? value : AppThemeMode.System;
			try
			{
				if (ThemeMode == normalized)
				{
					return;
				}
				Preferences.Default.Set(KeyThemeMode, (int)normalized);
			}
			catch
			{
			}
			try
			{
				ThemeChanged?.Invoke(normalized);
			}
			catch
			{
			}
		}
	}

	public static string ThemeModeName(AppThemeMode mode)
	{
		return mode switch
		{
			AppThemeMode.Light => "浅色",
			AppThemeMode.Dark => "深色",
			_ => "跟随系统",
		};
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

	/// <summary>旧 gpu_accelerate 升级迁移规则：true → 自动，false → CPU。</summary>
	public static InferenceBackendMode MigrateLegacyGpuAccelerate(bool legacyGpuEnabled)
	{
		return legacyGpuEnabled ? InferenceBackendMode.Auto : InferenceBackendMode.Cpu;
	}

	public static string InferenceBackendName(InferenceBackendMode mode)
	{
		return mode switch
		{
			InferenceBackendMode.Gpu => "GPU",
			InferenceBackendMode.Cpu => "CPU",
			InferenceBackendMode.Npu => "NPU",
			_ => "自动",
		};
	}

	/// <summary>
	/// 推理后端：自动 / GPU(Vulkan) / CPU / NPU(QNN HTP / 天玑 LiteRT / Google Tensor / NNAPI 硬件加速器，仅超分使用，补帧自动回退 GPU/CPU)。
	/// 旧版本只保存 gpu_accelerate（bool）；首次读取时平滑迁移并写入新键。
	/// </summary>
	public static InferenceBackendMode InferenceBackend
	{
		get
		{
			try
			{
				if (Preferences.Default.ContainsKey(KeyInferenceBackend))
				{
					int stored = Preferences.Default.Get(KeyInferenceBackend, 0);
					if (stored >= 0 && stored <= 3)
					{
						return (InferenceBackendMode)stored;
					}
					// 预留扩展位：未知/未来值先按自动处理（读取不崩、不误走探针）。
					return InferenceBackendMode.Auto;
				}
				bool legacyGpu;
				if (Preferences.Default.ContainsKey(KeyGpuAccelerate))
				{
					legacyGpu = Preferences.Default.Get(KeyGpuAccelerate, true);
				}
				else
				{
					legacyGpu = Preferences.Default.Get("ai_runtime", 2) == 2;
				}
				InferenceBackendMode migrated = MigrateLegacyGpuAccelerate(legacyGpu);
				try
				{
					Preferences.Default.Set(KeyInferenceBackend, (int)migrated);
				}
				catch
				{
				}
				return migrated;
			}
			catch
			{
				return InferenceBackendMode.Auto;
			}
		}
		set
		{
			InferenceBackendMode normalized = (value == InferenceBackendMode.Gpu || value == InferenceBackendMode.Cpu || value == InferenceBackendMode.Npu) ? value : InferenceBackendMode.Auto;
			if (InferenceBackend == normalized)
			{
				return;
			}
			try
			{
				Preferences.Default.Set(KeyInferenceBackend, (int)normalized);
			}
			catch
			{
			}
			UpscaleService.ResetSession();
			RifeService.ResetSession();
		}
	}

	/// <summary>兼容旧接口（只作为“是否允许 GPU”的布尔投影），新代码请使用 InferenceBackendMode。</summary>
	public static bool GpuAccelerate
	{
		get
		{
			return InferenceBackend != InferenceBackendMode.Cpu;
		}
		set
		{
			InferenceBackendMode wanted = value ? InferenceBackendMode.Auto : InferenceBackendMode.Cpu;
			if (InferenceBackend != wanted)
			{
				InferenceBackend = wanted;
			}
		}
	}

	/// <summary>RIFE 半分辨率算光流 + 全分辨率原图 Warp 开关（默认关闭，仅均衡档 4.13-lite 生效）。</summary>
	public static bool RifeHalfResFlow
	{
		get
		{
			try
			{
				return ReadPreference(KeyRifeHalfResFlow, false);
			}
			catch
			{
				return false;
			}
		}
		set
		{
			try
			{
				// A restored value of a different type must be replaced on the
				// next explicit selection, even when selecting the default.
				bool unchanged = Preferences.Default.ContainsKey(KeyRifeHalfResFlow)
					? ReadPreference(KeyRifeHalfResFlow, !value) == value
					: !value;
				if (unchanged)
				{
					return;
				}
				Preferences.Default.Set(KeyRifeHalfResFlow, value);
			}
			catch
			{
			}
			RifeService.ResetSession();
		}
	}

	public static int UpscaleModel
	{
		get
		{
			// build 54: 图片页默认模型改为 0=通用（不再默认 1=动漫）；已主动保存过偏好的旧用户保留原值。
			return Math.Clamp(ReadPreference(KeyUpscaleModel, 0), 0, UpscaleService.MaxPhotoModelIndex);
		}
		set
		{
			int num = Math.Clamp(value, 0, UpscaleService.MaxPhotoModelIndex);
			if (ReadPreference(KeyUpscaleModel, 0) != num)
			{
				Preferences.Default.Set(KeyUpscaleModel, num);
				UpscaleService.ResetSession();
			}
		}
	}

	/// <summary>糊图修复模式：0=自动（默认）、1=旧值转自动、2=关、3/4/5=固定 50%/25%/75%。</summary>
	public static int BlurRepairModeValue
	{
		get
		{
			int stored = ReadPreference(KeyBlurRepairMode, 0);
			int mode = (int)BlurPreScalePolicy.FromPreference(stored);
			if (stored != mode) Preferences.Default.Set(KeyBlurRepairMode, mode);
			return mode;
		}
		set
		{
			Preferences.Default.Set(KeyBlurRepairMode, (int)BlurPreScalePolicy.FromPreference(value));
		}
	}

	public static string BlurRepairModeName(int value)
	{
		return value switch
		{
			3 => "固定缩放 50%",
			4 => "固定缩放 25%",
			5 => "固定缩放 75%",
			2 => "关",
			_ => "自动",
		};
	}

	public static int VideoModel
	{
		get
		{
			return VideoUpscalePolicy.Model(ReadPreference(KeyVideoModel, 0));
		}
		set
		{
			int model = VideoUpscalePolicy.Model(value);
			if (!Preferences.Default.ContainsKey(KeyVideoModel) || VideoModel != model)
			{
				Preferences.Default.Set(KeyVideoModel, model);
				UpscaleService.ResetSession();
			}
		}
	}

	// 原有两个键分别被旧任务和高质量模型使用。只在均衡模型中把光流模式投影为第三档。
	public static int RifeQualityIndex
	{
		get => InterpModel == 0 && RifeHalfResFlow ? 2 : (InterpQuality == 1 ? 1 : 0);
		set
		{
			if (value < 0 || value > 2 || (value == 2 && InterpModel != 0)) return;
			if (InterpModel == 0) RifeHalfResFlow = value == 2;
			if (value != 2) InterpQuality = value;
		}
	}

	public static int InterpQuality
	{
		get
		{
			return ReadPreference("interp_quality", 0) == 1 ? 1 : 0;
		}
		set
		{
			if (ReadPreference("interp_quality", 0) != value)
			{
				Preferences.Default.Set("interp_quality", value);
				RifeService.ResetSession();
			}
		}
	}

	public static int InterpModel
	{
		get
		{
			return ReadPreference("interp_model", 0) == 1 ? 1 : 0;
		}
		set
		{
			if (ReadPreference("interp_model", 0) != value)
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
			try
			{
				return InterpolationPolicy.Engine(Preferences.Default.Get(KeyInterpEngine, InterpolationPolicy.Rife));
			}
			catch (Exception ex) when (ex is InvalidCastException or Java.Lang.ClassCastException)
			{
				return InterpolationPolicy.Rife;
			}
		}
		set
		{
			Preferences.Default.Set(KeyInterpEngine, InterpolationPolicy.Engine(value));
		}
	}

	public static int AlhTier
	{
		get
		{
			// 老版本可能写过越界值(或整型损坏),读的时候也夹一次,避免把非法档位传给原生层。
			return Math.Clamp(ReadPreference("alh_tier", 1), 0, 2);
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
#if FLUTTER_UI
			// MemoryGuard decides whether this job has room for the parallel pipeline.
			return true;
#else
			return Preferences.Default.Get("ai_memory_pipe", true);
#endif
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

	public static event Action<AppThemeMode>? ThemeChanged;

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
		string[] array = new string[21]
		{
			"keep_screen_on", "show_log_panel", "theme_mode", "perf_gear", "keep_full_speed", "gpu_accelerate", "inference_backend", "rife_halfres_flow", "upscale_model", "blur_repair_mode", "video_model", "interp_quality", "interp_model",
			"ai_memory_pipe", "interp_engine", "alh_tier", "rife_ms_per_mpix", "rife_ms_note", "alh_ms_per_mpix", "alh_ms_note", "gpu_accel"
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
		try
		{
			AppSettings.ThemeChanged?.Invoke(ThemeMode);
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
			L("糊图修复(图片页): " + BlurRepairModeName(BlurRepairModeValue));
		}
		catch
		{
			L("糊图修复(图片页): 未知");
		}
		try
		{
			L("超分模型(视频页): " + UpscaleService.VideoModel(VideoModel).Label);
		}
		catch
		{
			L("超分模型(视频页): 未知");
		}
		try
		{
			InferenceBackendMode backend = InferenceBackend;
			L("推理后端: " + InferenceBackendName(backend) + "（ALH 光流使用 CPU，高质量运动模糊仅在手动选择 GPU 时尝试加速轨迹采样）");
		}
		catch
		{
			L("推理后端: 未知");
		}
		try
		{
			L("视频超分处理: " + (AiMemoryPipe ? "并行内存滑窗" : "串行内存滑窗"));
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
			L("NPU 路线: " + NativeProbe.TryGetNpuSnapshot().Detail);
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
			L("主题: " + ThemeModeName(ThemeMode));
		}
		catch
		{
		}
		try
		{
			L($"性能调整: {PerfGearName(PerfGear)}({PerfGear} 档) —— 保守与均衡按热状态调整，所有档位保留内存保护");
		}
		catch
		{
		}
		try
		{
			L("后台状态（每 15 秒采样）: " + JobHost.KeepAliveText);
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
				L("补帧质量: " + (RifeQualityIndex switch { 2 => "半分辨率光流", 1 => "快速", _ => "标准" }));
				L("补帧模型: " + ((InterpModel == 1) ? "RIFE 4.6 高质量" : "RIFE 4.13-lite 均衡"));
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
