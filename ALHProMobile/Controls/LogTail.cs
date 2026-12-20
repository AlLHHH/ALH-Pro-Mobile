using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ALHProMobile.Services;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace ALHProMobile.Controls;

public static class LogTail
{
	public const int PageLines = 60;

	private const int MinIntervalMs = 650;

	private const double BottomSlop = 24.0;

	private const double LogFontSize = 11.5;

	private const double LogLineHeight = 1.35;

	private const string LogFontFamily = "monospace";

	private const double LogInset = 2.0;

	/// <summary>
	/// 每个日志 Label 独立的节流/去重状态。
	/// 旧实现用两个静态字段（_lastText/_lastTickMs）在全部页面间共享：
	/// 补帧页和超分页各自有一条日志 Label，A 页刚刷完同样的文本时 B 页会因为"文本没变"直接 return，
	/// 导致 B 页日志停在旧内容/「暂无日志」；两页的 650ms 节流也互相吞刷新。
	/// 用弱表按 Label 隔离，标签释放后可被 GC 回收，不改变外部调用方式。
	/// </summary>
	private sealed class TailState
	{
		public string LastText = "";

		public long LastTickMs;
	}

	private static readonly ConditionalWeakTable<Label, TailState> States = new ConditionalWeakTable<Label, TailState>();

	public static void Append(ScrollView? scroll, Label? label, int lines = 60, bool follow = true, bool force = false)
	{
		try
		{
			if (label == null)
			{
				return;
			}
			ApplyLogStyle(label);
			TailState state = States.GetOrCreateValue(label);
			bool atBottom;
			lock (state)
			{
				long tickCount = Environment.TickCount64;
				if (!force && tickCount - state.LastTickMs < MinIntervalMs)
				{
					return;
				}
				state.LastTickMs = tickCount;
				atBottom = IsAtBottom(scroll);
				string text = AppDebug.Recent(lines);
				string liveLine = AppDebug.LiveLine;
				if (liveLine.Length > 0)
				{
					text = ((text.Length > 0) ? (text + "\n" + liveLine) : liveLine);
				}
				if (text.Length == 0)
				{
					text = "暂无日志";
				}
				if (text == state.LastText)
				{
					return;
				}
				state.LastText = text;
				label.Text = text;
			}
			if (!(follow && atBottom) || scroll == null)
			{
				return;
			}
			MainThread.BeginInvokeOnMainThread(async delegate
			{
				try
				{
					await ScrollToBottomAsync(scroll).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}

	public static void EndLive()
	{
		try
		{
			AppDebug.Live(null);
		}
		catch
		{
		}
	}

	public static void Finish(ScrollView? scroll, Label? label)
	{
		EndLive();
		Append(scroll, label, 60, follow: false, force: true);
	}

	private static void ApplyLogStyle(Label label)
	{
		try
		{
			if (Math.Abs(label.FontSize - LogFontSize) > 0.001)
			{
				label.FontSize = LogFontSize;
			}
			if (label.FontFamily != LogFontFamily)
			{
				label.FontFamily = LogFontFamily;
			}
			if (Math.Abs(label.LineHeight - LogLineHeight) > 0.001)
			{
				label.LineHeight = LogLineHeight;
			}
			if (label.Margin.Left != LogInset || label.Margin.Top != LogInset)
			{
				label.Margin = new Thickness(LogInset, LogInset);
			}
			Color textColor = Theme("TextTertiary", "#8A9099");
			if (label.TextColor != textColor)
			{
				label.TextColor = textColor;
			}
		}
		catch
		{
		}
	}

	private static Color Theme(string key, string fallbackHex)
	{
		try
		{
			ResourceDictionary resources = Application.Current?.Resources;
			if (resources != null && resources.TryGetValue(key, out object value) && value is Color color)
			{
				return color;
			}
		}
		catch
		{
		}
		return Color.FromArgb(fallbackHex);
	}

	public static async Task ScrollToBottomAsync(ScrollView scroll)
	{
		await Task.Yield();
		double y = BottomOffset(scroll);
		if (!(y <= 0.0))
		{
			await scroll.ScrollToAsync(0.0, y, animated: false);
			double num = BottomOffset(scroll);
			if (num > y + 2.0)
			{
				await scroll.ScrollToAsync(0.0, num, animated: false);
			}
		}
	}

	private static double BottomOffset(ScrollView scroll)
	{
		try
		{
			return Math.Max(0.0, scroll.ContentSize.Height - scroll.Height);
		}
		catch
		{
			return 0.0;
		}
	}

	private static bool IsAtBottom(ScrollView? scroll)
	{
		try
		{
			if (scroll == null)
			{
				return true;
			}
			double height = scroll.ContentSize.Height;
			if (height <= 0.0)
			{
				return true;
			}
			double height2 = scroll.Height;
			if (height2 <= 0.0)
			{
				return true;
			}
			if (height <= height2 + BottomSlop)
			{
				return true;
			}
			return scroll.ScrollY + height2 >= height - BottomSlop;
		}
		catch
		{
			return true;
		}
	}
}
