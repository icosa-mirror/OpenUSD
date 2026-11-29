// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;
using UnityEngine;

public sealed class IcosaUsdPlayerSmoke : MonoBehaviour
{
    public Shader MaterialShader;
    private async void Start()
    {
        try
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            await UsdUnityRuntime.InitializeAsync();
            double initializationMs = timer.Elapsed.TotalMilliseconds;
            string output = Path.Combine(Application.persistentDataPath, "icosa-player-smoke-é.usdc");
            using (var stage = UsdStage.Create())
            {
                stage.SetMetrics(0.01, true);
                stage.DefinePrim("/Player", "Xform");
                stage.SetTransform("/Player", new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 100, 200, 300, 1 });
                stage.WriteMesh("/Player/Mesh", new UsdMeshData
                {
                    Points = new float[] { 0, 0, 0, 100, 0, 0, 0, 100, 0 },
                    FaceCounts = new[] { 3 }, Indices = new[] { 0, 1, 2 },
                    Normals = new float[] { 0, 0, 1 }, NormalInterpolation = UsdInterpolation.Constant,
                    Uvs = new float[] { 0, 0, 1, 0, 0, 1 }, UvInterpolation = UsdInterpolation.Vertex
                });
                stage.WriteMaterial("/Player/Looks/Red", new UsdMaterialData { Red = 1, Alpha = 1, Roughness = 0.5f });
                stage.BindMaterial("/Player/Mesh", "/Player/Looks/Red");
                stage.Export(output);
                var imported = UsdSceneConversion.Import(stage, materialShader: MaterialShader);
                var mesh = imported.GetComponentInChildren<MeshFilter>().sharedMesh;
                if ((mesh.bounds.min - new Vector3(1, 3, 2)).sqrMagnitude > 1e-8f || mesh.normals[0].y < 0.99f)
                    throw new Exception("Player mesh axis/unit/normal conversion failed.");
                string geometryOutput = Path.Combine(Application.persistentDataPath, "icosa-player-geometry.usdz");
                UsdSceneConversion.Export(imported, geometryOutput);
                using (var geometry = UsdStage.Open(geometryOutput))
                {
                    var roundtrip = geometry.ReadMesh("/World/Mesh_0");
                    if (roundtrip.Materials[0].Red != 1 || roundtrip.Uvs.Length != 6)
                        throw new Exception($"Player geometry/material/UV round trip failed: materials={roundtrip.Materials.Length}, red={roundtrip.Materials[0].Red}, uvs={roundtrip.Uvs.Length}, shader={MaterialShader?.name}.");
                }
                Destroy(imported);
            }
            using (var stage = UsdStage.Open(output))
                if (stage.GetPrimType("/Player") != "Xform") throw new Exception("Player schema round trip failed.");
            Debug.Log($"[IcosaUsdPlayerSmoke] METRICS: initializationMs={initializationMs:F3}, totalMs={timer.Elapsed.TotalMilliseconds:F3}, unityAllocatedBytes={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}, managedBytes={GC.GetTotalMemory(false)}, graphics={SystemInfo.graphicsDeviceType}");
            Debug.Log($"[IcosaUsdPlayerSmoke] PASS: {Application.unityVersion}; {UsdRuntime.BuildInfo}");
            Application.Quit(0);
        }
        catch (Exception error)
        {
            Debug.LogError($"[IcosaUsdPlayerSmoke] FAIL: {error}");
            Application.Quit(1);
        }
    }
}
