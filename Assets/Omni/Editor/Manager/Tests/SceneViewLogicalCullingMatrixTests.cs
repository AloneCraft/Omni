using NUnit.Framework;
using Omni.Core;
using ScaleSpace.Render;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset"/>と
    /// <see cref="RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix"/>の回帰テストです。
    /// </summary>
    /// <remarks>
    /// 錐台の頂点を物理カメラ位置ぶんだけ引き寄せる平行移動が<c>-renderPivot</c>のままだと
    /// （<c>PhysicalPivot==0</c>のときだけ正しい値）、通常時（物理ピボットが安全域内で
    /// 表現できている間）は頂点が丸ごとズレ、カメラのすぐ近くにあるはずの対象が視点の
    /// わずかな回転だけで錐台の内外を行き来していました（実機で確認済み。0.5度の回転で
    /// 12個の球が同時に消える不具合）。
    /// </remarks>
    [TestFixture]
    public sealed class SceneViewLogicalCullingMatrixTests
    {
        private static readonly Plane[] FrustumPlanes = new Plane[6];

        private GameObject m_CameraObject;

        [TearDown]
        public void TearDown()
        {
            if (m_CameraObject != null)
            {
                Object.DestroyImmediate(m_CameraObject);
            }
        }

        [Test]
        public void TryResolveLogicalSceneViewCullingOffset()
        {
            {
                //コンテキストが無効なら失敗することのテスト
                Assert.That(
                    RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset(
                        in SceneViewLogicalRenderContext.None, out Vector3 offset),
                    Is.False);
                Assert.That(offset, Is.EqualTo(Vector3.zero));
            }
            {
                //PhysicalPivotが論理ピボットと一致する（=通常時、原点ピン留めされていない）
                //場合、平行移動はほぼ恒等(0)になることのテスト。
                Vector3 physicalPivot = new Vector3(100.0f, 20.0f, 300.0f);
                LogicalPosition3 logicalPivot = CreatePositionFromUnity(physicalPivot);
                var context = new SceneViewLogicalRenderContext(logicalPivot, physicalPivot, false);

                Assert.That(
                    RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset(
                        in context, out Vector3 offset),
                    Is.True);
                Assert.That(offset.magnitude, Is.EqualTo(0.0f).Within(0.01f));
            }
            {
                //PhysicalPivotが原点(ピン留め状態)のとき、平行移動は-renderPivotになることのテスト。
                Vector3 farLogicalUnity = new Vector3(4724.28f, 0.0f, 0.0f);
                LogicalPosition3 logicalPivot = CreatePositionFromUnity(farLogicalUnity);
                var context = new SceneViewLogicalRenderContext(logicalPivot, Vector3.zero, false);

                Assert.That(
                    RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset(
                        in context, out Vector3 offset),
                    Is.True);
                Assert.That(offset.x, Is.EqualTo(-4724.28f).Within(0.1f));
            }
        }

        [Test]
        public void TryBuildLogicalSceneViewCullingMatrix()
        {
            m_CameraObject = new GameObject("TryBuildLogicalSceneViewCullingMatrix Test Camera");
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.fieldOfView = 60.0f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1000.0f;

            // 物理ピボットが安全域内で正しく表現できている「通常時」を再現する。
            // 報告された不具合の実測値（原点距離4724.28m）と同程度の桁を使う。
            var physicalPivot = new Vector3(-787.73f, 4314.06f, 1757.06f);
            LogicalPosition3 logicalPivot = CreatePositionFromUnity(physicalPivot);
            var context = new SceneViewLogicalRenderContext(logicalPivot, physicalPivot, false);

            {
                //カメラ自身の物理位置ぶん離れたカメラ追従Bounds（半径8mの箱、実際の値は
                //LogicalRenderProxyRegistry.CullingBoundsWorldExtentと同じ）が、視点を
                //どの向きへ回しても錐台の内側に残ることのテスト。以前は頂点がPhysicalPivotを
                //無視した位置へズレており、わずかな回転で内外判定が反転していた。
                Quaternion[] rotations =
                {
                    Quaternion.identity,
                    Quaternion.Euler(20.7670f, 8.1837f, 0.0f),
                    Quaternion.Euler(21.2827f, 8.69938f, 0.0f),
                    Quaternion.Euler(90.0f, 45.0f, 0.0f),
                    Quaternion.Euler(-30.0f, 200.0f, 15.0f),
                };

                foreach (Quaternion rotation in rotations)
                {
                    camera.transform.position = physicalPivot + new Vector3(0.0f, 0.0f, -42.4f);
                    camera.transform.rotation = rotation;

                    Assert.That(
                        RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                            camera, in context, out Matrix4x4 cullingMatrix),
                        Is.True);

                    var bounds = new Bounds(camera.transform.position, Vector3.one * 16.0f);
                    GeometryUtility.CalculateFrustumPlanes(cullingMatrix, FrustumPlanes);
                    Assert.That(
                        GeometryUtility.TestPlanesAABB(FrustumPlanes, bounds), Is.True,
                        $"回転{rotation.eulerAngles}でカメラ追従Boundsが錐台の外に判定されました。");
                }
            }
            {
                //コンテキストが無効なら構築できないことのテスト
                Assert.That(
                    RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                        camera, in SceneViewLogicalRenderContext.None, out Matrix4x4 _),
                    Is.False);
            }
            {
                //cameraがnullなら構築できないことのテスト
                Assert.That(
                    RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                        null, in context, out Matrix4x4 _),
                    Is.False);
            }
            {
                //カメラの後方にある対象は従来どおり錐台の外になることのテスト
                //（カリングが死んでfail-open相当になっていないことの確認）。
                camera.transform.position = physicalPivot;
                camera.transform.rotation = Quaternion.identity;

                Assert.That(
                    RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                        camera, in context, out Matrix4x4 cullingMatrix),
                    Is.True);

                var behindBounds = new Bounds(
                    camera.transform.position - (camera.transform.forward * 500.0f), Vector3.one * 2.0f);
                GeometryUtility.CalculateFrustumPlanes(cullingMatrix, FrustumPlanes);
                Assert.That(GeometryUtility.TestPlanesAABB(FrustumPlanes, behindBounds), Is.False);
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードの<c>ApplyWorldToCameraOverride</c>が
        /// <c>camera.worldToCameraMatrix</c>を上書きしても、カリング行列が影響を
        /// 受けないことの回帰テストです。
        /// </summary>
        /// <remarks>
        /// 以前は<c>camera.worldToCameraMatrix</c>を直接読んでいたため、Observerモードの
        /// 目の位置上書きと同時に成立すると、錐台の頂点が意図した論理カメラ位置から
        /// ズレていました。カメラ追従Boundsはこのズレ分を見込んでいないため、視点を
        /// わずかに回すだけで対象が一斉に消える不具合になります（実機で確認済み）。
        /// </remarks>
        [Test]
        public void TryBuildLogicalSceneViewCullingMatrix_IgnoresWorldToCameraMatrixOverride()
        {
            m_CameraObject = new GameObject("Ignores WorldToCameraMatrix Override Test Camera");
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.fieldOfView = 60.0f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1000.0f;

            var physicalPivot = new Vector3(-787.73f, 4314.06f, 1757.06f);
            LogicalPosition3 logicalPivot = CreatePositionFromUnity(physicalPivot);
            var context = new SceneViewLogicalRenderContext(logicalPivot, physicalPivot, false);

            camera.transform.position = physicalPivot + new Vector3(0.0f, 0.0f, -42.4f);
            camera.transform.rotation = Quaternion.Euler(20.7670f, 8.1837f, 0.0f);

            Assert.That(
                RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                    camera, in context, out Matrix4x4 beforeOverride),
                Is.True);

            // 基準カメラ(Observer)モードのApplyWorldToCameraOverrideを模す。頂点を
            // まったく無関係な位置へ動かす行列で上書きする。
            camera.worldToCameraMatrix =
                Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(
                    new Vector3(999999f, -999999f, 12345f), Quaternion.Euler(1f, 2f, 3f),
                    Vector3.one).inverse;

            Assert.That(
                RadialGlobalRenderSystem.TryBuildLogicalSceneViewCullingMatrix(
                    camera, in context, out Matrix4x4 afterOverride),
                Is.True);

            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    Assert.That(
                        afterOverride[row, col], Is.EqualTo(beforeOverride[row, col]).Within(1e-4f),
                        "worldToCameraMatrixの上書き後も、カリング行列は物理Transform基準の" +
                        $"ままでなければなりません（要素[{row},{col}]）。");
                }
            }

            camera.ResetWorldToCameraMatrix();
        }

        private static LogicalPosition3 CreatePositionFromUnity(Vector3 unityPosition)
        {
            Assert.That(LogicalScalar.TryFromDouble(unityPosition.x, out LogicalScalar x), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(unityPosition.y, out LogicalScalar y), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(unityPosition.z, out LogicalScalar z), Is.True);
            return new LogicalPosition3(new LogicalVector3(x, y, z));
        }
    }
}
