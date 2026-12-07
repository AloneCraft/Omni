using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>変更されない識別子と、既定値を先頭にした選択肢を持つテスト因子。</summary>
    public sealed class ComparisonFactor
    {
        public ComparisonFactor(string id, IEnumerable<string> values)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("因子 ID が必要です。", nameof(id));
            if (values == null) throw new ArgumentNullException(nameof(values));
            string[] options = values.ToArray();
            if (options.Length == 0 || options.Any(string.IsNullOrWhiteSpace) ||
                options.Distinct(StringComparer.Ordinal).Count() != options.Length)
                throw new ArgumentException("因子には重複や空欄のない選択肢が必要です。 " + id, nameof(values));
            Id = id;
            Values = Array.AsReadOnly(options);
        }

        public string Id { get; }
        public IReadOnlyList<string> Values { get; }
    }

    /// <summary>生成した個別ケースと、要求・網羅した選択肢タプル。</summary>
    public sealed class ComparisonCoverage
    {
        internal ComparisonCoverage(List<IReadOnlyDictionary<string, string>> cases,
            List<IReadOnlyDictionary<string, string>> required, List<IReadOnlyDictionary<string, string>> covered)
        {
            Cases = cases.AsReadOnly();
            RequiredTuples = required.AsReadOnly();
            CoveredTuples = covered.AsReadOnly();
        }

        public IReadOnlyList<IReadOnlyDictionary<string, string>> Cases { get; }
        public IReadOnlyList<IReadOnlyDictionary<string, string>> RequiredTuples { get; }
        public IReadOnlyList<IReadOnlyDictionary<string, string>> CoveredTuples { get; }
        public int Required => RequiredTuples.Count;
        public int Covered => CoveredTuples.Count;
    }

    /// <summary>制約を満たす選択肢タプルを求め、複数のタプルを一つのケースで網羅する。</summary>
    public static class ComparisonCaseGenerator
    {
        private const int MaximumCandidateTuples = 100_000;
        private const int MaximumSearchNodes = 10_000_000;
        private const int MaximumCases = 10_000;
        private const int MaximumFactors = 128;
        private const int CompletionSamples = 4;

        /// <summary>
        /// 有効な指定次数のタプルをすべて網羅する。既存ケースの選択肢は固定し、追加因子を補完する。
        /// 制約は未選択のキーを許容し、与えられた部分割当が完成不能だと確定した場合だけ false を返す。
        /// </summary>
        public static ComparisonCoverage Generate(IReadOnlyList<ComparisonFactor> factors, int strength,
            Func<IReadOnlyDictionary<string, string>, bool> allowsPartial = null,
            IEnumerable<IReadOnlyDictionary<string, string>> existing = null)
        {
            ValidateFactors(factors);
            if (strength < 1 || strength > 4) throw new ArgumentOutOfRangeException(nameof(strength));

            var cases = new List<IReadOnlyDictionary<string, string>>();
            var required = new List<IReadOnlyDictionary<string, string>>();
            var covered = new List<IReadOnlyDictionary<string, string>>();
            if (factors.Count == 0) return new ComparisonCoverage(cases, required, covered);

            List<ComparisonFactor[]> groups = MakeGroups(factors, Math.Min(strength, factors.Count));
            var search = new CompletionSearch(factors, allowsPartial);
            var requirements = new List<Requirement>();
            var remaining = new HashSet<(int Group, string Values)>();
            for (int group = 0; group < groups.Count; group++)
            {
                var selection = new Dictionary<string, string>(StringComparer.Ordinal);
                CollectRequirements(groups[group], group, 0, selection, search, requirements, remaining);
            }

            int rowNumber = 0;
            if (existing != null)
            {
                foreach (IReadOnlyDictionary<string, string> row in existing)
                {
                    rowNumber++;
                    ValidateExisting(factors, row, rowNumber);
                    IReadOnlyDictionary<string, string> completed = search.Complete(row);
                    if (completed == null)
                        throw new ArgumentException($"既存のケース {rowNumber} は現在の制約で補完できません。", nameof(existing));
                    AddCase(cases, completed, groups, remaining);
                }
            }

            // 未網羅のタプルが必ず入る候補を、異なる値順で少数だけ試して被覆数を比べる。
            var alternatives = new System.Random(0);
            foreach (Requirement requirement in requirements)
            {
                if (!remaining.Contains(requirement.Key)) continue;
                IReadOnlyDictionary<string, string> best = search.Complete(requirement.Selection);
                int bestScore = CountNewTuples(best, groups, remaining);
                for (int attempt = 1; attempt < CompletionSamples && bestScore < remaining.Count; attempt++)
                {
                    IReadOnlyDictionary<string, string> candidate = search.Complete(requirement.Selection, alternatives);
                    int score = CountNewTuples(candidate, groups, remaining);
                    if (score <= bestScore) continue;
                    best = candidate;
                    bestScore = score;
                }
                AddCase(cases, best, groups, remaining);
            }

            foreach (Requirement requirement in requirements)
            {
                required.Add(requirement.Selection);
                if (!remaining.Contains(requirement.Key)) covered.Add(requirement.Selection);
            }
            return new ComparisonCoverage(cases, required, covered);
        }

        /// <summary>シードで決まる順序で、制約を満たす重複のないケースを指定数まで返す。</summary>
        public static IReadOnlyList<IReadOnlyDictionary<string, string>> Random(IReadOnlyList<ComparisonFactor> factors,
            int count, int seed, Func<IReadOnlyDictionary<string, string>, bool> allowsPartial = null)
        {
            ValidateFactors(factors);
            if (count < 0 || count > MaximumCases) throw new ArgumentOutOfRangeException(nameof(count));
            var cases = new List<IReadOnlyDictionary<string, string>>();
            if (factors.Count == 0) return cases.AsReadOnly();

            var search = new CompletionSearch(factors, allowsPartial);
            var random = new System.Random(seed);
            var initial = new Dictionary<string, string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (cases.Count < count)
            {
                IReadOnlyDictionary<string, string> row = search.Complete(initial, random,
                    candidate => seen.Add(ValuesKey(factors, candidate)));
                if (row == null) break;
                cases.Add(row);
            }
            return cases.AsReadOnly();
        }

        private static void ValidateFactors(IReadOnlyList<ComparisonFactor> factors)
        {
            if (factors == null) throw new ArgumentNullException(nameof(factors));
            if (factors.Count > MaximumFactors)
                throw new ArgumentException($"テスト因子は {MaximumFactors:N0} 件まで指定できます。", nameof(factors));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ComparisonFactor factor in factors)
                if (factor == null || !ids.Add(factor.Id))
                    throw new ArgumentException("因子に空欄または重複した ID があります。", nameof(factors));
        }

        private static void ValidateExisting(IReadOnlyList<ComparisonFactor> factors,
            IReadOnlyDictionary<string, string> row, int rowNumber)
        {
            if (row == null) throw new ArgumentException($"既存のケース {rowNumber} が空です。", nameof(row));
            foreach (KeyValuePair<string, string> selection in row)
            {
                ComparisonFactor factor = factors.FirstOrDefault(item => item.Id == selection.Key);
                if (factor == null || !factor.Values.Contains(selection.Value, StringComparer.Ordinal))
                    throw new ArgumentException($"既存のケース {rowNumber} に未知の選択があります。 {selection.Key}={selection.Value}", nameof(row));
            }
        }

        private static List<ComparisonFactor[]> MakeGroups(IReadOnlyList<ComparisonFactor> factors, int strength)
        {
            var groups = new List<ComparisonFactor[]>();
            int[] indexes = Enumerable.Range(0, strength).ToArray();
            long candidates = 0;
            while (true)
            {
                var group = new ComparisonFactor[strength];
                long combinations = 1;
                for (int i = 0; i < strength; i++)
                {
                    group[i] = factors[indexes[i]];
                    combinations *= group[i].Values.Count;
                    if (combinations + candidates > MaximumCandidateTuples)
                        throw new InvalidOperationException($"検査するタプルが {MaximumCandidateTuples:N0} 件を超えます。対象因子か次数を絞ってください。");
                }
                candidates += combinations;
                groups.Add(group);

                int position = indexes.Length - 1;
                while (position >= 0 && indexes[position] == factors.Count - strength + position) position--;
                if (position < 0) return groups;
                indexes[position]++;
                for (int i = position + 1; i < strength; i++) indexes[i] = indexes[i - 1] + 1;
            }
        }

        private static void CollectRequirements(ComparisonFactor[] group, int groupIndex, int offset,
            Dictionary<string, string> selection, CompletionSearch search, List<Requirement> requirements,
            HashSet<(int Group, string Values)> remaining)
        {
            if (offset == group.Length)
            {
                if (search.CanComplete(selection))
                {
                    var key = (groupIndex, ValuesKey(group, selection));
                    requirements.Add(new Requirement(key, Snapshot(selection)));
                    remaining.Add(key);
                }
                return;
            }
            ComparisonFactor factor = group[offset];
            foreach (string value in factor.Values)
            {
                selection[factor.Id] = value;
                CollectRequirements(group, groupIndex, offset + 1, selection, search, requirements, remaining);
            }
            selection.Remove(factor.Id);
        }

        private static int CountNewTuples(IReadOnlyDictionary<string, string> row, List<ComparisonFactor[]> groups,
            HashSet<(int Group, string Values)> remaining)
        {
            int score = 0;
            for (int i = 0; i < groups.Count; i++)
                if (remaining.Contains((i, ValuesKey(groups[i], row)))) score++;
            return score;
        }

        private static void AddCase(List<IReadOnlyDictionary<string, string>> cases,
            IReadOnlyDictionary<string, string> row, List<ComparisonFactor[]> groups,
            HashSet<(int Group, string Values)> remaining)
        {
            if (cases.Count == MaximumCases)
                throw new InvalidOperationException($"生成するケースが {MaximumCases:N0} 件を超えます。");
            cases.Add(row);
            for (int i = 0; i < groups.Count; i++)
                remaining.Remove((i, ValuesKey(groups[i], row)));
        }

        private static string ValuesKey(IReadOnlyList<ComparisonFactor> ordered, IReadOnlyDictionary<string, string> selected)
        {
            var key = new StringBuilder();
            foreach (ComparisonFactor factor in ordered)
            {
                string value = selected[factor.Id];
                key.Append(value.Length).Append(':').Append(value);
            }
            return key.ToString();
        }

        private static Dictionary<string, string> Copy(IEnumerable<KeyValuePair<string, string>> selection) =>
            new Dictionary<string, string>(selection, StringComparer.Ordinal);

        private static IReadOnlyDictionary<string, string> Snapshot(IEnumerable<KeyValuePair<string, string>> selection) =>
            new ReadOnlyDictionary<string, string>(Copy(selection));

        private readonly struct Requirement
        {
            internal Requirement((int Group, string Values) key, IReadOnlyDictionary<string, string> selection)
            {
                Key = key;
                Selection = selection;
            }

            internal (int Group, string Values) Key { get; }
            internal IReadOnlyDictionary<string, string> Selection { get; }
        }

        private sealed class CompletionSearch
        {
            private readonly IReadOnlyList<ComparisonFactor> m_Factors;
            private readonly Func<IReadOnlyDictionary<string, string>, bool> m_AllowsPartial;
            private int m_Nodes;

            internal CompletionSearch(IReadOnlyList<ComparisonFactor> factors,
                Func<IReadOnlyDictionary<string, string>, bool> allowsPartial)
            {
                m_Factors = factors;
                m_AllowsPartial = allowsPartial;
            }

            internal bool CanComplete(IReadOnlyDictionary<string, string> selection) =>
                Visit(0, Copy(selection), null, _ => true);

            internal IReadOnlyDictionary<string, string> Complete(IReadOnlyDictionary<string, string> selection,
                System.Random random = null, Func<IReadOnlyDictionary<string, string>, bool> accept = null)
            {
                IReadOnlyDictionary<string, string> result = null;
                Visit(0, Copy(selection), random, candidate =>
                {
                    if (accept != null && !accept(candidate)) return false;
                    result = Snapshot(candidate);
                    return true;
                });
                return result;
            }

            private bool Visit(int index, Dictionary<string, string> selection, System.Random random,
                Func<IReadOnlyDictionary<string, string>, bool> accept)
            {
                if (++m_Nodes > MaximumSearchNodes)
                    throw new InvalidOperationException($"制約を満たすケースの探索が {MaximumSearchNodes:N0} 状態を超えます。対象因子か選択肢を絞ってください。");
                if (m_AllowsPartial != null && !m_AllowsPartial(selection)) return false;
                while (index < m_Factors.Count && selection.ContainsKey(m_Factors[index].Id)) index++;
                if (index == m_Factors.Count) return accept(selection);

                ComparisonFactor factor = m_Factors[index];
                IReadOnlyList<string> options = factor.Values;
                if (random != null && options.Count > 1)
                {
                    string[] shuffled = options.ToArray();
                    for (int i = shuffled.Length - 1; i > 0; i--)
                    {
                        int j = random.Next(i + 1);
                        (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
                    }
                    options = shuffled;
                }

                foreach (string value in options)
                {
                    selection[factor.Id] = value;
                    if (Visit(index + 1, selection, random, accept)) return true;
                }
                selection.Remove(factor.Id);
                return false;
            }
        }
    }
}
