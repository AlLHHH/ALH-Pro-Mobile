using System;
using System.Threading;

namespace ALHProMobile.Services;

// One active job. Readers never acquire an inference or codec lock.
internal static class JobMetrics
{
    private sealed record Call(string Name, long Start);
    private static Call? active;
    private static long decoded, inferred, encoded, audio, saved, frame, block;
    private static string stage = "";
    private static string job = "";
    internal static void Reset(string title)
    {
        decoded = inferred = encoded = audio = saved = frame = block = 0;
        job = title;
        stage = "准备中";
        active = null;
    }
    internal static void Stage(string value)
    {
        if (Interlocked.Exchange(ref stage, value) != value) StageChanged?.Invoke();
    }
    internal static Action? StageChanged;
    internal static void Frame(int value) { Interlocked.Exchange(ref frame, value); Interlocked.Exchange(ref block, 0); }
    internal static void Decoded() => Interlocked.Increment(ref decoded);
    internal static void Encoded() => Interlocked.Increment(ref encoded);
    internal static void Audio() => Interlocked.Increment(ref audio);
    internal static void Saved(int bytes) => Interlocked.Add(ref saved, bytes);

    internal static T Infer<T>(string backend, int width, int height, Func<T> run)
    {
        var call = new Call($"{backend} {width}×{height} 帧/图{Interlocked.Read(ref frame)} 块/调用{Interlocked.Increment(ref block)}", Environment.TickCount64);
        Volatile.Write(ref active, call);
        try
        {
            var value = run();
            Interlocked.Increment(ref inferred);
            return value;
        }
        finally { Interlocked.CompareExchange(ref active, null, call); }
    }
    internal static string Snapshot(bool detail)
    {
        var call = Volatile.Read(ref active);
        long age = call == null ? 0 : (Environment.TickCount64 - call.Start) / 1000;
        string state = call == null ? Volatile.Read(ref stage)
            : $"{(age >= 15 ? "正在等待推理返回" : "推理中")} {call.Name} {age}s";
        if (!detail) return state + $" 解{Interlocked.Read(ref decoded)} 编{Interlocked.Read(ref encoded)} 写{Interlocked.Read(ref saved) >> 20}MiB";
        return $"{job} {state} nativeStart={call?.Start} decoded={Interlocked.Read(ref decoded)} inferred={Interlocked.Read(ref inferred)} encoded={Interlocked.Read(ref encoded)} audio={Interlocked.Read(ref audio)} savedBytes={Interlocked.Read(ref saved)}";
    }
}
