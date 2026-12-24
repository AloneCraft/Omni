using Omni.Converter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using System.Text.RegularExpressions;

namespace Omni.ActiveGraph
{
    /// <summary>
    /// .shadergraph ファイルに <c>RadialKeepObjectPosition</c> Custom Function Node と
    /// camera-relative <c>_RadialGlobal_*</c> schemaを所有範囲内で自動注入・更新します。
    /// VertexDescription はObject座標を保持したままにし、Absolute World → Object の
    /// float round-trip をGraph経路へ作りません。
    /// </summary>
    public static partial class OmniShaderGraphInjector
    {
        private const string WARP_NODE_GUID = "6e2e3a1bc1263e542af0686d40fdbe2e";
        private const string FUNCTION_NAME = "RadialKeepObjectPosition";
        private const string LOGICAL_VIEW_FUNCTION_NAME = "RadialGetLogicalViewDirection";
        private const string PRESERVE_EMISSION_FUNCTION_NAME = "RadialPreserveEmission";
        private const string PRESERVE_DECAL_ALPHA_FUNCTION_NAME = "RadialPreserveDecalAlpha";
        private const string PRESERVE_FULLSCREEN_COLOR_FUNCTION_NAME = "RadialPreserveFullscreenColor";
        private const string FULLSCREEN_DEPTH_FUNCTION_NAME = "RadialFullscreenDepth";
        private const string FULLSCREEN_WORLD_POSITION_FUNCTION_NAME = "RadialFullscreenWorldPosition";
        private const string FULLSCREEN_LINEAR_SCENE_DEPTH_FUNCTION_NAME = "RadialFullscreenLinearSceneDepth";
        /// <summary>Fullscreen の Depth Write Mode（FullscreenDepthWriteMode の順）ごとの深度のブロック。</summary>
        private static readonly string[] FULLSCREEN_DEPTH_BLOCKS =
        {
            "SurfaceDescription.FullscreenEyeDepth",
            "SurfaceDescription.FullscreenLinear01Depth",
            "SurfaceDescription.FullscreenRawDepth",
        };
        private const string LOGICAL_VIEW_BLOCK_NAME = "OmniLogicalViewDirection";

        private sealed class PropertyDefinition
        {
            internal readonly string Name;
            internal readonly string ReferenceName;
            internal readonly bool IsVector;
            internal readonly string DefaultValue;

            internal PropertyDefinition(string name, string referenceName, bool isVector, string defaultValue)
            {
                Name = name;
                ReferenceName = referenceName;
                IsVector = isVector;
                DefaultValue = defaultValue;
            }
        }

        // ここが ShaderGraph Blackboard の正本です。CFNに未接続のper-object packetも
        // HLSL hook が直接読むため、property declaration 自体を必ず生成します。
        private static readonly PropertyDefinition[] CURRENT_PROPERTIES =
        {
            new PropertyDefinition("RadialGlobal_EyeRelative", "_RadialGlobal_EyeRelative", true, "{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_EyeRelativeExponent", "_RadialGlobal_EyeRelativeExponent", false, "0.0"),
            new PropertyDefinition("RadialGlobal_ViewRow0", "_RadialGlobal_ViewRow0", true, "{\"x\":1.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_ViewRow1", "_RadialGlobal_ViewRow1", true, "{\"x\":0.0,\"y\":1.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_ViewRow2", "_RadialGlobal_ViewRow2", true, "{\"x\":0.0,\"y\":0.0,\"z\":-1.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_Mode", "_RadialGlobal_Mode", false, "0.0"),
            new PropertyDefinition("RadialGlobal_Log2ViewScale", "_RadialGlobal_Log2ViewScale", false, "0.0"),
            new PropertyDefinition("RadialGlobal_UseRadialTransform", "_RadialGlobal_UseRadialTransform", false, "0.0"),
            new PropertyDefinition("RadialGlobal_RadialTransformRelative", "_RadialGlobal_RadialTransformRelative", true, "{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformExponents", "_RadialGlobal_RadialTransformExponents", true, "{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformBasisRow0", "_RadialGlobal_RadialTransformBasisRow0", true, "{\"x\":1.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformBasisRow1", "_RadialGlobal_RadialTransformBasisRow1", true, "{\"x\":0.0,\"y\":1.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformBasisRow2", "_RadialGlobal_RadialTransformBasisRow2", true, "{\"x\":0.0,\"y\":0.0,\"z\":1.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformNormalRow0", "_RadialGlobal_RadialTransformNormalRow0", true, "{\"x\":1.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformNormalRow1", "_RadialGlobal_RadialTransformNormalRow1", true, "{\"x\":0.0,\"y\":1.0,\"z\":0.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_RadialTransformNormalRow2", "_RadialGlobal_RadialTransformNormalRow2", true, "{\"x\":0.0,\"y\":0.0,\"z\":1.0,\"w\":0.0}"),
            new PropertyDefinition("RadialGlobal_UseRigidAnchor", "_RadialGlobal_UseRigidAnchor", false, "0.0"),
            new PropertyDefinition("RadialGlobal_LabelVisible", "_RadialGlobal_LabelVisible", false, "1.0"),
        };

        // PositionOS + 下記7入力 + Out の9スロット。絶対World座標はGraphを通しません。
        private static readonly int[] CONNECTED_PROPERTY_INDICES = { 0, 1, 5, 6, 2, 3, 4 };
        private static readonly string[] CONNECTED_INPUT_NAMES =
        {
            "EyeRelative", "EyeRelativeExponent", "Mode", "Log2ViewScale", "ViewRow0", "ViewRow1", "ViewRow2"
        };
        private sealed class StableIds
        {
            private readonly string scope;

            internal StableIds(string shaderGraphPath)
            {
                scope = (shaderGraphPath ?? string.Empty)
                    .Replace('\\', '/')
                    .ToLowerInvariant();
            }

            internal string For(string role) => StableObjectId(scope + "|" + role);
        }

        private static string StableObjectId(string value)
        {
            using (SHA256 hash = SHA256.Create())
            {
                byte[] bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(value));
                return BitConverter.ToString(bytes, 0, 16)
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        private static string StableSerializedGuid(string objectId) =>
            Guid.ParseExact(StableObjectId(objectId + "|property-guid"), "N").ToString();

        /// <summary>
        /// 変換先のShaderGraphへ現在のRadial schemaを注入します。既存の注入があれば、
        /// 注入器が所有するproperty/node/edgeだけを置き換えます。
        /// </summary>
        public static void InjectRadialWarp(string shaderGraphPath)
        {
            if (string.IsNullOrEmpty(shaderGraphPath))
                throw new ArgumentException("ShaderGraph path is empty.", nameof(shaderGraphPath));

            string fullPath = Path.GetFullPath(shaderGraphPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    $"ShaderGraph file was not found: {shaderGraphPath}", fullPath);
            }

            byte[] sourceBytes = File.ReadAllBytes(fullPath);
            byte[] injectedBytes = CreateInjectedGraphBytes(sourceBytes, shaderGraphPath);
            if (!ReferenceEquals(sourceBytes, injectedBytes))
                File.WriteAllBytes(fullPath, injectedBytes);
        }

        /// <summary>
        /// 生成先のasset pathをIDの正本として、書込み前に注入結果を計算します。
        /// 注入対象外または現行schemaなら入力バイト列をそのまま返します。
        /// </summary>
        internal static byte[] CreateInjectedGraphBytes(byte[] sourceBytes, string destinationGraphPath)
        {
            if (sourceBytes == null) throw new ArgumentNullException(nameof(sourceBytes));
            if (string.IsNullOrEmpty(destinationGraphPath))
                throw new ArgumentException("ShaderGraph path is empty.", nameof(destinationGraphPath));

            string text;
            using (var reader = new StreamReader(new MemoryStream(sourceBytes, false), Encoding.UTF8, true))
                text = reader.ReadToEnd();
            // Shader Graph 10 より前の形式（Master Node）は、Shader Graph の取り込みと同じ方法で今の形式へ上げてから注入します。
            if (OmniShaderGraphLegacyUpgrader.IsLegacyFormat(text))
            {
                if (!OmniShaderGraphLegacyUpgrader.TryUpgrade(text, string.Empty, out string upgraded, out string upgradeReason))
                    throw new InvalidDataException($"{upgradeReason}: {destinationGraphPath}");
                text = upgraded;
                sourceBytes = new UTF8Encoding(false).GetBytes(upgraded);
            }
            // Fullscreen Graph は画面全体の三角形を描くため、Logical object の頂点を
            // 対数圧縮してはいけません。頂点は触らず、深度バッファ（Radialの写像後の深度）から
            // 物理の深度・world位置を復元する契約（RadialWarpNode.hlslのSceneDepth置換）だけを有効にします。
            if (text.IndexOf(
                    "UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget",
                    StringComparison.Ordinal) >= 0)
            {
                return InjectRadialFullscreen(destinationGraphPath, text, sourceBytes);
            }

            // Decal Graph はDecal Projectorの投影ボリューム用passを持ちます。Meshの
            // VertexDescriptionへRadial頂点変換は注入せず、scene depthの逆変換を
            // 有効にする意味保存Alphaノードと、Radialのper-object packetの宣言を追加します。
            if (text.IndexOf(
                    "UnityEditor.Rendering.Universal.ShaderGraph.UniversalDecalSubTarget",
                    StringComparison.Ordinal) >= 0)
            {
                return InjectRadialDecalProjector(destinationGraphPath, text, sourceBytes);
            }

            // 一般の Graph は Vertex の Position へ注入します。物理照明の約束（OMNI_RADIAL_SHADERGRAPH_PATH）を確かめた
            // URP の Lit／Unlit／Six-Way／Terrain Lit の SubTarget を通し、それ以外（Canvas・UI、2D の Sprite、URP 以外の Target）は
            // 理由付きで止めます（Fail Closed。もっともらしいが根拠のない描画を出さない）。
            if (!TryValidateGeneralSubTargets(text, out string subTargetReason))
                throw new InvalidDataException($"{subTargetReason}: {destinationGraphPath}");

            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0)
                throw new InvalidDataException(
                    $"ShaderGraph contains no serializable objects: {destinationGraphPath}");
            // 視線を作るノードを論理視線へ差し替えます（OmniShaderGraphViewDirection.cs）。投影の注入より先に行い、
            // 投影が現行schemaの Graph でも、差し替えが要るなら書き換えた写しを返します。
            var stableIds = new StableIds(destinationGraphPath);
            string rootJson = objects[0].json;
            var newObjs = new List<string>();
            bool rewroteView = RewriteViewDirectionUsage(objects, ref rootJson, newObjs, stableIds);
            if (IsCurrentSchema(objects))
            {
                Debug.Log($"[ShaderGraphInjector] 現行schema: {destinationGraphPath}");
                return rewroteView ? BuildGraphBytes(rootJson, objects, newObjs) : sourceBytes;
            }

            string posBlockId = FindPositionBlockId(objects);
            bool hasPositionBlock = !string.IsNullOrEmpty(posBlockId);

            bool upgrading = HasOwnedInjection(objects);
            bool hasPositionSource;
            string positionSourceNode;
            int positionSourceSlot;
            if (upgrading)
            {
                CaptureOwnedPositionSource(
                    objects,
                    rootJson,
                    out hasPositionSource,
                    out positionSourceNode,
                    out positionSourceSlot);
                StripOwnedInjection(objects, ref rootJson);
                if (HasPositionInputEdges(rootJson, posBlockId))
                {
                    throw new InvalidDataException(
                        $"ShaderGraph Position input is owned by another node: {destinationGraphPath}");
                }
            }
            else
            {
                if (hasPositionBlock)
                {
                    // 元Graphの頂点変形出力を保存し、CFNのPositionOS入力へ付け替えます。
                    // ここを破棄するとVegetationSSS等の風・波・頂点アニメーションが失われます。
                    hasPositionSource = TryGetInputSource(
                        rootJson,
                        posBlockId,
                        inputSlot: null,
                        out positionSourceNode,
                        out positionSourceSlot);
                    rootJson = RemovePositionInputEdges(rootJson, posBlockId);
                }
                else
                {
                    hasPositionSource = false;
                    positionSourceNode = null;
                    positionSourceSlot = 0;
                }
            }

            var d = new Ids(stableIds);
            int posBlockSlot = hasPositionBlock
                ? FindFirstSlotNumber(objects, posBlockId)
                : 0;
            if (!hasPositionBlock)
            {
                posBlockId = stableIds.For("position-block");
                string positionBlockSlot = stableIds.For("position-block-slot");
                newObjs.Add(BuildPositionBlock(posBlockId, positionBlockSlot));
                newObjs.Add(BuildPositionBlockSlot(positionBlockSlot));
            }

            for (int i = 0; i < CURRENT_PROPERTIES.Length; i++)
            {
                PropertyDefinition property = CURRENT_PROPERTIES[i];
                newObjs.Add(property.IsVector
                    ? BuildVector4Property(property, d.propertyIds[i])
                    : BuildFloatProperty(property, d.propertyIds[i]));
            }

            for (int i = 0; i < CONNECTED_PROPERTY_INDICES.Length; i++)
            {
                PropertyDefinition property = CURRENT_PROPERTIES[CONNECTED_PROPERTY_INDICES[i]];
                newObjs.Add(property.IsVector
                    ? BuildVector3OutputSlot(d.connectedPropSlots[i])
                    : BuildVector1OutputSlot(d.connectedPropSlots[i]));
                newObjs.Add(BuildPropertyNode(d.connectedPropNodes[i],
                    d.propertyIds[CONNECTED_PROPERTY_INDICES[i]], d.connectedPropSlots[i]));
            }

            if (!hasPositionSource)
            {
                string posOutSlotId = stableIds.For("position-output-slot");
                newObjs.Add(BuildPositionOutputSlot(posOutSlotId));
                newObjs.Add(BuildPositionNode(d.posNode, posOutSlotId));
            }

            int outputSlot = CONNECTED_PROPERTY_INDICES.Length + 1;
            var cfnSlots = new string[outputSlot + 1];
            for (int i = 0; i < cfnSlots.Length; i++)
                cfnSlots[i] = stableIds.For("function-slot-" + i);
            newObjs.Add(BuildVector3InputSlot(cfnSlots[0], 0, "PositionOS"));
            for (int i = 0; i < CONNECTED_PROPERTY_INDICES.Length; i++)
            {
                PropertyDefinition property = CURRENT_PROPERTIES[CONNECTED_PROPERTY_INDICES[i]];
                newObjs.Add(property.IsVector
                    ? BuildVector3InputSlot(cfnSlots[i + 1], i + 1, CONNECTED_INPUT_NAMES[i])
                    : BuildFloatInputSlot(cfnSlots[i + 1], i + 1, CONNECTED_INPUT_NAMES[i]));
            }
            newObjs.Add(BuildVector3OutputSlot(cfnSlots[outputSlot], outputSlot, "Out"));
            newObjs.Add(BuildCFNNode(d.cfnNode, FUNCTION_NAME, cfnSlots));

            // Lit Graphだけは、Logical視線を頂点CustomInterpolatorへ運び、fragmentの
            // PBR初期化前に恒等Emissionノードで保存します。Unlit GraphにはEmission
            // blockがないため、不要なCI/varyingを追加しません。
            string emissionBlockId = FindBlockNodeId(objects, "SurfaceDescription.Emission");
            bool injectPhysicalView = !string.IsNullOrEmpty(emissionBlockId);
            int emissionBlockSlot = injectPhysicalView
                ? FindFirstSlotNumber(objects, emissionBlockId)
                : 0;
            string emissionSourceNode = null;
            int emissionSourceSlot = 0;
            int emissionSourceCount = injectPhysicalView
                ? CountInputEdges(rootJson, emissionBlockId, emissionBlockSlot)
                : 0;
            if (emissionSourceCount > 1)
            {
                throw new InvalidDataException(
                    $"ShaderGraph Emission has multiple input edges: {destinationGraphPath}");
            }

            bool hasEmissionSource = emissionSourceCount == 1 &&
                TryGetInputSource(
                    rootJson,
                    emissionBlockId,
                    emissionBlockSlot,
                    out emissionSourceNode,
                    out emissionSourceSlot);
            if (emissionSourceCount == 1)
                rootJson = RemoveInputEdges(rootJson, emissionBlockId, emissionBlockSlot);

            if (injectPhysicalView)
            {
                newObjs.Add(BuildVector3InputSlot(
                    d.logicalViewCfnSlots[0], 0, "PositionOS"));
                newObjs.Add(BuildVector3OutputSlot(
                    d.logicalViewCfnSlots[1], 1, "Out"));
                newObjs.Add(BuildCFNNode(
                    d.logicalViewCfnNode,
                    LOGICAL_VIEW_FUNCTION_NAME,
                    d.logicalViewCfnSlots));

                newObjs.Add(BuildVector3BlockInputSlot(
                    d.logicalViewBlockSlot,
                    LOGICAL_VIEW_BLOCK_NAME));
                newObjs.Add(BuildCustomInterpolatorBlock(
                    d.logicalViewBlock,
                    d.logicalViewBlockSlot));
                newObjs.Add(BuildVector3OutputSlot(
                    d.logicalViewInterpolatorSlot,
                    0,
                    LOGICAL_VIEW_BLOCK_NAME,
                    stageCapability: 2));
                newObjs.Add(BuildCustomInterpolatorNode(
                    d.logicalViewInterpolatorNode,
                    d.logicalViewInterpolatorSlot));

                newObjs.Add(BuildVector3InputSlot(
                    d.preserveEmissionCfnSlots[0], 0, "LogicalViewDirection"));
                newObjs.Add(BuildVector3InputSlot(
                    d.preserveEmissionCfnSlots[1], 1, "OriginalEmission"));
                newObjs.Add(BuildVector3OutputSlot(
                    d.preserveEmissionCfnSlots[2], 2, "Out"));
                newObjs.Add(BuildCFNNode(
                    d.preserveEmissionCfnNode,
                    PRESERVE_EMISSION_FUNCTION_NAME,
                    d.preserveEmissionCfnSlots));
            }

            var allNodeIds = new List<string>(CONNECTED_PROPERTY_INDICES.Length +
                (injectPhysicalView ? 6 : 2));
            for (int i = 0; i < d.connectedPropNodes.Length; i++) allNodeIds.Add(d.connectedPropNodes[i]);
            if (!hasPositionSource) allNodeIds.Add(d.posNode);
            if (!hasPositionBlock) allNodeIds.Add(posBlockId);
            allNodeIds.Add(d.cfnNode);
            if (!hasPositionBlock)
                rootJson = InjectContextBlockRef(rootJson, "m_VertexContext", posBlockId);
            if (injectPhysicalView)
            {
                allNodeIds.Add(d.logicalViewCfnNode);
                allNodeIds.Add(d.logicalViewInterpolatorNode);
                allNodeIds.Add(d.preserveEmissionCfnNode);
                // BlockNodeはContextだけでなくGraphData.m_Nodesにも登録する必要がある。
                // ShaderGraphはm_Nodesの参照からslot.ownerを復元するため、Context参照だけでは
                // ValidateContextBlocks時にownerがnullとなりNullReferenceExceptionになる。
                allNodeIds.Add(d.logicalViewBlock);
                rootJson = InjectContextBlockRef(
                    rootJson,
                    "m_VertexContext",
                    d.logicalViewBlock);
            }

            rootJson = InjectIdRefs(rootJson, "\"m_Properties\"", d.propertyIds);
            rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", allNodeIds.ToArray());
            rootJson = InjectIdRefs(rootJson, "\"m_ChildObjectList\"", d.propertyIds);

            var edges = new StringBuilder();
            AddEdge(
                edges,
                hasPositionSource ? positionSourceNode : d.posNode,
                hasPositionSource ? positionSourceSlot : 0,
                d.cfnNode,
                0);
            for (int i = 0; i < d.connectedPropNodes.Length; i++)
                AddEdge(edges, d.connectedPropNodes[i], 0, d.cfnNode, i + 1);
            AddEdge(edges, d.cfnNode, outputSlot, posBlockId, posBlockSlot);
            if (injectPhysicalView)
            {
                AddEdge(
                    edges,
                    hasPositionSource ? positionSourceNode : d.posNode,
                    hasPositionSource ? positionSourceSlot : 0,
                    d.logicalViewCfnNode,
                    0);
                AddEdge(edges, d.logicalViewCfnNode, 1, d.logicalViewBlock, 0);
                AddEdge(edges, d.logicalViewInterpolatorNode, 0, d.preserveEmissionCfnNode, 0);
                if (hasEmissionSource)
                {
                    AddEdge(
                        edges,
                        emissionSourceNode,
                        emissionSourceSlot,
                        d.preserveEmissionCfnNode,
                        1);
                }
                AddEdge(
                    edges,
                    d.preserveEmissionCfnNode,
                    2,
                    emissionBlockId,
                    emissionBlockSlot);
            }
            rootJson = InjectEdges(rootJson, edges.ToString());

            byte[] result = BuildGraphBytes(rootJson, objects, newObjs);
            Debug.Log($"[ShaderGraphInjector] 注入完了: {destinationGraphPath}");
            return result;
        }

        /// <summary>
        /// Decal Graphの有効なfragment出力を型に合う恒等Custom Functionへ通し、Postgraphの
        /// ShaderPassDecal.hlslより前にRadialWarpNode.hlslをincludeさせます。
        /// Projector cubeへ通常Mesh用の頂点warpは入れず、scene depth復元の差し替えと、
        /// cubeのclip zのfar面への固定（RadialWarpNode.hlslのmacro）だけを行うDecal専用経路です。
        /// Mesh用Pass（DBufferMesh等）ではRadialの頂点フックが有効なため、Lit Graphと同じ
        /// _RadialGlobal_*をBlackboardへ宣言します（未宣言だとMesh用Passがコンパイルできない）。
        /// 全Passが同じUnityPerMaterialの宣言を読みます。
        /// </summary>
        private static byte[] InjectRadialDecalProjector(
            string shaderGraphPath,
            string text,
            byte[] sourceBytes)
        {
            List<JsonObject> objects = ParseObjects(text);
            DecalAlphaContract contract = ValidateDecalAlphaContract(
                objects, shaderGraphPath, requireInjection: false);
            bool hasFunction = !string.IsNullOrEmpty(contract.FunctionId);
            int declaredProperties = CountRadialPropertyDeclarations(objects);
            if (declaredProperties != 0 && declaredProperties != CURRENT_PROPERTIES.Length)
            {
                throw new InvalidDataException(
                    $"Decal ShaderGraph declares only part of the Radial properties: {shaderGraphPath}");
            }
            bool hasProperties = declaredProperties == CURRENT_PROPERTIES.Length;
            if (hasFunction && hasProperties && contract.UrpTargetIdToKeep == null &&
                !HasRetiredProperties(objects))
            {
                Debug.Log($"[ShaderGraphInjector] Decal Graph現行schema: {shaderGraphPath}");
                return sourceBytes;
            }

            var stableIds = new StableIds(shaderGraphPath);
            string rootJson = objects[0].json;
            if (hasFunction) StripRetiredPropertyDeclarations(objects, ref rootJson);
            // URP用の複製だけを絞り、両パイプライン用の原本は変更しない。
            if (contract.UrpTargetIdToKeep != null)
                rootJson = FilterRootArray(rootJson, "m_ActiveTargets", entry =>
                    ReadStringField(entry, "m_Id") == contract.UrpTargetIdToKeep);
            var newObjects = new List<string>();
            if (!hasFunction)
            {
                rootJson = InjectDecalAlphaFunction(rootJson, contract, stableIds, newObjects);
            }
            if (!hasProperties)
            {
                string[] propertyIds = new Ids(stableIds).propertyIds;
                for (int i = 0; i < CURRENT_PROPERTIES.Length; i++)
                {
                    PropertyDefinition property = CURRENT_PROPERTIES[i];
                    newObjects.Add(property.IsVector
                        ? BuildVector4Property(property, propertyIds[i])
                        : BuildFloatProperty(property, propertyIds[i]));
                }
                rootJson = InjectIdRefs(rootJson, "\"m_Properties\"", propertyIds);
                rootJson = InjectIdRefs(rootJson, "\"m_ChildObjectList\"", propertyIds);
            }

            byte[] result = BuildGraphBytes(rootJson, objects, newObjects);
            Debug.Log($"[ShaderGraphInjector] Decal Projector復元注入完了: {shaderGraphPath}");
            return result;
        }

        /// <summary>
        /// Fullscreen Graph用の注入です。頂点は変換せず、Radialのper-object propertyの宣言と、
        /// RadialWarpNode.hlslを展開させる恒等のBaseColorノードを足します（Fullscreen Graphは
        /// 必ずBaseColorを持ちます。Alphaを持たないGraphがあるため、Alphaではなく色を使います）。
        /// 展開されたScene Depth置換が、深度バッファの写像後の深度を物理の深度へ戻します（霧・深度表示など）。
        /// Depth Write を有効にした Graph では、深度のブロック（Eye／Linear01／Raw）の手前に変換のノードを挟み、
        /// Graph が書く物理の深度を、深度バッファと同じ写像後の深度へ直します（写像は視線の向きを保つので、画面の位置はそのまま）。
        /// </summary>
        private static byte[] InjectRadialFullscreen(
            string shaderGraphPath,
            string text,
            byte[] sourceBytes)
        {
            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0)
                throw new InvalidDataException(
                    $"ShaderGraph contains no serializable objects: {shaderGraphPath}");
            int declaredProperties = CountRadialPropertyDeclarations(objects);
            if (declaredProperties != 0 && declaredProperties != CURRENT_PROPERTIES.Length)
            {
                throw new InvalidDataException(
                    $"Fullscreen ShaderGraph declares only part of the Radial properties: {shaderGraphPath}");
            }

            bool hasProperties = declaredProperties == CURRENT_PROPERTIES.Length;
            bool hasFunction = false;
            bool hasDepthFunction = false;
            string colorBlockId = FindBlockNodeId(objects, "SurfaceDescription.BaseColor");
            foreach (JsonObject item in objects)
            {
                if (HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.CustomFunctionNode") &&
                    HasFieldValue(item.json, "m_FunctionName", PRESERVE_FULLSCREEN_COLOR_FUNCTION_NAME))
                    hasFunction = true;
                if (HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.CustomFunctionNode") &&
                    HasFieldValue(item.json, "m_FunctionName", FULLSCREEN_DEPTH_FUNCTION_NAME))
                    hasDepthFunction = true;
            }
            int depthMode = FindFullscreenDepthWriteMode(objects);
            string depthBlockId = depthMode >= 0 ? FindBlockNodeId(objects, FULLSCREEN_DEPTH_BLOCKS[depthMode]) : null;
            if (depthMode >= 0 && string.IsNullOrEmpty(depthBlockId))
            {
                throw new InvalidDataException(
                    $"Fullscreen ShaderGraph writes depth but has no {FULLSCREEN_DEPTH_BLOCKS[depthMode]} block: {shaderGraphPath}");
            }

            if (string.IsNullOrEmpty(colorBlockId))
            {
                throw new InvalidDataException(
                    $"Fullscreen ShaderGraph has no SurfaceDescription.BaseColor block: {shaderGraphPath}");
            }

            var stableIds = new StableIds(shaderGraphPath);
            var newObjects = new List<string>();
            string rootJson = InjectFullscreenWorldPositions(objects, stableIds, newObjects);
            if (depthMode < 0)
                rootJson = InjectFullscreenLinearSceneDepth(rootJson, objects, stableIds, newObjects);
            bool removedRetiredProperties = hasFunction && StripRetiredPropertyDeclarations(objects, ref rootJson);
            if (!removedRetiredProperties && newObjects.Count == 0 && hasFunction && hasProperties &&
                (depthMode < 0 || hasDepthFunction))
            {
                Debug.Log($"[ShaderGraphInjector] Fullscreen Graph現行schema: {shaderGraphPath}");
                return sourceBytes;
            }

            if (!hasFunction)
            {
                int colorSlotNumber = FindFirstSlotNumber(objects, colorBlockId);
                int sourceCount = CountInputEdges(rootJson, colorBlockId, colorSlotNumber);
                string sourceNode = null;
                int sourceSlot = 0;
                bool hasSource = sourceCount == 1 && TryGetInputSource(
                    rootJson, colorBlockId, colorSlotNumber, out sourceNode, out sourceSlot);
                if (sourceCount > 1)
                {
                    throw new InvalidDataException(
                        $"Fullscreen ShaderGraph BaseColor has multiple input edges: {shaderGraphPath}");
                }

                if (sourceCount == 1)
                    rootJson = RemoveInputEdges(rootJson, colorBlockId, colorSlotNumber);
                string functionNode = stableIds.For("fullscreen-function-node");
                string inputSlot = stableIds.For("fullscreen-function-input-slot");
                string outputSlot = stableIds.For("fullscreen-function-output-slot");
                newObjects.Add(BuildVector3InputSlot(inputSlot, 0, "OriginalColor"));
                newObjects.Add(BuildVector3OutputSlot(outputSlot, 1, "Out"));
                newObjects.Add(BuildCFNNode(
                    functionNode,
                    PRESERVE_FULLSCREEN_COLOR_FUNCTION_NAME,
                    new[] { inputSlot, outputSlot }));
                rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", new[] { functionNode });
                var edges = new StringBuilder();
                if (hasSource)
                    AddEdge(edges, sourceNode, sourceSlot, functionNode, 0);
                AddEdge(edges, functionNode, 1, colorBlockId, colorSlotNumber);
                rootJson = InjectEdges(rootJson, edges.ToString());
            }

            if (depthMode >= 0 && !hasDepthFunction)
            {
                int depthSlotNumber = FindFirstSlotNumber(objects, depthBlockId);
                int depthSourceCount = CountInputEdges(rootJson, depthBlockId, depthSlotNumber);
                if (depthSourceCount > 1)
                {
                    throw new InvalidDataException(
                        $"Fullscreen ShaderGraph depth block has multiple input edges: {shaderGraphPath}");
                }
                string depthSourceNode = null;
                int depthSourceSlot = 0;
                bool hasDepthSource = depthSourceCount == 1 && TryGetInputSource(
                    rootJson, depthBlockId, depthSlotNumber, out depthSourceNode, out depthSourceSlot);
                // 入力の線が無いブロック（定数の深度）は、その値を変換のノードの既定値にします。
                float constantDepth = hasDepthSource ? 0.0f : ReadBlockSlotFloat(objects, depthBlockId);
                if (depthSourceCount == 1)
                    rootJson = RemoveInputEdges(rootJson, depthBlockId, depthSlotNumber);
                string screenNode = stableIds.For("fullscreen-depth-screen-node");
                string screenSlot = stableIds.For("fullscreen-depth-screen-slot");
                string depthNode = stableIds.For("fullscreen-depth-function-node");
                string screenInput = stableIds.For("fullscreen-depth-screen-input");
                string depthInput = stableIds.For("fullscreen-depth-input");
                string modeInput = stableIds.For("fullscreen-depth-mode-input");
                string depthOutput = stableIds.For("fullscreen-depth-output");
                newObjects.Add(BuildVector4OutputSlot(screenSlot));
                newObjects.Add(BuildScreenPositionNode(screenNode, screenSlot));
                newObjects.Add(BuildVector4InputSlot(screenInput, 0, "ScreenPosition"));
                newObjects.Add(BuildFloatInputSlot(depthInput, 1, "Depth", constantDepth, stageCapability: 3));
                newObjects.Add(BuildFloatInputSlot(modeInput, 2, "Mode", depthMode, stageCapability: 3));
                newObjects.Add(BuildVector1OutputSlot(depthOutput, 3, "Out", stageCapability: 3));
                newObjects.Add(BuildCFNNode(
                    depthNode,
                    FULLSCREEN_DEPTH_FUNCTION_NAME,
                    new[] { screenInput, depthInput, modeInput, depthOutput }));
                rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", new[] { screenNode, depthNode });
                var depthEdges = new StringBuilder();
                AddEdge(depthEdges, screenNode, 0, depthNode, 0);
                if (hasDepthSource)
                    AddEdge(depthEdges, depthSourceNode, depthSourceSlot, depthNode, 1);
                AddEdge(depthEdges, depthNode, 3, depthBlockId, depthSlotNumber);
                rootJson = InjectEdges(rootJson, depthEdges.ToString());
            }

            if (!hasProperties)
            {
                string[] propertyIds = new Ids(stableIds).propertyIds;
                for (int i2 = 0; i2 < CURRENT_PROPERTIES.Length; i2++)
                {
                    PropertyDefinition property = CURRENT_PROPERTIES[i2];
                    newObjects.Add(property.IsVector
                        ? BuildVector4Property(property, propertyIds[i2])
                        : BuildFloatProperty(property, propertyIds[i2]));
                }
                rootJson = InjectIdRefs(rootJson, "\"m_Properties\"", propertyIds);
                rootJson = InjectIdRefs(rootJson, "\"m_ChildObjectList\"", propertyIds);
            }

            // 利用者の Custom Function(File)を、RadialWarpNode.hlsl を先に読む包むファイルへ付け替えます
            // (OmniShaderGraphInjector.FullscreenFunctions.cs)。
            WrapFullscreenUserFunctions(objects);
            byte[] result = BuildGraphBytes(rootJson, objects, newObjects);
            Debug.Log($"[ShaderGraphInjector] Fullscreen深度復元注入完了: {shaderGraphPath}");
            return result;
        }

        internal static byte[] NormalizeFullscreenLinearSceneDepth(byte[] graphBytes, string shaderGraphPath)
        {
            string graph = Encoding.UTF8.GetString(graphBytes);
            if (graph.IndexOf("UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget", StringComparison.Ordinal) < 0 ||
                graph.IndexOf("UnityEditor.ShaderGraph.SceneDepthNode", StringComparison.Ordinal) < 0)
                return graphBytes;
            List<JsonObject> objects = ParseObjects(graph);
            if (objects.Count == 0 || FindFullscreenDepthWriteMode(objects) >= 0) return graphBytes;

            var newObjects = new List<string>();
            string root = InjectFullscreenLinearSceneDepth(objects[0].json, objects, new StableIds(shaderGraphPath), newObjects);
            return newObjects.Count == 0 ? graphBytes : BuildGraphBytes(root, objects, newObjects);
        }

        private static string InjectFullscreenLinearSceneDepth(string root, List<JsonObject> objects,
            StableIds stableIds, List<string> newObjects)
        {
            const string edgeArray = "m_Edges";
            const int sceneDepthOutput = 1;
            const string precisionField = "\"m_Precision\"";
            var addedNodes = new List<string>();
            var edges = new StringBuilder();
            foreach (JsonObject item in objects)
            {
                if (!HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.SceneDepthNode") ||
                    ReadNumericField(item.json, "m_DepthSamplingMode") != "0")
                    continue;
                string source = ReadStringField(item.json, "m_ObjectId");
                string key = "fullscreen-linear-scene-depth-" + source;
                string function = stableIds.For(key);
                if (objects.Exists(candidate => ReadStringField(candidate.json, "m_ObjectId") == function)) continue;

                bool IsConsumer(string edge) => GetEdgeNodeId(edge, "m_OutputSlot") == source &&
                    GetEdgeSlotId(edge, "m_OutputSlot") == sceneDepthOutput;
                List<string> consumers = GetArrayObjects(root, edgeArray).FindAll(IsConsumer);
                if (consumers.Count == 0) continue;

                // The intermediate distance divided by the logical Far can be too small for half precision.
                const string singlePrecision = precisionField + ":1";
                const string precisionPattern = precisionField + "\\s*:\\s*\\d+";
                item.json = Regex.IsMatch(item.json, precisionPattern)
                    ? Regex.Replace(item.json, precisionPattern, singlePrecision)
                    : item.json.Insert(item.json.LastIndexOf('}'), "," + singlePrecision);

                string input = stableIds.For(key + "-input");
                string output = stableIds.For(key + "-output");
                newObjects.Add(BuildFloatInputSlot(input, 0, "NormalizedDepth", 0.0f, stageCapability: 2));
                newObjects.Add(BuildVector1OutputSlot(output, 1, "Out", stageCapability: 2));
                newObjects.Add(BuildCFNNode(function, FULLSCREEN_LINEAR_SCENE_DEPTH_FUNCTION_NAME, new[] { input, output }));
                addedNodes.Add(function);
                root = FilterRootArray(root, edgeArray, edge => !IsConsumer(edge));
                AddEdge(edges, source, sceneDepthOutput, function, 0);
                foreach (string consumer in consumers)
                    AddEdge(edges, function, 1, GetEdgeNodeId(consumer, "m_InputSlot"), GetEdgeSlotId(consumer, "m_InputSlot"));
            }

            return addedNodes.Count == 0 ? root : InjectEdges(InjectIdRefs(root, "\"m_Nodes\"", addedNodes.ToArray()), edges.ToString());
        }

        /// <summary>Fullscreen のワールド位置を読むノードへ、背景の位置復元を接続します。</summary>
        private static string InjectFullscreenWorldPositions(
            List<JsonObject> objects, StableIds stableIds, List<string> newObjects)
        {
            const string edgeArray = "m_Edges";
            string root = objects[0].json;
            string screenNode = stableIds.For("fullscreen-position-uv0");
            string rayNode = stableIds.For("fullscreen-position-uv1");
            var addedNodes = new List<string>();
            var edges = new StringBuilder();
            foreach (JsonObject item in objects)
            {
                if (!HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.PositionNode") ||
                    ReadNumericField(item.json, "m_PositionSource") != "0")
                    continue;
                string space = ReadNumericField(item.json, "m_Space");
                // Shader Graph CoordinateSpace の World と AbsoluteWorld。
                if (space != "2" && space != "4") continue;

                string position = ReadStringField(item.json, "m_ObjectId");
                string key = "fullscreen-position-" + position;
                string function = stableIds.For(key);
                bool IsConsumer(string edge) => GetEdgeNodeId(edge, "m_OutputSlot") == position &&
                    GetEdgeSlotId(edge, "m_OutputSlot") == 0 && GetEdgeNodeId(edge, "m_InputSlot") != function;
                List<string> consumers = GetArrayObjects(root, edgeArray).FindAll(IsConsumer);
                if (consumers.Count == 0) continue;

                string[] slots = { stableIds.For(key + "-position"), stableIds.For(key + "-screen"),
                    stableIds.For(key + "-ray"), stableIds.For(key + "-space"), stableIds.For(key + "-output") };
                newObjects.Add(BuildVector3InputSlot(slots[0], 0, "OriginalPosition"));
                newObjects.Add(BuildVector4InputSlot(slots[1], 1, "ScreenUv"));
                newObjects.Add(BuildVector4InputSlot(slots[2], 2, "ViewRay"));
                newObjects.Add(BuildFloatInputSlot(slots[3], 3, "AbsoluteWorld", space == "4" ? 1f : 0f, 3));
                newObjects.Add(BuildVector3OutputSlot(slots[4], 4, "Out"));
                newObjects.Add(BuildCFNNode(function, FULLSCREEN_WORLD_POSITION_FUNCTION_NAME, slots));
                addedNodes.Add(function);
                root = FilterRootArray(root, edgeArray, edge => !IsConsumer(edge));
                AddEdge(edges, position, 0, function, 0);
                AddEdge(edges, screenNode, 0, function, 1);
                AddEdge(edges, rayNode, 0, function, 2);
                foreach (string consumer in consumers)
                    AddEdge(edges, function, 4, GetEdgeNodeId(consumer, "m_InputSlot"), GetEdgeSlotId(consumer, "m_InputSlot"));
            }

            if (addedNodes.Count == 0) return root;
            // URP Fullscreen の標準テンプレートが深度と視線を取る Varyings と同じ値を使います。
            AddUvNode(screenNode, 0);
            AddUvNode(rayNode, 1);
            return InjectEdges(InjectIdRefs(root, "\"m_Nodes\"", addedNodes.ToArray()), edges.ToString());

            void AddUvNode(string node, int channel)
            {
                if (objects.Exists(item => ReadStringField(item.json, "m_ObjectId") == node)) return;
                string slot = stableIds.For("fullscreen-position-uv-slot-" + channel);
                newObjects.Add(BuildVector4OutputSlot(slot));
                newObjects.Add($"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.UVNode\",\"m_ObjectId\":\"{node}\",\"m_Name\":\"UV\",\"m_Slots\":[{{\"m_Id\":\"{slot}\"}}],\"m_OutputChannel\":{channel}}}");
                addedNodes.Add(node);
            }
        }

        /// <summary>
        /// Fullscreen の Graph が Depth Write を有効にしていれば、その Depth Write Mode（0 = Eye、1 = Linear01、2 = Raw）を返します。
        /// 書かなければ −1。
        /// </summary>
        private static int FindFullscreenDepthWriteMode(List<JsonObject> objects)
        {
            foreach (JsonObject item in objects)
            {
                if (!HasFieldValue(item.json, "m_Type", "UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget") &&
                    !HasFieldValue(item.json, "m_Type", "UnityEditor.Rendering.Fullscreen.ShaderGraph.FullscreenData"))
                    continue;
                Match write = Regex.Match(item.json, "\"m_DepthWrite\"\\s*:\\s*(true|false)");
                if (!write.Success)
                    continue;
                if (write.Groups[1].Value != "true")
                    return -1;
                Match mode = Regex.Match(item.json, "\"m_depthWriteMode\"\\s*:\\s*(\\d+)");
                int value = mode.Success ? int.Parse(mode.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
                if (value < 0 || value >= FULLSCREEN_DEPTH_BLOCKS.Length)
                    throw new InvalidDataException("Unknown Fullscreen depth write mode: " + value);
                return value;
            }
            return -1;
        }

        private static float ReadBlockSlotFloat(List<JsonObject> objects, string blockId)
        {
            foreach (JsonObject item in objects)
            {
                if (ReadStringField(item.json, "m_ObjectId") != blockId)
                    continue;
                Match slot = Regex.Match(item.json, "\"m_Slots\"\\s*:\\s*\\[\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"([0-9a-f]+)\"");
                if (!slot.Success)
                    return 0.0f;
                foreach (JsonObject candidate in objects)
                {
                    if (ReadStringField(candidate.json, "m_ObjectId") != slot.Groups[1].Value)
                        continue;
                    Match value = Regex.Match(candidate.json, "\"m_Value\"\\s*:\\s*(-?[0-9.eE+-]+)");
                    return value.Success
                        ? float.Parse(value.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                        : 0.0f;
                }
            }
            return 0.0f;
        }

        private static int CountRadialPropertyDeclarations(List<JsonObject> objects)
        {
            int count = 0;
            foreach (PropertyDefinition property in CURRENT_PROPERTIES)
            {
                foreach (JsonObject item in objects)
                {
                    if ((HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty") ||
                         HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty")) &&
                        HasFieldValue(item.json, "m_DefaultReferenceName", property.ReferenceName))
                    {
                        count++;
                        break;
                    }
                }
            }
            return count;
        }

        private static string InjectDecalAlphaFunction(
            string rootJson, DecalAlphaContract contract, StableIds stableIds, List<string> newObjects)
        {
            string blockId = contract.BlockId;
            int blockSlot = contract.SlotNumber;
            int sourceCount = CountInputEdges(rootJson, blockId, blockSlot);
            string sourceNode = null;
            int sourceSlot = 0;
            bool hasSource = sourceCount == 1 && TryGetInputSource(rootJson, blockId, blockSlot, out sourceNode, out sourceSlot);
            if (sourceCount == 1) rootJson = RemoveInputEdges(rootJson, blockId, blockSlot);
            string functionNode = stableIds.For("decal-function-node");
            string inputSlot = stableIds.For("decal-function-input-slot");
            string outputSlot = stableIds.For("decal-function-output-slot");
            if (contract.Port.IsNormal)
            {
                newObjects.Add(BuildDecalNormalInputSlot(inputSlot, contract.Port.InputName, contract.NormalSlotJson));
                newObjects.Add(BuildVector3OutputSlot(outputSlot, 1, "Out", stageCapability: 2));
            }
            else
            {
                newObjects.Add(BuildFloatInputSlot(inputSlot, 0, contract.Port.InputName, contract.Value, stageCapability: 2));
                newObjects.Add(BuildVector1OutputSlot(outputSlot, 1, "Out", stageCapability: 2));
            }
            newObjects.Add(BuildCFNNode(functionNode, contract.Port.FunctionName, new[] { inputSlot, outputSlot }));
            rootJson = InjectIdRefs(rootJson, "\"m_Nodes\"", new[] { functionNode });
            var edges = new StringBuilder();
            if (hasSource) AddEdge(edges, sourceNode, sourceSlot, functionNode, 0);
            AddEdge(edges, functionNode, 1, blockId, blockSlot);
            return InjectEdges(rootJson, edges.ToString());
        }

        private sealed class DecalAlphaContract
        {
            internal string BlockId;
            internal int SlotNumber;
            internal float Value;
            internal string NormalSlotJson;
            internal string UrpTargetIdToKeep;
            internal DecalFragmentPort Port;
            internal string FunctionId;
        }

        /// <summary>
        /// Material受入と再注入で同じDecal契約を検証します。孤立CFNの名前だけで成功させません。
        /// </summary>
        /// <summary>
        /// Graphの分類（GraphDataの<c>m_Path</c>）を差し替えます。ShaderGraphのShader名は
        /// 「分類/ファイル名」なので、同梱する標準URP Graphを元のURP Graphと同名にしないために使います。
        /// </summary>
        internal static byte[] SetGraphCategory(byte[] graphBytes, string category)
        {
            if (graphBytes == null) throw new ArgumentNullException(nameof(graphBytes));
            if (string.IsNullOrEmpty(category) || category.IndexOf('"') >= 0 || category.IndexOf('\\') >= 0)
                throw new ArgumentException("ShaderGraph category is empty or not a plain JSON string.", nameof(category));

            string text;
            using (var reader = new StreamReader(new MemoryStream(graphBytes, false), Encoding.UTF8, true))
                text = reader.ReadToEnd();
            List<JsonObject> objects = ParseObjects(text);
            if (objects.Count == 0)
                throw new InvalidDataException("ShaderGraph contains no serializable objects.");
            string rootJson = objects[0].json;
            MatchCollection matches = Regex.Matches(
                rootJson, "\"m_Path\"\\s*:\\s*\"[^\"]*\"", RegexOptions.CultureInvariant);
            if (matches.Count != 1)
                throw new InvalidDataException("ShaderGraph root must declare exactly one m_Path.");
            Match match = matches[0];
            rootJson = rootJson.Substring(0, match.Index) +
                "\"m_Path\": \"" + category + "\"" +
                rootJson.Substring(match.Index + match.Length);
            return BuildGraphBytes(rootJson, objects, null);
        }

        internal static byte[] AddTerrainPatchNormalVariant(byte[] graphBytes, string destinationGraphPath)
        {
            const string terrainTarget = "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTerrainLitSubTarget";
            const string keyword = "ENABLE_TERRAIN_PERPIXEL_NORMAL";
            string source = Encoding.UTF8.GetString(graphBytes);
            if (!source.Contains(terrainTarget, StringComparison.Ordinal)) return graphBytes;

            List<JsonObject> objects = ParseObjects(source);
            if (!objects.Exists(item => HasFieldValue(item.json, "m_Type", terrainTarget))) return graphBytes;
            string id = new StableIds(destinationGraphPath).For("terrain-patch-pixel-normal-keyword");
            if (objects.Exists(item => HasFieldValue(item.json, "m_ObjectId", id))) return graphBytes;
            // Mesh patch の Material は実行中に作るため、Playerにも両方のvariantを含める。
            string variant = $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.ShaderKeyword\"," +
                $"\"m_ObjectId\":\"{id}\",\"m_Guid\":{{\"m_GuidSerialized\":\"{StableSerializedGuid(id)}\"}}," +
                $"\"m_Name\":\"Omni Terrain Patch Pixel Normal\",\"m_DefaultRefNameVersion\":1," +
                $"\"m_OverrideReferenceName\":\"{keyword}\",\"m_GeneratePropertyBlock\":false," +
                "\"m_KeywordType\":0,\"m_KeywordDefinition\":1,\"m_KeywordScope\":0,\"m_KeywordStages\":63," +
                "\"m_Entries\":[],\"m_Value\":0,\"m_IsEditable\":false}";
            string root = InjectIdRefs(objects[0].json, "\"m_Keywords\"", new[] { id });
            return BuildGraphBytes(root, objects, new List<string> { variant });
        }

        /// <summary>一般の注入（Vertex の Position）で物理照明の約束を確かめた URP の SubTarget。</summary>
        internal static readonly string[] SupportedGeneralSubTargets =
        {
            "UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget",
            "UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget",
            "UnityEditor.Rendering.Universal.ShaderGraph.UniversalSixWaySubTarget",
            "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTerrainLitSubTarget",
        };

        /// <summary>
        /// Graph の URP の SubTarget が、一般の注入で扱えるものだけかを確かめます。URP の SubTarget が1つも無い Graph
        /// （Built-in や VFX の Target だけの Graph）も扱えません。
        /// </summary>
        internal static bool TryValidateGeneralSubTargets(string text, out string reason)
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(text ?? string.Empty,
                         "\"m_Type\"\\s*:\\s*\"(UnityEditor\\.Rendering\\.Universal\\.ShaderGraph\\.Universal[A-Za-z]*SubTarget)\""))
            {
                found.Add(match.Groups[1].Value);
            }
            if (found.Count == 0)
            {
                reason = "ShaderGraph has no URP SubTarget that Omni can make Radial";
                return false;
            }
            var unsupported = new List<string>();
            foreach (string subTarget in found)
            {
                if (Array.IndexOf(SupportedGeneralSubTargets, subTarget) < 0)
                    unsupported.Add(subTarget.Substring(subTarget.LastIndexOf('.') + 1));
            }
            if (unsupported.Count > 0)
            {
                reason = "ShaderGraph uses a URP SubTarget whose Radial lighting contract is not verified (" +
                    string.Join(", ", unsupported) + ")";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        internal static bool TryValidateDecalProjectorGraph(string text, out string reason)
        {
            try
            {
                List<JsonObject> objects = ParseObjects(text ?? string.Empty);
                ValidateDecalAlphaContract(objects, "generated Decal Graph", requireInjection: true);
                if (CountRadialPropertyDeclarations(objects) != CURRENT_PROPERTIES.Length)
                {
                    reason = "generated Decal Graph does not declare the Radial per-object properties.";
                    return false;
                }
                reason = string.Empty;
                return true;
            }
            catch (InvalidDataException exception)
            {
                reason = exception.Message;
                return false;
            }
        }

        private static DecalAlphaContract ValidateDecalAlphaContract(
            List<JsonObject> objects, string path, bool requireInjection)
        {
            void Require(bool condition, string reason)
            {
                if (!condition) throw new InvalidDataException($"Decal ShaderGraph {reason}: {path}");
            }

            Require(objects.Count > 0 && HasFieldValue(objects[0].json,
                "m_Type", "UnityEditor.ShaderGraph.GraphData"), "has no supported GraphData root");
            var byId = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonObject item in objects)
            {
                string id = ReadStringField(item.json, "m_ObjectId");
                Require(!string.IsNullOrEmpty(id) && !byId.ContainsKey(id), "has missing or duplicate object IDs");
                byId.Add(id, item.json);
            }
            string root = objects[0].json;
            Require(Regex.IsMatch(root, "\"m_Edges\"\\s*:\\s*\\["), "has no supported edge array");
            string Resolve(string id, string reason)
            {
                Require(!string.IsNullOrEmpty(id) && byId.ContainsKey(id), reason);
                return byId[id];
            }

            List<string> targets = GetArrayObjects(root, "m_ActiveTargets");
            bool crossPipelineSource = !requireInjection && targets.Count == 2;
            Require(targets.Count == 1 || crossPipelineSource, "requires exactly one active URP Decal target");
            string targetId = ReadStringField(targets[0], "m_Id");
            if (crossPipelineSource)
            {
                targetId = null;
                bool hasHdrpDecal = false;
                foreach (string reference in targets)
                {
                    string id = ReadStringField(reference, "m_Id");
                    string active = Resolve(id, "has an invalid active target");
                    if (HasFieldValue(active, "m_Type", "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget"))
                    {
                        Require(targetId == null, "has duplicate URP targets");
                        targetId = id;
                        continue;
                    }
                    Require(!hasHdrpDecal && HasFieldValue(active, "m_Type",
                        "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDTarget"), "has an unsupported companion target");
                    string hdSub = Resolve(ReadNestedId(active, "m_ActiveSubTarget"), "has an invalid HDRP subtarget");
                    Require(HasFieldValue(hdSub, "m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.DecalSubTarget"),
                        "HDRP companion is not Decal");
                    hasHdrpDecal = true;
                }
                Require(targetId != null && hasHdrpDecal, "requires one URP and one HDRP Decal target");
            }
            string target = Resolve(targetId, "has an invalid active target");
            Require(HasFieldValue(target, "m_Type", "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget"), "active target is not URP");
            string subTarget = Resolve(ReadNestedId(target, "m_ActiveSubTarget"), "has an invalid active subtarget");
            Require(HasFieldValue(subTarget, "m_Type", "UnityEditor.Rendering.Universal.ShaderGraph.UniversalDecalSubTarget"), "active subtarget is not URP Decal");
            DecalFragmentPort port = SelectDecalFragmentPort(ReadObjectField(subTarget, "m_DecalData"), path);
            string label = port.Label;

            var blocks = new List<string>();
            var functions = new List<string>();
            foreach (JsonObject item in objects)
            {
                if (HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.BlockNode") &&
                    HasFieldValue(item.json, "m_SerializedDescriptor", port.Descriptor)) blocks.Add(item.json);
                if (HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.CustomFunctionNode") &&
                    (HasFieldValue(item.json, "m_FunctionName", PRESERVE_DECAL_ALPHA_FUNCTION_NAME) ||
                     HasFieldValue(item.json, "m_FunctionName", PRESERVE_DECAL_NORMAL_FUNCTION_NAME))) functions.Add(item.json);
            }
            Require(blocks.Count == 1, "requires exactly one " + port.Descriptor + " block");
            Require(functions.Count <= 1, "contains duplicate Radial decal functions");
            string block = blocks[0];
            string blockId = ReadStringField(block, "m_ObjectId");
            Require(CountIdReferences(root, "m_Nodes", blockId) == 1, label + " is not uniquely registered");
            Require(CountIdReferences(ReadObjectField(root, "m_FragmentContext"), "m_Blocks", blockId) == 1, label + " is not in the fragment context");
            List<string> blockSlots = GetArrayObjects(block, "m_Slots");
            Require(blockSlots.Count == 1, label + " slot shape is unsupported");
            string blockSlot = Resolve(ReadStringField(blockSlots[0], "m_Id"), label + " slot is missing");
            Require(IsDecalValueSlot(blockSlot, 0, port.IsNormal), label + " slot is not a fragment input of the required type");
            int slotNumber = ReadSlotNumber(blockSlot);
            Require(slotNumber >= 0, label + " slot number is invalid");
            float scalarValue = 0;
            Vector3 normalValue = default;
            Require(port.IsNormal ? TryReadFiniteDecalNormal(blockSlot, out normalValue) : TryReadFiniteSlotValue(blockSlot, out scalarValue), label + " slot value is not finite or is missing");

            string functionId = functions.Count == 1 ? ReadStringField(functions[0], "m_ObjectId") : null;
            if (functions.Count == 1)
            {
                string function = functions[0];
                Require(CountIdReferences(root, "m_Nodes", functionId) == 1, "Radial decal function is not uniquely registered");
                Require(IsFunction(function, port.FunctionName) && HasNumericFieldValue(function, "m_SourceType", 0), "Radial decal function source is unsupported");
                List<string> slots = GetArrayObjects(function, "m_Slots");
                Require(slots.Count == 2, "Radial decal function slot shape is unsupported");
                string input = Resolve(ReadStringField(slots[0], "m_Id"), "Radial decal input slot is missing");
                string output = Resolve(ReadStringField(slots[1], "m_Id"), "Radial decal output slot is missing");
                bool finiteInput = port.IsNormal ? TryReadFiniteDecalNormal(input, out _) : TryReadFiniteSlotValue(input, out _);
                Require(IsDecalValueSlot(input, 0, port.IsNormal) && ReadSlotNumber(input) == 0 &&
                    HasFieldValue(input, "m_ShaderOutputName", port.InputName) && finiteInput, "Radial decal input slot is unsupported");
                Require(!port.IsNormal || DecalNormalBindingMatches(blockSlot, input), "Radial decal input changed the original normal binding");
                Require(IsDecalValueSlot(output, 1, port.IsNormal) && ReadSlotNumber(output) == 1 &&
                    HasFieldValue(output, "m_ShaderOutputName", "Out"), "Radial decal output slot is unsupported");
                Require(CountInputEdges(root, blockId, slotNumber) == 1 &&
                    TryGetInputSource(root, blockId, slotNumber, out string sourceId, out int sourceSlot) &&
                    sourceId == functionId && sourceSlot == 1, "Radial decal function does not connect to " + label);
                foreach (string edge in GetArrayObjects(root, "m_Edges"))
                {
                    if (GetEdgeNodeId(edge, "m_OutputSlot") == functionId)
                        Require(GetEdgeSlotId(edge, "m_OutputSlot") == 1 && GetEdgeNodeId(edge, "m_InputSlot") == blockId &&
                            GetEdgeSlotId(edge, "m_InputSlot") == slotNumber, "Radial decal function has unsupported output connections");
                }
                ValidateSource(functionId, 0, "Radial decal input");
            }
            else Require(!requireInjection, "has no connected Radial decal function");
            ValidateSource(blockId, slotNumber, label);
            return new DecalAlphaContract { BlockId = blockId, SlotNumber = slotNumber,
                Value = scalarValue, NormalSlotJson = blockSlot, Port = port, FunctionId = functionId,
                UrpTargetIdToKeep = crossPipelineSource ? targetId : null };

            void ValidateSource(string nodeId, int inputNumber, string inputLabel)
            {
                int count = 0;
                foreach (string edge in GetArrayObjects(root, "m_Edges"))
                {
                    if (GetEdgeNodeId(edge, "m_InputSlot") != nodeId) continue;
                    Require(++count == 1 && GetEdgeSlotId(edge, "m_InputSlot") == inputNumber, inputLabel + " has multiple or unsupported input edges");
                    string sourceId = GetEdgeNodeId(edge, "m_OutputSlot");
                    string source = Resolve(sourceId, inputLabel + " source node is missing");
                    Require(sourceId != nodeId && sourceId != blockId && CountIdReferences(root, "m_Nodes", sourceId) == 1,
                        inputLabel + " source node is invalid or not registered");
                    bool found = false;
                    foreach (string reference in GetArrayObjects(source, "m_Slots"))
                    {
                        string slot = Resolve(ReadStringField(reference, "m_Id"), inputLabel + " source slot is missing");
                        if (ReadSlotNumber(slot) != GetEdgeSlotId(edge, "m_OutputSlot")) continue;
                        Require(!found && HasNumericFieldValue(slot, "m_SlotType", 1), inputLabel + " source slot is not a unique output");
                        found = true;
                    }
                    Require(found, inputLabel + " source output is missing");
                }
            }
        }

        private static bool IsDecalScalarSlot(string json, int slotType) =>
            HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.Vector1MaterialSlot") &&
            HasNumericFieldValue(json, "m_SlotType", slotType) &&
            (HasNumericFieldValue(json, "m_StageCapability", 2) || HasNumericFieldValue(json, "m_StageCapability", 3));

        private static int ReadSlotNumber(string json)
        {
            Match match = Regex.Match(json, "\"m_Id\"\\s*:\\s*(-?\\d+)(?:\\s*[,}])");
            return match.Success && int.TryParse(match.Groups[1].Value, out int value) ? value : -1;
        }

        private static bool TryReadFiniteSlotValue(string json, out float value)
        {
            Match match = Regex.Match(json,
                "\"m_Value\"\\s*:\\s*(-?(?:\\d+(?:\\.\\d*)?|\\.\\d+)(?:[eE][+-]?\\d+)?)(?:\\s*[,}])");
            value = 0.0f;
            return match.Success && float.TryParse(match.Groups[1].Value,
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out value) && float.IsFinite(value);
        }

        private static int CountIdReferences(string json, string array, string id)
        {
            int count = 0;
            foreach (string reference in GetArrayObjects(json, array))
                if (HasFieldValue(reference, "m_Id", id)) count++;
            return count;
        }

        private static string ReadObjectField(string json, string field)
        {
            Match match = Regex.Match(json, "\"" + Regex.Escape(field) + "\"\\s*:\\s*\\{");
            if (!match.Success) return string.Empty;
            List<JsonObject> values = ParseObjects(json.Substring(match.Index + match.Length - 1));
            return values.Count > 0 ? values[0].json : string.Empty;
        }

        /// <summary>
        /// 旧注入を更新するとき、CFNのPositionOSへ接続されていたユーザー所有の出力を保存します。
        /// 注入器自身が作ったObject Positionノードは再生成できるため保存対象外です。
        /// </summary>
        private static void CaptureOwnedPositionSource(
            List<JsonObject> objects,
            string rootJson,
            out bool hasPositionSource,
            out string sourceNode,
            out int sourceSlot)
        {
            hasPositionSource = false;
            sourceNode = null;
            sourceSlot = 0;

            string functionNode = FindOwnedFunctionId(objects);
            if (string.IsNullOrEmpty(functionNode) ||
                !TryGetInputSource(
                    rootJson,
                    functionNode,
                    inputSlot: 0,
                    out string candidateNode,
                    out int candidateSlot))
            {
                return;
            }

            for (int i = 0; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (!HasFieldValue(json, "m_ObjectId", candidateNode)) continue;
                if (HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.PositionNode") &&
                    NodeOutputsOnlyToNode(rootJson, candidateNode, functionNode))
                {
                    return;
                }

                break;
            }

            hasPositionSource = true;
            sourceNode = candidateNode;
            sourceSlot = candidateSlot;
        }

        private static string FindOwnedFunctionId(List<JsonObject> objects)
        {
            // Position入力の正本は投影Warp CFNだけです。Logical視線／Emission CFNを
            // 誤って元Positionの代わりに捕まえると、再注入で座標接続が破壊されます。
            for (int i = 0; i < objects.Count; i++)
            {
                if (IsCurrentFunction(objects[i].json))
                    return ReadStringField(objects[i].json, "m_ObjectId");
            }

            return null;
        }
        // ── ID セット ─────────────────────────────────────────

        private class Ids
        {
            public readonly string[] propertyIds;
            public readonly string[] connectedPropSlots;
            public readonly string[] connectedPropNodes;
            public readonly string posNode;
            public readonly string cfnNode;
            public readonly string[] logicalViewCfnSlots;
            public readonly string logicalViewCfnNode;
            public readonly string logicalViewBlock;
            public readonly string logicalViewBlockSlot;
            public readonly string logicalViewInterpolatorNode;
            public readonly string logicalViewInterpolatorSlot;
            public readonly string[] preserveEmissionCfnSlots;
            public readonly string preserveEmissionCfnNode;

            internal Ids(StableIds stableIds)
            {
                propertyIds = Build(stableIds, "property", CURRENT_PROPERTIES.Length);
                connectedPropSlots =
                    Build(stableIds, "connected-property-slot", CONNECTED_PROPERTY_INDICES.Length);
                connectedPropNodes =
                    Build(stableIds, "connected-property-node", CONNECTED_PROPERTY_INDICES.Length);
                posNode = stableIds.For("position-node");
                cfnNode = stableIds.For("function-node");
                logicalViewCfnSlots = Build(stableIds, "logical-view-function-slot", 2);
                logicalViewCfnNode = stableIds.For("logical-view-function-node");
                logicalViewBlock = stableIds.For("logical-view-block");
                logicalViewBlockSlot = stableIds.For("logical-view-block-slot");
                logicalViewInterpolatorNode = stableIds.For("logical-view-interpolator-node");
                logicalViewInterpolatorSlot = stableIds.For("logical-view-interpolator-slot");
                preserveEmissionCfnSlots = Build(stableIds, "preserve-emission-function-slot", 3);
                preserveEmissionCfnNode = stableIds.For("preserve-emission-function-node");
            }

            private static string[] Build(StableIds stableIds, string role, int count)
            {
                var ids = new string[count];
                for (int i = 0; i < count; i++) ids[i] = stableIds.For(role + "-" + i);
                return ids;
            }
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

        private static string FindBlockNodeId(
            List<JsonObject> objects,
            string descriptor)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (!HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.BlockNode") ||
                    !HasFieldValue(json, "m_SerializedDescriptor", descriptor))
                {
                    continue;
                }

                return ReadStringField(json, "m_ObjectId");
            }

            return null;
        }

        // ── プロパティオブジェクト ────────────────────────────

        private static string BuildFloatProperty(PropertyDefinition property, string objectId)
        {
            string guid = StableSerializedGuid(objectId);
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty\",\"m_ObjectId\":\"{objectId}\",\"m_Guid\":{{\"m_GuidSerialized\":\"{guid}\"}},\"promotedFromAssetID\":\"\",\"promotedFromCategoryName\":\"\",\"promotedOrdering\":-1,\"m_Name\":\"{property.Name}\",\"m_DefaultRefNameVersion\":1,\"m_RefNameGeneratedByDisplayName\":\"{property.Name}\",\"m_DefaultReferenceName\":\"{property.ReferenceName}\",\"m_OverrideReferenceName\":\"\",\"m_GeneratePropertyBlock\":true,\"m_UseCustomSlotLabel\":false,\"m_CustomSlotLabel\":\"\",\"m_DismissedVersion\":0,\"m_Precision\":0,\"overrideHLSLDeclaration\":false,\"hlslDeclarationOverride\":0,\"hideConnector\":false,\"m_Hidden\":false,\"m_PerRendererData\":false,\"m_customAttributes\":[],\"m_Value\":{property.DefaultValue},\"m_FloatType\":0,\"m_LiteralFloatMode\":false,\"m_RangeValues\":{{\"x\":0.0,\"y\":1.0}},\"m_SliderType\":0,\"m_SliderPower\":3.0,\"m_EnumType\":0,\"m_CSharpEnumString\":\"\",\"m_EnumNames\":[\"Default\"],\"m_EnumValues\":[0]}}";
        }

        private static string BuildVector4Property(PropertyDefinition property, string objectId)
        {
            string guid = StableSerializedGuid(objectId);
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty\",\"m_ObjectId\":\"{objectId}\",\"m_Guid\":{{\"m_GuidSerialized\":\"{guid}\"}},\"promotedFromAssetID\":\"\",\"promotedFromCategoryName\":\"\",\"promotedOrdering\":-1,\"m_Name\":\"{property.Name}\",\"m_DefaultRefNameVersion\":1,\"m_RefNameGeneratedByDisplayName\":\"{property.Name}\",\"m_DefaultReferenceName\":\"{property.ReferenceName}\",\"m_OverrideReferenceName\":\"\",\"m_GeneratePropertyBlock\":true,\"m_UseCustomSlotLabel\":false,\"m_CustomSlotLabel\":\"\",\"m_DismissedVersion\":0,\"m_Precision\":0,\"overrideHLSLDeclaration\":false,\"hlslDeclarationOverride\":0,\"hideConnector\":false,\"m_Hidden\":false,\"m_PerRendererData\":false,\"m_customAttributes\":[],\"m_Value\":{property.DefaultValue},\"m_DefaultValue\":{property.DefaultValue}}}";
        }

        // ── スロット ──────────────────────────────────────────

        private static string BuildVector1OutputSlot(string id)
            => BuildVector1OutputSlot(id, 0, "Out", stageCapability: 3);

        private static string BuildVector1OutputSlot(
            string id,
            int slotId,
            string name,
            int stageCapability)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector1MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":{stageCapability},\"m_CustomBinding\":\"\",\"m_Value\":0.0,\"m_DefaultValue\":0.0,\"m_Labels\":[],\"m_LiteralMode\":false}}";

        private static string BuildVector3OutputSlot(
            string id,
            int slotId = 0,
            string name = "Out",
            int stageCapability = 3)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector3MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":{stageCapability},\"m_CustomBinding\":\"\",\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":0}}";

        private static string BuildVector3BlockInputSlot(string id, string name)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector3MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":0,\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":1,\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[]}}";

        private static string BuildVector3InputSlot(string id, int slotId, string name)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector3MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":3,\"m_CustomBinding\":\"\",\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":0}}";

        private static string BuildFloatInputSlot(string id, int slotId, string name)
            => BuildFloatInputSlot(id, slotId, name, 0.0f, stageCapability: 3);

        private static string BuildFloatInputSlot(
            string id,
            int slotId,
            string name,
            float defaultValue,
            int stageCapability)
        {
            string value = defaultValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            return $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector1MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":{stageCapability},\"m_CustomBinding\":\"\",\"m_Value\":{value},\"m_DefaultValue\":{value},\"m_Labels\":[],\"m_LiteralMode\":false}}";
        }

        private static string BuildVector4OutputSlot(string id)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector4MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":0,\"m_DisplayName\":\"Out\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_ShaderOutputName\":\"Out\",\"m_StageCapability\":3,\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}},\"m_Labels\":[]}}";

        private static string BuildVector4InputSlot(string id, int slotId, string name)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.Vector4MaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":{slotId},\"m_DisplayName\":\"{name}\",\"m_SlotType\":0,\"m_Hidden\":false,\"m_ShaderOutputName\":\"{name}\",\"m_StageCapability\":3,\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":0.0}},\"m_Labels\":[]}}";

        // Screen Position（Default: 画面の UV を xy に持つ）。
        private static string BuildScreenPositionNode(string nodeId, string slotId)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.ScreenPositionNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"Screen Position\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-700.0,\"y\":200.0,\"width\":145.0,\"height\":129.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[],\"m_Precision\":0,\"m_PreviewExpanded\":false,\"m_DismissedVersion\":0,\"m_PreviewMode\":0,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_ScreenSpaceType\":0}}";

        private static string BuildPositionOutputSlot(string id)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.PositionMaterialSlot\",\"m_ObjectId\":\"{id}\",\"m_Id\":0,\"m_DisplayName\":\"Position\",\"m_SlotType\":1,\"m_Hidden\":false,\"m_HideConnector\":false,\"m_ShaderOutputName\":\"Position\",\"m_StageCapability\":2,\"m_Value\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_DefaultValue\":{{\"x\":0.0,\"y\":0.0,\"z\":0.0}},\"m_Labels\":[],\"m_Space\":0}}";

        private static string BuildPositionBlock(string nodeId, string slotId)
            => BuildCustomInterpolatorBlock(nodeId, slotId)
                .Replace("VertexDescription.CustomInterpolator",
                    "VertexDescription.Position")
                .Replace("VertexDescription." + LOGICAL_VIEW_BLOCK_NAME + "#3",
                    "VertexDescription.Position");

        private static string BuildPositionBlockSlot(string id)
            => BuildVector3BlockInputSlot(id, "Position")
                .Replace("Vector3MaterialSlot", "PositionMaterialSlot");

        // ── ノード ────────────────────────────────────────────

        private static string BuildPropertyNode(string nodeId, string propId, string slotId)
            => $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.PropertyNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"Property\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-1600.0,\"y\":-600.0,\"width\":200.0,\"height\":34.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[],\"m_Precision\":0,\"m_PreviewExpanded\":true,\"m_DismissedVersion\":0,\"m_PreviewMode\":2,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_Property\":{{\"m_Id\":\"{propId}\"}}}}";

        private static string BuildPositionNode(string nodeId, string slotId)
            => $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.PositionNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"Position\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-800.0,\"y\":-200.0,\"width\":200.0,\"height\":314.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[\"location\"],\"m_Precision\":1,\"m_PreviewExpanded\":true,\"m_DismissedVersion\":0,\"m_PreviewMode\":2,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_Space\":0,\"m_PositionSource\":0}}";
        private static string BuildCFNNode(
            string nodeId,
            string functionName,
            string[] slotIds)
        {
            string slots = string.Join(", ", System.Array.ConvertAll(
                slotIds,
                s => $"{{\"m_Id\":\"{s}\"}}"));
            return $"{{\"m_SGVersion\":1,\"m_Type\":\"UnityEditor.ShaderGraph.CustomFunctionNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"{functionName} (Custom Function)\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-400.0,\"y\":-200.0,\"width\":269.0,\"height\":238.0}}}},\"m_Slots\":[{slots}],\"synonyms\":[\"code\",\"HLSL\"],\"m_Precision\":1,\"m_PreviewExpanded\":false,\"m_DismissedVersion\":0,\"m_PreviewMode\":0,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_SourceType\":0,\"m_FunctionName\":\"{functionName}\",\"m_FunctionSource\":\"{WARP_NODE_GUID}\",\"m_FunctionSourceUsePragmas\":true,\"m_FunctionBody\":\"Enter function body here...\"}}";
        }

        private static string BuildCustomInterpolatorBlock(string nodeId, string slotId)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.BlockNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"VertexDescription.CustomInterpolator\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":0.0,\"y\":0.0,\"width\":0.0,\"height\":0.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[],\"m_Precision\":0,\"m_PreviewExpanded\":true,\"m_DismissedVersion\":0,\"m_PreviewMode\":0,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"m_SerializedDescriptor\":\"VertexDescription.{LOGICAL_VIEW_BLOCK_NAME}#3\"}}";

        private static string BuildCustomInterpolatorNode(string nodeId, string slotId)
            => $"{{\"m_SGVersion\":0,\"m_Type\":\"UnityEditor.ShaderGraph.CustomInterpolatorNode\",\"m_ObjectId\":\"{nodeId}\",\"m_Group\":{{\"m_Id\":\"\"}},\"m_Name\":\"{LOGICAL_VIEW_BLOCK_NAME} (Custom Interpolator)\",\"m_DrawState\":{{\"m_Expanded\":true,\"m_Position\":{{\"serializedVersion\":\"2\",\"x\":-200.0,\"y\":-200.0,\"width\":207.0,\"height\":94.0}}}},\"m_Slots\":[{{\"m_Id\":\"{slotId}\"}}],\"synonyms\":[],\"m_Precision\":0,\"m_PreviewExpanded\":false,\"m_DismissedVersion\":0,\"m_PreviewMode\":0,\"m_CustomColors\":{{\"m_SerializableColors\":[]}},\"customBlockNodeName\":\"{LOGICAL_VIEW_BLOCK_NAME}\",\"serializedType\":3}}";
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

        private static string InjectContextBlockRef(string rootJson, string contextName, string objectId)
        {
            if (string.IsNullOrEmpty(rootJson) || string.IsNullOrEmpty(contextName) || string.IsNullOrEmpty(objectId))
                return rootJson;

            int contextKey = rootJson.IndexOf("\"" + contextName + "\"", StringComparison.Ordinal);
            if (contextKey < 0) return rootJson;
            int contextOpen = rootJson.IndexOf('{', contextKey);
            if (contextOpen < 0) return rootJson;
            int blocksKey = rootJson.IndexOf("\"m_Blocks\"", contextOpen, StringComparison.Ordinal);
            if (blocksKey < 0) return rootJson;
            int open = rootJson.IndexOf('[', blocksKey);
            if (open < 0) return rootJson;
            int close = FindMatchingArrayEnd(rootJson, open);
            if (close < 0) return rootJson;

            foreach (string entry in ParseArrayObjects(rootJson.Substring(open + 1, close - open - 1)))
            {
                if (string.Equals(ReadStringField(entry, "m_Id"), objectId, StringComparison.Ordinal))
                    return rootJson;
            }

            string contents = rootJson.Substring(open + 1, close - open - 1);
            bool hasExisting = contents.Trim().Length > 0;
            string insertion = hasExisting
                ? ",\n                {\"m_Id\":\"" + objectId + "\"}\n            "
                : "\n                {\"m_Id\":\"" + objectId + "\"}\n            ";
            return rootJson.Insert(close, insertion);
        }

        private static string FilterContextBlockRefs(
            string rootJson,
            string contextName,
            Func<string, bool> keep)
        {
            if (string.IsNullOrEmpty(rootJson) || string.IsNullOrEmpty(contextName) || keep == null)
                return rootJson;

            int contextKey = rootJson.IndexOf("\"" + contextName + "\"", StringComparison.Ordinal);
            if (contextKey < 0) return rootJson;
            int contextOpen = rootJson.IndexOf('{', contextKey);
            if (contextOpen < 0) return rootJson;
            int blocksKey = rootJson.IndexOf("\"m_Blocks\"", contextOpen, StringComparison.Ordinal);
            if (blocksKey < 0) return rootJson;
            int open = rootJson.IndexOf('[', blocksKey);
            if (open < 0) return rootJson;
            int close = FindMatchingArrayEnd(rootJson, open);
            if (close < 0) return rootJson;

            var kept = new List<string>();
            foreach (string entry in ParseArrayObjects(rootJson.Substring(open + 1, close - open - 1)))
                if (keep(entry)) kept.Add(entry);
            string replacement = kept.Count == 0
                ? string.Empty
                : "\n                " + string.Join(",\n                ", kept) + "\n            ";
            return rootJson.Substring(0, open + 1) + replacement + rootJson.Substring(close);
        }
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

        private static int CountInputEdges(string rootJson, string inputNodeId, int inputSlot)
        {
            int count = 0;
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
            {
                if (string.Equals(GetEdgeNodeId(edge, "m_InputSlot"), inputNodeId, StringComparison.Ordinal) &&
                    GetEdgeSlotId(edge, "m_InputSlot") == inputSlot)
                {
                    count++;
                }
            }
            return count;
        }

        private static string RemoveInputEdges(string rootJson, string inputNodeId, int inputSlot)
        {
            return FilterRootArray(rootJson, "m_Edges", edge =>
                !string.Equals(GetEdgeNodeId(edge, "m_InputSlot"), inputNodeId, StringComparison.Ordinal) ||
                GetEdgeSlotId(edge, "m_InputSlot") != inputSlot);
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

        private static bool IsCurrentSchema(List<JsonObject> objects)
        {
            int currentFunctionCount = 0;
            int logicalViewFunctionCount = 0;
            int preserveEmissionFunctionCount = 0;
            int logicalViewBlockCount = 0;
            int logicalViewInterpolatorCount = 0;
            var present = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (IsCurrentFunction(json)) currentFunctionCount++;
                if (IsCurrentViewFunction(json)) logicalViewFunctionCount++;
                if (IsCurrentPreserveEmissionFunction(json)) preserveEmissionFunctionCount++;
                if (IsOwnedCustomBlock(json)) logicalViewBlockCount++;
                if (IsOwnedCustomInterpolatorNode(json)) logicalViewInterpolatorCount++;
                string referenceName = ReadStringField(json, "m_DefaultReferenceName");
                if (!string.IsNullOrEmpty(referenceName)) present.Add(referenceName);
            }

            if (currentFunctionCount != 1 ||
                present.Contains("_RadialGlobal_RadialScale") ||
                present.Contains("_RadialGlobal_LinearRadius")) return false;
            for (int i = 0; i < CURRENT_PROPERTIES.Length; i++)
                if (!present.Contains(CURRENT_PROPERTIES[i].ReferenceName)) return false;

            // Lit GraphはEmissionを必ず持つため、Logical視線のCI経路も完全な形で要求します。
            // Unlit Graphはこのブロックを持たないので、投影注入だけで現行schemaとみなします。
            bool hasEmissionBlock = !string.IsNullOrEmpty(
                FindBlockNodeId(objects, "SurfaceDescription.Emission"));
            if (!hasEmissionBlock) return true;
            return logicalViewFunctionCount == 1 &&
                preserveEmissionFunctionCount == 1 &&
                logicalViewBlockCount == 1 &&
                logicalViewInterpolatorCount == 1;
        }

        private static bool HasOwnedInjection(List<JsonObject> objects)
        {
            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                if (IsOwnedFunction(json) || IsOwnedCustomBlock(json) ||
                    IsOwnedCustomInterpolatorNode(json)) return true;
                if (IsOwnedReference(ReadStringField(json, "m_DefaultReferenceName"))) return true;
            }
            return false;
        }

        private static bool IsFunction(string json, string functionName)
        {
            return HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.CustomFunctionNode") &&
                HasFieldValue(json, "m_FunctionName", functionName) &&
                HasFieldValue(json, "m_FunctionSource", WARP_NODE_GUID);
        }

        private static bool IsCurrentFunction(string json)
        {
            return IsFunction(json, FUNCTION_NAME);
        }

        private static bool IsCurrentViewFunction(string json)
        {
            return IsFunction(json, LOGICAL_VIEW_FUNCTION_NAME);
        }

        private static bool IsCurrentPreserveEmissionFunction(string json)
        {
            return IsFunction(json, PRESERVE_EMISSION_FUNCTION_NAME);
        }

        private static bool IsOwnedFunction(string json)
        {
            return IsCurrentFunction(json) ||
                IsCurrentViewFunction(json) ||
                IsCurrentPreserveEmissionFunction(json);
        }

        private static bool IsOwnedCustomBlock(string json)
        {
            return HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.BlockNode") &&
                HasFieldValue(json, "m_SerializedDescriptor",
                    "VertexDescription." + LOGICAL_VIEW_BLOCK_NAME + "#3");
        }

        private static bool IsOwnedCustomInterpolatorNode(string json)
        {
            return HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.CustomInterpolatorNode") &&
                HasFieldValue(json, "customBlockNodeName", LOGICAL_VIEW_BLOCK_NAME) &&
                HasNumericFieldValue(json, "serializedType", 3);
        }

        private static bool HasRetiredProperties(List<JsonObject> objects)
        {
            return objects.Exists(item => IsRetiredProperty(
                ReadStringField(item.json, "m_DefaultReferenceName")));
        }

        // Decal / Fullscreen へ付けた旧プロパティは宣言だけで、ノードには接続しません。
        private static bool StripRetiredPropertyDeclarations(List<JsonObject> objects, ref string rootJson)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonObject item in objects)
            {
                if (!IsRetiredProperty(ReadStringField(item.json, "m_DefaultReferenceName"))) continue;
                string id = ReadStringField(item.json, "m_ObjectId");
                if (!string.IsNullOrEmpty(id)) ids.Add(id);
            }
            if (ids.Count == 0) return false;
            foreach (JsonObject item in objects)
            {
                if (HasFieldValue(item.json, "m_Type", "UnityEditor.ShaderGraph.PropertyNode") &&
                    ids.Contains(ReadNestedId(item.json, "m_Property")))
                    throw new InvalidDataException("A retired Radial graph property is connected to a user node.");
            }
            rootJson = FilterRootArray(rootJson, "m_Properties", entry =>
                !ids.Contains(ReadStringField(entry, "m_Id")));
            objects.RemoveAll(item => ids.Contains(ReadStringField(item.json, "m_ObjectId")));
            return true;
        }

        private static bool IsRetiredProperty(string referenceName) =>
            referenceName == "_RadialGlobal_RadialScale" || referenceName == "_RadialGlobal_LinearRadius";

        private static bool IsOwnedReference(string referenceName)
        {
            if (string.IsNullOrEmpty(referenceName)) return false;
            if (IsRetiredProperty(referenceName)) return true;
            for (int i = 0; i < CURRENT_PROPERTIES.Length; i++)
                if (string.Equals(referenceName, CURRENT_PROPERTIES[i].ReferenceName, StringComparison.Ordinal)) return true;
            return false;
        }
        /// <summary>
        /// 注入器が所有するproperty、PropertyNode、CFN、そこだけに使われたPositionNodeを除去します。
        /// 名前が似ているだけのユーザーnodeは、rootのedge所有関係が確認できない限り残します。
        /// </summary>
        private static void StripOwnedInjection(List<JsonObject> objects, ref string rootJson)
        {
            var objectById = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            var removedObjects = new HashSet<string>(StringComparer.Ordinal);
            var removedNodes = new HashSet<string>(StringComparer.Ordinal);
            var ownedProperties = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 1; i < objects.Count; i++)
            {
                string id = ReadStringField(objects[i].json, "m_ObjectId");
                if (!string.IsNullOrEmpty(id)) objectById[id] = objects[i];
                if (IsOwnedReference(ReadStringField(objects[i].json, "m_DefaultReferenceName")))
                {
                    ownedProperties.Add(id);
                    removedObjects.Add(id);
                }
            }

            for (int i = 1; i < objects.Count; i++)
            {
                string json = objects[i].json;
                string id = ReadStringField(json, "m_ObjectId");
                if (string.IsNullOrEmpty(id)) continue;
                if (IsOwnedFunction(json) || IsOwnedCustomBlock(json) ||
                    IsOwnedCustomInterpolatorNode(json))
                {
                    CollectNode(id, json, removedObjects, removedNodes);
                    continue;
                }

                if (HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.PropertyNode") &&
                    ownedProperties.Contains(ReadNestedId(json, "m_Property")))
                {
                    CollectNode(id, json, removedObjects, removedNodes);
                }
            }

            // PositionOS用の自動PositionNodeだけを、全出力が削除対象CFNへ向く場合に限り除去します。
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
            {
                string inputNode = GetEdgeNodeId(edge, "m_InputSlot");
                if (!removedNodes.Contains(inputNode) || GetEdgeSlotId(edge, "m_InputSlot") != 0) continue;
                string outputNode = GetEdgeNodeId(edge, "m_OutputSlot");
                if (string.IsNullOrEmpty(outputNode) || !objectById.TryGetValue(outputNode, out JsonObject source)) continue;
                if (!HasFieldValue(source.json, "m_Type", "UnityEditor.ShaderGraph.PositionNode")) continue;
                if (NodeOutputsOnlyToRemovedNodes(rootJson, outputNode, removedNodes))
                    CollectNode(outputNode, source.json, removedObjects, removedNodes);
            }

            rootJson = FilterRootArray(rootJson, "m_Properties", entry => !removedObjects.Contains(ReadStringField(entry, "m_Id")));
            rootJson = FilterRootArray(rootJson, "m_Nodes", entry => !removedObjects.Contains(ReadStringField(entry, "m_Id")));
            rootJson = FilterRootArray(rootJson, "m_ChildObjectList", entry => !removedObjects.Contains(ReadStringField(entry, "m_Id")));
            rootJson = FilterRootArray(rootJson, "m_Edges", edge =>
                !removedNodes.Contains(GetEdgeNodeId(edge, "m_OutputSlot")) &&
                !removedNodes.Contains(GetEdgeNodeId(edge, "m_InputSlot")));
            rootJson = FilterContextBlockRefs(
                rootJson,
                "m_VertexContext",
                entry => !removedObjects.Contains(ReadStringField(entry, "m_Id")));

            objects.RemoveAll(o =>
            {
                string id = ReadStringField(o.json, "m_ObjectId");
                return !string.IsNullOrEmpty(id) && removedObjects.Contains(id);
            });
        }

        private static void CollectNode(
            string nodeId, string nodeJson, HashSet<string> removedObjects, HashSet<string> removedNodes)
        {
            removedObjects.Add(nodeId);
            removedNodes.Add(nodeId);
            foreach (string slot in GetArrayObjects(nodeJson, "m_Slots"))
            {
                string slotId = ReadStringField(slot, "m_Id");
                if (!string.IsNullOrEmpty(slotId)) removedObjects.Add(slotId);
            }
        }

        private static bool NodeOutputsOnlyToRemovedNodes(
            string rootJson, string nodeId, HashSet<string> removedNodes)
        {
            bool hasOutput = false;
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
            {
                if (!string.Equals(GetEdgeNodeId(edge, "m_OutputSlot"), nodeId, StringComparison.Ordinal)) continue;
                hasOutput = true;
                if (!removedNodes.Contains(GetEdgeNodeId(edge, "m_InputSlot"))) return false;
            }
            return hasOutput;
        }

        private static bool NodeOutputsOnlyToNode(
            string rootJson, string nodeId, string targetNodeId)
        {
            bool hasOutput = false;
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
            {
                if (!string.Equals(
                        GetEdgeNodeId(edge, "m_OutputSlot"),
                        nodeId,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                hasOutput = true;
                if (!string.Equals(
                        GetEdgeNodeId(edge, "m_InputSlot"),
                        targetNodeId,
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return hasOutput;
        }

        private static bool TryGetInputSource(
            string rootJson,
            string inputNodeId,
            int? inputSlot,
            out string sourceNodeId,
            out int sourceSlot)
        {
            sourceNodeId = null;
            sourceSlot = 0;
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
            {
                if (!string.Equals(
                        GetEdgeNodeId(edge, "m_InputSlot"),
                        inputNodeId,
                        StringComparison.Ordinal) ||
                    (inputSlot.HasValue &&
                     GetEdgeSlotId(edge, "m_InputSlot") != inputSlot.Value))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(sourceNodeId))
                {
                    // Shader Graph入力は単一接続です。壊れた複数接続を推測して変換しません。
                    sourceNodeId = null;
                    sourceSlot = 0;
                    return false;
                }

                sourceNodeId = GetEdgeNodeId(edge, "m_OutputSlot");
                sourceSlot = GetEdgeSlotId(edge, "m_OutputSlot");
            }

            return !string.IsNullOrEmpty(sourceNodeId) && sourceSlot >= 0;
        }

        private static bool HasFieldValue(string json, string field, string value)
        {
            string pattern = "\"" + Regex.Escape(field) +
                "\"\\s*:\\s*\"" + Regex.Escape(value) + "\"";
            return Regex.IsMatch(json, pattern, RegexOptions.CultureInvariant);
        }

        private static bool HasNumericFieldValue(string json, string field, int value)
        {
            string pattern = "\"" + Regex.Escape(field) +
                "\"\\s*:\\s*" + value.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "(?:\\s*[,}])";
            return Regex.IsMatch(json, pattern, RegexOptions.CultureInvariant);
        }
        private static string ReadStringField(string json, string field)
        {
            string pattern = "\"" + Regex.Escape(field) + "\"\\s*:\\s*\"([^\"]*)\"";
            Match match = Regex.Match(json, pattern, RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static List<string> GetArrayObjects(string json, string arrayName)
        {
            int keyIndex = json.IndexOf("\"" + arrayName + "\"", StringComparison.Ordinal);
            if (keyIndex < 0) return new List<string>();
            int open = json.IndexOf('[', keyIndex);
            if (open < 0) return new List<string>();
            int close = FindMatchingArrayEnd(json, open);
            if (close < 0) return new List<string>();
            return new List<string>(ParseArrayObjects(json.Substring(open + 1, close - open - 1)));
        }

        private static string FilterRootArray(string rootJson, string arrayName, Func<string, bool> keep)
        {
            int keyIndex = rootJson.IndexOf("\"" + arrayName + "\"", StringComparison.Ordinal);
            if (keyIndex < 0) return rootJson;
            int open = rootJson.IndexOf('[', keyIndex);
            if (open < 0) return rootJson;
            int close = FindMatchingArrayEnd(rootJson, open);
            if (close < 0) return rootJson;

            var kept = new List<string>();
            foreach (string entry in ParseArrayObjects(rootJson.Substring(open + 1, close - open - 1)))
                if (keep(entry)) kept.Add(entry);
            string replacement = kept.Count == 0 ? string.Empty : "\n" + string.Join(",\n", kept) + "\n";
            return rootJson.Substring(0, open + 1) + replacement + rootJson.Substring(close);
        }

        private static bool HasPositionInputEdges(string rootJson, string positionBlockId)
        {
            foreach (string edge in GetArrayObjects(rootJson, "m_Edges"))
                if (IsPositionInputEdge(edge, positionBlockId)) return true;
            return false;
        }

        private static string GetEdgeNodeId(string edge, string edgeEndName)
        {
            string pattern = "\"" + Regex.Escape(edgeEndName) +
                "\"\\s*:\\s*\\{.*?\"m_Node\"\\s*:\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"([^\"]*)\"";
            Match match = Regex.Match(edge, pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static int GetEdgeSlotId(string edge, string edgeEndName)
        {
            string pattern = "\"" + Regex.Escape(edgeEndName) +
                "\"\\s*:\\s*\\{.*?\"m_SlotId\"\\s*:\\s*(-?\\d+)";
            Match match = Regex.Match(edge, pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
            return match.Success && int.TryParse(match.Groups[1].Value, out int value) ? value : -1;
        }

        private static string ReadNestedId(string json, string fieldName)
        {
            string pattern = "\"" + Regex.Escape(fieldName) +
                "\"\\s*:\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"([^\"]*)\"";
            Match match = Regex.Match(json, pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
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

        private static byte[] BuildGraphBytes(
            string rootJson, List<JsonObject> objects, List<string> newObjects)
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

            return new UTF8Encoding(false).GetBytes(sb.ToString());
        }


    }
}
