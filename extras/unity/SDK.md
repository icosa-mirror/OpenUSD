# Native OpenUSD SDK artifacts

This repository supplies the native backbone for downstream integrations, including a separate Unity USD Toolkit fork. Each SDK contains OpenUSD and oneTBB headers, static libraries, CMake package exports, USD schema resources, dependency notices, and build identity. It does not require the IcosaUsd C wrapper or its managed API.

Verified baseline: [CI run 46283397834](https://github.com/icosa-mirror/OpenUSD/actions/runs/46283397834), source **0133a7953516ca00e457bc4b9dc4d2d43bf19c19**. All eight SDK jobs and Unity package assembly passed. [Validation scope](VALIDATION.md#reusable-native-sdk-backbone) distinguishes desktop execution from mobile build/link checks.

## CI contract

1. The **Unity plugin** workflow builds or restores the pinned SDKs across eight targets, verifies the current wrapper, and packages each SDK with an independent relocated consumer check.
2. Each successful target uploads **openusd-sdk-TARGET**: a .tar.gz, .sha256, sdk-manifest.json, and sdk-validation.json. These are workflow artifacts, not published releases.
3. Targets: windows-x64, linux-x64, macos-arm64, macos-x64, ios-arm64, ios-simulator-arm64, android-arm64 and android-x64. Apple architectures/platforms remain separate.
4. Consume targets from one successful run. Pin its source SHA and archive checksums. Do not combine unrelated runs or treat a moving branch as a binary identity.
5. The manifest records source SHA, upstream base, source-input Git object IDs, specification hash, target/deployment settings, compiler/runner image, cache identity, build profile, dependency pin, resource identity, and per-file sizes/SHA-256 values. Cache hits may reuse SDKs built at an earlier integration commit with identical core/profile inputs; source-input identities and cache keys describe that reuse.
6. The validation sidecar identifies the exact checked archive SHA-256. All targets must pass extraction/inventory verification and a relocated consumer compile/link. Desktop hosts additionally execute schema discovery, export and reopen. iOS inspects device/simulator metadata and links with release dead stripping. Android inspects architecture, dependencies and 16 KB ELF LOAD alignment. Mobile execution and Unity integration are separate checks.
7. SDKs upload only after verification succeeds. Logs upload on failure. The existing Unity package job still requires all eight native jobs to pass.

## Consumption

1. Extract into a target-specific directory. Layout: usd/, tbb/, notices/, README.md, sdk-manifest.json. Android also includes runtime/libc++_shared.so and the NDK runtime notices.
2. Configure CMAKE_PREFIX_PATH with both <sdk>/usd and <sdk>/tbb. Find Threads and pxr, then link usd_m with whole-archive retention and TBB::tbb. See the standalone example in extras/unity/sdk-consumer.
3. This is a C++ SDK profile, not a stable cross-version ABI. Build downstream native wrappers against these exact headers/libraries and a compatible target toolchain. An SDK archive cannot replace a finished wrapper DLL.
4. Register <sdk>/usd/lib/usd explicitly with PlugRegistry, or set **ICOSA_USD_PLUGINPATH** before USD initializes. PXR_PLUGINPATH_NAME is not this SDK's configured variable.
5. Desktop/Android can embed USD/TBB in a shared wrapper. iOS needs a static wrapper and retained registrations/entry points at the final app link. Apple links require CoreFoundation. Android needs the pinned NDK, shared C++ runtime, API floor and 16 KB alignment from the manifest.
6. Retain the notices with distributed SDKs/runtimes. Static inputs can refer to original debug source paths. Consumer application symbols come from its own link; unity-symbols-* artifacts describe IcosaUsd rather than a Toolkit wrapper.
7. Profile: static monolithic OpenUSD, static oneTBB, internal namespace icosaUsd_v0_1. Python, imaging, MaterialX, Alembic and Draco are disabled. Features needing optional dependencies require an explicit additional profile.
8. This is the recorded development snapshot, not a numbered stable OpenUSD release. Source SHA and upstream_base identify it. A stable-release rebase remains a separate decision before a stable public release.
9. Full OpenUSD source is not bundled. Wrappers compiling vendored source, such as the Toolkit inflater, must obtain the matching revision and preserve component source checks.

## Local check

After building/staging a target, run:

    python extras/unity/build/sdk.py --target windows-x64

Use --work-root for dependency installs elsewhere. Outputs go to <work-root>/<target>/sdk-distribution/. Verification extracts to sdk-relocated/, builds in sdk-consumer-build/, and saves logs in logs/.

Local experiments can pass --allow-dirty; manifests are then explicitly marked dirty. CI forbids that option and refuses uncommitted source.

The Windows Toolkit experiment is documented in experiments/toolkit-sdk/README.md. This work does not start a Toolkit mobile port or publish a release.