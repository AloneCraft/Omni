using System;
using System.Collections.Generic;
using System.IO;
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
        private bool m_ShowOnlyMissing;
        private int m_ScanScope; // 0=シーン使用中, 1=Assets全体
        private float m_LastRefreshTime;
        private EditorWindow m_HostWindow;

        private OmniGridView<ShaderEntry> m_Grid;

        public void OnEnable()
        {
            m_Grid ??= BuildGrid();
            Refresh();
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

            var grid = new OmniGridView<ShaderEntry>(columns, cellDrawers);
            grid.ItemDoubleClicked += OnItemDoubleClicked;
            return grid;
        }

        private void OnItemDoubleClicked(ShaderEntry entry)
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
                Debug.LogWarning(OmniL10n.Tr("[ShadersTab] Omni shader not generated: {0}", entry.OmniPath));
            }
            OmniDockedInspector.OpenSideBySide(srcObj, omniObj, m_HostWindow, srcText, omniText);
        }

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
                string rescanLabel = OmniL10n.Tr("Rescan");
                if (GUILayout.Button(rescanLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(rescanLabel))))
                    Refresh();

                string generateLabel = OmniL10n.Tr("Generate");
                if (GUILayout.Button(generateLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(generateLabel))))
                    ConvertAll();

                string generateMissingLabel = OmniL10n.Tr("Generate Missing");
                if (GUILayout.Button(generateMissingLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(generateMissingLabel))))
                    GenerateMissing();

                string generateAllSrpLabel = OmniL10n.Tr("Generate All SRP");
                if (GUILayout.Button(
                        new GUIContent(generateAllSrpLabel,
                            OmniL10n.Tr(
                                "Converts every shader bundled with SRP packages such as URP (excluding " +
                                "internal Hidden/ shaders) to Radial-compatible versions in one batch. " +
                                "Having them all ready in advance avoids missed generation (magenta " +
                                "shaders) when materials are later added to the scene.")),
                        EditorStyles.toolbarButton, GUILayout.Width(ToolbarButtonWidth(generateAllSrpLabel))))
                {
                    GenerateAllSrpShaders();
                }

                string usedInSceneLabel = OmniL10n.Tr("Used in Scene");
                string allAssetsLabel = OmniL10n.Tr("All Assets");
                int newScope = OmniGUI.RadioGroup(m_ScanScope,
                    (usedInSceneLabel, ToolbarButtonWidth(usedInSceneLabel) + 14f),
                    (allAssetsLabel, ToolbarButtonWidth(allAssetsLabel) + 14f));
                if (newScope != m_ScanScope) { m_ScanScope = newScope; Refresh(); }

                m_ShowOnlyMissing = GUILayout.Toggle(m_ShowOnlyMissing, OmniL10n.Tr("Not Converted Only"));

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
                DrawSummaryItem(OmniL10n.Tr("Total"), $"{total}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Hand-Written"), $"{handWritten}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("ShaderGraph"), $"{shaderGraph}", Color.white);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Generated"),
                    $"{generated}",
                    generated == total && total > 0 ? Color.green : Color.yellow);
                DrawSummaryItem(OmniL10n.Tr("Not Generated"), $"{notGenerated}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Needs Regeneration"), $"{stale}",
                    stale > 0 ? new Color(0.95f, 0.45f, 0.2f) : Color.white);
                DrawSummaryItem(OmniL10n.Tr("Skipped"),
                    $"{total - generated - notGenerated - stale}", Color.white);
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
            m_Grid.DrawLayout();
        }

        // ── 列1: 状態（ステータス + 生成ボタン） ──
        private void DrawStatusCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            var btnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12, padding = new RectOffset(2, 2, 0, 0),
            };

            Rect statusRect = new(cellRect.x, cellRect.y, 62f, cellRect.height);
            labelStyle.normal.textColor = StatusColor(entry.Status);
            GUI.Label(statusRect, StatusLabel(entry.Status), labelStyle);

            // 未生成・生成済・要再生成のいずれでも「生成」は同じ強制上書き動作です
            // （Skipped だけは対象外）。要再生成の行にもボタンが必要なので条件で束ねます。
            if (entry.Status != ShaderStatus.Skipped)
            {
                Rect buttonRect = new(cellRect.x + 64f, cellRect.y + 1f, 44f, cellRect.height - 2f);
                if (GUI.Button(buttonRect, OmniL10n.Tr("Generate"), btnStyle))
                {
                    m_Grid.SetSelection(new[] { rowIndex });
                    string result = OmniShaderGenerator.Generate(entry.SourcePath);
                    AppendLog(result != null
                        ? OmniL10n.Tr("Generated: {0} → {1}", entry.SourcePath, result)
                        : OmniL10n.Tr("Generation failed: {0}", entry.SourcePath));
                    Refresh();
                }
            }
        }

        // ── 列2: 元シェーダー名（リンク） ──
        private void DrawShaderNameCell(Rect cellRect, ShaderEntry entry, int rowIndex)
        {
            var linkStyle = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string shaderName = Path.GetFileName(entry.SourcePath);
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
                fontSize = 12, padding = new RectOffset(1, 1, 0, 0),
            };
            var pathStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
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
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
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
                if (m_Entries[i].Status != ShaderStatus.Skipped) targets.Add(m_Entries[i].SourcePath);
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

        private void GenerateAllSrpShaders()
        {
            (int generated, int skipped, List<string> failed) =
                OmniSrpShaderBatchGenerator.GenerateAll();

            AppendLog(OmniL10n.Tr(
                "Generate All SRP: generated {0}, skipped {1} (Hidden etc.), failed {2}",
                generated, skipped, failed.Count));
            for (int i = 0; i < failed.Count; i++)
                AppendLog(OmniL10n.Tr("  Failed: {0}", failed[i]));

            List<OmniShaderErrorChecker.ShaderError> errors = OmniShaderErrorChecker.CollectErrors();
            if (errors.Count == 0)
            {
                AppendLog(OmniL10n.Tr("Compile errors in generated shaders: 0"));
            }
            else
            {
                AppendLog(OmniL10n.Tr(
                    "⚠ {0} compile errors in generated shaders (see Console for details)", errors.Count));
                OmniShaderErrorChecker.RunAndLog();
            }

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

        // 状態セル(62px)に収まる短い表示名です。日本語の2〜4文字と幅を揃えるため、
        // 英語では意図的に短縮語を使います。
        private static string StatusLabel(ShaderStatus s) => s switch
        {
            ShaderStatus.Generated => OmniL10n.Tr("Done"),
            ShaderStatus.NotGenerated => OmniL10n.Tr("None"),
            ShaderStatus.Stale => OmniL10n.Tr("Stale"),
            _ => OmniL10n.Tr("Skip"),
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
