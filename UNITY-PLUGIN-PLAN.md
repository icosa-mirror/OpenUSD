# OpenUSD for Unity: cross-platform implementation plan

Status: the original implementation plan below records the independent Unity binding work. **Native SDK delivery is implemented and verified by CI; this OpenUSD fork is ready as the backbone for downstream Toolkit integration.** See [SDK delivery](extras/unity/SDK.md) and [the validation record](extras/unity/VALIDATION.md) for actual artifacts, build/runtime evidence and outstanding gates.

1. Keep platform fixes, pinned OpenUSD/oneTBB builds, SDK packaging and native CI in this repository.
2. Use CI to build, checksum and verify downloadable SDKs, including a consumer built from relocated headers/libraries. Preserve existing wrapper/package checks as regression coverage.
3. Apply the [completed Toolkit compatibility findings](extras/unity/experiments/toolkit-sdk/README.md) to a separate Toolkit integration after the SDK backbone is ready. Downstream scope is Unity 6.6 runtime import/export, with materials/textures ahead of deeper animation or Editor workflows.
4. The independent org.icosa.openusd package remains the validated reference consumer described below; its feature backlog is not a prerequisite for the Toolkit SDK handoff. Mobile device execution and public release publication remain separate gates.

Prepared: 2026-11-29. Repository: [icosa-mirror/OpenUSD](https://github.com/icosa-mirror/OpenUSD).

## 1. Objective and agreed direction

Maintain one integration branch that builds OpenUSD from the same source revision for Windows, Linux, macOS, iOS, and Android. GitHub Actions builds and assembles a versioned Unity Package Manager (UPM) package containing a C# API, native plugins, and the USD resources needed at runtime.

The project is greenfield. The binding API can be new; compatibility with the legacy Unity USD package is not a requirement. The implementation should also be useful to other Unity projects and to native consumers of this OpenUSD fork.

1. Keep OpenUSD's existing C++ API and normal build paths available.
2. Add a small C interface with C# P/Invoke bindings. Keep C++ types and exceptions inside the native library.
3. Separate stage access and data extraction from conversion to Unity GameObjects, meshes, and materials.
4. Let Unity render imported content. The initial package does not need Hydra, Storm, Python, or usdview.
5. Build all platform artifacts from one integration commit and one dependency specification.
6. Deliver documentation and a minimal working example alongside the package.

The first complete milestone is Unity C# calling the native plugin, creating or opening a stage, discovering a built-in schema, saving it, and reopening the saved file on every required platform.

## 2. Source baseline and branch policy

Use the fork's existing `dev` as the single maintained integration branch. Keep upstream changes distinguishable from our platform, wrapper, packaging, and CI commits. Platform-specific behavior belongs behind build configuration and source conditionals, rather than separate platform branches.

At planning time the fork contains only `dev`; its source head is `72d7fe3b8e67828e8d8f1d7c80ffe22b1536a16c`, matching upstream `dev`. The latest published upstream release inspected is `v26.11.1`. These are different reference points: this plan does not describe the fork's development snapshot as a released version.

1. Start the feasibility work against the recorded fork source head. Record that upstream base explicitly before implementing changes.
2. Before the first distributable release, decide whether to retain that snapshot or deliberately adopt a numbered upstream release. Record the chosen commit and rationale; changing the base is a separate, reviewable operation.
3. Never combine prebuilt USD 25.11, 26.05, and development-snapshot libraries in a package. All target libraries, wrapper code, headers, and resources must agree on the chosen source revision.
4. Record dependency archive hashes, versions, source URLs, required patches, toolchains, deployment targets, and the supported Unity Editor patch in a committed build specification.
5. Apply our OpenUSD compatibility changes as focused commits in this fork. Dependencies can have checked-in patches with source/version attribution; builds must fail if a required patch no longer applies.
6. Update from upstream deliberately, with the complete required build matrix passing before a package release. Do not automatically merge upstream or publish from an unpinned moving branch.
7. Publish packages through an explicit release process after reviewing the candidate artifacts and validation evidence.

## 3. Architecture

```text
Unity application
    |
    +-- Optional Unity scene import/export layer
    |
    +-- C# stage and data API
            |
            +-- P/Invoke C interface
                    |
                    +-- C++ wrapper
                            |
                            +-- OpenUSD and required dependencies
                                    |
                                    +-- USD schema/plugin resources and assets
```

### 3.1 Native C interface

1. Use a project-specific library and exported-function prefix, provisionally `IcosaUsd` and `IcosaUsd_`. Confirm final names before freezing the first public interface.
2. Expose opaque context/stage handles, fixed-width numeric types, explicitly laid out structures, UTF-8 strings, and pointer/count pairs. Avoid STL containers, C++ classes, compiler-specific strings, or C++ `bool` in the ABI.
3. Give every allocation an explicit owner and release function. Memory allocated by the plugin is released by the plugin. Buffer lengths and required capacities are part of the interface contract.
4. Catch exceptions at every exported boundary and return status codes. Provide bounded error-message retrieval on the calling thread. Define how USD diagnostics are captured without invoking Unity APIs from native worker threads.
5. Provide an ABI version query and a build-information query containing the wrapper version, OpenUSD version, source commit, and target. Reject incompatible native/managed pairs with a readable error.
6. Start with synchronous operations, explicit disposal, and documented stage lifetimes. A stage may not be mutated concurrently. Any later asynchronous API must specify cancellation, ownership, and callback threading.
7. Initialize process-wide USD facilities in a controlled, repeatable way. Repeated initialization must not duplicate registrations. Disposal of a managed wrapper must not assume USD's process-wide registries can safely be unloaded or restarted.
8. Keep the public interface incremental: initialization, stage create/open/close, save/export, prim enumeration, and a minimal schema query come first; geometry extraction follows.
9. Hide nonpublic native symbols where practical. Investigate namespace/symbol isolation when embedding USD, and document coexistence limits with other Unity USD plugins instead of claiming isolation without testing it.

### 3.2 C# bindings and Unity conversion

1. Keep the low-level C# binding assembly small, with explicit calling conventions and verified native/managed layouts. Use language and runtime features compatible with the selected Unity minimum.
2. Wrap native handles in deterministic disposal APIs. Keep finalization behavior safe during shutdown and Editor domain reload; do not call Unity objects from a finalizer.
3. Use ordinary P/Invoke on desktop and Android. The proposed static iOS integration uses `__Internal` only for iOS players, not for the macOS Editor.
4. Design for IL2CPP/AOT from the start. Avoid runtime code generation and reflection-dependent marshaling. Add stripping preservation only where required by the actual binding design.
5. Put conversion to Unity objects in a separate assembly. Create/update Unity objects on the main thread; data extraction may later run off-thread subject to stage ownership rules.
6. Begin with transforms and an ordinary mesh, including face-varying attributes, normals, UVs, and material assignment. Define axis, units, transform, winding, and attribute-interpolation conversions explicitly.
7. Expose unsupported features clearly. Initial bindings are a subset of OpenUSD, not a promise to expose the whole C++ API or reproduce every DCC's material appearance.

### 3.3 Existing Unity code

[Unity USD Toolkit](https://github.com/Unity-Technologies/com.unity.usd-toolkit) is the main reference for the C wrapper/PInvoke architecture and for scene conversion. Its inspected package uses OpenUSD 26.05, declares Unity 6.4, ships desktop plugins, and is under the Unity Companion License. Its current platform checks and build tooling do not establish mobile support.

1. Assess specific reusable conversion components before copying code; record the minimum Unity APIs they require.
2. Keep newly authored foundational bindings separately licensed and independent. Do not silently bring Unity Companion-licensed code into a component described as permissively licensed.
3. Make any decision to adopt toolkit code or provide an adapter explicit, with attribution and license boundaries.
4. Retain a new project API unless there is a concrete compatibility requirement. Updating the legacy SWIG/USD.NET bindings is outside the initial scope.

## 4. Build configuration and platform targets

### 4.1 Common feature profile

Build the core USD libraries needed for stage composition, standard file formats, geometry, shading schemas, transforms, and later skeletal animation. Retain the corresponding schema and plugin resources.

1. Disable Python support, USD command-line tools, Hydra/Storm and USD imaging, GUI tools, examples, tutorials, documentation generation, and unnecessary optional plugins in the distributable profile.
2. Keep native verification programs as separate build targets; disabling upstream's large test suite must not remove the small tests that verify our product.
3. Begin without Alembic, Draco, OpenVDB, MaterialX implementation libraries, Exec, or USD validation libraries unless the first vertical slice demonstrates a dependency. USD shading schemas and `UsdPreviewSurface` data access remain part of the intended core API.
4. Verify the exact option names and dependency closure against the selected source base. A preset must fail for unknown or unused configuration variables instead of appearing successful while ignoring them.
5. Prefer embedding static OpenUSD/dependency libraries into the exported desktop/Android wrapper where supported, to reduce runtime dependency discovery and symbol collisions. Prove this in the first spike; explicitly package any remaining shared dependencies.
6. For static USD, use the documented static/monolithic mechanisms and retain registration-bearing objects. Linker flags must be platform-specific and narrowly scoped; a successful link does not prove schemas survived dead stripping.
7. Keep exceptions/RTTI as required internally. Use Release builds for distributables and keep debug symbols as separate artifacts. Avoid broad warning suppression or speculative runtime caching.

### 4.2 Initial required matrix

| Target | Required architecture | Proposed runner family | Plugin form | Initial execution check |
|---|---|---|---|---|
| Windows | x86_64 | Windows x64 / MSVC | `IcosaUsd.dll` and any required dependencies | Native and managed smoke tests |
| Linux | x86_64 | Ubuntu x64 | `libIcosaUsd.so` and any required dependencies | Native and managed smoke tests |
| macOS | arm64 and x86_64 | Apple Silicon and Intel macOS jobs | Universal dylib or platform-correct bundle | Run each architecture on a matching host |
| iOS | arm64 device | macOS / Xcode | Static library plus required static dependencies | Link into a minimal application; device run tracked separately |
| Android | arm64-v8a | Ubuntu / Android NDK | `libIcosaUsd.so` and required dependencies | Link/load checks; arm64 device run tracked separately |

Runner labels such as `windows-2022`, `ubuntu-22.04`, `macos-15`, and `macos-15-intel` are candidates, not a substitute for pinning and checking the actual installed toolchains. GitHub currently distinguishes Apple Silicon and Intel macOS labels. Prefer explicit OS labels over `*-latest` and record image/toolchain identities in build metadata.

1. Build macOS architecture slices with matching dependency versions and deployment targets, then combine the required Mach-O binaries. Verify every embedded dependency has both slices. Run tests on both architectures before advertising both as validated.
2. Add an iOS Simulator arm64 job for execution checks if the selected Xcode/runner combination supports it. Keep simulator and device outputs separate; the arm64 architecture alone does not identify the platform. Simulator execution does not establish device support.
3. Add Android x86_64 as a verification target when needed for GitHub-hosted emulator execution. It is an additional binary target, not validation of the shipped arm64 binary.
4. Windows/Linux arm64, Android ARMv7, visionOS, WebGL, and rendering backends are later additions, outside the initial release matrix.
5. Choose and record exact deployment minimums during the initial spike based on supported Unity versions and actual native symbols. Prefer an initial Unity 6.0 LTS baseline for the foundational API; this is a proposed support target, not a verified compatibility claim.

### 4.3 Android work

1. Configure CMake with the NDK toolchain and explicit ABI, API level, C++ runtime, and toolchain version. Cross-compile all native dependencies with the same compatible settings.
2. Evaluate the existing Android changes against our exact OpenUSD base: Bionic `NOFILE` and `environ`, aligned allocation, and AArch64 syscall register bindings. Inspect whether each issue is already fixed before porting a patch.
3. Use [apphaus2's Android package scripts](https://github.com/apphaus2/usd-android-packages) and [IDTX-Flow's Android recipe](https://github.com/Immersive-Data-Center-Management/idtx-flow/blob/feature/android-support/scons/openusd.py) as references. Their 25.11/26.05 fixes and dependency pins are not automatically correct for this branch.
4. Account for Android's packaged native-library locations when registering USD plugins. JSON/resource paths and native-library paths are not interchangeable inside an APK.
5. Coordinate `libc++_shared.so` with the supported Unity/NDK configuration. Avoid packaging competing copies from different toolchains; inspect the final application, not just the wrapper's build directory.
6. Require 16 KB-compatible native library alignment. Verify ELF alignment and inspect the APK's packaging; confirm behavior in a suitable runtime separately.
7. Test USD resource extraction and filesystem access from Unity's actual packaged Android application. Assets inside an APK are not ordinary filesystem paths.

### 4.4 iOS work

1. Use upstream's Apple cross-compilation support, with explicit SDK, architecture, deployment target, and dependencies. Configure static library output for the initial Unity integration rather than blindly accepting an upstream dynamic-framework default.
2. Link the wrapper and its required static USD/dependency archives into the generated Unity Xcode project. Check the supported Unity export structure, required system frameworks, and appropriate target for link settings.
3. Retain static schema/type registrations and the exported entry points under Release dead stripping. A saved stage containing a schema prim must reopen correctly in the linked application.
4. Ship a small Editor-only build processor if required to add libraries, resources, or link settings. Changes must be deterministic and idempotent.
5. Package simulator/device slices correctly if XCFramework distribution is later adopted. A generic upstream OpenUSD framework is not itself the Unity-facing C wrapper.
6. Separate unsigned compile/link CI from signing, provisioning, and physical-device runs. Native library builds must not require signing secrets.

## 5. Resources, loading, and package structure

Proposed source layout; names can be refined before the first implementation commit:

```text
UNITY-PLUGIN-PLAN.md
extras/unity/
    CMakeLists.txt
    native/include/
    native/src/
    build/                  # Committed build scripts/specification, no build outputs
    tests/fixtures/
    package/
        package.json
        Runtime/
            Bindings/
            Unity/
            Plugins/
            UsdResources~/  # Source resources; prove player staging in the initial spike
        Editor/
        Tests/
        Samples~/MinimalStage/
        Documentation~/
.github/workflows/           # Add focused workflows; retain upstream workflows
```

The resource-directory name above is provisional. Ordinary files in a UPM package, `Resources`, and `StreamingAssets` have different build behavior. Finalize that layout after proving how resources enter a built player; the package must not depend on loading files directly from the Package Cache at runtime.

1. Package the native plugins with explicit Unity `.meta` importer settings for platform, CPU, Editor/player use, and iOS link behavior. Folder names alone are insufficient for every target.
2. Include deterministic `.meta` files for package assets and assembly definitions. Keep Editor build processors out of player assemblies.
3. Stage the required `plugInfo.json`, generated schemas, and other runtime resources into the player. Initialize their location explicitly through our API before first stage use.
4. On platforms that require extraction, copy resources to a versioned writable directory, preserve relative layout, check completeness before use, and handle interrupted extraction. Establish correctness before adding cache complexity.
5. Verify relocatability outside the source/build directories. Reject developer-machine paths in plugin JSON, loader paths, or packaged configuration. Do not depend on a user's `PXR_PLUGINPATH_NAME` environment variable.
6. On Linux use suitable relative loader paths; on macOS check install names and rpaths; on Windows verify DLL dependencies from a clean process. Document any actual system-runtime requirements.
7. The UPM archive must contain a coherent managed/native set for every advertised platform, required resources, notices, documentation, and a sample. Exclude headers/build intermediates/debug symbols unless deliberately part of the public development package.
8. Initially distribute one installable UPM `.tgz` with all required targets, plus separate native SDK and debug-symbol artifacts when useful. Document installation through Package Manager's tarball option or a local extracted package. A Git URL into source without built plugins is not the equivalent of the release artifact.
9. Use a project-owned package identifier, provisionally `org.icosa.openusd`, subject to confirming naming ownership. Do not claim Unity's package namespace.

## 6. GitHub Actions design

### 6.1 Workflows and reproducibility

1. Provide local entry points that CI also calls: configure/build, stage resources, run smoke tests, and assemble the package. Put substantive logic in versioned scripts/CMake rather than duplicating it across YAML jobs.
2. Build independent platform jobs from the same checked-out commit. Produce manifests containing exact source/dependency/toolchain identities and file checksums.
3. Pin third-party actions to reviewed commit SHAs. Use read-only workflow permissions for builds. Pull-request validation must not require Unity credentials, signing credentials, or write permissions.
4. Set build concurrency and per-job parallelism to measured runner RAM/disk capacity. Record cold-build durations before choosing sensible timeouts. Do not assume OpenUSD and dependencies fit in unlimited runner storage.
5. Cache dependencies with keys including OS/architecture, SDK/compiler/NDK, deployment target, build options, dependency sources/patches, and build-script version. Never accept a cache hit as proof of artifact correctness or merge binaries across targets.
6. Cancel superseded development builds when appropriate; preserve explicitly requested release runs. Use a path filter for documentation-only commits so adding this plan does not trigger a full native matrix.
7. Keep upstream's workflows distinct from our plugin workflow until intentionally adapting them. A green upstream workflow is not a Unity-package validation result.
8. Assemble the package only after all required platform jobs succeed. Verify their source revision, ABI version, feature profile, resource manifest, and package version agree. Missing platform output is a failure, not an invitation to use an older binary.

### 6.2 Native, managed, and Unity checks

| Check | Purpose | Required interpretation |
|---|---|---|
| Configure and compile all required targets | Prove source and dependency build compatibility | Compile success only |
| Inspect exports, dependencies, architectures, alignment | Catch unusable native payloads | Static artifact verification |
| Link a minimal consumer for iOS/Android | Catch missing static objects/system libraries | Link success; no device claim |
| Native stage/schema/save/reopen test | Exercise registration and resources | Runtime success only for the OS/architecture executed |
| Managed P/Invoke test and layout/version checks | Verify the actual C# binding boundary | Managed/native compatibility on tested host |
| Packaged Unity Editor sample | Verify UPM installation, import settings, and resource staging | Editor result for a specific Unity version |
| IL2CPP player build and sample run | Verify stripping, linking, initialization, and file access | Build and runtime results recorded separately |

1. Reuse a small fixture set across these checks: a generated stage with an Xform and mesh, a packaged `.usdz`, and a stage with a relative reference. Use redistribution-safe fixtures with known expected contents.
2. Start with deterministic round trips and an invalid-file error. Expand tests when implementing new behavior, fixing defects, or addressing a specific platform risk; do not mirror every wrapper method with redundant tests.
3. Test disposal, repeat initialization, resource discovery, and Editor domain reload where those behaviors are actually supported.
4. Report Unity Editor, Mono/.NET host, IL2CPP player, simulator/emulator, and physical device results separately. A plain managed-host test cannot stand in for Unity/IL2CPP.
5. Native build jobs remain available without a Unity license. Add Unity CI once an authorized licensing/activation method and exact Editor version are configured. Until then, report the missing Unity validation explicitly rather than passing the package as fully tested.
6. Android emulator and iOS Simulator jobs can automate some execution checks. Publish physical-device results with device/OS/ABI/package version; do not infer them from cross-compilation.

### 6.3 Artifacts and publication

1. Development runs upload workflow artifacts and bounded summaries. Include build logs as artifacts, not enormous console reports.
2. A release candidate is assembled from one validated run. Give it a manifest, checksums, dependency notices, supported-target table, known limitations, and separate debug symbols.
3. Tag the exact source used to produce an authorized release. If releases are rebuilt after tagging, rerun validation and record the new run; do not silently substitute artifacts from another commit.
4. Initial implementation should stop at reviewable artifacts. GitHub Release publication, package-registry upload, signing, and repository branch changes beyond authorized work remain explicit actions.

## 7. Implementation phases and exit criteria

### Phase 0: prove the build and packaging decisions

1. Record the source base and proposed Unity/deployment/toolchain versions. Decide release-base policy before the first release, as described in section 2.
2. Inspect dependency versions and the upstream static/monolithic build/export machinery. Test a small shared wrapper on desktop and Android, plus a static iOS consumer, to establish feasible link and resource layouts.
3. Assess the precise Android patches and optional Unity Toolkit reuse. Record conclusions, attribution, and any revised scope.
4. Finalize the native/package identifiers and provisional directory/resource layout.

Exit: a short recorded decision for every uncertain build/link/resource issue, representative compile/link evidence, and a locked initial matrix. This phase must not claim all-platform runtime support.

### Phase 1: build the five-platform native foundation

1. Land focused Android compatibility fixes without changing other platforms' behavior.
2. Add common build scripts/specification and platform configurations. Retain ordinary upstream builds.
3. Add the minimal versioned C interface and native smoke consumer.
4. Run the required native CI matrix, inspect outputs, and verify desktop runtime behavior and mobile consumer linking.

Exit: one source commit produces all required native targets, with matching manifests and an explicit dependency/resource list.

### Phase 2: deliver the first Unity package

1. Add the C# bindings, deterministic native/managed version check, and explicit disposal/error handling.
2. Add native importer metadata, resource staging/initialization, and any required iOS build processor.
3. Assemble one UPM artifact and the minimal stage sample.
4. Verify installation into a clean Unity project, desktop Editor operation, IL2CPP build integration, and mobile runtime execution as equipment/CI allows.

Exit: the first vertical slice works on all five advertised platforms. Any platform lacking execution evidence is marked build-only in candidate documentation and is not presented as runtime validated.

### Phase 3: add useful Unity data conversion

1. Add prim traversal, transforms, mesh topology, normals/UV interpolation, and a minimal material representation.
2. Implement one import and one export example using Unity meshes and transforms. Specify coordinate/units conversion and round-trip expectations.
3. Establish the next feature order from concrete user needs: composition/references, shading/texture handling, instancing, then animation/skinning as appropriate. Keep unsupported features explicit.

Exit: a documented static mesh round trip through Unity that preserves the agreed properties and uses the same package on every target.

### Phase 4: prepare a public release

1. Verify the clean-install artifact, licenses/notices, supported Unity/deployment versions, and reproducible build instructions.
2. Record platform-specific execution evidence, package size, native load time, and memory observations for the sample. Report configurations and absolute measurements before proposing optimization work.
3. Review the public C/C# API and compatibility policy; keep the package pre-1.0 while those interfaces are evolving.
4. Prepare the release candidate and obtain publication authorization.

Exit: an authorized release with all required evidence and one coherent package. A successful package build alone is not this exit criterion.

## 8. Scope boundaries and remaining decisions

| Item | Current plan | When to settle or revisit |
|---|---|---|
| Integration branch | Existing fork `dev` | Already selected for this plan |
| Source reference | Recorded fork head; numbered release adoption deliberate | Phase 0; finalize before first release |
| Managed API | New small binding API | Agreed; freeze details after vertical slice |
| Minimum Unity | Prefer 6.0 LTS foundational API; exact patch unselected | Phase 0 and actual compile checks |
| iOS/Android deployment minima | Explicit, based on symbols and supported Unity | Phase 0 |
| Binding/plugin names | `org.icosa.openusd`, `IcosaUsd`, provisional | Before first public ABI/package |
| Toolkit reuse | Reference first; any copied code has explicit license boundaries | Phase 0 |
| Mobile signing and physical devices | Separate from unsigned CI builds | Before claiming validated mobile releases |
| Optional codecs/material/rendering dependencies | Excluded initially | Add when an actual feature requires them |
| Full USD API compatibility or legacy USD.NET replacement | Outside initial scope | Only with a concrete consumer requirement |

Do not create a second implementation of OpenUSD file parsing. Do not treat plain OpenUSD libraries, an upstream Apple framework, or a passing desktop build as a complete Unity plugin. Keep fixes, bindings, conversion features, and CI changes in separate reviewable commits.

## 9. Sources and evidence

These links were inspected while planning. External branches can change; implementation must pin any code or dependency it adopts.

1. [Fork source baseline](https://github.com/icosa-mirror/OpenUSD/tree/72d7fe3b8e67828e8d8f1d7c80ffe22b1536a16c) and [upstream v26.11.1 release](https://github.com/PixarAnimationStudios/OpenUSD/releases/tag/v26.11.1).
2. [OpenUSD build configuration](https://github.com/icosa-mirror/OpenUSD/blob/72d7fe3b8e67828e8d8f1d7c80ffe22b1536a16c/BUILDING.md): static/shared and monolithic modes, plugin resource discovery, and link requirements.
3. [OpenUSD Apple build instructions](https://github.com/PixarAnimationStudios/OpenUSD/blob/dev/README.md#ios-and-visionos) and [Apple utility targets](https://github.com/PixarAnimationStudios/OpenUSD/blob/dev/build_scripts/apple_utils.py).
4. [Android compatibility issue #4093](https://github.com/PixarAnimationStudios/OpenUSD/issues/4093): reported ARM64 device use and Bionic compatibility fixes.
5. [apphaus2 Android build/package sources](https://github.com/apphaus2/usd-android-packages) and [published 25.11 package](https://github.com/apphaus2/usd-android-packages/releases/tag/v25.11%2Btbb2021.13.0): standalone NDK build scripts, patches, packaging, and a schema smoke consumer.
6. [IDTX-Flow Android branch](https://github.com/Immersive-Data-Center-Management/idtx-flow/tree/feature/android-support): application-integrated 26.05 cross-compilation and patch handling.
7. [Upstream Android-support discussion](https://github.com/PixarAnimationStudios/OpenUSD-proposals/issues/116): Pixar's stated need for remaining implementation changes and a maintainer for Android builds/testing.
8. [Unity Toolkit package](https://github.com/Unity-Technologies/com.unity.usd-toolkit/blob/main/package.json), [native interface](https://github.com/Unity-Technologies/com.unity.usd-toolkit/blob/main/Native~/include/unity_usd_toolkit_native.h), and [license notice](https://github.com/Unity-Technologies/com.unity.usd-toolkit/blob/main/LICENSE.md).
9. [Unity native plugins](https://docs.unity3d.com/6000.0/Documentation/Manual/NativePlugins.html), [iOS native plugin setup](https://docs.unity3d.com/6000.0/Documentation/Manual/ios-native-plugin-create.html), and [plugin importer settings](https://docs.unity3d.com/6000.0/Documentation/Manual/plug-in-inspector.html).
10. [GitHub-hosted runner architectures and labels](https://docs.github.com/en/actions/reference/runners/github-hosted-runners) and [Android 16 KB page-size guidance](https://developer.android.com/guide/practices/page-sizes).
