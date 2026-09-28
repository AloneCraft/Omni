using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.BatchRendering
{
    public static partial class RadialSceneBrgEditorIntegration
    {
        /// <summary>
        /// CameraCombinationVerificationを含むEditor Playのmanifest引き継ぎです。
        /// Domain Reload無効時も同じ準備・解放境界を通します。
        /// </summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    if (RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy) return;
                    RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                    s_LastAutomaticFailure = string.Empty;
                    bool prepared = TryEnsureLoadedSceneSidecars(
                        true, false, out SidecarPreparationResult preparation);
                    RecordPreparationReport(
                        RadialSceneBrgPreparationTrigger.PlayMode,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                    if (!prepared)
                    {
                        AbortPlayPreparation(preparation.Failure.ToString());
                        return;
                    }
                    RadialSceneBatchRendererService.SetEditorManifest(preparation.Manifest);
                    RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                case PlayModeStateChange.EnteredEditMode:
                    RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                    QueueRefresh();
                    break;
            }
        }

        /// <summary>
        /// Play中は保存済みassetだけを読み込みます。生成・移動・SaveAssetsは実行しません。
        /// 再生中のDomain Reloadでstatic参照を失っても、Sceneコピーのmanifestに依存せず復元します。
        /// </summary>
        private static bool TryRestorePlayManifest(out string reason)
        {
            try
            {
                var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(ManifestPath);
                if (!TryValidateLoadedPlayManifest(manifest, out reason)) return false;
                RadialSceneBatchRendererService.SetEditorManifest(manifest);
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                return false;
            }
        }

        /// <summary>ロード済みSceneの正本とsidecarの対応・依存Hashを読み取りだけで検証します。</summary>
        internal static bool TryValidateLoadedPlayManifest(
            RadialBrgMaterialManifest manifest, out string reason)
        {
            reason = string.Empty;
            if (manifest == null)
            {
                reason = "Scene BRG manifest is missing: " + ManifestPath;
                return false;
            }
            if (!TryNormalizeMaterialSources(CollectLoadedSceneMaterials(), manifest,
                    out HashSet<Material> sources, out reason)) return false;
            var entries = new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            foreach (var entry in manifest.Entries)
            {
                if (entry?.SourceMaterial != null) entries[entry.SourceMaterial] = entry;
            }
            foreach (Material source in sources)
            {
                if (!entries.TryGetValue(source, out var entry) ||
                    entry.SidecarMaterial == null || entry.SidecarMaterial.shader == null ||
                    !entry.SidecarMaterial.enableInstancing)
                {
                    reason = "BRG sidecar is missing: " + AssetDatabase.GetAssetPath(source);
                    return false;
                }
                if (!TryResolveBrgShader(source, out Shader radialShader, out reason)) return false;
                string hash = ComputeDependencyHash(source, entry.SidecarMaterial.shader, radialShader);
                if (!string.Equals(hash, entry.DependencyHash, StringComparison.Ordinal))
                {
                    reason = "BRG sidecar is stale: " + AssetDatabase.GetAssetPath(source);
                    return false;
                }
            }
            return true;
        }

        /// <summary>一次原因だけを報告し、失敗したBRG準備のままPlayを継続させません。</summary>
        private static void AbortPlayPreparation(string reason)
        {
            RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
            if (!string.Equals(s_LastAutomaticFailure, reason, StringComparison.Ordinal))
            {
                s_LastAutomaticFailure = reason;
                Debug.LogError("[Omni][Scene BRG] Play preparation failed: " + reason);
            }
            EditorApplication.isPlaying = false;
        }
    }
}
