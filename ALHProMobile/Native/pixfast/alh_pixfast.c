#include <math.h>
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#if defined(__ANDROID__) || defined(__linux__)
#include <dlfcn.h>
#include <pthread.h>
#include <EGL/egl.h>
#include <GLES3/gl31.h>
#endif

#if defined(__ARM_NEON) || defined(__aarch64__)
#include <arm_neon.h>
#define ALH_HAVE_NEON 1
#else
#define ALH_HAVE_NEON 0
#endif

#if defined(__GNUC__) || defined(__clang__)
#define ALH_EXPORT __attribute__((visibility("default")))
#else
#define ALH_EXPORT
#endif

// Buffer sizes are owned by callers. Reject shapes that cannot be addressed
// even with a complete buffer, including on 32-bit ARM.
static inline int valid_bgra(int w, int h, int stride) {
    return w > 0 && h > 0 && (int64_t)w * 4 <= stride &&
           (uint64_t)(h - 1) * stride + (uint64_t)w * 4 <= PTRDIFF_MAX;
}

static inline int valid_planes(int w, int h, const float* p) {
    return w > 0 && h > 0 && (uintptr_t)p % sizeof(float) == 0 &&
           (uint64_t)w * h <= PTRDIFF_MAX / (3 * sizeof(float));
}

static inline int coeff(int x) { return x >= -1024 && x <= 1024; }

static inline uint8_t clamp_u8(int32_t v) {
    if (v < 0) return 0;
    if (v > 255) return 255;
    return (uint8_t)v;
}

static inline uint8_t float01_to_u8(float v) {
    if (!(v > 0.0f)) return 0;
    if (v >= 1.0f) return 255;
    int32_t n = (int32_t)nearbyintf(v * 255.0f);
    return clamp_u8(n);
}

#if ALH_HAVE_NEON
static inline uint8x8_t pack_clamp_s32_to_u8(int32x4_t lo, int32x4_t hi) {
    int16x8_t s16 = vcombine_s16(vqmovn_s32(lo), vqmovn_s32(hi));
    return vqmovun_s16(s16);
}

// With bounded coefficients the rounded intermediate fits int16.
static inline uint8x8_t round_channel(int32x4_t lo, int32x4_t hi) {
    return vqmovun_s16(vcombine_s16(vrshrn_n_s32(lo, 8), vrshrn_n_s32(hi, 8)));
}

static inline uint16x4_t load_bgra4_u16(const uint8_t* p) {
    uint32_t raw;
    memcpy(&raw, p, sizeof(raw));
    return vget_low_u16(vmovl_u8(vreinterpret_u8_u32(vdup_n_u32(raw))));
}
#endif

ALH_EXPORT const char* alh_pix_build_tag(void) {
    return "2026-12-30-neon-v3+uv16+adaptive4+motiongles+motioncpu";
}

// I420 and NV12 share a tightly packed Y plane. Stage three output rows:
// a row can only replace its input after the next two rows have been read.
// Specialize at the call site so the vectorized 1..39 loop skips stroke math.
#if defined(__GNUC__) || defined(__clang__)
__attribute__((always_inline))
#endif
static inline void adaptive_luma_rows(uint8_t* y, int w, int h, uint8_t* restrict pending,
                                      int gain, int boost) {
    for (int row = 2; row < h - 2; ++row) {
        const uint8_t* mid = y + (size_t)row * w;
        const uint8_t* up = mid - w;
        const uint8_t* down = mid + w;
        const uint8_t* top = up - w;
        const uint8_t* bottom = down + w;
        uint8_t* dst = pending + (row % 3) * w;
        for (int x = 2; x < w - 2; ++x) {
            int u = up[x], d = down[x], l = mid[x-1], r = mid[x+1], c = mid[x];
            // Difference of 3x3 and 5x5 binomial kernels, scaled by 256.
            // Boost mid frequencies without boosting single-pixel alternation.
            int far = top[x] + bottom[x] + mid[x-2] + mid[x+2];
            int sides = top[x-1] + top[x+1] + bottom[x-1] + bottom[x+1]
                      + up[x-2] + up[x+2] + down[x-2] + down[x+2];
            int corners = top[x-2] + top[x+2] + bottom[x-2] + bottom[x+2];
            int band = 28*c + 8*(u+d+l+r) - 6*far - 4*sides - corners;

            int lo = u < d ? u : d, hi = u > d ? u : d;
            lo = lo < l ? lo : l; hi = hi > l ? hi : l;
            lo = lo < r ? lo : r; hi = hi > r ? hi : r;
            lo = lo < c ? lo : c; hi = hi > c ? hi : c;
            // The L1 gradient attenuates oblique edges earlier than axial
            // edges. Also protect fine lines with similar opposite neighbours.
            int span = hi - lo;
            int grad = (l < r ? r-l : l-r) + (u < d ? d-u : u-d);
            int guard = 160 - (grad > span ? grad : span);
            if (guard > 128) guard = 128;
            if (guard > 8*(span-8)) guard = 8*(span-8);
            if (guard < 0) guard = 0;
            int detail = (band < 0 ? -band : band) - 128;
            if (detail < 0) detail = 0;
            // Keep the base term's half-gap limit even at full strength.
            int gap = band < 0 ? c-lo : hi-c;
            int cap = gap << 14;
            int amplitude = 3 * (detail < 1536 ? detail : 1536) * guard;
            int scaled = (amplitude < cap ? amplitude : cap) * gain;
            if (boost) {
                // Enhance the centre of a stroke only when both flanks
                // support it. A monotone edge never has two such flanks.
                int x0 = mid[x-2], x1 = mid[x+2], y0 = top[x], y1 = bottom[x];
                int across = band < 0 ? (x0 < x1 ? x0 : x1)-c : c-(x0 > x1 ? x0 : x1);
                int along = band < 0 ? (y0 < y1 ? y0 : y1)-c : c-(y0 > y1 ? y0 : y1);
                // An isolated spike has no continuation in either direction.
                int dx = l+r-2*c, dy = u+d-2*c;
                dx = dx < 0 ? -dx : dx;
                dy = dy < 0 ? -dy : dy;
                int stroke = (across > along ? across : along) - ((dx < dy ? dx : dy) + 1)/2 - 4;
                int room = band < 0 ? c-16 : 235-c;
                if (stroke > room) stroke = room;
                if (stroke > 60) stroke = 60;
                if (stroke > (detail >> 5)) stroke = detail >> 5;
                if (stroke < 0) stroke = 0;
                scaled += stroke * (guard < 64 ? guard : 64) * boost;
                // Limit the sum to studio range, allowing an existing
                // out-of-range neighbour but never extending beyond it.
                int ceiling = (gap > room ? gap : room) << 23;
                if (scaled > ceiling) scaled = ceiling;
            }
            // Base <= 18 and extra <= 120 luma levels, safely inside signed Q23.
            int delta = (scaled + (1 << 22)) >> 23;
            dst[x] = (uint8_t)(band < 0 ? c - delta : c + delta);
        }
        if (row >= 4)
            memcpy(y + (size_t)(row-2)*w + 2, pending + ((row-2)%3)*w + 2, w-4);
    }
    for (int row = h > 6 ? h-4 : 2; row < h-2; ++row)
        memcpy(y + (size_t)row*w + 2, pending + (row%3)*w + 2, w-4);
}

// Use a distinct entry point so older hosts cannot supply a one-row buffer.
ALH_EXPORT int alh_adaptive_luma(uint8_t* y, int w, int h, uint8_t* restrict pending,
                                 int capacity, int strength) {
    if (!y || !pending || w < 5 || h < 5 || (int64_t)w * h > PTRDIFF_MAX ||
        capacity < (int64_t)w * 3 || (unsigned)strength > 100) return 0;
    if (!strength) return 1;
    const int gain = (strength * 256 + 50) / 100;
    if (strength < 40)
        adaptive_luma_rows(y, w, h, pending, gain, 0);
    else {
        // Q16 keeps the 61 active steps smooth. Q7 guard times Q16 is Q23.
        int boost = ((strength-39)*(2 << 16) + 30)/61;
        // Keep 70 as the anchor and double the previous peak at 100.
        if (strength > 70) boost += ((strength-70)*(2 << 16) + 15)/30;
        adaptive_luma_rows(y, w, h, pending, gain, boost);
    }
    return 1;
}

ALH_EXPORT void alh_yuv_rows_to_bgra(
    const uint8_t* yBase,
    const uint8_t* uBase,
    const uint8_t* vBase,
    uint8_t* dst,
    int w,
    int yRow,
    int yPix,
    int uRow,
    int uPix,
    int vRow,
    int vPix,
    int yLen,
    int uLen,
    int vLen,
    int yk,
    int yo,
    int rv,
    int gu,
    int gv,
    int bu,
    int from,
    int to) {
    if (!yBase || !uBase || !vBase || !dst || w <= 0 || from < 0 || from >= to ||
        yPix <= 0 || uPix <= 0 || vPix <= 0 || yLen <= 0 || uLen <= 0 || vLen <= 0 ||
        (int64_t)(w - 1) * yPix >= yRow || (int64_t)((w - 1) / 2) * uPix >= uRow ||
        (int64_t)((w - 1) / 2) * vPix >= vRow ||
        (uint64_t)w * to > PTRDIFF_MAX / 4 || yo < 0 || yo > 255 ||
        !coeff(yk) || !coeff(rv) || !coeff(gu) || !coeff(gv) || !coeff(bu)) return;

#if ALH_HAVE_NEON
    int planar = uPix == 1 && vPix == 1;
    int uv = uPix == 2 && vPix == 2 && uRow == vRow && uBase + 1 == vBase;
    int vu = uPix == 2 && vPix == 2 && uRow == vRow && vBase + 1 == uBase;
#endif

    for (int i = from; i < to; i++) {
        int64_t yOff = (int64_t)i * yRow;
        int64_t uOff = (int64_t)(i >> 1) * uRow;
        int64_t vOff = (int64_t)(i >> 1) * vRow;
        int rowOk = (yOff >= 0) && (yOff + (int64_t)(w - 1) * yPix < yLen);
        const uint8_t* ptr = rowOk ? yBase + yOff : yBase;
        uint8_t* out = dst + (size_t)i * (size_t)w * 4;
        int j = 0;

#if ALH_HAVE_NEON
        if (rowOk && yPix == 1 && (planar || uv || vu)) {
            // Load exactly 8 chroma samples for 16 luma pixels. Android's
            // interleaved views can be one byte shorter on the last row.
            for (; j <= w - 16; j += 16) {
                int64_t ui = uOff + (int64_t)(j / 2) * uPix;
                int64_t vi = vOff + (int64_t)(j / 2) * vPix;
                uint8x8_t u8, v8;
                if (planar) {
                    if (ui + 8 > uLen || vi + 8 > vLen) break;
                    u8 = vld1_u8(uBase + ui);
                    v8 = vld1_u8(vBase + vi);
                } else {
                    if (ui + 15 + uv > uLen || vi + 15 + vu > vLen) break;
                    uint8x8x2_t pair = vld2_u8(uv ? uBase + ui : vBase + vi);
                    u8 = pair.val[vu];
                    v8 = pair.val[uv];
                }
                int16x8_t u = vreinterpretq_s16_u16(vsubl_u8(u8, vdup_n_u8(128)));
                int16x8_t v = vreinterpretq_s16_u16(vsubl_u8(v8, vdup_n_u8(128)));
                int16x8x2_t us = vzipq_s16(u, u), vs = vzipq_s16(v, v);
                for (int k = 0; k < 2; k++) {
                    uint8x8_t y = vld1_u8(ptr + j + 8 * k);
                    int16x8_t l = vreinterpretq_s16_u16(vsubl_u8(y, vdup_n_u8(yo)));
                    int16x4_t ul = vget_low_s16(us.val[k]), uh = vget_high_s16(us.val[k]);
                    int16x4_t vl = vget_low_s16(vs.val[k]), vh = vget_high_s16(vs.val[k]);
                    int32x4_t lo = vmull_n_s16(vget_low_s16(l), yk);
                    int32x4_t hi = vmull_n_s16(vget_high_s16(l), yk);
                    uint8x8x4_t bgra;
                    bgra.val[0] = round_channel(vmlal_n_s16(lo, ul, bu), vmlal_n_s16(hi, uh, bu));
                    bgra.val[1] = round_channel(vmlsl_n_s16(vmlsl_n_s16(lo, ul, gu), vl, gv),
                                                vmlsl_n_s16(vmlsl_n_s16(hi, uh, gu), vh, gv));
                    bgra.val[2] = round_channel(vmlal_n_s16(lo, vl, rv), vmlal_n_s16(hi, vh, rv));
                    bgra.val[3] = vdup_n_u8(255);
                    vst4_u8(out + (size_t)(j + 8 * k) * 4, bgra);
                }
            }
        }
#endif

        uint8_t* p = out + (size_t)j * 4;
        for (; j < w; j += 2) {
            int half = j >> 1;
            int64_t ui = uOff + (int64_t)half * uPix;
            int64_t vi = vOff + (int64_t)half * vPix;
            int32_t u = ((ui >= 0 && ui < uLen) ? (int32_t)uBase[ui] : 128) - 128;
            int32_t v = ((vi >= 0 && vi < vLen) ? (int32_t)vBase[vi] : 128) - 128;
            int32_t rOff = rv * v + 128;
            int32_t gOff = -gu * u - gv * v + 128;
            int32_t bOff = bu * u + 128;
            int32_t y0 = rowOk ? (int32_t)ptr[(int64_t)j * yPix] : yo;
            int32_t l0 = yk * (y0 - yo);
            p[0] = clamp_u8((l0 + bOff) >> 8);
            p[1] = clamp_u8((l0 + gOff) >> 8);
            p[2] = clamp_u8((l0 + rOff) >> 8);
            p[3] = 255;
            if (j + 1 >= w) break;
            int32_t y1 = rowOk ? (int32_t)ptr[(int64_t)(j + 1) * yPix] : yo;
            int32_t l1 = yk * (y1 - yo);
            p[4] = clamp_u8((l1 + bOff) >> 8);
            p[5] = clamp_u8((l1 + gOff) >> 8);
            p[6] = clamp_u8((l1 + rOff) >> 8);
            p[7] = 255;
            p += 8;
        }
    }
}

static inline void write_y_row(
    const uint8_t* bgraRow,
    uint8_t* yDst,
    int w,
    int yr,
    int yg,
    int yb,
    int yo2) {
    int j = 0;
#if ALH_HAVE_NEON
    // Normal matrices have non-negative luma coefficients summing to at
    // most 256, so the largest unrounded dot product is 255 * 256.
    if (yr >= 0 && yg >= 0 && yb >= 0 && yr + yg + yb <= 256 &&
        yr < 256 && yg < 256 && yb < 256 && yo2 >= 0 && yo2 <= 255) {
        uint8x8_t cr = vdup_n_u8(yr), cg = vdup_n_u8(yg), cb = vdup_n_u8(yb);
        for (; j <= w - 8; j += 8) {
            uint8x8x4_t px = vld4_u8(bgraRow + (size_t)j * 4);
            uint16x8_t sum = vmull_u8(px.val[2], cr);
            sum = vmlal_u8(sum, px.val[1], cg);
            sum = vmlal_u8(sum, px.val[0], cb);
            vst1_u8(yDst + j, vqadd_u8(vrshrn_n_u16(sum, 8), vdup_n_u8(yo2)));
        }
    }
#endif
    for (; j < w; j++) {
        const uint8_t* p = bgraRow + (size_t)j * 4;
        int32_t b = p[0];
        int32_t g = p[1];
        int32_t r = p[2];
        yDst[j] = clamp_u8(((yr * r + yg * g + yb * b + 128) >> 8) + yo2);
    }
}

ALH_EXPORT void alh_bgra_rows_to_yuv420(
    const uint8_t* bgra,
    uint8_t* yuv,
    int w,
    int h,
    int semiPlanar,
    int yr,
    int yg,
    int yb,
    int yo2,
    int ur,
    int ug,
    int ub,
    int vr,
    int vg,
    int vb,
    int fromPairRow,
    int toPairRow) {
    // The packed ABI allocates exactly w*h*3/2 bytes (no odd chroma padding).
    if (!bgra || !yuv || w <= 0 || h <= 0 || ((w | h) & 1) ||
        (uint64_t)w * h > PTRDIFF_MAX / 4 || fromPairRow < 0 ||
        fromPairRow >= toPairRow || toPairRow > h / 2 ||
        !coeff(yr) || !coeff(yg) || !coeff(yb) || !coeff(yo2) ||
        !coeff(ur) || !coeff(ug) || !coeff(ub) ||
        !coeff(vr) || !coeff(vg) || !coeff(vb)) return;
    size_t frameSize = (size_t)w * (size_t)h;
    int pairs = w / 2;
    size_t vPlaneBase = frameSize + frameSize / 4;

#if ALH_HAVE_NEON
    const int32x4_t v_ur = vdupq_n_s32(ur);
    const int32x4_t v_ug = vdupq_n_s32(ug);
    const int32x4_t v_ub = vdupq_n_s32(ub);
    const int32x4_t v_vr = vdupq_n_s32(vr);
    const int32x4_t v_vg = vdupq_n_s32(vg);
    const int32x4_t v_vb = vdupq_n_s32(vb);
    const int32x4_t v_128 = vdupq_n_s32(128);
#endif

    for (int k = fromPairRow; k < toPairRow; k++) {
        int y0 = k * 2;
        if (y0 < h) {
            write_y_row(bgra + (size_t)y0 * (size_t)w * 4, yuv + (size_t)y0 * (size_t)w, w, yr, yg, yb, yo2);
        }
        int y1 = y0 + 1;
        if (y1 < h) {
            write_y_row(bgra + (size_t)y1 * (size_t)w * 4, yuv + (size_t)y1 * (size_t)w, w, yr, yg, yb, yo2);
        }
        int sampleY = y1 < h ? y1 : (h - 1);
        const uint8_t* uvSrc = bgra + (size_t)sampleY * (size_t)w * 4;
        size_t uvIdx = (size_t)k * (size_t)pairs;
        uint8_t* uDst = yuv + frameSize + (semiPlanar ? uvIdx * 2 : uvIdx);
        uint8_t* vDst = yuv + vPlaneBase + uvIdx;
        int l = 0;

#if ALH_HAVE_NEON
        for (; l + 7 < pairs && (l * 2 + 15) < w; l += 8) {
            const uint8_t* s = uvSrc + (size_t)l * 8;
            uint8x8x4_t p0 = vld4_u8(s);
            uint8x8x4_t p1 = vld4_u8(s + 32);
            // 取奇数像素 (2*l+1, 2*l+3, ..., 2*l+15)，与 C# 采样坐标完全一致
            uint8x8_t b8 = vuzp_u8(p0.val[0], p1.val[0]).val[1];
            uint8x8_t g8 = vuzp_u8(p0.val[1], p1.val[1]).val[1];
            uint8x8_t r8 = vuzp_u8(p0.val[2], p1.val[2]).val[1];

            int16x8_t b16 = vreinterpretq_s16_u16(vmovl_u8(b8));
            int16x8_t g16 = vreinterpretq_s16_u16(vmovl_u8(g8));
            int16x8_t r16 = vreinterpretq_s16_u16(vmovl_u8(r8));

            int32x4_t r_lo = vmovl_s16(vget_low_s16(r16));
            int32x4_t r_hi = vmovl_s16(vget_high_s16(r16));
            int32x4_t g_lo = vmovl_s16(vget_low_s16(g16));
            int32x4_t g_hi = vmovl_s16(vget_high_s16(g16));
            int32x4_t b_lo = vmovl_s16(vget_low_s16(b16));
            int32x4_t b_hi = vmovl_s16(vget_high_s16(b16));

            int32x4_t u_lo = vaddq_s32(vshrq_n_s32(vmlaq_s32(vmlaq_s32(vmlaq_s32(v_128, v_ur, r_lo), v_ug, g_lo), v_ub, b_lo), 8), v_128);
            int32x4_t u_hi = vaddq_s32(vshrq_n_s32(vmlaq_s32(vmlaq_s32(vmlaq_s32(v_128, v_ur, r_hi), v_ug, g_hi), v_ub, b_hi), 8), v_128);
            int32x4_t v_lo = vaddq_s32(vshrq_n_s32(vmlaq_s32(vmlaq_s32(vmlaq_s32(v_128, v_vr, r_lo), v_vg, g_lo), v_vb, b_lo), 8), v_128);
            int32x4_t v_hi = vaddq_s32(vshrq_n_s32(vmlaq_s32(vmlaq_s32(vmlaq_s32(v_128, v_vr, r_hi), v_vg, g_hi), v_vb, b_hi), 8), v_128);

            uint8x8_t uOut = pack_clamp_s32_to_u8(u_lo, u_hi);
            uint8x8_t vOut = pack_clamp_s32_to_u8(v_lo, v_hi);
            if (semiPlanar) {
                uint8x8x2_t uvPair = { { uOut, vOut } };
                vst2_u8(uDst + (size_t)l * 2, uvPair);
            } else {
                vst1_u8(uDst + l, uOut);
                vst1_u8(vDst + l, vOut);
            }
        }
#endif

        for (; l < pairs; l++) {
            int xCol = l * 2 + 1;
            if (xCol >= w) xCol = w - 1;
            const uint8_t* p = uvSrc + (size_t)xCol * 4;
            int32_t b = p[0];
            int32_t g = p[1];
            int32_t r = p[2];
            uint8_t uVal = clamp_u8(((ur * r + ug * g + ub * b + 128) >> 8) + 128);
            uint8_t vVal = clamp_u8(((vr * r + vg * g + vb * b + 128) >> 8) + 128);
            if (semiPlanar) {
                uDst[l * 2] = uVal;
                uDst[l * 2 + 1] = vVal;
            } else {
                uDst[l] = uVal;
                vDst[l] = vVal;
            }
        }
    }
}

ALH_EXPORT void alh_resize_bgra_rows(
    const uint8_t* src,
    int srcW,
    int srcH,
    int srcStride,
    uint8_t* dst,
    int dstW,
    int dstH,
    int dstStride,
    int fromY,
    int toY) {
    if (!src || !dst || !valid_bgra(srcW, srcH, srcStride) ||
        !valid_bgra(dstW, dstH, dstStride) || fromY >= toY) return;
    if (fromY < 0) fromY = 0;
    if (toY > dstH) toY = dstH;

    // 大幅缩小时（>=2x）采用整数区域均值采样，避免锯齿且单次顺序读完源像素
    if (srcW >= dstW * 2 && srcH >= (int64_t)dstH * 2) {
        for (int y = fromY; y < toY; y++) {
            int sy0 = (int)((int64_t)y * srcH / dstH);
            int sy1 = (int)((int64_t)(y + 1) * srcH / dstH);
            if (sy1 <= sy0) sy1 = sy0 + 1;
            if (sy1 > srcH) sy1 = srcH;
            uint8_t* out = dst + (size_t)y * (size_t)dstStride;
            int x = 0;
#if ALH_HAVE_NEON
            if (srcW == dstW * 2 && srcH == (int64_t)dstH * 2) {
                const uint8_t* a = src + (size_t)sy0 * srcStride;
                const uint8_t* b = a + srcStride;
                for (; x <= dstW - 8; x += 8) {
                    uint8x16x4_t top = vld4q_u8(a + (size_t)x * 8);
                    uint8x16x4_t bot = vld4q_u8(b + (size_t)x * 8);
                    uint8x8x4_t pixels;
                    for (int c = 0; c < 3; c++)
                        pixels.val[c] = vrshrn_n_u16(vpadalq_u8(vpaddlq_u8(top.val[c]), bot.val[c]), 2);
                    pixels.val[3] = vdup_n_u8(255);
                    vst4_u8(out + (size_t)x * 4, pixels);
                }
            }
#endif
            for (; x < dstW; x++) {
                int sx0 = (int)((int64_t)x * srcW / dstW);
                int sx1 = (int)((int64_t)(x + 1) * srcW / dstW);
                if (sx1 <= sx0) sx1 = sx0 + 1;
                if (sx1 > srcW) sx1 = srcW;
                uint64_t sb = 0, sg = 0, sr = 0;
                uint64_t cnt = 0;
                for (int sy = sy0; sy < sy1; sy++) {
                    const uint8_t* srow = src + (size_t)sy * (size_t)srcStride + (size_t)sx0 * 4;
                    int span = sx1 - sx0;
                    for (int k = 0; k < span; k++) {
                        sb += srow[0];
                        sg += srow[1];
                        sr += srow[2];
                        srow += 4;
                    }
                    cnt += (uint32_t)span;
                }
                uint64_t half = cnt >> 1;
                out[x * 4 + 0] = (uint8_t)((sb + half) / cnt);
                out[x * 4 + 1] = (uint8_t)((sg + half) / cnt);
                out[x * 4 + 2] = (uint8_t)((sr + half) / cnt);
                out[x * 4 + 3] = 255;
            }
        }
        return;
    }

    // 双线性插值（8-bit 定点 256 级，最大乘积 255*256*256 = 16.7M，无溢出风险）
    enum { CHUNK = 256 };
    int x0Tab[CHUNK];
    int x1Tab[CHUNK];
    uint16_t wxTab[CHUNK];
    const double scaleX = (double)srcW / (double)dstW;
    const double scaleY = (double)srcH / (double)dstH;
    const int maxX = srcW - 1;
    const int maxY = srcH - 1;

    for (int xBase = 0; xBase < dstW; xBase += CHUNK) {
        int count = dstW - xBase;
        if (count > CHUNK) count = CHUNK;
        for (int i = 0; i < count; i++) {
            double sx = ((double)(xBase + i) + 0.5) * scaleX - 0.5;
            if (sx <= 0.0) {
                x0Tab[i] = 0;
                x1Tab[i] = 0;
                wxTab[i] = 0;
            } else if (sx >= (double)maxX) {
                x0Tab[i] = maxX;
                x1Tab[i] = maxX;
                wxTab[i] = 0;
            } else {
                int x0 = (int)sx;
                int wx = (int)((sx - (double)x0) * 256.0 + 0.5);
                if (wx >= 256) {
                    x0Tab[i] = x0 + 1 <= maxX ? x0 + 1 : maxX;
                    x1Tab[i] = x0Tab[i];
                    wxTab[i] = 0;
                } else {
                    x0Tab[i] = x0;
                    x1Tab[i] = x0 + 1 <= maxX ? x0 + 1 : maxX;
                    wxTab[i] = (uint16_t)wx;
                }
            }
        }

        for (int y = fromY; y < toY; y++) {
            double sy = ((double)y + 0.5) * scaleY - 0.5;
            int y0, y1;
            uint32_t wy;
            if (sy <= 0.0) {
                y0 = y1 = 0;
                wy = 0;
            } else if (sy >= (double)maxY) {
                y0 = y1 = maxY;
                wy = 0;
            } else {
                y0 = (int)sy;
                uint32_t w = (uint32_t)((sy - (double)y0) * 256.0 + 0.5);
                if (w >= 256) {
                    y0 = y1 = (y0 + 1 <= maxY ? y0 + 1 : maxY);
                    wy = 0;
                } else {
                    y1 = y0 + 1 <= maxY ? y0 + 1 : maxY;
                    wy = w;
                }
            }
            uint32_t iwy = 256u - wy;
            const uint8_t* row0 = src + (size_t)y0 * (size_t)srcStride;
            const uint8_t* row1 = src + (size_t)y1 * (size_t)srcStride;
            uint8_t* out = dst + (size_t)y * (size_t)dstStride + (size_t)xBase * 4;

#if ALH_HAVE_NEON
            for (int i = 0; i < count; i++) {
                uint32_t wx = wxTab[i];
                uint32_t iwx = 256u - wx;
                const uint8_t* p00 = row0 + (size_t)x0Tab[i] * 4;
                const uint8_t* p01 = row0 + (size_t)x1Tab[i] * 4;
                const uint8_t* p10 = row1 + (size_t)x0Tab[i] * 4;
                const uint8_t* p11 = row1 + (size_t)x1Tab[i] * 4;
                uint16x4_t v00 = load_bgra4_u16(p00);
                uint16x4_t v01 = load_bgra4_u16(p01);
                uint16x4_t v10 = load_bgra4_u16(p10);
                uint16x4_t v11 = load_bgra4_u16(p11);
                uint32x4_t top = vmlaq_n_u32(vmull_n_u16(v00, (uint16_t)iwx), vmovl_u16(v01), wx);
                uint32x4_t bot = vmlaq_n_u32(vmull_n_u16(v10, (uint16_t)iwx), vmovl_u16(v11), wx);
                uint32x4_t mix = vaddq_u32(vmulq_n_u32(top, iwy), vmulq_n_u32(bot, wy));
                mix = vshrq_n_u32(vaddq_u32(mix, vdupq_n_u32(32768u)), 16);
                uint8_t* q = out + (size_t)i * 4;
                q[0] = (uint8_t)vgetq_lane_u32(mix, 0);
                q[1] = (uint8_t)vgetq_lane_u32(mix, 1);
                q[2] = (uint8_t)vgetq_lane_u32(mix, 2);
                q[3] = 255;
            }
#else
            for (int i = 0; i < count; i++) {
                uint32_t wx = wxTab[i];
                uint32_t iwx = 256u - wx;
                const uint8_t* p00 = row0 + (size_t)x0Tab[i] * 4;
                const uint8_t* p01 = row0 + (size_t)x1Tab[i] * 4;
                const uint8_t* p10 = row1 + (size_t)x0Tab[i] * 4;
                const uint8_t* p11 = row1 + (size_t)x1Tab[i] * 4;
                uint32_t tb = p00[0] * iwx + p01[0] * wx;
                uint32_t tg = p00[1] * iwx + p01[1] * wx;
                uint32_t tr = p00[2] * iwx + p01[2] * wx;
                uint32_t bb = p10[0] * iwx + p11[0] * wx;
                uint32_t bg = p10[1] * iwx + p11[1] * wx;
                uint32_t br = p10[2] * iwx + p11[2] * wx;
                uint8_t* q = out + (size_t)i * 4;
                q[0] = (uint8_t)((tb * iwy + bb * wy + 32768u) >> 16);
                q[1] = (uint8_t)((tg * iwy + bg * wy + 32768u) >> 16);
                q[2] = (uint8_t)((tr * iwy + br * wy + 32768u) >> 16);
                q[3] = 255;
            }
#endif
        }
    }
}

ALH_EXPORT void alh_bgra_to_nchw_rows(
    const uint8_t* src,
    int srcStride,
    int w,
    int h,
    int isRgba,
    int wp,
    int hp,
    float* dst,
    int fromY,
    int toY) {
    if (!src || !dst || !valid_bgra(w, h, srcStride) || !valid_planes(wp, hp, dst) ||
        wp < w || hp < h || fromY >= toY) return;
    if (fromY < 0) fromY = 0;
    if (toY > hp) toY = hp;

    float lut[256];
    for (int i = 0; i < 256; i++) lut[i] = (float)i / 255.0f;

    const int rOff = isRgba ? 0 : 2;
    const int bOff = isRgba ? 2 : 0;
    const size_t plane = (size_t)wp * (size_t)hp;
    float* rBase = dst;
    float* gBase = dst + plane;
    float* bBase = dst + plane * 2;

    for (int y = fromY; y < toY; y++) {
        int sy = y < h ? y : (h - 1);
        const uint8_t* srow = src + (size_t)sy * (size_t)srcStride;
        size_t off = (size_t)y * (size_t)wp;
        float* rDst = rBase + off;
        float* gDst = gBase + off;
        float* bDst = bBase + off;
        for (int x = 0; x < w; x++) {
            rDst[x] = lut[srow[rOff]];
            gDst[x] = lut[srow[1]];
            bDst[x] = lut[srow[bOff]];
            srow += 4;
        }
        if (w < wp) {
            float rl = rDst[w - 1];
            float gl = gDst[w - 1];
            float bl = bDst[w - 1];
            for (int x = w; x < wp; x++) {
                rDst[x] = rl;
                gDst[x] = gl;
                bDst[x] = bl;
            }
        }
    }
}

#if defined(__aarch64__)
static inline uint16x4_t quantize4(const float* ptr) {
    // FMAXNM maps NaN to zero. FRINTI uses the same rounding mode as nearbyintf.
    float32x4_t v = vmaxnmq_f32(vld1q_f32(ptr), vdupq_n_f32(0));
    v = vminq_f32(v, vdupq_n_f32(1));
    return vmovn_u32(vcvtq_u32_f32(vrndiq_f32(vmulq_n_f32(v, 255))));
}

static inline uint8x8_t quantize8(const float* ptr) {
    return vmovn_u16(vcombine_u16(quantize4(ptr), quantize4(ptr + 4)));
}
#endif

ALH_EXPORT void alh_nchw_to_bgra_rows(
    const float* planes,
    int planeW,
    int planeH,
    uint8_t* dst,
    int dstStride,
    int dstX,
    int dstY,
    int srcX,
    int srcY,
    int copyW,
    int copyH,
    int zeroTailW,
    int fromY,
    int toY) {
    if (!planes || !dst || !valid_planes(planeW, planeH, planes) || fromY >= toY ||
        srcX < 0 || srcY < 0 || dstX < 0 || dstY < 0 || copyH <= 0 ||
        copyH > planeH - srcY || dstY > INT32_MAX - copyH) return;
    if (copyW < 0) copyW = 0;
    if (zeroTailW < 0) zeroTailW = 0;
    if (fromY < 0) fromY = 0;
    if (toY > copyH) toY = copyH;
    if (copyW > planeW - srcX || (int64_t)dstX + copyW + zeroTailW > dstStride / 4 ||
        !valid_bgra(dstX + copyW + zeroTailW, dstY + copyH, dstStride)) return;

    const size_t plane = (size_t)planeW * (size_t)planeH;
    const float* rBase = planes;
    const float* gBase = planes + plane;
    const float* bBase = planes + plane * 2;

    for (int ry = fromY; ry < toY; ry++) {
        size_t i0 = (size_t)(srcY + ry) * (size_t)planeW + (size_t)srcX;
        const float* rPtr = rBase + i0;
        const float* gPtr = gBase + i0;
        const float* bPtr = bBase + i0;
        uint8_t* out = dst + (size_t)(dstY + ry) * (size_t)dstStride + (size_t)dstX * 4;
        int rx = 0;
#if defined(__aarch64__)
        for (; rx <= copyW - 8; rx += 8) {
            uint8x8x4_t pixels = {{ quantize8(bPtr + rx), quantize8(gPtr + rx),
                                    quantize8(rPtr + rx), vdup_n_u8(255) }};
            vst4_u8(out, pixels);
            out += 32;
        }
#endif
        for (; rx < copyW; rx++) {
            out[0] = float01_to_u8(bPtr[rx]);
            out[1] = float01_to_u8(gPtr[rx]);
            out[2] = float01_to_u8(rPtr[rx]);
            out[3] = 255;
            out += 4;
        }
        for (int rx = 0; rx < zeroTailW; rx++) {
            out[0] = 0;
            out[1] = 0;
            out[2] = 0;
            out[3] = 255;
            out += 4;
        }
    }
}

// CPU twin of MotionTrajectory.At / Active / Trace. Keep Q8 displacement,
// signed truncation, half-step placement and edge weights identical to C#.
static inline int motion_mix(const int32_t *v, int right, int down, int fx, int fy) {
    int top = v[0]*(24-fx) + v[right]*fx;
    int bottom = v[down]*(24-fx) + v[down+right]*fx;
    return (top*(24-fy) + bottom*fy) / 576;
}

static inline uint8_t motion_trace(const uint8_t *src, int w, int h, int x, int y,
                                   int dx, int dy, int alpha, int original) {
    int extent = abs(dx) > abs(dy) ? abs(dx) : abs(dy);
    if (extent < 32) return (uint8_t)original;
    int steps = (extent + 255) >> 8;
    if (steps > 22) steps = 22;
    int sx = dx / steps, sy = dy / steps;
    int px = x*256 + sx/2, py = y*256 + sy/2;
    int sum = 0, weight = 0;
    for (int k = steps; k > 0; k--, px += sx, py += sy) {
        if ((unsigned)px >= (unsigned)(w-1)*256 || (unsigned)py >= (unsigned)(h-1)*256) break;
        int at = (py >> 8)*w + (px >> 8), u = px & 255, t = py & 255;
        int a = src[at], b = src[at+w];
        int top = (a<<8) + (src[at+1]-a)*u;
        int bottom = (b<<8) + (src[at+w+1]-b)*u;
        sum += (((top<<8) + (bottom-top)*t + 32768) >> 16)*k;
        weight += k;
    }
    if (!weight) return (uint8_t)original;
    int blurred = (sum + weight/2) / weight;
    return (uint8_t)((original*(255-alpha) + blurred*alpha + 127) / 255);
}

// [first,end) is measured in even luma rows. Each concurrent call writes
// disjoint Y, U, V ranges. No retained pointers or native worker threads.
ALH_EXPORT int alh_motion_sample_rows(const uint8_t *src, int src_len, uint8_t *dst, int dst_len,
        int width, int height, const int32_t *vectors, int count, const uint32_t *cells,
        int cell_count, int first, int end) {
    if (!src || !dst || src == dst || !vectors || !cells ||
        width < 2 || height < 2 || width > 16384 || height > 16384 ||
        first < 0 || end <= first || end > height || ((width | height | first | end) & 1)) return -1;
    int cols = (width+23)/24, rows = (height+23)/24, stride = (width+7)/8;
    int size = width*height*3/2;
    if (src_len < size || dst_len < size || count != cols*rows ||
        cell_count != stride*((height+7)/8)) return -1;
    // The smoothing limit is 44 pixels. Bound arithmetic even for malformed fields.
    int begin = (first > 12 ? (first-12)/24 : 0);
    int last = (end-1)/24+2;
    if (last > rows) last = rows;
    for (int i = 2*cols*begin; i < 2*cols*last; i++)
        if (vectors[i] < -32768 || vectors[i] > 32768) return -1;
    for (int plane = 0; plane < 3; plane++) {
        int div = plane ? 2 : 1, w = width/div, h = height/div;
        for (int y = first/div; y < end/div; y++) {
            int gy = y*div > 4 ? y*div-4 : 0, fy = gy & 7;
            int vy = y*div > 12 ? y*div-12 : 0, r = vy/24;
            int down = r+1 < rows ? 2*cols : 0;
            for (int x = 0; x < w; x++) {
                int i = y*w+x, gx = x*div > 4 ? x*div-4 : 0;
                uint32_t cell = cells[(gy/8)*stride + gx/8];
                if (!cell) { dst[i] = src[i]; continue; }
                int alpha = 255;
                if (cell != UINT32_MAX) {
                    int fx = gx & 7;
                    uint32_t pair = (cell & 0x00ff00ffu)*(8-fx) + ((cell>>8) & 0x00ff00ffu)*fx;
                    alpha = ((pair & 65535)*(8-fy) + (pair>>16)*fy) >> 6;
                    if (!alpha) { dst[i] = src[i]; continue; }
                }
                int vx = x*div > 12 ? x*div-12 : 0, c = vx/24;
                const int32_t *v = vectors + 2*(r*cols+c);
                int right = c+1 < cols ? 2 : 0;
                int dx = -motion_mix(v, right, down, vx%24, vy%24)/div;
                int dy = -motion_mix(v+1, right, down, vx%24, vy%24)/div;
                dst[i] = motion_trace(src, w, h, x, y, dx, dy, alpha, src[i]);
            }
        }
        src += w*h;
        dst += w*h;
    }
    return 0;
}

// ---------------------------------------------------------------------------
// I420 linear exposure blend (exact integer parity with MotionExposure.cs)
// flags: bit 0 = has_past (past non-null), bit 1 = include_output (sampled result)
// ---------------------------------------------------------------------------
ALH_EXPORT int alh_motion_blend_i420(
    const uint8_t* src,
    const uint8_t* past,
    uint8_t* output,
    int size,
    int flags,
    int weight) {
    if (!src || !output || size <= 0 || weight < 0 || weight > 4096) return -1;
    const int has_past = (flags & 1) != 0;
    const int include_out = (flags & 2) != 0;
    if (has_past && !past) return -1;
    if (has_past && include_out && weight > 2048) return -1;

    if (has_past && !include_out) {
        const int inv = 4096 - weight;
        for (int i = 0; i < size; i++) {
            output[i] = (uint8_t)(((int)src[i] * inv + (int)past[i] * weight + 2048) / 4096);
        }
    } else if (!has_past && include_out) {
        for (int i = 0; i < size; i++) {
            int s = (int)src[i];
            int delta = (int)output[i] - s;
            output[i] = (uint8_t)((s * 4096 + delta * weight + 2048) / 4096);
        }
    } else if (has_past && include_out) {
        for (int i = 0; i < size; i++) {
            int s = (int)src[i];
            int delta = (int)past[i] + (int)output[i] - 2 * s;
            output[i] = (uint8_t)((s * 4096 + delta * weight + 2048) / 4096);
        }
    } else {
        memcpy(output, src, (size_t)size);
    }
    return 0;
}

// ---------------------------------------------------------------------------
// On-demand dlopen EGL/GLES 3.1 compute bridge (zero DT_NEEDED graphics libs)
// Return codes: 0=ok, 1=canceled, -1=arg, -2=unsupported, -3=timeout, -4=error
// ---------------------------------------------------------------------------
#if defined(__ANDROID__)

typedef struct {
    int ready;
    void* lib_egl;
    void* lib_gles;
    EGLDisplay (*eglGetDisplay)(EGLNativeDisplayType);
    EGLBoolean (*eglInitialize)(EGLDisplay, EGLint*, EGLint*);
    EGLBoolean (*eglChooseConfig)(EGLDisplay, const EGLint*, EGLConfig*, EGLint, EGLint*);
    EGLContext (*eglCreateContext)(EGLDisplay, EGLConfig, EGLContext, const EGLint*);
    EGLSurface (*eglCreatePbufferSurface)(EGLDisplay, EGLConfig, const EGLint*);
    EGLContext (*eglGetCurrentContext)(void);
    EGLBoolean (*eglMakeCurrent)(EGLDisplay, EGLSurface, EGLSurface, EGLContext);
    EGLBoolean (*eglDestroySurface)(EGLDisplay, EGLSurface);
    EGLBoolean (*eglDestroyContext)(EGLDisplay, EGLContext);
    EGLBoolean (*eglTerminate)(EGLDisplay);
    EGLint (*eglGetError)(void);
    void (*glGetIntegerv)(GLenum, GLint*);
    GLuint (*glCreateShader)(GLenum);
    void (*glShaderSource)(GLuint, GLsizei, const GLchar* const*, const GLint*);
    void (*glCompileShader)(GLuint);
    void (*glGetShaderiv)(GLuint, GLenum, GLint*);
    void (*glGetShaderInfoLog)(GLuint, GLsizei, GLsizei*, GLchar*);
    void (*glDeleteShader)(GLuint);
    GLuint (*glCreateProgram)(void);
    void (*glAttachShader)(GLuint, GLuint);
    void (*glLinkProgram)(GLuint);
    void (*glGetProgramiv)(GLuint, GLenum, GLint*);
    void (*glGetProgramInfoLog)(GLuint, GLsizei, GLsizei*, GLchar*);
    void (*glDeleteProgram)(GLuint);
    void (*glUseProgram)(GLuint);
    GLint (*glGetUniformLocation)(GLuint, const GLchar*);
    void (*glUniform3i)(GLint, GLint, GLint, GLint);
    void (*glGenBuffers)(GLsizei, GLuint*);
    void (*glBindBuffer)(GLenum, GLuint);
    void (*glBufferData)(GLenum, GLsizeiptr, const void*, GLenum);
    void (*glBindBufferBase)(GLenum, GLuint, GLuint);
    void* (*glMapBufferRange)(GLenum, GLintptr, GLsizeiptr, GLbitfield);
    GLboolean (*glUnmapBuffer)(GLenum);
    GLenum (*glGetError)(void);
    void (*glDispatchCompute)(GLuint, GLuint, GLuint);
    void (*glMemoryBarrier)(GLbitfield);
    GLsync (*glFenceSync)(GLenum, GLbitfield);
    GLenum (*glClientWaitSync)(GLsync, GLbitfield, GLuint64);
    void (*glDeleteSync)(GLsync);
} AlhGlesApi;

static pthread_once_t g_gles_once = PTHREAD_ONCE_INIT;
static AlhGlesApi g_gles;

static void alh_gles_load_once(void) {
    memset(&g_gles, 0, sizeof(g_gles));
    g_gles.lib_egl = dlopen("libEGL.so", RTLD_LAZY);
    g_gles.lib_gles = dlopen("libGLESv3.so", RTLD_LAZY);
    if (!g_gles.lib_egl || !g_gles.lib_gles) return;

#define LOAD_SYM(lib, name) \
    do { *(void**)(&g_gles.name) = dlsym(lib, #name); if (!g_gles.name) return; } while (0)

    LOAD_SYM(g_gles.lib_egl, eglGetDisplay);
    LOAD_SYM(g_gles.lib_egl, eglInitialize);
    LOAD_SYM(g_gles.lib_egl, eglChooseConfig);
    LOAD_SYM(g_gles.lib_egl, eglCreateContext);
    LOAD_SYM(g_gles.lib_egl, eglCreatePbufferSurface);
    LOAD_SYM(g_gles.lib_egl, eglGetCurrentContext);
    LOAD_SYM(g_gles.lib_egl, eglMakeCurrent);
    LOAD_SYM(g_gles.lib_egl, eglDestroySurface);
    LOAD_SYM(g_gles.lib_egl, eglDestroyContext);
    LOAD_SYM(g_gles.lib_egl, eglTerminate);
    LOAD_SYM(g_gles.lib_egl, eglGetError);

    LOAD_SYM(g_gles.lib_gles, glGetIntegerv);
    LOAD_SYM(g_gles.lib_gles, glCreateShader);
    LOAD_SYM(g_gles.lib_gles, glShaderSource);
    LOAD_SYM(g_gles.lib_gles, glCompileShader);
    LOAD_SYM(g_gles.lib_gles, glGetShaderiv);
    LOAD_SYM(g_gles.lib_gles, glGetShaderInfoLog);
    LOAD_SYM(g_gles.lib_gles, glDeleteShader);
    LOAD_SYM(g_gles.lib_gles, glCreateProgram);
    LOAD_SYM(g_gles.lib_gles, glAttachShader);
    LOAD_SYM(g_gles.lib_gles, glLinkProgram);
    LOAD_SYM(g_gles.lib_gles, glGetProgramiv);
    LOAD_SYM(g_gles.lib_gles, glGetProgramInfoLog);
    LOAD_SYM(g_gles.lib_gles, glDeleteProgram);
    LOAD_SYM(g_gles.lib_gles, glUseProgram);
    LOAD_SYM(g_gles.lib_gles, glGetUniformLocation);
    LOAD_SYM(g_gles.lib_gles, glUniform3i);
    LOAD_SYM(g_gles.lib_gles, glGenBuffers);
    LOAD_SYM(g_gles.lib_gles, glBindBuffer);
    LOAD_SYM(g_gles.lib_gles, glBufferData);
    LOAD_SYM(g_gles.lib_gles, glBindBufferBase);
    LOAD_SYM(g_gles.lib_gles, glMapBufferRange);
    LOAD_SYM(g_gles.lib_gles, glUnmapBuffer);
    LOAD_SYM(g_gles.lib_gles, glGetError);
    LOAD_SYM(g_gles.lib_gles, glDispatchCompute);
    LOAD_SYM(g_gles.lib_gles, glMemoryBarrier);
    LOAD_SYM(g_gles.lib_gles, glFenceSync);
    LOAD_SYM(g_gles.lib_gles, glClientWaitSync);
    LOAD_SYM(g_gles.lib_gles, glDeleteSync);
#undef LOAD_SYM
    g_gles.ready = 1;
}

typedef struct {
    EGLDisplay display;
    EGLSurface surface;
    EGLContext context;
    int initialized;
    int bound;
    int w;
    int h;
    int size;
    int lengths[4];
    GLuint buffers[4];
} AlhMotionGles;

static void alh_set_err(char* err, int err_cap, const char* msg) {
    if (!err || err_cap <= 0 || !msg) return;
    snprintf(err, (size_t)err_cap, "%s", msg);
}

static inline int alh_align4(int n) { return (n + 3) & ~3; }

static inline int alh_canceled(const volatile int* flag) {
    return flag && __atomic_load_n(flag, __ATOMIC_ACQUIRE) != 0;
}

static double alh_now_sec(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (double)ts.tv_sec + (double)ts.tv_nsec * 1e-9;
}

ALH_EXPORT void alh_motion_gles_destroy(void* handle) {
    AlhMotionGles* ctx = (AlhMotionGles*)handle;
    if (!ctx) return;
    if (ctx->initialized && g_gles.ready) {
        ctx->initialized = 0;
        if (ctx->bound) {
            g_gles.eglMakeCurrent(ctx->display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
            ctx->bound = 0;
        }
        if (ctx->surface != EGL_NO_SURFACE) g_gles.eglDestroySurface(ctx->display, ctx->surface);
        if (ctx->context != EGL_NO_CONTEXT) g_gles.eglDestroyContext(ctx->display, ctx->context);
        g_gles.eglTerminate(ctx->display);
    }
    free(ctx);
}

static int alh_gles_transfer(AlhMotionGles* ctx, int slot, const uint8_t* up, uint8_t* down,
                             char* err, int err_cap) {
    int n = ctx->lengths[slot];
    int al = alh_align4(n);
    int is_read = (slot == 3);
    g_gles.glBindBuffer(GL_SHADER_STORAGE_BUFFER, ctx->buffers[slot]);
    void* ptr = g_gles.glMapBufferRange(
        GL_SHADER_STORAGE_BUFFER, 0, (GLsizeiptr)al,
        is_read ? GL_MAP_READ_BIT : (GL_MAP_WRITE_BIT | GL_MAP_INVALIDATE_BUFFER_BIT));
    if (!ptr) {
        if (err && err_cap > 0) {
            snprintf(err, (size_t)err_cap, "GPU buffer map failed slot=%d err=0x%X",
                     slot, (unsigned)g_gles.glGetError());
        }
        return -4;
    }
    if (is_read) {
        memcpy(down, ptr, (size_t)n);
    } else {
        memcpy(ptr, up, (size_t)n);
        if (al > n) memset((uint8_t*)ptr + n, 0, (size_t)(al - n));
    }
    if (!g_gles.glUnmapBuffer(GL_SHADER_STORAGE_BUFFER)) {
        alh_set_err(err, err_cap, "GPU buffer unmap lost");
        return -4;
    }
    return 0;
}

ALH_EXPORT void* alh_motion_gles_create(int w, int h, const char* kernel,
                                        int* out_code, char* err, int err_cap) {
    if (out_code) *out_code = -4;
    if (err && err_cap > 0) err[0] = '\0';
    if (w < 2 || h < 2 || ((w | h) & 1) != 0 || (int64_t)w * h > 4096LL * 2160LL || !kernel || !kernel[0]) {
        if (out_code) *out_code = -1;
        alh_set_err(err, err_cap, "Invalid dimensions or kernel");
        return NULL;
    }
    pthread_once(&g_gles_once, alh_gles_load_once);
    if (!g_gles.ready) {
        if (out_code) *out_code = -2;
        alh_set_err(err, err_cap, "System EGL/GLESv3 3.1 symbols unavailable");
        return NULL;
    }

    AlhMotionGles* ctx = (AlhMotionGles*)calloc(1, sizeof(AlhMotionGles));
    if (!ctx) {
        alh_set_err(err, err_cap, "Out of memory");
        return NULL;
    }
    ctx->display = EGL_NO_DISPLAY;
    ctx->surface = EGL_NO_SURFACE;
    ctx->context = EGL_NO_CONTEXT;
    ctx->w = w;
    ctx->h = h;
    ctx->size = (int)((int64_t)w * h * 3 / 2);
    ctx->lengths[0] = ctx->size;
    ctx->lengths[1] = ((w + 23) / 24) * ((h + 23) / 24) * 8;
    ctx->lengths[2] = ((w + 7) / 8) * ((h + 7) / 8);
    ctx->lengths[3] = ctx->size;

    ctx->display = g_gles.eglGetDisplay(EGL_DEFAULT_DISPLAY);
    EGLint egl_maj = 0, egl_min = 0;
    if (ctx->display == EGL_NO_DISPLAY || !g_gles.eglInitialize(ctx->display, &egl_maj, &egl_min)) {
        alh_set_err(err, err_cap, "EGL init failed");
        free(ctx);
        return NULL;
    }
    ctx->initialized = 1;

    EGLConfig cfg = NULL;
    EGLint count = 0;
    const EGLint attrs[] = {
        EGL_SURFACE_TYPE, EGL_PBUFFER_BIT,
        EGL_RENDERABLE_TYPE, 0x40, // EGL_OPENGL_ES3_BIT
        EGL_NONE
    };
    if (!g_gles.eglChooseConfig(ctx->display, attrs, &cfg, 1, &count) || count == 0) {
        if (out_code) *out_code = -2;
        alh_set_err(err, err_cap, "No ES 3 offscreen pbuffer config");
        alh_motion_gles_destroy(ctx);
        return NULL;
    }

    const EGLint ctx_attrs[] = { EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE };
    const EGLint pb_attrs[] = { EGL_WIDTH, 1, EGL_HEIGHT, 1, EGL_NONE };
    ctx->context = g_gles.eglCreateContext(ctx->display, cfg, EGL_NO_CONTEXT, ctx_attrs);
    ctx->surface = g_gles.eglCreatePbufferSurface(ctx->display, cfg, pb_attrs);
    if (ctx->context == EGL_NO_CONTEXT || ctx->surface == EGL_NO_SURFACE ||
        g_gles.eglGetCurrentContext() != EGL_NO_CONTEXT ||
        !g_gles.eglMakeCurrent(ctx->display, ctx->surface, ctx->surface, ctx->context)) {
        alh_set_err(err, err_cap, "Cannot bind private EGL context");
        alh_motion_gles_destroy(ctx);
        return NULL;
    }
    ctx->bound = 1;

    GLint gl_maj = 0, gl_min = 0;
    g_gles.glGetIntegerv(GL_MAJOR_VERSION, &gl_maj);
    g_gles.glGetIntegerv(GL_MINOR_VERSION, &gl_min);
    if (gl_maj * 10 + gl_min < 31) {
        if (out_code) *out_code = -2;
        alh_set_err(err, err_cap, "Requires OpenGL ES 3.1");
        alh_motion_gles_destroy(ctx);
        return NULL;
    }

    GLuint shader = g_gles.glCreateShader(GL_COMPUTE_SHADER);
    g_gles.glShaderSource(shader, 1, &kernel, NULL);
    g_gles.glCompileShader(shader);
    GLint ok = 0;
    g_gles.glGetShaderiv(shader, GL_COMPILE_STATUS, &ok);
    if (!ok) {
        char log[512];
        log[0] = '\0';
        g_gles.glGetShaderInfoLog(shader, sizeof(log), NULL, log);
        g_gles.glDeleteShader(shader);
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "Shader compile failed: %s", log);
        alh_motion_gles_destroy(ctx);
        return NULL;
    }

    GLuint program = g_gles.glCreateProgram();
    g_gles.glAttachShader(program, shader);
    g_gles.glLinkProgram(program);
    g_gles.glDeleteShader(shader);
    g_gles.glGetProgramiv(program, GL_LINK_STATUS, &ok);
    if (!ok) {
        char log[512];
        log[0] = '\0';
        g_gles.glGetProgramInfoLog(program, sizeof(log), NULL, log);
        g_gles.glDeleteProgram(program);
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "Shader link failed: %s", log);
        alh_motion_gles_destroy(ctx);
        return NULL;
    }

    g_gles.glUseProgram(program);
    GLint dims_loc = g_gles.glGetUniformLocation(program, "dims");
    if (dims_loc < 0) {
        g_gles.glDeleteProgram(program);
        alh_set_err(err, err_cap, "Shader uniform dims missing");
        alh_motion_gles_destroy(ctx);
        return NULL;
    }
    g_gles.glUniform3i(dims_loc, w, h, ctx->size);
    g_gles.glGenBuffers(4, ctx->buffers);
    for (int i = 0; i < 4; i++) {
        g_gles.glBindBuffer(GL_SHADER_STORAGE_BUFFER, ctx->buffers[i]);
        g_gles.glBufferData(GL_SHADER_STORAGE_BUFFER, (GLsizeiptr)alh_align4(ctx->lengths[i]),
                            NULL, i == 3 ? GL_STREAM_READ : GL_STREAM_DRAW);
        g_gles.glBindBufferBase(GL_SHADER_STORAGE_BUFFER, (GLuint)i, ctx->buffers[i]);
    }

    GLenum gl_err = g_gles.glGetError();
    if (gl_err != GL_NO_ERROR) {
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "OpenGL ES 0x%X", (unsigned)gl_err);
        alh_motion_gles_destroy(ctx);
        return NULL;
    }

    if (!g_gles.eglMakeCurrent(ctx->display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT)) {
        alh_set_err(err, err_cap, "EGL context release failed");
        alh_motion_gles_destroy(ctx);
        return NULL;
    }
    ctx->bound = 0;
    if (out_code) *out_code = 0;
    return ctx;
}

ALH_EXPORT int alh_motion_gles_sample(
    void* handle,
    const uint8_t* src, int src_len,
    const uint8_t* vec, int vec_len,
    const uint8_t* act, int act_len,
    uint8_t* dst, int dst_len,
    const volatile int* cancel_flag,
    char* err, int err_cap) {
    if (err && err_cap > 0) err[0] = '\0';
    AlhMotionGles* ctx = (AlhMotionGles*)handle;
    if (!ctx || !ctx->initialized || !g_gles.ready || !src || !vec || !act || !dst ||
        src_len < ctx->lengths[0] || vec_len != ctx->lengths[1] ||
        act_len != ctx->lengths[2] || dst_len < ctx->lengths[3]) {
        alh_set_err(err, err_cap, "Invalid sample arguments");
        return -1;
    }
    if (alh_canceled(cancel_flag)) return 1;
    if (g_gles.eglGetCurrentContext() != EGL_NO_CONTEXT ||
        !g_gles.eglMakeCurrent(ctx->display, ctx->surface, ctx->surface, ctx->context)) {
        alh_set_err(err, err_cap, "Cannot bind EGL context");
        return -4;
    }
    ctx->bound = 1;

    int rc = 0;
    if ((rc = alh_gles_transfer(ctx, 0, src, NULL, err, err_cap)) != 0 ||
        (rc = alh_gles_transfer(ctx, 1, vec, NULL, err, err_cap)) != 0 ||
        (rc = alh_gles_transfer(ctx, 2, act, NULL, err, err_cap)) != 0) {
        goto cleanup;
    }

    GLenum gl_err = g_gles.glGetError();
    if (gl_err != GL_NO_ERROR) {
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "OpenGL ES 0x%X", (unsigned)gl_err);
        rc = -4;
        goto cleanup;
    }
    if (alh_canceled(cancel_flag)) { rc = 1; goto cleanup; }

    int groups = (ctx->size + 255) / 256;
    int cols = groups < 1024 ? groups : 1024;
    g_gles.glDispatchCompute((GLuint)cols, (GLuint)((groups + cols - 1) / cols), 1);
    g_gles.glMemoryBarrier(GL_BUFFER_UPDATE_BARRIER_BIT);
    gl_err = g_gles.glGetError();
    if (gl_err != GL_NO_ERROR) {
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "OpenGL ES 0x%X", (unsigned)gl_err);
        rc = -4;
        goto cleanup;
    }

    GLsync fence = g_gles.glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    if (!fence) {
        alh_set_err(err, err_cap, "glFenceSync failed");
        rc = -4;
        goto cleanup;
    }
    double start = alh_now_sec();
    while (1) {
        if (alh_canceled(cancel_flag)) { rc = 1; break; }
        GLenum st = g_gles.glClientWaitSync(fence, GL_SYNC_FLUSH_COMMANDS_BIT, 10000000ULL);
        if (st == GL_ALREADY_SIGNALED || st == GL_CONDITION_SATISFIED) break;
        if (st != GL_TIMEOUT_EXPIRED || (alh_now_sec() - start) >= 2.0) {
            alh_set_err(err, err_cap, "GPU sync failed or timed out");
            rc = -3;
            break;
        }
    }
    g_gles.glDeleteSync(fence);
    if (rc != 0) goto cleanup;

    if (alh_canceled(cancel_flag)) { rc = 1; goto cleanup; }
    if ((rc = alh_gles_transfer(ctx, 3, NULL, dst, err, err_cap)) != 0) goto cleanup;
    gl_err = g_gles.glGetError();
    if (gl_err != GL_NO_ERROR) {
        if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "OpenGL ES 0x%X", (unsigned)gl_err);
        rc = -4;
    }

cleanup:
    if (!g_gles.eglMakeCurrent(ctx->display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT)) {
        if (rc == 0) {
            alh_set_err(err, err_cap, "EGL context release failed");
            rc = -4;
        }
    }
    ctx->bound = 0;
    return rc;
}

#else

ALH_EXPORT void* alh_motion_gles_create(int w, int h, const char* kernel,
                                        int* out_code, char* err, int err_cap) {
    (void)w; (void)h; (void)kernel;
    if (out_code) *out_code = -2;
    if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "Unsupported platform");
    return NULL;
}

ALH_EXPORT int alh_motion_gles_sample(void* handle,
    const uint8_t* src, int src_len, const uint8_t* vec, int vec_len,
    const uint8_t* act, int act_len, uint8_t* dst, int dst_len,
    const volatile int* cancel_flag, char* err, int err_cap) {
    (void)handle; (void)src; (void)src_len; (void)vec; (void)vec_len;
    (void)act; (void)act_len; (void)dst; (void)dst_len; (void)cancel_flag;
    if (err && err_cap > 0) snprintf(err, (size_t)err_cap, "Unsupported platform");
    return -2;
}

ALH_EXPORT void alh_motion_gles_destroy(void* handle) { (void)handle; }

#endif
