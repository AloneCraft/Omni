using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// 自動診断が検出したLight Probe空間の問題を表示し、一意に証明できた場合だけ確認付き修復を
    /// 実行します。手動の再診断は表示RootのOmniLightProbeSpaceのInspector（Validate）で行います。
    /// </summary>
    internal sealed class OmniLightProbeSpaceValidationWindow : EditorWindow
    {
        private const string WindowTitle = "Omni Light Probe Space";
        private OmniLightProbeSpaceValidationReport m_Report;
        private VisualElement m_ReportContainer;

        /// <summary>自動診断で初めて検出した状態を、非モーダルな専用画面に表示します。</summary>
        internal static void ShowAutomatic(
            OmniLightProbeSpaceValidationReport report)
        {
            OmniLightProbeSpaceValidationWindow window = GetWindow<
                OmniLightProbeSpaceValidationWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.minSize = new Vector2(520.0f, 320.0f);
            window.m_Report = report;
            window.Show();
            window.RebuildReportUi();
        }

        /// <summary>UI Toolkitで診断結果と修復操作を構築します。</summary>
        public void CreateGUI()
        {
            rootVisualElement.Clear();
            rootVisualElement.style.paddingLeft = 10.0f;
            rootVisualElement.style.paddingRight = 10.0f;
            rootVisualElement.style.paddingTop = 10.0f;
            rootVisualElement.style.paddingBottom = 10.0f;

            var heading = new Label("Radial BRG Light Probe Space Validation");
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.fontSize = 14.0f;
            heading.style.marginBottom = 8.0f;
            rootVisualElement.Add(heading);

            m_ReportContainer = new ScrollView(ScrollViewMode.Vertical);
            m_ReportContainer.style.flexGrow = 1.0f;
            rootVisualElement.Add(m_ReportContainer);

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 8.0f;
            actions.style.justifyContent = Justify.FlexEnd;
            var refresh = new Button(RefreshFromActiveScene)
            {
                text = "再検証"
            };
            var dismiss = new Button(Close)
            {
                text = "今回は閉じる"
            };
            refresh.style.marginRight = 6.0f;
            actions.Add(refresh);
            actions.Add(dismiss);
            rootVisualElement.Add(actions);

            if (m_Report == null)
            {
                RefreshFromActiveScene();
            }
            else
            {
                RebuildReportUi();
            }
        }

        private void RefreshFromActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            m_Report = OmniLightProbeSpaceValidator.AnalyzeScene(scene);
            RebuildReportUi();
        }

        private void RebuildReportUi()
        {
            if (m_ReportContainer == null)
            {
                return;
            }
            OmniLightProbeSpaceReportView.Build(m_ReportContainer, m_Report, AfterRepair);
        }

        private void AfterRepair(string notification)
        {
            RefreshFromActiveScene();
            if (!string.IsNullOrEmpty(notification))
            {
                ShowNotification(new GUIContent(notification));
            }
        }
    }

    /// <summary>
    /// Scene、Undo、ObjectChange、Light Probe空間変更をdebounceし、同一fingerprintの
    /// 自動通知をEditorセッション中に一度へ制限します。抑止はメモリだけに保持し、
    /// Inspectorからの手動の再診断は常に許可します。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniLightProbeSpaceNotificationMonitor
    {
        private const double DebounceSeconds = 0.35;
        private static readonly HashSet<string> s_AutomaticallyDisplayed =
            new(StringComparer.Ordinal);
        private static bool s_UpdateQueued;
        private static double s_DueTime;
        private static RadialSceneBatchBackendMode s_LastBackendMode;

        /// <summary>Unity Test Runnerが自動ウィンドウを開かないための一時フックです。</summary>
        internal static bool SuppressAutomaticChecksForTests { get; set; }

        static OmniLightProbeSpaceNotificationMonitor()
        {
            s_LastBackendMode = RadialBatchRendererRegistry.Mode;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            Undo.undoRedoPerformed += Schedule;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update += PollBackendMode;
            Lightmapping.bakeCompleted += Schedule;
            OmniLightProbeSpace.LightProbeSpaceChanged += Schedule;
            Schedule();
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            ClearSceneFingerprints(scene);
            Schedule();
        }

        private static void OnSceneClosed(Scene scene)
        {
            ClearSceneFingerprints(scene);
            Schedule();
        }
        private static void OnActiveSceneChanged(Scene previous, Scene next) => Schedule();
        private static void OnObjectChangesPublished(
            ref ObjectChangeEventStream stream)
        {
            for (int eventIndex = 0; eventIndex < stream.length; eventIndex++)
            {
                switch (stream.GetEventType(eventIndex))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructure:
                    case ObjectChangeKind.ChangeGameObjectParent:
                    case ObjectChangeKind.UpdatePrefabInstances:
                        Schedule();
                        return;

                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(
                            eventIndex,
                            out ChangeGameObjectOrComponentPropertiesEventArgs properties);
                        if (IsRelevantChangedObject(
                                EditorUtility.EntityIdToObject(properties.entityId)))
                        {
                            Schedule();
                            return;
                        }
                        break;

                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        stream.GetChangeAssetObjectPropertiesEvent(
                            eventIndex,
                            out ChangeAssetObjectPropertiesEventArgs assetProperties);
                        if (EditorUtility.EntityIdToObject(assetProperties.entityId)
                            is LightProbes)
                        {
                            Schedule();
                            return;
                        }
                        break;
                }
            }
        }

        private static bool IsRelevantChangedObject(UnityEngine.Object changed)
        {
            if (changed is MeshRenderer ||
                changed is LightProbeGroup ||
                changed is OmniLightProbeSpace ||
                changed is OmniLightProbeSpaceRequirement ||
                changed is RadialCamera ||
                changed is RadialSceneBatchRendererExclusion)
            {
                return true;
            }

            Transform changedTransform = changed as Transform;
            GameObject owner = changed switch
            {
                Transform transform => transform.gameObject,
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (owner == null ||
                !owner.scene.IsValid() ||
                !owner.scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(owner.scene))
            {
                return false;
            }

            return owner.GetComponentInChildren<MeshRenderer>(true) != null ||
                   owner.GetComponentInChildren<LightProbeGroup>(true) != null ||
                   owner.GetComponentInChildren<RadialCamera>(true) != null ||
                   owner.GetComponentInParent<OmniLightProbeSpace>() != null ||
                   owner.GetComponentInParent<OmniLightProbeSpaceRequirement>() != null ||
                   IsBakedSpaceDependency(changedTransform);
        }

        private static bool IsBakedSpaceDependency(Transform changedTransform)
        {
            if (changedTransform == null)
            {
                return false;
            }

            Scene scene = changedTransform.gameObject.scene;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (OmniLightProbeSpace space in
                         root.GetComponentsInChildren<OmniLightProbeSpace>(true))
                {
                    Transform bakedRoot = space.BakedSpaceRoot;
                    if (bakedRoot != null &&
                        (bakedRoot == changedTransform ||
                         bakedRoot.IsChildOf(changedTransform)))
                    {
                        return true;
                    }
                }

                foreach (OmniLightProbeSpaceRequirement requirement in
                         root.GetComponentsInChildren<
                             OmniLightProbeSpaceRequirement>(true))
                {
                    Transform expectedRoot = requirement.ExpectedBakedSpaceRoot;
                    if (expectedRoot != null &&
                        (expectedRoot == changedTransform ||
                         expectedRoot.IsChildOf(changedTransform)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        private static void OnPlayModeStateChanged(PlayModeStateChange state) => Schedule();

        /// <summary>
        /// Scene全走査は行わず、軽量なenum比較だけでbackend切替完了を検出します。
        /// 実診断は変化時にdebounceされた更新境界で一度だけ行います。
        /// </summary>
        private static void PollBackendMode()
        {
            RadialSceneBatchBackendMode current = RadialBatchRendererRegistry.Mode;
            if (current == s_LastBackendMode)
            {
                return;
            }
            s_LastBackendMode = current;
            Schedule();
        }

        private static void Schedule()
        {
            if (SuppressAutomaticChecksForTests)
            {
                return;
            }
            s_DueTime = EditorApplication.timeSinceStartup + DebounceSeconds;
            if (s_UpdateQueued)
            {
                return;
            }
            s_UpdateQueued = true;
            EditorApplication.update += ProcessQueuedCheck;
        }

        private static void ProcessQueuedCheck()
        {
            if (EditorApplication.timeSinceStartup < s_DueTime)
            {
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                s_DueTime = EditorApplication.timeSinceStartup + DebounceSeconds;
                return;
            }

            EditorApplication.update -= ProcessQueuedCheck;
            s_UpdateQueued = false;
            if (SuppressAutomaticChecksForTests || Application.isBatchMode ||
                EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            OmniLightProbeSpaceValidationReport report =
                OmniLightProbeSpaceValidator.AnalyzeScene(scene);
            if (!RequiresAttention(report.Status) ||
                !TryReserveAutomaticDisplay(report.Fingerprint))
            {
                return;
            }

            Debug.LogWarning(
                $"[Omni][LightProbeSpace] {report.Reason} " +
                "再診断: 表示RootのOmni Light Probe SpaceのInspector（Validate）");
            OmniLightProbeSpaceValidationWindow.ShowAutomatic(report);
        }

        private static bool RequiresAttention(OmniLightProbeSpaceStatus status) =>
            status == OmniLightProbeSpaceStatus.MissingFixable ||
            status == OmniLightProbeSpaceStatus.MissingAmbiguous ||
            status == OmniLightProbeSpaceStatus.ContractViolation;

        private static bool TryReserveAutomaticDisplay(string fingerprint)
        {
            return !string.IsNullOrEmpty(fingerprint) &&
                   s_AutomaticallyDisplayed.Add(fingerprint);
        }

        private static void ClearSceneFingerprints(Scene scene)
        {
            string prefix = scene.handle + "|";
            s_AutomaticallyDisplayed.RemoveWhere(
                fingerprint => fingerprint.StartsWith(
                    prefix,
                    StringComparison.Ordinal));
        }

        /// <summary>同一状態の自動表示が一度だけであることをテストします。</summary>
        internal static bool TryReserveAutomaticDisplayForTests(string fingerprint) =>
            TryReserveAutomaticDisplay(fingerprint);

        /// <summary>手動再表示は自動抑止と無関係であることを表します。</summary>
        internal static bool IsManualDisplayAllowedForTests(string fingerprint) => true;

        /// <summary>Domain Reload相当のセッション内抑止リセットをテストします。</summary>
        internal static void ResetSessionStateForTests()
        {
            s_AutomaticallyDisplayed.Clear();
            s_LastBackendMode = RadialBatchRendererRegistry.Mode;
            if (s_UpdateQueued)
            {
                EditorApplication.update -= ProcessQueuedCheck;
                s_UpdateQueued = false;
            }
        }
    }
}
