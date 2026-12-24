// Run against the packaged libalhift.so on an Android test device.
// This exercises the exact planar ABI and flags used by AlhFlowService.
#include "../ALHProMobile/Native/alhift/alh_api.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <vector>

int main() {
    constexpr int W = 224, H = 128, Y = W * H, N = Y * 3 / 2;
    const float phases[] = {0.125f, 0.5f, 0.75f};
    std::vector<uint8_t> a(N,128), b(N,128), out(3*N);
    int failures = 0;
    for (int tier = 0; tier < 3; ++tier) {
        AlhConfig cfg{};
        cfg.struct_size = sizeof(cfg);
        cfg.abi_version = ALH_ABI_VERSION;
        cfg.width = W; cfg.height = H; cfg.tier = tier; cfg.threads = 2;
        cfg.flags = ALH_F_SCENE_OFF | ALH_F_DEDUP_OFF;
        AlhCtx* ctx = alh_create(&cfg);
        if (!ctx) return 2;
        auto run = [&]() {
            return alh_interp_planes(ctx, a.data(), a.data()+Y, a.data()+5*Y/4,
                b.data(), b.data()+Y, b.data()+5*Y/4, 3, phases, out.data(), out.size()) == 3;
        };
        std::fill_n(a.data(),Y,16);
        std::fill_n(b.data(),Y,236);
        std::fill_n(a.data()+Y,Y/4,96);
        std::fill_n(b.data()+Y,Y/4,160);
        if (!run()) return 3;
        for (int k=0; k<3; k++) {
            for (int i=0; i<N; ++i) {
                float expected = a[i]+phases[k]*(b[i]-a[i]);
                if (std::abs(out[k*N+i]-expected)>1) { ++failures; break; }
            }
        }
        // Nonuniform, high contrast exposure change: even uncertain trajectories
        // cannot produce a luminance below both source minima.
        for (int i=0; i<Y; ++i) {
            a[i] = 35 + (i/W)%5;
            b[i] = 235 + (i/W)%5;
        }
        if (!run()) return 4;
        int darkest = *std::min_element(out.begin()+N,out.begin()+N+Y);
        if (darkest<34) ++failures;
        printf("%s tier %d darkest=%d failures=%d\n",alh_build_tag(),tier,darkest,failures);
        alh_destroy(ctx);
    }
    return failures != 0;
}
