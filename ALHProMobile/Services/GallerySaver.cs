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
	public readonly record struct SaveResult(string Path, bool InGallery);

	public static Task<SaveResult> SaveImageAsync(string srcPath, string displayName)
	{
		return SaveAsync(srcPath, displayName, video: false);
	}

	public static Task<SaveResult> SaveVideoAsync(string srcPath, string displayName)
	{
		return SaveAsync(srcPath, displayName, video: true);
	}

	private static async Task<SaveResult> SaveAsync(string srcPath, string displayName, bool video)
	{
		if (OperatingSystem.IsAndroidVersionAtLeast(29))
			return await Task.Run(() => SaveAndroidAsync(srcPath, displayName, video));
		return await SaveAndroidAsync(srcPath, displayName, video);
	}

	private static async Task<SaveResult> SaveAndroidAsync(string srcPath, string displayName, bool video)
	{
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
				Android.Net.Uri uri2 = context.ContentResolver.Insert(uri, contentValues);
				if (uri2 == null)
				{
					throw new InvalidOperationException("MediaStore 插入失败");
				}
				try
				{
					using FileStream input = System.IO.File.OpenRead(srcPath);
					using Stream output = context.ContentResolver.OpenOutputStream(uri2) ?? throw new InvalidOperationException("无法打开输出流");
					await input.CopyToAsync(output);
				}
				catch
				{
					try
					{
						context.ContentResolver.Delete(uri2, null, null);
					}
					catch
					{
					}
					throw;
				}
				try
				{
					using ContentValues contentValues2 = new ContentValues();
					contentValues2.Put("is_pending", 0);
					if (context.ContentResolver.Update(uri2, contentValues2, null, null) != 1)
						throw new System.IO.IOException("相册未确认发布");
				}
				catch
				{
					try { context.ContentResolver.Delete(uri2, null, null); } catch { }
					throw;
				}
				return new SaveResult(uri2.ToString(), InGallery: true);
			}
			catch (Exception ex2)
			{
				AppDebug.Log("⚠ MediaStore 保存失败,退回应用私有目录: " + ex2.GetType().Name + ": " + ex2.Message.Split('\n')[0]);
			}
		}
		else
		{
			Java.IO.File externalStoragePublicDirectory = Android.OS.Environment.GetExternalStoragePublicDirectory(video ? Android.OS.Environment.DirectoryMovies : Android.OS.Environment.DirectoryPictures);
			Java.IO.File sub = new Java.IO.File(externalStoragePublicDirectory, "ALH Pro");
			bool flag = await TryRequestStoragePermission();
			if (flag && (sub.Exists() || sub.Mkdirs()))
			{
				Java.IO.File file = new Java.IO.File(sub, UniqueName(sub, displayName));
				try
				{
					await Task.Run(() => System.IO.File.Copy(srcPath, file.AbsolutePath, overwrite: false));
					Intent intent = new Intent("android.intent.action.MEDIA_SCANNER_SCAN_FILE");
					intent.SetData(Android.Net.Uri.FromFile(file));
					context.SendBroadcast(intent);
					return new SaveResult(file.AbsolutePath, InGallery: true);
				}
				catch (Exception ex3)
				{
					AppDebug.Log("⚠ 写公共相册目录失败,退回应用私有目录: " + ex3.GetType().Name + ": " + ex3.Message.Split('\n')[0]);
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
		await Task.Run(() => System.IO.File.Copy(srcPath, file3.AbsolutePath, overwrite: false));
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
