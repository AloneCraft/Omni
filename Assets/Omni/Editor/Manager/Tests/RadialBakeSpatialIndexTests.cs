using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni.Bake;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial Bake の決定的空間索引が、破損時も可視側へ倒れつつ
    /// 静的候補だけを安全に絞り込むことを確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialBakeSpatialIndexTests
    {
        private readonly List<UnityEngine.Object> m_CreatedObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (int index = this.m_CreatedObjects.Count - 1; index >= 0; index--)
            {
                if (this.m_CreatedObjects[index] != null)
                {
                    UnityEngine.Object.DestroyImmediate(this.m_CreatedObjects[index]);
                }
            }

            this.m_CreatedObjects.Clear();
        }

        [Test]
        public void Build_SameEntries_ProducesBitStableIndex()
        {
            RadialBakeEntry[] entries = CreateStaticEntries(65, axis => axis.ToString());

            RadialBakeSpatialIndex first = RadialBakeSpatialIndexBuilder.Build(entries);
            RadialBakeSpatialIndex second = RadialBakeSpatialIndexBuilder.Build(entries);

            Assert.That(second.ContentFingerprint, Is.EqualTo(first.ContentFingerprint));
            Assert.That(second.StaticEntryOrder, Is.EqualTo(first.StaticEntryOrder));
            Assert.That(second.FallbackEntryIndices, Is.EqualTo(first.FallbackEntryIndices));
            Assert.That(second.SpatialNodes.Length, Is.EqualTo(first.SpatialNodes.Length));
            for (int index = 0; index < first.SpatialNodes.Length; index++)
            {
                RadialBakeSpatialNode expected = first.SpatialNodes[index];
                RadialBakeSpatialNode actual = second.SpatialNodes[index];
                Assert.That(actual.LogicalBounds.TryGetValue(out LogicalAabb actualBounds), Is.True);
                Assert.That(expected.LogicalBounds.TryGetValue(out LogicalAabb expectedBounds), Is.True);
                Assert.That(actualBounds, Is.EqualTo(expectedBounds));
                Assert.That(actual.LeftChildIndex, Is.EqualTo(expected.LeftChildIndex));
                Assert.That(actual.RightChildIndex, Is.EqualTo(expected.RightChildIndex));
                Assert.That(actual.FirstStaticEntryOrderIndex, Is.EqualTo(expected.FirstStaticEntryOrderIndex));
                Assert.That(actual.StaticEntryCount, Is.EqualTo(expected.StaticEntryCount));
                Assert.That(actual.SplitAxis, Is.EqualTo(expected.SplitAxis));
                Assert.That(actual.IsLeaf, Is.EqualTo(expected.IsLeaf));
            }
        }

        [Test]
        public void Build_EqualMaximumSpread_UsesXAxisBeforeYAxis()
        {
            var entries = new RadialBakeEntry[33];
            for (int index = 0; index < entries.Length; index++)
            {
                entries[index] = StaticEntry(index.ToString(), index.ToString(), "0");
            }

            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);

            Assert.That(spatialIndex.SpatialNodes, Is.Not.Empty);
            Assert.That(spatialIndex.SpatialNodes[0].SplitAxis, Is.EqualTo(RadialBakeSpatialAxis.X));
        }

        [Test]
        public void Build_EqualMaximumSpread_UsesYAxisBeforeZAxis()
        {
            var entries = new RadialBakeEntry[33];
            for (int index = 0; index < entries.Length; index++)
            {
                entries[index] = StaticEntry("0", index.ToString(), index.ToString());
            }

            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);

            Assert.That(spatialIndex.SpatialNodes, Is.Not.Empty);
            Assert.That(spatialIndex.SpatialNodes[0].SplitAxis, Is.EqualTo(RadialBakeSpatialAxis.Y));
        }

        [Test]
        public void Build_EqualCentres_UsesStableEntryIdTieBreak()
        {
            var entries = new RadialBakeEntry[33];
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                entries[entryIndex] = StaticEntry("0", "0", "0");
            }

            RadialBakeSpatialIndex index = RadialBakeSpatialIndexBuilder.Build(entries);

            Assert.That(index.StaticEntryOrder, Has.Length.EqualTo(entries.Length));
            for (int orderIndex = 0; orderIndex < index.StaticEntryOrder.Length; orderIndex++)
            {
                Assert.That(index.StaticEntryOrder[orderIndex], Is.EqualTo(orderIndex));
            }
        }

        [Test]
        public void Build_OverLeafCapacity_SplitsAtMedianAndBoundsLeavesTo32Entries()
        {
            RadialBakeSpatialIndex index = RadialBakeSpatialIndexBuilder.Build(
                CreateStaticEntries(65, value => value.ToString()));

            Assert.That(index.SpatialNodes, Is.Not.Empty);
            Assert.That(index.SpatialNodes[0].StaticEntryCount, Is.EqualTo(65));
            Assert.That(index.StaticEntryOrder, Has.Length.EqualTo(65));
            RadialBakeSpatialNode root = index.SpatialNodes[0];
            Assert.That(index.SpatialNodes[root.LeftChildIndex].StaticEntryCount, Is.EqualTo(32));
            Assert.That(index.SpatialNodes[root.RightChildIndex].StaticEntryCount, Is.EqualTo(33));

            int coveredEntries = 0;
            for (int nodeIndex = 0; nodeIndex < index.SpatialNodes.Length; nodeIndex++)
            {
                RadialBakeSpatialNode node = index.SpatialNodes[nodeIndex];
                if (!node.IsLeaf)
                {
                    continue;
                }

                Assert.That(node.StaticEntryCount, Is.InRange(1, RadialBakeSpatialIndexBuilder.LeafEntryCapacity));
                coveredEntries += node.StaticEntryCount;
            }

            Assert.That(coveredEntries, Is.EqualTo(65));
        }

        [Test]
        public void Build_OddLogicalSpan_UsesConservativeParentBounds()
        {
            LogicalScalar quantum = new LogicalScalar(LogicalIntRaw.One);
            var entries = new RadialBakeEntry[33];
            for (int index = 0; index < entries.Length; index++)
            {
                LogicalScalar x = index % 2 == 0 ? LogicalScalar.Zero : quantum;
                Assert.That(
                    LogicalAabb.TryCreate(
                        new LogicalPosition3(new LogicalVector3(
                            x,
                            LogicalScalar.Zero,
                            LogicalScalar.Zero)),
                        LogicalVector3.Zero,
                        out LogicalAabb bounds),
                    Is.True);
                entries[index] = new RadialBakeEntry
                {
                    IsStatic = true,
                    FarFieldGroup = -1,
                    LogicalBounds = RadialLogicalAabb.From(bounds),
                };
            }

            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);

            Assert.That(spatialIndex.SpatialNodes[0].TryGetLogicalBounds(out LogicalAabb rootBounds), Is.True);
            Assert.That(rootBounds.TryGetMaximum(out LogicalPosition3 maximum), Is.True);
            Assert.That(maximum.Value.X, Is.GreaterThanOrEqualTo(quantum));
        }

        [Test]
        public void CollectStaticCandidates_ExcludesOnlyOutsideAndKeepsFallbackVisible()
        {
            RadialBakeEntry[] entries =
            {
                StaticEntry("0", "0", "0"),
                StaticEntry("10", "0", "0"),
                new RadialBakeEntry { IsStatic = true, FarFieldGroup = -1 },
                DynamicEntry("5", "0", "0"),
            };
            (RadialBakeData data, RadialBakeBinding binding) = this.CreateBinding(entries);
            var candidates = new List<int>();
            var evaluator = new PositiveXOutsideEvaluator();

            RadialBakeSpatialQueryResult result =
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    binding, ref evaluator, candidates);

            Assert.That(result, Is.EqualTo(RadialBakeSpatialQueryResult.Indexed));
            Assert.That(candidates, Is.EquivalentTo(new[] { 0, 2 }));
            Assert.That(candidates, Has.None.EqualTo(1));
            Assert.That(candidates, Has.None.EqualTo(3));
            Assert.That(data.FallbackEntryIndices, Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void CollectDynamicLiveSet_ExcludesStaticSpatialEntries()
        {
            RadialBakeEntry[] entries =
            {
                StaticEntry("0", "0", "0"),
                DynamicEntry("1", "0", "0"),
                DynamicEntry("2", "0", "0"),
            };
            (_, RadialBakeBinding binding) = this.CreateBinding(entries);
            var candidates = new List<int>();

            RadialBakeSpatialQueryResult result =
                RadialBakeSpatialQuery.CollectDynamicLiveEntryIndices(binding, candidates);

            Assert.That(result, Is.EqualTo(RadialBakeSpatialQueryResult.Indexed));
            Assert.That(candidates, Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void CollectStaticCandidates_LegacyOrIncompleteSchema_FailsOpen()
        {
            RadialBakeEntry[] entries =
            {
                StaticEntry("0", "0", "0"),
                StaticEntry("10", "0", "0"),
                DynamicEntry("20", "0", "0"),
            };
            RadialBakeData legacyData = ScriptableObject.CreateInstance<RadialBakeData>();
            this.m_CreatedObjects.Add(legacyData);
            legacyData.SetData(
                string.Empty,
                RadialSettings.Default,
                EmptyBounds(),
                false,
                "scene-hash",
                entries,
                Array.Empty<RadialFarFieldGroup>());
            SetSchemaVersion(legacyData, 0);
            RadialBakeBinding legacyBinding = this.CreateBindingHost(entries, legacyData);
            var candidates = new List<int>();
            var evaluator = new AlwaysOutsideEvaluator();

            RadialBakeSpatialQueryResult legacyResult =
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    legacyBinding, ref evaluator, candidates);

            Assert.That(legacyData.SchemaVersion, Is.EqualTo(0));
            Assert.That(legacyResult, Is.EqualTo(RadialBakeSpatialQueryResult.FailOpen));
            Assert.That(candidates, Is.EqualTo(new[] { 0, 1 }));

            candidates.Clear();
            RadialBakeData incompleteData = ScriptableObject.CreateInstance<RadialBakeData>();
            this.m_CreatedObjects.Add(incompleteData);
            incompleteData.SetData(
                string.Empty,
                RadialSettings.Default,
                EmptyBounds(),
                false,
                "scene-hash",
                entries,
                Array.Empty<RadialFarFieldGroup>());
            RadialBakeBinding incompleteBinding = this.CreateBindingHost(entries, incompleteData);

            RadialBakeSpatialQueryResult incompleteResult =
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    incompleteBinding, ref evaluator, candidates);

            Assert.That(incompleteData.SchemaVersion, Is.EqualTo(RadialBakeData.CurrentSchemaVersion));
            Assert.That(incompleteResult, Is.EqualTo(RadialBakeSpatialQueryResult.FailOpen));
            Assert.That(candidates, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void CollectStaticCandidates_FingerprintMismatch_FailsOpen()
        {
            RadialBakeEntry[] before =
            {
                StaticEntry("0", "0", "0"),
                StaticEntry("10", "0", "0"),
            };
            (RadialBakeData data, RadialBakeBinding binding) = this.CreateBinding(before);
            RadialBakeSpatialIndex originalIndex = RadialBakeSpatialIndexBuilder.Build(before);
            RadialBakeEntry[] after =
            {
                StaticEntry("0", "0", "0"),
                StaticEntry("20", "0", "0"),
            };
            data.SetData(
                string.Empty,
                RadialSettings.Default,
                EmptyBounds(),
                false,
                "scene-hash",
                after,
                Array.Empty<RadialFarFieldGroup>(),
                in originalIndex);
            var candidates = new List<int>();
            var evaluator = new AlwaysOutsideEvaluator();

            RadialBakeSpatialQueryResult result =
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    binding, ref evaluator, candidates);

            Assert.That(data.SpatialContentFingerprint, Is.EqualTo(originalIndex.ContentFingerprint));
            Assert.That(result, Is.EqualTo(RadialBakeSpatialQueryResult.FailOpen));
            Assert.That(candidates, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void SetData_WithSpatialIndex_CommitsSchemaAndSpatialPayloadTogether()
        {
            RadialBakeEntry[] entries =
            {
                StaticEntry("0", "0", "0"),
                new RadialBakeEntry { IsStatic = true, FarFieldGroup = -1 },
                DynamicEntry("3", "0", "0"),
            };
            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);
            RadialBakeData data = ScriptableObject.CreateInstance<RadialBakeData>();
            this.m_CreatedObjects.Add(data);

            data.SetData(
                "scene-guid",
                RadialSettings.Default,
                EmptyBounds(),
                false,
                "scene-hash",
                entries,
                Array.Empty<RadialFarFieldGroup>(),
                in spatialIndex);

            Assert.That(data.SchemaVersion, Is.EqualTo(RadialBakeData.CurrentSchemaVersion));
            Assert.That(data.SpatialContentFingerprint, Is.EqualTo(spatialIndex.ContentFingerprint));
            Assert.That(data.SpatialNodes, Is.EqualTo(spatialIndex.SpatialNodes));
            Assert.That(data.StaticEntryOrder, Is.EqualTo(spatialIndex.StaticEntryOrder));
            Assert.That(data.FallbackEntryIndices, Is.EqualTo(spatialIndex.FallbackEntryIndices));
        }

        [Test]
        public void ValidatedContext_BindingRevisionChanged_FailsOpenWithoutUsingOldBvh()
        {
            RadialBakeEntry[] entries = CreateStaticEntries(65, value => value.ToString());
            (RadialBakeData data, RadialBakeBinding binding) = this.CreateBinding(entries);
            Assert.That(
                RadialBakeSpatialQuery.TryCreateValidatedContext(
                    binding, out RadialBakeSpatialQueryContext context),
                Is.True);
            var renderers = new Renderer[binding.RendererCount];
            for (int index = 0; index < renderers.Length; index++)
            {
                renderers[index] = binding.GetRenderer(index);
            }

            binding.SetData(data, renderers);
            var evaluator = new AlwaysOutsideEvaluator();
            var candidates = new List<int>(entries.Length);

            RadialBakeSpatialQueryResult result =
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    in context, ref evaluator, candidates);

            Assert.That(context.IsCurrent, Is.False);
            Assert.That(result, Is.EqualTo(RadialBakeSpatialQueryResult.FailOpen));
            Assert.That(candidates, Is.EqualTo(CreateSequentialIndices(entries.Length)));
        }

        [Test]
        public void ValidatedContext_HotQuery_AfterWarmup_AllocatesZeroBytes()
        {
            RadialBakeEntry[] entries = CreateStaticEntries(65, value => value.ToString());
            (_, RadialBakeBinding binding) = this.CreateBinding(entries);
            Assert.That(
                RadialBakeSpatialQuery.TryCreateValidatedContext(
                    binding, out RadialBakeSpatialQueryContext context),
                Is.True);
            var evaluator = new AlwaysOutsideEvaluator();
            var candidates = new List<int>(entries.Length);
            for (int warmup = 0; warmup < 8; warmup++)
            {
                RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                    in context, ref evaluator, candidates);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 100; iteration++)
            {
                RadialBakeSpatialQueryResult result =
                    RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                        in context, ref evaluator, candidates);
                if (result != RadialBakeSpatialQueryResult.Indexed)
                {
                    Assert.Fail("検証済みcontextがhot query中に陳腐化しました。");
                }
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.Zero);
        }

        private static int[] CreateSequentialIndices(int count)
        {
            var result = new int[count];
            for (int index = 0; index < count; index++)
            {
                result[index] = index;
            }

            return result;
        }

        private (RadialBakeData Data, RadialBakeBinding Binding) CreateBinding(RadialBakeEntry[] entries)
        {
            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);
            RadialBakeData data = ScriptableObject.CreateInstance<RadialBakeData>();
            this.m_CreatedObjects.Add(data);
            data.SetData(
                string.Empty,
                RadialSettings.Default,
                EmptyBounds(),
                false,
                "scene-hash",
                entries,
                Array.Empty<RadialFarFieldGroup>(),
                in spatialIndex);
            RadialBakeBinding binding = this.CreateBindingHost(entries, data);
            return (data, binding);
        }

        private RadialBakeBinding CreateBindingHost(
            RadialBakeEntry[] entries,
            RadialBakeData data)
        {
            var host = new GameObject("Radial Bake Spatial Binding");
            this.m_CreatedObjects.Add(host);
            var renderers = new Renderer[entries.Length];
            for (int index = 0; index < renderers.Length; index++)
            {
                var rendererObject = new GameObject($"Radial Bake Spatial Renderer {index}");
                this.m_CreatedObjects.Add(rendererObject);
                renderers[index] = rendererObject.AddComponent<MeshRenderer>();
            }

            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();
            binding.SetData(data, renderers);
            return binding;
        }

        private static RadialBakeEntry[] CreateStaticEntries(
            int count,
            Func<int, string> coordinate)
        {
            var entries = new RadialBakeEntry[count];
            for (int index = 0; index < count; index++)
            {
                entries[index] = StaticEntry(coordinate(index), "0", "0");
            }

            return entries;
        }

        private static RadialBakeEntry StaticEntry(string x, string y, string z)
        {
            return new RadialBakeEntry
            {
                IsStatic = true,
                FarFieldGroup = -1,
                LogicalBounds = RadialLogicalAabb.From(CreateBounds(x, y, z)),
            };
        }

        private static RadialBakeEntry DynamicEntry(string x, string y, string z)
        {
            return new RadialBakeEntry
            {
                IsStatic = false,
                FarFieldGroup = -1,
                LogicalBounds = RadialLogicalAabb.From(CreateBounds(x, y, z)),
            };
        }

        private static LogicalAabb EmptyBounds()
        {
            return CreateBounds("0", "0", "0", "0", "0", "0");
        }

        private static LogicalAabb CreateBounds(string x, string y, string z)
        {
            return CreateBounds(x, y, z, "0.5", "0.5", "0.5");
        }

        private static LogicalAabb CreateBounds(
            string x,
            string y,
            string z,
            string extentX,
            string extentY,
            string extentZ)
        {
            Assert.That(
                LogicalAabb.TryCreate(
                    new LogicalPosition3(new LogicalVector3(
                        Scalar(x), Scalar(y), Scalar(z))),
                    new LogicalVector3(
                        Scalar(extentX), Scalar(extentY), Scalar(extentZ)),
                    out LogicalAabb bounds),
                Is.True);
            return bounds;
        }

        private static LogicalScalar Scalar(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }

        private static void SetSchemaVersion(RadialBakeData data, int schemaVersion)
        {
            FieldInfo field = typeof(RadialBakeData).GetField(
                "m_SchemaVersion",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(data, schemaVersion);
        }

        private struct PositiveXOutsideEvaluator : IRadialBakeSpatialRelationEvaluator
        {
            public RadialBakeSpatialRelation Evaluate(in LogicalAabb bounds)
            {
                Assert.That(bounds.TryGetMinimum(out LogicalPosition3 minimum), Is.True);
                return minimum.Value.X > LogicalScalar.Zero
                    ? RadialBakeSpatialRelation.Outside
                    : RadialBakeSpatialRelation.Intersecting;
            }
        }

        private struct AlwaysOutsideEvaluator : IRadialBakeSpatialRelationEvaluator
        {
            public RadialBakeSpatialRelation Evaluate(in LogicalAabb bounds)
            {
                return RadialBakeSpatialRelation.Outside;
            }
        }
    }
}
