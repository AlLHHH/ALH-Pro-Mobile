using System;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using AndroidX.AppCompat.Content.Res;
using AColor = Android.Graphics.Color;
using AndroidResources = Android.Content.Res.Resources;

namespace ALHProMobile;

/// <summary>
/// 前台任务通知图标加载器（仅 <see cref="JobForegroundService"/> 使用）。
///
/// 已确证的缺陷（API 26+）：
///   旧实现用 <c>BitmapFactory.DecodeResource(ctx.Resources, GetIdentifier("appicon","mipmap"))</c>
///   加载通知大图标，并用静态 <c>_largeIconTried</c> 只尝试一次。但 Android 8.0+ 上
///   <c>mipmap/appicon</c> 优先命中 <c>mipmap-anydpi-v26/appicon.xml</c>（adaptive-icon XML），
///   <c>BitmapFactory</c> 只能解码位图文件，对 XML 返回 null/抛异常 → 大图标恒为空且永不重试。
///   小图标则写死系统资源 17301640，不是应用品牌图标。
///
/// 现在的加载顺序：
///   1. 小图标：专属矢量 <c>drawable/ic_stat_alh</c>（纯白 AP、透明底、仅 alpha 形状，由系统按深浅主题着色），
///      资源缺失才回退旧系统图标 17301640，且回退结果不缓存以便下次重试；
///   2. 大图标：专属位图 <c>drawable-{mdpi..xxxhdpi}/ic_alh_notify_large.png</c>（64dp 品牌 AP 徽章、
///      圆角透明底），<c>BitmapFactory.DecodeResource</c> 只用于这个 PNG；若它被替换成 XML/Vector 则改走 Drawable 渲染；
///   3. 大图标回退：应用图标 <c>mipmap/appicon</c>（API 26+ 为 adaptive-icon XML）绝不直接交给 BitmapFactory，
///      而是用 <c>AppCompatResources.GetDrawable</c>（失败再 <c>Context.GetDrawable</c>）取得 Drawable，
///      在透明 ARGB_8888 Bitmap 上按 64dp×density 尺寸用 Canvas 光栅化（API 26+ 兼容）。
///   所有异常都被吞掉并回退：图标加载失败只导致通知没有大图标，绝不影响前台服务/通知本身。
///   大图标结果由 <see cref="NotificationIconCache{T}"/> 缓存复用，失败可重试，<see cref="Reset"/> 丢弃引用。
/// </summary>
internal static class JobNotificationIcons
{
	public const string SmallIconName = "ic_stat_alh";

	public const string LargeIconName = "ic_alh_notify_large";

	public const string LegacyAppIconName = "appicon";

	/// <summary>旧实现写死的系统通知小图标（仅作专属资源缺失时的最后兜底）。</summary>
	public const int FallbackSmallIconResId = 17301640;

	/// <summary>通知大图标展示尺寸（Android 通知栏标准 64dp）。</summary>
	public const float LargeIconSizeDp = 64f;

	private const int MinRasterPx = 96;
	private const int MaxRasterPx = 256;

	private static readonly NotificationIconCache<Bitmap> LargeIconCache = new NotificationIconCache<Bitmap>();
	private static readonly object SmallGate = new object();
	private static int _smallIconResId;
	private static int _largeIconResId;

	/// <summary>新任务启动/服务销毁时调用：丢弃上一轮缓存引用，下次通知刷新重新解析/加载。</summary>
	public static void Reset()
	{
		LargeIconCache.Reset();
		lock (SmallGate)
		{
			_smallIconResId = 0;
			_largeIconResId = 0;
		}
	}

	/// <summary>小图标资源 id：首次成功解析后缓存复用；专属资源缺失时回退旧系统图标且不缓存该回退。</summary>
	public static int GetSmallIconResId(Context? ctx)
	{
		lock (SmallGate)
		{
			if (_smallIconResId != 0)
			{
				return _smallIconResId;
			}
		}
		int resolved = 0;
		if (ctx != null)
		{
			try
			{
				AndroidResources? resources = ctx.Resources;
				if (resources != null)
				{
					resolved = resources.GetIdentifier(SmallIconName, "drawable", ctx.PackageName);
				}
			}
			catch
			{
				resolved = 0;
			}
		}
		if (resolved == 0)
		{
			return FallbackSmallIconResId;
		}
		lock (SmallGate)
		{
			if (_smallIconResId == 0)
			{
				_smallIconResId = resolved;
			}
			return _smallIconResId;
		}
	}

	/// <summary>取通知大图标 Bitmap：同一轮任务内复用同一个 Bitmap；失败返回 null 且下次刷新重试。</summary>
	public static Bitmap? GetLargeIcon(Context? ctx)
	{
		if (ctx == null)
		{
			return null;
		}
		return LargeIconCache.GetOrLoad(delegate
		{
			return LoadLargeIcon(ctx);
		}, delegate(Bitmap bmp)
		{
			return !bmp.IsRecycled;
		});
	}

	/// <summary>当前是否已有缓存的大图标（隔离测试/诊断用）。</summary>
	public static bool HasCachedLargeIcon => LargeIconCache.HasValue;

	private static Bitmap? LoadLargeIcon(Context ctx)
	{
		return NotificationIconFallback.FirstNonNull(
			delegate
			{
				// 1) 专属 PNG：BitmapFactory 可以安全解码位图文件。
				int largeId = ResolveLargeIconResId(ctx);
				return (largeId != 0) ? TryDecodeBitmap(ctx.Resources, largeId) : null;
			},
			delegate
			{
				// 2) 若专属资源被替换成 Vector/XML（或 PNG 解码失败），改走 Drawable 渲染，不再依赖 BitmapFactory。
				int largeId = ResolveLargeIconResId(ctx);
				return (largeId != 0) ? TryRenderDrawableResource(ctx, largeId) : null;
			},
			delegate
			{
				// 3) 回退到应用图标：API 26+ 通常是 adaptive-icon XML，必须走 Drawable 渲染。
				int appIconId = ResolveAppIconResId(ctx);
				return (appIconId != 0) ? TryRenderDrawableResource(ctx, appIconId) : null;
			});
	}

	private static int ResolveLargeIconResId(Context ctx)
	{
		lock (SmallGate)
		{
			if (_largeIconResId != 0)
			{
				return _largeIconResId;
			}
		}
		int id = 0;
		try
		{
			AndroidResources? resources = ctx.Resources;
			if (resources != null)
			{
				id = resources.GetIdentifier(LargeIconName, "drawable", ctx.PackageName);
			}
		}
		catch
		{
			id = 0;
		}
		if (id != 0)
		{
			lock (SmallGate)
			{
				if (_largeIconResId == 0)
				{
					_largeIconResId = id;
				}
				return _largeIconResId;
			}
		}
		return 0;
	}

	private static int ResolveAppIconResId(Context ctx)
	{
		try
		{
			AndroidResources? resources = ctx.Resources;
			if (resources != null)
			{
				int id = resources.GetIdentifier(LegacyAppIconName, "mipmap", ctx.PackageName);
				if (id != 0)
				{
					return id;
				}
			}
			return ctx.ApplicationInfo?.Icon ?? 0;
		}
		catch
		{
			return 0;
		}
	}

	private static Bitmap? TryDecodeBitmap(AndroidResources? resources, int resId)
	{
		if (resources == null || resId == 0)
		{
			return null;
		}
		try
		{
			// 仅用于专门准备的 PNG 大图标；XML（adaptive-icon/vector）会返回 null 或抛异常，由上层回退。
			return BitmapFactory.DecodeResource(resources, resId);
		}
		catch
		{
			return null;
		}
	}

	private static Bitmap? TryRenderDrawableResource(Context ctx, int resId)
	{
		Drawable? drawable = null;
		try
		{
			// AppCompatResources 同时支持 Bitmap / Vector / AdaptiveIcon(API 26+) / AnimatedVector 等 XML Drawable。
			drawable = AppCompatResources.GetDrawable(ctx, resId);
		}
		catch
		{
			drawable = null;
		}
		if (drawable == null)
		{
			try
			{
				drawable = ctx.GetDrawable(resId);
			}
			catch
			{
				drawable = null;
			}
		}
		if (drawable == null)
		{
			return null;
		}
		return TryRenderDrawable(ctx, drawable);
	}

	private static Bitmap? TryRenderDrawable(Context ctx, Drawable drawable)
	{
		Bitmap? bitmap = null;
		try
		{
			int size = GetRasterSizePx(ctx);
			// ARGB_8888 新建位图未绘制区域全透明（alpha=0），不会给通知栏带来白色/黑色底板。
			bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888);
			if (bitmap == null)
			{
				return null;
			}
			bitmap.EraseColor(AColor.Transparent);
			using (Canvas canvas = new Canvas(bitmap))
			{
				drawable.SetBounds(0, 0, size, size);
				drawable.Draw(canvas);
			}
			return bitmap;
		}
		catch
		{
			try
			{
				bitmap?.Recycle();
			}
			catch
			{
			}
			return null;
		}
	}

	/// <summary>光栅化尺寸：64dp × density，夹在 96..256 px（隔离测试可直接断言）。</summary>
	internal static int GetRasterSizePx(Context ctx)
	{
		float density = 0f;
		try
		{
			density = ctx?.Resources?.DisplayMetrics?.Density ?? 0f;
		}
		catch
		{
			density = 0f;
		}
		return ComputeRasterSizePx(density);
	}

	internal static int ComputeRasterSizePx(float density)
	{
		if (density <= 0.1f)
		{
			density = 2f;
		}
		int px = (int)Math.Round(LargeIconSizeDp * density);
		return Math.Clamp(px, MinRasterPx, MaxRasterPx);
	}
}
