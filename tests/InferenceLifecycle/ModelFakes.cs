// Android boundary for testing the actual cache, including file replacement.
namespace Microsoft.Maui.ApplicationModel
{
    internal sealed class AppInfo
    {
        internal static readonly AppInfo Current = new();
        internal string VersionString => "1.0.2";
        internal string BuildString = "68";
    }
}

namespace Microsoft.Maui.Storage
{
    internal static class FileSystem
    {
        internal static string AppDataDirectory;
        internal static string CacheDirectory => Path.Combine(AppDataDirectory, "cache");
        internal static readonly Dictionary<string, byte[]> Assets = new();
        internal static int Copies;
        internal static Task<Stream> OpenAppPackageFileAsync(string asset)
        {
            Copies++;
            return Task.FromResult<Stream>(new MemoryStream(Assets[asset], false));
        }
    }
    internal sealed class Preferences
    {
        internal static readonly Preferences Default = new();
        private readonly Dictionary<string, string> values = new();
        internal string Get(string key, string fallback) => values.GetValueOrDefault(key, fallback);
        internal void Set(string key, string value) => values[key] = value;
        internal void Set(string key, long value) => values[key] = value.ToString();
        internal long Get(string key, long fallback) => values.TryGetValue(key, out var v) ? long.Parse(v) : fallback;
        internal void Remove(string key) => values.Remove(key);
    }
}
