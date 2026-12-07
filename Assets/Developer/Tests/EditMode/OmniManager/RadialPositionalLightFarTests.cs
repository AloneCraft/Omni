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
    }
}
