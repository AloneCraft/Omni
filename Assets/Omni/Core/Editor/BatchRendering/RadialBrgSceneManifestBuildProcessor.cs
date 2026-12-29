using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>Player用Sceneコピーへ、そのSceneだけのBRG sidecar参照を埋め込みます。</summary>
    internal sealed class RadialBrgSceneManifestBuildProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => 10000;

        /// <summary>
        /// sidecar の不足・古さ（<c>BRG sidecar is missing/stale</c>、<c>Scene BRG manifest is missing</c>）は、Scene の処理で初めて分かる。
        /// このときだけ、直し方（Omni Manager の「一括描画（BRG）」タブで全体生成）を添える。Material や Shader の失敗には、効かない直し方を添えない。
        /// </summary>
        internal static string ComposeFailureMessage(string reason)
        {
            if (!IsSidecarRelated(reason)) return reason;
            return reason + " " + OmniL10n.Tr(
                "In Omni Manager, open the \"Batched rendering (BRG)\" tab and press \"Generate for Build Settings Scenes…\", then build again.");
        }

        internal static bool IsSidecarRelated(string reason)
        {
            return reason != null &&
                   (reason.StartsWith("BRG sidecar is ", System.StringComparison.Ordinal) ||
                    reason.StartsWith("Scene BRG manifest is missing", System.StringComparison.Ordinal));
        }

        /// <summary>
        /// 元Sceneを保存せず、Build Pipeline内のSceneコピーだけへManifestを追加します。
        /// 標準 Player の既定は Legacy。標準 Editor Play では準備済みの Editor 用 Manifest を使います。
        /// </summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (Omni.Editor.State.OmniEditorSettings.SkipSceneBrgBuild(report) || UsesStandardEditorPlayManifest(scene, report))
            {
                return;
            }

            if (!RadialSceneBrgEditorIntegration.TryBuildSceneManifestEntries(
                    scene,
                    out List<RadialBrgMaterialManifestEntry> entries,
                    out string reason))
            {
                throw new BuildFailedException(ComposeFailureMessage(reason));
            }

            // 0件もビルド時の検証結果です。Playerは未準備のSceneと区別します。
            var owner = new GameObject("__OmniRadialBrgSceneManifest")
            {
                hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable
            };
            SceneManager.MoveGameObjectToScene(owner, scene);
            RadialBrgSceneManifest manifest = owner.AddComponent<RadialBrgSceneManifest>();
            var plans = OmniBuildRadialScope.IsStandardPlayerBuild(report)
                ? RadialSceneBrgBuildValidator.GetStandardPlans() : null;
            manifest.InitializeForBuild(entries, entries.Count == 0 ? null : CollectStaticBatchRanges(scene), plans);
        }

        internal static bool IsEditorPlaySceneProcessing(bool hasBuildReport, bool playRequested, bool buildInProgress)
        {
            // nullのreportは直接呼出しでも起こり、ビルド中にはコンテンツビルドも含まれます。
            return !hasBuildReport && playRequested && !buildInProgress;
        }

        private static bool UsesStandardEditorPlayManifest(Scene scene, BuildReport report)
        {
            if (!IsEditorPlaySceneProcessing(report != null, EditorApplication.isPlayingOrWillChangePlaymode,
                    BuildPipeline.isBuildingPlayer) ||
                !scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene) ||
                RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera())
            {
                return false;
            }

            // 処理中のSceneコピーも直接確認します。先行するManagerの処理がCameraを追加することがあります。
            return !SceneContainsEnabledRadialCamera(scene);
        }

        internal static bool SceneContainsEnabledRadialCamera(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RadialCamera camera in root.GetComponentsInChildren<RadialCamera>())
                {
                    if (camera.isActiveAndEnabled && camera.TryGetComponent<Camera>(out _))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static List<RadialBrgSceneManifest.StaticBatchRange> CollectStaticBatchRanges(Scene scene)
        {
            var ranges = new List<RadialBrgSceneManifest.StaticBatchRange>();
            var renderers = new List<MeshRenderer>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, renderers);
                foreach (MeshRenderer renderer in renderers)
                {
                    if (!renderer.isPartOfStaticBatch || !renderer.TryGetComponent(out MeshFilter filter))
                        continue;

                    Mesh mesh = filter.sharedMesh;
                    int first = renderer.subMeshStartIndex;
                    int count = RadialBrgSceneManifest.ReadNativeStaticBatchSubmeshCount(renderer);
                    if (mesh == null || first < 0 || count <= 0 || count > mesh.subMeshCount - first)
                        continue;

                    ranges.Add(new RadialBrgSceneManifest.StaticBatchRange
                    {
                        Renderer = renderer,
                        Mesh = mesh,
                        FirstSubmesh = first,
                        SubmeshCount = count,
                    });
                }
            }
            return ranges;
        }
    }
}
