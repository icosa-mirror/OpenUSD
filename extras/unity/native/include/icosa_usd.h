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
typedef uint64_t IcosaUsdMesh;
typedef struct IcosaUsdMeshInfo {
    uint32_t point_count, face_count, corner_count, normal_count, uv_count;
    // 0=absent, 1=constant, 2=uniform, 3=vertex/varying, 4=faceVarying.
    uint32_t normal_interpolation, uv_interpolation, material_count;
    // 1=leftHanded, 2=doubleSided, 4=subdivision control cage, 8=visible.
    uint32_t flags;
} IcosaUsdMeshInfo;
typedef struct IcosaUsdMaterial {
    float red, green, blue, alpha, metallic, roughness;
    // 1=connected inputs not evaluated; 2=unsupported surface shader.
    uint32_t flags;
} IcosaUsdMaterial;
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
// Both directories must exist; temporary_directory must be writable for USDZ packaging.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_Initialize(const char* resource_directory, const char* temporary_directory);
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
ICOSA_USD_API IcosaUsdStatus IcosaUsd_GetStageMetrics(IcosaUsdStage stage, double* meters_per_unit, uint32_t* z_up);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_SetStageMetrics(IcosaUsdStage stage, double meters_per_unit, uint32_t z_up);
// Replace the prim's xform operation order with one default-time USD row-major matrix.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_SetTransform(IcosaUsdStage stage, const char* path, const double* matrix, uint32_t capacity);
// Immutable snapshot; independent of the stage's subsequent edits/lifetime. NaN time selects default time.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_ReadMesh(IcosaUsdStage stage, const char* path, double time,
                                            IcosaUsdMesh* mesh, IcosaUsdMeshInfo* info);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_CloseMesh(IcosaUsdMesh mesh);
// Float channels: 0=xyz positions, 1=xyz normals, 2=xy UVs. Counts/capacities are scalar elements.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_MeshCopyFloats(IcosaUsdMesh mesh, uint32_t channel,
                                                  float* buffer, uint32_t capacity, uint32_t* required);
// Int channels: 0=face counts, 1=point indices, 2=per-face material indices.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_MeshCopyInts(IcosaUsdMesh mesh, uint32_t channel,
                                                int32_t* buffer, uint32_t capacity, uint32_t* required);
// USD row-vector matrix, row-major; supply exactly 16 doubles.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_MeshGetTransform(IcosaUsdMesh mesh, double* matrix, uint32_t capacity);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_MeshGetMaterial(IcosaUsdMesh mesh, uint32_t index, IcosaUsdMaterial* material);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_WriteMesh(IcosaUsdStage stage, const char* path,
    const float* points, uint32_t point_count, const int32_t* face_counts, uint32_t face_count,
    const int32_t* indices, uint32_t corner_count, const float* normals, uint32_t normal_count,
    uint32_t normal_interpolation, const float* uvs, uint32_t uv_count, uint32_t uv_interpolation, uint32_t flags);
ICOSA_USD_API IcosaUsdStatus IcosaUsd_WriteMaterial(IcosaUsdStage stage, const char* path, const IcosaUsdMaterial* material);
// face_count=0 binds to the whole prim; otherwise creates a materialBind face subset.
ICOSA_USD_API IcosaUsdStatus IcosaUsd_BindMaterial(IcosaUsdStage stage, const char* prim_path,
    const char* material_path, const int32_t* faces, uint32_t face_count);

#ifdef __cplusplus
}
#endif
#endif
