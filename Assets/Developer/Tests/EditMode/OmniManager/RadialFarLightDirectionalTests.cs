using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// far を広げても届かないほど遠い Point／Spot(恒星など)を、描く間だけ平行光として見せ、描き終わったら戻すことを確かめます
    /// (<see cref="RadialLightPresentation"/>、LIGHT-FAR-001)。
    /// </summary>
    public sealed class RadialFarLightDirectionalTests
    {
        private readonly List<GameObject> m_Objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            RadialLightPresentation.ClearAll();
            foreach (GameObject go in m_Objects)
                if (go != null) Object.DestroyImmediate(go);
            m_Objects.Clear();
        }

        private Camera CreateRadialCamera()
        {
            var go = new GameObject("Far Light Directional Test Camera");
            m_Objects.Add(go);
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = 0.03f;
            go.AddComponent<RadialCamera>();
            return camera;
        }

        private Light CreatePoint(Vector3 position, float range, float intensity)
        {
            var go = new GameObject("Far Light Directional Test Light");
            m_Objects.Add(go);
            go.transform.position = position;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = range;
            light.intensity = intensity;
            return light;
        }

        [Test]
        public void StarDistanceLightIsShownAsDirectionalWhileRenderingAndRestoredAfterwards()
        {
            Camera camera = CreateRadialCamera();
            Light star = CreatePoint(new Vector3(0f, 0f, 1e11f), 2e11f, 1e22f);
            Quaternion rotation = star.transform.rotation;

            RadialLightPresentation.Prepare(camera, new[] { star });

            Assert.That(star.type, Is.EqualTo(LightType.Directional));
            // 光から Camera への向き(-Z)。強さは URP の点光源の減衰 1/d² × なめらかな端((1 - (d/range)⁴)²)。
            Assert.That(Vector3.Dot(star.transform.forward, Vector3.back), Is.GreaterThan(0.9999f));
            double smooth = 1.0 - System.Math.Pow(0.5, 4);
            Assert.That(star.intensity, Is.EqualTo((float)(smooth * smooth)).Within(1e-3f));

            RadialLightPresentation.ReleaseAll();

            Assert.That(star.type, Is.EqualTo(LightType.Point));
            Assert.That(star.intensity, Is.EqualTo(1e22f));
            Assert.That(star.transform.rotation, Is.EqualTo(rotation));
        }

        [Test]
        public void NearLightsAndLightsThatDoNotReachTheCameraStayPointLights()
        {
            Camera camera = CreateRadialCamera();
            Light near = CreatePoint(new Vector3(0f, 0f, 5000f), 400f, 1e5f);
            Light outOfRange = CreatePoint(new Vector3(0f, 0f, 1e11f), 1e6f, 1e22f);

            RadialLightPresentation.Prepare(camera, new[] { near, outOfRange });

            Assert.That(near.type, Is.EqualTo(LightType.Point), "lights within the reachable far stay point lights");
            Assert.That(outOfRange.type, Is.EqualTo(LightType.Point), "lights whose range does not reach the camera are not converted");
        }
    }
}
