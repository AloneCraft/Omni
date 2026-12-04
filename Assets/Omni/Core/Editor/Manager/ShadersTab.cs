using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Editor.Build;
using Omni.Editor.Manager.AiConversion;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    public sealed class ShadersTab : IOmniManagerTab
    {
        public string DisplayName => OmniL10n.Tr("Shaders");

        private List<ShaderEntry> m_Entries = new();
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        // Materials タブの「表示」と同じ 3 択（すべて／準備が必要／問題あり）。
        private enum DisplayFilter { All, NeedsPreparation, Problems }

        private DisplayFilter m_DisplayFilter;
        private bool m_ShowRendererResources;
        private readonly OmniUrpProfiles m_UrpProfiles = new OmniUrpProfiles();
        private bool m_ShowManualRendererResources;
        private RendererResourceReview m_ResourceReview;
        private int m_ScanScope; // 0=シーン使用中, 1=Assets全体
        private float m_LastRefreshTime;
        private EditorWindow m_HostWindow;
        private bool m_RefreshScheduled;
        private ShaderEntry m_SelectedEntry;

        // Shader Graph の視線の警告（変換器が直せない使い方）。元の Graph のパスごと。
        private readonly Dictionary<string, OmniGraphViewWarnings.Result> m_ViewWarnings =
            new Dictionary<string, OmniGraphViewWarnings.Result>(StringComparer.OrdinalIgnoreCase);

        private OmniGridView<ShaderEntry> m_Grid;

        // 自作 Shader の AI 変換依頼。状態は Refresh（描画の外）で更新し、描画は覚えた結果を読むだけです。
        private OmniAiConversionCoordinator m_AiCoordinatorOverride;
        private OmniAiConversionPanel m_AiPanel;
        private readonly HashSet<string> m_AiOwnedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string m_PendingFocusPath;
        private const float AiProblemMaxHeight = 320f;

        // パッチの無い VFX の欄（折りたたみ）と、取り込み直しの要求待ち。
        private bool m_ShowVfxPatch;
        private bool m_VfxReimportPending;
        private const int VfxListLimit = 10;

        public void OnEnable()
        {
            m_Grid ??= BuildGrid();
            OmniRadialGraphWarningAcknowledgements.Changed -= OnAcknowledgementsChanged;
            OmniRadialGraphWarningAcknowledgements.Changed += OnAcknowledgementsChanged;
            RadialVfxPatchCensus.Changed -= OnVfxCensusChanged;
            RadialVfxPatchCensus.Changed += OnVfxCensusChanged;
            AiCoordinator.Changed -= OnAiConversionChanged;
            AiCoordinator.Changed += OnAiConversionChanged;
            OmniCustomShaderConversionConfirmations.Changed -= OnCustomConfirmationsChanged;
            OmniCustomShaderConversionConfirmations.Changed += OnCustomConfirmationsChanged;
            // タブを切り替えるたびに走査しない。一覧は Scene・Project の変更の通知（OmniManagerWindow）と更新ボタンで更新される。
            if (!m_HasRefreshed)
            {
                Refresh();
            }
        }

        private bool m_HasRefreshed;

        private OmniAiConversionCoordinator AiCoordinator => m_AiCoordinatorOverride ?? OmniAiConversionCoordinator.Shared;

        // AI 変換依頼の状態が変わった（判定の完了、結果の取り込みなど）。描き直すだけで、ここから判定や走査は始めない。
        private void OnAiConversionChanged() => m_HostWindow?.Repaint();

        // 自作 Shader の確認済みの表は、このタブのボタンのほか、表の Inspector や Undo／Redo でも変わる。状態だけを表に合わせる。
        private void OnCustomConfirmationsChanged() => AiCoordinator.RecomputeAll();

        private void OnVfxCensusChanged() => m_HostWindow?.Repaint();

        // 確認済みの表は、このタブのボタンのほか、表の Inspector や Undo／Redo でも変わる。どの経路でも警告の件数と詳細を表に合わせる。
        private void OnAcknowledgementsChanged()
        {
            OmniGraphViewWarnings.ClearCache();
            RefreshViewWarnings();
            m_HostWindow?.Repaint();
        }

        private OmniGridView<ShaderEntry> BuildGrid()
        {
            var columns = new[]
            {
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Status"), 130f, minWidth: 110f),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Source Shader"), 220f, minWidth: 100f),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Relative Path"), 300f, minWidth: 150f, autoResize: true),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Usage"), 50f, minWidth: 50f, canResize: false),
            };
            var cellDrawers = new OmniGridView<ShaderEntry>.CellDrawer[]
            {
                DrawStatusCell,
                DrawShaderNameCell,
                DrawRelPathCell,
                DrawUsageCell,
            };

            // ヘッダーのクリックで並び替え、選んだ行の Ctrl+C でタブ区切りの 1 行をコピーする。
            var comparisons = new Comparison<ShaderEntry>[]
            {
                (left, right) => string.Compare(StatusLabel(left.Status), StatusLabel(right.Status), StringComparison.CurrentCulture),
                (left, right) => string.Compare(Path.GetFileName(left.SourcePath), Path.GetFileName(right.SourcePath), StringComparison.OrdinalIgnoreCase),
                (left, right) => string.Compare(left.SourcePath, right.SourcePath, StringComparison.OrdinalIgnoreCase),
                (left, right) => left.SceneUsageCount.CompareTo(right.SceneUsageCount),
            };
            var copyTexts = new Func<ShaderEntry, string>[]
            {
                entry => StatusLabel(entry.Status),
                entry => Path.GetFileName(entry.SourcePath),
                entry => entry.SourcePath,
                entry => entry.SceneUsageCount.ToString(),
            };
            var grid = new OmniGridView<ShaderEntry>(columns, cellDrawers, 18f, comparisons, copyTexts);
            grid.ItemDoubleClicked += OnItemDoubleClicked;
            grid.ItemSelected += entry =>
            {
                m_SelectedEntry = entry;
                m_HostWindow?.Repaint();
            };
            return grid;
        }

        private void OnItemDoubleClicked(ShaderEntry entry)
        {
            // .shader → Property Editor,  .shadergraph/.hlsl → AssetDatabase.OpenAsset
            string sourcePath = entry.Status == ShaderStatus.InvalidReference &&
                !string.IsNullOrEmpty(entry.ActualShaderPath)
                ? entry.ActualShaderPath
                : entry.SourcePath;
            bool srcIsSg = sourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            string omniPath = entry.OmniPath ?? string.Empty;
            bool omniIsSg = omniPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            bool srcText = sourcePath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || srcIsSg;
            bool omniText = omniPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || omniIsSg;

            var srcObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(sourcePath);
            var omniObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(omniPath);
            if (omniObj == null && !string.IsNullOrEmpty(omniPath))
            {
                // 未生成またはインポートエラー → ソースのみ開く
                Debug.LogWarning(OmniL10n.Tr("[ShadersTab] Omni shader not generated: {0}", entry.OmniPath));
            }
            OmniDockedInspector.OpenSideBySide(srcObj, omniObj, m_HostWindow, srcText, omniText);
        }

        public void OnDisable()
        {
            OmniRadialGraphWarningAcknowledgements.Changed -= OnAcknowledgementsChanged;
            RadialVfxPatchCensus.Changed -= OnVfxCensusChanged;
            AiCoordinator.Changed -= OnAiConversionChanged;
            OmniCustomShaderConversionConfirmations.Changed -= OnCustomConfirmationsChanged;
            if (m_VfxReimportPending)
            {
                EditorApplication.delayCall -= RunVfxReimport;
                m_VfxReimportPending = false;
            }
            if(m_RefreshScheduled)
            {
                EditorApplication.delayCall-=RunScheduledRefresh;
                m_RefreshScheduled=false;
            }
        }
        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;

        public void Refresh()
        {
            m_HasRefreshed=true;
            string selectedSource=m_SelectedEntry?.SourcePath;
            string selectedActual=m_SelectedEntry?.ActualShaderPath;
            m_Entries = m_ScanScope == 0
                ? OmniShaderScanner.ScanUsedInScene()
                : OmniShaderScanner.Scan(OmniShaderScanner.DefaultScanRoots);
            // シーン使用中の走査は Renderer を数えた順（辞書の順）で返り、作り直すたびに並びが変わる。
            // 並びが変わると、見えている行とクリックで選ばれる行がずれるので、マテリアルの一覧と同じくパス順にする。
            m_Entries.Sort((left,right)=>
            {
                int bySource=string.Compare(left.SourcePath,right.SourcePath,StringComparison.OrdinalIgnoreCase);
                return bySource!=0
                    ? bySource
                    : string.Compare(left.ActualShaderPath,right.ActualShaderPath,StringComparison.OrdinalIgnoreCase);
            });
            m_SelectedEntry=m_Entries.Find(entry=>
                string.Equals(entry.SourcePath,selectedSource,StringComparison.OrdinalIgnoreCase)&&
                string.Equals(entry.ActualShaderPath,selectedActual,StringComparison.OrdinalIgnoreCase));
            RefreshViewWarnings();
            RefreshAiConversion();
            m_LastRefreshTime = Time.realtimeSinceStartup;
        }

        // 自作 Shader の AI 変換依頼の状態を更新する（描画の外）。自作かどうかの判定と、元の指紋の比較、事前判定の順番待ちはコーディネータが行う。
        private void RefreshAiConversion()
        {
            try
            {
                var paths = new List<string>(m_Entries.Count);
                foreach (ShaderEntry entry in m_Entries)
                {
                    if (!string.IsNullOrEmpty(entry.SourcePath)) paths.Add(entry.SourcePath);
                }

                OmniAiConversionCoordinator coordinator = AiCoordinator;
                coordinator.Refresh(paths);
                m_AiOwnedSources.Clear();
                foreach (string path in paths)
                {
                    if (coordinator.IsUserOwnedCached(path)) m_AiOwnedSources.Add(path);
                }
            }
            catch (Exception exception)
            {
                // AI 欄の失敗で、一覧の更新を止めない。
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// 元の Shader の行を選びます（Materials タブの「ShadersタブでAI変換を依頼」から）。一覧に無ければ「Assets全体」で走査し直して選びます
        /// （走査は描画の外で行う）。絞り込みで隠れていれば絞り込みを外します。
        /// </summary>
        internal void FocusSource(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath)) return;
            if (TrySelectSource(sourcePath)) return;
            m_PendingFocusPath = sourcePath;
            if (m_ScanScope != 1) m_ScanScope = 1;
            ScheduleRefresh();
        }

        private bool TrySelectSource(string sourcePath)
        {
            ShaderEntry found = m_Entries.Find(entry =>
                string.Equals(entry.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase));
            if (found == null) return false;
            m_SelectedEntry = found;
            if (!GetFiltered().Contains(found))
            {
                m_SearchFilter = "";
                m_DisplayFilter = DisplayFilter.All;
            }

            m_HostWindow?.Repaint();
            return true;
        }

        private void RefreshViewWarnings()
        {
            m_ViewWarnings.Clear();
            foreach (ShaderEntry entry in m_Entries)
            {
                if (entry.Kind != ShaderKind.ShaderGraph || string.IsNullOrEmpty(entry.SourcePath) ||
                    m_ViewWarnings.ContainsKey(entry.SourcePath))
                {
                    continue;
                }

                OmniGraphViewWarnings.Result result = OmniGraphViewWarnings.InspectCached(entry.SourcePath);
                if (result != null && result.Report.Hazards.Count > 0)
                    m_ViewWarnings[entry.SourcePath] = result;
            }
        }

        private OmniGraphViewWarnings.Result ViewWarningOf(ShaderEntry entry) =>
            entry != null && !string.IsNullOrEmpty(entry.SourcePath) &&
            m_ViewWarnings.TryGetValue(entry.SourcePath, out OmniGraphViewWarnings.Result result)
                ? result
                : null;

        public void OnGUI()
        {
            DrawToolbar();
            if (m_HostWindow is OmniManagerWindow manager)
                manager.DrawRenderingProfileStatus(m_UrpProfiles);
            else
                m_UrpProfiles.Draw();
            // RadialCameraを含むPlayer buildは、URPの共有resource（Camera MotionVectors、SSAOを使う場合はSSAO）が
            // Omni版へ接続されていることを要求します（OmniForwardRenderingPathValidator）。接続は対数への切替が
            // 自動で行うため（RadialRenderingSwitch.EnsureRadialRendererResources）、ここは状態の確認と
            // 手動の導入・復元のための折りたたみ欄です。
            DrawRendererResourceSettings();
            DrawVfxPatchSettings();
            EditorGUILayout.Space(); // マテリアルタブとグリッド開始位置を揃える
            DrawShaderSummary();
            EditorGUILayout.Space();
            DrawShaderList();
            // 選んだ行の警告・問題と、操作の結果を示すログは一覧の下に出します。上に出すと、行を選ぶたび・
            // ボタンを押すたびに一覧が押し下げられ、クリックした行がずれてスクロールされて見にくくなります
            // （一覧の上端は動かさず、一覧の高さだけが縮みます）。
            DrawSelectedProblem();
            DrawLog();
        }

        private void DrawRendererResourceSettings()
        {
            const RadialRenderingSwitch.RenderingMode mode = RadialRenderingSwitch.RenderingMode.Logarithmic;
            if (Event.current.type == EventType.Layout)
                m_ResourceReview = RendererResourceReview.Read(mode, includeShadows: false);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Rendering effects"), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    m_ResourceReview.Summary(mode), EditorStyles.wordWrappedLabel);
                m_ShowRendererResources = EditorGUILayout.Foldout(
                    m_ShowRendererResources, OmniL10n.Tr("Breakdown"), true);
                if (m_ShowRendererResources || m_ResourceReview.NeedsAttention)
                    m_ResourceReview.DrawRows();
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode ||
                    EditorApplication.isCompiling || EditorApplication.isUpdating))
                {
                    m_ShowManualRendererResources = EditorGUILayout.Foldout(
                        m_ShowManualRendererResources, OmniL10n.Tr("Change manually"), true);
                    if (m_ShowManualRendererResources)
                        DrawManualRendererResourceSettings();
                }
            }
        }

        private void DrawManualRendererResourceSettings()
        {
            bool motionReady = OmniUniversalRendererResourceInstaller.TryValidateInstalled(out _);
            bool ssaoReady = OmniSsaoResourceAdapter.TryValidateInstalled(out _);
            EditorGUILayout.LabelField(
                OmniL10n.Tr("These settings also affect other Scenes in the project."),
                EditorStyles.wordWrappedLabel);
            DrawResourceRow(
                OmniL10n.Tr("Camera motion vectors"),
                OmniL10n.Tr("Used by motion blur, TAA and the motion vector debug view."),
                motionReady,
                () =>
                {
                    if (OmniUniversalRendererResourceInstaller.TryInstall(out string error))
                        AppendLog(OmniL10n.Tr("Installed the Omni Camera MotionVectors Shader."));
                    else
                        AppendLog(OmniL10n.Tr("Camera MotionVectors installation failed: {0}", error));
                },
                () =>
                {
                    OmniUniversalRendererResourceInstaller.RestoreDefault();
                    AppendLog(OmniL10n.Tr("Restored the URP Camera MotionVectors Shader."));
                });
            DrawResourceRow(
                OmniL10n.Tr("SSAO (ambient occlusion)"),
                OmniL10n.Tr("Used when the SSAO Renderer Feature is enabled."),
                ssaoReady,
                () =>
                {
                    if (OmniSsaoResourceAdapter.TryInstall(out string error))
                        AppendLog(OmniL10n.Tr("Installed the Omni SSAO Shader."));
                    else
                        AppendLog(OmniL10n.Tr("SSAO installation failed: {0}", error));
                },
                () =>
                {
                    if (OmniSsaoResourceAdapter.TryRestore(out string error))
                        AppendLog(OmniL10n.Tr("Restored the URP SSAO Shader."));
                    else
                        AppendLog(OmniL10n.Tr("SSAO restore failed: {0}", error));
                });
            if (!(motionReady && ssaoReady) && GUILayout.Button(OmniL10n.Tr("Install both Omni versions"), OmniGUI.WideButtonStyle))
            {
                if (!motionReady && !OmniUniversalRendererResourceInstaller.TryInstall(out string motionError))
                    AppendLog(OmniL10n.Tr("Camera MotionVectors installation failed: {0}", motionError));
                if (!ssaoReady && !OmniSsaoResourceAdapter.TryInstall(out string ssaoError))
                    AppendLog(OmniL10n.Tr("SSAO installation failed: {0}", ssaoError));
            }
        }

        /// <summary>
        /// 共有リソースの手動操作を、項目ごとに表示します。
        /// ready のときは「URP 標準へ戻す」、そうでなければ「Omni 版を入れる」だけを出す。
        /// </summary>
        private static void DrawResourceRow(
            string name, string usedFor, bool ready, System.Action install, System.Action restore)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField(name, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(usedFor, EditorStyles.miniLabel);
                }

                GUILayout.FlexibleSpace();
                var badge = new GUIStyle(EditorStyles.label)
                {
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = ready ? new Color(0.3f, 0.85f, 0.3f) : new Color(0.95f, 0.55f, 0.2f) },
                };
                GUILayout.Label(
                    ready ? OmniL10n.Tr("✔ Omni version") : OmniL10n.Tr("Omni version needs setup"),
                    badge, GUILayout.MinWidth(200f));
                if (ready)
                {
                    if (GUILayout.Button(OmniL10n.Tr("Restore URP Shader"), OmniGUI.WideButtonStyle)) restore();
                }
                else if (GUILayout.Button(OmniL10n.Tr("Install Omni Shader"), OmniGUI.WideButtonStyle))
                {
                    install();
                }
            }
        }

        // 使う VFX（読み込み済みの Scene と、Build Settings の Radial Scene が参照する VFX）には、待機中に自動でパッチを当てます
        // （RadialVfxAssetPostprocessor）。ここは、プロジェクト全体のパッチの無い VFX の件数と、Resources・Addressables・コードからだけ
        // 使う VFX のための取り込み直しの折りたたみ欄です。件数は RadialVfxPatchCensus が描画の外で数えた結果を読むだけです。
        private void DrawVfxPatchSettings()
        {
            RadialVfxPatchCensus.Result census = RadialVfxPatchCensus.Current;
            if (census == null) RadialVfxPatchCensus.RequestUpdate();
            string summary = census == null
                ? OmniL10n.Tr("VFX without the Radial patch: checking…")
                : !census.HookInstalled
                    ? OmniL10n.Tr("VFX without the Radial patch: unavailable (the VFX import hook is not installed)")
                    : OmniL10n.Tr("VFX without the Radial patch: {0} of {1}", census.Unpatched.Count, census.Total);
            m_ShowVfxPatch = EditorGUILayout.Foldout(m_ShowVfxPatch, summary, true);
            if (!m_ShowVfxPatch)
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr(
                        "Omni patches the VFX used by the loaded Scenes and by the Radial Scenes in Build Settings " +
                        "(VisualEffect components and VFX referenced through Prefabs) automatically. VFX loaded only from " +
                        "Resources, Addressables or code are not patched automatically and are drawn without the Radial mapping " +
                        "(Fail Open). Reimport them here when you use such VFX with a RadialCamera."),
                    EditorStyles.wordWrappedMiniLabel);
                if (census != null && !census.HookInstalled && !string.IsNullOrEmpty(census.HookFault))
                {
                    EditorGUILayout.LabelField(census.HookFault, EditorStyles.wordWrappedMiniLabel);
                }

                if (census != null && census.Unpatched.Count > 0)
                {
                    int shown = Math.Min(census.Unpatched.Count, VfxListLimit);
                    for (int index = 0; index < shown; index++)
                    {
                        EditorGUILayout.LabelField(census.Unpatched[index], EditorStyles.miniLabel);
                    }

                    if (census.Unpatched.Count > shown)
                    {
                        EditorGUILayout.LabelField(
                            OmniL10n.Tr("… {0} more", census.Unpatched.Count - shown), EditorStyles.miniLabel);
                    }
                }

                bool blocked = Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating;
                // 実行できない理由は常に1行ぶん確保します（押した直後に行が現れてボタンが動かないように。Scene BRG タブと同じ）。
                string unavailableReason = blocked
                    ? OmniL10n.Tr("Cannot run during Play Mode or compilation.")
                    : m_VfxReimportPending
                        ? OmniL10n.Tr("A request is waiting for the next safe editor update.")
                        : string.Empty;
                EditorGUILayout.LabelField(
                    unavailableReason, EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                bool canReimport = census != null && census.HookInstalled && census.Unpatched.Count > 0;
                using (new EditorGUI.DisabledScope(blocked || m_VfxReimportPending || !canReimport))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Reimport All Unpatched VFX…"), OmniGUI.WideButtonStyle) &&
                        census != null &&
                        EditorUtility.DisplayDialog(
                            OmniL10n.Tr("Reimport VFX"),
                            OmniL10n.Tr(
                                "Reimport {0} VFX that have no Radial patch? They are reimported in one batch, which can take a while.",
                                census.Unpatched.Count),
                            OmniL10n.Tr("Reimport"),
                            OmniL10n.Tr("Cancel")))
                    {
                        // 取り込みは描画の外（次の Editor の更新）で行います。
                        m_VfxReimportPending = true;
                        EditorApplication.delayCall += RunVfxReimport;
                    }
                }
            }
        }

        private void RunVfxReimport()
        {
            EditorApplication.delayCall -= RunVfxReimport;
            m_VfxReimportPending = false;
            if (!RadialVfxPatchCensus.ReimportUnpatched(out int reimported, out List<string> stillUnpatched, out string error))
            {
                AppendLog(OmniL10n.Tr("VFX reimport failed: {0}", error));
                m_HostWindow?.Repaint();
                return;
            }

            if (stillUnpatched.Count == 0)
            {
                AppendLog(OmniL10n.Tr("Reimported {0} VFX. All of them have the Radial patch.", reimported));
            }
            else
            {
                string message = OmniL10n.Tr(
                    "Reimported {0} VFX. {1} of them still have no Radial patch (they may use an output that the patcher does not support, or the patch failed: see the Console for \"[Omni VFX]\" errors):",
                    reimported, stillUnpatched.Count) + "\n" + string.Join("\n", stillUnpatched);
                AppendLog(message);
                Debug.LogWarning("[Omni VFX] " + message);
            }

            m_HostWindow?.Repaint();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string diagnosticsLabel=OmniL10n.Tr("Diagnostics");
                if(GUILayout.Button(
                        diagnosticsLabel,EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(diagnosticsLabel))))
                {
                    OmniShaderDiagnosticWindow.ShowWindow();
                }

                string usedInSceneLabel = OmniL10n.Tr("Used in Scene");
                string allAssetsLabel = OmniL10n.Tr("All Assets");
                int newScope = OmniGUI.RadioGroup(m_ScanScope,
                    (usedInSceneLabel, ToolbarButtonWidth(usedInSceneLabel) + 14f),
                    (allAssetsLabel, ToolbarButtonWidth(allAssetsLabel) + 14f));
                if (newScope != m_ScanScope)
                {
                    m_ScanScope = newScope;
                    ScheduleRefresh();
                }

                EditorGUILayout.LabelField(OmniL10n.Tr("Display:"), GUILayout.Width(48f));
                m_DisplayFilter = (DisplayFilter)EditorGUILayout.Popup(
                    (int)m_DisplayFilter,
                    new[]
                    {
                        OmniL10n.Tr("All"),
                        OmniL10n.Tr("Needs preparation"),
                        OmniL10n.Tr("Problems"),
                    },
                    GUILayout.Width(130f));

                GUILayout.FlexibleSpace();

                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(100f));
            }
        }

        /// <summary>
        /// ツールバーボタンの実測幅です。固定pxだと言語によって文字幅が大きく変わり、
        /// 日本語基準の値では英語表示で余りすぎ、逆に英語基準では日本語表示で切れます。
        /// </summary>
        private static float ToolbarButtonWidth(string label)
        {
            float width = EditorStyles.toolbarButton.CalcSize(new GUIContent(label)).x;
            return Mathf.Max(40f, width + 8f);
        }

        // ── シェーダーサマリー ──────────────────────────────────

        private void DrawShaderSummary()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Scene Summary"), EditorStyles.boldLabel);

            int total = m_Entries.Count;
            int handWritten = 0, shaderGraph = 0;
            int generated = 0, notGenerated = 0, stale = 0, invalid = 0;
            for (int i = 0; i < m_Entries.Count; i++)
            {
                var e = m_Entries[i];
                if (e.Kind == ShaderKind.HandWritten) handWritten++;
                else shaderGraph++;
                if (e.Status == ShaderStatus.Generated || e.Status == ShaderStatus.NativeRadial) generated++;
                else if (e.Status == ShaderStatus.NotGenerated) notGenerated++;
                else if (e.Status == ShaderStatus.Stale) stale++;
                else if (e.Status == ShaderStatus.InvalidReference) invalid++;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Total"), $"{total}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Hand-Written"), $"{handWritten}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("ShaderGraph"), $"{shaderGraph}", Color.white);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Logarithmic version exists"),
                    $"{generated}",
                    generated == total && total > 0 ? Color.green : Color.yellow);
                DrawSummaryItem(OmniL10n.Tr("Not Generated"), $"{notGenerated}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Needs Regeneration"), $"{stale}",
                    stale > 0 ? new Color(0.95f, 0.45f, 0.2f) : Color.white);
                DrawSummaryItem(OmniL10n.Tr("Invalid Reference"), $"{invalid}",
                    invalid > 0 ? new Color(1f, 0.25f, 0.25f) : Color.white);
                DrawSummaryItem(OmniL10n.Tr("Skipped"),
                    $"{total - generated - notGenerated - stale - invalid}", Color.white);
            }

            DrawViewWarningSummary();
        }

        // 視線の警告の件数と、確認済みの記録をすべて外すボタン。
        private void DrawViewWarningSummary()
        {
            int warning = 0, handled = 0;
            foreach (OmniGraphViewWarnings.Result result in m_ViewWarnings.Values)
            {
                if (result.ShouldWarn) warning++;
                else handled++;
            }

            // 0件でも行を描きます。件数によって行が出入りすると、下の一覧の位置が動くためです。
            int recorded = OmniRadialGraphWarningAcknowledgements.CountAll();
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("View Direction Warnings"), $"{warning}",
                    warning > 0 ? new Color(0.95f, 0.75f, 0.2f) : Color.white);
                DrawSummaryItem(OmniL10n.Tr("Marked as Handled"), $"{handled}", Color.white);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(recorded == 0))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Clear All Handled Marks"), GUILayout.ExpandWidth(false)) &&
                        EditorUtility.DisplayDialog(
                            OmniL10n.Tr("Clear All Handled Marks"),
                            OmniL10n.Tr("Remove all {0} handled marks? The view-direction warnings of those Shader Graphs come back. You can undo this.", recorded),
                            OmniL10n.Tr("Clear"),
                            OmniL10n.Tr("Cancel")))
                    {
                        int removed = OmniRadialGraphWarningAcknowledgements.UnacknowledgeAll();
                        AppendLog(OmniL10n.Tr("Removed {0} handled marks.", removed));
                    }
                }
            }
        }

        private Vector2 m_ProblemScroll;

        private void DrawSelectedProblem()
        {
            bool invalidReference=m_SelectedEntry!=null&&
                m_SelectedEntry.Status==ShaderStatus.InvalidReference;
            // 自作 Shader（AI 変換依頼の対象）は、警告が無くても AI 欄を出す。
            bool showAi=m_SelectedEntry!=null&&m_AiOwnedSources.Contains(m_SelectedEntry.SourcePath);
            if(!invalidReference&&ViewWarningOf(m_SelectedEntry)==null&&!showAi)
                return;

            // 長い警告でも一覧を押し潰さないよう、高さに上限をつけてスクロールで吸収します（AI 欄は操作が多いので上限を広げる）。
            m_ProblemScroll=EditorGUILayout.BeginScrollView(
                m_ProblemScroll,GUILayout.MaxHeight(showAi?AiProblemMaxHeight:200f));
            DrawSelectedProblemBody(invalidReference);
            if(showAi)
            {
                EditorGUILayout.Space();
                m_AiPanel??=new OmniAiConversionPanel(AiCoordinator,AppendLog,()=>m_HostWindow);
                m_AiPanel.Draw(m_SelectedEntry.SourcePath);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawSelectedProblemBody(bool invalidReference)
        {
            DrawSelectedViewWarning();
            if(!invalidReference)
                return;

            EditorGUILayout.HelpBox(
                string.IsNullOrEmpty(m_SelectedEntry.ProblemDetail)
                    ? OmniL10n.Tr("The Material references a non-canonical Shader.")
                    : m_SelectedEntry.ProblemDetail,
                MessageType.Error);
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Current Shader"),m_SelectedEntry.ActualShaderPath);
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Expected Shader"),m_SelectedEntry.OmniPath);
        }

        // 選んだ Shader Graph の視線の警告。確認済みにする・外すボタンつき。
        private void DrawSelectedViewWarning()
        {
            OmniGraphViewWarnings.Result result = ViewWarningOf(m_SelectedEntry);
            if (result == null) return;
            string hazards = OmniGraphViewWarnings.DescribeHazards(result.Report.Hazards);
            Shader graph = AssetDatabase.LoadAssetAtPath<Shader>(m_SelectedEntry.SourcePath);
            if (result.ShouldWarn)
            {
                string head = result.Acknowledgement == OmniRadialGraphWarningAcknowledgements.State.Changed
                    ? OmniL10n.Tr("This Shader Graph changed after it was marked as handled. In the Radial copy these view-direction uses still show the raster view:")
                    : OmniL10n.Tr("In the Radial copy these view-direction uses show the raster view instead of the logical one (Omni could not rewrite them):");
                EditorGUILayout.HelpBox(
                    head + "\n" + hazards + "\n" + OmniGraphViewWarnings.GuaranteeNote(), MessageType.Warning);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(graph == null))
                    {
                        if (GUILayout.Button(
                                new GUIContent(
                                    OmniL10n.Tr("Mark as Handled"),
                                    OmniL10n.Tr("Stop this warning for the current content of the Shader Graph. The mark is saved in a project asset (shared through version control); editing the Graph brings the warning back.")),
                                GUILayout.ExpandWidth(false)))
                        {
                            string text = File.ReadAllText(Path.GetFullPath(m_SelectedEntry.SourcePath));
                            OmniRadialGraphWarningAcknowledgements registry =
                                OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, text);
                            AppendLog(OmniL10n.Tr("Marked {0} as handled in {1}.",
                                m_SelectedEntry.SourcePath, AssetDatabase.GetAssetPath(registry)));
                        }
                    }
                }
            }
            else
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("Marked as handled. Omni does not warn about these view-direction uses while the Shader Graph stays unchanged:") +
                    "\n" + hazards,
                    MessageType.Info);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(OmniL10n.Tr("Remove Handled Mark"), GUILayout.ExpandWidth(false)))
                    {
                        OmniRadialGraphWarningAcknowledgements.Unacknowledge(graph);
                        AppendLog(OmniL10n.Tr("Removed the handled mark of {0}.", m_SelectedEntry.SourcePath));
                    }
                }
            }
        }

        private static void DrawSummaryItem(string label, string value, Color color)
        {
            // ラベル幅は実測する。固定80pxは日本語基準の値で、英語ラベル
            // （"Needs Regeneration"等）では文字が切れる。
            float labelWidth = EditorStyles.label.CalcSize(new GUIContent(label)).x + 4f;
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(labelWidth + 80f)))
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(labelWidth));
                var style = new GUIStyle(GUI.skin.label);
                style.normal.textColor = color;
                EditorGUILayout.LabelField(value, style);
            }
        }

        private static void PingObject(UnityEngine.Object target)
        {
            if (target == null) return;
            EditorGUIUtility.PingObject(target);
        }

        private void DrawShaderList()
        {
            var filtered = GetFiltered();
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Shader List ({0}/{1})", filtered.Count, m_Entries.Count), EditorStyles.boldLabel);

            m_Grid.SetEntries(filtered);
            // 一覧の青い行は行番号で残るので、作り直しや絞り込みの後も、選んだ項目（詳細欄の対象）の行に合わせる。
            int selectedRow = m_SelectedEntry == null ? -1 : filtered.IndexOf(m_SelectedEntry);
            m_Grid.SetSelection(selectedRow >= 0 ? new[] { selectedRow } : null);
            m_Grid.DrawLayout();
            if (Event.current.type == EventType.Repaint)
                ListRectForTesting = GUILayoutUtility.GetLastRect();
        }

        /// <summary>直近のRepaintで描いた一覧の矩形です。Logなどの出入りで動かないことの検証に使います。</summary>
        internal Rect ListRectForTesting { get; private set; }

        internal void AppendLogForTesting(string message)
        {
            AppendLog(message);
            m_HostWindow?.Repaint();
        }

        internal void ClearLogForTesting()
        {
            m_Log = "";
            m_HostWindow?.Repaint();
        }

        /// <summary>検証用: AI 変換依頼のコーディネータを差し替える（GUI が判定を走らせないことを数えるため）。</summary>
        internal OmniAiConversionCoordinator AiCoordinatorForTesting
        {
            get => m_AiCoordinatorOverride;
            set
            {
                AiCoordinator.Changed -= OnAiConversionChanged;
                m_AiCoordinatorOverride = value;
                m_AiPanel = null;
                AiCoordinator.Changed -= OnAiConversionChanged;
                AiCoordinator.Changed += OnAiConversionChanged;
            }
        }

        /// <summary>検証用: 一覧の中身を差し替え、AI 欄の対象を決め直す（走査しない）。</summary>
        internal void SetEntriesForTesting(List<ShaderEntry> entries, IEnumerable<string> aiOwnedSources)
        {
            m_Entries = entries ?? new List<ShaderEntry>();
            m_SelectedEntry = null;
            m_AiOwnedSources.Clear();
            if (aiOwnedSources != null)
            {
                foreach (string path in aiOwnedSources) m_AiOwnedSources.Add(path);
            }
        }

        internal void SelectSourceForTesting(string sourcePath) => TrySelectSource(sourcePath);

        // ── 列1: 状態 ──
        private void DrawStatusCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            labelStyle.normal.textColor = StatusColor(entry.Status);
            GUI.Label(cellRect, StatusLabel(entry.Status), labelStyle);

            // 視線の警告（確認済みでないもの）は、状態の右に警告の印を出す。詳細は行を選ぶと上に出る。
            OmniGraphViewWarnings.Result warning = ViewWarningOf(entry);
            if (warning != null && warning.ShouldWarn)
            {
                GUIContent icon = EditorGUIUtility.IconContent("console.warnicon.sml");
                icon.tooltip = OmniL10n.Tr("View-direction warning. Select the row for details.");
                var iconRect = new Rect(cellRect.xMax - 20f, cellRect.y + (cellRect.height - 16f) * 0.5f, 16f, 16f);
                GUI.Label(iconRect, icon);
            }

            // 自作 Shader は、AI 変換依頼の状態アイコンを警告の印の左に出す。状態の文字（Done／None など）は変えない。
            // 「Done」でも機械判定に合格していなければ赤になり、ツールチップで理由を見せる。
            if (m_AiOwnedSources.Contains(entry.SourcePath))
            {
                OmniAiShaderView ai = AiCoordinator.TryGetView(entry.SourcePath);
                if (ai != null && ai.Status != OmniAiConversionStatus.None)
                {
                    var aiRect = new Rect(cellRect.xMax - 40f, cellRect.y + (cellRect.height - 16f) * 0.5f, 16f, 16f);
                    OmniAiConversionIcons.Draw(aiRect, ai.Status, ai.ShowsBeta, ai.Attempt,
                        OmniAiPanelText.RowTooltip(ai, entry.Status == ShaderStatus.Generated));
                }
            }
        }

        private void ScheduleRefresh()
        {
            if(m_RefreshScheduled)
                return;
            m_RefreshScheduled=true;
            EditorApplication.delayCall+=RunScheduledRefresh;
        }

        private void RunScheduledRefresh()
        {
            EditorApplication.delayCall-=RunScheduledRefresh;
            m_RefreshScheduled=false;
            if(EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            Refresh();
            if (m_PendingFocusPath != null)
            {
                string focus = m_PendingFocusPath;
                m_PendingFocusPath = null;
                TrySelectSource(focus);
            }
            m_HostWindow?.Repaint();
        }

        // ── 列2: 元シェーダー名（リンク） ──
        private void DrawShaderNameCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var linkStyle = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string shaderName = Path.GetFileName(entry.SourcePath);
            // Project ウィンドウと同じく、Shader Graph と手書きのシェーダーでアイコンを分けます。
            const float iconSize = 16f;
            Texture icon = OmniAssetIcons.ForShaderSource(entry.SourcePath);
            if (icon != null && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(cellRect.x + 2f, cellRect.y + (cellRect.height - iconSize) * 0.5f, iconSize, iconSize),
                    icon, ScaleMode.ScaleToFit);
            cellRect.xMin += iconSize + 4f;
            if (GUI.Button(cellRect, shaderName, linkStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                var obj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
                if (obj != null) PingObject(obj);
            }
        }

        // ── 列3: 相対パス（[元] [先] + パス） ──
        private void DrawRelPathCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var navBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14, padding = new RectOffset(1, 1, 0, 0),
            };
            var pathStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            pathStyle.normal.textColor = Color.white;

            var srcObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
            Rect sourceButtonRect = new(cellRect.x, cellRect.y + 1f, 24f, cellRect.height - 2f);
            GUI.enabled = srcObj != null;
            if (GUI.Button(sourceButtonRect,
                    OmniL10n.TrContent("S", "Highlights the source shader in the Project window."), navBtnStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(srcObj);
            }

            var omniObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.OmniPath);
            Rect omniButtonRect = new(cellRect.x + 25f, cellRect.y + 1f, 24f, cellRect.height - 2f);
            GUI.enabled = omniObj != null;
            if (GUI.Button(omniButtonRect,
                    OmniL10n.TrContent("D", "Highlights the converted shader in the Project window."), navBtnStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(omniObj);
            }
            GUI.enabled = true;

            Rect pathRect = new(cellRect.x + 50f, cellRect.y, Mathf.Max(0f, cellRect.width - 50f), cellRect.height);
            GUI.Label(pathRect, entry.SourcePath, pathStyle);
        }

        // ── 列4: 使用数 ──
        private void DrawUsageCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            style.normal.textColor = Color.white;
            GUI.Label(cellRect, entry.SceneUsageCount.ToString(), style);
        }

        private void ConvertAll()
        {
            int count = 0;
            var targets = new List<string>();
            for (int i = 0; i < m_Entries.Count; i++)
                if (m_Entries[i].Status != ShaderStatus.Skipped &&
                    m_Entries[i].Status != ShaderStatus.InvalidReference)
                    targets.Add(m_Entries[i].SourcePath);
            if (!OmniShaderPipelineValidator.TryValidateAllPaths(targets, out string validationReport))
            {
                AppendLog(validationReport);
                Debug.LogError(validationReport);
                return;
            }

            // 先に全ディレクトリを作成
            for (int i = 0; i < m_Entries.Count; i++)
            {
                string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(m_Entries[i].SourcePath);
                string dir = System.IO.Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(
                    System.IO.Path.GetFullPath(dir)))
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetFullPath(dir));
            }
            AssetDatabase.Refresh();

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < m_Entries.Count; i++)
                {
                    string result = OmniShaderGenerator.Generate(m_Entries[i].SourcePath);
                    if (result != null) count++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh();
            AppendLog(OmniL10n.Tr("Done: {0}/{1} items", count, m_Entries.Count));
            Refresh();
        }

        private void GenerateMissing()
        {
            int count = 0;
            var targets = new List<string>();
            for (int i = 0; i < m_Entries.Count; i++)
                if (NeedsGeneration(m_Entries[i].Status)) targets.Add(m_Entries[i].SourcePath);
            if (!OmniShaderPipelineValidator.TryValidateAllPaths(targets, out string validationReport))
            {
                AppendLog(validationReport);
                Debug.LogError(validationReport);
                return;
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < m_Entries.Count; i++)
                {
                    if (!NeedsGeneration(m_Entries[i].Status)) continue;
                    string result = OmniShaderGenerator.Generate(m_Entries[i].SourcePath);
                    if (result != null) count++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh();
            AppendLog(count > 0
                ? OmniL10n.Tr("Finished generating missing shaders: {0}", count)
                : OmniL10n.Tr("No shaders need generating."));
            Refresh();
        }

        /// <summary>「問題あり」: 参照が壊れている、または Graph の視線の警告（確認が要る）がある。</summary>
        private bool IsProblem(ShaderEntry entry) =>
            entry.Status == ShaderStatus.InvalidReference || m_ViewWarnings.ContainsKey(entry.SourcePath);

        private List<ShaderEntry> GetFiltered()
        {
            var result = new List<ShaderEntry>();
            for (int i = 0; i < m_Entries.Count; i++)
            {
                var e = m_Entries[i];
                if (m_DisplayFilter == DisplayFilter.NeedsPreparation && !NeedsGeneration(e.Status)) continue;
                if (m_DisplayFilter == DisplayFilter.Problems && !IsProblem(e)) continue;
                if (!string.IsNullOrEmpty(m_SearchFilter) &&
                    !e.SourcePath.ToLowerInvariant().Contains(m_SearchFilter.ToLowerInvariant()) &&
                    !(e.ActualShaderPath ?? string.Empty).ToLowerInvariant().Contains(
                        m_SearchFilter.ToLowerInvariant()))
                    continue;
                result.Add(e);
            }
            return result;
        }

        // 状態セル(62px)に収まる短い表示名です。日本語の2〜4文字と幅を揃えるため、
        // 英語では意図的に短縮語を使います。
        private static string StatusLabel(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => OmniL10n.Tr("Exists"),
            ShaderStatus.NotGenerated => OmniL10n.Tr("None"),
            ShaderStatus.Stale => OmniL10n.Tr("Stale"),
            ShaderStatus.InvalidReference => OmniL10n.Tr("Invalid"),
            ShaderStatus.NativeRadial => OmniL10n.Tr("Native"),
            _ => OmniL10n.Tr("Skip"),
        };

        private static Color StatusColor(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => new Color(0.3f, 0.85f, 0.3f),
            ShaderStatus.NativeRadial => new Color(0.3f, 0.85f, 0.3f),
            ShaderStatus.NotGenerated => new Color(0.9f, 0.7f, 0.2f),
            // 生成物が古いまま使われ続けるのは「未生成」より気付きにくく害が大きいので、
            // 未生成の警告色より強い赤寄りにします。
            ShaderStatus.Stale => new Color(0.95f, 0.45f, 0.2f),
            ShaderStatus.InvalidReference => new Color(1f, 0.25f, 0.25f),
            _ => new Color(0.5f, 0.5f, 0.5f),
        };

        /// <summary>
        /// 「生成が必要」か（未生成、または生成物が現在のパッチャ出力と食い違っている）。
        /// </summary>
        private static bool NeedsGeneration(ShaderStatus s) =>
            s == ShaderStatus.NotGenerated || s == ShaderStatus.Stale;

        private void DrawLog()
        {
            if (string.IsNullOrEmpty(m_Log)) return;
            EditorGUILayout.LabelField(OmniL10n.Tr("Log"), EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(80f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
                string clearLabel = OmniL10n.Tr("Clear");
                if (GUILayout.Button(clearLabel,
                        GUILayout.Width(ToolbarButtonWidth(clearLabel)), GUILayout.Height(80f)))
                    m_Log = "";
            }
        }

        private void AppendLog(string msg)
        {
            m_Log = $"[{DateTime.Now:HH:mm:ss}] {msg}\n{m_Log}";
            var lines = m_Log.Split('\n');
            if (lines.Length > 100) m_Log = string.Join("\n", lines, 0, 100);
        }
    }
}
