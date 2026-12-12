using System.Collections.Generic;
using System.Linq;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using Mode = Omni.Editor.Manager.RadialRenderingSwitch.RenderingMode;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 切替欄の「すでに変わったもの」と「描画方式を変える」の判定、および記録の一覧画面です。
    /// 一覧は読むだけで、資産も台帳も書き換えません。戻す操作は、既存の確認画面へ渡します。
    /// </summary>
    public sealed partial class OmniManagerWindow
    {
        private OmniSwitchRecordAudit.Summary m_RecordSummary;
        private List<OmniSwitchRecordAudit.Record> m_SwitchRecords;
        private Vector2 m_RecordsScroll;
        private string m_RecordsMessage;

        /// <summary>押せない理由です。null なら押せます。</summary>
        internal readonly struct SwitchAvailability
        {
            internal SwitchAvailability(string logarithmicReason, string standardReason)
            {
                LogarithmicReason = logarithmicReason;
                StandardReason = standardReason;
            }

            internal string LogarithmicReason { get; }
            internal string StandardReason { get; }

            /// <summary>切替欄の 1 行に出す文です。両方押せるときは空です。</summary>
            internal string Describe()
            {
                if (LogarithmicReason != null && LogarithmicReason == StandardReason) return LogarithmicReason;
                var parts = new List<string>(2);
                if (LogarithmicReason != null) parts.Add(OmniL10n.Tr("Switch: {0}", LogarithmicReason));
                if (StandardReason != null) parts.Add(OmniL10n.Tr("Restore: {0}", StandardReason));
                return string.Join("  /  ", parts);
            }
        }

        /// <summary>
        /// 二つのボタンを押せるかを決めます。Unity の処理中を先に見て、次に変換器、最後に今の状態を見ます。
        /// </summary>
        internal static SwitchAvailability DecideSwitchAvailability(
            bool busy, OmniUrpProfiles.SwitchCandidate profile, bool alreadyLogarithmic, bool alreadyStandard,
            bool openScenesOnly, int stillLogarithmicRecords)
        {
            if (busy)
            {
                string wait = OmniL10n.Tr("Waiting for Unity or Omni to finish the current work.");
                return new SwitchAvailability(wait, wait);
            }

            string logarithmic = profile == null ? OmniL10n.Tr("Checking Omni compatibility…")
                // 原因を分類できたときは短い原因を、判定そのものに失敗したときは失敗の文をそのまま出します。
                : profile.Problem != null ? (profile.Diagnosis != null ? OmniManagerProfileCause.Short(profile) : null) ?? profile.Problem
                : alreadyLogarithmic ? OmniL10n.Tr("Already logarithmic rendering.")
                : null;
            string standard = null;
            if (alreadyStandard)
            {
                standard = openScenesOnly && stillLogarithmicRecords > 0
                    ? OmniL10n.Tr("The open Scenes are already standard. To restore the other records, set the target to Project-wide.")
                    : OmniL10n.Tr("Already standard rendering.");
            }
            return new SwitchAvailability(logarithmic, standard);
        }

        private SwitchAvailability ReadSwitchAvailability(
            in RadialRenderingSwitch.State cameras, MaterialScanScope scope, MaterialsTab materials)
        {
            if (!m_SwitchPending && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
                (materials == null || materials.ScopeRefreshPending || materials.SceneRefreshPending))
            {
                string scanning = OmniL10n.Tr("Waiting for the material scan to finish.");
                return new SwitchAvailability(scanning, scanning);
            }

            bool busy = !CanReviewSwitch(materials);
            MaterialRenderingComposition composition = materials != null ? materials.RenderingCompositionSnapshot : default;
            SwitchAvailability availability = DecideSwitchAvailability(
                busy,
                m_ProfileStatus,
                alreadyLogarithmic: !busy && !m_RendererResourceAttention.NeedsAutomaticConfiguration &&
                    materials.ShaderUpdatesSnapshot.Count == 0 &&
                    IsRadialSelected(composition.IsRadialComplete, in cameras),
                alreadyStandard: !busy && composition.IsFullyStandard && cameras.CamerasWithRadialEnabled == 0,
                openScenesOnly: scope == MaterialScanScope.LoadedScenes,
                stillLogarithmicRecords: m_RecordSummary.StillLogarithmic);
            return !busy && RendererResourcesBlockApply
                ? new SwitchAvailability(
                    availability.LogarithmicReason ?? OmniL10n.Tr("Check the rendering settings notice."),
                    availability.StandardReason)
                : availability;
        }

        private static void ClearGuideForSwitch()
        {
            if (s_GuideTarget == GuideLogarithmicRendering || s_GuideTarget == GuideProjectLogarithmicRendering)
                s_GuideTarget = null;
        }

        private void RefreshRenderingProfileFresh()
        {
            if (this == null) return;
            m_ProfileStatus = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
            UpdateProfileConclusion();
            RefreshRendererResourceAttention();
            Repaint();
        }

        /// <summary>Layout のたびに記録を照合し、件数だけを覚えます。Git は調べません。</summary>
        private void RefreshRecordSummary()
        {
            if (m_SwitchPending || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            m_RecordSummary = OmniSwitchRecordAudit.Summarize(OmniSwitchRecordAudit.Read().Select(record => record.State));
        }

        internal static string DescribeRecordSummary(OmniSwitchRecordAudit.Summary summary)
        {
            if (summary.Total == 0) return OmniL10n.Tr("No assets changed");
            return OmniL10n.Tr(
                "{0} in total: still logarithmic {1} · already restored {2} · Omni copies {3} · other {4}",
                summary.Total, summary.StillLogarithmic, summary.AlreadyRestored, summary.UsesCopy, summary.Other);
        }

        /// <summary>切替欄の 1 行に収まる件数です。0 件の分類は省きます。全文はツールチップに出します。</summary>
        internal static string DescribeRecordSummaryShort(OmniSwitchRecordAudit.Summary summary)
        {
            if (summary.Total == 0) return OmniL10n.Tr("No assets changed");
            var parts = new List<string>(4);
            if (summary.StillLogarithmic > 0) parts.Add(OmniL10n.Tr("logarithmic {0}", summary.StillLogarithmic));
            if (summary.AlreadyRestored > 0) parts.Add(OmniL10n.Tr("restored {0}", summary.AlreadyRestored));
            if (summary.UsesCopy > 0) parts.Add(OmniL10n.Tr("copies {0}", summary.UsesCopy));
            if (summary.Other > 0) parts.Add(OmniL10n.Tr("other {0}", summary.Other));
            return OmniL10n.Tr("{0} ({1})", OmniL10n.Tr("{0} assets", summary.Total), string.Join(" · ", parts));
        }

        private void OpenSwitchRecords()
        {
            m_SwitchRecords = OmniSwitchRecordAudit.Read();
            OmniSwitchRecordAudit.CheckGit(m_SwitchRecords);
            m_RecordsScroll = Vector2.zero;
            m_RecordsMessage = null;
        }

        private void DrawSwitchRecords()
        {
            List<OmniSwitchRecordAudit.Record> records = m_SwitchRecords;
            OmniSwitchRecordAudit.Summary summary = OmniSwitchRecordAudit.Summarize(records.Select(record => record.State));
            // 戻る・調べ直す・戻す操作は、一覧が長くても見えるよう、上の帯に置きます。
            DrawSwitchRecordsToolbar(records, summary);
            using (var scroll = new EditorGUILayout.ScrollViewScope(m_RecordsScroll))
            {
                m_RecordsScroll = scroll.scrollPosition;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    DrawReviewLine(DescribeRecordSummary(summary));
                    DrawReviewLine(OmniL10n.Tr(
                        "These are the assets Omni changed in the whole project. They are not the number of Git changes. Opening this list changes nothing."));
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("How to decide"), EditorStyles.boldLabel);
                    DrawReviewLine(OmniL10n.Tr(
                        "Commit: rows that are still logarithmic, when you keep logarithmic rendering. Include ProjectSettings/Omni/Generated.manifest.json in the same commit."));
                    DrawReviewLine(OmniL10n.Tr(
                        "To restore the original Materials, select Standard Rendering and apply it in the Manager."));
                    DrawReviewLine(OmniL10n.Tr(
                        "Hold: when a row is \"Neither\" or Git \"Cannot check\". Close this list without changing anything."));
                    DrawReviewLine(OmniL10n.Tr(
                        "Rows that are already restored need neither a commit nor a restore."));
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    if (records.Count == 0)
                        DrawReviewLine(OmniL10n.Tr("No assets changed"));
                    foreach (OmniSwitchRecordAudit.Record record in records)
                        DrawRecordRow(record);
                }

                if (!string.IsNullOrEmpty(m_RecordsMessage))
                    EditorGUILayout.HelpBox(m_RecordsMessage, MessageType.Info);
            }
        }

        /// <summary>一覧の上の帯です。左に戻る矢印と見出し、右に調べ直す操作と戻す操作を置きます。</summary>
        private void DrawSwitchRecordsToolbar(List<OmniSwitchRecordAudit.Record> records, OmniSwitchRecordAudit.Summary summary)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var back = new GUIContent(OmniManagerTabIcons.Back, OmniL10n.Tr("Back"));
                Vector2 iconSize = EditorGUIUtility.GetIconSize();
                EditorGUIUtility.SetIconSize(new Vector2(OmniManagerTabIcons.SizePoints, OmniManagerTabIcons.SizePoints));
                bool pressed = GUILayout.Button(back, EditorStyles.toolbarButton, GUILayout.Width(28f));
                EditorGUIUtility.SetIconSize(iconSize);
                if (pressed)
                {
                    m_SwitchRecords = null;
                    GUIUtility.ExitGUI();
                }
                GUILayout.Label(OmniL10n.Tr("List of assets changed by Omni"), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                if (GUILayout.Button(OmniL10n.Tr("Check Git again"), EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                {
                    OmniSwitchRecordAudit.CheckGit(records);
                    GUIUtility.ExitGUI();
                }

                MaterialsTab materials = MaterialsTabForTesting;
                bool restorable = summary.StillLogarithmic + summary.UsesCopy > 0;
                using (new EditorGUI.DisabledScope(!restorable || !CanReviewSwitch(materials)))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Restore project-wide to Standard Rendering…"), EditorStyles.toolbarButton,
                            GUILayout.ExpandWidth(false)))
                    {
                        RestoreRecordsProjectWide(materials);
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        /// <summary>
        /// 記録を戻すときは、プロジェクト全体を対象にした既存の確認画面を開きます。
        /// 対象を切り替えた直後は走査が終わっていないので、案内だけ出して切替欄へ戻ります。
        /// </summary>
        private void RestoreRecordsProjectWide(MaterialsTab materials)
        {
            if (materials.ScanScope != MaterialScanScope.ProjectAssets)
            {
                ClearSwitchFailure();
                materials.SetScanScope(MaterialScanScope.ProjectAssets);
                m_SwitchRecords = null;
                ShowNotification(new GUIContent(OmniL10n.Tr(
                    "The target is now Project-wide. After scanning, select Standard Rendering and press Apply.")));
                return;
            }

            m_SwitchRecords = null;
            OpenSwitchReview(Mode.Standard, materials);
        }

        private static void DrawRecordRow(OmniSwitchRecordAudit.Record record)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    string name = record.Asset != null ? record.Asset.name : OmniL10n.Tr("Asset not found");
                    using (new EditorGUI.DisabledScope(record.Asset == null))
                    {
                        if (GUILayout.Button(new GUIContent(name, record.AssetPath), EditorStyles.linkLabel))
                            EditorGUIUtility.PingObject(record.Asset);
                    }
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField(OmniSwitchRecordAudit.StateLabel(record.State), EditorStyles.boldLabel,
                        GUILayout.ExpandWidth(false));
                }
                EditorGUILayout.LabelField(OmniSwitchRecordAudit.KindLabel(record.Kind) + "  ·  " +
                    record.OriginalShader + "  →  " + record.OmniShader, EditorStyles.wordWrappedMiniLabel);
                string git = OmniL10n.Tr("Git: {0}", OmniSwitchRecordAudit.GitLabel(record.Git));
                if (!string.IsNullOrEmpty(record.AssetPath)) git += "  ·  " + record.AssetPath;
                if (record.Kind != OmniSwitchRecordAudit.RecordKind.RewrittenMaterial)
                    git += "  ·  " + OmniL10n.Tr("The original Material is not rewritten.");
                if (record.RestorePending)
                    git += "  ·  " + OmniL10n.Tr("A restore was interrupted. Use \"Recover Materials\".");
                EditorGUILayout.LabelField(git, EditorStyles.wordWrappedMiniLabel);
            }
        }
    }
}
