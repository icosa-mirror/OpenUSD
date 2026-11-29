// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Icosa.OpenUsd;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 2) return 2;
        UsdRuntime.Initialize(args[0]);
        Console.WriteLine($"[IcosaUsdManagedSmoke] {UsdRuntime.BuildInfo}");
        using (var stage = UsdStage.Create())
        {
            stage.DefinePrim("/World", "Xform");
            stage.DefinePrim("/World/Unicode_é", "Xform");
            if (stage.GetPrimType("/World") != "Xform" || stage.GetPrimPaths().Length != 2) return 1;
            stage.Export(args[1]);
        }
        var reopened = UsdStage.Open(args[1]);
        if (reopened.GetPrimType("/World/Unicode_é") != "Xform") return 1;
        reopened.Dispose();
        reopened.Dispose();
        try { reopened.GetPrimPaths(); return 1; }
        catch (ObjectDisposedException) { }
        try { UsdStage.Open(Path.Combine(Path.GetDirectoryName(args[1]), "nonexistent.usda")); return 1; }
        catch (UsdException) { }
        using (var source = UsdStage.Open(Path.Combine(AppContext.BaseDirectory, "geometry.usda")))
        {
            double units;
            bool zUp;
            source.GetMetrics(out units, out zUp);
            var mesh = source.ReadMesh("/World/Polygon");
            if (Math.Abs(units - 0.01) > 1e-10 || !zUp || mesh.Points.Length != 18 ||
                mesh.FaceCounts.Length != 2 || mesh.Uvs.Length != 16 || mesh.Normals.Length != 6 ||
                mesh.NormalInterpolation != UsdInterpolation.Uniform || mesh.UvInterpolation != UsdInterpolation.FaceVarying ||
                mesh.FaceMaterials[0] != 0 || mesh.FaceMaterials[1] != 1 || mesh.Materials[0].Red != 1 ||
                mesh.Materials[1].Blue != 1 || mesh.WorldTransform[12] != 100 || mesh.WorldTransform[14] != 300)
                throw new Exception("Mesh attributes, material subsets, stage metrics or parent transform were not preserved.");
            using (var output = UsdStage.Create())
            {
                output.SetMetrics(units, zUp);
                output.WriteMesh("/Mesh", mesh);
                output.SetTransform("/Mesh", mesh.WorldTransform);
                output.WriteMaterial("/Looks/Red", mesh.Materials[0]);
                output.WriteMaterial("/Looks/Blue", mesh.Materials[1]);
                output.BindMaterial("/Mesh", "/Looks/Red");
                output.BindMaterial("/Mesh", "/Looks/Blue", new[] { 1 });
                var roundtrip = output.ReadMesh("/Mesh");
                if (roundtrip.Points.Length != mesh.Points.Length || roundtrip.Uvs[7] != mesh.Uvs[7] ||
                    roundtrip.FaceMaterials[1] != 1 || roundtrip.Materials[1].Blue != 1 || roundtrip.WorldTransform[13] != 200)
                    throw new Exception("Authored mesh/material round trip failed.");
                output.WriteMesh("/Mesh", new UsdMeshData { Points = mesh.Points, FaceCounts = mesh.FaceCounts, Indices = mesh.Indices });
                var cleared = output.ReadMesh("/Mesh");
                if (cleared.Normals.Length != 0 || cleared.Uvs.Length != 0)
                    throw new Exception("Replacing mesh data retained stale attributes.");
                string packagePath = Path.ChangeExtension(args[1], ".usdz");
                output.Export(packagePath);
                using (var package = UsdStage.Open(packagePath))
                    if (package.GetPrimType("/Mesh") != "Mesh") throw new Exception("USDZ package could not be reopened.");
            }
        }
        using (var referenced = UsdStage.Open(Path.Combine(AppContext.BaseDirectory, "reference.usda")))
            if (referenced.ReadMesh("/Referenced/Polygon").WorldTransform[12] != 100)
                throw new Exception("Relative layer references were not resolved.");
        Console.WriteLine("[IcosaUsdManagedSmoke] UTF-8, schemas, stage round trip, disposal and native errors passed");
        Console.WriteLine("[IcosaUsdManagedSmoke] Polygon topology, indexed UVs, uniform normals, material subsets and metrics passed");
        Console.WriteLine("[IcosaUsdManagedSmoke] USDZ package round trip and relative references passed");
        return 0;
    }
}
