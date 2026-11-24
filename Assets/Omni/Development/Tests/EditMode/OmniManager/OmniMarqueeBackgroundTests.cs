using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 矩形選択から除く「背景」(目が内側にある物)の判定の試験です。
    /// 2026-11-24、CosmicHierarchy で、変形後が集まる点を囲むたびに、宇宙全体の球などの背景が一緒に選ばれた。
    /// 外接球で判定すると、目が球の中にあっても物の外にある大きく平たい物(床・地形)まで背景になるので、
    /// 箱に内接する楕円体で判定する。
    /// </summary>
    public sealed class OmniMarqueeBackgroundTests
    {
        private readonly List<GameObject> m_Created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject created in m_Created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            m_Created.Clear();
        }

        private Renderer Create(PrimitiveType type, double sx, double sy, double sz)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.hideFlags = HideFlags.HideAndDontSave;
            m_Created.Add(go);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(go);
            logical.LocalScale = Vector(sx, sy, sz);
            logical.SyncUnityTransform();
            return go.GetComponent<Renderer>();
        }

        // 目の位置: Logical Transform を持つ物を置き、その姿勢の位置を読む(既存の試験と同じやり方)。
        private Omni.Logical.Position3 Eye(double x, double y, double z)
        {
            var go = new GameObject("Marquee background eye") { hideFlags = HideFlags.HideAndDontSave };
            m_Created.Add(go);
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(go);
            logical.LocalPosition = Vector(x, y, z);
            logical.SyncUnityTransform();
            Assert.That(Omni.Logical.RenderPose.TryResolve(go.transform, out Omni.Logical.RenderPose pose), Is.True);
            return pose.Position;
        }

        private static Omni.Logical.Vector3 Vector(double x, double y, double z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x, out Omni.Logical.Scalar lx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y, out Omni.Logical.Scalar ly), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(z, out Omni.Logical.Scalar lz), Is.True);
            return new Omni.Logical.Vector3(in lx, in ly, in lz);
        }

        [Test]
        public void TheEyeInsideAGalaxySizedSphereIsABackground()
        {
            Renderer galaxy = Create(PrimitiveType.Sphere, 2.0e21, 2.0e21, 2.0e21);
            Omni.Logical.Position3 inside = Eye(1.0e20, 0.0, 0.0);
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.IsEyeInsideEnclosingShape(galaxy, in inside), Is.True);
            Omni.Logical.Position3 outside = Eye(3.0e21, 0.0, 0.0);
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.IsEyeInsideEnclosingShape(galaxy, in outside), Is.False);
        }

        [Test]
        public void ALargeFlatFloorIsNotABackgroundEvenWhenTheEyeIsInsideItsBoundingSphere()
        {
            // 床: 幅 1 km の平たい物。目は床の 2 m 上にある(外接球の内側だが、物の外)。
            Renderer floor = Create(PrimitiveType.Cube, 1000.0, 0.1, 1000.0);
            Omni.Logical.Position3 above = Eye(0.0, 2.0, 0.0);
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.IsEyeInsideEnclosingShape(floor, in above), Is.False);
        }

        [Test]
        public void ARoomSizedBoxAroundTheEyeIsABackground()
        {
            Renderer room = Create(PrimitiveType.Cube, 20.0, 20.0, 20.0);
            Omni.Logical.Position3 center = Eye(1.0, 1.0, 1.0);
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.IsEyeInsideEnclosingShape(room, in center), Is.True);
        }
    }
}
