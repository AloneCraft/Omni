using Omni.Editor.Viewport;
using NUnit.Framework;
using Omni.Core;
using Omni;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 「基準カメラに視点を合わせる」の座標・画角計算のテストです。
    /// </summary>
    /// <remarks>
    /// Scene Viewのピボットは視点ではなく注視点であり、視点を基準カメラへ一致させるには
    /// cameraDistance分の押し戻しが要ります。この非自明な仕様が将来失われないよう、
    /// <see cref="Omni.Logical.SceneViewRenderContext.TryGetCameraPosition"/>との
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
        public void Pivot_RoundTripsToReferenceCameraPosition()
        {
            {
                //求めた注視点から視点を逆算すると基準カメラ位置へ戻るテスト。
                //仮想ビューポートでは物理ピボットが原点なので、Scene Viewカメラの実位置は
                //rotation*(0,0,-cameraDistance)になる。
                Quaternion rotation = Quaternion.Euler(20.0f, 35.0f, 0.0f);
                const float distance = 8.0f;
                var cameraPosition = new Vector3(120.0f, -30.0f, 45.0f);

                Vector3 pivot = SceneViewCameraSyncMath.ComputePivot(cameraPosition, rotation, distance);

                Assert.That(Omni.Logical.Position3.TryFromFloat3(
                    new Unity.Mathematics.float3(pivot.x, pivot.y, pivot.z),
                    out Omni.Logical.Position3 logicalPivot), Is.True);

                var context = new Omni.Logical.SceneViewRenderContext(logicalPivot, Vector3.zero, true);

                var cameraObject = new GameObject("SceneViewCameraSyncTests Camera");
                try
                {
                    cameraObject.transform.SetPositionAndRotation(
                        rotation * new Vector3(0.0f, 0.0f, -distance), rotation);

                    Assert.That(
                        context.TryGetCameraPosition(
                            cameraObject.transform, out Omni.Logical.Position3 resolved),
                        Is.True);

                    Assert.That(resolved.TryToFloat3(out Unity.Mathematics.float3 resolvedFloat), Is.True);
                    Assert.That(resolvedFloat.x, Is.EqualTo(cameraPosition.x).Within(1e-3f));
                    Assert.That(resolvedFloat.y, Is.EqualTo(cameraPosition.y).Within(1e-3f));
                    Assert.That(resolvedFloat.z, Is.EqualTo(cameraPosition.z).Within(1e-3f));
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

        /// <summary>
        /// 基準カメラの望遠（1°）に合わせても、Scene Viewの画角の設定は透視を保つ下限（4°）を下回りません
        /// （Unityは3°以下で、透視の指定のままカメラを平行投影へ切り替える）。カメラが平行投影で描いている間は
        /// 古いcamera.fieldOfView（60°）から補正の倍率を求めず、合わせるたびに設定が小さくなる悪循環を起こしません。
        /// </summary>
        [Test]
        public void TrySolvePerspectiveSetting_KeepsTheSceneViewPerspective()
        {
            Assert.That(SceneViewCameraSyncMath.TrySolvePerspectiveSetting(0.98f, false, 60.0f, 60.0f, out float telephoto), Is.True);
            Assert.That(telephoto, Is.GreaterThanOrEqualTo(SceneViewCameraSyncMath.MinimumPerspectiveFieldOfView));

            // 平行投影で描かれている間（appliedは透視だったころの60°のまま）は、望みの画角をそのまま書く。
            Assert.That(SceneViewCameraSyncMath.TrySolvePerspectiveSetting(50.0f, true, 60.0f, 0.52f, out float recovered), Is.True);
            Assert.That(recovered, Is.EqualTo(50.0f).Within(Tolerance));
            Assert.That(SceneViewCameraSyncMath.TrySolvePerspectiveSetting(0.98f, true, 60.0f, 0.0077f, out float floor), Is.True);
            Assert.That(floor, Is.EqualTo(SceneViewCameraSyncMath.MinimumPerspectiveFieldOfView).Within(Tolerance));

            // 透視で描かれているときは従来どおり補正の倍率で逆算する（倍率1なら恒等）。
            Assert.That(SceneViewCameraSyncMath.TrySolvePerspectiveSetting(50.0f, false, 45.0f, 45.0f, out float normal), Is.True);
            Assert.That(normal, Is.EqualTo(50.0f).Within(1e-2f));

            Assert.That(SceneViewCameraSyncMath.TrySolvePerspectiveSetting(0.0f, false, 45.0f, 45.0f, out float rejected), Is.False);
            Assert.That(rejected, Is.EqualTo(45.0f).Within(Tolerance));
        }

        /// <summary>透視の指定なのに画角が小さすぎてカメラが平行投影のときだけ、修復の対象と判定します。</summary>
        [Test]
        public void IsImplicitlyOrthographic_OnlyForPerspectiveWithTooSmallFieldOfView()
        {
            Assert.That(SceneViewCameraSyncMath.IsImplicitlyOrthographic(false, true, 0.52f), Is.True);
            Assert.That(SceneViewCameraSyncMath.IsImplicitlyOrthographic(false, true, float.NaN), Is.True);
            Assert.That(SceneViewCameraSyncMath.IsImplicitlyOrthographic(true, true, 0.52f), Is.False, "Iso の指定");
            Assert.That(SceneViewCameraSyncMath.IsImplicitlyOrthographic(false, false, 0.52f), Is.False, "透視で描かれている");
            Assert.That(SceneViewCameraSyncMath.IsImplicitlyOrthographic(false, true, 60.0f), Is.False, "透視への切替の途中");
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
