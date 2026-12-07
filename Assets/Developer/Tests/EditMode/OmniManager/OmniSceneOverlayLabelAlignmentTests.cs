using System.Collections;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Scene Overlayの行のラベル幅をそろえる処理が、標準カメラ（RadialCamera未選択）のとき
    /// 隠れた「視点」欄を基準にして、表示中の行（RMB回転基準・RadialCamera）のラベルを幅0へ潰さないことを固定します。
    /// </summary>
    /// <remarks>
    /// 実機の不具合: 標準カメラでOverlayを作ると「RMB回転基準」「RadialCamera」のラベルが消え、
    /// RadialCameraを選ぶ（視点欄が表示される）と戻った。隠れた視点欄の入力部は幅0・位置は未計算か古いままで、
    /// それとの差だけラベル幅を縮めていた。再現: 標準カメラで作り直した直後のRMB回転基準のラベル幅が約3pxだった。
    /// </remarks>
    public sealed class OmniSceneOverlayLabelAlignmentTests
    {
        [Test]
        public void AlignmentTarget_IgnoresHiddenAndUnlaidOutInputs()
        {
            // 非表示（幅0）の欄は、位置が有効に見えても基準にしない。
            Assert.That(OmniSceneOverlay.TryResolveAlignmentTargetX(new Rect(306f, 536f, 0f, 0f), out _), Is.False);
            Assert.That(OmniSceneOverlay.TryResolveAlignmentTargetX(
                new Rect(float.NaN, float.NaN, float.NaN, float.NaN), out _), Is.False);
            Assert.That(OmniSceneOverlay.TryResolveAlignmentTargetX(new Rect(314f, 505f, 297f, 26f), out float x), Is.True);
            Assert.That(x, Is.EqualTo(314f));
        }

        [Test]
        public void AlignmentTarget_FallsBackToTheFirstDisplayedCandidate()
        {
            Assert.That(OmniSceneOverlay.TryResolveAlignmentTargetX(
                (System.Collections.Generic.IEnumerable<VisualElement>)new VisualElement[] { null, null }, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator StandardCamera_RecreatedOverlay_KeepsRowLabelsVisible()
        {
            SceneView view = SceneView.lastActiveSceneView;
            Assume.That(view, Is.Not.Null, "Scene View is required");
            Assume.That(view.rootVisualElement.panel, Is.Not.Null, "the Scene View must be shown (not a background tab)");
            // Orthographic／2DではPerspectiveのOverlayが隠れ、この確認の前提（標準カメラ状態のラベル幅）が成り立たない。
            Assume.That(view.orthographic || view.in2DMode, Is.False, "the Perspective overlay must be shown");
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            // WarpCameraOverrideのsetterは「初期選択を確定した」フラグを立てて元へ戻せない。確定済みの状態でだけ走らせ、
            // フラグを変えない（RadialCameraが1台も無い状態で走らせると、後からSceneを開いても最初のRadialCameraが自動選択されなくなる）。
            Assume.That(state.InitialRadialCameraSelectionCompleted, Is.True, "the initial RadialCamera selection must be completed");
            Camera previousCamera = state.WarpCameraOverride;
            bool overlayFound = view.TryGetOverlay(OmniSceneOverlay.OverlayId, out UnityEditor.Overlays.Overlay overlay);
            Assume.That(overlayFound, "Omni Scene Overlay is required");
            bool wasDisplayed = overlay.displayed;
            try
            {
                state.WarpCameraOverride = null;
                overlay.displayed = false;
                for (int i = 0; i < 3; i++)
                {
                    view.Repaint();
                    yield return null;
                }

                overlay.displayed = true;
                for (int i = 0; i < 12; i++)
                {
                    view.Repaint();
                    yield return null;
                }

                VisualElement tree = view.rootVisualElement.panel.visualTree;
                string rmbText = OmniL10n.Tr("RMB Rotation Basis");
                string cameraText = OmniL10n.Tr("RadialCamera");

                // RMB回転基準のラベルは通常のLabel。表示文字の幅より狭く潰れていてはいけない。
                Label rmbLabel = null;
                tree.Query<Label>().ForEach(candidate =>
                {
                    if (rmbLabel == null && candidate.text == rmbText)
                    {
                        rmbLabel = candidate;
                    }
                });
                Assert.That(rmbLabel, Is.Not.Null, "label '" + rmbText + "' exists");
                float rmbTextWidth = rmbLabel.MeasureTextSize(
                    rmbText, 0f, VisualElement.MeasureMode.Undefined,
                    0f, VisualElement.MeasureMode.Undefined).x;
                Assert.That(rmbLabel.resolvedStyle.width, Is.GreaterThanOrEqualTo(rmbTextWidth - 1f),
                    "label '" + rmbText + "' must not be squeezed below its text width in the standard camera state");

                // RadialCameraの行のラベルは読み取り専用のTextField（SelectableLabel）。
                TextField cameraLabel = null;
                tree.Query<TextField>().ForEach(candidate =>
                {
                    if (cameraLabel == null && candidate.value == cameraText)
                    {
                        cameraLabel = candidate;
                    }
                });
                Assert.That(cameraLabel, Is.Not.Null, "label '" + cameraText + "' exists");
                Assert.That(cameraLabel.resolvedStyle.width, Is.GreaterThan(20f),
                    "label '" + cameraText + "' must keep a visible width in the standard camera state");
            }
            finally
            {
                state.WarpCameraOverride = previousCamera;
                overlay.displayed = wasDisplayed;
                view.Repaint();
            }
        }
    }
}
