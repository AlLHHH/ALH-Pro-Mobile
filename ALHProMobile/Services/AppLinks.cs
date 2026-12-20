using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace ALHProMobile.Services;

internal static class AppLinks
{
	public const string Website = "https://alhpro.cn";

	public const string GitHub = "https://github.com/AlLHHH/ALH-Pro-Mobile";

	public const string Sponsor = "https://www.ifdian.net/a/AlL666";

	public const string OpenFailedTitle = "无法打开链接";

	public const string OpenFailedPrefix = "未找到可用的浏览器。你可以在浏览器中手动访问:\n\n";

	private sealed class OpenGate
	{
		public int Busy;
	}

	private static readonly ConditionalWeakTable<Page, OpenGate> Gates = new ConditionalWeakTable<Page, OpenGate>();

	public static Task OpenWebsiteAsync(Page page)
	{
		return OpenAsync(page, Website);
	}

	public static async Task OpenAsync(Page page, string url)
	{
		if (page == null || string.IsNullOrWhiteSpace(url))
		{
			return;
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
			|| (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
		{
			await ShowOpenFailedAsync(page, url);
			return;
		}
		OpenGate gate = Gates.GetValue(page, static delegate(Page _)
		{
			return new OpenGate();
		});
		if (Interlocked.Exchange(ref gate.Busy, 1) != 0)
		{
			return;
		}
		try
		{
			bool launched;
			try
			{
				launched = await Launcher.Default.OpenAsync(uri);
			}
			catch
			{
				launched = false;
			}
			if (!launched)
			{
				await ShowOpenFailedAsync(page, url);
			}
		}
		finally
		{
			Interlocked.Exchange(ref gate.Busy, 0);
		}
	}

	private static async Task ShowOpenFailedAsync(Page page, string url)
	{
		try
		{
			await page.DisplayAlert(OpenFailedTitle, OpenFailedPrefix + url, "确定");
		}
		catch
		{
			// 页面已销毁或宿主无法弹窗时静默收尾：点击外部链接绝不能让应用崩溃。
		}
	}
}
