// SPDX-License-Identifier: Apache-2.0
#include <pxr/pxr.h>
#include <pxr/base/plug/registry.h>
#include <pxr/usd/sdf/layer.h>
#include <pxr/usd/sdf/fileFormat.h>
#include <pxr/usd/plugin/usdDraco/writer.h>
#include <pxr/usd/usd/stage.h>
#include <pxr/usd/usd/primRange.h>
#include <pxr/usd/usdMtlx/utils.h>
#include <MaterialXCore/Document.h>
#include <pxr/usd/usdGeom/xform.h>
#include <cstdio>
#include <string>

PXR_NAMESPACE_USING_DIRECTIVE

int main(int argc, char** argv) {
    if (argc != 3) return 2;
    PlugRegistry::GetInstance().RegisterPlugins(std::string(argv[1]) + "/");
    for (const char* extension : {"abc", "drc", "mtlx"}) {
        if (!SdfFileFormat::FindByExtension(extension)) {
            std::fprintf(stderr, "Missing file format: %s\n", extension);
            return 1;
        }
    }
    const auto standard = UsdMtlxReadDocument(
        std::string(argv[1]) + "/usdMtlx/resources/libraries/bxdf/standard_surface.mtlx");
    if (!standard || !standard->getNodeDef("ND_standard_surface_surfaceshader")) return 1;
    {
        auto stage = UsdStage::CreateInMemory();
        if (!stage || !UsdGeomXform::Define(stage, SdfPath("/SdkProbe")) ||
            !stage->GetRootLayer()->Export(argv[2])) return 1;
    }
    auto reopened = UsdStage::Open(argv[2]);
    if (!reopened || !UsdGeomXform(reopened->GetPrimAtPath(SdfPath("/SdkProbe")))) return 1;
    auto mesh = UsdGeomMesh::Define(reopened, SdfPath("/Triangle"));
    mesh.CreatePointsAttr().Set(VtVec3fArray{{0,0,0}, {1,0,0}, {0,1,0}});
    mesh.CreateExtentAttr().Set(VtVec3fArray{{0,0,0}, {1,1,0}});
    mesh.CreateFaceVertexCountsAttr().Set(VtIntArray{3});
    mesh.CreateFaceVertexIndicesAttr().Set(VtIntArray{0,1,2});
    const auto abc = std::string(argv[2]) + ".abc";
    const auto drc = std::string(argv[2]) + ".drc";
    if (!reopened->GetRootLayer()->Export(abc) ||
        !UsdDraco_WriteDraco(mesh, drc, 14, 12, 10, 4, 0, 0, 0)) return 1;
    for (const auto& path : {abc, drc}) {
        auto imported = UsdStage::Open(path);
        if (!imported) return 1;
        bool triangle = false;
        for (const auto& prim : imported->Traverse()) {
            VtVec3fArray points;
            if (prim.IsA<UsdGeomMesh>() && UsdGeomMesh(prim).GetPointsAttr().Get(
                    &points, UsdTimeCode::EarliestTime()) && points.size() == 3) {
                triangle = true;
                break;
            }
        }
        if (!triangle) {
            std::fprintf(stderr, "No triangle after reopening %s\n", path.c_str());
            return 1;
        }
    }
    std::puts("[OpenUsdSdkConsumer] USD, Alembic and Draco round trips and MaterialX definition read passed");
    return 0;
}