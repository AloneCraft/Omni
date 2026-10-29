using System;
using System.Collections.Generic;

namespace VirtualizedGeometry
{
    // Pure CPU graph scope. Publish is an authoritative lifecycle operation, never a consumer request.
    internal sealed class VirtualGeometryPairedSelectionOwner
    {
        internal sealed class CpuResourceTicket
        {
            internal readonly VirtualGeometryPairedSelectionContext Context;
            internal readonly long Resource;
            internal CpuResourceTicket(VirtualGeometryPairedSelectionContext context, long resource)
            { Context = context; Resource = resource; }
        }

        private readonly long graph;
        private bool closed;
        private long sceneEpoch;
        private readonly Dictionary<long, long> views = new Dictionary<long, long>();
        private readonly Dictionary<long, long> sources = new Dictionary<long, long>();
        private readonly Dictionary<long, long> pools = new Dictionary<long, long>();
        private readonly Dictionary<(long Pool, long PoolGeneration, long Page), long> pages = new Dictionary<(long, long, long), long>();
        private readonly Dictionary<VirtualGeometrySelectionIdentity, VirtualGeometryPairedSelectionContext> contexts =
            new Dictionary<VirtualGeometrySelectionIdentity, VirtualGeometryPairedSelectionContext>();
        private readonly HashSet<VirtualGeometrySelectionIdentity> published = new HashSet<VirtualGeometrySelectionIdentity>();
        private readonly Dictionary<VirtualGeometryPairedSelectionContext, Dictionary<long, CpuResourceTicket>> resources =
            new Dictionary<VirtualGeometryPairedSelectionContext, Dictionary<long, CpuResourceTicket>>();

        public VirtualGeometryPairedSelectionOwner(long graphToken)
        {
            if (graphToken <= 0) { throw new ArgumentOutOfRangeException(nameof(graphToken)); }
            graph = graphToken;
        }

        // Tokens are positive, strictly monotonic within each declared owner domain; no wraparound.
        // All checks precede mutation so a delayed mixed-generation publish cannot partly invalidate work.
        public bool TryPublish(VirtualGeometrySelectionIdentity current)
        {
            if (!AcceptsGraph(current) || current.SceneEpoch < sceneEpoch ||
                IsOlder(views, current.Camera, current.ViewEpoch) || IsOlder(sources, current.Source, current.SourceEpoch) ||
                IsOlder(pools, current.Pool, current.PoolGeneration) ||
                (pages.TryGetValue((current.Pool, current.PoolGeneration, current.Page), out long page) && current.PageGeneration < page))
            { return false; }
            sceneEpoch = current.SceneEpoch;
            views[current.Camera] = current.ViewEpoch;
            sources[current.Source] = current.SourceEpoch;
            pools[current.Pool] = current.PoolGeneration;
            pages[(current.Pool, current.PoolGeneration, current.Page)] = current.PageGeneration;
            published.Add(current);
            foreach (var pair in contexts)
            {
                if (!IsCurrent(pair.Key))
                {
                    pair.Value.TryClose(pair.Key);
                    resources.Remove(pair.Value);
                }
            }
            return true;
        }

        public bool TryGetOrCreate(VirtualGeometrySelectionIdentity current, out VirtualGeometryPairedSelectionContext context)
        {
            context = null;
            if (!IsCurrent(current)) { return false; }
            if (contexts.TryGetValue(current, out var existing))
            {
                if (!IsLive(existing)) { return false; }
                context = existing;
                return true;
            }
            context = new VirtualGeometryPairedSelectionContext(current);
            contexts.Add(current, context);
            resources.Add(context, new Dictionary<long, CpuResourceTicket>());
            return true;
        }

        // CPU ordinal only: this neither imports a GraphicsBuffer nor represents a Unity BufferHandle.
        // A frozen context may look up existing tickets but can never add/replace a resource.
        public bool TryRegisterResource(VirtualGeometrySelectionIdentity current, long resource,
            out CpuResourceTicket ticket)
        {
            ticket = null;
            if (resource <= 0 || !TryFindLive(current, out var context) ||
                (context.State != VirtualGeometrySelectionState.Collecting && context.State != VirtualGeometrySelectionState.Validated))
            { return false; }
            var table = resources[context];
            if (!table.TryGetValue(resource, out ticket))
            {
                ticket = new CpuResourceTicket(context, resource);
                table.Add(resource, ticket);
            }
            return true;
        }

        public bool TryResolveResource(VirtualGeometrySelectionIdentity current, CpuResourceTicket ticket, out long resource)
        {
            resource = 0;
            if (ticket == null || !TryFindLive(current, out var context) || !ReferenceEquals(context, ticket.Context) ||
                !resources[context].TryGetValue(ticket.Resource, out var owned) || !ReferenceEquals(owned, ticket))
            { return false; }
            resource = ticket.Resource;
            return true;
        }

        // Must be called immediately before every consumer's resource resolution/draw recording.
        public bool TryConsume(VirtualGeometrySelectionIdentity current, long bindingToken)
        {
            return TryFindLive(current, out var context) && context.TryConsume(current, bindingToken);
        }

        // Revokes CPU access, including previously returned context references. Not a GPU completion receipt.
        public bool TryEndGraph(long graphToken)
        {
            if (closed || graphToken != graph) { return false; }
            closed = true;
            foreach (var pair in contexts) { pair.Value.TryClose(pair.Key); }
            resources.Clear();
            published.Clear();
            return true;
        }

        private bool TryFindLive(VirtualGeometrySelectionIdentity current, out VirtualGeometryPairedSelectionContext context)
        {
            context = null;
            if (!IsCurrent(current) || !contexts.TryGetValue(current, out var found) || !IsLive(found)) { return false; }
            context = found;
            return true;
        }

        private bool AcceptsGraph(VirtualGeometrySelectionIdentity current) => !closed && current.IsValid && current.Graph == graph;
        private bool IsCurrent(VirtualGeometrySelectionIdentity current) => AcceptsGraph(current) && published.Contains(current) && current.SceneEpoch == sceneEpoch &&
            Equal(views, current.Camera, current.ViewEpoch) && Equal(sources, current.Source, current.SourceEpoch) &&
            Equal(pools, current.Pool, current.PoolGeneration) &&
            pages.TryGetValue((current.Pool, current.PoolGeneration, current.Page), out long generation) && generation == current.PageGeneration;
        private static bool IsLive(VirtualGeometryPairedSelectionContext context) =>
            context.State != VirtualGeometrySelectionState.Closed && context.State != VirtualGeometrySelectionState.Faulted;
        private static bool Equal(Dictionary<long, long> table, long key, long value) => table.TryGetValue(key, out long found) && found == value;
        private static bool IsOlder(Dictionary<long, long> table, long key, long value) => table.TryGetValue(key, out long found) && value < found;
    }
}
