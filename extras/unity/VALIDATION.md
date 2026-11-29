# Implementation and validation record

Updated: 2026-11-29. Development snapshot; no package release has been published.

## Current evidence

| Check | Result | Scope |
|---|---|---|
| Windows x64 oneTBB and core OpenUSD static build | Passed | MSVC 19.44, CMake 4.3.3, Release; local task checkout |
| Windows native wrapper compile/link | Passed | USD and oneTBB embedded into an approximately 18.3 MB DLL |
| Native schema/stage/save/reopen/lifetime/error test | Passed | Windows x64 only |
| Managed binding build | Passed, zero warnings | .NET 8 target; no external package dependencies |
| Managed P/Invoke round trip and UTF-8 | Passed | Windows x64; includes non-ASCII prim and output file names |
| Android ARM64 | Compile/link and ELF inspection passed | NDK 27.2.12479018, API 28; AArch64, C exports, embedded USD/TBB, shared C++ runtime, 16 KB LOAD alignment; no device run |
| Linux/macOS/iOS | Not run | Await platform builds |
| Relocated Windows native/managed payload | Passed | Separate directory with copied schema resources; no USD/TBB shared-library dependency |
| Diagnostic UPM package in Unity Editor | Passed | Unity 6000.3.18f1 Windows x64; actual package compiled, native loading/schema discovery/save/reopen succeeded |
| Windows IL2CPP player build and execution | Passed | Unity 6000.6.0f1; own headless player exited 0 after loading packaged resources and round-tripping a stage; not a 6000.3 IL2CPP result |
| Physical Android/iOS devices | Not run | Required before advertising device runtime validation |

## Decisions made during implementation

1. Use the recorded fork development snapshot for feasibility, preserving `dev` as the integration branch. Its USD version is 0.27.2; do not label it 26.11.1.
2. Use a new C interface and C# bindings, authored independently of Unity Toolkit. Native handles use validated IDs, UTF-8 text uses caller-owned buffers, and errors do not cross the C ABI as C++ exceptions.
3. Use static monolithic USD and static oneTBB 2021.12.0. Whole-archive linking retains registration objects. The generated static `plugInfo.json` already uses empty native library paths; staging normalizes that invariant.
4. The AArch64 syscall register fix from older Android projects already exists at this source base. Only the still-applicable Bionic environment/file-limit and aligned-allocation changes were added.
5. The installed Unity Android NDK matches the specification's r27c revision. Android target package discovery explicitly searches the target install prefixes outside the NDK sysroot.
6. Use Unity's `BuildPlayerContext.AddAdditionalPathToStreamingAssets` callback, available in Unity 6.0, for player resource inclusion without changing the application's asset files.
7. Android API 26 compilation exposed USD's use of Bionic `glob`/`globfree`, available from API 28. Set the initial Android minimum to API 28 rather than introducing a separate glob implementation. Release Android builds explicitly disable NDK-injected debug information to keep intermediates within hosted-runner disk budgets.
8. Declare Android's shared C++ runtime explicitly in the wrapper's link interface. Windows NDK paths shortened to a compiler name without `++` do not reliably trigger the driver's implicit C++ runtime link.
9. Unity 6 version-3 native plugin metadata uses a map for platform settings. A real Editor test caught the legacy-list format failing native discovery; the corrected map was verified in the Editor.
10. The sandbox's launch environment omitted Windows `ALLUSERSPROFILE`; setting it from `ProgramData` for the validation process fixed Package Manager startup. No global environment settings were changed.
11. Unity 6000.3.18f1 has Windows Mono variations but no installed Windows IL2CPP variation. The already-installed 6000.6.0f1 includes IL2CPP and was used for the separate player check. The original 6000.3 Editor result remains distinct.

## Outstanding gates

1. Finish and inspect every required native target and its dependencies/exports/alignment.
2. Verify relocation, package metadata, schema resources, and invalid/incomplete artifact rejection.
3. Complete the GitHub Actions matrix. The owner authorized pushing `dev`; run [46258980350](https://github.com/icosa-mirror/OpenUSD/actions/runs/46258980350) is validating commit `6e0c00d`. Upstream's Pixar infrastructure workflow is disabled for this fork only; the embedded-profile workflow is separate.
4. Compile and exercise the actual Unity package, including IL2CPP and mobile resource handling.
5. Implement the planned mesh/transform/material conversion layer and its sample round trip.
6. Review release-base policy, public API, notices, deployment minima, and device evidence before preparing a public release candidate.
