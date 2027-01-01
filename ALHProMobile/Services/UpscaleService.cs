using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Android.OS;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using SkiaSharp;

namespace ALHProMobile.Services;

internal sealed partial class VideoTileBuffer
{
	internal long GpuCompletedAt;
	internal double GpuCallMs;
	internal UpscaleService.UpscaleRunner? SelectedRunner;
}

public static class UpscaleService
{
	public sealed class UpscaleModel
	{
		public string Key { get; init; } = "";

		public string Label { get; init; } = "";

		public string NcnnParam { get; init; } = "";

		public string NcnnBin { get; init; } = "";

		public int NativeScale { get; init; } = 4;

		public string X2Param { get; init; } = "";

		// Video-only 4x network followed by bicubic reduction inside ncnn.
		public string VideoX2Param { get; init; } = "";

		public string X2Bin { get; init; } = "";

		public string X3Param { get; init; } = "";

		// Video-only 4x network followed by 0.75x bicubic reduction inside ncnn.
		public string VideoX3Param { get; init; } = "";

		public string X3Bin { get; init; } = "";

		/// <summary>模型输出是残差 Δ（加到最近邻 4× 的源图上），目前仅 Real-CUGAN up4x。</summary>
		public bool ResidualAdd { get; init; }

		/// <summary>模型输入每边预填充像素（reflect101），Real-CUGAN scale4 为 19。</summary>
		public int Prepad { get; init; }

		/// <summary>模型输入空间对齐粒度（例如 Real-CUGAN up3x 需 4 对齐，up2x/up4x 为 2 对齐）。</summary>
		public int Align { get; init; } = 1;

		public int X2Prepad { get; init; }

		public int X2Align { get; init; } = 1;

		public bool X2ResidualAdd { get; init; }

		public int X3Prepad { get; init; }

		public int X3Align { get; init; } = 1;

		public bool X3ResidualAdd { get; init; }

		/// <summary>模型专用分块输入上限；0 表示沿用设备 TileInput。</summary>
		public int TileInputCap { get; init; }

		public bool IsPlus => Key == "realesrgan-x4plus";
		public bool LargeWorkspace => ResidualAdd || IsPlus;
	}

	public sealed class UpscaleRunner
	{
		internal bool DeferredGpu, DeferredNpu;
		internal bool NeedsReselect => (DeferredGpu && NcnnCpu.CachedVulkanDeviceCount > 0)
			|| (DeferredNpu && NativeProbe.TryGetNpuSnapshot().Kind != NpuRuntimeKind.None);

		public string Note { get; init; } = "";

		public UpscaleModel Model { get; init; }

		public string NcnnParam { get; init; } = "";

		public string NcnnBin { get; init; } = "";

		public int NativeScale { get; init; } = 4;

		public int Prepad { get; init; }

		public int Align { get; init; } = 1;

		public bool ResidualAdd { get; init; }

		public bool UsesPaddedGraph => Prepad > 0 || Align > 1 || ResidualAdd;

		public bool UseGpu { get; set; }

		public bool UseNpu { get; set; }

		public int NpuTileSide { get; set; }

		internal string NpuCacheKey { get; init; } = "";

		public double ProbeMsPerMPix { get; set; }
		internal double AuxReferenceMs { get; set; }
		internal string TimingKey = "";
		internal InferenceCosts Costs;
		internal bool QualifiedFp16, QualifiedMixed;
		internal InferenceDevice Device => UseNpu ? InferenceDevice.Npu : UseGpu ? InferenceDevice.Gpu : InferenceDevice.Cpu;

		public bool GpuFp16 { get; set; } = true;

		public bool GpuMixed { get; set; }

		internal readonly AdrenoTilePolicy Latency = new();
	}

	private static readonly object _lock = new object();

	private static readonly InferenceHistory History = new(() =>
		Path.Combine(FileSystem.AppDataDirectory, "upscale_runtime_v1.txt"));

	// Pin the decision in the clip's scratch buffer. No frame-by-frame model
	// changes, redundant cache lookups, or CPU/GPU output mixing within a clip.
	private static UpscaleRunner SelectForInput(UpscaleRunner runner, VideoTileBuffer buffer,
		int w, int h, int gear, int scale)
	{
		if (runner.TimingKey.Length == 0 || AppSettings.InferenceBackend != InferenceBackendMode.Auto)
			return runner;
		var costs = runner.Costs.ForInput(w, h, runner.NpuTileSide, runner.Prepad, runner.Align);
		if (_gpuGateDead || _gateDead.ContainsKey(GateKey(runner.Model))) costs = costs with { Gpu = 0 };
		string key = InferenceHistory.Key(runner.TimingKey, w, h, gear, scale);
		buffer.Trial = History.Begin(key, runner.Device, costs);
		var choice = buffer.Trial.Device;
		JobMetrics.SetDevice(choice.ToString().ToUpperInvariant());
		if (choice == runner.Device) return runner;
		AppDebug.Log($"[自动优选] {runner.Model.Label} {w}×{h}，按实际尺寸和历史耗时由 {runner.Device} 调整为 {choice}");
		bool gpu = choice == InferenceDevice.Gpu;
		// A qualified graph may only run in its tested precision. Never mutate
		// the primary (which can also be leased by a parallel photo worker).
		return NewRunner(runner.Model, runner.NcnnParam, runner.NcnnBin, gpu, runner.QualifiedFp16,
			"按实帧表现选择", runner.NativeScale, runner.Prepad, runner.Align, runner.ResidualAdd,
			gpu && runner.QualifiedMixed, gpu ? runner.Costs.Gpu : runner.Costs.Cpu);
	}

	internal static void SaveTiming(VideoTileBuffer? buffer)
	{
		if (buffer?.Trial is { Count: > 0 } trial && History.Commit(trial))
			AppDebug.LogD($"[超分实测] {trial.Device}，有效样本 {trial.Count}，近期中位 {trial.Median():0.#} ms/MPix");
	}

	public static readonly UpscaleModel[] ModelList = new UpscaleModel[]
	{
		new UpscaleModel
		{
			Key = "general-x4v3",
			Label = "通用 general-x4v3",
			NcnnParam = "models/upx/realesr_general_x4v3.ncnn.param",
			VideoX2Param = "models/upx/realesr_general_x4v3_video_x2.ncnn.param",
			VideoX3Param = "models/upx/realesr_general_x4v3_video_x3.ncnn.param",
			NcnnBin = "models/upx/realesr_general_x4v3.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "animevideov3",
			Label = "动漫/视频 animevideov3",
			NcnnParam = "models/upx/realesr_animevideov3_x4.ncnn.param",
			NcnnBin = "models/upx/realesr_animevideov3_x4.ncnn.bin",
			X2Param = "models/upx/realesr_animevideov3_x2.ncnn.param",
			X2Bin = "models/upx/realesr_animevideov3_x4.ncnn.bin",
			X3Param = "models/upx/realesr_animevideov3_x3.ncnn.param",
			X3Bin = "models/upx/realesr_animevideov3_x4.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "lsdir-r3",
			Label = "细节 4xLSDIRCompactR3",
			NcnnParam = "models/upx/lsdir_compact_r3_x4.ncnn.param",
			VideoX2Param = "models/upx/lsdir_compact_r3_video_x2.ncnn.param",
			VideoX3Param = "models/upx/lsdir_compact_r3_video_x3.ncnn.param",
			NcnnBin = "models/upx/lsdir_compact_r3_x4.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "cugan-up4x-denoise3x",
			Label = "降噪修复 Real-CUGAN denoise3x",
			NcnnParam = "models/upx/realesr_cugan_up4x_denoise3x.ncnn.param",
			NcnnBin = "models/upx/realesr_cugan_up4x_denoise3x.ncnn.bin",
			X2Param = "models/upx/realesr_cugan_up2x_denoise3x.ncnn.param",
			X2Bin = "models/upx/realesr_cugan_up2x_denoise3x.ncnn.bin",
			X2Prepad = 18,
			X2Align = 2,
			X2ResidualAdd = false,
			X3Param = "models/upx/realesr_cugan_up3x_denoise3x.ncnn.param",
			X3Bin = "models/upx/realesr_cugan_up3x_denoise3x.ncnn.bin",
			X3Prepad = 14,
			X3Align = 4,
			X3ResidualAdd = false,
			ResidualAdd = true,
			Prepad = 19,
			Align = 2,
			TileInputCap = 384
		},
		// Append only: stored photoModel indices 0..3 identify existing models.
		new UpscaleModel
		{
			Key = "realesrgan-x4plus",
			Label = "Real-ESRGAN x4plus",
			NcnnParam = "models/upx/realesrgan-x4plus.param",
			NcnnBin = "models/upx/realesrgan-x4plus.bin",
			TileInputCap = 192
		},
		new UpscaleModel
		{
			Key = "artcnn-c4f32-ds",
			Label = "动漫轻量 ArtCNN C4F32_DS",
			NcnnParam = "models/upx/artcnn_c4f32_ds_x4.ncnn.param",
			NcnnBin = "models/upx/artcnn_c4f32_ds_x4.ncnn.bin",
			X2Param = "models/upx/artcnn_c4f32_ds_x2.ncnn.param",
			X2Bin = "models/upx/artcnn_c4f32_ds_x2.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "nomosuni-span",
			Label = "写实 NomosUni SPAN",
			NcnnParam = "models/upx/nomosuni_span_x4.ncnn.param",
			NcnnBin = "models/upx/nomosuni_span_x4.ncnn.bin",
			X2Param = "models/upx/nomosuni_span_x2.ncnn.param",
			X2Bin = "models/upx/nomosuni_span_x2.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "nomosuni-compact",
			Label = "实拍 2xNomosUni Compact",
			NativeScale = 2,
			NcnnParam = "models/upx/nomosuni_compact_x2.ncnn.param",
			NcnnBin = "models/upx/nomosuni_compact_x2.ncnn.bin",
			X2Param = "models/upx/nomosuni_compact_x2.ncnn.param",
			X2Bin = "models/upx/nomosuni_compact_x2.ncnn.bin"
		}
	};

	public static int MaxPhotoModelIndex => ModelList.Length - 1;

	private static UpscaleRunner? _runner;

	private static UpscaleRunner? _runnerX2;

	private static UpscaleRunner? _runnerX3;

	private static string _runnerKey = "";

	private static string _runnerX2Key = "";

	private static string _runnerX3Key = "";

	private static UpscaleRunner? _gpuAuxRunner;

	private static UpscaleRunner? _gpuAuxRunnerX2;

	private static UpscaleRunner? _gpuAuxRunnerX3;

	private static string _gpuAuxRunnerKey = "";

	private static string _gpuAuxRunnerX2Key = "";

	private static string _gpuAuxRunnerX3Key = "";

	private static readonly SemaphoreSlim _runnerGate = new SemaphoreSlim(1, 1);

	private static readonly List<NcnnNet> _retired = new List<NcnnNet>();

	private static readonly List<NpuNet> _retiredNpu = new List<NpuNet>();

	private static readonly Queue<(int backend, string model, int w, int h)> _netOrder = new Queue<(int, string, int, int)>();

	private static readonly Queue<(string model, int w, int h, int gear)> _npuNetOrder = new Queue<(string, int, int, int)>();

	private const int MaxCachedNets = 4;
	private const int MaxCachedNpuNets = 2;
	private static bool _compactCache;
	private static (int W, int H) _cpuPoolShape;

	private static readonly Dictionary<(int backend, string model, int w, int h), NcnnNet> _ncnnNets = new Dictionary<(int, string, int, int), NcnnNet>();

	private static readonly Dictionary<(string model, int w, int h, int gear), NpuNet> _npuNets = new Dictionary<(string, int, int, int), NpuNet>();

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _gateDead = new();

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _npuGateDead = new();

	private static volatile bool _gpuGateDead;

	private static int _inFlight;

	// 增强参数“强度”诊断每套配置只写一次；此前 Enhance 每帧都会重复写，长视频放大成百上千倍日志。
	private static readonly object _enhanceLogLock = new object();

	private static bool _enhanceLogSeen;

	private static ulong _enhanceLogKey;

	private static bool _pendingReset;

	public const int NativeScale = 4;

	public const int MaxInputSide = PhotoSizePolicy.MaxSide;

	public const int MaxOutputSide = PhotoSizePolicy.MaxSide;

	public const long ComposeBudgetBytes = PhotoSizePolicy.MaxBytes;

	public const int VideoMaxSourceSide = VideoUpscalePolicy.MaxInputSide;

	public static UpscaleModel Current => ModelList[Math.Clamp(AppSettings.UpscaleModel, 0, ModelList.Length - 1)];

	public static int VideoModelIndex => AppSettings.VideoModel;

	internal static UpscaleModel VideoModel(int id) => ModelList[VideoUpscalePolicy.ModelIndex(id)];

	public static bool EnhanceParallel { get; set; } = System.Environment.ProcessorCount >= 4;

	private static int BackendSlot(bool useGpu, bool gpuFp16)
	{
		if (!useGpu)
		{
			return 0;
		}
		if (!gpuFp16)
		{
			return 2;
		}
		return 1;
	}

	private static string GateKey(UpscaleModel model)
	{
		return $"{model.Key}|{Build.Hardware}|{Build.Model}|{Build.VERSION.SdkInt}";
	}

	private static string NpuGateKey(UpscaleModel model, string variant)
	{
		return $"{GateKey(model)}|{variant}";
	}

	public static bool HasNpuFailure => !_npuGateDead.IsEmpty;
	internal const double GpuSpeedupThreshold = 1.08;

	internal const double VideoGpuSpeedupThreshold = 0.98;

	private const string BackendCacheHeader = "ALHUPX6";
	private const string CpuThreadCacheHeader = "ALHTHR2";
	private const int MaxCpuThreadCacheEntries = 16;
	private static bool _cpuThreadCacheLoaded;
	private static readonly Dictionary<string, int> _cpuThreadCache = new Dictionary<string, int>();
	private static readonly object _cpuThreadCacheLock = new object();

	private static readonly float[] ByteToFloat01 = BuildByteToFloat01();

	private static float[] BuildByteToFloat01()
	{
		float[] lut = new float[256];
		for (int i = 0; i < 256; i++)
		{
			lut[i] = (float)i / 255f;
		}
		return lut;
	}

	internal static int GpuProbeSide(bool isPlus, bool residual, bool video, double scale, long ramMb, bool is64Bit, int tileCap, AdrenoClass adreno, long? available)
	{
		if (isPlus)
		{
			return 49;
		}
		if (video && !residual && ramMb >= 6000 && is64Bit)
		{
			int side = 384;
			if (tileCap > 0)
			{
				side = Math.Min(side, tileCap);
			}
			if (adreno != AdrenoClass.Other)
			{
				side = Math.Min(side, AdrenoTilePolicy.Cap(adreno, side, scale > 2.0, false, available));
			}
			return Math.Max(256, side);
		}
		return 256;
	}

	private sealed class BackendCacheEntry
	{
		public bool GpuTested { get; set; }
		public string Key { get; set; } = "";

		public bool UseGpu { get; set; }

		public bool UseNpu { get; set; }

		public int NpuTileSide { get; set; }

		public double ProbeMsPerMPix { get; set; }

		public bool GpuFp16 { get; set; } = true;

		public bool GpuMixed { get; set; }

		public string Note { get; set; } = "";

		public double CpuMs { get; set; }

		public double GpuMs { get; set; }

		public string SavedAt { get; set; } = "";
	}

	// A failed GPU probe says nothing about a later driver session. Retry it
	// after a day, or immediately when the user explicitly asks for GPU.
	private static bool RetryFailedGpuProbe(BackendCacheEntry entry, DateTime utcNow, bool explicitGpu)
	{
		if (entry.UseGpu || entry.GpuMs > 0.0) return false;
		if (explicitGpu) return true;
		if (!DateTime.TryParse(entry.SavedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime saved))
		{
			return true;
		}
		TimeSpan age = utcNow - saved.ToUniversalTime();
		return age < TimeSpan.Zero || age >= TimeSpan.FromHours(24);
	}

	private static string FormatGflops(double flops, double ms)
	{
		if (flops <= 0.0 || ms <= 0.0 || double.IsNaN(ms) || double.IsInfinity(ms))
		{
			return "";
		}
		return $" ≈ {(flops / (ms / 1000.0) / 1000000000.0):0.0} GFLOPS";
	}

	private static double EstimateProbeFlops(string paramPath, int side)
	{
		try
		{
			double macsPerPixel = 0.0;
			foreach (string line in File.ReadLines(paramPath))
			{
				string[] parts = line.Split(new char[2] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
				if (parts.Length < 5 || parts[0] != "Convolution")
				{
					continue;
				}
				for (int i = 4; i < parts.Length; i++)
				{
					if (parts[i].StartsWith("6=", StringComparison.Ordinal))
					{
						if (double.TryParse(parts[i].Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out double weightSize))
						{
							macsPerPixel += weightSize;
						}
						break;
					}
				}
			}
			if (macsPerPixel > 0.0)
			{
				return 2.0 * macsPerPixel * (double)side * (double)side;
			}
		}
		catch
		{
		}
		return 0.0;
	}

	private static double MeasureProbeMs(NcnnNet net, float[] input, int side, int runs, CancellationToken ct)
	{
		if (runs < 1)
		{
			runs = 1;
		}
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < runs; i++)
		{
			ct.ThrowIfCancellationRequested();
			ProbeForward(net, input, side);
		}
		sw.Stop();
		return sw.Elapsed.TotalMilliseconds / (double)runs;
	}

	private static string ComputeFileFingerprint(string path)
	{
		try
		{
			FileInfo fileInfo = new FileInfo(path);
			if (!fileInfo.Exists)
			{
				return "missing";
			}
			using (FileStream stream = File.OpenRead(path))
			using (SHA256 sha = SHA256.Create())
			{
				return fileInfo.Length + ":" + Convert.ToHexString(sha.ComputeHash(stream));
			}
		}
		catch
		{
			try
			{
				FileInfo fileInfo2 = new FileInfo(path);
				return fileInfo2.Exists ? (fileInfo2.Length + ":" + fileInfo2.LastWriteTimeUtc.Ticks) : "missing";
			}
			catch
			{
				return "?";
			}
		}
	}

	private static string TryGetNcnnLibFingerprint()
	{
		try
		{
			Android.Content.Context context = Android.App.Application.Context;
			string dir = context?.ApplicationInfo?.NativeLibraryDir;
			if (!string.IsNullOrEmpty(dir))
			{
				FileInfo fileInfo = new FileInfo(Path.Combine(dir, "libncnn.so"));
				if (fileInfo.Exists)
				{
					return fileInfo.Length + ":" + fileInfo.LastWriteTimeUtc.Ticks;
				}
			}
		}
		catch
		{
		}
		return "ncnn";
	}

	private static int SafeVulkanDeviceCount(CancellationToken ct = default)
	{
		try
		{
			return NcnnCpu.VulkanDeviceCount(ct);
		}
		catch (System.OperationCanceledException) { throw; }
		catch
		{
			return -1;
		}
	}

	private static string BuildBackendCacheKey(UpscaleModel model, bool useX2, bool useX3, bool gpuEnabled, int deviceCount, string paramFingerprint, string binFingerprint, bool forceAutoMode = false)
	{
		string abi = "?";
		try
		{
			if (Build.SupportedAbis != null && Build.SupportedAbis.Count > 0 && !string.IsNullOrEmpty(Build.SupportedAbis[0]))
			{
				abi = Build.SupportedAbis[0];
			}
			else
			{
				abi = RuntimeInformation.ProcessArchitecture.ToString();
			}
		}
		catch
		{
		}
		string soc = "";
		try
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(31))
			{
				soc = (Build.SocManufacturer + " " + Build.SocModel).Trim();
			}
		}
		catch
		{
		}
		string appVersion = "?";
		try
		{
			appVersion = AppInfo.Current.VersionString + "+" + AppInfo.Current.BuildString;
		}
		catch
		{
		}
		StringBuilder sb = new StringBuilder();
		sb.Append("cache=").Append(BackendCacheHeader).Append('|');
		sb.Append("app=").Append(appVersion).Append('|');
		sb.Append("dev=").Append(Build.Manufacturer).Append('/').Append(Build.Model).Append('/').Append(Build.Device).Append('/').Append(Build.Hardware).Append('|');
		sb.Append("soc=").Append(soc).Append('|');
		sb.Append("sdk=").Append((int)Build.VERSION.SdkInt).Append('/').Append(Build.VERSION.Release).Append('|');
		sb.Append("abi=").Append(abi).Append('|');
		sb.Append("ncnn=").Append(TryGetNcnnLibFingerprint()).Append('|');
		sb.Append("nvk=").Append(gpuEnabled ? deviceCount.ToString() : "off").Append('|');
		sb.Append("model=").Append(model.Key).Append(useX2 ? "#x2" : useX3 ? "#x3" : "#native").Append('|');
		sb.Append("param=").Append(paramFingerprint).Append('|');
		sb.Append("bin=").Append(binFingerprint).Append('|');
		sb.Append("thr=").Append(DeviceCapabilities.NcnnThreads).Append('/').Append("big=").Append(DeviceCapabilities.Tier.BigCores).Append('|');
		InferenceBackendMode backendMode = forceAutoMode ? InferenceBackendMode.Auto : AppSettings.InferenceBackend;
		string modeName = backendMode == InferenceBackendMode.Gpu ? "gpu" : ((backendMode == InferenceBackendMode.Cpu) ? "cpu" : "auto");
		sb.Append("mode=").Append(gpuEnabled ? modeName : "cpu");
		return sb.ToString();
	}

	private static string BackendCachePath()
	{
		return Path.Combine(FileSystem.AppDataDirectory, "upscale_backend_cache.txt");
	}

	private static BackendCacheEntry LoadBackendCache(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}
		try
		{
			string path = BackendCachePath();
			if (!File.Exists(path))
			{
				return null;
			}
			string[] lines = File.ReadAllLines(path, Encoding.UTF8);
			if (lines.Length == 0 || lines[0] != BackendCacheHeader)
			{
				return null;
			}
			for (int i = 1; i < lines.Length; i++)
			{
				string[] parts = lines[i].Split('\t');
				if (parts.Length < 8 || parts[7] != "end")
				{
					continue;
				}
				string storedKey;
				try
				{
					storedKey = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
				}
				catch
				{
					continue;
				}
				if (!string.Equals(storedKey, key, StringComparison.Ordinal))
				{
					continue;
				}
				bool mixed = parts[2] == "mixed";
				bool fp16 = mixed;
				if (!bool.TryParse(parts[1], out bool useGpu) || (!mixed && !bool.TryParse(parts[2], out fp16)))
				{
					continue;
				}
				if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double cpuMs) || !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double gpuMs) ||
					!double.IsFinite(cpuMs) || !double.IsFinite(gpuMs) || cpuMs < 0 || gpuMs < 0 || (useGpu && gpuMs == 0))
				{
					continue;
				}
				string note;
				try
				{
					note = Encoding.UTF8.GetString(Convert.FromBase64String(parts[5]));
				}
				catch
				{
					continue;
				}
				if (string.IsNullOrEmpty(note))
				{
					continue;
				}
				return new BackendCacheEntry
				{
					Key = key,
					GpuTested = useGpu || (parts.Length > 8 && parts[8] == "tested"),
					UseGpu = useGpu,
					GpuFp16 = fp16,
					GpuMixed = mixed,
					Note = note,
					CpuMs = cpuMs,
					GpuMs = gpuMs,
					SavedAt = parts[6]
				};
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("超分后端缓存读取失败(忽略): " + ex.GetType().Name);
		}
		return null;
	}

	private static void SaveBackendCacheEntry(string key, bool useGpu, bool gpuFp16, string note, double cpuMs, double gpuMs, string reason, bool mixed = false)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}
		try
		{
			string savedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
			string newLine = string.Join("\t", new string[8]
			{
				Convert.ToBase64String(Encoding.UTF8.GetBytes(key)),
				useGpu ? "True" : "False",
				mixed ? "mixed" : gpuFp16 ? "True" : "False",
				cpuMs.ToString("R", CultureInfo.InvariantCulture),
				gpuMs.ToString("R", CultureInfo.InvariantCulture),
				Convert.ToBase64String(Encoding.UTF8.GetBytes(note ?? "")),
				savedAt,
				"end"
			});
			// Older CPU wins did not preserve the tested GPU precision.
			if (gpuMs > 0 && cpuMs > 0) newLine += "\ttested";
			string path = BackendCachePath();
			List<string> oldLines = new List<string>();
			try
			{
				if (File.Exists(path))
				{
					string[] old = File.ReadAllLines(path, Encoding.UTF8);
					if (old.Length > 0 && old[0] == BackendCacheHeader)
					{
						for (int i = 1; i < old.Length && oldLines.Count < 11; i++)
						{
							string[] parts = old[i].Split('\t');
							if (parts.Length < 8 || parts[7] != "end")
							{
								continue;
							}
							string oldKey;
							try
							{
								oldKey = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
							}
							catch
							{
								continue;
							}
							if (!string.Equals(oldKey, key, StringComparison.Ordinal))
							{
								oldLines.Add(old[i]);
							}
						}
					}
				}
			}
			catch
			{
			}
			List<string> lines = new List<string>();
			lines.Add(BackendCacheHeader);
			lines.Add(newLine);
			lines.AddRange(oldLines);
			string dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			string tmp = path + ".tmp";
			File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
			File.Move(tmp, path, overwrite: true);
			AppDebug.LogD($"[超分后端缓存] 选择 {(useGpu ? "GPU" : "CPU")}，依据 {reason}");
		}
		catch (Exception ex)
		{
			AppDebug.LogD("超分后端缓存写入失败(忽略): " + ex.GetType().Name);
		}
	}


	internal static async Task<UpscaleRunner> PrewarmPrimaryPhotoRunnerAsync(double scale, int modelIndex, CancellationToken ct)
	{
		double clampedScale = ClampModelScale(scale, modelIndex, video: false);
		return await GetRunnerAsync(clampedScale, modelIndex, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	internal static async Task<bool> PrewarmVideoRunnerUsesNpuAsync(VideoUpscalePlan target, int modelIndex, CancellationToken ct, VideoTileBuffer buffer, int videoTileSize)
	{
		double runnerScale = target.UseX2 ? 2.0 : target.UseX3 ? 3.0 : 4.0;
		var runner = await GetRunnerAsync(runnerScale, modelIndex, ct, video: true, videoTileSize: videoTileSize).ConfigureAwait(continueOnCapturedContext: false);
		buffer.SelectedRunner = SelectForInput(runner, buffer, target.SourceW, target.SourceH, JobThrottle.ActiveGear,
			(int)runnerScale);
		return buffer.SelectedRunner.UseNpu;
	}

	internal static async Task<UpscaleRunner?> TryGetAuxGpuRunnerAsync(double scale, int modelIndex, CancellationToken ct, bool preferNative4x = false, double npuMsPerMPix = 0)
	{
		try
		{
			if (AppSettings.InferenceBackend == InferenceBackendMode.Cpu || NcnnCpu.IsEmulatorVulkanBlocked)
			{
				return null;
			}
			double clampedScale = ClampModelScale(scale, modelIndex, video: false);
			UpscaleModel model = ModelList[Math.Clamp((modelIndex < 0) ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
			if (_gateDead.ContainsKey(GateKey(model)))
			{
				return null;
			}
			UpscaleRunner candidate = await GetRunnerAsync(clampedScale, modelIndex, ct, preferNative4x: preferNative4x, video: false, gpuOnly: true).ConfigureAwait(continueOnCapturedContext: false);
			if (!candidate.UseGpu)
			{
				return null;
			}
			if (!HybridAcceleratorPolicy.AllowAuxGpu(npuMsPerMPix, candidate.ProbeMsPerMPix))
			{
				AppDebug.Log($"[异构并行] GPU({candidate.ProbeMsPerMPix:0.#} ms/MPix) 与 NPU({npuMsPerMPix:0.#} ms/MPix) 测速无效或性能差距过大，采用单引擎");
				return null;
			}
			return candidate;
		}
		catch (System.OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			AppDebug.LogD($"异构并行辅助 GPU 探针跳过({ex.GetType().Name})");
			return null;
		}
	}

	private static async Task<UpscaleRunner> GetRunnerAsync(double scale, int modelIndex = -1, CancellationToken ct = default(CancellationToken), bool preferNative4x = false, bool video = false, bool gpuOnly = false, int videoTileSize = 0)
	{
		NativeProbe.RequireNcnn();
		await _runnerGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			ct.ThrowIfCancellationRequested();
			UpscaleModel model = video ? VideoModel(modelIndex < 0 ? VideoModelIndex : modelIndex)
				: ModelList[Math.Clamp((modelIndex < 0) ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
			// The convolution trunk still runs on every original pixel. For
			// video only, finish the 2x/3x bicubic reduction inside ncnn, before
			// copying the tensor to managed memory or creating a 4x tile bitmap.
			bool reduceForVideoX2 = video && model.VideoX2Param.Length > 0 && Math.Abs(scale - 2.0) < 1E-06;
			bool reduceForVideoX3 = video && model.VideoX3Param.Length > 0 && Math.Abs(scale - 3.0) < 1E-06;
			bool useX2 = reduceForVideoX2 || (!preferNative4x && Math.Abs(scale - 2.0) < 1E-06 && model.X2Param.Length > 0);
			bool useX3 = !useX2 && (reduceForVideoX3 || (!preferNative4x && Math.Abs(scale - 3.0) < 1E-06 && model.X3Param.Length > 0));
			string runnerKey = $"{model.Key}|{(video ? "video" : "photo")}|{AppSettings.InferenceBackend}|{(video ? JobThrottle.ActiveGear : AppSettings.PerfGear)}";
			if (video) runnerKey += $"|tile={InferenceMemoryPolicy.VideoTileSize(videoTileSize)}";
			string timingBase = "";
			BackendCacheEntry? qualified = null;
			double npuCpuCost = 0;
			int probeSide = 0;
			bool deferGpu = false, deferNpu = false;
			if (gpuOnly)
			{
				if (useX2)
				{
					if (_gpuAuxRunnerX2 != null && _gpuAuxRunnerX2Key == model.Key && _gpuAuxRunnerX2.UseGpu) return _gpuAuxRunnerX2;
				}
				else if (useX3)
				{
					if (_gpuAuxRunnerX3 != null && _gpuAuxRunnerX3Key == model.Key && _gpuAuxRunnerX3.UseGpu) return _gpuAuxRunnerX3;
				}
				else if (_gpuAuxRunner != null && _gpuAuxRunnerKey == model.Key && _gpuAuxRunner.UseGpu)
				{
					return _gpuAuxRunner;
				}
			}
			else if (useX2)
			{
				if (_runnerX2 != null && _runnerX2Key == runnerKey && !_runnerX2.NeedsReselect)
				{
					return _runnerX2;
				}
			}
			else if (useX3)
			{
				if (_runnerX3 != null && _runnerX3Key == runnerKey && !_runnerX3.NeedsReselect)
				{
					return _runnerX3;
				}
			}
			else if (_runner != null && _runnerKey == runnerKey && !_runner.NeedsReselect)
			{
				return _runner;
			}
			// P0-1: 模型 Ensure/建 Net/CPU+GPU 探针/实测全部放到线程池；调用方在 UI 线程 await 也不会同步内联冻结主线程。
			return await Task.Run(() => BuildRunnerAsync(), ct).ConfigureAwait(continueOnCapturedContext: false);

			UpscaleRunner Save(UpscaleRunner r)
			{
				if (gpuOnly)
				{
					if (r.UseGpu)
					{
						string auxPrecision = r.GpuMixed ? "Vulkan FP16/FP32" : r.GpuFp16 ? "Vulkan FP16" : "Vulkan FP32";
						AppDebug.Log($"[超分辅助 GPU] {model.Label}，{auxPrecision}，模型倍率 {r.NativeScale}×");
						if (useX2) { _gpuAuxRunnerX2 = r; _gpuAuxRunnerX2Key = model.Key; }
						else if (useX3) { _gpuAuxRunnerX3 = r; _gpuAuxRunnerX3Key = model.Key; }
						else { _gpuAuxRunner = r; _gpuAuxRunnerKey = model.Key; }
					}
					return r;
				}
				// Reconsider a fallback only between jobs, after a late driver succeeds.
				r.DeferredGpu = deferGpu;
				r.DeferredNpu = deferNpu;
				if (timingBase.Length > 0)
				{
					bool validGpu = qualified is { GpuTested: true, GpuMs: > 0 } && !_gpuGateDead;
					double cpu = qualified is { CpuMs: > 0 } ? BackendProbePolicy.MsPerMPix(qualified.CpuMs, probeSide) : npuCpuCost;
					double vulkan = validGpu ? BackendProbePolicy.MsPerMPix(qualified.GpuMs, probeSide) : 0;
					r.Costs = new InferenceCosts(cpu, vulkan, r.UseNpu ? r.ProbeMsPerMPix : 0);
					r.QualifiedFp16 = validGpu && qualified.GpuFp16;
					r.QualifiedMixed = validGpu && qualified.GpuMixed;
					r.TimingKey = $"{timingBase}|gpu={validGpu}/{r.QualifiedFp16}/{r.QualifiedMixed}";
				}
				JobMetrics.SetDevice(r.UseNpu ? "NPU" : r.UseGpu ? "GPU" : "CPU");
				string precision = r.UseNpu ? $"{NativeProbe.ActiveNpuLabel}({r.NpuTileSide}×{r.NpuTileSide})" : !r.UseGpu ? "CPU" : r.GpuMixed ? "Vulkan FP16/FP32" : r.GpuFp16 ? "Vulkan FP16" : "Vulkan FP32";
				AppDebug.Log($"[超分] {model.Label}，{precision}，模型倍率 {r.NativeScale}×");
				if (useX2)
				{
					_runnerX2 = r;
					_runnerX2Key = runnerKey;
				}
				else if (useX3)
				{
					_runnerX3 = r;
					_runnerX3Key = runnerKey;
				}
				else
				{
					_runner = r;
					_runnerKey = runnerKey;
				}
				return r;
			}

			async Task<UpscaleRunner> BuildRunnerAsync()
			{
				InferenceBackendMode backendMode = AppSettings.InferenceBackend;
				bool manualNpu = !gpuOnly && backendMode == InferenceBackendMode.Npu;
				bool tryNpu = !gpuOnly && (backendMode == InferenceBackendMode.Auto || manualNpu);
				bool gpu = backendMode != InferenceBackendMode.Cpu;
				bool manualGpu = !gpuOnly && backendMode == InferenceBackendMode.Gpu;
				bool emulatorBlocked = (gpu || tryNpu) && NcnnCpu.IsEmulatorVulkanBlocked;
				if (emulatorBlocked)
				{
					AppDebug.LogD("[推理环境] Android 模拟器，使用 CPU");
				}
				bool gateForcedCpu = false;
				bool fallbackFromManualNpu = false;
				bool adreno = !emulatorBlocked && DeviceCapabilities.Adreno != AdrenoClass.Other;
				bool watchDriver = adreno || (!emulatorBlocked && gpu && DeviceCapabilities.Mali != MaliClass.Other);
				string npuVariant = useX2 ? "#x2" : useX3 ? "#x3" : "#native";
				string npuGateKey = NpuGateKey(model, npuVariant);
				if (tryNpu && !emulatorBlocked && !manualNpu && UpscaleNpuWatch.CheckBlocked(model.Key, out bool newlyRecovered))
				{
					tryNpu = false;
					_npuGateDead[npuGateKey] = "上次 NPU 编译/推理中断";
					if (newlyRecovered)
						AppDebug.Log("上次超分在等待 NPU 时中断，本版本自动模式已停用 NPU（可在设置中重置推理测速缓存后重试），改用 GPU/CPU。");
					else
						AppDebug.LogD("本版本 NPU 曾发生异常中断，自动模式跳过 NPU，改用 GPU/CPU");
				}
				if (tryNpu && _npuGateDead.TryGetValue(npuGateKey, out string npuDeadWhy))
				{
					tryNpu = false;
					if (manualNpu) fallbackFromManualNpu = true;
					AppDebug.LogD($"超分 NPU 本会话已停用({model.Key}{npuVariant}: {npuDeadWhy})，改走 GPU/CPU");
				}
				int deviceCount = 0;
				bool hasVulkan = false;
				void PrepareVulkan()
				{
					if (!gpu) return;
					if (!manualGpu && UpscaleGpuWatch.Recover(model.Key))
					{
						_gateDead[GateKey(model)] = "上次 GPU 推理失败或中断，本次自动模式跳过 GPU";
						_gpuGateDead = true;
					}
					if (_gateDead.TryGetValue(GateKey(model), out string value))
					{
						AppDebug.Log("超分 GPU 已停用，切换 CPU(" + value.Split('\n')[0] + ")");
						gpu = false;
						gateForcedCpu = true;
						return;
					}
					deviceCount = emulatorBlocked ? 0 : SafeVulkanDeviceCount(ct);
					hasVulkan = deviceCount > 0;
					deferGpu = deviceCount < 0;
				}
				NcnnNet? reusedCpuNet = null;
				int reusedCpuSide = 0;
				float[]? reusedCpuOut = null;
				NpuNet? pendingNpuNet = null;
				UpscaleRunner? pendingNpuRunner = null;
				string pendingNpuCacheKey = "";
				string pendingNpuNote = "";
				double pendingNpuCpuMs = 0.0;
				double pendingNpuAvgMs = 0.0;
				int pendingNpuSide = 0;
				int pendingNpuGear = 2;
				try
				{
					string paramAsset = reduceForVideoX2 ? model.VideoX2Param : useX2 ? model.X2Param
						: reduceForVideoX3 ? model.VideoX3Param : useX3 ? model.X3Param : model.NcnnParam;
					string binAsset = useX2 && !reduceForVideoX2 ? model.X2Bin
						: useX3 && !reduceForVideoX3 ? model.X3Bin : model.NcnnBin;
					string ncnnParam = await MobileModels.EnsureAsync(paramAsset).ConfigureAwait(continueOnCapturedContext: false);
					string text = await MobileModels.EnsureAsync(binAsset).ConfigureAwait(continueOnCapturedContext: false);
					ct.ThrowIfCancellationRequested();
					int nativeScale = useX2 ? 2 : useX3 ? 3 : model.NativeScale;
					int variantPrepad = useX2 ? model.X2Prepad : useX3 ? model.X3Prepad : model.Prepad;
					int variantAlign = Math.Max(1, useX2 ? model.X2Align : useX3 ? model.X3Align : model.Align);
					bool variantResidual = useX2 ? model.X2ResidualAdd : useX3 ? model.X3ResidualAdd : model.ResidualAdd;
					AppDebug.LogModelFiles("超分 " + model.Label + "(ncnn)", ncnnParam, text);
					// 预先算出 GPU 探针边长，便于在 NPU 探针阶段复用已有 ALHUPX6 测速结论并避免重复建 CPU 网。
					long? probeFree = null;
					try { probeFree = MemoryGuard.AvailableBytes(refresh: true); } catch { }
					static int AlignPaddedSide(int desired, int prepad, int align)
					{
						if (align <= 1) return desired;
						int inner = Math.Max(align, desired - prepad * 2);
						int alignedInner = ((inner + align - 1) / align) * align;
						return prepad * 2 + alignedInner;
					}
					int num = AlignPaddedSide(
						GpuProbeSide(model.IsPlus, model.ResidualAdd, video, scale, DeviceCapabilities.Tier.RamMB, System.Environment.Is64BitProcess, model.TileInputCap, DeviceCapabilities.Adreno, probeFree),
						variantPrepad, variantAlign);
					// 手选 NPU 成功时不消费 GPU 中断记录，也不需要预读 GPU 测速缓存。
					if (!manualNpu) PrepareVulkan();
					if (gpuOnly && !hasVulkan) throw new InvalidOperationException("辅助 Vulkan 不可用");
					string probeSuffix = $"|video={video}|side={num}";
					string autoCacheKey = "";
					// Each backend uses the same immutable model files for this
					// selection. Hash once, including when a manual route falls back.
					bool needFingerprint = !gateForcedCpu || tryNpu;
					string paramFingerprint = needFingerprint ? ComputeFileFingerprint(ncnnParam) : "";
					string binFingerprint = needFingerprint ? ComputeFileFingerprint(text) : "";
					ct.ThrowIfCancellationRequested();
					if (!gateForcedCpu && !manualNpu)
					{
						try
						{
							using var watch = gpu && watchDriver ? new UpscaleGpuWatch(model.Key) : null;
							autoCacheKey = BuildBackendCacheKey(model, useX2, useX3, gpu, deviceCount, paramFingerprint, binFingerprint, forceAutoMode: true) + probeSuffix;
						}
						catch (Exception exCacheKey)
						{
							AppDebug.LogD("超分后端缓存 key 生成失败(忽略): " + exCacheKey.GetType().Name);
						}
					}
					double cachedGpuMsPerMPix = 0.0;
					if (!gpuOnly && backendMode == InferenceBackendMode.Auto)
					{
						timingBase = autoCacheKey;
						probeSide = num;
					}
					BackendCacheEntry? preCached = null;
					if (autoCacheKey.Length > 0)
					{
						preCached = LoadBackendCache(autoCacheKey);
						if (hasVulkan && preCached != null && preCached.GpuTested && preCached.GpuMs > 0.0)
						{
							qualified = preCached;
							if (preCached.UseGpu) cachedGpuMsPerMPix = BackendProbePolicy.MsPerMPix(preCached.GpuMs, num);
							if (!double.IsFinite(cachedGpuMsPerMPix)) cachedGpuMsPerMPix = 0.0;
						}
					}
					// NPU（高通 QNN HTP / 联发科天玑 LiteRT / Google Tensor LiteRT / NNAPI 硬件加速器）探测与缓存（独立于 ALHUPX6，覆盖全部 8 款内置超分模型）
					bool probeNpu = tryNpu && !emulatorBlocked && NpuPolicy.IsSupportedModel(model.Key);
					bool hasNpu = probeNpu && NativeProbe.HasNpuForJob(ct, manualNpu);
					deferNpu = probeNpu && !hasNpu;
					if (hasNpu)
					{
						long? npuFree = probeFree;
						int npuSide = NpuPolicy.SelectTileSide(DeviceCapabilities.TileInput, model.TileInputCap, model.IsPlus, variantResidual, variantPrepad, variantAlign, npuFree, videoTileSize);
						int perfMode = NpuPolicy.EncodePerfMode(video, video ? JobThrottle.ActiveGear : AppSettings.PerfGear);
						string npuCacheKey = BuildNpuCacheKey(model, npuVariant, npuSide, paramFingerprint, binFingerprint, manualNpu) + $"|perf={perfMode}";
						if (timingBase.Length > 0) timingBase += "|" + npuCacheKey;
						var npuCached = LoadNpuCache(npuCacheKey);
						if (npuCached != null &&
							!NpuPolicy.RetryFailedProbe(npuCached.UseNpu, npuCached.NpuMs, npuCached.SavedAt, DateTime.UtcNow, manualNpu))
						{
							if (npuCached.UseNpu)
							{
								npuCpuCost = BackendProbePolicy.MsPerMPix(npuCached.CpuMs, npuSide);
								double npuMp = BackendProbePolicy.MsPerMPix(npuCached.NpuMs, npuSide);
								AppDebug.Log($"超分 NPU 缓存命中: {model.Label} · {NativeProbe.ActiveNpuLabel} {npuSide}×{npuSide}");
								var cachedRunner = NewNpuRunner(model, ncnnParam, text, npuSide, npuCacheKey, npuCached.Note, nativeScale, variantPrepad, variantAlign, variantResidual, double.IsFinite(npuMp) ? npuMp : 0.0);
								if (cachedGpuMsPerMPix <= 0)
									cachedRunner.AuxReferenceMs = 2 * npuCached.CpuMs * num * num / ((double)npuSide * npuSide);
								return Save(cachedRunner);
							}
							if (manualNpu) fallbackFromManualNpu = true;
							AppDebug.LogD($"超分 NPU 缓存命中(跳过): {model.Label} · {npuCached.Note}");
						}
						else
						{
							UpscaleRunner? npuCandidate = TryQualifyNpuRunner(
								model, npuVariant, ncnnParam, text, npuSide, npuCacheKey, video, manualNpu,
								nativeScale, variantPrepad, variantAlign, variantResidual, npuGateKey,
								cachedGpuMsPerMPix, hasVulkan, ct,
								out bool deferNpuDecision,
								out NpuNet? qualNpuNet,
								out double qualCpuMs,
								out double qualNpuMs,
								out string qualNote,
								out int qualGear,
								out reusedCpuNet,
								out reusedCpuOut);
							reusedCpuSide = reusedCpuNet != null ? npuSide : 0;
							if (npuCandidate != null)
							{
								npuCpuCost = BackendProbePolicy.MsPerMPix(qualCpuMs, npuSide);
								if (!deferNpuDecision)
								{
									if (cachedGpuMsPerMPix <= 0)
										npuCandidate.AuxReferenceMs = 2 * qualCpuMs * num * num / ((double)npuSide * npuSide);
									if (qualNpuNet != null) StoreNpuNet(ncnnParam, npuSide, NpuPolicy.EncodePerfMode(video, qualGear), qualNpuNet);
									return Save(npuCandidate);
								}
								pendingNpuRunner = npuCandidate;
								pendingNpuNet = qualNpuNet;
								pendingNpuCacheKey = npuCacheKey;
								pendingNpuNote = qualNote;
								pendingNpuCpuMs = qualCpuMs;
								pendingNpuAvgMs = qualNpuMs;
								pendingNpuSide = npuSide;
								pendingNpuGear = qualGear;
							}
							else if (manualNpu)
							{
								fallbackFromManualNpu = true;
								AppDebug.Log("⚠ 超分:手动 NPU 本次不可用，临时回退自动评估 GPU/CPU（不修改推理设备设置）");
							}
						}
					}
					else if (manualNpu)
					{
						fallbackFromManualNpu = true;
						string npuReason = emulatorBlocked ? "模拟器不支持 NPU" : probeNpu ? NativeProbe.NpuStatusDetail : "当前模型或会话已跳过 NPU";
						AppDebug.Log($"⚠ 超分:推理后端手动选择了 NPU，但当前不可用({npuReason})，临时回退自动评估 GPU/CPU（不修改推理设备设置）");
					}
					if (fallbackFromManualNpu) PrepareVulkan();
					bool useAutoKey = fallbackFromManualNpu || gpuOnly;
					string effectiveModeLabel = useAutoKey ? "自动(回退)" : AppSettings.InferenceBackendName(backendMode);
					string cacheKey = "";
					if (!gateForcedCpu)
					{
						if ((useAutoKey || backendMode == InferenceBackendMode.Auto) && autoCacheKey.Length > 0)
						{
							cacheKey = autoCacheKey;
						}
						else
						{
							try
							{
								using var watch = gpu && watchDriver ? new UpscaleGpuWatch(model.Key) : null;
								cacheKey = BuildBackendCacheKey(model, useX2, useX3, gpu, deviceCount, paramFingerprint, binFingerprint, forceAutoMode: useAutoKey) + probeSuffix;
							}
							catch (Exception exCacheKey)
							{
								AppDebug.LogD("超分后端缓存 key 生成失败(忽略): " + exCacheKey.GetType().Name);
							}
						}
						if (pendingNpuRunner == null && cacheKey.Length > 0)
						{
							BackendCacheEntry cached = cacheKey == autoCacheKey ? preCached : LoadBackendCache(cacheKey);
							if (cached != null && (!cached.UseGpu || hasVulkan) &&
								!(gpu && !cached.UseGpu && RetryFailedGpuProbe(cached, DateTime.UtcNow, manualGpu)))
							{
								string cachedBackend = cached.UseGpu ? "GPU" : "CPU";
								double cachedMp = cached.UseGpu && cached.GpuMs > 0.0 ? BackendProbePolicy.MsPerMPix(cached.GpuMs, num) : 0.0;
								AppDebug.Log($"超分后端缓存命中: {model.Label} · 推理后端 {effectiveModeLabel} · {cachedBackend} · {cached.Note}");
								return Save(NewRunner(model, ncnnParam, text, cached.UseGpu, cached.UseGpu ? cached.GpuFp16 : true, cached.Note, nativeScale, variantPrepad, variantAlign, variantResidual, cached.GpuMixed, double.IsFinite(cachedMp) ? cachedMp : 0.0));
							}
							if (cached != null && gpu && !cached.UseGpu && RetryFailedGpuProbe(cached, DateTime.UtcNow, manualGpu))
							{
								AppDebug.LogD($"超分后端缓存: {model.Label} 上次 GPU 探针未通过，重新探测");
							}
						}
					}
					if (!hasVulkan)
					{
						if (pendingNpuRunner != null)
						{
							SaveNpuCacheEntry(pendingNpuCacheKey, true, pendingNpuCpuMs, pendingNpuAvgMs, pendingNpuNote);
							if (pendingNpuNet != null) { StoreNpuNet(ncnnParam, pendingNpuSide, NpuPolicy.EncodePerfMode(video, pendingNpuGear), pendingNpuNet); pendingNpuNet = null; }
							return Save(pendingNpuRunner);
						}
						AppDebug.LogD("[超分校验] 开始创建 CPU 网络，单独校验");
						using (NcnnNet ncnnNet = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: false))
						{
							ct.ThrowIfCancellationRequested();
							int side = AlignPaddedSide(model.IsPlus ? 32 : 64, variantPrepad, variantAlign);
							AppDebug.LogD($"[超分校验] 开始 CPU 推理，{side}×{side}");
							ProbeForward(ncnnNet, GpuQualify.MakeInput(side, side), side);
							ct.ThrowIfCancellationRequested();
							AppDebug.LogD($"[超分校验] {model.Label}，CPU 校验通过，{ncnnNet.Note}");
							string cpuOnlyNote = ncnnNet.Note;
							if (!gateForcedCpu && !deferGpu)
							{
								string cpuReason = emulatorBlocked ? "模拟器禁用 Vulkan" : (backendMode == InferenceBackendMode.Cpu ? "手动选择" : "Vulkan 不可用");
								SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, cpuOnlyNote, 0.0, 0.0, cpuReason);
							}
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, cpuOnlyNote, nativeScale, variantPrepad, variantAlign, variantResidual));
						}
					}
					float[] input = GpuQualify.MakeInput(num, num);
					NcnnNet cpuNet = null;
					NcnnNet gpuNet = null;
					try
					{
						float[] array;
						if (reusedCpuNet != null && reusedCpuSide == num && reusedCpuOut != null)
						{
							cpuNet = reusedCpuNet;
							reusedCpuNet = null;
							array = reusedCpuOut;
							AppDebug.LogD($"超分基准(ncnn CPU)复用 NPU 探针会话:{num}×{num} — {cpuNet.Note}");
						}
						else
						{
							AppDebug.LogD("[超分校验] 开始创建 CPU 网络，准备 GPU 对照");
							cpuNet = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: false);
							ct.ThrowIfCancellationRequested();
							AppDebug.LogD($"[超分校验] 开始 CPU 推理，{num}×{num}");
							array = ProbeForward(cpuNet, input, num);
							ct.ThrowIfCancellationRequested();
							string text2 = variantResidual ? GpuQualify.InspectResidual(array) : GpuQualify.Inspect(array);
							if (text2 != null)
							{
								throw new InvalidOperationException("ncnn CPU 参考帧校验失败，" + text2);
							}
							AppDebug.LogD($"超分基准(ncnn CPU)就绪:{num}×{num} → 输出 {array.Length / 3} 像素 — {cpuNet.Note}");
						}
						string cpuNote = cpuNet.Note;
						double cpuMs = 0.0;
						double probeFlops = 0.0;
						try
						{
							probeFlops = EstimateProbeFlops(ncnnParam, num);
						}
						catch
						{
							probeFlops = 0.0;
						}
						bool gpuFp16 = true;
						bool gpuMixed = false;
						double cpuMs1 = 0, cpuMs2 = 0, gpuMs1 = 0, gpuMs2 = 0;
						using var probeWatch = watchDriver ? new UpscaleGpuWatch(model.Key) : null;
						// Some drivers miscompute half-precision arithmetic. Keep the
						// lower-bandwidth storage option only if the FP32 check passes.
						foreach (int precision in new[] { 0, 1, 2 })
						{
							ct.ThrowIfCancellationRequested();
							bool flag = precision != 2;
							bool mixed = precision == 1;
							string text3 = mixed ? "GPU(半精度存储、全精度计算)" : flag ? "GPU(默认精度)" : "GPU(关半精度)";
							string text4 = mixed ? "继续校验 FP32" : flag ? "继续校验混合精度" : "切换 CPU";
							NcnnNet ncnnNet3 = null;
							try
							{
								AppDebug.LogD($"[超分校验] 开始创建 {text3} 网络");
								ncnnNet3 = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: true, registerRifeWarp: false, flag, useSharedPipelineCache: true, gpuMixed: mixed);
								ct.ThrowIfCancellationRequested();
								if (!ncnnNet3.VulkanActive)
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 未启用 Vulkan，" + text4);
									continue;
								}
								AppDebug.LogD($"[超分校验] 开始 {text3} 推理，{num}×{num}");
								float[] array3 = ProbeForward(ncnnNet3, input, num);
								ct.ThrowIfCancellationRequested();
								string text5 = variantResidual ? GpuQualify.InspectResidual(array3) : GpuQualify.Inspect(array3);
								if (text5 != null)
								{
									AppDebug.Log($"⚠ [超分] {text3} 输出异常，{text4}");
									AppDebug.LogD($"超分判定 {text3} 输出不合格:{text5} — {ncnnNet3.Note}");
									continue;
								}
								if (!GpuQualify.Compare(array, array3, flag && !mixed, out string detail))
								{
									AppDebug.Log($"⚠ [超分] {text3} 与 CPU 参考结果偏差超限，{text4}");
									AppDebug.LogD($"[GPU 校验] {text3} 未通过，{detail} — {ncnnNet3.Note}");
									continue;
								}
								AppDebug.LogD($"[GPU 校验] {model.Label}，{text3} 通过数值校验，进入测速");
								AppDebug.LogD($"超分判定 {text3} 通过:{detail}({num}×{num} 探针) · {DeviceCapabilities.Describe()}");
								// A candidate must survive warmup and both timing rounds.
								ProbeForward(ncnnNet3, input, num);
								cpuMs1 = MeasureProbeMs(cpuNet, input, num, 1, ct);
								gpuMs1 = MeasureProbeMs(ncnnNet3, input, num, 1, ct);
								gpuMs2 = MeasureProbeMs(ncnnNet3, input, num, 1, ct);
								cpuMs2 = MeasureProbeMs(cpuNet, input, num, 1, ct);
								ct.ThrowIfCancellationRequested();
								gpuNet = ncnnNet3;
								ncnnNet3 = null;
								gpuFp16 = flag;
								gpuMixed = mixed;
								break;
							}
							catch (Exception ex) when (ex is not System.OperationCanceledException and not OutOfMemoryException)
							{
								AppDebug.Log("⚠ 超分:" + text3 + " 执行失败，" + text4 + "(" + ex.GetType().Name + ": " + ex.Message.Split('\n')[0] + ")");
							}
							finally
							{
								try
								{
									ncnnNet3?.Dispose();
								}
								catch
								{
								}
							}
						}
						if (gpuNet == null)
						{
							string reason = "GPU 各精度探针均未通过";
							_gateDead[GateKey(model)] = reason;
							_gpuGateDead = true;
							AppDebug.Log("⚠ 超分:GPU 探针不可用(" + reason + "),回退 " + (pendingNpuRunner != null ? "NPU" : "CPU") + " 后端");
							if (manualGpu)
							{
								AppDebug.Log("⚠ 超分:推理后端手动选择了 GPU(Vulkan)，但本机无可用 Vulkan 或数值校验失败，已回退 CPU");
							}
							string fallbackNote = cpuNote + " · GPU不可用回退CPU";
							SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, fallbackNote, cpuMs, 0.0, manualGpu ? "GPU(手动)不可用回退CPU" : "GPU探针失败回退CPU");
							if (pendingNpuRunner != null)
							{
								SaveNpuCacheEntry(pendingNpuCacheKey, true, pendingNpuCpuMs, pendingNpuAvgMs, pendingNpuNote);
								if (pendingNpuNet != null) { StoreNpuNet(ncnnParam, pendingNpuSide, NpuPolicy.EncodePerfMode(video, pendingNpuGear), pendingNpuNet); pendingNpuNet = null; }
								return Save(pendingNpuRunner);
							}
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, fallbackNote, nativeScale, variantPrepad, variantAlign, variantResidual));
						}
						ct.ThrowIfCancellationRequested();
						cpuMs = (cpuMs1 + cpuMs2) / 2.0;
						double gpuMs = (gpuMs1 + gpuMs2) / 2.0;
						double gpuMp = BackendProbePolicy.MsPerMPix(gpuMs, num);
						AppDebug.LogD($"后端双轮测速: CPU {cpuMs1:0.#}/{cpuMs2:0.#} ms，GPU {gpuMs1:0.#}/{gpuMs2:0.#} ms（{num}×{num} 探针）");
						double threshold = video ? VideoGpuSpeedupThreshold : GpuSpeedupThreshold;
						bool pickGpu = manualGpu || (video ? GpuQualify.PreferGpuVideo(cpuMs1, cpuMs2, gpuMs1, gpuMs2, threshold) : GpuQualify.PreferGpu(cpuMs1, cpuMs2, gpuMs1, gpuMs2, GpuSpeedupThreshold));
						string speedup = (gpuMs > 0.0) ? (cpuMs / gpuMs).ToString("0.00") : "?";
						qualified = new BackendCacheEntry { UseGpu = pickGpu, GpuTested = true, CpuMs = cpuMs, GpuMs = gpuMs, GpuFp16 = gpuFp16, GpuMixed = gpuMixed };
						string cpuGflops = FormatGflops(probeFlops, cpuMs);
						string gpuGflops = FormatGflops(probeFlops, gpuMs);
						string gflopsNote = (cpuGflops.Length > 0) ? (" · CPU" + cpuGflops + " · GPU" + gpuGflops) : "";
						if (manualGpu)
						{
							AppDebug.Log($"超分推理后端=GPU(手动): 实测 GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms（GPU/CPU {speedup}×，手动档跳过 {threshold:0.00}× 速度门槛）{gflopsNote}");
						}
						else
						{
							AppDebug.Log($"超分后端实测: GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms → 选 {(pickGpu ? "GPU" : "CPU")}(GPU/CPU 加速比 {speedup}×,门槛 ≥{threshold:0.00}×){gflopsNote}");
						}
						if (!pickGpu)
						{
							string cpuChosenNote = cpuNote + $" · 后端实测选CPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
							SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16, cpuChosenNote, cpuMs, gpuMs, "GPU 加速比未达阈值", gpuMixed);
						}
						else
						{
							string gpuChosenNote = gpuNet.Note + $" · 后端实测选GPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
							SaveBackendCacheEntry(cacheKey, useGpu: true, gpuFp16: gpuFp16, gpuChosenNote, cpuMs, gpuMs, manualGpu ? "GPU(手动)" : "GPU(实测更快)", gpuMixed);
						}
						if (pendingNpuRunner != null)
						{
							double pendingNpuMp = pendingNpuRunner.ProbeMsPerMPix;
							bool pickNpuOverGpu = !pickGpu || BackendProbePolicy.PreferNpuOverGpu(pendingNpuMp, gpuMp, video);
							if (pickNpuOverGpu)
							{
								string npuWinNote = pendingNpuNote + (double.IsFinite(gpuMp) ? $" · 对比 GPU {gpuMp:0.#}ms/MPix 后选 NPU" : "");
								SaveNpuCacheEntry(pendingNpuCacheKey, true, pendingNpuCpuMs, pendingNpuAvgMs, npuWinNote);
								AppDebug.Log($"三端对比: NPU {pendingNpuMp:0.#} vs GPU {gpuMp:0.#} ms/MPix → 选 NPU");
								if (pendingNpuNet != null) { StoreNpuNet(ncnnParam, pendingNpuSide, NpuPolicy.EncodePerfMode(video, pendingNpuGear), pendingNpuNet); pendingNpuNet = null; }
								return Save(pendingNpuRunner);
							}
							SaveNpuCacheEntry(pendingNpuCacheKey, false, pendingNpuCpuMs, pendingNpuAvgMs, $"GPU 更快({gpuMp:0.#} vs NPU {pendingNpuMp:0.#} ms/MPix)");
							AppDebug.Log($"三端对比: NPU {pendingNpuMp:0.#} vs GPU {gpuMp:0.#} ms/MPix → 选 GPU");
						}
						if (!pickGpu)
						{
							string cpuChosenNote = cpuNote + $" · 后端实测选CPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, cpuChosenNote, nativeScale, variantPrepad, variantAlign, variantResidual));
						}
						string gpuChosenNoteFinal = gpuNet.Note + $" · 后端实测选GPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
						return Save(NewRunner(model, ncnnParam, text, useGpu: true, gpuFp16: gpuFp16, gpuChosenNoteFinal, nativeScale, variantPrepad, variantAlign, variantResidual, gpuMixed, double.IsFinite(gpuMp) ? gpuMp : 0.0));
					}
					finally
					{
						try
						{
							gpuNet?.Dispose();
						}
						catch
						{
						}
						try
						{
							cpuNet?.Dispose();
						}
						catch
						{
						}
					}
				}
				catch (Exception ex2) when (!(ex2 is InvalidOperationException) && !(ex2 is System.OperationCanceledException))
				{
					AppDebug.LogD($"超分不可用({ex2.GetType().Name}: {ex2.Message.Split('\n')[0]})");
					if (!gpuOnly) RetireNets();
					throw new InvalidOperationException("超分用不了:本机 ncnn/Vulkan 建不起来(" + ex2.Message.Split('\n')[0] + ")", ex2);
				}
				finally
				{
					try { pendingNpuNet?.Dispose(); } catch { }
					try { reusedCpuNet?.Dispose(); } catch { }
				}
			}
		}
		finally
		{
			_runnerGate.Release();
		}
	}

	private static UpscaleRunner NewRunner(UpscaleModel model, string ncnnParam, string ncnnBin, bool useGpu, bool gpuFp16, string note, int nativeScale, int prepad, int align, bool residualAdd, bool mixed = false, double probeMsPerMPix = 0.0)
	{
		return new UpscaleRunner
		{
			Note = note + " · " + model.Label,
			Model = model,
			NativeScale = nativeScale,
			Prepad = prepad,
			Align = Math.Max(1, align),
			ResidualAdd = residualAdd,
			NcnnParam = ncnnParam,
			NcnnBin = ncnnBin,
			UseGpu = useGpu,
			GpuFp16 = gpuFp16,
			GpuMixed = mixed,
			ProbeMsPerMPix = probeMsPerMPix
		};
	}

	private static UpscaleRunner NewNpuRunner(UpscaleModel model, string ncnnParam, string ncnnBin, int npuSide, string cacheKey, string note, int nativeScale, int prepad, int align, bool residualAdd, double probeMsPerMPix = 0.0)
	{
		return new UpscaleRunner
		{
			Note = note + " · " + model.Label,
			Model = model,
			NativeScale = nativeScale,
			Prepad = prepad,
			Align = Math.Max(1, align),
			ResidualAdd = residualAdd,
			NcnnParam = ncnnParam,
			NcnnBin = ncnnBin,
			UseNpu = true,
			NpuCacheKey = cacheKey,
			NpuTileSide = npuSide,
			UseGpu = false,
			GpuFp16 = true,
			ProbeMsPerMPix = probeMsPerMPix
		};
	}

	private sealed class NpuCacheEntry
	{
		public string Key { get; set; } = "";
		public bool UseNpu { get; set; }
		public double CpuMs { get; set; }
		public double NpuMs { get; set; }
		public string Note { get; set; } = "";
		public string SavedAt { get; set; } = "";
	}

	private static string NpuCachePath() => Path.Combine(FileSystem.AppDataDirectory, "upscale_npu_cache.txt");

	private static string BuildNpuCacheKey(UpscaleModel model, string variant, int side, string paramFingerprint, string binFingerprint, bool manualNpu)
	{
		string soc = "";
		try
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(31))
				soc = (Build.SocManufacturer ?? "") + "/" + (Build.SocModel ?? "");
		}
		catch { }
		return string.Join("|", new[]
		{
			NpuPolicy.CacheHeader,
			((int)NativeProbe.ActiveNpuKind).ToString(CultureInfo.InvariantCulture),
			NpuNet.BuildTag() ?? "v4",
			soc,
			Build.Hardware ?? "",
			((int)Build.VERSION.SdkInt).ToString(CultureInfo.InvariantCulture),
			model.Key + variant,
			side.ToString(CultureInfo.InvariantCulture),
			$"thr={DeviceCapabilities.NcnnThreads}/big={DeviceCapabilities.Tier.BigCores}",
			paramFingerprint,
			binFingerprint,
			manualNpu ? "npu" : "auto"
		});
	}

	private static NpuCacheEntry? LoadNpuCache(string key)
	{
		try
		{
			string path = NpuCachePath();
			if (!File.Exists(path)) return null;
			string[] lines = File.ReadAllLines(path, Encoding.UTF8);
			if (lines.Length == 0 || lines[0] != NpuPolicy.CacheHeader) return null;
			for (int i = 1; i < lines.Length; i++)
			{
				string[] parts = lines[i].Split('\t');
				if (parts.Length < 7 || parts[6] != "end") continue;
				string storedKey;
				try { storedKey = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0])); }
				catch { continue; }
				if (!string.Equals(storedKey, key, StringComparison.Ordinal)) continue;
				if (!bool.TryParse(parts[1], out bool useNpu)) continue;
				if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double cpuMs)) continue;
				if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double npuMs)) continue;
				if (!double.IsFinite(cpuMs) || !double.IsFinite(npuMs) || cpuMs < 0 || npuMs < 0 || (useNpu && npuMs == 0)) continue;
				string note;
				try { note = Encoding.UTF8.GetString(Convert.FromBase64String(parts[4])); }
				catch { continue; }
				return new NpuCacheEntry { Key = key, UseNpu = useNpu, CpuMs = cpuMs, NpuMs = npuMs, Note = note, SavedAt = parts[5] };
			}
		}
		catch (Exception ex) { AppDebug.LogD("NPU 缓存读取失败(忽略): " + ex.GetType().Name); }
		return null;
	}

	private static readonly object NpuCacheLock = new();

	private static void SaveNpuCacheEntry(string key, bool useNpu, double cpuMs, double npuMs, string note)
	{
		// 分块失败时不持有 _runnerGate，串行更新同一个测速文件。
		lock (NpuCacheLock) SaveNpuCacheEntryLocked(key, useNpu, cpuMs, npuMs, note);
	}

	private static void SaveNpuCacheEntryLocked(string key, bool useNpu, double cpuMs, double npuMs, string note)
	{
		try
		{
			string savedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
			string newLine = string.Join("\t", new[]
			{
				NpuPolicy.DescribeCacheKey(key),
				useNpu ? "True" : "False",
				cpuMs.ToString("R", CultureInfo.InvariantCulture),
				npuMs.ToString("R", CultureInfo.InvariantCulture),
				Convert.ToBase64String(Encoding.UTF8.GetBytes(note ?? "")),
				savedAt,
				"end"
			});
			var kept = new List<string> { NpuPolicy.CacheHeader, newLine };
			string path = NpuCachePath();
			if (File.Exists(path))
			{
				string[] old = File.ReadAllLines(path, Encoding.UTF8);
				if (old.Length > 0 && old[0] == NpuPolicy.CacheHeader)
				{
					for (int i = 1; i < old.Length && kept.Count < 13; i++)
					{
						string[] parts = old[i].Split('\t');
						if (parts.Length < 7 || parts[6] != "end") continue;
						try
						{
							string k = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
							if (!string.Equals(k, key, StringComparison.Ordinal)) kept.Add(old[i]);
						}
						catch { }
					}
				}
			}
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			string tmp = path + ".tmp";
			File.WriteAllLines(tmp, kept, new UTF8Encoding(false));
			File.Move(tmp, path, overwrite: true);
		}
		catch (Exception ex) { AppDebug.LogD("NPU 缓存写入失败(忽略): " + ex.GetType().Name); }
	}

	private static void StoreNpuNet(string paramPath, int npuSide, int perfMode, NpuNet net)
	{
		lock (_lock)
		{
			var key = (paramPath, npuSide, npuSide, perfMode);
			if (_npuNets.ContainsKey(key))
			{
				_retiredNpu.Add(net);
				return;
			}
			_npuNets[key] = net;
			_npuNetOrder.Enqueue(key);
			while (_npuNets.Count > MaxCachedNpuNets && _npuNetOrder.Count > 0)
			{
				var evict = _npuNetOrder.Dequeue();
				if (_npuNets.Remove(evict, out NpuNet? old)) _retiredNpu.Add(old);
			}
		}
	}

	private static UpscaleRunner? TryQualifyNpuRunner(
		UpscaleModel model,
		string variant,
		string paramPath,
		string binPath,
		int npuSide,
		string cacheKey,
		bool video,
		bool manualNpu,
		int nativeScale,
		int prepad,
		int align,
		bool residualAdd,
		string npuGateKey,
		double cachedGpuMsPerMPix,
		bool hasVulkan,
		CancellationToken ct,
		out bool deferDecision,
		out NpuNet? qualifiedNpuNet,
		out double outCpuMs,
		out double outNpuMs,
		out string outNote,
		out int outPerfGear,
		out NcnnNet? reusableCpuNet,
		out float[]? reusableCpuOut)
	{
		deferDecision = false;
		qualifiedNpuNet = null;
		outCpuMs = 0.0;
		outNpuMs = 0.0;
		outNote = "";
		outPerfGear = video ? JobThrottle.ActiveGear : AppSettings.PerfGear;
		reusableCpuNet = null;
		reusableCpuOut = null;

		NcnnNet? cpuNet = null;
		NpuNet? npuNet = null;
		double cpuMs = 0.0;
		double npuMs = 0.0;
		float[]? cpuOut = null;
		bool cpuRefValid = false;
		try
		{
			ct.ThrowIfCancellationRequested();
			JobHost.Report(0, "正在准备 NPU 引擎…");
			float[] input = GpuQualify.MakeInput(npuSide, npuSide);
			cpuNet = NcnnNet.Create(paramPath, binPath, DeviceCapabilities.NcnnThreads, wantVulkan: false);
			cpuOut = ProbeForward(cpuNet, input, npuSide);
			string? cpuBad = residualAdd ? GpuQualify.InspectResidual(cpuOut) : GpuQualify.Inspect(cpuOut);
			if (cpuBad != null)
			{
				AppDebug.LogD($"NPU 参考帧(CPU)异常，跳过 NPU: {cpuBad}");
				return null;
			}
			cpuRefValid = true;
			ct.ThrowIfCancellationRequested();
			int perfGear = outPerfGear;
			using var watch = new UpscaleNpuWatch(model.Key);
			npuNet = NpuNet.Create(paramPath, binPath, npuSide, npuSide, video, model.Key + variant, perfGear, nativeScale);
			long firstT0 = Stopwatch.GetTimestamp();
			float[] npuOut = npuNet.Run(input, npuSide, npuSide, 3, out int ow, out int oh, out int oc);
			double firstRunMs = Stopwatch.GetElapsedTime(firstT0).TotalMilliseconds;
			if (ow <= 0 || oh <= 0 || oc != 3)
				throw new InvalidOperationException($"NPU 探测输出形状异常: {ow}×{oh}×{oc}");
			float[] npuSlice = npuOut.Length == ow * oh * oc ? npuOut : npuOut.AsSpan(0, ow * oh * oc).ToArray();
			string? npuBad = residualAdd ? GpuQualify.InspectResidual(npuSlice) : GpuQualify.Inspect(npuSlice);
			if (npuBad != null)
				throw new InvalidOperationException("NPU 输出不合格: " + npuBad);
			if (!GpuQualify.Compare(cpuOut, npuSlice, halfPrecision: true, out string detail))
				throw new InvalidOperationException("NPU 与 CPU 参考结果偏差超限: " + detail);
			if (BackendProbePolicy.IsNpuTooSlowForSecondRound(firstRunMs, manualNpu))
			{
				AppDebug.Log($"超分 NPU 首帧偏慢({firstRunMs:0.#} ms > {BackendProbePolicy.MaxSingleRunProbeMs:0} ms)，跳过双轮测速并评估 GPU/CPU");
				SaveNpuCacheEntry(cacheKey, false, 0.0, firstRunMs, $"NPU首帧偏慢({firstRunMs:0.#}ms)");
				reusableCpuNet = cpuNet; cpuNet = null; reusableCpuOut = cpuOut;
				return null;
			}

			// Warm up once before alternating 2-round benchmark.
			_ = npuNet.Run(input, npuSide, npuSide, 3, out _, out _, out _);
			double cpu1 = MeasureProbeMs(cpuNet, input, npuSide, 1, ct);
			double npu1 = MeasureNpuProbeMs(npuNet, input, npuSide, ct);
			double npu2 = MeasureNpuProbeMs(npuNet, input, npuSide, ct);
			double cpu2 = MeasureProbeMs(cpuNet, input, npuSide, 1, ct);
			cpuMs = (cpu1 + cpu2) * 0.5;
			npuMs = (npu1 + npu2) * 0.5;
			outCpuMs = cpuMs;
			outNpuMs = npuMs;

			double? gpuEquivMs = null;
			if (!manualNpu && cachedGpuMsPerMPix > 0.0)
			{
				double equiv = cachedGpuMsPerMPix * ((double)npuSide * npuSide / 1_000_000.0);
				if (double.IsFinite(equiv) && equiv > 0.0) gpuEquivMs = equiv;
			}

			double threshold = video ? NpuPolicy.VideoSpeedupThreshold : NpuPolicy.SpeedupThreshold;
			bool pickNpu = manualNpu || NpuPolicy.PreferNpu(cpu1, cpu2, npu1, npu2, gpuEquivMs, threshold);
			string speedup = npuMs > 0 ? (cpuMs / npuMs).ToString("0.00") : "?";
			if (manualNpu)
			{
				AppDebug.Log($"超分推理后端=NPU(手动): 校验通过({detail})，实测 NPU {npuMs:0.#} ms vs CPU {cpuMs:0.#} ms（NPU/CPU {speedup}×）");
			}
			else
			{
				string gpuCmp = gpuEquivMs.HasValue ? $"，GPU折算 {gpuEquivMs.Value:0.#} ms" : "";
				AppDebug.Log($"超分 NPU 实测: NPU {npuMs:0.#} ms vs CPU {cpuMs:0.#} ms{gpuCmp} → {(pickNpu ? "采用 NPU" : "继续评估 GPU/CPU")}（加速比 {speedup}×，门槛 ≥{threshold:0.00}×）");
			}
			if (!pickNpu)
			{
				SaveNpuCacheEntry(cacheKey, false, cpuMs, npuMs, $"NPU 未达优选门槛({npuMs:0.#}ms vs CPU {cpuMs:0.#}ms)");
				reusableCpuNet = cpuNet; cpuNet = null; reusableCpuOut = cpuOut;
				return null;
			}
			string note = npuNet.Note + $" · 实测 NPU {npuMs:0.#}ms vs CPU {cpuMs:0.#}ms";
			outNote = note;
			double npuMp = BackendProbePolicy.MsPerMPix(npuMs, npuSide);
			qualifiedNpuNet = npuNet;
			npuNet = null;
			if (!manualNpu && !gpuEquivMs.HasValue && hasVulkan && !BackendProbePolicy.ShouldSkipGpuProbeAfterNpu(cpuMs, npuMs, hasVulkan: true))
			{
				// NPU 仅小幅快于 CPU 且尚无 GPU 缓存：交回 cpuNet 顺手测速 GPU 公平对比，避免误选慢于 GPU 的 NPU。
				deferDecision = true;
				reusableCpuNet = cpuNet; cpuNet = null; reusableCpuOut = cpuOut;
				return NewNpuRunner(model, paramPath, binPath, npuSide, cacheKey, note, nativeScale, prepad, align, residualAdd, double.IsFinite(npuMp) ? npuMp : 0.0);
			}
			SaveNpuCacheEntry(cacheKey, true, cpuMs, npuMs, note);
			return NewNpuRunner(model, paramPath, binPath, npuSide, cacheKey, note, nativeScale, prepad, align, residualAdd, double.IsFinite(npuMp) ? npuMp : 0.0);
		}
		catch (Exception ex) when (ex is not System.OperationCanceledException)
		{
			string shortErr = ex.Message.Split('\n')[0];
			_npuGateDead[npuGateKey] = shortErr;
			AppDebug.Log($"⚠ 超分 NPU 不可用({shortErr})，回退 GPU/CPU");
			SaveNpuCacheEntry(cacheKey, false, cpuMs, 0.0, "NPU探针失败: " + shortErr);
			if (cpuRefValid && cpuNet != null && !ct.IsCancellationRequested)
			{
				reusableCpuNet = cpuNet;
				cpuNet = null;
				reusableCpuOut = cpuOut;
			}
			return null;
		}
		finally
		{
			try { npuNet?.Dispose(); } catch { }
			try { cpuNet?.Dispose(); } catch { }
		}
	}

	private static double MeasureNpuProbeMs(NpuNet net, float[] input, int side, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		long t0 = Stopwatch.GetTimestamp();
		_ = net.Run(input, side, side, 3, out _, out _, out _);
		return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
	}

	private static NpuNet NpuForSize(int w, int h, UpscaleRunner runner, bool video, int perfGear)
	{
		string variant = runner.NativeScale == 2 ? "#x2" : runner.NativeScale == 3 ? "#x3" : "#native";
		var key = (runner.NcnnParam, w, h, NpuPolicy.EncodePerfMode(video, perfGear));
		lock (_lock)
		{
			if (_npuNets.TryGetValue(key, out NpuNet? existing)) return existing;
		}
		NpuNet created = NpuNet.Create(runner.NcnnParam, runner.NcnnBin, w, h, video, runner.Model.Key + variant, perfGear, runner.NativeScale);
		lock (_lock)
		{
			if (_npuNets.TryGetValue(key, out NpuNet? race))
			{
				_retiredNpu.Add(created);
				return race;
			}
			_npuNets[key] = created;
			_npuNetOrder.Enqueue(key);
			while (_npuNets.Count > MaxCachedNpuNets && _npuNetOrder.Count > 0)
			{
				var evict = _npuNetOrder.Dequeue();
				if (_npuNets.Remove(evict, out NpuNet? old)) _retiredNpu.Add(old);
			}
			return created;
		}
	}

	private static float[] ProbeForward(NcnnNet probe, float[] input, int side)
	{
		int outW;
		int outH;
		int outC;
		float[] array = probe.Run(input, side, side, 3, out outW, out outH, out outC);
		if (outW <= 0 || outH <= 0 || outC <= 0 || array.Length != outW * outH * outC)
		{
			throw new InvalidOperationException($"探测输出形状不对:{outW}×{outH}×{outC},长度 {array.Length}");
		}
		return array;
	}

	// Called between invocations by a renderer holding an in-flight reference.
	// Never dispose a net borrowed by another renderer, even during an Android trim.
	private static void ConfigureCache(bool compact, bool smaller, (int W, int H) cpuPoolShape)
	{
		lock (_lock)
		{
			// 异构双引擎并行时禁止淘汰对方正在使用的网络缓存。
			if (_inFlight > 1) return;
			if (_compactCache == compact && !smaller && _cpuPoolShape == cpuPoolShape) return;
			// Changing the ncnn workspace policy must not discard the NPU session
			// just compiled and qualified for the first video tile.
			RetireNets(includeNpu: smaller || MemoryGuard.Constrained);
			_compactCache = compact;
			_cpuPoolShape = cpuPoolShape;
		}
		FlushRetired(betweenTiles: true);
	}

	private static string CpuThreadCachePath()
	{
		return Path.Combine(FileSystem.AppDataDirectory, "cpu_threads_cache.txt");
	}

	private static void EnsureCpuThreadCacheLoadedLocked()
	{
		if (_cpuThreadCacheLoaded)
		{
			return;
		}
		_cpuThreadCacheLoaded = true;
		try
		{
			string path = CpuThreadCachePath();
			if (!File.Exists(path))
			{
				return;
			}
			string[] lines = File.ReadAllLines(path, Encoding.UTF8);
			if (lines.Length == 0 || lines[0] != CpuThreadCacheHeader)
			{
				return;
			}
			for (int i = 1; i < lines.Length && _cpuThreadCache.Count < MaxCpuThreadCacheEntries; i++)
			{
				string[] parts = lines[i].Split('\t');
				if (parts.Length < 3 || parts[2] != "end")
				{
					continue;
				}
				if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int threads) || threads < 1 || threads > 8)
				{
					continue;
				}
				string key;
				try { key = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0])); }
				catch { continue; }
				if (key.Length > 0)
				{
					_cpuThreadCache[key] = threads;
				}
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("CPU 线程缓存读取失败(忽略): " + ex.GetType().Name);
		}
	}

	private static void SaveCpuThreadCacheEntryLocked(string key, int threads)
	{
		try
		{
			_cpuThreadCache.Remove(key);
			while (_cpuThreadCache.Count >= MaxCpuThreadCacheEntries)
			{
				string? oldest = null;
				foreach (string k in _cpuThreadCache.Keys) { oldest = k; break; }
				if (oldest == null) break;
				_cpuThreadCache.Remove(oldest);
			}
			_cpuThreadCache[key] = threads;
			List<string> lines = new List<string> { CpuThreadCacheHeader };
			foreach (KeyValuePair<string, int> kv in _cpuThreadCache)
			{
				lines.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Key)) + "\t" + kv.Value.ToString(CultureInfo.InvariantCulture) + "\tend");
			}
			string path = CpuThreadCachePath();
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			string tmp = path + ".tmp";
			File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
			File.Move(tmp, path, overwrite: true);
		}
		catch (Exception ex)
		{
			AppDebug.LogD("CPU 线程缓存写入失败(忽略): " + ex.GetType().Name);
		}
	}

	// Two independent networks: thread count must be set before loading weights.
	// Warm each team, compare exact float output, then time in alternating order.
	private static int SelectCpuThreads(UpscaleRunner runner, long pixels, CancellationToken ct)
	{
		int current = DeviceCapabilities.NcnnThreads;
		int gear = JobThrottle.ActiveGear;
		int[] candidates = UpscaleCpuPolicy.Candidates(current, DeviceCapabilities.Tier.CpuCores,
			gear, JobThrottle.Resumed, pixels);
		if (candidates.Length == 0 || MemoryGuard.Constrained) return current;
		string shape = pixels >= 4_000_000 ? "4k" : pixels >= 960 * 540 ? "hd" : "small";
		string dev = $"{Build.Manufacturer}/{Build.Model}/{Build.Hardware}";
		string cacheKey = $"{CpuThreadCacheHeader}|{dev}|{runner.Model.Key}|{runner.NativeScale}|{Path.GetFileName(runner.NcnnParam)}|{DeviceCapabilities.Tier.CpuCores}|{gear}|{shape}";
		lock (_cpuThreadCacheLock)
		{
			EnsureCpuThreadCacheLoadedLocked();
			if (_cpuThreadCache.TryGetValue(cacheKey, out int cached))
			{
				AppDebug.LogD($"[线程优选] {runner.Model.Label} 复用 {cached} 线程结论");
				return cached;
			}
		}
		int side = pixels >= 1920L * 1080 ? 256 : 160;
		if (runner.Prepad > 0 || runner.Align > 1)
		{
			int align = Math.Max(1, runner.Align);
			int inner = Math.Max(align, side - runner.Prepad * 2);
			int alignedInner = ((inner + align - 1) / align) * align;
			side = runner.Prepad * 2 + alignedInner;
		}
		NcnnNet referenceNet = null, trial = null;
		int best = current;
		var initial = JobThrottle.TimingSnapshot();
		long probeStarted = Stopwatch.GetTimestamp();
		bool StopProbe()
		{
			ct.ThrowIfCancellationRequested();
			return !UpscaleCpuPolicy.ContinueProbe(Stopwatch.GetElapsedTime(probeStarted).TotalMilliseconds,
				gear, JobThrottle.ActiveGear, initial, JobThrottle.TimingSnapshot());
		}
		try
		{
			if (StopProbe()) return current;
			var input = GpuQualify.MakeInput(side, side);
			referenceNet = NcnnNet.Create(runner.NcnnParam, runner.NcnnBin, current, false);
			if (StopProbe()) return current;
			long started = Stopwatch.GetTimestamp();
			var reference = ProbeForward(referenceNet, input, side);
			ct.ThrowIfCancellationRequested();
			if (StopProbe() || Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2500 ||
				(runner.ResidualAdd ? GpuQualify.InspectResidual(reference) : GpuQualify.Inspect(reference)) != null) return current;
			foreach (int alternative in candidates)
			{
				if (StopProbe()) return best;
				trial = NcnnNet.Create(runner.NcnnParam, runner.NcnnBin, alternative, false);
				if (StopProbe()) return best;
				var test = ProbeForward(trial, input, side);
				if (StopProbe()) return best;
				if (!reference.AsSpan().SequenceEqual(test))
				{
					AppDebug.LogD($"[线程优选] {best} 与 {alternative} 线程输出不一致，保留 {best} 线程");
					break;
				}
				double a1 = MeasureProbeMs(referenceNet, input, side, 1, ct);
				if (StopProbe()) return best;
				double b1 = MeasureProbeMs(trial, input, side, 1, ct);
				if (StopProbe()) return best;
				if (b1 >= a1)
				{
					AppDebug.LogD($"[线程优选] {best} 线程 {a1:0.0} ms，{alternative} 线程 {b1:0.0} ms，保留 {best} 线程");
					break;
				}
				double b2 = MeasureProbeMs(trial, input, side, 1, ct);
				if (StopProbe()) return best;
				double a2 = MeasureProbeMs(referenceNet, input, side, 1, ct);
				if (StopProbe()) return best;
				bool accept = UpscaleCpuPolicy.PreferCandidate(a1, a2, b1, b2);
				AppDebug.LogD($"[线程优选] {side}×{side}，{best} 线程 {a1:0.0}/{a2:0.0} ms，{alternative} 线程 {b1:0.0}/{b2:0.0} ms，采用 {(accept ? alternative : best)} 线程");
				if (!accept) break;
				best = alternative;
				referenceNet.Dispose();
				referenceNet = trial;
				trial = null;
			}
			if (!StopProbe())
			{
				lock (_cpuThreadCacheLock)
				{
					SaveCpuThreadCacheEntryLocked(cacheKey, best);
				}
			}
			return best;
		}
		catch (Exception ex) when (ex is InvalidOperationException or ExternalException or OutOfMemoryException)
		{
			AppDebug.LogD($"[线程优选] 探测未完成（{ex.GetType().Name}），保留 {best} 线程");
			return best;
		}
		finally
		{
			trial?.Dispose();
			referenceNet?.Dispose();
		}
	}

	private static void QuarantineGpu(UpscaleRunner runner)
	{
		string key = GateKey(runner.Model);
		bool first;
		lock (_lock)
		{
			first = _gateDead.TryAdd(key, "GPU 实际分块推理失败");
			_gpuGateDead = true;
			// Only detach this model's Vulkan nets. Other frames may still own them.
			for (int i = _netOrder.Count; i > 0; i--)
			{
				var entry = _netOrder.Dequeue();
				if (entry.backend > 0 && entry.model == runner.NcnnParam)
				{
					if (_ncnnNets.Remove(entry, out var net)) _retired.Add(net);
				}
				else _netOrder.Enqueue(entry);
			}
		}
		if (first) UpscaleGpuWatch.RememberFailure(runner.Model.Key);
	}

	private static NcnnNet NcnnForSize(int w, int h, UpscaleRunner runner, int cpuThreads, bool gpu)
	{
		(int, string, int, int) tuple;
		bool disablePool;
		bool mixed = gpu && runner.GpuMixed;
		bool Blocked() => gpu && _gpuGateDead && _gateDead.ContainsKey(GateKey(runner.Model));
		int threads = !gpu && cpuThreads > 0 ? cpuThreads : DeviceCapabilities.NcnnThreads;
		lock (_lock)
		{
			if (Blocked()) throw new InvalidOperationException("超分 GPU 已停用");
			// One repeating CPU shape owns a local allocator. A single unpooled
			// net serves every edge shape, so odd edges cannot grow the pool.
			bool warm = _compactCache && !gpu && !runner.Model.ResidualAdd && _cpuPoolShape == (w, h);
			tuple = (gpu ? (mixed ? 3 : BackendSlot(true, runner.GpuFp16)) : -threads,
				runner.NcnnParam,
				_compactCache && !warm ? 0 : w, _compactCache && !warm ? 0 : h);
			if (_ncnnNets.TryGetValue(tuple, out NcnnNet value)) return value;
			disablePool = !warm && (_compactCache || runner.Model.ResidualAdd) && !gpu;
		}
		// Vulkan pipeline compilation can block in a vendor driver. Session
		// reset and memory pressure callbacks must still be able to set flags.
		NcnnNet ncnnNet = NcnnNet.Create(runner.NcnnParam, runner.NcnnBin, threads,
			gpu, registerRifeWarp: false, runner.GpuFp16, useSharedPipelineCache: true,
			disableLocalPool: disablePool, gpuMixed: mixed);
		if (gpu && !ncnnNet.VulkanActive)
		{
			ncnnNet.Dispose();
			throw new InvalidOperationException("Vulkan 实帧建网未启用 GPU");
		}
		lock (_lock)
		{
			if (Blocked())
			{
				_retired.Add(ncnnNet);
				throw new InvalidOperationException("超分 GPU 建网期间已停用");
			}
			if (_ncnnNets.TryGetValue(tuple, out NcnnNet existing))
			{
				_retired.Add(ncnnNet);
				return existing;
			}
			_ncnnNets[tuple] = ncnnNet;
			_netOrder.Enqueue(tuple);
			int capacity = !_compactCache ? MaxCachedNets : _cpuPoolShape.W > 0 ? 2 : 1;
			while (_ncnnNets.Count > capacity && _netOrder.Count > 0)
			{
				(int, string, int, int) key = _netOrder.Dequeue();
				if (_ncnnNets.Remove(key, out NcnnNet value2))
				{
					_retired.Add(value2);
				}
			}
			if (_ncnnNets.Count <= 2)
			{
				AppDebug.LogD($"[超分分块] {w}×{h}，{ncnnNet.Note}");
			}
			return ncnnNet;
		}
	}

	public static int ClearBackendCaches()
	{
		int removed = History.Clear();
		foreach (string path in new[] { NpuCachePath(), BackendCachePath(), CpuThreadCachePath() })
		{
			try
			{
				if (File.Exists(path))
				{
					File.Delete(path);
					removed++;
				}
			}
			catch
			{
			}
		}
		lock (_cpuThreadCacheLock)
		{
			_cpuThreadCache.Clear();
			_cpuThreadCacheLoaded = false;
		}
		UpscaleNpuWatch.ClearCrashBlock();
		ResetSession();
		AppDebug.Log($"已重置超分推理测速缓存（删除 {removed} 个文件）");
		return removed;
	}

	public static void ResetSession()
	{
		lock (_lock)
		{
			if (_inFlight > 0)
			{
				_pendingReset = true;
				return;
			}
			DropCachedNets();
		}
		FlushRetired();
	}

	private static void DropCachedNets()
	{
		_gateDead.Clear();
		_npuGateDead.Clear();
		_gpuGateDead = false;
		_runner = null;
		_runnerX2 = null;
		_runnerX3 = null;
		_runnerKey = "";
		_runnerX2Key = "";
		_runnerX3Key = "";
		_gpuAuxRunner = null;
		_gpuAuxRunnerX2 = null;
		_gpuAuxRunnerX3 = null;
		_gpuAuxRunnerKey = "";
		_gpuAuxRunnerX2Key = "";
		_gpuAuxRunnerX3Key = "";
		foreach (NcnnNet value in _ncnnNets.Values)
		{
			_retired.Add(value);
		}
		_ncnnNets.Clear();
		_netOrder.Clear();
		foreach (NpuNet value in _npuNets.Values)
		{
			_retiredNpu.Add(value);
		}
		_npuNets.Clear();
		_npuNetOrder.Clear();
	}

	private static void RetireNets(bool includeNpu = true)
	{
		lock (_lock)
		{
			foreach (NcnnNet value in _ncnnNets.Values)
			{
				_retired.Add(value);
			}
			_ncnnNets.Clear();
			_netOrder.Clear();
			if (!includeNpu) return;
			foreach (NpuNet value in _npuNets.Values)
			{
				_retiredNpu.Add(value);
			}
			_npuNets.Clear();
			_npuNetOrder.Clear();
		}
	}

	private static void FlushRetired(bool betweenTiles = false)
	{
		List<NcnnNet> list = null;
		List<NpuNet> npuList = null;
		lock (_lock)
		{
			if (_inFlight == (betweenTiles ? 1 : 0))
			{
				if (_retired.Count > 0)
				{
					// A failed driver may still own work from another tile. Release its
					// Vulkan resources only after the last renderer exits.
					if (betweenTiles && _gpuGateDead)
					{
						list = _retired.FindAll(net => !net.VulkanActive);
						_retired.RemoveAll(net => !net.VulkanActive);
					}
					else
					{
						list = new List<NcnnNet>(_retired);
						_retired.Clear();
					}
				}
				if (_retiredNpu.Count > 0)
				{
					npuList = new List<NpuNet>(_retiredNpu);
					_retiredNpu.Clear();
				}
			}
		}
		if (npuList != null)
		{
			foreach (NpuNet item in npuList)
			{
				try { item.Dispose(); } catch { }
			}
		}
		if (list == null)
		{
			return;
		}
		foreach (NcnnNet item in list)
		{
			try
			{
				item.Dispose();
			}
			catch
			{
			}
		}
		AppDebug.LogD($"[资源] 释放超分网络 {list.Count} 个");
	}

	public static double ClampScale(double scale)
	{
		return Math.Clamp(scale, 1.0, 4.0);
	}

	internal static double ClampModelScale(double scale, int modelIndex, bool video = false)
	{
		UpscaleModel model = video
			? VideoModel(modelIndex < 0 ? VideoModelIndex : modelIndex)
			: ModelList[Math.Clamp(modelIndex < 0 ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
		return Math.Clamp(scale, 1.0, model.NativeScale);
	}

	public static string ScaleLabel(double scale)
	{
		if (!(scale <= 1.0))
		{
			return $"{scale:0.#}x";
		}
		return "关";
	}

	public static async Task<(int w, int h)> UpscaleAsync(string input, string output, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, bool jpeg = false, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = -1, BlurRepairMode blurRepairMode = BlurRepairMode.Auto, UpscaleRunner? runnerOverride = null, int jpegQuality = PhotoJpegQuality.Default)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		UpscaleRunner? runner = null;
		try
		{
			var result = await Task.Run(async () =>
			{
				if (runnerOverride == null)
				{
					JobMetrics.SetHint("");
					JobMetrics.Stage("准备图片模型");
				}
				double clampedScale = ClampModelScale(scale, modelIndex, video: false);
				using var src = DecodeForProcessing(input, clampedScale, maxOutputSide, maxComposeBytes, out var canvas);
				var plan = PlanPhoto(src, clampedScale, blurRepairMode, ct, canvas, ModelList[Math.Clamp(modelIndex < 0 ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)].NativeScale);
				bool canUseOverride = runnerOverride != null && (plan?.ApplyPreScale != true || runnerOverride.NativeScale >= 4);
				runner = canUseOverride
					? runnerOverride
					: await GetRunnerAsync(clampedScale, modelIndex, ct, preferNative4x: plan?.ApplyPreScale == true);
				bool trackMetrics = runnerOverride == null || runner.UseNpu;
				// Do not mix a parallel batch worker or a two-pass repair with single-photo timings.
				var buffer = new VideoTileBuffer();
				if (runnerOverride == null && plan?.ApplyPreScale != true)
					runner = SelectForInput(runner, buffer, src.Width, src.Height, AppSettings.PerfGear,
						(int)Math.Round(clampedScale * 100));
				// Only stream jobs without a whole-frame filter. Alpha, repair
				// passes and JPEG must retain their original processing paths.
				using var strips = !jpeg && Math.Max(canvas.w, canvas.h) > 4096 &&
					plan?.ApplyPreScale != true && denoise == 0 && clarity == 0 && sharpen == 0 &&
					unsharp == 0 && dehaze == 0 && detail == 0 && deblur == 0
					? new PhotoStripPng(output, canvas.w, canvas.h) : null;
				using var bmp = RunCoreOnBitmap(src, clampedScale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, canvas, blurRepairMode, plan, trackMetrics, buffer, strips);
				JobPause.Wait(ct);
				if (runnerOverride == null) JobMetrics.Stage("保存图片");
				progress?.Report((99, "保存…"));
				if (strips?.Started == true)
				{
					strips.Complete(ct);
					AppDebug.Log($"[图片分条] 保存完成 {canvas.w}×{canvas.h}");
				}
				else SaveBmp(bmp, output, jpeg, jpegQuality);
				if (!ct.IsCancellationRequested) SaveTiming(buffer);
				return strips?.Started == true ? canvas : (bmp.Width, bmp.Height);
			}, ct);
			progress?.Report((100, "完成"));
			return result;
		}
		finally
		{
			if (runner != null && runner.Model.LargeWorkspace && Volatile.Read(ref _inFlight) <= 1)
			{
				// Release large RRDB and Real-CUGAN workspaces before the next image.
				RetireNets();
			}
			ReleaseInFlight();
			VideoService.ReleaseIdleNetworks();
		}
	}

	public static async Task<SKBitmap> UpscaleToBitmapAsync(string input, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = -1, BlurRepairMode blurRepairMode = BlurRepairMode.Auto)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		UpscaleRunner? runner = null;
		try
		{
			return await Task.Run(async () =>
			{
				double clampedScale = ClampModelScale(scale, modelIndex, video: false);
				using var src = DecodeForProcessing(input, clampedScale, maxOutputSide, maxComposeBytes, out var canvas);
				var plan = PlanPhoto(src, clampedScale, blurRepairMode, ct, canvas, ModelList[Math.Clamp(modelIndex < 0 ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)].NativeScale);
				runner = await GetRunnerAsync(clampedScale, modelIndex, ct, preferNative4x: plan?.ApplyPreScale == true);
				return RunCoreOnBitmap(src, clampedScale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, canvas, blurRepairMode, plan);
			}, ct);
		}
		finally
		{
			if (runner != null && runner.Model.LargeWorkspace && Volatile.Read(ref _inFlight) <= 1)
			{
				RetireNets();
			}
			ReleaseInFlight();
			VideoService.ReleaseIdleNetworks();
		}
	}

	internal static async Task<SKBitmap> RenderVideoFrameAsync(SKBitmap frame, VideoService.VideoOptions opt, double scale,
		int modelIndex, IProgress<(int pct, string msg)>? progress, CancellationToken ct, VideoTileBuffer? tileBuffer, SKBitmap? nextFrame = null,
		VideoUpscalePlan? planOverride = null)
	{
		ct.ThrowIfCancellationRequested();
		if (!opt.Upscale)
			return Enhance(frame.Copy(), 0, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze,
				opt.Detail, opt.Deblur, progress, ct);
		lock (_lock) _inFlight++;
		try
		{
			var target = planOverride ?? opt.UpscalePlan ?? throw new InvalidOperationException("缺少视频超分尺寸");
			if (frame.Width != target.SourceW || frame.Height != target.SourceH)
				throw new InvalidOperationException($"解码画面为 {frame.Width}×{frame.Height}，与原片尺寸 {target.SourceW}×{target.SourceH} 不一致。");
			// Use the native 2x/3x network when available. Each tile is
			// composited directly at the approved resolution, including 1x.
			double runnerScale = target.UseX2 ? 2.0 : target.UseX3 ? 3.0 : 4.0;
			tileBuffer ??= new VideoTileBuffer();
			var runner = tileBuffer.SelectedRunner ??= SelectForInput(
				await GetRunnerAsync(runnerScale, modelIndex, ct, video: true, videoTileSize: opt.UpscaleTileSize).ConfigureAwait(false),
				tileBuffer, frame.Width, frame.Height, JobThrottle.ActiveGear, (int)runnerScale);
			double factor = Math.Clamp(ClampScale(scale), 1.0, runner.NativeScale);
			// Video sharpening runs once on the encoder's luma plane.
			// Avoid the photo pipeline's full-size blur and RGB intermediates here.
			return RunCoreInner(frame, factor, runner, 0, opt.Clarity, 0, opt.Unsharp,
				opt.Dehaze, opt.Detail, opt.Deblur, progress, ct, videoTarget: target, tileBuffer: tileBuffer, nextFrame: nextFrame, videoTileSize: opt.UpscaleTileSize);
		}
		finally { ReleaseInFlight(); }
	}

	private static void ReleaseInFlight()
	{
		lock (_lock)
		{
			if (--_inFlight == 0 && _pendingReset)
			{
				_pendingReset = false;
				DropCachedNets();
			}
		}
		FlushRetired();
	}

	public static Task<SKBitmap> EnhanceToBitmapAsync(string input, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken))
	{
		return Task.Run(delegate
		{
			var sKBitmap = DecodeForProcessing(input, 1, MaxOutputSide, -1, out _);
			return Enhance(sKBitmap, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, HasTransparency(sKBitmap) ? sKBitmap : null);
		}, ct);
	}

	public static Task EnhanceAsync(string input, string output, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, bool jpeg, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int jpegQuality = PhotoJpegQuality.Default)
	{
		return Task.Run(delegate
		{
			var sKBitmap = DecodeForProcessing(input, 1, MaxOutputSide, -1, out _);
			using SKBitmap bmp = Enhance(sKBitmap, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, HasTransparency(sKBitmap) ? sKBitmap : null);
			SaveBmp(bmp, output, jpeg, jpegQuality);
		}, ct);
	}

	internal static long PhotoBudget(bool parallel = false) =>
		PhotoSizePolicy.Budget(MemoryGuard.AvailableBytes(), System.Environment.Is64BitProcess, parallel);

	public static (int w, int h) OutputSize(int srcW, int srcH, double scale, int modelIndex = -1)
	{
		var plan = PhotoSizePolicy.Plan(srcW, srcH, ClampModelScale(scale, modelIndex), PhotoBudget());
		return (plan.W, plan.H);
	}

	/// <summary>是否还有正在推理/编码超分的使用者(图片放大页、另一作业)。用于判断能否安全释放常驻网络。</summary>
	public static bool AnyInFlight => Volatile.Read(ref _inFlight) > 0;

	/// <summary>
	/// 本次会话里是否出现过 GPU 探测判定失败（_gateDead 非空）。只作内存标志，ResetSession 会清零；
	/// 作业收尾据此放弃“保留网络复用”，确保硬件/驱动失败不会被带到下一个作业。
	/// </summary>
	public static bool HasGpuFailure => _gpuGateDead;

	// 图片按最终画布计算预算。模型原生倍率只影响单个分块的工作区。
	public static (int w, int h) DecodeSize(int srcW, int srcH, int modelScale)
	{
		return DecodeSize(srcW, srcH, modelScale, MaxInputSide, ComposeBudgetBytes);
	}

	public static (int w, int h) DecodeSize(int srcW, int srcH, double modelScale, int maxInputSide, long maxComposeBytes, int maxOutputSide = MaxOutputSide)
	{
		if (srcW <= 0 || srcH <= 0)
		{
			return (w: Math.Max(1, srcW), h: Math.Max(1, srcH));
		}
		var plan = PhotoSizePolicy.Plan(srcW, srcH, modelScale < 1 ? 4 : Math.Min(modelScale, 4),
			maxComposeBytes > 0 ? maxComposeBytes : ComposeBudgetBytes, maxOutputSide);
		if (maxInputSide <= 0 || plan.DecodeSide <= maxInputSide) return (plan.InputW, plan.InputH);
		var smaller = PhotoSizePolicy.Plan(srcW, srcH, 1, ComposeBudgetBytes, maxInputSide);
		return (smaller.InputW, smaller.InputH);
	}

	public static double EffectiveScale(int srcW, int srcH, double scale)
	{
		return EffectiveScale(srcW, srcH, scale, MaxOutputSide);
	}

	/// <summary>maxOutputSide 传 0 表示不设输出长边上限(视频作业走这条);图片另按可用内存限制总像素。</summary>
	public static double EffectiveScale(int srcW, int srcH, double scale, int maxOutputSide)
	{
		if (scale <= 1.0)
		{
			return scale;
		}
		int num = Math.Max(srcW, srcH);
		if (num <= 0 || maxOutputSide <= 0)
		{
			return scale;
		}
		double val = (double)maxOutputSide / (double)num;
		return Math.Max(1.0, Math.Min(scale, val));
	}

	// Plan before loading weights. In auto mode a clean 2× image must not
	// pay for two ArtCNN passes or a full 4× intermediate on every tile.
	private static BlurPreScalePlan? PlanPhoto(SKBitmap src, double requested, BlurRepairMode mode, CancellationToken ct, (int w, int h) canvas, int modelNativeScale = 4)
	{
		ct.ThrowIfCancellationRequested();
		if (mode == BlurRepairMode.Off) return null;
		// 纯 2× 模型（如 2xNomosUni Compact）不适用 4× 模糊预缩修复，无论自动或固定缩放均直接跳过预缩。
		if (modelNativeScale < 4)
		{
			AppDebug.LogD("纯 2× 模型不适用 4× 模糊预缩修复，直接执行 2× 超分");
			return null;
		}
		double edge = mode == BlurRepairMode.Auto
			? BlurPreScalePolicy.EstimateBlurWidth(ToGray8(src), src.Width, src.Height) : 0;
		ct.ThrowIfCancellationRequested();
		return BlurPreScalePolicy.Plan(src.Width, src.Height, Math.Clamp(requested, 1.0, 4.0), mode, edge, canvas);
	}

	/// <summary>
	/// 自动按模糊程度选比例，固定缩放绕过检测，关闭时直接超分。
	/// 透明图 Alpha 只在最终输出尺寸按原始 Alpha 合成一次。
	/// </summary>
	private static SKBitmap RunCoreOnBitmap(SKBitmap src, double requested, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, (int w, int h) canvas, BlurRepairMode blurRepairMode, BlurPreScalePlan? plan, bool trackMetrics = true, VideoTileBuffer? buffer = null, PhotoStripPng? strips = null)
	{
		int width = src.Width;
		int height = src.Height;
		double req = Math.Clamp(requested, 1.0, runner.NativeScale);
		if (plan != null) LogBlurPlan(runner, plan, blurRepairMode);
		if (plan != null && plan.ApplyPreScale)
		{
			return RunBlurPlan(src, plan, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, out _, out _, trackMetrics);
		}
		double scale = Math.Min(req, Math.Max((double)canvas.w / width, (double)canvas.h / height));
		AppDebug.LogD($"输出尺寸 {canvas.w}×{canvas.h} · 模型 {runner.NativeScale}x");
		progress?.Report((3, $"输出 {canvas.w}×{canvas.h}"));
		return RunCoreInner(src, scale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur,
			progress, ct, tileBuffer: buffer, imageTarget: canvas, trackMetrics: trackMetrics, strips: strips);
	}

	private static void LogBlurPlan(UpscaleRunner runner, BlurPreScalePlan plan, BlurRepairMode mode)
	{
		try
		{
			string cap = plan.OutputCapped ? $"（请求 {plan.DesiredOutputWidth}×{plan.DesiredOutputHeight}，受画布或可用内存限制）" : "";
			AppDebug.LogD($"模糊检测: E={plan.EdgeWidthPx:0.0}px · 模式={AppSettings.BlurRepairModeName((int)mode)} · 严重度={plan.Severity} · 两步法={plan.UsesTwoStep} · 输出 {plan.OutputWidth}×{plan.OutputHeight}{cap}");
			AppDebug.Log(plan.Message);
			if (runner.Model.Key == "lsdir-r3" && plan.Severity != BlurSeverity.None)
			{
				string advice = BlurPreScalePolicy.ModelAdviceFor(plan, BlurModelKind.Lsdir);
				if (advice.Length > 0)
				{
					AppDebug.LogD("糊图修复建议: " + advice);
				}
			}
		}
		catch
		{
		}
	}

	private static unsafe SKBitmap RunBlurPlan(SKBitmap originalSrc, BlurPreScalePlan plan, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, out int outW, out int outH, bool trackMetrics = true)
	{
		string stepText = plan.Step2Enabled
			? $"；Step2 {plan.Step2Scale:0.##}× → {plan.OutputWidth}×{plan.OutputHeight}"
			: "（单步完成）";
		AppDebug.LogD($"糊图修复执行: 原图 {originalSrc.Width}×{originalSrc.Height} → 预缩 {plan.PreScaleInputWidth}×{plan.PreScaleInputHeight} → 4× 模型输出 {plan.Step1ModelWidth}×{plan.Step1ModelHeight} → 修清 {plan.Step1OutputWidth}×{plan.Step1OutputHeight}{stepText}");
		progress?.Report((3, $"输出 {plan.OutputWidth}×{plan.OutputHeight}"));
		SKBitmap Render(SKBitmap source, int w, int h)
		{
			ct.ThrowIfCancellationRequested();
			return RunCoreInner(source, (double)w / source.Width, runner, denoise, clarity, sharpen,
				unsharp, dehaze, detail, deblur, progress, ct, skipEnhance: true, imageTarget: (w, h), trackMetrics: trackMetrics);
		}
		SKBitmap step1;
		using (var small = ResizeTo(originalSrc, plan.PreScaleInputWidth, plan.PreScaleInputHeight))
		{
			if (plan.Mode == BlurRepairMode.Auto && !runner.Model.ResidualAdd && !HasTransparency(originalSrc))
			{
				var pixels = new Span<byte>((void*)small.GetPixels(), checked(small.RowBytes * small.Height));
				BlurPreScalePolicy.RestoreLuma(pixels, small.RowBytes, small.Width, small.Height, ToGray8(small), ct);
				small.NotifyPixelsChanged();
			}
			step1 = Render(small, plan.Step1OutputWidth, plan.Step1OutputHeight);
		}
		if (plan.Step2Enabled)
		{
			using var intermediate = step1;
			step1 = Render(intermediate, plan.OutputWidth, plan.OutputHeight);
		}
		SKBitmap final = Enhance(step1, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, HasTransparency(originalSrc) ? originalSrc : null);
		outW = final.Width;
		outH = final.Height;
		AppDebug.LogD($"糊图修复完成: 输出 {outW}×{outH}（模型 {runner.Model.Label}）");
		return final;
	}

	/// <summary>8bit 灰度（BT.601 权重，与去重灰度口径一致），供 BlurPreScalePolicy 估计边缘模糊宽度。</summary>
	public unsafe static byte[] ToGray8(SKBitmap bmp)
	{
		int w = bmp.Width;
		int h = bmp.Height;
		byte[] gray = new byte[checked(w * h)];
		SKBitmap? copy = null;
		SKBitmap use = bmp;
		if (bmp.ColorType != SKColorType.Bgra8888 && bmp.ColorType != SKColorType.Rgba8888)
		{
			copy = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
			bmp.CopyTo(copy, SKColorType.Bgra8888);
			use = copy;
		}
		try
		{
			bool rgba = use.ColorType == SKColorType.Rgba8888;
			int rOff = rgba ? 0 : 2;
			int bOff = rgba ? 2 : 0;
			byte* basePtr = (byte*)use.GetPixels();
			int stride = use.RowBytes;
			for (int y = 0; y < h; y++)
			{
				byte* row = basePtr + (long)y * stride;
				int dst = y * w;
				for (int x = 0; x < w; x++)
				{
					byte* p = row + x * 4;
					gray[dst + x] = (byte)((p[rOff] * 77 + p[1] * 150 + p[bOff] * 29) >> 8);
				}
			}
		}
		finally
		{
			copy?.Dispose();
		}
		return gray;
	}

	private static SKBitmap DecodeForProcessing(string input, double requested, int maxOutputSide,
		long maxComposeBytes, out (int w, int h) canvas)
	{
		var (w, h) = FrameTools.PhotoDimensions(input);
		var size = PhotoSizePolicy.Plan(w, h, requested,
			maxComposeBytes < 0 ? PhotoBudget() : maxComposeBytes == 0 ? ComposeBudgetBytes : maxComposeBytes, maxOutputSide);
		canvas = (size.W, size.H);
		MemoryGuard.Require(checked(size.InputPixels * 8 + (64L << 20)), "图片解码");
		if (size.Limited) AppDebug.Log($"[图片] {w}×{h} 按可用内存与画布上限输出 {size.W}×{size.H}");
		var decoded = FrameTools.DecodeScaled(input, size.DecodeSide, out _);
		if (decoded.Width == size.InputW && decoded.Height == size.InputH) return decoded;
		using (decoded) return ResizeTo(decoded, size.InputW, size.InputH);
	}

	private static (int w, int h) OutSize(int sw, int sh, double scale)
	{
		return (w: Math.Max(1, (int)Math.Round((double)sw * scale)), h: Math.Max(1, (int)Math.Round((double)sh * scale)));
	}

	// 视频每帧都会进入 RunCoreInner；同一分块布局只记一次日志，避免逐帧落盘写日志。
	private static readonly object _tileLayoutLogLock = new object();

	private static bool _tileLayoutLogSeen;

	private static long _tileLayoutLogKey;

	private static SKBitmap RunCoreInner(SKBitmap src, double scale, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, SKBitmap? alphaRefOverride = null, bool skipEnhance = false, VideoUpscalePlan? videoTarget = null, VideoTileBuffer? tileBuffer = null, (int w, int h)? imageTarget = null, SKBitmap? nextFrame = null, int videoTileSize = 0, bool trackMetrics = true, PhotoStripPng? strips = null)
	{
		int width = src.Width;
		int height = src.Height;
		(int w, int h) tuple = videoTarget == null ? imageTarget ?? OutSize(width, height, scale) : (videoTarget.W, videoTarget.H);
		int item = tuple.w;
		int item2 = tuple.h;
		bool flag = videoTarget == null && HasTransparency(src);
		// Blur-repair passes have their own restoration and may run twice.
		// Never enhance their intermediate or a premultiplied transparent edge.
		bool correctAnime = !flag && !skipEnhance;
		bool tightenEdges = correctAnime && runner.Model.Key == "artcnn-c4f32-ds";
		long canvasBytes = checked((long)item * item2 * 4);
		long canvases = canvasBytes * (flag ? 3 : 2);
		tileBuffer ??= new VideoTileBuffer();
		tileBuffer.StartFrame();
		var timing = tileBuffer.Trial != null ? JobThrottle.TimingSnapshot() : default;
		int cap = DeviceCapabilities.TileInput;
		if (runner.Model.TileInputCap > 0) cap = Math.Min(cap, runner.Model.TileInputCap);
		long? available = MemoryGuard.AvailableBytes(refresh: videoTarget == null || videoTarget.SoftwareHevc);
		if (videoTarget != null)
		{
			cap = InferenceMemoryPolicy.VideoTileCap(cap, runner.Model.Key == "general-x4v3" && runner.UseGpu ? 4 : runner.NativeScale, available,
				videoTarget.Pixels, videoTarget.SoftwareHevc, videoTileSize);
		}
		var device = runner.UseGpu ? DeviceCapabilities.Adreno : AdrenoClass.Other;
		if (runner.UseGpu && runner.Latency.Limit != int.MaxValue &&
			runner.Latency.Recover(System.Environment.TickCount64,
				JobThrottle.Resumed && !JobPause.Paused && !MemoryGuard.TrimRequested &&
				available >= 1536L * InferenceMemoryPolicy.MiB && JobThrottle.CurrentThermalHeadroom() >= .45))
			AppDebug.LogD("GPU 持续恢复，下一轮按设备与内存上限逐步恢复分块");
		bool adreno = device != AdrenoClass.Other;
		if (adreno)
		{
			// A 2x/3x output graph can still materialize 4x intermediate textures.
			bool heavy = runner.NativeScale >= 4 || runner.Model.VideoX2Param.Length > 0 ||
				runner.Model.VideoX3Param.Length > 0 || runner.Model.Key == "animevideov3" || runner.Model.ResidualAdd;
			cap = Math.Min(runner.Latency.Limit, AdrenoTilePolicy.Cap(device, cap, heavy,
				!runner.GpuFp16 && !runner.GpuMixed, available));
		}
		var maliDevice = runner.UseGpu && !adreno ? DeviceCapabilities.Mali : MaliClass.Other;
		bool mali = maliDevice != MaliClass.Other;
		if (mali)
		{
			bool heavy = runner.NativeScale >= 4 || runner.Model.VideoX2Param.Length > 0 ||
				runner.Model.VideoX3Param.Length > 0 || runner.Model.Key == "animevideov3" || runner.Model.ResidualAdd;
			cap = Math.Min(runner.Latency.Limit, MaliTilePolicy.Cap(maliDevice, cap, heavy,
				!runner.GpuFp16 && !runner.GpuMixed, available));
		}
		bool cpuPool = videoTarget != null && !runner.UseGpu && !runner.UseNpu && !runner.Model.ResidualAdd &&
			InferenceMemoryPolicy.UseCpuTilePool(available, videoTarget.RequiredBytes, System.Environment.Is64BitProcess,
				MemoryGuard.TrimRequested, tileBuffer.PoolActive);
		// Keep AnimeVideoV3's original tile grid. Changing the extent moves
		// the feather seams and can alter decoded output even with the same model.
		if (cpuPool) cap = Math.Min(InferenceMemoryPolicy.CpuPoolCap(available, videoTarget!.RequiredBytes,
				runner.Model.Key == "general-x4v3" && runner.NativeScale == 2 && !videoTarget.SoftwareHevc, tileBuffer.PoolActive), cap);
		int desiredTile = runner.UseNpu && runner.NpuTileSide > 0
			? runner.NpuTileSide
			: InferenceMemoryPolicy.Tile(cap, available, canvases,
				runner.Model.LargeWorkspace, MemoryGuard.TrimRequested);
		int previous = tileBuffer.Window.Current;
		int tileInput = runner.UseNpu && runner.NpuTileSide > 0
			? runner.NpuTileSide
			: tileBuffer.Window.Select(desiredTile, System.Environment.TickCount64);
		bool smaller = previous > tileInput;
		// The video path shares a dynamic net across all edge geometries.
		bool compact = adreno || videoTarget != null || MemoryGuard.Constrained || tileInput <= 384;
		if ((smaller && !cpuPool) || (compact && !tileBuffer.Compact)) tileBuffer.Trim();
		tileBuffer.Compact = compact;
		// ArtCNN has seven 3x3 layers per doubling (11 input pixels at
		// 4x). Leave additional context for chroma resampling and blending.
		int margin = runner.Model.Key == "artcnn-c4f32-ds" ? 18 :
			runner.Model.Key == "animevideov3" ? 24 : 32;
		bool npuStaticPad = runner.UseNpu && runner.NpuTileSide > 0;
		bool usePadded = runner.UsesPaddedGraph || npuStaticPad;
		int npuRawTile = npuStaticPad
			? Math.Max(64, runner.NpuTileSide - Math.Max(0, runner.Prepad) * 2)
			: tileInput;
		if (npuStaticPad)
		{
			margin = Math.Min(margin, Math.Max(8, npuRawTile / 4));
		}
		bool balance = !npuStaticPad && (cpuPool || (adreno && !runner.Model.ResidualAdd));
		int tileW = npuStaticPad ? npuRawTile : (balance ? InferenceMemoryPolicy.BalancedExtent(width, tileInput, margin) : tileInput);
		int tileH = npuStaticPad ? npuRawTile : (balance ? InferenceMemoryPolicy.BalancedExtent(height, tileInput, margin) : tileInput);
		ConfigureCache(compact, smaller && !cpuPool, cpuPool ? (tileW, tileH) : default);
		if (previous != tileInput || tileBuffer.PoolActive != cpuPool)
			AppDebug.LogD($"自适应分块 {tileW}×{tileH} · 可用预算 {available >> 20} MiB · CPU 工作区复用 {cpuPool} · Adreno {device}");
		tileBuffer.PoolActive = cpuPool;
		// Real-CUGAN 及 NPU 静态分块统一补到同一对「最大块预填充尺寸」再推理：
		// ncnn 每个 Net 的本地池会保留峰值工作区；NPU 则确保任意分辨率仅编译 1 个静态 QNN HTP 图。
		int residNetW = 0;
		int residNetH = 0;
		if (npuStaticPad)
		{
			residNetW = runner.NpuTileSide;
			residNetH = runner.NpuTileSide;
		}
		else if (runner.UsesPaddedGraph)
		{
			int pad = Math.Max(0, runner.Prepad);
			int align = Math.Max(1, runner.Align);
			int maxRawW = Math.Min(width, tileInput);
			int maxRawH = Math.Min(height, tileInput);
			int alignedW = ((maxRawW + align - 1) / align) * align;
			int alignedH = ((maxRawH + align - 1) / align) * align;
			residNetW = alignedW + pad * 2;
			residNetH = alignedH + pad * 2;
		}
		// animevideov3 主干 18 层 3x3，另留 2px 给采样及 4px 给贴回邻域。
		// 步长和裁剪共用同一个边界。
		int stepX = tileW - 2 * margin, stepY = tileH - 2 * margin;
		int num2 = width <= tileW ? 1 : 1 + (width - tileW + stepX - 1) / stepX;
		int num3 = height <= tileH ? 1 : 1 + (height - tileH + stepY - 1) / stepY;
		int num4 = num2 * num3;
		if (!runner.UseNpu && !runner.UseGpu && !runner.Model.ResidualAdd && !runner.Model.IsPlus &&
			tileBuffer.CpuThreads == 0 && num4 > 1 && (long)width * height >= 960L * 540)
			tileBuffer.CpuThreads = SelectCpuThreads(runner, (long)width * height, ct);
		var reuse = tileBuffer.Reuse;
		bool canCompare = videoTarget != null && !runner.Model.ResidualAdd && num4 > 1 &&
			src.ColorType == SKColorType.Bgra8888 && !MemoryGuard.TrimRequested;
		reuse.Begin((tileW << 16) | tileH, num4, canCompare
			? InferenceMemoryPolicy.ReuseLimit(canvasBytes, available, MemoryGuard.TrimRequested) : 0);
		bool lookAhead = canCompare && nextFrame != null && nextFrame.Width == width && nextFrame.Height == height &&
			nextFrame.ColorType == src.ColorType && nextFrame.AlphaType == src.AlphaType;
		if (num4 > 1)
		{
			long tileLayoutKey = ((long)num2 << 48) | ((long)num3 << 32) | ((long)tileW << 16) | (uint)tileH;
			bool logLayout;
			lock (_tileLayoutLogLock)
			{
				logLayout = !_tileLayoutLogSeen || _tileLayoutLogKey != tileLayoutKey;
				if (logLayout)
				{
					_tileLayoutLogSeen = true;
					_tileLayoutLogKey = tileLayoutKey;
				}
			}
			if (logLayout)
			{
				AppDebug.LogD($"[分块布局] {num2}×{num3}，共 {num4} 块，尺寸 {tileW}×{tileH}，单侧重叠 {margin} px");
			}
		}
		int nativeScale = runner.NativeScale;
		// P0-1: 目标倍率小于模型 native 倍率(2x < 4x)时,直接按目标尺寸建画布,
		// 每块按 目标/源 比例绘制到位;不再先分配 native 4x 整帧画布、末尾再整帧 Resize 回目标。
		// num5/num6 是“目标像素 / 源像素”;相邻块共用同一取整公式,边界严格对齐。
		double num5 = (double)item / (double)width;
		double num6 = (double)item2 / (double)height;
		int multiple = item / width;
		bool reconstruct = correctAnime && runner.Model.Key == "animevideov3" &&
			src.ColorType == SKColorType.Bgra8888 && multiple is >= 2 and <= 4 &&
			item == width * multiple && item2 == height * multiple;
		if (flag || reconstruct || videoTarget != null || num3 <= 1) strips = null;
		int canvasRows = strips == null ? item2 : PhotoStripPng.WindowHeight(item2, tileH, num6);
		if (strips != null)
		{
			canvases = checked((long)item * canvasRows * 4 + item * 3 + 1);
			AppDebug.LogD($"[图片分条] {item}×{item2}，滚动画布 {canvasRows} 行");
		}
		MemoryGuard.Require(canvases + (64L << 20), "超分", refresh: false);
		SKBitmap sKBitmap3 = new SKBitmap(new SKImageInfo(item, canvasRows, SKColorType.Bgra8888, SKAlphaType.Opaque));
		// 所有分块(含直写)都覆盖完整目标矩形且输出不透明,无需先整幅清黑再覆盖一次。
		int num7 = 0;
		long extraTileBytes = (usePadded
			? (long)residNetW * residNetH * nativeScale * nativeScale * 3L * sizeof(float)
			: (long)tileW * tileH * nativeScale * nativeScale * 3L * sizeof(float))
			+ (runner.ResidualAdd ? (long)tileW * tileH * 3L * sizeof(float) : 0L);
		bool asyncComposite = (runner.UseGpu || runner.UseNpu) && num4 > 1 &&
			InferenceMemoryPolicy.AllowAsyncTileComposite(available, MemoryGuard.TrimRequested, extraTileBytes, runner.UseNpu || usePadded);
		int jobGear = videoTarget == null ? AppSettings.PerfGear : JobThrottle.ActiveGear;
		Task? pendingComposite = null;
		void WaitPendingComposite()
		{
			if (pendingComposite == null) return;
			var t = pendingComposite;
			pendingComposite = null;
			t.GetAwaiter().GetResult();
		}
		void WaitPendingCompositeQuietly()
		{
			if (pendingComposite == null) return;
			var t = pendingComposite;
			pendingComposite = null;
			try { t.GetAwaiter().GetResult(); } catch { }
		}
		try
		{
			if (sKBitmap3.GetPixels() == 0 || sKBitmap3.RowBytes < (long)item * 4)
				throw new InvalidOperationException("超分画布像素缓冲无效");
			// 分块绘制共用一个光栅画布和画笔;直接写入路径不经过 Skia。
			using SKCanvas sKCanvas3 = new SKCanvas(sKBitmap3);
			using SKPaint sKPaint3 = new SKPaint
			{
				FilterQuality = SKFilterQuality.High
			};
			bool directNative = videoTarget != null && item == width * nativeScale && item2 == height * nativeScale;
			bool photo = videoTarget == null;
			double completedPhotoMs = 0;
			bool advise = photo && trackMetrics && runner.Model.IsPlus;
			if (photo && trackMetrics) JobMetrics.Stage("图片分块推理");
			try
			{
				int stripTop = 0;
				for (int i = 0; i < num3; i++)
				{
					int paintedBottom = stripTop;
					for (int j = 0; j < num2; j++)
					{
						if (photo) JobPause.Wait(ct);
						else ct.ThrowIfCancellationRequested();
						MemoryGuard.Require(48L << 20, "超分分块", refresh: false);
						if (photo && trackMetrics) JobMetrics.SetTile(num7 + 1, num4, completedPhotoMs);
						else if (trackMetrics) JobMetrics.SetTile(num7 + 1, num4);
						tileBuffer.GpuCompletedAt = 0;
						long pausedAtStart = photo && trackMetrics ? JobPause.TotalPausedMs : 0;
						double inferenceAtStart = tileBuffer.InferenceMs;
						long tileStart = Stopwatch.GetTimestamp();
						int num8 = j * stepX;
						int num9 = i * stepY;
						int num10 = Math.Min(tileW, width - num8);
						int num11 = Math.Min(tileH, height - num9);
						int slot = i * num2 + j;
						// Release optional working sets at a safe point between calls.
						// Keep the current frame's coordinates, then shrink the next frame.
						if (asyncComposite && (MemoryGuard.Constrained || (!runner.UseGpu && !runner.UseNpu)))
						{
							WaitPendingComposite();
							asyncComposite = false;
							tileBuffer.TrimAlt();
						}
						if (videoTarget != null && (tileBuffer.PoolActive || canCompare) && MemoryGuard.Constrained)
						{
							WaitPendingComposite();
							if (tileBuffer.PoolActive) ConfigureCache(true, true, default);
							tileBuffer.PoolActive = false;
							lookAhead = canCompare = false;
							reuse.Clear();
							AppDebug.LogD("可用内存下降，已回收超分工作区和分块缓存");
						}
						bool hit = reuse.Has(slot);
						bool keep = lookAhead && VideoTileReuse.SameRegion(src.GetPixelSpan(), src.RowBytes,
							nextFrame!.GetPixelSpan(), nextFrame.RowBytes, num8, num9, num10, num11);
						if (hit)
						{
							WaitPendingComposite();
							JobPause.Wait(ct);
						}
						using (SKBitmap sKBitmap4 = new SKBitmap())
						{
							// 共享只读源像素，沿实际行跨度读取，不再为每个块分配和绘制一份副本。
							if (!src.ExtractSubset(sKBitmap4, new SKRectI(num8, num9, num8 + num10, num9 + num11)))
								throw new InvalidOperationException("无法读取图片分块");
							// 单块(小图)保持旧的心跳文案与 50% 进度,多块才报“分块 n/m”。
							int num31 = ((num4 == 1) ? 50 : (5 + (int)(85.0 * (double)num7 / (double)num4)));
							string text = ((num4 == 1) ? "超分中" : $"分块 {Math.Min(num7 + 1, num4)}/{num4}");
							// 先完成推理再抓取羽化旧像素,直写路径也不会提前覆盖仍要被邻块读取的区域。
							float[]? planes = null;
							float[]? residual = null;
							float[]? rawPlanes = null;
							bool outputIsNhwc = false;
							int outW = 0;
							int outH = 0;
							int tileRawW = 0;
							int tileRawH = 0;
							if (!hit && usePadded)
							{
								residual = RunResidualTileInferenceCore(sKBitmap4, runner, num31, text, progress, ct, residNetW, residNetH, tileBuffer, out tileRawW, out tileRawH, out rawPlanes, out outputIsNhwc, out outW, out outH, tightenEdges, WaitPendingComposite, asyncComposite, videoTarget != null, jobGear);
							}
							else if (!hit)
							{
								planes = RunTileInference(sKBitmap4, runner, num31, text, progress, ct, out outW, out outH, tileBuffer, tightenEdges, WaitPendingComposite);
							}
							// 严格按 0 -> N-1 顺序写画布和羽化，上一块后台写完后再提交本块。
							WaitPendingComposite();
							int num12 = ((j != 0) ? margin : 0);
							int num13 = ((i != 0) ? margin : 0);
							int num14 = ((j == num2 - 1) ? num10 : (num10 - margin));
							int num15 = ((i == num3 - 1) ? num11 : (num11 - margin));
							int num16 = num14 - num12;
							int num17 = num15 - num13;
							if (num16 <= 0 || num17 <= 0)
							{
								continue;
							}
							int num18 = (int)Math.Round((double)(num8 + num12) * num5);
							int num19 = (int)Math.Round((double)(num9 + num13) * num6);
							int num20 = (int)Math.Round((double)(num8 + num12 + num16) * num5) - num18;
							int num21 = (int)Math.Round((double)(num9 + num13 + num17) * num6) - num19;
							if (num20 <= 0 || num21 <= 0)
							{
								continue;
							}
							// 目标倍率 < native 时每块要单独重采样;带上 4~8 源像素的邻域,
							// 避免块边界被“边缘像素钳制”采样出 1px 接缝(相邻块的重叠覆盖同一个边界,值一致)。
							int num22 = margin == 24 ? 4 : 8;
							// 多块羽化：向已绘制的左/上邻块各扩展约 32 目标像素的源重叠带,
							// 在目标画布上按线性权重混合新块与旧块;单块不扩展不触发。
							int featherSrcX = (num4 > 1 && j > 0) ? Math.Min(margin, Math.Max(1, (int)Math.Ceiling(32.0 / Math.Max(0.001, num5)))) : 0;
							int featherSrcY = (num4 > 1 && i > 0) ? Math.Min(margin, Math.Max(1, (int)Math.Ceiling(32.0 / Math.Max(0.001, num6)))) : 0;
							int padL = Math.Max(num22, featherSrcX);
							int padT = Math.Max(num22, featherSrcY);
							int num23 = Math.Max(0, num12 - padL);
							int num24 = Math.Max(0, num13 - padT);
							int num25 = Math.Min(num10, num14 + num22);
							int num26 = Math.Min(num11, num15 + num22);
							int num27 = (int)Math.Round((double)(num8 + num23) * num5);
							int num28 = (int)Math.Round((double)(num9 + num24) * num6);
							int num29 = (int)Math.Round((double)(num8 + num25) * num5);
							int num30 = (int)Math.Round((double)(num9 + num26) * num6);
							int seamX = (num4 > 1 && j > 0) ? (int)Math.Round((double)(num8 + num12) * num5) : num27;
							int seamY = (num4 > 1 && i > 0) ? (int)Math.Round((double)(num9 + num13) * num6) : num28;
							if (strips != null)
							{
								// Round on the full canvas before translating to the window.
								paintedBottom = num30;
								num28 -= stripTop;
								num30 -= stripTop;
								seamY -= stripTop;
								if (num28 < 0 || num30 > canvasRows)
									throw new InvalidDataException("图片分条重叠范围异常");
							}
							bool capturedHit = hit;
							bool capturedKeep = keep;
							bool capturedResidual = runner.ResidualAdd;
							bool capturedPadded = usePadded;
							bool capturedNhwc = outputIsNhwc;
							int capturedOutW = outW;
							int capturedOutH = outH;
							int capturedRawW = tileRawW;
							int capturedRawH = tileRawH;
							float[]? capturedPlanes = planes;
							float[]? capturedResid = residual;
							float[]? capturedRaw = rawPlanes;
							void Composite()
							{
								byte[]? featherOldTop = null;
								byte[]? featherOldLeft = null;
								if (num4 > 1)
								{
									int topBandH = seamY - num28;
									if (topBandH > 0 && num29 > num27)
									{
										featherOldTop = CaptureRect(sKBitmap3, num27, num28, num29 - num27, topBandH, tileBuffer, true);
									}
									int leftBandW = seamX - num27;
									int leftBandY = Math.Max(num28, seamY);
									int leftBandH = num30 - leftBandY;
									if (leftBandW > 0 && leftBandH > 0)
									{
										featherOldLeft = CaptureRect(sKBitmap3, num27, leftBandY, leftBandW, leftBandH, tileBuffer, false);
									}
								}
								if (!capturedHit && directNative && !capturedResidual &&
									((capturedPadded && capturedOutW >= capturedRawW * nativeScale && capturedOutH >= capturedRawH * nativeScale) ||
									 (!capturedPadded && capturedOutW == num10 * nativeScale && capturedOutH == num11 * nativeScale)))
								{
									float[] srcBuf = capturedPadded ? capturedResid! : capturedPlanes!;
									if (capturedNhwc)
									{
										WriteNhwcRegion(srcBuf, capturedOutW, capturedOutH, sKBitmap3, num27, num28,
											num23 * nativeScale, num24 * nativeScale,
											(num25 - num23) * nativeScale, (num26 - num24) * nativeScale);
									}
									else
									{
										WritePlanesRegion(srcBuf, capturedOutW, capturedOutH, sKBitmap3, num27, num28,
											num23 * nativeScale, num24 * nativeScale,
											(num25 - num23) * nativeScale, (num26 - num24) * nativeScale);
									}
								}
								else if (!capturedHit)
								{
									using SKBitmap tile = capturedResidual
										? ComposeCuganResidual(capturedRaw!, capturedRawW, capturedRawH, capturedResid!, capturedOutW, capturedOutH)
										: capturedPadded
											? (capturedNhwc
												? BitmapFromNhwcRegion(capturedResid!, capturedOutW, capturedOutH, capturedRawW * nativeScale, capturedRawH * nativeScale)
												: BitmapFromPlanesRegion(capturedResid!, capturedOutW, capturedOutH, capturedRawW * nativeScale, capturedRawH * nativeScale))
											: BitmapFromPlanes(capturedPlanes!, capturedOutW, capturedOutH);
									sKCanvas3.DrawBitmap(tile,
										new SKRect(num23 * nativeScale, num24 * nativeScale, num25 * nativeScale, num26 * nativeScale),
										new SKRect(num27, num28, num29, num30), sKPaint3);
									sKCanvas3.Flush();
								}
								// A tile hit replaces only the unblended model output. Still
								// blend neighbours and run postprocessing afresh.
								if (canCompare)
									reuse.Transfer(slot, WritableCanvas(sKBitmap3), sKBitmap3.RowBytes,
										num27, num28, num29 - num27, num30 - num28, capturedKeep);
								if (num4 > 1 && (featherOldTop != null || featherOldLeft != null))
								{
									BlendFeather(sKBitmap3, num27, num28, num29, num30, seamX, seamY, featherOldTop, featherOldLeft);
								}
							}
							if (asyncComposite && (runner.UseGpu || runner.UseNpu) && !hit && (slot < num4 - 1))
							{
								tileBuffer.SwapOutputSlot();
								pendingComposite = Task.Run(Composite);
							}
							else
							{
								Composite();
							}
						}
						if (advise && JobMetrics.SlowPhotoAdvice(runner.Model.IsPlus, num4,
							tileBuffer.InferenceCalls, tileBuffer.InferenceMs) is { } hint)
						{
							JobMetrics.SetHint(hint);
							AppDebug.LogD(hint);
							advise = false;
						}
						int gear = photo ? AppSettings.PerfGear : JobThrottle.ActiveGear;
						if (gear < 3)
						{
							bool gpuGap = photo && slot + 1 < num4 && tileBuffer.GpuCompletedAt != 0;
							JobThrottle.AfterTile(gear, Stopwatch.GetElapsedTime(tileStart).TotalMilliseconds, ct,
								gpuGap ? tileBuffer.GpuCallMs : 0,
								gpuGap ? Stopwatch.GetElapsedTime(tileBuffer.GpuCompletedAt).TotalMilliseconds : 0);
						}
						if (photo && trackMetrics)
						{
							double elapsed = Stopwatch.GetElapsedTime(tileStart).TotalMilliseconds;
							completedPhotoMs += Math.Max(tileBuffer.InferenceMs - inferenceAtStart,
								elapsed - (JobPause.TotalPausedMs - pausedAtStart));
						}
						num7++;
						if (num4 > 1)
						{
							progress?.Report((5 + (int)(85.0 * (double)num7 / (double)num4), $"分块 {num7}/{num4}"));
						}
					}
					if (strips != null)
					{
						WaitPendingComposite();
						sKCanvas3.Flush();
						int next = i + 1 == num3 ? item2 : (int)Math.Round((i + 1) * stepY * num6);
						strips.WriteRows(WritableCanvas(sKBitmap3), sKBitmap3.RowBytes, next, paintedBottom, ct);
						sKBitmap3.NotifyPixelsChanged();
						stripTop = next;
					}
				}
				WaitPendingComposite();
			}
			finally
			{
				WaitPendingCompositeQuietly();
				tileBuffer.TrimAlt();
			}
			// Run once on the finished canvas, after all seams and cached tiles.
			if (reconstruct)
			{
				sKCanvas3.Flush();
				AnimeReconstruction.Apply(src.GetPixelSpan(), src.RowBytes, width, height,
					WritableCanvas(sKBitmap3), sKBitmap3.RowBytes, multiple, ct);
				sKBitmap3.NotifyPixelsChanged();
				GC.KeepAlive(src);
			}
		}
		catch
		{
			sKBitmap3.Dispose();
			throw;
		}
		finally
		{
			if (trackMetrics) JobMetrics.SetTile(0, 0);
		}
		if (tileBuffer.Trial is { } trial && trial.Device == runner.Device &&
			timing.Accept(JobThrottle.TimingSnapshot(), ct.IsCancellationRequested, tileBuffer.InferenceCalls, num4))
			trial.Observe(tileBuffer.InferenceMs, width, height);
		// Streamed rows have already been composed and written. The caller
		// owns the window only for disposal and finalizes the PNG separately.
		if (strips != null) return sKBitmap3;
		SKBitmap bmp = sKBitmap3;
		// 目标画布就是 item×item2,这里只是兜底(理论上永远不触发);保留以防尺寸约定被后续改动破坏。
		if (bmp.Width != item || bmp.Height != item2)
		{
			bmp = ResizeTo(sKBitmap3, item, item2);
			sKBitmap3.Dispose();
		}
		if (skipEnhance)
		{
			return bmp;
		}
		return Enhance(bmp, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, alphaRefOverride ?? (flag ? src : null));
	}

	// Retry only after the native invocation has returned. An in-flight
	// extractor still owns its buffers and cannot safely be aborted by a timer.
	private static float[] InferChecked(UpscaleRunner runner, float[] input, int width, int height,
		VideoTileBuffer buffer, CancellationToken ct, out int resultW, out int resultH,
		int rawW = 0, int rawH = 0, Action? beforeFallback = null)
		=> InferCheckedCore(runner, input, width, height, buffer, ct, out resultW, out resultH, out _, rawW, rawH, beforeFallback, useOutputBuffer: false, inputIsNhwc: false, video: true, perfGear: JobThrottle.ActiveGear);

	private static float[] InferCheckedCore(UpscaleRunner runner, float[] input, int width, int height,
		VideoTileBuffer buffer, CancellationToken ct, out int resultW, out int resultH, out bool outputIsNhwc,
		int rawW = 0, int rawH = 0, Action? beforeFallback = null,
		bool useOutputBuffer = false, bool inputIsNhwc = false, bool video = true, int perfGear = 2)
	{
		bool residual = runner.ResidualAdd;
		outputIsNhwc = false;
		for (int attempt = 0; ; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			bool npu = runner.UseNpu;
			bool paddedGraph = runner.UsesPaddedGraph || npu || rawW > 0;
			bool gpu = !npu && runner.UseGpu;
			bool passBuffer = npu || useOutputBuffer || !paddedGraph;
			try
			{
				if (npu)
				{
					using var npuGuard = new UpscaleNpuWatch(runner.Model.Key);
					var net = NpuForSize(width, height, runner, video, perfGear);
					ct.ThrowIfCancellationRequested();
					long start = Stopwatch.GetTimestamp();
					float[] output;
					int channels;
					if (inputIsNhwc && net.SupportsNhwc)
					{
						output = net.RunNhwc(input, width, height, 3, out resultW, out resultH, out channels, passBuffer ? buffer : null);
						outputIsNhwc = true;
					}
					else
					{
						if (inputIsNhwc)
						{
							float[] nchw = buffer.AcquireInput(checked(width * height * 3));
							NhwcPixelLayout.NhwcToNchw(input, width, height, nchw);
							input = nchw;
							inputIsNhwc = false;
						}
						output = net.Run(input, width, height, 3, out resultW, out resultH, out channels, passBuffer ? buffer : null);
						outputIsNhwc = false;
					}
					ct.ThrowIfCancellationRequested();
					double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
					buffer.RecordTile(elapsed);
					if (paddedGraph)
					{
						ValidateCuganOutput(output, resultW, resultH, channels, rawW, rawH, width, height, runner.NativeScale);
					}
					else if (channels != 3 || resultW != width * runner.NativeScale || resultH != height * runner.NativeScale)
					{
						throw new InvalidOperationException($"NPU 输出形状异常: {resultW}×{resultH}×{channels}");
					}
					ReadOnlySpan<float> outSlice = output.AsSpan(0, checked(resultW * resultH * channels));
					string? npuBad = residual
						? GpuQualify.InspectResidualTile(outSlice)
						: GpuQualify.InspectTile(outSlice);
					if (npuBad != null) throw new InvalidOperationException("NPU 输出不合格: " + npuBad);
					return output;
				}
				// A parallel renderer may have disabled the NPU after NHWC preparation.
				if (inputIsNhwc)
				{
					float[] nchw = buffer.AcquireInput(checked(width * height * 3));
					NhwcPixelLayout.NhwcToNchw(input, width, height, nchw);
					input = nchw;
					inputIsNhwc = false;
				}
				bool watch = gpu && DeviceCapabilities.Adreno != AdrenoClass.Other;
				bool watchMali = gpu && !watch && DeviceCapabilities.Mali != MaliClass.Other;
				using var guard = watch || watchMali ? new UpscaleGpuWatch(runner.Model.Key) : null;
				var ncnnNet = NcnnForSize(width, height, runner, buffer.CpuThreads, gpu);
				ct.ThrowIfCancellationRequested();
				bool wasForeground = JobThrottle.Resumed;
				long bgEpoch = JobThrottle.BackgroundTransitions;
				long pausedBefore = JobPause.TotalPausedMs;
				long nStart = Stopwatch.GetTimestamp();
				float[] nOutput = ncnnNet.Run(input, width, height, 3, out resultW, out resultH,
					out int nChannels, passBuffer ? buffer : null);
				outputIsNhwc = false;
				ct.ThrowIfCancellationRequested();
				double nElapsed = Stopwatch.GetElapsedTime(nStart).TotalMilliseconds;
				buffer.RecordTile(nElapsed);
				if (gpu && nElapsed >= 250)
				{
					buffer.GpuCompletedAt = Stopwatch.GetTimestamp();
					buffer.GpuCallMs = nElapsed;
				}
				bool disturbed = !wasForeground || !JobThrottle.Resumed
					|| JobThrottle.BackgroundTransitions != bgEpoch
					|| JobPause.Paused || JobPause.TotalPausedMs != pausedBefore;
				if (watch || watchMali)
				{
					if (runner.Latency.Observe(Math.Max(width, height), nElapsed, disturbed))
						AppDebug.Log($"超分 GPU 单块耗时 {nElapsed:0} ms，下次绘制时分块上限调整为 {runner.Latency.Limit}");
					else if (disturbed && nElapsed >= 1500)
						AppDebug.LogD($"超分 GPU 单块耗时 {nElapsed:0} ms（期间切后台或暂停，跳过分块收缩）");
				}
				string? bad;
				ReadOnlySpan<float> nOutSlice = nOutput.AsSpan(0, checked(resultW * resultH * nChannels));
				if (paddedGraph)
				{
					ValidateCuganOutput(nOutput, resultW, resultH, nChannels, rawW, rawH, width, height, runner.NativeScale);
					bad = residual
						? GpuQualify.InspectResidualTile(nOutSlice)
						: GpuQualify.InspectTile(nOutSlice);
				}
				else
				{
					if (nChannels != 3 || resultW != width * runner.NativeScale || resultH != height * runner.NativeScale)
						throw new InvalidOperationException($"超分输出形状异常: {resultW}×{resultH}×{nChannels}");
					bad = GpuQualify.InspectTile(nOutSlice);
				}
				if (bad != null) throw new InvalidOperationException("超分输出不合格: " + bad);
				return nOutput;
			}
			catch (Exception ex) when (npu && attempt == 0 && ex is InvalidOperationException or ExternalException
				or IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException
				or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
			{
				ct.ThrowIfCancellationRequested();
				beforeFallback?.Invoke();
				runner.UseNpu = false;
				runner.UseGpu = false;
				runner.TimingKey = "";
				runner.GpuMixed = false;
				outputIsNhwc = false;
				string runnerVariant = runner.NativeScale == 2 ? "#x2" : runner.NativeScale == 3 ? "#x3" : "#native";
				_npuGateDead[NpuGateKey(runner.Model, runnerVariant)] = "NPU 实际分块推理失败";
				if (runner.NpuCacheKey.Length > 0 && ex is not MemoryBudgetException)
					SaveNpuCacheEntry(runner.NpuCacheKey, false, 0, 0, "NPU 实际分块推理失败");
				buffer.Trial = null;
				buffer.Reuse.Clear();
				if (Volatile.Read(ref _inFlight) <= 1)
				{
					RetireNets();
					FlushRetired(betweenTiles: true);
				}
				AppDebug.Log($"超分 NPU 异常（{width}×{height}，{ex.GetType().Name}），切换 CPU 重算当前块");
			}
			catch (Exception ex) when (gpu && ex is InvalidOperationException or ExternalException)
			{
				QuarantineGpu(runner);
				ct.ThrowIfCancellationRequested();
				beforeFallback?.Invoke();
				runner.UseGpu = false;
				runner.TimingKey = "";
				runner.GpuMixed = false;
				outputIsNhwc = false;
				buffer.Trial = null;
				buffer.Reuse.Clear();
				AppDebug.Log($"超分 GPU 异常（{width}×{height}，{ex.GetType().Name}），切换 CPU 重算当前块");
			}
		}
	}

	private static float[] RunTileInference(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct, out int outW, out int outH, VideoTileBuffer tileBuffer, bool tightenEdges, Action? beforeFallback = null)
	{
		int width = src.Width;
		int height = src.Height;
		int num = checked(3 * height * width);
		float[] array = tileBuffer.AcquireInput(num);
		FillPixelArray(src, array, width, height);
		JobPause.Wait(ct);
		ct.ThrowIfCancellationRequested();
		outW = checked(width * runner.NativeScale);
		outH = checked(height * runner.NativeScale);
		if (tileBuffer.TrySolid(array, width * height, checked(outW * outH), out var solid))
			return solid;
		if (tightenEdges)
			AnimeReconstruction.PrepareEdges(array.AsSpan(0, num), width, height, ct);
		int resultW = 0;
		int resultH = 0;
		float[] result = null!;
		using (progress == null ? null : new Timer(delegate
		{
			try { progress.Report((hbPct, hbText)); } catch (ObjectDisposedException) { }
		}, null, 2000, 2000))
		{
			result = InferChecked(runner, array, width, height, tileBuffer, ct, out resultW, out resultH, beforeFallback: beforeFallback);
		}
		outW = resultW;
		outH = resultH;
		return result;
	}

	// Only used for the renderer-owned, full-size BGRA canvas, never a source subset.
	private static unsafe Span<byte> WritableCanvas(SKBitmap canvas)
		=> new((void*)canvas.GetPixels(), checked(canvas.RowBytes * canvas.Height));

	private unsafe static byte[]? CaptureRect(SKBitmap bmp, int x, int y, int w, int h, VideoTileBuffer buffer, bool horizontal)
	{
		if (w <= 0 || h <= 0)
		{
			return null;
		}
		int stride = bmp.RowBytes;
		if (x < 0 || y < 0 || x > bmp.Width - w || y > bmp.Height - h || stride < 4L * bmp.Width)
			throw new InvalidOperationException("羽化区域超出画布");
		byte[] data = buffer.Feather(horizontal, checked(w * h * 4));
		byte* pixels = (byte*)bmp.GetPixels();
		if (pixels == null) throw new InvalidOperationException("羽化画布不可用");
		fixed (byte* dstBase = data)
		{
			for (int row = 0; row < h; row++)
			{
				byte* src = pixels + (long)(y + row) * stride + (long)x * 4L;
				byte* dst = dstBase + (long)row * (long)w * 4L;
				Buffer.MemoryCopy(src, dst, w * 4, w * 4);
			}
		}
		return data;
	}

	/// <summary>多块羽化：把新绘制块在左/上重叠带里与旧目标像素按线性权重混合（0→1），其余区域权重 1 保持新块。</summary>
	private unsafe static void BlendFeather(SKBitmap target, int tx0, int ty0, int tx1, int ty1, int seamX, int seamY, byte[]? oldTop, byte[]? oldLeft)
	{
		int w = tx1 - tx0;
		int h = ty1 - ty0;
		if (w <= 0 || h <= 0)
		{
			return;
		}
		int stride = target.RowBytes;
		byte* pixels = (byte*)target.GetPixels();
		int topH = (oldTop != null) ? (seamY - ty0) : 0;
		int leftW = (oldLeft != null) ? (seamX - tx0) : 0;
		int leftY0 = Math.Max(ty0, seamY);
		if (pixels == null || tx0 < 0 || ty0 < 0 || tx1 > target.Width || ty1 > target.Height ||
			stride < 4L * target.Width || seamX < tx0 || seamX > tx1 || seamY < ty0 || seamY > ty1 ||
			(oldTop != null && oldTop.Length < 4L * w * topH) ||
			(oldLeft != null && oldLeft.Length < 4L * leftW * (ty1 - leftY0)))
			throw new InvalidOperationException("羽化区域或旧像素缓冲无效");
		float topDen = Math.Max(1, seamY - ty0);
		float leftDen = Math.Max(1, seamX - tx0);
		// 只遍历真正参与混合的上/左重叠带，不再对每个块扫整幅目标矩形后逐像素跳过。
		if (oldTop != null && topH > 0)
		{
			int topEnd = Math.Min(ty1, seamY);
			fixed (byte* topBase = oldTop)
			{
				for (int y = ty0; y < topEnd; y++)
				{
					float wgt = (y + 0.5f - ty0) / topDen;
					if (wgt >= 1f)
					{
						continue;
					}
					if (wgt < 0f)
					{
						wgt = 0f;
					}
					float keep = 1f - wgt;
					byte* row = pixels + (long)y * stride;
					byte* oldRow = topBase + (long)(y - ty0) * w * 4L;
					for (int x = tx0; x < tx1; x++)
					{
						byte* oldPtr = oldRow + (long)(x - tx0) * 4L;
						byte* p = row + (long)x * 4L;
						p[0] = (byte)Math.Clamp((int)(p[0] * wgt + oldPtr[0] * keep + 0.5f), 0, 255);
						p[1] = (byte)Math.Clamp((int)(p[1] * wgt + oldPtr[1] * keep + 0.5f), 0, 255);
						p[2] = (byte)Math.Clamp((int)(p[2] * wgt + oldPtr[2] * keep + 0.5f), 0, 255);
						p[3] = 255;
					}
				}
			}
		}
		if (oldLeft != null && leftW > 0)
		{
			int leftEndX = Math.Min(tx1, seamX);
			fixed (byte* leftBase = oldLeft)
			{
				for (int y = leftY0; y < ty1; y++)
				{
					byte* row = pixels + (long)y * stride;
					byte* oldRow = leftBase + (long)(y - leftY0) * leftW * 4L;
					for (int x = tx0; x < leftEndX; x++)
					{
						float wgt = (x + 0.5f - tx0) / leftDen;
						if (wgt >= 1f)
						{
							continue;
						}
						if (wgt < 0f)
						{
							wgt = 0f;
						}
						float keep = 1f - wgt;
						byte* oldPtr = oldRow + (long)(x - tx0) * 4L;
						byte* p = row + (long)x * 4L;
						p[0] = (byte)Math.Clamp((int)(p[0] * wgt + oldPtr[0] * keep + 0.5f), 0, 255);
						p[1] = (byte)Math.Clamp((int)(p[1] * wgt + oldPtr[1] * keep + 0.5f), 0, 255);
						p[2] = (byte)Math.Clamp((int)(p[2] * wgt + oldPtr[2] * keep + 0.5f), 0, 255);
						p[3] = 255;
					}
				}
			}
		}
	}

	private static int Reflect101Index(int i, int n)
	{
		if (n <= 1)
		{
			return 0;
		}
		int period = 2 * (n - 1);
		int m = i % period;
		if (m < 0)
		{
			m += period;
		}
		if (m >= n)
		{
			m = period - m;
		}
		return m;
	}

	/// <summary>
	/// Real-CUGAN up4x-denoise3x / NPU 静态分块专用块推理：
	/// 19px Reflect101 预填充 + 奇数右/底补 1px 偶对齐；LiteRT 路径优先直通 NHWC。
	/// </summary>
	private static float[] RunResidualTileInference(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int netW, int netH, VideoTileBuffer tileBuffer, out int w, out int h, out float[] raw, out int outW, out int outH, bool tightenEdges = false)
		=> RunResidualTileInferenceCore(src, runner, hbPct, hbText, progress, ct, netW, netH, tileBuffer, out w, out h, out raw, out _, out outW, out outH, tightenEdges);

	private static float[] RunResidualTileInferenceCore(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int netW, int netH, VideoTileBuffer tileBuffer, out int w, out int h, out float[] raw, out bool outputIsNhwc, out int outW, out int outH, bool tightenEdges = false, Action? beforeFallback = null, bool useOutputBuffer = false, bool video = true, int perfGear = 2)
	{
		w = src.Width;
		h = src.Height;
		int prepad = Math.Max(0, runner.Prepad);
		int align = Math.Max(1, runner.Align);
		int alignedW = ((w + align - 1) / align) * align;
		int alignedH = ((h + align - 1) / align) * align;
		int padL = prepad;
		int padT = prepad;
		int padR = prepad + (alignedW - w);
		int padB = prepad + (alignedH - h);
		int pw = w + padL + padR;
		int ph = h + padT + padB;
		// 同一作业内统一使用最大块的预填充尺寸（按 align 对齐），复用同一张 ncnn 网，避免不同 tile 尺寸多网叠加内存。
		int runW = Math.Max(pw, netW);
		int runH = Math.Max(ph, netH);
		int innerW = runW - prepad * 2;
		int innerH = runH - prepad * 2;
		int remW = innerW % align;
		if (remW != 0) runW += align - remW;
		int remH = innerH % align;
		if (remH != 0) runH += align - remH;
		if (w < 20 || h < 20)
		{
			AppDebug.LogD($"Real-CUGAN 输入块 {w}×{h} 小于 20px，按 reflect101 镜像预填充处理");
		}

		// LiteRT（天玑 / Google Tensor）且非 ArtCNN / 非 Real-CUGAN 4x 残差时，直接从 BGRA 一步 Reflect101 写入 NHWC，砍掉两趟 NCHW 转置。
		bool useNhwc = runner.UseNpu && !tightenEdges && !runner.ResidualAdd && NpuPolicy.PrefersNhwc(NativeProbe.ActiveNpuKind);
		int padPlane = checked(runW * runH);
		float[] padded = tileBuffer.AcquirePadded(checked(padPlane * 3));
		float[] rawArr;
		if (useNhwc)
		{
			FillNhwcPadded(src, padL, padT, runW, runH, padded);
			rawArr = Array.Empty<float>();
		}
		else if (!runner.ResidualAdd && padL == 0 && padT == 0 && runW == w && runH == h)
		{
			// Full NCHW tiles need neither reflection nor a second RGB tensor.
			FillPixelArray(src, padded, w, h);
			if (tightenEdges) AnimeReconstruction.PrepareEdges(padded.AsSpan(0, padPlane * 3), w, h, ct);
			rawArr = Array.Empty<float>();
		}
		else
		{
			int rawWidth = w;
			int rawPlane = w * h;
			rawArr = tileBuffer.AcquireInput(rawPlane * 3);
			FillPixelArray(src, rawArr, w, h);
			if (tightenEdges)
			{
				AnimeReconstruction.PrepareEdges(rawArr.AsSpan(0, rawPlane * 3), w, h, ct);
			}
			int[] xmap = new int[runW];
			int[] ymap = new int[runH];
			for (int x = 0; x < runW; x++)
			{
				xmap[x] = Reflect101Index(x - padL, w);
			}
			for (int y = 0; y < runH; y++)
			{
				ymap[y] = Reflect101Index(y - padT, h);
			}
			int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), runH);
			Parallel.For(0, bands, delegate(int band)
			{
				int y0 = (int)((long)runH * band / bands);
				int y1 = (int)((long)runH * (band + 1) / bands);
				for (int y = y0; y < y1; y++)
				{
					int srcRow = ymap[y] * rawWidth;
					int dstRow = y * runW;
					for (int x = 0; x < runW; x++)
					{
						int si = srcRow + xmap[x];
						int di = dstRow + x;
						padded[di] = rawArr[si];
						padded[padPlane + di] = rawArr[rawPlane + si];
						padded[padPlane * 2 + di] = rawArr[rawPlane * 2 + si];
					}
				}
			});
		}
		JobPause.Wait(ct);
		int resultW = 0;
		int resultH = 0;
		bool outNhwc = false;
		float[] result = null!;
		using (progress == null ? null : new Timer(delegate
		{
			try { progress.Report((hbPct, hbText)); } catch (ObjectDisposedException) { }
		}, null, 2000, 2000))
		{
			result = useNhwc || useOutputBuffer || beforeFallback != null
				? InferCheckedCore(runner, padded, runW, runH, tileBuffer, ct, out resultW, out resultH, out outNhwc, w, h, beforeFallback, useOutputBuffer, inputIsNhwc: useNhwc, video: video, perfGear: perfGear)
				: InferChecked(runner, padded, runW, runH, tileBuffer, ct, out resultW, out resultH, w, h);
		}
		outW = resultW;
		outH = resultH;
		outputIsNhwc = outNhwc;
		raw = rawArr;
		return result;
	}

	private static void ValidateCuganOutput(float[] residual, int outW, int outH, int outC, int w, int h, int pw, int ph, int scale)
	{
		if (outC != 3)
		{
			throw new InvalidOperationException($"Real-CUGAN 输出通道数异常: {outC}(应为 3)");
		}
		if (outW < w * scale || outH < h * scale || residual.Length < checked(outW * outH * outC))
		{
			throw new InvalidOperationException($"Real-CUGAN 输出尺寸异常: {outW}×{outH}×{outC}(输入块 {w}×{h}，预填充 {pw}×{ph}，期望至少 {w * scale}×{h * scale})");
		}
	}

	/// <summary>把残差 Δ 加到最近邻 4× 的源图上：final=clamp(raw+residual,0,1)，byte=floor(final*255+0.5)，BGRA 输出 4w×4h。</summary>
	private unsafe static SKBitmap ComposeCuganResidual(float[] raw, int w, int h, float[] residual, int outW, int outH)
	{
		int ow = checked(w * 4);
		int oh = checked(h * 4);
		SKBitmap bmp = new SKBitmap(new SKImageInfo(ow, oh, SKColorType.Bgra8888, SKAlphaType.Opaque));
		int plane = outW * outH;
		int rawPlane = w * h;
		nint pixels = bmp.GetPixels();
		int stride = bmp.RowBytes;
		if (pixels == 0 || stride < ow * 4L)
		{
			bmp.Dispose();
			throw new InvalidOperationException("残差画布像素缓冲无效");
		}
		byte* p0 = (byte*)pixels;
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), oh);
		Parallel.For(0, bands, delegate(int band)
		{
			int y0 = (int)((long)oh * band / bands);
			int y1 = (int)((long)oh * (band + 1) / bands);
			for (int y = y0; y < y1; y++)
			{
				int sy = y >> 2;
				int rawRow = sy * w;
				int resRow = y * outW;
				byte* outRow = p0 + (long)y * stride;
				for (int x = 0; x < ow; x++)
				{
					int sx = x >> 2;
					int ri = resRow + x;
					int si = rawRow + sx;
					float rv = raw[si] + residual[ri];
					float gv = raw[rawPlane + si] + residual[plane + ri];
					float bv = raw[rawPlane * 2 + si] + residual[plane * 2 + ri];
					if (rv < 0f) rv = 0f; else if (rv > 1f) rv = 1f;
					if (gv < 0f) gv = 0f; else if (gv > 1f) gv = 1f;
					if (bv < 0f) bv = 0f; else if (bv > 1f) bv = 1f;
					byte* p = outRow + (long)x * 4L;
					p[0] = (byte)Math.Min(255, (int)Math.Floor(bv * 255f + 0.5f));
					p[1] = (byte)Math.Min(255, (int)Math.Floor(gv * 255f + 0.5f));
					p[2] = (byte)Math.Min(255, (int)Math.Floor(rv * 255f + 0.5f));
					p[3] = 255;
				}
			}
		});
		return bmp;
	}

	/// <summary>ncnn 平面输出的直写版本：按原 BitmapFromPlanes 的取整口径，把源矩形像素写到目标位图对应位置，省掉整块临时位图和二次拷贝。</summary>
	internal unsafe static void RgbPlanesToBgraRegion(float[] planes, int planeW, int planeH, byte* dstBase, int dstStride, int dstX, int dstY, int srcX, int srcY, int copyW, int copyH)
	{
		if (copyW <= 0 || copyH <= 0)
		{
			return;
		}
		int plane = checked(planeW * planeH);
		if (dstBase == null || dstX < 0 || dstY < 0 || dstStride < ((long)dstX + copyW) * 4 ||
			dstY > int.MaxValue - copyH || planeW <= 0 || planeH <= 0 || srcX < 0 || srcY < 0 ||
			srcX > planeW - copyW || srcY > planeH - copyH || planes.Length < checked(plane * 3))
			throw new InvalidOperationException("超分输出像素缓冲或区域无效");
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), copyH);
		if (PixFastNative.Available)
		{
			fixed (float* pPlanes = planes)
			{
				nint srcPtr = (nint)pPlanes;
				nint dstPtr = (nint)dstBase;
				Parallel.For(0, bands, delegate(int band)
				{
					int y0 = (int)((long)copyH * band / bands);
					int y1 = (int)((long)copyH * (band + 1) / bands);
					PixFastNative.alh_nchw_to_bgra_rows(srcPtr, planeW, planeH, dstPtr, dstStride, dstX, dstY, srcX, srcY, copyW, copyH, 0, y0, y1);
				});
			}
			return;
		}
		Parallel.For(0, bands, delegate(int band)
		{
			int y0 = (int)((long)copyH * band / bands);
			int y1 = (int)((long)copyH * (band + 1) / bands);
			fixed (float* pPlanes = planes)
			{
				float* rBase = pPlanes;
				float* gBase = pPlanes + plane;
				float* bBase = pPlanes + plane * 2;
				for (int ry = y0; ry < y1; ry++)
				{
					int i0 = (srcY + ry) * planeW + srcX;
					byte* outRow = dstBase + (long)(dstY + ry) * dstStride + (long)dstX * 4L;
					float* rPtr = rBase + i0;
					float* gPtr = gBase + i0;
					float* bPtr = bBase + i0;
					byte* p = outRow;
					for (int rx = 0; rx < copyW; rx++)
					{
						p[0] = (byte)Math.Clamp((int)Math.Round(bPtr[rx] * 255f), 0, 255);
						p[1] = (byte)Math.Clamp((int)Math.Round(gPtr[rx] * 255f), 0, 255);
						p[2] = (byte)Math.Clamp((int)Math.Round(rPtr[rx] * 255f), 0, 255);
						p[3] = byte.MaxValue;
						p += 4;
					}
				}
			}
		});
	}

	private unsafe static void WritePlanesRegion(float[] planes, int planeW, int planeH, SKBitmap dst, int dstX, int dstY, int srcX, int srcY, int copyW, int copyH)
	{
		if (copyW <= 0 || copyH <= 0)
		{
			return;
		}
		if (srcX < 0 || srcY < 0 || dstX < 0 || dstY < 0 ||
			srcX > planeW - copyW || srcY > planeH - copyH ||
			dstX > dst.Width - copyW || dstY > dst.Height - copyH ||
			planes.Length < checked(planeW * planeH * 3))
			throw new InvalidOperationException("超分分块超出画布范围");
		RgbPlanesToBgraRegion(planes, planeW, planeH, (byte*)dst.GetPixels(), dst.RowBytes, dstX, dstY, srcX, srcY, copyW, copyH);
		GC.KeepAlive(dst);
	}

	private unsafe static void WriteNhwcRegion(float[] nhwc, int planeW, int planeH, SKBitmap dst, int dstX, int dstY, int srcX, int srcY, int copyW, int copyH)
	{
		if (copyW <= 0 || copyH <= 0)
		{
			return;
		}
		if (srcX < 0 || srcY < 0 || dstX < 0 || dstY < 0 ||
			srcX > planeW - copyW || srcY > planeH - copyH ||
			dstX > dst.Width - copyW || dstY > dst.Height - copyH ||
			nhwc.Length < checked(planeW * planeH * 3))
			throw new InvalidOperationException("超分 NHWC 分块超出画布范围");
		NhwcPixelLayout.NhwcToBgraRegion(nhwc, planeW, planeH, (byte*)dst.GetPixels(), dst.RowBytes, dstX, dstY, srcX, srcY, copyW, copyH);
		GC.KeepAlive(dst);
	}

	private unsafe static void FillNhwcPadded(SKBitmap src, int padL, int padT, int dstW, int dstH, float[] dstNhwc)
	{
		bool direct = (src.ColorType == SKColorType.Bgra8888 || src.ColorType == SKColorType.Rgba8888)
			&& src.AlphaType == SKAlphaType.Opaque;
		using var copy = direct ? null : src.Copy(SKColorType.Bgra8888)
			?? throw new InvalidOperationException("无法转换超分输入像素");
		var use = copy ?? src;
		if (direct) PerfCounters.UpscaleCopySkipped();
		bool rgba = use.ColorType == SKColorType.Rgba8888;
		NhwcPixelLayout.BgraToNhwcPadded((byte*)use.GetPixels(), use.RowBytes, rgba, use.Width, use.Height, padL, padT, dstW, dstH, dstNhwc);
		GC.KeepAlive(use);
	}

	private unsafe static SKBitmap BitmapFromNhwcRegion(float[] nhwc, int planeW, int planeH, int cropW, int cropH)
	{
		int w = Math.Clamp(cropW, 1, planeW);
		int h = Math.Clamp(cropH, 1, planeH);
		SKBitmap bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		try
		{
			WriteNhwcRegion(nhwc, planeW, planeH, bmp, 0, 0, 0, 0, w, h);
			return bmp;
		}
		catch { bmp.Dispose(); throw; }
	}

	internal unsafe static void BgraToRgbPlanes(byte* basePtr, int stride, bool rgba, int w, int h, float[] tensor)
	{
		if (basePtr == null || w <= 0 || h <= 0 || stride < 4L * w || tensor.Length < checked(w * h * 3))
			throw new InvalidOperationException("超分输入像素缓冲无效");
		int plane = checked(w * h);
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), h);
		if (PixFastNative.Available)
		{
			int rgbaFlag = rgba ? 1 : 0;
			nint srcPtr = (nint)basePtr;
			fixed (float* pTensor = tensor)
			{
				nint dstPtr = (nint)pTensor;
				Parallel.For(0, bands, delegate(int band)
				{
					int y0 = (int)((long)h * (long)band / bands);
					int y1 = (int)((long)h * (long)(band + 1) / bands);
					PixFastNative.alh_bgra_to_nchw_rows(srcPtr, stride, w, h, rgbaFlag, w, h, dstPtr, y0, y1);
				});
			}
			return;
		}
		int rOff = rgba ? 0 : 2;
		int bOff = rgba ? 2 : 0;
		float[] lut = ByteToFloat01;
		Parallel.For(0, bands, delegate(int band)
		{
			int y0 = (int)((long)h * (long)band / bands);
			int y1 = (int)((long)h * (long)(band + 1) / bands);
			fixed (float* pLut = lut)
			fixed (float* pTensor = tensor)
			{
				float* rBase = pTensor;
				float* gBase = pTensor + plane;
				float* bBase = pTensor + plane * 2;
				for (int row = y0; row < y1; row++)
				{
					byte* ptr = basePtr + (long)row * stride;
					int offset = row * w;
					float* rDst = rBase + offset;
					float* gDst = gBase + offset;
					float* bDst = bBase + offset;
					for (int x = 0; x < w; x++)
					{
						rDst[x] = pLut[ptr[rOff]];
						gDst[x] = pLut[ptr[1]];
						bDst[x] = pLut[ptr[bOff]];
						ptr += 4;
					}
				}
			}
		});
	}

	private unsafe static void FillPixelArray(SKBitmap src, float[] tensor, int w, int h)
	{
		bool direct = (src.ColorType == SKColorType.Bgra8888 || src.ColorType == SKColorType.Rgba8888)
			&& src.AlphaType == SKAlphaType.Opaque;
		using var copy = direct ? null : src.Copy(SKColorType.Bgra8888)
			?? throw new InvalidOperationException("无法转换超分输入像素");
		var sKBitmap = copy ?? src;
		if (direct) PerfCounters.UpscaleCopySkipped();
		bool rgba = sKBitmap.ColorType == SKColorType.Rgba8888;
		BgraToRgbPlanes((byte*)sKBitmap.GetPixels(), sKBitmap.RowBytes, rgba, w, h, tensor);
		GC.KeepAlive(sKBitmap);
	}

	private unsafe static SKBitmap BitmapFromPlanes(float[] planes, int w, int h)
		=> BitmapFromPlanesRegion(planes, w, h, w, h);

	private unsafe static SKBitmap BitmapFromPlanesRegion(float[] planes, int planeW, int planeH, int cropW, int cropH)
	{
		int w = Math.Clamp(cropW, 1, planeW);
		int h = Math.Clamp(cropH, 1, planeH);
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		try
		{
			WritePlanesRegion(planes, planeW, planeH, sKBitmap, 0, 0, 0, 0, w, h);
			return sKBitmap;
		}
		catch { sKBitmap.Dispose(); throw; }
	}

	private static SKBitmap ResizeTo(SKBitmap src, int ow, int oh)
	{
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(Math.Max(1, ow), Math.Max(1, oh), SKColorType.Bgra8888, SKAlphaType.Opaque));
		using SKCanvas sKCanvas = new SKCanvas(sKBitmap);
		using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
		if (src.AlphaType != SKAlphaType.Opaque) sKCanvas.Clear(SKColors.Black);
		sKCanvas.DrawBitmap(src, new SKRect(0f, 0f, sKBitmap.Width, sKBitmap.Height), paint);
		sKCanvas.Flush();
		return sKBitmap;
	}

	public static int EnhanceStepCount(int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur)
	{
		return ((denoise > 0) ? 1 : 0) + ((clarity > 0) ? 1 : 0) + ((sharpen > 0) ? 1 : 0) + ((unsharp > 0) ? 1 : 0) + ((dehaze > 0) ? 1 : 0) + ((detail > 0) ? 1 : 0) + ((deblur > 0) ? 1 : 0);
	}

	/// <summary>
	/// 每帧都会调用 Enhance；“降噪:强度 N / 清晰度:强度 N …”只是参数回显，同一配置每帧重复写没有新增诊断信息。
	/// 按 7 个强度打包成 key，仅在该配置第一次出现时写一次；参数变化会重新输出，诊断不丢。
	/// </summary>
	private static void LogEnhanceConfigOnce(int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur)
	{
		ulong key = (uint)(denoise & 0x7F);
		key = (key << 7) | (uint)(clarity & 0x7F);
		key = (key << 7) | (uint)(sharpen & 0x7F);
		key = (key << 7) | (uint)(unsharp & 0x7F);
		key = (key << 7) | (uint)(dehaze & 0x7F);
		key = (key << 7) | (uint)(detail & 0x7F);
		key = (key << 7) | (uint)(deblur & 0x7F);
		lock (_enhanceLogLock)
		{
			if (_enhanceLogSeen && _enhanceLogKey == key)
			{
				return;
			}
			_enhanceLogSeen = true;
			_enhanceLogKey = key;
		}
		if (denoise > 0)
		{
			AppDebug.LogD($"降噪:强度 {denoise}");
		}
		if (clarity > 0)
		{
			AppDebug.LogD($"清晰度:强度 {clarity}");
		}
		if (sharpen > 0)
		{
			AppDebug.LogD($"锐化:强度 {sharpen}");
		}
		if (unsharp > 0)
		{
			AppDebug.LogD($"钝化蒙版:强度 {unsharp}");
		}
		if (dehaze > 0)
		{
			AppDebug.LogD($"去雾:强度 {dehaze}");
		}
		if (detail > 0)
		{
			AppDebug.LogD($"细节:强度 {detail}");
		}
		if (deblur > 0)
		{
			AppDebug.LogD($"去模糊:强度 {deblur}");
		}
	}

	private static SKBitmap Enhance(SKBitmap bmp, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, SKBitmap? alphaRef = null)
	{
		SKBitmap sKBitmap = bmp;
		bool flag = false;
		double num = 90.0;
		try
		{
			LogEnhanceConfigOnce(denoise, clarity, sharpen, unsharp, dehaze, detail, deblur);
			if (denoise > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "降噪…"));
				float amount = denoise switch
				{
					2 => 0.45f, 
					1 => 0.25f, 
					_ => 0.65f, 
				};
				using SKBitmap other = Blur(sKBitmap, 1.8f);
				SKBitmap sKBitmap2 = Mix(other, sKBitmap, amount);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap2;
			}
			if (clarity > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "清晰度…"));
				float num2 = (float)clarity / 100f * 0.8f;
				using SKBitmap blurred = Blur(sKBitmap, 2.5f);
				SKBitmap sKBitmap3 = Unsharp(sKBitmap, blurred, num2 * 1.5f);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap3;
			}
			if (sharpen > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "锐化…"));
				float amount2 = (float)sharpen / 100f * 1.2f;
				using SKBitmap blurred2 = Blur(sKBitmap, 0.6f);
				SKBitmap sKBitmap4 = Unsharp(sKBitmap, blurred2, amount2);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap4;
			}
			if (unsharp > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "钝化蒙版…"));
				float amount3 = (float)unsharp / 100f * 0.9f;
				using SKBitmap blurred3 = Blur(sKBitmap, 4f);
				SKBitmap sKBitmap5 = Unsharp(sKBitmap, blurred3, amount3);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap5;
			}
			if (dehaze > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "去雾…"));
				float amount4 = (float)dehaze / 100f * 0.6f;
				using SKBitmap blurred4 = Blur(sKBitmap, 3f);
				SKBitmap sKBitmap6 = Dehaze(sKBitmap, blurred4, amount4);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap6;
			}
			if (detail > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "细节…"));
				float num3 = (float)detail / 100f * 0.5f;
				using SKBitmap blurred5 = Blur(sKBitmap, 1.5f);
				SKBitmap sKBitmap7 = Unsharp(sKBitmap, blurred5, num3 * 2f);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap7;
			}
			if (deblur > 0)
			{
				ct.ThrowIfCancellationRequested();
				progress?.Report(((int)(num += 1.0), "去模糊…"));
				float num4 = (float)deblur / 100f * 0.8f;
				using SKBitmap blurred6 = Blur(sKBitmap, 0.8f);
				SKBitmap sKBitmap8 = Unsharp(sKBitmap, blurred6, num4 * 1.6f);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap8;
			}
			if (alphaRef != null)
			{
				SKBitmap sKBitmap9 = WithSourceAlpha(sKBitmap, alphaRef);
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				sKBitmap = sKBitmap9;
				AppDebug.Log("透明通道已按相同比例还原合成");
			}
			flag = true;
		}
		finally
		{
			if (!flag)
			{
				if (sKBitmap != bmp)
				{
					sKBitmap.Dispose();
				}
				bmp.Dispose();
			}
		}
		if (sKBitmap != bmp)
		{
			bmp.Dispose();
		}
		return sKBitmap;
	}

	private static void SaveBmp(SKBitmap bmp, string output, bool jpeg, int jpegQuality)
	{
		using FileStream fileStream = File.Create(output);
		if (!bmp.Encode(fileStream, jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? PhotoJpegQuality.Resolve(jpegQuality) : 100)
			|| fileStream.Position == 0) throw new IOException($"无法保存 {bmp.Width}×{bmp.Height} 图片");
		AppDebug.Log("保存完成: " + output + " · " + AppDebug.SizeText(fileStream.Position));
	}

	private unsafe static bool HasTransparency(SKBitmap bmp)
	{
		if (bmp.AlphaType == SKAlphaType.Opaque)
		{
			return false;
		}
		byte* pixels = (byte*)bmp.GetPixels();
		int num = bmp.Width * bmp.Height;
		for (int i = 0; i < num; i++)
		{
			if (pixels[i * 4 + 3] != byte.MaxValue)
			{
				return true;
			}
		}
		return false;
	}

	private unsafe static SKBitmap WithSourceAlpha(SKBitmap rgb, SKBitmap src)
	{
		int width = rgb.Width;
		int height = rgb.Height;
		using SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas sKCanvas = new SKCanvas(sKBitmap))
		{
			sKCanvas.Clear(SKColors.Transparent);
			sKCanvas.DrawBitmap(src, new SKRect(0f, 0f, width, height), new SKPaint
			{
				FilterQuality = SKFilterQuality.High
			});
			sKCanvas.Flush();
		}
		SKBitmap sKBitmap2 = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
		byte* pixels = (byte*)sKBitmap2.GetPixels();
		byte* pixels2 = (byte*)rgb.GetPixels();
		byte* pixels3 = (byte*)sKBitmap.GetPixels();
		int num = width * height;
		for (int i = 0; i < num; i++)
		{
			int num2 = i * 4;
			int num3 = pixels3[num2 + 3];
			if (num3 == 0)
			{
				pixels[num2] = (pixels[num2 + 1] = (pixels[num2 + 2] = 0));
			}
			else
			{
				pixels[num2] = pixels2[num2];
				pixels[num2 + 1] = pixels2[num2 + 1];
				pixels[num2 + 2] = pixels2[num2 + 2];
			}
			pixels[num2 + 3] = (byte)num3;
		}
		return sKBitmap2;
	}

	private static SKBitmap NewWork(int w, int h)
	{
		return new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
	}

	private static SKBitmap Blur(SKBitmap src, float sigma)
	{
		int num = Math.Max(2, (int)Math.Round(sigma * 3.4f));
		SKBitmap sKBitmap = NewWork(src.Width, src.Height);
		using SKBitmap sKBitmap2 = ResizeTo(src, Math.Max(1, src.Width / num), Math.Max(1, src.Height / num));
		using SKCanvas sKCanvas = new SKCanvas(sKBitmap);
		sKCanvas.Clear(SKColors.Transparent);
		sKCanvas.DrawBitmap(sKBitmap2, new SKRect(0f, 0f, sKBitmap.Width, sKBitmap.Height), new SKPaint
		{
			FilterQuality = SKFilterQuality.High
		});
		sKCanvas.Flush();
		return sKBitmap;
	}

	private unsafe static SKBitmap Mix(SKBitmap other, SKBitmap src, float amount)
	{
		SKBitmap dst = NewWork(src.Width, src.Height);
		int rowBytes = src.Width * 4;
		MediaFrameIO.RunRows(src.Height, (long)src.Width * (long)src.Height, EnhanceParallel, delegate(int from, int to)
		{
			byte* pixels = (byte*)dst.GetPixels();
			byte* pixels2 = (byte*)src.GetPixels();
			byte* pixels3 = (byte*)other.GetPixels();
			long num = (long)from * (long)rowBytes;
			for (long num2 = (long)to * (long)rowBytes; num < num2; num++)
			{
				pixels[num] = (byte)((float)(int)pixels2[num] * (1f - amount) + (float)(int)pixels3[num] * amount);
			}
		});
		return dst;
	}

	private unsafe static SKBitmap Unsharp(SKBitmap src, SKBitmap blurred, float amount)
	{
		SKBitmap dst = NewWork(src.Width, src.Height);
		int rowBytes = src.Width * 4;
		MediaFrameIO.RunRows(src.Height, (long)src.Width * (long)src.Height, EnhanceParallel, delegate(int from, int to)
		{
			byte* pixels = (byte*)dst.GetPixels();
			byte* pixels2 = (byte*)src.GetPixels();
			byte* pixels3 = (byte*)blurred.GetPixels();
			long num = (long)from * (long)rowBytes;
			for (long num2 = (long)to * (long)rowBytes; num < num2; num++)
			{
				float value = (float)(int)pixels2[num] + (float)(pixels2[num] - pixels3[num]) * amount;
				pixels[num] = (byte)Math.Clamp(value, 0f, 255f);
			}
		});
		return dst;
	}

	private unsafe static SKBitmap Dehaze(SKBitmap src, SKBitmap blurred, float amount)
	{
		SKBitmap dst = NewWork(src.Width, src.Height);
		int rowBytes = src.Width * 4;
		MediaFrameIO.RunRows(src.Height, (long)src.Width * (long)src.Height, EnhanceParallel, delegate(int from, int to)
		{
			byte* pixels = (byte*)dst.GetPixels();
			byte* pixels2 = (byte*)src.GetPixels();
			byte* pixels3 = (byte*)blurred.GetPixels();
			long num = (long)from * (long)rowBytes;
			for (long num2 = (long)to * (long)rowBytes; num < num2; num++)
			{
				float value = ((float)(int)pixels2[num] - (float)(int)pixels3[num] * amount) / Math.Max(0.2f, 1f - amount * 0.8f);
				pixels[num] = (byte)Math.Clamp(value, 0f, 255f);
			}
		});
		return dst;
	}
}
