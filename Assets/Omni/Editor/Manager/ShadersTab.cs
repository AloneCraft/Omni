using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    public sealed class ShadersTab : IOmniManagerTab
    {
        public string DisplayName => "シェーダー";

        private List<ShaderEntry> m_Entries = new();
        private Vector2 m_ScrollPos;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        private bool m_ShowOnlyMissing;
        private int m_ScanScope; // 0=シーン使用中, 1=Assets全体
        private int m_SelectedIndex = -1;
        private float m_LastRefreshTime;
        private EditorWindow m_HostWindow;

        // 列幅（ドラッグで調整可能）
        private float m_ColStatusWidth = 110f;
        private float m_ColNameWidth = 220f;
        private float m_ColRelPathWidth = 300f;
        private float m_ColUsageWidth = 50f;

        public void OnEnable() { Refresh(); }
        public void OnDisable() { }
        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;

        public void Refresh()
        {
            m_Entries = m_ScanScope == 0
                ? OmniShaderScanner.ScanUsedInScene()
                : OmniShaderScanner.Scan(OmniShaderScanner.DefaultScanRoots);
            m_LastRefreshTime = Time.realtimeSinceStartup;
        }

        public void OnGUI()
        {
            DrawToolbar();
            EditorGUILayout.Space();
            EditorGUILayout.Space(); // マテリアルタブとグリッド開始位置を揃える
            DrawShaderSummary();
            EditorGUILayout.Space();
            DrawShaderList();
            EditorGUILayout.Space();
            DrawLog();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("再スキャン", EditorStyles.toolbarButton, GUILayout.Width(56f)))
                    Refresh();

                if (GUILayout.Button("生成", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                    ConvertAll();

                if (GUILayout.Button("不足を生成", EditorStyles.toolbarButton, GUILayout.Width(64f)))
                    GenerateMissing();

                if (GUILayout.Button(
                        new GUIContent("SRP全生成",
                            "URP等のSRPパッケージが持つシェーダーを、内部用(Hidden/)を除いて" +
                            "まとめてRadial対応版へ変換します。あらかじめ全部揃えておくと、" +
                            "シーンにマテリアルを足したときの生成漏れ（マゼンタ化）が起きません。"),
                        EditorStyles.toolbarButton, GUILayout.Width(70f)))
                {
                    GenerateAllSrpShaders();
                }

                int newScope = OmniGUI.RadioGroup(m_ScanScope,
                    ("シーン使用中", 90f), ("Assets全体", 76f));
                if (newScope != m_ScanScope) { m_ScanScope = newScope; Refresh(); }

                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing, "未変換のみ");

                GUILayout.FlexibleSpace();

                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(100f));
            }
        }

        // ── シェーダーサマリー ──────────────────────────────────

        private void DrawShaderSummary()
        {
            EditorGUILayout.LabelField("シーン概要", EditorStyles.boldLabel);

            int total = m_Entries.Count;
            int handWritten = 0, shaderGraph = 0;
            int generated = 0, notGenerated = 0, stale = 0;
            for (int i = 0; i < m_Entries.Count; i++)
            {
                var e = m_Entries[i];
                if (e.Kind == ShaderKind.HandWritten) handWritten++;
                else shaderGraph++;
                if (e.Status == ShaderStatus.Generated) generated++;
                else if (e.Status == ShaderStatus.NotGenerated) notGenerated++;
                else if (e.Status == ShaderStatus.Stale) stale++;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem("総数", $"{total}", Color.white);
                DrawSummaryItem("手書き", $"{handWritten}", Color.white);
                DrawSummaryItem("ShaderGraph", $"{shaderGraph}", Color.white);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem("生成済",
                    $"{generated}",
                    generated == total && total > 0 ? Color.green : Color.yellow);
                DrawSummaryItem("未生成", $"{notGenerated}", Color.white);
                DrawSummaryItem("要再生成", $"{stale}",
                    stale > 0 ? new Color(0.95f, 0.45f, 0.2f) : Color.white);
                DrawSummaryItem("スキップ",
                    $"{total - generated - notGenerated - stale}", Color.white);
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

        private static void PingObject(UnityEngine.Object target)
        {
            if (target == null) return;
            EditorGUIUtility.PingObject(target);
        }

        private void DrawShaderList()
        {
            var filtered = GetFiltered();
            EditorGUILayout.LabelField(
                $"シェーダー一覧 ({filtered.Count}/{m_Entries.Count})", EditorStyles.boldLabel);

            // ヘッダー（ドラッグで列幅調整）
            using (new EditorGUILayout.HorizontalScope(GUI.skin.box))
            {
                DrawResizableHeader("状態", ref m_ColStatusWidth);
                DrawResizableHeader("元シェーダー", ref m_ColNameWidth);
                DrawResizableHeader("相対パス", ref m_ColRelPathWidth);
                DrawResizableHeader("使用数", ref m_ColUsageWidth);
            }

            m_ScrollPos = EditorGUILayout.BeginScrollView(m_ScrollPos, GUILayout.ExpandHeight(true));

            for (int i = 0; i < filtered.Count; i++)
            {
                DrawRow(filtered[i], i);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawResizableHeader(string label, ref float width)
        {
            Rect headerRect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.Height(18f));
            GUI.Label(headerRect, label, EditorStyles.boldLabel);

            // 右端にドラッグハンドル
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

        private void DrawRow(ShaderEntry entry, int index)
        {
            bool selected = index == m_SelectedIndex;
            Color bg = selected ? new Color(0.25f, 0.45f, 0.70f)
                : (index % 2 == 1 ? new Color(0.21f, 0.21f, 0.21f) : new Color(0.18f, 0.18f, 0.18f));

            float rh = 16f;
            var r = EditorGUILayout.BeginHorizontal(GUI.skin.box, GUILayout.Height(rh));
            EditorGUI.DrawRect(r, bg);

            if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                m_SelectedIndex = index;
                m_HostWindow?.Repaint();

                if (Event.current.clickCount >= 2)
                {
                    // .shader → Property Editor,  .shadergraph/.hlsl → AssetDatabase.OpenAsset
                    bool srcIsSg = entry.SourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
                    bool omniIsSg = entry.OmniPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
                    bool srcText = entry.SourcePath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || srcIsSg;
                    bool omniText = entry.OmniPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || omniIsSg;

                    var srcObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(entry.SourcePath);
                    var omniObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(entry.OmniPath);
                    if (omniObj == null && !string.IsNullOrEmpty(entry.OmniPath))
                    {
                        // 未生成またはインポートエラー → ソースのみ開く
                        Debug.LogWarning($"[ShadersTab] Omni シェーダー未生成: {entry.OmniPath}");
                    }
                    OmniDockedInspector.OpenSideBySide(srcObj, omniObj, m_HostWindow, srcText, omniText);
                }
            }

            var cs = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            var bs = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12, padding = new RectOffset(2, 2, 0, 0),
            };

            // ── 列1: 状態（ステータス + 生成ボタン） ──
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(m_ColStatusWidth), GUILayout.Height(rh)))
            {
                cs.normal.textColor = StatusColor(entry.Status);
                EditorGUILayout.LabelField(StatusLabel(entry.Status), cs,
                    GUILayout.Width(42f), GUILayout.Height(rh));

                // 未生成・生成済・要再生成のいずれでも「生成」は同じ強制上書き動作です
                // （Skipped だけは対象外）。要再生成の行にもボタンが必要なので条件で束ねます。
                if (entry.Status != ShaderStatus.Skipped)
                {
                    if (GUILayout.Button("生成", bs, GUILayout.Width(36f), GUILayout.Height(16f)))
                    {
                        m_SelectedIndex = index;
                        string result = OmniShaderGenerator.Generate(entry.SourcePath);
                        AppendLog(result != null
                            ? $"生成: {entry.SourcePath} → {result}"
                            : $"生成失敗: {entry.SourcePath}");
                        Refresh();
                    }
                }
            }

            // ── 列2: 元シェーダー名（リンク） ──
            var ls = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string shaderName = Path.GetFileName(entry.SourcePath);
            if (GUILayout.Button(shaderName, ls,
                GUILayout.Width(m_ColNameWidth), GUILayout.Height(rh)))
            {
                m_SelectedIndex = index;
                var obj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
                if (obj != null) PingObject(obj);
            }

            // ── 列3: 相対パス（[元] [先] + パス） ──
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(m_ColRelPathWidth), GUILayout.Height(rh)))
            {
                var navBtnStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12, padding = new RectOffset(1, 1, 0, 0),
                };

                var srcObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
                GUI.enabled = srcObj != null;
                if (GUILayout.Button(new GUIContent("元", "元シェーダーを Project でハイライト"),
                    navBtnStyle, GUILayout.Width(24f), GUILayout.Height(15f)))
                {
                    m_SelectedIndex = index;
                    PingObject(srcObj);
                }

                var omniObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.OmniPath);
                GUI.enabled = omniObj != null;
                if (GUILayout.Button(new GUIContent("先", "変換先シェーダーを Project でハイライト"),
                    navBtnStyle, GUILayout.Width(24f), GUILayout.Height(15f)))
                {
                    m_SelectedIndex = index;
                    PingObject(omniObj);
                }
                GUI.enabled = true;

                cs.normal.textColor = Color.white;
                EditorGUILayout.LabelField(entry.SourcePath, cs, GUILayout.Height(rh));
            }

            // ── 列4: 使用数 ──
            cs.normal.textColor = Color.white;
            EditorGUILayout.LabelField(entry.SceneUsageCount.ToString(), cs,
                GUILayout.Width(m_ColUsageWidth), GUILayout.Height(rh));

            EditorGUILayout.EndHorizontal();
        }

        private void ConvertAll()
        {
            int count = 0;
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
            AppendLog($"完了: {count}/{m_Entries.Count} 件");
            Refresh();
        }

        private void GenerateAllSrpShaders()
        {
            (int generated, int skipped, List<string> failed) =
                OmniSrpShaderBatchGenerator.GenerateAll();

            AppendLog($"SRP全生成: 生成 {generated}件, Hidden等スキップ {skipped}件, 失敗 {failed.Count}件");
            for (int i = 0; i < failed.Count; i++)
                AppendLog("  失敗: " + failed[i]);

            List<OmniShaderErrorChecker.ShaderError> errors = OmniShaderErrorChecker.CollectErrors();
            if (errors.Count == 0)
            {
                AppendLog("生成シェーダーのコンパイルエラー: 0件");
            }
            else
            {
                AppendLog($"⚠ 生成シェーダーのコンパイルエラー {errors.Count}件（詳細はConsole）");
                OmniShaderErrorChecker.RunAndLog();
            }

            Refresh();
        }

        private void GenerateMissing()
        {
            int count = 0;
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
            AppendLog(count > 0 ? $"不足分生成完了: {count}件" : "生成が必要なシェーダーはありません。");
            Refresh();
        }

        private List<ShaderEntry> GetFiltered()
        {
            var result = new List<ShaderEntry>();
            for (int i = 0; i < m_Entries.Count; i++)
            {
                var e = m_Entries[i];
                if (m_ShowOnlyMissing && !NeedsGeneration(e.Status)) continue;
                if (!string.IsNullOrEmpty(m_SearchFilter) &&
                    !e.SourcePath.ToLowerInvariant().Contains(m_SearchFilter.ToLowerInvariant()))
                    continue;
                result.Add(e);
            }
            return result;
        }

        private static string StatusLabel(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => "生成済",
            ShaderStatus.NotGenerated => "未生成",
            ShaderStatus.Stale => "要再生成",
            _ => "スキップ",
        };

        private static Color StatusColor(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => new Color(0.3f, 0.85f, 0.3f),
            ShaderStatus.NotGenerated => new Color(0.9f, 0.7f, 0.2f),
            // 生成物が古いまま使われ続けるのは「未生成」より気付きにくく害が大きいので、
            // 未生成の警告色より強い赤寄りにします。
            ShaderStatus.Stale => new Color(0.95f, 0.45f, 0.2f),
            _ => new Color(0.5f, 0.5f, 0.5f),
        };

        /// <summary>
        /// 「生成が必要」か（未生成、または生成物が現在のパッチャ出力と食い違っている）。
        /// </summary>
        private static bool NeedsGeneration(ShaderStatus s) =>
            s == ShaderStatus.NotGenerated || s == ShaderStatus.Stale;

        private static string KindLabel(ShaderKind k) => k switch
        {
            ShaderKind.HandWritten => "手書き",
            ShaderKind.ShaderGraph => "ShaderGraph",
        };

        private void DrawLog()
        {
            if (string.IsNullOrEmpty(m_Log)) return;
            EditorGUILayout.LabelField("ログ", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(80f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
                if (GUILayout.Button("クリア", GUILayout.Width(50f), GUILayout.Height(80f)))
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
