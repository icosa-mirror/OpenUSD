// SPDX-License-Identifier: Apache-2.0
using System.IO;
using Icosa.OpenUsd.Unity;
using UnityEditor;
using UnityEditor.Build;
#if UNITY_IOS
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
#endif

namespace Icosa.OpenUsd.Editor
{
    public sealed class UsdBuildProcessor : BuildPlayerProcessor
    {
        public override int callbackOrder => 0;

        public override void PrepareForBuild(BuildPlayerContext context)
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UsdBuildProcessor).Assembly);
            if (package == null) throw new BuildFailedException("Icosa OpenUSD package location was not found.");
            string source = Path.Combine(package.resolvedPath, "Runtime", "UsdResources~");
            if (!File.Exists(Path.Combine(source, "resource-manifest.json")))
                throw new BuildFailedException("USD runtime resources are missing. Install a built UPM artifact.");
            context.AddAdditionalPathToStreamingAssets(source, UsdUnityRuntime.StreamingDirectory);
        }

#if UNITY_IOS
        [PostProcessBuild(100)]
        private static void LinkIos(BuildTarget target, string output)
        {
            if (target != BuildTarget.iOS) return;
            string projectPath = PBXProject.GetPBXProjectPath(output);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            string[] coreArchives = Directory.GetFiles(output, "libIcosaUsdCore.a", SearchOption.AllDirectories);
            if (coreArchives.Length != 1) throw new BuildFailedException("Expected one Icosa USD core archive in the exported Xcode project.");
            string relative = coreArchives[0].Substring(Path.GetFullPath(output).Length).TrimStart(Path.DirectorySeparatorChar).Replace('\\', '/');
            project.UpdateBuildProperty(framework, "OTHER_LDFLAGS", new[] { $"-force_load \"$(PROJECT_DIR)/{relative}\"" }, null);
            project.AddFrameworkToProject(framework, "CoreFoundation.framework", false);
            project.WriteToFile(projectPath);
        }
#endif
    }
}
