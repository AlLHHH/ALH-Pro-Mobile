#if FLUTTER_UI
using ALHProMobile.Services;
using Microsoft.Maui.Hosting;

namespace ALHProMobile;

// MauiApplication still hosts the .NET services, but Flutter owns every screen.
internal static class MauiProgram
{
    internal static MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder().UseMauiApp<FlutterHostApp>().Build();
}

public sealed class FlutterHostApp : Microsoft.Maui.Controls.Application
{
    public FlutterHostApp()
    {
        try { AppDebug.EnsureInitAtStartup(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        try { Cleanup.CleanOnStartup(); }
        catch (Exception ex) { AppDebug.LogD("启动清理失败 " + ex.Message); }
    }
}
#endif
