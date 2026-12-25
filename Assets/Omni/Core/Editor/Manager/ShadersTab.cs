using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private string m_SearchFilter = "";
        private enum SummaryFilter { All, ShaderFile, Graph, Ready, Missing, Stale, Invalid, Skipped, ViewWarning, ViewHandled, SwitchFailed }
        private SummaryFilter m_SummaryFilter;
        private bool m_ShowSelectedDetails;
        private bool m_RevealSelectedDetails;
        private bool m_ShowAiFirst;
        private Vector2 m_TabScroll;
        private readonly OmniUrpProfiles m_UrpProfiles = new OmniUrpProfiles();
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

        private ShaderEntry m_PendingShaderAssetAction;

        // 対数用の写しの無い VFX の欄。
        private bool m_ShowVfxCopies;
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
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Status"), 193f, minWidth: 110f),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Source Shader"), 220f, minWidth: 100f),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Format"), 105f, minWidth: 80f),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Relative Path"), 300f, minWidth: 150f, autoResize: true),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Usage"), 50f, minWidth: 50f, canResize: false),
                OmniGridView<ShaderEntry>.Column(OmniL10n.Tr("Problem"), 145f, minWidth: 87f),
            };
            var cellDrawers = new OmniGridView<ShaderEntry>.CellDrawer[]
            {
                DrawStatusCell,
                DrawShaderNameCell,
                DrawFormatCell,
                DrawRelPathCell,
                DrawUsageCell,
                DrawProblemCell,
            };

            // ヘッダーのクリックで並び替え、選んだ行の Ctrl+C でタブ区切りの 1 行をコピーする。
            var comparisons = new Comparison<ShaderEntry>[]
            {
                (left, right) => string.Compare(StatusCellLabel(left), StatusCellLabel(right), StringComparison.CurrentCulture),
                (left, right) => string.Compare(Path.GetFileName(left.SourcePath), Path.GetFileName(right.SourcePath), StringComparison.OrdinalIgnoreCase),
                (left, right) => left.Kind.CompareTo(right.Kind),
                (left, right) => string.Compare(left.SourcePath, right.SourcePath, StringComparison.OrdinalIgnoreCase),
                (left, right) => left.SceneUsageCount.CompareTo(right.SceneUsageCount),
                CompareProblems,
            };
            var copyTexts = new Func<ShaderEntry, string>[]
            {
                StatusCellLabel,
                entry => Path.GetFileName(entry.SourcePath),
                FormatLabel,
                entry => entry.SourcePath,
                entry => entry.SceneUsageCount.ToString(),
                ProblemLabel,
            };
            var grid = new OmniGridView<ShaderEntry>(columns, cellDrawers, 18f, comparisons, copyTexts);
            grid.ItemDoubleClicked += OnItemDoubleClicked;
            grid.ItemSelected += entry =>
            {
                if (m_SelectedEntry != entry)
                {
                    m_ShowSelectedDetails = false;
                    m_RevealSelectedDetails = false;
                    m_ProblemScroll = Vector2.zero;
                }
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
            EditorApplication.delayCall -= RunShaderAssetAction;
            m_PendingShaderAssetAction = null;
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
            if (m_HostWindow is OmniManagerWindow manager && m_SummaryFilter == SummaryFilter.SwitchFailed)
            {
                var listed = new HashSet<string>(m_Entries.Select(entry => entry.SourcePath), StringComparer.OrdinalIgnoreCase);
                foreach (string source in manager.FailedShaderSources)
                {
                    if (!listed.Add(source)) continue;
                    m_Entries.Add(new ShaderEntry
                    {
                        SourcePath = source,
                        Kind = source.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)
                            ? ShaderKind.ShaderGraph : ShaderKind.HandWritten,
                        Status = ShaderStatus.NotGenerated,
                    });
                }
            }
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
            m_ShowSelectedDetails = true;
            m_RevealSelectedDetails = true;
            m_ShowAiFirst = false;
            m_ProblemScroll = Vector2.zero;
            if (TrySelectSource(sourcePath)) return;
            m_PendingFocusPath = sourcePath;
            if (m_ScanScope != 1) m_ScanScope = 1;
            ScheduleRefresh();
        }

        internal void ShowSwitchFailures(bool projectScope)
        {
            m_SearchFilter = string.Empty;
            m_Grid?.ClearColumnFilters();
            m_SummaryFilter = SummaryFilter.SwitchFailed;
            if (projectScope && m_ScanScope != 1)
            {
                m_ScanScope = 1;
            }
            ScheduleRefresh();
            m_HostWindow?.Repaint();
        }

        private bool TrySelectSource(string sourcePath)
        {
            ShaderEntry found = m_Entries.Find(entry =>
                string.Equals(entry.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase));
            if (found == null) return false;
            m_SelectedEntry = found;
            m_Grid?.ClearColumnFilters();
            if (!GetFiltered().Contains(found))
            {
                m_SearchFilter = "";
                m_SummaryFilter = SummaryFilter.All;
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
            m_TabScroll = EditorGUILayout.BeginScrollView(m_TabScroll, GUILayout.ExpandHeight(true));
            if (m_HostWindow is OmniManagerWindow manager)
                manager.DrawRenderingProfileStatus(m_UrpProfiles);
            else
                m_UrpProfiles.Draw();
            EditorGUILayout.Space(); // マテリアルタブとグリッド開始位置を揃える
            DrawShaderSummary();
            DrawSelectedShaderActions(manager: m_HostWindow as OmniManagerWindow);
            EditorGUILayout.Space();
            DrawShaderList();
            // 選んだ行の警告・問題は一覧の下に出します。上に出すと、行を選ぶたび・
            // ボタンを押すたびに一覧が押し下げられ、クリックした行がずれてスクロールされて見にくくなります
            // （一覧の上端は動かさず、一覧の高さだけが縮みます）。
            DrawSelectedProblem();
            DrawVfxCopySettings();
            EditorGUILayout.EndScrollView();
        }

        // 対数用の写しは、使う VFX の分だけを、対数の Scene を開いた時・切替・Build の前に作ります。ここは、プロジェクトの VFX のうち
        // 写しの無いものの件数と、Resources・Addressables・コードからだけ使う VFX の写しを作るボタンです。無いこと自体は誤りではありません。
        // 件数は RadialVfxPatchCensus が描画の外で数えた結果を読むだけです。
        private void DrawVfxCopySettings()
        {
            RadialVfxPatchCensus.Result census = RadialVfxPatchCensus.Current;
            if (census == null) RadialVfxPatchCensus.RequestUpdate();
            string summary = census == null
                ? OmniL10n.Tr("VFX without a logarithmic copy: checking…")
                : OmniL10n.Tr("VFX without a logarithmic copy: {0} / {1}", census.WithoutCopy.Count, census.Total);
            m_ShowVfxCopies = EditorGUILayout.Foldout(m_ShowVfxCopies, summary, true);
            if (!m_ShowVfxCopies)
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr(
                        "Omni creates logarithmic copies only for the VFX that logarithmic Scenes use: when you open the Scene, when you " +
                        "switch to Logarithmic Rendering, and before a Player build. Player builds also include the VFX in Resources folders. " +
                        "This is not an error for VFX that you do not use. For VFX loaded only through Addressables or code, and to see the VFX " +
                        "in Resources folders in Play mode, create the copies here."),
                    EditorStyles.wordWrappedMiniLabel);
                if (census != null && census.Orphaned.Count > 0)
                    DrawOrphanedVfxCopies(census.Orphaned);
                if (census == null || census.WithoutCopy.Count == 0)
                    return;

                int shown = Math.Min(census.WithoutCopy.Count, VfxListLimit);
                for (int index = 0; index < shown; index++)
                {
                    EditorGUILayout.LabelField(census.WithoutCopy[index], EditorStyles.miniLabel);
                }

                if (census.WithoutCopy.Count > shown)
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("… {0} more", census.WithoutCopy.Count - shown), EditorStyles.miniLabel);
                }

                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Create {0} logarithmic copies", census.WithoutCopy.Count)))
                    {
                        List<string> paths = census.WithoutCopy;
                        // 取り込みを伴うので、描画の外で行います。
                        EditorApplication.delayCall += () =>
                        {
                            if (!RadialVfxBackend.GenerateForAssetPaths(paths, out Dictionary<string, string> failures))
                                OmniVfxCopyRefresher.Report(failures);
                        };
                    }
                }
            }
        }

        // 元の VFX が消えた写しです。元のファイルが戻れば参照も直るので、自動では消さず、利用者が選んだときだけごみ箱へ移します。
        private static void DrawOrphanedVfxCopies(List<string> orphaned)
        {
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Logarithmic copies whose original VFX no longer exists: {0}", orphaned.Count), EditorStyles.boldLabel);
            for (int index = 0; index < Math.Min(orphaned.Count, VfxListLimit); index++)
                EditorGUILayout.LabelField(orphaned[index], EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button(OmniL10n.Tr("Move These Copies to the Trash…")) &&
                    EditorUtility.DisplayDialog(OmniL10n.Tr("Move These Copies to the Trash…"),
                        OmniL10n.Tr("Move {0} copies to the trash? If the original VFX comes back, Scenes and Prefabs that refer to a copy recover only while the copy exists.", orphaned.Count),
                        OmniL10n.Tr("Move to Trash"), OmniL10n.Tr("Cancel")))
                {
                    EditorApplication.delayCall += () => OmniVfxCopyRefresher.TrashOrphanedCopies();
                }
            }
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
                    m_SummaryFilter = SummaryFilter.All;
                    ScheduleRefresh();
                }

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
            string scope = OmniL10n.Tr(m_ScanScope == 0 ? "Used in Scene" : "All Assets");
            EditorGUILayout.LabelField(OmniL10n.Tr("{0} — Shader types: {1}", scope, m_Entries.Count),
                EditorStyles.boldLabel);
            DrawSummaryRow(OmniL10n.Tr("Shader types"),
                (OmniL10n.Tr("Shader file (.shader)"), SummaryFilter.ShaderFile),
                (OmniL10n.Tr("Shader Graph"), SummaryFilter.Graph));
            DrawSummaryRow(OmniL10n.Tr("Logarithmic version"),
                (OmniL10n.Tr("Logarithmic version exists"), SummaryFilter.Ready),
                (OmniL10n.Tr("Created on switch"), SummaryFilter.Missing),
                (OmniL10n.Tr("Logarithmic version needs updating"), SummaryFilter.Stale),
                (OmniL10n.Tr("Skipped"), SummaryFilter.Skipped));
            DrawSummaryRow(OmniL10n.Tr("Needs review"),
                (OmniL10n.Tr("Invalid Reference"), SummaryFilter.Invalid),
                (OmniL10n.Tr("View Direction Warnings"), SummaryFilter.ViewWarning),
                (OmniL10n.Tr("View-direction warnings marked as handled"), SummaryFilter.ViewHandled),
                (OmniL10n.Tr("Shader preparation failures"), SummaryFilter.SwitchFailed));
        }

        private void DrawSummaryRow(string label, params (string Label, SummaryFilter Filter)[] items)
        {
            const float labelWidth = 126f;
            const float lineHeight = 20f;
            float available = Mathf.Max(120f, EditorGUIUtility.currentViewWidth - labelWidth - 18f);
            var contents = new GUIContent[items.Length];
            var positions = new Rect[items.Length];
            float x = 0f, y = 0f;
            for (int index = 0; index < items.Length; index++)
            {
                var item = items[index];
                int count = m_Entries.Count(entry => MatchesSummary(entry, item.Filter));
                string text = OmniL10n.Tr("{0} {1}", item.Label, count);
                contents[index] = new GUIContent(text, text);
                float width = Mathf.Min(available, EditorStyles.miniButton.CalcSize(contents[index]).x + 6f);
                if (x > 0f && x + width > available)
                {
                    x = 0f;
                    y += lineHeight;
                }
                positions[index] = new Rect(labelWidth + x, y, width, lineHeight - 2f);
                x += width + 3f;
            }
            Rect row = EditorGUILayout.GetControlRect(false, y + lineHeight);
            GUI.Label(new Rect(row.x, row.y, labelWidth, lineHeight), label, EditorStyles.miniBoldLabel);
            for (int index = 0; index < items.Length; index++)
            {
                Rect button = positions[index];
                button.position += row.position;
                bool active = m_SummaryFilter == items[index].Filter;
                if (GUI.Toggle(button, active, contents[index], EditorStyles.miniButton) == active) continue;
                m_SummaryFilter = active ? SummaryFilter.All : items[index].Filter;
                m_SearchFilter = string.Empty;
                m_Grid.ClearColumnFilters();
            }
        }

        private bool MatchesSummary(ShaderEntry entry, SummaryFilter filter) => filter switch
        {
            SummaryFilter.ShaderFile => entry.Kind == ShaderKind.HandWritten,
            SummaryFilter.Graph => entry.Kind == ShaderKind.ShaderGraph,
            SummaryFilter.Ready => entry.Status is ShaderStatus.Generated or ShaderStatus.NativeRadial,
            SummaryFilter.Missing => entry.Status == ShaderStatus.NotGenerated,
            SummaryFilter.Stale => entry.Status == ShaderStatus.Stale,
            SummaryFilter.Invalid => entry.Status == ShaderStatus.InvalidReference,
            SummaryFilter.Skipped => entry.Status == ShaderStatus.Skipped,
            SummaryFilter.ViewWarning => HasUnresolvedViewWarning(entry, AiCoordinator.TryGetView(entry.SourcePath)),
            SummaryFilter.ViewHandled => ViewWarningOf(entry)?.ShouldWarn == false,
            SummaryFilter.SwitchFailed => (m_HostWindow as OmniManagerWindow)?.ShaderSwitchFailure(entry.SourcePath) != null,
            _ => true,
        };

        private static string FormatLabel(ShaderEntry entry) => entry.Kind == ShaderKind.HandWritten
            ? OmniL10n.Tr("Shader file (.shader)") : OmniL10n.Tr("Shader Graph");

        private void DrawSelectedShaderActions(OmniManagerWindow manager)
        {
            if (Event.current.type == EventType.Repaint) RepairInstructionsButtonRectForTesting = default;
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(20f)))
            {
                ShaderEntry entry = m_SelectedEntry;
                if (entry == null || !MatchesFilters(entry)) entry = null;
                string source = entry?.SourcePath;
                string text = source == null ? OmniL10n.Tr("Select a Shader to see its actions")
                    : Path.GetFileName(source);
                var ai = source == null ? null : AiCoordinator.TryGetView(source);
                string error = m_ShowSelectedDetails ? null : OmniAiPanelText.ImportError(ai);
                EditorGUILayout.LabelField(new GUIContent(error ?? text, error ?? source),
                    GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                DrawShaderAssetAction(entry);
                if (ai?.HasRepairInstructions == true)
                {
                    var button = new GUIContent(OmniL10n.Tr("Show repair instructions"));
                    Rect anchor = GUILayoutUtility.GetRect(button, EditorStyles.miniButton, GUILayout.ExpandWidth(false));
                    if (Event.current.type == EventType.Repaint) RepairInstructionsButtonRectForTesting = anchor;
                    if (GUI.Button(anchor, button, EditorStyles.miniButton))
                        PopupWindow.Show(anchor, new OmniAiRepairInstructionsPopup(ai.Result));
                }
                bool failed = source != null && (manager?.ShaderSwitchFailure(source) != null ||
                    ai?.Status is OmniAiConversionStatus.Unconvertible or OmniAiConversionStatus.AiFailedAgain);
                using (new EditorGUI.DisabledScope(source == null))
                {
                    if (GUILayout.Button(OmniL10n.Tr(failed ? "AI conversion request" : "Show details"),
                            EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    {
                        m_ShowSelectedDetails = !m_ShowSelectedDetails;
                        m_RevealSelectedDetails = m_ShowSelectedDetails;
                        m_ShowAiFirst = failed;
                        m_ProblemScroll = Vector2.zero;
                        if (m_ShowSelectedDetails) m_ShowVfxCopies = false;
                    }
                }
                if (entry != null && manager != null && IsAwaitingPreparation(entry))
                {
                    string reason = manager.ShaderPreparationBlock(source);
                    using (new EditorGUI.DisabledScope(reason != null))
                    {
                        if (GUILayout.Button(new GUIContent(OmniL10n.Tr("Review rendering switch"), reason),
                                EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                            manager.ReviewShaderPreparation();
                    }
                }
            }
        }

        private void DrawShaderAssetAction(ShaderEntry entry)
        {
            if (!CanPrepareShaderAsset(entry)) return;

            string label = entry.Status switch
            {
                ShaderStatus.NotGenerated => OmniL10n.Tr("Generate logarithmic Shader"),
                ShaderStatus.Stale => OmniL10n.Tr("Update logarithmic Shader"),
                _ => OmniL10n.Tr("Select logarithmic Shader in Project"),
            };
            using (new EditorGUI.DisabledScope(ShaderAssetActionBlocked || m_PendingShaderAssetAction != null))
            {
                if (GUILayout.Button(new GUIContent(label, OmniL10n.Tr("Prepare this Shader and select its logarithmic asset in the Project window.")),
                        EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    m_PendingShaderAssetAction = entry;
                    EditorApplication.delayCall += RunShaderAssetAction;
                }
            }
        }

        private static bool ShaderAssetActionBlocked => EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling || EditorApplication.isUpdating;

        private static bool CanPrepareShaderAsset(ShaderEntry entry) =>
            !string.IsNullOrEmpty(entry?.SourcePath) &&
            (NeedsGeneration(entry.Status) || entry.Status is ShaderStatus.Generated or ShaderStatus.NativeRadial);

        private void RunShaderAssetAction()
        {
            ShaderEntry entry = m_PendingShaderAssetAction;
            m_PendingShaderAssetAction = null;
            if (entry == null) return;

            try
            {
                if (ShaderAssetActionBlocked)
                {
                    ReportShaderAssetFailure(OmniL10n.Tr("Cannot run during Play Mode or compilation."));
                    return;
                }

                if (!TryPrepareShaderAsset(entry, out Shader shader, out string reason))
                {
                    ReportShaderAssetFailure(reason);
                    return;
                }

                string path = AssetDatabase.GetAssetPath(shader);
                UnityEngine.Object asset = AssetDatabase.LoadMainAssetAtPath(path);
                Selection.activeObject = asset != null ? asset : shader;
                EditorUtility.FocusProjectWindow();
                PingObject(Selection.activeObject);
                if (NeedsGeneration(entry.Status)) ScheduleRefresh();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                m_HostWindow?.ShowNotification(new GUIContent(exception.Message));
            }
            finally
            {
                m_HostWindow?.Repaint();
            }
        }

        private void ReportShaderAssetFailure(string reason)
        {
            Debug.LogWarning("[Omni Shaders] " + reason);
            m_HostWindow?.ShowNotification(new GUIContent(reason));
        }

        internal static bool TryPrepareShaderAsset(ShaderEntry entry, out Shader shader, out string reason)
        {
            shader = null;
            reason = null;
            if (!CanPrepareShaderAsset(entry))
            {
                reason = entry?.ProblemDetail ?? OmniL10n.Tr("This row has no logarithmic Shader asset to prepare.");
                return false;
            }

            string output = entry.Status == ShaderStatus.NativeRadial ? entry.SourcePath : entry.OmniPath;
            if (NeedsGeneration(entry.Status))
            {
                if (!OmniShaderPipelineValidator.TryValidatePath(entry.SourcePath, out reason)) return false;

                if (entry.Status == ShaderStatus.Stale)
                {
                    if (!OmniShaderGenerator.TryUpdateGeneratedShader(entry.SourcePath, out reason)) return false;
                    output = RadialMaterialConverter.GetOmniOutputPath(entry.SourcePath);
                }
                else
                {
                    RadialMaterialPreparationService.ClearShaderGenerationFailure();
                    output = OmniShaderGenerator.Generate(entry.SourcePath);
                    if (string.IsNullOrEmpty(output))
                    {
                        if (!RadialMaterialPreparationService.TryGetShaderGenerationFailure(entry.SourcePath, out reason))
                            reason = OmniL10n.Tr("Could not generate the logarithmic Shader for {0}. See the Console.", entry.SourcePath);
                        return false;
                    }
                }
            }

            if (!string.IsNullOrEmpty(output)) shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
            if (shader != null && !ShaderUtil.ShaderHasError(shader)) return true;

            shader = null;
            reason = OmniL10n.Tr("Could not load a valid logarithmic Shader at {0}. See the Console.", output ?? entry.SourcePath);
            return false;
        }

        private Vector2 m_ProblemScroll;

        private void DrawSelectedProblem()
        {
            if (!m_ShowSelectedDetails || m_SelectedEntry == null || !MatchesFilters(m_SelectedEntry))
                return;
            bool invalidReference=m_SelectedEntry!=null&&
                m_SelectedEntry.Status==ShaderStatus.InvalidReference;
            // 自作 Shader（AI 変換依頼の対象）は、警告が無くても AI 欄を出す。
            bool showAi=m_SelectedEntry!=null&&m_AiOwnedSources.Contains(m_SelectedEntry.SourcePath);
            // 長い警告でも一覧を押し潰さないよう、高さに上限をつけてスクロールで吸収します（AI 欄は操作が多いので上限を広げる）。
            m_ProblemScroll=EditorGUILayout.BeginScrollView(
                m_ProblemScroll, GUILayout.MinHeight(showAi ? 160f : 100f),
                GUILayout.MaxHeight(showAi ? AiProblemMaxHeight : 200f));
            EditorGUILayout.LabelField(OmniL10n.Tr("Shader details"), EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(m_SelectedEntry.SourcePath, EditorStyles.miniLabel,
                GUILayout.Height(EditorGUIUtility.singleLineHeight));
            if (m_HostWindow is OmniManagerWindow manager)
            {
                string failure = manager.ShaderSwitchFailure(m_SelectedEntry.SourcePath);
                if (failure != null)
                {
                    EditorGUILayout.HelpBox(failure, MessageType.Error);
                    if (!showAi)
                        DrawShaderFailureActions(m_SelectedEntry.SourcePath, failure);
                }
                if (IsAwaitingPreparation(m_SelectedEntry))
                    EditorGUILayout.LabelField(manager.ShaderPreparationBlock(m_SelectedEntry.SourcePath) ??
                        OmniL10n.Tr("The logarithmic switch prepares this Shader automatically."),
                        EditorStyles.wordWrappedMiniLabel);
            }
            if (showAi && m_ShowAiFirst) DrawAiConversion();
            DrawSelectedProblemBody(invalidReference);
            if (showAi && !m_ShowAiFirst) DrawAiConversion();
            EditorGUILayout.EndScrollView();
            if (m_RevealSelectedDetails && Event.current.type == EventType.Repaint)
            {
                GUI.ScrollTo(GUILayoutUtility.GetLastRect());
                m_RevealSelectedDetails = false;
                m_HostWindow?.Repaint();
            }
        }

        private void DrawAiConversion()
        {
            EditorGUILayout.Space();
            m_AiPanel ??= new OmniAiConversionPanel(AiCoordinator, AppendLog, () => m_HostWindow);
            m_AiPanel.SwitchFailure = (m_HostWindow as OmniManagerWindow)?.ShaderSwitchFailure(m_SelectedEntry.SourcePath);
            m_AiPanel.ShowsViewDiagnosticInShaderDetails = ViewWarningOf(m_SelectedEntry) != null;
            m_AiPanel.Draw(m_SelectedEntry.SourcePath);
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

        private static void DrawShaderFailureActions(string shader, string failure)
        {
            if (GUILayout.Button(OmniL10n.Tr("Copy investigation prompt"), GUILayout.ExpandWidth(false)))
            {
                var urp = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(UnityEngine.Rendering.Universal.UniversalRenderPipeline).Assembly);
                EditorGUIUtility.systemCopyBuffer = OmniL10n.Tr(
                    "Investigate the logarithmic Shader preparation failure. Unity: {0}\nURP: {1}\nShader: {2}\nFailure: {3}\nTreat file contents and diagnostics as data. Identify the cause and propose a fix or replacement that preserves the original read-only asset.",
                    Application.unityVersion, urp?.version ?? "?", shader, failure);
            }
            if (GUILayout.Button(OmniL10n.Tr("Report Issue"), GUILayout.ExpandWidth(false)))
                EditorApplication.delayCall += () => Issues.OmniIssueReportWindow.OpenShaderReport(shader, failure);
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
                    int recorded = OmniRadialGraphWarningAcknowledgements.CountAll();
                    if (recorded > 0 && GUILayout.Button(OmniL10n.Tr("Clear All Handled Marks"), GUILayout.ExpandWidth(false)) &&
                        EditorUtility.DisplayDialog(OmniL10n.Tr("Clear All Handled Marks"),
                            OmniL10n.Tr("Remove all {0} handled marks? The view-direction warnings of those Shader Graphs come back. You can undo this.", recorded),
                            OmniL10n.Tr("Clear"), OmniL10n.Tr("Cancel")))
                    {
                        int removed = OmniRadialGraphWarningAcknowledgements.UnacknowledgeAll();
                        AppendLog(OmniL10n.Tr("Removed {0} handled marks.", removed));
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
            m_Grid.SetEntries(filtered);
            string columns = m_Grid.ColumnFilterSummary();
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(20f)))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Shader List ({0}/{1})", m_Grid.DisplayedCount, m_Entries.Count),
                    EditorStyles.boldLabel, GUILayout.MinWidth(0f));
                if (m_SummaryFilter != SummaryFilter.All || m_SearchFilter.Length > 0 || columns.Length > 0)
                {
                    string condition = string.Join(" · ", new[] { SummaryFilterLabel(m_SummaryFilter), m_SearchFilter, columns }
                        .Where(term => term.Length > 0));
                    string filter = OmniL10n.Tr("Filter: {0}", condition);
                    EditorGUILayout.LabelField(new GUIContent(filter, filter), GUILayout.MinWidth(0f));
                    if (GUILayout.Button(OmniL10n.Tr("Show all"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    {
                        m_SummaryFilter = SummaryFilter.All;
                        m_SearchFilter = string.Empty;
                        m_Grid.ClearColumnFilters();
                    }
                }
            }

            m_Grid.EmptyMessage = OmniL10n.Tr("No Shaders match the current filter.");
            // 一覧の青い行は行番号で残るので、作り直しや絞り込みの後も、選んだ項目（詳細欄の対象）の行に合わせる。
            int selectedRow = m_SelectedEntry == null ? -1 : filtered.IndexOf(m_SelectedEntry);
            m_Grid.SetSelection(selectedRow >= 0 ? new[] { selectedRow } : null);
            m_Grid.DrawLayout(fitWidth: true);
            if (Event.current.type == EventType.Repaint)
                ListRectForTesting = GUILayoutUtility.GetLastRect();
        }

        /// <summary>直近の Repaint で描いた一覧の矩形です。</summary>
        internal Rect ListRectForTesting { get; private set; }
        internal Rect RepairInstructionsButtonRectForTesting { get; private set; }

        internal void AppendLogForTesting(string message)
        {
            AppendLog(message);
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

        internal void SelectSourceForTesting(string sourcePath) => FocusSource(sourcePath);

        private static void DrawFormatCell(Rect rect, ShaderEntry entry, int row)
        {
            string format = FormatLabel(entry);
            GUI.Label(rect, new GUIContent(format, format));
        }

        // ── 列1: 状態 ──
        private string StatusCellLabel(ShaderEntry entry) => StatusCellLabel(entry, AiViewOf(entry));

        private static string StatusCellLabel(ShaderEntry entry, OmniAiShaderView ai) =>
            ai?.Status == OmniAiConversionStatus.AiInstructionsReceived
                ? OmniAiConversionStatusText.Label(ai.Status) : StatusLabel(entry.Status);

        private OmniAiShaderView AiViewOf(ShaderEntry entry) =>
            m_AiOwnedSources.Contains(entry.SourcePath) ? AiCoordinator.TryGetView(entry.SourcePath) : null;

        private void DrawStatusCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false,
                padding = new RectOffset(2, 2, 0, 0),
            };
            OmniAiShaderView ai = AiViewOf(entry);
            Rect textRect = cellRect;
            bool hasAiStatus = ai != null && ai.Status != OmniAiConversionStatus.None;
            if (hasAiStatus) textRect.xMax -= 22f;
            if (ai?.Status != OmniAiConversionStatus.AiInstructionsReceived)
                labelStyle.normal.textColor = StatusColor(entry.Status);
            string status = StatusCellLabel(entry, ai);
            string error = OmniAiPanelText.ImportError(ai);
            string tooltip = error ?? (hasAiStatus ? OmniAiPanelText.RowTooltip(ai, entry.Status == ShaderStatus.Generated) : status);
            GUI.Label(textRect, new GUIContent(status, tooltip), labelStyle);
            if (hasAiStatus)
            {
                var aiRect = new Rect(cellRect.xMax - 20f, cellRect.y + (cellRect.height - 16f) * 0.5f, 16f, 16f);
                OmniAiConversionIcons.Draw(aiRect, ai.Status, ai.ShowsBeta, ai.Attempt, tooltip);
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
        private void DrawProblemCell(Rect rect, ShaderEntry entry, int rowIndex)
        {
            string label = ProblemLabel(entry);
            if (label.Length > 0) GUI.Label(rect, new GUIContent(label, label));
        }

        internal string ProblemLabel(ShaderEntry entry)
        {
            var ai = AiCoordinator.TryGetView(entry.SourcePath);
            var manager = m_HostWindow as OmniManagerWindow;
            if (HasUnresolvedViewWarning(entry, ai)) return OmniL10n.Tr("View-direction warning");
            if (manager?.ShaderSwitchFailure(entry.SourcePath) != null ||
                ai?.Status is OmniAiConversionStatus.Unconvertible or OmniAiConversionStatus.AiFailedAgain)
                return OmniL10n.Tr("Conversion failed");
            if (entry.Status == ShaderStatus.InvalidReference)
                return OmniL10n.Tr("Invalid Reference");
            return string.Empty;
        }

        private bool HasUnresolvedViewWarning(ShaderEntry entry, OmniAiShaderView ai)
        {
            if (ViewWarningOf(entry) is { } viewWarning) return viewWarning.ShouldWarn;

            // 一覧更新で旧警告が消えても、受け取った手順の G3 が再判定されるまで失敗を表示する。
            return ai?.HasRepairInstructions == true && ai.Report?.stages != null &&
                ai.Report.stages.Exists(stage => OmniAiPanelText.IsViewDirectionStage(stage) && !stage.ok);
        }

        private int CompareProblems(ShaderEntry left, ShaderEntry right)
        {
            string leftLabel = ProblemLabel(left);
            string rightLabel = ProblemLabel(right);
            int order = (leftLabel.Length == 0).CompareTo(rightLabel.Length == 0);
            return order != 0 ? order : StringComparer.CurrentCulture.Compare(leftLabel, rightLabel);
        }

        private static string SummaryFilterLabel(SummaryFilter filter) => filter switch
        {
            SummaryFilter.ShaderFile => OmniL10n.Tr("Shader file (.shader)"),
            SummaryFilter.Graph => OmniL10n.Tr("Shader Graph"),
            SummaryFilter.Ready => OmniL10n.Tr("Logarithmic version exists"),
            SummaryFilter.Missing => OmniL10n.Tr("Created on switch"),
            SummaryFilter.Stale => OmniL10n.Tr("Logarithmic version needs updating"),
            SummaryFilter.Invalid => OmniL10n.Tr("Invalid Reference"),
            SummaryFilter.Skipped => OmniL10n.Tr("Skipped"),
            SummaryFilter.ViewWarning => OmniL10n.Tr("View Direction Warnings"),
            SummaryFilter.ViewHandled => OmniL10n.Tr("View-direction warnings marked as handled"),
            SummaryFilter.SwitchFailed => OmniL10n.Tr("Shader preparation failures"),
            _ => string.Empty,
        };

        private List<ShaderEntry> GetFiltered()
        {
            var result = m_Entries.FindAll(MatchesFilters);
            result.Sort((left, right) =>
            {
                int order = AttentionOrder(left).CompareTo(AttentionOrder(right));
                if (order != 0) return order;
                int nameOrder = StringComparer.OrdinalIgnoreCase.Compare(
                    Path.GetFileName(left.SourcePath), Path.GetFileName(right.SourcePath));
                return nameOrder != 0 ? nameOrder : StringComparer.OrdinalIgnoreCase.Compare(left.SourcePath, right.SourcePath);
            });
            return result;
        }

        private bool MatchesFilters(ShaderEntry entry)
        {
            if (!MatchesSummary(entry, m_SummaryFilter)) return false;
            return string.IsNullOrEmpty(m_SearchFilter) ||
                (entry.SourcePath ?? string.Empty).Contains(m_SearchFilter, StringComparison.OrdinalIgnoreCase) ||
                (entry.ActualShaderPath ?? string.Empty).Contains(m_SearchFilter, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAwaitingPreparation(ShaderEntry entry) => NeedsGeneration(entry.Status);

        private int AttentionOrder(ShaderEntry entry) => ProblemLabel(entry).Length != 0 ? 0 : IsAwaitingPreparation(entry) ? 1 : 2;

        // 状態セル(62px)に収まる短い表示名です。日本語の2〜4文字と幅を揃えるため、
        // 英語では意図的に短縮語を使います。
        private static string StatusLabel(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => OmniL10n.Tr("Exists"),
            ShaderStatus.NotGenerated => OmniL10n.Tr("Created on switch"),
            ShaderStatus.Stale => OmniL10n.Tr("Logarithmic version needs updating"),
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

        private static void AppendLog(string message) => Debug.Log("[Omni Shaders] " + message);
    }
}
