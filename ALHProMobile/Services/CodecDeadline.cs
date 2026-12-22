using System;
using System.Threading;

namespace ALHProMobile.Services;

// This clock only runs while the decoder owns the pump, never during downstream backpressure.
internal sealed class CodecDeadline(long now, bool first, bool draining)
{
    private long last = now;
    private long limit = first ? 30000 : 20000;
    private long eos = draining ? now : -1;
    internal void Output(long active) { last = active; limit = 20000; }
    internal void EndInput(long active) => eos = active;
    internal bool Expired(long active) => active - last >= limit || (eos >= 0 && active - eos >= 15000);
    internal static void Check(CancellationToken ct, long nowMs, long deadline, string stage)
    {
        ct.ThrowIfCancellationRequested();
        if (nowMs >= deadline) throw new TimeoutException(stage + "超时");
    }
    internal static void RequireComplete(bool submitted, bool received, bool started)
    {
        if (!submitted || !received || !started) throw new InvalidOperationException("编码未完整结束，已拒绝发布残片");
    }
}
