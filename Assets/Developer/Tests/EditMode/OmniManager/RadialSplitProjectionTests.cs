using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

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
            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.cullingMatrix,Is.EqualTo(externalCulling));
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
            ApplyMapped(camera,0.3f);
            var mapped=camera.projectionMatrix;

            Assert.That(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                camera,out var packet),Is.False);
            Assert.That(packet,Is.EqualTo(Vector4.zero));
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.3f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(mapped));

            RadialCameraProjectionOverrides.Restore(camera);
            Assert.That(camera.nearClipPlane,Is.EqualTo(0.5f));
            Assert.That(camera.projectionMatrix,Is.EqualTo(authored));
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
