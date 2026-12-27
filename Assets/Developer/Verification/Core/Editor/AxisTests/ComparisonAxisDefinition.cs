using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>組み合わせ画面と生成器が共通で読むテスト軸のアセット。</summary>
    [CreateAssetMenu(menuName = "Omni Development/Comparison Test Axis")]
    internal sealed class ComparisonAxisDefinition : ScriptableObject
    {
        [SerializeField] private string m_Id;
        [SerializeField] private string m_Title;
        [SerializeField] private int m_Order;
        [SerializeField] private string m_DefaultValueId;
        [SerializeField] private string m_Parameter;
        [SerializeField] private SceneAsset m_DemoScene;
        [SerializeField] private ComparisonAxisApplicator m_Applicator;
        [SerializeField] private ComparisonAxisValue[] m_Values;

        internal string Id => m_Id;
        internal string Title => m_Title;
        internal string Parameter => m_Parameter;
        internal string DefaultValueId => m_DefaultValueId;
        internal bool IsObserver => string.IsNullOrEmpty(m_Parameter);
        internal SceneAsset DemoScene => m_DemoScene;
        internal ComparisonAxisApplicator Applicator => m_Applicator;
        internal IReadOnlyList<ComparisonAxisValue> Values => m_Values;

        /// <summary>プロジェクト内の軸アセットを読み、保存済みケースで使う ID の重複を検査します。</summary>
        internal static ComparisonAxisDefinition[] Discover()
        {
            var axes = AssetDatabase.FindAssets("t:ComparisonAxisDefinition")
                .Select(guid => AssetDatabase.LoadAssetAtPath<ComparisonAxisDefinition>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(axis => axis != null).OrderBy(axis => axis.m_Order).ThenBy(axis => axis.Id, StringComparer.Ordinal).ToArray();
            if (axes.Any(axis => string.IsNullOrWhiteSpace(axis.Id) || axis.Values == null || axis.Values.Count == 0 ||
                axis.Values.Any(value => value == null || string.IsNullOrWhiteSpace(value.Id)) ||
                axis.Values.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() != axis.Values.Count ||
                !axis.Values.Any(value => value.Id == axis.DefaultValueId) ||
                (!axis.IsObserver && axis.Applicator == null && !new[] { "distance", "size", "length", "feature" }.Contains(axis.Parameter))) ||
                axes.Select(axis => axis.Id).Distinct(StringComparer.Ordinal).Count() != axes.Length)
                throw new InvalidOperationException("比較テスト軸の ID、選択肢、既定値を確認してください。");
            return axes;
        }

        internal void SetDefinition(string id, string title, int order, string parameter, string defaultValue, ComparisonAxisValue[] values)
        {
            m_Id = id;
            m_Title = title;
            m_Order = order;
            m_Parameter = parameter;
            m_DefaultValueId = defaultValue;
            m_Values = values;
        }

        internal void SetDemo(SceneAsset scene) => m_DemoScene = scene;
        internal void SetApplicator(ComparisonAxisApplicator applicator) => m_Applicator = applicator;
    }

    /// <summary>テスト軸の選択肢と、その値が適用できる条件。</summary>
    [Serializable]
    internal sealed class ComparisonAxisValue
    {
        [SerializeField] private string m_Id;
        [SerializeField] private string m_Title;
        [SerializeField] private string m_RawValue;
        [SerializeField] private bool m_IsBoundary;
        [SerializeField] private ComparisonAxisExclusion[] m_Exclusions;

        internal string Id => m_Id;
        internal string Title => m_Title;
        internal string RawValue => m_RawValue;
        internal bool IsBoundary => m_IsBoundary;

        internal ComparisonAxisValue(string id, string title, string value, bool boundary = false, params ComparisonAxisExclusion[] exclusions)
        {
            m_Id = id;
            m_Title = title;
            m_RawValue = value;
            m_IsBoundary = boundary;
            m_Exclusions = exclusions;
        }

        internal bool IsCompatible(IReadOnlyDictionary<string, string> choices) => m_Exclusions == null ||
            m_Exclusions.All(exclusion => !exclusion.Matches(choices));
    }

    /// <summary>特定の軸の選択と同時に成立しない値を宣言します。</summary>
    [Serializable]
    internal sealed class ComparisonAxisExclusion
    {
        [SerializeField] private string m_AxisId;
        [SerializeField] private string m_ValueId;

        internal ComparisonAxisExclusion(string axisId, string valueId)
        {
            m_AxisId = axisId;
            m_ValueId = valueId;
        }

        internal bool Matches(IReadOnlyDictionary<string, string> choices) =>
            choices.TryGetValue(m_AxisId, out string value) && (string.IsNullOrEmpty(m_ValueId) || value == m_ValueId);
    }
}
