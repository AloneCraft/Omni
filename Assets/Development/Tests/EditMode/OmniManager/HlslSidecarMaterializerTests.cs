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
        private const string LitForwardPassPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";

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
        public void DestinationPathFor_MirrorsFullPath()
        {
            string dest = HlslSidecarMaterializer.DestinationPathForProduct(LitForwardPassPath);
            Assert.AreEqual(
                "Assets/Omni/Radial/Hlsl/"+LitForwardPassPath,dest);
        }

        [Test]
        public void DestinationPathForUser_MirrorsFullPathOutsideProductArea()
        {
            string dest = HlslSidecarMaterializer.DestinationPathForUser(LitForwardPassPath);
            Assert.AreEqual("Assets/Radial/Hlsl/" + LitForwardPassPath, dest);
            StringAssert.DoesNotStartWith("Assets/Omni/", dest);
        }

        [Test]
        public void UserProfile_RedirectsEveryChangedHlslToUserOwnership()
        {
            foreach (string destination in
                     RadialPipelineProfile.UniversalUser.PassFileForks.Values)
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

            string sidecar = HlslSidecarMaterializer.DestinationPathForProduct(LitForwardPassPath);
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
            StringAssert.Contains("omniPositionWSTrue", result.Text);
            StringAssert.Contains("omniLogicalViewDirectionWS", result.Text);
            StringAssert.Contains(
                "OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)",
                result.Text);
            StringAssert.Contains(
                "OmniRadialReconstructLogicalViewDirection(",
                result.Text,
                "曲面の鏡面反射に使う視線はフラグメントの物理位置から再構築します。");
            StringAssert.DoesNotContain(
                "half3 viewDirWS = input.omniLogicalViewDirectionWS;",
                result.Text,
                "頂点で正規化したhalf3視線を曲面へ補間してはいけません。");
            StringAssert.Contains(
                "float4 omniDepthPositionOS : TEXCOORD13;", result.Text,
                "物理位置の参照だけで深度Varying注入済みと誤判定してはいけません。");
            StringAssert.Contains(
                "output.omniDepthPositionOS = OmniRadialDepthPosition(", result.Text);
            StringAssert.Contains(
                "OmniRadialResolveFragmentDepth(input.omniDepthPositionOS", result.Text);
            StringAssert.Contains(
                "inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            StringAssert.Contains(
                "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS)",
                result.Text);
            StringAssert.Contains(
                "OmniGetLogicalViewDirection(input.positionOS.xyz);", result.Text);
            StringAssert.DoesNotContain(
                "OmniGetLogicalViewDirection(vertexInput.positionWS);", result.Text);
            StringAssert.DoesNotContain(
                "inputData.positionWS = input.positionWS;", result.Text);
            StringAssert.DoesNotContain(
                "output.positionWS = vertexInput.positionWS;", result.Text);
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
        public void GeneratedUserPackagePath_ResolvesBackToPackageSource()
        {
            Assert.IsTrue(OmniSrpShaderBatchGenerator.TryResolveGeneratedUserSource(
                "com.unity.render-pipelines.universal/Shaders/Lit.shader",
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
                "output.omniDepthPositionOS = OmniRadialDepthPosition(input.vertex.xyz);",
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
            string shared = HlslSidecarMaterializer.DestinationPathForProduct(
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
                "output.omniDepthPositionOS = OmniRadialDepthPosition(input.vertex.xyz);",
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
                string common = HlslSidecarMaterializer.DestinationPathForProduct(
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
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalPath, new UnityShaderFileSystem());

            Assert.IsFalse(result.Failed, result.FailureReason);
            StringAssert.Contains(
                "inputData.positionWS = omniFragmentPositionWSTrue;", result.Text);
            StringAssert.Contains(
                "OmniRadialObjectToLogicalViewDirection(v.positionOS.xyz)", result.Text);
            StringAssert.Contains("OmniGetFragmentShadowCoordTrue", result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", result.Text);
            StringAssert.Contains(
                "o.omniDepthPositionOS = OmniRadialDepthPosition(v.positionOS.xyz);",
                result.Text);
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
            StringAssert.Contains("OmniRadialDepthPosition(", result.Text);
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
            Assert.AreEqual(
                1,
                CountOccurrences(result.Text, HlslSsaoFamilyRewrite.RuntimeInclude));

            Assert.AreEqual(
                4,
                CountOccurrences(
                    result.Text,
                    "OmniRadialScreenPhysicalLinearEyeDepth("));
            StringAssert.Contains(
                "OmniRadialScreenToMappedCameraRelative(vpos_s1)", result.Text);
            StringAssert.Contains("rcp(omniMappedZDist)", result.Text);
            StringAssert.Contains("OmniRadialScreenPositionVS(", result.Text);
            StringAssert.DoesNotContain("ScenePickingPass", result.Text);
        }

        [Test]
        public void RadialSsaoRewrite_UnknownUrpShapeFailsClosed()
        {
            string source = new UnityShaderFileSystem().ReadAllText(
                HlslSsaoFamilyRewrite.SourcePath);
            Assert.IsNotNull(source);
            source = source.Replace(
                "float3 positionVS = GetPositionVS(positionSS, centerRawDepth, config.depthToViewParams);",
                "float3 positionVS = ChangedByFutureUrp();");

            HlslRewriteRules.RuleResult result =
                HlslSsaoFamilyRewrite.Apply(
                    HlslSsaoFamilyRewrite.SourcePath,
                    source);

            Assert.IsTrue(result.Failed);
            StringAssert.Contains("GTAO view position", result.FailureReason);
        }
        private static int CountOccurrences(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(
                       value, index, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }
    }
}
