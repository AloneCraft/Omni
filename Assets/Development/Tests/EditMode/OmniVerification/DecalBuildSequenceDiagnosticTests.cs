using System.Collections;
using NUnit.Framework;
using Omni.Converter;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>BRG checker の直前に行った操作を分離する、Editor 限定の順序診断です。</summary>
    public sealed class DecalBuildSequenceDiagnosticTests
    {
        [UnityTest]
        public IEnumerator CheckerGraphImportThenEditorUpdateThenCapture()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            Assert.That(source, Is.Not.Null);
            DecalVerificationSceneBuilder.RadialVersionOf(source);
            string path = RadialMaterialConverter.GetOmniOutputPath(AssetDatabase.GetAssetPath(source.shader));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            bool observed = false;
            void OnUpdate() => observed = true;
            EditorApplication.update += OnUpdate;
            try
            {
                double deadline = EditorApplication.timeSinceStartup + 5d;
                EditorApplication.QueuePlayerLoopUpdate();
                while (!observed && EditorApplication.timeSinceStartup < deadline)
                    yield return null;
                Assert.That(observed, Is.True, "An actual Editor update must separate Graph import from the BRG capture.");
                TestContext.WriteLine("Observed Editor update after Graph import; anythingCompiling=" + ShaderUtil.anythingCompiling);
            }
            finally { EditorApplication.update -= OnUpdate; }
            var checker = new DecalVerificationSceneTests();
            checker.UseSynchronousShaderCompilationForMeasurements();
            try { checker.Checker_RemainsAttachedWhenOctaveStepChanges(RenderingRegressionRenderingMode.Forward, false, true); }
            finally { checker.RestoreShaderCompilationState(); }
        }

        [Test]
        public void CheckerGraphConverterOnly()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            Assert.That(source, Is.Not.Null);
            string shaderPath = RadialMaterialConverter.GetOmniOutputPath(AssetDatabase.GetAssetPath(source.shader));
            Shader before = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(RadialMaterialPreparationService.TryEnsure(source, true,
                out Material generated, out bool changed, out string reason), Is.True, reason);
            Assert.That(generated, Is.Not.Null);
            TestContext.WriteLine("regenerated=" + changed + "; shader=" + AssetDatabase.GetAssetPath(generated.shader) +
                "; shaderEntityBefore=" + (before != null ? EntityId.ToULong(before.GetEntityId()) : 0) +
                "; shaderEntityAfter=" + EntityId.ToULong(generated.shader.GetEntityId()));
        }

        [Test]
        public void CheckerMaterialRefreshOnly()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            Assert.That(source, Is.Not.Null);
            Assert.That(RadialMaterialPreparationService.TryEnsure(source, false,
                out Material generated, out bool changed, out string reason), Is.True, reason);
            Assert.That(generated, Is.Not.Null);
            TestContext.WriteLine("materialRefreshChanged=" + changed + "; shader=" + AssetDatabase.GetAssetPath(generated.shader));
        }

        [Test]
        public void CheckerGraphImportOnly()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            Assert.That(source, Is.Not.Null);
            DecalVerificationSceneBuilder.RadialVersionOf(source);
            string path = RadialMaterialConverter.GetOmniOutputPath(AssetDatabase.GetAssetPath(source.shader));
            Shader before = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(before, Is.Not.Null);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Shader after = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(after, Is.Not.Null);
            TestContext.WriteLine("shaderEntityBefore=" + EntityId.ToULong(before.GetEntityId()) +
                "; shaderEntityAfter=" + EntityId.ToULong(after.GetEntityId()));
        }
    }
}
