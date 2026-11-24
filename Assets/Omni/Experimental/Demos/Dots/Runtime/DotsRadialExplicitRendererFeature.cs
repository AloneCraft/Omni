using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.Development.DotsRadial
{
    /// <summary>
    /// Entities Graphicsが実行時に拒否した3D ShaderをEntity所有recordから描画します。
    /// </summary>
    public sealed class DotsRadialExplicitRendererFeature : ScriptableRendererFeature
    {
        private sealed class DrawPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public bool Transparent;
                internal Omni.RadialGlobalRenderSystem.SharedCameraPacket CameraPacket;
            }

            private readonly bool transparent;

            internal DrawPass(bool transparent)
            {
                this.transparent = transparent;
                renderPassEvent = transparent
                    ? RenderPassEvent.AfterRenderingTransparents
                    : RenderPassEvent.AfterRenderingOpaques;
                profilingSampler = new ProfilingSampler(
                    transparent
                        ? "DOTS Radial Explicit Transparent"
                        : "DOTS Radial Explicit Opaque");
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

                string passName = transparent
                    ? "DOTS Radial Explicit Transparent"
                    : "DOTS Radial Explicit Opaque";
                using (var builder = renderGraph.AddRasterRenderPass<PassData>(
                           passName, out PassData passData, profilingSampler))
                {
                    passData.Transparent = transparent;
                    passData.CameraPacket = cameraPacket;
                    builder.SetRenderAttachment(
                        resources.activeColorTexture, 0, AccessFlags.Write);
                    if (resources.activeDepthTexture.IsValid())
                    {
                        builder.SetRenderAttachmentDepth(
                            resources.activeDepthTexture, AccessFlags.ReadWrite);
                    }

                    // Draw records are external Entity data, so RenderGraph cannot infer them.
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (
                        PassData data, RasterGraphContext context) =>
                    {
                        DotsRadialBootstrap.AppendExplicitDrawCommands(
                            context.cmd, data.Transparent, in data.CameraPacket);
                    });
                }
            }
        }

        private DrawPass opaquePass;
        private DrawPass transparentPass;

        /// <inheritdoc />
        public override void Create()
        {
            opaquePass = new DrawPass(false);
            transparentPass = new DrawPass(true);
        }

        /// <inheritdoc />
        public override void AddRenderPasses(
            ScriptableRenderer renderer,
            ref RenderingData renderingData)
        {
            if (!DotsRadialBootstrap.OwnsRenderCamera(renderingData.cameraData.camera))
            {
                return;
            }

            opaquePass ??= new DrawPass(false);
            transparentPass ??= new DrawPass(true);
            renderer.EnqueuePass(opaquePass);
            renderer.EnqueuePass(transparentPass);
        }
    }
}
