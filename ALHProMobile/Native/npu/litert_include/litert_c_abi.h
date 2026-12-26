// Copyright 2024-2026 Google LLC.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//      http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
// Self-contained minimal C ABI declarations extracted verbatim from
// LiteRT v2.5.0 public C headers (litert_common.h, litert_any.h,
// litert_environment_options.h, litert_layout.h, litert_model_types.h,
// litert_compiled_model.h, litert_tensor_buffer_types.h) for dlopen usage.

#ifndef ALH_LITERT_C_ABI_H_
#define ALH_LITERT_C_ABI_H_

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct LiteRtCompiledModelT* LiteRtCompiledModel;
typedef const struct LiteRtCompiledModelT* LiteRtCompiledModelConst;
typedef struct LiteRtEnvironmentT* LiteRtEnvironment;
typedef struct LiteRtModelT* LiteRtModel;
typedef struct LiteRtSubgraphT* LiteRtSubgraph;
typedef struct LiteRtTensorT* LiteRtTensor;
typedef struct LiteRtOptionsT* LiteRtOptions;
typedef struct LiteRtOpaqueOptionsT* LiteRtOpaqueOptions;
typedef struct LiteRtTensorBufferT* LiteRtTensorBuffer;
typedef struct LiteRtTensorBufferRequirementsT* LiteRtTensorBufferRequirements;
typedef struct LiteRtLoggerT* LiteRtLogger;
typedef struct LiteRtDelegationMetricsT* LiteRtDelegationMetrics;
typedef const struct LiteRtDelegationMetricsT* LiteRtDelegationMetricsConst;
typedef struct LiteRtAcceleratorDelegationMetricsT* LiteRtAcceleratorDelegationMetrics;
typedef const struct LiteRtAcceleratorDelegationMetricsT* LiteRtAcceleratorDelegationMetricsConst;

typedef int LiteRtStatus;
typedef int LiteRtHwAcceleratorSet;
typedef size_t LiteRtParamIndex;

enum {
  kLiteRtStatusOk = 0,
};

enum {
  kLiteRtHwAcceleratorNone = 0,
  kLiteRtHwAcceleratorCpu = 1 << 0,
  kLiteRtHwAcceleratorGpu = 1 << 1,
  kLiteRtHwAcceleratorNpu = 1 << 2,
};

typedef enum {
  kLiteRtTensorBufferLockModeRead = 0,
  kLiteRtTensorBufferLockModeWrite = 1,
  kLiteRtTensorBufferLockModeReadWrite = 2,
} LiteRtTensorBufferLockMode;

typedef enum {
  kLiteRtAnyTypeNone = 0,
  kLiteRtAnyTypeBool = 1,
  kLiteRtAnyTypeInt = 2,
  kLiteRtAnyTypeReal = 3,
  kLiteRtAnyTypeString = 8,
  kLiteRtAnyTypeVoidPtr = 9,
} LiteRtAnyType;

typedef struct {
  LiteRtAnyType type;
  union {
    bool bool_value;
    int64_t int_value;
    double real_value;
    const char* str_value;
    const void* ptr_value;
  };
} LiteRtAny;

typedef enum {
  kLiteRtEnvOptionTagCompilerPluginLibraryDir = 0,
  kLiteRtEnvOptionTagDispatchLibraryDir = 1,
  kLiteRtEnvOptionTagCompilerCacheDir = 18,
  kLiteRtEnvOptionTagAutoRegisterAccelerators = 24,
  kLiteRtEnvOptionTagMinLoggerSeverity = 25,
  kLiteRtEnvOptionTagNull = 255,
} LiteRtEnvOptionTag;

typedef struct {
  LiteRtEnvOptionTag tag;
  LiteRtAny value;
} LiteRtEnvOption;

#define LITERT_TENSOR_MAX_RANK 8

typedef struct {
  unsigned int rank : 7;
  unsigned int has_strides : 1;
  int32_t dimensions[LITERT_TENSOR_MAX_RANK];
  uint32_t strides[LITERT_TENSOR_MAX_RANK];
} LiteRtLayout;

typedef enum {
  kLiteRtElementTypeNone = 0,
  kLiteRtElementTypeFloat32 = 1,
  kLiteRtElementTypeFloat16 = 10,
} LiteRtElementType;

typedef struct {
  LiteRtElementType element_type;
  LiteRtLayout layout;
} LiteRtRankedTensorType;

#if defined(__LP64__)
_Static_assert(sizeof(LiteRtAny) == 16, "LiteRtAny ABI size mismatch");
_Static_assert(sizeof(LiteRtEnvOption) == 24, "LiteRtEnvOption ABI size mismatch");
_Static_assert(offsetof(LiteRtEnvOption, value) == 8, "LiteRtEnvOption value offset mismatch");
_Static_assert(sizeof(LiteRtLayout) == 68, "LiteRtLayout ABI size mismatch");
_Static_assert(offsetof(LiteRtLayout, dimensions) == 4, "LiteRtLayout dimensions offset mismatch");
_Static_assert(offsetof(LiteRtLayout, strides) == 36, "LiteRtLayout strides offset mismatch");
_Static_assert(sizeof(LiteRtRankedTensorType) == 72, "LiteRtRankedTensorType ABI size mismatch");
#endif

#ifdef __cplusplus
}
#endif

#endif  // ALH_LITERT_C_ABI_H_
