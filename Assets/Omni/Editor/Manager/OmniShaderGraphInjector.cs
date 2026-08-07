using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// .shadergraph ファイルに RadialWarpToObject Custom Function Node と
    /// _RadialGlobal_* プロパティを自動注入します (v2)。
    /// <para>
    /// 既知の制約: <c>_RadialGlobal_CameraPosLo</c>（<c>RadialWarp.hlsl</c>参照。ワープ中心が
    /// Origin から離れたカメラになる場合の hi/lo 分割による精度改善）は、ここでは
    /// Blackboard プロパティとして注入していません。手書き/パッチ済みシェーダー経路
    /// （<c>OmniShaderPatcher.RadialProperties</c> / <c>RadialInject.hlsl</c>）にのみ
    /// 適用されており、ShaderGraph 経路は camPosLo=0（<c>RadialWarpNode.hlsl</c>の
    /// <c>OMNI_RADIAL_WARP_WORLD</c>参照）で単一float32のcamPosのままです。
    /// </para>
    /// </summary>
    public static class OmniShaderGraphInjector
    {
        private const string WARP_NODE_GUID = "6e2e3a1bc1263e542af0686d40fdbe2e";
        private const string FUNCTION_NAME = "RadialWarpToObject";

        private static string NewGuid() => Guid.NewGuid().ToString("N");

        public static void InjectRadialWarp(string shaderGraphPath)
        {
            string fullPath = Path.GetFullPath(shaderGraphPath);
            string text = File.ReadAllText(fullPath);

            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0) return;

            string rootJson = objects[0].json;

            // 既にノードがある場合は、旧版で未接続のまま生成されたグラフを修復する。
            // CustomFunctionNode は root JSON ではなく後続の MultiJson オブジェクトなので、
            // ファイル全体を検査する。
            if (ContainsInjectedFunction(text))
            {
                Debug.Log($"[ShaderGraphInjector] 既に注入済み: {shaderGraphPath}");
                return;
            }

            string posBlockId = FindPositionBlockId(objects);
            if (string.IsNullOrEmpty(posBlockId))
            {
                Debug.LogWarning($"[ShaderGraphInjector] VertexDescription.Position ブロックなし: {shaderGraphPath}");
                return;
            }

            int posBlockSlot = FindFirstSlotNumber(objects, posBlockId);


            // 全 ID を生成
            var d = new Ids();

            // ── 1. プロパティ ×6 ──
            // NearClipはRadialWarpToObject_floatの本体では使われませんが（位置を変えない
            // ダミー実装のため）、既に注入済みの.shadergraphアセットが8スロットのシグネチャを
            // JSONへ焼き込んでおり、新規注入だけ7スロットにすると新旧でシグネチャが割れて
            // 将来のメンテナンスが破綻します。互換のため維持します（RadialWarpNode.hlsl参照）。
            var propDefs = new (string name, string refName, float val, string objId)[]
            {
                ("RadialGlobal_RadialScale", "_RadialGlobal_RadialScale", 1f,   d.ps),
                ("RadialGlobal_Mode",        "_RadialGlobal_Mode",        2f,   d.pm),
                ("RadialGlobal_NearClip",    "_RadialGlobal_NearClip",    0.01f,d.pn),
                ("RadialGlobal_LinearRadius","_RadialGlobal_LinearRadius",10f,  d.pl),
                ("RadialGlobal_Log2ViewScale","_RadialGlobal_Log2ViewScale",0f,  d.pv),
                ("RadialGlobal_CameraPos",   "_RadialGlobal_CameraPos",   0f,   d.pc),
            };

            var newObjs = new List<string>();

            // プロパティオブジェクト
            for (int i = 0; i < 5; i++)
                newObjs.Add(BuildFloatProperty(propDefs[i]));
            newObjs.Add(BuildVector4Property(propDefs[5])); // CameraPos

            // プロパティ出力スロット (Vector1 ×5)
            foreach (string sid in d.floatPropSlots)
                newObjs.Add(BuildVector1OutputSlot(sid));
            // CameraPos 出力スロット (Vector3)
            newObjs.Add(BuildVector3OutputSlot(d.camPosOutSlot));

            // PropertyNode ×6
            for (int i = 0; i < 5; i++)
                newObjs.Add(BuildPropertyNode(d.floatPropNodes[i], propDefs[i].objId, d.floatPropSlots[i]));
            newObjs.Add(BuildPropertyNode(d.camPosPropNode, d.pc, d.camPosOutSlot));

            // ── 2. PositionNode (World 空間) ──
            string posOutSlotId = NewGuid();
            newObjs.Add(BuildPositionOutputSlot(posOutSlotId));
            newObjs.Add(BuildPositionNode(d.posNode, posOutSlotId));

            // ── 3. CFN スロット (m_Id: 0-7) ──
            string[] cfnSlots = { NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid() };
            newObjs.Add(BuildVector3InputSlot(cfnSlots[0], 0, "PositionWS"));    // id=0
            newObjs.Add(BuildVector3InputSlot(cfnSlots[1], 1, "CamPos"));        // id=1
            newObjs.Add(BuildFloatInputSlot(cfnSlots[2], 2, "S"));                // id=2
            newObjs.Add(BuildFloatInputSlot(cfnSlots[3], 3, "Mode"));             // id=3
            newObjs.Add(BuildFloatInputSlot(cfnSlots[4], 4, "NearClip"));         // id=4
            newObjs.Add(BuildFloatInputSlot(cfnSlots[5], 5, "LinearR"));          // id=5
            newObjs.Add(BuildFloatInputSlot(cfnSlots[6], 6, "Log2ViewScale"));    // id=6
            newObjs.Add(BuildVector3OutputSlot(cfnSlots[7], 7, "Out"));           // id=7

            // ── 4. CFN Node ──
            newObjs.Add(BuildCFNNode(d.cfnNode, cfnSlots));

            // ── 5. ルート配列更新 ──
            string[] allPropIds = { d.ps, d.pm, d.pn, d.pl, d.pv, d.pc };

            string[] allNodeIds = {
                d.floatPropNodes[0], d.floatPropNodes[1], d.floatPropNodes[2],
                d.floatPropNodes[3], d.floatPropNodes[4], d.camPosPropNode,
                d.posNode, d.cfnNode
            };

            rootJson = InjectIdRefs(rootJson, "\"m_Properties\"", allPropIds);
            rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", allNodeIds);
            rootJson = InjectIdRefs(rootJson, "\"m_ChildObjectList\"", allPropIds);

            // ── 6. エッジ追加 ────────────────────────────────
            // Position / Property の出力を CustomFunctionNode へ集約し、
            // CustomFunctionNode の結果を VertexDescription.Position へ接続する。
            var edges = new StringBuilder();
            AddEdge(edges, d.posNode, 0, d.cfnNode, 0); // PositionWS
            AddEdge(edges, d.camPosPropNode, 0, d.cfnNode, 1); // CamPos
            AddEdge(edges, d.floatPropNodes[0], 0, d.cfnNode, 2); // S
            AddEdge(edges, d.floatPropNodes[1], 0, d.cfnNode, 3); // Mode
            AddEdge(edges, d.floatPropNodes[2], 0, d.cfnNode, 4); // NearClip
            AddEdge(edges, d.floatPropNodes[3], 0, d.cfnNode, 5); // LinearR
            AddEdge(edges, d.floatPropNodes[4], 0, d.cfnNode, 6); // Log2ViewScale
            AddEdge(edges, d.cfnNode, 7, posBlockId, posBlockSlot);
            rootJson = InjectEdges(rootJson, edges.ToString(), posBlockId);

            // ── 7. 書き出し（オブジェクト間は \n\n で区切る）──
            WriteGraph(fullPath, rootJson, objects, newObjs);


            Debug.Log($"[ShaderGraphInjector] 注入完了: {shaderGraphPath}");
        }

        // ── ID セット ─────────────────────────────────────────

        private class Ids
        {
            public string ps = NewGuid(), pm = NewGuid(), pn = NewGuid(), pl = NewGuid(), pv = NewGuid(), pc = NewGuid();
            public string[] floatPropSlots = { NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid() };
            public string camPosOutSlot = NewGuid();
            public string[] floatPropNodes = { NewGuid(), NewGuid(), NewGuid(), NewGuid(), NewGuid() };
            public string camPosPropNode = NewGuid();
            public string posNode = NewGuid();
            public string cfnNode = NewGuid();
        }

        // ── JSON パース ───────────────────────────────────────

        private class JsonObject { public string json; }

        private static List<JsonObject> ParseObjects(string text)
        {
            var result = new List<JsonObject>();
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
                    if (inString) { if (c == '\\') i++; else if (c == '"') inString = false; }
                    else { if (c == '"') inString = true; else if (c == '{') depth++; else if (c == '}') { depth--; if (depth == 0) { i++; break; } } }
                    i++;
                }
                result.Add(new JsonObject { json = text.Substring(start, i - start) });
            }
            return result;
        }

        // ── Position ブロック検索 ─────────────────────────────

        private static string FindPositionBlockId(List<JsonObject> objects)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (!HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.BlockNode") ||
                    !HasFieldValue(json, "m_SerializedDescriptor", "VertexDescription.Position"))
                {
                    continue;
                }

                return ReadStringField(json, "m_ObjectId");
            }

            return null;
        }


        // ── プロパティオブジェクト ────────────────────────────

        private static string F(float v) => v.ToString("0.0########", CultureInfo.InvariantCulture);

        private static string BuildFloatProperty((string name, string refName, float val, string objId) p)
        {
            string g = Guid.NewGuid().ToString();
            string v = F(p.val);
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty\",\"m_ObjectId\":\"{p.objId}\",\"m_Guid\":{{\"m_GuidSerialized\":\"{g}\"}},\"promotedFromAssetID\":\"\",\"promotedFromCategoryName\":\"\",\"promotedOrdering\":-1,\"m_Name\":\"{p.name}\",\"m_DefaultRefNameVersion\":1,\"m_RefNameGeneratedByDisplayName\":\"{p.name}\",\"m_DefaultReferenceName\":\"{p.refName}\",\"m_OverrideReferenceName\":\"\",\"m_GeneratePropertyBlock\":true,\"m_UseCustomSlotLabel\":false,\"m_CustomSlotLabel\":\"\",\"m_DismissedVersion\":0,\"m_Precision\":0,\"overrideHLSLDeclaration\":false,\"hlslDeclarationOverride\":0,\"hideConnector\":false,\"m_Hidden\":false,\"m_PerRendererData\":false,\"m_customAttributes\":[],\"m_Value\":{v},\"m_FloatType\":0,\"m_LiteralFloatMode\":false,\"m_RangeValues\":{{\"x\":0.0,\"y\":1.0}},\"m_SliderType\":0,\"m_SliderPower\":3.0,\"m_EnumType\":0,\"m_CSharpEnumString\":\"\",\"m_EnumNames\":[\"Default\"],\"m_EnumValues\":[0]}}";
        }

        private static string BuildVector4Property((string name, string refName, float val, string objId) p)
        {
            string g = Guid.NewGuid().ToString();
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty\",\"m_ObjectId\":\"{p.objId}\",\"m_Guid\":{{\"m_GuidSerialized\":\"{g}\"}},\"promotedFromAssetID\":\"\",\"promotedFromCategoryName\":\"\",\"promotedOrdering\":-1,\"m_Name\":\"{p.name}\",\"m_DefaultRefNameVersion\":1,\"m_RefNameGeneratedByDisplayName\":\"{p.name}\",\"m_DefaultReferenceName\":\"{p.refName}\",\"m_OverrideReferenceName\":\"\",\"m_GeneratePropertyBlock\":true,\"m_UseCustomSlotLabel\":false,\"m_CustomSlotLabel\":\"\",\"m_DismissedVersion\":0,\"m_Precision\":0,\"overrideHLSLDeclaration\":false,\"hlslDeclarationOverride\":0,\"hideConnector\":false,\"m_Hidden\":false,\"m_PerRendererData\":false,\"m_customAttributes\":[],\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}}}}";
        }

        // ── スロット ──────────────────────────────────────────

        private static string BuildVector1OutputSlot(string id)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector1MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":0,\"m_DisplayName\":\"Out\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"Out\",\"m_StageCapability\":3,\"m_CustomBinding\":\"\",\"m_Value\":0.0,\"m_DefaultValue\":0.0,\"m_Labels\":[],\"m_LiteralMode\":false}}";

        private static string BuildVector3OutputSlot(string id, int slotId = 0, string name = "Out")
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector3MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":3,\"m_CustomBinding\":\"\",\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":0}}";

        private static string BuildVector3InputSlot(string id, int slotId, string name)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector3MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":3,\"m_CustomBinding\":\"\",\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":0}}";

        private static string BuildFloatInputSlot(string id, int slotId, string name)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector1MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":3,\"m_CustomBinding\":\"\",\"m_Value\":0.0,\"m_DefaultValue\":0.0,\"m_Labels\":[],\"m_LiteralMode\":false}}";

        private static string BuildPositionOutputSlot(string id)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.PositionMaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":0,\"m_DisplayName\":\"Position\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_ShaderOutputName\":\"Position\",\"m_StageCapability\":2,\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":4}}";

        // ── ノード ────────────────────────────────────────────

        private static string BuildPropertyNode(string nodeId, string propId, string slotId)
            => $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.PropertyNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"Property\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-1600.0,\"y\":-600.0,\"width\":200.0,\"height\":34.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[],\"m_Precision\":0,\"m_PreviewExpanded\":true,\"m_DismissedVersion\":0,\"m_PreviewMode\":2,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_Property\":{{\"m_Id\":\"{propId}\"}}}}";

        private static string BuildPositionNode(string nodeId, string slotId)
            => $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.PositionNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"Position\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-800.0,\"y\":-200.0,\"width\":200.0,\"height\":314.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[\"location\"],\"m_Precision\":1,\"m_PreviewExpanded\":true,\"m_DismissedVersion\":0,\"m_PreviewMode\":2,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_Space\":4,\"m_PositionSource\":0}}";

        private static string BuildCFNNode(string nodeId, string[] slotIds)
        {
            string slots = string.Join(", ", System.Array.ConvertAll(slotIds, s => $"{{\"m_Id\":\"{s}\"}}"));
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.CustomFunctionNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"{FUNCTION_NAME} (Custom Function)\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-400.0,\"y\":-200.0,\"width\":269.0,\"height\":238.0}}}},\"m_Slots\":[{slots}],\"synonyms\":[\"code\",\"HLSL\"],\"m_Precision\":1,\"m_PreviewExpanded\":false,\"m_DismissedVersion\":0,\"m_PreviewMode\":0,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_SourceType\":0,\"m_FunctionName\":\"{FUNCTION_NAME}\",\"m_FunctionSource\":\"{WARP_NODE_GUID}\",\"m_FunctionSourceUsePragmas\":true,\"m_FunctionBody\":\"Enter function body here...\"}}";
        }

        // ── 配列更新 ──────────────────────────────────────────

        private static string InjectIdRefs(string json, string arrayKey, string[] ids)
        {
            int keyIdx = json.IndexOf(arrayKey, StringComparison.Ordinal);
            if (keyIdx < 0) return json;
            int bracket = json.IndexOf('[', keyIdx);
            if (bracket < 0) return json;

            string after = json.Substring(bracket + 1).TrimStart();
            bool hasExisting = after.Length > 0 && after[0] != ']';
            var sb = new StringBuilder();
            for (int i = 0; i < ids.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append($"{{\"m_Id\":\"{ids[i]}\"}}");
            }

            if (hasExisting) sb.Append(',');
            return json.Insert(bracket + 1, sb.ToString());
        }


        // ── エッジ ────────────────────────────────────────────

        private static void AddEdge(StringBuilder sb, string fromNode, int fromSlot, string toNode, int toSlot)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append($"{{\"m_OutputSlot\":{{\"m_Node\":{{\"m_Id\":\"{fromNode}\"}},\"m_SlotId\":{fromSlot}}},\"m_InputSlot\":{{\"m_Node\":{{\"m_Id\":\"{toNode}\"}},\"m_SlotId\":{toSlot}}}}}");
        }

        private static string InjectEdges(string rootJson, string edgesJson)
        {
            int keyIdx = rootJson.IndexOf("\"m_Edges\"", StringComparison.Ordinal);
            if (keyIdx < 0) return rootJson;
            int bracket = rootJson.IndexOf('[', keyIdx);
            if (bracket < 0) return rootJson;

            string after = rootJson.Substring(bracket + 1).TrimStart();
            bool hasExisting = after.Length > 0 && after[0] != ']';
            // 既存要素の後ろへ追加する。[,{...}] になる先頭カンマは不正。
            string insertion = hasExisting ? edgesJson + "," : edgesJson;
            return rootJson.Insert(bracket + 1, insertion);
        }




        private static string InjectEdges(
            string rootJson, string edgesJson, string positionBlockId)
        {
            string filteredRoot = RemovePositionInputEdges(rootJson, positionBlockId);
            return InjectEdges(filteredRoot, edgesJson);
        }

        private static string RemovePositionInputEdges(string rootJson, string positionBlockId)
        {
            int keyIdx = rootJson.IndexOf("\"m_Edges\"", StringComparison.Ordinal);
            if (keyIdx < 0) return rootJson;
            int open = rootJson.IndexOf('[', keyIdx);
            if (open < 0) return rootJson;
            int close = FindMatchingArrayEnd(rootJson, open);
            if (close < 0) return rootJson;

            string arrayText = rootJson.Substring(open + 1, close - open - 1);
            var kept = new List<string>();
            foreach (string edge in ParseArrayObjects(arrayText))
            {
                if (!IsPositionInputEdge(edge, positionBlockId))
                    kept.Add(edge);
            }

            string replacement = kept.Count == 0
                ? string.Empty
                : "\n" + string.Join(",\n", kept) + "\n";
            return rootJson.Substring(0, open + 1) + replacement + rootJson.Substring(close);
        }

        private static int FindMatchingArrayEnd(string text, int open)
        {
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"') inString = true;
                else if (c == '[') depth++;
                else if (c == ']' && --depth == 0) return i;
            }
            return -1;
        }

        private static IEnumerable<string> ParseArrayObjects(string arrayText)
        {
            int start = -1;
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < arrayText.Length; i++)
            {
                char c = arrayText[i];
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
                    continue;
                }

                if (c == '{')
                {
                    if (depth == 0) start = i;
                    depth++;
                }
                else if (c == '}' && depth > 0)
                {
                    depth--;
                    if (depth == 0 && start >= 0)
                    {
                        yield return arrayText.Substring(start, i - start + 1);
                        start = -1;
                    }
                }
            }
        }

        private static bool IsPositionInputEdge(string edge, string positionBlockId)
        {
            string pattern = "\"m_InputSlot\"\\s*:\\s*\\{.*?\"m_Node\"\\s*:\\s*\\{\\s*\"m_Id\"\\s*:\\s*\""
                + Regex.Escape(positionBlockId) + "\"";
            return Regex.IsMatch(edge, pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
        }
        private static bool ContainsInjectedFunction(string text)
        {
            return Regex.IsMatch(
                text,
                "\"m_FunctionName\"\\s*:\\s*\"RadialWarpToObject\"",
                RegexOptions.CultureInvariant);
        }

        private static bool HasFieldValue(string json, string field, string value)
        {
            string pattern = "\"" + Regex.Escape(field) +
                "\"\\s*:\\s*\"" + Regex.Escape(value) + "\"";
            return Regex.IsMatch(json, pattern, RegexOptions.CultureInvariant);
        }

        private static string ReadStringField(string json, string field)
        {
            string pattern = "\"" + Regex.Escape(field) + "\"\\s*:\\s*\"([^\"]*)\"";
            Match match = Regex.Match(json, pattern, RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static int FindFirstSlotNumber(List<JsonObject> objects, string nodeId)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (!HasFieldValue(json, "m_ObjectId", nodeId)) continue;

                Match slotRef = Regex.Match(
                    json,
                    "\"m_Slots\"\\s*:\\s*\\[\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"([^\"]+)\"",
                    RegexOptions.CultureInvariant);
                if (!slotRef.Success) return 0;

                for (int j = 0; j < objects.Count; j++)
                {
                    string slotJson = objects[j].json;
                    if (!HasFieldValue(slotJson, "m_ObjectId", slotRef.Groups[1].Value))
                        continue;

                    Match id = Regex.Match(
                        slotJson,
                        "\"m_Id\"\\s*:\\s*(-?\\d+)",
                        RegexOptions.CultureInvariant);
                    return id.Success && int.TryParse(id.Groups[1].Value, out int number)
                        ? number
                        : 0;
                }

                return 0;
            }

            return 0;
        }

        private static void WriteGraph(
            string fullPath, string rootJson, List<JsonObject> objects, List<string> newObjects)
        {
            var sb = new StringBuilder();
            sb.Append(rootJson).Append("\n\n");
            for (int i = 1; i < objects.Count; i++)
                sb.Append(objects[i].json).Append("\n\n");
            if (newObjects != null)
            {
                for (int i = 0; i < newObjects.Count; i++)
                    sb.Append(newObjects[i]).Append("\n\n");
            }

            File.WriteAllText(fullPath, sb.ToString());
        }


    }
}