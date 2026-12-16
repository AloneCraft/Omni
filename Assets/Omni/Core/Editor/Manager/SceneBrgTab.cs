using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// ロード済みSceneのScene BRG sidecar準備状態を表示し、利用者が再確認・再生成を
    /// 要求するタブです。生成は <see cref="RadialSceneBrgEditorIntegration"/> が次の安全な
    /// Editor更新で行い、このタブのOnGUIは結果を読むだけです。
    /// </summary>
    public sealed class SceneBrgTab : IOmniManagerTab
    {
        /// <summary>Legacy backendの説明を入れる固定枠の高さです（ミニ文字2行分）。</summary>
        private const float LegacyNoteHeight = 30f;

        /// <summary>検証がbackendを仮定するための差し替えです。nullなら実際のbackendを使います。</summary>
        internal static RadialSceneBatchBackendMode? BackendOverrideForTesting { get; set; }

        /// <summary>検証が「実行できない理由」の行を仮定するための差し替えです。nullなら実際の状態を使います。</summary>
        internal static string UnavailableReasonOverrideForTesting { get; set; }

        /// <summary>直近のRepaintで描いた「再確認」ボタンの矩形です。表示の出入りで動かないことの検証に使います。</summary>
        internal static Rect ActionButtonRectForTesting { get; private set; }

        private EditorWindow m_HostWindow;
        private Vector2 m_Scroll;
        private Vector2 m_ReasonScroll;

        public string DisplayName => OmniL10n.Tr("Batched rendering (BRG)");

        public void OnEnable() { }
        public void OnDisable() { }
        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;
        public void Refresh() => m_HostWindow?.Repaint();

        public void OnGUI()
        {
            RadialSceneBatchBackendMode backend =
                BackendOverrideForTesting ?? RadialBatchRendererRegistry.Mode;
            RadialSceneBrgReadiness readiness =
                RadialSceneBrgEditorIntegration.CurrentReadiness;
            RadialSceneBrgPreparationReport report =
                RadialSceneBrgEditorIntegration.LastPreparationReport;

            // 失敗詳細が長くても操作と状態を見失わないよう、タブ全体をスクロールします。
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            // このタブが何のためにあるかを、状態より先に一文で示します。
            // スクロールの中のラベルは幅が決まらず折り返さないので、折り返す枠に入れます。
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Draws many objects quickly by sending the Mesh Renderers of a Scene to the GPU together. Omni makes a copy of each Material for this and usually prepares it automatically. Open this tab when a preparation failure is reported."),
                MessageType.None);
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Status: {0}", SceneBrgStatusText.Readiness(readiness)),
                EditorStyles.boldLabel);
            string explanation = readiness == RadialSceneBrgReadiness.Ready
                ? OmniL10n.Tr("No further action is needed.")
                : readiness == RadialSceneBrgReadiness.Failed
                    ? report?.Failure?.Reason ?? string.Empty
                    : string.Empty;
            EditorGUILayout.LabelField(explanation, EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "BRG sidecars are generated per source material GUID and shared by every Scene that uses the material. They are required whenever the BRG backend draws, in both Standard and Logarithmic rendering."),
                MessageType.Info);
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Backend: {0}", SceneBrgStatusText.Backend(backend)));
            using (new EditorGUI.DisabledScope(BuildPipeline.isBuildingPlayer || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var settings = Omni.Editor.State.OmniEditorSettings.instance;
                settings.StandardWindowsPlayerBrg = EditorGUILayout.ToggleLeft(
                    OmniL10n.Tr("Include Scene BRG in standard Windows x64 Player builds"),
                    settings.StandardWindowsPlayerBrg);
            }
            // Legacyのときだけ出る説明は、出入りさせず固定の枠に入れます。行が出入りすると、
            // 下のStatusとボタンの位置がbackendの切替で動くためです。
            string legacyNote = backend == RadialSceneBatchBackendMode.Legacy
                ? OmniL10n.Tr(
                    "The Legacy backend draws with the original Renderers, so sidecars are not required for drawing. The last result below is for reference.")
                : string.Empty;
            EditorGUILayout.LabelField(
                new GUIContent(legacyNote, legacyNote),
                EditorStyles.wordWrappedMiniLabel,
                GUILayout.Height(LegacyNoteHeight));

            EditorGUILayout.Space();
            DrawActions();
            EditorGUILayout.Space();
            DrawReport(report);
            EditorGUILayout.EndScrollView();
        }

        private void DrawReport(RadialSceneBrgPreparationReport report)
        {
            if (report == null)
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Not run in this session"));
                return;
            }

            EditorGUILayout.LabelField(
                OmniL10n.Tr(
                    "Last check: #{0} {1} ・ {2} ・ {3}",
                    report.Sequence,
                    SceneBrgStatusText.LocalTime(report),
                    SceneBrgStatusText.Trigger(report.Trigger),
                    SceneBrgStatusText.Scope(report.Scope)));
            EditorGUILayout.LabelField(
                OmniL10n.Tr(
                    "Materials: {0} ・ Updated sidecars: {1}",
                    report.RequiredMaterials,
                    report.UpdatedSidecars));
            EditorGUILayout.LabelField(
                OmniL10n.Tr(
                    "Backend at check: {0}",
                    SceneBrgStatusText.Backend(report.BackendMode)));
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Scenes: {0}", string.Join(", ", report.Scenes)),
                EditorStyles.wordWrappedMiniLabel);

            RadialSceneBrgPreparationFailure failure = report.Failure;
            if (failure == null)
            {
                return;
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Failure"), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Stage: {0}", SceneBrgStatusText.Stage(failure.Stage)));
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr(
                            "Source material: {0}",
                            SceneBrgStatusText.OrUnknown(failure.SourceMaterialPath)));
                    Material material = null;
                    if (!string.IsNullOrEmpty(failure.SourceMaterialPath))
                    {
                        material = AssetDatabase.LoadAssetAtPath<Material>(
                            failure.SourceMaterialPath);
                    }
                    using (new EditorGUI.DisabledScope(material == null))
                    {
                        if (GUILayout.Button(OmniL10n.Tr("Ping"), GUILayout.Width(60f)))
                        {
                            EditorGUIUtility.PingObject(material);
                        }
                    }
                }

                EditorGUILayout.LabelField(
                    OmniL10n.Tr(
                        "Source shader: {0}",
                        SceneBrgStatusText.OrUnknown(failure.SourceShaderName)));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr(
                        "BRG base shader: {0}",
                        SceneBrgStatusText.OrUnknown(failure.BrgBaseShaderPath)));
                EditorGUILayout.LabelField(OmniL10n.Tr("Reason:"));
                m_ReasonScroll = EditorGUILayout.BeginScrollView(
                    m_ReasonScroll, GUILayout.MaxHeight(90f));
                EditorGUILayout.SelectableLabel(
                    failure.Reason,
                    EditorStyles.wordWrappedLabel,
                    GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();

                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Affected renderers ({0}):", failure.AffectedRendererTotal));
                if (failure.AffectedRenderers.Count == 0)
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("No renderer in the loaded Scenes uses this material."),
                        EditorStyles.miniLabel);
                }

                foreach (string renderer in failure.AffectedRenderers)
                {
                    EditorGUILayout.LabelField(renderer, EditorStyles.miniLabel);
                }

                if (failure.AffectedRendererTotal > failure.AffectedRenderers.Count)
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr(
                            "… {0} more",
                            failure.AffectedRendererTotal - failure.AffectedRenderers.Count),
                        EditorStyles.miniLabel);
                }
            }
        }

        private static void DrawActions()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Actions"), EditorStyles.boldLabel);
            bool blocked = Application.isPlaying || EditorApplication.isCompiling ||
                EditorApplication.isUpdating;
            bool pending = RadialSceneBrgEditorIntegration.IsManualRequestPending;
            // 実行できない理由は常に1行ぶん確保します。出入りすると、押した直後に「要求待ち」の行が現れて
            // ボタン自体が動いてしまうためです。
            string unavailableReason = UnavailableReasonOverrideForTesting ?? (blocked
                ? OmniL10n.Tr("Cannot run during Play Mode or compilation.")
                : pending
                    ? OmniL10n.Tr("A request is waiting for the next safe editor update.")
                    : string.Empty);
            EditorGUILayout.LabelField(
                unavailableReason,
                EditorStyles.miniLabel,
                GUILayout.Height(EditorGUIUtility.singleLineHeight));

            using (new EditorGUI.DisabledScope(blocked || pending))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr(
                            "Target: {0} loaded Scene(s). Missing or stale sidecars are regenerated and every sidecar is copied again from its source material.",
                            CountLoadedScenes()),
                        EditorStyles.wordWrappedMiniLabel);
                    bool recheck = GUILayout.Button(
                        OmniL10n.Tr("Check open Scenes and rebuild batched-rendering Materials when needed"),
                        OmniGUI.WideButtonStyle);
                    if (Event.current.type == EventType.Repaint)
                        ActionButtonRectForTesting = GUILayoutUtility.GetLastRect();
                    if (recheck)
                    {
                        RadialSceneBrgEditorIntegration.RequestLoadedSceneRegeneration();
                    }
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr(
                            "Target: enabled Build Settings Scenes and loaded Scenes. The manifest is rebuilt for this set; this takes longer because each Build Scene is opened as a preview."),
                        EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr(
                            "Last Build Settings generation: {0}",
                            SceneBrgStatusText.BuildSummary(
                                RadialSceneBrgEditorIntegration.LastBuildScenesReport)),
                        EditorStyles.miniLabel);
                    if (GUILayout.Button(
                            OmniL10n.Tr("Generate for Build Settings Scenes…"),
                            OmniGUI.WideButtonStyle) &&
                        EditorUtility.DisplayDialog(
                            OmniL10n.Tr("Generate Scene BRG sidecars"),
                            OmniL10n.Tr(
                                "Generate sidecars for all enabled Build Settings Scenes and the loaded Scenes, and rebuild the BRG manifest for that set?"),
                            OmniL10n.Tr("Generate"),
                            OmniL10n.Tr("Cancel")))
                    {
                        RadialSceneBrgEditorIntegration.RequestBuildScenesGeneration();
                    }
                }
            }
        }

        private static int CountLoadedScenes()
        {
            int count = 0;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (scene.IsValid() && scene.isLoaded &&
                    !EditorSceneManager.IsPreviewScene(scene))
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Scene BRG準備状態の表示文字列です。上部スイッチ欄とタブで共有します。</summary>
    internal static class SceneBrgStatusText
    {
        internal static string Readiness(RadialSceneBrgReadiness readiness)
        {
            switch (readiness)
            {
                case RadialSceneBrgReadiness.NotRequiredLegacy:
                    return OmniL10n.Tr("Not required (Legacy backend)");
                case RadialSceneBrgReadiness.Preparing:
                    return OmniL10n.Tr("Preparing…");
                case RadialSceneBrgReadiness.Ready:
                    return OmniL10n.Tr("Ready");
                case RadialSceneBrgReadiness.Failed:
                    return OmniL10n.Tr("Failed (Scene BRG updates stopped)");
                default:
                    return OmniL10n.Tr("Not checked yet");
            }
        }

        internal static string Stage(RadialSceneBrgPreparationStage stage)
        {
            switch (stage)
            {
                case RadialSceneBrgPreparationStage.CollectMaterials:
                    return OmniL10n.Tr("Collect materials");
                case RadialSceneBrgPreparationStage.LoadManifest:
                    return OmniL10n.Tr("Load manifest");
                case RadialSceneBrgPreparationStage.ResolveAuthoringMaterial:
                    return OmniL10n.Tr("Resolve source material");
                case RadialSceneBrgPreparationStage.PrepareRadialMaterial:
                    return OmniL10n.Tr("Prepare logarithmic material");
                case RadialSceneBrgPreparationStage.ResolveBrgShader:
                    return OmniL10n.Tr("Resolve BRG base shader");
                case RadialSceneBrgPreparationStage.ConvertBrgShader:
                    return OmniL10n.Tr("Convert BRG shader");
                case RadialSceneBrgPreparationStage.ImportBrgShader:
                    return OmniL10n.Tr("Import BRG shader");
                case RadialSceneBrgPreparationStage.WriteSidecar:
                    return OmniL10n.Tr("Write sidecar material");
                case RadialSceneBrgPreparationStage.FinalizeManifest:
                    return OmniL10n.Tr("Finalize manifest");
                case RadialSceneBrgPreparationStage.RenderObjectsCompatibility:
                    return OmniL10n.Tr("Render Objects compatibility");
                default:
                    return stage.ToString();
            }
        }

        internal static string Trigger(RadialSceneBrgPreparationTrigger trigger)
        {
            switch (trigger)
            {
                case RadialSceneBrgPreparationTrigger.Manual:
                    return OmniL10n.Tr("Omni Manager");
                case RadialSceneBrgPreparationTrigger.BuildScenes:
                    return OmniL10n.Tr("Build Settings generation");
                case RadialSceneBrgPreparationTrigger.Automation:
                    return OmniL10n.Tr("Automation");
                case RadialSceneBrgPreparationTrigger.PlayMode:
                    return OmniL10n.Tr("Play Mode start");
                default:
                    return OmniL10n.Tr("Automatic");
            }
        }

        internal static string Scope(RadialSceneBrgPreparationScope scope)
        {
            if (scope == RadialSceneBrgPreparationScope.BuildSettingsAndLoadedScenes)
            {
                return OmniL10n.Tr("Build Settings + loaded Scenes");
            }

            return OmniL10n.Tr("Loaded Scenes");
        }

        internal static string Backend(RadialSceneBatchBackendMode mode)
        {
            if (mode == RadialSceneBatchBackendMode.Legacy)
            {
                return OmniL10n.Tr("Legacy (verification)");
            }

            return OmniL10n.Tr("BatchRendererGroup (product)");
        }

        internal static string LocalTime(RadialSceneBrgPreparationReport report)
        {
            return report.CompletedAtUtc.ToLocalTime().ToString("HH:mm:ss");
        }

        internal static string OrUnknown(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return OmniL10n.Tr("(unknown)");
            }

            return value;
        }

        internal static string BuildSummary(RadialSceneBrgPreparationReport report)
        {
            if (report == null)
            {
                return OmniL10n.Tr("Not run in this session");
            }

            if (report.Succeeded)
            {
                return OmniL10n.Tr(
                    "Succeeded ({0} sidecar(s), {1})",
                    report.UpdatedSidecars,
                    LocalTime(report));
            }

            return OmniL10n.Tr(
                "Failed at {0} ({1})",
                Stage(report.Failure.Stage),
                LocalTime(report));
        }
    }
}
