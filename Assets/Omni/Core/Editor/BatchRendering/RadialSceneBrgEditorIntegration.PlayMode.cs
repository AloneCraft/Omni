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
        private const int PlayPreparationStabilizeAttempts = 2;

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    if (RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy) return;
                    RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                    s_LastAutomaticFailure = string.Empty;
                    bool requireRadial = LoadedScenesContainEnabledRadialCamera();
                    bool prepared = TryEnsureLoadedSceneSidecars(
                        true, false, out SidecarPreparationResult preparation, requireRadial);
                    // 変換やShader変更の直後は、生成したsidecar・Shaderの保存とimportが完了する前の
                    // 状態を基準にHashを記録・検証してしまい、Play中の検証で「stale」になる（または
                    // 保存直後のsidecarが未反映で「incomplete」になる）ことがあります。Play中は
                    // 再生成できないため、編集中のうちにPlay中と同じ検証を通し、通らなければ
                    // 保存とRefreshで状態を確定させて作り直します（2回目のPlayでだけ入れた不具合の対策）。
                    for (int retry = 0;
                         retry < PlayPreparationStabilizeAttempts &&
                         (!prepared ||
                          !TryValidateLoadedPlayManifest(preparation.Manifest, out _, requireRadial));
                         retry++)
                    {
                        AssetDatabase.SaveAssets();
                        AssetDatabase.Refresh();
                        prepared = TryEnsureLoadedSceneSidecars(
                            true, false, out preparation, requireRadial);
                    }

                    RecordPreparationReport(
                        RadialSceneBrgPreparationTrigger.PlayMode,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                    if (!prepared)
                    {
                        AbortPlayPreparation(preparation.Failure.ToString());
                        return;
                    }
                    if (!TryPrepareEditorOverrides(preparation.Manifest, requireRadial, out string failure))
                    {
                        RadialSceneBatchRendererService.BlockEditorActivation(failure);
                        AbortPlayPreparation(failure);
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
                if (!TryValidateLoadedPlayManifest(
                        manifest, out reason, LoadedScenesContainEnabledRadialCamera())) return false;
                if (!TryPrepareEditorOverrides(manifest, LoadedScenesContainEnabledRadialCamera(), out reason))
                    return false;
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
            RadialBrgMaterialManifest manifest, out string reason, bool requireRadial = true)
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
                    (!entry.DirectDraw && (entry.SidecarMaterial == null || entry.SidecarMaterial.shader == null ||
                    !entry.SidecarMaterial.enableInstancing)))
                {
                    reason = "BRG sidecar is missing: " + AssetDatabase.GetAssetPath(source);
                    return false;
                }
                if (!requireRadial && IsStandardMaterialDirectDraw(entry) &&
                    CanKeepStandardMaterialOnRenderer(source))
                {
                    continue;
                }
                if (!TryResolveBrgShader(source, out Shader radialShader, out reason)) return false;
                Shader expected = GetExpectedBrgShader(radialShader);
                string hash = expected != null ? ComputeDependencyHash(source, expected, radialShader) : string.Empty;
                if (!IsEntryCurrent(entry, source, expected, hash))
                {
                    reason = DescribeStaleEntry(source, entry, expected, hash);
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
