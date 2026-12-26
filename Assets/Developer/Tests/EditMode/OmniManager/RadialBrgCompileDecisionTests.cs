using System.IO;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
namespace Omni.Editor.Manager.Tests
{
    /// <summary>全Passのコンパイル、キャッシュ済み診断、依存変更を検証します。</summary>
    /// <remarks>
    /// 判定はコンパイルの診断の文(DirectDraw の理由)で確かめます。わざと壊した Shader のエラーが Console に届くか、何回届くかは
    /// Unity の版で変わる(6000.6.6 と 6000.7.1 では届き、6000.6.8 では Editor.log にだけ出た)ので、数えません。
    /// <see cref="BrokenShaderLogs"/> が、そのエラーだけを通し、ほかのエラーは失敗にします。
    /// </remarks>
    public sealed class RadialBrgCompileDecisionTests
    {
        private const string Path = "Assets/BrgCompileDecisionFixture.shader";
        private SceneSetup[] m_PreviousScenes;
        [SetUp] public void Setup()
        {
            m_PreviousScenes = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
        [TearDown] public void Cleanup()
        {
            AssetDatabase.DeleteAsset(Path);
            if (m_PreviousScenes != null && m_PreviousScenes.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousScenes);
        }
        private Shader WriteShader(bool broken)
        {
            string duplicate = broken ? "cbuffer UnityDOTSInstancing_UserPropertyMetadata { float4 second; };" : "";
            File.WriteAllText(Path, "Shader \"Hidden/Omni/CompileDecisionFixture\" { Properties { _RadialGlobal_UseRadialTransform(\"Radial\", Float)=1 } SubShader { Tags { \"RenderPipeline\"=\"UniversalPipeline\" } Pass { Name \"CompileOnly\" HLSLPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#pragma multi_compile _ DOTS_INSTANCING_ON\n#pragma target 4.5\n#ifdef DOTS_INSTANCING_ON\ncbuffer UnityDOTSInstancing_UserPropertyMetadata { float4 first; };\n" + duplicate + "\n#endif\nfloat4 vert(float4 p:POSITION):SV_POSITION{return p;}\nfloat4 frag():SV_Target{return 1;}\nENDHLSL\n} } }");
            string text = File.ReadAllText(Path);
            text = text.Replace("return p;", "\n#ifdef DOTS_INSTANCING_ON\nreturn p + first" + (broken ? " + second" : "") + ";\n#else\nreturn p;\n#endif\n");
            File.WriteAllText(Path, text);
            AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Shader>(Path);
        }
        /// <summary>わざと壊した Shader のエラーだけを通します。それ以外のエラーが 1 件でも出たら、終わりに失敗させます。</summary>
        private sealed class BrokenShaderLogs : System.IDisposable
        {
            private readonly List<string> m_Unexpected = new();

            public BrokenShaderLogs()
            {
                LogAssert.ignoreFailingMessages = true;
                Application.logMessageReceived += OnLog;
            }

            private void OnLog(string message, string stackTrace, LogType type)
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                bool fixture = message.StartsWith("Shader error in 'Hidden/Omni/CompileDecisionFixture': ", System.StringComparison.Ordinal) ||
                    message.StartsWith("Shader error in 'Omni/Generated/BRG/" + AssetDatabase.AssetPathToGUID(Path) + "': ", System.StringComparison.Ordinal);
                if (!fixture || !message.Contains("Duplicate constant buffer declaration: UnityDOTSInstancing_UserPropertyMetadata")) m_Unexpected.Add(message);
            }

            /// <summary>本文の最後に呼びます。Dispose で失敗させると、本文の失敗の理由を隠すためです。</summary>
            public void AssertOnlyExpected() => Assert.That(m_Unexpected, Is.Empty);

            public void Dispose()
            {
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test] public void CachedFailure_DiagnosticsSurviveRepeatedChecks_ThenShaderFixRecovers()
        {
            using var logs = new BrokenShaderLogs();
            var material = new Material(WriteShader(true));
            material.enableInstancing = true;
            material.EnableKeyword("DOTS_INSTANCING_ON");
            try
            {
                Assert.That(RadialSceneBrgEditorIntegration.HasBrgCompileError(material, out var first), Is.True);
                StringAssert.Contains("Duplicate constant buffer declaration", first);
                Assert.That(RadialSceneBrgEditorIntegration.HasBrgCompileError(material, out var cached), Is.True,
                    "ClearShaderMessages before the second check silently loses a cached compilation failure.");
                Assert.That(cached, Is.EqualTo(first));
                material.shader = WriteShader(false); material.EnableKeyword("DOTS_INSTANCING_ON");
                Assert.That(RadialSceneBrgEditorIntegration.HasBrgCompileError(material, out var fixedReason), Is.False, fixedReason);
                logs.AssertOnlyExpected();
            }
            finally { Object.DestroyImmediate(material); }
        }
        [Test] public void SavedFailure_ReimportPreservesVerdictAndRedetectsBadCompiledPass()
        {
            using var logs = new BrokenShaderLogs();
            var material = new Material(WriteShader(true)) { enableInstancing = true };
            material.EnableKeyword("DOTS_INSTANCING_ON");
            try
            {
                Assert.That(RadialSceneBrgEditorIntegration.HasBrgCompileError(material, out string first), Is.True);
                var saved = new RadialBrgMaterialManifestEntry();
                saved.Initialize(material, null, "unchanged", true, first);
                Hash128 before = AssetDatabase.GetAssetDependencyHash(Path);
                AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                Assert.That(AssetDatabase.GetAssetDependencyHash(Path), Is.EqualTo(before));
                Assert.That(saved.DirectDraw, Is.True);
                Assert.That(saved.DirectDrawReason, Is.EqualTo(first));
                material.shader = AssetDatabase.LoadAssetAtPath<Shader>(Path);
                material.EnableKeyword("DOTS_INSTANCING_ON");
                Assert.That(RadialSceneBrgEditorIntegration.HasBrgCompileError(material, out string after), Is.True,
                    "Reimport at the build boundary must not make a cached bad program eligible for BRG.");
                Assert.That(after, Is.EqualTo(first));
                logs.AssertOnlyExpected();
            }
            finally { Object.DestroyImmediate(material); }
        }

        [Test] public void Preparation_CachesDirectDrawEmbedsNullSidecarAndRecoversAfterShaderChange()
        {
            using var logs = new BrokenShaderLogs();
            const string sourcePath = "Assets/BrgCompileDecisionFixture.mat";
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var previous = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>("Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            var previousEntries = previous != null ? new List<RadialBrgMaterialManifestEntry>(previous.Entries) : new List<RadialBrgMaterialManifestEntry>();
            var generated = new HashSet<string>();
            GameObject owner = null;
            try
            {
                var source = new Material(WriteShader(true));
                AssetDatabase.CreateAsset(source, sourcePath);
                owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
                owner.GetComponent<MeshRenderer>().sharedMaterial = source;
                Assert.That(RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(false, out var failure), Is.True, failure?.Reason);
                var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>("Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
                Assert.That(manifest.IsDirectDraw(source), Is.True);
                Assert.That(RadialSceneBrgEditorIntegration.IsDirectDrawRendererForEditor(owner.GetComponent<MeshRenderer>()), Is.True);
                RadialBrgMaterialManifestEntry entry = null;
                foreach (var item in manifest.Entries) if (item.SourceMaterial == source) entry = item;
                Assert.That(entry, Is.Not.Null);
                StringAssert.Contains("Duplicate constant buffer declaration", entry.DirectDrawReason);
                generated.Add("Assets/Radial/BRG/Materials/" + AssetDatabase.AssetPathToGUID(sourcePath) + "_BRG.mat");
                generated.Add(AssetDatabase.GetAssetPath(RadialSceneBrgEditorIntegration.GetExpectedBrgShaderForTests(source.shader)));
                Assert.That(entry.SidecarMaterial, Is.Null, "The failed shader must not become a Player dependency.");
                string oldHash = entry.DependencyHash;
                entry.Initialize(source, null, oldHash, true, entry.DirectDrawReason);
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>(manifest.Entries));
                Assert.That(RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(false, out failure), Is.True, failure?.Reason);
                Assert.That(manifest.Entries, Does.Contain(entry), "Unchanged dependencies must retain the cached entry.");
                Assert.That(entry.SidecarMaterial, Is.Null, "Unchanged dependency must reuse the saved verdict without recreating its sidecar.");
                Assert.That(RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(scene), Does.Contain(source));
                Assert.That(RadialSceneBrgEditorIntegration.TryValidateLoadedPlayManifest(manifest, out var reason), Is.True, reason);
                Assert.That(RadialSceneBrgEditorIntegration.TryBuildSceneManifestEntries(scene, out var embedded, out reason), Is.True, reason);
                Assert.That(embedded.Exists(item => item.SourceMaterial == source && item.DirectDraw && item.SidecarMaterial == null), Is.True);
                source.shader = WriteShader(false); EditorUtility.SetDirty(source); AssetDatabase.SaveAssetIfDirty(source);
                Assert.That(RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(false, out failure), Is.True, failure?.Reason);
                Assert.That(manifest.IsDirectDraw(source), Is.False);
                Assert.That(RadialSceneBrgEditorIntegration.IsDirectDrawRendererForEditor(owner.GetComponent<MeshRenderer>()), Is.False);
                Assert.That(manifest.TryResolve(source, out _, out var newHash), Is.True);
                Assert.That(newHash, Is.Not.EqualTo(oldHash));
                logs.AssertOnlyExpected();
            }
            finally
            {
                if (owner != null) Object.DestroyImmediate(owner);
                var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>("Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
                if (manifest != null) { manifest.ReplaceEntries(previousEntries); EditorUtility.SetDirty(manifest); AssetDatabase.SaveAssetIfDirty(manifest); }
                foreach (var path in generated) if (!string.IsNullOrEmpty(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.DeleteAsset(sourcePath);
                if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }

        [Test] public void DirectDraw_DependencyHashControlsReuseEvenWithNoSidecar()
        {
            var shader = WriteShader(false); var source = new Material(shader);
            try
            {
                var entry = new RadialBrgMaterialManifestEntry(); entry.Initialize(source, null, "unchanged", true, "error");
                Assert.That(RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(entry, source, shader, "unchanged"), Is.True);
                Assert.That(RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(entry, source, shader, "changed"), Is.False);
            }
            finally { Object.DestroyImmediate(source); }
        }
    }
}
