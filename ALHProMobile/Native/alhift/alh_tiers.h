// ALH 补帧内核 v5 —— 三档唯一预设表（唯一真源）
// 任何端（Android App / MAUI / 桌面测试）都只读这张表。
//
// 三档严格超集梯队（全部采用忠实双向多尺度 DIS + 边缘感知红黑 SOR + 连续 Forward Softmax Splatting）：
//   0 Lite     : 1/4 双向 DIS(stride=4) + 轻量化亮度 SOR + 双线性上采样 + Softmax Splat（极速真光流 < 60ms @ 1080p）
//   1 Standard : 1/2 双向 DIS(stride=3) + 亮度+平滑梯度边缘感知 SOR + Joint Bilateral 引导上采样 + 全分辨率贴边 SOR + Softmax Splat（均衡真光流 < 180ms @ 1080p）
//   2 Pro      : 1/2 密格双向 DIS(stride=2) + 深度亮度+平滑梯度 SOR + Joint Bilateral 引导上采样 + 全分辨率 10 轮梯度+Census 边缘感知 SOR + 高精度色度引导 Softmax Splat（顶级离线 < 550ms @ 1080p）
#pragma once
#include <cstdint>
#include <cstddef>

#define ALH_TIER_TABLE_VERSION 19

struct AlhTierCfg {
    int tier;              // 0=Lite, 1=Standard, 2=Pro
    int levels;            // 最大金字塔层数上限（实际按 min(W,H) 自动 clamp 至 2..6）
    int finest_level;      // DIS 主解算层：2=1/4, 1=1/2
    int patch_size;        // DIS patch 尺寸（8）
    int patch_stride;      // DIS 主解算层 patch 步长（4 / 3 / 3）
    int coarse_rad;        // 最粗层零均值搜索半径（4 / 5 / 5，防周期混叠）
    int use_jb_upsample;   // 0=双线性(Lite), 1=2x2 Joint Bilateral(Std/Pro)
    int lk_iters;          // 逆向组合 LK 迭代轮数（2 / 5 / 10）
    int sor_outer;         // 主解算层变分精修外层线性化轮数（1 / 1 / 2）
    int sor_inner;         // 主解算层每外层红黑 SOR 迭代数（1 / 3 / 4）
    int use_occ_inpaint;   // 主解算层启用双向闭环遮挡区边缘引导流场修补（0=Lite/Std, 1=Pro）
    int reserved_sor;      // 预留
    int use_grad_term;     // 主解算层启用平滑梯度恒常项（0=Lite, 1=Std/Pro）
    int use_census_gate;   // 主解算层高残差区启用 14-bit Census 鲁棒门控（0=Lite/Std, 1=Pro）
    int pro_splat;         // 流场精光与合成重要度等级（0=Lite, 1=Std半分辨率精光, 2=Pro精光+Y/UV色度联合Splat）
    int scene_cut;         // 1 = 硬切检测
    int dedup;             // 1 = 去重开关
    int static_guard;      // 1 = 静帧/均匀淡变保护
    int detail_x100;       // 兼容 flags(ALH_F_DETAIL_ON/OFF)
    int reserved_cfg;      // 预留
};

// ---------------- v5 三档真光流严格超集预设 ----------------
inline const AlhTierCfg ALH_TIERS[3] = {
    // tier, levels, finest, patch, stride, crad, jb_up, lk, s_out, s_in, occ, res0, grad, census, psplat, cut, dedup, staticg, det, res
    { 0, 6, 2, 8, 4, 4, 0,  2, 1, 2, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0 }, // Lite:     1/4 stride=4 极速双向 DIS + 2 轮 SOR + 快速双线性上采样 (<55ms @ 1080p)
    { 1, 6, 1, 8, 3, 5, 1,  6, 1, 4, 0, 0, 1, 0, 1, 1, 1, 1, 0, 0 }, // Standard: 1/2 stride=3 双向 DIS + 4 轮梯度 SOR + 边缘精光 + JB 上采样 (<155ms @ 1080p)
    { 2, 6, 1, 8, 3, 5, 1,  8, 1, 4, 1, 0, 1, 1, 2, 1, 1, 1, 0, 0 }  // Pro:      1/2 stride=3 深度双向 DIS + 梯度+Census SOR + 双向遮挡流场修补 + 边缘精光 + JB + 色度联合 Splat (<190ms @ 1080p)
};

inline uint32_t alh_fnva(uint32_t h, const void* p, size_t n) {
    const uint8_t* b = (const uint8_t*)p;
    for (size_t i = 0; i < n; ++i) { h ^= b[i]; h *= 16777619u; }
    return h;
}

inline uint32_t alh_tier_fingerprint_local(const AlhTierCfg& c) {
    const uint32_t version = ALH_TIER_TABLE_VERSION;
    uint32_t h = alh_fnva(2166136261u, &version, sizeof(version));
    const int* v = &c.tier;
    for (size_t i = 0; i < sizeof(AlhTierCfg) / sizeof(int); ++i) {
        int32_t x = v[i];
        h = alh_fnva(h, &x, sizeof(x));
    }
    return h;
}

inline uint32_t alh_tier_fingerprint_of(int tier) {
    if (tier < 0 || tier > 2) tier = 1;
    return alh_tier_fingerprint_local(ALH_TIERS[tier]);
}
