using System.Text;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Logical;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Scene View の「floatで表現できません」の判定が、原点からのどの距離で切り替わるかを実測する観測用のテストです（Explicit）。
    /// 実座標圏（物体）<c>PhysicalSafety.Limit</c>、実座標圏（視点）<c>CameraPivotFloatLimit</c>、仮想ビューポートの使用の有無と、
    /// 距離ごとの <c>IsPositionRepresentable</c> を <c>[OmniLimitProbe]</c> の行へ出します。合否は付けません。
    /// </summary>
    [TestFixture, Explicit("measurement probe")]
    public sealed class OmniSceneViewLimitProbe
    {
        [Test]
        public void PositionRepresentableByDistance()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
            {
                Assert.Inconclusive("No Scene View is open.");
            }

            var report = new StringBuilder();
            report.AppendLine("[OmniLimitProbe] PhysicalSafety.Limit=" + PhysicalSafety.Limit +
                " CameraPivotFloatLimit=" + OmniEditorSettings.instance.CameraPivotFloatLimit +
                " usesVirtualViewport=" + SceneViewViewportController.UsesVirtualViewport(sceneView) +
                " resolvedLimit=" + SceneViewViewportController.ResolveCameraPivotFloatLimit(sceneView) +
                " orthographic=" + sceneView.camera.orthographic);

            SceneViewViewportController.TryGetCameraPosition(sceneView, out Position3 restorePosition);
            UnityEngine.Quaternion restoreRotation = sceneView.rotation;
            try
            {
                foreach (double meters in new[] { 1e3, 5e3, 9e3, 1.1e4, 2e4, 2.5e4, 3e4, 1e5, 5e5, 1.5e6 })
                {
                    if (!Scalar.TryFromDouble(meters, out Scalar x) ||
                        !SceneViewViewportController.TryMoveCamera(
                            sceneView, new Position3(new Omni.Logical.Vector3(x, Scalar.Zero, Scalar.Zero)), restoreRotation))
                    {
                        report.AppendLine("[OmniLimitProbe] " + meters + " m: could not move the camera");
                        continue;
                    }

                    bool representable = SceneViewViewportController.IsPositionRepresentable(sceneView);
                    string warning = OmniSceneOverlay.BuildPrecisionWarning(sceneView, out _, out _);
                    report.AppendLine("[OmniLimitProbe] x=" + meters + " m: representable=" + representable +
                        " warningShown=" + !string.IsNullOrEmpty(warning));
                }
            }
            finally
            {
                SceneViewViewportController.TryMoveCamera(sceneView, restorePosition, restoreRotation);
            }

            Debug.Log(report.ToString());
        }
    }
}
