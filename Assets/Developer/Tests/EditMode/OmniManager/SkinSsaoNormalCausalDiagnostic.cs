using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Skinned原点fixtureだけで使うnormal入力の因果診断。製品feature/settingsは変更しません。</summary>
    internal sealed class SkinSsaoNormalCausalDiagnostic : IDisposable
    {
        internal enum Mode { Off, CaptureOnly, CopyFinite }

        [Serializable]
        internal sealed class Audit
        {
            public string mode, status = "Unavailable", reason = "NotRecorded", sourceNativeLabel;
            public string sourceUvOrigin, snapshotUvOrigin;
            public bool queueAdjacent, queueContractAccepted, captureExecuted, copyExecuted, gpuUsePending, normalReadbackQueuedAfterCopy, gpuCompletionProven;
            public int snapshotGeneration;
        }

        private sealed class Snapshot
        {
            internal RTHandle owned;
            internal SkinSsaoTextureProbe.Ticket native;
            internal Audit capture;
            internal int generation;
        }

        // GPU完了不明時は有限個の所有RTだけ隔離する。自動解放/WaitAllRequestsは行わない。
        private static readonly List<RTHandle> quarantined = new List<RTHandle>();
        private readonly Camera camera;
        private readonly ScriptableRenderer renderer;
        private readonly List<ScriptableRendererFeature> runtime;
        private readonly Mode mode;
        private readonly NormalFeature feature;
        private readonly Dictionary<string, Snapshot> snapshots = new Dictionary<string, Snapshot>();
        private readonly List<Audit> uses = new List<Audit>();
        private SkinSsaoTextureProbe.Ticket armed;
        private int generation;
        private bool disposed;

        /// <summary>constructorの明示optionだけを使う。既定Offで診断featureを追加しません。</summary>
        internal static SkinSsaoNormalCausalDiagnostic Create(Camera camera,
            ScriptableRenderer renderer, List<ScriptableRendererFeature> runtime, Mode mode)
        {
            if (mode == Mode.Off) return null;
            if (mode != Mode.CaptureOnly && mode != Mode.CopyFinite)
                throw new ArgumentOutOfRangeException(nameof(mode));
            return new SkinSsaoNormalCausalDiagnostic(camera, renderer, runtime, mode);
        }

        private SkinSsaoNormalCausalDiagnostic(Camera camera, ScriptableRenderer renderer,
            List<ScriptableRendererFeature> runtime, Mode mode)
        {
            if (quarantined.Count != 0)
                throw new NotSupportedException("NormalCausal: PreviousScopeGpuResourcesRemainQuarantined");
            this.camera = camera; this.renderer = renderer; this.runtime = runtime; this.mode = mode;
            var ssao = runtime.OfType<ScreenSpaceAmbientOcclusion>().Where(value => value.isActive).ToArray();
            if (ssao.Length != 1) throw new NotSupportedException("NormalCausal: ExpectedExactlyOneActiveSsaoFeature");
            feature = ScriptableObject.CreateInstance<NormalFeature>();
            try
            {
                feature.hideFlags = HideFlags.HideAndDontSave;
                feature.owner = this;
                feature.Create();
                runtime.Insert(runtime.IndexOf(ssao[0]), feature);
            }
            catch { UnityEngine.Object.DestroyImmediate(feature); throw; }
        }

        private static string HashBinary(string path) { using var stream=File.OpenRead(path); using var sha=System.Security.Cryptography.SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""); }
        private static void MarkUnavailable(SkinSsaoTextureProbe.Ticket ticket, Exception e) {
            if (ticket?.normalCausal == null) return;
            ticket.normalCausal.status="Unavailable";
            if(ticket.normalCausal.reason=="NotRecorded") ticket.normalCausal.reason="DiagnosticRecordError:"+e.GetType().Name;
        }
        private static string Key(SkinSsaoTextureProbe.Ticket ticket) => ticket.rig + "|" + ticket.clip + "|" + ticket.poseTime;
        private static bool Native(SkinSsaoTextureProbe.Ticket ticket) =>
            ticket.label == ticket.rig + "_origin_native_t0" || ticket.label == ticket.rig + "_origin_native_t1";
        private static bool Finite(SkinSsaoTextureProbe.Ticket ticket) =>
            ticket.label == ticket.rig + "_origin_finite_t0" || ticket.label == ticket.rig + "_origin_finite_t1" ||
            ticket.label == ticket.rig + "_origin_finite_repeat_t0" || ticket.label == ticket.rig + "_origin_finite_repeat_t1";
        private static bool MatrixSame(Matrix4x4 a, Matrix4x4 b)
        { for (int i = 0; i < 16; i++) if (a[i] != b[i]) return false; return true; }

        internal void Arm(SkinSsaoTextureProbe.Ticket ticket)
        {
            if (disposed) throw new ObjectDisposedException(nameof(SkinSsaoNormalCausalDiagnostic));
            armed = ticket;
            ticket.normalCausal = new Audit { mode = mode.ToString() };
            if (!Native(ticket) && !Finite(ticket))
            { ticket.normalCausal.status = "NotTargeted"; ticket.normalCausal.reason = "NativeRepeatDoesNotReplaceSnapshot"; }
        }

        internal void EndRender(SkinSsaoTextureProbe.Ticket ticket)
        {
            if (ReferenceEquals(armed, ticket)) armed = null;
            if (ticket?.normalCausal == null || ticket.normalCausal.status == "NotTargeted") return;
            if (ticket.normalCausal.reason == "NotRecorded")
                ticket.normalCausal.reason = "RequiredNormalGraphPassDidNotExecute";
        }

        private static void Require(bool condition, Audit audit, string reason)
        {
            if (condition) return;
            audit.status = "Unavailable"; audit.reason = reason;
            // graphを止める。前提不明のままcopyやRGB causal判定を継続しない。
            throw new NotSupportedException("NormalCausal: " + reason);
        }

        private void ValidateGraph(SkinSsaoTextureProbe.Ticket ticket, ContextContainer frameData)
        {
            var audit = ticket.normalCausal;
            var c = frameData.Get<UniversalCameraData>();
            Require(ticket.preconditionsVerified && !ticket.closed && ReferenceEquals(c.camera, camera), audit,
                "ProbePreconditionsOrCameraUnverified");
            Require(!c.camera.orthographic && !c.camera.stereoEnabled && !c.camera.allowDynamicResolution, audit,
                "OnlyReviewedPerspectiveMonoFixedResolutionSupported");
            var info = frameData.Get<UniversalResourceData>();
            Require(info.cameraNormalsTexture.IsValid() && info.cameraDepthTexture.IsValid(), audit,
                "ActualAaoNormalOrDepthMissing");
            Require(ticket.depthAaoPass != null && ticket.effectiveSsaoSettings != null, audit,
                "ActualAaoSettingsUnavailable");
        }

        private static void ValidateNormal(RenderGraph graph, TextureHandle normal, Audit audit)
        {
            var desc = graph.GetTextureDesc(normal);
            var info = graph.GetRenderTargetInfo(normal);
            Require(info.format == GraphicsFormat.R8G8B8A8_SNorm && info.width == 640 && info.height == 360 &&
                info.msaaSamples == 1 && info.volumeDepth == 1 && desc.dimension == TextureDimension.Tex2D,
                audit, "NormalFormatOrLayoutOutsideReviewedContract");
        }

        private TextureHandle Import(RenderGraph graph, Snapshot snapshot, Audit audit)
        {
            Require(snapshot.owned != null && snapshot.owned.rt != null && snapshot.owned.rt.IsCreated(), audit,
                "OwnedSnapshotUnavailable");
            // 自前所有RTだけをImportする。URPの借用RTHandleは保存/Releaseしない。
            return graph.ImportTexture(snapshot.owned, new ImportResourceParams {
                clearOnFirstUse = false, discardOnLastUse = false, textureUVOrigin = TextureUVOrigin.BottomLeft });
        }

        private void RecordBeforeAao(RenderGraph graph, ContextContainer frameData, SkinSsaoTextureProbe.Ticket ticket,
            ScriptableRenderPass beforePass)
        {
            try { RecordBeforeAaoCore(graph, frameData, ticket, beforePass); }
            catch (Exception e) { MarkUnavailable(ticket, e); }
        }
        private void RecordBeforeAaoCore(RenderGraph graph, ContextContainer frameData, SkinSsaoTextureProbe.Ticket ticket,
            ScriptableRenderPass beforePass)
        {
            if (!Finite(ticket)) return;
            ValidateGraph(ticket, frameData);
            var audit = ticket.normalCausal;
            var property = typeof(ScriptableRenderer).GetProperty("activeRenderPassQueue", BindingFlags.Instance | BindingFlags.NonPublic);
            var queue = property?.GetValue(renderer) as List<ScriptableRenderPass>;
            int index = queue?.IndexOf(beforePass) ?? -1;
            audit.queueAdjacent = index >= 0 && index + 1 < queue.Count &&
                ReferenceEquals(queue[index + 1], ticket.depthAaoPass) &&
                beforePass.renderPassEvent == ticket.depthAaoPass.renderPassEvent;
            Require(audit.queueAdjacent, audit, "SortedQueueIsNotNormalCopyThenActualAao");
            Require(snapshots.TryGetValue(Key(ticket), out var snapshot) && snapshot.capture.captureExecuted && snapshot.capture.gpuCompletionProven && !snapshot.capture.gpuUsePending,
                audit, "SamePoseNativeSnapshotNotExecuted");
            var native = snapshot.native;
            var c = frameData.Get<UniversalCameraData>();
            var contract = native.depthContract;
            Require(contract != null && contract.status == "CapturedCpuPublishedParameters" && !contract.warpEnabled &&
                RadialGlobalRenderSystem.WarpEnabled && native.camera == ticket.camera &&
                native.graphicsDevice == ticket.graphicsDevice && native.effectiveSsaoSettings == ticket.effectiveSsaoSettings &&
                native.ssaoFeatureSettings == ticket.ssaoFeatureSettings && native.ssaoVolumeSettings == ticket.ssaoVolumeSettings &&
                MatrixSame(contract.graphView, c.GetViewMatrix()) && MatrixSame(contract.graphProjection, c.GetProjectionMatrix()) &&
                contract.graphNear == c.camera.nearClipPlane && contract.graphFar == c.camera.farClipPlane,
                audit, "SamePoseCameraProjectionOrSettingsMismatch");
            audit.sourceNativeLabel = native.label; audit.snapshotGeneration = snapshot.generation;
            if (mode == Mode.CaptureOnly)
            { audit.status = "CaptureOnlyControl"; audit.reason = "NoFiniteNormalWrite"; return; }
            var normal = frameData.Get<UniversalResourceData>().cameraNormalsTexture;
            ValidateNormal(graph, normal, audit);
            var imported = Import(graph, snapshot, audit);
            Require((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0, audit, "NormalCopyUnsupported");
            RecordCopy(graph, imported, normal, audit, false);
        }

        internal void RecordAfterAao(RenderGraph graph, ContextContainer frameData, SkinSsaoTextureProbe.Ticket ticket,
            ScriptableRenderPass probePass)
        {
            try { RecordAfterAaoCore(graph, frameData, ticket, probePass); }
            catch (Exception e) { MarkUnavailable(ticket, e); }
        }
        private void RecordAfterAaoCore(RenderGraph graph, ContextContainer frameData, SkinSsaoTextureProbe.Ticket ticket,
            ScriptableRenderPass probePass)
        {
            if (!Native(ticket)) return;
            ValidateGraph(ticket, frameData);
            var audit = ticket.normalCausal;
            // Native AAO と snapshot の間に別 ScriptableRenderPass があれば入力同一性は未証明。
            var queueProperty = typeof(ScriptableRenderer).GetProperty("activeRenderPassQueue", BindingFlags.Instance | BindingFlags.NonPublic);
            var queue = queueProperty?.GetValue(renderer) as List<ScriptableRenderPass>;
            int index = queue?.IndexOf(probePass) ?? -1;
            var assembly=typeof(ScreenSpaceAmbientOcclusion).Assembly;
            string binary=assembly.GetLoadedAssemblyPath();
            bool reviewed=!string.IsNullOrEmpty(binary)&&File.Exists(binary)&&HashBinary(binary)=="93312EB6975E98C05205ECC43093E67C65862419791454FBC8579D5052B81C65";
            audit.queueContractAccepted=reviewed&&index>=3&&ReferenceEquals(queue[index-3],ticket.depthAaoPass)&&
                queue[index-2].GetType().FullName=="UnityEngine.Rendering.Universal.DBufferCopyDepthPass"&&
                queue[index-1].GetType().FullName=="UnityEngine.Rendering.Universal.DBufferRenderPass"&&
                queue[index-2].GetType().Assembly==assembly&&queue[index-1].GetType().Assembly==assembly&&
                (int)ticket.depthAaoPass.renderPassEvent==201&&(int)queue[index-2].renderPassEvent==201&&
                (int)queue[index-1].renderPassEvent==201&&(int)probePass.renderPassEvent==202;
            Require(audit.queueContractAccepted,audit,"NativeAaoDecalQueueOrReviewedBinaryMismatch");
            Require(!RadialGlobalRenderSystem.WarpEnabled && !snapshots.ContainsKey(Key(ticket)) && snapshots.Count < 2,
                audit, "NativeModeDuplicatePoseOrSnapshotBoundViolation");
            var normal = frameData.Get<UniversalResourceData>().cameraNormalsTexture;
            ValidateNormal(graph, normal, audit);
            var descriptor = new RenderTextureDescriptor(640, 360) {
                graphicsFormat = GraphicsFormat.R8G8B8A8_SNorm, depthStencilFormat = GraphicsFormat.None,
                dimension = TextureDimension.Tex2D, volumeDepth = 1, msaaSamples = 1,
                useMipMap = false, autoGenerateMips = false, useDynamicScale = false };
            var snapshot = new Snapshot { native = ticket, capture = audit, generation = ++generation };
            snapshot.owned = RTHandles.Alloc(descriptor, FilterMode.Point, TextureWrapMode.Clamp,
                name: "SkinSsaoNativeNormalOwned_" + generation);
            snapshots.Add(Key(ticket), snapshot);
            var imported = Import(graph, snapshot, audit);
            Require((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0, audit, "NativeSnapshotCopyUnsupported");
            audit.sourceNativeLabel = ticket.label; audit.snapshotGeneration = snapshot.generation;
            RecordCopy(graph, normal, imported, audit, true);
        }

        private sealed class CheckData { public TextureHandle source,destination; public Audit audit; public bool capture; }
        private void RecordCopy(RenderGraph graph,TextureHandle source,TextureHandle destination,Audit audit,bool capture)
        {
            audit.gpuUsePending=true;uses.Add(audit);
            using(var builder=graph.AddUnsafePass<CheckData>("SkinNormalConditionalCopy",out var data)) {
                data.source=source;data.destination=destination;data.audit=audit;data.capture=capture;
                builder.UseTexture(source,AccessFlags.Read);builder.UseTexture(destination,AccessFlags.ReadWrite);builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (CheckData v,UnsafeGraphContext context) => {
                    try {
                        v.audit.sourceUvOrigin=context.GetTextureUVOrigin(v.source).ToString();
                        v.audit.snapshotUvOrigin=context.GetTextureUVOrigin(v.destination).ToString();
                        if(v.audit.sourceUvOrigin!="BottomLeft"||v.audit.snapshotUvOrigin!="BottomLeft") {
                            v.audit.status="Unavailable";v.audit.reason="ActualCopyUvOriginMismatch";v.audit.gpuUsePending=false;return;
                        }
                        context.cmd.CopyTexture((RenderTargetIdentifier)v.source,(RenderTargetIdentifier)v.destination);
                        if(v.capture)v.audit.captureExecuted=true;else v.audit.copyExecuted=true;
                        v.audit.status="ExecutedPendingExistingReadbackAndControls";v.audit.reason="GpuByteIdentityAndFiniteContractStillRequireComparison";
                    } catch(Exception e) { v.audit.status="Unavailable";v.audit.reason="CopyExecutionError:"+e.GetType().Name; }
                });
            }
        }

        // copy marker は graphics command buffer に copy が記録された後に実行される。
        internal void NoteReadbackQueued(SkinSsaoTextureProbe.Ticket ticket, string resource)
        {
            Audit audit = ticket?.normalCausal;
            if (resource == "normal" && audit != null && audit.gpuUsePending &&
                (audit.captureExecuted || audit.copyExecuted)) audit.normalReadbackQueuedAfterCopy = true;
        }

        /// <summary>同一ticketでcopy後に記録された既存normal readbackの成功を完了条件にします。</summary>
        internal void NotifyReadback(SkinSsaoTextureProbe.Ticket ticket, string resource, bool hasError)
        {
            Audit audit = ticket?.normalCausal;
            if (resource == "normal" && !hasError && audit != null && audit.gpuUsePending &&
                audit.normalReadbackQueuedAfterCopy && (audit.captureExecuted || audit.copyExecuted))
            { audit.gpuCompletionProven = true; audit.gpuUsePending = false; }
        }

        /// <summary>所有featureは即時除去。GPU完了不明ならRTを最大2個隔離しcleanup失敗を返します。</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; armed = null;
            bool removed = runtime.Remove(feature);
            feature.Dispose(); UnityEngine.Object.DestroyImmediate(feature);
            bool pending = uses.Any(value => value.gpuUsePending);
            foreach (var snapshot in snapshots.Values)
            {
                if (pending) quarantined.Add(snapshot.owned);
                else snapshot.owned?.Release();
                snapshot.owned = null;
            }
            snapshots.Clear();
            if (!removed || pending) throw new InvalidOperationException(pending
                ? "NormalCausal cleanup Failed: GPU completion unconfirmed; owned RTs quarantined (at most 2 per scope)"
                : "NormalCausal cleanup Failed: owned runtime feature missing");
        }

        /// <summary>既存原点fixtureのCameraだけに、同eventでAAO直前passを挿入します。</summary>
        private sealed class NormalFeature : ScriptableRendererFeature
        {
            internal SkinSsaoNormalCausalDiagnostic owner;
            public override void Create() { }
            public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
            {
                var ticket = owner.armed;
                if (ticket != null && ReferenceEquals(renderingData.cameraData.camera, owner.camera) && Finite(ticket))
                    renderer.EnqueuePass(new BeforePass(owner, ticket));
            }
        }

        private sealed class BeforePass : ScriptableRenderPass
        {
            private readonly SkinSsaoNormalCausalDiagnostic owner;
            private readonly SkinSsaoTextureProbe.Ticket ticket;
            internal BeforePass(SkinSsaoNormalCausalDiagnostic owner, SkinSsaoTextureProbe.Ticket ticket)
            { this.owner = owner; this.ticket = ticket; renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPrePasses + 1); }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData) =>
                owner.RecordBeforeAao(graph, frameData, ticket, this);
        }
    }
}
