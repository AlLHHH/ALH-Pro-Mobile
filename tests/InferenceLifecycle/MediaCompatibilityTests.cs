using ALHProMobile.Services;
using System.Text.Json;

internal static class MediaCompatibilityTests
{
    internal static void Run(Action<bool,string> check)
    {
        PictureReadbackTests.Run(check);
        for (int q = 1; q <= 100; q++)
        {
            var args = JsonSerializer.SerializeToElement(new { jpegQuality = q });
            check(PhotoJpegQuality.FromJob(args) == q && PhotoJpegQuality.Resolve(q) == q,
                $"Keep JPEG setting {q} through parsing and encoding");
        }
        foreach (object bad in new object[] { -100, 0, 101, int.MaxValue, 1e40, "99", 1.5, false, null, new { } })
        {
            var args = JsonSerializer.SerializeToElement(new { jpegQuality = bad });
            check(PhotoJpegQuality.FromJob(args) == 92, "Invalid JPEG option falls back to the old value");
        }
        check(PhotoJpegQuality.FromJob(JsonSerializer.SerializeToElement(new { jpeg = true })) == 92 &&
              PhotoJpegQuality.FromJob(default) == 92, "Legacy JPEG request fallback");
        Console.WriteLine("PASS JPEG quality 1-100, invalid options and legacy requests");
        const double fps = 240.027;
        const int frames = 701 * 4;
        var receipts = new EncoderContinuity();
        var missingMiddle = new EncoderContinuity();
        var time = new FrameTimebaseState(fps, 60);
        time.NoteAlreadyQueuedFirst(0);
        time.BeginAfterFirstAlreadyQueued(null);
        for (int i = 0; i < frames; i++)
        {
            if (i > 0) time.Commit(null, i);
            long pts = time.LastQueuedPtsUs;
            check(pts == EncoderContinuity.ProbePts(i, fps), "Use the real timebase, not the 60 fps codec key");
            receipts.Queue(pts);
            missingMiddle.Queue(pts);
            if (i < frames-1) receipts.Receive(pts);
            if (i != 41) missingMiddle.Receive(pts);
        }
        long final = time.LastQueuedPtsUs;
        check(receipts.MissingOnlyFinal(frames, 2803, final) &&
              !receipts.MissingOnlyFinal(frames, 2802, final) &&
              !receipts.MissingOnlyFinal(frames, 2803, final-1) &&
              !missingMiddle.MissingOnlyFinal(frames, 2803, final),
              "2803/2804 is recoverable only with proof of the missing final PTS");
        receipts.Receive(final);
        check(receipts.Complete(frames) && !receipts.MissingOnlyFinal(frames, 2803, final),
              "A repaired tail is counted once");
        var reordered = new EncoderContinuity();
        long[] vfr = {0, 10, 99, 110, 8400, 33000, 60000, 62000};
        foreach (long pts in vfr) reordered.Queue(pts);
        foreach (long pts in vfr.Reverse()) reordered.Receive(pts);
        check(reordered.Complete(EncoderContinuity.ProbeFrames), "Accept B-frame delivery order and VFR");
        reordered.Receive(0);
        check(!reordered.Complete(vfr.Length), "Reject duplicate output timestamps");
        var bogus = new EncoderContinuity();
        bogus.Queue(0);
        bogus.Queue(0);
        bogus.Receive(0);
        check(!bogus.MissingOnlyFinal(2,1,0), "Repeated input PTS cannot be repaired");
        var stalled = new EncoderContinuity();
        for (int i=0; i<140; i++) stalled.Queue(i);
        for (int i=0; i<139; i++) stalled.Receive(i);
        check(!stalled.MissingOnlyFinal(140,139,139), "Overflow disables inference about the missing sample");
        byte[][] avc = { new byte[] {1,2}, new byte[] {3,4} };
        check(EncoderContinuity.Compatible(avc, avc.Select(a=>a.ToArray()).ToArray()) &&
              !EncoderContinuity.Compatible(avc, new[] {avc[0], new byte[]{3,5}}) &&
              !EncoderContinuity.Compatible(avc, null) &&
              !EncoderContinuity.Compatible(avc, new[]{avc[0]}) &&
              !EncoderContinuity.Compatible(new[]{Array.Empty<byte>()},new[]{Array.Empty<byte>()}),
              "Never mix incompatible or missing codec headers");

        foreach (int width in new[]{1,2,3,7,12,1919})
        foreach (int height in new[]{1,2,3,16,29})
        {
            int stride = width*4+3, dw = width+(width&1), dh = height+(height&1);
            var source = Enumerable.Range(0,(height-1)*stride + width*4).Select(i=>(byte)i).ToArray();
            var padded = new byte[dw*dh*4];
            PlaneLayout.PadBgra(source,stride,width,height,padded);
            for (int y=0; y<dh; y++)
            for (int x=0; x<dw; x++)
                check(padded.AsSpan((y*dw+x)*4,4).SequenceEqual(
                    source.AsSpan(Math.Min(height-1,y)*stride + 4*Math.Min(width-1,x),4)),
                    "Right/bottom padding must extend the last pixel, never expose the row stride");
        }
        const long mib = 1L<<20;
        check(!EncoderContinuity.AllowGeometry(5120,2880,false) &&
              !EncoderContinuity.AllowGeometry(5120,2880,null) &&
              EncoderContinuity.AllowGeometry(5120,2880,true) &&
              EncoderContinuity.AllowGeometry(720,1280,null) &&
              !EncoderContinuity.AllowGeometry(721,1280,true),
              "Negative or missing 5K geometry must not enter a byte-buffer encoder");
        foreach (var (w,h) in new[]{ (2560,1440), (1440,2560) })
        {
            var plan = VideoUpscalePolicy.Plan(w,h,2,120,3200*mib,true,true,(_,_)=>false,(_,_)=>false,true);
            check(plan.SoftwareHevc && !plan.NeedsApproval && plan.W==2*w && plan.H==2*h &&
                  plan.EncoderFps == 120 && plan.RequiredBytes >= VideoUpscalePolicy.HevcReserve(plan.Pixels),
                  "MT6897 unsupported 5K AVC uses real 5K HEVC at 120 fps");
            var playback = VideoUpscalePolicy.PlaybackAlternative(plan,3200*mib,true,true,false,
                (x,y)=>Math.Max(x,y)<=3840);
            check(playback is { LocalPlayback: true, SoftwareHevc: false, EncoderFps: 120 } &&
                  Math.Max(playback.W,playback.H)==3840 && Math.Min(playback.W,playback.H)==2160 &&
                  !plan.LocalPlayback && plan.SoftwareHevc &&
                  VideoUpscalePolicy.PlaybackAlternative(plan,3200*mib,true,true,false,(_,_)=>false)==null,
                  "Compatibility is an explicit, separate hardware choice with original frame timing");
            var limited = VideoUpscalePolicy.Plan(w,h,2,120,3200*mib,true,true,
                (x,y)=>Math.Max(x,y)<=4096,(_,_)=>false,false);
            check(limited.NeedsApproval && limited.EncoderLimited && Math.Max(limited.W,limited.H)<=4096,
                  "No hidden downgrade when software is absent");
        }
        var large = VideoUpscalePolicy.Plan(5120,2880,1.5,60,4096*mib,true,true,(_,_)=>false,(_,_)=>false,true);
        check(large.SoftwareHevc && large.W==7680 && large.H==4320, "5K source to 8K");
        var odd = VideoUpscalePolicy.Plan(4097,2161,1,30,4096*mib,true,true,(_,_)=>true);
        check(odd.W==4098 && odd.H==2162, "Odd source dimensions round up without cropping");
        var fallback = VideoUpscalePolicy.Plan(1080,1080,2,240,2048*mib,true,true,(_,_)=>false,(_,_)=>true,true);
        check(fallback.SoftwareHevc && fallback.EncoderFps==240, "Prefer 240 fps software over a lowered rate key");

        long budget = PhotoSizePolicy.Budget(3072*mib,true);
        foreach (var (w,h) in new[]{ (2111,63), (4097,2161), (1,8500), (113,16001), (4000,3000), (1920,1080) })
        {
            var plan = PhotoSizePolicy.Plan(w,h,2,budget);
            check(!plan.Limited && plan.W==w*2 && plan.H==h*2 && plan.InputPixels == (long)w*h,
                  "Unrestricted odd dimensions and long strips retain the original input");
            foreach (var mode in Enum.GetValues<BlurRepairMode>())
            {
                var repair = BlurPreScalePolicy.Plan(w,h,2,mode,8,(plan.W,plan.H));
                check(repair.OutputWidth==plan.W && repair.OutputHeight==plan.H, "Photo and blur canvases agree");
            }
        }
        check(PhotoSizePolicy.Budget(1200*mib,true,true) < PhotoSizePolicy.Budget(1200*mib,true) &&
              PhotoSizePolicy.Budget(4096*mib,false) <= 80*mib &&
              PhotoSizePolicy.SampleSize(60000,20000,12000) == 8 &&
              PhotoSizePolicy.SampleSize(4000,3000,4000) == 1, "Bound Android sampling and parallel memory");
        var random = new Random(1227);
        for (int i=0; i<5000; i++)
        {
            int w = random.Next(1,70000), h = random.Next(1,70000);
            double scale = random.Next(2,9)/2.0;
            long bytes = PhotoSizePolicy.Budget(random.Next(0,3500)*mib, i%2==0, i%3==0);
            var a = PhotoSizePolicy.Plan(w,h,scale,bytes);
            var b = PhotoSizePolicy.Plan(h,w,scale,bytes);
            check(a.W>=1 && a.H>=1 && a.W<=PhotoSizePolicy.MaxSide && a.H<=PhotoSizePolicy.MaxSide &&
                  a.InputPixels*4<=bytes && 4L*a.W*a.H<=bytes && a.W==b.H && a.H==b.W &&
                  a.InputW<=w && a.InputH<=h && a.DecodeSide<=PhotoSizePolicy.MaxSide &&
                  a.Limited==(a.W!=Math.Round(w*scale) || a.H!=Math.Round(h*scale)),
                  $"Canvas and transpose bounds {w}x{h}");
        }
        check(JobMetrics.ShouldRenewLock(1984934,215385,false,300000) &&
              !JobMetrics.ShouldRenewLock(1984934,215385,true,300000) &&
              !JobMetrics.ShouldRenewLock(1984934,215385,false,299999) &&
              !JobMetrics.ShouldRenewLock(15000,15001,false,400000) &&
              !JobMetrics.ShouldRenewLock(50000,49999,false,400000),
              "Only a real, unpaused sleep gap is eligible for a rate-limited renewal");
        check(JobMetrics.NotificationInterval(false,false,90)==4000 &&
              JobMetrics.NotificationInterval(true,false,50)==1000 &&
              JobMetrics.NotificationInterval(false,true,50)==1000 &&
              JobMetrics.NotificationInterval(false,false,99)==1000, "Background notification cadence");
        JobMetrics.Reset("NPU");
        JobMetrics.Infer("超分 NPU", 256, 256, ()=>1);
        check(JobMetrics.InferenceSummary().Contains("CPU 0 次，GPU 0 次，NPU 1 次，异常 0 次"),
              "Count NPU in job statistics");
        JobMetrics.Reset("test");
        Console.WriteLine("PASS encoder continuity, 5K/8K geometry, photo canvas matrix and sleep recovery");
    }

    internal static void CheckBindings(Action<bool,string> check, Func<string,string> service, string foreground, string endpoint)
    {
        string codec = service("MediaFrameIO"), gpu = service("UpscaleService");
        var photoCalls = System.Text.RegularExpressions.Regex.Matches(endpoint, @"UpscaleService\.UpscaleAsync\([^;]+;");
        check(photoCalls.Count == 2 && photoCalls.All(call =>
                  System.Text.RegularExpressions.Regex.IsMatch(call.Value, @"jpegQuality:\s*jpegQuality\)")) &&
              endpoint.Contains("PhotoJpegQuality.FromJob(p)") &&
              gpu.Contains("jpeg ? PhotoJpegQuality.Resolve(jpegQuality) : 100"),
              "Sequential and parallel image exports must pass the captured JPEG setting to the encoder");
        int readback = codec.IndexOf("CheckPictures(_output, _firstReference", StringComparison.Ordinal);
        check(codec.Contains("TestStream(_encoderScratch, ct)") &&
              codec.Contains("repairPts.HasValue ? null : new ProbeMovie()") &&
              codec.Contains("CheckPictures(movie.Path, pattern!") &&
              readback > 0 && readback < codec.IndexOf("_ok = true;", StringComparison.Ordinal) && codec.Contains("_receipts.MissingOnlyFinal") &&
              codec.Contains("!EncoderContinuity.Compatible") && codec.Contains("_writtenVideoSamples != OutputFrames") &&
              codec.Contains("encoders.Any(c => c.Mime == mime)"), "Stream proof, size rejection and count guard");
        check(gpu.Contains("QuarantineGpu(runner)") && gpu.Contains("if (betweenTiles && _gpuGateDead)") &&
              gpu.Contains("if (Blocked())") && service("NcnnNet").Contains("if (_gpuFaulted)") &&
              service("UpscaleGpuWatch").Contains("Consume(FailureKey(model))"), "Faulted nets stay out of the tile cache");
        check(foreground.Contains("owner != _desiredSession") && service("JobHost").Contains("ResumeWakeLock(owner, renew)") &&
              foreground.IndexOf("wakeLock.Acquire();", StringComparison.Ordinal) <
              foreground.IndexOf("ReleaseLock(existing);", StringComparison.Ordinal), "Owner-bound replacement lock");
        check(codec.Contains("dec.Mime == enc.Mime") && codec.Contains("!localPlayback && i == softAt") &&
              endpoint.Contains("jobs[index].UpscalePlan = plan") &&
              service("VideoService").Contains("localPlayback: target?.LocalPlayback == true"),
              "Local playback uses a hardware pair and never silently switches back to software");
        check(endpoint.Contains("await ConfirmDimensions(photoNotes)") && endpoint.Contains("maxComposeBytes: photoBudget") &&
              service("FrameTools").Contains("InSampleSize = sample"), "Photo confirmation and sampled decode are wired");
    }
}
