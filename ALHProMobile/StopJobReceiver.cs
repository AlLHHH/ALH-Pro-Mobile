using Android.App;
using Android.Content;
using AndroidX.Core.App;
using ALHProMobile.Services;

namespace ALHProMobile;

[BroadcastReceiver(Exported = false)]
public sealed class StopJobReceiver : BroadcastReceiver
{
	public override void OnReceive(Context context, Intent intent)
	{
		JobHost.StopFromNotification(intent?.GetLongExtra(JobForegroundService.ExtraSession, 0) ?? 0);
	}

	internal static void NotifyResult(string message)
	{
		if (JobThrottle.Resumed) return;
		try
		{
			var ctx = Android.App.Application.Context;
			var open = new Intent(ctx, typeof(MainActivity)).SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
			using var notice = new NotificationCompat.Builder(ctx, JobForegroundService.ChannelId)
				.SetSmallIcon(JobNotificationIcons.GetSmallIconResId(ctx))
				.SetContentTitle("ALH Pro").SetContentText(message).SetAutoCancel(true)
				.SetContentIntent(PendingIntent.GetActivity(ctx, 0, open, PendingIntentFlags.Immutable)).Build();
			NotificationManagerCompat.From(ctx).Notify(4102, notice);
		}
		catch (System.Exception ex) { AppDebug.LogD("结果通知未送达 " + ex.Message); }
	}
}
