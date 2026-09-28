using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    public static partial class RadialSceneBrgEditorIntegration
    {
        private const int MaxAffectedRenderers = 12;

        private static RadialSceneBrgPreparationReport s_LastPreparationReport;
        private static RadialSceneBrgPreparationReport s_LastBuildScenesReport;
        private static int s_PreparationSequence;
        private static bool s_ManualLoadedSceneRequested;
        private static bool s_ManualBuildScenesRequested;

        /// <summary>
        /// 準備結果または準備中状態が変わったときに通知します。Omni Managerは再描画だけを行い、
        /// この通知から生成を開始してはいけません。
        /// </summary>
        public static event Action PreparationStatusChanged;

        /// <summary>直近の準備結果です。このEditorセッションで未実行ならnullです。</summary>
        public static RadialSceneBrgPreparationReport LastPreparationReport =>
            s_LastPreparationReport;

        /// <summary>直近のBuild Settingsを含む全体生成の結果です。未実行ならnullです。</summary>
        public static RadialSceneBrgPreparationReport LastBuildScenesReport =>
            s_LastBuildScenesReport;

        /// <summary>準備を予約済み、または実行中かどうかです。</summary>
        public static bool IsPreparationInProgress =>
            s_RefreshQueued || s_ManualLoadedSceneRequested ||
            s_ManualBuildScenesRequested || s_IsGeneratingSidecars;

        /// <summary>Omni Managerからの明示要求が未完了かどうかです。</summary>
        public static bool IsManualRequestPending =>
            s_ManualLoadedSceneRequested || s_ManualBuildScenesRequested;

        /// <summary>現在のbackendと直近結果から求めた、ロード済みSceneの準備分類です。</summary>
        public static RadialSceneBrgReadiness CurrentReadiness =>
            RadialSceneBrgPreparationStatus.Classify(
                RadialBatchRendererRegistry.Mode,
                IsPreparationInProgress,
                s_LastPreparationReport);

        /// <summary>
        /// ロード済みSceneのsidecarを、次の安全なEditor更新境界で再確認・再生成します。
        /// 依存Hashが一致するsidecarも元Materialから写し直します。OnGUIから直接生成しないため、
        /// 呼出し側は要求だけを出します。
        /// </summary>
        /// <returns>新しく予約した場合true。既に予約済み・実行中ならfalse。</returns>
        public static bool RequestLoadedSceneRegeneration()
        {
            if (s_ManualLoadedSceneRequested || s_ManualBuildScenesRequested ||
                s_IsGeneratingSidecars)
            {
                return false;
            }

            s_ManualLoadedSceneRequested = true;
            QueueRefresh();
            RaisePreparationStatusChanged();
            return true;
        }

        /// <summary>
        /// Build Settingsの有効Sceneとロード済みSceneのsidecarを、次の安全なEditor更新境界で
        /// 全件生成します。Build対象Sceneをpreviewとして読むため、ロード済みSceneだけの
        /// 再確認とは別操作にします。
        /// </summary>
        /// <returns>新しく予約した場合true。既に予約済み・実行中ならfalse。</returns>
        public static bool RequestBuildScenesGeneration()
        {
            if (s_ManualLoadedSceneRequested || s_ManualBuildScenesRequested ||
                s_IsGeneratingSidecars)
            {
                return false;
            }

            s_ManualBuildScenesRequested = true;
            EditorApplication.update -= RunRequestedBuildScenesGeneration;
            EditorApplication.update += RunRequestedBuildScenesGeneration;
            RaisePreparationStatusChanged();
            return true;
        }

        private static void RunRequestedBuildScenesGeneration()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                s_IsGeneratingSidecars)
            {
                return;
            }

            EditorApplication.update -= RunRequestedBuildScenesGeneration;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                // Play中はasset生成を行いません。要求を取り消し、結果を偽装しません。
                s_ManualBuildScenesRequested = false;
                RaisePreparationStatusChanged();
                return;
            }

            try
            {
                GenerateSidecars();
                Debug.Log(
                    "[Omni][Scene BRG] Build Settings Scene sidecars were generated from " +
                    $"Omni Manager: updated={s_LastBuildScenesReport?.UpdatedSidecars ?? 0}.");
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[Omni][Scene BRG] Build Settings Scene sidecar generation failed: " +
                    exception.Message);
            }
            finally
            {
                s_ManualBuildScenesRequested = false;
                // 全体生成後も、ロード済みSceneのRender Objects互換性とService再構築は
                // 通常の自動準備境界で確定させます。
                QueueRefresh();
                RaisePreparationStatusChanged();
            }
        }

        private static void RecordPreparationReport(
            RadialSceneBrgPreparationTrigger trigger,
            RadialSceneBrgPreparationScope scope,
            SidecarPreparationResult preparation)
        {
            var report = new RadialSceneBrgPreparationReport(
                ++s_PreparationSequence,
                DateTime.UtcNow,
                trigger,
                scope,
                RadialBatchRendererRegistry.Mode,
                CollectLoadedSceneLabels(),
                preparation?.RequiredMaterials ?? 0,
                preparation?.UpdatedSidecars ?? 0,
                preparation?.Failure);
            s_LastPreparationReport = report;
            if (scope == RadialSceneBrgPreparationScope.BuildSettingsAndLoadedScenes)
            {
                s_LastBuildScenesReport = report;
            }

            RaisePreparationStatusChanged();
        }

        /// <summary>
        /// 準備失敗をConsoleへ1回だけ出します。BRG backendではError、Legacy backendでは
        /// 描画の必須条件ではないためWarningとします。明示操作の失敗は毎回出します。
        /// </summary>
        private static void ReportPreparationFailure(
            RadialSceneBrgPreparationTrigger trigger,
            string prefix,
            string detail)
        {
            bool manual = trigger == RadialSceneBrgPreparationTrigger.Manual;
            if (!manual &&
                string.Equals(s_LastAutomaticFailure, detail, StringComparison.Ordinal))
            {
                return;
            }

            s_LastAutomaticFailure = detail;
            if (RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy)
            {
                Debug.LogWarning(
                    prefix + detail +
                    " (Legacy backend: sidecars are not required for drawing.)");
                return;
            }

            Debug.LogError(prefix + detail);
        }

        private static void RaisePreparationStatusChanged()
        {
            Action handlers = PreparationStatusChanged;
            if (handlers == null)
            {
                return;
            }

            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler).Invoke();
                }
                catch (Exception exception)
                {
                    // UIの再描画失敗で準備処理を止めません。
                    Debug.LogException(exception);
                }
            }
        }

        /// <summary>
        /// 失敗内容を作り、ロード済みSceneで同じ元Materialを描くRendererを影響先として添えます。
        /// </summary>
        private static RadialSceneBrgPreparationFailure CreateFailure(
            RadialSceneBrgPreparationStage stage,
            Material source,
            Shader brgBaseShader,
            string reason)
        {
            string materialPath = string.Empty;
            string shaderName = string.Empty;
            if (source != null)
            {
                materialPath = AssetDatabase.GetAssetPath(source);
                if (string.IsNullOrEmpty(materialPath))
                {
                    materialPath = source.name + " (not a persistent asset)";
                }

                if (source.shader != null)
                {
                    shaderName = source.shader.name;
                }
            }

            string basePath = string.Empty;
            if (brgBaseShader != null)
            {
                basePath = AssetDatabase.GetAssetPath(brgBaseShader);
            }
            var affected = new List<string>();
            int total = CollectAffectedRenderers(source, affected);
            return new RadialSceneBrgPreparationFailure(
                stage,
                materialPath,
                shaderName,
                basePath,
                reason,
                affected,
                total);
        }

        /// <summary>
        /// 元Materialを描画に使うロード済みSceneのRendererを、非アクティブを含めて列挙します。
        /// </summary>
        /// <returns>上限前の総数。</returns>
        private static int CollectAffectedRenderers(Material source, List<string> destination)
        {
            if (source == null)
            {
                return 0;
            }

            int total = 0;
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded ||
                    EditorSceneManager.IsPreviewScene(scene))
                {
                    continue;
                }

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (MeshRenderer renderer in
                             root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!IsEligible(renderer) || !UsesMaterial(renderer, source))
                        {
                            continue;
                        }

                        total++;
                        if (destination.Count < MaxAffectedRenderers)
                        {
                            string label =
                                $"{scene.name}: {GetHierarchyPath(renderer.transform)}";
                            if (!renderer.gameObject.activeInHierarchy)
                            {
                                label += " (inactive)";
                            }

                            destination.Add(label);
                        }
                    }
                }
            }

            return total;
        }

        private static bool UsesMaterial(MeshRenderer renderer, Material source)
        {
            Material[] materials = renderer.sharedMaterials;
            for (int index = 0; materials != null && index < materials.Length; index++)
            {
                Material material = materials[index];
                if (material != null &&
                    RadialGlobalRenderSystem.TryGetRuntimeOriginalMaterial(
                        renderer, index, out Material authoring))
                {
                    material = authoring;
                }

                if (material == source)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<string> CollectLoadedSceneLabels()
        {
            var labels = new List<string>();
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded ||
                    EditorSceneManager.IsPreviewScene(scene))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(scene.path))
                {
                    labels.Add(scene.name);
                }
                else
                {
                    labels.Add(scene.path);
                }
            }

            return labels;
        }

        internal static void ResetPreparationStatusForTests()
        {
            s_LastPreparationReport = null;
            s_LastBuildScenesReport = null;
        }

        internal static RadialSceneBrgPreparationFailure CreateFailureForTests(
            RadialSceneBrgPreparationStage stage,
            Material source,
            string reason) =>
            CreateFailure(stage, source, null, reason);

        /// <summary>1回のsidecar準備の途中結果と最終結果です。</summary>
        private sealed class SidecarPreparationResult
        {
            /// <summary>成功時に公開するManifestです。</summary>
            internal RadialBrgMaterialManifest Manifest;

            /// <summary>asset・Manifestを書き換えたかどうかです。</summary>
            internal bool Changed;

            /// <summary>membershipだけの通知で、同じ集合の再突合を省いたかどうかです。</summary>
            internal bool SkippedAsUnchanged;

            /// <summary>sidecarが必要な元Material数です。</summary>
            internal int RequiredMaterials;

            /// <summary>作成・更新したsidecar数です。</summary>
            internal int UpdatedSidecars;

            /// <summary>失敗内容です。成功時はnullです。</summary>
            internal RadialSceneBrgPreparationFailure Failure;
        }
    }
}
