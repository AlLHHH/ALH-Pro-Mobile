#include "alh_npu_internal.h"

// Public ABI (exported by alh_npu_ort.c): alh-npu-multi-ort132-qnn253-litert250-v4,
// including the alh_npu_session_run_nhwc entry point.

#if defined(__aarch64__)

#include "litert_c_abi.h"

#include <android/api-level.h>
#include <ctype.h>
#include <dirent.h>
#include <dlfcn.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/system_properties.h>
#include <unistd.h>

typedef LiteRtStatus (*LrtCreateEnvFn)(int, const LiteRtEnvOption*, LiteRtEnvironment*);
typedef void (*LrtDestroyEnvFn)(LiteRtEnvironment);
typedef LiteRtStatus (*LrtCreateModelFromFileFn)(LiteRtEnvironment, const char*, LiteRtModel*);
typedef void (*LrtDestroyModelFn)(LiteRtModel);
typedef LiteRtStatus (*LrtCreateOptionsFn)(LiteRtOptions*);
typedef void (*LrtDestroyOptionsFn)(LiteRtOptions);
typedef LiteRtStatus (*LrtSetOptionsHwFn)(LiteRtOptions, LiteRtHwAcceleratorSet);
typedef LiteRtStatus (*LrtCreateOpaqueOptsFn)(const char*, void*, void (*)(void*), LiteRtOpaqueOptions*);
typedef LiteRtStatus (*LrtAddOpaqueOptsFn)(LiteRtOptions, LiteRtOpaqueOptions);
typedef LiteRtStatus (*LrtCreateCompiledModelFn)(LiteRtEnvironment, LiteRtModel, LiteRtOptions, LiteRtCompiledModel*);
typedef void (*LrtDestroyCompiledModelFn)(LiteRtCompiledModel);
typedef LiteRtStatus (*LrtIsNonCpuFullyAccelFn)(LiteRtCompiledModel, bool*);
typedef LiteRtStatus (*LrtGetDelegationMetricsFn)(LiteRtCompiledModelConst, LiteRtDelegationMetricsConst*);
typedef LiteRtStatus (*LrtGetNumDelegationAccFn)(LiteRtDelegationMetricsConst, LiteRtParamIndex*);
typedef LiteRtStatus (*LrtGetDelegationAccFn)(LiteRtDelegationMetricsConst, LiteRtParamIndex, LiteRtAcceleratorDelegationMetricsConst*);
typedef LiteRtStatus (*LrtGetAccHwTypeFn)(LiteRtAcceleratorDelegationMetricsConst, LiteRtHwAcceleratorSet*);
typedef LiteRtStatus (*LrtGetAccNodeCountFn)(LiteRtAcceleratorDelegationMetricsConst, int*);
typedef LiteRtStatus (*LrtGetInputLayoutFn)(LiteRtCompiledModel, LiteRtParamIndex, LiteRtParamIndex, LiteRtLayout*);
typedef LiteRtStatus (*LrtGetOutputLayoutsFn)(LiteRtCompiledModel, LiteRtParamIndex, size_t, LiteRtLayout*, bool);
typedef LiteRtStatus (*LrtGetInputReqsFn)(LiteRtCompiledModel, LiteRtParamIndex, LiteRtParamIndex, LiteRtTensorBufferRequirements*);
typedef LiteRtStatus (*LrtGetOutputReqsFn)(LiteRtCompiledModel, LiteRtParamIndex, LiteRtParamIndex, LiteRtTensorBufferRequirements*);
typedef LiteRtStatus (*LrtCreateManagedBufFromReqsFn)(LiteRtEnvironment, const LiteRtRankedTensorType*, LiteRtTensorBufferRequirements, LiteRtTensorBuffer*);
typedef LiteRtStatus (*LrtLockBufFn)(LiteRtTensorBuffer, void**, LiteRtTensorBufferLockMode);
typedef LiteRtStatus (*LrtUnlockBufFn)(LiteRtTensorBuffer);
typedef void (*LrtDestroyBufFn)(LiteRtTensorBuffer);
typedef LiteRtStatus (*LrtRunCompiledModelFn)(LiteRtCompiledModel, LiteRtParamIndex, size_t, LiteRtTensorBuffer*, size_t, LiteRtTensorBuffer*);
typedef LiteRtStatus (*LrtGetNumSubgraphsFn)(LiteRtModel, LiteRtParamIndex*);
typedef LiteRtStatus (*LrtGetSubgraphFn)(LiteRtModel, LiteRtParamIndex, LiteRtSubgraph*);
typedef LiteRtStatus (*LrtGetSubgraphIoFn)(LiteRtSubgraph, LiteRtParamIndex, LiteRtTensor*);
typedef LiteRtStatus (*LrtGetRankedTensorTypeFn)(LiteRtTensor, LiteRtRankedTensorType*);
typedef LiteRtStatus (*LrtGetReqBufSizeFn)(LiteRtTensorBufferRequirements, size_t*);
typedef LiteRtStatus (*LrtCreateHostBufFn)(const LiteRtRankedTensorType*, void*, size_t, void (*)(void*), LiteRtTensorBuffer*);
typedef LiteRtStatus (*LrtCreateSinkLoggerFn)(LiteRtLogger*);
typedef void (*LrtDestroyLoggerFn)(LiteRtLogger);
typedef LiteRtStatus (*LrtGetSinkLoggerSizeFn)(LiteRtLogger, size_t*);
typedef LiteRtStatus (*LrtGetSinkLoggerMsgFn)(LiteRtLogger, size_t, const char**);
typedef LiteRtStatus (*LrtClearSinkLoggerFn)(LiteRtLogger);
typedef LiteRtStatus (*LrtSetDefaultLoggerFn)(LiteRtLogger);
typedef LiteRtLogger (*LrtGetDefaultLoggerFn)(void);
typedef LiteRtStatus (*LrtGetCompiledErrorsFn)(LiteRtCompiledModel, char**);
typedef LiteRtStatus (*LrtClearCompiledErrorsFn)(LiteRtCompiledModel);
typedef const char* (*LrtGetStatusStrFn)(LiteRtStatus);

typedef struct LiteRtApi {
    void* dl;
    LrtCreateEnvFn CreateEnvironment;
    LrtDestroyEnvFn DestroyEnvironment;
    LrtCreateModelFromFileFn CreateModelFromFile;
    LrtDestroyModelFn DestroyModel;
    LrtCreateOptionsFn CreateOptions;
    LrtDestroyOptionsFn DestroyOptions;
    LrtSetOptionsHwFn SetOptionsHardwareAccelerators;
    LrtCreateOpaqueOptsFn CreateOpaqueOptions;
    LrtAddOpaqueOptsFn AddOpaqueOptions;
    LrtCreateCompiledModelFn CreateCompiledModel;
    LrtDestroyCompiledModelFn DestroyCompiledModel;
    LrtIsNonCpuFullyAccelFn IsNonCpuFullyAccelerated;
    LrtGetDelegationMetricsFn GetDelegationMetrics;
    LrtGetNumDelegationAccFn GetNumDelegationAccelerators;
    LrtGetDelegationAccFn GetDelegationAccelerator;
    LrtGetAccHwTypeFn GetAcceleratorHardwareType;
    LrtGetAccNodeCountFn GetAcceleratorNodeCount;
    LrtGetInputLayoutFn GetInputLayout;
    LrtGetOutputLayoutsFn GetOutputLayouts;
    LrtGetInputReqsFn GetInputBufferRequirements;
    LrtGetOutputReqsFn GetOutputBufferRequirements;
    LrtCreateManagedBufFromReqsFn CreateManagedTensorBufferFromRequirements;
    LrtCreateHostBufFn CreateTensorBufferFromHostMemory;
    LrtLockBufFn LockTensorBuffer;
    LrtUnlockBufFn UnlockTensorBuffer;
    LrtDestroyBufFn DestroyTensorBuffer;
    LrtRunCompiledModelFn RunCompiledModel;
    LrtGetNumSubgraphsFn GetNumModelSubgraphs;
    LrtGetSubgraphFn GetModelSubgraph;
    LrtGetSubgraphIoFn GetSubgraphInput;
    LrtGetSubgraphIoFn GetSubgraphOutput;
    LrtGetRankedTensorTypeFn GetRankedTensorType;
    LrtGetReqBufSizeFn GetReqBufferSize;
    LrtCreateSinkLoggerFn CreateSinkLogger;
    LrtDestroyLoggerFn DestroyLogger;
    LrtGetSinkLoggerSizeFn GetSinkLoggerSize;
    LrtGetSinkLoggerMsgFn GetSinkLoggerMessage;
    LrtClearSinkLoggerFn ClearSinkLogger;
    LrtSetDefaultLoggerFn SetDefaultLogger;
    LrtGetDefaultLoggerFn GetDefaultLogger;
    LrtGetCompiledErrorsFn GetCompiledModelErrorMessages;
    LrtClearCompiledErrorsFn ClearCompiledModelErrors;
    LrtGetStatusStrFn GetStatusString;
} LiteRtApi;

static pthread_mutex_t g_lrt_mu = PTHREAD_MUTEX_INITIALIZER;
static LiteRtApi g_lrt;
static int g_lrt_ready;
// Protected by g_lrt_mu. The default logger is process-wide, not session-local.
static int g_lrt_sessions;
static LiteRtEnvironment g_lrt_env = NULL;
static int g_lrt_env_kind = 0;
static char g_lrt_cache_dir[512] = "";
static char g_lrt_plugin_dir[512] = "";

typedef struct AlhLiteRtSession {
    AlhNpuHandleHeader header;
    LiteRtModel model;
    LiteRtCompiledModel compiled;
    LiteRtRankedTensorType in_type;
    LiteRtRankedTensorType out_type;
    size_t in_req_size;
    size_t out_req_size;
    LiteRtTensorBuffer in_buf;
    LiteRtTensorBuffer out_buf;
    void* host_in_mem;
    void* host_out_mem;
    int using_host_buf;
    int has_succeeded_once;
    int in_h;
    int in_w;
    int in_c;
    int out_h;
    int out_w;
    int out_c;
    pthread_mutex_t lock;
} AlhLiteRtSession;

static const char* lrt_status_str(LiteRtStatus st) {
    if (g_lrt.GetStatusString) {
        const char* s = g_lrt.GetStatusString(st);
        if (s && s[0]) return s;
    }
    return "LiteRT error";
}

#define BIND_REQ(field, sym)                                                     \
    do {                                                                         \
        g_lrt.field = dlsym(g_lrt.dl, sym);                                      \
        if (!g_lrt.field) {                                                      \
            alh_npu_set_msg(err_buf, err_cap, "libLiteRt.so 缺少符号 " sym);     \
            return 0;                                                            \
        }                                                                        \
    } while (0)

// Caller must hold g_lrt_mu.
static int ensure_litert_loaded(const char* native_lib_dir, char* err_buf, int err_cap) {
    if (g_lrt_ready) return 1;
    char lrt_path[512];
    alh_npu_join_path(lrt_path, sizeof(lrt_path), native_lib_dir, "libLiteRt.so");
    if (!alh_npu_file_exists(lrt_path)) {
        alh_npu_set_msg(err_buf, err_cap, "安装包未包含 libLiteRt.so");
        return 0;
    }
    if (!g_lrt.dl) {
        g_lrt.dl = dlopen(lrt_path, RTLD_NOW | RTLD_LOCAL);
        if (!g_lrt.dl) {
            char msg[512];
            snprintf(msg, sizeof(msg), "dlopen libLiteRt.so 失败: %s", dlerror());
            alh_npu_set_msg(err_buf, err_cap, msg);
            return 0;
        }
    }
    BIND_REQ(CreateEnvironment, "LiteRtCreateEnvironment");
    BIND_REQ(DestroyEnvironment, "LiteRtDestroyEnvironment");
    BIND_REQ(CreateModelFromFile, "LiteRtCreateModelFromFile");
    BIND_REQ(DestroyModel, "LiteRtDestroyModel");
    BIND_REQ(CreateOptions, "LiteRtCreateOptions");
    BIND_REQ(DestroyOptions, "LiteRtDestroyOptions");
    BIND_REQ(SetOptionsHardwareAccelerators, "LiteRtSetOptionsHardwareAccelerators");
    BIND_REQ(CreateCompiledModel, "LiteRtCreateCompiledModel");
    BIND_REQ(DestroyCompiledModel, "LiteRtDestroyCompiledModel");
    BIND_REQ(IsNonCpuFullyAccelerated, "LiteRtCompiledModelIsNonCpuFullyAccelerated");
    BIND_REQ(GetInputLayout, "LiteRtGetCompiledModelInputTensorLayout");
    BIND_REQ(GetOutputLayouts, "LiteRtGetCompiledModelOutputTensorLayouts");
    BIND_REQ(GetInputBufferRequirements, "LiteRtGetCompiledModelInputBufferRequirements");
    BIND_REQ(GetOutputBufferRequirements, "LiteRtGetCompiledModelOutputBufferRequirements");
    BIND_REQ(CreateManagedTensorBufferFromRequirements, "LiteRtCreateManagedTensorBufferFromRequirements");
    BIND_REQ(LockTensorBuffer, "LiteRtLockTensorBuffer");
    BIND_REQ(UnlockTensorBuffer, "LiteRtUnlockTensorBuffer");
    BIND_REQ(DestroyTensorBuffer, "LiteRtDestroyTensorBuffer");
    BIND_REQ(RunCompiledModel, "LiteRtRunCompiledModel");
    BIND_REQ(GetNumModelSubgraphs, "LiteRtGetNumModelSubgraphs");
    BIND_REQ(GetModelSubgraph, "LiteRtGetModelSubgraph");
    BIND_REQ(GetSubgraphInput, "LiteRtGetSubgraphInput");
    BIND_REQ(GetSubgraphOutput, "LiteRtGetSubgraphOutput");
    BIND_REQ(GetRankedTensorType, "LiteRtGetRankedTensorType");

    // Optional helpers.
    g_lrt.CreateOpaqueOptions = dlsym(g_lrt.dl, "LiteRtCreateOpaqueOptions");
    g_lrt.AddOpaqueOptions = dlsym(g_lrt.dl, "LiteRtAddOpaqueOptions");
    g_lrt.GetDelegationMetrics = dlsym(g_lrt.dl, "LiteRtCompiledModelGetDelegationMetrics");
    g_lrt.GetNumDelegationAccelerators = dlsym(g_lrt.dl, "LiteRtGetNumDelegationMetricsAccelerators");
    g_lrt.GetDelegationAccelerator = dlsym(g_lrt.dl, "LiteRtGetDelegationMetricsAccelerator");
    g_lrt.GetAcceleratorHardwareType = dlsym(g_lrt.dl, "LiteRtGetAcceleratorDelegationMetricsHardwareType");
    g_lrt.GetAcceleratorNodeCount = dlsym(g_lrt.dl, "LiteRtGetAcceleratorDelegationMetricsDelegatedNodeCount");
    g_lrt.CreateTensorBufferFromHostMemory = dlsym(g_lrt.dl, "LiteRtCreateTensorBufferFromHostMemory");
    g_lrt.GetReqBufferSize = dlsym(g_lrt.dl, "LiteRtGetTensorBufferRequirementsBufferSize");
    g_lrt.CreateSinkLogger = dlsym(g_lrt.dl, "LiteRtCreateSinkLogger");
    g_lrt.DestroyLogger = dlsym(g_lrt.dl, "LiteRtDestroyLogger");
    g_lrt.GetSinkLoggerSize = dlsym(g_lrt.dl, "LiteRtGetSinkLoggerSize");
    g_lrt.GetSinkLoggerMessage = dlsym(g_lrt.dl, "LiteRtGetSinkLoggerMessage");
    g_lrt.ClearSinkLogger = dlsym(g_lrt.dl, "LiteRtClearSinkLogger");
    g_lrt.SetDefaultLogger = dlsym(g_lrt.dl, "LiteRtSetDefaultLogger");
    g_lrt.GetDefaultLogger = dlsym(g_lrt.dl, "LiteRtGetDefaultLogger");
    g_lrt.GetCompiledModelErrorMessages = dlsym(g_lrt.dl, "LiteRtCompiledModelGetErrorMessages");
    g_lrt.ClearCompiledModelErrors = dlsym(g_lrt.dl, "LiteRtCompiledModelClearErrors");
    g_lrt.GetStatusString = dlsym(g_lrt.dl, "LiteRtGetStatusString");
    g_lrt_ready = 1;
    return 1;
}

#undef BIND_REQ

static int has_any_vendor_lib(const char* const* names, size_t count, const char** found_name, char* err_out, int err_cap) {
    static const char* const kFallbackDirs[] = {
        "/system_ext/lib64",
        "/vendor/lib64",
        "/system/lib64",
    };
    if (err_out && err_cap > 0) err_out[0] = '\0';
    // 优先通过短库名 dlopen（Android 12+ <uses-native-library> 放行后的标准加载方式）。
    for (size_t i = 0; i < count; i++) {
        void* h = dlopen(names[i], RTLD_LAZY | RTLD_LOCAL);
        if (h) {
            dlclose(h);
            if (found_name) *found_name = names[i];
            return 1;
        }
        if (i == 0 && err_out && err_cap > 0) {
            const char* e = dlerror();
            if (e && e[0]) {
                snprintf(err_out, (size_t)err_cap, "%s", e);
            }
        }
    }
    // 兜底尝试绝对路径 dlopen（仅以真实 dlopen 成功为准，不靠 access() 误判）。
    for (size_t i = 0; i < count; i++) {
        for (size_t d = 0; d < sizeof(kFallbackDirs) / sizeof(kFallbackDirs[0]); d++) {
            char path[256];
            snprintf(path, sizeof(path), "%s/%s", kFallbackDirs[d], names[i]);
            void* h = dlopen(path, RTLD_LAZY | RTLD_LOCAL);
            if (h) {
                dlclose(h);
                if (found_name) *found_name = names[i];
                return 1;
            }
            if (i == 0 && d == 0 && err_out && err_cap > 0 && err_out[0] == '\0') {
                const char* e = dlerror();
                if (e && e[0]) {
                    snprintf(err_out, (size_t)err_cap, "%s", e);
                }
            }
        }
    }
    return 0;
}

static void sanitize_err_snippet(char* buf) {
    if (!buf) return;
    for (char* p = buf; *p; p++) {
        if (*p == '\n' || *p == '\r' || *p == '\t') *p = ' ';
    }
}

static void append_text_bounded(char* dst, size_t cap, const char* sep, const char* text) {
    if (!dst || cap == 0 || !text || !text[0]) return;
    size_t cur = strlen(dst);
    if (cur + 1 >= cap) return;
    size_t sep_len = (cur > 0 && sep) ? strlen(sep) : 0;
    if (cur + sep_len + 1 >= cap) return;
    if (sep_len > 0) {
        memcpy(dst + cur, sep, sep_len);
        cur += sep_len;
    }
    size_t avail = cap - cur - 1;
    size_t tlen = strlen(text);
    if (tlen > avail) tlen = avail;
    memcpy(dst + cur, text, tlen);
    dst[cur + tlen] = '\0';
}

static int msg_is_error_line(const char* s) {
    if (!s || !s[0]) return 0;
    return strstr(s, "ERROR") != NULL ||
           strstr(s, "Failed") != NULL ||
           strstr(s, "NEURON") != NULL ||
           strstr(s, "Unsupported") != NULL ||
           strstr(s, "error") != NULL;
}

static void append_litert_error_detail(LiteRtCompiledModel compiled, LiteRtLogger sink, char* dst, size_t cap) {
    if (!dst || cap == 0) return;
    if (compiled && g_lrt.GetCompiledModelErrorMessages) {
        char* em = NULL;
        if (g_lrt.GetCompiledModelErrorMessages(compiled, &em) == kLiteRtStatusOk && em) {
            if (em[0]) {
                sanitize_err_snippet(em);
                append_text_bounded(dst, cap, " | ", em);
            }
            free(em);
        }
    }
    if (sink && g_lrt.GetSinkLoggerSize && g_lrt.GetSinkLoggerMessage) {
        size_t count = 0;
        if (g_lrt.GetSinkLoggerSize(sink, &count) == kLiteRtStatusOk && count > 0) {
            int picked = 0;
            const char* msgs[2] = {NULL, NULL};
            for (size_t i = count; i > 0 && picked < 2; i--) {
                const char* m = NULL;
                if (g_lrt.GetSinkLoggerMessage(sink, i - 1, &m) == kLiteRtStatusOk && m && msg_is_error_line(m)) {
                    msgs[picked++] = m;
                }
            }
            for (int k = picked - 1; k >= 0; k--) {
                char tmp[220];
                snprintf(tmp, sizeof(tmp), "%s", msgs[k]);
                sanitize_err_snippet(tmp);
                append_text_bounded(dst, cap, " | ", tmp);
            }
        }
    }
}

// Caller must hold g_lrt_mu.
static LiteRtLogger begin_sink_logger(LiteRtLogger* out_prev) {
    if (out_prev) *out_prev = NULL;
    if (!g_lrt.CreateSinkLogger || !g_lrt.SetDefaultLogger || !g_lrt.GetDefaultLogger || !g_lrt.DestroyLogger) {
        return NULL;
    }
    LiteRtLogger sink = NULL;
    if (g_lrt.CreateSinkLogger(&sink) != kLiteRtStatusOk || !sink) return NULL;
    LiteRtLogger prev = g_lrt.GetDefaultLogger();
    if (!prev || g_lrt.SetDefaultLogger(sink) != kLiteRtStatusOk) {
        g_lrt.DestroyLogger(sink);
        return NULL;
    }
    if (out_prev) *out_prev = prev;
    return sink;
}

// Caller must hold g_lrt_mu.
static void end_sink_logger(LiteRtLogger sink, LiteRtLogger prev) {
    if (!sink) return;
    // Never destroy a logger that the runtime might still reference.
    if (!prev || g_lrt.SetDefaultLogger(prev) != kLiteRtStatusOk) return;
    if (g_lrt.DestroyLogger) {
        g_lrt.DestroyLogger(sink);
    }
}

static uint32_t query_mtk_neuropilot_magic(void) {
    typedef int (*GetMagicFn)(uint32_t*);
    void* util = dlopen("libneuron_sys_util.mtk.so", RTLD_LAZY | RTLD_LOCAL);
    if (!util) {
        util = dlopen("/system_ext/lib64/libneuron_sys_util.mtk.so", RTLD_LAZY | RTLD_LOCAL);
    }
    if (!util) return 0;
    uint32_t magic = 0;
    GetMagicFn fn = (GetMagicFn)dlsym(util, "NeuronService_getNeuroPilotMagicNumber");
    if (fn && fn(&magic) != 0) {
        magic = 0;
    }
    dlclose(util);
    return magic;
}

// 仅 arm64 有可用的 NPU 后端。旧天玑不能经 NNAPI 再次进入同一厂商驱动。
int alh_npu_mtk_blocked(void) {
    char soc[PROP_VALUE_MAX] = "";
    char hw[PROP_VALUE_MAX] = "";
    char board[PROP_VALUE_MAX] = "";
    char vendor[PROP_VALUE_MAX] = "";
    __system_property_get("ro.soc.model", soc);
    __system_property_get("ro.hardware", hw);
    __system_property_get("ro.board.platform", board);
    __system_property_get("ro.soc.manufacturer", vendor);
    char combined[PROP_VALUE_MAX * 4 + 4];
    snprintf(combined, sizeof(combined), "%s %s %s %s", soc, hw, board, vendor);
    for (char* p = combined; *p; ++p) {
        *p = (char)toupper((unsigned char)*p);
    }
    static const char* const kLegacySocs[] = {
        "MT6891", "MT6893", "MT6889", "MT6885",
        "MT6873", "MT6877", "MT6853", "MT6833",
    };
    for (size_t i = 0; i < sizeof(kLegacySocs) / sizeof(kLegacySocs[0]); ++i) {
        if (strstr(combined, kLegacySocs[i]) != NULL) return 1;
    }
    int api = android_get_device_api_level();
    return api > 0 && api < 33 &&
        (strstr(combined, "MEDIATEK") || strstr(combined, "DIMENSITY") ||
         strstr(combined, "MT6") || strstr(combined, "MT8") || strstr(combined, "MTK"));
}

int alh_litert_probe_mtk(const char* native_lib_dir, char* info_buf, int info_cap) {
    int api_level = android_get_device_api_level();
    if (api_level > 0 && api_level < 33) {
        char msg[160];
        snprintf(msg, sizeof(msg), "天玑 LiteRT-NPU 需 Android 13 及以上系统（当前 API %d）", api_level);
        alh_npu_set_msg(info_buf, info_cap, msg);
        return 0;
    }
    char p_lrt[512], p_comp[512], p_disp[512];
    alh_npu_join_path(p_lrt, sizeof(p_lrt), native_lib_dir, "libLiteRt.so");
    alh_npu_join_path(p_comp, sizeof(p_comp), native_lib_dir, "libLiteRtCompilerPlugin_MediaTek.so");
    alh_npu_join_path(p_disp, sizeof(p_disp), native_lib_dir, "libLiteRtDispatch_MediaTek.so");
    if (!alh_npu_file_exists(p_lrt) || !alh_npu_file_exists(p_comp) || !alh_npu_file_exists(p_disp)) {
        alh_npu_set_msg(info_buf, info_cap, "未随包携带天玑 LiteRT 插件库");
        return 0;
    }
    // 严格对齐 LiteRT 内部 NeuroPilot magic number 选择规则，避免探测与运行加载主版本错位。
    uint32_t magic = query_mtk_neuropilot_magic();
    static const char* const kNeuronLibsV10[] = {
        "libneuronusdk_adapter.10.mtk.so",
        "libneuronusdk_adapter.9.mtk.so",
        "libneuronusdk_adapter.8.mtk.so",
        "libneuronusdk_adapter.mtk.so",
        "libneuronusdk_adapter.so",
        "libneuron_adapter.so",
        "libneuron_adapter_mgvi.so",
    };
    static const char* const kNeuronLibsV9[] = {
        "libneuronusdk_adapter.9.mtk.so",
        "libneuronusdk_adapter.10.mtk.so",
        "libneuronusdk_adapter.8.mtk.so",
        "libneuronusdk_adapter.mtk.so",
        "libneuronusdk_adapter.so",
        "libneuron_adapter.so",
        "libneuron_adapter_mgvi.so",
    };
    const char* const* neuron_libs = (magic >= 400) ? kNeuronLibsV10 : kNeuronLibsV9;
    size_t neuron_count = (magic >= 400)
        ? (sizeof(kNeuronLibsV10) / sizeof(kNeuronLibsV10[0]))
        : (sizeof(kNeuronLibsV9) / sizeof(kNeuronLibsV9[0]));
    const char* found = NULL;
    char dl_err[192];
    dl_err[0] = '\0';
    if (!has_any_vendor_lib(neuron_libs, neuron_count, &found, dl_err, (int)sizeof(dl_err))) {
        char msg[280];
        if (dl_err[0]) {
            snprintf(msg, sizeof(msg), "无法加载天玑 NeuroPilot(%s)", dl_err);
        } else {
            snprintf(msg, sizeof(msg), "未检测到联发科 NeuroPilot 运行时库");
        }
        alh_npu_set_msg(info_buf, info_cap, msg);
        return 0;
    }
    pthread_mutex_lock(&g_lrt_mu);
    char err[256];
    err[0] = '\0';
    int ok = ensure_litert_loaded(native_lib_dir, err, (int)sizeof(err));
    pthread_mutex_unlock(&g_lrt_mu);
    if (!ok) {
        alh_npu_set_msg(info_buf, info_cap, err[0] ? err : "LiteRT 2.5.0 加载失败");
        return 0;
    }
    char msg[256];
    snprintf(msg, sizeof(msg), "可用（联发科天玑 APU / NeuroPilot: %s，LiteRT 2.5.0）", found ? found : "ok");
    alh_npu_set_msg(info_buf, info_cap, msg);
    return 1;
}

int alh_litert_probe_google_tensor(const char* native_lib_dir, char* info_buf, int info_cap) {
    char p_lrt[512], p_comp[512], p_disp[512];
    alh_npu_join_path(p_lrt, sizeof(p_lrt), native_lib_dir, "libLiteRt.so");
    alh_npu_join_path(p_comp, sizeof(p_comp), native_lib_dir, "libLiteRtCompilerPlugin_google_tensor.so");
    alh_npu_join_path(p_disp, sizeof(p_disp), native_lib_dir, "libLiteRtDispatch_GoogleTensor.so");
    if (!alh_npu_file_exists(p_lrt) || !alh_npu_file_exists(p_comp) || !alh_npu_file_exists(p_disp)) {
        alh_npu_set_msg(info_buf, info_cap, "未随包携带 Google Tensor LiteRT 插件库");
        return 0;
    }
    static const char* const kTensorLibs[] = {
        "libedgetpu_litert.so",
    };
    const char* found = NULL;
    char dl_err[192];
    dl_err[0] = '\0';
    if (!has_any_vendor_lib(kTensorLibs, 1, &found, dl_err, (int)sizeof(dl_err))) {
        char msg[280];
        if (dl_err[0]) {
            snprintf(msg, sizeof(msg), "无法加载 Google Tensor(%s)", dl_err);
        } else {
            snprintf(msg, sizeof(msg), "未检测到 Google Tensor EdgeTPU 系统库");
        }
        alh_npu_set_msg(info_buf, info_cap, msg);
        return 0;
    }
    pthread_mutex_lock(&g_lrt_mu);
    char err[256];
    err[0] = '\0';
    int ok = ensure_litert_loaded(native_lib_dir, err, (int)sizeof(err));
    pthread_mutex_unlock(&g_lrt_mu);
    if (!ok) {
        alh_npu_set_msg(info_buf, info_cap, err[0] ? err : "LiteRT 2.5.0 加载失败");
        return 0;
    }
    alh_npu_set_msg(info_buf, info_cap, "可用（Google Tensor G3–G6 EdgeTPU，LiteRT 2.5.0）");
    return 1;
}

// 清理隔离插件目录中的旧软链/残留，避免切换厂商时误载其他厂商的插件。
static void clear_dir_entries(const char* dir_path) {
    DIR* dir = opendir(dir_path);
    if (!dir) return;
    struct dirent* ent;
    while ((ent = readdir(dir)) != NULL) {
        if (strcmp(ent->d_name, ".") == 0 || strcmp(ent->d_name, "..") == 0) continue;
        char entry_path[768];
        int n = snprintf(entry_path, sizeof(entry_path), "%s/%s", dir_path, ent->d_name);
        if (n > 0 && (size_t)n < sizeof(entry_path)) {
            (void)unlink(entry_path);
        }
    }
    closedir(dir);
}

// 为单一 NPU 厂商构造隔离插件目录，仅软链该厂商的 Compiler/Dispatch 两个库，
// 防止 LiteRT 从同一 nativeLibraryDir 误载 Google Tensor Dispatch 去跑天玑编译产物。
static int prepare_vendor_plugin_dir(
    int kind,
    const char* native_lib_dir,
    const char* cache_dir,
    char* out_dir,
    size_t out_cap) {
    const char* sub = NULL;
    const char* libs[2] = {NULL, NULL};
    if (kind == ALH_NPU_MEDIATEK_LITERT) {
        sub = "litert_plugins_mtk";
        libs[0] = "libLiteRtCompilerPlugin_MediaTek.so";
        libs[1] = "libLiteRtDispatch_MediaTek.so";
    } else if (kind == ALH_NPU_GOOGLE_TENSOR_LITERT) {
        sub = "litert_plugins_tensor";
        libs[0] = "libLiteRtCompilerPlugin_google_tensor.so";
        libs[1] = "libLiteRtDispatch_GoogleTensor.so";
    } else {
        return 0;
    }
    if (!native_lib_dir || !native_lib_dir[0] || !cache_dir || !cache_dir[0] || !out_dir || out_cap == 0) {
        return 0;
    }
    (void)mkdir(cache_dir, 0755);
    int written = snprintf(out_dir, out_cap, "%s/%s", cache_dir, sub);
    if (written <= 0 || (size_t)written >= out_cap) return 0;
    (void)mkdir(out_dir, 0755);
    struct stat st;
    if (stat(out_dir, &st) != 0 || !S_ISDIR(st.st_mode)) return 0;

    clear_dir_entries(out_dir);
    for (int i = 0; i < 2; i++) {
        char src[768];
        char dst[768];
        int sn = snprintf(src, sizeof(src), "%s/%s", native_lib_dir, libs[i]);
        int dn = snprintf(dst, sizeof(dst), "%s/%s", out_dir, libs[i]);
        if (sn <= 0 || (size_t)sn >= sizeof(src) || dn <= 0 || (size_t)dn >= sizeof(dst)) {
            return 0;
        }
        if (stat(src, &st) != 0) return 0;
        if (symlink(src, dst) != 0) return 0;
        if (stat(dst, &st) != 0) return 0;
    }
    return 1;
}

// Caller must hold g_lrt_mu.
static int ensure_litert_env(int kind, const char* native_lib_dir, const char* cache_dir, char* err_buf, int err_cap) {
    if (g_lrt_env) {
        if (g_lrt_env_kind == kind) return 1;
        if (g_lrt_sessions > 0) {
            alh_npu_set_msg(err_buf, err_cap, "LiteRT 环境正在被其他厂商 NPU 会话占用");
            return 0;
        }
        g_lrt.DestroyEnvironment(g_lrt_env);
        g_lrt_env = NULL;
        g_lrt_env_kind = 0;
    }
    if (!prepare_vendor_plugin_dir(kind, native_lib_dir, cache_dir, g_lrt_plugin_dir, sizeof(g_lrt_plugin_dir))) {
        snprintf(g_lrt_plugin_dir, sizeof(g_lrt_plugin_dir), "%s", native_lib_dir ? native_lib_dir : "");
    }
    LiteRtEnvOption opts[4];
    memset(opts, 0, sizeof(opts));
    int n = 0;

    opts[n].tag = kLiteRtEnvOptionTagCompilerPluginLibraryDir;
    opts[n].value.type = kLiteRtAnyTypeString;
    opts[n].value.str_value = g_lrt_plugin_dir;
    n++;

    opts[n].tag = kLiteRtEnvOptionTagDispatchLibraryDir;
    opts[n].value.type = kLiteRtAnyTypeString;
    opts[n].value.str_value = g_lrt_plugin_dir;
    n++;

    if (cache_dir && cache_dir[0] != '\0') {
        (void)mkdir(cache_dir, 0755);
        snprintf(g_lrt_cache_dir, sizeof(g_lrt_cache_dir), "%s", cache_dir);
        opts[n].tag = kLiteRtEnvOptionTagCompilerCacheDir;
        opts[n].value.type = kLiteRtAnyTypeString;
        opts[n].value.str_value = g_lrt_cache_dir;
        n++;
    }

    opts[n].tag = kLiteRtEnvOptionTagAutoRegisterAccelerators;
    opts[n].value.type = kLiteRtAnyTypeInt;
    opts[n].value.int_value = (int64_t)(kLiteRtHwAcceleratorNpu | kLiteRtHwAcceleratorCpu);
    n++;

    LiteRtStatus st = g_lrt.CreateEnvironment(n, opts, &g_lrt_env);
    if (st != kLiteRtStatusOk || !g_lrt_env) {
        char msg[256];
        snprintf(msg, sizeof(msg), "LiteRtCreateEnvironment 失败(%d): %s", st, lrt_status_str(st));
        alh_npu_set_msg(err_buf, err_cap, msg);
        g_lrt_env = NULL;
        g_lrt_env_kind = 0;
        return 0;
    }
    g_lrt_env_kind = kind;
    return 1;
}

static void free_opaque_payload(void* p) {
    free(p);
}

static LiteRtStatus compile_with_options(
    int kind,
    LiteRtModel model,
    int perf_mode,
    int mtk_toml_level,
    LiteRtCompiledModel* out_compiled) {
    *out_compiled = NULL;
    LiteRtOptions opts = NULL;
    LiteRtStatus st = g_lrt.CreateOptions(&opts);
    if (st != kLiteRtStatusOk || !opts) return st;

    st = g_lrt.SetOptionsHardwareAccelerators(opts, kLiteRtHwAcceleratorNpu);
    if (st == kLiteRtStatusOk && kind == ALH_NPU_MEDIATEK_LITERT && mtk_toml_level > 0 &&
        g_lrt.CreateOpaqueOptions && g_lrt.AddOpaqueOptions) {
        // perf_mode 兼容旧值 0/1，新编码: (gear << 4) | (is_video ? 1 : 0)
        int is_video = (perf_mode & 0x0F) != 0;
        int gear = (perf_mode >> 4) & 0x0F;
        if (gear < 1 || gear > 3) gear = 2;

        // 不再传入高阶优化提示与 L1 cache 选项：
        // 在天玑 9500 (NeuroPilot 9.0.11) 上这两项会触发 --opt-accuracy --opt 3 重度搜索，导致编译 20~120s 超时。
        char toml_buf[128];
        int mtk_boost = (gear == 1) ? 65 : (gear >= 3) ? 100 : 90;
        if (mtk_toml_level >= 2) {
            int mtk_perf_mode = (gear == 1) ? 0 : (gear >= 3) ? 3 : (is_video ? 2 : 1);
            snprintf(
                toml_buf,
                sizeof(toml_buf),
                "performance_mode = %d\nboost_hint = %d\n",
                mtk_perf_mode,
                mtk_boost);
        } else {
            snprintf(
                toml_buf,
                sizeof(toml_buf),
                "boost_hint = %d\n",
                mtk_boost);
        }
        size_t len = strlen(toml_buf);
        char* payload = (char*)malloc(len + 1);
        if (payload) {
            memcpy(payload, toml_buf, len + 1);
            LiteRtOpaqueOptions opaque = NULL;
            if (g_lrt.CreateOpaqueOptions("mediatek", payload, free_opaque_payload, &opaque) == kLiteRtStatusOk && opaque) {
                (void)g_lrt.AddOpaqueOptions(opts, opaque);
            } else {
                free(payload);
            }
        }
    }

    if (st == kLiteRtStatusOk) {
        st = g_lrt.CreateCompiledModel(g_lrt_env, model, opts, out_compiled);
    }
    g_lrt.DestroyOptions(opts);
    return st;
}

static int verify_npu_fully_accelerated(LiteRtCompiledModel compiled, char* err_buf, int err_cap) {
    bool non_cpu = false;
    LiteRtStatus st = g_lrt.IsNonCpuFullyAccelerated(compiled, &non_cpu);
    if (st != kLiteRtStatusOk || !non_cpu) {
        alh_npu_set_msg(err_buf, err_cap, "LiteRT 模型未能完全非 CPU 加速（拒绝静默回退 LiteRT CPU）");
        return 0;
    }
    if (g_lrt.GetDelegationMetrics && g_lrt.GetNumDelegationAccelerators &&
        g_lrt.GetDelegationAccelerator && g_lrt.GetAcceleratorHardwareType &&
        g_lrt.GetAcceleratorNodeCount) {
        LiteRtDelegationMetricsConst metrics = NULL;
        if (g_lrt.GetDelegationMetrics(compiled, &metrics) == kLiteRtStatusOk && metrics) {
            LiteRtParamIndex num_acc = 0;
            if (g_lrt.GetNumDelegationAccelerators(metrics, &num_acc) == kLiteRtStatusOk && num_acc > 0) {
                int npu_nodes = 0;
                for (LiteRtParamIndex i = 0; i < num_acc; i++) {
                    LiteRtAcceleratorDelegationMetricsConst acc = NULL;
                    if (g_lrt.GetDelegationAccelerator(metrics, i, &acc) != kLiteRtStatusOk || !acc) continue;
                    LiteRtHwAcceleratorSet hw = 0;
                    int nodes = 0;
                    if (g_lrt.GetAcceleratorHardwareType(acc, &hw) == kLiteRtStatusOk &&
                        g_lrt.GetAcceleratorNodeCount(acc, &nodes) == kLiteRtStatusOk &&
                        (hw & kLiteRtHwAcceleratorNpu) != 0) {
                        npu_nodes += nodes;
                    }
                }
                if (npu_nodes <= 0) {
                    alh_npu_set_msg(err_buf, err_cap, "LiteRT 委派指标未命中 NPU 节点（拒绝回退其他后端）");
                    return 0;
                }
            }
        }
    }
    return 1;
}

void* alh_litert_session_create(
    int kind,
    const char* native_lib_dir,
    const char* tflite_path,
    const char* cache_dir,
    int perf_mode,
    char* err_buf,
    int err_cap) {
    if (!tflite_path || !alh_npu_file_exists(tflite_path)) {
        alh_npu_set_msg(err_buf, err_cap, "TFLite 模型文件不存在");
        return NULL;
    }

    pthread_mutex_lock(&g_lrt_mu);
    if (!ensure_litert_loaded(native_lib_dir, err_buf, err_cap) ||
        !ensure_litert_env(kind, native_lib_dir, cache_dir, err_buf, err_cap)) {
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    LiteRtModel model = NULL;
    LiteRtStatus st = g_lrt.CreateModelFromFile(g_lrt_env, tflite_path, &model);
    if (st != kLiteRtStatusOk || !model) {
        char msg[256];
        snprintf(msg, sizeof(msg), "LiteRtCreateModelFromFile 失败(%d): %s", st, lrt_status_str(st));
        alh_npu_set_msg(err_buf, err_cap, msg);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    LiteRtLogger prev_logger = NULL;
    LiteRtLogger sink = g_lrt_sessions == 0 ? begin_sink_logger(&prev_logger) : NULL;

    LiteRtCompiledModel compiled = NULL;
    if (kind == ALH_NPU_MEDIATEK_LITERT) {
        // 依次尝试 performance_mode+boost_hint(2) -> 仅 boost_hint(1) -> 无 TOML 兜底(0)。
        for (int level = 2; level >= 0; level--) {
            if (sink && g_lrt.ClearSinkLogger) (void)g_lrt.ClearSinkLogger(sink);
            st = compile_with_options(kind, model, perf_mode, level, &compiled);
            if (st == kLiteRtStatusOk && compiled) break;
            if (compiled && level > 0) {
                g_lrt.DestroyCompiledModel(compiled);
                compiled = NULL;
            }
        }
    } else {
        st = compile_with_options(kind, model, perf_mode, 0, &compiled);
    }
    if (st != kLiteRtStatusOk || !compiled) {
        char msg[512];
        snprintf(msg, sizeof(msg), "LiteRtCreateCompiledModel 失败(%d): %s", st, lrt_status_str(st));
        append_litert_error_detail(compiled, sink, msg, sizeof(msg));
        end_sink_logger(sink, prev_logger);
        alh_npu_set_msg(err_buf, err_cap, msg);
        if (compiled) g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }
    end_sink_logger(sink, prev_logger);

    if (!verify_npu_fully_accelerated(compiled, err_buf, err_cap)) {
        g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    LiteRtLayout in_layout, out_layout;
    memset(&in_layout, 0, sizeof(in_layout));
    memset(&out_layout, 0, sizeof(out_layout));
    if (g_lrt.GetInputLayout(compiled, 0, 0, &in_layout) != kLiteRtStatusOk ||
        g_lrt.GetOutputLayouts(compiled, 0, 1, &out_layout, false) != kLiteRtStatusOk ||
        in_layout.rank != 4 || out_layout.rank != 4 ||
        in_layout.dimensions[0] != 1 || out_layout.dimensions[0] != 1 ||
        in_layout.dimensions[1] <= 0 || in_layout.dimensions[2] <= 0 || in_layout.dimensions[3] != 3 ||
        out_layout.dimensions[1] <= 0 || out_layout.dimensions[2] <= 0 || out_layout.dimensions[3] <= 0 ||
        in_layout.dimensions[1] > INT32_MAX / 3 / in_layout.dimensions[2] ||
        out_layout.dimensions[1] > INT32_MAX / out_layout.dimensions[3] / out_layout.dimensions[2]) {
        alh_npu_set_msg(err_buf, err_cap, "LiteRT 模型输入输出不是静态 4D NHWC 张量");
        g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    // 保留编译后的硬件 layout（防止覆盖可能带有的 has_strides / strides），仅校验元素类型为 FLOAT32。
    LiteRtRankedTensorType in_type, out_type;
    memset(&in_type, 0, sizeof(in_type));
    memset(&out_type, 0, sizeof(out_type));
    in_type.element_type = kLiteRtElementTypeFloat32;
    in_type.layout = in_layout;
    out_type.element_type = kLiteRtElementTypeFloat32;
    out_type.layout = out_layout;

    LiteRtElementType model_in_elem = (LiteRtElementType)0;
    LiteRtElementType model_out_elem = (LiteRtElementType)0;
    LiteRtParamIndex num_sg = 0;
    if (g_lrt.GetNumModelSubgraphs(model, &num_sg) == kLiteRtStatusOk && num_sg > 0) {
        LiteRtSubgraph sg = NULL;
        if (g_lrt.GetModelSubgraph(model, 0, &sg) == kLiteRtStatusOk && sg) {
            LiteRtTensor t_in = NULL, t_out = NULL;
            LiteRtRankedTensorType raw_in, raw_out;
            memset(&raw_in, 0, sizeof(raw_in));
            memset(&raw_out, 0, sizeof(raw_out));
            if (g_lrt.GetSubgraphInput(sg, 0, &t_in) == kLiteRtStatusOk && t_in &&
                g_lrt.GetRankedTensorType(t_in, &raw_in) == kLiteRtStatusOk) {
                model_in_elem = raw_in.element_type;
            }
            if (g_lrt.GetSubgraphOutput(sg, 0, &t_out) == kLiteRtStatusOk && t_out &&
                g_lrt.GetRankedTensorType(t_out, &raw_out) == kLiteRtStatusOk) {
                model_out_elem = raw_out.element_type;
            }
        }
    }

    if (model_in_elem != kLiteRtElementTypeFloat32 || model_out_elem != kLiteRtElementTypeFloat32) {
        alh_npu_set_msg(err_buf, err_cap, "LiteRT 模型输入输出数据类型不是 FLOAT32");
        g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    LiteRtTensorBufferRequirements in_reqs = NULL, out_reqs = NULL;
    LiteRtTensorBuffer in_buf = NULL, out_buf = NULL;
    size_t in_req_size = 0, out_req_size = 0;
    st = g_lrt.GetInputBufferRequirements(compiled, 0, 0, &in_reqs);
    if (st == kLiteRtStatusOk && in_reqs) {
        if (g_lrt.GetReqBufferSize) (void)g_lrt.GetReqBufferSize(in_reqs, &in_req_size);
        st = g_lrt.CreateManagedTensorBufferFromRequirements(g_lrt_env, &in_type, in_reqs, &in_buf);
    }
    if (st == kLiteRtStatusOk) {
        st = g_lrt.GetOutputBufferRequirements(compiled, 0, 0, &out_reqs);
    }
    if (st == kLiteRtStatusOk && out_reqs) {
        if (g_lrt.GetReqBufferSize) (void)g_lrt.GetReqBufferSize(out_reqs, &out_req_size);
        st = g_lrt.CreateManagedTensorBufferFromRequirements(g_lrt_env, &out_type, out_reqs, &out_buf);
    }
    if (st != kLiteRtStatusOk || !in_buf || !out_buf) {
        char msg[256];
        snprintf(msg, sizeof(msg), "创建 LiteRT TensorBuffer 失败(%d): %s", st, lrt_status_str(st));
        alh_npu_set_msg(err_buf, err_cap, msg);
        if (out_buf) g_lrt.DestroyTensorBuffer(out_buf);
        if (in_buf) g_lrt.DestroyTensorBuffer(in_buf);
        g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        return NULL;
    }

    AlhLiteRtSession* handle = (AlhLiteRtSession*)calloc(1, sizeof(AlhLiteRtSession));
    if (!handle) {
        g_lrt.DestroyTensorBuffer(out_buf);
        g_lrt.DestroyTensorBuffer(in_buf);
        g_lrt.DestroyCompiledModel(compiled);
        g_lrt.DestroyModel(model);
        pthread_mutex_unlock(&g_lrt_mu);
        alh_npu_set_msg(err_buf, err_cap, "内存不足");
        return NULL;
    }
    handle->header.kind = kind;
    handle->model = model;
    handle->compiled = compiled;
    handle->in_type = in_type;
    handle->out_type = out_type;
    handle->in_req_size = in_req_size;
    handle->out_req_size = out_req_size;
    handle->in_buf = in_buf;
    handle->out_buf = out_buf;
    handle->in_h = in_layout.dimensions[1];
    handle->in_w = in_layout.dimensions[2];
    handle->in_c = in_layout.dimensions[3];
    handle->out_h = out_layout.dimensions[1];
    handle->out_w = out_layout.dimensions[2];
    handle->out_c = out_layout.dimensions[3];
    pthread_mutex_init(&handle->lock, NULL);
    ++g_lrt_sessions;

    pthread_mutex_unlock(&g_lrt_mu);
    alh_npu_set_msg(err_buf, err_cap, "");
    return handle;
}

static void write_input_nchw_to_nhwc(float* dst_nhwc, const float* src_nchw, int in_w, int in_h) {
    size_t in_plane = (size_t)in_h * (size_t)in_w;
    for (int y = 0; y < in_h; y++) {
        size_t row = (size_t)y * (size_t)in_w;
        for (int x = 0; x < in_w; x++) {
            size_t idx = row + (size_t)x;
            size_t dst = idx * 3u;
            dst_nhwc[dst] = src_nchw[idx];
            dst_nhwc[dst + 1u] = src_nchw[in_plane + idx];
            dst_nhwc[dst + 2u] = src_nchw[in_plane * 2u + idx];
        }
    }
}

static int fill_litert_input_locked(AlhLiteRtSession* h, const float* input_data, int input_is_nhwc, char* err_buf, int err_cap) {
    void* in_ptr = NULL;
    LiteRtStatus st = g_lrt.LockTensorBuffer(h->in_buf, &in_ptr, kLiteRtTensorBufferLockModeWrite);
    if (st != kLiteRtStatusOk || !in_ptr) {
        alh_npu_set_msg(err_buf, err_cap, "锁定 LiteRT 输入缓冲失败");
        return -1;
    }
    if (input_is_nhwc) {
        size_t in_bytes = (size_t)h->in_h * (size_t)h->in_w * (size_t)h->in_c * sizeof(float);
        memcpy(in_ptr, input_data, in_bytes);
    } else {
        write_input_nchw_to_nhwc((float*)in_ptr, input_data, h->in_w, h->in_h);
    }
    st = g_lrt.UnlockTensorBuffer(h->in_buf);
    if (st != kLiteRtStatusOk) {
        alh_npu_set_msg(err_buf, err_cap, "解锁 LiteRT 输入缓冲失败");
        return -1;
    }
    return 0;
}

static int run_litert_with_fallback_locked(
    AlhLiteRtSession* h,
    const float* input_data,
    int input_is_nhwc,
    char* err_buf,
    int err_cap) {
    LiteRtTensorBuffer in_arr[1] = {h->in_buf};
    LiteRtTensorBuffer out_arr[1] = {h->out_buf};
    LiteRtStatus st = g_lrt.RunCompiledModel(h->compiled, 0, 1, in_arr, 1, out_arr);
    if (st == kLiteRtStatusOk) {
        h->has_succeeded_once = 1;
        return 0;
    }

    char detail1[512];
    snprintf(detail1, sizeof(detail1), "LiteRtRunCompiledModel 失败(%d): %s", st, lrt_status_str(st));
    pthread_mutex_lock(&g_lrt_mu);
    append_litert_error_detail(h->compiled, NULL, detail1, sizeof(detail1));
    pthread_mutex_unlock(&g_lrt_mu);

    // 首次运行若托管缓冲（如 AHWB）失败，自动切换 4096 对齐 HostMemory 缓冲并重试一次。
    if (!h->has_succeeded_once && !h->using_host_buf && g_lrt.CreateTensorBufferFromHostMemory) {
        size_t in_bytes = (size_t)h->in_h * (size_t)h->in_w * (size_t)h->in_c * sizeof(float);
        size_t out_bytes = (size_t)h->out_h * (size_t)h->out_w * (size_t)h->out_c * sizeof(float);
        if (h->in_req_size > in_bytes) in_bytes = h->in_req_size;
        if (h->out_req_size > out_bytes) out_bytes = h->out_req_size;
        if (in_bytes > SIZE_MAX - 4095 || out_bytes > SIZE_MAX - 4095) {
            alh_npu_set_msg(err_buf, err_cap, "LiteRT HostMemory 缓冲尺寸溢出");
            return -1;
        }
        in_bytes = (in_bytes + 4095) & ~(size_t)4095;
        out_bytes = (out_bytes + 4095) & ~(size_t)4095;

        void* new_in_mem = NULL;
        void* new_out_mem = NULL;
        if (posix_memalign(&new_in_mem, 4096, in_bytes) == 0 && new_in_mem &&
            posix_memalign(&new_out_mem, 4096, out_bytes) == 0 && new_out_mem) {
            size_t raw_in = (size_t)h->in_h * h->in_w * h->in_c * sizeof(float);
            memset((char*)new_in_mem + raw_in, 0, in_bytes - raw_in);
            memset(new_out_mem, 0, out_bytes);
            LiteRtTensorBuffer new_in_buf = NULL;
            LiteRtTensorBuffer new_out_buf = NULL;
            LiteRtStatus bst = g_lrt.CreateTensorBufferFromHostMemory(&h->in_type, new_in_mem, in_bytes, NULL, &new_in_buf);
            if (bst == kLiteRtStatusOk && new_in_buf) {
                bst = g_lrt.CreateTensorBufferFromHostMemory(&h->out_type, new_out_mem, out_bytes, NULL, &new_out_buf);
            }
            if (bst == kLiteRtStatusOk && new_in_buf && new_out_buf) {
                if (input_is_nhwc) {
                    memcpy(new_in_mem, input_data, raw_in);
                } else {
                    write_input_nchw_to_nhwc((float*)new_in_mem, input_data, h->in_w, h->in_h);
                }
                pthread_mutex_lock(&g_lrt_mu);
                if (g_lrt.ClearCompiledModelErrors) (void)g_lrt.ClearCompiledModelErrors(h->compiled);
                LiteRtLogger prev_logger = NULL;
                LiteRtLogger sink = g_lrt_sessions == 1 ? begin_sink_logger(&prev_logger) : NULL;
                LiteRtTensorBuffer h_ins[1] = {new_in_buf};
                LiteRtTensorBuffer h_outs[1] = {new_out_buf};
                LiteRtStatus rst = g_lrt.RunCompiledModel(h->compiled, 0, 1, h_ins, 1, h_outs);
                if (rst == kLiteRtStatusOk) {
                    end_sink_logger(sink, prev_logger);
                    if (h->out_buf) g_lrt.DestroyTensorBuffer(h->out_buf);
                    if (h->in_buf) g_lrt.DestroyTensorBuffer(h->in_buf);
                    pthread_mutex_unlock(&g_lrt_mu);
                    h->in_buf = new_in_buf;
                    h->out_buf = new_out_buf;
                    h->host_in_mem = new_in_mem;
                    h->host_out_mem = new_out_mem;
                    h->using_host_buf = 1;
                    h->has_succeeded_once = 1;
                    return 0;
                }
                char detail2[384];
                snprintf(detail2, sizeof(detail2), "HostMemory重试失败(%d): %s", rst, lrt_status_str(rst));
                append_litert_error_detail(h->compiled, sink, detail2, sizeof(detail2));
                end_sink_logger(sink, prev_logger);
                pthread_mutex_unlock(&g_lrt_mu);
                append_text_bounded(detail1, sizeof(detail1), " ; ", detail2);
            }
            if (new_out_buf && g_lrt.DestroyTensorBuffer) g_lrt.DestroyTensorBuffer(new_out_buf);
            if (new_in_buf && g_lrt.DestroyTensorBuffer) g_lrt.DestroyTensorBuffer(new_in_buf);
        }
        free(new_out_mem);
        free(new_in_mem);
    }

    alh_npu_set_msg(err_buf, err_cap, detail1);
    return -1;
}

int alh_litert_session_run(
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
    AlhLiteRtSession* h = (AlhLiteRtSession*)raw_handle;
    pthread_mutex_lock(&h->lock);

    if (in_w != h->in_w || in_h != h->in_h || in_c != h->in_c) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "LiteRT 输入尺寸与静态图不匹配");
        return -1;
    }
    int64_t out_total = (int64_t)h->out_c * (int64_t)h->out_h * (int64_t)h->out_w;
    if (out_total <= 0 || out_total > (int64_t)out_cap_floats) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "输出缓冲区容量不足");
        return -2;
    }

    if (fill_litert_input_locked(h, input_nchw, 0, err_buf, err_cap) != 0 ||
        run_litert_with_fallback_locked(h, input_nchw, 0, err_buf, err_cap) != 0) {
        pthread_mutex_unlock(&h->lock);
        return -1;
    }

    void* out_ptr = NULL;
    LiteRtStatus st = g_lrt.LockTensorBuffer(h->out_buf, &out_ptr, kLiteRtTensorBufferLockModeRead);
    if (st != kLiteRtStatusOk || !out_ptr) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "锁定 LiteRT 输出缓冲失败");
        return -1;
    }
    const float* out_nhwc = (const float*)out_ptr;
    int oh = h->out_h;
    int ow = h->out_w;
    int oc = h->out_c;
    size_t out_plane = (size_t)oh * (size_t)ow;
    if (oc == 3) {
        for (int y = 0; y < oh; y++) {
            size_t row = (size_t)y * (size_t)ow;
            for (int x = 0; x < ow; x++) {
                size_t idx = row + (size_t)x;
                size_t src = idx * 3u;
                output_nchw[idx] = out_nhwc[src];
                output_nchw[out_plane + idx] = out_nhwc[src + 1u];
                output_nchw[out_plane * 2u + idx] = out_nhwc[src + 2u];
            }
        }
    } else {
        for (int y = 0; y < oh; y++) {
            size_t row = (size_t)y * (size_t)ow;
            for (int x = 0; x < ow; x++) {
                size_t idx = row + (size_t)x;
                size_t src = idx * (size_t)oc;
                for (int c = 0; c < oc; c++) {
                    output_nchw[(size_t)c * out_plane + idx] = out_nhwc[src + (size_t)c];
                }
            }
        }
    }
    if (g_lrt.UnlockTensorBuffer(h->out_buf) != kLiteRtStatusOk) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "解锁 LiteRT 输出缓冲失败");
        return -1;
    }

    if (out_w) *out_w = ow;
    if (out_h) *out_h = oh;
    if (out_c) *out_c = oc;
    pthread_mutex_unlock(&h->lock);
    return 0;
}

int alh_litert_session_run_nhwc(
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
    AlhLiteRtSession* h = (AlhLiteRtSession*)raw_handle;
    pthread_mutex_lock(&h->lock);

    if (in_w != h->in_w || in_h != h->in_h || in_c != h->in_c) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "LiteRT 输入尺寸与静态图不匹配");
        return -1;
    }
    int64_t out_total = (int64_t)h->out_c * (int64_t)h->out_h * (int64_t)h->out_w;
    if (out_total <= 0 || out_total > (int64_t)out_cap_floats) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "输出缓冲区容量不足");
        return -2;
    }

    if (fill_litert_input_locked(h, input_nhwc, 1, err_buf, err_cap) != 0 ||
        run_litert_with_fallback_locked(h, input_nhwc, 1, err_buf, err_cap) != 0) {
        pthread_mutex_unlock(&h->lock);
        return -1;
    }

    void* out_ptr = NULL;
    LiteRtStatus st = g_lrt.LockTensorBuffer(h->out_buf, &out_ptr, kLiteRtTensorBufferLockModeRead);
    if (st != kLiteRtStatusOk || !out_ptr) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "锁定 LiteRT 输出缓冲失败");
        return -1;
    }
    memcpy(output_nhwc, out_ptr, (size_t)out_total * sizeof(float));
    if (g_lrt.UnlockTensorBuffer(h->out_buf) != kLiteRtStatusOk) {
        pthread_mutex_unlock(&h->lock);
        alh_npu_set_msg(err_buf, err_cap, "解锁 LiteRT 输出缓冲失败");
        return -1;
    }

    if (out_w) *out_w = h->out_w;
    if (out_h) *out_h = h->out_h;
    if (out_c) *out_c = h->out_c;
    pthread_mutex_unlock(&h->lock);
    return 0;
}

void alh_litert_session_destroy(void* raw_handle) {
    if (!raw_handle) return;
    AlhLiteRtSession* h = (AlhLiteRtSession*)raw_handle;
    pthread_mutex_lock(&h->lock);
    pthread_mutex_lock(&g_lrt_mu);
    if (h->out_buf && g_lrt.DestroyTensorBuffer) g_lrt.DestroyTensorBuffer(h->out_buf);
    if (h->in_buf && g_lrt.DestroyTensorBuffer) g_lrt.DestroyTensorBuffer(h->in_buf);
    if (h->compiled && g_lrt.DestroyCompiledModel) g_lrt.DestroyCompiledModel(h->compiled);
    if (h->model && g_lrt.DestroyModel) g_lrt.DestroyModel(h->model);
    --g_lrt_sessions;
    pthread_mutex_unlock(&g_lrt_mu);
    free(h->host_out_mem);
    free(h->host_in_mem);
    pthread_mutex_unlock(&h->lock);
    pthread_mutex_destroy(&h->lock);
    free(h);
}

#endif  // __aarch64__
