using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class Cleanup
{
	public static readonly bool StartupCleanEnabled = true;

	private static readonly TimeSpan StartupCleanMinAge = TimeSpan.FromHours(1.0);

	private static readonly string[] AllPrefixes = new string[8] { "alh_", "vid_", "vidout_", "src_", "upx_", "cut_", "cutout_", "thumb_" };

	private static readonly TimeSpan ManualCleanMinAge = TimeSpan.FromMinutes(10.0);

	private static string TempRoot => Path.GetTempPath();

	public static int CleanCache(TimeSpan? minAge = null)
	{
		int num = 0;
		TimeSpan timeSpan = minAge ?? ManualCleanMinAge;
		DateTime cutoff = DateTime.Now - timeSpan;
		string[] array = new string[2]
		{
			FileSystem.CacheDirectory,
			TempRoot
		};
		foreach (string root in array)
		{
			try
			{
				num += CleanOneRoot(root, timeSpan, cutoff);
			}
			catch
			{
			}
		}
		return num;
	}

	private static int CleanOneRoot(string root, TimeSpan age, DateTime cutoff)
	{
		int num = 0;
		if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
		{
			return 0;
		}
		string[] directories = Directory.GetDirectories(root);
		foreach (string path in directories)
		{
			try
			{
				if (Match(Path.GetFileName(path), AllPrefixes) && IsOldEnough(path, cutoff))
				{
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
				if (Match(Path.GetFileName(path2), AllPrefixes) && IsOldEnough(path2, cutoff))
				{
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

	public static long UsedBytes()
	{
		long num = 0L;
		string[] array = new string[2]
		{
			FileSystem.CacheDirectory,
			TempRoot
		};
		foreach (string text in array)
		{
			try
			{
				if (!Directory.Exists(text))
				{
					continue;
				}
				string[] files = Directory.GetFiles(text, "*", SearchOption.AllDirectories);
				foreach (string text2 in files)
				{
					string text3 = RelativeTop(text, text2);
					if (text3 != null && Match(text3, AllPrefixes))
					{
						try
						{
							num += new FileInfo(text2).Length;
						}
						catch
						{
						}
					}
				}
			}
			catch
			{
			}
		}
		return num;
	}

	private static string? RelativeTop(string root, string file)
	{
		try
		{
			string relativePath = Path.GetRelativePath(root, file);
			int num = relativePath.IndexOfAny(new char[2]
			{
				Path.DirectorySeparatorChar,
				Path.AltDirectorySeparatorChar
			});
			return (num < 0) ? relativePath : relativePath.Substring(0, num);
		}
		catch
		{
			return null;
		}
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
