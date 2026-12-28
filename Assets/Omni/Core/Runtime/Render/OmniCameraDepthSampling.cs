using System.Collections.Generic;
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
        private static readonly PostEffectGlobalDepthPass s_UsePhysicalGlobal =
            new(true, RenderPassEvent.BeforeRenderingPostProcessing + 49);
        // 後処理と AfterRendering の間に処理が 1 つでもあると、URP は中間の絵を 1 枚増やし、全画面の色がわずかに変わります。
        // そこに元から処理がある時だけ、その直前で戻します。
        private static readonly PostEffectGlobalDepthPass s_RestoreGlobal = new(false, RenderPassEvent.AfterRendering);
        private static readonly PostEffectGlobalDepthPass s_RestoreGlobalBeforeFullScreen =
            new(false, RenderPassEvent.AfterRenderingPostProcessing);
        // ScreenSpaceReflectionPass は、不透明の前なら AfterRenderingPrePasses + 5、後なら BeforeRenderingTransparents + 25 です。
        private static readonly ReflectionDepthPass s_ReflectionBeforeOpaque = new(false, RenderPassEvent.AfterRenderingPrePasses + 4);
        private static readonly ReflectionDepthPass s_RestoreBeforeOpaque = new(true, RenderPassEvent.AfterRenderingPrePasses + 6);
        private static readonly ReflectionDepthPass s_ReflectionAfterOpaque = new(false, RenderPassEvent.BeforeRenderingTransparents + 24);
        private static readonly ReflectionDepthPass s_RestoreAfterOpaque = new(true, RenderPassEvent.BeforeRenderingTransparents + 26);
        private static Material s_CopyMaterial;

#if UNITY_EDITOR
        internal static bool ForcePerspectiveDepthForTests { get; set; }
#endif

        // Compare the same scene with the previous distribution in development builds.
        internal static bool UseH2 => !Debug.isDebugBuild || !s_LegacyDepth;
        internal static bool ExperimentalH2 { get; set; } = System.Array.IndexOf(
            System.Environment.GetCommandLineArgs(), "-omniH2Experimental") >= 0;
        internal static long H2UploadBytes { get; private set; }
        internal static bool SupportsH2Device
        {
            get
            {
                if (!SystemInfo.usesReversedZBuffer || !SystemInfo.supportsSetConstantBuffer ||
                    SystemInfo.maxConstantBufferSize < 512 * 16)
                    return false;
                return SystemInfo.graphicsDeviceType switch
                {
                    GraphicsDeviceType.Direct3D12 => true,
                    GraphicsDeviceType.Vulkan or
                    GraphicsDeviceType.WebGPU or GraphicsDeviceType.Metal => Debug.isDebugBuild && ExperimentalH2,
                    _ => false
                };
            }
        }
        private static readonly bool s_LegacyDepth = System.Array.IndexOf(
            System.Environment.GetCommandLineArgs(), "-omniLegacyDepth") >= 0;
        private static readonly int s_H2TableId = Shader.PropertyToID("OmniH2CameraTable");
        private struct H2Slot
        {
            internal GraphicsBuffer Buffer;
            internal float Near, Far, Format;
        }
        private static H2Slot[] s_Tables;
        private static Vector4[] s_H2Table;

        // Negative identifiers are shared with RadialDepthEncoding.hlsl. Zero is the
        // reversed-Z background, leaving one fewer interval for UNorm formats.
        internal static int H2Encoding(GraphicsFormat format) => format switch
        {
            GraphicsFormat.D16_UNorm or GraphicsFormat.D16_UNorm_S8_UInt => -3,
            GraphicsFormat.D24_UNorm or GraphicsFormat.D24_UNorm_S8_UInt => -1,
            GraphicsFormat.D32_SFloat or GraphicsFormat.D32_SFloat_S8_UInt => -2,
            _ => 0
        };

        internal static int H2Intervals(int encoding) => encoding switch
        {
            -3 => 65534, -1 => 16777214, -2 => 1056964608, _ => 0
        };

        internal static bool TryH2Range(float near, float far, float logScale, bool d24, out Vector4 range)
            => TryH2Range(near, far, logScale, d24 ? GraphicsFormat.D24_UNorm : GraphicsFormat.D32_SFloat, out range);

        internal static bool TryH2Range(float near, float far, float logScale, GraphicsFormat attachment, out Vector4 range)
        {
            range = default;
            int encoding = H2Encoding(attachment);
            int intervals = H2Intervals(encoding);
            if (intervals == 0) return false;
            if (!(near > 0 && far >= 2.0 * near) || !float.IsFinite(far) || !float.IsFinite(logScale))
                return false;

            double span = System.Math.Log((double)far / near, 2);
            range = new Vector4((float)(System.Math.Log(near, 2) + logScale),
                (float)(span / intervals), encoding, 1);
            return true;
        }

        // Return the bytes submitted for table data, excluding the constant-buffer binding.
        internal static int BindH2(CommandBuffer commands, float near, float far, Vector4 range)
        {
            if (range.z >= 0 || range.w <= 0)
                return 0;
            if (s_Tables == null)
            {
                s_Tables = new H2Slot[4];
                s_H2Table = new Vector4[512];
                Application.quitting += ReleaseH2;
#if UNITY_EDITOR
                UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseH2;
                UnityEditor.EditorApplication.quitting += ReleaseH2;
#endif
            }

            // Keep the most recently used settings first. View Scale affects decoding only.
            int slot = 0;
            for (; slot < s_Tables.Length; ++slot)
            {
                ref var entry = ref s_Tables[slot];
                if (entry.Near == near && entry.Far == far && entry.Format == range.z)
                    break;
            }
            bool upload = slot == s_Tables.Length;
            if (upload) slot--;
            var selected = s_Tables[slot];
            if (selected.Buffer == null || !selected.Buffer.IsValid())
            {
                selected.Buffer?.Dispose();
                selected.Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, 512, 16);
                upload = true;
            }
            if (upload)
            {
                selected.Near = near;
                selected.Far = far;
                selected.Format = range.z;
                FillH2Table(near, far, range);
                // Order reuse of an evicted slot after the previous camera's draws.
                commands.SetBufferData(selected.Buffer, s_H2Table);
                H2UploadBytes += s_H2Table.Length * 16;
            }
            for (int i = slot; i > 0; --i)
                s_Tables[i] = s_Tables[i - 1];
            s_Tables[0] = selected;
            int bytes = s_H2Table.Length * 16;
            commands.SetGlobalConstantBuffer(selected.Buffer, s_H2TableId, 0, bytes);
            return upload ? bytes : 0;
        }

        internal static void ReleaseH2()
        {
            if (s_Tables == null) return;
            Application.quitting -= ReleaseH2;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseH2;
            UnityEditor.EditorApplication.quitting -= ReleaseH2;
#endif
            Shader.SetGlobalConstantBuffer(s_H2TableId, (GraphicsBuffer)null, 0, 0);
            foreach (var entry in s_Tables)
                entry.Buffer?.Dispose();
            s_Tables = null;
            s_H2Table = null;
        }

        private static void FillH2Table(float near, float far, Vector4 range)
        {
            double density = H2Intervals((int)range.z) / System.Math.Log((double)far / near);
            Vector4 Entry(double value)
            {
                // Large integer anchors split at 2^16. Keep both parts exact in float.
                double high = System.Math.Floor(value / 65536);
                double whole = System.Math.Floor(value);
                return new Vector4((float)high, (float)(whole - high * 65536),
                    (float)(value - whole), (float)density);
            }
            double logNear = System.Math.Log(near);
            for (int i = 0; i < 256; i++)
            {
                s_H2Table[i] = Entry(((i - 127) * System.Math.Log(2) - logNear) * density);
                s_H2Table[256 + i] = Entry(System.Math.Log(1 + i / 256d) * density);
            }
        }

        private TextureHandle m_Source;
        private TextureHandle m_Perspective;
        private Vector4 m_LinearRange;
        private Vector4 m_PerspectiveRow;
        private bool m_LinearAttachment;
        private TextureHandle m_BeforeReflection;
        private bool m_PhysicalGlobal;

        public OmniCameraDepthSampling() { }

        public override void Reset()
        {
            RestoreSkybox();
            this.m_Source = TextureHandle.nullHandle;
            this.m_Perspective = TextureHandle.nullHandle;
            this.m_LinearRange = default;
            this.m_PerspectiveRow = default;
            this.m_LinearAttachment = false;
            this.m_BeforeReflection = TextureHandle.nullHandle;
            this.m_PhysicalGlobal = false;
        }

        private sealed class PassData
        {
            internal TextureHandle Source;
            internal Material Material;
            internal Vector4 LinearRange;
            internal Vector4 PerspectiveRow;
            internal RenderTextureSubElement SourceElement;
            internal int ShaderPass;
        }

        private sealed class PostEffectDepthData
        {
            internal TextureHandle Perspective;
            internal Material Material;
            internal int ShaderPass;
            internal Vector4 PerspectiveRow;
        }

        // URP は Base の直後に、その重ねる Camera を順に描きます。Overlay 側からは Base を参照できません。
        private static UniversalAdditionalCameraData s_StackBase;

        /// <summary>重ねる Camera が属する Base を覚えます。各 Camera の描画開始時に呼びます。</summary>
        internal static void BeginCamera(Camera camera)
        {
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data))
                s_StackBase = null;
            else if (data.renderType == CameraRenderType.Base)
                s_StackBase = data;
        }

        /// <summary>
        /// この Camera が書く深度を、重なる前後の Camera と比較しない場合に true を返します。
        /// 深度を消さない Overlay は前の Camera の値と比較するため、片方だけ符号化を変えられません。
        /// </summary>
        internal static bool OwnsCameraDepth(Camera camera)
        {
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data))
                return true;

            bool overlay = data.renderType == CameraRenderType.Overlay;
            if (overlay && (!data.clearDepth || !s_StackBase))
                return false;

            var stack = (overlay ? s_StackBase : data).cameraStack;
            int index = overlay && stack != null ? stack.IndexOf(camera) : -1;
            if (overlay && index < 0)
                return false;
            if (stack == null)
                return true;

            // URP が途中の Camera を飛ばす場合もあるため、後ろの全 Camera を確認します。
            for (int i = index + 1; i < stack.Count; ++i)
            {
                Camera next = stack[i];
                if (next && next.isActiveAndEnabled &&
                    (!next.TryGetComponent(out UniversalAdditionalCameraData nextData) || !nextData.clearDepth))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 深度を消さずに引き継ぐため、<paramref name="camera"/> と同じ深度の値を比べる、前後の Camera を集めます。
        /// </summary>
        internal static void CollectDepthSharingCameras(Camera camera, List<Camera> results)
        {
            results.Clear();
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data))
                return;

            bool overlay = data.renderType == CameraRenderType.Overlay;
            UniversalAdditionalCameraData stackBase = overlay ? s_StackBase : data;
            List<Camera> stack = stackBase ? stackBase.cameraStack : null;
            if (stack == null || (overlay && !stack.Contains(camera)))
                return;

            // 深度を消す Overlay ごとに区切り、camera を含む区間だけを残します。
            bool found = !overlay;
            results.Add(stackBase.GetComponent<Camera>());
            foreach (Camera next in stack)
            {
                if (!next || !next.isActiveAndEnabled)
                    continue;
                if (next.TryGetComponent(out UniversalAdditionalCameraData nextData) && nextData.clearDepth)
                {
                    if (found)
                        break;
                    results.Clear();
                }
                results.Add(next);
                found |= next == camera;
            }
            results.Remove(camera);
        }

        /// <summary>直線深度と標準 URP の読み取りを揃えられる Game カメラの描画経路を選びます。</summary>
        internal static bool TryPrepareCamera(Camera camera, out ScriptableRenderer renderer, out Vector4 range,
            out GraphicsFormat h2Attachment)
        {
            h2Attachment = GraphicsFormat.None;
            renderer = null;
            range = default;
#if UNITY_EDITOR
            if (ForcePerspectiveDepthForTests)
                return false;
#endif
            if (camera.cameraType != CameraType.Game || camera.stereoEnabled ||
                (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 && !(UseH2 && SupportsH2Device)) ||
                !OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out renderer, out var rendererData) ||
                (rendererData.renderingMode != RenderingMode.Forward && rendererData.renderingMode != RenderingMode.ForwardPlus) ||
                rendererData.tileOnlyMode ||
                !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Render))
                return false;

            if (!OwnsCameraDepth(camera))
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
            if (UseH2 && SupportsH2Device)
            {
                DepthFormat requested = rendererData.depthTextureFormat;
                GraphicsFormat prepass = requested == DepthFormat.Default
                    ? CoreUtils.GetDefaultDepthStencilFormat() : (GraphicsFormat)requested;
                if (CanPreserveH2(attachment, prepass) &&
                    SystemInfo.IsFormatSupported(attachment, GraphicsFormatUsage.Render) &&
                    SystemInfo.IsFormatSupported(prepass, GraphicsFormatUsage.Render))
                    h2Attachment = attachment;
            }
            if (h2Attachment == GraphicsFormat.None && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
                return false;
            if (!IsLinearAttachmentFormat(attachment) && h2Attachment == GraphicsFormat.None)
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

        // A projected sky can be closer than valid H2 float codes. Draw it into color
        // before opaques, without comparing two different depth encodings.
        private Camera m_SkyCamera;
        // Unity は空を描く時に、空のための平行光の値を全体へ設定します。標準では不透明の後に設定されます。
        private static readonly int s_SkyLightColor = Shader.PropertyToID("_LightColor0");
        private static readonly int s_SkyLightPosition = Shader.PropertyToID("_WorldSpaceLightPos0");
        private static readonly H2SkyPass s_DrawSky = new(false);
        private static readonly H2SkyPass s_RestoreSky = new(true);

        private void RestoreSkybox()
        {
            if (m_SkyCamera && m_SkyCamera.clearFlags == CameraClearFlags.SolidColor)
                m_SkyCamera.clearFlags = CameraClearFlags.Skybox;
            m_SkyCamera = null;
        }

        private sealed class H2SkyPass : ScriptableRenderPass
        {
            private sealed class SkyData { internal RendererListHandle List; }
            private readonly bool restore;
            internal H2SkyPass(bool restore)
            {
                this.restore = restore;
                renderPassEvent = restore ? RenderPassEvent.AfterRenderingSkybox : RenderPassEvent.BeforeRenderingOpaques;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var state = frame.Get<OmniCameraDepthSampling>();
                var camera = frame.Get<UniversalCameraData>().camera;
                if (restore)
                {
                    if (!state.m_SkyCamera) return;
                    state.RestoreSkybox();
                }
                else if (!state.m_LinearAttachment || camera.clearFlags != CameraClearFlags.Skybox) return;
                var material = camera.TryGetComponent<Skybox>(out var sky) ? sky.material : RenderSettings.skybox;
                if (!material) return;
                using var builder = graph.AddRasterRenderPass<SkyData>(
                    restore ? "Omni H2 Sky Light" : "Omni H2 Sky Background", out var data);
                data.List = graph.CreateSkyboxRendererList(camera);
                builder.UseRendererList(data.List);
                builder.SetRenderAttachment(frame.Get<UniversalResourceData>().activeColorTexture, 0, AccessFlags.Write);
                builder.AllowGlobalStateModification(true);
                if (restore)
                {
                    // 透明の物には標準と同じ値が届くよう、画素を描かずに空の光だけを設定し直します。
                    builder.SetRenderFunc(static (SkyData skyData, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.EnableScissorRect(Rect.zero);
                        ctx.cmd.DrawRendererList(skyData.List);
                        ctx.cmd.DisableScissorRect();
                    });
                    return;
                }
                builder.SetRenderFunc(static (SkyData skyData, RasterGraphContext ctx) =>
                {
                    ctx.cmd.DrawRendererList(skyData.List);
                    ctx.cmd.SetGlobalVector(s_SkyLightColor, Vector4.zero);
                    ctx.cmd.SetGlobalVector(s_SkyLightPosition, Vector4.zero);
                });
                // URP checks clearFlags while recording its own sky pass. Restore on
                // the same graph and also on context reset if recording is interrupted.
                state.m_SkyCamera = camera;
                camera.clearFlags = CameraClearFlags.SolidColor;
            }
        }

        internal static void ScheduleCameraCopies(ScriptableRenderer renderer, Camera camera, float encoding)
        {
            renderer.EnqueuePass(s_CheckLinearAttachment);
            // Overlay は clearFlags が Skybox のままでも空を描かず、前の Camera の色を残します。
            bool overlay = camera.TryGetComponent(out UniversalAdditionalCameraData data) &&
                data.renderType == CameraRenderType.Overlay;
            if (encoding == -2f && !overlay && camera.clearFlags == CameraClearFlags.Skybox)
            {
                renderer.EnqueuePass(s_DrawSky);
                renderer.EnqueuePass(s_RestoreSky);
            }
            renderer.EnqueuePass(s_PrepassCopy);
            renderer.EnqueuePass(s_PostEffectCopy);
            ScheduleStandardEffects(renderer, camera);
        }

        // Volume の値はこの後で決まるので、ここでは Renderer Feature の有無だけで選び、使うかどうかは記録の時に確かめます。
        private static void ScheduleStandardEffects(ScriptableRenderer renderer, Camera camera)
        {
            bool fullScreenAfterPost = false;
            if (OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out _, out var rendererData))
            {
                foreach (var feature in rendererData.rendererFeatures)
                {
                    if (feature == null || !feature.isActive)
                        continue;
                    if (feature is ScreenSpaceReflectionRendererFeature reflection)
                    {
                        renderer.EnqueuePass(reflection.afterOpaque ? s_ReflectionAfterOpaque : s_ReflectionBeforeOpaque);
                        renderer.EnqueuePass(reflection.afterOpaque ? s_RestoreAfterOpaque : s_RestoreBeforeOpaque);
                    }
                    else if (feature is FullScreenPassRendererFeature fullScreen)
                    {
                        fullScreenAfterPost |= fullScreen.passMaterial != null &&
                            fullScreen.injectionPoint == FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
                    }
                }
            }
            renderer.EnqueuePass(s_UsePhysicalGlobal);
            renderer.EnqueuePass(fullScreenAfterPost ? s_RestoreGlobalBeforeFullScreen : s_RestoreGlobal);
        }

        // URP may draw a separate depth prepass. Small D32 H2 codes become background in UNorm.
        internal static bool CanPreserveH2(GraphicsFormat attachment, GraphicsFormat prepass)
        {
            int source = H2Intervals(H2Encoding(attachment));
            return source > 0 && H2Intervals(H2Encoding(prepass)) >= source;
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
                var format = depth.IsValid() ? graph.GetRenderTargetInfo(depth).format : GraphicsFormat.None;
                bool linear = IsLinearAttachmentFormat(format);
                if (UseH2 && RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    frame.Get<UniversalCameraData>().camera.GetEntityId(), out var packet))
                {
                    if (packet.LinearDepthRange.z < 0)
                        linear = H2Encoding(format) == packet.LinearDepthRange.z;
                }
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
                        Debug.LogError("[Omni] Unable to publish physical depth for URP post-processing.", camera.camera);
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

        /// <summary>
        /// _CameraDepthTexture から深度を読む URP の後処理（カメラの動きの Motion Blur、Lens Flare の遮蔽）の間だけ、物理の深度を渡します。
        /// Omni が変換したシェーダーは写像後の深度を読むので、終わったら戻します。
        /// </summary>
        private sealed class PostEffectGlobalDepthPass : ScriptableRenderPass
        {
            private readonly bool m_Physical;

            internal PostEffectGlobalDepthPass(bool physical, RenderPassEvent when)
            {
                this.m_Physical = physical;
                this.renderPassEvent = when;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var sampling = frame.Get<OmniCameraDepthSampling>();
                if (this.m_Physical)
                    sampling.m_PhysicalGlobal = sampling.m_LinearAttachment && sampling.m_Perspective.IsValid() &&
                        frame.Get<UniversalCameraData>().postProcessEnabled && PostEffectReadsGlobalDepth();
                if (!sampling.m_PhysicalGlobal)
                    return;

                TextureHandle depth = this.m_Physical
                    ? frame.Get<UniversalResourceData>().cameraDepthTexture : sampling.m_Perspective;
                using var builder = graph.AddUnsafePass<PassData>("Omni URP Post-effect Global Depth", out _);
                builder.UseTexture(depth, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetGlobalTextureAfterPass(depth, s_CameraDepthTexture);
                builder.SetRenderFunc(static (PassData _, UnsafeGraphContext _) => { });
            }

            private static bool PostEffectReadsGlobalDepth()
            {
                var blur = VolumeManager.instance.stack.GetComponent<MotionBlur>();
                return blur != null && blur.IsActive() && blur.mode.value == MotionBlurMode.CameraOnly ||
                    !LensFlareCommonSRP.Instance.IsEmpty();
            }
        }

        /// <summary>
        /// URP の画面の反射の間だけ、cameraDepthTexture を物理の深度にします。後の描画は写像後の深度と比べるので、終わったら元の値へ戻します。
        /// 透明も映す設定では、URP は自分だけが持つ別の深度を読むため、対象にしません。
        /// </summary>
        private sealed class ReflectionDepthPass : ScriptableRenderPass
        {
            private readonly bool m_Restore;

            internal ReflectionDepthPass(bool restore, RenderPassEvent when)
            {
                this.m_Restore = restore;
                this.renderPassEvent = when;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var sampling = frame.Get<OmniCameraDepthSampling>();
                var resources = frame.Get<UniversalResourceData>();
                TextureHandle depth = resources.cameraDepthTexture;
                if (this.m_Restore)
                {
                    if (sampling.m_BeforeReflection.IsValid())
                        RecordRawCopy(graph, "Omni Reflection Depth Restore", sampling.m_BeforeReflection, depth);
                    sampling.m_BeforeReflection = TextureHandle.nullHandle;
                    return;
                }

                var settings = VolumeManager.instance.stack.GetComponent<ScreenSpaceReflectionVolumeSettings>();
                if (!sampling.m_LinearAttachment || !sampling.m_Perspective.IsValid() || settings == null ||
                    settings.mode.value != ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly)
                    return;

                TextureDesc desc = graph.GetTextureDesc(depth);
                desc.name = "Omni Reflection Depth Backup";
                desc.format = GraphicsFormat.R32_SFloat;
                desc.clearBuffer = false;
                desc.bindTextureMS = false;
                TextureHandle backup = graph.CreateTexture(desc);
                RecordRawCopy(graph, desc.name, depth, backup);
                sampling.m_BeforeReflection = backup;
                if (!TryRecordPostEffectDepth(graph, frame, resources, s_CopyMaterial))
                    Debug.LogError("[Omni] Unable to publish physical depth for URP screen space reflections.",
                        frame.Get<UniversalCameraData>().camera);
            }

            private static void RecordRawCopy(RenderGraph graph, string name, TextureHandle source, TextureHandle target)
            {
                bool targetDepth = GraphicsFormatUtility.IsDepthFormat(graph.GetRenderTargetInfo(target).format);
                using var builder = graph.AddRasterRenderPass<PassData>(name, out var data);
                data.Source = source;
                data.SourceElement = GraphicsFormatUtility.IsDepthFormat(graph.GetRenderTargetInfo(source).format)
                    ? RenderTextureSubElement.Depth : RenderTextureSubElement.Color;
                data.Material = s_CopyMaterial;
                data.ShaderPass = s_CopyMaterial.FindPass(targetDepth ? "CopyDepth" : "CopyColor");
                builder.UseTexture(source, AccessFlags.Read);
                if (targetDepth)
                    builder.SetRenderAttachmentDepth(target, AccessFlags.Write);
                else
                    builder.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData item, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalTexture(s_DepthSource, item.Source, item.SourceElement);
                    context.cmd.DrawProcedural(Matrix4x4.identity, item.Material, item.ShaderPass, MeshTopology.Triangles, 3, 1);
                });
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

        /// <summary>URP の標準の効果がハンドルで読む深度テクスチャへ、物理の奥行きの透視深度を書きます。_CameraDepthTexture は写像後のままです。</summary>
        internal static bool TryRecordPostEffectDepth(RenderGraph graph, ContextContainer frame,
            UniversalResourceData resources, Material material)
        {
            TextureHandle destination = resources.cameraDepthTexture;
            if (!destination.IsValid() || destination == resources.activeDepthTexture ||
                destination == GetPerspectiveDepth(frame, resources) || material == null)
                return false;

            var destinationInfo = graph.GetRenderTargetInfo(destination);
            bool depthDestination = GraphicsFormatUtility.IsDepthFormat(destinationInfo.format);
            int shaderPass = material.FindPass(depthDestination ? "WritePhysicalDepth" : "WritePhysicalColor");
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
            data.PerspectiveRow = sampling.m_PerspectiveRow;
            builder.UseTexture(data.Perspective, AccessFlags.Read);
            if (depthDestination)
                builder.SetRenderAttachmentDepth(destination, AccessFlags.Write);
            else
                builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PostEffectDepthData item, RasterGraphContext context) =>
            {
                context.cmd.SetGlobalTexture(s_DepthSource, item.Perspective, RenderTextureSubElement.Color);
                context.cmd.SetGlobalVector(s_PerspectiveRow, item.PerspectiveRow);
                context.cmd.DrawProcedural(Matrix4x4.identity, item.Material, item.ShaderPass, MeshTopology.Triangles, 3, 1);
            });
            return true;
        }
    }
}
