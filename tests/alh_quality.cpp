// Run against the packaged libalhift.so on an Android test device.
// This exercises the exact planar ABI and flags used by AlhFlowService.
#include "../ALHProMobile/Native/alhift/alh_api.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <vector>

extern "C" {
int alh_motion_sample_rows(const uint8_t*, int, uint8_t*, int, int, int,
                           const int32_t*, int, const uint32_t*, int, int, int);
int alh_adaptive_luma(uint8_t*, int, int, uint8_t*, int, int);
void alh_bgra_to_nchw_rows(const uint8_t*, int, int, int, int, int, int, float*, int, int);
void alh_nchw_to_bgra_rows(const float*, int, int, uint8_t*, int, int, int, int, int, int, int, int, int, int);
void alh_resize_bgra_rows(const uint8_t*, int, int, int, uint8_t*, int, int, int, int, int);
}

// One pixel of negative X displacement yields a half-pixel luma tap
// and a quarter-pixel chroma tap. Include unaligned planes and split rows.
static bool motion_rows() {
    constexpr int w = 122, h = 126, n = w*h*3/2;
    constexpr int count = ((w+23)/24)*((h+23)/24), masks = ((w+7)/8)*((h+7)/8);
    std::vector<uint8_t> src(n), out(n+1, 0x81);
    std::vector<int32_t> flow(count*2);
    std::vector<uint32_t> cells(masks, UINT32_MAX);
    for (int i=0; i<n; ++i) src[i] = (i*73+13)%256;
    for (int i=0; i<count; ++i) flow[i*2] = 256;
    auto run = [&](int start, int end, int len = n, int points = count, int mask = masks) {
        return alh_motion_sample_rows(src.data(), n, out.data(), len, w,h,
                                      flow.data(),points,cells.data(),mask,start,end);
    };
    if (!run(1,h) || !run(0,h+2) || !run(0,h,n-1) ||
        !run(0,h,n,count-1) || !run(0,h,n,count,masks-1)) return false;
    flow[0] = INT32_MIN;
    if (!run(0,h)) return false;
    flow[0] = 256;
    if (run(64,h) || run(0,64) || out[n] != 0x81) return false;
    int i = 0;
    for (int d : {1,2,2})
        for (int y=0; y<h/d; y++) for (int x=0; x<w/d; x++,i++) {
            int den = 2*d;
            int expected = !x || y+1 == h/d ? src[i] :
                (src[i]*(den-1) + src[i-1] + den/2)/den;
            if (out[i] != expected) return false;
        }
    std::fill(cells.begin(),cells.end(),0);
    return run(0,h)==0 && std::equal(src.begin(),src.end(),out.begin());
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

static bool luma_filter() {
    for (int w : {5, 6, 7, 16, 18, 33, 63, 130, 193}) {
        const int h = w <= 7 ? w : 28;
        std::vector<uint8_t> src(w*h*3/2, 113), temp(3*w+2, 211);
        for (int i = 0; i < w*h; ++i)
            src[i] = i < w*4 ? 128 : ((i*37 + i/w*29) % 51 + 16);
        src[2*w+1] = 132;
        auto dst = src;
        for (int strength : {0, 1, 20, 32, 39, 40, 41, 50, 69, 70, 71, 85, 91, 99, 100}) {
            dst = src;
            if (!alh_adaptive_luma(dst.data(),w,h,temp.data()+1,3*w,strength)) return false;
            if (temp.front()!=211 || temp.back()!=211) return false;
            for (int i = 0; i < (int)src.size(); ++i) {
                int c = src[i], expected = c;
                if (i >= 2*w && i < w*(h-2) && i%w >= 2 && i%w < w-2) {
                    int a=src[i-1], b=src[i+1], u=src[i-w], d=src[i+w];
                    constexpr int inner[] = {0,1,2,1,0}, outer[] = {1,4,6,4,1};
                    double band = 0;
                    for (int y=0;y<5;++y) for (int x=0;x<5;++x)
                        band += src[i+(y-2)*w+x-2]*(inner[y]*inner[x]/16.0-outer[y]*outer[x]/256.0);
                    int lo=std::min({a,b,c,u,d}), hi=std::max({a,b,c,u,d});
                    int edge=std::max(hi-lo,std::abs(a-b)+std::abs(u-d));
                    double guard=std::clamp(std::min((160-edge)/128.0,(hi-lo-8)/16.0),0.,1.);
                    double cap=(band<0 ? c-lo : hi-c)*.5;
                    double delta=std::min(cap,3*guard*std::clamp(std::abs(band)-.5,0.,6.));
                    int sign=band<0 ? -1 : 1;
                    auto contrast=[&](int offset){return sign*(c-src[i+offset]);};
                    int ridge=std::max(std::min(contrast(-2),contrast(2)),
                                       std::min(contrast(-2*w),contrast(2*w)));
                    double loss=std::min(std::abs(c-(a+b)*.5),std::abs(c-(u+d)*.5));
                    double peak=std::min({std::floor(ridge-loss-4),band<0 ? c-16. : 235.-c,
                                          std::floor((std::abs(band)-.5)*8)});
                    double boost=std::round(std::max(0,strength-39)/61.0*2*65536)/65536;
                    boost+=std::round(std::max(0,strength-70)/30.0*2*65536)/65536;
                    double extra=std::clamp(peak,0.,60.)*std::min(.5,guard)*boost;
                    int step=(int)std::round(delta*std::round(strength*2.56)/256+extra);
                    expected=std::clamp(c+sign*step,std::min(16,lo),std::max(235,hi));
                }
                if (dst[i]!=expected) return false;
            }
        }
        dst = src;
        if (alh_adaptive_luma(dst.data(),w,h,temp.data()+1,3*w,101) ||
            alh_adaptive_luma(dst.data(),w,h,temp.data()+1,3*w,-1) ||
            alh_adaptive_luma(dst.data(),w,h,temp.data()+1,3*w-1,100) ||
            alh_adaptive_luma(dst.data(),4,h,temp.data()+1,3*w,100) ||
            alh_adaptive_luma(dst.data(),w,4,temp.data()+1,3*w,100) || dst != src) return false;
    }
    constexpr int width = 21;
    constexpr int steps[][2] = {{39,0},{40,1},{70,30},{71,33},{80,60},{85,75},{100,120}};
    for (int sign : {-1,1}) for (const auto& step : steps) {
        const int ink = 128-16*sign;
        std::vector<uint8_t> pixels(width*width,ink-64*sign), temp(3*width);
        for (int y=0;y<width;y++) pixels[y*width+width/2]=ink;
        if (!alh_adaptive_luma(pixels.data(),width,width,temp.data(),3*width,step[0]) ||
            pixels[width*width/2] != ink+sign*step[1]) return false;
    }
    for (bool bright : {false,true}) {
        std::vector<uint8_t> pixels(width*width,bright ? 150 : 101), temp(3*width);
        for (int y=0;y<width;y++) {
            pixels[y*width+width/2]=bright ? 208 : 43;
            pixels[y*width+width/2+1]=bright ? 222 : 29;
        }
        if (!alh_adaptive_luma(pixels.data(),width,width,temp.data(),3*width,100) ||
            pixels[width*width/2] != (bright ? 235 : 16)) return false;
    }
    return true;
}

static void luma_timing(int w, int h) {
    std::vector<uint8_t> src(w*h), dst(w*h), row(3*w);
    for (int i=0; i<w*h; ++i) src[i] = 32 + ((i/4 + i/w) % 180);
    std::vector<double> costs;
    for (int i=0; i<12; ++i) {
        dst = src;
        auto start = std::chrono::steady_clock::now();
        alh_adaptive_luma(dst.data(),w,h,row.data(),3*w,100);
        auto elapsed = std::chrono::steady_clock::now()-start;
        if (i) costs.push_back(std::chrono::duration<double,std::milli>(elapsed).count());
    }
    std::sort(costs.begin(), costs.end());
    printf("Luma filter only %dx%d median %.3f ms (11 runs)\n", w,h,costs[5]);
}

// The same input sequence must produce the same pixels after a host cut.
// Use textured motion with a stationary, high-contrast overlay.
static bool sequence_reset(AlhCtx* ctx, int w, int h) {
    const int y = w*h, bytes = y*3/2;
    std::vector<uint8_t> frames(3*bytes,128), first(3*bytes), second(3*bytes);
    const float times[] = {.125f,.5f,.875f};
    for (int t=0; t<3; ++t)
        for (int j=0; j<h; ++j) for (int i=0; i<w; ++i) {
            const int x = i + 20 - t*8;
            const bool text = i>=40 && i<160 && j>=80 && j<100 && i%10<3;
            frames[t*bytes+j*w+i] = text ? 235 : 32 + (x*13 + j*19 + (x/8)*17)%144;
        }
    auto sample = [&](int pair, std::vector<uint8_t>& dst, int count, const float* phases) {
        const auto a = frames.data()+pair*bytes, b = a+bytes;
        return alh_interp_planes(ctx,a,a+y,a+5*y/4,b,b+y,b+5*y/4,
                                 count,phases,dst.data(),dst.size()) == count;
    };
    auto interpolate = [&](int pair, std::vector<uint8_t>& dst) {
        return sample(pair,dst,3,times);
    };
    alh_reset_sequence(ctx);
    if (!interpolate(0,first) || !interpolate(1,second)) return false;
    if (first==second || std::equal(first.begin(),first.begin()+y,first.begin()+2*bytes))
        return false;
    alh_reset_sequence(ctx);
    std::vector<uint8_t> again(3*bytes);
    if (!interpolate(0,again) || first!=again || !interpolate(1,again) || second!=again)
        return false;

    // A reduced exposure must preserve both the selected taps and the flow
    // history consumed on the following pair, including after a direction change.
    struct Plan { int full, start, keep; float t[4]; };
    const Plan plans[] = {
        {4,1,2,{.125f,5.f/24,1-5.f/24,.875f}},
        {3,1,1,{1.f/12,.25f,5.f/12}},
        {3,0,2,{17.f/72,.625f,65.f/72}},
        {3,1,2,{1-65.f/72,.375f,1-17.f/72}},
    };
    for (const auto& p : plans) {
        std::vector<uint8_t> full(bytes*p.full), reduced(bytes*p.keep);
        alh_reset_sequence(ctx);
        if (!sample(0,full,p.full,p.t) || !interpolate(1,second)) return false;
        alh_reset_sequence(ctx);
        if (!sample(0,reduced,p.keep,p.t+p.start) || !interpolate(1,again) ||
            !std::equal(reduced.begin(),reduced.end(),full.begin()+p.start*bytes) ||
            second!=again) return false;

        // Keep the I420 stride for motion-only Y slots. A rejected request
        // cannot touch the caller's memory or change subsequent frame history.
        alh_reset_sequence(ctx);
        std::fill(reduced.begin(),reduced.end(),0xab);
        const auto a = frames.data(), b = a+bytes;
        auto probe = [&](size_t cap) {
            return alh_interp_motion_luma(ctx,a,a+y,a+5*y/4,b,b+y,b+5*y/4,
                                         p.keep,p.t+p.start,reduced.data(),cap);
        };
        if (probe(reduced.size()-1) != ALH_ERR_CAP ||
            !std::all_of(reduced.begin(),reduced.end(),[](uint8_t z){return z==0xab;}) ||
            probe(reduced.size()) != p.keep) return false;
        for (int j=0; j<p.keep; ++j) {
            auto slot = reduced.begin()+j*bytes;
            if (!std::equal(slot,slot+y,full.begin()+(j+p.start)*bytes) ||
                !std::all_of(slot+y,slot+bytes,[](uint8_t z){return z==0xab;})) return false;
        }
        if (!interpolate(1,again) || second!=again) return false;
    }
    return true;
}

int main() {
    if (!motion_rows()) { fprintf(stderr, "CPU trajectory mismatch\n"); return 7; }
    puts("PASS CPU motion rows, chroma, static mask, stripe boundaries and guards");
    if (!luma_filter()) { fprintf(stderr, "Luma filter mismatch\n"); return 6; }
    puts("PASS luma, borders, chroma and row buffer guards");
    luma_timing(1920,1080);
    luma_timing(3840,2160);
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
        constexpr uint32_t fingerprints[] = {0x01B2E6EFu,0xB51B52A2u,0x3FFCC033u};
        if (alh_tier_fingerprint(tier) != fingerprints[tier]) return 9;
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
        if (!sequence_reset(ctx,W,H)) {
            fprintf(stderr,"Temporal reset or sparse exposure mismatch tier=%d\n",tier);
            return 10;
        }
        printf("%s tier %d darkest=%d failures=%d sparse exposure and motion luma OK\n",alh_build_tag(),tier,darkest,failures);
        alh_destroy(ctx);
    }
    return failures != 0;
}
