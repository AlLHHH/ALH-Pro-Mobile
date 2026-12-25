#include <math.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>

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

static inline uint16x4_t load_bgra4_u16(const uint8_t* p) {
    uint32_t raw;
    memcpy(&raw, p, sizeof(raw));
    return vget_low_u16(vmovl_u8(vreinterpret_u8_u32(vdup_n_u32(raw))));
}
#endif

ALH_EXPORT const char* alh_pix_build_tag(void) {
    return "2026-12-25-neon-v2";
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
    if (!yBase || !uBase || !vBase || !dst || w <= 0 || from >= to) return;

#if ALH_HAVE_NEON
    const int fast_uv_planar = (yPix == 1 && uPix == 1 && vPix == 1);
    const int fast_uv_semi = (yPix == 1 && uPix == 2 && vPix == 2);
    const int32x4_t v_yk = vdupq_n_s32(yk);
    const int32x4_t v_yo = vdupq_n_s32(yo);
    const int32x4_t v_rv = vdupq_n_s32(rv);
    const int32x4_t v_ngu = vdupq_n_s32(-gu);
    const int32x4_t v_ngv = vdupq_n_s32(-gv);
    const int32x4_t v_bu = vdupq_n_s32(bu);
    const int32x4_t v_128 = vdupq_n_s32(128);
    const uint8x8_t v_alpha = vdup_n_u8(255);
#endif

    for (int i = from; i < to; i++) {
        int64_t yOff = (int64_t)i * yRow;
        int64_t uOff = (int64_t)(i >> 1) * uRow;
        int64_t vOff = (int64_t)(i >> 1) * vRow;
        int rowOk = (yOff >= 0) && (yOff + (int64_t)(w - 1) * yPix < yLen);
        const uint8_t* ptr = yBase + yOff;
        uint8_t* out = dst + (size_t)i * (size_t)w * 4;
        int j = 0;

#if ALH_HAVE_NEON
        if (rowOk && (fast_uv_planar || fast_uv_semi) && uOff >= 0 && vOff >= 0) {
            for (; j + 7 < w; j += 8) {
                int half = j >> 1;
                int64_t ui = uOff + (int64_t)half * uPix;
                int64_t vi = vOff + (int64_t)half * vPix;
                uint8x8_t u4x8, v4x8;
                if (fast_uv_planar) {
                    if (ui + 7 >= uLen || vi + 7 >= vLen) break;
                    u4x8 = vld1_u8(uBase + ui);
                    v4x8 = vld1_u8(vBase + vi);
                } else {
                    if (ui + 15 >= uLen || vi + 15 >= vLen) break;
                    uint8x8x2_t u2 = vld2_u8(uBase + ui);
                    uint8x8x2_t v2 = vld2_u8(vBase + vi);
                    u4x8 = u2.val[0];
                    v4x8 = v2.val[0];
                }
                // 把 4 个 UV 样本复制成 [c0,c0,c1,c1,c2,c2,c3,c3]
                uint8x8_t uRep = vzip_u8(u4x8, u4x8).val[0];
                uint8x8_t vRep = vzip_u8(v4x8, v4x8).val[0];
                uint8x8_t y8 = vld1_u8(ptr + j);

                int16x8_t y16 = vreinterpretq_s16_u16(vmovl_u8(y8));
                int16x8_t u16 = vreinterpretq_s16_u16(vmovl_u8(uRep));
                int16x8_t v16 = vreinterpretq_s16_u16(vmovl_u8(vRep));

                int32x4_t y_lo = vmulq_s32(v_yk, vsubq_s32(vmovl_s16(vget_low_s16(y16)), v_yo));
                int32x4_t y_hi = vmulq_s32(v_yk, vsubq_s32(vmovl_s16(vget_high_s16(y16)), v_yo));
                int32x4_t u_lo = vsubq_s32(vmovl_s16(vget_low_s16(u16)), v_128);
                int32x4_t u_hi = vsubq_s32(vmovl_s16(vget_high_s16(u16)), v_128);
                int32x4_t v_lo = vsubq_s32(vmovl_s16(vget_low_s16(v16)), v_128);
                int32x4_t v_hi = vsubq_s32(vmovl_s16(vget_high_s16(v16)), v_128);

                int32x4_t rOff_lo = vmlaq_s32(v_128, v_rv, v_lo);
                int32x4_t rOff_hi = vmlaq_s32(v_128, v_rv, v_hi);
                int32x4_t gOff_lo = vmlaq_s32(vmlaq_s32(v_128, v_ngu, u_lo), v_ngv, v_lo);
                int32x4_t gOff_hi = vmlaq_s32(vmlaq_s32(v_128, v_ngu, u_hi), v_ngv, v_hi);
                int32x4_t bOff_lo = vmlaq_s32(v_128, v_bu, u_lo);
                int32x4_t bOff_hi = vmlaq_s32(v_128, v_bu, u_hi);

                int32x4_t b_lo = vshrq_n_s32(vaddq_s32(y_lo, bOff_lo), 8);
                int32x4_t b_hi = vshrq_n_s32(vaddq_s32(y_hi, bOff_hi), 8);
                int32x4_t g_lo = vshrq_n_s32(vaddq_s32(y_lo, gOff_lo), 8);
                int32x4_t g_hi = vshrq_n_s32(vaddq_s32(y_hi, gOff_hi), 8);
                int32x4_t r_lo = vshrq_n_s32(vaddq_s32(y_lo, rOff_lo), 8);
                int32x4_t r_hi = vshrq_n_s32(vaddq_s32(y_hi, rOff_hi), 8);

                uint8x8x4_t bgra;
                bgra.val[0] = pack_clamp_s32_to_u8(b_lo, b_hi);
                bgra.val[1] = pack_clamp_s32_to_u8(g_lo, g_hi);
                bgra.val[2] = pack_clamp_s32_to_u8(r_lo, r_hi);
                bgra.val[3] = v_alpha;
                vst4_u8(out + (size_t)j * 4, bgra);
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
    const int32x4_t v_yr = vdupq_n_s32(yr);
    const int32x4_t v_yg = vdupq_n_s32(yg);
    const int32x4_t v_yb = vdupq_n_s32(yb);
    const int32x4_t v_yo2 = vdupq_n_s32(yo2);
    const int32x4_t v_128 = vdupq_n_s32(128);
    for (; j + 7 < w; j += 8) {
        uint8x8x4_t px = vld4_u8(bgraRow + (size_t)j * 4);
        int16x8_t b16 = vreinterpretq_s16_u16(vmovl_u8(px.val[0]));
        int16x8_t g16 = vreinterpretq_s16_u16(vmovl_u8(px.val[1]));
        int16x8_t r16 = vreinterpretq_s16_u16(vmovl_u8(px.val[2]));

        int32x4_t acc_lo = vmlaq_s32(v_128, v_yr, vmovl_s16(vget_low_s16(r16)));
        acc_lo = vmlaq_s32(acc_lo, v_yg, vmovl_s16(vget_low_s16(g16)));
        acc_lo = vmlaq_s32(acc_lo, v_yb, vmovl_s16(vget_low_s16(b16)));
        acc_lo = vaddq_s32(vshrq_n_s32(acc_lo, 8), v_yo2);

        int32x4_t acc_hi = vmlaq_s32(v_128, v_yr, vmovl_s16(vget_high_s16(r16)));
        acc_hi = vmlaq_s32(acc_hi, v_yg, vmovl_s16(vget_high_s16(g16)));
        acc_hi = vmlaq_s32(acc_hi, v_yb, vmovl_s16(vget_high_s16(b16)));
        acc_hi = vaddq_s32(vshrq_n_s32(acc_hi, 8), v_yo2);

        vst1_u8(yDst + j, pack_clamp_s32_to_u8(acc_lo, acc_hi));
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
    if (!bgra || !yuv || w <= 0 || h <= 0 || fromPairRow >= toPairRow) return;
    size_t frameSize = (size_t)w * (size_t)h;
    int pairs = (w + 1) / 2;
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
    if (!src || !dst || srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0 || fromY >= toY) return;
    if (fromY < 0) fromY = 0;
    if (toY > dstH) toY = dstH;

    // 大幅缩小时（>=2x）采用整数区域均值采样，避免锯齿且单次顺序读完源像素
    if (srcW >= dstW * 2 && srcH >= dstH * 2) {
        for (int y = fromY; y < toY; y++) {
            int sy0 = (int)((int64_t)y * srcH / dstH);
            int sy1 = (int)((int64_t)(y + 1) * srcH / dstH);
            if (sy1 <= sy0) sy1 = sy0 + 1;
            if (sy1 > srcH) sy1 = srcH;
            uint8_t* out = dst + (size_t)y * (size_t)dstStride;
            for (int x = 0; x < dstW; x++) {
                int sx0 = (int)((int64_t)x * srcW / dstW);
                int sx1 = (int)((int64_t)(x + 1) * srcW / dstW);
                if (sx1 <= sx0) sx1 = sx0 + 1;
                if (sx1 > srcW) sx1 = srcW;
                uint32_t sb = 0, sg = 0, sr = 0;
                uint32_t cnt = 0;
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
                uint32_t half = cnt >> 1;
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
    if (!src || !dst || w <= 0 || h <= 0 || wp < w || hp < h || fromY >= toY) return;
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
    if (!planes || !dst || planeW <= 0 || planeH <= 0 || fromY >= toY) return;
    if (copyW < 0) copyW = 0;
    if (zeroTailW < 0) zeroTailW = 0;
    if (fromY < 0) fromY = 0;
    if (toY > copyH) toY = copyH;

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
        for (int rx = 0; rx < copyW; rx++) {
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
