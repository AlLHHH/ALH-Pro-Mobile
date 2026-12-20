using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

/// <summary>
/// 补帧 / 超分两个独立作业的执行入口。这里只负责把作业参数交给现有处理内核,
/// 不排队、不抢前台服务 —— 排队与保活由 <see cref="VideoJobQueue"/> 负责。
/// 补帧作业:只跑光流/RIFE,输出源分辨率、源时间轴。
/// 超分作业:只跑 ncnn 超分(可带增强),输出保持源帧率、源时间轴。
/// </summary>
public static class VideoJobRunner
{
	public static Task RunAsync(VideoJobSpec spec, string outputPath, IProgress<(int pct, string msg)> progress, CancellationToken ct)
	{
		if (spec == null)
		{
			throw new ArgumentNullException(nameof(spec));
		}
		if (spec.Kind == VideoJobKind.Interpolate)
		{
			return RunInterpAsync(spec, outputPath, progress, ct);
		}
		return RunUpscaleAsync(spec, outputPath, progress, ct);
	}

	public static Task RunInterpAsync(VideoJobSpec spec, string outputPath, IProgress<(int pct, string msg)> progress, CancellationToken ct)
	{
		if (spec == null)
		{
			throw new ArgumentNullException(nameof(spec));
		}
		VideoJobSpec videoJobSpec = spec.Clone().Normalize();
		if (videoJobSpec.Kind != VideoJobKind.Interpolate)
		{
			throw new ArgumentException("这不是补帧作业", nameof(spec));
		}
		return RunCoreAsync(videoJobSpec, outputPath, progress, ct);
	}

	public static Task RunUpscaleAsync(VideoJobSpec spec, string outputPath, IProgress<(int pct, string msg)> progress, CancellationToken ct)
	{
		if (spec == null)
		{
			throw new ArgumentNullException(nameof(spec));
		}
		VideoJobSpec videoJobSpec = spec.Clone().Normalize();
		if (videoJobSpec.Kind != VideoJobKind.Upscale)
		{
			throw new ArgumentException("这不是超分作业", nameof(spec));
		}
		return RunCoreAsync(videoJobSpec, outputPath, progress, ct);
	}

	private static async Task RunCoreAsync(VideoJobSpec spec, string outputPath, IProgress<(int pct, string msg)> progress, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		string error = spec.Validate();
		if (error.Length > 0)
		{
			throw new InvalidOperationException(error);
		}
		if (string.IsNullOrWhiteSpace(outputPath))
		{
			throw new InvalidOperationException("没有指定输出文件");
		}
		string directory = Path.GetDirectoryName(outputPath);
		if (!string.IsNullOrWhiteSpace(directory))
		{
			Directory.CreateDirectory(directory);
		}
		AppDebug.Log($"{spec.KindName}作业开始: {Path.GetFileName(spec.InputPath)} → {Path.GetFileName(outputPath)}");
		AppDebug.LogD($"[作业] {spec.KindName} · {spec.Describe()}");
		VideoService.VideoOptions videoOptions = spec.ToVideoOptions();
		PerfCounters.Reset();
		try
		{
			await VideoService.ProcessAsync(spec.InputPath, outputPath, videoOptions, progress, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (OperationCanceledException)
		{
			TryDeletePartialOutput(outputPath);
			throw;
		}
		catch
		{
			TryDeletePartialOutput(outputPath);
			throw;
		}
		finally
		{
			AppDebug.LogD("[优化命中] " + PerfCounters.SnapshotText());
		}
		ct.ThrowIfCancellationRequested();
		long length = 0L;
		try
		{
			if (File.Exists(outputPath))
			{
				length = new FileInfo(outputPath).Length;
			}
		}
		catch
		{
		}
		if (length <= 0)
		{
			throw new InvalidOperationException("处理结束但没有生成输出文件(编码器可能中途失败)");
		}
		long num = MediaFrameIO.ProbeDurationMs(outputPath);
		AppDebug.Log($"{spec.KindName}作业完成: {Path.GetFileName(outputPath)} · {AppDebug.SizeText(length)}" + ((num > 0) ? $" · {num / 1000.0:0.###} 秒" : ""));
	}

	public static string DefaultOutputPath(VideoJobSpec spec, string jobId)
	{
		string text = ((spec != null && spec.Kind == VideoJobKind.Interpolate) ? "vidout_interp_" : "vidout_upscale_");
		string text2 = ((jobId == null) ? Guid.NewGuid().ToString("N") : jobId.Replace("/", "").Replace("\\", ""));
		return Path.Combine(FileSystem.CacheDirectory, text + text2 + ".mp4");
	}

	internal static void TryDeletePartialOutput(string path)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
			{
				File.Delete(path);
				AppDebug.LogD("已清理未完成的输出: " + Path.GetFileName(path));
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("清理未完成输出失败: " + ex.Message.Split('\n')[0]);
		}
	}
}
