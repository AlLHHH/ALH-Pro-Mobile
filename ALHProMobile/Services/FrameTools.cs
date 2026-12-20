using System;
using System.IO;
using Android.Graphics;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class FrameTools
{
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
		downscaled = false;
		try
		{
			using FileStream fileStream = File.OpenRead(path);
			using SKData sKData = SKData.Create(fileStream);
			using SKCodec sKCodec = SKCodec.Create(sKData);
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
				// 文件已经读进 SKData、SKCodec 也建好了,直接在同一份数据上解码。
				// 旧写法 return Decode(path) 会把同一个文件再完整读一遍并再复制一份 SKData:
				// 视频逐帧超分时,每一帧都白读一次文件(实测路径见 DecodeForProcessing)。
				SKBitmap sKBitmapFull = new SKBitmap(info);
				SKCodecResult sKCodecResult = sKCodec.GetPixels(sKBitmapFull.Info, sKBitmapFull.GetPixels());
				if (sKCodecResult != 0)
				{
					sKBitmapFull.Dispose();
					AppDebug.Log($"⚠ 单次解码失败({sKCodecResult}),退回系统解码: " + System.IO.Path.GetFileName(path));
					return DecodeScaledFallback(path, maxSide, out downscaled);
				}
				downscaled = false;
				PerfCounters.DecodeScaledSingleRead();
				SKBitmap sKBitmapOriented = ApplyOrigin(sKBitmapFull, sKCodec.EncodedOrigin);
				if (sKBitmapOriented != sKBitmapFull)
				{
					sKBitmapFull.Dispose();
				}
				return sKBitmapOriented;
			}
			double num = (double)maxSide / (double)Math.Max(width, height);
			int num2 = Math.Max(1, (int)Math.Round((double)width * num));
			int num3 = Math.Max(1, (int)Math.Round((double)height * num));
			SKImageInfo sKImageInfo = new SKImageInfo(num2, num3, SKColorType.Bgra8888, SKAlphaType.Premul);
			SKBitmap sKBitmap = new SKBitmap(sKImageInfo);
			SKCodecResult pixels = sKCodec.GetPixels(sKImageInfo, sKBitmap.GetPixels());
			if (pixels != 0)
			{
				sKBitmap.Dispose();
				AppDebug.Log($"⚠ 缩放解码未被支持({pixels}),退回全尺寸解码后再缩");
				return DecodeScaledFallback(path, maxSide, out downscaled);
			}
			downscaled = true;
			SKBitmap sKBitmap2 = ApplyOrigin(sKBitmap, sKCodec.EncodedOrigin);
			if (sKBitmap2 != sKBitmap)
			{
				sKBitmap.Dispose();
			}
			AppDebug.Log($"原图 {width}×{height} 超过长边 {maxSide}:按 {num2}×{num3} 缩放解码(不经过全尺寸位图)");
			return sKBitmap2;
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 缩放解码异常(" + ex.GetType().Name + "),退回全尺寸解码: " + ex.Message.Split('\n')[0]);
			return DecodeScaledFallback(path, maxSide, out downscaled);
		}
	}

	private static SKBitmap DecodeScaledFallback(string path, int maxSide, out bool downscaled)
	{
		SKBitmap sKBitmap = Decode(path);
		if (Math.Max(sKBitmap.Width, sKBitmap.Height) <= maxSide)
		{
			downscaled = false;
			return sKBitmap;
		}
		double num = (double)maxSide / (double)Math.Max(sKBitmap.Width, sKBitmap.Height);
		SKBitmap result = sKBitmap.Resize(new SKImageInfo(Math.Max(1, (int)Math.Round((double)sKBitmap.Width * num)), Math.Max(1, (int)Math.Round((double)sKBitmap.Height * num)), SKColorType.Bgra8888, SKAlphaType.Unpremul), SKFilterQuality.High) ?? throw new InvalidOperationException("图片缩放失败");
		sKBitmap.Dispose();
		downscaled = true;
		return result;
	}

	private static SKBitmap? TryDecodeWithSkia(string path)
	{
		try
		{
			using FileStream fileStream = File.OpenRead(path);
			using SKData sKData = SKData.Create(fileStream);
			using SKCodec sKCodec = SKCodec.Create(sKData);
			if (sKCodec == null)
			{
				return null;
			}
			SKBitmap sKBitmap = new SKBitmap(sKCodec.Info);
			if (sKCodec.GetPixels(sKBitmap.Info, sKBitmap.GetPixels()) != 0)
			{
				sKBitmap.Dispose();
				return null;
			}
			SKBitmap sKBitmap2 = ApplyOrigin(sKBitmap, sKCodec.EncodedOrigin);
			if (sKBitmap2 != sKBitmap)
			{
				sKBitmap.Dispose();
			}
			return sKBitmap2;
		}
		catch
		{
			return null;
		}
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
		using (SKCanvas sKCanvas = new SKCanvas(sKBitmap))
		{
			sKCanvas.Clear(SKColors.Transparent);
			sKCanvas.SetMatrix(matrix);
			sKCanvas.DrawBitmap(src, 0f, 0f, new SKPaint
			{
				FilterQuality = SKFilterQuality.High
			});
			sKCanvas.Flush();
			return sKBitmap;
		}
		static SKMatrix M(float sx, float kx, float tx, float ky, float sy, float ty)
		{
			return new SKMatrix(sx, kx, tx, ky, sy, ty, 0f, 0f, 1f);
		}
	}

	private unsafe static SKBitmap DecodeWithSystem(string path)
	{
		BitmapFactory.Options options = new BitmapFactory.Options
		{
			InPreferredConfig = Bitmap.Config.Argb8888
		};
		using Bitmap bitmap = BitmapFactory.DecodeFile(path, options);
		if (bitmap == null)
		{
			throw new InvalidDataException("无法解码图片(Skia 与系统解码器都不支持):" + System.IO.Path.GetFileName(path));
		}
		int width = bitmap.Width;
		int height = bitmap.Height;
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		int[] array = new int[width * height];
		bitmap.GetPixels(array, 0, width, 0, 0, width, height);
		fixed (int* source = array)
		{
			Buffer.MemoryCopy(source, ((IntPtr)sKBitmap.GetPixels()).ToPointer(), (long)width * (long)height * 4, (long)width * (long)height * 4);
		}
		return sKBitmap;
	}

	public unsafe static float[] ToTensor(SKBitmap src)
	{
		int width = src.Width;
		int height = src.Height;
		using SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
		src.CopyTo(sKBitmap, SKColorType.Bgra8888);
		float[] array = new float[3 * height * width];
		byte* pixels = (byte*)sKBitmap.GetPixels();
		int num = width * height;
		for (int i = 0; i < height; i++)
		{
			for (int j = 0; j < width; j++)
			{
				int num2 = i * width + j;
				byte* ptr = pixels + num2 * 4;
				array[num2] = (float)(int)ptr[2] / 255f;
				array[num + num2] = (float)(int)ptr[1] / 255f;
				array[num * 2 + num2] = (float)(int)(*ptr) / 255f;
			}
		}
		return array;
	}

	public unsafe static SKBitmap FromTensor(float[] t, int w, int h)
	{
		SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
		byte* pixels = (byte*)sKBitmap.GetPixels();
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
