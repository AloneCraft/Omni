using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEditor;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自己中心 Radial 表示で、CPU 側の論理メッシュレイキャストが
    /// 実際に描画されたワープ後位置を選択できることの回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalLinearReferenceMeshRendererSelfCenteredPickingTests
    {
        private const string ExtremeLogicalX = "1e20";

        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<Mesh> m_CreatedMeshes = new();
        private readonly List<RenderTexture> m_CreatedRenderTextures = new();
        private Object[] m_PreviousSelection = System.Array.Empty<Object>();

        /// <summary>テスト開始前の Unity 選択を退避します。</summary>
        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = (Object[])Selection.objects.Clone();
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = m_PreviousSelection;
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            for (int i = m_CreatedMeshes.Count - 1; i >= 0; i--)
            {
                if (m_CreatedMeshes[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedMeshes[i]);
                }
            }

            m_CreatedMeshes.Clear();

            for (int i = m_CreatedRenderTextures.Count - 1; i >= 0; i--)
            {
                if (m_CreatedRenderTextures[i] != null)
                {
                    m_CreatedRenderTextures[i].Release();
                    Object.DestroyImmediate(m_CreatedRenderTextures[i]);
                }
            }

            m_CreatedRenderTextures.Clear();
        }

        /// <summary>
        /// 対数域の軸ドラッグは、同じ描画距離を逆向きにドラッグすると元の論理位置へ戻る
        /// 必要があります。開始点の局所微分だけで逆変換すると、移動後に倍率が変わるため
        /// 逆操作が非対称になる回帰を固定します。
        /// </summary>
        [Test]
        public void TryResolveLogicalDelta_NonlinearForwardReverse_RestoresLogicalPosition()
        {
            var curve = new RadialSettings(RadialMode.SmoothLinearLog, 1.0f, 10.0f);
            var start = new LogicalVector3(
                Parse("1e12"),
                Parse("2e11"),
                Parse("-3e11"));

            Assert.That(
                LogicalLinearReferenceMeshRenderer.TryResolveLogicalDelta(
                    in curve, in start, new Vector3(16.0f, 0.0f, 0.0f),
                    out LogicalVector3 forwardDelta),
                Is.True);
            Assert.That(
                LogicalVector3.TryAdd(start, forwardDelta, out LogicalVector3 moved),
                Is.True);
            Assert.That(
                LogicalLinearReferenceMeshRenderer.TryResolveLogicalDelta(
                    in curve, in moved, new Vector3(-16.0f, 0.0f, 0.0f),
                    out LogicalVector3 reverseDelta),
                Is.True);
            Assert.That(
                LogicalVector3.TryAdd(moved, reverseDelta, out LogicalVector3 restored),
                Is.True);
            Assert.That(
                LogicalVector3.TrySubtract(restored, start, out LogicalVector3 residual),
                Is.True);
            Assert.That(
                LogicalVector3.TryLength(residual, out LogicalScalar residualLength),
                Is.True);
            Assert.That(
                LogicalVector3.TryLength(forwardDelta, out LogicalScalar forwardLength),
                Is.True);
            Assert.That(
                LogicalScalar.TryDivide(
                    residualLength, forwardLength, out LogicalScalar restorationRatio),
                Is.True);
            Assert.That(restorationRatio.TryToFloat(out float ratio), Is.True);
            Assert.That(ratio, Is.LessThanOrEqualTo(1.0e-4f));
            Assert.That(forwardDelta.Y, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(forwardDelta.Z, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(reverseDelta.Y, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(reverseDelta.Z, Is.EqualTo(LogicalScalar.Zero));
        }

        [Test]
        public void ResolveSelfCenteredRadialClickHit_ReferenceCameraCompression_PrefersGpuHit()
        {
            GameObject compressedRadial = new GameObject();
            GameObject unwarpedUnityHit = new GameObject();
            m_CreatedObjects.Add(compressedRadial);
            m_CreatedObjects.Add(unwarpedUnityHit);
            GameObject resolved = LogicalLinearReferenceMeshRenderer.ResolveSelfCenteredRadialClickHit(
                OmniSelfCenteredRadialGpuPicker.PickStatus.Hit,
                compressedRadial,
                unwarpedUnityHit,
                true);

            Assert.That(resolved, Is.SameAs(compressedRadial));
        }
        /// <summary>
        /// 巨大な LogicalTransform 親の巨大論理スケール球でも、ワープ後カメラ相対レイが
        /// 候補列の順番ではなく最前面の子 GameObject を返すことを固定します。
        /// </summary>
        [Test]
        public void TryRaycastSelfCenteredRadialTargetsForTesting_ExtremeLogicalParentAndHugeSpheres_ReturnsNearestChild()
        {
            LogicalPosition3 cameraPosition = CreateExtremeCameraPosition();
            Transform parent = CreateExtremeLogicalParent();
            Renderer nearMoon = CreateHugeLogicalSphereRenderer(
                parent, "Near Huge Logical Moon", "1e12", "1e10");
            Renderer farMoon = CreateHugeLogicalSphereRenderer(
                parent, "Far Huge Logical Moon", "2e12", "1e10");
            var curve = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0f, 10.0f);

            bool found =
                LogicalLinearReferenceMeshRenderer.TryRaycastSelfCenteredRadialTargetsForTesting(
                    new Ray(Vector3.zero, Vector3.forward),
                    in cameraPosition,
                    in curve,
                    new Renderer[] { farMoon, nearMoon },
                    out GameObject hit,
                    out float hitDistance);

            Assert.That(found, Is.True);
            Assert.That(hit, Is.SameAs(nearMoon.gameObject),
                "巨大な論理親ではなく、ワープ後の最前面にある子 MeshRenderer を選択する必要があります。");
            Assert.That(float.IsFinite(hitDistance), Is.True);
            Assert.That(hitDistance, Is.GreaterThan(0.0f));
        }

        /// <summary>
        /// ワープ後カメラ相対レイが対象のない方向を向くとき、例外を出さずに非ヒット契約を返すことを固定します。
        /// </summary>
        [Test]
        public void TryRaycastSelfCenteredRadialTargetsForTesting_RayMissesAllTargets_ReturnsNoHit()
        {
            LogicalPosition3 cameraPosition = CreateExtremeCameraPosition();
            Transform parent = CreateExtremeLogicalParent();
            Renderer moon = CreateTriangleRenderer(parent, "Moon", 1_000.0f);
            var curve = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0f, 10.0f);

            bool found =
                LogicalLinearReferenceMeshRenderer.TryRaycastSelfCenteredRadialTargetsForTesting(
                    new Ray(Vector3.zero, Vector3.right),
                    in cameraPosition,
                    in curve,
                    new Renderer[] { moon },
                    out GameObject hit,
                    out float hitDistance);

            Assert.That(found, Is.False);
            Assert.That(hit, Is.Null);
            Assert.That(hitDistance, Is.EqualTo(float.PositiveInfinity));
        }

        /// <summary>
        /// null Renderer と Mesh を持たない Renderer だけが候補にあっても、安全に非ヒットを返すことを固定します。
        /// </summary>
        [Test]
        public void TryRaycastSelfCenteredRadialTargetsForTesting_InvalidCandidates_ReturnsNoHit()
        {
            LogicalPosition3 cameraPosition = CreateExtremeCameraPosition();
            var curve = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0f, 10.0f);
            var missingMesh = new GameObject("Renderer Without Mesh");
            m_CreatedObjects.Add(missingMesh);
            Renderer renderer = missingMesh.AddComponent<MeshRenderer>();

            bool found =
                LogicalLinearReferenceMeshRenderer.TryRaycastSelfCenteredRadialTargetsForTesting(
                    new Ray(Vector3.zero, Vector3.forward),
                    in cameraPosition,
                    in curve,
                    new Renderer[] { null, renderer },
                    out GameObject hit,
                    out float hitDistance);

            Assert.That(found, Is.False);
            Assert.That(hit, Is.Null);
            Assert.That(hitDistance, Is.EqualTo(float.PositiveInfinity));
        }

        /// <summary>
        /// 矩形選択で Shift を押した場合、既存選択を残してヒットを追加することを固定します。
        /// </summary>
        [Test]
        public void ApplySelectionSet_Shift_AddsHitsToExistingSelection()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject added = CreateSelectionObject("Shift Added Selection");
            Selection.objects = new Object[] { existing };

            InvokeApplySelectionSet(
                new List<GameObject> { added },
                new Event { type = EventType.MouseUp, shift = true });

            Assert.That(
                Selection.objects,
                Is.EquivalentTo(new Object[] { existing, added }));
        }

        /// <summary>
        /// 矩形選択で Ctrl を押した場合、既存ヒットを外し未選択ヒットを追加することを固定します。
        /// </summary>
        [Test]
        public void ApplySelectionSet_Control_TogglesEachHit()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject removed = CreateSelectionObject("Ctrl Removed Selection");
            GameObject added = CreateSelectionObject("Ctrl Added Selection");
            Selection.objects = new Object[] { existing, removed };

            InvokeApplySelectionSet(
                new List<GameObject> { removed, added },
                new Event { type = EventType.MouseUp, control = true });

            Assert.That(
                Selection.objects,
                Is.EquivalentTo(new Object[] { existing, added }));
        }

        /// <summary>
        /// 矩形選択で Cmd を押した場合も、Ctrl と同じトグル規約を適用することを固定します。
        /// </summary>
        [Test]
        public void ApplySelectionSet_Command_TogglesEachHit()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject removed = CreateSelectionObject("Cmd Removed Selection");
            GameObject added = CreateSelectionObject("Cmd Added Selection");
            Selection.objects = new Object[] { existing, removed };

            InvokeApplySelectionSet(
                new List<GameObject> { removed, added },
                new Event { type = EventType.MouseUp, command = true });

            Assert.That(
                Selection.objects,
                Is.EquivalentTo(new Object[] { existing, added }));
        }

        /// <summary>
        /// 修飾キーなしの空矩形では既存選択を解除することを固定します。
        /// </summary>
        [Test]
        public void ApplySelectionSet_EmptyHitsWithoutModifiers_ClearsSelection()
        {
            GameObject first = CreateSelectionObject("First Selection");
            GameObject second = CreateSelectionObject("Second Selection");
            Selection.objects = new Object[] { first, second };

            InvokeApplySelectionSet(
                new List<GameObject>(),
                new Event { type = EventType.MouseUp });

            Assert.That(Selection.objects, Is.Empty);
        }

        /// <summary>
        /// 自己中心 Radial の Shift クリックが、既存選択を保ってヒットを追加することを固定します。
        /// </summary>
        [Test]
        public void ApplySelfCenteredClickResult_Shift_AddsHitToExistingSelection()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject added = CreateSelectionObject("Shift Click Selection");
            Selection.objects = new Object[] { existing };

            InvokeApplySelfCenteredClickResult(
                added,
                new Event { type = EventType.MouseUp, shift = true });

            Assert.That(
                Selection.objects,
                Is.EquivalentTo(new Object[] { existing, added }));
            Assert.That(Selection.activeGameObject, Is.SameAs(added));
        }

        /// <summary>
        /// 自己中心 Radial の Ctrl クリックが、選択済みヒットだけを選択集合から外すことを固定します。
        /// </summary>
        [Test]
        public void ApplySelfCenteredClickResult_Control_TogglesSelectedHit()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject toggled = CreateSelectionObject("Ctrl Click Selection");
            Selection.objects = new Object[] { existing, toggled };

            InvokeApplySelfCenteredClickResult(
                toggled,
                new Event { type = EventType.MouseUp, control = true });

            Assert.That(Selection.objects, Is.EquivalentTo(new Object[] { existing }));
        }

        /// <summary>
        /// 自己中心 Radial の Cmd クリックも、Ctrl と同じトグル規約を適用することを固定します。
        /// </summary>
        [Test]
        public void ApplySelfCenteredClickResult_Command_TogglesUnselectedHit()
        {
            GameObject existing = CreateSelectionObject("Existing Selection");
            GameObject added = CreateSelectionObject("Cmd Click Selection");
            Selection.objects = new Object[] { existing };

            InvokeApplySelfCenteredClickResult(
                added,
                new Event { type = EventType.MouseUp, command = true });

            Assert.That(
                Selection.objects,
                Is.EquivalentTo(new Object[] { existing, added }));
            Assert.That(Selection.activeGameObject, Is.SameAs(added));
        }

        /// <summary>
        /// 自己中心 Radial の空クリックが、修飾キーなしでは既存選択を解除することを固定します。
        /// </summary>
        [Test]
        public void ApplySelfCenteredClickResult_NullHitWithoutModifiers_ClearsSelection()
        {
            GameObject first = CreateSelectionObject("First Selection");
            GameObject second = CreateSelectionObject("Second Selection");
            Selection.objects = new Object[] { first, second };

            InvokeApplySelfCenteredClickResult(
                null,
                new Event { type = EventType.MouseUp });

            Assert.That(Selection.objects, Is.Empty);
        }

        [Test]
        public void ResolveSelfCenteredRadialClick_MissAndUnavailableRemainDistinct()
        {
            LogicalLinearReferenceMeshRenderer.SelfCenteredClickResolution miss =
                LogicalLinearReferenceMeshRenderer.ResolveSelfCenteredRadialClick(
                    OmniSelfCenteredRadialGpuPicker.PickStatus.Miss, null, null, false);
            LogicalLinearReferenceMeshRenderer.SelfCenteredClickResolution unavailable =
                LogicalLinearReferenceMeshRenderer.ResolveSelfCenteredRadialClick(
                    OmniSelfCenteredRadialGpuPicker.PickStatus.NotReady, null, null, false);

            Assert.That(
                miss.Outcome,
                Is.EqualTo(LogicalLinearReferenceMeshRenderer.SelfCenteredClickOutcome.Miss));
            Assert.That(
                unavailable.Outcome,
                Is.EqualTo(LogicalLinearReferenceMeshRenderer.SelfCenteredClickOutcome.Unavailable));
        }

        [Test]
        public void IsJointPickingEmpty_RequiresGpuAndUnityPickingToBothMiss()
        {
            GameObject unityHit = CreateSelectionObject("Unity Picking Hit");

            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsJointPickingEmptyForTesting(
                    OmniSelfCenteredRadialGpuPicker.PickStatus.Miss, null),
                Is.True);
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsJointPickingEmptyForTesting(
                    OmniSelfCenteredRadialGpuPicker.PickStatus.Miss, unityHit),
                Is.False,
                "GPUだけがMissでも、Unity PickingがHitした座標を空クリック証拠にしてはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsJointPickingEmptyForTesting(
                    OmniSelfCenteredRadialGpuPicker.PickStatus.NotReady, null),
                Is.False,
                "Picker利用不能を実Missへ縮退させてはいけません。");
        }

        [Test]
        public void UnclaimedMouseDownFallback_CapturesUsedLeftClickOnlyWhenNoHandleOwnsInput()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ShouldCaptureUnclaimedMouseDownForTesting(
                    EventType.Used, EventType.MouseDown, button: 0, alt: false,
                    hotControl: 0, layoutMatches: true, alreadyOwned: false),
                Is.True);
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ShouldCaptureUnclaimedMouseDownForTesting(
                    EventType.Used, EventType.MouseDown, button: 0, alt: false,
                    hotControl: 42, layoutMatches: true, alreadyOwned: false),
                Is.False,
                "A logical or Unity gizmo that acquired hotControl must keep ownership.");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ShouldCaptureUnclaimedMouseDownForTesting(
                    EventType.Used, EventType.MouseDown, button: 0, alt: false,
                    hotControl: 0, layoutMatches: false, alreadyOwned: false),
                Is.False,
                "A Control ID from another Scene View or Layout must never be reused.");
        }

        [Test]
        public void LayoutPromotion_OverridesStableRendererControlButPreservesLogicalGizmo()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldPromoteSelfCenteredPickingControlForTesting(
                        EventType.Layout,
                        layoutMatches: true,
                        alreadyOwned: false,
                        hasSelection: false,
                        selectionHasLogicalOwner: false,
                        selfControlId: 42,
                        nearestBeforeLogicalGizmos: 77,
                        nearestAfterLogicalGizmos: 77),
                Is.True,
                "Unity Renderer controlだけが近傍を占有してもRadial MouseDownを失ってはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldPromoteSelfCenteredPickingControlForTesting(
                        EventType.Layout,
                        layoutMatches: true,
                        alreadyOwned: false,
                        hasSelection: true,
                        selectionHasLogicalOwner: true,
                        selfControlId: 42,
                        nearestBeforeLogicalGizmos: 77,
                        nearestAfterLogicalGizmos: 88),
                Is.False,
                "Layout中に新たに最近傍となったLogicalギズモを選択Controlが横取りしてはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldPromoteSelfCenteredPickingControlForTesting(
                        EventType.Layout,
                        layoutMatches: true,
                        alreadyOwned: false,
                        hasSelection: true,
                        selectionHasLogicalOwner: false,
                        selfControlId: 42,
                        nearestBeforeLogicalGizmos: 77,
                        nearestAfterLogicalGizmos: 77),
                Is.False,
                "通常Unity対象の選択・ギズモは既存Controlへ委ねます。");
        }

        [Test]
        public void LayoutPromotionDistance_StrictlyBeatsRendererZeroDistance()
        {
            float distance =
                LogicalLinearReferenceMeshRenderer
                    .SelfCenteredPickingPromotionDistanceForTesting;
            Assert.That(float.IsFinite(distance), Is.True);
            Assert.That(
                distance,
                Is.LessThan(0.0f),
                "Unity Renderer pickingの0距離と同率では登録順によりMouseDownが失われます。");
        }

        [Test]
        public void ComparisonPanelPickingMode_RequiresReferenceCameraAndAtLeastOneVisibleSide()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: false,
                    overlayHidden: false,
                    useGameCameraAsWarpCenter: true,
                    standardDisplayMode: OmniMeshDisplayMode.Shading,
                    radialDisplayMode: OmniMeshDisplayMode.None),
                Is.True,
                "基準カメラ比較表示ではStandard側だけの表示でもクリックを所有します。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: false,
                    overlayHidden: false,
                    useGameCameraAsWarpCenter: true,
                    standardDisplayMode: OmniMeshDisplayMode.None,
                    radialDisplayMode: OmniMeshDisplayMode.Shading),
                Is.True,
                "基準カメラ比較表示ではRadial側だけの表示でもクリックを所有します。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: false,
                    overlayHidden: false,
                    useGameCameraAsWarpCenter: true,
                    standardDisplayMode: OmniMeshDisplayMode.None,
                    radialDisplayMode: OmniMeshDisplayMode.None),
                Is.False,
                "両側が非表示ならUnity標準入力へ戻します。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: false,
                    overlayHidden: true,
                    useGameCameraAsWarpCenter: true,
                    standardDisplayMode: OmniMeshDisplayMode.Shading,
                    radialDisplayMode: OmniMeshDisplayMode.Shading),
                Is.False,
                "Overlay非表示ではUnity標準選択を横取りしません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: true,
                    overlayHidden: false,
                    useGameCameraAsWarpCenter: true,
                    standardDisplayMode: OmniMeshDisplayMode.Shading,
                    radialDisplayMode: OmniMeshDisplayMode.Shading),
                Is.False,
                "Play Modeでは比較表示のEditor入力を所有しません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: false,
                    overlayHidden: false,
                    useGameCameraAsWarpCenter: false,
                    standardDisplayMode: OmniMeshDisplayMode.Shading,
                    radialDisplayMode: OmniMeshDisplayMode.Shading),
                Is.False,
                "自己中心表示を比較表示ルーターとして扱いません。");
        }

        [Test]
        public void PanelPointerCapture_OwnsOnlySceneCanvasWhenSelfControlIsNearest()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldCapturePanelPointerForTesting(
                        button: 0, alt: false, targetIsImguiContainer: true,
                        radialModeActive: true, layoutMatches: true,
                        pointerAlreadyOwned: false, hotControl: 0,
                        selfControlId: 42, nearestControl: 42),
                Is.True,
                "Unity native pickingより前のScene canvas clickをOmniが所有する必要があります。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldCapturePanelPointerForTesting(
                        button: 0, alt: false, targetIsImguiContainer: false,
                        radialModeActive: true, layoutMatches: true,
                        pointerAlreadyOwned: false, hotControl: 0,
                        selfControlId: 42, nearestControl: 42),
                Is.False,
                "OverlayやToolbarのUI入力をScene選択が横取りしてはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldCapturePanelPointerForTesting(
                        button: 0, alt: false, targetIsImguiContainer: true,
                        radialModeActive: true, layoutMatches: true,
                        pointerAlreadyOwned: false, hotControl: 0,
                        selfControlId: 42, nearestControl: 77),
                Is.False,
                "Logical gizmoが最近傍ならPointer経路は入力を横取りしてはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldCapturePanelPointerForTesting(
                        button: 0, alt: true, targetIsImguiContainer: true,
                        radialModeActive: true, layoutMatches: true,
                        pointerAlreadyOwned: false, hotControl: 0,
                        selfControlId: 42, nearestControl: 42),
                Is.False,
                "Alt navigationはUnity/Omni navigation経路へ残す必要があります。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ShouldCapturePanelPointerForTesting(
                        button: 0, alt: false, targetIsImguiContainer: true,
                        radialModeActive: true, layoutMatches: true,
                        pointerAlreadyOwned: false, hotControl: 77,
                        selfControlId: 42, nearestControl: 42),
                Is.False,
                "既に取得済みのGUI controlをPointer経路が横取りしてはいけません。");
        }

        [Test]
        public void ResolvePanelPointerNearest_UsesLastEligibleLayoutAfterUnityClearsCurrent()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ResolvePanelPointerNearestForTesting(
                    cachedLayoutMatches: true,
                    cachedCaptureEligible: true,
                    cachedNearestControl: 42,
                    currentNearestControl: 0),
                Is.EqualTo(42));
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ResolvePanelPointerNearestForTesting(
                    cachedLayoutMatches: true,
                    cachedCaptureEligible: false,
                    cachedNearestControl: 42,
                    currentNearestControl: 0),
                Is.Zero,
                "Logicalギズモ等が勝ったLayoutをパネル経路が上書きしてはいけません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer.ResolvePanelPointerNearestForTesting(
                    cachedLayoutMatches: false,
                    cachedCaptureEligible: true,
                    cachedNearestControl: 42,
                    currentNearestControl: 77),
                Is.EqualTo(77),
                "別Scene ViewのLayout所有者を再利用してはいけません。");
        }

        /// <summary>
        /// パネル入力で確定した一回の物理クリックは、次のRepaintで一度だけ取り出せることを
        /// gesture state単体で固定します。
        /// </summary>
        [Test]
        public void SceneViewSelectionGesture_Click_ProducesOnePendingSelection()
        {
            var gesture = new OmniSceneViewSelectionGestureState();
            gesture.Begin(
                pointerId: 17,
                start: new Vector2(20.0f, 30.0f),
                modifiers: EventModifiers.Shift,
                route: PanelPickingRoute.Comparison);

            gesture.Complete(
                new Vector2(21.0f, 31.0f),
                EventModifiers.Shift);

            Assert.That(
                gesture.TryTakePending(out PendingPanelPointerSelection pending),
                Is.True);
            Assert.That(pending.Route, Is.EqualTo(PanelPickingRoute.Comparison));
            Assert.That(pending.Marquee, Is.False);
            Assert.That(pending.Modifiers, Is.EqualTo(EventModifiers.Shift));
            Assert.That(gesture.TryTakePending(out _), Is.False,
                "同じ物理クリックを二つのRepaintで再適用してはいけません。");
        }

        /// <summary>
        /// 途中の異常な大距離dragだけではmarqueeを確定せず、MouseUpが開始点へ戻った場合は
        /// clickとして確定する現在契約を固定します。
        /// </summary>
        [Test]
        public void SceneViewSelectionGesture_DragReturnsToStart_CompletesAsClick()
        {
            var gesture = new OmniSceneViewSelectionGestureState();
            var start = new Vector2(12.0f, 18.0f);
            gesture.Begin(23, start, EventModifiers.None, PanelPickingRoute.SelfCentered);
            gesture.Update(new Vector2(1200.0f, 1800.0f), EventModifiers.None);

            gesture.Complete(start, EventModifiers.None);

            Assert.That(
                gesture.TryTakePending(out PendingPanelPointerSelection pending),
                Is.True);
            Assert.That(pending.Marquee, Is.False);
            Assert.That(pending.Start, Is.EqualTo(start));
            Assert.That(pending.End, Is.EqualTo(start));
        }

        [Test]
        public void SceneViewSelectionGesture_Cancel_ClearsActiveAndPendingState()
        {
            var gesture = new OmniSceneViewSelectionGestureState();
            gesture.Begin(
                31,
                Vector2.zero,
                EventModifiers.Control,
                PanelPickingRoute.Comparison);
            gesture.Complete(Vector2.one, EventModifiers.Control);

            gesture.Cancel(clearPending: true);

            Assert.That(gesture.OwnsPointer, Is.False);
            Assert.That(gesture.TryTakePending(out _), Is.False);
        }

        [Test]
        public void CapturedClick_PersistsWhenUnityClearsHotControlBeforeMouseUp()
        {
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .CanContinueSelfCenteredPickingForTesting(
                        isOwner: true, hotControl: 0, ownedControlId: 42),
                Is.True,
                "MouseDownで確定したScene View所有権はhotControl=0でもMouseUpまで維持します。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .CanContinueSelfCenteredPickingForTesting(
                        isOwner: true, hotControl: 77, ownedControlId: 42),
                Is.False,
                "別のGUI controlが取得した非0 hotControlは横取りしません。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .CanContinueSelfCenteredPickingForTesting(
                        isOwner: false, hotControl: 0, ownedControlId: 42),
                Is.False,
                "別Scene Viewの保存IDは再利用しません。");
        }

        [Test]
        public void CapturedClick_IntermediateSpuriousDragDoesNotOverrideSamePositionMouseUp()
        {
            Vector2 start = new(576.0f, 317.0f);
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ResolveSelfCenteredMarqueeForTesting(
                        dragThresholdWasExceeded: true,
                        start,
                        start),
                Is.False,
                "途中の誤MouseDragがあっても同一座標MouseUpはクリックです。");
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ResolveSelfCenteredMarqueeForTesting(
                        dragThresholdWasExceeded: true,
                        start,
                        start + new Vector2(12.0f, 0.0f)),
                Is.True);
            Assert.That(
                LogicalLinearReferenceMeshRenderer
                    .ResolveSelfCenteredMarqueeForTesting(
                        dragThresholdWasExceeded: false,
                        start,
                        start + new Vector2(12.0f, 0.0f)),
                Is.False);
        }

        [Test]
        public void ApplySelfCenteredClickResolution_UnavailablePreservesSelection()
        {
            GameObject selected = CreateSelectionObject("Unavailable Preserves Selection");
            Selection.activeGameObject = selected;

            LogicalLinearReferenceMeshRenderer.ApplySelfCenteredClickResolution(
                new LogicalLinearReferenceMeshRenderer.SelfCenteredClickResolution(
                    LogicalLinearReferenceMeshRenderer.SelfCenteredClickOutcome.Unavailable,
                    null),
                new Event { type = EventType.MouseUp });

            Assert.That(Selection.activeGameObject, Is.SameAs(selected));
        }

        [Test]
        public void ApplySelfCenteredClickResolution_ModifiedMissPreservesSelection()
        {
            GameObject selected = CreateSelectionObject("Modified Miss Preserves Selection");
            Selection.activeGameObject = selected;

            LogicalLinearReferenceMeshRenderer.ApplySelfCenteredClickResolution(
                new LogicalLinearReferenceMeshRenderer.SelfCenteredClickResolution(
                    LogicalLinearReferenceMeshRenderer.SelfCenteredClickOutcome.Miss,
                    null),
                new Event { type = EventType.MouseUp, shift = true });

            Assert.That(Selection.activeGameObject, Is.SameAs(selected));
        }

        [TestCase((int)OmniSelfCenteredRadialGpuPicker.PickStatus.Miss)]
        [TestCase((int)OmniSelfCenteredRadialGpuPicker.PickStatus.NotReady)]
        [TestCase((int)OmniSelfCenteredRadialGpuPicker.PickStatus.RenderError)]
        public void ResolveSelfCenteredRadialClickHit_ReferenceCameraCompression_RejectsUnwarpedRadialFallback(
            int statusValue)
        {
            var status = (OmniSelfCenteredRadialGpuPicker.PickStatus)statusValue;
            GameObject unwarpedRadial = new GameObject();
            m_CreatedObjects.Add(unwarpedRadial);
            GameObject resolved = LogicalLinearReferenceMeshRenderer.ResolveSelfCenteredRadialClickHit(
                status,
                null,
                unwarpedRadial,
                true);

            Assert.That(resolved, Is.Null);
        }

        [Test]
        public void ResolveSelfCenteredRadialClickHit_ReferenceCameraCompression_PreservesNonRadialFallback()
        {
            GameObject ordinary = new GameObject();
            m_CreatedObjects.Add(ordinary);
            GameObject resolved = LogicalLinearReferenceMeshRenderer.ResolveSelfCenteredRadialClickHit(
                OmniSelfCenteredRadialGpuPicker.PickStatus.Miss,
                null,
                ordinary,
                false);

            Assert.That(resolved, Is.SameAs(ordinary));
        }

        /// <summary>
        /// Radial の CPU レイキャスト対象でない通常オブジェクトは、Unity 標準 Picking へ
        /// フォールバックできるよう false と判定することを固定します。
        /// </summary>
        [Test]
        public void IsSelfCenteredRadialCpuTarget_NonRadialGameObject_ReturnsFalse()
        {
            GameObject ordinary = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ordinary.name = "Non-Radial Unity Picking Target";
            m_CreatedObjects.Add(ordinary);

            Assert.That(InvokeIsSelfCenteredRadialCpuTarget(ordinary), Is.False);
        }

        [Test]
        public void IsSelfCenteredRadialCpuTarget_BrgOwnedRenderer_ReturnsTrue()
        {
            GameObject owned = GameObject.CreatePrimitive(PrimitiveType.Cube);
            owned.name = "BRG-owned Unity Picking Target";
            m_CreatedObjects.Add(owned);
            Renderer renderer = owned.GetComponent<Renderer>();
            RadialRendererSuppressionLease lease = default;
            try
            {
                lease = RadialRendererSuppressionRegistry.AcquirePersistent(renderer);

                Assert.That(
                    InvokeIsSelfCenteredRadialCpuTarget(owned),
                    Is.True,
                    "BRG所有Rendererの未ワープ位置をUnity fallbackで選択してはいけません。");
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
            }
        }

        /// <summary>
        /// 自己中心 Radial のワープ後頂点を実際に画面へ投影した矩形が、巨大な論理親配下の
        /// メッシュをヒットすることを固定します。
        /// </summary>
        [Test]
        public void IntersectsSelfCenteredRadialMarquee_WarpedProjectedVertex_ReturnsTrue()
        {
            LogicalPosition3 cameraPosition = CreateExtremeCameraPosition();
            Transform parent = CreateExtremeLogicalParent();
            Renderer moon = CreateTriangleRenderer(parent, "Marquee Moon", 1_000.0f);
            moon.transform.localPosition = new Vector3(10_000.0f, 0.0f, 1_000.0f);
            Mesh mesh = moon.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh, Is.Not.Null);
            Assert.That(
                LogicalRenderPose.TryResolve(moon.transform, out LogicalRenderPose pose),
                Is.True);

            Camera camera = CreateProjectionCamera(800, 600);
            var curve = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0f, 10.0f);
            var mapped = new List<float3>();
            var valid = new List<bool>();

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, in cameraPosition, in curve, radial: true, mesh.vertices, mapped, valid),
                Is.True);

            float3 warpedVertex = default;
            bool foundWarpedVertex = false;
            for (int i = 0; i < mapped.Count; i++)
            {
                if (valid[i])
                {
                    warpedVertex = mapped[i];
                    foundWarpedVertex = true;
                    break;
                }
            }

            Assert.That(foundWarpedVertex, Is.True);
            Assert.That(moon.transform.localPosition.x, Is.GreaterThan(camera.orthographicSize * camera.aspect));

            var guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);
            Assert.That(
                OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, warpedVertex, out Vector2 projected, out float _),
                Is.True);
            Rect marqueeRect = new Rect(projected.x - 2.0f, projected.y - 2.0f, 4.0f, 4.0f);

            Assert.That(
                InvokeIntersectsSelfCenteredRadialMarquee(
                    marqueeRect, camera, pose, cameraPosition, curve, mesh.vertices),
                Is.True,
                "実際の自己中心 Radial ワープ後頂点を覆う矩形は対象をヒットする必要があります。");
        }

        /// <summary>
        /// 巨大な論理 X 座標を正本に持つ親を作ります。Unity Transform の絶対 float 座標は
        /// このテストの選択判定に使われず、LogicalRenderPose の親子合成だけが使われます。
        /// </summary>
        private Transform CreateExtremeLogicalParent()
        {
            var parent = new GameObject("Extreme Logical Parent");
            m_CreatedObjects.Add(parent);

            LogicalTransform logical = parent.AddComponent<LogicalTransform>();
            logical.LocalPosition = new LogicalVector3(
                Parse(ExtremeLogicalX),
                LogicalScalar.Zero,
                LogicalScalar.Zero);
            logical.LocalRotation = LogicalQuaternion.Identity;
            logical.LocalScale = LogicalVector3.One;
            return parent.transform;
        }

        /// <summary>
        /// 自己中心の論理カメラ位置を、巨大な親の原点と一致する値として返します。
        /// </summary>
        private static LogicalPosition3 CreateExtremeCameraPosition()
        {
            return new LogicalPosition3(new LogicalVector3(
                Parse(ExtremeLogicalX),
                LogicalScalar.Zero,
                LogicalScalar.Zero));
        }

        /// <summary>
        /// +Z 方向の中央レイが三角形内部を通る、MeshRenderer を持つ通常 Transform 子を作ります。
        /// </summary>
        private Renderer CreateTriangleRenderer(Transform parent, string name, float localZ)
        {
            var gameObject = new GameObject(name);
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.SetParent(parent, false);
            gameObject.transform.localPosition = new Vector3(0.0f, 0.0f, localZ);

            MeshFilter filter = gameObject.AddComponent<MeshFilter>();
            MeshRenderer renderer = gameObject.AddComponent<MeshRenderer>();
            var mesh = new Mesh { name = name + " Picking Mesh" };
            mesh.vertices = new[]
            {
                new Vector3(-10.0f, -10.0f, 0.0f),
                new Vector3(10.0f, -10.0f, 0.0f),
                new Vector3(0.0f, 20.0f, 0.0f),
            };
            mesh.triangles = new[] { 0, 1, 2 };
            filter.sharedMesh = mesh;
            m_CreatedMeshes.Add(mesh);
            return renderer;
        }

        /// <summary>
        /// 巨大な論理位置・論理スケールを持つ球を作ります。Unity Transform のfloat値ではなく、
        /// LogicalTransform の正本からワープ後の各頂点を解決するケースに使います。
        /// </summary>
        private Renderer CreateHugeLogicalSphereRenderer(
            Transform parent,
            string name,
            string localZ,
            string uniformScale)
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            m_CreatedObjects.Add(sphere);
            sphere.transform.SetParent(parent, false);

            LogicalScalar z = Parse(localZ);
            LogicalScalar scale = Parse(uniformScale);
            LogicalTransform logical = sphere.AddComponent<LogicalTransform>();
            logical.LocalPosition = new LogicalVector3(
                LogicalScalar.Zero,
                LogicalScalar.Zero,
                z);
            logical.LocalRotation = LogicalQuaternion.Identity;
            logical.LocalScale = new LogicalVector3(scale, scale, scale);
            return sphere.GetComponent<MeshRenderer>();
        }

        /// <summary>
        /// 自己中心 Radial のGUI投影用に、固定サイズの描画先を持つ正射影カメラを作ります。
        /// </summary>
        private Camera CreateProjectionCamera(int width, int height)
        {
            var gameObject = new GameObject("Self-Centered Radial Marquee Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var renderTexture = new RenderTexture(width, height, 0);
            renderTexture.Create();
            m_CreatedRenderTextures.Add(renderTexture);

            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.targetTexture = renderTexture;
            camera.orthographic = true;
            camera.orthographicSize = 100.0f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10_000.0f;
            camera.aspect = (float)width / height;
            return camera;
        }

        /// <summary>
        /// 選択状態を検証するための一時 GameObject を作ります。
        /// </summary>
        private GameObject CreateSelectionObject(string name)
        {
            var gameObject = new GameObject(name);
            m_CreatedObjects.Add(gameObject);
            return gameObject;
        }

        /// <summary>
        /// 非公開の矩形選択結果適用関数を、実装を露出させずに呼び出します。
        /// </summary>
        private static void InvokeApplySelectionSet(List<GameObject> hits, Event selectionEvent)
        {
            MethodInfo method = typeof(LogicalLinearReferenceMeshRenderer).GetMethod(
                "ApplySelectionSet",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null,
                "矩形選択の適用規約を変える場合は、このテストも更新してください。");
            method.Invoke(null, new object[] { hits, selectionEvent });
        }

        /// <summary>
        /// 非公開の自己中心クリック結果適用関数を、実装を露出させずに呼び出します。
        /// </summary>
        private static void InvokeApplySelfCenteredClickResult(GameObject hit, Event selectionEvent)
        {
            MethodInfo method = typeof(LogicalLinearReferenceMeshRenderer).GetMethod(
                "ApplySelfCenteredClickResult",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null,
                "自己中心クリックの適用規約を変える場合は、このテストも更新してください。");
            method.Invoke(null, new object[] { hit, selectionEvent });
        }

        /// <summary>
        /// 非公開の CPU 対象判定を呼び、GPU Picking フォールバックとの境界を検証します。
        /// </summary>
        private static bool InvokeIsSelfCenteredRadialCpuTarget(GameObject candidate)
        {
            MethodInfo method = typeof(LogicalLinearReferenceMeshRenderer).GetMethod(
                "IsSelfCenteredRadialCpuTarget",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null,
                "自己中心 CPU Picking の対象判定を変える場合は、このテストも更新してください。");
            return (bool)method.Invoke(null, new object[] { candidate });
        }

        /// <summary>
        /// 非公開の自己中心 Radial 矩形判定を呼び、ワープ済み頂点投影の選択を検証します。
        /// </summary>
        private static bool InvokeIntersectsSelfCenteredRadialMarquee(
            Rect rect,
            Camera viewCamera,
            LogicalRenderPose pose,
            LogicalPosition3 cameraPosition,
            RadialSettings curve,
            Vector3[] localVertices)
        {
            MethodInfo method = typeof(LogicalLinearReferenceMeshRenderer).GetMethod(
                "IntersectsSelfCenteredRadialMarquee",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null,
                "自己中心 Radial の矩形頂点判定を変える場合は、このテストも更新してください。");
            return (bool)method.Invoke(
                null,
                new object[] { rect, viewCamera, pose, cameraPosition, curve, localVertices });
        }

        /// <summary>
        /// 固定小数点の巨大座標を生成します。
        /// </summary>
        private static LogicalScalar Parse(string value)
        {
            Assert.That(LogicalScalar.TryParse(value, out LogicalScalar result), Is.True,
                "LogicalScalar として解析できません: " + value);
            return result;
        }
    }
}
