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
	}

	private static readonly object _lock = new object();

	[ThreadStatic]
	private static float[]? _pixelsScratch;

	[ThreadStatic]
	private static SKBitmap? _flatScratch;

	public static readonly UpscaleModel[] ModelList = new UpscaleModel[3]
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
		}
	};

	private static UpscaleRunner? _runner;

	private static UpscaleRunner? _runnerX2;

	private static string _runnerKey = "";

	private static string _runnerX2Key = "";

	private static readonly SemaphoreSlim _runnerGate = new SemaphoreSlim(1, 1);

	private static readonly List<NcnnNet> _retired = new List<NcnnNet>();

	private static readonly Queue<(int backend, string model, int w, int h)> _netOrder = new Queue<(int, string, int, int)>();

	private const int MaxCachedNets = 4;

	private static readonly Dictionary<(int backend, string model, int w, int h), NcnnNet> _ncnnNets = new Dictionary<(int, string, int, int), NcnnNet>();

	private static readonly Dictionary<string, string> _gateDead = new Dictionary<string, string>();

	private static volatile bool _gpuGateDead;

	private static int _inFlight;

	// 增强参数“强度”诊断每套配置只写一次；此前 Enhance 每帧都会重复写，长视频放大成百上千倍日志。
	private static readonly object _enhanceLogLock = new object();

	private static bool _enhanceLogSeen;

	private static ulong _enhanceLogKey;

	private static bool _pendingReset;

	public const int NativeScale = 4;

	public const int MaxInputSide = 4096;

	public const int MaxOutputSide = 4096;

	public const long ComposeBudgetBytes = 167772160L;

	/// <summary>视频超分允许的源长边(与缩放解码上限一致)。超过它不再静默预缩,而是明确拒绝。</summary>
	public const int VideoMaxSourceSide = MaxInputSide;

	/// <summary>
	/// 视频超分输出画布(BGRA 8888)的内存安全上限:64 MiB ≈ 1677 万像素。
	/// 分块推理时单帧峰值 ≈ 源帧 + 目标画布 + 单块工作集(约 158 MiB),
	/// 1080p→2x 画布 31.6 MiB、1440p→2x 画布 56.3 MiB 均在上限内;
	/// 4K→2x(7680×4320)画布 126.6 MiB 超限,直接返回明确错误而不是静默缩小成 4096。
	/// </summary>
	public const long VideoMaxCanvasBytes = 67108864L;

	/// <summary>
	/// 视频作业的目标尺寸决策结果。Error 非空表示“按要求做不出来,提前明确拒绝”,绝不静默缩水。
	/// 纯几何/内存判断,不碰编码器(编码器能力由调用方用 MediaFrameIO.MaxEncodableFps 另判)。
	/// </summary>
	public sealed class VideoSizing
	{
		public int SrcW { get; set; }

		public int SrcH { get; set; }

		public int W { get; set; }

		public int H { get; set; }

		/// <summary>调用方要求的倍率。</summary>
		public double Scale { get; set; }

		/// <summary>实际可达倍率(受模型 native 上限约束)。</summary>
		public double EffectiveScale { get; set; }

		/// <summary>本作业解析后的模型序号(-1 已解析成全局设置值)。</summary>
		public int ModelIndex { get; set; }

		/// <summary>该模型/档位对应的 native 倍率(2 或 4)。</summary>
		public int ModelScale { get; set; }

		public long CanvasBytes { get; set; }

		/// <summary>null = 可执行;非空 = 给界面直接显示的中文原因。</summary>
		public string? Error { get; set; }

		public override string ToString()
		{
			return $"{SrcW}×{SrcH} → {W}×{H}({EffectiveScale:0.###}x · 模型 {ModelScale}x · 画布 {(double)CanvasBytes / 1048576.0:0.#}MiB)";
		}
	}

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

	private const string BackendCacheHeader = "ALHUPX1";

	private sealed class BackendCacheEntry
	{
		public string Key { get; set; } = "";

		public bool UseGpu { get; set; }

		public bool GpuFp16 { get; set; } = true;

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
		sb.Append("mode=").Append(gpuEnabled ? "gpu" : "cpu");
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
				if (!bool.TryParse(parts[1], out bool useGpu) || !bool.TryParse(parts[2], out bool fp16))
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

	private static void SaveBackendCacheEntry(string key, bool useGpu, bool gpuFp16, string note, double cpuMs, double gpuMs, string reason)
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
				gpuFp16 ? "True" : "False",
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


	private static async Task<UpscaleRunner> GetRunnerAsync(double scale, int modelIndex = -1, CancellationToken ct = default(CancellationToken))
	{
		NativeProbe.RequireNcnn();
		await _runnerGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			ct.ThrowIfCancellationRequested();
			UpscaleModel model = ModelList[Math.Clamp((modelIndex < 0) ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
			bool useX2 = Math.Abs(scale - 2.0) < 1E-06 && model.X2Param.Length > 0;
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
				bool gpu = AppSettings.GpuAccelerate;
				bool gateForcedCpu = false;
				if (gpu && _gateDead.TryGetValue(GateKey(model), out string value))
				{
					AppDebug.Log("超分:本会话 GPU 此前已判不可用,改走 CPU(" + value.Split('\n')[0] + ")");
					gpu = false;
					gateForcedCpu = true;
				}
				try
				{
					string ncnnParam = await MobileModels.EnsureAsync(useX2 ? model.X2Param : model.NcnnParam).ConfigureAwait(continueOnCapturedContext: false);
					string text = await MobileModels.EnsureAsync(useX2 ? model.X2Bin : model.NcnnBin).ConfigureAwait(continueOnCapturedContext: false);
					ct.ThrowIfCancellationRequested();
					int nativeScale = (useX2 ? 2 : model.NativeScale);
					AppDebug.LogModelFiles("超分 " + model.Label + "(ncnn)", ncnnParam, text);
					string cacheKey = "";
					if (!gateForcedCpu)
					{
						try
						{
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
								AppDebug.Log($"超分后端缓存命中: {model.Label} · {cachedBackend} · {cached.Note}（跳过重型探针）");
								return Save(NewRunner(model, ncnnParam, text, cached.UseGpu, cached.UseGpu ? cached.GpuFp16 : true, cached.Note, nativeScale));
							}
						}
					}
					int num = 257;
					if (!gpu)
					{
						using (NcnnNet ncnnNet = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: false))
						{
							ct.ThrowIfCancellationRequested();
							ProbeForward(ncnnNet, GpuQualify.MakeInput(64, 64), 64);
							ct.ThrowIfCancellationRequested();
							AppDebug.Log("超分走 ncnn(CPU / " + model.Label + "): " + ncnnNet.Note);
							string cpuOnlyNote = ncnnNet.Note;
							if (!gateForcedCpu)
							{
								SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, cpuOnlyNote, 0.0, 0.0, "CPU(设置关GPU)");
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
						string text2 = GpuQualify.Inspect(array);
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
						bool[] array2 = new bool[2] { true, false };
						foreach (bool flag in array2)
						{
							ct.ThrowIfCancellationRequested();
							string text3 = (flag ? "GPU(默认精度)" : "GPU(关半精度)");
							string text4 = (flag ? "再试一次关半精度" : "不再降级,这趟改用 CPU");
							NcnnNet ncnnNet3 = null;
							try
							{
								ncnnNet3 = NcnnNet.Create(ncnnParam, text, DeviceCapabilities.NcnnThreads, wantVulkan: true, registerRifeWarp: false, flag, useSharedPipelineCache: true);
								ct.ThrowIfCancellationRequested();
								if (!ncnnNet3.VulkanActive)
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 没有真正启用 Vulkan,换 " + text4);
									continue;
								}
								float[] array3 = ProbeForward(ncnnNet3, input, num);
								ct.ThrowIfCancellationRequested();
								string text5 = GpuQualify.Inspect(array3);
								if (text5 != null)
								{
									AppDebug.Log("⚠ 超分:" + text3 + " 交出来的画面是坏的," + text4);
									AppDebug.LogD($"超分判定 {text3} 输出不合格:{text5} — {ncnnNet3.Note}");
									continue;
								}
								if (!GpuQualify.Compare(array, array3, flag, out string detail))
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
							string reason = "GPU 半精度/全精度两档探针都没过";
							_gateDead[GateKey(model)] = reason;
							_gpuGateDead = true;
							AppDebug.Log("⚠ 超分:GPU 探针不可用(" + reason + "),回退 CPU 后端");
							string fallbackNote = cpuNote + " · GPU不可用回退CPU";
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, fallbackNote, nativeScale));
						}
						ct.ThrowIfCancellationRequested();
						double gpuMs = MeasureProbeMs(gpuNet, input, num, 2, ct);
						ct.ThrowIfCancellationRequested();
						bool pickGpu = ShouldPreferGpuBySpeed(cpuMs, gpuMs);
						string speedup = (gpuMs > 0.0) ? (cpuMs / gpuMs).ToString("0.00") : "?";
						string cpuGflops = FormatGflops(probeFlops, cpuMs);
						string gpuGflops = FormatGflops(probeFlops, gpuMs);
						string gflopsNote = (cpuGflops.Length > 0) ? (" · CPU" + cpuGflops + " · GPU" + gpuGflops) : "";
						AppDebug.Log($"超分后端实测: GPU {gpuMs:0.#} ms vs CPU {cpuMs:0.#} ms → 选 {(pickGpu ? "GPU" : "CPU")}(GPU/CPU 加速比 {speedup}×,门槛 ≥{GpuSpeedupThreshold:0.00}×){gflopsNote}");
						if (!pickGpu)
						{
							string cpuChosenNote = cpuNote + $" · 后端实测选CPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
							SaveBackendCacheEntry(cacheKey, useGpu: false, gpuFp16: true, cpuChosenNote, cpuMs, gpuMs, "CPU(实测更快)");
							return Save(NewRunner(model, ncnnParam, text, useGpu: false, gpuFp16: true, cpuChosenNote, nativeScale));
						}
						string gpuChosenNote = gpuNet.Note + $" · 后端实测选GPU(GPU {gpuMs:0.#}ms vs CPU {cpuMs:0.#}ms)";
						SaveBackendCacheEntry(cacheKey, useGpu: true, gpuFp16: gpuFp16, gpuChosenNote, cpuMs, gpuMs, "GPU(实测更快)");
						return Save(NewRunner(model, ncnnParam, text, useGpu: true, gpuFp16: gpuFp16, gpuChosenNote, nativeScale));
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

	private static UpscaleRunner NewRunner(UpscaleModel model, string ncnnParam, string ncnnBin, bool useGpu, bool gpuFp16, string note, int nativeScale)
	{
		return new UpscaleRunner
		{
			Note = note + " · " + model.Label,
			Model = model,
			NativeScale = nativeScale,
			NcnnParam = ncnnParam,
			NcnnBin = ncnnBin,
			UseGpu = useGpu,
			GpuFp16 = gpuFp16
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

	private static NcnnNet NcnnForSize(int w, int h, UpscaleRunner runner)
	{
		lock (_lock)
		{
			(int, string, int, int) tuple = (BackendSlot(runner.UseGpu, runner.GpuFp16), runner.Model.Key + ((runner.NativeScale == 2) ? "#x2" : ""), w, h);
			if (_ncnnNets.TryGetValue(tuple, out NcnnNet value))
			{
				return value;
			}
			NcnnNet ncnnNet = NcnnNet.Create(runner.NcnnParam, runner.NcnnBin, DeviceCapabilities.NcnnThreads, runner.UseGpu, registerRifeWarp: false, runner.GpuFp16, useSharedPipelineCache: true);
			_ncnnNets[tuple] = ncnnNet;
			_netOrder.Enqueue(tuple);
			while (_ncnnNets.Count > 4 && _netOrder.Count > 0)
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

	private static void FlushRetired()
	{
		List<NcnnNet> list = null;
		lock (_lock)
		{
			if (_inFlight == 0 && _retired.Count > 0)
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

	public static async Task<(int w, int h)> UpscaleAsync(string input, string output, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, bool jpeg = false, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		try
		{
			UpscaleRunner runner = await GetRunnerAsync(ClampScale(scale), modelIndex, ct);
			(int, int) result = await Task.Run(() => RunCore(input, output, scale, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, jpeg, progress, ct, maxOutputSide, maxComposeBytes), ct);
			progress?.Report((100, "完成"));
			return result;
		}
		finally
		{
			ReleaseInFlight();
		}
	}

	public static async Task<SKBitmap> UpscaleToBitmapAsync(string input, double scale, int denoise = 0, int clarity = 0, int sharpen = 0, int unsharp = 0, int dehaze = 0, int detail = 0, int deblur = 0, IProgress<(int pct, string msg)>? progress = null, CancellationToken ct = default(CancellationToken), int modelIndex = -1, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes)
	{
		lock (_lock)
		{
			_inFlight++;
		}
		try
		{
			UpscaleRunner runner = await GetRunnerAsync(ClampScale(scale), modelIndex, ct);
			return await Task.Run(delegate
			{
				using SKBitmap sKBitmap = DecodeForProcessing(input, null, runner.NativeScale, maxComposeBytes);
				double scale2 = Math.Clamp(ClampScale(scale), 1.0, runner.NativeScale);
				double scale3 = EffectiveScale(sKBitmap.Width, sKBitmap.Height, scale2, maxOutputSide);
				return RunCoreInner(sKBitmap, scale3, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct);
			}, ct);
		}
		finally
		{
			ReleaseInFlight();
		}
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
	/// 视频作业不走这里,改用 <see cref="PlanVideoTarget"/> 的“源尺寸 × 倍率”口径。
	/// </summary>
	public static (int w, int h) OutputSize(int srcW, int srcH, double scale, int modelIndex = -1)
	{
		(int w, int h) tuple = DecodeSize(srcW, srcH, ModelScaleFor(scale, (modelIndex < 0) ? VideoModelIndex : modelIndex), MaxInputSide, ComposeBudgetBytes);
		int item = tuple.w;
		int item2 = tuple.h;
		double num = EffectiveScale(item, item2, scale, MaxOutputSide);
		return (w: Math.Max(1, (int)Math.Round((double)item * num)), h: Math.Max(1, (int)Math.Round((double)item2 * num)));
	}

	/// <summary>
	/// 视频作业的目标尺寸:按“源尺寸 × 目标倍率”直接算,不用整帧内存预算预缩(那是图片页的约束)。
	/// 目标画布超过内存安全上限时返回明确错误,由调用方在拆帧前中止 —— 绝不静默缩水。
	/// </summary>
	public static VideoSizing PlanVideoTarget(int srcW, int srcH, double scale, int modelIndex = -1)
	{
		VideoSizing videoSizing = new VideoSizing
		{
			SrcW = srcW,
			SrcH = srcH,
			Scale = scale,
			ModelIndex = ((modelIndex < 0) ? VideoModelIndex : Math.Clamp(modelIndex, 0, ModelList.Length - 1))
		};
		if (srcW <= 0 || srcH <= 0)
		{
			videoSizing.Error = "读不到源视频分辨率,无法确定超分目标尺寸";
			return videoSizing;
		}
		if (Math.Max(srcW, srcH) > VideoMaxSourceSide)
		{
			videoSizing.Error = $"源视频长边 {Math.Max(srcW, srcH)}px 超过超分输入上限 {VideoMaxSourceSide}px:继续会先把源画面缩小再放大(等于静默降画质),已拒绝。请先把源降到 {VideoMaxSourceSide}px 以内,或关闭超分只做补帧。";
			return videoSizing;
		}
		int modelScale = ModelScaleFor(scale, videoSizing.ModelIndex);
		double num = Math.Clamp(scale, 1.0, (double)modelScale);
		videoSizing.ModelScale = modelScale;
		videoSizing.EffectiveScale = num;
		videoSizing.W = Math.Max(2, (int)Math.Round((double)srcW * num) / 2 * 2);
		videoSizing.H = Math.Max(2, (int)Math.Round((double)srcH * num) / 2 * 2);
		videoSizing.CanvasBytes = (long)videoSizing.W * (long)videoSizing.H * 4L;
		if (videoSizing.CanvasBytes > VideoMaxCanvasBytes)
		{
			videoSizing.Error = $"目标 {videoSizing.W}×{videoSizing.H}({num:0.##}x)需要 {(double)videoSizing.CanvasBytes / 1048576.0:0.#}MiB 的输出画布,超过本版内存安全上限 {(double)VideoMaxCanvasBytes / 1048576.0:0}MiB:已提前拒绝,不会静默缩成小尺寸。请用 1080p 以内(2x 出 4K)的源,或改用「只增强不放大」。";
		}
		return videoSizing;
	}

	/// <summary>是否还有正在推理/编码超分的使用者(图片放大页、另一作业)。用于判断能否安全释放常驻网络。</summary>
	public static bool AnyInFlight => Volatile.Read(ref _inFlight) > 0;

	/// <summary>
	/// 本次会话里是否出现过 GPU 探测判定失败（_gateDead 非空）。只作内存标志，ResetSession 会清零；
	/// 作业收尾据此放弃“保留网络复用”，确保硬件/驱动失败不会被带到下一个作业。
	/// </summary>
	public static bool HasGpuFailure => _gpuGateDead;

	private static int ModelScaleFor(double scale, int modelIndex)
	{
		UpscaleModel upscaleModel = ModelList[Math.Clamp((modelIndex < 0) ? AppSettings.UpscaleModel : modelIndex, 0, ModelList.Length - 1)];
		if (!(Math.Abs(scale - 2.0) < 1E-06) || upscaleModel.X2Param.Length <= 0)
		{
			return upscaleModel.NativeScale;
		}
		return 2;
	}

	/// <summary>
	/// 解码前的尺寸决策。maxInputSide 只限制“取多大源图”;maxComposeBytes 是旧图片页的
	/// 整帧内存预算,传 0 表示不做整帧预缩(视频分块路径用它,避免 4K/1440p 被静默缩小)。
	/// 这个三参重载保留旧口径(整帧预算 + 4096 输入上限),供图片页与旧回归脚本按原样调用。
	/// </summary>
	public static (int w, int h) DecodeSize(int srcW, int srcH, int modelScale)
	{
		return DecodeSize(srcW, srcH, modelScale, MaxInputSide, ComposeBudgetBytes);
	}

	public static (int w, int h) DecodeSize(int srcW, int srcH, int modelScale, int maxInputSide, long maxComposeBytes)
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
			double num2 = (double)modelScale * (double)modelScale * 4.0;
			val = Math.Min(val, Math.Sqrt((double)maxComposeBytes / (num2 * (double)num)));
		}
		return (w: Math.Max(1, (int)Math.Round((double)srcW * val)), h: Math.Max(1, (int)Math.Round((double)srcH * val)));
	}

	/// <summary>旧口径:图片页默认 4096 输出上限。视频作业传 0(不设上限),尺寸由 PlanVideoTarget 另判。</summary>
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

	private static (int w, int h) RunCore(string input, string output, double requested, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, bool jpeg, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int maxOutputSide = MaxOutputSide, long maxComposeBytes = ComposeBudgetBytes)
	{
		using SKBitmap sKBitmap = DecodeForProcessing(input, progress, runner.NativeScale, maxComposeBytes);
		double num = Math.Clamp(requested, 1.0, runner.NativeScale);
		double num2 = EffectiveScale(sKBitmap.Width, sKBitmap.Height, num, maxOutputSide);
		(int, int) result = OutSize(sKBitmap.Width, sKBitmap.Height, num2);
		if (num2 > 1.0)
		{
			AppDebug.LogD($"输出尺寸: {result.Item1}×{result.Item2} · 模型 {runner.NativeScale}x" + ((num2 < num - 1E-06) ? $" · 受输出上限 {(maxOutputSide > 0 ? maxOutputSide.ToString() : "无")}px 限制" : "") + ((num > (double)runner.NativeScale) ? " · 超出模型上限的部分是插值" : ""));
			progress?.Report((3, $"输出 {result.Item1}×{result.Item2}"));
		}
		using SKBitmap bmp = RunCoreInner(sKBitmap, num2, runner, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct);
		progress?.Report((99, "保存…"));
		SaveBmp(bmp, output, jpeg);
		return result;
	}

	/// <summary>
	/// 解码一帧待超分图。maxComposeBytes 是“整帧内存预算”;视频分块路径传 0 =
	/// 不按整帧预算预缩(分块内存只取决于块大小),避免 4K/1440p 先被抹掉细节再放大。
	/// </summary>
	private static SKBitmap DecodeForProcessing(string input, IProgress<(int pct, string msg)>? progress, int modelScale = 4, long maxComposeBytes = ComposeBudgetBytes)
	{
		bool downscaled;
		SKBitmap sKBitmap = FrameTools.DecodeScaled(input, MaxInputSide, out downscaled);
		int width = sKBitmap.Width;
		int height = sKBitmap.Height;
		var (num, num2) = DecodeSize(width, height, modelScale, MaxInputSide, maxComposeBytes);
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

	private static SKBitmap RunCoreInner(SKBitmap src, double scale, UpscaleRunner runner, int denoise, int clarity, int sharpen, int unsharp, int dehaze, int detail, int deblur, IProgress<(int pct, string msg)>? progress, CancellationToken ct)
	{
		int width = src.Width;
		int height = src.Height;
		(int w, int h) tuple = OutSize(width, height, scale);
		int item = tuple.w;
		int item2 = tuple.h;
		bool flag = HasTransparency(src);
		int tileInput = DeviceCapabilities.TileInput;
		// animevideov3 主干 18 层 3x3，另留 2px 给采样及 4px 给贴回邻域。
		// 其它模型保留 32px 单侧上下文。步长和裁剪共用同一个边界。
		int margin = runner.Model.Key == "animevideov3" ? 24 : 32;
		int num = tileInput - 2 * margin;
		int num2 = ((width <= tileInput) ? 1 : ((width - tileInput + num - 1) / num + 1));
		int num3 = ((height <= tileInput) ? 1 : ((height - tileInput + num - 1) / num + 1));
		int num4 = num2 * num3;
		if (num4 > 1)
		{
			AppDebug.LogD($"大图分块: {num2}×{num3}={num4} 块(块边长 {tileInput},手机内存保护)");
		}
		int nativeScale = runner.NativeScale;
		// P0-1: 目标倍率小于模型 native 倍率(2x < 4x)时,直接按目标尺寸建画布,
		// 每块按 目标/源 比例绘制到位;不再先分配 native 4x 整帧画布、末尾再整帧 Resize 回目标。
		// num5/num6 是“目标像素 / 源像素”;相邻块共用同一取整公式,边界严格对齐。
		double num5 = (double)item / (double)width;
		double num6 = (double)item2 / (double)height;
		long canvasBytes = checked((long)item * item2 * 4);
		if (canvasBytes >= (16L << 20))
			MemoryGuard.Require(canvasBytes * (flag ? 3 : 2) + (64L << 20), "超分");
		SKBitmap sKBitmap3 = new SKBitmap(new SKImageInfo(item, item2, SKColorType.Bgra8888, SKAlphaType.Opaque));
		using (SKCanvas sKCanvas = new SKCanvas(sKBitmap3))
		{
			sKCanvas.Clear(SKColors.Black);
			sKCanvas.Flush();
		}
		int num7 = 0;
		try
		{
			for (int i = 0; i < num3; i++)
			{
				for (int j = 0; j < num2; j++)
				{
					ct.ThrowIfCancellationRequested();
					int num8 = j * num;
					int num9 = i * num;
					int num10 = Math.Min(tileInput, width - num8);
					int num11 = Math.Min(tileInput, height - num9);
					using (SKBitmap sKBitmap4 = new SKBitmap())
					{
						// 共享只读源像素，沿实际行跨度读取，不再为每个块分配和绘制一份副本。
						if (!src.ExtractSubset(sKBitmap4, new SKRectI(num8, num9, num8 + num10, num9 + num11)))
							throw new InvalidOperationException("无法读取图片分块");
						// 单块(小图)保持旧的心跳文案与 50% 进度,多块才报“分块 n/m”。
						int num31 = ((num4 == 1) ? 50 : (5 + (int)(85.0 * (double)num7 / (double)num4)));
						string text = ((num4 == 1) ? "超分中" : $"分块 {Math.Min(num7 + 1, num4)}/{num4}");
						using SKBitmap sKBitmap5 = UpscaleTile(sKBitmap4, runner, num31, text, progress, ct);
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
						int num23 = Math.Max(0, num12 - num22);
						int num24 = Math.Max(0, num13 - num22);
						int num25 = Math.Min(num10, num14 + num22);
						int num26 = Math.Min(num11, num15 + num22);
						int num27 = (int)Math.Round((double)(num8 + num23) * num5);
						int num28 = (int)Math.Round((double)(num9 + num24) * num6);
						int num29 = (int)Math.Round((double)(num8 + num25) * num5);
						int num30 = (int)Math.Round((double)(num9 + num26) * num6);
						using (SKCanvas sKCanvas3 = new SKCanvas(sKBitmap3))
						{
							sKCanvas3.DrawBitmap(sKBitmap5, new SKRect(num23 * nativeScale, num24 * nativeScale, num25 * nativeScale, num26 * nativeScale), new SKRect(num27, num28, num29, num30), new SKPaint
							{
								FilterQuality = SKFilterQuality.High
							});
							sKCanvas3.Flush();
						}
					}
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
		SKBitmap bmp = sKBitmap3;
		// 目标画布就是 item×item2,这里只是兜底(理论上永远不触发);保留以防尺寸约定被后续改动破坏。
		if (bmp.Width != item || bmp.Height != item2)
		{
			bmp = ResizeTo(sKBitmap3, item, item2);
			sKBitmap3.Dispose();
		}
		return Enhance(bmp, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, progress, ct, flag ? src : null);
	}

	private static SKBitmap UpscaleTile(SKBitmap src, UpscaleRunner runner, int hbPct, string hbText, IProgress<(int pct, string msg)>? progress, CancellationToken ct)
	{
		int width = src.Width;
		int height = src.Height;
		int num = 3 * height * width;
		float[] array = _pixelsScratch;
		if (array == null || array.Length < num)
		{
			array = (_pixelsScratch = new float[num]);
		}
		FillPixelArray(src, array, width, height);
		JobPause.Wait(ct);
		Stopwatch.StartNew();
		using (new Timer(delegate
		{
			progress?.Report((hbPct, hbText));
		}, null, 2000, 2000))
		{
			int outW;
			int outH;
			int outC;
			float[] array2 = NcnnForSize(width, height, runner).Run(array, width, height, 3, out outW, out outH, out outC);
			if (outC != 3)
			{
				throw new InvalidOperationException($"ncnn 超分输出通道数异常: {outC}(应为 3)");
			}
			string text = GpuQualify.Inspect(array2);
			if (text != null)
			{
				if (runner.UseGpu)
				{
					RetireNets();
					AppDebug.Log("⚠ 超分:GPU 这一块输出是坏的,重建网重算(不退 CPU)");
					AppDebug.LogD($"超分坏块:{text} · 出在 {width}×{height} 这一块 · 已重建网重算");
					array2 = NcnnForSize(width, height, runner).Run(array, width, height, 3, out outW, out outH, out outC);
					if (outC != 3)
					{
						throw new InvalidOperationException($"ncnn 超分输出通道数异常: {outC}(应为 3)");
					}
					text = GpuQualify.Inspect(array2);
				}
				if (text != null)
				{
					throw new InvalidOperationException("超分输出不合格:" + text + "——重建网后仍然坏,拒绝把坏帧贴进成片");
				}
			}
			return BitmapFromPlanes(array2, outW, outH);
		}
	}

	private unsafe static void FillPixelArray(SKBitmap src, float[] tensor, int w, int h)
	{
		SKBitmap sKBitmap = src;
		bool flag;
		if ((src.ColorType == SKColorType.Bgra8888 || src.ColorType == SKColorType.Rgba8888) && src.AlphaType == SKAlphaType.Opaque)
		{
			PerfCounters.UpscaleCopySkipped();
			flag = src.ColorType == SKColorType.Rgba8888;
		}
		else
		{
			SKImageInfo sKImageInfo = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
			SKBitmap sKBitmap2 = _flatScratch;
			if (sKBitmap2 == null || sKBitmap2.Width != w || sKBitmap2.Height != h)
			{
				sKBitmap2?.Dispose();
				sKBitmap2 = (_flatScratch = new SKBitmap(sKImageInfo));
			}
			src.CopyTo(sKBitmap2, SKColorType.Bgra8888);
			sKBitmap = sKBitmap2;
			flag = false;
		}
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
		sKCanvas.DrawBitmap(src, new SKRect(0f, 0f, sKBitmap.Width, sKBitmap.Height), new SKPaint
		{
			FilterQuality = SKFilterQuality.High,
			IsAntialias = true
		});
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
