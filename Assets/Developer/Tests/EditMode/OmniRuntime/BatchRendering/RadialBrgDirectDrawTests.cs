using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
namespace Omni.BatchRendering.Tests
{
    /// <summary>DirectDrawの永続化とScene境界、実行時コピーの契約です。</summary>
    public sealed class RadialBrgDirectDrawTests
    {
        private readonly List<Object> m_Objects = new();
        private T Own<T>(T value) where T : Object { m_Objects.Add(value); return value; }
        [TearDown] public void Cleanup()
        {
            AssetDatabase.DeleteAsset("Assets/DirectDrawRoundTripSource.mat");
            AssetDatabase.DeleteAsset("Assets/DirectDrawRoundTripSidecar.mat");
            for (int i = m_Objects.Count - 1; i >= 0; i--) Object.DestroyImmediate(m_Objects[i]);
            m_Objects.Clear();
        }
        private Material Source() => Own(new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "DirectDraw Source" });
        private RadialBrgMaterialManifest Manifest(Material source, Material sidecar, bool direct)
        {
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(source, sidecar, "hash", direct, direct ? "duplicate buffer" : "");
            var manifest = Own(ScriptableObject.CreateInstance<RadialBrgMaterialManifest>());
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { entry });
            return manifest;
        }
        [TestCase(false)] [TestCase(true)]
        public void DirectDraw_RoundTripRejectsSidecarAndResolvesClone(bool withSidecar)
        {
            var source = Source();
            AssetDatabase.CreateAsset(source, "Assets/DirectDrawRoundTripSource.mat");
            var manifest = Manifest(source, withSidecar ? Own(new Material(source)) : null, true);
            if (withSidecar) AssetDatabase.CreateAsset(manifest.Entries[0].SidecarMaterial, "Assets/DirectDrawRoundTripSidecar.mat");
            var restored = Own(ScriptableObject.CreateInstance<RadialBrgMaterialManifest>());
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(manifest), restored);
            var clone = Own(new Material(source) { name = source.name + " (Omni Runtime)" });
            Assert.That(restored.IsDirectDraw(source), Is.True);
            Assert.That(restored.IsDirectDraw(clone), Is.True);
            Assert.That(restored.TryResolve(clone, out _, out _), Is.False);
            Assert.That(restored.Entries[0].DirectDrawReason, Is.EqualTo("duplicate buffer"));
        }
        [Test] public void MissingSidecar_DoesNotBecomeDirectDraw()
        {
            var source = Source(); var manifest = Manifest(source, null, false);
            Assert.That(manifest.IsDirectDraw(source), Is.False);
            Assert.That(manifest.TryResolve(source, out _, out _), Is.False);
        }
        [TestCase(false)] [TestCase(true)]
        public void SceneMerge_PreservesNullSidecarAndRejectsConflictingDecision(bool conflict)
        {
            var source = Source(); var first = Manifest(source, null, true);
            var second = Manifest(source, conflict ? Own(new Material(source)) : null, !conflict);
            var a = Own(new GameObject("manifest-a")); a.SetActive(false);
            var b = Own(new GameObject("manifest-b")); b.SetActive(false);
            var am = a.AddComponent<RadialBrgSceneManifest>(); am.InitializeForBuild(new List<RadialBrgMaterialManifestEntry>(first.Entries));
            var bm = b.AddComponent<RadialBrgSceneManifest>(); bm.InitializeForBuild(new List<RadialBrgMaterialManifestEntry>(second.Entries));
            a.SetActive(true); b.SetActive(true);
            bool success = RadialBrgMaterialManifest.TryCreateMerged(new[] { am, bm }, out var merged, out string reason);
            if (merged != null) Own(merged);
            Assert.That(success, Is.EqualTo(!conflict), reason);
            if (success) Assert.That(merged.IsDirectDraw(source), Is.True);
        }
    }
}
