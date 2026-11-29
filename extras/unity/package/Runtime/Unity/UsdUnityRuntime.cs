// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Icosa.OpenUsd.Unity
{
    public static class UsdUnityRuntime
    {
        public const string StreamingDirectory = "IcosaOpenUsd";
        private static Task initialization;

        [Serializable] private sealed class ResourceEntry { public string path; public string sha256; }
        [Serializable] private sealed class ResourceManifest { public string id; public ResourceEntry[] files; }

        /// <summary>Call on Unity's main thread. Android resources are extracted from the APK.</summary>
        public static Task InitializeAsync()
        {
            if (initialization == null || initialization.IsFaulted || initialization.IsCanceled)
                initialization = InitializeResourcesAsync();
            return initialization;
        }

        private static async Task InitializeResourcesAsync()
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UsdUnityRuntime).Assembly);
            if (package == null) throw new InvalidOperationException("Icosa OpenUSD package location was not found.");
            string root = Path.Combine(package.resolvedPath, "Runtime", "UsdResources~");
#else
            string root = Path.Combine(Application.streamingAssetsPath, StreamingDirectory);
#endif
            string manifestText = await ReadTextAsync($"{root}/resource-manifest.json");
            var manifest = JsonUtility.FromJson<ResourceManifest>(manifestText);
            if (manifest == null || manifest.files == null || !IsHash(manifest.id))
                throw new InvalidDataException("USD resource manifest is invalid.");
#if UNITY_ANDROID && !UNITY_EDITOR
            string extracted = Path.Combine(Application.persistentDataPath, StreamingDirectory, manifest.id);
            Directory.CreateDirectory(extracted);
            foreach (var entry in manifest.files)
            {
                ValidateEntry(entry);
                string destination = Path.Combine(extracted, entry.path);
                if (File.Exists(destination) && Hash(File.ReadAllBytes(destination)) == entry.sha256) continue;
                byte[] contents = await ReadBytesAsync($"{root}/{entry.path}");
                if (Hash(contents) != entry.sha256) throw new InvalidDataException($"USD resource checksum failed: {entry.path}");
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                string temporary = $"{destination}.partial";
                File.WriteAllBytes(temporary, contents);
                if (File.Exists(destination)) File.Delete(destination);
                File.Move(temporary, destination);
            }
            root = extracted;
#else
            foreach (var entry in manifest.files)
            {
                ValidateEntry(entry);
                string path = Path.Combine(root, entry.path);
                if (!File.Exists(path) || Hash(File.ReadAllBytes(path)) != entry.sha256)
                    throw new InvalidDataException($"USD resource is missing or changed: {entry.path}");
            }
#endif
            Directory.CreateDirectory(Application.temporaryCachePath);
            UsdRuntime.Initialize(root, Application.temporaryCachePath);
            Debug.Log($"[IcosaUsd] Initialized {UsdRuntime.BuildInfo}");
        }

        private static void ValidateEntry(ResourceEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.path) || Path.IsPathRooted(entry.path) ||
                entry.path.IndexOf('\\') >= 0 || entry.path.IndexOf(':') >= 0 || !IsHash(entry.sha256))
                throw new InvalidDataException("Unsafe USD resource entry.");
            foreach (string segment in entry.path.Split('/'))
                if (segment == ".." || segment == "." || segment.Length == 0)
                    throw new InvalidDataException("USD resource paths must stay within their resource directory.");
        }

        private static bool IsHash(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (char c in value) if ((c < '0' || c > '9') && (c < 'a' || c > 'f')) return false;
            return true;
        }

        private static string Hash(byte[] contents)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "").ToLowerInvariant();
        }

        private static async Task<string> ReadTextAsync(string path) =>
            System.Text.Encoding.UTF8.GetString(await ReadBytesAsync(path));

        private static async Task<byte[]> ReadBytesAsync(string path)
        {
            if (path.IndexOf("://", StringComparison.Ordinal) < 0) return File.ReadAllBytes(path);
            using (var request = UnityWebRequest.Get(path))
            {
                var operation = request.SendWebRequest();
                while (!operation.isDone) await Task.Yield();
                if (request.result != UnityWebRequest.Result.Success)
                    throw new IOException($"Could not read USD resource {path}: {request.error}");
                return request.downloadHandler.data;
            }
        }
    }
}
