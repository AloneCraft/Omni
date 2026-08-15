using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using ScaleSpace.Render;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 「基準カメラに視点を合わせる」の座標・画角計算のテストです。
    /// </summary>
    /// <remarks>
    /// Scene Viewのピボットは視点ではなく注視点であり、視点を基準カメラへ一致させるには
    /// cameraDistance分の押し戻しが要ります。この非自明な仕様が将来失われないよう、
    /// <see cref="SceneViewLogicalRenderContext.TryGetLogicalCameraPosition"/>との
    /// ラウンドトリップで直接固定します。
    /// </remarks>
    [TestFixture]
    public class SceneViewCameraSyncTests
    {
        private const float Tolerance = 1e-4f;

        [Test]
        public void ComputePivot()
        {
            {
                //cameraDistanceが0なら視点と注視点が一致するテスト
                var position = new Vector3(1.0f, 2.0f, 3.0f);
                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(position, Quaternion.identity, 0.0f);
                Assert.That(pivot.x, Is.EqualTo(position.x).Within(Tolerance));
                Assert.That(pivot.y, Is.EqualTo(position.y).Within(Tolerance));
                Assert.That(pivot.z, Is.EqualTo(position.z).Within(Tolerance));
            }

            {
                //無回転なら注視点が視点の前方(+Z)へcameraDistanceだけ離れるテスト
                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(
                    Vector3.zero, Quaternion.identity, 10.0f);
                Assert.That(pivot.x, Is.EqualTo(0.0f).Within(Tolerance));
                Assert.That(pivot.y, Is.EqualTo(0.0f).Within(Tolerance));
                Assert.That(pivot.z, Is.EqualTo(10.0f).Within(Tolerance));
            }

            {
                //回転が入ると注視点も同じだけ回るテスト
                Quaternion rotation = Quaternion.Euler(0.0f, 90.0f, 0.0f);
                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(Vector3.zero, rotation, 5.0f);
                Assert.That(pivot.x, Is.EqualTo(5.0f).Within(Tolerance));
                Assert.That(pivot.y, Is.EqualTo(0.0f).Within(Tolerance));
                Assert.That(pivot.z, Is.EqualTo(0.0f).Within(Tolerance));
            }
        }

        [Test]
        public void ComputePivotOffset()
        {
            {
                //オフセットがComputePivotの加算分と一致するテスト
                var position = new Vector3(-4.0f, 7.0f, 12.0f);
                Quaternion rotation = Quaternion.Euler(15.0f, -40.0f, 5.0f);
                const float distance = 3.5f;

                Vector3 offset = SceneViewCameraSyncMath.ComputePivotOffset(rotation, distance);
                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(position, rotation, distance);

                Assert.That((position + offset - pivot).magnitude, Is.LessThan(Tolerance));
            }
        }

        [Test]
        public void LogicalPivot_RoundTripsToReferenceCameraPosition()
        {
            {
                //求めた注視点から視点を逆算すると基準カメラ位置へ戻るテスト。
                //仮想ビューポートでは物理ピボットが原点なので、Scene Viewカメラの実位置は
                //rotation*(0,0,-cameraDistance)になる。
                Quaternion rotation = Quaternion.Euler(20.0f, 35.0f, 0.0f);
                const float distance = 8.0f;
                var cameraPosition = new Vector3(120.0f, -30.0f, 45.0f);

                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(cameraPosition, rotation, distance);

                Assert.That(LogicalScalar.TryFromDouble(pivot.x, out LogicalScalar x), Is.True);
                Assert.That(LogicalScalar.TryFromDouble(pivot.y, out LogicalScalar y), Is.True);
                Assert.That(LogicalScalar.TryFromDouble(pivot.z, out LogicalScalar z), Is.True);
                var logicalPivot = new LogicalPosition3(new LogicalVector3(x, y, z));

                var context = new SceneViewLogicalRenderContext(logicalPivot, Vector3.zero, true);

                var cameraObject = new GameObject("SceneViewCameraSyncTests Camera");
                try
                {
                    cameraObject.transform.SetPositionAndRotation(
                        rotation * new Vector3(0.0f, 0.0f, -distance), rotation);

                    Assert.That(
                        context.TryGetLogicalCameraPosition(
                            cameraObject.transform, out LogicalPosition3 resolved),
                        Is.True);

                    Assert.That(resolved.Value.X.ToDouble(), Is.EqualTo(cameraPosition.x).Within(1e-3));
                    Assert.That(resolved.Value.Y.ToDouble(), Is.EqualTo(cameraPosition.y).Within(1e-3));
                    Assert.That(resolved.Value.Z.ToDouble(), Is.EqualTo(cameraPosition.z).Within(1e-3));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(cameraObject);
                }
            }
        }

        [Test]
        public void TrySolveAspectNeutralFov()
        {
            {
                //補正倍率が1(設定値がそのまま適用される)なら恒等になるテスト
                Assert.That(
                    SceneViewCameraSyncMath.TrySolveAspectNeutralFov(60.0f, 45.0f, 45.0f, out float setting),
                    Is.True);
                Assert.That(setting, Is.EqualTo(60.0f).Within(1e-2f));
            }

            {
                //補正が入っている場合に、逆算した設定値が望みの画角を生むテスト
                const float applied = 30.0f;
                const float currentSetting = 60.0f;
                const float desired = 45.0f;

                Assert.That(
                    SceneViewCameraSyncMath.TrySolveAspectNeutralFov(
                        desired, applied, currentSetting, out float setting),
                    Is.True);

                // k = tan(applied/2)/tan(setting/2) を設定値へ適用すると desired に戻る。
                float k = Mathf.Tan(applied * 0.5f * Mathf.Deg2Rad) /
                    Mathf.Tan(currentSetting * 0.5f * Mathf.Deg2Rad);
                float reapplied = 2.0f * Mathf.Atan(Mathf.Tan(setting * 0.5f * Mathf.Deg2Rad) * k) *
                    Mathf.Rad2Deg;
                Assert.That(reapplied, Is.EqualTo(desired).Within(1e-2f));
            }

            {
                //角度が範囲外なら失敗して現在値を保つテスト
                Assert.That(
                    SceneViewCameraSyncMath.TrySolveAspectNeutralFov(0.0f, 45.0f, 45.0f, out float setting),
                    Is.False);
                Assert.That(setting, Is.EqualTo(45.0f).Within(Tolerance));

                Assert.That(
                    SceneViewCameraSyncMath.TrySolveAspectNeutralFov(60.0f, 180.0f, 45.0f, out float _),
                    Is.False);
            }
        }

        [Test]
        public void TryResolveReferenceVerticalFov()
        {
            var cameraObject = new GameObject("SceneViewCameraSyncTests Fov");
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();

                {
                    //通常のPerspectiveカメラはfieldOfViewをそのまま返すテスト
                    camera.orthographic = false;
                    camera.usePhysicalProperties = false;
                    camera.fieldOfView = 52.0f;

                    Assert.That(
                        SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(camera, out float fov),
                        Is.True);
                    Assert.That(fov, Is.EqualTo(52.0f).Within(1e-2f));
                }

                {
                    //Orthographicカメラでは画角が定義できないため失敗するテスト
                    camera.orthographic = true;

                    Assert.That(
                        SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(camera, out float _),
                        Is.False);
                }

                {
                    //Physical Cameraではゲート補正後の実効画角を返すテスト
                    camera.orthographic = false;
                    camera.usePhysicalProperties = true;

                    Assert.That(
                        SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(camera, out float fov),
                        Is.True);
                    Assert.That(fov, Is.EqualTo(camera.GetGateFittedFieldOfView()).Within(1e-2f));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }

            {
                //nullでも例外にせず失敗を返すテスト
                Assert.That(
                    SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(null, out float _),
                    Is.False);
            }
        }
    }
}
