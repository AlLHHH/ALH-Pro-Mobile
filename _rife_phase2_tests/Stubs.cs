using System;
using System.Collections.Generic;

namespace Java.Lang
{
    public sealed class ClassCastException : Exception { }
}

namespace Microsoft.Maui.Storage
{
    public sealed class FakePreferences
    {
        private readonly Dictionary<string, object> _store = new();

        public bool ContainsKey(string key) => _store.ContainsKey(key);

        public T Get<T>(string key, T defaultValue)
        {
            if (!_store.TryGetValue(key, out object? value)) return defaultValue;
            if (value is T typed) return typed;
            // SharedPreferences rejects a stored value of another type.
            throw new Java.Lang.ClassCastException();
        }

        public void Set<T>(string key, T value) => _store[key] = value!;

        public void Remove(string key) => _store.Remove(key);

        public void Clear() => _store.Clear();
    }

    public static class Preferences
    {
        public static FakePreferences Default { get; } = new();
    }
}

namespace Microsoft.Maui.ApplicationModel
{
    public sealed class FakeAppInfo
    {
        public string VersionString => "1.0.1";
        public string BuildString => "52";
    }

    public static class AppInfo
    {
        public static FakeAppInfo Current { get; } = new();
    }
}

namespace ALHProMobile.Services
{
    public static class NativeProbe
    {
        public static (bool Ready, string Detail) TryGetNpuSnapshot() => (false, "host test");
    }

    public static class UpscaleService
    {
        public const int MaxPhotoModelIndex = 7;
        public static ModelInfo VideoModel(int id) => Current;
        public static int ResetCount;
        public sealed class ModelInfo { public string Label => "通用 general-x4v3"; }
        public static ModelInfo Current { get; } = new();
        public static void ResetSession() => ResetCount++;
    }

    public static class RifeService
    {
        public static int ResetCount;
        public static void ResetSession() => ResetCount++;
    }

    public static class AppDebug
    {
        public static void Log(string msg) { }
        public static void LogD(string msg) { }
        public static void LogAction(string msg) { }
        public static void LogException(string where, Exception ex, int depth = 3) { }
    }

    public sealed class FakeTier
    {
        public int RamMB => 4096;
    }

    public static class DeviceCapabilities
    {
        public static FakeTier Tier { get; } = new();
        public static int NcnnThreads => 4;
        public static int RifeThreads => 4;
        public static string RifeThreadsNote => "test";
        public static int AlhThreads => 4;
        public static int TileInput => 256;
        public static bool CanRunAlhPro => true;
        public static string CoresText(FakeTier tier) => "8 核";
        public static string Describe() => "test-device";
    }

    public static class AlhFlowService
    {
        public static string BuildTag() => "alhift-test";
        public static string TierName(int tier) => "Lite";
        public static string TierHint(int tier) => "hint";
        public static int Threads => 4;
    }

    public static class JobHost
    {
        public static string KeepAliveText => "test";
    }

    public static class NcnnNet
    {
        public static string? WarpBuildTag() => "test-tag";
    }

    public static class AppLinks
    {
    }
}
