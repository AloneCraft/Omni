using Omni.Converter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Omni.ActiveGraph
{
    /// <summary>変換器が直せない、視線を使う箇所の種類です。</summary>
    internal enum GraphViewHazardKind
    {
        /// <summary>Tangent 空間の View Direction（接空間の基底が要るため差し替えない）。</summary>
        TangentViewDirection,

        /// <summary>View Vector（正規化しない、距離つきの視線。論理の距離は巨大座標で溢れる）。</summary>
        ViewVector,

        /// <summary>Parallax Mapping・Parallax Occlusion Mapping（ノードの中のコードが視線を読み、つなぐ口がない）。</summary>
        Parallax,

        /// <summary>Sub Graph の中で視線を使う（変換器は Sub Graph を写さない）。</summary>
        SubGraph,
    }

    /// <summary>変換器が直せない、視線を使う箇所です。</summary>
    internal readonly struct GraphViewHazard
    {
        public readonly GraphViewHazardKind Kind;
        public readonly string NodeName;
        public readonly string SubGraphPath;

        public GraphViewHazard(GraphViewHazardKind kind, string nodeName, string subGraphPath = null)
        {
            Kind = kind;
            NodeName = nodeName ?? string.Empty;
            SubGraphPath = subGraphPath ?? string.Empty;
        }
    }

    /// <summary>Graph の視線の使い方を調べた結果です。直す箇所（Fixed）と、直せない箇所（Hazards）を分けます。</summary>
    internal sealed class GraphViewDirectionReport
    {
        public readonly List<string> Fixed = new List<string>();
        public readonly List<GraphViewHazard> Hazards = new List<GraphViewHazard>();
    }

    /// <summary>Sub Graph の GUID からパスと本文を読みます（テストでは差し替えます）。</summary>
    internal delegate bool GraphSubGraphReader(string guid, out string path, out string text);

    public static partial class OmniShaderGraphInjector
    {
        // Radial では URP の視線（IN.*ViewDirection）が論理視線にならない（DevelopmentDocs/RadialGenerator.md「Shader Graph の変換できる範囲」）。
        // 変換器は写しの Graph の中で、視線を作るノードを論理視線の Custom Function（RadialWarpNode.hlsl）へ差し替え、
        // 視線の入力が未接続のノードには論理視線をつなぐ。元の Graph は変えない。
        // これらの関数は所有の印（IsOwnedFunction）に入れない。差し替えたノードは元の Graph のノード（同じ m_ObjectId）であり、
        // 古い注入を外す処理（StripOwnedInjection）で消すと、そのノードにつながる線が切れるため。
        internal const string LOGICAL_VIEW_WS_FUNCTION_NAME = "RadialLogicalViewDirectionWS";
        internal const string LOGICAL_VIEW_OS_FUNCTION_NAME = "RadialLogicalViewDirectionOS";
        internal const string LOGICAL_VIEW_VS_FUNCTION_NAME = "RadialLogicalViewDirectionVS";

        private const string VIEW_DIRECTION_NODE = "UnityEditor.ShaderGraph.ViewDirectionNode";
        private const string VIEW_VECTOR_NODE = "UnityEditor.ShaderGraph.ViewVectorNode";
        private const string FRESNEL_NODE = "UnityEditor.ShaderGraph.FresnelNode";
        private const string REFLECTION_PROBE_NODE = "UnityEditor.ShaderGraph.ReflectionProbeNode";
        private const string SAMPLE_CUBEMAP_NODE = "UnityEditor.ShaderGraph.SampleCubemapNode";
        private const string PARALLAX_NODE = "UnityEditor.ShaderGraph.ParallaxMappingNode";
        private const string PARALLAX_OCCLUSION_NODE = "UnityEditor.ShaderGraph.ParallaxOcclusionMappingNode";
        private const string SUB_GRAPH_NODE = "UnityEditor.ShaderGraph.SubGraphNode";

        // ShaderGraph の CoordinateSpace。
        private const int SPACE_OBJECT = 0;
        private const int SPACE_VIEW = 1;
        private const int SPACE_WORLD = 2;
        private const int SPACE_TANGENT = 3;
        private const int SPACE_ABSOLUTE_WORLD = 4;

        /// <summary>
        /// 視線の入力（未接続なら URP の視線が入る）を持つノードと、その入力の slot id・空間です。
        /// Fresnel Effect は World、Reflection Probe と Sample Reflected Cubemap は Object の視線です。
        /// </summary>
        private static readonly (string Type, int Slot, int Space, string Name)[] ViewInputNodes =
        {
            (FRESNEL_NODE, 1, SPACE_WORLD, "Fresnel Effect"),
            (REFLECTION_PROBE_NODE, 0, SPACE_OBJECT, "Reflection Probe"),
            (SAMPLE_CUBEMAP_NODE, 2, SPACE_OBJECT, "Sample Reflected Cubemap"),
        };

        /// <summary>
        /// Graph の視線の使い方を調べます。一般の注入（URP の Lit／Unlit）の Graph だけが対象で、
        /// Fullscreen と Decal は視線を差し替えないので空を返します。Sub Graph は参照先を読んで、中で視線を使うかを調べます。
        /// </summary>
        internal static GraphViewDirectionReport AnalyzeViewDirection(string graphText) =>
            AnalyzeViewDirection(graphText, ReadSubGraphFromAssetDatabase);

        internal static GraphViewDirectionReport AnalyzeViewDirection(string graphText, GraphSubGraphReader readSubGraph)
        {
            var report = new GraphViewDirectionReport();
            if (string.IsNullOrEmpty(graphText) ||
                graphText.IndexOf("UniversalFullscreenSubTarget", StringComparison.Ordinal) >= 0 ||
                graphText.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) >= 0)
            {
                return report;
            }

            List<JsonObject> objects = ParseObjects(graphText);
            if (objects.Count == 0) return report;
            string rootJson = objects[0].json;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                string type = ReadStringField(json, "m_Type");
                string name = ReadStringField(json, "m_Name") ?? string.Empty;
                switch (type)
                {
                    case VIEW_DIRECTION_NODE:
                        int space = ReadViewDirectionSpace(json);
                        if (ViewFunctionForSpace(space) != null)
                            report.Fixed.Add("View Direction (" + SpaceName(space) + ")");
                        else
                            report.Hazards.Add(new GraphViewHazard(GraphViewHazardKind.TangentViewDirection, name));
                        break;
                    case VIEW_VECTOR_NODE:
                        report.Hazards.Add(new GraphViewHazard(GraphViewHazardKind.ViewVector, name));
                        break;
                    case PARALLAX_NODE:
                    case PARALLAX_OCCLUSION_NODE:
                        report.Hazards.Add(new GraphViewHazard(GraphViewHazardKind.Parallax, name));
                        break;
                    case SUB_GRAPH_NODE:
                        string guid = ReadSubGraphGuid(json);
                        if (!string.IsNullOrEmpty(guid) && readSubGraph != null &&
                            readSubGraph(guid, out string subPath, out string subText) &&
                            SubGraphUsesView(guid, subText, readSubGraph, visited))
                        {
                            report.Hazards.Add(new GraphViewHazard(GraphViewHazardKind.SubGraph, name, subPath));
                        }
                        break;
                    default:
                        foreach (var input in ViewInputNodes)
                        {
                            if (type != input.Type) continue;
                            string nodeId = ReadStringField(json, "m_ObjectId");
                            if (CountInputEdges(rootJson, nodeId, input.Slot) == 0)
                                report.Fixed.Add(input.Name);
                        }
                        break;
                }
            }

            return report;
        }

        /// <summary>
        /// Sub Graph（とその中の Sub Graph）が視線を使うなら true です。変換器は Sub Graph を写さないので、
        /// 中の View Direction・View Vector・Parallax、未接続の視線の入力は、どの空間でも直せません。
        /// </summary>
        private static bool SubGraphUsesView(
            string guid, string text, GraphSubGraphReader readSubGraph, HashSet<string> visited)
        {
            if (!visited.Add(guid) || string.IsNullOrEmpty(text)) return false;
            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0) return false;
            string rootJson = objects[0].json;
            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                string type = ReadStringField(json, "m_Type");
                if (type == VIEW_DIRECTION_NODE || type == VIEW_VECTOR_NODE ||
                    type == PARALLAX_NODE || type == PARALLAX_OCCLUSION_NODE)
                {
                    return true;
                }

                foreach (var input in ViewInputNodes)
                {
                    if (type == input.Type &&
                        CountInputEdges(rootJson, ReadStringField(json, "m_ObjectId"), input.Slot) == 0)
                    {
                        return true;
                    }
                }

                if (type == SUB_GRAPH_NODE)
                {
                    string nested = ReadSubGraphGuid(json);
                    if (!string.IsNullOrEmpty(nested) &&
                        readSubGraph(nested, out _, out string nestedText) &&
                        SubGraphUsesView(nested, nestedText, readSubGraph, visited))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 写しの Graph の中で、View Direction（Object・View・World）を論理視線の Custom Function に差し替え、
        /// 視線の入力が未接続の Fresnel Effect などへ論理視線をつなぎます。差し替えたノードは同じ m_ObjectId と
        /// 出力 slot（id 0）を保つので、元のノードにつながる線はそのまま有効です。入力 slot（id 1、PositionOS）へは
        /// 専用の Position(Object) ノードをつなぎます。ID は生成先パスから決まり（StableIds）、再変換しても同じ写しになります。
        /// 何か書き換えたら true です。
        /// </summary>
        private static bool RewriteViewDirectionUsage(
            List<JsonObject> objects, ref string rootJson, List<string> newObjects, StableIds stableIds)
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < objects.Count; i++)
            {
                string id = ReadStringField(objects[i].json, "m_ObjectId");
                if (!string.IsNullOrEmpty(id)) existing.Add(id);
            }

            string positionNode = stableIds.For("logical-view-position-node");
            string positionSlot = stableIds.For("logical-view-position-slot");
            var addedNodes = new List<string>();
            var edges = new StringBuilder();
            bool needsPosition = false;
            var sharedNodes = new Dictionary<int, string>();

            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                string type = ReadStringField(json, "m_Type");
                string nodeId = ReadStringField(json, "m_ObjectId");
                if (string.IsNullOrEmpty(nodeId)) continue;

                if (type == VIEW_DIRECTION_NODE)
                {
                    string function = ViewFunctionForSpace(ReadViewDirectionSpace(json));
                    List<string> slots = GetArrayObjects(json, "m_Slots");
                    if (function == null || slots.Count != 1) continue;
                    string outputSlot = ReadStringField(slots[0], "m_Id");
                    string inputSlot = stableIds.For("logical-view-input-slot|" + nodeId);
                    objects[i].json = BuildRewrittenViewNode(json, nodeId, function, inputSlot, outputSlot);
                    if (!existing.Contains(inputSlot))
                        newObjects.Add(BuildVector3InputSlot(inputSlot, 1, "PositionOS"));
                    AddEdge(edges, positionNode, 0, nodeId, 1);
                    needsPosition = true;
                    continue;
                }

                foreach (var input in ViewInputNodes)
                {
                    if (type != input.Type || CountInputEdges(rootJson, nodeId, input.Slot) != 0) continue;
                    if (!sharedNodes.TryGetValue(input.Space, out string sharedNode))
                    {
                        string function = ViewFunctionForSpace(input.Space);
                        sharedNode = stableIds.For("logical-view-shared-node|" + function);
                        sharedNodes.Add(input.Space, sharedNode);
                        if (!existing.Contains(sharedNode))
                        {
                            string sharedInput = stableIds.For("logical-view-shared-input-slot|" + function);
                            string sharedOutput = stableIds.For("logical-view-shared-output-slot|" + function);
                            newObjects.Add(BuildVector3InputSlot(sharedInput, 1, "PositionOS"));
                            newObjects.Add(BuildVector3OutputSlot(sharedOutput, 0, "Out"));
                            newObjects.Add(BuildCFNNode(sharedNode, function, new[] { sharedInput, sharedOutput }));
                            addedNodes.Add(sharedNode);
                            AddEdge(edges, positionNode, 0, sharedNode, 1);
                            needsPosition = true;
                        }
                    }

                    AddEdge(edges, sharedNode, 0, nodeId, input.Slot);
                }
            }

            if (edges.Length == 0) return false;
            if (needsPosition && !existing.Contains(positionNode))
            {
                // Position の出力は頂点と画素の両方で使えるようにする（View Direction は頂点でも使える）。
                newObjects.Add(BuildPositionOutputSlot(positionSlot)
                    .Replace("\"m_StageCapability\":2", "\"m_StageCapability\":3"));
                newObjects.Add(BuildPositionNode(positionNode, positionSlot));
                addedNodes.Add(positionNode);
            }

            if (addedNodes.Count > 0)
                rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", addedNodes.ToArray());
            rootJson = InjectEdges(rootJson, edges.ToString());
            return true;
        }

        /// <summary>View Direction ノードを、同じ m_ObjectId・グループ・位置の Custom Function にします（入力 slot が先）。</summary>
        private static string BuildRewrittenViewNode(
            string json, string nodeId, string function, string inputSlot, string outputSlot)
        {
            string node = BuildCFNNode(nodeId, function, new[] { inputSlot, outputSlot });
            string group = ReadObjectValue(json, "m_Group");
            string drawState = ReadObjectValue(json, "m_DrawState");
            if (group != null)
                node = ReplaceObjectValue(node, "m_Group", group);
            if (drawState != null)
                node = ReplaceObjectValue(node, "m_DrawState", drawState);
            return node;
        }

        private static string ViewFunctionForSpace(int space)
        {
            switch (space)
            {
                case SPACE_OBJECT: return LOGICAL_VIEW_OS_FUNCTION_NAME;
                case SPACE_VIEW: return LOGICAL_VIEW_VS_FUNCTION_NAME;
                case SPACE_WORLD:
                case SPACE_ABSOLUTE_WORLD: return LOGICAL_VIEW_WS_FUNCTION_NAME;
                default: return null;
            }
        }

        private static string SpaceName(int space)
        {
            switch (space)
            {
                case SPACE_OBJECT: return "Object";
                case SPACE_VIEW: return "View";
                case SPACE_WORLD: return "World";
                case SPACE_TANGENT: return "Tangent";
                case SPACE_ABSOLUTE_WORLD: return "Absolute World";
                default: return space.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // m_Space が無い古い形式は、ShaderGraph の既定（World）として扱う。
        private static int ReadViewDirectionSpace(string json)
        {
            Match match = Regex.Match(json, "\"m_Space\"\\s*:\\s*(-?\\d+)", RegexOptions.CultureInvariant);
            return match.Success && int.TryParse(match.Groups[1].Value, out int space) ? space : SPACE_WORLD;
        }

        // m_SerializedSubGraph は JSON を文字列に埋めた形（{\"subGraph\": {\"guid\": \"...\"}}）。
        private static string ReadSubGraphGuid(string json)
        {
            int key = json.IndexOf("\"m_SerializedSubGraph\"", StringComparison.Ordinal);
            if (key < 0) return null;
            Match match = Regex.Match(json.Substring(key), "guid[^0-9a-fA-F]{1,16}([0-9a-fA-F]{32})", RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
        }

        private static bool ReadSubGraphFromAssetDatabase(string guid, out string path, out string text)
        {
            path = AssetDatabase.GUIDToAssetPath(guid);
            text = null;
            if (string.IsNullOrEmpty(path)) return false;
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath)) return false;
            text = File.ReadAllText(fullPath);
            return true;
        }

        /// <summary>フィールドの値（{...}）を文字列のまま返します。無ければ null です。</summary>
        private static string ReadObjectValue(string json, string field)
        {
            if (!TryFindObjectValue(json, field, out int open, out int close)) return null;
            return json.Substring(open, close - open + 1);
        }

        private static string ReplaceObjectValue(string json, string field, string value)
        {
            if (!TryFindObjectValue(json, field, out int open, out int close)) return json;
            return json.Substring(0, open) + value + json.Substring(close + 1);
        }

        private static bool TryFindObjectValue(string json, string field, out int open, out int close)
        {
            open = -1;
            close = -1;
            int key = json.IndexOf("\"" + field + "\"", StringComparison.Ordinal);
            if (key < 0) return false;
            open = json.IndexOf('{', key);
            if (open < 0) return false;
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = open; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0)
                {
                    close = i;
                    return true;
                }
            }

            return false;
        }
    }
}
