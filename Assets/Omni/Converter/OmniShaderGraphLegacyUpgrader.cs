using System;
using System.Linq;
using System.Reflection;

namespace Omni.Converter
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
    /// <para>Shader Graph の内部の型は C# の反射で使います。見つからない版では理由を返して止めます（Fail Closed）。</para>
    /// </summary>
    public static class OmniShaderGraphLegacyUpgrader
    {
        private const string Assembly = "Unity.ShaderGraph.Editor";

        /// <summary>旧形式（Master Node の形式）の Graph か。</summary>
        public static bool IsLegacyFormat(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("\"m_SerializedProperties\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"JSONnodeData\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"m_ActiveTargets\"", StringComparison.Ordinal) < 0;
        }

        /// <summary>旧形式の Graph を今の形式の文字列へ上げます。</summary>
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
                upgraded = serialize.Invoke(null, new[] { graph }) as string;
                if (string.IsNullOrEmpty(upgraded) || IsLegacyFormat(upgraded))
                {
                    reason = "Shader Graph の旧形式を今の形式へ上げられませんでした。";
                    upgraded = null;
                    return false;
                }
                reason = null;
                return true;
            }
            catch (Exception exception)
            {
                reason = "Shader Graph の旧形式を今の形式へ上げられませんでした: " + (exception.InnerException ?? exception).Message;
                return false;
            }
        }

        private static Type Find(string fullName)
        {
            return Type.GetType(fullName + ", " + Assembly)
                ?? throw new TypeLoadException(fullName + "（" + Assembly + "）が見つかりません。");
        }
    }
}
