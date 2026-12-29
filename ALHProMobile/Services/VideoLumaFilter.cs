using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ALHProMobile.Services;

// Owned by one encoder, after RGB conversion and before signing/caching the frame.
// Both I420 and NV12 start with the same tightly packed eight-bit luma plane.
internal sealed class VideoLumaFilter
{
	private readonly byte[] _pending;
	private readonly int _width, _height, _strength;
	private bool _native;

	private VideoLumaFilter(int width, int height, int sharpen, bool native)
	{
		_width = width;
		_height = height;
		_strength = Math.Min(sharpen, 100);
		_pending = new byte[3 * width];
		_native = native;
	}

	internal static VideoLumaFilter? Create(int width, int height, int sharpen, bool native)
	{
		if (sharpen <= 0 || width < 5 || height < 5) return null;
		if ((long)width * height > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
		return new VideoLumaFilter(width, height, sharpen, native);
	}

	[DllImport("alhpix", CallingConvention = CallingConvention.Cdecl)]
	private static extern unsafe int alh_adaptive_luma(byte* pixels, int width, int height,
		byte* pending, int capacity, int strength);

	internal unsafe void Apply(Span<byte> pixels, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		if (pixels.Length < _width * _height) throw new ArgumentException("亮度平面长度不足", nameof(pixels));
		if (_native)
		{
			try
			{
				fixed (byte* y = pixels, scratch = _pending)
					if (alh_adaptive_luma(y, _width, _height, scratch, _pending.Length, _strength) == 1) return;
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException) { }
			_native = false;
		}
		// Keep the managed fallback bit-exact with alh_adaptive_luma. Defer
		// each write until the last window using its original pixels is done.
		int w = _width, gain = (_strength * 256 + 50) / 100;
		// First active step at 40%. The second ramp starts from 70% (Q16).
		int boost = (Math.Max(0, _strength-39)*(2 << 16) + 30)/61;
		if (_strength > 70) boost += ((_strength-70)*(2 << 16) + 15)/30;
		for (int row = 2; row < _height - 2; row++)
		{
			if ((row & 31) == 0) ct.ThrowIfCancellationRequested();
			var top = pixels.Slice((row-2)*w, w);
			var up = pixels.Slice((row-1)*w, w);
			var mid = pixels.Slice(row*w, w);
			var down = pixels.Slice((row+1)*w, w);
			var bottom = pixels.Slice((row+2)*w, w);
			var dst = _pending.AsSpan((row%3)*w, w);
			for (int x = 2; x < w-2; x++)
			{
				int u = up[x], d = down[x], l = mid[x-1], r = mid[x+1], c = mid[x];
				int lo = Math.Min(c, Math.Min(Math.Min(u,d), Math.Min(l,r)));
				int hi = Math.Max(c, Math.Max(Math.Max(u,d), Math.Max(l,r)));
				int span = hi - lo;
				// The sum of both derivatives protects oblique transitions.
				int edge = Math.Max(span, Math.Abs(l-r) + Math.Abs(u-d));
				if (span <= 8 || edge >= 160)
				{
					dst[x] = (byte)c;
					continue;
				}
				int guard = Math.Min(128, Math.Min(160-edge, 8*(span-8)));
				// 256 times the difference of two binomial blurs (3x3 and 5x5).
				int far = top[x] + bottom[x] + mid[x-2] + mid[x+2];
				int sides = top[x-1] + top[x+1] + bottom[x-1] + bottom[x+1]
					+ up[x-2] + up[x+2] + down[x-2] + down[x+2];
				int corners = top[x-2] + top[x+2] + bottom[x-2] + bottom[x+2];
				int band = 28*c + 8*(u+d+l+r) - 6*far - 4*sides - corners;
				int detail = Math.Max(0, Math.Abs(band) - 128);
				int gap = band < 0 ? c-lo : hi-c;
				int cap = gap << 14;
				int scaled = Math.Min(3*Math.Min(detail, 1536)*guard, cap) * gain;
				if (boost > 0)
				{
					// A stroke has matching contrast on opposite sides. Penalize
					// isolated spikes and keep the extra term off single edges.
					int across = band < 0 ? Math.Min(mid[x-2], mid[x+2])-c : c-Math.Max(mid[x-2], mid[x+2]);
					int along = band < 0 ? Math.Min(top[x], bottom[x])-c : c-Math.Max(top[x], bottom[x]);
					int curvature = Math.Min(Math.Abs(l+r-2*c), Math.Abs(u+d-2*c));
					int stroke = Math.Max(across, along) - (curvature+1)/2 - 4;
					int room = band < 0 ? c-16 : 235-c;
					stroke = Math.Max(0, Math.Min(stroke, Math.Min(room, Math.Min(60, detail >> 5))));
					scaled += stroke * Math.Min(guard, 64) * boost;
					scaled = Math.Min(scaled, Math.Max(room, gap) << 23);
				}
				int delta = (scaled + (1 << 22)) >> 23;
				dst[x] = (byte)(band < 0 ? c-delta : c+delta);
			}
			if (row >= 4)
				_pending.AsSpan(((row-2)%3)*w + 2, w-4).CopyTo(top[2..]);
		}
		for (int row = Math.Max(2, _height-4); row < _height-2; row++)
			_pending.AsSpan((row%3)*w + 2, w-4).CopyTo(pixels[(row*w+2)..]);
	}
}
