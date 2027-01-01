#ifndef ALH_NPU_INTERNAL_H_
#define ALH_NPU_INTERNAL_H_

#include <stddef.h>

#define ALH_NPU_EXPORT __attribute__((visibility("default")))

enum AlhNpuKind {
    ALH_NPU_NONE = 0,
    ALH_NPU_QNN_HTP = 1,
    ALH_NPU_MEDIATEK_LITERT = 2,
    ALH_NPU_GOOGLE_TENSOR_LITERT = 3,
    ALH_NPU_NNAPI_ACCELERATOR = 4,
};

typedef struct AlhNpuHandleHeader {
    int kind;
} AlhNpuHandleHeader;

void alh_npu_set_msg(char* buf, int cap, const char* msg);
int alh_npu_file_exists(const char* path);
void alh_npu_join_path(char* out, size_t cap, const char* dir, const char* file);

#if defined(__aarch64__)
int alh_npu_mtk_blocked(void);
int alh_litert_probe_mtk(const char* native_lib_dir, char* info_buf, int info_cap);
int alh_litert_probe_google_tensor(const char* native_lib_dir, char* info_buf, int info_cap);
void* alh_litert_session_create(
    int kind,
    const char* native_lib_dir,
    const char* tflite_path,
    const char* cache_dir,
    int perf_mode,
    char* err_buf,
    int err_cap);
int alh_litert_session_run(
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
    int err_cap);
int alh_litert_session_run_nhwc(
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
    int err_cap);
void alh_litert_session_destroy(void* handle);
#endif

#endif  // ALH_NPU_INTERNAL_H_
