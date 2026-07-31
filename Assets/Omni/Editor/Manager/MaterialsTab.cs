using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Materials タブ — マテリアルのスキャン・変換・適用・復元・検証を統合した UI です。
    /// </summary>
    public sealed class MaterialsTab : IOmniManagerTab
    {
        public string DisplayName => "マテリアル";

        // ── 状態 ────────────────────────────────────────────────

        private List<MaterialEntry> m_MaterialEntries = new();
        private OmniSceneScanner.SceneSummary m_Summary;
        private Vector2 m_MaterialScrollPos;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        private bool m_ShowOnlyMissing;
        private int m_ScanScope;       // 0 = シーン内のみ, 1 = すべて
        private int m_DisplayMode;     // 0 = 元のマテリアル, 1 = 放射マテリアル
        private float m_LastRefreshTime;
        private bool m_RadialApplied;

        // 列幅
        private float m_ColStatusWidth = 70f;
        private float m_ColMaterialWidth = 180f;
        private float m_ColShaderWidth = 160f;
        private float m_ColUsageWidth = 50f;
        private float m_ColActionWidth = 150f;

        public void OnEnable()
        {
            Refresh();
        }

        public void OnDisable() { }

        public void Refresh()
        {
            m_Summary = OmniSceneScanner.CollectSummary();
            m_MaterialEntries = m_ScanScope == 0
                ? OmniMaterialScanner.ScanUsedInActiveScene()
                : OmniMaterialScanner.Scan("Assets");
            m_LastRefreshTime = Time.realtimeSinceStartup;
        }

        public void OnGUI()
        {
            if (OmniManagerUserSettings.AutoRefresh &&
                Time.realtimeSinceStartup - m_LastRefreshTime > OmniManagerUserSettings.RefreshInterval)
            {
                Refresh();
            }

            DrawToolbar();
            EditorGUILayout.Space();
            DrawDisplayModeBar();
            EditorGUILayout.Space();
            DrawSceneSummary();
            EditorGUILayout.Space();
            DrawMaterialList();
            EditorGUILayout.Space();
            DrawLog();
        }

        // ── ツールバー ──────────────────────────────────────────

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("再スキャン", EditorStyles.toolbarButton, GUILayout.Width(56f)))
                    Refresh();

                if (GUILayout.Button("変換", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    ConvertAllMaterials();

                if (GUILayout.Button("不足を生成", EditorStyles.toolbarButton, GUILayout.Width(64f)))
                    GenerateMissing();

                if (GUILayout.Button("検証", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    ValidateScene();

                if (GUILayout.Button("設定", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    SettingsService.OpenProjectSettings("Project/Omni");

                // 検索 + フィルター（設定ボタンの右）
                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(100f));
                if (GUILayout.Button("", EditorStyles.toolbarButton, GUILayout.Width(16f)) &&
                    !string.IsNullOrEmpty(m_SearchFilter))
                {
                    m_SearchFilter = "";
                    GUI.FocusControl(null);
                }

                int newScope = GUILayout.Toolbar(m_ScanScope,
                    new[] { "シーン内のみ", "すべて" }, EditorStyles.toolbarButton);
                if (newScope != m_ScanScope)
                {
                    m_ScanScope = newScope;
                    Refresh();
                }

                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing,
                    "未変換のみ", EditorStyles.toolbarButton, GUILayout.Width(64f));
            }
        }

        // ── 表示切替 ────────────────────────────────────────────

        private void DrawDisplayModeBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("マテリアル表示:", GUILayout.Width(90f));
                int newMode = GUILayout.Toolbar(m_DisplayMode,
                    new[] { "元のマテリアル", "放射マテリアル" });
                if (newMode != m_DisplayMode)
                {
                    if (newMode == 1)
                    {
                        // 放射マテリアルに切替 → Apply
                        if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                            EditorUtility.DisplayDialog("放射マテリアルに切替",
                                "シーン内の全マテリアルを Omni 変換版に差し替えます。",
                                "実行", "キャンセル"))
                        {
                            if (OmniMaterialReplacer.SaveSceneIfUserWantsTo())
                            {
                                (int r, int t) = OmniMaterialReplacer.ApplyToScene();
                                OmniMaterialReplacer.EnsureRadialCameraOnMain();
                                AppendLog($"放射マテリアル適用: Renderer {r}件, Terrain {t}件");
                                m_DisplayMode = 1;
                                m_RadialApplied = true;
                                Refresh();
                            }
                        }
                    }
                    else
                    {
                        // 元のマテリアルに切替 → Revert
                        if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                            EditorUtility.DisplayDialog("元のマテリアルに戻す",
                                "シーン内の全マテリアルを元に戻します。",
                                "実行", "キャンセル"))
                        {
                            OmniMaterialReplacer.Revert();
                            AppendLog("元のマテリアルに復元しました。");
                            m_DisplayMode = 0;
                            m_RadialApplied = false;
                            Refresh();
                        }
                    }
                }

                GUILayout.FlexibleSpace();
            }
        }

        // ── シーンサマリー ──────────────────────────────────────

        private void DrawSceneSummary()
        {
            EditorGUILayout.LabelField("シーン概要", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem("シーン", m_Summary.SceneName, Color.white);
                DrawSummaryItem("Renderer", $"{m_Summary.TotalRenderers}", Color.white);
                DrawSummaryItem("Omni 対応済",
                    $"{m_Summary.OmniRenderers}",
                    m_Summary.OmniRenderers == m_Summary.TotalRenderers ? Color.green : Color.yellow);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem("マテリアル", $"{m_Summary.TotalMaterials}", Color.white);
                DrawSummaryItem("Omni 版あり", $"{m_Summary.OmniMaterials}", Color.white);
                DrawSummaryItem("カメラ", $"{m_Summary.TotalCameras}", Color.white);
                DrawSummaryItem("Omni Camera",
                    $"{m_Summary.OmniCameras}",
                    m_Summary.OmniCameras > 0 ? Color.green : Color.yellow);
            }
        }

        private static void DrawSummaryItem(string label, string value, Color color)
        {
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(160f)))
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(80f));
                var style = new GUIStyle(GUI.skin.label);
                style.normal.textColor = color;
                EditorGUILayout.LabelField(value, style);
            }
        }

        // ── マテリアル一覧 ──────────────────────────────────────

        private void DrawMaterialList()
        {
            var filtered = GetFilteredEntries();
            EditorGUILayout.LabelField(
                $"マテリアル一覧 ({filtered.Count}/{m_MaterialEntries.Count})",
                EditorStyles.boldLabel);

            // ヘッダー（ドラッグで列幅調整）
            using (new EditorGUILayout.HorizontalScope(GUI.skin.box))
            {
                DrawResizableHeader("状態", ref m_ColStatusWidth);
                DrawResizableHeader("元マテリアル", ref m_ColMaterialWidth);
                DrawResizableHeader("シェーダー", ref m_ColShaderWidth);
                DrawResizableHeader("使用数", ref m_ColUsageWidth);
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField("操作", GUILayout.Width(m_ColActionWidth));
            }

            m_MaterialScrollPos = EditorGUILayout.BeginScrollView(
                m_MaterialScrollPos, GUILayout.ExpandHeight(true));

            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField(
                    m_MaterialEntries.Count == 0
                        ? "マテリアルが見つかりません。「再スキャン」を押してください。"
                        : "フィルターに一致するマテリアルがありません。");
            }

            for (int i = 0; i < filtered.Count; i++)
            {
                DrawMaterialRow(filtered[i], i % 2 == 1);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawResizableHeader(string label, ref float width)
        {
            Rect headerRect = EditorGUILayout.GetControlRect(GUILayout.Width(width));
            GUI.Label(headerRect, label, EditorStyles.boldLabel);

            // 右端にドラッグハンドル（視覚的な縦線）
            Rect handleRect = new(headerRect.xMax - 3f, headerRect.y, 6f, headerRect.height);
            EditorGUI.DrawRect(new Rect(handleRect.x + 2f, handleRect.y, 1f, handleRect.height),
                new Color(0.4f, 0.4f, 0.4f));
            EditorGUIUtility.AddCursorRect(handleRect, MouseCursor.ResizeHorizontal);

            int controlId = GUIUtility.GetControlID(FocusType.Passive);

            switch (Event.current.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (handleRect.Contains(Event.current.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        Event.current.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId)
                    {
                        width = Mathf.Max(40f, width + Event.current.delta.x);
                        Event.current.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        Event.current.Use();
                    }
                    break;
            }
        }

        private void DrawMaterialRow(MaterialEntry entry, bool isOdd)
        {
            Color bgColor = isOdd ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.20f, 0.20f, 0.20f);
            Rect rowRect = EditorGUILayout.BeginHorizontal(GUI.skin.box);
            EditorGUI.DrawRect(rowRect, bgColor);

            Color statusColor = GetStatusColor(entry.Status);
            var statusStyle = new GUIStyle(GUI.skin.label) { normal = { textColor = statusColor } };
            EditorGUILayout.LabelField(GetStatusLabel(entry.Status), statusStyle,
                GUILayout.Width(m_ColStatusWidth));

            if (GUILayout.Button(
                entry.SourceMaterial != null ? entry.SourceMaterial.name : Path.GetFileName(entry.SourcePath),
                EditorStyles.linkLabel, GUILayout.Width(m_ColMaterialWidth)))
            {
                if (entry.SourceMaterial != null)
                {
                    Selection.activeObject = entry.SourceMaterial;
                    EditorGUIUtility.PingObject(entry.SourceMaterial);
                }
            }

            EditorGUILayout.LabelField(entry.ShaderName, GUILayout.Width(m_ColShaderWidth));
            EditorGUILayout.LabelField(entry.SceneUsageCount.ToString(), GUILayout.Width(m_ColUsageWidth));
            GUILayout.FlexibleSpace();

            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(m_ColActionWidth)))
            {
                if (entry.Status == MaterialStatus.NotGenerated || entry.Status == MaterialStatus.MissingOmni)
                {
                    if (GUILayout.Button("生成", GUILayout.Width(44f)))
                    {
                        Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                        AppendLog(result != null
                            ? $"生成: {entry.SourcePath} → {entry.OmniPath}"
                            : $"生成失敗: {entry.SourcePath}");
                        Refresh();
                    }
                }
                else if (entry.Status == MaterialStatus.Generated || entry.Status == MaterialStatus.UpToDate)
                {
                    if (GUILayout.Button("再生成", GUILayout.Width(52f)))
                    {
                        if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                            EditorUtility.DisplayDialog("再生成",
                                $"既存の Omni マテリアルを上書きします。\n{entry.OmniPath}", "実行", "キャンセル"))
                        {
                            OmniMaterialGenerator.Regenerate(entry.SourceMaterial);
                            AppendLog($"再生成: {entry.SourcePath}");
                            Refresh();
                        }
                    }

                    if (GUILayout.Button("Ping", GUILayout.Width(44f)))
                    {
                        if (entry.OmniMaterial != null)
                        {
                            Selection.activeObject = entry.OmniMaterial;
                            EditorGUIUtility.PingObject(entry.OmniMaterial);
                        }
                    }
                }
                else if (entry.Status == MaterialStatus.UnsupportedShader)
                {
                    EditorGUILayout.LabelField("非対応", GUILayout.Width(52f));
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        // ── 一括操作 ────────────────────────────────────────────

        private void ConvertAllMaterials()
        {
            int matConverted = 0, matSkipped = 0, sgConverted = 0;

            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                MaterialEntry entry = m_MaterialEntries[i];
                if (entry.SourceMaterial == null) continue;
                if (entry.Status == MaterialStatus.UnsupportedShader ||
                    entry.Status == MaterialStatus.Skipped)
                {
                    matSkipped++;
                    continue;
                }

                string shaderPath = AssetDatabase.GetAssetPath(entry.SourceMaterial.shader);
                if (!string.IsNullOrEmpty(shaderPath) &&
                    shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    string sgResult = RadialMaterialConverter.ConvertShaderGraph(shaderPath);
                    if (sgResult != null) sgConverted++;
                }

                Material result = RadialMaterialConverter.ConvertMaterial(entry.SourceMaterial);
                if (result != null)
                    matConverted++;
            }

            AssetDatabase.Refresh();
            AppendLog($"完了: マテリアル {matConverted}件, ShaderGraph {sgConverted}件, スキップ {matSkipped}件");
            Refresh();
        }

        private void GenerateMissing()
        {
            var missing = m_MaterialEntries.FindAll(
                e => e.Status == MaterialStatus.NotGenerated || e.Status == MaterialStatus.MissingOmni);

            if (missing.Count == 0)
            {
                AppendLog("生成が必要なマテリアルはありません。");
                return;
            }

            int count = 0;
            for (int i = 0; i < missing.Count; i++)
            {
                Material result = OmniMaterialGenerator.Generate(missing[i].SourceMaterial);
                if (result != null)
                {
                    count++;
                    AppendLog($"生成: {missing[i].SourcePath}");
                }
            }

            AssetDatabase.Refresh();
            AppendLog($"不足分生成完了: {count}/{missing.Count}");
            Refresh();
        }

        private void ValidateScene()
        {
            string report = OmniMaterialReplacer.Validate();
            AppendLog("検証結果:\n" + report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Omni 検証", report, "OK");
        }

        // ── ヘルパー ────────────────────────────────────────────

        private List<MaterialEntry> GetFilteredEntries()
        {
            var result = new List<MaterialEntry>();
            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                MaterialEntry e = m_MaterialEntries[i];

                if (m_ShowOnlyMissing &&
                    e.Status != MaterialStatus.NotGenerated &&
                    e.Status != MaterialStatus.MissingOmni)
                    continue;

                if (!string.IsNullOrEmpty(m_SearchFilter))
                {
                    string lower = m_SearchFilter.ToLowerInvariant();
                    if (!e.SourcePath.ToLowerInvariant().Contains(lower) &&
                        !e.ShaderName.ToLowerInvariant().Contains(lower))
                        continue;
                }

                result.Add(e);
            }

            return result;
        }

        private static Color GetStatusColor(MaterialStatus status)
        {
            switch (status)
            {
                case MaterialStatus.Generated:
                case MaterialStatus.UpToDate:
                    return new Color(0.3f, 0.85f, 0.3f);
                case MaterialStatus.NotGenerated:
                case MaterialStatus.MissingOmni:
                    return new Color(0.9f, 0.7f, 0.2f);
                case MaterialStatus.UnsupportedShader:
                case MaterialStatus.Skipped:
                    return new Color(0.5f, 0.5f, 0.5f);
                case MaterialStatus.Conflict:
                case MaterialStatus.SourceChanged:
                case MaterialStatus.UserModified:
                    return new Color(0.95f, 0.4f, 0.3f);
                default:
                    return Color.white;
            }
        }

        private static string GetStatusLabel(MaterialStatus status)
        {
            switch (status)
            {
                case MaterialStatus.Generated: return "生成済";
                case MaterialStatus.UpToDate: return "最新";
                case MaterialStatus.NotGenerated: return "未生成";
                case MaterialStatus.SourceChanged: return "元変更";
                case MaterialStatus.UserModified: return "編集中";
                case MaterialStatus.MissingSource: return "元なし";
                case MaterialStatus.MissingOmni: return "Omniなし";
                case MaterialStatus.UnsupportedShader: return "非対応";
                case MaterialStatus.Conflict: return "競合";
                case MaterialStatus.Skipped: return "スキップ";
                default: return "不明";
            }
        }

        private void DrawLog()
        {
            if (string.IsNullOrEmpty(m_Log)) return;

            EditorGUILayout.LabelField("ログ", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(100f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();

                if (GUILayout.Button("クリア", GUILayout.Width(50f), GUILayout.Height(100f)))
                {
                    m_Log = "";
                }
            }
        }

        private void AppendLog(string message)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            m_Log = $"[{timestamp}] {message}\n{m_Log}";
            string[] lines = m_Log.Split('\n');
            if (lines.Length > 100)
                m_Log = string.Join("\n", lines, 0, 100);
        }
    }
}
