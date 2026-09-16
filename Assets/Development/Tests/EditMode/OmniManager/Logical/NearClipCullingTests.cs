using Omni.Editor.Manager.Tests;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical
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
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalNearClipCullingTests")]
    public sealed class NearClipCullingTests
    {
        private const float LinearRadius = 10.0f;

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
                RadialCamera driver = CreateDriver(logicalNear: 0.25f);
                RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    driver.GetComponent<Camera>(), driver,
                    out float cullNear, out float _, out bool _);
                Assert.That(cullNear, Is.EqualTo(0.25f));
            }
            {
                //ナノ以下でも切り上げられないことのテスト（回帰対象）。
                foreach (float logicalNear in new[]
                         { 1.0e-9f, 5.0e-10f, 2.5e-10f })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    Omni.Logical.Scalar storedNear = driver.nearClip;
                    Assert.That(storedNear.TryToFloat(out float expectedNear), Is.True);
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float cullNear, out float _, out bool _);
                    Assert.That(
                        cullNear,
                        Is.EqualTo(expectedNear),
                        $"N={logicalNear}: 錐台 near が論理 Near から動いています");
                }
            }
            {
                //near がQ32へ量子化された論理Nearを超えないことのテスト。
                //大きな値はカリング行列の安全上限へ縮められます。
                foreach (float logicalNear in new[]
                         { 2.5e-10f, 1.0e-9f, 1.0f, 1.0e6f, 1.0e12f })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    Omni.Logical.Scalar storedNear = driver.nearClip;
                    Assert.That(storedNear.TryToFloat(out float expectedNear), Is.True);
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float cullNear, out float _, out bool _);
                    Assert.That(
                        cullNear, Is.LessThanOrEqualTo(expectedNear), $"N={logicalNear}");
                }
            }
            {
                //論理 Far が論理 Near より小さいという壊れた設定でも例外にならないことのテスト。
                //以前は Math.Clamp(value, min, max) の min > max で ArgumentException が出得た。
                RadialCamera driver = CreateDriver(logicalNear: 1.0e6f);
                driver.farClip = Logical("1e-3");
                Assert.That(
                    () => RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float _, out float _, out bool _),
                    Throws.Nothing);
            }
            {
                //行列の全成分が有限であることのテスト（NaN/Infinity は Unity のアサートを誘発する）。
                foreach (float logicalNear in new[]
                         { 1.0e-30f, 1.0e-9f, 0.3f, 1.0e9f })
                {
                    RadialCamera driver = CreateDriver(logicalNear);
                    Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float _, out float _, out bool _);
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
            const float logicalNear = 1.0f;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                camera, driver, out float _, out float _, out bool _);
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(matrix);
            Plane near = planes[NearPlaneIndex];

            {
                //画面中央方向。near 平面上の点は距離 0。
                Assert.That(
                    near.GetDistanceToPoint(new global::UnityEngine.Vector3(0f, 0f, logicalNear)),
                    Is.EqualTo(0f).Within(1.0e-4f));
            }
            {
                //横へ大きくずらしても、前方成分が同じなら near 平面からの距離は同じ。
                //球状クリップならここが変わる。
                float lateralOffset = 100f;
                Assert.That(
                    near.GetDistanceToPoint(
                        new global::UnityEngine.Vector3(lateralOffset, lateralOffset, logicalNear)),
                    Is.EqualTo(0f).Within(1.0e-3f),
                    "near 平面が横方向の位置に依存しています（＝球状クリップになっている）");
            }
            {
                //前方成分が Near より小さい点は平面の外側（負）、大きい点は内側（正）。
                Assert.That(
                    near.GetDistanceToPoint(new global::UnityEngine.Vector3(0f, 0f, logicalNear * 0.5f)),
                    Is.Negative);
                Assert.That(
                    near.GetDistanceToPoint(new global::UnityEngine.Vector3(0f, 0f, logicalNear * 2f)),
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
            const float logicalNear = 1.0f;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    camera, driver, out float _, out float _, out bool _));

            {
                //完全に Near より手前（中心 0.3、半径 0.1 → 最遠でも 0.4）。落ちてよい。
                var inFront = new Bounds(new global::UnityEngine.Vector3(0f, 0f, 0.3f), global::UnityEngine.Vector3.one * 0.2f);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, inFront),
                    Is.False,
                    "Near より完全に手前の Bounds は除外されるべきです");
            }
            {
                //Near 平面を跨ぐ（中心 1.0、半径 0.5 → 0.5〜1.5）。残さなければならない。
                var crossing = new Bounds(new global::UnityEngine.Vector3(0f, 0f, 1.0f), global::UnityEngine.Vector3.one * 1.0f);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, crossing),
                    Is.True,
                    "Near 平面と交差する Bounds を Renderer 単位で消してはいけません");
            }
            {
                //完全に Near より奥。当然残る。
                var behind = new Bounds(new global::UnityEngine.Vector3(0f, 0f, 10f), global::UnityEngine.Vector3.one * 1.0f);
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
            const float logicalNear = 1.0e-9f;
            RadialCamera driver = CreateDriver(logicalNear);
            Camera camera = driver.GetComponent<Camera>();
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
            RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    camera, driver, out float cullNear, out float _, out bool _));

            Omni.Logical.Scalar storedNear = driver.nearClip;
            Assert.That(storedNear.TryToFloat(out float expectedNear), Is.True);
            Assert.That(cullNear, Is.EqualTo(expectedNear), "錐台 near が量子化後の1nmから動いています");

            {
                //10nm 先にある対象は Near（1nm）より奥なので残らなければならない。
                var target = new Bounds(new global::UnityEngine.Vector3(0f, 0f, 1.0e-8f), global::UnityEngine.Vector3.one * 1.0e-9f);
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
                        new global::UnityEngine.Vector3(0f, 0f, distance), global::UnityEngine.Vector3.one * (distance * 0.1f));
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
        public void CullingBoundaryFollowsNear()
        {
            var target = new Bounds(new global::UnityEngine.Vector3(0f, 0f, 0.5f), global::UnityEngine.Vector3.one * 0.05f);

            {
                //Near=0.1 なら 0.5m の対象は奥なので残る。
                RadialCamera driver = CreateDriver(logicalNear: 0.1f);
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float _, out float _, out bool _));
                Assert.That(GeometryUtility.TestPlanesAABB(planes, target), Is.True);
            }
            {
                //Near=2.0 なら 0.5m の対象は完全に手前なので落ちる。
                RadialCamera driver = CreateDriver(logicalNear: 2.0f);
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(
                    RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                        driver.GetComponent<Camera>(), driver,
                        out float _, out float _, out bool _));
                Assert.That(GeometryUtility.TestPlanesAABB(planes, target), Is.False);
            }
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe"/> の境界値のテストです。
        /// </summary>
        /// <remarks>
        /// 閾値 <c>2^20</c>（理論上の崩壊点 <c>2^24</c> に対し16倍の安全マージン）ちょうどでは
        /// 安全側、わずかに超えると不安全側になることを固定します。
        /// </remarks>
        [Test]
        public void IsCullingPerspectiveRatioSafeBoundary()
        {
            {
                //閾値(2^20)ちょうどは安全側であることのテスト。
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(1f, 1_048_576f),
                    Is.True);
            }
            {
                //閾値をわずかに超えると不安全側になることのテスト。
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(1f, 1_048_577f),
                    Is.False);
            }
            {
                //理論上の崩壊点(2^24)は当然不安全側であることのテスト。
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(1f, 16_777_216f),
                    Is.False);
            }
            {
                //far <= near は不正入力として不安全側になることのテスト。
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(2f, 1f),
                    Is.False);
            }
            {
                //非有限値は不安全側になることのテスト。
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(float.NaN, 100f),
                    Is.False);
                Assert.That(
                    RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(1f, float.PositiveInfinity),
                    Is.False);
            }
        }

        /// <summary>
        /// far/near 比が極端な設定でも、錐台の far 平面が退化しないことの回帰テストです。
        /// </summary>
        /// <remarks>
        /// これが本バグの盲点でした。既存テストは near 平面（<see cref="NearPlaneIndex"/>）しか
        /// 検証しておらず、far/near 比が理論上の崩壊点を超えて <c>Matrix4x4.Perspective</c> が
        /// 退化した（<c>m22</c> が厳密に <c>-1.0f</c> へ潰れた）ケースを誰も検出していませんでした。
        /// </remarks>
        [Test]
        public void CullingFarPlaneStaysNonDegenerateAtExtremeRatio()
        {
            const int farPlaneIndex = 5;

            var gameObject = new GameObject("LogicalNearClipCullingTests Extreme Ratio Driver");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = global::UnityEngine.Vector3.zero;
            gameObject.transform.rotation = global::UnityEngine.Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = LinearRadius;
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1.0e-9f, out Omni.Logical.Scalar near), Is.True);
            driver.nearClip = near;

            // 意図的に非現実的な値のまま（cullFarをMaxCullingFarClipの天井に張り付かせ、
            // near=1nmとの比を理論上の崩壊点2^24の19桁超まで広げる）。
            driver.farClip = RadialCamera.DefaultFarClip;

            Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                camera, driver, out float cullNear, out float cullFar, out bool unmapFailed);

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    Assert.That(
                        float.IsFinite(matrix[row, column]),
                        Is.True,
                        $"要素[{row},{column}]が有限ではありません");
                }
            }

            Assert.That(unmapFailed, Is.True, "この構成ではfail-openへ倒れるはずです");
            Assert.That(
                RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(cullNear, cullFar),
                Is.False,
                "意図値のcullNear/cullFar自体は不安全比のままであるはずです（診断表示を変えないため）");

            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(matrix);
            Assert.That(
                planes[farPlaneIndex].normal.sqrMagnitude,
                Is.GreaterThan(0f),
                "far平面の法線がゼロ長です（退化した行列の兆候）");
        }

        /// <summary>
        /// Scale.unity の Game Camera 相当の構成で、<c>ScaleSweepFlyThrough</c> の実掃引範囲
        /// （2^-31〜2^26）を通しても、常に「比が安全域」か「fail-open」のどちらかであり、
        /// 行列が常に有限であることの回帰テストです。
        /// </summary>
        [Test]
        public void ScaleSweepRangeNeverProducesDegenerateCullingMatrix()
        {
            var gameObject = new GameObject("LogicalNearClipCullingTests Scale Sweep Driver");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = global::UnityEngine.Vector3.zero;
            gameObject.transform.rotation = global::UnityEngine.Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            driver.linearRadius = LinearRadius;
            driver.farClip = RadialCamera.DefaultFarClip;

            for (int exponent = -31; exponent <= 26; exponent++)
            {
                Assert.That(
                    Omni.Logical.Scalar.TryFromFloat(Mathf.Pow(2f, exponent), out Omni.Logical.Scalar near),
                    Is.True, $"2^{exponent}");
                driver.nearClip = near;

                Matrix4x4 matrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                    camera, driver, out float cullNear, out float cullFar, out bool unmapFailed);

                bool allFinite = true;
                for (int row = 0; row < 4; row++)
                {
                    for (int column = 0; column < 4; column++)
                    {
                        allFinite &= float.IsFinite(matrix[row, column]);
                    }
                }

                Assert.That(allFinite, Is.True, $"2^{exponent}: 行列に非有限要素があります");

                bool ratioSafe = RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(cullNear, cullFar);
                Assert.That(
                    ratioSafe || unmapFailed,
                    Is.True,
                    $"2^{exponent}: 安全比でもfail-openでもありません");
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
        private RadialCamera CreateDriver(float logicalNear)
        {
            var gameObject = new GameObject("LogicalNearClipCullingTests Driver");
            m_CreatedObjects.Add(gameObject);

            gameObject.transform.position = global::UnityEngine.Vector3.zero;
            gameObject.transform.rotation = global::UnityEngine.Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = LinearRadius;
            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(
                    logicalNear,out Omni.Logical.Scalar near),
                Is.True);
            driver.nearClip = near;

            // camera.farClipPlane(=1000)と同程度の現実的な値にします。
            // RadialCamera.DefaultFarClip（1e30級）のままだと、BuildRadialCullingMatrixの
            // cullFarがMaxCullingFarClip(1e18)の天井に張り付き、near=0.1〜2.0程度の
            // このテスト群では far/near比が安全範囲(2^20)を大きく超えてfail-open
            // （実質カリング無し）へ倒れてしまい、near平面の位置を検証するテストが
            // 意図通りに機能しなくなります。
            driver.farClip = Logical("1000");
            return driver;
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(
                Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value),
                Is.True);
            return value;
        }
    }
}
