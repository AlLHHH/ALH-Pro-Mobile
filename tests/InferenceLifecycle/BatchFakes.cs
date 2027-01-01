namespace ALHProMobile.Services;

// Only Android boundaries are substituted. The real MediaBatch and BatchLifetime run under
// a synchronization context that never dispatches UI work.
internal sealed class LostUi : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object state) { }
}

internal static class JobHost
{
    private static readonly object ReportGate = new();
    internal static readonly List<(int Pct, string Text)> Reports = new();
    internal static int ControlChanges;
    internal static string Eta;
    internal static void NotifyControlChange() => Interlocked.Increment(ref ControlChanges);
    internal static void SetEta(string value) => Eta = value;
    internal static int Live;
    internal static bool Fail;
    internal static Action Stop;
    internal static void ClearReports()
    {
        lock (ReportGate) Reports.Clear();
    }
    internal static IDisposable Begin(string title, Action stop)
    {
        Stop = stop;
        Interlocked.Increment(ref Live);
        return new Lease(0, () => Interlocked.Decrement(ref Live), () => throw new Exception("Duplicate scope release"));
    }
    internal static Task RequireForegroundAsync(CancellationToken ct)
        => Fail ? Task.FromException(new InvalidOperationException("promotion")) : Task.CompletedTask;
    internal static void Report(int pct, string text)
    {
        lock (ReportGate) Reports.Add((pct, text));
    }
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
    internal readonly record struct PublishedItem(SavedMedia Media, bool IndexPending, string FallbackDir);
    internal static bool Fail;
    internal static IReadOnlyList<SavedMedia> Saved = Array.Empty<SavedMedia>();
    internal static TaskCompletionSource Entered, Release;
    internal static Func<string, string, bool, CancellationToken, Task<PublishedItem>>? SaveOneHook;
    internal static IReadOnlyList<SavedMedia> TakeLastSaved() => Interlocked.Exchange(ref Saved, Array.Empty<SavedMedia>());
    internal static Task<PublishedItem> SaveOneAsync(string srcPath, string displayName, bool video, CancellationToken ct)
    {
        if (SaveOneHook != null) return SaveOneHook(srcPath, displayName, video, ct);
        string mime = video ? "video/mp4" : Path.GetExtension(displayName).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg" : "image/png";
        return Task.FromResult(new PublishedItem(new SavedMedia($"content://media/fake/{displayName}", mime, true), false, ""));
    }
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
    internal static string LastResult { get; private set; } = "";
    internal static void NotifyResult(string text) => LastResult = text;
}

internal static class AppDebug
{
    private static readonly object LogGate = new();
    internal static readonly List<string> Logs = new();
    internal static bool Active;
    internal static void ClearLogs()
    {
        lock (LogGate) Logs.Clear();
    }
    internal static void MarkTask(bool running) => Active = running;
    internal static void Log(string text)
    {
        lock (LogGate) Logs.Add(text);
    }
    internal static void LogD(string text) { }
    internal static void LogException(string stage, Exception error) => Log(stage + " " + error.GetType().Name);
}
