using System;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// Only kept with the imported, private job file. Never serialized or reused by path across jobs.
internal sealed record VideoSourceInfo(string Path, int Width, int Height, long TrackDurationUs,
	double Duration, double Fps, int FrameCount, int Rotation, int Bitrate);

// Some Android extractors ignore cancellation inside SetDataSource. The worker owns
// its extractor until native code returns, even when the caller has already left.
internal static class VideoProbe
{
	private static readonly SemaphoreSlim Workers = new(2, 2);

	internal static async Task<T> RunAsync<T>(Func<T> read, CancellationToken ct, int timeoutMs = 15000)
	{
		ct.ThrowIfCancellationRequested();
		if (!Workers.Wait(0))
			throw new TimeoutException("系统仍在读取之前的视频，请稍后重试");
		Task<T> task;
		try
		{
			task = Task.Factory.StartNew(() =>
			{
				try
				{
					ct.ThrowIfCancellationRequested();
					return read();
				}
				finally { Workers.Release(); }
			}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
		}
		catch
		{
			Workers.Release();
			throw;
		}
		// Observe errors even if WaitAsync was canceled while the driver was still running.
		_ = task.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
			TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		try { return await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct).ConfigureAwait(false); }
		catch (TimeoutException ex) when (!task.IsCompleted)
		{
			throw new TimeoutException("系统读取视频信息超时，请检查素材或更换视频后重试", ex);
		}
	}
}
