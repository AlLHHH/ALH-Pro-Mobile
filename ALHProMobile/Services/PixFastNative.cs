using System;
using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

internal static class PixFastNative
{
	private const string Lib = "alhpix";

	private static int _state = -1; // -1=未探测, 0=可用, 1=不可用

	public static bool Available
	{
		get
		{
			int s = System.Threading.Volatile.Read(ref _state);
			if (s >= 0)
			{
				return s == 0;
			}
			bool ok = false;
			string tag = "";
			try
			{
				if (NativeLibrary.TryLoad(Lib, typeof(PixFastNative).Assembly, null, out nint handle) && handle != IntPtr.Zero)
				{
					bool hasExports =
						NativeLibrary.TryGetExport(handle, "alh_pix_build_tag", out _) &&
						NativeLibrary.TryGetExport(handle, "alh_yuv_rows_to_bgra", out _) &&
						NativeLibrary.TryGetExport(handle, "alh_bgra_rows_to_yuv420", out _) &&
						NativeLibrary.TryGetExport(handle, "alh_resize_bgra_rows", out _) &&
						NativeLibrary.TryGetExport(handle, "alh_bgra_to_nchw_rows", out _) &&
						NativeLibrary.TryGetExport(handle, "alh_nchw_to_bgra_rows", out _);
					NativeLibrary.Free(handle);
					if (hasExports)
					{
						tag = Marshal.PtrToStringAnsi(alh_pix_build_tag()) ?? "";
						ok = tag.Length > 0;
					}
				}
			}
			catch
			{
				ok = false;
			}
			System.Threading.Interlocked.Exchange(ref _state, ok ? 0 : 1);
			if (ok)
			{
				try
				{
					AppDebug.Log($"原生库 alhpix: 可用 ({tag})");
				}
				catch
				{
				}
			}
			return ok;
		}
	}

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	private static extern nint alh_pix_build_tag();

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	internal static extern void alh_yuv_rows_to_bgra(
		nint yBase, nint uBase, nint vBase, nint dst,
		int w, int yRow, int yPix, int uRow, int uPix, int vRow, int vPix,
		int yLen, int uLen, int vLen,
		int yk, int yo, int rv, int gu, int gv, int bu,
		int from, int to);

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	internal static extern void alh_bgra_rows_to_yuv420(
		nint bgra, nint yuv,
		int w, int h, int semiPlanar,
		int yr, int yg, int yb, int yo2,
		int ur, int ug, int ub,
		int vr, int vg, int vb,
		int fromPairRow, int toPairRow);

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	internal static extern void alh_resize_bgra_rows(
		nint src, int srcW, int srcH, int srcStride,
		nint dst, int dstW, int dstH, int dstStride,
		int fromY, int toY);

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	internal static extern void alh_bgra_to_nchw_rows(
		nint src, int srcStride, int w, int h, int isRgba,
		int wp, int hp, nint dst, int fromY, int toY);

	[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
	internal static extern void alh_nchw_to_bgra_rows(
		nint planes, int planeW, int planeH,
		nint dst, int dstStride, int dstX, int dstY,
		int srcX, int srcY, int copyW, int copyH, int zeroTailW,
		int fromY, int toY);
}
