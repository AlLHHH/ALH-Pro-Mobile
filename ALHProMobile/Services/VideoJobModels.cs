using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;

namespace ALHProMobile.Services;

/// <summary>视频作业种类。补帧、超分与运动模糊各自独立,互斥执行。</summary>
public enum VideoJobKind
{
	Interpolate = 1,
	Upscale = 2,
	MotionBlur = 3
}

public enum VideoJobState
{
	Queued = 0,
	Running = 1,
	Paused = 2,
	Canceling = 3,
	Canceled = 4,
	Failed = 5,
	Completed = 6,
	Interrupted = 7
}

/// <summary>
/// 一次视频作业的参数快照。按作业类型隔离各工具的参数。
/// 参数按现有 VideoService.VideoOptions 一一对应,老页面/老日志不受影响。
/// </summary>
public sealed class VideoJobSpec
{
	public const int CurrentSchemaVersion = 1;

	public int SchemaVersion { get; set; } = CurrentSchemaVersion;

	public VideoJobKind Kind { get; set; }

	public string InputPath { get; set; } = "";

	/// <summary>留空时由队列在缓存目录生成 vidout_ 前缀的临时输出。</summary>
	public string OutputPath { get; set; } = "";

	public int VideoCodec { get; set; }
	public int VideoBitrateKbps { get; set; }
	public int VideoBitrateMode { get; set; }
	public int VideoKeyFrameSec { get; set; }

	private int _exportQuality = VideoExportQuality.Default;
	private bool _exportQualitySet;
	private bool _highQuality;
	private bool _highQualitySet;

	/// <summary>导出质量:0 低 / 1 中 / 2 高 / 3 极高;默认高。旧存档只有 HighQuality 时自动换算。</summary>
	public int ExportQuality
	{
		get
		{
			int quality = VideoExportQuality.Resolve(_exportQuality, _exportQualitySet, _highQuality, _highQualitySet);
			return Kind == VideoJobKind.Upscale ? VideoExportQuality.ForUpscale(quality) : quality;
		}
		set
		{
			_exportQuality = value;
			_exportQualitySet = true;
		}
	}

	/// <summary>旧版两档开关(仅兼容旧存档/非 Flutter 调用):true = 高,false = 中(旧标准)。</summary>
	public bool HighQuality
	{
		get => VideoExportQuality.IsHigh(ExportQuality);
		set
		{
			_highQuality = value;
			_highQualitySet = true;
		}
	}

	/// <summary>0=关 1=自动 2=始终按真实时间轴。</summary>
	public int VfrMode { get; set; } = 1;

	// ---- 补帧作业参数(超分作业忽略) ----

	public int InterpFactor { get; set; } = 2;

	public bool Dedup { get; set; }

	public int DedupLevel { get; set; }

	public int DedupSmart { get; set; }

	public int DedupAnime { get; set; }

	public double DedupFps { get; set; } = 12.0;

	/// <summary>手动模式算法:0=内容帧率采样,1=帧差+SSIM 精确去重,2=重复帧检测,3=画面变化阈值。</summary>
	public int DedupAlgo { get; set; }

	/// <summary>相位自动对齐(网格模式),默认开。</summary>
	public bool DedupPhaseAlign { get; set; } = true;

	public double DedupSadThr { get; set; } = 3.0;

	public double DedupSsimThr { get; set; } = 0.97;

	/// <summary>微动防线(防口型/眨眼误删),默认开。</summary>
	public bool DedupProtectSmallMotion { get; set; } = true;

	/// <summary>重复帧检测(mpdecimate):变化判线(4~24,默认 12)。</summary>
	public int DedupHi { get; set; } = 12;

	/// <summary>重复帧检测(mpdecimate):相似判线(2~10,默认 5)。</summary>
	public int DedupLo { get; set; } = 5;

	/// <summary>重复帧检测(mpdecimate):重复比例(0.1~0.6,默认 0.33)。</summary>
	public double DedupFrac { get; set; } = 0.33;

	/// <summary>画面变化阈值(scene):变化阈值(0.001~0.5,默认 0.01)。</summary>
	public double DedupSceneThr { get; set; } = 0.01;

	/// <summary>-1 = 沿用设置里的补帧引擎;0 = RIFE;1 = ALH Frame。补帧作业才生效。</summary>
	public int InterpEngine { get; set; } = InterpolationPolicy.Rife;

	/// <summary>-1 = 沿用设置里的 ALH 档位;0 = Lite;1 = 标准;2 = Pro。只在引擎为 ALH Frame 时生效。</summary>
	public int AlhTier { get; set; } = -1;
	public int RifeModel { get; set; } = -1;
	public int RifeQuality { get; set; } = -1;
	/// <summary>-1=沿用设置里的「半分辨率光流加速」;0=关;1=开(仅 RIFE 4.13-lite 均衡生效)。</summary>
	public int RifeHalfResFlow { get; set; } = -1;

	public bool SceneCutEnabled { get; set; } = true;

	public int SceneCut { get; set; } = 40;

	// ---- 超分作业参数(补帧作业忽略) ----

	public double UpscaleScale { get; set; } = 2.0;

	internal VideoUpscalePlan? UpscalePlan { get; set; }
	internal VideoSourceInfo? SourceInfo { get; set; }

	/// <summary>-1=沿用设置里的「视频模型」;0/1/2/3 分别对应通用、动漫、细节、动漫轻量；旧 4 迁移到 3。</summary>
	public int UpscaleModel { get; set; } = -1;
	public int UpscaleTileSize { get; set; }
	public bool KeepAudio { get; set; } = true;

	// The image tool uses this same request type. Video jobs ignore old denoise values.
	public int Denoise { get; set; }

	public int Sharpen { get; set; }

	public int Clarity { get; set; }

	public int Unsharp { get; set; }

	public int Dehaze { get; set; }

	public int Detail { get; set; }

	public int Deblur { get; set; }

	public int BlurAlgorithm { get; set; }
	public int BlurRate { get; set; } = 50;
	public int BlurBlend { get; set; } = 80;
	public int BlurDirection { get; set; } = 2;

	private MotionBlurSettings Blur => new(BlurAlgorithm, BlurRate, BlurBlend, BlurDirection);

	[JsonIgnore]
	public string KindName => Kind switch
	{
		VideoJobKind.Interpolate => "补帧",
		VideoJobKind.MotionBlur => "运动模糊",
		_ => "超分"
	};

	public static VideoJobSpec CreateInterp(string inputPath, int factor = 2)
	{
		VideoJobSpec videoJobSpec = new VideoJobSpec();
		videoJobSpec.Kind = VideoJobKind.Interpolate;
		videoJobSpec.InputPath = inputPath ?? "";
		videoJobSpec.InterpFactor = factor;
		videoJobSpec.UpscaleScale = 1.0;
		return videoJobSpec.Normalize();
	}

	public static VideoJobSpec CreateUpscale(string inputPath, double scale = 2.0)
	{
		VideoJobSpec videoJobSpec = new VideoJobSpec();
		videoJobSpec.Kind = VideoJobKind.Upscale;
		videoJobSpec.InputPath = inputPath ?? "";
		videoJobSpec.UpscaleScale = scale;
		videoJobSpec.InterpFactor = 2;
		return videoJobSpec.Normalize();
	}

	public VideoJobSpec Clone()
	{
		return (VideoJobSpec)MemberwiseClone();
	}

	/// <summary>把外部传入/历史文件里读到的值收进合法区间;可重复调用。</summary>
	public VideoJobSpec Normalize()
	{
		SchemaVersion = CurrentSchemaVersion;
		if (Kind == VideoJobKind.MotionBlur)
		{
			var blur = Blur;
			BlurAlgorithm = blur.HighQuality ? 1 : 0;
			BlurRate = blur.Rate;
			BlurBlend = blur.Blend;
			BlurDirection = (int)blur.Direction;
		}
		InputPath ??= "";
		OutputPath ??= "";
		VideoCodec = VideoExportEncoding.ClampCodec(VideoCodec);
		VideoBitrateKbps = VideoExportEncoding.ClampBitrateKbps(VideoBitrateKbps);
		VideoBitrateMode = VideoExportEncoding.ClampBitrateMode(VideoBitrateMode);
		VideoKeyFrameSec = VideoExportEncoding.ClampKeyFrameSec(VideoKeyFrameSec);
		_exportQuality = ExportQuality;
		_exportQualitySet = true;
		_highQuality = VideoExportQuality.IsHigh(_exportQuality);
		_highQualitySet = true;
		InterpFactor = Math.Clamp(InterpFactor, 2, 4);
		VfrMode = Math.Clamp(VfrMode, 0, 2);
		DedupLevel = Math.Clamp(DedupLevel, 0, 2);
		DedupSmart = Math.Clamp(DedupSmart, 0, 2);
		DedupAnime = Math.Clamp(DedupAnime, 0, 4);
		DedupFps = ClampDouble(DedupFps, 1.0, 120.0, 12.0);
		DedupAlgo = Math.Clamp(DedupAlgo, 0, 3);
		DedupSadThr = ClampDouble(DedupSadThr, 0.5, 10.0, 3.0);
		DedupSsimThr = ClampDouble(DedupSsimThr, 0.9, 0.999, 0.97);
		DedupHi = Math.Clamp(DedupHi, 4, 24);
		DedupLo = Math.Clamp(DedupLo, 2, 10);
		DedupFrac = ClampDouble(DedupFrac, 0.1, 0.6, 0.33);
		DedupSceneThr = ClampDouble(DedupSceneThr, 0.001, 0.5, 0.01);
		InterpEngine = InterpolationPolicy.JobEngine(InterpEngine);
		AlhTier = Math.Clamp(AlhTier, -1, 2);
		RifeHalfResFlow = Math.Clamp(RifeHalfResFlow, -1, 1);
		SceneCut = Math.Clamp(SceneCut, 0, 100);
		UpscaleScale = ClampDouble(UpscaleScale, 1.0, 4.0, 2.0);
		if (UpscaleModel != -1) UpscaleModel = VideoUpscalePolicy.Model(UpscaleModel);
		if (Kind == VideoJobKind.Upscale && UpscaleModel != -1)
			UpscaleScale = Math.Min(UpscaleScale, VideoUpscalePolicy.MaxScale(UpscaleModel));
		UpscaleTileSize = InferenceMemoryPolicy.VideoTileSize(UpscaleTileSize);
		Denoise = Math.Clamp(Denoise, 0, 3);
		Sharpen = Math.Clamp(Sharpen, 0, 100);
		Clarity = Math.Clamp(Clarity, 0, 100);
		Unsharp = Math.Clamp(Unsharp, 0, 100);
		Dehaze = Math.Clamp(Dehaze, 0, 100);
		Detail = Math.Clamp(Detail, 0, 100);
		Deblur = Math.Clamp(Deblur, 0, 100);
		return this;
	}

	/// <summary>返回空串表示参数可用;否则是给界面直接显示的中文原因。</summary>
	public string Validate()
	{
		if (Kind != VideoJobKind.Interpolate && Kind != VideoJobKind.Upscale && Kind != VideoJobKind.MotionBlur)
		{
			return "作业类型不合法";
		}
		if (string.IsNullOrWhiteSpace(InputPath))
		{
			return "没有选择视频文件";
		}
		try
		{
			if (!File.Exists(InputPath))
			{
				return "视频文件不存在或已被移走: " + Path.GetFileName(InputPath);
			}
		}
		catch (Exception ex)
		{
			return "读取视频文件失败: " + ex.Message.Split('\n')[0];
		}
		if (Kind == VideoJobKind.Interpolate)
		{
			if (InterpFactor < 2 || InterpFactor > 4)
			{
				return "补帧倍数只支持 2x / 4x";
			}
		}
		else if (Kind == VideoJobKind.Upscale && (!double.IsFinite(UpscaleScale) || UpscaleScale < 1.0 || UpscaleScale > 4.0))
		{
			return "超分倍率需在 1.0 ~ 4.0 之间";
		}
		return "";
	}

	/// <summary>
	/// 转成老处理流程的参数。这里用 Kind 强制互斥:补帧作业的放大/增强一律清零,
	/// 超分作业的补帧/去重/转场一律关掉,保证不会顺带执行另一条引擎。
	/// </summary>
	public VideoService.VideoOptions ToVideoOptions()
	{
		VideoService.VideoOptions videoOptions = new VideoService.VideoOptions();
		videoOptions.ExportQuality = ExportQuality;
		videoOptions.VideoCodec = VideoCodec;
		videoOptions.VideoBitrateKbps = VideoBitrateKbps;
		videoOptions.VideoBitrateMode = VideoBitrateMode;
		videoOptions.VideoKeyFrameSec = VideoKeyFrameSec;
		videoOptions.VfrMode = VfrMode;
		if (Kind == VideoJobKind.MotionBlur)
		{
			videoOptions.Blur = Blur;
			videoOptions.UpscaleScale = 1;
			videoOptions.KeepAudio = KeepAudio;
			videoOptions.VfrMode = 1;
			return videoOptions;
		}
		if (Kind == VideoJobKind.Interpolate)
		{
			videoOptions.Upscale = false;
			videoOptions.UpscaleScale = 1.0;
			videoOptions.UpscaleModel = -1;
			videoOptions.Interpolate = true;
			videoOptions.InterpFactor = InterpFactor;
			videoOptions.InterpEngine = InterpEngine;
			videoOptions.AlhTier = AlhTier;
			videoOptions.RifeModel = Math.Clamp(RifeModel, -1, RifeModels.RifeCppIndex);
			videoOptions.RifeQuality = Math.Clamp(RifeQuality, -1, 1);
			videoOptions.RifeHalfResFlow = Math.Clamp(RifeHalfResFlow, -1, 1);
			videoOptions.SceneCutEnabled = SceneCutEnabled;
			videoOptions.SceneCut = SceneCut;
			videoOptions.Dedup = Dedup;
			videoOptions.DedupLevel = DedupLevel;
			videoOptions.DedupSmart = DedupSmart;
			videoOptions.DedupAnime = DedupAnime;
			videoOptions.DedupFps = DedupFps;
			videoOptions.DedupAlgo = DedupAlgo;
			videoOptions.DedupPhaseAlign = DedupPhaseAlign;
			videoOptions.DedupSadThr = DedupSadThr;
			videoOptions.DedupSsimThr = DedupSsimThr;
			videoOptions.DedupProtectSmallMotion = DedupProtectSmallMotion;
			videoOptions.DedupHi = DedupHi;
			videoOptions.DedupLo = DedupLo;
			videoOptions.DedupFrac = DedupFrac;
			videoOptions.DedupSceneThr = DedupSceneThr;
			videoOptions.Clarity = 0;
			videoOptions.Sharpen = 0;
			videoOptions.Unsharp = 0;
			videoOptions.Dehaze = 0;
			videoOptions.Detail = 0;
			videoOptions.Deblur = 0;
			return videoOptions;
		}
		videoOptions.Upscale = true;
		videoOptions.UpscaleScale = UpscaleScale;
		videoOptions.UpscalePlan = UpscalePlan;
		videoOptions.SourceInfo = SourceInfo;
		videoOptions.UpscaleModel = UpscaleModel;
		videoOptions.UpscaleTileSize = UpscaleTileSize;
		videoOptions.KeepAudio = KeepAudio;
		videoOptions.Interpolate = false;
		videoOptions.InterpFactor = 2;
		videoOptions.SceneCutEnabled = false;
		videoOptions.SceneCut = 0;
		videoOptions.Dedup = false;
		videoOptions.DedupLevel = 0;
		videoOptions.Clarity = Clarity;
		videoOptions.Sharpen = Sharpen;
		videoOptions.Unsharp = Unsharp;
		videoOptions.Dehaze = Dehaze;
		videoOptions.Detail = Detail;
		videoOptions.Deblur = Deblur;
		return videoOptions;
	}

	public string Describe()
	{
		string encoding = "";
		if (VideoCodec != 0) encoding += " · " + VideoExportEncoding.CodecName(VideoCodec);
		if (VideoBitrateKbps > 0) encoding += " · " + VideoExportEncoding.BitrateName(VideoBitrateKbps);
		if (VideoBitrateMode != 0) encoding += " · " + VideoExportEncoding.BitrateModeName(VideoBitrateMode);
		if (VideoExportEncoding.ClampKeyFrameSec(VideoKeyFrameSec) != 2)
			encoding += " · 关键帧间隔 " + VideoExportEncoding.KeyFrameSecName(VideoKeyFrameSec);
		if (Kind == VideoJobKind.Interpolate)
		{
			string dedup = (Dedup ? ("去除重复帧 " + (DedupLevel switch
			{
				0 => "智能检测/" + (DedupSmart switch { 1 => "激进", 2 => "保守", _ => "均衡" }),
				1 => "动漫模式/" + (DedupAnime switch { 1 => "去除一拍三", 2 => "去除一拍二与一拍三", 3 => "半拍二", 4 => "去除一拍四", _ => "去除一拍二" }),
				_ => DedupAlgo switch
				{
					1 => "手动-帧差+SSIM",
					2 => "手动-重复帧检测",
					3 => "手动-画面变化阈值",
					_ => $"手动 {DedupFps:0.##}fps"
				}
			})) : "去除重复帧 关");
			string engine;
			try
			{
				int num = ((InterpEngine >= 0) ? InterpEngine : AppSettings.InterpEngine);
				// 作业快照优先(逐任务选引擎/档位);只有快照是 -1 时才回退全局设置的摘要。
				engine = ((num == 1) ? ((AlhTier >= 0) ? ("ALH·" + AlhTierLabel(AlhTier)) : AlhFlowService.ConfigSummary()) : RifeService.ConfigSummary());
			}
			catch
			{
				engine = "引擎参数未知";
			}
			return $"{InterpFactor}x · {dedup} · 转场 {(SceneCutEnabled ? SceneCut.ToString() : "关")} · VFR {VfrMode} · 导出质量 {VideoExportQuality.Name(ExportQuality)}{encoding} · {engine} · 输出保持源分辨率与源时间轴";
		}
		if (Kind == VideoJobKind.MotionBlur)
			return $"{Blur} · 导出质量 {VideoExportQuality.Name(ExportQuality)}{encoding} · 保留原片分辨率与帧率";
		int modelIndex = ((UpscaleModel >= 0) ? UpscaleModel : UpscaleService.VideoModelIndex);
		string model = UpscaleService.VideoModel(modelIndex).Label;
		return $"{UpscaleService.ScaleLabel(UpscaleScale)} · 模型 {model} · 后处理 {UpscaleService.EnhanceStepCount(0, Clarity, Sharpen, Unsharp, Dehaze, Detail, Deblur)} 步 · VFR {VfrMode} · 导出质量 {VideoExportQuality.Name(ExportQuality)}{encoding} · 输出保持源帧率与源时间轴";
	}

	/// <summary>作业摘要里的 ALH 档位短名(和 AlhFlowService.TierName 同一套口径,这里只取引擎后的短标签)。</summary>
	private static string AlhTierLabel(int tier)
	{
		return Math.Clamp(tier, 0, 2) switch
		{
			0 => "Lite", 
			2 => "Pro", 
			_ => "标准", 
		};
	}

	private static double ClampDouble(double value, double min, double max, double fallback)
	{
		if (double.IsNaN(value) || double.IsInfinity(value))
		{
			return fallback;
		}
		return Math.Clamp(value, min, max);
	}
}

/// <summary>作业运行记录,同时作为历史持久化单元。</summary>
public sealed class VideoJob
{
	public string Id { get; set; } = "";

	public VideoJobSpec Spec { get; set; } = new VideoJobSpec();

	public int Attempt { get; set; } = 1;

	/// <summary>重试时记录原作业 Id,便于历史里串起来。</summary>
	public string RetryOfJobId { get; set; } = "";

	public VideoJobState State { get; set; }

	public int Progress { get; set; }

	public string Message { get; set; } = "";

	public string OutputPath { get; set; } = "";

	/// <summary>开跑时写入的引擎/模型/档位摘要,老日志和用户反馈里能直接看出跑了什么。</summary>
	public string OptionsNote { get; set; } = "";

	public string Error { get; set; } = "";

	public DateTime CreatedAt { get; set; }

	public DateTime StartedAt { get; set; }

	public DateTime FinishedAt { get; set; }

	public long ElapsedMs { get; set; }

	[JsonIgnore]
	public bool IsTerminal => ((State == VideoJobState.Completed) || (State == VideoJobState.Failed) || (State == VideoJobState.Canceled) || (State == VideoJobState.Interrupted));

	[JsonIgnore]
	public bool CanRetry => ((State == VideoJobState.Failed) || (State == VideoJobState.Canceled) || (State == VideoJobState.Interrupted));

	[JsonIgnore]
	public bool IsActive => ((State == VideoJobState.Queued) || (State == VideoJobState.Running) || (State == VideoJobState.Paused) || (State == VideoJobState.Canceling));

	[JsonIgnore]
	public string StateName => State switch
	{
		VideoJobState.Queued => "排队中",
		VideoJobState.Running => "处理中",
		VideoJobState.Paused => "已暂停",
		VideoJobState.Canceling => "取消中",
		VideoJobState.Canceled => "已取消",
		VideoJobState.Failed => "失败",
		VideoJobState.Completed => "完成",
		_ => "中断",
	};

	[JsonIgnore]
	public long LastProgressTick { get; set; }

	public VideoJob Clone()
	{
		VideoJob videoJob = (VideoJob)MemberwiseClone();
		videoJob.Spec = ((Spec == null) ? new VideoJobSpec() : Spec.Clone());
		return videoJob;
	}
}

public sealed class VideoJobHistoryFile
{
	public int SchemaVersion { get; set; } = VideoJobSpec.CurrentSchemaVersion;

	public List<VideoJob> Jobs { get; set; } = new List<VideoJob>();
}
