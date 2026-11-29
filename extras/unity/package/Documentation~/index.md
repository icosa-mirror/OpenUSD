# Icosa OpenUSD

Icosa OpenUSD provides a native OpenUSD plugin, a small C# stage/data API, and a separate Unity static-mesh conversion layer. This is a preview API. Consult the package's `build-manifest.json` and the repository validation record for the exact source and tested targets.

## 1. Install and initialize

1. Install an assembled `org.icosa.openusd-*.tgz` through Package Manager's **Add package from tarball** command. A source checkout without generated native plugins/resources is not an installable binary package.
2. Import **Minimal Stage** or **Static Mesh Round Trip** from the package's Samples section.
3. Call `await UsdUnityRuntime.InitializeAsync()` on Unity's main thread before accessing stages. This registers schema resources, checks the native ABI, and supplies the application's writable temporary directory.
4. Keep one package/native version loaded for the lifetime of the process. Restart the Editor after replacing a loaded native plugin. Disposing a stage does not unload USD's process-wide registries.

The build processor includes required resources as additional StreamingAssets without writing to the application's `Assets` tree. Android extracts checksummed resources to persistent storage before native initialization. No environment-variable setup is required for a built player.

## 2. Read a stage

```csharp
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;

await UsdUnityRuntime.InitializeAsync();
using (var stage = UsdStage.Open(pathOnTheFileSystem))
{
    foreach (string primPath in stage.GetPrimPaths())
        UnityEngine.Debug.Log($"{primPath}: {stage.GetPrimType(primPath)}");

    UsdMeshData mesh = stage.ReadMesh("/World/MyMesh");
    // Arrays belong to C#. They remain valid after the stage is disposed.
}
```

1. File paths must refer to files USD can access through its resolver. Files inside Android's APK `StreamingAssets` are URLs rather than filesystem paths; copy application USD assets to an accessible directory before opening them. The package's initializer handles its own schema resources, not arbitrary application assets.
2. Standard `.usd`, `.usda`, `.usdc`, and `.usdz` loading uses OpenUSD's file formats. Relative layer references are resolved by USD.
3. Operations are synchronous. Opening/composing a large stage and converting its meshes can block the calling thread. Avoid per-frame reimporting; asynchronous stage ownership/cancellation is not part of this preview.
4. `ReadMesh` returns object-space points, topology, expanded indexed `st` values, authored normals, per-face material indices, literal PreviewSurface values, and a USD world matrix. Attribute interpolation remains explicit.
5. Mesh arrays are validated against interpolation counts. Unsupported hole topology is reported rather than filled silently. Subdivision meshes are exposed as their control cages.

## 3. Convert Unity meshes

```csharp
await UsdUnityRuntime.InitializeAsync();
GameObject imported;
using (var stage = UsdStage.Open(inputPath))
{
    imported = UsdSceneConversion.Import(stage, materialShader: myPipelineShader);
}
UsdSceneConversion.Export(imported, outputPath);
```

1. Supply a compatible material shader for URP, HDRP, or a custom pipeline. Built-in rendering defaults to `Standard`. Keep the shader referenced by an asset/scene in player builds so stripping does not remove it.
2. The convenience importer creates render materials and requires an active graphics device in a player. For a headless data-only consumer use `UsdStage.ReadMesh`, `WriteMesh`, and `WriteMaterial`; those do not require Unity materials.
3. Import converts the stage's metres-per-unit and Y/Z up-axis to Unity coordinates, corrects handedness/winding, and bakes hierarchy/world transforms into mesh vertices relative to the imported root. The root can then be placed under an application transform.
4. Polygon faces are triangulated with ear clipping, including concave faces. Constant, uniform, vertex/varying, and face-varying normals/UVs are expanded per corner, preserving seams. Missing normals are recalculated. Invalid or degenerate polygons fail explicitly.
5. Material subsets become Unity submeshes. Literal PreviewSurface diffuse color, opacity, metallic and roughness are exposed; connected shader graphs and texture evaluation are not implemented. Automatic transparency render-state conversion is not implemented. Double-sided rendering requires a shader exposing the supported culling property. Unsupported cases produce a message when encountered.
6. The imported root owns only the meshes/materials the importer allocated. Destroying it disposes those objects, including in the Editor. Clone any resources that must outlive that root. This runtime importer is not an asset/prefab authoring workflow.
7. Export reads visible, active, readable triangle `MeshFilter` objects and their `MeshRenderer` material slots. It writes a flat metre/Y-up stage, baking Unity world transforms. It preserves the static surface and supported literal material values; original USD composition, hierarchy, polygon boundaries, instancing, and animation are not retained by this convenience export.
8. Skinned meshes, instance proxies, subdivision refinement, animation playback, and arbitrary primvars are outside the initial conversion layer. Native C++ OpenUSD remains available in the source fork for applications needing a broader interface.

## 4. Author and export data

```csharp
using (var stage = UsdStage.Create())
{
    stage.SetMetrics(1, zUp: false);
    stage.DefinePrim("/World", "Xform");
    stage.WriteMesh("/World/Mesh", meshData);
    stage.WriteMaterial("/Looks/Red", new UsdMaterialData
    {
        Red = 1, Alpha = 1, Roughness = 0.5f
    });
    stage.BindMaterial("/World/Mesh", "/Looks/Red");
    stage.Export(outputPath);
}
```

1. `WriteMesh` writes polygon object-space data. Its input world-matrix field is snapshot metadata; apply an authored matrix explicitly with `SetTransform`. `SetTransform` replaces the prim's xform operation order with one default-time USD row-major matrix.
2. `BindMaterial` with no face list binds the whole prim; passing face indices authors a material subset.
3. `Export` writes a flattened snapshot, not a composition-preserving save. `.usdz` uses OpenUSD's own packager, a private temporary layer, and the caller-supplied writable cache directory. Source layers are not edited in-place by packaging.
4. Explicitly dispose every stage. Handles are checked, exceptions are translated into `UsdException`, and native allocations are copied into managed arrays before returning from `ReadMesh`.

## 5. Platform and version records

| Target | Initial binary target |
|---|---|
| Windows | x86_64 DLL |
| Linux | x86_64 shared library; runtime requirements follow the Ubuntu build baseline |
| macOS | Intel and Apple Silicon slices, assembled as a universal library |
| iOS | arm64 device static libraries, linked through `__Internal` |
| Android | arm64-v8a, API 28+, NDK r27c, shared C++ runtime supplied by the Unity application |

1. This table describes the intended package matrix. The artifact's validation record distinguishes compilation, native execution, Unity Editor, IL2CPP, simulator, and physical-device results. Do not infer device execution from a successful cross-compile.
2. The foundational package targets Unity 6.0 APIs. Exact Editor/player versions actually exercised are recorded separately; an API target is not proof of testing every Unity patch.
3. New wrapper code is Apache-2.0. OpenUSD and bundled dependencies retain their own licenses and notices included in the package.

## 6. Preview API compatibility

1. Install native libraries, managed assemblies and resources from one assembled artifact. The native ABI is currently **2**; managed initialization rejects a different ABI before calling operational entry points. This preview intentionally breaks the earlier ABI1 initialization signature to supply a mobile-safe temporary directory.
2. Native names use `IcosaUsd_`, managed bindings use `Icosa.OpenUsd`, and the UPM identifier is `org.icosa.openusd`. C++/USD types are kept behind the C interface. Interface/structure layout changes require an ABI revision; the package remains pre-1.0 while this interface evolves.
3. Stages and native snapshots have explicit ownership. `UsdStage.Dispose()` closes a stage; `ReadMesh` returns independent managed arrays and closes its temporary native snapshot. Exported Unity objects retain their generated meshes/materials until their owning root is destroyed.
4. Native operations are serialized; errors belong to the calling thread. Unity object conversion and initialization must run on Unity's main thread. Resource initialization is asynchronous; stage composition and conversion are synchronous.
5. Preview support covers static polygon data at the selected/default time and literal material values. Native USD composition resolves references during stage loading, but Unity export flattens the resulting scene. Complex shading, textures, instances, animation and skinning need future dedicated adapters.

## 7. Native crash symbols

1. Keep the `unity-symbols-<target>` CI artifacts from the package's build run. Their file hashes and matching native-binary hashes are recorded under each target in `build-manifest.json`.
2. Windows supplies a PDB; Linux/Android supply split DWARF files; macOS supplies a dSYM for each architecture. Use symbols from the same source/run as the loaded plugin. Unix builds retain compact line information rather than full local-variable/type information.
3. iOS uses static inputs with DWARF information retained in the archives. Generate and keep your application/UnityFramework dSYMs during the final Xcode link; static inputs do not have the final application's addresses or UUID.
