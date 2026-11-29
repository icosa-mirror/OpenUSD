// SPDX-License-Identifier: Apache-2.0
#ifndef ICOSA_USD_H
#define ICOSA_USD_H
#include <stdint.h>

#if defined(_WIN32) && !defined(ICOSA_USD_STATIC)
# if defined(ICOSA_USD_EXPORTS)
#  define ICOSA_USD_API __declspec(dllexport)
# else
#  define ICOSA_USD_API __declspec(dllimport)
# endif
#elif defined(__GNUC__)
# define ICOSA_USD_API __attribute__((visibility("default")))
#else
# define ICOSA_USD_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef uint64_t IcosaUsdStage;
typedef int32_t IcosaUsdStatus;
enum {
    ICOSA_USD_OK = 0,
    ICOSA_USD_BUFFER_TOO_SMALL = 1,
    ICOSA_USD_INVALID_ARGUMENT = 2,
    ICOSA_USD_NOT_INITIALIZED = 3,
    ICOSA_USD_NOT_FOUND = 4,
    ICOSA_USD_OPERATION_FAILED = 5
};

// UTF-8 strings include a trailing NUL in required_capacity. No buffers cross allocators.
// Calls are synchronous and serialized internally. Do not unload/restart USD in-process.
// Stage IDs belong to this plugin instance; closing a stage invalidates its ID.
ICOSA_USD_API uint32_t IcosaUsd_GetAbiVersion(void);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_GetBuildInfo(char* buffer, uint32_t capacity, uint32_t* required_capacity);
// The last error is thread-local and valid until the next operational call on that thread.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_GetLastError(char* buffer, uint32_t capacity, uint32_t* required_capacity);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_Initialize(const char* resource_directory);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_StageCreate(IcosaUsdStage* stage);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_StageOpen(const char* path, IcosaUsdStage* stage);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_StageClose(IcosaUsdStage stage);
// Export is a flattened stage snapshot. It does not preserve the original layer structure.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_StageExport(IcosaUsdStage stage, const char* path);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_DefinePrim(IcosaUsdStage stage, const char* path, const char* type_name);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_GetPrimType(IcosaUsdStage stage, const char* path,
                                               char* buffer, uint32_t capacity, uint32_t* required_capacity);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_ListPrims(IcosaUsdStage stage, char* buffer,
                                             uint32_t capacity, uint32_t* required_capacity);

#ifdef __cplusplus
}
#endif
#endif
