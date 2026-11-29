// SPDX-License-Identifier: Apache-2.0
#include "icosa_usd.h"
#include "pxr/pxr.h"
#include "pxr/base/plug/registry.h"
#include "pxr/base/tf/errorMark.h"
#include "pxr/usd/usd/stage.h"
#include "pxr/usd/usd/primRange.h"
#include "pxr/usd/usdGeom/xform.h"
#include "pxr/usd/usdUtils/usdzPackage.h"
#include <cstring>
#include <filesystem>
#include <limits>
#include <mutex>
#include <stdexcept>
#include <string>
#include <unordered_map>

PXR_NAMESPACE_USING_DIRECTIVE
namespace {
thread_local std::string lastError;
std::mutex apiMutex;
std::string resourceRoot;
std::unordered_map<IcosaUsdStage, UsdStageRefPtr> stages;
IcosaUsdStage nextStage = 1;

struct ApiError : std::runtime_error {
    IcosaUsdStatus status;
    ApiError(IcosaUsdStatus code, const char* message) : std::runtime_error(message), status(code) {}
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
}

uint32_t IcosaUsd_GetAbiVersion(void) { return 1; }

IcosaUsdStatus IcosaUsd_GetLastError(char* buffer, uint32_t capacity, uint32_t* required) {
    return copyText(lastError, buffer, capacity, required);
}

IcosaUsdStatus IcosaUsd_GetBuildInfo(char* buffer, uint32_t capacity, uint32_t* required) {
    return guarded([&] {
        return copyText("IcosaUsd 0.1.0-preview.1; ABI 1; OpenUSD "
                        ICOSA_USD_VERSION "; source " ICOSA_USD_SOURCE_REVISION, buffer, capacity, required);
    });
}

IcosaUsdStatus IcosaUsd_Initialize(const char* directory) {
    return guarded([&] {
        require(directory && *directory, "A USD resource directory is required");
        auto path = std::filesystem::weakly_canonical(std::filesystem::u8path(directory));
        require(std::filesystem::is_regular_file(path / "plugInfo.json"), "Resource root has no plugInfo.json");
        require(std::filesystem::is_regular_file(path / "usdGeom/resources/generatedSchema.usda"),
                "Resource root has no usdGeom schema");
        auto normalized = path.u8string();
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
            throw ApiError(ICOSA_USD_INVALID_ARGUMENT, "USDZ export is not supported by this API yet");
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
