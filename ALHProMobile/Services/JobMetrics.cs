#nullable enable
using System;
using System.Threading;

namespace ALHProMobile.Services;

// One active job. Readers never acquire an inference or codec lock.
internal static class JobMetrics
{
    private sealed record Call(string Name, long Start);
    private sealed record Video(string Output, long Start, long Paused, long InitialFrames);
    private static Video? video;
    // Publish current and total together, including on 32-bit Android.
    private static long tile;

    internal readonly record struct ExportStats(string Output, string Speed, string Tile);

    internal static void BeginVideo(double fps, long now, long pausedMs)
    {
        string output = double.IsFinite(fps) && fps > 0 ? FormattableString.Invariant($"输出 {fps:0.###} fps") : "";
        Volatile.Write(ref video, new Video(output, now, pausedMs, Interlocked.Read(ref encoded)));
        SetTile(0, 0);
    }

    internal static void EndVideo()
    {
        Volatile.Write(ref video, null);
        SetTile(0, 0);
    }

    internal static void SetTile(int current, int total)
    {
        long next = current > 0 && total > 0 ? ((long)total << 32) | (uint)Math.Min(current, total) : 0;
        if (Interlocked.Exchange(ref tile, next) != next && next != 0)
            StageChanged?.Invoke();
    }

    internal static ExportStats Export(long now, long pausedMs)
    {
        var clip = Volatile.Read(ref video);
        long value = Interlocked.Read(ref tile);
        string blocks = value == 0 ? "" : $"分块 {(uint)value}/{value >> 32}";
        if (clip == null) return new ExportStats("", "", blocks);
        long elapsed = now - clip.Start - Math.Max(0, pausedMs - clip.Paused);
        long frames = Interlocked.Read(ref encoded) - clip.InitialFrames;
        string speed = "";
        if (elapsed >= 1000 && frames > 0)
        {
            double fps = frames * 1000.0 / elapsed;
            speed = fps < 0.01 ? "平均 <0.01 帧/秒" : FormattableString.Invariant($"平均 {fps:0.##} 帧/秒");
        }
        return new ExportStats(clip.Output, speed, blocks);
    }

    private static Call? active;
    private static long decoded, inferred, encoded, audio, saved, frame, block;
    private static string stage = "";
    private static string job = "";
    internal static void Reset(string title)
    {
        EndVideo();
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
    internal static string ProgressText(string message, bool stopping)
    {
        var call = Volatile.Read(ref active);
        long age = call == null ? 0 : (Environment.TickCount64 - call.Start) / 1000;
        return DescribeWait(message, stopping, call?.Name.StartsWith("超分 Vulkan", StringComparison.Ordinal) == true, age);
    }

    internal static string DescribeWait(string message, bool stopping, bool gpu, long seconds)
    {
        if (!gpu || seconds < 4) return stopping ? "正在停止…" : message;
        return stopping ? $"已请求停止，等待当前 GPU 分块返回（{seconds} 秒）"
                        : $"超分正在等待 GPU 处理当前分块（{seconds} 秒）";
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
