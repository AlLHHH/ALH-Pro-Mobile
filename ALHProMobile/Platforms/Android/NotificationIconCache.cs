using System;

namespace ALHProMobile;

/// <summary>
/// 通知更新期的图标缓存（纯 C#，无 Android 依赖，便于隔离测试）。
///
/// 语义：
///   · 成功加载一次后，后续通知刷新（<c>JobForegroundService.Update</c> 每次进度变化）直接复用同一实例；
///   · 加载失败（返回 null / 抛异常）不写缓存，下一次刷新会自动重试，不会像旧实现那样
///     用 <c>_largeIconTried = true</c> 把一次失败永久锁死；
///   · <see cref="Reset"/> 只丢弃引用，不回收/Dispose 图标本身：通知栏可能仍持有旧 Bitmap，
///     立即 Recycle 会让 SystemUI 绘制已回收位图而崩溃；交给 GC 自然回收更安全。
/// </summary>
internal sealed class NotificationIconCache<T> where T : class
{
	private readonly object _gate = new object();

	private T? _value;

	private int _generation;

	public bool HasValue
	{
		get
		{
			lock (_gate)
			{
				return _value != null;
			}
		}
	}

	public T? GetOrLoad(Func<T?>? loader, Func<T, bool>? isValid = null)
	{
		int generation;
		lock (_gate)
		{
			generation = _generation;
			if (_value != null && (isValid == null || isValid(_value)))
			{
				return _value;
			}
		}
		T? created = null;
		try
		{
			created = loader?.Invoke();
		}
		catch
		{
			created = null;
		}
		if (created == null)
		{
			return null;
		}
		lock (_gate)
		{
			if (_generation != generation)
			{
				// 加载期间发生过 Reset（新任务开始/服务销毁）：不把旧任务的图标钉进新缓存。
				return created;
			}
			if (_value != null && (isValid == null || isValid(_value)))
			{
				return _value;
			}
			_value = created;
			return _value;
		}
	}

	public void Reset()
	{
		lock (_gate)
		{
			_generation++;
			_value = null;
		}
	}
}

/// <summary>
/// 通知大图标回退链（纯 C#）：按顺序尝试（专属 PNG 解码 → 专属 Drawable 渲染 → 应用 adaptive 图标 Drawable 渲染），
/// 某一步返回 null 或抛异常就继续下一步；全部失败返回 null。与 Android API 解耦，便于隔离测试失败路径。
/// </summary>
internal static class NotificationIconFallback
{
	public static T? FirstNonNull<T>(params Func<T?>?[]? steps) where T : class
	{
		if (steps == null)
		{
			return null;
		}
		for (int i = 0; i < steps.Length; i++)
		{
			Func<T?>? step = steps[i];
			if (step == null)
			{
				continue;
			}
			try
			{
				T? value = step();
				if (value != null)
				{
					return value;
				}
			}
			catch
			{
				// 单步失败继续后续回退，绝不把异常带到通知构建/前台服务。
			}
		}
		return null;
	}
}
