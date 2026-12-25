// test_alh_frame.cpp —— alh_frame.cpp（ALH Frame iOS 重写内核）合成帧实测
// 128x96 YUV420p，白色方块黑底平移；三档位质心、静止帧、scene cut、
// dedup、v1 兼容、错误码、指纹/build_tag、threads 确定性。
#include "alh_api.h"

#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <vector>

static int g_fail = 0;
static void check(bool ok, const char* name, const std::string& detail = "") {
    std::printf("[%s] %s%s%s\n", ok ? "PASS" : "FAIL", name,
                detail.empty() ? "" : " -- ", detail.c_str());
    if (!ok) ++g_fail;
}

static const int W = 128, H = 96;
static const size_t YS = (size_t)W * H, CS = YS / 4, FS = YS * 3 / 2;

// 黑底 + 白色方块（16x16，中心 cx,48），UV 中性 128
static std::vector<uint8_t> make_block_frame(int cx) {
    std::vector<uint8_t> f(FS, 0);
    std::memset(f.data() + YS, 128, CS * 2);
    for (int y = 40; y < 56; ++y)
        for (int x = cx - 8; x < cx + 8; ++x)
            f[(size_t)y * W + x] = 255;
    return f;
}
// 纹理静止帧（棋盘+渐变），测静止一致性
static std::vector<uint8_t> make_texture_frame() {
    std::vector<uint8_t> f(FS, 0);
    for (int y = 0; y < H; ++y)
        for (int x = 0; x < W; ++x)
            f[(size_t)y * W + x] = (uint8_t)(((x / 8 + y / 8) % 2) ? 200 : 40);
    std::memset(f.data() + YS, 90, CS);
    std::memset(f.data() + YS + CS, 160, CS);
    return f;
}
static std::vector<uint8_t> make_solid(uint8_t yv) {
    std::vector<uint8_t> f(FS, yv);
    std::memset(f.data() + YS, 128, CS * 2);
    return f;
}

// Y 平面亮像素质心 x（阈值 128）
static double centroid_x(const uint8_t* y) {
    double sum = 0, wsum = 0;
    for (int yy = 0; yy < H; ++yy)
        for (int x = 0; x < W; ++x) {
            double w = y[(size_t)yy * W + x] > 128 ? y[(size_t)yy * W + x] - 128 : 0;
            sum += w * x; wsum += w;
        }
    return wsum > 0 ? sum / wsum : -1;
}
static double mean_y(const uint8_t* y) {
    double s = 0;
    for (size_t i = 0; i < YS; ++i) s += y[i];
    return s / YS;
}
static double mad_frames(const std::vector<uint8_t>& a, const uint8_t* b) {
    double s = 0;
    for (size_t i = 0; i < FS; ++i) s += std::abs((int)a[i] - (int)b[i]);
    return s / FS;
}

static AlhConfig make_cfg(int tier, int threads = 1, int flags = 0) {
    AlhConfig cfg{};
    cfg.abi_version = ALH_ABI_VERSION;
    cfg.struct_size = (int)sizeof(AlhConfig);
    cfg.tier = tier;
    cfg.width = W;
    cfg.height = H;
    cfg.threads = threads;
    cfg.flags = flags;
    cfg.scene_cut_thr = 0.f;
    cfg.dedup_thr = 0.f;
    return cfg;
}
static int interp(AlhCtx* ctx, const std::vector<uint8_t>& f0,
                  const std::vector<uint8_t>& f1, int n_out,
                  const float* times, std::vector<uint8_t>& out) {
    out.assign(FS * n_out, 0);
    return alh_interp_planes(ctx, f0.data(), f0.data() + YS, f0.data() + YS + CS,
                             f1.data(), f1.data() + YS, f1.data() + YS + CS,
                             n_out, times, out.data(), out.size());
}

int main() {
    std::printf("build_tag: %s\n", alh_build_tag());
    check(std::string(alh_build_tag()).find("rewrite") != std::string::npos,
          "build_tag marks rewrite");
    uint32_t fp[3] = {alh_tier_fingerprint(0), alh_tier_fingerprint(1),
                      alh_tier_fingerprint(2)};
    std::printf("fingerprints: Lite=%08x Standard=%08x Pro=%08x\n", fp[0], fp[1], fp[2]);
    check(fp[0] && fp[1] && fp[2] && fp[0] != fp[1] && fp[1] != fp[2] && fp[0] != fp[2],
          "tier fingerprints nonzero & distinct");
    check(alh_tier_fingerprint(99) == fp[1], "fingerprint invalid tier clamps to Standard");

    auto f_left = make_block_frame(20);    // 方块中心 x=20
    auto f_right = make_block_frame(44);   // 方块中心 x=44
    const char* tier_names[3] = {"Lite", "Standard", "Pro"};

    // 1) 三档位平移补帧：t=0.5 质心应在 32±4
    for (int tier = 0; tier < 3; ++tier) {
        AlhConfig cfg = make_cfg(tier, 4);
        AlhCtx* ctx = alh_create(&cfg);
        check(ctx != nullptr, (std::string("create ") + tier_names[tier]).c_str());
        std::vector<uint8_t> out;
        float t = 0.5f;
        int rc = interp(ctx, f_left, f_right, 1, &t, out);
        double cx = centroid_x(out.data());
        char buf[128];
        std::snprintf(buf, sizeof(buf), "rc=%d centroid_x=%.2f (expect 32+-4)", rc, cx);
        check(rc == 1 && cx >= 28 && cx <= 36,
              (std::string("moving block midpoint ") + tier_names[tier]).c_str(), buf);
        const AlhStats* st = alh_stats(ctx);
        std::snprintf(buf, sizeof(buf),
                      "pairs=%d frames_out=%d ms_total=%.2f peak_bytes=%llu",
                      st->pairs, st->frames_out, st->ms_total, st->peak_bytes);
        check(st->pairs == 1 && st->frames_out == 1 && st->ms_total > 0 &&
                  st->peak_bytes > 0,
              (std::string("stats filled ") + tier_names[tier]).c_str(), buf);
        alh_destroy(ctx);
    }

    // 2) 多帧均匀相位 n_out=3：质心单调递增且落在 20..44 之间
    {
        AlhConfig cfg = make_cfg(1, 2);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> out;
        int rc = interp(ctx, f_left, f_right, 3, nullptr, out);
        double c0 = centroid_x(out.data()), c1 = centroid_x(out.data() + FS),
               c2 = centroid_x(out.data() + 2 * FS);
        char buf[128];
        std::snprintf(buf, sizeof(buf), "rc=%d centroids=%.1f,%.1f,%.1f", rc, c0, c1, c2);
        check(rc == 3 && c0 < c1 && c1 < c2 && c0 > 20 && c2 < 44,
              "n_out=3 uniform phases monotonic", buf);
        alh_destroy(ctx);
    }

    // 3) 静止帧：中间帧与原帧近乎一致（dedup 默认开 → 原样复制）
    {
        auto tex = make_texture_frame();
        AlhConfig cfg = make_cfg(1);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> out;
        int rc = interp(ctx, tex, tex, 1, nullptr, out);
        double mad = mad_frames(tex, out.data());
        char buf[96];
        std::snprintf(buf, sizeof(buf), "rc=%d mad=%.3f dup=%d", rc, mad,
                      alh_stats(ctx)->dup_frames);
        check(rc == 1 && mad < 1.0, "static frame ~identical", buf);
        check(alh_stats(ctx)->dup_frames == 1, "dedup counted", buf);
        alh_destroy(ctx);
    }

    // 4) 静止帧 + DEDUP_OFF 优先于 ON：不判重，仍近乎一致（静帧保护/光流）
    {
        auto tex = make_texture_frame();
        AlhConfig cfg = make_cfg(2, 1, ALH_F_DEDUP_ON | ALH_F_DEDUP_OFF);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> out;
        int rc = interp(ctx, tex, tex, 1, nullptr, out);
        double mad = mad_frames(tex, out.data());
        char buf[96];
        std::snprintf(buf, sizeof(buf), "rc=%d mad=%.3f dup=%d", rc, mad,
                      alh_stats(ctx)->dup_frames);
        check(rc == 1 && mad < 2.0 && alh_stats(ctx)->dup_frames == 0,
              "DEDUP_OFF wins over ON, static still consistent", buf);
        alh_destroy(ctx);
    }

    // 5) scene cut 全黑→全白：不崩，输出取近端帧（t=0.25 近黑，t=0.75 近白）
    {
        auto black = make_solid(0), white = make_solid(255);
        AlhConfig cfg = make_cfg(1);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> out;
        float times[2] = {0.25f, 0.75f};
        int rc = interp(ctx, black, white, 2, times, out);
        double m0 = mean_y(out.data()), m1 = mean_y(out.data() + FS);
        char buf[128];
        std::snprintf(buf, sizeof(buf), "rc=%d mean_y=%.1f,%.1f cut=%d", rc, m0, m1,
                      alh_stats(ctx)->cut_frames);
        check(rc == 2 && m0 < 30 && m1 > 225 && alh_stats(ctx)->cut_frames == 2,
              "scene cut takes nearest frame", buf);
        alh_destroy(ctx);
    }

    // 6) SCENE_OFF：黑→白走光流/混合，不计 cut、不崩
    {
        auto black = make_solid(0), white = make_solid(255);
        AlhConfig cfg = make_cfg(0, 1, ALH_F_SCENE_OFF);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> out;
        int rc = interp(ctx, black, white, 1, nullptr, out);
        char buf[96];
        std::snprintf(buf, sizeof(buf), "rc=%d mean_y=%.1f cut=%d", rc,
                      mean_y(out.data()), alh_stats(ctx)->cut_frames);
        check(rc == 1 && alh_stats(ctx)->cut_frames == 0, "SCENE_OFF disables cut", buf);
        alh_destroy(ctx);
    }

    // 7) threads 确定性：1 线程 vs 4 线程逐字节一致
    {
        std::vector<uint8_t> out1, out4;
        AlhConfig c1 = make_cfg(2, 1), c4 = make_cfg(2, 4);
        AlhCtx* a = alh_create(&c1);
        AlhCtx* b = alh_create(&c4);
        interp(a, f_left, f_right, 1, nullptr, out1);
        interp(b, f_left, f_right, 1, nullptr, out4);
        check(out1 == out4, "threads=1 vs 4 deterministic (Pro)");
        alh_destroy(a); alh_destroy(b);
    }

    // 8) 错误码
    {
        AlhConfig bad = make_cfg(1); bad.width = 127;
        check(alh_create(&bad) == nullptr, "odd width create fails");
        bad = make_cfg(1); bad.abi_version = 99;
        check(alh_create(&bad) == nullptr, "bad abi create fails");
        check(alh_create(nullptr) == nullptr, "null cfg create fails");
        AlhConfig cfg = make_cfg(1);
        AlhCtx* ctx = alh_create(&cfg);
        std::vector<uint8_t> small(FS - 1);
        int rc = alh_interp_planes(ctx, f_left.data(), f_left.data() + YS,
                                   f_left.data() + YS + CS, f_right.data(),
                                   f_right.data() + YS, f_right.data() + YS + CS,
                                   1, nullptr, small.data(), small.size());
        check(rc == ALH_ERR_CAP, "small out_cap -> ALH_ERR_CAP");
        rc = alh_interp_planes(nullptr, f_left.data(), f_left.data() + YS,
                               f_left.data() + YS + CS, f_right.data(),
                               f_right.data() + YS, f_right.data() + YS + CS,
                               1, nullptr, small.data(), FS);
        check(rc == ALH_ERR_ARG, "null ctx -> ALH_ERR_ARG");
        AlhConfig bad2 = make_cfg(1); bad2.height = 95;
        check(alh_reconfigure(ctx, &bad2) == ALH_ERR_DIM, "reconfigure odd height -> ERR_DIM");
        alh_reset_sequence(ctx);
        check(alh_stats(ctx)->pairs == 0, "reset_sequence clears stats");
        alh_destroy(ctx);
        alh_destroy(nullptr);  // 不崩
    }

    // 9) v1 兼容：alh_interp_pair / set_tier / set_threads / set_flags / reset
    {
        alh_reset();
        alh_set_tier(1);
        alh_set_threads(2);
        alh_set_flags(ALH_F_DEDUP_OFF | ALH_F_SCENE_OFF);  // 上游 App 的调用方式
        std::vector<uint8_t> out(FS * 4, 0);
        int rc = alh_interp_pair(f_left.data(), f_right.data(), W, H, 2,
                                 out.data(), 4);
        double cx = centroid_x(out.data());
        char buf[128];
        std::snprintf(buf, sizeof(buf), "rc=%d centroid_x=%.2f (expect 32+-4)", rc, cx);
        check(rc == 1 && cx >= 28 && cx <= 36, "v1 alh_interp_pair midpoint", buf);
        // out_cap 截断：nframes=8 应出 7，但 out_cap=2 只出 2
        rc = alh_interp_pair(f_left.data(), f_right.data(), W, H, 8, out.data(), 2);
        check(rc == 2, "v1 out_cap truncates by frames");
        check(alh_interp_pair(f_left.data(), f_right.data(), 127, H, 2,
                              out.data(), 2) == ALH_ERR_DIM,
              "v1 odd width -> ALH_ERR_DIM");
        alh_reset();
        // reset 后 tier/flags 保留，再跑一次仍可用
        rc = alh_interp_pair(f_left.data(), f_right.data(), W, H, 2, out.data(), 4);
        check(rc == 1, "v1 usable after reset");
        alh_set_flags(0);
        alh_reset();
    }

    std::printf(g_fail == 0 ? "ALL PASS\n" : "%d FAILURES\n", g_fail);
    return g_fail == 0 ? 0 : 1;
}
