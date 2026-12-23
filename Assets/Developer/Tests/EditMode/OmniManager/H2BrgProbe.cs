using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Service = Omni.BatchRendering.RadialSceneBatchRendererService;

namespace Omni.Editor.Manager.Tests
{
    // Camera.Render の外で所有権、世代、転送カウンターを検査する。画像の判定は呼び出し側で行う。
    internal sealed class H2BrgProbe : IDisposable
    {
        [Serializable]
        internal struct Sample
        {
            public bool brg, packet;
            public float depthMode;
            public ulong cameraId;
            public int generation, sequence, residents, visible, commands, owned;
            public int visibleInstances;
            internal RadialSceneBatchBackend.RelativeCost cost;
            public int relativeUploads, residentUpdates, fullUploads, poseResolutions;
            public long relativeBytes, h2Bytes, rendererScans, gcBytes;
            public double cpuMs;
            internal Stages stages;
            // GPU は遅延して届く。現在の描画と対応付けず、同じ条件の連続計測でのみ集計する。
            public int previousGpuBlocks;
            public double previousGpuMs;
        }

        private static readonly FieldInfo BackendField = typeof(Service).GetField(
            "s_Backend", BindingFlags.Static | BindingFlags.NonPublic);
        private readonly bool brg;
        internal static readonly bool MeasureCost = Array.IndexOf(Environment.GetCommandLineArgs(), "-brgCost") >= 0;
        internal static readonly bool MeasureStages = Array.IndexOf(Environment.GetCommandLineArgs(), "-brgStageD32") >= 0;
        internal struct Stages
        {
            internal long start, contextBegin, cameraBegin, cameraEnd, contextEnd, end;
            internal int order;
        }
        private Camera activeCamera;
        private Stages stamps;
        private void Stamp(ref long slot, int expected)
        {
            slot = Stopwatch.GetTimestamp();
            if (stamps.order != expected) stamps.order = -1;
            else stamps.order++;
        }
        private void OnContextBegin(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (activeCamera && cameras.Contains(activeCamera)) Stamp(ref stamps.contextBegin, 0);
        }
        private void OnCameraBegin(ScriptableRenderContext context, Camera camera)
        {
            if (activeCamera && camera == activeCamera) Stamp(ref stamps.cameraBegin, 1);
        }
        private void OnCameraEnd(ScriptableRenderContext context, Camera camera)
        {
            if (activeCamera && camera == activeCamera) Stamp(ref stamps.cameraEnd, 2);
        }
        private void OnContextEnd(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (activeCamera && cameras.Contains(activeCamera)) Stamp(ref stamps.contextEnd, 3);
        }
        private readonly RadialSceneBatchBackendMode savedMode = RadialBatchRendererRegistry.Mode;
        private readonly RadialSceneBatchManifestTestState savedManifest = Service.CaptureManifestStateForTests();
        private readonly Dictionary<(Material, Shader), Material> sidecars = new();
        private readonly CommandBuffer buffer = new();
        private readonly CustomSampler sampler;
        private readonly Recorder recorder;
        private RadialBrgMaterialManifest manifest;
        readonly List<RadialBatchInstanceHandle> handles = new();
        internal void RegisterScene(Camera camera)
        {
            if (!brg) return;
            // In-memory material copies have no asset GUID. Use the supported runtime registration path.
            foreach (var root in camera.gameObject.scene.GetRootGameObjects())
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
                if (renderer.enabled)
                    handles.Add(RadialBatchRendererRegistry.Register(renderer));
        }
        private int lastFrame = -1;

        internal H2BrgProbe(bool brg)
        {
            this.brg = brg;
            sampler = CustomSampler.Create(brg ? "Omni.D10.BRG" : "Omni.D10.Renderer", true);
            recorder = sampler.GetRecorder();
            recorder.enabled = true;
            // シーンの差し替え後、検証用 manifest が揃う前に自動登録させない。
            Service.SetMode(RadialSceneBatchBackendMode.Legacy);
            if (MeasureStages)
            {
                RenderPipelineManager.beginContextRendering += OnContextBegin;
                RenderPipelineManager.beginCameraRendering += OnCameraBegin;
                RenderPipelineManager.endCameraRendering += OnCameraEnd;
                RenderPipelineManager.endContextRendering += OnContextEnd;
            }
        }

        // 生成済みシェーダーだけを使い、検証用の材質をプロジェクトの manifest に保存しない。
        internal void PrepareMaterials(params Material[] sources)
        {
            if (!brg) return;
            if (!manifest) manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            var entries = new List<RadialBrgMaterialManifestEntry>();
            var unique = new HashSet<Material>();
            foreach (var source in sources)
            {
                if (!unique.Add(source)) continue;
                if (!sidecars.TryGetValue((source, source.shader), out var sidecar))
                {
                    if (!Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.TryEnsureBrgShader(
                            source.shader, out Shader shader, out string reason) ||
                        !shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException($"BRG shader for {source.shader.name}: {reason}");
                    UnityEngine.Debug.Log($"BRG source={source.shader.name} sidecar={shader.name}");
                    sidecar = new Material(shader);
                    sidecars.Add((source, source.shader), sidecar);
                }
                sidecar.CopyPropertiesFromMaterial(source);
                sidecar.enableInstancing = true;
                sidecar.renderQueue = source.renderQueue;
                var entry = new RadialBrgMaterialManifestEntry();
                entry.Initialize(source, sidecar, "D10");
                entries.Add(entry);
            }
            manifest.ReplaceEntries(entries);
            Service.SetEditorManifest(manifest);
            Service.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            Service.RequestRebuild();
        }

        internal void Rebuild()
        {
            Service.RequestRebuild();
            Service.ProcessPendingChanges();
        }

        internal Sample Render(Camera camera, params MeshRenderer[] targets) =>
            RenderTimed(camera, sampler, targets);

        internal Sample RenderTimed(Camera camera, CustomSampler marker, MeshRenderer[] targets)
        {
            Service.ProcessPendingChanges();
            if (brg != Service.IsActive || (brg && Service.ResidentInstanceCount == 0))
                throw new InvalidOperationException($"BRG expected={brg}, state={Service.BackendState}: {Service.LastFailureReason}");
            var key = RadialBatchViewKey.FromCamera(camera);
            var backend = brg ? (RadialSceneBatchBackend)BackendField.GetValue(null) : null;
            var result = new Sample { brg = brg, cameraId = EntityId.ToULong(camera.GetEntityId()),
                generation = Service.BackendGeneration, residents = Service.ResidentInstanceCount,
                previousGpuMs = -1 };
            int sequence = 0;
            if (brg) Service.TryGetCameraCullingDiagnosticsForView(key, out sequence, out _, out _);
            if (ReferenceEquals(marker, sampler) && lastFrame >= 0 && lastFrame != Time.frameCount && recorder.isValid)
            {
                result.previousGpuBlocks = recorder.gpuSampleBlockCount;
                if (result.previousGpuBlocks > 0)
                    result.previousGpuMs = recorder.gpuElapsedNanoseconds / 1e6;
            }
            lastFrame = Time.frameCount;
            var before = Service.ResidentDiagnosticsForDiagnostics;
            int poses = Service.PoseResolutionCountForDiagnostics;
            int uploads = backend?.CameraRelativeTransformUploadCount ?? 0;
            long bytes = backend?.CameraRelativeTransformUploadBytes ?? 0;
            long table = OmniCameraDepthSampling.H2UploadBytes;
            long scans = RadialGlobalRenderSystem.ViewportVetoCacheWork.RendererScans;
            buffer.Clear();
            buffer.BeginSample(marker);
            Graphics.ExecuteCommandBuffer(buffer);
            if (brg && MeasureCost)
            {
                backend.Cost = default;
                backend.MeasureRelativeCost = true;
            }
            try
            {
                if (MeasureStages) { stamps = default; activeCamera = camera; }
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                camera.Render();
                long end = Stopwatch.GetTimestamp();
                result.cpuMs = (end - start) * 1000d / Stopwatch.Frequency;
                result.gcBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                if (MeasureStages)
                {
                    stamps.start = start;
                    stamps.end = end;
                    result.stages = stamps;
                }
            }
            finally
            {
                activeCamera = null;
                if (brg && MeasureCost)
                {
                    backend.MeasureRelativeCost = false;
                    result.cost = backend.Cost;
                }
                buffer.Clear();
                buffer.EndSample(marker);
                Graphics.ExecuteCommandBuffer(buffer);
            }
            result.h2Bytes = OmniCameraDepthSampling.H2UploadBytes - table;
            result.rendererScans = RadialGlobalRenderSystem.ViewportVetoCacheWork.RendererScans - scans;
            result.packet = RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet);
            result.depthMode = packet.LinearDepthRange.z;
            if (brg)
            {
                if (!Service.IsActive || Service.BackendGeneration != result.generation ||
                    !backend.TryGetCameraCullingCounts(key, out result.sequence,
                        out result.visible, out result.commands, out result.visibleInstances) || result.sequence <= sequence ||
                    result.visibleInstances <= 0 || result.visibleInstances > result.visible ||
                    result.visible - result.visibleInstances > result.commands ||
                    result.visible <= 0 || result.commands <= 0)
                    throw new InvalidOperationException($"No fresh BRG draw for camera {result.cameraId}, generation {result.generation}->{Service.BackendGeneration}, state={Service.BackendState}, reason={Service.LastFailureReason}, sequence {sequence}->{result.sequence}, visible={result.visible}, commands={result.commands}");
                var after = Service.ResidentDiagnosticsForDiagnostics;
                result.relativeBytes = backend.CameraRelativeTransformUploadBytes - bytes;
                result.relativeUploads = backend.CameraRelativeTransformUploadCount - uploads;
                result.poseResolutions = Service.PoseResolutionCountForDiagnostics - poses;
                result.residentUpdates = after.GpuUploadResidentCount - before.GpuUploadResidentCount;
                result.fullUploads = after.FullGpuUploadCount - before.FullGpuUploadCount;
            }
            foreach (var target in targets)
            {
                if (!target.enabled || !target.gameObject.activeInHierarchy || target.forceRenderingOff != brg)
                    throw new InvalidOperationException($"Unexpected renderer state: {target.name}");
                if (!brg) continue;
                if (!Service.TryGetResidentHandleForDiagnostics(target, out var handle) ||
                    !Service.TryGetResidentEnabledForDiagnostics(handle, out bool enabled) || !enabled)
                    throw new InvalidOperationException($"Inactive BRG resident: {target.name}");
                result.owned++;
            }
            return result;
        }

        public void Dispose()
        {
            if (MeasureStages)
            {
                RenderPipelineManager.beginContextRendering -= OnContextBegin;
                RenderPipelineManager.beginCameraRendering -= OnCameraBegin;
                RenderPipelineManager.endCameraRendering -= OnCameraEnd;
                RenderPipelineManager.endContextRendering -= OnContextEnd;
            }
            recorder.enabled = false;
            buffer.Dispose();
            // 元のシーンを開き直すまで検証用材質で元の manifest を再構築しない。
            Service.SetMode(RadialSceneBatchBackendMode.Legacy);
            try { Service.ProcessPendingChanges(); }
            finally
            {
                foreach (var handle in handles) RadialBatchRendererRegistry.Unregister(handle);
                if (manifest) Service.RestoreManifestStateForTests(savedManifest);
                Service.SetMode(savedMode);
                foreach (var material in sidecars.Values) UnityEngine.Object.DestroyImmediate(material);
                if (manifest) UnityEngine.Object.DestroyImmediate(manifest);
            }
        }
    }
}
