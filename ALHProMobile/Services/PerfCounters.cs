using System;
using System.Threading;

namespace ALHProMobile.Services;

/// <summary>
/// 处理管线的轻量计数器。只在日志里输出每趟的命中次数,不参与任何判断,
/// 用来给「优化前后」提供可复现证据(同一素材跑一遍即可对比)。
/// </summary>
public static class PerfCounters
{
	private static long _decodeScaledSingleRead;

	private static long _pixelScratchReuse;

	private static long _interpDecodeReuse;

	private static long _rifeCopySkipped;

	private static long _upscaleCopySkipped;

	private static long _frameHashNoDecode;

	private static long _encoderCopySkipped;

	public static void EncoderCopySkipped() => Interlocked.Increment(ref _encoderCopySkipped);

	public static void DecodeScaledSingleRead()
	{
		Interlocked.Increment(ref _decodeScaledSingleRead);
	}

	public static void PixelScratchReuse()
	{
		Interlocked.Increment(ref _pixelScratchReuse);
	}

	public static void InterpDecodeReuse()
	{
		Interlocked.Increment(ref _interpDecodeReuse);
	}

	public static void RifeCopySkipped()
	{
		Interlocked.Increment(ref _rifeCopySkipped);
	}

	public static void UpscaleCopySkipped()
	{
		Interlocked.Increment(ref _upscaleCopySkipped);
	}

	public static void FrameHashNoDecode()
	{
		Interlocked.Increment(ref _frameHashNoDecode);
	}

	public static void Reset()
	{
		Interlocked.Exchange(ref _decodeScaledSingleRead, 0L);
		Interlocked.Exchange(ref _pixelScratchReuse, 0L);
		Interlocked.Exchange(ref _interpDecodeReuse, 0L);
		Interlocked.Exchange(ref _rifeCopySkipped, 0L);
		Interlocked.Exchange(ref _upscaleCopySkipped, 0L);
		Interlocked.Exchange(ref _frameHashNoDecode, 0L);
		Interlocked.Exchange(ref _encoderCopySkipped, 0L);
	}

	public static string SnapshotText()
	{
		return $"帧读取单次 {Interlocked.Read(ref _decodeScaledSingleRead)} 次 · 颜色缓冲复用 {Interlocked.Read(ref _pixelScratchReuse)} 次 · 补帧左帧复用 {Interlocked.Read(ref _interpDecodeReuse)} 次 · 补帧整帧拷贝省去 {Interlocked.Read(ref _rifeCopySkipped)} 次 · 超分整块拷贝省去 {Interlocked.Read(ref _upscaleCopySkipped)} 次 · 复用判重免解码 {Interlocked.Read(ref _frameHashNoDecode)} 次 · 编码直写 {Interlocked.Read(ref _encoderCopySkipped)} 帧";
	}
}
