using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniMaterialShaderSwitchServiceTests
    {
        private const string TestRoot="Assets/Radial/Tests/MaterialShaderSwitch";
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
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
        }

        [TearDown]
        public void TearDown()
        {
            OmniShaderCatalogResolver.ResetForTests();
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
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

        /// <summary>
        /// 標準へ戻したMaterialは、適用前の保存内容に戻ります。URPはShader変更後の最初の保存でPassを
        /// 自身の規則で再評価するため、無効にしていたMotionVectorsが有効へ変わっていました。また
        /// 適用中だけ増えたProperty（Radial Shaderの <c>_RadialGlobal_*</c> 等）も残っていました。
        /// </summary>
        [Test]
        public void ApplyAndRevert_RestoresDisabledPassAndDropsPropertiesAddedWhileApplied()
        {
            // 適用先を、Radial用Property（_RadialGlobal_*）を宣言する正規のOmni Litにします。
            Shader radialLit=AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader");
            Assert.That(radialLit,Is.Not.Null);
            var entry=new OmniShaderCatalog.Entry();
            entry.SetManufacturedData(
                this.m_Source,radialLit,"test","1",AssetDatabase.GetAssetPath(this.m_Source),
                "test-guid",1,"input","output","test","test",new[] { "Forward" });
            this.m_Catalog.ReplaceManufacturedEntries(
                "test",Application.unityVersion,"test",new List<OmniShaderCatalog.Entry> { entry });

            Material material=CreateMaterial("PassRoundTrip",this.m_Source);
            Assert.That(material.FindPass("MotionVectors"),Is.GreaterThanOrEqualTo(0));
            material.SetShaderPassEnabled("MotionVectors",false);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(SavedPropertyNames(material).Exists(name=>name.StartsWith("_RadialGlobal_")),Is.False);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded,Is.True);
            {
                //適用中は、Radialの描画がRadial用Propertyを書き込み、それが保存されます
                Assert.That(material.shader,Is.SameAs(radialLit));
                material.SetFloat("_RadialGlobal_Mode",2f);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssets();
                Assert.That(SavedPropertyNames(material).Exists(name=>name.StartsWith("_RadialGlobal_")),Is.True);
            }

            OmniMaterialShaderSwitchService.Result reverted=
                OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            {
                //保存後も、無効にしていたPassは無効のままです
                string path=AssetDatabase.GetAssetPath(material);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
                Material reloaded=AssetDatabase.LoadAssetAtPath<Material>(path);
                Assert.That(reloaded.shader,Is.SameAs(this.m_Source));
                Assert.That(reloaded.GetShaderPassEnabled("MotionVectors"),Is.False);
            }
            {
                //適用中だけ増えたPropertyは元のMaterialに残りません
                Assert.That(SavedPropertyNames(material).Exists(name=>name.StartsWith("_RadialGlobal_")),Is.False);
            }
        }

        /// <summary>
        /// URPがまだ描画していない（Shader.globalRenderPipelineが空の）Editorで切り替えても、
        /// 無効にしていたPassを取りこぼさないこと。Materialからは代替SubShaderのPassしか見えない状態です。
        /// </summary>
        [Test]
        public void ApplyAndRevert_BeforeUrpHasRendered_RestoresDisabledPass()
        {
            Shader radialLit=AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader");
            Assert.That(radialLit,Is.Not.Null);
            var entry=new OmniShaderCatalog.Entry();
            entry.SetManufacturedData(
                this.m_Source,radialLit,"test","1",AssetDatabase.GetAssetPath(this.m_Source),
                "test-guid",1,"input","output","test","test",new[] { "Forward" });
            this.m_Catalog.ReplaceManufacturedEntries(
                "test",Application.unityVersion,"test",new List<OmniShaderCatalog.Entry> { entry });

            Material material=CreateMaterial("PassBeforeRender",this.m_Source);
            material.SetShaderPassEnabled("MotionVectors",false);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();

            string previous=Shader.globalRenderPipeline;
            try
            {
                Shader.globalRenderPipeline=string.Empty;
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { material });
                Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded,Is.True);
                Assert.That(material.shader,Is.SameAs(radialLit));
                // 適用中にURPがMotionVectorsを有効にした状態を作ります（Radial ShaderはURPにとって未知のShader）
                material.SetShaderPassEnabled("MotionVectors",true);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssets();

                OmniMaterialShaderSwitchService.Result reverted=
                    OmniMaterialShaderSwitchService.RevertAll(false);
                Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            }
            finally
            {
                Shader.globalRenderPipeline=previous;
            }
            string path=AssetDatabase.GetAssetPath(material);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
            Material reloaded=AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(reloaded.shader,Is.SameAs(this.m_Source));
            Assert.That(reloaded.GetShaderPassEnabled("MotionVectors"),Is.False);
        }

        [Test]
        public void MixedUnsupportedSet_CreatesApplicableDiagnosticPlanWithoutMutatingMaterials()
        {
            Material valid=CreateMaterial("Valid",this.m_Source);
            Shader unsupported=Shader.Find("Hidden/InternalErrorShader");
            Assert.That(unsupported,Is.Not.Null);
            Material invalid=CreateMaterial("Invalid",unsupported);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { valid,invalid });
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.HardIssues));
            Assert.That(plan.Issues,Is.Not.Empty);
            Assert.That(plan.HardIssues,Is.Empty);
            Assert.That(plan.Items,Has.Count.EqualTo(1));
            Assert.That(plan.DiagnosticItems,Has.Count.EqualTo(1));
            Assert.That(plan.DiagnosticItems[0].OriginalMaterial,Is.SameAs(invalid));
            Assert.That(plan.DiagnosticItems[0].FailureReason,Is.Not.Empty);
            Assert.That(valid.shader,Is.SameAs(this.m_Source));
            Assert.That(invalid.shader,Is.SameAs(unsupported));
            Assert.That(this.m_Store.Entries,Is.Empty);
            Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
        }

        [Test]
        public void SharedUnsupportedMaterial_ReusesOneDiagnosticAndRestoresEveryRendererSlot()
        {
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(unsupported,Is.Not.Null);
            Material original=CreateMaterial("SharedUnsupported",unsupported);
            GameObject first=GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject second=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Renderer firstRenderer=first.GetComponent<Renderer>();
            Renderer secondRenderer=second.GetComponent<Renderer>();
            firstRenderer.sharedMaterial=original;
            secondRenderer.sharedMaterial=original;
            try
            {
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { original });
                Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.HardIssues));
                Assert.That(plan.DiagnosticItems,Has.Count.EqualTo(1));

                OmniMaterialShaderSwitchService.Result applied=
                    OmniMaterialShaderSwitchService.Apply(plan);
                Assert.That(applied.Succeeded,Is.True,applied.Reason);
                Assert.That(applied.ConversionErrorCount,Is.EqualTo(1));
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));
                Material diagnostic=firstRenderer.sharedMaterial;
                Assert.That(diagnostic,Is.Not.Null);
                Assert.That(secondRenderer.sharedMaterial,Is.SameAs(diagnostic));
                Assert.That(diagnostic.shader.name,
                    Is.EqualTo(OmniMaterialShaderSwitchService.DiagnosticShaderName));

                OmniMaterialShaderSwitchService.Plan repeated=
                    OmniMaterialShaderSwitchService.Analyze(new[] { diagnostic });
                Assert.That(repeated.IsApplicable,Is.True,string.Join("\n",repeated.HardIssues));
                Assert.That(OmniMaterialShaderSwitchService.Apply(repeated).Changed,Is.Zero);
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));

                OmniMaterialShaderSwitchService.Result restored=
                    OmniMaterialShaderSwitchService.RevertAll(false);
                Assert.That(restored.Succeeded,Is.True,restored.Reason);
                Assert.That(firstRenderer.sharedMaterial,Is.SameAs(original));
                Assert.That(secondRenderer.sharedMaterial,Is.SameAs(original));
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
            }
            finally
            {
                if(this.m_Store.DiagnosticReplacements.Count>0)
                    OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void ProjectScopeDiagnostic_ReplacesSerializedAssetReferenceAndRestoresOriginal()
        {
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(unsupported,Is.Not.Null);
            Material original=CreateMaterial("ProjectUnsupported",unsupported);
            string holderPath=TestRoot+"/ProjectReferenceHolder.asset";
            var holder=ScriptableObject.CreateInstance<OmniMaterialReferenceHolderForTests>();
            holder.Material=original;
            AssetDatabase.CreateAsset(holder,holderPath);
            AssetDatabase.SaveAssets();
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(true);
            try
            {
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.PrepareProjectAssets(new[]{original});
                Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.HardIssues));
                Assert.That(plan.DiagnosticItems,Has.Count.EqualTo(1));

                OmniMaterialShaderSwitchService.Result applied=
                    OmniMaterialShaderSwitchService.Apply(plan);
                Assert.That(applied.Succeeded,Is.True,applied.Reason);
                holder=AssetDatabase.LoadAssetAtPath<OmniMaterialReferenceHolderForTests>(holderPath);
                Assert.That(holder.Material,Is.Not.SameAs(original));
                Assert.That(holder.Material.shader.name,
                    Is.EqualTo(OmniMaterialShaderSwitchService.DiagnosticShaderName));

                OmniMaterialShaderSwitchService.Result restored=
                    OmniMaterialShaderSwitchService.RevertProjectAssets(
                        new[]{original},dryRun:false);
                Assert.That(restored.Succeeded,Is.True,restored.Reason);
                holder=AssetDatabase.LoadAssetAtPath<OmniMaterialReferenceHolderForTests>(holderPath);
                Assert.That(holder.Material,Is.SameAs(original));
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
            }
            finally
            {
                if(this.m_Store.DiagnosticReplacements.Count>0)
                    OmniMaterialShaderSwitchService.RevertProjectAssets(
                        new[]{original},dryRun:false);
                OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
            }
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
        [Test]
        public void CatalogResolver_ResolvesBundledOmniShaderBackToItsSource()
        {
            Assert.That(
                OmniShaderCatalogResolver.TryResolveSource(
                    this.m_Target,out Shader resolved,out string reason),Is.True,reason);
            Assert.That(resolved,Is.SameAs(this.m_Source));

            Shader other=Shader.Find("Universal Render Pipeline/Simple Lit");
            Assert.That(other,Is.Not.Null);
            Assert.That(
                OmniShaderCatalogResolver.TryResolveSource(other,out _,out string missingReason),
                Is.False);
            Assert.That(missingReason,Does.Contain("not registered"));
        }

        [Test]
        public void Analyze_BundledOmniShaderIsAlreadyAppliedAndNeverGeneratedAgain()
        {
            Material material=CreateMaterial("AlreadyBundledOmni",this.m_Target);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });

            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.Items,Is.Empty);
            Assert.That(plan.AlreadyRadialMaterials,Has.Count.EqualTo(1));
            Assert.That(plan.AlreadyRadialMaterials[0],Is.SameAs(material));
            Assert.That(this.m_Store.Entries,Is.Empty,
                "A shipped radial Shader must not be registered as a generated user Shader.");
        }

        [Test]
        public void Analyze_LeftoverRadialPropertyDoesNotMakeSourceMaterialApplied()
        {
            // 過去の切替の値が保存に残ったURP Material。HasPropertyはtrueを返すが、Shaderは契約を宣言しない。
            Material material=CreateMaterial("LeftoverRadialProperty",this.m_Source);
            material.SetFloat("_RadialGlobal_UseRadialTransform",-1f);
            Assert.That(material.HasProperty("_RadialGlobal_UseRadialTransform"),Is.True);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });

            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.AlreadyRadialMaterials,Is.Empty,
                "保存に残った値だけで変換済みとみなすと、切替で変換されずURPのまま残ります。");
            Assert.That(plan.Items,Has.Count.EqualTo(1));
        }

        [Test]
        public void Analyze_UrpTwoDimensionalMaterialIsLeftStandardWithoutDiagnostic()
        {
            Shader sprite=Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default");
            Assert.That(sprite,Is.Not.Null);
            Material spriteMaterial=CreateMaterial("ExemptSprite",sprite);
            {
                // 2D Materialだけ: 変換も診断表示も無く、Shaderはそのまま
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { spriteMaterial });

                Assert.That(plan.IsApplicable,Is.True,string.Join(", ",plan.Issues));
                Assert.That(plan.ExemptMaterials,Has.Count.EqualTo(1));
                Assert.That(plan.Items,Is.Empty);
                Assert.That(plan.BuiltInItems,Is.Empty);
                Assert.That(plan.DiagnosticItems,Is.Empty);
                Assert.That(spriteMaterial.shader,Is.SameAs(sprite));
            }
            {
                // 通常の対象が混ざっても、対象外になるのは2Dだけ
                Material lit=CreateMaterial("StillConverted",this.m_Source);
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { spriteMaterial,lit });

                Assert.That(plan.IsApplicable,Is.True,string.Join(", ",plan.Issues));
                Assert.That(plan.ExemptMaterials,Has.Count.EqualTo(1));
                Assert.That(plan.Items,Has.Count.EqualTo(1));
                Assert.That(plan.Items[0].Material,Is.SameAs(lit));
            }
        }

        [Test]
        public void Analyze_BuiltInMaterialWithExactCatalogMappingUsesManagedReplacementPlan()
        {
            Material builtIn=AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            Assert.That(builtIn,Is.Not.Null);
            Assert.That(builtIn.shader,Is.Not.Null);
            var entry=new OmniShaderCatalog.Entry();
            entry.SetManufacturedData(
                builtIn.shader,this.m_Target,"test","1",AssetDatabase.GetAssetPath(builtIn.shader),
                "builtin-guid",1,"input","output","test","test",new[] { "Forward" });
            this.m_Catalog.ReplaceManufacturedEntries(
                "test",Application.unityVersion,"test",new List<OmniShaderCatalog.Entry> { entry });

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });

            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.Items,Is.Empty);
            Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1));
            Assert.That(plan.BuiltInItems[0].OriginalMaterial,Is.SameAs(builtIn));
            Assert.That(plan.BuiltInItems[0].TargetShader,Is.SameAs(this.m_Target));
        }

        [Test]
        public void Analyze_PackageMaterialUsesManagedReplacementPlan()
        {
            {
                //Package内のMaterialは読取専用なので、その場で差し替えず管理Materialの計画にします
                Material package=AssetDatabase.LoadAssetAtPath<Material>(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat");
                Assert.That(package,Is.Not.Null);
                Assert.That(package.shader,Is.SameAs(this.m_Source));

                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { package });

                Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
                Assert.That(plan.Items,Is.Empty);
                Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1));
                Assert.That(plan.BuiltInItems[0].OriginalMaterial,Is.SameAs(package));
                Assert.That(plan.BuiltInItems[0].TargetShader,Is.SameAs(this.m_Target));
            }
        }

        [Test]
        public void Apply_MaterialVariantCreatesIndependentManagedMaterial()
        {
            Material parent=CreateMaterial("VariantParent",this.m_Source);
            parent.SetColor("_BaseColor",new Color(0.1f,0.2f,0.3f,1f));
            var variant=new Material(parent) { name="Variant", parent=parent };
            Color overridden=new Color(0.7f,0.6f,0.5f,1f);
            variant.SetColor("_BaseColor",overridden);
            AssetDatabase.CreateAsset(variant,TestRoot+"/Variant.mat");
            variant=AssetDatabase.LoadAssetAtPath<Material>(TestRoot+"/Variant.mat");
            Assert.That(variant.isVariant,Is.True);
            Material managed=null;
            try
            {
                {
                    //VariantはShaderを持てないので、その場で差し替えず管理Materialの計画にします
                    OmniMaterialShaderSwitchService.Plan plan=
                        OmniMaterialShaderSwitchService.Analyze(new[] { variant });
                    Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
                    Assert.That(plan.Items,Is.Empty);
                    Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1));

                    OmniMaterialShaderSwitchService.Result applied=
                        OmniMaterialShaderSwitchService.Apply(plan);
                    Assert.That(applied.Succeeded,Is.True,applied.Reason);
                }
                {
                    //管理Materialは親を持たない独立Materialで、変換先Shaderと上書き値を持ちます
                    OmniMaterialShaderMappingStore.BuiltInReplacement replacement=
                        this.m_Store.FindBuiltIn(variant,this.m_Target);
                    Assert.That(replacement,Is.Not.Null);
                    managed=replacement.ManagedMaterial;
                    Assert.That(managed,Is.Not.Null);
                    Assert.That(managed.isVariant,Is.False);
                    Assert.That(managed.shader,Is.SameAs(this.m_Target));
                    AssertColor(managed.GetColor("_BaseColor"),overridden);
                    Assert.That(variant.isVariant,Is.True);
                    Assert.That(variant.shader,Is.SameAs(this.m_Source));
                }
            }
            finally
            {
                if(managed!=null)
                {
                    AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(managed));
                }
            }
        }

        [Test]
        public void Revert_ChangesOnlyExplicitlyTargetedLedgerMaterial()
        {
            Material first=CreateMaterial("ScopedFirst",this.m_Source);
            Material second=CreateMaterial("ScopedSecond",this.m_Source);
            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { first,second });
            Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded,Is.True);

            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.Revert(new[] { first },dryRun:false);

            Assert.That(result.Succeeded,Is.True,result.Reason);
            Assert.That(result.Changed,Is.EqualTo(1));
            Assert.That(first.shader,Is.SameAs(this.m_Source));
            Assert.That(second.shader,Is.SameAs(this.m_Target));
            Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1));
            Assert.That(this.m_Store.Entries[0].Material,Is.SameAs(second));
        }

        [Test]
        public void Revert_BundledOmniShaderUsesCatalogReverseMappingInPlace()
        {
            Material material=CreateMaterial("BundledReverse",this.m_Target);

            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.Revert(new[] { material },dryRun:false);

            Assert.That(result.Succeeded,Is.True,result.Reason);
            Assert.That(result.Changed,Is.EqualTo(1));
            Assert.That(material.shader,Is.SameAs(this.m_Source));
            Assert.That(this.m_Store.Entries,Is.Empty);
        }

        [Test]
        public void MaterialScanner_DistinguishesBundledStandardAndBundledInUse()
        {
            Material standard=CreateMaterial("ScannerStandard",this.m_Source);
            Material radial=CreateMaterial("ScannerRadial",this.m_Target);

            List<MaterialEntry> entries=OmniMaterialScanner.Scan(TestRoot);
            MaterialEntry standardEntry=entries.Find(entry=>entry.SourceMaterial==standard);
            MaterialEntry radialEntry=entries.Find(entry=>entry.SourceMaterial==radial);

            Assert.That(standardEntry,Is.Not.Null);
            Assert.That(standardEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.UrpStandard));
            Assert.That(standardEntry.RadialState,Is.EqualTo(RadialVersionState.BundledUnused));
            Assert.That(radialEntry,Is.Not.Null);
            Assert.That(radialEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.UrpRadial));
            Assert.That(radialEntry.RadialState,Is.EqualTo(RadialVersionState.BundledInUse));
        }

        [Test]
        public void MaterialScanner_ClassifiesUnityBuiltInShadersAsBuiltInStandard()
        {
            Shader gui=Shader.Find("GUI/Text Shader");
            Shader diffuse=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(gui,Is.Not.Null);
            Assert.That(diffuse,Is.Not.Null);
            Material guiMaterial=CreateMaterial("BuiltInGuiText",gui);
            Material diffuseMaterial=CreateMaterial("BuiltInDiffuse",diffuse);

            List<MaterialEntry> entries=OmniMaterialScanner.Scan(TestRoot);
            MaterialEntry guiEntry=entries.Find(entry=>entry.SourceMaterial==guiMaterial);
            MaterialEntry diffuseEntry=entries.Find(entry=>entry.SourceMaterial==diffuseMaterial);

            Assert.That(guiEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.BuiltInStandard));
            Assert.That(diffuseEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.BuiltInStandard));
            Assert.That(guiEntry.RadialState,Is.EqualTo(RadialVersionState.Unsupported));
            Assert.That(diffuseEntry.RadialState,Is.EqualTo(RadialVersionState.Unsupported));
        }

        [Test]
        public void MaterialScanner_ConvertsFullscreenGraph()
        {
            const string graphPath=
                "Assets/Scenes/Terminal/Shaders/FullscreenTransition_Graph.shadergraph";
            Shader fullscreen=AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
            Assert.That(fullscreen,Is.Not.Null,graphPath);
            Material material=CreateMaterial("FullscreenOnly",fullscreen);

            MaterialEntry entry=OmniMaterialScanner.Scan(TestRoot)
                .Find(candidate=>candidate.SourceMaterial==material);

            // Fullscreen Graphも変換します。深度バッファの写像後の深度を物理へ戻す注入が入るため、
            // 霧など深度から距離を求める効果が標準と一致します（FullscreenGraphDepthRecoveryTests）。
            Assert.That(entry,Is.Not.Null);
            Assert.That(entry.IsExcluded,Is.False);
            Assert.That(entry.ShaderUsage,Is.Not.EqualTo(MaterialShaderUsageKind.Excluded));
        }

        [Test]
        public void MaterialScanner_ExcludesUrpTwoDimensionalShadersButNotUiShaders()
        {
            Shader sprite=Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
            Shader gui=Shader.Find("GUI/Text Shader");
            Assert.That(sprite,Is.Not.Null);
            Assert.That(gui,Is.Not.Null);
            Material spriteMaterial=CreateMaterial("WorldSpaceSprite",sprite);
            Material uiMaterial=CreateMaterial("WorldSpaceUiText",gui);

            List<MaterialEntry> entries=OmniMaterialScanner.Scan(TestRoot);
            MaterialEntry spriteEntry=entries.Find(
                candidate=>candidate.SourceMaterial==spriteMaterial);
            MaterialEntry uiEntry=entries.Find(
                candidate=>candidate.SourceMaterial==uiMaterial);

            Assert.That(spriteEntry,Is.Not.Null);
            Assert.That(uiEntry,Is.Not.Null);
            Assert.That(spriteEntry.IsExcluded,Is.True,
                "URP standard 2D shaders are not Radial targets (2026-09-30 decision).");
            Assert.That(spriteEntry.GenerationOrigin,Is.EqualTo("変換不要・対象外"));
            Assert.That(spriteEntry.ExclusionDetail,Does.Contain("2D"));
            Assert.That(uiEntry.IsExcluded,Is.False,
                "UI/Text Material can be rendered in world space and must remain a conversion target.");
            Assert.That(uiEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.BuiltInStandard));
        }

        [Test]
        public void MaterialScanner_KeepsSameNamedAssetsAsSeparateRows()
        {
            string firstFolder=TestRoot+"/First";
            string secondFolder=TestRoot+"/Second";
            EnsureFolder(firstFolder);
            EnsureFolder(secondFolder);
            Material first=CreateMaterialAt(firstFolder+"/SharedName.mat",this.m_Source);
            Material second=CreateMaterialAt(secondFolder+"/SharedName.mat",this.m_Source);

            List<MaterialEntry> entries=OmniMaterialScanner.Scan(TestRoot);
            List<MaterialEntry> sameNamed=entries.FindAll(
                entry=>entry.SourceMaterial!=null&&entry.SourceMaterial.name=="SharedName");

            Assert.That(sameNamed,Has.Count.EqualTo(2));
            Assert.That(sameNamed.Exists(entry=>entry.SourceMaterial==first),Is.True);
            Assert.That(sameNamed.Exists(entry=>entry.SourceMaterial==second),Is.True);
            Assert.That(sameNamed[0].SourcePath,Is.Not.EqualTo(sameNamed[1].SourcePath));
        }

        [Test]
        public void ApplyDefinedKeywords_SkipsKeywordsTheShaderDoesNotDeclareWithoutLoggingAnError()
        {
            // Materialは、今のShaderが宣言しない古いkeyword（ControlPanel_Matの_EMISSIONなど）を保存していることがある。
            // 宣言の無いkeywordは効かないので読み飛ばすだけでよく、Errorログ（LocalKeywordのコンストラクタが出す）を出してはならない。
            Material material=CreateMaterial("StaleKeyword",this.m_Source);
            OmniMaterialShaderSwitchService.ApplyDefinedKeywords(
                material,new[] { "_EMISSION","_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE" });

            Assert.That(material.IsKeywordEnabled("_EMISSION"),Is.True);
            Assert.That(material.shaderKeywords,Is.EquivalentTo(new[] { "_EMISSION" }));
        }

        /// <summary>
        /// Unityの外（フォルダの上書き、git checkout）でMaterialが元のShaderへ戻ると、台帳は「適用済み」の
        /// ままになり、切替が「Applied Material has a conflicting Shader」で止まっていました。整理すると
        /// 記録が消え、通常どおり変換し直せます。
        /// </summary>
        [Test]
        public void ReconcileLedger_MaterialRestoredOutsideUnity_UnblocksTheSwitch()
        {
            Material material=CreateMaterial("RestoredOutside",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            material.shader=this.m_Source;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(OmniMaterialShaderSwitchService.Analyze(new[] { material }).IsApplicable,
                Is.False,"The stale record blocks the switch before reconciliation.");

            var details=new List<string>();
            int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                new[] { material },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,details);

            Assert.That(reconciled,Is.EqualTo(1));
            Assert.That(details,Has.Count.EqualTo(1));
            Assert.That(this.m_Store.Entries,Is.Empty);
            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            OmniMaterialShaderSwitchService.Result applied=OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(applied.Succeeded,Is.True,applied.Reason);
            Assert.That(material.shader,Is.SameAs(this.m_Target));
            Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1));
        }

        [Test]
        public void ReconcileLedger_MaterialRestoredOutsideUnity_StandardRevertSucceeds()
        {
            Material material=CreateMaterial("RestoredOutsideRevert",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            material.shader=this.m_Source;
            Assert.That(OmniMaterialShaderSwitchService.Revert(new[] { material },dryRun:true).Succeeded,
                Is.False,"The stale record blocks the standard switch before reconciliation.");

            OmniMaterialShaderSwitchService.ReconcileLedger(
                new[] { material },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

            OmniMaterialShaderSwitchService.Result reverted=
                OmniMaterialShaderSwitchService.Revert(new[] { material },dryRun:false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            Assert.That(material.shader,Is.SameAs(this.m_Source));
        }

        /// <summary>切替後に別のShaderへ替えたMaterialは、現在のShaderを新しい元として扱います。</summary>
        [Test]
        public void ReconcileLedger_ShaderChangedToAnotherShader_TreatsCurrentShaderAsTheNewOriginal()
        {
            Shader other=Shader.Find("Universal Render Pipeline/Simple Lit");
            Assert.That(other,Is.Not.Null);
            Material material=CreateMaterial("ChangedAfterSwitch",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            material.shader=other;

            int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                new[] { material },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

            Assert.That(reconciled,Is.EqualTo(1));
            Assert.That(material.shader,Is.SameAs(other),"Reconciliation must not overwrite the user's Shader.");
            Assert.That(this.m_Store.Entries,Is.Empty);
            Assert.That(OmniMaterialShaderSwitchService.Analyze(new[] { material }).HardIssues,Is.Empty);
        }

        [Test]
        public void ReconcileLedger_DeletedMaterial_RemovesRecordSoRevertAllSucceeds()
        {
            Material material=CreateMaterial("DeletedAfterSwitch",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            AssetDatabase.DeleteAsset(TestRoot+"/DeletedAfterSwitch.mat");
            Assert.That(OmniMaterialShaderSwitchService.RevertAll(dryRun:true).Succeeded,Is.False,
                "The record of a deleted Material blocks RevertAll before reconciliation.");

            int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                null,OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

            Assert.That(reconciled,Is.EqualTo(1));
            Assert.That(this.m_Store.Entries,Is.Empty);
            Assert.That(OmniMaterialShaderSwitchService.RevertAll(dryRun:true).Succeeded,Is.True);
        }

        [Test]
        public void ReconcileLedger_ConsistentRecord_IsKept()
        {
            Material material=CreateMaterial("Consistent",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);

            int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                null,OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

            Assert.That(reconciled,Is.Zero);
            Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1));
            Assert.That(material.shader,Is.SameAs(this.m_Target));
        }

        /// <summary>走査は台帳を書き換えず、食い違う記録を整理後と同じ分類で表示します。</summary>
        [Test]
        public void MaterialScanner_StaleLedgerRecordIsShownAsStandardInsteadOfManualConflict()
        {
            Material material=CreateMaterial("ScannerStale",this.m_Source);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            material.shader=this.m_Source;

            MaterialEntry entry=OmniMaterialScanner.Scan(TestRoot).Find(item=>item.SourceMaterial==material);

            Assert.That(entry,Is.Not.Null);
            Assert.That(entry.RadialState,Is.Not.EqualTo(RadialVersionState.ManualConflict));
            Assert.That(entry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.UrpStandard));
            Assert.That(entry.RestoreDetail,Is.Not.Empty);
            Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1),"Scanning must not write the ledger.");
        }

        /// <summary>
        /// Shader自身がRadial変換を実装している（StencilOnly）なら、生成先が無くても「未生成」にしません。
        /// 切替処理は同じShaderを対数化済みとして扱い、生成しないためです。
        /// </summary>
        [Test]
        public void ShaderScanner_NativeRadialShaderIsNotReportedAsNotGenerated()
        {
            const string StencilOnlyPath="Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
            Shader stencil=AssetDatabase.LoadAssetAtPath<Shader>(StencilOnlyPath);
            Assert.That(stencil,Is.Not.Null,StencilOnlyPath);
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(stencil),Is.True);

            List<ShaderEntry> entries=OmniShaderScanner.Scan(new[] { "Assets/SharedAssets/Shaders/HLSL" });
            ShaderEntry entry=entries.Find(item=>item.SourcePath==StencilOnlyPath);

            Assert.That(entry,Is.Not.Null);
            Assert.That(entry.Status,Is.EqualTo(ShaderStatus.NativeRadial));
        }

        private Material CreateMaterial(string name,Shader shader)
        {
            string path=TestRoot+"/"+name+".mat";
            return CreateMaterialAt(path,shader);
        }

        private static Material CreateMaterialAt(string path,Shader shader)
        {
            string name=System.IO.Path.GetFileNameWithoutExtension(path);
            var material=new Material(shader) { name=name };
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

        private static List<string> SavedPropertyNames(Material material)
        {
            var names=new List<string>();
            var serialized=new SerializedObject(material);
            foreach(string arrayName in new[] { "m_TexEnvs","m_Ints","m_Floats","m_Colors" })
            {
                SerializedProperty array=serialized.FindProperty("m_SavedProperties."+arrayName);
                for(int index=0;array!=null&&index<array.arraySize;index++)
                {
                    names.Add(array.GetArrayElementAtIndex(index).FindPropertyRelative("first").stringValue);
                }
            }
            return names;
        }

        [Test]
        public void CollectRenderObjectsOverrideMaterials()
        {
            {
                //Samples の URP 資産は OcclusionEffect の Render Objects の上書き材質を返す
                var samples=AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Settings/PackageSamplesURPAsset.asset");
                Assert.That(samples,Is.Not.Null);
                List<string> paths=OmniMaterialShaderSwitchService.CollectRenderObjectsOverrideMaterials(samples)
                    .ConvertAll(AssetDatabase.GetAssetPath);
                Assert.That(paths,Does.Contain(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/Dither_Material.mat"));
            }
            {
                //製品の PC_High は Radial 契約を直接持つ StencilOnly_Mat だけを返す
                var pcHigh=AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(
                    "Assets/Settings/PC/PC_High.asset");
                Assert.That(pcHigh,Is.Not.Null);
                List<Material> materials=OmniMaterialShaderSwitchService.CollectRenderObjectsOverrideMaterials(pcHigh);
                Assert.That(materials,Is.Not.Empty);
                foreach(Material material in materials)
                {
                    Assert.That(AssetDatabase.GetAssetPath(material),
                        Is.EqualTo("Assets/Scenes/Terminal/Art/Props/Materials/StencilOnly_Mat.mat"));
                    Assert.That(RadialMaterialContract.DeclaresRadialTransform(material),Is.True);
                }
            }
            {
                //URP 資産が無ければ空
                Assert.That(OmniMaterialShaderSwitchService.CollectRenderObjectsOverrideMaterials(null),Is.Empty);
            }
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
