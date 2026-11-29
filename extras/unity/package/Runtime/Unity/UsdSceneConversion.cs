// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Icosa.OpenUsd.Unity
{
    /// <summary>Static polygon conversion. World transforms are baked into root-local mesh vertices.</summary>
    public static class UsdSceneConversion
    {
        public static GameObject Import(UsdStage stage, Transform parent = null, Shader materialShader = null)
        {
            if (stage == null) throw new ArgumentNullException(nameof(stage));
            RequireMaterialDevice();
            if (materialShader == null)
            {
                if (GraphicsSettings.currentRenderPipeline != null)
                    throw new ArgumentException("Pass the render pipeline's material shader explicitly.", nameof(materialShader));
                materialShader = Shader.Find("Standard");
            }
            if (materialShader == null) throw new InvalidOperationException("An import material shader is required.");
            double units;
            bool zUp;
            stage.GetMetrics(out units, out zUp);
            var basis = CoordinateBasis(units, zUp);
            var root = new GameObject("USD Stage");
            root.transform.SetParent(parent, false);
            var owner = root.AddComponent<UsdImportedResources>();
            try
            {
                foreach (string path in stage.GetPrimPaths())
                {
                    if (stage.GetPrimType(path) != "Mesh") continue;
                    var data = stage.ReadMesh(path);
                    if (!data.Visible || data.FaceCounts.Length == 0) continue;
                    if (data.SubdivisionControlCage)
                        Debug.LogWarning($"[IcosaUsd] {path}: imported subdivision control cage; surface refinement is not implemented.");
                    var mesh = CreateMesh(data, basis);
                    mesh.name = path;
                    owner.Register(mesh);
                    var child = new GameObject(path.Substring(path.LastIndexOf('/') + 1));
                    child.transform.SetParent(root.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = child.AddComponent<MeshRenderer>();
                    var materials = new Material[data.Materials.Length];
                    for (int i = 0; i < materials.Length; i++)
                    {
                        materials[i] = CreateMaterial(data.Materials[i], materialShader, data.DoubleSided);
                        owner.Register(materials[i]);
                    }
                    renderer.sharedMaterials = materials;
                }
                return root;
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(root); else UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
        }

        public static Matrix4x4 CoordinateBasis(double metersPerUnit, bool zUp)
        {
            if (double.IsNaN(metersPerUnit) || double.IsInfinity(metersPerUnit) || metersPerUnit <= 0 ||
                metersPerUnit > float.MaxValue || (float)metersPerUnit == 0)
                throw new InvalidDataException("Stage units cannot be represented by Unity coordinates.");
            float scale = (float)metersPerUnit;
            var basis = Matrix4x4.zero;
            basis.m00 = scale;
            basis.m33 = 1;
            if (zUp) { basis.m12 = scale; basis.m21 = scale; }
            else { basis.m11 = scale; basis.m22 = -scale; }
            return basis;
        }

        /// <summary>Caller owns the returned Mesh. Authored attributes are expanded per face corner.</summary>
        public static Mesh CreateMesh(UsdMeshData data, Matrix4x4 coordinateBasis)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var matrix = Matrix4x4.identity;
            for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++)
                matrix[row, column] = (float)data.WorldTransform[column * 4 + row];
            matrix = coordinateBasis * matrix;
            if (!Finite(matrix.determinant) || matrix.determinant == 0)
                throw new InvalidDataException("Mesh transform is singular or outside Unity's coordinate range.");
            var normalMatrix = matrix.inverse.transpose;
            int corners = data.Indices.Length;
            var vertices = new Vector3[corners];
            var normals = data.Normals.Length == 0 ? null : new Vector3[corners];
            var uvs = data.Uvs.Length == 0 ? null : new Vector2[corners];
            var submeshes = new List<int>[data.Materials.Length];
            for (int i = 0; i < submeshes.Length; i++) submeshes[i] = new List<int>();
            bool reverse = (matrix.determinant < 0) ^ data.LeftHanded;
            int corner = 0;
            for (int face = 0; face < data.FaceCounts.Length; face++)
            {
                int count = data.FaceCounts[face];
                if (count < 3) throw new InvalidDataException("Faces need at least three corners.");
                for (int local = 0; local < count; local++)
                {
                    int index = corner + local;
                    int point = data.Indices[index];
                    vertices[index] = matrix.MultiplyPoint3x4(Vector3At(data.Points, point));
                    if (!Finite(vertices[index].x) || !Finite(vertices[index].y) || !Finite(vertices[index].z))
                        throw new InvalidDataException("Mesh contains non-finite Unity positions.");
                    if (normals != null)
                        normals[index] = normalMatrix.MultiplyVector(Vector3At(data.Normals,
                            AttributeIndex(data.NormalInterpolation, face, point, index))).normalized;
                    if (uvs != null)
                    {
                        int uv = AttributeIndex(data.UvInterpolation, face, point, index) * 2;
                        uvs[index] = new Vector2(data.Uvs[uv], data.Uvs[uv + 1]);
                    }
                }
                var triangles = PolygonTriangulation.Triangulate(vertices, corner, count);
                int material = data.FaceMaterials[face];
                if (material < 0 || material >= submeshes.Length) throw new InvalidDataException("Invalid face material slot.");
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    submeshes[material].Add(triangles[i]);
                    submeshes[material].Add(triangles[i + (reverse ? 2 : 1)]);
                    submeshes[material].Add(triangles[i + (reverse ? 1 : 2)]);
                }
                corner += count;
            }
            var mesh = new Mesh { indexFormat = corners > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            try
            {
                mesh.vertices = vertices;
                if (uvs != null) mesh.uv = uvs;
                mesh.subMeshCount = submeshes.Length;
                for (int i = 0; i < submeshes.Length; i++) mesh.SetTriangles(submeshes[i], i, false);
                if (normals != null) mesh.normals = normals; else mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                if (uvs != null) mesh.RecalculateTangents();
                return mesh;
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh);
                throw;
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static void RequireMaterialDevice()
        {
            if (!Application.isEditor && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new NotSupportedException("Unity material conversion requires a graphics device. Headless data consumers can use UsdStage.ReadMesh/WriteMesh.");
        }
        private static Vector3 Vector3At(float[] values, int index) => new Vector3(values[index * 3], values[index * 3 + 1], values[index * 3 + 2]);
        private static int AttributeIndex(UsdInterpolation interpolation, int face, int point, int corner)
        {
            switch (interpolation)
            {
                case UsdInterpolation.Constant: return 0;
                case UsdInterpolation.Uniform: return face;
                case UsdInterpolation.Vertex: return point;
                case UsdInterpolation.FaceVarying: return corner;
                default: throw new InvalidDataException("Unsupported mesh attribute interpolation.");
            }
        }

        private static Material CreateMaterial(UsdMaterialData source, Shader shader, bool doubleSided)
        {
            var material = new Material(shader) { name = "USD Preview Surface" };
            var color = new Color(source.Red, source.Green, source.Blue, source.Alpha);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", source.Metallic);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 1 - source.Roughness);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 1 - source.Roughness);
            if (doubleSided && material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Off);
            if (source.UnsupportedFeatures != 0 || source.Alpha < 1 || (doubleSided && !material.HasProperty("_Cull")))
                Debug.LogWarning("[IcosaUsd] Material conversion uses literal PreviewSurface values; connected shaders, transparency states, or unsupported double-sided shader states need a custom material adapter.");
            return material;
        }

        /// <summary>Export visible triangle MeshFilters as a flat, metre/Y-up static stage. Hierarchy transforms are baked.</summary>
        public static void Export(GameObject root, string path)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            RequireMaterialDevice();
            using (var stage = UsdStage.Create())
            {
                stage.SetMetrics(1, false);
                stage.DefinePrim("/World", "Xform");
                var basis = CoordinateBasis(1, false);
                int ordinal = 0;
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>())
                {
                    var mesh = filter.sharedMesh;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (mesh == null || renderer == null || !renderer.enabled || mesh.vertexCount == 0) continue;
                    if (!mesh.isReadable) throw new InvalidOperationException($"Mesh {mesh.name} must be readable for export.");
                    string primPath = $"/World/Mesh_{ordinal++}";
                    var transform = basis * filter.transform.localToWorldMatrix;
                    var normalTransform = transform.inverse.transpose;
                    bool reverse = transform.determinant < 0;
                    var vertices = mesh.vertices;
                    var sourceNormals = mesh.normals;
                    var sourceUvs = mesh.uv;
                    var points = new float[vertices.Length * 3];
                    var normals = sourceNormals.Length == vertices.Length ? new float[vertices.Length * 3] : null;
                    var uvs = sourceUvs.Length == vertices.Length ? new float[vertices.Length * 2] : null;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        var point = transform.MultiplyPoint3x4(vertices[i]);
                        points[i * 3] = point.x; points[i * 3 + 1] = point.y; points[i * 3 + 2] = point.z;
                        if (normals != null)
                        {
                            var normal = normalTransform.MultiplyVector(sourceNormals[i]).normalized;
                            normals[i * 3] = normal.x; normals[i * 3 + 1] = normal.y; normals[i * 3 + 2] = normal.z;
                        }
                        if (uvs != null) { uvs[i * 2] = sourceUvs[i].x; uvs[i * 2 + 1] = sourceUvs[i].y; }
                    }
                    var indices = new List<int>();
                    var counts = new List<int>();
                    var faceGroups = new List<int>[mesh.subMeshCount];
                    for (int slot = 0; slot < mesh.subMeshCount; slot++)
                    {
                        if (mesh.GetTopology(slot) != MeshTopology.Triangles) throw new NotSupportedException("Static export supports triangle submeshes.");
                        var triangles = mesh.GetTriangles(slot);
                        faceGroups[slot] = new List<int>();
                        for (int i = 0; i < triangles.Length; i += 3)
                        {
                            faceGroups[slot].Add(counts.Count);
                            counts.Add(3);
                            indices.Add(triangles[i]); indices.Add(triangles[i + (reverse ? 2 : 1)]); indices.Add(triangles[i + (reverse ? 1 : 2)]);
                        }
                    }
                    if (counts.Count == 0) continue;
                    stage.WriteMesh(primPath, new UsdMeshData
                    {
                        Points = points, FaceCounts = counts.ToArray(), Indices = indices.ToArray(), Normals = normals, Uvs = uvs,
                        NormalInterpolation = normals == null ? UsdInterpolation.None : UsdInterpolation.Vertex,
                        UvInterpolation = uvs == null ? UsdInterpolation.None : UsdInterpolation.Vertex
                    });
                    var materials = renderer.sharedMaterials;
                    bool boundDefaultMaterial = false;
                    for (int slot = 0; slot < faceGroups.Length; slot++)
                    {
                        if (faceGroups[slot].Count == 0) continue;
                        Material material = slot < materials.Length ? materials[slot] : null;
                        Color color = material == null ? Color.gray : material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.HasProperty("_Color") ? material.color : Color.gray;
                        float smoothness = material == null ? 0.5f : material.HasProperty("_Smoothness") ? material.GetFloat("_Smoothness") : material.HasProperty("_Glossiness") ? material.GetFloat("_Glossiness") : 0.5f;
                        string materialPath = $"/World/Looks/Material_{ordinal}_{slot}";
                        stage.WriteMaterial(materialPath, new UsdMaterialData
                        {
                            Red = color.r, Green = color.g, Blue = color.b, Alpha = color.a,
                            Metallic = material != null && material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0,
                            Roughness = 1 - smoothness
                        });
                        if (!boundDefaultMaterial)
                        {
                            stage.BindMaterial(primPath, materialPath);
                            boundDefaultMaterial = true;
                        }
                        stage.BindMaterial(primPath, materialPath, faceGroups[slot].ToArray());
                    }
                }
                stage.Export(path);
            }
        }
    }
}
