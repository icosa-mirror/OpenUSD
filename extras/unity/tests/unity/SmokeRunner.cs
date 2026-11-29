// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class IcosaUsdUnitySmoke
{
    public static void BuildWindowsIl2Cpp()
        => BuildIl2Cpp(BuildTarget.StandaloneWindows64, NamedBuildTarget.Standalone);

    public static void BuildAndroidIl2Cpp()
    {
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "org.icosa.openusd.smoke");
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel28;
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.useCustomKeystore = false;
        EditorUserBuildSettings.buildAppBundle = false;
        BuildIl2Cpp(BuildTarget.Android, NamedBuildTarget.Android);
    }

    private static void BuildIl2Cpp(BuildTarget target, NamedBuildTarget namedTarget)
    {
        string[] args = Environment.GetCommandLineArgs();
        int outputIndex = Array.IndexOf(args, "-buildOutput");
        if (outputIndex < 0 || outputIndex + 1 >= args.Length)
            throw new BuildFailedException("Pass a player output path through Unity CLI --output-path.");
        PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.IL2CPP);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var playerSmoke = new GameObject("Icosa USD player smoke").AddComponent<IcosaUsdPlayerSmoke>();
        playerSmoke.MaterialShader = Shader.Find("Standard");
        const string scenePath = "Assets/IcosaUsdSmoke.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            target = target,
            locationPathName = args[outputIndex + 1],
            options = BuildOptions.Development
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Icosa USD IL2CPP build failed: {report.summary.result}");
        Debug.Log($"[IcosaUsdUnitySmoke] IL2CPP BUILD PASS: {Application.unityVersion}; {target}; {report.summary.totalSize} bytes");
    }

#if UNITY_EDITOR_WIN
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);
#endif
    public static void Run()
    {
        try
        {
            // Editor resources are regular files; initialization completes synchronously here.
            UsdUnityRuntime.InitializeAsync().GetAwaiter().GetResult();
            string output = Path.Combine(Application.temporaryCachePath, "icosa-unity-smoke-é.usdc");
            using (var stage = UsdStage.Create())
            {
                stage.DefinePrim("/Unity", "Xform");
                stage.Export(output);
            }
            using (var stage = UsdStage.Open(output))
                if (stage.GetPrimType("/Unity") != "Xform") throw new Exception("Schema round trip failed.");
            GeometryRoundTrip();
            Debug.Log($"[IcosaUsdUnitySmoke] PASS: {Application.unityVersion}; {UsdRuntime.BuildInfo}");
        }
        catch (Exception error)
        {
            Debug.LogError($"[IcosaUsdUnitySmoke] FAIL: {error}");
            foreach (var importer in PluginImporter.GetAllImporters())
            {
                if (!(error is DllNotFoundException) && !(error is EntryPointNotFoundException)) break;
                if (!importer.assetPath.EndsWith("IcosaUsd.dll", StringComparison.Ordinal)) continue;
                Debug.Log($"[IcosaUsdUnitySmoke] Plugin {importer.assetPath}; editor={importer.GetCompatibleWithEditor()}; CPU={importer.GetEditorData("CPU")}; OS={importer.GetEditorData("OS")}");
#if UNITY_EDITOR_WIN
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UsdUnityRuntime).Assembly);
                string path = Path.Combine(package.resolvedPath, "Runtime/Plugins/Windows/x86_64/IcosaUsd.dll");
                IntPtr module = LoadLibraryEx(path, IntPtr.Zero, 0x1100);
                Debug.Log($"[IcosaUsdUnitySmoke] Native loader handle={module}; Win32 error={(module == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0)}");
                if (module != IntPtr.Zero) FreeLibrary(module);
#endif
            }
            EditorApplication.Exit(1);
        }
    }

    private static void GeometryRoundTrip()
    {
        string output = Path.Combine(Application.temporaryCachePath, "icosa-geometry-roundtrip.usdc");
        GameObject imported;
        using (var stage = UsdStage.Open(Path.Combine(Application.dataPath, "IcosaUsdGeometry.usda")))
            imported = UsdSceneConversion.Import(stage);
        var originalMesh = imported.GetComponentInChildren<MeshFilter>().sharedMesh;
        try
        {
            CheckGeometry(imported);
            if (originalMesh.vertexCount != 8 || originalMesh.uv[3] != new Vector2(0.5f, 0.25f))
                throw new Exception("Indexed face-varying UVs were not expanded correctly.");
            UsdSceneConversion.Export(imported, output);
            using (var stage = UsdStage.Open(output))
            {
                var roundtrip = UsdSceneConversion.Import(stage);
                try { CheckGeometry(roundtrip); }
                finally { UnityEngine.Object.DestroyImmediate(roundtrip); }
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(imported); }
        if (originalMesh != null) throw new Exception("Importer-owned mesh was not disposed with its root.");
        Debug.Log("[IcosaUsdUnitySmoke] GEOMETRY PASS: concave polygon, material subsets, indexed UVs, normals, winding, centimetres/Z-up and static round trip");
    }

    private static void CheckGeometry(GameObject root)
    {
        var filter = root.GetComponentInChildren<MeshFilter>();
        var mesh = filter.sharedMesh;
        if ((mesh.bounds.min - new Vector3(0.5f, 3, 2)).sqrMagnitude > 1e-8f ||
            (mesh.bounds.max - new Vector3(2, 3, 3)).sqrMagnitude > 1e-8f)
            throw new Exception("Stage units, up-axis or hierarchy transforms were not converted correctly.");
        var positions = mesh.vertices;
        var normals = mesh.normals;
        var materials = filter.GetComponent<MeshRenderer>().sharedMaterials;
        float redArea = 0, blueArea = 0;
        int triangleCount = 0;
        for (int slot = 0; slot < mesh.subMeshCount; slot++)
        {
            var triangles = mesh.GetTriangles(slot);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var cross = Vector3.Cross(positions[triangles[i + 1]] - positions[triangles[i]], positions[triangles[i + 2]] - positions[triangles[i]]);
                if (Vector3.Dot(cross.normalized, normals[triangles[i]]) < 0.999f)
                    throw new Exception("Converted winding and authored normals disagree.");
                float area = cross.magnitude * 0.5f;
                if (materials[slot].color.r > 0.9f) redArea += area;
                else if (materials[slot].color.b > 0.9f) blueArea += area;
                else throw new Exception("Unexpected material assignment.");
                triangleCount++;
            }
        }
        if (triangleCount != 4 || Mathf.Abs(redArea - 0.625f) > 1e-5f || Mathf.Abs(blueArea - 0.25f) > 1e-5f)
            throw new Exception("Concave triangulation or per-face material assignment changed the surface.");
    }
}
