using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>カメラの直線深度から、透視深度を読むシェーダー用の色テクスチャを作ります。</summary>
    internal sealed class OmniCameraDepthSampling : ContextItem
    {
        private static readonly int s_DepthSource = Shader.PropertyToID("_OmniLinearDepthSource");
        private static readonly int s_LinearRange = Shader.PropertyToID("_OmniDepthSampleLinearRange");
        private static readonly int s_PerspectiveRow = Shader.PropertyToID("_OmniDepthSamplePerspectiveRow");
        private static readonly int s_CameraDepthTexture = Shader.PropertyToID("_CameraDepthTexture");
        private static readonly int s_CameraLinearRange = Shader.PropertyToID("_RadialGlobal_LinearDepthRange");
        private static readonly CameraAttachmentPass s_CheckLinearAttachment = new(true);
        private static readonly CameraAttachmentPass s_UseRendererAttachment = new(false);
        private static readonly CameraCopyPass s_PrepassCopy = new(false);
        private static readonly CameraCopyPass s_PostEffectCopy = new(true);
        private static Material s_CopyMaterial;

#if UNITY_EDITOR
        internal static bool ForcePerspectiveDepthForTests { get; set; }
#endif

        private TextureHandle m_Source;
        private TextureHandle m_Perspective;
        private Vector4 m_LinearRange;
        private Vector4 m_PerspectiveRow;
        private bool m_LinearAttachment;

        public OmniCameraDepthSampling() { }

        public override void Reset()
        {
            this.m_Source = TextureHandle.nullHandle;
            this.m_Perspective = TextureHandle.nullHandle;
            this.m_LinearRange = default;
            this.m_PerspectiveRow = default;
            this.m_LinearAttachment = false;
        }

        private sealed class PassData
        {
            internal TextureHandle Source;
            internal Material Material;
            internal Vector4 LinearRange;
            internal Vector4 PerspectiveRow;
            internal RenderTextureSubElement SourceElement;
        }

        private sealed class PostEffectDepthData
        {
            internal TextureHandle Perspective;
            internal Material Material;
            internal int ShaderPass;
        }

        /// <summary>直線深度と標準 URP の読み取りを揃えられる Game カメラの描画経路を選びます。</summary>
        internal static bool TryPrepareCamera(Camera camera, out ScriptableRenderer renderer, out Vector4 range)
        {
            renderer = null;
            range = default;
#if UNITY_EDITOR
            if (ForcePerspectiveDepthForTests)
                return false;
#endif
            if (camera.cameraType != CameraType.Game || camera.stereoEnabled ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 ||
                !OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out renderer, out var rendererData) ||
                (rendererData.renderingMode != RenderingMode.Forward && rendererData.renderingMode != RenderingMode.ForwardPlus) ||
                rendererData.tileOnlyMode ||
                !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Render))
                return false;

            // 深度を共有するスタックは所有者を統一するまで既存のエンコードを維持します。
            if (camera.TryGetComponent(out UniversalAdditionalCameraData additional) &&
                (additional.renderType == CameraRenderType.Overlay || additional.cameraStack is { Count: > 0 }))
                return false;

            RenderTexture target = camera.targetTexture;
            if (target != null && (target.dimension != TextureDimension.Tex2D || target.format == RenderTextureFormat.Depth))
                return false;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline &&
                pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras)
                return false;

            // 直線深度のコピーは中間アタッチメントを必須とします。URP はその形式を Renderer から選びます。
            DepthFormat configured = rendererData.depthAttachmentFormat;
            GraphicsFormat attachment = configured == DepthFormat.Default
                ? CoreUtils.GetDefaultDepthStencilFormat() : (GraphicsFormat)configured;
            if (!IsLinearAttachmentFormat(attachment))
            {
                // 出力 RT だけが D24 の場合も、描画先は Renderer の形式に統一します。
                if (target != null && IsLinearAttachmentFormat(target.depthStencilFormat))
                    renderer.EnqueuePass(s_UseRendererAttachment);
                return false;
            }

            Matrix4x4 projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
            if (projection.m30 != 0f || projection.m31 != 0f || projection.m32 != -1f || projection.m33 != 0f ||
                !TryGetLinearRange(projection.GetRow(2), 1f, 0f, out range))
                return false;

            if (s_CopyMaterial == null)
                s_CopyMaterial = Resources.Load<Material>("OmniCameraPerspectiveDepthCopy");

            return s_CopyMaterial != null && s_CopyMaterial.shader.isSupported;
        }

        internal static void ScheduleCameraCopies(ScriptableRenderer renderer)
        {
            renderer.EnqueuePass(s_CheckLinearAttachment);
            renderer.EnqueuePass(s_PrepassCopy);
            renderer.EnqueuePass(s_PostEffectCopy);
        }

        internal static bool IsLinearAttachmentFormat(GraphicsFormat format)
            => format is GraphicsFormat.D24_UNorm or GraphicsFormat.D24_UNorm_S8_UInt;

        private sealed class CameraAttachmentPass : ScriptableRenderPass
        {
            private readonly bool m_CheckLinear;

            internal CameraAttachmentPass(bool checkLinear)
            {
                this.m_CheckLinear = checkLinear;
                this.renderPassEvent = RenderPassEvent.BeforeRendering;
                this.requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                if (!this.m_CheckLinear)
                    return;

                var depth = frame.Get<UniversalResourceData>().activeDepthTexture;
                bool linear = depth.IsValid() && IsLinearAttachmentFormat(graph.GetRenderTargetInfo(depth).format);
                frame.GetOrCreate<OmniCameraDepthSampling>().m_LinearAttachment = linear;
                if (linear)
                    return;

                // 万一 URP が別の形式を割り当てた場合は、最初の深度描画より前に全パスを透視深度へ戻します。
                using var builder = graph.AddRasterRenderPass<PassData>("Omni Camera Depth Format Fallback", out _);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData _, RasterGraphContext context) =>
                    context.cmd.SetGlobalVector(s_CameraLinearRange, Vector4.zero));
            }
        }

        private sealed class CameraCopyPass : ScriptableRenderPass
        {
            private readonly bool m_AfterTransparency;

            internal CameraCopyPass(bool afterTransparency)
            {
                this.m_AfterTransparency = afterTransparency;
                this.renderPassEvent = afterTransparency
                    ? RenderPassEvent.BeforeRenderingPostProcessing : RenderPassEvent.AfterRenderingPrePasses;
                if (!afterTransparency)
                {
                    this.ConfigureInput(ScriptableRenderPassInput.Depth);
                }
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var camera = frame.Get<UniversalCameraData>();
                if (!frame.Get<OmniCameraDepthSampling>().m_LinearAttachment ||
                    !RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.camera.GetEntityId(), out var packet) ||
                    !(packet.LinearDepthRange.w > 0f))
                    return;

                var resources = frame.Get<UniversalResourceData>();
                if (this.m_AfterTransparency)
                {
                    if (camera.postProcessEnabled && !TryRecordPostEffectDepth(graph, frame, resources, s_CopyMaterial))
                        Debug.LogError("[Omni] Unable to publish perspective depth for URP post-processing.", camera.camera);
                    return;
                }

                Vector4 split = packet.SplitProjection;
                Vector4 row = split.x > 0.5f ? new Vector4(0f, 0f, split.z, split.w)
                    : GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(), true).GetRow(2);
                if (!TryRecordPerspectiveCopy(graph, frame, resources.cameraDepthTexture, s_CopyMaterial,
                        packet.LinearDepthRange, row))
                    Debug.LogError("[Omni] Unable to publish perspective depth after the URP camera prepass.", camera.camera);
            }
        }

        /// <summary>実際に使う GPU 投影の深度行から、カメラの直線深度係数を作ります。</summary>
        internal static bool TryGetLinearRange(Vector4 projectionRow, float nearNdc, float farNdc, out Vector4 range)
        {
            range = default;
            if (projectionRow.x != 0 || projectionRow.y != 0)
                return false;

            // 透視投影の w は正のビュー奥行です。NDC Z は row.w / w - row.z になります。
            float near = (float)(projectionRow.w / ((double)projectionRow.z + nearNdc));
            float far = (float)(projectionRow.w / ((double)projectionRow.z + farNdc));
            float span = far - near;
            float reciprocal = 1f / span;
            if (!(near > 0 && far > near && float.IsFinite(far) && reciprocal > 0 && float.IsFinite(reciprocal)))
                return false;

            range = new Vector4(near, far, span, reciprocal);
            return true;
        }

        /// <summary>現在の cameraDepthTexture に対応する、読み取り用の透視深度を返します。</summary>
        internal static TextureHandle GetPerspectiveDepth(ContextContainer frame, UniversalResourceData resources)
        {
            TextureHandle source = resources.cameraDepthTexture;
            if (!frame.Contains<OmniCameraDepthSampling>())
                return source;

            var sampling = frame.Get<OmniCameraDepthSampling>();
            return sampling.m_Source == source && sampling.m_Perspective.IsValid()
                ? sampling.m_Perspective : source;
        }

        /// <summary>解決済みの直線深度を複製し、描画用アタッチメントを保持したまま読み取り用深度を公開します。</summary>
        internal static bool TryRecordPerspectiveCopy(RenderGraph graph, ContextContainer frame,
            TextureHandle source, Material material, Vector4 linearRange, Vector4 perspectiveRow)
        {
            if (!source.IsValid() || material == null || !(linearRange.w > 0) ||
                !float.IsFinite(perspectiveRow.z) || !float.IsFinite(perspectiveRow.w) || perspectiveRow.w == 0)
                return false;

            TextureDesc desc = graph.GetTextureDesc(source);
            if (desc.msaaSamples != MSAASamples.None || desc.dimension != TextureDimension.Tex2D ||
                !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Render))
                return false;

            bool depthSource = GraphicsFormatUtility.IsDepthFormat(graph.GetRenderTargetInfo(source).format);
            desc.name = "Omni Camera Perspective Depth";
            desc.format = GraphicsFormat.R32_SFloat;
            desc.clearBuffer = false;
            desc.bindTextureMS = false;

            TextureHandle perspective = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<PassData>(desc.name, out var data))
            {
                data.Source = source;
                data.Material = material;
                data.LinearRange = linearRange;
                data.PerspectiveRow = perspectiveRow;
                data.SourceElement = depthSource ? RenderTextureSubElement.Depth : RenderTextureSubElement.Color;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(perspective, 0, AccessFlags.WriteAll);
                builder.SetGlobalTextureAfterPass(perspective, s_CameraDepthTexture);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData item, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalTexture(s_DepthSource, item.Source, item.SourceElement);
                    context.cmd.SetGlobalVector(s_LinearRange, item.LinearRange);
                    context.cmd.SetGlobalVector(s_PerspectiveRow, item.PerspectiveRow);
                    context.cmd.DrawProcedural(Matrix4x4.identity, item.Material, 0, MeshTopology.Triangles, 3, 1);
                });
            }

            var sampling = frame.GetOrCreate<OmniCameraDepthSampling>();
            sampling.m_Source = source;
            sampling.m_Perspective = perspective;
            sampling.m_LinearRange = linearRange;
            sampling.m_PerspectiveRow = perspectiveRow;
            return true;
        }

        /// <summary>深度テストを使う処理の完了後、URP がハンドルで読む深度テクスチャにも透視深度を渡します。</summary>
        internal static bool TryRecordPostEffectDepth(RenderGraph graph, ContextContainer frame,
            UniversalResourceData resources, Material material)
        {
            TextureHandle destination = resources.cameraDepthTexture;
            if (!destination.IsValid() || destination == resources.activeDepthTexture ||
                destination == GetPerspectiveDepth(frame, resources) || material == null)
                return false;

            var destinationInfo = graph.GetRenderTargetInfo(destination);
            bool depthDestination = GraphicsFormatUtility.IsDepthFormat(destinationInfo.format);
            int shaderPass = material.FindPass(depthDestination ? "WritePerspectiveDepth" : "WritePerspectiveColor");
            if (shaderPass < 0)
                return false;

            // 先行する外部描画が深度を更新している場合も、最後に書いた値を使います。
            var sampling = frame.Get<OmniCameraDepthSampling>();
            if (!TryRecordPerspectiveCopy(graph, frame, destination, material, sampling.m_LinearRange,
                    sampling.m_PerspectiveRow))
                return false;

            using var builder = graph.AddRasterRenderPass<PostEffectDepthData>("Omni URP Post-effect Depth", out var data);
            data.Perspective = sampling.m_Perspective;
            data.Material = material;
            data.ShaderPass = shaderPass;
            builder.UseTexture(data.Perspective, AccessFlags.Read);
            if (depthDestination)
                builder.SetRenderAttachmentDepth(destination, AccessFlags.Write);
            else
                builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PostEffectDepthData item, RasterGraphContext context) =>
            {
                context.cmd.SetGlobalTexture(s_DepthSource, item.Perspective, RenderTextureSubElement.Color);
                context.cmd.DrawProcedural(Matrix4x4.identity, item.Material, item.ShaderPass, MeshTopology.Triangles, 3, 1);
            });
            return true;
        }
    }
}
