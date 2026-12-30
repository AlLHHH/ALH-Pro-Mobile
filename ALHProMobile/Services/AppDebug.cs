using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.OS;
using Java.Lang;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Services;

public static class AppDebug
{
	public enum LogTarget
	{
		Ui,
		Detail
	}

	public static readonly bool StartupLogInitEnabled = true;

	private const int MemLines = 400;

	public const long MaxFileBytes = 31457280L;

	public const long TrimBytes = 20971520L;

	private const int CheckEvery = 50;

	private const int TailReadMax = 1048576;

	private static readonly List<string> Buffer = new List<string>();

	private static readonly object Lock = new object();
	private static TaskLogTail _taskLogs = new();

	internal static string[] RecentTasks()
	{
		EnsureTailLoaded();
		lock (Lock) return _taskLogs.Snapshot();
	}

	private static StreamWriter? _writer;

	private static long _bytes;

	private static int _sinceCheck;

	private static int _trimming;

	private static volatile bool _inited;

	private static bool _tailLoaded;

	private static string? _initError;

	private static volatile string? _live;

	public const int UiMaxChinese = 60;

	private static readonly Queue<string> _errors = new Queue<string>();

	private const int MaxErrors = 6;

	private static readonly Queue<string> _actions = new Queue<string>();

	private const int MaxActions = 30;

	public static string LogDir => Path.Combine(FileSystem.AppDataDirectory, "logs");

	public static string LogPath => Path.Combine(LogDir, "alhpro.log");

	public static long FileBytes
	{
		get
		{
			try
			{
				return File.Exists(LogPath) ? new FileInfo(LogPath).Length : 0;
			}
			catch
			{
				return 0L;
			}
		}
	}

	public static string? InitError => _initError == null ? null : "日志写入失败";

	public static string LiveLine
	{
		get
		{
			string live = _live;
			if (!string.IsNullOrEmpty(live))
			{
				return $"[{DateTime.Now:HH:mm:ss.fff}] · 进行 {live}";
			}
			return "";
		}
	}

	public static DateTime? ProcessStartTime { get; private set; }

	public static DateTime? FirstLogTime { get; private set; }

	public static string LastExitText { get; private set; } = "未知(尚未探测)";

	public static bool SafeGraphics { get; private set; }

	public static void EnsureInitAtStartup()
	{
		try
		{
			ProbeLastExit();
		}
		catch
		{
		}
		if (!StartupLogInitEnabled)
		{
			return;
		}
		try
		{
			EnsureInit();
		}
		catch
		{
		}
	}

	private static void EnsureInit()
	{
		if (_inited) return;
		lock (Lock)
		{
			if (_inited) return;
			InitializeLog();
			_inited = true;
		}
	}

	private static void InitializeLog()
	{
		try
		{
			Directory.CreateDirectory(LogDir);
		}
		catch (System.Exception ex)
		{
			_initError = "建目录失败 " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0];
			return;
		}
		try
		{
			if (File.Exists(LogPath))
			{
				_bytes = new FileInfo(LogPath).Length;
			}
		}
		catch
		{
		}
		try
		{
			EnsureTailLoaded();
		}
		catch
		{
		}
		try
		{
			_writer = new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
			{
				AutoFlush = true
			};
			_initError = null;
		}
		catch (System.Exception ex2)
		{
			_writer = null;
			_initError = "开日志文件失败 " + ex2.GetType().Name + ": " + ex2.Message.Split('\n')[0];
			return;
		}
		try
		{
			string value = "?";
			try
			{
				value = AppInfo.Current.VersionString;
			}
			catch
			{
			}
			Append($"===== 应用启动 {value} =====");
			if (SafeGraphics) Append("上次启动异常，本次暂停液态玻璃，可在主题和样式中恢复");
			if (LogPrivacy.IsSafe(LastExitText)) Append("上次退出: " + LastExitText);
		}
		catch
		{
		}
	}

	private static void EnsureTailLoaded()
	{
		if (_tailLoaded)
		{
			return;
		}
		_tailLoaded = true;
		try
		{
			if (!File.Exists(LogPath))
			{
				return;
			}
			string text = ReadFileTail(1200);
			if (text.Length == 0)
			{
				return;
			}
			lock (Lock)
			{
				Buffer.Clear();
				string[] array = text.Split('\n');
				foreach (string text2 in array)
				{
					if (!IsDetailLine(text2) || text2.Contains("] · 明细 ===== ", StringComparison.Ordinal))
						_taskLogs.Observe(ShortForUi(text2));
					// Older logs contain startup headers with internal package revisions.
					// Keep the diagnostic file intact, but omit those headers from the UI.
					if (text2.Length > 0 && !IsDetailLine(text2)
						&& !text2.StartsWith("===== 应用启动 ", StringComparison.Ordinal)
						&& !text2.Contains("版本: v", StringComparison.Ordinal))
					{
						Buffer.Add(ShortForUi(text2));
					}
				}
				_taskLogs.Finish();
				if (Buffer.Count > 400)
				{
					Buffer.RemoveRange(0, Buffer.Count - 400);
				}
			}
		}
		catch
		{
		}
	}

	public static void Live(string? text)
	{
		_live = LogPrivacy.IsSafe(text) ? text : null;
	}

	public static void Log(string msg, LogTarget target = LogTarget.Ui)
	{
		try
		{
			if (!LogPrivacy.IsSafe(msg)) return;
			EnsureInit();
			if (!FirstLogTime.HasValue)
			{
				FirstLogTime = DateTime.Now;
			}
			string line = $"[{DateTime.Now:HH:mm:ss.fff}] {Decorate(msg, target)}";
			bool visible = target == LogTarget.Ui || IsWarnOrError(line);
			// 同一行同时进 logcat(tag ALHPro):部分 Release ROM(如 vivo)会丢弃 Log.Debug，
			//   重要/警告/错误行用 Log.Info 保证真机 logcat 可见，明细行维持 Log.Debug。
			try
			{
				if (visible) Android.Util.Log.Info("ALHPro", line);
				else Android.Util.Log.Debug("ALHPro", line);
			}
			catch { }
			if (visible || msg.StartsWith("===== ", StringComparison.Ordinal))
			{
				string compact = ShortForUi(line);
				lock (Lock)
				{
					_taskLogs.Observe(compact);
					if (visible)
					{
						Buffer.Add(compact);
						_uiLogSequence++;
					}
					if (Buffer.Count > 400)
					{
						Buffer.RemoveAt(0);
					}
				}
			}
			Append(line);
		}
		catch
		{
		}
	}

	public static void LogD(string msg)
	{
		Log(msg, LogTarget.Detail);
	}

	private static bool IsWarnOrError(string line)
	{
		if (!line.Contains("⚠ 警告 ", StringComparison.Ordinal))
		{
			return line.Contains("❌ 错误 ", StringComparison.Ordinal);
		}
		return true;
	}

	private static string ShortForUi(string line)
	{
		int num = 0;
		for (int i = 0; i < line.Length; i++)
		{
			if (line[i] >= '一' && line[i] <= '鿿')
			{
				num++;
				if (num == 60)
				{
					return line.Substring(0, i + 1) + "…";
				}
			}
		}
		return line;
	}

	private static bool IsDetailLine(string line)
	{
		int num = line.IndexOf("] ", StringComparison.Ordinal);
		if (num > 0 && line.Length > num + 2 && line[num + 2] == '·')
		{
			return line.AsSpan(num + 2).StartsWith("· 明细");
		}
		return false;
	}

	private static string Decorate(string? msg, LogTarget target = LogTarget.Ui)
	{
		string text = msg ?? "";
		string text2 = text.TrimStart();
		if (text.Length > 0 && text[0] == ' ')
		{
			return text;
		}
		if (text2.StartsWith("⚠", StringComparison.Ordinal))
		{
			return "⚠ 警告 " + text2.Substring(1).TrimStart();
		}
		if (text2.StartsWith("❌", StringComparison.Ordinal))
		{
			return "❌ 错误 " + text2.Substring(1).TrimStart();
		}
		if (text2.StartsWith("!!", StringComparison.Ordinal))
		{
			return "❌ 错误 " + text2.Substring(2).TrimStart();
		}
		if (target != LogTarget.Detail)
		{
			return "· 信息 " + text2;
		}
		return "· 明细 " + text2;
	}

	public static string ExitSummary { get; private set; } = "暂无上次任务中断记录";
	internal static void MarkTask(bool running)
	{
		try
		{
			string marker = Path.Combine(LogDir, "active-job");
			if (running)
			{
				Directory.CreateDirectory(LogDir);
				File.WriteAllText(marker, $"{System.Environment.ProcessId},{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
			}
			else File.Delete(marker);
		}
		catch (System.Exception e) { LogD("任务状态记录失败 " + e.Message); }
	}

	public static void ProbeLastExit()
	{
		try
		{
			DateTime? processStartTime = ProcessStartTime;
			DateTime valueOrDefault = processStartTime.GetValueOrDefault();
			if (!processStartTime.HasValue)
			{
				valueOrDefault = DateTime.Now;
				ProcessStartTime = valueOrDefault;
			}
		}
		catch
		{
		}
		try
		{
			string logDir = LogDir;
			bool flag = false;
			try
			{
				flag = File.Exists(Path.Combine(logDir, "last_crash.txt"));
			}
			catch
			{
			}
			string text = "";
			DateTime dateTime = DateTime.MinValue;
			try
			{
				if (Directory.Exists(logDir))
				{
					string[] files = Directory.GetFiles(logDir, "crash_*.txt");
					foreach (string path in files)
					{
						DateTime lastWriteTime;
						try
						{
							lastWriteTime = File.GetLastWriteTime(path);
						}
						catch
						{
							continue;
						}
						if (lastWriteTime > dateTime)
						{
							dateTime = lastWriteTime;
							text = Path.GetFileName(path);
						}
					}
				}
			}
			catch
			{
			}
			if (text.Length > 0)
			{
				LastExitText = $"检测到崩溃报告({dateTime:MM-dd HH:mm})—— 上次很可能是异常退出" + (flag ? " · 且有尚未展示的崩溃标记" : "");
			}
			else if (flag)
			{
				LastExitText = "有尚未展示的崩溃标记 —— 上次很可能是异常退出";
			}
			else
			{
				LastExitText = "无本地崩溃报告，无法判定退出原因";
			}
		}
		catch
		{
			LastExitText = "未知(读取失败)";
		}
		if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
		try
		{
			var context = Android.App.Application.Context;
			// Only a matching system crash/ANR within the previous launch window
			// qualifies. A swipe away, ordinary reboot or old crash file does not.
			const string launchKey = "last_process_launch";
			var previous = AppSettings.ReadPreference(launchKey, "");
			Preferences.Default.Set(launchKey, $"{System.Environment.ProcessId},{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
			var manager = context.GetSystemService("activity") as ActivityManager;
			var exits = manager?.GetHistoricalProcessExitReasons(context.PackageName, 0, 8);
			if (exits == null) return;
			// A stale job marker may refer to a much older process. Decide
			// startup recovery independently, before reading that marker.
			SafeGraphics = ExitReason.StartupFailure(previous,
				exits.Where(e => e.ProcessName == context.PackageName)
					.Select(e => (e.Pid, e.Timestamp, (int)e.Reason)));
			string marker = Path.Combine(LogDir, "active-job");
			var parts = File.Exists(marker) ? File.ReadAllText(marker).Split(',') : Array.Empty<string>();
			int pid = 0;
			long start = 0;
			bool interrupted = parts.Length == 2 && int.TryParse(parts[0], out pid) && long.TryParse(parts[1], out start);
			if (interrupted) ExitSummary = "上次任务未结束，系统未提供匹配的退出记录";
			foreach (var exit in exits)
			{
				if (exit.ProcessName != context.PackageName) continue;
				if (interrupted && !ExitReason.Matches(pid, start, exit.Pid, exit.Timestamp)) continue;
				string desc = (exit.Description ?? "").Replace('\n', ' ').Replace('\r', ' ');
				string reason = ExitReason.Label((int)exit.Reason, desc);
				var date = DateTimeOffset.FromUnixTimeMilliseconds(exit.Timestamp).LocalDateTime;
				if (interrupted) ExitSummary = $"上次任务中断 {date:MM-dd HH:mm} " + ExitReason.Summary((int)exit.Reason, reason);
				LastExitText += (interrupted ? " 匹配上次任务 " : " 未关联任务 ") + $"系统最近记录 {date:yyyy-MM-dd HH:mm:ss} pid={exit.Pid} {reason}({(int)exit.Reason}) status={exit.Status} RSS={exit.Rss} KiB PSS={exit.Pss} KiB";
				return;
			}
		}
		catch (System.Exception error)
		{
			LastExitText += " · 读取系统退出历史失败 " + error.GetType().Name;
		}
	}

	public static string SizeText(long bytes)
	{
		if (bytes < 1048576)
		{
			if (bytes >= 1024)
			{
				return $"{(double)bytes / 1024.0:0.#}KB";
			}
			return $"{bytes}B";
		}
		return $"{(double)bytes / 1048576.0:0.##}MB";
	}

	public static string FileSizeText(string? path)
	{
		try
		{
			return string.IsNullOrEmpty(path) ? "未知" : SizeText(new FileInfo(path).Length);
		}
		catch
		{
			return "未知";
		}
	}

	public static void LogModelFiles(string label, params string?[] paths)
	{
		try
		{
			System.Text.StringBuilder stringBuilder = new System.Text.StringBuilder();
			foreach (string text in paths)
			{
				if (!string.IsNullOrEmpty(text))
				{
					string value = "?";
					try
					{
						value = Path.GetFileName(text);
					}
					catch
					{
					}
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(" + ");
					}
					System.Text.StringBuilder stringBuilder2 = stringBuilder;
					System.Text.StringBuilder.AppendInterpolatedStringHandler handler = new System.Text.StringBuilder.AppendInterpolatedStringHandler(1, 2, stringBuilder2);
					handler.AppendFormatted(value);
					handler.AppendLiteral(" ");
					handler.AppendFormatted(FileSizeText(text));
					stringBuilder2.Append(ref handler);
				}
			}
			if (stringBuilder.Length > 0)
			{
				LogD($"模型文件[{label}]: {stringBuilder}");
			}
		}
		catch
		{
		}
	}

	public static void LogException(string where, System.Exception ex, int stackLines = 3)
	{
		try
		{
			RecordError(where, ex);
			Log("❌ 异常位置: " + where);
			try
			{
				Log("  类型: " + ex.GetType().FullName);
			}
			catch
			{
			}
			try
			{
				Log("  消息: " + ex.Message.Split('\n')[0]);
			}
			catch
			{
			}
			try
			{
				string[] array = (ex.StackTrace ?? "").Replace("\r\n", "\n").Split('\n');
				for (int i = 0; i < Math.Min(stackLines, array.Length); i++)
				{
					if (array[i].Trim().Length > 0)
					{
						Log("  堆栈: " + array[i].Trim());
					}
				}
			}
			catch
			{
			}
			try
			{
				if (ex.InnerException != null)
				{
					Log("  内层: " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message.Split('\n')[0]);
				}
			}
			catch
			{
			}
		}
		catch
		{
		}
	}

	internal static string ExText(System.Exception ex)
	{
		try
		{
			string text = (ex.Message ?? "").Replace("\r", "").Replace("\n", " ").Trim();
			string name = ex.GetType().Name;
			if (text.Length == 0)
			{
				System.Exception innerException = ex.InnerException;
				int num = 0;
				while (innerException != null && num++ < 3)
				{
					string text2 = (innerException.Message ?? "").Replace("\r", "").Replace("\n", " ").Trim();
					if (text2.Length > 0)
					{
						return $"{name}({innerException.GetType().Name}: {text2})";
					}
					innerException = innerException.InnerException;
				}
				return name;
			}
			if (text.Length > 160)
			{
				text = text.Substring(0, 160) + "…";
			}
			return name + ": " + text;
		}
		catch
		{
			return "异常";
		}
	}

	private static void RecordError(string where, System.Exception ex)
	{
		try
		{
			string text = "";
			string[] array = (ex.StackTrace ?? "").Replace("\r\n", "\n").Split('\n');
			foreach (string text2 in array)
			{
				if (text2.Trim().Length > 0)
				{
					text = text2.Trim();
					break;
				}
			}
			string item = LogPrivacy.FilterText($"{DateTime.Now:HH:mm:ss} · {where} · {ExText(ex)}" + ((text.Length > 0) ? ("\n    " + text) : ""));
			if (item.Length == 0) return;
			lock (_errors)
			{
				_errors.Enqueue(item);
				while (_errors.Count > 6)
				{
					_errors.Dequeue();
				}
			}
		}
		catch
		{
		}
	}

	public static void LogAction(string what)
	{
		try
		{
			string text = (what ?? "").Replace("\r", "").Replace("\n", " ").Trim();
			if (!LogPrivacy.IsSafe(text)) return;
			lock (_actions)
			{
				_actions.Enqueue($"{DateTime.Now:HH:mm:ss} · [操作] {text}");
				while (_actions.Count > 30)
				{
					_actions.Dequeue();
				}
			}
			Log("[操作] " + text);
		}
		catch
		{
		}
	}

	public static string RecentActionsText()
	{
		try
		{
			lock (_actions)
			{
				return (_actions.Count == 0) ? "(本次运行没有记录到操作)" : string.Join("\n", _actions);
			}
		}
		catch
		{
			return "(读取失败)";
		}
	}

	public static string RecentErrorsText()
	{
		try
		{
			lock (_errors)
			{
				return (_errors.Count == 0) ? "(本次运行没有记录到异常)" : string.Join("\n", _errors);
			}
		}
		catch
		{
			return "(读取失败)";
		}
	}

	public static string FailText(System.Exception ex)
	{
		return ExText(ex);
	}

	public static string EnvironmentBlock()
	{
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		string value = "未知";
		string value3 = "未知";
		string value4 = "未知";
		try
		{
			value = AppInfo.Current.VersionString;
		}
		catch
		{
		}
		try
		{
			value3 = AppInfo.Current.PackageName;
		}
		catch
		{
		}
		try
		{
			value4 = Android.OS.Process.MyPid().ToString();
		}
		catch
		{
		}
		L($"版本: {value} · 包名 {value3} · pid {value4}");
		try
		{
			L("电池优化: " + (JobHost.IsBatteryExempt() ? "已豁免(仍受系统资源与厂商策略限制)" : "未豁免，息屏后后台任务可能受限"));
		}
		catch
		{
		}
		string text = "未知";
		string text2 = "未知";
		try
		{
			DateTime? processStartTime = ProcessStartTime;
			if (processStartTime.HasValue)
			{
				DateTime valueOrDefault = processStartTime.GetValueOrDefault();
				text = valueOrDefault.ToString("yyyy-MM-dd HH:mm:ss");
				text2 = (DateTime.Now - valueOrDefault).ToString("hh\\:mm\\:ss");
			}
		}
		catch
		{
		}
		L("进程启动: " + text + " · 已运行 " + text2);
		L("上次退出: " + LastExitText);
		try
		{
			L(DeviceCapabilities.Describe());
		}
		catch
		{
			L("设备: 未知");
		}
		L("内存: " + MemoryText());
		L("存储: " + StorageText());
		L("屏幕: " + ScreenText());
		L("日志大小: " + SizeText(FileBytes));
		return sb.ToString().TrimEnd();
		void L(string s)
		{
			try
			{
				sb.AppendLine(s);
			}
			catch
			{
			}
		}
	}

	private static string MemoryText()
	{
		List<string> list = new List<string>();
		try
		{
			ActivityManager obj = Android.App.Application.Context?.GetSystemService("activity") as ActivityManager;
			ActivityManager.MemoryInfo memoryInfo = new ActivityManager.MemoryInfo();
			obj?.GetMemoryInfo(memoryInfo);
			list.Add("系统可用 " + SizeText(memoryInfo.AvailMem) + "/总 " + SizeText(memoryInfo.TotalMem) + ((memoryInfo.TotalMem > 0) ? $"(可用 {(double)memoryInfo.AvailMem * 100.0 / (double)memoryInfo.TotalMem:0.#}%)" : "") + " · 低内存阈值 " + SizeText(memoryInfo.Threshold) + (memoryInfo.LowMemory ? " · ⚠ 当前处于低内存状态" : ""));
		}
		catch
		{
		}
		try
		{
			Runtime runtime = Runtime.GetRuntime();
			if (runtime != null)
			{
				list.Add("Java 堆 已用 " + SizeText(runtime.TotalMemory() - runtime.FreeMemory()) + "/上限 " + SizeText(runtime.MaxMemory()));
			}
		}
		catch
		{
		}
		try
		{
			list.Add("托管堆 " + SizeText(GC.GetTotalMemory(forceFullCollection: false)));
		}
		catch
		{
		}
		if (list.Count <= 0)
		{
			return "未知";
		}
		return string.Join(" · ", list);
	}

	private static string StorageText()
	{
		try
		{
			DriveInfo driveInfo = new DriveInfo(FileSystem.CacheDirectory);
			return "缓存分区剩余 " + SizeText(driveInfo.AvailableFreeSpace) + "/总 " + SizeText(driveInfo.TotalSize);
		}
		catch
		{
			return "未知";
		}
	}

	private static string ScreenText()
	{
		try
		{
			DisplayInfo mainDisplayInfo = DeviceDisplay.Current.MainDisplayInfo;
			return $"{mainDisplayInfo.Width:0}×{mainDisplayInfo.Height:0} px · 密度 {mainDisplayInfo.Density:0.##} · {mainDisplayInfo.RefreshRate:0.#}Hz · {mainDisplayInfo.Rotation}";
		}
		catch
		{
			return "未知";
		}
	}

	public static void LogSessionHeader(string task)
	{
		try
		{
			LogD($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {task} =====");
		}
		catch
		{
		}
		try
		{
			string[] array = EnvironmentBlock().Split('\n');
			for (int i = 0; i < array.Length; i++)
			{
				string text = array[i].TrimEnd('\r');
				if (text.Length > 0)
				{
					LogD("  " + text);
				}
			}
		}
		catch
		{
		}
	}

	public static void Clear()
	{
		try
		{
			_tailLoaded = true;
			_live = null;
			lock (Lock)
			{
				_taskLogs = new();
				Buffer.Clear();
			}
		}
		catch
		{
		}
	}

	public static void ClearFile()
	{
		try
		{
			EnsureInit();
			lock (Lock)
			{
				_writer?.Dispose();
				_writer = null;
				try
				{
					if (File.Exists(LogPath))
					{
						File.Delete(LogPath);
					}
				}
				catch
				{
				}
				_writer = new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
				{
					AutoFlush = true
				};
				_bytes = 0L;
				Buffer.Clear();
			}
			Append($"[{DateTime.Now:HH:mm:ss}] (日志文件已被手动清空)");
		}
		catch
		{
		}
	}

	private static long _uiLogSequence;
	internal static long UiLogSequence { get { lock (Lock) return _uiLogSequence; } }

	public static string Recent(int n = 10, long? since = null)
	{
		try
		{
			EnsureTailLoaded();
			lock (Lock)
			{
				if (Buffer.Count == 0)
				{
					return "";
				}
				int num = Math.Min(n, Buffer.Count);
				if (since.HasValue) num = (int)Math.Clamp(_uiLogSequence - since.Value, 0L, num);
				return string.Join("\n", Buffer.GetRange(Buffer.Count - num, num));
			}
		}
		catch
		{
			return "";
		}
	}

	public static string ReadFileTail(int lines = 400)
	{
		try
		{
			if (!File.Exists(LogPath))
			{
				return "";
			}
			long length = new FileInfo(LogPath).Length;
			int num = (int)Math.Min(length, Math.Max(65536L, Math.Min(1048576L, (long)lines * 220L)));
			using FileStream fileStream = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			fileStream.Seek(-num, SeekOrigin.End);
			byte[] array = new byte[num];
			int count = fileStream.Read(array, 0, num);
			string[] array2 = Encoding.UTF8.GetString(array, 0, count).Split('\n');
			bool num2 = num < length;
			List<string> list = new List<string>();
			for (int i = (num2 ? 1 : 0); i < array2.Length; i++)
			{
				string text = array2[i].TrimEnd('\r');
				if (i + 1 < array2.Length && LogPrivacy.IsStoredRecord(text))
				{
					list.Add(text);
				}
			}
			if (list.Count > lines)
			{
				list.RemoveRange(0, list.Count - lines);
			}
			return string.Join("\n", list);
		}
		catch
		{
			return "";
		}
	}

	public static void ExportLog(Stream destination)
	{
		Flush();
		using var source = File.Open(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		try
		{
			string version = AppInfo.Current.VersionString;
			byte[] header = Encoding.UTF8.GetBytes($"===== ALH Pro {version} 日志 =====\n");
			destination.Write(header, 0, header.Length);
		}
		catch
		{
		}
		LogPrivacy.Export(source, destination);
	}

	private static void Append(string line)
	{
		try
		{
			lock (Lock)
			{
				if (_writer != null)
				{
					_writer.WriteLine(line);
					_bytes += Encoding.UTF8.GetByteCount(line) + 1;
					if (++_sinceCheck >= 50 && _bytes > 31457280)
					{
						_sinceCheck = 0;
						StartTrim();
					}
				}
			}
		}
		catch
		{
		}
	}

	private static void StartTrim()
	{
		if (Interlocked.Exchange(ref _trimming, 1) == 1)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				TrimOldest(20971520L);
			}
			catch
			{
			}
			finally
			{
				Interlocked.Exchange(ref _trimming, 0);
			}
		});
	}

	public static void Flush()
	{
		try
		{
			lock (Lock)
			{
				_writer?.Flush();
			}
		}
		catch
		{
		}
	}

	private static void TrimOldest(long dropBytes)
	{
		string text = LogPath + ".tmp";
		lock (Lock)
		{
			_writer?.Flush();
		}
		long num2;
		using (FileStream fileStream = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
		{
			if (fileStream.Length <= dropBytes)
			{
				return;
			}
			fileStream.Seek(dropBytes, SeekOrigin.Begin);
			int num;
			while ((num = fileStream.ReadByte()) >= 0 && num != 10)
			{
			}
			num2 = fileStream.Length - fileStream.Position;
			using FileStream destination = new FileStream(text, FileMode.Create, FileAccess.Write, FileShare.None);
			fileStream.CopyTo(destination);
		}
		lock (Lock)
		{
			_writer?.Dispose();
			_writer = null;
			try
			{
				if (File.Exists(LogPath))
				{
					File.Delete(LogPath);
				}
			}
			catch
			{
			}
			File.Move(text, LogPath);
			_writer = new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
			{
				AutoFlush = true
			};
			_bytes = new FileInfo(LogPath).Length;
			_sinceCheck = 0;
		}
		Append($"[日志轮转] 超过 {30}MB,已删除最早的 {dropBytes / 1024 / 1024}MB,保留 {(double)num2 / 1024.0 / 1024.0:0.0}MB");
	}
}
