using System;
using System.Threading;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

// A stuck native driver cannot safely be released from a timer callback.
// Mark only calls still active after 12s. A normal (even slow) return clears
// the mark. If the process was killed mid-call, bypass this model on the next
// automatic run instead of looping back into the failing driver.
internal sealed class UpscaleGpuWatch : IDisposable
{
    readonly string key;
    readonly Timer timer;
    readonly object gate = new();
    bool ended, marked;
    static string Key(string model) => "upscale_pending_gpu_" + model;

    // A normal return of another concurrent call must not erase a real failure.
    static string FailureKey(string model) => "upscale_failed_gpu_" + model;

    internal static void RememberFailure(string model)
    {
        try { Preferences.Default.Set(FailureKey(model), DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
        catch (Exception) { }
    }

    internal static bool Recover(string model)
    {
        bool interrupted = Consume(Key(model));
        return Consume(FailureKey(model)) || interrupted;
    }

    static bool Consume(string key)
    {
        try
        {
            var value = Preferences.Default.Get(key, 0L);
            if (value == 0) return false;
            Preferences.Default.Remove(key);
            return AdrenoTilePolicy.Interrupted(value, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        catch (Exception) { return false; }
    }

    internal UpscaleGpuWatch(string model)
    {
        key = Key(model);
        timer = new Timer(Mark, null, 12000, Timeout.Infinite);
    }

    void Mark(object? _)
    {
        lock (gate)
        {
            if (ended) return;
            try
            {
                Preferences.Default.Set(key, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                marked = true;
            }
            catch (Exception) { }
        }
        AppDebug.Log("超分 GPU 单次调用超过 12 秒，等待驱动返回。若本次异常退出，下次自动模式会为该模型尝试 CPU。");
    }

    public void Dispose()
    {
        timer.Dispose();
        lock (gate)
        {
            ended = true;
            if (marked)
            {
                try { Preferences.Default.Remove(key); }
                catch (Exception) { }
            }
        }
    }
}
