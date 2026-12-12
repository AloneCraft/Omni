using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Editor.Manager.AiConversion;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Materialタブは切替対象の診断と対応関係を表示します。
    /// 生成・適用・復元は上部の標準／対数統合切替だけが行います。
    /// </summary>
    public sealed class MaterialsTab:IOmniManagerTab
    {
        private List<MaterialEntry> m_MaterialEntries=new();
        private List<MaterialScanExclusion> m_ProjectExclusions=new();
        private OmniSceneScanner.SceneSummary m_Summary;
        private RadialSceneState m_RadialSceneState;
        private MaterialRenderingComposition m_RenderingComposition;
        private string m_SearchFilter=string.Empty;
        private List<Scene> m_TargetScenes=new();
        private HashSet<string> m_ScopedShaderSources=new(StringComparer.OrdinalIgnoreCase);
        private List<string> m_ShaderUpdates=new();
        private MaterialScanScope m_ScanScope;
        private bool m_RefreshScheduled;
        private bool m_SceneRefreshPending;
        private bool m_ScopeRefreshPending;
        private MaterialEntry m_SelectedEntry;
        private OmniGridView<MaterialEntry> m_Grid;
        private EditorWindow m_HostWindow;

        public string DisplayName=>OmniL10n.Tr("Materials");

        public void SetHostWindow(EditorWindow window)=>m_HostWindow=window;

        private bool m_HasRefreshed;

        public void OnEnable()
        {
            m_Grid??=BuildGrid();
            // タブを切り替えるたびに全走査しない。一覧は、Scene・Project・Hierarchy の変更の通知
            // （OmniManagerWindow.ScheduleSceneDependentTabRefresh）と更新ボタンで更新されているので、
            // 初めて表示するときだけ走査する。プロジェクト全体の走査は約 1 秒かかる（OmniMaterialsTabScanTimingProbe）。
            if(!m_HasRefreshed)
                Refresh();
        }

        public void OnDisable()
        {
            if(m_RefreshScheduled)
            {
                EditorApplication.delayCall-=RunScheduledRefresh;
                m_RefreshScheduled=false;
            }
        }

        public void Refresh()
        {
            // 走査途中のScene構成を表へ露出しないよう、全結果をローカルで完成させてから
            // 1つの表示スナップショットとして交換します。例外時は旧スナップショットを維持します。
            string selectedPath=m_SelectedEntry?.SourcePath;
            OmniSceneScanner.SceneSummary summary=OmniSceneScanner.CollectSummary();
            ProjectMaterialScanResult projectResult=m_ScanScope==MaterialScanScope.ProjectAssets
                ?OmniMaterialScanner.ScanWritableProjectAssets()
                :null;
            List<MaterialEntry> materialEntries=projectResult!=null
                ?projectResult.Entries
                :OmniMaterialScanner.ScanUsedInActiveScene();
            RadialSceneState radialSceneState=RadialSceneMaterialState.Scan();
            MaterialRenderingComposition composition=
                MaterialRenderingComposition.FromEntries(
                    materialEntries,
                    m_ScanScope==MaterialScanScope.ProjectAssets||!radialSceneState.Unreliable);
            List<Scene> targetScenes=CollectTargetScenes();
            var shaderSources=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var shaderUpdates=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(MaterialEntry entry in materialEntries)
            {
                if(entry.IsExcluded)continue;
                string source=entry.SourceShaderPath;
                if(entry.RadialState==RadialVersionState.InUseUpdateRequired)
                    source=RadialSourceResolver.ResolveGeneratedAssetSourcePath(entry.RadialShaderPath)??source;
                if(string.IsNullOrEmpty(source))continue;
                shaderSources.Add(source);
                if(entry.RadialState is RadialVersionState.UpdateRequired or RadialVersionState.InUseUpdateRequired)
                    shaderUpdates.Add(source);
            }
            var orderedUpdates=new List<string>(shaderUpdates);
            orderedUpdates.Sort(StringComparer.Ordinal);

            m_Summary=summary;
            m_MaterialEntries=materialEntries;
            m_ProjectExclusions=projectResult?.Exclusions??new List<MaterialScanExclusion>();
            m_RadialSceneState=radialSceneState;
            m_RenderingComposition=composition;
            m_TargetScenes=targetScenes;
            m_ScopedShaderSources=shaderSources;
            m_ShaderUpdates=orderedUpdates;
            m_ScopeRefreshPending=false;
            m_HasRefreshed=true;
            m_SelectedEntry=string.IsNullOrEmpty(selectedPath)
                ?null
                :materialEntries.Find(entry=>string.Equals(
                    entry.SourcePath,selectedPath,StringComparison.OrdinalIgnoreCase));
        }

        internal RadialSceneState RadialSceneStateSnapshot=>m_RadialSceneState;
        internal MaterialRenderingComposition RenderingCompositionSnapshot=>
            m_RenderingComposition;
        internal MaterialScanScope ScanScope=>m_ScanScope;
        internal IReadOnlyList<MaterialScanExclusion> ProjectExclusions=>m_ProjectExclusions;
        /// <summary>切替対象のMaterial数（対象外を除く）。確認ダイアログと表示で同じ値を使います。</summary>
        internal int SwitchTargetCount=>OmniMaterialScanner.CountSwitchTargets(m_MaterialEntries);
        /// <summary>Shaderが未対応のため対象外にしたMaterial数です。</summary>
        internal int ShaderExcludedCount=>OmniMaterialScanner.CountShaderExcluded(m_MaterialEntries);
        /// <summary>読取専用・埋込み・生成物として走査で除外した資産数です。</summary>
        internal int AssetExclusionCount=>m_ProjectExclusions.Count;
        /// <summary>対象外の合計です（Shader未対応と、走査での除外の合計）。</summary>
        internal int ExcludedMaterialCount=>ShaderExcludedCount+AssetExclusionCount;
        internal bool ScopeRefreshPending=>m_ScopeRefreshPending;
        internal IReadOnlyList<Scene> TargetSceneSnapshot=>m_TargetScenes;
        internal IReadOnlyList<string> ShaderUpdatesSnapshot=>m_ShaderUpdates;
        internal bool ContainsShaderSource(string path)=>m_ScopedShaderSources.Contains(path);
        internal string TargetScenesSnapshot=>string.Join(", ",m_TargetScenes.ConvertAll(SceneDisplayName));
        internal int TargetSceneCountSnapshot=>m_TargetScenes.Count;
        internal IReadOnlyList<MaterialEntry> MaterialEntriesForTesting=>m_MaterialEntries;
        internal string TargetScenesForTesting=>TargetScenesSnapshot;
        internal int TargetSceneCountForTesting=>TargetSceneCountSnapshot;
        internal bool SceneRefreshPending=>m_SceneRefreshPending;
        internal bool SceneRefreshPendingForTesting=>SceneRefreshPending;

        /// <summary>直近のRepaintで描いた一覧の矩形です。通知の有無で動かないことの検証に使います。</summary>
        internal Rect GridRectForTesting { get; private set; }

        internal void SetScanScope(MaterialScanScope scope)
        {
            if(m_ScanScope==scope)
                return;
            m_ScanScope=scope;
            m_ScopeRefreshPending=true;
            ScheduleRefresh();
        }
        internal string SearchFilterForTesting { get=>m_SearchFilter; set=>m_SearchFilter=value; }
        internal MaterialEntry SelectedEntryForTesting
        {
            get=>m_SelectedEntry;
            set=>m_SelectedEntry=value;
        }

        internal void SetSceneRefreshPending(bool pending)=>m_SceneRefreshPending=pending;

        public void OnGUI()
        {
            // 状態の通知（Scene反映中・Runtime Material・問題Material）はウィンドウの通知パネルへ出し、
            // ここでは縦に積みません。有無で下の一覧の位置が動くのを避けるためです。
            DrawToolbar();
            EditorGUILayout.Space();
            EditorGUILayout.Space();
            DrawSceneSummary();
            EditorGUILayout.Space();
            DrawMaterialList();
        }

        private void DrawToolbar()
        {
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.FlexibleSpace();
                m_SearchFilter=EditorGUILayout.TextField(
                    m_SearchFilter,EditorStyles.toolbarSearchField,GUILayout.Width(150f));
            }
        }

        private static float ToolbarButtonWidth(string label)
        {
            float width=EditorStyles.toolbarButton.CalcSize(new GUIContent(label)).x;
            return Mathf.Max(40f,width+8f);
        }

        /// <summary>
        /// 旧Material単独切替は廃止し、ここでは統合切替を止める問題と更新待ちを通知にします。
        /// 状態はRefresh時のSnapshotで、GUI描画中にScene全走査しません。
        /// </summary>
        internal void CollectStatusNotices(List<OmniManagerNotice> notices)
        {
            if(m_SceneRefreshPending)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Info,OmniL10n.Tr("Applying Scene changes...")));
            }

            if(m_RadialSceneState.Unreliable)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    OmniL10n.Tr("Runtime Materialを検出したため状態を確定できません。Play終了後に自動更新されます。")));
            }

            // 最初からRadialのMaterialは標準へ戻す先が無く、標準への切替の対象外です（UB-009）。
            // 状態は更新時に集計した構成だけを読み、描画中にSceneを走査しません。
            if(m_RenderingComposition.NativeMaterials>0)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Warning,
                    OmniL10n.Tr("Omni-ready (native) Materials cannot be returned to Standard, so the Standard switch does not apply to them.")));
            }

            int problemCount=0;
            for(int index=0;index<m_MaterialEntries.Count;index++)
            {
                if(m_MaterialEntries[index].HasProblem)
                    problemCount++;
            }
            if(problemCount>0)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Error,
                    OmniL10n.Tr("Check the Problem column for {0} Materials that need attention.",problemCount)));
            }
        }

        // 静的ホットパス回帰テストの境界名を維持します。通常UIからは呼びません。
        private void RevertToOriginal()
        {
        }

        private void DrawSceneSummary()
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Renderer"),m_Summary.TotalRenderers.ToString(),Color.white);
                DrawSummaryItem(OmniL10n.Tr("Materials"),m_Summary.TotalMaterials.ToString(),Color.white);
                DrawSummaryItem(OmniL10n.Tr("Cameras"),m_Summary.TotalCameras.ToString(),Color.white);
                DrawSummaryItem(OmniL10n.Tr("Radial Cameras"),m_Summary.OmniCameras.ToString(),
                    m_Summary.TotalCameras>0&&m_Summary.OmniCameras==m_Summary.TotalCameras
                        ?Color.green
                        :Color.yellow);
            }
        }

        private static void DrawSummaryItem(string label,string value,Color color)
        {
            float labelWidth=EditorStyles.label.CalcSize(new GUIContent(label)).x+4f;
            using(new EditorGUILayout.HorizontalScope(GUILayout.Width(labelWidth+65f)))
            {
                EditorGUILayout.LabelField(label,GUILayout.Width(labelWidth));
                var style=new GUIStyle(GUI.skin.label);
                style.normal.textColor=color;
                EditorGUILayout.LabelField(value,style);
            }
        }

        private static string MaterialDisplayName(MaterialEntry entry)=>
            entry.SourceMaterial!=null?entry.SourceMaterial.name:Path.GetFileNameWithoutExtension(entry.SourcePath);

        private OmniGridView<MaterialEntry> BuildGrid()
        {
            var columns=new[]
            {
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Material"),175f,110f),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Shader in use"),260f,150f,true),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Current Shader state"),122f,105f),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Logarithmic version status"),180f,140f),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Usage"),55f,55f,false,false),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Problem"),145f,90f),
            };
            var drawers=new OmniGridView<MaterialEntry>.CellDrawer[]
            {
                DrawMaterialCell,
                DrawShaderCell,
                DrawRadialStateCell,
                DrawPreparationCell,
                DrawUsageCell,
                DrawProblemCell,
            };
            // ヘッダーのクリックで並び替え、選んだ行の Ctrl+C でタブ区切りの 1 行をコピーする。
            var comparisons=new Comparison<MaterialEntry>[]
            {
                (left,right)=>string.Compare(MaterialDisplayName(left),MaterialDisplayName(right),StringComparison.OrdinalIgnoreCase),
                (left,right)=>string.Compare(left.ShaderName,right.ShaderName,StringComparison.OrdinalIgnoreCase),
                (left,right)=>string.Compare(
                    GetCurrentShaderStateLabel(left),GetCurrentShaderStateLabel(right),StringComparison.CurrentCulture),
                (left,right)=>StringComparer.CurrentCulture.Compare(GetPreparationLabel(left),GetPreparationLabel(right)),
                (left,right)=>left.SceneUsageCount.CompareTo(right.SceneUsageCount),
                CompareProblems,
            };
            var copyTexts=new Func<MaterialEntry,string>[]
            {
                MaterialDisplayName,
                entry=>entry.ShaderName,
                GetCurrentShaderStateLabel,
                GetPreparationLabel,
                entry=>entry.SceneUsageCount.ToString(),
                GetProblemLabel,
            };
            var grid=new OmniGridView<MaterialEntry>(columns,drawers,20f,comparisons,copyTexts);
            grid.ItemSelected+=entry=>m_SelectedEntry=entry;
            grid.ItemDoubleClicked+=entry=>
                OmniDockedInspector.OpenSideBySide(
                    entry.SourceMaterial,entry.OmniMaterial,m_HostWindow);
            return grid;
        }

        private void DrawMaterialList()
        {
            List<MaterialEntry> filtered=GetFilteredEntries();
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Material List ({0}/{1})",filtered.Count,m_MaterialEntries.Count),
                    EditorStyles.boldLabel,GUILayout.MinWidth(0f),GUILayout.ExpandWidth(true));
                if(m_SelectedEntry!=null&&filtered.Contains(m_SelectedEntry))
                    DrawAiRequestShortcut(m_SelectedEntry);
            }
            // 空のときの説明は一覧の枠の中に描きます。タイトルと一覧の間へ行を足すと、一覧の位置が動くためです。
            m_Grid.EmptyMessage=filtered.Count==0
                ?m_MaterialEntries.Count==0
                    ?OmniL10n.Tr("対象シーンにMaterialがありません。")
                    :OmniL10n.Tr("表示条件に一致しません。")
                :null;
            m_Grid.SetEntries(filtered);
            m_Grid.DrawLayout(150f, fitWidth: true);
            if(Event.current.type==EventType.Repaint)
                GridRectForTesting=GUILayoutUtility.GetLastRect();
        }

        private void DrawMaterialCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            var style=new GUIStyle(EditorStyles.linkLabel)
            {
                alignment=TextAnchor.MiddleLeft,
                wordWrap=false,
            };
            string name=entry.SourceMaterial!=null
                ?entry.SourceMaterial.name
                :Path.GetFileNameWithoutExtension(entry.SourcePath);
            if(GUI.Button(rect,new GUIContent(name,entry.SourcePath),style))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                m_SelectedEntry=entry;
                if(entry.SourceMaterial!=null)
                {
                    Selection.activeObject=entry.SourceMaterial;
                    EditorGUIUtility.PingObject(entry.SourceMaterial);
                }
            }
        }

        private static void DrawShaderCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            string name=string.IsNullOrEmpty(entry.ShaderName)
                ?OmniL10n.Tr("Missing reference")
                :entry.ShaderName;
            string tooltip=GetShaderUsageLabel(entry);
            string icon=GetShaderOriginIconName(entry.ShaderUsage);
            if(icon!=null)
            {
                Rect iconRect=new Rect(rect.x+2f,rect.y+(rect.height-16f)*0.5f,16f,16f);
                GUI.Label(iconRect,new GUIContent(EditorGUIUtility.IconContent(icon).image,tooltip));
                rect.xMin+=20f;
            }
            GUI.Label(rect,new GUIContent(name,tooltip),CellStyle(Color.white));
        }

        private static void DrawRadialStateCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            string label=GetCurrentShaderStateLabel(entry);
            GUI.Label(rect,new GUIContent(label,label),
                CellStyle(GetCurrentShaderStateColor(entry)));
        }

        private static void DrawPreparationCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            string label=GetPreparationLabel(entry);
            string tooltip=label;
            if(!string.IsNullOrEmpty(entry.ExclusionDetail)) tooltip+="\n"+entry.ExclusionDetail;
            if(!string.IsNullOrEmpty(entry.RestoreDetail)) tooltip+="\n"+entry.RestoreDetail;
            if(entry.RadialState==RadialVersionState.UpdateRequired&&!string.IsNullOrEmpty(entry.ProblemDetail))
                tooltip+="\n"+entry.ProblemDetail;
            GUI.Label(rect,new GUIContent(label,tooltip),CellStyle(GetCurrentShaderStateColor(entry)));
        }

        private static void DrawUsageCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            string count=entry.SceneUsageCount.ToString();
            if(entry.UsageLocations.Count==0)
            {
                GUI.Label(rect,new GUIContent(count,OmniL10n.Tr("No usage in loaded Scenes.")),CellStyle(Color.white));
                return;
            }
            if(GUI.Button(rect,new GUIContent(count,OmniL10n.Tr("Show usage locations")),EditorStyles.linkLabel))
                PopupWindow.Show(rect,new UsagePopup(entry));
        }

        private static void DrawProblemCell(Rect rect,MaterialEntry entry,int rowIndex)
        {
            string problem=GetProblemLabel(entry);
            if(problem.Length==0)return;
            GUI.Label(rect,new GUIContent(problem,string.IsNullOrEmpty(entry.ProblemDetail)?problem:entry.ProblemDetail),
                CellStyle(new Color(1f,0.72f,0.34f)));
        }

        internal static int CompareProblems(MaterialEntry left,MaterialEntry right)
        {
            string leftLabel=GetProblemLabel(left);
            string rightLabel=GetProblemLabel(right);
            int order=(leftLabel.Length==0).CompareTo(rightLabel.Length==0);
            return order!=0?order:StringComparer.CurrentCulture.Compare(leftLabel,rightLabel);
        }

        internal static string GetProblemLabel(MaterialEntry entry)=>entry.RadialState switch
        {
            RadialVersionState.GenerationFailed or RadialVersionState.ConversionError=>OmniL10n.Tr("Conversion failed"),
            RadialVersionState.Unsupported=>OmniL10n.Tr("Conversion unsupported"),
            RadialVersionState.ManualConflict=>OmniL10n.Tr("Reference conflict"),
            RadialVersionState.MissingReference=>OmniL10n.Tr("Missing reference"),
            RadialVersionState.InUseUpdateRequired=>OmniL10n.Tr("Current logarithmic Shader is outdated"),
            _=>string.Empty,
        };

        private static GUIStyle CellStyle(Color color)
        {
            var style=new GUIStyle(GUI.skin.label)
            {
                alignment=TextAnchor.MiddleLeft,
                wordWrap=false,
                clipping=TextClipping.Clip,
                padding=new RectOffset(3,3,1,1),
            };
            style.normal.textColor=color;
            return style;
        }

        /// <summary>
        /// 元のShaderが「利用者が編集できる自作Shader」なら、ShadersタブのAI変換依頼の欄へ移るボタンを出します。
        /// 自作かどうかの判定はコーディネータが覚えた結果を読むだけで、判定や走査はしません。
        /// </summary>
        private void DrawAiRequestShortcut(MaterialEntry entry)
        {
            string shaderPath=entry.SourceShaderPath;
            if(string.IsNullOrEmpty(shaderPath)||!OmniAiConversionCoordinator.Shared.IsUserOwnedCached(shaderPath))
                return;
            if(GUILayout.Button(
                OmniL10n.TrContent("Ask AI to Convert in Shaders Tab",
                    "Open this Shader in the Shaders tab, where you can copy a prompt for an AI chat or agent and see the machine judgement."),
                EditorStyles.miniButton,GUILayout.ExpandWidth(false)))
            {
                // タブの切替と走査は描画の外で行う。
                EditorApplication.delayCall+=()=>(m_HostWindow as OmniManagerWindow)?.OpenShaderRow(shaderPath);
            }
        }

        private sealed class UsagePopup : PopupWindowContent
        {
            private readonly MaterialEntry m_Entry;
            private Vector2 m_Scroll;

            internal UsagePopup(MaterialEntry entry) => m_Entry=entry;

            public override Vector2 GetWindowSize() => new Vector2(520f,280f);

            public override void OnGUI(Rect rect)
            {
                EditorGUILayout.LabelField(MaterialDisplayName(m_Entry),EditorStyles.boldLabel);
                EditorGUILayout.LabelField(OmniL10n.Tr("Scene / Object / Slot"),EditorStyles.miniLabel);
                using(var scroll=new EditorGUILayout.ScrollViewScope(m_Scroll))
                {
                    m_Scroll=scroll.scrollPosition;
                    foreach(string location in m_Entry.UsageLocations)
                        GUILayout.Label("• "+location,EditorStyles.wordWrappedLabel);
                }
            }
        }

        private List<MaterialEntry> GetFilteredEntries()
        {
            var result=new List<MaterialEntry>();
            string search=m_SearchFilter?.Trim();
            for(int index=0;index<m_MaterialEntries.Count;index++)
            {
                MaterialEntry entry=m_MaterialEntries[index];
                if(!string.IsNullOrEmpty(search)&&
                    entry.SourcePath.IndexOf(search,StringComparison.OrdinalIgnoreCase)<0&&
                    entry.ShaderName.IndexOf(search,StringComparison.OrdinalIgnoreCase)<0)
                    continue;
                result.Add(entry);
            }
            return result;
        }

        internal static string GetShaderOriginIconName(MaterialShaderUsageKind kind) => kind switch
        {
            MaterialShaderUsageKind.UrpStandard or MaterialShaderUsageKind.UrpRadial => "Package Manager",
            MaterialShaderUsageKind.CustomStandard or MaterialShaderUsageKind.CustomRadial => "Shader Icon",
            _ => null,
        };

        internal static string GetShaderUsageLabel(MaterialEntry entry)
        {
            string kind=entry.ShaderUsage switch
            {
                MaterialShaderUsageKind.UrpStandard=>OmniL10n.Tr("URP / Standard"),
                MaterialShaderUsageKind.UrpRadial=>OmniL10n.Tr("URP / Logarithmic"),
                MaterialShaderUsageKind.BuiltInStandard=>OmniL10n.Tr("BuiltinRP / Standard"),
                MaterialShaderUsageKind.DiagnosticRadial=>
                    OmniL10n.Tr("Conversion error / Diagnostic display"),
                MaterialShaderUsageKind.Excluded=>
                    OmniL10n.Tr("Conversion not required / Excluded"),
                MaterialShaderUsageKind.CustomStandard=>OmniL10n.Tr("Custom / Standard"),
                MaterialShaderUsageKind.CustomRadial=>OmniL10n.Tr("Custom / Logarithmic"),
                _=>OmniL10n.Tr("Missing reference"),
            };
            string tooltip=entry.ShaderName+"\n"+kind;
            if(entry.ShaderUsage is MaterialShaderUsageKind.UrpStandard or MaterialShaderUsageKind.UrpRadial)
                tooltip+="\n"+OmniL10n.Tr("Omni bundled Shader conversion");
            else if(entry.ShaderUsage is MaterialShaderUsageKind.CustomStandard or MaterialShaderUsageKind.CustomRadial)
                tooltip+="\n"+OmniL10n.Tr("User-defined Shader");
            if(!string.IsNullOrEmpty(entry.GenerationOrigin))
                tooltip+="\n"+OmniL10n.Tr("Generation source: {0}",entry.GenerationOrigin);
            return tooltip;
        }

        internal static string GetPreparationLabel(MaterialEntry entry) => entry.IsExcluded
            ? OmniL10n.Tr("Conversion not required / Excluded")
            : entry.IsNativeRadial ? OmniL10n.Tr("Omni-ready (native)") : GetRadialStateLabel(entry.RadialState);

        private static string GetRadialStateLabel(RadialVersionState state)
        {
            return state switch
            {
                RadialVersionState.NotGenerated=>OmniL10n.Tr("Not generated"),
                RadialVersionState.GeneratedUnused=>OmniL10n.Tr("Generated / Not in use"),
                RadialVersionState.InUse=>OmniL10n.Tr("In use"),
                RadialVersionState.ConvertedUrpUnused=>OmniL10n.Tr("URP converted / Not in use"),
                RadialVersionState.ConvertedUrpInUse=>OmniL10n.Tr("In use (URP converted)"),
                RadialVersionState.UpdateRequired=>OmniL10n.Tr("Update required"),
                RadialVersionState.InUseUpdateRequired=>OmniL10n.Tr("In use / Update required"),
                RadialVersionState.Generating=>OmniL10n.Tr("Generating..."),
                RadialVersionState.GenerationFailed=>OmniL10n.Tr("Generation failed"),
                RadialVersionState.Unsupported=>OmniL10n.Tr("Conversion unsupported"),
                RadialVersionState.ConversionError=>
                    OmniL10n.Tr("Conversion error / Diagnostic display active"),
                RadialVersionState.ManualConflict=>OmniL10n.Tr("Manual edits / Review required"),
                RadialVersionState.MissingReference=>OmniL10n.Tr("Missing reference"),
                _=>"?",
            };
        }

        internal static string GetCurrentShaderStateLabel(MaterialEntry entry)
        {
            if(entry==null||entry.ShaderUsage==MaterialShaderUsageKind.Missing)
                return OmniL10n.Tr("Missing reference");
            if(entry.RadialState==RadialVersionState.ManualConflict)
                return OmniL10n.Tr("Manual edits / Review required");
            // 最初からRadialのMaterialは、対数に切り替わった結果ではなく、元から対応済みです（UB-009）。
            if(entry.IsNativeRadial&&(entry.ShaderUsage==MaterialShaderUsageKind.CustomRadial||
                entry.ShaderUsage==MaterialShaderUsageKind.UrpRadial))
                return OmniL10n.Tr("Omni-ready (native)");
            return entry.ShaderUsage switch
            {
                MaterialShaderUsageKind.DiagnosticRadial=>
                    OmniL10n.Tr("Conversion error / Diagnostic display"),
                MaterialShaderUsageKind.Excluded=>
                    OmniL10n.Tr("Conversion not required / Excluded"),
                MaterialShaderUsageKind.UrpRadial or MaterialShaderUsageKind.CustomRadial=>
                    OmniL10n.Tr("Logarithmic"),
                _=>OmniL10n.Tr("Standard"),
            };
        }

        private static Color GetCurrentShaderStateColor(MaterialEntry entry)
        {
            if(entry==null||entry.HasProblem||entry.ShaderUsage==MaterialShaderUsageKind.Missing)
                return new Color(0.95f,0.4f,0.3f);
            if(entry.IsExcluded)
                return Color.gray;
            return entry.ShaderUsage==MaterialShaderUsageKind.UrpRadial||
                entry.ShaderUsage==MaterialShaderUsageKind.CustomRadial
                    ?new Color(0.3f,0.85f,0.3f)
                    :Color.white;
        }

        internal static string SceneDisplayName(Scene scene)
        {
            string name=scene.name;
            if(!string.IsNullOrEmpty(scene.path))return name;
            return string.IsNullOrEmpty(name)
                ?OmniL10n.Tr("Unsaved")
                :OmniL10n.Tr("{0} (unsaved)",name);
        }

        private static List<Scene> CollectTargetScenes()
        {
            var scenes=new List<Scene>();
            var prefabStage=UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            for(int index=0;index<SceneManager.sceneCount;index++)
            {
                Scene scene=SceneManager.GetSceneAt(index);
                if(scene.IsValid()&&scene.isLoaded&&RadialSwitchSceneScope.Includes(scene)&&
                    !UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(scene)&&
                    (prefabStage==null||scene!=prefabStage.scene))
                    scenes.Add(scene);
            }
            return scenes;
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
            OmniSwitchActivity.Begin(OmniL10n.Tr("Omni: Updating Omni Manager"));
            try
            {
                Refresh();
            }
            finally
            {
                OmniSwitchActivity.End();
            }
            m_HostWindow?.Repaint();
        }
    }
}
