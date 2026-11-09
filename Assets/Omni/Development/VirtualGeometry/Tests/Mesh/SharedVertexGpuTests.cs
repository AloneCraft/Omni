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
using VirtualGeometry.World;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class SharedVertexGpuTests{
        internal const string ShaderSource=@"Shader ""Hidden/Omni/SharedVertexProbe"" {
SubShader { Tags { ""RenderPipeline""=""UniversalPipeline"" } Cull Off
HLSLINCLUDE
#include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
struct Attributes {float3 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;};
struct Varyings {float4 positionCS:SV_POSITION;float3 normalWS:TEXCOORD0;float2 uv:TEXCOORD1;};
Varyings Vert(Attributes input){Varyings o;o.positionCS=TransformObjectToHClip(input.positionOS);o.normalWS=TransformObjectToWorldNormal(input.normalOS);o.uv=input.uv;return o;}
half4 Frag(Varyings input):SV_Target{float shade=saturate(dot(normalize(input.normalWS),normalize(float3(1,.3,1))));return half4(.6+.4*shade,.6+.3*saturate(input.uv.x),.6+.3*saturate(input.uv.y),1);}
ENDHLSL
Pass {Name ""Forward"" Tags {""LightMode""=""UniversalForward""}
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
Pass {Name ""DepthOnly"" Tags {""LightMode""=""DepthOnly""} ColorMask 0
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
Pass {Name ""DepthNormals"" Tags {""LightMode""=""DepthNormals""}
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
}}
";
        private sealed class Provider:IVirtualGeometryDrawableProvider,IVirtualGeometryDrawable{
            public Camera Camera;public VirtualGeometrySharedGpuView View;public Material Material;public int Draws;public Matrix4x4 Placement=Matrix4x4.identity;
            public VirtualGeometryGpuPage[] IndependentPages;public bool IndependentMode;
            public bool IsAlive=>View!=null&&!View.Released;
            public int Layer=>30;
            public bool EnableFrustumCulling=>false;
            public bool EnableOcclusionCulling=>false;
            public float LodErrorThresholdPixels=>2;
            public float LodHysteresis=>.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=IndependentMode?IndependentPages[0]:View?.Page;return IsAlive;}
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement p){
                p=new VirtualGeometryDrawPlacement{ObjectToWorld=Placement,ObjectToCull=Placement,CameraPosition=view.CameraPosition,ViewProjection=view.ViewProjection,
                    Planes=planes,NearPlane=view.NearPlane,MaximumScale=1,VertexBase=IndependentMode?0:View.Parts[0].VertexBase,Properties=new MaterialPropertyBlock()};return true;
            }
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){material=Material;pass=Material.FindPass(VirtualGeometryMaterials.PassName);return slot==0&&pass>=0;}
            public void MarkVirtualDrawn(){Draws++;}
            public void SetCameraSupport(Camera camera,string reason){}
            private readonly List<PartDrawable> pieces=new List<PartDrawable>();
            public void CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){
                if(camera!=Camera||!IsAlive){return;}output.Add(this);
                for(int i=1;i<View.Parts.Count;i++){if(pieces.Count<i){pieces.Add(new PartDrawable(this,i));}output.Add(pieces[i-1]);}
            }
            private sealed class PartDrawable:IVirtualGeometryDrawable{
                private readonly Provider owner;private readonly int index;
                internal PartDrawable(Provider owner,int index){this.owner=owner;this.index=index;}
                public bool IsAlive=>owner.IsAlive;public int Layer=>owner.Layer;public bool EnableFrustumCulling=>false;public bool EnableOcclusionCulling=>false;
                public float LodErrorThresholdPixels=>2;public float LodHysteresis=>.1f;public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
                public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=owner.IndependentMode?owner.IndependentPages[index]:owner.View.Parts[index].Page;return IsAlive;}
                public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement p){owner.TryPlace(camera,in view,planes,out p);p.VertexBase=owner.IndependentMode?0:owner.View.Parts[index].VertexBase;return true;}
                public bool TryResolveDrawMaterial(int slot,out Material material,out int pass)=>owner.TryResolveDrawMaterial(slot,out material,out pass);
                public void MarkVirtualDrawn(){owner.MarkVirtualDrawn();}
            }
        }
        private static VirtualGeometrySharedVertex Vertex(Guid domain,ulong id,float x,float y,in L.Vector3 origin){
            L.Vector3.TryFromFloat3(new Vector3(x,y,0),out var offset);L.Vector3.TryAdd(in origin,in offset,out var position);
            return new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(domain,id),1,in position);
        }
        [UnityTest]
        public IEnumerator TheNormalVgFeatureDrawsTheSameSharedMixedLodTrianglesAsContact(){yield return Run(0);}
        [UnityTest]
        public IEnumerator ChangingTheCommonLocalOriginPreservesTheSharedBoundaryImage(){yield return Run(123.25f);}
        [UnityTest]
        public IEnumerator PlanetFaceBoundaryAndDifferentLodsUseTheNormalSharedVgPath(){yield return Run(0,true);}
        [UnityTest]
        public IEnumerator RegularRegionsShareOneExplicitIndexTemplateWithoutChangingTheirImage(){yield return Run(0,false,true);}
        private static bool Zero(in PlanetSharedVertexKey key,in L.Vector3 direction,out L.Scalar height){height=L.Scalar.Zero;return true;}
        internal static IEnumerator Run(float renderOriginOffset,bool planet=false,bool regular=false,bool measure=false){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Shared vertex GPU test is unavailable on this device.");}
            Shader shader=null;Material material=null;GameObject cameraGo=null,secondCameraGo=null,referenceGo=null;RenderTexture target=null;Texture2D pixels=null;Mesh referenceMesh=null;
            VirtualGeometrySharedSnapshot snapshot=null;VirtualGeometrySharedGpuView gpu=null;Provider provider=null;
            VirtualGeometrySharedGpuView secondGpu=null;
            VirtualGeometryGpuPage[] independentPages=null;
            int ownersBefore=VirtualGeometrySharedGpuView.LiveOwnerCount;
            var directory="TestResults/MoonGenericMesh/SharedVertices-20261027/gpu/"+(regular?"regular-index-template":planet?"planet-face-mixed-lod":"origin-"+(renderOriginOffset==0?"zero":"shifted"));Directory.CreateDirectory(directory);
            if(measure){directory+="/performance";Directory.CreateDirectory(directory);}
            try{
                var converted=VirtualGeometryShaderSource.Convert(ShaderSource,null,_=>null);Assert.That(converted.Error,Is.Null);
                shader=ShaderUtil.CreateShaderAsset(converted.Source,true);Assert.That(ShaderUtil.ShaderHasError(shader),Is.False,string.Join("\n",Array.ConvertAll(ShaderUtil.GetShaderMessages(shader),m=>m.message)));
                material=new Material(shader);
                L.Scalar.TryFromDouble(1e20,out var huge);var origin=new L.Vector3(in huge,in huge,in huge);var bodyOrigin=origin;var domain=new Guid("f8507344-51ec-4e80-8c5a-8b90866b1ba2");
                var a=Vertex(domain,0,-1,-1,in origin);var b=Vertex(domain,1,0,-1,in origin);var c=Vertex(domain,2,0,1,in origin);var d=Vertex(domain,3,-1,1,in origin);
                var m=Vertex(domain,4,.125f,0,in origin);var e=Vertex(domain,5,1,-1,in origin);var f=Vertex(domain,6,1,1,in origin);
                var left=new VirtualGeometrySharedRegion("left",0,true,false,new[]{a,b,c,d,m},VirtualGeometrySharedEdgeSplit.Replace(new uint[]{1,2,0,2,3,0},new uint[]{1,4,2}));
                var right=new VirtualGeometrySharedRegion("right",1,true,false,new[]{b,e,f,c,m},new uint[]{0,1,4,1,2,4,2,3,4});
                var seam=new[]{b.Id,m.Id,c.Id};Vector3 cameraDirection=Vector3.back;
                if(planet){
                    L.Scalar.TryFromDouble(1737400,out var radius);var catalog=new PlanetSharedVertexCatalog(domain,in origin,in radius,64);
                    var firstCell=new PlanetCellKey(0,20,PlanetCellCoordinate.Last(20),new PlanetCellCoordinate(1UL<<19,0));var secondCell=firstCell.Neighbor(1);
                    VirtualGeometrySharedVertex Sample(PlanetCellKey cell,int q,int x,int y){var key=PlanetSharedVertexKey.Create(in cell,q,x,y);Assert.That(catalog.TryCreate(in key,1,Zero,out var vertex),Is.True);return vertex;}
                    VirtualGeometrySharedRegion Grid(string name,PlanetCellKey cell,int q){
                        var v=new VirtualGeometrySharedVertex[(q+1)*(q+1)];var ix=new List<uint>();
                        for(int y=0;y<=q;y++){for(int x=0;x<=q;x++){v[y*(q+1)+x]=Sample(cell,q,x,y);if(x<q&&y<q){uint p=(uint)(y*(q+1)+x);ix.AddRange(new[]{p,p+(uint)q+1,p+1,p+1,p+(uint)q+1,p+(uint)q+2});}}}
                        return new VirtualGeometrySharedRegion(name,q==1?0:1,true,false,v,ix.ToArray());
                    }
                    var coarse=Grid("left",firstCell,1);m=Sample(firstCell,2,2,1);
                    left=new VirtualGeometrySharedRegion("left",0,true,false,new[]{coarse.Vertices[0],coarse.Vertices[1],coarse.Vertices[2],coarse.Vertices[3],m},VirtualGeometrySharedEdgeSplit.Replace(coarse.Indices,new uint[]{3,4,1}));
                    right=Grid("right",secondCell,2);seam=new[]{coarse.Vertices[1].Id,m.Id,coarse.Vertices[3].Id};origin=m.Position;
                    var midpointKey=PlanetSharedVertexKey.Create(in firstCell,2,2,1);Assert.That(midpointKey.TryDirection(out var normal),Is.True);normal.TryToFloat3(out Unity.Mathematics.float3 normalFloat);cameraDirection=normalFloat;
                }
                if(regular){
                    VirtualGeometrySharedRegion Grid(int patch){
                        var vertices=new VirtualGeometrySharedVertex[81];var localIndices=new List<uint>();
                        for(int y=0;y<=8;y++){for(int x=0;x<=8;x++){
                            int gx=patch*8+x;vertices[y*9+x]=Vertex(domain,(ulong)(y*17+gx),-1+gx/8f,-1+y/4f,in origin);
                            if(x<8&&y<8){uint p=(uint)(y*9+x);localIndices.AddRange(new[]{p,p+9,p+1,p+1,p+9,p+10});}
                        }}
                        return new VirtualGeometrySharedRegion(patch==0?"left":"right",0,true,false,vertices,localIndices.ToArray());
                    }
                    left=Grid(0);right=Grid(1);seam=new VirtualGeometrySharedVertexId[9];for(int y=0;y<=8;y++){seam[y]=left.Vertices[y*9+8].Id;}
                }
                var pool=new VirtualGeometrySharedVertexPool(regular?153:planet?32:16);Assert.That(pool.TryPublish(new[]{left,right},new[]{seam},out snapshot),Is.True);
                var attributes=new List<VirtualGeometrySharedAttribute>();var referencePositions=new List<Vector3>();var indices=new uint[snapshot.IndexCount];
                var partInputs=new List<VirtualGeometrySharedGpuPart>();
                var canonical=snapshot.Indices.ToArray();
                int first=0;
                foreach(var region in new[]{left,right}){
                    var slots=new uint[region.VertexCount];for(int i=0;i<region.IndexCount;i++){slots[region.Indices[i]]=canonical[first+i];}
                    uint baseVertex=(uint)attributes.Count;
                    partInputs.Add(new VirtualGeometrySharedGpuPart(region.PageId,(int)baseVertex,region.Indices));
                    for(int i=0;i<region.VertexCount;i++){
                        Vector3 normal=Vector3.back;
                        if(planet){L.Vector3.TrySubtract(region.Vertices[i].Position,in bodyOrigin,out var fromCenter);fromCenter.TryToFloat3(out Unity.Mathematics.float3 direction);normal=((Vector3)direction).normalized;}
                        var uv=new Vector2(i/(float)Math.Max(1,region.VertexCount-1),region==left ? .25f : .75f);
                        attributes.Add(new VirtualGeometrySharedAttribute(slots[i],normal,uv));
                        Assert.That(L.Vector3.TrySubtract(region.Vertices[i].Position,in origin,out var local),Is.True);Assert.That(local.TryToFloat3(out Unity.Mathematics.float3 relative),Is.True);referencePositions.Add(relative);
                    }
                    for(int i=0;i<region.IndexCount;i++){indices[first+i]=baseVertex+region.Indices[i];}first+=region.IndexCount;
                }
                cameraGo=new GameObject("Shared vertex GPU acceptance camera");var camera=cameraGo.AddComponent<Camera>();camera.enabled=false;camera.transform.position=cameraDirection*(planet?10:3);camera.transform.LookAt(Vector3.zero);
                camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.orthographic=true;camera.orthographicSize=planet?3:1.25f;camera.nearClipPlane=.1f;camera.farClipPlane=30;camera.allowMSAA=false;camera.allowHDR=false;
                target=new RenderTexture(128,128,24,RenderTextureFormat.ARGB32);target.Create();pixels=new Texture2D(128,128,TextureFormat.RGBA32,false,true);
                referenceMesh=new Mesh{indexFormat=IndexFormat.UInt32};referenceMesh.SetVertices(referencePositions);referenceMesh.SetTriangles(Array.ConvertAll(indices,i=>(int)i),0);referenceMesh.RecalculateNormals();
                referenceGo=new GameObject("Shared vertex independent mesh reference"){layer=30};referenceGo.AddComponent<MeshFilter>().sharedMesh=referenceMesh;referenceGo.AddComponent<MeshRenderer>().sharedMaterial=material;
                void Render(){RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});GL.Flush();}
                Color32[] Capture(string name){var previous=RenderTexture.active;try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,128,128),0,0);pixels.Apply();File.WriteAllBytes(directory+"/"+name+".png",pixels.EncodeToPNG());return pixels.GetPixels32();}finally{RenderTexture.active=previous;}}
                Color32[] unconnected=null;
                if(!planet&&!regular){var disconnected=new List<Vector3>();foreach(var vertex in new[]{a,b,c,d,b,e,f,c,m}){
                    L.Vector3.TrySubtract(vertex.Position,in origin,out var local);local.TryToFloat3(out Unity.Mathematics.float3 p);disconnected.Add(p);
                }
                referenceMesh.Clear();referenceMesh.SetVertices(disconnected);referenceMesh.SetTriangles(new[]{1,2,0,2,3,0,4,5,8,5,6,8,6,7,8},0);referenceMesh.RecalculateNormals();
                Render();yield return null;unconnected=Capture("unconnected-input");}
                referenceMesh.Clear();referenceMesh.SetVertices(referencePositions);referenceMesh.SetTriangles(Array.ConvertAll(indices,i=>(int)i),0);referenceMesh.RecalculateNormals();
                referenceMesh.SetUVs(0,attributes.ConvertAll(attribute=>attribute.Uv));referenceMesh.SetNormals(attributes.ConvertAll(attribute=>attribute.Normal));
                Render();yield return null;var before=Capture("independent-reference");referenceGo.SetActive(false);
                L.Vector3.TryFromFloat3(new Vector3(renderOriginOffset,0,0),out var originShift);L.Vector3.TryAdd(in origin,in originShift,out var gpuOrigin);
                gpu=regular?VirtualGeometrySharedGpuView.CreateParts(pool,snapshot,in gpuOrigin,camera.GetEntityId(),1,attributes.ToArray(),partInputs.ToArray(),1024*1024,1e-6):
                    VirtualGeometrySharedGpuView.Create(pool,snapshot,in gpuOrigin,camera.GetEntityId(),1,attributes.ToArray(),indices,1024*1024,1e-6);
                int offset=0;
                foreach(var region in new[]{left,right}){
                    for(int triangle=0;triangle<region.IndexCount/3;triangle++){
                        Assert.That(gpu.TryGetLocalTriangle(region.PageId,triangle,out var contact),Is.True);
                        Assert.That(contact.Generation,Is.EqualTo(snapshot.Generation));Assert.That(contact.Lod,Is.EqualTo(region.Lod));Assert.That(contact.Origin,Is.EqualTo(gpuOrigin));
                        int firstIndex=offset+triangle*3;
                        Assert.That(contact.PositionA,Is.EqualTo(referencePositions[(int)indices[firstIndex]]-new Vector3(renderOriginOffset,0,0)));
                        Assert.That(contact.PositionB,Is.EqualTo(referencePositions[(int)indices[firstIndex+1]]-new Vector3(renderOriginOffset,0,0)));
                        Assert.That(contact.PositionC,Is.EqualTo(referencePositions[(int)indices[firstIndex+2]]-new Vector3(renderOriginOffset,0,0)));
                    }
                    offset+=region.IndexCount;
                }
                if(regular){Assert.That(gpu.Parts.Count,Is.EqualTo(2));Assert.That(gpu.Parts[0].Page.IndexBuffer,Is.SameAs(gpu.Parts[1].Page.IndexBuffer));Assert.That(gpu.IndexTemplateBytes,Is.EqualTo(1536));}
                provider=new Provider{Camera=camera,View=gpu,Material=material,Placement=Matrix4x4.Translate(new Vector3(renderOriginOffset,0,0))};VirtualGeometryDrawableProviders.Add(provider);
                Render();yield return null;var after=Capture("shared-vg");
                int foreground=0,different=0;for(int i=0;i<after.Length;i++){if(after[i].r>100){foreground++;}if(!after[i].Equals(before[i])){different++;}}
                int missingBefore=0;if(!planet&&!regular){for(int i=0;i<before.Length;i++){if(before[i].r>100&&unconnected[i].r<50){missingBefore++;}}
                Assert.That(missingBefore,Is.GreaterThan(100),"The broken coarse/fine input must reproduce a visible gap.");}
                Assert.That(provider.Draws,Is.GreaterThan(0));Assert.That(foreground,Is.GreaterThan(planet?100:9000),"An empty background cannot pass.");Assert.That(different,Is.Zero,"Shared index geometry must have exactly the independent mesh coverage.");
                long ownedGpuBytes=gpu.OwnedGpuBytes;
                if(measure){
                    independentPages=new VirtualGeometryGpuPage[partInputs.Count];provider.IndependentPages=independentPages;
                    yield return Measure(camera,target,referenceGo,provider,pool,snapshot,gpuOrigin,attributes.ToArray(),partInputs.ToArray(),referencePositions,before,directory);
                }
                GraphicsBuffer retainedIndex=null;
                if(regular){
                    secondCameraGo=new GameObject("Shared template second camera");var second=secondCameraGo.AddComponent<Camera>();second.CopyFrom(camera);second.enabled=false;second.transform.SetPositionAndRotation(camera.transform.position,camera.transform.rotation);
                    secondGpu=VirtualGeometrySharedGpuView.CreateParts(pool,snapshot,in gpuOrigin,second.GetEntityId(),2,attributes.ToArray(),partInputs.ToArray(),1024*1024,1e-6);
                    retainedIndex=secondGpu.Page.IndexBuffer;Assert.That(gpu.Page.IndexBuffer,Is.SameAs(retainedIndex));
                    provider.Camera=second;provider.View=secondGpu;
                    RenderPipeline.SubmitRenderRequest(second,new RenderPipeline.StandardRequest{destination=target});GL.Flush();yield return null;
                    var secondImage=Capture("second-camera");for(int i=0;i<secondImage.Length;i++){Assert.That(secondImage[i],Is.EqualTo(before[i]));}
                }
                VirtualGeometryDrawableProviders.Remove(provider);provider=null;
                if(!regular){gpu.AfterSubmission();}snapshot.Dispose();gpu.Dispose();double deadline=Time.realtimeSinceStartupAsDouble+15;
                while(!gpu.Released&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
                Assert.That(gpu.Released,Is.True);
                if(regular){
                    Assert.That(retainedIndex.IsValid(),Is.True,"A surviving camera/page still owns the common index template.");Assert.That(snapshot.Released,Is.False);
                    secondGpu.AfterSubmission();secondGpu.Dispose();deadline=Time.realtimeSinceStartupAsDouble+15;
                    while(!secondGpu.Released&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
                    Assert.That(secondGpu.Released,Is.True);Assert.That(retainedIndex.IsValid(),Is.False,"The last proven camera completion releases the template.");
                }
                Assert.That(snapshot.Released,Is.True);Assert.That(pool.ResidentVertexCount,Is.Zero);
                Assert.That(VirtualGeometrySharedGpuView.LiveOwnerCount,Is.EqualTo(ownersBefore));
                long independentBytes=(long)referenceMesh.GetVertexBufferStride(0)*referenceMesh.vertexCount+(long)referenceMesh.GetIndexCount(0)*4;
                File.WriteAllText(directory+"/result.txt","Passed: normal VG Feature, shared positions, Logical origin 1e20, foreground="+foreground+", differentPixels="+different+", missingPixelsBefore="+missingBefore+", independentVertices="+referencePositions.Count+", canonicalVertices="+snapshot.VertexCount+", indices="+snapshot.IndexCount+", geometryBytes="+gpu.GeometryBytes+", ownedGpuBytes="+ownedGpuBytes+", indexTemplateBytes="+gpu.IndexTemplateBytes+", referenceGeometryBytes="+independentBytes+", maximumPositionErrorMeters="+gpu.MaximumPositionErrorMeters);
            }finally{
                if(provider!=null){VirtualGeometryDrawableProviders.Remove(provider);}gpu?.Drain();secondGpu?.Drain();snapshot?.Dispose();
                if(independentPages!=null){foreach(var page in independentPages){page?.Dispose();}}
                if(referenceGo!=null){UnityEngine.Object.DestroyImmediate(referenceGo);}if(cameraGo!=null){UnityEngine.Object.DestroyImmediate(cameraGo);}if(secondCameraGo!=null){UnityEngine.Object.DestroyImmediate(secondCameraGo);}if(referenceMesh!=null){UnityEngine.Object.DestroyImmediate(referenceMesh);}
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}if(pixels!=null){UnityEngine.Object.DestroyImmediate(pixels);}if(material!=null){UnityEngine.Object.DestroyImmediate(material);}if(shader!=null){UnityEngine.Object.DestroyImmediate(shader);}
            }
        }
        [Serializable] private sealed class Timing{
            public string status;public int samples;public double medianMs,p95Ms,minimumMs,maximumMs;
            internal Timing(List<double> values){
                samples=values.Count;status=samples>0?"Measured":"Unavailable";
                if(samples==0){return;}values.Sort();minimumMs=values[0];maximumMs=values[values.Count-1];medianMs=values[values.Count/2];p95Ms=values[Math.Min(values.Count-1,(int)Math.Ceiling(values.Count*.95)-1)];
            }
        }
        [Serializable] private sealed class Performance{
            public string scope,device,api,gpuTimingReason,generationScope;
            public int width,height;public bool gpuRecorderSupported;
            public long independentVgGeometryBytes,independentVgOwnedGpuBytes;
            public int independentVgCoverageDifferences,independentVgColorDifferences,maximumColorDifference;
            public Timing independentPreparedUploadCpu,sharedPreparedUploadCpu,independentCameraSubmitCpu,sharedCameraSubmitCpu,independentCameraGpu,sharedCameraGpu;
        }
        private static IEnumerator Measure(Camera camera,RenderTexture target,GameObject reference,Provider provider,VirtualGeometrySharedVertexPool pool,
            VirtualGeometrySharedSnapshot snapshot,L.Vector3 origin,VirtualGeometrySharedAttribute[] attributes,VirtualGeometrySharedGpuPart[] parts,List<Vector3> positions,Color32[] nativeReference,string directory){
            var independentUpload=new List<double>();var sharedUpload=new List<double>();
            var topologies=new VirtualGeometryPage[parts.Length];
            for(int part=0;part<parts.Length;part++){
                var input=parts[part];int count=(part+1<parts.Length?parts[part+1].VertexBase:attributes.Length)-input.VertexBase;
                var vertices=new VirtualGeometryPackedVertex[count];Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=-low;
                for(int i=0;i<count;i++){int at=input.VertexBase+i;vertices[i]=new VirtualGeometryPackedVertex(positions[at],attributes[at].Normal,attributes[at].Uv);low=Vector3.Min(low,positions[at]);high=Vector3.Max(high,positions[at]);}
                Vector3 center=(low+high)*.5f;float radius=0;foreach(var v in vertices){radius=Math.Max(radius,Vector3.Distance(center,v.Position));}
                var cluster=new VirtualGeometryCluster{BoundsCenter=center,BoundsRadius=radius,FirstIndex=0,IndexCount=(uint)input.Indices.Length,PageId=0,MaterialSlot=0,Parent=-1,ChildStart=0};
                var node=new VirtualGeometryHierarchyNode{BoundsCenter=center,BoundsRadius=radius,FirstCluster=0,ClusterCount=1,PageId=0,MaterialSlot=0,Level=0};
                topologies[part]=new VirtualGeometryPage(vertices,input.Indices,new[]{cluster},new[]{node},Array.Empty<uint>(),new uint[]{0},1,new Bounds(center,high-low));
                provider.IndependentPages[part]=VirtualGeometryGpuPage.Load(topologies[part]);provider.IndependentPages[part].AssetBuilderVersion=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;
            }
            double Elapsed(long start)=>(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            for(int i=0;i<20;i++){
                var baseline=new VirtualGeometryGpuPage[parts.Length];VirtualGeometrySharedGpuView temporary=null;
                try{
                    long started=System.Diagnostics.Stopwatch.GetTimestamp();for(int part=0;part<parts.Length;part++){baseline[part]=VirtualGeometryGpuPage.Load(topologies[part]);}
                    double duration=Elapsed(started);if(i>=4){independentUpload.Add(duration);}
                    started=System.Diagnostics.Stopwatch.GetTimestamp();temporary=VirtualGeometrySharedGpuView.CreateParts(pool,snapshot,in origin,camera.GetEntityId(),100+i,attributes,parts,1024*1024,1e-6);
                    duration=Elapsed(started);if(i>=4){sharedUpload.Add(duration);}
                }finally{temporary?.Drain();foreach(var page in baseline){page?.Dispose();}}
            }
            var cpu=new[]{new List<double>(),new List<double>()};var gpu=new[]{new List<double>(),new List<double>()};
            var samplers=new[]{UnityEngine.Profiling.CustomSampler.Create("SharedConnectionIndependentCamera",true),UnityEngine.Profiling.CustomSampler.Create("SharedConnectionVgCamera",true)};
            var recorders=Array.ConvertAll(samplers,s=>s.GetRecorder());foreach(var recorder in recorders){recorder.enabled=true;}
            var commands=new CommandBuffer{name="Shared connection timing"};
            try{
                for(int iteration=0;iteration<44;iteration++){
                    for(int phase=0;phase<2;phase++){
                        int mode=(iteration+phase)%2;reference.SetActive(false);provider.Camera=camera;provider.IndependentMode=mode==0;
                        commands.Clear();commands.BeginSample(samplers[mode]);long started=System.Diagnostics.Stopwatch.GetTimestamp();Graphics.ExecuteCommandBuffer(commands);
                        RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                        commands.Clear();commands.EndSample(samplers[mode]);Graphics.ExecuteCommandBuffer(commands);GL.Flush();
                        if(iteration>=12){cpu[mode].Add(Elapsed(started));}
                        yield return null;
                        if(iteration>=12&&SystemInfo.supportsGpuRecorder){for(int n=0;n<2;n++){if(recorders[n].gpuSampleBlockCount==1&&recorders[n].gpuElapsedNanoseconds>0){gpu[n].Add(recorders[n].gpuElapsedNanoseconds/1e6);}}}
                    }
                }
            }finally{commands.Dispose();foreach(var recorder in recorders){recorder.enabled=false;}reference.SetActive(false);provider.Camera=camera;provider.IndependentMode=false;}
            provider.IndependentMode=true;RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});GL.Flush();yield return null;
            var previous=RenderTexture.active;var image=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false,true);Color32[] independent;
            try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();independent=image.GetPixels32();File.WriteAllBytes(directory+"/independent-vg.png",image.EncodeToPNG());}
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);provider.IndependentMode=false;}
            int coverage=0,different=0,maximum=0;
            for(int i=0;i<independent.Length;i++){
                if((independent[i].r>100)!=(nativeReference[i].r>100)){coverage++;}
                int delta=Math.Max(Math.Abs(independent[i].r-nativeReference[i].r),Math.Max(Math.Abs(independent[i].g-nativeReference[i].g),Math.Abs(independent[i].b-nativeReference[i].b)));maximum=Math.Max(maximum,delta);if(delta>0){different++;}Assert.That(delta,Is.LessThanOrEqualTo(1),"Existing packed VG color must match within one 8-bit channel step.");
            }
            Assert.That(coverage,Is.Zero,"The existing independent VG comparison must draw the same geometry.");
            long geometryBytes=0,ownedBytes=0;var ownedBuffers=new HashSet<GraphicsBuffer>();
            foreach(var page in provider.IndependentPages){
                geometryBytes+=(long)page.VertexBuffer.count*page.VertexBuffer.stride+(long)page.IndexBuffer.count*page.IndexBuffer.stride;ownedBytes+=page.BatchBytes;
                foreach(var buffer in new[]{page.VertexBuffer,page.IndexBuffer,page.ClusterBuffer,page.NodeBuffer,page.GroupLinkBuffer,page.LevelNodeBuffer,page.ChunkBuffer,page.LevelStartBuffer,page.MaterialRangeBuffer,page.PageResidencyBuffer,page.PageTableBuffer,page.LegacyDebugBuffer,page.ArgumentsBuffer}){if(buffer!=null&&buffer.IsValid()){ownedBuffers.Add(buffer);}}
            }
            foreach(var buffer in ownedBuffers){ownedBytes+=(long)buffer.count*buffer.stride;}
            var result=new Performance{scope="Unity Editor; existing independent packed VG versus shared VG; 2 regular 8x8-quad pages each; 128x128; same provider/material/camera; alternate A/B order; 12 warm-up pairs and 32 recorded pairs; screenshots excluded from timings",
                device=SystemInfo.graphicsDeviceName,api=SystemInfo.graphicsDeviceType.ToString(),width=128,height=128,gpuRecorderSupported=SystemInfo.supportsGpuRecorder,
                generationScope="CPU creation/upload from prepared vertices and indices, 4 warm-ups + 16 samples; independent VG includes existing vertex compression and page metadata; shared snapshot and common index cache already resident; procedural height generation and CPU publication excluded",
                independentVgGeometryBytes=geometryBytes,independentVgOwnedGpuBytes=ownedBytes,independentVgCoverageDifferences=coverage,independentVgColorDifferences=different,maximumColorDifference=maximum,
                gpuTimingReason=gpu[0].Count>0&&gpu[1].Count>0?"CustomSampler GPU timestamps spanning complete camera render requests; three-frame delayed recorder; includes camera overhead":"No valid per-camera GPU timestamp pairs returned; CPU submit time is not GPU time",
                independentPreparedUploadCpu=new Timing(independentUpload),sharedPreparedUploadCpu=new Timing(sharedUpload),independentCameraSubmitCpu=new Timing(cpu[0]),sharedCameraSubmitCpu=new Timing(cpu[1]),independentCameraGpu=new Timing(gpu[0]),sharedCameraGpu=new Timing(gpu[1])};
            File.WriteAllText(directory+"/timings.json",JsonUtility.ToJson(result,true));
            yield return ConnectedPreparedPerformance.Measure(camera,target,provider.Material,pool,provider.View,origin,attributes,parts,topologies,positions,nativeReference,
                usePooled=>{provider.IndependentMode=false;provider.Camera=usePooled?null:camera;},directory);
        }
    }
    public sealed class SharedVertexPerformanceMeasurements{
        [UnityTest] public IEnumerator CompareTheSamePreparedRegularGeometryAndCamera(){yield return SharedVertexGpuTests.Run(0,false,true,true);}
    }
}
