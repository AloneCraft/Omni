using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.World.Tests{
    /// <summary>テスト用呼出しに置換せず、通常URP FeatureからGPU record/count描画へ到達することを検証する。</summary>
    public sealed class PlanetGpuRenderConnectionTests{
        private static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private sealed class NormalsPass:ScriptableRenderPass{
            internal NormalsPass(){renderPassEvent=RenderPassEvent.BeforeRenderingOpaques;ConfigureInput(ScriptableRenderPassInput.Normal);}
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer data){}
        }
        private sealed class NormalsRequirement:ScriptableRendererFeature{
            private NormalsPass pass;
            internal int Calls;
            public override void Create(){pass=new NormalsPass();}
            public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData data){Calls++;renderer.EnqueuePass(pass);}
        }
        private const string ShaderSource=@"Shader ""Hidden/Omni/VGRecordConnection"" {
SubShader { Tags { ""RenderPipeline""=""UniversalPipeline"" } Cull Off
HLSLINCLUDE
#include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
struct Attributes {float3 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;};
struct Varyings {float4 positionCS:SV_POSITION;};
Varyings Vert(Attributes input){Varyings o;o.positionCS=TransformObjectToHClip(input.positionOS);return o;}
half4 Frag(Varyings input):SV_Target{return half4(1,1,1,1);}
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
        [UnityTest] public IEnumerator NormalFeatureDrawsGpuRecordsWithTheSameCoverageAsCpuIndexed(){yield return Run(0);yield return Run(2);}

        private static IEnumerator Run(int level){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU terrain record rendering unavailable");}
            var converted=VirtualGeometryShaderSource.Convert(ShaderSource,null,_=>null,true);Assert.That(converted.Error,Is.Null);
            Shader shader=null;Material material=null;PlanetHeightTerrainSource source=null;GameObject go=null,cameraGo=null,secondCameraGo=null,observerGo=null;RenderTexture target=null,observerTarget=null;Texture2D pixels=null;
            NormalsRequirement normals=null;List<ScriptableRendererFeature> runtimeFeatures=null;
            try{
                shader=ShaderUtil.CreateShaderAsset(converted.Source,true);Assert.That(ShaderUtil.ShaderHasError(shader),Is.False,string.Join("\n",Array.ConvertAll(ShaderUtil.GetShaderMessages(shader),m=>m.message)));
                material=new Material(shader);Assert.That(material.FindPass("VirtualGeometryForwardTerrain"),Is.GreaterThanOrEqualTo(0));
                go=new GameObject("VG normal GPU record connection"){layer=30};go.SetActive(false);source=go.AddComponent<PlanetHeightTerrainSource>();
                typeof(VirtualGeometryClusterSource).GetField("poolCapacity",Private).SetValue(source,128);typeof(PlanetHeightTerrainSource).GetField("workerCount",Private).SetValue(source,0);
                source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,10,level,8);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;source.Material=material;source.IndexedTerrain=true;source.Geomorph=true;if(level>0){source.ExactTerrainSlots=32;source.PackedTerrain=true;}go.SetActive(true);
                // EditModeのframe進行に生成を依存させず、比較前に有限な階層をすべて要求しておく。
                if(level>0){for(int face=0;face<6;face++){for(int c=0;c<4;c++){var child=PlanetCellKey.Root(face).Child(c);source.Request(in child,1);for(int d=0;d<4;d++){var leaf=child.Child(d);source.Request(in leaf,1);}}}typeof(PlanetLayerSource).GetMethod("FlushRequests",Private).Invoke(source,null);}

                cameraGo=new GameObject("VG normal GPU record camera");var camera=cameraGo.AddComponent<Camera>();camera.enabled=false;camera.transform.position=new Vector3(0,0,-24);camera.transform.LookAt(Vector3.zero);camera.cullingMask=1<<30;
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.nearClipPlane=.1f;camera.farClipPlane=100;camera.fieldOfView=60;camera.depthTextureMode=DepthTextureMode.DepthNormals;
                var renderer=camera.GetUniversalAdditionalCameraData().scriptableRenderer;
                runtimeFeatures=(List<ScriptableRendererFeature>)typeof(ScriptableRenderer).GetProperty("rendererFeatures",Private).GetValue(renderer);
                normals=ScriptableObject.CreateInstance<NormalsRequirement>();normals.Create();normals.SetActive(true);runtimeFeatures.Add(normals);
                target=new RenderTexture(128,128,24,RenderTextureFormat.ARGB32);target.Create();pixels=new Texture2D(128,128,TextureFormat.RGBA32,false,true);
                void Render(){
                    // EditModeの明示requestはPlayerのTime.frameCountを進めない。各提出の生成tickだけを試験で準備する。
                    typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",Private).SetValue(source,-1);
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});GL.Flush();
                }
                Color32[] Capture(){var previous=RenderTexture.active;try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,128,128),0,0);pixels.Apply();return pixels.GetPixels32();}finally{RenderTexture.active=previous;}}
                // 別の Camera(Editor の Scene ビューなど)が、このテストの Camera の後に描画して、source 全体の「直近の選択」(LastDrawnCells、DeepestSelectedLevel)を
                // 上書きする状況を、毎回同じ条件で作る。遠くの Camera は、細かい Cell を選ばず根の Cell だけを選ぶ。
                observerGo=new GameObject("VG distant observer camera");var observer=observerGo.AddComponent<Camera>();observer.CopyFrom(camera);observer.enabled=false;observer.cameraType=CameraType.SceneView;observer.transform.position=new Vector3(0,0,-20000);observer.transform.LookAt(Vector3.zero);
                observerTarget=new RenderTexture(16,16,24,RenderTextureFormat.ARGB32);observerTarget.Create();
                void RenderObserver(){RenderPipeline.SubmitRenderRequest(observer,new RenderPipeline.StandardRequest{destination=observerTarget});GL.Flush();}
                for(int i=0;i<16;i++){Render();RenderObserver();yield return null;}
                Debug.Log("VG normals requirement: calls="+normals.Calls+" active="+normals.isActive+" sameRenderer="+ReferenceEquals(renderer,camera.GetUniversalAdditionalCameraData().scriptableRenderer)+" retained="+runtimeFeatures.Contains(normals));
                // source 全体の「直近の選択」(LastDrawnCells、DeepestSelectedLevel)は、最後に収集した Camera の値で、別の Camera(Editor の Scene ビューなど)が描画すると
                // その Camera の値に変わる(待つ間に Scene ビューが遠くにあると、根の Cell だけ、または 0 になり、以前は最深階層が 0 で失敗した)。
                // このテスト自身の Camera の選択は、Camera ごとの選択で読む。描かれたことは、すぐ下の画素の確認が保証する。
                // Game Camera の統計(診断が「落ち着いたか」の判定に使う)は、Scene ビューと同じ種類の観測カメラが描画しても、このテストの Camera の値のまま。
                Assert.That(source.TryGetGameCameraStats(out int gameDrawn,out int gameNotReady,out int gameDeepest),Is.True);
                Assert.That(gameDrawn,Is.GreaterThan(0),"Game Camera の描いた Cell");Assert.That(gameNotReady,Is.Zero,"Game Camera に描けない Cell が残らない");
                if(level>0){Assert.That(gameDeepest,Is.GreaterThan(0),"Game Camera の選択が細かい Cell まで細分された");}
                var ownSelection=source.SelectedForCamera(camera);int ownDeepest=-1;for(int i=0;i<ownSelection.Count;i++){ownDeepest=Math.Max(ownDeepest,ownSelection[i].Level);}
                Assert.That(ownSelection.Count,Is.GreaterThan(0),"この Camera の選択");if(level>0){Assert.That(ownDeepest,Is.GreaterThan(0),"この Camera の選択が細かい Cell まで細分された");}var cpu=Capture();int lit=0;foreach(var p in cpu){if(p.r>200){lit++;}}Assert.That(lit,Is.GreaterThan(100),"background-only parity is not accepted");
                var directory=Path.Combine("TestResults","Geomorph","20261025-135846","normal-gpu-records");Directory.CreateDirectory(directory);File.WriteAllBytes(Path.Combine(directory,"level"+level+"-cpu.png"),pixels.EncodeToPNG());
                // SceneのPlay開始等で生じる、managed参照が残るUnity-nullを再現する。元Resources assetは破棄しない。
                foreach(var pair in new[]{("indexedRecordShader","VirtualGeometryTerrainRecords"),("indexedUsageShader","VirtualGeometryTerrainUsage")}){
                    var stale=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("VirtualGeometryCompute/"+pair.Item2));UnityEngine.Object.DestroyImmediate(stale);
                    Assert.That(ReferenceEquals(stale,null),Is.False);Assert.That(stale==null,Is.True);typeof(PlanetLayerSource).GetField(pair.Item1,Private).SetValue(source,stale);
                }
                source.CollectDrawDiagnostics=true;source.GpuTerrainRecords=true;long recordings=source.GpuTerrainRecordings;int beforeSubmissionCells=source.LastDrawnCells;Render();int submittedCells=source.LastDrawnCells;int submittedFrame=Time.frameCount;var gpu=Capture();Assert.That(source.GpuTerrainRecordings,Is.GreaterThan(recordings),"capture must come from the GPU Feature branch");yield return null;File.WriteAllBytes(Path.Combine(directory,"level"+level+"-gpu.png"),pixels.EncodeToPNG());
                double diagnosticDeadline=Time.realtimeSinceStartupAsDouble+15;
                while(!source.TryGetIndexedDrawDiagnostics(camera,out _,out _)&&Time.realtimeSinceStartupAsDouble<diagnosticDeadline){yield return null;}
                Assert.That(source.TryGetIndexedDrawDiagnostics(camera,out var diagnostics,out string diagnosticError),Is.True,diagnosticError);
                Debug.Log("VG diagnostic submission level="+level+" camera="+camera.GetEntityId()+" before="+beforeSubmissionCells+" submitted="+submittedCells+" current="+source.LastDrawnCells+" selected="+diagnostics.SelectedCells+" submittedFrame="+submittedFrame+" sampleFrame="+diagnostics.Frame+" currentFrame="+Time.frameCount);
                // 非同期sampleはこのCameraの提出時点と比較する。source全体の最新値は別Cameraや次の収集で更新される。
                Assert.That(diagnostics.SelectedCells,Is.EqualTo(submittedCells));Assert.That(diagnostics.SubmittedTriangles,Is.GreaterThan(0));
                Assert.That(source.GpuTerrainRecordings,Is.GreaterThan(0),"normal Feature did not enter GPU records: "+source.GpuTerrainRecordReason);
                int different=0;for(int i=0;i<cpu.Length;i++){if(cpu[i].r!=gpu[i].r||cpu[i].g!=gpu[i].g||cpu[i].b!=gpu[i].b){different++;}}
                Assert.That(different,Is.LessThanOrEqualTo(16),"matched coverage pixels");
                // GPU候補の公開も確認する。CPU seedだけが描けた場合をGPU成功へ数えない。
                var states=(System.Collections.IDictionary)typeof(PlanetLayerSource).GetField("indexedStates",Private).GetValue(source);var state=states[camera];
                var entries=(System.Collections.IList)state.GetType().GetField("GpuEntries").GetValue(state);bool published=false;
                var trace=new System.Text.StringBuilder("reason="+source.GpuTerrainRecordReason+" revision="+state.GetType().GetField("Revision").GetValue(state)+" context="+PlanetGpuTerrainDispatcher.Frame);
                foreach(var e in entries){foreach(var field in new[]{"Context","Revision","Readers","Valid","Graph"}){trace.Append(" "+field+"="+e.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(e));}}
                Debug.Log("VG record view trace: "+trace);
                Assert.That((long)state.GetType().GetField("GpuForwardRecordings").GetValue(state),Is.GreaterThan(0),"main camera Forward must use GPU records; "+trace);
                Assert.That((long)state.GetType().GetField("GpuPrepassRecordings").GetValue(state),Is.GreaterThan(0),"main camera depth pass must use GPU records; "+trace);
                foreach(var entry in entries){
                    var buffer=(GraphicsBuffer)entry.GetType().GetField("Selection",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(entry);var words=new uint[20];buffer.GetData(words);
                    if(words[18]==1&&words[17]>0){Assert.That(words[16],Is.Zero);published=true;}
                    int anchorCount=(int)entry.GetType().GetField("AnchorCount",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(entry);
                    var anchorBuffer=(GraphicsBuffer)entry.GetType().GetField("Anchors",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(entry);
                    Assert.That(anchorBuffer.count,Is.LessThan(128),"anchor buffer follows the shared working set, not pool capacity");
                    if(level>0){Assert.That(anchorCount,Is.LessThan((int)state.GetType().GetField("Count").GetValue(state)),"descendant cells share ancestors");}
                    Debug.Log("VG shared anchors level="+level+" cells="+state.GetType().GetField("Count").GetValue(state)+" anchors="+anchorCount+" capacity="+anchorBuffer.count+" uploadBytes="+(anchorCount*96));
                }
                bool depthDrawn=false;
                foreach(var entry in entries){var prepass=(PlanetIndexedBatch)entry.GetType().GetField("Prepass",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(entry);var arguments=new uint[10];prepass.Arguments.GetData(arguments);depthDrawn|=arguments[1]>0;}
                Assert.That(depthDrawn,Is.True,"prepass must submit visible grid instances");
                Assert.That(published,Is.True,"GPU publication must succeed, not just CPU seed fallback");
                Debug.Log("VG normal record connection level="+level+" covered="+lit+" changedPixels="+different+" recordViews="+source.GpuTerrainRecordings);
                var oldPool=(PlanetGpuTerrainPool)typeof(PlanetLayerSource).GetField("indexedGpuPool",Private).GetValue(source);uint oldEpoch=oldPool.Epoch;
                var oldVertices=source.PoolVertices;var oldIdentity=oldPool.Identity;long beforeRebuild=source.GpuTerrainRecordings;
                go.SetActive(false);
                if(!oldPool.IsDisposed){Assert.That(oldVertices.IsValid()&&oldIdentity.IsValid(),Is.True,"retiring buffers remain until the final fence");}
                double deadline=Time.realtimeSinceStartupAsDouble+15;while(!oldPool.IsDisposed&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
                Assert.That(oldPool.IsDisposed,Is.True);Assert.That(oldVertices.IsValid()||oldIdentity.IsValid(),Is.False);
                go.SetActive(true);for(int i=0;i<4;i++){Render();yield return null;}
                Assert.That(source.GpuTerrainRecordings,Is.GreaterThan(beforeRebuild));var newPool=(PlanetGpuTerrainPool)typeof(PlanetLayerSource).GetField("indexedGpuPool",Private).GetValue(source);
                Assert.That(newPool.Epoch,Is.Not.EqualTo(oldEpoch),"Rebuild cannot reuse the old pool identity");
                secondCameraGo=new GameObject("VG second record camera");var second=secondCameraGo.AddComponent<Camera>();second.CopyFrom(camera);second.enabled=false;second.transform.position=new Vector3(0,0,24);second.transform.LookAt(Vector3.zero);
                object secondState=null;bool secondForward=false;double secondDeadline=Time.realtimeSinceStartupAsDouble+15;
                while(!secondForward&&Time.realtimeSinceStartupAsDouble<secondDeadline){
                    typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",Private).SetValue(source,-1);
                    RenderPipeline.SubmitRenderRequest(second,new RenderPipeline.StandardRequest{destination=target});GL.Flush();yield return null;
                    var currentStates=(System.Collections.IDictionary)typeof(PlanetLayerSource).GetField("indexedStates",Private).GetValue(source);
                    if(currentStates.Contains(second)){secondState=currentStates[second];secondForward=(long)secondState.GetType().GetField("GpuForwardRecordings").GetValue(secondState)>0;}
                }
                Assert.That(secondForward,Is.True,"second camera must reach normal GPU Forward: "+source.GpuTerrainRecordReason+"; "+newPool.PendingDescription+"; fences="+newPool.PendingContextFences+"; held="+newPool.HeldViewCount+"; contexts="+PlanetGpuTerrainDispatcher.ContextSubmissions);
                var secondEntries=(System.Collections.IList)secondState.GetType().GetField("GpuEntries").GetValue(secondState);Assert.That(secondEntries.Count,Is.LessThanOrEqualTo(2));
                foreach(var entry in secondEntries){var owned=(PlanetGpuTerrainPool.View)entry.GetType().GetField("PoolView",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(entry);Assert.That(owned.Owner,Is.SameAs(newPool),"cameras share one Layer pool");}
                if(level==0){
                    source.IndexedTerrain=false;Render();yield return null;
                    double closed=Time.realtimeSinceStartupAsDouble+15;while(!newPool.IsDisposed&&Time.realtimeSinceStartupAsDouble<closed){yield return null;}
                    Assert.That(newPool.IsDisposed,Is.True,"disabling indexed terrain must retire the GPU owner, even if GPU records remain requested");
                    Assert.That(source.LastDrawnCells,Is.GreaterThan(0),"legacy draw coverage remains available");source.IndexedTerrain=true;
                }
                source.GpuTerrainRecords=false;Render();yield return null;Assert.That(source.IndexedTerrain,Is.True);Assert.That(source.LastDrawnCells,Is.GreaterThan(0));
            }finally{
                if(go!=null){UnityEngine.Object.DestroyImmediate(go);}AsyncGPUReadback.WaitAllRequests();PlanetGpuTerrainDispatcher.DrainForShutdown();
                if(normals!=null){runtimeFeatures?.Remove(normals);normals.Dispose();UnityEngine.Object.DestroyImmediate(normals);}
                if(observerGo!=null){UnityEngine.Object.DestroyImmediate(observerGo);}if(observerTarget!=null){observerTarget.Release();UnityEngine.Object.DestroyImmediate(observerTarget);}if(secondCameraGo!=null){UnityEngine.Object.DestroyImmediate(secondCameraGo);}if(cameraGo!=null){UnityEngine.Object.DestroyImmediate(cameraGo);}if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}if(pixels!=null){UnityEngine.Object.DestroyImmediate(pixels);}if(material!=null){UnityEngine.Object.DestroyImmediate(material);}if(shader!=null){UnityEngine.Object.DestroyImmediate(shader);}
            }
        }
    }
}
