/* rife_warp_core.h — CPU fallback core for rife.Warp (no ncnn dependency). */
#ifndef ALH_RIFE_WARP_CORE_H
#define ALH_RIFE_WARP_CORE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* CPU bilinear warp. Pointers are channel-base pointers in float elements;
 * image_cstep/out_cstep are per-channel strides in elements.
 * Internal to librifewarp.so (hidden from dynamic exports). */
__attribute__((visibility("hidden")))
void rife_warp_cpu_planes(const float* image, size_t image_cstep,
                          const float* flow_x, const float* flow_y,
                          float* out, size_t out_cstep,
                          int w, int h, int channels);

void rife_warp_set_threads(int num_threads);
void rife_warp_get_stats(uint32_t* calls, uint32_t* parallel_calls,
                         uint32_t* microseconds, uint32_t* megapixels,
                         uint32_t* threads);
void rife_warp_reset_stats(void);

/* Standalone CPU entry (image: c*h*w, flow: 2*h*w interleaved by channel, out: c*h*w). */
int rife_warp_run(const float* image, const float* flow, float* out,
                  int w, int h, int channels);

#ifdef __cplusplus
}
#endif

#endif /* ALH_RIFE_WARP_CORE_H */
