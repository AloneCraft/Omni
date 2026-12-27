using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

[assembly: Omni.OmniRuntimeShaderLookup("Hidden/Universal Render Pipeline/CopyDepth", "Earth2 の地表を描いた後に、深度を写し直す")]

namespace Omni.Earth2{
    /// <summary>
    /// 地表の描く段(奥行きと法線の段、または色の段)。中身は <see cref="Earth2TerrainDraw"/> を呼ぶだけ。
    /// 奥行きの段は URP の奥行きの前処理の後(AfterRenderingPrePasses)。URP はその前に奥行きの画像(_CameraDepthTexture)を写し終えているので、
    /// 地表を描いた後に写し直す(VG の描画の機能の CopyDepthPass と同じ。画面の陰 SSAO・空の合成が地表の奥行きを読めるように)。
    /// 奥行きの段を使わない設定(<see cref="Earth2Surface.DepthPrepass"/> = false)では、色の段の後で写し直す。
    /// </summary>
    internal sealed class Earth2TerrainPass:ScriptableRenderPass{
        private readonly Earth2Surface owner;
        private readonly bool prepass;
        private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock standardProperties=new MaterialPropertyBlock();
        private readonly CopyDepthPass depthCopy;
        private const string PrepassName="Earth2 Terrain Prepass",ColorName="Earth2 Terrain";

        private sealed class PassData{
            public Earth2TerrainFrame Frame,StandardFrame;public Mesh Grid;public Material Material;public int Pass;public float Radius,Debug;public Texture Heights;public MaterialPropertyBlock Properties,StandardProperties;
        }

        public Earth2TerrainPass(Earth2Surface owner,bool prepass){
            this.owner=owner;this.prepass=prepass;
            this.renderPassEvent=prepass?RenderPassEvent.AfterRenderingPrePasses:RenderPassEvent.AfterRenderingOpaques;
            this.profilingSampler=new ProfilingSampler(prepass?PrepassName:ColorName);
            Shader copy=Shader.Find("Hidden/Universal Render Pipeline/CopyDepth");
            if(copy!=null){this.depthCopy=new CopyDepthPass(this.renderPassEvent,copy);}
        }

        public void Dispose(){this.depthCopy?.Dispose();}
        public void DisposeColor(){this.depthCopy?.Dispose();}

        public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
            var resources=frameData.Get<UniversalResourceData>();
            var cameraData=frameData.Get<UniversalCameraData>();
            Material material=this.owner.Material;
            if(material==null||this.owner.Grid==null){return;}
            Camera camera=cameraData.camera;
            // 変形後(実物)は、Scene View の比較表示が隠す指示を出していなければ描く。変形前は、比較表示が頼んだときだけ色の段で描く。
            bool radial=this.prepass||!Omni.ExternalDrawPaths.SuppressesComparisonTargets(camera);
            Earth2TerrainFrame frame=radial?this.owner.Prepare(camera,this.prepass):null;
            Earth2TerrainFrame standardFrame=!this.prepass&&Omni.ExternalDrawPaths.DrawsStandardComparison(camera)?this.owner.PrepareStandard(camera):null;
            if(frame==null&&standardFrame==null){return;}
            bool normals=this.prepass&&resources.cameraNormalsTexture.IsValid();
            string shaderPass=this.prepass?(normals?"Earth2DepthNormals":"Earth2Depth"):"Earth2Color";
            int pass=material.FindPass(shaderPass);
            if(pass<0){return;}
            using(var builder=renderGraph.AddRasterRenderPass<PassData>(this.prepass?PrepassName:ColorName,out PassData data,this.profilingSampler)){
                data.Frame=frame;data.StandardFrame=standardFrame;data.StandardProperties=this.standardProperties;data.Grid=this.owner.Grid;data.Material=material;data.Pass=pass;
                data.Radius=(float)this.owner.Radius;data.Debug=(float)this.owner.DebugView;data.Heights=this.owner.Heights!=null?this.owner.HeightTexture:null;data.Properties=this.properties;
                if(this.prepass){
                    if(normals){builder.SetRenderAttachment(resources.cameraNormalsTexture,0,AccessFlags.Write);}
                }else{
                    builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.Write);
                }
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(false);
                builder.SetRenderFunc(static (PassData d,RasterGraphContext context)=>{
                    if(d.Frame!=null){Earth2TerrainDraw.Draw(context.cmd,d.Frame,d.Grid,d.Material,d.Pass,d.Radius,d.Heights,d.Debug,d.Properties);}
                    if(d.StandardFrame!=null){Earth2TerrainDraw.Draw(context.cmd,d.StandardFrame,d.Grid,d.Material,d.Pass,d.Radius,d.Heights,d.Debug,d.StandardProperties);}
                });
            }
            // 奥行きの画像を写し直す: 奥行きの段で描いたときはその後、奥行きの段で描かないとき(Earth2Surface.DepthPrepass = false)は色の段の後。
            bool copyHere=this.prepass||!this.owner.DepthPrepass;
            if(copyHere&&this.depthCopy!=null&&resources.cameraDepthTexture.IsValid()&&resources.cameraDepthTexture!=resources.activeDepthTexture){
                this.depthCopy.Render(renderGraph,frameData,resources.cameraDepthTexture,resources.activeDepthTexture,true,"Earth2 Camera Depth Sync");
            }
        }
    }
}
