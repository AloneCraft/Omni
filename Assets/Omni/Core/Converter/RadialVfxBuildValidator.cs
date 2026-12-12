using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace Omni.Converter
{
    /// <summary>Playerへ実際に入る各Radial SceneのVFX生成契約をfail-closed検証します。</summary>
    internal sealed class RadialVfxBuildValidator : IProcessSceneWithReport
    {
        public int callbackOrder => -200;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // Play開始時にも呼ばれますが、従来のBuild検証をPlayへ拡張しません。
            // 対数を使わないPlayer Build（OmniBuildRadialScope）では検証しません。
            if (report == null || OmniBuildRadialScope.IsStandardPlayerBuild(report)) return;
            ValidateScene(scene);
        }

        private static void ValidateScene(Scene scene)
        {
            // BuildPlayerOptions.scenesはEditorBuildSettings.scenesを上書きできます。
            // 実際に処理されるSceneを正本にし、別デモの未使用VFXで専用Buildを止めません。
            if (string.IsNullOrEmpty(scene.path)) return;
            var vfxAssetPaths = new HashSet<string>(StringComparer.Ordinal);
            string[] dependencies = AssetDatabase.GetDependencies(scene.path, true);
            bool radialScene = Array.IndexOf(
                dependencies,
                OmniProductPaths.Combine("Runtime/RadialCamera.cs")) >= 0;
            if (!radialScene) return;

            for (int dependencyIndex = 0;
                 dependencyIndex < dependencies.Length;
                 dependencyIndex++)
            {
                string dependency = dependencies[dependencyIndex];
                if (dependency.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase))
                    vfxAssetPaths.Add(dependency);
            }

            RadialVfxSceneState state = RadialVfxBackend.ScanAssetPaths(vfxAssetPaths);
            ValidateState(state);
            if (!RadialVfxBackend.ValidateStaticMeshGraphShaders(vfxAssetPaths, out string staticMeshError))
                throw new BuildFailedException("Omni Radial VFX static mesh shader preparation is incomplete: " + staticMeshError);
        }

        private static void ValidateState(RadialVfxSceneState state)
        {
            if (state.IsReady) return;

            throw new BuildFailedException(
                "Omni Radial VFX backend is not ready. " +
                $"State={state.Backend}, Ready={state.ReadyAssets}/{state.RequiredAssets}, " +
                $"Error={state.LastError}. " +
                "Reimport the affected .vfx assets in the Project window. Omni Manager > Shaders lists unpatched VFX.");
        }
    }
}
