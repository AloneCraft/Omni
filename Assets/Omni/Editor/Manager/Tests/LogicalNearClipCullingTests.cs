using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 論理 Near Clip が CPU カリング錐台へ正しく効いていることのテストです。
    /// <para>
    /// カリング行列は<b>実（論理）座標空間</b>で組まれるため、その near 平面はそのまま
    /// 論理 Near 平面になります。ここで固定したいのは次の 3 点です。
    /// <list type="number">
    /// <item>near が論理 Near そのものであること（逆写像による再導出をしていないこと）。</item>
    /// <item>Near より奥にある対象を<b>絶対に落とさない</b>こと（保守性）。</item>
    /// <item>ナノ以下の論理 Near が<b>切り上げられない</b>こと（回帰対象）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 回帰対象のバグ: かつて near は <c>Clamp(unmap(camera.nearClipPlane) × cos(対角半画角),
    /// 1.0e-9, 1.0e9)</c> でした。下限 <c>1.0e-9</c> があるため、論理 Near を 1nm 未満へ
    /// 下げても錐台の near は 1nm のままで、ナノスケールの対象が丸ごとカリングされていました。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class LogicalNearClipCullingTests
    {
        private const double LinearRadius = 10.0;

        /// <summary>Unity の <c>GeometryUtility.CalculateFrustumPlanes</c> における near 平面の添字です。</summary>
        private const int NearPlaneIndex = 4;

        private readonly List<GameObject> m_CreatedObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();
        }

        [Test]
        public void BuildRadialCullingMatrix()
        {
            {
                //カリング錐台の near が論理 Near そのものになることのテスト。
                //描画空間の値でも、その逆写像でもない。
                RadialCamera driver = CreateDriver(logicalNear: 0.25);
                RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    driver.GetComponent<Camera>(), driver,
                    out double cullNear, out double _, out bool _);
                Assert.That(cullNear, Is.EqualTo(0.25));
            }
            {
                //ナノ以下でも切り上げられないことのテスト（回帰対象）。
                foreach (double logicalNear in new[] { 1.0e-9, 1.0e-10, 1.0e-12, 1.0e-20, 1.0e-30 })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double cullNear, out double _, out bool _);
                    Assert.That(
                        cullNear,
                        Is.EqualTo(logicalNear),
                        $"N={logicalNear}: 錐台 near が論理 Near から動いています");
                }
            }
            {
                //near が論理 Near を超えない（＝可視物を刈らない）ことのテスト。
                //丸めは常に下方向でなければならない。
                foreach (double logicalNear in new[] { 1.0e-30, 1.0e-9, 1.0, 1.0e6, 1.0e12 })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double cullNear, out double _, out bool _);
                    Assert.That(
                        cullNear, Is.LessThanOrEqualTo(logicalNear), $"N={logicalNear}");
                }
            }
            {
                //論理 Far が論理 Near より小さいという壊れた設定でも例外にならないことのテスト。
                //以前は Math.Clamp(value, min, max) の min > max で ArgumentException が出得た。
                RadialCamera driver = CreateDriver(logicalNear: 1.0e6);
                driver.farClip = 1.0e-3;
                Assert.That(
                    () => RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double _, out double _, out bool _),
                    Throws.Nothing);
            }
            {
                //行列の全成分が有限であることのテスト（NaN/Infinity は Unity のアサートを誘発する）。
                foreach (double logicalNear in new[] { 1.0e-30, 1.0e-9, 0.3, 1.0e9 })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double _, out double _, out bool _);
                    for (int row = 0; row < 4; row++)
                    {
                        for (int column = 0; column < 4; column++)
                        {
                            Assert.That(
                                float.IsFinite(matrix[row, column]),
                                Is.True,
                                $"N={logicalNear}: 要素[{row},{column}] が有限ではありません");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// カリング錐台の near 平面が、論理 Near 平面と実際に一致していることのテストです。
        /// </summary>
        /// <remarks>
        /// 放射距離による球状クリップではなく<b>平面</b>であることを、画面中央と画面端の
        /// 2 点で確かめます。球なら「横にずれた点」の判定が中央と変わりますが、平面なら
        /// 前方成分だけで決まるので変わりません。
        /// </remarks>
        [Test]
        public void CullingNearPlaneIsAPlaneNotASphere()
        {
            const double logicalNear = 1.0;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                camera, driver, out double _, out double _, out bool _);
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(matrix);
            Plane near = planes[NearPlaneIndex];

            {
                //画面中央方向。near 平面上の点は距離 0。
                Assert.That(
                    near.GetDistanceToPoint(new Vector3(0f, 0f, (float)logicalNear)),
                    Is.EqualTo(0f).Within(1.0e-4f));
            }
            {
                //横へ大きくずらしても、前方成分が同じなら near 平面からの距離は同じ。
                //球状クリップならここが変わる。
                float lateralOffset = 100f;
                Assert.That(
                    near.GetDistanceToPoint(
                        new Vector3(lateralOffset, lateralOffset, (float)logicalNear)),
                    Is.EqualTo(0f).Within(1.0e-3f),
                    "near 平面が横方向の位置に依存しています（＝球状クリップになっている）");
            }
            {
                //前方成分が Near より小さい点は平面の外側（負）、大きい点は内側（正）。
                Assert.That(
                    near.GetDistanceToPoint(new Vector3(0f, 0f, (float)logicalNear * 0.5f)),
                    Is.Negative);
                Assert.That(
                    near.GetDistanceToPoint(new Vector3(0f, 0f, (float)logicalNear * 2f)),
                    Is.Positive);
            }
        }

        /// <summary>
        /// Near より完全に手前の Bounds だけが落ち、交差・奥は残ることのテストです。
        /// </summary>
        /// <remarks>
        /// <b>Near 平面と交差する Bounds を落としてはいけません。</b>交差するメッシュは
        /// Renderer 単位で消すのではなく、ハードウェア Near 平面でピクセル単位に部分クリップ
        /// されるべきものだからです。CPU 側は「完全に手前」だけを保守的に除外します。
        /// </remarks>
        [Test]
        public void CullingKeepsBoundsCrossingTheNearPlane()
        {
            const double logicalNear = 1.0;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    camera, driver, out double _, out double _, out bool _));

            {
                //完全に Near より手前（中心 0.3、半径 0.1 → 最遠でも 0.4）。落ちてよい。
                var inFront = new Bounds(new Vector3(0f, 0f, 0.3f), Vector3.one * 0.2f);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, inFront),
                    Is.False,
                    "Near より完全に手前の Bounds は除外されるべきです");
            }
            {
                //Near 平面を跨ぐ（中心 1.0、半径 0.5 → 0.5〜1.5）。残さなければならない。
                var crossing = new Bounds(new Vector3(0f, 0f, 1.0f), Vector3.one * 1.0f);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, crossing),
                    Is.True,
                    "Near 平面と交差する Bounds を Renderer 単位で消してはいけません");
            }
            {
                //完全に Near より奥。当然残る。
                var behind = new Bounds(new Vector3(0f, 0f, 10f), Vector3.one * 1.0f);
                Assert.That(GeometryUtility.TestPlanesAABB(planes, behind), Is.True);
            }
        }

        /// <summary>
        /// ナノスケールの論理 Near で、可視のはずの対象がカリングされないことのテストです。
        /// </summary>
        /// <remarks>
        /// これが変更前の実装で壊れていた本体です。<c>Clamp(cullNear, 1.0e-9, 1.0e9)</c> の
        /// 下限により、論理 Near を 1nm 未満へ下げても錐台 near は 1nm のままでした。
        /// その結果、10nm の対象は「Near より奥」なのに錐台の外と判定されて消えていました。
        /// </remarks>
        [Test]
        public void NanometerNearKeepsNanometerScaleTargets()
        {
            const double logicalNear = 1.0e-9;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    camera, driver, out double cullNear, out double _, out bool _));

            Assert.That(cullNear, Is.EqualTo(logicalNear), "錐台 near が 1nm から動いています");

            {
                //10nm 先にある対象は Near（1nm）より奥なので残らなければならない。
                var target = new Bounds(new Vector3(0f, 0f, 1.0e-8f), Vector3.one * 1.0e-9f);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, target),
                    Is.True,
                    "10nm 先の対象が 1nm の Near でカリングされています");
            }
            {
                //100nm、1um も同様に残る。
                foreach (float distance in new[] { 1.0e-7f, 1.0e-6f })
                {
                    var target = new Bounds(
                        new Vector3(0f, 0f, distance), Vector3.one * (distance * 0.1f));
                    Assert.That(
                        GeometryUtility.TestPlanesAABB(planes, target),
                        Is.True,
                        $"距離 {distance}m の対象がカリングされています");
                }
            }
        }

        /// <summary>
        /// 論理 Near だけを変えたとき、カリング境界が実際に追従することのテストです。
        /// </summary>
        [Test]
        public void CullingBoundaryFollowsLogicalNear()
        {
            var target = new Bounds(new Vector3(0f, 0f, 0.5f), Vector3.one * 0.05f);

            {
                //Near=0.1 なら 0.5m の対象は奥なので残る。
                RadialCamera driver = CreateDriver(logicalNear: 0.1);
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double _, out double _, out bool _));
                Assert.That(GeometryUtility.TestPlanesAABB(planes, target), Is.True);
            }
            {
                //Near=2.0 なら 0.5m の対象は完全に手前なので落ちる。
                RadialCamera driver = CreateDriver(logicalNear: 2.0);
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out double _, out double _, out bool _));
                Assert.That(GeometryUtility.TestPlanesAABB(planes, target), Is.False);
            }
        }

        /// <summary>
        /// 原点から +Z を向いた素直なカメラと、指定の論理 Near を持つドライバを作ります。
        /// </summary>
        /// <remarks>
        /// <c>Camera.nearClipPlane</c> は 0.3 固定です。View Scale (M) は
        /// <c>Camera.nearClipPlane / nearClip</c> なので、論理 Near を下げると M が上がります
        /// （＝ナノを見るために近傍を拡大する、という本来の使い方と同じ状態になります）。
        /// </remarks>
        private RadialCamera CreateDriver(double logicalNear)
        {
            var gameObject = new GameObject("LogicalNearClipCullingTests Driver");
            m_CreatedObjects.Add(gameObject);

            gameObject.transform.position = Vector3.zero;
            gameObject.transform.rotation = Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = (float)LinearRadius;
            driver.nearClip = logicalNear;
            driver.farClip = RadialCamera.DefaultFarClip;
            return driver;
        }
    }
}
