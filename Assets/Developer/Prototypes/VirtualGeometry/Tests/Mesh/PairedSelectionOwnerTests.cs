using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests
{
    public sealed class PairedSelectionOwnerTests
    {
        private static VirtualGeometrySelectionIdentity Key(int changed = -1, long amount = 1)
        {
            var v = new long[] { -42, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
            if (changed >= 0) { v[changed] += amount; }
            return new VirtualGeometrySelectionIdentity(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10]);
        }

        private static VirtualGeometryPairedSelectionContext Selected(VirtualGeometryPairedSelectionOwner owner,
            VirtualGeometrySelectionIdentity key)
        {
            Assert.That(owner.TryPublish(key), Is.True);
            Assert.That(owner.TryGetOrCreate(key, out var context), Is.True);
            Assert.That(context.TryConfigure(key, 100, 8, false), Is.True);
            Assert.That(context.TryValidate(key), Is.True);
            Assert.That(context.TryFreeze(key), Is.True);
            Assert.That(context.TryBeginSelection(key), Is.True);
            Assert.That(context.TryCompleteSelection(key), Is.True);
            return context;
        }

        [Test]
        public void RepeatedKeyWithinOneOwnerReturnsSameRealContextAndCannotRepeatSelection()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var first = Selected(owner, Key());
            Assert.That(owner.TryGetOrCreate(Key(), out var second), Is.True);
            Assert.That(second, Is.SameAs(first));
            Assert.That(second.TryBeginSelection(Key()), Is.False);
            Assert.That(owner.TryConsume(Key(), 100), Is.True);
        }

        [TestCase(3)] [TestCase(4)] [TestCase(6)] [TestCase(8)] [TestCase(10)]
        public void AuthoritativeGenerationAdvanceClosesOldContextAndRejectsDelayedRequests(int dimension)
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var old = Selected(owner, Key());
            Assert.That(owner.TryPublish(Key(dimension)), Is.True);
            Assert.That(old.State, Is.EqualTo(VirtualGeometrySelectionState.Closed));
            Assert.That(old.TryConsume(Key(), 100), Is.False);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.False);
            Assert.That(owner.TryConsume(Key(), 100), Is.False);
            Assert.That(owner.TryPublish(Key()), Is.False);
            Assert.That(owner.TryGetOrCreate(Key(dimension), out var current), Is.True);
            Assert.That(current, Is.Not.SameAs(old));
            Assert.That(current.State, Is.EqualTo(VirtualGeometrySelectionState.Collecting));
        }

        [Test]
        public void OlderMixedPublishDoesNotPartiallyAdvanceOtherGenerationDomains()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var first = Selected(owner, Key(6));
            Assert.That(owner.TryPublish(Key(8)), Is.False); // New pool but stale source.
            Assert.That(owner.TryGetOrCreate(Key(6), out var after), Is.True);
            Assert.That(after, Is.SameAs(first));
            Assert.That(owner.TryConsume(Key(6), 100), Is.True);
        }

        [Test]
        public void EndGraphRevokesRealContextsAndEveryPreviouslyIssuedResourceTicket()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out var context), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 55, out var ticket), Is.True);
            Assert.That(owner.TryResolveResource(Key(), ticket, out long resource), Is.True);
            Assert.That(resource, Is.EqualTo(55));
            Assert.That(owner.TryEndGraph(4), Is.False);
            Assert.That(owner.TryEndGraph(3), Is.True);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Closed));
            Assert.That(owner.TryResolveResource(Key(), ticket, out resource), Is.False);
            Assert.That(resource, Is.Zero);
            Assert.That(owner.TryPublish(Key()), Is.False);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.False);
            Assert.That(owner.TryRegisterResource(Key(), 56, out _), Is.False);
            Assert.That(owner.TryEndGraph(3), Is.False);
        }

        [Test]
        public void FreezePreventsNewResourceRegistrationWithoutChangingExistingTicket()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out var context), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 55, out var ticket), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 55, out var duplicate), Is.True);
            Assert.That(duplicate, Is.SameAs(ticket));
            Assert.That(context.TryConfigure(Key(), 100, 8, false), Is.True);
            Assert.That(context.TryValidate(Key()), Is.True);
            Assert.That(context.TryFreeze(Key()), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 56, out var rejected), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Frozen));
            Assert.That(owner.TryResolveResource(Key(), ticket, out long resource), Is.True);
            Assert.That(resource, Is.EqualTo(55));
        }

        [Test]
        public void DifferentCameraAndSequenceHaveDistinctContextsWithoutClosingCurrentGeneration()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var original = Selected(owner, Key());
            var camera = Selected(owner, Key(0));
            var sequence = Selected(owner, Key(1));
            Assert.That(camera, Is.Not.SameAs(original));
            Assert.That(sequence, Is.Not.SameAs(original));
            Assert.That(owner.TryConsume(Key(), 100), Is.True);
            Assert.That(owner.TryConsume(Key(0), 100), Is.True);
            Assert.That(owner.TryConsume(Key(1), 100), Is.True);
        }

        [Test]
        public void ResourceTicketsCannotCrossContextOwnerOrGeneration()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 55, out var ticket), Is.True);
            Assert.That(owner.TryPublish(Key(1)), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(1), out _), Is.True);
            Assert.That(owner.TryResolveResource(Key(1), ticket, out _), Is.False);
            var other = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(other.TryPublish(Key()), Is.True);
            Assert.That(other.TryGetOrCreate(Key(), out _), Is.True);
            Assert.That(other.TryResolveResource(Key(), ticket, out _), Is.False);
            Assert.That(owner.TryPublish(Key(10)), Is.True);
            Assert.That(owner.TryResolveResource(Key(), ticket, out _), Is.False);
        }

        [Test]
        public void FaultedContextCannotBeRecreatedWithSameKeyToBypassSelectionReservation()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var context = Selected(owner, Key());
            Assert.That(context.TryFault(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out var replacement), Is.False);
            Assert.That(replacement, Is.Null);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.False);
        }

        [Test]
        public void UnpublishedWrongGraphAndInvalidRequestsCannotCreateContext()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.False);
            Assert.That(owner.TryPublish(default), Is.False);
            Assert.That(owner.TryPublish(Key(2)), Is.False);
            Assert.That(owner.TryGetOrCreate(Key(2), out _), Is.False);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(), out _), Is.True);
            Assert.That(owner.TryRegisterResource(Key(), 0, out _), Is.False);
        }

        [Test]
        public void ConsumerConflictThroughOwnerFaultsActualContextButStaleKeyDoesNot()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            var context = Selected(owner, Key());
            Assert.That(owner.TryConsume(Key(10), 101), Is.False);
            Assert.That(owner.TryConsume(Key(), 100), Is.True);
            Assert.That(owner.TryConsume(Key(), 101), Is.False);
            Assert.That(context.State, Is.EqualTo(VirtualGeometrySelectionState.Faulted));
            Assert.That(owner.TryConsume(Key(), 100), Is.False);
        }

        [Test]
        public void KnownGenerationDomainsDoNotAuthorizeUnpublishedSequenceOrIdentityCombination()
        {
            var owner = new VirtualGeometryPairedSelectionOwner(3);
            Assert.That(owner.TryPublish(Key()), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(1), out _), Is.False); // Same domains, unpublished sequence.
            Assert.That(owner.TryPublish(Key(0)), Is.True);
            Assert.That(owner.TryPublish(Key(9)), Is.True);
            var combination = new VirtualGeometrySelectionIdentity(-41, 2, 3, 4, 5, 6, 7, 8, 9, 11, 11);
            Assert.That(owner.TryGetOrCreate(combination, out _), Is.False); // Each domain is known, tuple is not.
            Assert.That(owner.TryPublish(combination), Is.True);
            Assert.That(owner.TryGetOrCreate(combination, out _), Is.True);
            Assert.That(owner.TryPublish(Key(1)), Is.True);
            Assert.That(owner.TryGetOrCreate(Key(1), out _), Is.True);
        }
    }
}
