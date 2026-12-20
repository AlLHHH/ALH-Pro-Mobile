using System;

namespace ALHProMobile.Services;

/// <summary>
/// 逐帧明细日志节流器（每个视频作业一个实例，仅由该作业的顺序输出循环使用）。
///
/// 目的：超分/增强的逐帧日志原本每输出一帧就同步写一条（logcat + 文件 AutoFlush），
/// 在几十秒到几十分钟的长任务里既放大 I/O，也会在同一条处理线程上产生同步抖动。
/// 这里保留首帧、末帧以及“每 10 帧且间隔 ≥ 2 秒”的采样，其余帧只计数，
/// 作业末尾由调用方写一条合计；批均值、阶段汇总、错误与异常路径日志完全不动。
/// </summary>
internal sealed class FrameLogThrottle
{
	private const int SampleEvery = 10;

	private const long SampleIntervalMs = 2000L;

	private int _sinceLog;

	private long _lastLogMs = long.MinValue;

	private int _suppressedSinceLog;

	private bool _lastFrameLogged;

	/// <summary>进入节流器的总帧数（含被省略的）。</summary>
	public int Seen { get; private set; }

	/// <summary>实际放行的明细日志条数。</summary>
	public int Written { get; private set; }

	/// <summary>被省略的明细日志总条数。</summary>
	public int SuppressedTotal => Math.Max(0, Seen - Written);

	/// <summary>
	/// 判断这一帧是否值得同步写明细。首帧/末帧必写；其余满足“累计 ≥10 帧且距上次 ≥2 秒”才写。
	/// </summary>
	public bool ShouldLog(long nowMs, int frameNo, int frameTotal)
	{
		Seen++;
		bool first = Written == 0;
		bool last = !_lastFrameLogged && frameTotal > 0 && frameNo >= frameTotal;
		bool sampled = _sinceLog + 1 >= SampleEvery
			&& (_lastLogMs == long.MinValue || nowMs - _lastLogMs >= SampleIntervalMs);
		if (first || last || sampled)
		{
			Written++;
			if (last)
			{
				_lastFrameLogged = true;
			}
			_sinceLog = 0;
			_lastLogMs = nowMs;
			return true;
		}
		_sinceLog++;
		_suppressedSinceLog++;
		return false;
	}

	/// <summary>取走并清零“自上次放行以来省略了多少帧”，用于附在采样行末尾保持诊断可读。</summary>
	public int TakeSuppressedSinceLog()
	{
		int suppressedSinceLog = _suppressedSinceLog;
		_suppressedSinceLog = 0;
		return suppressedSinceLog;
	}
}
