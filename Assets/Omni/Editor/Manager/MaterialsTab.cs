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
        private float m_ColActionWidth = 110f;
        private int m_SelectedMaterialIndex = -1;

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

                if (GUILayout.Button("生成", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    ConvertAllMaterials();

                if (GUILayout.Button("不足を生成", EditorStyles.toolbarButton, GUILayout.Width(64f)))
                    GenerateMissing();

                if (GUILayout.Button("検証", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    ValidateScene();

                if (GUILayout.Button("設定", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    SettingsService.OpenProjectSettings("Project/Omni");

                int newScope = GUILayout.Toolbar(m_ScanScope,
                    new[] { "シーン内のみ", "すべて" });
                if (newScope != m_ScanScope)
                {
                    m_ScanScope = newScope;
                    Refresh();
                }

                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing, "未変換のみ");

                GUILayout.FlexibleSpace();

                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(100f));
            }
        }

        // ── 表示切替 ────────────────────────────────────────────

        private static void SetRadialCameraEnabled(bool enable)
        {
            Camera main = Camera.main;
            if (main == null) return;

            var rc = main.GetComponent<ScaleSpace.RadialCamera>();
            if (enable)
            {
                if (rc == null) rc = main.gameObject.AddComponent<ScaleSpace.RadialCamera>();
                rc.enabled = true;
            }
            else
            {
                if (rc != null) rc.enabled = false;
            }
        }

        private bool AllGenerated()
        {
            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                MaterialEntry e = m_MaterialEntries[i];
                if (e.Status == MaterialStatus.UnsupportedShader || e.Status == MaterialStatus.Skipped)
                    continue;
                if (e.Status != MaterialStatus.Generated && e.Status != MaterialStatus.UpToDate)
                    return false;
            }
            return m_MaterialEntries.Count > 0;
        }

        private void DrawDisplayModeBar()
        {
            bool hasAllOmni = AllGenerated();
            bool canRevert = m_RadialApplied;

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("マテリアル表示:", GUILayout.Width(90f));

                // 元のマテリアル（Revert 可能なときだけ選択可）
                GUI.enabled = canRevert;
                if (GUILayout.Toggle(m_DisplayMode == 0, "元のマテリアル",
                    EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    if (m_DisplayMode != 0)
                    {
                        (int rr, int tt) = OmniMaterialReplacer.ForceRevert();
                        SetRadialCameraEnabled(false);
                        AppendLog($"元のマテリアルに復元: Renderer {rr}件, Terrain {tt}件。RadialCamera 無効化。");
                        m_DisplayMode = 0;
                        m_RadialApplied = false;
                        Refresh();
                    }
                }

                // 放射マテリアル（全生成済みのときだけ選択可）
                GUI.enabled = hasAllOmni;
                if (GUILayout.Toggle(m_DisplayMode == 1, "放射マテリアル",
                    EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    if (m_DisplayMode != 1)
                    {
                        if (OmniMaterialReplacer.SaveSceneIfUserWantsTo())
                        {
                            (int r, int t) = OmniMaterialReplacer.ApplyToScene();
                            SetRadialCameraEnabled(true);
                            AppendLog($"放射マテリアル適用: Renderer {r}件, Terrain {t}件, RadialCamera 有効化");
                            m_DisplayMode = 1;
                            m_RadialApplied = true;
                            Refresh();
                        }
                    }
                }

                GUI.enabled = true;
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
                DrawMaterialRow(filtered[i], i);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawResizableHeader(string label, ref float width)
        {
            Rect headerRect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.Height(18f));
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

        /// <summary>
        /// 指定されたオブジェクトを選択せずに固定インスペクター（Property Editor）で開きます。
        /// Hierarchy の選択は変更されません。
        /// </summary>
        private static void OpenLockedInspector(Object target)
        {
            if (target == null) return;
            EditorUtility.OpenPropertyEditor(target);
        }

        /// <summary>
        /// 対象オブジェクトを Ping（Project ウィンドウでハイライト）します。選択は変更しません。
        /// </summary>
        private static void PingObject(Object target)
        {
            if (target == null) return;
            EditorGUIUtility.PingObject(target);
        }

        private void DrawMaterialRow(MaterialEntry entry, int index)
        {
            bool selected = index == m_SelectedMaterialIndex;
            Color bgColor = selected ? new Color(0.25f, 0.45f, 0.70f)
                : (index % 2 == 1 ? new Color(0.21f, 0.21f, 0.21f) : new Color(0.18f, 0.18f, 0.18f));

            float rowHeight = 16f;
            Rect rowRect = EditorGUILayout.BeginHorizontal(GUI.skin.box,
                GUILayout.Height(rowHeight));
            EditorGUI.DrawRect(rowRect, bgColor);

            // クリックで行選択
            // ダブルクリック: 元マテリアルと Omni マテリアルの両方を固定インスペクターで開く
            if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
            {
                m_SelectedMaterialIndex = index;
                if (Event.current.clickCount >= 2)
                {
                    // 固定インスペクターで両方を開く（Hierarchy 選択は変更しない）
                    OpenLockedInspector(entry.SourceMaterial);
                    OpenLockedInspector(entry.OmniMaterial);
                }
                // ボタンがイベントを受け取れるよう Use() は呼ばない
            }

            var compactStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };

            Color statusColor = GetStatusColor(entry.Status);
            compactStyle.normal.textColor = statusColor;
            EditorGUILayout.LabelField(GetStatusLabel(entry.Status), compactStyle,
                GUILayout.Width(m_ColStatusWidth), GUILayout.Height(rowHeight));

            // 元マテリアル: リンク（クリックで Ping）
            var linkStyle = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string matName = entry.SourceMaterial != null
                ? entry.SourceMaterial.name : Path.GetFileName(entry.SourcePath);
            if (GUILayout.Button(matName, linkStyle,
                GUILayout.Width(m_ColMaterialWidth), GUILayout.Height(rowHeight)))
            {
                m_SelectedMaterialIndex = index;
                PingObject(entry.SourceMaterial);
            }

            // [元] [先] ボタン — マテリアル名のすぐ隣に配置
            var navBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                padding = new RectOffset(1, 1, 0, 0),
            };

            bool hasSource = entry.SourceMaterial != null;
            GUI.enabled = hasSource;
            if (GUILayout.Button(new GUIContent("元", "元マテリアルを Project でハイライト"),
                navBtnStyle, GUILayout.Width(26f), GUILayout.Height(16f)))
            {
                m_SelectedMaterialIndex = index;
                PingObject(entry.SourceMaterial);
            }

            bool hasOmni = entry.OmniMaterial != null;
            GUI.enabled = hasOmni;
            if (GUILayout.Button(new GUIContent("先", "変換先の Omni マテリアルを Project でハイライト"),
                navBtnStyle, GUILayout.Width(26f), GUILayout.Height(16f)))
            {
                m_SelectedMaterialIndex = index;
                PingObject(entry.OmniMaterial);
            }
            GUI.enabled = true;

            compactStyle.normal.textColor = Color.white;
            EditorGUILayout.LabelField(entry.ShaderName, compactStyle,
                GUILayout.Width(m_ColShaderWidth), GUILayout.Height(rowHeight));
            EditorGUILayout.LabelField(entry.SceneUsageCount.ToString(), compactStyle,
                GUILayout.Width(m_ColUsageWidth), GUILayout.Height(rowHeight));
            GUILayout.FlexibleSpace();

            // 操作ボタン: [生成]
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(m_ColActionWidth),
                GUILayout.Height(rowHeight)))
            {
                var btnStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 13,
                    padding = new RectOffset(1, 1, 0, 0),
                };

                // [生成] ボタン
                if (entry.Status == MaterialStatus.NotGenerated || entry.Status == MaterialStatus.MissingOmni)
                {
                    if (GUILayout.Button("生成", btnStyle, GUILayout.Width(38f), GUILayout.Height(16f)))
                    {
                        m_SelectedMaterialIndex = index;
                        Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                        AppendLog(result != null
                            ? $"生成: {entry.SourcePath} → {entry.OmniPath}"
                            : $"生成失敗: {entry.SourcePath}");
                        Refresh();
                    }
                }
                else if (entry.Status == MaterialStatus.Generated || entry.Status == MaterialStatus.UpToDate)
                {
                    if (GUILayout.Button("生成", btnStyle, GUILayout.Width(38f), GUILayout.Height(16f)))
                    {
                        m_SelectedMaterialIndex = index;
                        if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                            EditorUtility.DisplayDialog("上書き生成",
                                $"既存の Omni マテリアルを上書きします。\n{entry.OmniPath}", "実行", "キャンセル"))
                        {
                            OmniMaterialGenerator.Regenerate(entry.SourceMaterial);
                            AppendLog($"生成: {entry.SourcePath}");
                            Refresh();
                        }
                    }
                }
                else if (entry.Status == MaterialStatus.UnsupportedShader)
                {
                    EditorGUILayout.LabelField("非対応", compactStyle, GUILayout.Width(44f));
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        // ── 一括操作 ────────────────────────────────────────────

        private void ConvertAllMaterials()
        {
            int matConverted = 0, matSkipped = 0;

            // 先に全ディレクトリを作成（StartAssetEditing 中は CreateAsset が失敗するため）
            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                var e = m_MaterialEntries[i];
                if (e.SourceMaterial == null) continue;
                string dstPath = RadialMaterialConverter.GetOmniOutputPath(
                    AssetDatabase.GetAssetPath(e.SourceMaterial));
                string dir = System.IO.Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(
                    System.IO.Path.GetFullPath(dir)))
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetFullPath(dir));
            }
            AssetDatabase.Refresh();

            AssetDatabase.StartAssetEditing();
            try
            {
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

                    Material result = RadialMaterialConverter.ConvertMaterial(entry.SourceMaterial);
                    if (result != null)
                        matConverted++;
                    else
                        AppendLog($"変換失敗: {entry.SourcePath}");
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.Refresh();
            AppendLog($"完了: マテリアル {matConverted}件, スキップ {matSkipped}件");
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
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < missing.Count; i++)
                {
                    Material result = OmniMaterialGenerator.Generate(missing[i].SourceMaterial);
                    if (result != null)
                    {
                        count++;
                        AppendLog($"生成: {missing[i].SourcePath}");
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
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
