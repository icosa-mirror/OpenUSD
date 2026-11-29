using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ToolkitProbeBuild
{
    public static void Build()
    {
        PlayerSettings.companyName = "Icosa";
        PlayerSettings.productName = "ToolkitSdkProbe";
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
        foreach (string path in Directory.GetFiles("Packages/com.unity.usd-toolkit/Runtime/Plugins", "*.cpp", SearchOption.AllDirectories))
        {
            if (AssetImporter.GetAtPath(path.Replace('\\', '/')) is PluginImporter importer)
            {
                importer.SetCompatibleWithAnyPlatform(false);
                importer.SetCompatibleWithEditor(false);
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, false);
                importer.SaveAndReimport();
            }
        }
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var probe = new GameObject("ToolkitSdkProbe").AddComponent<ToolkitProbe>();
        probe.LitShader = Shader.Find("Standard");
        if (probe.LitShader == null) throw new InvalidOperationException("Standard shader missing");
        const string scenePath = "Assets/ToolkitProbe.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        string destination = Path.GetFullPath("../Player/ToolkitSdkProbe.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            target = BuildTarget.StandaloneWindows64,
            locationPathName = destination,
            options = BuildOptions.Development,
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Toolkit SDK probe build: {report.summary.result}");
        Debug.Log($"[ToolkitSdkProbe] BUILD PASS Unity={Application.unityVersion}; IL2CPP; {report.summary.totalSize} bytes");
    }
}
