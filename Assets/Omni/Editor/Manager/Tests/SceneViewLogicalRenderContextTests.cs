using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Scene ViewのLogicalPivot相対座標とcamera-relativeカリングの回帰テストです。
    /// </summary>
    public sealed class SceneViewLogicalRenderContextTests
    {
        private GameObject m_Target;
        private GameObject m_CameraObject;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, SceneViewLogicalRenderContext> m_ContextProvider;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewLogicalContextProvider;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = m_ContextProvider;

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
        public void LogicalTransform_UsesLogicalPivotDifferenceForHiLo()
        {
            m_Target = new GameObject("Logical Render Target");
            LogicalTransform transform = m_Target.AddComponent<LogicalTransform>();
            Assert.That(transform.SetWorldLogical(
                CreatePosition("1000000000000.25","2","-4"),
                LogicalQuaternion.Identity,
                LogicalVector3.One), Is.True);

            LogicalPosition3 pivot = CreatePosition("1000000000000","0","0");
            var context = new SceneViewLogicalRenderContext(pivot, Vector3.zero, false);

            Assert.That(context.TryGetObjectRelativeHiLo(
                m_Target.transform, out Vector3 hi, out Vector3 lo, out bool guaranteed), Is.True);
            Assert.That(guaranteed, Is.True);
            Assert.That(hi.x+lo.x,Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(hi.y+lo.y,Is.EqualTo(2.0f).Within(1e-6f));
            Assert.That(hi.z+lo.z,Is.EqualTo(-4.0f).Within(1e-6f));
        }

        [Test]
        public void FloatFocus_RejectsUnsafeRendererBoundsAtLargeCoordinate()
        {
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.name = "NonLogical Far Sphere";
            m_Target.transform.position = new Vector3(8.44425e11f, 0f, 0f);
            m_Target.transform.localScale = Vector3.one * 5.6295e11f;

            Assert.That(SceneViewLogicalViewportController.TryResolveFloatFocus(
                m_Target,out Vector3 focus,out Bounds _,out bool hasBounds),Is.True);
            Assert.That(hasBounds,Is.False,
                "巨大TransformにRenderer.boundsを生成させてはいけません。");
            Assert.That(float.IsFinite(focus.x),Is.True,
                "Boundsを使えない場合も、Transformの有限なフォーカス候補は返します。");
        }

        [Test]
        public void LogicalSceneView_UsesUnityStandardCulling()
        {
            Camera camera = CreateTestCamera();
            Matrix4x4 standardCulling = camera.cullingMatrix;
            var context = new SceneViewLogicalRenderContext(
                CreatePosition(5_000_000.0f,0.0f,0.0f),Vector3.zero,false);

            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = _ => context;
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
            Assert.That(SceneViewLogicalViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Radial, System.Array.Empty<GameObject>()), Is.False);
        }

        [Test]
        public void RadialSelectionGuard_SuppressesOnlyLogicalTransformInRadialMode()
        {
            m_Target = new GameObject("Radial Selection Guard Target");
            m_Target.AddComponent<LogicalTransform>();

            Assert.That(SceneViewLogicalViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Radial, new[] { m_Target }), Is.True);
            Assert.That(SceneViewLogicalViewportController.ShouldSuppressStandardTransformTools(
                SceneViewWarpMode.Unity, new[] { m_Target }), Is.False);
        }

        [Test]
        public void LogicalLabelVisibility_HidesOutsidePhysicalSafetyLimit()
        {
            Camera camera = CreateTestCamera();
            float limit = LogicalPhysicalSafety.Limit;
            var visible = new SceneViewLogicalRenderContext(
                CreatePosition(limit*0.5f,0.0f,0.0f),Vector3.zero,false);
            var hidden = new SceneViewLogicalRenderContext(
                CreatePosition(limit*2.0f,0.0f,0.0f),Vector3.zero,false);

            Assert.That(
                RadialGlobalRenderSystem.IsLogicalLabelViewportStable(camera, in visible), Is.True,
                "物理安全域内の論理Scene ViewではTMPラベルを表示できる必要があります。");
            Assert.That(
                RadialGlobalRenderSystem.IsLogicalLabelViewportStable(camera, in hidden), Is.False,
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

        private static LogicalPosition3 CreatePosition(
            float x,float y,float z)
        {
            Assert.That(LogicalScalar.TryFromFloat(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(z,out LogicalScalar sz),Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }

        private static LogicalPosition3 CreatePosition(
            string x,string y,string z)
        {
            Assert.That(LogicalScalar.TryParse(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryParse(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryParse(z,out LogicalScalar sz),Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }
    }
}
