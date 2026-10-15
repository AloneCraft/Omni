using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.BatchRendering.Tests
{
    public sealed class RadialSceneResidentStateIndexTests
    {
        [Test]
        public void Registration_SameEntityAcrossTransactions_PreservesStableHandle()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);

            index.BeginRegistration();
            RadialSceneResidentHandle first = index.Acquire(101UL);
            index.CommitRegistration();
            RadialSceneResidentDiagnostics afterFirst = index.Diagnostics;

            index.BeginRegistration();
            RadialSceneResidentHandle second = index.Acquire(101UL);
            index.CommitRegistration();

            Assert.That(second, Is.EqualTo(first));
            Assert.That(index.LiveCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.ResidentAddedCount,
                Is.EqualTo(afterFirst.ResidentAddedCount));
            Assert.That(index.Diagnostics.ResidentRemovedCount, Is.Zero);
        }

        [Test]
        public void Registration_RemovedSlotIsReusedWithNewGeneration()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);
            index.BeginRegistration();
            RadialSceneResidentHandle removed = index.Acquire(101UL);
            RadialSceneResidentHandle survivor = index.Acquire(202UL);
            index.CommitRegistration();

            index.BeginRegistration();
            RadialSceneResidentHandle survivorAfterRemoval = index.Acquire(202UL);
            index.CommitRegistration();
            index.BeginRegistration();
            RadialSceneResidentHandle replacement = index.Acquire(303UL);
            index.Acquire(202UL);
            index.CommitRegistration();

            Assert.That(survivorAfterRemoval, Is.EqualTo(survivor));
            Assert.That(replacement.Slot, Is.EqualTo(removed.Slot));
            Assert.That(replacement.Generation, Is.Not.EqualTo(removed.Generation));
            Assert.That(index.Diagnostics.ResidentAddedCount, Is.EqualTo(3));
            Assert.That(index.Diagnostics.ResidentRemovedCount, Is.EqualTo(1));
        }

        [Test]
        public void Registration_RollbackDoesNotRemoveExistingOrPublishProvisionalEntity()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);
            index.BeginRegistration();
            RadialSceneResidentHandle stable = index.Acquire(101UL);
            index.CommitRegistration();
            RadialSceneResidentDiagnostics baseline = index.Diagnostics;

            index.BeginRegistration();
            Assert.That(index.Acquire(101UL), Is.EqualTo(stable));
            RadialSceneResidentHandle provisional = index.Acquire(202UL);
            index.RollbackRegistration();

            Assert.That(index.TryGetHandle(101UL, out RadialSceneResidentHandle current), Is.True);
            Assert.That(current, Is.EqualTo(stable));
            Assert.That(index.TryGetHandle(202UL, out _), Is.False);
            Assert.That(index.LiveCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.ResidentAddedCount,
                Is.EqualTo(baseline.ResidentAddedCount));
            Assert.That(index.Diagnostics.ResidentRemovedCount,
                Is.EqualTo(baseline.ResidentRemovedCount));

            index.BeginRegistration();
            RadialSceneResidentHandle committed = index.Acquire(202UL);
            index.Acquire(101UL);
            index.CommitRegistration();
            Assert.That(committed.Slot, Is.EqualTo(provisional.Slot));
            Assert.That(committed.Generation, Is.Not.EqualTo(provisional.Generation));
        }

        /// <summary>削除予定slotを同じtransactionの追加へ再利用し、世代だけを進めます。</summary>
        [Test]
        public void Registration_ReplacementCommitReusesSlotWithNewGeneration()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 2);
            index.BeginRegistration();
            RadialSceneResidentHandle previous = index.Acquire(101UL);
            index.CommitRegistration();
            index.ResetDiagnostics();
            int capacityBefore = index.RequiredGpuCapacity;

            index.BeginRegistration();
            RadialSceneResidentHandle replacement =
                index.AcquireReplacement(previous, 202UL);
            index.CommitRegistration();

            Assert.That(replacement.Slot, Is.EqualTo(previous.Slot));
            Assert.That(
                replacement.Generation,
                Is.Not.EqualTo(previous.Generation));
            Assert.That(index.RequiredGpuCapacity, Is.EqualTo(capacityBefore));
            Assert.That(index.TryGetHandle(101UL, out _), Is.False);
            Assert.That(
                index.TryGetHandle(
                    202UL,
                    out RadialSceneResidentHandle current),
                Is.True);
            Assert.That(current, Is.EqualTo(replacement));
            Assert.That(index.LiveCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.ResidentAddedCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.ResidentRemovedCount, Is.EqualTo(1));
        }

        /// <summary>置換transactionを破棄しても旧entity・Handle・診断値を変更しません。</summary>
        [Test]
        public void Registration_ReplacementRollbackPreservesPreviousHandle()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 2);
            index.BeginRegistration();
            RadialSceneResidentHandle previous = index.Acquire(101UL);
            index.CommitRegistration();
            index.ResetDiagnostics();

            index.BeginRegistration();
            RadialSceneResidentHandle provisional =
                index.AcquireReplacement(previous, 202UL);
            index.RollbackRegistration();

            Assert.That(provisional.Slot, Is.EqualTo(previous.Slot));
            Assert.That(
                provisional.Generation,
                Is.Not.EqualTo(previous.Generation));
            Assert.That(
                index.TryGetHandle(
                    101UL,
                    out RadialSceneResidentHandle current),
                Is.True);
            Assert.That(current, Is.EqualTo(previous));
            Assert.That(index.TryGetHandle(202UL, out _), Is.False);
            Assert.That(index.LiveCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.ResidentAddedCount, Is.Zero);
            Assert.That(index.Diagnostics.ResidentRemovedCount, Is.Zero);
        }

        [Test]
        public void DirtyFlags_MultipleNotificationsCoalesceToOneResidentCommit()
        {
            var index = CreateSingleResident(out RadialSceneResidentHandle handle);
            var records = new List<RadialSceneResidentDirtyRecord>();
            RadialSceneResidentVersionSnapshot before = index.Versions;

            Assert.That(index.MarkDirty(
                handle,
                RadialSceneResidentDirtyFlags.Transform |
                RadialSceneResidentDirtyFlags.Bounds), Is.True);
            Assert.That(index.MarkDirty(
                handle,
                RadialSceneResidentDirtyFlags.Basis |
                RadialSceneResidentDirtyFlags.Bounds), Is.True);
            int count = index.DrainDirty(records);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(records, Has.Count.EqualTo(1));
            Assert.That(records[0].Handle, Is.EqualTo(handle));
            Assert.That(records[0].Flags, Is.EqualTo(
                RadialSceneResidentDirtyFlags.Transform |
                RadialSceneResidentDirtyFlags.Basis |
                RadialSceneResidentDirtyFlags.Bounds));
            Assert.That(index.Versions.TransformVersion,
                Is.EqualTo(before.TransformVersion + 1UL));
            Assert.That(index.Versions.BoundsVersion,
                Is.EqualTo(before.BoundsVersion + 1UL));
            Assert.That(index.Versions.MaterialVersion, Is.EqualTo(before.MaterialVersion));
            Assert.That(index.Diagnostics.CommitCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.DirtyResidentCount, Is.EqualTo(1));
        }

        [Test]
        public void DirtyFlags_UnrelatedResidentIsNotReturnedOrVersioned()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);
            index.BeginRegistration();
            RadialSceneResidentHandle changed = index.Acquire(101UL);
            RadialSceneResidentHandle unchanged = index.Acquire(202UL);
            index.CommitRegistration();
            var records = new List<RadialSceneResidentDirtyRecord>();

            index.MarkDirty(changed, RadialSceneResidentDirtyFlags.Material |
                RadialSceneResidentDirtyFlags.BatchBinding);
            index.DrainDirty(records);

            Assert.That(records, Has.Count.EqualTo(1));
            Assert.That(records[0].Handle, Is.EqualTo(changed));
            Assert.That(records[0].Handle, Is.Not.EqualTo(unchanged));
            Assert.That(index.Diagnostics.MaterialUpdateCount, Is.EqualTo(1));
            Assert.That(index.Diagnostics.TransformUpdateCount, Is.Zero);
            Assert.That(index.Versions.MaterialVersion, Is.EqualTo(2UL));
            Assert.That(index.Versions.BatchLayoutVersion, Is.EqualTo(2UL));
        }

        [Test]
        public void DirtyFlags_StaleHandleCannotDirtyReusedSlot()
        {
            var index = CreateSingleResident(out RadialSceneResidentHandle stale);
            Assert.That(index.Release(stale), Is.True);
            RadialSceneResidentHandle replacement = index.AcquireForPatch(202UL);

            Assert.That(replacement.Slot, Is.EqualTo(stale.Slot));
            Assert.That(replacement.Generation, Is.Not.EqualTo(stale.Generation));
            Assert.That(index.MarkDirty(stale, RadialSceneResidentDirtyFlags.All), Is.False);
            Assert.That(index.PendingDirtyResidentCount, Is.Zero);
        }

        [Test]
        public void DirtyFlags_RepeatedDrainIsSortedAndAllocatesNoManagedMemory()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);
            index.BeginRegistration();
            var handles = new RadialSceneResidentHandle[4];
            for (int i = 0; i < handles.Length; i++)
            {
                handles[i] = index.Acquire((ulong)(i + 1));
            }
            index.CommitRegistration();
            var records = new List<RadialSceneResidentDirtyRecord>(handles.Length);

            // JITとList容量確保を計測区間から除外します。
            MarkDirtyOutOfOrderAndDrain(index, handles, records);
            using var recorder = RadialSceneBatchCoreTests.StartCalibratedAllocationRecorder();
            for (int iteration = 0; iteration < 1000; iteration++)
            {
                MarkDirtyOutOfOrderAndDrain(index, handles, records);
            }
            recorder.Stop();

            Assert.That(RadialSceneBatchCoreTests.GetAllocationCount(recorder), Is.Zero);
            Assert.That(records, Has.Count.EqualTo(handles.Length));
            for (int i = 0; i < records.Count; i++)
            {
                Assert.That(records[i].Handle.Slot, Is.EqualTo(i + 1));
            }
        }

        [Test]
        public void Diagnostics_SeparatesRebuildRebindAndGpuUploadCounters()
        {
            var index = CreateSingleResident(out _);
            RadialSceneResidentVersionSnapshot before = index.Versions;

            index.RecordRebuild();
            index.RecordRebind(2);
            index.RecordGpuUpload(1, fullUpload: false);
            index.RecordGpuUpload(8, fullUpload: true);

            RadialSceneResidentDiagnostics diagnostics = index.Diagnostics;
            Assert.That(diagnostics.RebuildCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentRebindCount, Is.EqualTo(2));
            Assert.That(diagnostics.GpuUploadResidentCount, Is.EqualTo(9));
            Assert.That(diagnostics.FullGpuUploadCount, Is.EqualTo(1));
            Assert.That(index.Versions.GpuUploadVersion,
                Is.EqualTo(before.GpuUploadVersion + 2UL));
        }

        [Test]
        public void Capacity_UsesFixedPagesWithoutChangingLiveHandles()
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 4);
            index.BeginRegistration();
            RadialSceneResidentHandle first = index.Acquire(1UL);
            index.Acquire(2UL);
            index.Acquire(3UL);
            index.CommitRegistration();

            Assert.That(index.RequiredGpuCapacity, Is.EqualTo(4));
            RadialSceneResidentHandle fourth = index.AcquireForPatch(4UL);
            Assert.That(index.RequiredGpuCapacity, Is.EqualTo(8));
            Assert.That(index.TryGetHandle(1UL, out RadialSceneResidentHandle current), Is.True);
            Assert.That(current, Is.EqualTo(first));
            Assert.That(fourth.Slot, Is.EqualTo(4));
        }

        private static RadialSceneResidentStateIndex CreateSingleResident(
            out RadialSceneResidentHandle handle)
        {
            var index = new RadialSceneResidentStateIndex(pageSize: 8);
            index.BeginRegistration();
            handle = index.Acquire(101UL);
            index.CommitRegistration();
            index.ResetDiagnostics();
            return index;
        }

        private static void MarkDirtyOutOfOrderAndDrain(
            RadialSceneResidentStateIndex index,
            RadialSceneResidentHandle[] handles,
            List<RadialSceneResidentDirtyRecord> records)
        {
            index.MarkDirty(handles[3], RadialSceneResidentDirtyFlags.Transform);
            index.MarkDirty(handles[1], RadialSceneResidentDirtyFlags.Bounds);
            index.MarkDirty(handles[2], RadialSceneResidentDirtyFlags.Visibility);
            index.MarkDirty(handles[0], RadialSceneResidentDirtyFlags.Material);
            index.DrainDirty(records);
        }
    }
}
