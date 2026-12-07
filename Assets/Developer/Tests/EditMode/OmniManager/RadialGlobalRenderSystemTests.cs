using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    public sealed class RadialGlobalRenderSystemTests{
        [TestCase(1.7777778f, Camera.GateFitMode.Horizontal)]
        [TestCase(1.3333334f, Camera.GateFitMode.Vertical)]
        public void PhysicalPerspectiveOverridePreservesLensAndUsesFarthestCorner(float aspect, Camera.GateFitMode gateFit)
        {
            var owner = new GameObject("Physical projection regression");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.usePhysicalProperties = true;
                camera.focalLength = 48.62f;
                camera.sensorSize = new Vector2(21.95f, 9.35f);
                camera.lensShift = new Vector2(0.15f, -0.11f);
                camera.gateFit = gateFit;
                camera.aspect = aspect;
                Matrix4x4 authored = camera.projectionMatrix;
                Matrix4x4 mapped = RadialGlobalRenderSystem.BuildPerspectiveProjection(camera, 0.02f, 2000f);
                for (int row = 0; row < 2; row++)
                {
                    for (int column = 0; column < 4; column++)
                    {
                        Assert.That(mapped[row, column], Is.EqualTo(authored[row, column]).Within(1e-6f));
                    }
                }
                Assert.That(mapped.m23, Is.Not.EqualTo(authored.m23));

                float expectedCos = 1f;
                for (int y = 0; y <= 1; y++)
                {
                    for (int x = 0; x <= 1; x++)
                    {
                        Ray ray = camera.ViewportPointToRay(new Vector3(x, y, 0f));
                        expectedCos = Mathf.Min(expectedCos, Vector3.Dot(camera.transform.forward, ray.direction));
                    }
                }
                Assert.That(RadialGlobalRenderSystem.TryGetPhysicalPerspectiveCosMinAngle(camera, out float actualCos), Is.True);
                Assert.That(actualCos, Is.EqualTo(expectedCos).Within(1e-6f));
                Assert.That(RadialCameraProjectionOverrides.HasAutomaticProjection(camera), Is.True);
                Assert.That(camera.usePhysicalProperties, Is.True);
                Assert.That(camera.projectionMatrix, Is.EqualTo(authored));

                float authoredNear = camera.nearClipPlane;
                float authoredFar = camera.farClipPlane;
                RadialCameraProjectionOverrides.ApplyMatrixOnly(camera, mapped);
                Assert.That(camera.nearClipPlane, Is.EqualTo(authoredNear));
                Assert.That(camera.farClipPlane, Is.EqualTo(authoredFar));
                RadialCameraProjectionOverrides.Restore(camera);
                Assert.That(camera.usePhysicalProperties, Is.True);
                Assert.That(camera.projectionMatrix, Is.EqualTo(authored));

                float shadowMappedNear = authoredNear * 1.5f;
                Matrix4x4 shadowMapped = RadialGlobalRenderSystem.BuildPerspectiveProjection(camera, shadowMappedNear, authoredFar);
                RadialCameraProjectionOverrides.ApplySynchronized(camera, shadowMappedNear, authoredFar, shadowMapped);
                Assert.That(camera.usePhysicalProperties, Is.True);
                Assert.That(camera.nearClipPlane, Is.EqualTo(shadowMappedNear));
                Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(camera, out _), Is.True);
                Assert.That(camera.usePhysicalProperties, Is.True);
                Assert.That(camera.projectionMatrix, Is.EqualTo(authored));
                RadialCameraProjectionOverrides.Restore(camera);
                Assert.That(camera.usePhysicalProperties, Is.True);
                Assert.That(camera.nearClipPlane, Is.EqualTo(authoredNear));
                Assert.That(camera.farClipPlane, Is.EqualTo(authoredFar));
                Assert.That(camera.focalLength, Is.EqualTo(48.62f));
                Assert.That(camera.sensorSize, Is.EqualTo(new Vector2(21.95f, 9.35f)));
                Assert.That(camera.lensShift, Is.EqualTo(new Vector2(0.15f, -0.11f)));
                Assert.That(camera.gateFit, Is.EqualTo(gateFit));
                camera.aspect *= 0.9f;
                Assert.That(camera.projectionMatrix, Is.Not.EqualTo(authored));

                camera.projectionMatrix = Matrix4x4.Perspective(35f, aspect, 0.3f, 400f);
                Matrix4x4 custom = camera.projectionMatrix;
                Assert.That(RadialCameraProjectionOverrides.HasAutomaticProjection(camera), Is.False);
                Assert.That(camera.projectionMatrix, Is.EqualTo(custom));
            }
            finally
            {
                RadialCameraProjectionOverrides.Restore(owner.GetComponent<Camera>());
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 非物理カメラの外部が設定した明示の投影行列は、ApplyMatrixOnly → Restore で元の行列へ戻ります。
        /// </summary>
        [Test]
        public void ApplyMatrixOnly_NonPhysicalCustomProjection_IsRestoredByRestore()
        {
            var owner = new GameObject("Non-physical custom projection regression");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                Assert.That(camera.usePhysicalProperties, Is.False);
                camera.projectionMatrix = Matrix4x4.Perspective(35f, 1.6f, 0.3f, 400f);
                Matrix4x4 custom = camera.projectionMatrix;
                Assert.That(RadialCameraProjectionOverrides.HasAutomaticProjection(camera), Is.False);

                Matrix4x4 mapped = Matrix4x4.Perspective(60f, 1.6f, 0.02f, 2000f);
                RadialCameraProjectionOverrides.ApplyMatrixOnly(camera, mapped);
                Assert.That(camera.projectionMatrix, Is.EqualTo(mapped));
                RadialCameraProjectionOverrides.Restore(camera);

                Assert.That(camera.projectionMatrix, Is.EqualTo(custom),
                    "外部の明示投影は正本です。Restore で自動投影へ捨ててはいけません。");
            }
            finally
            {
                RadialCameraProjectionOverrides.Restore(owner.GetComponent<Camera>());
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>自動投影の非物理カメラは、Restore 後も自動投影（aspect に追従）のままです。</summary>
        [Test]
        public void ApplyMatrixOnly_NonPhysicalAutomaticProjection_StaysAutomaticAfterRestore()
        {
            var owner = new GameObject("Non-physical automatic projection regression");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.aspect = 1.6f;
                RadialCameraProjectionOverrides.ApplyMatrixOnly(
                    camera, Matrix4x4.Perspective(60f, 1.6f, 0.02f, 2000f));
                RadialCameraProjectionOverrides.Restore(camera);

                Assert.That(RadialCameraProjectionOverrides.HasAutomaticProjection(camera), Is.True);
                Matrix4x4 before = camera.projectionMatrix;
                camera.aspect = 1.0f;
                Assert.That(camera.projectionMatrix, Is.Not.EqualTo(before),
                    "自動投影は aspect の変更に追従します。");
            }
            finally
            {
                RadialCameraProjectionOverrides.Restore(owner.GetComponent<Camera>());
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ResolveIncludeUnwarpedCullingVolume_DirectionalShadowState(){
            Light[] previousLights=Object.FindObjectsByType<Light>();
            var previousShadows=new LightShadows[previousLights.Length];
            for(int index=0;index<previousLights.Length;index++){
                previousShadows[index]=previousLights[index].shadows;
                previousLights[index].shadows=LightShadows.None;
            }
            var lightObject=new GameObject("Directional physical culling bounds regression");
            Light light=lightObject.AddComponent<Light>();
            try{
                {
                    // 太陽の影も物理位置のcasterをカリング対象へ含めます。
                    light.type=LightType.Directional;
                    light.shadows=LightShadows.Hard;
                    RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                    Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false,null),Is.True);
                    Assert.That(RadialGlobalRenderSystem.HasShadowedAdditionalLightForBounds(),Is.False,
                        "Directional lights must not acquire additional-light presentation placeholders.");
                }
                {
                    // 同じフレームで影を無効にし、古い判定を使わないことを確認します。
                    light.shadows=LightShadows.None;
                    RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                    Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false,null),Is.False);
                    Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(true,null),Is.True);
                }
                {
                    // 無効なLightは影を要求しません。
                    light.shadows=LightShadows.Hard;
                    light.enabled=false;
                    RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                    Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false,null),Is.False);
                }
                {
                    // 追加ライトの既存判定を維持します。
                    light.enabled=true;
                    foreach(LightType type in new[]{LightType.Spot,LightType.Point}){
                        light.type=type;
                        RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                        Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false,null),Is.True);
                        Assert.That(RadialGlobalRenderSystem.HasShadowedAdditionalLightForBounds(),Is.True);
                    }
                }
            }finally{
                Object.DestroyImmediate(lightObject);
                for(int index=0;index<previousLights.Length;index++){
                    if(previousLights[index]!=null){
                        previousLights[index].shadows=previousShadows[index];
                    }
                }
                RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
            }
        }
    }
}
