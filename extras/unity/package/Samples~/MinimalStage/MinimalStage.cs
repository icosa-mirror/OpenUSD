// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Icosa.OpenUsd;
using Icosa.OpenUsd.Unity;
using UnityEngine;

public sealed class MinimalStage : MonoBehaviour
{
    private async void Start()
    {
        try
        {
            await UsdUnityRuntime.InitializeAsync();
            string output = Path.Combine(Application.persistentDataPath, "icosa-sample.usdc");
            using (var stage = UsdStage.Create())
            {
                stage.DefinePrim("/World", "Xform");
                stage.Export(output);
            }
            using (var reopened = UsdStage.Open(output))
                Debug.Log($"[IcosaUsdSample] Reopened {output}: /World is {reopened.GetPrimType("/World")}");
        }
        catch (Exception error) { Debug.LogException(error); }
    }
}
