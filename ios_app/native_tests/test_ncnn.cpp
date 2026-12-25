// test_ncnn.cpp — Linux harness for alh_ncnn.cpp against real model files.
// Usage: test_ncnn <models_dir>   (dir containing upx/ and video/)
#include "alh_engine.h"

#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <string>
#include <vector>

static int g_pass = 0, g_fail = 0;

static double now_ms() {
    using namespace std::chrono;
    return duration_cast<duration<double, std::milli>>(
               steady_clock::now().time_since_epoch())
        .count();
}

// Gradient + bright square, opaque.
static std::vector<uint8_t> make_image(int w, int h, int sq_x, int sq_y,
                                       int sq) {
    std::vector<uint8_t> img((size_t)w * h * 4);
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) {
            uint8_t* p = &img[((size_t)y * w + x) * 4];
            p[0] = (uint8_t)(40 + 160 * x / std::max(1, w - 1));
            p[1] = (uint8_t)(40 + 160 * y / std::max(1, h - 1));
            p[2] = 90;
            p[3] = 255;
            if (x >= sq_x && x < sq_x + sq && y >= sq_y && y < sq_y + sq) {
                p[0] = p[1] = p[2] = 245;
            }
        }
    return img;
}

struct Stats {
    double mean = 0, var = 0;
    int nonzero = 0;
};

static Stats stats_of(const std::vector<uint8_t>& img) {
    Stats s;
    size_t n = img.size() / 4;
    double sum = 0, sum2 = 0;
    for (size_t i = 0; i < n; i++)
        for (int c = 0; c < 3; c++) {
            double v = img[i * 4 + c];
            sum += v;
            sum2 += v * v;
            if (v > 0) s.nonzero++;
        }
    s.mean = sum / (n * 3);
    s.var = sum2 / (n * 3) - s.mean * s.mean;
    return s;
}

static void check_upscale(const char* name, int kind, int model, int scale,
                          int tile_cap, const std::vector<uint8_t>& in, int w,
                          int h) {
    std::vector<uint8_t> out((size_t)w * scale * h * scale * 4, 0);
    volatile float progress = 0;
    double t0 = now_ms();
    int rc = alhios_upscale_rgba(kind, model, scale, tile_cap, in.data(), w, h,
                                 out.data(), nullptr, &progress);
    double ms = now_ms() - t0;
    Stats si = stats_of(in), so = stats_of(out);
    bool ok = rc == 0 && so.nonzero > 0 && so.var > 100 &&
              std::fabs(so.mean - si.mean) < 45 && progress > 0.99f;
    std::printf("[%s] %-28s rc=%d %dx%d->%dx%d mean %.1f->%.1f var=%.0f "
                "%.0fms backend=%d\n",
                ok ? "PASS" : "FAIL", name, rc, w, h, w * scale, h * scale,
                si.mean, so.mean, so.var, ms, alhios_backend_active());
    if (ok) g_pass++; else g_fail++;
}

// Bright-square centroid x (threshold on R).
static double centroid_x(const std::vector<uint8_t>& img, int w, int h) {
    double sx = 0, sw = 0;
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) {
            double v = img[((size_t)y * w + x) * 4];
            double weight = v > 200 ? v - 200 : 0;
            sx += weight * x;
            sw += weight;
        }
    return sw > 0 ? sx / sw : -1;
}

static void check_rife(const char* name, int model, int half) {
    const int w = 128, h = 96, sq = 24;
    auto a = make_image(w, h, 32, 36, sq);  // square center x = 44
    auto b = make_image(w, h, 64, 36, sq);  // square center x = 76
    // Darken background so the square dominates the centroid.
    for (auto* img : {&a, &b})
        for (size_t i = 0; i < img->size() / 4; i++) {
            uint8_t* p = &(*img)[i * 4];
            if (p[0] != 245) { p[0] = 30; p[1] = 30; p[2] = 40; }
        }
    std::vector<uint8_t> out((size_t)w * h * 4, 0);
    double t0 = now_ms();
    int rc = alhios_rife_rgba(model, 0, half, 0.5f, a.data(), b.data(), w, h,
                              out.data(), nullptr);
    double ms = now_ms() - t0;
    double cx = centroid_x(out, w, h);
    Stats so = stats_of(out);
    bool ok = rc == 0 && cx > 44 + 8 && cx < 76 - 8 && so.nonzero > 0;
    std::printf("[%s] %-28s rc=%d centroid_x=%.1f (expect ~60, in 52..68) "
                "mean=%.1f %.0fms backend=%d\n",
                ok ? "PASS" : "FAIL", name, rc, cx, so.mean, ms,
                alhios_backend_active());
    if (ok) g_pass++; else g_fail++;
}

int main(int argc, char** argv) {
    if (argc < 2) {
        std::fprintf(stderr, "usage: %s <models_dir>\n", argv[0]);
        return 2;
    }
    alhios_set_model_dir(argv[1]);
    alhios_set_backend(2); // CPU only: deterministic on this Linux box
    alhios_set_threads(4);

    auto img = make_image(64, 48, 20, 14, 16);
    auto small = make_image(32, 32, 10, 10, 10);

    // Photo models 0..4
    check_upscale("photo general x2", 0, 0, 2, 0, img, 64, 48);
    check_upscale("photo general x4", 0, 0, 4, 0, img, 64, 48);
    check_upscale("photo general x3", 0, 0, 3, 0, img, 64, 48);
    check_upscale("photo anime x2(param)", 0, 1, 2, 0, img, 64, 48);
    check_upscale("photo anime x4", 0, 1, 4, 0, img, 64, 48);
    check_upscale("photo lsdir x4", 0, 2, 4, 0, img, 64, 48);
    check_upscale("photo cugan x4", 0, 3, 4, 0, img, 64, 48);
    check_upscale("photo cugan x2", 0, 3, 2, 0, img, 64, 48);
    check_upscale("photo x4plus x4 (32px)", 0, 4, 4, 0, small, 32, 32);
    // Video models
    check_upscale("video general x2(param)", 1, 0, 2, 0, img, 64, 48);
    check_upscale("video general x4", 1, 0, 4, 0, img, 64, 48);
    check_upscale("video anime x2", 1, 1, 2, 0, img, 64, 48);
    // Forced tiling: 160x120 with tile_cap 96 (margin 32 -> 2x2 tiles)
    auto big = make_image(160, 120, 60, 45, 30);
    check_upscale("photo general x2 tiled96", 0, 0, 2, 96, big, 160, 120);
    check_upscale("photo cugan x2 tiled96", 0, 3, 2, 96, big, 160, 120);

    // Alpha preservation
    {
        auto aimg = make_image(48, 36, 16, 10, 12);
        for (size_t i = 0; i < aimg.size() / 4; i++) aimg[i * 4 + 3] = 128;
        std::vector<uint8_t> out((size_t)96 * 72 * 4, 0);
        int rc = alhios_upscale_rgba(0, 0, 2, 0, aimg.data(), 48, 36,
                                     out.data(), nullptr, nullptr);
        int a_mid = out[((size_t)36 * 96 + 48) * 4 + 3];
        bool ok = rc == 0 && std::abs(a_mid - 128) <= 2;
        std::printf("[%s] %-28s rc=%d alpha_mid=%d (expect 128)\n",
                    ok ? "PASS" : "FAIL", "photo general x2 alpha", rc, a_mid);
        if (ok) g_pass++; else g_fail++;
    }
    // Cancel + arg validation + native scale + backend state
    {
        std::vector<uint8_t> out((size_t)128 * 96 * 4, 0);
        volatile int cancel = 1;
        int rc = alhios_upscale_rgba(0, 0, 2, 0, img.data(), 64, 48,
                                     out.data(), &cancel, nullptr);
        bool ok = rc == 1 && alhios_photo_model_native_scale(3) == 4 &&
                  alhios_photo_model_native_scale(9) == 0 &&
                  alhios_backend_active() == 2;
        std::printf("[%s] %-28s rc=%d backend=%d\n", ok ? "PASS" : "FAIL",
                    "cancel/native-scale/backend", rc,
                    alhios_backend_active());
        if (ok) g_pass++; else g_fail++;
    }

    // RIFE both models + half-res-flow variant
    check_rife("rife413 t=0.5", 0, 0);
    check_rife("rife413 halfres t=0.5", 0, 1);
    check_rife("rife46 t=0.5", 1, 0);
    check_rife("rife46 halfres t=0.5", 1, 1);

    // Reset + rerun one model (cache rebuild path)
    alhios_reset_sessions();
    check_upscale("photo general x2 post-reset", 0, 0, 2, 0, img, 64, 48);

    std::printf("SUMMARY: %d passed, %d failed\n", g_pass, g_fail);
    return g_fail == 0 ? 0 : 1;
}
