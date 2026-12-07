using System;
using System.IO;
using Omni.Verification;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Editor
{
    /// <summary>指定Cameraの単回描画から色と深度入力を同時に保存するEditor受入補助。</summary>
    public static class CameraDepthAcceptance
    {
        [Serializable]
        public sealed class Receipt
        {
            public string generation, status, failure, cameraEntity, graphicsDevice, depthRawFormat, depthRawPath;
            public long depthRawByteCount;
            public int requestedFrame, beginFrame = -1, endFrame = -1, beginCount, endCount;
            public int width, height, depthLength, depthFinite, depthNonBackground;
            public bool renderGraphRecorded, depthReadbackCompleted, colorReadbackCompleted;
            public bool reversedZ, targetRestored, activeRestored, sceneDirtyBefore, sceneDirtyAfter;
            public bool hasRadialSnapshot, radialActive;
            public Matrix4x4 projection, view, gpuProjection;
        }

        private static bool active;

        private static void WriteNew(string path, byte[] bytes)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>出力先が存在しないことを確認してから同一Cameraの単回描画を採取する。</summary>
        public static Receipt Start(Camera camera, string output, int width = 1920, int height = 1080)
        {
            if (active) throw new InvalidOperationException("A capture is already active.");
            if (camera == null || string.IsNullOrWhiteSpace(output) || !Path.IsPathRooted(output) || width <= 0 || height <= 0)
                throw new ArgumentException("Camera, absolute output directory and dimensions are required.");
            if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Output already exists.");
            var result = new Receipt { generation = Guid.NewGuid().ToString("N"), status = "Unavailable", width = width, height = height,
                cameraEntity = camera.GetEntityId().ToString(), graphicsDevice = SystemInfo.graphicsDeviceType.ToString(),
                requestedFrame = Time.frameCount, reversedZ = SystemInfo.usesReversedZBuffer, sceneDirtyBefore = camera.gameObject.scene.isDirty };
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var additional = camera.GetComponent<UniversalAdditionalCameraData>();
            var volume = VolumeManager.instance;
            if (volume.isInitialized && volume.stack == null) volume.ResetMainStack();
            var originalVolume = volume.stack;
            var originalCameraVolume = additional != null ? additional.volumeStack : null;
            VolumeStack ownedVolume = null;
            RenderTexture color = null;
            Texture2D colorCpu = null, depthCpu = null;
            LightingVerificationCaptureService.CameraInputCaptureSession session = null;
            void Begin(ScriptableRenderContext context, Camera current) { if (current == camera) { result.beginCount++; result.beginFrame = Time.frameCount; } }
            void End(ScriptableRenderContext context, Camera current) { if (current == camera) { result.endCount++; result.endFrame = Time.frameCount; } }
            active = true;
            try
            {
                Directory.CreateDirectory(output);
                color = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "CameraDepthAcceptanceColor", hideFlags = HideFlags.HideAndDontSave };
                if (!color.Create()) throw new InvalidOperationException("Color render texture creation failed.");
                session = new LightingVerificationCaptureService.CameraInputCaptureSession(camera, width, height, RenderPassEvent.AfterRenderingTransparents);
                if (additional != null)
                {
                    ownedVolume = volume.CreateStack();
                    volume.Update(ownedVolume, additional.volumeTrigger != null ? additional.volumeTrigger : camera.transform, additional.volumeLayerMask);
                    additional.volumeStack = ownedVolume; volume.stack = ownedVolume;
                }
                camera.targetTexture = color;
                RenderPipelineManager.beginCameraRendering += Begin;
                RenderPipelineManager.endCameraRendering += End;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = color };
                if (!RenderPipeline.SupportsRenderRequest(camera, request)) throw new InvalidOperationException("SingleCameraRequest unavailable.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                result.renderGraphRecorded = session.WasRecorded;
                if (result.beginCount != 1 || result.endCount != 1 || result.beginFrame != result.requestedFrame || result.endFrame != result.requestedFrame)
                    throw new InvalidOperationException("Camera/frame receipt is incomplete or ambiguous.");
                session.CompleteReadback();
                result.depthReadbackCompleted = session.WasCaptured;
                if (!result.depthReadbackCompleted || session.DepthPixels == null) throw new InvalidOperationException("Depth readback unavailable.");
                var pixels = session.DepthPixels;
                result.depthLength = pixels.Length;
                if (pixels.Length != checked(width * height)) throw new InvalidOperationException("Depth dimensions mismatch.");
                float background = result.reversedZ ? 0f : 1f;
                foreach (Color p in pixels)
                {
                    if (float.IsFinite(p.g) && float.IsFinite(p.r) && p.g >= 0f && p.g <= 1f)
                    {
                        result.depthFinite++;
                        if (Mathf.Abs(p.g - background) > 1e-7f) result.depthNonBackground++;
                    }
                }

                result.projection = session.ProjectionMatrix; result.view = session.ViewMatrix; result.gpuProjection = session.GpuProjectionMatrix;
                result.hasRadialSnapshot = session.HasRadialSnapshot; result.radialActive = session.RadialActive;
                RenderTexture.active = color;
                colorCpu = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true);
                colorCpu.ReadPixels(new Rect(0, 0, width, height), 0, 0, false); colorCpu.Apply(false, false);
                result.colorReadbackCompleted = true;
                depthCpu = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
                depthCpu.SetPixels(pixels); depthCpu.Apply(false, false);
                WriteNew(Path.Combine(output, "color.exr"), colorCpu.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                WriteNew(Path.Combine(output, "depth.exr"), depthCpu.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                // ReadPixels由来の左下原点・行優先。float32 little-endianのR,Gを画素ごとに保存する。
                result.depthRawPath = "depth-rg.f32";
                result.depthRawFormat = "float32-le interleaved RG, bottom-left origin, row-major; R=shader LinearEyeDepth, G=raw device depth";
                using (var stream = new FileStream(Path.Combine(output, result.depthRawPath), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var binary = new BinaryWriter(stream))
                {
                    foreach (Color pixel in pixels) { binary.Write(pixel.r); binary.Write(pixel.g); }
                    result.depthRawByteCount = stream.Position;
                }
                if (result.depthRawByteCount != checked((long)width * height * 8)) throw new IOException("Depth raw byte count mismatch.");
                if (result.depthFinite != pixels.Length) throw new InvalidOperationException("Depth has nonfinite or out-of-range values; raw values were retained.");
                result.status = "Captured"; // 描画対象の同定・地形の深度一致は別判定。
            }
            catch (Exception error) { result.failure = error.ToString(); }
            finally
            {
                var cleanup = new System.Collections.Generic.List<string>();
                void Restore(Action action) { try { action(); } catch (Exception e) { cleanup.Add(e.ToString()); } }
                Restore(() => RenderPipelineManager.beginCameraRendering -= Begin);
                Restore(() => RenderPipelineManager.endCameraRendering -= End);
                Restore(() => camera.targetTexture = originalTarget);
                Restore(() => { if (additional != null) additional.volumeStack = originalCameraVolume; });
                Restore(() => { if (originalVolume != null) volume.stack = originalVolume; else if (volume.isInitialized) volume.ResetMainStack(); });
                Restore(() => { if (ownedVolume != null) volume.DestroyStack(ownedVolume); });
                Restore(() => RenderTexture.active = originalActive);
                Restore(() => session?.Dispose());
                Restore(() => { if (colorCpu != null) UnityEngine.Object.DestroyImmediate(colorCpu); });
                Restore(() => { if (depthCpu != null) UnityEngine.Object.DestroyImmediate(depthCpu); });
                Restore(() => { if (color != null) { color.Release(); UnityEngine.Object.DestroyImmediate(color); } });
                Restore(() => { result.targetRestored = camera.targetTexture == originalTarget; result.sceneDirtyAfter = camera.gameObject.scene.isDirty; });
                Restore(() => result.activeRestored = RenderTexture.active == originalActive);
                if (cleanup.Count != 0 || !result.targetRestored || !result.activeRestored || result.sceneDirtyAfter != result.sceneDirtyBefore)
                {
                    result.status = "Unavailable";
                    result.failure += " Restoration failed or scene dirty state changed: " + string.Join(" | ", cleanup);
                }
                active = false;
            }
            WriteNew(Path.Combine(output, "receipt.json"), System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(result, true)));
            return result;
        }
    }
}
