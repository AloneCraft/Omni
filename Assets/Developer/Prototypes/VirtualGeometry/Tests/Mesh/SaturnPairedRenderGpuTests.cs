using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests
{
    /// <summary>既存URPのForced設定で固定氷をgeneric VGへ通す。所有Preview SceneとRTだけを操作する。</summary>
    public sealed class SaturnPairedRenderGpuTests
    {
        [Serializable]private struct MotionMetrics{public int moving;public float maxR,maxG;}
        private sealed class Provider : IVirtualGeometryMotionProvider, IVirtualGeometryMotionDrawable
        {
            internal VirtualGeometryGpuPage Page;
            internal Material Material;
            internal MaterialPropertyBlock Block = new MaterialPropertyBlock();
            internal string Unsupported;
            public bool IsAlive => true;
            public int Layer => 31;
            public bool EnableFrustumCulling => false;
            public bool EnableOcclusionCulling => false;
            public float LodErrorThresholdPixels => .5f;
            public float LodHysteresis => .1f;
            public VirtualGeometryDebugView DebugView => VirtualGeometryDebugView.None;
            public Shader ApprovedShader => Material.shader;
            public bool WantsMotionFor(Camera camera)=>camera!=null&&(camera.cullingMask&(1<<31))!=0;
            public void CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output) { if(Unsupported==null)output.Add(this); }
            public void SetCameraSupport(Camera camera,string reason) { Unsupported=reason; }
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page) { page=Page;return true; }
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass) { material=Material;pass=Material.FindPass(VirtualGeometryMaterials.PassName);return slot==0&&pass>=0; }
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement placement)
            {
                var matrix=Matrix4x4.Translate(new Vector3(0,0,3));
                placement=new VirtualGeometryDrawPlacement { ObjectToWorld=matrix,ObjectToCull=matrix,CameraPosition=Vector3.zero,
                    MaximumScale=1,ViewProjection=view.ViewProjection,NearPlane=view.NearPlane,Properties=Block };
                return true;
            }
            public void MarkVirtualDrawn() { }
        }
        [Test]
        public void ForcedPrepassAndForwardShareOneSelectionAndRenderActualIceForTwoCameras()
        {
            var bytes=Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage");
            Assert.That(bytes,Is.Not.Null);
            var shader=Resources.Load<Shader>("SolarSystem/SaturnRingIceMesh");Assert.That(shader,Is.Not.Null);
            var material=new Material(shader);var page=VirtualGeometryGpuPage.Load(VirtualGeometryPageCodec.Read(bytes.bytes));
            var provider=new Provider { Material=material,Page=page };
            var normals=Resources.Load<Texture2DArray>("SolarSystem/SaturnRockNormals");Assert.That(normals,Is.Not.Null);
            float oldDetail=Shader.GetGlobalFloat("_SaturnDetailStrength"),oldDebug=Shader.GetGlobalFloat("_SaturnRingDebug");
            Shader.SetGlobalFloat("_SaturnDetailStrength",1);Shader.SetGlobalFloat("_SaturnRingDebug",0);provider.Block.SetTexture("_SaturnRockNormals",normals);
            var preview=EditorSceneManager.NewPreviewScene();var objects=new List<GameObject>();var textures=new List<RenderTexture>();
            var handles=new List<RTHandle>();
            VirtualGeometryDrawableProviders.Add(provider);
            try
            {
                provider.Block.SetFloat("_RadialGlobal_Mode",-1);provider.Block.SetFloat("_RadialGlobal_UseRadialTransform",0);
                provider.Block.SetFloat("_RingNearCoverage",1);provider.Block.SetFloat("_MinorAlbedo",.6f);
                provider.Block.SetFloat("_RingHistoryValid",1);provider.Block.SetMatrix("_RingPreviousLocal",Matrix4x4.Translate(new Vector3(-.1f,0,0)));
                provider.Block.SetVector("_MinorSun",new Vector4(0,0,-1,1));provider.Block.SetVectorArray("_MinorOccluders",new Vector4[4]);
                provider.Block.SetVector("_RingBasisRow0",new Vector4(1,0,0));provider.Block.SetVector("_RingBasisRow1",new Vector4(0,1,0));provider.Block.SetVector("_RingBasisRow2",new Vector4(0,0,1));
                for(int i=0;i<2;i++)
                {
                    var go=new GameObject("Saturn paired owned camera "+i);objects.Add(go);SceneManager.MoveGameObjectToScene(go,preview);
                    var camera=go.AddComponent<Camera>();camera.enabled=false;camera.scene=preview;camera.cullingMask=1<<31;camera.fieldOfView=40;
                    camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.nearClipPlane=.01f;camera.farClipPlane=100;
                    var data=go.AddComponent<UniversalAdditionalCameraData>();data.renderPostProcessing=false;data.requiresDepthTexture=true;
                    var rt=new RenderTexture(256,256,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);rt.Create();textures.Add(rt);camera.targetTexture=rt;
                    var motion=new RenderTexture(256,256,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);motion.Create();textures.Add(motion);
                    var handle=RTHandles.Alloc(motion);handles.Add(handle);VirtualGeometryDiagnostics.MotionEvidenceCamera=camera;VirtualGeometryDiagnostics.MotionEvidenceTarget=handle;
                    provider.Block.SetMatrix("_RingPreviousLocal",Matrix4x4.Translate(new Vector3(-.1f,0,0)));
                    camera.Render();
                    Assert.That(provider.Unsupported,Is.Null,provider.Unsupported);
                    Assert.That(VirtualGeometryDiagnostics.LastPairedSelections,Is.EqualTo(1),VirtualGeometryDiagnostics.LastRecordInfo);
                    Assert.That(VirtualGeometryDiagnostics.LastPairedPrepassDraws,Is.EqualTo(1));
                    Assert.That(VirtualGeometryDiagnostics.LastPairedForwardDraws,Is.EqualTo(1));
                    Assert.That(VirtualGeometryDiagnostics.LastPairedMotionDraws,Is.EqualTo(1));
                    var saved=RenderTexture.active;var image=new Texture2D(256,256,TextureFormat.RGBAFloat,false,true);
                    try
                    {
                        RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,256,256),0,0);image.Apply();int count=0;double sum=0;
                        foreach(var pixel in image.GetPixels()){double value=(pixel.r+pixel.g+pixel.b)/3;if(value>.001){count++;sum+=value;}}
                        Directory.CreateDirectory("TestResults/SaturnRingDistance/PairedGpu");
                        File.WriteAllBytes("TestResults/SaturnRingDistance/PairedGpu/camera-"+i+".png",image.EncodeToPNG());
                        Assert.That(count,Is.GreaterThan(1500),"Actual ice pixels required");Assert.That(sum/count,Is.GreaterThan(.15),"Sunlit physical face must be visible");
                        RenderTexture.active=motion;image.ReadPixels(new Rect(0,0,256,256),0,0);image.Apply();int moving=0;
                        float maxR=0,maxG=0;foreach(var pixel in image.GetPixels()){if(Math.Abs(pixel.r)+Math.Abs(pixel.g)>.0001)moving++;maxR=Math.Max(maxR,Math.Abs(pixel.r));maxG=Math.Max(maxG,Math.Abs(pixel.g));}
                        File.WriteAllText("TestResults/SaturnRingDistance/PairedGpu/motion-"+i+".json",JsonUtility.ToJson(new MotionMetrics{moving=moving,maxR=maxR,maxG=maxG}));
                        Assert.That(moving,Is.GreaterThan(500),"Actual object displacement must reach the motion-vector texture");
                        provider.Block.SetMatrix("_RingPreviousLocal",Matrix4x4.identity);RenderTexture.active=saved;camera.Render();RenderTexture.active=motion;
                        image.ReadPixels(new Rect(0,0,256,256),0,0);image.Apply();
                        foreach(var pixel in image.GetPixels())Assert.That(Math.Abs(pixel.r)+Math.Abs(pixel.g),Is.LessThan(.0001),"Static geometry must have zero motion");
                    }
                    finally { RenderTexture.active=saved;UnityEngine.Object.DestroyImmediate(image); }
                }
            }
            finally
            {
                VirtualGeometryDrawableProviders.Remove(provider);
                Shader.SetGlobalFloat("_SaturnDetailStrength",oldDetail);Shader.SetGlobalFloat("_SaturnRingDebug",oldDebug);
                VirtualGeometryDiagnostics.MotionEvidenceCamera=null;VirtualGeometryDiagnostics.MotionEvidenceTarget=null;
                foreach(var handle in handles)handle.Release();
                foreach(var go in objects)UnityEngine.Object.DestroyImmediate(go);
                foreach(var rt in textures){rt.Release();UnityEngine.Object.DestroyImmediate(rt);}
                // 同期RT読み戻しまで完了した所有workだけを解放する。
                page.Dispose();UnityEngine.Object.DestroyImmediate(material);EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
