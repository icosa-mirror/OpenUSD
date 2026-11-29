# Icosa OpenUSD for Unity

Implementation of [the cross-platform Unity plan](../../UNITY-PLUGIN-PLAN.md). This is an unreleased implementation; the target matrix describes intended builds, not verified runtime support.

## Build

1. Install Python 3.12 or newer, CMake 3.27 or newer, Ninja, and the native toolchain for the target. Windows uses Visual Studio 2022 C++ x64 tools. Android uses the NDK version in `build/specification.json`; set `ANDROID_NDK_ROOT` to it. Apple targets require macOS and Xcode.
2. Run `python extras/unity/build/build.py --target windows-x64` from the repository root, substituting a target from the build specification. Use `--jobs` to control memory pressure. All output goes under `_unity/` by default.
3. Inspect the target's `logs/` directory. The script prints bounded failure summaries and rejects unused CMake options.
4. Assemble the package from target artifacts with `python extras/unity/build/package.py assemble --artifacts _unity --output _unity/distribution`. Full assembly requires every required target and macOS `lipo`; it rejects dirty-source or mismatched artifacts.
5. `--allow-incomplete` creates a local diagnostic package while other platforms are still being built. Its manifest marks it incomplete. Do not distribute that archive as a supported release.

The dependency archive has a pinned SHA-256. Both USD and oneTBB are built statically and embedded into the shared wrapper on desktop/Android. iOS receives separate static archives plus explicit whole-archive linking for USD registrations. oneTBB upstream discourages its static configuration; this project must validate its embedded configuration on every supported platform before release. The namespace of embedded USD is project-specific, but coexistence with other USD plugins is not yet validated.

CI caches installed dependency SDKs by target, hosted-runner image and the complete core/profile input fingerprint. There are no broad fallback cache keys. Cache misses rebuild both dependencies; cache service failures leave the ordinary build available. Wrapper compilation, native tests, symbol checks and managed execution run after restoration. Local partial-step builds remain an explicit developer tool; CI owns cache matching.

## Current API

1. `UsdRuntime.Initialize(resourceDirectory)` validates the native ABI and registers schema resources. Unity applications normally call `await UsdUnityRuntime.InitializeAsync()` instead.
2. `UsdStage.Create()` / `UsdStage.Open(path)` return disposable stage handles.
3. `DefinePrim`, `GetPrimType`, and `GetPrimPaths` provide the initial schema/stage operations.
4. `ReadMesh`, `WriteMesh`, `SetTransform`, and material authoring expose copied mesh data through ABI 2. `UsdSceneConversion` separately converts static polygon meshes and literal PreviewSurface values to/from Unity.
5. `Export(path)` writes a flattened `.usda`/`.usdc` snapshot or a `.usdz` using OpenUSD's packager. Relative-reference and USDZ round trips are tested. Composition-preserving saving is outside the current interface.
6. Operations are synchronous and serialized. Dispose stages explicitly; the native registry has process lifetime. Initialize from one resource root and writable temporary directory for the lifetime of a process.

The Unity build processor includes resources through Unity's additional StreamingAssets API. It does not copy files into or delete files from the user's `Assets` tree. Android extracts checksummed files to a resource-version directory under persistent data before native initialization. Desktop and iOS read the staged resources directly.

## Validation

See `VALIDATION.md` for actual checks and outstanding work, and `package/Documentation~/index.md` for usage and conversion limits. Native consumer tests, plain .NET binding tests, Unity Editor checks, IL2CPP builds, and physical-device execution are separate results. The complete platform matrix and a public release remain gated on validation.

The current unpublished candidate is produced by [CI run 46270483501](https://github.com/icosa-mirror/OpenUSD/actions/runs/46270483501) at `f30096e`. All eight native targets, complete-package assembly, clean Unity installation, Windows IL2CPP execution and Android APK build/inspection passed. Mobile device execution remains unverified; see `VALIDATION.md` for exact scope and archive checksum.

The Windows DLL uses the x64 Microsoft C++ v14 runtime (`MSVCP140.dll`, `VCRUNTIME140.dll`, `VCRUNTIME140_1.dll`) and Windows system/UCRT libraries. Linux follows the Ubuntu 22.04 build baseline. macOS targets 12.0+, iOS 13.0+, Android API 28+/NDK r27c; Unity's own requirements also apply. USD and oneTBB are embedded, while Android's C++ runtime is supplied by the matching Unity application configuration.

For the local Editor check, assemble a diagnostic package, run `python extras/unity/build/unity_smoke.py --package _unity/distribution/package`, and run the generated `_unity/UnitySmoke` project with Unity CLI using `-executeMethod IcosaUsdUnitySmoke.Run`. The build specification records the validation Editor version. The temporary local package reference is ignored by Git. On Windows, ensure the launch process has `ALLUSERSPROFILE` set to `ProgramData` if the surrounding shell omitted it.

The same smoke project can build an Android ARM64/API 28 IL2CPP APK with `IcosaUsdUnitySmoke.BuildAndroidIl2Cpp`. Inspect the resulting APK with `python extras/unity/build/verify_apk.py --apk path/to/app.apk --sdk path/to/Android/SDK --native-artifact _unity/android-arm64/artifact`, supplying the artifact that actually produced the package's Android library and the matching `ANDROID_NDK_ROOT`. This checks resource hashes, native revision/build IDs, C++ runtime identity, ELF alignment and ZIP/extraction settings. It does not execute the player or prove resource extraction on a device.

## Native debug symbols

CI uploads `unity-symbols-<target>` separately from the native payload and UPM archive. Each symbol manifest records the source revision, runtime-binary SHA-256 and symbol-file checksums; the UPM build manifest embeds these records. Keep symbols from the same run as your package.

1. Windows: linked `IcosaUsd.pdb`, generated from CodeView-bearing objects.
2. Linux/Android: `libIcosaUsd.so.debug` with compact DWARF line information. Runtime libraries have debug sections removed and a GNU debug link added. Use the matching file with your debugger or LLVM symbolizer.
3. macOS: per-architecture `libIcosaUsd.dylib.dSYM`, checked against the native UUID. The universal library retains both architecture UUIDs; use the corresponding architecture's symbol artifact.
4. iOS: static archives retain compact DWARF information and are also available in the symbol artifact. Final addresses are assigned by the application's link. Generate and retain the application/UnityFramework dSYMs from your exported Xcode build; the static inputs are not an already-linked application's dSYM.

Compact line information supports native stack/source lookup. It does not provide full local-variable/type debugging on Unix targets. The common build entry point applies these flags to OpenUSD, oneTBB and the wrapper.

## Licensing

Original plugin code is Apache-2.0. OpenUSD and oneTBB retain their own terms. Packaging copies their license/notice files into the artifact. No Unity Toolkit implementation code is copied.
