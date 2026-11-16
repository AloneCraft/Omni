using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem
{
    internal sealed partial class SolarGasGiantRenderer
    {
        internal const long GpuBudgetBytes=64L*1024*1024;
        internal const int MaxVolumeDivisor=8;
        /// <summary>体積雲を描く解像度の段と、そのとき確保するGPUメモリ。</summary>
        internal readonly struct VolumePlan{
            internal readonly bool Fits;internal readonly int Divisor,Width,Height;internal readonly long Bytes;
            internal VolumePlan(bool fits,int divisor,int width,int height,long bytes){Fits=fits;Divisor=divisor;Width=width;Height=height;Bytes=bytes;}
        }
        /// <summary>
        /// 画面の大きさから、ノイズと合わせて上限（GpuBudgetBytes）に収まる最も細かい段を選ぶ。ふつうは縦横1/2。
        /// 収まらなければ1/3、1/4…と粗くし、1/MaxVolumeDivisorでも収まらないときだけ Fits=false（描かない）を返す。
        /// </summary>
        internal static VolumePlan PlanVolume(int colorWidth,int colorHeight,long noiseBytes){
            for(int divisor=2;divisor<=MaxVolumeDivisor;divisor++){
                int width=Mathf.Max(1,(colorWidth+divisor-1)/divisor),height=Mathf.Max(1,(colorHeight+divisor-1)/divisor);
                // 履歴4枚（色2・motion2）と今のフレームの2枚。どれもRGBA16F（1画素8バイト）。
                long bytes=(long)width*height*8*6;
                if(noiseBytes+bytes<=GpuBudgetBytes)return new VolumePlan(true,divisor,width,height,bytes);
            }
            return default;
        }
        /// <summary>SolarSystemの体積積分、履歴制限、合成と相対motion。履歴はCamera Component IDで分離する。</summary>
        private sealed class GasPass:ScriptableRenderPass,IDisposable
        {
            private readonly SolarGasGiantRenderer owner;private readonly Material material;
            private sealed class History:IDisposable{
                internal readonly RTHandle[] Color=new RTHandle[2],Motion=new RTHandle[2];
                internal int Width,Height,Frame=-1,Write;internal bool HasFrame,CanRead;
                public void Dispose(){for(int i=0;i<2;i++){Color[i]?.Release();Motion[i]?.Release();}}
            }
            private readonly Dictionary<EntityId,History> histories=new Dictionary<EntityId,History>();
            private readonly ProfilingSampler march=new ProfilingSampler("Solar Gas Fractal March"),resolve=new ProfilingSampler("Solar Gas History"),composite=new ProfilingSampler("Solar Gas Composite"),motion=new ProfilingSampler("Solar Gas Motion");
            private sealed class Data {internal Material Material;internal TextureHandle Source,Volume,Motion,Depth,HistoryColor,HistoryMotion;internal bool Valid;internal Vector4 Texel;}
            internal long AllocatedBytes{get;private set;}
            internal double GpuMilliseconds=>march.gpuElapsedTime+resolve.gpuElapsedTime+composite.gpuElapsedTime+motion.gpuElapsedTime;
            internal GasPass(SolarGasGiantRenderer owner,Material material){
                this.owner=owner;this.material=material;renderPassEvent=RenderPassEvent.BeforeRenderingPostProcessing;
                ConfigureInput(ScriptableRenderPassInput.Color|ScriptableRenderPassInput.Motion|ScriptableRenderPassInput.Depth);
                march.enableRecording=resolve.enableRecording=composite.enableRecording=motion.enableRecording=true;
            }
            private History GetHistory(EntityId key,int width,int height){
                // Directorの明示camera交換後に旧cameraの資源を保持しない。
                if(!histories.TryGetValue(key,out var state)){
                    foreach(var old in histories.Values)old.Dispose();histories.Clear();
                    state=new History();histories.Add(key,state);
                }
                if(state.Width!=width||state.Height!=height){
                    state.Dispose();state.Width=width;state.Height=height;state.Frame=-1;state.HasFrame=false;
                    for(int i=0;i<2;i++){
                        state.Color[i]=RTHandles.Alloc(width,height,colorFormat:GraphicsFormat.R16G16B16A16_SFloat,filterMode:FilterMode.Bilinear,name:"Gas color history "+i);
                        state.Motion[i]=RTHandles.Alloc(width,height,colorFormat:GraphicsFormat.R16G16B16A16_SFloat,filterMode:FilterMode.Point,name:"Gas motion/depth history "+i);
                    }
                }
                if(state.Frame!=Time.frameCount){state.Write=1-state.Write;state.CanRead=state.HasFrame;state.HasFrame=true;state.Frame=Time.frameCount;}
                return state;
            }
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frame){
                var resources=frame.Get<UniversalResourceData>();var camera=frame.Get<UniversalCameraData>().camera;
                if(resources.isActiveTargetBackBuffer){owner.Status="GasIntermediateColorUnavailable";return;}
                var depth=resources.cameraDepthTexture;
                if(!depth.IsValid()){owner.Status="GasCameraDepthUnavailable";return;}
                var color=resources.activeColorTexture;var desc=graph.GetTextureDesc(color);
                var plan=PlanVolume(desc.width,desc.height,owner.noiseBytes);
                if(!plan.Fits){
                    // 履歴を確保する前にやめ、持っていた履歴も返す。表面は体積雲が引き継ぐ前提で薄くなるので、
                    // その薄めも止めて、雲の中が抜けた絵にしない（このフレームの表面の描画は、この後に実行される）。
                    ReleaseHistories();Shader.SetGlobalFloat("_GasActiveBody",-1);owner.Status="GasGpuMemoryBudgetExceeded";return;
                }
                int width=plan.Width,height=plan.Height;
                var state=GetHistory(camera.GetEntityId(),width,height);
                // ノイズ＋縮小した履歴4枚＋縮小した今のフレーム2枚。画面の色はブレンドで直接合成し、全解像度の写しを持たない。
                AllocatedBytes=plan.Bytes;
                var historyColor=graph.ImportTexture(state.Color[1-state.Write]);var historyMotion=graph.ImportTexture(state.Motion[1-state.Write]);
                var resolvedColor=graph.ImportTexture(state.Color[state.Write]);var resolvedMotion=graph.ImportTexture(state.Motion[state.Write]);
                var half=new TextureDesc(width,height){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,filterMode=FilterMode.Bilinear,clearBuffer=false,name="Gas current radiance/transmittance"};
                var cloud=graph.CreateTexture(half);half.name="Gas current velocity/depth";var velocity=graph.CreateTexture(half);
                using(var builder=graph.AddRasterRenderPass<Data>("Gas fractal integration",out var d,march)){
                    // 積分は画面の色を読まない。Blitの入力には深度を渡す。
                    d.Material=material;d.Source=depth;d.Depth=depth;
                    builder.UseTexture(depth,AccessFlags.Read);
                    builder.SetRenderAttachment(cloud,0,AccessFlags.Write);builder.SetRenderAttachment(velocity,1,AccessFlags.Write);
                    builder.SetRenderFunc((Data data,RasterGraphContext c)=>{data.Material.SetTexture("_GasDepth",data.Depth);Blitter.BlitTexture(c.cmd,data.Source,new Vector4(1,1,0,0),data.Material,0);});
                }
                using(var builder=graph.AddRasterRenderPass<Data>("Gas bounded reprojection",out var d,resolve)){
                    d.Material=material;d.Source=cloud;d.Motion=velocity;d.HistoryColor=historyColor;d.HistoryMotion=historyMotion;
                    d.Valid=owner.HistoryValid&&state.CanRead;d.Texel=new Vector4(1f/width,1f/height,width,height);
                    builder.UseTexture(cloud,AccessFlags.Read);builder.UseTexture(velocity,AccessFlags.Read);builder.UseTexture(historyColor,AccessFlags.Read);builder.UseTexture(historyMotion,AccessFlags.Read);
                    builder.SetRenderAttachment(resolvedColor,0,AccessFlags.Write);builder.SetRenderAttachment(resolvedMotion,1,AccessFlags.Write);
                    builder.SetRenderFunc((Data data,RasterGraphContext c)=>{
                        data.Material.SetTexture("_GasCurrentMotion",data.Motion);data.Material.SetTexture("_GasHistoryColor",data.HistoryColor);data.Material.SetTexture("_GasHistoryMotion",data.HistoryMotion);
                        data.Material.SetFloat("_GasResolveHistory",data.Valid?1:0);data.Material.SetVector("_GasVolumeTexelSize",data.Texel);
                        Blitter.BlitTexture(c.cmd,data.Source,new Vector4(1,1,0,0),data.Material,3);
                    });
                }
                using(var builder=graph.AddRasterRenderPass<Data>("Gas volume composite",out var d,composite)){
                    // Shader側のブレンドで「画面×(1−不透明度)＋雲」を作るので、画面の色は読み込んだまま書き足す。
                    d.Material=material;d.Source=resolvedColor;d.Volume=resolvedColor;
                    builder.UseTexture(resolvedColor,AccessFlags.Read);builder.SetRenderAttachment(color,0,AccessFlags.ReadWrite);
                    builder.SetRenderFunc((Data data,RasterGraphContext c)=>{data.Material.SetTexture("_GasVolume",data.Volume);Blitter.BlitTexture(c.cmd,data.Source,new Vector4(1,1,0,0),data.Material,1);});
                }
                if(resources.motionVectorColor.IsValid())using(var builder=graph.AddRasterRenderPass<Data>("Gas relative motion",out var d,motion)){
                    d.Material=material;d.Source=resolvedMotion;d.Motion=resolvedMotion;
                    builder.UseTexture(resolvedMotion,AccessFlags.Read);builder.SetRenderAttachment(resources.motionVectorColor,0,AccessFlags.ReadWrite);
                    builder.SetRenderFunc((Data data,RasterGraphContext c)=>{data.Material.SetTexture("_GasVolumeMotion",data.Motion);Blitter.BlitTexture(c.cmd,data.Source,new Vector4(1,1,0,0),data.Material,2);});
                }
                owner.VolumeDraws++;
                // 上限に収めるために1/2より粗くしたときは、その段をStatusに残す。
                owner.Status=plan.Divisor==2?Backend:Backend+"/ReducedResolution1of"+plan.Divisor;
                if(MotionEvidenceTarget!=null&&MotionEvidenceCamera==camera){
                    var target=graph.ImportTexture(MotionEvidenceTarget);
                    using(var builder=graph.AddRasterRenderPass<Data>("Gas measured relative motion",out var d)){
                        d.Source=resolvedMotion;builder.UseTexture(resolvedMotion,AccessFlags.Read);builder.SetRenderAttachment(target,0,AccessFlags.Write);
                        builder.AllowPassCulling(false);
                        builder.SetRenderFunc((Data data,RasterGraphContext c)=>Blitter.BlitTexture(c.cmd,data.Source,new Vector4(1,1,0,0),0,false));
                    }
                    owner.MotionEvidenceFrame=Time.frameCount;
                }
            }
            private void ReleaseHistories(){foreach(var state in histories.Values)state.Dispose();histories.Clear();AllocatedBytes=0;}
            public void Dispose(){ReleaseHistories();}
        }
    }
}
