using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Android.OS;

namespace ALHProMobile.Services;

public static class DeviceCapabilities
{
	private static int? _ncnnThreads;

	private static DeviceTier? _tier;

	public static int TileInput => Tier.TileInput;

	public static int IntraThreads => Tier.IntraThreads;

	public static int RifeThreads
	{
		get
		{
			if (Tier.BigCores < 2)
			{
				return IntraThreads;
			}
			return Math.Clamp(Tier.BigCores, 2, 8);
		}
	}

	public static int NcnnThreads
	{
		get
		{
			int? ncnnThreads = _ncnnThreads;
			if (ncnnThreads.HasValue)
			{
				return ncnnThreads.GetValueOrDefault();
			}
			int num = NcnnCpu.PhysicalBigCores();
			DeviceTier tier = Tier;
			int fallback = tier.BigCores >= 3
				? Math.Min(tier.BigCores, 4)
				: (tier.BigCores == 0 && tier.CpuCores >= 6 ? 4 : tier.IntraThreads);
			_ncnnThreads = Math.Clamp(Math.Max(num, fallback), 1, 8);
			return _ncnnThreads.Value;
		}
	}

	/// <summary>
	/// ALH Frame 光流内核的线程预算:只按大核给(大小核全塞满会让小核拖慢并触发降频),
	/// 未分出大核(全核同频或全高性能核)时按总核数预算(已预留 1~2 核),统一钳在 1..8。AlhFlowService.Threads 直接用它。
	/// </summary>
	public static int AlhThreads
	{
		get
		{
			int bigCores = Tier.BigCores;
			if (bigCores >= 2)
			{
				// 留一个大核给 UI/编码器,避免整机满载被系统降频。
				return Math.Clamp((bigCores >= 3) ? (bigCores - 1) : bigCores, 1, 8);
			}
			return Math.Clamp(IntraThreads, 1, 8);
		}
	}

	/// <summary>
	/// 本机是否适合跑 ALH Pro(双向稠密光流,内存峰值高)。
	/// RAM ≥ 6000MB,且在大核拓扑可用时要求大核 ≥ 4;拿不到大核信息时只按 RAM 判定。
	/// 供 UI 在选 Pro 前弹一次确认提示用。
	/// </summary>
	public static bool CanRunAlhPro
	{
		get
		{
			DeviceTier tier = Tier;
			return tier.RamMB >= 6000 && (tier.BigCores < 2 || tier.BigCores >= 4);
		}
	}

	public static DeviceTier Tier => _tier ?? (_tier = Detect());

	public static string RifeThreadsNote
	{
		get
		{
			if (Tier.BigCores < 2)
			{
				return "未分出大核,按总核数估";
			}
			return "大核数";
		}
	}

	private static DeviceTier Detect()
	{
		long totalRamMB = GetTotalRamMB();
		int num = System.Environment.ProcessorCount;
		if (num <= 0)
		{
			num = 4;
		}
		int num2 = CountBigCores(num);
		int tileInput = ((totalRamMB < 3000) ? 512 : ((totalRamMB < 6000) ? 640 : 768));
		int intraThreads = ((num2 >= 2) ? Math.Clamp(num2 - 1, 2, 8) : ((num >= 8) ? Math.Max(4, num - 2) : ((num >= 6) ? (num - 1) : Math.Max(2, num - 1))));
		return new DeviceTier((totalRamMB >= 6000) ? "高端" : ((totalRamMB >= 3000) ? "中端" : "低端"), totalRamMB, num, num2, tileInput, intraThreads);
	}

	internal static int CountPerformanceCores(IReadOnlyList<long> maxFreqs)
	{
		// Keep legacy threshold checks in-file while delegating topology policy to MaliTilePolicy.
		string soc = SocName();
		string hw = Build.Hardware ?? "";
		int count = MaliTilePolicy.CountPerformanceCores(maxFreqs, soc, hw);
		if (count == 0 && maxFreqs != null && maxFreqs.Count >= 2)
		{
			long max = 0;
			long min = long.MaxValue;
			for (int i = 0; i < maxFreqs.Count; i++)
			{
				long f = maxFreqs[i];
				if (f <= 0) continue;
				if (f > max) max = f;
				if (f < min) min = f;
			}
			if (min >= 2_600_000)
			{
				return 0;
			}
			if (min < max * 0.72)
			{
				int big = 0;
				for (int i = 0; i < maxFreqs.Count; i++)
				{
					long f = maxFreqs[i];
					if (f >= max * 0.72 && f > min * 1.12) big++;
				}
				return big > 0 && big < maxFreqs.Count ? 0 : 0;
			}
		}
		return count;
	}

	private static int CountBigCores(int totalCores)
	{
		try
		{
			List<long> list = new List<long>();
			for (int i = 0; i < Math.Max(totalCores, 8); i++)
			{
				string path = $"/sys/devices/system/cpu/cpu{i}/cpufreq/cpuinfo_max_freq";
				if (File.Exists(path) && long.TryParse(File.ReadAllText(path).Trim(), out var result) && result > 0)
				{
					list.Add(result);
				}
			}
			return CountPerformanceCores(list);
		}
		catch
		{
			return 0;
		}
	}

	public static string CoresText(DeviceTier t)
	{
		if (t.BigCores > 0)
		{
			return $"核 {t.CpuCores}(大核 {t.BigCores})";
		}
		if (MaliTilePolicy.IsAllBigCoreSoc(SocName(), Build.Hardware ?? ""))
		{
			return $"核 {t.CpuCores}(全大核)";
		}
		return $"核 {t.CpuCores}(全核同频,未分出大核)";
	}

	private static readonly Lazy<AdrenoClass> AdrenoDevice = new(() =>
	{
		try { return AdrenoTilePolicy.Identify(SocName(), Build.Hardware ?? ""); }
		catch { return AdrenoClass.Other; }
	});

	internal static AdrenoClass Adreno => AdrenoDevice.Value;

	private static readonly Lazy<MaliClass> MaliDevice = new(() =>
	{
		try { return MaliTilePolicy.Identify(SocName(), Build.Hardware ?? ""); }
		catch { return MaliClass.Other; }
	});

	internal static MaliClass Mali => MaliDevice.Value;

	private static string SocName()
	{
		try
		{
			string text = "";
			string text2 = "";
			if (OperatingSystem.IsAndroidVersionAtLeast(31))
			{
				try
				{
					text = Build.SocManufacturer ?? "";
				}
				catch
				{
				}
				try
				{
					text2 = Build.SocModel ?? "";
				}
				catch
				{
				}
			}
			string text3 = (text + " " + text2).Trim();
			if (text3.Length > 0)
			{
				return text3;
			}
			return (Build.Hardware + " / " + Build.Board).Trim(' ', '/');
		}
		catch
		{
			return "?";
		}
	}

	private static string DeviceName()
	{
		try
		{
			return (Build.Manufacturer + " " + Build.Model).Trim();
		}
		catch
		{
			return "";
		}
	}

	public static string SocLabel() => SocName();

	public static string HardwareSummary()
	{
		DeviceTier tier = Tier;
		return $"{SocName()} · {CoresText(tier)} · 默认 {NcnnThreads} 线程 · 内存 {tier.RamMB}MB";
	}

	public static string DescribeShort()
	{
		DeviceTier tier = Tier;
		return $"设备: {DeviceName()} · 芯片 {SocName()} · 安卓 {Build.VERSION.Release}\n{CoresText(tier)} · 内存 {tier.RamMB}MB · 性能档 {tier.Name}";
	}

	public static string Describe()
	{
		DeviceTier tier = Tier;
		return $"芯片 {SocName()} · 安卓 {Build.VERSION.Release}(API {Build.VERSION.SdkInt}) · {CoresText(tier)} · 内存 {tier.RamMB}MB → {tier.Name} · 线程(档位默认) {tier.IntraThreads} · 分块 {tier.TileInput} · ABI {AbiText()}";
	}

	private static string AbiText()
	{
		try
		{
			IList<string> supportedAbis = Build.SupportedAbis;
			if (supportedAbis != null && supportedAbis.Count > 0 && !string.IsNullOrEmpty(supportedAbis[0]))
			{
				return supportedAbis[0];
			}
		}
		catch
		{
		}
		return "?";
	}

	private static long GetTotalRamMB()
	{
		try
		{
			string text = File.ReadAllText("/proc/meminfo").Split('\n').FirstOrDefault((string l) => l.StartsWith("MemTotal", StringComparison.Ordinal));
			if (text != null)
			{
				string[] array = text.Split(new char[2] { ' ', ':' }, StringSplitOptions.RemoveEmptyEntries);
				if (array.Length >= 2 && long.TryParse(array[1], out var result))
				{
					return result / 1024;
				}
			}
		}
		catch
		{
		}
		return 4096L;
	}
}
