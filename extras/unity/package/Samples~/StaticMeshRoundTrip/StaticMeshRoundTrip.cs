// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;
using UnityEngine;

public sealed class StaticMeshRoundTrip : MonoBehaviour
{
    public Shader MaterialShader;
    private GameObject imported;

    private async void Start()
    {
        try
        {
            await UsdUnityRuntime.InitializeAsync();
            using (var stage = UsdStage.Create())
            {
                stage.SetMetrics(1, false);
                stage.DefinePrim("/World", "Xform");
                stage.WriteMesh("/World/Quad", new UsdMeshData
                {
                    Points = new float[] { -0.5f, -0.5f, 0, 0.5f, -0.5f, 0, 0.5f, 0.5f, 0, -0.5f, 0.5f, 0 },
                    FaceCounts = new[] { 4 }, Indices = new[] { 0, 1, 2, 3 },
                    Normals = new float[] { 0, 0, 1 }, NormalInterpolation = UsdInterpolation.Constant,
                    Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 }, UvInterpolation = UsdInterpolation.Vertex
                });
                stage.WriteMaterial("/World/Looks/Blue", new UsdMaterialData { Red = 0.2f, Green = 0.7f, Blue = 1, Alpha = 1, Roughness = 0.5f });
                stage.BindMaterial("/World/Quad", "/World/Looks/Blue");
                imported = UsdSceneConversion.Import(stage, transform, MaterialShader);
            }
            string output = Path.Combine(Application.persistentDataPath, "icosa-mesh-roundtrip.usdz");
            UsdSceneConversion.Export(imported, output);
            Debug.Log($"[IcosaUsdMeshSample] Created a quad and exported {output}");
        }
        catch (Exception error) { Debug.LogException(error); }
    }

    private void OnDestroy()
    {
        if (imported != null) Destroy(imported);
    }
}
