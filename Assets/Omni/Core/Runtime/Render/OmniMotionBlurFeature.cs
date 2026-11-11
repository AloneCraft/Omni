using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Omni.Rendering
{
    /// <summary>
    /// 奥行きを見るモーションブラー(<see cref="OmniMotionBlur"/> の Volume 設定が有効なカメラだけ)。
    /// ポストエフェクトの前に、カメラの色を Motion Vector と深度で再構成する(Hidden/Omni/Motion Blur)。
    /// 手順: タイルごとの最大の動き → 周囲 3×3 タイルの最大 → 再構成。URP の Motion Blur と同じく Game の Camera だけで働く。
    /// 再構成は前のフレームの深度(URP の <see cref="RawDepthHistory"/>)も読む。手前の物が後から来て奥を覆ったのか、
    /// 回る天体のように前から覆っていたのかを区別するため。履歴が無いフレームは、奥の色を手前の物へ混ぜない。
    /// </summary>
    public sealed class OmniMotionBlurFeature : ScriptableRendererFeature
    {
        /// <summary>
        /// 確認用の強調(Editor のメニューから切り替える)。オンの間は Volume の値の代わりに、強さ 1(1 フレームの動きの全長)と
        /// 最大の長さ画面の 5% を使う。画面が広いと最大の長さがタイルの届く範囲を超え、ぼけが途中で切れることがある。製品の見た目には使わない。
        /// </summary>
        public static bool DebugExaggerate;
        public const float DebugIntensity = 1f, DebugClamp = 0.05f;

        [SerializeField] private Shader shader;
        private Material material;
        private BlurPass pass;

        public override void Create()
        {
            if (this.shader == null) { this.shader = Shader.Find("Hidden/Omni/Motion Blur"); }
            this.pass = new BlurPass();
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (this.pass == null || this.shader == null) { return; }
            if (renderingData.cameraData.cameraType != CameraType.Game || !renderingData.cameraData.postProcessEnabled) { return; }
            var settings = VolumeManager.instance.stack.GetComponent<OmniMotionBlur>();
            if (settings == null || !settings.IsActive()) { return; }
            // 前のフレームの深度を URP に残してもらう(毎フレーム要求する。要求が無いと URP は写さない)。
            renderingData.cameraData.historyManager?.RequestAccess<RawDepthHistory>();
            if (this.material == null) { this.material = CoreUtils.CreateEngineMaterial(this.shader); }
            this.pass.Setup(this.material, settings);
            renderer.EnqueuePass(this.pass);
        }

        protected override void Dispose(bool disposing) { CoreUtils.Destroy(this.material); this.material = null; }

        private sealed class BlurPass : ScriptableRenderPass
        {
            /// <summary>タイルの大きさ(画素)。動きの長さがこれを超えると、タイルの外から届く物を見落とすことがある(周囲 3×3 タイルまでは見る)。</summary>
            private const int TileSize = 32;
            private static readonly int SourceId = Shader.PropertyToID("_OmniMBSource");
            private static readonly int MotionId = Shader.PropertyToID("_OmniMBMotion");
            private static readonly int DepthId = Shader.PropertyToID("_OmniMBDepth");
            private static readonly int PreviousDepthId = Shader.PropertyToID("_OmniMBPreviousDepth");
            private static readonly int HistoryId = Shader.PropertyToID("_OmniMBHistory");
            private static readonly int TileId = Shader.PropertyToID("_OmniMBTile");
            private static readonly int ParamsId = Shader.PropertyToID("_OmniMBParams");
            private static readonly int SizeId = Shader.PropertyToID("_OmniMBSize");
            private Material material;
            private Vector4 parameters;

            private sealed class StepData
            {
                internal Material Material; internal int Pass; internal Vector4 Parameters, Size;
                internal TextureHandle Source, Motion, Depth, PreviousDepth, Tile;
            }

            public BlurPass()
            {
                this.renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                this.ConfigureInput(ScriptableRenderPassInput.Motion | ScriptableRenderPassInput.Depth);
            }

            public void Setup(Material material, OmniMotionBlur settings)
            {
                this.material = material;
                int samples = settings.quality.value == MotionBlurQuality.High ? 16 : settings.quality.value == MotionBlurQuality.Medium ? 12 : 8;
                this.parameters = DebugExaggerate
                    ? new Vector4(DebugIntensity, DebugClamp, TileSize, 16)
                    : new Vector4(settings.intensity.value, settings.clamp.value, TileSize, samples);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var camera = frameData.Get<UniversalCameraData>();
                if (resources.isActiveTargetBackBuffer || !resources.motionVectorColor.IsValid() || !resources.cameraDepthTexture.IsValid()) { return; }
                RenderTextureDescriptor descriptor = camera.cameraTargetDescriptor;
                int width = descriptor.width, height = descriptor.height;
                int tilesX = (width + TileSize - 1) / TileSize, tilesY = (height + TileSize - 1) / TileSize;
                var size = new Vector4(width, height, tilesX, tilesY);

                var tileDescriptor = new TextureDesc(tilesX, tilesY) { colorFormat = GraphicsFormat.R16G16_SFloat, filterMode = FilterMode.Point, name = "_OmniMotionBlurTileMax" };
                TextureHandle tileMax = graph.CreateTexture(tileDescriptor);
                tileDescriptor.name = "_OmniMotionBlurNeighborMax";
                TextureHandle neighborMax = graph.CreateTexture(tileDescriptor);
                TextureHandle color = resources.activeColorTexture;
                var sourceDescriptor = graph.GetTextureDesc(color);
                sourceDescriptor.name = "_OmniMotionBlurSource"; sourceDescriptor.clearBuffer = false; sourceDescriptor.msaaSamples = MSAASamples.None; sourceDescriptor.depthBufferBits = DepthBits.None;
                TextureHandle source = graph.CreateTexture(sourceDescriptor);
                graph.AddCopyPass(color, source, "Omni Motion Blur Copy");

                // 前のフレームの深度。URP はこの pass より前(Transparent の後)に履歴を入れ替えるので、Previous が前のフレーム。
                // 大きさが今の画面と違う履歴(画面の大きさを変えた直後)は使わない。
                TextureHandle previousDepth = default;
                RTHandle history = camera.historyManager?.GetHistoryForRead<RawDepthHistory>()?.GetPreviousTexture();
                if (history != null && history.rt != null && history.rt.width == width && history.rt.height == height) { previousDepth = graph.ImportTexture(history); }

                this.AddStep(graph, "Omni Motion Blur Tile Max", 0, tileMax, default, resources.motionVectorColor, default, default, default, size);
                this.AddStep(graph, "Omni Motion Blur Neighbor Max", 1, neighborMax, default, default, default, default, tileMax, size);
                this.AddStep(graph, "Omni Motion Blur Reconstruct", 2, color, source, resources.motionVectorColor, resources.cameraDepthTexture, previousDepth, neighborMax, size);
            }

            private void AddStep(RenderGraph graph, string name, int pass, TextureHandle target, TextureHandle source, TextureHandle motion, TextureHandle depth, TextureHandle previousDepth, TextureHandle tile, Vector4 size)
            {
                using (var builder = graph.AddRasterRenderPass<StepData>(name, out var data))
                {
                    data.Material = this.material; data.Pass = pass; data.Parameters = this.parameters; data.Size = size;
                    data.Source = source; data.Motion = motion; data.Depth = depth; data.PreviousDepth = previousDepth; data.Tile = tile;
                    if (source.IsValid()) { builder.UseTexture(source, AccessFlags.Read); }
                    if (motion.IsValid()) { builder.UseTexture(motion, AccessFlags.Read); }
                    if (depth.IsValid()) { builder.UseTexture(depth, AccessFlags.Read); }
                    if (previousDepth.IsValid()) { builder.UseTexture(previousDepth, AccessFlags.Read); }
                    if (tile.IsValid()) { builder.UseTexture(tile, AccessFlags.Read); }
                    builder.SetRenderAttachment(target, 0, AccessFlags.Write);
                    builder.AllowGlobalStateModification(false);
                    builder.SetRenderFunc(static (StepData input, RasterGraphContext context) =>
                    {
                        var block = context.renderGraphPool.GetTempMaterialPropertyBlock();
                        block.SetVector(ParamsId, input.Parameters);
                        block.SetVector(SizeId, input.Size);
                        if (input.Source.IsValid()) { block.SetTexture(SourceId, input.Source); }
                        if (input.Motion.IsValid()) { block.SetTexture(MotionId, input.Motion); }
                        if (input.Depth.IsValid()) { block.SetTexture(DepthId, input.Depth); }
                        if (input.PreviousDepth.IsValid()) { block.SetTexture(PreviousDepthId, input.PreviousDepth); }
                        block.SetVector(HistoryId, new Vector4(input.PreviousDepth.IsValid() ? 1f : 0f, 0f, 0f, 0f));
                        if (input.Tile.IsValid()) { block.SetTexture(TileId, input.Tile); }
                        context.cmd.DrawProcedural(Matrix4x4.identity, input.Material, input.Pass, MeshTopology.Triangles, 3, 1, block);
                    });
                }
            }
        }
    }
}
