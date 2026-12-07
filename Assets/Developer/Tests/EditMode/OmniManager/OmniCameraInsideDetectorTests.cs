using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Manager;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// カメラが物の内側にあることを判定できるかを確かめます（<see cref="OmniCameraInsideDetector"/>）。
    /// 2026-11-24、Moonの保存されたカメラが月の中心にあり、Game ViewにもScene Viewにも何も写らなかったのに、
    /// 知らせが何も出なかった。
    /// </summary>
    public sealed class OmniCameraInsideDetectorTests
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

        [Test]
        public void TheLocalPointIsSolvedWithoutOverflowAtCosmicScale()
        {
            // 大きさ 2E+23 の物の中で、目が局所座標 (0.25, 0, 0) にある。
            float3x3 basis = float3x3.Scale(2.0e23f);
            Assert.That(OmniCameraInsideDetector.TrySolve(basis, new float3(5.0e22f, 0.0f, 0.0f), out float3 local, out bool mirrored), Is.True);
            Assert.AreEqual(0.25f, local.x, 1.0e-5f);
            Assert.That(mirrored, Is.False);
            Assert.That(OmniCameraInsideDetector.TrySolve(float3x3.Scale(new float3(-1.0f, 1.0f, 1.0f)), float3.zero, out _, out mirrored), Is.True);
            Assert.That(mirrored, Is.True, "a negative scale swaps the faces");
        }

        [Test]
        public void TheInscribedEllipsoidExcludesBoxCornersAndFlatMeshes()
        {
            var cube = new Bounds(Vector3.zero, Vector3.one);
            Assert.That(OmniCameraInsideDetector.IsInsideInscribedEllipsoid(float3.zero, cube), Is.True);
            Assert.That(OmniCameraInsideDetector.IsInsideInscribedEllipsoid(new float3(0.45f, 0.45f, 0.45f), cube), Is.False, "near a corner");
            Assert.That(OmniCameraInsideDetector.IsInsideInscribedEllipsoid(float3.zero, new Bounds(Vector3.zero, new Vector3(1.0f, 0.0f, 1.0f))), Is.False, "a flat mesh has no inside");
        }

        [Test]
        public void ACameraAtTheCenterOfASphereIsInsideAndOutsideIsNot()
        {
            Camera camera = CreateCamera(0.0);
            MeshRenderer sphere = CreateSphere(1.0e6);
            var renderers = new[] { sphere };
            Assert.That(OmniCameraInsideDetector.TryFindFor(camera, new MonoBehaviour[0], renderers, out OmniCameraInsideDetector.Finding finding), Is.True);
            Assert.That(finding.Enclosing, Is.SameAs(sphere));

            SetPosition(camera.transform, 3.0e6);
            Assert.That(OmniCameraInsideDetector.TryFindFor(camera, new MonoBehaviour[0], renderers, out _), Is.False);
        }

        [Test]
        public void ACameraInsideAGalaxySizedSphereIsFound()
        {
            Camera camera = CreateCamera(1.0e22);
            MeshRenderer galaxy = CreateSphere(1.0e23);
            Assert.That(OmniCameraInsideDetector.TryFindFor(camera, new MonoBehaviour[0], new[] { galaxy }, out _), Is.True);
        }

        [Test]
        public void AMaterialMeantToBeSeenFromInsideIsNotReported()
        {
            Camera camera = CreateCamera(0.0);
            MeshRenderer dome = CreateSphere(10.0);
            var material = new Material(dome.sharedMaterial);
            material.SetFloat("_Cull", 1.0f); // 表面を省く = 内側から見る
            dome.sharedMaterial = material;
            try
            {
                Assert.That(OmniCameraInsideDetector.TryFindFor(camera, new MonoBehaviour[0], new[] { dome }, out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void ACameraInsideASolidVolumeLikeAPlanetIsFound()
        {
            Camera camera = CreateCamera(0.0);
            var planet = new GameObject("Planet test") { hideFlags = HideFlags.HideAndDontSave };
            m_Created.Add(planet);
            Omni.Logical.Transform.AddTo(planet);
            var solid = new SolidSphere(1.7e6f);
            Assert.That(Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose eye), Is.True);
            Assert.That(OmniCameraInsideDetector.IsInsideSolid(planet.transform, solid, in eye.Position, out _), Is.True);

            SetPosition(camera.transform, 5.0e6);
            Assert.That(Omni.Logical.RenderPose.TryResolve(camera.transform, out eye), Is.True);
            Assert.That(OmniCameraInsideDetector.IsInsideSolid(planet.transform, solid, in eye.Position, out _), Is.False);
        }

        // 惑星の地表のように、Rendererを持たない中身の詰まった物(確実に内側の球を返す)。
        private sealed class SolidSphere : Omni.Logical.ISolidVolumeSource
        {
            private readonly float m_Radius;

            public SolidSphere(float radius) => m_Radius = radius;

            public bool TryGetSolidLocalSphere(out Vector3 center, out float innerRadius)
            {
                center = Vector3.zero;
                innerRadius = m_Radius;
                return true;
            }
        }

        private Camera CreateCamera(double x)
        {
            var owner = new GameObject("Camera inside test") { hideFlags = HideFlags.HideAndDontSave };
            m_Created.Add(owner);
            Camera camera = owner.AddComponent<Camera>();
            camera.enabled = false;
            Omni.Logical.Transform.AddTo(owner);
            SetPosition(owner.transform, x);
            return camera;
        }

        private MeshRenderer CreateSphere(double radius)
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.hideFlags = HideFlags.HideAndDontSave;
            m_Created.Add(sphere);
            Object.DestroyImmediate(sphere.GetComponent<Collider>());
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(sphere);
            logical.LocalScale = Vector(2.0 * radius, 2.0 * radius, 2.0 * radius);
            logical.SyncUnityTransform();
            return sphere.GetComponent<MeshRenderer>();
        }

        private static void SetPosition(UnityEngine.Transform transform, double x)
        {
            Omni.Logical.Transform logical = transform.GetComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector(x, 0.0, 0.0);
            logical.SyncUnityTransform();
        }

        private static Omni.Logical.Vector3 Vector(double x, double y, double z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x, out Omni.Logical.Scalar lx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y, out Omni.Logical.Scalar ly), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(z, out Omni.Logical.Scalar lz), Is.True);
            return new Omni.Logical.Vector3(in lx, in ly, in lz);
        }
    }
}
