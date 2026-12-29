using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ALHProMobile.Services;

/// <summary>
/// rife.cpp (librife.so): RIFE 4.25-lite on its own Vulkan kernels. It reads and writes the pixels of the bitmaps
/// directly, in their full size. One instance is for one size; the caller serializes the calls.
/// </summary>
internal sealed class RifeCppEngine : IDisposable
{
    internal const string ModelAsset = "models/video/rife-4.25.lite-exits.gguf";
    private const string Lib = "rife";
    private const int Full8Bit = 8, OrderRgba = 2, OrderBgra = 4;

    // rife.h, version 0.2
    [StructLayout(LayoutKind.Sequential)]
    private struct Video
    {
        public int Width, Height, Bits, SubsampleX, SubsampleY, Rgb, GivenWidth, GivenHeight, Order;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Frame
    {
        public ulong Id;
        public nint Plane0, Plane1, Plane2;
        public nint Stride0, Stride1, Stride2;
        public int FullRange, ChromaLocation;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Output
    {
        public nint Plane0, Plane1, Plane2;
        public nint Stride0, Stride1, Stride2;
        public double Milliseconds;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public nint Model;
        public int Gpu, NetworkHeight, Realtime;
        public nint Cache;
        public int GpuMegahertz, Off;
        public nint OutputFilter, Arithmetic, Backend;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Wish
    {
        public int Level, Stays;
    }

    [DllImport(Lib)] private static extern nint rife_version();
    [DllImport(Lib)] private static extern nint rife_error();
    [DllImport(Lib)] private static extern int rife_gpu_count();
    [DllImport(Lib)] private static extern int rife_best_gpu();
    [DllImport(Lib)] private static extern nint rife_gpu_name(int gpu);
    [DllImport(Lib)] private static extern nint rife_open(in Options options, in Video video);
    [DllImport(Lib)] private static extern void rife_close(nint rife);
    [DllImport(Lib)] private static extern Wish rife_find_level(nint rife, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] private static extern int rife_interpolate(nint rife, in Frame a, in Frame b, float t, int level, ref Output output);

    // The library exists for 64-bit ARM and Android 10. No driver is touched to answer this.
    internal static bool Supported =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 && OperatingSystem.IsAndroidVersionAtLeast(29);

    private readonly ConditionalWeakTable<object, object> _ids = new();
    private readonly int _level;
    private ulong _lastId;
    private nint _rife;

    internal int Width { get; }
    internal int Height { get; }
    internal SKColorType ColorType { get; }
    internal bool Fast { get; }
    internal string Gpu { get; }

    internal RifeCppEngine(string model, string cache, int width, int height, SKColorType colorType, bool fast)
    {
        string version = Text(rife_version());
        if (!version.StartsWith("0.2.", StringComparison.Ordinal))
            throw new InvalidOperationException($"rife.cpp {version} is not 0.2");
        int gpu = rife_gpu_count() > 0 ? rife_best_gpu() : -1;
        if (gpu < 0) throw new InvalidOperationException("rife.cpp: no GPU runs it: " + Text(rife_error()));
        (Width, Height, ColorType, Fast) = (width, height, colorType, fast);
        Gpu = Text(rife_gpu_name(gpu));

        var video = new Video { Width = width, Height = height, Bits = Full8Bit, Rgb = 1, Order = colorType == SKColorType.Rgba8888 ? OrderRgba : OrderBgra };
        nint modelText = Marshal.StringToCoTaskMemUTF8(model), cacheText = Marshal.StringToCoTaskMemUTF8(cache);
        try
        {
            _rife = rife_open(new Options { Model = modelText, Gpu = gpu, Cache = cacheText }, video);
        }
        finally
        {
            Marshal.FreeCoTaskMem(modelText);
            Marshal.FreeCoTaskMem(cacheText);
        }
        if (_rife == 0) throw new InvalidOperationException("rife.cpp: " + Text(rife_error()));
        _level = rife_find_level(_rife, fast ? "smooth" : "quality").Level;
    }

    internal bool Fits(SKBitmap a, bool fast) =>
        a.Width == Width && a.Height == Height && a.ColorType == ColorType && Fast == fast;

    /// <param name="pair">Tells which pictures are the same as before; those stay on the GPU.</param>
    internal SKBitmap Interpolate(SKBitmap a, SKBitmap b, float time, RifeInputPair? pair)
    {
        ObjectDisposedException.ThrowIf(_rife == 0, this);
        if (b.Width != Width || b.Height != Height || b.ColorType != ColorType)
            throw new InvalidOperationException("rife.cpp: the two pictures differ in size or format");
        var result = new SKBitmap(new SKImageInfo(Width, Height, ColorType, SKAlphaType.Opaque));
        var output = new Output { Plane0 = result.GetPixels(), Stride0 = result.RowBytes };
        int status = rife_interpolate(_rife, Given(a, pair?.Left), Given(b, pair?.Right), time, _level, ref output);
        GC.KeepAlive(a);
        GC.KeepAlive(b);
        if (status == 0) return result;
        result.Dispose();
        throw new InvalidOperationException("rife.cpp: " + Text(rife_error()));
    }

    private Frame Given(SKBitmap bitmap, object? identity)
    {
        ulong id = identity == null ? ++_lastId : (ulong)_ids.GetValue(identity, _ => ++_lastId);
        return new Frame { Id = id, Plane0 = bitmap.GetPixels(), Stride0 = bitmap.RowBytes, FullRange = 1 };
    }

    public void Dispose()
    {
        if (_rife != 0) rife_close(_rife);
        _rife = 0;
    }

    private static string Text(nint text) => Marshal.PtrToStringUTF8(text) ?? "";
}
