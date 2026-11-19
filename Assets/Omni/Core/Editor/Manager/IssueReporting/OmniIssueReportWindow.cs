using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>ファイル内容を確認してから、提供先ごとにコピー・提出用出力を選びます。</summary>
    internal sealed class OmniIssueReportWindow : EditorWindow
    {
        private OmniIssueReport report;
        [SerializeField] private string reportId;
        private string status = "", selected = "screenshots/Difference.png";
        private Texture2D image;
        private Vector2 scroll;
        private bool editDescription;
        private string summary = "標準・対数描画の差異", expected = "", actual = "";
        private OmniIssueReport.Category category;
        private OmniIssueReport.Urgency urgency;

        internal static void CaptureAndOpen()
        {
            var window = GetWindow<OmniIssueReportWindow>("Report Issue");
            window.Run(() => { var next = OmniIssueReport.CaptureComparison(); window.report = next;
                window.reportId = Path.GetFileName(next.DirectoryPath);
                window.Preview("screenshots/Difference.png"); return "ローカルに保存しました。"; });
        }

        private void OnEnable()
        {
            if (string.IsNullOrEmpty(reportId)) return;
            Run(() => { report = OmniIssueReport.Resume(reportId);
                if (report == null) return "以前の調査結果は Library/OmniIssueReports/" + reportId + " にあります。";
                Preview("screenshots/Difference.png"); return "ローカル報告を復元しました。"; });
        }

        private void Run(Func<string> action)
        {
            try { status = action(); }
            catch (Exception e) { status = e.Message; }
            Repaint();
        }

        private void Preview(string name)
        {
            selected = name;
            OnDisable();
            if (name.EndsWith(".png", StringComparison.Ordinal))
            {
                image = new Texture2D(2, 2);
                image.hideFlags = HideFlags.HideAndDontSave;
                image.LoadImage(report.GetFile(name));
            }
        }

        private void OnDisable()
        {
            if (image != null) DestroyImmediate(image);
            image = null;
        }

        private static Renderer[] SelectedRenderers() => Selection.gameObjects
            .Where(go => go.scene.IsValid() && go.scene.isLoaded)
            .SelectMany(go => go.GetComponentsInChildren<Renderer>(true)).Distinct().ToArray();

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(status, MessageType.Info);
            if (GUILayout.Button("再撮影")) CaptureAndOpen();
            if (report == null) return;
            EditorGUILayout.LabelField("Level " + report.Level + "    ローカルプレビュー");
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (string name in report.Contents)
                if (GUILayout.Toggle(selected == name, name, EditorStyles.miniButton) && selected != name) Preview(name);
            if (image != null)
                GUI.DrawTexture(GUILayoutUtility.GetRect(64, 320, GUILayout.ExpandWidth(true)), image, ScaleMode.ScaleToFit);
            else
            {
                string contents = System.Text.Encoding.UTF8.GetString(report.GetFile(selected));
                float height = EditorStyles.textArea.CalcHeight(new GUIContent(contents), Mathf.Max(100, position.width - 36));
                EditorGUILayout.SelectableLabel(contents, EditorStyles.textArea, GUILayout.Height(Mathf.Max(150, height)));
            }
            EditorGUILayout.EndScrollView();
            editDescription = EditorGUILayout.Foldout(editDescription, "症状・原因候補・緊急度");
            if (editDescription)
            {
                summary = EditorGUILayout.TextField("概要", summary);
                expected = EditorGUILayout.TextField("期待結果", expected);
                actual = EditorGUILayout.TextField("実際の結果", actual);
                category = (OmniIssueReport.Category)EditorGUILayout.EnumPopup("推定分類", category);
                urgency = (OmniIssueReport.Urgency)EditorGUILayout.EnumPopup("緊急度", urgency);
                if (GUILayout.Button("報告に反映"))
                    Run(() => { report.SetDescription(category, urgency, summary, expected, actual);
                        Preview("issue.md"); return "報告に反映しました。"; });
            }
            if (GUILayout.Button("選択した Renderer を診断（Level 2）"))
                Run(() => { report.GetAffectedRenderers(SelectedRenderers()); Preview("shader-info/dependencies.json"); return "選択範囲を記録しました。"; });
            if (GUILayout.Button("詳細な Material 設定を追加（Level 4）") && EditorUtility.DisplayDialog("詳細情報の追加",
                "選択した材質のカリング・深度書き込み・透明度・表面設定の数値を提出候補に含めますか？", "含める", "キャンセル"))
                Run(() => { report.InspectSelection(SelectedRenderers(), true); Preview("shader-info/dependencies.json"); return "詳細設定を追加しました。"; });
            if (GUILayout.Button("選択した対象から隔離した再現候補を作成"))
                Run(() => { report.CreateReproductionScene(SelectedRenderers()); Preview("changes.md");
                    return "再現候補を作成しました。local/workspace.txt に隔離先があります。"; });
            if (report.Workspace != null && GUILayout.Button("独立プロジェクトの検証結果を取り込む"))
                Run(() => { report.ImportValidation(); Preview("diagnosis.md"); return "検証結果を記録しました。"; });
            if (GUILayout.Button("調査プロンプトをコピー") && EditorUtility.DisplayDialog("AI サービス向け",
                "ローカル調査の手順と相対パスをコピーします。貼り付ける AI サービスへの提供を許可しますか？", "コピー", "キャンセル"))
                EditorGUIUtility.systemCopyBuffer = report.Prompt;
            if (GUILayout.Button("Issue 本文をコピー") && EditorUtility.DisplayDialog("開発者向け",
                "issue.md の内容をクリップボードにコピーしますか？", "コピー", "キャンセル"))
                EditorGUIUtility.systemCopyBuffer = report.IssueBody;
            if (GUILayout.Button("開発者向けパッケージを書き出す") && EditorUtility.DisplayDialog("開発者向け",
                "一覧の画像とファイル内容を確認しましたか？ この内容の提出用コピーをローカルに作成します。", "書き出す", "キャンセル"))
                Run(() => { string path = report.ExportDiagnosticPackage(); EditorUtility.RevealInFinder(path); return path; });
            if (GUILayout.Button("ローカル調査フォルダーを表示")) EditorUtility.RevealInFinder(report.DirectoryPath);
        }
    }
}
