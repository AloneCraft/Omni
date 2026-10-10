using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>
    /// Shader Graph（.shadergraph）の中身を、AI に渡す短い要約にします。JSON 全文は入れません
    /// （ノードの種類と数、Custom Function、Sub Graph、プロパティの名前だけ）。UnityEngine を使わない純粋な関数です。
    /// 要約はプロンプトの「Graphのノード要約」の節に入るので、日本語固定です（プロンプトは日本語のみ）。
    /// </summary>
    internal static class OmniAiGraphSummary
    {
        internal const int MaxNodeTypes = 60;
        internal const int MaxListed = 40;

        private static readonly Regex s_Type = new Regex("\"m_Type\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_FunctionName = new Regex("\"m_FunctionName\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_SourceType = new Regex("\"m_SourceType\"\\s*:\\s*(\\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex s_FunctionSource = new Regex("\"m_FunctionSource\"\\s*:\\s*\"([0-9a-fA-F]{32})\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_Name = new Regex("\"m_Name\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_GuidInEscapedJson = new Regex("guid\\\\?\"\\s*:\\s*\\\\?\"([0-9a-fA-F]{32})", RegexOptions.CultureInvariant);

        /// <param name="graphText">.shadergraph の全文。</param>
        /// <param name="guidToPath">GUID からアセットパスを引く関数（無ければ null を返す）。</param>
        internal static string Build(string graphText, Func<string, string> guidToPath)
        {
            if (string.IsNullOrWhiteSpace(graphText)) return string.Empty;

            var nodeCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var customFunctions = new List<string>();
            var subGraphs = new List<string>();
            var properties = new List<string>();
            int objects = 0;

            foreach (string json in SplitTopLevelObjects(graphText))
            {
                objects++;
                Match typeMatch = s_Type.Match(json);
                if (!typeMatch.Success) continue;
                string shortType = ShortTypeName(typeMatch.Groups[1].Value);

                if (shortType.EndsWith("ShaderProperty", StringComparison.Ordinal))
                {
                    Match name = s_Name.Match(json);
                    if (name.Success && !string.IsNullOrEmpty(name.Groups[1].Value)) properties.Add(name.Groups[1].Value);
                    continue;
                }

                if (!shortType.EndsWith("Node", StringComparison.Ordinal)) continue;
                nodeCounts.TryGetValue(shortType, out int count);
                nodeCounts[shortType] = count + 1;

                if (shortType == "CustomFunctionNode")
                    customFunctions.Add(DescribeCustomFunction(json, guidToPath));
                else if (shortType == "SubGraphNode")
                    subGraphs.Add(DescribeSubGraph(json, guidToPath));
            }

            var text = new StringBuilder();
            if (nodeCounts.Count == 0)
            {
                text.Append("- ノードを読み取れなかった（形式が想定と違う、またはノードが無い）。ファイルを読んで確かめる。");
                return text.ToString();
            }

            text.Append("- ノードの種類と数: ");
            int listedTypes = 0;
            foreach (KeyValuePair<string, int> pair in nodeCounts)
            {
                if (listedTypes++ >= MaxNodeTypes)
                {
                    text.Append("、…（他 ").Append(nodeCounts.Count - MaxNodeTypes).Append("種類）");
                    break;
                }

                if (listedTypes > 1) text.Append("、");
                text.Append(pair.Key).Append(" ×").Append(pair.Value.ToString(CultureInfo.InvariantCulture));
            }

            text.Append('\n');
            AppendList(text, "Custom Function Node", customFunctions);
            AppendList(text, "Sub Graph", subGraphs);
            if (properties.Count > 0)
            {
                text.Append("- プロパティ: ");
                for (int i = 0; i < properties.Count && i < MaxListed; i++)
                {
                    if (i > 0) text.Append("、");
                    text.Append(properties[i]);
                }

                if (properties.Count > MaxListed) text.Append("、…（他 ").Append(properties.Count - MaxListed).Append("件）");
                text.Append('\n');
            }

            text.Append("- オブジェクト数: ").Append(objects.ToString(CultureInfo.InvariantCulture));
            return text.ToString();
        }

        private static void AppendList(StringBuilder text, string title, List<string> items)
        {
            if (items.Count == 0) return;
            text.Append("- ").Append(title).Append("（").Append(items.Count).Append("個）:\n");
            for (int i = 0; i < items.Count && i < MaxListed; i++) text.Append("  - ").Append(items[i]).Append('\n');
            if (items.Count > MaxListed) text.Append("  - …（他 ").Append(items.Count - MaxListed).Append("個）\n");
        }

        private static string DescribeCustomFunction(string json, Func<string, string> guidToPath)
        {
            string name = s_FunctionName.Match(json).Groups[1].Value;
            if (string.IsNullOrEmpty(name)) name = "（関数名なし）";
            Match sourceType = s_SourceType.Match(json);
            bool isFile = sourceType.Success && sourceType.Groups[1].Value == "0";
            if (!isFile) return name + "（本文をGraphに直接書いている）";

            Match source = s_FunctionSource.Match(json);
            string path = source.Success ? guidToPath?.Invoke(source.Groups[1].Value) : null;
            return name + "（ファイル: " + (string.IsNullOrEmpty(path) ? "解決できない" : path) + "）";
        }

        private static string DescribeSubGraph(string json, Func<string, string> guidToPath)
        {
            Match guid = s_GuidInEscapedJson.Match(json);
            if (!guid.Success) return "（参照先を読み取れない）";
            string path = guidToPath?.Invoke(guid.Groups[1].Value);
            return string.IsNullOrEmpty(path) ? "（参照先を解決できない）" : path;
        }

        private static string ShortTypeName(string fullType)
        {
            int comma = fullType.IndexOf(',');
            string withoutAssembly = comma >= 0 ? fullType.Substring(0, comma) : fullType;
            int dot = withoutAssembly.LastIndexOf('.');
            return dot >= 0 ? withoutAssembly.Substring(dot + 1) : withoutAssembly;
        }

        /// <summary>
        /// .shadergraph は、トップレベルの JSON オブジェクトを空行などで並べたファイルです。文字列とエスケープを見て、
        /// 波括弧の深さが 0 に戻るまでを 1 つずつ切り出します。
        /// </summary>
        internal static List<string> SplitTopLevelObjects(string text)
        {
            var result = new List<string>();
            int depth = 0;
            int start = -1;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{')
                {
                    if (depth == 0) start = i;
                    depth++;
                }
                else if (c == '}')
                {
                    if (depth == 0) continue;
                    depth--;
                    if (depth == 0 && start >= 0)
                    {
                        result.Add(text.Substring(start, i - start + 1));
                        start = -1;
                    }
                }
            }

            return result;
        }
    }
}
