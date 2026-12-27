using System.Collections.Generic;
using System.Linq;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using Mode = Omni.Editor.Manager.RadialRenderingSwitch.RenderingMode;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 切替欄の「描画方式を変える」のボタンを押せるかの判定です。
    /// </summary>
    public sealed partial class OmniManagerWindow
    {
        private int m_StillLogarithmicMaterials;
        private uint? m_StillLogarithmicVersion;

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
                stillLogarithmicRecords: m_StillLogarithmicMaterials);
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

        /// <summary>
        /// Layout のたびに呼びます。資産が変わったときだけ、対数用シェーダーを使う Material を数え直します。
        /// </summary>
        private void RefreshStillLogarithmicCount()
        {
            if (m_SwitchPending || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            uint version = AssetDatabase.GlobalArtifactDependencyVersion;
            if (m_StillLogarithmicVersion == version) return;
            m_StillLogarithmicVersion = version;
            m_StillLogarithmicMaterials = OmniMaterialShaderField.FindCandidates()
                .Count(material => OmniMaterialShaderSwitchService.TryGetAppliedShaderMapping(material, out _, out _));
        }
    }
}
