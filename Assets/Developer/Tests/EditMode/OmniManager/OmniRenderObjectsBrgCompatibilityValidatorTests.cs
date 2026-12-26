using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.BatchRendering;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>URP Render Objects の override pass と Scene BRG の互換性を検証します。</summary>
    [TestFixture]
    public sealed class OmniRenderObjectsBrgCompatibilityValidatorTests
    {
        private const string StencilShaderPath =
            "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
        private const string StencilPassPath =
            "Assets/Omni/Core/Runtime/Sharders/RadialStencilPass.hlsl";

        [Test]
        public void CustomStencilOnly_DefinesNativeAndDotsRadialPaths()
        {
            string shaderSource = File.ReadAllText(StencilShaderPath);
            string passSource = File.ReadAllText(StencilPassPath);
            string combined = shaderSource + "\n" + passSource;

            StringAssert.Contains("#pragma multi_compile _ DOTS_INSTANCING_ON", shaderSource);
            StringAssert.Contains("#define OMNI_BRG_SIDECAR 1", shaderSource);
            StringAssert.Contains("CBUFFER_START(UnityPerMaterial)", shaderSource);
            StringAssert.DoesNotContain("CBUFFER_START(RadialGlobalPerMaterial)", shaderSource);
            StringAssert.Contains(
                "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl",
                shaderSource);
            StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", passSource);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", passSource);
            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    combined,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                reason);

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(StencilShaderPath);
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.passCount, Is.GreaterThan(0));
            StringAssert.Contains("Name \"StencilOnly\"", shaderSource);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void CustomStencilOnly_PreservesStencilAndColorMaskContract()
        {
            string source = File.ReadAllText(StencilShaderPath);

            StringAssert.Contains("ZWrite Off", source);
            StringAssert.Contains("ColorMask 0", source);
            StringAssert.Contains("Ref 1", source);
            StringAssert.Contains("Comp Always", source);
            StringAssert.Contains("Pass Replace", source);
        }

        [Test]
        public void ValidateSource_MissingDotsVariant_IsIncompatible()
        {
            const string source =
                "#include \"Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl\"\n" +
                "#define OMNI_BRG_SIDECAR 1\n" +
                "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";

            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    source,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
            StringAssert.Contains("DOTS_INSTANCING_ON", reason);
        }

        [Test]
        public void ValidateSource_MissingRadialContract_IsIncompatible()
        {
            const string source =
                "#pragma multi_compile _ DOTS_INSTANCING_ON\n" +
                "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";

            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    source,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
            StringAssert.Contains("Radial", reason);
        }

        [Test]
        public void ValidateShaderGraph()
        {
            const string sourceGraphPath =
                "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/Dither_Graph.shadergraph";
            const string tempRoot = "Assets/OmniTestTemp_RenderObjectsShaderGraph";
            {
                //Radial へ変換していない Shader Graph は、Unknown ではなく非互換として理由を返す
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourceGraphPath);
                Assert.That(source, Is.Not.Null, sourceGraphPath);
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(source, 0, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
                StringAssert.Contains("not converted to Radial", reason);
            }
            {
                //Radial 化した Shader Graph は、sidecar と同じく互換（Pass 0 の vertex に DOTS_INSTANCING_ON がある）
                string destination = tempRoot + "/Dither_Graph.shadergraph";
                AssetDatabase.DeleteAsset(tempRoot);
                AssetDatabase.CreateFolder("Assets", tempRoot.Substring("Assets/".Length));
                try
                {
                    byte[] injected = Omni.Converter.OmniShaderGraphInjector.CreateInjectedGraphBytes(
                        File.ReadAllBytes(sourceGraphPath), destination);
                    File.WriteAllBytes(destination, injected);
                    AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                    Shader radial = AssetDatabase.LoadAssetAtPath<Shader>(destination);
                    Assert.That(radial, Is.Not.Null, destination);
                    Assert.That(Omni.RadialMaterialContract.DeclaresRadialTransform(radial), Is.True);
                    Assert.That(
                        OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(radial, 0, out string reason),
                        Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                        reason);
                }
                finally
                {
                    AssetDatabase.DeleteAsset(tempRoot);
                }
            }
        }

        [Test]
        public void ValidateWithoutRadialProjection()
        {
            {
                //RadialCamera が無い Scene 向けの基準では、Radial 契約が無くても DOTS instancing があれば互換
                const string source =
                    "#pragma multi_compile _ DOTS_INSTANCING_ON\n" +
                    "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(source, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                    reason);
            }
            {
                //同じ基準でも DOTS instancing が無ければ非互換
                const string source = "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(source, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
                StringAssert.Contains("DOTS_INSTANCING_ON", reason);
            }
            {
                //Radial へ変換していない Shader Graph も、その基準では互換（Graph の importer が DOTS の variant を作る）
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/Dither_Graph.shadergraph");
                Assert.That(source, Is.Not.Null);
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(source, 0, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                    reason);
            }
        }

        [Test]
        public void LoadedScenesContainEnabledRadialCamera()
        {
            var cameraObject = new GameObject("RadialCameraPresenceTest", typeof(Camera));
            try
            {
                {
                    //RadialCamera の無い Camera だけなら false
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
                var radial = cameraObject.AddComponent<RadialCamera>();
                {
                    //無効な RadialCamera は数えない（有効になったときに検査し直す）
                    radial.enabled = false;
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
                {
                    //有効な RadialCamera があれば true
                    radial.enabled = true;
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.True);
                }
                {
                    //GameObject が無効なら数えない
                    cameraObject.SetActive(false);
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void OnRadialCameraEnabled()
        {
            RenderPipelineAsset previous = QualitySettings.renderPipeline;
            try
            {
                {
                    //Radial 投影まで要求する基準で検査済みなら何もしない
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = false;
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.False);
                }
                {
                    //製品の上書き（StencilOnly）は Radial 契約を持つので、RadialCamera が有効になっても止めない
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = true;
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests, Is.False);
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.False);
                }
                {
                    //Radial 化していない上書きを持つ URP 資産では、RadialCamera が有効になった時点で止める
                    QualitySettings.renderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                        "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Settings/PackageSamplesURPAsset.asset");
                    Assert.That(QualitySettings.renderPipeline, Is.Not.Null);
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = true;
                    LogAssert.Expect(LogType.Error, new Regex("once a RadialCamera is enabled"));
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.True);
                }
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = false;
                RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests = false;
                RadialSceneBrgEditorIntegration.QueueRefresh();
            }
        }

        /// <summary>この Project の PC／Mobile と、検証用の RendererData を調べます。</summary>
        [TestCase("Assets/Settings")]
        [TestCase(global::Omni.Verification.OmniVerificationPaths.Root + "/Generated/Rendering")]
        public void ProjectRendererAssets_AllOverridesAreBrgCompatible(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:UniversalRendererData", new[] { folder });
            Assert.That(guids, Is.Not.Empty, "RendererData が見つかりません: " + folder);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                Assert.That(data, Is.Not.Null, path);
                Assert.That(OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(data, out string reason),
                    Is.True, path + ": " + reason);
            }
        }

        // 取り込み試験の URPDemo（URP 3D Sample）の Custom/StencilOnly と同じ形: プログラムの無い固定機能の Pass で、ステンシルだけを書く。
        private const string FixedFunctionStencilSource =
            "Shader \"Hidden/OmniTests/FixedFunctionStencilOnly\" {\n" +
            "    Properties { _Color(\"Color\", Color) = (1,1,1,1) }\n" +
            "    SubShader {\n" +
            "        Tags { \"RenderType\" = \"Opaque\" \"Queue\" = \"Geometry\" }\n" +
            "        ZWrite Off\n" +
            "        Stencil { Ref 1 Comp Always Pass Replace }\n" +
            "        ColorMask 0\n" +
            "        Pass {}\n" +
            "    }\n" +
            "}\n";

        private const string OcclusionEffectRendererPath =
            "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/OcclusionEffect_Renderer.asset";

        [Test]
        public void StandardOverride_SourceIdentityProtectsEditedAndUnrelatedFiles()
        {
            const string id = "abc_4800000";
            const string profile = "6000.6.12f1/17.6.0";
            var text = StandardOverrideSource.Build(id, profile, "old\nbody");
            Assert.IsTrue(StandardOverrideSource.Owns(id, text));
            Assert.IsTrue(StandardOverrideSource.Owns(id, text.Replace("\n", "\r\n")));
            Assert.IsFalse(StandardOverrideSource.Owns("other", text));
            Assert.IsFalse(StandardOverrideSource.Owns(id, text + "edit"));
            Assert.IsFalse(StandardOverrideSource.Owns(id, "unrelated"));
            Assert.AreNotEqual(text, StandardOverrideSource.Build(id, "6000.7.0f1/17.7.0", "old\nbody"));

            string path = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N") + ".shader");
            try
            {
                StandardOverrideSource.Publish(path, null, text);
                Assert.Throws<IOException>(() => StandardOverrideSource.Publish(path, null, "unrelated"));
                Assert.Throws<IOException>(() => StandardOverrideSource.Publish(path, "different", "stale"));
                Assert.AreEqual(text, File.ReadAllText(path));
                var updated = StandardOverrideSource.Build(id, profile, "new");
                StandardOverrideSource.Publish(path, text, updated);
                Assert.AreEqual(updated, File.ReadAllText(path));
                StandardOverrideSource.Publish(path, updated, text);
                Assert.AreEqual(text, File.ReadAllText(path));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void StandardOverride_GenerationPreservesIdentityAndRefusesModifiedOutput()
        {
            string id = System.Guid.NewGuid().ToString("N");
            string folder = "Assets/OmniMaskTest_" + id;
            string src = folder + "/Input.shader";
            string dst = null;
            Assert.IsFalse(AssetDatabase.IsValidFolder(folder));
            Assert.IsNotEmpty(AssetDatabase.CreateFolder("Assets", "OmniMaskTest_" + id));
            try
            {
                string input = FixedFunctionStencilSource.Replace("FixedFunctionStencilOnly", id);
                Shader Import(string text)
                {
                    File.WriteAllText(src, text);
                    AssetDatabase.ImportAsset(src, ImportAssetOptions.ForceSynchronousImport);
                    return AssetDatabase.LoadAssetAtPath<Shader>(src);
                }
                Shader source = Import(input);
                Assert.NotNull(source);
                Assert.IsTrue(RadialSceneBrgEditorIntegration.TryPrepareStandardOverride(
                    source, 0, out var first, out var reason), reason);
                dst = AssetDatabase.GetAssetPath(first);
                Assert.AreNotEqual(src, dst);
                string guid = AssetDatabase.AssetPathToGUID(dst);
                string before = File.ReadAllText(dst);
                var modified = File.GetLastWriteTimeUtc(dst);
                var created = new List<Object>();
                try
                {
                    var material = new Material(source);
                    created.Add(material);
                    var data = CreateRendererData(created, material, "Primary", "Secondary");
                    var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                    Assert.NotNull(pipeline);
                    var plan = new StandardBrgOverridePlan(pipeline);
                    Assert.False(OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(
                        data, false, out _), "A read-only check must still reject the unconverted source.");
                    Assert.True(OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(
                        data, false, out reason, plan), reason);
                    Assert.AreEqual(2, plan.Count);
                    Assert.False(OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(
                        data, true, out _, plan), "Standard overrides cannot satisfy Radial validation.");
                    Assert.AreEqual(2, plan.Count);
                    var serialized = JsonUtility.ToJson(plan);
                    var restored = JsonUtility.FromJson<StandardBrgOverridePlan>(serialized);
                    Assert.True(plan.Matches(restored), "The scene must retain the verified pass and asset references.");
                    Assert.True(StandardBrgOverridePlan.TrySelect(new[] { restored }, out plan, out reason), reason);
                    Assert.False(StandardBrgOverridePlan.TrySelect(new[] { restored, restored }, out _, out _));
                    Assert.False(StandardBrgOverridePlan.TrySelect(null, out _, out _));
                    Assert.False(StandardBrgOverridePlan.TrySelect(System.Array.Empty<StandardBrgOverridePlan>(), out _, out _));
                    var feature = (RenderObjects)data.rendererFeatures[0];
                    var other = (RenderObjects)data.rendererFeatures[1];
                    var field = typeof(RenderObjects).GetField("renderObjectsPass",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    Assert.NotNull(field);
                    RenderObjectsPass Current() => (RenderObjectsPass)field.GetValue(feature);
                    feature.Create();
                    other.Create();
                    using (var scope = new StandardBrgOverrideScope())
                    {
                        bool previousAsync = ShaderUtil.allowAsyncCompilation;
                        try
                        {
                            ShaderUtil.allowAsyncCompilation = true;
                            Assert.True(plan.TryApply(scope, true, out reason), reason);
                            Assert.True(ShaderUtil.allowAsyncCompilation, "BRG preparation changed the Editor compilation mode.");
                        }
                        finally
                        {
                            ShaderUtil.allowAsyncCompilation = previousAsync;
                        }
                        var copy = Current().overrideMaterial;
                        Assert.AreSame(first, copy.shader);
                        Assert.AreSame(material, feature.settings.overrideMaterial);
                        feature.settings.filterSettings.LayerMask = 1 << 3;
                        feature.Create();
                        Assert.AreSame(material, Current().overrideMaterial);
                        Assert.True(plan.TryApply(scope, false, out reason), reason);
                        Assert.AreSame(copy, Current().overrideMaterial);
                    }
                    Assert.AreSame(material, Current().overrideMaterial);
                    other.settings.overrideMaterialPassIndex = 1;
                    using (var failing = new StandardBrgOverrideScope())
                        Assert.False(plan.TryApply(failing, true, out _));
                    Assert.AreSame(material, Current().overrideMaterial);
                }
                finally
                {
                    for (int i = created.Count - 1; i >= 0; i--) Object.DestroyImmediate(created[i]);
                }
                Assert.IsTrue(RadialSceneBrgEditorIntegration.TryPrepareStandardOverride(
                    source, 0, out var again, out reason), reason);
                Assert.AreSame(first, again);
                Assert.AreEqual(modified, File.GetLastWriteTimeUtc(dst));
                source = Import(input.Replace("Ref 1", "Ref 3"));
                Assert.IsTrue(RadialSceneBrgEditorIntegration.TryPrepareStandardOverride(
                    source, 0, out var updated, out reason), reason);
                Assert.AreEqual(dst, AssetDatabase.GetAssetPath(updated));
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(dst));
                Assert.AreNotEqual(before, File.ReadAllText(dst));
                StringAssert.Contains("Ref 3", File.ReadAllText(dst));
                string manual = File.ReadAllText(dst) + "\n// manual edit";
                File.WriteAllText(dst, manual);
                Assert.IsFalse(RadialSceneBrgEditorIntegration.TryPrepareStandardOverride(
                    source, 0, out var rejected, out reason));
                Assert.IsNull(rejected);
                Assert.IsNotEmpty(reason);
                Assert.AreEqual(manual, File.ReadAllText(dst));
                Assert.AreEqual(input.Replace("Ref 1", "Ref 3"), File.ReadAllText(src));
            }
            finally
            {
                if (!string.IsNullOrEmpty(dst) && dst.StartsWith("Assets/Radial/BRG/StandardOverrides/",
                        System.StringComparison.Ordinal))
                    AssetDatabase.DeleteAsset(dst);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void StandardOverride_SharedMaterialRebindsAndRestoresOnlyOwnedPasses()
        {
            var owned = new List<Object>();
            T Own<T>(T value) where T : Object { owned.Add(value); return value; }
            RenderObjects Feature(Material material)
            {
                var feature = Own(ScriptableObject.CreateInstance<RenderObjects>());
                feature.settings.overrideMode = RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material;
                feature.settings.overrideMaterial = material;
                feature.Create();
                return feature;
            }

            var field = typeof(RenderObjects).GetField("renderObjectsPass",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(field);
            RenderObjectsPass Current(RenderObjects feature) => (RenderObjectsPass)field.GetValue(feature);
            try
            {
                var original = Own(ShaderUtil.CreateShaderAsset(FixedFunctionStencilSource, true));
                Assert.IsTrue(Omni.Editor.Manager.Radial.OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                    FixedFunctionStencilSource, "Hidden/OmniTests/StandardOverride", out var text, out var reason), reason);
                var standard = Own(ShaderUtil.CreateShaderAsset(text, true));
                var a = Own(new Material(original) { color = Color.green, renderQueue = 2013 });
                var b = Own(new Material(original) { color = Color.blue });
                var first = Feature(a);
                var second = Feature(a);
                var third = Feature(b);
                var oldPass = Current(first);
                string before = EditorJsonUtility.ToJson(first);
                string materialBefore = EditorJsonUtility.ToJson(a);
                bool dirty = EditorUtility.IsDirty(first);
                using var scope = new StandardBrgOverrideScope();
                Assert.False(scope.TryBind(first, a, original, standard, 1, out _));
                Assert.False(scope.TryBind(first, b, original, standard, 0, out _));
                Assert.False(scope.TryBind(first, a, standard, original, 0, out _));
                Assert.AreSame(a, oldPass.overrideMaterial);
                Assert.True(scope.TryBind(first, a, original, standard, 0, out var copy));
                Assert.True(scope.TryBind(second, a, original, standard, 0, out var shared));
                Assert.True(scope.TryBind(third, b, original, standard, 0, out var independent));
                Assert.AreSame(a, oldPass.overrideMaterial);
                Assert.AreSame(copy, Current(first).overrideMaterial);
                Assert.AreSame(a, first.settings.overrideMaterial);
                Assert.AreSame(copy, shared);
                Assert.AreNotSame(copy, independent);
                Assert.AreEqual(Color.green, copy.color);
                Assert.AreEqual(Color.blue, independent.color);
                Assert.AreEqual(2013, copy.renderQueue);
                Assert.IsTrue(copy.enableInstancing);
                Assert.AreSame(standard, copy.shader);
                Assert.AreEqual(HideFlags.HideAndDontSave, copy.hideFlags);
                Assert.AreEqual(before, EditorJsonUtility.ToJson(first));
                Assert.AreEqual(dirty, EditorUtility.IsDirty(first));
                Assert.True(scope.IsCurrent(first, a, original, standard, 0));
                // 利用者のコードが設定を変えて Create を呼ぶと、Pass は元の材質へ戻る。
                first.settings.filterSettings.LayerMask = 1 << 3;
                first.Create();
                Assert.AreSame(a, Current(first).overrideMaterial);
                Assert.False(scope.IsCurrent(first, a, original, standard, 0));
                Assert.True(scope.TryBind(first, a, original, standard, 0, out var rebound));
                Assert.AreSame(copy, rebound);
                Assert.AreSame(copy, Current(first).overrideMaterial);
                Assert.True(scope.IsCurrent(first, a, original, standard, 0));
                first.settings.filterSettings.LayerMask = 0;
                second.settings.overrideMaterial = b;
                Assert.False(scope.IsCurrent(second, a, original, standard, 0));
                Assert.False(scope.TryBind(second, b, original, standard, 0, out _));
                scope.Dispose();
                Assert.AreSame(a, Current(first).overrideMaterial);
                Assert.AreSame(b, Current(second).overrideMaterial);
                Assert.AreSame(b, Current(third).overrideMaterial);
                Assert.IsTrue(copy == null && independent == null);
                Assert.AreEqual(materialBefore, EditorJsonUtility.ToJson(a));
                Assert.AreEqual(before, EditorJsonUtility.ToJson(first));
            }
            finally
            {
                for (int i = owned.Count - 1; i >= 0; --i)
                    if (owned[i] != null) Object.DestroyImmediate(owned[i]);
            }
        }

        [Test]
        public void StandardOverride_RendererRecreationIsDetectedAndRebound()
        {
            var created = new List<Object>();
            var previous = QualitySettings.renderPipeline;
            try
            {
                var original = ShaderUtil.CreateShaderAsset(FixedFunctionStencilSource, true);
                created.Add(original);
                Assert.IsTrue(Omni.Editor.Manager.Radial.OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                    FixedFunctionStencilSource, "Hidden/OmniTests/StandardOverrideRenderer", out var text, out var reason), reason);
                var standard = ShaderUtil.CreateShaderAsset(text, true);
                created.Add(standard);
                var material = new Material(original);
                created.Add(material);
                var data = CreateRendererData(created, material, "Primary");
                var pipeline = UniversalRenderPipelineAsset.Create(data);
                created.Add(pipeline);
                QualitySettings.renderPipeline = pipeline;
                Assert.AreSame(pipeline, GraphicsSettings.currentRenderPipeline);

                var feature = (RenderObjects)data.rendererFeatures[0];
                var field = typeof(RenderObjects).GetField("renderObjectsPass",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Material Current() => ((RenderObjectsPass)field.GetValue(feature)).overrideMaterial;
                using var scope = new StandardBrgOverrideScope();
                Assert.True(scope.TryBind(feature, material, original, standard, 0, out var copy));
                Assert.AreSame(copy, Current());
                pipeline.GetRenderer(0);
                Assert.AreSame(copy, Current(), "差し替えの後に描画器が作られ、元の材質へ戻った");
                Assert.True(scope.IsCurrent(feature, material, original, standard, 0));

                data.SetDirty();
                Assert.False(scope.IsCurrent(feature, material, original, standard, 0));
                Assert.AreSame(material, Current());
                Assert.True(scope.TryBind(feature, material, original, standard, 0, out _));
                Assert.AreSame(copy, Current());
                Assert.True(scope.IsCurrent(feature, material, original, standard, 0));
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                for (int i = created.Count - 1; i >= 0; i--)
                    if (created[i] != null) Object.DestroyImmediate(created[i]);
            }
        }

        [TestCase(BuildTarget.StandaloneWindows64, false, false)]
        [TestCase(BuildTarget.StandaloneWindows64, true, true)]
        [TestCase(BuildTarget.Android, true, false)]
        public void StandardPlayerBuild_OnlyIncludesBrgWhenSelectedForWindows(BuildTarget target, bool enabled, bool expected)
        {
            Assert.AreEqual(expected, Omni.Editor.State.OmniEditorSettings.IncludeStandardBrg(target, enabled));
        }

        [Test]
        public void LogarithmicPlayerBuild_AlwaysRequiresRadialProjection()
        {
            //OcclusionEffect の Render Objects は、Radial 化していない Shader Graph（Dither_Graph。importer が DOTS instancing の variant を作る）で上書きする。
            //Editor の自動準備は RadialCamera の無い Scene で Radial 投影を求めないが、対数を使う Player Build は常に求める（ユーザー判断 2026-10-01 の案A）。
            //対数を使わない Player Build はこの検査をしない（2026-10-09 のユーザー判断、OmniBuildRadialScope）
            UniversalRendererData rendererData =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(OcclusionEffectRendererPath);
            Assert.That(rendererData, Is.Not.Null, OcclusionEffectRendererPath);
            {
                //Editor の標準の基準（DOTS instancing だけ）では通る
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(rendererData, false, out string reason),
                    Is.True,
                    reason);
            }
            {
                //Player Build の基準では止め、拒否文に Radial 投影の手順を入れる
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererDataForPlayerBuild(
                        new ScriptableRendererData[] { rendererData }, out string reason),
                    Is.False);
                StringAssert.Contains("Feature='NewRenderObjects'", reason);
                StringAssert.Contains("not converted to Radial", reason);
                StringAssert.Contains("OMNI_BRG_SIDECAR", reason);
            }
        }

        [Test]
        public void PlayerBuild_FixedFunctionStencilOverride_ListsEveryFeatureWithFixes()
        {
            //取り込み試験の URPDemo の Player Build は FullscreenMask で止まり、拒否文は最初の 1 件の技術的な 1 行だけで、
            //直し方が無く、同じ文が 2 つの検査から 2 回出た。拒否文は、直す対象の全件（Renderer・Feature・Material・Shader の
            //パスと Layer）と、直し方の選択肢を持つ。表示言語に依らない部分（パス、名前、Shader の記述）だけを確かめる
            const string tempRoot = "Assets/OmniTestTemp_RenderObjectsPlayerBuild";
            var created = new List<Object>();
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets", tempRoot.Substring("Assets/".Length));
            try
            {
                string shaderPath = tempRoot + "/FixedFunctionStencilOnly.shader";
                File.WriteAllText(shaderPath, FixedFunctionStencilSource);
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.That(shader, Is.Not.Null, shaderPath);
                var material = new Material(shader);
                created.Add(material);
                UniversalRendererData rendererData =
                    CreateRendererData(created, material, "FullscreenMask", "ScreenStencil");
                var list = new ScriptableRendererData[] { rendererData };
                {
                    //2 件とも並べ、資産のパスと Layer、DOTS instancing と Radial 投影の足し方、feature を無効にする選択肢を示す
                    Assert.That(
                        OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererDataForPlayerBuild(
                            list, out string reason),
                        Is.False);
                    StringAssert.Contains("Feature='FullscreenMask'", reason);
                    StringAssert.Contains("Feature='ScreenStencil'", reason);
                    StringAssert.Contains("(" + shaderPath + ")", reason);
                    StringAssert.Contains("LayerMask=0x00000600 (Layer 9", reason);
                    StringAssert.Contains("DOTS_INSTANCING_ON variant is missing.", reason);
                    StringAssert.Contains("\"#pragma multi_compile _ DOTS_INSTANCING_ON\"", reason);
                    StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", reason);
                    StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input)", reason);
                    StringAssert.Contains(
                        Omni.OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl"), reason);
                    StringAssert.Contains("OMNI_BRG_SIDECAR", reason);
                    StringAssert.Contains("Layer Mask", reason);
                    StringAssert.Contains("Nothing", reason);
                }
                {
                    //Editor の Scene BRG の判定は、従来どおり最初の 1 件を 1 行で返す
                    Assert.That(
                        OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(
                            rendererData, false, out string reason),
                        Is.False);
                    StringAssert.Contains("Feature='FullscreenMask'", reason);
                    StringAssert.DoesNotContain("ScreenStencil", reason);
                }
                {
                    //無効にした feature と、Layer Mask が Nothing の feature は検査しない（拒否文の選択肢 2 が効く）
                    rendererData.rendererFeatures[0].SetActive(false);
                    ((RenderObjects)rendererData.rendererFeatures[1]).settings.filterSettings.LayerMask = 0;
                    Assert.That(
                        OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererDataForPlayerBuild(
                            list, out string reason),
                        Is.True,
                        reason);
                }
            }
            finally
            {
                foreach (Object createdObject in created)
                {
                    if (createdObject != null)
                    {
                        Object.DestroyImmediate(createdObject);
                    }
                }

                AssetDatabase.DeleteAsset(tempRoot);
            }
        }

        [TestCase(BuildTarget.StandaloneWindows64)]
        [TestCase(BuildTarget.WebGL)]
        public void PlayerBuild_ProductBuildTargetsPassTheRenderObjectsCheck(BuildTarget target)
        {
            //Player Build の検査は、Editor で今選んでいる品質レベルの資産だけでなく、ビルドに入る全 URP 資産を調べる。
            //製品のビルド対象（OmniForwardRenderingPathValidatorTests と同じ）の資産は、どれも通る
            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.TryValidateForPlayerBuild(target, out string reason),
                Is.True,
                reason);
        }

        [Test]
        public void DescribeLayers()
        {
            {
                //空の LayerMask は Nothing
                Assert.That(OmniRenderObjectsBrgCompatibilityValidator.DescribeLayers(0), Is.EqualTo("Nothing"));
            }
            {
                //bit の番号を小さい順に並べる
                StringAssert.StartsWith(
                    "Layer 9",
                    OmniRenderObjectsBrgCompatibilityValidator.DescribeLayers((1 << 9) | (1 << 10)));
                StringAssert.Contains(
                    ", 10",
                    OmniRenderObjectsBrgCompatibilityValidator.DescribeLayers((1 << 9) | (1 << 10)));
            }
            {
                //符号の bit（Layer 31）も数える
                StringAssert.StartsWith(
                    "Layer 31",
                    OmniRenderObjectsBrgCompatibilityValidator.DescribeLayers(unchecked((int)0x80000000)));
            }
        }

        private static UniversalRendererData CreateRendererData(
            List<Object> created,
            Material overrideMaterial,
            params string[] featureNames)
        {
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            created.Add(rendererData);
            foreach (string featureName in featureNames)
            {
                var feature = ScriptableObject.CreateInstance<RenderObjects>();
                feature.name = featureName;
                feature.settings.overrideMode = RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material;
                feature.settings.overrideMaterial = overrideMaterial;
                feature.settings.overrideMaterialPassIndex = 0;
                feature.settings.filterSettings.LayerMask = (1 << 9) | (1 << 10);
                rendererData.rendererFeatures.Add(feature);
                created.Add(feature);
            }

            return rendererData;
        }
    }
}
