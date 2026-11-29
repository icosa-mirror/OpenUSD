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
    {
        string[] args = Environment.GetCommandLineArgs();
        int outputIndex = Array.IndexOf(args, "-buildOutput");
        if (outputIndex < 0 || outputIndex + 1 >= args.Length)
            throw new BuildFailedException("Pass a player output path through Unity CLI --output-path.");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("Icosa USD player smoke").AddComponent<IcosaUsdPlayerSmoke>();
        const string scenePath = "Assets/IcosaUsdSmoke.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            target = BuildTarget.StandaloneWindows64,
            locationPathName = args[outputIndex + 1],
            options = BuildOptions.Development
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Icosa USD IL2CPP build failed: {report.summary.result}");
        Debug.Log($"[IcosaUsdUnitySmoke] IL2CPP BUILD PASS: {Application.unityVersion}; {report.summary.totalSize} bytes");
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
            Debug.Log($"[IcosaUsdUnitySmoke] PASS: {Application.unityVersion}; {UsdRuntime.BuildInfo}");
        }
        catch (Exception error)
        {
            Debug.LogError($"[IcosaUsdUnitySmoke] FAIL: {error}");
            foreach (var importer in PluginImporter.GetAllImporters())
            {
                if (!importer.assetPath.EndsWith("IcosaUsd.dll", StringComparison.Ordinal)) continue;
                Debug.Log($"[IcosaUsdUnitySmoke] Plugin {importer.assetPath}; editor={importer.GetCompatibleWithEditor()}; CPU={importer.GetEditorData("CPU")}; OS={importer.GetEditorData("OS")}");
#if UNITY_EDITOR_WIN
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UsdUnityRuntime).Assembly);
                string path = Path.Combine(package.resolvedPath, "Runtime/Plugins/Windows/x86_64/IcosaUsd.dll");
                IntPtr module = LoadLibraryEx(path, IntPtr.Zero, 0x1100);
                Debug.Log($"[IcosaUsdUnitySmoke] Native loader handle={module}; Win32 error={Marshal.GetLastWin32Error()}");
                if (module != IntPtr.Zero) FreeLibrary(module);
#endif
            }
            EditorApplication.Exit(1);
        }
    }
}
