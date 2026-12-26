using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class Cleanup
{
	public static readonly bool StartupCleanEnabled = true;

	private static readonly TimeSpan StartupCleanMinAge = TimeSpan.FromHours(1.0);

	private static readonly string[] AllPrefixes = new string[8] { "alh_", "vid_", "vidout_", "src_", "upx_", "cut_", "cutout_", "thumb_" };

	private static readonly TimeSpan ManualCleanMinAge = TimeSpan.FromMinutes(10.0);

	// Android may map both APIs to the same directory, with different trailing slashes.
	private static IEnumerable<string> Roots(string tempRoot)
	{
		string cache = Path.TrimEndingDirectorySeparator(Path.GetFullPath(FileSystem.CacheDirectory));
		string temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tempRoot));
		yield return cache;
		if (temp != cache) yield return temp;
	}

	private static IEnumerable<string> Pipelines()
	{
		// Only ncnn generated GPU programs. Models, calibration, logs, shared files
		// and user preferences live outside the manual cleanup allowlist.
		foreach (string file in Directory.EnumerateFiles(FileSystem.AppDataDirectory, "ncnn_pipe_*.bin*"))
		{
			if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
			string name = Path.GetFileName(file);
			if (name.EndsWith(".bin.tmp", StringComparison.Ordinal)) name = name[..^4];
			if (!name.EndsWith(".bin", StringComparison.Ordinal)) continue;
			string stem = Path.GetFileNameWithoutExtension(name);
			if (stem.Length == 22 && stem.AsSpan(10).IndexOfAnyExcept("0123456789ABCDEF".AsSpan()) < 0)
				yield return file;
		}
	}

	private static IEnumerable<string> NpuCaches()
	{
		string dir = Path.Combine(FileSystem.AppDataDirectory, "npu_cache");
		if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) yield break;
		foreach (string file in Directory.EnumerateFiles(dir))
		{
			if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
			string name = Path.GetFileName(file);
			if ((name.StartsWith("npu_", StringComparison.OrdinalIgnoreCase) &&
			     (name.EndsWith(".ctx.onnx", StringComparison.OrdinalIgnoreCase) ||
			      name.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) ||
			      name.EndsWith(".tflite", StringComparison.OrdinalIgnoreCase))) ||
			    name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
			{
				yield return file;
			}
		}
		string litertDir = Path.Combine(dir, "litert_cache");
		if (Directory.Exists(litertDir) && (File.GetAttributes(litertDir) & FileAttributes.ReparsePoint) == 0)
		{
			var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
			foreach (string file in Directory.EnumerateFiles(litertDir, "*", options))
			{
				yield return file;
			}
		}
	}

	private static bool WorkActive()
	{
#if ANDROID
		return JobHost.Busy || VideoJobQueue.HasWork || VideoService.HasActiveRun ||
			UpscaleService.AnyInFlight || RifeService.AnyInFlight;
#else
		return false;
#endif
	}

	public static int CleanCache(TimeSpan? minAge = null) =>
		CleanCache(minAge ?? ManualCleanMinAge, Path.GetTempPath());

	internal static int CleanCache(TimeSpan timeSpan, string tempRoot)
	{
		int num = 0;
		if (WorkActive()) return 0;
		DateTime cutoff = DateTime.Now - timeSpan;
		if (timeSpan == TimeSpan.Zero)
		{
			try
			{
				foreach (var file in Pipelines())
				{
					if (WorkActive()) return num;
					try { File.Delete(file); num++; } catch (IOException) { }
				}
			}
			catch (Exception ex) { AppDebug.LogException("清理 GPU 缓存", ex); }
			try
			{
				foreach (var file in NpuCaches())
				{
					if (WorkActive()) return num;
					try { File.Delete(file); num++; } catch (IOException) { }
				}
			}
			catch (Exception ex) { AppDebug.LogException("清理 NPU 缓存", ex); }
		}
		foreach (string root in Roots(tempRoot))
		{
			try
			{
				num += CleanOneRoot(root, cutoff);
			}
			catch
			{
			}
		}
		return num;
	}

	private static int CleanOneRoot(string root, DateTime cutoff)
	{
		int num = 0;
		if (string.IsNullOrEmpty(root) || !Directory.Exists(root) ||
			(File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
		{
			return 0;
		}
		string[] directories = Directory.GetDirectories(root);
		foreach (string path in directories)
		{
			try
			{
				if (Match(Path.GetFileName(path), AllPrefixes) && IsOldEnough(path, cutoff) &&
					(File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
				{
					if (WorkActive()) return num;
					Directory.Delete(path, recursive: true);
					num++;
				}
			}
			catch
			{
			}
		}
		directories = Directory.GetFiles(root);
		foreach (string path2 in directories)
		{
			try
			{
				if (Match(Path.GetFileName(path2), AllPrefixes) && IsOldEnough(path2, cutoff) &&
					(File.GetAttributes(path2) & FileAttributes.ReparsePoint) == 0)
				{
					if (WorkActive()) return num;
					File.Delete(path2);
					num++;
				}
			}
			catch
			{
			}
		}
		return num;
	}

	private static bool IsOldEnough(string path, DateTime cutoffLocal)
	{
		try
		{
			DateTime dateTime = ((!Directory.Exists(path)) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path));
			if (dateTime == DateTime.MinValue)
			{
				return false;
			}
			return dateTime.ToLocalTime() < cutoffLocal;
		}
		catch
		{
			return false;
		}
	}

	private static bool Match(string name, string[] prefixes)
	{
		foreach (string value in prefixes)
		{
			if (name.StartsWith(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	public static long UsedBytes() => UsedBytes(Path.GetTempPath());

	internal static long UsedBytes(string tempRoot)
	{
		long total = 0;
		void Count(string path)
		{
			try { total += new FileInfo(path).Length; }
			catch (IOException) { } // An export may have just removed the file.
			catch (UnauthorizedAccessException) { }
		}
		foreach (string root in Roots(tempRoot))
		{
			try
			{
				foreach (string entry in Directory.EnumerateFileSystemEntries(root))
				{
					if (!Match(Path.GetFileName(entry), AllPrefixes)) continue;
					if (!Directory.Exists(entry)) { Count(entry); continue; }
					var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
					if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) == 0)
						foreach (string file in Directory.EnumerateFiles(entry, "*", options)) Count(file);
				}
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
		try { foreach (var file in Pipelines()) Count(file); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
		try { foreach (var file in NpuCaches()) Count(file); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
		return total;
	}

	public static void CleanOnStartup()
	{
		if (!StartupCleanEnabled)
		{
			return;
		}
		try
		{
			Task.Run(delegate
			{
				try
				{
					CleanCache(StartupCleanMinAge);
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}
}
