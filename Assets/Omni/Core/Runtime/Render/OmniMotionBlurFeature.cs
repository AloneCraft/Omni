using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Omni.Rendering
{
    /// <summary>
    /// 奥行きを見るモーションブラー(<see cref="OmniMotionBlur"/> の Volume 設定が有効なカメラだけ)。
    /// ポストエフェクトの前に、付けたマテリアル(Fullscreen の Shader Graph、URP 標準の深度の書き方)を 1 回の全画面処理で描く。
    /// Graph へは、元の色を _BlitTexture、動きを _MotionVectorTexture、深度を _CameraDepthTexture、強さ・上限・標本数を _BlurSettings で渡す。
    /// Radial のときは、Omni の切り替え(Renderer Feature が持つマテリアルも対象)が変換した Graph へ差し替える。
    /// マテリアルが無いときは何もしない。URP の Motion Blur と同じく Game の Camera だけで働く。
    /// </summary>
    public sealed class OmniMotionBlurFeature : ScriptableRendererFeature
    {
        /// <summary>
        /// 確認用の強調(Editor のメニューから切り替える)。オンの間は Volume の値の代わりに、強さ 1(1 フレームの動きの全長)と
        /// 最大の長さ画面の 5%、標本数 16 を使う。製品の見た目には使わない。
        /// </summary>
        public static bool DebugExaggerate;
        public const float DebugIntensity = 1f, DebugClamp = 0.05f;
        public const int DebugSamples = 16;

        /// <summary>
        /// 確認用の差し替え(Editor の自動操作から設定する)。null でなければ、付けたマテリアルの代わりにこの Fullscreen の Shader Graph で描く
        /// (変換前と変換後の Graph を見比べるときなど)。製品の見た目には使わない。
        /// </summary>
        public static Shader DebugReplacementShader;

        /// <summary>
        /// 描くマテリアル(Fullscreen の Shader Graph)。中身の値は書き換えず、入力は毎回 MaterialPropertyBlock で渡す。
        /// </summary>
        [SerializeField] private Material blurMaterial;
        private Material replacementMaterial;
        private BlurPass pass;

        public override void Create()
        {
            this.pass = new BlurPass();
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (this.pass == null) { return; }
            if (renderingData.cameraData.cameraType != CameraType.Game || !renderingData.cameraData.postProcessEnabled) { return; }
            var settings = VolumeManager.instance.stack.GetComponent<OmniMotionBlur>();
            if (settings == null || !settings.IsActive()) { return; }
            Material used = this.blurMaterial;
            if (DebugReplacementShader != null)
            {
                if (this.replacementMaterial == null || this.replacementMaterial.shader != DebugReplacementShader)
                {
                    CoreUtils.Destroy(this.replacementMaterial);
                    this.replacementMaterial = CoreUtils.CreateEngineMaterial(DebugReplacementShader);
                }
                used = this.replacementMaterial;
            }
            if (used == null) { return; }
            int drawPass = used.FindPass("DrawProcedural");
            if (drawPass < 0) { return; }
            this.pass.Setup(used, drawPass, settings);
            renderer.EnqueuePass(this.pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(this.replacementMaterial); this.replacementMaterial = null;
        }

        private sealed class BlurPass : ScriptableRenderPass
        {
            private static readonly int BlitTextureId = Shader.PropertyToID("_BlitTexture");
            private static readonly int BlitScaleBiasId = Shader.PropertyToID("_BlitScaleBias");
            private static readonly int MotionId = Shader.PropertyToID("_MotionVectorTexture");
            private static readonly int DepthId = Shader.PropertyToID("_CameraDepthTexture");
            private static readonly int SettingsId = Shader.PropertyToID("_BlurSettings");
            private Material material;
            private int drawPass;
            private Vector4 settings;

            private sealed class PassData
            {
                internal Material Material; internal int Pass; internal Vector4 Settings;
                internal TextureHandle Source, Motion, Depth;
            }

            public BlurPass()
            {
                this.renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                this.ConfigureInput(ScriptableRenderPassInput.Motion | ScriptableRenderPassInput.Depth);
            }

            public void Setup(Material material, int drawPass, OmniMotionBlur volume)
            {
                this.material = material;
                this.drawPass = drawPass;
                int samples = volume.quality.value == MotionBlurQuality.High ? 16 : volume.quality.value == MotionBlurQuality.Medium ? 12 : 8;
                // x = 強さ(シャッターの割合)、y = 動きの長さの上限(画面に対する割合)、z = 標本数(線ごと)。
                this.settings = DebugExaggerate
                    ? new Vector4(DebugIntensity, DebugClamp, DebugSamples, 0f)
                    : new Vector4(volume.intensity.value, volume.clamp.value, samples, 0f);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                TextureHandle depth = OmniCameraDepthSampling.GetPerspectiveDepth(frameData, resources);
                if (resources.isActiveTargetBackBuffer || !resources.motionVectorColor.IsValid() || !depth.IsValid()) { return; }
                TextureHandle color = resources.activeColorTexture;
                var sourceDescriptor = graph.GetTextureDesc(color);
                sourceDescriptor.name = "_OmniMotionBlurSource"; sourceDescriptor.clearBuffer = false; sourceDescriptor.msaaSamples = MSAASamples.None; sourceDescriptor.depthBufferBits = DepthBits.None;
                TextureHandle source = graph.CreateTexture(sourceDescriptor);
                graph.AddCopyPass(color, source, "Omni Motion Blur Copy");

                using (var builder = graph.AddRasterRenderPass<PassData>("Omni Motion Blur", out var data))
                {
                    data.Material = this.material; data.Pass = this.drawPass; data.Settings = this.settings;
                    data.Source = source; data.Motion = resources.motionVectorColor; data.Depth = depth;
                    builder.UseTexture(data.Source, AccessFlags.Read);
                    builder.UseTexture(data.Motion, AccessFlags.Read);
                    builder.UseTexture(data.Depth, AccessFlags.Read);
                    builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                    builder.AllowGlobalStateModification(false);
                    builder.SetRenderFunc(static (PassData input, RasterGraphContext context) =>
                    {
                        var block = context.renderGraphPool.GetTempMaterialPropertyBlock();
                        block.SetTexture(BlitTextureId, input.Source);
                        block.SetVector(BlitScaleBiasId, new Vector4(1f, 1f, 0f, 0f));
                        block.SetTexture(MotionId, input.Motion);
                        block.SetTexture(DepthId, input.Depth);
                        block.SetVector(SettingsId, input.Settings);
                        context.cmd.DrawProcedural(Matrix4x4.identity, input.Material, input.Pass, MeshTopology.Triangles, 3, 1, block);
                    });
                }
            }
        }
    }
}
