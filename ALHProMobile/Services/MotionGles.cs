#nullable enable
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Android.Opengl;
using static Android.Opengl.EGL14;
using static Android.Opengl.GLES20;
using static Android.Opengl.GLES30;
using static Android.Opengl.GLES31;

namespace ALHProMobile.Services;

// Private, unshared compute context. Never borrow a Flutter or codec surface.
// All four buffers live for one job. The only full-size transfers per half
// shutter are an I420 upload and an I420 readback.
internal sealed class MotionGles : IMotionDevice
{
    private const string NativeLib = "alhpix";
    private static readonly Lazy<bool> NativeReady = new(ProbeNative);
    private nint nativeHandle;
    private bool useNative;

    private EGLDisplay? display;
    private EGLSurface? surface;
    private EGLContext? context;
    private bool initialized, bound;
    private readonly int[] buffers = new int[4];
    private readonly int size;
    private readonly int[] lengths;
    private const int Target = GlShaderStorageBuffer;

    private static bool ProbeNative()
    {
        try
        {
            if (!NativeLibrary.TryLoad(NativeLib, typeof(MotionGles).Assembly, null, out nint handle) ||
                handle == IntPtr.Zero) return false;
            try
            {
                return NativeLibrary.TryGetExport(handle, "alh_motion_gles_create", out _) &&
                       NativeLibrary.TryGetExport(handle, "alh_motion_gles_sample", out _) &&
                       NativeLibrary.TryGetExport(handle, "alh_motion_gles_destroy", out _);
            }
            finally { NativeLibrary.Free(handle); }
        }
        catch { return false; }
    }

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint alh_motion_gles_create(
        int w, int h, [MarshalAs(UnmanagedType.LPUTF8Str)] string kernel,
        out int outCode, byte[] err, int errCap);

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int alh_motion_gles_sample(
        nint handle,
        byte* src, int srcLen,
        byte* vec, int vecLen,
        byte* act, int actLen,
        byte* dst, int dstLen,
        int* cancelFlag,
        byte[] err, int errCap);

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void alh_motion_gles_destroy(nint handle);

    [DllImport("libc", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe nint memcpy(void* dst, void* src, nuint count);

    [DllImport("libc", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe nint memset(void* dst, int value, nuint count);

    internal static bool UsingNativeBridge => NativeReady.Value;

    private static string DecodeError(byte[] buf)
    {
        int len = Array.IndexOf(buf, (byte)0);
        if (len < 0) len = buf.Length;
        return len == 0 ? "" : Encoding.UTF8.GetString(buf, 0, len);
    }

    internal MotionGles(int w, int h)
    {
        size = checked(w * h * 3 / 2);
        lengths = [size, ((w + 23) / 24) * ((h + 23) / 24) * 8,
            ((w + 7) / 8) * ((h + 7) / 8), size];
        if (NativeReady.Value)
        {
            var err = new byte[512];
            nativeHandle = alh_motion_gles_create(w, h, Kernel, out int code, err, err.Length);
            if (nativeHandle == IntPtr.Zero)
            {
                string msg = DecodeError(err);
                if (code == -2) throw new NotSupportedException(msg.Length > 0 ? msg : "需要 OpenGL ES 3.1");
                throw new InvalidOperationException(msg.Length > 0 ? msg : $"GPU 初始化失败 ({code})");
            }
            useNative = true;
            return;
        }
        try
        {
            display = EglGetDisplay(EglDefaultDisplay);
            if (display == null || display.Equals(EglNoDisplay) ||
                !EglInitialize(display, new int[1], 0, new int[1], 0))
                throw new InvalidOperationException("EGL 初始化失败");
            initialized = true;
            var configs = new EGLConfig[1];
            int[] count = [0];
            if (!EglChooseConfig(display, [EglSurfaceType, EglPbufferBit,
                EglRenderableType, 0x40 /* EGL_OPENGL_ES3_BIT */, EglNone],
                0, configs, 0, 1, count, 0) || count[0] == 0)
                throw new NotSupportedException("设备没有 ES 3 离屏配置");
            context = EglCreateContext(display, configs[0], EglNoContext, [EglContextClientVersion, 3, EglNone], 0);
            surface = EglCreatePbufferSurface(display, configs[0], [EglWidth, 1, EglHeight, 1, EglNone], 0);
            Bind();
            GlGetIntegerv(GlMajorVersion, count, 0);
            int major = count[0];
            GlGetIntegerv(GlMinorVersion, count, 0);
            if (major * 10 + count[0] < 31) throw new NotSupportedException("需要 OpenGL ES 3.1");
            var shader = GlCreateShader(GlComputeShader);
            GlShaderSource(shader, Kernel);
            GlCompileShader(shader);
            GlGetShaderiv(shader, GlCompileStatus, count, 0);
            if (count[0] == 0) throw new InvalidOperationException("着色器编译失败 " + GlGetShaderInfoLog(shader));
            int program = GlCreateProgram();
            GlAttachShader(program, shader);
            GlLinkProgram(program);
            GlDeleteShader(shader);
            GlGetProgramiv(program, GlLinkStatus, count, 0);
            if (count[0] == 0) throw new InvalidOperationException("着色器链接失败 " + GlGetProgramInfoLog(program));
            GlUseProgram(program);
            GlUniform3i(GlGetUniformLocation(program, "dims"), w, h, size);
            GlGenBuffers(buffers.Length, buffers, 0);
            for (int i = 0; i < buffers.Length; i++)
            {
                GlBindBuffer(Target, buffers[i]);
                GlBufferData(Target, Aligned(lengths[i]), null, i == 3 ? GlStreamRead : GlStreamDraw);
                GlBindBufferBase(Target, i, buffers[i]);
            }
            Check();
            Unbind();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Bind()
    {
        if (context == null || context.Equals(EglNoContext) || surface == null || surface.Equals(EglNoSurface)
            || EglGetCurrentContext()?.Equals(EglNoContext) == false
            || !EglMakeCurrent(display, surface, surface, context))
            throw new InvalidOperationException("无法绑定独立渲染上下文");
        bound = true;
    }

    private void Unbind()
    {
        if (!EglMakeCurrent(display, EglNoSurface, EglNoSurface, EglNoContext))
            throw new InvalidOperationException("渲染上下文释放失败");
        bound = false;
    }

    private static void Check()
    {
        int error = GlGetError();
        if (error != GlNoError) throw new InvalidOperationException($"OpenGL ES 0x{error:X}");
    }

    private static int Aligned(int n) => (n + 3) & ~3;

    private unsafe void Transfer(int slot, ReadOnlySpan<byte> upload, Span<byte> download)
    {
        int n = lengths[slot];
        bool read = slot == 3;
        if ((read ? download.Length : upload.Length) != n) throw new ArgumentException("轨迹缓冲尺寸不符");
        GlBindBuffer(Target, buffers[slot]);
        using var mapped = GlMapBufferRange(Target, 0, Aligned(n),
            read ? GlMapReadBit : GlMapWriteBit | GlMapInvalidateBufferBit);
        if (mapped == null) throw new InvalidOperationException("GPU 缓冲映射失败");
        try
        {
            var ptr = mapped.GetDirectBufferAddress();
            if (ptr == IntPtr.Zero) throw new InvalidOperationException("GPU 缓冲不可访问");
            if (read)
            {
                fixed (byte* dst = download) memcpy(dst, (void*)ptr, (nuint)n);
            }
            else
            {
                fixed (byte* src = upload) memcpy((void*)ptr, src, (nuint)n);
                int tail = Aligned(n) - n;
                if (tail > 0) memset((byte*)ptr + n, 0, (nuint)tail);
            }
        }
        finally
        {
            if (!GlUnmapBuffer(Target)) throw new InvalidOperationException("GPU 缓冲已失效");
        }
    }

    public unsafe void Sample(MotionTrajectory paths, byte[] source, byte[] destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (useNative)
        {
            if (nativeHandle == IntPtr.Zero) throw new ObjectDisposedException(nameof(MotionGles));
            var vec = paths.Vectors;
            var act = paths.Activity;
            if (source.Length < size || destination.Length < size ||
                vec.Length != lengths[1] || act.Length != lengths[2])
                throw new ArgumentException("轨迹缓冲尺寸不符");
            var err = new byte[512];
            int[] cancelFlag = [0];
            using var reg = token.Register(() => Volatile.Write(ref cancelFlag[0], 1));
            int rc;
            fixed (byte* pSrc = source, pVec = vec, pAct = act, pDst = destination)
            fixed (int* pCancel = cancelFlag)
            {
                rc = alh_motion_gles_sample(
                    nativeHandle,
                    pSrc, size,
                    pVec, vec.Length,
                    pAct, act.Length,
                    pDst, size,
                    pCancel,
                    err, err.Length);
            }
            if (rc == 0) return;
            if (rc == 1) throw new OperationCanceledException(token);
            string msg = DecodeError(err);
            if (rc == -3) throw new TimeoutException(msg.Length > 0 ? msg : "GPU 渲染等待失败或超时");
            throw new InvalidOperationException(msg.Length > 0 ? msg : $"GPU 采样失败 ({rc})");
        }
        Bind();
        Exception? failure = null;
        try
        {
            Transfer(0, source.AsSpan(0, size), default);
            Transfer(1, paths.Vectors, default);
            Transfer(2, paths.Activity, default);
            Check();
            token.ThrowIfCancellationRequested();
            // 128 lanes per group, two bytes per lane. Use a second
            // dimension so a large image can't exhaust the group count.
            int groups = (size + 255) / 256;
            int cols = Math.Min(groups, 1024);
            GlDispatchCompute(cols, (groups + cols - 1) / cols, 1);
            GlMemoryBarrier(GlBufferUpdateBarrierBit);
            Check();
            long fence = GlFenceSync(GlSyncGpuCommandsComplete, 0);
            if (fence == 0) throw new InvalidOperationException("GPU 同步失败");
            try
            {
                long start = Stopwatch.GetTimestamp();
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int state = GlClientWaitSync(fence, GlSyncFlushCommandsBit, 10_000_000);
                    if (state is GlAlreadySignaled or GlConditionSatisfied) break;
                    if (state != GlTimeoutExpired || Stopwatch.GetElapsedTime(start).TotalSeconds >= 2)
                        throw new TimeoutException("GPU 渲染等待失败或超时");
                }
            }
            finally { GlDeleteSync(fence); }
            token.ThrowIfCancellationRequested();
            Transfer(3, default, destination.AsSpan(0, size));
            Check();
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            if (failure != null)
            {
                try { Unbind(); } catch { }
            }
            else
            {
                Unbind();
            }
        }
    }

    public void Dispose()
    {
        if (useNative)
        {
            nint handle = nativeHandle;
            nativeHandle = IntPtr.Zero;
            useNative = false;
            if (handle != IntPtr.Zero) alh_motion_gles_destroy(handle);
            return;
        }
        if (!initialized) return;
        initialized = false;
        // Destroying the sole context also frees partial programs and SSBOs.
        if (bound) EglMakeCurrent(display, EglNoSurface, EglNoSurface, EglNoContext);
        if (surface != null && !surface.Equals(EglNoSurface)) EglDestroySurface(display, surface);
        if (context != null && !context.Equals(EglNoContext)) EglDestroyContext(display, context);
        EglTerminate(display);
    }

    // Match MotionTrajectory.Sample exactly, including truncated signed
    // division, arithmetic right shifts, partial UV rows and edge rejection.
    private const string Kernel = """
        #version 310 es
        precision highp int;
        layout(local_size_x = 128) in;
        layout(std430, binding=0) readonly buffer InputBytes { uint pixels[]; };
        layout(std430, binding=1) readonly buffer Vectors { ivec2 field[]; };
        layout(std430, binding=2) readonly buffer Mask { uint activity[]; };
        layout(std430, binding=3) writeonly buffer OutputBytes { uint result[]; };
        uniform ivec3 dims;
        int pixel(int i) { uint w = pixels[i>>2]; return int((w >> ((i & 3)*8)) & 255u); }
        int opacity(int i) { uint w = activity[i>>2]; return int((w >> ((i & 3)*8)) & 255u); }
        // Keep negative displacement rounding identical to C# on all drivers.
        ivec2 truncDiv(ivec2 v, int d) { return sign(v) * (abs(v) / d); }
        ivec4 indices(ivec2 pos, int pitch, out ivec2 f) {
            ivec2 grid = (dims.xy + pitch-1)/pitch;
            ivec2 p = max(ivec2(0), pos-pitch/2);
            ivec2 c = p/pitch;
            f = p-c*pitch;
            int a = c.y*grid.x+c.x;
            int b = c.x+1 < grid.x ? a+1 : a;
            int down = c.y+1 < grid.y ? grid.x : 0;
            return ivec4(a,b,a+down,b+down);
        }
        int trace(int i) {
            if (i >= dims.z) return 0;
            int orig = pixel(i);
            int area = dims.x*dims.y;
            int d = i < area ? 1 : 2;
            int n = i;
            if (d == 2) {
                n -= area;
                if (n >= (area >> 2)) n -= area >> 2;
            }
            ivec2 wh = dims.xy >> (d-1);
            int y = n/wh.x;
            ivec2 xy = ivec2(n-y*wh.x, y);
            ivec2 f;
            ivec4 q = indices(xy*d,8,f);
            int alpha = ((opacity(q.x)*(8-f.x)+opacity(q.y)*f.x)*(8-f.y)
                        +(opacity(q.z)*(8-f.x)+opacity(q.w)*f.x)*f.y)/64;
            if (alpha == 0) return orig;
            q = indices(xy*d,24,f);
            ivec2 v = (field[q.x]*(24-f.x)+field[q.y]*f.x)*(24-f.y)
                      +(field[q.z]*(24-f.x)+field[q.w]*f.x)*f.y;
            ivec2 delta = truncDiv(-v,576*d);
            int extent = max(abs(delta.x),abs(delta.y));
            if (extent < 32) return orig;
            int steps = min(22,(extent+255)>>8);
            ivec2 stride = truncDiv(delta,steps), p = truncDiv(stride,2);
            int plane = i-n;
            p += xy << 8;
            uvec2 edge = uvec2((wh-1)<<8);
            int count = steps;
            if (any(greaterThanEqual(uvec2(p),edge))) return orig;
            ivec2 endPos = p + stride*(steps-1);
            while (any(greaterThanEqual(uvec2(endPos),edge))) {
                endPos -= stride;
                count--;
            }
            int sum = 0, weight = count*(2*steps-count+1)/2;
            for (int k=0; k<count; ++k) {
                int j = plane + (p.y>>8)*wh.x + (p.x>>8);
                int u = p.x & 255, t = p.y & 255;
                int a = pixel(j), b = pixel(j+1);
                int c = pixel(j+wh.x), e = pixel(j+wh.x+1);
                int top = (a<<8)+(b-a)*u;
                int bottom = (c<<8)+(e-c)*u;
                sum += (((top<<8)+(bottom-top)*t+32768)>>16)*(steps-k);
                p += stride;
            }
            return (orig*(255-alpha)+((sum+weight/2)/weight)*alpha+127)/255;
        }
        shared uint samples[256];
        void main() {
            uint lane = gl_LocalInvocationID.x;
            uint group = gl_WorkGroupID.x + gl_WorkGroupID.y * gl_NumWorkGroups.x;
            uint start = group * 256u;
            samples[lane] = uint(trace(int(start+lane)));
            samples[lane+128u] = uint(trace(int(start+lane+128u)));
            barrier();
            uint k = lane*4u;
            if (k < 256u && start+k < uint(dims.z)) {
                result[(start+k)>>2] = samples[k] | (samples[k+1u]<<8) |
                                       (samples[k+2u]<<16) | (samples[k+3u]<<24);
            }
        }
        """;
}
