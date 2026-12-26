using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ALHProMobile.Services;

/// <summary>
/// RIFE 后端选优缓存（ALHRIF2，rife_backend_cache.txt）。
/// 纯文本/文件逻辑集中在这里，便于离线单测；格式与超分 ALHUPX 系列保持一致：
///   第 1 行 "ALHRIF2"，之后每行 Base64(key)\tUseGpu\tGpuFp16\tcpuMs\tgpuMs\tBase64(note)\tsavedAt\tend
/// 最多保留 11 条，命中即跳过重型探针；实帧异常时按 key 删除条目（作废），避免死循环回踩坏后端。
/// </summary>
internal static class RifeBackendCache
{
	internal const string Header = "ALHRIF3";

	internal const string FileName = "rife_backend_cache.txt";

	internal const double GpuSpeedupThreshold = 1.08;

	internal const int MaxEntries = 11;

	internal sealed class Entry
	{
		public string Key { get; set; } = "";

		public bool UseGpu { get; set; }
		public bool GpuTested { get; set; }

		public bool GpuFp16 { get; set; } = true;

		public string Note { get; set; } = "";

		public double CpuMs { get; set; }

		public double GpuMs { get; set; }

		// Failed probes store zero as a sentinel, not a measurement.
		public string ProbeSummary()
		{
			bool cpu = double.IsFinite(CpuMs) && CpuMs > 0;
			bool gpu = double.IsFinite(GpuMs) && GpuMs > 0;
			if (!gpu) return cpu ? $"GPU 未测速，实测 CPU {CpuMs:0.##}ms" : "无探针耗时";
			return cpu ? $"实测 GPU {GpuMs:0.##}ms vs CPU {CpuMs:0.##}ms" : $"实测 GPU {GpuMs:0.##}ms，CPU 未测速";
		}

		public string SavedAt { get; set; } = "";
	}

	internal static string ModeName(string mode)
	{
		return mode switch
		{
			"gpu" => "gpu",
			"cpu" => "cpu",
			_ => "auto",
		};
	}

	internal static bool ShouldPreferGpuBySpeed(double cpuMs, double gpuMs)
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

	// A failed probe says nothing about the next driver session. Do not discard
	// successful CPU speed decisions or repeatedly run bad shaders in one batch.
	internal static bool RetryFailedProbe(Entry entry, DateTime utcNow, bool explicitGpu)
	{
		if (entry.UseGpu || entry.GpuMs > 0) return false;
		if (explicitGpu) return true;
		if (!DateTime.TryParse(entry.SavedAt, CultureInfo.InvariantCulture,
			DateTimeStyles.RoundtripKind, out DateTime saved)) return true;
		TimeSpan age = utcNow - saved.ToUniversalTime();
		return age < TimeSpan.Zero || age >= TimeSpan.FromHours(24);
	}

	/// <summary>构造 ALHRIF1 key：覆盖设备/SoC/SDK/ABI/原生库指纹/模型/halfresflow/param+bin/后端模式。</summary>
	internal static string BuildKey(string appVersion, string device, string soc, string sdk, string abi, string ncnnFingerprint, string warpFingerprint, string vulkanDevices, string modelKey, bool halfResFlow, string paramFingerprint, string binFingerprint, string mode)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append("cache=").Append(Header).Append('|');
		sb.Append("app=").Append(appVersion ?? "").Append('|');
		sb.Append("dev=").Append(device ?? "").Append('|');
		sb.Append("soc=").Append(soc ?? "").Append('|');
		sb.Append("sdk=").Append(sdk ?? "").Append('|');
		sb.Append("abi=").Append(abi ?? "").Append('|');
		sb.Append("ncnn=").Append(ncnnFingerprint ?? "").Append('|');
		sb.Append("warp=").Append(warpFingerprint ?? "").Append('|');
		sb.Append("nvk=").Append(vulkanDevices ?? "").Append('|');
		sb.Append("model=").Append(modelKey ?? "").Append('|');
		sb.Append("halfresflow=").Append(halfResFlow ? "1" : "0").Append('|');
		sb.Append("param=").Append(paramFingerprint ?? "").Append('|');
		sb.Append("bin=").Append(binFingerprint ?? "").Append('|');
		sb.Append("mode=").Append(ModeName(mode ?? ""));
		return sb.ToString();
	}

	internal static string EncodeLine(string key, bool useGpu, bool gpuFp16, double cpuMs, double gpuMs, string note, string savedAt)
	{
		return string.Join("\t", new string[8]
		{
			Convert.ToBase64String(Encoding.UTF8.GetBytes(key ?? "")),
			useGpu ? "True" : "False",
			gpuFp16 ? "True" : "False",
			cpuMs.ToString("R", CultureInfo.InvariantCulture),
			gpuMs.ToString("R", CultureInfo.InvariantCulture),
			Convert.ToBase64String(Encoding.UTF8.GetBytes(note ?? "")),
			savedAt ?? "",
			"end"
		}) + (cpuMs > 0 && gpuMs > 0 ? "\ttested" : "");
	}

	internal static bool TryDecodeLine(string line, out Entry entry)
	{
		entry = null;
		if (string.IsNullOrEmpty(line))
		{
			return false;
		}
		string[] parts = line.Split('\t');
		if (parts.Length < 8 || parts[7] != "end")
		{
			return false;
		}
		string key;
		string note;
		try
		{
			key = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
			note = Encoding.UTF8.GetString(Convert.FromBase64String(parts[5]));
		}
		catch
		{
			return false;
		}
		if (key.Length == 0)
		{
			return false;
		}
		if (!bool.TryParse(parts[1], out bool useGpu) || !bool.TryParse(parts[2], out bool fp16))
		{
			return false;
		}
		if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double cpuMs) || !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double gpuMs))
		{
			return false;
		}
		if (!double.IsFinite(cpuMs) || !double.IsFinite(gpuMs) || cpuMs < 0 || gpuMs < 0 || (useGpu && gpuMs == 0))
			return false;
		entry = new Entry
		{
			Key = key,
			UseGpu = useGpu,
			GpuTested = useGpu || (parts.Length > 8 && parts[8] == "tested"),
			GpuFp16 = fp16,
			Note = note,
			CpuMs = cpuMs,
			GpuMs = gpuMs,
			SavedAt = parts[6]
		};
		return true;
	}

	internal static Entry FindEntry(string fileText, string key)
	{
		if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(fileText))
		{
			return null;
		}
		string[] lines = fileText.Replace("\r\n", "\n").Split('\n');
		if (lines.Length == 0 || lines[0] != Header)
		{
			return null;
		}
		for (int i = 1; i < lines.Length; i++)
		{
			if (TryDecodeLine(lines[i], out Entry entry) && string.Equals(entry.Key, key, StringComparison.Ordinal))
			{
				return entry;
			}
		}
		return null;
	}

	internal static IEnumerable<KeyValuePair<string, string>> EnumerateValidRawLines(string fileText)
	{
		if (string.IsNullOrEmpty(fileText))
		{
			yield break;
		}
		string[] lines = fileText.Replace("\r\n", "\n").Split('\n');
		if (lines.Length == 0 || lines[0] != Header)
		{
			yield break;
		}
		for (int i = 1; i < lines.Length; i++)
		{
			string line = lines[i];
			if (TryDecodeLine(line, out Entry entry))
			{
				yield return new KeyValuePair<string, string>(entry.Key, line);
			}
		}
	}

	/// <summary>写入/覆盖一条 key 的缓存文本（新条目置顶，最多 MaxEntries 条）。</summary>
	internal static string UpsertEntry(string existingText, string key, bool useGpu, bool gpuFp16, string note, double cpuMs, double gpuMs, string savedAt)
	{
		List<string> lines = new List<string> { Header };
		lines.Add(EncodeLine(key, useGpu, gpuFp16, cpuMs, gpuMs, note, savedAt));
		int kept = 0;
		foreach (KeyValuePair<string, string> item in EnumerateValidRawLines(existingText))
		{
			if (string.Equals(item.Key, key, StringComparison.Ordinal))
			{
				continue;
			}
			lines.Add(item.Value);
			kept++;
			if (kept >= MaxEntries - 1)
			{
				break;
			}
		}
		return string.Join("\n", lines) + "\n";
	}

	/// <summary>作废指定 key：删除其所有条目，其他条目原样保留。</summary>
	internal static string RemoveEntry(string existingText, string key)
	{
		List<string> lines = new List<string> { Header };
		foreach (KeyValuePair<string, string> item in EnumerateValidRawLines(existingText))
		{
			if (string.Equals(item.Key, key, StringComparison.Ordinal))
			{
				continue;
			}
			lines.Add(item.Value);
		}
		return string.Join("\n", lines) + "\n";
	}

	internal static Entry LoadFile(string path, string key)
	{
		try
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
			{
				return null;
			}
			return FindEntry(File.ReadAllText(path, Encoding.UTF8), key);
		}
		catch
		{
			return null;
		}
	}

	internal static bool SaveFile(string path, string key, bool useGpu, bool gpuFp16, string note, double cpuMs, double gpuMs, string savedAt)
	{
		try
		{
			string existing = "";
			if (File.Exists(path))
			{
				try
				{
					existing = File.ReadAllText(path, Encoding.UTF8);
				}
				catch
				{
					existing = "";
				}
			}
			string text = UpsertEntry(existing, key, useGpu, gpuFp16, note, cpuMs, gpuMs, savedAt);
			WriteAtomic(path, text);
			return true;
		}
		catch
		{
			return false;
		}
	}

	internal static bool InvalidateFile(string path, string key)
	{
		try
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
			{
				return false;
			}
			string existing = File.ReadAllText(path, Encoding.UTF8);
			Entry entry = FindEntry(existing, key);
			if (entry == null)
			{
				return false;
			}
			WriteAtomic(path, RemoveEntry(existing, key));
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void WriteAtomic(string path, string text)
	{
		string dir = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(dir))
		{
			Directory.CreateDirectory(dir);
		}
		string tmp = path + ".tmp";
		File.WriteAllText(tmp, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		File.Move(tmp, path, overwrite: true);
	}

	internal static string ComputeFileFingerprint(string path)
	{
		try
		{
			FileInfo fileInfo = new FileInfo(path);
			if (!fileInfo.Exists)
			{
				return "missing";
			}
			using FileStream stream = File.OpenRead(path);
			using SHA256 sha = SHA256.Create();
			return fileInfo.Length + ":" + Convert.ToHexString(sha.ComputeHash(stream));
		}
		catch
		{
			try
			{
				FileInfo fileInfo2 = new FileInfo(path);
				return fileInfo2.Exists ? fileInfo2.Length + ":" + fileInfo2.LastWriteTimeUtc.Ticks : "missing";
			}
			catch
			{
				return "?";
			}
		}
	}
}
