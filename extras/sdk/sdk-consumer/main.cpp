// SPDX-License-Identifier: Apache-2.0
#include <pxr/pxr.h>
#include <pxr/base/plug/registry.h>
#include <pxr/usd/sdf/layer.h>
#include <pxr/usd/usd/stage.h>
#include <pxr/usd/usdGeom/xform.h>
#include <cstdio>
#include <string>

PXR_NAMESPACE_USING_DIRECTIVE

int main(int argc, char** argv) {
    if (argc != 3) return 2;
    PlugRegistry::GetInstance().RegisterPlugins(std::string(argv[1]) + "/");
    {
        auto stage = UsdStage::CreateInMemory();
        if (!stage || !UsdGeomXform::Define(stage, SdfPath("/SdkProbe")) ||
            !stage->GetRootLayer()->Export(argv[2])) return 1;
    }
    auto reopened = UsdStage::Open(argv[2]);
    if (!reopened || !UsdGeomXform(reopened->GetPrimAtPath(SdfPath("/SdkProbe")))) return 1;
    std::puts("[OpenUsdSdkConsumer] relocated SDK schema/export/reopen passed");
    return 0;
}