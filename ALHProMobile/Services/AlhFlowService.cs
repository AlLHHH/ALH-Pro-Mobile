using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class AlhFlowService
{
	private const string Lib = "alhift";

	// 48 MB → 64 MB:4K 4x 一对帧的 YUV420 输出约 3×12.4 MB ≈ 37 MB,原来 48 MB 在 8K/长倍率下会被截断;
	// 64 MB 仍远小于可用堆,照旧整块复用 _outBuf,不会每对都重新分配。
	private const int OutCapBytes = 67108864;

	private static byte[]? _outBuf;

	// 左右两帧的 YUV420 输入缓冲。每对帧约 2×3MB(1080p),以前每对都新分配;
	// 原生调用是同步的,返回后缓冲不再被内核持有,可以安全复用。超过 8MB 的不缓存,防 4K 常驻。
	private static byte[]? _yuvA;

	private static byte[]? _yuvB;

	private const int YuvScratchMax = 8388608;

	private static readonly object Lifecycle = new();
	private static bool _busy, _endPending;

	/// <summary>本趟作业实际生效的档位(0=Lite 1=标准 2=Pro)。Pro 单对失败自动降挡后会变小。</summary>
	private static int _activeTier = 1;

	/// <summary>本趟已经降挡的次数,只用于日志计数(每趟最多降两级,不会刷屏)。</summary>
	private static int _tierDowngrades;

	/// <summary>BeginRun 原生初始化失败是否已经提示过(每进程只提示一次,避免每个作业都刷一遍)。</summary>
	private static int _beginRunWarned;

	// ── v2 ctx 接口(可控去重)──────────────────────────────────────────────
	// 两种入口统一由 VideoService 判断转场和去重，内核只插帧。
	private const int AlhV2AbiVersion = 2;

	private const int AlhV2ConfigSize = 60;

	private const int AlhV2FlagDedupOff = 1 << 1;

	private const int ManagedDecisions = AlhV2FlagDedupOff | (1 << 3); // ALH_F_SCENE_OFF

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_set_flags")]
	private static extern void SetFlagsNative(int flags);

	private static IntPtr _v2Ctx;

	private static int _v2W;

	private static int _v2H;

	private static int _v2Tier = -1;

	private static int _v2Threads;

	private static int _v2NeedsReset = 1;

	private static int _v2Unavailable;
	private const int RetryV2NextRun = 2;

	// v1 distributes samples uniformly and ignores the requested exposure.
	internal static bool SupportsExposureTimes => Volatile.Read(ref _v2Unavailable) == 0;

	private static int _v2Warned;

	[StructLayout(LayoutKind.Sequential)]
	private struct AlhConfigV2
	{
		public int abi_version;

		public int struct_size;

		public int tier;

		public int width;

		public int height;

		public int threads;

		public int flags;

		public float scene_cut_thr;

		public float dedup_thr;

		public int reserved0;

		public int reserved1;

		public int reserved2;

		public int reserved3;

		public int reserved4;

		public int reserved5;
	}

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_create")]
	private static extern IntPtr AlhCreateNative(ref AlhConfigV2 cfg);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_reconfigure")]
	private static extern int AlhReconfigureNative(IntPtr ctx, ref AlhConfigV2 cfg);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_reset_sequence")]
	private static extern void AlhResetSequenceNative(IntPtr ctx);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_destroy")]
	private static extern void AlhDestroyNative(IntPtr ctx);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_interp_planes")]
	private static extern int AlhInterpPlanesNative(IntPtr ctx, IntPtr y0, IntPtr u0, IntPtr v0, IntPtr y1, IntPtr u1, IntPtr v1, int nOut, IntPtr times, IntPtr outBuf, UIntPtr outCap);

	// Optional v2 extension. Older engines continue to return all three planes.
	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_interp_motion_luma")]
	private static extern int AlhInterpMotionLumaNative(IntPtr ctx, IntPtr y0, IntPtr u0, IntPtr v0, IntPtr y1, IntPtr u1, IntPtr v1, int nOut, IntPtr times, IntPtr outBuf, UIntPtr outCap);
	private static bool _missingMotionLuma, _loggedMotionLuma;

	public static int Threads
	{
		get
		{
			try
			{
				// 只按大核给预算:大小核全塞满会让小核拖后腿并触发降频,ALH 纯 CPU 内核反而更慢。
				return Math.Clamp(DeviceCapabilities.AlhThreads, 1, 8);
			}
			catch
			{
				return Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
			}
		}
	}

	/// <summary>本趟作业实际生效的 ALH 档位(0=Lite 1=标准 2=Pro);自动降挡后可用来给日志/UI 核对。</summary>
	public static int ActiveTier => Math.Clamp(_activeTier, 0, 2);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_interp_pair")]
	private static extern int InterpPairNative([In] byte[] f0, [In] byte[] f1, int w, int h, int nframes, [In][Out] byte[] outBuf, int outCap);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_set_tier")]
	private static extern void SetTierNative(int tier);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_set_threads")]
	private static extern void SetThreadsNative(int n);

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_reset")]
	private static extern void ResetNative();

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_build_tag")]
	private static extern nint BuildTagNative();

	[DllImport("alhift", CallingConvention = CallingConvention.Cdecl, EntryPoint = "alh_tier_fingerprint")]
	private static extern uint TierFingerprintNative(int tier);

	public static string BuildTag()
	{
		try
		{
			return Marshal.PtrToStringAnsi(BuildTagNative()) ?? "alhift";
		}
		catch
		{
			return "alhift?";
		}
	}

	/// <summary>把外部传入的档位收进 0..2;无效值按 Lite 处理(与原生层 clamp 一致)。</summary>
	public static int ClampTier(int tier)
	{
		return Math.Clamp(tier, 0, 2);
	}

	/// <summary>档位名称(UI/日志共用一份文案):速度定位写进名字,避免三处各写一套。</summary>
	public static string TierName(int tier)
	{
		return ClampTier(tier) switch
		{
			0 => "Lite · 最快",
			2 => "Pro · 高质量（较慢）",
			_ => "标准 · 均衡",
		};
	}

	/// <summary>档位代价说明(UI 档位下方小字):讲清代价与适用场景,而不是只给三个英文词。</summary>
	public static string TierHint(int tier)
	{
		return ClampTier(tier) switch
		{
			0 => "四分之一分辨率双向光流，适合长片与快速预览",
			2 => "加强遮挡修补和色彩引导，适合复杂运动。耗时较长，需预留内存",
			_ => "半分辨率双向光流，细化运动边缘，兼顾速度与画质，日常均衡之选",
		};
	}

	public static void BeginRun()
	{
		BeginRun(AppSettings.AlhTier);
	}

	/// <summary>
	/// 每趟作业开始时应用线程数/档位并清掉上一趟的自适应状态(笔状态、去重阈值、噪声估计)。
	/// 这里做一层轻量保护:原生库缺失或符号不匹配时只记一次日志,不把异常刷满;
	/// 真正的逐对兜底(源帧补齐 / 回退 RIFE)由上层 VideoService 负责。
	/// </summary>
	public static void BeginRun(int tier)
	{
		Enter();
		try { BeginRunCore(tier); }
		finally { Leave(); }
	}

	private static void BeginRunCore(int tier)
	{
		_loggedMotionLuma = false;
		// A temporary allocation/reset failure must not disable high-quality
		// blur for every subsequent video. Missing symbols stay latched.
		Interlocked.CompareExchange(ref _v2Unavailable, 0, RetryV2NextRun);
		int num = ClampTier(tier);
		_activeTier = num;
		_tierDowngrades = 0;
		// v2 ctx 下个作业第一对重新下发配置并重置时域/噪声标定;v1 路径仍走原来的 set/reset。
		Volatile.Write(ref _v2NeedsReset, 1);
		try
		{
			SetFlagsNative(ManagedDecisions);
			SetThreadsNative(Threads);
			SetTierNative(num);
			ResetNative();
			AppDebug.Log($"ALH Frame {BuildTag()} · {TierName(num)} · 线程 {Threads} · 转场和去重由应用控制");
			AppDebug.LogD($"ALH 档位 {num} 指纹 {TierFingerprintNative(num):X8}");
		}
		catch (Exception ex)
		{
			if (Interlocked.Exchange(ref _beginRunWarned, 1) == 0)
			{
				AppDebug.Log($"⚠ ALH Frame 初始化失败(档位 {TierName(num)}): {ex.GetType().Name}: {FirstLine(ex.Message)},回退至原帧或 RIFE");
			}
		}
	}

	// The app skips native inference on cuts, holds and identical frames.
	// A matching endpoint alone cannot prove continuity after a skipped span.
	// Defer the reset until the next pair so long holds pay for it only once.
	internal static void BreakSequence() => Volatile.Write(ref _v2NeedsReset, 1);

	public static string ConfigSummary()
	{
		int tier = ClampTier(AppSettings.AlhTier);
		return $"算法 ALH Frame · 档位 {TierName(tier)} · 三档 Lite 最快/标准 均衡/Pro 稠密光流·最慢 · 线程 {Threads} · {BuildTag()}";
	}

	/// <summary>
	/// 当前分辨率下原生一次调用最多能吐多少张中间帧(受 64 MiB 复用输出缓冲限制)。
	/// I420 一帧 = w*h*3/2 字节:1080p 约 3.0 MB → 最多 21 张;1440p 约 5.3 MB → 12 张;
	/// 4K 3840×2160 约 11.9 MB → 只有 5 张。上层(视频作业)据此把超限的“长跨对”改走 RIFE,
	/// 而不是让原生返回 -4(ALH_ERR_CAP) 去失败一次。
	/// </summary>
	public static int MaxPairFrames(int width, int height)
	{
		if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || ((width | height) & 1) != 0) return 0;
		long pixels = (long)width * height;
		if (pixels > OutCapBytes * 2L / 3) return 0;
		return (int)Math.Min(OutCapBytes / (pixels * 3 / 2), 4096L);
	}

	/// <summary>这一对该不该交给 ALH:中间帧数(倍率-1)不能超过本分辨率的缓冲容量。nk&lt;=1 表示不插帧。</summary>
	public static bool CanInterpPair(int width, int height, int nk)
	{
		if (nk <= 1)
		{
			return true;
		}
		return (long)(nk - 1) <= (long)MaxPairFrames(width, height);
	}

	public static List<string> InterpPair(SKBitmap left, SKBitmap right, int nk, Func<int, string> pathFor, Action<int>? onFrame = null, Action<int, SKBitmap>? onBitmap = null, Func<int, byte[], int, bool>? onPlanar = null, byte[]? rawA = null, byte[]? rawB = null, int rawW = 0, int rawH = 0, float[]? phases = null, bool motionLumaOnly = false)
	{
		NativeProbe.RequireAlh();
		if (nk <= 1)
		{
			return new List<string>();
		}
		int width = left?.Width ?? rawW;
		int height = left?.Height ?? rawH;
		if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
		{
			throw new InvalidOperationException($"光流补帧:源帧尺寸非法({width}×{height})");
		}
		if ((rawA == null) != (rawB == null) || (rawA == null && (left == null || right == null)))
			throw new InvalidOperationException("光流补帧需要一对完整的位图或 YUV 平面");
		if (rawA == null && (right.Width != width || right.Height != height))
		{
			throw new InvalidOperationException($"光流补帧:两端尺寸不一致({width}×{height} 与 {right.Width}×{right.Height})");
		}
		if ((width & 1) != 0 || (height & 1) != 0)
		{
			throw new InvalidOperationException($"光流补帧:YUV420 要求宽高为偶数({width}×{height})");
		}
		int num = checked(width * height * 3 / 2);
		if (rawA != null && (rawA.Length < num || rawB == null || rawB.Length < num || onPlanar == null))
			throw new InvalidOperationException("光流输入平面不完整");
		if (motionLumaOnly && (rawA == null || onPlanar == null || phases == null || onBitmap != null))
			throw new ArgumentException("仅轨迹采样可请求中间帧亮度");
		int num2 = nk - 1;
		if (phases != null && phases.Length < num2)
			throw new ArgumentException("补帧相位数量不足", nameof(phases));
		int num3 = Math.Min(num2, MaxPairFrames(width, height));
		if (num2 > num3)
		{
			// 输出缓冲按 64 MiB 额度算,本分辨率下最多 num3 帧。原生 v1 遇到 nframes-1 > out_cap 只会
			// 按 out_cap 截断(静默少出帧);这里提前明确拒绝,让上层改用 RIFE / 源帧补齐,绝不少帧也不越界。
			throw new InvalidOperationException($"光流补帧:这一对需要 {num2} 张中间帧,{width}×{height} 下 64 MiB 输出缓冲最多 {num3} 张(每帧 {num} 字节);已明确拒绝,请改用 RIFE 或降低补帧倍率");
		}
		if (phases != null)
		{
			for (int i = 0; i < num2; i++)
				if (!(phases[i] >= 0f && phases[i] <= 1f))
					throw new ArgumentException("补帧相位超出有效范围", nameof(phases));
		}
		Enter();
		try
		{
			List<string> list = new(num2);
			byte[] f = rawA ?? MediaFrameIO.SkiaToPlanar420(left, _yuvA);
			if (rawA == null) _yuvA = ((f.Length <= YuvScratchMax) ? f : null);
			byte[] f2 = rawB ?? MediaFrameIO.SkiaToPlanar420(right, _yuvB);
			if (rawB == null) _yuvB = ((f2.Length <= YuvScratchMax) ? f2 : null);
			int required = checked(num * num3);
			if (MemoryGuard.TrimRequested && _outBuf != null && _outBuf.Length > 2L * required)
				_outBuf = null;
			byte[] array = _outBuf != null && _outBuf.Length >= required ? _outBuf : (_outBuf = new byte[required]);
			// ⚠ 原生 v1 契约(以 ALHProMobile/Native/alhift/alh_api.h 为准):
			//   alh_interp_pair(..., int nframes, uint8_t* out, int out_cap) 里的 out_cap 是
			//   **输出缓冲能容纳的帧数**,不是字节数(旧内核 if (g_outCount >= g_outCap) return 按帧截断);
			//   只有 v2 alh_interp_planes 的 out_cap 才是字节数。原生内部会做 n = min(nframes-1, out_cap)
			//   再换算成 fsz*n 字节交给 v2 内核,所以这里必须传帧数 num3(≤ num2,由 64 MiB 缓冲额度算出),
			//   原生写出的字节数恰好 ≤ num*num3 == 本地缓冲长度,缓冲区上限保护始终有效。
			//   (传字节数的旧写法会被新库当成"巨大帧数",反而绕过原生截断保护 —— 千万别改回去。)
			int num4 = JobMetrics.Infer("ALH CPU", width, height, () => InterpPairTiered(f, f2, width, height, nk, array, num3, phases, motionLumaOnly));
			if (num4 < 0)
			{
				// 错误码口径见 native/alh_api.h: -1 参数 / -2 ABI / -3 OOM / -4 容量 / -5 内部 / -6 尺寸。
				string value = num4 switch
				{
					-1 => "参数非法(空指针或倍率<2)",
					-2 => "原生库 ABI 不匹配(头文件与 .so 版本不一致)",
					-3 => "原生层内存不足",
					-4 => $"输出缓冲不足(这一对要 {num2} 张,64 MiB 缓冲只够 {num3} 张)",
					-5 => "内核内部失败",
					-6 => "尺寸不合法",
					_ => $"内核返回未知错误码 {num4}",
				};
				throw new InvalidOperationException($"光流补帧失败:{value},源 {width}×{height},倍率 {nk},档位 {TierName(_activeTier)}");
			}
			if (num4 > num3)
			{
				// 防御:原生若声称写了超过缓冲容量的帧数,按容量截断,后面按源帧补齐(绝不读越界)。
				AppDebug.Log($"⚠ ALH Frame 声称输出 {num4} 帧,超过本分辨率缓冲容量 {num3} 帧,按容量截断");
				num4 = num3;
			}
			if (num4 < num2)
			{
				AppDebug.Log($"光流补帧只出了 {num4}/{num2} 帧({width}×{height},档位 {TierName(_activeTier)}),余下按源帧补齐");
			}
			int lumaSize = width * height;
			for (int i = 0; i < num4; i++)
			{
				float phase = phases == null ? (float)(i + 1) / nk : phases[i];
				if (!InterpolationPolicy.ValidLuma(array.AsSpan(i * num, lumaSize),
					f.AsSpan(0, lumaSize), f2.AsSpan(0, lumaSize), phase))
				{
					AppDebug.Log($"⚠ ALH Frame 第 {i + 1}/{num4} 张亮度异常，按原时间戳补齐");
				}
				else if (onPlanar?.Invoke(i + 1, array, i * num) == true)
				{
					onFrame?.Invoke(i + 1);
				}
				else if (motionLumaOnly)
					throw new InvalidOperationException("轨迹亮度帧不能作为彩色补帧输出");
				else if (onBitmap != null)
				{
					SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
					try { MediaFrameIO.PlanarToBgra(array, i * num, sKBitmap, width, height); }
					catch { sKBitmap.Dispose(); throw; }
					onBitmap(i + 1, sKBitmap);
					onFrame?.Invoke(i + 1);
				}
				else
				{
					string text2 = pathFor(i + 1);
					using (SKBitmap bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque)))
					{
						MediaFrameIO.PlanarToBgra(array, i * num, bmp, width, height);
						MediaFrameIO.SaveFrame(bmp, text2);
					}
					list.Add(text2);
					onFrame?.Invoke(i + 1);
				}
			}
			return list;
		}
		finally { Leave(); }
	}

	/// <summary>
	/// 调用原生内核,并在 Pro(2) 单对失败时自动降挡重试:Pro → 标准(1) → Lite(0)。
	/// 优先走 v2 ctx + flags=ALH_F_DEDUP_OFF(关掉内核内置判重,补帧不再二次去重);
	/// v2 接口不可用(旧库/ABI 不匹配)时一次性告警并回退下面的 v1 路径。
	/// 「失败」包括内核返回负 rc 与调用异常;原生库/符号本身不可用(DllNotFound 等)时降挡没有意义,
	/// 直接把异常抛给上层做一次性回退。降挡是整趟生效的(后续帧不再重试已知会失败的档位)。
	/// maxFrames 是 v1 alh_interp_pair 的 out_cap(= 最多输出帧数,不是字节数),由调用方按 64 MiB 缓冲额度算好。
	/// </summary>
	private static int InterpPairTiered(byte[] f0, byte[] f1, int w, int h, int nk, byte[] outBuf, int maxFrames, float[]? phases, bool motionLumaOnly)
	{
		if (Volatile.Read(ref _v2Unavailable) == 0)
		{
			int v2rc = InterpPairTieredV2(f0, f1, w, h, nk, outBuf, maxFrames, phases, motionLumaOnly, out bool fallbackToV1);
			if (!fallbackToV1)
			{
				return v2rc;
			}
		}
		if (phases != null)
			throw new InvalidOperationException(Volatile.Read(ref _v2Unavailable) == RetryV2NextRun
				? "ALH 曝光采样初始化失败，请重试或改用快速算法"
				: "当前 ALH 内核不支持曝光时间采样，请使用快速算法");
		int num = ClampTier(_activeTier);
		while (true)
		{
			try
			{
				if (Volatile.Read(ref _v2NeedsReset) != 0)
				{
					ResetNative();
					Volatile.Write(ref _v2NeedsReset, 0);
				}
				int num2 = InterpPairNative(f0, f1, w, h, nk, outBuf, maxFrames);
				if (num2 >= 0)
				{
					return num2;
				}
				if (num <= 0)
				{
					// 已是最低档,负 rc 原样交给上层映射成中文原因并用源帧补齐。
					return num2;
				}
				ReportDowngrade(num, w, h, $"内核返回 {num2}");
			}
			catch (Exception ex)
			{
				// 取消必须原样上抛:降档重试绝不能把 OperationCanceledException 吞掉(否则用户点了取消还在跑)。
				if (ex is OperationCanceledException)
				{
					throw;
				}
				if (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
				{
					throw;
				}
				if (num <= 0)
				{
					throw;
				}
				ReportDowngrade(num, w, h, ex.GetType().Name + ": " + FirstLine(ex.Message));
			}
			num--;
			_activeTier = num;
			try
			{
				SetTierNative(num);
				ResetNative();
			}
			catch
			{
			}
		}
	}

	private static int InterpPairTieredV2(byte[] f0, byte[] f1, int w, int h, int nk, byte[] outBuf, int maxFrames, float[]? phases, bool motionLumaOnly, out bool fallbackToV1)
	{
		fallbackToV1 = false;
		while (true)
		{
			int num = ClampTier(_activeTier);
			if (!EnsureV2Context(w, h, out int cfgRc))
			{
				fallbackToV1 = true;
				return 0;
			}
			if (cfgRc < 0)
			{
				if (num <= 0)
				{
					return cfgRc;
				}
				ReportDowngrade(num, w, h, $"原生 v2 reconfigure 返回 {cfgRc}");
			}
			else
			{
				try
				{
					long frameBytes = (long)w * (long)h * 3L / 2L;
					long outCap = (long)Math.Max(1, maxFrames) * frameBytes;
					int rc = InterpPlanesV2(_v2Ctx, f0, f1, w, h, nk - 1, outBuf, outCap, phases, motionLumaOnly);
					if (rc >= 0)
					{
						return rc;
					}
					if (num <= 0)
					{
						return rc;
					}
					ReportDowngrade(num, w, h, $"内核 v2 返回 {rc}");
				}
				catch (Exception ex)
				{
					if (ex is OperationCanceledException)
					{
						throw;
					}
					if (ex is DllNotFoundException)
					{
						// 整个原生库都不在:与 v1 一样原样上抛,由上层一次性回退 RIFE。
						throw;
					}
					if (ex is EntryPointNotFoundException || ex is BadImageFormatException)
					{
						DisableV2(ex.GetType().Name + ": " + FirstLine(ex.Message));
						fallbackToV1 = true;
						return 0;
					}
					if (num <= 0)
					{
						throw;
					}
					ReportDowngrade(num, w, h, ex.GetType().Name + ": " + FirstLine(ex.Message));
				}
			}
			num--;
			_activeTier = num;
			Volatile.Write(ref _v2NeedsReset, 1);
		}
	}

	/// <summary>
	/// 建立/更新 v2 ctx;flags 始终带 ALH_F_DEDUP_OFF。返回 false 表示 v2 接口不可用(已一次性告警),
	/// 调用方应回退 v1;cfgRc&lt;0 表示 reconfigure 返回了原生错误码。
	/// </summary>
	private static bool EnsureV2Context(int w, int h, out int cfgRc)
	{
		cfgRc = 0;
		if (Volatile.Read(ref _v2Unavailable) != 0)
		{
			return false;
		}
		int tier = ClampTier(_activeTier);
		int threads = Threads;
		bool needReset = Volatile.Read(ref _v2NeedsReset) != 0;
		if (_v2Ctx == IntPtr.Zero || _v2W != w || _v2H != h || _v2Tier != tier || _v2Threads != threads)
		{
			AlhConfigV2 cfg = MakeV2Config(tier, w, h, threads);
			try
			{
				if (_v2Ctx == IntPtr.Zero)
				{
					IntPtr created = AlhCreateNative(ref cfg);
					if (created == IntPtr.Zero)
					{
						SkipV2ForRun("alh_create 返回空");
						return false;
					}
					_v2Ctx = created;
					needReset = true;
				}
				else
				{
					int rc = AlhReconfigureNative(_v2Ctx, ref cfg);
					if (rc < 0)
					{
						ReleaseContext();
						cfgRc = rc;
						return true;
					}
				}
			}
			catch (DllNotFoundException)
			{
				throw;
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				HandleContextFailure(ex);
				return false;
			}
			_v2W = w;
			_v2H = h;
			_v2Tier = tier;
			_v2Threads = threads;
			AppDebug.LogD($"ALH ABI {cfg.abi_version} 配置成功，档位 {tier}，flags=0x{cfg.flags:X2} (ALH_F_DEDUP_OFF | ALH_F_SCENE_OFF)");
			needReset = true;
		}
		if (needReset)
		{
			try
			{
				AlhResetSequenceNative(_v2Ctx);
			}
			catch (DllNotFoundException)
			{
				throw;
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				HandleContextFailure(ex);
				return false;
			}
			Volatile.Write(ref _v2NeedsReset, 0);
		}
		return true;
	}

	private static AlhConfigV2 MakeV2Config(int tier, int w, int h, int threads)
	{
		return new AlhConfigV2
		{
			abi_version = AlhV2AbiVersion,
			struct_size = AlhV2ConfigSize,
			tier = tier,
			width = w,
			height = h,
			threads = threads,
			flags = ManagedDecisions,
			scene_cut_thr = 0f,
			dedup_thr = 0f
		};
	}

	private static int InterpPlanesV2(IntPtr ctx, byte[] f0, byte[] f1, int w, int h, int nOut, byte[] outBuf, long outCap, float[]? phases, bool motionLumaOnly)
	{
		long ysz = (long)w * (long)h;
		long csz = (long)(w / 2) * (long)(h / 2);
		GCHandle pin0 = default(GCHandle);
		GCHandle pin1 = default(GCHandle);
		GCHandle pinOut = default(GCHandle);
		GCHandle pinPhases = default;
		try
		{
			pin0 = GCHandle.Alloc(f0, GCHandleType.Pinned);
			pin1 = GCHandle.Alloc(f1, GCHandleType.Pinned);
			pinOut = GCHandle.Alloc(outBuf, GCHandleType.Pinned);
			if (phases != null) pinPhases = GCHandle.Alloc(phases, GCHandleType.Pinned);
			IntPtr p0 = pin0.AddrOfPinnedObject();
			IntPtr p1 = pin1.AddrOfPinnedObject();
			IntPtr po = pinOut.AddrOfPinnedObject();
			IntPtr u0 = IntPtr.Add(p0, (int)ysz), v0 = IntPtr.Add(p0, (int)(ysz + csz));
			IntPtr u1 = IntPtr.Add(p1, (int)ysz), v1 = IntPtr.Add(p1, (int)(ysz + csz));
			IntPtr times = pinPhases.IsAllocated ? pinPhases.AddrOfPinnedObject() : IntPtr.Zero;
			if (motionLumaOnly && !_missingMotionLuma)
			{
				try
				{
					int written = AlhInterpMotionLumaNative(ctx, p0, u0, v0, p1, u1, v1, nOut, times, po, (UIntPtr)outCap);
					if (written == nOut && !_loggedMotionLuma)
					{
						_loggedMotionLuma = true;
						AppDebug.Log("运动模糊 · 已启用中间帧亮度采样，成片色度取自原片");
					}
					return written;
				}
				catch (EntryPointNotFoundException)
				{
					_missingMotionLuma = true;
					AppDebug.Log("运动模糊 · 当前内核使用完整 I420 中间帧");
				}
			}
			return AlhInterpPlanesNative(ctx, p0, u0, v0, p1, u1, v1, nOut, times, po, (UIntPtr)outCap);
		}
		finally
		{
			if (pinPhases.IsAllocated) pinPhases.Free();
			if (pinOut.IsAllocated)
			{
				pinOut.Free();
			}
			if (pin1.IsAllocated)
			{
				pin1.Free();
			}
			if (pin0.IsAllocated)
			{
				pin0.Free();
			}
		}
	}

	private static void Enter()
	{
		lock (Lifecycle)
		{
			if (_busy) throw new InvalidOperationException("光流补帧被重入:同一时刻只允许一条补帧流水线");
			_busy = true;
		}
	}

	// Callbacks consume the shared frame and luma planes synchronously. Keep
	// ownership through the final callback, without holding a monitor across it.
	private static void Leave()
	{
		lock (Lifecycle)
		{
			_busy = false;
			if (_endPending) ReleaseRun();
		}
	}

	public static void EndRun()
	{
		lock (Lifecycle)
		{
			if (_busy) _endPending = true;
			else ReleaseRun();
		}
	}

	private static void ReleaseRun()
	{
		_endPending = false;
		ReleaseContext();
		_outBuf = _yuvA = _yuvB = null;
	}

	private static void ReleaseContext()
	{
		IntPtr ctx = _v2Ctx;
		_v2Ctx = IntPtr.Zero;
		_v2W = 0;
		_v2H = 0;
		_v2Tier = -1;
		_v2Threads = 0;
		if (ctx != IntPtr.Zero)
		{
			try
			{
				AlhDestroyNative(ctx);
			}
			catch
			{
			}
		}
	}

	private static void HandleContextFailure(Exception ex)
	{
		string why = ex.GetType().Name + ": " + FirstLine(ex.Message);
		if (ex is EntryPointNotFoundException or BadImageFormatException) DisableV2(why);
		else SkipV2ForRun(why);
	}

	private static void SkipV2ForRun(string why)
	{
		Interlocked.CompareExchange(ref _v2Unavailable, RetryV2NextRun, 0);
		ReleaseContext();
		AppDebug.Log($"⚠ ALH Frame 本次无法初始化 v2（{why}），下个作业重试");
	}

	private static void DisableV2(string why)
	{
		Interlocked.Exchange(ref _v2Unavailable, 1);
		ReleaseContext();
		if (Interlocked.Exchange(ref _v2Warned, 1) == 0)
		{
			AppDebug.Log($"⚠ ALH Frame 原生 v2 接口不可用({why})，普通补帧回退 v1，高质量运动模糊需要 v2");
		}
	}

	private static void ReportDowngrade(int tier, int w, int h, string why)
	{
		int num = Interlocked.Increment(ref _tierDowngrades);
		AppDebug.Log($"⚠ ALH Frame {TierName(tier)} 帧对处理失败（{why}），切换至 {TierName(tier - 1)} 重试（{w}×{h}，累计降档 {num} 次）");
	}

	private static string FirstLine(string? s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		int num = s!.IndexOf('\n');
		return ((num < 0) ? s : s.Substring(0, num)).Trim();
	}

}
