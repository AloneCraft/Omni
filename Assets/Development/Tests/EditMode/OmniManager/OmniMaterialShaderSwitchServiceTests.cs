using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniMaterialShaderSwitchServiceTests
    {
        private const string TestRoot="Assets/OmniUserData/Tests/MaterialShaderSwitch";
        private OmniShaderCatalog m_Catalog;
        private OmniMaterialShaderMappingStore m_Store;
        private Shader m_Source;
        private Shader m_Target;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(TestRoot);
            EnsureFolder(TestRoot);
            this.m_Source=Shader.Find("Universal Render Pipeline/Lit");
            this.m_Target=Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(this.m_Source,Is.Not.Null);
            Assert.That(this.m_Target,Is.Not.Null);

            this.m_Catalog=ScriptableObject.CreateInstance<OmniShaderCatalog>();
            var entry=new OmniShaderCatalog.Entry();
            entry.SetManufacturedData(
                this.m_Source,this.m_Target,"test","1",AssetDatabase.GetAssetPath(this.m_Source),
                "test-guid",1,"input","output","test","test",new[] { "Forward" });
            this.m_Catalog.ReplaceManufacturedEntries(
                "test",Application.unityVersion,"test",new List<OmniShaderCatalog.Entry> { entry });
            OmniShaderCatalogResolver.SetCatalogForTests(this.m_Catalog);
            this.m_Store=ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(this.m_Store);
        }

        [TearDown]
        public void TearDown()
        {
            OmniShaderCatalogResolver.ResetForTests();
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            Object.DestroyImmediate(this.m_Catalog);
            Object.DestroyImmediate(this.m_Store);
            AssetDatabase.DeleteAsset(TestRoot);
            AssetDatabase.Refresh();
        }

        [Test]
        public void ApplyAndRevert_KeepMaterialReferenceAndPreservePostApplyEdits()
        {
            Material material=CreateMaterial("RoundTrip",this.m_Source);
            Material originalReference=material;
            material.enableInstancing=true;
            Color originalColor=new Color(0.2f,0.3f,0.4f,1f);
            material.SetColor("_BaseColor",originalColor);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.Items,Has.Count.EqualTo(1));
            OmniMaterialShaderSwitchService.Result applied=
                OmniMaterialShaderSwitchService.Apply(plan);

            Assert.That(applied.Succeeded,Is.True,applied.Reason);
            Assert.That(applied.Changed,Is.EqualTo(1));
            Assert.That(material,Is.SameAs(originalReference));
            Assert.That(material.shader,Is.SameAs(this.m_Target));
            AssertColor(material.GetColor("_BaseColor"),originalColor);
            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material),Is.True);

            Color editedColor=new Color(0.8f,0.1f,0.2f,1f);
            material.SetColor("_BaseColor",editedColor);
            material.enableInstancing=false;
            material.SetShaderPassEnabled("UniversalForward",false);
            var alphaTest=new UnityEngine.Rendering.LocalKeyword(
                material.shader,"_ALPHATEST_ON");
            if(alphaTest.isValid)
            {
                material.SetKeyword(alphaTest,true);
            }
            // URPのkeyword更新後に利用者が明示Queueを指定した状態を再現します。
            if(material.HasProperty("_QueueControl"))
            {
                material.SetFloat("_QueueControl",1f);
            }
            if(material.HasProperty("_QueueOffset"))
            {
                material.SetFloat("_QueueOffset",50f);
            }
            material.renderQueue=2050;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(material.rawRenderQueue,Is.EqualTo(2050));
            Assert.That(this.m_Store.Entries[0].AppliedRawRenderQueue,
                Is.Not.EqualTo(2050),"Applied snapshot must precede the user queue edit.");

            OmniMaterialShaderSwitchService.Plan repeated=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(repeated.IsApplicable,Is.True);
            Assert.That(OmniMaterialShaderSwitchService.Apply(repeated).Changed,Is.Zero);

            OmniMaterialShaderSwitchService.Result reverted=
                OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            Assert.That(material,Is.SameAs(originalReference));
            Assert.That(material.shader,Is.SameAs(this.m_Source));
            AssertColor(material.GetColor("_BaseColor"),editedColor);
            if(material.HasProperty("_QueueControl"))
            {
                Assert.That(material.GetFloat("_QueueControl"),Is.EqualTo(1f));
            }
            Assert.That(GetSerializedQueue(material),Is.EqualTo(2050));
            Assert.That(material.rawRenderQueue,Is.EqualTo(2050));
            Assert.That(material.enableInstancing,Is.False);
            Assert.That(material.GetShaderPassEnabled("UniversalForward"),Is.False);
            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material),Is.False);
        }

        [Test]
        public void MixedUnsupportedSet_StopsBeforeAnyMaterialMutation()
        {
            Material valid=CreateMaterial("Valid",this.m_Source);
            Shader unsupported=Shader.Find("Hidden/InternalErrorShader");
            Assert.That(unsupported,Is.Not.Null);
            Material invalid=CreateMaterial("Invalid",unsupported);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { valid,invalid });
            Assert.That(plan.IsApplicable,Is.False);
            Assert.That(plan.Issues,Is.Not.Empty);

            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(result.Succeeded,Is.False);
            Assert.That(valid.shader,Is.SameAs(this.m_Source));
            Assert.That(invalid.shader,Is.SameAs(unsupported));
            Assert.That(this.m_Store.Entries,Is.Empty);
        }

        [Test]
        public void MaterialChangedAfterPreflight_StopsBeforeShaderMutation()
        {
            Material material=CreateMaterial("ChangedAfterPreflight",this.m_Source);
            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));

            material.SetColor("_BaseColor",new Color(0.9f,0.2f,0.1f,1f));
            EditorUtility.SetDirty(material);

            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(result.Succeeded,Is.False);
            Assert.That(result.Reason,Does.Contain("changed after preflight"));
            Assert.That(material.shader,Is.SameAs(this.m_Source));
            Assert.That(this.m_Store.Entries,Is.Empty);
        }

        [Test]
        public void InterruptedTransaction_RecoversOnlyItsOwnMaterial()
        {
            Material material=CreateMaterial("Interrupted",this.m_Source);
            const string transactionId="interrupted-test";
            material.shader=this.m_Target;
            var entry=new OmniMaterialShaderMappingStore.Entry
            {
                TransactionId=transactionId,
                Material=material,
                OriginalShader=this.m_Source,
                OmniShader=this.m_Target,
                OriginalRawRenderQueue=-1,
                AppliedRawRenderQueue=-1,
            };
            this.m_Store.Add(entry);
            this.m_Store.BeginTransaction(transactionId);

            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.RecoverInterruptedTransaction();

            Assert.That(result.Succeeded,Is.True,result.Reason);
            Assert.That(result.Changed,Is.EqualTo(1));
            Assert.That(material.shader,Is.SameAs(this.m_Source));
            Assert.That(this.m_Store.TransactionInProgress,Is.False);
            Assert.That(this.m_Store.Entries,Is.Empty);
        }

        [Test]
        public void CatalogResolver_UsesExactShaderReference()
        {
            Assert.That(
                OmniShaderCatalogResolver.TryResolve(
                    this.m_Source,out Shader resolved,out string reason),Is.True,reason);
            Assert.That(resolved,Is.SameAs(this.m_Target));

            Shader other=Shader.Find("Universal Render Pipeline/Simple Lit");
            Assert.That(other,Is.Not.Null);
            Assert.That(
                OmniShaderCatalogResolver.TryResolve(other,out _,out string missingReason),
                Is.False);
            Assert.That(missingReason,Does.Contain("not registered"));
        }

        private Material CreateMaterial(string name,Shader shader)
        {
            var material=new Material(shader) { name=name };
            string path=TestRoot+"/"+name+".mat";
            AssetDatabase.CreateAsset(material,path);
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void AssertColor(Color actual,Color expected)
        {
            Assert.That(actual.r,Is.EqualTo(expected.r).Within(1e-5f));
            Assert.That(actual.g,Is.EqualTo(expected.g).Within(1e-5f));
            Assert.That(actual.b,Is.EqualTo(expected.b).Within(1e-5f));
            Assert.That(actual.a,Is.EqualTo(expected.a).Within(1e-5f));
        }

        private static int GetSerializedQueue(Material material)
        {
            var serialized=new SerializedObject(material);
            return serialized.FindProperty("m_CustomRenderQueue").intValue;
        }

        private static void EnsureFolder(string path)
        {
            string[] parts=path.Split('/');
            string current=parts[0];
            for(int index=1;index<parts.Length;index++)
            {
                string next=current+"/"+parts[index];
                if(!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current,parts[index]);
                }
                current=next;
            }
        }
    }
}
