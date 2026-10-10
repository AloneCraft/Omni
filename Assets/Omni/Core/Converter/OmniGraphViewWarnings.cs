using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using Omni.Localization;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// Shader Graph を Radial へ変換するときの、視線の警告（変換器が直せない使い方）の文言と、確認済みの判定をまとめます。
    /// 変換時の Console と、Omni Manager の Shaders タブが同じ文言を使います。
    /// </summary>
    internal static class OmniGraphViewWarnings
    {
        /// <summary>Graph の視線の警告です。直せない箇所が無ければ Report.Hazards は空です。</summary>
        internal sealed class Result
        {
            public GraphViewDirectionReport Report;
            public OmniRadialGraphWarningAcknowledgements.State Acknowledgement;

            /// <summary>直せない箇所があり、確認済みでない（または確認済みの後に Graph が変わった）なら true です。</summary>
            public bool ShouldWarn =>
                Report != null && Report.Hazards.Count > 0 &&
                Acknowledgement != OmniRadialGraphWarningAcknowledgements.State.Acknowledged;
        }

        /// <summary>元の Graph のパスから、視線の使い方と確認済みの状態を調べます。Graph でなければ null です。</summary>
        internal static Result Inspect(string sourceGraphPath)
        {
            if (string.IsNullOrEmpty(sourceGraphPath) ||
                !sourceGraphPath.EndsWith(".shadergraph", System.StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string fullPath = Path.GetFullPath(sourceGraphPath);
            if (!File.Exists(fullPath)) return null;
            return Inspect(sourceGraphPath, File.ReadAllText(fullPath));
        }

        internal static Result Inspect(string sourceGraphPath, string sourceText)
        {
            var result = new Result { Report = OmniShaderGraphInjector.AnalyzeViewDirection(sourceText) };
            Shader graph = AssetDatabase.LoadAssetAtPath<Shader>(sourceGraphPath);
            result.Acknowledgement = result.Report.Hazards.Count == 0
                ? OmniRadialGraphWarningAcknowledgements.State.None
                : OmniRadialGraphWarningAcknowledgements.GetState(graph, sourceText);
            return result;
        }

        // Omni Manager は一覧を作り直すたびに全ての Graph を調べるので、調べた結果を覚えておきます。
        // どのアセットが変わっても（Sub Graph・確認済みの表を含む）捨てます。
        private static readonly Dictionary<string, Result> s_Cache = new Dictionary<string, Result>();
        private static bool s_CacheSubscribed;

        /// <summary><see cref="Inspect(string)"/> と同じ結果を、アセットが変わるまで覚えて返します。</summary>
        internal static Result InspectCached(string sourceGraphPath)
        {
            if (!s_CacheSubscribed)
            {
                s_CacheSubscribed = true;
                EditorApplication.projectChanged += ClearCache;
                OmniRadialGraphWarningAcknowledgements.Changed += ClearCache;
            }

            if (string.IsNullOrEmpty(sourceGraphPath)) return null;
            if (!s_Cache.TryGetValue(sourceGraphPath, out Result result))
            {
                result = Inspect(sourceGraphPath);
                s_Cache[sourceGraphPath] = result;
            }

            return result;
        }

        internal static void ClearCache() => s_Cache.Clear();

        /// <summary>直せない箇所の一覧です（1 行に 1 箇所）。</summary>
        internal static string DescribeHazards(IReadOnlyList<GraphViewHazard> hazards)
        {
            var text = new StringBuilder();
            foreach (GraphViewHazard hazard in hazards)
            {
                if (text.Length > 0) text.Append('\n');
                text.Append("- ").Append(Describe(hazard));
            }

            return text.ToString();
        }

        internal static string Describe(GraphViewHazard hazard)
        {
            switch (hazard.Kind)
            {
                case GraphViewHazardKind.TangentViewDirection:
                    return OmniL10n.Tr(
                        "View Direction (Tangent) node '{0}': Omni rewrites only Object, View and World space. Use World space, or build the tangent-space view from a World View Direction.",
                        hazard.NodeName);
                case GraphViewHazardKind.ViewVector:
                    return OmniL10n.Tr(
                        "View Vector node '{0}': its length is the raster distance, not the logical one. Use View Direction (it is rewritten to the logical direction) when you only need the direction.",
                        hazard.NodeName);
                case GraphViewHazardKind.Parallax:
                    return OmniL10n.Tr(
                        "{0}: the node reads the view direction inside its own code, so the parallax offset follows the raster view.",
                        hazard.NodeName);
                default:
                    return OmniL10n.Tr(
                        "Sub Graph '{0}' ({1}) uses the view direction inside. Omni does not convert Sub Graphs. Add a Vector3 input to the Sub Graph and connect a View Direction node from the parent Graph to it.",
                        hazard.NodeName, hazard.SubGraphPath);
            }
        }

        /// <summary>変換時に Console へ出す警告です。</summary>
        internal static string ConsoleMessage(string sourceGraphPath, Result result)
        {
            string head = result.Acknowledgement == OmniRadialGraphWarningAcknowledgements.State.Changed
                ? OmniL10n.Tr(
                    "[RadialConverter] {0} changed after it was marked as handled, so the view-direction warning is back. In the Radial copy these uses still show the raster view instead of the logical one:",
                    sourceGraphPath)
                : OmniL10n.Tr(
                    "[RadialConverter] {0}: in the Radial copy these view-direction uses show the raster view instead of the logical one (Omni could not rewrite them):",
                    sourceGraphPath);
            return head + "\n" + DescribeHazards(result.Report.Hazards) + "\n" +
                OmniL10n.Tr(
                    "Fix them in the Graph, or if the result is acceptable, select the Graph in Omni Manager > Shaders and press 'Mark as Handled'.") +
                "\n" + GuaranteeNote();
        }

        /// <summary>
        /// この警告と変換保証の関係です。警告は見た目についてのもので、保証（変換が再現すること）とは別の軸なので、
        /// 保証済みの Graph（URP 同梱の SpeedTree の Graph の Sub Graph の視線など）にも出ます（矛盾ではありません）。
        /// </summary>
        internal static string GuaranteeNote()
        {
            return OmniL10n.Tr(
                "This warning is about how the result looks and is separate from the conversion guarantee, so it can also " +
                "appear on a guaranteed Shader Graph (the guarantee only means that the same inputs reproduce the verified output).");
        }
    }
}
