using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Scene View高精度相対座標と比較局所Originの回帰テストです。
    /// CameraCombinationVerificationで遠方カメラを同時に扱う際の、グローバルOrigin汚染を防ぎます。
    /// </summary>
    public sealed class SceneViewLogicalRenderContextTests
    {
        private GameObject m_Target;
        private GameObject m_FocusObject;

        [TearDown]
        public void TearDown()
        {
            ComparisonLocalOriginRegistry.DeactivateAll();
            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_FocusObject != null)
            {
                Object.DestroyImmediate(m_FocusObject);
            }
        }

        [Test]
        public void LogicalTransform_UsesExactPivotDifferenceForHiLo()
        {
            m_Target = new GameObject("Logical Render Target");
            LogicalTransform transform = m_Target.AddComponent<LogicalTransform>();
            Assert.That(transform.SetWorldLogical(
                new double3(1_000_000_000_000.25, 2.0, -4.0), quaternion.identity, 1.0), Is.True);

            LogicalPosition3 pivot = CreatePosition(1_000_000_000_000.0, 0.0, 0.0);
            var context = new SceneViewLogicalRenderContext(pivot, Vector3.zero, false);

            Assert.That(context.TryGetObjectRelativeHiLo(
                m_Target.transform, out Vector3 hi, out Vector3 lo, out bool guaranteed), Is.True);
            Assert.That(guaranteed, Is.True);
            Assert.That((double)hi.x + lo.x, Is.EqualTo(0.25).Within(1e-6));
            Assert.That((double)hi.y + lo.y, Is.EqualTo(2.0).Within(1e-6));
            Assert.That((double)hi.z + lo.z, Is.EqualTo(-4.0).Within(1e-6));
        }

        [Test]
        public void FloatFocus_UsesRendererBoundsCenterAtLargeCoordinate()
        {
            m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_Target.name = "NonLogical Far Sphere";
            m_Target.transform.position = new Vector3(8.44425e11f, 0f, 0f);
            m_Target.transform.localScale = Vector3.one * 5.6295e11f;

            Assert.That(SceneViewLogicalViewportController.TryResolveFloatFocus(
                m_Target, out Vector3 focus, out Bounds bounds, out bool hasBounds), Is.True);
            Assert.That(hasBounds, Is.True);
            Assert.That(float.IsNaN(focus.x) || float.IsInfinity(focus.x), Is.False);
            Assert.That(focus.x, Is.EqualTo(bounds.center.x));
            Assert.That(focus.x, Is.Not.EqualTo(0f));
        }

        [Test]
        public void ComparisonLocalOrigin_LogicalFocusDoesNotMoveGlobalOrigin()
        {
            double3 originBefore = LogicalFloatOrigin.Origin;
            m_FocusObject = new GameObject("Comparison Logical Focus");
            m_FocusObject.SetActive(false);
            LogicalTransform logicalTransform = m_FocusObject.AddComponent<LogicalTransform>();
            LogicalOriginFocus focus = m_FocusObject.AddComponent<LogicalOriginFocus>();

            ComparisonLocalOriginRegistry.Activate(focus);
            m_FocusObject.SetActive(true);
            Assert.That(logicalTransform.SetWorldLogical(
                new double3(5_000_000.0, 0.0, 0.0), quaternion.identity, 1.0), Is.True);
            focus.RebaseNow();

            Assert.That(LogicalFloatOrigin.Origin, Is.EqualTo(originBefore));
            Assert.That(ComparisonLocalOriginRegistry.TryUpdate(
                focus, new double3(5_000_000.0, 0.0, 0.0)), Is.True);
            Assert.That(ComparisonLocalOriginRegistry.TryGet(focus, out double3 localOrigin), Is.True);
            Assert.That(localOrigin.x, Is.EqualTo(5_000_000.0).Within(1e-6));
        }

        private static LogicalPosition3 CreatePosition(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }
    }
}
