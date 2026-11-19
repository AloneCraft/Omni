using System;
using System.Collections.Generic;
using System.Text;
using Omni.Core;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>決定的BVHの分割に使ったLogical軸です。</summary>
    public enum RadialBakeSpatialAxis : byte
    {
        /// <summary>X軸です。</summary>
        X,

        /// <summary>Y軸です。</summary>
        Y,

        /// <summary>Z軸です。</summary>
        Z,
    }

    /// <summary>
    /// 空間ノードと視界との保守的な関係です。<see cref="Outside"/> だけが
    /// 対象の除外を許可し、それ以外は可視候補として扱います。
    /// </summary>
    public enum RadialBakeSpatialRelation : byte
    {
        /// <summary>ノード全体が確実に対象外です。</summary>
        Outside,

        /// <summary>ノードが対象領域と交差するため、下位を精査します。</summary>
        Intersecting,

        /// <summary>比較不能または境界上です。必ず可視候補として扱います。</summary>
        Indeterminate,
    }

    /// <summary>空間索引queryの成否です。</summary>
    public enum RadialBakeSpatialQueryResult : byte
    {
        /// <summary>検証済みの空間索引を使用しました。</summary>
        Indexed,

        /// <summary>索引またはBindingが不正なため、全候補を可視側へ倒しました。</summary>
        FailOpen,
    }

    /// <summary>Logical AABBと現在の保守的な可視領域との関係を評価します。</summary>
    public interface IRadialBakeSpatialRelationEvaluator
    {
        /// <summary>指定AABBの関係を返します。</summary>
        RadialBakeSpatialRelation Evaluate(in Omni.Logical.Aabb bounds);
    }

    /// <summary>
    /// refresh境界で完全検証したBake BVHへの非保存参照です。Camera hot pathでは
    /// Binding revisionと配列参照だけを検査し、fingerprint再計算や検証用配列を生成しません。
    /// </summary>
    public readonly struct RadialBakeSpatialQueryContext
    {
        internal RadialBakeSpatialQueryContext(
            RadialBakeBinding binding,
            Omni.Rendering.Radial.BakeData data,
            in RadialBakeSpatialIndex spatialIndex,
            int bindingRevision)
        {
            this.Binding = binding;
            this.Data = data;
            this.SpatialIndex = spatialIndex;
            this.BindingRevision = bindingRevision;
            this.Entries = data != null ? data.Entries : Array.Empty<Omni.Rendering.Radial.BakeEntry>();
            this.SpatialNodes = spatialIndex.SpatialNodes;
            this.StaticEntryOrder = spatialIndex.StaticEntryOrder;
            this.FallbackEntryIndices = spatialIndex.FallbackEntryIndices;
        }

        /// <summary>検証済みRenderer対応表です。</summary>
        public RadialBakeBinding Binding { get; }

        /// <summary>検証済みEntryとBVHを所有するBake assetです。</summary>
        public Omni.Rendering.Radial.BakeData Data { get; }

        internal RadialBakeSpatialIndex SpatialIndex { get; }

        internal int BindingRevision { get; }

        internal Omni.Rendering.Radial.BakeEntry[] Entries { get; }

        internal RadialBakeSpatialNode[] SpatialNodes { get; }

        internal int[] StaticEntryOrder { get; }

        internal int[] FallbackEntryIndices { get; }

        /// <summary>現在のBindingとBake配列が完全検証時と同じ参照ならtrueです。</summary>
        public bool IsCurrent =>
            this.Binding != null &&
            this.Data != null &&
            this.Binding.Data == this.Data &&
            this.Binding.RuntimeRevision == this.BindingRevision &&
            this.Binding.RendererCount == this.Entries.Length &&
            ReferenceEquals(this.Data.Entries, this.Entries) &&
            ReferenceEquals(this.Data.SpatialNodes, this.SpatialNodes) &&
            ReferenceEquals(this.Data.StaticEntryOrder, this.StaticEntryOrder) &&
            ReferenceEquals(this.Data.FallbackEntryIndices, this.FallbackEntryIndices);
    }

    /// <summary>ベイク済み決定的BVHの1ノードです。</summary>
    [Serializable]
    public struct RadialBakeSpatialNode
    {
        /// <summary>このノード配下すべてを含む保守的なLogical AABBです。</summary>
        public Omni.Rendering.Radial.Aabb Bounds;

        /// <summary>左の子ノードの配列インデックスです。葉では-1です。</summary>
        public int LeftChildIndex;

        /// <summary>右の子ノードの配列インデックスです。葉では-1です。</summary>
        public int RightChildIndex;

        /// <summary><see cref="Omni.Rendering.Radial.BakeData.StaticEntryOrder"/>内の先頭位置です。</summary>
        public int FirstStaticEntryOrderIndex;

        /// <summary>このノード配下の静的Entry数です。</summary>
        public int StaticEntryCount;

        /// <summary>中央値分割に使った軸です。</summary>
        public RadialBakeSpatialAxis SplitAxis;

        /// <summary>子を持たない葉ならtrueです。</summary>
        public bool IsLeaf;

        /// <summary>保守的なLogical AABBを取得します。</summary>
        public bool TryGetBounds(out Omni.Logical.Aabb bounds)
        {
            return this.Bounds.TryGetValue(out bounds);
        }
    }

    /// <summary>
    /// <see cref="Omni.Rendering.Radial.BakeData"/>に直列化される決定的BVHのペイロードです。
    /// 実体はDataの個別配列で保持し、この型はBakerとquery間の不変な受け渡しにだけ使います。
    /// </summary>
    public readonly struct RadialBakeSpatialIndex
    {
        /// <summary>Entry内容とBVH構造から計算した決定的fingerprintです。</summary>
        public string ContentFingerprint { get; }

        /// <summary>pre-orderで格納した空間ノードです。</summary>
        public RadialBakeSpatialNode[] SpatialNodes { get; }

        /// <summary>葉が参照する静的Entry IDの順序です。</summary>
        public int[] StaticEntryOrder { get; }

        /// <summary>境界構築不能等によりBVH外で常に候補へ残す静的Entry IDです。</summary>
        public int[] FallbackEntryIndices { get; }

        internal RadialBakeSpatialIndex(
            string contentFingerprint,
            RadialBakeSpatialNode[] spatialNodes,
            int[] staticEntryOrder,
            int[] fallbackEntryIndices)
        {
            this.ContentFingerprint = contentFingerprint ?? string.Empty;
            this.SpatialNodes = spatialNodes ?? Array.Empty<RadialBakeSpatialNode>();
            this.StaticEntryOrder = staticEntryOrder ?? Array.Empty<int>();
            this.FallbackEntryIndices = fallbackEntryIndices ?? Array.Empty<int>();
        }
    }

    /// <summary>
    /// 静的で有効なLogical AABBだけから、入力順に依存しないBVHを構築します。
    /// 動的Entryと境界不明Entryは索引へ入れず、後者はFallbackとして可視側に残します。
    /// </summary>
    public static class RadialBakeSpatialIndexBuilder
    {
        /// <summary>1葉に格納できる最大静的Entry数です。</summary>
        public const int LeafEntryCapacity = 32;

        private static readonly Omni.Logical.Scalar SmallestQuantum =
            new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);

        /// <summary>指定Entry列からschema v2の決定的BVHを構築します。</summary>
        public static RadialBakeSpatialIndex Build(Omni.Rendering.Radial.BakeEntry[] entries)
        {
            Omni.Rendering.Radial.BakeEntry[] sourceEntries = entries ?? Array.Empty<Omni.Rendering.Radial.BakeEntry>();
            var fallbackEntryIndices = new List<int>();
            var items = new List<SpatialItem>();
            for (int entryIndex = 0; entryIndex < sourceEntries.Length; entryIndex++)
            {
                Omni.Rendering.Radial.BakeEntry entry = sourceEntries[entryIndex];
                if (!entry.IsStatic)
                {
                    continue;
                }

                if (!entry.TryGetBounds(out Omni.Logical.Aabb bounds))
                {
                    fallbackEntryIndices.Add(entryIndex);
                    continue;
                }

                items.Add(new SpatialItem(entryIndex, in bounds));
            }

            var context = new BuildContext(items);
            int rootIndex = -1;
            if (items.Count > 0 && !TryBuildNode(context, 0, items.Count, out rootIndex))
            {
                return CreateFailOpenIndex(sourceEntries);
            }

            if (items.Count > 0 && rootIndex != 0)
            {
                return CreateFailOpenIndex(sourceEntries);
            }

            RadialBakeSpatialNode[] nodes = context.Nodes.ToArray();
            int[] staticEntryOrder = context.StaticEntryOrder.ToArray();
            int[] fallback = fallbackEntryIndices.ToArray();
            string fingerprint = ComputeContentFingerprint(
                sourceEntries, nodes, staticEntryOrder, fallback);
            return new RadialBakeSpatialIndex(
                fingerprint, nodes, staticEntryOrder, fallback);
        }

        private static RadialBakeSpatialIndex CreateFailOpenIndex(Omni.Rendering.Radial.BakeEntry[] entries)
        {
            var fallbackEntryIndices = new List<int>();
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                if (entries[entryIndex].IsStatic)
                {
                    fallbackEntryIndices.Add(entryIndex);
                }
            }

            RadialBakeSpatialNode[] nodes = Array.Empty<RadialBakeSpatialNode>();
            int[] staticEntryOrder = Array.Empty<int>();
            int[] fallback = fallbackEntryIndices.ToArray();
            return new RadialBakeSpatialIndex(
                ComputeContentFingerprint(entries, nodes, staticEntryOrder, fallback),
                nodes,
                staticEntryOrder,
                fallback);
        }

        private static bool TryBuildNode(
            BuildContext context,
            int start,
            int count,
            out int nodeIndex)
        {
            nodeIndex = -1;
            if (count <= 0 ||
                !TryGetAggregate(
                    context.Items, start, count,
                    out Omni.Logical.Aabb bounds,
                    out RadialBakeSpatialAxis splitAxis))
            {
                return false;
            }

            nodeIndex = context.Nodes.Count;
            context.Nodes.Add(default);
            if (count <= LeafEntryCapacity)
            {
                int firstEntryOrderIndex = context.StaticEntryOrder.Count;
                for (int itemIndex = start; itemIndex < start + count; itemIndex++)
                {
                    context.StaticEntryOrder.Add(context.Items[itemIndex].EntryIndex);
                }

                context.Nodes[nodeIndex] = new RadialBakeSpatialNode
                {
                    Bounds = Omni.Rendering.Radial.Aabb.From(bounds),
                    LeftChildIndex = -1,
                    RightChildIndex = -1,
                    FirstStaticEntryOrderIndex = firstEntryOrderIndex,
                    StaticEntryCount = count,
                    SplitAxis = splitAxis,
                    IsLeaf = true,
                };
                return true;
            }

            context.Items.Sort(start, count, new SpatialItemComparer(splitAxis));
            int median = start + count / 2;
            if (!TryBuildNode(context, start, median - start, out int leftChildIndex) ||
                !TryBuildNode(context, median, start + count - median, out int rightChildIndex))
            {
                return false;
            }

            RadialBakeSpatialNode leftChild = context.Nodes[leftChildIndex];
            context.Nodes[nodeIndex] = new RadialBakeSpatialNode
            {
                Bounds = Omni.Rendering.Radial.Aabb.From(bounds),
                LeftChildIndex = leftChildIndex,
                RightChildIndex = rightChildIndex,
                FirstStaticEntryOrderIndex = leftChild.FirstStaticEntryOrderIndex,
                StaticEntryCount = count,
                SplitAxis = splitAxis,
                IsLeaf = false,
            };
            return true;
        }

        private static bool TryGetAggregate(
            List<SpatialItem> items,
            int start,
            int count,
            out Omni.Logical.Aabb aggregate,
            out RadialBakeSpatialAxis splitAxis)
        {
            aggregate = default;
            splitAxis = RadialBakeSpatialAxis.X;
            if (count <= 0 || start < 0 || start > items.Count - count)
            {
                return false;
            }

            SpatialItem first = items[start];
            if (!first.Bounds.TryGetMinimum(out Omni.Logical.Position3 minimum) ||
                !first.Bounds.TryGetMaximum(out Omni.Logical.Position3 maximum))
            {
                return false;
            }

            Omni.Logical.Vector3 firstCenter = first.Bounds.Center.Value;
            Omni.Logical.Scalar minimumCenterX = firstCenter.X;
            Omni.Logical.Scalar minimumCenterY = firstCenter.Y;
            Omni.Logical.Scalar minimumCenterZ = firstCenter.Z;
            Omni.Logical.Scalar maximumCenterX = firstCenter.X;
            Omni.Logical.Scalar maximumCenterY = firstCenter.Y;
            Omni.Logical.Scalar maximumCenterZ = firstCenter.Z;

            for (int itemIndex = start + 1; itemIndex < start + count; itemIndex++)
            {
                Omni.Logical.Aabb itemBounds = items[itemIndex].Bounds;
                if (!itemBounds.TryGetMinimum(out Omni.Logical.Position3 itemMinimum) ||
                    !itemBounds.TryGetMaximum(out Omni.Logical.Position3 itemMaximum))
                {
                    return false;
                }

                minimum = Min(minimum, itemMinimum);
                maximum = Max(maximum, itemMaximum);
                Omni.Logical.Vector3 center = itemBounds.Center.Value;
                if (center.X < minimumCenterX)
                {
                    minimumCenterX = center.X;
                }

                if (center.Y < minimumCenterY)
                {
                    minimumCenterY = center.Y;
                }

                if (center.Z < minimumCenterZ)
                {
                    minimumCenterZ = center.Z;
                }

                if (center.X > maximumCenterX)
                {
                    maximumCenterX = center.X;
                }

                if (center.Y > maximumCenterY)
                {
                    maximumCenterY = center.Y;
                }

                if (center.Z > maximumCenterZ)
                {
                    maximumCenterZ = center.Z;
                }
            }

            if (!TryCreateBounds(minimum, maximum, out aggregate) ||
                !Omni.Logical.Scalar.TrySubtract(
                    maximumCenterX, minimumCenterX, out Omni.Logical.Scalar spreadX) ||
                !Omni.Logical.Scalar.TrySubtract(
                    maximumCenterY, minimumCenterY, out Omni.Logical.Scalar spreadY) ||
                !Omni.Logical.Scalar.TrySubtract(
                    maximumCenterZ, minimumCenterZ, out Omni.Logical.Scalar spreadZ))
            {
                return false;
            }

            splitAxis = ChooseMaximumSpreadAxis(in spreadX, in spreadY, in spreadZ);
            return true;
        }

        private static Omni.Logical.Position3 Min(
            in Omni.Logical.Position3 left,
            in Omni.Logical.Position3 right)
        {
            Omni.Logical.Vector3 leftValue = left.Value;
            Omni.Logical.Vector3 rightValue = right.Value;
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(
                leftValue.X <= rightValue.X ? leftValue.X : rightValue.X,
                leftValue.Y <= rightValue.Y ? leftValue.Y : rightValue.Y,
                leftValue.Z <= rightValue.Z ? leftValue.Z : rightValue.Z));
        }

        private static Omni.Logical.Position3 Max(
            in Omni.Logical.Position3 left,
            in Omni.Logical.Position3 right)
        {
            Omni.Logical.Vector3 leftValue = left.Value;
            Omni.Logical.Vector3 rightValue = right.Value;
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(
                leftValue.X >= rightValue.X ? leftValue.X : rightValue.X,
                leftValue.Y >= rightValue.Y ? leftValue.Y : rightValue.Y,
                leftValue.Z >= rightValue.Z ? leftValue.Z : rightValue.Z));
        }

        private static bool TryCreateBounds(
            in Omni.Logical.Position3 minimum,
            in Omni.Logical.Position3 maximum,
            out Omni.Logical.Aabb bounds)
        {
            bounds = default;
            if (!Omni.Logical.Position3.TryDifference(maximum, minimum, out Omni.Logical.Vector3 size) ||
                !TryConservativeHalf(size.X, out Omni.Logical.Scalar extentX) ||
                !TryConservativeHalf(size.Y, out Omni.Logical.Scalar extentY) ||
                !TryConservativeHalf(size.Z, out Omni.Logical.Scalar extentZ))
            {
                return false;
            }

            var extents = new Omni.Logical.Vector3(extentX, extentY, extentZ);
            if (!Omni.Logical.Position3.TryAdd(minimum, extents, out Omni.Logical.Position3 center))
            {
                return false;
            }

            return Omni.Logical.Aabb.TryCreate(center, extents, out bounds);
        }

        private static bool TryConservativeHalf(
            in Omni.Logical.Scalar value,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (value.IsNegative ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, -1, out result) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(result, 1, out Omni.Logical.Scalar doubled))
            {
                return false;
            }

            if (doubled >= value)
            {
                return true;
            }

            return Omni.Logical.Scalar.TryAdd(
                result,
                SmallestQuantum,
                out result);
        }

        private static RadialBakeSpatialAxis ChooseMaximumSpreadAxis(
            in Omni.Logical.Scalar spreadX,
            in Omni.Logical.Scalar spreadY,
            in Omni.Logical.Scalar spreadZ)
        {
            // 同値は更新しないため、X -> Y -> Z の固定優先順になります。
            RadialBakeSpatialAxis axis = RadialBakeSpatialAxis.X;
            Omni.Logical.Scalar maximumSpread = spreadX;
            if (spreadY > maximumSpread)
            {
                axis = RadialBakeSpatialAxis.Y;
                maximumSpread = spreadY;
            }

            if (spreadZ > maximumSpread)
            {
                axis = RadialBakeSpatialAxis.Z;
            }

            return axis;
        }

        /// <summary>
        /// 直列化済みEntryとBVH配列から、内容検証用の決定的fingerprintを再計算します。
        /// </summary>
        public static string ComputeContentFingerprint(
            Omni.Rendering.Radial.BakeEntry[] entries,
            RadialBakeSpatialNode[] nodes,
            int[] staticEntryOrder,
            int[] fallbackEntryIndices)
        {
            entries ??= Array.Empty<Omni.Rendering.Radial.BakeEntry>();
            nodes ??= Array.Empty<RadialBakeSpatialNode>();
            staticEntryOrder ??= Array.Empty<int>();
            fallbackEntryIndices ??= Array.Empty<int>();
            var builder = new StringBuilder();
            builder.Append("radial-bake-spatial-v2|")
                .Append(entries.Length)
                .Append('|');
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                Omni.Rendering.Radial.BakeEntry entry = entries[entryIndex];
                builder.Append(entryIndex)
                    .Append(':')
                    .Append(entry.IsStatic ? 'S' : 'D')
                    .Append(':');
                if (entry.TryGetBounds(out Omni.Logical.Aabb bounds))
                {
                    AppendBounds(builder, in bounds);
                }
                else
                {
                    builder.Append("invalid");
                }

                builder.Append('|');
            }

            builder.Append("nodes:").Append(nodes.Length).Append('|');
            for (int nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
            {
                RadialBakeSpatialNode node = nodes[nodeIndex];
                builder.Append(nodeIndex).Append(':');
                if (node.TryGetBounds(out Omni.Logical.Aabb bounds))
                {
                    AppendBounds(builder, in bounds);
                }
                else
                {
                    builder.Append("invalid");
                }

                builder.Append(':')
                    .Append(node.LeftChildIndex)
                    .Append(':')
                    .Append(node.RightChildIndex)
                    .Append(':')
                    .Append(node.FirstStaticEntryOrderIndex)
                    .Append(':')
                    .Append(node.StaticEntryCount)
                    .Append(':')
                    .Append((int)node.SplitAxis)
                    .Append(':')
                    .Append(node.IsLeaf ? '1' : '0')
                    .Append('|');
            }

            AppendIndices(builder, "order", staticEntryOrder);
            AppendIndices(builder, "fallback", fallbackEntryIndices);
            return Hash128.Compute(builder.ToString()).ToString();
        }

        private static void AppendBounds(StringBuilder builder, in Omni.Logical.Aabb bounds)
        {
            Omni.Logical.Vector3 center = bounds.Center.Value;
            Omni.Logical.Vector3 extents = bounds.Extents;
            builder.Append(center.X).Append(',')
                .Append(center.Y).Append(',')
                .Append(center.Z).Append(',')
                .Append(extents.X).Append(',')
                .Append(extents.Y).Append(',')
                .Append(extents.Z);
        }

        private static void AppendIndices(
            StringBuilder builder,
            string name,
            int[] indices)
        {
            builder.Append(name).Append(':').Append(indices.Length).Append(':');
            for (int index = 0; index < indices.Length; index++)
            {
                builder.Append(indices[index]).Append(',');
            }

            builder.Append('|');
        }

        private readonly struct SpatialItem
        {
            public readonly int EntryIndex;
            public readonly Omni.Logical.Aabb Bounds;

            public SpatialItem(int entryIndex, in Omni.Logical.Aabb bounds)
            {
                this.EntryIndex = entryIndex;
                this.Bounds = bounds;
            }
        }

        private sealed class BuildContext
        {
            public readonly List<SpatialItem> Items;
            public readonly List<RadialBakeSpatialNode> Nodes = new();
            public readonly List<int> StaticEntryOrder = new();

            public BuildContext(List<SpatialItem> items)
            {
                this.Items = items;
            }
        }

        private sealed class SpatialItemComparer : IComparer<SpatialItem>
        {
            private readonly RadialBakeSpatialAxis m_Axis;

            public SpatialItemComparer(RadialBakeSpatialAxis axis)
            {
                this.m_Axis = axis;
            }

            public int Compare(SpatialItem left, SpatialItem right)
            {
                int comparison = GetAxis(left.Bounds.Center.Value, this.m_Axis).CompareTo(
                    GetAxis(right.Bounds.Center.Value, this.m_Axis));
                return comparison != 0
                    ? comparison
                    : left.EntryIndex.CompareTo(right.EntryIndex);
            }
        }

        private static Omni.Logical.Scalar GetAxis(
            in Omni.Logical.Vector3 value,
            RadialBakeSpatialAxis axis)
        {
            switch (axis)
            {
                case RadialBakeSpatialAxis.Y:
                    return value.Y;
                case RadialBakeSpatialAxis.Z:
                    return value.Z;
                default:
                    return value.X;
            }
        }
    }

    /// <summary>
    /// 検証済みBake BVHから、静的候補と動的live setを分けて取得します。
    /// 古いschema、fingerprint不一致、Binding欠落、構造破損はすべてFailOpenへ倒します。
    /// </summary>
    public static class RadialBakeSpatialQuery
    {
        /// <summary>Bindingとschema v2の空間索引が安全に使えるかを返します。</summary>
        public static bool HasValidSpatialIndex(RadialBakeBinding binding)
        {
            return TryGetValidatedSpatialIndex(binding, out _, out _);
        }

        /// <summary>未接続のベイクデータについても、schemaとBVHペイロードを同じ規則で検査します。</summary>
        internal static bool HasValidSpatialData(Omni.Rendering.Radial.BakeData data) =>
            TryGetValidatedSpatialData(data, out _);

        /// <summary>
        /// Binding、fingerprint、Renderer参照、BVH構造を完全検証し、Camera間で再利用する
        /// 非保存contextを作ります。target refresh等のcold pathからだけ呼びます。
        /// </summary>
        public static bool TryCreateValidatedContext(
            RadialBakeBinding binding,
            out RadialBakeSpatialQueryContext context)
        {
            context = default;
            if (!TryGetValidatedSpatialIndex(
                    binding,
                    out Omni.Rendering.Radial.BakeData data,
                    out RadialBakeSpatialIndex spatialIndex))
            {
                return false;
            }

            context = new RadialBakeSpatialQueryContext(
                binding,
                data,
                in spatialIndex,
                binding.RuntimeRevision);
            return true;
        }

        /// <summary>
        /// 静的Entryの候補IDを収集します。<see cref="RadialBakeSpatialRelation.Outside"/> の
        /// ノードだけを除外し、IndeterminateとFallbackは必ず残します。
        /// </summary>
        public static RadialBakeSpatialQueryResult CollectStaticCandidateEntryIndices<T>(
            RadialBakeBinding binding,
            ref T evaluator,
            List<int> candidateEntryIndices)
            where T : struct, IRadialBakeSpatialRelationEvaluator
        {
            if (candidateEntryIndices == null)
            {
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            candidateEntryIndices.Clear();
            if (!TryGetValidatedSpatialIndex(
                    binding,
                    out Omni.Rendering.Radial.BakeData data,
                    out RadialBakeSpatialIndex spatialIndex))
            {
                AppendAllStaticEntryIndices(binding != null ? binding.Data : null, candidateEntryIndices);
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            if (spatialIndex.SpatialNodes.Length > 0 &&
                !TryCollectNode(
                    spatialIndex.SpatialNodes,
                    spatialIndex.StaticEntryOrder,
                    data.Entries,
                    0,
                    ref evaluator,
                    candidateEntryIndices))
            {
                candidateEntryIndices.Clear();
                AppendAllStaticEntryIndices(data, candidateEntryIndices);
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            AppendIndices(spatialIndex.FallbackEntryIndices, candidateEntryIndices);
            return RadialBakeSpatialQueryResult.Indexed;
        }

        /// <summary>
        /// 完全検証済みcontextから静的候補IDを非割当で収集します。contextが陳腐化した場合は
        /// 旧BVHを使わず、検証時Dataの全静的IDを返して可視側へ倒します。
        /// </summary>
        public static RadialBakeSpatialQueryResult CollectStaticCandidateEntryIndices<T>(
            in RadialBakeSpatialQueryContext context,
            ref T evaluator,
            List<int> candidateEntryIndices)
            where T : struct, IRadialBakeSpatialRelationEvaluator
        {
            if (candidateEntryIndices == null)
            {
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            candidateEntryIndices.Clear();
            Omni.Rendering.Radial.BakeData data = context.Data;
            if (!context.IsCurrent)
            {
                AppendAllStaticEntryIndices(data, candidateEntryIndices);
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            RadialBakeSpatialIndex spatialIndex = context.SpatialIndex;
            if (spatialIndex.SpatialNodes.Length > 0 &&
                !TryCollectNode(
                    spatialIndex.SpatialNodes,
                    spatialIndex.StaticEntryOrder,
                    context.Entries,
                    0,
                    ref evaluator,
                    candidateEntryIndices))
            {
                candidateEntryIndices.Clear();
                AppendAllStaticEntryIndices(data, candidateEntryIndices);
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            AppendIndices(spatialIndex.FallbackEntryIndices, candidateEntryIndices);
            return RadialBakeSpatialQueryResult.Indexed;
        }

        /// <summary>
        /// 動的Entryのlive setを収集します。動的EntryはBake BVHに含めず、各フレームの
        /// 実位置に基づく別経路で扱うため、FarFieldGroupを参照しません。
        /// </summary>
        public static RadialBakeSpatialQueryResult CollectDynamicLiveEntryIndices(
            RadialBakeBinding binding,
            List<int> dynamicEntryIndices)
        {
            if (dynamicEntryIndices == null)
            {
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            dynamicEntryIndices.Clear();
            if (!TryGetValidatedSpatialIndex(binding, out Omni.Rendering.Radial.BakeData data, out _))
            {
                AppendAllDynamicEntryIndices(binding != null ? binding.Data : null, dynamicEntryIndices);
                return RadialBakeSpatialQueryResult.FailOpen;
            }

            Omni.Rendering.Radial.BakeEntry[] entries = data.Entries;
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                if (!entries[entryIndex].IsStatic)
                {
                    dynamicEntryIndices.Add(entryIndex);
                }
            }

            return RadialBakeSpatialQueryResult.Indexed;
        }

        private static bool TryGetValidatedSpatialIndex(
            RadialBakeBinding binding,
            out Omni.Rendering.Radial.BakeData data,
            out RadialBakeSpatialIndex spatialIndex)
        {
            data = binding != null ? binding.Data : null;
            spatialIndex = default;
            if (data == null ||
                binding.RendererCount != data.Entries.Length)
            {
                return false;
            }

            for (int rendererIndex = 0; rendererIndex < binding.RendererCount; rendererIndex++)
            {
                if (binding.GetRenderer(rendererIndex) == null)
                {
                    return false;
                }
            }

            return TryGetValidatedSpatialData(data, out spatialIndex);
        }

        private static bool TryGetValidatedSpatialData(
            Omni.Rendering.Radial.BakeData data,
            out RadialBakeSpatialIndex spatialIndex)
        {
            spatialIndex = default;
            return data != null &&
                data.TryGetSpatialIndex(out spatialIndex) &&
                string.Equals(
                    data.SpatialContentFingerprint,
                    RadialBakeSpatialIndexBuilder.ComputeContentFingerprint(
                        data.Entries,
                        spatialIndex.SpatialNodes,
                        spatialIndex.StaticEntryOrder,
                        spatialIndex.FallbackEntryIndices),
                    StringComparison.Ordinal) &&
                IsSpatialIndexStructurallyValid(data.Entries, in spatialIndex);
        }

        private static bool IsSpatialIndexStructurallyValid(
            Omni.Rendering.Radial.BakeEntry[] entries,
            in RadialBakeSpatialIndex spatialIndex)
        {
            if (string.IsNullOrEmpty(spatialIndex.ContentFingerprint) ||
                spatialIndex.SpatialNodes == null ||
                spatialIndex.StaticEntryOrder == null ||
                spatialIndex.FallbackEntryIndices == null)
            {
                return false;
            }

            var coveredStaticEntries = new bool[entries.Length];
            if (!ValidateEntryOrder(
                    entries,
                    spatialIndex.StaticEntryOrder,
                    coveredStaticEntries,
                    requireBounds: true) ||
                !ValidateEntryOrder(
                    entries,
                    spatialIndex.FallbackEntryIndices,
                    coveredStaticEntries,
                    requireBounds: false))
            {
                return false;
            }

            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                if (entries[entryIndex].IsStatic != coveredStaticEntries[entryIndex])
                {
                    return false;
                }
            }

            RadialBakeSpatialNode[] nodes = spatialIndex.SpatialNodes;
            if (nodes.Length == 0)
            {
                return spatialIndex.StaticEntryOrder.Length == 0;
            }

            if (spatialIndex.StaticEntryOrder.Length == 0)
            {
                return false;
            }

            var visitedNodes = new bool[nodes.Length];
            if (!TryValidateNode(
                    nodes,
                    entries,
                    spatialIndex.StaticEntryOrder,
                    0,
                    visitedNodes,
                    out int firstEntryOrderIndex,
                    out int staticEntryCount) ||
                firstEntryOrderIndex != 0 ||
                staticEntryCount != spatialIndex.StaticEntryOrder.Length)
            {
                return false;
            }

            for (int nodeIndex = 0; nodeIndex < visitedNodes.Length; nodeIndex++)
            {
                if (!visitedNodes[nodeIndex])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ValidateEntryOrder(
            Omni.Rendering.Radial.BakeEntry[] entries,
            int[] entryOrder,
            bool[] coveredStaticEntries,
            bool requireBounds)
        {
            for (int orderIndex = 0; orderIndex < entryOrder.Length; orderIndex++)
            {
                int entryIndex = entryOrder[orderIndex];
                if (entryIndex < 0 || entryIndex >= entries.Length ||
                    !entries[entryIndex].IsStatic ||
                    coveredStaticEntries[entryIndex] ||
                    (requireBounds &&
                     !entries[entryIndex].TryGetBounds(out Omni.Logical.Aabb _)))
                {
                    return false;
                }

                coveredStaticEntries[entryIndex] = true;
            }

            return true;
        }

        private static bool TryValidateNode(
            RadialBakeSpatialNode[] nodes,
            Omni.Rendering.Radial.BakeEntry[] entries,
            int[] staticEntryOrder,
            int nodeIndex,
            bool[] visitedNodes,
            out int firstEntryOrderIndex,
            out int staticEntryCount)
        {
            firstEntryOrderIndex = 0;
            staticEntryCount = 0;
            if (nodeIndex < 0 || nodeIndex >= nodes.Length || visitedNodes[nodeIndex])
            {
                return false;
            }

            RadialBakeSpatialNode node = nodes[nodeIndex];
            if (!node.TryGetBounds(out Omni.Logical.Aabb nodeBounds) ||
                node.FirstStaticEntryOrderIndex < 0 ||
                node.StaticEntryCount <= 0 ||
                node.FirstStaticEntryOrderIndex > staticEntryOrder.Length - node.StaticEntryCount)
            {
                return false;
            }

            visitedNodes[nodeIndex] = true;
            if (node.IsLeaf)
            {
                if (node.StaticEntryCount > RadialBakeSpatialIndexBuilder.LeafEntryCapacity ||
                    node.LeftChildIndex != -1 ||
                    node.RightChildIndex != -1)
                {
                    return false;
                }

                firstEntryOrderIndex = node.FirstStaticEntryOrderIndex;
                staticEntryCount = node.StaticEntryCount;
                int end = firstEntryOrderIndex + staticEntryCount;
                for (int orderIndex = firstEntryOrderIndex; orderIndex < end; orderIndex++)
                {
                    int entryIndex = staticEntryOrder[orderIndex];
                    if (!entries[entryIndex].TryGetBounds(out Omni.Logical.Aabb entryBounds) ||
                        !Contains(in nodeBounds, in entryBounds))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (node.StaticEntryCount <= RadialBakeSpatialIndexBuilder.LeafEntryCapacity ||
                !TryValidateNode(
                    nodes,
                    entries,
                    staticEntryOrder,
                    node.LeftChildIndex,
                    visitedNodes,
                    out int leftFirst,
                    out int leftCount) ||
                !TryValidateNode(
                    nodes,
                    entries,
                    staticEntryOrder,
                    node.RightChildIndex,
                    visitedNodes,
                    out int rightFirst,
                    out int rightCount) ||
                leftFirst != node.FirstStaticEntryOrderIndex ||
                rightFirst != leftFirst + leftCount ||
                node.StaticEntryCount != leftCount + rightCount ||
                !nodes[node.LeftChildIndex].TryGetBounds(out Omni.Logical.Aabb leftBounds) ||
                !nodes[node.RightChildIndex].TryGetBounds(out Omni.Logical.Aabb rightBounds) ||
                !Contains(in nodeBounds, in leftBounds) ||
                !Contains(in nodeBounds, in rightBounds))
            {
                return false;
            }

            firstEntryOrderIndex = node.FirstStaticEntryOrderIndex;
            staticEntryCount = node.StaticEntryCount;
            return true;
        }

        private static bool Contains(in Omni.Logical.Aabb container, in Omni.Logical.Aabb contained)
        {
            return container.TryGetMinimum(out Omni.Logical.Position3 containerMinimum) &&
                container.TryGetMaximum(out Omni.Logical.Position3 containerMaximum) &&
                contained.TryGetMinimum(out Omni.Logical.Position3 containedMinimum) &&
                contained.TryGetMaximum(out Omni.Logical.Position3 containedMaximum) &&
                containerMinimum.Value.X <= containedMinimum.Value.X &&
                containerMinimum.Value.Y <= containedMinimum.Value.Y &&
                containerMinimum.Value.Z <= containedMinimum.Value.Z &&
                containerMaximum.Value.X >= containedMaximum.Value.X &&
                containerMaximum.Value.Y >= containedMaximum.Value.Y &&
                containerMaximum.Value.Z >= containedMaximum.Value.Z;
        }

        private static bool TryCollectNode<T>(
            RadialBakeSpatialNode[] nodes,
            int[] staticEntryOrder,
            Omni.Rendering.Radial.BakeEntry[] entries,
            int nodeIndex,
            ref T evaluator,
            List<int> candidateEntryIndices)
            where T : struct, IRadialBakeSpatialRelationEvaluator
        {
            if (nodeIndex < 0 || nodeIndex >= nodes.Length ||
                !nodes[nodeIndex].TryGetBounds(out Omni.Logical.Aabb nodeBounds))
            {
                return false;
            }

            RadialBakeSpatialRelation relation = evaluator.Evaluate(in nodeBounds);
            if (relation == RadialBakeSpatialRelation.Outside)
            {
                return true;
            }

            RadialBakeSpatialNode node = nodes[nodeIndex];
            if (relation != RadialBakeSpatialRelation.Intersecting)
            {
                AppendOrderRange(
                    staticEntryOrder,
                    node.FirstStaticEntryOrderIndex,
                    node.StaticEntryCount,
                    candidateEntryIndices);
                return true;
            }

            if (node.IsLeaf)
            {
                return TryCollectIntersectingLeafEntries(
                    staticEntryOrder,
                    entries,
                    in node,
                    ref evaluator,
                    candidateEntryIndices);
            }

            return TryCollectNode(
                       nodes,
                       staticEntryOrder,
                       entries,
                       node.LeftChildIndex,
                       ref evaluator,
                       candidateEntryIndices) &&
                TryCollectNode(
                    nodes,
                    staticEntryOrder,
                    entries,
                    node.RightChildIndex,
                    ref evaluator,
                    candidateEntryIndices);
        }

        /// <summary>
        /// 交差した葉をEntry境界まで精査します。確実なOutsideだけを除外し、
        /// Indeterminateを含む他の関係は可視候補へ残します。
        /// </summary>
        private static bool TryCollectIntersectingLeafEntries<T>(
            int[] staticEntryOrder,
            Omni.Rendering.Radial.BakeEntry[] entries,
            in RadialBakeSpatialNode leaf,
            ref T evaluator,
            List<int> candidateEntryIndices)
            where T : struct, IRadialBakeSpatialRelationEvaluator
        {
            int first = leaf.FirstStaticEntryOrderIndex;
            int count = leaf.StaticEntryCount;
            if (first < 0 || count <= 0 || first > staticEntryOrder.Length - count)
            {
                return false;
            }

            int end = first + count;
            for (int orderIndex = first; orderIndex < end; orderIndex++)
            {
                int entryIndex = staticEntryOrder[orderIndex];
                if (entryIndex < 0 || entryIndex >= entries.Length ||
                    !entries[entryIndex].TryGetBounds(out Omni.Logical.Aabb entryBounds))
                {
                    return false;
                }

                if (evaluator.Evaluate(in entryBounds) != RadialBakeSpatialRelation.Outside)
                {
                    candidateEntryIndices.Add(entryIndex);
                }
            }

            return true;
        }

        private static void AppendOrderRange(
            int[] staticEntryOrder,
            int firstEntryOrderIndex,
            int staticEntryCount,
            List<int> candidateEntryIndices)
        {
            int end = firstEntryOrderIndex + staticEntryCount;
            for (int orderIndex = firstEntryOrderIndex; orderIndex < end; orderIndex++)
            {
                candidateEntryIndices.Add(staticEntryOrder[orderIndex]);
            }
        }

        private static void AppendIndices(int[] source, List<int> destination)
        {
            for (int index = 0; index < source.Length; index++)
            {
                destination.Add(source[index]);
            }
        }

        private static void AppendAllStaticEntryIndices(
            Omni.Rendering.Radial.BakeData data,
            List<int> destination)
        {
            if (data == null)
            {
                return;
            }

            Omni.Rendering.Radial.BakeEntry[] entries = data.Entries;
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                if (entries[entryIndex].IsStatic)
                {
                    destination.Add(entryIndex);
                }
            }
        }

        private static void AppendAllDynamicEntryIndices(
            Omni.Rendering.Radial.BakeData data,
            List<int> destination)
        {
            if (data == null)
            {
                return;
            }

            Omni.Rendering.Radial.BakeEntry[] entries = data.Entries;
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                if (!entries[entryIndex].IsStatic)
                {
                    destination.Add(entryIndex);
                }
            }
        }
    }
}
