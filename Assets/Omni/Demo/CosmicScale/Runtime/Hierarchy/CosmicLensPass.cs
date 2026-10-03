using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.CosmicScale{
    /// <summary>
    /// 階層の Scene の重力レンズ（いて座A*）の描画パス。URP の資産には触れず、カメラごとに注入します（EarthToMoonAtmosphere と同じ方式）。
    /// 透明物体（銀河の体積など）を描いた後でカメラの色を _CosmicLensSource へ写し、その後で LightMode "CosmicLens" の物体
    /// （CosmicLensingBlackHole）だけを描きます。ブラックホールは曲げた光線の向きの画面の色を引くので、後ろにある他の段の天体
    /// （太陽の光点、銀河）が曲がって見えます。写した色にはブラックホール自身は入りません。
    /// <see cref="CosmicHierarchyDirector.LensActive"/> のときだけ注入します（他の場面では全画面のコピーを省く）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class CosmicLensPass:MonoBehaviour{
        public const string LightModeName="CosmicLens",SourceName="_CosmicLensSource";
        /// <summary>注入した回数（自動化の観測点）。</summary>
        public static int EnqueuedCount{get;private set;}
        public static int RecordedCount{get;private set;}
        [Tooltip("Edit モード（Scene View）でもレンズを描くか。有効にすると Edit モードの間、毎フレーム全カメラで画面を写します（既定は無効。Edit モードではブラックホールは描かれません）。")]
        [SerializeField]private bool m_InEditMode;
        [Tooltip("突入の場面（全画面の光線追跡）の材質（Hidden/Omni/CosmicScale/CosmicPlunge）。")]
        [SerializeField]private Material m_PlungeMaterial;
        public void ConfigureEditMode(bool enabled){this.m_InEditMode=enabled;}
        public void ConfigurePlunge(Material material){this.m_PlungeMaterial=material;}
        private Pass m_Pass;

        private void OnEnable(){this.m_Pass??=new Pass();RenderPipelineManager.beginCameraRendering+=this.BeginCamera;}
        private void OnDisable(){RenderPipelineManager.beginCameraRendering-=this.BeginCamera;}

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            bool plunge=Application.isPlaying&&CosmicHierarchyDirector.PlungeActive&&this.m_PlungeMaterial!=null&&camera.cameraType==CameraType.Game;
            bool lens=Application.isPlaying?CosmicHierarchyDirector.LensActive:this.m_InEditMode;
            if(!plunge&&!lens){return;}
            this.m_Pass.Lens=lens;
            this.m_Pass.Plunge=plunge?this.m_PlungeMaterial:null;
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            var data=camera.GetComponent<UniversalAdditionalCameraData>();
            ScriptableRenderer renderer=data!=null?data.scriptableRenderer:null;
            if(renderer==null&&camera.cameraType==CameraType.SceneView){
                UniversalRenderPipelineAsset asset=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                renderer=asset!=null?asset.scriptableRenderer:null;
            }
            if(renderer==null){return;}
            renderer.EnqueuePass(this.m_Pass);
            EnqueuedCount++;
        }

        private sealed class Pass:ScriptableRenderPass{
            // ShaderTagId は MonoBehaviour の静的初期化で作れない（TagToID の制限）ので、こちらの型に持ちます。
            private static readonly ShaderTagId LightMode=new ShaderTagId(LightModeName);
            private static readonly int SourceId=Shader.PropertyToID(SourceName);
            private sealed class CopyData{public TextureHandle Source;}
            private sealed class DrawData{public RendererListHandle List;}
            private sealed class PlungeData{public Material Material;}
            /// <summary>レンズのブラックホールを描くか。</summary>
            public bool Lens;
            /// <summary>突入の場面の材質（null なら描かない）。レンズの後に、不透明度で重ねて描きます。</summary>
            public Material Plunge;
            public Pass(){this.renderPassEvent=RenderPassEvent.AfterRenderingTransparents;}

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){return;}
                if(this.Lens){this.RecordLens(renderGraph,frameData,resources);}
                if(this.Plunge!=null){
                    // 突入: 画面全体を、自由落下するカメラから見た光線追跡で描き替えます（全画面の三角形、切り替えの間は重ねる）。
                    using(var builder=renderGraph.AddRasterRenderPass<PlungeData>("CosmicLens Plunge",out var plunge)){
                        plunge.Material=this.Plunge;
                        builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.ReadWrite);
                        builder.SetRenderFunc((PlungeData d,RasterGraphContext ctx)=>ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,0,MeshTopology.Triangles,3,1));
                    }
                }
                RecordedCount++;
            }

            private void RecordLens(RenderGraph renderGraph,ContextContainer frameData,UniversalResourceData resources){
                var renderingData=frameData.Get<UniversalRenderingData>();
                var cameraData=frameData.Get<UniversalCameraData>();
                var lightData=frameData.Get<UniversalLightData>();
                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                desc.name="CosmicLensSource";desc.clearBuffer=false;desc.msaaSamples=MSAASamples.None;desc.bindTextureMS=false;
                desc.filterMode=FilterMode.Bilinear;desc.wrapMode=TextureWrapMode.Clamp;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<CopyData>("CosmicLens Copy",out var data)){
                    data.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetGlobalTextureAfterPass(copy,SourceId);
                    builder.SetRenderFunc((CopyData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                DrawingSettings drawing=RenderingUtils.CreateDrawingSettings(LightMode,renderingData,cameraData,lightData,SortingCriteria.CommonTransparent);
                var filtering=new FilteringSettings(RenderQueueRange.all);
                var parameters=new RendererListParams(renderingData.cullResults,drawing,filtering);
                RendererListHandle list=renderGraph.CreateRendererList(parameters);
                using(var builder=renderGraph.AddRasterRenderPass<DrawData>("CosmicLens Black Hole",out var data)){
                    data.List=list;
                    builder.UseRendererList(list);
                    builder.UseTexture(copy,AccessFlags.Read);
                    if(resources.cameraDepthTexture.IsValid()){builder.UseTexture(resources.cameraDepthTexture,AccessFlags.Read);}
                    builder.UseAllGlobalTextures(true);
                    builder.SetRenderAttachment(color,0,AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Read);
                    builder.SetRenderFunc((DrawData d,RasterGraphContext ctx)=>ctx.cmd.DrawRendererList(d.List));
                }
            }
        }
    }
}
