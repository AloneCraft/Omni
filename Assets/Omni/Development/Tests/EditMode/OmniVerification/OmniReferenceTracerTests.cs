using System.Collections.Generic;
using NUnit.Framework;
using Omni.Verification.Reference;
using UnityEngine;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 正解の見本(CPU の double で描く絵)が、遠い場所・とても長い物でも正確であることを確かめます。GPU は使いません。
    /// </summary>
    public sealed class OmniReferenceTracerTests
    {
        private readonly List<GameObject> m_Objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in m_Objects)
                if (go != null) Object.DestroyImmediate(go);
            m_Objects.Clear();
        }

        private static L.Scalar S(double value)
        {
            Assert.That(L.Scalar.TryFromDouble(value, out L.Scalar scalar), Is.True, value.ToString("R"));
            return scalar;
        }

        private static L.Vector3 V(double x, double y, double z) => new L.Vector3(S(x), S(y), S(z));

        private static L.Quaternion Q(Quaternion q)
        {
            Assert.That(L.Quaternion.TryFromFloat4(q.x, q.y, q.z, q.w, out L.Quaternion result), Is.True);
            return result;
        }

        private LogicalTransform Logical(string name, Transform parent)
        {
            var go = new GameObject(name);
            if (parent == null) m_Objects.Add(go);
            else go.transform.SetParent(parent, false);
            return go.AddComponent<LogicalTransform>();
        }

        /// <summary>原点から <paramref name="frameDistance"/> m の枠に、Camera と、長さ <paramref name="length"/> m の 30° 傾けた柱を置く。</summary>
        private (Camera Camera, Transform Frame) TiltedPillar(double frameDistance, double length, double cameraZ)
        {
            LogicalTransform root = Logical("Reference Test Root", null);
            LogicalTransform frame = Logical("Frame", root.transform);
            frame.LocalPosition = V(frameDistance, 0, 0);
            LogicalTransform pivot = Logical("Pivot", frame.transform);
            pivot.LocalPosition = V(0, 1.7, 30);
            pivot.LocalRotation = Q(Quaternion.Euler(30f, 0f, 0f));
            LogicalTransform pillar = Logical("Pillar", pivot.transform);
            pillar.LocalPosition = V(0, -length * 0.25, 0);
            pillar.LocalScale = V(0.8, length, 0.8);
            pillar.gameObject.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            pillar.gameObject.AddComponent<MeshRenderer>();
            LogicalTransform eye = Logical("Camera", frame.transform);
            eye.LocalPosition = V(0, 1.7, cameraZ);
            Camera camera = eye.gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.03f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            return (camera, frame.transform);
        }

        private static OmniReferenceTracer.Image Draw(Camera camera, Transform frame) =>
            OmniReferenceTracer.Render(OmniReferenceScene.Capture(camera, frame, 16f / 9f), 96, 54, parallel: false);

        private static int Differing(OmniReferenceTracer.Image a, OmniReferenceTracer.Image b)
        {
            int count = 0;
            for (int i = 0; i < a.Pixels.Length; i += 4)
            {
                int d = Mathf.Max(Mathf.Abs(a.Pixels[i] - b.Pixels[i]), Mathf.Max(Mathf.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]),
                    Mathf.Abs(a.Pixels[i + 2] - b.Pixels[i + 2])));
                if (d > 2) count++;
            }
            return count;
        }

        [Test]
        public void DistanceToAFacingPlaneIsExact()
        {
            (Camera camera, Transform frame) = TiltedPillar(0, 10, 26);
            var scene = OmniReferenceScene.Capture(camera, frame, 16f / 9f);
            // Camera(z = 26)から +Z へ。柱の手前の面は、柱の中心(z = 30)から太さの半分(0.4 m)だけ手前で、30° 傾いている。
            // 目の高さ(1.7 m)は柱の軸の点そのものなので、面までの水平の距離は 4 − 0.4 / cos30°。
            Assert.That(OmniReferenceTracer.TryTrace(scene, scene.Camera.Position, new D3(0, 0, 1), out double t, out _), Is.True);
            // 傾きは、柱に設定した四元数(float から作った値)そのものの角度で測る。
            Quaternion tilt = Quaternion.Euler(30f, 0f, 0f);
            double angle = 2.0 * System.Math.Atan2(tilt.x, tilt.w);
            Assert.That(t, Is.EqualTo(4.0 - 0.4 / System.Math.Cos(angle)).Within(1e-12));
        }

        [Test]
        public void VeryLongTiltedPillarNearTheCameraLooksLikeAShortOne()
        {
            // 4 m の近さでは、長さ 10¹⁸ m の柱も 10⁴ m の柱も、見えている部分は同じ形(端は画面の外)。
            (Camera longCamera, Transform longFrame) = TiltedPillar(3.2e8, 1e18, 26);
            (Camera shortCamera, Transform shortFrame) = TiltedPillar(3.2e8, 1e4, 26);
            OmniReferenceTracer.Image longImage = Draw(longCamera, longFrame);
            OmniReferenceTracer.Image shortImage = Draw(shortCamera, shortFrame);
            Assert.That(shortImage.HitPixels, Is.GreaterThan(96 * 54 / 10), "the pillar must actually be drawn");
            Assert.That(longImage.HitPixels, Is.EqualTo(shortImage.HitPixels));
            Assert.That(Differing(longImage, shortImage), Is.LessThanOrEqualTo(2));
        }

        [Test]
        public void FarFrameGivesTheSameImageAsTheOrigin()
        {
            (Camera nearCamera, Transform nearFrame) = TiltedPillar(0, 1e9, 14);
            (Camera farCamera, Transform farFrame) = TiltedPillar(3.2e8, 1e9, 14);
            OmniReferenceTracer.Image nearImage = Draw(nearCamera, nearFrame);
            OmniReferenceTracer.Image farImage = Draw(farCamera, farFrame);
            Assert.That(nearImage.HitPixels, Is.GreaterThan(0));
            Assert.That(Differing(nearImage, farImage), Is.EqualTo(0));
        }

        [Test]
        public void LogicalRotationConvertsToDoubleExactly()
        {
            Quaternion source = Quaternion.Euler(30f, 0f, 0f);
            L.Quaternion logical = Q(source);
            Assert.That(logical.X.TryToDouble(out double x), Is.True);
            Assert.That(logical.W.TryToDouble(out double w), Is.True);
            Assert.That(x, Is.EqualTo((double)source.x));
            Assert.That(w, Is.EqualTo((double)source.w));
        }
    }
}
