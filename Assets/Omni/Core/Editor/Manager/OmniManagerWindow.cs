using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using Omni.Editor.Build;
using Omni.Editor.Manager.AiConversion;
using Omni.Editor.Manager.NativeDraw.Grass;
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

        /// <summary>
        /// 案内が示す、「プロジェクト全体」の対象範囲と「対数レンダリング」のラジオです。
        /// 対象範囲はプロジェクト全体に切り替わりますが、描画方式の切替は利用者が選ぶまで実行しません。
        /// </summary>
        public const string GuideProjectLogarithmicRendering =
            OmniManagerOverlayBridge.GuideProjectLogarithmicRendering;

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
            OmniManagerWindow window = GetWindow<OmniManagerWindow>();
            if (target == GuideProjectLogarithmicRendering &&
                window.m_Tabs != null && window.m_Tabs.Length > 0 &&
                window.m_Tabs[0] is MaterialsTab materials)
            {
                materials.SetScanScope(MaterialScanScope.ProjectAssets);
            }

            window.Repaint();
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
            OmniAiConversionCoordinator.Shared.Changed -= OnAiConversionChanged;
            OmniAiConversionCoordinator.Shared.Changed += OnAiConversionChanged;
            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
            if (OmniGuidManifest.HasPendingChanges)
            {
                m_ManifestPersistenceWarning = OmniL10n.Tr(
                    "GUID manifestの保存は保留中です。再試行できます。");
            }

            RetryResolvedDiagnostics();
        }

        private void OnFocus()
        {
            RetryResolvedDiagnostics();
        }

        /// <summary>
        /// 診断表示（変換エラー）にしたMaterialのうち、今は変換できるものを、この画面を前面にしただけで
        /// 変換し直します。変換器やShaderを直した後に、標準へ戻して切り替え直す手間をなくすためです。
        /// 診断の記録が無い、または原因が残っているときは何も書き換えません（解析だけです）。
        /// </summary>
        private void RetryResolvedDiagnostics()
        {
            if (m_SwitchPending || Application.isPlaying || EditorApplication.isCompiling ||
                EditorApplication.isUpdating ||
                OmniMaterialShaderSwitchService.DiagnosticReplacementCount() == 0)
            {
                return;
            }

            ScheduleDelayCall(() =>
            {
                if (this == null || m_SwitchPending || Application.isPlaying)
                {
                    return;
                }

                m_SwitchPending = true;
                bool retried = false;
                try
                {
                    var grass = GrassManagerSession.Open(GrassProjectRoot);
                    if (grass != null && grass.Current != GrassSwitchIntent.Phase.Restored)
                        return;

                    int before = OmniMaterialShaderSwitchService.DiagnosticReplacementCount();
                    var details = new List<string>();
                    OmniMaterialShaderSwitchService.ReconcileLedger(
                        OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials(),
                        OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes, details);
                    if (OmniMaterialShaderSwitchService.DiagnosticReplacementCount() >= before)
                    {
                        return;
                    }

                    retried = true;
                    Debug.Log("[OmniManager] " + OmniL10n.Tr(
                        "Materials shown with the diagnostic Shader can now be converted; converting them again.") +
                        Environment.NewLine + string.Join(Environment.NewLine, details));
                    ClearSwitchFailure();
                    RadialRenderingSwitch.RadialRenderingSwitchResult result =
                        RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                    UpdateManifestPersistenceWarning(result);
                    if (!result.Succeeded)
                    {
                        m_SwitchFailureReason = result.Reason;
                        m_SwitchFailureStage = RadialRenderingSwitch.DescribeStage(result.FailedAt);
                        m_SwitchFailureTarget = result.TargetAsset;
                        m_SwitchCompletedWithWarnings = result.IsCompleted;
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogError("[OmniManager] Retrying diagnostic Materials failed: " + exception);
                }
                finally
                {
                    m_SwitchPending = false;
                    // 何も変えずに戻ったとき（診断の数が減っていないとき）は再走査しません。
                    // この画面を前面にするたびに全Materialの走査が走り、コピー操作の後などに固まって見えたためです。
                    if (retried)
                    {
                        InvalidateRadialSwitchState();
                        RefreshAllTabs();
                    }

                    Repaint();
                }
            });
        }

        private void OnDisable()
        {
            CancelSceneDependentTabRefresh();
            UnsubscribeRadialStateEvents();
            OmniAiConversionCoordinator.Shared.Changed -= OnAiConversionChanged;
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

        /// <summary>直近のRepaintで描いたタブバーの矩形です。通知の有無で動かないことの検証に使います。</summary>
        internal Rect TabBarRectForTesting { get; private set; }

        /// <summary>Repaintまで描画が進んだ回数です。検証が描画の完了を待つために使います。</summary>
        internal int RepaintCountForTesting { get; private set; }

        /// <summary>検証が通知パネルへ足す通知です。通常は空で、製品の表示には影響しません。</summary>
        internal List<OmniManagerNotice> InjectedNoticesForTesting { get; } = new List<OmniManagerNotice>();

        private void OnGUI()
        {
            using (OmniManagerStyle.Scope())
            {
            DrawRadialSwitchBar();
            DrawTabBar();
            if (Event.current.type == EventType.Repaint)
            {
                TabBarRectForTesting = GUILayoutUtility.GetLastRect();
                RepaintCountForTesting++;
            }

            if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
            {
                m_Tabs[m_SelectedTabIndex].OnGUI();
            }

            DrawGuideHint();
            }
        }

        /// <summary>
        /// ラジオボタンの実測幅です。固定pxだと言語によって文字幅が大きく変わり、
        /// 日本語基準の値では英語表示（"Logarithmic Rendering"等）で切れます。
        /// </summary>
        private static float RadioButtonWidth(string label)
        {
            return EditorStyles.radioButton.CalcSize(new GUIContent(label)).x + 4f;
        }

        /// <summary>左ヘッダの行数です。通知で増減させないため、条件付きの行は持ちません。</summary>
        private const int HeaderRows = 8;
        private const float HeaderRowHeight = 20f;
        private const float HeaderLabelWidth = 92f;
        private const float HeaderCurrentMinWidth = 170f;
        private const float HeaderPadding = 28f;
        private const float NoticeGutter = 4f;
        private const float NoticePanelMinWidth = 220f;
        private const float NoticePanelMaxWidth = 640f;
        // 切替の失敗理由（箇条書きを含む）が、ヘッダの高さに収まらずスクロールの奥に隠れないための最低高さです。
        private const float NoticePanelMinHeight = 160f;

        /// <summary>通知パネルを下に置く（狭い幅の）ときの表示行数です。</summary>
        private const int StackedNoticeRows = 8;

        [NonSerialized]
        private List<OmniManagerNotice> m_Notices;

        [NonSerialized]
        private Vector2 m_NoticeScroll;

        [NonSerialized]
        private float m_NoticeTextWidth;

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
        /// <para>
        /// 条件付きの警告・通知は縦の通常フローへ積まず、固定寸法の通知パネルへ集めます。
        /// 通知の有無でヘッダの高さが変わると、下のタブ本体の位置が動くためです。
        /// パネルは幅に余裕があればヘッダの右、なければヘッダの下に置き、どちらでも高さは固定です。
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

            // 通知はLayoutイベントで組み立て、同じ描画のRepaintや入力イベントでは同じ一覧を使います
            // （イベントごとに項目数が変わるとIMGUIのレイアウトが食い違うため）。
            if (m_Notices == null || Event.current.type == EventType.Layout)
            {
                RebuildNotices(in state, materials);
            }

            float headerWidth = MeasureHeaderWidth();
            bool beside = OmniManagerNoticeLayout.PlacesBeside(
                position.width, headerWidth, NoticePanelMinWidth, NoticeGutter);
            float boxHeight = OmniManagerNoticeLayout.BoxHeight(
                HeaderRows, HeaderRowHeight, EditorGUIUtility.standardVerticalSpacing,
                EditorStyles.helpBox.padding.vertical);

            using (new EditorGUILayout.HorizontalScope())
            {
                // 右に置くときは、ヘッダを実測幅で止めて通知パネルをその隣へ詰め、余白は右端へ逃がします。
                // 窓が広いときにヘッダを伸ばすと、通知が右端へ離れて読みにくくなります。
                GUILayoutOption[] headerOptions = beside
                    ? new[] { GUILayout.Width(headerWidth), GUILayout.Height(boxHeight) }
                    : new[] { GUILayout.Height(boxHeight) };
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, headerOptions))
                {
                    DrawSwitchControls(in state, in composition, scope, materials);
                }

                if (beside)
                {
                    GUILayout.Space(NoticeGutter);
                    float panelWidth = OmniManagerNoticeLayout.PanelWidth(
                        position.width, headerWidth, NoticePanelMinWidth,
                        NoticePanelMaxWidth, NoticeGutter);
                    DrawNoticePanel(panelWidth, boxHeight);
                    GUILayout.FlexibleSpace();
                }
            }

            if (!beside)
            {
                float stackedHeight = OmniManagerNoticeLayout.BoxHeight(
                    StackedNoticeRows, HeaderRowHeight,
                    EditorGUIUtility.standardVerticalSpacing,
                    EditorStyles.helpBox.padding.vertical);
                DrawNoticePanel(0f, stackedHeight);
            }
        }

        /// <summary>左ヘッダが必要とする幅です。通知パネルを右に置けるかの判断に使います。</summary>
        private static float MeasureHeaderWidth()
        {
            float scopeRow = HeaderLabelWidth +
                RadioButtonWidth(OmniL10n.Tr("Loaded Scenes")) +
                RadioButtonWidth(OmniL10n.Tr("Project-wide (writable Assets)"));
            float modeRow = HeaderLabelWidth +
                RadioButtonWidth(OmniL10n.Tr("Standard Rendering")) +
                RadioButtonWidth(OmniL10n.Tr("Logarithmic Rendering")) +
                8f + HeaderCurrentMinWidth;
            return Mathf.Max(scopeRow, modeRow) + HeaderPadding;
        }

        private static void DrawInfoLine(string text)
        {
            EditorGUILayout.LabelField(
                new GUIContent(text, text), EditorStyles.miniLabel,
                GUILayout.Height(HeaderRowHeight));
        }

        /// <summary>
        /// ヘッダ左の固定8行です。行の有無は状態で変えません（変える情報は通知パネルへ）。
        /// </summary>
        private void DrawSwitchControls(
            in RadialRenderingSwitch.State state,
            in MaterialRenderingComposition composition,
            MaterialScanScope scope,
            MaterialsTab materials)
        {
            using(new EditorGUILayout.HorizontalScope(GUILayout.Height(HeaderRowHeight)))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Material Rendering Switch"),EditorStyles.boldLabel,
                    GUILayout.Height(HeaderRowHeight));
                GUILayout.FlexibleSpace();
                var recoveryStore = AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(OmniGeneratedAssetPaths.MaterialMappingPath);
                int pendingRecovery = OmniMaterialRecoveryActions.CountPending(recoveryStore);
                if (pendingRecovery > 0)
                {
                    bool canRecover = !Application.isPlaying && !EditorApplication.isCompiling && !EditorApplication.isUpdating && !m_SwitchPending;
                    using (new EditorGUI.DisabledScope(!canRecover))
                    {
                        if (GUILayout.Button(new GUIContent(OmniL10n.Tr("Recover Materials"),
                            OmniL10n.Tr("Recover interrupted Material restores whose saved contents can be verified.")), EditorStyles.miniButton))
                            RequestMaterialRecovery();
                    }
                }
                bool canFix=m_HasDiagnosticProblem&&!Application.isPlaying&&!EditorApplication.isCompiling&&
                    !EditorApplication.isUpdating&&!m_SwitchPending&&materials!=null&&!materials.ScopeRefreshPending;
                using(new EditorGUI.DisabledScope(!canFix))
                {
                    if(GUILayout.Button(new GUIContent(OmniL10n.Tr("Fix"),
                           OmniL10n.Tr("Apply logarithmic rendering again to the selected scope (converts the remaining Materials and adds RadialCameras).")),
                           EditorStyles.miniButton,GUILayout.Width(56f)))
                    {
                        RequestSwitch(RadialRenderingSwitch.RenderingMode.Logarithmic,scope);
                    }
                }
            }

            using(new EditorGUILayout.HorizontalScope(GUILayout.Height(HeaderRowHeight)))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Target scope:"),GUILayout.Width(HeaderLabelWidth));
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
                DrawGuideHighlight(GuideProjectLogarithmicRendering,GUILayoutUtility.GetLastRect());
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

            using(new EditorGUILayout.HorizontalScope(GUILayout.Height(HeaderRowHeight)))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Rendering mode:"),GUILayout.Width(HeaderLabelWidth));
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
                    DrawGuideHighlight(GuideProjectLogarithmicRendering, GUILayoutUtility.GetLastRect());
                    if (newRadial && !radialSelected)
                    {
                        if (s_GuideTarget == GuideLogarithmicRendering ||
                            s_GuideTarget == GuideProjectLogarithmicRendering) s_GuideTarget = null;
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
                string currentText=OmniL10n.Tr("Current: {0}",actualMode);
                EditorGUILayout.LabelField(
                    new GUIContent(currentText,currentText),EditorStyles.miniLabel,
                    GUILayout.MinWidth(HeaderCurrentMinWidth));
                GUILayout.FlexibleSpace();
            }

            DrawGrassContinuation(scope, materials);
            DrawDiagnosticRows(in state,in composition,scope);
            DrawRenderingModeSetting();
        }

        private GrassSwitchIntent m_GrassIntent;
        private string m_GrassIntentReadError;

        private void DrawGrassContinuation(MaterialScanScope scope, MaterialsTab materials)
        {
            // Layout と Repaint で、表示するコントロールの構成を揃える。
            if (Event.current.type == EventType.Layout)
            {
                m_GrassIntent = null;
                m_GrassIntentReadError = null;
                try
                {
                    m_GrassIntent = GrassManagerSession.Open(GrassProjectRoot);
                }
                catch (Exception error) when (error is System.IO.IOException ||
                    error is UnauthorizedAccessException || error is InvalidOperationException ||
                    error is FormatException || error is ArgumentException)
                {
                    m_GrassIntentReadError = error.Message;
                }
            }

            if (!string.IsNullOrEmpty(m_GrassIntentReadError))
                EditorGUILayout.HelpBox(m_GrassIntentReadError, MessageType.Error);
            if (m_GrassIntent == null || m_GrassIntent.Current == GrassSwitchIntent.Phase.Restored) return;

            var phase = m_GrassIntent.Current;
            if (phase == GrassSwitchIntent.Phase.ApplyRequested)
            {
                EditorGUILayout.HelpBox(OmniL10n.Tr("Grass conversion was interrupted during application. Inspect the switch log before recovering."), MessageType.Warning);
                return;
            }

            bool restore = phase == GrassSwitchIntent.Phase.Applied || phase == GrassSwitchIntent.Phase.RestoreRequested;
            if (m_GrassIntent.TargetScope != GrassScope(scope))
            {
                EditorGUILayout.HelpBox(OmniL10n.Tr("Select the original Grass switch scope to continue: {0}",
                    m_GrassIntent.TargetScope == GrassSwitchIntent.Scope.ProjectAssets
                        ? OmniL10n.Tr("Project-wide (writable Assets)") : OmniL10n.Tr("Loaded Scenes")), MessageType.Info);
                return;
            }

            using (new EditorGUI.DisabledScope(m_SwitchPending || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode ||
                materials == null || materials.ScopeRefreshPending))
            {
                if (GUILayout.Button(restore ? OmniL10n.Tr("Restore Grass and standard rendering")
                    : OmniL10n.Tr("Continue Grass conversion"), EditorStyles.miniButton))
                    RequestSwitch(restore ? RadialRenderingSwitch.RenderingMode.Standard
                        : RadialRenderingSwitch.RenderingMode.Logarithmic, scope);
            }
        }

        private static string GrassProjectRoot => System.IO.Path.GetDirectoryName(Application.dataPath);

        private static GrassSwitchIntent.Scope GrassScope(MaterialScanScope scope) =>
            scope == MaterialScanScope.ProjectAssets ? GrassSwitchIntent.Scope.ProjectAssets : GrassSwitchIntent.Scope.LoadedScenes;

        /// <summary>診断 1 行の状態です。</summary>
        private enum CheckState { Neutral, Ok, Problem }

        /// <summary>
        /// 「対数レンダリングにしたつもりなのにできていない」を、設定の見直しなしで気付けるようにする診断の 4 行です
        /// （Material の変換、RadialCamera、URP の共有リソース、Scene BRG）。何も対数にしていないときは、標準が選ばれているだけなので
        /// 灰色の表示にし、警告しません。1 つでも ✖ があれば、見出しの横に「直す」ボタンを出します（対数への切替をやり直します）。
        /// 以前の状態の数の行・対象 Scene の行・カメラの行・Scene BRG の行は、行の説明（ツールチップ）へ移しました。
        /// </summary>
        private void DrawDiagnosticRows(
            in RadialRenderingSwitch.State state,
            in MaterialRenderingComposition composition,
            MaterialScanScope scope)
        {
            // Omni 自身が対数で書いた Material（ネイティブ）は切替の対象ではなく、標準のままでも対数なので、「対数にした」の判断に数えない。
            int convertedRadial = composition.RadialMaterials - composition.NativeMaterials;
            bool anyRadial = convertedRadial > 0 || composition.DiagnosticMaterials > 0 || state.CamerasWithRadialEnabled > 0;
            string materialsTip = OmniL10n.Tr(
                "State: Standard {0} / Logarithmic {1} / Diagnostic {2} / Unresolved {3} / Excluded {4}",
                composition.StandardMaterials, composition.RadialMaterials,
                composition.DiagnosticMaterials, composition.UnresolvedMaterials,
                composition.ExcludedMaterials) + "\n" + DescribeLoadedSceneTarget();

            bool noMaterials = composition.RadialMaterials + composition.StandardMaterials +
                composition.UnresolvedMaterials + composition.DiagnosticMaterials == 0;
            CheckState materialsState = !anyRadial || noMaterials
                ? CheckState.Neutral
                : composition.IsRadialComplete ? CheckState.Ok : CheckState.Problem;
            string materialsText = noMaterials
                ? OmniL10n.Tr("No Materials in the selected scope")
                : !anyRadial
                ? OmniL10n.Tr("Standard rendering (nothing is converted)")
                : composition.IsRadialComplete
                    ? OmniL10n.Tr("{0} Material(s) are logarithmic", composition.RadialMaterials)
                    : OmniL10n.Tr("{0} Material(s) are still standard", composition.StandardMaterials + composition.UnresolvedMaterials);

            int cameraProblems = state.CamerasWithRadialDisabled + state.CamerasWithoutRadial;
            CheckState camerasState = !anyRadial || state.CamerasTotal == 0
                ? CheckState.Neutral
                : cameraProblems == 0 ? CheckState.Ok : CheckState.Problem;
            string camerasText = state.CamerasTotal == 0
                ? OmniL10n.Tr("No cameras in the loaded Scenes")
                : cameraProblems == 0
                    ? OmniL10n.Tr("{0}/{1} camera(s) have an enabled RadialCamera", state.CamerasWithRadialEnabled, state.CamerasTotal)
                    : OmniL10n.Tr("{0} camera(s) have no enabled RadialCamera", cameraProblems);

            bool resourcesReady = OmniUniversalRendererResourceInstaller.TryValidateInstalled(out _) &&
                OmniSsaoResourceAdapter.TryValidateInstalled(out _);
            CheckState resourcesState = !anyRadial ? CheckState.Neutral : resourcesReady ? CheckState.Ok : CheckState.Problem;
            string resourcesText = resourcesReady
                ? OmniL10n.Tr("Omni versions installed (motion vectors, SSAO)")
                : OmniL10n.Tr("Not installed: set up in the Shaders tab");

            RadialSceneBrgReadiness readiness = RadialSceneBrgEditorIntegration.CurrentReadiness;
            bool brgOk = readiness == RadialSceneBrgReadiness.Ready || readiness == RadialSceneBrgReadiness.NotRequiredLegacy;
            CheckState brgState = !anyRadial ? CheckState.Neutral : brgOk ? CheckState.Ok : CheckState.Problem;
            string brgText = SceneBrgStatusText.Readiness(readiness);

            DrawDiagnosticRow(OmniL10n.Tr("Materials"), materialsState, materialsText, materialsTip);
            DrawDiagnosticRow(OmniL10n.Tr("RadialCamera"), camerasState, camerasText, DescribeState(in state));
            DrawDiagnosticRow(OmniL10n.Tr("URP resources"), resourcesState, resourcesText,
                OmniL10n.Tr("Camera motion vectors and SSAO must be the Omni versions for logarithmic rendering."));
            DrawDiagnosticRow(OmniL10n.Tr("Scene BRG"), brgState, brgText, brgText);

            m_HasDiagnosticProblem = materialsState == CheckState.Problem || camerasState == CheckState.Problem ||
                resourcesState == CheckState.Problem || brgState == CheckState.Problem;
        }

        [NonSerialized]
        private bool m_HasDiagnosticProblem;

        private static void DrawDiagnosticRow(string label, CheckState state, string text, string tooltip)
        {
            string mark = state == CheckState.Ok ? "✔" : state == CheckState.Problem ? "✖" : "–";
            Color color = state == CheckState.Ok
                ? new Color(0.3f, 0.85f, 0.3f)
                : state == CheckState.Problem ? new Color(0.95f, 0.45f, 0.2f) : new Color(0.6f, 0.6f, 0.6f);
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(HeaderRowHeight)))
            {
                var markStyle = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = color } };
                GUILayout.Label(mark, markStyle, GUILayout.Width(16f));
                EditorGUILayout.LabelField(new GUIContent(label, tooltip), EditorStyles.miniLabel, GUILayout.Width(HeaderLabelWidth));
                var textStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = state == CheckState.Neutral ? color : EditorStyles.miniLabel.normal.textColor } };
                EditorGUILayout.LabelField(new GUIContent(text, tooltip), textStyle);
            }
        }

        /// <summary>
        /// 通知パネルです。通知がなくても同じ寸法で表示し、内容が収まらないときはパネル内でスクロールします。
        /// <paramref name="width"/> が 0 以下ならヘッダの下に全幅で置きます。
        /// </summary>
        private void DrawNoticePanel(float width, float height)
        {
            GUILayoutOption widthOption = width > 0f
                ? GUILayout.Width(width)
                : GUILayout.ExpandWidth(true);
            float outerWidth = width > 0f ? width : position.width;
            m_NoticeTextWidth = Mathf.Max(60f, outerWidth - 64f);

            float panelHeight = Mathf.Max(height, NoticePanelMinHeight);
            using (new EditorGUILayout.VerticalScope(
                EditorStyles.helpBox, widthOption, GUILayout.Height(panelHeight)))
            {
                using (new EditorGUILayout.HorizontalScope(GUILayout.Height(HeaderRowHeight)))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Notifications ({0})", m_Notices.Count),
                        EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(m_Notices.Count == 0))
                    {
                        // 通知は1件ずつのコピーでは全体を伝えにくいので、すべてを1つの本文にまとめて入れます。
                        if (GUILayout.Button(OmniL10n.Tr("Copy all"), EditorStyles.miniButton,
                                GUILayout.ExpandWidth(false)))
                        {
                            GUIUtility.systemCopyBuffer = OmniManagerNoticeLayout.CopyAllText(m_Notices);
                        }
                    }
                }
                m_NoticeScroll = EditorGUILayout.BeginScrollView(m_NoticeScroll);
                if (m_Notices.Count == 0)
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("No notifications"), EditorStyles.miniLabel);
                }

                for (int index = 0; index < m_Notices.Count; index++)
                {
                    DrawNotice(m_Notices[index]);
                }

                EditorGUILayout.EndScrollView();
            }
        }

        private static GUIContent NoticeIcon(OmniNoticeSeverity severity)
        {
            string name = severity == OmniNoticeSeverity.Error
                ? "console.erroricon.sml"
                : severity == OmniNoticeSeverity.Warning
                    ? "console.warnicon.sml"
                    : "console.infoicon.sml";
            return new GUIContent(EditorGUIUtility.IconContent(name).image);
        }

        /// <summary>コピーには本文と詳細（箇条書き）をまとめて入れます。詳細を開いていなくても含めます。</summary>
        internal static string NoticeCopyText(OmniManagerNotice notice)
        {
            return string.IsNullOrEmpty(notice.Details)
                ? notice.Text
                : notice.Text + Environment.NewLine + notice.Details;
        }

        private void DrawNotice(OmniManagerNotice notice)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(NoticeIcon(notice.Severity), GUILayout.Width(18f), GUILayout.Height(16f));
                // 通知は利用者がコピーして共有できるよう、選択可能なラベルで出します。
                // SelectableLabelは自動で高さを決めないため、本文の幅から折り返し後の高さを求めます。
                GUIStyle textStyle = EditorStyles.wordWrappedMiniLabel;
                float actionWidth = notice.Action != null
                    ? EditorStyles.miniButton.CalcSize(new GUIContent(notice.ActionLabel)).x + 8f
                    : 0f;
                // コピーは失敗の理由を貼り付けて確認するための操作なので、どの通知にも付けます。
                GUIContent copyLabel = new GUIContent(OmniL10n.Tr("Copy"));
                float copyWidth = EditorStyles.miniButton.CalcSize(copyLabel).x + 8f;
                float textWidth = Mathf.Max(60f, m_NoticeTextWidth - 22f - actionWidth - copyWidth);
                EditorGUILayout.SelectableLabel(
                    notice.Text, textStyle,
                    GUILayout.Height(textStyle.CalcHeight(new GUIContent(notice.Text), textWidth)));
                if (GUILayout.Button(copyLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    GUIUtility.systemCopyBuffer = NoticeCopyText(notice);
                }
                if (notice.Action != null && GUILayout.Button(
                        notice.ActionLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    notice.Action();
                }
            }

            if (string.IsNullOrEmpty(notice.Details))
            {
                return;
            }

            m_ShowSwitchFailureDetails = EditorGUILayout.Foldout(
                m_ShowSwitchFailureDetails, OmniL10n.Tr("Details"));
            if (m_ShowSwitchFailureDetails)
            {
                GUIStyle style = EditorStyles.wordWrappedMiniLabel;
                float detailsHeight = style.CalcHeight(
                    new GUIContent(notice.Details), m_NoticeTextWidth);
                EditorGUILayout.SelectableLabel(
                    notice.Details, style, GUILayout.Height(detailsHeight));
            }
        }

        /// <summary>
        /// 通知パネルの項目を組み立てます。状態はSnapshotと保持済みの結果だけを読み、Scene走査はしません。
        /// 重大度の高い順に並べます。
        /// </summary>
        private void RebuildNotices(
            in RadialRenderingSwitch.State state, MaterialsTab materials)
        {
            m_Notices ??= new List<OmniManagerNotice>();
            m_Notices.Clear();

            CollectPlayModeNotice(m_Notices);
            string dotsWarning=Omni.Editor.Build.OmniDotsRadialGuard.DescribeDevelopmentWarnings();
            if(!string.IsNullOrEmpty(dotsWarning))
            {
                m_Notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Warning,dotsWarning));
            }
            if(!m_SwitchPending)
            {
                string guidance=OmniRadialSwitchGuidance.DescribeCached();
                if(!string.IsNullOrEmpty(guidance))
                {
                    m_Notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Info,guidance));
                }
            }
            RadialRenderingSwitch.State warningState =
                m_RadialSwitchStateCache != null &&
                m_RadialSwitchStateCache.HasUnreliableWarning
                    ? m_RadialSwitchStateCache.UnreliableState
                    : state;
            CollectUnresolvedNotice(in warningState, m_Notices);
            CollectVfxBackendNotice(in state, m_Notices);
            OmniVersionSupportNotices.Collect(m_Notices);
            OmniConversionGuaranteeNotices.Collect(m_Notices);
            CollectSwitchFailureNotice(m_Notices);
            CollectSceneBrgFailureNotice(m_Notices);
            CollectSceneBrgForwardNotice(m_Notices);
#if OMNI_DEVELOPMENT
            OmniDevelopmentSwitchNotice.Collect(m_Notices);
#endif
            CollectAiConversionNotice(m_Notices);
            if (!string.IsNullOrEmpty(m_ManifestPersistenceWarning))
            {
                m_Notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    m_ManifestPersistenceWarning,
                    actionLabel: OmniL10n.Tr("manifest保存を再試行"),
                    action: RetryManifestPersistence));
            }
            CollectOrphanSweepNotice(m_Notices);
            CollectSwitchMaintenanceNotices(m_Notices);
            materials?.CollectStatusNotices(m_Notices);
            m_Notices.AddRange(InjectedNoticesForTesting);

            OmniManagerNoticeLayout.SortBySeverity(m_Notices);
        }

        /// <summary>
        /// 自作Shaderの AI 変換依頼の件数を通知にします。コーディネータが覚えた件数を読むだけで、判定も走査もしません。
        /// 依頼中と、変換済み・未確認（利用者の確認待ち）が1件でもあれば Info で出し、Shaders タブへ移る操作を付けます。
        /// </summary>
        private void CollectAiConversionNotice(List<OmniManagerNotice> notices)
        {
            OmniAiConversionCoordinator coordinator = OmniAiConversionCoordinator.Shared;
            int pending = coordinator.PendingRequestCount;
            int unconfirmed = coordinator.UnconfirmedCount;

            // 切替が「完了」でも、対応不可・変換不能と判定された自作 Shader の面は、Radial で正しく描かれない
            // （Scene の深度を読む水の Shader は、水面が消える）。診断表示の件数 0 とは別に、警告で知らせる。
            int notSupported = coordinator.NotSupportedCount;
            int notConvertible = coordinator.NotConvertibleCount;
            if (notSupported > 0 || notConvertible > 0)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    OmniL10n.Tr("Custom Shaders judged not supported by AI: {0} / not convertible: {1}. Surfaces that use them may be missing or drawn wrongly in logarithmic rendering, even if the switch completed.", notSupported, notConvertible),
                    actionLabel: OmniL10n.Tr("Open Shaders tab"),
                    action: SelectTab<ShadersTab>));
            }

            if (pending <= 0 && unconfirmed <= 0)
            {
                return;
            }

            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Info,
                OmniL10n.Tr("AI requests pending: {0} / Converted, not confirmed: {1}", pending, unconfirmed),
                actionLabel: OmniL10n.Tr("Open Shaders tab"),
                action: SelectTab<ShadersTab>));
        }

        private void OnAiConversionChanged()
        {
            // 通知は結果の表示更新だけに使い、ここから判定や走査を始めません。
            Repaint();
        }

        /// <summary>
        /// Shaders タブを開き、元のShaderの行を選びます（Materials タブの「ShadersタブでAI変換を依頼」から）。
        /// 一覧に無ければ「Assets全体」で走査し直して選びます。
        /// </summary>
        internal void OpenShaderRow(string sourceShaderPath)
        {
            if (string.IsNullOrEmpty(sourceShaderPath))
            {
                return;
            }

            SelectTab<ShadersTab>();
            TabForTesting<ShadersTab>()?.FocusSource(sourceShaderPath);
            Repaint();
        }

        /// <summary>直前の切替で自動的に行った整備（古い切替記録の整理、URP共有resourceの接続）を通知にします。</summary>
        private static void CollectSwitchMaintenanceNotices(List<OmniManagerNotice> notices)
        {
            string reconciled=RadialRenderingSwitch.LastLedgerReconcileSummary;
            if(!string.IsNullOrEmpty(reconciled))
            {
                notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Info,reconciled));
            }
            string resourceWarning=RadialRenderingSwitch.LastRendererResourceWarning;
            if(!string.IsNullOrEmpty(resourceWarning))
            {
                notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Warning,resourceWarning));
            }
        }

        /// <summary>
        /// 元を失った生成物の掃除の結果を通知にします。
        /// 参照中で残したもの・削除に失敗したものがあれば警告にします。
        /// </summary>
        private static void CollectOrphanSweepNotice(List<OmniManagerNotice> notices)
        {
            RadialOrphanGeneratedAssetSweeper.Result result =
                RadialOrphanGeneratedAssetSweeper.LastResult;
            if (result == null || (!result.HasWork && result.Unverifiable == 0 && result.SkipReason == null))
            {
                return;
            }

            if (result.SkipReason != null)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Info,
                    OmniL10n.Tr("Orphaned generated assets: cleanup skipped ({0})", result.SkipReason)));
                return;
            }

            string text = OmniL10n.Tr(
                "Orphaned generated assets: moved to trash {0} / kept (referenced) {1} / " +
                "unverifiable {2} / failed {3}",
                result.Trashed.Count, result.KeptReferenced, result.Unverifiable, result.Failed.Count);
            if (result.KeptReferenced > 0 || result.Failed.Count > 0)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    text + "\n" + OmniL10n.Tr("See the Console for the paths and referrers.")));
            }
            else
            {
                notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Info, text));
            }
        }

        /// <summary>切替の失敗、または診断表示つきの完了を通知にします。長い詳細は折りたたみにします。</summary>
        private void CollectSwitchFailureNotice(List<OmniManagerNotice> notices)
        {
            if(string.IsNullOrEmpty(m_SwitchFailureReason))
            {
                return;
            }

            string firstLine=m_SwitchFailureReason.Split('\n')[0].Trim();
            string target=string.IsNullOrEmpty(m_SwitchFailureTarget)
                ?string.Empty:" / "+m_SwitchFailureTarget;
            string details=m_SwitchFailureReason.Contains("\n")?m_SwitchFailureReason:null;
            if(m_SwitchCompletedWithWarnings)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    OmniL10n.Tr(
                        "Switched to logarithmic rendering. Materials that cannot be converted are shown with the diagnostic Shader: {0}",
                        firstLine),
                    details: details));
            }
            else if(string.IsNullOrEmpty(m_SwitchFailureStage))
            {
                // 段階が無いのは、切替を始める前に戻った場合です（何も変わっていません）。
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    OmniL10n.Tr(
                        "Rendering switch did not start: {0}",
                        firstLine),
                    details: details));
            }
            else
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Error,
                    OmniL10n.Tr(
                        "Rendering switch did not complete at {0}{1}: {2}",
                        m_SwitchFailureStage,target,firstLine),
                    details: details));
            }
        }

        /// <summary>
        /// BRG backendで準備が失敗しているとき、原因の段階・元Material・理由を通知にします。
        /// 失敗中のScene BRGはRendererの引き継ぎと更新を止めたまま（Fail Closed）であり、
        /// Material切替の成否とは別の結果です。
        /// </summary>
        private void CollectSceneBrgFailureNotice(List<OmniManagerNotice> notices)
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
            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Error,
                OmniL10n.Tr(
                    "Scene BRG preparation failed at {0}: {1} — {2} Until preparation succeeds, Scene BRG does not take over or update Renderers (Fail Closed). This is separate from the material switch result.",
                    SceneBrgStatusText.Stage(failure.Stage),
                    SceneBrgStatusText.OrUnknown(failure.SourceMaterialPath),
                    firstLine),
                actionLabel: OmniL10n.Tr("Open Scene BRG tab"),
                action: SelectTab<SceneBrgTab>));
        }
        /// <summary>
        /// URP の Forward の Renderer で描く Camera があり、Scene BRG を止めて Legacy で描いているとき、その理由を知らせます。
        /// 失敗ではありません。標準の URP でも、Forward では BRG の物体に点光源・スポットライトとその影が当たらない制限があり、
        /// Omni はそれを避けて通常の描画へ戻しています。
        /// </summary>
        private static void CollectSceneBrgForwardNotice(List<OmniManagerNotice> notices)
        {
            if (!OmniForwardLightingNotice.IsActive)
            {
                return;
            }

            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Info,
                OmniForwardLightingNotice.Text(OmniL10n.IsJapaneseEnvironment()),
                actionLabel: OmniL10n.Tr("Open Known Behaviours"),
                action: OmniKnownBehaviorsGuide.Open));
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

        private void OnConversionVerdictsChanged()
        {
            // 判定は生成の門の中で記録されます。ここでは通知パネルを描き直すだけです。
            Repaint();
        }

        /// <summary>
        /// Play モード中はラジオボタンを無効化していることと、その理由を通知にします。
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
        private static void CollectPlayModeNotice(List<OmniManagerNotice> notices)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            GUIContent content = OmniL10n.TrContent(
                "Cannot switch during Play Mode",
                "During Play Mode, Radial-target materials are temporarily replaced with runtime " +
                "clones, so the material scan results cannot be trusted. The switch controls are also " +
                "disabled because any change would be discarded when Play Mode ends. You can check the " +
                "correct selection state after exiting Play Mode.");
            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Info, content.text, content.tooltip));
        }

        /// <summary>
        /// 元マテリアルを解決できないスロットがある場合に警告にします。
        /// <para>
        /// 以前はこれがコンソールの <c>Debug.LogWarning</c> にしか出ておらず、
        /// 「なぜ 標準レンダリングが選べないのか」がコンソールを見ない限り分からない
        /// 詰みの原因になりました（sourceGuid 追跡導入前に生成されたマテリアルが
        /// 永久に解決できなかった実例）。同じ理由で今後また詰まっても、
        /// ここを見れば原因がすぐ分かるようにしておきます。
        /// </para>
        /// </summary>
        private static void CollectUnresolvedNotice(
            in RadialRenderingSwitch.State state, List<OmniManagerNotice> notices)
        {
            System.Collections.Generic.List<string> unresolved = state.Materials.Unresolved;
            if (unresolved == null || unresolved.Count == 0) return;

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

            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Warning,
                OmniL10n.Tr("⚠ {0} unresolved", unresolved.Count).TrimStart('⚠', ' '),
                detail.ToString()));
        }

        private static void CollectVfxBackendNotice(
            in RadialRenderingSwitch.State state, List<OmniManagerNotice> notices)
        {
            RadialVfxSceneState vfx = state.Materials.Vfx;
            if (vfx.RequiredAssets == 0 || vfx.IsReady) return;

            string detail = string.IsNullOrWhiteSpace(vfx.LastError)
                ? OmniL10n.Tr(
                    "The VFX backend will be generated when Logarithmic Rendering is selected.")
                : vfx.LastError;
            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Warning,
                OmniL10n.Tr(
                    "⚠ VFX {0}: ready {1}/{2}",
                    vfx.Backend,
                    vfx.ReadyAssets,
                    vfx.RequiredAssets).TrimStart('⚠', ' '),
                detail));
        }

        private static string DescribeState(in RadialRenderingSwitch.State state)
        {
            int camerasWithRadial = state.CamerasWithRadialEnabled + state.CamerasWithRadialDisabled;
            // 最初からRadialのスロットは、適用済みには数えない（標準へ戻す対象ではない）が、
            // 表示の「対応済み」には含める。含めないと、ネイティブだけのSceneが「Materials 0/0」になる（UB-009）。
            string text = OmniL10n.Tr(
                "Cameras {0}/{1} ・ Materials {2}/{3}",
                state.CamerasWithRadialEnabled, state.CamerasTotal,
                state.Materials.AppliedSlots + state.Materials.NativeRadialSlots,
                state.Materials.AppliedSlots + state.Materials.ApplicableSlots +
                    state.Materials.UnwarpedSlots + state.Materials.NativeRadialSlots);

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
        private void RequestMaterialRecovery()
        {
            if (m_SwitchPending || Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            m_SwitchPending = true;
            ClearSwitchFailure();
            Repaint();
            ScheduleDelayCall(() => {
                if (this == null) return;
                try
                {
                    var store = AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(OmniGeneratedAssetPaths.MaterialMappingPath);
                    var outcome = OmniMaterialRecoveryActions.Recover(store, OmniMaterialShaderSwitchService.RecoverInterruptedRestore);
                    if (!string.IsNullOrEmpty(outcome.Reason))
                    {
                        m_SwitchFailureReason = outcome.Reason;
                        m_SwitchFailureStage = null;
                        m_SwitchFailureTarget = null;
                        m_SwitchCompletedWithWarnings = false;
                        m_ShowSwitchFailureDetails = true;
                    }
                }
                catch (Exception error)
                {
                    m_SwitchFailureReason = error.ToString();
                    m_ShowSwitchFailureDetails = true;
                    Debug.LogError("[OmniManager] Material recovery failed: " + error);
                }
                finally
                {
                    m_SwitchPending = false;
                    RefreshAllTabs();
                    Repaint();
                }
            });
        }

        private void RequestSwitch(
            RadialRenderingSwitch.RenderingMode mode,MaterialScanScope scope)
        {
            if (m_SwitchPending)
            {
                return;
            }

#if OMNI_DEVELOPMENT
            // 開発リポジトリでは、切替が追跡中の元データを書き換えてgitの差分になることを先に確認する。
            if(mode==RadialRenderingSwitch.RenderingMode.Logarithmic&&
                !OmniDevelopmentSwitchNotice.ConfirmSwitchToRadial())
            {
                return;
            }
#endif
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
                    if (TryHandleGrassSwitch(mode, scope)) return;
                    string refusal=null;
                    RadialRenderingSwitch.RadialRenderingSwitchResult? result =
                        mode == RadialRenderingSwitch.RenderingMode.Standard
                            ? SwitchToUnityIfReliable(scope)
                            : SwitchToRadialIfReliable(scope,out refusal);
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
                            // 失敗の理由（箇条書き）は折りたたみの中にあるため、開いた状態で見せます。
                            m_ShowSwitchFailureDetails=true;
                        }
                    }
                    else if(!string.IsNullOrEmpty(refusal))
                    {
                        // 何もせず戻った理由を通知に残します。押しても何も起きない状態にしないためです。
                        m_SwitchFailureReason=refusal;
                        m_SwitchFailureStage=null;
                        m_SwitchFailureTarget=null;
                        m_SwitchCompletedWithWarnings=false;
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
                    OmniSwitchActivity.Begin(OmniL10n.Tr("Omni: Updating Omni Manager"));
                    try
                    {
                        OmniSwitchActivity.Report(OmniL10n.Tr("Scanning Materials and Scenes"), 0, 0);
                        RefreshAllTabs();
                    }
                    catch (Exception refreshException)
                    {
                        Debug.LogError(
                            "[OmniManager] Post-switch refresh failed: " + refreshException);
                    }
                    finally
                    {
                        OmniSwitchActivity.End();
                    }

                    Repaint();
                }
            });
        }

        private bool TryHandleGrassSwitch(RadialRenderingSwitch.RenderingMode mode, MaterialScanScope scope)
        {
            var materials = MaterialsTabForTesting;
            if (materials == null || materials.ScopeRefreshPending || materials.ScanScope != scope ||
                EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(OmniL10n.Tr("The selected scope or Editor state changed. Wait for the scan, then try the switch again."));

            var result = GrassManagerOperation.SwitchRendering(
                mode == RadialRenderingSwitch.RenderingMode.Logarithmic, scope);
            switch (result)
            {
                case GrassManagerOperation.Result.ExistingSwitch:
                    return false;
                case GrassManagerOperation.Result.AwaitingCompilation:
                    ShowNotification(new GUIContent(OmniL10n.Tr("Grass files were generated. After compilation, select Continue Grass conversion.")));
                    break;
                case GrassManagerOperation.Result.AppliedWithConversionErrors:
                    m_SwitchFailureReason = OmniL10n.Tr("Grass was applied with material conversion errors. See the Console for details.");
                    m_SwitchCompletedWithWarnings = true;
                    m_ShowSwitchFailureDetails = true;
                    break;
                case GrassManagerOperation.Result.Applied:
                case GrassManagerOperation.Result.Restored:
                    break;
                default:
                    throw new InvalidOperationException("Unexpected Grass Manager switch result: " + result);
            }
            return true;
        }

        private string DescribeLoadedSceneTarget()
        {
            if(m_Tabs!=null&&m_Tabs.Length>0&&m_Tabs[0] is MaterialsTab materials)
            {
                if(materials.ScanScope==MaterialScanScope.ProjectAssets)
                {
                    return OmniL10n.Tr(
                        "Target: {0} writable Material(s) under Assets / Excluded: {1}",
                        materials.SwitchTargetCount,
                        materials.ExcludedMaterialCount);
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
            MaterialScanScope scope,out string refusal)
        {
            refusal=null;
            MaterialsTab materials=MaterialsTabForTesting;
            if(materials==null||materials.ScopeRefreshPending)
            {
                refusal=OmniL10n.Tr("The material scan is not finished yet. Wait a moment, then press the button again.");
                return null;
            }
            if (m_RadialSwitchStateCache == null ||
                !m_RadialSwitchStateCache.TryRefreshImmediately(out RadialRenderingSwitch.State cameraState))
            {
                refusal=OmniL10n.Tr("The camera state could not be read yet. Wait for the scene to finish loading, then press the button again.");
                return null;
            }

            bool materialsDone=materials.RenderingCompositionSnapshot.IsRadialComplete;
            if(IsRadialSelected(materialsDone,in cameraState))
            {
                // すでに対数の状態なので、押しても変えるものが無いことを示す理由は出しません。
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
            OmniMaterialShaderSwitchService.Plan preview;
            OmniSwitchActivity.Begin(OmniL10n.Tr("Omni: Checking Materials before the switch"));
            try
            {
                preview=OmniMaterialShaderSwitchService.Analyze(targets);
            }
            finally
            {
                OmniSwitchActivity.End();
            }
            string message=OmniL10n.Tr(
                "Project-wide Material switch will update writable assets under Assets.\n\n"+
                "Change targets: {0}\nDiagnostic candidates before generation: {1}\n"+
                "Excluded (unsupported Shader; read-only, embedded or generated): {2}\n\nContinue?",
                targets.Count,preview.DiagnosticItems.Count,
                materials.ExcludedMaterialCount);
            return EditorUtility.DisplayDialog(
                OmniL10n.Tr("Confirm Project Material Switch"),
                message,OmniL10n.Tr("Continue"),OmniL10n.Tr("Cancel"));
        }

        private static List<Material> CollectProjectSwitchMaterials(MaterialsTab materials) =>
            CollectSwitchMaterials(materials.MaterialEntriesForTesting);

        private static List<Material> CollectSwitchMaterials(IReadOnlyList<MaterialEntry> entries)
        {
            var result=new List<Material>();
            var seen=new HashSet<Material>();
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
            RadialOrphanGeneratedAssetSweeper.Finished += Repaint;
            RadialSceneBrgEditorIntegration.PreparationStatusChanged +=
                OnSceneBrgPreparationStatusChanged;
            Omni.Converter.Guarantees.OmniConversionGuarantee.Changed += OnConversionVerdictsChanged;
        }

        private void UnsubscribeRadialStateEvents()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            RadialOrphanGeneratedAssetSweeper.Finished -= Repaint;
            RadialSceneBrgEditorIntegration.PreparationStatusChanged -=
                OnSceneBrgPreparationStatusChanged;
            Omni.Converter.Guarantees.OmniConversionGuarantee.Changed -= OnConversionVerdictsChanged;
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

        internal TTab TabForTesting<TTab>() where TTab : class, IOmniManagerTab
        {
            if (m_Tabs != null)
            {
                for (int index = 0; index < m_Tabs.Length; index++)
                {
                    if (m_Tabs[index] is TTab tab)
                    {
                        return tab;
                    }
                }
            }

            return null;
        }

        internal void SelectTabForTesting<TTab>() where TTab : IOmniManagerTab => SelectTab<TTab>();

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
            // 切替の途中で起きたシーンの開閉は、切替の結果を消す理由になりません。
            // 途中で消すと、失敗の理由が一度も見えないまま終わります。
            if(m_SwitchPending)
            {
                return;
            }

            m_SwitchCompletedWithWarnings=false;
            m_SwitchFailureReason=null;
            m_SwitchFailureStage=null;
            m_SwitchFailureTarget=null;
            m_ShowSwitchFailureDetails=false;
            m_SwitchFailureDetailsScroll=Vector2.zero;
        }

        private static GUIStyle s_TabStyle;

        /// <summary>タブ用スタイルです。選択中は本文と同じ背景・太字、非選択は背景なしで薄い文字にします。</summary>
        private static GUIStyle GetTabStyle()
        {
            if (s_TabStyle == null)
            {
                s_TabStyle = new GUIStyle(EditorStyles.toolbarButton)
                {
                    padding = new RectOffset(14, 14, 0, 2),
                    alignment = TextAnchor.MiddleCenter,
                    fixedHeight = 0f,
                };
                bool pro = EditorGUIUtility.isProSkin;
                Color dim = pro ? new Color(0.65f, 0.65f, 0.65f) : new Color(0.35f, 0.35f, 0.35f);
                Color bright = pro ? new Color(0.95f, 0.95f, 0.95f) : Color.black;
                Texture2D selectedBg = MakeTabTexture(
                    pro ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.76f, 0.76f, 0.76f));
                Texture2D hoverBg = MakeTabTexture(
                    pro ? new Color(0.28f, 0.28f, 0.28f) : new Color(0.68f, 0.68f, 0.68f));
                var none = new GUIStyleState { textColor = dim };
                s_TabStyle.normal = none;
                s_TabStyle.hover = new GUIStyleState { textColor = bright, background = hoverBg };
                s_TabStyle.active = s_TabStyle.hover;
                s_TabStyle.onNormal = new GUIStyleState { textColor = bright, background = selectedBg };
                s_TabStyle.onHover = s_TabStyle.onNormal;
                s_TabStyle.onActive = s_TabStyle.onNormal;
            }
            // OmniManagerStyle.Scope が toolbarButton の文字だけ大きくするので、毎回合わせる。
            s_TabStyle.fontSize = EditorStyles.toolbarButton.fontSize;
            return s_TabStyle;
        }

        private static Texture2D MakeTabTexture(Color color)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        private void DrawTabBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUIStyle tabStyle = GetTabStyle();
                Color accent = EditorGUIUtility.isProSkin
                    ? new Color32(0x3A, 0x79, 0xBB, 0xFF)
                    : new Color32(0x2D, 0x6D, 0xB5, 0xFF);
                int newIndex = m_SelectedTabIndex;
                for (int i = 0; i < m_Tabs.Length; i++)
                {
                    bool selected = i == m_SelectedTabIndex;
                    bool clicked = GUILayout.Toggle(selected, m_Tabs[i].DisplayName, tabStyle,
                        GUILayout.ExpandWidth(false));
                    if (selected && Event.current.type == EventType.Repaint)
                    {
                        Rect r = GUILayoutUtility.GetLastRect();
                        EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2f, r.width, 2f), accent);
                    }
                    if (clicked && !selected)
                        newIndex = i;
                }

                if (newIndex != m_SelectedTabIndex)
                {
                    m_Tabs[m_SelectedTabIndex].OnDisable();
                    m_SelectedTabIndex = newIndex;
                    m_Tabs[m_SelectedTabIndex].OnEnable();
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button(OmniL10n.Tr("Report Issue"), EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                    Issues.OmniIssueReportWindow.CaptureAndOpen();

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
