using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    /// <summary>トーンマッピング前のHDR Captureと対象マスク、数値評価を保存します。</summary>
    public static class LightingVerificationCaptureService
    {
        private const float MinimumFrontFacingCosine = 0.12f;
        private const float RawDepthMatchTolerance = 5.0e-4f;

        private static readonly Vector3[] SurfaceBarycentrics =
        {
            new(1f / 3f, 1f / 3f, 1f / 3f),
            new(0.50f, 0.25f, 0.25f),
            new(0.25f, 0.50f, 0.25f),
            new(0.25f, 0.25f, 0.50f)
        };

        public sealed class Capture : IDisposable
        {
            public readonly Color[] Pixels;
            public readonly Color[] DepthPixels;
            public readonly Color[] NormalPixels;
            public readonly bool[] Mask;
            public readonly int Width;
            public readonly int Height;
            public readonly Matrix4x4 ProjectionMatrix;
            public readonly Matrix4x4 ViewMatrix;
            public readonly Vector3 CameraPosition;
            public readonly float CameraNearClipPlane;
            public readonly float CameraFarClipPlane;
            public readonly bool HasRadialSnapshot;
            public readonly bool RadialActive;
            public readonly bool RadialEyeAtWarpCenter;
            public readonly Omni.RadialSettings RadialSettings;
            public readonly Omni.Rendering.Radial.GpuFrame RadialGpuFrame;
            internal readonly Omni.Rendering.Radial.ViewSnapshot RadialSnapshot;
            internal readonly Matrix4x4 GpuProjectionMatrix;

            internal Capture(
                Color[] pixels,
                Color[] depthPixels,
                Color[] normalPixels,
                bool[] mask,
                int width,
                int height,
                Matrix4x4 projectionMatrix,
                Matrix4x4 viewMatrix,
                Vector3 cameraPosition,
                float cameraNearClipPlane,
                float cameraFarClipPlane,
                bool hasRadialSnapshot,
                bool radialActive,
                bool radialEyeAtWarpCenter,
                Omni.RadialSettings radialSettings,
                Omni.Rendering.Radial.GpuFrame radialGpuFrame,
                Omni.Rendering.Radial.ViewSnapshot radialSnapshot,
                Matrix4x4 gpuProjectionMatrix)
            {
                Pixels = pixels;
                DepthPixels = depthPixels;
                NormalPixels = normalPixels;
                Mask = mask;
                Width = width;
                Height = height;
                ProjectionMatrix = projectionMatrix;
                ViewMatrix = viewMatrix;
                CameraPosition = cameraPosition;
                CameraNearClipPlane = cameraNearClipPlane;
                CameraFarClipPlane = cameraFarClipPlane;
                HasRadialSnapshot = hasRadialSnapshot;
                RadialActive = radialActive;
                RadialEyeAtWarpCenter = radialEyeAtWarpCenter;
                RadialSettings = radialSettings;
                RadialGpuFrame = radialGpuFrame;
                RadialSnapshot = radialSnapshot;
                GpuProjectionMatrix = gpuProjectionMatrix;
            }

            public void Dispose()
            {
            }
        }

        /// <summary>指定カメラをRGBAHalfへ描画し、EXR・閲覧用PNG・IDマスクを保存します。</summary>
        public static Capture CaptureHdr(
            Camera camera,
            Renderer target,
            string outputDirectory,
            string stem,
            int width = 960,
            int height = 540,
            Bounds? physicalBounds = null,
            bool requireInputBuffers = true,
            bool captureRendererMask = true,
            bool previewDisplayColor = false)
        {
            return CaptureHdrCore(camera, target, outputDirectory, stem, width, height, physicalBounds,
                requireInputBuffers, captureRendererMask, previewDisplayColor, standardRequest: false,
                writeExr: true);
        }

        // Compare URP's complete Render/EndFrame boundary against SingleCameraRequest.
        internal static Capture CaptureHdrStandardRequest(
            Camera camera, Renderer target, string outputDirectory, string stem,
            int width = 960, int height = 540, Bounds? physicalBounds = null,
            bool requireInputBuffers = true, bool captureRendererMask = true, bool previewDisplayColor = false)
        {
            return CaptureHdrCore(camera, target, outputDirectory, stem, width, height, physicalBounds,
                requireInputBuffers, captureRendererMask, previewDisplayColor, standardRequest: true,
                writeExr: true);
        }

        // SurfaceInputs の反復測定専用。GPU の HDR/Depth/Normals readback と PNG は維持し、
        // 大容量の EXR 証跡だけを省く。通常 CaptureHdr の既定動作は変えない。
        internal static Capture CaptureHdrWithoutExrForTests(
            Camera camera, Renderer target, string outputDirectory, string stem,
            bool captureRendererMask, bool standardRequest)
        {
            return CaptureHdrCore(camera, target, outputDirectory, stem,
                960, 540, null, requireInputBuffers: true,
                captureRendererMask: captureRendererMask,
                previewDisplayColor: false, standardRequest: standardRequest, writeExr: false);
        }

        private static Capture CaptureHdrCore(
            Camera camera, Renderer target, string outputDirectory, string stem,
            int width, int height, Bounds? physicalBounds,
            bool requireInputBuffers, bool captureRendererMask, bool previewDisplayColor,
            bool standardRequest, bool writeExr)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (target == null) throw new ArgumentNullException(nameof(target));
            Directory.CreateDirectory(outputDirectory);

            var renderTexture = new RenderTexture(
                width, height, 24, RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear)
            {
                name = "Lighting Verification HDR"
            };
            Texture2D hdr = null;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            UniversalAdditionalCameraData additionalCameraData =
                camera.GetComponent<UniversalAdditionalCameraData>();
            VolumeManager volumeManager = VolumeManager.instance;
            // Render Pipeline Asset を差し替えた直後は、次の描画まで URP が作られず、VolumeManager も使えない。
            // 描画の要求に対応しているかを尋ねると、描画せずに URP が用意される。
            if (!volumeManager.isInitialized)
                RenderPipeline.SupportsRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTexture });
            // SingleCameraRequest の後に共有 stack を null へ戻すと、次の通常 Camera が
            // URP の post-process depth 判定で失敗する。初回描画前も default stack を正本にする。
            if (volumeManager.isInitialized && volumeManager.stack == null)
                volumeManager.ResetMainStack();
            VolumeStack previousVolumeStack = volumeManager.stack;
            VolumeStack previousCameraStack = additionalCameraData != null
                ? additionalCameraData.volumeStack
                : null;
            VolumeStack requestVolumeStack = null;
            void PrepareRequestVolumeStack()
            {
                if (additionalCameraData == null)
                    return;
                requestVolumeStack = volumeManager.CreateStack();
                Transform trigger = additionalCameraData.volumeTrigger != null
                    ? additionalCameraData.volumeTrigger
                    : camera.transform;
                volumeManager.Update(requestVolumeStack, trigger,
                    additionalCameraData.volumeLayerMask);
                additionalCameraData.volumeStack = requestVolumeStack;
                volumeManager.stack = requestVolumeStack;
            }

            using var inputCapture = new CameraInputCaptureSession(camera, width, height);
            try
            {
                if (!renderTexture.Create())
                    throw new InvalidOperationException(
                        "HDR RenderTexture could not be created.");
                // URPのSingleCameraRequestは通常Camera経路の
                // UpdateVolumeFrameworkを呼ばない。APV worldOffsetを含む
                // Camera専用stackを、要求中だけ明示的に準備する。
                PrepareRequestVolumeStack();
                camera.targetTexture = renderTexture;
                if (standardRequest)
                {
                    var request = new RenderPipeline.StandardRequest { destination = renderTexture };
                    if (!RenderPipeline.SupportsRenderRequest(camera, request))
                        throw new InvalidOperationException("The active render pipeline does not support StandardRequest.");
                    RenderPipeline.SubmitRenderRequest(camera, request);
                }
                else
                {
                    var request = new UniversalRenderPipeline.SingleCameraRequest { destination = renderTexture };
                    if (!RenderPipeline.SupportsRenderRequest(camera, request))
                        throw new InvalidOperationException("The active render pipeline does not support SingleCameraRequest.");
                    // Render Pipeline Asset が変わった後の最初の要求では、Unity が描画の直前に URP を作り直し、準備した stack を片づける。
                    // そのままだと、既定の Volume Profile を反映しない初期値（SSAO は GTAO）で描かれるため、作り直しの直後に準備し直す。
                    // SupportsRenderRequest で先に作っても、作り直しの予約は次の描画まで残るので防げない。
                    RenderPipelineManager.activeRenderPipelineCreated += PrepareRequestVolumeStack;
                    try
                    {
                        RenderPipeline.SubmitRenderRequest(camera, request);
                    }
                    finally
                    {
                        RenderPipelineManager.activeRenderPipelineCreated -= PrepareRequestVolumeStack;
                    }
                    if (requestVolumeStack != null && !requestVolumeStack.isValid)
                        throw new InvalidOperationException("The Volume stack was discarded while capturing.");
                }
                inputCapture.CompleteReadback();
                if (requireInputBuffers && !inputCapture.WasCaptured)
                    throw new InvalidOperationException(
                        "Camera Depth/Normals input capture did not run for the target camera.");
                hdr = new Texture2D(
                    width, height, TextureFormat.RGBAHalf, false, true);
                RenderTexture.active = renderTexture;
                hdr.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                hdr.Apply(false, false);

                Color[] pixels = hdr.GetPixels();
                // 本描画時のpacketと実URP行列を独立drawへ渡す。再Applyで別revisionへ変えない。
                var capture = new Capture(pixels,
                    inputCapture.DepthPixels ?? Array.Empty<Color>(),
                    inputCapture.NormalPixels ?? Array.Empty<Color>(),
                    new bool[width * height], width, height,
                    inputCapture.ProjectionMatrix, inputCapture.ViewMatrix,
                    inputCapture.CameraPosition, inputCapture.CameraNearClipPlane,
                    inputCapture.CameraFarClipPlane, inputCapture.HasRadialSnapshot,
                    inputCapture.RadialActive, inputCapture.RadialEyeAtWarpCenter,
                    inputCapture.RadialSettings, inputCapture.RadialGpuFrame,
                    inputCapture.RadialSnapshot, inputCapture.GpuProjectionMatrix);
                if (captureRendererMask)
                {
                    bool[] measuredMask = CreateRendererGpuMask(camera, new[] { target }, width, height, capture);
                    Array.Copy(measuredMask, capture.Mask, measuredMask.Length);
                }
                bool[] mask = capture.Mask;
                if (writeExr)
                    File.WriteAllBytes(
                        Path.Combine(outputDirectory, stem + ".exr"),
                        hdr.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                WritePreviewPng(pixels, width, height,
                    Path.Combine(outputDirectory, stem + ".png"), previewDisplayColor);
                if (captureRendererMask)
                    WriteMaskPng(mask, width, height,
                        Path.Combine(outputDirectory, stem + "-id.png"));
                if (inputCapture.WasCaptured)
                {
                    WriteInputTexture(
                        inputCapture.DepthPixels, width, height,
                        Path.Combine(outputDirectory, stem + "-depth-input"), true, writeExr);
                    WriteInputTexture(
                        inputCapture.NormalPixels, width, height,
                        Path.Combine(outputDirectory, stem + "-normal-input"), false, writeExr);
                }
                return capture;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                if (additionalCameraData != null)
                    additionalCameraData.volumeStack = previousCameraStack;
                // 描画の要求で URP が作り直されると、前の stack は片づけずみです。戻すと次の Camera が失敗します。
                if (previousVolumeStack != null && previousVolumeStack.isValid)
                    volumeManager.stack = previousVolumeStack;
                else if (volumeManager.isInitialized)
                    volumeManager.ResetMainStack();
                if (requestVolumeStack != null)
                    volumeManager.DestroyStack(requestVolumeStack);
                RenderTexture.active = previousActive;
                if (hdr != null)
                    UnityEngine.Object.DestroyImmediate(hdr);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        /// <summary>同じ物理表面を示すマスク内でHDR値を比較します。</summary>
        public static LightingVerificationMetrics Compare(
            Capture reference,
            Capture candidate,
            string runId,
            LightingVerificationFeature feature,
            string rendererMode,
            float viewScale)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Capture dimensions must match.");

            int length = reference.Pixels.Length;
            var errors = new float[length];
            int count = 0;
            double referenceLuminance = 0d;
            double candidateLuminance = 0d;
            for (int i = 0; i < length; i++)
            {
                if (!reference.Mask[i] || !candidate.Mask[i]) continue;
                Color expected = reference.Pixels[i];
                Color actual = candidate.Pixels[i];
                if (!IsFinite(expected) || !IsFinite(actual)) continue;

                referenceLuminance += Luminance(expected);
                candidateLuminance += Luminance(actual);
                float denominator = Mathf.Max(
                    Mathf.Max(expected.r, Mathf.Max(expected.g, expected.b)), 0.05f);
                errors[count++] = Mathf.Max(
                    Mathf.Abs(actual.r - expected.r),
                    Mathf.Max(Mathf.Abs(actual.g - expected.g),
                        Mathf.Abs(actual.b - expected.b))) / denominator;
            }

            Array.Sort(errors, 0, count);
            float referenceMean = count > 0 ? (float)(referenceLuminance / count) : 0f;
            float candidateMean = count > 0 ? (float)(candidateLuminance / count) : 0f;
            var metrics = new LightingVerificationMetrics
            {
                runId = runId,
                feature = feature.ToString(),
                rendererMode = rendererMode,
                comparisonMode = "SamePixel",
                viewScale = viewScale,
                measuredPixelCount = count,
                referenceMeanLuminance = referenceMean,
                candidateMeanLuminance = candidateMean,
                meanLuminanceRatio = referenceMean > 1.0e-6f
                    ? candidateMean / referenceMean
                    : 0f,
                normalizedRgbErrorP95 = count > 0
                    ? errors[Mathf.Clamp(Mathf.CeilToInt(count * 0.95f) - 1, 0, count - 1)]
                    : float.PositiveInfinity
            };
            metrics.Evaluate();
            return metrics;
        }

        /// <summary>
        /// Mesh上の同じ物理表面点を標準CameraとRadial Cameraへ個別に投影し、
        /// 対応する線形HDR値を比較します。
        /// </summary>
        /// <remarks>
        /// 異なる投影の同一画素は異なる物理点を指します。特に球では、その差が法線、
        /// Fresnel、Reflection Probeの参照方向の差として測定値へ混入します。この比較は
        /// 三角形内の同じbarycentric位置を両画像へ投影し、輪郭2pxを除いて評価します。
        /// </remarks>
        public static LightingVerificationMetrics ComparePhysicalSurface(
            Capture reference,
            Camera referenceCamera,
            Capture candidate,
            Camera candidateCamera,
            Renderer physicalTarget,
            string runId,
            LightingVerificationFeature feature,
            string rendererMode,
            float viewScale)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (referenceCamera == null) throw new ArgumentNullException(nameof(referenceCamera));
            if (candidateCamera == null) throw new ArgumentNullException(nameof(candidateCamera));
            if (physicalTarget == null) throw new ArgumentNullException(nameof(physicalTarget));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Capture dimensions must match.");

            MeshFilter filter = physicalTarget.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                throw new InvalidOperationException(
                    "Physical surface comparison requires a MeshFilter mesh.");

            ReadMeshGeometry(mesh, out Vector3[] vertices,
                out Vector3[] normals, out int[] triangles);
            if (vertices.Length == 0 || triangles.Length < 3)
                throw new InvalidOperationException("Comparison mesh does not contain triangles.");

            var errors = new float[(triangles.Length / 3) * SurfaceBarycentrics.Length];
            int count = 0;
            double referenceLuminance = 0d;
            double candidateLuminance = 0d;
            if (!TryBuildPhysicalLocalToWorld(
                    physicalTarget, referenceCamera, out Matrix4x4 localToWorld))
                throw new InvalidOperationException(
                    $"Could not resolve Logical render pose for {physicalTarget.name}.");
            Matrix4x4 normalToWorld = localToWorld.inverse.transpose;

            for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
            {
                int index0 = triangles[triangle];
                int index1 = triangles[triangle + 1];
                int index2 = triangles[triangle + 2];
                Vector3 local0 = vertices[index0];
                Vector3 local1 = vertices[index1];
                Vector3 local2 = vertices[index2];
                Vector3 faceNormal = Vector3.Cross(local1 - local0, local2 - local0).normalized;
                Vector3 normal0 = normals.Length == vertices.Length ? normals[index0] : faceNormal;
                Vector3 normal1 = normals.Length == vertices.Length ? normals[index1] : faceNormal;
                Vector3 normal2 = normals.Length == vertices.Length ? normals[index2] : faceNormal;
                Vector3 world0 = localToWorld.MultiplyPoint3x4(local0);
                Vector3 world1 = localToWorld.MultiplyPoint3x4(local1);
                Vector3 world2 = localToWorld.MultiplyPoint3x4(local2);

                for (int sampleIndex = 0; sampleIndex < SurfaceBarycentrics.Length; sampleIndex++)
                {
                    Vector3 barycentric = SurfaceBarycentrics[sampleIndex];
                    Vector3 localPoint = local0 * barycentric.x +
                        local1 * barycentric.y + local2 * barycentric.z;
                    Vector3 localNormal = normal0 * barycentric.x +
                        normal1 * barycentric.y + normal2 * barycentric.z;
                    Vector3 worldPoint = localToWorld.MultiplyPoint3x4(localPoint);
                    Vector3 worldNormal = normalToWorld.MultiplyVector(localNormal).normalized;
                    Vector3 toCamera = referenceCamera.transform.position - worldPoint;
                    if (toCamera.sqrMagnitude <= 1.0e-8f)
                        continue;

                    // Importer normals and split shells can disagree with triangle winding.
                    // Raw-depth equality below is the authoritative visible-surface proof.
                    if (!TryProjectPhysicalTrianglePoint(
                            reference, referenceCamera, world0, world1, world2, barycentric,
                            out Vector3 referenceViewport) ||
                        !TryProjectPhysicalTrianglePoint(
                            candidate, candidateCamera, world0, world1, world2, barycentric,
                            out Vector3 candidateViewport) ||
                        !IsVisiblePhysicalSurfaceSample(
                            reference,
                            worldPoint,
                            referenceViewport) ||
                        !IsVisiblePhysicalSurfaceSample(
                            candidate,
                            worldPoint,
                            candidateViewport) ||
                        !TrySampleInterior(reference, referenceViewport, out Color expected) ||
                        !TrySampleInterior(candidate, candidateViewport, out Color actual) ||
                        !IsFinite(expected) || !IsFinite(actual))
                    {
                        continue;
                    }

                    referenceLuminance += Luminance(expected);
                    candidateLuminance += Luminance(actual);
                    float denominator = Mathf.Max(
                        Mathf.Max(expected.r, Mathf.Max(expected.g, expected.b)), 0.05f);
                    errors[count++] = Mathf.Max(
                        Mathf.Abs(actual.r - expected.r),
                        Mathf.Max(Mathf.Abs(actual.g - expected.g),
                            Mathf.Abs(actual.b - expected.b))) / denominator;
                }
            }

            Array.Sort(errors, 0, count);
            float referenceMean = count > 0 ? (float)(referenceLuminance / count) : 0f;
            float candidateMean = count > 0 ? (float)(candidateLuminance / count) : 0f;
            var metrics = new LightingVerificationMetrics
            {
                runId = runId,
                feature = feature.ToString(),
                rendererMode = rendererMode,
                comparisonMode = "PhysicalSurface",
                viewScale = viewScale,
                measuredPixelCount = count,
                measuredSurfaceSampleCount = count,
                referenceMeanLuminance = referenceMean,
                candidateMeanLuminance = candidateMean,
                meanLuminanceRatio = referenceMean > 1.0e-6f
                    ? candidateMean / referenceMean
                    : 0f,
                normalizedRgbErrorP95 = count > 0
                    ? errors[Mathf.Clamp(Mathf.CeilToInt(count * 0.95f) - 1, 0, count - 1)]
                    : float.PositiveInfinity
            };
            metrics.Evaluate();
            return metrics;
        }

        /// <summary>
        /// Mesh上の同じ物理表面点で、URPが公開した線形Eye DepthとWorld Normalを比較します。
        /// </summary>
        public static LightingVerificationInputMetrics ComparePhysicalInputs(
            Capture reference,
            Camera referenceCamera,
            Capture candidate,
            Camera candidateCamera,
            Renderer physicalTarget,
            string runId,
            LightingVerificationFeature feature,
            string rendererMode)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (referenceCamera == null) throw new ArgumentNullException(nameof(referenceCamera));
            if (candidateCamera == null) throw new ArgumentNullException(nameof(candidateCamera));
            if (physicalTarget == null) throw new ArgumentNullException(nameof(physicalTarget));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Capture dimensions must match.");

            MeshFilter filter = physicalTarget.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                throw new InvalidOperationException(
                    "Physical input comparison requires a MeshFilter mesh.");

            ReadMeshGeometry(mesh, out Vector3[] vertices,
                out Vector3[] normals, out int[] triangles);
            var referenceCandidateDepthErrors = new List<float>();
            var referenceExpectedDepthErrors = new List<float>();
            var candidateExpectedDepthErrors = new List<float>();
            var candidateRasterExpectedDepthErrors = new List<float>();
            var referenceRawDepthErrors = new List<float>();
            var candidateRawDepthErrors = new List<float>();
            var referenceCandidateNormalAngles = new List<float>();
            var referenceExpectedNormalAngles = new List<float>();
            var candidateExpectedNormalAngles = new List<float>();
            double referenceDepthSum = 0d;
            double candidateDepthSum = 0d;
            int physicalSurfaceSampleCount = 0;
            int referenceProjectedSampleCount = 0;
            int candidateProjectedSampleCount = 0;
            Vector2 referenceProjectedPixelMin = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 referenceProjectedPixelMax = new(float.NegativeInfinity, float.NegativeInfinity);
            Vector2 candidateProjectedPixelMin = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 candidateProjectedPixelMax = new(float.NegativeInfinity, float.NegativeInfinity);
            GetMaskPixelBounds(reference, out Vector2 referenceGpuIdPixelMin,
                out Vector2 referenceGpuIdPixelMax);
            GetMaskPixelBounds(candidate, out Vector2 candidateGpuIdPixelMin,
                out Vector2 candidateGpuIdPixelMax);
            int referenceGpuIdSampleCount = 0;
            int candidateGpuIdSampleCount = 0;
            int referenceDepthTextureSampleCount = 0;
            int candidateDepthTextureSampleCount = 0;
            int referenceExpectedDepthSampleCount = 0;
            int candidateExpectedDepthSampleCount = 0;
            int projectedDepthSampleCount = 0;
            int referenceVisibleDepthSampleCount = 0;
            int candidateVisibleDepthSampleCount = 0;
            int rejectedDepthSampleCount = 0;
            if (!TryBuildPhysicalLocalToWorld(
                    physicalTarget, referenceCamera, out Matrix4x4 localToWorld))
                throw new InvalidOperationException(
                    $"Could not resolve Logical render pose for {physicalTarget.name}.");
            Matrix4x4 normalToWorld = localToWorld.inverse.transpose;

            for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
            {
                int index0 = triangles[triangle];
                int index1 = triangles[triangle + 1];
                int index2 = triangles[triangle + 2];
                Vector3 local0 = vertices[index0];
                Vector3 local1 = vertices[index1];
                Vector3 local2 = vertices[index2];
                Vector3 faceNormal = Vector3.Cross(local1 - local0, local2 - local0).normalized;
                Vector3 normal0 = normals.Length == vertices.Length ? normals[index0] : faceNormal;
                Vector3 normal1 = normals.Length == vertices.Length ? normals[index1] : faceNormal;
                Vector3 normal2 = normals.Length == vertices.Length ? normals[index2] : faceNormal;
                Vector3 world0 = localToWorld.MultiplyPoint3x4(local0);
                Vector3 world1 = localToWorld.MultiplyPoint3x4(local1);
                Vector3 world2 = localToWorld.MultiplyPoint3x4(local2);

                foreach (Vector3 barycentric in SurfaceBarycentrics)
                {
                    Vector3 localPoint = local0 * barycentric.x +
                        local1 * barycentric.y + local2 * barycentric.z;
                    Vector3 localNormal = normal0 * barycentric.x +
                        normal1 * barycentric.y + normal2 * barycentric.z;
                    Vector3 worldPoint = localToWorld.MultiplyPoint3x4(localPoint);
                    Vector3 expectedNormal = normalToWorld.MultiplyVector(localNormal).normalized;
                    physicalSurfaceSampleCount++;
                    Vector3 toCamera = referenceCamera.transform.position - worldPoint;
                    if (toCamera.sqrMagnitude <= 1.0e-8f)
                        continue;

                    bool referenceProjected = TryProjectPhysicalTrianglePoint(
                        reference, referenceCamera, world0, world1, world2, barycentric,
                        out Vector3 referenceViewport);
                    bool candidateProjected = TryProjectPhysicalTrianglePoint(
                        candidate, candidateCamera, world0, world1, world2, barycentric,
                        out Vector3 candidateViewport);
                    if (referenceProjected)
                    {
                        referenceProjectedSampleCount++;
                        AccumulatePixelBounds(reference, referenceViewport,
                            ref referenceProjectedPixelMin, ref referenceProjectedPixelMax);
                    }
                    if (candidateProjected)
                    {
                        candidateProjectedSampleCount++;
                        AccumulatePixelBounds(candidate, candidateViewport,
                            ref candidateProjectedPixelMin, ref candidateProjectedPixelMax);
                    }
                    if (!referenceProjected || !candidateProjected)
                        continue;
                    if (ContainsMaskPixel(reference, referenceViewport))
                        referenceGpuIdSampleCount++;
                    if (ContainsMaskPixel(candidate, candidateViewport))
                        candidateGpuIdSampleCount++;

                    bool referenceSampled = TrySampleInterior(
                        reference.DepthPixels, reference.Mask,
                        reference.Width, reference.Height,
                        referenceViewport, out Color referenceDepthPixel);
                    bool candidateSampled = TrySampleInterior(
                        candidate.DepthPixels, candidate.Mask,
                        candidate.Width, candidate.Height,
                        candidateViewport, out Color candidateDepthPixel);
                    if (referenceSampled) referenceDepthTextureSampleCount++;
                    if (candidateSampled) candidateDepthTextureSampleCount++;
                    bool referenceExpected = TryGetExpectedRasterDepth(
                        reference, worldPoint,
                        out float referenceRasterExpectedDepth,
                        out float referenceExpectedRawDepth);
                    bool candidateExpected = TryGetExpectedRasterDepth(
                        candidate, worldPoint,
                        out float candidateRasterExpectedDepth,
                        out float candidateExpectedRawDepth);
                    if (referenceExpected) referenceExpectedDepthSampleCount++;
                    if (candidateExpected) candidateExpectedDepthSampleCount++;

                    bool visiblePhysicalSurface = false;
                    if (referenceSampled && candidateSampled &&
                        float.IsFinite(referenceDepthPixel.r) &&
                        float.IsFinite(candidateDepthPixel.r) &&
                        float.IsFinite(referenceDepthPixel.g) &&
                        float.IsFinite(candidateDepthPixel.g) &&
                        referenceDepthPixel.r > 0f && candidateDepthPixel.r > 0f &&
                        referenceExpected && candidateExpected)
                    {
                        projectedDepthSampleCount++;
                        float referenceExpectedDepth = Vector3.Dot(
                            referenceCamera.transform.forward,
                            worldPoint - referenceCamera.transform.position);
                        float candidateExpectedDepth = Vector3.Dot(
                            candidateCamera.transform.forward,
                            worldPoint - candidateCamera.transform.position);
                        float referenceRawDepthError = Mathf.Abs(
                            referenceDepthPixel.g - referenceExpectedRawDepth);
                        float candidateRawDepthError = Mathf.Abs(
                            candidateDepthPixel.g - candidateExpectedRawDepth);
                        referenceRawDepthErrors.Add(referenceRawDepthError);
                        candidateRawDepthErrors.Add(candidateRawDepthError);
                        bool referenceVisible = referenceRawDepthError <= RawDepthMatchTolerance;
                        bool candidateVisible = candidateRawDepthError <= RawDepthMatchTolerance;
                        if (referenceVisible) referenceVisibleDepthSampleCount++;
                        if (candidateVisible)
                        {
                            candidateVisibleDepthSampleCount++;
                            candidateRasterExpectedDepthErrors.Add(Mathf.Abs(
                                candidateDepthPixel.r - candidateRasterExpectedDepth));
                        }
                        visiblePhysicalSurface = referenceVisible && candidateVisible;
                        if (visiblePhysicalSurface)
                        {
                            referenceDepthSum += referenceDepthPixel.r;
                            candidateDepthSum += candidateDepthPixel.r;
                            referenceCandidateDepthErrors.Add(
                                Mathf.Abs(referenceDepthPixel.r - candidateDepthPixel.r));
                            referenceExpectedDepthErrors.Add(
                                Mathf.Abs(referenceDepthPixel.r - referenceExpectedDepth));
                            candidateExpectedDepthErrors.Add(
                                Mathf.Abs(candidateDepthPixel.r - candidateExpectedDepth));
                        }
                        else
                        {
                            rejectedDepthSampleCount++;
                        }
                    }

                    if (visiblePhysicalSurface && TrySampleInterior(
                            reference.NormalPixels, reference.Mask,
                            reference.Width, reference.Height,
                            referenceViewport, out Color referenceNormalPixel) &&
                        TrySampleInterior(
                            candidate.NormalPixels, candidate.Mask,
                            candidate.Width, candidate.Height,
                            candidateViewport, out Color candidateNormalPixel) &&
                        TryDecodeNormal(referenceNormalPixel, out Vector3 referenceNormal) &&
                        TryDecodeNormal(candidateNormalPixel, out Vector3 candidateNormal))
                    {
                        referenceCandidateNormalAngles.Add(
                            Vector3.Angle(referenceNormal, candidateNormal));
                        referenceExpectedNormalAngles.Add(
                            Vector3.Angle(referenceNormal, expectedNormal));
                        candidateExpectedNormalAngles.Add(
                            Vector3.Angle(candidateNormal, expectedNormal));
                    }
                }
            }

            int depthCount = referenceCandidateDepthErrors.Count;
            return new LightingVerificationInputMetrics
            {
                runId = runId,
                feature = feature.ToString(),
                rendererMode = rendererMode,
                meshVertexCount = vertices.Length,
                meshTriangleCount = triangles.Length / 3,
                physicalSurfaceSampleCount = physicalSurfaceSampleCount,
                referenceProjectedSampleCount = referenceProjectedSampleCount,
                candidateProjectedSampleCount = candidateProjectedSampleCount,
                referenceProjectedPixelMin = referenceProjectedPixelMin,
                referenceProjectedPixelMax = referenceProjectedPixelMax,
                candidateProjectedPixelMin = candidateProjectedPixelMin,
                candidateProjectedPixelMax = candidateProjectedPixelMax,
                referenceGpuIdPixelMin = referenceGpuIdPixelMin,
                referenceGpuIdPixelMax = referenceGpuIdPixelMax,
                candidateGpuIdPixelMin = candidateGpuIdPixelMin,
                candidateGpuIdPixelMax = candidateGpuIdPixelMax,
                referenceGpuIdSampleCount = referenceGpuIdSampleCount,
                candidateGpuIdSampleCount = candidateGpuIdSampleCount,
                referenceDepthTextureSampleCount = referenceDepthTextureSampleCount,
                candidateDepthTextureSampleCount = candidateDepthTextureSampleCount,
                referenceExpectedDepthSampleCount = referenceExpectedDepthSampleCount,
                candidateExpectedDepthSampleCount = candidateExpectedDepthSampleCount,
                projectedDepthSampleCount = projectedDepthSampleCount,
                referenceVisibleDepthSampleCount = referenceVisibleDepthSampleCount,
                candidateVisibleDepthSampleCount = candidateVisibleDepthSampleCount,
                measuredDepthSampleCount = depthCount,
                rejectedDepthSampleCount = rejectedDepthSampleCount,
                measuredNormalSampleCount = referenceCandidateNormalAngles.Count,
                referenceRawDepthMeanAbsoluteError = Mean(referenceRawDepthErrors),
                referenceRawDepthP95AbsoluteError = Percentile95(referenceRawDepthErrors),
                candidateRawDepthMeanAbsoluteError = Mean(candidateRawDepthErrors),
                candidateRawDepthP95AbsoluteError = Percentile95(candidateRawDepthErrors),
                referenceMeanLinearEyeDepth = depthCount > 0
                    ? (float)(referenceDepthSum / depthCount)
                    : 0f,
                candidateMeanLinearEyeDepth = depthCount > 0
                    ? (float)(candidateDepthSum / depthCount)
                    : 0f,
                referenceCandidateDepthMeanAbsoluteError = Mean(referenceCandidateDepthErrors),
                referenceCandidateDepthP95AbsoluteError = Percentile95(referenceCandidateDepthErrors),
                referenceExpectedDepthMeanAbsoluteError = Mean(referenceExpectedDepthErrors),
                referenceExpectedDepthP95AbsoluteError = Percentile95(referenceExpectedDepthErrors),
                candidateExpectedDepthMeanAbsoluteError = Mean(candidateExpectedDepthErrors),
                candidateExpectedDepthP95AbsoluteError = Percentile95(candidateExpectedDepthErrors),
                candidateRasterExpectedDepthMeanAbsoluteError =
                    Mean(candidateRasterExpectedDepthErrors),
                candidateRasterExpectedDepthP95AbsoluteError =
                    Percentile95(candidateRasterExpectedDepthErrors),
                referenceCameraNearClipPlane = reference.CameraNearClipPlane,
                referenceProjectionNearClipPlane = GetProjectionNearClip(reference),
                referenceCameraFarClipPlane = reference.CameraFarClipPlane,
                referenceProjectionFarClipPlane = GetProjectionFarClip(reference),
                candidateCameraNearClipPlane = candidate.CameraNearClipPlane,
                candidateProjectionNearClipPlane = GetProjectionNearClip(candidate),
                candidateCameraFarClipPlane = candidate.CameraFarClipPlane,
                candidateProjectionFarClipPlane = GetProjectionFarClip(candidate),
                candidateRadialActive = candidate.RadialActive,
                candidateRadialEyeAtWarpCenter = candidate.RadialEyeAtWarpCenter,
                candidateRadialScale = Omni.RadialSettings.RadialScale,
                candidateRadialMode = candidate.RadialGpuFrame.Mode,
                candidateLog2ViewScale = candidate.RadialGpuFrame.Log2ViewScale,
                referenceCandidateNormalMeanAngle = Mean(referenceCandidateNormalAngles),
                referenceCandidateNormalP95Angle = Percentile95(referenceCandidateNormalAngles),
                referenceExpectedNormalMeanAngle = Mean(referenceExpectedNormalAngles),
                referenceExpectedNormalP95Angle = Percentile95(referenceExpectedNormalAngles),
                candidateExpectedNormalMeanAngle = Mean(candidateExpectedNormalAngles),
                candidateExpectedNormalP95Angle = Percentile95(candidateExpectedNormalAngles)
            };
        }

        /// <summary>
        /// ImporterのRead/Write設定を変更せず、CPU readableでないFBXも読み取り専用
        /// MeshDataから検証用の頂点・法線・三角形へ展開します。
        /// </summary>
        /// <summary>
        /// Unity Transformが表示Proxyの場合も、GPUへ渡すLogical RenderPoseと同じ
        /// camera-relative有限変換から検証用object-to-world行列を構築します。
        /// </summary>
        private static bool TryBuildPhysicalLocalToWorld(
            Renderer renderer,
            Camera camera,
            out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            if (renderer == null || camera == null)
                return false;
            if (TryBuildPhysicalLocalToWorldFromMpb(renderer, camera, out matrix))
                return true;
            if (!Omni.Logical.RenderPose.TryResolve(
                    camera.transform, out Omni.Logical.RenderPose cameraPose) ||
                !cameraPose.TryGetPosition(out Omni.Logical.Position3 cameraPosition) ||
                !Omni.RadialGlobalRenderSystem.TryResolveRenderPose(
                    renderer, camera, default, out Omni.Logical.RenderPose targetPose) ||
                !Omni.Rendering.Radial.DrawTransform.TryCreate(
                    cameraPosition, in targetPose,
                    out Omni.Rendering.Radial.DrawTransform drawTransform) ||
                !TryComposeFiniteRelative(drawTransform, float3.zero, out float3 origin) ||
                !TryComposeFiniteRelative(drawTransform, new float3(1f, 0f, 0f),
                    out float3 pointX) ||
                !TryComposeFiniteRelative(drawTransform, new float3(0f, 1f, 0f),
                    out float3 pointY) ||
                !TryComposeFiniteRelative(drawTransform, new float3(0f, 0f, 1f),
                    out float3 pointZ))
            {
                return false;
            }

            float3 axisX = pointX - origin;
            float3 axisY = pointY - origin;
            float3 axisZ = pointZ - origin;
            Vector3 cameraWorld = camera.transform.position;
            matrix = new Matrix4x4(
                new Vector4(axisX.x, axisX.y, axisX.z, 0f),
                new Vector4(axisY.x, axisY.y, axisY.z, 0f),
                new Vector4(axisZ.x, axisZ.y, axisZ.z, 0f),
                new Vector4(
                    cameraWorld.x + origin.x,
                    cameraWorld.y + origin.y,
                    cameraWorld.z + origin.z,
                    1f));
            Vector3 finitePosition = matrix.MultiplyPoint3x4(Vector3.zero);
            Vector3 finiteBasis = matrix.MultiplyVector(Vector3.one);
            return float.IsFinite(finitePosition.x) &&
                float.IsFinite(finitePosition.y) &&
                float.IsFinite(finitePosition.z) &&
                float.IsFinite(finiteBasis.x) &&
                float.IsFinite(finiteBasis.y) &&
                float.IsFinite(finiteBasis.z);
        }

        private static bool TryBuildPhysicalLocalToWorldFromMpb(
            Renderer renderer,
            Camera camera,
            out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            int useId = Shader.PropertyToID("_RadialGlobal_UseRadialTransform");
            if (block.GetFloat(useId) <= 0.5f)
                return false;

            Vector4 relative = block.GetVector(
                Shader.PropertyToID("_RadialGlobal_RadialTransformRelative"));
            Vector4 exponents = block.GetVector(
                Shader.PropertyToID("_RadialGlobal_RadialTransformExponents"));
            Vector4 row0 = block.GetVector(
                Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow0"));
            Vector4 row1 = block.GetVector(
                Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow1"));
            Vector4 row2 = block.GetVector(
                Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow2"));
            float positionScale = Mathf.Pow(2f, exponents.x);
            float basisScale = Mathf.Pow(2f, exponents.y);
            if (!float.IsFinite(positionScale) || !float.IsFinite(basisScale))
                return false;

            Vector3 cameraWorld = camera.transform.position;
            matrix = new Matrix4x4(
                new Vector4(row0.x * basisScale, row1.x * basisScale,
                    row2.x * basisScale, 0f),
                new Vector4(row0.y * basisScale, row1.y * basisScale,
                    row2.y * basisScale, 0f),
                new Vector4(row0.z * basisScale, row1.z * basisScale,
                    row2.z * basisScale, 0f),
                new Vector4(
                    cameraWorld.x + relative.x * positionScale,
                    cameraWorld.y + relative.y * positionScale,
                    cameraWorld.z + relative.z * positionScale,
                    1f));
            return IsFinite(matrix);
        }

        private static bool TryComposeFiniteRelative(
            in Omni.Rendering.Radial.DrawTransform drawTransform,
            in float3 local,
            out float3 relative)
        {
            relative = float3.zero;
            if (!drawTransform.TryComposeLocalPoint(
                    local, out float3 mantissa, out float exponent))
                return false;
            relative = mantissa * math.exp2(exponent);
            return math.all(math.isfinite(relative));
        }

        private static bool IsFinite(Matrix4x4 value)
        {
            for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
            {
                if (!float.IsFinite(value[row, column])) return false;
            }
            return true;
        }

        private static void ReadMeshGeometry(
            Mesh mesh,
            out Vector3[] vertices,
            out Vector3[] normals,
            out int[] triangles)
        {
            using Mesh.MeshDataArray meshDataArray =
                Mesh.AcquireReadOnlyMeshData(mesh);
            if (meshDataArray.Length != 1)
                throw new InvalidOperationException(
                    $"Expected one read-only MeshData entry; found={meshDataArray.Length}.");

            Mesh.MeshData meshData = meshDataArray[0];
            using var positions = new NativeArray<Vector3>(
                meshData.vertexCount, Allocator.Temp,
                NativeArrayOptions.UninitializedMemory);
            meshData.GetVertices(positions);
            vertices = positions.ToArray();

            if (meshData.HasVertexAttribute(VertexAttribute.Normal))
            {
                using var sourceNormals = new NativeArray<Vector3>(
                    meshData.vertexCount, Allocator.Temp,
                    NativeArrayOptions.UninitializedMemory);
                meshData.GetNormals(sourceNormals);
                normals = sourceNormals.ToArray();
            }
            else
            {
                normals = Array.Empty<Vector3>();
            }

            var triangleIndices = new List<int>();
            if (meshData.indexFormat == IndexFormat.UInt32)
            {
                NativeArray<uint> sourceIndices = meshData.GetIndexData<uint>();
                AppendTriangleIndices(meshData, sourceIndices, triangleIndices);
            }
            else
            {
                NativeArray<ushort> sourceIndices = meshData.GetIndexData<ushort>();
                AppendTriangleIndices(meshData, sourceIndices, triangleIndices);
            }
            triangles = triangleIndices.ToArray();
            if (vertices.Length == 0 || triangles.Length < 3)
                throw new InvalidOperationException(
                    $"Comparison mesh does not contain triangles: {mesh.name}.");
        }

        private static void AppendTriangleIndices(
            Mesh.MeshData meshData,
            NativeArray<uint> sourceIndices,
            List<int> destination)
        {
            for (int subMeshIndex = 0;
                 subMeshIndex < meshData.subMeshCount;
                 subMeshIndex++)
            {
                SubMeshDescriptor subMesh = meshData.GetSubMesh(subMeshIndex);
                if (subMesh.topology != MeshTopology.Triangles)
                    continue;
                int end = subMesh.indexStart + subMesh.indexCount;
                for (int index = subMesh.indexStart; index < end; index++)
                    destination.Add(checked((int)sourceIndices[index]));
            }
        }

        private static void AppendTriangleIndices(
            Mesh.MeshData meshData,
            NativeArray<ushort> sourceIndices,
            List<int> destination)
        {
            for (int subMeshIndex = 0;
                 subMeshIndex < meshData.subMeshCount;
                 subMeshIndex++)
            {
                SubMeshDescriptor subMesh = meshData.GetSubMesh(subMeshIndex);
                if (subMesh.topology != MeshTopology.Triangles)
                    continue;
                int end = subMesh.indexStart + subMesh.indexCount;
                for (int index = subMesh.indexStart; index < end; index++)
                    destination.Add(sourceIndices[index]);
            }
        }

        private static void AccumulatePixelBounds(
            Capture capture,
            Vector3 viewport,
            ref Vector2 minimum,
            ref Vector2 maximum)
        {
            var pixel = new Vector2(
                viewport.x * capture.Width,
                viewport.y * capture.Height);
            minimum = Vector2.Min(minimum, pixel);
            maximum = Vector2.Max(maximum, pixel);
        }

        private static void GetMaskPixelBounds(
            Capture capture,
            out Vector2 minimum,
            out Vector2 maximum)
        {
            minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int index = 0; index < capture.Mask.Length; index++)
            {
                if (!capture.Mask[index]) continue;
                var pixel = new Vector2(index % capture.Width, index / capture.Width);
                minimum = Vector2.Min(minimum, pixel);
                maximum = Vector2.Max(maximum, pixel);
            }
        }

        private static bool ContainsMaskPixel(Capture capture, Vector3 viewport)
        {
            int x = Mathf.FloorToInt(viewport.x * capture.Width);
            int y = Mathf.FloorToInt(viewport.y * capture.Height);
            return x >= 0 && y >= 0 && x < capture.Width && y < capture.Height &&
                capture.Mask[y * capture.Width + x];
        }

        private static bool IsVisiblePhysicalSurfaceSample(
            Capture capture,
            Vector3 physicalWorldPoint,
            Vector3 viewport)
        {
            return TrySampleInterior(
                    capture.DepthPixels,
                    capture.Mask,
                    capture.Width,
                    capture.Height,
                    viewport,
                    out Color depthPixel) &&
                float.IsFinite(depthPixel.r) &&
                depthPixel.r > 0f &&
                float.IsFinite(depthPixel.g) &&
                TryGetExpectedRasterDepth(
                    capture,
                    physicalWorldPoint,
                    out _,
                    out float expectedRawDepth) &&
                Mathf.Abs(depthPixel.g - expectedRawDepth) <= RawDepthMatchTolerance;
        }

        private static bool TryGetExpectedRasterDepth(
            Capture capture,
            Vector3 physicalWorldPoint,
            out float rasterEyeDepth,
            out float rawDepth)
        {
            rasterEyeDepth = 0f;
            rawDepth = 0f;
            if (capture == null) return false;

            Vector3 viewPosition;
            if (capture.RadialActive)
            {
                if (!capture.HasRadialSnapshot || !capture.RadialEyeAtWarpCenter)
                    return false;

                Vector3 rasterCameraRelative =
                    physicalWorldPoint - capture.CameraPosition;
                if (!Omni.Logical.Vector3.TryFromFloat3(
                        new float3(
                            rasterCameraRelative.x,
                            rasterCameraRelative.y,
                            rasterCameraRelative.z),
                        out Omni.Logical.Vector3 logicalRelative) ||
                    !capture.RadialSettings.TryMap(
                        logicalRelative,
                        out float3 mapped))
                {
                    return false;
                }

                Vector4 row0 = capture.RadialGpuFrame.ViewRow0;
                Vector4 row1 = capture.RadialGpuFrame.ViewRow1;
                Vector4 row2 = capture.RadialGpuFrame.ViewRow2;
                var mappedRelative = new Vector3(mapped.x, mapped.y, mapped.z);
                viewPosition = new Vector3(
                    Vector3.Dot(new Vector3(row0.x, row0.y, row0.z), mappedRelative),
                    Vector3.Dot(new Vector3(row1.x, row1.y, row1.z), mappedRelative),
                    Vector3.Dot(new Vector3(row2.x, row2.y, row2.z), mappedRelative));
            }
            else
            {
                viewPosition = capture.ViewMatrix.MultiplyPoint3x4(physicalWorldPoint);
            }

            rasterEyeDepth = -viewPosition.z;
            Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(
                capture.ProjectionMatrix,
                renderIntoTexture: true);
            Vector4 clip = gpuProjection * new Vector4(
                viewPosition.x, viewPosition.y, viewPosition.z, 1f);
            if (!(rasterEyeDepth > 0f) || !float.IsFinite(rasterEyeDepth) ||
                !float.IsFinite(clip.z) || !float.IsFinite(clip.w) ||
                Mathf.Abs(clip.w) <= 1.0e-8f)
            {
                return false;
            }

            rawDepth = clip.z / clip.w;
            return float.IsFinite(rawDepth);
        }

        private static float GetProjectionNearClip(Capture capture)
        {
            return TryGetProjectionNearFar(capture.ProjectionMatrix, out float near, out _)
                ? near
                : float.NaN;
        }

        private static float GetProjectionFarClip(Capture capture)
        {
            return TryGetProjectionNearFar(capture.ProjectionMatrix, out _, out float far)
                ? far
                : float.NaN;
        }

        private static bool TryGetProjectionNearFar(
            Matrix4x4 projection,
            out float near,
            out float far)
        {
            near = float.NaN;
            far = float.NaN;
            float nearDenominator = projection.m22 - 1f;
            float farDenominator = projection.m22 + 1f;
            if (Mathf.Abs(projection.m32 + 1f) > 1.0e-4f ||
                Mathf.Abs(projection.m33) > 1.0e-4f ||
                Mathf.Abs(nearDenominator) <= 1.0e-8f ||
                Mathf.Abs(farDenominator) <= 1.0e-8f)
            {
                return false;
            }

            near = projection.m23 / nearDenominator;
            far = projection.m23 / farDenominator;
            return near > 0f && far > near &&
                float.IsFinite(near) && float.IsFinite(far);
        }

        public static void WriteMetrics(
            LightingVerificationMetrics metrics,
            string outputDirectory,
            string stem)
        {
            File.WriteAllText(
                Path.Combine(outputDirectory, stem + "-metrics.json"),
                JsonUtility.ToJson(metrics, true));
        }

        public static void WriteInputMetrics(
            LightingVerificationInputMetrics metrics,
            string outputDirectory,
            string stem)
        {
            File.WriteAllText(
                Path.Combine(outputDirectory, stem + "-inputs.json"),
                JsonUtility.ToJson(metrics, true));
        }

        /// <summary>同じ経路の影ON/OFFから、対象面内の影差分領域を抽出します。</summary>
        public static LightingVerificationShadowDifferenceMask CreateShadowDifferenceMask(
            Capture shadowOn,
            Capture shadowOff,
            bool useReceiverMask = true,
            float changedThreshold = 0.0001f)
        {
            if (shadowOn == null) throw new ArgumentNullException(nameof(shadowOn));
            if (shadowOff == null) throw new ArgumentNullException(nameof(shadowOff));
            if (shadowOn.Width != shadowOff.Width ||
                shadowOn.Height != shadowOff.Height)
            {
                throw new ArgumentException("Capture dimensions must match.");
            }

            return CreateShadowDifferenceMask(
                shadowOn.Pixels,
                shadowOn.Mask,
                shadowOff.Pixels,
                shadowOff.Mask,
                shadowOn.Width,
                shadowOn.Height,
                useReceiverMask,
                changedThreshold);
        }

        internal static LightingVerificationShadowDifferenceMask CreateShadowDifferenceMask(
            Color[] shadowOnPixels,
            bool[] shadowOnMask,
            Color[] shadowOffPixels,
            bool[] shadowOffMask,
            int width,
            int height,
            bool useReceiverMask,
            float changedThreshold)
        {
            int length = checked(width * height);
            if (width <= 0 || height <= 0 ||
                shadowOnPixels == null || shadowOffPixels == null ||
                shadowOnPixels.Length != length || shadowOffPixels.Length != length)
            {
                throw new ArgumentException("Shadow pixel buffers must match their dimensions.");
            }
            if (useReceiverMask &&
                (shadowOnMask == null || shadowOffMask == null ||
                 shadowOnMask.Length != length || shadowOffMask.Length != length))
            {
                throw new ArgumentException("Shadow receiver masks must match their dimensions.");
            }
            if (!(changedThreshold >= 0f) || !float.IsFinite(changedThreshold))
            {
                throw new ArgumentOutOfRangeException(nameof(changedThreshold));
            }

            var pixels = new bool[length];
            int sampleCount = 0;
            int affectedCount = 0;
            int minimumX = width;
            int minimumY = height;
            int maximumX = -1;
            int maximumY = -1;
            double xSum = 0d;
            double ySum = 0d;
            for (int index = 0; index < length; index++)
            {
                if (useReceiverMask &&
                    (!shadowOnMask[index] || !shadowOffMask[index]))
                {
                    continue;
                }

                sampleCount++;
                Color on = shadowOnPixels[index];
                Color off = shadowOffPixels[index];
                if (!IsFinite(on) || !IsFinite(off)) continue;
                float difference = Mathf.Max(
                    Mathf.Abs(on.r - off.r),
                    Mathf.Max(
                        Mathf.Abs(on.g - off.g),
                        Mathf.Abs(on.b - off.b)));
                if (difference <= changedThreshold) continue;

                pixels[index] = true;
                affectedCount++;
                int x = index % width;
                int y = index / width;
                minimumX = Mathf.Min(minimumX, x);
                minimumY = Mathf.Min(minimumY, y);
                maximumX = Mathf.Max(maximumX, x);
                maximumY = Mathf.Max(maximumY, y);
                xSum += x;
                ySum += y;
            }

            RectInt bounds = affectedCount > 0
                ? new RectInt(
                    minimumX,
                    minimumY,
                    maximumX - minimumX + 1,
                    maximumY - minimumY + 1)
                : new RectInt(0, 0, 0, 0);
            Vector2 centroid = affectedCount > 0
                ? new Vector2(
                    (float)(xSum / affectedCount),
                    (float)(ySum / affectedCount))
                : Vector2.zero;
            return new LightingVerificationShadowDifferenceMask(
                pixels,
                width,
                height,
                sampleCount,
                affectedCount,
                bounds,
                centroid);
        }

        /// <summary>同じ物理配置で得た2経路の影差分領域を比較します。</summary>
        public static LightingVerificationShadowParityMetrics CompareShadowDifferenceMasks(
            LightingVerificationShadowDifferenceMask reference,
            LightingVerificationShadowDifferenceMask candidate,
            string runId,
            string octaveCondition,
            string referenceRoute,
            string candidateRoute,
            float minimumIntersectionOverUnion = 0.9f,
            float maximumCentroidDistancePixels = 2f)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Shadow difference mask dimensions must match.");

            int intersection = 0;
            int union = 0;
            for (int index = 0; index < reference.Pixels.Length; index++)
            {
                bool referenceValue = reference.Pixels[index];
                bool candidateValue = candidate.Pixels[index];
                if (referenceValue && candidateValue) intersection++;
                if (referenceValue || candidateValue) union++;
            }

            var metrics = new LightingVerificationShadowParityMetrics
            {
                runId = runId,
                octaveCondition = octaveCondition,
                referenceRoute = referenceRoute,
                candidateRoute = candidateRoute,
                referenceSampleCount = reference.SampleCount,
                candidateSampleCount = candidate.SampleCount,
                referenceAffectedPixelCount = reference.AffectedPixelCount,
                candidateAffectedPixelCount = candidate.AffectedPixelCount,
                intersectionPixelCount = intersection,
                unionPixelCount = union,
                intersectionOverUnion = union > 0 ? (float)intersection / union : 1f,
                referenceCentroid = reference.Centroid,
                candidateCentroid = candidate.Centroid,
                centroidDistancePixels = Vector2.Distance(
                    reference.Centroid,
                    candidate.Centroid),
                referenceBounds = reference.Bounds,
                candidateBounds = candidate.Bounds
            };
            metrics.Evaluate(
                minimumIntersectionOverUnion,
                maximumCentroidDistancePixels);
            return metrics;
        }

        public static void WriteShadowParityMetrics(
            LightingVerificationShadowParityMetrics metrics,
            string outputDirectory,
            string stem)
        {
            File.WriteAllText(
                Path.Combine(outputDirectory, stem + "-shadow-parity.json"),
                JsonUtility.ToJson(metrics, true));
        }

        /// <summary>
        /// Fixtures/RenderingCoverage/DecalとTerminal診断で、本描画時のpacketを独立Passへ供給します。
        /// Renderer MPBとBRG所有権を変更せず、SRP globalは同じcommand内で復元します。
        /// </summary>
        internal sealed class CapturedSurfaceDrawScope : IDisposable
        {
            private static readonly string[] MatrixNames =
            {
                "unity_MatrixV", "glstate_matrix_projection", "unity_MatrixVP",
                "unity_MatrixInvV", "unity_MatrixInvP", "unity_MatrixInvVP"
            };
            private readonly CommandBuffer command;
            private readonly Camera camera;
            private readonly Capture capture;
            private readonly Matrix4x4[] previousMatrices;
            private readonly Vector4 previousSelection;
            private readonly Vector4 previousCameraPosition;
            private readonly Vector4 previousOrtho;
            private bool disposed;

            internal CapturedSurfaceDrawScope(CommandBuffer command, Camera camera, Capture capture)
            {
                this.command = command ?? throw new ArgumentNullException(nameof(command));
                this.camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
                this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
                if (capture.RadialActive && (!capture.HasRadialSnapshot ||
                    capture.RadialSnapshot.CameraInstanceId != camera.GetEntityId() ||
                    !capture.RadialGpuFrame.IsUsable))
                    throw new InvalidOperationException("Captured Radial camera packet is unavailable or mismatched.");
                if (capture.GpuProjectionMatrix == Matrix4x4.zero ||
                    !IsFinite(capture.GpuProjectionMatrix) || !IsFinite(capture.ViewMatrix))
                    throw new InvalidOperationException("Captured GPU projection is unavailable.");
                previousMatrices = new Matrix4x4[MatrixNames.Length];
                for (int index = 0; index < MatrixNames.Length; index++)
                    previousMatrices[index] = Shader.GetGlobalMatrix(MatrixNames[index]);
                previousSelection = Shader.GetGlobalVector("_SelectionID");
                previousCameraPosition = Shader.GetGlobalVector("_WorldSpaceCameraPos");
                previousOrtho = Shader.GetGlobalVector("unity_OrthoParams");
                // SetViewProjectionMatricesだけではURPのUNITY_MATRIX_Pが更新されません。
                RenderingUtils.SetViewAndProjectionMatrices(command, capture.ViewMatrix,
                    capture.GpuProjectionMatrix, true);
                command.SetGlobalVector("_WorldSpaceCameraPos", capture.CameraPosition);
                Vector4 ortho = previousOrtho;
                ortho.w = Mathf.Abs(capture.ProjectionMatrix.m33) > .5f ? 1f : 0f;
                command.SetGlobalVector("unity_OrthoParams", ortho);
            }

            /// <summary>生成済みshaderの指定passへ、元Rendererとは独立したcapture MPBを渡します。</summary>
            internal void Draw(Renderer renderer, Material material, int subMesh, int pass,
                Vector4? selection = null)
            {
                if (disposed) throw new ObjectDisposedException(nameof(CapturedSurfaceDrawScope));
                if (renderer == null || material == null || pass < 0 ||
                    !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                    throw new InvalidOperationException("Captured surface draw requires a MeshRenderer and a valid material pass.");
                var block = new MaterialPropertyBlock();
                int materialCount = renderer.sharedMaterials.Length;
                if (materialCount > 0) renderer.GetPropertyBlock(block, Math.Min(subMesh, materialCount - 1));
                if (block.isEmpty) renderer.GetPropertyBlock(block);
                Matrix4x4 objectMatrix = renderer.localToWorldMatrix;
                if (capture.RadialActive)
                {
                    if (!Omni.RadialGlobalRenderSystem.TryResolveRenderPose(renderer, camera, default, out var pose) ||
                        !Omni.Rendering.Radial.DrawTransform.TryCreate(capture.RadialSnapshot.WarpCenter,
                            in pose, out var transform))
                        throw new InvalidOperationException("Captured surface Logical pose cannot be encoded: " + renderer.name);
                    Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(block, in capture.RadialGpuFrame);
                    Omni.RadialGlobalRenderSystem.WriteRadialTransformParametersForPicking(block, in transform,
                        Omni.RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
                    // PickingはLogical packetだけで位置を決めるため、巨大座標のfloat展開を要求しない。
                    if (selection.HasValue) objectMatrix = Matrix4x4.identity;
                    // DepthOnly等のparallaxは有限な物理object matrixを必要とする。
                    else if (!TryBuildCapturedPhysicalMatrix(in pose, capture, out objectMatrix))
                        throw new InvalidOperationException("Captured surface physical matrix is not finite: " + renderer.name);
                }
                else
                {
                    Omni.RadialGlobalRenderSystem.ClearRadialTransformParameters(block);
                }
                if (selection.HasValue)
                {
                    block.SetVector("_SelectionID", selection.Value);
                    command.SetGlobalVector("_SelectionID", selection.Value);
                }
                command.DrawMesh(filter.sharedMesh, objectMatrix, material, subMesh, pass, block);
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                for (int index = 0; index < MatrixNames.Length; index++)
                    command.SetGlobalMatrix(MatrixNames[index], previousMatrices[index]);
                command.SetGlobalVector("_SelectionID", previousSelection);
                command.SetGlobalVector("_WorldSpaceCameraPos", previousCameraPosition);
                command.SetGlobalVector("unity_OrthoParams", previousOrtho);
            }

            private static bool TryBuildCapturedPhysicalMatrix(in Omni.Logical.RenderPose pose,
                Capture capture, out Matrix4x4 matrix)
            {
                matrix = Matrix4x4.identity;
                if (!Omni.Rendering.Radial.DrawTransform.TryCreate(capture.RadialSnapshot.Eye,
                        in pose, out var relative) ||
                    !TryComposeFiniteRelative(relative, float3.zero, out float3 origin)) return false;
                // 大きい相対位置との加算・減算で小さい基底を消さない。
                float basisScale = math.exp2(relative.BasisExponent);
                Vector4 r0 = relative.BasisRow0 * basisScale;
                Vector4 r1 = relative.BasisRow1 * basisScale;
                Vector4 r2 = relative.BasisRow2 * basisScale;
                var bx = new float3(r0.x, r1.x, r2.x);
                var by = new float3(r0.y, r1.y, r2.y);
                var bz = new float3(r0.z, r1.z, r2.z);
                Vector3 world = capture.CameraPosition + (Vector3)origin;
                matrix = new Matrix4x4(new Vector4(bx.x, bx.y, bx.z, 0f),
                    new Vector4(by.x, by.y, by.z, 0f), new Vector4(bz.x, bz.y, bz.z, 0f),
                    new Vector4(world.x, world.y, world.z, 1f));
                for (int index = 0; index < 16; index++)
                    if (!float.IsFinite(matrix[index])) return false;
                return true;
            }
        }

        /// <summary>
        /// CaptureHdrと同じCamera投影で指定Renderer群を専用GPU targetへ描く。
        /// Cameraの再RenderやTAA履歴の更新は行わない。
        /// </summary>
        public static bool[] CaptureRendererGpuMask(
            Camera camera,
            IReadOnlyList<Renderer> targets,
            string outputDirectory,
            string stem,
            int width,
            int height,
            Capture capture = null)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (targets == null) throw new ArgumentNullException(nameof(targets));
            if (targets.Count == 0)
                throw new InvalidOperationException(
                    "GPU ID mask requires at least one Renderer.");
            if (string.IsNullOrWhiteSpace(outputDirectory))
                throw new ArgumentException("Output directory is required.",
                    nameof(outputDirectory));
            if (string.IsNullOrWhiteSpace(stem))
                throw new ArgumentException("Output stem is required.", nameof(stem));
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            bool[] mask = CreateRendererGpuMask(camera, targets, width, height, capture);
            Directory.CreateDirectory(outputDirectory);
            WriteMaskPng(mask, width, height,
                Path.Combine(outputDirectory, stem + "-id.png"));
            return mask;
        }

        // ScenePickingPassを持たない既知のfixtureについて、同じRadial描画契約の
        // 検証用Materialで対象MeshのIDだけを描く。製品MaterialやSceneは変更しない。
        internal static bool[] CaptureRendererGpuMaskWithMaterialForTests(
            Camera camera,
            Renderer target,
            Material idMaterial,
            Capture capture,
            string outputDirectory,
            string stem)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (idMaterial == null || idMaterial.FindPass("ScenePickingPass") < 0)
                throw new InvalidOperationException("The verification ID material requires ScenePickingPass.");
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                throw new ArgumentException("Output directory is required.", nameof(outputDirectory));
            if (string.IsNullOrWhiteSpace(stem))
                throw new ArgumentException("Output stem is required.", nameof(stem));
            bool[] mask = CreateRendererGpuMask(camera, new[] { target }, capture.Width, capture.Height,
                capture, idMaterial);
            Directory.CreateDirectory(outputDirectory);
            WriteMaskPng(mask, capture.Width, capture.Height, Path.Combine(outputDirectory, stem + "-id.png"));
            return mask;
        }

        /// <summary>
        /// ID drawだけでは遮蔽物を考慮できないため、本描画の同じ画素の
        /// raw depthが対象meshの物理交点と一致した場合だけ描画証拠にする。
        /// </summary>
        public static bool MatchesRendererGpuMaskAndDepth(
            bool[] mask,
            Color[] mainDepth,
            int width,
            int height,
            int x,
            int y,
            float expectedRawDepth,
            float tolerance = RawDepthMatchTolerance)
        {
            long pixelCount = (long)width * height;
            if (width <= 0 || height <= 0 || pixelCount > int.MaxValue ||
                mask == null || mainDepth == null ||
                mask.Length != pixelCount || mainDepth.Length != pixelCount ||
                x < 0 || x >= width || y < 0 || y >= height ||
                !float.IsFinite(expectedRawDepth) ||
                !float.IsFinite(tolerance) || tolerance < 0f)
            {
                return false;
            }

            int index = y * width + x;
            float actual = mainDepth[index].g;
            return mask[index] && float.IsFinite(actual) &&
                Mathf.Abs(actual - expectedRawDepth) <= tolerance;
        }

        /// <summary>
        /// Bounds投影ではなく対象Renderer自身のPicking passを専用RTへ描き、
        /// Radial/Standardそれぞれの実ジオメトリIDマスクを取得します。
        /// </summary>
        private static bool[] CreateRendererGpuMask(
            Camera camera,
            Renderer target,
            int width,
            int height) =>
            CreateRendererGpuMask(camera, new[] { target }, width, height);

        private static bool[] CreateRendererGpuMask(
            Camera camera,
            IReadOnlyList<Renderer> targets,
            int width,
            int height,
            Capture capture = null,
            Material idMaterialOverride = null)
        {
            if (capture == null)
            {
                // 単独ID APIは直前のCamera packetを使用します。ApplyForCameraで共有状態を書き換えません。
                bool hasSnapshot = Omni.RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out var snapshot);
                bool active = hasSnapshot && snapshot.IsRadialActive;
                if (camera.TryGetComponent(out Omni.RadialCamera requested) && requested.isActiveAndEnabled &&
                    Omni.RadialGlobalRenderSystem.WarpEnabled && !hasSnapshot)
                    throw new InvalidOperationException("Standalone ID capture could not acquire the requested Radial packet.");
                Matrix4x4 projection = camera.projectionMatrix;
                capture = new Capture(Array.Empty<Color>(), Array.Empty<Color>(), Array.Empty<Color>(),
                    Array.Empty<bool>(), width, height, projection, camera.worldToCameraMatrix,
                    camera.transform.position, camera.nearClipPlane, camera.farClipPlane,
                    hasSnapshot, active, hasSnapshot && snapshot.IsEyeAtWarpCenter,
                    snapshot.Settings, snapshot.GpuFrame, snapshot, GL.GetGPUProjectionMatrix(projection, true));
            }
            var maskTarget = new RenderTexture(
                width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear)
            {
                name = "Lighting Verification GPU ID"
            };
            var texture = new Texture2D(
                width, height, TextureFormat.RGBA32, false, true);
            RenderTexture previousActive = RenderTexture.active;
            var command = new CommandBuffer
            {
                name = "Lighting Verification Target GPU ID"
            };
            Material standardIdMaterial = null;
            try
            {
                command.SetRenderTarget(maskTarget);
                command.ClearRenderTarget(true, true, Color.clear);
                using (var surfaceDraw = new CapturedSurfaceDrawScope(command, camera, capture))
                {
                foreach (Renderer target in targets)
                {
                    if (target == null || !target.enabled ||
                        !target.gameObject.activeInHierarchy)
                        throw new InvalidOperationException(
                            "GPU ID target Renderer is missing or disabled.");
                    Material[] materials = target.sharedMaterials;
                    int subMeshCount = 1;
                    if (target.TryGetComponent(out MeshFilter filter) &&
                        filter.sharedMesh != null)
                    {
                        subMeshCount = filter.sharedMesh.subMeshCount;
                    }
                    for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                    {
                        Material material = idMaterialOverride != null ? idMaterialOverride :
                            materials.Length > 0 ? materials[Math.Min(subMesh, materials.Length - 1)] : null;
                        int pass = material != null
                            ? material.FindPass("ScenePickingPass")
                            : -1;
                        if (pass < 0 && material != null &&
                            material.shader != null &&
                            material.shader.name == "Universal Render Pipeline/Lit" &&
                            material.HasProperty("_Surface") &&
                            Mathf.Approximately(material.GetFloat("_Surface"), 0f) &&
                            material.HasProperty("_AlphaClip") &&
                            Mathf.Approximately(material.GetFloat("_AlphaClip"), 0f) &&
                            !(camera.TryGetComponent(out Omni.RadialCamera radial) &&
                              radial.isActiveAndEnabled))
                        {
                            // Standard URP LitにはScenePickingPassがない。Standard Camera
                            // の不透明メッシュだけ、同じGPU DrawMeshで白いIDを描く。
                            if (standardIdMaterial == null)
                            {
                                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
                                if (unlit == null)
                                    throw new InvalidOperationException(
                                        "URP Unlit ID fallback shader was not found.");
                                standardIdMaterial = new Material(unlit)
                                {
                                    hideFlags = HideFlags.HideAndDontSave
                                };
                            }
                            standardIdMaterial.SetColor("_BaseColor", Color.white);
                            standardIdMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
                            standardIdMaterial.SetFloat("_Surface", 0f);
                            standardIdMaterial.SetFloat("_ZWrite", 1f);
                            if (material.HasProperty("_Cull"))
                                standardIdMaterial.SetFloat("_Cull",
                                    material.GetFloat("_Cull"));
                            material = standardIdMaterial;
                            pass = material.FindPass("Unlit");
                        }
                        if (pass < 0)
                            throw new InvalidOperationException(
                                $"Renderer material has no Radial-compatible " +
                                $"ScenePickingPass: {target.name}, subMesh={subMesh}.");
                        surfaceDraw.Draw(target, material, subMesh, pass, Vector4.one);
                    }
                }
                }
                Graphics.ExecuteCommandBuffer(command);

                RenderTexture.active = maskTarget;
                texture.ReadPixels(
                    new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                Color32[] pixels = texture.GetPixels32();
                var mask = new bool[pixels.Length];
                int drawnPixelCount = 0;
                // GetPixels32とCaptureの配列はいずれもbottom-left原点です。
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color32 pixel = pixels[index];
                    mask[index] = pixel.r > 127 || pixel.g > 127 ||
                        pixel.b > 127 || pixel.a > 127;
                    if (mask[index]) drawnPixelCount++;
                }
                if (drawnPixelCount <= 0)
                    throw new InvalidOperationException(
                        "Renderer GPU ID mask was empty: " +
                        string.Join(", ", System.Linq.Enumerable.Select(
                            targets, target => target.name)));
                return mask;
            }
            finally
            {
                RenderTexture.active = previousActive;
                command.Release();
                if (standardIdMaterial != null)
                    UnityEngine.Object.DestroyImmediate(standardIdMaterial);
                UnityEngine.Object.DestroyImmediate(texture);
                maskTarget.Release();
                UnityEngine.Object.DestroyImmediate(maskTarget);
            }
        }

        private static bool[] CreateProjectedSphereMask(
            Camera camera,
            Bounds bounds,
            int width,
            int height)
        {
            if (!TryProjectPhysicalPoint(camera, bounds.center, out Vector3 center) ||
                !TryProjectPhysicalPoint(
                    camera,
                    bounds.center + camera.transform.right * bounds.extents.magnitude,
                    out Vector3 edgeX) ||
                !TryProjectPhysicalPoint(
                    camera,
                    bounds.center + camera.transform.up * bounds.extents.magnitude,
                    out Vector3 edgeY))
            {
                return new bool[width * height];
            }
            float radius = Mathf.Max(
                Vector2.Distance(new Vector2(center.x, center.y), new Vector2(edgeX.x, edgeX.y)) * width,
                Vector2.Distance(new Vector2(center.x, center.y), new Vector2(edgeY.x, edgeY.y)) * height);
            radius = Mathf.Max(0f, radius - 2f);
            float centerX = center.x * width;
            float centerY = center.y * height;
            float radiusSquared = radius * radius;
            var mask = new bool[width * height];
            if (center.z <= 0f || radius <= 1f) return mask;

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = x + 0.5f - centerX;
                float dy = y + 0.5f - centerY;
                mask[y * width + x] = dx * dx + dy * dy <= radiusSquared;
            }
            return mask;
        }

        internal static bool TryProjectPhysicalPoint(
            Camera camera, Vector3 physicalWorldPoint, out Vector3 viewportPoint)
        {
            viewportPoint = default;
            if (camera == null ||
                !TryMapRenderWorldPoint(camera, physicalWorldPoint,
                    out Vector3 renderWorldPoint))
                return false;

            viewportPoint = camera.WorldToViewportPoint(renderWorldPoint);
            return viewportPoint.z > 0f &&
                float.IsFinite(viewportPoint.x) &&
                float.IsFinite(viewportPoint.y) &&
                float.IsFinite(viewportPoint.z);
        }

        /// <summary>
        /// 撮影時に記録したView/Projection行列で、物理点のラスタ位置を求めます。
        /// 撮影後のCameraは描画先を元へ戻しているため、Camera.WorldToViewportPointは
        /// 撮影したRenderTextureではなくGame Viewのaspectで投影します
        /// (APVの動くWitnessを画面中央から外すと、横方向が約2倍ずれて標本が0件になった)。
        /// </summary>
        private static bool TryProjectPhysicalPoint(
            Capture capture, Camera camera, Vector3 physicalWorldPoint,
            out Vector3 viewportPoint)
        {
            viewportPoint = default;
            if (capture == null || camera == null ||
                !TryMapRenderWorldPoint(camera, physicalWorldPoint,
                    out Vector3 renderWorldPoint))
                return false;

            viewportPoint = WorldToCaptureViewport(capture, renderWorldPoint);
            return viewportPoint.z > 0f &&
                float.IsFinite(viewportPoint.x) &&
                float.IsFinite(viewportPoint.y) &&
                float.IsFinite(viewportPoint.z);
        }

        /// <summary>Radial Cameraでは物理点を描画空間へ写像します。それ以外はそのままです。</summary>
        private static bool TryMapRenderWorldPoint(
            Camera camera, Vector3 physicalWorldPoint, out Vector3 renderWorldPoint)
        {
            renderWorldPoint = physicalWorldPoint;
            if (!camera.TryGetComponent(out Omni.RadialCamera radial))
                return true;

            Vector3 relative = physicalWorldPoint - camera.transform.position;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(relative.x, relative.y, relative.z),
                    out Omni.Logical.Vector3 logicalRelative) ||
                !Omni.RadialSettings.FromDriver(radial).TryMap(
                    logicalRelative, out float3 mapped))
            {
                return false;
            }

            renderWorldPoint = camera.transform.position +
                new Vector3(mapped.x, mapped.y, mapped.z);
            return true;
        }

        /// <summary>
        /// Camera.WorldToViewportPointと同じ規約(xyは0〜1、zはCamera前方の距離)で、
        /// 撮影時のView/Projection行列を使って投影します。
        /// </summary>
        private static Vector3 WorldToCaptureViewport(Capture capture, Vector3 world)
        {
            Vector3 viewPoint = capture.ViewMatrix.MultiplyPoint3x4(world);
            Vector4 clip = capture.ProjectionMatrix *
                new Vector4(viewPoint.x, viewPoint.y, viewPoint.z, 1f);
            if (!(Mathf.Abs(clip.w) > 1.0e-12f) || !float.IsFinite(clip.w))
                return new Vector3(float.NaN, float.NaN, float.NaN);

            return new Vector3(
                clip.x / clip.w * 0.5f + 0.5f,
                clip.y / clip.w * 0.5f + 0.5f,
                -viewPoint.z);
        }

        /// <summary>
        /// Radial Litが同次object varyingから復元する、元Mesh上のbarycentric点の
        /// ラスタ位置を求めます。画面座標はwarp済み頂点、透視補間の重みは物理clip Wです。
        /// </summary>
        internal static bool TryProjectPhysicalTrianglePoint(
            Camera camera,
            Vector3 physicalWorld0,
            Vector3 physicalWorld1,
            Vector3 physicalWorld2,
            Vector3 barycentric,
            out Vector3 viewportPoint)
        {
            return TryProjectPhysicalTrianglePoint(null, camera, physicalWorld0,
                physicalWorld1, physicalWorld2, barycentric, out viewportPoint);
        }

        /// <summary>
        /// captureがあれば撮影時のView/Projection行列で、なければCameraの現在値で投影します。
        /// </summary>
        private static bool TryProjectPhysicalTrianglePoint(
            Capture capture,
            Camera camera,
            Vector3 physicalWorld0,
            Vector3 physicalWorld1,
            Vector3 physicalWorld2,
            Vector3 barycentric,
            out Vector3 viewportPoint)
        {
            viewportPoint = default;
            Vector3 projected0, projected1, projected2;
            bool projected;
            if (capture != null)
            {
                projected = TryProjectPhysicalPoint(capture, camera, physicalWorld0, out projected0) &
                    TryProjectPhysicalPoint(capture, camera, physicalWorld1, out projected1) &
                    TryProjectPhysicalPoint(capture, camera, physicalWorld2, out projected2);
            }
            else
            {
                projected = TryProjectPhysicalPoint(camera, physicalWorld0, out projected0) &
                    TryProjectPhysicalPoint(camera, physicalWorld1, out projected1) &
                    TryProjectPhysicalPoint(camera, physicalWorld2, out projected2);
            }
            if (!projected)
            {
                return false;
            }

            float weight0 = barycentric.x;
            float weight1 = barycentric.y;
            float weight2 = barycentric.z;
            float physicalDepth0 = projected0.z;
            float physicalDepth1 = projected1.z;
            float physicalDepth2 = projected2.z;
            if (!camera.orthographic)
            {
                // Radial Lit restores the original physical surface from a homogeneous
                // object-space varying. Its radial scale cancels during interpolation,
                // so the screen weights use the unwarped physical clip W, while the
                // viewport positions remain the warped vertex positions.
                physicalDepth0 = PhysicalViewDepth(capture, camera, physicalWorld0);
                physicalDepth1 = PhysicalViewDepth(capture, camera, physicalWorld1);
                physicalDepth2 = PhysicalViewDepth(capture, camera, physicalWorld2);
                if (!(physicalDepth0 > 0f) || !(physicalDepth1 > 0f) ||
                    !(physicalDepth2 > 0f) || !float.IsFinite(physicalDepth0) ||
                    !float.IsFinite(physicalDepth1) || !float.IsFinite(physicalDepth2))
                {
                    return false;
                }

                weight0 *= physicalDepth0;
                weight1 *= physicalDepth1;
                weight2 *= physicalDepth2;
            }

            float weightSum = weight0 + weight1 + weight2;
            if (!(weightSum > 1.0e-8f) || !float.IsFinite(weightSum))
            {
                return false;
            }

            float inverseWeight = 1f / weightSum;
            viewportPoint = new Vector3(
                (projected0.x * weight0 + projected1.x * weight1 +
                    projected2.x * weight2) * inverseWeight,
                (projected0.y * weight0 + projected1.y * weight1 +
                    projected2.y * weight2) * inverseWeight,
                barycentric.x * physicalDepth0 + barycentric.y * physicalDepth1 +
                    barycentric.z * physicalDepth2);
            return viewportPoint.z > 0f &&
                float.IsFinite(viewportPoint.x) &&
                float.IsFinite(viewportPoint.y) &&
                float.IsFinite(viewportPoint.z);
        }

        /// <summary>物理点のCamera前方の距離です(captureがあれば撮影時のView行列)。</summary>
        private static float PhysicalViewDepth(Capture capture, Camera camera, Vector3 physicalWorld)
        {
            if (capture != null)
                return -capture.ViewMatrix.MultiplyPoint3x4(physicalWorld).z;
            return camera.WorldToViewportPoint(physicalWorld).z;
        }

        private static bool TrySampleInterior(
            Capture capture, Vector3 viewport, out Color value)
        {
            return TrySampleInterior(
                capture.Pixels,
                capture.Mask,
                capture.Width,
                capture.Height,
                viewport,
                out value);
        }

        private static bool TrySampleInterior(
            Color[] pixels,
            bool[] mask,
            int width,
            int height,
            Vector3 viewport,
            out Color value)
        {
            value = default;
            if (pixels == null || pixels.Length != width * height) return false;

            float pixelX = viewport.x * width - 0.5f;
            float pixelY = viewport.y * height - 0.5f;
            int x0 = Mathf.FloorToInt(pixelX);
            int y0 = Mathf.FloorToInt(pixelY);
            int nearestX = Mathf.RoundToInt(pixelX);
            int nearestY = Mathf.RoundToInt(pixelY);
            if (x0 < 0 || y0 < 0 || x0 + 1 >= width || y0 + 1 >= height ||
                !IsMaskInterior(mask, width, height, nearestX, nearestY, 2))
            {
                return false;
            }

            float tx = pixelX - x0;
            float ty = pixelY - y0;
            Color bottom = Color.Lerp(
                pixels[y0 * width + x0],
                pixels[y0 * width + x0 + 1], tx);
            Color top = Color.Lerp(
                pixels[(y0 + 1) * width + x0],
                pixels[(y0 + 1) * width + x0 + 1], tx);
            value = Color.Lerp(bottom, top, ty);
            return true;
        }

        private static bool IsMaskInterior(
            bool[] mask, int width, int height, int x, int y, int margin)
        {
            if (mask == null || mask.Length != width * height ||
                x - margin < 0 || y - margin < 0 ||
                x + margin >= width || y + margin >= height)
            {
                return false;
            }

            for (int offsetY = -margin; offsetY <= margin; offsetY++)
            for (int offsetX = -margin; offsetX <= margin; offsetX++)
            {
                if (!mask[(y + offsetY) * width + x + offsetX]) return false;
            }
            return true;
        }

        private static void WritePreviewPng(
            Color[] hdrPixels, int width, int height, string path, bool displayColor = false)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            var preview = new Color[hdrPixels.Length];
            for (int i = 0; i < hdrPixels.Length; i++)
            {
                Color value = hdrPixels[i];
                // PostProcess済みCameraの比較では二重のトーンマッピングをせずPNG用にsRGB化する。
                if (displayColor)
                {
                    preview[i] = value.gamma;
                    preview[i].a = 1f;
                    continue;
                }
                preview[i] = new Color(
                    value.r / (1f + Mathf.Max(0f, value.r)),
                    value.g / (1f + Mathf.Max(0f, value.g)),
                    value.b / (1f + Mathf.Max(0f, value.b)),
                    1f);
            }
            texture.SetPixels(preview);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void WriteMaskPng(bool[] mask, int width, int height, string path)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var pixels = new Color[mask.Length];
            for (int i = 0; i < mask.Length; i++)
                pixels[i] = mask[i] ? Color.white : Color.black;
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void WriteInputTexture(
            Color[] pixels, int width, int height, string stem, bool depthPreview,
            bool writeExr)
        {
            if (pixels == null || pixels.Length != width * height) return;

            var texture = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            if (writeExr)
                File.WriteAllBytes(
                    stem + ".exr",
                    texture.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));

            var preview = new Color[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                if (depthPreview)
                {
                    float rawDepth = Mathf.Clamp01(pixels[i].g);
                    preview[i] = new Color(rawDepth, rawDepth, rawDepth, 1f);
                }
                else
                {
                    preview[i] = new Color(
                        Mathf.Clamp01(pixels[i].r),
                        Mathf.Clamp01(pixels[i].g),
                        Mathf.Clamp01(pixels[i].b),
                        1f);
                }
            }
            texture.SetPixels(preview);
            texture.Apply(false, false);
            File.WriteAllBytes(stem + ".png", texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        internal sealed class CameraInputCaptureSession : IDisposable
        {
            private readonly Camera targetCamera;
            private readonly int width;
            private readonly int height;
            private readonly Material material;
            private readonly RTHandle depthTarget;
            private readonly RTHandle normalsTarget;
            private readonly CameraInputCapturePass capturePass;

            public Color[] DepthPixels { get; private set; }
            public Color[] NormalPixels { get; private set; }
            public bool WasCaptured { get; private set; }
            internal bool WasRecorded => capturePass.Executed;
            public Matrix4x4 ProjectionMatrix => capturePass.ProjectionMatrix;
            public Matrix4x4 ViewMatrix => capturePass.ViewMatrix;
            public Vector3 CameraPosition => capturePass.CameraPosition;
            public float CameraNearClipPlane => capturePass.CameraNearClipPlane;
            public float CameraFarClipPlane => capturePass.CameraFarClipPlane;
            public bool HasRadialSnapshot => capturePass.HasRadialSnapshot;
            public bool RadialActive => capturePass.RadialActive;
            public bool RadialEyeAtWarpCenter => capturePass.RadialEyeAtWarpCenter;
            public Omni.RadialSettings RadialSettings => capturePass.RadialSettings;
            public Omni.Rendering.Radial.GpuFrame RadialGpuFrame =>
                capturePass.RadialGpuFrame;
            public Omni.Rendering.Radial.ViewSnapshot RadialSnapshot => capturePass.RadialSnapshot;
            public Matrix4x4 GpuProjectionMatrix => capturePass.GpuProjectionMatrix;

            public CameraInputCaptureSession(Camera camera, int captureWidth, int captureHeight, RenderPassEvent captureEvent = RenderPassEvent.AfterRenderingOpaques)
            {
                targetCamera = camera != null
                    ? camera
                    : throw new ArgumentNullException(nameof(camera));
                width = captureWidth;
                height = captureHeight;
                Shader shader = Shader.Find("Hidden/OmniVerification/LightingInputs");
                if (shader == null)
                    throw new InvalidOperationException(
                        "Hidden/OmniVerification/LightingInputs shader is unavailable.");

                try
                {
                    material = new Material(shader)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    int depthPass = material.FindPass("Depth");
                    int normalsPass = material.FindPass("Normals");
                    if (depthPass < 0 || normalsPass < 0)
                        throw new InvalidOperationException("Lighting input diagnostics shader is missing a required pass.");
                    depthTarget = CreateTarget("Lighting Verification Depth Input");
                    normalsTarget = CreateTarget("Lighting Verification Normals Input");
                    capturePass = new CameraInputCapturePass(material, depthPass, normalsPass, depthTarget, normalsTarget, captureEvent);
                    RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
                }
                catch
                {
                    RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                    try { depthTarget?.Release(); } catch (Exception error) { Debug.LogException(error); }
                    try { normalsTarget?.Release(); } catch (Exception error) { Debug.LogException(error); }
                    try { if (material != null) UnityEngine.Object.DestroyImmediate(material); } catch (Exception error) { Debug.LogException(error); }
                    throw;
                }
            }

            public void Dispose()
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                if (depthTarget != null)
                    depthTarget.Release();
                if (normalsTarget != null)
                    normalsTarget.Release();
                if (material != null)
                    UnityEngine.Object.DestroyImmediate(material);
            }

            public void CompleteReadback()
            {
                if (!capturePass.Executed) return;

                DepthPixels = ReadPixels(depthTarget.rt);
                NormalPixels = ReadPixels(normalsTarget.rt);
                WasCaptured = true;
            }

            private void OnBeginCameraRendering(
                ScriptableRenderContext context, Camera renderedCamera)
            {
                if (renderedCamera != targetCamera) return;

                UniversalAdditionalCameraData cameraData =
                    renderedCamera.GetUniversalAdditionalCameraData();
                cameraData.scriptableRenderer.EnqueuePass(capturePass);
            }

            private RTHandle CreateTarget(string targetName)
            {
                return RTHandles.Alloc(
                    width,
                    height,
                    GraphicsFormat.R32G32B32A32_SFloat,
                    filterMode: FilterMode.Point,
                    wrapMode: TextureWrapMode.Clamp,
                    useMipMap: false,
                    autoGenerateMips: false,
                    name: targetName);
            }

            private Color[] ReadPixels(RenderTexture target)
            {
                RenderTexture previousActive = RenderTexture.active;
                Texture2D readback = null;
                try
                {
                    RenderTexture.active = target;
                    readback = new Texture2D(
                        width, height, TextureFormat.RGBAFloat, false, true);
                    readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                    readback.Apply(false, false);
                    return readback.GetPixels();
                }
                finally
                {
                    RenderTexture.active = previousActive;
                    if (readback != null)
                        UnityEngine.Object.DestroyImmediate(readback);
                }
            }
        }

        private sealed class CameraInputCapturePass : ScriptableRenderPass
        {
            private readonly Material material;
            private readonly int depthPass;
            private readonly int normalsPass;
            private readonly RTHandle depthTarget;
            private readonly RTHandle normalsTarget;

            private static readonly int CameraDepthTextureId =
                Shader.PropertyToID("_CameraDepthTexture");
            private static readonly int CameraNormalsTextureId =
                Shader.PropertyToID("_CameraNormalsTexture");

            public bool Executed { get; private set; }
            public Matrix4x4 ProjectionMatrix { get; private set; }
            public Matrix4x4 ViewMatrix { get; private set; }
            public Vector3 CameraPosition { get; private set; }
            public float CameraNearClipPlane { get; private set; }
            public float CameraFarClipPlane { get; private set; }
            public bool HasRadialSnapshot { get; private set; }
            public bool RadialActive { get; private set; }
            public bool RadialEyeAtWarpCenter { get; private set; }
            public Omni.RadialSettings RadialSettings { get; private set; }
            public Omni.Rendering.Radial.GpuFrame RadialGpuFrame { get; private set; }
            public Omni.Rendering.Radial.ViewSnapshot RadialSnapshot { get; private set; }
            public Matrix4x4 GpuProjectionMatrix { get; private set; }

            public CameraInputCapturePass(
                Material captureMaterial,
                int captureDepthPass,
                int captureNormalsPass,
                RTHandle captureDepthTarget,
                RTHandle captureNormalsTarget, RenderPassEvent captureEvent)
            {
                material = captureMaterial;
                depthPass = captureDepthPass;
                normalsPass = captureNormalsPass;
                depthTarget = captureDepthTarget;
                normalsTarget = captureNormalsTarget;
                renderPassEvent = captureEvent;
                ConfigureInput(
                    ScriptableRenderPassInput.Depth |
                    ScriptableRenderPassInput.Normal);
            }

            public override void RecordRenderGraph(
                RenderGraph renderGraph,
                ContextContainer frameData)
            {
                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                Camera camera = cameraData.camera;
                if (camera == null)
                {
                    return;
                }

                ProjectionMatrix = cameraData.GetProjectionMatrix();
                ViewMatrix = cameraData.GetViewMatrix();
                // SingleCameraRequestは専用RTへ描画する。TAA jitterも撮影時のURP行列へ含める。
                GpuProjectionMatrix = GL.GetGPUProjectionMatrix(ProjectionMatrix, true);
                CameraPosition = camera.transform.position;
                CameraNearClipPlane = camera.nearClipPlane;
                CameraFarClipPlane = camera.farClipPlane;
                HasRadialSnapshot = Omni.RadialViewRegistry.TryGetCurrent(
                    camera.GetEntityId(),
                    out Omni.Rendering.Radial.ViewSnapshot snapshot);
                if (HasRadialSnapshot)
                {
                    RadialActive = snapshot.IsRadialActive;
                    RadialEyeAtWarpCenter = snapshot.IsEyeAtWarpCenter;
                    RadialSettings = snapshot.Settings;
                    RadialGpuFrame = snapshot.GpuFrame;
                    RadialSnapshot = snapshot;
                }

                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                TextureHandle depthSource = resources.cameraDepthTexture;
                TextureHandle normalsSource = resources.cameraNormalsTexture;
                TextureHandle depthDestination = renderGraph.ImportTexture(depthTarget);
                TextureHandle normalsDestination = renderGraph.ImportTexture(normalsTarget);
                if (!depthSource.IsValid() || !normalsSource.IsValid() ||
                    !depthDestination.IsValid() || !normalsDestination.IsValid())
                {
                    return;
                }

                var depthParameters = new RenderGraphUtils.BlitMaterialParameters(
                    depthSource, depthDestination, material, depthPass)
                {
                    sourceTexturePropertyID = CameraDepthTextureId
                };
                renderGraph.AddBlitPass(
                    depthParameters,
                    "Lighting Verification Depth Input");

                var normalsParameters = new RenderGraphUtils.BlitMaterialParameters(
                    normalsSource, normalsDestination, material, normalsPass)
                {
                    sourceTexturePropertyID = CameraNormalsTextureId
                };
                renderGraph.AddBlitPass(
                    normalsParameters,
                    "Lighting Verification Normals Input");
                Executed = true;
            }
        }

        private static float Luminance(Color value) =>
            0.2126f * value.r + 0.7152f * value.g + 0.0722f * value.b;

        private static bool TryDecodeNormal(Color value, out Vector3 normal)
        {
            normal = new Vector3(value.r, value.g, value.b) * 2f - Vector3.one;
            if (!float.IsFinite(normal.x) || !float.IsFinite(normal.y) ||
                !float.IsFinite(normal.z) || normal.sqrMagnitude < 0.25f)
            {
                normal = default;
                return false;
            }
            normal.Normalize();
            return true;
        }

        private static float Mean(List<float> values)
        {
            if (values == null || values.Count == 0) return float.PositiveInfinity;
            double sum = 0d;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            return (float)(sum / values.Count);
        }

        private static float Percentile95(List<float> values)
        {
            if (values == null || values.Count == 0) return float.PositiveInfinity;
            values.Sort();
            return values[Mathf.Clamp(
                Mathf.CeilToInt(values.Count * 0.95f) - 1,
                0,
                values.Count - 1)];
        }

        private static bool IsFinite(Color value) =>
            float.IsFinite(value.r) && float.IsFinite(value.g) &&
            float.IsFinite(value.b) && float.IsFinite(value.a);
    }
}
