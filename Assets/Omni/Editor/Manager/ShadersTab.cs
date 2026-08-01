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
        private int m_ScanScope; // 0=シーン内のみ, 1=すべて
        private int m_SelectedIndex = -1;
        private float m_LastRefreshTime;

        // 列幅（ドラッグで調整可能）
        private float m_ColStatusWidth = 70f;
        private float m_ColShaderWidth = 280f;
        private float m_ColKindWidth = 80f;
        private float m_ColOutputWidth = 280f;
        private float m_ColActionWidth = 110f;

        public void OnEnable() { Refresh(); }
        public void OnDisable() { }

        public void Refresh()
        {
            m_Entries = m_ScanScope == 0
                ? OmniShaderScanner.ScanUsedInScene()
                : OmniShaderScanner.Scan("Assets");
            m_LastRefreshTime = Time.realtimeSinceStartup;
        }

        public void OnGUI()
        {
            DrawToolbar();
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

                int newScope = GUILayout.Toolbar(m_ScanScope,
                    new[] { "シーン内のみ", "すべて" });
                if (newScope != m_ScanScope) { m_ScanScope = newScope; Refresh(); }

                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing, "未変換のみ");

                GUILayout.FlexibleSpace();

                m_SearchFilter = EditorGUILayout.TextField(m_SearchFilter, EditorStyles.toolbarSearchField,
                    GUILayout.Width(100f));
            }
        }

        private static void PingObject(Object target)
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
                DrawResizableHeader("元シェーダー", ref m_ColShaderWidth);
                DrawResizableHeader("種別", ref m_ColKindWidth);
                DrawResizableHeader("出力先", ref m_ColOutputWidth);
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField("操作", EditorStyles.boldLabel, GUILayout.Width(m_ColActionWidth));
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
                // Use()なし: ボタンがイベントを受け取れるようにする
            }

            var cs = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            cs.normal.textColor = StatusColor(entry.Status);
            EditorGUILayout.LabelField(StatusLabel(entry.Status), cs,
                GUILayout.Width(m_ColStatusWidth), GUILayout.Height(rh));

            // 元シェーダー名: リンク
            var ls = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string shaderName = Path.GetFileName(entry.SourcePath);
            if (GUILayout.Button(shaderName, ls,
                GUILayout.Width(m_ColShaderWidth), GUILayout.Height(rh)))
            {
                m_SelectedIndex = index;
                var obj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
                if (obj != null) { PingObject(obj); }
            }

            // [元] [先] ボタン
            var navBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                padding = new RectOffset(1, 1, 0, 0),
            };
            var srcObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.SourcePath);
            GUI.enabled = srcObj != null;
            if (GUILayout.Button(new GUIContent("元", "元シェーダーを Project でハイライト"),
                navBtnStyle, GUILayout.Width(26f), GUILayout.Height(16f)))
            {
                m_SelectedIndex = index;
                PingObject(srcObj);
            }

            var omniObj = AssetDatabase.LoadAssetAtPath<Shader>(entry.OmniPath);
            GUI.enabled = omniObj != null;
            if (GUILayout.Button(new GUIContent("先", "変換先の Omni シェーダーを Project でハイライト"),
                navBtnStyle, GUILayout.Width(26f), GUILayout.Height(16f)))
            {
                m_SelectedIndex = index;
                PingObject(omniObj);
            }
            GUI.enabled = true;

            cs.normal.textColor = Color.white;
            EditorGUILayout.LabelField(KindLabel(entry.Kind), cs,
                GUILayout.Width(m_ColKindWidth), GUILayout.Height(rh));
            EditorGUILayout.LabelField(entry.OmniPath, cs,
                GUILayout.Width(m_ColOutputWidth), GUILayout.Height(rh));
            GUILayout.FlexibleSpace();

            var bs = new GUIStyle(GUI.skin.button) { fontSize = 13, padding = new RectOffset(2, 2, 0, 0) };
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(m_ColActionWidth), GUILayout.Height(rh)))
            {
                if (entry.Status == ShaderStatus.NotGenerated)
                {
                    if (GUILayout.Button("生成", bs, GUILayout.Width(38f), GUILayout.Height(16f)))
                    {
                        m_SelectedIndex = index;
                        string result = OmniShaderGenerator.Generate(entry.SourcePath);
                        AppendLog(result != null
                            ? $"生成: {entry.SourcePath} → {result}"
                            : $"生成失敗: {entry.SourcePath}");
                        Refresh();
                    }
                }
                else if (entry.Status == ShaderStatus.Generated)
                {
                    if (GUILayout.Button("生成", bs, GUILayout.Width(38f), GUILayout.Height(16f)))
                    {
                        m_SelectedIndex = index;
                        string result = OmniShaderGenerator.Generate(entry.SourcePath);
                        AppendLog(result != null
                            ? $"生成: {entry.SourcePath} → {result}"
                            : $"生成失敗: {entry.SourcePath}");
                        Refresh();
                    }
                }
                else
                {
                    EditorGUILayout.LabelField("", GUILayout.Width(44f));
                }
            }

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

        private void GenerateMissing()
        {
            int count = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < m_Entries.Count; i++)
                {
                    if (m_Entries[i].Status != ShaderStatus.NotGenerated) continue;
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
                if (m_ShowOnlyMissing && e.Status != ShaderStatus.NotGenerated) continue;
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
            _ => "スキップ",
        };

        private static Color StatusColor(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => new Color(0.3f, 0.85f, 0.3f),
            ShaderStatus.NotGenerated => new Color(0.9f, 0.7f, 0.2f),
            _ => new Color(0.5f, 0.5f, 0.5f),
        };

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
