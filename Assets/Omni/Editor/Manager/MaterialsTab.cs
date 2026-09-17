using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Materials タブ — マテリアルのスキャン・変換・適用・復元・検証を統合した UI です。
    /// </summary>
    public sealed class MaterialsTab : IOmniManagerTab
    {
        public string DisplayName => OmniL10n.Tr("Materials");

        // ── 状態 ────────────────────────────────────────────────

        private List<MaterialEntry> m_MaterialEntries = new();
        private OmniSceneScanner.SceneSummary m_Summary;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private string m_SearchFilter = "";
        private bool m_ShowOnlyMissing;
        private int m_ScanScope;       // 0 = シーン使用中, 1 = Assets全体
        private RadialSceneState m_RadialSceneState;

        // m_DisplayMode / m_RadialApplied は意図的に削除しました。
        // 「適用済みか」を非シリアライズのフィールドで覚えていたため、ドメインリロードで
        // 必ず false に戻り、UI から元へ戻せなくなる詰みが起きていました。
        // 状態は明示的なRefreshでシーンから再構築し、GUI描画中はそのSnapshotだけを参照します。
        // 非シリアライズboolを正本にはせず、再スキャン可能な派生キャッシュとして保持します。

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
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Status"), 130f, minWidth: 110f),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Source Material"), 180f, minWidth: 100f),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Relative Path"), 280f, minWidth: 150f, autoResize: true),
                OmniGridView<MaterialEntry>.Column(OmniL10n.Tr("Usage"), 50f, minWidth: 50f, canResize: false),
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
            m_RadialSceneState = RadialSceneMaterialState.Scan();
        }

        internal RadialSceneState RadialSceneStateSnapshot => m_RadialSceneState;

        public void OnGUI()
        {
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
                string rescanLabel = OmniL10n.Tr("Rescan");
                if (GUILayout.Button(rescanLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(rescanLabel))))
                    Refresh();

                string generateLabel = OmniL10n.Tr("Generate");
                if (GUILayout.Button(generateLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(generateLabel))))
                    ConvertAllMaterials();

                string generateMissingLabel = OmniL10n.Tr("Generate Missing");
                if (GUILayout.Button(generateMissingLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(generateMissingLabel))))
                    GenerateMissing();

                string validateLabel = OmniL10n.Tr("Validate");
                if (GUILayout.Button(validateLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(validateLabel))))
                    ValidateScene();

                string settingsLabel = OmniL10n.Tr("Settings");
                if (GUILayout.Button(settingsLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(settingsLabel))))
                    SettingsService.OpenProjectSettings("Project/Omni");

                string usedInSceneLabel = OmniL10n.Tr("Used in Scene");
                string allAssetsLabel = OmniL10n.Tr("All Assets");
                int newScope = OmniGUI.RadioGroup(m_ScanScope,
                    (usedInSceneLabel, ToolbarButtonWidth(usedInSceneLabel) + 14f),
                    (allAssetsLabel, ToolbarButtonWidth(allAssetsLabel) + 14f));
                if (newScope != m_ScanScope)
                {
                    m_ScanScope = newScope;
                    Refresh();
                }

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

        // ── 表示切替 ────────────────────────────────────────────

        /// <summary>
        /// マテリアル表示の切替バーです。
        /// <para>
        /// <b>ボタンの有効・無効は明示再スキャン時のシーン実データから決定します。</b>
        /// 以前は非シリアライズの bool 1 個で「適用済みか」を覚えていたため、
        /// ドメインリロードのたびに「元のマテリアル」が押せなくなり、
        /// 同時に一覧も 0 件になって「放射マテリアル」も押せない、という
        /// 両方向に動けない状態が起きていました。状態は覚えないのが正解です。
        /// </para>
        /// <para>
        /// トグルではなく<b>ボタン 2 個</b>なのは、部分適用（一部だけ生成マテリアル）が
        /// 正常にあり得るためです。「どちらか一方が正」という前提自体が誤りでした。
        /// boolを正本として覚えず、シーンから再生成できるSnapshotを表示します。
        /// </para>
        /// </summary>
        private void DrawDisplayModeBar()
        {
            // Play モード中はシーンを保存できないので、マテリアル差し替えは出しません。
            if (EditorApplication.isPlaying) return;

            RadialSceneState state = m_RadialSceneState;

            if (state.Unreliable)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Detected a runtime instance being rendered. Rescan after the Scene view's " +
                        "redraws have settled down."),
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Material:"), GUILayout.Width(70f));

                using (new EditorGUI.DisabledScope(state.RevertibleSlots == 0 || state.Unreliable))
                {
                    string revertLabel = OmniL10n.Tr("Revert to Original ({0})", state.RevertibleSlots);
                    if (GUILayout.Button(
                            new GUIContent(revertLabel,
                                OmniL10n.Tr("Restores the original Shader on Materials switched in place, and restores legacy generated-Material references.")),
                            EditorStyles.toolbarButton, GUILayout.Width(ToolbarButtonWidth(revertLabel))))
                    {
                        RevertToOriginal();
                    }
                }

                using (new EditorGUI.DisabledScope(state.ApplicableSlots == 0 || state.Unreliable))
                {
                    string applyLabel = OmniL10n.Tr("Apply Radial ({0})", state.ApplicableSlots);
                    if (GUILayout.Button(
                            new GUIContent(applyLabel,
                                OmniL10n.Tr("Keeps each Material reference and switches its Shader to the verified Omni Shader.")),
                            EditorStyles.toolbarButton, GUILayout.Width(ToolbarButtonWidth(applyLabel))))
                    {
                        ApplyRadial();
                    }
                }

                GUILayout.FlexibleSpace();
            }

            if (state.Unresolved != null && state.Unresolved.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "{0} slots could not resolve their source material.\n" +
                        "Backfill Source Ids (when the manifest has an entry but the " +
                        "reverse lookup is empty),\n" +
                        "or Restore Orphaned Sources (when the source material was " +
                        "deleted) may\n" +
                        "resolve this. Which applies is shown in each slot's reason.",
                        state.Unresolved.Count),
                    MessageType.Warning);
            }
        }

        private void RevertToOriginal()
        {
            (int renderers, int terrains) = OmniMaterialReplacer.ForceRevert();
            AppendLog(OmniL10n.Tr(
                "Restored original Material Shaders/references: {0} entries, {1} Terrains",
                renderers, terrains));
            Refresh();
            NotifyRadialMaterialStateChanged();
        }

        private void ApplyRadial()
        {
            if (!OmniMaterialReplacer.SaveSceneIfUserWantsTo()) return;

            (int r, int t) = OmniMaterialReplacer.ApplyToScene();
            AppendLog(OmniL10n.Tr(
                "Applied Omni Shaders in place: {0} Renderers, {1} Terrains", r, t));
            Refresh();
            NotifyRadialMaterialStateChanged();
        }

        /// <summary>適用・復元直後の実測値をManagerのキャッシュへ渡します。</summary>
        private void NotifyRadialMaterialStateChanged()
        {
            if (m_HostWindow is OmniManagerWindow manager)
            {
                manager.NotifyRadialMaterialStateChanged(in m_RadialSceneState);
            }
        }

        // ── シーンサマリー ──────────────────────────────────────

        private void DrawSceneSummary()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Scene Summary"), EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Scene"), m_Summary.SceneName, Color.white);
                DrawSummaryItem(OmniL10n.Tr("Renderer"), $"{m_Summary.TotalRenderers}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Omni-Ready"),
                    $"{m_Summary.OmniRenderers}",
                    m_Summary.OmniRenderers == m_Summary.TotalRenderers ? Color.green : Color.yellow);
                DrawSummaryItem(OmniL10n.Tr("Decal Projectors"),
                    $"{m_Summary.OmniDecalProjectors}/{m_Summary.TotalDecalProjectors}",
                    m_Summary.OmniDecalProjectors == m_Summary.TotalDecalProjectors
                        ? Color.green
                        : Color.yellow);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawSummaryItem(OmniL10n.Tr("Materials"), $"{m_Summary.TotalMaterials}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Has Omni Version"), $"{m_Summary.OmniMaterials}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Cameras"), $"{m_Summary.TotalCameras}", Color.white);
                DrawSummaryItem(OmniL10n.Tr("Omni Camera"),
                    $"{m_Summary.OmniCameras}",
                    m_Summary.OmniCameras > 0 ? Color.green : Color.yellow);
            }
        }

        private static void DrawSummaryItem(string label, string value, Color color)
        {
            // ラベル幅は実測する。固定80pxは日本語基準の値で、英語ラベル
            // （"Has Omni Version"等）では文字が切れる。
            float labelWidth = EditorStyles.label.CalcSize(new GUIContent(label)).x + 4f;
            using (new EditorGUILayout.HorizontalScope(GUILayout.Width(labelWidth + 80f)))
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(labelWidth));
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
                OmniL10n.Tr("Material List ({0}/{1})", filtered.Count, m_MaterialEntries.Count),
                EditorStyles.boldLabel);

            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField(
                    m_MaterialEntries.Count == 0
                        ? OmniL10n.Tr("No materials found. Press \"Rescan\".")
                        : OmniL10n.Tr("No materials match the filter."));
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

            Rect statusRect = new(cellRect.x, cellRect.y, 62f, cellRect.height);
            labelStyle.normal.textColor = GetStatusColor(entry.Status);
            GUI.Label(statusRect, GetStatusLabel(entry.Status), labelStyle);

            Rect buttonRect = new(cellRect.x + 64f, cellRect.y + 1f, 44f, cellRect.height - 2f);

            if (entry.Status == MaterialStatus.NotGenerated || entry.Status == MaterialStatus.MissingOmni)
            {
                if (GUI.Button(buttonRect, OmniL10n.Tr("Generate"), btnStyle))
                {
                    m_Grid.SetSelection(new[] { rowIndex });
                    Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                    RadialMaterialConverter.SaveGuidManifest();
                    AppendLog(result != null
                        ? OmniL10n.Tr("Generated: {0} → {1}", entry.SourcePath, entry.OmniPath)
                        : OmniL10n.Tr("Generation failed: {0}", entry.SourcePath));
                    Refresh();
                }
            }
            else if (entry.Status == MaterialStatus.Generated || entry.Status == MaterialStatus.UpToDate ||
                entry.Status == MaterialStatus.NotWarped)
            {
                if (GUI.Button(buttonRect, OmniL10n.Tr("Generate"), btnStyle))
                {
                    m_Grid.SetSelection(new[] { rowIndex });
                    if (!OmniManagerUserSettings.ShowConfirmDialogs ||
                        EditorUtility.DisplayDialog(OmniL10n.Tr("Overwrite Generate"),
                            OmniL10n.Tr("This will overwrite the existing Omni material.\n{0}", entry.OmniPath),
                            OmniL10n.Tr("Run"), OmniL10n.Tr("Cancel")))
                    {
                        OmniMaterialGenerator.Regenerate(entry.SourceMaterial);
                        RadialMaterialConverter.SaveGuidManifest();
                        AppendLog(OmniL10n.Tr("Generated: {0}", entry.SourcePath));
                        Refresh();
                    }
                }
            }
            else if (entry.Status == MaterialStatus.UnsupportedShader)
            {
                labelStyle.normal.textColor = Color.white;
                GUI.Label(buttonRect, OmniL10n.Tr("N/A"), labelStyle);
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
            if (GUI.Button(sourceButtonRect,
                    OmniL10n.TrContent("S", "Highlights the source material in the Project window."), navBtnStyle))
            {
                m_Grid.SetSelection(new[] { rowIndex });
                PingObject(entry.SourceMaterial);
            }

            Rect omniButtonRect = new(cellRect.x + 25f, cellRect.y + 1f, 24f, cellRect.height - 2f);
            GUI.enabled = entry.OmniMaterial != null;
            if (GUI.Button(omniButtonRect,
                    OmniL10n.TrContent("D", "Highlights the converted material in the Project window."), navBtnStyle))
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

            var conversionTargets = new List<Material>();
            for (int i = 0; i < m_MaterialEntries.Count; i++)
            {
                MaterialEntry entry = m_MaterialEntries[i];
                if (entry.SourceMaterial == null || entry.Status == MaterialStatus.Skipped) continue;
                conversionTargets.Add(entry.SourceMaterial);
            }
            if (!OmniMaterialGenerator.TryValidateAll(conversionTargets, out string validationReport))
            {
                AppendLog(validationReport);
                Debug.LogError(validationReport);
                return;
            }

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
                    if (entry.Status == MaterialStatus.Skipped)
                    {
                        matSkipped++;
                        continue;
                    }

                    Material result = OmniMaterialGenerator.Generate(entry.SourceMaterial);
                    if (result != null)
                        matConverted++;
                    else
                        AppendLog(OmniL10n.Tr("Conversion failed: {0}", entry.SourcePath));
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
            AppendLog(OmniL10n.Tr("Done: {0} materials, {1} skipped", matConverted, matSkipped));
            Refresh();
        }

        private void GenerateMissing()
        {
            var missing = m_MaterialEntries.FindAll(
                e => e.Status == MaterialStatus.NotGenerated || e.Status == MaterialStatus.MissingOmni);

            if (missing.Count == 0)
            {
                AppendLog(OmniL10n.Tr("No materials need generating."));
                return;
            }

            var missingMaterials = new List<Material>(missing.Count);
            for (int i = 0; i < missing.Count; i++)
                if (missing[i].SourceMaterial != null) missingMaterials.Add(missing[i].SourceMaterial);
            if (!OmniMaterialGenerator.TryValidateAll(missingMaterials, out string validationReport))
            {
                AppendLog(validationReport);
                Debug.LogError(validationReport);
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
                        AppendLog(OmniL10n.Tr("Generated: {0}", missing[i].SourcePath));
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            RadialMaterialConverter.SaveGuidManifest();

            AssetDatabase.Refresh();
            AppendLog(OmniL10n.Tr("Finished generating missing materials: {0}/{1}", count, missing.Count));
            Refresh();
        }

        private void ValidateScene()
        {
            string report = OmniMaterialReplacer.Validate();
            AppendLog(OmniL10n.Tr("Validation result:") + "\n" + report);
            Debug.Log(report);
            EditorUtility.DisplayDialog(OmniL10n.Tr("Omni Validation"), report, "OK");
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
                case MaterialStatus.NotWarped:
                    return new Color(0.95f, 0.4f, 0.3f);
                default:
                    return Color.white;
            }
        }

        /// <summary>
        /// 状態セル(62px)に収まる短い表示名です。日本語の2〜4文字と幅を揃えるため、
        /// 英語では意図的に短縮語を使います（詳細はGetStatusColorの色分けと列全体で読めます）。
        /// </summary>
        private static string GetStatusLabel(MaterialStatus status)
        {
            switch (status)
            {
                case MaterialStatus.Generated: return OmniL10n.Tr("Done");
                case MaterialStatus.UpToDate: return OmniL10n.Tr("Latest");
                case MaterialStatus.NotGenerated: return OmniL10n.Tr("None");
                case MaterialStatus.SourceChanged: return OmniL10n.Tr("Changed");
                case MaterialStatus.UserModified: return OmniL10n.Tr("Edited");
                case MaterialStatus.MissingSource: return OmniL10n.Tr("No Src");
                case MaterialStatus.MissingOmni: return OmniL10n.Tr("No Omni");
                case MaterialStatus.UnsupportedShader: return OmniL10n.Tr("N/A");
                case MaterialStatus.Conflict: return OmniL10n.Tr("Conflict");
                case MaterialStatus.Skipped: return OmniL10n.Tr("Skip");
                case MaterialStatus.NotWarped: return OmniL10n.Tr("Unwarped");
                default: return "?";
            }
        }

        private void DrawLog()
        {
            if (string.IsNullOrEmpty(m_Log)) return;

            EditorGUILayout.LabelField(OmniL10n.Tr("Log"), EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(100f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();

                string clearLabel = OmniL10n.Tr("Clear");
                if (GUILayout.Button(clearLabel,
                        GUILayout.Width(ToolbarButtonWidth(clearLabel)), GUILayout.Height(100f)))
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
