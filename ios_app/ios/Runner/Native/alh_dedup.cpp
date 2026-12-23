// alh_dedup.cpp — frame statistics, dedup decision and scene-cut test.
//
// Semantics ported from upstream ALH-Pro-Mobile (GPL-3.0):
// Services/DedupCore.cs, Services/StreamingDedup.cs,
// Services/SceneDetector.cs, Services/VideoStream.cs (StreamCut).
//
// Upstream dedup is a set of *stateful sequence* engines; this ABI is a
// stateless pair decision (prev stats + params -> 0 new / 1 duplicate /
// 2 scene cut), so the sequence-level parts cannot be reproduced here
// and are the caller's job: content-fps grid estimation + phase align
// (level 0 smart / level 1 anime / manual algo 0), the 6-frame SSIM
// reference window and static-segment merging (manual algo 1), and the
// mpdecimate reference-frame hold (manual algo 2). fps/phase_align are
// therefore accepted but unused by the pair decision. What is aligned
// exactly is each engine's per-pair threshold test:
//
//   level 2 (manual), algo 1 (frame-diff + SSIM, SsimDedupEngine):
//     duplicate iff sad < clamp(sad_thr,0.5,10)
//               and ssim > clamp(ssim_thr,0.90,0.999)
//               and changed_frac < 0.10 (ManualProtectRatio, 4x4 macro
//                   blocks with block SAD > blockThr=4 — callers should
//                   pass sad_thr=4.0 to alhios_frame_stats to match)
//               and, if protect_small_motion, no macro block changed
//                   (approximation: upstream requires max block diff
//                   < blockThr*2=8; the stats struct carries no max
//                   block diff, so any changed block vetoes the dup).
//   level 2, algo 2 (mpdecimate): hi=clamp(hi,4,24), lo=clamp(lo,2,10),
//     frac=clamp(frac,0.1,0.6). Upstream: duplicate iff no 8x8 block
//     SAD sum exceeds 64*hi and at most frac of blocks exceed 64*lo.
//     Approximation from pair stats: duplicate iff mean sad <= hi and
//     changed_frac <= frac, where changed_frac must be computed with
//     sad_thr=lo (fraction of blocks whose mean diff exceeds lo). A
//     single hot block can be missed because stats carry no max.
//   level 2, algo 3 (scene threshold, SceneThresholdEngine):
//     duplicate iff sad/255 <= clamp(scene_thr,0.001,0.5)
//     (upstream keeps the frame when MAFD > thr).
//   level 2, algo 0 (content-fps sampling): upstream keeps frames on a
//     floating grid regardless of similarity; the pair-level fallback
//     is the SSIM test above with the supplied sad/ssim thresholds.
//   level 0 (smart): the batch content-fps estimate is sequence-level;
//     the pair fallback mirrors upstream's balanced/aggressive SSIM
//     fallback thresholds via DedupTier: force = 1.0 (smart 0 balanced)
//     / 1.5 (smart 1 aggressive) / 0.7 (smart 2 conservative),
//     sad_thr = clamp(3.0*force,1,7),
//     ssim_thr = max(1-(1-0.97)*force, 0.985/0.99/0.995 by smart),
//     protect ratio = clamp(0.30*force,0.05,0.60).
//   level 1 (anime): upstream is a hold-pattern grid (divisors
//     2.0/3.0/2.5/1.6/4.0 by AnimeIndex); pair fallback is a strict
//     SSIM test (anime holds are near-exact repeats): sad < sad_thr
//     (default 3.0) and ssim > max(ssim_thr,0.99) and
//     changed_frac < 0.10. The header's anime field (0 off, 1..3 hold
//     patterns, 4 smart) only selects this path; the exact hold
//     pattern is sequence-level.
//
// Scene cut (alhios_is_scene_cut): upstream calls
// SceneDetector.IsCut(sceneCut/100, lumaDelta, motionMedian,
// histCorrelation, rgbMeanDiff) with limit=clamp(threshold,0.2,0.8):
// cut iff (delta >= max(limit,1.8*motionMedian) and histCorr < 0.6)
// or rgbMeanDiff >= 375*limit. Pair stats carry no motion history and
// no RGB means, so motionMedian=0 and the colour branch is omitted;
// histCorr is approximated as 1-hist_diff (histogram intersection).
// alhios_dedup_decide reports 2 for a cut at the upstream default
// sceneCut=40 before applying the dedup test (a cut is never a dup).
//
// frame_stats: luma = BT.601 (0.299/0.587/0.114). sad = mean abs luma
// diff. ssim = mean of per-8x8-block SSIM with upstream constants
// C1=6.5025, C2=58.5225 (upstream BlockSsim uses 16x16 blocks on a
// downscaled gray frame; the header contract here is 8x8 windows on
// the frames as given). changed_frac = fraction of 4x4 macro blocks
// (upstream FrameMotionStats grid) whose mean abs luma diff exceeds
// sad_thr. hist_diff = 1 - luma histogram (256 bins) intersection.
//
// C++17, no third-party dependencies.
#include "alh_engine.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>

namespace {

inline double clampd(double v, double lo, double hi) {
    if (!(v >= lo)) return lo;  // also catches NaN
    return std::min(v, hi);
}

inline int luma_of(const uint8_t* p) {
    return (int)std::lround(0.299 * p[0] + 0.587 * p[1] + 0.114 * p[2]);
}

// Upstream SceneDetector.IsCut, luma+histogram branch (see header note).
bool is_cut(const AlhiosFrameStats& s, double threshold) {
    const double limit = clampd(threshold, 0.2, 0.8);
    const double delta = clampd(s.sad / 255.0, 0.0, 1.0);
    const double hist_corr = clampd(1.0 - s.hist_diff, 0.0, 1.0);
    return delta >= limit && hist_corr < 0.6;
}

// SsimDedupEngine per-pair test.
bool ssim_dup(const AlhiosFrameStats& s, double sad_thr, double ssim_thr,
              double protect_ratio, bool protect_small_motion) {
    if (!(s.sad < sad_thr)) return false;
    if (!(s.ssim > ssim_thr)) return false;
    if (!(s.changed_frac < protect_ratio)) return false;
    if (protect_small_motion && s.changed_frac > 0.0) return false;
    return true;
}

}  // namespace

extern "C" int alhios_frame_stats(const uint8_t* prev_rgba, const uint8_t* cur_rgba,
                                  int w, int h, double sad_thr,
                                  AlhiosFrameStats* out) {
    if (!prev_rgba || !cur_rgba || !out || w <= 0 || h <= 0) return ALHIOS_ERR_ARG;
    const size_t n = (size_t)w * h;
    std::vector<uint8_t> a(n), b(n);
    double sad_sum = 0.0;
    double hist_a[256] = {0}, hist_b[256] = {0};
    for (size_t i = 0; i < n; i++) {
        int va = luma_of(prev_rgba + i * 4);
        int vb = luma_of(cur_rgba + i * 4);
        a[i] = (uint8_t)va;
        b[i] = (uint8_t)vb;
        sad_sum += std::abs(va - vb);
        hist_a[va] += 1.0;
        hist_b[vb] += 1.0;
    }
    out->sad = sad_sum / (double)n;

    double intersection = 0.0;
    for (int i = 0; i < 256; i++)
        intersection += std::min(hist_a[i], hist_b[i]) / (double)n;
    out->hist_diff = clampd(1.0 - intersection, 0.0, 1.0);

    // 8x8-window SSIM (upstream C1/C2 constants).
    const double kC1 = 6.5025, kC2 = 58.5225;
    const int bs = 8;
    double total = 0.0;
    int blocks = 0;
    for (int by = 0; by < h; by += bs) {
        for (int bx = 0; bx < w; bx += bs) {
            int x1 = std::min(w, bx + bs), y1 = std::min(h, by + bs);
            double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
            int cnt = 0;
            for (int y = by; y < y1; y++) {
                size_t row = (size_t)y * w;
                for (int x = bx; x < x1; x++) {
                    double va = a[row + x], vb = b[row + x];
                    sa += va; sb += vb;
                    saa += va * va; sbb += vb * vb; sab += va * vb;
                    cnt++;
                }
            }
            if (cnt == 0) continue;
            double ma = sa / cnt, mb = sb / cnt;
            double va = saa / cnt - ma * ma;
            double vb = sbb / cnt - mb * mb;
            double cov = sab / cnt - ma * mb;
            total += (2.0 * ma * mb + kC1) * (2.0 * cov + kC2) /
                     ((ma * ma + mb * mb + kC1) * (va + vb + kC2));
            blocks++;
        }
    }
    out->ssim = blocks > 0 ? clampd(total / blocks, -1.0, 1.0) : 0.0;

    // 4x4 macro blocks (upstream FrameMotionStats grid).
    const int bw = std::max(1, w / 4), bh = std::max(1, h / 4);
    int changed = 0;
    for (int by = 0; by < 4; by++) {
        for (int bx = 0; bx < 4; bx++) {
            int x0 = bx * bw, x1 = std::min(w, (bx + 1) * bw);
            int y0 = by * bh, y1 = std::min(h, (by + 1) * bh);
            if (x0 >= w || y0 >= h || x1 <= x0 || y1 <= y0) continue;
            double s = 0.0;
            int cnt = 0;
            for (int y = y0; y < y1; y++) {
                size_t row = (size_t)y * w;
                for (int x = x0; x < x1; x++) {
                    s += std::abs((int)a[row + x] - (int)b[row + x]);
                    cnt++;
                }
            }
            if (cnt > 0 && s / cnt > sad_thr) changed++;
        }
    }
    out->changed_frac = changed / 16.0;
    return ALHIOS_OK;
}

extern "C" int alhios_is_scene_cut(const AlhiosFrameStats* stats,
                                   int scene_cut_0_100) {
    if (!stats) return 0;
    const int v = std::max(0, std::min(100, scene_cut_0_100));
    return is_cut(*stats, v / 100.0) ? 1 : 0;
}

extern "C" int alhios_dedup_decide(const AlhiosFrameStats* stats,
                                   const AlhiosDedupParams* params) {
    if (!stats || !params) return 0;
    const AlhiosFrameStats& s = *stats;
    // A scene cut (upstream default sceneCut=40) is never a duplicate.
    if (is_cut(s, 0.40)) return 2;

    const double sad_thr_in = params->sad_thr > 0 ? params->sad_thr : 3.0;
    const double ssim_thr_in = params->ssim_thr > 0 ? params->ssim_thr : 0.97;
    bool dup = false;

    if (params->level == 0) {
        // Smart: DedupTier-scaled SSIM fallback thresholds.
        const int smart = std::max(0, std::min(2, params->smart));
        const double force = smart == 1 ? 1.5 : smart == 2 ? 0.7 : 1.0;
        const double sad_thr = clampd(3.0 * force, 1.0, 7.0);
        const double ssim_floor = smart == 1 ? 0.985 : smart == 2 ? 0.995 : 0.99;
        const double ssim_thr = std::max(1.0 - (1.0 - 0.97) * force, ssim_floor);
        const double protect = clampd(0.30 * force, 0.05, 0.60);
        dup = ssim_dup(s, sad_thr, ssim_thr, protect, params->protect_small_motion != 0);
    } else if (params->level == 1) {
        // Anime hold: strict near-exact repeat test.
        dup = ssim_dup(s, clampd(sad_thr_in, 0.5, 10.0),
                       std::max(clampd(ssim_thr_in, 0.90, 0.999), 0.99),
                       0.10, params->protect_small_motion != 0);
    } else {
        // Manual (level 2; any other value also lands here).
        switch (params->algo) {
            case 2: {  // mpdecimate approximation (see header note)
                const double hi = clampd(params->hi > 0 ? params->hi : 12, 4, 24);
                const double frac = clampd(params->frac > 0 ? params->frac : 0.33, 0.1, 0.6);
                dup = s.sad <= hi && s.changed_frac <= frac;
                break;
            }
            case 3: {  // scene-threshold engine
                const double thr = clampd(params->scene_thr > 0 ? params->scene_thr : 0.01,
                                          0.001, 0.5);
                dup = clampd(s.sad / 255.0, 0.0, 1.0) <= thr;
                break;
            }
            case 0:   // content-fps sampling: SSIM pair fallback
            case 1:   // frame-diff + SSIM
            default:
                dup = ssim_dup(s, clampd(sad_thr_in, 0.5, 10.0),
                               clampd(ssim_thr_in, 0.90, 0.999),
                               0.10, params->protect_small_motion != 0);
                break;
        }
    }
    return dup ? 1 : 0;
}
