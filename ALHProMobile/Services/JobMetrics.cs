#nullable enable
using System;
using System.Threading;

namespace ALHProMobile.Services;

// One active job. Readers never acquire an inference or codec lock.
internal static class JobMetrics
{
    private sealed record Call(string Name, long Start);
    private sealed record Video(string Output, long Start, long Paused, long InitialFrames, long TotalFrames);
    private sealed record Batch(long Start, long Paused, int Total);
    private static Video? video;
    private static Batch? batch;
    private static int batchDone;
    // Publish current and total together, including on 32-bit Android.
    private static long tile;
    private sealed record PhotoTiming(long Tile, double CompletedMs);
    private static PhotoTiming? photoTiming;

    internal readonly record struct ExportStats(string Output, string Speed, string Tile);

    internal static void BeginVideo(double fps, long now, long pausedMs, long totalFrames = 0)
    {
        string output = double.IsFinite(fps) && fps > 0 ? FormattableString.Invariant($"输出 {fps:0.###} fps") : "";
        Volatile.Write(ref video, new Video(output, now, pausedMs, Interlocked.Read(ref encoded), Math.Max(0, totalFrames)));
        SetTile(0, 0);
    }

    internal static void BeginBatch(int total, long now, long pausedMs)
    {
        Volatile.Write(ref batch, total > 0 ? new Batch(now, pausedMs, total) : null);
        Interlocked.Exchange(ref batchDone, 0);
        SetTile(0, 0);
    }

    internal static void StepBatch(int completed)
    {
        Interlocked.Exchange(ref batchDone, Math.Max(0, completed));
    }

    internal static void EndBatch()
    {
        Volatile.Write(ref batch, null);
        Interlocked.Exchange(ref batchDone, 0);
        SetTile(0, 0);
    }

    internal static void EndVideo()
    {
        Volatile.Write(ref video, null);
        Volatile.Write(ref hint, "");
        SetTile(0, 0);
    }

    internal static void SetTile(int current, int total, double completedMs = 0)
    {
        long next = current > 0 && total > 0 ? ((long)total << 32) | (uint)Math.Min(current, total) : 0;
        if (next == 0 || completedMs > 0)
            Volatile.Write(ref photoTiming, next != 0 && current > 1 && double.IsFinite(completedMs)
                ? new PhotoTiming(next, completedMs) : null);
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

    internal static string FormatEta(double remainMs)
    {
        if (!double.IsFinite(remainMs) || remainMs <= 0) return "";
        if (remainMs < 10_000) return "预计剩余 <10 秒";
        if (remainMs < 60_000) return $"预计剩余 {(int)Math.Ceiling(remainMs / 1000.0)} 秒";
        if (remainMs < 3_600_000)
        {
            int totalSec = (int)Math.Round(remainMs / 1000.0);
            if (totalSec < 3600)
            {
                int m = totalSec / 60;
                int s = totalSec % 60;
                return s == 0 ? $"预计剩余 {m} 分" : $"预计剩余 {m} 分 {s} 秒";
            }
        }
        int totalMin = (int)Math.Round(remainMs / 60_000.0);
        int h = totalMin / 60;
        int remM = totalMin % 60;
        if (h > 99) return "预计剩余 >99 小时";
        return remM == 0 ? $"预计剩余 {h} 小时" : $"预计剩余 {h} 小时 {remM} 分";
    }

    internal static string EstimateEta(long now, long pausedMs)
    {
        var clip = Volatile.Read(ref video);
        if (clip != null && clip.TotalFrames > 0)
        {
            long elapsed = now - clip.Start - Math.Max(0, pausedMs - clip.Paused);
            long done = Interlocked.Read(ref encoded) - clip.InitialFrames;
            if (done > 0 && done < clip.TotalFrames && ((done >= 2 && elapsed >= 2000) || (done >= 1 && elapsed >= 4000)))
                return FormatEta((double)(clip.TotalFrames - done) * elapsed / done);
            return "";
        }
        var b = Volatile.Read(ref batch);
        if (clip == null && b != null && b.Total > 0)
        {
            long elapsed = now - b.Start - Math.Max(0, pausedMs - b.Paused);
            int done = Volatile.Read(ref batchDone);
            if (elapsed < 2000 || done >= b.Total) return "";
            long tv = Interlocked.Read(ref tile);
            uint curT = (uint)tv;
            long totT = tv >> 32;
            // A native call may still finish while paused. The per-tile clock
            // excludes model startup and idle waits but retains that useful work.
            if (b.Total == 1 && curT > 1 && Volatile.Read(ref photoTiming) is { } sample && sample.Tile == tv)
                return FormatEta((totT - curT + 1) * sample.CompletedMs / (curT - 1));
            double frac = done;
            if (curT > 0 && totT > 1)
                // SetTile records the tile about to start. It can take seconds on a large photo.
                frac += (curT - 1.0) / totT;
            if ((done >= 1 || (b.Total == 1 && curT >= 2 && totT > 1)) && frac > 0 && frac < b.Total)
                return FormatEta((b.Total - frac) * elapsed / frac);
        }
        return "";
    }

    private static Call? active;
    private static long decoded, inferred, encoded, audio, saved, frame, block;
    private static long cpuCalls, gpuCalls, npuCalls, failedCalls, inferMs, maxInferMs;
    private static string stage = "";
    private static string job = "";
    private static string hint = "";
    private static string device = "";
    internal static string CurrentHint => Volatile.Read(ref hint);
    internal static void SetHint(string value) => Volatile.Write(ref hint, value ?? "");

    internal static string? SlowPhotoAdvice(bool plus, int tiles, int calls, double inferenceMs)
    {
        if (!plus || tiles < 4 || calls < 3 || calls >= tiles || !double.IsFinite(inferenceMs)) return null;
        double perTile = inferenceMs / calls;
        if (perTile * tiles < 60_000) return null;
        return $"超高清共 {tiles} 块，平均推理 {perTile:0} 毫秒/块。如需加快处理，可停止后切换到「通用」。";
    }
    internal static string CurrentDevice => Volatile.Read(ref device);
    internal static void SetDevice(string value)
    {
        string normalized = value is "NPU" or "GPU" or "CPU" ? value : "";
        if (Interlocked.Exchange(ref device, normalized) != normalized)
            StageChanged?.Invoke();
    }

    internal static string? SlowFrameAdvice(long frameMs, int frameIndex, int totalFrames, bool upscale)
    {
        if (frameIndex is < 1 or > 2 || totalFrames < 60) return null;
        // 第 1 帧可能包含首次建网/着色器编译预热，使用更高阈值减少误报；第 2 帧起反映稳态耗时。
        long threshold = frameIndex == 1 ? 20_000 : 8_000;
        if (frameMs < threshold) return null;
        string sec = FormattableString.Invariant($"{frameMs / 1000.0:0.#}");
        return upscale
            ? $"当前每帧实测约 {sec} 秒，处理耗时较长；如需提速可停止后换用轻量模型或 2× 倍率。"
            : $"当前帧对实测约 {sec} 秒，处理耗时较长；如需提速可停止后调低质量或倍率。";
    }

    internal static void Reset(string title)
    {
        EndVideo();
        EndBatch();
        decoded = inferred = encoded = audio = saved = frame = block = 0;
        cpuCalls = gpuCalls = npuCalls = failedCalls = inferMs = maxInferMs = 0;
        job = title;
        stage = "准备中";
        hint = "";
        Volatile.Write(ref device, "");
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

    // Android elapsedRealtime includes deep sleep; uptimeMillis does not.
    // A late callback by itself cannot identify a particular OEM restriction.
    // A delayed timer alone is not evidence of sleep. Compare Android's two
    // monotonic clocks, and never cycle the lock during a user pause.
    internal const int SleepRetryMs = 300_000;
    internal static bool ShouldRenewLock(long elapsedMs, long awakeMs, bool interrupted, long sinceRetryMs) =>
        !interrupted && sinceRetryMs >= SleepRetryMs && awakeMs >= 0 &&
        elapsedMs >= awakeMs && elapsedMs - awakeMs >= 5000;

    internal static int NotificationInterval(bool foreground, bool control, int percent) =>
        foreground || control || percent >= 99 ? 1000 : 4000;

    internal static string? HeartbeatGap(long elapsedMs, long awakeMs, bool paused)
    {
        if (paused || awakeMs < 0 || elapsedMs < awakeMs) return null;
        long sleep = elapsedMs - awakeMs;
        if (sleep >= 5000)
            return $"[调度] 心跳间隔 {elapsedMs / 1000.0:0.#} 秒，设备休眠约 {sleep / 1000.0:0.#} 秒。长任务可在设置中检查后台高耗电权限。";
        return elapsedMs >= 45000
            ? $"[调度] 心跳间隔 {elapsedMs / 1000.0:0.#} 秒，设备休眠不足 5 秒，请结合前后台状态与推理计数排查。"
            : null;
    }

    internal static T Infer<T>(string backend, int width, int height, Func<T> run)
    {
        bool isNpu = backend.Contains("NPU", StringComparison.Ordinal);
        bool isGpu = !isNpu && backend.Contains("Vulkan", StringComparison.Ordinal);
        SetDevice(isNpu ? "NPU" : isGpu ? "GPU" : "CPU");
        var call = new Call($"{backend} {width}×{height} 帧/图{Interlocked.Read(ref frame)} 块/调用{Interlocked.Increment(ref block)}", Environment.TickCount64);
        Volatile.Write(ref active, call);
        try
        {
            var value = run();
            Interlocked.Increment(ref inferred);
            return value;
        }
        catch
        {
            Interlocked.Increment(ref failedCalls);
            throw;
        }
        finally
        {
            long ms = Math.Max(0, Environment.TickCount64 - call.Start);
            if (isNpu) Interlocked.Increment(ref npuCalls);
            else if (isGpu) Interlocked.Increment(ref gpuCalls);
            else Interlocked.Increment(ref cpuCalls);
            Interlocked.Add(ref inferMs, ms);
            long old;
            while (ms > (old = Interlocked.Read(ref maxInferMs)) &&
                   Interlocked.CompareExchange(ref maxInferMs, ms, old) != old) { }
            Interlocked.CompareExchange(ref active, null, call);
        }
    }
    // The queue batches notifications. Read the current unit for the live panel
    // without sending a notification or copying the batch on every frame.
    internal static string LiveFrameMessage(string message, string stage, int current, int total)
    {
        if (stage != "运动模糊" || current <= 0 || total <= 0) return message;
        const string label = "运动模糊 第";
        int start = message.IndexOf(label, StringComparison.Ordinal);
        if (start < 0 || !message.EndsWith("帧", StringComparison.Ordinal)) return message;
        return $"{message[..start]}{label}{current}帧/共{total}帧";
    }

    internal static string ProgressText(string message, bool stopping, bool paused = false)
    {
        var call = Volatile.Read(ref active);
        long age = call == null ? 0 : (Environment.TickCount64 - call.Start) / 1000;
        string? processor = call?.Name switch
        {
            string n when n.StartsWith("超分 NPU", StringComparison.Ordinal) => "NPU",
            string n when n.StartsWith("超分 Vulkan", StringComparison.Ordinal) => "GPU",
            string n when n.StartsWith("超分 CPU", StringComparison.Ordinal) => "CPU",
            _ => null
        };
        return DescribeWait(message, stopping, processor, age, paused);
    }

    internal static string DescribeWait(string message, bool stopping, string? device, long seconds, bool paused = false)
    {
        if (paused && !stopping)
            return device == null ? "已暂停，点「继续」恢复处理" : $"已请求暂停，等待当前 {device} 分块完成（{seconds} 秒）";
        if (device == null || seconds < 4) return stopping ? "正在停止…" : message;
        return stopping ? $"已请求停止，等待当前 {device} 分块返回（{seconds} 秒）"
                        : $"{message} · {device} 已计算 {seconds} 秒";
    }

    internal static string Snapshot(bool detail)
    {
        var call = Volatile.Read(ref active);
        long age = call == null ? 0 : (Environment.TickCount64 - call.Start) / 1000;
        string state = call == null ? Volatile.Read(ref stage)
            : $"{(age >= 15 ? "正在等待推理返回" : "推理中")} {call.Name} {age}s";
        if (!detail) return state + $" 解{Interlocked.Read(ref decoded)} 编{Interlocked.Read(ref encoded)} 写{Interlocked.Read(ref saved) >> 20}MiB";
        return $"{state} decoded={Interlocked.Read(ref decoded)} inferred={Interlocked.Read(ref inferred)} encoded={Interlocked.Read(ref encoded)} audio={Interlocked.Read(ref audio)} savedBytes={Interlocked.Read(ref saved)}";
    }

    // Counts include validation and timing probes. They do not represent video frames.
    internal static string FrameSample(string stage, long index, long ms, bool reused, int omittedLogs) =>
        $"[{stage}] 第 {index} 帧，耗时 {ms} ms，复用结果 {(reused ? "是" : "否")}" +
        (omittedLogs > 0 ? $"，期间省略 {omittedLogs} 条逐帧日志" : "");

    internal static string InferenceSummary()
    {
        long cpu = Interlocked.Read(ref cpuCalls), gpu = Interlocked.Read(ref gpuCalls);
        long npu = Interlocked.Read(ref npuCalls);
        long total = Interlocked.Read(ref inferMs), count = cpu + gpu + npu;
        return $"[推理统计] 含校验与测速，CPU {cpu} 次，GPU {gpu} 次，NPU {npu} 次，异常 {Interlocked.Read(ref failedCalls)} 次，累计 {total} ms，平均 {(count == 0 ? 0 : (double)total / count):0.0} ms，最长 {Interlocked.Read(ref maxInferMs)} ms";
    }
}
