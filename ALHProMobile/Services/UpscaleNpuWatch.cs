#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

internal sealed class UpscaleNpuWatch : IDisposable
{
    private const string KeyPrefix = "upscale_npu_inflight_";
    internal const string ProbeKey = "driver_probe";
    private const string CrashBlockAtKey = "upscale_npu_crash_block_at";
    private const string CrashBlockVerKey = "upscale_npu_crash_block_ver";
    private const string ResetKey = "upscale_npu_reset_id";
    private static readonly Dictionary<string, int> Active = new();
    private readonly string _key;
    private bool _disposed;

    private static string CurrentVersionStamp()
    {
        try
        {
            return $"{Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString}+{Microsoft.Maui.ApplicationModel.AppInfo.Current.BuildString}";
        }
        catch { return ""; }
    }

    public UpscaleNpuWatch(string modelKey)
    {
        _key = KeyPrefix + (modelKey ?? "");
        lock (Active)
        {
            Active.TryGetValue(_key, out int count);
            Active[_key] = count + 1;
            if (count != 0) return;
            try
            {
                var prefs = Preferences.Default;
                prefs.Set(_key + "_scope", CurrentVersionStamp() + "/" + prefs.Get(ResetKey, ""));
                prefs.Set(_key, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
            catch { }
        }
    }

    internal static bool IsCrashBlocked() => CheckBlocked(ProbeKey, out _);

    private static bool IsCrashBlockedLocked()
    {
        try
        {
            long at = Preferences.Default.Get(CrashBlockAtKey, 0L);
            if (at <= 0) return false;
            string ver = Preferences.Default.Get(CrashBlockVerKey, "");
            if (NpuPolicy.IsCrashBlocked(at, ver, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), CurrentVersionStamp()))
                return true;
            Preferences.Default.Remove(CrashBlockAtKey);
            Preferences.Default.Remove(CrashBlockVerKey);
            return false;
        }
        catch { return false; }
    }

    internal static bool CheckBlocked(string modelKey, out bool newlyRecovered)
    {
        lock (Active)
        {
            // 预热可能早于模型选择。逐一消耗所有遗留记录，以最新的有效中断为准。
            newlyRecovered = RecoverLocked(ProbeKey);
            foreach (string model in NpuPolicy.SupportedModelKeys)
                newlyRecovered |= RecoverLocked(model);
            if (modelKey != ProbeKey && !NpuPolicy.IsSupportedModel(modelKey))
                newlyRecovered |= RecoverLocked(modelKey);
            return newlyRecovered || IsCrashBlockedLocked();
        }
    }

    private static bool RecoverLocked(string modelKey)
    {
        string key = KeyPrefix + modelKey;
        if (Active.ContainsKey(key)) return false;
        try
        {
            var prefs = Preferences.Default;
            long since = prefs.Get(key, 0L);
            if (since <= 0) return false;
            string scope = prefs.Get(key + "_scope", "");
            string reset = prefs.Get(ResetKey, "");
            string version = CurrentVersionStamp();
            bool current = scope.Length == 0 ? reset.Length == 0 : scope == version + "/" + reset;
            bool interrupted = current && NpuPolicy.Interrupted(since, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (interrupted)
            {
                long previous = IsCrashBlockedLocked() ? prefs.Get(CrashBlockAtKey, 0L) : 0L;
                prefs.Set(CrashBlockVerKey, version);
                prefs.Set(CrashBlockAtKey, Math.Max(previous, since));
            }
            prefs.Remove(key);
            prefs.Remove(key + "_scope");
            return interrupted;
        }
        catch { return false; }
    }

    internal static void ClearCrashBlock()
    {
        lock (Active)
        {
            try
            {
                // 不依赖墙钟精度，重置当秒新启动的推理仍受保护。
                string reset = Guid.NewGuid().ToString("N");
                Preferences.Default.Set(ResetKey, reset);
                // 调用方超时后仍可能在驱动内。重置不能让尚在执行的任务失去保护。
                foreach (string key in Active.Keys)
                    Preferences.Default.Set(key + "_scope", CurrentVersionStamp() + "/" + reset);
                Preferences.Default.Remove(CrashBlockAtKey);
                Preferences.Default.Remove(CrashBlockVerKey);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        lock (Active)
        {
            if (_disposed) return;
            _disposed = true;
            int count = Active[_key];
            if (count > 1) { Active[_key] = count - 1; return; }
            Active.Remove(_key);
            try
            {
                Preferences.Default.Remove(_key);
                Preferences.Default.Remove(_key + "_scope");
            }
            catch { }
        }
    }
}
