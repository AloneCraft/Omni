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
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        private bool m_ShowOnlyMissing;
        private int m_ScanScope;       // 0 = シーン使用中, 1 = Assets全体
        private float m_LastRefreshTime;

        // m_DisplayMode / m_RadialApplied は意図的に削除しました。
        // 「適用済みか」を非シリアライズのフィールドで覚えていたため、ドメインリロードで
        // 必ず false に戻り、UI から元へ戻せなくなる詰みが起きていました。
        // 状態は DrawDisplayModeBar が毎回シーンから数え直します。復活させないこと。

        private OmniGridView<MaterialEntry> m_Grid;
        private EditorWindow m_HostWindow;

        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;

        public void OnEnable()
        {
            m_Grid ??= BuildGrid();
            Refresh();
        }

        private OmniGridView<MaterialEntry> BuildGrid()
        {
            var columns = new[]
            {
                OmniGridView<MaterialEntry>.Column("状態", 110f, minWidth: 90f),
                OmniGridView<MaterialEntry>.Column("元マテリアル", 180f, minWidth: 100f),
                OmniGridView<MaterialEntry>.Column("相対パス", 280f, minWidth: 150f, autoResize: true),
                OmniGridView<MaterialEntry>.Column("使用数", 50f, minWidth: 50f, canResize: false),
            };
            var cellDrawers = new OmniGridView<MaterialEntry>.CellDrawer[]
            {
                DrawStatusCell,
                DrawMaterialNameCell,
                DrawRelPathCell,
                DrawUsageCell,
            };

            var grid = new OmniGridView<MaterialEntry>(columns, cellDrawers);
            grid.ItemDoubleClicked += entry =>
                OmniDockedInspector.OpenSideBySide(entry.SourceMaterial, entry.OmniMaterial, m_HostWindow);
            return grid;
        }

        public void OnDisable() { }

        public void Refresh()
        {
            m_Summary = OmniSceneScanner.CollectSummary();
            m_MaterialEntries = m_ScanScope == 0
                ? OmniMaterialScanner.ScanUsedInActiveScene()
                : OmniMaterialScanner.Scan(OmniMaterialScanner.DefaultScanRoots);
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

                int newScope = OmniGUI.RadioGroup(m_ScanScope,
                    ("シーン使用中", 90f), ("Assets全体", 76f));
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

        /// <summary>
        /// マテリアル表示の切替バーです。
        /// <para>
        /// <b>ボタンの有効・無効はシーンの実データから毎回数え直します。</b>
        /// 以前は非シリアライズの bool 1 個で「適用済みか」を覚えていたため、
        /// ドメインリロードのたびに「元のマテリアル」が押せなくなり、
        /// 同時に一覧も 0 件になって「放射マテリアル」も押せない、という
        /// 両方向に動けない状態が起きていました。状態は覚えないのが正解です。
        /// </para>
        /// <para>
        /// トグルではなく<b>ボタン 2 個</b>なのは、部分適用（一部だけ生成マテリアル）が
        /// 正常にあり得るためです。「どちらか一方が正」という前提自体が誤りでした。
        /// </para>
        /// </summary>
        private void DrawDisplayModeBar()
        {
            // Play モード中はシーンを保存できないので、マテリアル差し替えは出しません。
            if (EditorApplication.isPlaying) return;

            RadialSceneState state = RadialSceneMaterialState.Scan();

            if (state.Unreliable)
            {
                EditorGUILayout.HelpBox(
                    "描画中のランタイムインスタンスを検出しました。Scene ビューの再描画が" +
                    "落ち着いてから再スキャンしてください。",
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("マテリアル:", GUILayout.Width(70f));

                using (new EditorGUI.DisabledScope(state.RevertibleSlots == 0 || state.Unreliable))
                {
                    if (GUILayout.Button(
                            new GUIContent($"元に戻す ({state.RevertibleSlots})",
                                "シーン内の生成マテリアルを元のマテリアルへ戻します。"),
                            EditorStyles.toolbarButton, GUILayout.Width(96f)))
                    {
                        RevertToOriginal();
                    }
                }

                using (new EditorGUI.DisabledScope(state.ApplicableSlots == 0 || state.Unreliable))
                {
                    if (GUILayout.Button(
                            new GUIContent($"放射を適用 ({state.ApplicableSlots})",
                                "生成済みの Radial マテリアルへ差し替えます。"),
                            EditorStyles.toolbarButton, GUILayout.Width(106f)))
                    {
                        ApplyRadial();
                    }
                }

                GUILayout.FlexibleSpace();
            }

            if (state.Unresolved != null && state.Unresolved.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    $"元マテリアルを解決できないスロットが {state.Unresolved.Count} 件あります。\n" +
                    "Tools/Omni/Manifest/Backfill Source Ids（マニフェストにエントリはあるが逆引きが空の場合）、\n" +
                    "または Tools/Omni/Manifest/Restore Orphaned Sources（元マテリアルが削除された場合）で\n" +
                    "解決できることがあります。どちらが該当するかは各スロットの理由に出ます。",
                    MessageType.Warning);
            }
        }

        private void RevertToOriginal()
        {
            RadialSceneMaterialState.RevertResult result =
                RadialSceneMaterialState.Revert(dryRun: false);

            AppendLog("元のマテリアルへ復元:\n" + RadialSceneMaterialState.Describe(in result));
            Refresh();
        }

        private void ApplyRadial()
        {
            if (!OmniMaterialReplacer.SaveSceneIfUserWantsTo()) return;

            (int r, int t) = OmniMaterialReplacer.ApplyToScene();
            AppendLog($"放射マテリアル適用: Renderer {r}件, Terrain {t}件");
            Refresh();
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

            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField(
                    m_MaterialEntries.Count == 0
                        ? "マテリアルが見つかりません。「再スキャン」を押してください。"
                        : "フィルターに一致するマテリアルがありません。");
            }

            m_Grid.SetEntries(filtered);
            m_Grid.DrawLayout();
        }

        /// <summary>
        /// 対象オブジェクトを Ping（Project ウィンドウでハイライト）します。選択は変更しません。
        /// </summary>
        private static void PingObject(UnityEngine.Object target)
        {
            if (target == null) return;
            EditorGUIUtility.PingObject(target);
        }

        // ── 列1: 状態（ステータス + 生成ボタン） ──
        private void DrawStatusCell(Rect cellRect, MaterialEntry entry, int rowIndex)
        {
            var labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            var btnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                padding = new RectOffset(2, 2, 0, 0),
            };

            Rect statusRect = new(cellRect.x, cellRect.y, 42f, cellRect.height);
            labelStyle.normal.textColor = GetStatusColor(entry.Status);
            GUI.Label(statusRect, GetStatusLabel(entry.Status), labelStyle);

            Rect buttonRect = new(cellRect.x + 44f, cellRect.y + 1f, 36f, cellRect.height - 2f);

            if (entry.Status == MaterialStatus.NotGenerated || entry.Status == MaterialStatus.MissingOmni)
            {
                if (GUI.Button(buttonRect, "生成", btnStyle))
                {
                    m_Grid.SetSelection(new[] { rowIndex });
                    Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                    RadialMaterialConverter.SaveGuidManifest();
                    AppendLog(result != null
                        ? $"生成: {entry.SourcePath} → {entry.OmniPath}"
                        : $"生成失敗: {entry.SourcePath}");
                    Refresh();
                }
            }
            else if (entry.Status == MaterialStatus.Generated || entry.Status == MaterialStatus.UpToDate)
            {
                if (GUI.Button(buttonRect, "生成", btnStyle))
                {
                    m_Grid.SetSelection(new[] { rowIndex });
                    if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                        EditorUtility.DisplayDialog("上書き生成",
                            $"既存の Omni マテリアルを上書きします。\n{entry.OmniPath}", "実行", "キャンセル"))
                    {
                        OmniMaterialGenerator.Regenerate(entry.SourceMaterial);
                        RadialMaterialConverter.SaveGuidManifest();
                        AppendLog($"生成: {entry.SourcePath}");
                        Refresh();
                    }
                }
            }
            else if (entry.Status == MaterialStatus.UnsupportedShader)
            {
                labelStyle.normal.textColor = Color.white;
                GUI.Label(buttonRect, "非対応", labelStyle);
            }
        }

        // ── 列2: 元マテリアル名（リンク） ──
        private void DrawMaterialNameCell(Rect cellRect, MaterialEntry entry, int rowIndex)
        {
            var linkStyle = new GUIStyle(EditorStyles.linkLabel)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            string matName = entry.SourceMaterial != null
                ? entry.SourceMaterial.name : Path.GetFileName(entry.SourcePath);
            if (GUI.Button(cellRect, matName, linkStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(entry.SourceMaterial);
            }
        }

        // ── 列3: 相対パス（[元] [先] + パス） ──
        private void DrawRelPathCell(Rect cellRect, MaterialEntry entry, int rowIndex)
        {
            var navBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                padding = new RectOffset(1, 1, 0, 0),
            };
            var pathStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            pathStyle.normal.textColor = Color.white;

            Rect sourceButtonRect = new(cellRect.x, cellRect.y + 1f, 24f, cellRect.height - 2f);
            GUI.enabled = entry.SourceMaterial != null;
            if (GUI.Button(sourceButtonRect, new GUIContent("元", "元マテリアルを Project でハイライト"), navBtnStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(entry.SourceMaterial);
            }

            Rect omniButtonRect = new(cellRect.x + 25f, cellRect.y + 1f, 24f, cellRect.height - 2f);
            GUI.enabled = entry.OmniMaterial != null;
            if (GUI.Button(omniButtonRect, new GUIContent("先", "変換先マテリアルを Project でハイライト"), navBtnStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(entry.OmniMaterial);
            }
            GUI.enabled = true;

            Rect pathRect = new(cellRect.x + 50f, cellRect.y, Mathf.Max(0f, cellRect.width - 50f), cellRect.height);
            GUI.Label(pathRect, entry.SourcePath, pathStyle);
        }

        // ── 列4: 使用数 ──
        private void DrawUsageCell(Rect cellRect, MaterialEntry entry, int rowIndex)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0),
            };
            style.normal.textColor = Color.white;
            GUI.Label(cellRect, entry.SceneUsageCount.ToString(), style);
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

                    Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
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

            // StopAssetEditing の *後* に呼ぶこと。SaveIfDirty は末尾で ImportAsset を
            // 呼ぶため、アセット編集ブロックの内側では効きません。
            // これを忘れると、生成で積んだ GUID と逆引き情報がドメインリロードで全部消えます。
            RadialMaterialConverter.SaveGuidManifest();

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

            RadialMaterialConverter.SaveGuidManifest();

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
