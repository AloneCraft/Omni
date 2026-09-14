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
            string dest = HlslSidecarMaterializer.DestinationPathFor(LitForwardPassPath);
            Assert.AreEqual("Assets/Omni/Generated/Hlsl/" + LitForwardPassPath, dest);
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
            StringAssert.Contains("omniPositionWSTrue", result.Text);
            StringAssert.Contains("omniLogicalViewDirectionWS", result.Text);
            StringAssert.Contains(
                "ScaleSpaceRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)",
                result.Text);
            StringAssert.Contains(
                "float4 omniDepthPositionOS : TEXCOORD13;", result.Text,
                "物理位置の参照だけで深度Varying注入済みと誤判定してはいけません。");
            StringAssert.Contains(
                "output.omniDepthPositionOS = ScaleSpaceRadialDepthPosition(", result.Text);
            StringAssert.Contains(
                "ScaleSpaceRadialResolveFragmentDepth(input.omniDepthPositionOS", result.Text);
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
        public void LitShader_RadialPatch_UsesForwardOnlyAndDisablesDeferredGBuffer()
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
                "LightMode\" = \"UniversalForwardOnly\"", result.Text);
            StringAssert.DoesNotContain(
                "LightMode\" = \"UniversalForward\"", result.Text);
            StringAssert.DoesNotContain(
                "LightMode\" = \"UniversalGBuffer\"", result.Text);
            StringAssert.Contains(
                "LightMode\" = \"OmniRadialDisabled\"", result.Text);
        }    }
}
