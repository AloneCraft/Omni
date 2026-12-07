using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial へ変換した Shader Graph の視線（文書: DevelopmentDocs/RadialGenerator.md「Shader Graph の変換できる範囲」の View Direction）。
    /// 変換器は写しの中で、View Direction（Object・View・World）を論理視線の Custom Function に差し替え、視線の入力が未接続の
    /// Fresnel Effect・Reflection Probe・Sample Reflected Cubemap へ論理視線をつなぎます。直せない使い方（Tangent、View Vector、
    /// Parallax、Sub Graph の中）は警告し、利用者は「確認済み」の表で警告を止められます（Graph を変えると戻る）。
    /// </summary>
    [TestFixture]
    public sealed class GraphViewDirectionTests
    {
        private const string StarGraph = "Assets/Omni/Core/Verification/Shaders/GraphSamples/OmniGraphStar.shadergraph";
        private const string CosmicGraphs = "Assets/Omni/Demos/CosmicScale/Shaders/Graphs";

        // ── 判定（取り込み不要の JSON）──

        private static string Graph(string[] nodes, string edges = "")
        {
            var text = new StringBuilder();
            text.Append("{\"m_Type\":\"UnityEditor.ShaderGraph.GraphData\",\"m_Nodes\":[],\"m_Edges\":[").Append(edges).Append("]}\n");
            foreach (string node in nodes) text.Append(node).Append('\n');
            return text.ToString();
        }

        private static string Node(string type, string id, string extra = "") =>
            "{\"m_Type\":\"UnityEditor.ShaderGraph." + type + "\",\"m_ObjectId\":\"" + id + "\",\"m_Name\":\"" + type + "\"" + extra + "}";

        private static string Edge(string from, int fromSlot, string to, int toSlot) =>
            "{\"m_OutputSlot\":{\"m_Node\":{\"m_Id\":\"" + from + "\"},\"m_SlotId\":" + fromSlot +
            "},\"m_InputSlot\":{\"m_Node\":{\"m_Id\":\"" + to + "\"},\"m_SlotId\":" + toSlot + "}}";

        private static bool NoSubGraph(string guid, out string path, out string text)
        {
            path = null;
            text = null;
            return false;
        }

        /// <summary>View Direction は Object・View・World（Absolute World）なら直し、Tangent は警告します。m_Space が無ければ World です。</summary>
        [TestCase(",\"m_Space\":0", "View Direction (Object)")]
        [TestCase(",\"m_Space\":1", "View Direction (View)")]
        [TestCase(",\"m_Space\":2", "View Direction (World)")]
        [TestCase(",\"m_Space\":4", "View Direction (Absolute World)")]
        [TestCase("", "View Direction (World)")]
        public void ViewDirectionInRewritableSpace_IsFixed(string space, string expected)
        {
            GraphViewDirectionReport report = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { Node("ViewDirectionNode", "v", space) }), NoSubGraph);
            Assert.That(report.Fixed, Is.EqualTo(new[] { expected }));
            Assert.That(report.Hazards, Is.Empty);
        }

        [Test]
        public void TangentViewDirection_IsWarned()
        {
            GraphViewDirectionReport report = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { Node("ViewDirectionNode", "v", ",\"m_Space\":3") }), NoSubGraph);
            Assert.That(report.Fixed, Is.Empty);
            Assert.That(report.Hazards.Count, Is.EqualTo(1));
            Assert.That(report.Hazards[0].Kind, Is.EqualTo(GraphViewHazardKind.TangentViewDirection));
        }

        /// <summary>視線の入力が未接続なら直し（論理視線をつなぐ）、接続済みなら何もしません（つながる先の側で直る）。</summary>
        [TestCase("FresnelNode", 1, "Fresnel Effect")]
        [TestCase("ReflectionProbeNode", 0, "Reflection Probe")]
        [TestCase("SampleCubemapNode", 2, "Sample Reflected Cubemap")]
        public void UnconnectedViewInput_IsFixedAndConnectedIsLeftAlone(string type, int slot, string expected)
        {
            GraphViewDirectionReport open = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { Node(type, "n") }), NoSubGraph);
            Assert.That(open.Fixed, Is.EqualTo(new[] { expected }));

            GraphViewDirectionReport connected = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { Node(type, "n"), Node("Vector3Node", "c") }, Edge("c", 0, "n", slot)), NoSubGraph);
            Assert.That(connected.Fixed, Is.Empty);
            Assert.That(connected.Hazards, Is.Empty);
        }

        [TestCase("ViewVectorNode", "ViewVector")]
        [TestCase("ParallaxMappingNode", "Parallax")]
        [TestCase("ParallaxOcclusionMappingNode", "Parallax")]
        public void NodesThatCannotBeRewritten_AreWarned(string type, string kindName)
        {
            var kind = (GraphViewHazardKind)System.Enum.Parse(typeof(GraphViewHazardKind), kindName);
            GraphViewDirectionReport report = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { Node(type, "n") }), NoSubGraph);
            Assert.That(report.Hazards.Count, Is.EqualTo(1));
            Assert.That(report.Hazards[0].Kind, Is.EqualTo(kind));
        }

        /// <summary>Sub Graph の中の視線（入れ子を含む）は、変換器が Sub Graph を写さないので、どの空間でも警告します。</summary>
        [Test]
        public void ViewInsideSubGraph_IsWarnedWithItsPathIncludingNested()
        {
            const string outerGuid = "0123456789abcdef0123456789abcdef";
            const string innerGuid = "fedcba9876543210fedcba9876543210";
            string SubGraphNode(string guid) => Node("SubGraphNode", "s" + guid.Substring(0, 4),
                ",\"m_SerializedSubGraph\":\"{\\n    \\\"subGraph\\\": {\\n        \\\"fileID\\\": -5475051401550479605,\\n        \\\"guid\\\": \\\"" +
                guid + "\\\",\\n        \\\"type\\\": 3\\n    }\\n}\"");
            var subGraphs = new Dictionary<string, (string Path, string Text)>
            {
                [outerGuid] = ("Assets/Outer.shadersubgraph", Graph(new[] { SubGraphNode(innerGuid) })),
                [innerGuid] = ("Assets/Inner.shadersubgraph", Graph(new[] { Node("ViewDirectionNode", "v", ",\"m_Space\":2") })),
            };
            bool Read(string guid, out string path, out string text)
            {
                bool found = subGraphs.TryGetValue(guid, out var entry);
                path = entry.Path;
                text = entry.Text;
                return found;
            }

            GraphViewDirectionReport report = OmniShaderGraphInjector.AnalyzeViewDirection(
                Graph(new[] { SubGraphNode(outerGuid) }), Read);
            Assert.That(report.Hazards.Count, Is.EqualTo(1));
            Assert.That(report.Hazards[0].Kind, Is.EqualTo(GraphViewHazardKind.SubGraph));
            Assert.That(report.Hazards[0].SubGraphPath, Is.EqualTo("Assets/Outer.shadersubgraph"));

            subGraphs[innerGuid] = ("Assets/Inner.shadersubgraph", Graph(new[] { Node("NormalVectorNode", "n") }));
            Assert.That(OmniShaderGraphInjector.AnalyzeViewDirection(Graph(new[] { SubGraphNode(outerGuid) }), Read).Hazards,
                Is.Empty, "視線を使わない Sub Graph は警告しません");
        }

        // ── 変換（実際の Graph）──

        /// <summary>
        /// View Direction（World）を使う Graph を変換すると、写しではそのノードが論理視線の Custom Function に置き換わり、
        /// 同じノード ID から出る線の数は変わらず、元の Graph は変わらず、再変換しても同じで、Shader としてエラーなく読めます。
        /// </summary>
        [TestCase(StarGraph)]
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicMoon.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph")]
        public void ViewDirectionNode_IsRewrittenInTheConvertedCopy(string sourcePath)
        {
            string source = File.ReadAllText(Path.GetFullPath(sourcePath));
            List<string> viewNodes = ViewDirectionNodeIds(source);
            Assert.That(viewNodes, Is.Not.Empty, "見本の Graph に View Direction ノードがありません: " + sourcePath);
            GraphViewDirectionReport report = OmniShaderGraphInjector.AnalyzeViewDirection(source);
            Assert.That(report.Hazards, Is.Empty, "見本の Graph に直せない視線の使い方があります");

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.DoesNotContain("UnityEditor.ShaderGraph.ViewDirectionNode", generated);
            StringAssert.Contains(OmniShaderGraphInjector.LOGICAL_VIEW_WS_FUNCTION_NAME, generated);
            foreach (string id in viewNodes)
            {
                Assert.That(CountOutputEdges(generated, id), Is.EqualTo(CountOutputEdges(source, id)),
                    "差し替えたノードから出る線の数が変わりました: " + id);
                Assert.That(CountInputEdges(generated, id), Is.EqualTo(1), "差し替えたノードの PositionOS がつながっていません: " + id);
            }

            Assert.That(File.ReadAllText(Path.GetFullPath(sourcePath)), Is.EqualTo(source), "変換が元の Graph を書き換えました");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, generatedPath);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, "生成した Graph にコンパイルエラーがあります: " + generatedPath);
            Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
            Assert.That(File.ReadAllText(Path.GetFullPath(generatedPath)), Is.EqualTo(generated), "再変換が冪等ではありません");
        }

        private static List<string> ViewDirectionNodeIds(string text)
        {
            var ids = new List<string>();
            foreach (Match match in Regex.Matches(text,
                         "\"m_Type\"\\s*:\\s*\"UnityEditor\\.ShaderGraph\\.ViewDirectionNode\"\\s*,\\s*\"m_ObjectId\"\\s*:\\s*\"([0-9a-f]+)\""))
                ids.Add(match.Groups[1].Value);
            return ids;
        }

        private static int CountOutputEdges(string text, string nodeId) => Regex.Matches(text,
            "\"m_OutputSlot\"\\s*:\\s*\\{\\s*\"m_Node\"\\s*:\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"" + nodeId + "\"").Count;

        private static int CountInputEdges(string text, string nodeId) => Regex.Matches(text,
            "\"m_InputSlot\"\\s*:\\s*\\{\\s*\"m_Node\"\\s*:\\s*\\{\\s*\"m_Id\"\\s*:\\s*\"" + nodeId + "\"").Count;

        // ── 確認済みの表 ──

        /// <summary>指紋が合えば確認済み、記録の後に Graph が変われば警告が戻る（Changed）、記録が無ければ None です。</summary>
        [Test]
        public void Acknowledgement_FollowsTheContentFingerprint()
        {
            string hash = OmniRadialGraphWarningAcknowledgements.ComputeContentHash("graph");
            Assert.That(OmniRadialGraphWarningAcknowledgements.Evaluate(new string[0], hash),
                Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.None));
            Assert.That(OmniRadialGraphWarningAcknowledgements.Evaluate(new[] { hash }, hash),
                Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.Acknowledged));
            Assert.That(OmniRadialGraphWarningAcknowledgements.Evaluate(
                    new[] { hash }, OmniRadialGraphWarningAcknowledgements.ComputeContentHash("graph edited")),
                Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.Changed));
        }

        /// <summary>改行が CRLF と LF で違うだけなら同じ指紋です（Git の改行の変換で、確認済みが外れない）。</summary>
        [Test]
        public void ContentFingerprint_IgnoresLineEndings()
        {
            Assert.That(OmniRadialGraphWarningAcknowledgements.ComputeContentHash("a\r\nb\r\n"),
                Is.EqualTo(OmniRadialGraphWarningAcknowledgements.ComputeContentHash("a\nb\n")));
        }

        private const string TemporaryFolder = "Assets/Omni/Development/Tests/EditMode/OmniManager/__GraphViewAckTemp";

        /// <summary>
        /// 確認済みにする → 確認済み、内容を変える → Changed、解除 → None、すべて解除 → None。表は一時フォルダに作り、
        /// プロジェクトに他の表があるとき（どちらへ書くかが決まらない）は確かめません。
        /// </summary>
        [Test]
        public void AcknowledgeAndReset_RoundTrip()
        {
            Assume.That(AssetDatabase.FindAssets("t:" + nameof(OmniRadialGraphWarningAcknowledgements)), Is.Empty,
                "プロジェクトに確認済みの表があるので、書き込み先が一時の表に決まりません");
            Shader graph = AssetDatabase.LoadAssetAtPath<Shader>(StarGraph);
            Assert.That(graph, Is.Not.Null, StarGraph);
            AssetDatabase.CreateFolder("Assets/Omni/Development/Tests/EditMode/OmniManager", "__GraphViewAckTemp");
            try
            {
                var registry = ScriptableObject.CreateInstance<OmniRadialGraphWarningAcknowledgements>();
                AssetDatabase.CreateAsset(registry, TemporaryFolder + "/Acknowledgements.asset");
                AssetDatabase.SaveAssets();
                OmniRadialGraphWarningAcknowledgements.InvalidateRegistryCache();

                Assert.That(OmniRadialGraphWarningAcknowledgements.GetState(graph, "v1"),
                    Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.None));
                Assert.That(OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, "v1"), Is.SameAs(registry));
                Assert.That(OmniRadialGraphWarningAcknowledgements.GetState(graph, "v1"),
                    Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.Acknowledged));
                Assert.That(OmniRadialGraphWarningAcknowledgements.GetState(graph, "v2"),
                    Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.Changed));

                OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, "v2");
                Assert.That(registry.Entries.Count, Is.EqualTo(1), "同じ Graph の記録は指紋を書き換え、増やしません");
                Assert.That(OmniRadialGraphWarningAcknowledgements.Unacknowledge(graph), Is.EqualTo(1));
                Assert.That(OmniRadialGraphWarningAcknowledgements.GetState(graph, "v2"),
                    Is.EqualTo(OmniRadialGraphWarningAcknowledgements.State.None));

                OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, "v2");
                Assert.That(OmniRadialGraphWarningAcknowledgements.UnacknowledgeAll(), Is.EqualTo(1));
                Assert.That(OmniRadialGraphWarningAcknowledgements.CountAll(), Is.EqualTo(0));
            }
            finally
            {
                AssetDatabase.DeleteAsset(TemporaryFolder);
                OmniRadialGraphWarningAcknowledgements.InvalidateRegistryCache();
            }
        }
    }
}
