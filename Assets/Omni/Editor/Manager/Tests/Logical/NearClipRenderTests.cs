using Omni.Editor.Manager.Tests;
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Logical
{
    /// <summary>
    /// 論理 Near Clip を<b>実際に描画して</b>ピクセルで検証するテストです。
    /// <para>
    /// スクリーンショットの目視ではなく、対象を出したときと消したときの描画結果の差分
    /// （＝実際に何ピクセル塗られたか）を機械判定します。色空間・ライティング・トーンマップの
    /// 設定に依存しないので、環境が変わっても意味が変わりません。
    /// </para>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>ワープ済みシェーダーを使わずに論理 Near を検証できる理由。</b>
    /// 放射写像は方向を厳密に保存し、距離だけを <c>map()</c> で写します。したがって
    /// 「論理位置 <c>u·d</c> の頂点」は必ず「描画位置 <c>u·map(d)</c>」へ着地します。
    /// テストでは<b>その着地点へ直接</b>素のジオメトリを置きます。頂点シェーダーが計算するのと
    /// 同じ座標をCPUで先に求めて置いているだけなので、ハードウェア Near 平面から見た条件は
    /// ワープ済みジオメトリと完全に同一です。生成マテリアル（gitignore 配下で再生成経路が
    /// 環境依存）に依存せず、モードを問わず同じ手順で検証できます。
    /// </para>
    /// <para>
    /// <b>CPU カリングは意図的に無効化します。</b>プローブの Transform は<b>描画空間</b>に
    /// 置かれますが、Omni のカリング錐台は<b>論理空間</b>で組まれます（near = 論理 N）。
    /// 両者は View Scale (M) の分だけ尺度が違うため、そのままだと「GPU の Near 平面を見たいのに
    /// CPU カリングが先に Renderer ごと落とす」という別の層を測ってしまいます。
    /// このフィクスチャは<b>GPU の Near 平面だけ</b>を対象にし、CPU カリング側は
    /// <c>LogicalNearClipCullingTests</c> が論理空間の Bounds で別途検証します。
    /// </para>
    /// <para>
    /// <c>map()</c> は production と同じ唯一の正本 <see cref="RadialSettings.TryMapDistance"/> を
    /// 使います。テスト側でカーブを書き写すと、production を直したときに静かにズレます。
    /// </para>
    /// <para>
    /// GPU が無い環境（<c>-nographics</c>）では <c>Assert.Ignore</c> します。黙って成功させると
    /// 「実描画で検証した」という主張が嘘になるためです。
    /// </para>
    /// </remarks>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalNearClipRenderTests")]
    public sealed class NearClipRenderTests
    {
        private const int RenderWidth = 320;
        private const int RenderHeight = 180;
        private const float VerticalFov = 60f;
        private const float CameraNear = 0.3f;
        private const float CameraFar = 1000f;
        private const float LinearRadius = 10f;

        /// <summary>可視と判定する最小ピクセル数です。1 ピクセルの偶然を弾きます。</summary>
        private const int MinimumVisiblePixels = 4;

        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<UnityEngine.Object> m_CreatedAssets = new();
        private bool m_StaticsSaved;
        private bool m_WarpEnabledSaved;
        private bool m_DisableCullingSaved;

        [SetUp]
        public void SetUp()
        {
            // 静的フラグの退避は SetUp の最初の文に置きます。NUnit は SetUp が途中で抜けても
            // TearDown を呼ぶため、後ろに書くと既定値 false で「復元」してフラグを潰します。
            // これらは UI を持たずドメインリロードでしか既定へ戻らないので、潰すと
            // Editor が恒久的に壊れます（実際に踏んだ不具合）。
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_DisableCullingSaved = Omni.Logical.OmniCullingDebug.DisableCulling;
            m_StaticsSaved = true;

            RadialGlobalRenderSystem.WarpEnabled = true;
            Omni.Logical.OmniCullingDebug.DisableCulling = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();

            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            for (int i = m_CreatedAssets.Count - 1; i >= 0; i--)
            {
                if (m_CreatedAssets[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(m_CreatedAssets[i]);
                }
            }

            m_CreatedAssets.Clear();

            if (m_StaticsSaved)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
                Omni.Logical.OmniCullingDebug.DisableCulling = m_DisableCullingSaved;
            }
        }

        /// <summary>
        /// 論理 Near の手前・境界・奥にある対象の描画有無を、画面中央で検証します。
        /// </summary>
        [Test]
        public void NearBoundaryAtScreenCenter()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Camera camera = driver.GetComponent<Camera>();
            global::UnityEngine.Vector3 direction = global::UnityEngine.Vector3.forward;

            {
                //完全に手前（N の半分）は描画されない。
                Assert.That(
                    RenderVisiblePixels(camera, settings, direction, Scale(logicalNear, "0.5")),
                    Is.LessThan(MinimumVisiblePixels),
                    "Near より手前の対象が描画されています");
            }
            {
                //N-eps も描画されない（恒等領域なので厳密）。
                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, direction, BelowBoundary(logicalNear)),
                    Is.LessThan(MinimumVisiblePixels),
                    "N-eps の対象が描画されています");
            }
            {
                //N+eps は描画される。
                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, direction, AboveBoundary(logicalNear)),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    "N+eps の対象が描画されていません");
            }
            {
                //完全に奥は当然描画される。
                Assert.That(
                    RenderVisiblePixels(camera, settings, direction, Scale(logicalNear, "4")),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    "Near より奥の対象が描画されていません");
            }
        }

        /// <summary>
        /// 画面中央・上下左右端・四隅のすべてで、論理 Near の境界が同じ位置になることを検証します。
        /// </summary>
        /// <remarks>
        /// これが「画面端や四隅でも同じ論理 Near 平面になること」の直接の検証です。
        /// 球状クリップや中央方向だけで決めた near だと、ここで四隅の結果が中央と食い違います。
        /// </remarks>
        [Test]
        public void NearBoundaryIsIdenticalAcrossTheScreen()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Camera camera = driver.GetComponent<Camera>();

            foreach (global::UnityEngine.Vector3 direction in ScreenSampleDirections(camera))
            {
                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, direction, BelowBoundary(logicalNear)),
                    Is.LessThan(MinimumVisiblePixels),
                    $"方向 {direction}: N-eps が描画されています（境界が画面位置に依存しています）");

                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, direction, AboveBoundary(logicalNear)),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    $"方向 {direction}: N+eps が描画されていません（四隅の過剰クリップ）");
            }
        }

        /// <summary>
        /// 恒等領域を外れた構成でも、四隅で過剰クリップが起きないことを検証します。
        /// </summary>
        /// <remarks>
        /// <b>これが安全 render near の存在理由そのものです。</b>
        /// 中央方向の <c>map(N)</c> をそのままハードウェア near に入れる実装だと、
        /// SmoothLinearLog では四隅の view depth（<c>map(N/cosθ)·cosθ</c>）が <c>map(N)</c> より
        /// 小さいため、本来残るべき四隅のジオメトリが切られます。このテストはその実装で失敗します。
        /// </remarks>
        [Test]
        public void ConservativeNear_DoesNotOverClipCorners()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            foreach (RadialCamera driver in CreateConservativeNearDrivers(logicalNear))
            {
                RadialSettings settings = RadialSettings.FromDriver(driver);
                Camera camera = driver.GetComponent<Camera>();

                foreach (global::UnityEngine.Vector3 direction in ScreenSampleDirections(camera))
                {
                    Assert.That(
                        RenderVisiblePixels(
                            camera, settings, direction, AboveBoundary(logicalNear)),
                        Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                        $"{settings} 方向 {direction}: Near より奥の対象が切られています（過剰クリップ）");
                }

                //過剰クリップしない代わりに過小クリップは許されるが、
                //「N の 1/4」のように明らかに手前の対象までは残してはいけない。
                Assert.That(
                    RenderVisiblePixels(camera, settings, global::UnityEngine.Vector3.forward, Scale(logicalNear, "0.25")),
                    Is.LessThan(MinimumVisiblePixels),
                    $"{settings}: N の 1/4 の対象まで描画されています");
            }
        }

        /// <summary>
        /// Near 平面を横切るメッシュが、Renderer 単位で消えずに部分描画されることを検証します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 比較対象は<b>同じ位置・同じ姿勢の同じメッシュ</b>を、Near をほぼ無効化して描いたものです。
        /// 透視投影のスケールは near に依存しない（fov と aspect だけで決まる）ので、
        /// 画面上の大きさは変わらず、差はクリップだけになります。奥へ動かして比べると
        /// 遠近で小さくなってしまい、部分クリップの検証になりません。
        /// </para>
        /// <para>
        /// ジオメトリは「カメラのすぐ下に敷いた床」です。Near 平面を横切る帯が<b>視野内に残る</b>
        /// 形にする必要があります。カメラ正面の板を傾けただけだと、Near を横切る部分が
        /// 画面の外（視錐台の側面より外側）へ出てしまい、クリップしてもしなくても
        /// 同じ絵になります（実際にそれで検出できませんでした）。床なら手前ほど画面下端へ寄り、
        /// Near で切られた分がそのまま画面下の帯として消えます。
        /// </para>
        /// </remarks>
        [Test]
        public void MeshCrossingTheNearPlaneIsPartiallyDrawn()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            Camera camera = driver.GetComponent<Camera>();

            // カメラの 0.1 下に敷いた床。z = -3 〜 9 に伸びるので Near 平面（描画空間 0.3）を跨ぎます。
            GameObject crossing = CreateQuad("Crossing", size: 12f);
            crossing.transform.position = new global::UnityEngine.Vector3(0f, -0.1f, 3f);
            crossing.transform.rotation = global::UnityEngine.Quaternion.Euler(90f, 0f, 0f);

            int clippedPixels = CountVisiblePixels(camera, crossing);

            // Near をほぼ無効化した参照描画。恒等領域なので投影行列の near は
            // Camera の値をそのまま使う経路で、ここを下げると本実装の near も一緒に下がります。
            camera.nearClipPlane = 0.001f;
            int unclippedPixels = CountVisiblePixels(camera, crossing);

            Assert.That(
                unclippedPixels,
                Is.GreaterThan(MinimumVisiblePixels),
                "参照描画が成立していません（テストの前提が壊れています）");
            Assert.That(
                clippedPixels,
                Is.GreaterThan(MinimumVisiblePixels),
                "Near を横切るメッシュが丸ごと消えています（Renderer 単位で消してはいけません）");
            Assert.That(
                clippedPixels,
                Is.LessThan(unclippedPixels),
                "Near を横切るメッシュが一切クリップされていません");
        }

        /// <summary>
        /// 平行投影でも論理 Near の境界が成立し、画面全体で同じ位置になることを検証します。
        /// </summary>
        /// <remarks>
        /// 平行投影は恒等ワープなので描画座標＝論理座標です。写像を通さず直接置きます。
        /// </remarks>
        [Test]
        public void OrthographicNearBoundary()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            Camera camera = driver.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 1f;

            foreach (float lateral in new[] { 0f, 0.9f })
            {
                var offset = new global::UnityEngine.Vector3(
                    lateral * camera.orthographicSize * camera.aspect,
                    lateral * camera.orthographicSize,
                    0f);

                GameObject quad = CreateQuad("OrthoProbe", size: 0.15f);
                quad.transform.position =
                    offset + new global::UnityEngine.Vector3(0f, 0f, RenderDistance(BelowBoundary(logicalNear)));
                Assert.That(
                    CountVisiblePixels(camera, quad),
                    Is.LessThan(MinimumVisiblePixels),
                    $"lateral={lateral}: N-eps が描画されています");

                quad.transform.position =
                    offset + new global::UnityEngine.Vector3(0f, 0f, RenderDistance(AboveBoundary(logicalNear)));
                Assert.That(
                    CountVisiblePixels(camera, quad),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    $"lateral={lateral}: N+eps が描画されていません");

                UnityEngine.Object.DestroyImmediate(quad);
                m_CreatedObjects.Remove(quad);
            }
        }

        /// <summary>
        /// カメラを回転・移動しても、論理 Near 平面がカメラに追従することを検証します。
        /// </summary>
        [Test]
        public void NearPlaneFollowsCameraRotationAndTranslation()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Camera camera = driver.GetComponent<Camera>();

            var poses = new[]
            {
                (position: new global::UnityEngine.Vector3(0f, 0f, 0f), rotation: global::UnityEngine.Quaternion.Euler(0f, 37f, 0f)),
                (position: new global::UnityEngine.Vector3(12f, -3f, 5f), rotation: global::UnityEngine.Quaternion.Euler(21f, -110f, 15f)),
            };

            foreach ((global::UnityEngine.Vector3 position, global::UnityEngine.Quaternion rotation) in poses)
            {
                camera.transform.SetPositionAndRotation(position, rotation);

                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward, BelowBoundary(logicalNear)),
                    Is.LessThan(MinimumVisiblePixels),
                    $"pose {position}/{rotation.eulerAngles}: N-eps が描画されています");
                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward, AboveBoundary(logicalNear)),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    $"pose {position}/{rotation.eulerAngles}: N+eps が描画されていません");
            }
        }

        /// <summary>
        /// 対象を回転・拡縮しても境界の意味が変わらないことを検証します。
        /// </summary>
        [Test]
        public void TargetRotationAndScaleDoNotMoveTheBoundary()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Camera camera = driver.GetComponent<Camera>();

            void RotateAndScale(global::UnityEngine.Transform probe)
            {
                probe.localRotation = global::UnityEngine.Quaternion.Euler(23f, 41f, 67f);
                probe.localScale = new global::UnityEngine.Vector3(0.5f, 2f, 1.3f);
            }

            Assert.That(
                RenderVisiblePixels(
                    camera, settings, global::UnityEngine.Vector3.forward, Scale(logicalNear, "0.3"), RotateAndScale),
                Is.LessThan(MinimumVisiblePixels),
                "回転・拡縮した対象が Near より手前で描画されています");

            Assert.That(
                RenderVisiblePixels(
                    camera, settings, global::UnityEngine.Vector3.forward, Scale(logicalNear, "3"), RotateAndScale),
                Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                "回転・拡縮した対象が Near より奥で描画されていません");
        }

        /// <summary>
        /// 同一フレーム内で、異なる論理 Near を持つ 2 台のカメラがそれぞれの境界で描くことを検証します。
        /// </summary>
        /// <remarks>
        /// 同じ<b>論理</b>距離 1.0 m の点を 2 台から見ます。Near=0.2 のカメラでは奥、
        /// Near=2.0 のカメラでは手前なので、可視・不可視が分かれなければなりません。
        /// </remarks>
        [Test]
        public void TwoCamerasUseDifferentNearInTheSameFrame()
        {
            RequireGraphicsDevice();

            RadialCamera nearDriver = CreateDriver(
                Logical("0.2"), LinearRadius, RadialMode.ThresholdLinearLog);
            RadialCamera farDriver = CreateDriver(
                Logical("2"), LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings nearSettings = RadialSettings.FromDriver(nearDriver);
            RadialSettings farSettings = RadialSettings.FromDriver(farDriver);
            Camera nearCamera = nearDriver.GetComponent<Camera>();
            Camera farCamera = farDriver.GetComponent<Camera>();
            Omni.Logical.Scalar sharedDepth = Omni.Logical.Scalar.One;

            Assert.That(
                RenderVisiblePixels(nearCamera, nearSettings, global::UnityEngine.Vector3.forward, sharedDepth),
                Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                "Near=0.2 のカメラから論理 1.0m の対象が見えていません");
            Assert.That(
                RenderVisiblePixels(farCamera, farSettings, global::UnityEngine.Vector3.forward, sharedDepth),
                Is.LessThan(MinimumVisiblePixels),
                "Near=2.0 のカメラから論理 1.0m の対象が見えています（設定が漏れています）");

            // 逆順でもう一度描いて、描画順による漏れが無いことを固定します。
            Assert.That(
                RenderVisiblePixels(farCamera, farSettings, global::UnityEngine.Vector3.forward, sharedDepth),
                Is.LessThan(MinimumVisiblePixels));
            Assert.That(
                RenderVisiblePixels(nearCamera, nearSettings, global::UnityEngine.Vector3.forward, sharedDepth),
                Is.GreaterThanOrEqualTo(MinimumVisiblePixels));
        }

        /// <summary>
        /// ナノスケールの論理 Near でも、境界が実際の描画で成立することを検証します。
        /// </summary>
        /// <remarks>
        /// View Scale (M) は <c>Camera.nearClipPlane / N</c> なので、N=1nm なら M=3e8 です。
        /// 論理 1nm の点は描画空間の 0.3 へ写り、深度精度は <c>far/near</c> が跳ね上がらないまま
        /// 保たれます。ここでは 1um・100nm・10nm・1nm の 4 段で境界を確認します。
        /// </remarks>
        [Test]
        public void NanometerScaleNearBoundary()
        {
            RequireGraphicsDevice();

            foreach (string logicalNearText in new[] { "1e-6", "1e-7", "1e-8", "1e-9" })
            {
                Omni.Logical.Scalar logicalNear = Logical(logicalNearText);
                RadialCamera driver =
                    CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
                RadialSettings settings = RadialSettings.FromDriver(driver);
                Camera camera = driver.GetComponent<Camera>();

                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward, BelowBoundary(logicalNear)),
                    Is.LessThan(MinimumVisiblePixels),
                    $"N={logicalNearText}: N-eps が描画されています");
                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward, AboveBoundary(logicalNear)),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    $"N={logicalNearText}: N+eps が描画されていません");

                //四隅でも同じ境界であること（ナノでも画面端の扱いが変わらないことの確認）。
                foreach (global::UnityEngine.Vector3 direction in ScreenSampleDirections(camera))
                {
                    Assert.That(
                        RenderVisiblePixels(
                            camera, settings, direction, AboveBoundary(logicalNear)),
                        Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                        $"N={logicalNearText} 方向 {direction}: N+eps が描画されていません");
                }
            }
        }

        /// <summary>
        /// Alpha Clipping / Transparent のマテリアルでも同じ境界になることを検証します。
        /// </summary>
        /// <remarks>
        /// 論理 Near は幾何クリップなので、マテリアルのブレンド設定や
        /// <c>_ALPHATEST_ON</c> とは直交します。ここではそれを実描画で固定します。
        /// </remarks>
        [Test]
        public void AlphaClippingAndTransparentUseTheSameBoundary()
        {
            RequireGraphicsDevice();

            Omni.Logical.Scalar logicalNear = Logical("0.5");
            RadialCamera driver = CreateDriver(logicalNear, LinearRadius, RadialMode.ThresholdLinearLog);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Camera camera = driver.GetComponent<Camera>();

            foreach (bool transparent in new[] { false, true })
            {
                void ConfigureSurface(global::UnityEngine.Transform probe)
                {
                    Material material = probe.GetComponent<MeshRenderer>().sharedMaterial;
                    if (transparent)
                    {
                        ConfigureTransparent(material);
                    }
                    else
                    {
                        ConfigureAlphaClipping(material);
                    }
                }

                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward,
                        BelowBoundary(logicalNear), ConfigureSurface),
                    Is.LessThan(MinimumVisiblePixels),
                    $"transparent={transparent}: N-eps が描画されています");

                Assert.That(
                    RenderVisiblePixels(
                        camera, settings, global::UnityEngine.Vector3.forward,
                        AboveBoundary(logicalNear), ConfigureSurface),
                    Is.GreaterThanOrEqualTo(MinimumVisiblePixels),
                    $"transparent={transparent}: N+eps が描画されていません");
            }
        }

        /// <summary>
        /// 描画後にカメラの投影行列と <c>forceRenderingOff</c> が残らないことを検証します。
        /// </summary>
        [Test]
        public void NoResidualStateAfterRendering()
        {
            RequireGraphicsDevice();

            RadialCamera driver = CreateDriver(
                Logical("0.5"), 0.05f, RadialMode.ThresholdLinearLog);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 standardProjection = camera.projectionMatrix;

            GameObject quad = CreateQuad("Residue", size: 0.3f);
            quad.transform.position = new global::UnityEngine.Vector3(0f, 0f, 2f);
            CountVisiblePixels(camera, quad);

            RadialGlobalRenderSystem.RestoreAllCameraOverrides();

            Assert.That(camera.projectionMatrix, Is.EqualTo(standardProjection));
            Assert.That(
                quad.GetComponent<MeshRenderer>().forceRenderingOff,
                Is.False,
                "forceRenderingOff が残留しています");
        }

        /// <summary>
        /// 指定した<b>論理 view depth</b>（<c>dot(P-C,F)</c>）を持つ点の描画位置へ小さな板を置き、
        /// 描画されたピクセル数を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 判定は放射距離ではなく前方成分なので、方向 <c>u</c>（前方となす角 θ）で
        /// 論理 view depth を <paramref name="logicalViewDepth"/> にするには、論理距離を
        /// <c>d = logicalViewDepth / cosθ</c> にする必要があります。ここを放射距離で置くと
        /// 「球状クリップを前提にしたテスト」になり、平面であることを検証できません。
        /// </para>
        /// <para>
        /// 板はカメラと同じ回転にするので、板の全頂点が同じ view depth を持ちます
        /// （＝ Near 平面に対して全か無かで判定され、境界の位置を鋭く測れます）。
        /// </para>
        /// </remarks>
        private int RenderVisiblePixels(
            Camera camera, in RadialSettings settings, global::UnityEngine.Vector3 localDirection,
            in Omni.Logical.Scalar logicalViewDepth, Action<global::UnityEngine.Transform> configure = null)
        {
            global::UnityEngine.Vector3 normalizedLocal = localDirection.normalized;
            float cosAngle = normalizedLocal.z;
            Assert.That(cosAngle, Is.GreaterThan(0f), "前方半空間の方向を指定してください");

            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(cosAngle, out Omni.Logical.Scalar logicalCosAngle),
                Is.True,
                $"方向余弦 {cosAngle} をLogicalScalarへ変換できません");
            Assert.That(
                Omni.Logical.Scalar.TryDivide(
                    logicalViewDepth, logicalCosAngle, out Omni.Logical.Scalar logicalDistance),
                Is.True,
                $"方向余弦 {cosAngle} から論理距離を構築できません");
            Assert.That(
                settings.TryMapDistance(logicalDistance, out float mappedDistance),
                Is.True,
                $"論理距離 {logicalDistance} を写像できません");

            global::UnityEngine.Vector3 direction = camera.transform.TransformDirection(normalizedLocal);
            global::UnityEngine.Vector3 renderPosition = camera.transform.position + (direction * mappedDistance);

            // 板の大きさは、写像後の距離に比例させて画面上でおおよそ一定の見かけにします
            // （ナノスケールでも数ピクセル以上を確保するため）。
            float probeSize = mappedDistance * 0.08f;
            GameObject quad = CreateQuad("Probe", probeSize);
            quad.transform.position = renderPosition;
            quad.transform.rotation = camera.transform.rotation;
            configure?.Invoke(quad.transform);

            try
            {
                return CountVisiblePixels(camera, quad);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(quad);
                m_CreatedObjects.Remove(quad);
            }
        }

        /// <summary>
        /// 対象を出したときと消したときの描画結果を比べ、異なるピクセル数を返します。
        /// </summary>
        /// <remarks>
        /// 差分で数えるのが要点です。背景色・ライティング・色空間・トーンマップの設定に
        /// 一切依存せず、「そこに何かが描かれたか」だけを見ます。
        /// </remarks>
        private int CountVisiblePixels(Camera camera, GameObject target)
        {
            RenderTexture renderTexture = RenderTexture.GetTemporary(
                RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGB32);
            var withTarget = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGBA32, false);
            var withoutTarget = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            bool previousActiveState = target.activeSelf;

            try
            {
                camera.targetTexture = renderTexture;

                target.SetActive(true);
                RadialGlobalRenderSystem.MarkDirty();
                Capture(camera, renderTexture, withTarget);

                target.SetActive(false);
                RadialGlobalRenderSystem.MarkDirty();
                Capture(camera, renderTexture, withoutTarget);

                Color32[] a = withTarget.GetPixels32();
                Color32[] b = withoutTarget.GetPixels32();
                int different = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b)
                    {
                        different++;
                    }
                }

                return different;
            }
            finally
            {
                target.SetActive(previousActiveState);
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(withTarget);
                UnityEngine.Object.DestroyImmediate(withoutTarget);
                RenderTexture.ReleaseTemporary(renderTexture);
            }
        }

        private static void Capture(Camera camera, RenderTexture renderTexture, Texture2D destination)
        {
            camera.Render();
            RenderTexture.active = renderTexture;
            destination.ReadPixels(new Rect(0f, 0f, RenderWidth, RenderHeight), 0, 0);
            destination.Apply();
        }

        /// <summary>画面中央・上下左右端・四隅に対応する、カメラローカルの方向です。</summary>
        private static IEnumerable<global::UnityEngine.Vector3> ScreenSampleDirections(Camera camera)
        {
            float tangentVertical = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tangentHorizontal = tangentVertical * camera.aspect;

            // 端ちょうどだと板が画面外へはみ出して数えられないので、内側へ寄せます。
            // 板の見かけの半角（約2.3度）より広い余白が残る値にしています。
            const float inset = 0.8f;
            float[] offsets = { -inset, 0f, inset };
            foreach (float y in offsets)
            {
                foreach (float x in offsets)
                {
                    yield return new global::UnityEngine.Vector3(x * tangentHorizontal, y * tangentVertical, 1f).normalized;
                }
            }
        }

        private static void RequireGraphicsDevice()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore(
                    "GPU が無い環境（-nographics）では実描画テストを実行できません。" +
                    "GPU 付きで再実行してください。");
            }
        }

        private RadialCamera CreateDriver(
            in Omni.Logical.Scalar logicalNear, float linearRadius, RadialMode mode)
        {
            var gameObject = new GameObject("LogicalNearClipRenderTests Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = global::UnityEngine.Vector3.zero;
            gameObject.transform.rotation = global::UnityEngine.Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = VerticalFov;
            camera.aspect = (float)RenderWidth / RenderHeight;
            camera.nearClipPlane = CameraNear;
            camera.farClipPlane = CameraFar;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.cullingMask = ~0;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = mode;
            driver.autoRadialScale = mode == RadialMode.ThresholdLinearLog;
            driver.octaveStep = 1f;
            driver.linearRadius = linearRadius;
            driver.nearClip = logicalNear;
            driver.farClip = RadialCamera.DefaultFarClip;
            return driver;
        }

        /// <summary>恒等領域に収まらない 2 種類の構成（原因が別経路）です。</summary>
        private IEnumerable<RadialCamera> CreateConservativeNearDrivers(
            Omni.Logical.Scalar logicalNear)
        {
            yield return CreateDriver(logicalNear, LinearRadius, RadialMode.SmoothLinearLog);
            yield return CreateDriver(logicalNear, 0.05f, RadialMode.ThresholdLinearLog);
        }

        /// <summary>文字列表現から空間値を丸めずに構築します。</summary>
        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(
                Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value),
                Is.True,
                $"LogicalScalarへ変換できません: {text}");
            return value;
        }

        /// <summary>論理距離へ指定倍率をLogical演算で適用します。</summary>
        private static Omni.Logical.Scalar Scale(in Omni.Logical.Scalar value, string factorText)
        {
            Omni.Logical.Scalar factor = Logical(factorText);
            Assert.That(
                Omni.Logical.Scalar.TryMultiply(value, factor, out Omni.Logical.Scalar scaled),
                Is.True,
                $"LogicalScalarの乗算に失敗しました: {value} * {factorText}");
            return scaled;
        }

        /// <summary>論理境界より相対0.1%だけ手前の値を返します。</summary>
        private static Omni.Logical.Scalar BelowBoundary(in Omni.Logical.Scalar boundary)
        {
            Omni.Logical.Scalar delta = Scale(boundary, "0.001");
            if (delta < Omni.Logical.Precision.CurrentResolution)
            {
                delta = Omni.Logical.Precision.CurrentResolution;
            }
            Assert.That(
                Omni.Logical.Scalar.TrySubtract(boundary, delta, out Omni.Logical.Scalar below),
                Is.True);
            return below;
        }

        /// <summary>論理境界より相対0.1%だけ奥の値を返します。</summary>
        private static Omni.Logical.Scalar AboveBoundary(in Omni.Logical.Scalar boundary)
        {
            Omni.Logical.Scalar delta = Scale(boundary, "0.001");
            if (delta < Omni.Logical.Precision.CurrentResolution)
            {
                delta = Omni.Logical.Precision.CurrentResolution;
            }
            Assert.That(
                Omni.Logical.Scalar.TryAdd(boundary, delta, out Omni.Logical.Scalar above),
                Is.True);
            return above;
        }

        /// <summary>Logical計算を終えた値を描画空間floatへ変換します。</summary>
        private static float RenderDistance(in Omni.Logical.Scalar logicalDistance)
        {
            Assert.That(logicalDistance.TryToFloat(out float renderDistance), Is.True);
            return renderDistance;
        }

        private GameObject CreateQuad(string name, float size)
        {
            var gameObject = new GameObject(name);
            m_CreatedObjects.Add(gameObject);

            var mesh = new Mesh { name = name + " Mesh" };
            m_CreatedAssets.Add(mesh);
            float half = size * 0.5f;
            mesh.vertices = new[]
            {
                new global::UnityEngine.Vector3(-half, -half, 0f),
                new global::UnityEngine.Vector3(-half, half, 0f),
                new global::UnityEngine.Vector3(half, half, 0f),
                new global::UnityEngine.Vector3(half, -half, 0f),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();

            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = CreateUnlitMaterial();
            return gameObject;
        }

        private Material CreateUnlitMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null, "URP Unlit シェーダーが見つかりません");

            var material = new Material(shader) { name = "LogicalNearClipRenderTests Unlit" };
            m_CreatedAssets.Add(material);
            material.SetColor("_BaseColor", Color.white);

            // 板の表裏を気にせず数えられるよう、カリングを切ります。
            material.SetFloat("_Cull", (float)CullMode.Off);
            return material;
        }

        private static void ConfigureAlphaClipping(Material material)
        {
            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", 0.1f);
            material.EnableKeyword("_ALPHATEST_ON");
        }

        private static void ConfigureTransparent(Material material)
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.75f));
        }
    }
}
