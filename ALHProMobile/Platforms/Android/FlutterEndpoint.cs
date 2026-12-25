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
    private static TaskCompletionSource<bool> approval;
    private static long approvalId;
    private static string question = "", last = "";
    private static IReadOnlyList<GallerySaver.SavedMedia> lastOutputs = Array.Empty<GallerySaver.SavedMedia>();
    private static int page = -1;
    private const string AnnouncementKey = "flutter_release_announcement";
    private const string NotesKey = "flutter_release_notes_seen";
    private const string ExtraKey = "flutter_options_v1";
    private const string PendingKey = "flutter_next_task_v1";
    private static long logStart;
    private static bool Busy => active!=null || JobHost.Busy || VideoJobQueue.IsBusy || VideoJobQueue.PendingCount>0;

    // Model/backend setters reset native sessions. Store changes made while a
    // task is in flight separately, including across Activity/process restarts.
    private static Dictionary<string,int> PendingSettings()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string,int>>(Preferences.Default.Get(PendingKey,"{}")) ?? new(); }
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
            case "visible": JobThrottle.Resumed = p.GetBoolean(); return true;
            case "init":
                lock (Gate)
                {
                ApplyPending();
                return new {
                    version = Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString,
                    announcement = Preferences.Default.Get(AnnouncementKey, ""),
                    showChanges = Preferences.Default.Get(NotesKey,"") != Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString,
                    agreement = AppSettings.NeedsDisclaimer(),
                    qqGroup = Agreement.OfficialGroup,
                    terms = Agreement.Sections.Select(x => new object[]{x.Head,x.Body,x.Important}),
                    alh = NativeProbe.HasAlh, pro = DeviceCapabilities.CanRunAlhPro,
                    prefs = ReadSettings(), extra = Preferences.Default.Get(ExtraKey,"{}"), status = Status(includeHistory: true)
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
                        try { options = JsonNode.Parse(Preferences.Default.Get(ExtraKey,"{}")) as JsonObject ?? new(); }
                        catch (JsonException) { options = new(); }
                        options["muteUpdates"] = choice.GetBoolean();
                        Preferences.Default.Set(ExtraKey, options.ToJsonString());
                    }
                    AppSettings.DisclaimerAccepted = AppSettings.DisclaimerStamp();
                    return true;
                }
            case "status": return Status(includeHistory: p.ValueKind == JsonValueKind.True);
            case "logs": return TaskLogTail.Display(AppDebug.Recent(100));
            case "writeLog":
                var uri = AndroidUri.Parse(p.GetString());
                if (uri?.Scheme != "content") throw new IOException("无效的保存位置");
                using (var stream = Context.ContentResolver.OpenOutputStream(uri,"wt"))
                    AppDebug.ExportLog(stream ?? throw new IOException("无法打开保存位置"));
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
                        && approval.TrySetResult(p.GetProperty("accepted").GetBoolean());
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
                case "reset":
                    AppSettings.ResetToDefaults();
                    if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("muteUpdates",out var mute) && mute.ValueKind == JsonValueKind.True)
                        Preferences.Default.Set(ExtraKey, "{\"muteUpdates\":true}");
                    else
                        Preferences.Default.Remove(ExtraKey);
                    return ReadSettings();
                case "start":
                    int kind = p.GetProperty("page").GetInt32();
                    if(kind is <0 or >2 || p.GetProperty("files").GetArrayLength()==0)
                        throw new ArgumentException("请选择文件");
                    if(!NativeProbe.Ready(out var why)) throw new InvalidOperationException(why);
                    var snapshot = p.Clone();
                    logStart = AppDebug.UiLogSequence;
                    var source = active = new CancellationTokenSource();
                    page = kind;
                    last = "";
                    lastOutputs = Array.Empty<GallerySaver.SavedMedia>();
                    _ = Task.Run(() => RunAsync(kind,snapshot,source));
                    return Status();
                default: throw new NotSupportedException(method);
            }
        }
    }

    private static object ReadSettings()
    {
        var prefs = new Dictionary<string,object> {
            ["theme"]=(int)AppSettings.ThemeMode, ["keep"]=AppSettings.KeepScreenOn, ["logs"]=AppSettings.ShowLogPanel,
            ["backend"]=(int)AppSettings.InferenceBackend, ["gear"]=AppSettings.PerfGear,
            ["photoModel"]=AppSettings.UpscaleModel, ["videoModel"]=AppSettings.VideoModel, ["repair"]=AppSettings.BlurRepairModeValue,
            ["engine"]=InterpolationPolicy.Engine(AppSettings.InterpEngine, NativeProbe.HasAlh), ["tier"]=AppSettings.AlhTier,
            ["rife"]=AppSettings.InterpModel, ["quality"]=AppSettings.RifeQualityIndex
        };
        foreach (var pair in PendingSettings())
            if (DeferredLimit(pair.Key) is int max) prefs[pair.Key]=SettingIndex(pair.Key,pair.Value,max);
        return prefs;
    }

    private static int SettingIndex(string key, int value, int limit) => key switch {
        "engine" => InterpolationPolicy.Engine(value, NativeProbe.HasAlh),
        "videoModel" => VideoUpscalePolicy.Model(value),
        _ => Math.Clamp(value,0,limit)
    };

    private static int? DeferredLimit(string key) => key switch {
        "backend" or "tier" or "quality" => 2,
        "photoModel" => UpscaleService.MaxPhotoModelIndex, "repair" => 5,
        "videoModel" => VideoUpscalePolicy.MaxVideoModel,
        "engine" or "rife" => 1,
        _ => null
    };

    private static void WriteSettings(JsonElement p, bool defer = false)
    {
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
                case "backend": AppSettings.InferenceBackend=(InferenceBackendMode)Value(2); break;
                case "gear":
                    int gear=Math.Max(Value(3),1);
                    AppSettings.PerfGear=gear;
                    JobThrottle.SetGear(gear);
                    break;
                case "photoModel": AppSettings.UpscaleModel=Value(UpscaleService.MaxPhotoModelIndex); break;
                case "videoModel": AppSettings.VideoModel=field.Value.GetInt32(); break;
                case "repair": AppSettings.BlurRepairModeValue=Value(5); break;
                case "engine": AppSettings.InterpEngine=InterpolationPolicy.Engine(field.Value.GetInt32(), NativeProbe.HasAlh); break;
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
                outputRate = metrics.Output ?? "", speed = metrics.Speed ?? "",
                device = active != null ? JobMetrics.CurrentDevice : "",
                eta = active != null && !active.IsCancellationRequested && !JobPause.Paused ? JobMetrics.EstimateEta(System.Environment.TickCount64, JobPause.TotalPausedMs) : "",
                hint = active != null ? JobMetrics.CurrentHint : "",
                pending = active is { IsCancellationRequested:false } && approval?.Task.IsCompleted==false ? TaskLogTail.Display(question) : "",
                approvalId,
                pct = JobHost.Pct, message = TaskLogTail.Display(active==null ? last : JobMetrics.ProgressText(JobHost.Msg, active.IsCancellationRequested)),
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

    private static async Task RunAsync(int kind, JsonElement p, CancellationTokenSource source)
    {
        string title = new[]{"图片放大","视频补帧","视频超分"}[kind];
        string message = "已停止";
        IReadOnlyList<GallerySaver.SavedMedia> savedOutputs = Array.Empty<GallerySaver.SavedMedia>();
        var scratch = new List<string>();
        try
        {
            AppDebug.LogSessionHeader(title);
            AppDebug.Log($"[批次] {title}，共 {p.GetProperty("files").GetArrayLength()} 项");
            var result = await MediaBatch.Start(title,kind!=0,source,async ct =>
            {
                var paths = new List<string>();
                foreach(var input in p.GetProperty("files").EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    long readStart = System.Environment.TickCount64;
                    var uri = AndroidUri.Parse(input.GetString());
                    if(uri?.Scheme!="content") throw new IOException("请重新选择素材");
                    JobHost.Report(0,"正在读取素材 " + (paths.Count+1));
                    string path = Path.Combine(FileSystem.CacheDirectory, "src_"+Guid.NewGuid().ToString("N")+(kind==0?".img":".mp4"));
                    scratch.Add(path);
                    JobPause.Wait(ct);
                    using(var stream = Android.App.Application.Context.ContentResolver.OpenInputStream(uri)
                        ?? throw new IOException("无法打开所选素材，请重新选择"))
                    using(var dest = File.Create(path))
                    {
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
                    paths.Add(path);
                    AppDebug.LogD($"[导入] 第 {paths.Count} 项，{AppDebug.SizeText(new FileInfo(path).Length)}，耗时 {System.Environment.TickCount64 - readStart} ms");
                }
                var spec = JsonSerializer.Deserialize<VideoJobSpec>(p.GetProperty("spec").GetRawText()).Normalize();
                if(kind==0)
                {
                    bool jpeg = p.GetProperty("jpeg").GetBoolean();
                    var files = new List<string>();
                    JobMetrics.BeginBatch(paths.Count, System.Environment.TickCount64, JobPause.TotalPausedMs);
                    try
                    {
                        for(int i=0;i<paths.Count;i++)
                        {
                            ct.ThrowIfCancellationRequested();
                            JobPause.Wait(ct);
                            int index=i;
                            var sink = new ProgressSink((pct,msg)=>JobHost.Report(Math.Min(98,(index*100+pct)/paths.Count),$"{index+1}/{paths.Count}  {msg}"));
                            string output=Path.Combine(FileSystem.CacheDirectory,"upx_"+Guid.NewGuid().ToString("N")+(jpeg?".jpg":".png"));
                            scratch.Add(output);
                            try
                            {
                                JobMetrics.Frame(i + 1);
                                long imageStart = System.Environment.TickCount64;
                                var size = await UpscaleService.UpscaleAsync(paths[i],output,spec.UpscaleScale,spec.Denoise,spec.Clarity,
                                    spec.Sharpen,spec.Unsharp,spec.Dehaze,spec.Detail,spec.Deblur,jpeg,sink,ct,
                                    modelIndex:Math.Clamp(p.GetProperty("photoModel").GetInt32(), 0, UpscaleService.MaxPhotoModelIndex),
                                    blurRepairMode:BlurPreScalePolicy.FromPreference(p.GetProperty("repair").GetInt32()));
                                files.Add(output);
                                AppDebug.Log($"[图片] 第 {i + 1} 项，{size.w}×{size.h}，{(jpeg ? "JPEG" : "PNG")}，{AppDebug.SizeText(new FileInfo(output).Length)}，耗时 {System.Environment.TickCount64 - imageStart} ms");
                            }
                            catch(Exception ex) when(ex is not System.OperationCanceledException)
                            {
                                AppDebug.LogException("图片放大",ex);
                                if(paths.Count==1) throw;
                            }
                            finally
                            {
                                JobMetrics.StepBatch(i + 1);
                            }
                        }
                    }
                    finally
                    {
                        JobMetrics.EndBatch();
                    }
                    return (files,paths.Count-files.Count,0);
                }
                var jobs = new List<VideoJobSpec>();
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
                        var size = MediaFrameIO.ProbeSize(path);
                        var meta = await VideoService.ProbeMediaAsync(path);
                        int jobFps = meta.fps>0 ? Math.Max(1,(int)Math.Round(meta.fps)):30;
                        job.UpscalePlan = VideoService.PrepareUpscale(size.w,size.h,job.UpscaleScale,job.UpscaleModel, jobFps);
                        if(job.UpscalePlan.NeedsApproval) notes.Add($"第 {jobs.Count+1} 项  "+job.UpscalePlan.Adjustment);
                        if(VideoUpscalePolicy.HeavyJobWarning(job.UpscalePlan, meta.dur, jobFps, job.UpscaleModel) is string heavy)
                            notes.Add($"第 {jobs.Count+1} 项  "+heavy);
                    }
                    if(job.Validate() is {Length:>0} error) throw new InvalidOperationException(error);
                    jobs.Add(job);
                }
                JobPause.Wait(ct);
                if(notes.Count>0)
                {
                    var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    lock(Gate)
                    {
                        ct.ThrowIfCancellationRequested();
                        approvalId++;
                        approval=answer;
                        question=string.Join("\n",notes);
                    }
                    try
                    {
                        if(!await answer.Task.WaitAsync(TimeSpan.FromMinutes(3),ct)) { source.Cancel(); ct.ThrowIfCancellationRequested(); }
                    }
                    catch(TimeoutException)
                    {
                        throw new TimeoutException("超分尺寸确认已超时，请重新开始处理。");
                    }
                    finally { lock(Gate) { approval=null; question=""; } }
                }
                var results=await VideoJobQueue.EnqueueBatchAsync(jobs, queued=>scratch.AddRange(queued.Select(j=>j.OutputPath)),ct);
                var outputs=results.Where(x=>x.State==VideoJobState.Completed).Select(x=>x.OutputPath).ToList();
                if(outputs.Count==0 && !ct.IsCancellationRequested && results.FirstOrDefault(x=>x.State==VideoJobState.Failed) is VideoJob failed)
                    throw new InvalidOperationException(failed.Error);
                return (outputs,results.Count(x=>x.State==VideoJobState.Failed),results.Count(x=>x.State==VideoJobState.Canceled));
            });
            message = result.Message;
            savedOutputs = result.Outputs ?? Array.Empty<GallerySaver.SavedMedia>();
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