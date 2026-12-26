#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Android.OS;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

internal sealed class NpuNet : IDisposable
{
    private readonly object _runLock = new();
    private readonly byte[] _runError = new byte[512];
    private nint _handle;
    private readonly int _inW;
    private readonly int _inH;
    private int _expectedOutW;
    private int _expectedOutH;
    private int _expectedOutC;
    private float[]? _outBuf;
    private readonly string _label;
    private readonly NpuRuntimeKind _kind;

    public string Note { get; }
    public int InputWidth => _inW;
    public int InputHeight => _inH;
    public NpuRuntimeKind Kind => _kind;
    public bool SupportsNhwc => NpuPolicy.PrefersNhwc(_kind);

    private NpuNet(nint handle, NpuRuntimeKind kind, int inW, int inH, int outW, int outH, int outC, string label, string note)
    {
        _handle = handle;
        _kind = kind;
        _inW = inW;
        _inH = inH;
        _expectedOutW = outW;
        _expectedOutH = outH;
        _expectedOutC = outC;
        _label = label;
        Note = note;
    }

    public static string? BuildTag()
    {
        try
        {
            if (!NativeProbe.HasNpuBridge) return null;
            nint ptr = NpuNative.alh_npu_build_tag();
            return ptr == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(ptr);
        }
        catch
        {
            return null;
        }
    }

    public static NpuNet Create(string paramPath, string binPath, int tileW, int tileH, bool video, string modelTag, int perfGear = 2, int nativeScale = 4)
    {
        if (nativeScale is < 1 or > 4 || tileW <= 0 || tileH <= 0 ||
            tileW > int.MaxValue / 3 / tileH / nativeScale / nativeScale)
            throw new ArgumentOutOfRangeException(nameof(tileW));
        string nativeDir = NativeProbe.NativeLibraryDir;
        if (string.IsNullOrEmpty(nativeDir))
            throw new InvalidOperationException("nativeLibraryDir 为空，无法加载 NPU 运行时");

        NpuRuntimeKind kind = NativeProbe.ActiveNpuKind;
        if (kind == NpuRuntimeKind.None)
            throw new InvalidOperationException("当前设备无可用硬件 NPU 运行时");

        string label = NpuPolicy.RuntimeLabel(kind);
        string cacheDir = Path.Combine(FileSystem.AppDataDirectory, "npu_cache");
        Directory.CreateDirectory(cacheDir);
        string cacheKey = ComputeCacheKey(kind, paramPath, binPath, tileW, tileH, modelTag);
        int perfMode = NpuPolicy.EncodePerfMode(video, perfGear);

        NpuNet net = kind switch
        {
            NpuRuntimeKind.QualcommQnnHtp => CreateQnnSession(kind, label, nativeDir, cacheDir, cacheKey, paramPath, binPath, tileW, tileH, perfMode),
            NpuRuntimeKind.MediaTekLiteRt or NpuRuntimeKind.GoogleTensorLiteRt => CreateLiteRtSession(kind, label, nativeDir, cacheDir, cacheKey, paramPath, binPath, tileW, tileH, perfMode),
            NpuRuntimeKind.AndroidNnapiAccelerator => CreateNnapiSession(kind, label, nativeDir, cacheDir, cacheKey, paramPath, binPath, tileW, tileH, perfMode),
            _ => throw new InvalidOperationException($"不支持的 NPU 后端: {kind}")
        };
        // Cached graphs skip conversion. Use the graph's native scale as an
        // upper bound until the first call reports the exact cropped shape.
        if (net._expectedOutW == 0 || net._expectedOutH == 0)
        {
            net._expectedOutW = tileW * nativeScale;
            net._expectedOutH = tileH * nativeScale;
        }
        return net;
    }

    private static NpuNet CreateQnnSession(NpuRuntimeKind kind, string label, string nativeDir, string cacheDir, string cacheKey,
        string paramPath, string binPath, int tileW, int tileH, int perfMode)
    {
        string ctxPath = Path.Combine(cacheDir, $"npu_{cacheKey}.ctx.onnx");
        string tmpOnnx = "";
        int outW = 0, outH = 0, outC = 3;

        try
        {
            bool cacheExists = File.Exists(ctxPath) && new FileInfo(ctxPath).Length > 0;
            if (!cacheExists)
            {
                tmpOnnx = Path.Combine(cacheDir, $"npu_{cacheKey}.{Guid.NewGuid():N}.tmp.onnx");
                NcnnToOnnxConverter.ConvertToFile(paramPath, binPath, tileW, tileH, tmpOnnx, out outW, out outH, out outC);
            }

            byte[] errBuf = new byte[1024];
            nint handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, tmpOnnx, ctxPath, perfMode, errBuf, errBuf.Length);
            if (handle == IntPtr.Zero && cacheExists)
            {
                // Native QNN invalidates the broken context under its own lock.
                cacheExists = false;
                tmpOnnx = Path.Combine(cacheDir, $"npu_{cacheKey}.{Guid.NewGuid():N}.tmp.onnx");
                NcnnToOnnxConverter.ConvertToFile(paramPath, binPath, tileW, tileH, tmpOnnx, out outW, out outH, out outC);
                Array.Clear(errBuf, 0, errBuf.Length);
                handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, tmpOnnx, ctxPath, perfMode, errBuf, errBuf.Length);
            }
            if (handle == IntPtr.Zero)
            {
                string err = ReadUtf8Z(errBuf);
                throw new InvalidOperationException($"{label} 建网失败: " + (err.Length > 0 ? err : "未知错误"));
            }

            string hitTag = cacheExists ? "缓存命中" : "首次编译并缓存";
            return new NpuNet(handle, kind, tileW, tileH, outW, outH, outC, label, $"{label} 静态 {tileW}×{tileH} ({hitTag})");
        }
        finally
        {
            if (tmpOnnx.Length > 0)
            {
                try { if (File.Exists(tmpOnnx)) File.Delete(tmpOnnx); } catch { }
            }
        }
    }

    private static NpuNet CreateLiteRtSession(NpuRuntimeKind kind, string label, string nativeDir, string cacheDir, string cacheKey,
        string paramPath, string binPath, int tileW, int tileH, int perfMode)
    {
        // LiteRtCreateModelFromFile needs the .tflite file on every session open (CompilerCacheDir caches compiled bytecode beside it).
        string tflitePath = Path.Combine(cacheDir, $"npu_{cacheKey}.tflite");
        string litertCacheDir = Path.Combine(cacheDir, "litert_cache");
        Directory.CreateDirectory(litertCacheDir);

        int outW = 0, outH = 0, outC = 3;
        bool modelCached = File.Exists(tflitePath) && new FileInfo(tflitePath).Length > 0;
        if (!modelCached)
        {
            NcnnToTfliteConverter.ConvertToFile(paramPath, binPath, tileW, tileH, tflitePath, out outW, out outH, out outC);
        }

        byte[] errBuf = new byte[1024];
        nint handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, tflitePath, litertCacheDir, perfMode, errBuf, errBuf.Length);
        if (handle == IntPtr.Zero && modelCached)
        {
            // Regenerate corrupted .tflite once and retry.
            modelCached = false;
            NcnnToTfliteConverter.ConvertToFile(paramPath, binPath, tileW, tileH, tflitePath, out outW, out outH, out outC);
            Array.Clear(errBuf, 0, errBuf.Length);
            handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, tflitePath, litertCacheDir, perfMode, errBuf, errBuf.Length);
        }
        if (handle == IntPtr.Zero)
        {
            string err = ReadUtf8Z(errBuf);
            throw new InvalidOperationException($"{label} 建网失败: " + (err.Length > 0 ? err : "未知错误"));
        }

        string hitTag = modelCached ? "缓存命中" : "首次编译并缓存";
        return new NpuNet(handle, kind, tileW, tileH, outW, outH, outC, label, $"{label} 静态 {tileW}×{tileH} ({hitTag})");
    }

    private static NpuNet CreateNnapiSession(NpuRuntimeKind kind, string label, string nativeDir, string cacheDir, string cacheKey,
        string paramPath, string binPath, int tileW, int tileH, int perfMode)
    {
        string onnxPath = Path.Combine(cacheDir, $"npu_{cacheKey}.onnx");
        int outW = 0, outH = 0, outC = 3;
        bool modelCached = File.Exists(onnxPath) && new FileInfo(onnxPath).Length > 0;
        if (!modelCached)
        {
            NcnnToOnnxConverter.ConvertToFile(paramPath, binPath, tileW, tileH, onnxPath, out outW, out outH, out outC);
        }

        byte[] errBuf = new byte[1024];
        nint handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, onnxPath, "", perfMode, errBuf, errBuf.Length);
        if (handle == IntPtr.Zero && modelCached)
        {
            NcnnToOnnxConverter.ConvertToFile(paramPath, binPath, tileW, tileH, onnxPath, out outW, out outH, out outC);
            Array.Clear(errBuf, 0, errBuf.Length);
            handle = NpuNative.alh_npu_session_create_ex((int)kind, nativeDir, onnxPath, "", perfMode, errBuf, errBuf.Length);
        }
        if (handle == IntPtr.Zero)
        {
            string err = ReadUtf8Z(errBuf);
            throw new InvalidOperationException($"{label} 建网失败: " + (err.Length > 0 ? err : "未知错误"));
        }

        return new NpuNet(handle, kind, tileW, tileH, outW, outH, outC, label, $"{label} 静态 {tileW}×{tileH}");
    }

    public float[] Run(float[] nchw, int w, int h, int c, out int outW, out int outH, out int outC, VideoTileBuffer? tileBuffer = null)
        => RunCore(nchw, w, h, c, nhwc: false, out outW, out outH, out outC, tileBuffer);

    public float[] RunNhwc(float[] nhwc, int w, int h, int c, out int outW, out int outH, out int outC, VideoTileBuffer? tileBuffer = null)
    {
        if (!SupportsNhwc)
            throw new InvalidOperationException($"{_label} 不支持 NHWC 直通推理");
        return RunCore(nhwc, w, h, c, nhwc: true, out outW, out outH, out outC, tileBuffer);
    }

    private float[] RunCore(float[] input, int w, int h, int c, bool nhwc, out int outW, out int outH, out int outC, VideoTileBuffer? tileBuffer)
    {
        if (w != _inW || h != _inH || c != 3)
            throw new InvalidOperationException($"NPU 静态图输入不匹配: 传入 {c}×{h}×{w}, 期望 3×{_inH}×{_inW}");
        if (input.Length < checked(w * h * c))
            throw new ArgumentException("NPU 输入缓冲不足", nameof(input));

        lock (_runLock)
        {
            int rw = 0, rh = 0, rc = 0;
            float[] output = JobMetrics.Infer("超分 NPU", w, h, () =>
            {
                nint handle = _handle;
                if (handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(NpuNet));

                int cap = _expectedOutW > 0 && _expectedOutH > 0 && _expectedOutC > 0
                    ? checked(_expectedOutW * _expectedOutH * _expectedOutC)
                    : checked(w * h * 16 * 3);
                // Only the unpublished probe uses session scratch. A renderer
                // owns its output until compositing completes, past _runLock.
                if (tileBuffer != null) _outBuf = null;
                float[] dst = tileBuffer != null ? tileBuffer.Acquire(cap) : (_outBuf is { Length: >= 1 } b && b.Length >= cap ? b : (_outBuf = new float[cap]));
                if (ReferenceEquals(input, dst)) throw new InvalidOperationException("NPU 输入与输出缓冲重叠");
                byte[] errBuf = _runError;
                errBuf[0] = 0;
                int rcCode = nhwc
                    ? NpuNative.alh_npu_session_run_nhwc(handle, input, w, h, c, dst, dst.Length, out rw, out rh, out rc, errBuf, errBuf.Length)
                    : NpuNative.alh_npu_session_run(handle, input, w, h, c, dst, dst.Length, out rw, out rh, out rc, errBuf, errBuf.Length);
                if (rcCode != 0)
                {
                    string err = ReadUtf8Z(errBuf);
                    throw new InvalidOperationException($"{_label} 推理失败({rcCode}): " + (err.Length > 0 ? err : "未知错误"));
                }
                int actualLen = checked(rw * rh * rc);
                if (rw <= 0 || rh <= 0 || rc != 3 || actualLen > dst.Length)
                    throw new InvalidOperationException($"{_label} 输出形状非法: {rw}×{rh}×{rc}");
                _expectedOutW = rw;
                _expectedOutH = rh;
                _expectedOutC = rc;
                if (tileBuffer == null && dst.Length != actualLen)
                {
                    float[] exact = new float[actualLen];
                    Array.Copy(dst, 0, exact, 0, actualLen);
                    _outBuf = exact;
                    return exact;
                }
                return dst;
            });
            outW = rw;
            outH = rh;
            outC = rc;
            return output;
        }
    }

    private static string ComputeCacheKey(NpuRuntimeKind kind, string paramPath, string binPath, int tileW, int tileH, string modelTag)
    {
        string soc = "";
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                soc = (Build.SocManufacturer ?? "") + "/" + (Build.SocModel ?? "");
        }
        catch { }
        string tag = BuildTag() ?? "v2";
        string raw = $"{NpuPolicy.CacheHeader}|{(int)kind}|{tag}|{soc}|{Build.Hardware}|{(int)Build.VERSION.SdkInt}|{modelTag}|{tileW}x{tileH}|{FileFingerprint(paramPath)}|{FileFingerprint(binPath)}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash, 0, 6);
    }

    private static string FileFingerprint(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        }
        catch
        {
            return "0";
        }
    }

    internal static string ReadUtf8Z(byte[] buf)
    {
        int len = Array.IndexOf(buf, (byte)0);
        if (len < 0) len = buf.Length;
        return len == 0 ? "" : Encoding.UTF8.GetString(buf, 0, len);
    }

    public void Dispose()
    {
        nint handle;
        lock (_runLock)
        {
            handle = _handle;
            _handle = IntPtr.Zero;
            _outBuf = null;
        }
        if (handle != IntPtr.Zero)
        {
            try { NpuNative.alh_npu_session_destroy(handle); } catch { }
        }
    }
}

internal sealed class UpscaleNpuWatch : IDisposable
{
    private const string KeyPrefix = "upscale_npu_inflight_";
    private static readonly Dictionary<string, int> Active = new();
    private readonly string _key;
    private bool _disposed;

    public UpscaleNpuWatch(string modelKey)
    {
        _key = KeyPrefix + (modelKey ?? "");
        lock (Active)
        {
            Active.TryGetValue(_key, out int count);
            Active[_key] = count + 1;
            if (count != 0) return;
            try { Preferences.Default.Set(_key, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
            catch { }
        }
    }

    public static bool Recover(string modelKey)
    {
        string key = KeyPrefix + (modelKey ?? "");
        lock (Active)
        {
            if (Active.ContainsKey(key)) return false;
            try
            {
                long since = Preferences.Default.Get(key, 0L);
                if (since <= 0) return false;
                Preferences.Default.Remove(key);
                return NpuPolicy.Interrupted(since, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
            catch { return false; }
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
            try { Preferences.Default.Remove(_key); } catch { }
        }
    }
}
