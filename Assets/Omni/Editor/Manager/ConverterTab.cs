using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Converter タブ — マテリアルのスキャン・変換・適用・復元・検証を統合した UI です。
    /// </summary>
    public sealed class ConverterTab : IOmniManagerTab
    {
        public string DisplayName => "Converter";

        private List<MaterialEntry> m_MaterialEntries = new();
        private OmniSceneScanner.SceneSummary m_Summary;
        private Vector2 m_MaterialScrollPos;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        private bool m_ShowOnlyMissing;
        private bool m_ShowOnlyUsedInScene = true;
        private float m_LastRefreshTime;

        public void OnEnable()
        {
            Refresh();
        }

        public void OnDisable() { }

        public void Refresh()
        {
            m_Summary = OmniSceneScanner.CollectSummary();
            m_MaterialEntries = m_ShowOnlyUsedInScene
                ? OmniMaterialScanner.ScanUsedInActiveScene()
                : OmniMaterialScanner.Scan("Assets");
            m_LastRefreshTime = Time.realtimeSinceStartup;
        }

        public void OnGUI()
        {
            // 自動更新
            if (OmniManagerUserSettings.AutoRefresh &&
                Time.realtimeSinceStartup - m_LastRefreshTime > OmniManagerUserSettings.RefreshInterval)
            {
                Refresh();
            }

            DrawToolbar();
            EditorGUILayout.Space();
            DrawSceneSummary();
            EditorGUILayout.Space();
            DrawMaterialList();
            EditorGUILayout.Space();
            DrawLog();
        }

        // ── ツールバー ────────────────────────────────────────

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("再スキャン", EditorStyles.toolbarButton, GUILayout.Width(80f)))
                {
                    Refresh();
                }

                GUILayout.Space(4f);

                if (GUILayout.Button("すべて変換", EditorStyles.toolbarButton, GUILayout.Width(80f)))
                {
                    ConvertAllMaterials();
                }

                if (GUILayout.Button("不足分を生成", EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    GenerateMissing();
                }

                GUILayout.Space(8f);

                // 適用・復元ボタン
                GUI.backgroundColor = new Color(0.3f, 0.6f, 0.9f);
                if (GUILayout.Button("シーンに適用", EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    ApplyToScene();
                }

                GUI.backgroundColor = new Color(0.9f, 0.6f, 0.3f);
                if (GUILayout.Button("元に戻す", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                {
                    RevertScene();
                }

                GUI.backgroundColor = Color.white;
                GUILayout.Space(4f);

                if (GUILayout.Button("検証", EditorStyles.toolbarButton, GUILayout.Width(50f)))
                {
                    ValidateScene();
                }

                if (GUILayout.Button("設定", EditorStyles.toolbarButton, GUILayout.Width(50f)))
                {
                    SettingsService.OpenProjectSettings("Project/Omni");
                }

                GUILayout.FlexibleSpace();

                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(160f));
                if (GUILayout.Button("", EditorStyles.toolbarButton, GUILayout.Width(16f)) &&
                    !string.IsNullOrEmpty(m_SearchFilter))
                {
                    m_SearchFilter = "";
                    GUI.FocusControl(null);
                }

                m_ShowOnlyUsedInScene = GUILayout.Toggle(m_ShowOnlyUsedInScene,
                    "シーン内のみ", EditorStyles.toolbarButton, GUILayout.Width(80f));
                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing,
                    "未変換のみ", EditorStyles.toolbarButton, GUILayout.Width(80f));
            }
        }

        // ── シーンサマリー ────────────────────────────────────

        private void DrawSceneSummary()
        {
            EditorGUILayout.LabelField("シーン概要", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("シーン", GUILayout.Width(80f));
                EditorGUILayout.LabelField(m_Summary.SceneName);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Renderer 数", GUILayout.Width(80f));
                EditorGUILayout.LabelField($"{m_Summary.TotalRenderers}");
                GUILayout.Space(20f);
                EditorGUILayout.LabelField("Omni 対応済", GUILayout.Width(80f));
                var style = new GUIStyle(GUI.skin.label);
                style.normal.textColor = m_Summary.OmniRenderers == m_Summary.TotalRenderers
                    ? Color.green : Color.yellow;
                EditorGUILayout.LabelField($"{m_Summary.OmniRenderers}", style);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("マテリアル", GUILayout.Width(80f));
                EditorGUILayout.LabelField($"{m_Summary.TotalMaterials}");
                GUILayout.Space(20f);
                EditorGUILayout.LabelField("Omni 版あり", GUILayout.Width(80f));
                EditorGUILayout.LabelField($"{m_Summary.OmniMaterials}");
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("カメラ", GUILayout.Width(80f));
                EditorGUILayout.LabelField($"{m_Summary.TotalCameras}");
                GUILayout.Space(20f);
                EditorGUILayout.LabelField("Omni Camera", GUILayout.Width(80f));
                var camStyle = new GUIStyle(GUI.skin.label);
                camStyle.normal.textColor = m_Summary.OmniCameras > 0 ? Color.green : Color.yellow;
                EditorGUILayout.LabelField($"{m_Summary.OmniCameras}", camStyle);
            }
        }

        // ── マテリアル一覧 ────────────────────────────────────

        private void DrawMaterialList()
        {
            EditorGUILayout.LabelField(
                $"マテリアル一覧 ({GetFilteredEntries().Count}/{m_MaterialEntries.Count})",
                EditorStyles.boldLabel);

            // ヘッダー
            using (new EditorGUILayout.HorizontalScope(GUI.skin.box))
            {
                EditorGUILayout.LabelField("状態", GUILayout.Width(80f));
                EditorGUILayout.LabelField("元マテリアル", GUILayout.Width(180f));
                EditorGUILayout.LabelField("シェーダー", GUILayout.Width(160f));
                EditorGUILayout.LabelField("使用数", GUILayout.Width(44f));
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField("操作", GUILayout.Width(150f));
            }

            m_MaterialScrollPos = EditorGUILayout.BeginScrollView(
                m_MaterialScrollPos, GUILayout.ExpandHeight(true));

            var filtered = GetFilteredEntries();
            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField(
                    m_MaterialEntries.Count == 0
                        ? "マテリアルが見つかりません。「再スキャン」を押してください。"
                        : "フィルターに一致するマテリアルがありません。");
            }

            for (int i = 0; i < filtered.Count; i++)
            {
                MaterialEntry entry = filtered[i];
                DrawMaterialRow(entry);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawMaterialRow(MaterialEntry entry)
        {
            bool isOdd = Array.IndexOf(GetFilteredEntries().ToArray(), entry) % 2 == 1;
            Color bgColor = isOdd ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.20f, 0.20f, 0.20f);
            Rect rowRect = EditorGUILayout.BeginHorizontal(GUI.skin.box);
            EditorGUI.DrawRect(rowRect, bgColor);

            // 状態
            Color statusColor = GetStatusColor(entry.Status);
            var statusStyle = new GUIStyle(GUI.skin.label) { normal = { textColor = statusColor } };
            EditorGUILayout.LabelField(GetStatusLabel(entry.Status), statusStyle, GUILayout.Width(80f));

            // 元マテリアル（クリックで Ping）
            if (GUILayout.Button(
                entry.SourceMaterial != null ? entry.SourceMaterial.name : Path.GetFileName(entry.SourcePath),
                EditorStyles.linkLabel, GUILayout.Width(180f)))
            {
                if (entry.SourceMaterial != null)
                {
                    Selection.activeObject = entry.SourceMaterial;
                    EditorGUIUtility.PingObject(entry.SourceMaterial);
                }
            }

            // シェーダー名
            EditorGUILayout.LabelField(entry.ShaderName, GUILayout.Width(160f));

            // 使用数
            EditorGUILayout.LabelField(entry.SceneUsageCount.ToString(), GUILayout.Width(44f));

            GUILayout.FlexibleSpace();

            // 操作ボタン
            if (entry.Status == MaterialStatus.NotGenerated || entry.Status == MaterialStatus.MissingOmni)
            {
                if (GUILayout.Button("生成", GUILayout.Width(44f)))
                {
                    Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                    if (result != null)
                    {
                        AppendLog($"生成: {entry.SourcePath} → {entry.OmniPath}");
                        if (OmniManagerUserSettings.ShowConfirmDialogs)
                            EditorUtility.DisplayDialog("生成完了",
                                $"Omni マテリアルを生成しました。\n{entry.OmniPath}", "OK");
                    }
                    else
                    {
                        AppendLog($"生成失敗: {entry.SourcePath}");
                    }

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
                        Material result = OmniMaterialGenerator.Regenerate(entry.SourceMaterial);
                        if (result != null)
                        {
                            AppendLog($"再生成: {entry.SourcePath}");
                        }

                        Refresh();
                    }
                }

                // Ping Omni マテリアル
                if (GUILayout.Button("Ping", GUILayout.Width(44f)))
                {
                    if (entry.OmniMaterial != null)
                    {
                        Selection.activeObject = entry.OmniMaterial;
                        EditorGUIUtility.PingObject(entry.OmniMaterial);
                    }
                }
            }

            if (entry.Status == MaterialStatus.UnsupportedShader)
            {
                EditorGUILayout.LabelField("非対応", GUILayout.Width(52f));
            }

            EditorGUILayout.EndHorizontal();
        }

        // ── 一括操作 ──────────────────────────────────────────

        private void ConvertAllMaterials()
        {
            // 一覧に表示されている全マテリアルを対象に変換
            int matConverted = 0;
            int matSkipped = 0;
            int sgConverted = 0;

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

                // ShaderGraph の場合は先に変換
                string shaderPath = AssetDatabase.GetAssetPath(entry.SourceMaterial.shader);
                if (!string.IsNullOrEmpty(shaderPath) &&
                    shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    string sgResult = RadialMaterialConverter.ConvertShaderGraph(shaderPath);
                    if (sgResult != null) sgConverted++;
                }

                Material result = RadialMaterialConverter.ConvertMaterial(entry.SourceMaterial);
                if (result != null)
                {
                    matConverted++;
                    AppendLog($"変換: {entry.SourcePath}");
                }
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

        private void ApplyToScene()
        {
            if (!OmniMaterialReplacer.SaveSceneIfUserWantsTo()) return;
            (int r, int t) = OmniMaterialReplacer.ApplyToScene();
            OmniMaterialReplacer.EnsureRadialCameraOnMain();
            AppendLog($"シーン適用: Renderer {r}件, Terrain {t}件");
            Refresh();
        }

        private void RevertScene()
        {
            OmniMaterialReplacer.Revert();
            AppendLog("シーンのマテリアルを元に戻しました。");
            Refresh();
        }

        private void ValidateScene()
        {
            string report = OmniMaterialReplacer.Validate();
            AppendLog("検証結果:\n" + report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Omni 検証", report, "OK");
        }

        // ── ヘルパー ──────────────────────────────────────────

        private List<MaterialEntry> GetFilteredEntries()
        {
            var result = new List<MaterialEntry>();
            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                MaterialEntry e = m_MaterialEntries[i];

                // 未変換のみフィルター
                if (m_ShowOnlyMissing &&
                    e.Status != MaterialStatus.NotGenerated &&
                    e.Status != MaterialStatus.MissingOmni)
                {
                    continue;
                }

                // 検索フィルター
                if (!string.IsNullOrEmpty(m_SearchFilter))
                {
                    string lower = m_SearchFilter.ToLowerInvariant();
                    if (!e.SourcePath.ToLowerInvariant().Contains(lower) &&
                        !e.ShaderName.ToLowerInvariant().Contains(lower))
                    {
                        continue;
                    }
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
                    return new Color(0.3f, 0.85f, 0.3f); // 緑
                case MaterialStatus.NotGenerated:
                case MaterialStatus.MissingOmni:
                    return new Color(0.9f, 0.7f, 0.2f); // 黄
                case MaterialStatus.UnsupportedShader:
                case MaterialStatus.Skipped:
                    return new Color(0.5f, 0.5f, 0.5f); // 灰
                case MaterialStatus.Conflict:
                case MaterialStatus.SourceChanged:
                case MaterialStatus.UserModified:
                    return new Color(0.95f, 0.4f, 0.3f); // 赤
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

            // 最大行数制限
            string[] lines = m_Log.Split('\n');
            if (lines.Length > 100)
            {
                m_Log = string.Join("\n", lines, 0, 100);
            }
        }
    }
}
