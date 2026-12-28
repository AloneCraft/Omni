using Omni.Converter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.ActiveGraph
{
    /// <summary>
    /// 対数用の VFX の写しが使う Shader Graph の写しを作ります。画面の奥行きを Eye で読む Scene Depth ノードの出力の後ろに、
    /// 縮んだ奥行きを物理の奥行きへ直す公開の Custom Function（<c>OmniVfxSceneEye.hlsl</c> の OmniSceneEye）を挟みます。
    /// <para>
    /// 頂点の対数の投影は、VFX の写しに足すブロックが行うので、ここでは触りません（Mesh 用の変換 <see cref="CreateInjectedGraphBytes"/> とは別物です）。
    /// </para>
    /// </summary>
    public static partial class OmniShaderGraphInjector
    {
        private const string SceneDepthNodeType = "UnityEditor.ShaderGraph.SceneDepthNode";
        private const string SceneDepthDifferenceNodeType = "UnityEditor.ShaderGraph.SceneDepthDifferenceNode";
        private const string EyeSamplingMode = "2";
        private const string VfxSceneEyeFunction = "OmniSceneEye";
        /// <summary>写しの Shader 名の分類です。作成メニューや Shader の一覧に出ないよう、Hidden の下に置きます。</summary>
        private const string VfxGraphCategory = "Hidden/Omni/VFX";

        // 副グラフの参照は、JSON の文字列の中にもう 1 段エスケープして書かれます。
        private static readonly Regex s_SerializedGuid = new Regex(
            "guid\\\\\"\\s*:\\s*\\\\\"([0-9a-fA-F]{32})\\\\\"", RegexOptions.CultureInvariant);

        /// <summary>Graph 自身が、画面の奥行きを Eye で読むか（副グラフの中は含みません）。</summary>
        internal static bool ReadsSceneEyeDepth(string graphText)
        {
            if (graphText.IndexOf(SceneDepthNodeType, StringComparison.Ordinal) < 0) return false;
            foreach (JsonObject item in ParseObjects(graphText))
                if (IsSceneEyeDepthNode(item.json)) return true;
            return false;
        }

        /// <summary>写しで物理の奥行きへ直せないノード（Scene Depth Difference）があるか。</summary>
        internal static bool HasUnsupportedVfxSceneDepth(string graphText) =>
            graphText.IndexOf(SceneDepthDifferenceNodeType + "\"", StringComparison.Ordinal) >= 0;

        /// <summary>Graph が文字列の中で参照する資産の GUID です（副グラフなど）。</summary>
        internal static IEnumerable<string> EnumerateSerializedGuids(string graphText)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in s_SerializedGuid.Matches(graphText))
                if (seen.Add(match.Groups[1].Value)) yield return match.Groups[1].Value;
        }

        /// <summary>
        /// VFX 用の Shader Graph（か副グラフ）の写しの中身を作ります（純関数）。同じ入力なら毎回同じ結果です。
        /// </summary>
        /// <param name="subGraphGuids">元の副グラフの GUID から、写しの GUID への対応です。</param>
        /// <param name="functionSourceGuid"><c>OmniVfxSceneEye.hlsl</c> の GUID です。</param>
        /// <param name="insertedNodes">挟んだ Custom Function の数です。</param>
        internal static string CreateVfxSceneDepthCopy(string graphText, string stableKey,
            IReadOnlyDictionary<string, string> subGraphGuids, string functionSourceGuid, out int insertedNodes)
        {
            if (string.IsNullOrEmpty(graphText)) throw new ArgumentException("ShaderGraph is empty.", nameof(graphText));
            if (string.IsNullOrEmpty(functionSourceGuid)) throw new ArgumentException("Function source GUID is empty.", nameof(functionSourceGuid));

            string text = s_SerializedGuid.Replace(graphText, match =>
                subGraphGuids != null && subGraphGuids.TryGetValue(match.Groups[1].Value, out string copy)
                    ? match.Value.Replace(match.Groups[1].Value, copy)
                    : match.Value);
            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0) throw new InvalidDataException("ShaderGraph contains no serializable objects.");

            var stableIds = new StableIds(stableKey);
            string root = objects[0].json;
            var newObjects = new List<string>();
            insertedNodes = 0;
            foreach (JsonObject item in objects)
            {
                if (!IsSceneEyeDepthNode(item.json)) continue;
                string source = ReadStringField(item.json, "m_ObjectId");
                bool IsConsumer(string edge) => GetEdgeNodeId(edge, "m_OutputSlot") == source;
                List<string> rootEdges = GetArrayObjects(root, "m_Edges");
                List<string> consumers = rootEdges.FindAll(IsConsumer);
                if (consumers.Count == 0) continue;

                string key = "vfx-scene-eye-" + source;
                string function = stableIds.For(key);
                string uv = stableIds.For(key + "-uv"), eye = stableIds.For(key + "-eye"), output = stableIds.For(key + "-out");
                newObjects.Add(BuildVector4InputSlot(uv, 0, "UV"));
                newObjects.Add(BuildFloatInputSlot(eye, 1, "Eye"));
                newObjects.Add(BuildVector1OutputSlot(output, 2, "Out", stageCapability: 3));
                newObjects.Add(BuildCFNNode(function, VfxSceneEyeFunction, new[] { uv, eye, output })
                    .Replace(WARP_NODE_GUID, functionSourceGuid));
                root = InjectIdRefs(root, "\"m_Nodes\"", new[] { function });

                // Scene Depth ノードと同じ UV を渡します。つながっていなければ、ノードの既定と同じ画面の座標です。
                var edges = new StringBuilder();
                string upstream = rootEdges.Find(edge => GetEdgeNodeId(edge, "m_InputSlot") == source);
                if (upstream != null)
                {
                    AddEdge(edges, GetEdgeNodeId(upstream, "m_OutputSlot"), GetEdgeSlotId(upstream, "m_OutputSlot"), function, 0);
                }
                else
                {
                    string screen = stableIds.For(key + "-screen"), screenSlot = stableIds.For(key + "-screen-out");
                    newObjects.Add(BuildVector4OutputSlot(screenSlot));
                    newObjects.Add(BuildScreenPositionNode(screen, screenSlot));
                    root = InjectIdRefs(root, "\"m_Nodes\"", new[] { screen });
                    AddEdge(edges, screen, 0, function, 0);
                }

                AddEdge(edges, source, GetEdgeSlotId(consumers[0], "m_OutputSlot"), function, 1);
                foreach (string consumer in consumers)
                    AddEdge(edges, function, 2, GetEdgeNodeId(consumer, "m_InputSlot"), GetEdgeSlotId(consumer, "m_InputSlot"));
                root = InjectEdges(FilterRootArray(root, "m_Edges", edge => !IsConsumer(edge)), edges.ToString());
                insertedNodes++;
            }

            byte[] bytes = SetGraphCategory(BuildGraphBytes(root, objects, newObjects), VfxGraphCategory);
            return Encoding.UTF8.GetString(bytes);
        }

        private static bool IsSceneEyeDepthNode(string json) =>
            HasFieldValue(json, "m_Type", SceneDepthNodeType) &&
            ReadNumericField(json, "m_DepthSamplingMode") == EyeSamplingMode;
    }
}
