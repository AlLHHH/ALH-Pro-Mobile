/*
 * rife_warp_core.c — CPU fallback implementation of the RIFE rife.Warp sampling layer.
 *
 * Algorithm follows nihui/rife-ncnn-vulkan Warp::forward(Mat) (MIT):
 *   out(y,x) = bilinear(image, x + flow_x(y,x), y + flow_y(y,x))
 * with floor + clamp exactly like the upstream CPU path.
 *
 * This file is C11 + pthreads only (no libc++/libatomic/libgomp dependency) so
 * librifewarp.so loads on all three Android ABIs. Statistics use 32-bit atomics.
 */
#include "rife_warp_core.h"

#include <math.h>
#include <pthread.h>
#include <string.h>
#include <time.h>

#define RW_MAX_THREADS 32
#define RW_EXPORT __attribute__((visibility("default")))

static volatile int g_desired_threads = 1;
static uint32_t g_calls;
static uint32_t g_parallel_calls;
static uint32_t g_us;
static uint32_t g_mpix;
static uint32_t g_last_threads = 1;

typedef struct
{
    const float* image;
    size_t image_cstep;
    const float* flow_x;
    const float* flow_y;
    float* out;
    size_t out_cstep;
    int w;
    int h;
    int channels;
} warp_job;

static pthread_mutex_t g_pool_mutex = PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t g_pool_start = PTHREAD_COND_INITIALIZER;
static pthread_cond_t g_pool_done = PTHREAD_COND_INITIALIZER;
static int g_spawned = 0;
static uint32_t g_generation = 0;
static uint32_t g_done = 0;
static int g_active_workers = 1;
static warp_job g_job;

typedef struct
{
    int id;
    uint32_t initial_generation;
} thread_start;

static thread_start g_thread_start[RW_MAX_THREADS];

static void warp_rows(const warp_job* job, int worker_id, int worker_count)
{
    const int total_rows = job->channels * job->h;
    const int row_begin = (int)(((long long)total_rows * worker_id) / worker_count);
    const int row_end = (int)(((long long)total_rows * (worker_id + 1)) / worker_count);
    const int w = job->w;
    const int h = job->h;

    for (int row = row_begin; row < row_end; row++)
    {
        const int q = row / h;
        const int y = row - q * h;

        const float* image = job->image + (size_t)q * job->image_cstep;
        float* outptr = job->out + (size_t)q * job->out_cstep;
        const float* fxptr = job->flow_x + (size_t)y * (size_t)w;
        const float* fyptr = job->flow_y + (size_t)y * (size_t)w;
        float* outrow = outptr + (size_t)y * (size_t)w;

        for (int x = 0; x < w; x++)
        {
            const float flow_x = fxptr[x];
            const float flow_y = fyptr[x];

            const float sample_x = (float)x + flow_x;
            const float sample_y = (float)y + flow_y;

            int x0 = (int)floorf(sample_x);
            int y0 = (int)floorf(sample_y);
            int x1 = x0 + 1;
            int y1 = y0 + 1;

            if (x0 < 0) x0 = 0;
            if (x0 > w - 1) x0 = w - 1;
            if (y0 < 0) y0 = 0;
            if (y0 > h - 1) y0 = h - 1;
            if (x1 < 0) x1 = 0;
            if (x1 > w - 1) x1 = w - 1;
            if (y1 < 0) y1 = 0;
            if (y1 > h - 1) y1 = h - 1;

            const float alpha = sample_x - (float)x0;
            const float beta = sample_y - (float)y0;

            const float* r0 = image + (size_t)y0 * (size_t)w;
            const float* r1 = image + (size_t)y1 * (size_t)w;
            const float v0 = r0[x0];
            const float v1 = r0[x1];
            const float v2 = r1[x0];
            const float v3 = r1[x1];

            const float v4 = v0 * (1.f - alpha) + v1 * alpha;
            const float v5 = v2 * (1.f - alpha) + v3 * alpha;

            outrow[x] = v4 * (1.f - beta) + v5 * beta;
        }
    }
}

static void* warp_worker(void* arg)
{
    const thread_start* start = (const thread_start*)arg;
    const int id = start->id;
    uint32_t seen = start->initial_generation;

    pthread_mutex_lock(&g_pool_mutex);
    for (;;)
    {
        while (g_generation == seen)
            pthread_cond_wait(&g_pool_start, &g_pool_mutex);
        seen = g_generation;

        if (id >= g_active_workers)
            continue;

        warp_job job = g_job;
        const int workers = g_active_workers;
        pthread_mutex_unlock(&g_pool_mutex);

        warp_rows(&job, id, workers);

        pthread_mutex_lock(&g_pool_mutex);
        g_done++;
        if (g_done == (uint32_t)(workers - 1))
            pthread_cond_signal(&g_pool_done);
    }
    return NULL;
}

static void ensure_workers_locked(int want)
{
    while (g_spawned < want - 1 && g_spawned < RW_MAX_THREADS - 1)
    {
        const int id = g_spawned + 1;
        g_thread_start[id].id = id;
        g_thread_start[id].initial_generation = g_generation;
        pthread_t tid;
        if (pthread_create(&tid, NULL, warp_worker, &g_thread_start[id]) != 0)
            break;
        pthread_detach(tid);
        g_spawned++;
    }
}

static void run_cpu_job(const warp_job* job)
{
    uint32_t desired = (uint32_t)__atomic_load_n(&g_desired_threads, __ATOMIC_RELAXED);
    if (desired < 1) desired = 1;
    if (desired > RW_MAX_THREADS) desired = RW_MAX_THREADS;

    const int rows = job->channels * job->h;
    int active = (int)desired;
    if (active > rows) active = rows;
    if (active < 1) active = 1;

    if (active <= 1 || rows <= 1)
    {
        warp_rows(job, 0, 1);
        __atomic_store_n(&g_last_threads, 1u, __ATOMIC_RELAXED);
        return;
    }

    pthread_mutex_lock(&g_pool_mutex);
    ensure_workers_locked(active);
    if (g_spawned < active - 1)
    {
        /* If pthread_create failed, fall back to the threads we actually have. */
        active = g_spawned + 1;
    }
    g_job = *job;
    g_active_workers = active;
    g_done = 0;
    g_generation++;
    pthread_cond_broadcast(&g_pool_start);
    pthread_mutex_unlock(&g_pool_mutex);

    warp_rows(job, 0, active);

    pthread_mutex_lock(&g_pool_mutex);
    while (g_done < (uint32_t)(active - 1))
        pthread_cond_wait(&g_pool_done, &g_pool_mutex);
    pthread_mutex_unlock(&g_pool_mutex);

    __atomic_store_n(&g_last_threads, (uint32_t)active, __ATOMIC_RELAXED);
}

static uint64_t now_us(void)
{
    struct timespec ts;
    if (clock_gettime(CLOCK_MONOTONIC, &ts) != 0)
        return 0;
    return (uint64_t)ts.tv_sec * 1000000ULL + (uint64_t)(ts.tv_nsec / 1000);
}

__attribute__((visibility("hidden")))
void rife_warp_cpu_planes(const float* image, size_t image_cstep,
                          const float* flow_x, const float* flow_y,
                          float* out, size_t out_cstep,
                          int w, int h, int channels)
{
    if (!image || !flow_x || !flow_y || !out || w <= 0 || h <= 0 || channels <= 0)
        return;

    warp_job job;
    job.image = image;
    job.image_cstep = image_cstep;
    job.flow_x = flow_x;
    job.flow_y = flow_y;
    job.out = out;
    job.out_cstep = out_cstep;
    job.w = w;
    job.h = h;
    job.channels = channels;

    const uint64_t t0 = now_us();
    run_cpu_job(&job);
    const uint64_t t1 = now_us();
    const uint32_t elapsed = (t1 > t0 && (t1 - t0) < 0xffffffffULL) ? (uint32_t)(t1 - t0) : 0;
    const uint32_t active_threads = __atomic_load_n(&g_last_threads, __ATOMIC_RELAXED);
    const uint64_t pixels = (uint64_t)w * (uint64_t)h * (uint64_t)channels;
    const uint32_t mpix = (uint32_t)((pixels + 500000ULL) / 1000000ULL);

    __atomic_add_fetch(&g_calls, 1u, __ATOMIC_RELAXED);
    if (active_threads > 1)
        __atomic_add_fetch(&g_parallel_calls, 1u, __ATOMIC_RELAXED);
    __atomic_add_fetch(&g_us, elapsed, __ATOMIC_RELAXED);
    __atomic_add_fetch(&g_mpix, mpix, __ATOMIC_RELAXED);
}

RW_EXPORT void rife_warp_set_threads(int num_threads)
{
    if (num_threads < 1) num_threads = 1;
    if (num_threads > RW_MAX_THREADS) num_threads = RW_MAX_THREADS;
    __atomic_store_n(&g_desired_threads, num_threads, __ATOMIC_RELAXED);
}

RW_EXPORT void rife_warp_get_stats(uint32_t* calls, uint32_t* parallel_calls,
                                   uint32_t* microseconds, uint32_t* megapixels,
                                   uint32_t* threads)
{
    if (calls) *calls = __atomic_load_n(&g_calls, __ATOMIC_RELAXED);
    if (parallel_calls) *parallel_calls = __atomic_load_n(&g_parallel_calls, __ATOMIC_RELAXED);
    if (microseconds) *microseconds = __atomic_load_n(&g_us, __ATOMIC_RELAXED);
    if (megapixels) *megapixels = __atomic_load_n(&g_mpix, __ATOMIC_RELAXED);
    if (threads) *threads = __atomic_load_n(&g_last_threads, __ATOMIC_RELAXED);
}

RW_EXPORT void rife_warp_reset_stats(void)
{
    __atomic_store_n(&g_calls, 0u, __ATOMIC_RELAXED);
    __atomic_store_n(&g_parallel_calls, 0u, __ATOMIC_RELAXED);
    __atomic_store_n(&g_us, 0u, __ATOMIC_RELAXED);
    __atomic_store_n(&g_mpix, 0u, __ATOMIC_RELAXED);
}

RW_EXPORT int rife_warp_run(const float* image, const float* flow, float* out,
                            int w, int h, int channels)
{
    if (!image || !flow || !out || w <= 0 || h <= 0 || channels <= 0)
        return -1;
    const size_t plane = (size_t)w * (size_t)h;
    rife_warp_cpu_planes(image, plane, flow, flow + plane, out, plane, w, h, channels);
    return 0;
}
