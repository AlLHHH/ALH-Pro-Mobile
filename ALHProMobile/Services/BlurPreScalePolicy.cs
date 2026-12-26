using System;
using System.Buffers;
using System.Globalization;

namespace ALHProMobile.Services;

/// <summary>
/// 模糊/过采样修复模式（纯策略，不依赖 Android / Skia）。
/// </summary>
public enum BlurRepairMode
{
    /// <summary>默认智能检测：按边缘宽度选择修复比例。</summary>
    Auto = 0,

    /// <summary>旧偏好占位，读取时归一为 Auto。</summary>
    Fix1x = 1,

    /// <summary>关闭：原样按当前所选倍率直接超分。</summary>
    Off = 2,
    Fixed50 = 3,
    Fixed25 = 4,
    Fixed75 = 5,
}

public enum BlurSeverity
{
    None = 0,
    Mild = 1,
    Blurry = 2,
}

public enum BlurModelKind
{
    General = 0,
    Anime = 1,
    Lsdir = 2,
    RealCugan = 3,
    Other = 4,
}

/// <summary>
/// 模糊先缩后放决策结果（含单步/两步法规划）。
/// 尺寸约定：PreScale/PreScaleInput* 为 Step1 预缩与模型输入尺寸；Step1Model* 为模型 4× 原始输出尺寸；
/// Step1Output* 为修清后的中间图尺寸（原尺寸或 2× 单步目标）；Step2Enabled 时再二次超分到 OutputWidth/Height。
/// OutputWidth/Height 为受 App 4096 长边与 160MiB/4 像素预算保护后的最终输出尺寸；DesiredOutput* 为未封顶请求尺寸。
/// </summary>
public sealed class BlurPreScalePlan
{
    public bool ApplyPreScale { get; init; }
    public bool UsesTwoStep { get; init; }
    public bool TwoStep => UsesTwoStep;
    public bool Step2Enabled { get; init; }

    /// <summary>Step1 预缩倍率</summary>
    public double PreScale { get; init; } = 1.0;
    /// <summary>Step1 预缩后的模型输入尺寸</summary>
    public int PreScaleInputWidth { get; init; }
    public int PreScaleInputHeight { get; init; }
    /// <summary>Step1 模型原生 4× 输出尺寸（= PreScaleInput*4）</summary>
    public int Step1ModelWidth { get; init; }
    public int Step1ModelHeight { get; init; }
    /// <summary>Step1 修清后的中间图尺寸（原尺寸或 2× 单步最终尺寸）</summary>
    public int Step1OutputWidth { get; init; }
    public int Step1OutputHeight { get; init; }
    /// <summary>Step1 模型 4× 输出与 Step1Output 尺寸是否不同（需要一次轻量高质量缩放）</summary>
    public bool Step1NeedsResize { get; init; }

    /// <summary>Step2 相对清晰原尺寸的二次超分倍率（3/4；未启用为 0）</summary>
    public double Step2Scale { get; init; }

    public int OutputWidth { get; init; }
    public int OutputHeight { get; init; }
    public int DesiredOutputWidth { get; init; }
    public int DesiredOutputHeight { get; init; }
    public bool OutputCapped { get; init; }
    public double RequestedScale { get; init; }
    public double OutputScale { get; init; }
    public double EdgeWidthPx { get; init; }
    public BlurSeverity Severity { get; init; }
    public BlurRepairMode Mode { get; init; }
    public bool SuggestPreScale { get; init; }
    public double SuggestedPreScale { get; init; } = 1.0;
    public BlurRepairMode SuggestedMode { get; init; } = BlurRepairMode.Auto;
    public string Message { get; init; } = "";
    public string ModelAdvice { get; init; } = "";
}

/// <summary>
/// 过采样糊图检测与“先缩后放/两步法”策略核心。纯 .NET 实现，可直接并入 ALHProMobile/Services/。
/// 算法口径与离线校准（Python/OpenCV）一致：
///   1) 仅取灰度（调用方先转 8bit 灰度），长边 > 1024 时双线性降采样到长边 ≤1024 计算，结果按比例换算回原图像素；
///   2) Sobel 3×3 梯度幅值 gm、Laplacian ksize=3 核 [[2,0,2],[0,-8,0],[2,0,2]] 绝对值；
///   3) 取 gm 前 3%（P97）强边缘，σ=1 高斯平滑后，E = median(平滑 gm / max(平滑 |lap|, eps))；
///   4) 纯色/线性渐变等无有效边缘图像返回 0（不参与糊图判定）。
/// 校准值（原图尺度）：高清参考 ~1.7–3.0px；360p σ1+JPEG ~3.1–3.5px；200px 细节 ~4.2px；
/// 2× 拉糊中度退化 ~5.3px；主人 1256×1252 严重拉糊 ~13px（长边缩放预览口径；原图全分辨率口径 8.6px）。
/// </summary>
public static class BlurPreScalePolicy
{
    // Retired Fix1x=1 migrates to Auto. These values are also used by the Flutter bridge.
    public static BlurRepairMode FromPreference(int value) =>
        value is >= 2 and <= 5 ? (BlurRepairMode)value : BlurRepairMode.Auto;
    private static readonly BlurRepairMode[] Pills = {
        BlurRepairMode.Auto, BlurRepairMode.Fixed25, BlurRepairMode.Fixed50, BlurRepairMode.Fixed75, BlurRepairMode.Off
    };
    public static BlurRepairMode FromPill(int index) =>
        (uint)index < Pills.Length ? Pills[index] : BlurRepairMode.Auto;
    public static int ToPill(int value) => Array.IndexOf(Pills, FromPreference(value));

    public const int MaxPreviewSide = 1024;
    public const double ModelNativeScale = 4.0;
    public const double BlurryEdgeThresholdPx = 6.0;
    public const double MildEdgeThresholdPx = 3.1;
    public const int MinOriginalShortSideForAuto = 128;
    public const int MinPostPreScaleShortSideForAuto = 96;

    /// <summary>与 App UpscaleService.MaxOutputSide 对齐的输出长边安全上限</summary>
    public const int MaxOutputSide = 4096;
    /// <summary>与 App ComposeBudgetBytes=160MiB 对齐的 BGRA 画布像素上限（160MiB / 4）</summary>
    public const long MaxOutputPixels = 41_943_040L;

    private const int PreviewRadius = 3;
    private const int GmHistogramBins = 4096;
    private const float GmHistogramScale = GmHistogramBins / 1500f;
    private static readonly float[] Gaussian7Sigma1 =
    {
        0.00443305f, 0.05400558f, 0.24203623f, 0.39905028f, 0.24203623f, 0.05400558f, 0.00443305f
    };
    private static readonly float[] Kernel7x7 = BuildKernel7x7();

    private static float[] BuildKernel7x7()
    {
        var k = new float[49];
        for (int y = 0; y < 7; y++)
        {
            for (int x = 0; x < 7; x++)
                k[y * 7 + x] = Gaussian7Sigma1[y] * Gaussian7Sigma1[x];
        }
        return k;
    }

    /// <summary>
    /// 计算输入灰度的有效边缘模糊宽度 E（像素，换算回原图尺度）。无有效边缘/非法输入返回 0。
    /// 长边 ≤1024 时全分辨率计算；大图用双线性预览后按比例换算，1080p 单图在 Release 下目标 &lt;15ms。
    /// </summary>
    public static double EstimateBlurWidth(byte[]? gray, int width, int height)
    {
        if (gray == null || width <= 0 || height <= 0)
            return 0.0;
        if (width > 65535 || height > 65535)
            return 0.0;
        long expected = (long)width * (long)height;
        if (expected <= 0 || gray.Length < expected)
            return 0.0;

        int pw = width;
        int ph = height;
        int maxSide = Math.Max(width, height);
        if (maxSide > MaxPreviewSide)
        {
            double s = (double)MaxPreviewSide / maxSide;
            pw = Math.Max(1, (int)Math.Round(width * s));
            ph = Math.Max(1, (int)Math.Round(height * s));
            if (pw > MaxPreviewSide) pw = MaxPreviewSide;
            if (ph > MaxPreviewSide) ph = MaxPreviewSide;
        }

        int n = checked(pw * ph);
        int paddedStride = pw + PreviewRadius * 2;
        int paddedHeight = ph + PreviewRadius * 2;
        int paddedLen = checked(paddedStride * paddedHeight);

        float[]? src = null;
        float[]? pad = null;
        float[]? tmpPad = null;
        float[]? gm = null;
        float[]? lapAbs = null;
        float[]? ratios = null;
        int[]? hist = null;
        int[]? xMap = null;
        int[]? yMap = null;
        try
        {
            src = ArrayPool<float>.Shared.Rent(n);
            pad = ArrayPool<float>.Shared.Rent(paddedLen);
            tmpPad = ArrayPool<float>.Shared.Rent(paddedLen);
            gm = ArrayPool<float>.Shared.Rent(n);
            lapAbs = ArrayPool<float>.Shared.Rent(n);
            hist = ArrayPool<int>.Shared.Rent(GmHistogramBins);
            xMap = ArrayPool<int>.Shared.Rent(paddedStride);
            yMap = ArrayPool<int>.Shared.Rent(paddedHeight);
            for (int x = 0; x < paddedStride; x++)
                xMap[x] = Reflect101(x - PreviewRadius, pw);
            for (int y = 0; y < paddedHeight; y++)
                yMap[y] = Reflect101(y - PreviewRadius, ph);

            // 1) build preview (bilinear center-aligned when downscaling)
            if (pw == width && ph == height)
            {
                for (int i = 0; i < n; i++)
                    src[i] = gray[i];
            }
            else
            {
                double scaleX = (double)width / pw;
                double scaleY = (double)height / ph;
                Span<int> x0s = stackalloc int[pw];
                Span<int> x1s = stackalloc int[pw];
                Span<float> txs = stackalloc float[pw];
                for (int x = 0; x < pw; x++)
                {
                    double fx = (x + 0.5) * scaleX - 0.5;
                    if (fx < 0) fx = 0;
                    if (fx > width - 1) fx = width - 1;
                    int x0 = (int)fx;
                    int x1 = x0 + 1 < width ? x0 + 1 : x0;
                    x0s[x] = x0;
                    x1s[x] = x1;
                    txs[x] = (float)(fx - x0);
                }
                for (int y = 0; y < ph; y++)
                {
                    double fy = (y + 0.5) * scaleY - 0.5;
                    if (fy < 0) fy = 0;
                    if (fy > height - 1) fy = height - 1;
                    int y0 = (int)fy;
                    int y1 = y0 + 1 < height ? y0 + 1 : y0;
                    float ty = (float)(fy - y0);
                    int row0 = y0 * width;
                    int row1 = y1 * width;
                    int dstRow = y * pw;
                    for (int x = 0; x < pw; x++)
                    {
                        int x0 = x0s[x];
                        int x1 = x1s[x];
                        float tx = txs[x];
                        float v00 = gray[row0 + x0];
                        float v10 = gray[row0 + x1];
                        float v01 = gray[row1 + x0];
                        float v11 = gray[row1 + x1];
                        float top = v00 + (v10 - v00) * tx;
                        float bot = v01 + (v11 - v01) * tx;
                        src[dstRow + x] = top + (bot - top) * ty;
                    }
                }
            }

            // 2) fill padded preview with reflect101 (matches OpenCV BORDER_REFLECT_101)
            FillPaddedMapped(src, pw, ph, pad!, paddedStride, xMap!, yMap!);

            // 3) Sobel + Laplacian ksize=3 on preview; build gm histogram inline for P97
            Array.Clear(hist!, 0, GmHistogramBins);
            float maxGm = 0f;
            int r = PreviewRadius;
            int ps = paddedStride;
            for (int y = 0; y < ph; y++)
            {
                int basePad = (y + r) * ps + r;
                int baseOut = y * pw;
                for (int x = 0; x < pw; x++)
                {
                    int c = basePad + x;
                    float nw = pad![c - ps - 1];
                    float nn = pad[c - ps];
                    float ne = pad[c - ps + 1];
                    float ww = pad[c - 1];
                    float cc = pad[c];
                    float ee = pad[c + 1];
                    float sw = pad[c + ps - 1];
                    float ss = pad[c + ps];
                    float se = pad[c + ps + 1];
                    float gx = (ne + 2f * ee + se) - (nw + 2f * ww + sw);
                    float gy = (sw + 2f * ss + se) - (nw + 2f * nn + ne);
                    float m = MathF.Sqrt(gx * gx + gy * gy);
                    float l = MathF.Abs(2f * (nw + ne + sw + se) - 8f * cc);
                    int idx = baseOut + x;
                    gm![idx] = m;
                    lapAbs![idx] = l;
                    if (m > maxGm) maxGm = m;
                    int b = (int)(m * GmHistogramScale);
                    if (b < 0) b = 0;
                    else if (b >= GmHistogramBins) b = GmHistogramBins - 1;
                    hist![b]++;
                }
            }

            if (maxGm < 8f)
                return 0.0;

            long total = n;
            long targetRank = (long)Math.Floor(total * 0.97);
            long cumulative = 0;
            int p97Bin = 0;
            for (int b = 0; b < GmHistogramBins; b++)
            {
                cumulative += hist[b];
                if (cumulative > targetRank)
                {
                    p97Bin = b;
                    break;
                }
            }
            float threshold = p97Bin / GmHistogramScale;
            // Sparse text and line art can have a zero P97. Still require real contrast.
            if (threshold < 8f)
                threshold = Math.Max(8f, maxGm * 0.4f);

            // 4) gaussian smooth gm and |lap| only at P97 strong-edge mask pixels (7x7 sigma=1 kernel)
            FillPaddedMapped(gm!, pw, ph, pad!, paddedStride, xMap!, yMap!);
            FillPaddedMapped(lapAbs!, pw, ph, tmpPad!, paddedStride, xMap!, yMap!);
            float[] k7 = Kernel7x7;
            ratios = ArrayPool<float>.Shared.Rent(n);
            int count = 0;
            for (int y = 0; y < ph; y++)
            {
                int row = y * pw;
                int basePad = (y + r) * ps + r;
                for (int x = 0; x < pw; x++)
                {
                    if (gm![row + x] <= threshold)
                        continue;
                    int c = basePad + x;
                    float gmS = 0f;
                    float lapS = 0f;
                    int kk = 0;
                    for (int dy = -3; dy <= 3; dy++)
                    {
                        int pr = c + dy * ps - 3;
                        for (int dx = 0; dx < 7; dx++)
                        {
                            float wgt = k7[kk++];
                            gmS += pad![pr + dx] * wgt;
                            lapS += tmpPad![pr + dx] * wgt;
                        }
                    }
                    float d = lapS < 0.001f ? 0.001f : lapS;
                    float ratio = gmS / d;
                    if (ratio > 64f) ratio = 64f;
                    ratios[count++] = ratio;
                }
            }
            if (count < 16)
                return 0.0;

            Array.Sort(ratios, 0, count);
            float median = (count & 1) == 1
                ? ratios[count >> 1]
                : 0.5f * (ratios[(count >> 1) - 1] + ratios[count >> 1]);

            double scaleBack = (double)Math.Max(width, height) / Math.Max(pw, ph);
            // Do not mistake a high-resolution sharp edge for defocus solely due to preview scaling.
            double result = median * Math.Min(scaleBack, 1.875);
            if (double.IsNaN(result) || double.IsInfinity(result) || result < 0.0)
                return 0.0;
            return Math.Min(result, 64.0);
        }
        finally
        {
            if (src != null) ArrayPool<float>.Shared.Return(src);
            if (pad != null) ArrayPool<float>.Shared.Return(pad);
            if (tmpPad != null) ArrayPool<float>.Shared.Return(tmpPad);
            if (gm != null) ArrayPool<float>.Shared.Return(gm);
            if (lapAbs != null) ArrayPool<float>.Shared.Return(lapAbs);
            if (ratios != null) ArrayPool<float>.Shared.Return(ratios);
            if (hist != null) ArrayPool<int>.Shared.Return(hist);
            if (xMap != null) ArrayPool<int>.Shared.Return(xMap);
            if (yMap != null) ArrayPool<int>.Shared.Return(yMap);
        }
    }

    private static int Reflect101(int i, int n)
    {
        if (n <= 1) return 0;
        int period = 2 * (n - 1);
        int m = i % period;
        if (m < 0) m += period;
        if (m >= n) m = period - m;
        return m;
    }

    private static void FillPaddedMapped(float[] src, int pw, int ph, float[] pad, int ps, int[] xMap, int[] yMap)
    {
        int r = PreviewRadius;
        int hp = ph + r * 2;
        for (int y = 0; y < hp; y++)
        {
            int srcRow = yMap[y] * pw;
            int dstRow = y * ps;
            for (int x = 0; x < ps; x++)
                pad[dstRow + x] = src[srcRow + xMap[x]];
        }
    }

    /// <summary>
    /// 输出安全保护：先按 4096 长边等比封顶，再按 160MiB/4 的像素预算封顶（与 App EffectiveScale/ComposeBudget 对齐）。
    /// 返回最终尺寸、未封顶请求尺寸与是否发生封顶。
    /// </summary>
    private static (int w, int h, int desiredW, int desiredH, bool capped) FitOutputSize(int srcW, int srcH, double scale, bool direct = false)
    {
        var rounding = direct ? MidpointRounding.ToEven : MidpointRounding.AwayFromZero;
        int dw = Math.Max(1, (int)Math.Round(srcW * scale, rounding));
        int dh = Math.Max(1, (int)Math.Round(srcH * scale, rounding));
        int ow = dw;
        int oh = dh;
        if (direct)
        {
            // The direct renderer multiplies each original axis by the capped
            // scale and rounds once. Pre-scaled repair uses its own fitted canvas.
            double fitted = Math.Min(scale, (double)MaxOutputSide / Math.Max(srcW, srcH));
            ow = Math.Max(1, (int)Math.Round(srcW * fitted));
            oh = Math.Max(1, (int)Math.Round(srcH * fitted));
        }
        else if (Math.Max(ow, oh) > MaxOutputSide)
        {
            if (ow >= oh)
            {
                oh = Math.Max(1, (int)Math.Floor((double)oh * MaxOutputSide / ow));
                ow = MaxOutputSide;
            }
            else
            {
                ow = Math.Max(1, (int)Math.Floor((double)ow * MaxOutputSide / oh));
                oh = MaxOutputSide;
            }
        }
        if ((long)ow * (long)oh > MaxOutputPixels)
        {
            double f = Math.Sqrt((double)MaxOutputPixels / ((double)ow * (double)oh));
            ow = Math.Max(1, (int)Math.Floor(ow * f));
            oh = Math.Max(1, (int)Math.Floor(oh * f));
        }
        bool capped = ow != dw || oh != dh;
        return (ow, oh, dw, dh, capped);
    }

    // Boost edge contrast on the smaller input rather than sharpening the AI output.
    // A 5-tap binomial kernel approximates a one-pixel Gaussian. Only change luma,
    // ignore the noise floor and limit overshoot on already high-contrast edges.
    internal static void RestoreLuma(Span<byte> bgra, int stride, int w, int h,
        ReadOnlySpan<byte> gray, System.Threading.CancellationToken ct)
    {
        if (w < 5 || h < 5) return;
        if (stride < checked(w * 4) || gray.Length < checked(w * h) || bgra.Length < checked(stride * h))
            throw new ArgumentException("无效的修复画面尺寸");
        var rows = new int[checked(w * 5)];
        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            int row = y % 5 * w, off = y * w;
            for (int x = 2; x < w - 2; x++)
            {
                int k = off + x;
                rows[row + x] = gray[k-2] + 4 * gray[k-1] + 6 * gray[k] + 4 * gray[k+1] + gray[k+2];
            }
            if (y < 4) continue;
            int a = (y-4)%5*w, b = (y-3)%5*w, c = (y-2)%5*w, d = (y-1)%5*w;
            for (int x = 2; x < w - 2; x++)
            {
                int mean = (rows[a+x] + 4*rows[b+x] + 6*rows[c+x] + 4*rows[d+x] + rows[row+x] + 128) >> 8;
                int diff = gray[(y-2)*w+x] - mean;
                int strength = Math.Abs(diff);
                if (strength <= 1 || strength >= 48) continue;
                int delta = Math.Sign(diff) * Math.Min(Math.Min(12, (strength-1)*3/4), (48-strength)/2);
                int p = (y-2)*stride + 4*x;
                for (int channel = p; channel < p+3; channel++)
                    bgra[channel] = (byte)Math.Clamp(bgra[channel] + delta, 0, 255);
            }
        }
    }

    /// <summary>预缩尺寸向下取整（例如 690×0.25=172.5→172，与主人举例 690→172 一致）。</summary>
    private static int PreScaleDimension(int value, double scale)
        => Math.Max(1, (int)Math.Floor(value * scale + 1e-9));

    /// <summary>Pre-scale affects the input to the model only. Always size the final canvas from the source.</summary>
    public static BlurPreScalePlan Plan(int srcW, int srcH, double requestedScale, BlurRepairMode mode, double edgeWidth)
    {
        mode = FromPreference((int)mode);
        double e = (double.IsNaN(edgeWidth) || double.IsInfinity(edgeWidth) || edgeWidth < 0.0) ? 0.0 : edgeWidth;
        double req = (double.IsNaN(requestedScale) || double.IsInfinity(requestedScale) || requestedScale < 1.0)
            ? ModelNativeScale
            : Math.Min(requestedScale, ModelNativeScale);

        if (srcW <= 0 || srcH <= 0)
        {
            return new BlurPreScalePlan
            {
                ApplyPreScale = false,
                PreScale = 1.0,
                OutputWidth = 0,
                OutputHeight = 0,
                DesiredOutputWidth = 0,
                DesiredOutputHeight = 0,
                RequestedScale = req,
                OutputScale = req,
                EdgeWidthPx = e,
                Severity = BlurSeverity.None,
                Mode = mode,
                Message = "图片尺寸无效，无法规划超分。",
                ModelAdvice = "",
            };
        }

        BlurSeverity severity = e >= BlurryEdgeThresholdPx ? BlurSeverity.Blurry
            : e >= MildEdgeThresholdPx ? BlurSeverity.Mild
            : BlurSeverity.None;

        int minSide = Math.Min(srcW, srcH);
        string modelAdvice = severity == BlurSeverity.None
            ? ""
            : "检测到画面糊/过采样：建议使用「通用 general-x4v3」或「高清修复 (Real-CUGAN up4x-denoise3x)」；如当前为「细节 LSDIR CompactR3」请切换，避免过锐锯齿。";

        // 无先缩的通用输出（仍遵守 App 4096/内存安全上限）
        BlurPreScalePlan BuildDirect(string message, bool suggestPreScale = false, double suggestedPre = 1.0, BlurRepairMode suggestedMode = BlurRepairMode.Auto)
        {
            var fit = FitOutputSize(srcW, srcH, req, direct: true);
            return new BlurPreScalePlan
            {
                ApplyPreScale = false,
                UsesTwoStep = false,
                Step2Enabled = false,
                PreScale = 1.0,
                PreScaleInputWidth = srcW,
                PreScaleInputHeight = srcH,
                OutputWidth = fit.w,
                OutputHeight = fit.h,
                DesiredOutputWidth = fit.desiredW,
                DesiredOutputHeight = fit.desiredH,
                OutputCapped = fit.capped,
                RequestedScale = req,
                OutputScale = (double)fit.w / srcW,
                EdgeWidthPx = e,
                Severity = severity,
                Mode = mode,
                SuggestPreScale = suggestPreScale,
                SuggestedPreScale = suggestedPre,
                SuggestedMode = suggestedMode,
                Message = message + (fit.capped
                    ? $"（请求 {fit.desiredW}×{fit.desiredH}，受 App 4096 长边/内存预算保护，实际按 {fit.w}×{fit.h} 输出）"
                    : ""),
                ModelAdvice = modelAdvice,
            };
        }

        if (mode == BlurRepairMode.Off)
        {
            return BuildDirect($"已关闭「糊图修复」，按当前 {req.ToString("0.##", CultureInfo.InvariantCulture)}× 直接超分");
        }

        bool auto = mode == BlurRepairMode.Auto;
        if (auto && severity == BlurSeverity.None)
            return BuildDirect(e == 0 ? "未检测到有效边缘，直接超分" : "画面清晰，直接超分");
        if (auto && (minSide < MinOriginalShortSideForAuto || Math.Max(srcW, srcH) > 6L * minSide))
            return BuildDirect("短边过小或长宽比过大，不自动先缩");
        if (minSide < 16)
            return BuildDirect("短边不足 16 像素，直接超分");

        // Gradual reduction avoids throwing away fine texture at a threshold crossing.
        // Keep at least 96 samples on the short axis for automatic repair.
        double pre = mode switch
        {
            BlurRepairMode.Fixed25 => 0.25,
            BlurRepairMode.Fixed50 => 0.5,
            BlurRepairMode.Fixed75 => 0.75,
            _ => Math.Max((double)MinPostPreScaleShortSideForAuto / minSide,
                          Math.Clamp((2.5 + Math.Clamp(5 - e, 0, 1) * 0.14) / e,
                              req <= 2.01 ? Math.Clamp(0.5 - (e - 7) * 0.06, 0.25, 0.5) : 0.25, 0.92))
        };
        int w = PreScaleDimension(srcW, pre);
        int h = PreScaleDimension(srcH, pre);
        var target = FitOutputSize(srcW, srcH, req);
        // Directly render to the final size when a single 4× pass covers it.
        // A second AI pass is only needed when the requested size exceeds that coverage.
        bool twice = Math.Max(target.w / (double)srcW, target.h / (double)srcH) > pre * ModelNativeScale + 0.002;
        int midW = twice ? srcW : target.w;
        int midH = twice ? srcH : target.h;
        return new BlurPreScalePlan
        {
            ApplyPreScale = true, UsesTwoStep = twice, Step2Enabled = twice,
            PreScale = pre, PreScaleInputWidth = w, PreScaleInputHeight = h,
            Step1ModelWidth = checked(w * 4), Step1ModelHeight = checked(h * 4),
            Step1OutputWidth = midW, Step1OutputHeight = midH,
            Step1NeedsResize = w * 4 != midW || h * 4 != midH,
            Step2Scale = twice ? req : 0,
            OutputWidth = target.w, OutputHeight = target.h,
            DesiredOutputWidth = target.desiredW, DesiredOutputHeight = target.desiredH,
            OutputCapped = target.capped, RequestedScale = req, OutputScale = (double)target.w / srcW,
            EdgeWidthPx = e, Severity = severity, Mode = mode, ModelAdvice = modelAdvice,
            Message = $"{(auto ? "自动修复" : "固定缩放")} · {pre:0.##}× 预缩至 {w}×{h} · {(twice ? "两步" : "单步")}输出 {target.w}×{target.h}"
        };
    }

    /// <summary>
    /// 命中糊图/略糊时，根据当前模型给 UI 的联动建议；清晰图返回空串。
    /// 特别是当前选用 LSDIR 时，明确建议切「通用」或「高清修复 (Real-CUGAN)」。
    /// </summary>
    public static string ModelAdviceFor(BlurPreScalePlan plan, BlurModelKind currentModel)
    {
        if (plan == null || plan.Severity == BlurSeverity.None)
            return "";
        return currentModel switch
        {
            BlurModelKind.Lsdir => "当前「细节 LSDIR CompactR3」在糊图上容易过锐出锯齿，建议切换为「通用 general-x4v3」或「高清修复 Real-CUGAN」。",
            BlurModelKind.Anime => "当前「动漫 animevideov3」会涂抹实拍/3D 糊图，建议切换为「通用 general-x4v3」或「高清修复 Real-CUGAN」。",
            BlurModelKind.General => "当前「通用 general-x4v3」可用于糊图修复；如追求更高清晰度可尝试「高清修复 Real-CUGAN」。",
            BlurModelKind.RealCugan => "当前「高清修复 Real-CUGAN」适合糊图/去噪修复。",
            _ => "",
        };
    }
}
