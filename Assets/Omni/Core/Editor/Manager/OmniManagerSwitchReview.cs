using System;
using System.Collections.Generic;
using Omni.Converter;
using Omni.Editor.Build;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Mode = Omni.Editor.Manager.RadialRenderingSwitch.RenderingMode;

namespace Omni.Editor.Manager
{
    public sealed partial class OmniManagerWindow
    {
        private Mode? m_DesiredMode;
        private SwitchReview m_SwitchReview;
        private bool m_ShowReviewResources;
        private bool m_ShowReviewDetails;
        private Vector2 m_ReviewScroll;

        /// <summary>確認画面に表示した対象と、適用前の再照合に使う状態です。</summary>
        private sealed class SwitchReview
        {
            internal Mode Mode;
            internal MaterialScanScope Scope;
            internal IReadOnlyList<MaterialEntry> Entries;
            internal string Current;
            internal string Target;
            internal string Materials;
            internal string Cameras;
            internal string MaterialCheck;
            internal string BlockedReason;
            internal RendererResourceReview Resources;
        }

        private bool CanReviewSwitch(MaterialsTab materials) =>
            !m_SwitchPending && !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
            materials != null && !materials.ScopeRefreshPending && !materials.SceneRefreshPending;

        private static string ModeLabel(Mode mode) => mode == Mode.Logarithmic
            ? OmniL10n.Tr("Logarithmic Rendering")
            : OmniL10n.Tr("Standard Rendering");

        private Mode DesiredMode(MaterialsTab materials) => m_DesiredMode ??
            (materials?.RenderingCompositionSnapshot.IsFullyStandard == true
                ? Mode.Standard : Mode.Logarithmic);

        private string CurrentRenderingLabel(MaterialsTab materials, in RadialRenderingSwitch.State cameras)
        {
            if (m_SwitchPending) return OmniL10n.Tr("Processing...");
            if (materials == null || materials.ScopeRefreshPending || materials.SceneRefreshPending)
                return OmniL10n.Tr("Scanning...");

            MaterialRenderingComposition composition = materials.RenderingCompositionSnapshot;
            if (IsRadialSelected(composition.IsRadialComplete, in cameras))
            {
                return composition.IsRadialWithWarnings
                    ? OmniL10n.Tr("Logarithmic (warnings {0})", composition.DiagnosticMaterials)
                    : ModeLabel(Mode.Logarithmic);
            }
            if (composition.IsFullyStandard && cameras.CamerasWithRadialEnabled == 0)
                return ModeLabel(Mode.Standard);
            if (composition.SwitchTargetMaterials == 0 && cameras.CamerasTotal == 0)
                return OmniL10n.Tr("No switch targets");
            return OmniL10n.Tr("Mixed rendering");
        }

        private void OpenSwitchReview(Mode mode, MaterialsTab materials)
        {
            if (!CanReviewSwitch(materials))
                return;

            m_DesiredMode = mode;
            m_ReviewScroll = Vector2.zero;
            m_ShowReviewResources = false;
            m_ShowReviewDetails = false;
            if (TryBuildSwitchReview(mode, materials))
                GUIUtility.ExitGUI();
        }

        private bool TryBuildSwitchReview(Mode mode, MaterialsTab materials)
        {
            try
            {
                BuildSwitchReview(mode, materials);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                ShowNotification(new GUIContent(OmniL10n.Tr("Review failed: {0}", exception.Message)));
                return false;
            }
        }

        private void BuildSwitchReview(Mode mode, MaterialsTab materials)
        {
            MaterialScanScope scope = materials.ScanScope;
            MaterialRenderingComposition composition = materials.RenderingCompositionSnapshot;
            RadialSceneState materialState = materials.RadialSceneStateSnapshot;
            RadialRenderingSwitch.State cameras = RadialRenderingSwitch.ScanCameras(in materialState);
            bool logarithmic = mode == Mode.Logarithmic;
            int materialChanges = composition.RadialMaterials - composition.NativeMaterials +
                composition.DiagnosticMaterials;
            string materialCheck = string.Empty;
            string blockedReason = string.Empty;
            if (logarithmic)
            {
                if (!OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out string dotsReason))
                    blockedReason = dotsReason;
                else if (scope == MaterialScanScope.LoadedScenes &&
                    OmniComparisonAssets.TryFindLoadedComparisonScene(out string scene))
                    blockedReason = OmniL10n.Tr("Comparison Scene is open: {0}. Close it before applying logarithmic rendering.", scene);
                // 生成は適用時に行います。確認では変換候補と診断候補だけを数えます。
                OmniMaterialShaderSwitchService.Plan plan = scope == MaterialScanScope.ProjectAssets
                    ? OmniMaterialShaderSwitchService.Analyze(CollectProjectSwitchMaterials(materials))
                    : OmniMaterialShaderSwitchService.AnalyzeLoadedScenesForReview();
                materialChanges = plan.Items.Count + plan.BuiltInItems.Count + plan.DiagnosticItems.Count;
                if (plan.DiagnosticItems.Count != 0)
                    materialCheck = OmniL10n.Tr("Diagnostic candidates before generation: {0}", plan.DiagnosticItems.Count);
                if (plan.HardIssues.Count != 0)
                    materialCheck = string.Join("\n", plan.HardIssues);
            }

            m_SwitchReview = new SwitchReview
            {
                Mode = mode,
                Scope = scope,
                Entries = materials.MaterialEntriesForTesting,
                Current = CurrentRenderingLabel(materials, in cameras),
                Target = DescribeLoadedSceneTarget(),
                Materials = logarithmic
                    ? OmniL10n.Tr("Materials to switch: {0}", materialChanges)
                    : OmniL10n.Tr("Materials to restore: {0}", materialChanges),
                Cameras = logarithmic
                    ? OmniL10n.Tr("RadialCamera: add to {0}, enable on {1}",
                        cameras.CamerasWithoutRadial, cameras.CamerasWithRadialDisabled)
                    : OmniL10n.Tr("RadialCamera: disable on {0}", cameras.CamerasWithRadialEnabled),
                MaterialCheck = materialCheck,
                BlockedReason = blockedReason,
                Resources = RendererResourceReview.Read(mode, restoreSharedResources:
                    scope == MaterialScanScope.LoadedScenes
                        ? !composition.IsFullyStandard || cameras.CamerasWithRadialEnabled > 0
                        : !composition.IsFullyStandard && materials.SwitchTargetCount > 0),
            };
        }

        private void DrawSwitchReview()
        {
            SwitchReview review = m_SwitchReview;
            MaterialsTab materials = MaterialsTabForTesting;
            bool ready = CanReviewSwitch(materials) && materials.ScanScope == review.Scope;
            using (var scroll = new EditorGUILayout.ScrollViewScope(m_ReviewScroll))
            {
                m_ReviewScroll = scroll.scrollPosition;
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField(OmniL10n.Tr("Review rendering changes"), EditorStyles.largeLabel);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawReviewLine(OmniL10n.Tr("Current: {0}  →  After applying: {1}", review.Current, ModeLabel(review.Mode)));

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Switch target"), EditorStyles.boldLabel);
                    DrawReviewLine(review.Target);
                    DrawReviewLine(review.Materials);
                    if (review.Scope == MaterialScanScope.LoadedScenes)
                        DrawReviewLine(OmniL10n.Tr("Changes to shared Materials also affect other Scenes that use them."));
                    DrawReviewLine(review.Cameras);
                    if (!string.IsNullOrEmpty(review.MaterialCheck))
                        EditorGUILayout.HelpBox(review.MaterialCheck, MessageType.Warning);
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Project-wide rendering settings"), EditorStyles.boldLabel);
                    DrawReviewLine(OmniL10n.Tr("These settings also affect other Scenes in the project."));
                    DrawReviewLine(review.Resources.Summary(review.Mode));
                    if ((OmniRenderingModeSettings.Mode == OmniRenderingModeSettings.RenderingMode.Logarithmic)
                        != (review.Mode == Mode.Logarithmic))
                    {
                        DrawReviewLine(review.Mode == Mode.Logarithmic
                            ? OmniL10n.Tr("Enable automatic RadialCamera setup for opening Scenes, Play and Build.")
                            : OmniL10n.Tr("Turn off automatic RadialCamera setup."));
                    }
                    m_ShowReviewResources = EditorGUILayout.Foldout(m_ShowReviewResources, OmniL10n.Tr("Breakdown"), true);
                    if (m_ShowReviewResources || review.Resources.NeedsAttention)
                        review.Resources.DrawRows();
                    if (review.Resources.NeedsAttention && GUILayout.Button(OmniL10n.Tr("Open Shaders tab")))
                    {
                        m_SwitchReview = null;
                        SelectTab<ShadersTab>();
                        GUIUtility.ExitGUI();
                    }
                }

                if (!string.IsNullOrEmpty(review.BlockedReason))
                    EditorGUILayout.HelpBox(review.BlockedReason, MessageType.Error);

                m_ShowReviewDetails = EditorGUILayout.Foldout(m_ShowReviewDetails, OmniL10n.Tr("Detailed diagnostics"), true);
                if (m_ShowReviewDetails)
                {
                    RadialRenderingSwitch.State state = m_RadialSwitchStateCache?.State ?? default;
                    if (m_Notices == null || Event.current.type == EventType.Layout)
                        RebuildNotices(in state, materials);
                    DrawNoticePanel(0, NoticePanelMinHeight);
                }
#if OMNI_DEVELOPMENT
                if (review.Mode == Mode.Logarithmic)
                    DrawReviewLine(OmniDevelopmentSwitchNotice.ConfirmationMessage());
#endif
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(OmniL10n.Tr("Back"), GUILayout.ExpandWidth(false)))
                {
                    m_SwitchReview = null;
                    GUIUtility.ExitGUI();
                }
                bool stale = !ready || !ReferenceEquals(review.Entries, materials.MaterialEntriesForTesting);
                using (new EditorGUI.DisabledScope(!ready || (!stale && !string.IsNullOrEmpty(review.BlockedReason))))
                {
                    string label = stale ? OmniL10n.Tr("Review latest changes")
                        : review.Mode == Mode.Logarithmic ? OmniL10n.Tr("Apply Logarithmic Rendering")
                        : OmniL10n.Tr("Apply Standard Rendering");
                    Color previous = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.40f, 0.71f, 1f);
                    bool clicked = GUILayout.Button(label, GUILayout.ExpandWidth(false), GUILayout.Height(26f));
                    GUI.backgroundColor = previous;
                    if (clicked)
                    {
                        if (!TryBuildSwitchReview(review.Mode, materials))
                            return;
                        if (!stale && review.Target == m_SwitchReview.Target &&
                            review.Cameras == m_SwitchReview.Cameras &&
                            review.Materials == m_SwitchReview.Materials &&
                            review.MaterialCheck == m_SwitchReview.MaterialCheck &&
                            string.IsNullOrEmpty(m_SwitchReview.BlockedReason) &&
                            review.Resources.Equals(m_SwitchReview.Resources))
                        {
                            RequestSwitch(review.Mode, review.Scope, review.Entries);
                            m_SwitchReview = null;
                        }
                        else
                        {
                            ShowNotification(new GUIContent(OmniL10n.Tr("The changes were updated. Review them before applying.")));
                        }
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        private static void DrawReviewLine(string label) =>
            EditorGUILayout.LabelField(label, EditorStyles.wordWrappedLabel);
    }

    /// <summary>変換や保存を行わずに、共有描画設定の現在値と適用予定を読み取ります。</summary>
    internal readonly struct RendererResourceReview
    {
        private readonly string m_Motion;
        private readonly string m_Ssao;
        private readonly string m_Shadows;
        private readonly int m_Changes;
        internal bool NeedsAttention { get; }

        private RendererResourceReview(string motion, string ssao, string shadows, int changes, bool attention)
        {
            m_Motion = motion;
            m_Ssao = ssao;
            m_Shadows = shadows;
            m_Changes = changes;
            NeedsAttention = attention;
        }

        internal static RendererResourceReview Read(Mode mode, bool restoreSharedResources = true,
            bool includeShadows = true)
        {
            string installed = OmniL10n.Tr("Configured");
            string automatic = OmniL10n.Tr("Configured automatically on switch");
            string retained = OmniL10n.Tr("Keep current setting");
            string restore = OmniL10n.Tr("Restore URP version on switch");
            bool motionReady = OmniUniversalRendererResourceInstaller.TryValidateInstalled(out string motionError);
            bool ssaoReady = OmniSsaoResourceAdapter.TryValidateInstalled(out _);
            bool ssaoConnected = ssaoReady || OmniSsaoResourceAdapter.IsConnectedToGenerated();
            List<ScriptableRendererFeature> shadows = includeShadows
                ? OmniScreenSpaceShadowsAdapter.LoadAllFeatures() : null;
            int shadowChanges = 0;
            string shadowError = null;
            if (shadows != null)
            {
                foreach (ScriptableRendererFeature feature in shadows)
                {
                    bool connected = OmniScreenSpaceShadowsAdapter.IsConnected(feature);
                    if (mode == Mode.Standard ? connected : !connected)
                        shadowChanges++;
                    if (mode == Mode.Logarithmic && !connected &&
                        OmniScreenSpaceShadowsAdapter.GetShader(feature) is Shader shader &&
                        AssetDatabase.GetAssetPath(shader) != OmniScreenSpaceShadowsAdapter.SourceShaderPath)
                        shadowError = OmniL10n.Tr("A custom Shader is assigned: {0}", AssetDatabase.GetAssetPath(shader));
                }
            }

            if (mode == Mode.Standard)
            {
                return new RendererResourceReview(retained,
                    restoreSharedResources && ssaoConnected ? restore : retained,
                    restoreSharedResources && shadowChanges > 0 ? restore : null,
                    restoreSharedResources ? (ssaoConnected ? 1 : 0) + (shadowChanges > 0 ? 1 : 0) : 0, false);
            }

            if (!motionReady && GraphicsSettings.TryGetRenderPipelineSettings(out UniversalRendererResources resources) &&
                resources != null)
            {
                string path = AssetDatabase.GetAssetPath(resources.cameraMotionVector);
                if (string.IsNullOrEmpty(path) || path == OmniUniversalRendererResourceInstaller.DefaultCameraMotionShaderPath)
                {
                    motionError = AssetDatabase.LoadAssetAtPath<Shader>(
                        OmniUniversalRendererResourceInstaller.RadialCameraMotionShaderPath) != null
                        ? null : OmniL10n.Tr("The Omni motion vector Shader is missing.");
                }
                else
                {
                    motionError = OmniL10n.Tr("A custom Shader is assigned: {0}", path);
                }
            }
            string ssaoError = null;
            if (!ssaoReady)
                OmniSsaoResourceAdapter.CanInstallFromCurrentResource(out ssaoError);
            bool attention = !string.IsNullOrEmpty(motionError) || !string.IsNullOrEmpty(ssaoError) ||
                !string.IsNullOrEmpty(shadowError);
            return new RendererResourceReview(
                motionReady ? installed : ResourceAction(motionError, automatic),
                ssaoReady ? installed : ResourceAction(ssaoError, automatic),
                shadows == null || shadows.Count == 0 ? null
                    : shadowChanges == 0 ? installed : ResourceAction(shadowError, automatic),
                (!motionReady && string.IsNullOrEmpty(motionError) ? 1 : 0) +
                (!ssaoReady && string.IsNullOrEmpty(ssaoError) ? 1 : 0) +
                (shadowChanges > 0 && string.IsNullOrEmpty(shadowError) ? 1 : 0), attention);
        }

        private static string ResourceAction(string error, string action) => string.IsNullOrEmpty(error)
            ? action : OmniL10n.Tr("Check required: {0}", error);

        internal string Summary(Mode mode) => DescribeSummary(mode, m_Changes, NeedsAttention);

        /// <summary>自動設定の件数と、確認が必要な項目を概要として表示します。</summary>
        internal static string DescribeSummary(Mode mode, int changes, bool needsAttention)
        {
            string summary = changes == 0
                ? (mode == Mode.Logarithmic && !needsAttention
                    ? OmniL10n.Tr("Rendering effects are configured.")
                    : OmniL10n.Tr("No automatic changes to rendering effects."))
                : mode == Mode.Logarithmic
                    ? OmniL10n.Tr("{0} rendering effect setting(s) will be configured automatically on switch.", changes)
                    : OmniL10n.Tr("{0} rendering effect setting(s) will be restored to URP.", changes);
            return needsAttention ? summary + "\n" + OmniL10n.Tr("Review the settings that need attention in the breakdown.")
                : summary;
        }

        internal void DrawRows()
        {
            DrawRow(OmniL10n.Tr("Camera movement (motion vectors)"), m_Motion);
            DrawRow(OmniL10n.Tr("Contact shading (SSAO)"), m_Ssao);
            if (m_Shadows != null)
                DrawRow(OmniL10n.Tr("Screen-space shadows"), m_Shadows);
        }

        private static void DrawRow(string name, string status)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(name, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            }
        }
    }
}
