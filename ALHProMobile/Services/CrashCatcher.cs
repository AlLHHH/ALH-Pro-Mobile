using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;
using Android.Runtime;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class CrashCatcher
{
	private static int _installed;

	private static int _recording;

	private static int _dialogShown;

	public static string? LastCrashPath { get; private set; }

	private static string PendingMarker => Path.Combine(LogDirSafe(), "last_crash.txt");

	public static void Install()
	{
		if (Interlocked.Exchange(ref _installed, 1) == 1)
		{
			return;
		}
		try
		{
			AndroidEnvironment.UnhandledExceptionRaiser += OnAndroidUnhandled;
		}
		catch
		{
		}
		try
		{
			AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandled;
		}
		catch
		{
		}
		try
		{
			TaskScheduler.UnobservedTaskException += OnTaskUnobserved;
		}
		catch
		{
		}
	}

	private static void OnAndroidUnhandled(object? sender, RaiseThrowableEventArgs e)
	{
		try
		{
			Record("AndroidEnvironment.UnhandledExceptionRaiser", e.Exception);
		}
		catch
		{
		}
	}

	private static void OnDomainUnhandled(object? sender, UnhandledExceptionEventArgs e)
	{
		try
		{
			Record("AppDomain.CurrentDomain.UnhandledException", e.ExceptionObject as Exception);
		}
		catch
		{
		}
	}

	private static void OnTaskUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
	{
		try
		{
			Record("TaskScheduler.UnobservedTaskException", e.Exception, markPending: false);
		}
		catch
		{
		}
		try
		{
			e.SetObserved();
		}
		catch
		{
		}
	}

	public static void Record(string source, Exception? ex, bool markPending = true, string? extra = null)
	{
		if (Interlocked.Exchange(ref _recording, 1) == 1)
		{
			return;
		}
		try
		{
			string text = LogPrivacy.FilterText(BuildReport(source, ex, extra));
			string text2 = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
			try
			{
				string text3 = LogDirSafe();
				Directory.CreateDirectory(text3);
				string text4 = Path.Combine(text3, "crash_" + text2 + ".txt");
				File.WriteAllText(text4, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				LastCrashPath = text4;
				if (markPending)
				{
					try
					{
						File.WriteAllText(Path.Combine(text3, "last_crash.txt"), text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
					}
					catch
					{
					}
				}
			}
			catch
			{
			}
			try
			{
				SaveToDownload(text, "ALHPro_crash_" + text2 + ".txt");
			}
			catch
			{
			}
			try
			{
				ShowDialog("ALH Pro 崩溃了", text);
			}
			catch
			{
			}
		}
		catch
		{
		}
		finally
		{
			Interlocked.Exchange(ref _recording, 0);
		}
	}

	private static string BuildReport(string source, Exception? ex, string? extra)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("========== ALH Pro 崩溃报告 ==========");
		try
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(9, 1, stringBuilder2);
			handler.AppendLiteral("时间     : ");
			handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss.fff");
			stringBuilder3.AppendLine(ref handler);
		}
		catch
		{
		}
		try
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder4 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(9, 1, stringBuilder2);
			handler.AppendLiteral("来源     : ");
			handler.AppendFormatted(source);
			stringBuilder4.AppendLine(ref handler);
		}
		catch
		{
		}
		if (!string.IsNullOrEmpty(extra))
		{
			try
			{
				StringBuilder stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder5 = stringBuilder2;
				StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(9, 1, stringBuilder2);
				handler.AppendLiteral("附加     : ");
				handler.AppendFormatted(extra);
				stringBuilder5.AppendLine(ref handler);
			}
			catch
			{
			}
		}
		try
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder6 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(32, 1, stringBuilder2);
			handler.AppendLiteral("进程     : com.alhhh.alhpro (pid ");
			handler.AppendFormatted(Process.MyPid());
			handler.AppendLiteral(")");
			stringBuilder6.AppendLine(ref handler);
		}
		catch
		{
		}
		try
		{
			bool flag;
			try
			{
				flag = Looper.MyLooper() == Looper.MainLooper;
			}
			catch
			{
				flag = false;
			}
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder7 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(14, 2, stringBuilder2);
			handler.AppendLiteral("线程     : 托管 ");
			handler.AppendFormatted(Thread.CurrentThread.ManagedThreadId);
			handler.AppendLiteral("(");
			handler.AppendFormatted(flag ? "UI 线程" : "后台线程");
			handler.AppendLiteral(")");
			stringBuilder7.AppendLine(ref handler);
		}
		catch
		{
		}
		try
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder8 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(9, 1, stringBuilder2);
			handler.AppendLiteral("设备     : ");
			handler.AppendFormatted(DeviceCapabilities.Describe());
			stringBuilder8.AppendLine(ref handler);
		}
		catch
		{
		}
		try
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder9 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(7, 1, stringBuilder2);
			handler.AppendLiteral("日志目录 : ");
			handler.AppendFormatted(LogDirSafe());
			stringBuilder9.AppendLine(ref handler);
		}
		catch
		{
		}
		if (ex == null)
		{
			stringBuilder.AppendLine();
			stringBuilder.AppendLine("异常对象 : (无托管异常)");
			stringBuilder.AppendLine("说明     : 没有拿到托管异常 —— 大概率崩在原生层");
			stringBuilder.AppendLine("           (libncnn/librifewarp/Vulkan/MediaCodec 等 native 代码里 abort),");
			stringBuilder.AppendLine("           这种情况 C# 这套捕获抓不到,只能靠 logcat 或 tombstone。");
		}
		else
		{
			Exception ex2 = ex;
			int num = 0;
			while (ex2 != null && num < 5)
			{
				stringBuilder.AppendLine();
				stringBuilder.AppendLine((num == 0) ? ("异常类型 : " + ex2.GetType().FullName) : $"内层异常{num} : {ex2.GetType().FullName}");
				try
				{
					StringBuilder stringBuilder2 = stringBuilder;
					StringBuilder stringBuilder10 = stringBuilder2;
					StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(11, 1, stringBuilder2);
					handler.AppendLiteral("Message  : ");
					handler.AppendFormatted(ex2.Message);
					stringBuilder10.AppendLine(ref handler);
				}
				catch
				{
				}
				try
				{
					stringBuilder.AppendLine("--- StackTrace ---");
					stringBuilder.AppendLine(string.IsNullOrWhiteSpace(ex2.StackTrace) ? "(无堆栈)" : ex2.StackTrace);
				}
				catch
				{
				}
				ex2 = ex2.InnerException;
				num++;
			}
		}
		try
		{
			string text = AppDebug.Recent(50);
			if (text.Length > 0)
			{
				stringBuilder.AppendLine();
				stringBuilder.AppendLine("--- 最近日志(尾部 50 行) ---");
				stringBuilder.AppendLine(text);
			}
		}
		catch
		{
		}
		stringBuilder.AppendLine("========== 报告结束 ==========");
		return stringBuilder.ToString();
	}

	private static void SaveToDownload(string text, string fileName)
	{
		byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
		try
		{
			string text2 = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath;
			if (!string.IsNullOrEmpty(text2) && Directory.Exists(text2))
			{
				File.WriteAllBytes(Path.Combine(text2, fileName), bytes);
				return;
			}
		}
		catch
		{
		}
		try
		{
			if (Build.VERSION.SdkInt < BuildVersionCodes.Q)
			{
				return;
			}
			ContentResolver contentResolver = Android.App.Application.Context?.ContentResolver;
			if (contentResolver == null)
			{
				return;
			}
			ContentValues contentValues = new ContentValues();
			contentValues.Put("_display_name", fileName);
			contentValues.Put("mime_type", "text/plain");
			contentValues.Put("relative_path", Android.OS.Environment.DirectoryDownloads + "/");
			Android.Net.Uri uri = Android.Net.Uri.Parse("content://media/external/downloads");
			if (uri == null)
			{
				return;
			}
			Android.Net.Uri uri2 = contentResolver.Insert(uri, contentValues);
			if (uri2 == null)
			{
				return;
			}
			using Stream stream = contentResolver.OpenOutputStream(uri2);
			if (stream != null)
			{
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush();
			}
		}
		catch
		{
		}
	}

	private static void ShowDialog(string title, string text)
	{
		string body = HeadLines(text, 14) + "\n\n完整报告已存到:\n<应用数据>/logs/crash_*.txt\n以及手机的「下载」目录(ALHPro_crash_*.txt)";
		try
		{
			MainThread.BeginInvokeOnMainThread(Show);
		}
		catch
		{
		}
		try
		{
			new Handler(Looper.MainLooper).PostDelayed(Show, 1200L);
		}
		catch
		{
		}
		void Show()
		{
			try
			{
				Activity activity = CurrentActivity();
				if (Interlocked.Exchange(ref _dialogShown, 1) != 1 && activity != null)
				{
					int num = 0;
					try
					{
						num = activity.Resources?.GetIdentifier("ALHDialog", "style", activity.PackageName) ?? 0;
					}
					catch
					{
					}
					AlertDialog.Builder obj4 = ((num != 0) ? new AlertDialog.Builder(activity, num) : new AlertDialog.Builder(activity));
					obj4.SetTitle(title);
					obj4.SetMessage(body);
					obj4.SetPositiveButton("确定", (IDialogInterfaceOnClickListener)null);
					obj4.SetCancelable(false);
					obj4.Show();
				}
			}
			catch
			{
			}
		}
	}

	public static void ShowLastCrashIfAny()
	{
		try
		{
			string pendingMarker = PendingMarker;
			if (!File.Exists(pendingMarker))
			{
				return;
			}
			string text;
			try
			{
				text = LogPrivacy.FilterText(File.ReadAllText(pendingMarker));
			}
			catch
			{
				return;
			}
			try
			{
				File.Delete(pendingMarker);
			}
			catch
			{
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				return;
			}
			try
			{
				new Handler(Looper.MainLooper).PostDelayed(delegate
				{
					ShowDialog("上次启动崩溃了(报告见下)", text);
				}, 900L);
			}
			catch
			{
			}
		}
		catch
		{
		}
	}

	private static string LogDirSafe()
	{
		try
		{
			return Path.Combine(FileSystem.AppDataDirectory, "logs");
		}
		catch
		{
		}
		try
		{
			return Path.Combine(Android.App.Application.Context.FilesDir.AbsolutePath, "logs");
		}
		catch
		{
		}
		try
		{
			return Path.Combine(Path.GetTempPath(), "alhpro-logs");
		}
		catch
		{
		}
		return "alhpro-logs";
	}

	private static Activity? CurrentActivity()
	{
		try
		{
			Activity currentActivity = Platform.CurrentActivity;
			if (currentActivity != null)
			{
				return currentActivity;
			}
		}
		catch
		{
		}
		return null;
	}

	private static string HeadLines(string text, int n)
	{
		try
		{
			string[] array = text.Replace("\r\n", "\n").Split('\n');
			return string.Join("\n", array.Take(Math.Min(n, array.Length)));
		}
		catch
		{
			return (text.Length > 600) ? text.Substring(0, 600) : text;
		}
	}
}
