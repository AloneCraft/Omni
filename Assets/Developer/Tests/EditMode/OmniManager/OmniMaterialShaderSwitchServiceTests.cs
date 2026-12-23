using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniMaterialShaderSwitchServiceTests
    {
        private const string TestRoot="Assets/Radial/Tests/MaterialShaderSwitch";
        private OmniMaterialShaderMappingStore m_Store;
        private Shader m_Source;
        private Shader m_Target;
        private string m_QueueGraphPath;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(TestRoot);
            EnsureFolder(TestRoot);
            this.m_Source=Shader.Find("Universal Render Pipeline/Lit");
            this.m_Target=Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(this.m_Source,Is.Not.Null);
            Assert.That(this.m_Target,Is.Not.Null);

            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,this.m_Target);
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
            Object.DestroyImmediate(this.m_Store);
            AssetDatabase.DeleteAsset(TestRoot);
            if(!string.IsNullOrEmpty(this.m_QueueGraphPath))
            {
                AssetDatabase.DeleteAsset(this.m_QueueGraphPath);
                this.m_QueueGraphPath=null;
            }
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

        [TestCase(1f, 0f)]
        [TestCase(2f, 0f)]
        [TestCase(-1f, -1f)]
        public void RetiredProjectionProperties_MigrateSavedValuesAndKeepMaterialState(
            float oldMode, float expectedMode)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader");
            Assert.That(shader, Is.Not.Null);
            Material material = CreateMaterial("RetiredProjectionValues", shader);
            string path = AssetDatabase.GetAssetPath(material);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Color baseColor = new Color(0.2f, 0.4f, 0.6f, 1f);
            material.SetColor("_BaseColor", baseColor);
            material.SetFloat("_RadialGlobal_Log2ViewScale", 5f);
            material.renderQueue = 2048;
            material.SetShaderPassEnabled("MotionVectors", false);
            var alphaTest = new LocalKeyword(shader, "_ALPHATEST_ON");
            Assert.That(alphaTest.isValid, Is.True);
            material.SetKeyword(alphaTest, true);
            string[] keywords = material.shaderKeywords;

            // 旧 Shader で保存され、現行 Shader に宣言のない値を再現します。
            var serialized = new SerializedObject(material);
            SerializedProperty floats = serialized.FindProperty("m_SavedProperties.m_Floats");
            AddSavedFloat("_RadialGlobal_LinearRadius", 10f);
            AddSavedFloat("_RadialGlobal_RadialScale", 3f);
            AddSavedFloat("_RadialGlobal_Mode", oldMode);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(SavedPropertyNames(material), Does.Contain("_RadialGlobal_LinearRadius"));
            Assert.That(SavedPropertyNames(material), Does.Contain("_RadialGlobal_RadialScale"));
            Assert.That(material.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(oldMode));

            RadialMaterialConverter.RemoveRetiredProjectionProperties(material);

            Assert.That(SavedPropertyNames(material), Does.Not.Contain("_RadialGlobal_LinearRadius"));
            Assert.That(SavedPropertyNames(material), Does.Not.Contain("_RadialGlobal_RadialScale"));
            Assert.That(material.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(expectedMode));
            Assert.That(material.GetFloat("_RadialGlobal_Log2ViewScale"), Is.EqualTo(5f));
            Assert.That(material.shader, Is.SameAs(shader));
            Assert.That(material.rawRenderQueue, Is.EqualTo(2048));
            Assert.That(material.shaderKeywords, Is.EquivalentTo(keywords));
            Assert.That(material.GetShaderPassEnabled("MotionVectors"), Is.False);
            AssertColor(material.GetColor("_BaseColor"), baseColor);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
            string migrated = EditorJsonUtility.ToJson(material);

            RadialMaterialConverter.RemoveRetiredProjectionProperties(material);

            Assert.That(EditorJsonUtility.ToJson(material), Is.EqualTo(migrated));

            void AddSavedFloat(string name, float value)
            {
                int index = 0;
                while (index < floats.arraySize &&
                       floats.GetArrayElementAtIndex(index).FindPropertyRelative("first").stringValue != name)
                    index++;
                if (index == floats.arraySize) floats.InsertArrayElementAtIndex(index);
                SerializedProperty entry = floats.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("first").stringValue = name;
                entry.FindPropertyRelative("second").floatValue = value;
            }
        }

        /// <summary>
        /// Shader Graph の材質は QueueControl が自動（0）だと、保存のたびに Queue を「基準＋オフセット」へ
        /// 計算し直します。元の Queue が1950（基準3000−50ではない）の材質を標準へ戻した後も、実行中の
        /// Queue が元の1950のままであることを確かめます（以前は2950になり、復元の照合が不合格でした）。
        /// </summary>
        [Test]
        public void Revert_ShaderGraphMaterialWithAutoQueueControl_KeepsOriginalQueue()
        {
            Shader graph=AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/SixWay.shadergraph");
            Assert.That(graph,Is.Not.Null);
            var target=CreateQueueTarget(true);
            OmniShaderCatalogResolver.SetPairForTests(graph,target);
            Material material=CreateMaterial("AutoQueue",graph);
            Assert.That(material.HasProperty("_QueueControl"),Is.True);
            material.SetFloat("_QueueControl",0f);
            material.SetFloat("_QueueOffset",-50f);
            material.renderQueue=1950;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(material.rawRenderQueue,Is.EqualTo(1950),"前提: 保存後も元の Queue が残る");

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded,Is.True);
            // Editor を開き直した取り込みで、Shader Graph が自動の Queue（3000−50）を計算し直した状態を
            // 再現します。適用時の1950とは違うが、利用者の編集ではありません。
            Material reloaded=material;
            Assert.That(reloaded.shader,Is.SameAs(target));
            Assert.That(reloaded.HasProperty("_QueueControl"),Is.True);
            Assert.That(reloaded.HasProperty("_Surface"),Is.True);
            reloaded.SetFloat("_Surface",1f);
            reloaded.SetFloat("_QueueControl",0f);
            ValidateGraph(reloaded);
            Assert.That(reloaded.GetFloat("_QueueControl"),Is.EqualTo(0f),"前提: 自動の Queue");
            Assert.That(reloaded.rawRenderQueue,Is.EqualTo(2950));
            Assert.That(this.m_Store.Entries[0].OriginalRawRenderQueue,Is.EqualTo(1950),"original");
            Assert.That(this.m_Store.Entries[0].PinnedAutomaticQueue,Is.False,"Surface override");
            OmniMaterialShaderSwitchService.Result reverted=
                OmniMaterialShaderSwitchService.RevertAll(false);

            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            Assert.That(reloaded.shader,Is.SameAs(graph));
            Assert.That(reloaded.rawRenderQueue,Is.EqualTo(1950),
                $"queue control={reloaded.GetFloat("_QueueControl")} serialized={GetSerializedQueue(reloaded)}");
            Assert.That(GetSerializedQueue(reloaded),Is.EqualTo(1950));
        }

        private const string QueueSourcePath="Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/SixWay.shadergraph";

        private static void ValidateGraph(Material material)
        {
            var guiType=System.Type.GetType("UnityEditor.ShaderGraphLitGUI, Unity.RenderPipelines.Universal.Editor",true);
            var gui=(ShaderGUI)System.Activator.CreateInstance(guiType,nonPublic:true);
            gui.ValidateMaterial(material);
        }

        private Shader CreateQueueTarget(bool allowSurfaceOverride)
        {
            // Assets/Radial 内では生成物の注入契約も検査されるため、テスト用の対はその外に置く。
            this.m_QueueGraphPath=AssetDatabase.GenerateUniqueAssetPath("Assets/QueueTarget.shadergraph");
            string graph=File.ReadAllText(QueueSourcePath);
            if(allowSurfaceOverride)
                graph=graph.Replace("\"m_AllowMaterialOverride\": false","\"m_AllowMaterialOverride\": true");
            File.WriteAllText(this.m_QueueGraphPath,graph);
            AssetDatabase.ImportAsset(this.m_QueueGraphPath,ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Shader>(this.m_QueueGraphPath);
        }

        /// <summary>固定SurfaceのGraphを切り替え、URPの検証、保存、再取り込みをまたいで順序を確認します。</summary>
        [TestCase(1950,0f,false)]
        [TestCase(2950,0f,false)]
        [TestCase(2451,1f,false)]
        [TestCase(-1,1f,false)]
        [TestCase(1950,0f,true)]
        public void GraphQueue_SurvivesValidationAndReimport(int queue,float control,bool editWhileApplied)
        {
            Shader source=AssetDatabase.LoadAssetAtPath<Shader>(QueueSourcePath);
            Shader target=CreateQueueTarget(false);
            Assert.That(target,Is.Not.Null);
            OmniShaderCatalogResolver.SetPairForTests(source,target);
            Material material=CreateMaterial("GraphQueue",source);
            string path=AssetDatabase.GetAssetPath(material);
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material,out string guid,out long fileId),Is.True);
            material.SetFloat("_QueueControl",control);
            material.SetFloat("_QueueOffset",-50f);
            material.renderQueue=queue;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(material.rawRenderQueue,Is.EqualTo(queue));
            var originalKeywords=material.shaderKeywords;
            var originalPasses=new Dictionary<string,bool>();
            for(int i=0;i<material.passCount;i++)
            {
                string pass=material.GetPassName(i);
                if(!string.IsNullOrEmpty(pass)) originalPasses[pass]=material.GetShaderPassEnabled(pass);
            }
            var plan=OmniMaterialShaderSwitchService.Analyze(new[] {material});
            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.Items.Count,Is.EqualTo(1),string.Join("\n",plan.Issues));
            var applied=OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(applied.Succeeded,Is.True,applied.Reason);
            Assert.That(material.shader,Is.SameAs(target));
            ValidateGraph(material);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            var loaded=AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(loaded.shader,Is.SameAs(target));
            Assert.That(loaded.rawRenderQueue,Is.EqualTo(queue));
            Assert.That(GetSerializedQueue(loaded),Is.EqualTo(queue));
            if(editWhileApplied)
            {
                loaded.SetFloat("_QueueControl",1f);
                loaded.renderQueue=3077;
                EditorUtility.SetDirty(loaded);
                AssetDatabase.SaveAssets();
            }
            var restored=OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(restored.Succeeded,Is.True,restored.Reason);
            Assert.That(AssetDatabase.AssetPathToGUID(path),Is.EqualTo(guid));
            Assert.That(loaded.shader,Is.SameAs(source));
            Assert.That(loaded.rawRenderQueue,Is.EqualTo(editWhileApplied?3077:queue));
            Assert.That(loaded.GetFloat("_QueueControl"),Is.EqualTo(editWhileApplied?1f:control));
            Assert.That(loaded.GetFloat("_QueueOffset"),Is.EqualTo(-50f));
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(loaded,out string loadedGuid,out long loadedId),Is.True);
            Assert.That((loadedGuid,loadedId),Is.EqualTo((guid,fileId)));
            Assert.That(loaded.shaderKeywords,Is.EquivalentTo(originalKeywords));
            foreach(var pass in originalPasses)
                Assert.That(loaded.GetShaderPassEnabled(pass.Key),Is.EqualTo(pass.Value),pass.Key);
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
            // SetUpが差し込んだ対（Lit→Unlit）を外してから、実際に生成した対数のLitを取得します。
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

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
            // SetUpが差し込んだ対（Lit→Unlit）を外してから、実際に生成した対数のLitを取得します。
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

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

        /// <summary>
        /// IMPORT-MATERIAL-001。適用中に変えなかったMaterialは、標準へ戻すと .mat がバイト単位で元に戻り、
        /// 同じMaterialオブジェクトのままです。古いURPで保存されたMaterial（今のShaderが宣言するPropertyの一部を
        /// 持たない）や、Shaderが宣言しないkeywordを保存したMaterial（URP 3D SampleのControlPanel_Matの_EMISSION）
        /// では、Shaderの代入やkeywordの設定でUnityが既定値のPropertyを補い、宣言の無いkeywordを落とすため、
        /// APIで戻すだけでは往復の後に追跡ファイルへ差分が残っていました（取り込み試験のTerminalで24件）。
        /// 同一性は参照の一致（Is.SameAs）ではなくEntityIdと == で見ます。Unity 6000.6.4f1では、Materialを
        /// 保存するとLoadAssetAtPathやRenderer.sharedMaterialが別のC#の包みを返すためです（中身は同じ1つ）。
        /// </summary>
        [Test]
        public void ApplyAndRevert_UntouchedMaterial_RestoresTheOriginalFileByteForByteOnTheSameMaterial()
        {
            const string UndeclaredKeyword="_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE";
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

            Material material=CreateStaleMaterial("UntouchedRoundTrip",UndeclaredKeyword,out List<string> removed);
            string path=AssetDatabase.GetAssetPath(material);
            string fullPath=Path.GetFullPath(path);
            byte[] original=File.ReadAllBytes(fullPath);
            // GetColor may hydrate default properties without modifying the saved file.
            material.GetColor("_BaseColor");
            EntityId id=material.GetEntityId();
            GameObject owner=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer renderer=owner.GetComponent<Renderer>();
            renderer.sharedMaterial=material;
            try
            {
                OmniMaterialShaderSwitchService.Result applied=OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[] { material }));
                Assert.That(applied.Succeeded,Is.True,applied.Reason);
                Assert.That(material.shader,Is.SameAs(radialLit));
                Assert.That(File.ReadAllBytes(fullPath),Is.Not.EqualTo(original));

                OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
                Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
                {
                    //.matは元とバイト単位で同じです
                    Assert.That(File.ReadAllBytes(fullPath),Is.EqualTo(original));
                    Assert.That(EditorUtility.IsDirty(material),Is.False);
                }
                {
                    //同じMaterialのままで、ロード済みSceneのRendererも同じMaterialを指します
                    Assert.That(material!=null,Is.True);
                    Assert.That(material.GetEntityId(),Is.EqualTo(id));
                    Material loaded=AssetDatabase.LoadAssetAtPath<Material>(path);
                    Assert.That(loaded.GetEntityId(),Is.EqualTo(id));
                    Assert.That(renderer.sharedMaterial.GetEntityId(),Is.EqualTo(id));
                    Assert.That(CountLoadedMaterialsAt(path),Is.EqualTo(1));
                }
                {
                    //Shader、Queue、keyword（宣言の無いものを含む）、Pass、Propertyが元へ戻ります
                    Assert.That(material.shader,Is.SameAs(this.m_Source));
                    Assert.That(GetSerializedQueue(material),Is.EqualTo(-1));
                    Assert.That(InvalidKeywords(material),Does.Contain(UndeclaredKeyword));
                    List<string> saved=SavedPropertyNames(material);
                    foreach(string name in removed)
                    {
                        Assert.That(saved,Does.Not.Contain(name));
                    }
                    Assert.That(saved.Exists(name=>name.StartsWith("_RadialGlobal_")),Is.False);
                    Assert.That(OmniMaterialShaderSwitchService.IsApplied(material),Is.False);
                }
                {
                    //その後に保存しても変わりません
                    EditorUtility.SetDirty(material);
                    AssetDatabase.SaveAssets();
                    Assert.That(File.ReadAllBytes(fullPath),Is.EqualTo(original));
                }
                {
                    //書き込みは同じ1つのMaterialに届きます（Rendererから読んでも同じ値）
                    material.SetFloat("_Smoothness",0.25f);
                    Assert.That(renderer.sharedMaterial.GetFloat("_Smoothness"),Is.EqualTo(0.25f));
                    Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path).GetFloat("_Smoothness"),Is.EqualTo(0.25f));
                }
            }
            finally
            {
                if(this.m_Store.Entries.Count>0)
                {
                    OmniMaterialShaderSwitchService.RevertAll(false);
                }
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 対数の間にMaterialが描かれても、標準へ戻すと .mat がバイト単位で元に戻ります。Unityは描くときに、
        /// Shaderが宣言していて保存されていないProperty（Radialの <c>_RadialGlobal_*</c> など）を既定値で書き足し、
        /// URPが決めるPass（MotionVectors）を有効にします。これを利用者の編集とみなすと、Scene View を開いて
        /// いるだけで上書きされなくなっていました（隔離プロジェクトのGUIのEditorで確認）。ここでは描画と、
        /// 描画が行う書き足しの両方を起こします。
        /// </summary>
        [Test]
        public void ApplyAndRevert_UntouchedMaterialRenderedWhileApplied_RestoresTheOriginalFileByteForByte()
        {
            const string UndeclaredKeyword="_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE";
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

            Material material=CreateStaleMaterial("RenderedRoundTrip",UndeclaredKeyword,out _);
            material.SetShaderPassEnabled("MotionVectors",false);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            string path=AssetDatabase.GetAssetPath(material);
            string fullPath=Path.GetFullPath(path);
            byte[] original=File.ReadAllBytes(fullPath);
            EntityId id=material.GetEntityId();
            GameObject owner=GameObject.CreatePrimitive(PrimitiveType.Cube);
            owner.transform.position=new Vector3(0f,0f,5f);
            owner.GetComponent<Renderer>().sharedMaterial=material;
            var cameraObject=new GameObject("RenderedRoundTripCamera");
            Camera camera=cameraObject.AddComponent<Camera>();
            // 描画先を専用のRenderTextureにする。既定のままだとEditorのGame Viewの大きさと合わず、
            // 「The dimensions or sample count of attachment 1 do not match RenderPass specifications」のErrorログでテストが失敗する。
            RenderTexture target=RenderTexture.GetTemporary(64,64,16);
            camera.targetTexture=target;
            try
            {
                Assert.That(OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
                Assert.That(material.shader,Is.SameAs(radialLit));
                int savedAfterApply=SavedPropertyNames(material).Count;
                {
                    //描画と、描画が行う書き足し（宣言済みPropertyの既定値、MotionVectorsの有効化）を起こします
                    camera.Render();
                    List<string> saved=SavedPropertyNames(material);
                    for(int index=0;index<radialLit.GetPropertyCount();index++)
                    {
                        string name=radialLit.GetPropertyName(index);
                        if(saved.Contains(name))
                        {
                            continue;
                        }
                        switch(radialLit.GetPropertyType(index))
                        {
                            case UnityEngine.Rendering.ShaderPropertyType.Float:
                            case UnityEngine.Rendering.ShaderPropertyType.Range:
                                material.SetFloat(name,radialLit.GetPropertyDefaultFloatValue(index));
                                break;
                            case UnityEngine.Rendering.ShaderPropertyType.Color:
                            case UnityEngine.Rendering.ShaderPropertyType.Vector:
                                material.SetVector(name,radialLit.GetPropertyDefaultVectorValue(index));
                                break;
                        }
                    }
                    material.SetShaderPassEnabled("MotionVectors",true);
                    EditorUtility.SetDirty(material);
                    AssetDatabase.SaveAssets();
                    Assert.That(SavedPropertyNames(material).Count,Is.GreaterThan(savedAfterApply),
                        "The Radial Shader must declare Properties the applied Material does not save.");
                }

                OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
                Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
                Assert.That(File.ReadAllBytes(fullPath),Is.EqualTo(original));
                Assert.That(material.GetEntityId(),Is.EqualTo(id));
                Assert.That(material.shader,Is.SameAs(this.m_Source));
                Assert.That(material.GetShaderPassEnabled("MotionVectors"),Is.False);
                Assert.That(InvalidKeywords(material),Does.Contain(UndeclaredKeyword));
            }
            finally
            {
                if(this.m_Store.Entries.Count>0)
                {
                    OmniMaterialShaderSwitchService.RevertAll(false);
                }
                camera.targetTexture=null;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 適用中に利用者がMaterialを編集していたら、適用前の保存内容では上書きせず、編集を残します。
        /// 判定は適用直後の保存内容との一致で、1か所でも違えばAPIで戻すだけにします。
        /// </summary>
        [Test]
        public void ApplyAndRevert_MaterialEditedWhileApplied_KeepsTheEditInsteadOfTheSavedForm()
        {
            const string UndeclaredKeyword="_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE";
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

            Material material=CreateStaleMaterial("EditedRoundTrip",UndeclaredKeyword,out _);
            string path=AssetDatabase.GetAssetPath(material);
            EntityId id=material.GetEntityId();
            Color originalColor=material.GetColor("_BaseColor");
            var editedColor=new Color(0.8f,0.1f,0.2f,1f);
            Assert.That(originalColor,Is.Not.EqualTo(editedColor));

            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            material.SetColor("_BaseColor",editedColor);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();

            OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            Assert.That(material.GetEntityId(),Is.EqualTo(id));
            Assert.That(material.shader,Is.SameAs(this.m_Source));
            AssertColor(material.GetColor("_BaseColor"),editedColor);
            AssertColor(AssetDatabase.LoadAssetAtPath<Material>(path).GetColor("_BaseColor"),editedColor);
            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material),Is.False);
        }

        /// <summary>
        /// 適用前の保存内容（EditorJsonUtility.ToJson）はShaderとTextureの参照をinstance IDで持ち、Editorを開き直すと無効になる。
        /// 台帳に残った記録が別のEditorの起動のものなら、上書きせずAPIで戻し、Shaderを壊さない（nullのピンクにしない）。
        /// </summary>
        [Test]
        public void ApplyAndRevert_RecordFromAnotherEditorSession_FallsBackToTheApiRestoreWithoutBreakingReferences()
        {
            const string UndeclaredKeyword="_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE";
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);

            Material material=CreateStaleMaterial("OtherSessionRoundTrip",UndeclaredKeyword,out _);
            string path=AssetDatabase.GetAssetPath(material);
            Color originalColor=material.GetColor("_BaseColor");
            byte[] originalBytes=File.ReadAllBytes(Path.GetFullPath(path));

            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1));
            OmniMaterialShaderMappingStore.Entry entry=this.m_Store.Entries[0];
            Assert.That(entry.OriginalStateJson,Is.Not.Empty);
            Assert.That(entry.OriginalStateSession,Is.EqualTo(OmniMaterialShaderSwitchService.CurrentEditorSession()),
                "記録は今のEditorの起動の識別子で書かれる");

            // Editorを開き直した後の台帳を再現する（instance IDが失効した記録）。
            entry.OriginalStateSession="another-editor-session";
            OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            Assert.That(material.shader,Is.SameAs(this.m_Source),"Shaderの参照が壊れていない");
            AssertColor(material.GetColor("_BaseColor"),originalColor);
            Assert.That(File.ReadAllBytes(Path.GetFullPath(path)),Is.EqualTo(originalBytes));
            Material saved=AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(saved.shader,Is.SameAs(this.m_Source));
            Assert.That(InvalidKeywords(saved),Does.Contain(UndeclaredKeyword),"Editor再起動後も元の未宣言keywordを保存する");
            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material),Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyAndRevert_KeywordEditPreservesOriginalUndeclaredKeyword(bool anotherSession)
        {
            const string UndeclaredKeyword="_OMNI_TEST_KEYWORD_THE_SHADER_DOES_NOT_DECLARE";
            OmniShaderCatalogResolver.ResetForTests();
            Shader radialLit=RadialTestShaders.Load("Shaders/Lit.shader");
            OmniShaderCatalogResolver.SetPairForTests(this.m_Source,radialLit);
            Material material=CreateStaleMaterial("KeywordEditedRoundTrip",UndeclaredKeyword,out _);
            string path=AssetDatabase.GetAssetPath(material);
            Assert.That(OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[] { material })).Succeeded,Is.True);
            var entry=this.m_Store.Entries[0];
            Assert.That(System.Array.IndexOf(entry.AppliedKeywords,"_ALPHATEST_ON"),Is.LessThan(0));
            material.SetFloat("_AlphaClip",1f);
            material.EnableKeyword("_ALPHATEST_ON");
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(material.IsKeywordEnabled("_ALPHATEST_ON"),Is.True);
            if(anotherSession) entry.OriginalStateSession="another-editor-session";
            OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
            Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
            Material saved=AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(saved.shader,Is.SameAs(this.m_Source));
            Assert.That(saved.IsKeywordEnabled("_ALPHATEST_ON"),Is.True,"適用中に追加したkeywordを維持する");
            Assert.That(InvalidKeywords(saved),Does.Contain(UndeclaredKeyword),"元からあった未宣言keywordも維持する");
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
        public void SceneRestore_PreservesDiagnosticReferencedByAnUnloadedScene()
        {
            using var scenes = new DiagnosticScenePair(TestRoot);
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(unsupported,Is.Not.Null);
            Material original=CreateMaterial("SharedBetweenScenes",unsupported);
            Renderer first=scenes.AddRenderer(scenes.First,original);
            Renderer second=scenes.AddRenderer(scenes.Second,original);

            OmniMaterialShaderSwitchService.Result applied=OmniMaterialShaderSwitchService.Apply(
                OmniMaterialShaderSwitchService.Analyze(new[]{original}));
            Assert.That(applied.Succeeded,Is.True,applied.Reason);
            Material diagnostic=first.sharedMaterial;
            Assert.That(diagnostic,Is.Not.SameAs(original));
            Assert.That(second.sharedMaterial,Is.SameAs(diagnostic));
            scenes.SaveAndUnloadSecond();

            OmniMaterialShaderSwitchService.Result restored=OmniMaterialShaderSwitchService.RevertLoadedScenes(false);
            Assert.That(restored.Succeeded,Is.True,restored.Reason);
            Assert.That(first.sharedMaterial,Is.SameAs(original));
            Assert.That(OmniMaterialShaderSwitchService.TryGetManagedDiagnostic(original,out _,out _,out _),Is.True);
            Assert.That(RadialRenderingSwitch.RemainingRadialMaterialPaths(
                OmniMaterialScanner.ScanUsedInActiveScene()),Does.Not.Contain(AssetDatabase.GetAssetPath(original)));
            Assert.That(scenes.ReopenSecond().sharedMaterial,Is.SameAs(diagnostic));
            Assert.That(RadialRenderingSwitch.RemainingRadialMaterialPaths(
                OmniMaterialScanner.ScanUsedInActiveScene()),Does.Contain(AssetDatabase.GetAssetPath(original)));
            Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));

            restored=OmniMaterialShaderSwitchService.RevertLoadedScenes(false);
            Assert.That(restored.Succeeded,Is.True,restored.Reason);
            Assert.That(scenes.Second.GetRootGameObjects()[0].GetComponent<Renderer>().sharedMaterial,
                Is.SameAs(original));
            scenes.SaveBoth();
            Assert.That(OmniMaterialShaderSwitchService.RevertAll(false).Succeeded,Is.True);
            Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
        }

        private sealed class DiagnosticScenePair:System.IDisposable
        {
            private readonly string firstPath;
            private readonly string secondPath;
            internal UnityEngine.SceneManagement.Scene First { get; }
            internal UnityEngine.SceneManagement.Scene Second { get; private set; }

            internal DiagnosticScenePair(string folder)
            {
                this.firstPath=folder+"/First.unity";
                this.secondPath=folder+"/Second.unity";
                this.First=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                this.Second=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            }

            internal Renderer AddRenderer(UnityEngine.SceneManagement.Scene scene,Material material)
            {
                GameObject obj=GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(obj,scene);
                Renderer renderer=obj.GetComponent<Renderer>();
                renderer.sharedMaterial=material;
                return renderer;
            }

            internal void SaveBoth()
            {
                Assert.That(EditorSceneManager.SaveScene(this.First,this.firstPath),Is.True);
                Assert.That(EditorSceneManager.SaveScene(this.Second,this.secondPath),Is.True);
            }

            internal void SaveAndUnloadSecond()
            {
                this.SaveBoth();
                Assert.That(EditorSceneManager.CloseScene(this.Second,true),Is.True);
            }

            internal Renderer ReopenSecond()
            {
                this.Second=EditorSceneManager.OpenScene(this.secondPath,OpenSceneMode.Additive);
                return this.Second.GetRootGameObjects()[0].GetComponent<Renderer>();
            }

            public void Dispose()
            {
                if(this.Second.IsValid()&&this.Second.isLoaded){
                    EditorSceneManager.CloseScene(this.Second,true);
                }
                if(this.First.IsValid()&&this.First.isLoaded){
                    EditorSceneManager.CloseScene(this.First,true);
                }
                AssetDatabase.DeleteAsset(this.secondPath);
                AssetDatabase.DeleteAsset(this.firstPath);
                OmniMaterialShaderSwitchService.RevertAll(false);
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
            OmniShaderCatalogResolver.SetPairForTests(builtIn.shader,this.m_Target);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });

            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.Items,Is.Empty);
            Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1));
            Assert.That(plan.BuiltInItems[0].OriginalMaterial,Is.SameAs(builtIn));
            Assert.That(plan.BuiltInItems[0].TargetShader,Is.SameAs(this.m_Target));
        }

        [Test]
        public void Analyze_BuiltInParticleMaterialIsPlannedThroughUrpUpgradeNotDiagnostic()
        {
            Material builtIn=AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
            Assert.That(builtIn,Is.Not.Null);
            Assert.That(builtIn.shader.name,Is.EqualTo("Particles/Standard Unlit"));
            Shader urpParticlesUnlit=Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Assert.That(urpParticlesUnlit,Is.Not.Null);
            OmniShaderCatalogResolver.SetPairForTests(urpParticlesUnlit,this.m_Target);

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });

            Assert.That(plan.IsApplicable,Is.True,string.Join("\n",plan.Issues));
            Assert.That(plan.DiagnosticItems,Is.Empty);
            Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1));
            Assert.That(plan.BuiltInItems[0].OriginalMaterial,Is.SameAs(builtIn));
            Assert.That(plan.BuiltInItems[0].TargetShader,Is.SameAs(this.m_Target));
            Assert.That(plan.BuiltInItems[0].UsesUrpUpgrade,Is.True);
        }

        [Test]
        public void Apply_BuiltInParticleMaterialUpgradesManagedCopyAndKeepsOriginalUntouched()
        {
            Material builtIn=AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
            Shader originalShader=builtIn.shader;
            Shader urpParticlesUnlit=Shader.Find("Universal Render Pipeline/Particles/Unlit");
            OmniShaderCatalogResolver.SetPairForTests(urpParticlesUnlit,this.m_Target);
            GameObject holder=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer renderer=holder.GetComponent<Renderer>();
            renderer.sharedMaterial=builtIn;
            try
            {
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });
                Assert.That(plan.BuiltInItems,Has.Count.EqualTo(1),string.Join("\n",plan.Issues));

                OmniMaterialShaderSwitchService.Result applied=
                    OmniMaterialShaderSwitchService.Apply(plan);
                Assert.That(applied.Succeeded,Is.True,applied.Reason);
                Material managed=renderer.sharedMaterial;
                Assert.That(managed,Is.Not.SameAs(builtIn));
                Assert.That(managed.shader,Is.SameAs(this.m_Target));
                Assert.That(builtIn.shader,Is.SameAs(originalShader),
                    "The original built-in Material must not be modified.");

                OmniMaterialShaderSwitchService.Result restored=
                    OmniMaterialShaderSwitchService.RevertAll(false);
                Assert.That(restored.Succeeded,Is.True,restored.Reason);
                Assert.That(renderer.sharedMaterial,Is.SameAs(builtIn));
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(holder);
            }
        }

        [Test]
        public void ReconcileLedger_ReleasesDiagnosticOnlyWhenItsCauseIsResolvedThenConvertsAgain()
        {
            Material builtIn=AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
            Shader urpParticlesUnlit=Shader.Find("Universal Render Pipeline/Particles/Unlit");
            GameObject holder=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer renderer=holder.GetComponent<Renderer>();
            renderer.sharedMaterial=builtIn;
            var details=new List<string>();
            try
            {
                // 対数版が登録されていない間は診断表示になる。
                OmniMaterialShaderSwitchService.Plan diagnosticPlan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });
                Assert.That(diagnosticPlan.DiagnosticItems,Has.Count.EqualTo(1));
                Assert.That(OmniMaterialShaderSwitchService.Apply(diagnosticPlan).Succeeded,Is.True);
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));

                // 原因が残っている間は、記録を外さず何も変えない。
                Assert.That(OmniMaterialShaderSwitchService.ReconcileLedger(
                    new[] { builtIn },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,details),
                    Is.Zero);
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));
                Assert.That(renderer.sharedMaterial,Is.Not.SameAs(builtIn));

                // 変換器の側が直って変換できるようになったら、記録を外して元の参照へ戻す。
                OmniShaderCatalogResolver.SetPairForTests(urpParticlesUnlit,this.m_Target);
                Assert.That(OmniMaterialShaderSwitchService.ReconcileLedger(
                    new[] { builtIn },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,details),
                    Is.EqualTo(1));
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
                Assert.That(renderer.sharedMaterial,Is.SameAs(builtIn));

                OmniMaterialShaderSwitchService.Plan convertPlan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { builtIn });
                Assert.That(convertPlan.DiagnosticItems,Is.Empty);
                Assert.That(convertPlan.BuiltInItems,Has.Count.EqualTo(1));
                Assert.That(OmniMaterialShaderSwitchService.Apply(convertPlan).Succeeded,Is.True);
                Assert.That(renderer.sharedMaterial.shader,Is.SameAs(this.m_Target));
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(holder);
            }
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

        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8_PBRLit.shadergraph","Lit")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Fullscreen Basic URP.shadergraph","Fullscreen")]
        public void ApplyAndRevert_ImportedGraphMaterialSurvivesSourceReimport(string template,string label)
        {
            const string graphRoot="Assets/Developer/Tests/Temp/ImportedGraphMaterials";
            AssetDatabase.DeleteAsset(graphRoot);
            EnsureFolder(graphRoot);
            string graphPath=graphRoot+"/"+label+".shadergraph";
            Assert.That(AssetDatabase.CopyAsset(template,graphPath),Is.True,template);
            AssetDatabase.ImportAsset(graphPath,ImportAssetOptions.ForceSynchronousImport);
            Material embedded=null;
            foreach(Object asset in AssetDatabase.LoadAllAssetsAtPath(graphPath))
            {
                if(asset is Material material)
                {
                    embedded=material;
                    break;
                }
            }
            Assert.That(embedded,Is.Not.Null,graphPath);
            Assert.That(AssetDatabase.IsSubAsset(embedded),Is.True);
            Assert.That(AssetDatabase.GetAssetPath(embedded.shader),Is.EqualTo(graphPath));
            OmniShaderCatalogResolver.SetPairForTests(embedded.shader,this.m_Target);
            GameObject first=GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject second=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer firstRenderer=first.GetComponent<Renderer>();
            Renderer secondRenderer=second.GetComponent<Renderer>();
            firstRenderer.sharedMaterial=embedded;
            secondRenderer.sharedMaterial=embedded;
            string managedPath=string.Empty;
            try
            {
                OmniMaterialShaderSwitchService.Result applied=OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[] { embedded }));
                Assert.That(applied.Succeeded,Is.True,applied.Reason);
                Material managed=firstRenderer.sharedMaterial;
                Assert.That(managed,Is.Not.SameAs(embedded),"Importerの既定Materialをその場で変更してはいけません。");
                managedPath=AssetDatabase.GetAssetPath(managed);
                Assert.That(Path.GetExtension(managedPath),Is.EqualTo(".mat"));
                Assert.That(secondRenderer.sharedMaterial,Is.SameAs(managed),"共有参照は一つの管理Materialへ置き換えます。");
                Assert.That(AssetDatabase.GetAssetPath(embedded.shader),Is.EqualTo(graphPath));
                string reason;
                Assert.That(OmniMaterialScanner.TryGetWritableProjectMaterial(embedded,graphPath,out reason),Is.True,reason);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(graphPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(managedPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                Material reloaded=AssetDatabase.LoadAssetAtPath<Material>(managedPath);
                Assert.That(reloaded.shader,Is.SameAs(this.m_Target),"再読込後も変換先Shaderを維持します。");
                Assert.That(firstRenderer.sharedMaterial,Is.SameAs(reloaded));
                OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertLoadedScenes(false);
                Assert.That(reverted.Succeeded,Is.True,reverted.Reason);
                Assert.That(AssetDatabase.GetAssetPath(firstRenderer.sharedMaterial),Is.EqualTo(graphPath));
                Assert.That(AssetDatabase.GetAssetPath(firstRenderer.sharedMaterial.shader),Is.EqualTo(graphPath));
                Assert.That(secondRenderer.sharedMaterial,Is.SameAs(firstRenderer.sharedMaterial));
            }
            finally
            {
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
                if(!string.IsNullOrEmpty(managedPath))
                {
                    AssetDatabase.DeleteAsset(managedPath);
                }
                AssetDatabase.DeleteAsset(graphRoot);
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
            Assert.That(standardEntry.RadialState,Is.EqualTo(RadialVersionState.ConvertedUrpUnused));
            Assert.That(radialEntry,Is.Not.Null);
            Assert.That(radialEntry.ShaderUsage,Is.EqualTo(MaterialShaderUsageKind.UrpRadial));
            Assert.That(radialEntry.RadialState,Is.EqualTo(RadialVersionState.ConvertedUrpInUse));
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

        /// <summary>
        /// 診断表示にしたあと、利用者が原因（Original の Shader）を直した記録は古い。残すと、直した Material が通常に
        /// 変換されても台帳だけが残り、Player Build が「診断表示が未復元」で止まる（Boat Attack の受入で再現）。
        /// </summary>
        [Test]
        public void ReconcileLedger_DiagnosticCauseFixed_SceneReferencesOriginal_RetiresTheStaleRecord()
        {
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(unsupported,Is.Not.Null);
            Material original=CreateMaterial("DiagnosticCauseFixed",unsupported);
            GameObject cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer renderer=cube.GetComponent<Renderer>();
            renderer.sharedMaterial=original;
            try
            {
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { original });
                Assert.That(plan.DiagnosticItems,Has.Count.EqualTo(1),string.Join("\n",plan.Issues));
                Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded,Is.True);
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));

                // 利用者が原因を直す（Material の Shader を URP の Shader へ替える）。Scene は元の Material を参照している。
                original.shader=this.m_Source;
                renderer.sharedMaterial=original;
                EditorUtility.SetDirty(original);

                var details=new List<string>();
                int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                    new[] { original },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,details);

                Assert.That(reconciled,Is.EqualTo(1),"the stale diagnostic record is retired");
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
                OmniMaterialShaderSwitchService.Plan again=
                    OmniMaterialShaderSwitchService.Analyze(new[] { original });
                Assert.That(again.Items,Has.Count.EqualTo(1),string.Join("\n",again.Issues));
                Assert.That(OmniMaterialShaderSwitchService.Apply(again).Succeeded,Is.True);
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty,"no diagnostic ledger entry remains after the re-switch");
                Assert.That(this.m_Store.Entries,Has.Count.EqualTo(1));
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(cube);
            }
        }

        /// <summary>シーンが管理の診断 Material を参照したまま Original の Shader だけを直した場合も、参照を戻して記録を退役させる。</summary>
        [Test]
        public void ReconcileLedger_DiagnosticCauseFixed_SceneStillReferencesManaged_RestoresTheReference()
        {
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Material original=CreateMaterial("DiagnosticCauseFixedManaged",unsupported);
            GameObject cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Renderer renderer=cube.GetComponent<Renderer>();
            renderer.sharedMaterial=original;
            try
            {
                Assert.That(OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[] { original })).Succeeded,Is.True);
                Assert.That(renderer.sharedMaterial,Is.Not.SameAs(original),"the scene references the managed diagnostic Material");

                original.shader=this.m_Source;
                EditorUtility.SetDirty(original);
                int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                    new[] { original },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

                Assert.That(reconciled,Is.EqualTo(1));
                Assert.That(this.m_Store.DiagnosticReplacements,Is.Empty);
                Material after=renderer.sharedMaterial;
                Assert.That(after==original,Is.True,
                    "the reference goes back to the original Material: after id="+after.GetEntityId()+" path='"+
                    AssetDatabase.GetAssetPath(after)+"' shader="+after.shader.name+
                    " / original id="+original.GetEntityId()+" path='"+AssetDatabase.GetAssetPath(original)+"'");
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(cube);
            }
        }

        /// <summary>意図した失敗は維持する: 原因（Original の Shader）が変わらない診断の記録は、整理しても残る。</summary>
        [Test]
        public void ReconcileLedger_DiagnosticCauseNotFixed_KeepsTheRecord()
        {
            Shader unsupported=Shader.Find("Legacy Shaders/Diffuse");
            Material original=CreateMaterial("DiagnosticCauseRemains",unsupported);
            GameObject cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.GetComponent<Renderer>().sharedMaterial=original;
            try
            {
                Assert.That(OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[] { original })).Succeeded,Is.True);

                int reconciled=OmniMaterialShaderSwitchService.ReconcileLedger(
                    new[] { original },OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes,null);

                Assert.That(reconciled,Is.Zero);
                Assert.That(this.m_Store.DiagnosticReplacements,Has.Count.EqualTo(1));
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(cube);
            }
        }

        private const string FixtureFolder="Assets/Developer/Tests/Fixtures/CustomShaders/";

        /// <summary>
        /// 変換器が 1 つの Pass にもワープを注入できなかった Shader（Scene の深度を読む水の Shader など）は、生成物が Radial の契約を
        /// 宣言しない。そのまま切り替えると「切替は完了するが、ワープされないまま描かれる（Scene BRG は拒否する）」状態になる
        /// （Boat Attack の水で再現）。切替の入口で診断表示へ回す。
        /// </summary>
        [Test]
        public void Analyze_GeneratedShaderWithoutRadialContract_GoesToDiagnostic()
        {
            string fixture=FixtureFolder+"B_ManualClipMulVp.shader";
            Shader source=AssetDatabase.LoadAssetAtPath<Shader>(fixture);
            Assert.That(source,Is.Not.Null,fixture);
            string generatedPath=RadialMaterialConverter.GetOmniOutputPath(fixture);
            try
            {
                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(
                        source,true,out Shader generated,out _,out string generateReason),Is.True,generateReason);
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(generated),Is.False,
                    "B injects the warp into no pass, so the generated Shader has no Radial contract");

                Material material=CreateMaterial("NoContract",source);
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { material });

                Assert.That(plan.Items,Is.Empty,"no normal switch to a Shader the Scene BRG would refuse");
                Assert.That(plan.DiagnosticItems,Has.Count.EqualTo(1),string.Join("\n",plan.Issues));
                Assert.That(plan.DiagnosticItems[0].FailureReason,Does.Contain("_RadialGlobal_UseRadialTransform"));
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
            }
        }

        /// <summary>対照: ワープを注入できる Shader は、従来どおり通常の切替になる（契約の検査が過剰に止めない）。</summary>
        [Test]
        public void Analyze_GeneratedShaderWithRadialContract_StaysANormalSwitch()
        {
            string fixture=FixtureFolder+"A_CleanUnlit.shader";
            Shader source=AssetDatabase.LoadAssetAtPath<Shader>(fixture);
            Assert.That(source,Is.Not.Null,fixture);
            string generatedPath=RadialMaterialConverter.GetOmniOutputPath(fixture);
            try
            {
                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(
                        source,true,out Shader generated,out _,out string generateReason),Is.True,generateReason);
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(generated),Is.True);

                Material material=CreateMaterial("WithContract",source);
                OmniMaterialShaderSwitchService.Plan plan=
                    OmniMaterialShaderSwitchService.Analyze(new[] { material });

                Assert.That(plan.DiagnosticItems,Is.Empty,string.Join("\n",plan.Issues));
                Assert.That(plan.Items,Has.Count.EqualTo(1));
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
            }
        }

        /// <summary>
        /// Scene に埋め込まれた Material（'(Instance)'）は、切替を止める（Fail Closed）。止める理由と直し方が分かる文にする。
        /// 使用箇所の行は、資産パスが空でも、どの Material か名前で分かる。
        /// </summary>
        [Test]
        public void Analyze_SceneEmbeddedMaterial_MessageSaysWhyAndHowToFix()
        {
            string previousLocale=Omni.Localization.OmniL10n.CurrentLocale;
            Omni.Localization.OmniL10n.SetLocale("en");
            Material embedded=new Material(this.m_Source){name="Lit (Instance)"};
            GameObject cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.GetComponent<Renderer>().sharedMaterial=embedded;
            try
            {
                OmniMaterialShaderSwitchService.Plan plan=OmniMaterialShaderSwitchService.AnalyzeLoadedScenes();

                Assert.That(plan.IsApplicable,Is.False,"an embedded Material still stops the switch (Fail Closed)");
                string issues=string.Join("\n",plan.HardIssues);
                Assert.That(issues,Does.Contain("Material is not a persistent asset: Lit (Instance)"));
                Assert.That(issues,Does.Contain("embedded in the Scene"),issues);
                Assert.That(issues,Does.Contain("Assign a Material asset"),issues);
                string usage=string.Join("\n",plan.LoadedUsageLocations);
                Assert.That(usage,Does.Contain("Scene-embedded Material 'Lit (Instance)'"),usage);
            }
            finally
            {
                Omni.Localization.OmniL10n.SetLocale(previousLocale);
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(embedded);
            }
        }

        [Test]
        public void LoadedScenePlan_ReportsSavedPrefabUsageWhenRequestedOrBlocked()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Assert.That(UnityEngine.SceneManagement.SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(scene.path, Is.Empty);
            Material material = CreateMaterial("UsageWitness", this.m_Source);
            string materialPath = AssetDatabase.GetAssetPath(material);
            string prefabPath = TestRoot + "/UsageWitness.prefab";
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            UniversalRenderPipelineAsset pipeline = UniversalRenderPipelineAsset.Create(renderer);
            try
            {
                cube.GetComponent<Renderer>().sharedMaterial = material;
                Assert.That(PrefabUtility.SaveAsPrefabAsset(cube, prefabPath) != null, Is.True);
                OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(pipeline);
                using (RadialSwitchSceneScope.Limit(new[] { scene }))
                {
                    Assert.That(OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials().SetEquals(new[] { material }), Is.True);
                    string expectedUsage = prefabPath + " -> " + materialPath;
                    const string projectUsageScope = "Project Scene and Prefab dependencies";

                    // 通常の切替と確認画面では、同じ材質を解析し、保存済み資産の参照元までは調べません。
                    foreach (OmniMaterialShaderSwitchService.Plan plan in new[]
                    {
                        OmniMaterialShaderSwitchService.PrepareLoadedScenesForSwitch(),
                        OmniMaterialShaderSwitchService.AnalyzeLoadedScenesForReview(),
                    })
                    {
                        Assert.That(plan.IsApplicable, Is.True, string.Join("\n", plan.HardIssues));
                        Assert.That(plan.Items, Has.Count.EqualTo(1));
                        Assert.That(plan.Items[0].Material == material, Is.True);
                        Assert.That(plan.UsageLocations, Is.Empty);
                        Assert.That(plan.UninvestigatedScopes, Does.Contain(projectUsageScope));
                    }

                    // 公開APIで明示的に計画を取得すると、従来どおり保存済みPrefabの参照元を返します。
                    OmniMaterialShaderSwitchService.Plan detailed = OmniMaterialShaderSwitchService.PrepareLoadedScenes();
                    Assert.That(detailed.UsageLocations, Does.Contain(expectedUsage));
                    Assert.That(detailed.InvestigatedScopes, Does.Contain(projectUsageScope));

                    // 永続Materialの台帳と現在のShaderを競合させ、失敗時の参照元も同じ経路で確かめます。
                    this.m_Store.Add(new OmniMaterialShaderMappingStore.Entry
                    {
                        Material = material,
                        OriginalShader = this.m_Source,
                        OmniShader = this.m_Target,
                    });
                    OmniMaterialShaderSwitchService.Plan blocked = OmniMaterialShaderSwitchService.PrepareLoadedScenesForSwitch();
                    Assert.That(blocked.IsApplicable, Is.False);
                    Assert.That(blocked.LoadedUsageLocations, Is.Not.Empty);
                    Assert.That(blocked.UsageLocations, Does.Contain(expectedUsage));
                }
            }
            finally
            {
                OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(null);
                Object.DestroyImmediate(pipeline);
                Object.DestroyImmediate(renderer);
                Object.DestroyImmediate(cube);
            }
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

        /// <summary>固有のFeature型名に依存せず、公開/非公開/配列のMaterial参照を走査する試験用Feature。</summary>
        public sealed class CustomFeature : ScriptableRendererFeature
        {
            public Material primary;
            [SerializeField] private Material[] m_Additional;
            public void SetAdditional(Material material) { m_Additional = new[] { material }; }
            public override void Create() { }
            public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data) { }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LoadedSceneScope_IncludesOnlyActiveCustomFeatureMaterials(bool active)
        {
            var owned = new List<Object>();
            var previousQuality = QualitySettings.renderPipeline;
            var previousDefault = GraphicsSettings.defaultRenderPipeline;
            try
            {
                var pipeline = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                var feature = ScriptableObject.CreateInstance<CustomFeature>();
                var primary = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                var additional = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                owned.AddRange(new Object[] { pipeline, renderer, feature, primary, additional });
                feature.primary = primary;
                feature.SetAdditional(additional);
                feature.SetActive(active);
                renderer.rendererFeatures.Add(feature);
                using (var serialized = new SerializedObject(pipeline))
                {
                    var renderers = serialized.FindProperty("m_RendererDataList");
                    renderers.arraySize = 1;
                    renderers.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                GraphicsSettings.defaultRenderPipeline = pipeline;
                QualitySettings.renderPipeline = pipeline;
                HashSet<Material> collected = OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials();
                Assert.That(collected.Contains(primary), Is.EqualTo(active), "Custom Feature primary Material scope");
                Assert.That(collected.Contains(additional), Is.EqualTo(active), "Serialized private array Material scope");
                Assert.That(collected.Contains(null), Is.False);
            }
            finally
            {
                QualitySettings.renderPipeline = previousQuality;
                GraphicsSettings.defaultRenderPipeline = previousDefault;
                for (int index = owned.Count - 1; index >= 0; index--)
                {
                    Object.DestroyImmediate(owned[index]);
                }
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CollectLoadedSceneMaterials_FullscreenPassScope(bool active)
        {
            var owned=new List<Object>();
            var previousQuality=QualitySettings.renderPipeline;
            var previousDefault=UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            try
            {
                var pipeline=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>();
                owned.Add(pipeline);
                var serialized=new SerializedObject(pipeline);
                var renderers=serialized.FindProperty("m_RendererDataList");
                Assert.That(renderers,Is.Not.Null);
                renderers.arraySize=2;
                var expected=new List<Material>();
                var excluded=new List<Material>();
                for(int index=0;index<2;index++)
                {
                    var renderer=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.UniversalRendererData>();
                    owned.Add(renderer);
                    renderers.GetArrayElementAtIndex(index).objectReferenceValue=renderer;
                    foreach(bool enabled in new[] { true,false })
                    {
                        var material=new Material(this.m_Source);
                        owned.Add(material);
                        var feature=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.FullScreenPassRendererFeature>();
                        owned.Add(feature);
                        feature.passMaterial=material;
                        feature.SetActive(active&&enabled);
                        renderer.rendererFeatures.Add(feature);
                        if(active&&enabled)
                        {
                            expected.Add(material);
                        }
                        else
                        {
                            excluded.Add(material);
                        }
                    }
                    var empty=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.FullScreenPassRendererFeature>();
                    owned.Add(empty);
                    empty.SetActive(true);
                    renderer.rendererFeatures.Add(empty);
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline=pipeline;
                QualitySettings.renderPipeline=pipeline;

                HashSet<Material> collected=OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials();
                foreach(Material material in expected)
                {
                    Assert.That(collected.Contains(material),Is.True,
                        "Scene switching must include depth-dependent fullscreen effects.");
                }
                foreach(Material material in excluded)
                {
                    Assert.That(collected.Contains(material),Is.False);
                }
                Assert.That(collected.Contains(null),Is.False);
            }
            finally
            {
                QualitySettings.renderPipeline=previousQuality;
                UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline=previousDefault;
                for(int index=owned.Count-1;index>=0;index--)
                {
                    Object.DestroyImmediate(owned[index]);
                }
            }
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

        /// <summary>
        /// 古いURPで保存された形のMaterialを作ります。今のShaderが宣言するFloat Propertyのうち既定値のものを
        /// 最大3件外し（URPの版が上がって増えたPropertyに当たる）、Shaderが宣言しないkeywordを
        /// <c>m_InvalidKeywords</c>へ足して読み込み直します。読み込み直した後に保存し直しても .mat が
        /// 変わらないこと（差分が切替で生まれること）も確かめます。
        /// </summary>
        private Material CreateStaleMaterial(string name,string undeclaredKeyword,out List<string> removed)
        {
            Material material=CreateMaterial(name,this.m_Source);
            // URPは新しいMaterialの取り込みでAssetVersionのsub-assetを足します（未保存）。先に保存してファイルへ
            // 含めます。含めないと、書き換えた後の取り込みでまた足され、保存し直すだけでファイルが変わります。
            AssetDatabase.SaveAssets();
            string path=AssetDatabase.GetAssetPath(material);
            string fullPath=Path.GetFullPath(path);
            removed=WriteStaleSerialization(fullPath,this.m_Source,undeclaredKeyword);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
            material=AssetDatabase.LoadAssetAtPath<Material>(path);
            byte[] original=File.ReadAllBytes(fullPath);
            Assert.That(removed,Is.Not.Empty);
            List<string> saved=SavedPropertyNames(material);
            foreach(string removedName in removed)
            {
                Assert.That(saved,Does.Not.Contain(removedName));
            }
            Assert.That(InvalidKeywords(material),Does.Contain(undeclaredKeyword));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(fullPath),Is.EqualTo(original),
                "Re-saving the untouched Material changed it, so the difference is not made by the switch.");
            return material;
        }

        private static List<string> WriteStaleSerialization(string fullPath,Shader shader,string undeclaredKeyword)
        {
            string text=File.ReadAllText(fullPath,new UTF8Encoding(false));
            string newline=text.Contains("\r\n")?"\r\n":"\n";
            var lines=new List<string>(text.Split(new[] { newline },System.StringSplitOptions.None));
            var removed=new List<string>();
            bool inFloats=false;
            for(int index=0;index<lines.Count&&removed.Count<3;index++)
            {
                string line=lines[index];
                if(line=="    m_Floats:")
                {
                    inFloats=true;
                    continue;
                }
                if(!line.StartsWith("    - "))
                {
                    inFloats=false;
                }
                int colon=line.IndexOf(':');
                if(!inFloats||colon<=6)
                {
                    continue;
                }
                string name=line.Substring(6,colon-6);
                int propertyIndex=shader.FindPropertyIndex(name);
                if(propertyIndex<0)
                {
                    continue;
                }
                UnityEngine.Rendering.ShaderPropertyType type=shader.GetPropertyType(propertyIndex);
                if(type!=UnityEngine.Rendering.ShaderPropertyType.Float&&
                    type!=UnityEngine.Rendering.ShaderPropertyType.Range)
                {
                    continue;
                }
                if(!float.TryParse(line.Substring(colon+1).Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,
                        out float value)||
                    value!=shader.GetPropertyDefaultFloatValue(propertyIndex))
                {
                    continue;
                }
                lines.RemoveAt(index);
                index--;
                removed.Add(name);
            }
            int invalid=lines.IndexOf("  m_InvalidKeywords: []");
            Assert.That(invalid,Is.GreaterThanOrEqualTo(0),"The new Material must have an empty m_InvalidKeywords line.");
            lines[invalid]="  m_InvalidKeywords:";
            lines.Insert(invalid+1,"  - "+undeclaredKeyword);
            File.WriteAllText(fullPath,string.Join(newline,lines),new UTF8Encoding(false));
            return removed;
        }

        private static List<string> InvalidKeywords(Material material)
        {
            var keywords=new List<string>();
            SerializedProperty array=new SerializedObject(material).FindProperty("m_InvalidKeywords");
            for(int index=0;array!=null&&index<array.arraySize;index++)
            {
                keywords.Add(array.GetArrayElementAtIndex(index).stringValue);
            }
            return keywords;
        }

        /// <summary>そのパスの資産として読み込まれているMaterialの数です（同じ資産の2つ目が生まれていないことを見ます）。</summary>
        private static int CountLoadedMaterialsAt(string path)
        {
            int count=0;
            foreach(Material loaded in Resources.FindObjectsOfTypeAll<Material>())
            {
                if(string.Equals(AssetDatabase.GetAssetPath(loaded),path,System.StringComparison.Ordinal))
                {
                    count++;
                }
            }
            return count;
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
