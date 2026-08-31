using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Omni.Converter
{
    /// <summary>Playerへ入る全Radial SceneのVFX生成契約をbuild前にfail-closed検証します。</summary>
    internal sealed class RadialVfxBuildValidator : IPreprocessBuildWithReport
    {
        public int callbackOrder => -200;

        public void OnPreprocessBuild(BuildReport report)
        {
            var vfxAssetPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
            {
                if (!buildScene.enabled || string.IsNullOrEmpty(buildScene.path)) continue;

                string[] dependencies = AssetDatabase.GetDependencies(buildScene.path, true);
                bool radialScene = Array.IndexOf(
                    dependencies,
                    "Assets/Omni/Runtime/RadialCamera.cs") >= 0;
                if (!radialScene) continue;

                for (int dependencyIndex = 0;
                     dependencyIndex < dependencies.Length;
                     dependencyIndex++)
                {
                    string dependency = dependencies[dependencyIndex];
                    if (dependency.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase))
                        vfxAssetPaths.Add(dependency);
                }
            }

            RadialVfxSceneState state = RadialVfxBackend.ScanAssetPaths(vfxAssetPaths);
            if (state.IsReady) return;

            throw new BuildFailedException(
                "Omni Radial VFX backend is not ready. " +
                $"State={state.Backend}, Ready={state.ReadyAssets}/{state.RequiredAssets}, " +
                $"Error={state.LastError}");
        }
    }
}
