using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class MobileModels
{
	private const string StampKey = "models_stamp";

	private static bool? _forceCopy;

	private static readonly SemaphoreSlim _copyGate = new SemaphoreSlim(1, 1);

	public static string ModelsDir => Path.Combine(FileSystem.AppDataDirectory, "models");

	private static bool ForceCopy
	{
		get
		{
			if (!_forceCopy.HasValue)
			{
				string text = AppInfo.Current.VersionString + "+" + AppInfo.Current.BuildString;
				bool flag = Preferences.Default.Get("models_stamp", "") != text;
				_forceCopy = flag;
				if (flag)
				{
					Preferences.Default.Set("models_stamp", text);
				}
			}
			return _forceCopy.Value;
		}
	}

	public static async Task<string> EnsureAsync(string assetName)
	{
		await _copyGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await EnsureCoreAsync(assetName).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_copyGate.Release();
		}
	}

	private static async Task<string> EnsureCoreAsync(string assetName)
	{
		Directory.CreateDirectory(ModelsDir);
		string local = Path.Combine(ModelsDir, assetName.Replace("models/", "").Replace('\\', Path.DirectorySeparatorChar));
		string sizeKey = "msize_" + assetName;
		long num = Preferences.Default.Get(sizeKey, -1L);
		if (!ForceCopy && File.Exists(local))
		{
			long length = new FileInfo(local).Length;
			if (length > 0 && (num < 0 || length == num))
			{
				return local;
			}
			if (num < 0 && length > 0)
			{
				return local;
			}
		}
		try
		{
			using Stream src = await FileSystem.OpenAppPackageFileAsync(assetName);
			Directory.CreateDirectory(Path.GetDirectoryName(local));
			string tmp = local + "." + Guid.NewGuid().ToString("N") + ".tmp";
			long want = (src.CanSeek ? src.Length : (-1));
			try
			{
				using (FileStream dst = File.Create(tmp))
				{
					await src.CopyToAsync(dst);
				}
				long length2 = new FileInfo(tmp).Length;
				if (want > 0 && length2 != want)
				{
					throw new IOException($"模型复制不完整({Path.GetFileName(assetName)}: {length2}/{want} 字节)");
				}
				File.Move(tmp, local, overwrite: true);
				Preferences.Default.Set(sizeKey, length2);
			}
			finally
			{
				try
				{
					if (File.Exists(tmp))
					{
						File.Delete(tmp);
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
			if (File.Exists(local))
			{
				return local;
			}
			throw;
		}
		return local;
	}
}
