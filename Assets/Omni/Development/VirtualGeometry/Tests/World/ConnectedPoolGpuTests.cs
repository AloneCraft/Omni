using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>Moon(汎用版)のformat4を通常のVG Featureで描き、接地用の公開三角形と独立Meshの画像を照合する。</summary>
    public sealed class ConnectedPoolGpuTests{
        private const string ProbeShader=@"Shader ""Hidden/Omni/ConnectedPoolProbe"" {SubShader {Tags {""RenderPipeline""=""UniversalPipeline""} Cull Off
Pass {Name ""Forward"" Tags {""LightMode""=""UniversalForward""}
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vert
#pragma fragment Frag
#include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
struct Attributes {float3 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;};
struct Varyings {float4 positionCS:SV_POSITION;float2 uv:TEXCOORD0;};
Varyings Vert(Attributes v){Varyings o;o.positionCS=TransformObjectToHClip(v.positionOS);o.uv=v.uv;return o;}
half4 Frag(Varyings i):SV_Target{return half4(.8,.6,.4,1);}
ENDHLSL
}}}";
        internal sealed class Provider:IVirtualGeometryDrawableProvider{
            internal Camera Camera;internal Material Material;internal VirtualGeometryConnectedPool.Frame Frame;
            internal VirtualGeometryGpuPage[] Pages;internal Vector3[] LocalOrigins;internal float RenderOrigin;internal int Draws;
            internal int VerticesPerSlot=5;
            internal readonly List<Part> Parts=new List<Part>();
            public void SetCameraSupport(Camera camera,string reason){}
            public void CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){if(camera!=Camera){return;}foreach(var part in Parts){output.Add(part);}}
            internal sealed class Part:IVirtualGeometryDrawable{
                private readonly Provider owner;private readonly int index;
                internal Part(Provider owner,int index){this.owner=owner;this.index=index;}
                public bool IsAlive=>owner.Frame!=null;public int Layer=>30;public bool EnableFrustumCulling=>false;public bool EnableOcclusionCulling=>false;
                public float LodErrorThresholdPixels=>2;public float LodHysteresis=>0;public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
                public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=owner.Pages[index];return true;}
                public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){material=owner.Material;pass=material.FindPass(VirtualGeometryMaterials.PassName);return slot==0&&pass>=0;}
                public void MarkVirtualDrawn(){owner.Draws++;}
                public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement placement){
                    var properties=new MaterialPropertyBlock();properties.SetVector("_VGSharedFrameOffsetHigh",owner.LocalOrigins[index]-new Vector3(owner.RenderOrigin,0,0));properties.SetVector("_VGSharedFrameOffsetLow",Vector4.zero);
                    placement=new VirtualGeometryDrawPlacement{ObjectToWorld=Matrix4x4.Translate(new Vector3(owner.RenderOrigin,0,0)),ObjectToCull=Matrix4x4.identity,
                        ViewProjection=view.ViewProjection,CameraPosition=view.CameraPosition,Planes=planes,NearPlane=view.NearPlane,MaximumScale=1,
                        Properties=properties,VertexBase=index*owner.VerticesPerSlot,BoundsBase=index,CanonicalPositions=owner.Frame.Positions};return true;
                }
            }
        }
        [UnityTest] public IEnumerator SharedBoundaryAndDifferentLocalOriginsMatchThePublishedContactTriangles(){yield return Run(0);}
        [UnityTest] public IEnumerator ASecondCameraOriginKeepsTheSameImageAndRetainsLiveBoundarySlots(){yield return Run(123.25f);}
        private static VirtualGeometryPage Topology(uint[] indices){
            var vertices=new VirtualGeometryPackedVertex[5];var cluster=new VirtualGeometryCluster{FirstIndex=0,IndexCount=(uint)indices.Length,Parent=-1,BoundsRadius=4};
            var node=new VirtualGeometryHierarchyNode{FirstCluster=0,ClusterCount=1,BoundsRadius=4};
            return new VirtualGeometryPage(vertices,indices,new[]{cluster},new[]{node},Array.Empty<uint>(),new uint[]{0},1,new Bounds(Vector3.zero,Vector3.one*4));
        }
        private static IEnumerator Run(float secondOrigin){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Connected pool GPU probe is unavailable on this device.");}
            Shader shader=null;Material material=null;GraphicsBuffer attributes=null,bounds=null;VirtualGeometryConnectedPool pool=null;
            VirtualGeometryConnectedPool.Lease first=null,second=null;VirtualGeometryConnectedPool.Frame frame=null,secondFrame=null;
            GameObject cameraObject=null,otherCameraObject=null,referenceObject=null;Mesh mesh=null;RenderTexture target=null;Texture2D image=null;Provider provider=null;
            string output="TestResults/MoonGenericMesh/ConnectedPool-20261028/origin-"+secondOrigin.ToString(System.Globalization.CultureInfo.InvariantCulture);Directory.CreateDirectory(output);
            try{
                var converted=VirtualGeometryShaderSource.Convert(SharedVertexGpuTests.ShaderSource,null,_=>null);Assert.That(converted.Error,Is.Null);shader=ShaderUtil.CreateShaderAsset(converted.Source,true);Assert.That(ShaderUtil.ShaderHasError(shader),Is.False);material=new Material(shader);
                var global=new[]{new Vector3(-1,-1,0),new Vector3(0,-1,0),new Vector3(0,1,0),new Vector3(-1,1,0),new Vector3(.125f,0,0),new Vector3(1,-1,0),new Vector3(1,1,0)};
                int[][] map={new[]{0,1,2,3,4},new[]{1,5,6,2,4}};uint[][] indices={new uint[]{1,4,0,4,2,0,2,3,0},new uint[]{0,1,4,1,2,4,2,3,4}};
                var topology=new[]{Topology(indices[0]),Topology(indices[1])};var localOrigins=new[]{new Vector3(1000.03125f,0,0),new Vector3(-2000.0625f,0,0)};
                L.Scalar.TryFromDouble(1e20,out var huge);var absoluteOrigin=new L.Vector3(in huge,in huge,in huge);var domain=new Guid("9e468235-f54d-4cf0-899e-deb74dc5926d");
                var payload=new VirtualGeometryPackedVertex[2][];var regions=new VirtualGeometryConnectedRegion[2];
                for(int side=0;side<2;side++){
                    payload[side]=new VirtualGeometryPackedVertex[5];var connections=new List<VirtualGeometryVertexConnection>();
                    for(int index=0;index<5;index++){
                        int id=map[side][index];payload[side][index]=new VirtualGeometryPackedVertex(global[id]-localOrigins[side],Vector3.back,Vector2.zero);
                        if(id!=1&&id!=2&&id!=4){continue;}L.Vector3.TryFromFloat3(global[id],out var offset);L.Vector3.TryAdd(in absoluteOrigin,in offset,out var position);
                        var vertex=new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(domain,(ulong)id),1,in position);connections.Add(new VirtualGeometryVertexConnection(index,in vertex,Vector3.back,Vector2.zero));
                    }
                    regions[side]=new VirtualGeometryConnectedRegion(side,topology[side],topology[side],connections.ToArray(),indices[side],0,side);
                }
                var cut=new VirtualGeometryConnectedCut(1,new[]{0,1},regions);attributes=new GraphicsBuffer(GraphicsBuffer.Target.Structured,40,4);bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,2,16);
                bounds.SetData(new[]{new Vector4(0,0,0,4),new Vector4(0,0,0,4)});pool=new VirtualGeometryConnectedPool(2,5,attributes,bounds,1,()=>1,16);
                pool.Upload(0,0,payload[0],0,5);pool.Upload(1,0,payload[1],0,5);first=pool.Acquire(cut);second=pool.Acquire(cut);Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3));
                frame=pool.PrepareFrame(in absoluteOrigin,null);Assert.That(frame,Is.Not.Null);
                Assert.That(frame.Prepare(first,0),Is.False);Assert.That(frame.Prepare(first,12),Is.False);Assert.That(frame.Prepare(first,12),Is.False);Assert.That(frame.Prepare(first,12),Is.True);
                pool.Apply(first,group=>group,group=>payload[group]);
                long creationStarted=System.Diagnostics.Stopwatch.GetTimestamp();
                var pages=new[]{pool.Page(topology[0],topology[0]),pool.Page(topology[1],topology[1])};Assert.That(pool.Page(topology[0],topology[0]),Is.SameAs(pages[0]));
                double coldPageMs=(System.Diagnostics.Stopwatch.GetTimestamp()-creationStarted)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                creationStarted=System.Diagnostics.Stopwatch.GetTimestamp();for(int reuse=0;reuse<1000;reuse++){pool.Page(topology[0],topology[0]);pool.Page(topology[1],topology[1]);}
                double cachedPairMs=(System.Diagnostics.Stopwatch.GetTimestamp()-creationStarted)*1000.0/System.Diagnostics.Stopwatch.Frequency/1000;
                Assert.That(pool.TemplateCount,Is.EqualTo(2));
                var positions=new List<Vector3>();var referenceIndices=new List<int>();
                for(int side=0;side<2;side++){for(int triangle=0;triangle<indices[side].Length/3;triangle++){
                    Assert.That(pool.Triangle(first,frame,side,triangle,payload[side],localOrigins[side],Vector3.zero,out var contact),Is.True);Assert.That(contact.Generation,Is.EqualTo(first.Generation));Assert.That(contact.Lod,Is.EqualTo(side));
                    foreach(var p in new[]{contact.PositionA,contact.PositionB,contact.PositionC}){referenceIndices.Add(positions.Count);positions.Add(p);}
                }}
                mesh=new Mesh();mesh.SetVertices(positions);mesh.SetTriangles(referenceIndices,0);mesh.SetNormals(positions.ConvertAll(_=>Vector3.back));mesh.SetUVs(0,positions.ConvertAll(_=>Vector2.zero));referenceObject=new GameObject("Connected contact reference"){layer=30};referenceObject.AddComponent<MeshFilter>().sharedMesh=mesh;referenceObject.AddComponent<MeshRenderer>().sharedMaterial=material;
                cameraObject=new GameObject("Connected pool camera");var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;camera.transform.position=new Vector3(0,0,-3);camera.transform.LookAt(Vector3.zero);camera.orthographic=true;camera.orthographicSize=1.25f;camera.nearClipPlane=.1f;camera.farClipPlane=10;camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.allowMSAA=false;camera.allowHDR=false;
                target=new RenderTexture(128,128,24,RenderTextureFormat.ARGB32);target.Create();image=new Texture2D(128,128,TextureFormat.RGBA32,false,true);
                void Render(Camera cam){RenderPipeline.SubmitRenderRequest(cam,new RenderPipeline.StandardRequest{destination=target});GL.Flush();}
                Color32[] Capture(string name){var prior=RenderTexture.active;try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,128,128),0,0);image.Apply();File.WriteAllBytes(output+"/"+name+".png",image.EncodeToPNG());return image.GetPixels32();}finally{RenderTexture.active=prior;}}
                Render(camera);yield return null;var expected=Capture("contact-reference");referenceObject.SetActive(false);
                provider=new Provider{Camera=camera,Material=material,Frame=frame,Pages=pages,LocalOrigins=localOrigins};provider.Parts.Add(new Provider.Part(provider,0));provider.Parts.Add(new Provider.Part(provider,1));VirtualGeometryDrawableProviders.Add(provider);
                Render(camera);yield return null;var actual=Capture("connected-format4");int foreground=0,different=0;for(int i=0;i<actual.Length;i++){if(actual[i].r>100){foreground++;}if(!actual[i].Equals(expected[i])){different++;}}Assert.That(foreground,Is.GreaterThan(9000));Assert.That(different,Is.Zero);Assert.That(provider.Draws,Is.GreaterThan(0));
                otherCameraObject=new GameObject("Connected pool second camera");var other=otherCameraObject.AddComponent<Camera>();other.CopyFrom(camera);other.enabled=false;other.transform.SetPositionAndRotation(camera.transform.position,camera.transform.rotation);
                L.Vector3.TryFromFloat3(new Vector3(secondOrigin,0,0),out var shift);L.Vector3.TryAdd(in absoluteOrigin,in shift,out var shifted);secondFrame=pool.PrepareFrame(in shifted,frame);Assert.That(secondFrame.Prepare(second,4096),Is.True);provider.Frame=secondFrame;provider.Camera=other;provider.RenderOrigin=secondOrigin;
                first.Dispose();first=null;pool.Collect(1);Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3));Render(other);yield return null;var secondImage=Capture("second-camera");for(int i=0;i<secondImage.Length;i++){Assert.That(secondImage[i],Is.EqualTo(expected[i]));}
                VirtualGeometryDrawableProviders.Remove(provider);provider=null;second.Dispose();second=null;pool.Collect(1);Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3));
                var completion=AsyncGPUReadback.Request(secondFrame.Positions);while(!completion.done){yield return null;}Assert.That(completion.hasError,Is.False);pool.Collect(2);Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
                File.WriteAllText(output+"/result.txt","Passed: format4, independent contact image, different local origins, absolute Logical origin 1e20, second camera, incremental preparation at 12 bytes per call, retirement after actual GPU receipt; foreground="+foreground+"; differentPixels="+different+"; twoColdPageCreationCpuMs="+coldPageMs.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"; cachedPairLookupCpuMs="+cachedPairMs.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"; cachedPairSamples=1000; GPU duration not measured by these CPU timers");
            }finally{
                if(provider!=null){VirtualGeometryDrawableProviders.Remove(provider);}first?.Dispose();second?.Dispose();if(pool!=null){var fence=AsyncGPUReadback.Request(pool.LocalPositions);fence.WaitForCompletion();if(!fence.hasError){pool.Dispose();}}
                attributes?.Dispose();bounds?.Dispose();if(referenceObject!=null){UnityEngine.Object.DestroyImmediate(referenceObject);}if(cameraObject!=null){UnityEngine.Object.DestroyImmediate(cameraObject);}if(otherCameraObject!=null){UnityEngine.Object.DestroyImmediate(otherCameraObject);}if(mesh!=null){UnityEngine.Object.DestroyImmediate(mesh);}if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}if(image!=null){UnityEngine.Object.DestroyImmediate(image);}if(material!=null){UnityEngine.Object.DestroyImmediate(material);}if(shader!=null){UnityEngine.Object.DestroyImmediate(shader);}
            }
        }
    }
}
