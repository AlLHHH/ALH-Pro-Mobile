using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;
using Android.Provider;
using Java.IO;
using Microsoft.Maui.ApplicationModel;

namespace ALHProMobile.Services;

public static class GallerySaver
{
	public readonly record struct SaveResult(string Path, bool InGallery, bool IndexPending = false);
	public readonly record struct SavedMedia(string Uri, string Mime, bool InGallery);
	internal readonly record struct PublishedItem(SavedMedia Media, bool IndexPending, string FallbackDir);
	private static IReadOnlyList<SavedMedia> _lastSaved = Array.Empty<SavedMedia>();

	internal static IReadOnlyList<SavedMedia> TakeLastSaved() =>
		Interlocked.Exchange(ref _lastSaved, Array.Empty<SavedMedia>());

	internal static async Task<PublishedItem> SaveOneAsync(string srcPath, string displayName, bool video, CancellationToken ct)
	{
		var result = await SaveAndroidAsync(srcPath, displayName, video, ct).ConfigureAwait(false);
		string fallbackDir = (!result.InGallery && !result.IndexPending) ? (Path.GetDirectoryName(result.Path) ?? "") : "";
		return new PublishedItem(new SavedMedia(result.Path, MimeOf(displayName), result.InGallery), result.IndexPending, fallbackDir);
	}

	public static async Task<SaveResult> SaveImageAsync(string path, string name)
	{
		await PrepareAsync();
		return await Task.Run(() => SaveAndroidAsync(path, name, false, CancellationToken.None));
	}

	public static async Task PrepareAsync()
	{
		if (!OperatingSystem.IsAndroidVersionAtLeast(29)) await TryRequestStoragePermission();
	}

	internal static async Task<string> SaveBatchAsync(List<string> results, bool video, CancellationToken ct)
	{
		Interlocked.Exchange(ref _lastSaved, Array.Empty<SavedMedia>());
		var saved = new List<SavedMedia>(results.Count);
		int outside = 0, unconfirmed = 0;
		string dir = "";
		string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
		try
		{
			for (int j = 0; j < results.Count; j++)
			{
				ct.ThrowIfCancellationRequested();
				string status = $"正在保存 {j + 1}/{results.Count} 到相册";
				JobMetrics.Stage(status);
				JobHost.Report(99, status);
				string name = $"ALHPro_{ts}_{j+1:00}" + Path.GetExtension(results[j]);
				var result = await SaveAndroidAsync(results[j], name, video, ct).ConfigureAwait(false);
				saved.Add(new SavedMedia(result.Path, MimeOf(name), result.InGallery));
				if (result.IndexPending) unconfirmed++;
				else if (!result.InGallery) { outside++; dir = Path.GetDirectoryName(result.Path); }
			}
		}
		finally
		{
			// A later cancellation cannot roll back previously published items.
			Interlocked.Exchange(ref _lastSaved, saved);
		}
		if (outside == 0 && unconfirmed == 0) return "已保存到手机相册";
		var notes = new List<string>();
		if (unconfirmed > 0) notes.Add($"{unconfirmed} 个视频已保存，相册尚未确认收录。");
		if (outside > 0) notes.Add($"其中 {outside} 个仅保存到应用目录，其他应用的相册可能看不到。\n{dir}");
		if (video) notes.Add("可点「分享」直接发送视频，无需从相册选择。");
		return string.Join("\n", notes);
	}

	private sealed class ScanResult : Java.Lang.Object, Android.Media.MediaScannerConnection.IOnScanCompletedListener
	{
		internal readonly TaskCompletionSource<string> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public void OnScanCompleted(string path, Android.Net.Uri uri) => Result.TrySetResult(uri?.ToString() ?? "");
	}

	private static async Task<SaveResult> ConfirmVideoAsync(Context context, string saved, long bytes, bool legacy, CancellationToken ct)
	{
		try
		{
			using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
			deadline.CancelAfter(3000);
			using var signal = new Android.OS.CancellationSignal();
			using var registration = deadline.Token.Register(signal.Cancel);
			VideoGalleryIndex Read(string raw)
			{
				using var uri = Android.Net.Uri.Parse(raw);
				string[] fields = legacy
					? ["mime_type", "_size", "duration", "width", "height"]
					: ["mime_type", "_size", "duration", "width", "height", "is_pending", "_data"];
				using var cursor = context.ContentResolver.Query(uri, fields, null, null, null, signal);
				if (cursor == null || !cursor.MoveToFirst()) return default;
				return new VideoGalleryIndex(cursor.GetString(0), cursor.GetLong(1), cursor.GetLong(2),
					cursor.GetInt(3), cursor.GetInt(4), !legacy && cursor.GetInt(5) != 0,
					legacy ? "" : cursor.GetString(6) ?? "");
			}
			async Task<string> Scan(string path)
			{
				deadline.Token.ThrowIfCancellationRequested();
				var listener = new ScanResult();
				Android.Media.MediaScannerConnection.ScanFile(context, [path], ["video/mp4"], listener);
				return await listener.Result.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
			}
			var index = await VideoGalleryIndex.ConfirmAsync(legacy ? "" : saved, legacy ? saved : "",
				bytes, Read, Scan, deadline.Token).ConfigureAwait(false);
			AppDebug.LogD(index.Ready ? "[相册] 视频已收录，格式、大小、时长和尺寸有效" : "[相册] 视频索引未就绪");
			if (index.Ready) return new SaveResult(index.Uri, true);
		}
		catch (Exception ex)
		{
			AppDebug.LogD("[相册] 未确认视频收录 " + ex.GetType().Name);
		}
		return new SaveResult(saved, false, IndexPending: true);
	}

	private static async Task CopyFileAsync(string src, string path, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		using var input = System.IO.File.OpenRead(src);
		var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
		try
		{
			using (output) await BatchLifetime.CopyAsync(input, output, ct, JobMetrics.Saved, JobPause.Wait).ConfigureAwait(false);
			ct.ThrowIfCancellationRequested();
		}
		catch { try { System.IO.File.Delete(path); } catch { } throw; }
	}

	private static async Task<SaveResult> SaveAndroidAsync(string srcPath, string displayName, bool video, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		Context context = Android.App.Application.Context;
		if (OperatingSystem.IsAndroidVersionAtLeast(29))
		{
			try
			{
				Android.Net.Uri uri = (video ? MediaStore.Video.Media.ExternalContentUri : MediaStore.Images.Media.ExternalContentUri);
				using ContentValues contentValues = new ContentValues();
				contentValues.Put("_display_name", displayName);
				contentValues.Put("mime_type", MimeOf(displayName));
				contentValues.Put("relative_path", video ? "Movies/ALH Pro" : "Pictures/ALH Pro");
				contentValues.Put("is_pending", 1);
				var resolver = context.ContentResolver ?? throw new InvalidOperationException("相册服务不可用");
				using var uri2 = resolver.Insert(uri, contentValues) ?? throw new InvalidOperationException("MediaStore 插入失败");
				bool published = false;
				try
				{
					string result = uri2.ToString();
					long bytes;
					ct.ThrowIfCancellationRequested();
					using (var input = System.IO.File.OpenRead(srcPath))
					using (var output = resolver.OpenOutputStream(uri2) ?? throw new InvalidOperationException("无法打开输出流"))
					{
						bytes = input.Length;
						if (bytes == 0) throw new System.IO.IOException("输出文件为空");
						await BatchLifetime.CopyAsync(input, output, ct, JobMetrics.Saved, JobPause.Wait).ConfigureAwait(false);
					}
					// Close the stream before publishing. Never roll back a committed row.
					ct.ThrowIfCancellationRequested();
					using var release = new ContentValues();
					release.Put("is_pending", 0);
					if (resolver.Update(uri2, release, null, null) != 1)
						throw new System.IO.IOException("相册未确认发布");
					published = true;
					if (video) return await ConfirmVideoAsync(context, result, bytes, false, ct).ConfigureAwait(false);
					return new SaveResult(result, InGallery: true);
				}
				finally
				{
					if (!published)
					{
						for (int attempt = 0; attempt < 2; attempt++)
						{
							try
							{
								if (resolver.Delete(uri2, "is_pending=1", null) > 0) break;
								if (attempt != 0) AppDebug.LogD("相册未确认回滚待发布记录");
							}
							catch (Exception error)
							{
								if (attempt != 0) AppDebug.LogD("相册回滚失败 " + error.GetType().Name);
							}
						}
					}
				}
			}
			catch (Exception ex2) when (ex2 is not System.OperationCanceledException && !ct.IsCancellationRequested)
			{
				AppDebug.Log("⚠ MediaStore 保存失败,退回应用私有目录: " + ex2.GetType().Name);
			}
		}
		else
		{
			Java.IO.File externalStoragePublicDirectory = Android.OS.Environment.GetExternalStoragePublicDirectory(video ? Android.OS.Environment.DirectoryMovies : Android.OS.Environment.DirectoryPictures);
			Java.IO.File sub = new Java.IO.File(externalStoragePublicDirectory, "ALH Pro");
			bool flag = await Permissions.CheckStatusAsync<Permissions.StorageWrite>() == PermissionStatus.Granted;
			if (flag && (sub.Exists() || sub.Mkdirs()))
			{
				Java.IO.File file = new Java.IO.File(sub, UniqueName(sub, displayName));
				try
				{
					await CopyFileAsync(srcPath, file.AbsolutePath, ct).ConfigureAwait(false);
					if (video) return await ConfirmVideoAsync(context, file.AbsolutePath, file.Length(), true, ct).ConfigureAwait(false);
					try
					{
						using var intent = new Intent("android.intent.action.MEDIA_SCANNER_SCAN_FILE");
						intent.SetData(Android.Net.Uri.FromFile(file));
						context.SendBroadcast(intent);
					}
					catch (Exception scan)
					{
						AppDebug.LogD("相册索引通知失败 " + scan.GetType().Name);
						return new SaveResult(file.AbsolutePath, InGallery: false);
					}
					return new SaveResult(file.AbsolutePath, InGallery: true);
				}
				catch (Exception ex3) when (ex3 is not System.OperationCanceledException && !ct.IsCancellationRequested)
				{
					AppDebug.Log("⚠ 写公共相册目录失败,退回应用私有目录: " + ex3.GetType().Name);
				}
			}
			else if (!flag)
			{
				AppDebug.Log("⚠ 未授予存储权限:改为保存至应用私有外部目录(文件管理器可见,无需权限)");
			}
		}
		Java.IO.File file2 = new Java.IO.File(context.GetExternalFilesDir(video ? Android.OS.Environment.DirectoryMovies : Android.OS.Environment.DirectoryPictures), "ALH Pro");
		if (!file2.Exists())
		{
			file2.Mkdirs();
		}
		Java.IO.File file3 = new Java.IO.File(file2, UniqueName(file2, displayName));
		await CopyFileAsync(srcPath, file3.AbsolutePath, ct).ConfigureAwait(false);
		return new SaveResult(file3.AbsolutePath, InGallery: false);
	}

	private static async Task<bool> TryRequestStoragePermission()
	{
		try
		{
			PermissionStatus permissionStatus = await Permissions.RequestAsync<Permissions.StorageWrite>();
			if (permissionStatus != PermissionStatus.Granted)
			{
				AppDebug.Log($"存储权限结果:{permissionStatus}(用户拒绝或系统不支持)");
			}
			return permissionStatus == PermissionStatus.Granted;
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 申请存储权限本身失败: " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
			return false;
		}
	}

	private static string MimeOf(string displayName)
	{
		switch (Path.GetExtension(displayName).ToLowerInvariant())
		{
		case ".jpg":
		case ".jpeg":
			return "image/jpeg";
		case ".mp4":
			return "video/mp4";
		default:
			return "image/png";
		}
	}

	private static string UniqueName(Java.IO.File dir, string displayName)
	{
		if (!new Java.IO.File(dir, displayName).Exists())
		{
			return displayName;
		}
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(displayName);
		string extension = Path.GetExtension(displayName);
		for (int i = 1; i < 1000; i++)
		{
			string text = $"{fileNameWithoutExtension}_{i}{extension}";
			if (!new Java.IO.File(dir, text).Exists())
			{
				return text;
			}
		}
		return $"{fileNameWithoutExtension}_{DateTime.Now.Ticks}{extension}";
	}
}
