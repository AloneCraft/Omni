using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniBuildShaderClosureTests
    {
        private const string UrpTerrainLit = "Universal Render Pipeline/Terrain/Lit";
        private const string UrpComplexLit = "Universal Render Pipeline/Complex Lit";

        [TearDown]
        public void TearDown()
        {
            OmniBuildShaderClosure.CatalogOverrideForTests = null;
        }

        [Test]
        public void Classify()
        {
            Shader complexLit = Shader.Find(UrpComplexLit);
            Assert.IsNotNull(complexLit, UrpComplexLit);
            {
                // 目録の版が今の版と一致すれば、Scene も宣言も参照しない Shader は外す
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Assert.IsTrue(closure.CatalogUsable, string.Join("\n", closure.Warnings));
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, closure.Classify(complexLit));
            }
            {
                // 目録の版が一致しなければ、何も外さない（ビルドは止めずに警告だけ出す）
                var catalog = ScriptableObject.CreateInstance<OmniShaderCatalog>();
                try
                {
                    catalog.ReplaceManufacturedEntries("0.1.0", "0000.0.0f1", "0.0.0", new List<OmniShaderCatalog.Entry>());
                    OmniBuildShaderClosure.CatalogOverrideForTests = () => catalog;
                    OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                    Assert.IsFalse(closure.CatalogUsable);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(complexLit));
                    Assert.IsTrue(closure.Warnings.Any(warning => warning.Contains("0000.0.0f1")),
                        string.Join("\n", closure.Warnings));
                }
                finally
                {
                    Object.DestroyImmediate(catalog);
                }
            }
            {
                // エンジン内蔵（Assets / Packages の外）は判定しない
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Shader builtin = Shader.Find("Hidden/InternalErrorShader");
                Assert.IsNotNull(builtin);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Engine, closure.Classify(builtin));
            }
        }

        [Test]
        public void CanSkipAddPass()
        {
            {
                // 層が4以下の Terrain だけなら、Add Pass は要らない
                Assert.IsTrue(OmniBuildShaderClosure.CanSkipAddPass(new[] { 0, 4 }));
            }
            {
                // 5層以上の Terrain が1つでもあれば、残す
                Assert.IsFalse(OmniBuildShaderClosure.CanSkipAddPass(new[] { 2, 5 }));
            }
            {
                // Terrain が無いときは判断しない（残す）
                Assert.IsFalse(OmniBuildShaderClosure.CanSkipAddPass(System.Array.Empty<int>()));
            }
        }

        [Test]
        public void Compute()
        {
            {
                // 残す Shader の Dependency 宣言（URP Terrain の AddPass / BaseMap / BaseMapGen）を名前の手書きなしで辿る
                Shader terrain = Shader.Find(UrpTerrainLit);
                Assert.IsNotNull(terrain, UrpTerrainLit);
                var request = new OmniBuildShaderRequest();
                request.KeepShader(terrain, "test");
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
                foreach (string dependency in new[] { "AddPassShader", "BaseMapShader", "BaseMapGenShader" })
                {
                    Shader declared = terrain.GetDependency(dependency);
                    Assert.IsNotNull(declared, dependency);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(declared), dependency);
                }
            }
            {
                // 目録の対応で、残した元 Shader の Radial 版も残す（Radial 版の Terrain の Dependency も辿る）
                Shader terrain = Shader.Find(UrpTerrainLit);
                var request = new OmniBuildShaderRequest();
                request.KeepShader(terrain, "test");
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
                Assert.IsTrue(Omni.Converter.OmniShaderCatalogResolver.TryResolve(terrain, out Shader radial, out string reason), reason);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(radial));
                Shader radialAdd = radial.GetDependency("AddPassShader");
                Assert.IsNotNull(radialAdd, "Radial Terrain の AddPassShader");
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(radialAdd));
            }
            {
                // 実行時に名前で探す Shader は、Scene に無くても残す
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                foreach (OmniRuntimeShaderLookups.Lookup lookup in OmniRuntimeShaderLookups.All)
                {
                    Shader shader = Shader.Find(lookup.ShaderName);
                    Assert.IsNotNull(shader, lookup.ShaderName);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(shader), lookup.ShaderName);
                }
            }
        }
    }
}
