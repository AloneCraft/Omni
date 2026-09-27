using Omni.Editor.Manager.Tests;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 論理 Near Clip のカメラ単位状態が、混ざらず・残らないことのテストです。
    /// <para>
    /// 固定したいのは次の 4 点です。
    /// <list type="number">
    /// <item>同一フレームで複数カメラが<b>それぞれ異なる</b>論理 Near を使えること。</item>
    /// <item>恒等領域では投影行列を<b>上書きしない</b>こと（既存シーンの絵を動かさない）。</item>
    /// <item>描画が終わったら投影行列が<b>必ず</b>元へ戻ること。</item>
    /// <item>Perspective / Orthographic の切り替えで状態が残らないこと。</item>
    /// </list>
    /// </para>
    /// </summary>
    /// <remarks>
    /// <see cref="RadialGlobalRenderSystem.WarpEnabled"/> のような静的フラグは UI を持たず
    /// ドメインリロードでしか既定へ戻らないため、退避は <c>SetUp</c> の<b>最初の文</b>に置き、
    /// 「退避できたか」のフラグで復元をガードします（NUnit は SetUp が途中で抜けても
    /// TearDown を呼ぶため、後ろに書くと既定値 false で復元してフラグを潰します）。
    /// </remarks>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalNearClipCameraStateTests")]
    public sealed class NearClipCameraStateTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private bool m_WarpEnabledSaved;
        private bool m_HasWarpEnabled;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;
        private System.Func<Camera, float> m_AdditionalFarProvider;
        private System.Action<Camera, Matrix4x4, float, float> m_EffectiveProjectionSink;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
            m_AdditionalFarProvider =
                RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider;
            m_EffectiveProjectionSink = RadialGlobalRenderSystem.EffectiveProjectionSink;
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_HasWarpEnabled = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewContextProvider = m_ContextProvider;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                m_AdditionalFarProvider;
            RadialGlobalRenderSystem.EffectiveProjectionSink = m_EffectiveProjectionSink;
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();

            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            if (m_HasWarpEnabled)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
            }
        }

        [Test]
        public void ApplyForCamera()
        {
            {
                //恒等領域では投影行列を上書きしないことのテスト。
                //既定構成（ThresholdLinearLog・R=10・near 0.3）はここに入る。
                //解析的に safeRenderNear == Camera.nearClipPlane なので、計算値の 1〜2ulp の
                //ずれで毎フレーム投影行列を差し替えると、既存シーンの絵に理由のない差分が入る。
                RadialCamera driver = CreateDriver(
                    logicalNear: Logical("0.03"), linearRadius: 10f);
                Camera camera = driver.GetComponent<Camera>();

                RadialGlobalRenderSystem.ApplyForCamera(camera);

                // 行列そのものではなく near を取り出して比べます。far は非Radialコンテンツの
                // 実距離に応じて拡張され得る（既存機能）ので、行列全体の一致を要求すると
                // シーンの中身に左右される脆いテストになります。ここで固定したいのは
                // 「恒等領域では near が Camera の値から動かない」ことだけです。
                Assert.That(
                    ExtractPerspectiveNear(camera.projectionMatrix),
                    Is.EqualTo(camera.nearClipPlane).Within(camera.nearClipPlane * 1.0e-6f));
                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip record),
                    Is.True);
                Assert.That(record.Resolved, Is.True);
                Assert.That(record.HardwarePlaneMatches, Is.True);
                Assert.That(record.Near, Is.EqualTo(Logical("0.03")));
                Assert.That(record.RenderNear, Is.EqualTo(camera.nearClipPlane));
                Assert.That(record.CenterUnderClipRatio, Is.EqualTo(0f));
            }
            {
                //恒等領域を外れると安全 near へ差し替えることのテスト。
                //SmoothLinearLog は原点でも傾きが 1/ln2 なので、論理 Near の像は
                //Camera Near より奥にある。＝変更前は設定より手前まで描いていた。
                RadialCamera driver = CreateDriver(
                    logicalNear: Logical("0.3"), linearRadius: 10f);
                driver.mode = RadialMode.SmoothLinearLog;
                driver.autoRadialScale = false;
                driver.octaveStep = 1f;
                Camera camera = driver.GetComponent<Camera>();
                float originalNear = camera.nearClipPlane;

                RadialGlobalRenderSystem.ApplyForCamera(camera);

                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip record),
                    Is.True);
                Assert.That(record.Resolved, Is.True);
                Assert.That(record.HardwarePlaneMatches, Is.False);
                Assert.That(record.RenderNear, Is.GreaterThan(originalNear));
                Assert.That(
                    camera.nearClipPlane,
                    Is.EqualTo(record.RenderNear),
                    "投影上書き中はCameraのnearプロパティもGPU投影と同期する必要があります");
                Assert.That(
                    record.CenterUnderClipRatio,
                    Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
            }
        }

        [Test]
        public void SceneViewSynchronizesAndRestoresProjectionClipPlanes()
        {
            RadialCamera driver = CreateDriver(logicalNear: Omni.Logical.Scalar.One, linearRadius: 10f);
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            Camera camera = driver.GetComponent<Camera>();
            Omni.Logical.Scalar.TryFromFloat(0f, out Omni.Logical.Scalar pivotValue);
            var context = new Omni.Logical.SceneViewRenderContext(
                new Omni.Logical.Position3(new Omni.Logical.Vector3(pivotValue, pivotValue, pivotValue)),
                global::UnityEngine.Vector3.zero,
                false);
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => context;
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Owner(driver);
            float originalNear = camera.nearClipPlane;
            float originalFar = camera.farClipPlane;
            Matrix4x4 originalProjection = camera.projectionMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(camera.nearClipPlane, Is.GreaterThan(originalNear));
            Assert.That(camera.farClipPlane, Is.GreaterThanOrEqualTo(originalFar));
            Assert.That(camera.TryGetCullingParameters(false, out _), Is.True);

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(camera.nearClipPlane, Is.EqualTo(originalNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(originalFar));
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.True);
        }

        /// <summary>
        /// Scene View描画後は自動投影の所有権をUnityへ戻し、ウィンドウの縦横比変更へ追従させます。
        /// </summary>
        /// <remarks>
        /// 元行列を<see cref="Camera.projectionMatrix"/>へ代入して復元するとcustom projectionが
        /// 固定されます。その後Scene Viewのdock幅や高さが変わると、軸ギズモを含む画面全体が
        /// 古いaspectのまま縦長・横長になります。
        /// </remarks>
        [Test]
        public void SceneViewRestore_KeepsAutomaticProjectionResponsiveToAspectChanges()
        {
            RadialCamera driver = CreateDriver(logicalNear: Omni.Logical.Scalar.One, linearRadius: 10f);
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            Camera camera = driver.GetComponent<Camera>();
            camera.cameraType = CameraType.SceneView;
            camera.aspect = 1f;
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Owner(driver);

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            camera.aspect = 2f;

            Matrix4x4 expected = Matrix4x4.Perspective(
                camera.fieldOfView,
                camera.aspect,
                camera.nearClipPlane,
                camera.farClipPlane);
            Assert.That(
                MatricesAreApproximatelyEqual(camera.projectionMatrix, expected),
                Is.True,
                "復元後のCameraは新しいScene View aspectから投影行列を再計算する必要があります");
        }

        /// <summary>
        /// 同一フレームで 3 台のカメラが別々の論理 Near を使い、互いに漏れないことのテストです。
        /// </summary>
        /// <remarks>
        /// 状態はすべて <c>Dictionary&lt;Camera, ...&gt;</c> か <c>Camera.projectionMatrix</c>
        /// （非シリアライズのカメラ単位ランタイムプロパティ）に閉じているので、
        /// 前のカメラの値が次のカメラへ残ってはいけません。
        /// </remarks>
        [Test]
        public void MultipleCamerasKeepIndependentNear()
        {
            Omni.Logical.Scalar nanoNear = Logical("1e-9");
            Omni.Logical.Scalar microNear = Logical("1e-6");
            Omni.Logical.Scalar metersNear = Omni.Logical.Scalar.One;
            RadialCamera nano = CreateDriver(logicalNear: nanoNear, linearRadius: 10f);
            RadialCamera micro = CreateDriver(logicalNear: microNear, linearRadius: 10f);
            RadialCamera meters = CreateDriver(logicalNear: metersNear, linearRadius: 10f);

            // 同一フレーム内で順に描画されるのと同じ順序で適用します。
            RadialGlobalRenderSystem.ApplyForCamera(nano.GetComponent<Camera>());
            RadialGlobalRenderSystem.ApplyForCamera(micro.GetComponent<Camera>());
            RadialGlobalRenderSystem.ApplyForCamera(meters.GetComponent<Camera>());

            AssertRecordedNear(nano, nanoNear);
            AssertRecordedNear(micro, microNear);
            AssertRecordedNear(meters, metersNear);
        }

        /// <summary>
        /// カリング行列も同一フレームでカメラごとに独立であることのテストです。
        /// </summary>
        [Test]
        public void MultipleCamerasKeepIndependentCullingNear()
        {
            Omni.Logical.Scalar nanoNearValue = Logical("1e-9");
            Omni.Logical.Scalar metersNearValue = Omni.Logical.Scalar.One;
            RadialCamera nano = CreateDriver(
                logicalNear: nanoNearValue, linearRadius: 10f);
            RadialCamera meters = CreateDriver(
                logicalNear: metersNearValue, linearRadius: 10f);

            RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                nano.GetComponent<Camera>(), nano, out float nanoNear, out float _, out bool _);
            RadialGlobalRenderSystem.BuildRadialCullingMatrix(
                meters.GetComponent<Camera>(), meters,
                out float metersNear, out float _, out bool _);

            Assert.That(nanoNear, Is.EqualTo(RenderDistance(nanoNearValue)));
            Assert.That(metersNear, Is.EqualTo(RenderDistance(metersNearValue)));
        }

        /// <summary>
        /// 上書きした投影行列とカリング行列が必ず元へ戻ることのテストです。
        /// </summary>
        /// <remarks>
        /// 戻し忘れると、次のフレームで別の設定に切り替えても古い near が居座り続けます。
        /// Domain Reload / Assembly Reload / Scene View の破棄でも同じ経路
        /// （<see cref="RadialGlobalRenderSystem.RestoreAllCameraOverrides"/>）が呼ばれます。
        /// </remarks>
        [Test]
        public void RestoreAllCameraOverrides()
        {
            // 恒等領域を外して、確実に投影行列が上書きされる状態を作ります。
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 standardProjection = camera.projectionMatrix;
            Matrix4x4 standardCulling = camera.cullingMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(
                camera.projectionMatrix,
                Is.Not.EqualTo(standardProjection),
                "この構成では安全 near への差し替えが起きるはずです");

            RadialGlobalRenderSystem.RestoreAllCameraOverrides();

            Assert.That(camera.projectionMatrix, Is.EqualTo(standardProjection));
            Assert.That(camera.cullingMatrix, Is.EqualTo(standardCulling));
        }

        /// <summary>
        /// Gameカメラの描画終了後にも、Radial用投影行列を残さないことをテストします。
        /// </summary>
        /// <remarks>
        /// 再生中のGame Viewは描画直後にGUI・Input Systemのマウス処理が走り、
        /// Camera.farClipPlaneとprojectionMatrixを同じフレーム内で参照します。復元を
        /// Scene Viewだけに限定すると、Game Viewの画面端レイ生成で警告が発生します。
        /// </remarks>
        [Test]
        public void EndCameraRendering_RestoresGameCameraProjection()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            float standardNear = camera.nearClipPlane;
            float standardFar = camera.farClipPlane;
            Matrix4x4 standardProjection = camera.projectionMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(camera.projectionMatrix, Is.Not.EqualTo(standardProjection));
            Assert.That(
                TryGetNearClip(camera, out Omni.Logical.OmniNearClip applied),
                Is.True);
            Assert.That(applied.Resolved, Is.True);
            Assert.That(
                camera.nearClipPlane,
                Is.EqualTo(applied.RenderNear),
                "描画中はmapped nearとCameraプロパティを一致させます");
            Assert.That(camera.nearClipPlane, Is.Not.EqualTo(standardNear));
            Assert.That(camera.farClipPlane, Is.GreaterThanOrEqualTo(standardFar));
            Matrix4x4 synchronizedProjection = Matrix4x4.Perspective(
                camera.fieldOfView,
                camera.aspect,
                camera.nearClipPlane,
                camera.farClipPlane);
            Assert.That(
                MatricesAreApproximatelyEqual(camera.projectionMatrix, synchronizedProjection),
                Is.True,
                "描画中のGPU投影は同期済みnear/farプロパティと一致する必要があります");

            InvokeEndCameraRendering(camera);

            Assert.That(camera.nearClipPlane, Is.EqualTo(standardNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(standardFar));
            Assert.That(camera.projectionMatrix, Is.EqualTo(standardProjection));
        }

        [Test]
        public void EndCameraRendering_PublishesAppliedProjectionBeforeRestoringCamera()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 standardProjection = camera.projectionMatrix;
            float standardNear = camera.nearClipPlane;
            float standardFar = camera.farClipPlane;

            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                _ => 5000.0f;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Matrix4x4 appliedProjection = camera.projectionMatrix;
            float appliedNear = camera.nearClipPlane;
            float appliedFar = camera.farClipPlane;
            Assert.That(appliedFar, Is.GreaterThanOrEqualTo(5000.0f));

            int calls = 0;
            RadialGlobalRenderSystem.EffectiveProjectionSink =
                (publishedCamera, projection, nearClip, farClip) =>
                {
                    calls++;
                    Assert.That(publishedCamera, Is.SameAs(camera));
                    Assert.That(projection, Is.EqualTo(appliedProjection));
                    Assert.That(nearClip, Is.EqualTo(appliedNear));
                    Assert.That(farClip, Is.EqualTo(appliedFar));
                    Assert.That(camera.projectionMatrix, Is.EqualTo(appliedProjection),
                        "sinkはCamera復元前の確定投影を観測する必要があります");
                };

            InvokeEndCameraRendering(camera);

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(camera.projectionMatrix, Is.EqualTo(standardProjection));
            Assert.That(camera.nearClipPlane, Is.EqualTo(standardNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(standardFar));
        }

        /// <summary>
        /// 自動投影のGame Cameraは描画中・復元後ともFOV/aspect変更へ追従し、
        /// 明示行列モードへ変換されてはいけません。
        /// </summary>
        [Test]
        public void SynchronizedGameCamera_KeepsAutomaticProjectionOwnership()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            camera.ResetProjectionMatrix();

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            float appliedNear=camera.nearClipPlane;
            float appliedFar=camera.farClipPlane;
            camera.fieldOfView=47f;
            Matrix4x4 expectedDuringRender=Matrix4x4.Perspective(
                camera.fieldOfView,camera.aspect,appliedNear,appliedFar);
            Assert.That(
                MatricesAreApproximatelyEqual(camera.projectionMatrix,expectedDuringRender),
                Is.True,
                "描画中の自動Game Cameraが明示projectionへ固定されています");
            Assert.That(camera.TryGetCullingParameters(false,out _),Is.True);

            InvokeEndCameraRendering(camera);
            camera.fieldOfView=55f;
            Matrix4x4 expectedAfterRestore=Matrix4x4.Perspective(
                camera.fieldOfView,camera.aspect,camera.nearClipPlane,camera.farClipPlane);
            Assert.That(
                MatricesAreApproximatelyEqual(camera.projectionMatrix,expectedAfterRestore),
                Is.True,
                "復元後の自動Game CameraがFOV変更へ追従しません");
        }

        /// <summary>外部所有のcustom projectionは自動投影へ変換せず、行列を厳密に復元します。</summary>
        [Test]
        public void SynchronizedGameCamera_RestoresExternalCustomProjection()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 custom=Matrix4x4.Perspective(
                camera.fieldOfView,camera.aspect,camera.nearClipPlane,camera.farClipPlane);
            custom.m02=0.125f;
            camera.projectionMatrix=custom;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            InvokeEndCameraRendering(camera);

            Assert.That(camera.projectionMatrix,Is.EqualTo(custom));
            camera.fieldOfView=45f;
            Assert.That(
                camera.projectionMatrix,Is.EqualTo(custom),
                "外部custom projectionの所有権をUnity自動投影へ変えてはいけません");
        }

        /// <summary>
        /// Perspective と Orthographic を切り替えても状態が残らないことのテストです。
        /// </summary>
        /// <remarks>
        /// 平行投影では放射ワープが恒等になるため、透視用の far 拡張や安全 near を
        /// 持ち越してはいけません。過去に「Orthographic 時の forceRenderingOff 解除漏れ」で
        /// 対象が消えたままになる不具合があったため、切り替え往復を明示的に固定します。
        /// </remarks>
        [Test]
        public void PerspectiveAndOrthographicSwitch()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();

            {
                //透視では安全 near への差し替えが起きる。
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip perspective),
                    Is.True);
                Assert.That(perspective.Orthographic, Is.False);
                Assert.That(perspective.HardwarePlaneMatches, Is.False);
            }
            {
                //平行投影へ切り替えると、写像を挟まないので常に厳密になる。
                camera.orthographic = true;
                camera.orthographicSize = 5f;
                RadialGlobalRenderSystem.ApplyForCamera(camera);

                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip orthographic),
                    Is.True);
                Assert.That(orthographic.Orthographic, Is.True);
                Assert.That(orthographic.HardwarePlaneMatches, Is.True);
                Assert.That(
                    orthographic.RenderNear,
                    Is.EqualTo(camera.nearClipPlane).Within(1.0e-6f));

                //平行投影ではカリング行列を上書きしない（錐台の形が違うため対象外）。
                Assert.That(
                    camera.cullingMatrix,
                    Is.EqualTo(camera.projectionMatrix * camera.worldToCameraMatrix));
            }
            {
                //透視へ戻しても、平行投影用の状態が残っていないこと。
                camera.orthographic = false;
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip back),
                    Is.True);
                Assert.That(back.Orthographic, Is.False);
            }
        }

        /// <summary>
        /// カメラを無効化してから再適用しても、古い near が残らないことのテストです。
        /// </summary>
        [Test]
        public void DisabledCameraDoesNotLeakPreviousNear()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            Matrix4x4 standardProjection = camera.projectionMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(TryGetNearClip(camera, out Omni.Logical.OmniNearClip applied), Is.True);
            Assert.That(applied.Resolved, Is.True);

            // ドライバを無効化すると論理 Near は解決できなくなる。前の値を使い回してはいけない。
            driver.enabled = false;
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(TryGetNearClip(camera, out Omni.Logical.OmniNearClip afterDisable), Is.True);
            Assert.That(afterDisable.Resolved, Is.False);
            Assert.That(
                camera.projectionMatrix,
                Is.EqualTo(standardProjection),
                "ドライバ無効化後も安全 near の上書きが残っています");
        }

        /// <summary>
        /// 論理 Near を毎フレーム変えても、1 フレーム遅れずに即座に反映されることのテストです。
        /// </summary>
        /// <remarks>
        /// 値をキャッシュして次フレームで使う実装だと、ドラッグ中に境界がちらつきます。
        /// ここでは「適用した直後の記録が、その時点の設定値と一致する」ことだけを固定します。
        /// </remarks>
        [Test]
        public void ChangingNearAppliesWithoutFrameDelay()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Omni.Logical.Scalar.One, linearRadius: 10f);
            Camera camera = driver.GetComponent<Camera>();

            foreach (string logicalNearText in new[]
                     {
                         "1", "1e-3", "1e-6", "1e-9", "1e-6", "1",
                     })
            {
                Omni.Logical.Scalar logicalNearValue = Logical(logicalNearText);
                driver.nearClip = logicalNearValue;
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(
                    TryGetNearClip(camera, out Omni.Logical.OmniNearClip record),
                    Is.True);
                Assert.That(
                    record.Near,
                    Is.EqualTo(logicalNearValue),
                    $"N={logicalNearText}: 1 フレーム前の値が残っています");
            }
        }

        /// <summary>
        /// 上書き中のCameraが破棄されても残存Cameraを復元し、同じGameObjectの新CameraへNearを漏らしません。
        /// </summary>
        [Test]
        public void RestoreAllCameraOverrides_DestroyedCameraDoesNotLeakIntoReplacement()
        {
            RadialCamera replacedDriver = CreateDriver(
                logicalNear: Logical("0.125"), linearRadius: 0.05f);
            RadialCamera survivingDriver = CreateDriver(
                logicalNear: Logical("0.0625"), linearRadius: 0.05f);
            Camera destroyedCamera = replacedDriver.GetComponent<Camera>();
            Camera survivingCamera = survivingDriver.GetComponent<Camera>();
            destroyedCamera.nearClipPlane = 0.25f;
            destroyedCamera.farClipPlane = 800f;
            survivingCamera.nearClipPlane = 0.75f;
            survivingCamera.farClipPlane = 1200f;
            float survivingNear = survivingCamera.nearClipPlane;
            float survivingFar = survivingCamera.farClipPlane;
            Matrix4x4 survivingProjection = survivingCamera.projectionMatrix;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                _ => 5000f;

            RadialGlobalRenderSystem.ApplyForCamera(destroyedCamera);
            RadialGlobalRenderSystem.ApplyForCamera(survivingCamera);
            Assert.That(destroyedCamera.nearClipPlane, Is.Not.EqualTo(0.25f));
            Assert.That(survivingCamera.nearClipPlane, Is.Not.EqualTo(survivingNear));
            Assert.That(survivingCamera.farClipPlane, Is.GreaterThan(survivingFar));
            Assert.That(survivingCamera.projectionMatrix, Is.Not.EqualTo(survivingProjection));

            // 破棄後はCameraのプロパティや個別復元を呼ばず、追跡状態の一括復元に任せます。
            // GameObjectを残すことで、Camera Componentの交換と同一視していないことも確認します。
            Object.DestroyImmediate(destroyedCamera);
            Assert.DoesNotThrow(() => RadialGlobalRenderSystem.RestoreAllCameraOverrides());
            Assert.That(survivingCamera.nearClipPlane, Is.EqualTo(survivingNear));
            Assert.That(survivingCamera.farClipPlane, Is.EqualTo(survivingFar));
            Assert.That(survivingCamera.projectionMatrix, Is.EqualTo(survivingProjection));

            Camera replacementCamera = replacedDriver.gameObject.AddComponent<Camera>();
            replacementCamera.enabled = false;
            replacementCamera.fieldOfView = 60f;
            replacementCamera.aspect = 16f / 9f;
            replacementCamera.nearClipPlane = 1f;
            replacementCamera.farClipPlane = 700f;
            Matrix4x4 replacementProjection = replacementCamera.projectionMatrix;

            // 新Cameraの設定Near=1とLogical Near=1/8なのでlog2(M)=3です。
            // 破棄したCameraの設定Near=1/4を再利用すると1になり、ここで検出できます。
            Assert.That(replacedDriver.EffectiveLog2ViewScale, Is.EqualTo(3f).Within(1.0e-6f));
            RadialGlobalRenderSystem.ApplyForCamera(replacementCamera);
            AssertRecordedNear(replacedDriver, Logical("0.125"));
            Assert.That(replacedDriver.EffectiveLog2ViewScale, Is.EqualTo(3f).Within(1.0e-6f),
                "新Cameraの描画中も新しい設定Nearを入力として保持する必要があります");

            InvokeEndCameraRendering(replacementCamera);

            Assert.That(replacementCamera.nearClipPlane, Is.EqualTo(1f));
            Assert.That(replacementCamera.farClipPlane, Is.EqualTo(700f));
            Assert.That(replacementCamera.projectionMatrix, Is.EqualTo(replacementProjection));
        }

        /// <summary>
        /// 確定投影の受信側が例外を投げても、描画終了時にCameraのNear/Farと投影を復元します。
        /// </summary>
        [Test]
        public void EndCameraRendering_ThrowingProjectionSinkStillRestoresCamera()
        {
            RadialCamera driver = CreateDriver(
                logicalNear: Logical("0.3"), linearRadius: 0.05f);
            Camera camera = driver.GetComponent<Camera>();
            float standardNear = camera.nearClipPlane;
            float standardFar = camera.farClipPlane;
            Matrix4x4 standardProjection = camera.projectionMatrix;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                _ => 5000f;

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(camera.nearClipPlane, Is.Not.EqualTo(standardNear));
            Assert.That(camera.farClipPlane, Is.GreaterThan(standardFar));
            Assert.That(camera.projectionMatrix, Is.Not.EqualTo(standardProjection));

            int calls = 0;
            RadialGlobalRenderSystem.EffectiveProjectionSink =
                (publishedCamera, projection, nearClip, farClip) =>
                {
                    calls++;
                    throw new System.InvalidOperationException(
                        "Expected projection ownership sink failure");
                };
            UnityEngine.TestTools.LogAssert.Expect(
                LogType.Exception,
                new System.Text.RegularExpressions.Regex(
                    "InvalidOperationException: Expected projection ownership sink failure"));

            Assert.DoesNotThrow(() => InvokeEndCameraRendering(camera));

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(camera.nearClipPlane, Is.EqualTo(standardNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(standardFar));
            Assert.That(camera.projectionMatrix, Is.EqualTo(standardProjection));
        }

        private static void AssertRecordedNear(
            RadialCamera driver, in Omni.Logical.Scalar expected)
        {
            Camera camera = driver.GetComponent<Camera>();
            Assert.That(
                TryGetNearClip(camera, out Omni.Logical.OmniNearClip record),
                Is.True,
                $"N={expected} のカメラに記録がありません");
            Assert.That(record.Near, Is.EqualTo(expected), $"N={expected} が漏れています");
        }

        /// <summary>
        /// 透視投影行列から near を取り出します。
        /// </summary>
        /// <remarks>
        /// <c>m22 = -(f+n)/(f-n)</c>、<c>m23 = -2fn/(f-n)</c> なので
        /// <c>n = m23/(m22-1)</c> です。far がいくつであっても near だけを取り出せます。
        /// </remarks>
        private static float ExtractPerspectiveNear(Matrix4x4 projection)
        {
            return projection.m23 / (projection.m22 - 1f);
        }

        /// <summary>
        /// 直近に記録された論理 Near Clip を取得します。
        /// </summary>
        /// <remarks>
        /// <see cref="Omni.Logical.OmniCullingDebug"/> は描画フレーム境界で「蓄積中」を「直近フレーム」へ
        /// 確定させます。EditMode テストは同期実行なので通常は蓄積中のまま読めますが、
        /// 実行中に Editor の再描画が挟まると確定側へ移ります。どちらでも読めるようにして、
        /// テストがタイミングに依存しないようにします。
        /// </remarks>
        private static bool TryGetNearClip(Camera camera, out Omni.Logical.OmniNearClip record)
        {
            return Omni.Logical.OmniCullingDebug.TryGetPendingNearClip(camera, out record) ||
                Omni.Logical.OmniCullingDebug.TryGetLastFrameNearClip(camera, out record);
        }

        /// <summary>
        /// 原点から +Z を向いたカメラと、指定の論理 Near・線形半径を持つドライバを作ります。
        /// </summary>
        /// <remarks>
        /// 線形半径を小さくすると恒等領域が Near 近傍を覆えなくなり、安全 near への
        /// 差し替えが起きる構成になります（0.05 &lt; 0.3/0.647 = 0.464）。
        /// </remarks>
        private RadialCamera CreateDriver(
            in Omni.Logical.Scalar logicalNear, float linearRadius)
        {
            var gameObject = new GameObject("LogicalNearClipCameraStateTests Driver");
            m_CreatedObjects.Add(gameObject);

            gameObject.transform.position = global::UnityEngine.Vector3.zero;
            gameObject.transform.rotation = global::UnityEngine.Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = linearRadius;
            driver.nearClip = logicalNear;
            driver.farClip = RadialCamera.DefaultFarClip;
            return driver;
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

        /// <summary>描画終了コールバックをテストから呼び出します。</summary>
        private static void InvokeEndCameraRendering(Camera camera)
        {
            MethodInfo method = typeof(RadialGlobalRenderSystem).GetMethod(
                "OnEndCameraRendering", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(null, new object[]
            {
                default(UnityEngine.Rendering.ScriptableRenderContext), camera,
            });
        }

        /// <summary>Logical計算を終えた値を行列入力用floatへ変換します。</summary>
        private static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!Mathf.Approximately(a[row, column], b[row, column])) return false;
                }
            }
            return true;
        }

        private static float RenderDistance(in Omni.Logical.Scalar logicalDistance)
        {
            Assert.That(logicalDistance.TryToFloat(out float renderDistance), Is.True);
            return renderDistance;
        }
    }
}
