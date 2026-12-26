using ALHProMobile.Services;
using static ALHProMobile.Services.InferenceDevice;

internal static class InferenceHistoryTests
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("alh-history-");
        try
        {
            string path = Path.Combine(dir.FullName, "history.txt");
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            InferenceHistory Open() => new(() => path, () => now);
            string Key(string model = "M1", int w = 1920, int h = 1080, int gear = 2, int q = 1)
                => InferenceHistory.Key(model, w, h, gear, q);
            string key = Key();
            check(key.Length == 64 && key == Key(w: 1919) && key != Key("M2") &&
                  key != Key(w: 1080, h: 1920) && key != Key(gear: 1) && key != Key(q: 2) &&
                  key != Key(w: 1280) && Key(w: 0) == "", "inference history identity");
            var history = Open();
            var costs = new InferenceCosts(300, 130, 80);
            var padded = costs.ForInput(96, 96, 384, 0, 1);
            check(padded.Npu == 1280 && padded.Gpu == 130 &&
                  history.Begin(key, Npu, padded).Device == Gpu &&
                  history.Begin(key, Npu, padded with { Gpu = 0 }).Device == Cpu &&
                  history.Begin(key, Npu, costs.ForInput(384, 384, 384, 0, 1)).Device == Npu,
                  "account for NPU padding without enabling unqualified GPUs");
            check(costs.ForInput(95, 95, 384, 4, 8).Cpu == 300d * 104 * 104 / (95 * 95),
                  "aligned input includes prepadding");
            var start = new InferenceTiming(true, 1, 0);
            check(start.Accept(start, false, 4, 4) && !start.Accept(start, true, 4, 4) &&
                  !start.Accept(start, false, 2, 4) && !start.Accept(start, false, 0, 0) &&
                  !start.Accept(new(false, 1, 0), false, 4, 4) &&
                  !start.Accept(new(true, 2, 0), false, 4, 4) &&
                  !start.Accept(new(true, 1, 3), false, 4, 4),
                  "reject cancellation, reused tiles, throttling, background changes and pauses");
            Console.WriteLine("PASS measurement eligibility and fixed-shape cost");

            var slow = history.Begin(key, Npu, costs);
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, -1, 0 })
                slow.Observe(bad, 1000, 1000);
            slow.Observe(42, 0, 50);
            check(slow.Count == 0 && !history.Commit(slow), "reject damaged timings");
            foreach (double value in new[] { 280, 286, 285, 99999, 282 })
                slow.Observe(value / 2, 500, 1000);
            check(!File.Exists(path) && slow.Median() == 285 && history.Commit(slow),
                  "median of complete observations, persist only on success");
            history = Open();
            var trial = history.Begin(key, Npu, costs);
            check(trial.Device == Gpu && history.Begin(Key("M2"), Npu, costs).Device == Npu &&
                  history.Begin(key, Npu, costs with { Gpu = 0 }).Device == Npu,
                  "remember a slow backend across restart, respect GPU gate");
            for (int i = 0; i < 12; ++i) trial.Observe(i < 3 ? 20 : 272, 1000, 1000);
            check(trial.Median() == 272 && history.Commit(trial) &&
                  history.Begin(key, Npu, costs).Device == Npu, "small benefit cannot justify a switch");
            check(history.Clear() == 1 && !history.Commit(trial) && !File.Exists(path),
                  "clearing measurements invalidates in-flight writes");
            var cpu = new InferenceCosts(100, 140);
            for (int i = 0; i < 3; ++i)
            {
                var photo = history.Begin(key, Cpu, cpu);
                photo.Observe(800, 1000, 1000);
                check(photo.Device == Cpu && history.Commit(photo), "avoid switching on one slow photo");
            }
            check(history.Begin(key, Cpu, cpu).Device == Gpu, "adapt to repeated slow photos");
            var cold = Key("cold");
            check(history.Begin(cold, Cpu, new InferenceCosts(500, 100)).Device == Cpu,
                  "retain the validated choice when two probe rounds disagreed");
            foreach (int ms in new[] { 20000, 100, 100 })
            {
                var task = history.Begin(cold, Cpu, cpu);
                task.Observe(ms, 1000, 1000);
                check(history.Commit(task), "save cold photo");
            }
            check(history.Begin(cold, Cpu, cpu).Device == Cpu, "one cold photo must not poison future choices");
            now = now.AddDays(22);
            check(history.Begin(key, Cpu, cpu).Device == Cpu && Open().Begin(key, Cpu, cpu).Device == Cpu,
                  "stale timings no longer override probes");
            Console.WriteLine("PASS inference history restart, adaptation, hysteresis, expiry and reset");

            File.WriteAllText(path, $"ALH-PERF-1\n{key}0\t4\tNaN\t{now.Ticks}\n{key}0\t4\t999\t{now.Ticks + 1}\n");
            history = Open();
            check(history.Begin(key, Cpu, cpu).Device == Cpu, "ignore bad and future records");
            Parallel.For(0, 203, i =>
            {
                var attempt = history.Begin(Key("model-" + i), Cpu, cpu);
                attempt.Observe(100, 1000, 1000);
                check(history.Commit(attempt), "save different models");
            });
            check(File.ReadAllLines(path).Length == 193 && !File.Exists(path + ".tmp") &&
                  !File.ReadAllText(path).Contains("model-"), "bounded atomic anonymized history");
            string line = RifeBackendCache.EncodeLine("g", false, false, 5, 8, "CPU", "old");
            check(RifeBackendCache.TryDecodeLine(line, out var tested) && tested.GpuTested && !tested.GpuFp16 &&
                  RifeBackendCache.TryDecodeLine(line.Replace("\ttested", ""), out var old) && !old.GpuTested &&
                  !RifeBackendCache.TryDecodeLine(line.Replace("\t8\t", "\tNaN\t"), out _),
                  "only reuse the precision actually validated by RIFE");
            Console.WriteLine("PASS inference history bounds, corrupt records and RIFE precision migration");
        }
        finally { dir.Delete(recursive: true); }
    }
}
