using Omni.Converter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.ActiveGraph
{
    /// <summary>
    /// Shader Graph 10 より前の形式（Master Node の形式。<c>m_SerializedProperties</c> と <c>JSONnodeData</c> を持ち、Target が無い）の Graph を、
    /// Shader Graph の取り込みと同じ方法で今の形式（MultiJson、Target と SubTarget）へ上げます。
    /// <para>
    /// Unity は旧形式の Graph を取り込むたびに、メモリの上だけで今の形式へ上げています（<c>ShaderGraphImporter</c>:
    /// <c>new GraphData { messageManager, assetGuid }</c> → <c>MultiJson.Deserialize</c> → <c>OnEnable</c> → <c>ValidateGraph</c>）。
    /// Omni の注入器は今の形式だけを読むので、注入の前に同じ処理を通し、<c>MultiJson.Serialize</c> で書き出します。
    /// 例: URP 同梱の AutodeskInteractive（FBX の取り込みで自動的に割り当てられる）は旧形式です。
    /// </para>
    /// <para>
    /// 上げるたびに、Shader Graph は全ての Object へ新しい乱数の Id（<c>m_ObjectId</c>）を振り、書き出す順序もその乱数に引きずられます。
    /// そのため、同じ入力から毎回別のバイト列ができ、生成物の指紋（変換保証）が決まらなくなります。
    /// 上げた結果は <see cref="TryCanonicalizeObjectIds"/> で、Id と書き出しの順序を内容だけから決まる形にそろえます。
    /// </para>
    /// <para>Shader Graph の内部の型は C# の反射で使います。見つからない版では理由を返して止めます（Fail Closed）。</para>
    /// </summary>
    public static class OmniShaderGraphLegacyUpgrader
    {
        private const string Assembly = "Unity.ShaderGraph.Editor";

        // Object の自分の Id と、ほかの Object への参照（{ "m_Id": "..." }）。Shader Graph の MultiJson は 32桁の16進数（小文字）で書く。
        private static readonly Regex s_ObjectId = new Regex(
            "\"m_ObjectId\"\\s*:\\s*\"([0-9a-f]{32})\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_Reference = new Regex(
            "\"m_Id\"\\s*:\\s*\"([0-9a-f]{32})\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_Hex32 = new Regex(
            "(?<![0-9a-fA-F])[0-9a-f]{32}(?![0-9a-fA-F])", RegexOptions.CultureInvariant);

        /// <summary>旧形式（Master Node の形式）の Graph か。</summary>
        public static bool IsLegacyFormat(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("\"m_SerializedProperties\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"JSONnodeData\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"m_ActiveTargets\"", StringComparison.Ordinal) < 0;
        }

        /// <summary>
        /// 旧形式の Graph を今の形式の文字列へ上げます。Object の Id と書き出しの順序は、入力が同じなら毎回同じになるよう
        /// そろえます（<see cref="TryCanonicalizeObjectIds"/>）。
        /// </summary>
        public static bool TryUpgrade(string text, string assetGuid, out string upgraded, out string reason)
        {
            upgraded = null;
            try
            {
                Type graphType = Find("UnityEditor.ShaderGraph.GraphData");
                Type messageType = Find("UnityEditor.Graphing.Util.MessageManager");
                Type multiJson = Find("UnityEditor.ShaderGraph.Serialization.MultiJson");
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

                object graph = Activator.CreateInstance(graphType, true);
                graphType.GetProperty("messageManager", any)?.SetValue(graph, Activator.CreateInstance(messageType, true));
                graphType.GetProperty("assetGuid", any)?.SetValue(graph, assetGuid ?? string.Empty);

                MethodInfo deserialize = multiJson.GetMethods(any)
                    .FirstOrDefault(method => method.Name == "Deserialize" && method.IsGenericMethodDefinition)
                    ?? throw new MissingMethodException("MultiJson.Deserialize");
                object[] arguments = deserialize.GetParameters().Length == 4
                    ? new object[] { graph, text, null, false }
                    : throw new MissingMethodException("MultiJson.Deserialize(T, string, JsonObject, bool)");
                deserialize.MakeGenericMethod(graphType).Invoke(null, arguments);
                (graphType.GetMethod("OnEnable", any, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException("GraphData.OnEnable")).Invoke(graph, null);
                (graphType.GetMethod("ValidateGraph", any, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException("GraphData.ValidateGraph")).Invoke(graph, null);

                MethodInfo serialize = multiJson.GetMethod("Serialize", any)
                    ?? throw new MissingMethodException("MultiJson.Serialize");
                string serialized = serialize.Invoke(null, new[] { graph }) as string;
                if (string.IsNullOrEmpty(serialized) || IsLegacyFormat(serialized))
                {
                    reason = "Shader Graph の旧形式を今の形式へ上げられませんでした。";
                    return false;
                }
                if (!TryCanonicalizeObjectIds(serialized, out string canonical, out string canonicalReason))
                {
                    reason = "Shader Graph の旧形式を上げた結果の Id を、内容だけから決まる形へそろえられませんでした: " + canonicalReason;
                    return false;
                }
                upgraded = canonical;
                reason = null;
                return true;
            }
            catch (Exception exception)
            {
                reason = "Shader Graph の旧形式を今の形式へ上げられませんでした: " + (exception.InnerException ?? exception).Message;
                return false;
            }
        }

        /// <summary>
        /// MultiJson の Object の Id（<c>m_ObjectId</c> と、それを指す <c>{ "m_Id": ... }</c>）を、根の Object から参照をたどる幅優先の順序
        /// （1つの Object の中では書かれた順）の通し番号だけから決めた Id へ書き換え、Object を同じ順序で書き直します。
        /// 乱数の Id の大小や、書き出しの順序に左右されません（入力が内容として同じなら出力は同じバイト列）。
        /// 根から参照されない Object、Id の無い Object、同じ Id の Object があれば、理由を返して止めます（Fail Closed）。
        /// </summary>
        internal static bool TryCanonicalizeObjectIds(string multiJson, out string canonical, out string reason)
        {
            canonical = null;
            reason = null;
            List<string> objects = SplitObjects(multiJson);
            if (objects.Count == 0)
            {
                reason = "Object がありません。";
                return false;
            }

            var ids = new string[objects.Count];
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int index = 0; index < objects.Count; index++)
            {
                Match own = s_ObjectId.Match(objects[index]);
                if (!own.Success)
                {
                    reason = "m_ObjectId の無い Object があります（" + (index + 1) + " 番目）。";
                    return false;
                }
                ids[index] = own.Groups[1].Value;
                if (indexById.ContainsKey(ids[index]))
                {
                    reason = "同じ m_ObjectId の Object があります: " + ids[index];
                    return false;
                }
                indexById.Add(ids[index], index);
            }

            // 根（最初の Object）から、参照を書かれた順にたどる。
            var order = new List<int>(objects.Count) { 0 };
            var seen = new bool[objects.Count];
            seen[0] = true;
            for (int head = 0; head < order.Count; head++)
            {
                foreach (Match reference in s_Reference.Matches(objects[order[head]]))
                {
                    if (indexById.TryGetValue(reference.Groups[1].Value, out int target) && !seen[target])
                    {
                        seen[target] = true;
                        order.Add(target);
                    }
                }
            }
            if (order.Count != objects.Count)
            {
                reason = "根から参照されない Object が " + (objects.Count - order.Count) + " 個あります。";
                return false;
            }

            var canonicalIds = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int position = 0; position < order.Count; position++)
                canonicalIds.Add(ids[order[position]], CanonicalObjectId(position));

            var builder = new StringBuilder(multiJson.Length);
            for (int position = 0; position < order.Count; position++)
            {
                string rewritten = s_Hex32.Replace(objects[order[position]],
                    match => canonicalIds.TryGetValue(match.Value, out string replacement) ? replacement : match.Value);
                builder.Append(rewritten).Append("\n\n");
            }
            canonical = builder.ToString();
            return true;
        }

        /// <summary>根から数えた通し番号から決まる、32桁の16進数の Id です。</summary>
        private static string CanonicalObjectId(int position)
        {
            using (SHA256 hash = SHA256.Create())
            {
                byte[] bytes = hash.ComputeHash(Encoding.UTF8.GetBytes("omni-legacy-graph-upgrade|" + position));
                return BitConverter.ToString(bytes, 0, 16).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>MultiJson（空白で区切った JSON の Object の並び）を、Object ごとの文字列へ分けます。</summary>
        private static List<string> SplitObjects(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            int i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length || text[i] != '{') break;

                int start = i;
                int depth = 0;
                bool inString = false;
                while (i < text.Length)
                {
                    char c = text[i];
                    if (inString)
                    {
                        if (c == '\\') i++;
                        else if (c == '"') inString = false;
                    }
                    else if (c == '"') inString = true;
                    else if (c == '{') depth++;
                    else if (c == '}' && --depth == 0)
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                result.Add(text.Substring(start, i - start));
            }
            return result;
        }

        private static Type Find(string fullName)
        {
            return Type.GetType(fullName + ", " + Assembly)
                ?? throw new TypeLoadException(fullName + "（" + Assembly + "）が見つかりません。");
        }
    }
}
