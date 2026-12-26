using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

/// <summary>
/// 超分（以及后续需要的高频重建 Net）共享的 ncnn Vulkan PipelineCache。
/// 同一个进程内所有 tile 尺寸的 Net 共用一个 PipelineCache，并尽量落盘复用，
/// 避免每种 tile 尺寸都重新编译驱动 shader/pipeline（真机日志约 0.89s/Net）。
/// 任何失败都只降级为“无共享缓存继续跑”，绝不影响主流程；缓存文件按设备/版本/模型无关的进程级指纹命名，损坏自动丢弃重建。
/// </summary>
internal static class NcnnPipelineCache
{
	private static readonly object _lock = new object();

	private static nint _cache;

	private static bool _tried;

	private static string _path = "";

	private const long MaxCacheBytes = 16L * 1024 * 1024;

	/// <summary>获取（必要时创建/加载）共享 PipelineCache；Vulkan 不可用、绑定缺失或任何异常时返回 0。</summary>
	public static nint GetOrCreate()
	{
		lock (_lock)
		{
			if (_tried)
			{
				return _cache;
			}
			_tried = true;
			try
			{
				if (NcnnCpu.VulkanDeviceCount() <= 0)
				{
					return _cache;
				}
				string cachePath = BuildPath();
				nint handle = NcnnNative.ncnn_pipelinecache_create(0);
				if (handle == IntPtr.Zero)
				{
					AppDebug.LogD("ncnn PipelineCache 创建失败(继续无共享缓存)");
					return _cache;
				}
				_cache = handle;
				_path = cachePath;
				if (File.Exists(cachePath))
				{
					bool attemptedLoad = false;
					try
					{
						FileInfo fileInfo = new FileInfo(cachePath);
						if (fileInfo.Length > 0 && fileInfo.Length <= MaxCacheBytes)
						{
							attemptedLoad = true;
							int loadResult = NcnnNative.ncnn_pipelinecache_load(_cache, cachePath);
							if (loadResult == 0)
							{
								attemptedLoad = false;
								AppDebug.LogD($"ncnn PipelineCache 已加载: {Path.GetFileName(cachePath)} ({fileInfo.Length}B)");
							}
							else
							{
								AppDebug.LogD($"ncnn PipelineCache 加载失败({loadResult}),丢弃重建");
								TryDelete(cachePath);
							}
						}
						else
						{
							TryDelete(cachePath);
						}
					}
					catch (Exception ex)
					{
						AppDebug.LogD("ncnn PipelineCache 加载异常(忽略): " + ex.GetType().Name);
						TryDelete(cachePath);
					}
					if (attemptedLoad)
					{
						// A failed load can leave partial driver state. This handle
						// has not been published to any Net yet.
						_cache = IntPtr.Zero;
						NcnnNative.ncnn_pipelinecache_destroy(handle);
						_cache = NcnnNative.ncnn_pipelinecache_create(0);
					}
				}
			}
			catch (Exception ex2)
			{
				AppDebug.LogD("ncnn PipelineCache 初始化失败(忽略): " + ex2.GetType().Name + ": " + ex2.Message.Split('\n')[0]);
				_cache = IntPtr.Zero;
			}
			return _cache;
		}
	}

	/// <summary>Net 创建（含各层 create_pipeline）完成后把共享 PipelineCache 落盘；失败静默忽略。</summary>
	public static void Save()
	{
		lock (_lock)
		{
			if (_cache == IntPtr.Zero || _path.Length == 0)
			{
				return;
			}
			string tmp = _path + ".tmp";
			try
			{
				string dir = Path.GetDirectoryName(_path);
				if (!string.IsNullOrEmpty(dir))
				{
					Directory.CreateDirectory(dir);
				}
				// A stale temporary file from a killed process must never be published.
				File.Delete(tmp);
				int saveResult = NcnnNative.ncnn_pipelinecache_save(_cache, tmp);
				if (saveResult == 0 && File.Exists(tmp))
				{
					long length = new FileInfo(tmp).Length;
					if (length > 0 && length <= MaxCacheBytes)
					{
						File.Move(tmp, _path, overwrite: true);
					}
					else
					{
						TryDelete(tmp);
					}
				}
				else
				{
					TryDelete(tmp);
				}
			}
			catch (Exception ex)
			{
				AppDebug.LogD("ncnn PipelineCache 保存失败(忽略): " + ex.GetType().Name);
				TryDelete(tmp);
			}
		}
	}

	private static string LibFingerprint(string fileName)
	{
		try
		{
			Android.Content.Context context = Android.App.Application.Context;
			string dir = context?.ApplicationInfo?.NativeLibraryDir;
			if (!string.IsNullOrEmpty(dir))
			{
				FileInfo fileInfo = new FileInfo(Path.Combine(dir, fileName));
				if (fileInfo.Exists)
				{
					return fileInfo.Length + ":" + fileInfo.LastWriteTimeUtc.Ticks;
				}
			}
		}
		catch
		{
		}
		return "missing";
	}

	private static string BuildPath()
	{
		string dir;
		try
		{
			dir = FileSystem.AppDataDirectory;
		}
		catch
		{
			dir = Path.GetTempPath();
		}
		Directory.CreateDirectory(dir);
		string fingerprint;
		try
		{
			string appVersion = "";
			try
			{
				appVersion = AppInfo.Current.VersionString + "+" + AppInfo.Current.BuildString;
			}
			catch
			{
			}
			// 原生库/自定义 warp 层升级后旧 PipelineCache 不能复用；纳入 libncnn.so 与
			// librifewarp.so 的大小/修改时间以及 WarpBuildTag（先确保库已加载以便指纹稳定）。
			string ncnnFingerprint = LibFingerprint("libncnn.so");
			string warpLibFingerprint = LibFingerprint("librifewarp.so");
			string warpTag = "";
			try
			{
				NcnnNet.EnsureWarpLoadedForCache();
				warpTag = NcnnNet.WarpBuildTag() ?? "";
			}
			catch
			{
			}
			fingerprint = Android.OS.Build.Fingerprint + "|" + Android.OS.Build.Hardware + "|" + Android.OS.Build.Model + "|" + (int)Android.OS.Build.VERSION.SdkInt + "|" + appVersion + "|ncnn=" + ncnnFingerprint + "|warplib=" + warpLibFingerprint + "|warptag=" + warpTag;
		}
		catch
		{
			fingerprint = "device-v1";
		}
		string hash;
		try
		{
			using SHA256 sha = SHA256.Create();
			byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(fingerprint));
			hash = Convert.ToHexString(digest).Substring(0, 12);
		}
		catch
		{
			hash = "v1";
		}
		return Path.Combine(dir, $"ncnn_pipe_{hash}.bin");
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}
}
