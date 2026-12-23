// ALH iOS engine — shared C ABI between the Swift job layer and the
// portable C++ core (ncnn upscale / RIFE / dedup / image post-processing).
// The same core sources compile on Linux for the native test harness in
// native_tests/, so this header must stay free of Apple/ncnn types.
#pragma once
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

// Return codes: 0 ok, negative on error, 1 = cancelled by caller flag.
enum {
    ALHIOS_OK = 0,
    ALHIOS_CANCELLED = 1,
    ALHIOS_ERR_ARG = -1,
    ALHIOS_ERR_MODEL = -2,
    ALHIOS_ERR_INFER = -3,
    ALHIOS_ERR_OOM = -4
};

// Directory containing models/upx and models/video (bundle resource dir
// on iOS, repo models/ dir in the Linux harness). Must be set before the
// first inference call; changing it drops cached nets.
void alhios_set_model_dir(const char* path);

// backend: 0 = auto (GPU if Vulkan device usable, else CPU),
//          1 = GPU (Vulkan/MoltenVK, falls back to CPU on failure),
//          2 = CPU only. Mirrors AppSettings.InferenceBackendMode.
void alhios_set_backend(int backend);
// 1 if the last net was created on GPU, 2 if CPU, 0 if none yet.
int alhios_backend_active(void);
// Inference threads; 0 = auto. Driven by the perf gear setting.
void alhios_set_threads(int threads);
// Drop cached ncnn nets (settings change / memory pressure).
void alhios_reset_sessions(void);

// Photo/video upscale of one RGBA8 frame.
//   kind: 0 = photo (model 0..4 per UpscaleService.ModelList),
//         1 = video (model 0 = general, 1 = anime).
//   scale: target factor 2..4. Output is exactly (w*scale) x (h*scale)
//          RGBA8, tightly packed; caller allocates w*scale*h*scale*4.
//   tile_cap: max tile edge in input pixels, 0 = model default.
//   cancel: optional flag polled between tiles (non-zero aborts).
//   progress: optional 0..1 fraction updated as tiles complete.
int alhios_upscale_rgba(int kind, int model, int scale, int tile_cap,
                        const uint8_t* in_rgba, int w, int h,
                        uint8_t* out_rgba,
                        const volatile int* cancel, volatile float* progress);

// Native output factor of a photo model (for logging/UI parity checks).
int alhios_photo_model_native_scale(int model);

// RIFE frame interpolation of one intermediate frame at time t in (0,1).
//   model: 0 = rife-v4.13-lite, 1 = rife-v4.6.
//   quality: upstream RifeQuality (0 = standard, 1 = fast pre-shrink).
//   half_res_flow: use the half-resolution-flow param variant.
// Input/output RGBA8 w x h tightly packed. w/h are padded internally
// to the alignment the model needs and cropped back.
int alhios_rife_rgba(int model, int quality, int half_res_flow, float t,
                     const uint8_t* in0_rgba, const uint8_t* in1_rgba,
                     int w, int h, uint8_t* out_rgba,
                     const volatile int* cancel);

// ---- image helpers (alh_image.cpp) ----

// Blur-repair pre-scale factor for repair mode 0..5
// (0 auto, 1 legacy->auto, 2 off, 3 = 50%, 4 = 25%, 5 = 75%),
// mirroring BlurPreScalePolicy. Auto estimates blur from gradient energy.
float alhios_blur_prescale_factor(const uint8_t* rgba, int w, int h, int repair_mode);

// In-place post-processing, params are the Dart spec fields 0..100
// (denoise is 0..3): denoise, sharpen, clarity, unsharp, dehaze,
// detail, deblur. Zero values are exact no-ops.
void alhios_postprocess_rgba(uint8_t* rgba, int w, int h,
                             int denoise, int sharpen, int clarity,
                             int unsharp, int dehaze, int detail, int deblur);

// Bicubic resize RGBA8 (used for pre-scale and non-native factors).
int alhios_resize_rgba(const uint8_t* in_rgba, int w, int h,
                       uint8_t* out_rgba, int out_w, int out_h);

// RGBA8 <-> planar YUV420p (BT.601 limited range, matching the ALH
// Frame kernel's plane layout). w/h must be even for YUV420p.
void alhios_rgba_to_yuv420p(const uint8_t* rgba, int w, int h,
                            uint8_t* y, uint8_t* u, uint8_t* v);
void alhios_yuv420p_to_rgba(const uint8_t* y, const uint8_t* u, const uint8_t* v,
                            int w, int h, uint8_t* rgba);

// ---- dedup / scene-cut analysis (alh_dedup.cpp) ----

typedef struct {
    double sad;          // mean abs luma diff (0..255)
    double ssim;         // global SSIM on luma (approx, windowed 8x8)
    double changed_frac; // fraction of blocks whose SAD exceeds sad_thr
    double hist_diff;    // luma histogram intersection distance 0..1
} AlhiosFrameStats;

// Compare two RGBA frames of the same size.
int alhios_frame_stats(const uint8_t* prev_rgba, const uint8_t* cur_rgba,
                       int w, int h, double sad_thr, AlhiosFrameStats* out);

// Dedup decision parameters mirroring the Dart spec fields.
typedef struct {
    int level;        // DedupLevel 0..2
    int smart;        // DedupSmart 0..2
    int anime;        // DedupAnime 0..4 (0 off, 1..3 hold patterns, 4 smart)
    double fps;       // DedupFps content fps
    int algo;         // DedupAlgo 0..3
    int phase_align;  // DedupPhaseAlign
    double sad_thr;   // DedupSadThr
    double ssim_thr;  // DedupSsimThr
    int protect_small_motion; // DedupProtectSmallMotion
    int hi;           // DedupHi
    int lo;           // DedupLo
    double frac;      // DedupFrac
    double scene_thr; // DedupSceneThr
} AlhiosDedupParams;

// Returns 1 if cur is a duplicate of prev under the parameters,
// 0 if it is new content, 2 if it is a scene cut.
int alhios_dedup_decide(const AlhiosFrameStats* stats,
                        const AlhiosDedupParams* params);

// Scene-cut test from stats; threshold is the Dart sceneCut 0..100.
int alhios_is_scene_cut(const AlhiosFrameStats* stats, int scene_cut_0_100);

#ifdef __cplusplus
}
#endif
