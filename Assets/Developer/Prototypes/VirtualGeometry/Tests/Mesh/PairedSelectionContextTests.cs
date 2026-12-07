using System;
using System.Collections.Generic;
using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests
{
    public sealed class PairedSelectionContextTests
    {
        private static VirtualGeometrySelectionIdentity Key(int changed = -1)
        {
            var values = new long[] { -42, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
            if (changed >= 0) { values[changed] += 100; }
            return new VirtualGeometrySelectionIdentity(values[0], values[1], values[2], values[3], values[4],
                values[5], values[6], values[7], values[8], values[9], values[10]);
        }

        private static VirtualGeometryPairedSelectionContext Frozen()
        {
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryValidate(Key()), Is.True);
            Assert.That(context.TryFreeze(Key()), Is.True);
            return context;
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)]
        [TestCase(6)] [TestCase(7)] [TestCase(8)] [TestCase(9)] [TestCase(10)]
        public void EveryIdentityDimensionSeparatesContextsAndRejectsStaleOperations(int dimension)
        {
            var keys = new HashSet<VirtualGeometrySelectionIdentity> { Key(), Key(dimension) };
            Assert.That(keys.Count, Is.EqualTo(2));
            var context = Frozen();
            Assert.That(context.TryConfigure(Key(dimension), 101, 16, true), Is.False);
            Assert.That(context.TryBeginSelection(Key(dimension)), Is.False);
            Assert.That(context.TryFault(Key(dimension)), Is.False);
            Assert.That(context.TryClose(Key(dimension)), Is.False);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Frozen));
            Assert.That(context.TryBeginSelection(Key()), Is.True);
            Assert.That(context.TryCompleteSelection(Key(dimension)), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
            Assert.That(context.TryCompleteSelection(Key()), Is.True);
            Assert.That(context.TryConsume(Key(dimension), 100), Is.False);
            Assert.That(context.TryCompleteDraws(Key(dimension)), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.True);
        }

        [Test]
        public void FreezePreservesSnapshotAndBothConsumersShareOneSelection()
        {
            var context = Frozen();
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.False);
            Assert.That(context.BindingToken, Is.EqualTo(100));
            Assert.That(context.Capacity, Is.EqualTo(8));
            Assert.That(context.Debug, Is.False);
            Assert.That(context.TryCompleteSelection(Key()), Is.False);
            Assert.That(context.TryCompleteDraws(Key()), Is.False);
            Assert.That(context.TryBeginSelection(Key()), Is.True);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryCompleteSelection(Key()), Is.True);
            Assert.That(context.TryCompleteSelection(Key()), Is.False);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.True); // Depth/Normals consumer.
            Assert.That(context.TryConsume(Key(), 100), Is.True); // Forward consumer.
            Assert.That(context.TryCompleteDraws(Key()), Is.True);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryClose(Key()), Is.True);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
            Assert.That(context.TryClose(Key()), Is.False);
        }

        [Test]
        public void PartialRecordingFailureCannotRetryOrExposeSelection()
        {
            var context = Frozen();
            Assert.That(context.TryBeginSelection(Key()), Is.True);
            Assert.That(context.TryFault(Key()), Is.True);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryCompleteSelection(Key()), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
            Assert.That(context.TryFault(Key()), Is.False);
            Assert.That(context.TryClose(Key()), Is.True);
            Assert.That(context.TryFault(Key()), Is.False);
        }

        [Test]
        public void CollectionRequiresConfigurationAndValidationBeforeFreeze()
        {
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryFreeze(Key()), Is.False);
            Assert.That(context.TryValidate(Key()), Is.False);
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryValidate(Key()), Is.True);
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.False);
            Assert.That(context.TryValidate(Key()), Is.False);
            Assert.That(context.TryFreeze(Key()), Is.True);
            Assert.That(context.BindingToken, Is.EqualTo(100));
            Assert.That(context.Capacity, Is.EqualTo(8));
            Assert.That(context.Debug, Is.False);
        }

        [TestCase(0, 8)] [TestCase(-1, 8)] [TestCase(100, 0)] [TestCase(100, -1)]
        public void InvalidCurrentConfigurationCannotAdvancePreviousBinding(int token, int capacity)
        {
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryConfigure(Key(), token, capacity, false), Is.False);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Faulted));
            Assert.That(context.TryValidate(Key()), Is.False);
            Assert.That(context.TryFreeze(Key()), Is.False);
            Assert.That(context.TryConfigure(Key(), 200, 16, false), Is.False);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
            Assert.That(context.TryClose(Key()), Is.True);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
        public void CurrentIdentityConflictStopsAllNonterminalValidatedPhases(int phase)
        {
            // Binding, capacity, debug conflicts and invalid input all revoke old consumers.
            for (int conflict = 0; conflict < 4; conflict++)
            {
                var context = new VirtualGeometryPairedSelectionContext(Key());
                Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
                Assert.That(context.TryValidate(Key()), Is.True);
                if (phase >= 1) { Assert.That(context.TryFreeze(Key()), Is.True); }
                if (phase >= 2) { Assert.That(context.TryBeginSelection(Key()), Is.True); }
                if (phase >= 3) { Assert.That(context.TryCompleteSelection(Key()), Is.True); }
                if (phase >= 4) { Assert.That(context.TryCompleteDraws(Key()), Is.True); }
                Assert.That(context.TryConfigure(Key(), conflict == 0 ? 101 : conflict == 3 ? 0 : 100,
                    conflict == 1 ? 16 : 8, conflict == 2), Is.False);
                Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Faulted));
                Assert.That(context.TryConsume(Key(), 100), Is.False);
                Assert.That(context.TryValidate(Key()), Is.False);
                Assert.That(context.TryFreeze(Key()), Is.False);
                Assert.That(context.TryBeginSelection(Key()), Is.False);
                Assert.That(context.TryCompleteSelection(Key()), Is.False);
                Assert.That(context.TryCompleteDraws(Key()), Is.False);
                Assert.That(context.TryClose(Key()), Is.True);
            }
        }

        [Test]
        public void StaleInvalidConfigurationDoesNotPoisonCurrentCollectionOrConsumers()
        {
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryConfigure(Key(10), 0, 0, true), Is.False);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Collecting));
            Assert.That(context.TryValidate(Key()), Is.True);
            Assert.That(context.TryFreeze(Key()), Is.True);
            Assert.That(context.TryBeginSelection(Key()), Is.True);
            Assert.That(context.TryCompleteSelection(Key()), Is.True);
            Assert.That(context.TryConfigure(Key(10), 0, 0, true), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.True);
        }

        [Test]
        public void InvalidIdentityAndClosedContextCannotBeUsed()
        {
            Assert.Throws<ArgumentException>(() => new VirtualGeometryPairedSelectionContext(default));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualGeometrySelectionIdentity(1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1));
            Assert.That(Key().Equals(Key()), Is.True);
            Assert.That(Key().GetHashCode(), Is.EqualTo(Key().GetHashCode()));
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryClose(Key()), Is.True);
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.False);
            Assert.That(context.TryValidate(Key()), Is.False);
            Assert.That(context.TryFreeze(Key()), Is.False);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryCompleteSelection(Key()), Is.False);
            Assert.That(context.TryCompleteDraws(Key()), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void FirstValidConfigurationCannotBeReplacedWhileCollecting(int conflict)
        {
            var context = new VirtualGeometryPairedSelectionContext(Key());
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryConfigure(Key(), conflict == 0 ? 101 : 100,
                conflict == 1 ? 16 : 8, conflict == 2), Is.False);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Faulted));
            Assert.That(context.BindingToken, Is.EqualTo(100));
            Assert.That(context.Capacity, Is.EqualTo(8));
            Assert.That(context.Debug, Is.False);
            Assert.That(context.TryValidate(Key()), Is.False);
            Assert.That(context.TryFreeze(Key()), Is.False);
            Assert.That(context.TryBeginSelection(Key()), Is.False);
            Assert.That(context.TryConsume(Key(), 100), Is.False);
        }

        [TestCase(false)] [TestCase(true)]
        public void ConsumerBindingConflictRevokesOldBindingForEveryLaterConsumer(bool drawsCompleted)
        {
            foreach (int wrongBinding in new[] { 0, 101 })
            {
                var context = Frozen();
                Assert.That(context.TryBeginSelection(Key()), Is.True);
                Assert.That(context.TryCompleteSelection(Key()), Is.True);
                if (drawsCompleted) { Assert.That(context.TryCompleteDraws(Key()), Is.True); }
                Assert.That(context.TryConsume(Key(10), wrongBinding), Is.False);
                Assert.That(context.TryConsume(Key(), 100), Is.True);
                Assert.That(context.TryConsume(Key(), wrongBinding), Is.False);
                Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Faulted));
                Assert.That(context.TryConsume(Key(), 100), Is.False);
                Assert.That(context.TryCompleteDraws(Key()), Is.False);
                Assert.That(context.TryClose(Key()), Is.True);
            }
        }
    }
}
