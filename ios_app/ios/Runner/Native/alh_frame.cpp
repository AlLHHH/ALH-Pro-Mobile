// alh_frame.cpp —— ALH Frame 光流补帧内核（iOS 移植重写版）
//
// 背景：上游 ALH-Pro-Mobile（GPL-3.0）只公开了 C ABI 头 alh_api.h 与档位表
// alh_tiers.h，ALH Frame 5.1 内核本体只有 Android .so、无源码。本文件是按
// ABI 与档位表参数语义从零重写的纯 CPU 实现（C++17，无第三方依赖），
// 不是原版代码，输出不保证与原版逐像素一致，build_tag 也明确标注 rewrite。
//
// 算法（双向光流 + 中点合成）：
//   金字塔（层数按档位 levels，clamp 2..6）→ 每层 patch 网格块匹配
//   （最粗层零均值近似 SAD 穷举半径 coarse_rad；细层以上层流为初值局部搜索）
//   → patch 级逆向组合风格 LK 亚像素精修（lk_iters 轮）
//   → 置信度加权 splat 稠密化 + 边缘感知平滑（sor_outer×sor_inner 轮）
//   → 前后向一致性遮挡/误差图 → t 时刻双向 warp、按时间距离与 FB 误差加权混合。
// 三档真实区分（参数全部来自档位表）：
//   Lite     1/4 主解算层、stride 4、LK 2 轮、patch 抽样步长 2、无梯度项、
//            双线性 Gather 合成；
//   Standard 1/2 主解算层、stride 3、LK 6 轮、梯度恒常项、
//            流场梯度门控 Catmull-Rom/双线性混合合成；
//   Pro      1/2 主解算层、stride 2（更密 patch）、LK 10 轮、梯度项 +
//            高残差区 Census 鲁棒门控重搜、Catmull-Rom + 无光晕高频补偿。
// UV 平面用同一流场（半分辨率缩放）warp。
//
// 语义选择（上游 App 实际以 ALH_F_DEDUP_OFF|ALH_F_SCENE_OFF 调用、转场与
// 去重由应用层控制，见 AlhFlowService.cs 的 ManagedDecisions，故内核内
// scene-cut 命中时的输出方式无法从上游观察）：本实现取“近端帧复制”
// （t<=0.5 复制前帧，t>0.5 复制后帧），避免硬切处生成鬼影混合帧。
// dedup 命中时中间帧 = 前帧原样复制。ALH_F_DEDUP_OFF 优先于 ON
// （与 alh_api.h 注释一致），SCENE_OFF 同理优先于 ON。

#include "alh_api.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <thread>
#include <vector>

namespace {

// ---------------------------------------------------------------------------
// 档位表：逐字抄自上游 ALHProMobile/Native/alhift/alh_tiers.h（表版本 21），
// 仅去掉 inline 全局的 ODR 顾虑（本文件内 static）。指纹算法与上游一致：
// FNV-1a，种子 2166136261，先哈希表版本，再逐 int 哈希整行配置。
// 注意上游哈希的是 int 的内存字节序；这里显式按小端字节序哈希，
// 在小端平台（Android/iOS/x86_64/ARM64 均为小端）结果与上游完全一致，
// 且跨平台确定。
// ---------------------------------------------------------------------------
#define ALH_TIER_TABLE_VERSION 21

struct AlhTierCfg {
    int tier;
    int levels;
    int finest_level;
    int patch_size;
    int patch_stride;
    int coarse_rad;
    int use_jb_upsample;
    int lk_iters;
    int sor_outer;
    int sor_inner;
    int use_occ_inpaint;
    int fullres_refine;
    int use_grad_term;
    int use_census_gate;
    int synth_mode;
    int scene_cut;
    int dedup;
    int static_guard;
    int detail_x100;
    int reserved_cfg;
};

const AlhTierCfg kTiers[3] = {
    // tier, levels, finest, patch, stride, crad, jb_up, lk, s_out, s_in, occ, fr_ref, grad, census, synth, cut, dedup, staticg, det, res
    { 0, 6, 2, 8, 4, 4, 0,  2, 1, 2, 0, 0, 0, 0, 0, 1, 1, 1,  0, 0 }, // Lite
    { 1, 6, 1, 8, 3, 5, 1,  6, 2, 3, 0, 0, 1, 0, 1, 1, 1, 1,  0, 0 }, // Standard
    { 2, 6, 1, 8, 2, 5, 1, 10, 2, 5, 0, 0, 1, 1, 2, 1, 1, 1,  6, 0 }  // Pro
};

uint32_t fnv1a(uint32_t h, const void* p, size_t n) {
    const uint8_t* b = static_cast<const uint8_t*>(p);
    for (size_t i = 0; i < n; ++i) { h ^= b[i]; h *= 16777619u; }
    return h;
}
uint32_t fnv1a_i32le(uint32_t h, int32_t x) {
    uint8_t b[4] = { (uint8_t)(x & 0xff), (uint8_t)((x >> 8) & 0xff),
                     (uint8_t)((x >> 16) & 0xff), (uint8_t)((x >> 24) & 0xff) };
    return fnv1a(h, b, 4);
}
uint32_t tier_fingerprint_of(int tier) {
    if (tier < 0 || tier > 2) tier = 1;
    uint32_t h = fnv1a_i32le(2166136261u, (int32_t)ALH_TIER_TABLE_VERSION);
    const int* v = &kTiers[tier].tier;
    for (size_t i = 0; i < sizeof(AlhTierCfg) / sizeof(int); ++i)
        h = fnv1a_i32le(h, (int32_t)v[i]);
    return h;
}

// ---------------------------------------------------------------------------
// 基础工具
// ---------------------------------------------------------------------------
using Clock = std::chrono::steady_clock;
double ms_since(Clock::time_point t0) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t0).count();
}
float clampf(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

// 分行并行：把 [0,n) 切成至多 threads 段，每段写互不重叠的行，结果确定。
template <typename F>
void parallel_rows(int n, int threads, const F& fn) {
    if (n <= 0) return;
    if (threads <= 1 || n < 8) { fn(0, n); return; }
    int t = std::min(threads, n);
    std::vector<std::thread> pool;
    pool.reserve(t - 1);
    int chunk = (n + t - 1) / t;
    for (int i = 1; i < t; ++i) {
        int b = i * chunk, e = std::min(n, b + chunk);
        if (b >= e) break;
        pool.emplace_back([&fn, b, e] { fn(b, e); });
    }
    fn(0, std::min(n, chunk));
    for (auto& th : pool) th.join();
}

inline float sample_bilinear(const uint8_t* img, int w, int h, float x, float y) {
    x = clampf(x, 0.f, (float)(w - 1));
    y = clampf(y, 0.f, (float)(h - 1));
    int x0 = (int)x, y0 = (int)y;
    int x1 = std::min(x0 + 1, w - 1), y1 = std::min(y0 + 1, h - 1);
    float fx = x - x0, fy = y - y0;
    float a = img[y0 * w + x0], b = img[y0 * w + x1];
    float c = img[y1 * w + x0], d = img[y1 * w + x1];
    return (a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy;
}
inline float sample_bilinear_f(const float* img, int w, int h, float x, float y) {
    x = clampf(x, 0.f, (float)(w - 1));
    y = clampf(y, 0.f, (float)(h - 1));
    int x0 = (int)x, y0 = (int)y;
    int x1 = std::min(x0 + 1, w - 1), y1 = std::min(y0 + 1, h - 1);
    float fx = x - x0, fy = y - y0;
    float a = img[y0 * w + x0], b = img[y0 * w + x1];
    float c = img[y1 * w + x0], d = img[y1 * w + x1];
    return (a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy;
}

// exp 查表（平滑权重与遮挡权重每像素多次调用，exp 是主要开销之一）
inline float exp_neg_smooth(int gray_diff) {  // exp(-d/14), d∈[0,255]
    static float lut[256];
    static std::once_flag once;
    std::call_once(once, [] {
        for (int i = 0; i < 256; ++i) lut[i] = std::exp(-i / 14.f);
    });
    return lut[std::min(gray_diff, 255)];
}
inline float exp_neg_err(float e) {  // exp(-e/1.2), e∈[0,16] 步长 1/128
    static float lut[2049];
    static std::once_flag once;
    std::call_once(once, [] {
        for (int i = 0; i <= 2048; ++i) lut[i] = std::exp(-(i / 128.f) / 1.2f);
    });
    int idx = (int)(e * 128.f);
    return lut[std::min(std::max(idx, 0), 2048)];
}

// 同坐标采样 4 个同尺寸 float 平面（双向流 fx/fy 共用索引计算）
inline void sample4_f(const float* a, const float* b, const float* c, const float* d,
                      int w, int h, float x, float y,
                      float& oa, float& ob, float& oc, float& od) {
    x = clampf(x, 0.f, (float)(w - 1));
    y = clampf(y, 0.f, (float)(h - 1));
    int x0 = (int)x, y0 = (int)y;
    int x1 = std::min(x0 + 1, w - 1), y1 = std::min(y0 + 1, h - 1);
    float fx = x - x0, fy = y - y0;
    size_t i00 = (size_t)y0 * w + x0, i01 = (size_t)y0 * w + x1;
    size_t i10 = (size_t)y1 * w + x0, i11 = (size_t)y1 * w + x1;
    auto mix = [&](const float* p) {
        float top = p[i00] + (p[i01] - p[i00]) * fx;
        float bot = p[i10] + (p[i11] - p[i10]) * fx;
        return top + (bot - top) * fy;
    };
    oa = mix(a); ob = mix(b); oc = mix(c); od = mix(d);
}

// Catmull-Rom 双三次采样（Std/Pro 合成用，比双线性更锐）。
inline float cubic_weight(float t) {
    t = std::fabs(t);
    if (t < 1.f) return 1.5f * t * t * t - 2.5f * t * t + 1.f;
    if (t < 2.f) return -0.5f * t * t * t + 2.5f * t * t - 4.f * t + 2.f;
    return 0.f;
}
inline float sample_catmull(const uint8_t* img, int w, int h, float x, float y) {
    int xi = (int)std::floor(x), yi = (int)std::floor(y);
    float fx = x - xi, fy = y - yi;
    float sum = 0.f;
    for (int j = -1; j <= 2; ++j) {
        int yy = std::min(std::max(yi + j, 0), h - 1);
        float wy = cubic_weight(fy - j);
        float row = 0.f;
        for (int i = -1; i <= 2; ++i) {
            int xx = std::min(std::max(xi + i, 0), w - 1);
            row += cubic_weight(fx - i) * img[yy * w + xx];
        }
        sum += wy * row;
    }
    return sum;
}

// ---------------------------------------------------------------------------
// 数据结构
// ---------------------------------------------------------------------------
struct Image {
    std::vector<uint8_t> px;
    int w = 0, h = 0;
};
struct Flow {
    std::vector<float> fx, fy;
    int w = 0, h = 0;
    void resize(int w_, int h_) {
        w = w_; h = h_;
        fx.assign((size_t)w * h, 0.f);
        fy.assign((size_t)w * h, 0.f);
    }
};

// 一个方向的金字塔解算所需的全部 scratch（ctx 内复用，避免反复分配）。
struct DirScratch {
    std::vector<Image> pyr_a, pyr_b;          // [0]=主解算层，往后更粗
    std::vector<std::vector<int16_t>> grad_a, grad_b;  // 每层 gx,gy 交错（梯度项）
    std::vector<std::vector<uint16_t>> census_a, census_b;  // 每层 14-bit census（Pro）
    Flow dense, dense_tmp;
    std::vector<float> patch_fx, patch_fy, patch_cost;
    std::vector<int> centers_x, centers_y;
    std::vector<float> acc_x, acc_y, acc_w;
};

} // namespace

struct AlhCtx {
    AlhConfig cfg{};
    AlhStats stats{};
    int threads = 1;
    // 时域状态：噪声标定（dedup_thr<0 自适应）与首帧标记，reset_sequence 清除。
    bool calibrated = false;
    float noise_sigma = 0.f;
    DirScratch dir01, dir10;
    std::vector<float> err01, err10;   // 主解算层 FB 误差图
    std::vector<uint8_t> blur_tmp;     // Pro 高频补偿用
    unsigned long long peak_bytes = 0;

    const AlhTierCfg& tier() const { return kTiers[cfg.tier]; }
    bool dedup_on() const {
        if (cfg.flags & ALH_F_DEDUP_OFF) return false;   // OFF 优先
        if (cfg.flags & ALH_F_DEDUP_ON) return true;
        return tier().dedup != 0;
    }
    bool scene_on() const {
        if (cfg.flags & ALH_F_SCENE_OFF) return false;   // OFF 优先
        if (cfg.flags & ALH_F_SCENE_ON) return true;
        return tier().scene_cut != 0;
    }
    float detail_strength() const {
        if (cfg.flags & ALH_F_DETAIL_OFF) return 0.f;
        int d = tier().detail_x100;
        if ((cfg.flags & ALH_F_DETAIL_ON) && d == 0) d = 22;  // 头文件注：Pro 默认 22
        return d / 100.f;
    }
};

namespace {

// ---------------------------------------------------------------------------
// 金字塔构建：全分辨率 Y → 主解算层（finest_level 次 2x2 box 降采样）→
// 继续降采样至 levels 上限或 min(w,h)<16。pyr[0] 为主解算层。
// ---------------------------------------------------------------------------
void downsample2(const uint8_t* src, int sw, int sh, Image& dst) {
    dst.w = std::max(1, sw / 2);
    dst.h = std::max(1, sh / 2);
    dst.px.resize((size_t)dst.w * dst.h);
    for (int y = 0; y < dst.h; ++y) {
        const uint8_t* r0 = src + (size_t)std::min(2 * y, sh - 1) * sw;
        const uint8_t* r1 = src + (size_t)std::min(2 * y + 1, sh - 1) * sw;
        uint8_t* d = dst.px.data() + (size_t)y * dst.w;
        for (int x = 0; x < dst.w; ++x) {
            int x0 = std::min(2 * x, sw - 1), x1 = std::min(2 * x + 1, sw - 1);
            d[x] = (uint8_t)((r0[x0] + r0[x1] + r1[x0] + r1[x1] + 2) >> 2);
        }
    }
}

void build_pyramid(const uint8_t* y, int W, int H, const AlhTierCfg& tc,
                   std::vector<Image>& pyr) {
    pyr.clear();
    // 先降到主解算层
    Image cur;
    if (tc.finest_level == 0) {
        cur.w = W; cur.h = H;
        cur.px.assign(y, y + (size_t)W * H);
    } else {
        downsample2(y, W, H, cur);
        for (int i = 1; i < tc.finest_level; ++i) {
            Image nxt;
            downsample2(cur.px.data(), cur.w, cur.h, nxt);
            cur = std::move(nxt);
        }
    }
    pyr.push_back(std::move(cur));
    int max_levels = std::min(std::max(tc.levels, 2), 6);
    while ((int)pyr.size() < max_levels) {
        const Image& top = pyr.back();
        if (std::min(top.w, top.h) < 16) break;
        Image nxt;
        downsample2(top.px.data(), top.w, top.h, nxt);
        if (nxt.w < 4 || nxt.h < 4) break;
        pyr.push_back(std::move(nxt));
    }
}

void build_gradients(const Image& img, std::vector<int16_t>& g) {
    int w = img.w, h = img.h;
    g.resize((size_t)w * h * 2);
    for (int y = 0; y < h; ++y) {
        int yu = std::max(y - 1, 0), yd = std::min(y + 1, h - 1);
        for (int x = 0; x < w; ++x) {
            int xl = std::max(x - 1, 0), xr = std::min(x + 1, w - 1);
            size_t i = (size_t)y * w + x;
            g[2 * i]     = (int16_t)((int)img.px[y * w + xr] - img.px[y * w + xl]);
            g[2 * i + 1] = (int16_t)((int)img.px[yd * w + x] - img.px[yu * w + x]);
        }
    }
}

// 5x3 邻域（去中心）= 14 bit census，与档位表注释的 14-bit Census 对应。
void build_census(const Image& img, std::vector<uint16_t>& c) {
    int w = img.w, h = img.h;
    c.resize((size_t)w * h);
    for (int y = 0; y < h; ++y) {
        for (int x = 0; x < w; ++x) {
            int center = img.px[y * w + x];
            uint16_t bits = 0;
            int bit = 0;
            for (int dy = -1; dy <= 1; ++dy) {
                int yy = std::min(std::max(y + dy, 0), h - 1);
                for (int dx = -2; dx <= 2; ++dx) {
                    if (dx == 0 && dy == 0) continue;
                    int xx = std::min(std::max(x + dx, 0), w - 1);
                    if (img.px[yy * w + xx] < center) bits |= (uint16_t)(1u << bit);
                    ++bit;
                }
            }
            c[(size_t)y * w + x] = bits;
        }
    }
}

// ---------------------------------------------------------------------------
// patch 块匹配代价：SAD（Lite 抽样步长 2）+ 可选梯度项 + 可选 Census 项。
// 候选为整数位移；亚像素由后续 LK 精修。early-exit 于 best。
// ---------------------------------------------------------------------------
struct MatchCtx {
    const Image* a;
    const Image* b;
    const int16_t* ga;   // 可为 nullptr
    const int16_t* gb;
    const uint16_t* ca;  // 可为 nullptr
    const uint16_t* cb;
    int patch;           // patch 边长
    int sample_step;     // 1 或 2
    bool use_grad;
    bool use_census;
};

// 整数代价（定点）：SAD + 0.35*梯度SAD + 2*Census汉明距，early-exit 于 best。
int patch_cost(const MatchCtx& m, int cx, int cy, int dx, int dy, int best) {
    const int w = m.a->w, h = m.a->h, half = m.patch / 2;
    int cost = 0;
    for (int py = cy - half; py < cy - half + m.patch; py += m.sample_step) {
        int ay = std::min(std::max(py, 0), h - 1);
        int by = std::min(std::max(py + dy, 0), h - 1);
        const uint8_t* ra = m.a->px.data() + (size_t)ay * w;
        const uint8_t* rb = m.b->px.data() + (size_t)by * w;
        for (int px = cx - half; px < cx - half + m.patch; px += m.sample_step) {
            int ax = std::min(std::max(px, 0), w - 1);
            int bx = std::min(std::max(px + dx, 0), w - 1);
            cost += std::abs((int)ra[ax] - (int)rb[bx]);
            if (m.use_grad && ((px + py) & 1) == 0) {
                size_t ia = (size_t)ay * w + ax, ib = (size_t)by * w + bx;
                cost += (std::abs((int)m.ga[2 * ia] - m.gb[2 * ib]) +
                         std::abs((int)m.ga[2 * ia + 1] - m.gb[2 * ib + 1])) * 90 >> 8;
            }
            if (m.use_census) {
                size_t ia = (size_t)ay * w + ax, ib = (size_t)by * w + bx;
                cost += 2 * __builtin_popcount(
                            (unsigned)(m.ca[ia] ^ m.cb[ib]) & 0x3fffu);
            }
        }
        if (cost >= best) return cost;  // early exit（未算满，调用方只作比较用）
    }
    // 轻微的位移幅度惩罚，抑制均匀区乱跳（零均值搜索防周期混叠的近似）。
    cost += (std::abs(dx) + std::abs(dy)) / 8;
    return cost;
}

// 整数位移搜索。最粗层（exhaustive=true）在半径 rad 内穷举；
// 细层以上层流为初值做 DIS 风格模式搜索（步长 2→1 的 8 邻域爬山，
// 可连续移动），评估次数远少于穷举且与 DIS 的梯度下降同属局部优化。
void search_patch(const MatchCtx& m, int cx, int cy, float init_x, float init_y,
                  int rad, bool exhaustive,
                  int& out_dx, int& out_dy, float& out_cost) {
    int bx = (int)std::lround(init_x), by = (int)std::lround(init_y);
    if (exhaustive) {
        int best = INT32_MAX, best_dx = bx, best_dy = by;
        for (int dy = by - rad; dy <= by + rad; ++dy)
            for (int dx = bx - rad; dx <= bx + rad; ++dx) {
                int c = patch_cost(m, cx, cy, dx, dy, best);
                if (c < best) { best = c; best_dx = dx; best_dy = dy; }
            }
        out_dx = best_dx; out_dy = best_dy; out_cost = (float)best;
        return;
    }
    int cur_dx = bx, cur_dy = by;
    int cur = patch_cost(m, cx, cy, cur_dx, cur_dy, INT32_MAX);
    for (int step = std::min(rad, 2); step >= 1; --step) {
        for (int move = 0; move < 2; ++move) {
            int best = cur, best_dx = cur_dx, best_dy = cur_dy;
            for (int oy = -1; oy <= 1; ++oy)
                for (int ox = -1; ox <= 1; ++ox) {
                    if (ox == 0 && oy == 0) continue;
                    int dx = cur_dx + ox * step, dy = cur_dy + oy * step;
                    int c = patch_cost(m, cx, cy, dx, dy, best);
                    if (c < best) { best = c; best_dx = dx; best_dy = dy; }
                }
            if (best >= cur) break;
            cur = best; cur_dx = best_dx; cur_dy = best_dy;
        }
    }
    out_dx = cur_dx; out_dy = cur_dy; out_cost = (float)cur;
}

// patch 级逆向组合 LK 亚像素精修（档位表 lk_iters 语义）：
// 模板梯度与 Hessian 只算一次，每轮仅采样残差。
void lk_refine(const Image& a, const Image& b, int cx, int cy, int patch,
               int sample_step, int iters, float& fx, float& fy) {
    const int w = a.w, h = a.h, half = patch / 2;
    // 收集模板像素坐标/灰度/梯度（patch<=8、步长>=1，最多 64 个）
    int xs[64], ys[64];
    float tv[64], tgx[64], tgy[64];
    int n = 0;
    double sxx = 0, sxy = 0, syy = 0;
    for (int py = cy - half; py < cy - half + patch; py += sample_step) {
        int ay = std::min(std::max(py, 0), h - 1);
        int yu = std::max(ay - 1, 0), yd = std::min(ay + 1, h - 1);
        for (int px = cx - half; px < cx - half + patch; px += sample_step) {
            int ax = std::min(std::max(px, 0), w - 1);
            int xl = std::max(ax - 1, 0), xr = std::min(ax + 1, w - 1);
            float gx = 0.5f * ((float)a.px[(size_t)ay * w + xr] - a.px[(size_t)ay * w + xl]);
            float gy = 0.5f * ((float)a.px[(size_t)yd * w + ax] - a.px[(size_t)yu * w + ax]);
            xs[n] = px; ys[n] = py;
            tv[n] = a.px[(size_t)ay * w + ax];
            tgx[n] = gx; tgy[n] = gy;
            ++n;
            sxx += gx * gx; sxy += gx * gy; syy += gy * gy;
        }
    }
    double lam = 1.0 + 0.01 * (sxx + syy);
    double det = (sxx + lam) * (syy + lam) - sxy * sxy;
    if (std::fabs(det) < 1e-9) return;
    double inv00 = (syy + lam) / det, inv01 = -sxy / det, inv11 = (sxx + lam) / det;
    for (int it = 0; it < iters; ++it) {
        double sxr = 0, syr = 0;
        for (int i = 0; i < n; ++i) {
            float bv = sample_bilinear(b.px.data(), w, h, xs[i] + fx, ys[i] + fy);
            float r = tv[i] - bv;
            float wr = 1.f / (1.f + std::fabs(r) / 24.f);  // Huber 抗离群
            sxr += wr * tgx[i] * r;
            syr += wr * tgy[i] * r;
        }
        double dx = clampf((float)(inv00 * sxr + inv01 * syr), -2.f, 2.f);
        double dy = clampf((float)(inv01 * sxr + inv11 * syr), -2.f, 2.f);
        fx += (float)dx; fy += (float)dy;
        if (std::fabs(dx) < 0.01 && std::fabs(dy) < 0.01) break;
    }
}

// patch 网格中心：0, stride, 2*stride, ..., 并保证包含末像素以覆盖边缘。
std::vector<int> grid_centers(int dim, int stride) {
    std::vector<int> c;
    for (int v = 0; v < dim; v += stride) c.push_back(v);
    if (c.back() != dim - 1) c.push_back(dim - 1);
    return c;
}

// ---------------------------------------------------------------------------
// 单方向光流：金字塔粗→细 patch 匹配 + LK，稠密化 + 边缘感知平滑。
// 结果写入 s.dense（主解算层分辨率）。返回 {match_ms, flow_ms}。
// ---------------------------------------------------------------------------
struct DirTiming { double match_ms = 0, flow_ms = 0; };

DirTiming compute_flow(AlhCtx* ctx, DirScratch& s,
                       const uint8_t* ya, const uint8_t* yb) {
    const AlhTierCfg& tc = ctx->tier();
    const int W = ctx->cfg.width, H = ctx->cfg.height;
    DirTiming tm;
    auto t0 = Clock::now();

    build_pyramid(ya, W, H, tc, s.pyr_a);
    build_pyramid(yb, W, H, tc, s.pyr_b);
    const int nlev = (int)s.pyr_a.size();
    const bool use_grad = tc.use_grad_term != 0;
    const bool use_census = tc.use_census_gate != 0;
    s.grad_a.assign(nlev, {}); s.grad_b.assign(nlev, {});
    s.census_a.assign(nlev, {}); s.census_b.assign(nlev, {});
    for (int l = 0; l < nlev; ++l) {
        if (use_grad) {
            build_gradients(s.pyr_a[l], s.grad_a[l]);
            build_gradients(s.pyr_b[l], s.grad_b[l]);
        }
        if (use_census) {
            build_census(s.pyr_a[l], s.census_a[l]);
            build_census(s.pyr_b[l], s.census_b[l]);
        }
    }

    // patch 抽样步长 2（8x8 patch 取 16 点）：stride 2~4 的重叠网格下
    // 全采样冗余很高；档位区分由 stride/LK 轮数/梯度与 Census 项/合成承担。
    const int sample_step = 2;
    Flow parent;  // 上一（更粗）层稠密流，用于细层初值
    bool have_parent = false;

    for (int lev = nlev - 1; lev >= 0; --lev) {
        const Image& A = s.pyr_a[lev];
        const Image& B = s.pyr_b[lev];
        const bool coarsest = (lev == nlev - 1);
        const bool finest = (lev == 0);
        s.centers_x = grid_centers(A.w, tc.patch_stride);
        s.centers_y = grid_centers(A.h, tc.patch_stride);
        const int gw = (int)s.centers_x.size(), gh = (int)s.centers_y.size();
        s.patch_fx.assign((size_t)gw * gh, 0.f);
        s.patch_fy.assign((size_t)gw * gh, 0.f);
        s.patch_cost.assign((size_t)gw * gh, 0.f);
        const int rad = coarsest ? tc.coarse_rad : (tc.tier == 2 ? 3 : 2);
        const int lk_iters = finest ? tc.lk_iters
                                    : std::max(2, tc.lk_iters / 2);

        MatchCtx m;
        m.a = &A; m.b = &B;
        m.ga = use_grad ? s.grad_a[lev].data() : nullptr;
        m.gb = use_grad ? s.grad_b[lev].data() : nullptr;
        m.ca = use_census ? s.census_a[lev].data() : nullptr;
        m.cb = use_census ? s.census_b[lev].data() : nullptr;
        m.patch = std::min(tc.patch_size, std::min(A.w, A.h));
        m.sample_step = sample_step;
        m.use_grad = use_grad;
        m.use_census = false;  // Census 仅作高残差门控重搜（见下）

        auto t_match = Clock::now();
        parallel_rows(gh, ctx->threads, [&](int y0, int y1) {
            for (int gy = y0; gy < y1; ++gy) {
                int cy = s.centers_y[gy];
                for (int gx = 0; gx < gw; ++gx) {
                    int cx = s.centers_x[gx];
                    float init_x = 0.f, init_y = 0.f;
                    if (have_parent) {
                        float px = (cx + 0.5f) * parent.w / A.w - 0.5f;
                        float py = (cy + 0.5f) * parent.h / A.h - 0.5f;
                        init_x = 2.f * sample_bilinear_f(parent.fx.data(), parent.w, parent.h, px, py);
                        init_y = 2.f * sample_bilinear_f(parent.fy.data(), parent.w, parent.h, px, py);
                    }
                    int dx, dy; float cost;
                    search_patch(m, cx, cy, init_x, init_y, rad, coarsest, dx, dy, cost);
                    // Pro Census 门控：残差高（疑似遮挡/重复纹理）时带 Census 项重搜。
                    if (use_census && finest) {
                        int nsamp = (m.patch / sample_step) * (m.patch / sample_step);
                        if (cost / std::max(1, nsamp) > 20.f) {
                            MatchCtx mc = m; mc.use_census = true;
                            int dx2, dy2; float cost2;
                            search_patch(mc, cx, cy, init_x, init_y, rad, coarsest, dx2, dy2, cost2);
                            dx = dx2; dy = dy2; cost = cost2;
                        }
                    }
                    size_t idx = (size_t)gy * gw + gx;
                    s.patch_fx[idx] = (float)dx;
                    s.patch_fy[idx] = (float)dy;
                    s.patch_cost[idx] = cost;
                }
            }
        });
        tm.match_ms += ms_since(t_match);

        auto t_flow = Clock::now();
        // LK 亚像素精修（patch 级）
        parallel_rows(gh, ctx->threads, [&](int y0, int y1) {
            for (int gy = y0; gy < y1; ++gy) {
                for (int gx = 0; gx < gw; ++gx) {
                    size_t idx = (size_t)gy * gw + gx;
                    float fx = s.patch_fx[idx], fy = s.patch_fy[idx];
                    lk_refine(A, B, s.centers_x[gx], s.centers_y[gy],
                              m.patch, sample_step, lk_iters, fx, fy);
                    // 精修后残差仍过大则回退整数解，避免 LK 发散污染
                    if (!std::isfinite(fx) || !std::isfinite(fy) ||
                        std::fabs(fx) > A.w || std::fabs(fy) > A.h) {
                        fx = s.patch_fx[idx]; fy = s.patch_fy[idx];
                    }
                    s.patch_fx[idx] = fx;
                    s.patch_fy[idx] = fy;
                }
            }
        });

        // 稠密化：置信度加权 splat（权重随 patch 残差衰减、空间高斯衰减）
        s.dense.resize(A.w, A.h);
        s.acc_x.assign((size_t)A.w * A.h, 0.f);
        s.acc_y.assign((size_t)A.w * A.h, 0.f);
        s.acc_w.assign((size_t)A.w * A.h, 0.f);
        const int half = m.patch / 2;
        // 按 patch 行分段并行会写重叠区，故 splat 单线程（量级远小于匹配）；
        // 稠密归一化与平滑按行并行。
        for (int gy = 0; gy < gh; ++gy) {
            int cy = s.centers_y[gy];
            for (int gx = 0; gx < gw; ++gx) {
                int cx = s.centers_x[gx];
                size_t idx = (size_t)gy * gw + gx;
                int nsamp = (m.patch / sample_step) * (m.patch / sample_step);
                float mean_cost = s.patch_cost[idx] / std::max(1, nsamp);
                float conf = 1.f / (1.f + mean_cost / 10.f);
                float fx = s.patch_fx[idx], fy = s.patch_fy[idx];
                for (int py = cy - half; py < cy - half + m.patch; ++py) {
                    if (py < 0 || py >= A.h) continue;
                    float wy = 1.f - std::fabs((float)(py - cy)) / (half + 1.f);
                    for (int px = cx - half; px < cx - half + m.patch; ++px) {
                        if (px < 0 || px >= A.w) continue;
                        float wx = 1.f - std::fabs((float)(px - cx)) / (half + 1.f);
                        float wgt = conf * wx * wy;
                        size_t i = (size_t)py * A.w + px;
                        s.acc_x[i] += wgt * fx;
                        s.acc_y[i] += wgt * fy;
                        s.acc_w[i] += wgt;
                    }
                }
            }
        }
        parallel_rows(A.h, ctx->threads, [&](int y0, int y1) {
            for (int y = y0; y < y1; ++y) {
                for (int x = 0; x < A.w; ++x) {
                    size_t i = (size_t)y * A.w + x;
                    float wgt = s.acc_w[i];
                    if (wgt > 1e-6f) {
                        s.dense.fx[i] = s.acc_x[i] / wgt;
                        s.dense.fy[i] = s.acc_y[i] / wgt;
                    } else {
                        s.dense.fx[i] = 0.f; s.dense.fy[i] = 0.f;
                    }
                }
            }
        });

        // 边缘感知平滑（变分精修的近似：sor_outer × sor_inner 轮，
        // 权重由引导图灰度差决定，保运动边缘）。
        const int smooth_iters = std::max(0, tc.sor_outer) * std::max(0, tc.sor_inner);
        s.dense_tmp.resize(A.w, A.h);
        for (int it = 0; it < smooth_iters; ++it) {
            parallel_rows(A.h, ctx->threads, [&](int y0, int y1) {
                for (int y = y0; y < y1; ++y) {
                    for (int x = 0; x < A.w; ++x) {
                        size_t i = (size_t)y * A.w + x;
                        float center = A.px[i];
                        float sum_w = 1.f, sum_x = s.dense.fx[i], sum_y = s.dense.fy[i];
                        const int nb[4][2] = {{1,0},{-1,0},{0,1},{0,-1}};
                        for (auto& d : nb) {
                            int nx = x + d[0], ny = y + d[1];
                            if (nx < 0 || nx >= A.w || ny < 0 || ny >= A.h) continue;
                            size_t j = (size_t)ny * A.w + nx;
                            float wgt = 0.45f * exp_neg_smooth(std::abs((int)center - (int)A.px[j]));
                            sum_w += wgt;
                            sum_x += wgt * s.dense.fx[j];
                            sum_y += wgt * s.dense.fy[j];
                        }
                        s.dense_tmp.fx[i] = sum_x / sum_w;
                        s.dense_tmp.fy[i] = sum_y / sum_w;
                    }
                }
            });
            s.dense.fx.swap(s.dense_tmp.fx);
            s.dense.fy.swap(s.dense_tmp.fy);
        }
        tm.flow_ms += ms_since(t_flow);

        parent = s.dense;   // 拷贝为下一层初值（主解算层结束后 parent 即结果的副本）
        have_parent = true;
    }
    (void)t0;
    return tm;
}

// 前后向一致性误差图：err(x) = |F_ab(x) + F_ba(x + F_ab(x))|（主解算层像素）。
void fb_error(const Flow& fab, const Flow& fba, std::vector<float>& err) {
    err.resize((size_t)fab.w * fab.h);
    for (int y = 0; y < fab.h; ++y) {
        for (int x = 0; x < fab.w; ++x) {
            size_t i = (size_t)y * fab.w + x;
            float fx = fab.fx[i], fy = fab.fy[i];
            float bx = sample_bilinear_f(fba.fx.data(), fba.w, fba.h, x + fx, y + fy);
            float by = sample_bilinear_f(fba.fy.data(), fba.w, fba.h, x + fx, y + fy);
            err[i] = std::hypot(fx + bx, fy + by);
        }
    }
}

unsigned long long scratch_bytes(const AlhCtx* ctx) {
    unsigned long long n = 0;
    auto add_dir = [&n](const DirScratch& s) {
        for (auto& im : s.pyr_a) n += im.px.capacity();
        for (auto& im : s.pyr_b) n += im.px.capacity();
        for (auto& g : s.grad_a) n += g.capacity() * sizeof(int16_t);
        for (auto& g : s.grad_b) n += g.capacity() * sizeof(int16_t);
        for (auto& c : s.census_a) n += c.capacity() * sizeof(uint16_t);
        for (auto& c : s.census_b) n += c.capacity() * sizeof(uint16_t);
        n += (s.dense.fx.capacity() + s.dense.fy.capacity() +
              s.dense_tmp.fx.capacity() + s.dense_tmp.fy.capacity() +
              s.patch_fx.capacity() + s.patch_fy.capacity() + s.patch_cost.capacity() +
              s.acc_x.capacity() + s.acc_y.capacity() + s.acc_w.capacity()) * sizeof(float);
    };
    add_dir(ctx->dir01);
    add_dir(ctx->dir10);
    n += (ctx->err01.capacity() + ctx->err10.capacity()) * sizeof(float);
    n += ctx->blur_tmp.capacity();
    return n;
}

// 帧间差异统计（抽样）：平均绝对差与大幅变化像素占比。
void frame_diff(const uint8_t* y0, const uint8_t* y1, int W, int H,
                float& mad, float& changed_frac) {
    const int step = (W * H > 200000) ? 4 : 1;
    double sum = 0; long cnt = 0, changed = 0;
    for (int y = 0; y < H; y += step) {
        const uint8_t* r0 = y0 + (size_t)y * W;
        const uint8_t* r1 = y1 + (size_t)y * W;
        for (int x = 0; x < W; x += step) {
            int d = std::abs((int)r0[x] - (int)r1[x]);
            sum += d; ++cnt;
            if (d > 40) ++changed;
        }
    }
    mad = cnt ? (float)(sum / cnt) : 0.f;
    changed_frac = cnt ? (float)changed / (float)cnt : 0.f;
}

// 首帧噪声估计：拉普拉斯响应的中位绝对值（dedup_thr<0 自适应标定）。
float estimate_noise(const uint8_t* y, int W, int H) {
    std::vector<int> resp;
    resp.reserve(4096);
    int step = std::max(1, std::min(W, H) / 64);
    for (int yy = 1; yy < H - 1; yy += step) {
        for (int xx = 1; xx < W - 1; xx += step) {
            size_t i = (size_t)yy * W + xx;
            int lap = 4 * y[i] - y[i - 1] - y[i + 1] - y[i - W] - y[i + W];
            resp.push_back(std::abs(lap));
        }
    }
    if (resp.empty()) return 0.f;
    std::nth_element(resp.begin(), resp.begin() + resp.size() / 2, resp.end());
    // MAD→sigma 近似，拉普拉斯核噪声增益约 sqrt(20)
    return resp[resp.size() / 2] * 1.4826f / 4.47f;
}

void copy_frame(const uint8_t* y, const uint8_t* u, const uint8_t* v,
                int W, int H, uint8_t* out) {
    size_t ys = (size_t)W * H, cs = ys / 4;
    std::memcpy(out, y, ys);
    std::memcpy(out + ys, u, cs);
    std::memcpy(out + ys + cs, v, cs);
}

void crossfade_frame(const uint8_t* y0, const uint8_t* u0, const uint8_t* v0,
                     const uint8_t* y1, const uint8_t* u1, const uint8_t* v1,
                     int W, int H, float t, uint8_t* out) {
    size_t total = (size_t)W * H * 3 / 2;
    const uint8_t* planes0[3] = {y0, u0, v0};
    const uint8_t* planes1[3] = {y1, u1, v1};
    size_t sizes[3] = {(size_t)W * H, (size_t)W * H / 4, (size_t)W * H / 4};
    size_t off = 0;
    for (int p = 0; p < 3; ++p) {
        for (size_t i = 0; i < sizes[p]; ++i) {
            float v = planes0[p][i] * (1 - t) + planes1[p][i] * t;
            out[off + i] = (uint8_t)clampf(v + 0.5f, 0.f, 255.f);
        }
        off += sizes[p];
    }
    (void)total;
}

// ---------------------------------------------------------------------------
// 合成一张 t 时刻帧：双向 warp + 遮挡感知加权。
// 流场在主解算层（work 分辨率），合成在全分辨率，流按比例缩放。
// ---------------------------------------------------------------------------
void synth_frame(AlhCtx* ctx, const uint8_t* y0, const uint8_t* u0, const uint8_t* v0,
                 const uint8_t* y1, const uint8_t* u1, const uint8_t* v1,
                 float t, uint8_t* out) {
    const int W = ctx->cfg.width, H = ctx->cfg.height;
    const AlhTierCfg& tc = ctx->tier();
    const Flow& f01 = ctx->dir01.dense;
    const Flow& f10 = ctx->dir10.dense;
    const float sx = (float)W / f01.w, sy = (float)H / f01.h;  // work→full 缩放
    uint8_t* oy = out;
    uint8_t* ou = out + (size_t)W * H;
    uint8_t* ov = ou + (size_t)W * H / 4;

    auto warp_pixel = [&](const uint8_t* p0, const uint8_t* p1, int pw, int ph,
                          float full_x, float full_y, bool chroma) -> float {
        // 在 work 坐标采样双向流（取两向平均位移，符号统一为 0→1）
        float wx = full_x / sx, wy = full_y / sy;
        float fx01, fy01, fx10, fy10;
        sample4_f(f01.fx.data(), f01.fy.data(), f10.fx.data(), f10.fy.data(),
                  f01.w, f01.h, wx, wy, fx01, fy01, fx10, fy10);
        float fwx = 0.5f * (fx01 - fx10);   // work 像素
        float fwy = 0.5f * (fy01 - fy10);
        // 全分辨率位移，再换算到当前平面坐标（UV 为半分辨率）
        float plane_scale = chroma ? 0.5f : 1.f;
        float dx = fwx * sx * plane_scale;
        float dy = fwy * sy * plane_scale;
        float px = full_x * plane_scale, py = full_y * plane_scale;
        float src0x = px - t * dx,       src0y = py - t * dy;
        float src1x = px + (1 - t) * dx, src1y = py + (1 - t) * dy;
        // 遮挡权重：FB 误差在各自源位置采样，误差大的一侧降权
        float e0 = sample_bilinear_f(ctx->err01.data(), f01.w, f01.h,
                                     src0x / plane_scale / sx, src0y / plane_scale / sy);
        float e1 = sample_bilinear_f(ctx->err10.data(), f01.w, f01.h,
                                     src1x / plane_scale / sx, src1y / plane_scale / sy);
        float w0 = (1 - t) * exp_neg_err(e0) + 0.02f;
        float w1 = t * exp_neg_err(e1) + 0.02f;

        float v0, v1;
        if (tc.synth_mode == 0 || chroma) {
            v0 = sample_bilinear(p0, pw, ph, src0x, src0y);
            v1 = sample_bilinear(p1, pw, ph, src1x, src1y);
        } else if (tc.synth_mode == 1) {
            // Standard：流场局部梯度小（运动平滑）时 Catmull-Rom 保锐，
            // 梯度大（运动边缘）时退回双线性防振铃/鬼影。
            float gx = sample_bilinear_f(f01.fx.data(), f01.w, f01.h, wx + 1, wy) - fx01;
            float gy = sample_bilinear_f(f01.fy.data(), f01.w, f01.h, wx, wy + 1) - fy01;
            if (std::fabs(gx) + std::fabs(gy) < 0.35f) {
                v0 = sample_catmull(p0, pw, ph, src0x, src0y);
                v1 = sample_catmull(p1, pw, ph, src1x, src1y);
            } else {
                v0 = sample_bilinear(p0, pw, ph, src0x, src0y);
                v1 = sample_bilinear(p1, pw, ph, src1x, src1y);
            }
        } else {
            v0 = sample_catmull(p0, pw, ph, src0x, src0y);
            v1 = sample_catmull(p1, pw, ph, src1x, src1y);
        }
        return (v0 * w0 + v1 * w1) / (w0 + w1);
    };

    parallel_rows(H, ctx->threads, [&](int y0r, int y1r) {
        for (int y = y0r; y < y1r; ++y) {
            for (int x = 0; x < W; ++x) {
                float v = warp_pixel(y0, y1, W, H, (float)x, (float)y, false);
                oy[(size_t)y * W + x] = (uint8_t)clampf(v + 0.5f, 0.f, 255.f);
            }
        }
    });
    const int cw = W / 2, ch = H / 2;
    parallel_rows(ch, ctx->threads, [&](int y0r, int y1r) {
        for (int y = y0r; y < y1r; ++y) {
            for (int x = 0; x < cw; ++x) {
                float fx = 2.f * x + 0.5f, fy = 2.f * y + 0.5f;
                ou[(size_t)y * cw + x] =
                    (uint8_t)clampf(warp_pixel(u0, u1, cw, ch, fx, fy, true) + 0.5f, 0.f, 255.f);
                ov[(size_t)y * cw + x] =
                    (uint8_t)clampf(warp_pixel(v0, v1, cw, ch, fx, fy, true) + 0.5f, 0.f, 255.f);
            }
        }
    });

    // Pro 高频补偿（detail）：无光晕保边——高频量限幅后叠加。
    float detail = ctx->detail_strength();
    if (detail > 0.f) {
        ctx->blur_tmp.assign(oy, oy + (size_t)W * H);
        const uint8_t* src = ctx->blur_tmp.data();
        parallel_rows(H, ctx->threads, [&](int y0r, int y1r) {
            for (int y = y0r; y < y1r; ++y) {
                int yu = std::max(y - 1, 0), yd = std::min(y + 1, H - 1);
                for (int x = 0; x < W; ++x) {
                    int xl = std::max(x - 1, 0), xr = std::min(x + 1, W - 1);
                    int blur = (src[yu * W + xl] + 2 * src[yu * W + x] + src[yu * W + xr] +
                                2 * src[y * W + xl] + 4 * src[y * W + x] + 2 * src[y * W + xr] +
                                src[yd * W + xl] + 2 * src[yd * W + x] + src[yd * W + xr]) >> 4;
                    float hf = (float)src[y * W + x] - blur;
                    hf = clampf(hf, -18.f, 18.f);   // 限幅防光晕
                    oy[(size_t)y * W + x] =
                        (uint8_t)clampf(src[y * W + x] + detail * hf + 0.5f, 0.f, 255.f);
                }
            }
        });
    }
}

bool valid_config(const AlhConfig* cfg, int& err) {
    if (!cfg) { err = ALH_ERR_ARG; return false; }
    if (cfg->abi_version != ALH_ABI_VERSION ||
        cfg->struct_size != (int)sizeof(AlhConfig)) { err = ALH_ERR_ABI; return false; }
    if (cfg->tier < 0 || cfg->tier > 2) { err = ALH_ERR_ARG; return false; }
    if (cfg->width <= 0 || cfg->height <= 0 || (cfg->width & 1) || (cfg->height & 1) ||
        cfg->width > 16384 || cfg->height > 16384) { err = ALH_ERR_DIM; return false; }
    err = ALH_OK;
    return true;
}

int resolve_threads(int requested) {
    if (requested > 0) return std::min(requested, 64);
    unsigned cores = std::thread::hardware_concurrency();
    int auto_t = cores > 1 ? (int)cores - 1 : 1;
    return std::max(1, std::min(8, auto_t));
}

// v1 进程级默认 ctx 状态
std::mutex g_v1_mu;
AlhCtx* g_v1_ctx = nullptr;
int g_v1_tier = 1;
int g_v1_threads = 0;
int g_v1_flags = 0;
int g_v1_w = 0, g_v1_h = 0;

} // namespace

// ---------------------------------------------------------------------------
// v2 C ABI
// ---------------------------------------------------------------------------
extern "C" {

ALH_EXPORT AlhCtx* alh_create(const AlhConfig* cfg) {
    int err;
    if (!valid_config(cfg, err)) return nullptr;
    AlhCtx* ctx = new (std::nothrow) AlhCtx();
    if (!ctx) return nullptr;
    ctx->cfg = *cfg;
    ctx->threads = resolve_threads(cfg->threads);
    return ctx;
}

ALH_EXPORT int alh_reconfigure(AlhCtx* ctx, const AlhConfig* cfg) {
    if (!ctx) return ALH_ERR_ARG;
    int err;
    if (!valid_config(cfg, err)) return err;
    ctx->cfg = *cfg;
    ctx->threads = resolve_threads(cfg->threads);
    ctx->stats = AlhStats{};
    ctx->calibrated = false;
    ctx->noise_sigma = 0.f;
    return ALH_OK;
}

ALH_EXPORT void alh_reset_sequence(AlhCtx* ctx) {
    if (!ctx) return;
    ctx->stats = AlhStats{};
    ctx->calibrated = false;
    ctx->noise_sigma = 0.f;
}

ALH_EXPORT void alh_destroy(AlhCtx* ctx) { delete ctx; }

ALH_EXPORT int alh_interp_planes(AlhCtx* ctx,
                                 const uint8_t* y0, const uint8_t* u0, const uint8_t* v0,
                                 const uint8_t* y1, const uint8_t* u1, const uint8_t* v1,
                                 int n_out, const float* times,
                                 uint8_t* out, size_t out_cap) {
    if (!ctx || !y0 || !u0 || !v0 || !y1 || !u1 || !v1 || !out) return ALH_ERR_ARG;
    if (n_out <= 0) return ALH_ERR_ARG;
    const int W = ctx->cfg.width, H = ctx->cfg.height;
    const size_t frame_bytes = (size_t)W * H * 3 / 2;
    if (out_cap < frame_bytes * (size_t)n_out) return ALH_ERR_CAP;

    auto t_total = Clock::now();
    std::vector<float> ts(n_out);
    for (int i = 0; i < n_out; ++i)
        ts[i] = times ? clampf(times[i], 0.f, 1.f)
                      : (float)(i + 1) / (float)(n_out + 1);

    float mad, changed_frac;
    frame_diff(y0, y1, W, H, mad, changed_frac);

    // 噪声标定（首对帧）
    if (!ctx->calibrated) {
        ctx->noise_sigma = estimate_noise(y0, W, H);
        ctx->calibrated = true;
    }

    const float scene_thr = ctx->cfg.scene_cut_thr > 0 ? ctx->cfg.scene_cut_thr : 26.f;
    float dedup_thr;
    if (ctx->cfg.dedup_thr < 0) {
        // 自适应：两帧噪声差的期望 MAD ≈ 1.13*sigma，留 1.8 倍余量
        dedup_thr = clampf(2.0f * ctx->noise_sigma + 0.15f, 0.15f, 4.f);
    } else if (ctx->cfg.dedup_thr == 0) {
        dedup_thr = 0.5f;   // 0 = 默认（上游 App 传 0 且关 dedup，此为本实现约定）
    } else {
        dedup_thr = ctx->cfg.dedup_thr;
    }

    const bool is_dup = ctx->dedup_on() && mad <= dedup_thr;
    const bool is_cut = !is_dup && ctx->scene_on() &&
                        mad > scene_thr && changed_frac > 0.5f;
    const bool is_static = !is_dup && !is_cut && ctx->tier().static_guard &&
                           mad < 0.75f;

    double ms_match = 0, ms_flow = 0, ms_synth = 0;
    if (is_dup) {
        auto ts0 = Clock::now();
        for (int i = 0; i < n_out; ++i)
            copy_frame(y0, u0, v0, W, H, out + (size_t)i * frame_bytes);
        ms_synth = ms_since(ts0);
        ctx->stats.dup_frames += n_out;
    } else if (is_cut) {
        auto ts0 = Clock::now();
        for (int i = 0; i < n_out; ++i) {
            if (ts[i] <= 0.5f) copy_frame(y0, u0, v0, W, H, out + (size_t)i * frame_bytes);
            else               copy_frame(y1, u1, v1, W, H, out + (size_t)i * frame_bytes);
        }
        ms_synth = ms_since(ts0);
        ctx->stats.cut_frames += n_out;
    } else if (is_static) {
        // 静帧/均匀淡变保护：交叉淡化，避免光流噪声抖动
        auto ts0 = Clock::now();
        for (int i = 0; i < n_out; ++i)
            crossfade_frame(y0, u0, v0, y1, u1, v1, W, H, ts[i],
                            out + (size_t)i * frame_bytes);
        ms_synth = ms_since(ts0);
    } else {
        DirTiming t01 = compute_flow(ctx, ctx->dir01, y0, y1);
        DirTiming t10 = compute_flow(ctx, ctx->dir10, y1, y0);
        ms_match = t01.match_ms + t10.match_ms;
        ms_flow = t01.flow_ms + t10.flow_ms;
        auto tfb = Clock::now();
        fb_error(ctx->dir01.dense, ctx->dir10.dense, ctx->err01);
        fb_error(ctx->dir10.dense, ctx->dir01.dense, ctx->err10);
        ms_flow += ms_since(tfb);
        auto ts0 = Clock::now();
        for (int i = 0; i < n_out; ++i)
            synth_frame(ctx, y0, u0, v0, y1, u1, v1, ts[i],
                        out + (size_t)i * frame_bytes);
        ms_synth = ms_since(ts0);
    }

    ctx->stats.ms_match += ms_match;
    ctx->stats.ms_flow += ms_flow;
    ctx->stats.ms_synth += ms_synth;
    ctx->stats.ms_total += ms_since(t_total);
    ctx->stats.pairs += 1;
    ctx->stats.frames_out += n_out;
    unsigned long long bytes = scratch_bytes(ctx);
    if (bytes > ctx->peak_bytes) ctx->peak_bytes = bytes;
    ctx->stats.peak_bytes = ctx->peak_bytes;
    return n_out;
}

ALH_EXPORT const AlhStats* alh_stats(const AlhCtx* ctx) {
    return ctx ? &ctx->stats : nullptr;
}

ALH_EXPORT uint32_t alh_tier_fingerprint(int tier) {
    return tier_fingerprint_of(tier);
}

ALH_EXPORT const char* alh_build_tag(void) {
    // 明确标注重写，不冒充原版 5.1 标签。
    return "alhift-ios-rewrite-1.0 (ABI2)";
}

// ---------------------------------------------------------------------------
// v1 兼容：进程级默认 ctx。tier/threads/flags 跨 alh_reset 保留
// （与 alh_api.h 中 alh_set_flags 注释一致）。全局状态在上方匿名命名空间。
// ---------------------------------------------------------------------------
ALH_EXPORT int alh_interp_pair(const uint8_t* f0, const uint8_t* f1,
                               int w, int h, int nframes,
                               uint8_t* out, int out_cap) {
    if (!f0 || !f1 || !out) return ALH_ERR_ARG;
    if (w <= 0 || h <= 0 || (w & 1) || (h & 1) || w > 16384 || h > 16384)
        return ALH_ERR_DIM;
    if (nframes < 2 || out_cap <= 0) return 0;
    int n = std::min(nframes - 1, out_cap);

    std::lock_guard<std::mutex> lock(g_v1_mu);
    if (!g_v1_ctx || g_v1_w != w || g_v1_h != h) {
        AlhConfig cfg{};
        cfg.abi_version = ALH_ABI_VERSION;
        cfg.struct_size = (int)sizeof(AlhConfig);
        cfg.tier = g_v1_tier;
        cfg.width = w;
        cfg.height = h;
        cfg.threads = g_v1_threads;
        cfg.flags = g_v1_flags;
        cfg.scene_cut_thr = 0.f;
        cfg.dedup_thr = 0.f;
        if (g_v1_ctx) {
            if (alh_reconfigure(g_v1_ctx, &cfg) != ALH_OK) return ALH_ERR_INTERNAL;
        } else {
            g_v1_ctx = alh_create(&cfg);
            if (!g_v1_ctx) return ALH_ERR_OOM;
        }
        g_v1_w = w; g_v1_h = h;
    }
    size_t ys = (size_t)w * h, cs = ys / 4;
    int rc = alh_interp_planes(g_v1_ctx,
                               f0, f0 + ys, f0 + ys + cs,
                               f1, f1 + ys, f1 + ys + cs,
                               n, nullptr, out, (size_t)n * ys * 3 / 2);
    return rc;
}

ALH_EXPORT void alh_set_tier(int tier) {
    std::lock_guard<std::mutex> lock(g_v1_mu);
    g_v1_tier = std::min(std::max(tier, 0), 2);
    if (g_v1_ctx && g_v1_ctx->cfg.tier != g_v1_tier) {
        AlhConfig cfg = g_v1_ctx->cfg;
        cfg.tier = g_v1_tier;
        alh_reconfigure(g_v1_ctx, &cfg);
    }
}

ALH_EXPORT void alh_set_threads(int n) {
    std::lock_guard<std::mutex> lock(g_v1_mu);
    g_v1_threads = n;
    if (g_v1_ctx) {
        AlhConfig cfg = g_v1_ctx->cfg;
        cfg.threads = n;
        alh_reconfigure(g_v1_ctx, &cfg);
    }
}

ALH_EXPORT void alh_set_flags(int flags) {
    std::lock_guard<std::mutex> lock(g_v1_mu);
    g_v1_flags = flags;
    if (g_v1_ctx) {
        AlhConfig cfg = g_v1_ctx->cfg;
        cfg.flags = flags;
        alh_reconfigure(g_v1_ctx, &cfg);
    }
}

ALH_EXPORT void alh_reset(void) {
    std::lock_guard<std::mutex> lock(g_v1_mu);
    if (g_v1_ctx) {
        alh_destroy(g_v1_ctx);
        g_v1_ctx = nullptr;
        g_v1_w = g_v1_h = 0;
    }
    // tier/threads/flags 保留（见头文件注释）
}

} // extern "C"
