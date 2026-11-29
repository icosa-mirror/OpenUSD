# Icosa OpenUSD for Unity

Implementation of [the cross-platform Unity plan](../../UNITY-PLUGIN-PLAN.md). This is an unreleased implementation; the target matrix describes intended builds, not verified runtime support.

## Build

1. Install Python 3.12 or newer, CMake 3.27 or newer, Ninja, and the native toolchain for the target. Windows uses Visual Studio 2022 C++ x64 tools. Android uses the NDK version in `build/specification.json`; set `ANDROID_NDK_ROOT` to it. Apple targets require macOS and Xcode.
2. Run `python extras/unity/build/build.py --target windows-x64` from the repository root, substituting a target from the build specification. Use `--jobs` to control memory pressure. All output goes under `_unity/` by default.
3. Inspect the target's `logs/` directory. The script prints bounded failure summaries and rejects unused CMake options.
4. Assemble the package from target artifacts with `python extras/unity/build/package.py assemble --artifacts _unity --output _unity/distribution`. Full assembly requires every required target and macOS `lipo`; it rejects dirty-source or mismatched artifacts.
5. `--allow-incomplete` creates a local diagnostic package while other platforms are still being built. Its manifest marks it incomplete. Do not distribute that archive as a supported release.

The dependency archive has a pinned SHA-256. Both USD and oneTBB are built statically and embedded into the shared wrapper on desktop/Android. iOS receives separate static archives plus explicit whole-archive linking for USD registrations. oneTBB upstream discourages its static configuration; this project must validate its embedded configuration on every supported platform before release. The namespace of embedded USD is project-specific, but coexistence with other USD plugins is not yet validated.

## Current API

1. `UsdRuntime.Initialize(resourceDirectory)` validates the native ABI and registers schema resources. Unity applications normally call `await UsdUnityRuntime.InitializeAsync()` instead.
2. `UsdStage.Create()` / `UsdStage.Open(path)` return disposable stage handles.
3. `DefinePrim`, `GetPrimType`, and `GetPrimPaths` provide the initial schema/stage operations.
4. `Export(path)` writes a flattened `.usda` or `.usdc` snapshot. Composition-preserving saving and USDZ creation are not implemented yet. USDZ opening uses USD's normal file-format support.
5. Operations are synchronous and serialized. Dispose stages explicitly; the native registry has process lifetime. Initialize from one resource root for the lifetime of a process.

The Unity build processor includes resources through Unity's additional StreamingAssets API. It does not copy files into or delete files from the user's `Assets` tree. Android extracts checksummed files to a resource-version directory under persistent data before native initialization. Desktop and iOS read the staged resources directly.

## Validation

See `VALIDATION.md` for actual checks and outstanding work. Native consumer tests, plain .NET binding tests, Unity Editor checks, IL2CPP builds, and physical-device execution are separate results. Mesh conversion, CI publication, and a public release are still implementation work.

For the local Editor check, assemble a diagnostic package, run `python extras/unity/build/unity_smoke.py --package _unity/distribution/package`, and run the generated `_unity/UnitySmoke` project with Unity CLI using `-executeMethod IcosaUsdUnitySmoke.Run`. The build specification records the validation Editor version. The temporary local package reference is ignored by Git. On Windows, ensure the launch process has `ALLUSERSPROFILE` set to `ProgramData` if the surrounding shell omitted it.

## Licensing

Original plugin code is Apache-2.0. OpenUSD and oneTBB retain their own terms. Packaging copies their license/notice files into the artifact. No Unity Toolkit implementation code is copied.
