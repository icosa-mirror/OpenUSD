# Implementation and validation record

Updated: 2026-11-29. Development snapshot; no package release has been published.

## Current evidence

| Check | Result | Scope |
|---|---|---|
| Windows x64 oneTBB and core OpenUSD static build | Passed | MSVC 19.44, CMake 4.3.3, Release; local task checkout |
| Windows native wrapper compile/link | Passed | USD and oneTBB embedded into an approximately 18.3 MB DLL |
| Native schema/stage/save/reopen/lifetime/error test | Passed | Windows x64; desktop Linux also passed in CI at `001c21e` |
| Managed binding build | Passed, zero warnings | .NET 8 target; no external package dependencies |
| Managed P/Invoke round trip and UTF-8 | Passed | Windows x64; includes non-ASCII prim and output file names |
| Android ARM64 / x64 | Compile/link and ELF inspection passed in CI | Run `46260014782`, `001c21e`; NDK 27.2.12479018, API 28, shared C++ runtime, 16 KB LOAD alignment; no device run. Latest mesh/USDZ API also compiled/inspected locally for ARM64 |
| Linux x64 | CI native and relocated managed execution passed | Run `46263471785`, `a48689a`; API2 mesh/material/USDZ tests |
| macOS ARM64 | CI native and relocated managed execution passed | Run `46263471785`, `a48689a`; C-only exports and dependency inspection passed |
| macOS Intel / iOS | Awaiting completed builds | Prior Apple configuration and iOS dependency-discovery issues corrected; plain iOS link-check consumer configured without app-bundle defaults |
| Relocated Windows native/managed payload | Passed | Separate directory with copied schema resources; no USD/TBB shared-library dependency |
| Diagnostic UPM package in Unity Editor | Passed | Unity 6000.3.18f1 Windows x64; mesh API2, concave polygon, material subsets, indexed UVs, normals/winding, centimetres/Z-up conversion, static round trip and generated-resource cleanup |
| Windows IL2CPP player build and execution | Passed | Unity 6000.6.0f1, Direct3D11; API2 mesh/material/UV/axis conversion and USDZ export/reopen; exit 0. Separate earlier data-only headless player passed. Not a 6000.3 IL2CPP result |
| Physical Android/iOS devices | Not run | Required before advertising device runtime validation |
| Mesh/data API2 and USDZ | Passed in relocated .NET host | Windows x64; parent transforms, metrics, topology, indexed UVs, uniform normals, material subsets, stale-attribute replacement, USDZ reopen and relative layer references |
| Clean tarball installation | Passed | Fresh Unity 6000.3.18f1 project installed the diagnostic `.tgz`, resolved native importer metadata/resources and passed geometry conversion. Native revision `c08374f`, clean source |
| Invalid artifact rejection | Passed | Missing targets, dirty source, wrong ABI, changed native payload and escaping artifact path rejected; mixed source revisions also rejected during assembly |
| Separate Windows symbols | Passed locally | Debug-enabled dependency/core/wrapper rebuild, native test, linked 290,623,488-byte PDB, manifest hashes and relocated .NET round trip passed. Unix symbol profiles await complete platform results |
| Android ARM64 symbols | Passed locally | Compact-line-info core/dependency/wrapper rebuild, split DWARF checks, and LLVM source lookup of `IcosaUsd_GetAbiVersion` at `icosa_usd.cpp:213`; runtime ELF 23,607,400 bytes, debug file 138,619,328 bytes |
| Unity Android IL2CPP APK build and inspection | Passed | Unity 6000.3.18f1, source `d93b675`; API 28, ARM64, 70 schema resource files plus manifest, matching plugin and NDK C++ runtime build IDs, seven native libraries with 16 KB ELF LOAD alignment. APK 29,155,980 bytes; native files compressed/extracted, so direct-in-APK ZIP alignment does not apply. No device execution |

## Sample measurements

1. Windows x64 Development IL2CPP player, Unity 6000.6.0f1, Direct3D11, one authored triangle with normals/UVs and one literal red material; one execution on this workstation, not a performance benchmark.
2. Resource validation plus native initialization: **230.749 ms**. Initialization through stage creation, mesh import/export and USDZ reopen: **270.125 ms**. These timings start inside `Start`; they exclude Unity process startup and do not isolate operating-system native loader time. Filesystem caches were not controlled.
3. At the end of the sample, Unity's `Profiler.GetTotalAllocatedMemoryLong()` reported **49,921,689 bytes** and `GC.GetTotalMemory(false)` reported **622,592 bytes**. These are process/sample observations, not incremental USD memory costs or operating-system resident memory measurements.
4. Clean-source diagnostic archive containing Windows x64 and Android ARM64: **11,554,259 bytes**. Native Windows DLL: **18,315,264 bytes**; Android ARM64 library: **24,238,576 bytes**. These exclude other platform slices and the application's shared Android C++ runtime.
5. The IL2CPP test used the same API2 implementation before the final commit metadata was embedded (`9c0f782` plus the then-uncommitted mesh implementation); the clean tarball check subsequently used `c08374f`. The all-platform candidate must come from one CI source revision.
6. Separate Windows native-load observation: a fresh PowerShell 7.6.10 / .NET 10.0.15 process loaded the `c08374f` DLL through `NativeLibrary.Load` in **420.586 ms**. Private bytes changed from **28,266,496** to **40,464,384**; working set changed from **79,683,584** to **92,082,176** bytes. This includes host/runtime/loader overhead and native static initialization, with uncontrolled filesystem caches. It is a different host/configuration from the Unity sample and does not measure incremental stage memory or Unity startup.

## Decisions made during implementation

1. Use the recorded fork development snapshot for feasibility, preserving `dev` as the integration branch. Its USD version is 0.27.2; do not label it 26.11.1.
2. Use a new C interface and C# bindings, authored independently of Unity Toolkit. Native handles use validated IDs, UTF-8 text uses caller-owned buffers, and errors do not cross the C ABI as C++ exceptions.
3. Use static monolithic USD and static oneTBB 2021.12.0. Whole-archive linking retains registration objects. The generated static `plugInfo.json` already uses empty native library paths; staging normalizes that invariant.
4. The AArch64 syscall register fix from older Android projects already exists at this source base. Only the still-applicable Bionic environment/file-limit and aligned-allocation changes were added.
5. The installed Unity Android NDK matches the specification's r27c revision. Android target package discovery explicitly searches the target install prefixes outside the NDK sysroot.
6. Use Unity's `BuildPlayerContext.AddAdditionalPathToStreamingAssets` callback, available in Unity 6.0, for player resource inclusion without changing the application's asset files.
7. Android API 26 compilation exposed USD's use of Bionic `glob`/`globfree`, available from API 28. Set the initial Android minimum to API 28 rather than introducing a separate glob implementation. Full NDK-injected debug information exceeded build budgets in the initial spike; the current profile uses compact line tables and stages a split debug file separately from the runtime library.
8. Declare Android's shared C++ runtime explicitly in the wrapper's link interface. Windows NDK paths shortened to a compiler name without `++` do not reliably trigger the driver's implicit C++ runtime link.
9. Unity 6 version-3 native plugin metadata uses a map for platform settings. A real Editor test caught the legacy-list format failing native discovery; the corrected map was verified in the Editor.
10. The sandbox's launch environment omitted Windows `ALLUSERSPROFILE`; setting it from `ProgramData` for the validation process fixed Package Manager startup. No global environment settings were changed.
11. Unity 6000.3.18f1 has Windows Mono variations but no installed Windows IL2CPP variation. The already-installed 6000.6.0f1 includes IL2CPP and was used for the separate player check. The original 6000.3 Editor result remains distinct.
12. API2 adds explicit temporary-directory initialization for mobile USDZ export. Unity supplies its writable cache directory; .NET uses the system temporary directory. The package remains pre-1.0 and does not promise compatibility with API1 previews.
13. Static conversion bakes default-time world transforms and converts metres/Y-up or authored units/Z-up into Unity coordinates. It supports polygon triangulation, normals/UV interpolation, and literal PreviewSurface values. Texture/shader graphs, animation/skinning, instance reconstruction and composition-preserving export remain unsupported.
14. Unity material conversion needs a graphics device in players. The same geometry IL2CPP player passed with Direct3D11 and failed its material-color assertion under NullGfx. The conversion API now reports that requirement explicitly; headless applications can use the mesh/data API.
15. iOS package discovery must include the target install prefixes outside the Apple SDK sysroot, just as Android's must. CI exposed a missed oneTBB config search; the shared cross-compilation search policy now covers both mobile platforms.
16. macOS shared-wrapper exports are explicitly restricted to the C interface derived from its header. Static USD/oneTBB implementation symbols are not intended as a public API. iOS links static archives into the application; coexistence with other USD/oneTBB integrations remains unverified.
17. Resource identity uses sorted portable path strings. Identical CI Linux and local Windows payloads exposed `Path`'s different case-ordering rules; restaging both with the corrected ordering produced resource ID `0b2b43003e892994de3a0240410fa124ed29a171ccb8efdca33bbd4604d96dee`.
18. The iOS CMake smoke target is a plain native link-check executable, with app-bundle defaults disabled. It inherits the static wrapper's whole-archive USD/TBB dependency interface. The actual Unity iOS application uses the package's Xcode build processor.
19. Native symbol artifacts are part of each platform job: Windows PDB, Unix split DWARF, macOS architecture dSYMs, and iOS symbol-bearing static inputs. Symbol manifests pair exact file hashes with the staged native binary; final iOS application dSYMs belong to the consumer's Xcode link. No release signing configuration is introduced.
20. Actual Windows/Linux CI resource comparison also exposed CRLF differences in bundled `.cpp`, `.h`, `.py` and `.txt` code-generation templates. Normalization now includes those text resources; both actual CI payloads restage to the same resource ID.
21. Dependency SDK caching uses complete core/profile inputs, target and hosted-runner image, with no broad fallback keys. Wrapper compilation, inspection and execution checks still run. Cache provenance is recorded in native manifests; cache-hit behavior awaits the next suitable run.
22. The inherited Python-wheel workflow queued an unrelated matrix on each fork push. It is disabled for this fork only, like Pixar's infrastructure workflow. Seven identified push runs from this task were cancelled; the Unity matrix then allocated all eight native targets.

## Outstanding gates

1. Finish and inspect every required native target and its dependencies/exports/alignment.
2. Repeat clean-install checks with the complete CI artifact; the available two-platform diagnostic archive passed installation, relocation, metadata/resource and rejection checks.
3. Complete the GitHub Actions matrix on one source revision. [Run 46267457214](https://github.com/icosa-mirror/OpenUSD/actions/runs/46267457214) builds `d93b675`; Windows, Android ARM64 and iOS device compile/link/symbol checks have passed, with the other targets still running at this update. Successful jobs also saved their dependency SDK caches. Earlier runs established Linux/macOS ARM64 execution and exposed the corrected configuration/resource issues. The inherited Pixar infrastructure and Python-wheel workflows are disabled for this fork only.
4. Android/iOS device execution remains unverified. ADB found no attached devices on this machine; the owner explicitly chose to continue with CI and desktop checks for now. No mobile runtime-support claim follows from compilation.
5. Review release-base policy, public API, notices, deployment minima, and device evidence before preparing a public release candidate. The pinned 0.27.2 development snapshot is retained for the preview; a stable release base is a separate decision.
