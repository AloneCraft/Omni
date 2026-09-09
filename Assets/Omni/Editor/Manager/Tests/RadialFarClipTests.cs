using Omni.Editor.Viewport;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 論理 Far Clip（<see cref="RadialCamera.farClip"/>）が、どこまで見えるかを実際に決めていることの回帰テストです。
    /// <para>
    /// 回帰対象のバグ: かつてカリング錐台の far は <c>Clamp(unmap(camera.farClipPlane), …, 1.0e12)</c> と
    /// ハードコードされていました。対数ワープは論理 R〜∞ を有限の描画距離へ畳むため、
    /// <c>unmap(farClipPlane)</c> は容易に 1e300 級になり、実際の到達距離は常にこの 1e12 で決まって
    /// いました。その結果、6.3e29 m まで伸びるデモシーンでは直径 5.5e11 m より大きい球が
    /// 丸ごとカリングされ、「論理的にかなり手前に Far 面がある」という症状になりました。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class RadialFarClipTests
    {
        private const float LinearRadius = 10.0f;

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
        public void FarClip_BoundsCullingReach()
        {
            // 論理 1e5 m にある対象が、Far の設定次第で残る／落ちることを固定します。
            //
            // far/near はfloat32の分解能に収まる範囲を選んでいます。極端な比では透視行列を
            // 作らず、有限な広域fail-openへ切り替えます
            // （FarPlane_ExtremeFarToNearRatio_UsesFiniteFailOpenVolume を参照）。
            var target = new Bounds(
                RenderPosition("0", "0", "1e5"),
                Vector3.one * RenderDistance("1e3"));

            {
                RadialCamera driver = CreateDriver(Logical("1e6"));
                Plane[] planes = BuildCullingPlanes(driver);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, target),
                    Is.True,
                    "Far=1e6 なのに論理1e5mの対象がカリングされています。");
            }
            {
                RadialCamera driver = CreateDriver(Logical("1e4"));
                Plane[] planes = BuildCullingPlanes(driver);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, target),
                    Is.False,
                    "Far=1e4 なのに論理1e5mの対象が残っています（Farが効いていません）。");
            }
        }

        /// <summary>
        /// far/near が極端でも、退化する透視行列を作らず有限なfail-open行列へ切り替えることを記録します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="Matrix4x4.Perspective"/> の m22 は <c>-(f+n)/(f-n)</c> です。
        /// <c>n=0.3, f=1e12</c> だとこの値は <c>-(1 + 6e-13)</c> で、float32 の相対分解能
        /// （約1.2e-7）では厳密に <c>-1</c> へ丸まります。far 平面は行3から行2を引いて作るため、
        /// z成分が <c>-1 - (-1) = 0</c> となり法線が消えます。
        /// </para>
        /// <para>
        /// そのため現在は、比が安全範囲を超えた時点で透視行列を作らず、有限な広域ボックスへ
        /// fail-openします。古い実装のようにfar平面が偶発的に消えることへ依存してはいけません。
        /// </para>
        /// </remarks>
        [Test]
        public void FarPlane_ExtremeFarToNearRatio_UsesFiniteFailOpenVolume()
        {
            var insideFailOpenVolume = new Bounds(
                RenderPosition("0", "0", "1e17"),
                Vector3.one * RenderDistance("1e15"));
            RadialCamera driver = CreateDriver(Logical("1e12"));
            Camera camera = driver.GetComponent<Camera>();

            Matrix4x4 cullingMatrix = RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                camera, driver, out float cullNear, out float cullFar, out bool failOpen);

            Assert.That(failOpen, Is.True);
            Assert.That(
                RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(cullNear, cullFar),
                Is.False);
            AssertFinite(cullingMatrix);
            Assert.That(
                GeometryUtility.TestPlanesAABB(
                    GeometryUtility.CalculateFrustumPlanes(cullingMatrix), insideFailOpenVolume),
                Is.True,
                "極端なfar/near比では、退化した透視行列ではなく有限な広域fail-openボリュームを使います。");
        }

        [Test]
        public void TryGetRadialFarRequirement_MatchesMappedFar()
        {
            RadialCamera driver = CreateDriver(Logical("1e30"));
            RadialSettings settings = RadialSettings.FromDriver(driver);

            Assert.That(
                settings.TryMapDistance(
                    settings.FarClip,out float mappedFar),
                Is.True);
            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialFarRequirement(driver, out float neededFar),
                Is.True);

            // 要求値は「論理 Far を写した描画距離」以上でなければ、設定した Far まで届きません。
            Assert.That(neededFar, Is.GreaterThanOrEqualTo(mappedFar));

            // S=10 / R=10 / M=1 なら 10 + 10*log2(1e29) ≈ 973。深度が壊れる桁ではありません。
            Assert.That(neededFar, Is.LessThan(2000.0f));
        }

        [Test]
        public void TryGetRadialFarRequirement_GrowsWithFar()
        {
            RadialCamera near = CreateDriver(Logical("1e12"));
            RadialCamera far = CreateDriver(Logical("1e30"));

            Assert.That(RadialGlobalRenderSystem.TryGetRadialFarRequirement(near, out float nearNeeded), Is.True);
            Assert.That(RadialGlobalRenderSystem.TryGetRadialFarRequirement(far, out float farNeeded), Is.True);

            Assert.That(farNeeded, Is.GreaterThan(nearNeeded));
        }

        [Test]
        public void TryGetRadialFarRequirement_DisabledDriver_ReturnsFalse()
        {
            RadialCamera driver = CreateDriver(Logical("1e30"));
            driver.enabled = false;

            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialFarRequirement(driver, out float neededFar),
                Is.False);
            Assert.That(neededFar, Is.EqualTo(0f));
        }

        [Test]
        public void CameraScopedRadialTransform_UsesWarpSourceDriverWhenSceneViewDiffers()
        {
            RadialCamera driver=this.CreateDriver(Logical("1e30"));
            driver.transform.position=RenderPosition("100","0","0");

            GameObject sceneCameraObject=new GameObject("Scene View Camera");
            this.m_CreatedObjects.Add(sceneCameraObject);
            Camera sceneCamera=sceneCameraObject.AddComponent<Camera>();
            sceneCamera.transform.position=Vector3.zero;

            GameObject target=new GameObject("Radial Target");
            this.m_CreatedObjects.Add(target);
            target.transform.position=RenderPosition("125","0","0");

            Assert.That(
                RadialGlobalRenderSystem.TryCreateCameraScopedRadialTransform(
                    sceneCamera,RadialWarpSource.Observer(driver),
                    in Omni.Logical.SceneViewRenderContext.None,target.transform,
                    out Omni.Rendering.Radial.DrawTransform radialTransform),
                Is.True);

            float positionScale=Mathf.Pow(
                2.0f,radialTransform.RelativePositionExponent);
            float relativeX=
                radialTransform.RelativePositionMantissa.x*positionScale;
            Assert.That(
                relativeX,
                Is.EqualTo(RenderDistance("25")).Within(1.0e-4f));
        }

        [Test]
        public void TryBuildSafeSortBounds_HugeRenderer_ReturnsFiniteCameraCenteredBounds()
        {
            RadialCamera driver=this.CreateDriver(Logical("1e30"));
            GameObject target=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            target.name="Huge Yellow Sphere";
            this.m_CreatedObjects.Add(target);
            target.transform.position = RenderPosition("0","0","9.5073795e29");
            target.transform.localScale = Vector3.one*RenderDistance("6.338253e29");

            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(driver.transform,target.transform,out Omni.Rendering.Radial.DrawTransform radialTransform),
                Is.True);

            Bounds localBounds=target.GetComponent<MeshFilter>().sharedMesh.bounds;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSafeSortBounds(
                    driver.GetComponent<Camera>(),in radialTransform,in localBounds,out Bounds safeBounds),
                Is.True,
                "巨大RendererはUnity標準のソート距離計算を通せないため、代理Boundsが必要です。");

            Assert.That(safeBounds.center,Is.EqualTo(driver.transform.position));
            Assert.That(float.IsFinite(safeBounds.extents.x),Is.True);
            Assert.That(float.IsFinite(safeBounds.extents.y),Is.True);
            Assert.That(float.IsFinite(safeBounds.extents.z),Is.True);
            Assert.That(safeBounds.extents.sqrMagnitude,Is.LessThan(float.MaxValue));

            target.transform.position = RenderPosition("0","0","100");
            target.transform.localScale = Vector3.one*RenderDistance("10");
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(driver.transform,target.transform,out radialTransform),
                Is.True);
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSafeSortBounds(
                    driver.GetComponent<Camera>(),in radialTransform,in localBounds,out _),
                Is.False,
                "通常サイズのRendererまで代理Boundsへ切り替えると標準カリング精度を失います。");
        }

        [Test]
        public void SafeSortMode_RestoresCameraSettings()
        {
            RadialCamera driver=this.CreateDriver(Logical("1e30"));
            Camera camera=driver.GetComponent<Camera>();
            camera.opaqueSortMode=OpaqueSortMode.FrontToBack;
            camera.transparencySortMode=TransparencySortMode.Perspective;
            camera.transparencySortAxis=new Vector3(1f,2f,3f);
            Vector3 originalAxis=camera.transparencySortAxis;

            RadialGlobalRenderSystem.ApplySafeSortMode(camera);
            Assert.That(camera.opaqueSortMode,Is.EqualTo(OpaqueSortMode.NoDistanceSort));
            Assert.That(camera.transparencySortMode,Is.EqualTo(TransparencySortMode.CustomAxis));
            Assert.That(camera.transparencySortAxis,Is.EqualTo(camera.transform.forward));

            RadialGlobalRenderSystem.RestoreSafeSortMode(camera);
            Assert.That(camera.opaqueSortMode,Is.EqualTo(OpaqueSortMode.FrontToBack));
            Assert.That(camera.transparencySortMode,Is.EqualTo(TransparencySortMode.Perspective));
            Assert.That(Vector3.Distance(camera.transparencySortAxis,originalAxis),Is.LessThan(1.0e-6f));
        }

        /// <summary>
        /// <see cref="RadialCamera.farClip"/> に <see cref="Omni.Logical.Scalar.MaxValue"/> 級
        /// （≈1.65e63）の値を設定しても、カリング行列が有限であり続けることを固定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 回帰対象のバグ: カリング錐台の <c>cullFar</c> は最終的に <c>(float)</c> キャストして
        /// <see cref="Matrix4x4.Perspective"/> へ渡されます。float32 の表現域（最大約3.4e38）を
        /// <c>LogicalFarClip</c> が超えると <c>Infinity</c> 化し、行列全体が <c>NaN</c> になります。
        /// </para>
        /// <para>
        /// <c>OmniEditorSpatialBoundary.LogicalLimit = LogicalScalar.MaxValue</c>
        /// という前例が既にコードベースにあり（無限グリッド線の代表点、こちらは
        /// <c>Matrix4x4.Perspective</c> を通らない別経路なので安全）、ユーザーが同じ感覚で
        /// <c>farClip</c> へ <c>LogicalScalar.MaxValue</c> を入力することは十分あり得ます。
        /// </para>
        /// </remarks>
        [Test]
        public void FarClip_AtScalarMaxValueScale_CullingMatrixStaysFinite()
        {
            Assert.That(
                Omni.Logical.Scalar.MaxValue.TryToFloat(out _),
                Is.False,
                "前提が変わりました。テストの意図を見直してください。");

            RadialCamera driver = CreateDriver(Omni.Logical.Scalar.MaxValue);
            Matrix4x4 cullingMatrix = BuildCullingMatrix(driver);

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float value = cullingMatrix[row, column];
                    Assert.That(float.IsNaN(value), Is.False, $"[{row},{column}] が NaN です。");
                    Assert.That(float.IsInfinity(value), Is.False, $"[{row},{column}] が Infinity です。");
                }
            }
        }

        /// <summary>
        /// production と同一のカリング錐台の平面を作ります。
        /// </summary>
        private static Plane[] BuildCullingPlanes(RadialCamera driver)
        {
            return GeometryUtility.CalculateFrustumPlanes(BuildCullingMatrix(driver));
        }

        /// <summary>
        /// production と同一のカリング行列を取得します。
        /// </summary>
        /// <remarks>
        /// 以前ここには <c>UpdateCullingMatrix</c> の式を書き写した複製がありました。複製は
        /// production 側を直したときに静かにズレ、回帰を検出できなくなります
        /// （実際、論理 Near Clip の導入で near の決め方が変わりました）。現在は
        /// <see cref="RadialGlobalRenderSystem.BuildRadialCullingMatrix"/> を直接呼ぶので、
        /// 式は 1 箇所にしかありません。
        /// </remarks>
        private static Matrix4x4 BuildCullingMatrix(RadialCamera driver)
        {
            Camera camera = driver.GetComponent<Camera>();
            return RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                camera, driver, out float _, out float _, out bool _);
        }

        private RadialCamera CreateDriver(Omni.Logical.Scalar logicalFarClip)
        {
            var gameObject = new GameObject("RadialFarClipTests Driver");
            m_CreatedObjects.Add(gameObject);

            // 原点から +Z を向いた素直なカメラにします。
            gameObject.transform.position = Vector3.zero;
            gameObject.transform.rotation = Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = LinearRadius;

            // M=1 にしておくと、論理距離と描画距離の関係がカーブだけで決まって読みやすくなります。
            driver.nearClip = Logical("0.3");
            driver.farClip = logicalFarClip;
            return driver;
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(
                Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value),
                Is.True);
            return value;
        }

        /// <summary>Logical計算後の空間値をUnity描画空間のfloatへ変換します。</summary>
        private static float RenderDistance(string text)
        {
            Omni.Logical.Scalar logicalDistance = Logical(text);
            Assert.That(logicalDistance.TryToFloat(out float renderDistance), Is.True);
            return renderDistance;
        }

        /// <summary>Logical入力からUnity描画空間の位置を構築します。</summary>
        private static Vector3 RenderPosition(string x, string y, string z)
        {
            return new Vector3(
                RenderDistance(x),
                RenderDistance(y),
                RenderDistance(z));
        }

        /// <summary>カリング行列がNaN/Infinityを含まないことを確認します。</summary>
        private static void AssertFinite(Matrix4x4 matrix)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float value = matrix[row, column];
                    Assert.That(float.IsNaN(value), Is.False, $"[{row}, {column}] がNaNです。");
                    Assert.That(float.IsInfinity(value), Is.False, $"[{row}, {column}] がInfinityです。");
                }
            }
        }
    }
}
