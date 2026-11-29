// SPDX-License-Identifier: Apache-2.0
#include "icosa_usd.h"
#include "pxr/pxr.h"
#include "pxr/base/plug/registry.h"
#include "pxr/base/arch/fileSystem.h"
#include "pxr/base/tf/errorMark.h"
#include "pxr/usd/ar/resolverContextBinder.h"
#include "pxr/usd/usd/stage.h"
#include "pxr/usd/usd/primRange.h"
#include "pxr/usd/usdGeom/xform.h"
#include "pxr/usd/usdGeom/xformCache.h"
#include "pxr/usd/usdGeom/mesh.h"
#include "pxr/usd/usdGeom/metrics.h"
#include "pxr/usd/usdGeom/primvarsAPI.h"
#include "pxr/usd/usdGeom/subset.h"
#include "pxr/usd/usdShade/materialBindingAPI.h"
#include "pxr/usd/usdShade/shader.h"
#include "pxr/usd/usdUtils/usdzPackage.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <filesystem>
#include <limits>
#include <mutex>
#include <stdexcept>
#include <string>
#include <unordered_map>
#include <vector>

PXR_NAMESPACE_USING_DIRECTIVE
namespace {
thread_local std::string lastError;
std::mutex apiMutex;
std::string resourceRoot;
std::string temporaryRoot;
std::unordered_map<IcosaUsdStage, UsdStageRefPtr> stages;
IcosaUsdStage nextStage = 1;
struct MeshSnapshot {
    IcosaUsdMeshInfo info{};
    std::vector<float> points, normals, uvs;
    std::vector<int32_t> faceCounts, indices, materials;
    std::vector<IcosaUsdMaterial> materialValues;
    GfMatrix4d transform{1.0};
};
std::unordered_map<IcosaUsdMesh, MeshSnapshot> meshes;

struct ApiError : std::runtime_error {
    IcosaUsdStatus status;
    ApiError(IcosaUsdStatus code, const char* message) : std::runtime_error(message), status(code) {}
};

struct PackageScratch {
    std::filesystem::path directory, layer;
    PackageScratch() {
        std::string path = ArchMakeTmpSubdir(temporaryRoot, "IcosaUsdUsdz");
        if (path.empty()) throw ApiError(ICOSA_USD_OPERATION_FAILED, "Could not create a USDZ temporary directory");
        directory = std::filesystem::u8path(path);
        layer = directory / "scene.usdc";
    }
    ~PackageScratch() {
        std::error_code ignored;
        std::filesystem::remove(layer, ignored);
        std::filesystem::remove(directory, ignored);
    }
};

IcosaUsdStatus copyText(const std::string& value, char* output, uint32_t capacity, uint32_t* required) {
    if (!required || (capacity && !output)) {
        return ICOSA_USD_INVALID_ARGUMENT;
    }
    if (value.size() >= std::numeric_limits<uint32_t>::max()) {
        return ICOSA_USD_OPERATION_FAILED;
    }
    *required = static_cast<uint32_t>(value.size() + 1);
    if (capacity < *required) {
        return ICOSA_USD_BUFFER_TOO_SMALL;
    }
    std::memcpy(output, value.c_str(), *required);
    return ICOSA_USD_OK;
}

template<class Operation> IcosaUsdStatus guarded(Operation operation) noexcept {
    try {
        std::lock_guard<std::mutex> lock(apiMutex);
        lastError.clear();
        TfErrorMark errors;
        IcosaUsdStatus status;
        try {
            status = operation();
        } catch (const ApiError& error) {
            lastError = error.what();
            status = error.status;
        } catch (const std::exception& error) {
            lastError = error.what();
            status = ICOSA_USD_OPERATION_FAILED;
        } catch (...) {
            lastError = "Unknown native exception";
            status = ICOSA_USD_OPERATION_FAILED;
        }
        if (!errors.IsClean()) {
            for (const auto& error : errors) {
                if (!lastError.empty()) lastError += "\n";
                lastError += error.GetCommentary();
            }
            errors.Clear();
            return ICOSA_USD_OPERATION_FAILED;
        }
        return status;
    } catch (const ApiError& error) {
        lastError = error.what();
        return error.status;
    } catch (const std::exception& error) {
        lastError = error.what();
        return ICOSA_USD_OPERATION_FAILED;
    } catch (...) {
        lastError = "Unknown native exception";
        return ICOSA_USD_OPERATION_FAILED;
    }
}

void require(bool condition, const char* message) {
    if (!condition) throw ApiError(ICOSA_USD_INVALID_ARGUMENT, message);
}

void initialized() {
    if (resourceRoot.empty()) throw ApiError(ICOSA_USD_NOT_INITIALIZED, "Initialize USD resources first");
}

UsdStageRefPtr stageFor(IcosaUsdStage handle) {
    initialized();
    auto found = stages.find(handle);
    if (found == stages.end()) throw ApiError(ICOSA_USD_NOT_FOUND, "Unknown or disposed stage handle");
    return found->second;
}

IcosaUsdStatus registerStage(const UsdStageRefPtr& stage, IcosaUsdStage* handle) {
    if (!stage) throw ApiError(ICOSA_USD_OPERATION_FAILED, "USD could not create or open the stage");
    if (nextStage == 0) throw ApiError(ICOSA_USD_OPERATION_FAILED, "Stage handle space exhausted");
    auto id = nextStage++;
    stages.emplace(id, stage);
    *handle = id;
    return ICOSA_USD_OK;
}

SdfPath primPath(const char* path) {
    require(path && *path, "A UTF-8 absolute prim path is required");
    SdfPath result(path);
    require(result.IsAbsolutePath() && result.IsPrimPath(), "Expected an absolute prim path");
    return result;
}

MeshSnapshot& meshFor(IcosaUsdMesh handle) {
    auto found = meshes.find(handle);
    if (found == meshes.end()) throw ApiError(ICOSA_USD_NOT_FOUND, "Unknown or disposed mesh snapshot");
    return found->second;
}

uint32_t interpolation(const TfToken& token) {
    if (token == UsdGeomTokens->constant) return 1;
    if (token == UsdGeomTokens->uniform) return 2;
    if (token == UsdGeomTokens->vertex || token == UsdGeomTokens->varying) return 3;
    if (token == UsdGeomTokens->faceVarying) return 4;
    throw ApiError(ICOSA_USD_INVALID_ARGUMENT, "Unsupported mesh attribute interpolation");
}

TfToken interpolationToken(uint32_t value) {
    switch (value) {
        case 1: return UsdGeomTokens->constant;
        case 2: return UsdGeomTokens->uniform;
        case 3: return UsdGeomTokens->vertex;
        case 4: return UsdGeomTokens->faceVarying;
        default: throw ApiError(ICOSA_USD_INVALID_ARGUMENT, "Invalid mesh attribute interpolation");
    }
}

void validateAttribute(uint32_t count, uint32_t mode, size_t points, size_t faces, size_t corners) {
    if (count == 0) { require(mode == 0, "Absent attributes must use interpolation 0"); return; }
    size_t expected = mode == 1 ? 1 : mode == 2 ? faces : mode == 3 ? points : mode == 4 ? corners : 0;
    require(expected > 0 && count == expected, "Mesh attribute count does not match its interpolation");
}

template<class T> IcosaUsdStatus copyArray(const std::vector<T>& values, T* buffer,
                                          uint32_t capacity, uint32_t* required) {
    require(required && (capacity == 0 || buffer), "Array output/count pointers are required");
    require(values.size() <= std::numeric_limits<uint32_t>::max(), "Array exceeds ABI count range");
    *required = static_cast<uint32_t>(values.size());
    if (capacity < *required) return ICOSA_USD_BUFFER_TOO_SMALL;
    if (!values.empty()) std::copy(values.begin(), values.end(), buffer);
    return ICOSA_USD_OK;
}

IcosaUsdMaterial readMaterial(const UsdShadeMaterial& material, const UsdTimeCode& time) {
    IcosaUsdMaterial result{0.5f, 0.5f, 0.5f, 1.0f, 0.0f, 0.5f, 0};
    if (!material) return result;
    auto shader = material.ComputeSurfaceSource(TfTokenVector{});
    if (!shader) { result.flags = 2; return result; }
    TfToken id;
    shader.GetIdAttr().Get(&id);
    if (id != TfToken("UsdPreviewSurface")) { result.flags = 2; return result; }
    GfVec3f color(result.red, result.green, result.blue);
    auto diffuse = shader.GetInput(TfToken("diffuseColor"));
    if (diffuse) { diffuse.Get(&color, time); if (diffuse.HasConnectedSource()) result.flags |= 1; }
    result.red = color[0]; result.green = color[1]; result.blue = color[2];
    for (auto item : {std::pair<const char*, float*>("opacity", &result.alpha),
                      {"metallic", &result.metallic}, {"roughness", &result.roughness}}) {
        auto input = shader.GetInput(TfToken(item.first));
        if (input) { input.Get(item.second, time); if (input.HasConnectedSource()) result.flags |= 1; }
    }
    return result;
}
}

uint32_t IcosaUsd_GetAbiVersion(void) { return 2; }

IcosaUsdStatus IcosaUsd_GetLastError(char* buffer, uint32_t capacity, uint32_t* required) {
    return copyText(lastError, buffer, capacity, required);
}

IcosaUsdStatus IcosaUsd_GetBuildInfo(char* buffer, uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        return copyText("IcosaUsd 0.1.0-preview.2; ABI 2; OpenUSD "
                        ICOSA_USD_VERSION "; source " ICOSA_USD_SOURCE_REVISION, buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_Initialize(const char* directory, const char* temporaryDirectory) {
    return guarded([&] {
        require(directory && *directory, "A USD resource directory is required");
        require(temporaryDirectory && *temporaryDirectory, "A writable temporary directory is required");
        auto path = std::filesystem::weakly_canonical(std::filesystem::u8path(directory));
        require(std::filesystem::is_regular_file(path / "plugInfo.json"), "Resource root has no plugInfo.json");
        require(std::filesystem::is_regular_file(path / "usdGeom/resources/generatedSchema.usda"),
                "Resource root has no usdGeom schema");
        auto normalized = path.u8string();
        auto temporary = std::filesystem::weakly_canonical(std::filesystem::u8path(temporaryDirectory));
        require(std::filesystem::is_directory(temporary), "Temporary directory does not exist");
        require(resourceRoot.empty() || resourceRoot == normalized,
                "USD resources are process-wide; a different resource root cannot replace the initialized one");
        if (resourceRoot.empty()) {
            PlugRegistry::GetInstance().RegisterPlugins(normalized + "/");
            auto probe = UsdStage::CreateInMemory();
            auto xform = UsdGeomXform::Define(probe, SdfPath("/IcosaUsdSchemaProbe"));
            if (!xform || !xform.GetPrim().HasAttribute(TfToken("visibility"))) {
                throw ApiError(ICOSA_USD_OPERATION_FAILED, "USD schema registration or resource loading failed");
            }
            resourceRoot = normalized;
            temporaryRoot = temporary.u8string();
        } else {
            require(temporaryRoot == temporary.u8string(), "The initialized temporary directory cannot change in-process");
        }
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_StageCreate(IcosaUsdStage* handle) {
    return guarded([&] {
        require(handle, "A stage output pointer is required");
        *handle = 0;
        initialized();
        return registerStage(UsdStage::CreateInMemory(), handle);
    });
}

IcosaUsdStatus IcosaUsd_StageOpen(const char* path, IcosaUsdStage* handle) {
    return guarded([&] {
        require(handle && path && *path, "A file path and stage output pointer are required");
        *handle = 0;
        initialized();
        return registerStage(UsdStage::Open(path), handle);
    });
}

IcosaUsdStatus IcosaUsd_StageClose(IcosaUsdStage handle) {
    return guarded([&] {
        stageFor(handle);
        stages.erase(handle);
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_StageExport(IcosaUsdStage handle, const char* path) {
    return guarded([&] {
        require(path && *path, "An export path is required");
        auto stage = stageFor(handle);
        if (std::filesystem::u8path(path).extension() == ".usdz") {
            ArResolverContextBinder resolverContext(stage->GetPathResolverContext());
            // The packager accepts anonymous dependencies, but its root must resolve to a real file.
            PackageScratch scratch;
            std::string layerPath = scratch.layer.u8string();
            if (!stage->Export(layerPath, false) || !UsdUtilsCreateNewUsdzPackage(SdfAssetPath(layerPath), path, "scene.usdc"))
                throw ApiError(ICOSA_USD_OPERATION_FAILED, "USDZ package export failed");
            return ICOSA_USD_OK;
        }
        if (!stage->Export(path)) throw ApiError(ICOSA_USD_OPERATION_FAILED, "USD stage export failed");
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_DefinePrim(IcosaUsdStage handle, const char* path, const char* type) {
    return guarded([&] {
        require(type, "A type name is required (empty for an untyped prim)");
        if (!stageFor(handle)->DefinePrim(primPath(path), TfToken(type))) {
            throw ApiError(ICOSA_USD_OPERATION_FAILED, "Could not define the prim");
        }
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_GetPrimType(IcosaUsdStage handle, const char* path, char* buffer,
                                   uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        auto prim = stageFor(handle)->GetPrimAtPath(primPath(path));
        if (!prim) throw ApiError(ICOSA_USD_NOT_FOUND, "Prim not found");
        return copyText(prim.GetTypeName().GetString(), buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_ListPrims(IcosaUsdStage handle, char* buffer, uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        std::string result;
        for (const auto& prim : stageFor(handle)->Traverse()) {
            result += prim.GetPath().GetString();
            result += '\n';
        }
        return copyText(result, buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_GetStageMetrics(IcosaUsdStage handle, double* units, uint32_t* zUp) {
    return guarded([&] {
        require(units && zUp, "Stage metric output pointers are required");
        auto stage = stageFor(handle);
        *units = UsdGeomGetStageMetersPerUnit(stage);
        *zUp = UsdGeomGetStageUpAxis(stage) == UsdGeomTokens->z ? 1 : 0;
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_SetStageMetrics(IcosaUsdStage handle, double units, uint32_t zUp) {
    return guarded([&] {
        require(std::isfinite(units) && units > 0 && zUp <= 1, "Expected positive finite units and Y/Z up-axis");
        auto stage = stageFor(handle);
        if (!UsdGeomSetStageMetersPerUnit(stage, units) || !UsdGeomSetStageUpAxis(stage, zUp ? UsdGeomTokens->z : UsdGeomTokens->y))
            throw ApiError(ICOSA_USD_OPERATION_FAILED, "Could not set stage metrics");
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_SetTransform(IcosaUsdStage handle, const char* path, const double* values, uint32_t capacity) {
    return guarded([&] {
        require(values && capacity == 16, "A 16-element transform matrix is required");
        auto xform = UsdGeomXformable(stageFor(handle)->GetPrimAtPath(primPath(path)));
        require(static_cast<bool>(xform), "Prim is not transformable");
        GfMatrix4d matrix(1.0);
        for (size_t row = 0; row < 4; ++row) for (size_t col = 0; col < 4; ++col) {
            require(std::isfinite(values[row * 4 + col]), "Transform elements must be finite");
            matrix[row][col] = values[row * 4 + col];
        }
        if (!xform.MakeMatrixXform().Set(matrix)) throw ApiError(ICOSA_USD_OPERATION_FAILED, "Could not author transform");
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_ReadMesh(IcosaUsdStage handle, const char* path, double timeValue,
                                IcosaUsdMesh* output, IcosaUsdMeshInfo* info) {
    return guarded([&] {
        require(output && info, "Mesh snapshot output pointers are required");
        *output = 0; *info = {};
        require(std::isnan(timeValue) || std::isfinite(timeValue), "Time must be finite or NaN for default time");
        UsdTimeCode time = std::isnan(timeValue) ? UsdTimeCode::Default() : UsdTimeCode(timeValue);
        auto stage = stageFor(handle);
        UsdGeomMesh mesh(stage->GetPrimAtPath(primPath(path)));
        if (!mesh) throw ApiError(ICOSA_USD_NOT_FOUND, "Prim is not a mesh");
        VtVec3fArray points, normals;
        VtVec2fArray uvs;
        VtIntArray counts, indices, holes;
        mesh.GetPointsAttr().Get(&points, time);
        mesh.GetFaceVertexCountsAttr().Get(&counts, time);
        mesh.GetFaceVertexIndicesAttr().Get(&indices, time);
        mesh.GetHoleIndicesAttr().Get(&holes, time);
        require(holes.empty(), "Mesh holes are not supported by this conversion API yet");
        std::string reason;
        if (!UsdGeomMesh::ValidateTopology(indices, counts, points.size(), &reason))
            throw ApiError(ICOSA_USD_INVALID_ARGUMENT, reason.c_str());
        require(points.size() <= std::numeric_limits<uint32_t>::max() / 3 &&
                indices.size() <= std::numeric_limits<uint32_t>::max() / 3 &&
                counts.size() <= std::numeric_limits<uint32_t>::max(), "Mesh exceeds ABI array limits");
        MeshSnapshot snapshot;
        auto& data = snapshot.info;
        data.point_count = static_cast<uint32_t>(points.size());
        data.face_count = static_cast<uint32_t>(counts.size());
        data.corner_count = static_cast<uint32_t>(indices.size());
        mesh.GetNormalsAttr().Get(&normals, time);
        auto st = UsdGeomPrimvarsAPI(mesh).GetPrimvar(TfToken("st"));
        if (st) st.ComputeFlattened(&uvs, time);
        require(normals.size() <= std::numeric_limits<uint32_t>::max() / 3 &&
                uvs.size() <= std::numeric_limits<uint32_t>::max() / 2, "Mesh attributes exceed ABI array limits");
        data.normal_count = static_cast<uint32_t>(normals.size());
        data.uv_count = static_cast<uint32_t>(uvs.size());
        data.normal_interpolation = normals.empty() ? 0 : interpolation(mesh.GetNormalsInterpolation());
        data.uv_interpolation = uvs.empty() ? 0 : interpolation(st.GetInterpolation());
        validateAttribute(data.normal_count, data.normal_interpolation, points.size(), counts.size(), indices.size());
        validateAttribute(data.uv_count, data.uv_interpolation, points.size(), counts.size(), indices.size());
        snapshot.points.reserve(points.size() * 3);
        snapshot.normals.reserve(normals.size() * 3);
        snapshot.uvs.reserve(uvs.size() * 2);
        for (const auto& value : points) for (size_t i = 0; i < 3; ++i) snapshot.points.push_back(value[i]);
        for (const auto& value : normals) for (size_t i = 0; i < 3; ++i) snapshot.normals.push_back(value[i]);
        for (const auto& value : uvs) for (size_t i = 0; i < 2; ++i) snapshot.uvs.push_back(value[i]);
        snapshot.faceCounts.assign(counts.begin(), counts.end());
        snapshot.indices.assign(indices.begin(), indices.end());
        snapshot.materials.resize(counts.size(), 0);
        snapshot.transform = UsdGeomXformCache(time).GetLocalToWorldTransform(mesh.GetPrim());
        TfToken orientation, subdivision;
        bool doubleSided = false;
        mesh.GetOrientationAttr().Get(&orientation, time);
        mesh.GetSubdivisionSchemeAttr().Get(&subdivision, time);
        mesh.GetDoubleSidedAttr().Get(&doubleSided, time);
        data.flags = (orientation == UsdGeomTokens->leftHanded ? 1u : 0u) | (doubleSided ? 2u : 0u) |
                     (subdivision != UsdGeomTokens->none ? 4u : 0u) |
                     (mesh.ComputeVisibility(time) != UsdGeomTokens->invisible ? 8u : 0u);
        UsdShadeMaterialBindingAPI bindings(mesh.GetPrim());
        auto primary = bindings.ComputeBoundMaterial();
        std::vector<SdfPath> materialPaths{primary ? primary.GetPath() : SdfPath{}};
        snapshot.materialValues.push_back(readMaterial(primary, time));
        for (const auto& subset : bindings.GetMaterialBindSubsets()) {
            auto material = UsdShadeMaterialBindingAPI(subset.GetPrim()).ComputeBoundMaterial();
            if (!material) continue;
            auto found = std::find(materialPaths.begin(), materialPaths.end(), material.GetPath());
            int32_t slot = static_cast<int32_t>(found - materialPaths.begin());
            if (found == materialPaths.end()) {
                materialPaths.push_back(material.GetPath());
                snapshot.materialValues.push_back(readMaterial(material, time));
            }
            VtIntArray faces;
            subset.GetIndicesAttr().Get(&faces, time);
            for (int32_t face : faces) {
                require(face >= 0 && static_cast<size_t>(face) < counts.size(), "Material subset has an invalid face index");
                snapshot.materials[face] = slot;
            }
        }
        data.material_count = static_cast<uint32_t>(snapshot.materialValues.size());
        require(nextStage != 0, "Handle space exhausted");
        IcosaUsdMesh id = nextStage++;
        *info = data;
        meshes.emplace(id, std::move(snapshot));
        *output = id;
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_CloseMesh(IcosaUsdMesh handle) {
    return guarded([&] { meshFor(handle); meshes.erase(handle); return ICOSA_USD_OK; });
}

IcosaUsdStatus IcosaUsd_MeshCopyFloats(IcosaUsdMesh handle, uint32_t channel, float* buffer, uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        auto& mesh = meshFor(handle);
        require(channel <= 2, "Unknown float mesh channel");
        return copyArray(channel == 0 ? mesh.points : channel == 1 ? mesh.normals : mesh.uvs, buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_MeshCopyInts(IcosaUsdMesh handle, uint32_t channel, int32_t* buffer, uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        auto& mesh = meshFor(handle);
        require(channel <= 2, "Unknown integer mesh channel");
        return copyArray(channel == 0 ? mesh.faceCounts : channel == 1 ? mesh.indices : mesh.materials, buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_MeshGetTransform(IcosaUsdMesh handle, double* matrix, uint32_t capacity) {
    return guarded([&] {
        require(matrix && capacity == 16, "A 16-element matrix buffer is required");
        auto& mesh = meshFor(handle);
        for (size_t row = 0; row < 4; ++row) for (size_t col = 0; col < 4; ++col) matrix[row * 4 + col] = mesh.transform[row][col];
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_MeshGetMaterial(IcosaUsdMesh handle, uint32_t index, IcosaUsdMaterial* material) {
    return guarded([&] {
        require(material, "A material output pointer is required");
        auto& mesh = meshFor(handle);
        require(index < mesh.materialValues.size(), "Material slot is out of range");
        *material = mesh.materialValues[index];
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_WriteMesh(IcosaUsdStage handle, const char* path,
    const float* points, uint32_t pointCount, const int32_t* counts, uint32_t faceCount,
    const int32_t* indices, uint32_t cornerCount, const float* normals, uint32_t normalCount,
    uint32_t normalMode, const float* uvs, uint32_t uvCount, uint32_t uvMode, uint32_t flags) {
    return guarded([&] {
        require(points && counts && indices && pointCount && faceCount && cornerCount, "A nonempty polygon mesh is required");
        require((flags & ~3u) == 0, "WriteMesh accepts only left-handed and double-sided flags");
        require(pointCount <= std::numeric_limits<uint32_t>::max() / 3 &&
                normalCount <= std::numeric_limits<uint32_t>::max() / 3 &&
                uvCount <= std::numeric_limits<uint32_t>::max() / 2, "Mesh exceeds ABI array limits");
        require((normalCount == 0 || normals) && (uvCount == 0 || uvs), "Attribute buffers are required when counts are nonzero");
        validateAttribute(normalCount, normalMode, pointCount, faceCount, cornerCount);
        validateAttribute(uvCount, uvMode, pointCount, faceCount, cornerCount);
        VtIntArray faceValues(counts, counts + faceCount), indexValues(indices, indices + cornerCount);
        std::string reason;
        if (!UsdGeomMesh::ValidateTopology(indexValues, faceValues, pointCount, &reason))
            throw ApiError(ICOSA_USD_INVALID_ARGUMENT, reason.c_str());
        VtVec3fArray pointValues(pointCount), normalValues(normalCount);
        VtVec2fArray uvValues(uvCount);
        for (uint32_t i = 0; i < pointCount; ++i) pointValues[i] = GfVec3f(points[i*3], points[i*3+1], points[i*3+2]);
        for (uint32_t i = 0; i < normalCount; ++i) normalValues[i] = GfVec3f(normals[i*3], normals[i*3+1], normals[i*3+2]);
        for (uint32_t i = 0; i < uvCount; ++i) uvValues[i] = GfVec2f(uvs[i*2], uvs[i*2+1]);
        auto mesh = UsdGeomMesh::Define(stageFor(handle), primPath(path));
        mesh.CreatePointsAttr().Set(pointValues);
        mesh.CreateFaceVertexCountsAttr().Set(faceValues);
        mesh.CreateFaceVertexIndicesAttr().Set(indexValues);
        mesh.CreateSubdivisionSchemeAttr().Set(UsdGeomTokens->none);
        mesh.CreateOrientationAttr().Set(flags & 1 ? UsdGeomTokens->leftHanded : UsdGeomTokens->rightHanded);
        mesh.CreateDoubleSidedAttr().Set((flags & 2) != 0);
        mesh.CreateNormalsAttr().Set(normalValues);
        if (normalCount) mesh.SetNormalsInterpolation(interpolationToken(normalMode));
        auto st = UsdGeomPrimvarsAPI(mesh).CreatePrimvar(TfToken("st"), SdfValueTypeNames->TexCoord2fArray,
                                                       uvCount ? interpolationToken(uvMode) : UsdGeomTokens->vertex);
        st.Set(uvValues);
        st.BlockIndices();
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_WriteMaterial(IcosaUsdStage handle, const char* path, const IcosaUsdMaterial* value) {
    return guarded([&] {
        require(value, "A material input is required");
        auto stage = stageFor(handle);
        auto material = UsdShadeMaterial::Define(stage, primPath(path));
        auto shader = UsdShadeShader::Define(stage, material.GetPath().AppendChild(TfToken("PreviewSurface")));
        shader.CreateIdAttr().Set(TfToken("UsdPreviewSurface"));
        shader.CreateInput(TfToken("diffuseColor"), SdfValueTypeNames->Color3f).Set(GfVec3f(value->red, value->green, value->blue));
        shader.CreateInput(TfToken("opacity"), SdfValueTypeNames->Float).Set(value->alpha);
        shader.CreateInput(TfToken("metallic"), SdfValueTypeNames->Float).Set(value->metallic);
        shader.CreateInput(TfToken("roughness"), SdfValueTypeNames->Float).Set(value->roughness);
        material.CreateSurfaceOutput().ConnectToSource(shader.ConnectableAPI(), TfToken("surface"));
        return ICOSA_USD_OK;
    });
}

IcosaUsdStatus IcosaUsd_BindMaterial(IcosaUsdStage handle, const char* path, const char* materialPath,
                                   const int32_t* faces, uint32_t faceCount) {
    return guarded([&] {
        require(faceCount == 0 || faces, "Face subset indices are required");
        auto stage = stageFor(handle);
        auto prim = stage->GetPrimAtPath(primPath(path));
        auto material = UsdShadeMaterial(stage->GetPrimAtPath(primPath(materialPath)));
        require(prim && material, "Binding requires an existing prim and material");
        auto binding = UsdShadeMaterialBindingAPI::Apply(prim);
        if (faceCount) {
            VtIntArray indices(faces, faces + faceCount);
            VtIntArray counts;
            UsdGeomMesh mesh(prim);
            require(mesh && mesh.GetFaceVertexCountsAttr().Get(&counts), "Face subset binding requires a polygon mesh");
            for (int32_t face : indices) require(face >= 0 && static_cast<size_t>(face) < counts.size(), "Invalid material face index");
            auto subset = binding.CreateMaterialBindSubset(material.GetPrim().GetName(), indices);
            binding = UsdShadeMaterialBindingAPI::Apply(subset.GetPrim());
        }
        if (!binding.Bind(material)) throw ApiError(ICOSA_USD_OPERATION_FAILED, "Material binding failed");
        return ICOSA_USD_OK;
    });
}
