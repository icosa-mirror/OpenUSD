// SPDX-License-Identifier: Apache-2.0
#include "icosa_usd.h"
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <vector>

static bool check(IcosaUsdStatus status, const char* operation) {
    if (status == ICOSA_USD_OK) return true;
    uint32_t count = 0;
    IcosaUsd_GetLastError(nullptr, 0, &count);
    std::vector<char> message(count ? count : 1);
    IcosaUsd_GetLastError(message.data(), static_cast<uint32_t>(message.size()), &count);
    std::fprintf(stderr, "[IcosaUsdSmoke] %s: %d %s\n", operation, status, message.data());
    return false;
}

int main(int argc, char** argv) {
    if (argc != 3 || IcosaUsd_GetAbiVersion() != 2) return 2;
    auto temporary = std::filesystem::absolute(std::filesystem::u8path(argv[2])).parent_path().u8string();
    if (!check(IcosaUsd_Initialize(argv[1], temporary.c_str()), "initialize") ||
        !check(IcosaUsd_Initialize(argv[1], temporary.c_str()), "repeat initialize")) return 1;
    IcosaUsdStage stage = 0;
    if (!check(IcosaUsd_StageCreate(&stage), "create") ||
        !check(IcosaUsd_DefinePrim(stage, "/World", "Xform"), "define") ||
        !check(IcosaUsd_StageExport(stage, argv[2]), "export") ||
        !check(IcosaUsd_StageClose(stage), "close")) return 1;
    if (IcosaUsd_StageClose(stage) != ICOSA_USD_NOT_FOUND) return 1;
    if (!check(IcosaUsd_StageOpen(argv[2], &stage), "reopen")) return 1;
    char type[32] = {};
    uint32_t required = 0;
    if (IcosaUsd_GetPrimType(stage, "/World", nullptr, 0, &required) != ICOSA_USD_BUFFER_TOO_SMALL || required != 6) return 1;
    if (!check(IcosaUsd_GetPrimType(stage, "/World", type, sizeof(type), &required), "schema query") ||
        std::strcmp(type, "Xform") != 0 ||
        !check(IcosaUsd_StageClose(stage), "close reopened")) return 1;
    stage = 123;
    if (IcosaUsd_StageOpen("/IcosaUsd-does-not-exist.usda", &stage) == ICOSA_USD_OK || stage != 0) return 1;
    std::puts("[IcosaUsdSmoke] schema discovery, stage round trip, handle lifetime and invalid-file checks passed");
    return 0;
}
