using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor.AxisTests;

namespace Omni.Verification.Tests
{
    /// <summary>因子の制約・網羅・再現性を、生成されたケースから確認する。</summary>
    public sealed class ComparisonCaseGeneratorTests
    {
        [Test]
        public void PairwiseCoversOnlyTuplesWithAValidCompletion()
        {
            ComparisonFactor[] factors = Binary("A", "B", "C");
            bool Allows(IReadOnlyDictionary<string, string> row) =>
                !Has(row, "A", "0") || !Has(row, "B", "0") || !row.ContainsKey("C");

            // A=0/B=0 を部分割当としては許すが、どの C を加えても禁止する。
            ComparisonCoverage coverage = ComparisonCaseGenerator.Generate(factors, 2, Allows);
            string[] expected =
            {
                "A:0|B:1", "A:1|B:0", "A:1|B:1",
                "A:0|C:0", "A:0|C:1", "A:1|C:0", "A:1|C:1",
                "B:0|C:0", "B:0|C:1", "B:1|C:0", "B:1|C:1",
            };
            Assert.That(coverage.RequiredTuples.Select(Key), Is.EquivalentTo(expected));
            Assert.That(coverage.CoveredTuples.Select(Key), Is.EquivalentTo(expected));
            Assert.That(coverage.Cases.All(Allows), Is.True);
            var actual = new HashSet<string>();
            foreach (IReadOnlyDictionary<string, string> row in coverage.Cases)
            {
                actual.Add($"A:{row["A"]}|B:{row["B"]}");
                actual.Add($"A:{row["A"]}|C:{row["C"]}");
                actual.Add($"B:{row["B"]}|C:{row["C"]}");
            }
            Assert.That(actual, Is.EquivalentTo(expected));
        }

        [Test]
        public void KeepsExistingRowsAndFillsNewAxesWithTheFirstValidValue()
        {
            ComparisonFactor[] factors = Binary("A", "B", "C");
            var existing = new[] { new Dictionary<string, string> { ["A"] = "1", ["B"] = "0" } };
            bool Allows(IReadOnlyDictionary<string, string> row) =>
                !(Has(row, "A", "1") && Has(row, "B", "0") && Has(row, "C", "0"));

            ComparisonCoverage first = ComparisonCaseGenerator.Generate(factors, 2, Allows, existing);
            Assert.That(Key(first.Cases[0]), Is.EqualTo("A:1|B:0|C:1"));
            ComparisonCoverage repeated = ComparisonCaseGenerator.Generate(factors, 2, Allows, first.Cases);
            Assert.That(repeated.Cases.Select(Key), Is.EqualTo(first.Cases.Select(Key)));
        }

        [TestCase(1, 10)]
        [TestCase(3, 80)]
        [TestCase(4, 80)]
        public void CoversSpecifiedStrength(int strength, int expectedTuples)
        {
            ComparisonCoverage result = ComparisonCaseGenerator.Generate(Binary("A", "B", "C", "D", "E"), strength);
            Assert.That(result.Required, Is.EqualTo(expectedTuples));
            Assert.That(result.Covered, Is.EqualTo(expectedTuples));
            Assert.That(result.RequiredTuples.All(tuple => tuple.Count == strength), Is.True);
            Assert.That(result.RequiredTuples.All(tuple => result.Cases.Any(row =>
                tuple.All(choice => Has(row, choice.Key, choice.Value)))), Is.True);
        }

        [Test]
        public void ManyFactorsCoverPairsWithFarFewerCasesThanAllCombinations()
        {
            ComparisonFactor[] factors = Binary(Enumerable.Range(0, 25).Select(index => $"F{index:D2}").ToArray());
            ComparisonCoverage result = ComparisonCaseGenerator.Generate(factors, 2);
            Assert.That(result.Required, Is.EqualTo(1200));
            Assert.That(result.Covered, Is.EqualTo(1200));
            Assert.That(result.Cases.Count, Is.LessThan(100));
        }

        [Test]
        public void RandomReturnsOnlyDistinctAllowedRowsAndReplaysASeed()
        {
            ComparisonFactor[] factors = Binary("A", "B", "C");
            bool Allows(IReadOnlyDictionary<string, string> row) => !Has(row, "C", "1");
            var first = ComparisonCaseGenerator.Random(factors, 9, 204, Allows);
            var second = ComparisonCaseGenerator.Random(factors, 9, 204, Allows);
            Assert.That(first.Select(Key), Is.EqualTo(second.Select(Key)));
            Assert.That(first.Select(Key).Distinct().Count(), Is.EqualTo(4));
            Assert.That(first.Count, Is.EqualTo(4));
            Assert.That(first.All(Allows), Is.True);
        }

        [Test]
        public void ImpossibleConstraintsHaveNoCoverageAndRejectInvalidExistingRows()
        {
            ComparisonFactor[] factors = Binary("A");
            ComparisonCoverage coverage = ComparisonCaseGenerator.Generate(factors, 2, _ => false);
            Assert.That(coverage.Cases, Is.Empty);
            Assert.That(coverage.Required, Is.Zero);
            Assert.That(coverage.Covered, Is.Zero);
            Assert.Throws<ArgumentException>(() => ComparisonCaseGenerator.Generate(factors, 1, _ => false,
                new[] { new Dictionary<string, string> { ["A"] = "0" } }));
        }

        [Test]
        public void ExcessiveTupleCountFailsBeforeExploringConstraints()
        {
            var levels = Enumerable.Range(0, 400).Select(index => index.ToString());
            var factors = new[] { new ComparisonFactor("A", levels), new ComparisonFactor("B", levels) };
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                ComparisonCaseGenerator.Generate(factors, 2, _ => throw new Exception("unexpected search")));
            Assert.That(error.Message, Does.Contain("件を超えます"));
        }

        private static ComparisonFactor[] Binary(params string[] ids) =>
            ids.Select(id => new ComparisonFactor(id, new[] { "0", "1" })).ToArray();

        private static bool Has(IReadOnlyDictionary<string, string> row, string id, string value) =>
            row.TryGetValue(id, out string current) && current == value;

        private static string Key(IReadOnlyDictionary<string, string> row) =>
            string.Join("|", row.OrderBy(choice => choice.Key, StringComparer.Ordinal)
                .Select(choice => $"{choice.Key}:{choice.Value}"));
    }
}
