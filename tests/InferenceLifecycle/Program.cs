using ALHProMobile.Services;
using ModelFiles = Microsoft.Maui.Storage.FileSystem;
using System.Xml.Linq;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

{
    string diskRoot = Directory.CreateTempSubdirectory("alh-disk-test-").FullName;
    try
    {
        ModelFiles.AppDataDirectory = diskRoot;
        var cache = Directory.CreateDirectory(ModelFiles.CacheDirectory).FullName;
        var temp = Directory.CreateDirectory(Path.Combine(diskRoot,"tmp")).FullName;
        var sub = Directory.CreateDirectory(Path.Combine(cache, "vid_42")).FullName;
        string Add(string dir, string name, int bytes) {
            string path = Path.Combine(dir,name);
            File.WriteAllBytes(path,new byte[bytes]);
            return path;
        }
        var src = Add(cache,"src_123.mp4",512);
        Add(sub,"1.yuv",256);
        Add(temp,"upx_1.png",16);
        var pipe = Add(diskRoot,"ncnn_pipe_A0B1C2D3E4F5.bin",128);
        var safe = new[]{Add(cache,"original.mp4",37), Add(diskRoot,"ncnn_pipe_custom_model.bin",88),
            Add(diskRoot,"ncnn_pipe_abcdef123456.bin",27),Add(diskRoot,"rife_backend_cache.txt",99)};
        Check(Cleanup.UsedBytes(cache+Path.DirectorySeparatorChar)==896,"Avoid counting one directory twice");
        Check(Cleanup.UsedBytes(temp)==912,"Count processed media and GPU programs only");
        Check(Cleanup.CleanCache(TimeSpan.FromHours(1), temp)==0 && File.Exists(pipe),"Startup keeps recent work and GPU programs");
        File.Delete(src);
        Check(Cleanup.UsedBytes(temp)==400, "Observe scratch release");
        Check(Cleanup.CleanCache(TimeSpan.Zero,temp)==3 && Cleanup.UsedBytes(temp)==0 &&
            safe.All(File.Exists), "Manual cleanup is restricted to disposable files");
        Console.WriteLine("PASS cache roots, in-progress bytes, GPU allowlist, startup and manual cleanup");
    }
    finally { Directory.Delete(diskRoot, true); }
}
{
    const string a = "models/upx/a.bin", b = "models/upx/b.bin";
    string tmp = Directory.CreateTempSubdirectory("alh-cache-").FullName;
    try
    {
        ModelFiles.AppDataDirectory = tmp;
        ModelFiles.Assets[a] = [1,2,3];
        ModelFiles.Assets[b] = [4,5];
        var paths = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => MobileModels.EnsureAsync(a)));
        Check(paths.Distinct().Count() == 1 && ModelFiles.Copies == 1, "Concurrent jobs should unpack an asset once");
        var second = await MobileModels.EnsureAsync(b);
        Microsoft.Maui.ApplicationModel.AppInfo.Current.BuildString = "69";
        ModelFiles.Assets[b] = [7,8];
        await MobileModels.EnsureAsync(a);
        await MobileModels.EnsureAsync(a);
        await MobileModels.EnsureAsync(b);
        Check(ModelFiles.Copies == 4 && File.ReadAllBytes(second)[0] == 7, "Per-asset invalidation including same-size new weights");
        File.WriteAllBytes(second,[1]);
        await MobileModels.EnsureAsync(b);
        Check(ModelFiles.Copies == 5 && File.ReadAllBytes(second).Length == 2, "Repair truncated model");
        Microsoft.Maui.ApplicationModel.AppInfo.Current.BuildString = "70";
        ModelFiles.Assets[b] = [];
        bool rejected = false;
        try { await MobileModels.EnsureAsync(b); } catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllBytes(second)[0] == 7 && !Directory.EnumerateFiles(tmp,"*.tmp", SearchOption.AllDirectories).Any(),
            "Do not activate broken assets, return stale paths or leak staging files");
        ModelFiles.Assets[b] = [9,0];
        await MobileModels.EnsureAsync(b);
        Check(File.ReadAllBytes(second)[0] == 9, "Retry after failed update");
        Console.WriteLine("PASS per-asset cache across builds, reuse, incomplete copies, rollback and retry");
    }
    finally { Directory.Delete(tmp, true); }
}

{
    const long gib = 1024 * InferenceMemoryPolicy.MiB;
    Check(AdrenoTilePolicy.Identify("QTI SM8650", "qcom") == AdrenoClass.High, "Snapdragon 8 classification");
    foreach (string name in new[]{"QTI SM8750-AB", "Qualcomm SM8850", "Adreno (TM) 830", "Adreno 840", "Adreno830", "Adreno840"})
        Check(AdrenoTilePolicy.Identify(name,"") == AdrenoClass.High, "Adreno 830 and 840 class: " + name);
    Check(AdrenoTilePolicy.Identify("Mediatek MT6993", "mtk") == AdrenoClass.Other,
          "Do not apply Adreno policy to MT6993");
    Check(AdrenoTilePolicy.Identify("Qualcomm SM7635", "") == AdrenoClass.Standard, "Snapdragon 7 classification");
    Check(AdrenoTilePolicy.Identify("?", "QCOM") == AdrenoClass.Standard, "Pre-Android 12 fallback");
    Check(AdrenoTilePolicy.Identify("mt6897", "mtk") == AdrenoClass.Other &&
          AdrenoTilePolicy.Identify("Google Tensor", "gs201") == AdrenoClass.Other, "Other GPUs keep existing policy");
    foreach (int upper in new[] {128, 192, 224, 288, 320, 384, 512, 640, 768})
    foreach (long? free in new long?[] {null, 0, gib / 2, gib, 2 * gib, 8 * gib})
    foreach (bool heavy in new[] {false, true})
    foreach (bool fp32 in new[] {false, true})
    {
        int normal = AdrenoTilePolicy.Cap(AdrenoClass.Standard, upper, heavy, fp32, free);
        int fast = AdrenoTilePolicy.Cap(AdrenoClass.High, upper, heavy, fp32, free);
        Check(normal <= fast && fast <= upper && normal >= 128, "Respect the smaller memory and model limits");
        Check(!heavy || normal <= 288, "General 2x must account for the 4x trunk");
        Check(!(fp32 || free is null || free < gib) || fast <= 256, "Small working set");
        Check(AdrenoTilePolicy.Cap(AdrenoClass.Other,upper,heavy,fp32,free) == upper, "CPU and non-Adreno unchanged");
    }
    var latency = new AdrenoTilePolicy();
    Check(!latency.Observe(352, 1600) && !latency.Observe(352, 15) && !latency.Observe(352, 1600),
        "Isolated cold shader compilation does not change the grid");
    Check(latency.Observe(352, 1900) && latency.Limit == 256, "Sustained slow tiles reduce next frame cap");
    Check(!latency.Observe(352, 9000) && latency.Limit == 256, "Ignore the remaining tiles on the old grid");
    Check(latency.Observe(256, 10000) && latency.Limit == 192 && !latency.Observe(192, 9000), "Bound emergency shrink");
    Check(AdrenoTilePolicy.Interrupted(100, 110) && !AdrenoTilePolicy.Interrupted(100, 99) &&
          !AdrenoTilePolicy.Interrupted(0, 15) && !AdrenoTilePolicy.Interrupted(100, 86500), "Stale or invalid GPU stall flag");
    Console.WriteLine("PASS Adreno identification, 216 memory and model combinations, slow-call hysteresis, recovery TTL");
}
{
    const long hdPixels = 1920L * 1080;
    Check(UpscaleCpuPolicy.Candidate(4,8,2,true,hdPixels) == 6 &&
          UpscaleCpuPolicy.Candidate(6,8,3,true,hdPixels) == 8 &&
          UpscaleCpuPolicy.Candidate(6,6,2,true,hdPixels) == 4, "Compare both additional and smaller CPU teams");
    for (int cores = 1; cores <= 16; cores++)
    for (int threads = 1; threads <= Math.Min(8,cores); threads++)
    for (int gear = 1; gear <= 3; gear++)
    {
        int choice = UpscaleCpuPolicy.Candidate(threads, cores, gear, true, hdPixels);
        Check(choice >= 1 && choice <= Math.Min(8,cores) && Math.Abs(choice-threads) <= 2,
              "Bound probe threads by device and ncnn limits");
        Check((gear != 1 || choice == threads) &&
              UpscaleCpuPolicy.Candidate(threads, cores, gear, false, hdPixels) == threads &&
              UpscaleCpuPolicy.Candidate(threads, cores, gear, true, 320*240) == threads,
              "No extra probes in background, conservative mode or small clips");
    }
    Check(UpscaleCpuPolicy.Candidates(2,8,2,true,hdPixels).SequenceEqual(new[]{4,6}) &&
          UpscaleCpuPolicy.Candidates(2,8,3,true,hdPixels).SequenceEqual(new[]{4,6,8}) &&
          UpscaleCpuPolicy.Candidates(6,6,2,true,hdPixels).SequenceEqual(new[]{4}) &&
          UpscaleCpuPolicy.Candidates(2,8,1,true,hdPixels).Length == 0 &&
          UpscaleCpuPolicy.Candidates(2,8,2,false,hdPixels).Length == 0 &&
          UpscaleCpuPolicy.Candidates(2,8,2,true,320*240).Length == 0,
          "Probe more CPU teams on 8-core phones and keep conservative/background/small clips untouched");
    Check(UpscaleCpuPolicy.PreferCandidate(150,100,130,90) &&
          !UpscaleCpuPolicy.PreferCandidate(100,100,92,91) &&
          !UpscaleCpuPolicy.PreferCandidate(100,100,110,40) &&
          !UpscaleCpuPolicy.PreferCandidate(100,100,10,double.NaN) &&
          !UpscaleCpuPolicy.PreferCandidate(100,100,0,0), "Require reproducible speedup, refuse invalid probes");
    int animeCap = InferenceMemoryPolicy.CpuPoolCap(4528L<<20, 500L<<20);
    Check(InferenceMemoryPolicy.BalancedExtent(1920,animeCap,24)==360 &&
          InferenceMemoryPolicy.BalancedExtent(1080,animeCap,24)==392,
          "Preserve the original 1080p AnimeVideoV3 grid and feather locations");
    var strips = new VideoTileBuffer();
    strips.StartFrame();
    strips.RecordTile(18);
    strips.RecordTile(20);
    Check(strips.FrameStats().Contains("推理 2 次") && strips.FrameStats().Contains("38 ms"),
          "Time only completed work, without synthetic benchmarks");
    strips.StartFrame();
    Check(strips.FrameStats().Contains("推理 0 次") && strips.FrameStats().Contains(" 0 ms"),
          "A reused frame does not inherit previous inference timings");
    var strip1 = strips.Feather(true,900);
    var strip2 = strips.Feather(false,120);
    Check(strip1 != strip2 && strips.Feather(true,400)==strip1 && strips.Feather(false,120)==strip2 &&
          strips.Feather(false,480).Length>=480,"Independent top/left strips reuse storage and grow on demand");
    strips.Trim();
    Check(strip1 != strips.Feather(true,900),"Trim drops strip storage");
    Check(JobMetrics.HeartbeatGap(1984934,215385,false)?.Contains("设备休眠约") == true &&
          JobMetrics.HeartbeatGap(747545,747545,false)?.Contains("不足 5 秒") == true &&
          JobMetrics.HeartbeatGap(1984934,215385,true)==null &&
          JobMetrics.HeartbeatGap(15000,14999,false)==null &&
          JobMetrics.HeartbeatGap(15000,16000,false)==null,"Separate device sleep, long callbacks and manual pause");
    Console.WriteLine("PASS measured CPU teams, tiled anime, scratch buffers, session sleep diagnostics");
}

Check(AudioPolicy.EndsInsidePacket(975238,998458,1000000)
      && !AudioPolicy.EndsInsidePacket(-1,0,10000)
      && !AudioPolicy.EndsInsidePacket(10000,30000,50000)
      && !AudioPolicy.EndsInsidePacket(10000,30000,90000)
      && !AudioPolicy.EndsInsidePacket(10000,30000,30000)
      && !AudioPolicy.EndsInsidePacket(10000,990000,1000000),
      "Clip AAC packet padding only at a real video boundary");
Check(AudioPolicy.CanCopy("audio/mp4a-latm", true, false), "AAC copy");
Check(!AudioPolicy.CanCopy("audio/mp4a-latm", false, false) &&
    !AudioPolicy.CanCopy("audio/mp4a-latm", true, true), "AAC requires codec config and raw access units");
foreach (var mime in new[] { "audio/mpeg", "audio/opus", "audio/vorbis", "audio/flac" })
    Check(!AudioPolicy.CanCopy(mime, true, false), "Only AAC can pass through: " + mime);
Check(AudioPolicy.AacConfig(44100, 2).SequenceEqual(new byte[] { 0x12, 0x10 }), "AAC-LC 44.1k stereo");
Check(AudioPolicy.AacConfig(48000, 1).SequenceEqual(new byte[] { 0x11, 0x88 }), "AAC-LC 48k mono");
try { AudioPolicy.AacConfig(12345, 2); throw new Exception("unrepresentable rate accepted"); }
catch (IOException) { }
byte[] surround = new byte[24];
Buffer.BlockCopy(new short[] {0,0,30000,0,0,0, 0,0,0,30000,0,0}, 0, surround, 0, 24);
AudioPolicy.Downmix(surround, 2, 6, 2);
Check(BitConverter.ToInt16(surround, 0) > 8000 &&
    BitConverter.ToInt16(surround, 0) == BitConverter.ToInt16(surround, 2) &&
    BitConverter.ToInt32(surround, 4) == 0, "Center voice preserved, LFE excluded");
byte[] stereo = new byte[8];
Buffer.BlockCopy(new short[] {30000,20000,-30000,-20000}, 0, stereo, 0, 8);
AudioPolicy.Downmix(stereo, 2, 2, 1);
Check(BitConverter.ToInt16(stereo,0) == 25000 && BitConverter.ToInt16(stereo,2) == -25000, "Mono target stride");
Console.WriteLine("PASS audio routing, AAC-LC configuration and channel downmix");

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
var project = XDocument.Load(Path.Combine(app,"ALHProMobile.csproj"));
string display = project.Descendants("ApplicationDisplayVersion").Single().Value;
string code = project.Descendants("ApplicationVersion").Single().Value;
Check(File.ReadLines("flutter_ui/pubspec.yaml").Any(line=>line.Trim()==$"version: {display}+{code}") &&
      File.ReadAllText("flutter_ui/lib/main.dart").Contains($"const fallbackVersion = '{display}';") &&
      File.ReadAllText("flutter_ui/lib/update_dialog.dart").Contains($"'{display}' =>"),
      "APK, Flutter, offline notes and version badge must agree");
Console.WriteLine($"PASS {display} Android / Flutter version and local release notes");
XNamespace android = "http://schemas.android.com/apk/res/android";
var manifest = XDocument.Load(Path.Combine(app, "Platforms/Android/AndroidManifest.xml"));
Check(manifest.Descendants("uses-permission").Any(e =>
    (string)e.Attribute(android + "name") == "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS"), "Battery permission");
Check(manifest.Descendants("service").Any(service => (string)service.Attribute(android + "foregroundServiceType") == "@integer/job_fg_types"
    && service.Elements("property").Any(e => (string)e.Attribute(android + "name") == "android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE")), "Foreground subtype");
var video = File.ReadAllText(Path.Combine(app, "Views/VideoJobPageBase.cs"));
foreach (var key in new[] { "IVScalePills", "VScalePills" })
    Check(video.Contains($"Math.Clamp({key}.SelectedIndex, 0, 2)"), key);
var photo = File.ReadAllText(Path.Combine(app, "Views/UpscalePage.cs"));
Check(video.Contains("MediaBatch.Start(") && photo.Contains("MediaBatch.Start(") &&
    File.ReadAllText(Path.Combine(app,"Services/MediaBatch.cs")).Contains("await GallerySaver.SaveBatchAsync("), "Background export ownership");
Console.WriteLine("PASS scene thresholds, inference thread, exception recovery, manifest, scale wiring and gallery scopes");

Check(CompactNotification.Format("视频补帧", "补帧", 4, 122, 2, false, false) == "补帧 4/122" &&
      CompactNotification.Format("视频超分", "超分", 124, 122, 99, false, false) == "超分 122/122" &&
      CompactNotification.Format("视频补帧", "", -1, -1, 0, false, false) == "补帧 准备中" &&
      CompactNotification.Format("视频补帧", "", 1, 8, 27, true, false) == "补帧 已暂停" &&
      CompactNotification.Format("视频补帧", "", 1, 8, 27, true, true) == "补帧 正在停止" &&
      CompactNotification.Format("图片放大", "", -1, -1, 53, false, false) == "图片放大 53%", "Compact service notification");
{
    // SM8845 user log: 8 equal-frequency logical cores, 2 native big cores.
    const long inputPixels = 1920L * 870;
    Check(RifePolicy.Threads(6, 2, 1, inputPixels) == 3 &&
          RifePolicy.Threads(6, 2, 2, inputPixels) == 4 &&
          RifePolicy.Threads(6, 2, 3, inputPixels) == 6, "Large RIFE thread budgets");
    foreach (int gear in new[] { 1, 2, 3 })
    {
        Check(RifePolicy.Threads(3, 6, gear, inputPixels) == 3 &&
              RifePolicy.Threads(6, -1, gear, inputPixels) == 6 &&
              RifePolicy.Threads(6, 2, gear, 640 * 360) == 6, "Never raise a smaller budget or penalize small clips");
    }
    Check(RifePolicy.BenchmarkSide(true, inputPixels, 2400L << 20) == (Environment.Is64BitProcess ? 896 : 640) &&
          RifePolicy.BenchmarkSide(true, inputPixels, null) == 640 &&
          RifePolicy.BenchmarkSide(true, inputPixels, 1280L << 20) == 640 &&
          RifePolicy.BenchmarkSide(false, inputPixels, 2400L << 20) == 320, "Memory-aware benchmark dimensions");
    Check(RifePolicy.ProbeKey(6, 640) != RifePolicy.ProbeKey(4, 640) &&
          RifePolicy.ProbeKey(4, 896) != RifePolicy.ProbeKey(4, 640), "Probe cache isolation");
    var stamp = new RifeInputStamp(new RifeInputPair(), 1920, 870, 1920, 896);
    Check(stamp.CanReuse(stamp) && !stamp.CanReuse(stamp with { Pair = new RifeInputPair() }) &&
          !stamp.CanReuse(stamp with { W = 1919 }) && !stamp.CanReuse(stamp with { H = 869 }) &&
          !stamp.CanReuse(stamp with { PaddedH = 928 }) && !stamp.CanReuse(stamp with { PaddedW = 1952 }) &&
          !default(RifeInputStamp).CanReuse(default), "Pair, resize, retry and scratch invalidation");
    var handoff = new object();
    var ab = stamp with { Pair = new RifeInputPair(new object(), handoff) };
    var bc = stamp with { Pair = new RifeInputPair(handoff, new object()) };
    Check(ab.CanAdvance(bc) && !ab.CanReuse(bc) && !bc.CanAdvance(ab) &&
          !ab.CanAdvance(bc with { W = 12 }) && !ab.CanAdvance(bc with { H = 12 }) &&
          !ab.CanAdvance(bc with { PaddedW = 12 }) && !ab.CanAdvance(bc with { PaddedH = 12 }) &&
          !ab.CanAdvance(stamp) && !stamp.CanAdvance(stamp) && !default(RifeInputStamp).CanAdvance(bc),
          "Only the same decoded frame and same inference shape can advance");
    var lastStamp = default(RifeInputStamp);
    int inputConversions = 0, phases = 0;
    for (int frame = 0; frame < 1151; frame++)
    {
        var nextStamp = stamp with { Pair = new RifeInputPair() };
        for (int slot = 1; slot < 4; slot++)
        {
            if (!lastStamp.CanReuse(nextStamp)) inputConversions++;
            lastStamp = nextStamp;
            phases++;
        }
    }
    Check(inputConversions == 1151 && phases == 3453, "One preparation, three distinct inference phases per span");
    Console.WriteLine("PASS 4x RIFE pair reuse, adaptive threads, probe dimensions and independent cache entries");
}
{
    var tail = new TaskLogTail();
    void Record(string input)
    {
        string line = "[16:08:34.412] " + input;
        if (LogPrivacy.IsStoredRecord(line)) tail.Observe(line);
    }
    Record("· 信息 旧记录");
    Record("· 明细 ===== 2026-12-23 16:08:34 · 视频补帧 =====");
    Record("· 信息 视频补帧 · 开始处理");
    for (int n = 1; n <= 6; n++) Record("· 信息 进度 " + n);
    Record("· 明细 诊断记录");
    Record("· 明细 ===== 视频处理结束 =====");
    Record("· 信息 已完成");
    Record("· 信息 我的图片.png");
    Record("· 信息 [操作] 视频超分页:开始处理");
    Record("· 明细 " + TaskLogTail.End);
    Record("· 信息 其它任务");
    Record("· 明细 ===== 2026-12-23 16:10:34 · 图片放大 =====");
    Record("⚠ 警告 内存不足");
    tail.Observe("===== 应用启动 1.0.2 =====");
    Record("· 信息 启动记录");
    var restored = tail.Snapshot();
    Check(!restored[1].Contains('·') &&
        TaskLogTail.Display("[10:08:07.004] · 信息 补帧 · 完成") == "[10:08:07.004] 补帧  完成",
        "Presentation hides separators while keeping the original diagnostic records readable");
    Check(restored[0].EndsWith("内存不足") && restored[1].Split('\n').Length == 5 &&
        restored[1].Contains("进度 3") && restored[1].EndsWith("已完成") &&
        !restored[1].Contains("旧记录") && restored[2] == "", "Isolated, privacy-filtered task history");
    Record("· 明细 ===== 2026-12-23 16:20:34 · 图片放大 =====");
    Record("· 信息 新建任务");
    Record("· 信息 ===== 图片放大结束: 成功 1/1 =====");
    Record("· 信息 其它记录");
    Check(tail.Snapshot()[0].EndsWith("1/1 =====") && !tail.Snapshot()[0].Contains("内存不足") &&
        tail.Snapshot()[1] == restored[1], "New and interrupted jobs keep separate histories");
    Console.WriteLine("PASS scoped UI logs, cold start, bounded tails, privacy and session boundaries");
}
var square = RifePolicy.Plan(2160, 2160, 0);
Check(square.W == 720 && square.H == 720 && square.Budget < 1536L << 20, "2160 square safety");
Check(RifePolicy.ReleaseAfterJob(square.Budget) && RifePolicy.ReleaseAfterJob(RifePolicy.Plan(1920, 1080, 0).Budget)
    && !RifePolicy.ReleaseAfterJob(RifePolicy.Plan(320, 180, 0).Budget), "Release large ncnn pools between jobs");
Check(RifePolicy.Plan(1920, 1080, 0).W == 960, "1080p memory limiter");
Check(RifePolicy.Plan(320, 180, 0).W == 320, "Small input should stay native");
// The fast path reduces both frames. Half-resolution flow only reduces the estimator input.
var fastFrames = RifePolicy.Plan(512, 320, 1, false);
var halfFlow = RifePolicy.Plan(512, 320, 0, true);
Check(fastFrames.W == 256 && fastFrames.H == 160 && halfFlow.W == 512 && halfFlow.H == 320,
      "RIFE fast and half-resolution flow must keep distinct working dimensions");
Check(RifePolicy.Plan(512, 320, 1, true) == halfFlow, "Legacy combined flags should preserve half-flow priority");
var random = new Random(57);
for (int i = 0; i < 100000; i++)
{
    int w = random.Next(32, 16385), h = random.Next(32, 16385);
    var plan = RifePolicy.Plan(w, h, i % 2);
    long area = ((plan.W + 63L) & ~63L) * ((plan.H + 63L) & ~63L);
    Check(area <= (i % 2 == 1 ? 320000 : 600000) && plan.Budget > area * 2048, "Peak budget");
    Check(plan.W <= w && plan.H <= h, "Unexpected upsampling");
}
Check(RifePolicy.Next(RifeBackend.Half) == RifeBackend.Full &&
      RifePolicy.Next(RifeBackend.Full) == RifeBackend.Cpu, "Vulkan precision retry");
{
    double carry = 0;
    int waited = 0;
    for(int i=0; i<100; i++) waited+=ThrottlePolicy.PacedDelay(true,1,.8,8,ref carry);
    Check(waited is >=30 and <=32 && carry < 2, "Fast foreground tasks still yield periodically");
    Check(ThrottlePolicy.PacedDelay(true,3,0,200,ref carry)==0 && carry==0, "Full speed clears residual waits");
}
Check(ThrottlePolicy.Remaining(.75) == .25 && ThrottlePolicy.Remaining(double.NaN) == -1, "Thermal direction");
foreach (bool visible in new[] {true, false})
{
    foreach (double remaining in new[] {-1, 0, .01, .15, .23, .3, 1, double.NaN})
        Check(ThrottlePolicy.Delay(visible, 3, remaining, 1000) == 0, "Full speed must never throttle");
    foreach (int gear in new[] {1,2})
    {
        int warm = ThrottlePolicy.Delay(visible, gear, .22, 200);
        int severe = ThrottlePolicy.Delay(visible, gear, .15, 200);
        int critical = ThrottlePolicy.Delay(visible, gear, 0, 200);
        Check(0 < warm && warm < severe && severe < critical, "Progressive thermal pacing");
        Check(ThrottlePolicy.Delay(true, gear, .5, 100) == (gear==1 ? 4 : 0), "Light foreground pacing only on conservative");
        Check(ThrottlePolicy.Delay(visible, gear, 0, double.NaN) == 0, "Invalid timing");
        Check(ThrottlePolicy.Delay(visible, gear, 0, 60000) == 500, "Bounded thermal delay");
    }
}
Check(ThrottlePolicy.Delay(false, 1, -1, 30) == 9 && ThrottlePolicy.Delay(false, 2, -1, 500) == 0,
    "Missing sensors retain background behavior");
Check(ThrottlePolicy.Delay(false, 2, .3, 500) == 0 && ThrottlePolicy.Delay(false, 1, .8, 100) == 30 &&
      ThrottlePolicy.Delay(false,1,-1,3000)==300 && ThrottlePolicy.Delay(true,1,-1,100)==4, "Cool background");
{
    const long m = InferenceMemoryPolicy.MiB;
    Check(InferenceMemoryPolicy.Usable(2048*m, 256*m, false, 4096*m) == 1664*m, "4GB reserve");
    Check(InferenceMemoryPolicy.Usable(2048*m, 256*m, false, 8192*m) == 1536*m, "8GB reserve");
    Check(InferenceMemoryPolicy.Usable(100*m, 256*m, false, 4096*m) == 0 &&
          InferenceMemoryPolicy.Usable(4096*m, 256*m, true, 8192*m) == 0, "Never spend system reserve");
    Check(!InferenceMemoryPolicy.TrimRequested(20) && InferenceMemoryPolicy.TrimRequested(15) &&
          InferenceMemoryPolicy.TrimRequested(80), "Hiding UI alone is not a low-memory event");
    Check(!InferenceMemoryPolicy.CanPipeline(null, false, 256*m) &&
          !InferenceMemoryPolicy.CanPipeline(720*m, false, 650*m) &&
          !InferenceMemoryPolicy.CanPipeline(4096*m, true, 256*m) &&
          InferenceMemoryPolicy.CanPipeline(900*m, false, 650*m), "Avoid parallel allocation near budget");
    foreach (int cap in new[] {384,512,640,768})
    {
        int last=0;
        for (int mb = 0; mb <= 4096; mb++)
        {
            int tile = InferenceMemoryPolicy.Tile(cap, mb*m, 128*m, cap==384, false);
            Check(tile>=128 && tile<=cap && tile>=last && tile%64==0, "Tile cap/monotonicity");
            last=tile;
        }
        Check(last==cap, "Retain device speed with adequate memory");
    }
    Check(InferenceMemoryPolicy.Tile(768, 4000*m, 0, false, true)==256 &&
          InferenceMemoryPolicy.Tile(640, null, 0, false, false)==320, "Trim and unknown memory");
    var t = new TileWindow();
    Check(t.Select(768,0)==768 && t.Select(192,1)==192 && t.Select(768,2)==192 &&
          t.Select(768,8001)==192 && t.Select(768,8002)==768, "Shrink immediately, grow after stability");
    Check(t.Select(256,9000)==256 && t.Select(640,9500)==256 && t.Select(256,11000)==256 &&
          t.Select(640,18000)==256, "A pressure dip cancels recovery");
    var work = new VideoTileBuffer();
    var input = work.AcquireInput(48);
    var output = work.Acquire(192);
    Check(input==work.AcquireInput(24) && output==work.Acquire(48), "Reuse within a job");
    work.Trim();
    Check(input!=work.AcquireInput(48) && output!=work.Acquire(192), "Drop both cached arrays");
    Console.WriteLine("PASS dynamic memory, tile caps, hysteresis, buffer release, thermal response and full speed");
}
Check(ExitReason.Label(13, "MemoryLimiter:AnonSwap").Contains("MemoryLimiter") &&
      ExitReason.Label(17, "") == "REASON_MEMORY_LIMITER" &&
      ExitReason.Label(3, "") == "REASON_LOW_MEMORY" &&
      ExitReason.Label(5, "") == "REASON_CRASH_NATIVE", "Exit history");
string Service(string file) => File.ReadAllText(Path.Combine(app, "Services", file + ".cs"));
Check(Service("UpscaleService").Contains("reference.AsSpan().SequenceEqual(test)") &&
      Service("UpscaleService").Contains(" : -threads") &&
      Service("UpscaleService").Contains("GpuProbeSide(model.IsPlus, model.ResidualAdd, video, scale") &&
      Service("UpscaleService").Contains("GpuQualify.PreferGpu(cpuMs1, cpuMs2, gpuMs1, gpuMs2, GpuSpeedupThreshold)") &&
      Service("MediaFrameIO").Contains("SetInteger(\"i-frame-interval\", 2)") &&
      Service("UpscaleService").Contains("BackendCacheHeader = \"ALHUPX6\"") &&
      Service("UpscaleService").Contains("RetryFailedGpuProbe(cached, DateTime.UtcNow, manualGpu)") &&
      Service("UpscaleService").Contains("age >= TimeSpan.FromHours(24)") &&
      Service("UpscaleService").Contains("_cpuThreadCache") &&
      Service("UpscaleService").Contains("CpuThreadCacheHeader = \"ALHTHR2\"") &&
      Service("UpscaleService").Contains("> 4500") &&
      Service("RifeService").Contains("GpuQualify.PreferGpu(cpuMsA, cpuMsB, gpuMs, gpuMsB, RifeBackendCache.GpuSpeedupThreshold)") &&
      Service("RifeBackendCache").Contains("Header = \"ALHRIF3\"") &&
      Service("NcnnNet").Contains("num != _tileInput") &&
      Service("NcnnNet").Contains("ncnn_mat_destroy(_tileInput)"),"Compare probe outputs, use realistic video probes and isolate CPU net storage");
Check(Service("UpscaleService").Contains("internal const double GpuSpeedupThreshold = 1.08;") &&
      Service("UpscaleService").Contains("internal const double VideoGpuSpeedupThreshold = 0.98;") &&
      Service("RifeBackendCache").Contains("internal const double GpuSpeedupThreshold = 1.08;"),
      "Calibrated GPU speedup thresholds (1.08x photo/RIFE, 0.98x video upscale)");
Check(Service("DeviceCapabilities").Contains("internal static int CountPerformanceCores(") &&
      Service("DeviceCapabilities").Contains("if (min >= 2_600_000)") &&
      Service("DeviceCapabilities").Contains("f >= max * 0.72 && f > min * 1.12") &&
      Service("DeviceCapabilities").Contains("Math.Clamp(Math.Max(num, fallback), 1, 8)"),
      "DeviceCapabilities classifies 2+6 flagships, tri-cluster and big.LITTLE safely");
Check(Service("UpscaleService").Contains("internal static int GpuProbeSide(") &&
      Service("UpscaleService").Contains("int side = 384;") &&
      Service("UpscaleService").Contains("AdrenoTilePolicy.Cap(adreno, side, scale > 2.0, false, available)") &&
      Service("UpscaleService").Contains("Math.Max(256, side)") &&
      Service("UpscaleService").Contains("return 256;"),
      "Use 16-aligned 256/384 video probe bounded by Adreno policy");
Check(Service("UpscaleService").Contains("ByteToFloat01") &&
      Service("UpscaleService").Contains("BgraToRgbPlanes(") &&
      Service("UpscaleService").Contains("RgbPlanesToBgraRegion(") &&
      Service("UpscaleService").Contains("Math.Clamp((int)Math.Round(bPtr[rx] * 255f), 0, 255)") &&
      !Service("UpscaleService").Contains("RunCoreWithTwoPass") &&
      Service("UpscaleService").Contains("ClampModelScale(") &&
      Service("UpscaleService").Contains("CpuThreadCacheHeader = \"ALHTHR2\"") &&
      Service("UpscaleService").Contains("SaveCpuThreadCacheEntryLocked(") &&
      Service("UpscaleService").Contains("PixFastNative.Available") &&
      Service("MediaFrameIO").Contains("PixFastNative.Available") &&
      Service("MediaFrameIO").Contains("Math.Clamp(DeviceCapabilities.RifeThreads, 1, 6)") &&
      Service("MediaFrameIO").Contains("_scaleScratch") &&
      Service("RifeService").Contains("deferUpscale") &&
      Service("VideoService").Contains("deferUpscale: !opt.Upscale && !opt.HasEnhance") &&
      Service("UpscaleService").Contains("if (modelNativeScale < 4)") &&
      !Service("UpscaleService").Contains("if (modelNativeScale < 4 && mode == BlurRepairMode.Auto)") &&
      !Service("UpscaleService").Contains("runner.Model.Key is \"animevideov3\" or \"general-x4v3\""),
      "LUT pixel conversion, native pixfast acceleration, 6-way conv, deferred RIFE upscale, 2x blur skip and ALHTHR2 cache");
{
    var upxDir = Path.Combine(app, "Assets", "models", "upx");
    var upxFiles = new[] {
        "artcnn_c4f32_ds_x2.ncnn.param", "artcnn_c4f32_ds_x2.ncnn.bin",
        "artcnn_c4f32_ds_x4.ncnn.param", "artcnn_c4f32_ds_x4.ncnn.bin",
        "nomosuni_span_x2.ncnn.param", "nomosuni_span_x2.ncnn.bin",
        "nomosuni_span_x4.ncnn.param", "nomosuni_span_x4.ncnn.bin",
        "nomosuni_compact_x2.ncnn.param", "nomosuni_compact_x2.ncnn.bin",
        "realesr_animevideov3_x2.ncnn.param", "realesr_animevideov3_x3.ncnn.param",
        "realesr_animevideov3_x4.ncnn.param", "realesr_animevideov3_x4.ncnn.bin",
        "realesr_general_x4v3_video_x2.ncnn.param", "realesr_general_x4v3_video_x3.ncnn.param",
        "realesr_general_x4v3.ncnn.param", "realesr_general_x4v3.ncnn.bin",
        "lsdir_compact_r3_video_x2.ncnn.param", "lsdir_compact_r3_video_x3.ncnn.param",
        "lsdir_compact_r3_x4.ncnn.param", "lsdir_compact_r3_x4.ncnn.bin",
        "realesr_cugan_up2x_denoise3x.ncnn.param", "realesr_cugan_up2x_denoise3x.ncnn.bin",
        "realesr_cugan_up3x_denoise3x.ncnn.param", "realesr_cugan_up3x_denoise3x.ncnn.bin",
        "realesr_cugan_up4x_denoise3x.ncnn.param", "realesr_cugan_up4x_denoise3x.ncnn.bin",
        "realesrgan-x4plus.param", "realesrgan-x4plus.bin"
    };
    foreach (var f in upxFiles)
    {
        var info = new FileInfo(Path.Combine(upxDir, f));
        Check(info.Exists && info.Length > 0, $"Missing or empty model asset: {f}");
    }
    Console.WriteLine($"PASS all {upxFiles.Length} upscale model assets present and non-empty");
}
Console.WriteLine("PASS core classification, 384 probe sizing, 1.08x threshold and pixel conversion contracts");
Check(GpuQualify.PreferGpu(150, 146, 100, 104, 1.2) &&
      !GpuQualify.PreferGpu(150, 90, 100, 130, 1.2) &&
      !GpuQualify.PreferGpu(100, 100, 90, 90, 1.2) &&
      !GpuQualify.PreferGpu(0, 0, 0, 0, 1.2) &&
      !GpuQualify.PreferGpu(150, 146, 100, 104, double.NaN) &&
      !GpuQualify.PreferGpu(150, 146, 100, 104, 0.9),
      "GPU backend probe requires two consistent faster rounds and valid threshold");
Check(GpuQualify.PreferGpuVideo(263.2, 237.1, 239.7, 233.3, 0.98) &&
      GpuQualify.PreferGpuVideo(100, 100, 100, 100, 0.98) &&
      GpuQualify.PreferGpuVideo(100, 100, 104, 96, 0.98) &&
      !GpuQualify.PreferGpuVideo(100, 100, 106, 90, 0.98) &&
      !GpuQualify.PreferGpuVideo(100, 100, 103, 103, 0.98) &&
      !GpuQualify.PreferGpuVideo(100, 100, 90, double.NaN, 0.98) &&
      !GpuQualify.PreferGpuVideo(100, 100, 90, 90, 0.85),
      "Video GPU preference accepts near-parity throughput without thermal regression spikes");
{
    const long mb = 1L << 20;
    const long peak = 960*mb;
    Check(InferenceMemoryPolicy.UseCpuTilePool(1800*mb,peak,true,false,false) &&
          !InferenceMemoryPolicy.UseCpuTilePool(1400*mb,peak,true,false,false) &&
          InferenceMemoryPolicy.UseCpuTilePool(1400*mb,peak,true,false,true) &&
          !InferenceMemoryPolicy.UseCpuTilePool(980*mb,peak,true,false,true) &&
          !InferenceMemoryPolicy.UseCpuTilePool(6L<<30,peak,false,false,false) &&
          !InferenceMemoryPolicy.UseCpuTilePool(6L<<30,peak,true,true,true) &&
          !InferenceMemoryPolicy.UseCpuTilePool(null,peak,true,false,true), "CPU workspace release/hysteresis");
    Check(InferenceMemoryPolicy.OverlapSoftware(5L<<30,peak,true,false) &&
          !InferenceMemoryPolicy.OverlapSoftware(5L<<30,peak,false,false) &&
          !InferenceMemoryPolicy.OverlapSoftware(5L<<30,peak,true,true) &&
          !InferenceMemoryPolicy.OverlapSoftware(3100*mb,2400*mb,true,false) &&
          !InferenceMemoryPolicy.OverlapSoftware(2000*mb,peak,true,false) &&
          !InferenceMemoryPolicy.OverlapSoftware(null,peak,true,false), "Software overlap is based on current headroom");
    Check(InferenceMemoryPolicy.CpuPoolCap(5000*mb,peak)==416 && InferenceMemoryPolicy.CpuPoolCap(2000*mb,peak)==384 &&
          InferenceMemoryPolicy.CpuPoolCap(1400*mb,peak,false,true)==416 &&
          InferenceMemoryPolicy.CpuPoolCap(1200*mb,peak,false,true)==384 &&
          InferenceMemoryPolicy.DrainEncoder(1200*mb,false,4320L*4320,true) &&
          !InferenceMemoryPolicy.DrainEncoder(1200*mb,false,4320L*4320,false) &&
          InferenceMemoryPolicy.DrainEncoder(5000*mb,true,4320L*4320,false) &&
          InferenceMemoryPolicy.DrainEncoder(null,false,4320L*4320,false),"React to pressure during a run");
    Check(InferenceMemoryPolicy.CpuPoolCap(3971*mb,peak,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(2200*mb,peak,true)==416 &&
          InferenceMemoryPolicy.CpuPoolCap(1900*mb,peak,true)==384 &&
          InferenceMemoryPolicy.CpuPoolCap(3210*mb,530*mb,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(2766*mb,530*mb,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(2400*mb,530*mb,true)==416 &&
          InferenceMemoryPolicy.CpuPoolCap(1900*mb,530*mb,true)==384 &&
          InferenceMemoryPolicy.CpuPoolCap(2770*mb,1343*mb,true,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(2516*mb,1343*mb,true,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(1500*mb,1343*mb,true,true)==416 &&
          InferenceMemoryPolicy.CpuPoolCap(1200*mb,1343*mb,true,true)==384 &&
          InferenceMemoryPolicy.CpuPoolCap(3971*mb,2000*mb,true)==528 &&
          InferenceMemoryPolicy.CpuPoolCap(3400*mb,2000*mb,true)==416 &&
          InferenceMemoryPolicy.CpuPoolCap(null,peak,true)<528 &&
          InferenceMemoryPolicy.BalancedExtent(1440,528,32)==524 &&
          InferenceMemoryPolicy.BalancedExtent(1440,416,32)==408,
          "Only raise/retain the 2x video tile budget with hysteresis preventing tile avalanche");
    {
        var warn7k = new VideoUpscalePlan(3456, 2160, 2, 6912, 4320, 6912, 4320, 24, false, false, 1343*mb);
        var warn4kHeavy = new VideoUpscalePlan(1920, 1080, 2, 3840, 2160, 3840, 2160, 60, false, false, 900*mb);
        var okShort = new VideoUpscalePlan(192, 128, 2, 384, 256, 384, 256, 12, false, false, 400*mb);
        var ok1080 = new VideoUpscalePlan(960, 540, 2, 1920, 1080, 1920, 1080, 30, false, false, 500*mb);
        Check(VideoUpscalePolicy.HeavyJobWarning(warn7k, 60.25, 180, 0) != null &&
              VideoUpscalePolicy.HeavyJobWarning(warn4kHeavy, 60, 60, 0) != null &&
              VideoUpscalePolicy.HeavyJobWarning(warn4kHeavy, 60, 60, 7) != null &&
              VideoUpscalePolicy.HeavyJobWarning(warn4kHeavy, 60, 60, 5) == null &&
              VideoUpscalePolicy.HeavyJobWarning(okShort, 1.0, 12, 0) == null &&
              VideoUpscalePolicy.HeavyJobWarning(ok1080, 30.0, 30, 0) == null,
              "HeavyJobWarning flags >4K and massive heavy-model jobs without bothering normal clips");
    }
    Check(InferenceMemoryPolicy.ReuseLimit(120*mb,2560*mb,false)==96*mb &&
          InferenceMemoryPolicy.ReuseLimit(72*mb,1024*mb,false)==64*mb &&
          InferenceMemoryPolicy.ReuseLimit(20*mb,2048*mb,false)==20*mb &&
          InferenceMemoryPolicy.ReuseLimit(20*mb,2048*mb,true)==0 &&
          InferenceMemoryPolicy.ReuseLimit(20*mb,null,false)==0, "Reject unsafe tile retention");
    foreach (int border in new[]{24,32})
    foreach (int limit in new[]{128,192,256,320,384,416})
    for (int length=2;length<=4096;length++)
    {
        int size = InferenceMemoryPolicy.BalancedExtent(length,limit,border);
        int count = length<=limit ? 1 : 1+(length-limit+limit-2*border-1)/(limit-2*border);
        int step = size-2*border;
        Check(size<=limit && size<=length && (count==1 ? length==size : step>0 &&
              (count-1)*step+size>=length && (count-2)*step+size<length), "Tile coverage, exact count and context");
        if (count>1)
            Check(length-(count-1)*step>2*border,"Narrow last block lost its interior");
    }
    Check(InferenceMemoryPolicy.BalancedExtent(1080,384,24)==306 &&
          InferenceMemoryPolicy.BalancedExtent(1080,320,24)==306, "Preserve 4x4 layout between nearby memory tiers");
    byte[] a = new byte[4*44], b = new byte[4*52];
    b[50]=200; b[3*52]=60;
    Check(VideoTileReuse.SameRegion(a,44,b,52,1,1,8,3),"Ignore stride padding and unrelated pixels");
    b[3*52+35]=1;
    Check(!VideoTileReuse.SameRegion(a,44,b,52,1,1,8,3),"Detect one changed byte in the last context pixel");
    b[3*52+35]=0; b[52+4]=1;
    Check(!VideoTileReuse.SameRegion(a,44,b,52,1,1,8,3),"Detect first context pixel");
    var cache = new VideoTileBuffer();
    var r = cache.Reuse;
    r.Begin(100,4,48);
    for(int i=0;i<a.Length;i++)a[i]=(byte)i;
    r.Transfer(0,a,44,2,1,3,3,true);
    r.Transfer(1,a,44,0,1,3,3,true);
    Check(r.Has(0) && !r.Has(1) && r.Bytes==36 && r.PeakBytes==36, "Bound cache by exact bytes");
    var orig = (byte[])a.Clone();
    Array.Fill(a,(byte)255);
    r.Begin(100,4,48);
    r.Transfer(0,a,44,2,1,3,3,true);
    Check(r.Hits==1 && r.Bytes==36 && r.Has(0) && a[51]==255 && a[64]==255 &&
          VideoTileReuse.SameRegion(a,44,orig,44,2,1,3,3),"Restore pre-feather pixels without touching adjacent pixels");
    r.Transfer(0,a,44,2,1,3,3,false);
    Check(!r.Has(0) && r.Hits==2 && r.Bytes==0, "Motion invalidates a static sequence");
    r.Transfer(2,a,44,2,1,3,3,true);
    r.Begin(101,4,48);
    Check(!r.Has(2),"Same count, different geometry must not reuse pixels");
    r.Transfer(3,a,44,2,1,3,3,true);
    cache.Trim();
    Check(r.Bytes==0 && !r.Has(3),"Trim releases all cached tiles");
    var srSource = Service("VideoService");
    var upscale = Service("UpscaleService");
    Check(srSource.Contains("target != null && !interpolate") && srSource.Contains("following != null && source.SamePixels(following)") &&
          srSource.Contains("allowReuse && !sameNext ? following?.Bitmap : null") &&
          srSource.Contains("pairedUpscale ? sameNext : allowReuse") &&
          upscale.IndexOf("reuse.Transfer(slot") < upscale.IndexOf("BlendFeather(sKBitmap3") &&
          upscale.Contains("_cpuPoolShape == (w, h)") && upscale.Contains("!warm && (_compactCache || runner.Model.ResidualAdd)"),
          "One-frame lookahead, software repeat, preblend restore and bounded CPU pool");
    Console.WriteLine("PASS 49140 tile layouts, CPU memory guards, exact lookahead, padded borders, byte cap and trim");
}
{
    foreach (int i in new[] { int.MinValue, -3, -1, 0, 1, 2, 99, int.MaxValue })
    {
        Check(InterpolationPolicy.Engine(i) == (i == 1 ? 1 : 0) &&
              InterpolationPolicy.Engine(i, false) == 0, "Only opt in to an available ALH engine");
        Check(InterpolationPolicy.JobEngine(i) == (i is -1 or 1 ? i : 0), "Only legacy -1 may inherit");
    }
    var a = Enumerable.Repeat((byte)16, 1024).ToArray();
    var b = Enumerable.Repeat((byte)236, 1024).ToArray();
    var y = new byte[1024];
    foreach (float phase in new[] { 0.125f, 0.25f, 1 / 3f, 0.5f, 0.75f, 0.9f })
    {
        Array.Fill(y, (byte)Math.Round(16 + 220 * phase));
        Check(InterpolationPolicy.ValidLuma(y, a, b, phase), "Keep legitimate flat fade at actual VFR phase");
        Check(!InterpolationPolicy.ValidLuma(y, a, b, phase / 2), "Reject flat output at an implausible brightness");
    }
    Check(InterpolationPolicy.ValidLuma(a, a, a, 0.5f), "Uniform luma can carry changing chroma");
    Array.Fill(y, (byte)0);
    Check(!InterpolationPolicy.ValidLuma(y, a, b, 0.5f), "Reject damaged all-black intermediate");
    y[3] = 20;
    Check(InterpolationPolicy.ValidLuma(y, a, b, 0.5f), "Do not skip fine detail between old stride-7 samples");
    b[3] = 20;
    Array.Fill(y, (byte)126);
    Check(!InterpolationPolicy.ValidLuma(y, a, b, 0.5f), "Do not confuse a corrupted frame with a flat fade");
    Check(Service("VideoJobModels").Contains("InterpEngine { get; set; } = InterpolationPolicy.Rife;") &&
          Service("VideoJobModels").Contains("InterpolationPolicy.JobEngine(InterpEngine)") &&
          Service("AppSettings").Contains("Get(KeyInterpEngine, InterpolationPolicy.Rife)"),
          "Missing engine preferences and new job specs default to RIFE");
}
// Simulate contour erasure, unmodified inputs, stride padding and motion.
foreach (int scale in new[] {2, 3, 4})
{
    const int w=15,h=11;
    int srcStride=w*4+12, dstStride=w*scale*4+16;
    var src = Enumerable.Repeat((byte)180, h*srcStride).ToArray();
    var dst = Enumerable.Repeat((byte)180, h*scale*dstStride).ToArray();
    var clean = dst.ToArray();
    AnimeReconstruction.Apply(src,srcStride,w,h,dst,dstStride,scale,default);
    Check(dst.SequenceEqual(clean), "Do not sharpen static flat backgrounds");
    for (int y=0; y<h; ++y)
    {
        src[y*srcStride+4] = 182;
        for (int c=0;c<3;++c) src[y*srcStride+7*4+c] = 105;
    }
    var original = src.ToArray();
    AnimeReconstruction.Apply(src,srcStride,w,h,dst,dstStride,scale,default);
    Check(original.SequenceEqual(src), "Never write into a borrowed decoder frame");
    for (int y=0; y<h*scale; ++y)
    {
        var pos = y*dstStride+(7*scale+scale/2)*4;
        Check(dst[pos] >= 158 && dst[pos] < 168 && dst[pos]==dst[pos+1] &&
              dst[pos]==dst[pos+2] && dst[pos+3]==180, "Recover missing strokes with bounded neutral correction");
        Check(dst.AsSpan(y*dstStride,scale*5*4).IndexOfAnyExcept((byte)180) < 0 &&
              dst.AsSpan((y+1)*dstStride-16,16).IndexOfAnyExcept((byte)180) < 0,
              "Ignore small fluctuations and leave row padding alone");
    }
    var repeat = clean.ToArray();
    AnimeReconstruction.Apply(src,srcStride,w,h,repeat,dstStride,scale,default);
    Check(repeat.SequenceEqual(dst), "Animation correction must not depend on prior frames");
    bool cancelled=false;
    try { AnimeReconstruction.Apply(src,srcStride,w,h,repeat,dstStride,scale,new CancellationToken(true)); }
    catch (OperationCanceledException) { cancelled=true; }
    Check(cancelled && repeat.SequenceEqual(dst), "Cancel before writing the first line");
}
Console.WriteLine("PASS anime reconstruction, bounded luma, deterministic 2x/3x/4x, stride and cancellation");
{
    // Same brightness, different tint. Correct the cast without painting
    // over the model's within-pixel detail, the alpha channel or padding.
    foreach (int scale in new[] {2, 3, 4})
    {
        var src = new byte[] {148, 124, 128, 255};
        int stride = scale * 4 + 1;
        var dst = Enumerable.Repeat((byte)128, scale * stride).ToArray();
        dst[0] += 3; dst[4] -= 3;
        AnimeReconstruction.Apply(src, 4, 1, 1, dst, stride, scale, default);
        Check(dst[0]-dst[4] == 6 && dst[4] > 125 && dst[1] < 128 && dst[2] == 128 &&
              dst[3] == 128 && dst[stride-1] == 128, "Bounded chroma recovery preserves details, alpha and padding");
    }
    // High-contrast reconstructed outline keeps its sharp luma while chroma cast is still corrected.
    {
        var src = new byte[] { 148, 124, 128, 255 };
        int stride = 2 * 4;
        var dst = new byte[] {
            40, 40, 40, 255,   216, 216, 216, 255,
            40, 40, 40, 255,   216, 216, 216, 255,
        };
        var withCast = dst.ToArray();
        AnimeReconstruction.Apply(src, 4, 1, 1, withCast, stride, 2, default);
        var neutralSrc = new byte[] { 128, 128, 128, 255 };
        var neutralLuma = dst.ToArray();
        AnimeReconstruction.Apply(neutralSrc, 4, 1, 1, neutralLuma, stride, 2, default);
        // 即使源亮度显著更低（100 vs 平均 128），高对比轮廓块也绝不触发亮度回拉柔化。
        var darkerSrc = new byte[] { 100, 100, 100, 255 };
        var darkerOut = dst.ToArray();
        AnimeReconstruction.Apply(darkerSrc, 4, 1, 1, darkerOut, stride, 2, default);
        Check(darkerOut.SequenceEqual(dst) && neutralLuma.SequenceEqual(dst) &&
              withCast[0] == 48 && withCast[1] == 38 && withCast[2] == 40 &&
              withCast[4] == 224 && withCast[5] == 214 && withCast[6] == 216 &&
              withCast[4] - withCast[0] == 176,
              "High-contrast outline preserves sharp luma while correcting blue chroma cast");
    }
    // GPU double-buffer policy and VideoTileBuffer dual-slot isolation.
    {
        Check(InferenceMemoryPolicy.AllowGpuDoubleBuffer(2048L << 20, false, 16L << 20) &&
              !InferenceMemoryPolicy.AllowGpuDoubleBuffer(512L << 20, false, 16L << 20) &&
              !InferenceMemoryPolicy.AllowGpuDoubleBuffer(2048L << 20, true, 16L << 20) &&
              !InferenceMemoryPolicy.AllowGpuDoubleBuffer(4096L << 20, false, 40L << 20),
              "AllowGpuDoubleBuffer respects memory ceiling, trim and tile cap");
        var db = new VideoTileBuffer();
        var s0 = db.Acquire(64);
        s0[0] = 1.5f;
        db.SwapOutputSlot();
        var s1 = db.Acquire(64);
        Check(!ReferenceEquals(s0, s1) && s0[0] == 1.5f, "Dual slots stay isolated");
        db.TrimAlt();
        var s0Again = db.Acquire(32);
        Check(ReferenceEquals(s0, s0Again), "TrimAlt releases alternate slot and restores primary slot");
    }
    // Slow frame gentle hint policy and lifecycle.
    {
        Check(JobMetrics.SlowFrameAdvice(19_999, 1, 120, true) == null &&
              JobMetrics.SlowFrameAdvice(20_000, 1, 120, true) != null &&
              JobMetrics.SlowFrameAdvice(7_999, 2, 120, true) == null &&
              JobMetrics.SlowFrameAdvice(8_000, 2, 120, true) != null &&
              JobMetrics.SlowFrameAdvice(25_000, 3, 120, true) == null &&
              JobMetrics.SlowFrameAdvice(25_000, 2, 59, true) == null &&
              JobMetrics.SlowFrameAdvice(9_500, 2, 90, false) != null,
              "SlowFrameAdvice thresholds and frame bounds");
        string advice = JobMetrics.SlowFrameAdvice(9_500, 2, 90, true)!;
        Check(LogPrivacy.IsSafe(advice) && !advice.Contains("预计剩余"), "Advice stays privacy-safe without fake ETA");
        JobMetrics.Reset("测试");
        JobMetrics.SetHint(advice);
        Check(JobMetrics.CurrentHint == advice, "SetHint stores current hint");
        JobMetrics.EndVideo();
        Check(JobMetrics.CurrentHint == "", "EndVideo clears hint");
    }
    const int size = 19, planeSize = size * size;
    float[] Ramp(int[] row, bool vertical = false)
    {
        var rgb = Enumerable.Repeat(-3f, 3*planeSize + 8).ToArray();
        for (int c = 0; c < 3; c++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            rgb[c*planeSize + y*size + x] = (row[Math.Clamp((vertical ? y : x) - 6, 0, row.Length - 1)] + 5*c) / 255f;
        return rgb;
    }
    foreach (int[] profile in new[]{ new[]{65}, new[]{25,25,230,230}, new[]{23,23,184,23,23},
                                     new[]{20,21,24,25,28,30,31} })
    {
        float[] rgb = Ramp(profile), copy = rgb.ToArray();
        AnimeReconstruction.PrepareEdges(rgb, size, size, default);
        Check(rgb.SequenceEqual(copy), "Do not sharpen hard edges, impulse noise, gradients or flat areas");
    }
    int[] ramp = {20,22,42,114,204,226,228};
    float[] before = Ramp(ramp), horizontal = Ramp(ramp), vertical = Ramp(ramp, true);
    AnimeReconstruction.PrepareEdges(horizontal, size, size, default);
    AnimeReconstruction.PrepareEdges(vertical, size, size, default);
    int start = 9*size + 8;
    Check(horizontal[start] < before[start] && horizontal[start+2] > before[start+2],
          "Tighten both shoulders of a soft outline");
    for (int y = 0; y < size; y++)
    for (int x = 0; x < size; x++)
    {
        int p = y * size + x;
        float d = horizontal[p] - before[p];
        Check(Math.Abs(d) <= 14.001f/255 && Math.Abs(horizontal[p] - vertical[x*size+y]) < .00001f &&
              Math.Abs(horizontal[p+planeSize] - before[p+planeSize] - d) < .00001f &&
              Math.Abs(horizontal[p+2*planeSize] - before[p+2*planeSize] - d) < .00001f,
              "Orientation symmetry, neutral correction and bounded gain");
    }
    Check(horizontal.AsSpan(planeSize*3).IndexOfAnyExcept(-3f) < 0, "Do not touch unused tile storage");
    var tile = Ramp(ramp);
    var canceled = false;
    try { AnimeReconstruction.PrepareEdges(tile, size, size, new CancellationToken(true)); }
    catch (OperationCanceledException) { canceled = true; }
    Check(canceled && tile.SequenceEqual(before), "Edge correction respects cancellation before writing");
    var tiny = new float[3];
    AnimeReconstruction.PrepareEdges(tiny, 1, 1, default);
    bool invalid = false;
    try { AnimeReconstruction.PrepareEdges(tiny, 1, 2, default); }
    catch (ArgumentException) { invalid = true; }
    Check(invalid, "Validate planar buffer length on tiny tiles");
    var upscaleSource = Service("UpscaleService");
    Check(upscaleSource.Contains("correctAnime = !flag && imageTarget == null") &&
          upscaleSource.Contains("correctAnime && runner.Model.Key == \"artcnn-c4f32-ds\"") &&
          upscaleSource.Contains("AnimeReconstruction.PrepareEdges(array.AsSpan(0, num)") &&
          upscaleSource.Contains("correctAnime && runner.Model.Key == \"animevideov3\""),
          "ArtCNN DS and AnimeVideoV3 have separate corrections, skip alpha and pre-restored inputs");
}
Console.WriteLine("PASS anime chroma and ArtCNN DS directional edge recovery");
// Freeze the same ABI and decision ownership across all packaged targets.
foreach (var (abi, expectedHash) in new[] {
    ("arm64-v8a", "019BE373D65FF50125ADD0FE6FE8533B46F0A5D3C400F2C36F2CEE07C9C5267F"),
    ("armeabi-v7a", "2184BB14976A26A321ADA7E44386E1183DCD7952F13E72D17F2FD61C5C16F913"),
    ("x86_64", "D68EE1C6C98B7214BC708610F85A869177907D4B3194496956321E8F523063B4")
})
{
    var lib = File.ReadAllBytes(Path.Combine(app, "Platforms", "Android", "libs", abi, "libalhift.so"));
    Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lib)) == expectedHash, "ALH v5.1 library " + abi);
    Check(lib.AsSpan().IndexOf("alhift-5.1+gc826cc87+abi2"u8) >= 0, "ALH v5.1 build tag " + abi);
}
string flow = Service("AlhFlowService");
Check(flow.Contains("AlhV2FlagDedupOff = 1 << 1") &&
      flow.Contains("ManagedDecisions = AlhV2FlagDedupOff | (1 << 3)") &&
      flow.Contains("SetFlagsNative(ManagedDecisions)") && flow.Contains("flags = ManagedDecisions,"),
      "ALH automatic dedup and scene detection must stay disabled in both ABIs");
Console.WriteLine("PASS frozen ALH v5.1 checksums, build tags and flag wiring");
{
    const long free = (4626L - 216L) << 20;
    var large = VideoUpscalePolicy.Plan(3840, 2160, 3, 30, 6L << 30, true, false, (_,_)=>true);
    Check(!large.NeedsApproval && large.W==11520 && large.H==6480, "Canvas uses actual memory budget");
    var srSquare = VideoUpscalePolicy.Plan(2160, 2160, 2, 60, free, true, true, (_, _) => true);
    Check(!srSquare.NeedsApproval && srSquare.W == 4320 && srSquare.H == 4320 && srSquare.Pixels * 4 == 74649600 &&
          srSquare.UseX2 && srSquare.EncoderFps == 60, "The reported 71.2 MiB canvas must work on capable devices");
    foreach (int factor in new[] {2, 4})
    {
        int input = 4320/factor;
        var fallback = VideoUpscalePolicy.Plan(input,input,factor,60,free,true,true,
            (w,h) => w <= 1440 && h <= 1440, (_,_)=>false, softwareAvailable:true);
        Check(fallback.SoftwareHevc && !fallback.NeedsApproval && fallback.W==4320 && fallback.H==4320 &&
              fallback.EncoderFps==60 && fallback.UseX2==(factor==2) &&
              fallback.RequiredBytes==VideoUpscalePolicy.Peak((long)input*input,4320L*4320,false,false,factor==2)
                  + VideoUpscalePolicy.HevcReserve(fallback.Pixels), "Use full software target with encoder memory accounted");
        var limited = VideoUpscalePolicy.Plan(input,input,factor,60,fallback.RequiredBytes-1,true,true,
            (_,_)=>false, softwareAvailable:true);
        Check(limited.MemoryLimited && limited.NeedsApproval && limited.W<4320 && limited.RequiredBytes<fallback.RequiredBytes,
              "Real memory pressure must still protect the process");
        var hardware = VideoUpscalePolicy.Plan(input,input,factor,60,free,true,true,(_,_)=>true, softwareAvailable:true);
        Check(!hardware.SoftwareHevc && !hardware.NeedsApproval, "Prefer working system encoder");
    }
    Check(VideoUpscalePolicy.FitsSoftwareHevc(7680,4320,60) && VideoUpscalePolicy.FitsSoftwareHevc(386,226,24)
          && VideoUpscalePolicy.FitsSoftwareHevc(3840,2160,120) && VideoUpscalePolicy.FitsSoftwareHevc(3840,2160,180)
          && !VideoUpscalePolicy.FitsSoftwareHevc(721,720,30) && !VideoUpscalePolicy.FitsSoftwareHevc(8192,8192,24)
          && !VideoUpscalePolicy.FitsSoftwareHevc(8192,4320,180), "HEVC even dimensions, levels and sample rate");
    string home = File.ReadAllText(Path.Combine("flutter_ui","android","FlutterHome.java"));
    string debug = Service("AppDebug");
    Check(home.Contains("getPackageInfo(getPackageName(), 0).versionName") &&
          home.Contains("\"ALHPro-日志-\" + appVersion()") &&
          debug.Contains("===== ALH Pro {version} 日志 ====="),
          "Shared and exported logs identify the app version in name and content");
    Check(Service("MediaFrameIO").Contains("if (!_muxerStarted && SoftwareHevc.Available") &&
          Service("MediaFrameIO").Contains("_software.Write(array, tailPlan[t]") &&
          Service("MediaFrameIO").Contains("StartMuxer(format, rotationDegrees, audioSource, ct)") &&
          Service("MediaFrameIO").Contains("_software.Write(toYuv(), _timebase.PeekNextPtsUs()") &&
          Service("MediaFrameIO").Contains("_software?.Dispose()"), "HEVC fallback must reuse timebase, audio, orientation and cleanup");
    Check(Service("UpscaleService").Contains("AdrenoTilePolicy.Cap(device, cap, heavy") &&
          Service("UpscaleService").Contains("runner.Latency.Observe(") &&
          Service("UpscaleService").Contains("buffer.Reuse.Clear()") &&
          Service("UpscaleService").Contains("InferChecked(runner, padded") &&
          Service("UpscaleService").Contains("InferChecked(runner, array") &&
          Service("UpscaleService").Contains("!manualGpu && UpscaleGpuWatch.Recover") &&
          Service("UpscaleGpuWatch").Contains("if (ended) return;"),
          "All upscale models share the checked path and protect active native calls");
    Console.WriteLine("PASS 4320x4320 exact 2x/4x HEVC fallback, hardware priority and memory guard");
    foreach (int size in new[]{0,128,256,384,512,-1,129,640,int.MaxValue})
    {
        int limited = size is 128 or 256 or 384 or 512 ? size : 640;
        Check(InferenceMemoryPolicy.VideoTileCap(768,2,5L<<30,1024L*1024,false,size) == limited,
              "Legacy/invalid tile must remain auto, explicit input size limits the tile");
        Check(InferenceMemoryPolicy.VideoTileCap(768,4,256L<<20,1024L*1024,true,size) == Math.Min(limited,256),
              "Manual options never bypass the device memory cap");
    }
    var mux = Service("MediaFrameIO");
    Check(Service("VideoJobModels").Contains("videoOptions.KeepAudio = KeepAudio;") &&
          Service("VideoService").Contains("keepAudio: opt.KeepAudio") &&
          mux.IndexOf("if (!keepAudio)") > mux.IndexOf("ProbeColor(audioSource, announce: true") &&
          mux.Contains("audioSource = null;") && Service("UpscaleService").Contains("videoTileSize: opt.UpscaleTileSize"),
          "Silent exports retain source colour probing and both encoder paths share the mute flag");
    Console.WriteLine("PASS video tile limits, safe defaults and independent audio selection");
    Check(InferenceMemoryPolicy.VideoTileCap(768,4,2600L << 20,4320L*4320,true) <= 384
          && InferenceMemoryPolicy.VideoTileCap(768,4,800L << 20,4320L*4320,true) <= 256
          && InferenceMemoryPolicy.VideoTileCap(192,2,free,4320L*4320,false) <= 192
          && Service("UpscaleService").Contains("bool compact = adreno || videoTarget != null")
          && Service("UpscaleService").Contains("_cpuPoolShape.W > 0 ? 2 : 1")
          && Service("VideoService").Contains("reuseBudget = Budget(parallel, true)") && Service("VideoService").Contains("MemoryGuard.Require(reuseBudget")
          && Service("VideoService").Contains("if (pairedUpscale && !sameNext)")
          && Service("VideoService").Contains("pairedUpscale ? sameNext : allowReuse")
          && Service("VideoService").Contains("if (!pairedUpscale) previousInput = source.Retain()"),
          "Bounded software path with a single pooled shape, serial lookahead and no stale retained input");
    var fit = VideoUpscalePolicy.Plan(2160, 2160, 2, 60, free, true, true, (w,h) => (long)w*h <= 3072*3072);
    Check(fit.NeedsApproval && fit.UseX2 && fit.W == 3072 && fit.H == 3072 && fit.EncoderLimited &&
          !fit.MemoryLimited && fit.Adjustment.Contains("4320×4320") && fit.Adjustment.Contains("3072×3072"),
          "AVC fallback must disclose requested and actual output");
    var slow = VideoUpscalePolicy.Plan(2160, 2160, 2, 60, free, true, true, (_,_) => false, (_,_) => true);
    Check(!slow.NeedsApproval && slow.W == 4320 && slow.EncoderFps == 24, "Keep exact dimensions with lower codec key");
    var one = VideoUpscalePolicy.Plan(2160, 2160, 2, 60, free, true, true, (w,h) => w == 2160 && h == 2160);
    Check(one.NeedsApproval && one.W == 2160 && one.UseX2 && one.Adjustment.Contains("不放大"), "1x requires explicit approval");
    var unknown = VideoUpscalePolicy.Plan(1920, 1080, 2, 30, null, true, false, null);
    Check(!unknown.NeedsApproval && unknown.W == 3840 && unknown.H == 2160, "Unknown capability is not rejection");
    foreach (var (available, is64) in new (long?,bool)[]{(null,true), (free,false), (510L << 20,true)})
    {
        var reduced = VideoUpscalePolicy.Plan(2160,2160,2,60,available,is64,true,null);
        Check(reduced.NeedsApproval && reduced.MemoryLimited && reduced.W >= 2160 && reduced.W < 4320 &&
              reduced.RequiredBytes <= (available ?? long.MaxValue), "Conservative admission for constrained memory");
    }
    void Reject(int w, int h, double scale, long mem, Func<int,int,bool> canEncode)
    {
        try { VideoUpscalePolicy.Plan(w,h,scale,60,mem,true,true,canEncode); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException) { return; }
        throw new Exception($"Unexpectedly accepted {w}x{h} at {scale}");
    }
    Reject(0,1080,2,free,null);
    Reject(int.MaxValue,1,2,free,null);
    Reject(4097,2160,2,free,null);
    Reject(1080,1080,double.NaN,free,null);
    Reject(2160,2160,2,0,null);
    Reject(2160,2160,2,free,(w,h) => w < 2160 || h < 2160);
    var rnd = new Random(1221);
    for (int i = 0; i < 5000; i++)
    {
        int w = rnd.Next(32,2049), h = rnd.Next(32,2049), cap = rnd.Next(2049,4097);
        var plan = VideoUpscalePolicy.Plan(w,h,rnd.Next(2,5),30,free,true,true,(x,y)=>x<=cap && y<=cap);
        Check(((plan.W | plan.H) & 1) == 0 && plan.W >= w && plan.H >= h && plan.W <= cap && plan.H <= cap &&
              plan.W <= plan.RequestedW && plan.H <= plan.RequestedH &&
              Math.Abs((long)plan.W*h - (long)plan.H*w) <= w+h, "Invalid output geometry");
    }
    var serial = VideoUpscalePolicy.Peak(4665600,18662400,false,false,true);
    var parallelPeak = VideoUpscalePolicy.Peak(4665600,18662400,true,false,true);
    Check(serial < parallelPeak && parallelPeak < VideoUpscalePolicy.Peak(4665600,18662400,true,true,true) &&
          serial < VideoUpscalePolicy.Peak(4665600,18662400,false,false,false), "Reserve the queue, cache and native 4x workspace");
    Check(video.Contains("spec.UpscalePlan.NeedsApproval") && video.IndexOf("spec.UpscalePlan.NeedsApproval", StringComparison.Ordinal) < video.IndexOf("await JobHost.EnsureNotifyPermissionAsync()", StringComparison.Ordinal) &&
          video.Contains("确认超分尺寸") && Service("VideoUpscalePlanning").Contains("if (plan.NeedsApproval)") &&
          Service("VideoJobModels").Contains("videoOptions.UpscalePlan = UpscalePlan") &&
          Service("UpscaleService").Contains("(videoTarget.W, videoTarget.H)") &&
          Service("VideoService").Contains("target?.EncoderFps ??") &&
          Service("MediaFrameIO").Contains("CreateVideoSizeCheck") &&
          Service("MediaFrameIO").Contains("video/hevc") && Service("VideoUpscalePlanning").Contains("TryRequestedSize") &&
          Service("VideoService").Contains("int factor = interpolate ? opt.InterpFactor : 1") && !Service("VideoService").Contains("outFps = num7"), "Never substitute unapproved dimensions in queue or worker");
    for (int length = 128; length < 162; length++)
    {
        float[] values = Enumerable.Repeat(.5f,length).ToArray();
        Check(!GpuQualify.NormalTile(values) && GpuQualify.Inspect(values)!=null, "Constant tile");
        values[^1] = 1;
        Check(GpuQualify.NormalTile(values) && GpuQualify.Inspect(values)==null, "Tile last pixel");
        foreach(float bad in new[]{ float.NaN, float.NegativeInfinity, float.PositiveInfinity, 2.01f, -2.01f })
            foreach(int i in new[]{0, 61, length-1})
            {
                var copy = (float[])values.Clone();
                copy[i] = bad;
                Check(!GpuQualify.NormalTile(copy) && GpuQualify.Inspect(copy)!=null, "Invalid output across SIMD and scalar tails");
            }
    }
    var buffer = new VideoTileBuffer();
    var plain = new float[] { 0,0,0,0, 0.5f,0.5f,0.5f,0.5f, 1,1,1,1, float.NaN };
    Check(buffer.TrySolid(plain,4,16,out var expanded) && expanded[15]==0 && expanded[16]==.5f &&
          expanded[47]==1 && buffer.TrySolid(new float[12],4,64,out _), "Solid planes and black tiles");
    plain[11]=.99999f;
    Check(!buffer.TrySolid(plain,4,16,out _) && !buffer.TrySolid(new float[]{float.NaN,0,0},1,4,out _),
          "Small differences and invalid planes must not bypass inference");
    Check(Service("UpscaleService").Split("preferNative4x: plan?.ApplyPreScale == true").Length == 3,
          "Clean auto-repair jobs select direct 2x, repair keeps 4x");
    float[] full = buffer.Acquire(1024);
    full[0] = 0.4f;
    full[1023] = float.NaN;
    var edge = buffer.Acquire(16);
    Check(ReferenceEquals(full, edge) && GpuQualify.InspectTile(edge.AsSpan(0,16)) == null &&
          GpuQualify.Inspect(full) != null && buffer.Acquire(2048).Length == 2048,
          "Edge tiles must reuse storage without validating stale cells");
    Check(Service("NcnnNet").Contains("Marshal.Copy(num4, array, 0, length)") &&
          Service("VideoService").Contains("previousOutput.Retain(), duration, last, RepeatOutput: opt.Upscale") &&
          Service("MediaFrameIO").Contains("FeedFrame(() => previous, _duration, 0, ct)") &&
          Service("MediaFrameIO").Contains("if (num4 < 0) prepFailure") &&
          Service("MediaFrameIO").Contains("ReleaseEncoder();") &&
          Service("MediaFrameIO").Contains("_skipFirst = skipFirst;") &&
          Service("MediaFrameIO").Contains("Math.Max(_fps, (int)Math.Round(_timebase.TimelineFps))"), "Ordered YUV reuse, independent PTS and codec retries");
    var terms = Service("Agreement");
    var settings = File.ReadAllText(Path.Combine(app, "Views/SettingsPage.cs"));
    var consent = Service("AppSettings");
    Check(consent.Contains("DisclaimerRev = 6") && consent.Contains("text != DisclaimerStamp()") &&
          terms.Contains("先备份原件") && terms.Contains("任务中断") && terms.Contains("异常发热") &&
          terms.Contains("人身损害") && terms.Contains("重大过失") && terms.Contains("依法享有的权利") &&
          terms.Contains("仅在你主动分享或导出时") && terms.Contains("IP 地址") && terms.Contains("gh-proxy.com") &&
          terms.Contains("GPL-3.0") && terms.Contains("允许商业使用") &&
          !terms.Contains("一切后果") && !terms.Contains("完整公开修改后的源代码"),
          "Consent revision, non-waivable rights, local processing, sharing scope and GPL notices");
    Check(terms.Contains("导出不代表获得素材授权") && !terms.Contains("商用都可以") &&
          settings.Contains("Agreement.AgreementText") && !settings.Contains("继续分享") && settings.Contains("AppDebug.ExportLog(destination)") &&
          !video.Contains("DisclaimerPage.ExportMessage") && !photo.Contains("DisclaimerPage.ExportMessage"),
          "Consistent agreement, export and log privacy notices");
    Console.WriteLine("PASS 5000 adaptive video geometries, 2160-square @60, memory, AVC, approval and disclosure");
}
string rife = Service("RifeService"), pipeline = Service("VideoService"), native = Service("NcnnNet");
Check(pipeline.Contains("new RifeInputPair(a.RifeIdentity, b.RifeIdentity") && rife.Contains("_prepared.CanAdvance(stamp)") && rife.Contains("(_padA, _padB) = (_padB, _padA)") &&
      pipeline.Contains("span.Phase(i), token, rifePair") && rife.Contains("RifePolicy.ProbeKey(RifeThreads(), BenchmarkSide(spec))") &&
      rife.Contains("return _output = RunPair(net, _padA!, _padB!") &&
      pipeline.Contains("wallMs - (Android.OS.SystemClock.UptimeMillis() - awakeStart)"), "RIFE video integration and suspend accounting");
Check(pipeline.Contains("leftIndex = emitted / factor + 1") && pipeline.Contains("last ? totalSrc : leftIndex") &&
    pipeline.Contains("if (current != reportedIndex)"), "Report active source frame instead of the decoded look-ahead");
Check(rife.Contains("GetNcnn(fullOnly: true)") && rife.Contains("net.VulkanActive") &&
    rife.Contains("RifePolicy.Next(_backend)") && rife.Contains("net.Dispose()"), "Full precision path");
int gpuTiming = rife.IndexOf("gpuMs = MeasureProbeMs(cand", StringComparison.Ordinal);
Check(gpuTiming > rife.IndexOf("if (!QualifyGpu(cand", StringComparison.Ordinal)
    && gpuTiming < rife.IndexOf("gpuNet = cand", StringComparison.Ordinal)
    && rife.IndexOf("catch (Exception exProc)", gpuTiming, StringComparison.Ordinal) > gpuTiming
    && !rife.Contains("MeasureProbeMs(gpuNet,"), "GPU timing must participate in precision retry");
Check(rife.Contains("rowBytes = bmp.RowBytes;") && !rife.Contains("bmp.Info.RowBytes") &&
    rife.Contains("pixels == IntPtr.Zero"), "RIFE must respect the actual source stride");
var endpoint = File.ReadAllText(Path.Combine(app, "Platforms", "Android", "FlutterEndpoint.cs"));
{
    const string stamp = "[12:34:56.789] · 明细 ";
    string[] privateValues =
    {
        "姓名：示例甲", "QQ号:12345678", "微信号:123def", "display_name=Someone", "输入文件: /storage/emulated/0/DCIM/示例甲 旅行 01.mp4 · 9MB",
        "读取失败: content://media/external/video/417?name=示例甲", "系统返回：/data/user/0/cache/示例甲",
        "file:///sdcard/示例甲", @"X:\Accounts\示例甲\My Files\film.MOV", "Alice sample 02.JPEG",
        "[作业] 补帧 · 输入 示例甲 · 2x", "读取视频信息失败(示例甲): IOException", "开始处理: 示例甲",
        "设备: Personal Model · 芯片 example", "android_id=abc123", "IMEI: 123456789012345",
        "MAC=de:ad:be:ef:00:11", "local 192.0.2.9", "2001:0db8::abcd", "person@example.invalid",
        "https://example.invalid/test?token=demo", "Authorization: Bearer demo", "access_token=demo",
        "content%3A%2F%2Fexample.invalid%2Fprivate", "☎ +86 138 0000 0000", "姓名=示例甲\nsecond row",
        "src_3c9200e8afe64fc3a76f68b72722abc1", "id 2bbefaaf-226d-48e8-a541-e9bb242211e4"
    };
    string[] usable =
    {
        "补帧完成:新增 165 帧", "类型: System.IO.IOException", "拆帧色彩:BT.601/limited · 解码器报 std=0/trc=0/rng=2",
        "参数快照: 超分 关 · 补帧 4x · 去除重复帧 开(动漫模式/去除一拍四/相位对齐 开)",
        "编码参数: 2160×2160 @60fps · 编码器 c2.mtk.avc.encoder · 码率 34.5 Mbps",
        "去重首窗 60 帧，重复 35/60(58%) · 平均保留 10 fps（含首尾）",
        "总耗时: 3.66 秒 · 源 2.5 秒 → 成片 2.508 秒(差 +0.008 秒)· 60 源帧 → 120 输出帧",
        "RIFE 4.6 · GPU · 平均 345 ms/帧 · 输出 1920×1080"
    };
    for (int i = 0; i < privateValues.Length; i++)
        Check(!LogPrivacy.IsSafe(privateValues[i]) && !LogPrivacy.IsStoredRecord(stamp + privateValues[i]), $"private diagnostic {i}");
    foreach (string msg in usable)
        Check(LogPrivacy.IsSafe(msg) && LogPrivacy.IsStoredRecord(stamp + msg), "diagnostic disappeared: " + msg);
    string expected = string.Concat(usable.Select(msg => stamp + msg + Environment.NewLine));
    string old = "\uFEFF" + string.Join("\r\n", privateValues.Select(msg => stamp + msg)) +
        "\r\norphaned name\r\n" + stamp + new string('x', 100_000) + "\n" + expected + stamp + "partial name";
    using var src = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(old));
    using var dest = new MemoryStream();
    LogPrivacy.Export(src, dest);
    string formatted = expected.Replace("] · 明细 ", "] [诊断] ").Replace(" · ", "  ");
    Check(LogPrivacy.FormatExport("[12:00:00.100] ⚠ 警告 GPU 交出来的画面是坏的") ==
          "[12:00:00.100] [警告] GPU 输出数值异常", "Professional log format also applies to historical probes");
    Check(dest.CanWrite && System.Text.Encoding.UTF8.GetString(dest.ToArray()) == formatted,
        "streamed log export must omit legacy private data, continuation, oversized and truncated records");
    Check(LogPrivacy.FilterText(usable[0] + "\n" + privateValues[0]) == usable[0], "detail filtering");
    string diagnostic = Service("AppDebug");
    Check(diagnostic.IndexOf("LogPrivacy.IsSafe(msg)", StringComparison.Ordinal) < diagnostic.IndexOf("Android.Util.Log.Debug", StringComparison.Ordinal)
        && diagnostic.Contains("LogPrivacy.IsSafe(msg)") && diagnostic.Contains("LogPrivacy.IsStoredRecord(text)") &&
        diagnostic.Contains("LogPrivacy.Export(source, destination)") && endpoint.Contains("AppDebug.ExportLog(") &&
        !endpoint.Contains("File.Open(AppDebug.LogPath") && !Service("VideoJobRunner").Contains("Path.GetFileName("),
        "filtering must precede UI, file and Android logs, and also cover legacy log reads and exports");
    Console.WriteLine($"PASS log privacy: {privateValues.Length} sensitive cases, telemetry retained, filtered legacy export and UI");
}
Check(endpoint.Contains("x.Head,x.Body,x.Important") &&
      endpoint.IndexOf("options.ToJsonString()",StringComparison.Ordinal) >= 0 &&
      endpoint.IndexOf("options.ToJsonString()",StringComparison.Ordinal) <
          endpoint.IndexOf("AppSettings.DisclaimerAccepted =",StringComparison.Ordinal),
      "Save optional update preference before accepting terms and expose emphasis to both clients");
Check(endpoint.Contains("logStart = AppDebug.UiLogSequence") &&
    endpoint.Contains("AppDebug.Recent(5, logStart)") && endpoint.Contains("ApplyPending()") &&
    endpoint.Contains("if (Busy || !Preferences.Default.ContainsKey(PendingKey)) return;"),
    "Separate live per-tool log cursors and apply deferred session changes only when idle");
{
    var upx = Path.Combine(app, "Assets", "models", "upx");
    var plus = File.ReadAllLines(Path.Combine(upx, "realesrgan-x4plus.param"));
    using var weights = File.OpenRead(Path.Combine(upx, "realesrgan-x4plus.bin"));
    Check(plus[0] == "7767517" && plus[1] == "999 1782" && plus.Length == 1001 &&
          plus[2].EndsWith("0 1 data") && plus[^1].Contains("output 0=3") &&
          Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(weights)) ==
              "713EE713B0353AFAA27976F0563A64A5043BD70B9BD8936C2E26E25EBCDBCDDF",
          "Real-ESRGAN x4plus network and full model weights");
    var upscaler = Service("UpscaleService");
    Check(upscaler.IndexOf("realesrgan-x4plus.param", StringComparison.Ordinal) >
          upscaler.IndexOf("realesr_cugan_up4x_denoise3x.ncnn.param", StringComparison.Ordinal) &&
          upscaler.Contains("TileInputCap = 192") && upscaler.Contains("runner.Model.LargeWorkspace") &&
          endpoint.Split("UpscaleService.MaxPhotoModelIndex").Length == 4 &&
          Service("AppSettings").Contains("UpscaleService.MaxPhotoModelIndex") &&
          Service("VideoJobModels").Contains("VideoUpscalePolicy.Model(UpscaleModel)"),
          "Append Plus after existing IDs and keep video choices isolated");
    Check(!upscaler.Contains("sourceMix", StringComparison.OrdinalIgnoreCase) &&
          !Service("VideoService").Contains("SourceMix"), "No overlay of the source after model inference");
    Console.WriteLine("PASS photo x4plus assets and settings, video model isolation and pure output");
    var detail = File.ReadAllLines(Path.Combine(upx, "lsdir_compact_r3_x4.ncnn.param"));
    var detail2 = File.ReadAllLines(Path.Combine(upx, "lsdir_compact_r3_video_x2.ncnn.param"));
    Check(detail2[1].Trim() == "43 44" && detail2.Length == detail.Length + 2 &&
          detail2.Skip(2).Take(detail.Length - 2).SequenceEqual(detail.Skip(2).Select(l => l.Replace("/Add_output_0 output ", "/Add_output_0 video_x4 "))) &&
          detail2[^2].Contains("video_x4 reduced 0=3 1=0.5 2=0.5") && detail2[^1].Contains("reduced output 0=0.0 1=1.0") &&
          upscaler.Contains("lsdir_compact_r3_video_x2.ncnn.param") &&
          Service("AppSettings").Contains("Get(KeyVideoModel, 0)") &&
          endpoint.Contains("VideoUpscalePolicy.MaxVideoModel"), "Video Detail runs the full network then reduces inside ncnn");
    foreach (int id in new[] { -5, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, int.MaxValue })
        Check(VideoUpscalePolicy.Model(id) == (id is 1 or 2 or 5 or 6 or 7 ? id : (id is 3 or 4 ? 3 : 0)),
              "Reject unknown video model IDs and migrate legacy ArtCNN IDs");
    Check(VideoUpscalePolicy.ModelIndex(3) == 5 && VideoUpscalePolicy.ModelIndex(4) == 5 &&
          VideoUpscalePolicy.ModelIndex(5) == 6 && VideoUpscalePolicy.ModelIndex(6) == 7 &&
          VideoUpscalePolicy.ModelIndex(7) == 3 && VideoUpscalePolicy.ModelIndex(8) == 0 &&
          VideoUpscalePolicy.ModelIndex(2) == 2 &&
          upscaler.Contains("video ? VideoModel(") &&
          upscaler.Contains("Label = \"动漫轻量 ArtCNN C4F32_DS\"") &&
          upscaler.Contains("Label = \"写实 NomosUni SPAN\"") &&
          upscaler.Contains("Label = \"实拍 2xNomosUni Compact\"") &&
          upscaler.Contains("Label = \"高清修复 Real-CUGAN denoise3x\"") &&
          !upscaler.Contains("TwoPassAboveNative") &&
          VideoUpscalePolicy.MaxScale(6) == 2.0 &&
          VideoUpscalePolicy.MaxScale(5) == 4.0 &&
          VideoUpscalePolicy.MaxScale(7) == 4.0 &&
          upscaler.Contains("WaitPendingCompositeQuietly()") &&
          upscaler.Contains("WaitPendingComposite") &&
          !File.Exists(Path.Combine(upx, "artcnn_c4f32_x2.ncnn.param")) &&
          !File.Exists(Path.Combine(upx, "artcnn_c4f32_x4.ncnn.param")),
          "Video 3/5/6/7 map cleanly to ArtCNN/SPAN/Compact/CUGAN. Photo 4 stays isolated");
    var cuganFree = 4000L << 20;
    var plan2x = VideoUpscalePolicy.Plan(960, 540, 2, 30, cuganFree, true, true, (_, _) => true, largeWorkspace: true);
    var plan3x = VideoUpscalePolicy.Plan(960, 540, 3, 30, cuganFree, true, true, (_, _) => true, largeWorkspace: true);
    var plan4x = VideoUpscalePolicy.Plan(960, 540, 4, 30, cuganFree, true, true, (_, _) => true, largeWorkspace: true);
    var plan4xNormal = VideoUpscalePolicy.Plan(960, 540, 4, 30, cuganFree, true, true, (_, _) => true, largeWorkspace: false);
    Check(plan2x.UseX2 && !plan2x.UseX3 && !plan3x.UseX2 && plan3x.UseX3 && !plan4x.UseX2 && !plan4x.UseX3 &&
          plan4x.RequiredBytes == plan4xNormal.RequiredBytes + (256L << 20),
          "UseX3 and largeWorkspace 4x headroom");
    var detail3 = File.ReadAllLines(Path.Combine(upx, "lsdir_compact_r3_video_x3.ncnn.param"));
    Check(detail3[1].Trim() == "43 44" && detail3.Length == detail.Length + 2 &&
          detail3[^2].Contains("video_x4 reduced 0=3 1=0.75 2=0.75") &&
          detail3[^1].Contains("reduced output 0=0.0 1=1.0"), "Video Detail 3x in-graph resize");
    var genFull = File.ReadAllLines(Path.Combine(upx, "realesr_general_x4v3.ncnn.param"));
    var gen3 = File.ReadAllLines(Path.Combine(upx, "realesr_general_x4v3_video_x3.ncnn.param"));
    Check(gen3[0] == genFull[0] && gen3[1].Trim() == "75 76" && gen3.Length == genFull.Length + 2 &&
          gen3[^2].Contains("1 1 73 74 0=3 1=0.75 2=0.75") &&
          gen3[^1].Contains("1 1 74 out0 0=0.0 1=1.0"), "Video General 3x in-graph resize");
    var anime3 = File.ReadAllLines(Path.Combine(upx, "realesr_animevideov3_x3.ncnn.param"));
    Check(anime3[0] == "7767517" && anime3.Length == int.Parse(anime3[1].Split(' ')[0]) + 2 &&
          anime3[^1].StartsWith("Interp "), "AnimeVideoV3 3x param header and trailing resize");
    foreach (var pair in new[] { ("realesr_cugan_up2x_denoise3x", 2_500_000L), ("realesr_cugan_up3x_denoise3x", 2_500_000L) }) {
        string path = Path.Combine(upx, pair.Item1 + ".ncnn");
        var graph = File.ReadAllLines(path + ".param");
        Check(graph[0] == "7767517" && graph.Length == int.Parse(graph[1].Split(' ')[0]) + 2 &&
              new FileInfo(path + ".bin").Length >= pair.Item2,
              "Real-CUGAN asset header, layer count and weights: " + pair.Item1);
    }
    foreach (var pair in new[] { ("nomosuni_span_x2", 800000L), ("nomosuni_span_x4", 800000L), ("nomosuni_compact_x2", 1100000L) }) {
        string path = Path.Combine(upx, pair.Item1 + ".ncnn");
        var graph = File.ReadAllLines(path + ".param");
        Check(graph[0] == "7767517" &&
              graph.Length == int.Parse(graph[1].Split(' ')[0]) + 2 &&
              graph[^1].StartsWith("Clip ") &&
              new FileInfo(path + ".bin").Length >= pair.Item2,
              "NomosUni asset header, layer count, trailing clip and weights: " + pair.Item1);
    }
    foreach (int scale in new[] {2, 4}) {
        string path = Path.Combine(upx, $"artcnn_c4f32_ds_x{scale}.ncnn");
        var graph = File.ReadAllLines(path + ".param");
        Check(graph.Count(line => line.StartsWith("PixelShuffle ")) == scale / 2 &&
              graph.Length == int.Parse(graph[1].Split(' ')[0]) + 2 &&
              graph[^1].Contains("combined output") && new FileInfo(path + ".bin").Length > 180000,
              "ArtCNN DS graph, output, weights and number of doublings");
    }
    Check(VideoExportQuality.UpscaleFloor(18000000, 1920 * 1080, 3840 * 2160, 30, 2) == 36000000 &&
          VideoExportQuality.UpscaleFloor(18000000, 1920 * 1080, 3840 * 2160, 30, 3) == 45000000 &&
          VideoExportQuality.UpscaleFloor(18000000, 1920 * 1080, 3840 * 2160, 30, 1) == 0 &&
          VideoExportQuality.UpscaleFloor(int.MaxValue, 1024, 4096, 24, 2) == 6000000 &&
          VideoExportQuality.UpscaleFloor(0, 100, 400, 30, 3) == 0 &&
          pipeline.Contains("VideoExportQuality.UpscaleFloor(sourceBits, px, item3"), "Bound source-aware high-quality video bitrate");
    var full = File.ReadAllLines(Path.Combine(upx, "realesr_general_x4v3.ncnn.param"));
    var scaled = File.ReadAllLines(Path.Combine(upx, "realesr_general_x4v3_video_x2.ncnn.param"));
    Check(scaled[0] == full[0] && scaled[1].Trim() == "75 76" &&
        scaled.Length == full.Length+2 &&
        scaled.Skip(2).Take(full.Length-2).SequenceEqual(full.Skip(2).Select(l=>l.Replace("72 out0 ", "72 73 "))) &&
        scaled[^2].StartsWith("Interp") && scaled[^2].Contains("1 1 73 74 0=3 1=0.5 2=0.5") &&
        scaled[^1].Contains("1 1 74 out0 0=0.0 1=1.0") &&
        Service("UpscaleService").Contains("GpuQualify.Compare(array, array3, flag && !mixed") &&
        Service("UpscaleService").Contains("bool mixed = gpu && runner.GpuMixed;") &&
        Service("UpscaleService").Contains("disableLocalPool: disablePool, gpuMixed: mixed"),
        "Keep full-resolution model layers, downsample only the output, and qualify mixed precision");
}
Console.WriteLine("PASS 2x video model, tile headroom, mixed precision, active task settings and logs");
Check(endpoint.Contains("approvalId++") && endpoint.Contains("GetInt64()==approvalId")
    && endpoint.Contains("approval.TrySetResult") && endpoint.Contains("approval?.Task.IsCompleted==false"),
    "Reject replies after cancellation or when a different resize request is active");
Check(Service("JobPause").Contains("JobHost.NotifyControlChange()")
    && endpoint.Contains("JobHost.NotifyControlChange(stopping:true)") && Service("JobHost").Contains("ScheduleLocked(_session)"),
    "Pause, resume and stop refresh the notification without waiting for a frame");
Console.WriteLine("PASS native resize dialog identity, control notifications, GPU timing retry, RIFE stride");
foreach (var flag in new[] { "arithmetic", "storage", "packed" })
    Check(native.Contains("ncnn_option_set_use_fp16_" + flag + "(opt, 0)"), flag);
Check(Service("VideoStream").Contains("decoder.MemoryMode = true") && pipeline.Contains("BoundedFlow.Run") &&
      !pipeline.Contains(".jpg") && !pipeline.Contains("FrameTools.Decode(") && !pipeline.Contains("FeedBatch(") &&
      pipeline.Contains("source.SamePixels(previousInput)") && pipeline.Contains("RenderVideoFrameAsync(source.Bitmap"),
      "Direct source and exact upscale reuse");
Check(pipeline.Contains("enc.PreserveFrameCount = true;") &&
      pipeline.Contains("span.Append(lastDelta, next.Keep") && pipeline.Contains("span.Phase(i), token") &&
      pipeline.Contains("a.W, a.H, span.Phases") && flow.Contains("pinPhases.AddrOfPinnedObject()") &&
      pipeline.Contains("FrameTimebase.TrackTail(") && !pipeline.Contains("slots > MaxNkPerPair") &&
      Service("MediaFrameIO").Contains("_bufferInfo.Set(0, 0, presentationUs, MediaCodecBufferFlags.EndOfStream)") &&
      Service("MediaFrameIO").Contains("_muxer.WriteSampleData(_trackIndex, end, _bufferInfo)"),
      "VFR video track ends without duplicating the last upscale frame");
Check(Service("AlhFlowService").Contains("rawA ?? MediaFrameIO.SkiaToPlanar420") &&
      Service("MediaFrameIO").Contains("PackImage(image") && pipeline.Contains("a.Planes, b.Planes, a.W, a.H"),
      "Raw ALH wiring");
Check(Service("AppDebug").Contains("GetHistoricalProcessExitReasons") &&
    Service("JobHost").Contains("if (owner != _session") &&
    Service("VideoJobQueue").Contains("BeginQueueItem"), "Exit and service integration");
Console.WriteLine("PASS 100000 dimension plans, Vulkan fallback, thermal waits, exit reasons, streaming and service wiring");

Check(manifest.Descendants("uses-permission").Any(e =>
    (string)e.Attribute(android + "name") == "android.permission.FOREGROUND_SERVICE_MEDIA_PROCESSING"), "Media permission");
var typeFlags = XDocument.Load(Path.Combine(app, "Platforms/Android/Resources/values/job_fg_types.xml"));
Check(typeFlags.Descendants("integer").Single(e => (string)e.Attribute("name") == "job_fg_types").Value == "0x40002000",
    "Manifest must declare both specialUse and mediaProcessing");
var foreground = File.ReadAllText(Path.Combine(app, "JobForegroundService.cs"));
{
    var resultReceiver = File.ReadAllText(Path.Combine(app, "StopJobReceiver.cs"));
    var hostTargets = File.ReadAllText(Path.Combine(app, "..", "flutter_ui", "host.targets"));
    Check(foreground.Contains("SetContentIntent(OpenApp(ctx))") &&
          foreground.Contains("com.alhhh.alhpro.FlutterHome") &&
          foreground.Contains("ActivityFlags.ClearTop | ActivityFlags.SingleTop") &&
          resultReceiver.Contains("SetContentIntent(JobForegroundService.OpenApp(ctx))") &&
          !resultReceiver.Contains("MainActivity") && hostTargets.Contains("Remove=\"MainActivity.cs;App.cs;AppShell.cs;"),
          "Both notification paths open the Flutter launcher and the classic UI is excluded");
}
Check(foreground.Contains("IsAndroidVersionAtLeast(35)") && foreground.Contains("(ForegroundService)0x2000") &&
    foreground.Contains("JobHost.StopOnTimeout(session)") && Service("JobHost").Contains("_session == _timedOutSession"),
    "Media processing timeout guard");
Console.WriteLine("PASS API 35+ media processing permission, type mask and timeout guard");
var batteryPage = File.ReadAllText(Path.Combine(app, "Views/SettingsPage.cs"));
Check(batteryPage.Contains("Activated += BatteryWindowActivated") && batteryPage.Contains("Activated -= BatteryWindowActivated") &&
      batteryPage.Contains("_batteryRequest.IsVisible = !flag") && batteryPage.Contains("ActionApplicationDetailsSettings"),
      "Battery exemption dialog refresh and application settings");
Console.WriteLine("PASS power prompt activation and application settings");

// Compare the whole sequence, including last-frame forcing and batch boundaries.
var cfg = new DedupConfig(0, 0, 0, 0, 12, true, 3, .97, true, 12, 5, .33, .01);
{
    foreach (var (anime,period) in new[] { (0,2), (1,3), (4,4) })
    foreach (int phase in Enumerable.Range(0,period))
    {
        var samples = Enumerable.Range(0, 48).Select(i =>
            new DedupGrayFrame(Enumerable.Repeat((byte)(20 + 80 * (((i + period - phase) / period) % 2)),256).ToArray(),16,16)).ToArray();
        var session = new DedupEngineSession(cfg with { Level=1, AnimeIndex=anime }, 24);
        var selected = session.FilterBatch(samples,0,true);
        Check(session.GridPhase == phase && selected.SequenceEqual(Enumerable.Range(0,48)
            .Where(i=> i==0 || i==47 || (i % period)==phase)), $"First actual drawing must own its source PTS: {period} / {phase}");
        foreach (var factor in new[]{2,3,4})
        {
            int slots = factor;
            foreach (var gap in selected.Zip(selected.Skip(1), (a,b)=>b-a))
            {
                var pair = new InterpolationSpan(factor);
                for (int j = 1; j <= gap; j++)
                    Check(pair.Append(1d/24, j == gap, session.GridStep, false) == (j == gap), "Cadence boundary");
                Check(!pair.Hold && pair.Slots == gap*factor && pair.Phases == null, "No silent hold instead of 4x4 interpolation");
                slots += pair.Slots;
            }
            Check(slots==48*factor, "Final picture contributes its own factor slots");
        }
    }
    Check(DedupAlgorithms.GrayStep(160,112)==2 && DedupAlgorithms.GrayStep(112,160)==2 &&
          DedupAlgorithms.GrayStep(90,64)==1 && DedupAlgorithms.GrayStep(1920,1080)==16 &&
          DedupAlgorithms.GrayStep(3840,2160)==16, "Small inputs need enough spatial samples while HD remains bounded");
    foreach(int prefix in new[]{24,60})
    {
        var sequence=Enumerable.Range(0,60).Select(i=>i<24?i/2:12+(i-24)/3).ToArray();
        var samples=sequence.Select(i=>new DedupGrayFrame(Enumerable.Repeat((byte)(30+i%2*180),256).ToArray(),16,16)).ToArray();
        var smart=new StreamingDedup(cfg,24,prefix);
        smart.Prime(samples.Take(prefix).ToArray(),prefix==samples.Length,default);
        var kept=Enumerable.Range(0,60).Where(i=>smart.Keep(i,i==59,()=>samples[i])).ToArray();
        Check(Enumerable.Range(0,60).All(i=>i!=0 && sequence[i]==sequence[i-1] || kept.Contains(i)),
              $"Retain every distinct drawing across a 2-to-3 cadence change and A-B-A returns (prefix {prefix})");
        Check(kept.Length<=26 && kept[^1]==59, "Do not pass all frames or lose the final sample on a cadence change");
    }
    foreach (int smart in new[] { 0, 1, 2 })
    {
        var frames = Enumerable.Range(0, 40).Select(i =>
        {
            int k = i <= 23 ? i : (i == 35 || i == 39 ? i : (i < 35 ? 23 : 35));
            return new DedupGrayFrame(Enumerable.Range(0, 256)
                .Select(x => (byte)((k * 37 + x * 3 + (k % 5) * 19) % 256)).ToArray(), 16, 16);
        }).ToArray();
        var contCfg = cfg with { Level = 0, SmartMode = smart };
        var batchCont = new DedupEngineSession(contCfg, 24);
        var batchKept = batchCont.FilterBatch(frames, 0, true);
        Check(batchCont.ExecutionKind == DedupExecutionKind.SsimPerFrame &&
              Enumerable.Range(0, 24).All(i => batchKept.Contains(i)) &&
              batchKept.Contains(35) && batchKept.Contains(39) && batchKept.Count < 30,
              $"Smart mode {smart} keeps continuous prefix and removes only later duplicates");
        var streamCont = new StreamingDedup(contCfg, 24, 24);
        streamCont.Prime(frames.Take(24).ToArray(), false, default);
        var streamKept = Enumerable.Range(0, 40).Where(i => streamCont.Keep(i, i == 39, () => frames[i])).ToArray();
        Check(streamCont.Summary.Contains("连续运动") && streamCont.Summary.Contains("逐帧") &&
              streamKept.SequenceEqual(batchKept),
              $"Smart mode {smart} streams late duplicate monitoring consistently");
    }
    string interpPage = File.ReadAllText(Path.Combine(app, "Views/VideoJobPageBase.cs"));
    string flutterMain = File.ReadAllText(Path.Combine(app, "..", "flutter_ui", "lib", "main.dart"));
    string flutterEngine = File.ReadAllText(Path.Combine(app, "..", "flutter_ui", "lib", "engine.dart"));
    Check(interpPage.Contains("new string[3] { \"保守\", \"均衡\", \"激进\" }") &&
          interpPage.Contains("DedupSmartPills.Select(1)") &&
          interpPage.Contains("DedupSmart = DedupSmartPills.SelectedIndex switch { 0 => 2, 1 => 0, _ => 1 }") &&
          flutterMain.Contains("values: smartValues") &&
          flutterEngine.Contains("const smartOptions = ['保守', '均衡', '激进'];") &&
          flutterEngine.Contains("const smartValues = [2, 0, 1];"),
          "Smart dedup UI keeps balanced in the middle while stored tier values stay unchanged");
    foreach (int factor in new[]{2,3,4})
    {
        var span = new InterpolationSpan(factor);
        int still = 0;
        for (int i = 1; i <= 240; i++)
        {
            if (!span.Append(1d/24, i==240, 1, false)) continue;
            Check(span.Slots <= 4 * factor && span.Hold == (i < 240), "Bound long holds");
            if (span.Hold) still += span.Slots;
        }
        Check(still==239*factor && span.Slots==factor, "Motion only on last interval of a still");
        Check(span.Append(1.25,false,1,true) && span.Hold && span.Slots==factor, "VFR pause preserved");
        Check(span.Append(.04,true,1,false) && !span.Hold && span.Slots==factor, "Resume immediately after pause");
        var rng = new Random(323);
        var clock = new FrameTimebaseState(24*factor,24*factor);
        long startUs = 0;
        for (int j = 0; j < 4000; j++)
        {
            var lengths = Enumerable.Range(0,1+rng.Next(4)).Select(_=>rng.Next(12000, 99000)).ToArray();
            for (int k = 0; k < lengths.Length; k++)
                Check(span.Append(lengths[k]/1e6, k==lengths.Length-1,1,false) == (k==lengths.Length-1),"Window flush");
            Check(!span.Hold && span.Slots==factor*lengths.Length, "Dedup must fill every slot");
            long offset = 0;
            for (int i = 0; i < span.Slots; i++)
            {
                double time = offset + lengths[i/factor]*(i%factor)/(double)factor;
                Check(Math.Abs(clock.PeekNextPtsUs() - startUs - time) <= 1.01,"VFR source sample shifted");
                if (i>0) Check(Math.Abs(span.Phase(i) - time/lengths.Sum()) < 1e-6, "Optical flow time differs from mux PTS");
                clock.Commit(new[]{span.Duration(i)},0);
                if ((i+1)%factor==0) offset+=lengths[i/factor];
            }
            startUs += offset;
            Check(clock.EndUs == startUs,"Accumulated VFR drift");
        }
    }
    var pingPong = Enumerable.Range(0, 8).Select(i =>
        new DedupGrayFrame(Enumerable.Repeat((byte)(20 + (i%2)*90),256).ToArray(),16,16)).ToArray();
    var manual = new DedupEngineSession(cfg with {Level=2,ManualAlgo=1},24);
    Check(manual.FilterBatch(pingPong,0,true).Count==pingPong.Length,"Manual SSIM must preserve A-B-A motion");
    Console.WriteLine("PASS dedup VFR phase and PTS across 12000 spans, bounded holds, resume, A-B-A");
    var pts = Enumerable.Range(0,24).Select(i=>(long)Math.Round(i*1e6/24)+(i>=12 ? 1000000 : 0)).ToArray();
    double elapsed=0;
    for(int i=1;i<pts.Length;i++){
        var dt=FrameTimebase.SourceStep(pts[i-1],pts[i],1d/12,true);
        elapsed += dt;
        Check(FrameTimebase.ToUs(elapsed)==pts[i] && (i!=12 || dt>1), "Original timestamps survive long pauses");
    }
    elapsed += FrameTimebase.TrackTail(2000000,pts[0],pts[^1],1d/12);
    Check(FrameTimebase.ToUs(elapsed)==2000000 && FrameTimebase.SourceStep(50,12,0.02,true)==.02,
          "Respect video track end independently of audio padding");
    foreach (double rate in new[]{6, 9.6, 11.9, 12, 15, 23, 23.9, 24})
    {
        var cursor=new FloatingGridCursor(24/rate,0);
        int n=Enumerable.Range(0,2400).Count(i=>cursor.ShouldKeep(i,i==0,i==2399));
        Check(Math.Abs(n-100*rate)<=1,$"Manual fractional content rate {rate} delivered {n}");
    }
    Check(Service("Agreement").Contains("767832870") && endpoint.Contains("qqGroup = Agreement.OfficialGroup"),"Use the free edition group");
    Console.WriteLine("PASS 24 fps cadence phase, fixed and manual rates, 4x4 fill, VFR pauses, track end and community");
}
var modes = Enumerable.Range(0,3).Select(i => cfg with { SmartMode=i })
    .Concat(Enumerable.Range(0,5).Select(i => cfg with { Level=1, AnimeIndex=i }))
    .Concat(Enumerable.Range(0,4).Select(i => cfg with { Level=2, ManualAlgo=i })).ToArray();
int cases = 0;
foreach (var mode in modes)
foreach (bool align in new[] { false, true })
foreach (int length in new[] { 2, 17, 21, 24, 41, 43, 111 })
foreach (int batch in new[] { 17, 43, 2000 })
foreach (int period in new[] { 1, 2, 3, 1000 })
{
    var config = mode with { PhaseAlign = align };
    var gray = Enumerable.Range(0, length).Select(i => new DedupGrayFrame(
        Enumerable.Range(0, 16*16).Select(x => (byte)((i/period*47+x) % 256)).ToArray(),16,16)).ToArray();
    var engine = new DedupEngineSession(config, 24);
    var gold = new List<int>();
    for (int i = 0; i < length; i += batch)
    {
        int n = Math.Min(batch,length-i);
        gold.AddRange(engine.FilterBatch(n, i, i+n==length, k=>gray[i+k]).Select(k=>i+k));
    }
    var stream = new StreamingDedup(config,24,batch);
    int count = Math.Min(length, stream.ProbeCount);
    if (count != 0) stream.Prime(gray.Take(count).ToArray(), count==length, default);
    var result = Enumerable.Range(0,length).Where(i=>stream.Keep(i, i==length-1, ()=>gray[i])).ToArray();
    Check(gold.SequenceEqual(result) && stream.Seen == length && stream.Kept==gold.Count, $"Mismatch {config} {length} {batch}");
    cases++;
}
Console.WriteLine($"PASS {cases} streaming dedup comparisons");
byte[] plane = new byte[8];
PlaneLayout.Pack(new byte[]{1,0,2,0,3,0,4,0,0,5,0,6,0,7,0,8},9,2,4,2,plane);
Check(plane.SequenceEqual(new byte[]{1,2,3,4,5,6,7,8}), "Padded stride");
try { PlaneLayout.Pack(plane,4,2,4,2,plane); throw new Exception("Invalid stride accepted"); }
catch (InvalidOperationException) { }
var i420 = Enumerable.Range(0,12).Select(i=>(byte)i).ToArray();
byte[] nv12 = new byte[12];
PlaneLayout.ForEncoder(i420,nv12,8,true);
Check(nv12.SequenceEqual(new byte[]{0,1,2,3,4,5,6,7,8,10,9,11}), "NV12 layout");
PlaneLayout.ForEncoder(i420,nv12,8,false);
Check(i420.SequenceEqual(nv12), "I420 passthrough");
Console.WriteLine("PASS exact I420, stride, bounds and NV12");
{
    int[] allFormats = { PlaneLayout.Flexible, 21, 19, 21, 0x7f000789 };
    Check(PlaneLayout.EncoderFormats(allFormats).SequenceEqual(new[] { 21, 19, PlaneLayout.Flexible }) &&
          PlaneLayout.EncoderFormats(new[] { PlaneLayout.Flexible }).Single() == PlaneLayout.Flexible &&
          PlaneLayout.EncoderFormats(new[] { 54, 0x7f000789 }).Length == 0, "Flexible YUV is not a packed NV12 buffer");
    foreach (int fmt in new[] { 19, 21 })
    foreach (int pad in new[] { 0, 2, 16 })
    foreach (int crop in new[] { 0, 2, 4 })
    {
        const int ww = 12, hh = 8, area = ww*hh;
        int stride = ww + pad + crop, rows = hh + pad + crop;
        int uvStart = rows * stride, step = fmt == 21 ? 2 : 1;
        int u = uvStart + crop/2 * (stride/2*step) + crop/2*step;
        int v = u + (fmt == 21 ? 1 : uvStart/4);
        var memory = Enumerable.Repeat((byte)255, uvStart*3/2).ToArray();
        var samples = Enumerable.Range(0, area*3/2).Select(j=>(byte)j).ToArray();
        var packed = new byte[samples.Length];
        PlaneLayout.WritePlane(samples, ww, hh, memory.AsSpan(crop*stride+crop), stride, 1);
        PlaneLayout.WritePlane(samples.AsSpan(area), ww/2, hh/2, memory.AsSpan(u), stride/2*step, step);
        PlaneLayout.WritePlane(samples.AsSpan(area+area/4), ww/2, hh/2, memory.AsSpan(v), stride/2*step, step);
        Check(memory.Count(j=>j!=255)==samples.Length && memory[u]==area && memory[v]==area+area/4,
            "Plane writes respect crop, padding and the other chroma channel");
        PlaneLayout.FromDecoder(memory, fmt, stride, rows, crop, crop, ww, hh, packed);
        Check(samples.SequenceEqual(packed), $"Colour {fmt}: stride {stride}, crop {crop}");
    }
    foreach (var bad in new[] { (19,4,2,1), (21,4,2,1), (54,4,2,0), (PlaneLayout.Flexible,4,2,0), (19,6,2,0), (19,4,6,0) })
    {
        try { PlaneLayout.FromDecoder(i420,bad.Item1,bad.Item2,bad.Item3,bad.Item4,0,4,2,nv12); throw new Exception("Invalid decoder plane accepted"); }
        catch (InvalidOperationException) { }
    }
    try { PlaneLayout.WritePlane(i420,4,2,new byte[14],8,2); throw new Exception("Short input plane accepted"); }
    catch (InvalidOperationException) { }
    Check(Service("MediaFrameIO").Contains("QueuePixels(num4, firstBytes") &&
          Service("MediaFrameIO").Contains("QueuePixels(num, array, -1, tailPlan[t])") &&
          Service("MediaFrameIO").Contains("PlaneLayout.FromDecoder("), "First, normal and tail frames support variable layouts");
    Console.WriteLine("PASS linear I420/NV12 decode, padded and flexible image encode, crop and truncation");
}


foreach (var parallel in new[]{true,false})
foreach (var fault in new[]{"none","decode","transform","encode","cancel"})
{
    using var stop = new CancellationTokenSource();
    int alive=0, bad=0, seen=0, peak=0;
    var threads = new System.Collections.Concurrent.ConcurrentDictionary<int,bool>();
    Lease Make(int i)
    {
        int n=Interlocked.Increment(ref alive);
        lock(threads) peak=Math.Max(peak,n);
        return new Lease(i, () => Interlocked.Decrement(ref alive), () => Interlocked.Increment(ref bad));
    }
    IEnumerable<Lease> Read(CancellationToken token)
    {
        threads[Environment.CurrentManagedThreadId]=true;
        for(int i=0;i<250;i++)
        {
            token.ThrowIfCancellationRequested();
            if (fault=="decode" && i==12) throw new IOException("decode");
            yield return Make(i);
        }
    }
    try
    {
        await Task.Run(() => BoundedFlow.Run<Lease,Lease>(Read, (items, send, ct) =>
        {
            threads[Environment.CurrentManagedThreadId]=true;
            foreach(var frame in items)
            {
                if(fault=="transform" && frame.Number==12) throw new IOException("transform");
                send(Make(frame.Number));
            }
        },(frame,ct) =>
        {
            threads[Environment.CurrentManagedThreadId]=true;
            Check(frame.Number==seen++, "out of order");
            if (fault=="encode" && frame.Number==12) throw new IOException("encode");
            if (fault=="cancel" && frame.Number==12) stop.Cancel();
        },parallel,stop.Token)).WaitAsync(TimeSpan.FromSeconds(10));
        Check(fault=="none" && seen==250,"fault lost");
    }
    catch (IOException e) when(e.Message==fault) { }
    catch (OperationCanceledException) when (fault=="cancel") { }
    Check(alive==0 && bad==0 && peak<=6, $"Buffer leak {fault}: {alive}/{bad}/{peak}");
    Check(threads.Count==(parallel?3:1), "stage topology");
}
Console.WriteLine("PASS bounded three-stage and serial flow, faults, cancellation and exactly-once disposal");

var watch = new CodecDeadline(1000, true, false);
Check(!watch.Expired(40000 - 10000) && watch.Expired(31000), "pause and first frame");
watch.Output(31000);
Check(!watch.Expired(50999) && watch.Expired(51000), "mid-stream stall");
watch.EndInput(32000);
watch.Output(45000);
Check(!watch.Expired(46999) && watch.Expired(47000), "EOS hard limit");
try { CodecDeadline.Check(default, 5000, 5000, "drain"); throw new Exception("drain deadline ignored"); }
catch (TimeoutException) {}
for(int mask = 0; mask < 8; mask++)
{
    try { CodecDeadline.RequireComplete((mask&1)!=0,(mask&2)!=0,(mask&4)!=0); Check(mask==7, "partial published"); }
    catch(InvalidOperationException) when(mask != 7) {}
}
using (var paused = new CancellationTokenSource())
{
    using var input = new MemoryStream(new byte[200000]);
    using var output = new MemoryStream();
    int gates = 0;
    try {
        await BatchLifetime.CopyAsync(input, output, paused.Token, _=>{}, token=>{
            if (++gates==2) paused.Cancel();
            token.ThrowIfCancellationRequested();
        });
        throw new Exception("Paused input continued to EOF");
    } catch(OperationCanceledException) when(paused.IsCancellationRequested) {}
    Check(output.Length>0 && output.Length<input.Length && input.Position==output.Length, "Stop before another read while paused");
    Console.WriteLine("PASS cancellable import and save gate");
}
int released=0;
var lifetime = new BatchLifetime(new Lease(0,()=>released++,()=>throw new Exception("double release")));
using (var cancel = new CancellationTokenSource())
{
    try
    {
        await lifetime.RunAsync(async () => {
            using var src = new MemoryStream(new byte[300000]);
            using var dst = new MemoryStream();
            await BatchLifetime.CopyAsync(src,dst,cancel.Token,n=>cancel.Cancel());
            return 0;
        });
        throw new Exception("copy did not cancel");
    }
    catch(OperationCanceledException) {}
    Check(released == 1, "UI-independent cancellation cleanup");
}
try { await lifetime.RunAsync(()=>Task.FromResult(0)); throw new Exception("duplicate batch"); }
catch (InvalidOperationException) {}
Check(ExitReason.Label(14,"")=="REASON_FREEZER" && ExitReason.Matches(321,100,321,101) &&
    !ExitReason.Matches(321,100,321,99) && !ExitReason.Matches(321,100,322,101), "exit association");
Check(RifePolicy.Plan(1920,1080,1,true).Budget - RifePolicy.Plan(1920,1080,1,false).Budget == (540L<<20)
    && pipeline.Contains("RifeService.PlanForRun(srcW, srcH)") && pipeline.Contains("RifeService.PlanForRun(a.W, a.H)")
    && rife.Contains("RifePolicy.Plan(w, h, QualityWanted, CurrentSpec.HalfResFlow)"), "frozen budget");
Check(Service("GallerySaver").Contains("Delete(uri2") && Service("GallerySaver").Contains("!ct.IsCancellationRequested"),"no cancellation fallback");
Check(JobMetrics.DescribeWait("处理", false, true, 3) == "处理" &&
      JobMetrics.DescribeWait("处理", false, false, 27) == "处理" &&
      JobMetrics.DescribeWait("处理", true, true, 1) == "正在停止…" &&
      JobMetrics.DescribeWait("处理", false, true, 7).Contains("7 秒") &&
      JobMetrics.DescribeWait("处理", true, true, 23).Contains("已请求停止"), "GPU waits and cancellation remain visible");
{
    JobMetrics.Reset("视频超分");
    JobMetrics.Encoded();
    JobMetrics.BeginVideo(59.94, 200, 100);
    Check(JobMetrics.Export(900, 100).Output == "输出 59.94 fps" && JobMetrics.Export(900, 100).Speed == "",
        "Do not report startup spikes or encoder configuration fps");
    for (int n = 0; n < 25; n++) JobMetrics.Encoded();
    JobMetrics.SetTile(2, 9);
    var sample = JobMetrics.Export(4200, 2100);
    Check(sample.Output == "输出 59.94 fps" && sample.Speed == "平均 12.5 帧/秒" && sample.Tile == "分块 2/9",
        "Average output rate excludes pauses and previous clips");
    Check(CompactNotification.WithExport("超分 4/122", sample, false, false) ==
          ("超分 4/122   输出 59.94 fps", "分块 2/9   平均 12.5 帧/秒") &&
          CompactNotification.WithExport("超分 已暂停", sample, true, false).Detail == "分块 2/9" &&
          CompactNotification.WithExport("超分 正在停止", sample, false, true) == ("超分 正在停止", ""),
          "Notification separates frame counts from active tile and distinguishes playback from speed");
    JobMetrics.EndVideo();
    Check(JobMetrics.Export(7000, 0) == new JobMetrics.ExportStats("", "", ""), "No stale rate after cancellation");
    JobMetrics.SetTile(20, 6);
    Check(CompactNotification.WithExport("图片放大 96%", JobMetrics.Export(7100, 0), false, false) ==
          ("图片放大 96%", "分块 6/6"), "Image tile without video FPS");
    JobMetrics.BeginVideo(double.NaN, 8000, 0);
    Check(JobMetrics.Export(9500, 0) == new JobMetrics.ExportStats("", "", ""), "Reject bad rates and stale tile");
    Check(Service("VideoService").Contains("JobMetrics.BeginVideo(fpsTimeline,") &&
          Service("VideoService").Contains("JobMetrics.EndVideo()") &&
          Service("UpscaleService").Contains("JobMetrics.SetTile(num7 + 1, num4)") &&
          Service("UpscaleService").Contains("JobMetrics.SetTile(0, 0)") &&
          foreground.Contains("builder.SetContentText(detail)") &&
          endpoint.Contains("outputRate = metrics.Output"), "Flutter and notification delivery");
    Console.WriteLine("PASS scoped output FPS, pause-adjusted encoding throughput and tile notifications");
}
JobMetrics.Reset("test");
JobMetrics.Infer("CPU", 32, 32, ()=>1);
Check(JobMetrics.Snapshot(true).Contains("inferred=1"), "inference count");
JobMetrics.Reset("测试");
JobMetrics.Infer("RIFE CPU", 2, 2, () => 1);
try { JobMetrics.Infer<int>("超分 Vulkan", 4, 4, () => throw new InvalidOperationException("test")); }
catch (InvalidOperationException) { }
Check(JobMetrics.InferenceSummary().Contains("CPU 1 次，GPU 1 次，异常 1 次") &&
      LogPrivacy.IsSafe(JobMetrics.InferenceSummary()), "Failed calls and successful probes count without private data");
JobMetrics.Reset("测试");
var sampledFrame = JobMetrics.FrameSample("超分", 11, 124, false, 9);
Check(sampledFrame.Contains("第 11 帧") && sampledFrame.Contains("省略 9 条逐帧日志") &&
      LogPrivacy.IsSafe(sampledFrame) && !JobMetrics.FrameSample("超分", 1, 38, true, 0).Contains("省略"),
      "Log sampling reports omitted records rather than dropped frames");
Check(JobMetrics.InferenceSummary().Contains("CPU 0 次，GPU 0 次，异常 0 次"), "No cross-batch timings");
Console.WriteLine("PASS build 53 deadlines, EOS, cancellation, telemetry, exit matching, frozen flow budget");
{
    long hd = 1920L * 1080;
    Check(VideoExportQuality.Default == VideoExportQuality.High && VideoExportQuality.Clamp(-3) == 0 && VideoExportQuality.Clamp(9) == 3,
        "Export quality defaults to high and clamps to four tiers");
    Check(VideoExportQuality.Name(0) == "低" && VideoExportQuality.Name(1) == "中" &&
          VideoExportQuality.Name(2) == "高" && VideoExportQuality.Name(3) == "极高", "Export quality names");
    Check(VideoExportQuality.FromLegacy(true) == 2 && VideoExportQuality.FromLegacy(false) == 1 &&
          !VideoExportQuality.IsHigh(1) && VideoExportQuality.IsHigh(2) && VideoExportQuality.IsHigh(3),
        "Legacy high quality maps to new tiers");
    for (int i=1;i<=3;++i)
        Check(VideoExportQuality.TargetBitrate(768 * 432, 10, i) > VideoExportQuality.TargetBitrate(768 * 432, 10, i - 1),
            "Small clips must also have four distinct bitrate targets");
    double f0 = VideoExportQuality.BitrateFactor(0), f1 = VideoExportQuality.BitrateFactor(1),
        f2 = VideoExportQuality.BitrateFactor(2), f3 = VideoExportQuality.BitrateFactor(3);
    Check(f0 > 0 && f0 < f1 && f1 == 0.07 && f2 == 0.14 && f3 >= f2 * 1.5,
        "Export quality bitrate ramp preserves old high and lifts ultra");
    Check(VideoExportQuality.InterpolationFloor(18000000,2,2) == 21600000 &&
          VideoExportQuality.InterpolationFloor(18000000,4,2) == 28800000 &&
          VideoExportQuality.InterpolationFloor(18000000,4,3) == 36900000 &&
          VideoExportQuality.InterpolationFloor(0,4,3) == 0 &&
          VideoExportQuality.InterpolationFloor(int.MaxValue,4,3) == int.MaxValue &&
          VideoExportQuality.InterpolationFloor(18000000,4,1) == 0, "Source-aware high quality target, no padding at low quality");
    Check(VideoExportQuality.SoftwareQp(0)>VideoExportQuality.SoftwareQp(1) &&
          VideoExportQuality.SoftwareQp(1)>VideoExportQuality.SoftwareQp(2) &&
          VideoExportQuality.SoftwareQp(2)>VideoExportQuality.SoftwareQp(3), "Software quality tiers");
    int b0 = VideoExportQuality.TargetBitrate(hd, 30, 0), b1 = VideoExportQuality.TargetBitrate(hd, 30, 1),
        b2 = VideoExportQuality.TargetBitrate(hd, 30, 2), b3 = VideoExportQuality.TargetBitrate(hd, 30, 3);
    Check(b0 < b1 && b1 < b2 && b2 == 8709120 && b3 >= b2 * 3 / 2,
        "Export quality bitrates at 1080p30");
    Check(VideoExportQuality.TargetBitrate(hd, 30, VideoExportQuality.FromLegacy(false)) == 4354560 &&
          VideoExportQuality.TargetBitrate(hd, 30, VideoExportQuality.FromLegacy(true)) == 8709120,
          "Old standard and high bitrate formulas stay intact");
    Check(VideoExportQuality.Resolve(0, true, false, true) == 0 && VideoExportQuality.Resolve(1, true, false, true) == 1 &&
          VideoExportQuality.Resolve(2, true, true, true) == 2 && VideoExportQuality.Resolve(3, true, true, true) == 3 &&
          VideoExportQuality.Resolve(2, false, false, true) == 1 && VideoExportQuality.Resolve(2, false, true, true) == 2 &&
          VideoExportQuality.Resolve(2, false, false, false) == 2 && VideoExportQuality.Resolve(2, true, false, true) == 1,
        "Export quality resolves new JSON, legacy archives and old callers");
    string model = Service("VideoJobModels");
    Check(model.Contains("public int ExportQuality") && model.Contains("public bool HighQuality") &&
          model.Contains("VideoExportQuality.Resolve(") && model.Contains("videoOptions.ExportQuality = ExportQuality") &&
          model.Contains("导出质量 {VideoExportQuality.Name(ExportQuality)}") &&
          !model.Contains("SourceMix") && !model.Contains("原片混合") && !model.Contains("原片占比") && !model.Contains("\"高质量\" : \"标准\""),
          "VideoJobSpec carries export quality without source mixing");
    string videoSvc = Service("VideoService");
    Check(videoSvc.Contains("public int ExportQuality") && videoSvc.Contains("public bool HighQuality") &&
          videoSvc.Contains("VideoExportQuality.FromLegacy(value)") &&
          videoSvc.Contains("TargetBitrate(outPx, (int)Math.Max(1.0, Math.Round(a)), opt.ExportQuality)") &&
          videoSvc.Contains("FrameEncodeSession.Open(null, output, encKeyFps, opt.ExportQuality, input,") &&
          videoSvc.Contains("VideoExportQuality.Name(o.ExportQuality)") && !videoSvc.Contains("MP4 高质量"),
          "VideoOptions, estimate, encoder call and log share export quality");
    string media = Service("MediaFrameIO");
    Check(media.Contains("public static int TargetBitrate(int w, int h, int fps, bool high)") &&
          media.Contains("public static int TargetBitrate(long px, int fps, bool high)") &&
          media.Contains("public static int TargetBitrate(int w, int h, int fps, int quality)") &&
          media.Contains("public static int TargetBitrate(long px, int fps, int quality)") &&
          media.Contains("VideoExportQuality.FromLegacy(high)") &&
          media.Contains("int exportQuality") && media.Contains("VideoExportQuality.Clamp(exportQuality)") &&
          media.Contains("TargetBitrate(_w, _h, bitrateFps, quality)") &&
          media.Contains("VideoExportQuality.Name(quality)") && media.Contains("BitrateRange") &&
          media.Contains("编码器码率范围调整") && media.Contains("导出质量 {VideoExportQuality.Name(quality)}"),
          "Encoder honors four export quality tiers and encoder bitrate range");
    Console.WriteLine("PASS four export quality tiers, legacy mapping, bitrate ramp, logs and encoder wiring");
}
foreach (string mode in new[] { "success", "timeout", "promotion failed", "gallery error" })
{
    using var stop = new CancellationTokenSource();
    JobHost.Fail = mode == "promotion failed";
    GallerySaver.Fail = mode == "gallery error";
    GallerySaver.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    GallerySaver.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var ui = SynchronizationContext.Current;
    Task<BatchResult> run;
    try
    {
        SynchronizationContext.SetSynchronizationContext(new LostUi());
        run = MediaBatch.Start("test", true, stop, ct =>
            Task.FromResult((new List<string> { "frame" }, 0, 0)));
    }
    finally { SynchronizationContext.SetSynchronizationContext(ui); }
    if (!JobHost.Fail)
    {
        await GallerySaver.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(JobHost.Live == 1, "released before gallery");
        if (mode == "timeout") JobHost.Stop();
        else GallerySaver.Release.SetResult();
    }
    var result = await run.WaitAsync(TimeSpan.FromSeconds(3));
    Check(JobHost.Live == 0 && !AppDebug.Active, "background scope leaked");
    Check(mode switch {
        "success" => result.Done == 1,
        "timeout" => result.Stopped == 1,
        "promotion failed" => !GallerySaver.Entered.Task.IsCompleted && result.Failed == 1,
        _ => result.Failed == 1
    }, mode);
}
Console.WriteLine("PASS actual batch owner with lost UI, cancellation during gallery, failed promotion and failed publish");
{
    var d2 = VideoUpscalePolicy.Plan(1112, 834, 2, 30, 8000L << 20, true, true, (_, _) => true);
    var d3 = VideoUpscalePolicy.Plan(1112, 834, 3, 30, 8000L << 20, true, true, (_, _) => true);
    var d4 = VideoUpscalePolicy.Plan(1112, 834, 4, 30, 8000L << 20, true, true, (_, _) => true);
    var d1 = VideoUpscalePolicy.Plan(1112, 834, 1, 30, 8000L << 20, true, true, (_, _) => true);
    var a2 = d2.WithDecodedSource(1112, 832);
    var a3 = d3.WithDecodedSource(1112, 832);
    var a4 = d4.WithDecodedSource(1112, 832);
    var a1 = d1.WithDecodedSource(1112, 832);
    Check(a2 != null && a2.SourceW == 1112 && a2.SourceH == 832 && a2.W == 2224 && a2.H == 1664 && a2.W <= d2.W && a2.H <= d2.H &&
          a3 != null && a3.SourceW == 1112 && a3.SourceH == 832 && a3.W == 3336 && a3.H == 2496 && a3.W <= d3.W && a3.H <= d3.H &&
          a4 != null && a4.SourceW == 1112 && a4.SourceH == 832 && a4.W == 4448 && a4.H == 3328 && a4.W <= d4.W && a4.H <= d4.H &&
          a1 != null && a1.W == 1112 && a1.H == 832 &&
          d2.WithDecodedSource(640, 480) == null,
          "WithDecodedSource adapts minor decoder crop alignment and rejects large deviations");
    Check(AdrenoTilePolicy.Identify("QTI SM8850", "") == AdrenoClass.High &&
          AdrenoTilePolicy.Identify("Adreno 850", "") == AdrenoClass.High &&
          AdrenoTilePolicy.Identify("QTI SM9150", "") == AdrenoClass.High,
          "AdrenoTilePolicy recognizes next-gen Snapdragon/Adreno high tier");
    string pixfast = File.ReadAllText(Path.Combine("ALHProMobile", "Native", "pixfast", "alh_pixfast.c"));
    Check(pixfast.Contains("load_bgra4_u16") &&
          pixfast.Contains("2026-12-25-neon-v2") &&
          !pixfast.Contains("vld1_u8(p00)") &&
          !pixfast.Contains("vld1_u8(p01)") &&
          !pixfast.Contains("vld1_u8(p10)") &&
          !pixfast.Contains("vld1_u8(p11)"),
          "alh_pixfast.c uses exact 4-byte pixel loads in NEON bilinear resize");
    string mediaIoSrc = Service("MediaFrameIO");
    string audioExportSrc = Service("AudioExport");
    Check(mediaIoSrc.Contains("ex.SelectTrack(srcTrack);\n\t\t\ttry { ex.SeekTo(0, MediaExtractorSeekTo.PreviousSync); }") ||
          mediaIoSrc.Replace("\r\n", "\n").Contains("ex.SelectTrack(srcTrack);\n\t\t\ttry { ex.SeekTo(0, MediaExtractorSeekTo.PreviousSync); }"),
          "WriteAudioSamples seeks audio track to 0 after SelectTrack");
    Check(audioExportSrc.Replace("\r\n", "\n").Contains("source.SelectTrack(sourceTrack);\n            try { source.SeekTo(0, MediaExtractorSeekTo.PreviousSync); }"),
          "AudioExport.Convert seeks audio track to 0 after SelectTrack");
    Check(mediaIoSrc.Contains("音频直通按视频首帧偏移") &&
          Service("VideoService").Contains("planOverride: target") &&
          Service("UpscaleService").Contains("runner.ResidualAdd ? GpuQualify.InspectResidual(reference) : GpuQualify.Inspect(reference)"),
          "Audio origin fallback, decoded source override and residual thread-probe guard wired");
    Console.WriteLine("PASS MT6993 crop alignment, audio track seek/fallback, NEON 4-byte load, residual thread probe and Adreno 850");
}
{
    JobMetrics.Reset("ETA");
    Check(JobMetrics.CurrentDevice == "", "Device resets to empty");
    JobMetrics.Infer("超分 Vulkan", 64, 64, () => 1);
    Check(JobMetrics.CurrentDevice == "GPU", "Vulkan sets device to GPU");
    JobMetrics.Infer("ALH CPU", 64, 64, () => 1);
    Check(JobMetrics.CurrentDevice == "CPU", "CPU sets device to CPU");
    JobMetrics.SetDevice("UNKNOWN");
    Check(JobMetrics.CurrentDevice == "", "Invalid device label normalizes to empty");
    JobMetrics.Reset("ETA");
    Check(JobMetrics.FormatEta(0) == "" &&
          JobMetrics.FormatEta(double.NaN) == "" &&
          JobMetrics.FormatEta(4500) == "预计剩余 <10 秒" &&
          JobMetrics.FormatEta(12_100) == "预计剩余 13 秒" &&
          JobMetrics.FormatEta(120_000) == "预计剩余 2 分" &&
          JobMetrics.FormatEta(135_000) == "预计剩余 2 分 15 秒" &&
          JobMetrics.FormatEta(3_599_800) == "预计剩余 1 小时" &&
          JobMetrics.FormatEta(4_800_000) == "预计剩余 1 小时 20 分" &&
          JobMetrics.FormatEta(100 * 3_600_000.0) == "预计剩余 >99 小时",
          "ETA formatting covers bounds, rounding rollover, and >99h");

    JobMetrics.BeginVideo(30, 1000, 0, totalFrames: 100);
    Check(JobMetrics.EstimateEta(2500, 0) == "", "Video ETA waits for encoded frames");
    JobMetrics.Encoded();
    Check(JobMetrics.EstimateEta(3500, 0) == "", "Single frame waits 4s");
    Check(JobMetrics.EstimateEta(5000, 0) == "预计剩余 6 分 36 秒", "Single frame after 4s estimates remaining time");
    JobMetrics.Encoded();
    Check(JobMetrics.EstimateEta(3500, 500) == "预计剩余 1 分 38 秒", "Video ETA excludes paused duration");
    JobMetrics.EndVideo();
    Check(JobMetrics.EstimateEta(10_000, 0) == "", "Ended video clears ETA");

    JobMetrics.Reset("BatchETA");
    JobMetrics.BeginBatch(4, 1000, 0);
    Check(JobMetrics.EstimateEta(2500, 0) == "", "Batch ETA waits for warmup");
    JobMetrics.SetTile(2, 4);
    Check(JobMetrics.EstimateEta(4000, 0) == "", "Multi-item batch waits for first completed item");
    JobMetrics.StepBatch(1);
    JobMetrics.SetTile(0, 0);
    Check(JobMetrics.EstimateEta(5000, 1000) == "预计剩余 <10 秒", "Batch ETA excludes pause and uses completed items");
    JobMetrics.StepBatch(4);
    Check(JobMetrics.EstimateEta(8000, 1000) == "", "Completed batch clears ETA");

    JobMetrics.Reset("SingleImageETA");
    JobMetrics.BeginBatch(1, 0, 0);
    JobMetrics.SetTile(2, 4);
    Check(JobMetrics.EstimateEta(5000, 0) == "预计剩余 <10 秒", "Single image tile progress produces ETA");
    JobMetrics.EndBatch();
    Check(JobMetrics.EstimateEta(6000, 0) == "", "Ended batch clears ETA");

    using (var stop = new CancellationTokenSource())
    {
        JobHost.Fail = false;
        GallerySaver.Fail = false;
        GallerySaver.Saved = new[] { new GallerySaver.SavedMedia("content://media/external/images/media/42", "image/png", true) };
        GallerySaver.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GallerySaver.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = MediaBatch.Start("outputs", false, stop, ct =>
            Task.FromResult((new List<string> { "img" }, 0, 0)));
        await GallerySaver.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        GallerySaver.Release.SetResult();
        var batchRes = await run.WaitAsync(TimeSpan.FromSeconds(3));
        Check(batchRes.Outputs != null && batchRes.Outputs.Count == 1 &&
              batchRes.Outputs[0].Uri == "content://media/external/images/media/42" &&
              batchRes.Outputs[0].Mime == "image/png",
              "MediaBatch forwards saved outputs");
    }

    Check(endpoint.Contains("eta =") &&
          endpoint.Contains("device =") &&
          endpoint.Contains("outputs =") &&
          endpoint.Contains("JobMetrics.BeginBatch(") &&
          endpoint.Contains("JobMetrics.StepBatch(") &&
          endpoint.Contains("JobMetrics.EndBatch()"),
          "FlutterEndpoint wires ETA, device, batch metrics and outputs");
    string flutterHome = File.ReadAllText(Path.Combine("flutter_ui", "android", "FlutterHome.java"));
    Check(flutterHome.Contains("case \"openOutput\":") &&
          flutterHome.Contains("case \"shareOutput\":") &&
          flutterHome.Contains("ACTION_SEND_MULTIPLE") &&
          flutterHome.Contains("FLAG_GRANT_READ_URI_PERMISSION") &&
          !flutterHome.Contains("Uri.fromFile"),
          "FlutterHome wires safe content URI view/share without Uri.fromFile");
    Console.WriteLine("PASS ETA, device badge, batch progress and safe open/share output contracts");
}
sealed class Lease(int number,Action release,Action duplicate): IDisposable
{
    public int Number {get;} = number;
    private int disposed;
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)==0) release(); else duplicate();
    }
}
