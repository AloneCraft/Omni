using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.Development.DotsRadial
{
    /// <summary>Entity所有の2D draw recordをRenderer2Dへ提出するDevelopment専用featureです。</summary>
    public sealed class DotsRadial2DRendererFeature : ScriptableRendererFeature
    {
        private sealed class DrawPass : ScriptableRenderPass
        {
            private static readonly GlobalKeyword ShapeLightKeyword =
                GlobalKeyword.Create("USE_SHAPE_LIGHT_TYPE_0");
            private static readonly int UnitySpriteColorId =
                Shader.PropertyToID("unity_SpriteColor");
            private static readonly int UnitySpritePropsId =
                Shader.PropertyToID("unity_SpriteProps");

            private sealed class PassData
            {
                internal Omni.RadialGlobalRenderSystem.SharedCameraPacket CameraPacket;
            }

            internal DrawPass()
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
                profilingSampler = new ProfilingSampler("DOTS Radial Renderer2D Adapter");
            }

            public override void RecordRenderGraph(
                RenderGraph renderGraph,
                ContextContainer frameData)
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                // 製品がこのCameraへ公開したpacketだけを描画基準にします。未公開のCameraで
                // Material既定値（世界原点・単位View行）へ縮退して描くことはしません。
                if (!resources.activeColorTexture.IsValid() || cameraData.camera == null ||
                    !Omni.RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                        cameraData.camera.GetEntityId(),
                        out Omni.RadialGlobalRenderSystem.SharedCameraPacket cameraPacket))
                {
                    return;
                }

                using (var builder = renderGraph.AddRasterRenderPass<PassData>(
                           "DOTS Radial Renderer2D Adapter", out PassData passData, profilingSampler))
                {
                    passData.CameraPacket = cameraPacket;
                    builder.SetRenderAttachment(
                        resources.activeColorTexture, 0, AccessFlags.Write);
                    if (resources.activeDepthTexture.IsValid())
                    {
                        builder.SetRenderAttachmentDepth(
                            resources.activeDepthTexture, AccessFlags.ReadWrite);
                    }

                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (
                        PassData data, RasterGraphContext context) =>
                    {
                        // Renderer2D disables the shape-light keywords after its normal
                        // renderer list. The entity-owned records use the same already
                        // bound light texture, so restore blend style 0 only for this pass.
                        context.cmd.SetKeyword(ShapeLightKeyword, true);
                        context.cmd.SetGlobalVector(UnitySpriteColorId, Vector4.one);
                        context.cmd.SetGlobalVector(
                            UnitySpritePropsId, new Vector4(1f, 1f, 0f, 0f));
                        DotsRadial2DBootstrap.AppendDrawCommands(
                            context.cmd, in data.CameraPacket);
                        context.cmd.SetKeyword(ShapeLightKeyword, false);
                    });
                }
            }
        }

        private DrawPass pass;

        /// <inheritdoc />
        public override void Create()
        {
            pass = new DrawPass();
        }

        /// <inheritdoc />
        public override void AddRenderPasses(
            ScriptableRenderer renderer,
            ref RenderingData renderingData)
        {
            if (!DotsRadial2DBootstrap.OwnsRenderCamera(renderingData.cameraData.camera))
            {
                return;
            }

            pass ??= new DrawPass();
            renderer.EnqueuePass(pass);
        }
    }
}
