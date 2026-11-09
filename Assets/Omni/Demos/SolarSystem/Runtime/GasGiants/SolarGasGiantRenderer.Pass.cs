using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem
{
    internal sealed partial class SolarGasGiantRenderer
    {
        private sealed class GasPass:ScriptableRenderPass
        {
            private readonly SolarGasGiantRenderer owner;
            private readonly Material material;
            private sealed class Data { public Material Material;public TextureHandle Source,Volume,Motion,Depth; }
            internal GasPass(SolarGasGiantRenderer owner,Material material)
            {
                this.owner=owner;this.material=material;
                renderPassEvent=RenderPassEvent.BeforeRenderingPostProcessing;
                ConfigureInput(ScriptableRenderPassInput.Color|ScriptableRenderPassInput.Motion|ScriptableRenderPassInput.Depth);
            }
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frame)
            {
                var resources=frame.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){owner.Status="GasIntermediateColorUnavailable";return;}
                var color=resources.activeColorTexture;
                var depth=resources.cameraDepthTexture;
                if(!depth.IsValid()){owner.Status="GasCameraDepthUnavailable";return;}
                var desc=graph.GetTextureDesc(color);desc.name="Gas source";desc.clearBuffer=false;
                var source=graph.CreateTexture(desc);
                using(var builder=graph.AddRasterRenderPass<Data>("Gas scene copy",out var data))
                {
                    data.Source=color;builder.UseTexture(color,AccessFlags.Read);builder.SetRenderAttachment(source,0,AccessFlags.Write);
                    builder.SetRenderFunc((Data d,RasterGraphContext context)=>Blitter.BlitTexture(context.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                var cloudDesc=new TextureDesc(Mathf.Max(1,(desc.width+1)/2),Mathf.Max(1,(desc.height+1)/2))
                {colorFormat=GraphicsFormat.R16G16B16A16_SFloat,filterMode=FilterMode.Bilinear,clearBuffer=false,name="Gas half-resolution volume"};
                var cloud=graph.CreateTexture(cloudDesc);cloudDesc.name="Gas half-resolution physical motion";
                var motion=graph.CreateTexture(cloudDesc);
                using(var builder=graph.AddRasterRenderPass<Data>("Gas volume integration",out var data))
                {
                    data.Material=material;data.Source=source;data.Depth=depth;builder.UseTexture(source,AccessFlags.Read);builder.UseTexture(depth,AccessFlags.Read);
                    builder.SetRenderAttachment(cloud,0,AccessFlags.Write);builder.SetRenderAttachment(motion,1,AccessFlags.Write);
                    builder.SetRenderFunc((Data d,RasterGraphContext context)=>{d.Material.SetTexture("_GasDepth",d.Depth);Blitter.BlitTexture(context.cmd,d.Source,new Vector4(1,1,0,0),d.Material,0);});
                }
                using(var builder=graph.AddRasterRenderPass<Data>("Gas volume composite",out var data))
                {
                    data.Material=material;data.Source=source;data.Volume=cloud;
                    builder.UseTexture(source,AccessFlags.Read);builder.UseTexture(cloud,AccessFlags.Read);builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((Data d,RasterGraphContext context)=>
                    {d.Material.SetTexture("_GasVolume",d.Volume);Blitter.BlitTexture(context.cmd,d.Source,new Vector4(1,1,0,0),d.Material,1);});
                }
                if(resources.motionVectorColor.IsValid())
                {
                    using(var builder=graph.AddRasterRenderPass<Data>("Gas relative motion",out var data))
                    {
                        data.Material=material;data.Source=source;data.Motion=motion;
                        builder.UseTexture(source,AccessFlags.Read);builder.UseTexture(motion,AccessFlags.Read);
                        builder.SetRenderAttachment(resources.motionVectorColor,0,AccessFlags.ReadWrite);
                        builder.SetRenderFunc((Data d,RasterGraphContext context)=>
                        {d.Material.SetTexture("_GasVolumeMotion",d.Motion);Blitter.BlitTexture(context.cmd,d.Source,new Vector4(1,1,0,0),d.Material,2);});
                    }
                }
                owner.VolumeDraws++;
            }
        }
    }
}
