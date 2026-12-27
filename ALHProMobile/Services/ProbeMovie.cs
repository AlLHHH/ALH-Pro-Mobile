using System;
using System.IO;
using Android.Media;

namespace ALHProMobile.Services;

// Only synthetic frames are written here. Never reopen or truncate the user's
// output to test an encoder. Dispose covers cancellation and failed candidates.
internal sealed class ProbeMovie : IDisposable
{
    internal string Path { get; } = System.IO.Path.Combine(
        Android.App.Application.Context.CacheDir!.AbsolutePath, $"alh-probe-{Guid.NewGuid():N}.mp4");
    private MediaMuxer? muxer;
    private int track = -1;

    internal void Start(MediaFormat format)
    {
        if (muxer != null) throw new InvalidDataException("编码试片格式发生变化");
        muxer = new MediaMuxer(Path, MuxerOutputType.Mpeg4);
        track = muxer.AddTrack(format);
        muxer.Start();
    }

    internal void Append(MediaCodec codec, int index, MediaCodec.BufferInfo info)
    {
        using var output = codec.GetOutputBuffer(index) ?? throw new IOException("缺少试片编码输出");
        if (muxer == null || track < 0 || info.Offset < 0 || (long)info.Offset + info.Size > output.Capacity())
            throw new InvalidDataException("编码试片数据无效");
        muxer.WriteSampleData(track, output, info);
    }

    internal void Finish()
    {
        if (muxer == null) throw new InvalidDataException("编码试片为空");
        muxer.Stop();
        Release();
    }

    private void Release()
    {
        using var current = muxer;
        muxer = null;
        current?.Release();
    }

    public void Dispose()
    {
        try { Release(); } catch { }
        try { File.Delete(Path); }
        catch (Exception ex) { AppDebug.LogD($"清理试片失败 {ex.Message}"); }
    }
}
