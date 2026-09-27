using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Functions/Decalの同期request一回だけを観測します。不透明直後のコピーはGPU側、読み戻しは既存capture終了後です。
    /// コピーによるresource依存/寿命/native pass構成への影響があるため、観測なし対照を置換しません。
    /// </summary>
    internal sealed class OpaqueColorCaptureObserver : IDisposable
    {
        [Serializable]
        private sealed class TextureRecord
        {
            public bool valid;
            public int graphHandleHash, width, height, slices, samples;
            public string name, format, dimension, sizeMode;
            public bool bindMS, dynamicScale;
        }

        [Serializable]
        private sealed class Observation
        {
            public string scope = "Opaque color observer only; one imported color copy changes RenderGraph dependencies/pass merging. No depth input requirement, warmup, retry, shader compilation, renderer asset or product change. Compare observer-off control separately.";
            public string handleIdentity = "TextureHandle.GetHashCode is frame-local diagnostic identity, not a native resource ID or cross-request stable identity.";
            public string cameraEntityId, configuredPriming, effectivePriming = "Unavailable", gpuOcclusionCulling = "Unavailable", status = "pending", error;
            public bool backBuffer, copyScheduled, cameraEnded, readbackCompleted, activeDepthEqualsCameraDepth;
            public int beginCount, recordCount, endCount, pixelCount, invalidPixels, finalInvalidPixels, finalDifferenceAbove002;
            public float finalMaximumRgbDifference;
            public string comparison = "Same readback pixel coordinates, no orientation correction; differences are observations, not acceptance.";
            public TextureRecord activeColor, activeDepth, cameraDepth, destination;
        }

        private static readonly HashSet<Camera> Owners = new();
        private readonly Camera camera;
        private int width, height;
        private readonly string outputDirectory, stem;
        private readonly Observation observation = new();
        private readonly CopyPass pass;
        private RTHandle destination;
        private bool disposed;

        /// <summary>既存同期captureの直前に作成し、このscope内ではEditor更新や別描画を挟みません。</summary>
        internal OpaqueColorCaptureObserver(Camera target, string directory, string outputStem)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("保存先がありません。", nameof(directory));
            if (string.IsNullOrEmpty(outputStem) || Path.GetFileName(outputStem) != outputStem || outputStem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("stemにはファイル名だけを指定してください。", nameof(outputStem));
            camera = target;
            outputDirectory = directory;
            stem = outputStem;
            observation.cameraEntityId = camera.GetEntityId().ToString();
            pass = new CopyPass(this);
            if (!Owners.Add(target)) throw new InvalidOperationException("同じCameraの観測scopeが既にあります。");
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera renderedCamera)
        {
            if (renderedCamera != camera) return;
            if (++observation.beginCount != 1) throw Failure("観測scopeは同期request一回専用です。");
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.scriptableRenderer is not UniversalRenderer)
                throw Failure("対応するUniversalRendererがありません。");
            data.scriptableRenderer.EnqueuePass(pass);
        }

        private void EndCamera(ScriptableRenderContext context, Camera renderedCamera)
        {
            if (renderedCamera != camera) return;
            observation.endCount++;
            observation.cameraEnded = true;
        }

        /// <summary>既存CaptureHdrが戻った後だけ呼びます。失敗/未描画を空配列や成功に置換しません。</summary>
        internal Color[] CompleteAndSave(LightingVerificationCaptureService.Capture capture)
        {
            if (disposed) throw new ObjectDisposedException(nameof(OpaqueColorCaptureObserver));
            if (observation.readbackCompleted) throw Failure("同じ結果を二重に読み戻しません。");
            if (observation.error != null || observation.beginCount != 1 || observation.recordCount != 1 ||
                observation.endCount != 1 || !observation.copyScheduled || destination?.rt == null)
                throw Failure("不透明コピーの一回描画とCamera終了を確認できません。");
            if (capture == null || capture.Width != width || capture.Height != height || capture.Pixels.Length != width * height)
                throw Failure("既存captureと不透明copyのサイズが一致しません。");
            Texture2D readback = null;
            RenderTexture active = RenderTexture.active;
            try
            {
                readback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
                RenderTexture.active = destination.rt;
                readback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                readback.Apply(false, false);
                Color[] pixels = readback.GetPixels();
                observation.pixelCount = pixels.Length;
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color value = pixels[index], final = capture.Pixels[index];
                    bool finite = Finite(value), finalFinite = Finite(final);
                    if (!finite) observation.invalidPixels++;
                    if (!finalFinite) observation.finalInvalidPixels++;
                    if (!finite || !finalFinite) continue;
                    float difference = Mathf.Max(Mathf.Abs(value.r - final.r), Mathf.Abs(value.g - final.g), Mathf.Abs(value.b - final.b));
                    observation.finalMaximumRgbDifference = Mathf.Max(observation.finalMaximumRgbDifference, difference);
                    if (difference > .002f) observation.finalDifferenceAbove002++;
                }
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllBytes(Path.Combine(outputDirectory, stem + "-opaque.exr"), readback.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                observation.readbackCompleted = true;
                if (pixels.Length != width * height) throw Failure("不透明色の読み戻し画素数が一致しません。");
                observation.status = "captured; diagnostic only, not draw acceptance";
                WriteReport();
                return pixels;
            }
            catch (Exception exception)
            {
                observation.error = exception.ToString();
                observation.status = "failed";
                throw;
            }
            finally
            {
                RenderTexture.active = active;
                if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Owners.Remove(camera);
            try { destination?.Release(); }
            finally
            {
                destination = null;
                if (!observation.readbackCompleted && observation.error == null)
                {
                    observation.status = "incomplete";
                    observation.error = "既存captureが戻った後のCompleteAndSaveが完了していません。";
                }
                WriteReport();
            }
        }

        private InvalidOperationException Failure(string message)
        {
            observation.error = message;
            observation.status = "failed";
            return new InvalidOperationException(message);
        }

        private static bool Finite(Color value) => float.IsFinite(value.r) && float.IsFinite(value.g) && float.IsFinite(value.b) && float.IsFinite(value.a);

        private static string ReadOptionalBool(object instance, string name)
        {
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object value = instance.GetType().GetProperty(name, flags)?.GetValue(instance) ?? instance.GetType().GetField(name, flags)?.GetValue(instance);
                return value is bool boolean ? boolean.ToString() : "Unavailable";
            }
            catch (Exception exception) { return "Unavailable: " + exception.GetType().Name; }
        }

        private void WriteReport()
        {
            Directory.CreateDirectory(outputDirectory);
            File.WriteAllText(Path.Combine(outputDirectory, stem + "-opaque.json"), JsonUtility.ToJson(observation, true));
        }

        private static TextureRecord Describe(RenderGraph graph, TextureHandle texture)
        {
            var record = new TextureRecord { valid = texture.IsValid() };
            if (!record.valid) return record;
            TextureDesc desc = graph.GetTextureDesc(texture);
            RenderTargetInfo info = graph.GetRenderTargetInfo(texture);
            record.graphHandleHash = texture.GetHashCode();
            record.name = desc.name;
            record.width = info.width;
            record.height = info.height;
            record.slices = info.volumeDepth;
            record.samples = info.msaaSamples;
            record.format = info.format.ToString();
            record.dimension = desc.dimension.ToString();
            record.sizeMode = desc.sizeMode.ToString();
            record.bindMS = info.bindMS;
            record.dynamicScale = desc.useDynamicScale || desc.useDynamicScaleExplicit;
            return record;
        }

        private sealed class CopyPass : ScriptableRenderPass
        {
            private readonly OpaqueColorCaptureObserver owner;
            internal CopyPass(OpaqueColorCaptureObserver observer)
            {
                owner = observer;
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                // ConfigureInputは追加しません。元のSurfaceInputsのprepass要求を維持します。
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                try
                {
                    Observation report = owner.observation;
                    if (++report.recordCount != 1) throw owner.Failure("不透明copy passが複数回recordされました。");
                    UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                    if (cameraData.camera != owner.camera) throw owner.Failure("別Cameraへ観測passが入りました。");
                    UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                    report.backBuffer = resources.isActiveTargetBackBuffer;
                    TextureHandle source = resources.activeColorTexture;
                    report.activeColor = Describe(graph, source);
                    report.activeDepth = Describe(graph, resources.activeDepthTexture);
                    report.cameraDepth = Describe(graph, resources.cameraDepthTexture);
                    report.activeDepthEqualsCameraDepth = report.activeDepth.valid && report.cameraDepth.valid && resources.activeDepthTexture == resources.cameraDepthTexture;
                    if (cameraData.renderer is not UniversalRenderer renderer) throw owner.Failure("UniversalRenderer以外は未対応です。");
                    report.configuredPriming = renderer.depthPrimingMode.ToString();
                    report.effectivePriming = ReadOptionalBool(renderer, "useDepthPriming");
                    report.gpuOcclusionCulling = ReadOptionalBool(cameraData, "useGPUOcclusionCulling");
                    if (!source.IsValid() || report.backBuffer) throw owner.Failure("読み出せる中間activeColorがありません。backbufferは未対応です。");
                    TextureDesc sourceDesc = graph.GetTextureDesc(source);
                    RenderTargetInfo sourceInfo = graph.GetRenderTargetInfo(source);
                    if (sourceInfo.width <= 0 || sourceInfo.height <= 0 || sourceInfo.volumeDepth != 1 ||
                        sourceInfo.msaaSamples != 1 || sourceDesc.dimension != TextureDimension.Tex2D ||
                        GraphicsFormatUtility.IsDepthFormat(sourceInfo.format) || GraphicsFormatUtility.IsSRGBFormat(sourceInfo.format))
                        throw owner.Failure("線形色/非MSAA/単一2DのactiveColorだけを無変換で比較します。");
                    owner.width = sourceInfo.width;
                    owner.height = sourceInfo.height;
                    owner.destination = RTHandles.Alloc(owner.width, owner.height, colorFormat: sourceInfo.format,
                        filterMode: FilterMode.Point, wrapMode: TextureWrapMode.Clamp, autoGenerateMips: false,
                        name: "Opaque observer private color");
                    TextureHandle target = graph.ImportTexture(owner.destination);
                    report.destination = Describe(graph, target);
                    if (target == source || report.destination.format != report.activeColor.format ||
                        report.destination.width != report.activeColor.width || report.destination.height != report.activeColor.height ||
                        !graph.CanAddCopyPass(source, target)) throw owner.Failure("activeColorと保存先のcopy契約が一致しません。");
                    using (IBaseRenderGraphBuilder builder = graph.AddCopyPass(source, target, "Verification opaque color observer", returnBuilder: true))
                        builder.AllowPassCulling(false);
                    report.copyScheduled = true;
                }
                catch (Exception exception)
                {
                    owner.observation.status = "failed";
                    owner.observation.error = exception.ToString();
                    throw;
                }
            }
        }
    }
}
