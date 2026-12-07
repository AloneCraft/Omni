using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 通知パネルの並びと寸法が、通知の有無・件数に依らず安定していることを固定します。
    /// 通知を縦の通常フローへ戻すと、タブ本体の位置が動く回帰になります。
    /// </summary>
    public sealed class OmniManagerNoticeLayoutTests
    {
        [Test]
        public void SortBySeverity_PutsErrorsFirstAndKeepsInsertionOrderWithinSeverity()
        {
            var notices = new List<OmniManagerNotice>
            {
                new OmniManagerNotice(OmniNoticeSeverity.Info, "info-1"),
                new OmniManagerNotice(OmniNoticeSeverity.Warning, "warning-1"),
                new OmniManagerNotice(OmniNoticeSeverity.Error, "error-1"),
                new OmniManagerNotice(OmniNoticeSeverity.Info, "info-2"),
                new OmniManagerNotice(OmniNoticeSeverity.Warning, "warning-2"),
                new OmniManagerNotice(OmniNoticeSeverity.Error, "error-2"),
            };

            OmniManagerNoticeLayout.SortBySeverity(notices);

            Assert.That(
                notices.ConvertAll(notice => notice.Text),
                Is.EqualTo(new[]
                {
                    "error-1", "error-2", "warning-1", "warning-2", "info-1", "info-2",
                }));
        }

        [Test]
        public void SortBySeverity_AcceptsEmptyAndSingleLists()
        {
            var empty = new List<OmniManagerNotice>();
            OmniManagerNoticeLayout.SortBySeverity(empty);
            Assert.That(empty, Is.Empty);

            var single = new List<OmniManagerNotice>
            {
                new OmniManagerNotice(OmniNoticeSeverity.Warning, "only"),
            };
            OmniManagerNoticeLayout.SortBySeverity(single);
            Assert.That(single[0].Text, Is.EqualTo("only"));
        }

        [TestCase(1000f, 600f, 220f, 4f, true)]
        [TestCase(824f, 600f, 220f, 4f, true)]
        [TestCase(823f, 600f, 220f, 4f, false)]
        [TestCase(500f, 600f, 220f, 4f, false)]
        public void PlacesBeside_RequiresRoomForTheHeaderAndTheMinimumPanel(
            float windowWidth, float headerWidth, float minPanel, float gutter, bool expected)
        {
            Assert.That(
                OmniManagerNoticeLayout.PlacesBeside(windowWidth, headerWidth, minPanel, gutter),
                Is.EqualTo(expected));
        }

        [Test]
        public void PanelWidth_UsesRemainingWidthWithinTheLimits()
        {
            Assert.That(
                OmniManagerNoticeLayout.PanelWidth(1400f, 600f, 220f, 380f, 4f),
                Is.EqualTo(380f));
            Assert.That(
                OmniManagerNoticeLayout.PanelWidth(900f, 600f, 220f, 380f, 4f),
                Is.EqualTo(296f));
            Assert.That(
                OmniManagerNoticeLayout.PanelWidth(700f, 600f, 220f, 380f, 4f),
                Is.EqualTo(220f));
        }

        [Test]
        public void BoxHeight_IsRowsTimesPitchPlusPadding_WithoutAnyNoticeCountInput()
        {
            Assert.That(OmniManagerNoticeLayout.BoxHeight(8, 18f, 2f, 10f), Is.EqualTo(170f));
            Assert.That(OmniManagerNoticeLayout.BoxHeight(4, 18f, 2f, 10f), Is.EqualTo(90f));
        }

        /// <summary>
        /// 条件付きの通知を縦の通常フローへ積み直す変更を防ぎます。ヘッダ左（DrawSwitchControls）は
        /// 通知の組み立て結果を読まず、通知はDrawNoticePanelだけが描くことを固定します。
        /// </summary>
        [Test]
        public void SwitchControls_DoNotDrawConditionalNotices()
        {
            string manager = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "Omni", "Core", "Editor", "Manager", "OmniManagerWindow.cs"));
            int start = manager.IndexOf("private void DrawSwitchControls(", System.StringComparison.Ordinal);
            int end = manager.IndexOf("private void DrawNoticePanel(", System.StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(start));
            string controls = manager.Substring(start, end - start);

            StringAssert.DoesNotContain("HelpBox", controls);
            StringAssert.DoesNotContain("m_Notices", controls);

            string materials = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "Omni", "Core", "Editor", "Manager", "MaterialsTab.cs"));
            int onGuiStart = materials.IndexOf("public void OnGUI()", System.StringComparison.Ordinal);
            int onGuiEnd = materials.IndexOf("private void DrawToolbar()", System.StringComparison.Ordinal);
            string onGui = materials.Substring(onGuiStart, onGuiEnd - onGuiStart);
            StringAssert.DoesNotContain("HelpBox", onGui);
        }

        [Test]
        public void RenderingStatus_ReportsCameraAndMaterialCompositionIndependently()
        {
            var cameras = new RadialRenderingSwitch.State
            {
                CamerasTotal = 2,
                CamerasWithoutRadial = 1,
                CamerasWithRadialDisabled = 1,
            };
            var materials = new MaterialRenderingComposition(51, 1, 0, 0, 0, reliable: true);
            string standard = Omni.Localization.OmniL10n.Tr("Standard Rendering");
            string logarithmic = Omni.Localization.OmniL10n.Tr("Logarithmic Rendering");
            string mixed = Omni.Localization.OmniL10n.Tr("Mixed rendering");
            Assert.That(OmniManagerWindow.CameraRenderingLabel(in cameras),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("{0} (standard {1} / logarithmic {2})", standard, 2, 0)));
            Assert.That(OmniManagerWindow.MaterialRenderingLabel(materials),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("Mixed ({0})",
                    Omni.Localization.OmniL10n.Tr("Standard {0} / Logarithmic {1}", 51, 1))));

            cameras.CamerasWithRadialDisabled = 0;
            cameras.CamerasWithRadialEnabled = 1;
            Assert.That(OmniManagerWindow.CameraRenderingLabel(in cameras),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("{0} (standard {1} / logarithmic {2})", mixed, 1, 1)));
            cameras.CamerasWithoutRadial = 0;
            cameras.CamerasWithRadialEnabled = 2;
            Assert.That(OmniManagerWindow.CameraRenderingLabel(in cameras),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("{0} (standard {1} / logarithmic {2})", logarithmic, 0, 2)));
            Assert.That(OmniManagerWindow.CameraRenderingLabel(default),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("No cameras")));
        }

        [Test]
        public void MaterialsProblems_SurfaceFailuresAndLeaveAutomaticPreparationBlank()
        {
            var missing = new MaterialEntry { RadialState = RadialVersionState.MissingReference };
            var stale = new MaterialEntry { RadialState = RadialVersionState.InUseUpdateRequired };
            var pending = new MaterialEntry { RadialState = RadialVersionState.NotGenerated };
            Assert.That(MaterialsTab.GetProblemLabel(missing), Is.Not.Empty);
            Assert.That(MaterialsTab.GetProblemLabel(stale), Is.Not.Empty);
            Assert.That(MaterialsTab.GetProblemLabel(pending), Is.Empty);
            Assert.That(MaterialsTab.CompareProblems(missing, pending), Is.LessThan(0));
        }

        [Test]
        public void SharedRenderingSettings_HaveOneNoticeSurface()
        {
            string directory = System.IO.Path.Combine(UnityEngine.Application.dataPath, "Omni", "Core", "Editor", "Manager");
            string shaders = System.IO.File.ReadAllText(System.IO.Path.Combine(directory, "ShadersTab.cs"));
            string review = System.IO.File.ReadAllText(System.IO.Path.Combine(directory, "OmniManagerSwitchReview.cs"));
            string manager = System.IO.File.ReadAllText(System.IO.Path.Combine(directory, "OmniManagerWindow.cs"));
            StringAssert.DoesNotContain("DrawManualRendererResourceSettings", shaders);
            StringAssert.DoesNotContain("review.Resources.DrawRows", review);
            StringAssert.Contains("if (includeRendererSettings) CollectRendererResourceNotices", manager);
            StringAssert.Contains("includeRendererSettings: false", review);
            StringAssert.Contains("See rendering settings notice", review);
        }
    }
}
