using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class MobileModels
{
	private static readonly SemaphoreSlim _copyGate = new SemaphoreSlim(1, 1);

	public static string ModelsDir => Path.Combine(FileSystem.AppDataDirectory, "models");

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
		string local = Path.Combine(ModelsDir, assetName.Replace("models/", "").Replace('\\', Path.DirectorySeparatorChar));
		// An upgrade may touch just one of several models. Validate each asset
		// separately, and publish its stamp only after the file is in place.
		string key = "model_cache_" + assetName;
		string build = AppInfo.Current.VersionString + "+" + AppInfo.Current.BuildString + ":";
		var file = new FileInfo(local);
		if (file.Exists && file.Length > 0 && Preferences.Default.Get(key, "") == build + file.Length)
			return local;

		using Stream src = await FileSystem.OpenAppPackageFileAsync(assetName).ConfigureAwait(false);
		Directory.CreateDirectory(file.DirectoryName);
		string tmp = local + "." + Guid.NewGuid().ToString("N") + ".tmp";
		long want = src.CanSeek ? src.Length : -1;
		try
		{
			using (FileStream dst = File.Create(tmp))
			{
				await src.CopyToAsync(dst).ConfigureAwait(false);
			}
			long length = new FileInfo(tmp).Length;
			if (length <= 0 || (want >= 0 && length != want))
				throw new IOException($"模型复制不完整({Path.GetFileName(assetName)}: {length}/{want} 字节)");

			File.Move(tmp, local, overwrite: true);
			Preferences.Default.Set(key, build + length);
		}
		finally
		{
			try { File.Delete(tmp); } catch (IOException) { }
		}
		return local;
	}
}
