using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using Omni.Editor.Overlay;
using Omni.Converter;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni プロジェクト全体を管理する統合 Editor ウィンドウです。
    /// <para>
    /// マテリアルの Radial 変換・シーン適用・復元・検証を一箇所で行えます。
    /// 従来の <c>Converter</c> メニュー群を統合した UI です。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public sealed class OmniManagerWindow : EditorWindow
    {
        private IOmniManagerTab[] m_Tabs;
        private int m_SelectedTabIndex;
        private RadialSwitchStateCache m_RadialSwitchStateCache;

        /// <summary>遅延実行へ回した切替が未完了かどうかです（<see cref="RequestSwitch"/> 参照）。</summary>
        private bool m_SwitchPending;

        [NonSerialized]
        private string m_ManifestPersistenceWarning;

        [NonSerialized]
        private string m_SwitchFailureReason;

        [NonSerialized]
        private string m_SwitchFailureStage;

        [NonSerialized]
        private string m_SwitchFailureTarget;

        /// <summary>
        /// 切替は完了したが、変換できないMaterialを診断表示にした（警告付きの完了）かどうかです。
        /// </summary>
        [NonSerialized]
        private bool m_SwitchCompletedWithWarnings;

        [NonSerialized]
        private bool m_ShowSwitchFailureDetails;

        [NonSerialized]
        private Vector2 m_SwitchFailureDetailsScroll;

        /// <summary>Scene 構成が安定するまでの待機状態です。</summary>
        [NonSerialized]
        private OmniManagerSceneRefreshState m_SceneRefreshState;

        /// <summary>現在実行中の更新要求の世代です。新しい要求との取り違えを防ぎます。</summary>
        [NonSerialized]
        private int m_ExecutingSceneRefreshGeneration;

        static OmniManagerWindow()
        {
            OmniManagerOverlayBridge.RegisterOpenHandler(Open);
            OmniManagerOverlayBridge.RegisterGuideHandler(OpenAndHighlight);
        }

        /// <summary>案内（<see cref="OpenAndHighlight"/>）が示す、対数レンダリングのラジオです。</summary>
        public const string GuideLogarithmicRendering =
            OmniManagerOverlayBridge.GuideLogarithmicRendering;

        private const double GuideHighlightSeconds = 12.0;
        private static string s_GuideTarget;
        private static double s_GuideUntil;
        private static Rect s_GuideHintAnchor;
        private static Color s_GuideHintColor;
        private static bool s_GuideHintPending;

        /// <summary>
        /// 統合管理ウィンドウを開き、操作する場所を枠と「ここを選択」で数秒間示します（チュートリアルの案内）。
        /// </summary>
        public static void OpenAndHighlight(string target)
        {
            Open();
            s_GuideTarget = target;
            s_GuideUntil = EditorApplication.timeSinceStartup + GuideHighlightSeconds;
            GetWindow<OmniManagerWindow>().Repaint();
        }

        /// <summary>直前に描いた操作が案内の対象なら、枠と「ここを選択」を重ねます。</summary>
        private void DrawGuideHighlight(string target, Rect rect)
        {
            if (Event.current.type != EventType.Repaint || s_GuideTarget != target)
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            if (now > s_GuideUntil)
            {
                s_GuideTarget = null;
                return;
            }

            // 点滅で目を引きます（1秒周期）。
            float alpha = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin((float)now * Mathf.PI));
            var color = new Color(0.2f, 0.85f, 0.35f, alpha);
            Rect outline = new Rect(rect.x - 3f, rect.y - 2f, rect.width + 6f, rect.height + 4f);
            const float thickness = 2f;
            EditorGUI.DrawRect(new Rect(outline.x, outline.y, outline.width, thickness), color);
            EditorGUI.DrawRect(new Rect(outline.x, outline.yMax - thickness, outline.width, thickness), color);
            EditorGUI.DrawRect(new Rect(outline.x, outline.y, thickness, outline.height), color);
            EditorGUI.DrawRect(new Rect(outline.xMax - thickness, outline.y, thickness, outline.height), color);
            // 「ここを選択」は後から描く行に隠れないよう、OnGUIの最後に描きます（DrawGuideHint）。
            s_GuideHintAnchor = outline;
            s_GuideHintPending = true;
            s_GuideHintColor = color;
            Repaint();
        }

        private static void DrawGuideHint()
        {
            if (!s_GuideHintPending || Event.current.type != EventType.Repaint)
            {
                return;
            }

            s_GuideHintPending = false;
            var style = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = s_GuideHintColor } };
            GUIContent hint = new GUIContent(OmniL10n.Tr("Select here"));
            Vector2 size = style.CalcSize(hint);
            var hintRect = new Rect(s_GuideHintAnchor.x, s_GuideHintAnchor.yMax + 1f, size.x + 8f, size.y + 2f);
            EditorGUI.DrawRect(hintRect, new Color(0.08f, 0.08f, 0.08f, 0.95f));
            GUI.Label(new Rect(hintRect.x + 4f, hintRect.y + 1f, size.x, size.y), hint, style);
        }

        /// <summary>Omni Overlayから統合管理ウィンドウを開きます。</summary>
        public static void Open()
        {
            OmniManagerWindow window = GetWindow<OmniManagerWindow>(OmniL10n.Tr("Omni Manager"));
            window.minSize = new Vector2(600f, 400f);
            window.Show();
        }

        private void OnEnable()
        {
            m_SceneRefreshState ??= new OmniManagerSceneRefreshState();
            OmniManagerOverlayBridge.Register(this);
            m_Tabs = new IOmniManagerTab[]
            {
                new MaterialsTab(),
                new ShadersTab(),
                new BakeTab(),
                new SceneBrgTab(),
            };

            // 全タブを初期化
            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].SetHostWindow(this);
                m_Tabs[i].OnEnable();
            }

            m_RadialSwitchStateCache = new RadialSwitchStateCache(
                RadialRenderingSwitch.Scan,
                ScheduleDelayCall,
                Repaint);
            SubscribeRadialStateEvents();
            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
            if (OmniGuidManifest.HasPendingChanges)
            {
                m_ManifestPersistenceWarning = OmniL10n.Tr(
                    "GUID manifestの保存は保留中です。再試行できます。");
            }
        }

        private void OnDisable()
        {
            CancelSceneDependentTabRefresh();
            UnsubscribeRadialStateEvents();
            m_RadialSwitchStateCache?.Dispose();
            m_RadialSwitchStateCache = null;
            OmniManagerOverlayBridge.Unregister(this);
            if (m_Tabs == null)
            {
                return;
            }

            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].OnDisable();
            }
        }

        private void OnGUI()
        {
            DrawRadialSwitchBar();
            DrawTabBar();

            if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
            {
                m_Tabs[m_SelectedTabIndex].OnGUI();
            }

            DrawGuideHint();
        }

        /// <summary>
        /// ラジオボタンの実測幅です。固定pxだと言語によって文字幅が大きく変わり、
        /// 日本語基準の値では英語表示（"Logarithmic Rendering"等）で切れます。
        /// </summary>
        private static float RadioButtonWidth(string label)
        {
            return EditorStyles.radioButton.CalcSize(new GUIContent(label)).x + 4f;
        }

        /// <summary>
        /// 「標準レンダリング / 対数レンダリング」の統合スイッチです。マテリアル・シェーダー・
        /// ベイク・カメラへの RadialCamera 付与は、どのタブを見ているかに関わらず常に切り替え可能で
        /// あるべき横断的な操作のため、タブの外（常時表示）に置いています。
        /// <para>
        /// 状態はScene・Hierarchy・Asset・Undo／Redo・Play終了の通知後に自動再構築し、
        /// GUI描画中はSnapshotを参照します。
        /// 部分適用中は両方のラジオが非選択（混在）になります —— どちらかが
        /// 常に「正しい」という前提を持たせると、以前 Materials タブで実際に踏んだ詰みを
        /// 再現することになるためです。
        /// </para>
        /// </summary>
        private void DrawRadialSwitchBar()
        {
            RadialRenderingSwitch.State state =
                m_RadialSwitchStateCache?.State ?? default;
            MaterialsTab materials=MaterialsTabForTesting;
            MaterialRenderingComposition composition=
                materials?.RenderingCompositionSnapshot??default;
            MaterialScanScope scope=materials?.ScanScope??MaterialScanScope.LoadedScenes;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Material Rendering Switch"),EditorStyles.boldLabel);

                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Target scope:"),GUILayout.Width(92f));
                    string sceneLabel=OmniL10n.Tr("Loaded Scenes");
                    bool sceneSelected=GUILayout.Toggle(
                        scope==MaterialScanScope.LoadedScenes,
                        sceneLabel,EditorStyles.radioButton,
                        GUILayout.Width(RadioButtonWidth(sceneLabel)));
                    string projectLabel=OmniL10n.Tr("Project-wide (writable Assets)");
                    bool projectSelected=GUILayout.Toggle(
                        scope==MaterialScanScope.ProjectAssets,
                        projectLabel,EditorStyles.radioButton,
                        GUILayout.Width(RadioButtonWidth(projectLabel)));
                    if(sceneSelected&&scope!=MaterialScanScope.LoadedScenes)
                    {
                        ClearSwitchFailure();
                        materials?.SetScanScope(MaterialScanScope.LoadedScenes);
                    }
                    else if(projectSelected&&scope!=MaterialScanScope.ProjectAssets)
                    {
                        ClearSwitchFailure();
                        materials?.SetScanScope(MaterialScanScope.ProjectAssets);
                    }
                    GUILayout.FlexibleSpace();
                }

                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Rendering mode:"),GUILayout.Width(92f));
                    bool disabled=Application.isPlaying||EditorApplication.isCompiling||
                        EditorApplication.isUpdating||m_SwitchPending||
                        materials==null||materials.ScopeRefreshPending;
                    using (new EditorGUI.DisabledScope(disabled))
                    {
                        string standardLabel = OmniL10n.Tr("Standard Rendering");
                        bool newUnity = GUILayout.Toggle(
                            composition.IsFullyStandard, standardLabel, EditorStyles.radioButton,
                            GUILayout.Width(RadioButtonWidth(standardLabel)));
                        if (newUnity && !composition.IsFullyStandard)
                            RequestSwitch(RadialRenderingSwitch.RenderingMode.Standard,scope);

                        string radialLabel = OmniL10n.Tr("Logarithmic Rendering");
                        bool radialSelected = IsRadialSelected(composition.IsRadialComplete, in state);
                        bool newRadial = GUILayout.Toggle(
                            radialSelected, radialLabel, EditorStyles.radioButton,
                            GUILayout.Width(RadioButtonWidth(radialLabel)));
                        DrawGuideHighlight(GuideLogarithmicRendering, GUILayoutUtility.GetLastRect());
                        if (newRadial && !radialSelected)
                        {
                            if (s_GuideTarget == GuideLogarithmicRendering) s_GuideTarget = null;
                            RequestSwitch(RadialRenderingSwitch.RenderingMode.Logarithmic,scope);
                        }
                    }
                    GUILayout.Space(8f);
                    string actualMode=m_SwitchPending
                        ?OmniL10n.Tr("Processing...")
                        :materials!=null&&materials.ScopeRefreshPending
                            ?OmniL10n.Tr("Scanning...")
                            :IsRadialSelected(composition.IsRadialComplete,in state)
                                ?composition.IsRadialWithWarnings
                                    ?OmniL10n.Tr("Logarithmic (warnings {0})",
                                        composition.DiagnosticMaterials)
                                    :OmniL10n.Tr("Logarithmic")
                                :composition.IsFullyStandard
                                    ?OmniL10n.Tr("Standard")
                                    :OmniL10n.Tr("Mixed / Error");
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Current: {0}",actualMode),EditorStyles.miniLabel,
                        GUILayout.Width(220f));
                    GUILayout.FlexibleSpace();
                }

                EditorGUILayout.LabelField(
                    OmniL10n.Tr(
                        "State: Standard {0} / Logarithmic {1} / Diagnostic {2} / Unresolved {3} / Excluded {4}",
                        composition.StandardMaterials,composition.RadialMaterials,
                        composition.DiagnosticMaterials,composition.UnresolvedMaterials,
                        composition.ExcludedMaterials),
                    EditorStyles.miniLabel);
                EditorGUILayout.LabelField(DescribeLoadedSceneTarget(),EditorStyles.miniLabel);
                EditorGUILayout.LabelField(DescribeState(in state),EditorStyles.miniLabel);
                DrawSceneBrgStatusLine();
                DrawOrphanSweepStatusLine();
                DrawSwitchMaintenanceLines();
            }

            DrawPlayModeNotice();
            string dotsWarning=Omni.Editor.Build.OmniDotsRadialGuard.DescribeDevelopmentWarnings();
            if(!string.IsNullOrEmpty(dotsWarning)){
                EditorGUILayout.HelpBox(dotsWarning,MessageType.Warning);
            }
            if(!m_SwitchPending){
                string guidance=OmniRadialSwitchGuidance.DescribeCached();
                if(!string.IsNullOrEmpty(guidance)){
                    EditorGUILayout.HelpBox(guidance,MessageType.Info);
                }
            }
            RadialRenderingSwitch.State warningState =
                m_RadialSwitchStateCache != null &&
                m_RadialSwitchStateCache.HasUnreliableWarning
                    ? m_RadialSwitchStateCache.UnreliableState
                    : state;
            DrawUnresolvedWarning(in warningState);
            DrawVfxBackendWarning(in state);

            if(!string.IsNullOrEmpty(m_SwitchFailureReason))
            {
                string firstLine=m_SwitchFailureReason.Split('\n')[0].Trim();
                string target=string.IsNullOrEmpty(m_SwitchFailureTarget)
                    ?string.Empty:" / "+m_SwitchFailureTarget;
                if(m_SwitchCompletedWithWarnings)
                {
                    EditorGUILayout.HelpBox(OmniL10n.Tr(
                        "Switched to logarithmic rendering. Materials that cannot be converted are shown with the diagnostic Shader: {0}",
                        firstLine),MessageType.Warning);
                }
                else
                {
                    EditorGUILayout.HelpBox(OmniL10n.Tr(
                        "Rendering switch did not complete at {0}{1}: {2}",
                        m_SwitchFailureStage,target,firstLine),MessageType.Error);
                }
                if(m_SwitchFailureReason.Contains("\n"))
                {
                    m_ShowSwitchFailureDetails=EditorGUILayout.Foldout(
                        m_ShowSwitchFailureDetails,OmniL10n.Tr("Details"));
                    if(m_ShowSwitchFailureDetails)
                    {
                        m_SwitchFailureDetailsScroll=EditorGUILayout.BeginScrollView(
                            m_SwitchFailureDetailsScroll,GUILayout.Height(120f));
                        EditorGUILayout.SelectableLabel(m_SwitchFailureReason,
                            EditorStyles.wordWrappedLabel,GUILayout.ExpandHeight(true));
                        EditorGUILayout.EndScrollView();
                    }
                }
            }

            DrawSceneBrgFailure();

            if (!string.IsNullOrEmpty(m_ManifestPersistenceWarning))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(
                        m_ManifestPersistenceWarning,
                        MessageType.Warning);
                    if (GUILayout.Button(
                            OmniL10n.Tr("manifest保存を再試行"),
                            GUILayout.Width(160f)))
                    {
                        RetryManifestPersistence();
                    }
                }
            }
        }

        /// <summary>
        /// 直前の切替で自動的に行った整備（古い切替記録の整理、URP共有resourceの接続）を示します。
        /// </summary>
        private static void DrawSwitchMaintenanceLines()
        {
            DrawRenderingModeSetting();
            string reconciled=RadialRenderingSwitch.LastLedgerReconcileSummary;
            if(!string.IsNullOrEmpty(reconciled))
            {
                EditorGUILayout.LabelField(reconciled,EditorStyles.miniLabel);
            }
            string resourceWarning=RadialRenderingSwitch.LastRendererResourceWarning;
            if(!string.IsNullOrEmpty(resourceWarning))
            {
                EditorGUILayout.HelpBox(resourceWarning,MessageType.Warning);
            }
        }

        /// <summary>
        /// 対数モードの記録（<see cref="OmniRenderingModeSettings"/>）を表示・変更します。
        /// オンの間は、開いたScene・Play・Player BuildでCameraへRadialCameraを自動で付けます。
        /// 切替が完了すると自動で設定されますが、ここで個別に入切できます。オフにしても
        /// 付いているRadialCameraは外しません（外すのは「標準レンダリング」です）。
        /// </summary>
        private static void DrawRenderingModeSetting()
        {
            OmniRenderingModeSettings.RenderingMode mode=OmniRenderingModeSettings.Mode;
            using(new EditorGUILayout.HorizontalScope())
            {
                string label=OmniL10n.Tr("Auto-add RadialCamera (opened Scenes / Play / Build)");
                bool current=mode==OmniRenderingModeSettings.RenderingMode.Logarithmic;
                bool next=EditorGUILayout.ToggleLeft(label,current,EditorStyles.miniLabel);
                if(next!=current)
                {
                    OmniRenderingModeSettings.SetMode(next
                        ?OmniRenderingModeSettings.RenderingMode.Logarithmic
                        :OmniRenderingModeSettings.RenderingMode.Standard);
                }
            }
        }

        /// <summary>
        /// 対数切替後に行った、元を失った生成物の掃除の結果を1行で示します。
        /// 参照中で残したもの・削除に失敗したものがあれば警告にします。
        /// </summary>
        private static void DrawOrphanSweepStatusLine()
        {
            RadialOrphanGeneratedAssetSweeper.Result result =
                RadialOrphanGeneratedAssetSweeper.LastResult;
            if (result == null || (!result.HasWork && result.SkipReason == null))
            {
                return;
            }

            if (result.SkipReason != null)
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Orphaned generated assets: cleanup skipped ({0})", result.SkipReason),
                    EditorStyles.miniLabel);
                return;
            }

            string text = OmniL10n.Tr(
                "Orphaned generated assets: moved to trash {0} / kept (referenced) {1} / " +
                "unverifiable {2} / failed {3}",
                result.Trashed.Count, result.KeptReferenced, result.Unverifiable, result.Failed.Count);
            if (result.KeptReferenced > 0 || result.Failed.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    text + "\n" + OmniL10n.Tr("See the Console for the paths and referrers."),
                    MessageType.Warning);
            }
            else
            {
                EditorGUILayout.LabelField(text, EditorStyles.miniLabel);
            }
        }

        /// <summary>
        /// Scene BRG sidecar準備の分類を1行で示します。Material切替の結果とは別の行にし、
        /// 切替が成功してもBRG描画の準備が失敗していれば、ここで分かるようにします。
        /// </summary>
        private void DrawSceneBrgStatusLine()
        {
            RadialSceneBrgReadiness readiness =
                RadialSceneBrgEditorIntegration.CurrentReadiness;
            RadialSceneBrgPreparationReport report =
                RadialSceneBrgEditorIntegration.LastPreparationReport;
            string text;
            if (readiness == RadialSceneBrgReadiness.Ready && report != null)
            {
                text = OmniL10n.Tr(
                    "Scene BRG: {0} ({1} material(s), {2})",
                    SceneBrgStatusText.Readiness(readiness),
                    report.RequiredMaterials,
                    SceneBrgStatusText.LocalTime(report));
            }
            else if (readiness == RadialSceneBrgReadiness.NotRequiredLegacy)
            {
                text = OmniL10n.Tr(
                    "Scene BRG: not required — the Legacy backend draws with the original Renderers.");
            }
            else
            {
                text = OmniL10n.Tr(
                    "Scene BRG: {0}", SceneBrgStatusText.Readiness(readiness));
            }

            EditorGUILayout.LabelField(text, EditorStyles.miniLabel);
        }

        /// <summary>
        /// BRG backendで準備が失敗しているとき、原因の段階・元Material・理由を示します。
        /// 失敗中のScene BRGはRendererの引き継ぎと更新を止めたまま（Fail Closed）であり、
        /// Material切替の成否とは別の結果です。
        /// </summary>
        private void DrawSceneBrgFailure()
        {
            if (RadialSceneBrgEditorIntegration.CurrentReadiness !=
                RadialSceneBrgReadiness.Failed)
            {
                return;
            }

            RadialSceneBrgPreparationFailure failure =
                RadialSceneBrgEditorIntegration.LastPreparationReport?.Failure;
            if (failure == null)
            {
                return;
            }

            string firstLine = failure.Reason.Split('\n')[0].Trim();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Scene BRG preparation failed at {0}: {1} — {2} Until preparation succeeds, Scene BRG does not take over or update Renderers (Fail Closed). This is separate from the material switch result.",
                        SceneBrgStatusText.Stage(failure.Stage),
                        SceneBrgStatusText.OrUnknown(failure.SourceMaterialPath),
                        firstLine),
                    MessageType.Error);
                if (GUILayout.Button(
                        OmniL10n.Tr("Open Scene BRG tab"),
                        GUILayout.Width(140f)))
                {
                    SelectTab<SceneBrgTab>();
                }
            }
        }

        private void SelectTab<TTab>() where TTab : IOmniManagerTab
        {
            if (m_Tabs == null)
            {
                return;
            }

            for (int index = 0; index < m_Tabs.Length; index++)
            {
                if (m_Tabs[index] is TTab && index != m_SelectedTabIndex)
                {
                    m_Tabs[m_SelectedTabIndex].OnDisable();
                    m_SelectedTabIndex = index;
                    m_Tabs[m_SelectedTabIndex].OnEnable();
                    Repaint();
                    return;
                }
            }
        }

        private void OnSceneBrgPreparationStatusChanged()
        {
            // 通知は結果の表示更新だけに使い、ここから生成や走査を始めません。
            Repaint();
        }

        /// <summary>
        /// Play モード中はラジオボタンを無効化していることと、その理由を説明します。
        /// </summary>
        /// <remarks>
        /// Play中は <see cref="Omni.RadialGlobalRenderSystem"/> の
        /// EnsureRuntimeMaterialInstances がRadial対象のマテリアルをランタイムクローン
        /// （アセットではない）へ差し替えるため、<c>RadialSceneMaterialState.Scan</c> の
        /// 走査結果が実態を反映しません（Materials.Unreliable）。この状態のまま
        /// SwitchToUnity/SwitchToRadial を実行しても、Play中の変更はPlay終了時に破棄されるため
        /// 無意味な上、SwitchToUnity は先頭で無条件に RadialCamera を無効化するため、
        /// 誤クリックだけでPlay中のRadial描画が止まる事故になります。無効化してこの説明を
        /// 出すことで、両方を防ぎます。
        /// </remarks>
        private void DrawPlayModeNotice()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            GUILayout.Space(8f);

            var content = OmniL10n.TrContent(
                "Cannot switch during Play Mode",
                "During Play Mode, Radial-target materials are temporarily replaced with runtime " +
                "clones, so the material scan results cannot be trusted. The switch controls are also " +
                "disabled because any change would be discarded when Play Mode ends. You can check the " +
                "correct selection state after exiting Play Mode.");
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.6f, 0.6f, 0.6f) },
            };
            GUILayout.Label(content, style);
        }

        /// <summary>
        /// 元マテリアルを解決できないスロットがある場合に警告を出します。
        /// <para>
        /// 以前はこれがコンソールの <c>Debug.LogWarning</c> にしか出ておらず、
        /// 「なぜ 標準レンダリングが選べないのか」がコンソールを見ない限り分からない
        /// 詰みの原因になりました（sourceGuid 追跡導入前に生成されたマテリアルが
        /// 永久に解決できなかった実例）。同じ理由で今後また詰まっても、
        /// ここを見れば原因がすぐ分かるようにしておきます。
        /// </para>
        /// </summary>
        private void DrawUnresolvedWarning(in RadialRenderingSwitch.State state)
        {
            System.Collections.Generic.List<string> unresolved = state.Materials.Unresolved;
            if (unresolved == null || unresolved.Count == 0) return;

            GUILayout.Space(8f);

            int shown = Mathf.Min(10, unresolved.Count);
            var detail = new System.Text.StringBuilder();
            detail.AppendLine(OmniL10n.Tr("Some slots could not resolve their source material."));
            detail.AppendLine(OmniL10n.Tr(
                "Backfill Source Ids (entries with an empty reverse lookup) or"));
            detail.AppendLine(OmniL10n.Tr(
                "Restore Orphaned Sources (generated assets whose source was deleted)"));
            detail.AppendLine(OmniL10n.Tr(
                "may resolve this. The reason below tells you which one applies."));
            detail.AppendLine();
            for (int i = 0; i < shown; i++) detail.AppendLine(unresolved[i]);
            if (unresolved.Count > shown)
            {
                detail.AppendLine(OmniL10n.Tr("… {0} more", unresolved.Count - shown));
            }

            var content = new GUIContent(
                OmniL10n.Tr("⚠ {0} unresolved", unresolved.Count), detail.ToString());
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.85f, 0.55f, 0.1f) },
            };
            GUILayout.Label(content, style);
        }

        private static void DrawVfxBackendWarning(in RadialRenderingSwitch.State state)
        {
            RadialVfxSceneState vfx = state.Materials.Vfx;
            if (vfx.RequiredAssets == 0 || vfx.IsReady) return;

            GUILayout.Space(8f);
            string detail = string.IsNullOrWhiteSpace(vfx.LastError)
                ? OmniL10n.Tr(
                    "The VFX backend will be generated when Logarithmic Rendering is selected.")
                : vfx.LastError;
            var content = new GUIContent(
                OmniL10n.Tr(
                    "⚠ VFX {0}: ready {1}/{2}",
                    vfx.Backend,
                    vfx.ReadyAssets,
                    vfx.RequiredAssets),
                detail);
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.85f, 0.55f, 0.1f) },
            };
            GUILayout.Label(content, style);
        }

        private static string DescribeState(in RadialRenderingSwitch.State state)
        {
            int camerasWithRadial = state.CamerasWithRadialEnabled + state.CamerasWithRadialDisabled;
            string text = OmniL10n.Tr(
                "Cameras {0}/{1} ・ Materials {2}/{3}",
                state.CamerasWithRadialEnabled, state.CamerasTotal,
                state.Materials.AppliedSlots,
                state.Materials.AppliedSlots + state.Materials.ApplicableSlots +
                    state.Materials.UnwarpedSlots);

            // AppliedSlotsは「生成物を指し、かつ実際にワープするシェーダーを参照している」
            // スロットだけを数える。ここで未ワープを分子へ含めず分母にだけ足すことで、
            // 見た目のマテリアル数は変えずに壊れているスロットの存在を隠さない。
            if (state.Materials.UnwarpedSlots > 0)
            {
                text += OmniL10n.Tr(" ({0} unwarped)", state.Materials.UnwarpedSlots);
            }

            return text +
                OmniL10n.Tr(
                    " ・ VFX {0} {1}/{2}",
                    state.Materials.Vfx.Backend,
                    state.Materials.Vfx.ReadyAssets,
                    state.Materials.Vfx.RequiredAssets) +
                (camerasWithRadial != state.CamerasWithRadialEnabled
                    ? OmniL10n.Tr(" ({0} camera(s) disabled)", state.CamerasWithRadialDisabled)
                    : "");
        }

        /// <summary>
        /// ラジオボタンのクリックを受け取り、実際の切替は次の Editor 更新へ回します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="RadialRenderingSwitch.TrySwitch"/> は
        /// <c>AssetDatabase.StartAssetEditing/StopAssetEditing</c>、
        /// <c>AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)</c>、
        /// 生成後検証、シーン全体のベイクまでを同期実行します。
        /// これを <c>OnGUI</c> のイベントスタック上で走らせると、IMGUI が積まれたまま
        /// アセットパイプラインを回すことになり、Unity が
        /// 「Hold on / Waiting for Unity's code in UnityEditor.CoreModule.dll to finish executing」
        /// の待機モーダルを出してエディタ操作ができなくなります
        /// （Editor.log 実測で Refresh 単発 22 秒）。
        /// </para>
        /// <para>
        /// <see cref="ScheduleDelayCall"/>（<c>EditorApplication.delayCall</c>）で GUI の外へ出します。
        /// 実行までの1フレームはラジオの選択表示が古いままですが、切替完了時に
        /// <see cref="RefreshAllTabs"/> が状態を取り直して Repaint するため見た目は収束します。
        /// 保留中の再入は <see cref="m_SwitchPending"/> で弾きます。連打でベイクや
        /// マテリアル生成が多重に走ると、片方の Undo グループがもう片方を巻き込むためです。
        /// </para>
        /// </remarks>
        private void RequestSwitch(
            RadialRenderingSwitch.RenderingMode mode,MaterialScanScope scope)
        {
            if (m_SwitchPending)
            {
                return;
            }

            if(scope==MaterialScanScope.ProjectAssets&&
                mode==RadialRenderingSwitch.RenderingMode.Logarithmic&&
                !ConfirmProjectRadialSwitch())
            {
                return;
            }

            ClearSwitchFailure();
            m_SwitchPending = true;
            Repaint();
            ScheduleDelayCall(() =>
            {
                if (this == null)
                {
                    return;
                }

                try
                {
                    RadialRenderingSwitch.RadialRenderingSwitchResult? result =
                        mode == RadialRenderingSwitch.RenderingMode.Standard
                            ? SwitchToUnityIfReliable(scope)
                            : SwitchToRadialIfReliable(scope);
                    if (result.HasValue)
                    {
                        UpdateManifestPersistenceWarning(result.Value);
                        if(!result.Value.Succeeded)
                        {
                            m_SwitchFailureReason=result.Value.Reason;
                            m_SwitchFailureStage=
                                RadialRenderingSwitch.DescribeStage(result.Value.FailedAt);
                            m_SwitchFailureTarget=result.Value.TargetAsset;
                            m_SwitchCompletedWithWarnings=result.Value.IsCompleted;
                        }
                    }
                }
                catch (Exception exception)
                {
                    m_SwitchFailureStage=RadialRenderingSwitch.DescribeStage(
                        RadialRenderingSwitch.FailureStage.SceneMutation);
                    m_SwitchFailureReason=exception.ToString();
                    Debug.LogError("[OmniManager] Rendering switch UI failure: " + exception);
                }
                finally
                {
                    m_SwitchPending = false;
                    try
                    {
                        RefreshAllTabs();
                    }
                    catch (Exception refreshException)
                    {
                        Debug.LogError(
                            "[OmniManager] Post-switch refresh failed: " + refreshException);
                    }

                    Repaint();
                }
            });
        }

        private string DescribeLoadedSceneTarget()
        {
            if(m_Tabs!=null&&m_Tabs.Length>0&&m_Tabs[0] is MaterialsTab materials)
            {
                if(materials.ScanScope==MaterialScanScope.ProjectAssets)
                {
                    return OmniL10n.Tr(
                        "Target: {0} writable Material(s) under Assets / Excluded: {1}",
                        materials.MaterialEntriesForTesting.Count,
                        materials.ProjectExclusions.Count);
                }
                return OmniL10n.Tr("Target: {0} loaded Scene(s) [{1}]",
                    materials.TargetSceneCountSnapshot,materials.TargetScenesSnapshot);
            }

            return OmniL10n.Tr("Target: {0} loaded Scene(s) [{1}]",0,OmniL10n.Tr("None"));
        }

        /// <summary>
        /// 「対数レンダリング」が選択済みかを返します。Materialが完全に対数であることに加えて、
        /// ロード済みSceneの全対象カメラが有効な <see cref="RadialCamera"/> を持つことを要求します。
        /// Materialだけで判定すると、カメラが無効（保存値は標準状態で <c>m_Enabled: 0</c>）のままでも
        /// 選択済みに見え、クリックしても切替が走らない状態になります。
        /// </summary>
        internal static bool IsRadialSelected(
            bool materialsFullyRadial,in RadialRenderingSwitch.State cameras)
        {
            return materialsFullyRadial&&
                cameras.CamerasWithoutRadial==0&&cameras.CamerasWithRadialDisabled==0;
        }

        private RadialRenderingSwitch.RadialRenderingSwitchResult? SwitchToUnityIfReliable(
            MaterialScanScope scope)
        {
            MaterialsTab materials=MaterialsTabForTesting;
            if(materials==null||materials.ScopeRefreshPending)
            {
                return null;
            }
            if(scope==MaterialScanScope.ProjectAssets)
            {
                RadialRenderingSwitch.State cameraState=
                    m_RadialSwitchStateCache!=null&&
                    m_RadialSwitchStateCache.TryRefreshImmediately(out RadialRenderingSwitch.State fresh)
                        ?fresh:default;
                bool materialsDone=materials.RenderingCompositionSnapshot.IsFullyStandard;
                if(materialsDone&&cameraState.CamerasWithRadialEnabled==0)
                {
                    return null;
                }
                if(!materialsDone)
                {
                    RadialRenderingSwitch.RadialRenderingSwitchResult project=
                        RadialRenderingSwitch.TrySwitchProjectMaterials(
                            RadialRenderingSwitch.RenderingMode.Standard,
                            CollectProjectSwitchMaterials(materials));
                    if(!project.Succeeded)
                    {
                        return project;
                    }
                }
                // Project範囲でも、ロード済みSceneのカメラは対数と同じく標準へ揃えます。
                return RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                    RadialRenderingSwitch.RenderingMode.Standard);
            }
            if(materials.RenderingCompositionSnapshot.IsFullyStandard)
            {
                return null;
            }
            if (m_RadialSwitchStateCache == null ||
                !m_RadialSwitchStateCache.TryRefreshImmediately(out _))
            {
                return null;
            }

            return RadialRenderingSwitch.TrySwitch(
                RadialRenderingSwitch.RenderingMode.Standard);
        }

        private RadialRenderingSwitch.RadialRenderingSwitchResult? SwitchToRadialIfReliable(
            MaterialScanScope scope)
        {
            MaterialsTab materials=MaterialsTabForTesting;
            if(materials==null||materials.ScopeRefreshPending)
            {
                return null;
            }
            if (m_RadialSwitchStateCache == null ||
                !m_RadialSwitchStateCache.TryRefreshImmediately(out RadialRenderingSwitch.State cameraState))
            {
                return null;
            }

            bool materialsDone=materials.RenderingCompositionSnapshot.IsRadialComplete;
            if(IsRadialSelected(materialsDone,in cameraState))
            {
                return null;
            }
            if(scope==MaterialScanScope.ProjectAssets)
            {
                if(!materialsDone)
                {
                    RadialRenderingSwitch.RadialRenderingSwitchResult project=
                        RadialRenderingSwitch.TrySwitchProjectMaterials(
                            RadialRenderingSwitch.RenderingMode.Logarithmic,
                            CollectProjectSwitchMaterials(materials));
                    if(!project.IsCompleted)
                    {
                        return project;
                    }
                    // Project範囲でも、ロード済みSceneのカメラへRadialCameraを追加・有効化します。
                    // 変換できないMaterialが診断表示になった完了（警告付き）でもカメラは切り替え、
                    // カメラが成功したときは警告付きの結果を返します。
                    RadialRenderingSwitch.RadialRenderingSwitchResult cameras=
                        RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                            RadialRenderingSwitch.RenderingMode.Logarithmic);
                    return cameras.Succeeded?project:cameras;
                }
                return RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                    RadialRenderingSwitch.RenderingMode.Logarithmic);
            }

            return RadialRenderingSwitch.TrySwitch(
                RadialRenderingSwitch.RenderingMode.Logarithmic);
        }

        private bool ConfirmProjectRadialSwitch()
        {
            MaterialsTab materials=MaterialsTabForTesting;
            if(materials==null)
            {
                return false;
            }
            List<Material> targets=CollectProjectSwitchMaterials(materials);
            OmniMaterialShaderSwitchService.Plan preview=
                OmniMaterialShaderSwitchService.Analyze(targets);
            string message=OmniL10n.Tr(
                "Project-wide Material switch will update writable assets under Assets.\n\n"+
                "Change targets: {0}\nDiagnostic candidates before generation: {1}\n"+
                "Read-only or embedded exclusions: {2}\n\nContinue?",
                targets.Count,preview.DiagnosticItems.Count,
                materials.ProjectExclusions.Count);
            return EditorUtility.DisplayDialog(
                OmniL10n.Tr("Confirm Project Material Switch"),
                message,OmniL10n.Tr("Continue"),OmniL10n.Tr("Cancel"));
        }

        private static List<Material> CollectProjectSwitchMaterials(MaterialsTab materials)
        {
            var result=new List<Material>();
            var seen=new HashSet<Material>();
            IReadOnlyList<MaterialEntry> entries=materials.MaterialEntriesForTesting;
            for(int index=0;index<entries.Count;index++)
            {
                MaterialEntry entry=entries[index];
                if(entry==null||entry.IsExcluded||entry.SourceMaterial==null||
                    !seen.Add(entry.SourceMaterial))
                {
                    continue;
                }
                result.Add(entry.SourceMaterial);
            }
            return result;
        }

        private void UpdateManifestPersistenceWarning(
            RadialRenderingSwitch.RadialRenderingSwitchResult result)
        {
            m_ManifestPersistenceWarning = result.ManifestPersistenceDeferred
                ? OmniL10n.Tr(
                    "GUID manifestの保存は保留中です。再試行できます。理由: {0}",
                    result.ManifestPersistenceReason)
                : null;
        }

        private void RetryManifestPersistence()
        {
            OmniGuidManifest.SaveResult result =
                RadialRenderingSwitch.RetryPendingManifestSave();
            m_ManifestPersistenceWarning = result.Succeeded
                ? null
                : OmniL10n.Tr(
                    "GUID manifestの保存は保留中です。再試行できます。理由: {0}",
                    result.Reason);
            Repaint();
        }

        private void RefreshAllTabs()
        {
            for (int i = 0; i < m_Tabs.Length; i++)
                m_Tabs[i].Refresh();
            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
            if (OmniGuidManifest.HasPendingChanges)
            {
                m_ManifestPersistenceWarning = OmniL10n.Tr(
                    "GUID manifestの保存は保留中です。再試行できます。");
            }
        }

        private void RefreshRadialSwitchState(bool reuseMaterialsSnapshot)
        {
            if (m_RadialSwitchStateCache == null)
            {
                return;
            }

            if (reuseMaterialsSnapshot && m_Tabs != null && m_Tabs.Length > 0 &&
                m_Tabs[0] is MaterialsTab materials)
            {
                RadialSceneState materialState = materials.RadialSceneStateSnapshot;
                RadialRenderingSwitch.State candidate =
                    RadialRenderingSwitch.ScanCameras(in materialState);
                m_RadialSwitchStateCache.TrySetImmediately(in candidate, out _);
                return;
            }

            m_RadialSwitchStateCache.TryRefreshImmediately(out _);
        }

        /// <summary>Materialsタブが適用・復元後に取得した実測値を再利用します。</summary>
        internal void NotifyRadialMaterialStateChanged(in RadialSceneState materialState)
        {
            if (m_RadialSwitchStateCache == null)
            {
                return;
            }

            RadialRenderingSwitch.State candidate =
                RadialRenderingSwitch.ScanCameras(in materialState);
            m_RadialSwitchStateCache.TrySetImmediately(in candidate, out _);
        }

        private static void ScheduleDelayCall(System.Action callback)
        {
            EditorApplication.delayCall += () => callback();
        }

        private void SubscribeRadialStateEvents()
        {
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            RadialSceneBrgEditorIntegration.PreparationStatusChanged +=
                OnSceneBrgPreparationStatusChanged;
        }

        private void UnsubscribeRadialStateEvents()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            RadialSceneBrgEditorIntegration.PreparationStatusChanged -=
                OnSceneBrgPreparationStatusChanged;
        }

        private string m_PersistentContentSignature;

        /// <remarks>
        /// 再走査の入力は、保存対象のRenderer・Terrain・Decal Projectorとそのmaterialです。保存しないGameObject
        /// （LODの地面パッチなど、毎フレーム作って壊すもの）でも<c>hierarchyChanged</c>は発火するため、
        /// 入力が変わったときだけ再走査を頼みます。そうしないと、再走査のたびに「Scene変更を反映中…」の行が
        /// 出入りして、画面が振動します。
        /// </remarks>
        private void OnHierarchyChange()
        {
            if (!PersistentContentChanged()) return;
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private bool PersistentContentChanged()
        {
            string signature = BuildPersistentContentSignature();
            if (signature == m_PersistentContentSignature)
            {
                return false;
            }

            m_PersistentContentSignature = signature;
            return true;
        }

        /// <summary>
        /// 再走査の入力（保存対象のRenderer・Terrain・Decal Projector、その名前と使うmaterial）の署名を返します。
        /// 保存しないGameObjectは<see cref="RadialSceneMaterialState"/>の列挙に含まれないため、署名を変えません。
        /// </summary>
        internal static string BuildPersistentContentSignature()
        {
            var hash = new HashCode();
            int count = 0;
            foreach (Renderer renderer in RadialSceneMaterialState.EnumerateRenderers())
            {
                count++;
                hash.Add(renderer.GetEntityId());
                hash.Add(renderer.gameObject.name);
                foreach (Material material in renderer.sharedMaterials)
                {
                    hash.Add(material != null ? material.GetEntityId() : default);
                }
            }

            foreach (Terrain terrain in RadialSceneMaterialState.EnumerateTerrains())
            {
                count++;
                hash.Add(terrain.GetEntityId());
                hash.Add(terrain.gameObject.name);
                hash.Add(terrain.materialTemplate != null ? terrain.materialTemplate.GetEntityId() : default);
            }

            foreach (UnityEngine.Rendering.Universal.DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                count++;
                hash.Add(projector.GetEntityId());
                hash.Add(projector.gameObject.name);
                hash.Add(projector.material != null ? projector.material.GetEntityId() : default);
            }

            return count + ":" + hash.ToHashCode();
        }

        private void OnProjectChange()
        {
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            ClearSwitchFailure();
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnSceneClosed(Scene scene)
        {
            ClearSwitchFailure();
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            ClearSwitchFailure();
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        /// <summary>
        /// シーン構成が変わったとき、Scene依存タブ（Material・Shader・Bake最適化）を
        /// GUI描画の外で1回だけ再走査します。
        /// </summary>
        /// <remarks>
        /// タブはGUI描画中に再走査しない契約です（<c>OmniManagerHotPathTests</c>）。そのため
        /// シーンを切り替えても前のシーンの概要・一覧が残り、上部スイッチだけが新シーンへ
        /// 更新されて同じウィンドウに2シーンの情報が混在していました。Scene切替では
        /// closed→opened→activeSceneChangedが続けて届きます。イベントごとに世代を更新し、
        /// 同じロード済み Scene フィンガープリントが2 Editor更新連続した後だけ走査します。
        /// コンパイル・AssetDatabase更新・Play遷移中はランタイムインスタンスや途中のSceneを
        /// 掴む可能性があるため、状態が安定するまで更新回数へ数えません。
        /// </remarks>
        private void ScheduleSceneDependentTabRefresh()
        {
            m_SceneRefreshState ??= new OmniManagerSceneRefreshState();
            m_SceneRefreshState.Request();
            SetMaterialsSceneRefreshPending(true);
            EditorApplication.update -= PollSceneDependentTabRefresh;
            EditorApplication.update += PollSceneDependentTabRefresh;
            Repaint();
        }

        private void PollSceneDependentTabRefresh()
        {
            if (this == null || m_Tabs == null)
            {
                CancelSceneDependentTabRefresh();
                return;
            }

            bool canScan = !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating &&
                !EditorApplication.isPlayingOrWillChangePlaymode;
            string fingerprint = canScan ? BuildLoadedSceneFingerprint() : string.Empty;
            if (!m_SceneRefreshState.TryTakeReady(
                    fingerprint, canScan, out m_ExecutingSceneRefreshGeneration))
            {
                return;
            }

            // 走査中に新しいSceneイベントが届いた場合、その要求が再登録します。
            // 先に解除しないと新しい要求のupdateをここで誤って消してしまいます。
            EditorApplication.update -= PollSceneDependentTabRefresh;
            RefreshSceneDependentTabs();
        }

        private void RefreshSceneDependentTabs()
        {
            int generation = m_ExecutingSceneRefreshGeneration;
            m_ExecutingSceneRefreshGeneration = 0;
            if (this == null || m_Tabs == null)
            {
                return;
            }

            bool succeeded = false;
            try
            {
                for (int i = 0; i < m_Tabs.Length; i++)
                {
                    if (m_Tabs[i] is MaterialsTab || m_Tabs[i] is ShadersTab ||
                        m_Tabs[i] is BakeTab)
                    {
                        m_Tabs[i].Refresh();
                    }
                }

                RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
                succeeded = true;
            }
            catch (Exception exception)
            {
                // MaterialsTab は完成した結果だけを交換するため、例外時も直前の
                // 整合した一覧を維持できます。無期限の自動再試行は行いません。
                Debug.LogException(exception);
            }

            bool isCurrentGeneration = m_SceneRefreshState.Finish(generation, succeeded);
            if (isCurrentGeneration)
            {
                SetMaterialsSceneRefreshPending(false);
            }
            Repaint();
        }

        private void CancelSceneDependentTabRefresh()
        {
            EditorApplication.update -= PollSceneDependentTabRefresh;
            m_SceneRefreshState?.Cancel();
            m_ExecutingSceneRefreshGeneration = 0;
            SetMaterialsSceneRefreshPending(false);
        }

        private void SetMaterialsSceneRefreshPending(bool pending)
        {
            if (m_Tabs != null && m_Tabs.Length > 0 && m_Tabs[0] is MaterialsTab materials)
            {
                materials.SetSceneRefreshPending(pending);
            }
        }

        internal static string BuildLoadedSceneFingerprint()
        {
            var builder = new StringBuilder();
            builder.Append(SceneManager.sceneCount).Append('|');
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                string path = scene.path ?? string.Empty;
                builder.Append(index).Append(':')
                    .Append(scene.handle.GetRawData()).Append(':')
                    .Append(scene.isLoaded ? '1' : '0').Append(':')
                    .Append(path.Length).Append(':').Append(path).Append('|');
            }
            return builder.ToString();
        }

        internal MaterialsTab MaterialsTabForTesting =>
            m_Tabs != null && m_Tabs.Length > 0 ? m_Tabs[0] as MaterialsTab : null;

        internal int CompletedSceneRefreshCountForTesting =>
            m_SceneRefreshState?.CompletedRefreshCount ?? 0;

        private void OnUndoRedoPerformed()
        {
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            InvalidateRadialSwitchState();
            if (change == PlayModeStateChange.EnteredEditMode)
            {
                ScheduleSceneDependentTabRefresh();
            }
            else if (change == PlayModeStateChange.ExitingEditMode ||
                change == PlayModeStateChange.EnteredPlayMode)
            {
                CancelSceneDependentTabRefresh();
            }
        }

        private void OnBeforeAssemblyReload()
        {
            CancelSceneDependentTabRefresh();
        }

        private void InvalidateRadialSwitchState()
        {
            m_RadialSwitchStateCache?.Invalidate();
        }

        private void ClearSwitchFailure()
        {
            m_SwitchCompletedWithWarnings=false;
            m_SwitchFailureReason=null;
            m_SwitchFailureStage=null;
            m_SwitchFailureTarget=null;
            m_ShowSwitchFailureDetails=false;
            m_SwitchFailureDetailsScroll=Vector2.zero;
        }

        private void DrawTabBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string[] tabNames = new string[m_Tabs.Length];
                for (int i = 0; i < m_Tabs.Length; i++)
                    tabNames[i] = m_Tabs[i].DisplayName;

                int newIndex = GUILayout.Toolbar(m_SelectedTabIndex, tabNames, EditorStyles.toolbarButton);
                if (newIndex != m_SelectedTabIndex)
                {
                    m_Tabs[m_SelectedTabIndex].OnDisable();
                    m_SelectedTabIndex = newIndex;
                    m_Tabs[m_SelectedTabIndex].OnEnable();
                }

                GUILayout.FlexibleSpace();

                string refreshIconName = EditorGUIUtility.isProSkin ? "d_Refresh" : "Refresh";
                var refreshContent = new GUIContent(
                    EditorGUIUtility.IconContent(refreshIconName).image,
                    OmniL10n.Tr("Refresh current tab"));
                if (GUILayout.Button(
                        refreshContent, EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    m_Tabs[m_SelectedTabIndex].Refresh();
                    RefreshRadialSwitchState(
                        reuseMaterialsSnapshot: m_SelectedTabIndex == 0);
                }
            }
        }
    }

    /// <summary>
    /// Sceneイベントの連続通知を、安定したロード済みScene集合に対する1回の更新へまとめます。
    /// Unity APIを持たない状態機械にして、待機世代・延期・破棄をEditModeテスト可能にします。
    /// </summary>
    internal sealed class OmniManagerSceneRefreshState
    {
        internal const int RequiredStableEditorUpdates = 2;

        private int m_Generation;
        private int m_StableUpdateCount;
        private int m_EligibleEditorUpdateCount;
        private string m_LastFingerprint;

        internal bool IsPending { get; private set; }
        internal int CompletedRefreshCount { get; private set; }

        internal int Request()
        {
            m_Generation++;
            IsPending = true;
            m_StableUpdateCount = 0;
            m_EligibleEditorUpdateCount = 0;
            m_LastFingerprint = null;
            return m_Generation;
        }

        internal bool TryTakeReady(string fingerprint, bool canScan, out int generation)
        {
            generation = 0;
            if (!IsPending || !canScan)
            {
                return false;
            }

            m_EligibleEditorUpdateCount++;
            if (string.Equals(m_LastFingerprint, fingerprint, StringComparison.Ordinal))
            {
                m_StableUpdateCount++;
            }
            else
            {
                m_LastFingerprint = fingerprint;
                m_StableUpdateCount = 1;
            }

            if (m_EligibleEditorUpdateCount < RequiredStableEditorUpdates ||
                m_StableUpdateCount < RequiredStableEditorUpdates)
            {
                return false;
            }

            IsPending = false;
            generation = m_Generation;
            return true;
        }

        internal bool Finish(int generation, bool succeeded)
        {
            bool isCurrentGeneration = generation != 0 && generation == m_Generation && !IsPending;
            if (isCurrentGeneration && succeeded)
            {
                CompletedRefreshCount++;
            }
            return isCurrentGeneration;
        }

        internal void Cancel()
        {
            m_Generation++;
            IsPending = false;
            m_StableUpdateCount = 0;
            m_EligibleEditorUpdateCount = 0;
            m_LastFingerprint = null;
        }
    }
}
