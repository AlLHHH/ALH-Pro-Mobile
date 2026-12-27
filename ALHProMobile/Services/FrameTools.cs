using System;
using System.IO;
using Android.Graphics;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class FrameTools
{
	// Plan in displayed orientation. Only read headers before reserving a canvas.
	internal static (int w, int h) PhotoDimensions(string path)
	{
		try
		{
			using var codec = SKCodec.Create(path);
			if (codec != null && codec.Info.Width > 0 && codec.Info.Height > 0)
				return (uint)(codec.EncodedOrigin - 5) <= 3u
					? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException) { }
		using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
		using var header = BitmapFactory.DecodeFile(path, options);
		if (options.OutWidth < 1 || options.OutHeight < 1) throw new InvalidDataException("无法读取图片尺寸");
		return (options.OutWidth, options.OutHeight);
	}

	public static SKBitmap Decode(string path)
	{
		SKBitmap sKBitmap = TryDecodeWithSkia(path);
		if (sKBitmap != null)
		{
			return sKBitmap;
		}
		return DecodeWithSystem(path);
	}

	public static SKBitmap DecodeScaled(string path, int maxSide, out bool downscaled)
	{
		if (maxSide < 1) throw new ArgumentOutOfRangeException(nameof(maxSide));
		downscaled = false;
		try
		{
			using SKCodec sKCodec = SKCodec.Create(path);
			if (sKCodec == null)
			{
				return DecodeScaledFallback(path, maxSide, out downscaled);
			}
			SKImageInfo info = sKCodec.Info;
			int width = info.Width;
			int height = info.Height;
			if (width <= 0 || height <= 0)
			{
				return DecodeScaledFallback(path, maxSide, out downscaled);
			}
			if (Math.Max(width, height) <= maxSide)
			{
				// Decode from the same file-backed codec without staging the compressed file in SKData.
				var full = DecodePixels(sKCodec, info);
				if (full == null) return DecodeScaledFallback(path, maxSide, out downscaled);
				PerfCounters.DecodeScaledSingleRead();
				return full;
			}
			double num = (double)maxSide / (double)Math.Max(width, height);
			int num2 = Math.Max(1, (int)Math.Round((double)width * num));
			int num3 = Math.Max(1, (int)Math.Round((double)height * num));
			SKImageInfo sKImageInfo = new SKImageInfo(num2, num3, SKColorType.Bgra8888, SKAlphaType.Premul);
			var sKBitmap2 = DecodePixels(sKCodec, sKImageInfo);
			if (sKBitmap2 == null) return DecodeScaledFallback(path, maxSide, out downscaled);
			downscaled = true;
			AppDebug.Log($"原图 {width}×{height} 超过长边 {maxSide}:按 {num2}×{num3} 缩放解码(不经过全尺寸位图)");
			return sKBitmap2;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppDebug.Log("⚠ 缩放解码异常(" + ex.GetType().Name + "),改用系统采样解码: " + ex.Message.Split('\n')[0]);
			return DecodeScaledFallback(path, maxSide, out downscaled);
		}
	}

	private static SKBitmap DecodeScaledFallback(string path, int maxSide, out bool downscaled)
	{
		var (w, h) = PhotoDimensions(path);
		int sample = PhotoSizePolicy.SampleSize(w, h, maxSide);
		downscaled = sample > 1;
		SKEncodedOrigin origin = SKEncodedOrigin.TopLeft;
		try { using var codec = SKCodec.Create(path); if (codec != null) origin = codec.EncodedOrigin; }
		catch (Exception ex) when (ex is not OutOfMemoryException) { }
		var raw = DecodeWithSystem(path, sample);
		SKBitmap? oriented = null;
		try
		{
			oriented = ApplyOrigin(raw, origin);
			if (downscaled)
			{
				double ratio = (double)maxSide / Math.Max(w, h);
				using var sampled = oriented;
				return sampled.Resize(new SKImageInfo(Math.Max(1, (int)Math.Round(w * ratio)),
					Math.Max(1, (int)Math.Round(h * ratio)), SKColorType.Bgra8888, SKAlphaType.Premul),
					SKFilterQuality.High) ?? throw new InvalidOperationException("图片缩放失败");
			}
			return oriented;
		}
		finally { if (!ReferenceEquals(raw, oriented)) raw.Dispose(); }
	}

	private static SKBitmap? TryDecodeWithSkia(string path)
	{
		try
		{
			using SKCodec sKCodec = SKCodec.Create(path);
			if (sKCodec == null)
			{
				return null;
			}
			return DecodePixels(sKCodec, sKCodec.Info);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;
		}
	}

	private static SKBitmap? DecodePixels(SKCodec codec, SKImageInfo info)
	{
		var bitmap = new SKBitmap(info);
		SKBitmap? result = null;
		try
		{
			if (bitmap.GetPixels() == IntPtr.Zero || codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
				return null;
			result = ApplyOrigin(bitmap, codec.EncodedOrigin);
			return result;
		}
		finally { if (!ReferenceEquals(bitmap, result)) bitmap.Dispose(); }
	}

	private static SKBitmap ApplyOrigin(SKBitmap src, SKEncodedOrigin origin)
	{
		if (origin == SKEncodedOrigin.TopLeft)
		{
			return src;
		}
		int width = src.Width;
		int height = src.Height;
		bool flag = (uint)(origin - 5) <= 3u;
		int num = (flag ? height : width);
		int num2 = (flag ? width : height);
		SKMatrix matrix = origin switch
		{
			SKEncodedOrigin.TopRight => M(-1f, 0f, width, 0f, 1f, 0f), 
			SKEncodedOrigin.BottomRight => M(-1f, 0f, width, 0f, -1f, height), 
			SKEncodedOrigin.BottomLeft => M(1f, 0f, 0f, 0f, -1f, height), 
			SKEncodedOrigin.LeftTop => M(0f, 1f, 0f, 1f, 0f, 0f), 
			SKEncodedOrigin.RightTop => M(0f, -1f, height, 1f, 0f, 0f), 
			SKEncodedOrigin.RightBottom => M(0f, -1f, height, -1f, 0f, width), 
			SKEncodedOrigin.LeftBottom => M(0f, 1f, 0f, -1f, 0f, width), 
			_ => SKMatrix.Identity, 
		};
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(num, num2, src.ColorType, src.AlphaType));
		try
		{
			using var sKCanvas = new SKCanvas(sKBitmap);
			using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
			sKCanvas.Clear(SKColors.Transparent);
			sKCanvas.SetMatrix(matrix);
			sKCanvas.DrawBitmap(src, 0f, 0f, paint);
			sKCanvas.Flush();
			return sKBitmap;
		}
		catch { sKBitmap.Dispose(); throw; }
		static SKMatrix M(float sx, float kx, float tx, float ky, float sy, float ty)
		{
			return new SKMatrix(sx, kx, tx, ky, sy, ty, 0f, 0f, 1f);
		}
	}

	private static SKBitmap DecodeWithSystem(string path, int sample = 1)
	{
		using BitmapFactory.Options options = new BitmapFactory.Options
		{
			InSampleSize = sample,
			InPreferredConfig = Bitmap.Config.Argb8888
		};
		using Bitmap bitmap = BitmapFactory.DecodeFile(path, options);
		if (bitmap == null)
		{
			throw new InvalidDataException("无法解码图片(Skia 与系统解码器都不支持):" + System.IO.Path.GetFileName(path));
		}
		int width = bitmap.Width;
		int height = bitmap.Height;
		var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		try
		{
			var dst = result.GetPixels();
			if (dst == 0 || result.RowBytes != checked(width * 4)) throw new InvalidOperationException("图片像素缓冲异常");
			// Android GetPixels returns straight ARGB. Premultiply only non-opaque
			// images to match Skia's declared alpha type. Avoid a full-frame copy.
			int rows = Math.Min(height, 32);
			int[] block = new int[checked(width * rows)];
			for (int y = 0; y < height; y += rows)
			{
				int count = Math.Min(height - y, rows);
				bitmap.GetPixels(block, 0, width, 0, y, width, count);
				if (bitmap.HasAlpha)
				{
					for (int i = 0; i < width * count; i++)
					{
						int c = block[i], a = (int)((uint)c >> 24);
						if (a == 255) continue;
						int r = (((c >> 16) & 255) * a + 127) / 255;
						int g = (((c >> 8) & 255) * a + 127) / 255;
						int b = ((c & 255) * a + 127) / 255;
						block[i] = (a << 24) | (r << 16) | (g << 8) | b;
					}
				}
				System.Runtime.InteropServices.Marshal.Copy(block, 0, dst + checked(y * result.RowBytes), width * count);
			}
			return result;
		}
		catch { result.Dispose(); throw; }
	}

	public unsafe static float[] ToTensor(SKBitmap src)
	{
		int width = src.Width;
		int height = src.Height;
		using var converted = src.ColorType == SKColorType.Bgra8888 ? null :
			src.Copy(SKColorType.Bgra8888) ?? throw new InvalidOperationException("无法读取输入像素");
		var bitmap = converted ?? src;
		float[] array = new float[checked(3 * height * width)];
		byte* pixels = (byte*)bitmap.GetPixels();
		if (pixels == null || bitmap.RowBytes < (long)width*4) throw new InvalidOperationException("位图缓冲异常");
		int num = width * height;
		for (int i = 0; i < height; i++)
		{
			for (int j = 0; j < width; j++)
			{
				int num2 = i * width + j;
				byte* ptr = pixels + (long)i * bitmap.RowBytes + j * 4;
				array[num2] = (float)(int)ptr[2] / 255f;
				array[num + num2] = (float)(int)ptr[1] / 255f;
				array[num * 2 + num2] = (float)(int)(*ptr) / 255f;
			}
		}
		GC.KeepAlive(bitmap);
		return array;
	}

	public unsafe static SKBitmap FromTensor(float[] t, int w, int h)
	{
		if (w <= 0 || h <= 0 || (long)w * h > Math.Min(int.MaxValue / 4, t.Length / 3))
			throw new ArgumentException("输出张量尺寸或长度无效");
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		byte* pixels = (byte*)sKBitmap.GetPixels();
		if (pixels == null || sKBitmap.RowBytes != w * 4)
		{
			sKBitmap.Dispose();
			throw new InvalidOperationException("输出位图缓冲异常");
		}
		int num = w * h;
		for (int i = 0; i < w * h; i++)
		{
			pixels[i * 4] = (byte)Math.Clamp((int)Math.Round(t[num * 2 + i] * 255f), 0, 255);
			pixels[i * 4 + 1] = (byte)Math.Clamp((int)Math.Round(t[num + i] * 255f), 0, 255);
			pixels[i * 4 + 2] = (byte)Math.Clamp((int)Math.Round(t[i] * 255f), 0, 255);
			pixels[i * 4 + 3] = byte.MaxValue;
		}
		return sKBitmap;
	}

	public static void SavePng(SKBitmap bmp, string path)
	{
		using SKImage sKImage = SKImage.FromBitmap(bmp);
		using SKData sKData = sKImage.Encode(SKEncodedImageFormat.Png, 100);
		using FileStream fileStream = File.Create(path);
		sKData.SaveTo(fileStream);
	}

	public static void SaveJpeg(SKBitmap bmp, string path, int quality = 95)
	{
		using SKImage sKImage = SKImage.FromBitmap(bmp);
		using SKData sKData = sKImage.Encode(SKEncodedImageFormat.Jpeg, quality);
		using FileStream fileStream = File.Create(path);
		sKData.SaveTo(fileStream);
	}
}
