#include "alh_npu_internal.h"

#include <dlfcn.h>
#include <errno.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

#if defined(__aarch64__)
#include "nnapi_provider_factory.h"
#include "onnxruntime_c_api.h"
#endif

void alh_npu_set_msg(char* buf, int cap, const char* msg) {
    if (!buf || cap <= 0) return;
    if (!msg) {
        buf[0] = '\0';
        return;
    }
    size_t len = strlen(msg);
    if (len >= (size_t)cap) len = (size_t)cap - 1;
    memcpy(buf, msg, len);
    buf[len] = '\0';
}

int alh_npu_file_exists(const char* path) {
    struct stat st;
    return path && path[0] != '\0' && stat(path, &st) == 0 && S_ISREG(st.st_mode) && st.st_size > 0;
}

void alh_npu_join_path(char* out, size_t cap, const char* dir, const char* file) {
    snprintf(out, cap, "%s/%s", dir, file);
}

ALH_NPU_EXPORT const char* alh_npu_build_tag(void) {
    return "alh-npu-multi-ort132-qnn253-litert250-v4";
}

#if !defined(__aarch64__)

ALH_NPU_EXPORT int alh_npu_probe_ex(const char* native_lib_dir, int* out_kind, char* info_buf, int info_cap) {
    (void)native_lib_dir;
    if (out_kind) *out_kind = ALH_NPU_NONE;
    alh_npu_set_msg(info_buf, info_cap, "当前架构不是 arm64-v8a，跳过 NPU 加速");
    return 0;
}

ALH_NPU_EXPORT int alh_npu_probe(const char* native_lib_dir, char* info_buf, int info_cap) {
    int kind = ALH_NPU_NONE;
    return alh_npu_probe_ex(native_lib_dir, &kind, info_buf, info_cap);
}

ALH_NPU_EXPORT void* alh_npu_session_create_ex(
    int backend_kind,
    const char* native_lib_dir,
    const char* model_path,
    const char* cache_path,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    (void)backend_kind;
    (void)native_lib_dir;
    (void)model_path;
    (void)cache_path;
    (void)perf_mode;
    alh_npu_set_msg(err_buf, err_cap, "当前架构不支持 NPU 加速");
    return NULL;
}

ALH_NPU_EXPORT void* alh_npu_session_create(
    const char* native_lib_dir,
    const char* onnx_path,
    const char* ctx_cache_path,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    return alh_npu_session_create_ex(ALH_NPU_QNN_HTP, native_lib_dir, onnx_path, ctx_cache_path, perf_mode, err_buf, err_cap);
}

ALH_NPU_EXPORT int alh_npu_session_run(
    void* handle,
    const float* input_nchw,
    int in_w,
    int in_h,
    int in_c,
    float* output_nchw,
    int out_cap_floats,
    int* out_w,
    int* out_h,
    int* out_c,
    char* err_buf,
    int err_cap) {
    (void)handle;
    (void)input_nchw;
    (void)in_w;
    (void)in_h;
    (void)in_c;
    (void)output_nchw;
    (void)out_cap_floats;
    if (out_w) *out_w = 0;
    if (out_h) *out_h = 0;
    if (out_c) *out_c = 0;
    alh_npu_set_msg(err_buf, err_cap, "当前架构不支持 NPU 加速");
    return -1;
}

ALH_NPU_EXPORT int alh_npu_session_run_nhwc(
    void* handle,
    const float* input_nhwc,
    int in_w,
    int in_h,
    int in_c,
    float* output_nhwc,
    int out_cap_floats,
    int* out_w,
    int* out_h,
    int* out_c,
    char* err_buf,
    int err_cap) {
    (void)handle;
    (void)input_nhwc;
    (void)in_w;
    (void)in_h;
    (void)in_c;
    (void)output_nhwc;
    (void)out_cap_floats;
    if (out_w) *out_w = 0;
    if (out_h) *out_h = 0;
    if (out_c) *out_c = 0;
    alh_npu_set_msg(err_buf, err_cap, "当前架构不支持 LiteRT NHWC 直通");
    return -3;
}

ALH_NPU_EXPORT void alh_npu_session_destroy(void* handle) {
    (void)handle;
}

#else

typedef const OrtApiBase* (*OrtGetApiBaseFn)(void);
typedef OrtStatus* (*OrtAppendNnapiFn)(OrtSessionOptions*, uint32_t);

// Minimal NNAPI device enumeration types (stable since Android API 29).
typedef struct ANeuralNetworksDevice ANeuralNetworksDevice;
typedef int (*NnapiGetDeviceCountFn)(uint32_t* num_devices);
typedef int (*NnapiGetDeviceFn)(uint32_t dev_index, ANeuralNetworksDevice** device);
typedef int (*NnapiDeviceGetTypeFn)(const ANeuralNetworksDevice* device, int32_t* type);
typedef int (*NnapiDeviceGetNameFn)(const ANeuralNetworksDevice* device, const char** name);

enum {
    ALH_ANEURALNETWORKS_DEVICE_ACCELERATOR = 4,
};

static const char* kQnnEpRegName = "QNNExecutionProvider";

static pthread_mutex_t g_ort_mu = PTHREAD_MUTEX_INITIALIZER;
static void* g_ort_dl = NULL;
static void* g_nnapi_dl = NULL;
static const OrtApi* g_ort = NULL;
static OrtEnv* g_env = NULL;
static int g_qnn_ep_registered = 0;
static OrtAppendNnapiFn g_nnapi_append = NULL;

typedef struct AlhOrtSession {
    AlhNpuHandleHeader header;
    OrtSession* session;
    OrtMemoryInfo* mem_info;
    char* input_name;
    char* output_name;
    int out_c;
    int out_h;
    int out_w;
    pthread_mutex_t lock;
} AlhOrtSession;

static void configure_adsp_env(const char* native_lib_dir) {
    if (!native_lib_dir || native_lib_dir[0] == '\0') return;
    char adsp_path[1024];
    snprintf(adsp_path, sizeof(adsp_path),
             "%s;/vendor/dsp/cdsp;/vendor/lib/rfsa/adsp;/system/lib/rfsa/adsp;/dsp",
             native_lib_dir);
    setenv("ADSP_LIBRARY_PATH", adsp_path, 1);
}

static int ensure_ort_loaded(const char* native_lib_dir, char* err_buf, int err_cap) {
    if (g_ort && g_env) return 1;
    if (!native_lib_dir || native_lib_dir[0] == '\0') {
        alh_npu_set_msg(err_buf, err_cap, "nativeLibraryDir 为空");
        return 0;
    }
    char ort_path[512];
    alh_npu_join_path(ort_path, sizeof(ort_path), native_lib_dir, "libonnxruntime.so");
    if (!alh_npu_file_exists(ort_path)) {
        alh_npu_set_msg(err_buf, err_cap, "安装包未包含 libonnxruntime.so");
        return 0;
    }
    if (!g_ort_dl) {
        g_ort_dl = dlopen(ort_path, RTLD_NOW | RTLD_LOCAL);
        if (!g_ort_dl) {
            char msg[512];
            snprintf(msg, sizeof(msg), "dlopen libonnxruntime.so 失败: %s", dlerror());
            alh_npu_set_msg(err_buf, err_cap, msg);
            return 0;
        }
    }
    OrtGetApiBaseFn get_base = (OrtGetApiBaseFn)dlsym(g_ort_dl, "OrtGetApiBase");
    if (!get_base) {
        alh_npu_set_msg(err_buf, err_cap, "libonnxruntime.so 缺少 OrtGetApiBase");
        return 0;
    }
    const OrtApiBase* base = get_base();
    if (!base || !base->GetApi) {
        alh_npu_set_msg(err_buf, err_cap, "OrtGetApiBase 返回无效结构");
        return 0;
    }
    g_ort = base->GetApi(32);
    if (!g_ort) {
        g_ort = base->GetApi(ORT_API_VERSION);
    }
    if (!g_ort) {
        g_ort = base->GetApi(29);
    }
    if (!g_ort) {
        alh_npu_set_msg(err_buf, err_cap, "ORT C API 版本不兼容");
        return 0;
    }
    if (!g_nnapi_append) {
        g_nnapi_append = (OrtAppendNnapiFn)dlsym(g_ort_dl, "OrtSessionOptionsAppendExecutionProvider_Nnapi");
    }
    if (!g_env) {
        OrtStatus* st = g_ort->CreateEnv(ORT_LOGGING_LEVEL_ERROR, "ALHProNpu", &g_env);
        if (st) {
            alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
            g_ort->ReleaseStatus(st);
            g_env = NULL;
            return 0;
        }
    }
    return 1;
}

static int has_cdsp_rpc(void) {
    // 优先通过短库名 dlopen（Android 12+ <uses-native-library> 放行后的标准加载方式）。
    void* h = dlopen("libcdsprpc.so", RTLD_LAZY | RTLD_LOCAL);
    if (h) {
        dlclose(h);
        return 1;
    }
    if (access("/vendor/lib64/libcdsprpc.so", R_OK) == 0 ||
        access("/system/lib64/libcdsprpc.so", R_OK) == 0) {
        h = dlopen("/vendor/lib64/libcdsprpc.so", RTLD_LAZY | RTLD_LOCAL);
        if (h) {
            dlclose(h);
            return 1;
        }
        h = dlopen("/system/lib64/libcdsprpc.so", RTLD_LAZY | RTLD_LOCAL);
        if (h) {
            dlclose(h);
            return 1;
        }
    }
    return 0;
}

// Caller must hold g_ort_mu.
static int ensure_qnn_ep_registered(const char* native_lib_dir, const OrtEpDevice** out_dev, char* err_buf, int err_cap) {
    if (out_dev) *out_dev = NULL;
    if (!g_qnn_ep_registered) {
        char ep_path[512];
        alh_npu_join_path(ep_path, sizeof(ep_path), native_lib_dir, "libonnxruntime_providers_qnn.so");
        if (!alh_npu_file_exists(ep_path)) {
            alh_npu_set_msg(err_buf, err_cap, "安装包未包含 libonnxruntime_providers_qnn.so");
            return 0;
        }
        OrtStatus* st = g_ort->RegisterExecutionProviderLibrary(g_env, kQnnEpRegName, ep_path);
        if (st) {
            alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
            g_ort->ReleaseStatus(st);
            return 0;
        }
        g_qnn_ep_registered = 1;
    }

    const OrtEpDevice* const* devices = NULL;
    size_t num_devices = 0;
    OrtStatus* st = g_ort->GetEpDevices(g_env, &devices, &num_devices);
    if (st) {
        alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
        g_ort->ReleaseStatus(st);
        return 0;
    }
    const OrtEpDevice* first_qnn = NULL;
    const OrtEpDevice* npu_qnn = NULL;
    for (size_t i = 0; i < num_devices; i++) {
        const OrtEpDevice* d = devices[i];
        if (!d) continue;
        const char* ep_name = g_ort->EpDevice_EpName(d);
        if (!ep_name || strcmp(ep_name, kQnnEpRegName) != 0) continue;
        if (!first_qnn) first_qnn = d;
        const OrtHardwareDevice* hw = g_ort->EpDevice_Device(d);
        if (hw && g_ort->HardwareDevice_Type(hw) == OrtHardwareDeviceType_NPU) {
            npu_qnn = d;
            break;
        }
    }
    const OrtEpDevice* picked = npu_qnn ? npu_qnn : first_qnn;
    if (!picked) {
        alh_npu_set_msg(err_buf, err_cap, "QNN EP 插件未发现可用的 Hexagon HTP 设备");
        return 0;
    }
    if (out_dev) *out_dev = picked;
    return 1;
}

static int probe_qnn_htp(const char* native_lib_dir, char* info_buf, int info_cap) {
    char p_ort[512], p_ep[512], p_htp[512], p_sys[512];
    alh_npu_join_path(p_ort, sizeof(p_ort), native_lib_dir, "libonnxruntime.so");
    alh_npu_join_path(p_ep, sizeof(p_ep), native_lib_dir, "libonnxruntime_providers_qnn.so");
    alh_npu_join_path(p_htp, sizeof(p_htp), native_lib_dir, "libQnnHtp.so");
    alh_npu_join_path(p_sys, sizeof(p_sys), native_lib_dir, "libQnnSystem.so");
    if (!alh_npu_file_exists(p_ort) || !alh_npu_file_exists(p_ep) ||
        !alh_npu_file_exists(p_htp) || !alh_npu_file_exists(p_sys)) {
        alh_npu_set_msg(info_buf, info_cap, "缺少 QNN 2.53 / ORT 插件库");
        return 0;
    }
    if (!has_cdsp_rpc()) {
        alh_npu_set_msg(info_buf, info_cap, "缺少高通 FastRPC(libcdsprpc.so)");
        return 0;
    }
    configure_adsp_env(native_lib_dir);
    pthread_mutex_lock(&g_ort_mu);
    char err[256];
    err[0] = '\0';
    int ok = ensure_ort_loaded(native_lib_dir, err, (int)sizeof(err));
    if (ok) {
        const OrtEpDevice* dev = NULL;
        ok = ensure_qnn_ep_registered(native_lib_dir, &dev, err, (int)sizeof(err));
    }
    pthread_mutex_unlock(&g_ort_mu);
    if (!ok) {
        alh_npu_set_msg(info_buf, info_cap, err[0] ? err : "QNN EP 2.9.0 初始化失败");
        return 0;
    }
    alh_npu_set_msg(info_buf, info_cap, "可用（高通骁龙 QNN HTP V68–V85 FP16，QAIRT 2.53 / ORT 1.32）");
    return 1;
}

static int probe_nnapi_accelerator(const char* native_lib_dir, char* info_buf, int info_cap) {
    char p_ort[512];
    alh_npu_join_path(p_ort, sizeof(p_ort), native_lib_dir, "libonnxruntime.so");
    if (!alh_npu_file_exists(p_ort)) {
        alh_npu_set_msg(info_buf, info_cap, "缺少 libonnxruntime.so");
        return 0;
    }
    // 枚举设备可能注册常驻的驱动回调。即使没有加速器，返回时也不卸载
    // NNAPI，避免后台回调跳入已卸载的库。重置测速时复用同一份引用。
    pthread_mutex_lock(&g_ort_mu);
    if (!g_nnapi_dl) g_nnapi_dl = dlopen("libneuralnetworks.so", RTLD_LAZY | RTLD_LOCAL);
    void* nn = g_nnapi_dl;
    pthread_mutex_unlock(&g_ort_mu);
    if (!nn) {
        alh_npu_set_msg(info_buf, info_cap, "系统缺少 libneuralnetworks.so");
        return 0;
    }
    NnapiGetDeviceCountFn get_count = (NnapiGetDeviceCountFn)dlsym(nn, "ANeuralNetworks_getDeviceCount");
    NnapiGetDeviceFn get_dev = (NnapiGetDeviceFn)dlsym(nn, "ANeuralNetworks_getDevice");
    NnapiDeviceGetTypeFn get_type = (NnapiDeviceGetTypeFn)dlsym(nn, "ANeuralNetworksDevice_getType");
    NnapiDeviceGetNameFn get_name = (NnapiDeviceGetNameFn)dlsym(nn, "ANeuralNetworksDevice_getName");
    if (!get_count || !get_dev || !get_type || !get_name) {
        alh_npu_set_msg(info_buf, info_cap, "NNAPI 设备枚举符号不可用（Android API < 29）");
        return 0;
    }
    uint32_t count = 0;
    char found_name[128];
    found_name[0] = '\0';
    int found = 0;
    if (get_count(&count) == 0 && count > 0) {
        for (uint32_t i = 0; i < count; i++) {
            ANeuralNetworksDevice* dev = NULL;
            if (get_dev(i, &dev) != 0 || !dev) continue;
            int32_t type = 0;
            if (get_type(dev, &type) != 0) continue;
            if (type == ALH_ANEURALNETWORKS_DEVICE_ACCELERATOR) {
                const char* name = NULL;
                if (get_name(dev, &name) == 0 && name && name[0] != '\0') {
                    snprintf(found_name, sizeof(found_name), "%s", name);
                } else {
                    snprintf(found_name, sizeof(found_name), "accelerator-%u", i);
                }
                found = 1;
                break;
            }
        }
    }
    if (!found) {
        alh_npu_set_msg(info_buf, info_cap, "未发现硬件 NNAPI NPU 加速器设备");
        return 0;
    }
    pthread_mutex_lock(&g_ort_mu);
    char err[256];
    err[0] = '\0';
    int ok = ensure_ort_loaded(native_lib_dir, err, (int)sizeof(err)) && (g_nnapi_append != NULL);
    pthread_mutex_unlock(&g_ort_mu);
    if (!ok) {
        alh_npu_set_msg(info_buf, info_cap, err[0] ? err : "ORT NNAPI EP 不可用");
        return 0;
    }
    char msg[256];
    snprintf(msg, sizeof(msg), "可用（Android NNAPI 硬件加速器: %s，FP16）", found_name);
    alh_npu_set_msg(info_buf, info_cap, msg);
    return 1;
}

ALH_NPU_EXPORT int alh_npu_probe_ex(const char* native_lib_dir, int* out_kind, char* info_buf, int info_cap) {
    if (out_kind) *out_kind = ALH_NPU_NONE;
    if (!native_lib_dir || native_lib_dir[0] == '\0') {
        alh_npu_set_msg(info_buf, info_cap, "nativeLibraryDir 为空");
        return 0;
    }
    // 在加载任何厂商插件前拦截，避免 LiteRT 探测失败后继续尝试 NNAPI。
    if (alh_npu_mtk_blocked()) {
        alh_npu_set_msg(info_buf, info_cap, "旧天玑或 Android 12 及以下联发科平台已禁用 NPU");
        return 0;
    }
    char err_qnn[128] = "";
    char err_mtk[160] = "";
    char err_tensor[128] = "";
    char err_nnapi[128] = "";
    // 1. Qualcomm Snapdragon QNN HTP (ORT 1.32 + QNN EP 2.9.0 + QAIRT 2.53.0 V68-V85)
    if (probe_qnn_htp(native_lib_dir, err_qnn, (int)sizeof(err_qnn))) {
        if (out_kind) *out_kind = ALH_NPU_QNN_HTP;
        alh_npu_set_msg(info_buf, info_cap, err_qnn);
        return 1;
    }
    // 2. MediaTek Dimensity NeuroPilot (LiteRT 2.5.0)
    if (alh_litert_probe_mtk(native_lib_dir, err_mtk, (int)sizeof(err_mtk))) {
        if (out_kind) *out_kind = ALH_NPU_MEDIATEK_LITERT;
        alh_npu_set_msg(info_buf, info_cap, err_mtk);
        return 1;
    }
    // 3. Google Tensor EdgeTPU (LiteRT 2.5.0)
    if (alh_litert_probe_google_tensor(native_lib_dir, err_tensor, (int)sizeof(err_tensor))) {
        if (out_kind) *out_kind = ALH_NPU_GOOGLE_TENSOR_LITERT;
        alh_npu_set_msg(info_buf, info_cap, err_tensor);
        return 1;
    }
    // 4. Generic Android NNAPI hardware accelerator (Exynos / XRING / Unisoc etc.)
    if (probe_nnapi_accelerator(native_lib_dir, err_nnapi, (int)sizeof(err_nnapi))) {
        if (out_kind) *out_kind = ALH_NPU_NNAPI_ACCELERATOR;
        alh_npu_set_msg(info_buf, info_cap, err_nnapi);
        return 1;
    }
    char summary[320];
    snprintf(summary, sizeof(summary), "未检测到可用 NPU | QNN:%s | 天玑:%s | Tensor:%s | NNAPI:%s",
             err_qnn, err_mtk, err_tensor, err_nnapi);
    alh_npu_set_msg(info_buf, info_cap, summary);
    return 0;
}

ALH_NPU_EXPORT int alh_npu_probe(const char* native_lib_dir, char* info_buf, int info_cap) {
    int kind = ALH_NPU_NONE;
    return alh_npu_probe_ex(native_lib_dir, &kind, info_buf, info_cap);
}

static OrtStatus* configure_qnn_options(
    OrtSessionOptions** out_opts,
    const OrtEpDevice* ep_dev,
    const char* htp_path,
    int perf_mode,
    const char* ctx_write_path) {
    OrtSessionOptions* opts = NULL;
    OrtStatus* st = g_ort->CreateSessionOptions(&opts);
    if (st) return st;

    st = g_ort->SetIntraOpNumThreads(opts, 1);
    if (!st) st = g_ort->SetInterOpNumThreads(opts, 1);
    if (!st) st = g_ort->SetSessionGraphOptimizationLevel(opts, ORT_ENABLE_ALL);
    if (!st) st = g_ort->AddSessionConfigEntry(opts, "session.disable_cpu_ep_fallback", "1");

    if (!st && ctx_write_path && ctx_write_path[0] != '\0') {
        st = g_ort->AddSessionConfigEntry(opts, "ep.context_enable", "1");
        if (!st) st = g_ort->AddSessionConfigEntry(opts, "ep.context_embed_mode", "1");
        if (!st) st = g_ort->AddSessionConfigEntry(opts, "ep.context_file_path", ctx_write_path);
    }

    if (!st) {
        // perf_mode 兼容旧值 0/1，新编码: (gear << 4) | (is_video ? 1 : 0)
        int is_video = (perf_mode & 0x0F) != 0;
        int gear = (perf_mode >> 4) & 0x0F;
        if (gear < 1 || gear > 3) gear = 2;
        const char* htp_perf = (gear == 1) ? "balanced" : (gear >= 3) ? "burst" : (is_video ? "sustained_high_performance" : "burst");

        // Never pass backend_type together with backend_path.
        const char* keys[4] = {
            "backend_path",
            "enable_htp_fp16_precision",
            "htp_performance_mode",
            "htp_graph_finalization_optimization_mode"
        };
        const char* vals[4] = {
            htp_path,
            "1",
            htp_perf,
            "2"
        };
        const OrtEpDevice* selected[1] = {ep_dev};
        st = g_ort->SessionOptionsAppendExecutionProvider_V2(opts, g_env, selected, 1, keys, vals, 4);
    }

    if (st) {
        g_ort->ReleaseSessionOptions(opts);
        return st;
    }
    *out_opts = opts;
    return NULL;
}

static OrtStatus* configure_nnapi_options(OrtSessionOptions** out_opts) {
    OrtSessionOptions* opts = NULL;
    OrtStatus* st = g_ort->CreateSessionOptions(&opts);
    if (st) return st;

    st = g_ort->SetIntraOpNumThreads(opts, 1);
    if (!st) st = g_ort->SetInterOpNumThreads(opts, 1);
    if (!st) st = g_ort->SetSessionGraphOptimizationLevel(opts, ORT_ENABLE_ALL);
    if (!st) st = g_ort->AddSessionConfigEntry(opts, "session.disable_cpu_ep_fallback", "1");
    if (!st) {
        uint32_t flags = (uint32_t)(NNAPI_FLAG_USE_FP16 | NNAPI_FLAG_CPU_DISABLED);
        st = g_nnapi_append(opts, flags);
    }
    if (st) {
        g_ort->ReleaseSessionOptions(opts);
        return st;
    }
    *out_opts = opts;
    return NULL;
}

static char* dup_ort_name(const char* src) {
    if (!src) return NULL;
    size_t n = strlen(src);
    char* copy = (char*)malloc(n + 1);
    if (!copy) return NULL;
    memcpy(copy, src, n + 1);
    return copy;
}

static void* create_ort_session_locked(int kind, OrtSession* session, char* err_buf, int err_cap) {
    OrtAllocator* allocator = NULL;
    OrtMemoryInfo* mem_info = NULL;
    char* in_name = NULL;
    char* out_name = NULL;
    int out_c = 0, out_h = 0, out_w = 0;

    OrtStatus* st = g_ort->GetAllocatorWithDefaultOptions(&allocator);
    if (!st) {
        char* raw_in = NULL;
        st = g_ort->SessionGetInputName(session, 0, allocator, &raw_in);
        if (!st && raw_in) {
            in_name = dup_ort_name(raw_in);
            (void)g_ort->AllocatorFree(allocator, raw_in);
        }
    }
    if (!st) {
        char* raw_out = NULL;
        st = g_ort->SessionGetOutputName(session, 0, allocator, &raw_out);
        if (!st && raw_out) {
            out_name = dup_ort_name(raw_out);
            (void)g_ort->AllocatorFree(allocator, raw_out);
        }
    }
    if (!st) {
        OrtTypeInfo* ti = NULL;
        st = g_ort->SessionGetOutputTypeInfo(session, 0, &ti);
        if (!st && ti) {
            const OrtTensorTypeAndShapeInfo* info = NULL;
            st = g_ort->CastTypeInfoToTensorInfo(ti, &info);
            if (!st && info) {
                size_t dim_count = 0;
                ONNXTensorElementDataType elem = ONNX_TENSOR_ELEMENT_DATA_TYPE_UNDEFINED;
                st = g_ort->GetTensorElementType(info, &elem);
                if (!st) st = g_ort->GetDimensionsCount(info, &dim_count);
                if (!st && dim_count == 4 && elem == ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT) {
                    int64_t dims[4] = {0, 0, 0, 0};
                    st = g_ort->GetDimensions(info, dims, 4);
                    if (!st && dims[0] == 1 && dims[1] > 0 && dims[2] > 0 && dims[3] > 0 &&
                        dims[1] <= INT32_MAX / dims[2] / dims[3]) {
                        out_c = (int)dims[1];
                        out_h = (int)dims[2];
                        out_w = (int)dims[3];
                    }
                }
            }
            g_ort->ReleaseTypeInfo(ti);
        }
    }
    if (!st) {
        st = g_ort->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &mem_info);
    }

    if (st || !in_name || !out_name || !mem_info) {
        if (st) {
            alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
            g_ort->ReleaseStatus(st);
        } else {
            alh_npu_set_msg(err_buf, err_cap, "获取 NPU 会话输入输出信息失败");
        }
        free(in_name);
        free(out_name);
        if (mem_info) g_ort->ReleaseMemoryInfo(mem_info);
        g_ort->ReleaseSession(session);
        return NULL;
    }

    AlhOrtSession* handle = (AlhOrtSession*)calloc(1, sizeof(AlhOrtSession));
    if (!handle) {
        free(in_name);
        free(out_name);
        g_ort->ReleaseMemoryInfo(mem_info);
        g_ort->ReleaseSession(session);
        alh_npu_set_msg(err_buf, err_cap, "内存不足");
        return NULL;
    }
    handle->header.kind = kind;
    handle->session = session;
    handle->mem_info = mem_info;
    handle->input_name = in_name;
    handle->output_name = out_name;
    handle->out_c = out_c;
    handle->out_h = out_h;
    handle->out_w = out_w;
    pthread_mutex_init(&handle->lock, NULL);
    alh_npu_set_msg(err_buf, err_cap, "");
    return handle;
}

static void* create_qnn_session(
    const char* native_lib_dir,
    const char* onnx_path,
    const char* ctx_cache_path,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    configure_adsp_env(native_lib_dir);

    pthread_mutex_lock(&g_ort_mu);
    if (!ensure_ort_loaded(native_lib_dir, err_buf, err_cap)) {
        pthread_mutex_unlock(&g_ort_mu);
        return NULL;
    }
    const OrtEpDevice* ep_dev = NULL;
    if (!ensure_qnn_ep_registered(native_lib_dir, &ep_dev, err_buf, err_cap)) {
        pthread_mutex_unlock(&g_ort_mu);
        return NULL;
    }
    char htp_path[512];
    alh_npu_join_path(htp_path, sizeof(htp_path), native_lib_dir, "libQnnHtp.so");
    if (!alh_npu_file_exists(htp_path)) {
        pthread_mutex_unlock(&g_ort_mu);
        alh_npu_set_msg(err_buf, err_cap, "缺少 libQnnHtp.so");
        return NULL;
    }

    OrtSession* session = NULL;
    OrtStatus* st = NULL;

    // 1. Try loading precompiled QNN Context Binary first.
    if (ctx_cache_path && alh_npu_file_exists(ctx_cache_path)) {
        OrtSessionOptions* opts = NULL;
        st = configure_qnn_options(&opts, ep_dev, htp_path, perf_mode, NULL);
        if (!st) {
            st = g_ort->CreateSession(g_env, ctx_cache_path, opts, &session);
            g_ort->ReleaseSessionOptions(opts);
        }
        if (st) {
            g_ort->ReleaseStatus(st);
            st = NULL;
            session = NULL;
            unlink(ctx_cache_path);
        }
    }

    // 2. Otherwise compile ONNX graph and atomically cache context binary.
    if (!session) {
        if (!onnx_path || !alh_npu_file_exists(onnx_path)) {
            pthread_mutex_unlock(&g_ort_mu);
            alh_npu_set_msg(err_buf, err_cap, "临时 ONNX 模型文件不存在");
            return NULL;
        }
        char ctx_tmp[600];
        ctx_tmp[0] = '\0';
        int has_ctx = (ctx_cache_path && ctx_cache_path[0] != '\0');
        if (has_ctx) {
            int n = snprintf(ctx_tmp, sizeof(ctx_tmp), "%s.tmp", ctx_cache_path);
            has_ctx = n > 0 && (size_t)n < sizeof(ctx_tmp);
            if (has_ctx) unlink(ctx_tmp);
        }
        OrtSessionOptions* opts = NULL;
        st = configure_qnn_options(&opts, ep_dev, htp_path, perf_mode, has_ctx ? ctx_tmp : NULL);
        if (!st) {
            st = g_ort->CreateSession(g_env, onnx_path, opts, &session);
            g_ort->ReleaseSessionOptions(opts);
        }
        if (st) {
            if (has_ctx) unlink(ctx_tmp);
            alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
            g_ort->ReleaseStatus(st);
            pthread_mutex_unlock(&g_ort_mu);
            return NULL;
        }
        if (has_ctx && alh_npu_file_exists(ctx_tmp)) {
            if (rename(ctx_tmp, ctx_cache_path) != 0) {
                unlink(ctx_tmp);
            }
        }
    }

    void* handle = create_ort_session_locked(ALH_NPU_QNN_HTP, session, err_buf, err_cap);
    pthread_mutex_unlock(&g_ort_mu);
    return handle;
}

static void* create_nnapi_session(
    const char* native_lib_dir,
    const char* onnx_path,
    char* err_buf,
    int err_cap) {
    if (!onnx_path || !alh_npu_file_exists(onnx_path)) {
        alh_npu_set_msg(err_buf, err_cap, "ONNX 模型文件不存在");
        return NULL;
    }
    pthread_mutex_lock(&g_ort_mu);
    if (!ensure_ort_loaded(native_lib_dir, err_buf, err_cap)) {
        pthread_mutex_unlock(&g_ort_mu);
        return NULL;
    }
    if (!g_nnapi_append) {
        pthread_mutex_unlock(&g_ort_mu);
        alh_npu_set_msg(err_buf, err_cap, "libonnxruntime.so 缺少 NNAPI EP 导出");
        return NULL;
    }
    OrtSessionOptions* opts = NULL;
    OrtStatus* st = configure_nnapi_options(&opts);
    OrtSession* session = NULL;
    if (!st) {
        st = g_ort->CreateSession(g_env, onnx_path, opts, &session);
        g_ort->ReleaseSessionOptions(opts);
    }
    if (st) {
        alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
        g_ort->ReleaseStatus(st);
        pthread_mutex_unlock(&g_ort_mu);
        return NULL;
    }
    void* handle = create_ort_session_locked(ALH_NPU_NNAPI_ACCELERATOR, session, err_buf, err_cap);
    pthread_mutex_unlock(&g_ort_mu);
    return handle;
}

ALH_NPU_EXPORT void* alh_npu_session_create_ex(
    int backend_kind,
    const char* native_lib_dir,
    const char* model_path,
    const char* cache_path,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    if ((backend_kind == ALH_NPU_MEDIATEK_LITERT || backend_kind == ALH_NPU_NNAPI_ACCELERATOR) &&
        alh_npu_mtk_blocked()) {
        alh_npu_set_msg(err_buf, err_cap, "当前联发科平台已禁用 NPU");
        return NULL;
    }
    switch (backend_kind) {
        case ALH_NPU_QNN_HTP:
            return create_qnn_session(native_lib_dir, model_path, cache_path, perf_mode, err_buf, err_cap);
        case ALH_NPU_MEDIATEK_LITERT:
        case ALH_NPU_GOOGLE_TENSOR_LITERT:
            return alh_litert_session_create(backend_kind, native_lib_dir, model_path, cache_path, perf_mode, err_buf, err_cap);
        case ALH_NPU_NNAPI_ACCELERATOR:
            return create_nnapi_session(native_lib_dir, model_path, err_buf, err_cap);
        default:
            alh_npu_set_msg(err_buf, err_cap, "未知的 NPU 后端类型");
            return NULL;
    }
}

ALH_NPU_EXPORT void* alh_npu_session_create(
    const char* native_lib_dir,
    const char* onnx_path,
    const char* ctx_cache_path,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    return alh_npu_session_create_ex(ALH_NPU_QNN_HTP, native_lib_dir, onnx_path, ctx_cache_path, perf_mode, err_buf, err_cap);
}

ALH_NPU_EXPORT int alh_npu_session_run(
    void* raw_handle,
    const float* input_nchw,
    int in_w,
    int in_h,
    int in_c,
    float* output_nchw,
    int out_cap_floats,
    int* out_w,
    int* out_h,
    int* out_c,
    char* err_buf,
    int err_cap) {
    if (out_w) *out_w = 0;
    if (out_h) *out_h = 0;
    if (out_c) *out_c = 0;
    if (!raw_handle || !input_nchw || !output_nchw || in_w <= 0 || in_h <= 0 || in_c <= 0 ||
        in_c > INT32_MAX / in_h / in_w || out_cap_floats <= 0) {
        alh_npu_set_msg(err_buf, err_cap, "NPU 推理参数无效");
        return -1;
    }

    int kind = ((const AlhNpuHandleHeader*)raw_handle)->kind;
    if (kind == ALH_NPU_MEDIATEK_LITERT || kind == ALH_NPU_GOOGLE_TENSOR_LITERT) {
        return alh_litert_session_run(raw_handle, input_nchw, in_w, in_h, in_c,
                                      output_nchw, out_cap_floats, out_w, out_h, out_c, err_buf, err_cap);
    }

    AlhOrtSession* h = (AlhOrtSession*)raw_handle;
    pthread_mutex_lock(&h->lock);

    OrtValue* in_val = NULL;
    OrtValue* out_val = NULL;
    int64_t in_dims[4] = {1, (int64_t)in_c, (int64_t)in_h, (int64_t)in_w};
    size_t in_bytes = (size_t)in_c * (size_t)in_h * (size_t)in_w * sizeof(float);
    OrtStatus* st = g_ort->CreateTensorWithDataAsOrtValue(
        h->mem_info, (void*)input_nchw, in_bytes, in_dims, 4,
        ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &in_val);
    // The managed buffer is pinned only for this synchronous call. Never cache
    // the OrtValue wrapper or its data pointer across calls.
    OrtValue* bound = NULL;
    if (!st && h->out_c > 0 && h->out_c <= out_cap_floats / h->out_h / h->out_w &&
        input_nchw != output_nchw) {
        int64_t shape[4] = {1, h->out_c, h->out_h, h->out_w};
        size_t bytes = (size_t)h->out_c * h->out_h * h->out_w * sizeof(float);
        OrtStatus* bind_error = g_ort->CreateTensorWithDataAsOrtValue(
            h->mem_info, output_nchw, bytes, shape, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &bound);
        if (bind_error) {
            g_ort->ReleaseStatus(bind_error);
            h->out_c = 0;
        } else {
            out_val = bound;
        }
    }
    if (!st) {
        const char* in_names[1] = {h->input_name};
        const char* out_names[1] = {h->output_name};
        const OrtValue* inputs[1] = {in_val};
        st = g_ort->Run(h->session, NULL, in_names, inputs, 1, out_names, 1, &out_val);
        if (st && bound) {
            // A provider can reject caller-owned outputs. Retry once using
            // the original ORT allocator and remember this for the session.
            g_ort->ReleaseStatus(st);
            if (out_val && out_val != bound) g_ort->ReleaseValue(out_val);
            out_val = NULL;
            h->out_c = 0;
            st = g_ort->Run(h->session, NULL, in_names, inputs, 1, out_names, 1, &out_val);
        }
    }

    int rc = -1;
    if (!st && bound && out_val == bound && h->out_c > 0) {
        if (out_c) *out_c = h->out_c;
        if (out_h) *out_h = h->out_h;
        if (out_w) *out_w = h->out_w;
        rc = 0;
    } else if (!st && out_val) {
        OrtTensorTypeAndShapeInfo* info = NULL;
        st = g_ort->GetTensorTypeAndShape(out_val, &info);
        if (!st && info) {
            ONNXTensorElementDataType elem_type = ONNX_TENSOR_ELEMENT_DATA_TYPE_UNDEFINED;
            size_t dim_count = 0;
            int64_t dims[4] = {0, 0, 0, 0};
            st = g_ort->GetTensorElementType(info, &elem_type);
            if (!st) st = g_ort->GetDimensionsCount(info, &dim_count);
            if (!st && dim_count == 4 && elem_type == ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT) {
                st = g_ort->GetDimensions(info, dims, 4);
                if (!st && dims[0] == 1 && dims[1] > 0 && dims[2] > 0 && dims[3] > 0) {
                    if (dims[1] > (int64_t)out_cap_floats / dims[2] / dims[3]) {
                        alh_npu_set_msg(err_buf, err_cap, "输出缓冲区容量不足");
                        rc = -2;
                    } else {
                        float* out_ptr = NULL;
                        st = g_ort->GetTensorMutableData(out_val, (void**)&out_ptr);
                        if (!st && out_ptr) {
                            int64_t total = dims[1] * dims[2] * dims[3];
                            memcpy(output_nchw, out_ptr, (size_t)total * sizeof(float));
                            if (out_c) *out_c = (int)dims[1];
                            if (out_h) *out_h = (int)dims[2];
                            if (out_w) *out_w = (int)dims[3];
                            rc = 0;
                        }
                    }
                } else if (!st) {
                    alh_npu_set_msg(err_buf, err_cap, "NPU 输出形状非法");
                }
            } else if (!st) {
                alh_npu_set_msg(err_buf, err_cap, "NPU 输出不是 4D float32 张量");
            }
            g_ort->ReleaseTensorTypeAndShapeInfo(info);
        }
    }

    if (st) {
        alh_npu_set_msg(err_buf, err_cap, g_ort->GetErrorMessage(st));
        g_ort->ReleaseStatus(st);
        rc = -1;
    }
    if (bound && bound != out_val) g_ort->ReleaseValue(bound);
    if (out_val) g_ort->ReleaseValue(out_val);
    if (in_val) g_ort->ReleaseValue(in_val);
    pthread_mutex_unlock(&h->lock);
    return rc;
}

ALH_NPU_EXPORT int alh_npu_session_run_nhwc(
    void* raw_handle,
    const float* input_nhwc,
    int in_w,
    int in_h,
    int in_c,
    float* output_nhwc,
    int out_cap_floats,
    int* out_w,
    int* out_h,
    int* out_c,
    char* err_buf,
    int err_cap) {
    if (out_w) *out_w = 0;
    if (out_h) *out_h = 0;
    if (out_c) *out_c = 0;
    if (!raw_handle || !input_nhwc || !output_nhwc || in_w <= 0 || in_h <= 0 || in_c <= 0 || out_cap_floats <= 0) {
        alh_npu_set_msg(err_buf, err_cap, "NPU NHWC 推理参数无效");
        return -1;
    }
    int kind = ((const AlhNpuHandleHeader*)raw_handle)->kind;
    if (kind == ALH_NPU_MEDIATEK_LITERT || kind == ALH_NPU_GOOGLE_TENSOR_LITERT) {
        return alh_litert_session_run_nhwc(raw_handle, input_nhwc, in_w, in_h, in_c,
                                           output_nhwc, out_cap_floats, out_w, out_h, out_c, err_buf, err_cap);
    }
    alh_npu_set_msg(err_buf, err_cap, "当前 NPU 后端不支持 NHWC 直通");
    return -3;
}

ALH_NPU_EXPORT void alh_npu_session_destroy(void* raw_handle) {
    if (!raw_handle) return;
    int kind = ((const AlhNpuHandleHeader*)raw_handle)->kind;
    if (kind == ALH_NPU_MEDIATEK_LITERT || kind == ALH_NPU_GOOGLE_TENSOR_LITERT) {
        alh_litert_session_destroy(raw_handle);
        return;
    }
    AlhOrtSession* h = (AlhOrtSession*)raw_handle;
    pthread_mutex_lock(&h->lock);
    if (g_ort) {
        if (h->mem_info) g_ort->ReleaseMemoryInfo(h->mem_info);
        if (h->session) g_ort->ReleaseSession(h->session);
    }
    free(h->input_name);
    free(h->output_name);
    pthread_mutex_unlock(&h->lock);
    pthread_mutex_destroy(&h->lock);
    free(h);
}

#endif
