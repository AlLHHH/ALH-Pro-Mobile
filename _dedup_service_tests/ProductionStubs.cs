// Minimal stubs so the real production AlhFlowService.cs can be linked and compiled on the
// Windows test host without Android/MAUI/native dependencies. Nothing here is shipped.
using SkiaSharp;

namespace ALHProMobile.Services
{
    public static class MemoryGuard
    {
        public static bool TrimRequested { get; set; }
    }

    internal static class StubLog
    {
        public static readonly List<string> Lines = new();
        public static void Clear() => Lines.Clear();
    }

    public static class AppDebug
    {
        public static void Log(string? s) { if (s != null) StubLog.Lines.Add(s); }
        public static void LogD(string? s) { if (s != null) StubLog.Lines.Add(s); }
        public static void LogAction(string? s) { }
        public static void LogException(string? s, Exception ex, int depth = 1) { }
        public static string FailText(Exception ex) => ex.GetType().Name + ": " + ex.Message;
        public static string SizeText(long bytes) => bytes + "B";
    }

    public static class AppSettings
    {
        public static int InterpEngine { get; set; }
        public static int AlhTier { get; set; } = 1;
    }

    public static class DeviceCapabilities
    {
        public static int AlhThreads => 4;
    }

    public static class NativeProbe
    {
        public static bool HasAlh => true;
        public static string Abi => "test";
        public static void RequireAlh() { }
    }

    public static class MediaFrameIO
    {
        public static byte[] SkiaToPlanar420(SKBitmap bmp, byte[]? reuse)
        {
            int size = bmp.Width * bmp.Height * 3 / 2;
            return (reuse != null && reuse.Length == size) ? reuse : new byte[size];
        }

        public static void PlanarToBgra(byte[] yuv, int off, SKBitmap bmp, int w, int h) { }
        public static void SaveFrame(SKBitmap bmp, string path) { }
    }
}
