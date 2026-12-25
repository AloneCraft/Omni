using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 生成した Shader のコンパイル検査（J6／G4）。取り込み結果（1段目）と Pass ごとのコンパイル（2段目）を確かめます。
    /// コンパイルエラーになる Shader は、通常の取り込みで Console にエラーを出さないよう、アセットとして置かず、テスト中にだけ一時フォルダへ書きます。
    /// </summary>
    [TestFixture]
    public sealed class OmniGeneratedShaderCompileCheckTests
    {
        private const string Folder = CustomShaderFixtureManifest.TemporaryFolder + "/CompileCheck";

        private bool _previousIgnoreFailingMessages;

        [SetUp]
        public void SetUp()
        {
            _previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            DeleteTemporary();
            AssetDatabase.CreateFolder("Assets", CustomShaderFixtureManifest.TemporaryFolder.Substring("Assets/".Length));
            AssetDatabase.CreateFolder(CustomShaderFixtureManifest.TemporaryFolder, "CompileCheck");
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = _previousIgnoreFailingMessages;
            DeleteTemporary();
        }

        private static void DeleteTemporary()
        {
            if (AssetDatabase.IsValidFolder(CustomShaderFixtureManifest.TemporaryFolder))
                AssetDatabase.DeleteAsset(CustomShaderFixtureManifest.TemporaryFolder);
        }

        private static Shader Import(string fileName, string text)
        {
            string path = Folder + "/" + fileName;
            File.WriteAllText(Path.GetFullPath(path), text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Shader>(path);
        }

        private const string ValidShader =
            "Shader \"Tests/OmniAiJudgeCopy/CompileValid\"\n{\n SubShader\n {\n  Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
            "  Pass\n  {\n   Name \"One\"\n   Tags { \"LightMode\" = \"UniversalForward\" }\n   HLSLPROGRAM\n   #pragma vertex Vert\n   #pragma fragment Frag\n" +
            "   #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
            "   struct A { float4 positionOS : POSITION; };\n   struct V { float4 positionCS : SV_POSITION; };\n" +
            "   V Vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\n" +
            "   half4 Frag(V i) : SV_Target { return half4(1, 0, 0, 1); }\n   ENDHLSL\n  }\n" +
            "  Pass\n  {\n   Name \"Two\"\n   Tags { \"LightMode\" = \"SRPDefaultUnlit\" }\n   HLSLPROGRAM\n   #pragma vertex Vert\n   #pragma fragment Frag\n" +
            "   #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
            "   struct A { float4 positionOS : POSITION; };\n   struct V { float4 positionCS : SV_POSITION; };\n" +
            "   V Vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\n" +
            "   half4 Frag(V i) : SV_Target { return half4(0, 1, 0, 1); }\n   ENDHLSL\n  }\n }\n}\n";

        [Test]
        public void Run_ValidShader_PassesAndCompilesEveryPassStage()
        {
            Shader shader = Import("Valid.shader", ValidShader);
            Assert.That(shader, Is.Not.Null);
            OmniGeneratedShaderCompileCheck.Result result = OmniGeneratedShaderCompileCheck.Run(shader, showProgress: false);
            Assert.That(result.Outcome, Is.EqualTo(OmniGeneratedShaderCompileCheck.Outcome.Passed),
                string.Join("\n", result.Messages.Select(message => message.pass + " " + message.stage + ": " + message.message)));
            Assert.That(result.Passed, Is.True);
            Assert.That(result.Cancelled, Is.False);
            Assert.That(result.Messages, Is.Empty);
            Assert.That(result.CompiledStages, Is.EqualTo(4), "2 Pass × 頂点・フラグメント");
        }

        /// <summary>中断は失敗と区別して返します（合否は不明。失敗として保存してはいけない）。</summary>
        [Test]
        public void Run_Cancelled_IsReportedDistinctlyFromFailure()
        {
            Shader shader = Import("Cancel.shader", ValidShader);
            int asked = 0;
            OmniGeneratedShaderCompileCheck.Result result = OmniGeneratedShaderCompileCheck.Run(
                shader, showProgress: false, isCancelled: () => ++asked >= 2);
            Assert.That(result.Outcome, Is.EqualTo(OmniGeneratedShaderCompileCheck.Outcome.Cancelled));
            Assert.That(result.Cancelled, Is.True);
            Assert.That(result.Passed, Is.False);
            Assert.That(result.Messages, Is.Empty);
            Assert.That(result.CompiledStages, Is.EqualTo(1), "1段コンパイルした後、次の段の前に中断する");
        }

        [Test]
        public void Run_NullShader_Fails()
        {
            OmniGeneratedShaderCompileCheck.Result result = OmniGeneratedShaderCompileCheck.Run(null, showProgress: false);
            Assert.That(result.Outcome, Is.EqualTo(OmniGeneratedShaderCompileCheck.Outcome.Failed));
            Assert.That(result.Messages.Count, Is.EqualTo(1));
            Assert.That(result.Messages[0].stage, Is.EqualTo("import"));
        }

        /// <summary>1段目: 取り込みでコンパイルエラーになる Shader は、メッセージの行つきで失敗になり、2段目へ進みません。</summary>
        [Test]
        public void Run_ShaderWithImportError_FailsAtTheFirstStageWithMessages()
        {
            LogAssert.ignoreFailingMessages = true; // 取り込み時の Shader エラーは Console に出る（意図したエラー）。
            string broken = ValidShader.Replace("return half4(1, 0, 0, 1);", "return half4(1, 0, 0, 1) + undefinedSymbol;");
            Shader shader = Import("Broken.shader", broken);
            Assert.That(shader, Is.Not.Null);
            OmniGeneratedShaderCompileCheck.Result result = OmniGeneratedShaderCompileCheck.Run(shader, showProgress: false);
            Assert.That(result.Outcome, Is.EqualTo(OmniGeneratedShaderCompileCheck.Outcome.Failed));
            Assert.That(result.Messages, Is.Not.Empty);
            Assert.That(result.Messages.All(message => message.stage == "import"), Is.True,
                string.Join("\n", result.Messages.Select(message => message.stage + ": " + message.message)));
            Assert.That(result.Messages.Any(message => message.message.Contains("undefinedSymbol")), Is.True);
            Assert.That(result.CompiledStages, Is.EqualTo(0));
        }

        [Test]
        public void ToCompilerPlatform_MapsGraphicsDevices()
        {
            BuildTarget target;
            Assert.That(OmniGeneratedShaderCompileCheck.ToCompilerPlatform(GraphicsDeviceType.Direct3D11, out target),
                Is.EqualTo(UnityEditor.Rendering.ShaderCompilerPlatform.D3D11));
            Assert.That(target, Is.EqualTo(BuildTarget.StandaloneWindows64));
            Assert.That(OmniGeneratedShaderCompileCheck.ToCompilerPlatform(GraphicsDeviceType.Direct3D12, out _),
                Is.EqualTo(UnityEditor.Rendering.ShaderCompilerPlatform.D3D12));
            Assert.That(OmniGeneratedShaderCompileCheck.ToCompilerPlatform(GraphicsDeviceType.Vulkan, out _),
                Is.EqualTo(UnityEditor.Rendering.ShaderCompilerPlatform.Vulkan));
            Assert.That(OmniGeneratedShaderCompileCheck.ToCompilerPlatform(GraphicsDeviceType.Metal, out target),
                Is.EqualTo(UnityEditor.Rendering.ShaderCompilerPlatform.Metal));
            Assert.That(target, Is.EqualTo(BuildTarget.StandaloneOSX));
            Assert.That(OmniGeneratedShaderCompileCheck.ToCompilerPlatform(GraphicsDeviceType.OpenGLCore, out _),
                Is.EqualTo(UnityEditor.Rendering.ShaderCompilerPlatform.OpenGLCore));
        }
    }
}
