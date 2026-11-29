// SPDX-License-Identifier: Apache-2.0
using System.Collections.Generic;
using UnityEngine;

namespace Icosa.OpenUsd.Unity
{
    /// <summary>Owns only meshes/materials allocated by the runtime importer.</summary>
    [ExecuteAlways]
    public sealed class UsdImportedResources : MonoBehaviour
    {
        [SerializeField, HideInInspector] private List<Object> owned = new List<Object>();
        internal void Register(Object value) => owned.Add(value);
        private void OnDestroy()
        {
            foreach (var value in owned)
            {
                if (value == null) continue;
                if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
            }
            owned.Clear();
        }
    }
}
