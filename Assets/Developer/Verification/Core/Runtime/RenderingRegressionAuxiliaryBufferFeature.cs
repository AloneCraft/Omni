using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    [Flags]
    public enum RenderingRegressionAuxiliaryBufferKind
    {
        None = 0,
        Depth = 1 << 0,
        Normals = 1 << 1,
        MotionVectors = 1 << 2,
    }

    /// <summary>
    /// URPが実際に生成したDepth/DepthNormals/MotionVectorsを、採点用の永続RTへ
    /// 同一Camera render内で複製します。要求がない通常frameではPassを追加しません。
    /// </summary>
    public sealed class RenderingRegressionAuxiliaryBufferFeature : ScriptableRendererFeature
    {
        private static CaptureRequest s_Request;
        private static CaptureSnapshot s_Snapshot;
        private static uint s_NextGeneration;

        private AuxiliaryBufferPass m_Pass;
        private RTHandle m_Depth;
        private RTHandle m_Normals;
        private RTHandle m_MotionVectors;

        public static uint RequestCapture(
            Camera camera,
            int width,
            int height,
            RenderingRegressionAuxiliaryBufferKind buffers)
        {
            if (camera == null || width <= 0 || height <= 0 ||
                buffers == RenderingRegressionAuxiliaryBufferKind.None)
            {
                return 0U;
            }

            uint generation = ++s_NextGeneration;
            if (generation == 0U)
            {
                generation = ++s_NextGeneration;
            }
            s_Request = new CaptureRequest(
                generation, camera.GetEntityId(), width, height, buffers);
            s_Snapshot = default;
            return generation;
        }

        public static bool TryGetCapturedTexture(
            uint generation,
            RenderingRegressionAuxiliaryBufferKind buffer,
            out RenderTexture texture,
            out string reason)
        {
            texture = null;
            reason = string.Empty;
            if (generation == 0U || s_Snapshot.Generation != generation)
            {
                reason = "The auxiliary capture pass did not execute for the requested camera.";
                return false;
            }
            if ((s_Snapshot.Captured & buffer) == 0)
            {
                reason = string.IsNullOrEmpty(s_Snapshot.Reason)
                    ? buffer + " was unavailable in the URP frame resources."
                    : s_Snapshot.Reason;
                return false;
            }

            texture = buffer switch
            {
                RenderingRegressionAuxiliaryBufferKind.Depth => s_Snapshot.Owner?.m_Depth?.rt,
                RenderingRegressionAuxiliaryBufferKind.Normals => s_Snapshot.Owner?.m_Normals?.rt,
                RenderingRegressionAuxiliaryBufferKind.MotionVectors =>
                    s_Snapshot.Owner?.m_MotionVectors?.rt,
                _ => null,
            };
            if (texture != null)
            {
                return true;
            }

            reason = buffer + " capture texture is not allocated.";
            return false;
        }

        public static void CancelCapture(uint generation)
        {
            if (s_Request != null && s_Request.Generation == generation)
            {
                s_Request = null;
            }
            if (s_Snapshot.Generation == generation)
            {
                s_Snapshot = default;
            }
        }

        public override void Create()
        {
            m_Pass = new AuxiliaryBufferPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents,
            };
        }

        public override void AddRenderPasses(
            ScriptableRenderer renderer,
            ref RenderingData renderingData)
        {
            CaptureRequest request = s_Request;
            Camera camera = renderingData.cameraData.camera;
            if (request == null || camera == null ||
                camera.GetEntityId() != request.CameraEntityId)
            {
                return;
            }

            m_Pass ??= new AuxiliaryBufferPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents,
            };
            m_Pass.Setup(this, request);
            renderer.EnqueuePass(m_Pass);
        }

        protected override void Dispose(bool disposing)
        {
            m_Depth?.Release();
            m_Normals?.Release();
            m_MotionVectors?.Release();
            m_Depth = null;
            m_Normals = null;
            m_MotionVectors = null;
            base.Dispose(disposing);
        }

        private void AllocateTargets(in CaptureRequest request)
        {
            var descriptor = new RenderTextureDescriptor(
                request.Width, request.Height)
            {
                depthBufferBits = 0,
                msaaSamples = 1,
                graphicsFormat = GraphicsFormat.R32G32B32A32_SFloat,
                sRGB = false,
                useMipMap = false,
                autoGenerateMips = false,
                dimension = TextureDimension.Tex2D,
                volumeDepth = 1,
            };

            if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.Depth) != 0)
            {
                RenderingUtils.ReAllocateHandleIfNeeded(
                    ref m_Depth, descriptor, FilterMode.Point, TextureWrapMode.Clamp,
                    name: "_OmniRegressionDepthEvidence");
            }
            if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.Normals) != 0)
            {
                RenderingUtils.ReAllocateHandleIfNeeded(
                    ref m_Normals, descriptor, FilterMode.Point, TextureWrapMode.Clamp,
                    name: "_OmniRegressionNormalEvidence");
            }
            if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.MotionVectors) != 0)
            {
                RenderingUtils.ReAllocateHandleIfNeeded(
                    ref m_MotionVectors, descriptor, FilterMode.Point, TextureWrapMode.Clamp,
                    name: "_OmniRegressionMotionEvidence");
            }
        }

        private static void Complete(
            RenderingRegressionAuxiliaryBufferFeature owner,
            CaptureRequest request,
            RenderingRegressionAuxiliaryBufferKind captured,
            string reason)
        {
            if (ReferenceEquals(s_Request, request))
            {
                s_Request = null;
            }
            s_Snapshot = new CaptureSnapshot(
                request.Generation, owner, captured, reason);
        }

        private sealed class AuxiliaryBufferPass : ScriptableRenderPass
        {
            private RenderingRegressionAuxiliaryBufferFeature m_Owner;
            private CaptureRequest m_Request;

            public void Setup(
                RenderingRegressionAuxiliaryBufferFeature owner,
                CaptureRequest request)
            {
                m_Owner = owner;
                m_Request = request;
                ScriptableRenderPassInput input = ScriptableRenderPassInput.None;
                if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.Depth) != 0)
                {
                    input |= ScriptableRenderPassInput.Depth;
                }
                if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.Normals) != 0)
                {
                    input |= ScriptableRenderPassInput.Normal;
                }
                if ((request.Buffers & RenderingRegressionAuxiliaryBufferKind.MotionVectors) != 0)
                {
                    input |= ScriptableRenderPassInput.Motion;
                }
                ConfigureInput(input);
            }

            public override void RecordRenderGraph(
                RenderGraph renderGraph,
                ContextContainer frameData)
            {
                CaptureRequest request = m_Request;
                RenderingRegressionAuxiliaryBufferFeature owner = m_Owner;
                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                if (request == null || owner == null || cameraData.camera == null ||
                    cameraData.camera.GetEntityId() != request.CameraEntityId)
                {
                    return;
                }

                owner.AllocateTargets(request);
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                RenderingRegressionAuxiliaryBufferKind captured =
                    RenderingRegressionAuxiliaryBufferKind.None;
                string reason = string.Empty;

                CopyIfAvailable(
                    renderGraph,
                    resources.cameraDepthTexture,
                    owner.m_Depth,
                    request,
                    RenderingRegressionAuxiliaryBufferKind.Depth,
                    "Omni Regression Copy Depth",
                    ref captured,
                    ref reason);
                CopyIfAvailable(
                    renderGraph,
                    resources.cameraNormalsTexture,
                    owner.m_Normals,
                    request,
                    RenderingRegressionAuxiliaryBufferKind.Normals,
                    "Omni Regression Copy Normals",
                    ref captured,
                    ref reason);
                CopyIfAvailable(
                    renderGraph,
                    resources.motionVectorColor,
                    owner.m_MotionVectors,
                    request,
                    RenderingRegressionAuxiliaryBufferKind.MotionVectors,
                    "Omni Regression Copy Motion Vectors",
                    ref captured,
                    ref reason);

                Complete(owner, request, captured, reason);
            }

            private static void CopyIfAvailable(
                RenderGraph renderGraph,
                TextureHandle source,
                RTHandle destinationHandle,
                CaptureRequest request,
                RenderingRegressionAuxiliaryBufferKind buffer,
                string passName,
                ref RenderingRegressionAuxiliaryBufferKind captured,
                ref string reason)
            {
                if ((request.Buffers & buffer) == 0)
                {
                    return;
                }
                if (!source.IsValid() || destinationHandle == null)
                {
                    if (string.IsNullOrEmpty(reason))
                    {
                        reason = buffer + " is absent from the URP frame resources.";
                    }
                    return;
                }

                TextureHandle destination = renderGraph.ImportTexture(destinationHandle);
                if (!destination.IsValid())
                {
                    if (string.IsNullOrEmpty(reason))
                    {
                        reason = buffer + " evidence target could not be imported.";
                    }
                    return;
                }

                var parameters = new RenderGraphUtils.BlitMaterialParameters(
                    source,
                    destination,
                    Blitter.GetBlitMaterial(TextureDimension.Tex2D),
                    0);
                renderGraph.AddBlitPass(parameters, passName);
                captured |= buffer;
            }
        }

        private sealed class CaptureRequest
        {
            public CaptureRequest(
                uint generation,
                EntityId cameraEntityId,
                int width,
                int height,
                RenderingRegressionAuxiliaryBufferKind buffers)
            {
                Generation = generation;
                CameraEntityId = cameraEntityId;
                Width = width;
                Height = height;
                Buffers = buffers;
            }

            public uint Generation { get; }
            public EntityId CameraEntityId { get; }
            public int Width { get; }
            public int Height { get; }
            public RenderingRegressionAuxiliaryBufferKind Buffers { get; }
        }

        private readonly struct CaptureSnapshot
        {
            public CaptureSnapshot(
                uint generation,
                RenderingRegressionAuxiliaryBufferFeature owner,
                RenderingRegressionAuxiliaryBufferKind captured,
                string reason)
            {
                Generation = generation;
                Owner = owner;
                Captured = captured;
                Reason = reason ?? string.Empty;
            }

            public uint Generation { get; }
            public RenderingRegressionAuxiliaryBufferFeature Owner { get; }
            public RenderingRegressionAuxiliaryBufferKind Captured { get; }
            public string Reason { get; }
        }
    }
}
