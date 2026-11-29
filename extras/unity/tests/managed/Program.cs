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
        Console.WriteLine("[IcosaUsdManagedSmoke] UTF-8, schemas, stage round trip, disposal and native errors passed");
        return 0;
    }
}
