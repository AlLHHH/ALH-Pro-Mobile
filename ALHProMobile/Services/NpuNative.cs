#nullable enable
using System;
using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

internal static class NpuNative
{
    private const string Lib = "alhnpu";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint alh_npu_build_tag();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int alh_npu_probe(string nativeLibDir, byte[] infoBuf, int infoCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int alh_npu_probe_ex(string nativeLibDir, out int outKind, byte[] infoBuf, int infoCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint alh_npu_session_create(
        string nativeLibDir,
        string onnxPath,
        string ctxCachePath,
        int perfMode,
        byte[] errBuf,
        int errCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint alh_npu_session_create_ex(
        int backendKind,
        string nativeLibDir,
        string modelPath,
        string cachePath,
        int perfMode,
        byte[] errBuf,
        int errCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int alh_npu_session_run(
        nint handle,
        float[] inputNchw,
        int inW,
        int inH,
        int inC,
        float[] outputNchw,
        int outCapFloats,
        out int outW,
        out int outH,
        out int outC,
        byte[] errBuf,
        int errCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int alh_npu_session_run_nhwc(
        nint handle,
        float[] inputNhwc,
        int inW,
        int inH,
        int inC,
        float[] outputNhwc,
        int outCapFloats,
        out int outW,
        out int outH,
        out int outC,
        byte[] errBuf,
        int errCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alh_npu_session_destroy(nint handle);
}
