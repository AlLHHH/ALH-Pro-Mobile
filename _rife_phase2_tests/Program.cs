using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ALHProMobile.Services;
using Microsoft.Maui.Storage;

namespace RifePhase2Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string _root = "";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Run(string name, Action body)
    {
        try
        {
            body();
            Console.WriteLine($"[PASS] {name}");
            _passed++;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            _failed++;
        }
    }

    private static string Asset(string rel) => Path.Combine(_root, "ALHProMobile", "Assets", rel);

    private sealed record Layer(string Type, string Name, string[] Bottoms, string[] Tops, string[] Params);

    private sealed class ParamGraph
    {
        public List<Layer> Layers = new();
        public string HeaderLine0 = "";
        public string HeaderLine1 = "";
        public Dictionary<string, List<(Layer Layer, int Index)>> Consumers = new();
        public Dictionary<string, Layer> Producers = new();

        public static ParamGraph Parse(string path)
        {
            var g = new ParamGraph();
            string[] lines = File.ReadAllText(path, Encoding.UTF8).Split('\n');
            g.HeaderLine0 = lines[0].Trim();
            g.HeaderLine1 = lines[1].Trim();
            foreach (string raw in lines.Skip(2))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string type = t[0], name = t[1];
                int bc = int.Parse(t[2]), tc = int.Parse(t[3]);
                string[] bottoms = t.Skip(4).Take(bc).ToArray();
                string[] tops = t.Skip(4 + bc).Take(tc).ToArray();
                string[] pars = t.Skip(4 + bc + tc).ToArray();
                var layer = new Layer(type, name, bottoms, tops, pars);
                g.Layers.Add(layer);
                foreach (string b in bottoms)
                {
                    if (!g.Consumers.TryGetValue(b, out var list)) g.Consumers[b] = list = new();
                    list.Add((layer, Array.IndexOf(bottoms, b)));
                }
                foreach (string top in tops)
                {
                    Check(!g.Producers.ContainsKey(top), $"blob {top} produced twice");
                    g.Producers[top] = layer;
                }
            }
            return g;
        }

        public string[] HeaderCounts()
        {
            return HeaderLine1.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }

    private static void AssertSingleConsumer(ParamGraph g, string label)
    {
        var multi = g.Consumers.Where(kv => kv.Value.Count > 1).Select(kv => $"{kv.Key}({kv.Value.Count})").ToArray();
        Check(multi.Length == 0, $"{label}: multi-consumer blobs: {string.Join(",", multi)}");
        foreach (var kv in g.Consumers)
        {
            if (kv.Key == "out0") continue;
            Check(g.Producers.ContainsKey(kv.Key) || kv.Key is "in0" or "in1" or "in2", $"{label}: blob {kv.Key} consumed without producer");
        }
    }

    private static bool AncestorsReach(ParamGraph g, string blob, HashSet<string> targets)
    {
        var stack = new Stack<string>();
        var seen = new HashSet<string>();
        stack.Push(blob);
        while (stack.Count > 0)
        {
            string b = stack.Pop();
            if (!seen.Add(b)) continue;
            if (targets.Contains(b)) return true;
            if (g.Producers.TryGetValue(b, out Layer? p))
            {
                foreach (string bottom in p.Bottoms) stack.Push(bottom);
            }
        }
        return false;
    }

    private static int Main(string[] args)
    {
        _root = args.Length > 0 ? Path.GetFullPath(args[0]) : FindRoot();
        Console.WriteLine("root = " + _root);
        var prefs = Preferences.Default;
        var rifeSpec = Path.Combine(_root, "ALHProMobile", "Services", "RifeModelSpec.cs");
        Check(File.Exists(rifeSpec), "RifeModelSpec.cs missing");

        Run("model.balancedLiteIntegrityAndPlaneIn2", () =>
        {
            string bin = Asset(Path.Combine("models", "video", "rife413_flownet.bin"));
            string param = Asset(Path.Combine("models", "video", "rife413_flownet.param"));
            byte[] bytes = File.ReadAllBytes(bin);
            Check(bytes.Length == 5_319_056, $"lite bin size {bytes.Length} != 5319056");
            string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Check(sha.StartsWith("0fcd7cb1c4fa3807c638d820056f1d1054000f3bb4efcd2fde837adfebee836b"), $"lite sha {sha}");
            var g = ParamGraph.Parse(param);
            Check(g.HeaderLine0 == "7767517", "param magic");
            Check(g.HeaderCounts()[0] == "297", "lite param layers 297");
            Check(g.Layers.Count == 297, "lite parsed layers 297");
            Check(g.Layers.Count(l => l.Type == "rife.Warp") == 14, "lite param warps 14");
            Check(g.Consumers["in2"].Count == 1 && g.Consumers["in2"][0].Layer.Type == "Split" && g.Consumers["in2"][0].Layer.Tops.Length == 4, "plane directly supplies the four scales");
            Check(!g.Layers.Any(l => l.Type == "Interp" && l.Bottoms.Contains("in2")), "no redundant Interp on time input");
            var balanced = RifeModels.Resolve(0, false);
            Check(balanced.Key == "rife413_lite" && balanced.TimestepPlane && balanced.SupportsHalfResFlow && !balanced.HalfResFlow, "balanced spec");
            Check(balanced.ParamAsset == "models/video/rife413_flownet.param" && balanced.BinAsset == "models/video/rife413_flownet.bin", "balanced assets");
            var quality = RifeModels.Resolve(1, true);
            Check(quality.Key == "rife46" && quality.TimestepPlane && !quality.HalfResFlow && !quality.SupportsHalfResFlow, "quality spec ignores halfresflow and keeps plane in2");
            var half = RifeModels.Resolve(0, true);
            Check(half.HalfResFlow && half.ParamAsset == "models/video/rife413_halfresflow.param" && half.TimestepPlane, "halfres balanced spec");
        });

        Run("model.halfresflowTopologyAndOutputContract", () =>
        {
            string param = Asset(Path.Combine("models", "video", "rife413_halfresflow.param"));
            var g = ParamGraph.Parse(param);
            Check(g.HeaderLine0 == "7767517", "param magic");
            Check(g.HeaderCounts()[0] == g.Layers.Count.ToString(), $"header layer count {g.HeaderCounts()[0]} != {g.Layers.Count}");
            int blobCount = g.Layers.Sum(l => l.Tops.Length);
            Check(g.HeaderCounts()[1] == blobCount.ToString(), $"header blob count {g.HeaderCounts()[1]} != {blobCount}");
            AssertSingleConsumer(g, "halfresflow");
            Check(g.Consumers["in0"].Count == 1 && g.Consumers["in1"].Count == 1 && g.Consumers["in2"].Count == 1, "external inputs single consumer");
            Check(g.Consumers["in2"][0].Layer.Name == "splitncnn_2" && g.Consumers["in2"][0].Layer.Type == "Split", "half plane enters the flow graph directly");
            Check(!g.Layers.Any(l => l.Type == "Interp" && (l.Bottoms.Contains("in2") || l.Bottoms.Any(b => b.Contains("in2")))), "no Interp over in2");
            Check(g.Producers.TryGetValue("out0", out Layer? outProd) && outProd.Name == "add_92_full", "out0 produced by full-res blend");
            Check(!g.Consumers.ContainsKey("out0"), "out0 not consumed");
            var dangling = g.Producers.Keys.Where(b => !g.Consumers.ContainsKey(b)).ToArray();
            Check(dangling.Length == 1 && dangling[0] == "out0", $"out0 is the only net output, got [{string.Join(",", dangling)}]");
            var warps = g.Layers.Where(l => l.Type == "rife.Warp").ToList();
            Check(warps.Count == 14, $"warps {warps.Count} != 14");
            var fullWarps = warps.Where(w => w.Name.EndsWith("_full", StringComparison.Ordinal)).ToList();
            var halfWarps = warps.Where(w => !w.Name.EndsWith("_full", StringComparison.Ordinal)).ToList();
            Check(fullWarps.Count == 2 && halfWarps.Count == 12, $"warps full={fullWarps.Count} half={halfWarps.Count}");
            Check(fullWarps.Any(w => w.Name == "warp_90_full" && w.Bottoms.SequenceEqual(new[] { "6", "flow_0_2_full" })), "warp_90_full fullres inputs");
            Check(fullWarps.Any(w => w.Name == "warp_88_full" && w.Bottoms.SequenceEqual(new[] { "14", "flow_2_4_full" })), "warp_88_full fullres inputs");
            foreach (var w in halfWarps)
            {
                Check(!AncestorsReach(g, w.Bottoms[0], new HashSet<string> { "6", "14" }), $"half warp {w.Name} image reaches full-res copy");
                Check(w.Bottoms[0] is not ("6" or "14"), $"half warp {w.Name} direct full-res image");
            }
            // No dead layers: every layer reachable backwards from out0.
            var reachable = new HashSet<Layer>();
            var stack = new Stack<string>();
            stack.Push("out0");
            while (stack.Count > 0)
            {
                string b = stack.Pop();
                if (!g.Producers.TryGetValue(b, out Layer? p)) continue;
                if (!reachable.Add(p)) continue;
                foreach (string bottom in p.Bottoms) stack.Push(bottom);
            }
            var dead = g.Layers.Where(l => !reachable.Contains(l)).Select(l => l.Name).ToArray();
            Check(dead.Length == 0, $"dead layers: {string.Join(",", dead)}");
            // Scale checks in tail/head.
            Layer? down0 = g.Layers.FirstOrDefault(l => l.Name == "down_in0");
            Check(down0 != null && down0.Type == "Interp" && down0.Params.Contains("1=5.000000e-01"), "down_in0 half-res Interp");
            Layer? upMask = g.Layers.FirstOrDefault(l => l.Name == "up_mask");
            Check(upMask != null && upMask.Type == "Interp" && upMask.Bottoms.SequenceEqual(new[] { "365" }) && upMask.Params.Contains("1=2.000000e+00"), "up_mask x2");
            Check(g.Layers.Any(l => l.Name == "up_f02" && l.Params.Contains("1=2.000000e+00")) && g.Layers.Any(l => l.Name == "up_f24" && l.Params.Contains("1=2.000000e+00")), "flows upscaled x2");
            Check(g.Layers.Any(l => l.Name == "scale_f02" && l.Params.Contains("2=2.000000e+00")), "flow values scaled x2");
            // Output contract: exactly 3 channels via two full-res warps + mask blend (shape validated end-to-end on device).
            Check(g.Producers["flow_0_2_full"].Name == "scale_f02" && g.Producers["flow_2_4_full"].Name == "scale_f24", "full flows wired");
            Check(g.Layers.Count(l => l.Name == "split_mask_full") == 1 && g.Consumers["mask_up"].Count == 1, "mask split single fanout");
        });

        Run("settings.inferenceBackendTriStateAndLegacyMigration", () =>
        {
            prefs.Clear();
            UpscaleService.ResetCount = 0;
            RifeService.ResetCount = 0;
            // Legacy gpu_accelerate=true -> Auto (and migrated key persisted)
            prefs.Set("gpu_accelerate", true);
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Auto, "legacy true -> auto");
            Check(prefs.Get("inference_backend", -1) == 0, "migrated key persisted auto");
            // Legacy gpu_accelerate=false -> CPU
            prefs.Clear();
            prefs.Set("gpu_accelerate", false);
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Cpu, "legacy false -> cpu");
            Check(prefs.Get("inference_backend", -1) == 2, "migrated key persisted cpu");
            // Missing legacy keys -> Auto (old default GPU on)
            prefs.Clear();
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Auto, "no legacy keys -> auto");
            // Unknown persisted backend (future NPU=9) -> Auto, no crash
            prefs.Clear();
            prefs.Set("inference_backend", 9);
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Auto, "unknown backend -> auto");
            // New key wins over legacy key
            prefs.Clear();
            prefs.Set("inference_backend", 2);
            prefs.Set("gpu_accelerate", true);
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Cpu, "new key wins");
            // Setter roundtrip + resets both services only on change
            prefs.Clear();
            prefs.Set("inference_backend", 0);
            UpscaleService.ResetCount = 0;
            RifeService.ResetCount = 0;
            AppSettings.InferenceBackend = InferenceBackendMode.Gpu;
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Gpu, "set gpu");
            Check(UpscaleService.ResetCount == 1 && RifeService.ResetCount == 1, "set triggers resets");
            AppSettings.InferenceBackend = InferenceBackendMode.Gpu;
            Check(UpscaleService.ResetCount == 1 && RifeService.ResetCount == 1, "same value no reset");
            AppSettings.InferenceBackend = InferenceBackendMode.Cpu;
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Cpu, "set cpu");
            Check(UpscaleService.ResetCount == 2 && RifeService.ResetCount == 2, "set cpu resets");
            Check(!AppSettings.GpuAccelerate, "GpuAccelerate alias false in cpu");
            AppSettings.GpuAccelerate = true;
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Auto, "alias true -> auto");
            Check(AppSettings.InferenceBackendName(InferenceBackendMode.Auto) == "自动" && AppSettings.InferenceBackendName(InferenceBackendMode.Gpu) == "GPU" && AppSettings.InferenceBackendName(InferenceBackendMode.Cpu) == "CPU", "backend labels");
            // Halfresflow default false + setter triggers reset
            prefs.Clear();
            Check(!AppSettings.RifeHalfResFlow, "halfresflow default false");
            UpscaleService.ResetCount = 0;
            RifeService.ResetCount = 0;
            AppSettings.RifeHalfResFlow = true;
            Check(AppSettings.RifeHalfResFlow && RifeService.ResetCount == 1 && UpscaleService.ResetCount == 0, "halfres setter resets rife only");
            AppSettings.RifeHalfResFlow = false;
            Check(!AppSettings.RifeHalfResFlow && RifeService.ResetCount == 2, "halfres off resets");
            // ResetToDefaults removes new keys and restores Auto + halfres off
            prefs.Set("inference_backend", 2);
            prefs.Set("rife_halfres_flow", true);
            prefs.Set("gpu_accelerate", true);
            AppSettings.ResetToDefaults();
            Check(!prefs.ContainsKey("inference_backend") && !prefs.ContainsKey("rife_halfres_flow") && !prefs.ContainsKey("gpu_accelerate"), "reset clears keys");
            Check(AppSettings.InferenceBackend == InferenceBackendMode.Auto && !AppSettings.RifeHalfResFlow, "reset defaults");
            // Pure migration helper
            Check(AppSettings.MigrateLegacyGpuAccelerate(true) == InferenceBackendMode.Auto && AppSettings.MigrateLegacyGpuAccelerate(false) == InferenceBackendMode.Cpu, "migration helper");
        });

        Run("preferences.restoredTypesAndQualityReselection", () =>
        {
            prefs.Clear();
            prefs.Set("keep_screen_on", "true");
            prefs.Set("show_log_panel", false);
            prefs.Set("alh_tier", "bad");
            prefs.Set("interp_model", false);
            prefs.Set("rife_halfres_flow", "true");
            Check(AppSettings.KeepScreenOn && !AppSettings.ShowLogPanel &&
                AppSettings.AlhTier == 1 && AppSettings.RifeQualityIndex == 0,
                "wrong-type preferences must not block startup or discard valid settings");
            AppSettings.RifeQualityIndex = 2;
            Check(AppSettings.RifeQualityIndex == 2 && prefs.Get("rife_halfres_flow", false),
                "explicit quality selection must replace a restored value of the wrong type");
            AppSettings.RifeQualityIndex = 0;
            Check(!prefs.Get("rife_halfres_flow", true) && !AppSettings.ShowLogPanel,
                "switching back must persist without resetting other settings");
            prefs.Set("rife_halfres_flow", 1);
            AppSettings.RifeQualityIndex = 0;
            Check(!prefs.Get("rife_halfres_flow", true), "explicit default also repairs the stored type");
            prefs.Clear();
        });

        Run("preferences.singleQualityPickerAndTheme", () =>
        {
            prefs.Clear();
            Check(AppSettings.ThemeMode == AppThemeMode.System, "follow system by default");
            AppSettings.ThemeMode = AppThemeMode.Dark;
            Check(prefs.Get("theme_mode", -1) == 2 && AppSettings.ThemeMode == AppThemeMode.Dark, "manual dark saved");
            AppSettings.ThemeMode = AppThemeMode.Light;
            Check(prefs.Get("theme_mode", -1) == 1 && AppSettings.ThemeMode == AppThemeMode.Light, "manual light saved");
            prefs.Set("theme_mode", 9);
            Check(AppSettings.ThemeMode == AppThemeMode.System, "unknown theme safe fallback");
            prefs.Set("interp_engine", 2);
            prefs.Set("interp_model", -1);
            prefs.Set("interp_quality", 9);
            Check(AppSettings.InterpEngine == 0 && AppSettings.InterpModel == 0 &&
                AppSettings.InterpQuality == 0 && AppSettings.RifeQualityIndex == 0,
                "unknown saved model, engine and quality use valid defaults");
            prefs.Set("interp_quality", 1);
            prefs.Set("rife_halfres_flow", true);
            Check(AppSettings.RifeQualityIndex == 2, "old fast + half flow reflects actual flow path");
            AppSettings.InterpModel = 1;
            Check(AppSettings.RifeQualityIndex == 1, "4.6 uses whole-frame preference");
            AppSettings.RifeQualityIndex = 2;
            Check(AppSettings.RifeQualityIndex == 1, "4.6 rejects stale half selection");
            AppSettings.InterpModel = 0;
            Check(AppSettings.RifeQualityIndex == 2, "4.13 remembers half flow");
            AppSettings.RifeQualityIndex = 0;
            Check(!AppSettings.RifeHalfResFlow && AppSettings.InterpQuality == 0, "standard unsets half flow");
            AppSettings.RifeQualityIndex = 2;
            AppSettings.RifeQualityIndex = 1;
            Check(!AppSettings.RifeHalfResFlow && AppSettings.InterpQuality == 1, "fast unsets half flow");
            Check(RifePolicy.Plan(640,360,0,true) == RifePolicy.Plan(640,360,1,true), "flow overrides quality");
            Check(RifePolicy.Plan(640,360,1,false).W == 320 && RifePolicy.Plan(640,360,1,true).W == 640, "distinct active paths");
            AppSettings.ResetToDefaults();
            Check(AppSettings.RifeQualityIndex == 0 && AppSettings.ThemeMode == AppThemeMode.System, "reset modes");
        });

        Run("cache.ALHRIF3ReadWriteKeySelectionAndInvalidation", () =>
        {
            Check(RifeBackendCache.Header == "ALHRIF3" && RifeBackendCache.FileName == "rife_backend_cache.txt" && RifeBackendCache.MaxEntries == 11, "cache constants");
            Check(Math.Abs(RifeBackendCache.GpuSpeedupThreshold - 1.08) < 1e-12, "threshold 1.08");
            Check(!RifeBackendCache.ShouldPreferGpuBySpeed(107.0, 100.0), "1.07x -> CPU");
            Check(RifeBackendCache.ShouldPreferGpuBySpeed(108.0, 100.0), "1.08x -> GPU boundary");
            Check(RifeBackendCache.ShouldPreferGpuBySpeed(200.0, 100.0), "2.00x -> GPU");
            Check(!RifeBackendCache.ShouldPreferGpuBySpeed(100.0, 200.0), "GPU slower -> CPU");
            Check(!RifeBackendCache.ShouldPreferGpuBySpeed(0, 100) && !RifeBackendCache.ShouldPreferGpuBySpeed(100, 0), "zero -> CPU");
            Check(!RifeBackendCache.ShouldPreferGpuBySpeed(double.NaN, 100) && !RifeBackendCache.ShouldPreferGpuBySpeed(100, double.PositiveInfinity), "invalid -> CPU");

            string key = RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", true, "p:sha", "b:sha", "auto");
            Check(key.StartsWith("cache=ALHRIF3|"), "key header");
            foreach (string part in new[] { "app=1.0.1+52", "dev=dev", "soc=soc", "sdk=34/14", "abi=arm64-v8a", "ncnn=ncnn1:wtag1", "warp=warp1", "nvk=1", "model=rife413_lite", "halfresflow=1", "param=p:sha", "bin=b:sha", "mode=auto" })
                Check(key.Contains(part), $"key missing {part}");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife46", true, "p:sha", "b:sha", "auto"), "key changes with model");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", false, "p:sha", "b:sha", "auto"), "key changes with halfresflow");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", true, "p:sha", "b:sha", "gpu"), "key changes with mode");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag2", "warp1", "1", "rife413_lite", true, "p:sha", "b:sha", "auto"), "key changes with ncnn/warp tag");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp2", "1", "rife413_lite", true, "p:sha", "b:sha", "auto"), "key changes with warp lib");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", true, "p:sha2", "b:sha", "auto"), "key changes with param");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", true, "p:sha", "b:sha2", "auto"), "key changes with bin");
            Check(key != RifeBackendCache.BuildKey("1.0.1+52", "dev2", "soc", "34/14", "arm64-v8a", "ncnn1:wtag1", "warp1", "1", "rife413_lite", true, "p:sha", "b:sha", "auto"), "key changes with device");
            Check(RifeBackendCache.ModeName("weird") == "auto" && RifeBackendCache.ModeName("gpu") == "gpu" && RifeBackendCache.ModeName("cpu") == "cpu", "mode normalize");

            string line = RifeBackendCache.EncodeLine(key, true, false, 123.5, 45.25, "中文备注", "2026-12-21T00:00:00Z");
            Check(RifeBackendCache.TryDecodeLine(line, out var dec) && dec.Key == key && dec.UseGpu && !dec.GpuFp16 && dec.Note == "中文备注" && Math.Abs(dec.CpuMs - 123.5) < 1e-9 && Math.Abs(dec.GpuMs - 45.25) < 1e-9, "encode/decode roundtrip");
            string text = RifeBackendCache.UpsertEntry("", key, true, false, "中文备注", 123.5, 45.25, "t1");
            var loaded = RifeBackendCache.FindEntry(text, key);
            Check(loaded != null && loaded.UseGpu && !loaded.GpuFp16 && loaded.Note == "中文备注", "upsert/find");
            string overwritten = RifeBackendCache.UpsertEntry(text, key, false, true, "cpu", 50, 200, "t2");
            Check(RifeBackendCache.EnumerateValidRawLines(overwritten).Count() == 1, "overwrite no duplicate");
            var ov = RifeBackendCache.FindEntry(overwritten, key);
            Check(ov != null && !ov.UseGpu && ov.GpuFp16 && ov.Note == "cpu", "overwrite values");

            // max 11 entries, newest first, oldest dropped
            string many = RifeBackendCache.UpsertEntry("", "k0", false, true, "n", 1, 2, "t");
            for (int i = 1; i < 15; i++) many = RifeBackendCache.UpsertEntry(many, "k" + i, false, true, "n", 1, 2, "t");
            var raw = RifeBackendCache.EnumerateValidRawLines(many).ToList();
            Check(raw.Count == 11, $"max entries {raw.Count} != 11");
            Check(raw[0].Key == "k14" && raw[10].Key == "k4", "newest first / oldest dropped");
            Check(RifeBackendCache.FindEntry(many, "k0") == null && RifeBackendCache.FindEntry(many, "k14") != null, "dropped old key");

            // Corrupt file/header/lines
            Check(RifeBackendCache.FindEntry("ALHRIF2\n" + line, key) == null, "discard old benchmark format");
            Check(RifeBackendCache.FindEntry("BADHEADER\n" + line, key) == null, "bad header ignored");
            Check(RifeBackendCache.FindEntry("ALHRIF3\nnot-a-valid-line\n" + line, key) != null, "corrupt line skipped");
            Check(RifeBackendCache.FindEntry("", key) == null && RifeBackendCache.FindEntry(text, "") == null, "empty guards");

            // Invalidation keeps other keys
            string two = RifeBackendCache.UpsertEntry(many, "other", true, true, "gpu", 20, 10, "t");
            string removed = RifeBackendCache.RemoveEntry(two, "other");
            Check(RifeBackendCache.FindEntry(removed, "other") == null && RifeBackendCache.FindEntry(removed, key) == null && RifeBackendCache.FindEntry(removed, "k14") != null, "remove keeps others");

            // File IO + invalidation via temp file
            string tmpDir = Path.Combine(Path.GetTempPath(), "alh_rife_cache_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string path = Path.Combine(tmpDir, "rife_backend_cache.txt");
                Check(RifeBackendCache.LoadFile(path, key) == null, "missing file");
                Check(RifeBackendCache.SaveFile(path, key, false, true, "cpu-note", 88.5, 200.25, "2026-12-21T01:02:03Z"), "save file");
                Check(RifeBackendCache.SaveFile(path, "other-key", true, true, "gpu-note", 90, 20, "2026-12-21T01:02:04Z"), "save second");
                string read = File.ReadAllText(path, Encoding.UTF8);
                Check(read.StartsWith("ALHRIF3\n"), "file header line");
                var f1 = RifeBackendCache.LoadFile(path, key);
                var f2 = RifeBackendCache.LoadFile(path, "other-key");
                Check(f1 != null && !f1.UseGpu && f1.Note == "cpu-note" && Math.Abs(f1.CpuMs - 88.5) < 1e-9, "load first");
                Check(f2 != null && f2.UseGpu && f2.Note == "gpu-note", "load second");
                Check(RifeBackendCache.InvalidateFile(path, "other-key"), "invalidate existing");
                Check(RifeBackendCache.LoadFile(path, "other-key") == null && RifeBackendCache.LoadFile(path, key) != null, "invalidate only target");
                Check(!RifeBackendCache.InvalidateFile(path, "missing"), "invalidate missing returns false");
                Check(!File.Exists(path + ".tmp"), "tmp cleaned");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        });

        Run("policy.halfresflowPlanAndBudget", () =>
        {
            var off1080 = RifePolicy.Plan(1920, 1080, 0);
            Check(off1080.W == 960 && off1080.H == 540, $"default 1080p {off1080.W}x{off1080.H}");
            Check(RifePolicy.Plan(1920, 1080, 0, false) == off1080, "4-arg false equals legacy");
            var on1080 = RifePolicy.Plan(1920, 1080, 0, true);
            Check(on1080.W == 1920 && on1080.H == 1080, $"halfresflow 1080p {on1080.W}x{on1080.H}");
            long padded1080 = ((1920 + 63) & ~63L) * ((1080 + 63) & ~63L);
            long expectedBudget = 1920L * 1080 * 32 + (padded1080 / 4) * 2048 + (96L << 20);
            Check(on1080.Budget == expectedBudget, $"1080p budget {on1080.Budget} != {expectedBudget}");
            Check(on1080.Budget < off1080.Budget, "halfresflow budget lower than whole-image-shrink budget");
            Check(RifePolicy.ReleaseAfterJob(on1080.Budget), "1080p release policy");
            var onSquare = RifePolicy.Plan(2160, 2160, 0, true);
            Check(onSquare.W <= 1920 && onSquare.H <= 1920 && (long)onSquare.W * onSquare.H <= RifePolicy.HalfResFlowMaxPixels, "square fits 2.1MP/1920");
            Check(onSquare.W >= 1400 && onSquare.H >= 1400 && onSquare.W % 2 == 0 && onSquare.H % 2 == 0, $"square target {onSquare.W}x{onSquare.H}");
            Check(onSquare.W > RifePolicy.Plan(2160, 2160, 0).W, "halfresflow keeps more detail than legacy 720");
            var on4k = RifePolicy.Plan(3840, 2160, 0, true);
            Check(on4k.W == 1920 && on4k.H == 1080, $"4K halfresflow {on4k.W}x{on4k.H}");
            var onSmall = RifePolicy.Plan(320, 180, 0, true);
            Check(onSmall.W == 320 && onSmall.H == 180, $"small unchanged {onSmall.W}x{onSmall.H}");
            Check(onSmall.Budget > (60L << 20) && RifePolicy.Plan(320, 180, 0).W == 320, "small plan");
            var on8k = RifePolicy.Plan(7680, 4320, 0, true);
            Check(on8k.W == 1920 && on8k.H == 1080, $"8K halfresflow {on8k.W}x{on8k.H}");
            var random = new Random(20261221);
            for (int i = 0; i < 4000; i++)
            {
                int w = random.Next(32, 16385), h = random.Next(32, 16385);
                var plan = RifePolicy.Plan(w, h, i % 2, true);
                Check(plan.W <= w && plan.H <= h && plan.W >= 32 && plan.H >= 32, $"fuzz bounds {w}x{h}->{plan.W}x{plan.H}");
                Check(plan.W <= 1920 && plan.H <= 1920, $"fuzz side {w}x{h}->{plan.W}x{plan.H}");
                long area = (long)plan.W * plan.H;
                // 32-bit processes use a much smaller budget cap; skip area check only for that tiny branch.
                if (Environment.Is64BitProcess)
                    Check(area <= RifePolicy.HalfResFlowMaxPixels, $"fuzz area {w}x{h}->{plan.W}x{plan.H}");
                long padded = ((plan.W + 63L) & ~63L) * ((plan.H + 63L) & ~63L);
                Check(plan.Budget == (long)w * h * 32 + (padded / 4) * 2048 + (96L << 20), "fuzz budget formula");
            }
            // Default plane in2 quality model stays legacy Plan (used when halfResFlow requested on quality model it's forced off by RifeModels).
        });

        Run("standard.fullResolutionSynthesisAndTimePlanes", () =>
        {
            foreach (var (w, h) in new[] { (1080, 1080), (1920, 1080), (1080, 1920) })
            {
                Check(RifePolicy.PreferDetail(w,h,0, 4L << 30), $"standard detail {w}x{h}");
                var fast = RifePolicy.Plan(w, h, 1);
                var detail = RifePolicy.DetailPlan(w, h, 1);
                Check(RifePolicy.PreferDetail(w,h,1, 4L << 30) &&
                    detail.Budget <= fast.Budget && detail.W >= fast.W && detail.H >= fast.H &&
                    (detail.W > fast.W || detail.H > fast.H), "fast improves warp resolution within its original memory budget");
                Check(!RifePolicy.PreferDetail(w,h,1, 200L << 20), "low-memory fast fallback");
                Check(!RifePolicy.PreferDetail(w,h,0, 200L << 20), "respect constrained devices");
                var plan = RifePolicy.Plan(w,h,0,true);
                Check((plan.W,plan.H)==(w,h),"synthesis at native resolution");
            }
            Check(!RifePolicy.PreferDetail(640,360,0, 4L << 30), "native motion retained for small sources");
            Check(RifePolicy.TimestepSize(1088,1088,true)==(544,544) &&
                RifePolicy.TimestepSize(640,384,false)==(640,384), "in2 aligned with padded flow network");
            foreach(var model in new []{RifeModels.Quality, RifeModels.Balanced})
            {
                var half = model.WithHalfResFlow(true);
                Check(half.HalfResFlow && half.BinAsset==model.BinAsset && half.TimestepPlane, "reuse original weights");
                var g = ParamGraph.Parse(Asset(half.ParamAsset));
                var full = ParamGraph.Parse(Asset(model.ParamAsset));
                AssertSingleConsumer(g, model.Label);
                Check(g.Layers.Count.ToString() == g.HeaderCounts()[0] &&
                    g.Layers.Sum(l=>l.Tops.Length).ToString() == g.HeaderCounts()[1], "header");
                Check(g.Consumers["in2"].Single().Layer.Type == "Split", "no scalar broadcast");
                Check(g.Layers.Count(l=>l.Type=="rife.Warp" && l.Name.EndsWith("_full"))==2, "warp both original inputs");
                Check(g.Layers.Where(l=>l.Type.Contains("Convolution") || l.Type=="Deconvolution").Select(l=>l.Name)
                    .SequenceEqual(full.Layers.Where(l=>l.Type.Contains("Convolution") || l.Type=="Deconvolution").Select(l=>l.Name)),
                    "weight loading order unchanged");
                Check(g.Producers.Keys.Where(b=>!g.Consumers.ContainsKey(b)).SequenceEqual(new[]{"out0"}),"single output");
            }
        });
        Run("backend.transientFailureCooldown", () =>
        {
            var now = DateTime.UtcNow;
            var failed = new RifeBackendCache.Entry{SavedAt=now.ToString("o")};
            Check(!RifeBackendCache.RetryFailedProbe(failed, now.AddHours(1), false), "avoid probe storm");
            Check(RifeBackendCache.RetryFailedProbe(failed, now.AddDays(1), false), "auto retries bad result");
            Check(RifeBackendCache.RetryFailedProbe(failed, now, true), "explicit retry");
            failed.GpuMs=43;
            Check(!RifeBackendCache.RetryFailedProbe(failed, now.AddDays(1), false), "valid speed decision preserved");
        });

        Run("source.wiringAndLicenses", () =>
        {
            string Svc(string f) => File.ReadAllText(Path.Combine(_root, "ALHProMobile", "Services", f));
            string rife = Svc("RifeService.cs");
            Check(!rife.Contains("Use46"), "Use46 removed");
            Check(rife.Contains("RifeModels.Resolve"), "model spec table wired");
            Check(rife.Contains("useSharedPipelineCache: gpuFp16"), "fp32 retry isolated from fp16 pipeline cache");
            Check(rife.Contains("RifeBackendCache.LoadFile") && rife.Contains("RifeBackendCache.SaveFile") && rife.Contains("RifeBackendCache.InvalidateFile"), "ALHRIF3 cache wired");
            Check(rife.Contains("InvalidateActiveBackendCache()") && rife.Contains("RifeBackendCache.MaxEntries") == false, "invalidate on real-frame failure");
            Check(rife.Contains("ProbeSide = 320") && rife.Contains("RifeBackendCache.GpuSpeedupThreshold") && rife.Contains("GpuQualify.PreferGpu(cpuMsA, cpuMsB, gpuMs, gpuMsB,"), "two-round CPU/GPU comparison wired");
            Check(rife.Contains("QualifyGpu(") && rife.Contains("GetNcnn(ct, fullOnly: true)") && rife.Contains("RifePolicy.Next(_backend)") && rife.Contains("net.Dispose()"), "legacy retry chain preserved");
            Check(rife.Contains("TimestepPlane"), "wiring: TimestepPlane");
            Check(!rife.Contains("Use46"), "wiring: Use46 removed");
            Check(rife.Contains("spec.HalfResFlow"), "wiring: spec.HalfResFlow");
            Check(rife.Contains("RifePolicy.Plan(width, height, quality, halfResFlow)"), "wiring: RunCoreNcnn plan");
            Check(rife.Contains("PlanForRun(img0.Width, img0.Height)") && rife.Contains("RifePolicy.Plan(w, h, QualityWanted, CurrentSpec.HalfResFlow)"), "wiring: InterpCoreBits plan");
            Check(rife.Contains("ProbeInterp(ncnnNet, ct, spec.HalfResFlow)") && rife.Contains("int side = halfResFlow ? 64 : 32;"), "halfresflow probe uses 64x64 (inner 32x32 divisible by 32)");
            Check(rife.Contains("PadAlignFor(halfResFlow)") && rife.Contains("halfResFlow ? Math.Max(_padAlign, 64) : _padAlign") && rife.Contains("PadAlignFor(spec.HalfResFlow)"), "halfresflow input padded to 64 so inner half-res flow net gets multiples of 32");
            string cache = Svc("RifeBackendCache.cs");
            Check(cache.Contains("ALHRIF3") && cache.Contains("rife_backend_cache.txt") && cache.Contains("GpuSpeedupThreshold = 1.08"), "cache format constants");
            Check(Svc("NcnnPipelineCache.cs").Contains("NcnnNet.WarpBuildTag()") && Svc("NcnnPipelineCache.cs").Contains("libncnn.so") && Svc("NcnnPipelineCache.cs").Contains("librifewarp.so"), "pipeline cache fingerprint enhanced");
            Check(Svc("NcnnNet.cs").Contains("EnsureWarpLoadedForCache"), "warp load helper");
            string ui = File.ReadAllText(Path.Combine(_root, "flutter_ui", "lib", "main.dart"));
            Check(ui.Contains("['自动', 'GPU', 'CPU', 'NPU']") && ui.Contains("['RIFE', 'ALH Frame']") &&
                ui.Contains("if (prefs['rife'] == 0) '半分辨率光流'") && ui.Contains("THIRD_PARTY_NOTICES.md"), "Flutter backend, RIFE preset and license links");
            string settings = File.ReadAllText(Path.Combine(_root, "ALHProMobile", "Views", "SettingsPage.cs"));
            Check(settings.Contains("推理后端") && settings.Contains("\"自动\"") && settings.Contains("\"GPU\"") && settings.Contains("\"CPU\"") && settings.Contains("BackendPills_SelectionChanged"), "settings tri-state UI");
            Check(settings.Contains("TNTwise/rife-ncnn-vulkan") && settings.Contains("Practical-RIFE") && settings.Contains("nihui/rife-ncnn-vulkan"), "in-app license mentions RIFE MIT sources");
            string video = File.ReadAllText(Path.Combine(_root, "ALHProMobile", "Views", "VideoJobPageBase.cs"));
            Check(video.Contains("半分辨率光流") && video.Contains("AppSettings.RifeQualityIndex") && !video.Contains("_rifeHalfResCheck") && video.Contains("spec.RifeHalfResFlow"), "single RIFE quality picker with half flow");
            string models = Svc("VideoJobModels.cs");
            Check(models.Contains("RifeHalfResFlow") && models.Contains("videoOptions.RifeHalfResFlow"), "job spec snapshots halfresflow");
            Check(Svc("VideoService.cs").Contains("RifeService.BeginRun(opt.RifeModel, opt.RifeQuality, opt.RifeHalfResFlow, srcW, srcH)"), "VideoService BeginRun wiring");
            string notices = File.ReadAllText(Path.Combine(_root, "THIRD_PARTY_NOTICES.md"));
            Check(notices.Contains("TNTwise/rife-ncnn-vulkan") && notices.Contains("Practical-RIFE") && notices.Contains("Copyright (c) 2020 nihui") && notices.Contains("Copyright (c) 2021 hzwer") && notices.Contains("rife413_halfresflow.param"), "third party notices updated");
            foreach (string abi in new[] { "arm64-v8a", "armeabi-v7a", "x86_64" })
            {
                string so = Path.Combine(_root, "ALHProMobile", "Platforms", "Android", "libs", abi, "librifewarp.so");
                byte[] bytes = File.ReadAllBytes(so);
                string ascii = Encoding.ASCII.GetString(bytes);
                Check(bytes.Length > 4 && bytes[0] == 0x7f && bytes[1] == (byte)'E' && bytes[2] == (byte)'L' && bytes[3] == (byte)'F', $"{abi} ELF");
                Check(ascii.Contains("2026-12-21a C-core+C++layer(vulkan warp fp16+fp32)"), $"{abi} build tag");
                foreach (string exp in new[] { "rife_warp_register", "rife_warp_build_tag", "rife_warp_get_stats", "rife_warp_set_threads", "rife_warp_reset_stats", "rife_warp_run" })
                    Check(ascii.Contains(exp), $"{abi} missing export string {exp}");
            }
        });

        Console.WriteLine($"SUMMARY: {_passed}/{_passed + _failed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static string FindRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(Path.Combine(dir, "ALHProMobile", "Assets"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        throw new DirectoryNotFoundException("Pass the mobile repository root as the first argument.");
    }
}
