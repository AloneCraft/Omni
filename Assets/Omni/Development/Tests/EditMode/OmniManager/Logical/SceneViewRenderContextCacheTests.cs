using Omni.Editor.Viewport;
using Omni.Editor.Manager.Tests;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.SceneViewViewportController.GetLastRenderedContext"/> の回帰テストです。
    /// <para>
    /// 自己中心の対数（Radial）Scene Viewで、選択輪郭・グリッド・対数側Transformギズモが
    /// GPU描画とズレる不具合の直接原因は、<c>ResolveRenderContext</c> を
    /// GPU描画経路（<see cref="RadialGlobalRenderSystem.SceneViewContextProvider"/>）と
    /// CPU側オーバーレイ描画（<c>duringSceneGui</c>）の両方が独立に呼んでおり、
    /// その間に <c>SceneViewLogicalViewportController.OnSceneGui</c> が
    /// <c>state.LogicalPivot</c> を書き換えることでした。<c>GetLastRenderedContext</c> は
    /// GPU描画時に凍結した値だけを返すことで、この経路依存を無くします。
    /// </para>
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "SceneViewLogicalRenderContextCacheTests")]
    public sealed class SceneViewRenderContextCacheTests
    {
        private SceneView m_SceneView;
        private SceneView m_SecondSceneView;
        private GameObject m_Target;
        private GameObject m_RadialRenderer;
        private Material m_RadialMaterial;

        [TearDown]
        public void TearDown()
        {
            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_RadialRenderer != null)
            {
                Object.DestroyImmediate(m_RadialRenderer);
            }

            if (m_RadialMaterial != null)
            {
                Object.DestroyImmediate(m_RadialMaterial);
            }

            if (m_RadialRenderer != null || m_Target != null)
            {
                // 破棄したRendererを対象一覧から追い出します。放置すると次のテストの
                // RefreshTargets実行までnull参照として残ります。
                RadialGlobalRenderSystem.MarkDirty();
            }

            if (m_SceneView != null)
            {
                Object.DestroyImmediate(m_SceneView);
            }

            if (m_SecondSceneView!=null)
            {
                Object.DestroyImmediate(m_SecondSceneView);
            }
        }

        [Test]
        public void GetLastRenderedContext_ReturnsNoneBeforeAnyResolve()
        {
            CreateHiddenSceneView();

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(context.IsActive, Is.False);
        }

        [Test]
        public void GetLastRenderedContext_MatchesTheResolveThatPopulatedIt()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            Omni.Logical.SceneViewRenderContext resolved =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(resolved.IsActive, Is.True);

            Omni.Logical.SceneViewRenderContext cached =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(cached.IsActive, Is.True);
            Assert.That(cached.Pivot.Value.X, Is.EqualTo(resolved.Pivot.Value.X));
            Assert.That(cached.PhysicalPivot, Is.EqualTo(resolved.PhysicalPivot));
            Assert.That(cached.IsComparisonMode, Is.EqualTo(resolved.IsComparisonMode));
        }

        /// <summary>
        /// Omniオーバーレイの非表示は対数描画だけを停止し、論理カメラ座標・視線方向・
        /// ズームを維持したまま、Unity標準Scene View用にロールだけを正規化することを確認します。
        /// </summary>
        [Test]
        public void OverlayHidden_ReprojectsPhysicalViewportAndCanonicalizesOnlyRoll()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            global::UnityEngine.Quaternion rotation = global::UnityEngine.Quaternion.Euler(12f, 34f, 27f);
            Omni.Logical.Position3 requested = CreatePosition(50_000_000f, -20_000_000f, 30_000_000f);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    m_SceneView, requested, rotation),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 before),
                Is.True);

            global::UnityEngine.Quaternion rotationBefore = m_SceneView.rotation;
            global::UnityEngine.Vector3 forwardBefore = rotationBefore * global::UnityEngine.Vector3.forward;
            global::UnityEngine.Vector3 expectedStandardUp = global::UnityEngine.Vector3.ProjectOnPlane(
                global::UnityEngine.Vector3.up, forwardBefore).normalized;
            float sizeBefore = m_SceneView.size;
            float cameraDistanceBefore = m_SceneView.cameraDistance;
            Assert.That(Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView), Is.True);

            Assert.That(
                Omni.Logical.SceneViewViewportController.
                    TrySetOverlayHiddenPreservingCoordinates(m_SceneView, true),
                Is.True);
            Assert.That(viewState.OverlayHidden, Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView), Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera).IsActive,
                Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 hidden),
                Is.True);
            AssertPositionEqual(before, hidden);
            Assert.That(
                global::UnityEngine.Quaternion.Angle(m_SceneView.rotation, rotationBefore),
                Is.GreaterThan(1f),
                "標準Scene Viewへ戻るとき、ロールを含む姿勢をそのまま保持してはいけません。");
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.forward,
                    forwardBefore),
                Is.LessThan(0.001f),
                "ロール正規化で視線方向を変えてはいけません。");
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.up,
                    expectedStandardUp),
                Is.LessThan(0.001f),
                "標準Scene Viewのscreen-upはworld-up基準へ揃えること。");
            Assert.That(m_SceneView.size, Is.EqualTo(sizeBefore));
            Assert.That(m_SceneView.cameraDistance, Is.EqualTo(cameraDistanceBefore));
            Assert.That(
                Mathf.Abs(m_SceneView.pivot.x),
                Is.GreaterThan(OmniEditorSpatialBoundary.FloatLimit));

            Assert.That(
                Omni.Logical.SceneViewViewportController.
                    TrySetOverlayHiddenPreservingCoordinates(m_SceneView, false),
                Is.True);
            Assert.That(viewState.OverlayHidden, Is.False);
            Assert.That(Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView), Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 restored),
                Is.True);
            AssertPositionEqual(before, restored);
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.forward,
                    forwardBefore),
                Is.LessThan(0.001f));
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.up,
                    expectedStandardUp),
                Is.LessThan(0.001f),
                "対数表示を再表示しても、非表示前のロールを復元してはいけません。");
            Assert.That(m_SceneView.size, Is.EqualTo(sizeBefore));
            Assert.That(m_SceneView.cameraDistance, Is.EqualTo(cameraDistanceBefore));
        }

        [Test]
        public void ResolveOverlayHiddenUprightRotation_PreservesForwardAndRemovesRoll()
        {
            global::UnityEngine.Quaternion rolled = global::UnityEngine.Quaternion.Euler(23f, 47f, -31f);
            global::UnityEngine.Vector3 forwardBefore = rolled * global::UnityEngine.Vector3.forward;
            global::UnityEngine.Vector3 expectedUp = global::UnityEngine.Vector3.ProjectOnPlane(
                global::UnityEngine.Vector3.up, forwardBefore).normalized;

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveOverlayHiddenUprightRotationForTesting(
                    rolled, out global::UnityEngine.Quaternion upright),
                Is.True);
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    upright * global::UnityEngine.Vector3.forward,
                    forwardBefore),
                Is.LessThan(0.001f));
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    upright * global::UnityEngine.Vector3.up,
                    expectedUp),
                Is.LessThan(0.001f));
            Assert.That(global::UnityEngine.Quaternion.Angle(rolled, upright), Is.GreaterThan(1f));

            global::UnityEngine.Quaternion alreadyUpright = global::UnityEngine.Quaternion.LookRotation(
                forwardBefore, expectedUp);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveOverlayHiddenUprightRotationForTesting(
                    alreadyUpright, out global::UnityEngine.Quaternion unchanged),
                Is.True);
            Assert.That(global::UnityEngine.Quaternion.Angle(alreadyUpright, unchanged), Is.LessThan(0.001f));
        }

        [Test]
        public void ResolveOverlayHiddenUprightRotation_HandlesPolesAndRejectsInvalidInput()
        {
            foreach (global::UnityEngine.Quaternion rotation in new[]
                     {
                         global::UnityEngine.Quaternion.LookRotation(
                             global::UnityEngine.Vector3.up, global::UnityEngine.Vector3.forward),
                         global::UnityEngine.Quaternion.LookRotation(
                             global::UnityEngine.Vector3.down, global::UnityEngine.Vector3.forward),
                         global::UnityEngine.Quaternion.Euler(89.999f, 73f, 21f),
                     })
            {
                global::UnityEngine.Vector3 forwardBefore = rotation * global::UnityEngine.Vector3.forward;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveOverlayHiddenUprightRotationForTesting(
                        rotation, out global::UnityEngine.Quaternion upright),
                    Is.True);
                Assert.That(float.IsFinite(upright.x), Is.True);
                Assert.That(float.IsFinite(upright.y), Is.True);
                Assert.That(float.IsFinite(upright.z), Is.True);
                Assert.That(float.IsFinite(upright.w), Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Angle(
                        upright * global::UnityEngine.Vector3.forward,
                        forwardBefore),
                    Is.LessThan(0.001f));
            }

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveOverlayHiddenUprightRotationForTesting(
                    new global::UnityEngine.Quaternion(0f, 0f, 0f, 0f),
                    out _),
                Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveOverlayHiddenUprightRotationForTesting(
                    new global::UnityEngine.Quaternion(float.NaN, 0f, 0f, 1f),
                    out _),
                Is.False);
        }

        [Test]
        public void ResetWorldLookRoll_PreservesLogicalEyeForwardAndZoom()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            OmniViewStateRegistry.GetOrCreate(m_SceneView).SceneViewMode = SceneViewWarpMode.Radial;
            var rotation = global::UnityEngine.Quaternion.Euler(26f, 160f, 37f);
            Omni.Logical.Position3 requested = CreatePosition(50_000_000f, -20_000_000f, 30_000_000f);
            Assert.That(Omni.Logical.SceneViewViewportController.TryMoveCamera(m_SceneView, requested, rotation), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(m_SceneView, out var before), Is.True);
            var forward = rotation * global::UnityEngine.Vector3.forward;
            var expectedUp = global::UnityEngine.Vector3.ProjectOnPlane(global::UnityEngine.Vector3.up, forward).normalized;
            float size = m_SceneView.size;
            float distance = m_SceneView.cameraDistance;

            Assert.That(Omni.Logical.SceneViewViewportController.TryResetWorldLookRoll(m_SceneView), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(m_SceneView, out var after), Is.True);
            AssertPositionEqual(before, after);
            Assert.That(global::UnityEngine.Vector3.Angle(m_SceneView.rotation * global::UnityEngine.Vector3.forward, forward), Is.LessThan(0.001f));
            Assert.That(global::UnityEngine.Vector3.Angle(m_SceneView.rotation * global::UnityEngine.Vector3.up, expectedUp), Is.LessThan(0.001f));
            Assert.That(m_SceneView.size, Is.EqualTo(size));
            Assert.That(m_SceneView.cameraDistance, Is.EqualTo(distance));
        }

        [Test]
        public void ResetWorldLookPitch_PreservesLogicalEyeAndLevelsPitchAndRoll()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            global::UnityEngine.Quaternion rotation =
                global::UnityEngine.Quaternion.Euler(26f, 160f, 37f);
            Omni.Logical.Position3 requested =
                CreatePosition(50_000_000f, -20_000_000f, 30_000_000f);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    m_SceneView, requested, rotation),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 before),
                Is.True);

            global::UnityEngine.Vector3 expectedForward =
                global::UnityEngine.Vector3.ProjectOnPlane(
                    rotation * global::UnityEngine.Vector3.forward,
                    global::UnityEngine.Vector3.up).normalized;
            float sizeBefore = m_SceneView.size;
            float cameraDistanceBefore = m_SceneView.cameraDistance;

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResetWorldLookPitch(m_SceneView),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 after),
                Is.True);
            AssertPositionEqual(before, after);
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.forward,
                    expectedForward),
                Is.LessThan(0.001f),
                "World切替ではYawを維持した水平前方へ戻すこと。");
            Assert.That(
                global::UnityEngine.Vector3.Angle(
                    m_SceneView.rotation * global::UnityEngine.Vector3.up,
                    global::UnityEngine.Vector3.up),
                Is.LessThan(0.001f),
                "World切替ではPitchだけでなく残留Rollも除去すること。");
            Assert.That(m_SceneView.size, Is.EqualTo(sizeBefore));
            Assert.That(m_SceneView.cameraDistance, Is.EqualTo(cameraDistanceBefore));
        }

        [Test]
        public void ResolveWorldLevelRotation_HandlesPolesAndRejectsInvalidInput()
        {
            foreach (global::UnityEngine.Quaternion rotation in new[]
                     {
                         global::UnityEngine.Quaternion.LookRotation(
                             global::UnityEngine.Vector3.up,
                             global::UnityEngine.Vector3.forward),
                         global::UnityEngine.Quaternion.LookRotation(
                             global::UnityEngine.Vector3.down,
                             global::UnityEngine.Vector3.forward),
                         global::UnityEngine.Quaternion.Euler(89.999f, 73f, 21f),
                     })
            {
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveWorldLevelRotationForTesting(
                        rotation, out global::UnityEngine.Quaternion level),
                    Is.True);
                Assert.That(float.IsFinite(level.x), Is.True);
                Assert.That(float.IsFinite(level.y), Is.True);
                Assert.That(float.IsFinite(level.z), Is.True);
                Assert.That(float.IsFinite(level.w), Is.True);
                Assert.That(
                    Mathf.Abs((level * global::UnityEngine.Vector3.forward).y),
                    Is.LessThan(1.0e-5f));
                Assert.That(
                    global::UnityEngine.Vector3.Angle(
                        level * global::UnityEngine.Vector3.up,
                        global::UnityEngine.Vector3.up),
                    Is.LessThan(0.001f));
            }

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveWorldLevelRotationForTesting(
                    new global::UnityEngine.Quaternion(0f, 0f, 0f, 0f),
                    out _),
                Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveWorldLevelRotationForTesting(
                    new global::UnityEngine.Quaternion(float.NaN, 0f, 0f, 1f),
                    out _),
                Is.False);
        }

        /// <summary>
        /// 今回の不具合そのものを固定します: <c>state.LogicalPivot</c> が
        /// <c>ResolveRenderContext</c>（GPU描画時点）の後に書き換わっても、
        /// <c>GetLastRenderedContext</c>（CPU側オーバーレイが読む値）は描画時点の値のままです。
        /// </summary>
        [Test]
        public void GetLastRenderedContext_IsFrozenAgainstLaterPivotMutation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            Omni.Logical.SceneViewRenderContext renderTimeContext =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(renderTimeContext.IsActive, Is.True);

            // SceneViewLogicalViewportController.OnSceneGui（461-484行）がパン差分を積算して
            // state.LogicalPivotを書き換える状況を、直接（reflectionで）再現します。
            // FocusSelection等の公開経路を使わないのは、カメラフレーミングの副作用を持ち込まず
            // 「LogicalPivotが書き換わる」ことだけを孤立させて検証するためです。
            SetPivotViaReflection(m_SceneView, CreatePosition(9_000_000f, 1f, 2f));

            Omni.Logical.SceneViewRenderContext frozen =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(
                frozen.Pivot.Value.X,
                Is.EqualTo(renderTimeContext.Pivot.Value.X),
                "GetLastRenderedContextは、後からstate.LogicalPivotが書き換わっても" +
                "影響を受けてはいけません。");

            // 対照: ResolveRenderContextを直接呼べば、書き換え後の新しい値が返ることを確認する。
            // これでGetLastRenderedContextとの違いが本物であることが分かる。
            Omni.Logical.SceneViewRenderContext freshlyResolved =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                freshlyResolved.Pivot.Value.X,
                Is.EqualTo(CreateScalar(9_000_000f)));

            // そして、その新しい値は次のGetLastRenderedContextへ反映される（凍結の更新）。
            Omni.Logical.SceneViewRenderContext refrozen =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);
            Assert.That(
                refrozen.Pivot.Value.X,
                Is.EqualTo(CreateScalar(9_000_000f)));
        }

        /// <summary>
        /// Wheel/Orbit/Dollyが読むLogical eyeは、前フレームの描画スナップショットではなく
        /// 現在のViewportStateだけから復元されることを確認します。
        /// </summary>
        [Test]
        public void LogicalNavigationEye_IgnoresStaleLastRenderedContext()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            Omni.Logical.SceneViewRenderContext stale =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(stale.IsActive, Is.True);

            Omni.Logical.Position3 moved = CreatePosition(10f, 20f, 30f);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    m_SceneView, moved, global::UnityEngine.Quaternion.identity),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                    m_SceneView, out Omni.Logical.Position3 navigationEye),
                Is.True);

            AssertPositionEqual(moved, navigationEye);
            Omni.Logical.SceneViewRenderContext stillStale =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);
            Assert.That(
                stillStale.TryGetCameraPosition(
                    m_SceneView.camera.transform, out Omni.Logical.Position3 stillStaleEye),
                Is.True);
            Assert.That(
                stale.TryGetCameraPosition(
                    m_SceneView.camera.transform, out Omni.Logical.Position3 staleEye),
                Is.True);
            Assert.That(
                stillStaleEye.Value.X,
                Is.EqualTo(staleEye.Value.X),
                "Logical navigation read must not refresh or consume the render snapshot.");
            Assert.That(
                navigationEye.Value.X,
                Is.Not.EqualTo(staleEye.Value.X),
                "The test requires a stale render eye distinct from the current Logical eye.");
        }

        /// <summary>
        /// ObserverWarpedのunsafeなnative proxy差分は、Layoutで安全性が確定する前のGPU描画へ
        /// 1:1の論理メートルとして渡してはいけないことを確認します。
        /// </summary>
        /// <remarks>
        /// Galaxyと同程度に遠いworld proxyへ50mの直接Panを与えます。この差分は局所逆ヤコビアンの
        /// 適用域外またはfloat32分解能不足なので、RenderContextは確定済みのLogicalPivotだけを使い、
        /// 吸収時には正本不変のまま拒否・canonical proxy再同期へ進まなければなりません。
        /// </remarks>
        [Test]
        public void ResolveRenderContext_ObserverWarpedUnsafePendingDeltaUsesCanonicalPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Unsafe Pending Context Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                // Galaxyの実機で発生したように、圧縮後の局所値よりworld座標のfloat ULPが粗い
                // Observerを使う。これにより50mは安全なlocal入力ではなくなる。
                referenceCamera.transform.position = new global::UnityEngine.Vector3(
                    46_384_000f, 50_456_000f, 286_148_000f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 1.5f, 0f, 0f));

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                global::UnityEngine.Vector3 physicalCameraOffset =
                    Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(m_SceneView);
                apply.Invoke(null, new object[] { m_SceneView, state, physicalCameraOffset, false });
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot beforeSnapshot),
                    Is.True);
                Assert.That(beforeSnapshot.PivotWritePath.ToString(), Is.EqualTo("ObserverWarped"));
                Omni.Logical.Position3 canonicalPivot = beforeSnapshot.Pivot;
                global::UnityEngine.Vector3 proxyBefore = m_SceneView.pivot;

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMarkProgrammaticViewportManipulation(m_SceneView),
                    Is.True);
                m_SceneView.pivot += new global::UnityEngine.Vector3(50f, 0f, 0f);
                global::UnityEngine.Vector3 rawPendingDelta = m_SceneView.pivot - proxyBefore;
                Assert.That(rawPendingDelta, Is.Not.EqualTo(global::UnityEngine.Vector3.zero));

                // GPU描画の直前はまだLayoutでrejectされていない。ここでraw proxy差分を
                // LogicalPivotへ足してしまうと、一描画だけ誤った視点が使われる。
                Omni.Logical.SceneViewRenderContext pendingContext =
                    Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
                Assert.That(pendingContext.IsActive, Is.True);
                Assert.That(pendingContext.Pivot, Is.EqualTo(canonicalPivot));
                Assert.That(pendingContext.PhysicalPivot, Is.EqualTo(m_SceneView.pivot));

                // 次Layout相当の吸収で、unsafeな差分は正本に積まずcanonical proxyへ戻す。
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, false,
                });
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot afterSnapshot),
                    Is.True);
                Assert.That(
                    afterSnapshot.ObserverWarpedRejectedDeltaCount,
                    Is.EqualTo(beforeSnapshot.ObserverWarpedRejectedDeltaCount + 1));
                Assert.That(
                    afterSnapshot.LastObserverWarpedDeltaRejection.ToString(),
                    Is.Not.EqualTo("None"));
                Assert.That(afterSnapshot.Pivot, Is.EqualTo(canonicalPivot));
                Assert.That(afterSnapshot.LastUnityPivot, Is.EqualTo(m_SceneView.pivot));
                Assert.That(float.IsFinite(m_SceneView.pivot.x), Is.True);
                Assert.That(float.IsFinite(m_SceneView.pivot.y), Is.True);
                Assert.That(float.IsFinite(m_SceneView.pivot.z), Is.True);

                Omni.Logical.SceneViewRenderContext synchronizedContext =
                    Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
                Assert.That(synchronizedContext.IsActive, Is.True);
                Assert.That(synchronizedContext.Pivot, Is.EqualTo(canonicalPivot));
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }
        [Test]
        public void ResolveRenderContext_OrthographicDoesNotUseViewport()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            m_SceneView.camera.orthographic=true;

            Omni.Logical.SceneViewRenderContext context=
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            Assert.That(context.IsActive,Is.False);
        }

        [Test]
        public void TryResolveNativeGizmoPivot_UsesFloatLimitForPivotAndCamera()
        {
            // OmniEditorSettings.CameraPivotFloatLimitから動的に境界値を作る。
            // OmniEditorSpatialBoundary.FloatLimit（オブジェクトのfinite proxy切替・境界キューブ・
            // グリッド用）とは別の、この判定専用の閾値であるため、それと混同しないよう
            // 数値をハードコードせずここから読む。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
            float margin = Mathf.Max(10f, limit * 0.001f);

            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(limit - margin, 0f, 0f), out Omni.Logical.Position3 safe),Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                    safe,new global::UnityEngine.Vector3(5f,0f,0f),limit,out global::UnityEngine.Vector3 unityPivot),
                Is.True);
            Assert.That(unityPivot.x,Is.EqualTo(limit - margin).Within(0.01f));

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                    safe,new global::UnityEngine.Vector3(margin * 2f,0f,0f),limit,out global::UnityEngine.Vector3 _),
                Is.False,"ピボットが安全でもカメラ位置がFloatLimit外なら退避が必要です。");

            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(limit + margin, 0f, 0f), out Omni.Logical.Position3 unsafePivot),Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                    unsafePivot,global::UnityEngine.Vector3.zero,limit,out global::UnityEngine.Vector3 _),
                Is.False);
        }

        [Test]
        public void TryResolveNativeGizmoPivot_IsIndependentOfCameraOrientation()
        {
            // 論理位置を固定したまま、カメラの向き（＝physicalCameraOffsetの向き）だけを
            // 一周させても、表現可否が変わらないことを確認する。以前は合成後の実際の
            // カメラ位置で判定しており、pivotとoffsetが同方向か逆方向かで結果が反転した。
            // 「操作途中で突然カメラ角度が大きく変化する」症状の直接の回帰テスト。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;

            // 判定の境界に十分近い距離を選ぶ。ここが境界から遠いと、向きを変えても
            // どの向きでも通ってしまい、回帰テストとして意味を持たない。
            float cameraDistance = limit * 0.2f;
            float pivotMagnitude = limit * 0.7f;

            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(pivotMagnitude, 0f, 0f), out Omni.Logical.Position3 pivot), Is.True);

            bool? expected = null;
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                global::UnityEngine.Vector3 offset = global::UnityEngine.Quaternion.Euler(0f, degrees, 0f) *
                    new global::UnityEngine.Vector3(cameraDistance, 0f, 0f);

                bool resolved = Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                    pivot, offset, limit, out global::UnityEngine.Vector3 _);

                if (expected == null)
                {
                    expected = resolved;
                    continue;
                }

                Assert.That(
                    resolved, Is.EqualTo(expected.Value),
                    $"カメラの向き{degrees}度で表現可否が反転しました。" +
                    "閾値がカメラの回転に依存しています。");
            }
        }

        [Test]
        public void TryResolveNativeGizmoPivot_IsIndependentOfPivotDirection()
        {
            // 原点からの距離が同じなら、軸方向でも対角方向でも同じ結果になることを確認する。
            // 以前は成分ごとの判定（立方体）だったため、対角方向は軸方向の√3倍まで通っていた。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
            float magnitude = limit * 0.9f;
            float diagonal = magnitude / Mathf.Sqrt(3f);

            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(magnitude, 0f, 0f), out Omni.Logical.Position3 axisPosition), Is.True);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(diagonal, diagonal, diagonal), out Omni.Logical.Position3 diagonalPosition), Is.True);

            bool axisResolved = Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                axisPosition, global::UnityEngine.Vector3.zero, limit, out global::UnityEngine.Vector3 _);
            bool diagonalResolved = Omni.Logical.SceneViewViewportController.TryResolveNativeGizmoPivot(
                diagonalPosition, global::UnityEngine.Vector3.zero, limit, out global::UnityEngine.Vector3 _);

            Assert.That(axisResolved, Is.True);
            Assert.That(
                diagonalResolved, Is.EqualTo(axisResolved),
                "同じ距離でも方向によって表現可否が変わっています。判定が立方体のままです。");
        }

        [Test]
        public void NativeGizmoVisibility_IsIndependentPerSceneViewAndRestores()
        {
            CreateHiddenSceneView();
            m_SecondSceneView=ScriptableObject.CreateInstance<SceneView>();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SecondSceneView.camera);
            object firstState=GetViewportStateViaReflection(m_SceneView);
            object secondState=GetViewportStateViaReflection(m_SecondSceneView);
            MethodInfo apply=typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "ApplyViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            // OmniEditorSettings.CameraPivotFloatLimitより確実に外側の値を動的に作る
            // （TryResolveNativeGizmoPivot_UsesFloatLimitForPivotAndCameraと同じ理由）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;

            m_SceneView.drawGizmos=true;
            m_SecondSceneView.drawGizmos=true;
            SetPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            SetPivotViaReflection(
                m_SecondSceneView,CreatePositionFromUnity(10f,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)global::UnityEngine.Vector3.zero,false});
            apply.Invoke(null,new[]{m_SecondSceneView,secondState,(object)global::UnityEngine.Vector3.zero,false});

            Assert.That(m_SceneView.drawGizmos,Is.False);
            Assert.That(m_SecondSceneView.drawGizmos,Is.True);

            SetPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(10f,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)global::UnityEngine.Vector3.zero,false});
            Assert.That(m_SceneView.drawGizmos,Is.True);
        }

        [Test]
        public void PinnedPivot_DoesNotFeedAbsoluteCoordinatesIntoThePivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state=GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply=typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "ApplyViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす。
            float outsideLimit =
                (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,state,(object)global::UnityEngine.Vector3.zero,false});

            FieldInfo pinnedField=state.GetType().GetField(
                "PivotPinned",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pinnedField,Is.Not.Null);
            Assert.That(
                (bool)pinnedField.GetValue(state),Is.True,
                "表現できない位置ではピン留めされているはずです。");

            FieldInfo lastPivotField=state.GetType().GetField(
                "LastUnityPivot",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(lastPivotField,Is.Not.Null);
            Assert.That(
                (global::UnityEngine.Vector3)lastPivotField.GetValue(state),Is.EqualTo(global::UnityEngine.Vector3.zero),
                "ピン留めはLastUnityPivotも0にします。これが次フレームの差分の嘘の基準になります。");

            // ここが本題。Unityは次フレームでsceneView.pivotを0でない値へ書き戻す
            // （FPS Lookはカメラ位置を固定したままピボットを動かすため）。その状態で
            // 差分吸収が走っても、正本を動かしてはいけない。
            FieldInfo pivotField=state.GetType().GetField(
                "Pivot",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pivotField,Is.Not.Null);
            var before=(Omni.Logical.Position3)pivotField.GetValue(state);

            m_SceneView.pivot=new global::UnityEngine.Vector3(1234567.0f,-891011.0f,121314.0f);
            InvokeOnSceneGui(m_SceneView);

            var after=(Omni.Logical.Position3)pivotField.GetValue(state);
            Assert.That(
                after.Value.X, Is.EqualTo(before.Value.X),
                "ピン留め明けのpivotは差分ではなく絶対座標です。正本へ加算してはいけません。");
            Assert.That(after.Value.Y, Is.EqualTo(before.Value.Y));
            Assert.That(after.Value.Z, Is.EqualTo(before.Value.Z));
        }

        [Test]
        public void PivotPinned_ResetsInNonVirtualViewportBranch()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state=GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply=typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "ApplyViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            FieldInfo pinnedField=state.GetType().GetField(
                "PivotPinned",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pinnedField,Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす（既存テストと同じ手順）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,state,(object)global::UnityEngine.Vector3.zero,false});
            Assert.That(
                (bool)pinnedField.GetValue(state),Is.True,
                "前提: 表現できない位置ではピン留めされているはずです。");

            // 設定元を未選択にして非仮想ビューポート（Unity標準Scene View）へ切り替える。この分岐は
            // sceneView.pivotを一切書き換えないため、ピン留めという概念自体が存在しない。
            OmniViewState viewState=OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.WarpCameraOverride=null;

            // ネイティブ飛行（Unity標準RMB+WASD）が実際にpivotを動かした状況を模す。
            m_SceneView.pivot=new global::UnityEngine.Vector3(10f,20f,30f);
            InvokeOnSceneGui(m_SceneView);

            Assert.That(
                (bool)pinnedField.GetValue(state),Is.False,
                "非仮想ビューポート分岐を通ったら、PivotPinnedは必ず下ろされていなければなりません。" +
                "ここが下りないと、以後の正本更新が凍結されたまま蓄積され、仮想ビューポートへ" +
                "戻った瞬間に古い位置へスナップバックします（実機で確認済みの不具合）。");
        }

        /// <summary>
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、<c>OnSceneGui</c>を通さず<c>AbsorbViewportDelta</c>を明示的な
        /// <c>isNativeFlying=true</c>で直接呼びます。
        /// </summary>
        /// <remarks>
        /// 以前は「飛行中の純回転で正本(LogicalPivot)自体が動かないこと」を検証していたが、
        /// これは誤った不変条件だった。正しい不変条件は「論理カメラ位置(LogicalPivot - P、
        /// Pはrotationとcameradistanceから決まるFPS Lookのオフセット)が動かないこと」であり、
        /// LogicalPivot自体はPの変化分だけ正しく動く（AbsorbViewportDeltaのdoc参照）。
        /// </remarks>
        [Test]
        public void CameraPosition_IsInvariantUnderRotationWhileFlying()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);
            Assert.That(apply, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにする。
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            global::UnityEngine.Quaternion oldRotation = global::UnityEngine.Quaternion.identity;
            global::UnityEngine.Vector3 cameraPos = new global::UnityEngine.Vector3(10f, 20f, 30f);
            global::UnityEngine.Vector3 oldPivot = cameraPos + oldRotation * new global::UnityEngine.Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = oldPivot;
            // state.LogicalPivotは、いま実際にsceneView.pivotが指している値と対応させておく
            // （通常の運用どおり）。差分吸収の検証には絶対値の対応が必要なため、以前のテスト
            // のように(0,0,0)へ切り離しては、末尾のテレポート再現チェックが意味を持たない。
            SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(oldPivot.x, oldPivot.y, oldPivot.z));
            lastUnityPivotField.SetValue(state, oldPivot);

            var logicalBefore = (Omni.Logical.Position3)pivotField.GetValue(state);
            global::UnityEngine.Vector3 pOld = SceneViewCameraSyncMath.ComputePivotOffset(oldRotation, cameraDistance);
            Assert.That(
                TryComputeCameraPosition(logicalBefore, pOld, out Omni.Logical.Position3 camBefore),
                Is.True);

            // FPS Lookが実際に行う再計算(pivot = cameraPos + rotation*forward*cameraDistance)を
            // 模す。カメラ位置は変えず、回転だけ変える。isNativeFlying=trueを明示的に渡す。
            global::UnityEngine.Quaternion newRotation = global::UnityEngine.Quaternion.Euler(0f, 5f, 0f);
            global::UnityEngine.Vector3 newPivot = cameraPos + newRotation * new global::UnityEngine.Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = newRotation;
            m_SceneView.pivot = newPivot;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });

            var logicalAfter = (Omni.Logical.Position3)pivotField.GetValue(state);
            global::UnityEngine.Vector3 pNew = SceneViewCameraSyncMath.ComputePivotOffset(newRotation, cameraDistance);
            Assert.That(
                TryComputeCameraPosition(logicalAfter, pNew, out Omni.Logical.Position3 camAfter),
                Is.True);

            Assert.That(
                Omni.Logical.Position3.TryDifference(camAfter, camBefore, out Omni.Logical.Vector3 diff), Is.True);
            float movedMetres = LengthAsFloat(diff);
            Assert.That(
                movedMetres, Is.LessThan(0.01f),
                "飛行中の純回転（カメラ位置は固定）では、論理カメラ位置(Pivot - P)は" +
                $"ほぼ動いてはいけません（実測: {movedMetres}m動きました）。");

            // 飛行が終わったフレームで物理ピボットを再構築しても、飛行中の見た目位置から
            // 視点がテレポートしないことを確認する（RMBを離した瞬間に視点が飛ぶ不具合の
            // 直接の回帰テスト）。
            apply.Invoke(null, new object[] { m_SceneView, state, global::UnityEngine.Vector3.zero, false });
            Assert.That(
                global::UnityEngine.Vector3.Distance(m_SceneView.pivot, newPivot), Is.LessThan(0.1f),
                "飛行終了時の物理ピボット再構築で視点がテレポートしてはいけません" +
                $"（再構築後={m_SceneView.pivot}、期待値={newPivot}）。");
        }

        [TestCase(0f, false)]
        [TestCase(130000000f, false)]
        [TestCase(130000000f, true)]
        [TestCase(130000000f, true, true)]
        [TestCase(130000000f, true, true, true)]
        [TestCase(0f, false, false, false, true)]
        [TestCase(130000000f, false, false, false, true)]
        [TestCase(130000000f, true, false, false, true)]
        [TestCase(130000000f, true, true, false, true)]
        [TestCase(130000000f, true, true, true, true)]
        public void NativeRightLook_PreservesRawEyeDespiteRoundedPhysicalPivot(float x, bool flightKeyHeld, bool nativeSampleOnly = false, bool nativeStepOwned = false, bool orthographic = false)
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            // 正投影でも RMB 単独とキーによる並進を区別し、移動入力を固定しないことを確認します。
            m_SceneView.orthographic = orthographic;
            m_SceneView.camera.orthographic = orthographic;
            var controller = typeof(Omni.Logical.SceneViewViewportController);
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var oldOffset = new global::UnityEngine.Vector3(0f, 0f, -100f);
            var newOffset = new global::UnityEngine.Vector3(-33.333332f, 0f, -94.2809f);
            var oldPivot = new global::UnityEngine.Vector3(x, -4440000f, 42400100f);
            SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(oldPivot.x, oldPivot.y, oldPivot.z));
            state.GetType().GetField("LastUnityPivot", fields).SetValue(state, oldPivot);
            state.GetType().GetField("LastPhysicalCameraOffset", fields).SetValue(state, oldOffset);
            if (nativeStepOwned)
            {
                Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(m_SceneView);
                OmniViewStateRegistry.GetOrCreate(m_SceneView).OverlayHidden = true;
                state.GetType().GetField("PivotWritePath", fields).SetValue(state, SceneViewViewportController.PivotWritePath.Native);
                state.GetType().GetField("NativeFlightOwnerCamera", fields).SetValue(state, m_SceneView.camera);
            }
            var before = (Omni.Logical.Position3)state.GetType().GetField("Pivot", fields).GetValue(state);
            Assert.That(TryComputeCameraPosition(before, -oldOffset, out var eyeBefore), Is.True);
            var previousTool = Tools.viewTool;
            try
            {
                Tools.viewTool = ViewTool.FPS;
                Omni.Logical.SceneViewViewportController.RecordNativeViewportManipulation(m_SceneView,
                    new Event { type = EventType.MouseDrag, button = 1 });
                if (flightKeyHeld)
                {
                    if (nativeSampleOnly)
                    {
                        // In the actual Editor, Unity's shortcut can handle W without delivering
                        // a usable GUI key event. Its native input vector is still Active.
                        Omni.Logical.SceneViewViewportController.RefreshHeldNativeFlightInput(
                            m_SceneView, true, true,
                            Omni.Editor.SceneViewNavigation.OmniSceneNavigationInputBridge.SceneNavigationInputState.Active);
                    }
                    else
                    {
                        Omni.Logical.SceneViewViewportController.RecordNativeViewportManipulation(m_SceneView,
                            new Event { type = EventType.KeyDown, keyCode = KeyCode.W });
                    }
                }
                // Unity's float reconstruction is not an exact Logical delta.
                m_SceneView.pivot = oldPivot + oldOffset - newOffset +
                    (flightKeyHeld && !nativeStepOwned ? global::UnityEngine.Vector3.forward * 10f : global::UnityEngine.Vector3.zero);
                controller.GetMethod("AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { m_SceneView, state, false, newOffset, true });
                var after = (Omni.Logical.Position3)state.GetType().GetField("Pivot", fields).GetValue(state);
                Assert.That(TryComputeCameraPosition(after, -newOffset, out var eyeAfter), Is.True);
                Assert.That(eyeAfter.Equals(eyeBefore), Is.EqualTo(!flightKeyHeld || nativeStepOwned),
                    "Look must preserve raw eye; translation is absorbed here only when the native step is not owned separately.");
            }
            finally { Tools.viewTool = previousTool; }
        }

        [TestCase(0f)]
        [TestCase(130000000f)]
        public void NativeFlightStep_AccumulatesBelowFloatResolutionWithoutDoubleAbsorption(float x)
        {
            CreateHiddenSceneView();
            Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(m_SceneView);
            OmniViewStateRegistry.GetOrCreate(m_SceneView).OverlayHidden = true;
            m_SceneView.camera.fieldOfView = 60f;
            m_SceneView.camera.orthographic = false;
            m_SceneView.rotation = global::UnityEngine.Quaternion.identity;
            m_SceneView.size = 20f;
            var initialEye = CreatePositionFromUnity(x, x == 0f ? 0f : -4440000f, x == 0f ? 0f : 42400000f);
            Assert.That(SceneViewViewportController.TryMoveCamera(m_SceneView, initialEye, m_SceneView.rotation), Is.True);
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_SceneView, out var initial), Is.True);
            Assert.That(initial.PivotWritePath, Is.EqualTo(SceneViewViewportController.PivotWritePath.Native));
            Assert.That(SceneViewViewportController.TryGetCameraPosition(m_SceneView, out var readyEye), Is.True);
            Assert.That(readyEye.Equals(initialEye), Is.True, $"Fixture eye changed: {initialEye} -> {readyEye}");
            var expectedEye = initialEye;
            var step = new global::UnityEngine.Vector3(0.125f, 0.03125f, -0.0625f);
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(new float3(step.x, step.y, step.z), out var logicalStep), Is.True);
            for (int i = 0; i < 80; i++)
            {
                Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_SceneView, out var before), Is.True);
                var physical = m_SceneView.pivot;
                m_SceneView.pivot += step; // 実DLLと同じ加算。巨大座標では全成分が丸めで消える。
                Assert.That(SceneViewViewportController.TryIntegrateNativeFlightStep(m_SceneView, m_SceneView.camera,
                    before.Pivot, physical, m_SceneView.rotation, step), Is.True);
                Assert.That(Position3.TryAdd(expectedEye, logicalStep, out var nextExpectedEye), Is.True);
                expectedEye = nextExpectedEye;
                object state = GetViewportStateViaReflection(m_SceneView);
                var offset = -SceneViewCameraSyncMath.ComputePivotOffset(m_SceneView.rotation, m_SceneView.cameraDistance);
                typeof(SceneViewViewportController).GetMethod("AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { m_SceneView, state, false, offset, true });
                Assert.That(SceneViewViewportController.TryGetCameraPosition(m_SceneView, out var actualEye), Is.True);
                Assert.That(actualEye.Equals(expectedEye), Is.True, $"Step {i}: expected eye={expectedEye}; actual={actualEye}. Each native step must be applied exactly once.");
            }
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_SceneView, out var after), Is.True);
            Assert.That(after.Pivot.Equals(initial.Pivot), Is.False);
        }

        [TestCase("camera")]
        [TestCase("pivot")]
        [TestCase("rotation")]
        [TestCase("nan")]
        public void NativeFlightStep_RejectsChangedOwnerOrInvalidBoundary(string changed)
        {
            CreateHiddenSceneView();
            m_SecondSceneView = ScriptableObject.CreateInstance<SceneView>();
            Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(m_SceneView);
            OmniViewStateRegistry.GetOrCreate(m_SceneView).OverlayHidden = true;
            m_SceneView.camera.fieldOfView = 60f;
            m_SceneView.camera.orthographic = false;
            Assert.That(SceneViewViewportController.TryGetCameraPosition(m_SceneView, out var initialEye), Is.True);
            Assert.That(SceneViewViewportController.TryMoveCamera(m_SceneView, initialEye, m_SceneView.rotation), Is.True);
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_SceneView, out var before), Is.True);
            var physical = m_SceneView.pivot;
            var rotation = m_SceneView.rotation;
            var step = global::UnityEngine.Vector3.right * 0.125f;
            m_SceneView.pivot += step;
            if (changed == "pivot") m_SceneView.pivot += global::UnityEngine.Vector3.up;
            if (changed == "rotation") m_SceneView.rotation = global::UnityEngine.Quaternion.Euler(0f, 30f, 0f);
            if (changed == "nan") step.x = float.NaN;
            Assert.That(SceneViewViewportController.TryIntegrateNativeFlightStep(m_SceneView,
                changed == "camera" ? m_SecondSceneView.camera : m_SceneView.camera,
                before.Pivot, physical, rotation, step), Is.False);
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_SceneView, out var after), Is.True);
            Assert.That(after.Pivot.Equals(before.Pivot), Is.True);
        }

        [Test]
        public void NativeFlightReadback_DoesNotAdvanceUnityClock()
        {
            CreateHiddenSceneView();
            Assert.That(Omni.Editor.SceneViewNavigation.OmniNativeFlightStepBridge.TryRead(m_SceneView, out var before), Is.True);
            Assert.That(Omni.Editor.SceneViewNavigation.OmniNativeFlightStepBridge.TryRead(m_SceneView, out var after), Is.True);
            Assert.That(after.TimerStamp, Is.EqualTo(before.TimerStamp));
            Assert.That(after.DeltaTime, Is.EqualTo(before.DeltaTime));
            Assert.That(after.LocalVelocity, Is.EqualTo(before.LocalVelocity));
            Assert.That(after.Motion, Is.SameAs(before.Motion));
        }

        [Test]
        public void RotationChangeWithoutFlying_DoesNotFeedIntoThePivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにし、直前フレームの基準を現在値へ揃える。
            SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(0f, 0f, 0f));
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            global::UnityEngine.Quaternion oldRotation = global::UnityEngine.Quaternion.identity;
            global::UnityEngine.Vector3 fixedCameraLookAt = new global::UnityEngine.Vector3(10f, 20f, 30f);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = fixedCameraLookAt;
            lastUnityPivotField.SetValue(state, fixedCameraLookAt);

            var before = (Omni.Logical.Position3)pivotField.GetValue(state);

            // オービット・角度入力欄からの明示的な回転設定を模す。pivot自体は動かさず、
            // 回転だけを変える（isNativeFlying=falseで呼ぶ）。
            global::UnityEngine.Quaternion newRotation = global::UnityEngine.Quaternion.Euler(0f, 5f, 0f);
            m_SceneView.rotation = newRotation;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, false });

            var after = (Omni.Logical.Position3)pivotField.GetValue(state);
            Assert.That(Omni.Logical.Position3.TryDifference(after, before, out Omni.Logical.Vector3 diff), Is.True);
            float movedMetres = LengthAsFloat(diff);
            Assert.That(
                movedMetres, Is.LessThan(0.01f),
                "飛行中でないなら、pivotが動いていないのに回転だけを変えても正本は動いてはいけません" +
                $"（実測: {movedMetres}m動きました）。");
        }

        /// <summary>
        /// 実機で観測した暴走（<c>OmniFreeFlightDriver</c>のNative速度抑止漏れにより、
        /// Unity純正のFPS分岐が入力なしにpivotへ書き込み続けた事例）の直接の回帰テストです。
        /// 旋回半径・cameraDistanceがどちらも小さいのに、桁で大きすぎるdeltaが来た場合、
        /// <c>AbsorbViewportDelta</c>の安全弁（<see cref="Omni.Logical.SceneViewViewportController.
        /// TryResolveCameraMoveBoundMetres"/>）がそれを棄却し、正本を汚染してはいけません。
        /// </summary>
        [Test]
        public void RunawayDelta_IsRejectedAndDoesNotCorruptThePivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 実機の報告値と同条件（cameraDistanceが小さい＝旋回半径も小さい）にする。
            SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(0f, 0f, 0f));
            m_SceneView.size = 1f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(
                cameraDistance, Is.LessThan(10f),
                "前提: cameraDistanceが小さいこと（実機の報告値と同条件）。");

            m_SceneView.rotation = global::UnityEngine.Quaternion.identity;
            m_SceneView.pivot = global::UnityEngine.Vector3.zero;
            lastUnityPivotField.SetValue(state, global::UnityEngine.Vector3.zero);

            var before = (Omni.Logical.Position3)pivotField.GetValue(state);

            {
                // 実機で観測した暴走delta(約300万m)そのもの（Logs/Editor.logの実測値）。
                var runaway = new global::UnityEngine.Vector3(2_809_532f, -1_008_643f, 495_396f);
                m_SceneView.pivot = runaway;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, false });

                var after = (Omni.Logical.Position3)pivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(after, before, out Omni.Logical.Vector3 diff), Is.True);
                float movedMetres = LengthAsFloat(diff);
                Assert.That(
                    movedMetres, Is.LessThan(0.01f),
                    "旋回半径・cameraDistanceに対して桁で大きすぎるdeltaは棄却され、正本を" +
                    $"汚染してはいけません（実測: {movedMetres}m動きました）。");
            }
            {
                // 妥当な大きさのdelta（上界の範囲内）は、棄却されず従来どおり適用される。
                lastUnityPivotField.SetValue(state, m_SceneView.pivot);
                var beforePlausible = (Omni.Logical.Position3)pivotField.GetValue(state);

                global::UnityEngine.Vector3 plausible = m_SceneView.pivot + new global::UnityEngine.Vector3(3f, 0f, 0f);
                m_SceneView.pivot = plausible;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, false });

                var afterPlausible = (Omni.Logical.Position3)pivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterPlausible, beforePlausible, out Omni.Logical.Vector3 diffPlausible),
                    Is.True);
                float movedPlausibleMetres = LengthAsFloat(diffPlausible);
                Assert.That(
                    movedPlausibleMetres, Is.EqualTo(3f).Within(0.01f),
                    "安全弁が妥当な大きさの移動まで誤って棄却してはいけません" +
                    $"（実測: {movedPlausibleMetres}m動きました）。");
            }
        }

        /// <summary>
        /// UB-044: 標準描画で暴走deltaを棄却したときも、物理ピボットを正本の写しへ戻します。
        /// </summary>
        [Test]
        public void RunawayDelta_StandardViewport_RejectedAndPhysicalPivotReturnsToCanonical()
        {
            CreateHiddenSceneView();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView),
                Is.False,
                "前提: 標準描画（RadialCamera未選択）");
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(0f, 0f, 0f));
            m_SceneView.size = 1f;
            m_SceneView.rotation = global::UnityEngine.Quaternion.identity;
            m_SceneView.pivot = global::UnityEngine.Vector3.zero;
            lastUnityPivotField.SetValue(state, global::UnityEngine.Vector3.zero);
            var before = (Omni.Logical.Position3)pivotField.GetValue(state);

            m_SceneView.pivot = new global::UnityEngine.Vector3(2_809_532f, -1_008_643f, 495_396f);
            absorb.Invoke(null, new object[] { m_SceneView, state, false, global::UnityEngine.Vector3.zero, false });
            var after = (Omni.Logical.Position3)pivotField.GetValue(state);
            {
                //暴走deltaは棄却され、正本は動かないテスト（仮想ビューポートの安全弁と同じ）
                Assert.That(
                    Omni.Logical.Position3.TryDifference(after, before, out Omni.Logical.Vector3 diff), Is.True);
                Assert.That(LengthAsFloat(diff), Is.LessThan(0.01f));
            }
            {
                //標準描画でも物理ピボットは正本の写しへ戻り、動いた物理ピボットが取り残されないテスト
                Assert.That(after.TryToFloat3(out float3 canonical), Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Distance(
                        m_SceneView.pivot, new global::UnityEngine.Vector3(canonical.x, canonical.y, canonical.z)),
                    Is.LessThan(0.001f),
                    $"物理ピボット={m_SceneView.pivot}、正本={canonical}");
            }
        }

        /// <summary>
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、<c>OnSceneGui</c>を通さず<c>AbsorbViewportDelta</c>を明示的な
        /// <c>isNativeFlying=true</c>で直接呼びます（<c>AbsorbViewportDelta</c>のdoc参照）。
        /// </summary>
        [Test]
        public void NativeFlying_AccumulatesTranslationAcrossMultipleFramesWithoutDeadlock()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(apply, Is.Not.Null);
            Assert.That(absorb, Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす（既存テストと同じ手順）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetPivotViaReflection(
                m_SceneView, CreatePositionFromUnity(outsideLimit, 0f, 0f));
            apply.Invoke(null, new[] { m_SceneView, state, (object)global::UnityEngine.Vector3.zero, false });

            FieldInfo pivotField = state.GetType().GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            var frozen = (Omni.Logical.Position3)pivotField.GetValue(state);

            // フレーム1: ピン留め直後にネイティブ飛行(isNativeFlying=true)が実際にpivotを
            // 動かした状況を模す。再構築による絶対座標のジャンプ(0→100)は破棄されるはずである。
            m_SceneView.pivot = new global::UnityEngine.Vector3(100f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });
            var afterFrame1 = (Omni.Logical.Position3)pivotField.GetValue(state);
            Assert.That(
                Omni.Logical.Position3.TryDifference(afterFrame1, frozen, out Omni.Logical.Vector3 frame1Diff),
                Is.True);
            Assert.That(
                frame1Diff.X, Is.EqualTo(Omni.Logical.Scalar.Zero),
                "ピン留め直後の1フレーム目は、再構築による絶対座標のジャンプを破棄しなければ" +
                "なりません。");

            // フレーム2・3: 飛行中の実際の並進(各+50m)は、デッドロックせず正本へ蓄積される
            // はずである。
            m_SceneView.pivot += new global::UnityEngine.Vector3(50f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });
            m_SceneView.pivot += new global::UnityEngine.Vector3(50f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });
            var afterFrame3 = (Omni.Logical.Position3)pivotField.GetValue(state);

            Assert.That(
                Omni.Logical.Position3.TryDifference(afterFrame3, frozen, out Omni.Logical.Vector3 totalDiff),
                Is.True);
            Assert.That(
                totalDiff.X, Is.EqualTo(CreateScalar(100f)),
                "飛行中はフレーム2以降の並進(合計100m)がそのまま正本へ蓄積されなければ" +
                "なりません。デッドロックすると1フレーム目以降ずっと0のまま凍結します" +
                $"（実測: {totalDiff.X}m）。");
        }

        [Test]
        public void PendingViewSync_IsConsumedOnce()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("PendingViewSync Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                referenceObject.transform.position = new global::UnityEngine.Vector3(10f, 20f, 30f);
                referenceObject.transform.rotation = global::UnityEngine.Quaternion.Euler(5f, 15f, 0f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;
                viewState.PendingViewSync = true;

                InvokeOnSceneGui(m_SceneView);

                Assert.That(
                    viewState.PendingViewSync, Is.False, "1回読んだら即座に消費されるはずです。");
                Assert.That(
                    m_SceneView.rotation, Is.EqualTo(referenceCamera.transform.rotation),
                    "1フレーム目は基準カメラの回転へ合わせるはずです。");

                // 2フレーム目: 手動オービットと同じ状況(回転を変える)を模す。
                // 同期は既に消費済みなので、上書きされずそのまま残るはずである。
                global::UnityEngine.Quaternion manualRotation = global::UnityEngine.Quaternion.Euler(45f, 90f, 0f);
                m_SceneView.rotation = manualRotation;
                InvokeOnSceneGui(m_SceneView);

                Assert.That(
                    m_SceneView.rotation, Is.EqualTo(manualRotation),
                    "同期済み後の手動回転は、無言で基準カメラへ戻されてはいけません" +
                    "（かつての持続的なSyncViewToCameraトグルが持っていた不具合の回帰テスト）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        private static global::UnityEngine.Vector3 ToVector3(in Omni.Logical.Position3 position)
        {
            Assert.That(position.TryToFloat3(out Unity.Mathematics.float3 value), Is.True);
            return new global::UnityEngine.Vector3(value.x, value.y, value.z);
        }

        [Test]
        public void ExternalNavigationSurfaces_ReturnsNearestHitAndForgetsDisposed()
        {
            // 外部の面は、登録した中で最も近い当たりを返し、外したものは使わない。
            using (Omni.ExternalNavigationSurfaces.Register((double ox, double oy, double oz, double dx, double dy, double dz, out double d) => { d = 900.0; return true; }))
            {
                System.IDisposable near = Omni.ExternalNavigationSurfaces.Register(
                    (double ox, double oy, double oz, double dx, double dy, double dz, out double d) => { d = 300.0; return true; });
                Assert.That(Omni.ExternalNavigationSurfaces.TryCast(0, 0, 0, 0, 0, 1, out double distance), Is.True);
                Assert.That(distance, Is.EqualTo(300.0));
                near.Dispose();
                near.Dispose();
                Assert.That(Omni.ExternalNavigationSurfaces.TryCast(0, 0, 0, 0, 0, 1, out distance), Is.True);
                Assert.That(distance, Is.EqualTo(900.0));
            }

            Assert.That(Omni.ExternalNavigationSurfaces.TryCast(0, 0, 0, 0, 0, 1, out _), Is.False);
        }

        [Test]
        public void WheelAnchor_UsesExternalSurfaceUnderCursorAtItsDistance()
        {
            // 何も選択していないホイールは、カーソルの視線が外部の面（Earth2 の地表など）に当たる点へ近づく。
            // 1 段の移動量はその距離に比例する（以前は前方 1 m の Pivot が基準で、地球の規模では 1 段 1.5 cm のままだった）。
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            const double SurfaceDistance = 4000.0;
            using (Omni.ExternalNavigationSurfaces.Register(
                       (double ox, double oy, double oz, double dx, double dy, double dz, out double d) => { d = SurfaceDistance; return true; }))
            {
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(m_SceneView, out Omni.Logical.Position3 eye),
                    Is.True);
                var center = new global::UnityEngine.Vector2(
                    m_SceneView.camera.pixelWidth * 0.5f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f),
                    m_SceneView.camera.pixelHeight * 0.5f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f));
                Assert.That(
                    OmniNavigationAnchorResolver.TryResolveExternalSurfaceAnchor(
                        m_SceneView, viewState, center, out OmniNavigationAnchor anchor),
                    Is.True);
                Assert.That(anchor.Source, Is.EqualTo(OmniNavigationAnchorSource.PointerHit));
                Assert.That(Omni.Logical.Position3.TryDifference(anchor.Position, eye, out Omni.Logical.Vector3 toAnchor), Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toAnchor, out Omni.Logical.Scalar length), Is.True);
                Assert.That(length.TryToDouble(out double meters), Is.True);
                Assert.That(meters, Is.EqualTo(SurfaceDistance).Within(SurfaceDistance * 1e-4));
                Assert.That(
                    OmniNavigationMath.ResolveWheelApproachStepRatio(anchor.Source),
                    Is.Not.EqualTo(OmniNavigationMath.StandardWheelApproachStepRatio),
                    "カーソル下の面へは、Pivot の標準の割合ではなく、設定の 1 ノッチの接近の割合で近づく。");
            }
        }

        [Test]
        public void WheelAnchor_ApproachesSelectionBehindTheViewWithoutRotating()
        {
            // 選択対象がカメラの背後にあっても、ホイールは選択対象へ接近・離脱し、向きは変えない。
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            Object previousSelection = Selection.activeObject;
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        m_SceneView, out Omni.Logical.Position3 eye),
                    Is.True);
                global::UnityEngine.Quaternion rotation = m_SceneView.rotation;
                global::UnityEngine.Vector3 behind = rotation * global::UnityEngine.Vector3.back * 50f;
                target.transform.position = ToVector3(eye) + behind;
                Selection.activeObject = target;

                Assert.That(
                    OmniNavigationAnchorResolver.TryResolveWheel(
                        m_SceneView, viewState, new global::UnityEngine.Vector2(10f, 10f),
                        out OmniNavigationAnchor anchor, out bool deferToUnity),
                    Is.True);
                Assert.That(deferToUnity, Is.False);
                Assert.That(anchor.Source, Is.EqualTo(OmniNavigationAnchorSource.ActiveSelection),
                    "背後の選択対象でも、アンカーは選択対象でなければなりません。");
                Assert.That(
                    Omni.Logical.Position3.TryDifference(anchor.Position, eye, out Omni.Logical.Vector3 toTarget),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toTarget, out Omni.Logical.Scalar before), Is.True);

                // 接近: 目が選択対象へ近づく。向きは同じ回転を渡して変えない。
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        anchor, eye, rotation, 0d, eye, 10,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution approached),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(anchor.Position, approached.Eye, out Omni.Logical.Vector3 toApproached),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toApproached, out Omni.Logical.Scalar after), Is.True);
                Assert.That(after < before, Is.True, "背後の選択対象へ接近しなければなりません。");

                // 離脱: 目が選択対象から離れる。
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        anchor, eye, rotation, 0d, eye, -10,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution retreated),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(anchor.Position, retreated.Eye, out Omni.Logical.Vector3 toRetreated),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toRetreated, out Omni.Logical.Scalar farther), Is.True);
                Assert.That(farther > before, Is.True, "背後の選択対象から離れなければなりません。");
                Assert.That(m_SceneView.rotation, Is.EqualTo(rotation), "ホイールは向きを変えません。");
            }
            finally
            {
                Selection.activeObject = previousSelection;
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void FollowSourceCamera_FollowsPositionOnlyAndKeepsManualRotation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("FollowSourceCamera Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                referenceObject.transform.SetPositionAndRotation(
                    new global::UnityEngine.Vector3(10f, 20f, 30f),
                    global::UnityEngine.Quaternion.Euler(5f, 15f, 0f));

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                // XYZ視点ギズモで向きを変えたのと同じ状況。位置の追従はこの向きを書き換えません。
                global::UnityEngine.Quaternion manual = global::UnityEngine.Quaternion.Euler(0f, 90f, 0f);
                m_SceneView.rotation = manual;
                viewState.FollowSourceCamera = true;
                InvokeOnSceneGui(m_SceneView);

                // 設定元カメラが動いたら、次のフレームで目の位置だけが追従するはずです。
                var movedPosition = new global::UnityEngine.Vector3(-40f, 5f, 70f);
                referenceObject.transform.SetPositionAndRotation(
                    movedPosition, global::UnityEngine.Quaternion.Euler(45f, 0f, 0f));
                InvokeOnSceneGui(m_SceneView);

                Assert.That(viewState.FollowSourceCamera, Is.True, "追従は消費されません。");
                Assert.That(
                    global::UnityEngine.Quaternion.Angle(m_SceneView.rotation, manual), Is.LessThan(0.01f),
                    "位置の追従が向きを書き換えています。");
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        m_SceneView, out Omni.Logical.Position3 eye),
                    Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Distance(ToVector3(eye), movedPosition),
                    Is.LessThan(1e-3f),
                    "目の位置が設定元カメラへ追従していません。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        [Test]
        public void PendingRotationSync_AlignsRotationOnceAndKeepsEye()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("PendingRotationSync Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                global::UnityEngine.Quaternion target = global::UnityEngine.Quaternion.Euler(20f, 60f, 0f);
                referenceObject.transform.SetPositionAndRotation(
                    new global::UnityEngine.Vector3(500f, 0f, 0f), target);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;
                InvokeOnSceneGui(m_SceneView);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        m_SceneView, out Omni.Logical.Position3 eyeBefore),
                    Is.True);

                viewState.PendingRotationSync = true;
                InvokeOnSceneGui(m_SceneView);

                Assert.That(viewState.PendingRotationSync, Is.False, "1回読んだら消費されるはずです。");
                Assert.That(
                    global::UnityEngine.Quaternion.Angle(m_SceneView.rotation, target), Is.LessThan(0.01f));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        m_SceneView, out Omni.Logical.Position3 eyeAfter),
                    Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Distance(
                        ToVector3(eyeAfter), ToVector3(eyeBefore)),
                    Is.LessThan(1e-3f),
                    "向きだけを合わせる操作で目の位置が動きました。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        [Test]
        public void TryMoveCamera_UpdatesPivotInBothViewportModes()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            // TryGetLogicalCameraPositionはsceneView.camera.transform.positionを読みますが、
            // これはUnityの実描画サイクル（SetupCamera）でしかpivotから再計算されず、
            // ヘッドレスなEditModeテストでは更新されません。そのため往復の検証は
            // 正本(state.LogicalPivot)を直接リフレクションで読むことで行います。
            FieldInfo pivotField = state.GetType().GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);

            // cameraDistanceを0でない値にする。0だと今回直した非対称
            // （書き込みがcameraDistanceぶんのオフセットを含む）が見た目上そろってしまい、
            // 回帰があっても素通りしてしまう。
            m_SceneView.size = 10f;
            Assert.That(m_SceneView.cameraDistance, Is.GreaterThan(0f));

            global::UnityEngine.Quaternion rotation = global::UnityEngine.Quaternion.Euler(10f, 20f, 0f);
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);

            {
                //仮想ビューポート有効（対数Scene View）時。
                viewState.SceneViewMode = SceneViewWarpMode.Radial;
                Omni.Logical.Position3 requested = CreatePosition(123f, 45f, -67f);

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                global::UnityEngine.Vector3 pivotOffset = rotation *
                    new global::UnityEngine.Vector3(0f, 0f, m_SceneView.cameraDistance);
                var pivot = (Omni.Logical.Position3)pivotField.GetValue(state);
                AssertPositionOffset(pivot, requested, pivotOffset);
            }
            {
                //非仮想ビューポート（Unity標準Scene Viewモード）時。
                //以前はこちらだけstate.LogicalPivotを更新し忘れており、入力した位置が
                //どんな値でも正本へ反映されなかった（実機で確認済みの不具合。
                //Omniオーバーレイの位置入力欄が常に元の値へ戻って見える原因だった）。
                viewState.SceneViewMode = SceneViewWarpMode.Unity;
                Omni.Logical.Position3 requested = CreatePosition(200f, -30f, 400f);

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                global::UnityEngine.Vector3 pivotOffset = rotation *
                    new global::UnityEngine.Vector3(0f, 0f, m_SceneView.cameraDistance);
                var pivot = (Omni.Logical.Position3)pivotField.GetValue(state);
                AssertPositionOffset(pivot, requested, pivotOffset);
            }
        }

        /// <summary>
        /// 平行投影プレビューの論理ワープ原点は、Unityの絶対floatカメラ位置ではなく
        /// Scene Viewの論理カメラ正本へ深度offsetだけを加えます。
        /// </summary>
        [Test]
        public void TryResolveWarpOrigin_HugeCameraUsesViewportState()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.pivot = global::UnityEngine.Vector3.zero;
            m_SceneView.camera.transform.SetPositionAndRotation(
                global::UnityEngine.Vector3.zero, global::UnityEngine.Quaternion.identity);
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            Omni.Logical.Position3 logicalCamera = CreatePosition(
                12_466_300f, -1_890_358f, 11_746_700f);

            // ViewportState.LogicalPivotは注視点であり、論理カメラ位置そのものではありません。
            // Unity 6.5のhidden SceneViewは生成直後から非ゼロのcameraDistanceを持つため、
            // LogicalPivotへlogicalCameraを直接代入すると、その標準offsetぶんだけ期待値がずれます。
            // 本番と同じ入口で論理カメラを配置し、pivot＋offsetの契約を保ったfixtureにします。
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    m_SceneView, logicalCamera, global::UnityEngine.Quaternion.identity),
                Is.True);
            viewState.OrthoWarpDepthOffset = 7.25f;

            Assert.That(
                OrthoWarpCameraSelection.TryResolveWarpOrigin(
                    m_SceneView, viewState, out Omni.Logical.Position3 resolved),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(resolved, logicalCamera,
                    out Omni.Logical.Vector3 actualOffset),
                Is.True);
            Assert.That(actualOffset.X, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(actualOffset.Y, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(actualOffset.Z, Is.EqualTo(CreateScalar(7.25f)));
        }

        /// <summary>
        /// <see cref="Omni.Logical.SceneViewViewportController.TryReconstructObserverModePivot"/>が
        /// <see cref="Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot"/>の
        /// 厳密な逆写像であることを確認します。
        /// </summary>
        [Test]
        public void TryReconstructObserverModePivot_IsInverseOfTryResolveObserverModeGizmoPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("Observer Unmap Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                referenceObject.transform.position = new global::UnityEngine.Vector3(100f, 200f, 300f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                Omni.Logical.Position3 original = CreatePositionFromUnity(
                    100f + 5_000_000f, 200f, 300f);
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);

                // cameraDistance相当の非ゼロオフセットを使う。0のままだと
                // カメラ位置基準への変更（見回し不変のための修正）を素通りしてしまう。
                var physicalCameraOffset = new global::UnityEngine.Vector3(0f, 0f, -42f);

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                        viewState, m_SceneView, context, original, physicalCameraOffset,
                        out global::UnityEngine.Vector3 physicalPivot),
                    Is.True);

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryReconstructObserverModePivot(
                        viewState, m_SceneView, context, physicalPivot, physicalCameraOffset,
                        out Omni.Logical.Position3 recovered),
                    Is.True);

                // 許容誤差はベクトル全体の大きさ(≈5,000,000m)基準で決める。Y/Zはoriginal自体は
                // 小さい値だが、圧縮は「方向＋全体の大きさ」を経由するため、丸め誤差はどの成分にも
                // 全体の大きさに比例して現れる（RadialSettingsTests.TryMap_TryUnmap_RoundTripsが
                // 使う相対許容誤差 d*1e-6 と同じ考え方）。
                float tolerance = Mathf.Max(1f, Mathf.Abs(ScalarAsFloat(original.Value.X)) * 1e-5f);
                Assert.That(
                    ScalarAsFloat(recovered.Value.X),
                    Is.EqualTo(ScalarAsFloat(original.Value.X)).Within(tolerance),
                    "TryUnmapはTryMapの厳密な逆写像であるべきです。");
                Assert.That(
                    ScalarAsFloat(recovered.Value.Y),
                    Is.EqualTo(ScalarAsFloat(original.Value.Y)).Within(tolerance));
                Assert.That(
                    ScalarAsFloat(recovered.Value.Z),
                    Is.EqualTo(ScalarAsFloat(original.Value.Z)).Within(tolerance));
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードで安全域を超えた位置にいるとき、ネイティブ飛行(RMB+WASD)の
        /// 物理ピボット移動が、生の1:1加算ではなく<b>その地点の局所倍率で割り戻した</b>
        /// 論理メートルとして正本へ反映されることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 回帰対象は2方向あります。<b>下側</b>: 対数圧縮の深い位置（論理距離が安全域の5倍）では
        /// 圧縮曲線の微分が極端に小さいため、物理1m相当の移動は論理座標では遥かに大きい移動に
        /// 対応します。生差分をそのまま論理メートルとして加算する実装だと<c>movedMetres</c>は
        /// 1m程度にしかならず、「WASDで動いても見た目もLogicalもほぼ変わらない」不具合になります。
        /// </para>
        /// <para>
        /// <b>上側</b>: 逆に、物理ピボット全体を<c>RadialSettings.TryUnmap</c>で逆写像すると、
        /// 逆写像が指数関数であるために圧縮空間の差分がそのまま指数へ入り、1手ごとに桁が飛びます
        /// （実機の<c>verify-sceneview:observer-absorb</c>で 1.7e21 → 1.9e36 → 2.1e51 m を観測）。
        /// このテストは以前その厳密な逆写像を期待値にしていましたが、契約は
        /// <b>現在位置での一次近似（局所倍率での割り戻し）</b>へ変わりました。期待値は本番の
        /// 関数を呼ばず、カーブの数値微分から独立に組み立てます。
        /// </para>
        /// </remarks>
        [Test]
        public void ObserverWarped_AbsorbsFlightDeltaThroughLocalScaleInsteadOfRawAddition()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Absorb Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                RadialCamera driverComponent = referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                Omni.Logical.Position3 before = CreatePositionFromUnity(limit * 5f, 0f, 0f);
                SetPivotViaReflection(m_SceneView, before);

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                apply.Invoke(null, new object[] { m_SceneView, state, global::UnityEngine.Vector3.zero, false });

                FieldInfo pathField = state.GetType().GetField(
                    "PivotWritePath", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(pathField, Is.Not.Null);
                Assert.That(
                    pathField.GetValue(state).ToString(), Is.EqualTo("ObserverWarped"),
                    "前提: 安全域を大きく超えた位置では基準カメラ圧縮経路が使われるはずです。");

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot safeBeforeSnapshot),
                    Is.True);

                // 参照カメラは原点、proxyも小さいworld座標なのでfloat32 ULPは十分細かい。
                // 0.1mは既定の放射局所上限(S/4)未満かつ8 ULP超の、安全な局所入力である。
                global::UnityEngine.Vector3 warpedPivotBefore = m_SceneView.pivot;

                // WASD 1フレームの小さい局所移動を模す（圧縮後の座標系での移動）。
                var movement = new global::UnityEngine.Vector3(0.1f, 0f, 0f);
                RecordNativeSceneViewPanInput(m_SceneView);
                m_SceneView.pivot = warpedPivotBefore + movement;

                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(absorb, Is.Not.Null);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot safeAfterSnapshot),
                    Is.True);
                Assert.That(
                    safeAfterSnapshot.ObserverWarpedRejectedDeltaCount,
                    Is.EqualTo(safeBeforeSnapshot.ObserverWarpedRejectedDeltaCount),
                    "小さい局所fixtureの入力を安全拒否してはいけません。");

                FieldInfo pivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var actual = (Omni.Logical.Position3)pivotField.GetValue(state);

                // 期待値は本番の関数を一切呼ばず、カーブの数値微分だけから独立に組み立てる
                // （同じ関数で突き合わせると恒真な検査になるため）。
                // 圧縮空間で movement だけ動いたなら、論理移動量は movement / f'(d) になる。
                RadialSettings curve = RadialSettings.FromDriver(driverComponent);
                Assert.That(
                    Omni.Logical.Scalar.TryFromFloat(
                        referenceCamera.transform.position.x, out Omni.Logical.Scalar referenceX),
                    Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TrySubtract(before.Value.X, referenceX, out Omni.Logical.Scalar distanceBefore),
                    Is.True);
                float distanceBeforeMetres = ScalarAsFloat(distanceBefore);
                float hMetres = Mathf.Max(Mathf.Abs(distanceBeforeMetres) * 1e-4f, 1e-6f);
                Omni.Logical.Scalar h = CreateScalar(hMetres);
                Assert.That(
                    Omni.Logical.Scalar.TrySubtract(distanceBefore, h, out Omni.Logical.Scalar lowerCandidate),
                    Is.True);
                Omni.Logical.Scalar lower = lowerCandidate.IsNegative ? Omni.Logical.Scalar.Zero : lowerCandidate;
                Assert.That(
                    Omni.Logical.Scalar.TryAdd(distanceBefore, h, out Omni.Logical.Scalar upper),
                    Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TrySubtract(upper, lower, out Omni.Logical.Scalar sampleSpan),
                    Is.True);
                Assert.That(curve.TryMapDistance(lower, out float mappedLower), Is.True);
                Assert.That(curve.TryMapDistance(upper, out float mappedUpper), Is.True);
                float slope = (mappedUpper - mappedLower) / ScalarAsFloat(sampleSpan);
                Assert.That(slope, Is.GreaterThan(0f));

                float expectedMoved = movement.x / slope;
                Assert.That(
                    Omni.Logical.Scalar.TrySubtract(actual.Value.X, before.Value.X, out Omni.Logical.Scalar moved),
                    Is.True);
                float movedMetres = ScalarAsFloat(moved);

                // 局所倍率は現在位置での一次近似なので厳密には一致しない。素朴な逆写像との差は
                // 10桁以上あるため、この幅でも「厳密な逆写像へ戻す」回帰は確実に捕まえられる。
                Assert.That(
                    movedMetres, Is.EqualTo(expectedMoved).Within(Mathf.Abs(expectedMoved) * 0.25f),
                    "ObserverWarped経路では、圧縮空間の差分をその地点の局所倍率で割り戻した" +
                    $"論理メートルが正本へ加算されなければなりません（期待 {expectedMoved}m）。" +
                    "桁で外れているなら、物理ピボット全体をTryUnmapで逆写像する実装へ" +
                    "戻っている疑いがあります。");
                Assert.That(
                    Mathf.Abs(movedMetres), Is.GreaterThan(100f),
                    "この深さの対数圧縮域では、物理1m相当の移動は論理座標で遥かに大きい移動に" +
                    "対応するはずです。100m未満なら生の1:1加算のまま（回帰）である疑いがあります" +
                    $"（実測: {movedMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 非原点のObserverを中心とする場合でも、圧縮空間の混合方向差分を放射・接線の
        /// 局所倍率へ分解して吸収することを確認します。
        /// </summary>
        /// <remarks>
        /// 期待値は本番の逆ヤコビアンを呼ばず、実カメラ位置と実際に選ばれたObserver中心を
        /// 基準に、<see cref="RadialSettings.TryMap"/>の中心差分から独立に求めます。これにより
        /// 「原点を中心とみなす」「入力方向を単一倍率で戻す」回帰を捕捉します。
        /// </remarks>
        [Test]
        public void ObserverWarped_AbsorbsMixedDeltaAroundNonOriginObserverThroughInverseJacobian()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Non Origin Jacobian Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                RadialCamera driverComponent = referenceObject.AddComponent<RadialCamera>();

                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                referenceCamera.transform.position = new global::UnityEngine.Vector3(
                    -limit * 0.20f, limit * 0.15f, limit * 0.10f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                Omni.Logical.Position3 beforePivot = CreatePositionFromUnity(
                    limit * 5.0f, limit * 2.0f, -limit * 3.0f);
                SetPivotViaReflection(m_SceneView, beforePivot);

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);
                global::UnityEngine.Vector3 physicalCameraOffset =
                    Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(m_SceneView);
                apply.Invoke(null, new object[] { m_SceneView, state, physicalCameraOffset, false });

                FieldInfo pathField = state.GetType().GetField(
                    "PivotWritePath", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(pathField, Is.Not.Null);
                Assert.That(pathField.GetValue(state).ToString(), Is.EqualTo("ObserverWarped"));

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot mixedBeforeSnapshot),
                    Is.True);

                // referenceCameraは約20万mに留め、proxy座標のULPは十分細かい。下の混合差分は
                // 放射/接線それぞれの局所上限未満かつ8 ULP超なので、安全拒否ではなく数値吸収を
                // 期待するfixtureである。
                // +Xだけでは、誤って単一倍率を使っても相対方向次第で見逃す。3軸を混ぜ、
                // Observer中心から見て放射・接線の両方を確実に含む入力にする。
                global::UnityEngine.Vector3 mappedMovement = new global::UnityEngine.Vector3(0.80f, -0.35f, 0.50f);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        m_SceneView, out Omni.Logical.Position3 beforeCamera),
                    Is.True);
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);
                Assert.That(
                    Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        viewState, m_SceneView, in context, out Omni.Logical.Position3 observerCenter),
                    Is.True);
                Assert.That(
                    TryPredictObserverInverseJacobianForTest(
                        RadialSettings.FromDriver(driverComponent), beforeCamera, observerCenter,
                        mappedMovement, out Omni.Logical.Vector3 expectedDelta),
                    Is.True,
                    "数値ヤコビアンによる独立期待値を構築できませんでした。");

                RecordNativeSceneViewPanInput(m_SceneView);
                m_SceneView.pivot += mappedMovement;
                absorb.Invoke(null, new object[] { m_SceneView, state, true, physicalCameraOffset, true });
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot mixedAfterSnapshot),
                    Is.True);
                Assert.That(
                    mixedAfterSnapshot.ObserverWarpedRejectedDeltaCount,
                    Is.EqualTo(mixedBeforeSnapshot.ObserverWarpedRejectedDeltaCount),
                    "安全な混合局所差分をrejectしてはいけません。");

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        m_SceneView, out Omni.Logical.Position3 actualCamera),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(actualCamera, beforeCamera, out Omni.Logical.Vector3 actualDelta),
                    Is.True);
                Assert.That(
                    TryMeasureObserverJacobianRelativeErrorForTest(
                        actualDelta, expectedDelta, out float relativeError),
                    Is.True);

                // 中心差分の刻みは相対距離の1e-4、Scene Viewの入力はfloatである。35%はこの
                // 量子化・一次近似を許容しつつ、中心取り違え・単一倍率・指数逆写像では十分に
                // 逸脱するため、数式そのものを共有せずに実装回帰を固定できる。
                Assert.That(
                    relativeError, Is.LessThanOrEqualTo(0.35f),
                    "非原点Observerでの混合差分は、実カメラ位置における局所逆ヤコビアンと" +
                    $"一致しなければなりません（相対誤差={relativeError:G4}, " +
                    $"実際={actualDelta}, 期待={expectedDelta}）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }
        /// <summary>
        /// ObserverWarpedの物理proxyがUnity内部で丸め直されても論理正本を動かさず、
        /// 実際の視点入力だけを吸収することを確認します。
        /// </summary>
        /// <remarks>
        /// Observer proxyは遠方のfloat座標になり得るため、setter後のLayout/Repaintで入力なしの
        /// pivot差分が発生します。この差分を局所逆ヤコビアンへ入れると、数mの丸めが巨大な論理
        /// 移動へ増幅されます。一方、同じフレーム境界でもMMB Panが観測されていれば差分を捨てて
        /// はいけません。入力後のReconcileが次の無入力丸めに対して再び基底同期を有効化することまで
        /// この回帰で固定します。
        /// </remarks>
        [Test]
        public void ObserverWarped_ProxySettlePreservesStateAndNativeInputStillApplies()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Proxy Settle Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 5f, limit * 2f, -limit * 3f));

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo logicalPivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                FieldInfo basisSyncField = state.GetType().GetField(
                    "ObserverWarpedBasisSyncPending",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);
                Assert.That(logicalPivotField, Is.Not.Null);
                Assert.That(basisSyncField, Is.Not.Null);

                global::UnityEngine.Vector3 physicalCameraOffset =
                    Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(m_SceneView);
                apply.Invoke(null, new object[] { m_SceneView, state, physicalCameraOffset, false });
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot initialSnapshot),
                    Is.True);
                Assert.That(initialSnapshot.PivotWritePath.ToString(), Is.EqualTo("ObserverWarped"));
                Omni.Logical.Position3 beforeSettle = (Omni.Logical.Position3)logicalPivotField.GetValue(state);

                // 入力なしのsetter後丸めを模す。これは実移動ではないので正本は不変でなければならない。
                m_SceneView.pivot += new global::UnityEngine.Vector3(0.5f, -0.25f, 0.125f);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, false,
                });
                Omni.Logical.Position3 afterIdleSettle = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(afterIdleSettle.Value.X, Is.EqualTo(beforeSettle.Value.X));
                Assert.That(afterIdleSettle.Value.Y, Is.EqualTo(beforeSettle.Value.Y));
                Assert.That(afterIdleSettle.Value.Z, Is.EqualTo(beforeSettle.Value.Z));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        m_SceneView,
                        out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot settledSnapshot),
                    Is.True);
                Assert.That(
                    settledSnapshot.LastUnityPivot, Is.EqualTo(m_SceneView.pivot),
                    "無入力のproxy丸めは、LogicalPivotではなく次フレームの差分基準だけを更新します。");

                // programmatic入力を受理しても、setterが差分を生まなかったなら基底同期を外さない。
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMarkProgrammaticViewportManipulation(
                        m_SceneView),
                    Is.True);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, false,
                });
                Omni.Logical.Position3 afterZeroDeltaInput = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(afterZeroDeltaInput.Value.X, Is.EqualTo(afterIdleSettle.Value.X));
                Assert.That(afterZeroDeltaInput.Value.Y, Is.EqualTo(afterIdleSettle.Value.Y));
                Assert.That(afterZeroDeltaInput.Value.Z, Is.EqualTo(afterIdleSettle.Value.Z));
                Assert.That(
                    (bool)basisSyncField.GetValue(state), Is.True,
                    "差分ゼロの受理済み入力では、次のproxy丸めを守る基底同期を解除してはいけません。");

                // 実際のMMB Panを入力イベントとして先に記録する。Apply直後の最初の入力も失ってはならない。
                RecordNativeSceneViewPanInput(m_SceneView);
                m_SceneView.pivot += new global::UnityEngine.Vector3(0.75f, -0.25f, 0.5f);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, false,
                });
                Omni.Logical.Position3 afterNativePan = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterNativePan, afterIdleSettle, out Omni.Logical.Vector3 nativePanDelta),
                    Is.True);
                Assert.That(
                    LengthAsFloat(nativePanDelta), Is.GreaterThan(1f),
                    "実入力を伴うObserverWarpedのPanは、proxy同期として捨ててはいけません。");
                Assert.That(
                    (bool)basisSyncField.GetValue(state), Is.True,
                    "実入力後のReconcileは、次のsetter由来丸めを守るため基底同期を再度有効化します。");

                // 実入力後にApplyが書いたproxyも、次の無入力Layoutで論理正本を動かしてはいけない。
                m_SceneView.pivot += new global::UnityEngine.Vector3(-0.25f, 0.125f, 0.5f);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, false,
                });
                Omni.Logical.Position3 afterReconciledSettle = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(afterReconciledSettle.Value.X, Is.EqualTo(afterNativePan.Value.X));
                Assert.That(afterReconciledSettle.Value.Y, Is.EqualTo(afterNativePan.Value.Y));
                Assert.That(afterReconciledSettle.Value.Z, Is.EqualTo(afterNativePan.Value.Z));
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// InputBridgeがUnavailableでUnity標準FPS飛行へ委譲された場合も、保持キーによる
        /// 2フレーム目以降の差分をObserver proxy丸めとして捨てないことを確認します。
        /// </summary>
        /// <remarks>
        /// Tools.viewToolがFPSのまま残るだけでは実入力とみなさず、実際のKeyDown/KeyUpから得た
        /// 保持マスクだけを次Layoutへ再通知します。InputBridgeがActiveなら既存FreeFlightが正本を
        /// 直接更新するため、このテストはisNativeFallback=trueを明示します。
        /// </remarks>
        [Test]
        public void ObserverWarped_HeldNativeFlightKeyRearmsInputAcrossLayouts()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            ViewTool originalViewTool = Tools.viewTool;
            var referenceObject = new GameObject("ObserverWarped Held Native Flight Test Reference Camera");
            try
            {
                Tools.viewTool = ViewTool.FPS;
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetPivotViaReflection(m_SceneView, CreatePositionFromUnity(limit * 5f, 0f, 0f));

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo logicalPivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                FieldInfo inputPendingField = state.GetType().GetField(
                    "NativeViewportInputPending",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);
                Assert.That(logicalPivotField, Is.Not.Null);
                Assert.That(inputPendingField, Is.Not.Null);

                global::UnityEngine.Vector3 physicalCameraOffset =
                    Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(m_SceneView);
                apply.Invoke(null, new object[] { m_SceneView, state, physicalCameraOffset, false });

                var keyDown = new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.W,
                };
                Omni.Logical.SceneViewViewportController.RecordNativeViewportManipulation(
                    m_SceneView, keyDown);
                Assert.That((bool)inputPendingField.GetValue(state), Is.True);

                Omni.Logical.Position3 before = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                m_SceneView.pivot += new global::UnityEngine.Vector3(0.5f, 0f, 0f);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, true,
                });
                Omni.Logical.Position3 afterFirstLayout = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterFirstLayout, before, out Omni.Logical.Vector3 firstDelta),
                    Is.True);
                Assert.That(LengthAsFloat(firstDelta), Is.GreaterThan(1f));

                // BridgeがIdle/ObserveNativeならNativeFlySuppressorが標準移動を止めている。
                // KeyDownの保持だけでproxy基底同期を解除してはいけない。
                Omni.Logical.SceneViewViewportController.RefreshHeldNativeFlightInput(
                    m_SceneView, isNativeFlying: true, isNativeFallback: false);
                Assert.That(
                    (bool)inputPendingField.GetValue(state), Is.False,
                    "Bridgeが標準FPSへ委譲していない間は、保持キーをUnity pivot差分の入力にしてはいけません。");

                // KeyDownは再送されない。NativeFallback相当の次Layoutでも保持キーから再通知する。
                Omni.Logical.SceneViewViewportController.RefreshHeldNativeFlightInput(
                    m_SceneView, isNativeFlying: true, isNativeFallback: true);
                Assert.That((bool)inputPendingField.GetValue(state), Is.True);
                m_SceneView.pivot += new global::UnityEngine.Vector3(0.5f, 0f, 0f);
                absorb.Invoke(null, new object[] {
                    m_SceneView, state, true, physicalCameraOffset, true,
                });
                Omni.Logical.Position3 afterSecondLayout = (Omni.Logical.Position3)logicalPivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterSecondLayout, afterFirstLayout, out Omni.Logical.Vector3 secondDelta),
                    Is.True);
                Assert.That(
                    LengthAsFloat(secondDelta), Is.GreaterThan(1f),
                    "保持中のFPSキーは、KeyDown後の2フレーム目以降も実入力として吸収されなければなりません。");

                var keyUp = new Event
                {
                    type = EventType.KeyUp,
                    keyCode = KeyCode.W,
                };
                Omni.Logical.SceneViewViewportController.RecordNativeViewportManipulation(
                    m_SceneView, keyUp);
                Omni.Logical.SceneViewViewportController.RefreshHeldNativeFlightInput(
                    m_SceneView, isNativeFlying: true, isNativeFallback: true);
                Assert.That(
                    (bool)inputPendingField.GetValue(state), Is.False,
                    "KeyUp後は残留したTools.viewTool==FPSだけで実入力を再通知してはいけません。");
            }
            finally
            {
                Tools.viewTool = originalViewTool;
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// ObserverWarped経路の吸収が、同じ移動量を何フレームに分けても実質同じ結果になる
        /// （＝経路依存で発散しない）ことを確認します。
        /// </summary>
        /// <remarks>
        /// 圧縮空間の差分をその地点の局所倍率で割り戻すのは<b>現在位置での一次近似</b>なので、
        /// 分割回数によって厳密には一致しません（分けるほど各段の基準距離が伸び、わずかに
        /// 大きく出ます）。ここで捕まえたいのはその数%のズレではなく、<b>桁が変わること</b>です。
        /// 物理ピボット全体を<c>TryUnmap</c>で逆写像していた頃は逆写像が指数関数だったため、
        /// 同じ総移動量でも分割の仕方で結果が桁で変わりました。
        /// <para>
        /// 期待値を式で書かず「同じ移動量を1回でやった結果」と突き合わせるので、
        /// 実装の数式そのものではなく<b>経路非依存性</b>という性質を直接検証できます。
        /// </para>
        /// </remarks>
        [Test]
        public void ObserverWarped_AbsorbIsIndependentOfHowTheMovementIsSplitAcrossFrames()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped MultiFrame Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                Omni.Logical.Position3 before = CreatePositionFromUnity(limit * 5f, 0f, 0f);
                SetPivotViaReflection(m_SceneView, before);

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                FieldInfo pivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);

                // 3フレームに分けて物理ピボットを動かす（飛行中を模す）。
                apply.Invoke(null, new object[] { m_SceneView, state, global::UnityEngine.Vector3.zero, false });
                for (int i = 0; i < 3; i++)
                {
                    RecordNativeSceneViewPanInput(m_SceneView);
                    m_SceneView.pivot += new global::UnityEngine.Vector3(0.3f, 0f, 0f);
                    absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });
                }

                var afterThreeFrames = (Omni.Logical.Position3)pivotField.GetValue(state);

                // 同じ総移動量(0.9)を1フレームで動かした場合と比べる。同じ開始状態から
                // やり直すため、正本を戻してから順写像を呼び直す。
                SetPivotViaReflection(m_SceneView, before);
                apply.Invoke(null, new object[] { m_SceneView, state, global::UnityEngine.Vector3.zero, false });
                RecordNativeSceneViewPanInput(m_SceneView);
                m_SceneView.pivot += new global::UnityEngine.Vector3(0.9f, 0f, 0f);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });

                var afterSingleFrame = (Omni.Logical.Position3)pivotField.GetValue(state);

                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterThreeFrames, before, out Omni.Logical.Vector3 splitDelta),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        afterSingleFrame, before, out Omni.Logical.Vector3 singleDelta),
                    Is.True);
                float splitMoved = ScalarAsFloat(splitDelta.X);
                float singleMoved = ScalarAsFloat(singleDelta.X);
                Assert.That(Mathf.Abs(singleMoved), Is.GreaterThan(0f));

                Assert.That(
                    splitMoved,
                    Is.EqualTo(singleMoved).Within(Mathf.Abs(singleMoved) * 0.25f),
                    "同じ総移動量なら、何フレームに分けても実質同じ結果にならなければなりません" +
                    $"（3分割={splitMoved}m / 1回={singleMoved}m）。桁で外れているなら、" +
                    "圧縮空間の差分を指数関数（TryUnmap）へ通す実装へ戻っている疑いがあります。");

                Assert.That(
                    Mathf.Abs(splitMoved), Is.GreaterThan(100f),
                    "3フレーム分の移動後、正本が凍結したまま（デッドロック）であってはいけません" +
                    $"（実測: {splitMoved}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラR自身が動いても、sceneView.pivot自体が不変なら、正本(LogicalPivot)は
        /// Rの移動によって変えてはいけないことを確認します（振動回帰の直接テスト）。
        /// </summary>
        /// <remarks>
        /// 当初はこのテストの逆（Rが動けば正本も追従すべき）を検証していたが、これは
        /// 「LogicalPivotは固定小数点の正本であり、ユーザーが実際にカメラを動かしたときだけ
        /// 変わるべき」という設計原則と矛盾していた。振動修正（AbsorbViewportDeltaの
        /// delta!=Vector3.zeroガード）はこの矛盾を解消する形で正しく機能しており、
        /// Rの移動への追従は表示側の順写像（TryResolveObserverModeGizmoPivot、常に現在のRを
        /// 使う）が別途担う。この分離を直接確認する。
        /// </remarks>
        [Test]
        public void ObserverWarped_PivotIsStableWhenOnlyReferenceCameraMovesWithoutPivotChange()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped MovingR Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 5f, 0f, 0f));

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                apply.Invoke(null, new object[] { m_SceneView, state, global::UnityEngine.Vector3.zero, false });

                FieldInfo pivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var before = (Omni.Logical.Position3)pivotField.GetValue(state);
                global::UnityEngine.Vector3 pivotBeforeRMoved = m_SceneView.pivot;

                // sceneView.pivotは動かさず、基準カメラR自身だけを動かす。
                referenceCamera.transform.position += new global::UnityEngine.Vector3(100f, 0f, 0f);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, global::UnityEngine.Vector3.zero, true });

                var after = (Omni.Logical.Position3)pivotField.GetValue(state);

                Assert.That(
                    after.Value.X, Is.EqualTo(before.Value.X),
                    "sceneView.pivotが不変なら、Rだけが動いても正本(Pivot)は" +
                    "変わってはいけません（正本はユーザーが実際にカメラを動かしたときだけ変わる" +
                    "固定小数点の正本であり、Rの移動への追従は表示側の順写像が別途担います）。");

                // 表示側（順写像）は正本を変えなくても常に現在のRを使って計算し直されるため、
                // Rが動いた後は元のRを基準にした物理ピボットとは異なる値を返すはずである
                // （見た目がRの移動へ追従することの確認）。
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(m_SceneView.camera);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                        viewState, m_SceneView, context, after, global::UnityEngine.Vector3.zero, out global::UnityEngine.Vector3 pivotAfterRMoved),
                    Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Distance(pivotAfterRMoved, pivotBeforeRMoved), Is.GreaterThan(1.0f),
                    "正本(Pivot)を変えなくても、Rが動けば次の順写像で表示側の物理ピボットは" +
                    "Rの新しい位置へ追従して変わるはずです。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードでも、Unity標準の見回し(FPS Look)中はカメラ位置が固定される
        /// という公式の意味論どおり、論理カメラ位置(LogicalPivot + physicalCameraOffset)が
        /// 見回しの間不変であることを確認します。
        /// </summary>
        /// <remarks>
        /// 回帰対象: pivot自身を対数圧縮の基準にしていると、FPS Look中にpivotが
        /// <c>rotation*forward*cameraDistance</c>ぶん振れるため、見回しただけで圧縮後の値が
        /// 非線形に暴れる（またはオーバーフローして正本が据え置かれる）。カメラ位置
        /// （<c>pivot + physicalCameraOffset</c>）を基準にすることで、Native経路と同じ
        /// 「見回しでは論理カメラ位置が動かない」という不変条件を保つ。
        /// </remarks>
        [Test]
        public void ObserverWarped_CameraPositionIsInvariantUnderRotationWhileFlying()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Rotation Invariance Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 5f, 0f, 0f));

                MethodInfo apply = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "ApplyViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                // カメラ位置(見回し中も固定)を模した、cameraDistance相当のオフセットで基準を作る。
                var offsetBefore = new global::UnityEngine.Vector3(0f, 0f, -50f);
                apply.Invoke(null, new object[] { m_SceneView, state, offsetBefore, false });

                FieldInfo pathField = state.GetType().GetField(
                    "PivotWritePath", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(
                    pathField.GetValue(state).ToString(), Is.EqualTo("ObserverWarped"),
                    "前提: 安全域を大きく超えた位置では基準カメラ圧縮経路が使われるはずです。");

                FieldInfo pivotField = state.GetType().GetField(
                    "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalBefore = (Omni.Logical.Position3)pivotField.GetValue(state);

                global::UnityEngine.Vector3 pivotBefore = m_SceneView.pivot;
                // GetPhysicalCameraOffsetの定義(cameraPos - pivot)どおりカメラ位置を逆算する。
                global::UnityEngine.Vector3 cameraPositionFixed = pivotBefore + offsetBefore;

                // FPS Lookが実際に行う再計算を模す。カメラ位置(cameraPositionFixed)は変えず、
                // オフセット(＝回転)だけを変える。
                var offsetAfter = new global::UnityEngine.Vector3(30f, -20f, -40f);
                global::UnityEngine.Vector3 pivotAfter = cameraPositionFixed - offsetAfter;
                RecordNativeSceneViewPanInput(m_SceneView);
                m_SceneView.pivot = pivotAfter;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, offsetAfter, true });

                var logicalAfter = (Omni.Logical.Position3)pivotField.GetValue(state);

                // 「論理カメラ位置」(LogicalPivot + オフセット)で比較する。LogicalPivot自体は
                // オフセットの変化分だけ動くのが正しい(Native経路のAbsorbViewportDeltaと同じ仕様)。
                Assert.That(
                    AddVector3ToPosition(logicalBefore, offsetBefore, out Omni.Logical.Position3 camBefore),
                    Is.True);
                Assert.That(
                    AddVector3ToPosition(logicalAfter, offsetAfter, out Omni.Logical.Position3 camAfter),
                    Is.True);

                Assert.That(
                    Omni.Logical.Position3.TryDifference(camAfter, camBefore, out Omni.Logical.Vector3 diff), Is.True);
                float movedMetres = LengthAsFloat(diff);

                // 許容誤差は論理距離(≈5,000,000m)基準のTryMap/TryUnmap往復精度（
                // RadialSettingsTests.TryMap_TryUnmap_RoundTripsの相対許容誤差 d*1e-6 と同じ考え方）
                // を上回る値にする。壊れた実装なら見回しの向きでオーダー違いに暴れるため、
                // この許容誤差でも十分に検出できる。
                float tolerance = Mathf.Max(
                    10f, Mathf.Abs(ScalarAsFloat(logicalBefore.Value.X)) * 1e-5f);
                Assert.That(
                    movedMetres, Is.LessThan(tolerance),
                    "FPS Look中はカメラ位置が固定されるため、回転(オフセット)だけが変わっても" +
                    "論理カメラ位置は動いてはいけません（見回しで正本が暴れる不具合の回帰テスト。" +
                    $"実測: {movedMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// <see cref="Omni.Logical.SceneViewViewportController.TryRecenterPivot"/>が
        /// 正本を対象へ直接置き換え、現在の回転を保ったまま距離だけ更新することを確認します。
        /// </summary>
        [Test]
        public void TryRecenterPivot_SetsPivotToFocusAndKeepsRotation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            // 自己中心(Radial)モードは既定なので、UseGameCameraAsWarpCenterは設定しない。
            global::UnityEngine.Quaternion rotationBefore = global::UnityEngine.Quaternion.Euler(12f, 34f, 0f);
            m_SceneView.rotation = rotationBefore;

            // 最大級の球（約2.5e7m規模）を模した、原点から遠く離れた対象。
            Omni.Logical.Position3 focus = CreatePositionFromUnity(1.0e7f, 2.0e7f, -3.0e7f);

            bool ok = Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                m_SceneView, focus, 12.5f);

            Assert.That(ok, Is.True);
            Assert.That(m_SceneView.rotation, Is.EqualTo(rotationBefore),
                "再センタリングは回転を変えてはいけません（Unityのカメラモデルeye=pivot-" +
                "rotation*forward*cameraDistanceにより、pivotを対象へ置くだけで自動的に" +
                "対象を中心に据えた位置へ収まるはずです）。");

            object state = GetViewportStateViaReflection(m_SceneView);
            var pivotField = state.GetType().GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            var logicalPivot = (Omni.Logical.Position3)pivotField.GetValue(state);

            Assert.That(
                Omni.Logical.Position3.TryDifference(logicalPivot, focus, out Omni.Logical.Vector3 diff),
                Is.True);
            float driftMetres = LengthAsFloat(diff);
            Assert.That(
                driftMetres, Is.LessThan(1f),
                "正本(Pivot)は対象の論理位置と厳密に一致しなければなりません" +
                $"（実測ズレ: {driftMetres}m）。");
        }

        /// <summary>
        /// 最大級の球（約2.5e7m、安全域1,000,000mの外）にオービット中心を合わせた状態で
        /// ホイール接近の複数ノッチを模して繰り返し再センタリングしても、物理ピボットが
        /// 振動域（float32のulpが粗くなる1e7規模）へ飛ばず、正本(LogicalPivot)が対象の
        /// 論理位置と厳密に一致し続けることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 対象自体が安全域(<see cref="OmniEditorSettings.CameraPivotFloatLimit"/>、既定
        /// 1,000,000m)の外にあるため、<c>state.LogicalPivot</c>をその対象へ厳密に一致させる
        /// （＝再センタリング）と、物理ピボットは<b>意図的に</b>原点へピン留めされます。
        /// これはこのアーキテクチャの設計どおりの状態であり、メインのジオメトリ描画は
        /// ピン留めとは無関係に固定小数点の正本から再構成されるため、ピン留め自体は不具合では
        /// ありません。この回帰テストが検証するのは「ピン留めが起きないこと」ではなく、
        /// **ピン留め中もUnity座標(物理ピボット)がfloat32の振動域(概ね1e7m)へ飛ばないこと**
        /// （＝原点付近の小さい値に固定され続けること）と、**正本が対象からズレないこと**です。
        /// </para>
        /// <para>
        /// 本セッションの発端になった実機不具合（原点距離1.72e7mでRMB+Sすると振動する）は、
        /// 飛行中に再構築が止まりUnity純正のfloatピボットが無防備に伸び続けたことが原因でした。
        /// 独自飛行・接近ドライバはどちらも再構築(ApplyLogicalViewportPhysicalState)を
        /// 毎回走らせるため、その伸び続ける経路自体が構造的に存在しません。
        /// </para>
        /// </remarks>
        [Test]
        public void TryRecenterPivot_RepeatedApproachAcrossHugeScaleRangeDoesNotVibrate()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            Omni.Logical.Position3 focus = CreatePositionFromUnity(2.5e7f, 0f, 0f);
            float distance = 2.5e7f;

            for (int notch = 0; notch < 336; notch++)
            {
                distance *= 0.95f;
                float newSize = Mathf.Max(distance, 1e-3f);

                bool ok = Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, newSize);
                Assert.That(ok, Is.True, $"ノッチ{notch}で再センタリングが失敗しました。");

                // 物理ピボット(Unity座標)がfloat32のulpが粗くなる領域(概ね1e7m超)へ
                // 一度も入らないこと。対象自体が安全域の外にある間は原点へピン留めされる
                // （＝ゼロに近い、安全な小さい値になる）ため、この上限には常に収まるはずである。
                Assert.That(
                    m_SceneView.pivot.magnitude, Is.LessThan(1.0e7f),
                    $"ノッチ{notch}で物理ピボットが振動域まで伸びました: {m_SceneView.pivot}");

                // 正本(LogicalPivot)は、物理ピボットがピン留めされているかどうかに関わらず、
                // 対象の論理位置と厳密に一致し続けなければならない。
                object state = GetViewportStateViaReflection(m_SceneView);
                var pivotField = state.GetType().GetField(
                    "Pivot",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalPivot = (Omni.Logical.Position3)pivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(logicalPivot, focus, out Omni.Logical.Vector3 diff),
                    Is.True);
                float driftMetres = LengthAsFloat(diff);
                Assert.That(
                    driftMetres, Is.LessThan(1f),
                    $"ノッチ{notch}で正本が対象からズレました（実測: {driftMetres}m）。");
            }

            Assert.That(distance, Is.LessThan(1f),
                "48ノッチ後、最小級(1m未満)まで到達しているはずです。");
        }

        /// <summary>
        /// 対象が安全域(既定1,000,000m)の内側にある間は、繰り返し再センタリングしても
        /// 一度もピン留めされず、Unity座標(物理ピボット)とLogical座標(正本)が
        /// どちらも矛盾なく対象への接近を反映し続けることを確認します。
        /// </summary>
        /// <remarks>
        /// 「Logical座標だけが動く／Unity座標だけが動く」という乖離が起きないことの
        /// 直接の回帰テストです。安全域の内側では表現不能になる理由が無いため、
        /// 毎ノッチ<c>IsLogicalPositionRepresentable</c>がtrueのまま、かつ物理ピボットが
        /// 対象(Origin基準)と整合した値であり続けるはずです。
        /// </remarks>
        [Test]
        public void TryRecenterPivot_WithinSafeZoneNeverPinsAndTracksBothCoordinates()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            Omni.Logical.Position3 focus = CreatePositionFromUnity(500000f, 0f, 0f);
            float distance = 200000f;

            for (int notch = 0; notch < 140; notch++)
            {
                distance *= 0.95f;
                float newSize = Mathf.Max(distance, 1e-3f);

                bool ok = Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, newSize);
                Assert.That(ok, Is.True, $"ノッチ{notch}で再センタリングが失敗しました。");

                Assert.That(
                    Omni.Logical.SceneViewViewportController.IsPositionRepresentable(m_SceneView),
                    Is.True,
                    $"ノッチ{notch}で安全域の内側にもかかわらずピン留めされました。");

                // Unity座標(物理ピボット)は対象(500000, 0, 0)へ収束しているはずである
                // （Origin=0前提。cameraDistanceが縮むほどpivotはfocusへ近づく）。
                Assert.That(
                    m_SceneView.pivot.x, Is.EqualTo(500000.0f).Within(1.0f),
                    $"ノッチ{notch}でUnity座標が対象と一致しません: {m_SceneView.pivot}");
            }
        }

        /// <summary>
        /// 巨大多軸Logicalカメラの標準回帰テストです。X=1.24663e7m、Y=-1.890358e6m、
        /// Z=1.17467e7m（原点距離約1.72e7m）から毎フレームわずかな並進を続けても、
        /// 物理ピボットがfloat32のulpが粗くなる領域(概ね1e7m超)へ一度も入らないことを確認します。
        /// </summary>
        /// <remarks>
        /// <see cref="Omni.Logical.SceneViewViewportController.TryTranslateCamera"/>は
        /// <see cref="OmniFreeFlightDriver.ApplyFrameMovement"/>が毎フレーム呼ぶのと同じAPIです。
        /// 独自飛行は「移動量が0でも必ず呼ぶ」ことで再構築(ApplyLogicalViewportPhysicalState)を
        /// 毎フレーム走らせるため、物理ピボットは常に安全域（表現可能な限り）か、
        /// 表現不能なら原点付近へピン留めされたままになり、Unity純正のFPS Lookが無防備に
        /// 生み出していた1240万規模の暴走（float32 ulp≈1mでの量子化振動）が構造的に
        /// 起こり得ないことを確認します。
        /// </remarks>
        [Test]
        public void HugeMultiAxisCamera_RepeatedFlightKeepsPhysicalPivotSafe()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            // 実機で報告された座標そのもの（原点距離1.72327E+07m）。
            SetPivotViaReflection(
                m_SceneView, CreatePositionFromUnity(1.2466300e7f, -1.890358e6f, 1.1746700e7f));

            for (int frame = 0; frame < 60; frame++)
            {
                // WASD相当の小さな並進（毎フレーム約1m、実際のRMB+WASD飛行と同程度の規模）。
                Omni.Logical.Vector3 translation = CreateVector(1f, 0f, -0.5f);

                bool ok = Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    m_SceneView, translation);
                Assert.That(ok, Is.True, $"フレーム{frame}で並進の適用が失敗しました。");

                Assert.That(
                    m_SceneView.pivot.magnitude, Is.LessThan(1.0e7f),
                    $"フレーム{frame}で物理ピボットが振動域まで伸びました: {m_SceneView.pivot}" +
                    "（Unity純正FPS Lookのfloat32量子化振動と同じ症状が再現しています）。");
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードでも、ホイール接近の再センタリングが変形なく機能する
        /// ことを確認します（カメラ基準の切り替えで変形が起きないことの回帰テスト）。
        /// </summary>
        [Test]
        public void TryRecenterPivot_WorksWithObserverModeReferenceCamera()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("TryRecenterPivot Observer Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                Omni.Logical.Position3 focus = CreatePositionFromUnity(300f, 0f, 0f);

                bool ok = Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, 5f);

                Assert.That(ok, Is.True,
                    "基準カメラ(Observer)モードでも再センタリングは失敗してはいけません。");

                object state = GetViewportStateViaReflection(m_SceneView);
                var pivotField = state.GetType().GetField(
                    "Pivot",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalPivot = (Omni.Logical.Position3)pivotField.GetValue(state);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(logicalPivot, focus, out Omni.Logical.Vector3 diff),
                    Is.True);
                float driftMetres = LengthAsFloat(diff);
                Assert.That(
                    driftMetres, Is.LessThan(1f),
                    $"基準カメラモードでも正本は対象と一致しなければなりません（実測: {driftMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 非仮想ビューポート（標準モード）では、<c>Vector3.zero</c>ではなく対象の
        /// 実Unity座標へpivotを直接置き換えることを確認します（仮想ビューポート用の
        /// プレースホルダパターンを誤って標準モードへ適用しないことの回帰テスト）。
        /// </summary>
        [Test]
        public void TryRecenterPivot_NonVirtualViewportSetsRealUnityPosition()
        {
            CreateHiddenSceneView();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Unity;
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            Omni.Logical.Position3 focus = CreatePositionFromUnity(123f, 45f, -67f);

            bool ok = Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                m_SceneView, focus, 10f);

            Assert.That(ok, Is.True);
            Assert.That(m_SceneView.pivot.x, Is.EqualTo(123.0f).Within(1e-3f));
            Assert.That(m_SceneView.pivot.y, Is.EqualTo(45.0f).Within(1e-3f));
            Assert.That(m_SceneView.pivot.z, Is.EqualTo(-67.0f).Within(1e-3f));
            Assert.That(m_SceneView.size, Is.EqualTo(10.0f).Within(1e-3f));
        }

        /// <summary>
        /// <c>OnSceneGui</c>をリフレクションで1回呼びます。差分吸収はここにしかありません。
        /// </summary>
        private static void InvokeOnSceneGui(SceneView sceneView)
        {
            MethodInfo onSceneGui=typeof(Omni.Logical.SceneViewViewportController).GetMethod(
                "OnSceneGui",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(onSceneGui,Is.Not.Null);
            onSceneGui.Invoke(null,new object[]{sceneView});
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewViewport"/>を確実に
        /// true にします。
        /// </summary>
        /// <remarks>
        /// このテストが検証したいのは<c>ResolveRenderContext</c>/<c>GetLastRenderedContext</c>の
        /// 凍結契約であり、テスト実行時にたまたまどのシーンが開かれているかに結果が左右されては
        /// いけません。<c>Omni/RadialGlobalLit</c>（<c>_RadialGlobal_UseRadialTransform</c>プロパティを持つ、プロジェクト本物のRadial
        /// シェーダー）を使ったRendererを自前で用意し、判定条件を毎回満たします。
        /// </remarks>
        private void EnsureRadialViewportSupport()
        {
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.OverlayHidden = false;

            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "SceneViewLogicalRenderContextCacheTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            Camera settingsCamera = m_RadialRenderer.AddComponent<Camera>();
            settingsCamera.enabled = false;
            m_RadialRenderer.AddComponent<RadialCamera>();
            viewState.WarpCameraOverride = settingsCamera;
            viewState.ExploreFromSceneView = true;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。" +
                "シェーダーのプロパティ構成が変わった可能性があります。");
        }

        private static void SetPivotViaReflection(SceneView sceneView, Omni.Logical.Position3 pivot)
        {
            FieldInfo statesField = typeof(Omni.Logical.SceneViewViewportController).GetField(
                "States", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(statesField, Is.Not.Null, "States フィールドが見つかりません。");

            var states = (IDictionary)statesField.GetValue(null);
            EntityId id = sceneView.GetEntityId();
            Assert.That(states.Contains(id), Is.True,
                "先に ResolveRenderContext を呼び、ViewportState を作成しておく必要があります。");

            object viewportState = states[id];
            FieldInfo pivotField = viewportState.GetType().GetField(
                "Pivot", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "Pivot フィールドが見つかりません。");

            pivotField.SetValue(viewportState, pivot);
        }

        private static object GetViewportStateViaReflection(SceneView sceneView)
        {
            FieldInfo statesField=typeof(Omni.Logical.SceneViewViewportController).GetField(
                "States",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(statesField,Is.Not.Null);
            var states=(IDictionary)statesField.GetValue(null);
            Assert.That(states.Contains(sceneView.GetEntityId()),Is.True);
            return states[sceneView.GetEntityId()];
        }

        private static Omni.Logical.Scalar CreateScalar(float value)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(value, out Omni.Logical.Scalar logical), Is.True);
            return logical;
        }

        private static Omni.Logical.Vector3 CreateVector(float x, float y, float z)
        {
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(new float3(x, y, z), out Omni.Logical.Vector3 logical),
                Is.True);
            return logical;
        }

        private static Omni.Logical.Position3 CreatePosition(float x, float y, float z)
        {
            return new Omni.Logical.Position3(CreateVector(x, y, z));
        }

        private static void AssertPositionEqual(
            in Omni.Logical.Position3 expected, in Omni.Logical.Position3 actual)
        {
            Assert.That(actual.Value.X, Is.EqualTo(expected.Value.X));
            Assert.That(actual.Value.Y, Is.EqualTo(expected.Value.Y));
            Assert.That(actual.Value.Z, Is.EqualTo(expected.Value.Z));
        }

        private static Omni.Logical.Position3 CreatePositionFromUnity(float x, float y, float z)
        {
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(new float3(x, y, z), out Omni.Logical.Position3 logical),
                Is.True);
            return logical;
        }

        private static float ScalarAsFloat(in Omni.Logical.Scalar value)
        {
            Assert.That(value.TryToFloat(out float result), Is.True);
            return result;
        }

        private static float LengthAsFloat(in Omni.Logical.Vector3 value)
        {
            Assert.That(Omni.Logical.Vector3.TryLength(value, out Omni.Logical.Scalar length), Is.True);
            return ScalarAsFloat(length);
        }

        private static void AssertPositionOffset(
            in Omni.Logical.Position3 position, in Omni.Logical.Position3 basePosition, global::UnityEngine.Vector3 expectedOffset)
        {
            const float physicalProxyToleranceMetres = 1.0e-6f;
            Assert.That(
                Omni.Logical.Position3.TryDifference(position, basePosition, out Omni.Logical.Vector3 actualOffset),
                Is.True);
            Assert.That(
                actualOffset.X.TryToFloat(out float actualX),
                Is.True);
            Assert.That(actualOffset.Y.TryToFloat(out float actualY), Is.True);
            Assert.That(actualOffset.Z.TryToFloat(out float actualZ), Is.True);
            Assert.That(
                actualX,
                Is.EqualTo(expectedOffset.x).Within(physicalProxyToleranceMetres));
            Assert.That(
                actualY,
                Is.EqualTo(expectedOffset.y).Within(physicalProxyToleranceMetres));
            Assert.That(
                actualZ,
                Is.EqualTo(expectedOffset.z).Within(physicalProxyToleranceMetres));
        }

        /// <summary>
        /// Unity標準のMMB Panを、次Layoutで観測されるpivot差分へ対応付けて記録します。
        /// </summary>
        private static void RecordNativeSceneViewPanInput(SceneView sceneView)
        {
            var input = new Event
            {
                type = EventType.MouseDrag,
                button = 2,
            };
            Omni.Logical.SceneViewViewportController.RecordNativeViewportManipulation(sceneView, input);
        }

        /// <summary>
        /// 本番の逆ヤコビアンを使わず、Observer中心に対するRadial写像の数値微分から
        /// 混合方向の論理差分を求めます。
        /// </summary>
        private static bool TryPredictObserverInverseJacobianForTest(
            in RadialSettings curve, in Omni.Logical.Position3 logicalCamera,
            in Omni.Logical.Position3 observerCenter, global::UnityEngine.Vector3 mappedDelta,
            out Omni.Logical.Vector3 predictedDelta)
        {
            predictedDelta = Omni.Logical.Vector3.Zero;
            if (!float.IsFinite(mappedDelta.x) || !float.IsFinite(mappedDelta.y) ||
                !float.IsFinite(mappedDelta.z) ||
                !Omni.Logical.Position3.TryDifference(logicalCamera, observerCenter, out Omni.Logical.Vector3 relative) ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar distance) || distance.IsZero ||
                !distance.TryToFloat(out float distanceMetres) || !(distanceMetres > 0.0f) ||
                !float.IsFinite(distanceMetres) ||
                !Omni.Logical.Vector3.TryNormalize(relative, out Omni.Logical.Vector3 logicalRadialDirection) ||
                !logicalRadialDirection.TryToFloat3(out float3 radialDirection) ||
                !math.all(math.isfinite(radialDirection)))
            {
                return false;
            }

            // 曲線実装がfloatのため、微分刻みを距離の1e-4（1m〜100km）にする。
            // 小さすぎるとmap後に丸めで消え、大きすぎると局所一次近似でなくなる。
            float stepMetres = Mathf.Clamp(distanceMetres * 1.0e-4f, 1.0f, 100000.0f);
            if (!Omni.Logical.Scalar.TryFromFloat(stepMetres, out Omni.Logical.Scalar logicalStep))
            {
                return false;
            }

            float3 tangentSeed = math.abs(radialDirection.y) < 0.9f
                ? new float3(0.0f, 1.0f, 0.0f)
                : new float3(1.0f, 0.0f, 0.0f);
            float3 tangentOne = math.normalize(math.cross(radialDirection, tangentSeed));
            float3 tangentTwo = math.cross(radialDirection, tangentOne);
            if (!math.all(math.isfinite(tangentOne)) || !math.all(math.isfinite(tangentTwo)) ||
                math.lengthsq(tangentOne) <= 0.0f || math.lengthsq(tangentTwo) <= 0.0f ||
                !TryEstimateObserverJacobianScaleForTest(
                    curve, relative, radialDirection, logicalStep, out float radialScale) ||
                !TryEstimateObserverJacobianScaleForTest(
                    curve, relative, tangentOne, logicalStep, out float tangentOneScale) ||
                !TryEstimateObserverJacobianScaleForTest(
                    curve, relative, tangentTwo, logicalStep, out float tangentTwoScale))
            {
                return false;
            }

            float3 mappedDeltaFloat = new float3(mappedDelta.x, mappedDelta.y, mappedDelta.z);
            float3 predictedFloat = radialDirection *
                                      (math.dot(mappedDeltaFloat, radialDirection) / radialScale) +
                                  tangentOne *
                                      (math.dot(mappedDeltaFloat, tangentOne) / tangentOneScale) +
                                  tangentTwo *
                                      (math.dot(mappedDeltaFloat, tangentTwo) / tangentTwoScale);
            return math.all(math.isfinite(predictedFloat)) &&
                Omni.Logical.Vector3.TryFromFloat3(predictedFloat, out predictedDelta);
        }

        /// <summary>
        /// 中心差分で、指定方向に対するRadial写像の局所倍率を求めます。
        /// </summary>
        private static bool TryEstimateObserverJacobianScaleForTest(
            in RadialSettings curve, in Omni.Logical.Vector3 relative, float3 direction,
            in Omni.Logical.Scalar logicalStep, out float scale)
        {
            scale = 0.0f;
            if (!Omni.Logical.Vector3.TryFromFloat3(direction, out Omni.Logical.Vector3 logicalDirection) ||
                !Omni.Logical.Vector3.TryScale(logicalDirection, logicalStep, out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Vector3.TryAdd(relative, offset, out Omni.Logical.Vector3 plus) ||
                !Omni.Logical.Vector3.TrySubtract(relative, offset, out Omni.Logical.Vector3 minus) ||
                !curve.TryMap(plus, out float3 mappedPlus) ||
                !curve.TryMap(minus, out float3 mappedMinus) ||
                !logicalStep.TryToFloat(out float stepMetres) || !(stepMetres > 0.0f))
            {
                return false;
            }

            float3 derivative = (mappedPlus - mappedMinus) / (2.0f * stepMetres);
            scale = math.dot(derivative, direction);
            return float.IsFinite(scale) && scale > 0.0f;
        }

        /// <summary>
        /// 数値ヤコビアン期待値との差を、期待差分の長さで正規化して返します。
        /// </summary>
        private static bool TryMeasureObserverJacobianRelativeErrorForTest(
            in Omni.Logical.Vector3 actualDelta, in Omni.Logical.Vector3 expectedDelta, out float relativeError)
        {
            relativeError = 0.0f;
            if (!Omni.Logical.Vector3.TrySubtract(actualDelta, expectedDelta, out Omni.Logical.Vector3 errorDelta) ||
                !Omni.Logical.Vector3.TryLength(errorDelta, out Omni.Logical.Scalar errorLength) ||
                !Omni.Logical.Vector3.TryLength(expectedDelta, out Omni.Logical.Scalar expectedLength) ||
                expectedLength.IsZero ||
                !Omni.Logical.Scalar.TryDivide(errorLength, expectedLength, out Omni.Logical.Scalar errorRatio) ||
                !errorRatio.TryToFloat(out relativeError))
            {
                return false;
            }

            return float.IsFinite(relativeError) && relativeError >= 0.0f;
        }
        /// <summary>
        /// <c>logicalPivot - pivotOffset</c>（論理カメラ位置）を計算します。
        /// <see cref="Omni.Logical.SceneViewViewportController"/>内部の<c>TryAddUnityDelta</c>と
        /// 同じ式ですが、privateなためテスト側で直接組み立てます。
        /// </summary>
        private static bool TryComputeCameraPosition(
            Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 pivotOffset, out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(-pivotOffset.x, -pivotOffset.y, -pivotOffset.z),
                    out Omni.Logical.Vector3 logicalOffset))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(logicalPivot, logicalOffset, out result);
        }

        /// <summary>
        /// 「両方を収める」の後退距離: 正面の球は小さな距離で、横にずれた球は画角に入るまで大きな距離で入り、
        /// 求めた距離だけ下がると球の端が画角の縁に収まる（式の取り違えを固定する）。
        /// </summary>
        /// <summary>
        /// 宇宙の大きさ(10²³ m)でも、長さが無限大にならない。2 乗して足すと float が溢れて、「両方を収める」が
        /// CosmicScale で選んだ銀河(Alcyoneus)を対象から外していた(2026-11-24)。
        /// </summary>
        [Test]
        public void FitSafeLength_DoesNotOverflowAtCosmicScale()
        {
            float cosmic = Omni.Logical.LinearReferenceMeshRenderer.SafeLength(new float3(2.5e23f, 1.0e23f, 0.0f));
            Assert.That(float.IsFinite(cosmic), Is.True);
            Assert.AreEqual(2.6925824e23f, cosmic, 1.0e18f);
            Assert.That(float.IsInfinity(math.length(new float3(2.5e23f, 1.0e23f, 0.0f))), Is.True, "math.length overflows at this scale");
            Assert.AreEqual(5.0f, Omni.Logical.LinearReferenceMeshRenderer.SafeLength(new float3(3.0f, 4.0f, 0.0f)), 1.0e-5f);
            Assert.AreEqual(0.0f, Omni.Logical.LinearReferenceMeshRenderer.SafeLength(float3.zero));
        }

        [Test]
        public void FitNeedForSphere_MatchesFrustumGeometry()
        {
            global::UnityEngine.Quaternion identity = global::UnityEngine.Quaternion.identity;
            const float tan = 1.0f;

            // 正面（x=0, z=10）の点: すでに入っているので後退は 0 のまま。
            Assert.AreEqual(0.0f, Omni.Logical.LinearReferenceMeshRenderer.FitNeedForSphereForTesting(
                new global::UnityEngine.Vector3(0.0f, 0.0f, 10.0f), 0.0f, identity, tan, tan, 0.0f), 1.0e-4f);

            // 横（x=30, z=10）の点: 奥行きを 30 にするには 20 下がる。
            float side = Omni.Logical.LinearReferenceMeshRenderer.FitNeedForSphereForTesting(
                new global::UnityEngine.Vector3(30.0f, 0.0f, 10.0f), 0.0f, identity, tan, tan, 0.0f);
            Assert.AreEqual(20.0f, side, 1.0e-3f);

            // 半径 2 の球（x=0, z=10）: 手前の端 z=8 で横幅 2 を入れるには、奥行き 2 が要る → 後退 0 のまま。
            Assert.AreEqual(0.0f, Omni.Logical.LinearReferenceMeshRenderer.FitNeedForSphereForTesting(
                new global::UnityEngine.Vector3(0.0f, 0.0f, 10.0f), 2.0f, identity, tan, tan, 0.0f), 1.0e-4f);

            // 後ろ（z=-5）の点: 画面の後ろなので、前へ出る分まで下がる。x=0 でも z を正にするため 5 以上。
            float behind = Omni.Logical.LinearReferenceMeshRenderer.FitNeedForSphereForTesting(
                new global::UnityEngine.Vector3(0.0f, 0.0f, -5.0f), 0.0f, identity, tan, tan, 0.0f);
            Assert.GreaterOrEqual(behind, 5.0f);

            // 回した向き: 右へ 90 度向くカメラの正面は +X。(x=30, z=0) の点は正面にあるので後退 0。
            global::UnityEngine.Quaternion right = global::UnityEngine.Quaternion.Euler(0.0f, 90.0f, 0.0f);
            Assert.AreEqual(0.0f, Omni.Logical.LinearReferenceMeshRenderer.FitNeedForSphereForTesting(
                new global::UnityEngine.Vector3(30.0f, 0.0f, 0.0f), 0.0f, right, tan, tan, 0.0f), 1.0e-3f);
        }

        /// <summary>
        /// <c>position + delta</c>を計算します。<c>SceneViewLogicalViewportController</c>内部の
        /// <c>TryAddUnityDelta</c>と同じ式ですが、privateなためテスト側で直接組み立てます。
        /// </summary>
        private static bool AddVector3ToPosition(
            Omni.Logical.Position3 position, global::UnityEngine.Vector3 delta, out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(delta.x, delta.y, delta.z), out Omni.Logical.Vector3 logicalDelta))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(position, logicalDelta, out result);
        }
    }
}
