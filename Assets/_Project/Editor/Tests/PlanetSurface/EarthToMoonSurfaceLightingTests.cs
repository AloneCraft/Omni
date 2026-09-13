using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.PlanetSurface.Tests
{
    /// <summary>月面接近時だけ適用する照明と、Play終了時の復元契約を検証します。</summary>
    public sealed class EarthToMoonSurfaceLightingTests
    {
        private const BindingFlags StaticMethod =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceMethod =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void SurfaceWeight_IsContinuousAcrossTwoKilometreApproach()
        {
            Type type = SurfaceDetailType();
            MethodInfo method = type.GetMethod("SurfaceLightingWeight", StaticMethod);
            Assert.That(method, Is.Not.Null);
            Assert.That((float)method.Invoke(null, new object[] { 2500d }), Is.EqualTo(0));
            Assert.That((float)method.Invoke(null, new object[] { 1100d }), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That((float)method.Invoke(null, new object[] { 200d }), Is.EqualTo(1));
        }

        [Test]
        public void MoonSurfaceSunRotation_UsesTwelveDegreeLocalElevation()
        {
            Type type = SurfaceDetailType();
            MethodInfo method = type.GetMethod("MoonSurfaceSunRotation", StaticMethod);
            Assert.That(method, Is.Not.Null);
            Quaternion rotation = (Quaternion)method.Invoke(null, null);
            Vector3 toSun = -(rotation * Vector3.forward);
            float elevation = Mathf.Asin(Vector3.Dot(toSun.normalized, Vector3.back)) *
                Mathf.Rad2Deg;
            Assert.That(elevation, Is.EqualTo(12).Within(0.001f));
            Assert.That(Vector3.Dot(toSun.normalized, Vector3.right), Is.GreaterThan(0.5f));
            Assert.That(Vector3.Dot(toSun.normalized, Vector3.up), Is.GreaterThan(0.3f));
        }

        [Test]
        public void MoonLighting_DarkensAmbientAndRestoresEveryOwnedValue()
        {
            AmbientMode previousMode = RenderSettings.ambientMode;
            Color previousAmbient = RenderSettings.ambientLight;
            float previousAmbientIntensity = RenderSettings.ambientIntensity;
            int lunarLightingWeight = Shader.PropertyToID("_SurfaceLunarLightingWeight");
            float previousLunarLightingWeight = Shader.GetGlobalFloat(lunarLightingWeight);
            GameObject root = null;
            try
            {
                Color originalAmbient = new(0.18f, 0.2f, 0.23f, 1);
                Color originalSunColor = new(1, 0.94f, 0.84f, 1);
                Quaternion originalSunRotation = Quaternion.Euler(28, -40, 0);
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = originalAmbient;
                RenderSettings.ambientIntensity = 1;
                Shader.SetGlobalFloat(lunarLightingWeight, 0.37f);

                root = new GameObject("Moon lighting restore test");
                Light sun = root.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.color = originalSunColor;
                sun.intensity = 1.6f;
                sun.shadows = LightShadows.None;
                sun.shadowStrength = 0.65f;
                sun.shadowBias = 0.05f;
                sun.shadowNormalBias = 0.4f;
                sun.shadowNearPlane = 0.2f;
                sun.transform.rotation = originalSunRotation;
                Type type = SurfaceDetailType();
                Component detail = root.AddComponent(type);
                type.GetMethod("Configure", InstanceMethod).Invoke(
                    detail,
                    new object[] { null, null, null, sun });
                type.GetMethod("Start", InstanceMethod).Invoke(detail, null);

                MethodInfo apply = type.GetMethod("ApplyMoonLighting", InstanceMethod);
                Assert.That(apply, Is.Not.Null);
                apply.Invoke(detail, new object[] { 1f, originalSunRotation });
                Assert.That(RenderSettings.ambientLight.r, Is.EqualTo(0.025f).Within(1e-6));
                Assert.That(RenderSettings.ambientLight.g, Is.EqualTo(0.025f).Within(1e-6));
                Assert.That(RenderSettings.ambientLight.b, Is.EqualTo(0.025f).Within(1e-6));
                Assert.That(sun.intensity, Is.EqualTo(1.6f).Within(1e-6));
                Assert.That(sun.color.r, Is.EqualTo(1).Within(1e-6));
                Assert.That(sun.color.g, Is.EqualTo(0.985f).Within(1e-6));
                Assert.That(sun.color.b, Is.EqualTo(0.96f).Within(1e-6));
                Assert.That(
                    Shader.GetGlobalFloat(lunarLightingWeight),
                    Is.EqualTo(1).Within(1e-6));
                Assert.That(
                    Quaternion.Angle(
                        sun.transform.rotation,
                        (Quaternion)type.GetMethod("MoonSurfaceSunRotation", StaticMethod)
                            .Invoke(null, null)),
                    Is.LessThan(0.001f));
                Assert.That(sun.shadows, Is.EqualTo(LightShadows.Hard));
                Assert.That(sun.shadowStrength, Is.EqualTo(1).Within(1e-6));
                Assert.That(sun.shadowBias, Is.EqualTo(0.02f).Within(1e-6));
                Assert.That(sun.shadowNormalBias, Is.EqualTo(0.2f).Within(1e-6));
                Assert.That(sun.shadowNearPlane, Is.EqualTo(0.1f).Within(1e-6));

                // EditModeのDestroyImmediateは通常のPlay lifecycleを開始しないため、終了通知を明示します。
                type.GetMethod("OnDestroy", InstanceMethod).Invoke(detail, null);
                Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Flat));
                Assert.That(RenderSettings.ambientLight, Is.EqualTo(originalAmbient));
                Assert.That(RenderSettings.ambientIntensity, Is.EqualTo(1));
                Assert.That(
                    Shader.GetGlobalFloat(lunarLightingWeight),
                    Is.EqualTo(0.37f).Within(1e-6));
                Assert.That(sun.shadows, Is.EqualTo(LightShadows.None));
                Assert.That(sun.shadowStrength, Is.EqualTo(0.65f).Within(1e-6));
                Assert.That(sun.shadowBias, Is.EqualTo(0.05f).Within(1e-6));
                Assert.That(sun.shadowNormalBias, Is.EqualTo(0.4f).Within(1e-6));
                Assert.That(sun.shadowNearPlane, Is.EqualTo(0.2f).Within(1e-6));
                UnityEngine.Object.DestroyImmediate(root);
                root = null;
            }
            finally
            {
                if (root != null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
                RenderSettings.ambientMode = previousMode;
                RenderSettings.ambientLight = previousAmbient;
                RenderSettings.ambientIntensity = previousAmbientIntensity;
                Shader.SetGlobalFloat(lunarLightingWeight, previousLunarLightingWeight);
            }
        }

        private static Type SurfaceDetailType()
        {
            Type type = Type.GetType(
                "Omni.EarthToMoon.EarthToMoonSurfaceDetail, Assembly-CSharp");
            Assert.That(type, Is.Not.Null);
            return type;
        }
    }
}
