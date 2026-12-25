using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>対数の Player と AssetBundle に入る VFX に、今の写しがそろっているかを確かめ、足りなければ Build を止めます。</summary>
    [BuildCallbackVersion(1)]
    internal sealed class RadialVfxBuildValidator : IProcessSceneWithReport
    {
        // 記録された描画方式で RadialCamera を付ける処理（OmniRenderingModeSceneProcessor、-2000）より後で、VFX を写しへ替える処理
        // （OmniVfxSceneProcessor、-1000）より前です。替える処理は使えない写しを飛ばすので、ここで検査し直し、足りなければ止めます。
        public int callbackOrder => -1500;

        // Resources の VFX は Scene によらないので、1 回の Build で 1 回だけ調べます。
        private static GUID s_CheckedResources;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // Play 開始時にも呼ばれますが、Build の検証を Play へは広げません。
            // 対数を使わない Player と、対数を使わない Scene の AssetBundle（OmniBuildRadialScope）では検証しません。
            if (report == null || !OmniBuildRadialScope.UsesRadial(report, scene)) return;
            if (!OmniBuildRadialScope.IsPlayerContent(report))
            {
                // Resources は AssetBundle に入りません。
                ValidateScene(scene, Array.Empty<string>(), true);
                return;
            }

            GUID build = report.summary.guid;
            bool resourcesChecked = !build.Empty() && s_CheckedResources == build;
            ValidateScene(scene, resourcesChecked ? Array.Empty<string>() : OmniVfxSceneProcessor.CollectResourceEffects());
            s_CheckedResources = build;
        }

        /// <summary>
        /// RadialCamera の無い Scene も調べます。カメラのある Scene に足して読み込むと、対数で描かれるためです。
        /// </summary>
        internal static void ValidateScene(Scene scene, IReadOnlyCollection<string> resourceEffects, bool assetBundle = false)
        {
            // BuildPlayerOptions.scenes は EditorBuildSettings.scenes を上書きできます。
            // 実際に処理される Scene を正本にし、別のデモの使わない VFX で Build を止めません。
            if (string.IsNullOrEmpty(scene.path)) return;
            var paths = new List<string>(resourceEffects);
            foreach (string dependency in AssetDatabase.GetDependencies(scene.path, true))
                if (RadialVfxUsage.IsVfxPath(dependency)) paths.Add(dependency);
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (VisualEffect effect in root.GetComponentsInChildren<VisualEffect>(true))
                if (effect.visualEffectAsset != null) paths.Add(AssetDatabase.GetAssetPath(effect.visualEffectAsset));

            if (RadialVfxBackend.ValidateForBuild(paths, out string error)) return;
            throw new BuildFailedException(
                "Omni: " + scene.path + "\n" + error + (assetBundle
                    ? "\nCall OmniRadialBuildPreparation.Prepare(new[] { \"" + scene.path + "\" }) before building the AssetBundle."
                    : "\nCall OmniRadialBuildPreparation.Prepare() before building, or build from Build Settings."));
        }
    }
}
