using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ALHProMobile.Services;

internal static class Program
{
    private const double FrameDur = 1.0 / 30.0;

    private static string _root = "";
    private static int _pass;
    private static int _fail;
    private static readonly List<string> _failures = new();

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: ALH.DedupServiceTests <repo-root>");
            return 2;
        }
        _root = Path.GetFullPath(args[0]);
        if (!Directory.Exists(Path.Combine(_root, "ALHProMobile", "Services")))
        {
            Console.Error.WriteLine("repo root does not contain ALHProMobile/Services: " + _root);
            return 2;
        }
        Console.WriteLine("root = " + _root);

        // 1. 原生 ABI / ALH_F_DEDUP_OFF 契约保持不变
        Run("abi.configStructMatchesHeaderLayout", TestAbiStructAndConstants);
        Run("abi.v2ConfigAlwaysRequestsDedupOff", TestV2Config);
        Run("abi.nativeImportsAndBundledSoExports", TestNativeImportsAndLibs);
        Run("abi.headerContractCrossCheck", TestHeaderContract);
        Run("alh.beginRunToleratesMissingNative", TestBeginRunMissingNative);
        Run("alh.retryTemporaryExposureFailure", TestTemporaryExposureFailure);
        Run("alh.disableV2WarnsOnce", TestDisableV2WarnsOnce);
        Run("source.alhFlowServiceWiring", TestAlhFlowWiring);

        // 2. ContentFpsConfidence + IsCommonContentFps + DedupTier 1:1 黄金用例
        Run("desktop.contentFpsConfidenceGolden", TestContentFpsConfidenceGolden);
        Run("desktop.isCommonContentFpsWith60AndDivisors", TestIsCommonContentFps);
        Run("desktop.dedupTierScalingAndMonotonicity", TestDedupTierScaling);

        // 3. 智能检测：命中拍数 / 静止 / 连续运动 / 保守0删帧 / 均衡>=10% / 激进>=5%
        Run("smart.cadenceHitUsesFloatingGridNoColorVeto", TestSmartCadenceHit);
        Run("smart.staticPassthroughAndLateDuplicates", TestSmartEarlyExit);
        Run("smart.staticIntroResumesAfterMovement", TestStaticIntro);
        Run("smart.onTwosTurnsIntoFours", TestLongerHolds);
        Run("ssim.edgeBlocksAndLocalMotion", TestEdgeMotion);
        Run("mpdecimate.partialBlocks", TestPartialBlocks);
        Run("dedup.invalidReference", TestInvalidReference);
        Run("smart.conservativeMissDropsZeroFrames", TestSmartConservativeMissDropsZero);
        Run("smart.balancedAndAggressiveFallbackFloorGating", TestSmartFallbackFloorGating);

        // 4. 统一浮点网格采样引擎（动漫 5 档 + 小数手动帧率 + 跨批 100% 一致 + 档位告警）
        Run("grid.animeFiveTiersDistinctIncludingHalfOnTwos16", TestAnimeFiveTiersDistinct);
        Run("grid.floatingStepMultiBatchMatchesWholeClip", TestFloatingGridMultiBatchEquivalence);
        Run("grid.manualContentFpsDecimalAndSadWarning", TestManualContentFpsDecimalAndWarning);
        Run("grid.phaseAlignThreeGates", TestEstimateGridPhaseThreeGates);

        // 5. 手动-帧差+SSIM：回摆保留与相邻重复 / 4x4 微动防线开关 / 静止段合并 / 跨批一致
        Run("ssim.keepLoopMotionAndDropAdjacentDuplicates", TestSsimLoopReturn);
        Run("ssim.protectSmallMotionToggleDiff", TestSsimProtectSmallMotionToggle);
        Run("ssim.staticSegmentMergeAndCrossBatch", TestSsimStaticSegmentMergeAndCrossBatch);

        // 6. 手动-重复帧检测（mpdecimate 8x8 块）
        Run("mpdecimate.hiLoFracAndCrossBatchRef", TestMpDecimateBehavior);

        // 7. 手动-画面变化阈值（scene MAFD + <20% 定格告警）
        Run("scene.thresholdAndFreezeWarning", TestSceneThresholdAndFreezeWarning);

        // 8. 生产源码接线与 UI 对齐断言
        Run("source.videoServiceAndFlutterControls", TestVideoServiceAndUiWiring);

        Console.WriteLine();
        Console.WriteLine($"SUMMARY: {_pass}/{_pass + _fail} passed, {_fail} failed");
        if (_fail > 0)
        {
            foreach (var f in _failures) Console.WriteLine("  " + f);
            return 1;
        }
        return 0;
    }

    private static void Run(string name, Action body)
    {
        try
        {
            body();
            _pass++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _fail++;
            string line = name + " -> " + ex.Message;
            _failures.Add(line);
            Console.WriteLine("[FAIL] " + line);
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    private static void Eq<T>(T actual, T expected, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            throw new Exception($"{what}: got {actual}, want {expected}");
    }

    private static void Near(double actual, double expected, double eps, string what)
    {
        if (Math.Abs(actual - expected) > eps)
            throw new Exception($"{what}: got {actual:0.######}, want {expected:0.######} (±{eps})");
    }

    private static void AssertSeq(IReadOnlyList<int> actual, int[] expected, string what)
    {
        if (actual.Count != expected.Length || actual.Where((v, i) => v != expected[i]).Any())
            throw new Exception($"{what}: got [{string.Join(",", actual)}], want [{string.Join(",", expected)}]");
    }

    private static string Flat(string s) => Regex.Replace(s, @"\s+", "");

    private static string Src(params string[] rel) => File.ReadAllText(Path.Combine(new[] { _root }.Concat(rel).ToArray()));

    private static string Slice(string text, string startMarker, string endMarker = "")
    {
        int s = text.IndexOf(startMarker, StringComparison.Ordinal);
        Assert(s >= 0, "slice start marker not found: " + startMarker);
        if (endMarker.Length == 0) return text.Substring(s);
        int e = text.IndexOf(endMarker, s + startMarker.Length, StringComparison.Ordinal);
        Assert(e > s, "slice end marker not found: " + endMarker + " after " + startMarker);
        return text.Substring(s, e - s);
    }

    // ───────────────────────── synthetic gray frames ─────────────────────────

    private static byte ClampByte(int v) => (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));

    private static int Hash01(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (int)(h % 100);
        }
    }

    private static DedupGrayFrame TexturedGray(int seed, int w = 64, int h = 36, int baseVal = 110, int contrast = 48)
    {
        byte[] data = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int coarse = Hash01(x / 4, y / 4, seed) - 50;
                int fine = Hash01(x, y, seed + 73) - 50;
                int v = baseVal + (x - w / 2) * contrast / Math.Max(1, w) + (y - h / 2) * contrast / Math.Max(1, h)
                        + coarse * contrast / 100 + fine * 8 / 100;
                data[y * w + x] = ClampByte(v);
            }
        }
        return new DedupGrayFrame(data, w, h);
    }

    private static DedupGrayFrame CloneGray(DedupGrayFrame src)
        => new DedupGrayFrame((byte[])src.Data.Clone(), src.Width, src.Height);

    private static DedupGrayFrame ShiftLuma(DedupGrayFrame src, int delta)
    {
        byte[] dst = new byte[src.Data.Length];
        for (int i = 0; i < dst.Length; i++) dst[i] = ClampByte(src.Data[i] + delta);
        return new DedupGrayFrame(dst, src.Width, src.Height);
    }

    private static DedupGrayFrame PanGray(DedupGrayFrame src, int dx, int dy)
    {
        int w = src.Width, h = src.Height;
        byte[] dst = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            int sy = ((y - dy) % h + h) % h;
            for (int x = 0; x < w; x++)
            {
                int sx = ((x - dx) % w + w) % w;
                dst[y * w + x] = src.Data[sy * w + sx];
            }
        }
        return new DedupGrayFrame(dst, w, h);
    }

    private static DedupGrayFrame PatchRect(DedupGrayFrame src, int x0, int y0, int rw, int rh, int delta)
    {
        byte[] dst = (byte[])src.Data.Clone();
        for (int y = Math.Max(0, y0); y < Math.Min(src.Height, y0 + rh); y++)
        {
            for (int x = Math.Max(0, x0); x < Math.Min(src.Width, x0 + rw); x++)
            {
                dst[y * src.Width + x] = ClampByte(dst[y * src.Width + x] + delta);
            }
        }
        return new DedupGrayFrame(dst, src.Width, src.Height);
    }

    private static List<int> RunSession(DedupConfig cfg, double srcFps, IReadOnlyList<DedupGrayFrame> frames, int batchSize, out DedupEngineSession session)
    {
        session = new DedupEngineSession(cfg, srcFps);
        List<int> keptGlobal = new List<int>();
        int n = frames.Count;
        int bs = batchSize <= 0 ? n : batchSize;
        for (int start = 0; start < n; start += bs)
        {
            int count = Math.Min(bs, n - start);
            var slice = new DedupGrayFrame[count];
            for (int i = 0; i < count; i++) slice[i] = frames[start + i];
            bool isLast = start + count >= n;
            var local = session.FilterBatch(slice, start, isLast);
            foreach (int l in local) keptGlobal.Add(start + l);
        }
        AssertKeptInvariant(keptGlobal, n, $"session(level={cfg.Level},algo={cfg.ManualAlgo})");
        return keptGlobal;
    }

    private static void AssertKeptInvariant(IReadOnlyList<int> kept, int n, string what)
    {
        Assert(kept.Count > 0, what + ": kept is empty");
        Eq(kept[0], 0, what + ": first frame must be kept");
        Eq(kept[^1], n - 1, what + ": last frame must be kept");
        for (int i = 1; i < kept.Count; i++)
            Assert(kept[i] > kept[i - 1], what + ": kept indices must strictly increase");
        double total = 0.0;
        for (int i = 0; i + 1 < kept.Count; i++) total += (kept[i + 1] - kept[i]) * FrameDur;
        total += (n - kept[^1]) * FrameDur;
        Assert(Math.Abs(total - n * FrameDur) < 1e-12, $"{what}: timeline duration drift");
    }

    /// <summary>电脑版 SegmentContentFpsCoreSync(forceGrid: true) 整片参考网格公式。</summary>
    private static int[] DesktopWholeClipGrid(int frameCount, double interval, int phase)
    {
        if (interval <= 1.01) return Enumerable.Range(0, frameCount).ToArray();
        double step = Math.Max(1.05, interval);
        var keep = new HashSet<int>();
        for (double t = phase; t < frameCount; t += step)
        {
            int idx = (int)Math.Round(t);
            if (idx >= 0 && idx < frameCount) keep.Add(idx);
        }
        keep.Add(0);
        keep.Add(frameCount - 1);
        return keep.OrderBy(i => i).ToArray();
    }

    // ───────────────────────── 1. ABI / native wiring tests ─────────────────────────

    private static void TestAbiStructAndConstants()
    {
        var t = typeof(AlhFlowService);
        var cfg = t.GetNestedType("AlhConfigV2", BindingFlags.NonPublic | BindingFlags.Public);
        Assert(cfg != null, "AlhConfigV2 nested struct missing from AlhFlowService");
        Assert(cfg!.IsValueType && cfg.IsLayoutSequential, "AlhConfigV2 must be a sequential value type");
        Eq(Marshal.SizeOf(cfg), 60, "Marshal.SizeOf(AlhConfigV2)");
        string[] names = { "abi_version", "struct_size", "tier", "width", "height", "threads", "flags", "scene_cut_thr", "dedup_thr", "reserved0", "reserved1", "reserved2", "reserved3", "reserved4", "reserved5" };
        int[] offsets = { 0, 4, 8, 12, 16, 20, 24, 28, 32, 36, 40, 44, 48, 52, 56 };
        for (int i = 0; i < names.Length; i++)
        {
            var f = cfg.GetField(names[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(f != null, "AlhConfigV2 missing field " + names[i]);
            Eq(Marshal.OffsetOf(cfg, names[i]).ToInt32(), offsets[i], "offset of " + names[i]);
        }
        Eq(cfg.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length, 15, "AlhConfigV2 field count");

        int Const(string name)
        {
            var f = t.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            Assert(f != null, "missing const " + name);
            return Convert.ToInt32(f!.GetRawConstantValue());
        }
        Eq(Const("AlhV2AbiVersion"), 2, "AlhV2AbiVersion");
        Eq(Const("AlhV2ConfigSize"), 60, "AlhV2ConfigSize");
        Eq(Const("AlhV2FlagDedupOff"), 1 << 1, "AlhV2FlagDedupOff");
        Eq(Const("OutCapBytes"), 67108864, "OutCapBytes");
        Eq(Const("YuvScratchMax"), 8388608, "YuvScratchMax");
    }

    private static void TestV2Config()
    {
        var t = typeof(AlhFlowService);
        var mi = t.GetMethod("MakeV2Config", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(mi != null, "MakeV2Config missing");
        var cfgType = t.GetNestedType("AlhConfigV2", BindingFlags.NonPublic | BindingFlags.Public)!;

        foreach (int tier in new[] { 0, 1, 2 })
        {
            object cfg = mi!.Invoke(null, new object[] { tier, 1280, 720, 4 })!;
            int F(string n) => Convert.ToInt32(cfgType.GetField(n)!.GetValue(cfg));
            float Fl(string n) => Convert.ToSingle(cfgType.GetField(n)!.GetValue(cfg));
            Eq(F("abi_version"), 2, "abi_version");
            Eq(F("struct_size"), 60, "struct_size");
            Eq(F("tier"), tier, "tier");
            Eq(F("width"), 1280, "width");
            Eq(F("height"), 720, "height");
            Eq(F("threads"), 4, "threads");
            Eq(F("flags"), 10, "managed dedup and scene decisions require both native detectors off");
            Assert((F("flags") & 1) == 0, "ALH_F_DEDUP_ON bit must never be set");
            Eq(Fl("scene_cut_thr"), 0f, "scene_cut_thr auto default");
            Eq(Fl("dedup_thr"), 0f, "dedup_thr default");
            for (int r = 0; r < 6; r++) Eq(F("reserved" + r), 0, "reserved" + r + " must be zero");
        }
    }

    private static void TestNativeImportsAndLibs()
    {
        var imports = typeof(AlhFlowService)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Select(m => new { Method = m, Attr = m.GetCustomAttribute<DllImportAttribute>() })
            .Where(x => x.Attr != null)
            .ToList();
        string[] want = { "alh_interp_pair", "alh_set_tier", "alh_set_threads", "alh_set_flags", "alh_reset", "alh_build_tag", "alh_tier_fingerprint", "alh_create", "alh_reconfigure", "alh_reset_sequence", "alh_destroy", "alh_interp_planes", "alh_interp_motion_luma" };
        var entries = imports.Select(x => x.Attr!.EntryPoint ?? x.Method.Name).ToList();
        foreach (var w in want) Assert(entries.Contains(w), "missing DllImport " + w);
        Eq(imports.Count, want.Length, "DllImport count");
        foreach (var imp in imports)
        {
            Eq(imp.Attr!.Value, "alhift", imp.Method.Name + " library");
            Eq(imp.Attr.CallingConvention, CallingConvention.Cdecl, imp.Method.Name + " calling convention");
        }

        string[] abis = { "arm64-v8a", "armeabi-v7a", "x86_64" };
        foreach (var abi in abis)
        {
            string path = Path.Combine(_root, "ALHProMobile", "Platforms", "Android", "libs", abi, "libalhift.so");
            Assert(File.Exists(path), "bundled lib missing: " + path);
            byte[] bytes = File.ReadAllBytes(path);
            Assert(bytes.Length > 100000, $"{abi}/libalhift.so unexpectedly small ({bytes.Length})");
            Assert(bytes.Length > 4 && bytes[0] == 0x7F && bytes[1] == (byte)'E' && bytes[2] == (byte)'L' && bytes[3] == (byte)'F', abi + " is not ELF");
            foreach (var w in want)
            {
                byte[] needle = Encoding.ASCII.GetBytes(w + "\0");
                Assert(IndexOf(bytes, needle) >= 0, $"{abi}/libalhift.so does not export {w}");
            }
        }
    }

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i <= hay.Length - needle.Length; i++)
        {
            int k = 0;
            while (k < needle.Length && hay[i + k] == needle[k]) k++;
            if (k == needle.Length) return i;
        }
        return -1;
    }

    private static void TestHeaderContract()
    {
        string h = Src("ALHProMobile", "Native", "alhift", "alh_api.h");
        Assert(Regex.IsMatch(h, @"#define\s+ALH_ABI_VERSION\s+2\b"), "header ABI version != 2");
        Assert(Regex.IsMatch(h, @"ALH_F_DEDUP_ON\s*=\s*1\s*<<\s*0"), "ALH_F_DEDUP_ON != 1<<0");
        Assert(Regex.IsMatch(h, @"ALH_F_DEDUP_OFF\s*=\s*1\s*<<\s*1"), "ALH_F_DEDUP_OFF != 1<<1");
        string build = Src("ALHProMobile", "Native", "alhift", "BUILD.txt");
        var tag = Regex.Match(build, @"(?m)^tag\s*=\s*(alhift-\d+\.\d+\+g[0-9a-f]+\+abi2)\s*$");
        Assert(tag.Success, "ABI 2 build tag missing");
        foreach (var abi in new[] { "arm64-v8a", "armeabi-v7a", "x86_64" })
        {
            var lib = File.ReadAllBytes(Path.Combine(_root, "ALHProMobile", "Platforms", "Android", "libs", abi, "libalhift.so"));
            Assert(IndexOf(lib, Encoding.ASCII.GetBytes(tag.Groups[1].Value + "\0")) >= 0, abi + " tag differs from BUILD.txt");
        }
    }

    private static void TestBeginRunMissingNative()
    {
        StubLog.Clear();
        AlhFlowService.BeginRun(7);
        Eq(AlhFlowService.ActiveTier, 2, "BeginRun clamps tier");
        int needsReset = (int)typeof(AlhFlowService).GetField("_v2NeedsReset", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Eq(needsReset, 1, "BeginRun marks v2 sequence reset");
        var pending = typeof(AlhFlowService).GetField("_v2NeedsReset", BindingFlags.NonPublic | BindingFlags.Static)!;
        pending.SetValue(null, 0);
        AlhFlowService.BreakSequence();
        AlhFlowService.BreakSequence();
        Eq((int)pending.GetValue(null)!, 1, "Skipped pairs request a single deferred reset");
        Eq(AlhFlowService.ActiveTier, 2, "A boundary preserves the current tier");
        Eq(StubLog.Lines.Count(l => l.Contains("ALH Frame 初始化失败")), 1, "BeginRun warns once on missing native");
        AlhFlowService.BeginRun(-5);
        Eq(AlhFlowService.ActiveTier, 0, "BeginRun low clamp");
        Eq(StubLog.Lines.Count(l => l.Contains("ALH Frame 初始化失败")), 1, "missing-native warning stays once");
    }

    private static void TestTemporaryExposureFailure()
    {
        var type = typeof(AlhFlowService);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        type.GetMethod("HandleContextFailure",flags)!.Invoke(null,new object[]{new OutOfMemoryException()});
        Assert(!AlhFlowService.SupportsExposureTimes, "Context fault not isolated");
        try
        {
            type.GetMethod("InterpPairTiered",flags)!.Invoke(null, new object[] {
                new byte[6], new byte[6], 2, 2, 2, new byte[6], 1, new float[] { .25f }, true
            });
            throw new Exception("Exposure times silently used the uniform v1 kernel");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException e &&
            e.Message.Contains("曝光采样初始化失败")) { }
        AlhFlowService.BeginRun(1);
        Assert(AlhFlowService.SupportsExposureTimes, "Transient exposure fault survived a new run");
    }

    private static void TestDisableV2WarnsOnce()
    {
        var t = typeof(AlhFlowService);
        var mi = t.GetMethod("DisableV2", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(mi != null, "DisableV2 missing");
        StubLog.Clear();
        mi!.Invoke(null, new object[] { "单元测试-缺符号" });
        mi.Invoke(null, new object[] { "单元测试-第二次" });
        AlhFlowService.BeginRun(1);
        Eq(StubLog.Lines.Count(l => l.Contains("回退 v1")), 1, "v1 fallback warning must be logged once per process");
        Eq((int)t.GetField("_v2Unavailable", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!, 1, "_v2Unavailable latched");
    }

    private static void TestAlhFlowWiring()
    {
        string alh = Src("ALHProMobile", "Services", "AlhFlowService.cs");
        string fa = Flat(alh);
        Assert(fa.Contains("privateconstintAlhV2FlagDedupOff=1<<1;"), "AlhV2FlagDedupOff const");
        string make = Flat(Slice(alh, "private static AlhConfigV2 MakeV2Config(", "private static int InterpPlanesV2("));
        Assert(make.Contains("flags=ManagedDecisions") && fa.Contains("SetFlagsNative(ManagedDecisions)") && !make.Contains("AlhV2FlagDedupOn"), "MakeV2Config must pin ALH_F_DEDUP_OFF");
    }

    // ───────────────────────── 2. Desktop Core Golden Tests ─────────────────────────

    private static void TestContentFpsConfidenceGolden()
    {
        // ① 纯一拍二（24fps -> 12fps）：间隔全 2 → 置信度 1.0
        var s2 = ContentFpsConfidence.Compute(Enumerable.Repeat(2.0, 20).ToList(), 24.0);
        Near(s2.ContentFps, 12.0, 1e-6, "pure on-twos fps");
        Eq(s2.Period, 2, "pure on-twos period");
        Near(s2.Confidence, 1.0, 1e-6, "pure on-twos conf");
        Assert(!s2.Continuous, "pure on-twos not continuous");

        // ② 含离群长静止间隔（M5 回归用例）：18 个间隔=2 + 2 个转场/长静止=18、24
        var withOutliers = Enumerable.Repeat(2.0, 18).Concat(new[] { 18.0, 24.0 }).ToList();
        var sOut = ContentFpsConfidence.Compute(withOutliers, 24.0);
        Near(sOut.ContentFps, 12.0, 1e-6, "outlier trimmed fps");
        Near(sOut.MedianGap, 2.0, 1e-6, "upper median stays 2");
        Near(sOut.Confidence, Math.Sqrt(18.0 / 20.0), 1e-6, "sqrt coverage preserves high confidence");
        Assert(sOut.Confidence > 0.90, $"outlier cadence must pass conservative gate (got {sOut.Confidence:0.###})");

        // ③ 上中位数约定验证（偶数个取 count/2）
        Near(ContentFpsConfidence.Median(new[] { 1.0, 2.0, 4.0, 10.0 }), 4.0, 1e-9, "upper median index count/2");

        // ④ 相对容差 ±20%（周期=10 时容差=2.0，间隔 8/10/12 全部落在 near 内）
        var longCycle = new[] { 8.0, 10.0, 10.0, 10.0, 12.0, 10.0, 10.0, 10.0 };
        var sLong = ContentFpsConfidence.Compute(longCycle, 30.0);
        Eq(sLong.NearCount, 8, "±20% relative tolerance counts 8 and 12 around med=10");
        Assert(sLong.Confidence > 0.95, $"long cycle ±20% high conf (got {sLong.Confidence:0.###})");

        // ⑤ 杂乱间隔 → 低置信（不能被均衡 0.50 误采）
        var chaotic = new[] { 2.0, 5.0, 3.0, 7.0, 2.0, 6.0, 4.0, 8.0, 2.0, 9.0 };
        var sChaos = ContentFpsConfidence.Compute(chaotic, 24.0);
        Assert(sChaos.Confidence < 0.50, $"chaotic gaps must stay below balanced gate 0.50 (got {sChaos.Confidence:0.###})");

        // ⑥ 连续运动（meanGap < 1.2）→ ContentFps = inFps, Confidence = 0.25, Continuous = true
        var cont = ContentFpsConfidence.Compute(Enumerable.Repeat(1.0, 15).ToList(), 30.0);
        Assert(cont.Continuous, "meanGap=1.0 must be Continuous");
        Near(cont.ContentFps, 30.0, 1e-6, "continuous fps");
        Near(cont.Confidence, 0.25, 1e-6, "continuous conf");

        // ⑦ 样本不足 (<3)
        var tiny = ContentFpsConfidence.Compute(new[] { 2.0, 2.0 }, 24.0);
        Assert(tiny.Continuous && Math.Abs(tiny.Confidence - 0.25) < 1e-9, "<3 gaps returns continuous fallback");

        // ⑧ 确定性
        var r1 = ContentFpsConfidence.Compute(chaotic, 24.0);
        var r2 = ContentFpsConfidence.Compute(chaotic, 24.0);
        Eq(r1, r2, "ContentFpsConfidence deterministic");
    }

    private static void TestIsCommonContentFps()
    {
        // 常见表 {8, 10, 12, 15, 20, 24, 30, 60} 含 60 及 ±8% 容差
        foreach (double c in new[] { 8.0, 10.0, 12.0, 15.0, 20.0, 24.0, 30.0, 60.0 })
        {
            Assert(DedupAlgorithms.IsCommonContentFps(c, 29.97), $"exact common {c}");
            Assert(DedupAlgorithms.IsCommonContentFps(c * 1.075, 29.97), $"common {c} +7.5% within ±8%");
            Assert(DedupAlgorithms.IsCommonContentFps(c * 0.925, 29.97), $"common {c} -7.5% within ±8%");
        }
        // inFps / (1..6) 整数分频 ±8%（如 24/4 = 6, 30/4 = 7.5, 24/6 = 4, 50/3 = 16.67）
        Assert(DedupAlgorithms.IsCommonContentFps(6.0, 24.0), "24/4=6 is common divisor");
        Assert(DedupAlgorithms.IsCommonContentFps(4.0, 24.0), "24/6=4 is common divisor");
        Assert(DedupAlgorithms.IsCommonContentFps(16.67, 50.0), "50/3=16.67 is common divisor");
        Assert(DedupAlgorithms.IsCommonContentFps(7.5 * 1.07, 30.0), "30/4 +7% within ±8%");

        // 非表内且非 1..6 分频（例如 24fps 下的 13.7fps 或 3.1fps）
        Assert(!DedupAlgorithms.IsCommonContentFps(13.7, 24.0), "13.7 at 24fps is not common");
        Assert(!DedupAlgorithms.IsCommonContentFps(3.1, 24.0), "3.1 at 24fps is not common");
        Assert(!DedupAlgorithms.IsCommonContentFps(0.0, 24.0), "0 fps is not common");
    }

    private static void TestDedupTierScaling()
    {
        Near(DedupTier.Force(0), 1.0, 1e-9, "balanced force");
        Near(DedupTier.Force(1), 1.5, 1e-9, "aggressive force");
        Near(DedupTier.Force(2), 0.7, 1e-9, "conservative force");

        // 均衡回退（desktop exact values）
        Near(DedupTier.ScaleSad(3.0, 1.0), 3.0, 1e-9, "balanced sad");
        Near(DedupTier.ScaleSsim(0.97, 1.0, 0), 0.99, 1e-9, "balanced ssim floor 0.99");
        Near(DedupTier.ScaleProtect(0.30, 1.0), 0.30, 1e-9, "balanced protect");
        Near(DedupTier.ScaleSegSad(5.0, 1.0), 5.0, 1e-9, "balanced segSad");

        // 激进回退（desktop exact values）
        Near(DedupTier.ScaleSad(3.0, 1.5), 4.5, 1e-9, "aggressive sad");
        Near(DedupTier.ScaleSsim(0.97, 1.5, 1), 0.985, 1e-9, "aggressive ssim floor 0.985");
        Near(DedupTier.ScaleProtect(0.30, 1.5), 0.45, 1e-9, "aggressive protect");
        Near(DedupTier.ScaleSegSad(5.0, 1.5), 7.5, 1e-9, "aggressive segSad");

        // 保守档下限
        Near(DedupTier.ScaleSsim(0.97, 0.7, 2), 0.995, 1e-9, "conservative ssim floor 0.995");
    }

    // ───────────────────────── 3. Smart Mode Tests ─────────────────────────

    private static void TestSmartCadenceHit()
    {
        // 构造 24fps 严格一拍二动画（每 2 帧切一次大动作，共 40 帧）
        var baseImg = TexturedGray(101);
        var frames = new List<DedupGrayFrame>();
        for (int i = 0; i < 40; i++)
        {
            frames.Add(PanGray(baseImg, (i / 2) * 7, 0));
        }
        var cfg = new DedupConfig(Level: 0, SmartMode: 0, AnimeIndex: 0, ManualAlgo: 0, ManualContentFps: 12.0,
            PhaseAlign: true, SadThr: 3.0, SsimThr: 0.97, ProtectSmallMotion: true, MpHi: 12, MpLo: 5, MpFrac: 0.33, SceneThr: 0.01);
        var kept = RunSession(cfg, 24.0, frames, batchSize: 40, out var sess);
        Assert(sess.UsesGrid, "smart cadence hit must use FloatingGrid: " + sess.DecisionSummary);
        Near(sess.EffectiveFps, 12.0, 0.5, "smart effective fps ≈ 12");
        Assert(kept.Count >= 20 && kept.Count <= 22, $"on-twos 40f should keep ~20-21 frames, got {kept.Count}");
    }

    private static void TestSmartEarlyExit()
    {
        var baseImg = TexturedGray(102);
        // 1) 几乎静止（全相同 30 帧 → 事件数 0 < 4 → Fps=0, Conf=0.3）
        var staticFrames = Enumerable.Range(0, 30).Select(_ => CloneGray(baseImg)).ToList();
        // 2) 几乎连续运动（每帧平移 6px → meanGap=1.0 < 1.2 → Fps=inFps）
        var contFrames = Enumerable.Range(0, 30).Select(i => PanGray(baseImg, i * 6, i * 2)).ToList();

        foreach (int smart in new[] { 0, 1, 2 })
        {
            var cfg = new DedupConfig(0, smart, 0, 0, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
            var keptStatic = RunSession(cfg, 24.0, staticFrames, 30, out var s1);
            Eq(keptStatic.Count, 30, $"smart={smart} static must keep all 30 frames ({s1.DecisionSummary})");
            Eq(s1.ExecutionKind, DedupExecutionKind.Passthrough, $"smart={smart} static must passthrough");

            var keptCont = RunSession(cfg, 24.0, contFrames, 30, out var s2);
            Eq(keptCont.Count, 30, $"smart={smart} continuous must keep all 30 frames ({s2.DecisionSummary})");
            Eq(s2.ExecutionKind, DedupExecutionKind.SsimPerFrame, $"smart={smart} continue looking for duplicates after motion");
            var later = contFrames.Concat(Enumerable.Repeat(contFrames[^1], 6)).Append(baseImg).ToArray();
            var lateKept = RunSession(cfg, 24.0, later, 30, out _);
            AssertSeq(lateKept, Enumerable.Range(0, 30).Append(36).ToArray(), $"smart={smart} remove later repeats without dropping motion");
        }
    }

    private static readonly DedupConfig Smart = new(0, 0, 0, 0, 12, true, 3, .97, true, 12, 5, .33, .01);

    private static void TestStaticIntro()
    {
        var a = TexturedGray(41);
        var b = PanGray(a, 12, 0);
        var clip = Enumerable.Repeat(a, 32).Concat(new[] { b, b, a, a, b, b }).ToArray();
        foreach (int mode in new[] { 0, 1, 2 })
        {
            var cfg = Smart with { SmartMode = mode };
            var actual = RunSession(cfg, 24, clip, 24, out _);
            AssertSeq(actual, Enumerable.Range(0, 32).Concat(new[] { 32, 34, 36, 37 }).ToArray(),
                "static introduction must not disable later deduplication");
            Eq(RunSession(cfg, 24, clip[..32], 12, out _).Count, 32, "fully static clip");
        }
        var shortClip = new[] { a, a, b, b, a, a };
        AssertSeq(RunSession(Smart, 24, shortClip, 6, out _), new[] { 0, 2, 4, 5 }, "two changes are not a still");
    }

    private static void TestLongerHolds()
    {
        var a = TexturedGray(12);
        var clip = Enumerable.Range(0, 40)
            .Select(i => PanGray(a, (i < 24 ? i/2 : 12 + (i-24)/4)*7, 0)).ToArray();
        var kept = RunSession(Smart, 24, clip, 24, out _);
        AssertSeq(kept, Enumerable.Range(0, 12).Select(i => i*2).Concat(new[] { 24, 28, 32, 36, 39 }).ToArray(),
            "do not keep exact repeats on old cadence ticks");
    }

    private static void TestEdgeMotion()
    {
        var a = TexturedGray(31, 119, 67);
        var edge = PatchRect(a, 118, 0, 1, 67, 36);
        var stats = DedupAlgorithms.FrameMotionStats(a.Data, edge.Data, 119, 67);
        Near(stats.avgDiff, 36.0/119, 1e-8, "include partial column and fractional MAD");
        var cfg = Smart with { Level = 2, ManualAlgo = 1 };
        foreach (var b in new[] { edge, PatchRect(a, 0, 66, 119, 1, 36), PatchRect(a, 58, 31, 3, 2, 30) })
        {
            var frames = new[] { a, b, b, a, a };
            AssertSeq(RunSession(cfg, 24, frames, 2, out _), new[] { 0, 1, 3, 4 }, "edge or blink was lost");
        }
        foreach (var noise in new[] { ShiftLuma(a, 1), PatchRect(a, 28, 32, 1, 1, 30) })
            AssertSeq(RunSession(cfg, 24, new[] { a, noise, a }, 2, out _), new[] { 0, 2 }, "isolated noise");
    }

    private static void TestPartialBlocks()
    {
        var a = TexturedGray(30, 39, 31);
        foreach (var b in new[] { PatchRect(a, 32, 0, 7, 8, 30), PatchRect(a, 0, 24, 8, 7, 30) })
            Assert(!MpDecimateEngine.IsDuplicatePlane(a, b, 12*64, 5*64, .33), "partial 8x8 edge was ignored");
        Assert(MpDecimateEngine.IsDuplicatePlane(a, ShiftLuma(a, 1), 12*64, 5*64, .33), "partial block noise");
    }

    private static void TestInvalidReference()
    {
        var a = TexturedGray(16);
        foreach (int algo in new[] { 1, 2, 3 })
            AssertSeq(RunSession(Smart with { Level=2, ManualAlgo=algo }, 24,
                new[] { a, DedupGrayFrame.Invalid, a, a, a }, 2, out _),
                new[] { 0, 1, 2, 4 }, "do not bridge invalid samples");
    }

    private static void TestSmartConservativeMissDropsZero()
    {
        // 构造不规则间隔（含大量重复帧，使拍数置信度 < 0.70）：
        // 间隔模式 [2, 5, 1, 4, 2, 6, 1, 5, 3, 2, 7, 2] -> 明显不规则且有大量重复帧
        var baseImg = TexturedGray(103);
        int[] holds = { 2, 5, 1, 4, 2, 6, 1, 5, 3, 2, 7, 2 };
        var frames = new List<DedupGrayFrame>();
        int pose = 0;
        foreach (int h in holds)
        {
            var p = PanGray(baseImg, pose * 9, pose * 3);
            for (int k = 0; k < h; k++) frames.Add(CloneGray(p));
            pose++;
        }
        var cfgCons = new DedupConfig(0, 2, 0, 0, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var keptCons = RunSession(cfgCons, 24.0, frames, frames.Count, out var sCons);
        Eq(keptCons.Count, frames.Count, "conservative miss must drop 0 frames: " + sCons.DecisionSummary);
        Eq(sCons.ExecutionKind, DedupExecutionKind.Passthrough, "conservative miss must stay Passthrough");

        // 对照：同一序列在均衡档应回退 SSIM 并实际删帧
        var cfgBal = cfgCons with { SmartMode = 0 };
        var keptBal = RunSession(cfgBal, 24.0, frames, frames.Count, out var sBal);
        Assert(keptBal.Count < frames.Count, "balanced should adopt SSIM fallback on irregular duplicates: " + sBal.DecisionSummary);
        Eq(sBal.ExecutionKind, DedupExecutionKind.SsimPerFrame, "balanced fallback execution kind");
    }

    private static void TestSmartFallbackFloorGating()
    {
        // 构造 40 帧不规则事件序列（间隔 [2, 4, 1, 3, 5, 2, 1, 4, 3, 2, 5, 1, 4, 3]）：
        // 每段首帧是大平移(触发 0.02 事件)，段内其余帧单调每次 +5 灰阶（SAD=5.0 > 激进快筛 4.5 且 5/255=0.0196 < 0.02 不触发事件），
        // 仅在 3 处放精确重复帧（SAD=0 → 重复占比 3/40 = 7.5%，刚好介于激进 5% 与均衡 10% 之间！）
        var baseImg = TexturedGray(104, baseVal: 80, contrast: 30);
        var frames = new List<DedupGrayFrame>();
        int[] irregSpans = { 1, 7, 2, 1, 6, 3, 1, 8, 2, 1, 5, 3 }; // sum = 40, conf < 0.35 (both balanced & aggressive miss cadence)
        int exactDupTarget = 3; // 3 / 40 = 7.5%
        int exactDupsMade = 0;
        int pIdx = 0;
        foreach (int span in irregSpans)
        {
            var anchor = PanGray(baseImg, pIdx * 11, pIdx * 5);
            frames.Add(anchor);
            int stepCount = 0;
            for (int k = 1; k < span; k++)
            {
                if (exactDupsMade < exactDupTarget && k == 1 && span >= 4)
                {
                    frames.Add(CloneGray(anchor)); // SAD = 0 -> 被 SSIM 判重
                    exactDupsMade++;
                }
                else
                {
                    stepCount++;
                    // 单调 +5/+10/+15/+20：相邻帧差恰为 5（5/255=0.0196 < 0.02 不触发事件，且 > 激进快筛 4.5 不被误判重）
                    frames.Add(ShiftLuma(anchor, stepCount * 5));
                }
            }
            pIdx++;
        }
        Eq(frames.Count, 40, "test sequence length");
        Eq(exactDupsMade, 3, "exact dup count = 3 (7.5%)");

        // 均衡档：7.5% < 10% → 拒绝回退，原样保留 40 帧！
        var cfgBal = new DedupConfig(0, 0, 0, 0, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var keptBal = RunSession(cfgBal, 24.0, frames, 40, out var sBal);
        Eq(keptBal.Count, 40, "balanced 7.5% < 10% floor must keep all 40: " + sBal.DecisionSummary);
        Eq(sBal.ExecutionKind, DedupExecutionKind.Passthrough, "balanced below floor -> Passthrough");

        // 激进档：7.5% >= 5% → 采用回退，删掉 3 帧保留 37 帧！
        var cfgAgg = cfgBal with { SmartMode = 1 };
        var keptAgg = RunSession(cfgAgg, 24.0, frames, 40, out var sAgg);
        Eq(keptAgg.Count, 37, "aggressive 7.5% >= 5% floor must drop 3 frames: " + sAgg.DecisionSummary);
        Eq(sAgg.ExecutionKind, DedupExecutionKind.SsimPerFrame, "aggressive above floor -> SsimPerFrame");

        // 保守档：照样 0 删帧
        var cfgCons = cfgBal with { SmartMode = 2 };
        var keptCons = RunSession(cfgCons, 24.0, frames, 40, out _);
        Eq(keptCons.Count, 40, "conservative always drops 0 on miss");
    }

    // ───────────────────────── 4. Floating Grid & Phase Align Tests ─────────────────────────

    private static void TestAnimeFiveTiersDistinct()
    {
        Near(DedupAlgorithms.AnimeDivisor(0), 2.0, 1e-9, "去除一拍二");
        Near(DedupAlgorithms.AnimeDivisor(1), 3.0, 1e-9, "去除一拍三");
        Near(DedupAlgorithms.AnimeDivisor(2), 2.5, 1e-9, "去除一拍二与一拍三");
        Near(DedupAlgorithms.AnimeDivisor(3), 1.6, 1e-9, "半拍二 must be 1.6 (not 1.5)");
        Near(DedupAlgorithms.AnimeDivisor(4), 4.0, 1e-9, "去除一拍四");

        var baseImg = TexturedGray(201);
        var frames = Enumerable.Range(0, 60).Select(_ => CloneGray(baseImg)).ToList();
        var results = new List<string>();
        for (int tier = 0; tier < 5; tier++)
        {
            var cfg = new DedupConfig(1, 0, tier, 0, 12.0, false, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
            var kept = RunSession(cfg, 24.0, frames, 60, out var sess);
            double div = DedupAlgorithms.AnimeDivisor(tier);
            AssertSeq(kept, DesktopWholeClipGrid(60, div, 0), $"anime tier {tier} ({div}) matches desktop formula");
            Near(sess.EffectiveFps, 24.0 / div, 1e-6, $"anime tier {tier} effective fps");
            results.Add(string.Join(",", kept));
        }
        // 5 档输出必须两两互不相同（彻底消除旧版 2.0/2.5/1.5 全退化为 step=2 的 Bug）
        Eq(results.Distinct().Count(), 5, "all 5 anime tiers must produce 5 distinct sampling sequences");
    }

    private static void TestFloatingGridMultiBatchEquivalence()
    {
        var baseImg = TexturedGray(202);
        var frames = Enumerable.Range(0, 100).Select(_ => CloneGray(baseImg)).ToList();
        double[] intervals = { 2.0, 2.5, 1.6, 3.0, 4.0, 24.0 / 11.988, 30.0 / 14.3, 30.0 / 18.75 };
        int[] batchSizes = { 100, 7, 13, 29 };

        foreach (double iv in intervals)
        {
            foreach (int phase in new[] { 0, 1 })
            {
                int[] desktopRef = DesktopWholeClipGrid(100, iv, phase);
                foreach (int bs in batchSizes)
                {
                    var cursor = new FloatingGridCursor(iv, phase);
                    var kept = new List<int>();
                    for (int start = 0; start < 100; start += bs)
                    {
                        int end = Math.Min(100, start + bs);
                        for (int i = start; i < end; i++)
                        {
                            if (cursor.ShouldKeep(i, i == 0, i == 99)) kept.Add(i);
                        }
                    }
                    AssertSeq(kept, desktopRef, $"FloatingGridCursor(iv={iv:0.###}, ph={phase}, batch={bs})");
                }
            }
        }
    }

    private static void TestManualContentFpsDecimalAndWarning()
    {
        // 小数内容帧率 15.5fps @ 24fps（step = 1.548387...）跨批与整片一致
        var baseImg = TexturedGray(203);
        var motionFrames = Enumerable.Range(0, 48).Select(i => PanGray(baseImg, i * 6, i * 2)).ToList();
        var cfg = new DedupConfig(2, 0, 0, 0, 15.5, false, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var single = RunSession(cfg, 24.0, motionFrames, 48, out var sSingle);
        var batched = RunSession(cfg, 24.0, motionFrames, 11, out var sBatched);
        AssertSeq(batched, single.ToArray(), "manual decimal fps multi-batch equals single-batch");
        AssertSeq(single, DesktopWholeClipGrid(48, 24.0 / 15.5, 0), "manual decimal fps matches desktop");
        Near(sSingle.EffectiveFps, 15.5, 1e-6, "manual decimal effective fps");
        // 实拍高运动序列应触发相邻保留帧 SAD16 > 3.5 的档位告警日志（但不拦截执行）
        Assert(sSingle.WarningMessage.Contains("档位校验"), "expected SAD>3.5 warning on real-motion sequence, got: " + sSingle.WarningMessage);
        Assert(sBatched.WarningMessage.Contains("档位校验"), "expected SAD>3.5 warning in batched mode");
    }

    private static void TestEstimateGridPhaseThreeGates()
    {
        var baseImg = TexturedGray(204);
        // 构造一拍三(step=3)，新画面相位为 2：变化发生在 frame 1→2, 4→5, 7→8, 10→11... (sads index = 1, 4, 7, 10...)
        var shifted3 = new List<DedupGrayFrame>();
        int pose = 0;
        for (int i = 0; i < 40; i++)
        {
            if (i >= 2 && (i - 2) % 3 == 0) pose++;
            shifted3.Add(PanGray(baseImg, pose * 9, 0));
        }
        Eq(DedupAlgorithms.EstimateGridPhase(shifted3, 3.0), 2, "select the first new drawing, not the preceding SAD index");

        // 非整拍（2.5 / 1.6）必须跳过返回 0
        Eq(DedupAlgorithms.EstimateGridPhase(shifted3, 2.5), 0, "step 2.5 skips phase align");
        Eq(DedupAlgorithms.EstimateGridPhase(shifted3, 1.6), 0, "step 1.6 skips phase align");

        // 关 1：事件数 < 3 → 返回 0（纯静止序列）
        var still = Enumerable.Range(0, 40).Select(_ => CloneGray(baseImg)).ToList();
        Eq(DedupAlgorithms.EstimateGridPhase(still, 3.0), 0, "gate 1 (<3 events) returns 0");

        // 关 2：事件间隔中位数与 step 差 > 1.0 → 返回 0（用一拍四素材测一拍二档位）
        var onFours = new List<DedupGrayFrame>();
        pose = 0;
        for (int i = 0; i < 40; i++)
        {
            if (i >= 2 && (i - 2) % 4 == 0) pose++;
            onFours.Add(PanGray(baseImg, pose * 9, 0));
        }
        Eq(DedupAlgorithms.EstimateGridPhase(onFours, 2.0), 0, "gate 2 (gap median 4 vs step 2) returns 0");

        // 关 3：众数相位占比 < 60% → 返回 0（均匀分散在 3 个相位：间隔交替 3/4/2）
        var dispersed = new List<DedupGrayFrame>();
        var changeAt = new HashSet<int> { 2, 6, 9, 13, 16, 20, 23, 27, 30 }; // ev = 1,5,8,12,15,19,22,26,29 -> mod 3 = {1,2,2,0,0,1,1,2,2} -> max 4/9 = 44% < 60%
        pose = 0;
        for (int i = 0; i < 40; i++)
        {
            if (changeAt.Contains(i)) pose++;
            dispersed.Add(PanGray(baseImg, pose * 9, 0));
        }
        Eq(DedupAlgorithms.EstimateGridPhase(dispersed, 3.0), 0, "gate 3 (mode ratio < 60%) returns 0");

        // 开关控制：PhaseAlign=false 时，即便素材有明显相位 2 也强制从 0 起算
        var cfgOn = new DedupConfig(1, 0, 1, 0, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var cfgOff = cfgOn with { PhaseAlign = false };
        var aligned = RunSession(cfgOn, 24.0, shifted3, 40, out var sOn);
        RunSession(cfgOff, 24.0, shifted3, 40, out var sOff);
        Eq(sOn.GridPhase, 2, "PhaseAlign=true applies phase 2");
        AssertSeq(aligned, new[] { 0, 2, 5, 8, 11, 14, 17, 20, 23, 26, 29, 32, 35, 38, 39 }, "retain every new drawing and both endpoints");
        Eq(sOff.GridPhase, 0, "PhaseAlign=false forces phase 0");
    }

    // ───────────────────────── 5. Manual SSIM Tests ─────────────────────────

    private static void TestSsimLoopReturn()
    {
        // A, B, C, D, B, E（第 4 帧是 3 帧前的 B，与紧邻的 D 完全不同），应保留回摆动作。
        var a = TexturedGray(301);
        var b = PanGray(a, 15, 0);
        var c = PanGray(a, 30, 0);
        var d = PanGray(a, 45, 0);
        var e = PanGray(a, 60, 0);
        var seq = new[] { a, b, c, d, CloneGray(b), e };

        var cfg = new DedupConfig(2, 0, 0, 1, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var keptSingle = RunSession(cfg, 24.0, seq, 6, out _);
        var keptBatched = RunSession(cfg, 24.0, seq, 2, out _);
        AssertSeq(keptSingle, new[] { 0, 1, 2, 3, 4, 5 }, "preserve loop motion");
        AssertSeq(keptBatched, keptSingle.ToArray(), "preserve loop motion across batches");
        var repeated = new[] { a, b, CloneGray(b), c, d, CloneGray(b), e };
        AssertSeq(RunSession(cfg, 24.0, repeated, 2, out _), new[] { 0, 1, 3, 4, 5, 6 },
            "drop only adjacent duplicate at batch boundary");
    }

    private static void TestSsimProtectSmallMotionToggle()
    {
        // 在 64×36（4×4 宏观块 = 每块 16×9）中，只修改第 (1,1) 块内的口型/眨眼区域：
        // 该块平均差约 +12 (> blockThr*2 = 8.0)，但全帧平均 SAD = 12/16 = 0.75 (< sadThr 3.0)，
        // 变化块占比 = 1/16 = 0.0625 (< protectRatio 0.10)，SSIM > 0.97。
        // 预期：微动防线开(true) → 保护保留；微动防线关(false) → 按用户阈值判重删除！
        var a = TexturedGray(302, 64, 36, baseVal: 120, contrast: 20);
        var mouth = PatchRect(a, 16, 9, 16, 9, +12);
        var tail = PanGray(a, 24, 0);

        double sad = DedupAlgorithms.MeanAbsDiff(a.Data, mouth.Data);
        double ssim = DedupAlgorithms.BlockSsim(a.Data, mouth.Data, 64, 36);
        var (cr, _, mx) = DedupAlgorithms.FrameMotionStats(a.Data, mouth.Data, 64, 36, 4.0);
        Assert(sad < 3.0 && ssim > 0.97 && cr < 0.10 && mx >= 8.0,
            $"test premise failed: sad={sad:0.##} ssim={ssim:0.####} cr={cr:0.###} maxDiff={mx:0.##}");

        var seq = new[] { a, mouth, tail };
        var cfgOn = new DedupConfig(2, 0, 0, 1, 12.0, true, 3.0, 0.97, ProtectSmallMotion: true, 12, 5, 0.33, 0.01);
        var cfgOff = cfgOn with { ProtectSmallMotion = false };

        var keptOn = RunSession(cfgOn, 24.0, seq, 3, out _);
        var keptOff = RunSession(cfgOff, 24.0, seq, 3, out _);
        AssertSeq(keptOn, new[] { 0, 1, 2 }, "ProtectSmallMotion=true must keep mouth/blink frame 1");
        AssertSeq(keptOff, new[] { 0, 2 }, "ProtectSmallMotion=false allows dropping frame 1");
    }

    private static void TestSsimStaticSegmentMergeAndCrossBatch()
    {
        // 构造静止段合并用例：每帧与段首帧差异 SAD=4.0（大于 sadThr=3.0 避开主窗口快筛，但 < segSad=5.0 且 SSIM > 0.92）
        // 连续 5 帧（index 0..4）+ 尾部变化帧（index 5）：
        // index 0 段首保留；index 1 segRun=1 保留；index 2,3,4 segRun>=2 合并删除；index 5 保留！
        var baseImg = TexturedGray(303, 64, 36, baseVal: 120, contrast: 30);
        var drifted = ShiftLuma(baseImg, 4); // SAD=4.0 > 3.0, < 5.0
        double ssim = DedupAlgorithms.BlockSsim(baseImg.Data, drifted.Data, 64, 36);
        Assert(ssim > 0.92, $"premise: drifted ssim={ssim:0.####} > 0.92");
        var endImg = PanGray(baseImg, 25, 0);
        var seq = new[] { baseImg, CloneGray(drifted), CloneGray(drifted), CloneGray(drifted), CloneGray(drifted), endImg };

        // 注意 index 2 也会跟 index 1 的窗口命中（sad=0），为纯测静止段合并，把每帧微调不同偏移：+4, -4, +4, -4
        // 这样相邻差 8 (> sadThr=3.0)，window=6 里 index 2 和 index 0 差 4 (>3.0)，只有 segBase(index 0) 对 index 1,2,3,4 都 SAD=4 < 5 & SSIM>0.92！
        // 彼此差 >= 3 (> sadThr=2.0) 避开 window=2 主窗口，但每帧到段首 baseImg 的 SAD 均为 3..4 (< segSad=5.0) 且 SSIM > 0.92
        var altSeq = new[]
        {
            baseImg,
            ShiftLuma(baseImg, +3),
            ShiftLuma(baseImg, -3),
            ShiftLuma(baseImg, +4),
            ShiftLuma(baseImg, -4),
            endImg
        };
        var segOn = new SsimDedupEngine(sadThr: 0.8, ssimThr: 0.99, protectRatio: 0.10, window: 2, blockThr: 4.0, segSsim: 0.92, segSad: 5.0, protectSmallMotion: true);
        var segOff = new SsimDedupEngine(sadThr: 0.8, ssimThr: 0.99, protectRatio: 0.10, window: 2, blockThr: 4.0, segSsim: 0.0, segSad: 5.0, protectSmallMotion: true);
        var keptOn = new List<int>();
        var keptOff = new List<int>();
        for (int i = 0; i < altSeq.Length; i++)
        {
            if (segOn.ShouldKeep(altSeq[i], i == 0, i == altSeq.Length - 1)) keptOn.Add(i);
            if (segOff.ShouldKeep(altSeq[i], i == 0, i == altSeq.Length - 1)) keptOff.Add(i);
        }
        AssertSeq(keptOn, new[] { 0, 1, 5 }, "segSsim=0.92 merges static run length >= 3 (drops 2,3,4)");
        AssertSeq(keptOff, new[] { 0, 1, 2, 3, 4, 5 }, "segSsim=0 disables static segment merge");

        // 跨批一致性验证
        var cfg = new DedupConfig(2, 0, 0, 1, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, 0.01);
        var longSeq = new List<DedupGrayFrame>();
        for (int i = 0; i < 20; i++) longSeq.Add(i < 12 ? CloneGray(baseImg) : PanGray(baseImg, (i - 11) * 5, 0));
        var k1 = RunSession(cfg, 24.0, longSeq, 20, out _);
        var kBatched = RunSession(cfg, 24.0, longSeq, 5, out _);
        AssertSeq(kBatched, k1.ToArray(), "manual SSIM multi-batch equals single-batch");
    }

    // ───────────────────────── 6. Manual mpdecimate Tests ─────────────────────────

    private static void TestMpDecimateBehavior()
    {
        // 64×32 = 8×4 = 32 个 8×8 块
        var baseImg = TexturedGray(401, 64, 32, baseVal: 120, contrast: 30);

        // 1) 单块 8×8 平均差 = 15 → block SAD = 15*64 = 960 > hi(12*64=768) → 必须判非重复（保留）
        var oneBlockHigh = PatchRect(baseImg, 0, 0, 8, 8, +15);
        Assert(!MpDecimateEngine.IsDuplicatePlane(baseImg, oneBlockHigh, 64 * 12, 64 * 5, 0.33), "single 8x8 block > hi must be non-duplicate");
        // 当 hi 提高到 16 (1024) 且仅 1/32 = 3.1% 块 > lo(5) <= 0.33 → 判重复
        Assert(MpDecimateEngine.IsDuplicatePlane(baseImg, oneBlockHigh, 64 * 16, 64 * 5, 0.33), "raising hi above 15 makes 1-block change duplicate");

        // 2) 12 个 8×8 块（12/32 = 37.5%）变化 +7（介于 lo=5 和 hi=12 之间）：
        //    frac=0.33（maxLo=10）→ 12 > 10 非重复；frac=0.45（maxLo=14）→ 12 <= 14 重复！
        var twelveBlocks = PatchRect(baseImg, 0, 0, 32, 24, +7); // 4×3 = 12 个 8×8 块
        Assert(!MpDecimateEngine.IsDuplicatePlane(baseImg, twelveBlocks, 64 * 12, 64 * 5, 0.33), "12/32 > 0.33 frac must be non-duplicate");
        Assert(MpDecimateEngine.IsDuplicatePlane(baseImg, twelveBlocks, 64 * 12, 64 * 5, 0.45), "12/32 <= 0.45 frac must be duplicate");

        // 3) 跨批参考帧不漂移测试：每步 +3（相对上一帧 <= lo=5），累计到第 5 帧相对首帧 +15 (> hi=12) → 必须触发保留！
        var driftSeq = new List<DedupGrayFrame>();
        for (int i = 0; i < 8; i++) driftSeq.Add(ShiftLuma(baseImg, i * 3));
        var cfg = new DedupConfig(2, 0, 0, 2, 12.0, true, 3.0, 0.97, true, MpHi: 12, MpLo: 5, MpFrac: 0.33, SceneThr: 0.01);
        var keptSingle = RunSession(cfg, 24.0, driftSeq, 8, out _);
        var keptBatched = RunSession(cfg, 24.0, driftSeq, 3, out _);
        AssertSeq(keptBatched, keptSingle.ToArray(), "mpdecimate cross-batch equals single-batch");
        // index 0 保留(ref=0); index 1 (+3 <= lo=5 删, ref 仍为 0); index 2 (+6 > lo=5 且 100%>0.33 保留, ref=2)...
        AssertSeq(keptSingle, new[] { 0, 2, 4, 6, 7 }, "mpdecimate reference frame catches cumulative drift");
    }

    // ───────────────────────── 7. Manual scene threshold Tests ─────────────────────────

    private static void TestSceneThresholdAndFreezeWarning()
    {
        var baseImg = TexturedGray(501, 64, 36, baseVal: 120, contrast: 30);
        // 构造 20 帧：只有第 10 帧变化 +10（score = 10/255 = 0.0392），其余全静止
        var frames = new List<DedupGrayFrame>();
        for (int i = 0; i < 20; i++) frames.Add(i < 10 ? CloneGray(baseImg) : ShiftLuma(baseImg, 10));

        // 阈值 0.01：保留 index 0, 10, 19（3/20 = 15% < 20% → 触发定格告警！）
        var cfgLow = new DedupConfig(2, 0, 0, 3, 12.0, true, 3.0, 0.97, true, 12, 5, 0.33, SceneThr: 0.01);
        var keptLow = RunSession(cfgLow, 24.0, frames, 7, out var sLow);
        AssertSeq(keptLow, new[] { 0, 10, 19 }, "scene thr=0.01 keeps head, change@10, tail");
        Assert(sLow.WarningMessage.Contains("变化阈值") && sLow.WarningMessage.Contains("过高"),
            "scene <20% keep ratio must emit freeze warning: " + sLow.WarningMessage);

        // 阈值 0.05（> 0.0392）：连第 10 帧也删掉，仅留首尾 0, 19，同样告警
        var cfgHigh = cfgLow with { SceneThr = 0.05 };
        var keptHigh = RunSession(cfgHigh, 24.0, frames, 7, out var sHigh);
        AssertSeq(keptHigh, new[] { 0, 19 }, "scene thr=0.05 drops change@10");
        Assert(sHigh.WarningMessage.Contains("变化阈值"), "scene thr=0.05 freeze warning");

        // 连续运动序列（每帧变化 > 0.01）：保留 100% >= 20%，不告警
        var moving = Enumerable.Range(0, 12).Select(i => PanGray(baseImg, i * 5, 0)).ToList();
        var keptMove = RunSession(cfgLow, 24.0, moving, 4, out var sMove);
        AssertSeq(keptMove, Enumerable.Range(0, 12).ToArray(), "scene keeps all moving frames");
        Eq(sMove.WarningMessage, "", "scene >=20% keep ratio must not emit freeze warning");
    }

    // ───────────────────────── 8. Source & Flutter Wiring ─────────────────────────

    private static void TestVideoServiceAndUiWiring()
    {
        Assert(!File.Exists(Path.Combine(_root, "ALHProMobile", "Services", "DedupGuard.cs")), "legacy DedupGuard.cs must be removed");
        Assert(File.Exists(Path.Combine(_root, "ALHProMobile", "Services", "DedupCore.cs")), "DedupCore.cs must exist");

        string vid = Src("ALHProMobile", "Services", "VideoService.cs");
        string fv = Flat(vid);
        Assert(fv.Contains("DedupSessiondedup=(opt.Dedup?newDedupSession(opt,srcFps):null);"), "dedup session only created when opt.Dedup is true");
        Assert(fv.Contains("newDedupEngineSession(cfg,srcFps)"), "DedupSession delegates to DedupEngineSession");
        Assert(!vid.Contains("DedupGuard") && !vid.Contains("DedupPlanner") && !vid.Contains("LoadDedupSample"), "no legacy DedupGuard/DedupPlanner/LoadDedupSample in VideoService");
        Assert(!vid.Contains("colorMoved"), "legacy 24-pair smart color veto must be removed");
        Assert(!vid.Contains("3 => _srcFps / 1.5") && !vid.Contains("3 => 1.5"), "legacy 1.5 half-on-twos divisor must be gone");
        Assert(fv.Contains("span.Append(lastDelta,next.Keep,dedup?.GridStep??1,") &&
               fv.Contains("span.Duration("), "preserve cadence through interpolation across removed frames");
        string page = Flat(Src("flutter_ui", "lib", "main.dart"));
        Assert(page.Contains("'智能检测','动漫模式','手动模式'"), "dedup modes");
        Assert(page.Contains("'内容帧率采样','帧差+SSIM','重复帧检测','画面变化阈值'"), "manual algorithm order");
        Assert(page.Contains("toggle('相位自动对齐','align')") && page.Contains("toggle('微动防线','protect')"), "phase and motion guards");
        string engine = Flat(Src("flutter_ui", "lib", "engine.dart"));
        foreach (var (field, key) in new[] { ("Level", "mode"), ("Algo", "algo"), ("Fps", "fps"), ("PhaseAlign", "align"),
            ("ProtectSmallMotion", "protect"), ("SadThr", "sad"), ("SsimThr", "ssim"), ("Hi", "hi"),
            ("Lo", "lo"), ("Frac", "frac"), ("SceneThr", "thr") })
            Assert(engine.Contains($"'Dedup{field}':x['{key}']"), "missing job mapping " + key);
        foreach (var pair in new[] { "内容帧率','fps", "帧差阈值','sad", "相似度','ssim", "变化判线','hi", "相似判线','lo", "重复比例','frac", "变化阈值','thr" })
            Assert(page.Contains("slider('" + pair + "',"), "missing slider " + pair);
    }
}
