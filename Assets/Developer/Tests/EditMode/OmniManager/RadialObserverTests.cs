using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Localization;
using Omni.Observer;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial観察カメラの枠取り数学、レイアウト、Registry、Prefab構成を検証します。
    /// 描画（GPU画像）の検証は検証Sceneの受入で行い、ここでは契約だけを見ます。
    /// </summary>
    [TestFixture]
    public sealed class RadialObserverTests
    {
        private static readonly RadialSettings Settings = new(0f);

        private static Omni.Logical.Position3 PositionAlongX(string meters)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(meters, out Omni.Logical.Scalar x), Is.True, meters);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(
                x, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
        }

        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            // 警告の文面はOmniL10n.Trを通りロケール依存になったため、実行環境のEditor言語に
            // 関わらず結果が安定するよう、テスト中は明示的に英語へ固定します。
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalWarpSourceRegistry.Clear();
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        // ── Framing ───────────────────────────────────────────

        [TestCase(0.01f)]
        [TestCase(1f)]
        [TestCase(10f)]
        public void FixedDistanceFrame_ScalesWithTheRadialScale(float radialScale)
        {
            ObserverFrame frame = RadialObserverFraming.CreateFixedDistanceFrame(radialScale, 40f);

            Assert.That(frame.Focus, Is.EqualTo(float3.zero));
            Assert.That(frame.FixedDistance, Is.EqualTo(40f * radialScale).Within(1e-5f * radialScale));
            Assert.That(frame.BoundingRadius, Is.EqualTo(frame.FixedDistance * 0.4f).Within(1e-5f * radialScale));
        }

        [Test]
        public void FixedDistanceFrame_RejectsInvalidInputs()
        {
            ObserverFrame nan = RadialObserverFraming.CreateFixedDistanceFrame(float.NaN, float.NaN);
            ObserverFrame negative = RadialObserverFraming.CreateFixedDistanceFrame(-1f, -5f);

            Assert.That(nan.FixedDistance, Is.GreaterThan(0f));
            Assert.That(float.IsFinite(nan.FixedDistance), Is.True);
            Assert.That(negative.FixedDistance, Is.GreaterThan(0f));
        }

        // ── Layout ────────────────────────────────────────────

        private static void Compute(
            ObserverLayoutPreset preset, ObserverCorner corner, float wipe, float grid,
            out Rect[] rects, out bool[] visible)
        {
            rects = new Rect[RadialObserverLayout.SlotCount];
            visible = new bool[RadialObserverLayout.SlotCount];
            RadialObserverLayout.Compute(preset, corner, wipe, grid, rects, visible);
        }

        [Test]
        public void Layout_AllPresetsAndCorners_StayInsideTheScreenWithoutOverlap(
            [Values] ObserverLayoutPreset preset,
            [Values] ObserverCorner corner,
            [Values(0.05f, 0.3f, 0.6f, 1f, 5f, float.NaN)] float area)
        {
            Compute(preset, corner, area, area, out Rect[] rects, out bool[] visible);

            for (int i = 0; i < rects.Length; i++)
            {
                if (!visible[i])
                {
                    continue;
                }

                Assert.That(rects[i].xMin, Is.GreaterThanOrEqualTo(-1e-5f), $"slot {i}");
                Assert.That(rects[i].yMin, Is.GreaterThanOrEqualTo(-1e-5f), $"slot {i}");
                Assert.That(rects[i].xMax, Is.LessThanOrEqualTo(1f + 1e-5f), $"slot {i}");
                Assert.That(rects[i].yMax, Is.LessThanOrEqualTo(1f + 1e-5f), $"slot {i}");
                Assert.That(rects[i].width, Is.GreaterThan(0f));
                Assert.That(rects[i].height, Is.GreaterThan(0f));
                for (int j = i + 1; j < rects.Length; j++)
                {
                    if (!visible[j])
                    {
                        continue;
                    }

                    Assert.That(Overlaps(rects[i], rects[j]), Is.False, $"slots {i} and {j} overlap");
                }
            }
        }

        private static bool Overlaps(Rect a, Rect b)
        {
            const float epsilon = 1e-5f;
            return a.xMin < b.xMax - epsilon && b.xMin < a.xMax - epsilon &&
                   a.yMin < b.yMax - epsilon && b.yMin < a.yMax - epsilon;
        }

        [Test]
        public void Layout_VisibleSlotCountPerPreset()
        {
            Compute(ObserverLayoutPreset.OrbitWipe, ObserverCorner.BottomRight, 0.3f, 0.6f, out _, out bool[] wipe);
            Compute(ObserverLayoutPreset.FixedGrid, ObserverCorner.BottomRight, 0.3f, 0.6f, out _, out bool[] grid);
            Compute(ObserverLayoutPreset.Combined, ObserverCorner.BottomRight, 0.3f, 0.6f, out _, out bool[] combined);

            Assert.That(wipe, Is.EqualTo(new[] { true, false, false, false, false }));
            Assert.That(grid, Is.EqualTo(new[] { false, true, true, true, true }));
            Assert.That(combined, Is.EqualTo(new[] { true, true, true, true, true }));
        }

        private static void AssertRect(Rect expected, Rect actual, string message)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(1e-5f), message + " x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(1e-5f), message + " y");
            Assert.That(actual.width, Is.EqualTo(expected.width).Within(1e-5f), message + " width");
            Assert.That(actual.height, Is.EqualTo(expected.height).Within(1e-5f), message + " height");
        }

        [Test]
        public void Layout_OrbitWipe_AnchorsToTheCornerWithTheRequestedArea()
        {
            Compute(ObserverLayoutPreset.OrbitWipe, ObserverCorner.BottomRight, 0.3f, 0.6f, out Rect[] rects, out _);
            AssertRect(new Rect(0.7f, 0f, 0.3f, 0.3f), rects[0], "bottom-right");

            Compute(ObserverLayoutPreset.OrbitWipe, ObserverCorner.TopLeft, 0.3f, 0.6f, out rects, out _);
            AssertRect(new Rect(0f, 0.7f, 0.3f, 0.3f), rects[0], "top-left");
        }

        [Test]
        public void Layout_FixedGrid_IsTwoByTwoWithFrontOnTopLeft()
        {
            Compute(ObserverLayoutPreset.FixedGrid, ObserverCorner.BottomLeft, 0.3f, 0.6f, out Rect[] rects, out _);

            AssertRect(new Rect(0f, 0.3f, 0.3f, 0.3f), rects[1], "Front: top-left cell");
            AssertRect(new Rect(0.3f, 0.3f, 0.3f, 0.3f), rects[2], "Right: top-right cell");
            AssertRect(new Rect(0f, 0f, 0.3f, 0.3f), rects[3], "Top: bottom-left cell");
            AssertRect(new Rect(0.3f, 0f, 0.3f, 0.3f), rects[4], "Iso: bottom-right cell");
        }

        [Test]
        public void Layout_RejectsTooShortBuffers()
        {
            Assert.Throws<ArgumentException>(() => RadialObserverLayout.Compute(
                ObserverLayoutPreset.OrbitWipe, ObserverCorner.BottomRight, 0.3f, 0.6f,
                new Rect[2], new bool[RadialObserverLayout.SlotCount]));
        }

        // ── Registry ──────────────────────────────────────────

        private static (GameObject, Camera, RadialCamera) CreateSource()
        {
            var go = new GameObject("RadialObserverTests_Source");
            Camera camera = go.AddComponent<Camera>();
            RadialCamera driver = go.AddComponent<RadialCamera>();
            return (go, camera, driver);
        }

        [Test]
        public void Registry_RegisterResolveUnregister_RoundTripsSourceAndContext()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            var observerObject = new GameObject("RadialObserverTests_Observer");
            Camera observer = observerObject.AddComponent<Camera>();
            try
            {
                RadialWarpSource source = RadialWarpSource.Observer(driver);
                int calls = 0;
                RadialGlobalWarpSourceRegistry.Register(observer, in source, camera =>
                {
                    calls++;
                    return new Omni.Logical.SceneViewRenderContext(
                        Omni.Logical.Position3.Zero, Vector3.one, isComparisonMode: true);
                });

                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(
                    observer, out RadialWarpSource resolved, out Omni.Logical.SceneViewRenderContext context), Is.True);
                Assert.That(resolved.Driver, Is.SameAs(driver));
                Assert.That(context.IsActive, Is.True);
                Assert.That(context.IsComparisonMode, Is.True);
                Assert.That(calls, Is.EqualTo(1));

                Assert.That(RadialGlobalWarpSourceRegistry.Unregister(observer), Is.True);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(observer, out _), Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.Unregister(observer), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(observerObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        [Test]
        public void Registry_DisabledDriverResolvesAsUnregistered()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            var observerObject = new GameObject("RadialObserverTests_Observer");
            Camera observer = observerObject.AddComponent<Camera>();
            try
            {
                RadialWarpSource source = RadialWarpSource.Observer(driver);
                RadialGlobalWarpSourceRegistry.Register(observer, in source, null);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(observer, out _), Is.True);

                driver.enabled = false;

                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(
                    observer, out RadialWarpSource resolved, out Omni.Logical.SceneViewRenderContext context), Is.False);
                Assert.That(resolved.Driver, Is.Null);
                Assert.That(context.IsActive, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(observerObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        [Test]
        public void Registry_CamerasAreIndependent_AndNullProviderYieldsNoContext()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            var a = new GameObject("RadialObserverTests_A").AddComponent<Camera>();
            var b = new GameObject("RadialObserverTests_B").AddComponent<Camera>();
            try
            {
                RadialWarpSource source = RadialWarpSource.Observer(driver);
                RadialGlobalWarpSourceRegistry.Register(a, in source, null);

                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(a, out _, out Omni.Logical.SceneViewRenderContext context), Is.True);
                Assert.That(context.IsActive, Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(b, out _), Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.Count, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(a.gameObject);
                UnityEngine.Object.DestroyImmediate(b.gameObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        [Test]
        public void Registry_RegisteringAnEmptySourceRemovesTheEntry()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            Camera observer = new GameObject("RadialObserverTests_Observer").AddComponent<Camera>();
            try
            {
                RadialWarpSource source = RadialWarpSource.Observer(driver);
                RadialGlobalWarpSourceRegistry.Register(observer, in source, null);
                RadialWarpSource none = RadialWarpSource.None;
                RadialGlobalWarpSourceRegistry.Register(observer, in none, null);

                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(observer, out _), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(observer.gameObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        // ── Rig（ソースの有効・無効）──────────────────────────

        [Test]
        public void Rig_DisabledSource_WarnsOnceHidesTheSlotAndRecoversWhenEnabled()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            var rigObject = new GameObject("RadialObserverTests_Rig");
            var focus = new GameObject("Focus");
            focus.transform.SetParent(rigObject.transform, false);
            var slotObject = new GameObject("Slot");
            slotObject.transform.SetParent(rigObject.transform, false);
            Camera slotCamera = slotObject.AddComponent<Camera>();
            slotCamera.enabled = false;
            var slot = slotObject.AddComponent<RadialObserverSlot>();
            slot.Configure(slotCamera, 0, ObserverSlotKind.Orbit, 0f, 25f, 50f);
            var rig = rigObject.AddComponent<RadialObserverRig>();
            rig.Configure(focus.transform, new[] { slot }, driver);
            try
            {
                driver.enabled = false;
                UnityEngine.TestTools.LogAssert.Expect(
                    LogType.Warning, new System.Text.RegularExpressions.Regex("is disabled"));
                rig.Refresh();
                rig.Refresh();

                Assert.That(rig.ActiveSource, Is.Null);
                Assert.That(rig.DisabledSource, Is.SameAs(driver));
                Assert.That(slotCamera.enabled, Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(slotCamera, out _), Is.False);

                driver.enabled = true;
                rig.Refresh();

                Assert.That(rig.ActiveSource, Is.SameAs(driver));
                Assert.That(rig.DisabledSource, Is.Null);
                Assert.That(slotCamera.enabled, Is.True);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(slotCamera, out _), Is.True);
                UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialGlobalWarpSourceRegistry.Unregister(slotCamera);
                UnityEngine.Object.DestroyImmediate(rigObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        /// <summary>
        /// Editモードでは、RunInEditModeがオフのRigは何も変えず（登録しない・枠のCameraを触らない）、オンにすると登録して枠を出し、
        /// オフへ戻すと登録を外して枠を消します（テストはEditモードで動く）。
        /// </summary>
        [Test]
        public void Rig_InEditMode_RunsOnlyWhenRunInEditModeIsOn()
        {
            (GameObject sourceObject, _, RadialCamera driver) = CreateSource();
            var rigObject = new GameObject("RadialObserverTests_EditRig");
            var focus = new GameObject("Focus");
            focus.transform.SetParent(rigObject.transform, false);
            var slotObject = new GameObject("Slot");
            slotObject.transform.SetParent(rigObject.transform, false);
            Camera slotCamera = slotObject.AddComponent<Camera>();
            slotCamera.enabled = false;
            var slot = slotObject.AddComponent<RadialObserverSlot>();
            slot.Configure(slotCamera, 0, ObserverSlotKind.Orbit, 0f, 25f, 50f);
            var rig = rigObject.AddComponent<RadialObserverRig>();
            rig.Configure(focus.transform, new[] { slot }, driver);
            try
            {
                Assert.That(Application.isPlaying, Is.False);
                Assert.That(rig.RunInEditMode, Is.False, "既定はPlayモードだけ");
                rig.Tick();
                Assert.That(rig.ActiveSource, Is.Null);
                Assert.That(slotCamera.enabled, Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(slotCamera, out _), Is.False);

                rig.RunInEditMode = true;
                rig.Tick();
                Assert.That(rig.ActiveSource, Is.SameAs(driver));
                Assert.That(slotCamera.enabled, Is.True);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(slotCamera, out _), Is.True);

                rig.RunInEditMode = false;
                rig.Tick();
                Assert.That(rig.ActiveSource, Is.Null);
                Assert.That(slotCamera.enabled, Is.False);
                Assert.That(RadialGlobalWarpSourceRegistry.TryResolve(slotCamera, out _), Is.False);
            }
            finally
            {
                RadialGlobalWarpSourceRegistry.Unregister(slotCamera);
                UnityEngine.Object.DestroyImmediate(rigObject);
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        // ── Prefab ────────────────────────────────────────────

        [Test]
        public void Prefab_HasFiveSelfContainedSlotsWithoutLogicalTransformOrRadialCamera()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Omni/Core/Runtime/Observer/Prefabs/RadialObserverRig.prefab");
            Assert.That(prefab, Is.Not.Null, "run 'Window/Omni Development/Observer/Rebuild Radial Observer Prefab'");

            var rig = prefab.GetComponent<RadialObserverRig>();
            Assert.That(rig, Is.Not.Null);
            Assert.That(rig.Focus, Is.Not.Null);
            Assert.That(prefab.GetComponentsInChildren<Omni.Logical.Transform>(true), Is.Empty,
                "LogicalTransform cannot coexist with Cinemachine");
            Assert.That(prefab.GetComponentsInChildren<RadialCamera>(true), Is.Empty,
                "observer cameras borrow the warp source through the registry");
            Assert.That(prefab.GetComponentsInChildren<AudioListener>(true), Is.Empty);

            RadialObserverSlot[] slots = prefab.GetComponentsInChildren<RadialObserverSlot>(true);
            Assert.That(slots.Length, Is.EqualTo(RadialObserverLayout.SlotCount));
            var seen = new bool[RadialObserverLayout.SlotCount];
            foreach (RadialObserverSlot slot in slots)
            {
                Assert.That(seen[slot.Index], Is.False, "duplicate slot index " + slot.Index);
                seen[slot.Index] = true;

                Camera camera = slot.Camera;
                Assert.That(camera, Is.Not.Null);
                Assert.That(camera.orthographic, Is.False, "orthographic cameras are always identity under Radial");
                Assert.That(camera.CompareTag("MainCamera"), Is.False);
                Assert.That(camera.enabled, Is.False, "the rig enables slots according to the layout");

                var brain = camera.GetComponent<CinemachineBrain>();
                var vcam = slot.GetComponentInChildren<CinemachineCamera>(true);
                Assert.That(brain, Is.Not.Null);
                Assert.That(vcam, Is.Not.Null);
                OutputChannels channel = RadialObserverChannelGuard.ChannelForSlot(slot.Index);
                Assert.That(brain.ChannelMask, Is.EqualTo(channel));
                Assert.That(vcam.OutputChannel, Is.EqualTo(channel));
                Assert.That(vcam.Target.TrackingTarget, Is.SameAs(rig.Focus));
                Assert.That(vcam.Target.LookAtTarget, Is.SameAs(rig.Focus));
                Assert.That(vcam.GetComponent<RadialObserverOrbit>(), Is.Not.Null);
                Assert.That(vcam.GetComponent<RadialObserverChannelGuard>(), Is.Not.Null);
            }

            Assert.That(seen, Is.All.True);
            Assert.That(Array.FindAll(slots, s => s.Kind == ObserverSlotKind.Orbit).Length, Is.EqualTo(1));
            Assert.That(Array.FindAll(slots, s => s.Kind == ObserverSlotKind.Fixed).Length, Is.EqualTo(4));
        }

        [Test]
        public void ChannelGuard_AssignsDistinctChannelsThatAvoidTheDefaultChannel()
        {
            OutputChannels all = 0;
            for (int i = 0; i < RadialObserverLayout.SlotCount; i++)
            {
                OutputChannels channel = RadialObserverChannelGuard.ChannelForSlot(i);
                Assert.That(all & channel, Is.EqualTo((OutputChannels)0), "slot " + i);
                Assert.That(channel & OutputChannels.Default, Is.EqualTo((OutputChannels)0));
                all |= channel;
            }
        }
    }
}
