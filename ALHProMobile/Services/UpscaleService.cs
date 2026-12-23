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

		public string X2Bin { get; init; } = "";

		/// <summary>模型输出是残差 Δ（加到最近邻 4× 的源图上），目前仅 Real-CUGAN。</summary>
		public bool ResidualAdd { get; init; }

		/// <summary>模型输入每边预填充像素（reflect101），Real-CUGAN scale4 为 19。</summary>
		public int Prepad { get; init; }

		/// <summary>模型专用分块输入上限；0 表示沿用设备 TileInput。</summary>
		public int TileInputCap { get; init; }

		public bool IsPlus => Key == "realesrgan-x4plus";
		public bool LargeWorkspace => ResidualAdd || IsPlus;
	}

	public sealed class UpscaleRunner
	{
		public string Note { get; init; } = "";

		public UpscaleModel Model { get; init; }

		public string NcnnParam { get; init; } = "";

		public string NcnnBin { get; init; } = "";

		public int NativeScale { get; init; } = 4;

		public bool UseGpu { get; set; }

		public bool GpuFp16 { get; set; } = true;

		public bool GpuMixed { get; set; }

		internal readonly AdrenoTilePolicy Latency = new();
	}

	private static readonly object _lock = new object();

	public static readonly UpscaleModel[] ModelList = new UpscaleModel[]
	{
		new UpscaleModel
		{
			Key = "general-x4v3",
			Label = "通用 general-x4v3",
			NcnnParam = "models/upx/realesr_general_x4v3.ncnn.param",
			NcnnBin = "models/upx/realesr_general_x4v3.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "animevideov3",
			Label = "动漫/视频 animevideov3",
			NcnnParam = "models/upx/realesr_animevideov3_x4.ncnn.param",
			NcnnBin = "models/upx/realesr_animevideov3_x4.ncnn.bin",
			X2Param = "models/upx/realesr_animevideov3_x2.ncnn.param",
			X2Bin = "models/upx/realesr_animevideov3_x4.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "lsdir-r3",
			Label = "细节 4xLSDIRCompactR3",
			NcnnParam = "models/upx/lsdir_compact_r3_x4.ncnn.param",
			NcnnBin = "models/upx/lsdir_compact_r3_x4.ncnn.bin"
		},
		new UpscaleModel
		{
			Key = "cugan-up4x-denoise3x",
			Label = "高清修复 Real-CUGAN up4x-denoise3x",
			NcnnParam = "models/upx/realesr_cugan_up4x_denoise3x.ncnn.param",
			NcnnBin = "models/upx/realesr_cugan_up4x_denoise3x.ncnn.bin",
			ResidualAdd = true,
			Prepad = 19,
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
		}
	};

	public static int MaxPhotoModelIndex => ModelList.Length - 1;

	private static UpscaleRunner? _runner;

	private static UpscaleRunner? _runnerX2;

	private static string _runnerKey = "";

	private static string _runnerX2Key = "";

	private static readonly SemaphoreSlim _runnerGate = new SemaphoreSlim(1, 1);

	private static readonly List<NcnnNet> _retired = new List<NcnnNet>();

	private static readonly Queue<(int backend, string model, int w, int h)> _netOrder = new Queue<(int, string, int, int)>();

	private const int MaxCachedNets = 4;
	private static bool _compactCache;
	private static (int W, int H) _cpuPoolShape;

	private static readonly Dictionary<(int backend, string model, int w, int h), NcnnNet> _ncnnNets = new Dictionary<(int, string, int, int), NcnnNet>();

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _gateDead = new();

	private static volatile bool _gpuGateDead;

	private static int _inFlight;

	// 增强参数“强度”诊断每套配置只写一次；此前 Enhance 每帧都会重复写，长视频放大成百上千倍日志。
	private static readonly object _enhanceLogLock = new object();

	private static bool _enhanceLogSeen;

	private static ulong _enhanceLogKey;

	private static bool _pendingReset;

	public const int NativeScale = 4;

	public const int MaxInputSide = VideoUpscalePolicy.MaxInputSide;

	public const int MaxOutputSide = 4096;

	public const long ComposeBudgetBytes = 167772160L;

	/// <summary>视频超分允许的源长边(与缩放解码上限一致)。超过它不再静默预缩,而是明确拒绝。</summary>
	public const int VideoMaxSourceSide = MaxInputSide;

	public static UpscaleModel Current => ModelList[Math.Clamp(AppSettings.UpscaleModel, 0, ModelList.Length - 1)];

	public static int VideoModelIndex => Math.Clamp(AppSettings.VideoModel, 0, 1);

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
	private const double GpuSpeedupThreshold = 1.20;

	private const string BackendCacheHeader = "ALHUPX2";

	private sealed class BackendCacheEntry
	{
		public string Key { get; set; } = "";

		public bool UseGpu { get; set; }

		public bool GpuFp16 { get; set; } = true;

		public bool GpuMixed { get; set; }

		public string Note { get; set; } = "";

		public double CpuMs { get; set; }

		public double GpuMs { get; set; }

		public string SavedAt { get; set; } = "";
	}

	private static bool ShouldPreferGpuBySpeed(double cpuMs, double gpuMs)
	{
		if (double.IsNaN(cpuMs) || double.IsNaN(gpuMs) || double.IsInfinity(cpuMs) || double.IsInfinity(gpuMs))
		{
			return false;
		}
		if (cpuMs <= 0.0 || gpuMs <= 0.0)
		{
			return false;
		}
		return cpuMs / gpuMs >= GpuSpeedupThreshold;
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

	private static int SafeVulkanDeviceCount()
	{
		try
		{
			return NcnnCpu.VulkanDeviceCount();
		}
		catch
		{
			return -1;
		}
	}

	private static string BuildBackendCacheKey(UpscaleModel model, bool useX2, bool gpuEnabled, string paramPath, string binPath)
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
		sb.Append("nvk=").Append(gpuEnabled ? SafeVulkanDeviceCount().ToString() : "off").Append('|');
		sb.Append("model=").Append(model.Key).Append(useX2 ? "#x2" : "#native").Append('|');
		sb.Append("param=").Append(ComputeFileFingerprint(paramPath)).Append('|');
		sb.Append("bin=").Append(ComputeFileFingerprint(binPath)).Append('|');
		InferenceBackendMode backendMode = AppSettings.InferenceBackend;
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
				if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double cpuMs) || !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double gpuMs))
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
			AppDebug.LogD($"超分后端缓存已写入: {(useGpu ? "GPU" : "CPU")}({reason})");
		}
		catch (Exception ex)
		{
			AppDebug.LogD("超分后端缓存写入失败(忽略): " + ex.GetType().Name);
		}
	}


	private static async Task<UpscaleRunner> GetRunnerAsync(double scale, int modelIndex = -1, CancellationToken ct = default(CancellationToken), bool preferNative4x = false, bool video = false)
	{
		NativeProbe.RequireNcnn();
		await _runnerGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			ct.ThrowIfCancellationRequested();
			UpscaleModel model = ModelList[Math.Clamp((modelIndex < 0) ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
			// General's convolution trunk still runs on every original pixel. For
			// video only, finish the 2x bicubic reduction inside ncnn, before
			// copying the tensor to managed memory or creating a 4x tile bitmap.
			bool general2x = video && model.Key == "general-x4v3" && scale == 2.0;
			bool useX2 = general2x || (!preferNative4x && Math.Abs(scale - 2.0) < 1E-06 && model.X2Param.Length > 0);
			if (useX2)
			{
				if (_runnerX2 != null && _runnerX2Key == model.Key)
				{
					return _runnerX2;
				}
			}
			else if (_runner != null && _runnerKey == model.Key)
			{
				return _runner;
			}
			// P0-1: 模型 Ensure/建 Net/CPU+GPU 探针/实测全部放到线程池；调用方在 UI 线程 await 也不会同步内联冻结主线程。
			return await Task.Run(() => BuildRunnerAsync(), ct).ConfigureAwait(continueOnCapturedContext: false);

			UpscaleRunner Save(UpscaleRunner r)
			{
				if (useX2)
				{
					_runnerX2 = r;
					_runnerX2Key = model.Key;
				}
				else
				{
					_runner = r;
					_runnerKey = model.Key;
				}
				return r;
			}

			async Task<UpscaleRunner> BuildRunnerAsync()
			{
				InferenceBackendMode backendMode = AppSettings.InferenceBackend;
				bool gpu = backendMode != InferenceBackendMode.Cpu;
				bool manualGpu = backendMode == InferenceBackendMode.Gpu;
				bool emulatorBlocked = gpu && NcnnCpu.IsEmulatorVulkanBlocked;
				if (emulatorBlocked)
				{
					AppDebug.Log("⚠ 超分:当前为 Android 模拟器，ncnn Vulkan 在模拟器上不稳定(已知会挂起/崩溃模拟器)，已自动安全回退 CPU" + (manualGpu ? "（手动 GPU 已安全回退 CPU）" : ""));
				}
				bool gateForcedCpu = false;
				bool adreno = !emulatorBlocked && DeviceCapabilities.Adreno != AdrenoClass.Other;
				if (gpu && adreno && !manualGpu && UpscaleGpuWatch.Recover(model.Key))
				{
					gateForcedCpu = true;
					gpu = false;
					AppDebug.Log("上次超分在长时间等待 GPU 时中断，本次自动模式改用 CPU，不改动推理设备设置。");
				}
				if (gpu && _gateDead.TryGetValue(GateKey(model), out string value))
				{
					AppDebug.Log("超分:本会话 GPU 此前已判不可用,改走 CPU(" + value.Split('\n')[0] + ")");
					gpu = false;
					gateForcedCpu = true;
				}
				try
				{
					string ncnnParam = await MobileModels.EnsureAsync(general2x ? "models/upx/realesr_general_x4v3_video_x2.ncnn.param" : useX2 ? model.X2Param : model.NcnnParam).ConfigureAwait(continueOnCapturedContext: false);
					string text = await MobileModels.EnsureAsync(useX2 && !general2x ? model.X2Bin : model.NcnnBin).ConfigureAwait(continueOnCapturedContext: false);
					ct.ThrowIfCancellationRequested();
					int nativeScale = (useX2 ? 2 : model.NativeScale);
					AppDebug.LogModelFiles("超分 " + model.Label + "(ncnn)", ncnnParam, text);
					string cacheKey = "";
					if (!gateForcedCpu)
					{
						try
						{
							using var watch = gpu && adreno ? new UpscaleGpuWatch(model.Key) : null;
							cacheKey = BuildBackendCacheKey(model, useX2, gpu, ncnnParam, text);
						}
						catch (Exception exCacheKey)
						{
							AppDebug.LogD("超分后端缓存 key 生成失败(忽略): " + exCacheKey.GetType().Name);
						}
						if (cacheKey.Length > 0)
						{
							BackendCacheEntry cached = LoadBackendCache(cacheKey);
							if (cached != null && (!cached.UseGpu || gpu))
							{
								string cachedBackend = cached.UseGpu ? "GPU" : "CPU";
								AppDebug.Log($"超分后端缓存命中: {model.Label} · 推理后端 {AppSettings.InferenceBackendName(backendMode)} · {cachedBackend} · {cached.Note}（跳过重型探针）");
								return Save(NewRunner(model, ncnnParam, text, cached.UseGpu, cached.UseGpu ? cached.GpuFp16 : true, cached.Note, nativeScale, cached.GpuMixed));
							}
						}
					}
					// The deep RRDB model needs a smaller first-run probe as well as smaller tiles.
					int num = model.IsPlus ? 49 : 257;
					if (!gpu || emulatorBlocked)
					{
						using (NcnnNet ncnnNet = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: false))
						{
							ct.ThrowIfCancellationRequested();
							int side = model.IsPlus ? 32 : 64;
							ProbeForward(ncnnNet, GpuQualify.MakeInput(side, side), side);
							ct.ThrowIfCancellationRequested();
							AppDebug.Log("超分走 ncnn(CPU" + (emulatorBlocked ? " · 模拟器禁用Vulkan回退" : "") + " / " + model.Label + "): " + ncnnNet.Note);
							string cpuOnlyNote = ncnnNet.Note;
							if (!gateForcedCpu)
							{
								string cpuReason = emulatorBlocked ? "CPU(模拟器禁用Vulkan安全回退)" : (backendMode == InferenceBackendMode.Cpu ? "CPU(手动选择)" : "CPU(设置关GPU)");
								SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, cpuOnlyNote, 0.0, 0.0, cpuReason);
							}
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, cpuOnlyNote, nativeScale));
						}
					}
					float[] input = GpuQualify.MakeInput(num, num);
					NcnnNet cpuNet = null;
					NcnnNet gpuNet = null;
					try
					{
						cpuNet = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: false);
						ct.ThrowIfCancellationRequested();
						float[] array = ProbeForward(cpuNet, input, num);
						ct.ThrowIfCancellationRequested();
						string text2 = model.ResidualAdd ? GpuQualify.InspectResidual(array) : GpuQualify.Inspect(array);
						if (text2 != null)
						{
							throw new InvalidOperationException("ncnn CPU 连参考帧都不合格:" + text2);
						}
						AppDebug.LogD($"超分基准(ncnn CPU)就绪:{num}×{num} → 输出 {array.Length / 3} 像素 — {cpuNet.Note}");
						string cpuNote = cpuNet.Note;
						double cpuMs = MeasureProbeMs(cpuNet, input, num, 2, ct);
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
						using var probeWatch = adreno ? new UpscaleGpuWatch(model.Key) : null;
						// Some drivers miscompute half-precision arithmetic. Keep the
						// lower-bandwidth storage option only if the FP32 check passes.
						foreach (int precision in new[] { 0, 1, 2 })
						{
							ct.ThrowIfCancellationRequested();
							bool flag = precision != 2;
							bool mixed = precision == 1;
							string text3 = mixed ? "GPU(半精度存储、全精度计算)" : flag ? "GPU(默认精度)" : "GPU(关半精度)";
							string text4 = mixed ? "再试全精度" : flag ? "再试混合精度" : "这趟改用 CPU";
							NcnnNet ncnnNet3 = null;
							try
							{
								ncnnNet3 = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: true, registerRifeWarp: false, flag, useSharedPipelineCache: true, gpuMixed: mixed);
								ct.ThrowIfCancellationRequested();
								if (!ncnnNet3.VulkanActive)
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 没有真正启用 Vulkan,换 " + text4);
									continue;
								}
								float[] array3 = ProbeForward(ncnnNet3, input, num);
								ct.ThrowIfCancellationRequested();
								string text5 = model.ResidualAdd ? GpuQualify.InspectResidual(array3) : GpuQualify.Inspect(array3);
								if (text5 != null)
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 交出来的画面是坏的," + text4);
									AppDebug.LogD($"超分判定 {text3} 输出不合格:{text5} — {ncnnNet3.Note}");
									continue;
								}
								if (!GpuQualify.Compare(array, array3, flag && !mixed, out string detail))
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 的结果与 CPU 对不上," + text4);
									AppDebug.LogD($"超分判定 {text3} 未过:{detail} — {ncnnNet3.Note}");
									continue;
								}
								AppDebug.Log($"超分走 ncnn({text3} / {model.Label}): {ncnnNet3.Note}");
								AppDebug.LogD($"超分判定 {text3} 通过:{detail}({num}×{num} 探针) · {DeviceCapabilities.Describe()}");
								gpuNet = ncnnNet3;
								ncnnNet3 = null;
								gpuFp16 = flag;
								gpuMixed = mixed;
								break;
							}
							catch (Exception ex) when (!(ex is System.OperationCanceledException))
							{
								AppDebug.Log("⚠ 超分:" + text3 + " 跑不起来,换 " + text4 + "(" + ex.GetType().Name + ": " + ex.Message.Split('\n')[0] + ")");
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
							AppDebug.Log("⚠ 超分:GPU 探针不可用(" + reason + "),回退 CPU 后端");
							if (manualGpu)
							{
								AppDebug.Log("⚠ 超分:推理后端手动选择了 GPU(Vulkan)，但本机无可用 Vulkan 或数值对拍未通过，已安全回退 CPU（不闪退）");
							}
							string fallbackNote = cpuNote + " · GPU不可用回退CPU";
							SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, fallbackNote, cpuMs, 0.0, manualGpu ? "GPU(手动)不可用回退CPU" : "GPU探针失败回退CPU");
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, fallbackNote, nativeScale));
						}
						ct.ThrowIfCancellationRequested();
						double gpuMs = MeasureProbeMs(gpuNet, input, num, 2, ct);
						ct.ThrowIfCancellationRequested();
						bool pickGpu = manualGpu || ShouldPreferGpuBySpeed(cpuMs, gpuMs);
						string speedup = (gpuMs > 0.0) ? (cpuMs / gpuMs).ToString("0.00") : "?";
						string cpuGflops = FormatGflops(probeFlops, cpuMs);
						string gpuGflops = FormatGflops(probeFlops, gpuMs);
						string gflopsNote = (cpuGflops.Length > 0) ? (" · CPU" + cpuGflops + " · GPU" + gpuGflops) : "";
						if (manualGpu)
						{
							AppDebug.Log($"超分推理后端=GPU(手动): 实测 GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms（GPU/CPU {speedup}×，手动档跳过 {GpuSpeedupThreshold:0.00}× 速度门槛）{gflopsNote}");
						}
						else
						{
							AppDebug.Log($"超分后端实测: GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms → 选 {(pickGpu ? "GPU" : "CPU")}(GPU/CPU 加速比 {speedup}×,门槛 ≥{GpuSpeedupThreshold:0.00}×){gflopsNote}");
						}
						if (!pickGpu)
						{
							string cpuChosenNote = cpuNote + $" · 后端实测选CPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
							SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, cpuChosenNote, cpuMs, gpuMs, "CPU(实测更快)");
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, cpuChosenNote, nativeScale));
						}
						string gpuChosenNote = gpuNet.Note + $" · 后端实测选GPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
						SaveBackendCacheEntry(cacheKey, useGpu: true, gpuFp16: gpuFp16, gpuChosenNote, cpuMs, gpuMs, manualGpu ? "GPU(手动)" : "GPU(实测更快)", gpuMixed);
						return Save(NewRunner(model, ncnnParam, text, useGpu: true, gpuFp16: gpuFp16, gpuChosenNote, nativeScale, gpuMixed));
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
					RetireNets();
					throw new InvalidOperationException("超分用不了:本机 ncnn/Vulkan 建不起来(" + ex2.Message.Split('\n')[0] + ")", ex2);
				}
			}
		}
		finally
		{
			_runnerGate.Release();
		}
	}

	private static UpscaleRunner NewRunner(UpscaleModel model, string ncnnParam, string ncnnBin, bool useGpu, bool gpuFp16, string note, int nativeScale, bool mixed = false)
	{
		return new UpscaleRunner
		{
			Note = note + " · " + model.Label,
			Model = model,
			NativeScale = nativeScale,
			NcnnParam = ncnnParam,
			NcnnBin = ncnnBin,
			UseGpu = useGpu,
			GpuFp16 = gpuFp16,
			GpuMixed = mixed
		};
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
			if (_compactCache == compact && !smaller && _cpuPoolShape == cpuPoolShape) return;
			RetireNets();
			_compactCache = compact;
			_cpuPoolShape = cpuPoolShape;
		}
		FlushRetired(betweenTiles: true);
	}

	private static NcnnNet NcnnForSize(int w, int h, UpscaleRunner runner)
	{
		(int, string, int, int) tuple;
		bool disablePool;
		bool gpu = runner.UseGpu;
		bool mixed = gpu && runner.GpuMixed;
		lock (_lock)
		{
			// One repeating CPU shape owns a local allocator. A single unpooled
			// net serves every edge shape, so odd edges cannot grow the pool.
			bool warm = _compactCache && !gpu && !runner.Model.ResidualAdd && _cpuPoolShape == (w, h);
			tuple = (mixed ? 3 : BackendSlot(gpu, runner.GpuFp16), runner.Model.Key + ((runner.NativeScale == 2) ? "#x2" : ""),
				_compactCache && !warm ? 0 : w, _compactCache && !warm ? 0 : h);
			if (_ncnnNets.TryGetValue(tuple, out NcnnNet value)) return value;
			disablePool = !warm && (_compactCache || runner.Model.ResidualAdd) && !gpu;
		}
		// Vulkan pipeline compilation can block in a vendor driver. Session
		// reset and memory pressure callbacks must still be able to set flags.
		NcnnNet ncnnNet = NcnnNet.Create(runner.NcnnParam, runner.NcnnBin, DeviceCapabilities.NcnnThreads,
			gpu, registerRifeWarp: false, runner.GpuFp16, useSharedPipelineCache: true,
			disableLocalPool: disablePool, gpuMixed: mixed);
		lock (_lock)
		{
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
				AppDebug.Log($"超分模型(ncnn) tile {w}×{h}: {ncnnNet.Note}");
			}
			return ncnnNet;
		}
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
		_gpuGateDead = false;
		_runner = null;
		_runnerX2 = null;
		_runnerKey = "";
		_runnerX2Key = "";
		foreach (NcnnNet value in _ncnnNets.Values)
		{
			_retired.Add(value);
		}
		_ncnnNets.Clear();
		_netOrder.Clear();
	}

	private static void RetireNets()
	{
		lock (_lock)
		{
			foreach (NcnnNet value in _ncnnNets.Values)
			{
				_retired.Add(value);
			}
			_ncnnNets.Clear();
			_netOrder.Clear();
		}
	}

	private static void FlushRetired(bool betweenTiles = false)
	{
		List<NcnnNet> list = null;
		lock (_lock)
		{
			if (_inFlight == (betweenTiles ? 1 : 0) && _retired.Count > 0)
			{
				list = new List<NcnnNet>(_retired);
				_retired.Clear();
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
		AppDebug.LogD($"释放退役 ncnn 网 {list.Count} 张");
	}

	public static double ClampScale(double scale)
	{
		return Math.Clamp(scale, 1.0, 4.0);
	}

	public static string ScaleLabel(double scale)
	{
		if (!(scale <= 1.0))
		{
			return $"{scale:0.#}x";
		}
		return "关";
	}

	public static async Task<(int w, int h)> UpscaleAsync(string input, string output, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, bool jpeg = false, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes, BlurRepairMode blurRepairMode = BlurRepairMode.Auto)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		UpscaleRunner? runner = null;
		try
		{
			// 糊图修复(Auto)需要原生 4× 模型来执行 0.25×→4× 或 0.5×→4×；即使目标倍率是 2× 也不能选 X2 旁路模型。
			runner = await GetRunnerAsync(ClampScale(scale), modelIndex, ct, preferNative4x: blurRepairMode != BlurRepairMode.Off);
			(int, int) result = await Task.Run(() => RunCore(input, output, scale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, jpeg, progress, ct, maxOutputSide, maxComposeBytes, blurRepairMode), ct);
			progress?.Report((100, "完成"));
			return result;
		}
		finally
		{
			if (runner != null && runner.Model.LargeWorkspace)
			{
				// Release large RRDB and Real-CUGAN workspaces before the next image.
				RetireNets();
			}
			ReleaseInFlight();
			VideoService.ReleaseIdleNetworks();
		}
	}

	public static async Task<SKBitmap> UpscaleToBitmapAsync(string input, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes, BlurRepairMode blurRepairMode = BlurRepairMode.Auto)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		UpscaleRunner? runner = null;
		try
		{
			runner = await GetRunnerAsync(ClampScale(scale), modelIndex, ct, preferNative4x: blurRepairMode != BlurRepairMode.Off);
			return await Task.Run(delegate
			{
				using SKBitmap sKBitmap = DecodeForProcessing(input, scale, maxOutputSide, maxComposeBytes);
				return RunCoreOnBitmap(sKBitmap, scale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, maxOutputSide, blurRepairMode, out _, out _);
			}, ct);
		}
		finally
		{
			if (runner != null && runner.Model.LargeWorkspace)
			{
				RetireNets();
			}
			ReleaseInFlight();
			VideoService.ReleaseIdleNetworks();
		}
	}

	internal static async Task<SKBitmap> RenderVideoFrameAsync(SKBitmap frame, VideoService.VideoOptions opt, double scale,
		int modelIndex, IProgress<(int pct, string msg)>? progress, CancellationToken ct, VideoTileBuffer? tileBuffer, SKBitmap? nextFrame = null)
	{
		ct.ThrowIfCancellationRequested();
		if (!opt.Upscale)
			return Enhance(frame.Copy(), opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp, opt.Dehaze,
				opt.Detail, opt.Deblur, progress, ct);
		lock (_lock) _inFlight++;
		try
		{
			var target = opt.UpscalePlan ?? throw new InvalidOperationException("缺少视频超分尺寸");
			if (frame.Width != target.SourceW || frame.Height != target.SourceH)
				throw new InvalidOperationException($"解码画面为 {frame.Width}×{frame.Height}，与原片尺寸 {target.SourceW}×{target.SourceH} 不一致。");
			// Use the native 2x network for sub-2x output when available. Each tile
			// is composited directly at the approved resolution, including 1x.
			var runner = await GetRunnerAsync(target.UseX2 ? 2.0 : 4.0, modelIndex, ct, video: true).ConfigureAwait(false);
			double factor = Math.Clamp(ClampScale(scale), 1.0, runner.NativeScale);
			return RunCoreInner(frame, factor, runner, opt.Denoise, opt.Clarity, opt.Sharpen, opt.Unsharp,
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
			bool downscaled;
			SKBitmap sKBitmap = FrameTools.DecodeScaled(input, 4096, out downscaled);
			return Enhance(sKBitmap, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, HasTransparency(sKBitmap) ? sKBitmap : null);
		}, ct);
	}

	public static Task EnhanceAsync(string input, string output, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, bool jpeg, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken))
	{
		return Task.Run(delegate
		{
			bool downscaled;
			SKBitmap sKBitmap = FrameTools.DecodeScaled(input, 4096, out downscaled);
			if (downscaled)
			{
				AppDebug.Log($"⚠ 本次仅增强同样按 {4096} 上限缩小输入({sKBitmap.Width}×{sKBitmap.Height})" + " —— 与超分共用同一规则,所以输出分辨率会跟着变");
			}
			using SKBitmap bmp = Enhance(sKBitmap, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, HasTransparency(sKBitmap) ? sKBitmap : null);
			SaveBmp(bmp, output, jpeg);
		}, ct);
	}

	/// <summary>
	/// 图片页/旧调用口径:按整帧 160MB 预算预缩 + 输出长边 4096 上限。
	/// 视频作业不走这里,改用 <see cref="VideoUpscalePolicy"/> 的“源尺寸 × 倍率”口径。
	/// </summary>
	public static (int w, int h) OutputSize(int srcW, int srcH, double scale, int modelIndex = -1)
	{
		(int w, int h) tuple = DecodeSize(srcW, srcH, scale, MaxInputSide, ComposeBudgetBytes, MaxOutputSide);
		int item = tuple.w;
		int item2 = tuple.h;
		double num = EffectiveScale(item, item2, scale, MaxOutputSide);
		return (w: Math.Max(1, (int)Math.Round((double)item * num)), h: Math.Max(1, (int)Math.Round((double)item2 * num)));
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
		if (modelScale < 1)
		{
			modelScale = 4;
		}
		if (maxInputSide < 1)
		{
			maxInputSide = MaxInputSide;
		}
		double val = Math.Min(1.0, (double)maxInputSide / (double)Math.Max(srcW, srcH));
		if (maxComposeBytes > 0)
		{
			long num = (long)srcW * (long)srcH;
			double actualScale = EffectiveScale(srcW, srcH, modelScale, maxOutputSide);
			double num2 = actualScale * actualScale * 4.0;
			val = Math.Min(val, Math.Sqrt((double)maxComposeBytes / (num2 * (double)num)));
		}
		return (w: Math.Max(1, (int)Math.Round((double)srcW * val)), h: Math.Max(1, (int)Math.Round((double)srcH * val)));
	}

	/// <summary>旧口径:图片页默认 4096 输出上限。视频作业传 0(不设上限),尺寸由 VideoUpscalePolicy 另判。</summary>
	public static double EffectiveScale(int srcW, int srcH, double scale)
	{
		return EffectiveScale(srcW, srcH, scale, MaxOutputSide);
	}

	/// <summary>maxOutputSide 传 0 表示不设输出长边上限(视频作业走这条);图片页默认仍 4096。</summary>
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

	private static (int w, int h) RunCore(string input, string output, double requested, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, bool jpeg, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes, BlurRepairMode blurRepairMode = BlurRepairMode.Auto)
	{
		using SKBitmap sKBitmap = DecodeForProcessing(input, requested, maxOutputSide, maxComposeBytes);
		using SKBitmap bmp = RunCoreOnBitmap(sKBitmap, requested, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, maxOutputSide, blurRepairMode, out int outW, out int outH);
		progress?.Report((99, "保存…"));
		SaveBmp(bmp, output, jpeg);
		return (outW, outH);
	}

	/// <summary>
	/// 自动按模糊程度选比例，固定缩放绕过检测，关闭时直接超分。
	/// 透明图 Alpha 只在最终输出尺寸按原始 Alpha 合成一次。
	/// </summary>
	private static SKBitmap RunCoreOnBitmap(SKBitmap src, double requested, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int maxOutputSide, BlurRepairMode blurRepairMode, out int outW, out int outH)
	{
		int width = src.Width;
		int height = src.Height;
		double req = Math.Clamp(requested, 1.0, runner.NativeScale);
		BlurPreScalePlan? plan = null;
		if (blurRepairMode != BlurRepairMode.Off)
		{
			double edge = blurRepairMode == BlurRepairMode.Auto
				? BlurPreScalePolicy.EstimateBlurWidth(ToGray8(src), width, height) : 0;
			ct.ThrowIfCancellationRequested();
			plan = BlurPreScalePolicy.Plan(width, height, req, blurRepairMode, edge);
			LogBlurPlan(runner, plan, blurRepairMode);
		}
		if (plan != null && plan.ApplyPreScale)
		{
			return RunBlurPlan(src, plan, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, out outW, out outH);
		}
		double num = EffectiveScale(width, height, req, maxOutputSide);
		(int, int) result = OutSize(width, height, num);
		if (num > 1.0)
		{
			AppDebug.LogD($"输出尺寸: {result.Item1}×{result.Item2} · 模型 {runner.NativeScale}x" + ((num < req - 1E-06) ? $" · 受输出上限 {(maxOutputSide > 0 ? maxOutputSide.ToString() : "无")}px 限制" : "") + ((requested > (double)runner.NativeScale) ? " · 超出模型上限的部分是插值" : ""));
			progress?.Report((3, $"输出 {result.Item1}×{result.Item2}"));
		}
		SKBitmap bmp = RunCoreInner(src, num, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct);
		outW = result.Item1;
		outH = result.Item2;
		return bmp;
	}

	private static void LogBlurPlan(UpscaleRunner runner, BlurPreScalePlan plan, BlurRepairMode mode)
	{
		try
		{
			string cap = plan.OutputCapped ? $"（请求 {plan.DesiredOutputWidth}×{plan.DesiredOutputHeight}，受 4096/内存保护）" : "";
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

	private static unsafe SKBitmap RunBlurPlan(SKBitmap originalSrc, BlurPreScalePlan plan, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, out int outW, out int outH)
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
				unsharp, dehaze, detail, deblur, progress, ct, skipEnhance: true, imageTarget: (w, h));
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

	/// <summary>
	/// 解码一帧待超分图。maxComposeBytes 是“整帧内存预算”;视频分块路径传 0 =
	/// 不按整帧预算预缩(分块内存只取决于块大小),避免 4K/1440p 先被抹掉细节再放大。
	/// </summary>
	private static SKBitmap DecodeForProcessing(string input, double requested, int maxOutputSide, long maxComposeBytes)
	{
		bool downscaled;
		SKBitmap sKBitmap = FrameTools.DecodeScaled(input, MaxInputSide, out downscaled);
		int width = sKBitmap.Width;
		int height = sKBitmap.Height;
		var (num, num2) = DecodeSize(width, height, requested, MaxInputSide, maxComposeBytes, maxOutputSide);
		if (num != width || num2 != height)
		{
			SKBitmap sKBitmap2 = ResizeTo(sKBitmap, num, num2);
			sKBitmap.Dispose();
			sKBitmap = sKBitmap2;
			AppDebug.LogD($"原图 {width}×{height} → 按整帧内存预算缩到 {sKBitmap.Width}×{sKBitmap.Height}(视频分块路径不走这一步)");
		}
		else if (downscaled)
		{
			AppDebug.LogD($"原图 {width}×{height} 超过长边 {MaxInputSide}:按上限缩放解码");
		}
		return sKBitmap;
	}

	private static (int w, int h) OutSize(int sw, int sh, double scale)
	{
		return (w: Math.Max(1, (int)Math.Round((double)sw * scale)), h: Math.Max(1, (int)Math.Round((double)sh * scale)));
	}

	// 视频每帧都会进入 RunCoreInner；同一分块布局只记一次日志，避免逐帧落盘写日志。
	private static readonly object _tileLayoutLogLock = new object();

	private static bool _tileLayoutLogSeen;

	private static long _tileLayoutLogKey;

	private static SKBitmap RunCoreInner(SKBitmap src, double scale, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct, SKBitmap? alphaRefOverride = null, bool skipEnhance = false, VideoUpscalePlan? videoTarget = null, VideoTileBuffer? tileBuffer = null, (int w, int h)? imageTarget = null, SKBitmap? nextFrame = null, int videoTileSize = 0)
	{
		int width = src.Width;
		int height = src.Height;
		(int w, int h) tuple = videoTarget == null ? imageTarget ?? OutSize(width, height, scale) : (videoTarget.W, videoTarget.H);
		int item = tuple.w;
		int item2 = tuple.h;
		bool flag = videoTarget == null && HasTransparency(src);
		long canvasBytes = checked((long)item * item2 * 4);
		long canvases = canvasBytes * (flag ? 3 : 2);
		tileBuffer ??= new VideoTileBuffer();
		int cap = DeviceCapabilities.TileInput;
		if (runner.Model.TileInputCap > 0) cap = Math.Min(cap, runner.Model.TileInputCap);
		long? available = MemoryGuard.AvailableBytes(refresh: videoTarget == null || videoTarget.SoftwareHevc);
		if (videoTarget != null)
		{
			cap = InferenceMemoryPolicy.VideoTileCap(cap, runner.Model.Key == "general-x4v3" && runner.UseGpu ? 4 : runner.NativeScale, available,
				videoTarget.Pixels, videoTarget.SoftwareHevc, videoTileSize);
		}
		var device = runner.UseGpu ? DeviceCapabilities.Adreno : AdrenoClass.Other;
		bool adreno = device != AdrenoClass.Other;
		if (adreno)
		{
			// General 2x still has a 4x trunk; bound its intermediate storage too.
			bool heavy = runner.NativeScale >= 4 || runner.Model.Key == "general-x4v3" || runner.Model.ResidualAdd;
			cap = Math.Min(runner.Latency.Limit, AdrenoTilePolicy.Cap(device, cap, heavy,
				!runner.GpuFp16 && !runner.GpuMixed, available));
		}
		bool cpuPool = videoTarget != null && !runner.UseGpu && !runner.Model.ResidualAdd &&
			InferenceMemoryPolicy.UseCpuTilePool(available, videoTarget.RequiredBytes, System.Environment.Is64BitProcess,
				MemoryGuard.TrimRequested, tileBuffer.PoolActive);
		if (cpuPool) cap = Math.Min(InferenceMemoryPolicy.CpuPoolCap(available, videoTarget!.RequiredBytes,
				runner.Model.Key == "general-x4v3" && runner.NativeScale == 2 && !videoTarget.SoftwareHevc), cap);
		int desiredTile = InferenceMemoryPolicy.Tile(cap, available, canvases,
			runner.Model.LargeWorkspace, MemoryGuard.TrimRequested);
		int previous = tileBuffer.Window.Current;
		int tileInput = tileBuffer.Window.Select(desiredTile, System.Environment.TickCount64);
		bool smaller = previous > tileInput;
		// The video path shares a dynamic net across all edge geometries.
		bool compact = adreno || videoTarget != null || MemoryGuard.Constrained || tileInput <= 384;
		if ((smaller && !cpuPool) || (compact && !tileBuffer.Compact)) tileBuffer.Trim();
		tileBuffer.Compact = compact;
		int margin = runner.Model.Key == "animevideov3" ? 24 : 32;
		bool balance = cpuPool || (adreno && !runner.Model.ResidualAdd);
		int tileW = balance ? InferenceMemoryPolicy.BalancedExtent(width, tileInput, margin) : tileInput;
		int tileH = balance ? InferenceMemoryPolicy.BalancedExtent(height, tileInput, margin) : tileInput;
		ConfigureCache(compact, smaller && !cpuPool, cpuPool ? (tileW, tileH) : default);
		if (previous != tileInput || tileBuffer.PoolActive != cpuPool)
			AppDebug.LogD($"自适应分块 {tileW}×{tileH} · 可用预算 {available >> 20} MiB · CPU 工作区复用 {cpuPool} · Adreno {device}");
		tileBuffer.PoolActive = cpuPool;
		// Real-CUGAN 的所有分块统一补到同一对「最大块预填充尺寸」再推理：
		// ncnn 每个 Net 的本地池会保留峰值工作区，按块尺寸建 4 张不同尺寸的网会叠出数 GB 内存；
		// 统一尺寸后整个作业只建 1 张网，小块多出的右侧/底部用 reflect101 补齐，输出仍裁左上 4w×4h。
		int residNetW = 0;
		int residNetH = 0;
		if (runner.Model.ResidualAdd)
		{
			int residPad = Math.Max(0, runner.Model.Prepad);
			int maxRawW = Math.Min(width, tileInput);
			int maxRawH = Math.Min(height, tileInput);
			residNetW = maxRawW + residPad * 2 + (maxRawW & 1);
			residNetH = maxRawH + residPad * 2 + (maxRawH & 1);
		}
		// animevideov3 主干 18 层 3x3，另留 2px 给采样及 4px 给贴回邻域。
		// 其它模型保留 32px 单侧上下文。步长和裁剪共用同一个边界。
		int stepX = tileW - 2 * margin, stepY = tileH - 2 * margin;
		int num2 = width <= tileW ? 1 : 1 + (width - tileW + stepX - 1) / stepX;
		int num3 = height <= tileH ? 1 : 1 + (height - tileH + stepY - 1) / stepY;
		int num4 = num2 * num3;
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
				AppDebug.LogD($"大图分块: {num2}×{num3}={num4} 块({tileW}×{tileH},手机内存保护)");
			}
		}
		int nativeScale = runner.NativeScale;
		// P0-1: 目标倍率小于模型 native 倍率(2x < 4x)时,直接按目标尺寸建画布,
		// 每块按 目标/源 比例绘制到位;不再先分配 native 4x 整帧画布、末尾再整帧 Resize 回目标。
		// num5/num6 是“目标像素 / 源像素”;相邻块共用同一取整公式,边界严格对齐。
		double num5 = (double)item / (double)width;
		double num6 = (double)item2 / (double)height;
		MemoryGuard.Require(canvases + (64L << 20), "超分", refresh: false);
		SKBitmap sKBitmap3 = new SKBitmap(new SKImageInfo(item, item2, SKColorType.Bgra8888, SKAlphaType.Opaque));
		// 所有分块(含直写)都覆盖完整目标矩形且输出不透明,无需先整幅清黑再覆盖一次。
		int num7 = 0;
		try
		{
			// 分块绘制共用一个光栅画布和画笔;直接写入路径不经过 Skia。
			using SKCanvas sKCanvas3 = new SKCanvas(sKBitmap3);
			using SKPaint sKPaint3 = new SKPaint
			{
				FilterQuality = SKFilterQuality.High
			};
			bool directNative = videoTarget != null && item == width * nativeScale && item2 == height * nativeScale;
			for (int i = 0; i < num3; i++)
			{
				for (int j = 0; j < num2; j++)
				{
					ct.ThrowIfCancellationRequested();
					MemoryGuard.Require(48L << 20, "超分分块", refresh: false);
					JobMetrics.SetTile(num7 + 1, num4);
					long tileStart = Stopwatch.GetTimestamp();
					int num8 = j * stepX;
					int num9 = i * stepY;
					int num10 = Math.Min(tileW, width - num8);
					int num11 = Math.Min(tileH, height - num9);
					int slot = i * num2 + j;
					// Release optional working sets at a safe point between calls.
					// Keep the current frame's coordinates, then shrink the next frame.
					if (videoTarget != null && (tileBuffer.PoolActive || canCompare) && MemoryGuard.Constrained)
					{
						if (tileBuffer.PoolActive) ConfigureCache(true, true, default);
						tileBuffer.PoolActive = false;
						lookAhead = canCompare = false;
						reuse.Clear();
						AppDebug.LogD("可用内存下降，已回收超分工作区和分块缓存");
					}
					bool hit = reuse.Has(slot);
					bool keep = lookAhead && VideoTileReuse.SameRegion(src.GetPixelSpan(), src.RowBytes,
						nextFrame!.GetPixelSpan(), nextFrame.RowBytes, num8, num9, num10, num11);
					if (hit) JobPause.Wait(ct);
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
						int outW = 0;
						int outH = 0;
						int tileRawW = 0;
						int tileRawH = 0;
						if (runner.Model.ResidualAdd)
						{
							residual = RunResidualTileInference(sKBitmap4, runner, num31, text, progress, ct, residNetW, residNetH, tileBuffer, out tileRawW, out tileRawH, out rawPlanes, out outW, out outH);
						}
						else if (!hit)
						{
							planes = RunTileInference(sKBitmap4, runner, num31, text, progress, ct, out outW, out outH, tileBuffer);
						}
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
						byte[]? featherOldTop = null;
						byte[]? featherOldLeft = null;
						if (num4 > 1)
						{
							int topBandH = seamY - num28;
							if (topBandH > 0 && num29 > num27)
							{
								featherOldTop = CaptureRect(sKBitmap3, num27, num28, num29 - num27, topBandH);
							}
							int leftBandW = seamX - num27;
							int leftBandY = Math.Max(num28, seamY);
							int leftBandH = num30 - leftBandY;
							if (leftBandW > 0 && leftBandH > 0)
							{
								featherOldLeft = CaptureRect(sKBitmap3, num27, leftBandY, leftBandW, leftBandH);
							}
						}
						if (!hit && directNative && !runner.Model.ResidualAdd &&
							outW == num10 * nativeScale && outH == num11 * nativeScale)
						{
							WritePlanesRegion(planes!, outW, outH, sKBitmap3, num27, num28,
								num23 * nativeScale, num24 * nativeScale,
								(num25 - num23) * nativeScale, (num26 - num24) * nativeScale);
						}
						else if (!hit)
						{
							using SKBitmap tile = runner.Model.ResidualAdd
								? ComposeCuganResidual(rawPlanes!, tileRawW, tileRawH, residual!, outW, outH)
								: BitmapFromPlanes(planes!, outW, outH);
							sKCanvas3.DrawBitmap(tile,
								new SKRect(num23 * nativeScale, num24 * nativeScale, num25 * nativeScale, num26 * nativeScale),
								new SKRect(num27, num28, num29, num30), sKPaint3);
							sKCanvas3.Flush();
						}
						// A tile hit replaces only the unblended model output. Still
						// blend neighbours, mix the source and run postprocessing afresh.
						if (canCompare)
							reuse.Transfer(slot, WritableCanvas(sKBitmap3), sKBitmap3.RowBytes,
								num27, num28, num29 - num27, num30 - num28, keep);
						if (num4 > 1 && (featherOldTop != null || featherOldLeft != null))
						{
							BlendFeather(sKBitmap3, num27, num28, num29, num30, seamX, seamY, featherOldTop, featherOldLeft);
						}
					}
					int gear = videoTarget == null ? AppSettings.PerfGear : JobThrottle.ActiveGear;
					if (gear < 3)
						JobThrottle.AfterTile(gear, Stopwatch.GetElapsedTime(tileStart).TotalMilliseconds, ct);
					num7++;
					if (num4 > 1)
					{
						progress?.Report((5 + (int)(85.0 * (double)num7 / (double)num4), $"分块 {num7}/{num4}"));
					}
				}
			}
		}
		catch
		{
			sKBitmap3.Dispose();
			throw;
		}
		finally
		{
			JobMetrics.SetTile(0, 0);
		}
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
		int rawW = 0, int rawH = 0)
	{
		bool residual = runner.Model.ResidualAdd;
		for (int attempt = 0; ; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			bool gpu = runner.UseGpu;
			try
			{
				bool watch = gpu && DeviceCapabilities.Adreno != AdrenoClass.Other;
				using var guard = watch ? new UpscaleGpuWatch(runner.Model.Key) : null;
				var net = NcnnForSize(width, height, runner);
				ct.ThrowIfCancellationRequested();
				long start = Stopwatch.GetTimestamp();
				float[] output = net.Run(input, width, height, 3, out resultW, out resultH,
					out int channels, residual ? null : buffer);
				ct.ThrowIfCancellationRequested();
				double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
				if (watch && runner.Latency.Observe(Math.Max(width, height), elapsed))
					AppDebug.Log($"超分 GPU 单块耗时 {elapsed:0} ms，下次绘制时分块上限调整为 {runner.Latency.Limit}");
				string? bad;
				if (residual)
				{
					ValidateCuganOutput(output, resultW, resultH, channels, rawW, rawH, width, height);
					bad = GpuQualify.InspectResidual(output);
				}
				else
				{
					if (channels != 3 || resultW != width * runner.NativeScale || resultH != height * runner.NativeScale)
						throw new InvalidOperationException($"超分输出形状异常: {resultW}×{resultH}×{channels}");
					bad = GpuQualify.InspectTile(output.AsSpan(0, checked(resultW * resultH * channels)));
				}
				if (bad != null) throw new InvalidOperationException("超分输出不合格: " + bad);
				return output;
			}
			catch (Exception ex) when (gpu && attempt == 0 && ex is InvalidOperationException or ExternalException)
			{
				ct.ThrowIfCancellationRequested();
				runner.UseGpu = false;
				runner.GpuMixed = false;
				_gateDead[GateKey(runner.Model)] = "GPU 实际分块推理失败";
				_gpuGateDead = true;
				buffer.Reuse.Clear();
				RetireNets();
				FlushRetired(betweenTiles: true);
				AppDebug.Log($"超分 GPU 异常（{width}×{height}，{ex.GetType().Name}），切换 CPU 重算当前块");
			}
		}
	}

	private static float[] RunTileInference(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct, out int outW, out int outH, VideoTileBuffer tileBuffer)
	{
		int width = src.Width;
		int height = src.Height;
		int num = 3 * height * width;
		float[] array = tileBuffer.AcquireInput(num);
		FillPixelArray(src, array, width, height);
		JobPause.Wait(ct);
		int resultW = 0;
		int resultH = 0;
		float[] result = null!;
		using (new Timer(delegate
		{
			progress?.Report((hbPct, hbText));
		}, null, 2000, 2000))
		{
			result = InferChecked(runner, array, width, height, tileBuffer, ct, out resultW, out resultH);
		}
		outW = resultW;
		outH = resultH;
		return result;
	}

	// Only used for the renderer-owned, full-size BGRA canvas, never a source subset.
	private static unsafe Span<byte> WritableCanvas(SKBitmap canvas)
		=> new((void*)canvas.GetPixels(), checked(canvas.RowBytes * canvas.Height));

	private unsafe static byte[]? CaptureRect(SKBitmap bmp, int x, int y, int w, int h)
	{
		if (w <= 0 || h <= 0)
		{
			return null;
		}
		int stride = bmp.RowBytes;
		byte[] data = new byte[checked(w * h * 4)];
		byte* pixels = (byte*)bmp.GetPixels();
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
	/// Real-CUGAN up4x-denoise3x 专用块推理：
	/// 19px Reflect101 预填充 + 奇数右/底补 1px 偶对齐；模型输出是残差 Δ，
	/// 校验后裁取左上 4w×4h 与最近邻 4× 源图相加 clamp/half-up，绝不能直接当图像输出。
	/// </summary>
	private static float[] RunResidualTileInference(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int netW, int netH, VideoTileBuffer tileBuffer, out int w, out int h, out float[] raw, out int outW, out int outH)
	{
		w = src.Width;
		h = src.Height;
		int prepad = Math.Max(0, runner.Model.Prepad);
		int padL = prepad;
		int padT = prepad;
		int padR = prepad + (w & 1);
		int padB = prepad + (h & 1);
		int pw = w + padL + padR;
		int ph = h + padT + padB;
		// 同一作业内统一使用最大块的预填充尺寸（偶数），复用同一张 ncnn 网，避免不同 tile 尺寸多网叠加内存。
		int runW = Math.Max(pw, netW);
		int runH = Math.Max(ph, netH);
		if ((runW & 1) != 0)
		{
			runW++;
		}
		if ((runH & 1) != 0)
		{
			runH++;
		}
		if (w < 20 || h < 20)
		{
			AppDebug.LogD($"Real-CUGAN 输入块 {w}×{h} 小于 20px，按 reflect101 镜像预填充处理");
		}
		int rawWidth = w;
		int rawPlane = w * h;
		float[] rawArr = tileBuffer.AcquireInput(rawPlane * 3);
		FillPixelArray(src, rawArr, w, h);
		int padPlane = checked(runW * runH);
		float[] padded = new float[checked(padPlane * 3)];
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
		JobPause.Wait(ct);
		int resultW = 0;
		int resultH = 0;
		float[] result = null!;
		using (new Timer(delegate
		{
			progress?.Report((hbPct, hbText));
		}, null, 2000, 2000))
		{
			result = InferChecked(runner, padded, runW, runH, tileBuffer, ct, out resultW, out resultH, w, h);
		}
		outW = resultW;
		outH = resultH;
		raw = rawArr;
		return result;
	}

	private static void ValidateCuganOutput(float[] residual, int outW, int outH, int outC, int w, int h, int pw, int ph)
	{
		if (outC != 3)
		{
			throw new InvalidOperationException($"Real-CUGAN 输出通道数异常: {outC}(应为 3)");
		}
		if (outW < w * 4 || outH < h * 4 || residual.Length != outW * outH * outC)
		{
			throw new InvalidOperationException($"Real-CUGAN 输出尺寸异常: {outW}×{outH}×{outC}(输入块 {w}×{h}，预填充 {pw}×{ph}，期望至少 {w * 4}×{h * 4})");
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
				byte* outRow = p0 + (long)y * (long)ow * 4L;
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
		int plane = checked(planeW * planeH);
		int dstStride = dst.RowBytes;
		byte* p0 = (byte*)dst.GetPixels();
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), copyH);
		Parallel.For(0, bands, delegate(int band)
		{
			int y0 = (int)((long)copyH * band / bands);
			int y1 = (int)((long)copyH * (band + 1) / bands);
			for (int ry = y0; ry < y1; ry++)
			{
				int i0 = (srcY + ry) * planeW + srcX;
				byte* outRow = p0 + (long)(dstY + ry) * dstStride + (long)dstX * 4L;
				for (int rx = 0; rx < copyW; rx++)
				{
					int i = i0 + rx;
					byte* p = outRow + (long)rx * 4L;
					p[0] = (byte)Math.Clamp((int)Math.Round(planes[plane * 2 + i] * 255f), 0, 255);
					p[1] = (byte)Math.Clamp((int)Math.Round(planes[plane + i] * 255f), 0, 255);
					p[2] = (byte)Math.Clamp((int)Math.Round(planes[i] * 255f), 0, 255);
					p[3] = byte.MaxValue;
				}
			}
		});
		GC.KeepAlive(dst);
	}

	private unsafe static void FillPixelArray(SKBitmap src, float[] tensor, int w, int h)
	{
		bool direct = (src.ColorType == SKColorType.Bgra8888 || src.ColorType == SKColorType.Rgba8888)
			&& src.AlphaType == SKAlphaType.Opaque;
		using var copy = direct ? null : src.Copy(SKColorType.Bgra8888)
			?? throw new InvalidOperationException("无法转换超分输入像素");
		var sKBitmap = copy ?? src;
		if (direct) PerfCounters.UpscaleCopySkipped();
		bool flag = sKBitmap.ColorType == SKColorType.Rgba8888;
		nint pixels = sKBitmap.GetPixels();
		int plane = w * h;
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), h);
		int stride = sKBitmap.RowBytes;
		byte* basePtr = (byte*)pixels;
		int num2 = (flag ? 0 : 2);
		int num3 = (flag ? 2 : 0);
		Parallel.For(0, bands, delegate(int band)
		{
			int num4 = (int)((long)h * (long)band / bands);
			int num5 = (int)((long)h * (long)(band + 1) / bands);
			for (int row = num4; row < num5; row++)
			for (int x = 0; x < w; x++)
			{
				int i = row * w + x;
				byte* ptr = basePtr + (long)row * stride + x * 4;
				tensor[i] = (float)(int)ptr[num2] / 255f;
				tensor[plane + i] = (float)(int)ptr[1] / 255f;
				tensor[plane * 2 + i] = (float)(int)ptr[num3] / 255f;
			}
		});
		GC.KeepAlive(sKBitmap);
	}

	private unsafe static SKBitmap BitmapFromPlanes(float[] planes, int w, int h)
	{
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		int plane = w * h;
		int bands = Math.Min(Math.Max(1, System.Environment.ProcessorCount), h);
		nint pixels = sKBitmap.GetPixels();
		byte* p0 = (byte*)pixels;
		Parallel.For(0, bands, delegate(int band)
		{
			int num = (int)((long)h * (long)band / bands);
			int num2 = (int)((long)h * (long)(band + 1) / bands);
			for (int i = num * w; i < num2 * w; i++)
			{
				byte* num3 = p0 + (long)i * 4L;
				*num3 = (byte)Math.Clamp((int)Math.Round(planes[plane * 2 + i] * 255f), 0, 255);
				num3[1] = (byte)Math.Clamp((int)Math.Round(planes[plane + i] * 255f), 0, 255);
				num3[2] = (byte)Math.Clamp((int)Math.Round(planes[i] * 255f), 0, 255);
				num3[3] = byte.MaxValue;
			}
		});
		return sKBitmap;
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

	private static void SaveBmp(SKBitmap bmp, string output, bool jpeg)
	{
		using SKImage sKImage = SKImage.FromBitmap(bmp);
		using SKData sKData = sKImage.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? 92 : 100);
		using FileStream fileStream = File.Create(output);
		sKData.SaveTo(fileStream);
		AppDebug.Log("保存完成: " + output + " · " + AppDebug.SizeText(sKData.Size));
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
