using System;

namespace VirtualizedGeometry
{
    // CPU identity only. Token/epoch issuance belongs to the future URP/lifetime adapter.
    internal readonly struct VirtualGeometrySelectionIdentity : IEquatable<VirtualGeometrySelectionIdentity>
    {
        public readonly long Camera, Sequence, Graph, ViewEpoch, SceneEpoch;
        public readonly long Source, SourceEpoch, Pool, PoolGeneration, Page, PageGeneration;

        public VirtualGeometrySelectionIdentity(long camera, long sequence, long graph, long viewEpoch,
            long sceneEpoch, long source, long sourceEpoch, long pool, long poolGeneration, long page, long pageGeneration)
        {
            // Unity instance/entity IDs can be negative; generation and sequence tokens cannot be zero.
            if (camera == 0 || sequence <= 0 || graph <= 0 || viewEpoch <= 0 || sceneEpoch <= 0 ||
                source <= 0 || sourceEpoch <= 0 || pool <= 0 || poolGeneration <= 0 || page <= 0 || pageGeneration <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sequence), "Identity requires a camera and positive owner-issued tokens.");
            }
            Camera = camera; Sequence = sequence; Graph = graph; ViewEpoch = viewEpoch; SceneEpoch = sceneEpoch;
            Source = source; SourceEpoch = sourceEpoch; Pool = pool; PoolGeneration = poolGeneration;
            Page = page; PageGeneration = pageGeneration;
        }

        public bool IsValid => Camera != 0 && Sequence > 0 && Graph > 0 && ViewEpoch > 0 && SceneEpoch > 0 &&
            Source > 0 && SourceEpoch > 0 && Pool > 0 && PoolGeneration > 0 && Page > 0 && PageGeneration > 0;
        public bool Equals(VirtualGeometrySelectionIdentity other) =>
            Camera == other.Camera && Sequence == other.Sequence && Graph == other.Graph && ViewEpoch == other.ViewEpoch &&
            SceneEpoch == other.SceneEpoch && Source == other.Source && SourceEpoch == other.SourceEpoch &&
            Pool == other.Pool && PoolGeneration == other.PoolGeneration && Page == other.Page && PageGeneration == other.PageGeneration;
        public override bool Equals(object obj) => obj is VirtualGeometrySelectionIdentity other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Camera.GetHashCode();
                hash = hash * 31 + Sequence.GetHashCode(); hash = hash * 31 + Graph.GetHashCode();
                hash = hash * 31 + ViewEpoch.GetHashCode(); hash = hash * 31 + SceneEpoch.GetHashCode();
                hash = hash * 31 + Source.GetHashCode(); hash = hash * 31 + SourceEpoch.GetHashCode();
                hash = hash * 31 + Pool.GetHashCode(); hash = hash * 31 + PoolGeneration.GetHashCode();
                hash = hash * 31 + Page.GetHashCode(); return hash * 31 + PageGeneration.GetHashCode();
            }
        }
    }

    internal enum VirtualGeometrySelectionState
    {
        Collecting, Validated, Frozen, SelectionRecording, SelectionRecorded, DrawsRecorded, Faulted, Closed
    }

    // No buffers, handles, callbacks, Unity objects, or opt-in registration. Single recording-thread owner.
    internal sealed class VirtualGeometryPairedSelectionContext
    {
        public VirtualGeometrySelectionIdentity Identity { get; }
        public VirtualGeometrySelectionState State { get; private set; }
        public long BindingToken { get; private set; }
        public int Capacity { get; private set; }
        public bool Debug { get; private set; }

        public VirtualGeometryPairedSelectionContext(VirtualGeometrySelectionIdentity identity)
        {
            if (!identity.IsValid) { throw new ArgumentException("Default identity is unavailable.", nameof(identity)); }
            Identity = identity;
            State = VirtualGeometrySelectionState.Collecting;
        }

        // BindingToken identifies the entire immutable pose/light/material/pass snapshot, not just a frame number.
        public bool TryConfigure(VirtualGeometrySelectionIdentity current, long bindingToken, int capacity, bool debug)
        {
            // Delayed requests from another generation must not poison this context.
            if (!Matches(current) || State == VirtualGeometrySelectionState.Faulted || State == VirtualGeometrySelectionState.Closed)
            { return false; }
            // A current-owner invalid request revokes previous configuration in every live phase.
            if (bindingToken <= 0 || capacity <= 0)
            { State = VirtualGeometrySelectionState.Faulted; return false; }
            // The first valid snapshot is immutable even before validation/freeze.
            if (BindingToken != 0 && (BindingToken != bindingToken || Capacity != capacity || Debug != debug))
            { State = VirtualGeometrySelectionState.Faulted; return false; }
            if (State != VirtualGeometrySelectionState.Collecting) { return false; }
            BindingToken = bindingToken; Capacity = capacity; Debug = debug;
            return true;
        }

        public bool TryValidate(VirtualGeometrySelectionIdentity current)
        {
            if (!Matches(current) || State != VirtualGeometrySelectionState.Collecting || BindingToken == 0) { return false; }
            State = VirtualGeometrySelectionState.Validated;
            return true;
        }

        public bool TryFreeze(VirtualGeometrySelectionIdentity current) =>
            Transition(current, VirtualGeometrySelectionState.Validated, VirtualGeometrySelectionState.Frozen);

        // Reserve before calling Reset/Select/Copy. Partial recording must never be retried on this context.
        public bool TryBeginSelection(VirtualGeometrySelectionIdentity current) =>
            Transition(current, VirtualGeometrySelectionState.Frozen, VirtualGeometrySelectionState.SelectionRecording);
        public bool TryCompleteSelection(VirtualGeometrySelectionIdentity current) =>
            Transition(current, VirtualGeometrySelectionState.SelectionRecording, VirtualGeometrySelectionState.SelectionRecorded);
        public bool TryCompleteDraws(VirtualGeometrySelectionIdentity current) =>
            Transition(current, VirtualGeometrySelectionState.SelectionRecorded, VirtualGeometrySelectionState.DrawsRecorded);

        // Mandatory consumer-entry validation, not a pure query. A current-owner mismatch revokes every later consumer.
        public bool TryConsume(VirtualGeometrySelectionIdentity current, long bindingToken)
        {
            if (!Matches(current) || State == VirtualGeometrySelectionState.Faulted || State == VirtualGeometrySelectionState.Closed)
            { return false; }
            if (bindingToken <= 0 || BindingToken != bindingToken)
            { State = VirtualGeometrySelectionState.Faulted; return false; }
            return State == VirtualGeometrySelectionState.SelectionRecorded || State == VirtualGeometrySelectionState.DrawsRecorded;
        }

        public bool TryFault(VirtualGeometrySelectionIdentity current)
        {
            if (!Matches(current) || State == VirtualGeometrySelectionState.Closed || State == VirtualGeometrySelectionState.Faulted)
            { return false; }
            State = VirtualGeometrySelectionState.Faulted;
            return true;
        }

        // Close only revokes CPU access. It is NOT a GPU completion receipt or permission to dispose resources.
        public bool TryClose(VirtualGeometrySelectionIdentity current)
        {
            if (!Matches(current) || State == VirtualGeometrySelectionState.Closed) { return false; }
            State = VirtualGeometrySelectionState.Closed;
            return true;
        }

        private bool Matches(VirtualGeometrySelectionIdentity current) => current.IsValid && Identity.Equals(current);
        private bool Transition(VirtualGeometrySelectionIdentity current, VirtualGeometrySelectionState before, VirtualGeometrySelectionState after)
        {
            if (!Matches(current) || State != before) { return false; }
            State = after;
            return true;
        }
    }
}
