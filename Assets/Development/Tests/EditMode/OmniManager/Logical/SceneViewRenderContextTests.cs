using Omni.Editor.Manager.Tests;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.State;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "SceneViewLogicalRenderContextTests")]
    /// <summary>
    /// Scene ViewのLogicalPivot相対座標とcamera-relativeカリングの回帰テストです。
    /// </summary>
    public sealed class SceneViewRenderContextTests
    {
        private GameObject m_Target;
        private GameObject m_CameraObject;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewContextProvider = m_ContextProvider;

            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_CameraObject != null)
            {
                RadialGlobalRenderSystem.RestoreCameraOverrides(m_CameraObject.GetComponent<Camera>());
                Object.DestroyImmediate(m_CameraObject);
            }
        }

        [Test]
        public void Transform_UsesPivotDifferenceForHiLo()
        {
            m_Target = new GameObject("Logical Render Target");
            Omni.Logical.Transform transform = m_Target.AddComponent<Omni.Logical.Transform>();
            Assert.That(transform.SetWorld(
                CreatePosition("1000000000000.25","2","-4"),
                Omni.Logical.Quaternion.Identity,
                Omni.Logical.Vector3.One), Is.True);

            Omni.Logical.Position3 pivot = CreatePosition("1000000000000","0","0");
            var context = new Omni.Logical.SceneViewRenderContext(pivot, global::UnityEngine.Vector3.zero, false);

            Assert.That(context.TryGetObjectRelativeHiLo(
                m_Target.transform, out global::UnityEngine.Vector3 hi, out global::UnityEngine.Vector3 lo, out bool guaranteed), Is.True);
            Assert.That(guaranteed, Is.True);
            Assert.That(hi.x+lo.x,Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(hi.y+lo.y,Is.EqualTo(2.0f).Within(1e-6f));
            Assert.That(hi.z+lo.z,Is.EqualTo(-4.0f).Within(1e-6f));
        }

        [Test]
        public void ComparisonSuppression_ExistingConstructorsRemainFalseAndNewOverloadCarriesValue()
        {
            Omni.Logical.Position3 pivot = CreatePosition(1.0f, 2.0f, 3.0f);
            var compatible = new Omni.Logical.SceneViewRenderContext(
                pivot,
                global::UnityEngine.Vector3.zero,
                isComparisonMode: true);
            var suppressed = new Omni.Logical.SceneViewRenderContext(
                pivot,
                global::UnityEngine.Vector3.zero,
                isComparisonMode: true,
                suppressRadialComparisonTargets: true);

            Assert.That(compatible.SuppressRadialComparisonTargets, Is.False);
            Assert.That(suppressed.SuppressRadialComparisonTargets, Is.True);
        }

        [Test]
        public void SharedCameraPacket_CarriesComparisonSuppressionWithoutGpuStateMutation()
        {
            Camera camera = CreateTestCamera();
            Omni.Logical.Position3 pivot = CreatePosition(1.0f, 2.0f, 3.0f);
            var context = new Omni.Logical.SceneViewRenderContext(
                pivot,
                global::UnityEngine.Vector3.zero,
                isComparisonMode: true,
                suppressRadialComparisonTargets: true);

            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => context;
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(
                RadialGlobalRenderSystem.LastSharedCameraPacket
                    .SuppressRadialComparisonTargets,
                Is.True);
        }

        [Test]
        public void FloatFocus_RejectsUnsafeRendererBoundsAtLargeCoordinate()
        {
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.name = "NonLogical Far Sphere";
            m_Target.transform.position = new global::UnityEngine.Vector3(8.44425e11f, 0f, 0f);
            m_Target.transform.localScale = global::UnityEngine.Vector3.one * 5.6295e11f;

            Assert.That(Omni.Logical.SceneViewViewportController.TryResolveFloatFocus(
                m_Target,out global::UnityEngine.Vector3 focus,out Bounds _,out bool hasBounds),Is.True);
            Assert.That(hasBounds,Is.False,
                "巨大TransformにRenderer.boundsを生成させてはいけません。");
            Assert.That(float.IsFinite(focus.x),Is.True,
                "Boundsを使えない場合も、Transformの有限なフォーカス候補は返します。");
        }

        [Test]
        public void SceneView_UsesUnityStandardCulling()
        {
            Camera camera = CreateTestCamera();
            Matrix4x4 standardCulling = camera.cullingMatrix;
            var context = new Omni.Logical.SceneViewRenderContext(
                CreatePosition(5_000_000.0f,0.0f,0.0f),global::UnityEngine.Vector3.zero,false);

            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => context;
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, standardCulling), Is.True);
            Assert.That(camera.TryGetCullingParameters(false,out _),Is.True);
        }

        [Test]
        public void EndCameraRendering_DoesNotResetUntrackedCameraCulling()
        {
            Camera camera = CreateTestCamera();
            Matrix4x4 customCulling = Matrix4x4.Perspective(45f, 1.5f, 0.1f, 1_000f);
            camera.cullingMatrix = customCulling;

            InvokeEndCameraRendering(camera);

            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, customCulling), Is.True);
        }

        [Test]
        public void RadialSelectionGuard_EmptySelectionDoesNotSuppressTransformTools()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Radial, System.Array.Empty<GameObject>()), Is.False);
        }

        [Test]
        public void RadialSelectionGuard_SuppressesOnlyTransformInRadialMode()
        {
            m_Target = new GameObject("Radial Selection Guard Target");
            m_Target.AddComponent<Omni.Logical.Transform>();

            Assert.That(Omni.Logical.SceneViewViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Radial, new[] { m_Target }), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Unity, new[] { m_Target }), Is.False);
        }

        [Test]
        public void LabelVisibility_HidesOutsidePhysicalSafetyLimit()
        {
            Camera camera = CreateTestCamera();
            float limit = Omni.Logical.PhysicalSafety.Limit;
            var visible = new Omni.Logical.SceneViewRenderContext(
                CreatePosition(limit*0.5f,0.0f,0.0f),global::UnityEngine.Vector3.zero,false);
            var hidden = new Omni.Logical.SceneViewRenderContext(
                CreatePosition(limit*2.0f,0.0f,0.0f),global::UnityEngine.Vector3.zero,false);

            Assert.That(
                RadialGlobalRenderSystem.IsLabelViewportStable(camera, in visible), Is.True,
                "物理安全域内の論理Scene ViewではTMPラベルを表示できる必要があります。");
            Assert.That(
                RadialGlobalRenderSystem.IsLabelViewportStable(camera, in hidden), Is.False,
                "物理安全域外では画面を覆うTMPラベルを抑制する必要があります。");
        }

        private Camera CreateTestCamera()
        {
            m_CameraObject = new GameObject("Logical Scene View Culling Test Camera");
            return m_CameraObject.AddComponent<Camera>();
        }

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

        private static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!Mathf.Approximately(a[row, column], b[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static Omni.Logical.Position3 CreatePosition(
            float x,float y,float z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(x,out Omni.Logical.Scalar sx),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(y,out Omni.Logical.Scalar sy),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(z,out Omni.Logical.Scalar sz),Is.True);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx, sy, sz));
        }

        private static Omni.Logical.Position3 CreatePosition(
            string x,string y,string z)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(x,out Omni.Logical.Scalar sx),Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(y,out Omni.Logical.Scalar sy),Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(z,out Omni.Logical.Scalar sz),Is.True);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx, sy, sz));
        }
    }
}
