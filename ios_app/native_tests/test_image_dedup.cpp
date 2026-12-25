// Native tests for alh_image.cpp + alh_dedup.cpp (Linux harness).
// Build/run via run_image_dedup_test.sh. Prints PASS/FAIL per check and
// exits non-zero on any failure.
#include "../ios/Runner/Native/alh_engine.h"

#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

static int g_failures = 0;
static int g_checks = 0;

#define CHECK(cond, name)                                                     \
    do {                                                                      \
        g_checks++;                                                           \
        if (cond) {                                                           \
            std::printf("PASS %s\n", name);                                   \
        } else {                                                              \
            std::printf("FAIL %s (line %d)\n", name, __LINE__);               \
            g_failures++;                                                     \
        }                                                                     \
    } while (0)

using Image = std::vector<uint8_t>;

static Image make_image(int w, int h, int seed = 0) {
    Image img((size_t)w * h * 4);
    uint32_t s = 1234567u + (uint32_t)seed * 2654435761u;
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) {
            s = s * 1664525u + 1013904223u;
            uint8_t* p = &img[((size_t)y * w + x) * 4];
            p[0] = (uint8_t)((x * 255) / std::max(1, w - 1));
            p[1] = (uint8_t)((y * 255) / std::max(1, h - 1));
            p[2] = (uint8_t)(((x + y) * 255) / std::max(1, w + h - 2));
            if ((x / 8 + y / 8) % 2) { p[0] ^= 0x40; p[2] ^= 0x20; }
            p[0] = (uint8_t)std::min(255, p[0] + (int)((s >> 24) & 7));
            p[3] = (uint8_t)(200 + (x % 56));  // non-opaque alpha pattern
        }
    return img;
}

static Image solid(int w, int h, uint8_t r, uint8_t g, uint8_t b, uint8_t a = 255) {
    Image img((size_t)w * h * 4);
    for (size_t i = 0; i < (size_t)w * h; i++) {
        img[i * 4 + 0] = r; img[i * 4 + 1] = g;
        img[i * 4 + 2] = b; img[i * 4 + 3] = a;
    }
    return img;
}

static bool alpha_unchanged(const Image& a, const Image& b) {
    if (a.size() != b.size()) return false;
    for (size_t i = 3; i < a.size(); i += 4)
        if (a[i] != b[i]) return false;
    return true;
}

static double mean_abs_rgb_diff(const Image& a, const Image& b) {
    double sum = 0;
    size_t n = 0;
    for (size_t i = 0; i < a.size(); i++) {
        if (i % 4 == 3) continue;
        sum += std::abs((int)a[i] - (int)b[i]);
        n++;
    }
    return n ? sum / (double)n : 0;
}

int main() {
    // ---------- resize ----------
    {
        Image src = solid(16, 12, 90, 140, 200, 77);
        Image dst((size_t)32 * 24 * 4, 0);
        int rc = alhios_resize_rgba(src.data(), 16, 12, dst.data(), 32, 24);
        bool solid_ok = rc == 0;
        for (size_t i = 0; i < dst.size(); i += 4)
            solid_ok &= dst[i] == 90 && dst[i + 1] == 140 && dst[i + 2] == 200 && dst[i + 3] == 77;
        CHECK(solid_ok, "resize upscale keeps solid colour+alpha");

        Image small((size_t)5 * 3 * 4, 0);
        rc = alhios_resize_rgba(src.data(), 16, 12, small.data(), 5, 3);
        solid_ok = rc == 0;
        for (size_t i = 0; i < small.size(); i += 4)
            solid_ok &= std::abs((int)small[i] - 90) <= 1 &&
                        std::abs((int)small[i + 1] - 140) <= 1 &&
                        std::abs((int)small[i + 2] - 200) <= 1;
        CHECK(solid_ok, "resize downscale keeps solid colour");

        Image grad = make_image(64, 48);
        Image same(grad.size(), 0);
        rc = alhios_resize_rgba(grad.data(), 64, 48, same.data(), 64, 48);
        CHECK(rc == 0 && same == grad, "resize same size is identity");
        CHECK(alhios_resize_rgba(nullptr, 4, 4, same.data(), 4, 4) < 0,
              "resize rejects null input");
        CHECK(alhios_resize_rgba(grad.data(), 64, 48, grad.data(), 32, 24) < 0,
              "resize rejects in-place size change");
        // Gradient midpoint stays near the source centre colour.
        Image big((size_t)128 * 96 * 4, 0);
        alhios_resize_rgba(grad.data(), 64, 48, big.data(), 128, 96);
        const uint8_t* c = &big[((size_t)48 * 128 + 64) * 4];
        CHECK(std::abs((int)c[0] - 128) < 40 && std::abs((int)c[1] - 128) < 40,
              "resize gradient centre plausible");
    }

    // ---------- postprocess ----------
    {
        const int W = 64, H = 48;
        Image base = make_image(W, H);
        Image img = base;
        alhios_postprocess_rgba(img.data(), W, H, 0, 0, 0, 0, 0, 0, 0);
        CHECK(img == base, "postprocess all-zero is exact identity");

        struct Case { const char* name; int dn, sh, cl, un, dh, dt, db; };
        const Case cases[] = {
            {"denoise1", 1, 0, 0, 0, 0, 0, 0}, {"denoise3", 3, 0, 0, 0, 0, 0, 0},
            {"sharpen", 0, 80, 0, 0, 0, 0, 0}, {"clarity", 0, 0, 80, 0, 0, 0, 0},
            {"unsharp", 0, 0, 0, 80, 0, 0, 0}, {"dehaze", 0, 0, 0, 0, 80, 0, 0},
            {"detail", 0, 0, 0, 0, 0, 80, 0},  {"deblur", 0, 0, 0, 0, 0, 0, 80},
            {"all combined", 2, 50, 50, 50, 50, 50, 50},
        };
        for (const Case& c : cases) {
            img = base;
            alhios_postprocess_rgba(img.data(), W, H, c.dn, c.sh, c.cl, c.un, c.dh, c.dt, c.db);
            char buf[128];
            std::snprintf(buf, sizeof(buf), "postprocess %s changes pixels, alpha kept", c.name);
            CHECK(mean_abs_rgb_diff(img, base) > 0.05 && alpha_unchanged(img, base), buf);
        }
        // Denoise strength ordering: level 3 moves pixels more than level 1.
        Image d1 = base, d3 = base;
        alhios_postprocess_rgba(d1.data(), W, H, 1, 0, 0, 0, 0, 0, 0);
        alhios_postprocess_rgba(d3.data(), W, H, 3, 0, 0, 0, 0, 0, 0);
        CHECK(mean_abs_rgb_diff(d3, base) > mean_abs_rgb_diff(d1, base),
              "denoise 3 stronger than denoise 1");
        // Solid colour: unsharp-family stages are no-ops on flat input,
        // dehaze shifts it (upstream formula), nothing crashes/clamps badly.
        Image flat = solid(32, 32, 120, 120, 120);
        Image f2 = flat;
        alhios_postprocess_rgba(f2.data(), 32, 32, 0, 100, 100, 100, 0, 100, 100);
        CHECK(mean_abs_rgb_diff(f2, flat) < 1.0, "postprocess flat image stays flat (no dehaze)");
        // Out-of-range params are clamped, not UB.
        img = base;
        alhios_postprocess_rgba(img.data(), W, H, 99, 500, -5, 500, 500, 500, 500);
        CHECK(alpha_unchanged(img, base), "postprocess clamps out-of-range params");
        alhios_postprocess_rgba(nullptr, W, H, 1, 1, 1, 1, 1, 1, 1);
        CHECK(true, "postprocess null is safe");
    }

    // ---------- blur prescale ----------
    {
        Image img = make_image(256, 256);
        CHECK(alhios_blur_prescale_factor(img.data(), 256, 256, 2) == 1.0f, "prescale off=1.0");
        CHECK(alhios_blur_prescale_factor(img.data(), 256, 256, 3) == 0.5f, "prescale fixed50=0.5");
        CHECK(alhios_blur_prescale_factor(img.data(), 256, 256, 4) == 0.25f, "prescale fixed25=0.25");
        CHECK(alhios_blur_prescale_factor(img.data(), 256, 256, 5) == 0.75f, "prescale fixed75=0.75");
        CHECK(alhios_blur_prescale_factor(nullptr, 0, 0, 0) == 1.0f, "prescale invalid auto=1.0");

        // Sharp 8px checkerboard -> no prescale.
        Image sharp((size_t)256 * 256 * 4);
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++) {
                uint8_t v = ((x / 8 + y / 8) % 2) ? 235 : 20;
                uint8_t* p = &sharp[((size_t)y * 256 + x) * 4];
                p[0] = p[1] = p[2] = v; p[3] = 255;
            }
        float f_sharp = alhios_blur_prescale_factor(sharp.data(), 256, 256, 0);
        std::printf("INFO prescale sharp checker factor=%.2f\n", f_sharp);
        CHECK(f_sharp == 1.0f, "prescale auto sharp image = 1.0");

        // Same pattern rendered tiny then bicubic-upscaled = blurry/oversampled.
        Image tiny((size_t)32 * 32 * 4);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++) {
                uint8_t v = ((x / 2 + y / 2) % 2) ? 235 : 20;
                uint8_t* p = &tiny[((size_t)y * 32 + x) * 4];
                p[0] = p[1] = p[2] = v; p[3] = 255;
            }
        Image blurry((size_t)256 * 256 * 4);
        alhios_resize_rgba(tiny.data(), 32, 32, blurry.data(), 256, 256);
        float f_blur = alhios_blur_prescale_factor(blurry.data(), 256, 256, 0);
        std::printf("INFO prescale upscaled-blurry factor=%.2f\n", f_blur);
        CHECK(f_blur == 0.5f || f_blur == 0.25f, "prescale auto blurry image < 1.0");
        CHECK(alhios_blur_prescale_factor(blurry.data(), 256, 256, 1) == f_blur,
              "prescale legacy mode 1 = auto");
        // Small image guard: short side < 128 -> auto never prescales.
        Image small_blur((size_t)64 * 64 * 4);
        alhios_resize_rgba(tiny.data(), 32, 32, small_blur.data(), 64, 64);
        CHECK(alhios_blur_prescale_factor(small_blur.data(), 64, 64, 0) == 1.0f,
              "prescale auto small image guard = 1.0");
        // Flat image: no edges -> 1.0.
        Image flat = solid(256, 256, 128, 128, 128);
        CHECK(alhios_blur_prescale_factor(flat.data(), 256, 256, 0) == 1.0f,
              "prescale auto flat image = 1.0");
    }

    // ---------- YUV420p round trip ----------
    {
        const int W = 64, H = 48;
        // Smooth gradient (chroma subsampling loss on hard colour edges
        // is inherent to 4:2:0 and not what this check measures).
        Image src((size_t)W * H * 4);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++) {
                uint8_t* p = &src[((size_t)y * W + x) * 4];
                p[0] = (uint8_t)(x * 255 / (W - 1));
                p[1] = (uint8_t)(y * 255 / (H - 1));
                p[2] = (uint8_t)((x + y) * 255 / (W + H - 2));
                p[3] = 255;
            }
        std::vector<uint8_t> y(W * H), u(W / 2 * H / 2), v(W / 2 * H / 2);
        alhios_rgba_to_yuv420p(src.data(), W, H, y.data(), u.data(), v.data());
        Image back(src.size(), 0);
        alhios_yuv420p_to_rgba(y.data(), u.data(), v.data(), W, H, back.data());
        double mean = mean_abs_rgb_diff(src, back);
        int maxd = 0;
        for (size_t i = 0; i < src.size(); i++)
            if (i % 4 != 3) maxd = std::max(maxd, std::abs((int)src[i] - (int)back[i]));
        std::printf("INFO yuv roundtrip mean=%.3f max=%d\n", mean, maxd);
        CHECK(mean < 4.0 && maxd < 24, "yuv420p roundtrip error small");
        bool alpha_ok = true;
        for (size_t i = 3; i < back.size(); i += 4) alpha_ok &= back[i] == 255;
        CHECK(alpha_ok, "yuv420p to rgba alpha=255");
        // Known value: pure red -> Y~82, U~90, V~240 (BT.601 limited).
        Image red = solid(2, 2, 255, 0, 0);
        uint8_t ry[4], ru[1], rv[1];
        alhios_rgba_to_yuv420p(red.data(), 2, 2, ry, ru, rv);
        CHECK(std::abs((int)ry[0] - 82) <= 2 && std::abs((int)ru[0] - 90) <= 2 &&
                  std::abs((int)rv[0] - 240) <= 2,
              "yuv420p red matches BT.601 limited");
        // Grey -> neutral chroma.
        Image grey = solid(4, 4, 128, 128, 128);
        uint8_t gy[16], gu[4], gv[4];
        alhios_rgba_to_yuv420p(grey.data(), 4, 4, gy, gu, gv);
        CHECK(std::abs((int)gu[0] - 128) <= 1 && std::abs((int)gv[0] - 128) <= 1,
              "yuv420p grey chroma neutral");
    }

    // ---------- frame stats / dedup / scene cut ----------
    {
        const int W = 128, H = 96;
        Image a = make_image(W, H, 1);
        AlhiosFrameStats st{};
        int rc = alhios_frame_stats(a.data(), a.data(), W, H, 4.0, &st);
        std::printf("INFO identical stats sad=%.3f ssim=%.5f changed=%.3f hist=%.3f\n",
                    st.sad, st.ssim, st.changed_frac, st.hist_diff);
        CHECK(rc == 0 && st.sad == 0.0 && st.ssim > 0.999 && st.changed_frac == 0.0 &&
                  st.hist_diff == 0.0,
              "stats identical frames sad=0 ssim~1");
        CHECK(alhios_frame_stats(nullptr, a.data(), W, H, 4.0, &st) < 0,
              "stats rejects null");

        Image black = solid(W, H, 0, 0, 0);
        Image white = solid(W, H, 255, 255, 255);
        AlhiosFrameStats bw{};
        alhios_frame_stats(black.data(), white.data(), W, H, 4.0, &bw);
        std::printf("INFO black->white sad=%.1f ssim=%.4f changed=%.2f hist=%.2f\n",
                    bw.sad, bw.ssim, bw.changed_frac, bw.hist_diff);
        CHECK(bw.sad > 250 && bw.changed_frac == 1.0 && bw.hist_diff > 0.99,
              "stats black->white extreme");

        // Slight change: +2 brightness everywhere.
        Image a2 = a;
        for (size_t i = 0; i < a2.size(); i++)
            if (i % 4 != 3) a2[i] = (uint8_t)std::min(255, a2[i] + 2);
        AlhiosFrameStats slight{};
        alhios_frame_stats(a.data(), a2.data(), W, H, 4.0, &slight);
        std::printf("INFO slight sad=%.3f ssim=%.5f changed=%.3f\n",
                    slight.sad, slight.ssim, slight.changed_frac);
        CHECK(slight.sad > 1.0 && slight.sad < 3.0 && slight.ssim > 0.99,
              "stats slight change small sad high ssim");

        AlhiosDedupParams manual{};
        manual.level = 2; manual.algo = 1;
        manual.sad_thr = 3.0; manual.ssim_thr = 0.97;
        manual.protect_small_motion = 0;
        manual.hi = 12; manual.lo = 5; manual.frac = 0.33; manual.scene_thr = 0.01;

        AlhiosFrameStats ident{};
        alhios_frame_stats(a.data(), a.data(), W, H, 4.0, &ident);
        CHECK(alhios_dedup_decide(&ident, &manual) == 1, "dedup manual-ssim identical = dup");
        CHECK(alhios_dedup_decide(&slight, &manual) == 1, "dedup manual-ssim slight = dup");
        int bw_decide = alhios_dedup_decide(&bw, &manual);
        CHECK(bw_decide == 2, "dedup black->white = scene cut (2)");

        // Completely different but same histogram: inverted checkerboard.
        Image chk1((size_t)W * H * 4), chk2((size_t)W * H * 4);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++) {
                uint8_t v1 = ((x / 16 + y / 16) % 2) ? 230 : 25;
                uint8_t* p1 = &chk1[((size_t)y * W + x) * 4];
                uint8_t* p2 = &chk2[((size_t)y * W + x) * 4];
                p1[0] = p1[1] = p1[2] = v1; p1[3] = 255;
                p2[0] = p2[1] = p2[2] = (uint8_t)(255 - v1); p2[3] = 255;
            }
        AlhiosFrameStats inv{};
        alhios_frame_stats(chk1.data(), chk2.data(), W, H, 4.0, &inv);
        std::printf("INFO inverted sad=%.1f ssim=%.4f hist=%.3f decide=%d\n",
                    inv.sad, inv.ssim, inv.hist_diff, alhios_dedup_decide(&inv, &manual));
        CHECK(alhios_dedup_decide(&inv, &manual) == 0,
              "dedup inverted checker = new frame (0), not cut");

        // protect_small_motion: one macro block changes a lot, rest identical.
        Image moved = a;
        for (int y = 0; y < H / 4; y++)
            for (int x = 0; x < W / 4; x++) {
                uint8_t* p = &moved[((size_t)y * W + x) * 4];
                p[0] = (uint8_t)std::min(255, p[0] + 40);
                p[1] = (uint8_t)std::min(255, p[1] + 40);
                p[2] = (uint8_t)std::min(255, p[2] + 40);
            }
        AlhiosFrameStats mv{};
        alhios_frame_stats(a.data(), moved.data(), W, H, 4.0, &mv);
        std::printf("INFO small-motion sad=%.3f ssim=%.5f changed=%.4f\n",
                    mv.sad, mv.ssim, mv.changed_frac);
        AlhiosDedupParams prot = manual;
        prot.protect_small_motion = 1;
        CHECK(alhios_dedup_decide(&mv, &manual) == 1,
              "dedup small motion dup when protect off");
        CHECK(alhios_dedup_decide(&mv, &prot) == 0,
              "dedup small motion kept when protect on");

        // algo 2 mpdecimate: stats computed with sad_thr=lo.
        AlhiosDedupParams mp = manual; mp.algo = 2;
        AlhiosFrameStats ident_lo{}, slight_lo{}, inv_lo{};
        alhios_frame_stats(a.data(), a.data(), W, H, 5.0, &ident_lo);
        alhios_frame_stats(a.data(), a2.data(), W, H, 5.0, &slight_lo);
        alhios_frame_stats(chk1.data(), chk2.data(), W, H, 5.0, &inv_lo);
        CHECK(alhios_dedup_decide(&ident_lo, &mp) == 1, "dedup mpdecimate identical = dup");
        CHECK(alhios_dedup_decide(&slight_lo, &mp) == 1, "dedup mpdecimate slight = dup");
        CHECK(alhios_dedup_decide(&inv_lo, &mp) == 0, "dedup mpdecimate inverted = new");

        // algo 3 scene threshold: dup iff MAFD <= scene_thr.
        AlhiosDedupParams sc = manual; sc.algo = 3; sc.scene_thr = 0.01;
        CHECK(alhios_dedup_decide(&ident, &sc) == 1, "dedup scene-thr identical = dup");
        CHECK(alhios_dedup_decide(&slight, &sc) == 1, "dedup scene-thr slight(MAFD<0.01) = dup");
        sc.scene_thr = 0.001;
        CHECK(alhios_dedup_decide(&slight, &sc) == 0, "dedup scene-thr tight = new");

        // algo 0 content-fps fallback + level 0 smart + level 1 anime.
        AlhiosDedupParams a0 = manual; a0.algo = 0;
        CHECK(alhios_dedup_decide(&ident, &a0) == 1, "dedup algo0 identical = dup");
        for (int smart = 0; smart <= 2; smart++) {
            AlhiosDedupParams sm = manual; sm.level = 0; sm.smart = smart;
            char buf[96];
            std::snprintf(buf, sizeof(buf), "dedup smart=%d identical = dup, inverted = new", smart);
            CHECK(alhios_dedup_decide(&ident, &sm) == 1 &&
                      alhios_dedup_decide(&inv, &sm) == 0, buf);
        }
        AlhiosDedupParams an = manual; an.level = 1; an.anime = 1;
        CHECK(alhios_dedup_decide(&ident, &an) == 1, "dedup anime identical = dup");
        CHECK(alhios_dedup_decide(&inv, &an) == 0, "dedup anime inverted = new");
        CHECK(alhios_dedup_decide(nullptr, &manual) == 0 &&
                  alhios_dedup_decide(&ident, nullptr) == 0,
              "dedup null params safe");

        // Scene cut mapping: sceneCut 0..100 -> threshold/100 clamped 0.2..0.8.
        CHECK(alhios_is_scene_cut(&bw, 40) == 1, "scene cut black->white at 40");
        CHECK(alhios_is_scene_cut(&bw, 100) == 1, "scene cut black->white at 100 (clamp 0.8)");
        CHECK(alhios_is_scene_cut(&ident, 0) == 0, "scene cut identical at 0 = no");
        CHECK(alhios_is_scene_cut(&slight, 40) == 0, "scene cut slight change = no");
        CHECK(alhios_is_scene_cut(&inv, 40) == 0,
              "scene cut same-histogram inversion = no (upstream hist guard)");
        // Mid delta: grey 0 -> grey 140 (delta ~0.55, hist disjoint).
        Image g0 = solid(W, H, 0, 0, 0), g140 = solid(W, H, 140, 140, 140);
        AlhiosFrameStats mid{};
        alhios_frame_stats(g0.data(), g140.data(), W, H, 4.0, &mid);
        CHECK(alhios_is_scene_cut(&mid, 40) == 1, "scene cut delta0.55 at thr40 = yes");
        CHECK(alhios_is_scene_cut(&mid, 70) == 0, "scene cut delta0.55 at thr70 = no");
        CHECK(alhios_is_scene_cut(nullptr, 40) == 0, "scene cut null safe");
    }

    std::printf("%s: %d/%d checks passed\n", g_failures ? "FAIL" : "PASS",
                g_checks - g_failures, g_checks);
    return g_failures ? 1 : 0;
}
