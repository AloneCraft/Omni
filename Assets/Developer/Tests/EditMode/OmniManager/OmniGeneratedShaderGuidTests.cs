using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>対数用シェーダーの GUID が、元の資産の GUID だけで決まることを、実際に変換して確かめます。</summary>
    public sealed class OmniGeneratedShaderGuidTests
    {
        private const string Folder = "Assets/Developer/Tests/OmniGeneratedShaderGuidTests_Temp";
        private const string GeneratedFolder = "Assets/Radial/User/Developer/Tests/OmniGeneratedShaderGuidTests_Temp";
        private const string LitGraph = "Assets/Developer/Tests/EditMode/OmniManager/ShaderGraphDepth/OmniGraphDepthFixtureLit.shadergraph";

        [SetUp]
        public void SetUp()
        {
            TearDown();
            AssetDatabase.CreateFolder(Path.GetDirectoryName(Folder).Replace('\\', '/'), Path.GetFileName(Folder));
            AssetDatabase.CreateFolder(Folder, "A");
            AssetDatabase.CreateFolder(Folder, "B");
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset(GeneratedFolder);
        }

        [TestCase("Assets/Radial/User/Game/Rain.shader", "Shader", "Assets/Game/Rain.shader")]
        [TestCase("Assets/Radial/User/Packages/Rain.shadergraph", "Shader", "Assets/Packages/Rain.shadergraph")]
        [TestCase("Assets/Radial/Packages/com.example/Rain.shader", "Shader", "Packages/com.example/Rain.shader")]
        [TestCase("Assets/Radial/Hlsl/Packages/com.example/Rain.hlsl", "Hlsl/", "Packages/com.example/Rain.hlsl")]
        [TestCase("Assets/Radial/Hlsl/Assets/Game/Packages/Rain.hlsl", "Hlsl/", "Assets/Game/Packages/Rain.hlsl")]
        [TestCase("Assets/Radial/Hlsl/FacePlane/Packages/com.example/Rain.hlsl", "Hlsl/FacePlane/", "Packages/com.example/Rain.hlsl")]
        public void 生成先から種類と元を求める(string output, string kind, string source)
        {
            Assert.That(OmniGeneratedShaderGuid.TryGetSource(output, out string actualKind, out string actualSource), Is.True);
            Assert.That((actualKind, actualSource), Is.EqualTo((kind, source)));
        }

        [TestCase("Assets/Radial/BRG/Shaders/0123456789abcdef0123456789abcdef_BRG.shader")]
        [TestCase("Assets/Radial/Hlsl/GraphFunctions/0123456789abcdef0123456789abcdef.hlsl")]
        [TestCase("Assets/Game/Rain.shader")]
        public void 元と一対一でない物は計算しない(string output)
        {
            Assert.That(OmniGeneratedShaderGuid.TryGetSource(output, out _, out _), Is.False);
            Assert.That(OmniGeneratedShaderGuid.TryCompute(output, out _), Is.False);
        }

        [Test]
        public void 番号は元の番号と種類だけで決まる()
        {
            // 配った後にこの値を変えると、対数のまま保存した材質の参照が切れます。
            const string source = "933532a4fcc9baf4fa0491de14d08ed7";
            Assert.That(OmniGeneratedShaderGuid.Compute("Shader", source), Is.EqualTo("84dddcb089b8d720db2c7d924806ed09"));
            Assert.That(OmniGeneratedShaderGuid.Compute("Shader", source.ToUpperInvariant()), Is.EqualTo("84dddcb089b8d720db2c7d924806ed09"));
            Assert.That(OmniGeneratedShaderGuid.Compute("Hlsl/", source), Is.EqualTo("4194a033edef943ce1f7c47c438f011a"));
        }

        [TestCase(".shader")]
        [TestCase(".shadergraph")]
        public void 元を移しても写しの番号は変わらず材質の参照が切れない(string extension)
        {
            string source = CreateSource(extension);
            string first = Generate(source);
            string guid = AssetDatabase.AssetPathToGUID(first);
            string materialPath = Folder + "/Uses.mat";
            AssetDatabase.CreateAsset(new Material(AssetDatabase.LoadAssetAtPath<Shader>(first)), materialPath);
            AssetDatabase.SaveAssets();

            string moved = Folder + "/B/Moved" + extension;
            Assert.That(AssetDatabase.MoveAsset(source, moved), Is.Empty);
            string second = Generate(moved);

            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(AssetDatabase.AssetPathToGUID(second), Is.EqualTo(guid));
            Assert.That(File.Exists(first), Is.False, "古い場所の写しが残っています。");
            Assert.That(File.Exists(first + ".meta"), Is.False);
            Assert.That(AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<Material>(materialPath).shader), Is.EqualTo(second));
        }

        [TestCase(".shader")]
        [TestCase(".shadergraph")]
        public void 写しを消して別の場所から作り直しても番号は同じ(string extension)
        {
            string source = CreateSource(extension);
            string first = Generate(source);
            string guid = AssetDatabase.AssetPathToGUID(first);
            // 同じ場所へ作り直すと、Unity が前の番号を覚えていて答えることがあるので、場所も変えます。
            Assert.That(AssetDatabase.DeleteAsset(first), Is.True);
            string moved = Folder + "/B/Moved" + extension;
            Assert.That(AssetDatabase.MoveAsset(source, moved), Is.Empty);

            Assert.That(AssetDatabase.AssetPathToGUID(Generate(moved)), Is.EqualTo(guid));
        }

        [TestCase(".shader")]
        [TestCase(".shadergraph")]
        public void 材質が使う写しが無ければ番号の計算で元を見つけて作り直す(string extension)
        {
            string output = Generate(CreateSource(extension));
            string materialPath = Folder + "/Uses.mat";
            AssetDatabase.CreateAsset(new Material(AssetDatabase.LoadAssetAtPath<Shader>(output)), materialPath);
            AssetDatabase.SaveAssets();
            Assert.That(OmniMissingShaderCopies.Restore(Folder), Is.Zero);
            Assert.That(OmniMaterialShaderSwitchService.FindFilesWithMissingOutputs(new[] { materialPath }), Is.Empty);
            Assert.That(AssetDatabase.DeleteAsset(output), Is.True);
            AssetDatabase.ImportAsset(materialPath, ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<Material>(materialPath).shader), Is.Not.EqualTo(output));

            Assert.That(OmniMaterialShaderSwitchService.FindFilesWithMissingOutputs(new[] { materialPath }), Is.EqualTo(new[] { materialPath }));
            Assert.That(OmniMissingShaderCopies.Restore(Folder), Is.EqualTo(1));

            Assert.That(AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<Material>(materialPath).shader), Is.EqualTo(output));
        }

        [Test]
        public void 今ある写しの番号は作り直しても変えない()
        {
            string source = CreateSource(".shader");
            string output = RadialMaterialConverter.GetOmniOutputPath(source);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string old = Guid.NewGuid().ToString("N");
            File.WriteAllText(output + ".meta", "fileFormatVersion: 2\nguid: " + old + "\n");
            File.WriteAllText(output, "Shader \"Omni/Old\" { SubShader { Pass { } } }\n");
            AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);

            Assert.That(AssetDatabase.AssetPathToGUID(Generate(source)), Is.EqualTo(old));
        }

        private static string Generate(string source)
        {
            string output = OmniShaderGenerator.Generate(source);
            Assert.That(output, Is.EqualTo(RadialMaterialConverter.GetOmniOutputPath(source)));
            Assert.That(AssetDatabase.LoadAssetAtPath<Shader>(output), Is.Not.Null, output);
            return output;
        }

        private static string CreateSource(string extension)
        {
            string path = Folder + "/A/Source" + extension;
            if (extension == ".shadergraph")
            {
                Assert.That(AssetDatabase.CopyAsset(LitGraph, path), Is.True, LitGraph);
                return path;
            }
            File.WriteAllText(path, @"Shader ""OmniTests/GeneratedShaderGuid""
{
    Properties { _BaseColor(""Color"", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" ""RenderType"" = ""Opaque"" }
        Pass
        {
            Tags { ""LightMode"" = ""UniversalForward"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }
            half4 frag(Varyings input) : SV_Target { return _BaseColor; }
            ENDHLSL
        }
    }
}
");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }
    }
}
