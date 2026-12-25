// alh_image.cpp — image helpers for the ALH iOS engine.
//
// Semantics ported from upstream ALH-Pro-Mobile (GPL-3.0):
//   * Blur pre-scale: Services/BlurPreScalePolicy.cs — EstimateBlurWidth
//     (Sobel gradient magnitude + Laplacian [[2,0,2],[0,-8,0],[2,0,2]],
//     P97 strong-edge mask, sigma=1 Gaussian smoothing of gm/|lap|,
//     median ratio = effective edge width in px) and the severity
//     thresholds Mild >= 3.1px, Blurry >= 6.0px, plus the auto guards
//     (short side < 128 or aspect > 6:1 -> no auto pre-scale).
//     Simplification vs upstream: upstream Plan() derives a continuous
//     pre-scale factor from the edge width; this ABI returns one of
//     {1.0, 0.5, 0.25} for auto (None/Mild/Blurry), per the header
//     contract. Fixed modes match upstream exactly
//     (2=off 1.0, 3=50%, 4=25%, 5=75%; 0/1 = auto, 1 is the retired
//     legacy value that upstream normalises to Auto).
//   * Post-processing: UpscaleService.Enhance — same stage order
//     (denoise, clarity, sharpen, unsharp, dehaze, detail, deblur),
//     same nominal blur sigmas and same amount formulas:
//       denoise 1/2/3 -> mix with blur(sigma 1.8) by 0.25/0.45/0.65
//       clarity -> unsharp(sigma 2.5, amount clarity/100*0.8*1.5)
//       sharpen -> unsharp(sigma 0.6, amount sharpen/100*1.2)
//       unsharp -> unsharp(sigma 4.0, amount unsharp/100*0.9)
//       dehaze  -> (src - blur(sigma 3.0)*a) / max(0.2, 1-a*0.8),
//                  a = dehaze/100*0.6
//       detail  -> unsharp(sigma 1.5, amount detail/100*0.5*2)
//       deblur  -> unsharp(sigma 0.8, amount deblur/100*0.8*1.6)
//     Approximation vs upstream: upstream Blur(sigma) is a Skia
//     downscale-by-round(sigma*3.4)-then-upscale, not a true Gaussian;
//     here a separable Gaussian with the same nominal sigma is used,
//     so results are close in strength but not pixel-identical.
//     Upstream applies the formulas to all 4 BGRA bytes and restores
//     alpha afterwards; here alpha is never touched (same end result).
//   * Resize: bicubic Catmull-Rom (a=-0.5), centre-aligned, edge clamp.
//     (Upstream uses Skia FilterQuality.High; not pixel-identical.)
//   * YUV420p: BT.601 limited range, planar Y + U + V, 2x2 chroma
//     averaging. w/h are expected even (see header); odd trailing
//     row/column still get luma, chroma covers floor(w/2)x floor(h/2).
//
// C++17, no third-party dependencies. Compiles on Linux (test harness)
// and iOS unchanged.
#include "alh_engine.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

namespace {

inline uint8_t clamp_u8(float v) {
    if (!(v > 0.0f)) return 0;          // also catches NaN
    if (v >= 255.0f) return 255;
    return (uint8_t)std::lround(v);
}

inline int clampi(int v, int lo, int hi) { return std::max(lo, std::min(hi, v)); }

inline float luma_of(const uint8_t* p) {
    return 0.299f * p[0] + 0.587f * p[1] + 0.114f * p[2];
}

// ---------------- Gaussian blur (RGB only, alpha untouched) ----------------

// Separable Gaussian blur of the RGB channels of `src` into `dst`
// (both w*h*4 RGBA8). Edge handling: clamp (replicate).
void gaussian_blur_rgb(const uint8_t* src, uint8_t* dst, int w, int h, float sigma) {
    const int radius = std::max(1, (int)std::ceil(sigma * 3.0f));
    std::vector<float> kernel(2 * radius + 1);
    float sum = 0.0f;
    for (int i = -radius; i <= radius; i++) {
        float v = std::exp(-(float)(i * i) / (2.0f * sigma * sigma));
        kernel[i + radius] = v;
        sum += v;
    }
    for (float& v : kernel) v /= sum;

    std::vector<float> tmp((size_t)w * h * 3);
    // Horizontal pass.
    for (int y = 0; y < h; y++) {
        const uint8_t* row = src + (size_t)y * w * 4;
        float* trow = &tmp[(size_t)y * w * 3];
        for (int x = 0; x < w; x++) {
            float acc[3] = {0.0f, 0.0f, 0.0f};
            for (int i = -radius; i <= radius; i++) {
                int sx = clampi(x + i, 0, w - 1);
                float kv = kernel[i + radius];
                const uint8_t* p = row + (size_t)sx * 4;
                acc[0] += kv * p[0];
                acc[1] += kv * p[1];
                acc[2] += kv * p[2];
            }
            trow[x * 3 + 0] = acc[0];
            trow[x * 3 + 1] = acc[1];
            trow[x * 3 + 2] = acc[2];
        }
    }
    // Vertical pass.
    for (int y = 0; y < h; y++) {
        uint8_t* drow = dst + (size_t)y * w * 4;
        for (int x = 0; x < w; x++) {
            float acc[3] = {0.0f, 0.0f, 0.0f};
            for (int i = -radius; i <= radius; i++) {
                int sy = clampi(y + i, 0, h - 1);
                float kv = kernel[i + radius];
                const float* p = &tmp[((size_t)sy * w + x) * 3];
                acc[0] += kv * p[0];
                acc[1] += kv * p[1];
                acc[2] += kv * p[2];
            }
            uint8_t* d = drow + (size_t)x * 4;
            d[0] = clamp_u8(acc[0]);
            d[1] = clamp_u8(acc[1]);
            d[2] = clamp_u8(acc[2]);
            d[3] = src[((size_t)y * w + x) * 4 + 3];
        }
    }
}

// out = src + (src - blur(src,sigma)) * amount   (upstream Unsharp)
void unsharp_stage(uint8_t* rgba, int w, int h, float sigma, float amount) {
    std::vector<uint8_t> blurred((size_t)w * h * 4);
    gaussian_blur_rgb(rgba, blurred.data(), w, h, sigma);
    const size_t n = (size_t)w * h;
    for (size_t i = 0; i < n; i++) {
        for (int c = 0; c < 3; c++) {
            float s = rgba[i * 4 + c];
            float b = blurred[i * 4 + c];
            rgba[i * 4 + c] = clamp_u8(s + (s - b) * amount);
        }
    }
}

// ---------------- Blur width estimation (upstream EstimateBlurWidth) -------

int reflect101(int i, int n) {
    if (n <= 1) return 0;
    int period = 2 * (n - 1);
    int m = i % period;
    if (m < 0) m += period;
    if (m >= n) m = period - m;
    return m;
}

// Effective edge width in original-image pixels; 0 = no usable edges.
double estimate_blur_width(const uint8_t* rgba, int w, int h) {
    const int kMaxPreviewSide = 1024;
    const int kRadius = 3;
    int pw = w, ph = h;
    const int max_side = std::max(w, h);
    if (max_side > kMaxPreviewSide) {
        double s = (double)kMaxPreviewSide / max_side;
        pw = std::max(1, (int)std::lround(w * s));
        ph = std::max(1, (int)std::lround(h * s));
        pw = std::min(pw, kMaxPreviewSide);
        ph = std::min(ph, kMaxPreviewSide);
    }
    const int n = pw * ph;
    std::vector<float> src(n);
    if (pw == w && ph == h) {
        for (int i = 0; i < n; i++) src[i] = luma_of(rgba + (size_t)i * 4);
    } else {
        // Bilinear centre-aligned downscale of luma (upstream preview).
        double scale_x = (double)w / pw, scale_y = (double)h / ph;
        for (int y = 0; y < ph; y++) {
            double fy = std::max(0.0, std::min((double)h - 1, (y + 0.5) * scale_y - 0.5));
            int y0 = (int)fy, y1 = std::min(h - 1, y0 + 1);
            float ty = (float)(fy - y0);
            for (int x = 0; x < pw; x++) {
                double fx = std::max(0.0, std::min((double)w - 1, (x + 0.5) * scale_x - 0.5));
                int x0 = (int)fx, x1 = std::min(w - 1, x0 + 1);
                float tx = (float)(fx - x0);
                float v00 = luma_of(rgba + ((size_t)y0 * w + x0) * 4);
                float v10 = luma_of(rgba + ((size_t)y0 * w + x1) * 4);
                float v01 = luma_of(rgba + ((size_t)y1 * w + x0) * 4);
                float v11 = luma_of(rgba + ((size_t)y1 * w + x1) * 4);
                float top = v00 + (v10 - v00) * tx;
                float bot = v01 + (v11 - v01) * tx;
                src[y * pw + x] = top + (bot - top) * ty;
            }
        }
    }

    auto padded = [&](const std::vector<float>& img) {
        int ps = pw + 2 * kRadius, ph2 = ph + 2 * kRadius;
        std::vector<float> pad((size_t)ps * ph2);
        for (int y = 0; y < ph2; y++) {
            int sy = reflect101(y - kRadius, ph);
            for (int x = 0; x < ps; x++)
                pad[(size_t)y * ps + x] = img[(size_t)sy * pw + reflect101(x - kRadius, pw)];
        }
        return pad;
    };

    const int ps = pw + 2 * kRadius;
    std::vector<float> pad = padded(src);
    std::vector<float> gm(n), lap_abs(n);
    const int kBins = 4096;
    const float kHistScale = kBins / 1500.0f;
    std::vector<int> hist(kBins, 0);
    float max_gm = 0.0f;
    for (int y = 0; y < ph; y++) {
        int base = (y + kRadius) * ps + kRadius;
        for (int x = 0; x < pw; x++) {
            int c = base + x;
            float nw = pad[c - ps - 1], nn = pad[c - ps], ne = pad[c - ps + 1];
            float ww = pad[c - 1], cc = pad[c], ee = pad[c + 1];
            float sw = pad[c + ps - 1], ss = pad[c + ps], se = pad[c + ps + 1];
            float gx = (ne + 2.0f * ee + se) - (nw + 2.0f * ww + sw);
            float gy = (sw + 2.0f * ss + se) - (nw + 2.0f * nn + ne);
            float m = std::sqrt(gx * gx + gy * gy);
            float l = std::fabs(2.0f * (nw + ne + sw + se) - 8.0f * cc);
            int idx = y * pw + x;
            gm[idx] = m;
            lap_abs[idx] = l;
            max_gm = std::max(max_gm, m);
            int b = clampi((int)(m * kHistScale), 0, kBins - 1);
            hist[b]++;
        }
    }
    if (max_gm < 8.0f) return 0.0;

    long target_rank = (long)std::floor((double)n * 0.97);
    long cumulative = 0;
    int p97_bin = 0;
    for (int b = 0; b < kBins; b++) {
        cumulative += hist[b];
        if (cumulative > target_rank) { p97_bin = b; break; }
    }
    float threshold = p97_bin / kHistScale;
    if (threshold < 8.0f) threshold = std::max(8.0f, max_gm * 0.4f);

    // sigma=1 Gaussian smoothing of gm and |lap| at strong-edge pixels.
    static const float kG7[7] = {0.00443305f, 0.05400558f, 0.24203623f, 0.39905028f,
                                 0.24203623f, 0.05400558f, 0.00443305f};
    std::vector<float> pad_gm = padded(gm);
    std::vector<float> pad_lap = padded(lap_abs);
    std::vector<float> ratios;
    ratios.reserve(n / 32 + 16);
    for (int y = 0; y < ph; y++) {
        int base = (y + kRadius) * ps + kRadius;
        for (int x = 0; x < pw; x++) {
            if (gm[y * pw + x] <= threshold) continue;
            int c = base + x;
            float gm_s = 0.0f, lap_s = 0.0f;
            for (int dy = -3; dy <= 3; dy++) {
                int pr = c + dy * ps - 3;
                for (int dx = 0; dx < 7; dx++) {
                    float wgt = kG7[dy + 3] * kG7[dx];
                    gm_s += pad_gm[pr + dx] * wgt;
                    lap_s += pad_lap[pr + dx] * wgt;
                }
            }
            float ratio = gm_s / std::max(lap_s, 0.001f);
            ratios.push_back(std::min(ratio, 64.0f));
        }
    }
    if (ratios.size() < 16) return 0.0;
    std::sort(ratios.begin(), ratios.end());
    size_t mid = ratios.size() / 2;
    double median = (ratios.size() & 1) ? ratios[mid]
                                        : 0.5 * ((double)ratios[mid - 1] + ratios[mid]);
    double scale_back = (double)std::max(w, h) / std::max(pw, ph);
    double result = median * std::min(scale_back, 1.875);
    if (!(result >= 0.0) || std::isinf(result)) return 0.0;
    return std::min(result, 64.0);
}

// Catmull-Rom cubic weight (a = -0.5).
inline float cubic_weight(float t) {
    t = std::fabs(t);
    if (t < 1.0f) return 1.5f * t * t * t - 2.5f * t * t + 1.0f;
    if (t < 2.0f) return -0.5f * t * t * t + 2.5f * t * t - 4.0f * t + 2.0f;
    return 0.0f;
}

}  // namespace

extern "C" float alhios_blur_prescale_factor(const uint8_t* rgba, int w, int h,
                                             int repair_mode) {
    switch (repair_mode) {
        case 2: return 1.0f;   // Off
        case 3: return 0.5f;   // Fixed50
        case 4: return 0.25f;  // Fixed25
        case 5: return 0.75f;  // Fixed75
        default: break;        // 0 Auto, 1 legacy -> Auto (upstream FromPreference)
    }
    if (!rgba || w <= 0 || h <= 0) return 1.0f;
    const int min_side = std::min(w, h);
    // Upstream auto guards: short side too small or extreme aspect.
    if (min_side < 128 || std::max(w, h) > 6 * min_side) return 1.0f;
    const double edge_width = estimate_blur_width(rgba, w, h);
    if (edge_width >= 6.0) return 0.25f;  // BlurryEdgeThresholdPx
    if (edge_width >= 3.1) return 0.5f;   // MildEdgeThresholdPx
    return 1.0f;
}

extern "C" void alhios_postprocess_rgba(uint8_t* rgba, int w, int h,
                                        int denoise, int sharpen, int clarity,
                                        int unsharp, int dehaze, int detail,
                                        int deblur) {
    if (!rgba || w <= 0 || h <= 0) return;
    denoise = clampi(denoise, 0, 3);
    sharpen = clampi(sharpen, 0, 100);
    clarity = clampi(clarity, 0, 100);
    unsharp = clampi(unsharp, 0, 100);
    dehaze = clampi(dehaze, 0, 100);
    detail = clampi(detail, 0, 100);
    deblur = clampi(deblur, 0, 100);
    if (!denoise && !sharpen && !clarity && !unsharp && !dehaze && !detail && !deblur)
        return;  // exact identity

    const size_t n = (size_t)w * h;
    // Stage order and formulas mirror UpscaleService.Enhance.
    if (denoise > 0) {
        const float amount = denoise == 1 ? 0.25f : denoise == 2 ? 0.45f : 0.65f;
        std::vector<uint8_t> blurred(n * 4);
        gaussian_blur_rgb(rgba, blurred.data(), w, h, 1.8f);
        for (size_t i = 0; i < n; i++)
            for (int c = 0; c < 3; c++) {
                float s = rgba[i * 4 + c], b = blurred[i * 4 + c];
                rgba[i * 4 + c] = clamp_u8(s * (1.0f - amount) + b * amount);
            }
    }
    if (clarity > 0)
        unsharp_stage(rgba, w, h, 2.5f, clarity / 100.0f * 0.8f * 1.5f);
    if (sharpen > 0)
        unsharp_stage(rgba, w, h, 0.6f, sharpen / 100.0f * 1.2f);
    if (unsharp > 0)
        unsharp_stage(rgba, w, h, 4.0f, unsharp / 100.0f * 0.9f);
    if (dehaze > 0) {
        const float amount = dehaze / 100.0f * 0.6f;
        const float denom = std::max(0.2f, 1.0f - amount * 0.8f);
        std::vector<uint8_t> blurred(n * 4);
        gaussian_blur_rgb(rgba, blurred.data(), w, h, 3.0f);
        for (size_t i = 0; i < n; i++)
            for (int c = 0; c < 3; c++) {
                float s = rgba[i * 4 + c], b = blurred[i * 4 + c];
                rgba[i * 4 + c] = clamp_u8((s - b * amount) / denom);
            }
    }
    if (detail > 0)
        unsharp_stage(rgba, w, h, 1.5f, detail / 100.0f * 0.5f * 2.0f);
    if (deblur > 0)
        unsharp_stage(rgba, w, h, 0.8f, deblur / 100.0f * 0.8f * 1.6f);
}

extern "C" int alhios_resize_rgba(const uint8_t* in_rgba, int w, int h,
                                  uint8_t* out_rgba, int out_w, int out_h) {
    if (!in_rgba || !out_rgba || w <= 0 || h <= 0 || out_w <= 0 || out_h <= 0)
        return ALHIOS_ERR_ARG;
    if (in_rgba == out_rgba) {
        if (w == out_w && h == out_h) return ALHIOS_OK;
        return ALHIOS_ERR_ARG;  // in-place resize to a different size unsupported
    }
    if (w == out_w && h == out_h) {
        std::memcpy(out_rgba, in_rgba, (size_t)w * h * 4);
        return ALHIOS_OK;
    }
    const float scale_x = (float)w / (float)out_w;
    const float scale_y = (float)h / (float)out_h;
    for (int oy = 0; oy < out_h; oy++) {
        float fy = (oy + 0.5f) * scale_y - 0.5f;
        int y0 = (int)std::floor(fy);
        float wy[4];
        for (int j = 0; j < 4; j++) wy[j] = cubic_weight(fy - (float)(y0 - 1 + j));
        for (int ox = 0; ox < out_w; ox++) {
            float fx = (ox + 0.5f) * scale_x - 0.5f;
            int x0 = (int)std::floor(fx);
            float wx[4];
            for (int i = 0; i < 4; i++) wx[i] = cubic_weight(fx - (float)(x0 - 1 + i));
            float acc[4] = {0.0f, 0.0f, 0.0f, 0.0f};
            for (int j = 0; j < 4; j++) {
                int sy = clampi(y0 - 1 + j, 0, h - 1);
                const uint8_t* row = in_rgba + (size_t)sy * w * 4;
                for (int i = 0; i < 4; i++) {
                    int sx = clampi(x0 - 1 + i, 0, w - 1);
                    float weight = wx[i] * wy[j];
                    const uint8_t* p = row + (size_t)sx * 4;
                    acc[0] += weight * p[0];
                    acc[1] += weight * p[1];
                    acc[2] += weight * p[2];
                    acc[3] += weight * p[3];
                }
            }
            uint8_t* d = out_rgba + ((size_t)oy * out_w + ox) * 4;
            d[0] = clamp_u8(acc[0]);
            d[1] = clamp_u8(acc[1]);
            d[2] = clamp_u8(acc[2]);
            d[3] = clamp_u8(acc[3]);
        }
    }
    return ALHIOS_OK;
}

extern "C" void alhios_rgba_to_yuv420p(const uint8_t* rgba, int w, int h,
                                       uint8_t* y, uint8_t* u, uint8_t* v) {
    if (!rgba || !y || !u || !v || w <= 0 || h <= 0) return;
    // BT.601 limited range.
    for (int i = 0; i < w * h; i++) {
        const uint8_t* p = rgba + (size_t)i * 4;
        y[i] = clamp_u8(16.0f + (65.481f * p[0] + 128.553f * p[1] + 24.966f * p[2]) / 255.0f);
    }
    const int cw = w / 2, ch = h / 2;
    for (int cy = 0; cy < ch; cy++) {
        for (int cx = 0; cx < cw; cx++) {
            float r = 0, g = 0, b = 0;
            for (int dy = 0; dy < 2; dy++)
                for (int dx = 0; dx < 2; dx++) {
                    const uint8_t* p = rgba + ((size_t)(cy * 2 + dy) * w + cx * 2 + dx) * 4;
                    r += p[0]; g += p[1]; b += p[2];
                }
            r *= 0.25f; g *= 0.25f; b *= 0.25f;
            u[cy * cw + cx] = clamp_u8(128.0f + (-37.797f * r - 74.203f * g + 112.0f * b) / 255.0f);
            v[cy * cw + cx] = clamp_u8(128.0f + (112.0f * r - 93.786f * g - 18.214f * b) / 255.0f);
        }
    }
}

extern "C" void alhios_yuv420p_to_rgba(const uint8_t* y, const uint8_t* u,
                                       const uint8_t* v, int w, int h,
                                       uint8_t* rgba) {
    if (!y || !u || !v || !rgba || w <= 0 || h <= 0) return;
    const int cw = std::max(1, w / 2);
    for (int yy = 0; yy < h; yy++) {
        for (int xx = 0; xx < w; xx++) {
            float yv = 1.164f * (y[yy * w + xx] - 16);
            float uu = u[(yy / 2) * cw + std::min(xx / 2, cw - 1)] - 128.0f;
            float vv = v[(yy / 2) * cw + std::min(xx / 2, cw - 1)] - 128.0f;
            uint8_t* d = rgba + ((size_t)yy * w + xx) * 4;
            d[0] = clamp_u8(yv + 1.596f * vv);
            d[1] = clamp_u8(yv - 0.813f * vv - 0.391f * uu);
            d[2] = clamp_u8(yv + 2.018f * uu);
            d[3] = 255;
        }
    }
}
