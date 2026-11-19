using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>3列の軸デモ、組み合わせ生成、実行結果からの再現を扱う Editor ウィンドウです。</summary>
    internal sealed class ComparisonAxisWindow : EditorWindow
    {
        [Serializable]
        private sealed class AxisSelection
        {
            public string Id;
            public bool Enabled;
            public List<string> Values = new();
        }

        [SerializeField] private List<AxisSelection> m_Selections = new();
        [SerializeField] private ComparisonGenerationMode m_Mode = ComparisonGenerationMode.Pairwise;
        [SerializeField] private int m_Seed = 42;
        [SerializeField] private int m_RandomCount = 12;

        private readonly List<ComparisonAxisCase> m_Cases = new();
        private readonly List<ComparisonAxisResult> m_Results = new();
        private readonly List<ComparisonAxisResult> m_VisibleResults = new();
        private ComparisonAxisDefinition[] m_Axes = Array.Empty<ComparisonAxisDefinition>();
        private ComparisonAxisPlan m_Plan;
        private VisualElement m_Settings;
        private ListView m_CaseList;
        private ListView m_ResultList;
        private Label m_Coverage;
        private Label m_Status;
        private Label m_Detail;
        private Button m_Run;
        private Button m_RunSelected;
        private Button m_CasePreview;
        private Button m_ResultPreview;
        private Button m_ReplayFailures;
        private Button m_ReplaySequence;
        private Button m_Reveal;
        private Button m_Stop;
        private Button m_Load;
        private Button m_ClosePreview;
        private bool m_FailedOnly;
        private bool m_ShowResults;
        private int m_FailureCount;
        private string m_ResultPath;

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/3カメ比較テスト")]
#endif
        internal static void Open()
        {
            var window = GetWindow<ComparisonAxisWindow>();
            window.titleContent = new GUIContent("3カメ比較テスト");
            window.minSize = new Vector2(640, 390);
            window.Show();
        }

        /// <summary>軸アセットを読み込み、値の選択とケース一覧を組み立てます。</summary>
        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var split = new TwoPaneSplitView(0, 295, TwoPaneSplitViewOrientation.Horizontal);
            split.style.flexGrow = 1;
            rootVisualElement.Add(split);

            m_Settings = new VisualElement();
            m_Settings.style.minWidth = 215;
            m_Settings.style.paddingLeft = 8;
            m_Settings.style.paddingRight = 8;
            split.Add(m_Settings);

            var output = new VisualElement();
            output.style.minWidth = 300;
            output.style.flexGrow = 1;
            output.style.paddingLeft = 8;
            output.style.paddingRight = 8;
            split.Add(output);
            BuildOutput(output);

            TryAction(RefreshAxes);
            UpdateButtons();
            split.schedule.Execute(UpdateButtons).Every(200);
        }

        private void OnProjectChange()
        {
            if (m_Settings == null || ComparisonAxisRunner.IsRunning || EditorApplication.isCompiling) return;
            TryAction(() =>
            {
                ComparisonAxisDefinition[] axes = ComparisonAxisDefinition.Discover();
                if (!axes.SequenceEqual(m_Axes)) RefreshAxes(axes);
            });
        }

        private void RefreshAxes() => RefreshAxes(ComparisonAxisDefinition.Discover());

        private void RefreshAxes(ComparisonAxisDefinition[] axes)
        {
            m_Axes = axes;
            string activePath = SceneManager.GetActiveScene().path;
            ComparisonAxisDefinition activeAxis = m_Axes.FirstOrDefault(axis => axis.DemoScene != null &&
                AssetDatabase.GetAssetPath(axis.DemoScene) == activePath);

            // 軸デモから最初に開いたときは、その軸の値をすぐ選べるようにします。
            if (m_Selections.Count == 0 && activeAxis != null && !activeAxis.IsObserver)
                m_Mode = ComparisonGenerationMode.Single;

            m_Settings.Clear();
            var heading = Row();
            heading.Add(Heading("テスト軸"));
            heading.Add(new Button(() => TryAction(RefreshAxes)) { text = "更新" });
            m_Settings.Add(heading);
            var axisList = new ScrollView(ScrollViewMode.Vertical);
            axisList.style.flexGrow = 1;
            m_Settings.Add(axisList);

            if (m_Axes.Length == 0)
                axisList.Add(new HelpBox("比較テストの軸アセットが見つかりません。", HelpBoxMessageType.Warning));

            ComparisonAxisDefinition openAxis = activeAxis ?? m_Axes.FirstOrDefault(axis => !axis.IsObserver);
            foreach (ComparisonAxisDefinition axis in m_Axes)
            {
                var group = new Foldout { text = axis.Title, value = axis == openAxis };
                axisList.Add(group);
                if (axis.DemoScene != null)
                {
                    group.Add(new Button(() => TryAction(() =>
                    {
                        ComparisonAxisRunner.ClosePreview();
                        AssetDatabase.OpenAsset(axis.DemoScene);
                    })) { text = "軸のシーンを開く" });
                }

                if (axis.IsObserver)
                {
                    group.text = axis.Title + "（3列共通）";
                    group.Add(new Label("標準 Unity / Omni 対数 / CPU"));
                    continue;
                }

                AxisSelection selection = m_Selections.Find(item => item.Id == axis.Id);
                if (selection == null)
                {
                    selection = new AxisSelection
                    {
                        Id = axis.Id,
                        Enabled = activeAxis == null || activeAxis.IsObserver || activeAxis == axis,
                        Values = axis.Values.Select(value => value.Id).ToList(),
                    };
                    m_Selections.Add(selection);
                }
                void UpdateAxisSummary()
                {
                    int selectedCount = axis.Values.Count(value => selection.Values.Contains(value.Id));
                    group.text = selection.Enabled ? $"{axis.Title}（{selectedCount}/{axis.Values.Count}）" : axis.Title + "（対象外）";
                }
                UpdateAxisSummary();

                var participate = new Toggle("組み合わせに含める") { value = selection.Enabled };
                group.Add(participate);
                var values = new VisualElement();
                values.SetEnabled(selection.Enabled);
                group.Add(values);
                participate.RegisterValueChangedCallback(change =>
                {
                    selection.Enabled = change.newValue;
                    values.SetEnabled(selection.Enabled);
                    UpdateAxisSummary();
                    InvalidatePlan();
                });

                foreach (ComparisonAxisValue value in axis.Values)
                {
                    string suffix = value.IsBoundary ? "（境界）" : string.Empty;
                    var include = new Toggle(value.Title + suffix) { value = selection.Values.Contains(value.Id) };
                    if (value.Id == axis.DefaultValueId) include.tooltip = "既定値";
                    include.RegisterValueChangedCallback(change =>
                    {
                        if (change.newValue) selection.Values.Add(value.Id);
                        else selection.Values.Remove(value.Id);
                        UpdateAxisSummary();
                        InvalidatePlan();
                    });
                    values.Add(include);
                }
            }

            m_Settings.Add(Heading("組み合わせ方式"));
            var modes = Enum.GetValues(typeof(ComparisonGenerationMode)).Cast<ComparisonGenerationMode>().ToList();
            var mode = new PopupField<ComparisonGenerationMode>(modes, m_Mode, ModeLabel, ModeLabel);
            m_Settings.Add(mode);
            var randomOptions = new VisualElement();
            m_Settings.Add(randomOptions);
            var seed = new IntegerField("乱数シード") { value = m_Seed };
            seed.RegisterValueChangedCallback(change => { m_Seed = change.newValue; InvalidatePlan(); });
            randomOptions.Add(seed);
            var count = new IntegerField("ケース数") { value = m_RandomCount };
            count.RegisterValueChangedCallback(change => { m_RandomCount = change.newValue; InvalidatePlan(); });
            randomOptions.Add(count);
            randomOptions.style.display = m_Mode == ComparisonGenerationMode.Random ? DisplayStyle.Flex : DisplayStyle.None;
            mode.RegisterValueChangedCallback(change =>
            {
                m_Mode = change.newValue;
                randomOptions.style.display = m_Mode == ComparisonGenerationMode.Random ? DisplayStyle.Flex : DisplayStyle.None;
                InvalidatePlan();
            });
            m_Settings.Add(new Button(() => TryAction(Generate)) { text = "ケースを生成" });
            InvalidatePlan();
        }

        private void BuildOutput(VisualElement output)
        {
            var tabs = Row();
            tabs.Add(new Button(() => ShowResults(false)) { text = "生成ケース" });
            tabs.Add(new Button(() => ShowResults(true)) { text = "実行結果" });
            m_Load = new Button(() => TryAction(LoadResults)) { text = "結果 JSON を開く" };
            tabs.Add(m_Load);
            output.Add(tabs);

            m_Coverage = WrapLabel();
            output.Add(m_Coverage);
            m_Status = WrapLabel();
            output.Add(m_Status);

            var caseArea = new VisualElement();
            caseArea.style.flexGrow = 1;
            output.Add(caseArea);
            m_CaseList = MakeList(m_Cases, index => CaseLabel(m_Cases[index]));
            caseArea.Add(m_CaseList);
            var caseActions = Row();
            m_CasePreview = new Button(() => TryAction(() => Preview(m_CaseList.selectedItem as ComparisonAxisCase)))
                { text = "選択ケースを表示" };
            m_RunSelected = new Button(() => TryAction(() =>
            {
                if (m_CaseList.selectedItem is ComparisonAxisCase testCase) Run(new[] { testCase });
            })) { text = "選択ケースを実行" };
            m_Run = new Button(() => TryAction(() => Run(m_Cases.ToArray(), m_Plan))) { text = "生成ケースを実行" };
            caseActions.Add(m_CasePreview);
            caseActions.Add(m_RunSelected);
            caseActions.Add(m_Run);
            caseArea.Add(caseActions);

            var resultArea = new VisualElement();
            resultArea.style.flexGrow = 1;
            output.Add(resultArea);
            var failures = new Toggle("失敗とエラーのみ表示") { value = m_FailedOnly };
            failures.RegisterValueChangedCallback(change => { m_FailedOnly = change.newValue; RebuildResults(); });
            resultArea.Add(failures);
            m_ResultList = MakeList(m_VisibleResults, index =>
            {
                ComparisonAxisResult result = m_VisibleResults[index];
                return OutcomeLabel(result.Outcome) + "  " + CaseLabel(result.Case);
            });
            resultArea.Add(m_ResultList);
            m_Detail = WrapLabel();
            m_Detail.style.maxHeight = 72;
            resultArea.Add(m_Detail);
            var resultActions = Row();
            m_ResultPreview = new Button(() => TryAction(() => Preview(SelectedResult()?.Case)))
                { text = "選択結果を再現" };
            m_ReplayFailures = new Button(() => TryAction(() => ReplayResults(failuresOnly: true))) { text = "失敗を再実行" };
            m_ReplaySequence = new Button(() => TryAction(() => ReplayResults(failuresOnly: false))) { text = "全件を記録順で再実行" };
            m_Reveal = new Button(() => TryAction(RevealSelectedResult)) { text = "画像・記録を表示" };
            resultActions.Add(m_ResultPreview);
            resultActions.Add(m_ReplayFailures);
            resultActions.Add(m_ReplaySequence);
            resultActions.Add(m_Reveal);
            resultArea.Add(resultActions);

            var runActions = Row();
            m_Stop = new Button(ComparisonAxisRunner.Cancel) { text = "実行を中止" };
            m_ClosePreview = new Button(() => TryAction(ComparisonAxisRunner.ClosePreview)) { text = "比較プレビューを閉じる" };
            runActions.Add(m_Stop);
            runActions.Add(m_ClosePreview);
            output.Add(runActions);

            m_CaseList.selectionChanged += _ => UpdateButtons();
            m_ResultList.selectionChanged += _ => UpdateButtons();
            m_CaseList.itemsChosen += _ => TryAction(() => Preview(m_CaseList.selectedItem as ComparisonAxisCase));
            m_ResultList.itemsChosen += _ => TryAction(() => Preview(SelectedResult()?.Case));
            m_CaseList.userData = caseArea;
            m_ResultList.userData = resultArea;
            ShowResults(m_ShowResults);
        }

        private void Generate()
        {
            var values = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (ComparisonAxisDefinition axis in m_Axes.Where(axis => !axis.IsObserver))
            {
                AxisSelection selection = m_Selections.Find(item => item.Id == axis.Id);
                if (selection == null || !selection.Enabled) continue;
                string[] selected = axis.Values.Where(value => selection.Values.Contains(value.Id)).Select(value => value.Id).ToArray();
                if (selected.Length == 0) throw new InvalidOperationException($"{axis.Title} の値を1つ以上選んでください。");
                values.Add(axis.Id, selected);
            }
            if (values.Count == 0) throw new InvalidOperationException("組み合わせに含める軸を選んでください。");
            if (m_Mode == ComparisonGenerationMode.Random && m_RandomCount < 1)
                throw new InvalidOperationException("乱数のケース数を1以上にしてください。");

            m_Plan = ComparisonAxisPlan.Create(values, m_Mode, m_Seed, m_RandomCount);
            m_Cases.Clear();
            m_Cases.AddRange(m_Plan.Cases);
            m_CaseList.ClearSelection();
            m_CaseList.RefreshItems();
            m_Coverage.text = m_Plan.Required > 0
                ? $"{m_Cases.Count} ケース    網羅 {m_Plan.Covered}/{m_Plan.Required}（{(double)m_Plan.Covered / m_Plan.Required:P1}）"
                : m_Mode == ComparisonGenerationMode.Random
                    ? $"{m_Cases.Count} ケース    乱数シード {m_Seed}"
                    : $"{m_Cases.Count} ケース    選択範囲の有効な組み合わせ 0";
            m_Status.text = m_Cases.Count == 0 ? "値の選択と軸の組み合わせを確認してください。" : string.Empty;
            ShowResults(false);
            if (m_Cases.Count > 0) m_CaseList.SetSelection(0);
        }

        private void Run(IReadOnlyList<ComparisonAxisCase> cases, ComparisonAxisPlan plan = null)
        {
            if (cases.Count == 0 || ComparisonAxisRunner.IsRunning) return;
            BeginRun(cases.Count);
            ComparisonAxisRunner.Run(cases, OnCaseFinished, OnRunFinished, OnRunError, plan);
        }

        private void ReplayResults(bool failuresOnly)
        {
            int count = failuresOnly ? m_FailureCount : m_Results.Count;
            if (count == 0 || string.IsNullOrEmpty(m_ResultPath) || ComparisonAxisRunner.IsRunning) return;
            string path = m_ResultPath;
            ComparisonAxisRunner.RunRecorded(path, failuresOnly, OnCaseFinished, OnRunFinished, OnRunError);
            BeginRun(count);
        }

        private void BeginRun(int count)
        {
            m_Results.Clear();
            m_FailureCount = 0;
            m_ResultPath = null;
            RebuildResults();
            ShowResults(true);
            m_Status.text = $"{count} ケースを実行中";
            m_Status.tooltip = string.Empty;
        }

        private void OnCaseFinished(ComparisonAxisResult result)
        {
            if (this == null) return;
            m_Results.Add(result);
            if (IsFailure(result)) m_FailureCount++;
            if (!m_FailedOnly || IsFailure(result))
            {
                m_VisibleResults.Add(result);
                m_ResultList.RefreshItems();
            }
            m_Status.text = $"記録済み {m_Results.Count} 件    失敗・エラー {m_FailureCount} 件";
            UpdateButtons();
        }

        private void OnRunFinished(string runJsonPath)
        {
            if (this == null) return;
            TryAction(() => DisplaySavedResults(runJsonPath));
        }

        private void OnRunError(Exception error)
        {
            if (this == null) return;
            m_Status.text = error.Message;
            m_Status.tooltip = error.Message;
            UpdateButtons();
        }

        private void LoadResults()
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "ComparisonAxes"));
            string path = EditorUtility.OpenFilePanel("比較テストの結果 JSON", directory, "json");
            if (string.IsNullOrEmpty(path)) return;
            DisplaySavedResults(path);
        }

        private void DisplaySavedResults(string path)
        {
            ComparisonAxisResult[] results = ComparisonAxisRunner.LoadResults(path);
            m_ResultPath = path;
            m_Results.Clear();
            m_Results.AddRange(results.Where(result => result != null));
            m_FailureCount = m_Results.Count(IsFailure);
            int notRun = m_Results.Count(result => result.Outcome == "NotRun");
            int unavailable = m_Results.Count(result => result.Outcome == "Unavailable");
            RebuildResults();
            ShowResults(true);
            m_Status.text = $"記録 {m_Results.Count} 件    失敗・エラー {m_FailureCount} 件    測定不可 {unavailable} 件    未実行 {notRun} 件";
            m_Status.tooltip = path;
        }

        private static void Preview(ComparisonAxisCase testCase)
        {
            if (testCase != null && !ComparisonAxisRunner.IsRunning && !EditorApplication.isPlayingOrWillChangePlaymode)
                ComparisonAxisRunner.Preview(testCase);
        }

        private void RevealSelectedResult()
        {
            string directory = SelectedResult()?.Directory;
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                EditorUtility.RevealInFinder(directory);
        }

        private void InvalidatePlan()
        {
            m_Plan = null;
            m_Cases.Clear();
            m_CaseList.ClearSelection();
            m_CaseList.RefreshItems();
            m_Coverage.text = "値を選んでケースを生成してください。";
            UpdateButtons();
        }

        private void RebuildResults()
        {
            m_ResultList.ClearSelection();
            m_VisibleResults.Clear();
            m_VisibleResults.AddRange(m_FailedOnly ? m_Results.Where(IsFailure) : m_Results);
            m_ResultList.RefreshItems();
            UpdateButtons();
        }

        private void ShowResults(bool show)
        {
            m_ShowResults = show;
            ((VisualElement)m_CaseList.userData).style.display = show ? DisplayStyle.None : DisplayStyle.Flex;
            ((VisualElement)m_ResultList.userData).style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool running = ComparisonAxisRunner.IsRunning;
            bool canCompare = !running && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling;
            ComparisonAxisResult result = SelectedResult();
            m_Settings.SetEnabled(canCompare);
            m_CasePreview.SetEnabled(canCompare && m_CaseList.selectedIndex >= 0);
            m_RunSelected.SetEnabled(canCompare && m_CaseList.selectedIndex >= 0);
            m_Run.SetEnabled(canCompare && m_Cases.Count > 0);
            m_ResultPreview.SetEnabled(canCompare && result?.Case != null);
            m_ReplayFailures.SetEnabled(canCompare && m_FailureCount > 0);
            m_ReplaySequence.SetEnabled(canCompare && m_Results.Count > 0 && !string.IsNullOrEmpty(m_ResultPath));
            m_Reveal.SetEnabled(!string.IsNullOrEmpty(result?.Directory));
            m_ClosePreview.SetEnabled(canCompare);
            m_Load.SetEnabled(!running);
            m_Stop.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
            string detail = result?.Detail ?? string.Empty;
            if (m_Detail.text != detail)
            {
                m_Detail.text = detail;
                m_Detail.tooltip = detail;
            }
        }

        private ComparisonAxisResult SelectedResult() => m_ResultList.selectedItem as ComparisonAxisResult;

        private void TryAction(Action action)
        {
            try { action(); }
            catch (Exception error) { OnRunError(error); }
            UpdateButtons();
        }

        private static bool IsFailure(ComparisonAxisResult result) => result.Outcome == "Failed" || result.Outcome == "Error";
        private static string CaseLabel(ComparisonAxisCase testCase) => testCase == null
            ? "ケース情報なし" : $"{testCase.Id}  {testCase.Description}";

        private static string ModeLabel(ComparisonGenerationMode mode) => mode switch
        {
            ComparisonGenerationMode.Single => "単体網羅",
            ComparisonGenerationMode.Pairwise => "Pairwise（2因子）",
            ComparisonGenerationMode.ThreeWay => "3因子",
            ComparisonGenerationMode.FourWay => "4因子",
            ComparisonGenerationMode.Boundary => "境界値",
            ComparisonGenerationMode.Random => "乱数",
            _ => mode.ToString(),
        };

        private static string OutcomeLabel(string outcome) => outcome switch
        {
            "Passed" => "合格",
            "Failed" => "失敗",
            "Error" => "エラー",
            "NotRun" => "未実行",
            _ => outcome,
        };

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 4;
            return row;
        }

        private static Label Heading(string text)
        {
            var label = new Label(text);
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 5;
            return label;
        }

        private static Label WrapLabel()
        {
            var label = new Label();
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private static ListView MakeList(IList items, Func<int, string> getLabel)
        {
            var view = new ListView(items, 23,
                () =>
                {
                    var label = new Label();
                    label.style.unityTextAlign = TextAnchor.MiddleLeft;
                    label.style.overflow = Overflow.Hidden;
                    label.style.textOverflow = TextOverflow.Ellipsis;
                    return label;
                },
                (element, index) =>
                {
                    var label = (Label)element;
                    label.text = getLabel(index);
                    label.tooltip = label.text;
                });
            view.selectionType = SelectionType.Single;
            view.showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly;
            view.style.flexGrow = 1;
            view.style.minHeight = 80;
            return view;
        }
    }
}
