using System;
using System.Collections.Generic;
using System.Threading;
using Omni.Editor.Overlay;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using EntityId = UnityEngine.EntityId;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// DotsRadialResearchBaseとDotsRadial2DLabの明示描画Entityだけを、
    /// Unity標準のScene Picking／Selection Outlineへ提出するEditor専用BRGです。
    /// Camera viewは選択経路の登録にのみ使い、色描画は提出しません。
    /// </summary>
    [InitializeOnLoad]
    internal static unsafe class DotsRadialSelectionOnlyBrg
    {
        private const string SelectionShaderName =
            "Hidden/Omni/Development/DotsRadial/SceneSelection";
        private const int MaxExhibits = 15;
        private const int MaxSceneCameras = 8;
        private const int HeaderBytes = 64;
        private const int RecordBytes = 384;
        private const int CameraPacketVectorCount =
            OmniSceneViewCameraPacketBridge.VectorCount;
        private const int CameraPacketBytes = CameraPacketVectorCount * 16;
        private const int CameraPacketBaseBytes =
            HeaderBytes + MaxExhibits * RecordBytes;
        private const int ObjectToWorldBytes = 0;
        private const int WorldToObjectBytes = 48;
        private const int EntityIdBytes = 96;
        private const int UseTransformBytes = 112;
        private const int RelativeBytes = 128;
        private const int ExponentsBytes = 144;
        private const int Basis0Bytes = 160;
        private const int Basis1Bytes = 176;
        private const int Basis2Bytes = 192;
        private const int Normal0Bytes = 208;
        private const int Normal1Bytes = 224;
        private const int Normal2Bytes = 240;
        private const int RigidAnchorBytes = 256;
        private const int LabelVisibleBytes = 272;

        private readonly struct DrawItem
        {
            internal readonly World World;
            internal readonly Entity Entity;
            internal readonly BatchMeshID MeshId;
            internal readonly Mesh Mesh;
            internal readonly ulong SceneCullingMask;
            internal readonly uint StableId;

            internal DrawItem(
                World world,
                Entity entity,
                BatchMeshID meshId,
                Mesh mesh,
                ulong sceneCullingMask,
                uint stableId)
            {
                World = world;
                Entity = entity;
                MeshId = meshId;
                Mesh = mesh;
                SceneCullingMask = sceneCullingMask;
                StableId = stableId;
            }
        }

        private static readonly List<DrawItem> s_DrawItems = new(MaxExhibits);
        private static readonly HashSet<ulong> s_AllowedSceneCameraIds = new();
        private static readonly Dictionary<ulong, IDisposable> s_NativePickingPriority = new();
        private static readonly long[] s_CameraSlotOwnerIds = new long[MaxSceneCameras];
        private static readonly Camera[] s_CameraSlotCameras = new Camera[MaxSceneCameras];
        private static readonly BatchID[,] s_CameraBatchIds =
            new BatchID[MaxSceneCameras, MaxExhibits];
        private static readonly Vector4[] s_CameraPacketUpload =
            new Vector4[CameraPacketVectorCount];
        private static readonly Vector4[,] s_CameraSlotPackets =
            new Vector4[MaxSceneCameras, CameraPacketVectorCount];
        private static readonly uint[] s_CameraPacketWords =
            new uint[CameraPacketVectorCount * 4];
        private static readonly string[] s_CameraPacketProperties =
        {
            "_OmniRadialCamera_State",
            "_OmniRadialCamera_Curve",
            "_OmniRadialCamera_EyeRelative",
            "_OmniRadialCamera_OriginRelative",
            "_OmniRadialCamera_ViewRow0",
            "_OmniRadialCamera_ViewRow1",
            "_OmniRadialCamera_ViewRow2",
            "_OmniRadialCamera_PreviousState",
            "_OmniRadialCamera_PreviousCurve",
            "_OmniRadialCamera_PreviousEyeRelative",
            "_OmniRadialCamera_PreviousOriginRelative",
            "_OmniRadialCamera_PreviousViewRow0",
            "_OmniRadialCamera_PreviousViewRow1",
            "_OmniRadialCamera_PreviousViewRow2",
        };
        private static BatchRendererGroup s_Group;
        private static GraphicsBuffer s_Buffer;
        private static Material s_Material;
        private static BatchMaterialID s_MaterialId;
        private static Mesh s_SpriteMaskMarkerMesh;
        private static int s_SnapshotFingerprint;
        private static bool s_HasSnapshot;
        private static string s_LastError = string.Empty;
        private static int s_PickingCallbackCount;
        private static int s_CameraCallbackCount;
        private static int s_OutlineCallbackCount;
        private static int s_PickingRejectedViewCount;
        private static int s_PickingAcceptedViewCount;
        private static int s_PickingCandidateCount;
        private static int s_PickingDrawCommandCount;
        private static int s_OutlineIncludeCount;
        private static int s_OutlineExcludeCount;
        private static int s_OutlineCandidateCount;
        private static int s_OutlineDrawCommandCount;
        private static long s_LastPickingViewId;
        private static long s_LastOutlineViewId;
        private static long s_LastPickingSceneMask;
        private static int s_TotalBuildCount;
        private static int s_TotalReleaseRequests;
        private static int s_TotalDisposedGroups;
        private static int s_TotalPickingCallbacks;
        private static int s_TotalCameraCallbacks;
        private static string s_LastReleaseReason = string.Empty;

        static DotsRadialSelectionOnlyBrg()
        {
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
            EditorApplication.playModeStateChanged += _ => Release("playModeChanged");
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => Release("sceneClosed");
        }

        /// <summary>
        /// Sprite-MaskのColorMask 0と独立して読める、薄い疑問符の選択面です。
        /// Preview passとPicking BRGが同じMeshを使います。
        /// </summary>
        internal static Mesh SpriteMaskMarkerMesh =>
            s_SpriteMaskMarkerMesh != null
                ? s_SpriteMaskMarkerMesh
                : s_SpriteMaskMarkerMesh = CreateSpriteMaskMarkerMesh();

        internal static int RegisteredEntityCount => s_DrawItems.Count;

        internal static string RegisteredEntityIndices
        {
            get
            {
                var indices = new string[s_DrawItems.Count];
                for (int index = 0; index < s_DrawItems.Count; index++)
                {
                    DrawItem item = s_DrawItems[index];
                    indices[index] = "stable" + item.StableId + "=" +
                                     item.Entity.Index + ":" + item.Entity.Version +
                                     "@" + (item.World != null && item.World.IsCreated
                                         ? item.World.Name + "#" + item.World.SequenceNumber
                                         : "<world unavailable>");
                }

                return string.Join(",", indices);
            }
        }

        internal static string RegisteredMeshStats
        {
            get
            {
                var entries = new string[s_DrawItems.Count];
                for (int index = 0; index < s_DrawItems.Count; index++)
                {
                    DrawItem item = s_DrawItems[index];
                    Mesh mesh = item.Mesh;
                    entries[index] = "stable" + item.StableId + "=" +
                                     (mesh != null
                                         ? mesh.name + ":v" + mesh.vertexCount +
                                           ":s" + mesh.subMeshCount +
                                           ":i" + (mesh.subMeshCount > 0
                                               ? mesh.GetIndexCount(0)
                                               : 0) +
                                           ":bounds" + mesh.bounds
                                         : "<destroyed>");
                }

                return string.Join(",", entries);
            }
        }

        internal static string LastError => s_LastError;

        internal static string PickingDiagnostics =>
            $"callback={Volatile.Read(ref s_PickingCallbackCount)}, " +
            $"cameraCallback={Volatile.Read(ref s_CameraCallbackCount)}, " +
            $"outlineCallback={Volatile.Read(ref s_OutlineCallbackCount)}, " +
            $"rejectedView={Volatile.Read(ref s_PickingRejectedViewCount)}, " +
            $"acceptedView={Volatile.Read(ref s_PickingAcceptedViewCount)}, " +
            $"candidates={Volatile.Read(ref s_PickingCandidateCount)}, " +
            $"commands={Volatile.Read(ref s_PickingDrawCommandCount)}, " +
            $"outlineIncludes={Volatile.Read(ref s_OutlineIncludeCount)}, " +
            $"outlineExcludes={Volatile.Read(ref s_OutlineExcludeCount)}, " +
            $"outlineCandidates={Volatile.Read(ref s_OutlineCandidateCount)}, " +
            $"outlineCommands={Volatile.Read(ref s_OutlineDrawCommandCount)}, " +
            $"outlineView={unchecked((ulong)Interlocked.Read(ref s_LastOutlineViewId))}, " +
            $"lastView={unchecked((ulong)Interlocked.Read(ref s_LastPickingViewId))}, " +
            $"sceneMask={unchecked((ulong)Interlocked.Read(ref s_LastPickingSceneMask))}, " +
            $"allowedCameras={s_AllowedSceneCameraIds.Count}, " +
            $"totalBuild={Volatile.Read(ref s_TotalBuildCount)}, " +
            $"totalRelease={Volatile.Read(ref s_TotalReleaseRequests)}, " +
            $"disposedGroups={Volatile.Read(ref s_TotalDisposedGroups)}, " +
            $"totalPickingCallback={Volatile.Read(ref s_TotalPickingCallbacks)}, " +
            $"totalCameraCallback={Volatile.Read(ref s_TotalCameraCallbacks)}, " +
            $"lastRelease={s_LastReleaseReason}, " +
            $"packet={DescribeLastPickingPacket()}";

        /// <summary>入力時のnative優先権をCamera単位で診断します。</summary>
        internal static string DescribeNativePriority(Camera camera)
        {
            ulong cameraId = camera != null
                ? EntityId.ToULong(camera.GetEntityId())
                : 0UL;
            int liveEntities = 0;
            foreach (DrawItem item in s_DrawItems)
            {
                if (item.World != null && item.World.IsCreated &&
                    item.World.EntityManager.Exists(item.Entity))
                {
                    liveEntities++;
                }
            }

            return $"registered={s_NativePickingPriority.ContainsKey(cameraId)}," +
                   $"group={s_Group != null},snapshot={s_HasSnapshot}," +
                   $"allowed={s_AllowedSceneCameraIds.Contains(cameraId)}," +
                   $"slot={FindCameraSlot(cameraId)},liveEntities={liveEntities}";
        }

        private static string DescribeLastPickingPacket()
        {
            ulong cameraId = unchecked((ulong)Interlocked.Read(
                ref s_LastPickingViewId));
            int slot = FindCameraSlot(cameraId);
            if (slot < 0)
            {
                return "<none>";
            }

            Vector4 state = s_CameraSlotPackets[slot, 0];
            Vector4 curve = s_CameraSlotPackets[slot, 1];
            Vector4 eye = s_CameraSlotPackets[slot, 2];
            Vector4 origin = s_CameraSlotPackets[slot, 3];
            return $"slot{slot}:state({state.x:R},{state.y:R},{state.z:R},{state.w:R})" +
                   $":curve({curve.x:R},{curve.y:R},{curve.z:R},{curve.w:R})" +
                   $":eye({eye.x:R},{eye.y:R},{eye.z:R},{eye.w:R})" +
                   $":origin({origin.x:R},{origin.y:R},{origin.z:R},{origin.w:R})";
        }

        /// <summary>
        /// Scene Viewの描画直前に実Entityの少数Snapshotを取り込みます。
        /// 同一SnapshotではGPU bufferとBRGを再登録せず、Camera別packetを固定slotへ更新します。
        /// </summary>
        internal static void RefreshForCamera(
            Camera camera,
            List<DotsRadialSceneViewExhibit> exhibits)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView)
            {
                return;
            }

            if (exhibits == null || exhibits.Count == 0 || exhibits.Count > MaxExhibits)
            {
                DeactivateCamera(camera, "invalidRefresh");
                return;
            }

            int fingerprint = ComputeFingerprint(exhibits);
            if (!s_HasSnapshot || s_Group == null || fingerprint != s_SnapshotFingerprint)
            {
                Release("snapshotChanged");
                if (!TryBuild(exhibits))
                {
                    return;
                }

                s_SnapshotFingerprint = fingerprint;
                s_HasSnapshot = true;
            }

            // Picking／Outlineのculling callbackを、このScene View Cameraのみに限定します。
            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            s_AllowedSceneCameraIds.Add(cameraId);
            TryPublishCamera(camera);
        }

        private static void OnEndCameraRendering(
            ScriptableRenderContext context, Camera camera)
        {
            if (camera != null && camera.cameraType == CameraType.SceneView &&
                s_AllowedSceneCameraIds.Contains(EntityId.ToULong(camera.GetEntityId())))
            {
                // RuntimeがbeginCameraRenderingで確定したpacketを、native Pickingが
                // 後から実行しても読めるCamera専用領域へコピーします。
                TryPublishCamera(camera);
            }
        }

        /// <summary>
        /// このScene Viewだけ選択描画の対象から外します。別Scene Viewで有効な
        /// Entity選択BRGとnative入力優先権は維持します。
        /// </summary>
        internal static void DeactivateCamera(
            Camera camera, string reason = "cameraUnavailable")
        {
            if (camera == null || camera.cameraType != CameraType.SceneView)
            {
                return;
            }

            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            s_AllowedSceneCameraIds.Remove(cameraId);
            RemoveCameraSlot(cameraId);
            if (s_NativePickingPriority.Remove(cameraId, out IDisposable registration))
            {
                registration.Dispose();
            }

            if (s_AllowedSceneCameraIds.Count == 0 && s_Group != null)
            {
                Release(reason);
            }
        }

        /// <summary>Scene／World世代交代時に選択用のGPU資源を破棄します。</summary>
        internal static void Release(string reason = "external")
        {
            Interlocked.Increment(ref s_TotalReleaseRequests);
            s_LastReleaseReason = reason;
            foreach (IDisposable registration in s_NativePickingPriority.Values)
            {
                registration.Dispose();
            }
            s_NativePickingPriority.Clear();
            s_AllowedSceneCameraIds.Clear();
            Array.Clear(s_CameraSlotOwnerIds, 0, s_CameraSlotOwnerIds.Length);
            Array.Clear(s_CameraSlotCameras, 0, s_CameraSlotCameras.Length);
            Array.Clear(s_CameraBatchIds, 0, s_CameraBatchIds.Length);
            Array.Clear(s_CameraSlotPackets, 0, s_CameraSlotPackets.Length);
            s_DrawItems.Clear();
            s_HasSnapshot = false;
            s_SnapshotFingerprint = 0;
            s_MaterialId = default;
            Interlocked.Exchange(ref s_PickingCallbackCount, 0);
            Interlocked.Exchange(ref s_CameraCallbackCount, 0);
            Interlocked.Exchange(ref s_OutlineCallbackCount, 0);
            Interlocked.Exchange(ref s_PickingRejectedViewCount, 0);
            Interlocked.Exchange(ref s_PickingAcceptedViewCount, 0);
            Interlocked.Exchange(ref s_PickingCandidateCount, 0);
            Interlocked.Exchange(ref s_PickingDrawCommandCount, 0);
            Interlocked.Exchange(ref s_OutlineIncludeCount, 0);
            Interlocked.Exchange(ref s_OutlineExcludeCount, 0);
            Interlocked.Exchange(ref s_OutlineCandidateCount, 0);
            Interlocked.Exchange(ref s_OutlineDrawCommandCount, 0);
            Interlocked.Exchange(ref s_LastPickingViewId, 0L);
            Interlocked.Exchange(ref s_LastOutlineViewId, 0L);
            Interlocked.Exchange(ref s_LastPickingSceneMask, 0L);
            if (s_Group != null)
            {
                Interlocked.Increment(ref s_TotalDisposedGroups);
                s_Group.Dispose();
            }
            s_Group = null;
            s_Buffer?.Dispose();
            s_Buffer = null;
            if (s_Material != null)
            {
                UnityEngine.Object.DestroyImmediate(s_Material);
                s_Material = null;
            }
        }

        private static void ReleaseAll()
        {
            Release("assemblyReload");
            if (s_SpriteMaskMarkerMesh != null)
            {
                UnityEngine.Object.DestroyImmediate(s_SpriteMaskMarkerMesh);
                s_SpriteMaskMarkerMesh = null;
            }
        }

        private static bool HasLiveNativePickingCandidates(ulong cameraId)
        {
            if (s_Group == null || !s_HasSnapshot ||
                !s_AllowedSceneCameraIds.Contains(cameraId) ||
                FindCameraSlot(cameraId) < 0)
            {
                return false;
            }

            foreach (DrawItem item in s_DrawItems)
            {
                if (item.World != null && item.World.IsCreated &&
                    item.World.EntityManager.Exists(item.Entity))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryPublishCamera(Camera camera)
        {
            if (s_Group == null || s_Buffer == null || camera == null ||
                !OmniSceneViewCameraPacketBridge.TryCopy(
                    camera, s_CameraPacketUpload))
            {
                return false;
            }

            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            int slot = FindCameraSlot(cameraId);
            bool newSlot = slot < 0;
            if (newSlot)
            {
                PruneDestroyedCameraSlots();
                for (int index = 0; index < MaxSceneCameras; index++)
                {
                    if (Volatile.Read(ref s_CameraSlotOwnerIds[index]) == 0L)
                    {
                        slot = index;
                        break;
                    }
                }
                if (slot < 0)
                {
                    s_LastError = "Scene View camera packet slot capacity was exceeded.";
                    return false;
                }
            }

            try
            {
                // このBRGのobject packetは描画原点基準であり、Camera中心への
                // CPU差分は持ちません。sidecarのcamera-relative bitを外し、
                // OriginRelativeを加える製品Shaderの通常分岐を使います。
                s_CameraPacketUpload[0].w = 0f;
                s_CameraPacketUpload[7].w = 0f;
                for (int index = 0; index < CameraPacketVectorCount; index++)
                {
                    Vector4 value = s_CameraPacketUpload[index];
                    int word = index * 4;
                    s_CameraPacketWords[word] = math.asuint(value.x);
                    s_CameraPacketWords[word + 1] = math.asuint(value.y);
                    s_CameraPacketWords[word + 2] = math.asuint(value.z);
                    s_CameraPacketWords[word + 3] = math.asuint(value.w);
                }
                s_Buffer.SetData(
                    s_CameraPacketWords, 0,
                    CameraPacketOffset(slot) / sizeof(uint),
                    s_CameraPacketWords.Length);

                if (newSlot)
                {
                    for (int index = 0; index < s_DrawItems.Count; index++)
                    {
                        using var metadata = new NativeArray<MetadataValue>(
                            28, Allocator.Temp,
                            NativeArrayOptions.UninitializedMemory);
                        WriteMetadata(
                            metadata,
                            HeaderBytes + index * RecordBytes,
                            CameraPacketOffset(slot));
                        BatchID batchId = s_Group.AddBatch(
                            metadata, s_Buffer.bufferHandle);
                        if (batchId == BatchID.Null)
                        {
                            throw new InvalidOperationException(
                                "Selection BRG returned a null camera BatchID.");
                        }
                        s_CameraBatchIds[slot, index] = batchId;
                    }
                }

                for (int index = 0; index < CameraPacketVectorCount; index++)
                {
                    s_CameraSlotPackets[slot, index] =
                        s_CameraPacketUpload[index];
                }
                s_CameraSlotCameras[slot] = camera;
                // GPU転送とBatch登録の後でだけ、culling viewへslotを公開します。
                Volatile.Write(
                    ref s_CameraSlotOwnerIds[slot],
                    unchecked((long)cameraId));
                if (!s_NativePickingPriority.ContainsKey(cameraId))
                {
                    s_NativePickingPriority.Add(
                        cameraId,
                        OmniSceneViewNativePickingPriorityRegistry.Register(
                            camera,
                            () => HasLiveNativePickingCandidates(cameraId)));
                }
                s_LastError = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                s_LastError = exception.Message;
                RemoveCameraSlot(cameraId, slot);
                return false;
            }
        }

        private static int CameraPacketOffset(int slot) =>
            CameraPacketBaseBytes + slot * CameraPacketBytes;

        private static int FindCameraSlot(ulong cameraId)
        {
            if (cameraId == 0UL)
            {
                return -1;
            }

            long key = unchecked((long)cameraId);
            for (int slot = 0; slot < MaxSceneCameras; slot++)
            {
                if (Volatile.Read(ref s_CameraSlotOwnerIds[slot]) == key)
                {
                    return slot;
                }
            }
            return -1;
        }

        private static void RemoveCameraSlot(ulong cameraId, int knownSlot = -1)
        {
            int slot = knownSlot >= 0 ? knownSlot : FindCameraSlot(cameraId);
            if (slot < 0 || slot >= MaxSceneCameras)
            {
                return;
            }

            Volatile.Write(ref s_CameraSlotOwnerIds[slot], 0L);
            s_CameraSlotCameras[slot] = null;
            for (int index = 0; index < CameraPacketVectorCount; index++)
            {
                s_CameraSlotPackets[slot, index] = Vector4.zero;
            }
            for (int index = 0; index < s_DrawItems.Count; index++)
            {
                BatchID batchId = s_CameraBatchIds[slot, index];
                if (batchId != BatchID.Null)
                {
                    s_Group?.RemoveBatch(batchId);
                    s_CameraBatchIds[slot, index] = BatchID.Null;
                }
            }
        }

        private static void PruneDestroyedCameraSlots()
        {
            for (int slot = 0; slot < MaxSceneCameras; slot++)
            {
                long owner = Volatile.Read(ref s_CameraSlotOwnerIds[slot]);
                if (owner == 0L || s_CameraSlotCameras[slot] != null)
                {
                    continue;
                }

                ulong cameraId = unchecked((ulong)owner);
                s_AllowedSceneCameraIds.Remove(cameraId);
                if (s_NativePickingPriority.Remove(
                        cameraId, out IDisposable registration))
                {
                    registration.Dispose();
                }
                RemoveCameraSlot(cameraId, slot);
            }
        }

        private static bool TryBuild(List<DotsRadialSceneViewExhibit> exhibits)
        {
            Shader shader = Shader.Find(SelectionShaderName);
            if (shader == null)
            {
                s_LastError = "Scene selection shader is unavailable.";
                return false;
            }

            s_Material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "DOTS Radial Selection Only",
            };
            if (s_Material.FindPass("ScenePickingPass") < 0 ||
                s_Material.FindPass("SceneSelectionPass") < 0)
            {
                s_LastError = "Scene selection shader has no Picking/Selection passes.";
                Release("missingPass");
                return false;
            }

            var accepted = new List<DotsRadialSceneViewExhibit>(exhibits.Count);
            var packedWords = new uint[
                (CameraPacketBaseBytes + MaxSceneCameras * CameraPacketBytes) /
                sizeof(uint)];
            foreach (DotsRadialSceneViewExhibit exhibit in exhibits)
            {
                if (exhibit.World == null || !exhibit.World.IsCreated ||
                    !exhibit.World.EntityManager.Exists(exhibit.Entity))
                {
                    continue;
                }

                Mesh mesh = exhibit.IsSpriteMask
                    ? SpriteMaskMarkerMesh
                    : exhibit.Mesh;
                if (mesh == null ||
                    !TryWriteRecord(packedWords, accepted.Count, exhibit))
                {
                    continue;
                }

                accepted.Add(exhibit);
            }

            if (accepted.Count == 0)
            {
                s_LastError = "No live explicit Scene View exhibits were available.";
                Release("noLiveExhibits");
                return false;
            }

            try
            {
                s_Buffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Raw,
                    packedWords.Length,
                    sizeof(uint));
                s_Buffer.SetData(packedWords);
                s_Group = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
                s_Group.SetEnabledViewTypes(new[]
                {
                    // Camera viewはScene View rendererへの登録を維持するだけで、
                    // OnPerformCullingはdrawを返さず通常色描画を増やしません。
                    BatchCullingViewType.Camera,
                    BatchCullingViewType.Picking,
                    BatchCullingViewType.SelectionOutline,
                });
                s_Group.SetPickingMaterial(s_Material);
                // このgroupは色・Lightを提出しない。少数展示の有限な上限だけを与えます。
                s_Group.SetGlobalBounds(new Bounds(Vector3.zero, Vector3.one * 150000f));
                s_MaterialId = s_Group.RegisterMaterial(s_Material);

                for (int index = 0; index < accepted.Count; index++)
                {
                    DotsRadialSceneViewExhibit exhibit = accepted[index];
                    Mesh mesh = exhibit.IsSpriteMask
                        ? SpriteMaskMarkerMesh
                        : exhibit.Mesh;
                    BatchMeshID meshId = s_Group.RegisterMesh(mesh);
                    s_DrawItems.Add(new DrawItem(
                        exhibit.World,
                        exhibit.Entity,
                        meshId,
                        mesh,
                        exhibit.SceneCullingMask,
                        exhibit.Pose.StableId));
                }

                s_LastError = string.Empty;
                Interlocked.Increment(ref s_TotalBuildCount);
                return true;
            }
            catch (Exception exception)
            {
                s_LastError = exception.Message;
                Release("buildException");
                return false;
            }
        }

        private static int ComputeFingerprint(List<DotsRadialSceneViewExhibit> exhibits)
        {
            var hash = new HashCode();
            hash.Add(exhibits.Count);
            foreach (DotsRadialSceneViewExhibit exhibit in exhibits)
            {
                hash.Add(exhibit.World);
                hash.Add(exhibit.Entity.Index);
                hash.Add(exhibit.Entity.Version);
                hash.Add(exhibit.Mesh);
                hash.Add(exhibit.Material);
                hash.Add(exhibit.Pose.Position);
                hash.Add(exhibit.Pose.Basis);
                hash.Add(exhibit.SceneCullingMask);
                hash.Add(exhibit.IsSpriteMask);
            }

            return hash.ToHashCode();
        }

        private static bool TryWriteRecord(
            uint[] words,
            int recordIndex,
            in DotsRadialSceneViewExhibit exhibit)
        {
            if (!TryCreateFiniteMatrix(in exhibit.Pose, out Matrix4x4 matrix) ||
                !DotsRadialPacketUtility.TryCreateDrawTransform(
                    in exhibit.Pose.Position,
                    in exhibit.Pose.Basis,
                    out Omni.Rendering.Radial.DrawTransform draw))
            {
                return false;
            }

            int offset = HeaderBytes + recordIndex * RecordBytes;
            WriteMatrix(words, offset + ObjectToWorldBytes, in matrix);
            Matrix4x4 inverse = matrix.inverse;
            WriteMatrix(words, offset + WorldToObjectBytes, in inverse);
            words[(offset + EntityIdBytes) / sizeof(uint)] =
                unchecked((uint)exhibit.Entity.Index);
            words[(offset + EntityIdBytes) / sizeof(uint) + 1] =
                unchecked((uint)exhibit.Entity.Version);
            WriteFloat(words, offset + UseTransformBytes, 1f);
            Vector3 relative = draw.RelativePositionMantissa;
            WriteVector(words, offset + RelativeBytes,
                new Vector4(relative.x, relative.y, relative.z, 0f));
            WriteVector(words, offset + ExponentsBytes,
                new Vector4(
                    draw.RelativePositionExponent,
                    draw.BasisExponent,
                    0f,
                    draw.PrecisionGuaranteed ? 1f : 0f));
            WriteVector(words, offset + Basis0Bytes, draw.BasisRow0);
            WriteVector(words, offset + Basis1Bytes, draw.BasisRow1);
            WriteVector(words, offset + Basis2Bytes, draw.BasisRow2);
            WriteVector(words, offset + Normal0Bytes, draw.NormalRow0);
            WriteVector(words, offset + Normal1Bytes, draw.NormalRow1);
            WriteVector(words, offset + Normal2Bytes, draw.NormalRow2);
            WriteFloat(words, offset + RigidAnchorBytes, 0f);
            WriteFloat(words, offset + LabelVisibleBytes, 1f);
            return true;
        }

        private static bool TryCreateFiniteMatrix(
            in DotsRadialLogicalPose pose,
            out Matrix4x4 result)
        {
            result = Matrix4x4.identity;
            if (!pose.Position.TryToFloat3(out float3 position) ||
                !pose.Basis.M00.TryToFloat(out float m00) ||
                !pose.Basis.M01.TryToFloat(out float m01) ||
                !pose.Basis.M02.TryToFloat(out float m02) ||
                !pose.Basis.M10.TryToFloat(out float m10) ||
                !pose.Basis.M11.TryToFloat(out float m11) ||
                !pose.Basis.M12.TryToFloat(out float m12) ||
                !pose.Basis.M20.TryToFloat(out float m20) ||
                !pose.Basis.M21.TryToFloat(out float m21) ||
                !pose.Basis.M22.TryToFloat(out float m22))
            {
                return false;
            }

            result.SetRow(0, new Vector4(m00, m01, m02, position.x));
            result.SetRow(1, new Vector4(m10, m11, m12, position.y));
            result.SetRow(2, new Vector4(m20, m21, m22, position.z));
            result.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
            return float.IsFinite(result.determinant) &&
                   Mathf.Abs(result.determinant) > 1.0e-10f;
        }

        private static void WriteMetadata(
            NativeArray<MetadataValue> metadata,
            int baseByte,
            int cameraByte)
        {
            int index = 0;
            WriteMetadataEntry(metadata, ref index, "unity_ObjectToWorld", baseByte + ObjectToWorldBytes);
            WriteMetadataEntry(metadata, ref index, "unity_WorldToObject", baseByte + WorldToObjectBytes);
            WriteMetadataEntry(metadata, ref index, "unity_EntityId",
                baseByte + EntityIdBytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_UseRadialTransform", baseByte + UseTransformBytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformRelative", baseByte + RelativeBytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformExponents", baseByte + ExponentsBytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow0", baseByte + Basis0Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow1", baseByte + Basis1Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow2", baseByte + Basis2Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow0", baseByte + Normal0Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow1", baseByte + Normal1Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow2", baseByte + Normal2Bytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_UseRigidAnchor", baseByte + RigidAnchorBytes);
            WriteMetadataEntry(metadata, ref index, "_RadialGlobal_LabelVisible", baseByte + LabelVisibleBytes);

            for (int cameraIndex = 0;
                 cameraIndex < s_CameraPacketProperties.Length;
                 cameraIndex++)
            {
                WriteConstantMetadataEntry(
                    metadata, ref index, s_CameraPacketProperties[cameraIndex],
                    cameraByte + cameraIndex * 16);
            }
        }

        private static void WriteMetadataEntry(
            NativeArray<MetadataValue> metadata,
            ref int index,
            string name,
            int byteOffset)
        {
            metadata[index++] = new MetadataValue
            {
                NameID = Shader.PropertyToID(name),
                // UnityのDOTS accessorはinstance属性のbitを契約に使う。
                // 1 Entity/Batchでも製品BRGと同じper-instance形式へ統一します。
                Value = checked((uint)byteOffset) | 0x80000000u,
            };
        }

        private static void WriteConstantMetadataEntry(
            NativeArray<MetadataValue> metadata,
            ref int index,
            string name,
            int byteOffset)
        {
            metadata[index++] = new MetadataValue
            {
                NameID = Shader.PropertyToID(name),
                Value = checked((uint)byteOffset),
            };
        }

        private static void WriteMatrix(uint[] words, int byteOffset, in Matrix4x4 matrix)
        {
            // Unity GPUDrivenと同じpacked 4x3です。
            WriteVector(words, byteOffset,
                new Vector4(matrix.m00, matrix.m10, matrix.m20, matrix.m01));
            WriteVector(words, byteOffset + 16,
                new Vector4(matrix.m11, matrix.m21, matrix.m02, matrix.m12));
            WriteVector(words, byteOffset + 32,
                new Vector4(matrix.m22, matrix.m03, matrix.m13, matrix.m23));
        }

        private static void WriteVector(uint[] words, int byteOffset, Vector4 value)
        {
            int start = byteOffset / sizeof(uint);
            words[start] = math.asuint(value.x);
            words[start + 1] = math.asuint(value.y);
            words[start + 2] = math.asuint(value.z);
            words[start + 3] = math.asuint(value.w);
        }

        private static void WriteFloat(uint[] words, int byteOffset, float value)
        {
            words[byteOffset / sizeof(uint)] = math.asuint(value);
        }

        private static JobHandle OnPerformCulling(
            BatchRendererGroup group,
            BatchCullingContext context,
            BatchCullingOutput output,
            IntPtr userContext)
        {
            var drawOutput =
                (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
            *drawOutput = default;
            bool picking = context.viewType == BatchCullingViewType.Picking;
            if (context.viewType == BatchCullingViewType.Camera)
            {
                Interlocked.Increment(ref s_CameraCallbackCount);
                Interlocked.Increment(ref s_TotalCameraCallbacks);
            }
            else if (context.viewType == BatchCullingViewType.SelectionOutline)
            {
                Interlocked.Increment(ref s_OutlineCallbackCount);
                Interlocked.Exchange(ref s_LastOutlineViewId,
                    unchecked((long)EntityId.ToULong(
                        context.viewID.GetEntityId())));
            }
            if (picking)
            {
                Interlocked.Increment(ref s_PickingCallbackCount);
                Interlocked.Increment(ref s_TotalPickingCallbacks);
                Interlocked.Exchange(ref s_LastPickingViewId,
                    unchecked((long)EntityId.ToULong(context.viewID.GetEntityId())));
                Interlocked.Exchange(ref s_LastPickingSceneMask,
                    unchecked((long)context.sceneCullingMask));
            }

            int cameraSlot = FindCameraSlot(
                EntityId.ToULong(context.viewID.GetEntityId()));
            if (s_Group == null || group != s_Group ||
                (context.viewType != BatchCullingViewType.Picking &&
                 context.viewType != BatchCullingViewType.SelectionOutline) ||
                cameraSlot < 0)
            {
                if (picking)
                {
                    Interlocked.Increment(ref s_PickingRejectedViewCount);
                }
                return default;
            }

            if (picking)
            {
                Interlocked.Increment(ref s_PickingAcceptedViewCount);
            }

            bool outline = context.viewType == BatchCullingViewType.SelectionOutline;
            var filter = outline
                ? HandleUtility.GetSelectionOutlineIncludeExcludeEntityIdList(Allocator.Temp)
                : HandleUtility.GetPickingIncludeExcludeEntityIdList(Allocator.Temp);
            try
            {
                NativeArray<EntityId> includes = filter.IncludeEntities;
                NativeArray<EntityId> excludes = filter.ExcludeEntities;
                if (outline)
                {
                    Interlocked.Exchange(ref s_OutlineIncludeCount,
                        includes.IsCreated ? includes.Length : -1);
                    Interlocked.Exchange(ref s_OutlineExcludeCount,
                        excludes.IsCreated ? excludes.Length : -1);
                }
                ulong contextSceneMask = context.sceneCullingMask == 0UL
                    ? ulong.MaxValue
                    : context.sceneCullingMask;
                // Entities Graphicsの標準契約ではPickingの空includeは「制限なし」、
                // Outlineの空includeは「選択なし」です。
                bool requireIncludedEntity =
                    outline || (includes.IsCreated && includes.Length > 0);
                var chosen = new List<int>(s_DrawItems.Count);
                for (int index = 0; index < s_DrawItems.Count; index++)
                {
                    DrawItem item = s_DrawItems[index];
                    if (item.World == null || !item.World.IsCreated ||
                        !item.World.EntityManager.Exists(item.Entity))
                    {
                        continue;
                    }

                    ulong sceneMask = item.SceneCullingMask == 0UL
                        ? contextSceneMask
                        : item.SceneCullingMask & contextSceneMask;
                    if (sceneMask == 0UL)
                    {
                        continue;
                    }

                    EntityId id = (EntityId)item.Entity;
                    if (requireIncludedEntity && !Contains(includes, id))
                    {
                        continue;
                    }
                    if (Contains(excludes, id))
                    {
                        continue;
                    }

                    chosen.Add(index);
                }

                if (picking)
                {
                    Interlocked.Exchange(ref s_PickingCandidateCount, chosen.Count);
                }
                if (outline)
                {
                    Interlocked.Exchange(ref s_OutlineCandidateCount, chosen.Count);
                    Interlocked.Exchange(ref s_OutlineDrawCommandCount, 0);
                }

                if (chosen.Count == 0)
                {
                    return default;
                }

                int commandCount = chosen.Count;
                var commands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                    commandCount * UnsafeUtility.SizeOf<BatchDrawCommand>(),
                    UnsafeUtility.AlignOf<BatchDrawCommand>(), Allocator.TempJob);
                var ranges = (BatchDrawRange*)UnsafeUtility.Malloc(
                    commandCount * UnsafeUtility.SizeOf<BatchDrawRange>(),
                    UnsafeUtility.AlignOf<BatchDrawRange>(), Allocator.TempJob);
                var visible = (int*)UnsafeUtility.Malloc(
                    commandCount * 2 * sizeof(int), sizeof(int), Allocator.TempJob);
                if (commands == null || ranges == null || visible == null)
                {
                    if (commands != null) UnsafeUtility.Free(commands, Allocator.TempJob);
                    if (ranges != null) UnsafeUtility.Free(ranges, Allocator.TempJob);
                    if (visible != null) UnsafeUtility.Free(visible, Allocator.TempJob);
                    return default;
                }

                for (int command = 0; command < commandCount; command++)
                {
                    DrawItem item = s_DrawItems[chosen[command]];
                    int visibleOffset = command * 2;
                    visible[visibleOffset] = 0;
                    visible[visibleOffset + 1] = 0; // Unity 6 Direct drawの余剰sentinelです。
                    commands[command] = new BatchDrawCommand
                    {
                        flags = BatchDrawCommandFlags.None,
                        batchID = s_CameraBatchIds[
                            cameraSlot, chosen[command]],
                        materialID = s_MaterialId,
                        meshID = item.MeshId,
                        submeshIndex = 0,
                        splitVisibilityMask = 0xff,
                        lightmapIndex = 0,
                        sortingPosition = 0,
                        visibleOffset = (uint)visibleOffset,
                        visibleCount = 1,
                        activeMeshLod = 0,
                    };
                    ranges[command] = new BatchDrawRange
                    {
                        drawCommandsType = BatchDrawCommandType.Direct,
                        drawCommandsBegin = (uint)command,
                        drawCommandsCount = 1,
                        filterSettings = new BatchFilterSettings
                        {
                            layer = 0,
                            renderingLayerMask = 1,
                            motionMode = MotionVectorGenerationMode.Camera,
                            shadowCastingMode = ShadowCastingMode.Off,
                            receiveShadows = false,
                            sceneCullingMask = item.SceneCullingMask == 0UL
                                ? contextSceneMask
                                : item.SceneCullingMask & contextSceneMask,
                        },
                    };
                }

                *drawOutput = new BatchCullingOutputDrawCommands
                {
                    drawCommands = commands,
                    drawCommandCount = commandCount,
                    drawRanges = ranges,
                    drawRangeCount = commandCount,
                    visibleInstances = visible,
                    visibleInstanceCount = commandCount * 2,
                    // Entity selection IDはunity_EntityId metadataから解決します。
                    // Entities Graphics本体と同じくper-command Object IDは渡しません。
                    drawCommandPickingEntityIds = null,
                };
                if (picking)
                {
                    Interlocked.Exchange(ref s_PickingDrawCommandCount, commandCount);
                }
                if (outline)
                {
                    Interlocked.Exchange(ref s_OutlineDrawCommandCount, commandCount);
                }
                return default;
            }
            finally
            {
                filter.Dispose();
            }
        }

        private static bool Contains(NativeArray<EntityId> values, EntityId id)
        {
            if (!values.IsCreated)
            {
                return false;
            }

            for (int index = 0; index < values.Length; index++)
            {
                if (values[index] == id)
                {
                    return true;
                }
            }

            return false;
        }

        private static Mesh CreateSpriteMaskMarkerMesh()
        {
            var vertices = new List<Vector3>(24);
            var triangles = new List<int>(36);
            AddRectangle(vertices, triangles, -0.25f, 0.29f, 0.25f, 0.42f);
            AddRectangle(vertices, triangles, 0.12f, 0.05f, 0.25f, 0.34f);
            AddRectangle(vertices, triangles, -0.08f, -0.05f, 0.20f, 0.08f);
            AddRectangle(vertices, triangles, -0.08f, -0.20f, 0.05f, 0.02f);
            AddRectangle(vertices, triangles, -0.08f, -0.41f, 0.05f, -0.28f);
            var mesh = new Mesh
            {
                name = "Dots Radial Sprite-Mask ? Marker",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices.ToArray(),
                triangles = triangles.ToArray(),
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddRectangle(
            List<Vector3> vertices,
            List<int> triangles,
            float x0,
            float y0,
            float x1,
            float y1)
        {
            int start = vertices.Count;
            vertices.Add(new Vector3(x0, y0, 0f));
            vertices.Add(new Vector3(x1, y0, 0f));
            vertices.Add(new Vector3(x1, y1, 0f));
            vertices.Add(new Vector3(x0, y1, 0f));
            triangles.Add(start);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
            triangles.Add(start);
            triangles.Add(start + 2);
            triangles.Add(start + 3);
        }
    }
}
