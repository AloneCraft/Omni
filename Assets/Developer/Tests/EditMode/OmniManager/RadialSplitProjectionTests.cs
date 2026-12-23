using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests{
    public sealed class RadialSplitProjectionTests{
        private readonly List<Camera> m_Cameras=new();

        [TearDown]
        public void TearDown(){
            foreach(var camera in m_Cameras){
                RadialCameraProjectionOverrides.Restore(camera);
                Object.DestroyImmediate(camera.gameObject);
            }
            m_Cameras.Clear();
        }

        private Camera CreateCamera(float near=0.3f,float far=1000f){
            var owner=new GameObject("Split projection contract"){
                hideFlags=HideFlags.HideAndDontSave
            };
            var camera=owner.AddComponent<Camera>();
            camera.enabled=false;
            camera.aspect=16f/9f;
            camera.fieldOfView=60f;
            camera.nearClipPlane=near;
            camera.farClipPlane=far;
            m_Cameras.Add(camera);
            return camera;
        }

        private static void ApplyMapped(Camera camera,float near){
            float far=camera.farClipPlane;
            RadialCameraProjectionOverrides.ApplySynchronized(camera,near,far,
                Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,near,far));
        }

        [Test]
        public void AutomaticProjection_PreservesMappedDepthAndRestoresAuthoredCamera(){
            var camera=CreateCamera();
            var authored=camera.projectionMatrix;
            ApplyMapped(camera,0.3556155264f);
            var mappedGpu=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.True);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(packet,Is.EqualTo(new Vector4(1,1,mappedGpu.m22,mappedGpu.m23)));
            Assert.That(RadialCameraProjectionOverrides.GetAuthoredNearClip(camera),Is.EqualTo(0.3f));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.farClipPlane,Is.EqualTo(1000f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
        }

        [Test]
        public void AutomaticProjection_EqualFar_RoundedMatrixStillContainsMappedFrustum(){
            var camera=CreateCamera(0.3f,180f);
            camera.aspect=1f;
            camera.fieldOfView=2f*Mathf.Atan(2.5f/100f)*Mathf.Rad2Deg;
            var authored=camera.projectionMatrix;
            ApplyMapped(camera,0.3784828f);

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.True);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(packet.x,Is.EqualTo(1f));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.farClipPlane,Is.EqualTo(180f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
        }

        [TestCase(50f,98.09f,50f,50f)]
        [TestCase(3000f,3500f,50f,3500f)]
        [TestCase(50f,98.09f,60f,98.09f)]
        public void DirectionalShadowFar_RespectsShadowRangeAndRestoresCamera(
            float authoredFar,float mappedFar,float shadowDistance,float expectedFar){
            var camera=CreateCamera(0.1f,authoredFar);
            camera.cullingMask=0;
            var authored=camera.projectionMatrix;
            var authoredCulling=camera.cullingMatrix;
            RadialCameraProjectionOverrides.ApplySynchronized(camera,0.2f,mappedFar,
                Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,0.2f,mappedFar));
            var mappedGpu=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);
            camera.nearClipPlane=0.1f;
            var mappedCulling=camera.cullingMatrix;
            camera.nearClipPlane=0.2f;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet,shadowDistance),Is.True);
            Assert.That(camera.farClipPlane,Is.EqualTo(expectedFar));
            Assert.That(camera.cullingMatrix,Is.EqualTo(mappedCulling));
            Assert.That(packet,Is.EqualTo(new Vector4(1,1,mappedGpu.m22,mappedGpu.m23)));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.farClipPlane,Is.EqualTo(authoredFar));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix,Is.EqualTo(authoredCulling));
        }

        [Test]
        public void DirectionalShadowFar_PreservesExternalCulling(){
            var camera=CreateCamera(0.1f,50f);
            var externalCulling=camera.cullingMatrix;
            externalCulling.m03+=1f;
            camera.cullingMatrix=externalCulling;
            RadialCameraProjectionOverrides.ApplySynchronized(camera,0.2f,98.09f,
                Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,0.2f,98.09f));

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out _,50f),Is.True);
            Assert.That(camera.farClipPlane,Is.EqualTo(98.09f));
            Assert.That(RadialCameraProjectionOverrides.TryUseAuthoredCullingForNativeTerrain(camera), Is.False);
            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.cullingMatrix,Is.EqualTo(externalCulling));
        }

        [TestCase(RenderingMode.Forward, 10f)]
        [TestCase(RenderingMode.ForwardPlus, 99.75f)]
        public void DirectionalShadowFar_UsesAuthoredLimitInForwardButPreservesForwardPlusLightRange(
            RenderingMode mode, float expectedFar)
        {
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.renderingMode = mode;
            var pipeline = UniversalRenderPipelineAsset.Create(renderer);
            var previous = QualitySettings.renderPipeline;
            var camera = CreateCamera(0.3f, 10f);
            camera.cullingMask = 1 << 29;
            var owner = new GameObject("Point light within the expanded culling volume");
            try
            {
                QualitySettings.renderPipeline = pipeline;
                var light = owner.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 10f;
                light.cullingMask = camera.cullingMask;
                owner.transform.position = camera.transform.position + camera.transform.forward * 20f;
                RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();

                RadialCameraProjectionOverrides.ApplySynchronized(camera, 0.3f, 99.75f,
                    Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, 0.3f, 99.75f));
                var expandedCulling = camera.cullingMatrix;

                Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                    camera, out _, 50f), Is.True);
                Assert.That(camera.farClipPlane, Is.EqualTo(expectedFar));
                Assert.That(camera.cullingMatrix, Is.EqualTo(expandedCulling));
            }
            finally
            {
                RadialCameraProjectionOverrides.Restore(camera);
                QualitySettings.renderPipeline = previous;
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(pipeline);
                Object.DestroyImmediate(renderer);
                RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
            }
            Assert.That(camera.farClipPlane, Is.EqualTo(10f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DirectionalShadowFar_TranslatedCameraRespectsCullingOwnership(bool external){
            var camera=CreateCamera(0.3f,10000f);
            camera.transform.position=new Vector3(0f,0f,-5.13439465f);
            var authored=camera.cullingMatrix;
            var mapped=Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,camera.nearClipPlane,50f);
            RadialCameraProjectionOverrides.ApplySynchronized(camera,camera.nearClipPlane,50f,mapped);
            var visibility=camera.cullingMatrix;
            if(external){
                visibility.m23=System.BitConverter.Int32BitsToSingle(System.BitConverter.SingleToInt32Bits(visibility.m23)+1);
                camera.cullingMatrix=visibility;
            }
            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(camera,out _,50f),Is.True);
            Assert.That(camera.farClipPlane,Is.EqualTo(external?50f:10000f));
            Assert.That(camera.cullingMatrix.Equals(visibility),Is.True);
            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.cullingMatrix.Equals(external?visibility:authored),Is.True);
        }

        [TestCase(50f, 500f)]
        [TestCase(99.13579f, 500f)]
        [TestCase(100f, 99.13579f)]
        [TestCase(0f, 99.13579f)]
        public void DirectionalShadowFar_RestoresLongerAuthoredFarOnlyWhenShadowRangeIsUnchanged(
            float shadowDistance, float expectedFar)
        {
            const float mappedFar = 99.13579f;
            var camera = CreateCamera(0.2f, 500f);
            var authored = camera.projectionMatrix;
            var authoredCulling = camera.cullingMatrix;
            var mapped = Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, camera.nearClipPlane, mappedFar);
            RadialCameraProjectionOverrides.ApplySynchronized(camera, camera.nearClipPlane, mappedFar, mapped);
            var mappedGpu = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
            var mappedCulling = camera.cullingMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera, out var packet, shadowDistance), Is.True);
            Assert.That(camera.farClipPlane, Is.EqualTo(expectedFar));
            Assert.That(camera.cullingMatrix, Is.EqualTo(mappedCulling));
            Assert.That(packet, Is.EqualTo(new Vector4(1, 1, mappedGpu.m22, mappedGpu.m23)));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.farClipPlane, Is.EqualTo(500f));
            Assert.That(camera.projectionMatrix, Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix, Is.EqualTo(authoredCulling));
        }

        [TestCase(500f, 99.13579f, true)]
        [TestCase(50f, 98.09f, false)]
        public void DirectionalShadowFar_NativeTerrainCanExpandOnlyAnOwnedCullingOverride(
            float authoredFar, float mappedFar, bool canExpand)
        {
            var camera = CreateCamera(0.2f, authoredFar);
            var authoredCulling = camera.cullingMatrix;
            RadialCameraProjectionOverrides.ApplySynchronized(camera, 0.2f, mappedFar,
                Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, 0.2f, mappedFar));
            var mappedCulling = camera.cullingMatrix;
            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(camera, out _, 50f), Is.True);
            Assert.That(camera.cullingMatrix, Is.EqualTo(mappedCulling));

            Assert.That(RadialCameraProjectionOverrides.TryUseAuthoredCullingForNativeTerrain(camera), Is.EqualTo(canExpand));
            Assert.That(camera.cullingMatrix, Is.EqualTo(canExpand ? authoredCulling : mappedCulling));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.cullingMatrix, Is.EqualTo(authoredCulling));
            Assert.That(RadialCameraProjectionOverrides.TryUseAuthoredCullingForNativeTerrain(camera), Is.False);
        }

        [Test]
        public void DirectionalShadowFar_LeavesFarPointLightsInCameraRange(){
            var camera=CreateCamera(0.1f,50f);
            camera.cullingMask=1<<29;
            var owner=new GameObject("Point light beyond authored far");
            try{
                var light=owner.AddComponent<Light>();
                light.type=LightType.Point;
                light.range=10f;
                light.cullingMask=camera.cullingMask;
                owner.transform.position=camera.transform.position+camera.transform.forward*75f;
                RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                RadialCameraProjectionOverrides.ApplySynchronized(camera,0.2f,98.09f,
                    Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,0.2f,98.09f));

                Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                    camera,out _,50f),Is.True);
                Assert.That(camera.farClipPlane,Is.EqualTo(98.09f));
            }
            finally{
                Object.DestroyImmediate(owner);
                RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
            }
        }

        [Test]
        public void CustomProjection_AfterMappedOverride_RemainsDeclinedAndRestored(){
            var camera=CreateCamera(0.3f,180f);
            var custom=camera.projectionMatrix;
            custom.m02=0.125f;
            camera.projectionMatrix=custom;
            ApplyMapped(camera,0.3784828f);
            var mapped=camera.projectionMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.projectionMatrix,Is.EqualTo(mapped));
            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.projectionMatrix,Is.EqualTo(custom));
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
        }

        [Test]
        public void CustomProjection_IsDeclinedWithoutChangingItsMatrixOrClipValues(){
            var camera=CreateCamera();
            var custom=camera.projectionMatrix;
            custom.m02=0.125f;
            camera.projectionMatrix=custom;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.projectionMatrix,Is.EqualTo(custom));
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.farClipPlane,Is.EqualTo(1000f));
        }

        [Test]
        public void NarrowPhysicalFrustum_KeepsMappedCullingAndExistingRestoration(){
            var camera=CreateCamera(0.5f,128f);
            var authored=camera.projectionMatrix;
            var authoredCulling=camera.cullingMatrix;
            ApplyMapped(camera,0.3f);
            var mappedGpu=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);
            var mappedCulling=camera.cullingMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.True);
            Assert.That(packet,Is.EqualTo(new Vector4(1,1,mappedGpu.m22,mappedGpu.m23)));
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.5f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix,Is.EqualTo(mappedCulling));
            Assert.That(RadialCameraProjectionOverrides.HasContainingCullingOverride(camera),Is.True);

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.5f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix,Is.EqualTo(authoredCulling));
            Assert.That(RadialCameraProjectionOverrides.HasContainingCullingOverride(camera),Is.False);
        }

        [Test]
        public void NarrowPhysicalFrustum_PhysicalCamera_RestoresAuthoredNearAndPreservesMappedCulling(){
            var camera=CreateCamera(5f,1500f);
            camera.usePhysicalProperties=true;
            camera.focalLength=50f;
            camera.sensorSize=new Vector2(36f,24f);
            var authored=camera.projectionMatrix;
            var authoredCulling=camera.cullingMatrix;
            ApplyMapped(camera,2.54264116f);
            var mappedGpu=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);
            var mappedCulling=camera.cullingMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet,1500f),Is.True);
            Assert.That(packet,Is.EqualTo(new Vector4(1,1,mappedGpu.m22,mappedGpu.m23)));
            Assert.That(camera.nearClipPlane,Is.EqualTo(5f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix,Is.EqualTo(mappedCulling));
            Assert.That(RadialCameraProjectionOverrides.HasContainingCullingOverride(camera),Is.True);

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.nearClipPlane,Is.EqualTo(5f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
            Assert.That(camera.cullingMatrix,Is.EqualTo(authoredCulling));
            Assert.That(RadialCameraProjectionOverrides.HasContainingCullingOverride(camera),Is.False);
        }

        [Test]
        public void NarrowPhysicalFrustum_ExternalCulling_RemainsDeclinedAndPreservesExternalCulling(){
            var camera=CreateCamera(5f,1500f);
            var externalCulling=camera.cullingMatrix;
            externalCulling.m03+=2f;
            camera.cullingMatrix=externalCulling;
            ApplyMapped(camera,2.5f);
            var mapped=camera.projectionMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet,1500f),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.projectionMatrix,Is.EqualTo(mapped));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.cullingMatrix,Is.EqualTo(externalCulling));
        }

        [Test]
        public void NarrowPhysicalFrustum_ExpandedMappedFar_RemainsDeclined(){
            var camera=CreateCamera(5f,100f);
            RadialCameraProjectionOverrides.ApplySynchronized(camera,2.5f,500f,
                Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,2.5f,500f));
            var mapped=camera.projectionMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet,50f),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.projectionMatrix,Is.EqualTo(mapped));
        }

        [Test]
        public void OrthographicProjection_KeepsItsOriginalProjection(){
            var camera=CreateCamera();
            camera.orthographic=true;
            var authored=camera.projectionMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
        }

        [Test]
        public void CameraA_B_A_UsesIndependentDepthRowsAndRestoration(){
            var first=CreateCamera();
            var second=CreateCamera();
            ApplyMapped(first,0.3556155264f);
            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                first,out var a),Is.True);
            ApplyMapped(second,0.3754039f);
            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                second,out var b),Is.True);
            Assert.That(b,Is.Not.EqualTo(a));

            ApplyMapped(first,0.3556155264f);
            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                first,out var returned),Is.True);
            Assert.That(returned,Is.EqualTo(a));
            RadialCameraProjectionOverrides.Restore(first);
            first.nearClipPlane=0.45f;
            Assert.That(RadialCameraProjectionOverrides.GetAuthoredNearClip(first),Is.EqualTo(0.45f));
            second.nearClipPlane=0.45f;
            Assert.That(second.nearClipPlane,Is.EqualTo(0.45f));
            Assert.That(RadialCameraProjectionOverrides.GetAuthoredNearClip(second),Is.EqualTo(0.3f));
            RadialCameraProjectionOverrides.Restore(second);
            Assert.That(first.nearClipPlane,Is.EqualTo(0.45f));
            Assert.That(second.nearClipPlane,Is.EqualTo(0.3f));
        }
    }
}
