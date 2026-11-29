# Unity USD Toolkit against the Icosa SDK

Validated on 2026-11-29. This is an isolated compatibility experiment, not a replacement for `org.icosa.openusd` or a mobile port.

## Result

The Toolkit's native wrapper compiles against our existing OpenUSD SDK without OpenUSD API compatibility edits. With the focused build/loader changes below, its C# runtime exports and reimports a textured fixture in a Unity **6000.6.0f1 Windows x64 IL2CPP player using Direct3D11**. The player exits **0**.

This removes the main uncertainty in reusing our SDK underneath the Toolkit. It establishes one desktop integration baseline; it does not establish Android/iOS support or full Toolkit parity.

## Inputs and native output

1. Toolkit: [`Unity-Technologies/com.unity.usd-toolkit` at `f2be8006c749eed001d9b681e1000a50768c1b6b`](https://github.com/Unity-Technologies/com.unity.usd-toolkit/tree/f2be8006c749eed001d9b681e1000a50768c1b6b), package `0.8.2-exp.1`. Source was downloaded as an archive inside the current workspace; no Git checkout or GitHub fork was created.
2. SDK: existing `_unity/native/windows-x64/usd` and `tbb` installs, reporting OpenUSD **0.27.2**, custom USD namespace `icosaUsd_v0_1`, oneTBB **2021.12.0**, static monolithic USD/TBB. The SDK's plugin environment variable is **`ICOSA_USD_PLUGINPATH`**.
3. Host compiler: MSVC 19.44; Ninja; CMake Release. The initial sandbox compiler check failed with C1902; the host toolchain configured and compiled successfully. This was separate from Toolkit compatibility.
4. Rebuilt `UnityUSDToolkitNative.dll`: **19,081,216 bytes**, **122 `RUsd_*` exports**, native API **18**. Import-table inspection found no separate USD, TBB, or MaterialX DLL dependency. Windows system/UCRT and Microsoft C++ runtime DLL dependencies remain.

## Changes actually required

| Change | Reason | Scope |
|---|---|---|
| Optional Draco writer | The Toolkit unconditionally references `UsdDraco_WriteDraco`, supplied by its patched USD build. Our SDK does not include that extension. All native sources compiled, then linking failed on this single unresolved symbol. | Add `RUSD_ENABLE_DRACO_EXPORT`; build this probe with it off. A `.drc` export reports unsupported rather than linking a fake implementation. Ordinary USD export remains available. |
| Whole-archive static linking | USD registrations must survive embedding into the wrapper. | Whole-archive the monolithic target when it is a static library; retain the existing shared-library path. |
| Embedded-core loader profile | Stock runtime validation expects the wrapper plus separate USD/TBB DLLs. | Require the wrapper for this profile; preserve the Toolkit's native integrity and descriptor-path checks. |
| Match the SDK's plugin-path variable | The Toolkit sets `PXR_PLUGINPATH_NAME`; our SDK was deliberately compiled with `ICOSA_USD_PLUGINPATH`. The first player crashed during resolver discovery before this was aligned. | Set the SDK's variable before the first USD operation. The final player requires no external plugin-path environment setup. |
| Resource importer settings | Unity interpreted USD's `module.cpp` code-generation template as native plugin source and tried to compile it into IL2CPP. | Disable platform compatibility for `.cpp` resource importers. Keep those files available as USD resources. |
| Runtime-only test package | Editor asset import workflows are outside the requested scope and attempted to import USD's own schema files during setup. | Include the runtime assembly and `RuntimeUsdBuildPostprocessor`; omit the Toolkit's other Editor workflows and samples from this probe. |
| Project module dependencies | The minimal project exposed Animation and JSON serialization dependencies not declared by the Toolkit package manifest. | Enable `com.unity.modules.animation` and `com.unity.modules.jsonserialize`, alongside the declared Audio, Image Conversion and Physics modules. |
| Matching hash table | Our wrapper and schema descriptors differ from the stock payload. | Generate SHA-256 entries from the actual local payload. The final import/export calls use the default integrity-check options. |

The source compatibility changes are preserved in [`toolkit-static-sdk.patch`](toolkit-static-sdk.patch), touching three upstream files. The `#define` selects the embedded-core profile for this experiment; a maintained fork should make build profiles explicit. The patch is derived from Unity Companion-licensed Toolkit source and does not change that license.

The patch has zero context; apply it to the pinned Toolkit source with `git apply --unidiff-zero toolkit-static-sdk.patch`.

No mesh conversion, material conversion, texture decoding, image compression, stage import, or ordinary USD export implementation was rewritten.

## Executed fixture

The fixture has one quad, two triangles, normals, UV0, and a Standard material with albedo, normal, metallic/smoothness, and emission textures. It exports through the public `UsdExporter` API, then imports through the public synchronous `UsdImporter` API.

| Format | Compression off | Compression on |
|---|---|---|
| USDA | Passed; RGBA32 albedo | Passed; DXT1 albedo |
| USDC | Passed; RGBA32 albedo | Passed; DXT1 albedo |
| USDZ | Passed; RGBA32 albedo | Passed; DXT1 albedo |

For each of the six imports, assertions checked one mesh, two triangles, a material, UVs for all vertices, an 8x8 albedo texture with the expected red pixel, and populated normal, metallic and emission texture slots. Inspection of the exported USDA also confirmed `UsdUVTexture` connections for diffuse colour, normal, metallic, roughness and emission, with relative PNG paths.

This verifies texture transport and material hookup for the fixture. It does not compare rendered pixels, validate every packed-map channel or scalar value, cover all shaders/render pipelines, or benchmark memory/performance. It does not exercise async import, animation, physics, composition preservation, Draco, MaterialX or Alembic.

## Local evidence and reproduction

1. Experiment root: `_unity/toolkit-probe/`. Downloaded Toolkit sources, generated Unity project and players remain ignored; the existing release candidate/package is unchanged.
2. Local scripts: `download.py`, `build_probe.py`, `adapt_native.py`, `assemble_probe.py`, `audit_native.py`, `collect_evidence.py` in that directory. They record the exact pinned archive, native changes, static build, package assembly and hashes. The native build helper imports the repository's existing MSVC environment helper.
3. Native baseline evidence: `host-baseline-0.log` and `host-baseline-1.log`. Adapted build: `static-sdk-fixed-0.log` and `static-sdk-fixed-1.log`. DLL audit: `native-audit.json`, `dll-dependents.txt`, `dll-exports.txt`. Exact input/output identities: `input-output-sha256.json`.
4. Final Unity build log: `UnityToolkitProbe/Logs/Editor.log`; successful build reports `477604979` bytes. Final player log: `player.log`, ending with `[ToolkitSdkProbe] ALL PASS`, Unity `6000.6.0f1`, Direct3D11, six imports. The earlier `player-env.log` belongs to a failed diagnostic run and is not the final result.
5. Player: `Player/ToolkitSdkProbe.exe`. Exported files are copied into `exported-fixtures/ToolkitSdkProbe/`. Original runtime output is under `%USERPROFILE%/AppData/LocalLow/Icosa/ToolkitSdkProbe/ToolkitSdkProbe`.
6. The C# fixture and build helper are preserved beside this document. They were compiled and executed from the generated project's `Assets` tree. The build helper creates its scene through Unity APIs and adjusts resource plugin importers before building.
7. The Toolkit's documented `USD_TOOLKIT_SKIP_SOURCE_PROVENANCE=ON` experiment option was used because its pinned 26.05 provenance records do not describe our SDK. Its inflater source hash checks passed unchanged against our source tree. This is not a release-ready provenance/packaging setup; a maintained fork must record our own SDK provenance and generate its release manifests accordingly.

## Effect on the remaining task breakdown

1. **SDK/native API compatibility:** resolved for this Windows runtime baseline. No need to downgrade OpenUSD merely to compile the Toolkit wrapper.
2. **Android:** still needs platform/assembly enablement, wrapper cross-compilation, native packaging, resource extraction and actual player execution. Source inspection also found a legacy `tbb/tbb_stddef.h` include under `__linux__`; our oneTBB SDK supplies `tbb/version.h` instead. That include and the desktop shared-TBB check need adapting for the embedded profile.
3. **iOS:** still needs static Toolkit wrapper support, `__Internal` imports, retained registrations/entry points, resource staging and a Unity-generated app check.
4. **Textures:** the uncompressed runtime path works in this desktop baseline. Mobile GPU format selection and device memory use remain open; desktop DXT success does not validate a mobile compression strategy.
5. **Cross-platform delivery:** still needs the Toolkit wrapper wired into our CI matrix, platform metadata/manifests, desktop regressions and device checks. This experiment ran locally, not in GitHub Actions.

No release, tag, push, pull request or mobile port was performed for this experiment.
