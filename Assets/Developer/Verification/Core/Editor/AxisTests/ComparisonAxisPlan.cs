using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor.AxisTests
{
    internal enum ComparisonGenerationMode { Single, Pairwise, ThreeWay, FourWay, Boundary, Random }

    /// <summary>保存や再実行に使う、軸の選択と有効値のスナップショット。</summary>
    [Serializable]
    internal sealed class ComparisonAxisCase
    {
        public string Id, Description;
        public string Distance, Size, Length, Feature;
        public string Generation;
        public int Seed;
        public ComparisonAxisChoice[] Choices;
    }

    /// <summary>保存済みの軸と値の識別子。</summary>
    [Serializable]
    internal sealed class ComparisonAxisChoice
    {
        public string AxisId, ValueId, Parameter, RawValue, ApplicatorGuid;
    }

    /// <summary>選択した軸の有効ケースと網羅対象を確定します。</summary>
    internal sealed class ComparisonAxisPlan
    {
        internal const double StandardNear = 0.03, StandardFar = 100;
        internal IReadOnlyList<ComparisonAxisCase> Cases { get; private set; }
        internal int Required { get; private set; }
        internal int Covered { get; private set; }
        internal string[] RequiredTuples { get; private set; }
        internal string[] CoveredTuples { get; private set; }

        internal static ComparisonAxisPlan Create(IReadOnlyDictionary<string, string[]> values, ComparisonGenerationMode mode,
            int seed, int randomCount, IReadOnlyList<ComparisonAxisCase> existing = null)
        {
            ComparisonAxisDefinition[] axes = ComparisonAxisDefinition.Discover()
                .Where(axis => !axis.IsObserver && values.ContainsKey(axis.Id)).ToArray();
            if (axes.Length == 0 || axes.Length != values.Count)
                throw new ArgumentException("利用できる軸を少なくとも1つ選んでください。");
            if (axes.Select(axis => axis.Parameter).Distinct(StringComparer.Ordinal).Count() != axes.Length)
                throw new InvalidOperationException("同じパラメータに書き込む軸を同時に選べません。");

            var factors = new List<ComparisonFactor>();
            var options = new Dictionary<string, Dictionary<string, ComparisonAxisValue>>(StringComparer.Ordinal);
            foreach (ComparisonAxisDefinition axis in axes)
            {
                var choices = axis.Values.Where(value => values[axis.Id].Contains(value.Id) &&
                    (mode != ComparisonGenerationMode.Boundary || value.IsBoundary)).ToDictionary(value => value.Id, StringComparer.Ordinal);
                if (choices.Count == 0 && mode == ComparisonGenerationMode.Boundary)
                    choices = axis.Values.Where(value => value.Id == axis.DefaultValueId).ToDictionary(value => value.Id, StringComparer.Ordinal);
                if (choices.Count == 0) throw new InvalidOperationException(axis.Title + "の値を選んでください。");
                options.Add(axis.Id, choices);
                factors.Add(new ComparisonFactor(axis.Id, choices.Keys.OrderBy(id => id != axis.DefaultValueId)));
            }

            bool IsAllowed(IReadOnlyDictionary<string, string> choices)
            {
                if (choices.Any(choice => !options[choice.Key][choice.Value].IsCompatible(choices))) return false;
                return choices.Count < axes.Length || TryMakeCase(axes, options, choices, mode, seed, out _, validateOnly: true);
            }

            int strength = mode switch
            {
                ComparisonGenerationMode.Pairwise => 2,
                ComparisonGenerationMode.ThreeWay => 3,
                ComparisonGenerationMode.FourWay => 4,
                _ => 1
            };
            var previous = existing?.Select(row => (IReadOnlyDictionary<string, string>)row.Choices
                .Where(choice => options.ContainsKey(choice.AxisId))
                .ToDictionary(choice => choice.AxisId, choice => choice.ValueId, StringComparer.Ordinal));
            ComparisonCoverage coverage = ComparisonCaseGenerator.Generate(factors, Math.Min(strength, factors.Count), IsAllowed, previous);
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows = mode == ComparisonGenerationMode.Random
                ? ComparisonCaseGenerator.Random(factors, randomCount, seed, IsAllowed) : coverage.Cases;
            bool IsCovered(IReadOnlyDictionary<string, string> tuple) =>
                rows.Any(row => tuple.All(pair => row.TryGetValue(pair.Key, out string value) && value == pair.Value));
            string FormatTuple(IReadOnlyDictionary<string, string> tuple) =>
                string.Join("|", tuple.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));
            string[] covered = coverage.RequiredTuples.Where(IsCovered).Select(FormatTuple).ToArray();
            return new ComparisonAxisPlan
            {
                Cases = rows.Select(row =>
                {
                    if (!TryMakeCase(axes, options, row, mode, seed, out ComparisonAxisCase testCase))
                        throw new InvalidOperationException("生成されたケースに無効な条件が含まれています。");
                    return testCase;
                }).ToArray(),
                Required = coverage.Required,
                Covered = covered.Length,
                RequiredTuples = coverage.RequiredTuples.Select(FormatTuple).ToArray(),
                CoveredTuples = covered
            };
        }

        private static bool TryMakeCase(ComparisonAxisDefinition[] axes,
            Dictionary<string, Dictionary<string, ComparisonAxisValue>> options, IReadOnlyDictionary<string, string> choices,
            ComparisonGenerationMode mode, int seed, out ComparisonAxisCase testCase, bool validateOnly = false)
        {
            testCase = null;
            ComparisonAxisChoice[] selected = axes.Select(axis =>
            {
                ComparisonAxisValue value = options[axis.Id][choices[axis.Id]];
                return new ComparisonAxisChoice
                {
                    AxisId = axis.Id, ValueId = value.Id, Parameter = axis.Parameter, RawValue = value.RawValue,
                    ApplicatorGuid = axis.Applicator == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(axis.Applicator))
                };
            }).ToArray();
            var parameters = selected.ToDictionary(choice => choice.Parameter, choice => choice.RawValue, StringComparer.Ordinal);
            string[] requiredFeatures = axes.Select((axis, index) => axis.Applicator?.RequiredFeature(selected[index].RawValue))
                .Where(required => !string.IsNullOrEmpty(required)).Distinct(StringComparer.Ordinal).ToArray();
            if (requiredFeatures.Length > 1) return false;
            string feature = parameters.GetValueOrDefault("feature", requiredFeatures.FirstOrDefault() ?? "normal");
            if (requiredFeatures.Length == 1 && requiredFeatures[0] != feature) return false;
            if (axes.Where((axis, index) => axis.Applicator?.SupportsFeature(selected[index].RawValue, feature) == false).Any())
                return false;
            double distance = Parse(parameters.GetValueOrDefault("distance", "0"));
            double size = Parse(parameters.GetValueOrDefault("size", "0"));
            double length = Parse(parameters.GetValueOrDefault("length", "0"));
            if (distance == 0) distance = size > 0 || length > 0 ? Math.Max(size, length) * 6 : 10;
            if (size == 0) size = length > 0 ? length : distance * 0.18;
            if (length == 0) length = size;

            // 固定画角で対象を計測できる配置に絞ります。端で切れるケースは別の評価が必要です。
            if (Math.Min(size, length) / distance < 0.014 || Math.Max(size, length) / distance > 0.58) return false;
            if ((feature == "shadow" || feature == "decal") && (distance < 1 || distance > 30)) return false;
            // APV の対象と距離は焼成済みのセルに対応する固定値です。
            if (feature == "apv")
            {
                if (!ComparisonAxisApvFixture.IsAvailable ||
                    axes.Any(axis => axis.Parameter != "feature" && axis.Applicator == null)) return false;
                distance = Parse(ComparisonAxisApvFixture.Distance);
                size = length = Parse(ComparisonAxisApvFixture.Diameter);
            }
            if (validateOnly) return true;

            testCase = new ComparisonAxisCase
            {
                Distance = parameters.GetValueOrDefault("distance", Format(distance)),
                Size = parameters.GetValueOrDefault("size", Format(size)),
                Length = parameters.GetValueOrDefault("length", Format(length)),
                Feature = feature,
                Seed = seed,
                Generation = mode.ToString(),
                Choices = selected,
                Description = string.Join("、", axes.Select(axis => axis.Title + "＝" + options[axis.Id][choices[axis.Id]].Title))
            };
            testCase.Id = ComputeId(testCase);
            return true;
        }

        internal static string ComputeId(ComparisonAxisCase testCase)
        {
            string input = testCase.Distance + "|" + testCase.Size + "|" + testCase.Length + "|" + testCase.Feature + "|" +
                JsonUtility.ToJson(new ChoiceList { Choices = testCase.Choices });
            using var algorithm = SHA256.Create();
            return string.Concat(algorithm.ComputeHash(Encoding.UTF8.GetBytes(input)).Take(8)
                .Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));
        }

        internal static double Parse(string value) => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        [Serializable]
        private sealed class ChoiceList { public ComparisonAxisChoice[] Choices; }
    }
}
