using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniApproachDriver"/>の回帰テストです。
    /// </summary>
    public sealed class OmniApproachDriverTests
    {
        private GameObject m_Target;
        private SceneView m_SceneView;
        private GameObject m_RadialRenderer;
        private GameObject m_RadialCameraObject;
        private Material m_RadialMaterial;
        private GameObject m_PreviousSelection;
        private float m_PreviousSafeCeilingOverride;

        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = Selection.activeGameObject;
            m_PreviousSafeCeilingOverride =
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting;
        }

        [TearDown]
        public void TearDown()
        {
            Omni.Logical.SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
            RadialRendererBoundsRegistry.RestoreAll();
            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                m_PreviousSafeCeilingOverride;
            Selection.activeGameObject = m_PreviousSelection;

            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_RadialRenderer != null)
            {
                Object.DestroyImmediate(m_RadialRenderer);
            }

            if (m_RadialCameraObject != null)
            {
                Object.DestroyImmediate(m_RadialCameraObject);
            }

            if (m_RadialMaterial != null)
            {
                Object.DestroyImmediate(m_RadialMaterial);
            }

            if (m_RadialRenderer != null || m_Target != null)
            {
                // 破棄したRendererを対象一覧から追い出します（次テストへの汚染防止）。
                RadialGlobalRenderSystem.MarkDirty();
            }

            if (m_SceneView != null)
            {
                Object.DestroyImmediate(m_SceneView);
            }
        }

        [Test]
        public void CameraDistanceSafeCeilingOverrideForTesting_OnlyTightensProductLimit()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                float.NaN;
            float resolvedMaximum =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView);
            Assert.That(resolvedMaximum, Is.GreaterThan(0.0f));

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                resolvedMaximum * 0.5f;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView),
                Is.EqualTo(resolvedMaximum * 0.5f));

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                resolvedMaximum * 2.0f;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView),
                Is.EqualTo(resolvedMaximum),
                "検証用Overrideは製品の安全上限を拡大してはいけません。");
        }

        [Test]
        public void RadialCameraDistanceProxy_UsesFixedSmoothProxy()
        {
            // 写像は Smooth Log だけで恒等の範囲が無いので、View Scale によらず固定の 1 m だけを委ねます。
            foreach (float log2ViewScale in new[] { -8.0f, 0.0f, 8.0f })
            {
                var curve = new RadialSettings(log2ViewScale);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                        in curve, 250000.0f),
                    Is.EqualTo(
                        Omni.Logical.SceneViewViewportController.SmoothLinearLogCameraDistanceProxy),
                    $"log2M={log2ViewScale}");
            }

            var defaultCurve = new RadialSettings(0.0f);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                    in defaultCurve, 0.5f),
                Is.EqualTo(0.5f),
                "曲線の範囲がfloat安全上限を拡大してはいけません。");
        }

        [Test]
        public void CameraDistanceClamp_MovesPivotByRemovedOffsetAndPreservesEye()
        {
            Quaternion rotation = Quaternion.Euler(17.0f, 41.0f, 0.0f);
            const float oldDistance = 250000.0f;
            const float newDistance = 10.0f;
            const float oldSize = 125000.0f;

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveCameraDistanceClamp(
                    oldDistance, oldSize, newDistance, rotation,
                    out float clampedSize, out Vector3 pivotDelta),
                Is.True);

            Vector3 oldOffset = rotation * Vector3.back * oldDistance;
            Vector3 newOffset = rotation * Vector3.back * newDistance;
            Vector3 oldEye = oldOffset;
            Vector3 newEye = pivotDelta + newOffset;
            Assert.That((newEye - oldEye).magnitude, Is.LessThan(0.05f));
            Assert.That(clampedSize, Is.EqualTo(5.0f).Within(0.0001f));
        }

        [Test]
        public void TryResolveStandardFrameOutsideExcess()
        {
            {
                //UB-043。上限が半径＋余白より大きければ、ピボットを対象の中心から動かさないテスト
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveStandardFrameOutsideExcess(
                        Parse("2000"), Parse("2500"), out Omni.Logical.Scalar excess),
                    Is.True);
                Assert.That(excess, Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //上限が半径より小さければ、カメラが対象の外に出る最小の分だけピボットを後ろへ逃がすテスト
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveStandardFrameOutsideExcess(
                        Parse("6000"), Parse("2500"), out Omni.Logical.Scalar excess),
                    Is.True);
                Assert.That(excess, Is.GreaterThan(Parse("500")));
                Assert.That(
                    Omni.Logical.Scalar.TryAdd(Parse("2500"), excess, out Omni.Logical.Scalar centreDistance),
                    Is.True);
                Assert.That(centreDistance, Is.GreaterThan(Parse("3000")));
            }
            {
                //直径が0なら解決しないテスト
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryResolveStandardFrameOutsideExcess(
                        Omni.Logical.Scalar.Zero, Parse("2500"), out _),
                    Is.False);
            }
        }

        [Test]
        public void NearFrameDistance_StaysOutsideTargetSurface()
        {
            Omni.Logical.Scalar radius = Parse("4");
            Omni.Logical.Scalar legacyInsideDistance = Parse("2.4");

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryKeepNearFrameOutsideSurface(
                    radius, legacyInsideDistance, out Omni.Logical.Scalar adjusted),
                Is.True);
            Assert.That(adjusted, Is.GreaterThan(radius));
            Assert.That(
                Omni.Logical.Scalar.TrySubtract(adjusted, radius, out Omni.Logical.Scalar clearance),
                Is.True);
            Assert.That(clearance, Is.GreaterThan(Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void TryResolveNavigationTarget()
        {
            {
                // LogicalTransformを持つ選択対象は、正確な論理位置と合成スケールを
                // 全直径として返します。半径を中間表現にしないことが契約です。
                m_Target = new GameObject("Approach focus with LogicalTransform");
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("1e10", "2e10", "3e10");
                logical.LocalScale = Vector("8", "8", "8");

                bool ok = OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget target);

                Assert.That(ok, Is.True);
                Assert.That(target.Position.Value.X, Is.EqualTo(Parse("1e10")));
                Assert.That(target.Position.Value.Y, Is.EqualTo(Parse("2e10")));
                Assert.That(target.Position.Value.Z, Is.EqualTo(Parse("3e10")));
                Assert.That(target.Diameter, Is.EqualTo(Parse("8")));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //LogicalTransformを持たずRendererのみの対象は、ローカルBoundsから
                //半径を導出することのテスト（Rayを使わない簡略化の直接確認）
                m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m_Target.transform.position = new Vector3(10.0f, 0.0f, 0.0f);
                m_Target.transform.localScale = Vector3.one * 2.0f;

                bool ok = OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget target);

                Assert.That(ok, Is.True);
                Assert.That(target.Diameter, Is.GreaterThan(Omni.Logical.Scalar.Zero));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //選択なし(null)なら失敗することのテスト
                bool ok = OmniApproachDriver.TryResolveNavigationTarget(
                    null, out OmniNavigationTarget _);

                Assert.That(ok, Is.False);
            }
            {
                //LogicalTransformもRendererも持たない対象は失敗することのテスト
                m_Target = new GameObject("Approach focus with nothing resolvable");

                bool ok = OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget _);

                Assert.That(ok, Is.False);
            }
        }

        [Test]
        public void TryResolveNavigationTarget_UsesDeclaredBoundsWhenThereIsNoRenderer()
        {
            // 実行時に頂点を生成する地形のようなRendererの無い対象は、大きさを宣言できます。
            // 宣言が無いとLogicalTransformの位置にある小さな点になり、ホイール接近が遠い点へ向かいます
            // （一辺1000 kmの面の隅が位置のとき、面の上の目が1ノッチで約100 km飛んだ不具合）。
            m_Target = new GameObject("Renderer-less target with declared bounds");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("-500000", "0", "-500000");
            Omni.Logical.NavigationBounds source = m_Target.AddComponent<Omni.Logical.NavigationBounds>();
            source.Size = new Vector3(1000000f, 0f, 1000000f);

            bool ok = OmniApproachDriver.TryResolveNavigationTarget(m_Target, out OmniNavigationTarget target);

            Assert.That(ok, Is.True);
            Assert.That(target.Position.Value.X, Is.EqualTo(Parse("-500000")));
            Assert.That(target.Position.Value.Z, Is.EqualTo(Parse("-500000")));
            Assert.That(target.Diameter.TryToDouble(out double diameter), Is.True);
            // AABBの全対角線: sqrt(1e6^2 + 0 + 1e6^2)
            Assert.That(diameter, Is.EqualTo(1000000d * System.Math.Sqrt(2d)).Within(1d));
        }

        [Test]
        public void TryResolveNavigationTarget_IgnoresInvalidDeclaredBounds()
        {
            m_Target = new GameObject("Renderer-less target with invalid bounds");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1", "2", "3");
            logical.LocalScale = Vector("4", "4", "4");
            Omni.Logical.NavigationBounds source = m_Target.AddComponent<Omni.Logical.NavigationBounds>();
            source.Size = new Vector3(-1f, 0f, 1f);

            bool ok = OmniApproachDriver.TryResolveNavigationTarget(m_Target, out OmniNavigationTarget target);

            // 負のsizeの宣言は無効として無視し、従来どおりLogicalTransformの合成スケールを全直径にします。
            Assert.That(ok, Is.True);
            Assert.That(target.Diameter, Is.EqualTo(Parse("4")));
        }

        [Test]
        public void TryResolveNavigationTarget_UsesAuthoringBoundsWhileConservativeBoundsAreApplied()
        {
            m_Target = new GameObject("Authoring bounds root");
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            source.name = "Source";
            source.transform.SetParent(m_Target.transform, false);
            source.transform.localPosition = new Vector3(-1.6f, 1.1f, 0.0f);
            source.transform.localScale = Vector3.one * 1.4f;
            Renderer sourceRenderer = source.GetComponent<Renderer>();

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget before),
                Is.True);

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(
                RadialRendererBoundsRegistry.TryApply(
                    sourceRenderer,
                    new Bounds(Vector3.zero, Vector3.one * 20000.0f)),
                Is.True,
                "前提: Rendererにはカメラ依存の巨大な保守Boundsを適用できる必要があります。");
            RadialRendererBoundsRegistry.EndScope();

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget during),
                Is.True);
            Assert.That(during.Position.Value.X, Is.EqualTo(before.Position.Value.X));
            Assert.That(during.Position.Value.Y, Is.EqualTo(before.Position.Value.Y));
            Assert.That(during.Position.Value.Z, Is.EqualTo(before.Position.Value.Z));
            Assert.That(during.Diameter, Is.EqualTo(before.Diameter));
        }

        [Test]
        public void TryResolveNavigationTarget_ParentEnvelopeIncludesLegacyTextMeshLabel()
        {
            m_Target = new GameObject("BakedLit pair root");
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            source.name = "Source";
            source.transform.SetParent(m_Target.transform, false);
            source.transform.localPosition = new Vector3(-1.6f, 1.1f, 0.0f);
            source.transform.localScale = Vector3.one * 1.4f;

            GameObject omni = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            omni.name = "Omni";
            omni.transform.SetParent(m_Target.transform, false);
            omni.transform.localPosition = new Vector3(1.6f, 1.1f, 0.0f);
            omni.transform.localScale = Vector3.one * 1.4f;

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget spheresOnly),
                Is.True);

            var label = new GameObject("Label");
            label.transform.SetParent(m_Target.transform, false);
            label.transform.localPosition = new Vector3(0.0f, 12.0f, 0.0f);
            TextMesh textMesh = label.AddComponent<TextMesh>();
            textMesh.text = "Baked Lit";
            textMesh.fontSize = 48;
            textMesh.characterSize = 0.08f;

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget withLabel),
                Is.True);
            Assert.That(
                withLabel.Diameter,
                Is.GreaterThan(spheresOnly.Diameter),
                "MeshFilterを持たないLegacy TextMeshも親envelopeへ含めます。");
            Assert.That(
                withLabel.Position.Value.Y,
                Is.GreaterThan(spheresOnly.Position.Value.Y),
                "FocusPivotは親Transform原点ではなくLabelを含むBounds中心です。");

            Renderer labelRenderer = label.GetComponent<Renderer>();
            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(
                RadialRendererBoundsRegistry.TryApply(
                    labelRenderer,
                    new Bounds(label.transform.position, Vector3.one * 20000.0f)),
                Is.True,
                "前提: Legacy TextMeshにもRadialの一時保守Boundsを適用できます。");
            RadialRendererBoundsRegistry.EndScope();
            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget withConservativeLabelBounds),
                Is.True);
            Assert.That(
                withConservativeLabelBounds.Position.Value.X,
                Is.EqualTo(withLabel.Position.Value.X));
            Assert.That(
                withConservativeLabelBounds.Position.Value.Y,
                Is.EqualTo(withLabel.Position.Value.Y));
            Assert.That(
                withConservativeLabelBounds.Position.Value.Z,
                Is.EqualTo(withLabel.Position.Value.Z));
            Assert.That(withConservativeLabelBounds.Diameter, Is.EqualTo(withLabel.Diameter));

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    label, out OmniNavigationTarget labelOnly),
                Is.True,
                "Legacy TextMesh単体を選択してもフレーミングできます。");
            Assert.That(labelOnly.Diameter, Is.GreaterThan(Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void TryResolveNavigationTarget_MinimumLogicalDiameterRemainsNonZero()
        {
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("0", "0", "0.00000000000000000000000000002524354896707237777317531408904915934954260592348873615264892578125");
            logical.LocalScale = Vector(
                "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625",
                "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625",
                "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget target),
                Is.True);
            Assert.That(
                target.Diameter,
                Is.GreaterThanOrEqualTo(Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625")),
                "Logicalの最小量子を半径へ変換してゼロへ落としてはいけません。");
        }

        /// <summary>
        /// cameraDistanceの安全上限を大きく超える後退を1回要求すると、cameraDistance自体は
        /// 上限付近に留まったまま、正本(<c>state.LogicalPivot</c>)が視線後方（対象から
        /// 遠ざかる方向）へ押し出されることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 実機で報告された「実距離がちょうどcameraDistanceの安全上限(既定250,000m)に達すると
        /// ホイール後退が完全に効かなくなる」不具合の直接の回帰です。修正前は
        /// <c>SceneViewLogicalViewportController</c>のClampCameraDistanceが毎フレーム
        /// <c>sceneView.size</c>を上限へ書き戻すため、この検証は失敗するはずです。
        /// </para>
        /// <para>
        /// <c>SceneViewLogicalViewportController.TryGetLogicalCameraPosition</c>は
        /// <c>camera.transform.position</c>を読みますが、これはUnityの実描画サイクルでしか
        /// <c>pivot</c>から再計算されずヘッドレスなEditModeテストでは更新されないため
        /// （本セッションで既知の制約）、検証は正本(<c>state.LogicalPivot</c>)を直接
        /// リフレクションで読む形にしています。同じ理由で、複数ノッチを繰り返すループではなく
        /// 1回の呼び出しで大きく後退を要求し、内部の再測定に依存しない形にしています。
        /// </para>
        /// </remarks>
        [Test]
        public void ApplyApproachStep_RetreatBeyondCameraDistanceCeilingPushesPivotInstead()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep ceiling test target");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("0", "0", "1000");
            logical.LocalScale = Vector("1", "1", "1");
            Selection.activeGameObject = m_Target;

            Omni.Logical.Position3 focus = Position("0", "0", "1000");
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, 10f),
                Is.True);

            float ceiling =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView);

            // 物理proxyの距離はRadial設定に依存するため、対象外のLogical開始Eyeを明示します。
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    m_SceneView, Position("0", "0", "900"), Quaternion.identity),
                Is.True);

            // 1回で残り距離を大きく伸ばし、確実に上限を超えさせる
            // （newDistance = currentDistance × ratio^(-steps)、5%仕様のratio≒1.05263では
            // steps=-160で1000m規模から余裕を持って250,000m超まで届く）。
            OmniApproachDriver.ApplyApproachStep(m_SceneView, -160);

            Assert.That(
                m_SceneView.cameraDistance,
                Is.LessThanOrEqualTo(ceiling * 1.02f),
                "cameraDistanceが安全上限を超えて書き込まれています。");

            Omni.Logical.Position3 pivotAfter = GetPivotViaReflection(m_SceneView);
            Assert.That(
                Omni.Logical.Position3.TryDifference(focus, pivotAfter, out Omni.Logical.Vector3 pushed),
                Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(pushed, out Omni.Logical.Scalar pushedDistance), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(ceiling * 0.5f, out Omni.Logical.Scalar minimumPushedDistance), Is.True);

            Assert.That(
                pushedDistance, Is.GreaterThan(minimumPushedDistance),
                "正本(Pivot)が視線後方へほとんど押し出されていません" +
                "（本不具合の直接の回帰）。");

            // 視線(+Z, rotation=identity)の後方＝-Z方向へ押し出されているはず。
            Assert.That(pivotAfter.Value.Z, Is.LessThan(focus.Value.Z));
        }

        private static Omni.Logical.Position3 GetPivotViaReflection(SceneView sceneView)
        {
            System.Reflection.FieldInfo statesField = typeof(Omni.Logical.SceneViewViewportController)
                .GetField(
                    "States",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(statesField, Is.Not.Null, "States フィールドが見つかりません。");

            var states = (System.Collections.IDictionary)statesField.GetValue(null);
            EntityId id = sceneView.GetEntityId();
            Assert.That(states.Contains(id), Is.True,
                "先にResolveRenderContextを呼び、ViewportStateを作成しておく必要があります。");

            object viewportState = states[id];
            System.Reflection.FieldInfo pivotField = viewportState.GetType().GetField(
                "Pivot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "Pivot フィールドが見つかりません。");

            return (Omni.Logical.Position3)pivotField.GetValue(viewportState);
        }

        private static Omni.Logical.Position3 GetFocusPivot(SceneView sceneView)
        {
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot),
                Is.True);
            return snapshot.FocusPivot;
        }

        /// <summary>
        /// 通常サイズの対象・通常距離では、精度上限が効かず従来どおりcameraDistanceだけで
        /// 表現される（＝LogicalPivotが対象の中心のまま動かない）ことを確認します。
        /// </summary>
        /// <remarks>
        /// 今回の修正が「必要なときしか効かない」ことの回帰テストです。ここが崩れると、
        /// 通常の編集操作でオービット中心が対象からずれる副作用が出ます。
        /// </remarks>
        [Test]
        public void ApplyApproachStep_NormalDistanceKeepsPivotOnFocus()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            m_RadialCameraObject =
                new GameObject("ApplyApproachStep proxy range camera");
            Camera radialCamera = m_RadialCameraObject.AddComponent<Camera>();
            RadialCamera radialDriver =
                m_RadialCameraObject.AddComponent<RadialCamera>();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.UseGameCameraAsWarpCenter = true;
            viewState.WarpCameraOverride = radialCamera;
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep normal distance test target");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            // 写像は Smooth Log だけなので、「通常距離」は Unity へ委ねる距離の範囲（固定の 1 m）の内側です。
            // Scene View のカメラ距離は size ÷ sin(fov/2)（fov 60° で size の2倍）なので、size 0.2 で 0.4 m にします。
            logical.LocalPosition = Vector("0", "0", "0.2");
            logical.LocalScale = Vector("0.02", "0.02", "0.02");
            Selection.activeGameObject = m_Target;

            Omni.Logical.Position3 focus = Position("0", "0", "0.2");
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, 0.2f),
                Is.True);
            // TryRecenterLogicalPivotは実Scene View向けに滑らかなLookAtを使います。非表示の
            // ScriptableObject SceneViewではアニメーション更新が無いため、同じ最終姿勢を
            // instantで確定し、古いcameraDistanceを「通常距離」と誤認しないようにします。
            m_SceneView.LookAt(
                Vector3.zero, m_SceneView.rotation, 0.2f,
                m_SceneView.orthographic, true);

            OmniApproachDriver.ApplyApproachStep(m_SceneView, 1);

            Omni.Logical.Position3 pivotAfter = GetPivotViaReflection(m_SceneView);
            Assert.That(
                Omni.Logical.Position3.TryDifference(focus, pivotAfter, out Omni.Logical.Vector3 drift),
                Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(drift, out Omni.Logical.Scalar driftMetres), Is.True);
            Assert.That(
                driftMetres, Is.EqualTo(Omni.Logical.Scalar.Zero),
                "通常距離では正本(Pivot)が対象の中心から動いてはいけません。");
        }

        /// <summary>
        /// Logicalの開始軸から絶対位置を再計算し、往復しても意図した斜め軸を
        /// epsilon丸めで別の軸へ変えないことを確認します。
        /// </summary>
        /// <remarks>
        /// Nステップ離脱後に-Nステップを開始状態から解くため、前フレームの量子化誤差を
        /// 累積しません。
        /// </remarks>
        [Test]
        public void TryResolveAnchoredApproachEye_RoundTripPreservesLogicalAxis()
        {
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 startEye = Position("3", "4", "5");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625"),
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            Omni.Logical.Position3 farEye = startEye;
            for (int steps = -1; steps >= -24; steps--)
            {
                Assert.That(
                    OmniApproachDriver.TryResolveAnchoredApproachEye(
                        anchor, startEye, Vector("3", "4", "5"), steps, out farEye),
                    Is.True,
                    $"開始状態からの絶対再計算がsteps={steps}で失敗しました。");
            }
            Assert.That(
                OmniApproachDriver.TryResolveAnchoredApproachEye(
                    anchor, startEye, Vector("3", "4", "5"), 0, out Omni.Logical.Position3 returnedEye),
                Is.True);
            Assert.That(returnedEye, Is.EqualTo(startEye));

            Assert.That(Omni.Logical.Position3.TryDifference(focus, farEye, out var farAxis), Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(focus, startEye, out var startAxis), Is.True);
            Assert.That(Omni.Logical.Vector3.TryCross(startAxis, farAxis, out var cross), Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(cross, out var crossLength), Is.True);
            Assert.That(
                crossLength,
                Is.LessThanOrEqualTo(Parse("0.00000001")),
                "Wheelは開始時のLogical視線軸から横方向へドリフトしてはいけません。");
        }

        [Test]
        public void TryResolveAnchoredApproachEye_MinimumDiameterSupportsContinuousDollySteps()
        {
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 startEye = Position("0", "0", "2");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625"),
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            Assert.That(
                OmniApproachDriver.TryResolveAnchoredApproachEye(
                    anchor,
                    startEye,
                    Vector("0", "0", "1"),
                    0.5d,
                    out Omni.Logical.Position3 approached),
                Is.True);
            Assert.That(approached, Is.Not.EqualTo(startEye));
            Assert.That(
                OmniApproachDriver.TryResolveAnchoredApproachEye(
                    anchor,
                    startEye,
                    Vector("0", "0", "1"),
                    0d,
                    out Omni.Logical.Position3 returned),
                Is.True);
            Assert.That(returned, Is.EqualTo(startEye));
        }

        /// <summary>
        /// Eyeが対象中心またはBounds内部にあるときの追加接近は数値失敗ではなく
        /// 正常な接近限界です。追加接近を蓄積せず、次の離脱1ノッチで動けることを確認します。
        /// </summary>
        [TestCase("0")]
        [TestCase("0.25")]
        [TestCase("0.5")]
        public void InsideTargetApproach_IsExpectedLimitAndRetreatsInOneNotch(string eyeZ)
        {
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 centreEye = Position("0", "0", eyeZ);
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                Parse("1"),
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            OmniApproachResolution blocked =
                OmniApproachDriver.ResolveAnchoredApproachEye(
                    anchor,
                    centreEye,
                    Vector("0", "0", "1"),
                    10d);
            Assert.That(blocked.Status, Is.EqualTo(
                OmniApproachResolutionStatus.BlockedAtApproachLimit));
            Assert.That(blocked.Eye, Is.EqualTo(centreEye));
            Assert.That(blocked.ReachedMinimum, Is.True);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    centreEye,
                    Quaternion.identity,
                    0d,
                    centreEye,
                    10,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution saturated),
                Is.True);
            Assert.That(saturated.Eye, Is.EqualTo(centreEye));
            Assert.That(saturated.TotalSteps, Is.EqualTo(0d));
            Assert.That(saturated.AtApproachLimit, Is.True);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    centreEye,
                    Quaternion.identity,
                    saturated.TotalSteps,
                    saturated.Eye,
                    -1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution retreated),
                Is.True);
            Assert.That(retreated.Eye, Is.Not.EqualTo(centreEye));
            Assert.That(retreated.TotalSteps, Is.LessThan(0d));
        }

        [Test]
        public void WheelClearance_FollowsTheLogicalNearClip()
        {
            // 余白（面の手前で止まる距離）は論理Nearに従う。小さくすればmm級の部品へも近づける。
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Omni.Logical.Scalar previous = state.NearClip;
            bool previousAuto = state.AutomaticNear;
            try
            {
                state.AutomaticNear = false;
                state.NearClip = Parse("0.001");
                Omni.Logical.Scalar large = OmniSceneNavigationGestureRouter.ResolveWheelNearClipClearance(view);
                state.NearClip = Parse("0.000001");
                Omni.Logical.Scalar small = OmniSceneNavigationGestureRouter.ResolveWheelNearClipClearance(view);

                Assert.That(large.TryToFloat(out float largeValue), Is.True);
                Assert.That(small.TryToFloat(out float smallValue), Is.True);
                Assert.That(largeValue / smallValue, Is.EqualTo(1000f).Within(10f),
                    "余白が論理Nearに比例していません（自動Nearの有無に依存してはいけません）。");
                Assert.That(smallValue, Is.LessThan(1e-4f), "固定の物理Near（約4cm）より小さくなければなりません。");
            }
            finally
            {
                state.NearClip = previous;
                state.AutomaticNear = previousAuto;
            }
        }

        [Test]
        public void MinimumFlightSpeed_ScalesWithTheTargetSizeNotWithAbsoluteMetres()
        {
            // 大きさが1000倍違う対象では、最小速度も1000倍違う（スケールに依存しない）。
            GameObject small = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            GameObject large = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object previous = Selection.activeObject;
            try
            {
                small.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);
                large.transform.localScale = new Vector3(1.0f, 1.0f, 1.0f);
                Omni.Logical.Scalar standard = Parse("18");

                Selection.activeObject = small;
                OmniSelectionTargetCache.Clear();
                Omni.Logical.Scalar smallMinimum = OmniFreeFlightDriver.ResolveMinimumFlightSpeed(standard, 2.5);
                Selection.activeObject = large;
                OmniSelectionTargetCache.Clear();
                Omni.Logical.Scalar largeMinimum = OmniFreeFlightDriver.ResolveMinimumFlightSpeed(standard, 2.5);

                Assert.That(smallMinimum.TryToFloat(out float smallValue), Is.True);
                Assert.That(largeMinimum.TryToFloat(out float largeValue), Is.True);
                Assert.That(smallValue, Is.GreaterThan(0f));
                Assert.That(largeValue / smallValue, Is.EqualTo(1000f).Within(10f),
                    "最小速度が対象の大きさに比例していません。");
                Assert.That(smallValue, Is.LessThan(0.18f), "mm級の対象で、標準速度の1/100（0.18 m/s）より遅くなければなりません。");
            }
            finally
            {
                Selection.activeObject = previous;
                OmniSelectionTargetCache.Clear();
                Object.DestroyImmediate(small);
                Object.DestroyImmediate(large);
            }
        }

        [Test]
        public void FlightSurfaceGuard_StopsAtEveryScaleFromNanometresToTerametres()
        {
            // NP-1: 三角形の絶対しきい値・二乗のオーバーフローで、極小・巨大スケールの対象が素通りしていた。
            foreach (int exponent in new[] { -9, -6, -3, 0, 3, 9, 12 })
            {
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    float size = Mathf.Pow(10f, exponent);
                    cube.transform.localScale = new Vector3(size, size, size);
                    Assert.That(
                        OmniApproachDriver.TryResolveNavigationTarget(cube, out OmniNavigationTarget target), Is.True);
                    float clearance = 0.01f * size;
                    Omni.Logical.Position3 eye = Position("0", "0", "5e" + exponent);
                    Omni.Logical.Vector3 dive = Vector("0", "0", "-1e" + (exponent + 2));

                    Omni.Logical.Vector3 clamped = OmniFreeFlightDriver.ClampTranslationBeforeSurface(
                        cube, target, eye, dive, clearance, out OmniFreeFlightDriver.SurfaceGuard guard);
                    Assert.That(Omni.Logical.Position3.TryAdd(eye, clamped, out Omni.Logical.Position3 next), Is.True);
                    Assert.That(next.TryToFloat3(out Unity.Mathematics.float3 position), Is.True);
                    Assert.That(position.z, Is.GreaterThanOrEqualTo(0.5f * size + clearance - 1e-3f * size),
                        $"スケール1e{exponent}で面を通り抜けました（制限なし）。");
                    Assert.That(guard, Is.EqualTo(OmniFreeFlightDriver.SurfaceGuard.Stopped), $"スケール1e{exponent}");
                }
                finally
                {
                    Object.DestroyImmediate(cube);
                }
            }
        }

        [Test]
        public void FlightSurfaceGuard_StopsAtTheBackOfOpenSurfacesAndNegativeScale()
        {
            // NP-3: 開いた面（Quad）の裏側、負のスケールで巻き順が反転した対象でも、素通りしない。
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            GameObject mirrored = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                Assert.That(OmniApproachDriver.TryResolveNavigationTarget(quad, out OmniNavigationTarget quadTarget), Is.True);
                const float clearance = 0.1f;

                // Quad（法線は-Z側）を、裏側(+Z)から突っ込む。
                Omni.Logical.Vector3 fromBack = OmniFreeFlightDriver.ClampTranslationBeforeSurface(
                    quad, quadTarget, Position("0", "0", "5"), Vector("0", "0", "-100"), clearance,
                    out OmniFreeFlightDriver.SurfaceGuard backGuard);
                Assert.That(Omni.Logical.Position3.TryAdd(Position("0", "0", "5"), fromBack, out Omni.Logical.Position3 backEnd), Is.True);
                Assert.That(backEnd.TryToFloat3(out Unity.Mathematics.float3 backPosition), Is.True);
                Assert.That(backPosition.z, Is.GreaterThanOrEqualTo(clearance - 1e-3f), "Quadの裏側から通り抜けました。");
                Assert.That(backGuard, Is.EqualTo(OmniFreeFlightDriver.SurfaceGuard.Stopped));

                // 表側(-Z)から突っ込んでも止まる。
                Omni.Logical.Vector3 fromFront = OmniFreeFlightDriver.ClampTranslationBeforeSurface(
                    quad, quadTarget, Position("0", "0", "-5"), Vector("0", "0", "100"), clearance,
                    out _);
                Assert.That(Omni.Logical.Position3.TryAdd(Position("0", "0", "-5"), fromFront, out Omni.Logical.Position3 frontEnd), Is.True);
                Assert.That(frontEnd.TryToFloat3(out Unity.Mathematics.float3 frontPosition), Is.True);
                Assert.That(frontPosition.z, Is.LessThanOrEqualTo(-clearance + 1e-3f));

                // 負のスケールの立方体（巻き順が反転）でも、外側から面の手前で止まる。
                mirrored.transform.localScale = new Vector3(-2f, 2f, 2f);
                Assert.That(OmniApproachDriver.TryResolveNavigationTarget(mirrored, out OmniNavigationTarget mirroredTarget), Is.True);
                Omni.Logical.Vector3 mirroredMove = OmniFreeFlightDriver.ClampTranslationBeforeSurface(
                    mirrored, mirroredTarget, Position("0", "0", "10"), Vector("0", "0", "-100"), clearance,
                    out _);
                Assert.That(Omni.Logical.Position3.TryAdd(Position("0", "0", "10"), mirroredMove, out Omni.Logical.Position3 mirroredEnd), Is.True);
                Assert.That(mirroredEnd.TryToFloat3(out Unity.Mathematics.float3 mirroredPosition), Is.True);
                Assert.That(mirroredPosition.z, Is.GreaterThanOrEqualTo(1.0f + clearance - 1e-3f));
            }
            finally
            {
                Object.DestroyImmediate(quad);
                Object.DestroyImmediate(mirrored);
            }
        }

        [Test]
        public void SurfaceHit_UnavailableIsNotMissAndWheelAnchorWorksInsideTheBoundingSphere()
        {
            // NP-2: 評価できない対象は「当たらない」ではなく Unavailable（通り抜けを避けるため外接球へ縮退する）。
            GameObject empty = new GameObject("No renderers");
            try
            {
                Assert.That(
                    OmniApproachDriver.TryResolveSurfaceHit(
                        empty, Position("0", "0", "5"), Vector3.back, out _, out _),
                    Is.EqualTo(OmniApproachDriver.SurfaceHitStatus.Unavailable));

                // WHEEL-001: 外接球の内側で面が取れないとき、ホイールの接近点は中心（点）になり、前進が無反応にならない。
                Omni.Logical.Position3 centre = Position("0", "0", "0");
                var sphereAnchor = new OmniNavigationAnchor(
                    OmniNavigationAnchorSource.ActiveSelection, centre, Parse("10"),
                    Vector3.zero, Vector2.zero, 1f, empty);
                OmniNavigationAnchor inside = OmniSceneNavigationGestureRouter.ResolveSelectionSurfaceWheelAnchor(
                    sphereAnchor, Position("0", "0", "1"), Parse("0.1"));
                Assert.That(inside.Diameter.IsZero, Is.True, "外接球の内側では中心の点アンカーになるはずです。");
                OmniNavigationAnchor outside = OmniSceneNavigationGestureRouter.ResolveSelectionSurfaceWheelAnchor(
                    sphereAnchor, Position("0", "0", "100"), Parse("0.1"));
                Assert.That(outside.Diameter, Is.EqualTo(Parse("10")), "外側では外接球のままです。");

                // 方向は長さに依存せず作れる（Logicalの分解能1.3e-29 m付近から表現上限4e28 mまで）。
                Assert.That(OmniApproachDriver.TryUnitDirection(Vector("1e-25", "0", "0"), out Vector3 tiny), Is.True);
                Assert.That(tiny.x, Is.EqualTo(1f).Within(1e-5f));
                Assert.That(OmniApproachDriver.TryUnitDirection(Vector("0", "0", "-1e27"), out Vector3 huge), Is.True);
                Assert.That(huge.z, Is.EqualTo(-1f).Within(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(empty);
            }
        }

        [Test]
        public void FlightSurfaceGuard_StopsBeforeTheMeshAndSlidesAlongIt()
        {
            // 一辺2の立方体（面は±1）。外接球（半径約1.73）ではなく、実際の面で止まることを確かめる。
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Target.transform.localScale = new Vector3(2.0f, 2.0f, 2.0f);
            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(m_Target, out OmniNavigationTarget target),
                Is.True);
            const float clearance = 0.1f;

            Unity.Mathematics.float3 Move(string x, string y, string z, Omni.Logical.Position3 eye,
                out OmniFreeFlightDriver.SurfaceGuard guard)
            {
                Omni.Logical.Vector3 moved = OmniFreeFlightDriver.ClampTranslationBeforeSurface(
                    m_Target, target, eye, Vector(x, y, z), clearance, out guard);
                Assert.That(Omni.Logical.Position3.TryAdd(eye, moved, out Omni.Logical.Position3 next), Is.True);
                Assert.That(next.TryToFloat3(out Unity.Mathematics.float3 position), Is.True);
                return position;
            }

            // 正面から、1フレームでどれだけ大きく進んでも面の手前（余白）で止まる。
            foreach (string speed in new[] { "-1", "-8", "-100", "-100000" })
            {
                Unity.Mathematics.float3 p = Move("0", "0", speed, Position("0", "0", "10"), out _);
                Assert.That(p.z, Is.GreaterThanOrEqualTo(1.0f + clearance - 1e-3f), $"速度{speed}で面を通り抜けました。");
            }

            // 外接球の内側だが立方体の外（以前は制限が効かなかった位置）からでも、面で止まる。
            Unity.Mathematics.float3 nearFace = Move(
                "0", "0", "-5", Position("0", "0", "1.6"), out OmniFreeFlightDriver.SurfaceGuard nearGuard);
            Assert.That(nearFace.z, Is.GreaterThanOrEqualTo(1.0f + clearance - 1e-3f));
            Assert.That(nearGuard, Is.EqualTo(OmniFreeFlightDriver.SurfaceGuard.Stopped));

            // 斜めに当たると、面の手前で止まって残りは面に沿って滑る（中へは入らない）。
            Unity.Mathematics.float3 slid = Move("2", "0", "-2", Position("0", "0", "1.5"), out _);
            Assert.That(slid.z, Is.GreaterThan(1.0f), "斜めの移動で面を通り抜けました。");
            Assert.That(slid.x, Is.GreaterThan(1.0f), "面に沿って滑っていません。");

            // 立方体の内側からは外へ出られる（制限しない）。
            Unity.Mathematics.float3 escaped = Move(
                "0", "0", "5", Position("0", "0", "0"), out OmniFreeFlightDriver.SurfaceGuard insideGuard);
            Assert.That(escaped.z, Is.EqualTo(5.0f).Within(1e-3f));
            Assert.That(insideGuard, Is.EqualTo(OmniFreeFlightDriver.SurfaceGuard.Inside));

            // 届かない移動はそのまま。
            Unity.Mathematics.float3 free = Move("0", "0", "-1", Position("0", "0", "10"), out _);
            Assert.That(free.z, Is.EqualTo(9.0f).Within(1e-3f));

            // 選択対象へのホイール接近も、中心ではなく手前の面（＋余白の小球）で止まる。
            var selectionAnchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection, target.Position, target.Diameter,
                Vector3.zero, Vector2.zero, 1f, m_Target);
            OmniNavigationAnchor surfaceAnchor = OmniSceneNavigationGestureRouter.ResolveSelectionSurfaceWheelAnchor(
                selectionAnchor, Position("0", "0", "10"), Parse("0.1"));
            Assert.That(surfaceAnchor.Position.TryToFloat3(out Unity.Mathematics.float3 anchorPoint), Is.True);
            Assert.That(anchorPoint.z, Is.EqualTo(1.0f).Within(1e-3f), "ホイールの接近点が手前の面ではありません。");
            Assert.That(surfaceAnchor.Diameter.TryToFloat(out float anchorDiameter), Is.True);
            Assert.That(anchorDiameter, Is.EqualTo(0.2f).Within(1e-6f), "余白の2倍の直径の小球になるはずです。");
        }

        [Test]
        public void FlightClamp_NeverEntersTheSelectedTargetNoMatterHowFast()
        {
            // 半径2（直径4）の対象。目は中心から10離れた位置。
            Omni.Logical.Position3 centre = Position("0", "0", "0");
            Omni.Logical.Position3 eye = Position("0", "0", "10");
            Omni.Logical.Scalar diameter = Parse("4");
            Omni.Logical.Scalar clearance = Parse("0.001");

            // どれだけ速く（1フレームで中心の向こうまで）進んでも、表面＋余白で止まる。
            foreach (string speed in new[] { "-1", "-8", "-100", "-100000" })
            {
                Omni.Logical.Vector3 clamped = OmniFreeFlightDriver.ClampTranslationOutsideSphere(
                    eye, Vector("0", "0", speed), centre, diameter, clearance);
                Assert.That(Omni.Logical.Position3.TryAdd(eye, clamped, out Omni.Logical.Position3 next), Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(next, centre, out Omni.Logical.Vector3 fromCentre), Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(fromCentre, out Omni.Logical.Scalar distance), Is.True);
                Assert.That(distance.TryToFloat(out float metres), Is.True);
                Assert.That(metres, Is.GreaterThanOrEqualTo(2.001f - 1e-4f), $"速度{speed}で対象を貫通しました。");
            }

            // 球から離れる向き・十分遠い範囲の移動は制限しない。
            Omni.Logical.Vector3 away = Vector("0", "0", "5");
            Assert.That(
                OmniFreeFlightDriver.ClampTranslationOutsideSphere(eye, away, centre, diameter, clearance),
                Is.EqualTo(away));
            Omni.Logical.Vector3 shortStep = Vector("0", "0", "-1");
            Assert.That(
                OmniFreeFlightDriver.ClampTranslationOutsideSphere(eye, shortStep, centre, diameter, clearance),
                Is.EqualTo(shortStep));

            // すでに内側にいるとき（大きな外接球の中など）は、出入りを妨げない。
            Omni.Logical.Position3 inside = Position("0", "0", "1");
            Omni.Logical.Vector3 inward = Vector("0", "0", "-0.5");
            Assert.That(
                OmniFreeFlightDriver.ClampTranslationOutsideSphere(inside, inward, centre, diameter, clearance),
                Is.EqualTo(inward));
        }

        [Test]
        public void ShouldFlightOwnWheel_RmbHeldAloneIsEnough()
        {
            // RMB保持中のホイールはズームにせず速度変更へ譲る。mouseOverWindow・viewToolの遅れに依存しない。
            Assert.That(OmniSceneNavigationGestureRouter.ShouldFlightOwnWheel(false, true), Is.True);
            Assert.That(OmniSceneNavigationGestureRouter.ShouldFlightOwnWheel(true, false), Is.True);
            Assert.That(OmniSceneNavigationGestureRouter.ShouldFlightOwnWheel(false, false), Is.False);
        }

        [Test]
        public void ResolveStandardWheelApproachAnchor_UsesPivotDistanceAlongThePointerRay()
        {
            // 何も選択していないホイールは、Unity標準と同じく「カーソルのレイ上の、Pivotと同じ距離の点」へ近づく。
            Omni.Logical.Position3 eye = Position("0", "0", "0");
            Omni.Logical.Position3 pivot = Position("0", "0", "50");
            var pivotAnchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.Pivot, pivot, Omni.Logical.Scalar.Zero,
                Vector3.zero, Vector2.zero, 1f, null);
            Vector3 pointer = new Vector3(0.3f, 0.2f, 1.0f).normalized;

            OmniNavigationAnchor standard = OmniSceneNavigationGestureRouter.ResolveStandardWheelApproachAnchor(
                pivotAnchor, eye, pointer);

            Assert.That(
                Omni.Logical.Position3.TryDifference(standard.Position, eye, out Omni.Logical.Vector3 toPoint),
                Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(toPoint, out Omni.Logical.Scalar distance), Is.True);
            Assert.That(distance.TryToFloat(out float metres), Is.True);
            Assert.That(metres, Is.EqualTo(50.0f).Within(1e-3f), "Pivotまでの距離と同じでなければなりません。");
            Assert.That(standard.Position.TryToFloat3(out Unity.Mathematics.float3 point), Is.True);
            Vector3 direction = new Vector3(point.x, point.y, point.z).normalized;
            Assert.That(Vector3.Angle(direction, pointer), Is.LessThan(0.01f), "カーソルのレイ上でなければなりません。");
            Assert.That(standard.Diameter.IsZero, Is.True);

            // 1段あたりの割合も、Pivotアンカー（未選択のホイール）はUnity標準の delta.y 1あたり1.5%、
            // それ以外は設定のホイール1ノッチの接近（既定5%）です。
            Assert.That(
                OmniNavigationMath.ResolveWheelApproachStepRatio(OmniNavigationAnchorSource.Pivot),
                Is.EqualTo(1f / (1f - 0.015f)).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveWheelApproachStepRatio(OmniNavigationAnchorSource.ActiveSelection),
                Is.EqualTo(OmniEditorSettings.instance.ApproachStepRatio));

            // Pivot以外のアンカー（選択対象・当たった物体）は変えない。
            var selected = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection, pivot, Parse("3"),
                Vector3.zero, Vector2.zero, 1f, null);
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveStandardWheelApproachAnchor(selected, eye, pointer)
                    .Position,
                Is.EqualTo(pivot));
        }

        [Test]
        public void ResolveWheelApproachAnchor()
        {
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.transform.position = new Vector3(0.0f, 0.0f, 5000.0f);
            m_Target.transform.localScale = new Vector3(2000.0f, 2000.0f, 2000.0f);
            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(m_Target, out OmniNavigationTarget target),
                Is.True);
            var pointerHit = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.PointerHit,
                target.Position,
                target.Diameter,
                Vector3.zero,
                Vector2.zero,
                1f,
                m_Target);
            Omni.Logical.Position3 eye = Position("0", "0", "0");
            Vector3 pointer = new Vector3(0.01f, 0.013f, 1.0f).normalized;
            Omni.Logical.Scalar clearance = Parse("0.04");
            {
                //UB-049。カーソルが対象に当たるホイールは、外接球ではなく当たった面の手前（Near面の余白を残す位置）まで近づけるテスト
                OmniNavigationAnchor approach = OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor(
                    pointerHit, eye, pointer, true, clearance);
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        approach,
                        eye,
                        Quaternion.identity,
                        0d,
                        eye,
                        400,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution resolved),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(resolved.Eye, target.Position, out Omni.Logical.Vector3 toEye),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toEye, out Omni.Logical.Scalar length), Is.True);
                Assert.That(length.TryToFloat(out float centreDistance), Is.True);
                Assert.That(centreDistance, Is.InRange(990.0f, 1000.5f), $"中心からの距離={length}m");

                //近づき切った後も、当たった面はNear面の余白より遠くに残る（表面がNear Clipで欠けない）テスト
                Assert.That(
                    OmniApproachDriver.TryResolvePointerSurfacePoint(
                        m_Target, resolved.Eye, pointer, out Omni.Logical.Position3 remainingHit),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(remainingHit, resolved.Eye, out Omni.Logical.Vector3 toHit),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(toHit, out Omni.Logical.Scalar remaining), Is.True);
                Assert.That(remaining.TryToFloat(out float remainingMetres), Is.True);
                Assert.That(remainingMetres, Is.InRange(0.039f, 0.06f), $"面までの残り={remaining}m");
            }
            {
                //すでに余白より面に近いときは、その場から近づかないテスト
                Assert.That(
                    OmniApproachDriver.TryResolvePointerSurfacePoint(
                        m_Target, eye, pointer, out Omni.Logical.Position3 hit),
                    Is.True);
                Assert.That(
                    Omni.Logical.Vector3.TryFromFloat3(
                        (Unity.Mathematics.float3)(pointer * -0.01f), out Omni.Logical.Vector3 back),
                    Is.True);
                Assert.That(Omni.Logical.Position3.TryAdd(hit, back, out Omni.Logical.Position3 closeEye), Is.True);
                OmniNavigationAnchor approach = OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor(
                    pointerHit, closeEye, pointer, true, clearance);
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        approach,
                        closeEye,
                        Quaternion.identity,
                        0d,
                        closeEye,
                        10,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution blocked),
                    Is.True);
                Assert.That(blocked.Eye, Is.EqualTo(closeEye));

                //余白より近い位置からも、離れる操作は失敗せずに面から遠ざかるテスト
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        approach,
                        closeEye,
                        Quaternion.identity,
                        blocked.TotalSteps,
                        blocked.Eye,
                        -1,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution retreated),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(hit, retreated.Eye, out Omni.Logical.Vector3 retreatedToHit),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(retreatedToHit, out Omni.Logical.Scalar retreatedDistance), Is.True);
                Assert.That(retreatedDistance.TryToFloat(out float retreatedMetres), Is.True);
                Assert.That(retreatedMetres, Is.GreaterThan(0.0105f), $"離れた後の面までの距離={retreatedDistance}m");
            }
            {
                //画面のレイの向きが論理空間と一致しない投影（基準カメラのRadial等）では、外接球のアンカーのままにするテスト
                OmniNavigationAnchor approach = OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor(
                    pointerHit, eye, pointer, false, clearance);
                Assert.That(approach.Position, Is.EqualTo(pointerHit.Position));
                Assert.That(approach.Diameter, Is.EqualTo(pointerHit.Diameter));
            }
            {
                //カーソル下の対象ではないアンカー（アクティブ選択）は変えないテスト
                var selected = new OmniNavigationAnchor(
                    OmniNavigationAnchorSource.ActiveSelection,
                    target.Position,
                    target.Diameter,
                    Vector3.zero,
                    Vector2.zero,
                    1f,
                    m_Target);
                OmniNavigationAnchor approach = OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor(
                    selected, eye, pointer, true, clearance);
                Assert.That(approach.Position, Is.EqualTo(selected.Position));
                Assert.That(approach.Diameter, Is.EqualTo(selected.Diameter));
            }
            {
                //レイが対象に当たらないときは、外接球のアンカーのままにするテスト
                OmniNavigationAnchor approach = OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor(
                    pointerHit, eye, Vector3.back, true, clearance);
                Assert.That(approach.Position, Is.EqualTo(pointerHit.Position));
                Assert.That(approach.Diameter, Is.EqualTo(pointerHit.Diameter));
            }
        }

        [Test]
        public void ResolveAnchoredApproachEye_InvalidStepsRemainNumericFailure()
        {
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                Parse("1"),
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            OmniApproachResolution resolution =
                OmniApproachDriver.ResolveAnchoredApproachEye(
                    anchor,
                    Position("0", "0", "2"),
                    Vector("0", "0", "1"),
                    double.NaN);

            Assert.That(
                resolution.Status,
                Is.EqualTo(OmniApproachResolutionStatus.NumericFailure));
            Assert.That(
                resolution.FailureReason,
                Is.EqualTo(OmniApproachFailureReason.InvalidInput));
        }

        [Test]
        public void PerspectiveWheel_InvalidRotationReportsInvalidAxis()
        {
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 eye = Position("0", "0", "2");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                Parse("1"),
                Vector3.zero,
                Vector2.zero,
                1f,
                null);
            var invalidRotation = new Quaternion(float.NaN, 0f, 0f, 1f);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    eye,
                    invalidRotation,
                    0d,
                    eye,
                    1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution resolution),
                Is.False);
            Assert.That(
                resolution.FailureReason,
                Is.EqualTo(OmniApproachFailureReason.InvalidAxis));
        }

        /// <summary>
        /// 最小接近位置で奥へ入力した無効段数を蓄積せず、直後の手前1ノッチが
        /// 次の表現可能なLogical距離へ離脱することを確認します。
        /// </summary>
        [Test]
        public void SaturatedPerspectiveWheel_DiscardsOverflowAndRecedesInOneStep()
        {
            Omni.Logical.Scalar quantum =
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 minimumEye = Position(
                "0", "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625", "0");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                quantum,
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    minimumEye,
                    Quaternion.identity,
                    0d,
                    minimumEye,
                    10,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution saturated),
                Is.True);
            Assert.That(saturated.TotalSteps, Is.EqualTo(0d));
            Assert.That(saturated.Eye, Is.EqualTo(minimumEye));
            Assert.That(saturated.AtApproachLimit, Is.True);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    minimumEye,
                    Quaternion.identity,
                    saturated.TotalSteps,
                    saturated.Eye,
                    -1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution departed),
                Is.True);
            Assert.That(departed.TotalSteps, Is.LessThan(0d));
            Assert.That(departed.Eye, Is.Not.EqualTo(minimumEye));
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    departed.Eye, focus, out Omni.Logical.Vector3 departureAxis),
                Is.True);
            Assert.That(departureAxis.Y, Is.GreaterThan(quantum));

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    minimumEye,
                    Quaternion.identity,
                    departed.TotalSteps,
                    departed.Eye,
                    1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution returned),
                Is.True);
            Assert.That(returned.Eye, Is.EqualTo(minimumEye));
            Assert.That(returned.AtApproachLimit, Is.True);

            // 1イベントに複数ノッチが入って遠方から下限を跨いでも、下限を越えた
            // 段数だけを残さず、次の手前1ノッチで直ちに離脱できること。
            Omni.Logical.Position3 remoteEye = Position(
                "0", "0.0000000000000000000000000000504870979341447555463506281780983186990852118469774723052978515625", "0");
            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    remoteEye,
                    Quaternion.identity,
                    0d,
                    remoteEye,
                    100,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution remoteMinimum),
                Is.True);
            Assert.That(remoteMinimum.TotalSteps, Is.GreaterThan(0d));
            Assert.That(remoteMinimum.Eye, Is.EqualTo(minimumEye));
            Assert.That(remoteMinimum.AtApproachLimit, Is.True);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    remoteEye,
                    Quaternion.identity,
                    remoteMinimum.TotalSteps,
                    remoteMinimum.Eye,
                    -1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution remoteRetreated),
                Is.True);
            Assert.That(remoteRetreated.Eye, Is.Not.EqualTo(minimumEye));

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    remoteEye,
                    Quaternion.identity,
                    remoteRetreated.TotalSteps,
                    remoteRetreated.Eye,
                    1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution remoteReturned),
                Is.True);
            Assert.That(remoteReturned.Eye, Is.EqualTo(minimumEye));
            Assert.That(remoteReturned.AtApproachLimit, Is.True);
        }

        /// <summary>
        /// 最小SphereのRenderer Boundsでは、中心と全直径の量子化により、異なる
        /// 倍表面距離が同じ最終Logical eyeへ写るplateauが生じます。その状態でも
        /// 無効な接近段数を残さず、離脱1ノッチ目で次のeyeへ進むことを確認します。
        /// </summary>
        [Test]
        public void MinimumSphereEyePlateau_DiscardsApproachAndRecedesInOneStep()
        {
            Omni.Logical.Scalar quantum =
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");
            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    quantum, 1, out Omni.Logical.Scalar doubledQuantum),
                Is.True);

            Omni.Logical.Position3 focus = Position(
                "0", "-0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625", "0");
            Omni.Logical.Position3 effectiveMinimumEye = Position(
                "0", "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625", "0");
            var anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                focus,
                doubledQuantum,
                Vector3.zero,
                Vector2.zero,
                1f,
                null);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    effectiveMinimumEye,
                    Quaternion.identity,
                    0d,
                    effectiveMinimumEye,
                    10,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution saturated),
                Is.True);
            Assert.That(saturated.Eye, Is.EqualTo(effectiveMinimumEye));
            Assert.That(
                saturated.TotalSteps,
                Is.EqualTo(0d),
                "倍表面距離が異なっても最終eyeが同じ接近段数は保持しないこと。");
            Assert.That(saturated.AtApproachLimit, Is.True);

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    effectiveMinimumEye,
                    Quaternion.identity,
                    saturated.TotalSteps,
                    saturated.Eye,
                    -1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution retreated),
                Is.True);
            Assert.That(retreated.Eye, Is.Not.EqualTo(effectiveMinimumEye));
            Assert.That(retreated.TotalSteps, Is.LessThan(0d));
            Assert.That(retreated.SkippedPlateauSteps, Is.GreaterThan(0));

            Assert.That(
                OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    effectiveMinimumEye,
                    Quaternion.identity,
                    retreated.TotalSteps,
                    retreated.Eye,
                    1,
                    out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution returned),
                Is.True);
            Assert.That(returned.Eye, Is.EqualTo(effectiveMinimumEye));
            Assert.That(
                returned.AtApproachLimit,
                Is.True,
                "最小eyeへ戻った同じイベントから端数入力も破棄できること。");
        }

        /// <summary>
        /// Logical eyeが1曲線段ごとに変化する通常域ではplateau探索を発動せず、
        /// 従来の5%曲線とイベント分割非依存性をそのまま維持します。
        /// </summary>
        [Test]
        public void PerspectiveWheel_ResolvableScalesKeepFivePercentCurveAndEventSplitting()
        {
            Omni.Logical.Scalar quantum =
                Parse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");
            Omni.Logical.Position3 focus = Position("0", "0", "0");
            Omni.Logical.Position3 startEye = Position("0", "0", "1");

            for (int diameterPower = 1; diameterPower <= 3; diameterPower++)
            {
                Assert.That(
                    Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        quantum, diameterPower, out Omni.Logical.Scalar diameter),
                    Is.True);
                var anchor = new OmniNavigationAnchor(
                    OmniNavigationAnchorSource.ActiveSelection,
                    focus,
                    diameter,
                    Vector3.zero,
                    Vector2.zero,
                    1f,
                    null);

                Assert.That(
                    OmniApproachDriver.TryResolveAnchoredApproachEye(
                        anchor,
                        startEye,
                        Vector("0", "0", "1"),
                        -8d,
                        out Omni.Logical.Position3 expected),
                    Is.True);
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                        anchor,
                        startEye,
                        Quaternion.identity,
                        0d,
                        startEye,
                        -8,
                        out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution combined),
                    Is.True);
                Assert.That(combined.Eye, Is.EqualTo(expected));
                Assert.That(combined.TotalSteps, Is.EqualTo(-8d));
                Assert.That(combined.SkippedPlateauSteps, Is.EqualTo(0));

                double splitTotal = 0d;
                Omni.Logical.Position3 splitEye = startEye;
                int splitSkipped = 0;
                for (int index = 0; index < 8; index++)
                {
                    Assert.That(
                        OmniSceneNavigationGestureRouter.TryResolveDistinctPerspectiveWheelSteps(
                            anchor,
                            startEye,
                            Quaternion.identity,
                            splitTotal,
                            splitEye,
                            -1,
                            out OmniSceneNavigationGestureRouter.PerspectiveWheelResolution split),
                        Is.True);
                    splitTotal = split.TotalSteps;
                    splitEye = split.Eye;
                    splitSkipped += split.SkippedPlateauSteps;
                }

                Assert.That(splitTotal, Is.EqualTo(combined.TotalSteps));
                Assert.That(splitEye, Is.EqualTo(combined.Eye));
                Assert.That(splitSkipped, Is.EqualTo(0));
            }
        }

        [Test]
        public void PerspectiveWheel_ApproachLimitDiscardsOnlyApproachRemainder()
        {
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveWheelAccumulatorAtApproachLimit(
                    0.75d, atApproachLimit: true),
                Is.EqualTo(0d));
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveWheelAccumulatorAtApproachLimit(
                    -0.75d, atApproachLimit: true),
                Is.EqualTo(-0.75d));
            Assert.That(
                OmniSceneNavigationGestureRouter.ResolveWheelAccumulatorAtApproachLimit(
                    0.75d, atApproachLimit: false),
                Is.EqualTo(0.75d));
        }

        /// <summary>
        /// Hierarchy上のF・Edit &gt; Frame Selected・Hierarchyダブルクリックが送る
        /// <c>FrameSelected</c>コマンドを論理Fへ置き換える判定を固定します。
        /// </summary>
        /// <remarks>
        /// UB-002: Scene Viewにキーボードフォーカスがないと、FはScene Viewへ
        /// <c>ExecuteCommand "FrameSelected"</c>として届く。Omniがこれを論理Fへ置き換えないと、
        /// Unity標準のfloatフレーミングが仮想論理視点へ反映されず、視点が動かなかった。
        /// </remarks>
        [Test]
        public void FrameSelectedCommandContract_ReplacesOnlyExecuteCommand()
        {
            {
                // 実行コマンドは論理Fへ置き換える
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldHandleFrameSelectedCommandForTesting(
                        EventType.ExecuteCommand, "FrameSelected"),
                    Is.True);
            }
            {
                // メニュー検証はUnity標準へ任せる
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldHandleFrameSelectedCommandForTesting(
                        EventType.ValidateCommand, "FrameSelected"),
                    Is.False);
            }
            {
                // ロック付きフレーミングと他のコマンドは対象外
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldHandleFrameSelectedCommandForTesting(
                        EventType.ExecuteCommand, "FrameSelectedWithLock"),
                    Is.False);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldHandleFrameSelectedCommandForTesting(
                        EventType.ExecuteCommand, "Duplicate"),
                    Is.False);
            }
        }

        [Test]
        public void FocusKeyContract_IsIndependentFromNavigatorOverlayAndRespectsGuiOwnership()
        {
            var focus = new Event { type = EventType.KeyDown, keyCode = KeyCode.F };

            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: false, hotControl: 0),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: true, hotControl: 0),
                Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: false, hotControl: 17),
                Is.False);

            // Unity標準Frame Selectedが先に消費してもrawTypeはKeyDownのままです。
            // duringSceneGuiへUsedとして届いたFも、論理フレーミングで最終確定する契約です。
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    EventType.Used, EventType.KeyDown, KeyCode.F,
                    EventModifiers.None, editingTextField: false, hotControl: 0),
                Is.True);

            // 同じOS KeyDownがbeforeSceneGui・Shortcut・duringSceneGuiの複数入口へ届いても、
            // 遠/近を1入力中に2回切り替えて元へ戻してはいけません。
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.False);
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.True,
                "次の独立したF入力は必ず受理します。");
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
        }

        /// <summary>
        /// UB-044: 標準描画でも論理Fで対象をフレーミングし、物理ピボットを正本の写しに保つことを固定します。
        /// </summary>
        [Test]
        public void FocusSelection_StandardViewportFramesTargetAndKeepsPhysicalPivotOnCanonical()
        {
            CreateHiddenSceneView();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView),
                Is.False,
                "前提: 標準描画（RadialCamera未選択）");
            m_SceneView.rotation = Quaternion.Euler(0.8f, 125.7f, 1.36f);
            m_SceneView.pivot = new Vector3(0.0f, 0.0f, 5.0f);
            m_SceneView.size = 0.866f;

            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.transform.position = new Vector3(0.0f, 0.0f, 5000.0f);
            m_Target.transform.localScale = new Vector3(2000.0f, 2000.0f, 2000.0f);
            Selection.activeGameObject = m_Target;

            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            {
                //Omniの距離計算（FrameSelection）を通り、フレーミングした対象が記録されるテスト
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                        m_SceneView, out GameObject framedTarget, out bool _),
                    Is.True);
                Assert.That(framedTarget, Is.SameAs(m_Target));
            }
            {
                //物理ピボットは正本の写しのまま（標準描画でも差分の拒否で取り残されない）テスト
                Omni.Logical.Position3 canonical = GetPivotViaReflection(m_SceneView);
                Assert.That(canonical.TryToFloat3(out Unity.Mathematics.float3 expected), Is.True);
                Assert.That(
                    Vector3.Distance(m_SceneView.pivot, new Vector3(expected.x, expected.y, expected.z)),
                    Is.LessThan(0.001f));
            }
        }

        /// <summary>
        /// UB-043: 標準描画で距離の上限を超えるフレーミングでも、対象の中心をピボットに保つことを固定します。
        /// </summary>
        [Test]
        public void FocusSelection_StandardViewportOverCeilingKeepsTargetCentre()
        {
            CreateHiddenSceneView();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                Omni.Logical.SceneViewViewportController.UsesVirtualViewport(m_SceneView),
                Is.False,
                "前提: 標準描画（RadialCamera未選択）");
            m_SceneView.rotation = Quaternion.Euler(0.8f, 125.7f, 1.36f);
            m_SceneView.pivot = new Vector3(0.0f, 0.0f, 5.0f);
            m_SceneView.size = 0.866f;

            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.transform.position = new Vector3(0.0f, 0.0f, 5000.0f);
            m_Target.transform.localScale = new Vector3(2000.0f, 2000.0f, 2000.0f);
            Selection.activeGameObject = m_Target;
            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(m_Target, out OmniNavigationTarget target),
                Is.True);

            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            {
                //上限（標準描画2500m）が対象の半径より大きいときは、上限を超えても中心をピボットに保つテスト
                Omni.Logical.Position3 pivot = GetPivotViaReflection(m_SceneView);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(pivot, target.Position, out Omni.Logical.Vector3 offset),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(offset, out Omni.Logical.Scalar length), Is.True);
                Assert.That(length.TryToFloat(out float metres), Is.True);
                Assert.That(metres, Is.LessThan(0.001f), $"中心からのずれ={length}m");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FocusSelection_UsesChildBoundsAndRootChildSelectionTogglesFarAndNear(
            bool orthographic)
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            m_SceneView.orthographic = orthographic;
            m_SceneView.camera.orthographic = orthographic;
            m_SceneView.rotation = Quaternion.Euler(11.0f, 37.0f, 0.0f);

            m_Target = new GameObject("FocusSelection logical bounds root");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1e10", "2e10", "3e10");
            logical.LocalScale = Vector("1", "1", "1");
            GameObject child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            child.transform.SetParent(m_Target.transform, false);
            child.transform.localPosition = new Vector3(12.0f, -3.0f, 2.0f);
            child.transform.localScale = new Vector3(8.0f, 4.0f, 2.0f);
            Selection.activeGameObject = m_Target;

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    m_Target, out OmniNavigationTarget expectedTarget),
                Is.True);
            Omni.Logical.Position3 expectedFocus = expectedTarget.Position;
            Quaternion rotationBefore = m_SceneView.rotation;

            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 firstEye),
                Is.True);
            Omni.Logical.Position3 firstPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 firstFocus = GetFocusPivot(m_SceneView);
            float firstSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject firstTarget, out bool firstNear),
                Is.True);
            // GPU PickerはAuthoring rootではなく、実際に描画した子Rendererを返すことがあります。
            // 同じ論理Boundsを指すroot→childの選択変化を「別対象の最初のF」と誤認してはいけません。
            Selection.activeGameObject = child;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 secondEye),
                Is.True);
            Omni.Logical.Position3 secondPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 secondFocus = GetFocusPivot(m_SceneView);
            float secondSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject secondTarget, out bool secondNear),
                Is.True);
            Selection.activeGameObject = m_Target;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    m_SceneView, out Omni.Logical.Position3 thirdEye),
                Is.True);
            Omni.Logical.Position3 thirdPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 thirdFocus = GetFocusPivot(m_SceneView);
            float thirdSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject thirdTarget, out bool thirdNear),
                Is.True);

            Assert.That(firstFocus.Value.X, Is.EqualTo(expectedFocus.Value.X));
            Assert.That(firstFocus.Value.Y, Is.EqualTo(expectedFocus.Value.Y));
            Assert.That(firstFocus.Value.Z, Is.EqualTo(expectedFocus.Value.Z));
            Assert.That(secondFocus.Value.X, Is.EqualTo(firstFocus.Value.X));
            Assert.That(secondFocus.Value.Y, Is.EqualTo(firstFocus.Value.Y));
            Assert.That(secondFocus.Value.Z, Is.EqualTo(firstFocus.Value.Z));
            Assert.That(firstTarget, Is.SameAs(m_Target));
            Assert.That(firstNear, Is.False);
            Assert.That(
                secondTarget, Is.SameAs(m_Target),
                "GPU Pickerが子Rendererを返してもF状態の正本はLogicalTransform所有者です。");
            Assert.That(
                secondNear, Is.True,
                "同じ論理所有者への2回目Fは近距離フレームへ切り替わります。");
            Assert.That(thirdFocus.Value.X, Is.EqualTo(firstFocus.Value.X));
            Assert.That(thirdFocus.Value.Y, Is.EqualTo(firstFocus.Value.Y));
            Assert.That(thirdFocus.Value.Z, Is.EqualTo(firstFocus.Value.Z));
            Assert.That(
                firstPivot != firstFocus || secondPivot != secondFocus || thirdPivot != thirdFocus,
                Is.True,
                "物理cameraDistanceの超過分は注視点ではなくproxy Pivotへ分離される必要があります。");
            Assert.That(thirdTarget, Is.SameAs(m_Target));
            Assert.That(
                thirdNear, Is.False,
                "3回目Fは遠距離フレームへ戻ります。");
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    firstEye, firstFocus, out Omni.Logical.Vector3 firstOffset),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    secondEye, secondFocus, out Omni.Logical.Vector3 secondOffset),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryLength(
                    firstOffset, out Omni.Logical.Scalar firstDistance),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryLength(
                    secondOffset, out Omni.Logical.Scalar secondDistance),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    expectedTarget.Diameter, -1, out Omni.Logical.Scalar radius),
                Is.True);
            Assert.That(secondDistance, Is.LessThan(firstDistance));
            Assert.That(
                secondDistance, Is.GreaterThan(radius),
                "近距離フレームでもLogicalカメラを対象内部へ入れてはいけません。");
            Assert.That(thirdEye, Is.EqualTo(firstEye));
            Assert.That(thirdSize, Is.EqualTo(firstSize));
            Assert.That(firstSize, Is.GreaterThan(0.0f));
            Assert.That(secondSize, Is.GreaterThan(0.0f));
            Assert.That(thirdSize, Is.GreaterThan(0.0f));
            Assert.That(m_SceneView.rotation, Is.EqualTo(rotationBefore));
            Assert.That(Selection.activeGameObject, Is.SameAs(m_Target));
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public void FocusCycle_MatrixPreservesFarNearFarAcrossOverlayCameraAndInput(
            bool overlayHidden,
            bool useAlternateRadialCamera,
            bool useHierarchyDoubleClick)
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            Camera standardCamera = m_RadialRenderer.GetComponent<Camera>();

            m_RadialCameraObject = new GameObject("Focus cycle alternate RadialCamera");
            Camera alternateCamera = m_RadialCameraObject.AddComponent<Camera>();
            alternateCamera.enabled = false;
            m_RadialCameraObject.AddComponent<RadialCamera>();

            viewState.OverlayHidden = overlayHidden;
            viewState.WarpCameraOverride = useAlternateRadialCamera
                ? alternateCamera
                : standardCamera;
            viewState.ExploreFromSceneView = true;
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_Target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Target.name = "Focus cycle matrix target";
            Omni.Logical.Transform logical =
                m_Target.AddComponent<Omni.Logical.Transform>();
            // この行列は入力・Overlay・設定元Cameraの組合せが責務です。標準表示でも
            // Unityのfar plane内に置き、巨大Logical座標の専用テストと混在させません。
            logical.LocalPosition = Vector("100", "200", "300");
            logical.LocalScale = Vector("1", "1", "1");
            Selection.activeGameObject = m_Target;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(
                    m_SceneView),
                Is.True);

            bool ApplyFocus()
            {
                if (!useHierarchyDoubleClick)
                {
                    return Omni.Logical.SceneViewViewportController.FocusSelection(
                        m_SceneView);
                }

                Omni.Logical.SceneViewViewportController.BeginHierarchyDoubleClickForTesting(
                    m_Target,
                    m_SceneView);
                return Omni.Logical.SceneViewViewportController
                    .RunHierarchyDoubleClickFallbackForTesting(
                        m_Target,
                        m_SceneView,
                        Omni.Logical.SceneViewViewportController.FocusSelection);
            }

            bool[] expectedNear = { false, true, false };
            for (int step = 0; step < expectedNear.Length; step++)
            {
                Assert.That(
                    ApplyFocus(),
                    Is.True,
                    $"step={step}, overlayHidden={overlayHidden}, alternate=" +
                    $"{useAlternateRadialCamera}, hierarchy={useHierarchyDoubleClick}");
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                        m_SceneView,
                        out GameObject framedTarget,
                        out bool nearApplied),
                    Is.True);
                Assert.That(framedTarget, Is.SameAs(m_Target));
                Assert.That(nearApplied, Is.EqualTo(expectedNear[step]));
            }

            Omni.Logical.SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewViewport"/>を確実に
        /// trueにします（<c>SceneViewLogicalRenderContextCacheTests</c>と同じパターン）。
        /// </summary>
        private void EnsureRadialViewportSupport()
        {
            // Scene View RadialはOverlayで設定元のRadialCameraを選んだときだけ有効になり、未選択なら
            // 標準描画へ退避します（Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md）。
            // RadialマテリアルのRendererだけでは仮想ビューポートが有効にならず、Fフォーカスが
            // 非仮想の分岐を通ってしまうため、SceneViewRenderContextCacheTestsと同じく設定元を選びます。
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.OverlayHidden = false;

            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "OmniApproachDriverTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            Camera settingsCamera = m_RadialRenderer.AddComponent<Camera>();
            settingsCamera.enabled = false;
            m_RadialRenderer.AddComponent<RadialCamera>();
            viewState.WarpCameraOverride = settingsCamera;
            viewState.ExploreFromSceneView = true;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。");
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);

        private static Omni.Logical.Position3 Position(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Position(x, y, z);

        private static Omni.Logical.Scalar Parse(string value) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(value);
    }
}
