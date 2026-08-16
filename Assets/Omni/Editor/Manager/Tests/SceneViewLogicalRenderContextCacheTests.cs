using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="SceneViewLogicalViewportController.GetLastRenderedContext"/> の回帰テストです。
    /// <para>
    /// 自己中心の対数（Radial）Scene Viewで、選択輪郭・グリッド・対数側Transformギズモが
    /// GPU描画とズレる不具合の直接原因は、<c>ResolveRenderContext</c> を
    /// GPU描画経路（<see cref="RadialGlobalRenderSystem.SceneViewLogicalContextProvider"/>）と
    /// CPU側オーバーレイ描画（<c>duringSceneGui</c>）の両方が独立に呼んでおり、
    /// その間に <c>SceneViewLogicalViewportController.OnSceneGui</c> が
    /// <c>state.LogicalPivot</c> を書き換えることでした。<c>GetLastRenderedContext</c> は
    /// GPU描画時に凍結した値だけを返すことで、この経路依存を無くします。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class SceneViewLogicalRenderContextCacheTests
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

            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(context.IsActive, Is.False);
        }

        [Test]
        public void GetLastRenderedContext_MatchesTheResolveThatPopulatedIt()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            SceneViewLogicalRenderContext resolved =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(resolved.IsActive, Is.True);

            SceneViewLogicalRenderContext cached =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(cached.IsActive, Is.True);
            Assert.That(
                cached.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(resolved.LogicalPivot.Value.X.ToDouble()).Within(1e-9));
            Assert.That(cached.PhysicalPivot, Is.EqualTo(resolved.PhysicalPivot));
            Assert.That(cached.IsComparisonMode, Is.EqualTo(resolved.IsComparisonMode));
        }

        /// <summary>
        /// 今回の不具合そのものを固定します: <c>state.LogicalPivot</c> が
        /// <c>ResolveRenderContext</c>（GPU描画時点）の後に書き換わっても、
        /// <c>GetLastRenderedContext</c>（CPU側オーバーレイが読む値）は描画時点の値のままです。
        /// </summary>
        [Test]
        public void GetLastRenderedContext_IsFrozenAgainstLaterLogicalPivotMutation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            SceneViewLogicalRenderContext renderTimeContext =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(renderTimeContext.IsActive, Is.True);

            // SceneViewLogicalViewportController.OnSceneGui（461-484行）がパン差分を積算して
            // state.LogicalPivotを書き換える状況を、直接（reflectionで）再現します。
            // FocusSelection等の公開経路を使わないのは、カメラフレーミングの副作用を持ち込まず
            // 「LogicalPivotが書き換わる」ことだけを孤立させて検証するためです。
            SetLogicalPivotViaReflection(m_SceneView, CreatePosition(9_000_000.0, 1.0, 2.0));

            SceneViewLogicalRenderContext frozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(
                frozen.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(renderTimeContext.LogicalPivot.Value.X.ToDouble()).Within(1e-9),
                "GetLastRenderedContextは、後からstate.LogicalPivotが書き換わっても" +
                "影響を受けてはいけません。");

            // 対照: ResolveRenderContextを直接呼べば、書き換え後の新しい値が返ることを確認する。
            // これでGetLastRenderedContextとの違いが本物であることが分かる。
            SceneViewLogicalRenderContext freshlyResolved =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                freshlyResolved.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(9_000_000.0).Within(1e-9));

            // そして、その新しい値は次のGetLastRenderedContextへ反映される（凍結の更新）。
            SceneViewLogicalRenderContext refrozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);
            Assert.That(
                refrozen.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(9_000_000.0).Within(1e-9));
        }

        [Test]
        public void ResolveRenderContext_OrthographicDoesNotUseLogicalViewport()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            m_SceneView.camera.orthographic=true;

            SceneViewLogicalRenderContext context=
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            Assert.That(context.IsActive,Is.False);
        }

        [Test]
        public void TryResolveNativeGizmoPivot_UsesFloatLimitForPivotAndCamera()
        {
            double3 safeLogical=LogicalFloatOrigin.UnityToLogical(new double3(9990.0,0.0,0.0));
            LogicalPosition3 safe=CreatePosition(
                safeLogical.x,safeLogical.y,safeLogical.z);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3(5.0f,0.0f,0.0f),out Vector3 unityPivot),
                Is.True);
            Assert.That(unityPivot.x,Is.EqualTo(9990.0f).Within(0.01f));

            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3(20.0f,0.0f,0.0f),out Vector3 _),
                Is.False,"ピボットが安全でもカメラ位置がFloatLimit外なら退避が必要です。");

            double3 unsafeLogical=LogicalFloatOrigin.UnityToLogical(
                new double3(10001.0,0.0,0.0));
            LogicalPosition3 unsafePivot=CreatePosition(
                unsafeLogical.x,unsafeLogical.y,unsafeLogical.z);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    unsafePivot,Vector3.zero,out Vector3 _),
                Is.False);
        }

        [Test]
        public void NativeGizmoVisibility_IsIndependentPerSceneViewAndRestores()
        {
            CreateHiddenSceneView();
            m_SecondSceneView=ScriptableObject.CreateInstance<SceneView>();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            SceneViewLogicalViewportController.ResolveRenderContext(m_SecondSceneView.camera);
            object firstState=GetViewportStateViaReflection(m_SceneView);
            object secondState=GetViewportStateViaReflection(m_SecondSceneView);
            MethodInfo apply=typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            m_SceneView.drawGizmos=true;
            m_SecondSceneView.drawGizmos=true;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(20000.0,0.0,0.0));
            SetLogicalPivotViaReflection(
                m_SecondSceneView,CreatePositionFromUnity(10.0,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero});
            apply.Invoke(null,new[]{m_SecondSceneView,secondState,(object)Vector3.zero});

            Assert.That(m_SceneView.drawGizmos,Is.False);
            Assert.That(m_SecondSceneView.drawGizmos,Is.True);

            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(10.0,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero});
            Assert.That(m_SceneView.drawGizmos,Is.True);
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport"/>を確実に
        /// true にします。
        /// </summary>
        /// <remarks>
        /// このテストが検証したいのは<c>ResolveRenderContext</c>/<c>GetLastRenderedContext</c>の
        /// 凍結契約であり、テスト実行時にたまたまどのシーンが開かれているかに結果が左右されては
        /// いけません。<c>Omni/RadialGlobalLit</c>（<c>_RadialGlobal_UseObjectRelative</c>/
        /// <c>_RadialGlobal_UseRadialTransform</c>プロパティを持つ、プロジェクト本物のRadial
        /// シェーダー）を使ったRendererを自前で用意し、判定条件を毎回満たします。
        /// </remarks>
        private void EnsureRadialViewportSupport()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Tools > Omni > Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "SceneViewLogicalRenderContextCacheTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。" +
                "シェーダーのプロパティ構成が変わった可能性があります。");
        }

        private static void SetLogicalPivotViaReflection(SceneView sceneView, LogicalPosition3 pivot)
        {
            FieldInfo statesField = typeof(SceneViewLogicalViewportController).GetField(
                "States", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(statesField, Is.Not.Null, "States フィールドが見つかりません。");

            var states = (IDictionary)statesField.GetValue(null);
            EntityId id = sceneView.GetEntityId();
            Assert.That(states.Contains(id), Is.True,
                "先に ResolveRenderContext を呼び、ViewportState を作成しておく必要があります。");

            object viewportState = states[id];
            FieldInfo pivotField = viewportState.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "LogicalPivot フィールドが見つかりません。");

            pivotField.SetValue(viewportState, pivot);
        }

        private static object GetViewportStateViaReflection(SceneView sceneView)
        {
            FieldInfo statesField=typeof(SceneViewLogicalViewportController).GetField(
                "States",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(statesField,Is.Not.Null);
            var states=(IDictionary)statesField.GetValue(null);
            Assert.That(states.Contains(sceneView.GetEntityId()),Is.True);
            return states[sceneView.GetEntityId()];
        }

        private static LogicalPosition3 CreatePosition(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }

        private static LogicalPosition3 CreatePositionFromUnity(double x,double y,double z)
        {
            double3 logical=LogicalFloatOrigin.UnityToLogical(new double3(x,y,z));
            return CreatePosition(logical.x,logical.y,logical.z);
        }
    }
}
