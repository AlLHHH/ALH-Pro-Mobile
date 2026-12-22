namespace ALHProMobile.Services;

// The original first batch is part of the smart detector's statistical
// contract. Only its compact features and decision bits survive priming.
internal sealed class StreamingDedup
{
    private readonly DedupEngineSession engine;
    private readonly List<DedupGrayFrame>? validation;
    private readonly int originalBatch;
    private bool[] prefix = Array.Empty<bool>();
    internal int ProbeCount { get; }
    internal int Seen => engine.TotalSeen;
    internal int Kept => engine.TotalKept;
    internal bool FullLuma => engine.NeedsFullLumaForMpDecimate;
    internal string Summary => engine.DecisionSummary;
    internal string Warning
    {
        get
        {
            if (validation == null) return engine.WarningMessage;
            return DedupAlgorithms.CheckManualContentFpsSadWarning(validation, out double mean)
                ? $"⚠ 档位校验:相邻内容帧平均差异 {mean:0.#}(较大)，该内容帧率可能把画面抽稀"
                : "";
        }
    }

    internal StreamingDedup(DedupConfig config, double fps, int originalBatch, DedupEngineSession? session = null)
    {
        engine = session ?? new DedupEngineSession(config, fps);
        this.originalBatch = originalBatch;
        if (config.Level == 2 && config.ManualAlgo == 0) validation = new(25);
        if (config.Level == 0) ProbeCount = originalBatch;
        else if (config.PhaseAlign && (config.Level == 1 || config.ManualAlgo == 0))
        {
            double step = config.Level == 1 ? DedupAlgorithms.AnimeDivisor(config.AnimeIndex)
                : fps / Math.Clamp(config.ManualContentFps, 1, Math.Max(2, fps));
            int st = (int)Math.Round(step);
            if (st >= 2 && Math.Abs(step - st) <= .35)
                ProbeCount = Math.Min(originalBatch, Math.Max(18, st * 10) + 1);
        }
    }

    internal void Prime(IReadOnlyList<DedupGrayFrame> gray, bool last, CancellationToken ct)
    {
        prefix = new bool[gray.Count];
        foreach (int i in engine.FilterBatch(gray.Count, 0, last, i => gray[i], (_, _) => ct.ThrowIfCancellationRequested()))
        {
            prefix[i] = true;
            if (validation is {Count: <25}) validation.Add(gray[i]);
        }
    }

    internal bool Keep(int index, bool last, Func<DedupGrayFrame> read)
    {
        if (index < prefix.Length) return prefix[index];
        if (index != engine.TotalSeen) throw new InvalidOperationException("去重帧序号不连续");
        bool keep = engine.FilterBatch(1, index, last, _ => read()).Count != 0;
        if (keep && validation is {Count: <25} && index < originalBatch) validation.Add(read());
        return keep;
    }
}
