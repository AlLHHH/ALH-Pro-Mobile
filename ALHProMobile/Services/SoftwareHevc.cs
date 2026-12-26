#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Android.Media;
using Java.Nio;
using Microsoft.Win32.SafeHandles;

namespace ALHProMobile.Services;

// Synchronous I420 encoder, one access unit per input, no frame reordering.
// The platform muxer is shared with MediaCodec so MP4 timestamps, audio and
// orientation are the same regardless of which encoder accepted the geometry.
internal sealed class SoftwareHevc : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Library = "alhhevc";
    [DllImport(Library)] private static extern int alh_hevc_api();
    [DllImport(Library)] private static extern IntPtr alh_hevc_open(
        int w, int h, int fps, int qp, int workers, int hd, int full, out IntPtr headers, out int length);
    [DllImport(Library)] private static extern unsafe int alh_hevc_encode(
        SoftwareHevc writer, byte* input, int length, out IntPtr data, out int key);
    [DllImport(Library)] private static extern void alh_hevc_close(IntPtr encoder);

    private static readonly Lazy<bool> Ready = new(() =>
    {
        try { return alh_hevc_api() == 1; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            AppDebug.LogD("未能载入 HEVC 软件编码器 " + ex.Message);
            return false;
        }
    });
    internal static bool Available => Ready.Value;
    private ByteBuffer? output;

    internal SoftwareHevc(int width, int height, int fps, int quality, bool hd, bool full,
        out byte[] headers) : base(true)
    {
        int qp = VideoExportQuality.SoftwareQp(quality);
        int workers = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);
        SetHandle(alh_hevc_open(width, height, fps, qp, workers, hd ? 1 : 0, full ? 1 : 0, out var ptr, out int size));
        try
        {
            if (IsInvalid || ptr == IntPtr.Zero || size <= 0 || size > 1024 * 1024)
                throw new InvalidOperationException($"无法启动 {width}×{height} HEVC 软件编码");
            headers = new byte[size];
            Marshal.Copy(ptr, headers, 0, size);
            AppDebug.Log($"使用 HEVC 软件编码，保留 {width}×{height}，QP {qp}，{workers} 线程");
        }
        catch { Dispose(); throw; }
    }

    internal unsafe void Write(byte[] planes, long pts, MediaMuxer muxer, int track,
        MediaCodec.BufferInfo info, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int length, key;
        IntPtr data;
        fixed (byte* ptr = planes)
            length = alh_hevc_encode(this, ptr, planes.Length, out data, out key);
        ct.ThrowIfCancellationRequested();
        if (length <= 0 || data == IntPtr.Zero)
            throw new InvalidOperationException("HEVC 软件编码没有返回完整画面");
        if (output == null || output.Capacity() < length)
        {
            var replacement = ByteBuffer.AllocateDirect(Math.Max(length, 65536))
                ?? throw new OutOfMemoryException("无法分配编码缓冲");
            output?.Dispose();
            output = replacement;
        }
        output.Clear();
        var address = output.GetDirectBufferAddress();
        if (address == IntPtr.Zero) throw new InvalidOperationException("无法访问编码缓冲");
        new ReadOnlySpan<byte>((void*)data, length).CopyTo(new Span<byte>((void*)address, length));
        output.Limit(length);
        info.Set(0, length, pts, key != 0 ? (MediaCodecBufferFlags)1 : MediaCodecBufferFlags.None);
        muxer.WriteSampleData(track, output, info);
        JobMetrics.Encoded();
        GC.KeepAlive(this);
    }

    protected override void Dispose(bool disposing)
    {
        try { if (disposing) Interlocked.Exchange(ref output, null)?.Dispose(); }
        finally { base.Dispose(disposing); }
    }

    protected override bool ReleaseHandle()
    {
        alh_hevc_close(handle);
        return true;
    }
}
