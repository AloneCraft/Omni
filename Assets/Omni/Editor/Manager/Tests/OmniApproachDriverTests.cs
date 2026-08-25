using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Unity.Mathematics;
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
        private Material m_RadialMaterial;
        private GameObject m_PreviousSelection;

        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = Selection.activeGameObject;
        }

        [TearDown]
        public void TearDown()
        {
            Selection.activeGameObject = m_PreviousSelection;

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
                // 破棄したRendererを対象一覧から追い出します（次テストへの汚染防止）。
                RadialGlobalRenderSystem.MarkDirty();
            }

            if (m_SceneView != null)
            {
                Object.DestroyImmediate(m_SceneView);
            }
        }

        [Test]
        public void TryResolveApproachFocus()
        {
            {
                //LogicalTransformを持つ選択対象は、正確な論理位置と合成スケールの半分を
                //半径として返すことのテスト
                m_Target = new GameObject("Approach focus with LogicalTransform");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.ExactLocalPosition = Vector(1.0e10, 2.0e10, 3.0e10);
                logical.ExactLocalScale = Vector(8.0, 8.0, 8.0);

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 focus, out double radius);

                Assert.That(ok, Is.True);
                Assert.That(focus.Value.X.ToDouble(), Is.EqualTo(1.0e10).Within(1.0));
                Assert.That(focus.Value.Y.ToDouble(), Is.EqualTo(2.0e10).Within(1.0));
                Assert.That(focus.Value.Z.ToDouble(), Is.EqualTo(3.0e10).Within(1.0));
                Assert.That(radius, Is.EqualTo(4.0).Within(1e-6));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //LogicalTransformを持たずRendererのみの対象は、ローカルBoundsから
                //半径を導出することのテスト（Rayを使わない簡略化の直接確認）
                m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m_Target.transform.position = new Vector3(10.0f, 0.0f, 0.0f);
                m_Target.transform.localScale = Vector3.one * 2.0f;

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 _, out double radius);

                Assert.That(ok, Is.True);
                Assert.That(radius, Is.GreaterThan(0.0));
                Assert.That(double.IsFinite(radius), Is.True);

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //選択なし(null)なら失敗することのテスト
                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    null, out LogicalPosition3 _, out double _);

                Assert.That(ok, Is.False);
            }
            {
                //LogicalTransformもRendererも持たない対象は失敗することのテスト
                m_Target = new GameObject("Approach focus with nothing resolvable");

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 _, out double _);

                Assert.That(ok, Is.False);
            }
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
        public void ApplyApproachStep_RetreatBeyondCameraDistanceCeilingPushesLogicalPivotInstead()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep ceiling test target");
            LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
            logical.ExactLocalPosition = Vector(0.0, 0.0, 1000.0);
            logical.ExactLocalScale = Vector(1.0, 1.0, 1.0);
            Selection.activeGameObject = m_Target;

            LogicalPosition3 focus = CreatePositionFromUnity(0.0, 0.0, 1000.0);
            Assert.That(
                SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    m_SceneView, focus, 10f),
                Is.True);

            double ceiling = OmniEditorSettings.instance.CameraPivotFloatLimit *
                SceneViewLogicalViewportController.CameraDistanceLimitRatio;

            // 1回で残り距離を大きく伸ばし、確実に上限を超えさせる
            // （newDistance = currentDistance × ratio^(-steps)、ratio≒1.4286なので
            // steps=-40で1000m規模から余裕を持って250,000m超まで届く）。
            OmniApproachDriver.ApplyApproachStep(m_SceneView, -40);

            Assert.That(
                m_SceneView.cameraDistance,
                Is.LessThanOrEqualTo((float)(ceiling * 1.02)),
                "cameraDistanceが安全上限を超えて書き込まれています。");

            LogicalPosition3 pivotAfter = GetLogicalPivotViaReflection(m_SceneView);
            Assert.That(
                LogicalPosition3.TryDifference(focus, pivotAfter, out LogicalVector3 pushed),
                Is.True);
            double pushedDistance = math.length(new double3(
                pushed.X.ToDouble(), pushed.Y.ToDouble(), pushed.Z.ToDouble()));

            Assert.That(
                pushedDistance, Is.GreaterThan(ceiling * 0.5),
                "正本(LogicalPivot)が視線後方へほとんど押し出されていません" +
                "（本不具合の直接の回帰）。");

            // 視線(+Z, rotation=identity)の後方＝-Z方向へ押し出されているはず。
            Assert.That(pivotAfter.Value.Z.ToDouble(), Is.LessThan(focus.Value.Z.ToDouble()));
        }

        private static LogicalPosition3 GetLogicalPivotViaReflection(SceneView sceneView)
        {
            System.Reflection.FieldInfo statesField = typeof(SceneViewLogicalViewportController)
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
                "LogicalPivot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "LogicalPivot フィールドが見つかりません。");

            return (LogicalPosition3)pivotField.GetValue(viewportState);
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
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep normal distance test target");
            LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
            logical.ExactLocalPosition = Vector(0.0, 0.0, 10.0);
            logical.ExactLocalScale = Vector(1.0, 1.0, 1.0);
            Selection.activeGameObject = m_Target;

            LogicalPosition3 focus = CreatePositionFromUnity(0.0, 0.0, 10.0);
            Assert.That(
                SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    m_SceneView, focus, 10f),
                Is.True);

            OmniApproachDriver.ApplyApproachStep(m_SceneView, -1);

            LogicalPosition3 pivotAfter = GetLogicalPivotViaReflection(m_SceneView);
            Assert.That(
                LogicalPosition3.TryDifference(focus, pivotAfter, out LogicalVector3 drift),
                Is.True);
            double driftMetres = math.length(new double3(
                drift.X.ToDouble(), drift.Y.ToDouble(), drift.Z.ToDouble()));

            Assert.That(
                driftMetres, Is.LessThan(1e-6),
                "通常距離では正本(LogicalPivot)が対象の中心から動いてはいけません" +
                $"（実測ズレ: {driftMetres}m）。");
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport"/>を確実に
        /// trueにします（<c>SceneViewLogicalRenderContextCacheTests</c>と同じパターン）。
        /// </summary>
        private void EnsureRadialViewportSupport()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Tools > Omni > Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "OmniApproachDriverTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。");
        }

        private static LogicalVector3 Vector(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalVector3(sx, sy, sz);
        }

        private static LogicalPosition3 CreatePositionFromUnity(double x, double y, double z)
        {
            Assert.That(LogicalFloatOrigin.TryUnityToLogical(
                new double3(x, y, z), out LogicalPosition3 logical), Is.True);
            return logical;
        }
    }
}
