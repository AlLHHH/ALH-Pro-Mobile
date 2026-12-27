#if FLUTTER_UI
using ALHProMobile.Services;

namespace ALHProMobile;

// Flutter owns the activity. Register Essentials' activity tracking directly
// so launching it doesn't build an unused MAUI UI and handler registry first.
internal static class FlutterHostApp
{
    private static Task diagnostics = Task.CompletedTask;

    internal static void Initialize(Android.App.Application app)
    {
        Microsoft.Maui.ApplicationModel.Platform.Init(app);
        // Exit history, log tail and cache checks can require binder and disk I/O.
        // Let Flutter draw while these are read.
        diagnostics = Task.Run(PrepareDiagnostics);
        Android.Util.Log.Info("ALHStartup", "application");
    }

    // Only the engine channel worker waits for the safe-graphics decision.
    internal static void AwaitDiagnostics() => diagnostics.GetAwaiter().GetResult();

    private static void PrepareDiagnostics()
    {
        try { AppDebug.EnsureInitAtStartup(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        try { Cleanup.CleanOnStartup(); }
        catch (Exception ex) { AppDebug.LogD("启动清理失败 " + ex.Message); }
        Android.Util.Log.Info("ALHStartup", "diagnostics");
    }
}
#endif
