using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Localization;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>Player用Sceneコピーへ、そのSceneだけのBRG sidecar参照を埋め込みます。</summary>
    internal sealed class RadialBrgSceneManifestBuildProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => 10000;

        /// <summary>元Sceneを保存せず、Build Pipeline内のSceneコピーだけへManifestを追加します。</summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!RadialSceneBrgEditorIntegration.TryBuildSceneManifestEntries(
                    scene,
                    out List<RadialBrgMaterialManifestEntry> entries,
                    out string reason))
            {
                // sidecar の不足・古さは、Scene の処理で初めて分かる。直し方を添えて止める。
                throw new BuildFailedException(reason + " " + OmniL10n.Tr(
                    "Open Omni Manager > Scene BRG, press \"Generate Scene BRG sidecars\" to rebuild the sidecars, then build again."));
            }

            if (entries.Count == 0)
            {
                return;
            }

            var owner = new GameObject("__OmniRadialBrgSceneManifest")
            {
                hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable
            };
            SceneManager.MoveGameObjectToScene(owner, scene);
            RadialBrgSceneManifest manifest = owner.AddComponent<RadialBrgSceneManifest>();
            manifest.InitializeForBuild(entries);
        }
    }
}
