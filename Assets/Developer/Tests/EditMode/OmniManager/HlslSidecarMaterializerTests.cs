using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// HLSL サイドカー生成（Phase 3: サイドカー生成・恒等書き換え）を検証します。
    /// <para>
    /// この段階では書き換えルールを一切適用しません。「読み取り専用のパッケージファイル
    /// （<c>LitForwardPass.hlsl</c>）をプロジェクトへ複製し、生成シェーダー側の
    /// <c>#include</c> をそちらへ差し替える」というファイル配管だけが正しく動くことを、
    /// 実際の影座標書き換え（Phase 5）とは独立に確認します。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslSidecarMaterializerTests
    {
        [Test]
        public void ShaderAnnotations_KeepOriginalReplacementAndAreIdempotent()
        {
            const string source = "    oldValue();\r\n    keep();\r\n";
            const string output = "    newValue();\r\n    keep();\r\n";
            var changes = new ShaderConversionAnnotations(source);
            changes.Track(output, "0.1.0", "Use physical position.");
            string rendered = changes.Render();
            Assert.That(rendered, Is.EqualTo(
                "    // oldValue(); // Removed in Omni 0.1.0: Use physical position.\r\n" +
                "    newValue(); // Added in Omni 0.1.0: Use physical position.\r\n" +
                "    keep();\r\n"));
            var repeated = new ShaderConversionAnnotations(rendered);
            Assert.That(repeated.Source, Is.EqualTo(output));
            repeated.Track(output, "Unreleased", "No additional edit.");
            Assert.That(repeated.Render(), Is.EqualTo(rendered));
        }

        [Test]
        public void ShaderAnnotations_KeepMacroContinuationAndIgnoreStrings()
        {
            const string oldBody = "#define PROC(x) \\\n    oldValue(x)\n";
            const string newBody = "#define PROC(x) \\\n    newValue(x)\n";
            const string declaration = "Shader \"Example // Added in Omni 0.1.0: literal\"\n";
            var changes = new ShaderConversionAnnotations(declaration + oldBody);
            changes.Track(declaration + newBody, "Unreleased", "Preserve the macro body.");
            string rendered = changes.Render();
            Assert.That(rendered, Does.Contain(newBody));
            Assert.That(rendered, Does.Contain("// oldValue(x) // Removed in Omni Unreleased: Preserve the macro body."));
            Assert.That(rendered, Does.StartWith(declaration));
            Assert.That(new ShaderConversionAnnotations(rendered).Render(), Is.EqualTo(rendered));
        }
        private const string LitForwardPassPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
        private const string ParticlesEditorPassPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesEditorPass.hlsl";

        [Test]
        public void Materialize_AbsolutizesOwnRelativeInclude_LitForwardPass()
        {
            var fs = new UnityShaderFileSystem();
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.Materialize(LitForwardPassPath, fs);

            Assert.IsFalse(result.Failed, result.FailureReason);

            // LitForwardPass.hlsl 自身の唯一の相対include。
            StringAssert.DoesNotContain("#include \"LitInput.hlsl\"", result.Text,
                "自身の相対includeが絶対化されていません。");
            StringAssert.Contains(
                "#include \"Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl\"",
                result.Text);

            // 他の（既に絶対な）includeには一切触れていないはず。
            StringAssert.Contains(
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                result.Text);
        }
        [Test]
        public void Materialize_IsDeterministic()
        {
            var fs = new UnityShaderFileSystem();
            HlslSidecarMaterializer.MaterializeResult a =
                HlslSidecarMaterializer.Materialize(LitForwardPassPath, fs);
            HlslSidecarMaterializer.MaterializeResult b =
                HlslSidecarMaterializer.Materialize(LitForwardPassPath, fs);

            Assert.IsFalse(a.Failed);
            Assert.IsFalse(b.Failed);
            Assert.AreEqual(a.Text, b.Text);
        }

        [Test]
        public void DestinationPathFor_MirrorsFullPathOutsideProductArea()
        {
            string dest = HlslSidecarMaterializer.DestinationPathFor(LitForwardPassPath);
            Assert.AreEqual("Assets/Radial/Hlsl/" + LitForwardPassPath, dest);
            StringAssert.DoesNotStartWith("Assets/Omni/", dest);
        }

        [Test]
        public void UserProfile_RedirectsEveryChangedHlslToUserOwnership()
        {
            foreach (string destination in
                     RadialPipelineProfile.Universal.PassFileForks.Values)
            {
                StringAssert.StartsWith("Assets/Radial/Hlsl/", destination);
                StringAssert.DoesNotStartWith("Assets/Omni/", destination);
            }
        }

        /// <summary>
        /// パッチ6（<see cref="OmniShaderPatcher"/>）が、Lit.shader 内の
        /// LitForwardPass.hlsl への include を、サイドカーへ実際に差し替えることを確認します。
        /// </summary>
        [Test]
        public void OmniShaderPatcher_RedirectsLitForwardPassInclude_ToSidecar()
        {
            const string litShaderPath = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            string full = Path.GetFullPath(litShaderPath);
            Assume.That(File.Exists(full), "Lit.shader が見つかりません。");
            string source = File.ReadAllText(full);

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, litShaderPath);

            Assert.IsTrue(result.Parsed, "Lit.shader の ShaderLab 解析に失敗しました。");

            string sidecar = HlslSidecarMaterializer.DestinationPathFor(LitForwardPassPath);
            StringAssert.Contains($"#include \"{sidecar}\"", result.Text,
                "LitForwardPass.hlsl への include がサイドカーへ差し替わっていません。");
            StringAssert.DoesNotContain($"#include \"{LitForwardPassPath}\"", result.Text,
                "元の LitForwardPass.hlsl への include が残っています。");
        }

        [Test]
        public void MaterializeRadialLighting_RewritesLitForwardPassWithPhysicalInputs()
        {
            var fs = new UnityShaderFileSystem();
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(LitForwardPassPath, fs);

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)",
                result.Text);
            StringAssert.Contains(
                "half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS);",
                result.Text,
                "曲面の鏡面反射に使う視線はフラグメントの物理位置から再構築します。");
            StringAssert.Contains(
                "float4 omniDepthPositionOS : TEXCOORD13;", result.Text,
                "物理位置の参照だけで深度Varying注入済みと誤判定してはいけません。");
            StringAssert.Contains(
                "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(", result.Text);
            StringAssert.Contains(
                "OmniRadialResolveFragmentDepth(input.omniDepthPositionOS", result.Text);
            StringAssert.Contains(
                "inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            Assert.AreEqual(2, CountOccurrences(result.Text,
                    "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())"),
                "画素側の影の座標は、補間子を使う構成と使わない構成の両方で物理位置から求めます。");
            StringAssert.DoesNotContain("TransformWorldToShadowCoord(", result.Text);
            StringAssert.Contains(
                "OmniGetLogicalViewDirection(input.positionOS.xyz);", result.Text);
            Assert.AreEqual(2, CountOccurrences(result.Text,
                "SampleProbeSHVertex(omniPositionWSTrue, output.normalWS.xyz, viewDirWS"));
            StringAssert.Contains(HlslRewriteRules.Urp177PhysicalFog, result.Text,
                "霧の濃さは、写像後の奥行きではなく物理の奥行きから求めます。");
            StringAssert.DoesNotContain(HlslRewriteRules.Urp177ScreenFog, result.Text);
            StringAssert.DoesNotContain(
                "OmniGetLogicalViewDirection(vertexInput.positionWS);", result.Text);
            StringAssert.DoesNotContain(
                "inputData.positionWS = input.positionWS;", result.Text);
            StringAssert.DoesNotContain(
                "output.positionWS = vertexInput.positionWS;", result.Text);
        }

        [TestCase("LitForwardPass.hlsl", true)]
        [TestCase("DepthOnlyPass.hlsl", false)]
        [TestCase("LitDepthNormalsPass.hlsl", false)]
        public void MaterializeRadialLighting_PreservesPhysicalSurfaceUvInterpolation(
            string passName, bool hasLightmapUv)
        {
            string path = "Packages/com.unity.render-pipelines.universal/Shaders/" + passName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    path, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "output.uv *= output.omniDepthPositionOS.w;", result.Text);
            StringAssert.Contains(
                "input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);", result.Text);
            if (hasLightmapUv)
            {
                StringAssert.Contains(
                    "output.staticLightmapUV *= output.omniDepthPositionOS.w;", result.Text);
                StringAssert.Contains(
                    "input.staticLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);", result.Text);
                StringAssert.Contains(
                    "output.dynamicLightmapUV *= output.omniDepthPositionOS.w;", result.Text);
                StringAssert.Contains(
                    "input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);", result.Text);
            }
        }

        [Test]
        public void SurfaceUvHomogeneousInterpolation_IsIndependentOfMappedClipW()
        {
            // Each vertex has a different mapped/physical clip-W ratio. The raw UV
            // interpolates against mapped W; the homogeneous pair restores physical W.
            const double uv0 = 0.0, uv1 = 8.0;
            const double physicalW0 = 2.0, physicalW1 = 10.0;
            const double barycentric0 = 0.35, barycentric1 = 0.65;
            double expected =
                (barycentric0 * uv0 / physicalW0 + barycentric1 * uv1 / physicalW1) /
                (barycentric0 / physicalW0 + barycentric1 / physicalW1);
            foreach (double mappedScale in new[] { 0.01, 0.1, 1.0 })
            {
                double mappedW0 = physicalW0 * mappedScale;
                double mappedW1 = physicalW1 / mappedScale;
                double weight0 = mappedW0 / physicalW0;
                double weight1 = mappedW1 / physicalW1;
                double weightedUv = barycentric0 * uv0 * weight0 / mappedW0 +
                                    barycentric1 * uv1 * weight1 / mappedW1;
                double weightedW = barycentric0 * weight0 / mappedW0 +
                                   barycentric1 * weight1 / mappedW1;
                Assert.That(weightedUv / weightedW, Is.EqualTo(expected).Within(1e-12));
            }
        }

        [Test]
        public void SurfaceUvRewrite_RejectsPartialLightmapCorrection()
        {
            HlslSidecarMaterializer.MaterializeResult generated =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    LitForwardPassPath, new UnityShaderFileSystem());
            Assert.IsFalse(generated.Failed, generated.FailureReason);
            string partial = generated.Text.Replace(
                "    input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);",
                string.Empty);
            Assert.AreNotEqual(partial, generated.Text);
            HlslSidecarMaterializer.MaterializeResult result =
                HlslRadialSurfaceUvRewrite.Apply(partial, LitForwardPassPath);
            Assert.IsTrue(result.Failed,
                "A partially corrected Lit pass must not be reported as converted.");
        }

        [Test]
        public void LitShader_RadialPatch_PreservesUniversalForwardAndDisablesDeferredGBuffer()
        {
            const string litShaderPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            string full = Path.GetFullPath(litShaderPath);
            Assume.That(File.Exists(full), "Lit.shader が見つかりません。");

            string source = File.ReadAllText(full);
            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, litShaderPath);

            Assert.IsTrue(result.Parsed);
            StringAssert.Contains(
                "LightMode\" = \"UniversalForward\"", result.Text);
            StringAssert.DoesNotContain(
                "LightMode\" = \"UniversalGBuffer\"", result.Text);
            StringAssert.Contains(
                "LightMode\" = \"OmniRadialUnsupportedGBuffer\"", result.Text);
        }

        [TestCase("SimpleLitForwardPass.hlsl", true)]
        [TestCase("BakedLitForwardPass.hlsl", true)]
        [TestCase("UnlitForwardPass.hlsl", false)]
        public void StandardForwardFamily_MaterializesRadialDepthAndLighting(
            string fileName,
            bool requiresPhysicalLighting)
        {
            string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/" + fileName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
            StringAssert.Contains("float4 omniDepthPositionOS : TEXCOORD13;", result.Text);
            if (requiresPhysicalLighting)
            {
                StringAssert.Contains(
                    "inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
                StringAssert.Contains("OmniGetLogicalViewDirection", result.Text);
            }
        }

        /// <summary>
        /// 霧の奥行きを、写像後の画面の位置（SV_Position）ではなく、画素ごとに復元した物理の位置から求めること。
        /// 写像後の奥行きは遠いほど縮むので、そのままだと遠くの霧が標準より薄くなります（RadialFogParityTests が画像で確かめる）。
        /// </summary>
        [TestCase("BakedLitForwardPass.hlsl",
            "BlendDistanceFogFromEyeDepth(finalColor.rgb, -TransformWorldToView(inputData.positionWS).z)",
            "BlendDistanceFog(finalColor.rgb, input.positionCS)")]
        [TestCase("UnlitForwardPass.hlsl",
            "BlendDistanceFogColorFromEyeDepth(finalColor.rgb, " +
                "-TransformWorldToView(OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)).z,",
            "BlendDistanceFogExposed(finalColor.rgb, input.positionCS")]
        public void StandardForwardFamily_ComputesFogFromPhysicalViewDepth(
            string fileName,
            string physicalFog,
            string mappedFog)
        {
            string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/" + fileName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(physicalFog, result.Text);
            StringAssert.DoesNotContain(mappedFog, result.Text);
        }

        [Test]
        public void UnlitShader_UntaggedForwardPass_AllowsGBufferToBeDisabled()
        {
            const string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";
            string source = File.ReadAllText(Path.GetFullPath(logicalPath));

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, logicalPath);

            Assert.IsFalse(result.LightingContractFailed,
                result.LightingContractFailureReason);
            StringAssert.Contains(
                "LightMode\" = \"OmniRadialUnsupportedGBuffer\"", result.Text);
            StringAssert.Contains("UnlitForwardPass.hlsl", result.Text);
        }

        [Test]
        public void GeneratedPackagePath_ResolvesBackToPackageSource()
        {
            Assert.IsTrue(OmniSrpShaderBatchGenerator.TryResolveGeneratedSource(
                "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader",
                out string sourcePath));
            Assert.AreEqual(
                "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader",
                sourcePath);
        }

        [Test]
        public void ParticleInput_MaterializesAllDepthVaryings()
        {
            const string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl";
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(3, CountOccurrences(
                result.Text, "float4 omniDepthPositionOS"));
        }

        [Test]
        public void ParticleEditorPass_MaterializesEntitySelectionId_FromInstalledUrp()
        {
            var fs = new UnityShaderFileSystem();
            Assert.IsTrue(
                RadialPipelineProfile.Universal.PassFileForks.TryGetValue(
                    ParticlesEditorPassPath, out string sidecarPath),
                "Particle Editor passが製品sidecar生成対象に登録されていません。");
            Assert.AreEqual(
                HlslSidecarMaterializer.DestinationPathFor(
                    ParticlesEditorPassPath),
                sidecarPath);
            string source = fs.ReadAllText(ParticlesEditorPassPath);
            Assert.IsNotNull(source, "URPのParticlesEditorPass.hlslが見つかりません。");
            Assert.AreEqual(1, CountOccurrences(source, "    return _SelectionID;"),
                "上流URPのParticle Scene Pickingアンカーが変わりました。");

            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    ParticlesEditorPassPath, fs);

            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(0, CountOccurrences(result.Text, "    return _SelectionID;"));
            Assert.AreEqual(1, CountOccurrences(
                result.Text, "    return unity_SelectionID;"));

            HlslRewriteRules.RuleResult second = HlslParticleFamilyRewrite.Apply(
                ParticlesEditorPassPath, result.Text);
            Assert.IsFalse(second.Failed, second.FailureReason);
            Assert.AreEqual(result.Text, second.Text,
                "Particle Picking書き換えは再適用しても変化してはいけません。");
            Assert.AreEqual(0, second.MatchCount);
        }

        [Test]
        public void ParticleEditorPass_UnknownSelectionIdShapeFailsClosed()
        {
            var fs = new UnityShaderFileSystem();
            string source = fs.ReadAllText(ParticlesEditorPassPath);
            Assert.IsNotNull(source, "URPのParticlesEditorPass.hlslが見つかりません。");
            string changed = source.Replace(
                "    return _SelectionID;",
                "    return ChangedByFutureUrp;");
            Assert.AreNotEqual(source, changed,
                "上流URPのParticle Scene Pickingアンカーが変わりました。");

            HlslRewriteRules.RuleResult result = HlslParticleFamilyRewrite.Apply(
                ParticlesEditorPassPath, changed);

            Assert.IsTrue(result.Failed,
                "未知のParticle Picking形状を部分変換してはいけません。");
            StringAssert.Contains("selection ID", result.FailureReason);
        }

        [TestCase("ParticlesLitForwardPass.hlsl", true)]
        [TestCase("ParticlesSimpleLitForwardPass.hlsl", true)]
        [TestCase("ParticlesUnlitForwardPass.hlsl", false)]
        public void ParticleForwardFamily_MaterializesPhysicalFragmentContract(
            string fileName, bool requiresShadow)
        {
            string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/" + fileName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "particleParams.positionWS.xyz = omniFragmentPositionWSTrue;", result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
            StringAssert.Contains("OmniGetLogicalVertexNormalInputs", result.Text);
            StringAssert.Contains("output.positionWS.xyz = _OmniRadialTrueWS;", result.Text);
            if (requiresShadow)
                StringAssert.Contains("OmniGetFragmentShadowCoordTrue", result.Text);
        }

        [TestCase("ParticlesDepthOnlyPass.hlsl")]
        [TestCase("ParticlesDepthNormalsPass.hlsl")]
        public void ParticleDepthFamily_MaterializesPhysicalDepthContract(string fileName)
        {
            string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/" + fileName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);",
                result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
        }

        [Test]
        public void ParticleInput_RedirectsSharedVaryingsToSidecar()
        {
            const string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitInput.hlsl";
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.Materialize(logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            string shared = HlslSidecarMaterializer.DestinationPathFor(
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl");
            StringAssert.Contains($"#include \"{shared}\"", result.Text);
        }

        [TestCase("SpeedTree7Passes.hlsl")]
        [TestCase("SpeedTree7BillboardPasses.hlsl")]
        [TestCase("SpeedTree8Passes.hlsl")]
        public void SpeedTreeFamily_MaterializesPhysicalLightingAndDepthContract(
            string fileName)
        {
            string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/" + fileName;
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);",
                result.Text);
            StringAssert.Contains(
                "OmniRadialObjectToLogicalViewDirection(input.vertex.xyz)", result.Text);
            StringAssert.Contains("_OmniRadialTrueWS", result.Text);
            if (fileName == "SpeedTree8Passes.hlsl")
            {
                StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
                StringAssert.Contains("inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            }
            else
            {
                string common = HlslSidecarMaterializer.DestinationPathFor(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7CommonPasses.hlsl");
                StringAssert.Contains($"#include \"{common}\"", result.Text);
            }
        }

        [Test]
        public void SpeedTree7Common_MaterializesFragmentLightingAndDepthContract()
        {
            const string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7CommonPasses.hlsl";
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains("inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            StringAssert.Contains("OmniGetFragmentShadowCoordTrue", result.Text);
            // Forward/GBufferは同じ関数をpreprocessor分岐で2宣言するため、
            // 3関数に対してテキスト上の宣言は4個になります。
            Assert.AreEqual(4, CountOccurrences(result.Text, "out float outputDepth : SV_Depth"));
            Assert.AreEqual(3, CountOccurrences(result.Text, "OmniRadialResolveFragmentDepth("));
        }

        [Test]
        public void TerrainLitPasses_MaterializesPhysicalLightingAndDepthContract()
        {
            const string logicalPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl";
            var fileSystem = new UnityShaderFileSystem();
            string source = fileSystem.ReadAllText(logicalPath);
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, fileSystem);

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            StringAssert.Contains(
                "OmniRadialObjectToLogicalViewDirection(v.positionOS.xyz)", result.Text);
            StringAssert.Contains("OmniGetFragmentShadowCoordTrue", result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
            StringAssert.Contains(
                "o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(v.positionOS.xyz);",
                result.Text);
            StringAssert.Contains(
                "float3 positionWS = OmniRadialShadowPhysicalPosition(v.position.xyz);",
                result.Text);
            StringAssert.Contains("Runtime/Sharders/RadialTerrainPatchNormals.hlsl", result.Text);
            StringAssert.Contains("OmniTerrainPatchTangentToWorld(IN.uvMainAndLM.xy,", result.Text);
            // 三角形の途中で模様がずれないよう、頂点で掛けた重みを、どの座標も画素で割り戻す。
            foreach (string uv in new[] { "uvMainAndLM", "uvSplat01", "uvSplat23", "dynamicLightmapUV" })
            {
                Assert.That(CountOccurrences(result.Text, "o." + uv + " *= o.omniDepthPositionOS.w;"), Is.EqualTo(1), uv);
                Assert.That(CountOccurrences(result.Text, "IN." + uv + " /= max(IN.omniDepthPositionOS.w, 1.0e-30f);"), Is.EqualTo(1), uv);
            }
            Assert.That(result.Text.IndexOf("IN.uvMainAndLM /=", System.StringComparison.Ordinal),
                Is.LessThan(result.Text.LastIndexOf("ClipHoles(IN.uvMainAndLM.xy);", System.StringComparison.Ordinal)), "穴の判定より前に割り戻す");
            StringAssert.Contains("o.texcoord = v.texcoord * o.omniDepthPositionOS.w;", result.Text);
            StringAssert.Contains("IN.texcoord /= max(IN.omniDepthPositionOS.w, 1.0e-30f);", result.Text);
            string sourceNormal = source.Contains("inputData.normalWS = IN.normal.xyz;") ? "IN.normal.xyz" : "IN.normal";
            StringAssert.Contains(
                $"inputData.normalWS = OmniTerrainPatchBaseNormal(IN.uvMainAndLM.xy, {sourceNormal});", result.Text);
        }

        [TestCase("SpatialMappingOcclusion.shader", false)]
        [TestCase("SpatialMappingWireframe.shader", true)]
        public void SpatialMapping_ZWritePassReceivesRadialFragmentDepth(
            string fileName, bool usesGeometryStage)
        {
            string path =
                "Packages/com.unity.render-pipelines.universal/Shaders/" + fileName;
            string source = new UnityShaderFileSystem().ReadAllText(path);
            Assert.IsNotNull(source);

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(
                source, path);

            Assert.IsFalse(
                result.LightingContractFailed,
                result.LightingContractFailureReason);
            StringAssert.Contains("out float outputDepth : SV_Depth", result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
            StringAssert.Contains("OmniRadialInvariantDepthPosition(", result.Text);
            if (usesGeometryStage)
            {
                Assert.AreEqual(
                    3,
                    CountOccurrences(
                        result.Text, "o.omniDepthPositionOS = i["));
            }
        }

        [Test]
        public void MaterializeRadialSsao_ReconstructsPhysicalDepthAndReprojectsSamples()
        {
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialSsao(
                    HlslSsaoFamilyRewrite.SourcePath,
                    new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            // URP 17.7 では、共通ファイル SSAOCommon.hlsl も物理空間の版を埋め込む。両方が復元の関数を読み込む。
            Assert.AreEqual(
                2,
                CountOccurrences(result.Text, HlslSsaoFamilyRewrite.RuntimeInclude));
            StringAssert.DoesNotContain(HlslSsaoFamilyRewrite.CommonInclude, result.Text,
                "物理空間へ直していない共通ファイルを読み込んでいます。");

            // 近傍、中心、標本の奥行き。
            Assert.AreEqual(
                3,
                CountOccurrences(
                    result.Text,
                    "OmniRadialScreenPhysicalLinearEyeDepth("));
            StringAssert.Contains(
                "OmniRadialScreenToMappedCameraRelative(vpos_s1)", result.Text);
            StringAssert.Contains("rcp(omniMappedZDist)", result.Text);

            // GTAO: 共通の位置の復元を、正投影と透視投影の両方で物理の位置へ直し、中心の奥行きもその位置から取る。
            Assert.AreEqual(2, CountOccurrences(
                result.Text, "return OmniGtaoPhysicalPosition(float3("));
            StringAssert.Contains("OmniRadialScreenPositionVS(", result.Text);
            StringAssert.Contains("float centerEyeDepth = positionVS.z;", result.Text);
            StringAssert.DoesNotContain("ScenePickingPass", result.Text);
        }

        [Test]
        public void RadialSsaoRewrite_UnknownUrpShapeFailsClosed()
        {
            string source = new UnityShaderFileSystem().ReadAllText(
                HlslSsaoFamilyRewrite.SourcePath);
            Assert.IsNotNull(source);
            string changed = source.Replace(
                "float3 positionVS = GetPositionVSFromEyeDepth(positionSS, centerEyeDepth, config.depthToViewParams);",
                "float3 positionVS = ChangedByFutureUrp();");
            Assert.AreNotEqual(source, changed, "前提: URPのGTAOの位置の復元が変わりました。");

            HlslRewriteRules.RuleResult result =
                HlslSsaoFamilyRewrite.Apply(
                    HlslSsaoFamilyRewrite.SourcePath,
                    changed);

            Assert.IsTrue(result.Failed);
            StringAssert.Contains("GTAO", result.FailureReason);
        }

        [Test]
        public void TerrainDetailRewrite_AppliesToThePackagePassesAndFailsClosed()
        {
            string source = System.IO.File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(
                "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitPasses.hlsl"));

            var applied = Hlsl.HlslTerrainDetailRewrite.Apply(source);

            Assert.That(applied.Failed, Is.False, applied.FailureReason);
            Assert.That(applied.Text, Does.Contain("OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)"));
            Assert.That(applied.Text, Does.Contain("outputDepth = OmniRadialResolveFragmentDepth("));
            Assert.That(applied.Text, Does.Not.Contain("= vertexInput.positionWS;"));
            var changed = Hlsl.HlslTerrainDetailRewrite.Apply(source.Replace("output.PositionWS", "output.Changed"));
            Assert.That(changed.Failed, Is.True);
        }

        [Test]
        public void RadialSsaoCommonRewrite_DecodesSplitProjectionDepth()
        {
            string source = new UnityShaderFileSystem().ReadAllText(
                HlslSsaoFamilyRewrite.CommonSourcePath);

            HlslRewriteRules.RuleResult result = HlslSsaoFamilyRewrite.ApplyModernCommon(source);

            Assert.IsFalse(result.Failed, result.FailureReason);
            int include = result.Text.IndexOf(HlslSsaoFamilyRewrite.RuntimeInclude, System.StringComparison.Ordinal);
            int function = result.Text.IndexOf("float GetLinearEyeDepth(float rawDepth)", System.StringComparison.Ordinal);
            Assert.That(include, Is.InRange(0, function));
            string body = result.Text.Substring(function, result.Text.IndexOf("\n}", function, System.StringComparison.Ordinal) - function);
            StringAssert.Contains("OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow())", body);
        }

        [Test]
        public void RadialSsaoCommonRewrite_UnknownUrpShapeFailsClosed()
        {
            string source = new UnityShaderFileSystem().ReadAllText(
                HlslSsaoFamilyRewrite.CommonSourcePath);
            Assert.IsNotNull(source);
            HlslRewriteRules.RuleResult complete = HlslSsaoFamilyRewrite.ApplyModernCommon(source);
            Assert.IsFalse(complete.Failed, complete.FailureReason);

            string changed = source.Replace(
                "return float3((positionSS * depthToViewParams.xy - depthToViewParams.zw) * eyeDepth, eyeDepth);",
                "return ChangedByFutureUrp();");
            Assert.AreNotEqual(source, changed, "前提: URPのGTAOの共通の位置の復元が変わりました。");

            HlslRewriteRules.RuleResult result = HlslSsaoFamilyRewrite.ApplyModernCommon(changed);

            Assert.IsTrue(result.Failed);
            StringAssert.Contains("GTAO", result.FailureReason);
        }

        [Test]
        public void UnifiedDepthRewrite_IsIdempotentAndRejectsLegacyPartialTransport()
        {
            const string path="Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
            string original=new UnityShaderFileSystem().ReadAllText(path);
            var first=Omni.Editor.Manager.Hlsl.HlslRadialDepthRewrite.Apply(original,path);
            Assert.That(first.Failed,Is.False,first.FailureReason);
            StringAssert.Contains(
                "output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);", first.Text);
            StringAssert.Contains(
                "OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true)",
                first.Text);
            var second=Omni.Editor.Manager.Hlsl.HlslRadialDepthRewrite.Apply(first.Text,path);
            Assert.That(second.Failed,Is.False,second.FailureReason);
            Assert.That(second.Text,Is.EqualTo(first.Text));
            var partial=Omni.Editor.Manager.Hlsl.HlslRadialDepthRewrite.Apply(
                first.Text.Replace("OmniRadialInvariantDepthPosition(","OmniRadialDepthPosition("),path);
            Assert.That(partial.Failed,Is.True,"mixed transport must be regenerated from source");
            var unpairedNear=Omni.Editor.Manager.Hlsl.HlslRadialDepthRewrite.Apply(
                first.Text.Replace("output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);",""),path);
            Assert.That(unpairedNear.Failed,Is.True,"logical near requires both vertex and fragment edits");
        }

        private static int CountOccurrences(string text, string value) => Omni.Editor.Manager.Tests.TestSourceText.CountOccurrences(text, value);
    }
}
