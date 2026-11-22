using System;
using System.Collections.Generic;

namespace Omni.BatchRendering
{
    /// <summary>BRG residentのどの入力が変わったかを表します。</summary>
    [Flags]
    internal enum RadialSceneResidentDirtyFlags : ushort
    {
        None = 0,
        Transform = 1 << 0,
        Logical = 1 << 1,
        Basis = 1 << 2,
        Bounds = 1 << 3,
        Visibility = 1 << 4,
        Material = 1 << 5,
        BatchBinding = 1 << 6,
        Geometry = 1 << 7,
        All = Transform | Logical | Basis | Bounds | Visibility |
            Material | BatchBinding | Geometry,
    }

    /// <summary>再利用されたresident slotを古い参照から保護する安定Handleです。</summary>
    internal readonly struct RadialSceneResidentHandle :
        IEquatable<RadialSceneResidentHandle>
    {
        internal RadialSceneResidentHandle(int slot, uint generation)
        {
            Slot = slot;
            Generation = generation;
        }

        internal int Slot { get; }

        internal uint Generation { get; }

        internal bool IsValid => Slot > 0 && Generation != 0U;

        public bool Equals(RadialSceneResidentHandle other) =>
            Slot == other.Slot && Generation == other.Generation;

        public override bool Equals(object obj) =>
            obj is RadialSceneResidentHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Slot, Generation);

        public static bool operator ==(
            RadialSceneResidentHandle left,
            RadialSceneResidentHandle right) => left.Equals(right);

        public static bool operator !=(
            RadialSceneResidentHandle left,
            RadialSceneResidentHandle right) => !left.Equals(right);
    }

    /// <summary>同一commitへ集約したresident変更です。</summary>
    internal readonly struct RadialSceneResidentDirtyRecord
    {
        internal RadialSceneResidentDirtyRecord(
            RadialSceneResidentHandle handle,
            RadialSceneResidentDirtyFlags flags)
        {
            Handle = handle;
            Flags = flags;
        }

        internal RadialSceneResidentHandle Handle { get; }

        internal RadialSceneResidentDirtyFlags Flags { get; }
    }

    /// <summary>互いに独立したresident cache領域の単調versionです。</summary>
    internal readonly struct RadialSceneResidentVersionSnapshot
    {
        internal RadialSceneResidentVersionSnapshot(
            ulong structuralVersion,
            ulong transformVersion,
            ulong boundsVersion,
            ulong materialVersion,
            ulong batchLayoutVersion,
            ulong visibilityVersion,
            ulong gpuUploadVersion)
        {
            StructuralVersion = structuralVersion;
            TransformVersion = transformVersion;
            BoundsVersion = boundsVersion;
            MaterialVersion = materialVersion;
            BatchLayoutVersion = batchLayoutVersion;
            VisibilityVersion = visibilityVersion;
            GpuUploadVersion = gpuUploadVersion;
        }

        internal ulong StructuralVersion { get; }

        internal ulong TransformVersion { get; }

        internal ulong BoundsVersion { get; }

        internal ulong MaterialVersion { get; }

        internal ulong BatchLayoutVersion { get; }

        internal ulong VisibilityVersion { get; }

        internal ulong GpuUploadVersion { get; }
    }

    /// <summary>明示取得時だけ生成するresident cache診断スナップショットです。</summary>
    internal readonly struct RadialSceneResidentDiagnostics
    {
        internal RadialSceneResidentDiagnostics(
            int rebuildCount,
            int patchCount,
            int residentAddedCount,
            int residentRemovedCount,
            int residentRebindCount,
            int dirtyResidentCount,
            int transformUpdateCount,
            int boundsUpdateCount,
            int materialUpdateCount,
            int visibilityUpdateCount,
            int gpuUploadResidentCount,
            int fullGpuUploadCount,
            int commitCount,
            int dependencyLookupMissCount)
        {
            RebuildCount = rebuildCount;
            PatchCount = patchCount;
            ResidentAddedCount = residentAddedCount;
            ResidentRemovedCount = residentRemovedCount;
            ResidentRebindCount = residentRebindCount;
            DirtyResidentCount = dirtyResidentCount;
            TransformUpdateCount = transformUpdateCount;
            BoundsUpdateCount = boundsUpdateCount;
            MaterialUpdateCount = materialUpdateCount;
            VisibilityUpdateCount = visibilityUpdateCount;
            GpuUploadResidentCount = gpuUploadResidentCount;
            FullGpuUploadCount = fullGpuUploadCount;
            CommitCount = commitCount;
            DependencyLookupMissCount = dependencyLookupMissCount;
        }

        internal int RebuildCount { get; }

        internal int PatchCount { get; }

        internal int ResidentAddedCount { get; }

        internal int ResidentRemovedCount { get; }

        internal int ResidentRebindCount { get; }

        internal int DirtyResidentCount { get; }

        internal int TransformUpdateCount { get; }

        internal int BoundsUpdateCount { get; }

        internal int MaterialUpdateCount { get; }

        internal int VisibilityUpdateCount { get; }

        internal int GpuUploadResidentCount { get; }

        internal int FullGpuUploadCount { get; }

        internal int CommitCount { get; }

        internal int DependencyLookupMissCount { get; }
    }

    /// <summary>
    /// Renderer entityとBRG resident slotの対応を、backend候補の再収集をまたいで維持します。
    /// 通知hot pathではslot上のdirty bitと事前確保済みListだけを更新します。
    /// </summary>
    internal sealed class RadialSceneResidentStateIndex
    {
        private struct SlotState
        {
            internal ulong EntityId;
            internal uint Generation;
            internal RadialSceneResidentDirtyFlags DirtyFlags;
            internal bool IsCommitted;
            internal bool IsDirtyQueued;
        }

        /// <summary>
        /// 1回の登録transaction内で、削除予定slotを追加entityへ置き換える仮状態です。
        /// 旧世代はcommitまで公開したままにし、失敗時は辞書を捨てるだけで復元します。
        /// </summary>
        private readonly struct ProvisionalReplacement
        {
            internal ProvisionalReplacement(
                ulong previousEntityId,
                ulong nextEntityId,
                uint nextGeneration)
            {
                PreviousEntityId = previousEntityId;
                NextEntityId = nextEntityId;
                NextGeneration = nextGeneration;
            }

            internal ulong PreviousEntityId { get; }

            internal ulong NextEntityId { get; }

            internal uint NextGeneration { get; }
        }

        private readonly int m_PageSize;
        private readonly List<SlotState> m_Slots;
        private readonly Stack<int> m_FreeSlots;
        private readonly Dictionary<ulong, int> m_CommittedSlots;
        private readonly Dictionary<ulong, int> m_ProvisionalSlots;
        private readonly Dictionary<int, ProvisionalReplacement>
            m_ProvisionalReplacements;
        private readonly HashSet<ulong> m_SeenEntities;
        private readonly List<int> m_ProvisionalSlotList;
        private readonly List<ulong> m_RemovedEntities;
        private readonly List<int> m_DirtySlots;

        private bool m_RegistrationActive;
        private int m_LiveCount;
        private int m_PendingDirtyResidentCount;
        private int m_ReservedGpuCapacity;

        private ulong m_StructuralVersion = 1UL;
        private ulong m_TransformVersion = 1UL;
        private ulong m_BoundsVersion = 1UL;
        private ulong m_MaterialVersion = 1UL;
        private ulong m_BatchLayoutVersion = 1UL;
        private ulong m_VisibilityVersion = 1UL;
        private ulong m_GpuUploadVersion = 1UL;

        private int m_RebuildCount;
        private int m_PatchCount;
        private int m_ResidentAddedCount;
        private int m_ResidentRemovedCount;
        private int m_ResidentRebindCount;
        private int m_DirtyResidentCount;
        private int m_TransformUpdateCount;
        private int m_BoundsUpdateCount;
        private int m_MaterialUpdateCount;
        private int m_VisibilityUpdateCount;
        private int m_GpuUploadResidentCount;
        private int m_FullGpuUploadCount;
        private int m_CommitCount;
        private int m_DependencyLookupMissCount;

        internal RadialSceneResidentStateIndex(int pageSize)
        {
            if (pageSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(pageSize));
            }

            m_PageSize = pageSize;
            m_Slots = new List<SlotState>(pageSize) { default };
            m_FreeSlots = new Stack<int>(pageSize);
            m_CommittedSlots = new Dictionary<ulong, int>(pageSize);
            m_ProvisionalSlots = new Dictionary<ulong, int>(pageSize);
            m_ProvisionalReplacements =
                new Dictionary<int, ProvisionalReplacement>(pageSize);
            m_SeenEntities = new HashSet<ulong>();
            m_ProvisionalSlotList = new List<int>(pageSize);
            m_RemovedEntities = new List<ulong>(pageSize);
            m_DirtySlots = new List<int>(pageSize);
            m_ReservedGpuCapacity = pageSize;
        }

        internal int LiveCount => m_LiveCount;

        internal int PendingDirtyResidentCount => m_PendingDirtyResidentCount;

        internal int RequiredGpuCapacity => Math.Max(
            m_ReservedGpuCapacity,
            RoundUpToPage(Math.Max(1, m_Slots.Count), m_PageSize));

        /// <summary>
        /// additions 個を足し、そのうち replacements 個は外す常駐物の slot を引き継ぐときに、少なくとも要る GPU の容量。
        /// 空き slot は全部使えるものとして数える(下限)。これが今の容量を超えるなら、足した後の確認でも必ず超える。
        /// </summary>
        internal int MinimumGpuCapacityAfterAdding(int additions, int replacements)
        {
            int newSlots = Math.Max(0, additions - Math.Max(0, replacements) - m_FreeSlots.Count);
            return Math.Max(
                m_ReservedGpuCapacity,
                RoundUpToPage(Math.Max(1, checked(m_Slots.Count + newSlots)), m_PageSize));
        }

        /// <summary>
        /// 動的追加で現在のGPU pageを越えた場合だけ、次回backend用capacityを幾何級数的に
        /// 予約します。静的な初期構築は実際の必要量のままにし、大規模Sceneを無条件に倍化しません。
        /// </summary>
        internal int ReserveGpuCapacityForGrowth(int currentCapacity)
        {
            if (currentCapacity <= 0 || currentCapacity % m_PageSize != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(currentCapacity));
            }

            int required = RoundUpToPage(Math.Max(1, m_Slots.Count), m_PageSize);
            int geometricGrowth = checked(currentCapacity * 2);
            m_ReservedGpuCapacity = Math.Max(
                m_ReservedGpuCapacity,
                Math.Max(required, geometricGrowth));
            return m_ReservedGpuCapacity;
        }

        internal RadialSceneResidentVersionSnapshot Versions => new(
            m_StructuralVersion,
            m_TransformVersion,
            m_BoundsVersion,
            m_MaterialVersion,
            m_BatchLayoutVersion,
            m_VisibilityVersion,
            m_GpuUploadVersion);

        internal RadialSceneResidentDiagnostics Diagnostics => new(
            m_RebuildCount,
            m_PatchCount,
            m_ResidentAddedCount,
            m_ResidentRemovedCount,
            m_ResidentRebindCount,
            m_DirtyResidentCount,
            m_TransformUpdateCount,
            m_BoundsUpdateCount,
            m_MaterialUpdateCount,
            m_VisibilityUpdateCount,
            m_GpuUploadResidentCount,
            m_FullGpuUploadCount,
            m_CommitCount,
            m_DependencyLookupMissCount);

        internal void BeginRegistration()
        {
            if (m_RegistrationActive)
            {
                throw new InvalidOperationException("A resident registration transaction is already active.");
            }

            m_RegistrationActive = true;
            m_SeenEntities.Clear();
            m_ProvisionalSlots.Clear();
            m_ProvisionalSlotList.Clear();
            m_ProvisionalReplacements.Clear();
        }

        internal RadialSceneResidentHandle Acquire(ulong entityId)
        {
            RequireRegistration();
            ValidateEntityId(entityId);

            if (m_CommittedSlots.TryGetValue(entityId, out int committedSlot))
            {
                m_SeenEntities.Add(entityId);
                return GetHandle(committedSlot);
            }

            if (m_ProvisionalSlots.TryGetValue(entityId, out int provisionalSlot))
            {
                if (m_ProvisionalReplacements.TryGetValue(
                        provisionalSlot,
                        out ProvisionalReplacement replacement))
                {
                    return new RadialSceneResidentHandle(
                        provisionalSlot,
                        replacement.NextGeneration);
                }

                return GetHandle(provisionalSlot);
            }

            int slot = AllocateSlot(entityId, isCommitted: false);
            m_ProvisionalSlots.Add(entityId, slot);
            m_ProvisionalSlotList.Add(slot);
            m_SeenEntities.Add(entityId);
            return GetHandle(slot);
        }

        /// <summary>
        /// 削除予定の旧resident slotを新entityへ仮割当てします。
        /// commitまでは旧Handleが正本で、rollbackなら世代・辞書・空きslotを変更しません。
        /// </summary>
        internal RadialSceneResidentHandle AcquireReplacement(
            RadialSceneResidentHandle previousHandle,
            ulong nextEntityId)
        {
            RequireRegistration();
            ValidateEntityId(nextEntityId);
            if (!TryValidateCommittedHandle(
                    previousHandle,
                    out SlotState previousState))
            {
                throw new InvalidOperationException(
                    "The resident selected for replacement is no longer current.");
            }

            if (m_CommittedSlots.ContainsKey(nextEntityId) ||
                m_ProvisionalSlots.ContainsKey(nextEntityId))
            {
                throw new InvalidOperationException(
                    "The replacement entity is already registered.");
            }

            if (m_SeenEntities.Contains(previousState.EntityId) ||
                m_ProvisionalReplacements.ContainsKey(previousHandle.Slot))
            {
                throw new InvalidOperationException(
                    "The resident replacement slot is already retained or replaced.");
            }

            uint nextGeneration = NextGeneration(previousState.Generation);
            var replacement = new ProvisionalReplacement(
                previousState.EntityId,
                nextEntityId,
                nextGeneration);
            m_ProvisionalReplacements.Add(previousHandle.Slot, replacement);
            m_ProvisionalSlots.Add(nextEntityId, previousHandle.Slot);
            m_SeenEntities.Add(nextEntityId);
            return new RadialSceneResidentHandle(
                previousHandle.Slot,
                nextGeneration);
        }

        internal void CommitRegistration()
        {
            RequireRegistration();
            bool changed = false;

            for (int i = 0; i < m_ProvisionalSlotList.Count; i++)
            {
                int slot = m_ProvisionalSlotList[i];
                SlotState state = m_Slots[slot];
                state.IsCommitted = true;
                m_Slots[slot] = state;
                m_CommittedSlots.Add(state.EntityId, slot);
                m_LiveCount++;
                m_ResidentAddedCount++;
                changed = true;
            }

            foreach (KeyValuePair<int, ProvisionalReplacement> pair
                     in m_ProvisionalReplacements)
            {
                int slot = pair.Key;
                ProvisionalReplacement replacement = pair.Value;
                SlotState state = m_Slots[slot];
                if (!state.IsCommitted ||
                    state.EntityId != replacement.PreviousEntityId ||
                    state.Generation == replacement.NextGeneration)
                {
                    throw new InvalidOperationException(
                        "The resident replacement changed before commit.");
                }

                if (state.DirtyFlags != RadialSceneResidentDirtyFlags.None)
                {
                    m_PendingDirtyResidentCount--;
                }

                m_CommittedSlots.Remove(replacement.PreviousEntityId);
                state.EntityId = replacement.NextEntityId;
                state.Generation = replacement.NextGeneration;
                state.DirtyFlags = RadialSceneResidentDirtyFlags.None;
                m_Slots[slot] = state;
                m_CommittedSlots.Add(replacement.NextEntityId, slot);
                m_ResidentRemovedCount++;
                m_ResidentAddedCount++;
                changed = true;
            }

            m_RemovedEntities.Clear();
            foreach (KeyValuePair<ulong, int> pair in m_CommittedSlots)
            {
                if (!m_SeenEntities.Contains(pair.Key))
                {
                    m_RemovedEntities.Add(pair.Key);
                }
            }

            for (int i = 0; i < m_RemovedEntities.Count; i++)
            {
                ulong entityId = m_RemovedEntities[i];
                int slot = m_CommittedSlots[entityId];
                m_CommittedSlots.Remove(entityId);
                ReleaseSlot(slot);
                m_LiveCount--;
                m_ResidentRemovedCount++;
                changed = true;
            }

            EndRegistration();
            if (changed)
            {
                m_StructuralVersion++;
            }
        }

        internal void RollbackRegistration()
        {
            RequireRegistration();
            for (int i = 0; i < m_ProvisionalSlotList.Count; i++)
            {
                ReleaseSlot(m_ProvisionalSlotList[i]);
            }

            EndRegistration();
        }

        internal RadialSceneResidentHandle AcquireForPatch(ulong entityId)
        {
            RequireNoRegistration();
            ValidateEntityId(entityId);
            if (m_CommittedSlots.TryGetValue(entityId, out int existingSlot))
            {
                return GetHandle(existingSlot);
            }

            int slot = AllocateSlot(entityId, isCommitted: true);
            m_CommittedSlots.Add(entityId, slot);
            m_LiveCount++;
            m_PatchCount++;
            m_ResidentAddedCount++;
            m_StructuralVersion++;
            return GetHandle(slot);
        }

        internal bool Release(RadialSceneResidentHandle handle)
        {
            RequireNoRegistration();
            if (!TryValidateCommittedHandle(handle, out SlotState state))
            {
                return false;
            }

            m_CommittedSlots.Remove(state.EntityId);
            ReleaseSlot(handle.Slot);
            m_LiveCount--;
            m_PatchCount++;
            m_ResidentRemovedCount++;
            m_StructuralVersion++;
            return true;
        }

        /// <summary>
        /// Backend／Scene寿命の終了時に全residentを解放します。
        /// slot自体は保持し、次回再利用時にgenerationを進めます。
        /// </summary>
        internal int ReleaseAll()
        {
            RequireNoRegistration();
            if (m_CommittedSlots.Count == 0)
            {
                return 0;
            }

            m_RemovedEntities.Clear();
            foreach (ulong entityId in m_CommittedSlots.Keys)
            {
                m_RemovedEntities.Add(entityId);
            }

            int removedCount = m_RemovedEntities.Count;
            for (int index = 0; index < removedCount; index++)
            {
                ulong entityId = m_RemovedEntities[index];
                int slot = m_CommittedSlots[entityId];
                m_CommittedSlots.Remove(entityId);
                ReleaseSlot(slot);
            }

            m_RemovedEntities.Clear();
            m_LiveCount = 0;
            m_ResidentRemovedCount += removedCount;
            m_StructuralVersion++;
            return removedCount;
        }

        internal bool TryGetHandle(
            ulong entityId,
            out RadialSceneResidentHandle handle)
        {
            if (entityId != 0UL &&
                m_CommittedSlots.TryGetValue(entityId, out int slot))
            {
                handle = GetHandle(slot);
                return true;
            }

            handle = default;
            return false;
        }

        internal bool TryGetHandleBySlot(
            int slot,
            out RadialSceneResidentHandle handle)
        {
            if (slot > 0 && slot < m_Slots.Count)
            {
                SlotState state = m_Slots[slot];
                if (state.IsCommitted && state.EntityId != 0UL)
                {
                    handle = new RadialSceneResidentHandle(slot, state.Generation);
                    return true;
                }
            }

            handle = default;
            return false;
        }

        /// <summary>
        /// commit済みslotのRenderer Entity IDを返します。破棄済みRendererはfake-null参照から
        /// IDを読めない場合があるため、登録時に記録したIDを正本にします。
        /// </summary>
        internal bool TryGetEntityIdBySlot(int slot, out ulong entityId)
        {
            if (slot > 0 && slot < m_Slots.Count)
            {
                SlotState state = m_Slots[slot];
                if (state.IsCommitted && state.EntityId != 0UL)
                {
                    entityId = state.EntityId;
                    return true;
                }
            }

            entityId = 0UL;
            return false;
        }

        internal bool MarkDirty(
            RadialSceneResidentHandle handle,
            RadialSceneResidentDirtyFlags flags)
        {
            if (flags == RadialSceneResidentDirtyFlags.None ||
                !TryValidateCommittedHandle(handle, out SlotState state))
            {
                return false;
            }

            if (state.DirtyFlags == RadialSceneResidentDirtyFlags.None)
            {
                m_PendingDirtyResidentCount++;
            }

            state.DirtyFlags |= flags;
            if (!state.IsDirtyQueued)
            {
                state.IsDirtyQueued = true;
                m_DirtySlots.Add(handle.Slot);
            }

            m_Slots[handle.Slot] = state;
            return true;
        }

        internal int DrainDirty(List<RadialSceneResidentDirtyRecord> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            if (m_DirtySlots.Count == 0)
            {
                return 0;
            }

            SortSlotsAscendingWithoutAllocation(m_DirtySlots);
            bool transformChanged = false;
            bool boundsChanged = false;
            bool materialChanged = false;
            bool batchLayoutChanged = false;
            bool visibilityChanged = false;

            for (int i = 0; i < m_DirtySlots.Count; i++)
            {
                int slot = m_DirtySlots[i];
                SlotState state = m_Slots[slot];
                RadialSceneResidentDirtyFlags flags = state.DirtyFlags;
                state.DirtyFlags = RadialSceneResidentDirtyFlags.None;
                state.IsDirtyQueued = false;
                m_Slots[slot] = state;

                if (!state.IsCommitted || state.EntityId == 0UL ||
                    flags == RadialSceneResidentDirtyFlags.None)
                {
                    continue;
                }

                destination.Add(new RadialSceneResidentDirtyRecord(
                    new RadialSceneResidentHandle(slot, state.Generation),
                    flags));
                m_PendingDirtyResidentCount--;

                if ((flags & (RadialSceneResidentDirtyFlags.Transform |
                    RadialSceneResidentDirtyFlags.Logical |
                    RadialSceneResidentDirtyFlags.Basis)) != 0)
                {
                    transformChanged = true;
                    m_TransformUpdateCount++;
                }

                if ((flags & RadialSceneResidentDirtyFlags.Bounds) != 0)
                {
                    boundsChanged = true;
                    m_BoundsUpdateCount++;
                }

                if ((flags & RadialSceneResidentDirtyFlags.Material) != 0)
                {
                    materialChanged = true;
                    m_MaterialUpdateCount++;
                }

                if ((flags & (RadialSceneResidentDirtyFlags.BatchBinding |
                    RadialSceneResidentDirtyFlags.Geometry)) != 0)
                {
                    batchLayoutChanged = true;
                }

                if ((flags & RadialSceneResidentDirtyFlags.Visibility) != 0)
                {
                    visibilityChanged = true;
                    m_VisibilityUpdateCount++;
                }
            }

            m_DirtySlots.Clear();
            int count = destination.Count;
            if (count == 0)
            {
                return 0;
            }

            m_DirtyResidentCount += count;
            m_CommitCount++;
            if (transformChanged)
            {
                m_TransformVersion++;
            }

            if (boundsChanged)
            {
                m_BoundsVersion++;
            }

            if (materialChanged)
            {
                m_MaterialVersion++;
            }

            if (batchLayoutChanged)
            {
                m_BatchLayoutVersion++;
            }

            if (visibilityChanged)
            {
                m_VisibilityVersion++;
            }

            return count;
        }

        internal void RecordRebuild() => m_RebuildCount++;

        internal void RecordPatch(int residentCount)
        {
            if (residentCount > 0)
            {
                m_PatchCount += residentCount;
                m_BatchLayoutVersion++;
                m_CommitCount++;
            }
        }

        internal void RecordRebind(int residentCount)
        {
            if (residentCount > 0)
            {
                m_ResidentRebindCount += residentCount;
            }
        }

        internal void RecordGpuUpload(int residentCount, bool fullUpload)
        {
            if (residentCount <= 0)
            {
                return;
            }

            m_GpuUploadResidentCount += residentCount;
            if (fullUpload)
            {
                m_FullGpuUploadCount++;
            }

            m_GpuUploadVersion++;
        }

        internal void RecordDependencyLookupMiss() => m_DependencyLookupMissCount++;

        internal void ResetDiagnostics()
        {
            m_RebuildCount = 0;
            m_PatchCount = 0;
            m_ResidentAddedCount = 0;
            m_ResidentRemovedCount = 0;
            m_ResidentRebindCount = 0;
            m_DirtyResidentCount = 0;
            m_TransformUpdateCount = 0;
            m_BoundsUpdateCount = 0;
            m_MaterialUpdateCount = 0;
            m_VisibilityUpdateCount = 0;
            m_GpuUploadResidentCount = 0;
            m_FullGpuUploadCount = 0;
            m_CommitCount = 0;
            m_DependencyLookupMissCount = 0;
        }

        /// <summary>
        /// Editorテスト間で残った空きslot/pageを破棄し、初期状態へ戻します。
        /// 実行時のLifecycleでは使用せず、テストが別SceneのResident履歴に依存
        /// しないようにするための専用フックです。
        /// </summary>
        internal void ResetForTests()
        {
            if (m_RegistrationActive)
            {
                throw new InvalidOperationException(
                    "Resident state cannot be reset while a registration transaction is active.");
            }

            m_Slots.Clear();
            m_Slots.Add(default);
            m_FreeSlots.Clear();
            m_CommittedSlots.Clear();
            m_ProvisionalSlots.Clear();
            m_ProvisionalReplacements.Clear();
            m_SeenEntities.Clear();
            m_ProvisionalSlotList.Clear();
            m_RemovedEntities.Clear();
            m_DirtySlots.Clear();
            m_LiveCount = 0;
            m_PendingDirtyResidentCount = 0;
            m_StructuralVersion = 1UL;
            m_TransformVersion = 1UL;
            m_BoundsVersion = 1UL;
            m_MaterialVersion = 1UL;
            m_BatchLayoutVersion = 1UL;
            m_VisibilityVersion = 1UL;
            m_GpuUploadVersion = 1UL;
            m_ReservedGpuCapacity = m_PageSize;
            ResetDiagnostics();
        }

        private int AllocateSlot(ulong entityId, bool isCommitted)
        {
            int slot;
            SlotState state;
            if (m_FreeSlots.Count > 0)
            {
                slot = m_FreeSlots.Pop();
                state = m_Slots[slot];
                state.Generation = NextGeneration(state.Generation);
            }
            else
            {
                slot = m_Slots.Count;
                state = new SlotState { Generation = 1U };
                m_Slots.Add(default);
            }

            state.EntityId = entityId;
            state.DirtyFlags = RadialSceneResidentDirtyFlags.None;
            state.IsCommitted = isCommitted;
            m_Slots[slot] = state;
            return slot;
        }

        private void ReleaseSlot(int slot)
        {
            SlotState state = m_Slots[slot];
            if (state.DirtyFlags != RadialSceneResidentDirtyFlags.None)
            {
                m_PendingDirtyResidentCount--;
            }

            state.EntityId = 0UL;
            state.DirtyFlags = RadialSceneResidentDirtyFlags.None;
            state.IsCommitted = false;
            m_Slots[slot] = state;
            m_FreeSlots.Push(slot);
        }

        private RadialSceneResidentHandle GetHandle(int slot)
        {
            SlotState state = m_Slots[slot];
            return new RadialSceneResidentHandle(slot, state.Generation);
        }

        private bool TryValidateCommittedHandle(
            RadialSceneResidentHandle handle,
            out SlotState state)
        {
            state = default;
            if (!handle.IsValid || handle.Slot >= m_Slots.Count)
            {
                return false;
            }

            state = m_Slots[handle.Slot];
            return state.IsCommitted && state.EntityId != 0UL &&
                state.Generation == handle.Generation;
        }

        private void EndRegistration()
        {
            m_RegistrationActive = false;
            m_SeenEntities.Clear();
            m_ProvisionalSlots.Clear();
            m_ProvisionalReplacements.Clear();
            m_ProvisionalSlotList.Clear();
            m_RemovedEntities.Clear();
        }

        private void RequireRegistration()
        {
            if (!m_RegistrationActive)
            {
                throw new InvalidOperationException("No resident registration transaction is active.");
            }
        }

        private void RequireNoRegistration()
        {
            if (m_RegistrationActive)
            {
                throw new InvalidOperationException("Complete or roll back the resident registration transaction first.");
            }
        }

        private static void ValidateEntityId(ulong entityId)
        {
            if (entityId == 0UL)
            {
                throw new ArgumentOutOfRangeException(nameof(entityId));
            }
        }

        private static int RoundUpToPage(int value, int pageSize) =>
            ((value + pageSize - 1) / pageSize) * pageSize;

        /// <summary>
        /// dirty residentを決定的なslot順へ並べます。
        /// <see cref="List{T}.Sort()"/>はIL2CPP Playerで既定Comparerを毎回確保するため、
        /// 毎フレーム変更されるSceneでもmanaged allocationを発生させないheap sortを使います。
        /// </summary>
        private static void SortSlotsAscendingWithoutAllocation(List<int> slots)
        {
            int count = slots.Count;
            for (int root = (count >> 1) - 1; root >= 0; root--)
            {
                SiftDownMaxHeap(slots, root, count);
            }

            for (int endExclusive = count - 1; endExclusive > 0; endExclusive--)
            {
                int first = slots[0];
                slots[0] = slots[endExclusive];
                slots[endExclusive] = first;
                SiftDownMaxHeap(slots, 0, endExclusive);
            }
        }

        private static void SiftDownMaxHeap(
            List<int> slots,
            int root,
            int endExclusive)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= endExclusive)
                {
                    return;
                }

                int right = child + 1;
                if (right < endExclusive && slots[right] > slots[child])
                {
                    child = right;
                }

                if (slots[root] >= slots[child])
                {
                    return;
                }

                int value = slots[root];
                slots[root] = slots[child];
                slots[child] = value;
                root = child;
            }
        }

        private static uint NextGeneration(uint generation) =>
            generation == uint.MaxValue ? 1U : generation + 1U;
    }
}
