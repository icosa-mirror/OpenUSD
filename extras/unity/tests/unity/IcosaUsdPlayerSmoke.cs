// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;
using UnityEngine;

public sealed class IcosaUsdPlayerSmoke : MonoBehaviour
{
    private async void Start()
    {
        try
        {
            await UsdUnityRuntime.InitializeAsync();
            string output = Path.Combine(Application.persistentDataPath, "icosa-player-smoke-é.usdc");
            using (var stage = UsdStage.Create())
            {
                stage.DefinePrim("/Player", "Xform");
                stage.Export(output);
            }
            using (var stage = UsdStage.Open(output))
                if (stage.GetPrimType("/Player") != "Xform") throw new Exception("Player schema round trip failed.");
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
