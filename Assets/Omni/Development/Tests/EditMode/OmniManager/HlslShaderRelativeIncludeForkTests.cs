using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 元シェーダーのフォルダ基準でしか解決できない入れ子の include を、複製先でも解決できる形へ直します
    /// （Unity Toon Shader の <c>BuiltIn/BuiltInToonMode.hlsl</c> が <c>BuiltIn/UCTS_ShadingGradeMap.cginc</c> を書く例）。
    /// </summary>
    [TestFixture]
    public sealed class HlslShaderRelativeIncludeForkTests
    {
        private const string Shader = "Packages/com.test.toon/Runtime/Shaders/Toon.shader";

        private sealed class FakeFileSystem : IShaderFileSystem
        {
            internal readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Exists(string logicalPath) => logicalPath != null && Files.ContainsKey(logicalPath);
            public string ReadAllText(string logicalPath) =>
                logicalPath != null && Files.TryGetValue(logicalPath, out string text) ? text : null;
            public bool IsEngineInclude(string rawIncludePath) => false;
        }

        private static FakeFileSystem ToonFiles()
        {
            var fs = new FakeFileSystem();
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl"] =
                "#include \"BuiltIn/Grade.cginc\"\n#include \"Own.cginc\"\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Grade.cginc"] = "// grade\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Own.cginc"] = "// own\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/Plain.hlsl"] = "#include \"BuiltIn/Own.cginc\"\n";
            return fs;
        }

        [Test]
        public void Apply_ForksFileWhoseIncludeIsRelativeToTheShaderFolder()
        {
            FakeFileSystem fs = ToonFiles();
            string patched = "#include \"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(patched, Shader, fs);

            string sidecarPath = HlslSidecarMaterializer.DestinationPathFor(
                "Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl");
            Assert.That(result.Text, Does.Contain(sidecarPath), "シェーダー本文はsidecarを参照します");
            Assert.That(result.Sidecars.Count, Is.EqualTo(1));
            string sidecar = result.Sidecars.Single().Value;
            Assert.That(sidecar, Does.Contain("\"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Grade.cginc\""),
                "シェーダー基準のincludeは論理パスへ直す");
            Assert.That(sidecar, Does.Contain("\"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Own.cginc\""),
                "自身のフォルダ基準だったincludeも、複製先から解決できるよう論理パスへ揃える");
        }

        [Test]
        public void Apply_LeavesFilesWithoutShaderRelativeIncludesUntouched()
        {
            FakeFileSystem fs = ToonFiles();
            string patched = "#include \"Packages/com.test.toon/Runtime/Shaders/Plain.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(patched, Shader, fs);

            Assert.That(result.Text, Is.EqualTo(patched));
            Assert.That(result.Sidecars, Is.Empty);
        }

        [Test]
        public void Apply_DoesNotWalkUrpOwnedFiles()
        {
            var fs = new FakeFileSystem();
            fs.Files["Packages/com.unity.render-pipelines.universal/Shaders/A.hlsl"] = "#include \"B.hlsl\"\n";
            string patched = "#include \"Packages/com.unity.render-pipelines.universal/Shaders/A.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(
                patched, "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader", fs);

            Assert.That(result.Text, Is.EqualTo(patched));
            Assert.That(result.Sidecars, Is.Empty);
        }

        [Test]
        public void Apply_ForksLegacyClearCoatForwardWithSeparateLightingPosition()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass;
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            var result = HlslShaderRelativeIncludeFork.Apply(
                "#include \"" + pass + "\"\n", "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Is.Null);
            var sidecar = result.Sidecars.Single();
            Assert.That(result.Text, Does.Contain(sidecar.Key));
            Assert.That(sidecar.Value, Does.Contain("\"Assets/Coat/ShaderLibrary/Lighting.hlsl\""));
            Assert.That(sidecar.Value, Does.Contain("OmniGetLogicalViewDirection(input.positionOS.xyz)"));
            Assert.That(sidecar.Value, Does.Contain("lightingInput.positionWS = _OmniRadialTrueWS"));
            Assert.That(sidecar.Value, Does.Contain("VertexLighting(lightingInput.positionWS"));
            Assert.That(sidecar.Value, Does.Contain("output.positionWS = lightingInput.positionWS;"));
            Assert.That(sidecar.Value, Does.Contain("float omniFogClipZ = vertexInput.positionCS.z;"));
            Assert.That(sidecar.Value, Does.Contain("omniFogClipZ = TransformWorldToHClip(lightingInput.positionWS).z;"));
            Assert.That(sidecar.Value, Does.Contain("ComputeFogFactor(omniFogClipZ)"));
            Assert.That(sidecar.Value, Does.Contain("GetShadowCoord(lightingInput)"));
            Assert.That(sidecar.Value, Does.Contain("output.positionCS = vertexInput.positionCS;"));
        }

        [Test]
        public void Apply_RejectsChangedClearCoatLightingAnchorWithoutPublishingSidecars()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass.Replace("output.positionWS = vertexInput.positionWS;",
                "output.positionWS = SomeOtherPosition();");
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            var result = HlslShaderRelativeIncludeFork.Apply(
                "#include \"" + pass + "\"\n", "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Does.Contain("forward lighting contract changed"));
            Assert.That(result.Sidecars, Is.Empty);
            Assert.That(result.Text, Is.Null);
        }

        private const string LegacyClearCoatPass =
            "#ifndef LIGHTWEIGHT_FORWARD_LIT_PASS_INCLUDED\n" +
            "#include \"../ShaderLibrary/Lighting.hlsl\"\n" +
            "Varyings LitPassVertex(Attributes input) {\n" +
            "    half3 viewDirWS = GetCameraPositionWS() - vertexInput.positionWS;\n" +
            "    half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);\n" +
            "    half fogFactor = ComputeFogFactor(vertexInput.positionCS.z);\n" +
            "    output.positionWS = vertexInput.positionWS;\n" +
            "    output.shadowCoord = GetShadowCoord(vertexInput);\n" +
            "    output.positionCS = vertexInput.positionCS;\n" +
            "}\nSurfaceDataAdvanced surfaceData;\n" +
            "half4 color = LightweightFragmentAdvanced(inputData, surfaceData);\n";
    }
}
