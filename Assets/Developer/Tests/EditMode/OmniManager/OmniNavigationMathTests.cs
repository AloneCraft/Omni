using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationMath"/>の回帰テストです。
    /// 空間値はLogicalのまま検証し、Unity入力境界と旧診断APIだけでfloat/doubleを使います。
    /// </summary>
    [TestFixture]
    public sealed class OmniNavigationMathTests
    {
        private const float ApproachStepRatio = 1f / 0.95f;

        [Test]
        public void ResolveSpeedMultiplier()
        {
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(0, 2f),
                Is.EqualTo(1f).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(3, 2f),
                Is.EqualTo(8f).Within(1e-5f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(-2, 2f),
                Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(1, -1f),
                Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(2, 1f),
                Is.EqualTo(
                    OmniNavigationMath.DefaultSpeedStepRatio *
                    OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-5f));
        }

        [Test]
        public void AdvanceSpeedStep()
        {
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(0, true, false, 2f), Is.EqualTo(1));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(0, false, true, 2f), Is.EqualTo(-1));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(5, true, true, 2f), Is.EqualTo(5));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(5, false, false, 2f), Is.EqualTo(5));
        }

        [Test]
        public void ResolveScrollSteps()
        {
            // ホイール蓄積は非空間の入力値なのでdoubleを維持します。
            int steps = OmniNavigationMath.ResolveScrollSteps(0.5d, 1d, 8, out double remaining);
            Assert.That(steps, Is.EqualTo(0));
            Assert.That(remaining, Is.EqualTo(0.5d));

            steps = OmniNavigationMath.ResolveScrollSteps(2.5d, 1d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(2));
            Assert.That(remaining, Is.EqualTo(0.5d).Within(1e-9d));

            steps = OmniNavigationMath.ResolveScrollSteps(-2.5d, 1d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(-2));
            Assert.That(remaining, Is.EqualTo(-0.5d).Within(1e-9d));

            steps = OmniNavigationMath.ResolveScrollSteps(100d, 1d, 3, out remaining);
            Assert.That(steps, Is.EqualTo(3));
            Assert.That(remaining, Is.EqualTo(0d));

            steps = OmniNavigationMath.ResolveScrollSteps(10d, 0d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(0));
            Assert.That(remaining, Is.EqualTo(10d));
        }

        [Test]
        public void ResolveDeltaTime()
        {
            // 時刻・経過時間はdoubleのまま扱います。
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(10.5d, 10.483d, 0.25d),
                Is.EqualTo(0.017d).Within(1e-9d));
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(10d, 10d, 0.25d),
                Is.EqualTo(0d));
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(100d, 10d, 0.25d),
                Is.EqualTo(0.25d));
        }

        [Test]
        public void ResolveAutoFlightSpeed()
        {
            Omni.Logical.Scalar fallback = Parse("10");
            Omni.Logical.Scalar result = OmniNavigationMath.ResolveAutoFlightSpeed(
                Parse("1.16e6"), 10d, fallback);
            AssertNear(result, 116000f, 1f);

            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Omni.Logical.Scalar.Zero, 10d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("-5"), 10d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("1000"), 0d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("1000"), double.NaN, fallback),
                Is.EqualTo(fallback));
        }

        [Test]
        public void TryResolveDominantDollySteps_UsesSignedDominantAxis()
        {
            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(80f, 10f), out double right),
                Is.True);
            Assert.That(right, Is.EqualTo(1d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(-80f, 10f), out double left),
                Is.True);
            Assert.That(left, Is.EqualTo(-1d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(10f, 160f), out double down),
                Is.True);
            Assert.That(down, Is.EqualTo(2d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(10f, -160f), out double up),
                Is.True);
            Assert.That(up, Is.EqualTo(-2d).Within(1e-9d));
        }

        [Test]
        public void TryResolveAbsolutePanDestination_IsIndependentOfDragEventSplitting()
        {
            Omni.Logical.Position3 startEye = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Parse("1e12"), Parse("-2e12"), Parse("3e12")));
            Omni.Logical.Vector3 firstSample = new Omni.Logical.Vector3(
                Parse("10"), Parse("-5"), Omni.Logical.Scalar.Zero);
            Omni.Logical.Vector3 finalSample = new Omni.Logical.Vector3(
                Parse("40"), Parse("-20"), Omni.Logical.Scalar.Zero);

            Assert.That(
                OmniNavigationMath.TryResolveAbsolutePanDestination(
                    startEye, firstSample, out Omni.Logical.Position3 afterFirstSample),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveAbsolutePanDestination(
                    startEye, finalSample, out Omni.Logical.Position3 afterFinalSample),
                Is.True);

            Assert.That(afterFirstSample, Is.Not.EqualTo(afterFinalSample));
            Assert.That(
                afterFinalSample,
                Is.EqualTo(new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    Parse("1000000000040"),
                    Parse("-2000000000020"),
                    Parse("3e12")))));
        }

        [Test]
        public void SelfCenteredRadialPerspectivePan_TracksEveryGuiSampleWithoutForwardMotion()
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1e12f, out Omni.Logical.Scalar eyeX), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(-2e12f, out Omni.Logical.Scalar eyeY), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(3e12f, out Omni.Logical.Scalar eyeZ), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(800f, out Omni.Logical.Scalar anchorX), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(-200f, out Omni.Logical.Scalar anchorY), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(3050f, out Omni.Logical.Scalar anchorZ), Is.True);
            Omni.Logical.Position3 startEye = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(eyeX, eyeY, eyeZ));
            Omni.Logical.Vector3 startRelative = new Omni.Logical.Vector3(
                anchorX, anchorY, anchorZ);
            Assert.That(
                Omni.Logical.Position3.TryAdd(
                    startEye, startRelative, out Omni.Logical.Position3 anchor),
                Is.True);

            const float viewportWidth = 1600f;
            const float viewportHeight = 900f;
            Matrix4x4 projection = Matrix4x4.Perspective(
                60f, viewportWidth / viewportHeight, 0.3f, 100000f);
            RadialSettings curve = new RadialSettings(0f);
            Vector2[] samples =
            {
                new Vector2(800f, 450f),
                new Vector2(1100f, 450f),
                new Vector2(800f, 250f),
                new Vector2(1000f, 337.5f),
                new Vector2(1200f, 225f),
                new Vector2(1400f, 112.5f),
                new Vector2(1550f, 30f),
                new Vector2(500f, 650f),
                new Vector2(800f, 450f),
            };

            foreach (Vector2 desiredGui in samples)
            {
                Assert.That(
                    OmniNavigationMath.TryResolveSelfCenteredRadialPerspectivePanDestination(
                        startEye, anchor, Vector3.right, Vector3.up, Vector3.forward,
                        projection, desiredGui, viewportWidth, viewportHeight,
                        out Omni.Logical.Position3 destinationEye),
                    Is.True,
                    desiredGui.ToString());
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        destinationEye, startEye, out Omni.Logical.Vector3 eyeDelta),
                    Is.True);
                Assert.That(eyeDelta.Z, Is.EqualTo(Omni.Logical.Scalar.Zero));
                AssertProjectedRadialPerspectiveGui(
                    curve, projection, anchor, destinationEye,
                    viewportWidth, viewportHeight, desiredGui);
            }
        }

        [Test]
        public void PerspectivePan_SameGuiDeltaScalesLogicalMotionWithSurfaceDepth()
        {
            const float viewportWidth = 1600f;
            const float viewportHeight = 900f;
            Matrix4x4 projection = Matrix4x4.Perspective(
                60f, viewportWidth / viewportHeight, 0.3f, 100000f);
            Vector2 desiredGui = new(900f, 450f);
            double[] depths = { 10d, 100d, 1000d };
            double[] horizontalMotion = new double[depths.Length];

            for (int index = 0; index < depths.Length; index++)
            {
                Assert.That(
                    Omni.Logical.Scalar.TryFromDouble(
                        depths[index], out Omni.Logical.Scalar depth),
                    Is.True);
                Omni.Logical.Position3 anchor = new(
                    new Omni.Logical.Vector3(
                        Omni.Logical.Scalar.Zero,
                        Omni.Logical.Scalar.Zero,
                        depth));
                Assert.That(
                    OmniNavigationMath.TryResolveSelfCenteredRadialPerspectivePanDestination(
                        Omni.Logical.Position3.Zero,
                        anchor,
                        Vector3.right,
                        Vector3.up,
                        Vector3.forward,
                        projection,
                        desiredGui,
                        viewportWidth,
                        viewportHeight,
                        out Omni.Logical.Position3 destinationEye),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        destinationEye,
                        Omni.Logical.Position3.Zero,
                        out Omni.Logical.Vector3 eyeDelta),
                    Is.True);
                Assert.That(eyeDelta.X.TryToDouble(out horizontalMotion[index]), Is.True);
                horizontalMotion[index] = System.Math.Abs(horizontalMotion[index]);
            }

            Assert.That(
                horizontalMotion[1] / horizontalMotion[0],
                Is.EqualTo(10d).Within(1e-6d));
            Assert.That(
                horizontalMotion[2] / horizontalMotion[1],
                Is.EqualTo(10d).Within(1e-6d));
        }

        [Test]
        public void ResolvePanPointerDelta_OutsideViewportRemainsAbsoluteUntilWrap()
        {
            var state = new OmniPointerDeltaState(new Vector2(100f, 100f));
            Vector2 outside =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state, new Vector2(-20f, 130f), new Vector2(-240f, 60f),
                    800f, 600f);

            Assert.That(outside, Is.EqualTo(new Vector2(-120f, 30f)));
            Assert.That(state.UsesVirtualDelta, Is.False);
        }

        [Test]
        public void ResolveCapturedPointerDelta_AdditionalMotionOutsideViewportContinues()
        {
            var state = new OmniPointerDeltaState(new Vector2(100f, 100f));
            Vector2 first =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state, new Vector2(-20f, 130f), new Vector2(-120f, 30f),
                    800f, 600f);
            Vector2 second =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state, new Vector2(-80f, 180f), new Vector2(-60f, 50f),
                    800f, 600f);

            Assert.That(first, Is.EqualTo(new Vector2(-120f, 30f)));
            Assert.That(second, Is.EqualTo(new Vector2(-180f, 80f)));
            Assert.That(
                second, Is.Not.EqualTo(first),
                "SceneView外へ出た後の追加deltaもDollyへ届く必要があります。");
        }

        [Test]
        public void ResolvePanPolicy_SeparatesObserverFromSelfCenteredRadial()
        {
            SceneView view = ScriptableObject.CreateInstance<SceneView>();
            var sourceObject = new GameObject("Pan Policy Radial Source");
            Camera sourceCamera = sourceObject.AddComponent<Camera>();
            sourceObject.AddComponent<RadialCamera>();
            try
            {
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                state.WarpCameraOverride = sourceCamera;
                state.ExploreFromSceneView = true;
                state.OverlayHidden = false;

                Assert.That(
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(view, state),
                    Is.EqualTo(OmniNavigationPanPolicy.SelfCenteredLogical));

                // 外部Observerの透視はカーソルへ1:1で追従する自前のPan、正投影だけUnity標準へ委譲します。
                state.ExploreFromSceneView = false;
                Assert.That(
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(view, state),
                    Is.EqualTo(OmniNavigationPanPolicy.ObserverRadialPerspective));

                view.camera.orthographic = true;
                Assert.That(
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(view, state),
                    Is.EqualTo(OmniNavigationPanPolicy.CameraRelativeNative));
                view.camera.orthographic = false;

                state.WarpCameraOverride = null;
                Assert.That(
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(view, state),
                    Is.EqualTo(OmniNavigationPanPolicy.SelfCenteredLogical));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceObject);
                UnityEngine.Object.DestroyImmediate(view);
            }
        }

        [Test]
        public void ResolveGestureKind_AltMiddleIsDisabled()
        {
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveGestureKindForTesting(2, false),
                Is.EqualTo(OmniNavigationGestureKind.Pan));
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveGestureKindForTesting(2, true),
                Is.EqualTo(OmniNavigationGestureKind.None));
        }

        [Test]
        public void RelativePointerCapture_IncludesAltRightDollyButNotOrbit()
        {
            Assert.That(
                OmniSceneNavigationGestureRouter.UsesRelativePointerCapture(
                    OmniNavigationGestureKind.Pan),
                Is.True);
            Assert.That(
                OmniSceneNavigationGestureRouter.UsesRelativePointerCapture(
                    OmniNavigationGestureKind.Dolly),
                Is.True);
            Assert.That(
                OmniSceneNavigationGestureRouter.UsesRelativePointerCapture(
                    OmniNavigationGestureKind.Orbit),
                Is.False);
        }

        [Test]
        public void ResolveDollyPointerDelta_UsesOnlyContinuousRelativeDeltas()
        {
            var state = new OmniPointerDeltaState(new Vector2(100f, 100f));

            Vector2 outside =
                OmniSceneNavigationGestureRouter.ResolveDollyPointerDeltaForTesting(
                    ref state, new Vector2(24f, -8f));
            Vector2 fartherOutside =
                OmniSceneNavigationGestureRouter.ResolveDollyPointerDeltaForTesting(
                    ref state, new Vector2(17f, -6f));
            Vector2 returned =
                OmniSceneNavigationGestureRouter.ResolveDollyPointerDeltaForTesting(
                    ref state, new Vector2(-9f, 3f));

            Assert.That(outside, Is.EqualTo(new Vector2(24f, -8f)));
            Assert.That(fartherOutside, Is.EqualTo(new Vector2(41f, -14f)));
            Assert.That(returned, Is.EqualTo(new Vector2(32f, -11f)));
        }

        [Test]
        public void NavigationGestureRouter_HasNoSelectionFollowOrObjectUndoPath()
        {
            string routerSource = File.ReadAllText(
                "Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs");
            string mathSource = File.ReadAllText(
                "Assets/Omni/Core/Editor/SceneViewNavigation/OmniNavigationMath.cs");

            StringAssert.DoesNotContain("SelectionFollow", routerSource);
            StringAssert.DoesNotContain("Undo.", routerSource);
            StringAssert.DoesNotContain(
                "TryResolveSelectionFollowDestination",
                mathSource);
        }

        [TestCase(150f, 100f, 100f, 0f, 50f, 0f)]
        [TestCase(100f, 150f, 0f, 100f, 0f, 50f)]
        [TestCase(150f, 130f, 100f, 60f, 50f, 30f)]
        public void ResolvePanPointerDelta_VisibleCursorUsesAbsoluteGuiPosition(
            float currentX,
            float currentY,
            float eventX,
            float eventY,
            float expectedX,
            float expectedY)
        {
            // MouseJumping中のEvent.deltaが実カーソル移動の2倍でも、見えているカーソルを正本にします。
            var state = new OmniPointerDeltaState(new Vector2(100f, 100f));

            Vector2 actual =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state,
                    new Vector2(currentX, currentY),
                    new Vector2(eventX, eventY),
                    800,
                    600);

            Assert.That(actual, Is.EqualTo(new Vector2(expectedX, expectedY)));
            Assert.That(state.UsesVirtualDelta, Is.False);
        }

        [Test]
        public void ResolvePanPointerDelta_EventSplittingDoesNotChangeVisibleEndpoint()
        {
            var split = new OmniPointerDeltaState(new Vector2(100f, 100f));
            OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                ref split, new Vector2(120f, 110f), new Vector2(40f, 20f), 800, 600);
            Vector2 splitEnd =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref split, new Vector2(150f, 130f), new Vector2(60f, 40f), 800, 600);

            var combined = new OmniPointerDeltaState(new Vector2(100f, 100f));
            Vector2 combinedEnd =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref combined, new Vector2(150f, 130f), new Vector2(100f, 60f), 800, 600);

            Assert.That(splitEnd, Is.EqualTo(new Vector2(50f, 30f)));
            Assert.That(combinedEnd, Is.EqualTo(splitEnd));
        }

        [Test]
        public void ResolvePanPointerDelta_WrapUsesCalibratedVirtualDeltaWithoutAbsoluteJump()
        {
            var state = new OmniPointerDeltaState(new Vector2(100f, 100f));
            Vector2 beforeWrap =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state, new Vector2(120f, 100f), new Vector2(40f, 0f), 800, 600);
            Vector2 afterWrap =
                OmniSceneNavigationGestureRouter.ResolvePanPointerDeltaForTesting(
                    ref state, new Vector2(790f, 100f), new Vector2(20f, 0f), 800, 600);

            Assert.That(beforeWrap, Is.EqualTo(new Vector2(20f, 0f)));
            Assert.That(state.HasEventToGuiScale, Is.True);
            Assert.That(state.EventToGuiScale, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(state.UsesVirtualDelta, Is.True);
            Assert.That(afterWrap, Is.EqualTo(new Vector2(30f, 0f)));
        }
        [Test]
        public void TryCreatePanRay_UsesCapturedCameraBasis()
        {
            Vector3 position = new Vector3(7f, 8f, 9f);
            Assert.That(
                OmniNavigationMath.TryCreatePanRay(
                    new Vector2(100f, 50f),
                    200f,
                    100f,
                    position,
                    Vector3.right,
                    Vector3.up,
                    Vector3.forward,
                    orthographic: false,
                    orthographicSize: 0f,
                    aspect: 2f,
                    fieldOfView: 90f,
                    out Ray perspectiveRay),
                Is.True);
            Assert.That(perspectiveRay.origin, Is.EqualTo(position));
            Assert.That(
                Vector3.Angle(perspectiveRay.direction, Vector3.forward),
                Is.LessThan(0.001f));

            Assert.That(
                OmniNavigationMath.TryCreatePanRay(
                    new Vector2(150f, 25f),
                    200f,
                    100f,
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.forward,
                    orthographic: true,
                    orthographicSize: 10f,
                    aspect: 2f,
                    fieldOfView: 0f,
                    out Ray orthographicRay),
                Is.True);
            Assert.That(orthographicRay.origin, Is.EqualTo(new Vector3(10f, 5f, 0f)));
            Assert.That(orthographicRay.direction, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void TryResolveRadialPanRelative_PreservesMappedDragAmount()
        {
            RadialSettings curve = new RadialSettings(0f);
            Omni.Logical.Vector3 startRelative = new Omni.Logical.Vector3(
                Parse("1e6"), Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);

            Assert.That(
                curve.TryMap(startRelative, out Unity.Mathematics.float3 mappedStart),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveRadialPanRelative(
                    curve,
                    startRelative,
                    new Vector3(-1f, 0f, 0f),
                    out Omni.Logical.Vector3 resolvedRelative),
                Is.True);
            Assert.That(
                curve.TryMap(resolvedRelative, out Unity.Mathematics.float3 mappedResolved),
                Is.True);
            Assert.That(mappedResolved.x, Is.EqualTo(mappedStart.x - 1f).Within(1e-4f));
            Assert.That(mappedResolved.y, Is.EqualTo(mappedStart.y).Within(1e-4f));
            Assert.That(mappedResolved.z, Is.EqualTo(mappedStart.z).Within(1e-4f));
        }

        [Test]
        public void ObserverPanDestination_MovesAnchorByTheMappedScreenDelta()
        {
            // 外部Observerは物体もEyeも基準カメラRを中心に写像する。非線形域（R から 1e6 m）でも、
            // カメラ相対の表示位置 map(物体-R) - map(Eye-R) が総差分ぶんだけ動くこと。
            RadialSettings curve = new RadialSettings(0f);
            Omni.Logical.Position3 center = Omni.Logical.Position3.Zero;
            Omni.Logical.Position3 startEye = new(new Omni.Logical.Vector3(
                Parse("1e6"), Omni.Logical.Scalar.Zero, Parse("-2e3")));
            Omni.Logical.Position3 anchor = new(new Omni.Logical.Vector3(
                Parse("1.2e6"), Parse("30"), Parse("5e3")));
            Vector3 cameraDelta = new(-1f, 0.5f, 0.25f);

            Assert.That(
                TryCameraRelative(curve, center, anchor, startEye, out Vector3 before),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveObserverPanDestination(
                    curve, center, startEye, cameraDelta,
                    out Omni.Logical.Position3 destination),
                Is.True);
            Assert.That(
                TryCameraRelative(curve, center, anchor, destination, out Vector3 after),
                Is.True);

            // カメラが cameraDelta 動くと、表示上の表面点は逆向きに同じ量だけ動く。
            Vector3 anchorMotion = after - before;
            Assert.That(anchorMotion.x, Is.EqualTo(-cameraDelta.x).Within(1e-2f));
            Assert.That(anchorMotion.y, Is.EqualTo(-cameraDelta.y).Within(1e-2f));
            Assert.That(anchorMotion.z, Is.EqualTo(-cameraDelta.z).Within(1e-2f));
        }

        [Test]
        public void ObserverPanDestination_ZeroDeltaKeepsTheStartEye()
        {
            RadialSettings curve = new RadialSettings(0f);
            Omni.Logical.Position3 center = Omni.Logical.Position3.Zero;
            Omni.Logical.Position3 startEye = new(new Omni.Logical.Vector3(
                Parse("3e5"), Parse("-4e5"), Parse("1e3")));

            Assert.That(
                OmniNavigationMath.TryResolveObserverPanDestination(
                    curve, center, startEye, Vector3.zero,
                    out Omni.Logical.Position3 destination),
                Is.True);
            Assert.That(destination, Is.EqualTo(startEye));
        }

        private static bool TryCameraRelative(
            in RadialSettings curve,
            in Omni.Logical.Position3 center,
            in Omni.Logical.Position3 target,
            in Omni.Logical.Position3 eye,
            out Vector3 relative)
        {
            relative = Vector3.zero;
            if (!Omni.Logical.Position3.TryDifference(
                    target, center, out Omni.Logical.Vector3 targetRelative) ||
                !Omni.Logical.Position3.TryDifference(
                    eye, center, out Omni.Logical.Vector3 eyeRelative) ||
                !curve.TryMap(targetRelative, out Unity.Mathematics.float3 mappedTarget) ||
                !curve.TryMap(eyeRelative, out Unity.Mathematics.float3 mappedEye))
            {
                return false;
            }

            Unity.Mathematics.float3 difference = mappedTarget - mappedEye;
            relative = new Vector3(difference.x, difference.y, difference.z);
            return true;
        }

        [Test]
        public void IsSameWheelBurst_UsesInclusiveTimeAndPointerBoundaries()
        {
            Vector2 origin = Vector2.zero;
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.25d, origin, new Vector2(6f, 0f)),
                Is.True);
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.250001d, origin, new Vector2(6f, 0f)),
                Is.False);
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.25d, origin, new Vector2(6.001f, 0f)),
                Is.False);
        }

        [Test]
        public void TryResolveContinuousApproachDistance_MatchesWheelCurveAndIsReversible()
        {
            Omni.Logical.Scalar minimum = Parse("1e-6");
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1d, ApproachStepRatio, minimum, out Omni.Logical.Scalar eightyPixels),
                Is.True);
            AssertNear(eightyPixels, 95f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 0.5d, ApproachStepRatio, minimum, out Omni.Logical.Scalar fortyPixels),
                Is.True);
            AssertNear(fortyPixels, Mathf.Sqrt(95f * 100f), 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    fortyPixels, -0.5d, ApproachStepRatio, minimum, out Omni.Logical.Scalar restored),
                Is.True);
            AssertNear(restored, 100f, 1e-2f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    minimum, 1d, ApproachStepRatio, minimum, out Omni.Logical.Scalar clamped),
                Is.True);
            Assert.That(clamped, Is.EqualTo(minimum));
        }

        /// <summary>
        /// Logical の最小量子（Q95.96 の 2^-96 m）では既定の5%倍率が同じ量子へ丸められます。
        /// その場合も、手前へ1ノッチで次の表現可能距離へ離れ、奥へ1ノッチで
        /// 同じ下限へ戻れることを確認します。
        /// </summary>
        [Test]
        public void MinimumQuantumApproachDistance_UsesDirectedAdjacentQuantum()
        {
            Omni.Logical.Scalar quantum =
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    quantum, -1, ApproachStepRatio, quantum,
                    out Omni.Logical.Scalar receded),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryAdd(
                    quantum, quantum, out Omni.Logical.Scalar nextQuantum),
                Is.True);
            Assert.That(
                receded,
                Is.EqualTo(nextQuantum),
                "最小接近距離から手前へ1ノッチで、少なくとも1 Logical量子は離れること。");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    receded, 1, ApproachStepRatio, quantum,
                    out Omni.Logical.Scalar returned),
                Is.True);
            Assert.That(returned, Is.EqualTo(quantum));

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    quantum, 10, ApproachStepRatio, quantum,
                    out Omni.Logical.Scalar clamped),
                Is.True);
            Assert.That(clamped, Is.EqualTo(quantum));
        }

        [Test]
        public void DefaultApproachRatio_HasRepresentableLogicalReciprocal()
        {
            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(
                    ApproachStepRatio, out Omni.Logical.Scalar ratio),
                Is.True);
            Assert.That(
                Omni.Logical.Math.TryDivideRounded(
                    Omni.Logical.Scalar.One,
                    ratio,
                    out Omni.Logical.Scalar reciprocal),
                Is.True,
                "The default approach factor must be representable without a float distance round-trip.");
            AssertNear(reciprocal, 0.95f, 1e-6f);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"),
                    1,
                    ApproachStepRatio,
                    Parse("1e-6"),
                    out Omni.Logical.Scalar approached),
                Is.True);
            AssertNear(approached, 95f, 1e-3f);
        }

        [Test]
        public void TryResolveApproachDistance()
        {
            Omni.Logical.Scalar minimum = Parse("1e-6");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, ApproachStepRatio, minimum, out Omni.Logical.Scalar oneStep),
                Is.True);
            AssertNear(oneStep, 95f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("2.5e7"), 360, ApproachStepRatio, minimum, out Omni.Logical.Scalar distant),
                Is.True);
            Assert.That(distant < Parse("1"), Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 5, ApproachStepRatio, minimum, out Omni.Logical.Scalar approached),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    approached, -5, ApproachStepRatio, minimum, out Omni.Logical.Scalar receded),
                Is.True);
            AssertNear(receded, 100f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("1"), -300, ApproachStepRatio, minimum, out Omni.Logical.Scalar farther),
                Is.True);
            Assert.That(farther > Parse("1e6"), Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("-5"), 1, ApproachStepRatio, minimum, out _),
                Is.False);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("-100"), -1, ApproachStepRatio, minimum, out Omni.Logical.Scalar inside),
                Is.True);
            AssertNear(inside, -95f, 1e-3f);

            Omni.Logical.Scalar distance = Parse("-274000");
            bool crossedToOutside = false;
            for (int i = 0; i < 1000 && !crossedToOutside; i++)
            {
                Assert.That(
                    OmniNavigationMath.TryResolveApproachDistance(
                        distance, -1, ApproachStepRatio, minimum, out Omni.Logical.Scalar next),
                    Is.True);
                Assert.That(next > distance, Is.True);
                distance = next;
                crossedToOutside = distance > Omni.Logical.Scalar.Zero;
            }

            Assert.That(crossedToOutside, Is.True);
            Assert.That(distance, Is.EqualTo(minimum));

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Omni.Logical.Scalar.Zero, -1, ApproachStepRatio, minimum, out Omni.Logical.Scalar fromSurface),
                Is.True);
            Assert.That(fromSurface, Is.EqualTo(minimum));

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, 0f, minimum, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, 1f, minimum, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, ApproachStepRatio, Omni.Logical.Scalar.Zero, out _),
                Is.False);
        }

        [Test]
        public void TryResolveCappedApproachDistance()
        {
            Omni.Logical.Scalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("100"), safeCeiling, out Omni.Logical.Scalar uncapped, out Omni.Logical.Scalar noExcess),
                Is.True);
            Assert.That(uncapped, Is.EqualTo(Parse("100")));
            Assert.That(noExcess, Is.EqualTo(Omni.Logical.Scalar.Zero));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    safeCeiling, safeCeiling, out Omni.Logical.Scalar atCeiling, out noExcess),
                Is.True);
            Assert.That(atCeiling, Is.EqualTo(safeCeiling));
            Assert.That(noExcess, Is.EqualTo(Omni.Logical.Scalar.Zero));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("369215.5"), safeCeiling,
                    out Omni.Logical.Scalar capped, out Omni.Logical.Scalar excess),
                Is.True);
            Assert.That(capped, Is.EqualTo(safeCeiling));
            Assert.That(excess, Is.EqualTo(Parse("119215.5")));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Omni.Logical.Scalar.Zero, safeCeiling, out _, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("100"), Parse("-1"), out _, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("-100"), safeCeiling, out _, out _),
                Is.False);
        }


        [Test]
        public void ResolveCameraDistancePrecisionCeiling()
        {
            Omni.Logical.Scalar step = Parse("0.00046");
            Omni.Logical.Scalar ceiling = OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(step);
            Assert.That(ceiling < Parse("131072"), Is.True);
            Assert.That(ceiling > Omni.Logical.Scalar.Zero, Is.True);

            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(Parse("4.286")) >
                Parse("100000"),
                Is.True);

            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(step, 15, out Omni.Logical.Scalar expected), Is.True);
            Assert.That(ceiling, Is.EqualTo(expected));
            Assert.That(ceiling < Parse("16"), Is.True);

            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(Omni.Logical.Scalar.Zero),
                Is.EqualTo(Omni.Logical.Scalar.MaxValue));
            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(Parse("-1")),
                Is.EqualTo(Omni.Logical.Scalar.MaxValue));
        }

        [Test]
        public void ApproachCeilingComposition_MatchesReportedHugeSurfaceCase()
        {
            Omni.Logical.Scalar radius = Parse("131072");
            Omni.Logical.Scalar currentSurfaceDistance = Parse("0.00107");
            Omni.Logical.Scalar minimum = Parse("1e-6");
            Omni.Logical.Scalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ApproachStepRatio, minimum,
                    out Omni.Logical.Scalar newSurfaceDistance),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryAdd(newSurfaceDistance, radius, out Omni.Logical.Scalar newTotalDistance),
                Is.True);
            Omni.Logical.Scalar stepMagnitude = AbsoluteDifference(
                newSurfaceDistance, currentSurfaceDistance);
            Omni.Logical.Scalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            Omni.Logical.Scalar ceiling = precisionCeiling < safeCeiling ? precisionCeiling : safeCeiling;

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out Omni.Logical.Scalar cappedTotalDistance, out Omni.Logical.Scalar pivotExcess),
                Is.True);

            AssertNear(stepMagnitude, 0.0000563158f, 1e-7f);
            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(radius, -23, out Omni.Logical.Scalar priorFloatUlp),
                Is.True);
            Assert.That(stepMagnitude < priorFloatUlp, Is.True);
            Assert.That(precisionCeiling < safeCeiling, Is.True);
            Assert.That(cappedTotalDistance, Is.EqualTo(precisionCeiling));
            Assert.That(cappedTotalDistance < Parse("1310"), Is.True);
            Assert.That(pivotExcess > Parse("117964.8"), Is.True);

            Assert.That(
                Omni.Logical.Scalar.TryAdd(cappedTotalDistance, pivotExcess, out Omni.Logical.Scalar reconstructed),
                Is.True);
            Assert.That(reconstructed, Is.EqualTo(newTotalDistance));
            Assert.That(reconstructed > radius, Is.True);

            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(stepMagnitude, 15, out Omni.Logical.Scalar expectedCeiling),
                Is.True);
            Assert.That(precisionCeiling, Is.EqualTo(expectedCeiling));
        }

        [Test]
        public void ApproachCeilingComposition_NormalDistanceIsUnaffected()
        {
            Omni.Logical.Scalar radius = Parse("0.5");
            Omni.Logical.Scalar currentSurfaceDistance = Parse("9.5");
            Omni.Logical.Scalar minimum = Parse("1e-6");
            Omni.Logical.Scalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ApproachStepRatio, minimum,
                    out Omni.Logical.Scalar newSurfaceDistance),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryAdd(newSurfaceDistance, radius, out Omni.Logical.Scalar newTotalDistance),
                Is.True);
            Omni.Logical.Scalar stepMagnitude = AbsoluteDifference(
                newSurfaceDistance, currentSurfaceDistance);
            Omni.Logical.Scalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            Omni.Logical.Scalar ceiling = precisionCeiling < safeCeiling ? precisionCeiling : safeCeiling;

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out Omni.Logical.Scalar cappedTotalDistance, out Omni.Logical.Scalar pivotExcess),
                Is.True);

            Assert.That(precisionCeiling > newTotalDistance, Is.True);
            Assert.That(pivotExcess, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(cappedTotalDistance, Is.EqualTo(newTotalDistance));
        }

        [Test]
        public void FrameCeilingComposition_MatchesReportedHugeSphereCase()
        {
            Omni.Logical.Scalar radius = Parse("262144");
            Omni.Logical.Scalar safeCeiling = Parse("250000");
            Assert.That(
                Omni.Logical.Scalar.TryMultiply(radius, Parse("1.2"), out Omni.Logical.Scalar desiredTotalDistance),
                Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    desiredTotalDistance, safeCeiling,
                    out Omni.Logical.Scalar cappedTotalDistance, out Omni.Logical.Scalar pivotExcess),
                Is.True);

            Assert.That(desiredTotalDistance > safeCeiling, Is.True);
            Assert.That(safeCeiling < radius, Is.True);
            Assert.That(cappedTotalDistance, Is.EqualTo(safeCeiling));
            Assert.That(
                Omni.Logical.Scalar.TrySubtract(
                    desiredTotalDistance, safeCeiling, out Omni.Logical.Scalar expectedExcess),
                Is.True);
            Assert.That(pivotExcess, Is.EqualTo(expectedExcess));
            Assert.That(
                Omni.Logical.Scalar.TryAdd(cappedTotalDistance, pivotExcess, out Omni.Logical.Scalar reconstructed),
                Is.True);
            Assert.That(reconstructed, Is.EqualTo(desiredTotalDistance));
            Assert.That(reconstructed > radius, Is.True);
        }

        [Test]
        public void FrameCeilingComposition_SmallSphereIsUnaffected()
        {
            Omni.Logical.Scalar radius = Parse("131072");
            Omni.Logical.Scalar safeCeiling = Parse("250000");
            Assert.That(
                Omni.Logical.Scalar.TryMultiply(radius, Parse("1.2"), out Omni.Logical.Scalar desiredTotalDistance),
                Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    desiredTotalDistance, safeCeiling,
                    out Omni.Logical.Scalar cappedTotalDistance, out Omni.Logical.Scalar pivotExcess),
                Is.True);

            Assert.That(desiredTotalDistance < safeCeiling, Is.True);
            Assert.That(pivotExcess, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(cappedTotalDistance, Is.EqualTo(desiredTotalDistance));
        }

        [Test]
        public void ResolveSpaceLookRotation_HorizontalUsesCameraLocalUpFromBottomView()
        {
            Quaternion start = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            var delta = new Vector2(100f, 0f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, OmniLookRotationBasis.View, false, false, out Quaternion actual),
                Is.True);

            float angle = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Quaternion expected = Quaternion.AngleAxis(angle, start * Vector3.up) * start;
            Quaternion worldY = Quaternion.AngleAxis(angle, Vector3.up) * start;
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(actual, worldY), Is.GreaterThan(1f));
            Assert.That(
                Vector3.Angle(actual * Vector3.up, start * Vector3.up),
                Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_RollLockKeepsStartRollWhileYawAndPitchChange()
        {
            Quaternion start = Quaternion.Euler(10f, 40f, 30f);
            var delta = new Vector2(120f, 45f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, OmniLookRotationBasis.RollLock, false, false, out Quaternion actual),
                Is.True);

            Vector3 euler = actual.eulerAngles;
            Assert.That(Mathf.DeltaAngle(euler.z, 30f), Is.EqualTo(0f).Within(1e-3f), "ロールは開始時のまま。");
            float yaw = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            float pitch = delta.y * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Assert.That(Mathf.DeltaAngle(euler.y, 40f + yaw), Is.EqualTo(0f).Within(1e-3f));
            Assert.That(Mathf.DeltaAngle(euler.x, 10f + pitch), Is.EqualTo(0f).Within(1e-3f));
        }

        [Test]
        public void ResolveSpaceLookRotation_RollLockClampsPitchBeforeThePole()
        {
            Quaternion start = Quaternion.Euler(80f, 0f, 0f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, new Vector2(0f, 100000f), OmniLookRotationBasis.RollLock,
                    false, false, out Quaternion actual),
                Is.True);

            Assert.That(
                Mathf.DeltaAngle(0f, actual.eulerAngles.x), Is.EqualTo(89.9f).Within(1e-2f));
        }

        [Test]
        public void ResolveSpaceLookRotation_VerticalUsesYawedCameraLocalRight()
        {
            Quaternion start = Quaternion.Euler(63f, 117f, 41f);
            var delta = new Vector2(37f, -19f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, OmniLookRotationBasis.View, false, false, out Quaternion actual),
                Is.True);

            float yawDegrees = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            float pitchDegrees = delta.y * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Quaternion yaw = Quaternion.AngleAxis(yawDegrees, start * Vector3.up) * start;
            Quaternion expected = Quaternion.AngleAxis(
                pitchDegrees, yaw * Vector3.right) * yaw;
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_SegmentedEventsConvergeToSameRotation()
        {
            Quaternion start = Quaternion.Euler(278f, 15f, 93f);
            Vector2[] segments =
            {
                new(9f, -4f),
                new(11f, -7f),
                new(17f, -8f),
            };
            foreach (OmniLookRotationBasis basis in new[]
                     {
                         OmniLookRotationBasis.World,
                         OmniLookRotationBasis.View,
                     })
            {
                Vector2 cumulative = Vector2.zero;
                Quaternion segmented = start;
                foreach (Vector2 segment in segments)
                {
                    cumulative += segment;
                    Assert.That(
                        OmniNavigationMath.TryResolveSpaceLookRotation(
                            start, cumulative, basis, false, false, out segmented),
                        Is.True);
                }

                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, new Vector2(37f, -19f), basis,
                        false, false, out Quaternion single),
                    Is.True);
                Assert.That(
                    Quaternion.Angle(segmented, single),
                    Is.LessThan(1e-4f),
                    basis.ToString());
            }
        }

        [Test]
        public void ResolveSpaceLookRotation_AppliesConfiguredInversionExactlyOnce()
        {
            Quaternion start = Quaternion.Euler(25f, 70f, 130f);
            var delta = new Vector2(31f, -23f);

            foreach (OmniLookRotationBasis basis in new[]
                     {
                         OmniLookRotationBasis.World,
                         OmniLookRotationBasis.View,
                     })
            {
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, delta, basis, true, true, out Quaternion inverted),
                    Is.True);
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, -delta, basis, false, false, out Quaternion expected),
                    Is.True);
                Assert.That(
                    Quaternion.Angle(inverted, expected),
                    Is.LessThan(1e-4f),
                    basis.ToString());
            }
        }

        [Test]
        public void ResolveSpaceLookRotation_RejectsNonFiniteInput()
        {
            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    Quaternion.identity,
                    new Vector2(float.NaN, 0f),
                    OmniLookRotationBasis.World,
                    false,
                    false,
                    out Quaternion actual),
                Is.False);
            Assert.That(actual, Is.EqualTo(Quaternion.identity));
        }

        [Test]
        public void ResolveSpaceLookRotation_WorldHorizontalUsesWorldUpFromRolledView()
        {
            Quaternion start = Quaternion.Euler(20f, 35f, 90f);
            var delta = new Vector2(100f, 0f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, OmniLookRotationBasis.World,
                    false, false, out Quaternion actual),
                Is.True);

            float angle = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Quaternion expected = Quaternion.AngleAxis(angle, Vector3.up) * start;
            Quaternion viewBasis =
                Quaternion.AngleAxis(angle, start * Vector3.up) * start;
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(actual, viewBasis), Is.GreaterThan(1f));
        }

        [Test]
        public void ResolveSpaceLookRotation_ZeroDeltaPreservesStartForBothBases()
        {
            Quaternion start = Quaternion.Euler(37f, 121f, 89f);
            foreach (OmniLookRotationBasis basis in new[]
                     {
                         OmniLookRotationBasis.World,
                         OmniLookRotationBasis.View,
                     })
            {
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, Vector2.zero, basis, false, false, out Quaternion actual),
                    Is.True);
                Assert.That(Quaternion.Angle(actual, start), Is.LessThan(1e-4f), basis.ToString());
            }
        }

        [Test]
        public void ResolveSpaceLookRotation_BothBasesRemainFiniteAtTopAndBottomViews()
        {
            Quaternion[] starts =
            {
                Quaternion.LookRotation(Vector3.up, Vector3.forward),
                Quaternion.LookRotation(Vector3.down, Vector3.forward),
            };
            foreach (Quaternion start in starts)
            foreach (OmniLookRotationBasis basis in new[]
                     {
                         OmniLookRotationBasis.World,
                         OmniLookRotationBasis.View,
                     })
            {
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, new Vector2(23f, -17f), basis,
                        false, false, out Quaternion actual),
                    Is.True);
                Assert.That(
                    float.IsFinite(actual.x) && float.IsFinite(actual.y) &&
                    float.IsFinite(actual.z) && float.IsFinite(actual.w),
                    Is.True,
                    basis.ToString());
            }
        }

        [Test]
        public void ResolveSpaceLookRotation_WorldHorizontalAtTopAndBottomIsScreenYawNotRoll()
        {
            Quaternion[] starts =
            {
                Quaternion.LookRotation(Vector3.up, Vector3.forward),
                Quaternion.LookRotation(Vector3.down, Vector3.forward),
            };

            foreach (Quaternion start in starts)
            {
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, new Vector2(40f, 0f), OmniLookRotationBasis.World,
                        false, false, out Quaternion actual),
                    Is.True);

                Vector3 startForward = start * Vector3.forward;
                Vector3 startRight = start * Vector3.right;
                Vector3 startUp = start * Vector3.up;
                Vector3 actualForward = actual * Vector3.forward;
                Vector3 actualUp = actual * Vector3.up;

                Assert.That(
                    Vector3.Angle(startForward, actualForward),
                    Is.GreaterThan(5f),
                    "水平ドラッグで前方が変わらなければ、YawではなくRollになっている。");
                Assert.That(
                    Vector3.Dot(actualForward, startRight),
                    Is.GreaterThan(0f),
                    "右ドラッグは画面右方向へ旋回する。");
                Assert.That(
                    Vector3.Angle(startUp, actualUp),
                    Is.LessThan(0.01f),
                    "真上・真下では開始時View Upを軸にするため、水平ドラッグでロールしない。");
            }
        }

        [Test]
        public void ResolveSpaceLookRotation_WorldYawAxisTransitionsContinuouslyNearPole()
        {
            Quaternion before = Quaternion.LookRotation(
                Quaternion.AngleAxis(17.9f, Vector3.right) * Vector3.up,
                Vector3.forward);
            Quaternion after = Quaternion.LookRotation(
                Quaternion.AngleAxis(18.1f, Vector3.right) * Vector3.up,
                Vector3.forward);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    before, new Vector2(40f, 0f), OmniLookRotationBasis.World,
                    false, false, out Quaternion resolvedBefore),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    after, new Vector2(40f, 0f), OmniLookRotationBasis.World,
                    false, false, out Quaternion resolvedAfter),
                Is.True);

            Assert.That(
                Quaternion.Angle(resolvedBefore, resolvedAfter),
                Is.LessThan(1f),
                "極付近の補間境界をまたいでも回転が跳ばない。");
        }

        [Test]
        public void SpaceLookScenarioMatrix_ContainsFifteenResolvableCells()
        {
            string[] scenarioIds = InteractionStageSpaceLookGpu.GetScenarioIdsForTesting();
            Assert.That(scenarioIds, Has.Length.EqualTo(15));

            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string scenarioId in scenarioIds)
            {
                Assert.That(uniqueIds.Add(scenarioId), Is.True, scenarioId);
                Assert.That(
                    InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                        scenarioId,
                        out Quaternion rotation,
                        out Vector2 drag),
                    Is.True,
                    scenarioId);
                Assert.That(rotation.x, Is.Not.NaN, scenarioId);
                Assert.That(rotation.y, Is.Not.NaN, scenarioId);
                Assert.That(rotation.z, Is.Not.NaN, scenarioId);
                Assert.That(rotation.w, Is.Not.NaN, scenarioId);
                Assert.That(drag.sqrMagnitude, Is.GreaterThan(0.0f), scenarioId);

                if (scenarioId.EndsWith("-horizontal", StringComparison.Ordinal) ||
                    scenarioId.EndsWith("-horizontal-world", StringComparison.Ordinal))
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(40.0f, 0.0f)), scenarioId);
                }
                else if (scenarioId.EndsWith("-vertical", StringComparison.Ordinal))
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(0.0f, 40.0f)), scenarioId);
                }
                else
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(30.0f, 24.0f)), scenarioId);
                }
            }

            scenarioIds[0] = "mutated";
            Assert.That(
                InteractionStageSpaceLookGpu.GetScenarioIdsForTesting()[0],
                Is.EqualTo("upright-horizontal"));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    "sideways-horizontal",
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void SpaceLookScenarioRotationBasis_IsExplicit()
        {
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveLookRotationBasisForTesting(
                    "roll-horizontal-world", out OmniLookRotationBasis worldBasis),
                Is.True);
            Assert.That(worldBasis, Is.EqualTo(OmniLookRotationBasis.World));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveLookRotationBasisForTesting(
                    "top-horizontal-world", out OmniLookRotationBasis topWorldBasis),
                Is.True);
            Assert.That(topWorldBasis, Is.EqualTo(OmniLookRotationBasis.World));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveLookRotationBasisForTesting(
                    "roll-horizontal", out OmniLookRotationBasis viewBasis),
                Is.True);
            Assert.That(viewBasis, Is.EqualTo(OmniLookRotationBasis.View));
        }

        [Test]
        public void SpaceLookScenarioOrientations_AreDeterministic()
        {
            AssertSpaceLookOrientation(
                "upright-horizontal", Vector3.forward, Vector3.up);
            AssertSpaceLookOrientation(
                "top-horizontal", Vector3.down, Vector3.forward);
            AssertSpaceLookOrientation(
                "bottom-horizontal", Vector3.up, Vector3.forward);
            AssertSpaceLookOrientation(
                "roll-horizontal", Vector3.forward, Vector3.left);
        }

        [Test]
        public void SpaceLookWithForwardScenario_ResolvesPreDragWChord()
        {
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    "upright-horizontal-w",
                    out Quaternion rotation,
                    out Vector2 drag),
                Is.True);
            Assert.That(rotation, Is.EqualTo(Quaternion.identity));
            Assert.That(drag, Is.EqualTo(new Vector2(40.0f, 0.0f)));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolvePreDragVirtualKeyForTesting(
                    "upright-horizontal-w", out int virtualKey),
                Is.True);
            Assert.That(virtualKey, Is.EqualTo(0x57));
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, true, false)]
        public void SpaceLookEligibility_Rejects2DAndRotationLock(
            bool in2DMode,
            bool rotationLocked,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.IsRotationEligibleForTesting(
                    in2DMode,
                    rotationLocked),
                Is.EqualTo(expected));
        }

        [TestCase(EventType.MouseDown, EventType.MouseDown, true)]
        [TestCase(EventType.Used, EventType.MouseDown, true)]
        [TestCase(EventType.Ignore, EventType.MouseDown, true)]
        [TestCase(EventType.Used, EventType.MouseDrag, false)]
        [TestCase(EventType.MouseDrag, EventType.MouseDrag, false)]
        [TestCase(EventType.Repaint, EventType.Repaint, false)]
        public void SpaceLookMouseDownDetection_FallsBackToRawTypeForTesting(
            EventType type,
            EventType rawType,
            bool expected)
        {
            // Scene View以外へフォーカスがある状態からのRMB押下は、Unity内部のフォーカス
            // 確立処理がtypeだけをUsed等へ書き換えることが実機検証で確認されています。
            // rawTypeへフォールバックしないとMouseDownを取りこぼします。
            Assert.That(
                OmniSpaceLookDriver.IsMouseDownObservedForTesting(type, rawType),
                Is.EqualTo(expected));
        }

        [TestCase(true, UnityEditor.ViewTool.Pan, true)]
        [TestCase(true, UnityEditor.ViewTool.None, true)]
        [TestCase(false, UnityEditor.ViewTool.FPS, true)]
        [TestCase(false, UnityEditor.ViewTool.Pan, false)]
        public void SpaceLookDragOwnership_LatchedMouseDownDoesNotWaitForUnityFpsTool(
            bool hasLatchedGesture,
            UnityEditor.ViewTool viewTool,
            bool expected)
        {
            // beforeSceneGuiがUnity標準clutchより先に呼ばれるため、最初のMouseDragでは
            // Tools.viewToolがまだFPSではありません。MouseDownで所有済みならその順序に
            // 依存せずOmniが同じgestureを継続しなければなりません。
            Assert.That(
                OmniSpaceLookDriver.ShouldHandleDragForTesting(
                    hasLatchedGesture,
                    viewTool),
                Is.EqualTo(expected));
        }

        [Test]
        public void SpaceLookInput_ObservesMouseDownThenAppliesEveryMouseDragImmediately()
        {
            string controllerSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs"));
            int beforeSceneGui = controllerSource.IndexOf(
                "private static void OnBeforeSceneGui", StringComparison.Ordinal);
            int shortcut = controllerSource.IndexOf(
                "[Shortcut(\"Omni/Frame Logical Selection\"", StringComparison.Ordinal);
            int duringSceneGui = controllerSource.IndexOf(
                "private static void OnSceneGui", StringComparison.Ordinal);
            int nativeInputMarker = controllerSource.IndexOf(
                "private static void MarkNativeViewportInput", StringComparison.Ordinal);

            Assert.That(beforeSceneGui, Is.GreaterThanOrEqualTo(0));
            Assert.That(shortcut, Is.GreaterThan(beforeSceneGui));
            Assert.That(duringSceneGui, Is.GreaterThan(shortcut));
            Assert.That(nativeInputMarker, Is.GreaterThan(duringSceneGui));
            string beforeSceneGuiBody = controllerSource.Substring(
                beforeSceneGui, shortcut - beforeSceneGui);
            StringAssert.Contains(
                "OmniSpaceLookDriver.ObserveBeforeSceneGui", beforeSceneGuiBody);
            StringAssert.DoesNotContain(
                "OmniSpaceLookDriver.TryHandleSceneGui", beforeSceneGuiBody,
                "The pre-Unity phase must not consume the drag or Unity opens an RMB popup.");
            string duringSceneGuiBody = controllerSource.Substring(
                duringSceneGui, nativeInputMarker - duringSceneGui);
            StringAssert.Contains(
                "OmniSpaceLookDriver.TryHandleSceneGui", duringSceneGuiBody);

            string driverSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/SceneViewNavigation/OmniSpaceLookDriver.cs"));
            int observer = driverSource.IndexOf(
                "internal static void ObserveBeforeSceneGui", StringComparison.Ordinal);
            int handler = driverSource.IndexOf(
                "internal static bool TryHandleSceneGui", StringComparison.Ordinal);
            Assert.That(observer, Is.GreaterThanOrEqualTo(0));
            Assert.That(handler, Is.GreaterThan(observer));
            string observerBody = driverSource.Substring(observer, handler - observer);
            StringAssert.Contains("current.type == EventType.ContextClick", observerBody);
            StringAssert.Contains("OmniSceneMenuShortcut.CancelPendingMenu(sceneView)", observerBody);
            Assert.That(OmniSceneMenuShortcut.IsSupported, Is.True,
                "Installed Unity must support cancelling only the pending Scene View menu.");

            string handlerBody = driverSource.Substring(handler);
            StringAssert.Contains("TryMoveCamera", handlerBody);
            StringAssert.DoesNotContain("TryApplyTrackballOrbitAroundTarget", handlerBody,
                "RMB Look must not become pivot Orbit in orthographic projection.");
            StringAssert.Contains(
                "current.Use()", handlerBody,
                "Once Omni has applied a resolved rotation immediately, it must consume the " +
                "event so Unity's world-up FPS rotation does not also apply and double-draw.");
        }

        [Test]
        public void SpaceLookAndFreeFlight_ComposeTranslationBeforeRotationApplication()
        {
            string freeFlightSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/SceneViewNavigation/OmniFreeFlightDriver.cs"));
            string spaceLookSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/SceneViewNavigation/OmniSpaceLookDriver.cs"));

            StringAssert.Contains(
                "OmniSpaceLookDriver.NotifyTranslation(sceneView, translation)",
                freeFlightSource,
                "Free-flight translation must rebase the delayed RMB-look origin.");
            StringAssert.Contains(
                "TryRebaseForTranslation", spaceLookSource,
                "Delayed RMB look must not restore the mouse-down StartEye after free-flight movement.");
        }

        [Test]
        public void SpaceLookTranslationRebase_PreservesExactDisplacement()
        {
            Omni.Logical.Position3 originEye = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Parse("1e20"), Parse("-2e20"), Parse("3e20")));
            Omni.Logical.Position3 originFocus = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Parse("1e20"), Parse("-2e20"), Parse("3.000000000000001e20")));
            Omni.Logical.Vector3 translation = new Omni.Logical.Vector3(
                Parse("125"), Parse("-250"), Parse("500"));

            Assert.That(
                OmniSpaceLookDriver.TryRebaseForTranslation(
                    originEye,
                    originFocus,
                    translation,
                    out Omni.Logical.Position3 rebasedEye,
                    out Omni.Logical.Position3 rebasedFocus),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    rebasedEye, originEye, out Omni.Logical.Vector3 eyeDelta),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    rebasedFocus, originFocus, out Omni.Logical.Vector3 focusDelta),
                Is.True);
            Assert.That(eyeDelta, Is.EqualTo(translation));
            Assert.That(focusDelta, Is.EqualTo(translation));
        }

        [TestCase(EventType.MouseDown, 1, false, 100.0f, 100.0f, true)]
        [TestCase(EventType.MouseDrag, 1, false, 799.0f, 599.0f, true)]
        [TestCase(EventType.MouseDown, 1, false, -1.0f, 100.0f, false)]
        [TestCase(EventType.MouseDrag, 1, false, 800.0f, 100.0f, false)]
        [TestCase(EventType.MouseDown, 0, false, 100.0f, 100.0f, false)]
        [TestCase(EventType.MouseDown, 1, true, 100.0f, 100.0f, false)]
        [TestCase(EventType.Repaint, 1, false, 100.0f, 100.0f, false)]
        public void SpaceLookPointerOwnership_UsesCurrentSceneGuiViewportNotMouseOverCache(
            EventType eventType,
            int button,
            bool alt,
            float x,
            float y,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.IsPointerEventOwnedBySceneViewForTesting(
                    eventType,
                    button,
                    alt,
                    new Vector2(x, y),
                    800,
                    600),
                Is.EqualTo(expected));
        }

        [TestCase(true, EventType.MouseDrag, 1, false, -100.0f, 100.0f, true)]
        [TestCase(true, EventType.MouseDrag, 1, false, 900.0f, 700.0f, true)]
        [TestCase(false, EventType.MouseDrag, 1, false, 900.0f, 100.0f, false)]
        [TestCase(true, EventType.MouseDrag, 1, true, 900.0f, 100.0f, false)]
        [TestCase(true, EventType.MouseDown, 1, false, 900.0f, 100.0f, false)]
        public void SpaceLookLatchedGesture_KeepsOwnershipOutsideViewportUntilRelease(
            bool hasLatchedGesture,
            EventType eventType,
            int button,
            bool alt,
            float x,
            float y,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.ShouldRoutePointerEventForTesting(
                    hasLatchedGesture,
                    eventType,
                    button,
                    alt,
                    new Vector2(x, y),
                    800,
                    600),
                Is.EqualTo(expected));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void SpaceLookIgnoreTermination_ContinuesWhileApplicationActive(bool applicationActive, bool expected)
        {
            Assert.That(OmniSpaceLookDriver.ShouldCancelOnIgnoreForTesting(applicationActive), Is.EqualTo(expected));
        }

        [Test]
        public void RmbModeScenarioMatrix_ContainsNineResolvableCells()
        {
            string[] scenarioIds = InteractionStageSpaceLookGpu.GetModeScenarioIdsForTesting();
            Assert.That(scenarioIds, Has.Length.EqualTo(9));

            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string scenarioId in scenarioIds)
            {
                Assert.That(uniqueIds.Add(scenarioId), Is.True, scenarioId);
                Assert.That(
                    InteractionStageSpaceLookGpu.TryResolveModeScenarioForTesting(
                        scenarioId,
                        out string mode,
                        out Vector2 drag),
                    Is.True,
                    scenarioId);
                Assert.That(mode, Is.Not.Empty, scenarioId);
                Assert.That(drag.sqrMagnitude, Is.GreaterThan(0.0f), scenarioId);

                if (scenarioId.EndsWith("-horizontal", StringComparison.Ordinal))
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(new Vector2(40.0f, 0.0f)),
                        scenarioId);
                }
                else if (scenarioId.EndsWith("-vertical", StringComparison.Ordinal))
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(new Vector2(0.0f, 40.0f)),
                        scenarioId);
                }
                else
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(new Vector2(30.0f, 24.0f)),
                        scenarioId);
                }
            }

            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveModeScenarioForTesting(
                    "orthographic-sideways",
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void RmbGpuVerification_RecordsOnlyAfterPostGestureSettleWindow()
        {
            string source = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/Diagnostics/InteractionStageSpaceLookGpu.cs"));
            int requestMethod = source.IndexOf(
                "private static void RequestRightDrag()",
                StringComparison.Ordinal);
            int recordMethod = source.IndexOf(
                "private static void RecordPostInputState()",
                StringComparison.Ordinal);
            string requestBody = source.Substring(
                requestMethod,
                recordMethod - requestMethod);
            StringAssert.Contains(
                "Begin(Phase.SettleAfterInput, PostGestureStabilityUpdates);",
                requestBody);
            StringAssert.DoesNotContain("Phase.RecordAfterInput", requestBody);

            int settleCase = source.IndexOf(
                "case Phase.SettleAfterInput:",
                StringComparison.Ordinal);
            int confirmCase = source.IndexOf(
                "case Phase.ConfirmAfterInput:",
                StringComparison.Ordinal);
            int verifyCase = source.IndexOf(
                "case Phase.Verify:",
                StringComparison.Ordinal);
            Assert.That(requestMethod, Is.GreaterThanOrEqualTo(0));
            Assert.That(recordMethod, Is.GreaterThan(requestMethod));
            Assert.That(settleCase, Is.GreaterThanOrEqualTo(0));
            Assert.That(confirmCase, Is.GreaterThan(settleCase));
            Assert.That(verifyCase, Is.GreaterThan(confirmCase));
            StringAssert.Contains(
                "RecordPostInputState();",
                source.Substring(settleCase, confirmCase - settleCase));
            StringAssert.DoesNotContain(
                "BeginCapture(before: false);",
                source.Substring(settleCase, confirmCase - settleCase));
            StringAssert.Contains(
                "BeginCapture(before: false);",
                source.Substring(confirmCase, verifyCase - confirmCase));

            int verifyMethod = source.IndexOf(
                "private static void Verify()",
                StringComparison.Ordinal);
            string recordBody = source.Substring(
                recordMethod,
                verifyMethod - recordMethod);
            StringAssert.Contains(
                "Begin(Phase.ConfirmAfterInput, PostGestureConfirmationUpdates);",
                recordBody);
        }

        [TestCase(false, false, "Unity")]
        [TestCase(false, true, "Unity")]
        [TestCase(true, false, "Radial")]
        [TestCase(true, true, "Unity")]
        public void RmbTargetEvidence_SelectsGpuIdProjectionWithoutColourFallback(
            bool radialFixture,
            bool orthographic,
            string expected)
        {
            Assert.That(
                InteractionStageSpaceLookGpu.ResolveTargetMaskProjectionForTesting(
                    radialFixture,
                    orthographic).ToString(),
                Is.EqualTo(expected));
        }

        [TestCase("upright-horizontal", false)]
        [TestCase("roll-diagonal", false)]
        [TestCase("orthographic-roll-horizontal", false)]
        [TestCase("2d-diagonal", false)]
        [TestCase("locked-horizontal", false)]
        public void RmbTargetEvidence_DoesNotMutateAuthoringMaterialForVerification(
            string scenarioId,
            bool expected)
        {
            Assert.That(
                InteractionStageSpaceLookGpu
                    .RequiresDedicatedTargetColourForTesting(scenarioId),
                Is.EqualTo(expected));
        }

        [Test]
        public void ApplyLookInversion()
        {
            var delta = new Vector2(3f, -5f);

            {
                // 両方OFF: 何も変えない。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, false, false);
                Assert.That(result, Is.EqualTo(delta));
            }
            {
                // 左右のみON: xだけ反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, true, false);
                Assert.That(result, Is.EqualTo(new Vector2(-3f, -5f)));
            }
            {
                // 上下のみON: yだけ反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, false, true);
                Assert.That(result, Is.EqualTo(new Vector2(3f, 5f)));
            }
            {
                // 両方ON: 両軸とも反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, true, true);
                Assert.That(result, Is.EqualTo(new Vector2(-3f, 5f)));
            }

        }

        [Test]
        public void PointerSurfaceIntersection_ReturnsExactTrianglePoint()
        {
            Vector3[] local =
            {
                new(-2f, -1f, 10f),
                new(2f, -1f, 10f),
                new(0f, 3f, 10f),
            };
            var mapped = new List<Unity.Mathematics.float3>
            {
                local[0],
                local[1],
                local[2],
            };
            var valid = new List<bool> { true, true, true };

            Assert.That(
                OmniPointerSurfaceResolver.TryIntersectMappedMesh(
                    new Ray(Vector3.zero, Vector3.forward),
                    local,
                    new[] { 0, 1, 2 },
                    mapped,
                    valid,
                    out Vector3 localSurface,
                    out Vector3 mappedSurface),
                Is.True);
            Assert.That(localSurface, Is.EqualTo(new Vector3(0f, 0f, 10f)));
            Assert.That(mappedSurface, Is.EqualTo(new Vector3(0f, 0f, 10f)));
        }

        [Test]
        public void PointerSurfaceIntersection_LogOrthographicUsesProjectedTriangle()
        {
            Assert.That(
                OmniPointerSurfaceResolver.TryGetScreenBarycentric(
                    new Vector2(25f, 25f),
                    new Vector2(0f, 0f),
                    new Vector2(100f, 0f),
                    new Vector2(0f, 100f),
                    out float wa,
                    out float wb,
                    out float wc),
                Is.True);
            Assert.That(wa, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(wb, Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(wc, Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(
                OmniPointerSurfaceResolver.TryGetScreenBarycentric(
                    new Vector2(101f, 101f),
                    new Vector2(0f, 0f),
                    new Vector2(100f, 0f),
                    new Vector2(0f, 100f),
                    out _,
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void PointerSurfaceIntersection_UsesNearestOverlappingTriangle()
        {
            Vector3[] local =
            {
                new(-1f, -1f, 20f), new(1f, -1f, 20f), new(0f, 1f, 20f),
                new(-1f, -1f, 5f), new(1f, -1f, 5f), new(0f, 1f, 5f),
            };
            var mapped = new List<Unity.Mathematics.float3>();
            for (int i = 0; i < local.Length; i++)
            {
                mapped.Add(local[i]);
            }

            Assert.That(
                OmniPointerSurfaceResolver.TryIntersectMappedMesh(
                    new Ray(Vector3.zero, Vector3.forward),
                    local,
                    new[] { 0, 1, 2, 3, 4, 5 },
                    mapped,
                    new[] { true, true, true, true, true, true },
                    out Vector3 localSurface,
                    out _),
                Is.True);
            Assert.That(localSurface.z, Is.EqualTo(5f).Within(1e-5f));
        }

        private static Omni.Logical.Scalar Parse(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);

        private static void AssertProjectedRadialPerspectiveGui(
            in RadialSettings curve, Matrix4x4 projection,
            in Omni.Logical.Position3 anchor, in Omni.Logical.Position3 eye,
            float width, float height, Vector2 expected)
        {
            Assert.That(Omni.Logical.Position3.TryDifference(
                anchor, eye, out Omni.Logical.Vector3 relative), Is.True);
            Assert.That(curve.TryMap(relative, out Unity.Mathematics.float3 mapped), Is.True);
            Vector4 clip = projection * new Vector4(mapped.x, mapped.y, -mapped.z, 1f);
            Assert.That(clip.w, Is.GreaterThan(0f));
            Vector2 actual = new Vector2(
                (((clip.x / clip.w) + 1f) * 0.5f) * width,
                (1f - (((clip.y / clip.w) + 1f) * 0.5f)) * height);
            Assert.That(Vector2.Distance(actual, expected), Is.LessThanOrEqualTo(0.01f));
        }

        private static Omni.Logical.Scalar AbsoluteDifference(
            in Omni.Logical.Scalar left,
            in Omni.Logical.Scalar right)
        {
            Assert.That(Omni.Logical.Scalar.TrySubtract(left, right, out Omni.Logical.Scalar difference), Is.True);
            if (difference < Omni.Logical.Scalar.Zero)
            {
                Assert.That(Omni.Logical.Scalar.TryNegate(difference, out difference), Is.True);
            }

            return difference;
        }

        private static void AssertSpaceLookOrientation(
            string scenarioId,
            Vector3 expectedForward,
            Vector3 expectedUp)
        {
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    scenarioId,
                    out Quaternion rotation,
                    out _),
                Is.True,
                scenarioId);
            Assert.That(
                Vector3.Angle(rotation * Vector3.forward, expectedForward),
                Is.LessThan(1e-4f),
                scenarioId + " forward");
            Assert.That(
                Vector3.Angle(rotation * Vector3.up, expectedUp),
                Is.LessThan(1e-4f),
                scenarioId + " up");
        }

        private static void AssertNear(
            in Omni.Logical.Scalar value,
            float expected,
            float tolerance)
        {
            Assert.That(value.TryToFloat(out float actual), Is.True);
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance));
        }
        // ---- 選択が無いときの自由飛行の基準距離（表示しているオブジェクト群から） ----

        private static Omni.Logical.Position3 PositionAt(double x, double y, double z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x, out Omni.Logical.Scalar sx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y, out Omni.Logical.Scalar sy), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(z, out Omni.Logical.Scalar sz), Is.True);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx, sy, sz));
        }

        private static OmniNavigationTarget TargetAt(double x, double y, double z, double diameter)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(diameter, out Omni.Logical.Scalar d), Is.True);
            return new OmniNavigationTarget(PositionAt(x, y, z), d);
        }

        private static double ToDouble(in Omni.Logical.Scalar value)
        {
            Assert.That(value.TryToFloat(out float result), Is.True);
            return result;
        }

        /// <summary>画角60度・16:9の対角の半角（radian）。</summary>
        private static float HalfDiagonal()
        {
            float tanV = Mathf.Tan(30f * Mathf.Deg2Rad);
            float tanH = tanV * (16f / 9f);
            return Mathf.Atan(Mathf.Sqrt((tanV * tanV) + (tanH * tanH)));
        }

        [Test]
        public void VisibleReferenceDistanceUsesTheNearestVisibleSurface()
        {
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 1000d, 100d),     // 前方、表面距離 950
                TargetAt(0d, 0d, 400d, 20d),       // 前方、表面距離 390
                TargetAt(0d, 0d, -50d, 10d),       // 後ろ（視野外）、表面距離 45
            };

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(ToDouble(distance), Is.EqualTo(390d).Within(0.01d), "後ろにある近い物は数えない");
        }

        [Test]
        public void VisibleReferenceDistanceFallsBackToTheNearestOverallWhenNothingIsVisible()
        {
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, -300d, 10d),
                TargetAt(0d, 0d, -80d, 10d),
            };

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(ToDouble(distance), Is.EqualTo(75d).Within(0.01d));
        }

        [Test]
        public void VisibleReferenceDistanceCountsAnObjectThatOnlyGrazesTheFrustum()
        {
            // 視野の外側にある中心でも、巨大な外接球の縁が視野へ入っていれば見えている（地球の縁など）。
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(10000d, 0d, 1000d, 20000d),   // 中心は右へ大きく外れるが、半径10000の球が視野へかかる
            };

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(ToDouble(distance), Is.EqualTo(Math.Sqrt((10000d * 10000d) + (1000d * 1000d)) - 10000d).Within(0.5d));
        }

        [Test]
        public void VisibleReferenceDistanceUsesAFractionOfTheDiameterInsideAnObject()
        {
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 0d, 2000d),      // 目はこの球の内側
            };

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(
                ToDouble(distance),
                Is.EqualTo(2000d * OmniNavigationMath.InsideTargetDistanceDiameterRatio).Within(0.01d),
                "内側では速度が0にならないよう、直径の一定割合を距離とする");
        }

        /// <summary>
        /// 広い地形の上に立つと、地形の外接球は常に目を含みます。その内側の候補（直径の1%）より、
        /// 外側に見えている候補を優先します（Oasisの飛行が0.7m/sまで落ちた不具合の回帰）。
        /// </summary>
        [Test]
        public void VisibleReferenceDistancePrefersOutsideCandidatesOverTheEnclosingEnvelope()
        {
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 0d, 1000d),      // 目はこの球の内側（直径の1% = 10m）
                TargetAt(0d, 0d, 400d, 20d),      // 前方の外側の候補（表面距離 390m）
            };
            var scratch = new List<OmniNavigationTarget>();

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(ToDouble(distance), Is.EqualTo(390d).Within(0.01d));

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                    candidates, ApproximateOf(candidates), Omni.Logical.Position3.Zero,
                    Vector3.forward, HalfDiagonal(), scratch, out Omni.Logical.Scalar pruned),
                Is.True);
            Assert.That(pruned.Equals(distance), Is.True);

            // 外側に見えている候補が無ければ（後方だけ）、内側の候補を使います。
            var behind = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 0d, 1000d),
                TargetAt(0d, 0d, -400d, 20d),
            };
            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    behind, Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out Omni.Logical.Scalar fromInside),
                Is.True);
            Assert.That(ToDouble(fromInside), Is.EqualTo(10d).Within(0.01d));
        }

        [Test]
        public void VisibleReferenceDistanceWithoutCandidatesFails()
        {
            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    new List<OmniNavigationTarget>(), Omni.Logical.Position3.Zero, Vector3.forward,
                    HalfDiagonal(), out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    null, Omni.Logical.Position3.Zero, Vector3.forward, HalfDiagonal(), out _),
                Is.False);
        }

        [Test]
        public void VisibleReferenceDistanceIgnoresTheFrustumWhenTheHalfAngleIsZero()
        {
            // 正投影など視錐台の円錐が使えないときは、後ろの物も含めて全体の最寄りを返す。
            var candidates = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 500d, 10d),
                TargetAt(0d, 0d, -60d, 10d),
            };

            Assert.That(
                OmniNavigationMath.TryResolveVisibleReferenceDistance(
                    candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                    0f, out Omni.Logical.Scalar distance),
                Is.True);
            Assert.That(ToDouble(distance), Is.EqualTo(55d).Within(0.01d));
        }

        [Test]
        public void SmoothReferenceDistanceMovesInLogSpaceWithoutOvershoot()
        {
            // 初回（previous=0）は平滑化せず目標をそのまま使う。
            Assert.That(OmniNavigationMath.SmoothReferenceDistance(0f, 100f, 0.1d, 0.3d), Is.EqualTo(100f));
            // 目標が10000倍へ跳んでも、1ステップでは対数領域で途中までしか進まず、目標を越えない。
            float next = OmniNavigationMath.SmoothReferenceDistance(100f, 1e6f, 0.1d, 0.3d);
            Assert.That(next, Is.GreaterThan(100f).And.LessThan(1e6f));
            // 幾何平均より手前（ブレンド < 0.5）で、段差にならない。
            Assert.That(next, Is.LessThan(1e4f));
            // 十分長い時間では目標へ収束する。
            Assert.That(OmniNavigationMath.SmoothReferenceDistance(100f, 1e6f, 30d, 0.3d), Is.EqualTo(1e6f).Within(1e3f));
            // 目標が不正なら前の値を保つ。
            Assert.That(OmniNavigationMath.SmoothReferenceDistance(50f, float.NaN, 0.1d, 0.3d), Is.EqualTo(50f));
            // 下りも対称。
            float down = OmniNavigationMath.SmoothReferenceDistance(1e6f, 100f, 0.1d, 0.3d);
            Assert.That(down, Is.LessThan(1e6f).And.GreaterThan(100f));
        }

        private static List<double> ApproximateOf(List<OmniNavigationTarget> targets)
        {
            var approximate = new List<double>();
            foreach (OmniNavigationTarget target in targets)
            {
                Assert.That(target.Position.Value.X.TryToDouble(out double x), Is.True);
                Assert.That(target.Position.Value.Y.TryToDouble(out double y), Is.True);
                Assert.That(target.Position.Value.Z.TryToDouble(out double z), Is.True);
                Assert.That(target.Diameter.TryToDouble(out double diameter), Is.True);
                approximate.Add(x);
                approximate.Add(y);
                approximate.Add(z);
                approximate.Add(diameter * 0.5d);
            }

            return approximate;
        }

        /// <summary>候補を絞り込む版は、全候補へ正確な演算を掛ける版と同じ値を返します。</summary>
        [Test]
        public void PrunedVisibleReferenceDistanceMatchesTheExactSearch()
        {
            var random = new System.Random(2468);
            var scratch = new List<OmniNavigationTarget>();
            for (int round = 0; round < 60; round++)
            {
                // 近距離から宇宙規模まで、桁の違う配置を混ぜます。
                double scale = System.Math.Pow(10d, round % 6 * 3);
                var candidates = new List<OmniNavigationTarget>();
                for (int i = 0; i < 150; i++)
                {
                    candidates.Add(TargetAt(
                        (random.NextDouble() - 0.5d) * 200d * scale,
                        (random.NextDouble() - 0.5d) * 200d * scale,
                        (random.NextDouble() - 0.5d) * 200d * scale,
                        0.5d + (random.NextDouble() * 20d * scale)));
                }

                List<double> approximate = ApproximateOf(candidates);
                for (int query = 0; query < 8; query++)
                {
                    Omni.Logical.Position3 eye = PositionAt(
                        (random.NextDouble() - 0.5d) * 250d * scale,
                        (random.NextDouble() - 0.5d) * 250d * scale,
                        (random.NextDouble() - 0.5d) * 250d * scale);
                    Vector3 forward = new Vector3(
                        (float)(random.NextDouble() - 0.5d),
                        (float)(random.NextDouble() - 0.5d),
                        (float)(random.NextDouble() - 0.5d)).normalized;
                    float half = query % 4 == 0 ? 0f : HalfDiagonal();

                    bool expectedOk = OmniNavigationMath.TryResolveVisibleReferenceDistance(
                        candidates, in eye, forward, half, out Omni.Logical.Scalar expected);
                    bool actualOk = OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                        candidates, approximate, in eye, forward, half, scratch,
                        out Omni.Logical.Scalar actual);

                    Assert.That(actualOk, Is.EqualTo(expectedOk), $"round={round} query={query}");
                    if (expectedOk)
                    {
                        Assert.That(actual.Equals(expected), Is.True, $"round={round} query={query}");
                    }
                }
            }
        }

        /// <summary>目が球の内側にいる・何も見えない・近似が無いときも、正確な版と同じ値を返します。</summary>
        [Test]
        public void PrunedVisibleReferenceDistanceHandlesInsideNothingVisibleAndMissingApproximation()
        {
            var scratch = new List<OmniNavigationTarget>();
            var inside = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, 0d, 100d),
                TargetAt(0d, 0d, 500d, 10d),
            };
            var behind = new List<OmniNavigationTarget>
            {
                TargetAt(0d, 0d, -300d, 10d),
                TargetAt(0d, 0d, -80d, 10d),
            };

            foreach (List<OmniNavigationTarget> candidates in new[] { inside, behind })
            {
                Assert.That(
                    OmniNavigationMath.TryResolveVisibleReferenceDistance(
                        candidates, Omni.Logical.Position3.Zero, Vector3.forward,
                        HalfDiagonal(), out Omni.Logical.Scalar expected),
                    Is.True);
                Assert.That(
                    OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                        candidates, ApproximateOf(candidates), Omni.Logical.Position3.Zero,
                        Vector3.forward, HalfDiagonal(), scratch, out Omni.Logical.Scalar actual),
                    Is.True);
                Assert.That(actual.Equals(expected), Is.True);

                // 近似を渡さない、または半径0（無効）の候補も正確な判定へ回ります。
                Assert.That(
                    OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                        candidates, new List<double>(), Omni.Logical.Position3.Zero,
                        Vector3.forward, HalfDiagonal(), scratch, out Omni.Logical.Scalar withoutApproximation),
                    Is.True);
                Assert.That(withoutApproximation.Equals(expected), Is.True);

                List<double> invalidated = ApproximateOf(candidates);
                for (int i = 3; i < invalidated.Count; i += 4)
                {
                    invalidated[i] = 0d;
                }

                Assert.That(
                    OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                        candidates, invalidated, Omni.Logical.Position3.Zero,
                        Vector3.forward, HalfDiagonal(), scratch, out Omni.Logical.Scalar fromInvalid),
                    Is.True);
                Assert.That(fromInvalid.Equals(expected), Is.True);
            }
        }

        /// <summary>
        /// 大きな外接球の表面に張り付いているときだけ、選択対象の表面距離を基準にしません
        /// （地形を選ぶと速度が0.7m/sまで落ちた不具合の回帰）。小さな対象への接近は従来どおりです。
        /// </summary>
        [Test]
        public void SurfaceDistanceIsNegligibleOnlyWhenTinyComparedWithTheDiameter()
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1041.3d, out Omni.Logical.Scalar terrain), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(3.75d, out Omni.Logical.Scalar nearTerrain), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(50.0d, out Omni.Logical.Scalar farTerrain), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(19.3d, out Omni.Logical.Scalar tent), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(5.0d, out Omni.Logical.Scalar nearTent), Is.True);

            Assert.That(
                OmniNavigationMath.IsSurfaceDistanceNegligibleForDiameter(in nearTerrain, in terrain), Is.True);
            Assert.That(
                OmniNavigationMath.IsSurfaceDistanceNegligibleForDiameter(in farTerrain, in terrain), Is.False);
            Assert.That(
                OmniNavigationMath.IsSurfaceDistanceNegligibleForDiameter(in nearTent, in tent), Is.False);
        }

        /// <summary>
        /// 飛行速度のゲージは、未選択ではUnity標準の速度設定(speedNormalized)、選択ありでは速度段に対応し、
        /// ゲージから設定した値が読み戻せます。
        /// </summary>
        [Test]
        public void SpeedGauge_RoundTripsForBothSelectionStates()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            UnityEngine.Object previousSelection = Selection.activeObject;
            float previousNormalized = view.cameraSettings.speedNormalized;
            int previousStep = state.FlightSpeedStep;
            var placeholder = new GameObject("Speed gauge selection placeholder");
            try
            {
                Selection.activeObject = null;
                OmniFreeFlightDriver.SetSpeedGauge(view, state, 0.25f);
                OmniFreeFlightDriver.GetSpeedGauge(view, state, out float unselected, out string unselectedText);
                Assert.That(unselected, Is.EqualTo(0.25f).Within(1e-4f));
                Assert.That(unselectedText, Does.Contain("m/s"));

                Selection.activeObject = placeholder;
                OmniFreeFlightDriver.SetSpeedGauge(view, state, 1f);
                Assert.That(state.FlightSpeedStep, Is.EqualTo(OmniFreeFlightDriver.SpeedGaugeStepRange));
                OmniFreeFlightDriver.SetSpeedGauge(view, state, 0.5f);
                Assert.That(state.FlightSpeedStep, Is.EqualTo(0));
                OmniFreeFlightDriver.SetSpeedGauge(view, state, 0f);
                OmniFreeFlightDriver.GetSpeedGauge(view, state, out float selected, out _);
                Assert.That(state.FlightSpeedStep, Is.EqualTo(-OmniFreeFlightDriver.SpeedGaugeStepRange));
                Assert.That(selected, Is.EqualTo(0f).Within(1e-4f));
            }
            finally
            {
                Selection.activeObject = previousSelection;
                view.cameraSettings.speedNormalized = previousNormalized;
                state.FlightSpeedStep = previousStep;
                UnityEngine.Object.DestroyImmediate(placeholder);
            }
        }

        /// <summary>ホイール1段の接近量と飛行速度は、計算式と数値つきで表示用の文字列になります。</summary>
        [Test]
        public void DescribeWheelApproachAndFlightSpeed_ShowFormulaWithNumbers()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            UnityEngine.Object previousSelection = Selection.activeObject;
            try
            {
                Selection.activeObject = null;
                string wheel = OmniApproachDriver.DescribeWheelApproach(view);
                Assert.That(wheel, Does.Contain("%"));
                Assert.That(wheel, Does.Contain("m"));
                string flight = OmniFreeFlightDriver.DescribeFlightSpeed(view, state);
                Assert.That(flight, Does.Contain("m/s"));
            }
            finally
            {
                Selection.activeObject = previousSelection;
            }
        }

        /// <summary>
        /// 何も選択していないときの自由飛行速度は、Unity標準と同じ「標準の速度設定 × 9」で、
        /// 近くの物体までの距離（基準距離）に影響されません。選択ありは従来どおり距離基準です。
        /// </summary>
        [Test]
        public void ResolveFlightSpeed_UsesUnityStandardSpeedWhenNothingIsSelected()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            UnityEngine.Object previousSelection = Selection.activeObject;
            float previousDistance = state.FlightReferenceDistance;
            double previousUpdate = state.FlightReferenceLastUpdate;
            var placeholder = new GameObject("Flight speed selection placeholder");
            try
            {
                var settings = view.cameraSettings;
                float standard = Mathf.Lerp(
                    settings.speedMin, settings.speedMax, Mathf.Clamp01(settings.speedNormalized)) *
                    OmniNavigationMath.StandardFlightSpeedFactor;
                Assert.That(Omni.Logical.Scalar.TryFromFloat(standard, out Omni.Logical.Scalar expected), Is.True);

                // 基準距離が近くても遠くても、未選択の速度は標準の速度設定だけで決まります。
                Selection.activeObject = null;
                state.FlightReferenceDistance = 0.5f;
                state.FlightReferenceLastUpdate = EditorApplication.timeSinceStartup;
                Omni.Logical.Scalar nearSpeed = OmniFreeFlightDriver.ResolveFlightSpeed(view, state, 3600d);
                state.FlightReferenceDistance = 100000f;
                state.FlightReferenceLastUpdate = EditorApplication.timeSinceStartup;
                Omni.Logical.Scalar farSpeed = OmniFreeFlightDriver.ResolveFlightSpeed(view, state, 3600d);
                Assert.That(nearSpeed.Equals(expected), Is.True);
                Assert.That(farSpeed.Equals(expected), Is.True);

                // 選択ありは、基準距離÷秒数の速度です（段0のとき）。近づくほど遅くなり、離れるほど速くなります。
                // 標準の速度設定には依存しません（下限はありません）。
                int previousStep = state.FlightSpeedStep;
                state.FlightSpeedStep = 0;
                try
                {
                    Selection.activeObject = placeholder;
                    state.FlightReferenceDistance = 0.5f;
                    state.FlightReferenceLastUpdate = EditorApplication.timeSinceStartup;
                    Omni.Logical.Scalar nearSelected = OmniFreeFlightDriver.ResolveFlightSpeed(view, state, 3600d);
                    Assert.That(nearSelected > Omni.Logical.Scalar.Zero, Is.True);

                    // 近くても止まらず、ホイールの段を上げるほど近い所でも速くなる（対象に届く）。
                    state.FlightSpeedStep = 3;
                    state.FlightReferenceLastUpdate = EditorApplication.timeSinceStartup;
                    Omni.Logical.Scalar nearBoosted = OmniFreeFlightDriver.ResolveFlightSpeed(view, state, 3600d);
                    Assert.That(
                        Omni.Logical.Scalar.TryFromFloat(8f, out Omni.Logical.Scalar eight) &&
                        Omni.Logical.Scalar.TryMultiply(nearSelected, eight, out Omni.Logical.Scalar expectedBoost) &&
                        nearBoosted.Equals(expectedBoost),
                        Is.True, "近い所でも、段を上げた分（2^3倍）だけ速くなります。");
                    state.FlightSpeedStep = 0;

                    state.FlightReferenceDistance = 100000f;
                    state.FlightReferenceLastUpdate = EditorApplication.timeSinceStartup;
                    Omni.Logical.Scalar farSelected = OmniFreeFlightDriver.ResolveFlightSpeed(view, state, 3600d);
                    Assert.That(farSelected > nearSelected, Is.True, "遠いほど速く、近いほど遅くなります。");
                }
                finally
                {
                    state.FlightSpeedStep = previousStep;
                }
            }
            finally
            {
                Selection.activeObject = previousSelection;
                state.FlightReferenceDistance = previousDistance;
                state.FlightReferenceLastUpdate = previousUpdate;
                UnityEngine.Object.DestroyImmediate(placeholder);
            }
        }
    }
}
