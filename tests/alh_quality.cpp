// Run against the packaged libalhift.so on an Android test device.
// This exercises the exact planar ABI and flags used by AlhFlowService.
#include "../ALHProMobile/Native/alhift/alh_api.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <vector>

extern "C" {
void alh_bgra_to_nchw_rows(const uint8_t*, int, int, int, int, int, int, float*, int, int);
void alh_nchw_to_bgra_rows(const float*, int, int, uint8_t*, int, int, int, int, int, int, int, int, int, int);
void alh_resize_bgra_rows(const uint8_t*, int, int, int, uint8_t*, int, int, int, int, int);
}

static bool pixel_roundtrip(int w, bool rgba) {
    constexpr int h = 17, hp = 32;
    const int wp = (w + 31) & ~31, stride = w * 4 + 16;
    std::vector<uint8_t> input(h * stride, 0x75), output(h * stride, 0x75);
    std::vector<float> tensor(wp * hp * 3, -1);
    for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x) {
        auto p = &input[y * stride + 4*x];
        p[rgba ? 0 : 2] = (x*15 + 210) % 256;
        p[1] = (y*7 + x) % 256;
        p[rgba ? 2 : 0] = (y + 2*x) % 256;
        p[3] = 255;
    }
    // Simulate workers completing disjoint stripes out of order.
    for (int first : {8, 0})
        alh_bgra_to_nchw_rows(input.data(),stride,w,h,rgba,wp,hp,tensor.data(),first,first ? hp : 8);
    for (int y = 0; y < hp; ++y) for (int x = 0; x < wp; ++x) {
        auto p = &input[std::min(y,h-1)*stride + std::min(x,w-1)*4];
        for (int c = 0; c < 3; ++c) {
            const float value = tensor[c*wp*hp + y*wp+x];
            if (!std::isfinite(value) || std::abs(255*value - p[rgba ? c : 2-c]) > .001f) return false;
        }
    }
    alh_nchw_to_bgra_rows(tensor.data(),wp,hp,output.data(),stride,0,0,0,0,w,h,0,0,h);
    if (rgba)
        for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x)
            std::swap(input[y*stride+4*x], input[y*stride+4*x+2]);
    if (input != output) return false;
    std::fill(output.begin(), output.end(), 0x75);
    alh_resize_bgra_rows(input.data(),w,h,stride,output.data(),w,h,stride,0,h);
    return input == output;
}

int main() {
    for (int w : {1, 7, 8, 9, 15, 16, 17, 31, 32, 63, 128, 257})
        for (bool rgba : {false, true})
            if (!pixel_roundtrip(w,rgba)) {
                fprintf(stderr,"pixel roundtrip failed width=%d rgba=%d\n",w,rgba);
                return 5;
            }
    puts("PASS packed RGB, planar tensors, padded rows and identity resize");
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
        std::fill_n(a.data()+5*Y/4,Y/4,192);
        std::fill_n(b.data()+5*Y/4,Y/4,64);
        // Refuse a short buffer, then ensure the same context still works.
        std::fill(out.begin(),out.end(),0x55);
        if (alh_interp_planes(ctx,a.data(),a.data()+Y,a.data()+5*Y/4,
                b.data(),b.data()+Y,b.data()+5*Y/4,3,phases,out.data(),out.size()-1) != ALH_ERR_CAP ||
                !std::all_of(out.begin(),out.end(),[](uint8_t v){return v==0x55;})) return 6;
        alh_reset_sequence(ctx);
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
        alh_reset_sequence(ctx);
        // Duplicate input should preserve every plane and use uniform default phases.
        b = a;
        for (int frames : {1,2,3}) {
            std::fill(out.begin(),out.end(),0x55);
            if (alh_interp_planes(ctx,a.data(),a.data()+Y,a.data()+5*Y/4,
                    b.data(),b.data()+Y,b.data()+5*Y/4,frames,nullptr,out.data(),frames*N) != frames) return 7;
            for (int k=0; k<frames; ++k)
                if (!std::equal(a.begin(),a.end(),out.begin()+k*N)) ++failures;
            if (!std::all_of(out.begin()+frames*N,out.end(),[](uint8_t v){return v==0x55;})) return 8;
        }
        printf("%s tier %d darkest=%d failures=%d\n",alh_build_tag(),tier,darkest,failures);
        alh_destroy(ctx);
    }
    return failures != 0;
}
