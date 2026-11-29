using System;
using System.IO;
using Unity.USDToolkit;
using UnityEngine;

public sealed class ToolkitProbe : MonoBehaviour
{
    public Shader LitShader;
    private const string Prefix = "[ToolkitSdkProbe]";

    private void Start()
    {
        try
        {
            string output = Path.Combine(Application.persistentDataPath, "ToolkitSdkProbe");
            Directory.CreateDirectory(output);
            var source = new GameObject("TexturedQuad");
            var mesh = new Mesh { name = "ProbeQuad" };
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0),
                                    new Vector3(1, 1, 0), new Vector3(0, 1, 0) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.RecalculateNormals();
            source.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(LitShader != null ? LitShader : Shader.Find("Standard"));
            material.name = "ProbePbr";
            material.color = Color.white;
            material.SetFloat("_Metallic", 0.35f);
            material.SetFloat("_Glossiness", 0.7f);
            material.SetTexture("_MainTex", MakeTexture("Albedo", Color.red, false, true));
            material.SetTexture("_BumpMap", MakeTexture("Normal", new Color(0.5f, 0.5f, 1f, 0.5f), true));
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_MetallicGlossMap", MakeTexture("Metallic", new Color(0.35f, 0, 0, 0.7f), true));
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetTexture("_EmissionMap", MakeTexture("Emission", new Color(0.1f, 0.2f, 0.4f), false));
            material.SetColor("_EmissionColor", Color.white);
            material.EnableKeyword("_EMISSION");
            source.AddComponent<MeshRenderer>().sharedMaterial = material;

            int imports = 0;
            foreach (string extension in new[] { "usda", "usdc", "usdz" })
            {
                string path = Path.Combine(output, $"textured.{extension}");
                UsdExporter.ExportGameObject(source, path, new UsdExportOptions { ExportTextures = true });
                Require(File.Exists(path) && new FileInfo(path).Length > 0, $"missing export {extension}");
                foreach (bool compressed in new[] { false, true })
                {
                    UsdImportResult result = UsdImporter.Import(path, new UsdImportOptions
                    {
                        CompressTextures = compressed,
                        KeepTexturesReadable = true,
                        ImportPhysics = false,
                        ImportAnimation = false,
                        ImportSkinning = false,
                    });
                    Require(result.MeshCount == 1 && result.TriangleCount == 2,
                            $"geometry {extension}: meshes={result.MeshCount}; triangles={result.TriangleCount}");
                    var renderer = result.RootObject.GetComponentInChildren<MeshRenderer>();
                    Require(renderer != null && renderer.sharedMaterial != null, $"missing material {extension}");
                    Material imported = renderer.sharedMaterial;
                    var albedo = imported.GetTexture("_MainTex") as Texture2D;
                    Require(albedo != null && albedo.width == 8 && albedo.height == 8, $"missing albedo {extension}");
                    Color red = albedo.GetPixel(0, 0);
                    Require(red.r > 0.8f && red.g < 0.2f && red.b < 0.2f,
                            $"albedo pixel {extension}: {red}");
                    Require(imported.GetTexture("_BumpMap") != null, $"missing normal map {extension}");
                    Require(imported.GetTexture("_MetallicGlossMap") != null, $"missing metallic map {extension}");
                    Require(imported.GetTexture("_EmissionMap") != null, $"missing emission map {extension}");
                    var importedMesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    Require(importedMesh.uv.Length == importedMesh.vertexCount, $"missing UVs {extension}");
                    Debug.Log($"{Prefix} PASS {extension}; compressed={compressed}; albedo={albedo.format}; " +
                              $"mesh={result.MeshCount}; materials={result.MaterialCount}; four texture slots present");
                    imports++;
                    Destroy(result.RootObject);
                }
            }
            string summary = $"{Prefix} ALL PASS; Unity={Application.unityVersion}; " +
                             $"graphics={SystemInfo.graphicsDeviceType}; imports={imports}; output={output}";
            File.WriteAllText(Path.Combine(output, "result.txt"), summary);
            Debug.Log(summary);
            Application.Quit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError($"{Prefix} FAIL {exception}");
            Application.Quit(1);
        }
    }

    private static Texture2D MakeTexture(string name, Color fill, bool linear, bool pattern = false)
    {
        var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false, linear) { name = name };
        var pixels = new Color[64];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                pixels[y * 8 + x] = pattern
                    ? (y < 4 ? (x < 4 ? Color.red : Color.green) : (x < 4 ? Color.blue : Color.white))
                    : fill;
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
