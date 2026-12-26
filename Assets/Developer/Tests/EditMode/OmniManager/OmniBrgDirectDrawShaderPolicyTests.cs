using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.Build;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniBrgDirectDrawShaderPolicyTests
    {
        private readonly List<Material> m_Materials = new();
        private Shader m_Graph, m_Control;
        [SetUp] public void Setup()
        {
            m_Graph = Shader.Find("Universal Render Pipeline/Lit");
            m_Control = Shader.Find("Hidden/InternalErrorShader");
            Assert.That(m_Graph, Is.Not.Null); Assert.That(m_Control, Is.Not.Null);
        }
        [TearDown] public void Cleanup() { foreach (var material in m_Materials) Object.DestroyImmediate(material); m_Materials.Clear(); }
        private Material Material(Shader shader) { var result = new Material(shader); m_Materials.Add(result); return result; }
        private RadialBrgMaterialManifestEntry Entry(Shader source, bool direct, Shader sidecar = null)
        {
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(Material(source), sidecar == null ? null : Material(sidecar), "same-input", direct, direct ? "compile error" : "");
            return entry;
        }
        private string Path(Shader shader) => shader == m_Graph ? "Assets/Radial/User/Graph.shadergraph" : "Assets/Control.shadergraph";

        [Test] public void DirectDrawGraph_ExclusionScopeProtectsUnrelatedBrg()
        {
            var policy = OmniBrgDirectDrawShaderPolicy.FromEntries(new[] { Entry(m_Graph, true), Entry(m_Control, false, m_Control) }, Path);
            Assert.That(policy.ExcludesDots(Path(m_Graph)), Is.True);
            Assert.That(policy.ExcludesDots(Path(m_Control)), Is.False);
            Assert.That(policy.ExcludesDots("Assets/Unknown.shadergraph"), Is.False);
        }
        [TestCase(false)] [TestCase(true)] public void SharedGraphRequiredByBrg_IsProtectedRegardlessOfEntryOrder(bool reverse)
        {
            var entries = new[] { Entry(m_Graph, true), Entry(m_Graph, false, m_Graph) };
            if (reverse) System.Array.Reverse(entries);
            Assert.That(OmniBrgDirectDrawShaderPolicy.FromEntries(entries, Path).ExcludesDots(Path(m_Graph)), Is.False);
        }
        [Test] public void MissingSidecar_ProtectsSharedGraphInsteadOfAssumingNoBrgUse()
        {
            var policy = OmniBrgDirectDrawShaderPolicy.FromEntries(new[] { Entry(m_Graph, true), Entry(m_Graph, false) }, Path);
            Assert.That(policy.ExcludesDots(Path(m_Graph)), Is.False);
        }
        [Test]
        public void Reimport_PreservesCallerPipelineAndGraphDependencyHash()
        {
            const string folder = "Assets/__OmniDirectDrawImportState";
            const string graphPath = folder + "/Graph.shadergraph";
            string previous = Shader.globalRenderPipeline;
            Assert.That(UnityEditor.AssetDatabase.IsValidFolder(folder), Is.False, "Do not touch an existing fixture folder.");
            try
            {
                Shader.globalRenderPipeline = string.Empty;
                UnityEditor.AssetDatabase.CreateFolder("Assets", "__OmniDirectDrawImportState");
                Assert.That(UnityEditor.AssetDatabase.CopyAsset(
                    global::Omni.Verification.OmniVerificationPaths.Combine("Shaders/GraphSamples/OmniGraphStar.shadergraph"), graphPath), Is.True);
                var graph = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
                Assert.That(graph, Is.Not.Null);
                var saved = Entry(graph, true);
                var policy = OmniBrgDirectDrawShaderPolicy.FromEntries(new[] { saved });
                Hash128 before = UnityEditor.AssetDatabase.GetAssetDependencyHash(graphPath);
                OmniDirectDrawImportPipelineObserver.WatchedPath = graphPath;
                OmniDirectDrawImportPipelineObserver.Pipelines.Clear();
                policy.ReimportKnownFailures();
                Assert.That(OmniDirectDrawImportPipelineObserver.Pipelines, Is.Not.Empty, "The real Graph import must be observed.");
                Assert.That(OmniDirectDrawImportPipelineObserver.Pipelines, Is.All.EqualTo(string.Empty),
                    "Import must use the caller pipeline; compile-pass selection has a separate scope.");
                Assert.That(UnityEditor.AssetDatabase.GetAssetDependencyHash(graphPath), Is.EqualTo(before));
                Assert.That(Shader.globalRenderPipeline, Is.Empty);
                Assert.That(saved.DirectDraw, Is.True);
                Assert.That(saved.DirectDrawReason, Is.EqualTo("compile error"));
            }
            finally
            {
                OmniDirectDrawImportPipelineObserver.WatchedPath = null;
                OmniDirectDrawImportPipelineObserver.Pipelines.Clear();
                UnityEditor.AssetDatabase.DeleteAsset(folder);
                Shader.globalRenderPipeline = previous;
            }
        }
        [Test] public void ShaderLabAndAbsentManifest_AreNeverExcluded()
        {
            Assert.That(OmniBrgDirectDrawShaderPolicy.FromEntries(new[] { Entry(m_Graph, true) }, shader => "Assets/Normal.shader").ExcludesDots("Assets/Normal.shader"), Is.False);
            Assert.That(OmniBrgDirectDrawShaderPolicy.FromEntries(null, Path).ExcludesDots(Path(m_Graph)), Is.False);
        }
    }
    // Only the watched test asset is recorded. OnPostprocessAllAssets runs after its synchronous import.
    public sealed class OmniDirectDrawImportPipelineObserver : UnityEditor.AssetPostprocessor
    {
        internal static string WatchedPath;
        internal static readonly List<string> Pipelines = new();
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (WatchedPath != null && System.Array.IndexOf(imported, WatchedPath) >= 0)
            {
                Pipelines.Add(Shader.globalRenderPipeline);
            }
        }
    }

}
