using ALHProMobile.Services;
using System.Xml.Linq;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

int root = InferenceThread.Invoke(() => Environment.CurrentManagedThreadId);
Check(root != Environment.CurrentManagedThreadId, "Inference ran on the initiating thread");
await Task.WhenAll(Enumerable.Range(0, 100).Select(i => Task.Run(() =>
{
    int worker = InferenceThread.Invoke(() => InferenceThread.Invoke(() => Environment.CurrentManagedThreadId));
    Check(root == worker, "OpenMP root changed between operations");
}))).WaitAsync(TimeSpan.FromSeconds(20));
try
{
    InferenceThread.Invoke<int>(() => throw new IOException("model"));
    throw new Exception("Lost exception");
}
catch (IOException) { }
Check(root == InferenceThread.Invoke(() => Environment.CurrentManagedThreadId), "Worker lost after error");

Check(SceneDetector.IsCut(.20, .30, .02, .2, -1), "Low threshold should detect this cut");
Check(!SceneDetector.IsCut(.40, .30, .02, .2, -1), "Default threshold should reject it");
Check(SceneDetector.IsCut(.40, .05, .02, .9, 150), "Default colour detection");
Check(!SceneDetector.IsCut(.80, .05, .02, .9, 150), "Colour threshold insensitive");
Check(!SceneDetector.IsCut(.20, .35, .25, .2, -1), "Continuous motion guard lost");
var app = "ALHProMobile";
XNamespace android = "http://schemas.android.com/apk/res/android";
var manifest = XDocument.Load(Path.Combine(app, "Platforms/Android/AndroidManifest.xml"));
Check(manifest.Descendants("uses-permission").Any(e =>
    (string)e.Attribute(android + "name") == "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS"), "Battery permission");
Check(manifest.Descendants("service").Any(service => (string)service.Attribute(android + "foregroundServiceType") == "specialUse"
    && service.Elements("property").Any(e => (string)e.Attribute(android + "name") == "android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE")), "Foreground subtype");
var video = File.ReadAllText(Path.Combine(app, "Views/VideoJobPageBase.cs"));
foreach (var key in new[] { "IVScalePills", "VScalePills" })
    Check(video.Contains($"Math.Clamp({key}.SelectedIndex, 0, 2)"), key);
Check(video.Contains("await ShowSavePromptAsync(done, failed)") && video.Contains("using var batchScope = _batchScope"), "Video export scope");
var photo = File.ReadAllText(Path.Combine(app, "Views/UpscalePage.cs"));
Check(photo.IndexOf("await ShowSavePromptAsync()", StringComparison.Ordinal) is >= 0 &&
    photo.IndexOf("await ShowSavePromptAsync()", StringComparison.Ordinal) < photo.IndexOf("job?.Dispose()", StringComparison.Ordinal), "Photo export scope");
Console.WriteLine("PASS scene thresholds, inference thread, exception recovery, manifest, scale wiring and gallery scopes");
