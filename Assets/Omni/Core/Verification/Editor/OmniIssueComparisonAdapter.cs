using System;
using Omni.Editor.Diagnostics;
using Omni.Editor.Manager.Issues;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>既に表示されている3列の同一世代の描画先をそのまま読み取ります。</summary>
    [InitializeOnLoad]
    internal static class OmniIssueComparisonAdapter
    {
        static OmniIssueComparisonAdapter() => OmniIssueCapture.ReadPresentedColumns = Read;

        private static IssueComparison Read()
        {
            var presentation = OmniComparisonSceneLoader.GetPresentation(SceneManager.GetActiveScene());
            if (presentation == null || !presentation.isActiveAndEnabled) return null;
            if (!presentation.TryGetDisplaySnapshot(out var view) || view.Standard.CameraTarget == null ||
                view.Logarithmic.CameraTarget == null || view.Reference.CameraTarget == null)
                throw new InvalidOperationException("3列の描画が揃った後に撮影してください。");
            bool displayed = view.Standard.MatchesBinding && view.Logarithmic.MatchesBinding &&
                view.Reference.MatchesBinding && presentation.ReferenceView.LastImage != null;
            if (!displayed)
                presentation.RenderInitialEditorFrame();
            var pair = new IssueComparison { StandardCamera = view.Standard.Camera, OmniCamera = view.Logarithmic.Camera,
                Width = view.Standard.CameraTarget.width, Height = view.Standard.CameraTarget.height,
                Generation = view.Generation, StandardMayClip = view.Sample.ExpectStandardClipped,
                Method = displayed ? "DisplayedThreeCameraTargets" : "RenderedThreeCameraTargets" };
            var left = OmniIssuePixels.Read(view.Standard.CameraTarget, out pair.Standard);
            var right = OmniIssuePixels.Read(view.Logarithmic.CameraTarget, out pair.Omni);
            OmniIssuePixels.Read(view.Reference.CameraTarget, out pair.Reference);
            pair.Difference = OmniIssuePixels.EncodeDifference(left, right, pair.Width, pair.Height);
            return pair;
        }
    }
}
