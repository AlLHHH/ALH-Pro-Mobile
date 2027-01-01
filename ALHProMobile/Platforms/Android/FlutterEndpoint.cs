#if FLUTTER_UI
using ALHProMobile.Services;
using Android.Content;
using Android.Database;
using Android.OS;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Maui.Storage;
using AndroidUri = Android.Net.Uri;

namespace ALHProMobile;

// Private, in-process channel. Requests arrive on FlutterHome's worker thread.
[ContentProvider(new[] { "com.alhhh.alhpro.engine" }, Exported = false)]
public sealed class FlutterEndpoint : ContentProvider
{
    public override bool OnCreate() => true;
    public override string GetType(AndroidUri uri) => null;
    public override AndroidUri Insert(AndroidUri uri, ContentValues values) => throw new NotSupportedException();
    public override int Update(AndroidUri uri, ContentValues values,string selection,string[] args) => throw new NotSupportedException();
    public override int Delete(AndroidUri uri,string selection,string[] args) => throw new NotSupportedException();
    public override ICursor Query(AndroidUri uri,string[] projection,string selection,string[] args,string sortOrder) => throw new NotSupportedException();

    private static readonly object Gate = new();
    private static CancellationTokenSource active;
    private enum SizeChoice { Cancel, Requested, Compatible }
    private static TaskCompletionSource<SizeChoice> approval;
    private static bool hasCompatibleSize;
    private static long approvalId;
    private static string question = "", last = "";
    private static IReadOnlyList<GallerySaver.SavedMedia> lastOutputs = Array.Empty<GallerySaver.SavedMedia>();
    private static int page = -1;
    private static readonly SupportReminder Support = new();
    private const string SupportCount = "support_success_batches";
    private const string SupportAfter = "support_next_allowed";
    private const string AnnouncementKey = "flutter_release_announcement";
    private const string NotesKey = "flutter_release_notes_seen";
    private const string ExtraKey = "flutter_options_v1";
    private const string PendingKey = "flutter_next_task_v1";
    private static long logStart;
    private static bool Busy => active!=null || JobHost.Busy || VideoJobQueue.HasWork || VideoService.HasActiveRun ||
        UpscaleService.AnyInFlight || RifeService.AnyInFlight;

    // Model/backend setters reset native sessions. Store changes made while a
    // task is in flight separately, including across Activity/process restarts.
    private static Dictionary<string,int> PendingSettings()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string,int>>(AppSettings.ReadPreference(PendingKey,"{}"));
            // Pending work only contains model/backend indices. Never replay
            // unrelated keys (e.g. stale boolean settings) during startup.
            return saved?.Where(pair => DeferredLimit(pair.Key).HasValue)
                .ToDictionary(pair => pair.Key, pair => pair.Value) ?? new();
        }
        catch (JsonException) { Preferences.Default.Remove(PendingKey); return new(); }
    }

    private static void ApplyPending()
    {
        if (Busy || !Preferences.Default.ContainsKey(PendingKey)) return;
        var pending = PendingSettings();
        // RIFE quality depends on the selected model, irrespective of edit order.
        if (pending.Remove("rife", out int model)) AppSettings.InterpModel = Math.Clamp(model,0,1);
        WriteSettings(JsonSerializer.SerializeToElement(pending));
        Preferences.Default.Remove(PendingKey);
    }

    public override Bundle Call(string method, string arg, Bundle extras)
    {
        var response = new Bundle();
        try
        {
            using var doc = JsonDocument.Parse(arg ?? "{}");
            response.PutString("result",JsonSerializer.Serialize(Handle(method, doc.RootElement)));
            if (method == "init") Android.Util.Log.Info("ALHStartup", "preferences");
        }
        catch(Exception e)
        {
            AppDebug.LogException("界面 " + method, e);
            response.PutString("error",e.Message);
        }
        return response;
    }

    private object Handle(string method, JsonElement p)
    {
        switch(method)
        {
            case "visible":
                JobThrottle.Resumed = p.GetBoolean();
                if (JobThrottle.Resumed) JobHost.NotifyControlChange();
                return true;
            case "init":
                // Resolve the previous exit before reading SafeGraphics, outside Gate.
                FlutterHostApp.AwaitDiagnostics();
                lock (Gate)
                {
                ApplyPending();
                // A vendor driver aborts the whole process even on a worker thread.
                // Only processing requests may start driver discovery.
                return new {
                    version = Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString,
                    announcement = AppSettings.ReadPreference(AnnouncementKey, ""),
                    showChanges = AppSettings.ReadPreference(NotesKey,"") != Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString,
                    agreement = AppSettings.NeedsDisclaimer(),
                    safeGraphics = AppDebug.SafeGraphics,
                    qqGroup = Agreement.OfficialGroup,
                    terms = Agreement.Sections.Select(x => new object[]{x.Head,x.Body,x.Important}),
                    alh = NativeProbe.AlhInstalled, pro = DeviceCapabilities.CanRunAlhPro,
                    hardware = new { cpuCores = DeviceCapabilities.Tier.CpuCores, gpuTested = false, npuTested = false },
                    prefs = ReadSettings(), extra = AppSettings.ReadPreference(ExtraKey,"{}"), status = Status(includeHistory: true)
                };
                }
            case "cacheAnnouncement":
                string announcement = p.GetRawText();
                if (announcement.Length > 64000) return false;
                Preferences.Default.Set(AnnouncementKey, announcement);
                return true;
            case "changesSeen":
                Preferences.Default.Set(NotesKey, Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString);
                return true;
            case "accept":
                lock (Gate)
                {
                    // Store the network choice before enabling any startup request, including after a restart.
                    if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("muteUpdates", out var choice))
                    {
                        JsonObject options;
                        try { options = JsonNode.Parse(AppSettings.ReadPreference(ExtraKey,"{}")) as JsonObject ?? new(); }
                        catch (JsonException) { options = new(); }
                        options["muteUpdates"] = choice.GetBoolean();
                        Preferences.Default.Set(ExtraKey, options.ToJsonString());
                    }
                    AppSettings.DisclaimerAccepted = AppSettings.DisclaimerStamp();
                    return true;
                }
            case "hardware": return ReadHardwareInfo();
            case "status": return Status(includeHistory: p.ValueKind == JsonValueKind.True);
            case "claimSupport":
                lock (Gate)
                {
                    var now = DateTimeOffset.UtcNow;
                    if (active != null || !Support.Claim(p.GetInt64(), now.ToUnixTimeSeconds(),
                        Preferences.Default.Get(SupportAfter, 0L), () => Random.Shared.Next(2) == 0))
                        return false;
                    Preferences.Default.Set(SupportAfter, SupportReminder.NextAllowed(now, false));
                    return true;
                }
            case "snoozeSupport":
                lock (Gate)
                {
                    long until = SupportReminder.NextAllowed(DateTimeOffset.UtcNow, p.GetBoolean());
                    if (until > Preferences.Default.Get(SupportAfter, 0L))
                        Preferences.Default.Set(SupportAfter, until);
                    return true;
                }
            case "renderStats":
            {
                // Keep the diagnostic local and numeric. Flutter build/raster durations
                // do not include the final presentation of the Android surface.
                int Metric(string key) => Math.Max(0, p.GetProperty(key).GetInt32());
                int frames = Metric("frames"), minHz = Metric("minHz"), maxHz = Metric("maxHz");
                string hz = minHz == maxHz ? $"{maxHz}" : $"{minHz}–{maxHz}";
                AppDebug.LogD($"[界面渲染] Flutter {frames} 帧 · 屏幕 {hz} Hz · 构建或光栅化超过一帧预算 {Metric("over")} 次，≥50 ms {Metric("slow")} 次 · 峰值 构建 {Metric("buildUs") / 1000d:0.0} ms，光栅化 {Metric("rasterUs") / 1000d:0.0} ms，等待调度 {Metric("vsyncUs") / 1000d:0.0} ms");
                return true;
            }
            case "logs": return TaskLogTail.Display(AppDebug.Recent(100));
            case "writeLog":
                var uri = AndroidUri.Parse(p.GetString());
                if (uri?.Scheme != "content") throw new IOException("无效的保存位置");
                try
                {
                    using var stream = Context.ContentResolver.OpenOutputStream(uri,"wt");
                    AppDebug.ExportLog(stream ?? throw new IOException("无法打开保存位置"));
                }
                catch (Java.Lang.SecurityException)
                {
                    throw new IOException("日志保存位置访问权限已失效，请重新选择");
                }
                return true;
            case "cache": return AppDebug.SizeText(Cleanup.UsedBytes());
            case "cancel":
                lock(Gate)
                {
                    if(active!=null)
                    {
                        _ = active.CancelAsync();
                        JobHost.NotifyControlChange(stopping:true);
                    }
                }
                return true;
            case "answer":
                lock(Gate)
                {
                    // A stopped or timed-out request may still have a dialog in
                    // an Activity that has just returned to the foreground.
                    return approval!=null && active is { IsCancellationRequested:false }
                        && p.GetProperty("id").GetInt64()==approvalId
                        && approval.TrySetResult(!p.GetProperty("accepted").GetBoolean() ? SizeChoice.Cancel :
                            hasCompatibleSize && p.TryGetProperty("compatible", out var choice) && choice.ValueKind == JsonValueKind.True
                                ? SizeChoice.Compatible : SizeChoice.Requested);
                }
            case "pause":
                lock(Gate)
                {
                    if(active!=null && !active.IsCancellationRequested && approval==null)
                    {
                        bool paused = p.GetBoolean();
                        if (page != 0)
                        {
                            if (paused) VideoJobQueue.Pause();
                            else VideoJobQueue.Resume();
                        }
                        // Reading the input and saving to the gallery happen outside the queue.
                        JobPause.Set(paused);
                    }
                }
                return Status();
        }
        lock(Gate)
        {
            if(AppSettings.NeedsDisclaimer()) throw new InvalidOperationException("请先阅读使用协议");
            ApplyPending();
            if (method=="settings") { WriteSettings(p, Busy); return true; }
            if(Busy) throw new InvalidOperationException("请先结束当前任务");
            switch(method)
            {
                case "clean": return Cleanup.CleanCache(TimeSpan.Zero);
                case "reprobeBackend":
                {
                    int cleared = UpscaleService.ClearBackendCaches() + RifeService.ClearBackendCache();
                    NativeProbe.ResetNpuProbe();
                    NcnnCpu.ResetVulkanDeviceCount();
                    return new {
                        cleared,
                        hardware = ReadHardwareInfo()
                    };
                }
                case "reset":
                    AppSettings.ResetToDefaults();
                    if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("muteUpdates",out var mute) && mute.ValueKind == JsonValueKind.True)
                        Preferences.Default.Set(ExtraKey, "{\"muteUpdates\":true}");
                    else
                        Preferences.Default.Remove(ExtraKey);
                    return ReadSettings();
                case "start":
                    if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("page", out var pageArg) ||
                        pageArg.ValueKind != JsonValueKind.Number || !pageArg.TryGetInt32(out int kind) || kind is <0 or >3 ||
                        !p.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength()==0)
                        throw new ArgumentException("请选择文件");
                    foreach (var item in files.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String ||
                            !System.Uri.TryCreate(item.GetString(), UriKind.Absolute, out var input) ||
                            input.Scheme != "content" || string.IsNullOrEmpty(input.Authority))
                            throw new ArgumentException("请重新选择素材");
                    }
                    if (!p.TryGetProperty("spec", out var specArg) || specArg.ValueKind != JsonValueKind.Object)
                        throw new ArgumentException("缺少任务参数");
                    var spec = specArg.Deserialize<VideoJobSpec>()?.Normalize() ?? throw new ArgumentException("任务参数无效");
                    if (kind == 0)
                    {
                        _ = p.GetProperty("jpeg").GetBoolean();
                        _ = p.GetProperty("photoModel").GetInt32();
                        _ = p.GetProperty("repair").GetInt32();
                    }
                    var snapshot = p.Clone();
                    logStart = AppDebug.UiLogSequence;
                    var source = active = new CancellationTokenSource();
                    page = kind;
                    Support.Clear();
                    last = "";
                    lastOutputs = Array.Empty<GallerySaver.SavedMedia>();
                    try
                    {
                        var state = Status();
                        _ = Task.Run(() => RunAsync(kind,snapshot,spec,source));
                        return state;
                    }
                    catch
                    {
                        active = null;
                        source.Dispose();
                        throw;
                    }
                default: throw new NotSupportedException(method);
            }
        }
    }

    // Settings is read-only. Even DeviceCapabilities.NcnnThreads would load
    // ncnn to query CPU topology, racing the Vulkan loader on some phones.
    private static object ReadHardwareInfo()
    {
        var gpu = NcnnCpu.VulkanSnapshot();
        int vk = gpu.Count;
        var snap = NativeProbe.TryGetNpuSnapshot();
        bool npuLate = snap.Pending && NativeProbe.NpuProbeOverdue;
        bool npuReady = snap.Ready && snap.Kind != NpuRuntimeKind.None;
        return new {
            soc = DeviceCapabilities.SocLabel(),
            cpuCores = DeviceCapabilities.Tier.CpuCores,
            cpu = DeviceCapabilities.CoresText(DeviceCapabilities.Tier),
            gpuTested = gpu.Started,
            gpuReady = vk < 0 ? (bool?)null : vk > 0,
            gpu = vk < 0 ? (!gpu.Started ? "处理时按需检测 Vulkan" : gpu.TimedOut ? "Vulkan 检测超时" :
                gpu.Pending ? "Vulkan 检测中" : "Vulkan 检测失败") : vk > 0 ? "Vulkan 可用" : "Vulkan 不可用",
            gpuPending = gpu.Pending,
            gpuTimedOut = gpu.TimedOut,
            npuTimedOut = npuLate,
            npuPending = snap.Pending && !npuLate,
            npuTested = snap.Ready,
            npu = snap.Detail,
            npuReady = snap.Ready ? (bool?)npuReady : null,
            npuLabel = npuReady ? NpuPolicy.RuntimeLabel(snap.Kind) : snap.Ready || snap.Pending ? "" : "超分时按需检测 NPU"
        };
    }

    private static object ReadSettings()
    {
        var prefs = new Dictionary<string,object> {
            ["theme"]=(int)AppSettings.ThemeMode, ["keep"]=AppSettings.KeepScreenOn, ["logs"]=AppSettings.ShowLogPanel,
            ["backend"]=(int)AppSettings.InferenceBackend, ["gear"]=AppSettings.PerfGear,
            ["photoModel"]=AppSettings.UpscaleModel, ["videoModel"]=AppSettings.VideoModel, ["repair"]=AppSettings.BlurRepairModeValue,
            ["engine"]=InterpolationPolicy.Engine(AppSettings.InterpEngine, NativeProbe.AlhInstalled), ["tier"]=AppSettings.AlhTier,
            ["rife"]=AppSettings.InterpModel, ["quality"]=AppSettings.RifeQualityIndex
        };
        foreach (var pair in PendingSettings())
            if (DeferredLimit(pair.Key) is int max) prefs[pair.Key]=SettingIndex(pair.Key,pair.Value,max);
        return prefs;
    }

    private static int SettingIndex(string key, int value, int limit) => key switch {
        "engine" => InterpolationPolicy.Engine(value, NativeProbe.AlhInstalled),
        "videoModel" => VideoUpscalePolicy.Model(value),
        _ => Math.Clamp(value,0,limit)
    };

    private static int? DeferredLimit(string key) => key switch {
        "backend" => 3,
        "tier" or "quality" => 2,
        "photoModel" => UpscaleService.MaxPhotoModelIndex, "repair" => 5,
        "videoModel" => VideoUpscalePolicy.MaxVideoModel,
        "engine" or "rife" => 1,
        _ => null
    };

    private static void WriteSettings(JsonElement p, bool defer = false)
    {
        // Validate the entire write before setters can reset any model session.
        if (p.ValueKind != JsonValueKind.Object) throw new ArgumentException("设置参数无效");
        foreach (var field in p.EnumerateObject())
        {
            if (field.Name is "keep" or "logs") _ = field.Value.GetBoolean();
            else if (field.Name is "theme" or "gear" || DeferredLimit(field.Name) != null)
                _ = field.Value.GetInt32();
            else if (field.Name == "extra" && field.Value.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("选项参数无效");
        }
        Dictionary<string,int> pending = null;
        foreach(var field in p.EnumerateObject())
        {
            if (defer && DeferredLimit(field.Name) is int limit)
            {
                pending ??= PendingSettings();
                pending[field.Name]=SettingIndex(field.Name,field.Value.GetInt32(),limit);
                continue;
            }
            int Value(int limit) => Math.Clamp(field.Value.GetInt32(),0,limit);
            switch(field.Name)
            {
                case "theme": AppSettings.ThemeMode=(AppThemeMode)Value(2); break;
                case "keep": AppSettings.KeepScreenOn=field.Value.GetBoolean(); break;
                case "logs": AppSettings.ShowLogPanel=field.Value.GetBoolean(); break;
                case "backend": AppSettings.InferenceBackend=(InferenceBackendMode)Value(3); break;
                case "gear":
                    int gear=Math.Max(Value(3),1);
                    AppSettings.PerfGear=gear;
                    JobThrottle.SetGear(gear);
                    break;
                case "photoModel": AppSettings.UpscaleModel=Value(UpscaleService.MaxPhotoModelIndex); break;
                case "videoModel": AppSettings.VideoModel=field.Value.GetInt32(); break;
                case "repair": AppSettings.BlurRepairModeValue=Value(5); break;
                case "engine": AppSettings.InterpEngine=InterpolationPolicy.Engine(field.Value.GetInt32(), NativeProbe.AlhInstalled); break;
                case "tier": AppSettings.AlhTier=Value(2); break;
                case "rife": AppSettings.InterpModel=Value(1); break;
                case "quality": AppSettings.RifeQualityIndex=Value(2); break;
                case "extra": Preferences.Default.Set(ExtraKey,field.Value.GetRawText()); break;
            }
        }
        if (pending!=null) Preferences.Default.Set(PendingKey,JsonSerializer.Serialize(pending));
    }

    private static object Status(bool includeHistory = false)
    {
        lock(Gate)
        {
			var metrics = active == null ? default : JobHost.CurrentExport;
            return new {
                busy = active!=null, page, paused = JobPause.Paused,
                supportId = active == null && !includeHistory ? Support.Pending : 0,
                outputRate = metrics.Output ?? "", speed = metrics.Speed ?? "",
                device = active != null ? JobMetrics.CurrentDevice : "",
                eta = active != null && !active.IsCancellationRequested && !JobPause.Paused ? JobMetrics.EstimateEta(System.Environment.TickCount64, JobPause.TotalPausedMs) : "",
                hint = active != null ? JobMetrics.CurrentHint : "",
                pending = active is { IsCancellationRequested:false } && approval?.Task.IsCompleted==false ? TaskLogTail.Display(question) : "",
                approvalId, hasCompatibleSize,
                pct = JobHost.Pct, message = TaskLogTail.Display(active==null ? last : JobMetrics.ProgressText(JobHost.LiveMessage, active.IsCancellationRequested, JobPause.Paused)),
                outputs = active == null && lastOutputs.Count > 0 ? lastOutputs.Select(o => new { uri = o.Uri, mime = o.Mime }).ToArray() : Array.Empty<object>(),
                history = AppSettings.ShowLogPanel && (includeHistory || active == null) ? AppDebug.RecentTasks() : null,
                log = active != null && page >= 0 && AppSettings.ShowLogPanel ? TaskLogTail.Display(AppDebug.Recent(5, logStart)) : ""
            };
        }
    }

    private sealed class ProgressSink(Action<int,string> update) : IProgress<(int pct,string msg)>
    {
        public void Report((int pct,string msg) value) => update(value.pct,value.msg);
    }

    private static async Task RunAsync(int kind, JsonElement p, VideoJobSpec spec, CancellationTokenSource source)
    {
        string title = new[]{"图片放大","视频补帧","视频超分","运动模糊"}[kind];
        string message = "已停止";
        IReadOnlyList<GallerySaver.SavedMedia> savedOutputs = Array.Empty<GallerySaver.SavedMedia>();
        var scratch = new List<string>();
        try
        {
            AppDebug.LogSessionHeader(title);
            AppDebug.Log($"[批次] {title}，共 {p.GetProperty("files").GetArrayLength()} 项");
            var result = await MediaBatch.Start(title,kind!=0,source,async (publisher,ct) =>
            {
                // The command queue must remain available to cancel and report progress
                // while Android loads native libraries. Blur and ALH don't need ncnn.
                ct.ThrowIfCancellationRequested();
                if (kind is 0 or 2 || (kind == 1 && spec.InterpEngine != InterpolationPolicy.Alh))
                    NativeProbe.RequireNcnn();
                ct.ThrowIfCancellationRequested();
                if (kind == 0 && p.GetProperty("files").GetArrayLength() > 1 &&
                    AppSettings.InferenceBackend == InferenceBackendMode.Auto &&
                    !UpscaleNpuWatch.IsCrashBlocked())
                {
                    NcnnCpu.WarmupVulkan();
                    NativeProbe.WarmupNpuProbeAsync();
                }
                async Task<bool> ConfirmDimensions(List<string> notes, bool offerCompatibility = false)
                {
                    JobPause.Wait(ct);
                    if(notes.Count>0)
                    {
                        var answer = new TaskCompletionSource<SizeChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
                        lock(Gate)
                        {
                            ct.ThrowIfCancellationRequested();
                            approvalId++;
                            hasCompatibleSize = offerCompatibility;
                            approval=answer;
                            question=string.Join("\n",notes);
                        }
                        try
                        {
                            var selected = await answer.Task.WaitAsync(TimeSpan.FromMinutes(3), ct);
                            if (selected == SizeChoice.Cancel) { source.Cancel(); ct.ThrowIfCancellationRequested(); }
                            return selected == SizeChoice.Compatible;
                        }
                        catch(TimeoutException)
                        {
                            throw new TimeoutException("超分尺寸确认已超时，请重新开始处理。");
                        }
                        finally { lock(Gate) { approval=null; question=""; hasCompatibleSize=false; } }
                    }
                    return false;
                }

                var paths = new List<string>();
                foreach(var input in p.GetProperty("files").EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    long readStart = System.Environment.TickCount64;
                    using var uri = AndroidUri.Parse(input.GetString());
                    if(uri?.Scheme!="content") throw new IOException("请重新选择素材");
                    JobHost.Report(0,"正在读取素材 " + (paths.Count+1));
                    string path = Path.Combine(FileSystem.CacheDirectory, "src_"+Guid.NewGuid().ToString("N")+(kind==0?".img":".mp4"));
                    scratch.Add(path);
                    JobPause.Wait(ct);
                    try
                    {
                        using var stream = Android.App.Application.Context.ContentResolver.OpenInputStream(uri)
                            ?? throw new IOException("无法打开所选素材，请重新选择");
                        using var dest = File.Create(path);
                        long bytes = 0, lastReport = System.Environment.TickCount64;
                        await BatchLifetime.CopyAsync(stream, dest, ct, count =>
                        {
                            bytes += count;
                            long now = System.Environment.TickCount64;
                            if (now - lastReport < 500) return;
                            lastReport = now;
                            JobHost.Report(0, $"正在读取素材 {paths.Count + 1}  {AppDebug.SizeText(bytes)}");
                        }, JobPause.Wait).ConfigureAwait(false);
                        if (bytes == 0) throw new IOException("所选素材为空，请重新选择");
                    }
                    catch (Java.Lang.SecurityException)
                    {
                        ct.ThrowIfCancellationRequested();
                        throw new IOException("所选素材访问权限已失效，请重新选择");
                    }
                    paths.Add(path);
                    AppDebug.LogD($"[导入] 第 {paths.Count} 项，{AppDebug.SizeText(new FileInfo(path).Length)}，耗时 {System.Environment.TickCount64 - readStart} ms");
                }
                if(kind==0)
                {
                    JobThrottle.ResetSamples();
                    bool jpeg = p.GetProperty("jpeg").GetBoolean();
                    // Capture once for the whole batch, including parallel GPU/NPU workers.
                    int jpegQuality = jpeg ? PhotoJpegQuality.FromJob(p) : PhotoJpegQuality.Default;
                    string photoFormat = jpeg ? $"JPG 质量 {jpegQuality}" : "PNG";
                    int photoModel = Math.Clamp(p.GetProperty("photoModel").GetInt32(), 0, UpscaleService.MaxPhotoModelIndex);
                    var repairMode = BlurPreScalePolicy.FromPreference(p.GetProperty("repair").GetInt32());
                    JobMetrics.BeginBatch(paths.Count, System.Environment.TickCount64, JobPause.TotalPausedMs);
                    try
                    {
                        // 双引擎是可选加速。只读取预热结果，单图与手动 CPU 不应等待驱动探测。
                        var npu = NativeProbe.TryGetNpuSnapshot();
                        bool allowDual = HybridAcceleratorPolicy.AllowPhotoDualEngine(
                            paths.Count,
                            (int)AppSettings.InferenceBackend,
                            npu.Ready && npu.Kind != NpuRuntimeKind.None,
                            NcnnCpu.CachedVulkanDeviceCount > 0,
                            AppSettings.PerfGear,
                            JobThrottle.CurrentThermalHeadroom(),
                            MemoryGuard.AvailableBytes(refresh: true),
                            MemoryGuard.TrimRequested,
                            UpscaleService.ModelList[photoModel].LargeWorkspace);
                        // Fix one budget before confirmation. Serialize large jobs rather than
                        // silently reducing a photo to make room for a second accelerator.
                        double scale = UpscaleService.ClampModelScale(spec.UpscaleScale, photoModel);
                        long photoBudget = UpscaleService.PhotoBudget();
                        long parallelBudget = allowDual ? UpscaleService.PhotoBudget(true) : 0;
                        var photoNotes = new List<string>();
                        long[] pixels = new long[paths.Count];
                        for (int i = 0; i < paths.Count; ++i)
                        {
                            JobPause.Wait(ct);
                            try
                            {
                                var (w, h) = FrameTools.PhotoDimensions(paths[i]);
                                var size = PhotoSizePolicy.Plan(w, h, scale, photoBudget);
                                pixels[i] = size.InputPixels;
                                if (4L * size.W * size.H > parallelBudget) allowDual = false;
                                if (size.Limited)
                                    photoNotes.Add($"第 {i+1} 张  原图 {w}×{h}，受内存或画布限制，将输出 {size.W}×{size.H}");
                            }
                            catch (IOException) when (paths.Count > 1)
                            {
                                // Keep the usual per-item error reporting in the serial loop.
                                allowDual = false;
                            }
                        }
                        await ConfirmDimensions(photoNotes);
                        // Protect both prewarmed runners through all gaps between images.
                        using var batchRun = allowDual ? new VideoService.InferenceRun() : null;
                        UpscaleService.UpscaleRunner? npuRunner = null;
                        UpscaleService.UpscaleRunner? gpuRunner = null;
                        if (allowDual)
                        {
                            npuRunner = await UpscaleService.PrewarmPrimaryPhotoRunnerAsync(spec.UpscaleScale, photoModel, ct);
                            if (npuRunner.UseNpu)
                            {
                                if (PhotoBatchPlan.WorthColdProbe(pixels.Sum(), npuRunner.ProbeMsPerMPix, npuRunner.AuxReferenceMs))
                                {
                                    gpuRunner = await UpscaleService.TryGetAuxGpuRunnerAsync(spec.UpscaleScale, photoModel, ct, npuMsPerMPix: npuRunner.ProbeMsPerMPix);
                                    if (gpuRunner != null) npuRunner.AuxReferenceMs = 0;
                                }
                                else AppDebug.LogD("[异构并行] 当前工作量不足以抵消辅助 GPU 测速成本，跳过探测");
                            }
                        }

                        if (npuRunner is { UseNpu: true } && gpuRunner is { UseGpu: true })
                        {
                            AppDebug.Log($"[异构并行] {paths.Count} 张图片按像素量、设备测速和运行耗时动态分配，温控或内存紧张时暂停辅助 GPU");
                            string[] outputPaths = new string[paths.Count];
                            for (int i = 0; i < paths.Count; i++)
                            {
                                outputPaths[i] = Path.Combine(FileSystem.CacheDirectory, "upx_" + Guid.NewGuid().ToString("N") + (jpeg ? ".jpg" : ".png"));
                                scratch.Add(outputPaths[i]);
                            }
                            var progress = new MediaBatch.PhotoProgress(paths.Count);
                            var plan = new PhotoBatchPlan(pixels, npuRunner.ProbeMsPerMPix, gpuRunner.ProbeMsPerMPix);
                            var recovery = new SecondaryRecovery();
                            int gpuCount = 0;
                            long ActiveTime() => System.Environment.TickCount64 - JobPause.TotalPausedMs;
                            bool CanUseGpu()
                            {
                                JobPause.Wait(ct);
                                if (!gpuRunner.UseGpu || !npuRunner.UseNpu || UpscaleService.HasNpuFailure) return false;
                                var head = JobThrottle.CurrentThermalHeadroom();
                                var free = MemoryGuard.AvailableBytes(refresh: false);
                                bool trim = MemoryGuard.TrimRequested;
                                int gear = JobThrottle.ActiveGear;
                                bool stop = HybridAcceleratorPolicy.ShouldSuspendSecondary(head, free, trim, gear);
                                bool healthy = HybridAcceleratorPolicy.AllowPhotoDualEngine(paths.Count,
                                    (int)AppSettings.InferenceBackend, true, true, gear, head, free, trim,
                                    UpscaleService.ModelList[photoModel].LargeWorkspace);
                                return recovery.Allow(stop, healthy, ActiveTime());
                            }
                            async Task<bool> ProcessPhoto(int idx, bool isSecondary)
                            {
                                JobPause.Wait(ct);
                                var workerRunner = isSecondary ? gpuRunner : npuRunner;
                                if (isSecondary) gpuCount++;
                                using var temporary = new MediaBatch.TemporaryOutput(outputPaths[idx]);
                                var sink = new ProgressSink((pct, msg) => progress.Compute(idx, pct, msg));
                                try
                                {
                                    if (!isSecondary) JobMetrics.Frame(idx + 1);
                                    long imageStart = ActiveTime();
                                    var size = await UpscaleService.UpscaleAsync(paths[idx], outputPaths[idx], spec.UpscaleScale,
                                        spec.Denoise, spec.Clarity, spec.Sharpen, spec.Unsharp, spec.Dehaze, spec.Detail, spec.Deblur,
                                        jpeg, sink, ct, modelIndex: photoModel, maxComposeBytes: photoBudget, blurRepairMode: repairMode, runnerOverride: workerRunner, jpegQuality: jpegQuality);
                                    AppDebug.Log($"[图片] 第 {idx + 1} 项({(isSecondary ? "GPU" : "NPU")})，{size.w}×{size.h}，{photoFormat}，{AppDebug.SizeText(new FileInfo(outputPaths[idx]).Length)}，耗时 {ActiveTime() - imageStart} ms");
                                    progress.Saving(idx);
                                    await publisher.PublishAsync(outputPaths[idx], ct, idx, paths.Count, progressPct: null).ConfigureAwait(false);
                                    progress.Finish(idx, saved: true);
                                    return isSecondary ? workerRunner.UseGpu : workerRunner.UseNpu;
                                }
                                catch (Exception ex) when (ex is not System.OperationCanceledException)
                                {
                                    AppDebug.LogException("图片放大", ex);
                                    ct.ThrowIfCancellationRequested();
                                    publisher.RecordFailure(ex.Message);
                                    progress.Finish(idx, saved: false);
                                    return false;
                                }
                            }
                            await plan.RunAsync(ProcessPhoto, CanUseGpu, ActiveTime, ct);
                            AppDebug.LogD($"[异构并行] 主通道分配 {paths.Count - gpuCount} 张，辅助 GPU 分配 {gpuCount} 张");
                        }
                        else
                        {
                            for(int i=0;i<paths.Count;i++)
                            {
                                ct.ThrowIfCancellationRequested();
                                JobPause.Wait(ct);
                                int index=i;
                                var sink = new ProgressSink((pct,msg) =>
                                {
                                    if (pct < 100) JobHost.Report(Math.Min(98,(index*100+pct)/paths.Count),$"{index+1}/{paths.Count}  {msg}");
                                });
                                string output=Path.Combine(FileSystem.CacheDirectory,"upx_"+Guid.NewGuid().ToString("N")+(jpeg?".jpg":".png"));
                                scratch.Add(output);
                                using var temporary = new MediaBatch.TemporaryOutput(output);
                                try
                                {
                                    JobMetrics.Frame(i + 1);
                                    long imageStart = System.Environment.TickCount64;
                                    var size = await UpscaleService.UpscaleAsync(paths[i],output,spec.UpscaleScale,spec.Denoise,spec.Clarity,
                                        spec.Sharpen,spec.Unsharp,spec.Dehaze,spec.Detail,spec.Deblur,jpeg,sink,ct,
                                        modelIndex:photoModel, maxComposeBytes:photoBudget,
                                        blurRepairMode:repairMode, jpegQuality:jpegQuality);
                                    AppDebug.Log($"[图片] 第 {i + 1} 项，{size.w}×{size.h}，{photoFormat}，{AppDebug.SizeText(new FileInfo(output).Length)}，耗时 {System.Environment.TickCount64 - imageStart} ms");
                                    int pct = i + 1 >= paths.Count ? 99 : Math.Min(98, (i + 1) * 100 / paths.Count);
                                    await publisher.PublishAsync(output, ct, i, paths.Count, pct).ConfigureAwait(false);
                                }
                                catch(Exception ex) when(ex is not System.OperationCanceledException)
                                {
                                    AppDebug.LogException("图片放大",ex);
                                    ct.ThrowIfCancellationRequested();
                                    publisher.RecordFailure(ex.Message);
                                }
                                finally
                                {
                                    JobMetrics.StepBatch(i + 1);
                                }
                            }
                        }
                    }
                    finally
                    {
                        JobMetrics.EndBatch();
                    }
                    return (paths.Count - publisher.SavedCount, 0);
                }
                var jobs = new List<VideoJobSpec>();
                var alternatives = new Dictionary<int,VideoUpscalePlan>();
                var notes = new List<string>();
                foreach(var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    JobPause.Wait(ct);
                    var job = spec.Clone();
                    job.Kind = (VideoJobKind)kind;
                    job.InputPath = path;
                    job.OutputPath = "";
                    if(kind==2)
                    {
                        job.UpscaleScale = Math.Min(job.UpscaleScale, VideoUpscalePolicy.MaxScale(job.UpscaleModel));
                        JobHost.Report(0, $"正在读取视频信息 {jobs.Count + 1}/{paths.Count}");
                        var meta = await VideoService.ProbeSourceAsync(path,
                            job.VideoBitrateKbps <= 0, ct);
                        job.SourceInfo = meta;
                        int jobFps = Math.Max(1, (int)Math.Round(meta.Fps));
                        job.UpscalePlan = VideoService.PrepareUpscale(meta.Width,meta.Height,job.UpscaleScale,job.UpscaleModel, jobFps, job.VideoCodec);
                        if(job.UpscalePlan.NeedsApproval) notes.Add($"第 {jobs.Count+1} 项  "+job.UpscalePlan.Adjustment);
                        if (job.UpscalePlan.SoftwareHevc && job.VideoCodec == 0)
                        {
                            var model = UpscaleService.VideoModel(job.UpscaleModel);
                            var playable = MediaFrameIO.PlaybackCodecCheck(jobFps);
                            var alternative = VideoUpscalePolicy.PlaybackAlternative(job.UpscalePlan,
                                MemoryGuard.AvailableBytes(), System.Environment.Is64BitProcess,
                                model.X2Param.Length > 0, model.LargeWorkspace, (w,h) => playable(w,h,null));
                            string info = $"第 {jobs.Count+1} 项  {job.UpscalePlan.W}×{job.UpscalePlan.H} 需用 H.265 软件编码，保留原帧率，本机可能无法流畅播放。";
                            if (job.VideoBitrateKbps > 0 || job.VideoBitrateMode != 0) info += "软件编码按画质等级输出，手动码率设置不生效。";
                            if (alternative != null)
                            {
                                alternatives.Add(jobs.Count, alternative);
                                info += $"\n本机兼容  {alternative.W}×{alternative.H}，保留原帧率。";
                            }
                            notes.Add(info);
                        }
                        if(VideoUpscalePolicy.HeavyJobWarning(job.UpscalePlan, meta.Duration, jobFps, job.UpscaleModel) is string heavy)
                            notes.Add($"第 {jobs.Count+1} 项  "+heavy);
                    }
                    if(job.Validate() is {Length:>0} error) throw new InvalidOperationException(error);
                    jobs.Add(job);
                }
                if (await ConfirmDimensions(notes, alternatives.Count != 0))
                {
                    foreach (var (index, plan) in alternatives)
                    {
                        jobs[index].UpscalePlan = plan;
                        AppDebug.Log($"[尺寸确认] 第 {index+1} 项选择本机兼容 {plan.W}×{plan.H}，保留原时间轴");
                    }
                }
                var results = await VideoJobQueue.EnqueueBatchAsync(
                    jobs,
                    queued => scratch.AddRange(queued.Select(j => j.OutputPath)),
                    ct,
                    async (job, index, total, saveCt) =>
                    {
                        int pct = index + 1 >= total ? 99 : Math.Min(98, (index + 1) * 100 / total);
                        using var temporary = new MediaBatch.TemporaryOutput(job.OutputPath);
                        await publisher.PublishAsync(job.OutputPath, saveCt, index, total, pct).ConfigureAwait(false);
                    });
                foreach (var failed in results.Where(x => x.State == VideoJobState.Failed))
                    publisher.RecordFailure(failed.Error);
                return (publisher.FailedCount, results.Count(x => x.State == VideoJobState.Canceled));
            }, requested: p.GetProperty("files").GetArrayLength());
            message = result.Message;
            savedOutputs = result.Outputs ?? Array.Empty<GallerySaver.SavedMedia>();
            // Count once after publication, even when the UI is in the background.
            // Preference errors must not turn a successful export into a failure.
            lock (Gate)
            {
                try
                {
                    if (!source.IsCancellationRequested)
                    {
                        int count = Preferences.Default.Get(SupportCount, 0);
                        int next = Support.Complete(result, p.GetProperty("files").GetArrayLength(), count);
                        if (next != count) Preferences.Default.Set(SupportCount, next);
                    }
                }
                catch (Exception error)
                {
                    Support.Clear();
                    AppDebug.LogException("记录赞助提醒", error);
                }
            }
        }
        catch(Exception ex)
        {
            AppDebug.LogException(title,ex);
            message=title+"失败  "+ex.Message;
        }
        finally
        {
            foreach(var path in scratch) try { File.Delete(path); } catch { }
            AppDebug.LogD(TaskLogTail.End);
            lock(Gate)
            {
                JobPause.Reset();
                last=message;
                lastOutputs=savedOutputs;
                active=null;
                try { ApplyPending(); }
                catch (Exception error) { AppDebug.LogException("应用下次任务设置",error); }
            }
            source.Dispose();
        }
    }
}
#endif
