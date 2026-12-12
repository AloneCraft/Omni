using System.Collections.Generic;
using NUnit.Framework;

using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 写像して描く Camera の far に、Point／Spot の照らす範囲を含めることを確かめます(LIGHT-FAR-001)。
    /// Unity は far より遠い光を捨てるので、含めないと物理の距離で far より遠い光が照らしません。
    /// </summary>
    public sealed class RadialPositionalLightFarTests
    {
        private readonly List<GameObject> m_Objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in m_Objects)
                if (go != null) Object.DestroyImmediate(go);
            m_Objects.Clear();
        }

        private Camera CreateCamera()
        {
            var go = new GameObject("Positional Light Far Test Camera");
            m_Objects.Add(go);
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            return camera;
        }

        private Light CreateLight(LightType type, Vector3 position, float range)
        {
            var go = new GameObject("Positional Light Far Test Light");
            m_Objects.Add(go);
            go.transform.position = position;
            Light light = go.AddComponent<Light>();
            light.type = type;
            light.range = range;
            return light;
        }

        [Test]
        public void FarIncludesTheFarSideOfALightInFront()
        {
            Camera camera = CreateCamera();
            Light light = CreateLight(LightType.Point, new Vector3(0f, 30f, 5000f), 400f);

            Assert.That(RadialGlobalRenderSystem.TryGetPositionalLightFarRequirement(camera, new[] { light }, out float far), Is.True);
            Assert.That(far, Is.GreaterThanOrEqualTo(5400f));
        }

        [Test]
        public void LightsBehindTheCameraOrCulledByMaskDoNotWidenFar()
        {
            Camera camera = CreateCamera();
            camera.cullingMask = 1 << 3;
            Light behind = CreateLight(LightType.Spot, new Vector3(0f, 0f, -5000f), 400f);
            Light otherLayer = CreateLight(LightType.Point, new Vector3(0f, 0f, 5000f), 400f);
            otherLayer.cullingMask = 1 << 4;
            Light directional = CreateLight(LightType.Directional, new Vector3(0f, 0f, 5000f), 400f);

            Assert.That(RadialGlobalRenderSystem.TryGetPositionalLightFarRequirement(camera, new[] { behind, otherLayer, directional }, out _),
                Is.False);
        }

        private ReflectionProbe CreateReflectionProbe(Vector3 position, Vector3 size)
        {
            var go = new GameObject("Reflection Probe Far Test");
            m_Objects.Add(go);
            go.transform.position = position;
            var probe = go.AddComponent<ReflectionProbe>();
            probe.size = size;
            return probe;
        }

        [Test]
        public void ReflectionFarIncludesTheVisibleInfluenceBoxUpToTheAuthoredFar()
        {
            Camera camera = CreateCamera();
            camera.farClipPlane = 1500f;
            ReflectionProbe probe = CreateReflectionProbe(new Vector3(0f, 0f, 250f), new Vector3(40f, 20f, 100f));

            Assert.That(RadialGlobalRenderSystem.ResolveReflectionProbeFar(camera, 95f, new[] { probe }),
                Is.GreaterThanOrEqualTo(300f));

            camera.farClipPlane = 275f;
            Assert.That(RadialGlobalRenderSystem.ResolveReflectionProbeFar(camera, 95f, new[] { probe }),
                Is.EqualTo(275f));
        }

        [Test]
        public void DisabledAndOutOfViewReflectionProbesDoNotExtendFar()
        {
            Camera camera = CreateCamera();
            camera.farClipPlane = 1500f;
            camera.aspect = 1f;
            Vector3 size = Vector3.one * 50f;
            ReflectionProbe behind = CreateReflectionProbe(new Vector3(0f, 0f, -250f), size);
            ReflectionProbe offscreen = CreateReflectionProbe(new Vector3(800f, 0f, 250f), size);
            ReflectionProbe beyondFar = CreateReflectionProbe(new Vector3(0f, 0f, 1600f), size);
            ReflectionProbe disabled = CreateReflectionProbe(new Vector3(0f, 0f, 250f), size);
            disabled.enabled = false;

            Assert.That(RadialGlobalRenderSystem.ResolveReflectionProbeFar(
                camera, 95f, new[] { behind, offscreen, beyondFar, disabled }), Is.EqualTo(95f));
        }

        [Test]
        public void ReflectionProbeIntersectingTheShortenedFrustumDoesNotExtendFar()
        {
            Camera camera = CreateCamera();
            camera.farClipPlane = 500f;
            ReflectionProbe probe = CreateReflectionProbe(new Vector3(0f, 0f, 120f), new Vector3(40f, 20f, 100f));

            Assert.That(RadialGlobalRenderSystem.ResolveReflectionProbeFar(camera, 95f, new[] { probe }),
                Is.EqualTo(95f));
        }
    }
}
