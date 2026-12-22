using System;
using System.Collections.Generic;

namespace ALHProMobile.Services;

/// <summary>
/// 输出时间轴的纯计算（无 Android 依赖，便于主机单测直接链接执行）：
///   · 累计时长 → PTS 微秒取整（双精度累计、逐帧四舍五入，避免截断步长长片漂移）；
///   · 默认步长（未传逐帧时长时用 fpsTimeline 的倒数，而不是截断成整数微秒）；
///   · 尾帧保持分段：MediaMuxer/MPEG4Writer 不接受逐样本 duration，样本时长由相邻 PTS 差推出，
///     且最后一张样本的时长沿用上一段间隔。若源片最后一帧应保持 H（例如 8fps 一帧 125ms），
///     直接结束会让末样本沿用更短的上一间隔而短一截；补一帧放在 presentationUs-1000 又会让
///     倒数第二帧和末样本都吃到 ~H 的间隔而把容器拉长。这里把 H 按名义步长拆成 k 段，
///     在末帧之后等分补 k-1 个重复末帧的 PTS，并让最后一段精确落回 totalUs。
/// </summary>
internal static class FrameTimebase
{
	public const long UsPerSecond = 1000000L;

	private const int MaxTailIntervals = 64;

	private const long AlignToleranceUs = 2L;

	public static double NormalizeFps(double fpsTimeline, double fpsKey)
	{
		double value = (fpsTimeline > 0.0 && !double.IsNaN(fpsTimeline) && !double.IsInfinity(fpsTimeline)) ? fpsTimeline : fpsKey;
		if (!(value > 0.0) || double.IsNaN(value) || double.IsInfinity(value))
		{
			value = 1.0;
		}
		return value;
	}

	public static double FallbackStepSec(double fpsTimeline, double fpsKey)
	{
		return 1.0 / NormalizeFps(fpsTimeline, fpsKey);
	}

	// Frame count comes from source intervals, while presentation time comes from PTS.
	// Rounding (duration * average fps) per pair loses frames on VFR and used to turn
	// a single long pause into one nominal frame.
	internal static double SourceStep(long priorUs, long currentUs, double nominal, bool usePts)
	{
		if (!usePts || currentUs <= priorUs) return nominal;
		return (currentUs - (double)priorUs) / UsPerSecond;
	}

	internal static double TrackTail(long trackUs, long firstUs, long lastUs, double fallback)
	{
		double remainingUs = trackUs - (lastUs - (double)firstUs);
		return trackUs > 0 && lastUs >= firstUs && remainingUs > 0 ? remainingUs / UsPerSecond : fallback;
	}

	internal static (int Holds, int Motion) PairSlots(int intervals, int multiplier, double gridStep, bool timestampHold)
	{
		int slots = checked(intervals * multiplier);
		if (timestampHold) return (slots - 1, 1);
		// Fixed-rate/cadence sampling deliberately spans multiple source frames.
		// For an extended static run from per-frame comparison keep the still until
		// the final source interval instead of stretching a single motion over it.
		int motion = intervals > Math.Max(4, Math.Ceiling(gridStep)) ? multiplier : slots;
		return (slots - motion, motion);
	}

	public static long ToUs(double seconds)
	{
		if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0.0)
		{
			return 0L;
		}
		double us = seconds * 1000000.0;
		if (us >= 9.0E+18)
		{
			return long.MaxValue;
		}
		return (long)Math.Round(us, MidpointRounding.AwayFromZero);
	}

	public static bool IsValidStep(double seconds)
	{
		return seconds > 0.0 && !double.IsNaN(seconds) && !double.IsInfinity(seconds);
	}

	/// <summary>单帧实际时长（秒）；传入非法/非正数时退回名义步长。</summary>
	public static double EffectiveDuration(IReadOnlyList<double>? durations, int index, double fallbackStepSec)
	{
		if (durations != null && index >= 0 && index < durations.Count)
		{
			double d = durations[index];
			if (IsValidStep(d))
			{
				return d;
			}
		}
		return (IsValidStep(fallbackStepSec) ? fallbackStepSec : 1.0);
	}

	/// <summary>
	/// 规划尾帧保持补帧的 PTS 列表（微秒，严格递增且 &lt; totalUs）。每个返回的 PTS 都要再送一帧
	/// “与最后一个正常帧相同的画面”；返回空列表表示最后一段间隔已经等于末帧保持时长，容器会自然收在 totalUs。
	/// </summary>
	public static List<long> PlanTailHoldPtsUs(long lastPtsUs, long totalUs, long prevDeltaUs, double fpsTimeline, double fpsKey)
	{
		List<long> result = new List<long>();
		if (totalUs <= lastPtsUs)
		{
			return result;
		}
		long holdUs = totalUs - lastPtsUs;
		double fps = NormalizeFps(fpsTimeline, fpsKey);
		double nominalStepUs = 1000000.0 / fps;
		int intervals = (int)Math.Round((double)holdUs / nominalStepUs, MidpointRounding.AwayFromZero);
		if (intervals < 1)
		{
			intervals = 1;
		}
		if (intervals > MaxTailIntervals)
		{
			intervals = MaxTailIntervals;
		}
		// k==1 只有在上一段间隔也约等于末帧保持时长时才能不补帧：muxer 会把上一段间隔当作末样本时长。
		// 去重跳帧后上一段可能是很长的停格跨度（例如 [0, 0.9667s] 再保持 1/30s），或 VFR 间隔不等，必须补 1 帧把 H 对分。
		if (intervals == 1 && (prevDeltaUs <= 0 || Math.Abs(prevDeltaUs - holdUs) > AlignToleranceUs))
		{
			intervals = 2;
		}
		if (intervals > holdUs)
		{
			intervals = (int)Math.Max(1L, holdUs);
		}
		if (intervals <= 1)
		{
			return result;
		}
		long minPts = lastPtsUs + 1;
		for (int j = 1; j < intervals; j++)
		{
			long offset = (long)Math.Round((double)holdUs * (double)j / (double)intervals, MidpointRounding.AwayFromZero);
			long q = lastPtsUs + offset;
			if (j == intervals - 1)
			{
				// 末样本 duration 会沿用“最后两帧的间隔”；令 2*q - prevQ = totalUs，容器结束时间精确等于 totalUs（奇数微秒差 1µs）。
				long prevQ = (result.Count > 0) ? result[result.Count - 1] : lastPtsUs;
				q = (totalUs + prevQ) / 2;
			}
			if (q < minPts)
			{
				q = minPts;
			}
			if (q >= totalUs)
			{
				break;
			}
			result.Add(q);
			minPts = q + 1;
		}
		return result;
	}
}

/// <summary>
/// FrameEncodeSession 的喂帧时间轴状态：首帧由 OpenCore 以 PTS 0 送入，其后每帧送入前取 PTS，
/// 送入后按该帧时长推进；跳过帧只推进时间轴不记样本。Finish 时用同一状态规划尾帧保持补帧。
/// </summary>
internal sealed class FrameTimebaseState
{
	private readonly double _fpsTimeline;

	private readonly double _fpsKey;

	private readonly double _fallbackStepSec;

	private double _timeSec;

	private long _nextPtsUs;

	private long _lastQueuedPtsUs;

	private long _prevQueuedPtsUs;

	private int _queuedFrames;

	public FrameTimebaseState(double fpsTimeline, double fpsKey)
	{
		_fpsKey = fpsKey;
		_fpsTimeline = FrameTimebase.NormalizeFps(fpsTimeline, fpsKey);
		_fallbackStepSec = 1.0 / _fpsTimeline;
	}

	public double TimelineFps => _fpsTimeline;

	public long NextPtsUs => _nextPtsUs;

	public long EndUs => _nextPtsUs;

	public long LastQueuedPtsUs => _lastQueuedPtsUs;

	public int QueuedFrames => _queuedFrames;

	public long PrevDeltaUs => ((_queuedFrames >= 2) ? (_lastQueuedPtsUs - _prevQueuedPtsUs) : 0L);

	public long TailHoldUs => Math.Max(0L, EndUs - LastQueuedPtsUs);

	public void Reset()
	{
		_timeSec = 0.0;
		_nextPtsUs = 0L;
		_lastQueuedPtsUs = 0L;
		_prevQueuedPtsUs = 0L;
		_queuedFrames = 0;
	}

	/// <summary>OpenCore 已经把首帧以 PTS 0 送进编码器。</summary>
	public void NoteAlreadyQueuedFirst(long ptsUs)
	{
		Reset();
		RecordQueued(ptsUs);
	}

	/// <summary>首个 FeedBatch 跳过 frames[0]（OpenCore 已送）；用首帧时长把下一帧 PTS 推进到 d0。</summary>
	public void BeginAfterFirstAlreadyQueued(IReadOnlyList<double>? durations)
	{
		_timeSec = FrameTimebase.EffectiveDuration(durations, 0, _fallbackStepSec);
		_nextPtsUs = FrameTimebase.ToUs(_timeSec);
	}

	/// <summary>当前要送入的 PTS。</summary>
	public long PeekNextPtsUs()
	{
		return _nextPtsUs;
	}

	/// <summary>送入成功后登记样本并推进到下帧 PTS。</summary>
	public void Commit(IReadOnlyList<double>? durations, int index)
	{
		RecordQueued(_nextPtsUs);
		_timeSec += FrameTimebase.EffectiveDuration(durations, index, _fallbackStepSec);
		_nextPtsUs = FrameTimebase.ToUs(_timeSec);
	}

	/// <summary>解码失败等导致本帧没送进编码器：只推进时间轴，保持总时长。</summary>
	public void Skip(IReadOnlyList<double>? durations, int index)
	{
		_timeSec += FrameTimebase.EffectiveDuration(durations, index, _fallbackStepSec);
		_nextPtsUs = FrameTimebase.ToUs(_timeSec);
	}

	public List<long> PlanTailHold()
	{
		return FrameTimebase.PlanTailHoldPtsUs(_lastQueuedPtsUs, _nextPtsUs, PrevDeltaUs, _fpsTimeline, _fpsKey);
	}

	private void RecordQueued(long ptsUs)
	{
		_prevQueuedPtsUs = _lastQueuedPtsUs;
		_lastQueuedPtsUs = ptsUs;
		_queuedFrames++;
	}
}
