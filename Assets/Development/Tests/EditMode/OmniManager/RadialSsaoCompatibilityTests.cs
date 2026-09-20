using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Radial Cameraと通常URP SSAOを誤って同じRendererで有効化しない契約です。</summary>
    [TestFixture]
    public sealed class RadialSsaoCompatibilityTests
    {
        private const string RadialRendererPath =
            "Assets/Omni/Verification/Settings/PC_High_Renderer.asset";
        private const string ScreenRendererPath =
            "Assets/Settings/PC/PC_High_ScreenRenderer.asset";

        [Test]
        public void ProductRadialRenderer_SsaoはFailClosedする()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            Assert.That(renderer, Is.Not.Null, RadialRendererPath);
            ScriptableRendererFeature ssao = renderer.rendererFeatures.Single(
                feature => feature != null &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion");

            Assert.That(
                ssao.isActive,
                Is.False,
                "通常URP SSAOはpost-warp depthを物理depthとして扱い、" +
                "octaveStepが小さいRadial Cameraを過剰遮蔽するためです。");
        }

        [Test]
        public void ScreenCameraRenderer_Ssaoを維持する()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(ScreenRendererPath);
            Assert.That(renderer, Is.Not.Null, ScreenRendererPath);
            ScriptableRendererFeature ssao = renderer.rendererFeatures.Single(
                feature => feature != null &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion");

            Assert.That(ssao.isActive, Is.True);
        }
    }
}