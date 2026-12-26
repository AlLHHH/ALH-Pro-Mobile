#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ALHProMobile.Services;

internal enum InferenceDevice { Cpu, Gpu, Npu }

// Costs are ms per million useful input pixels. Zero means that the backend
// did not qualify. A timing record never grants permission to run a model.
internal readonly record struct InferenceCosts(double Cpu, double Gpu, double Npu = 0)
{
    internal double this[InferenceDevice device] => device switch
    {
        InferenceDevice.Cpu => Cpu,
        InferenceDevice.Gpu => Gpu,
        _ => Npu
    };

    // A fixed-shape NPU graph processes its entire padded square even for a
    // thumbnail. Dynamic ncnn graphs can use the smaller input in this case.
    internal InferenceCosts ForInput(int width, int height, int side, int pad, int align)
    {
        if (width <= 0 || height <= 0 || side <= 0 || Npu <= 0) return this;
        int step = Math.Max(1, align);
        long Extent(int n) => ((long)n + step - 1) / step * step + 2L * Math.Max(pad, 0);
        long w = Extent(width), h = Extent(height);
        if (w > side || h > side) return this;
        double pixels = (double)width * height;
        return new(Cpu * w * h / pixels, Gpu * w * h / pixels, Npu * side * side / pixels);
    }
}

internal readonly record struct InferenceTiming(bool Eligible, long BackgroundEpoch, long PausedMs)
{
    internal bool Accept(InferenceTiming end, bool cancelled, int calls, int expected) =>
        !cancelled && Eligible && this == end && expected > 0 && calls == expected;
}

// Keep observations private to the job until its output has been finalized.
// Use the median of a short rolling window to ignore an isolated stall.
internal sealed class InferenceTrial
{
    internal readonly string Key;
    internal readonly InferenceDevice Device;
    internal readonly int Generation;
    private readonly double[] window = new double[9];
    internal int Count { get; private set; }
    internal InferenceTrial(string key, InferenceDevice device, int generation)
        => (Key, Device, Generation) = (key, device, generation);

    internal void Observe(double ms, int width, int height)
    {
        if (width <= 0 || height <= 0 || !double.IsFinite(ms) || ms <= 0) return;
        double cost = ms * 1_000_000d / ((long)width * height);
        if (!InferenceHistory.Valid(cost)) return;
        window[Count++ % window.Length] = cost;
    }

    internal double Median()
    {
        if (Count == 0) return 0;
        Span<double> values = stackalloc double[9];
        values = values[..Math.Min(Count, window.Length)];
        window.AsSpan(0, values.Length).CopyTo(values);
        values.Sort();
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) * .5;
    }
}

internal sealed class InferenceHistory
{
    private const int Capacity = 192;
    private const string Header = "ALH-PERF-1";
    private readonly record struct Sample(int Count, double Rate, long UtcTicks);
    private readonly Dictionary<string, Sample> samples = new();
    private readonly object gate = new();
    private readonly Func<string> location;
    private readonly Func<DateTime> utcNow;
    private bool loaded;
    private int generation;

    internal InferenceHistory(Func<string> location, Func<DateTime>? utcNow = null)
    {
        this.location = location;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    internal static bool Valid(double rate) => double.IsFinite(rate) && rate > 0 && rate <= 1e10;
    internal static string Key(string modelAndDevice, int width, int height, int gear, int quality)
    {
        // Keep portrait/landscape and both axes separate. Never store a media
        // path, a frame, or the unabridged model/device fingerprint on disk.
        if (string.IsNullOrEmpty(modelAndDevice) || width <= 0 || height <= 0) return "";
        string tag = FormattableString.Invariant(
            $"{modelAndDevice}|w={(width - 1) / 64}|h={(height - 1) / 64}|gear={gear}|q={quality}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tag)));
    }

    private static bool Fresh(Sample s, long now) =>
        s.Count is > 0 and <= 64 && Valid(s.Rate) && s.UtcTicks > 0 &&
        s.UtcTicks <= now && now - s.UtcTicks <= TimeSpan.TicksPerDay * 21;

    private void Load(long now)
    {
        if (loaded) return;
        loaded = true;
        try
        {
            string path = location();
            if (!File.Exists(path) || new FileInfo(path).Length > 65536) return;
            using var reader = File.OpenText(path);
            if (reader.ReadLine() != Header) return;
            while (samples.Count < Capacity && reader.ReadLine() is { } line)
            {
                var p = line.Split('\t');
                if (p.Length != 4 || p[0].Length != 65 ||
                    !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
                    !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) ||
                    !long.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)) continue;
                var s = new Sample(count, rate, ticks);
                if (Fresh(s, now)) samples[p[0]] = s;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    internal InferenceTrial Begin(string key, InferenceDevice preferred, InferenceCosts costs)
    {
        lock (gate)
        {
            long now = utcNow().Ticks;
            Load(now);
            Sample Read(InferenceDevice id) =>
                samples.TryGetValue(key + (int)id, out var s) && Fresh(s, now) ? s : default;
            var primary = Read(preferred);
            // Preserve the two-round CPU/GPU decision until there are actual
            // measurements. Static NPU padding is knowable on the first job.
            if (primary.Count < 3 && preferred != InferenceDevice.Npu)
                return new InferenceTrial(key, preferred, generation);
            double baseline = primary.Count >= 3 ? primary.Rate : costs[preferred];
            double best = baseline;
            var choice = preferred;
            for (var id = InferenceDevice.Cpu; id <= InferenceDevice.Npu; ++id)
            {
                if (id == preferred || !Valid(costs[id]) || !Valid(baseline)) continue;
                var alternate = Read(id);
                // Trust two measured paths over probes. An untried challenger
                // must have a large margin to justify switching. Give a trial
                // three samples before treating a cold first run as definitive.
                double rate = alternate.Count >= 3 ? alternate.Rate : costs[id];
                double margin = primary.Count >= 3 && alternate.Count >= 3 ? .88 : .62;
                if (rate < baseline * margin && rate < best)
                {
                    best = rate;
                    choice = id;
                }
            }
            return new InferenceTrial(key, choice, generation);
        }
    }

    internal bool Commit(InferenceTrial trial)
    {
        double rate = trial.Median();
        if (trial.Key.Length != 64 || !Valid(rate)) return false;
        lock (gate)
        {
            if (trial.Generation != generation) return false;
            long now = utcNow().Ticks;
            string id = trial.Key + (int)trial.Device;
            int n = Math.Min(9, trial.Count);
            if (samples.TryGetValue(id, out var prev) && Fresh(prev, now))
            {
                // Bound the influence of a cold photo and let long runs adapt.
                double weight = n / (double)(Math.Min(6, prev.Count) + n);
                double prior = prev.Count < 3 ? Math.Min(prev.Rate, 3 * rate) : prev.Rate;
                rate = prior + weight * (Math.Clamp(rate, prior / 3, prior * 3) - prior);
                n = Math.Min(64, prev.Count + n);
            }
            samples[id] = new Sample(n, rate, now);
            if (samples.Count > Capacity)
                samples.Remove(samples.MinBy(row => row.Value.UtcTicks).Key);
            try
            {
                string path = location();
                using (var file = new StreamWriter(path + ".tmp", false, new UTF8Encoding(false)))
                {
                    file.WriteLine(Header);
                    foreach (var (name, s) in samples)
                        file.WriteLine(FormattableString.Invariant($"{name}\t{s.Count}\t{s.Rate:R}\t{s.UtcTicks}"));
                }
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return false;
            }
            return true;
        }
    }

    internal int Clear()
    {
        lock (gate)
        {
            ++generation;
            samples.Clear();
            loaded = true;
            try
            {
                string path = location();
                File.Delete(path + ".tmp");
                if (!File.Exists(path)) return 0;
                File.Delete(path);
                return 1;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return 0;
            }
        }
    }
}
