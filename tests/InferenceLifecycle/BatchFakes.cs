namespace ALHProMobile.Services;

// Only Android boundaries are substituted. The real MediaBatch and BatchLifetime run under
// a synchronization context that never dispatches UI work.
internal sealed class LostUi : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object state) { }
}

internal static class JobHost
{
    internal static int ControlChanges;
    internal static string Eta;
    internal static void NotifyControlChange() => Interlocked.Increment(ref ControlChanges);
    internal static void SetEta(string value) => Eta = value;
    internal static int Live;
    internal static bool Fail;
    internal static Action Stop;
    internal static IDisposable Begin(string title, Action stop)
    {
        Stop = stop;
        Interlocked.Increment(ref Live);
        return new Lease(0, () => Interlocked.Decrement(ref Live), () => throw new Exception("Duplicate scope release"));
    }
    internal static Task RequireForegroundAsync(CancellationToken ct)
        => Fail ? Task.FromException(new InvalidOperationException("promotion")) : Task.CompletedTask;
    internal static void Report(int pct, string text) { }
}

internal static class JobForegroundService
{
    internal static bool Awake = true;
    internal static void PauseWakeLock() => Awake = false;
    internal static void ResumeWakeLock() => Awake = true;
}

internal static class GallerySaver
{
    internal readonly record struct SavedMedia(string Uri, string Mime, bool InGallery);
    internal static bool Fail;
    internal static IReadOnlyList<SavedMedia> Saved = Array.Empty<SavedMedia>();
    internal static TaskCompletionSource Entered, Release;
    internal static IReadOnlyList<SavedMedia> TakeLastSaved() => Interlocked.Exchange(ref Saved, Array.Empty<SavedMedia>());
    internal static async Task<string> SaveBatchAsync(List<string> files, bool video, CancellationToken ct)
    {
        Entered.SetResult();
        await Release.Task.WaitAsync(ct);
        if (Fail) throw new IOException("gallery");
        return "published";
    }
}

internal static class StopJobReceiver
{
    internal static void NotifyResult(string text) { }
}

internal static class AppDebug
{
    internal static bool Active;
    internal static void MarkTask(bool running) => Active = running;
    internal static void Log(string text) { }
    internal static void LogD(string text) { }
    internal static void LogException(string stage, Exception error) { }
}
