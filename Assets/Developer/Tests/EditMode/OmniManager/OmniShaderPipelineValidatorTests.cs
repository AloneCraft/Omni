using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Manager が URP Shader だけを Radial 変換し、BRP 専用 Shader を
    /// 生成開始前に拒否する契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniShaderPipelineValidatorTests
    {
        // URP 3D Sample の Custom/StencilOnly（Render Objects の上書き Material が使う）と同じ形の、
        // プログラムの無い固定機能の Shader です。
        private const string FixedFunctionStencilSource = @"Shader ""Custom/StencilOnly"" {
    Properties{
        _Color(""Color"", Color) = (1,1,1,1)
    }
        SubShader{
            Tags { ""RenderType"" = ""Opaque"" ""Queue"" = ""Geometry""}
            LOD 200
            ZWrite Off

            Stencil
            {
                Ref 1
                Comp Always
                Pass Replace
            }

            ColorMask 0

            Pass{}
    }
}";

        // 固定機能の SetTexture（テクスチャの合成）で色を作る Shader です（URP Package Samples の 3DText.shader と同じ種類）。
        private const string FixedFunctionTexturedSource = @"Shader ""Tests/FixedFunctionTextured"" {
    Properties {
        _MainTex (""Font Texture"", 2D) = ""white"" {}
    }
    SubShader {
        Tags { ""Queue""=""Transparent"" ""RenderType""=""Transparent"" }
        Cull Back ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass {
            SetTexture [_MainTex] {
                combine texture
            }
        }
    }
}";

        private const string FixedFunctionTempRoot = "Assets/__OmniFixedFunctionShaderTest";

        [Test]
        public void SelectedRow_PreparesAndReturnsOnlyItsLogarithmicShader()
        {
            string sourceFolder = AssetDatabase.GUIDToAssetPath(
                AssetDatabase.CreateFolder("Assets", "__OmniSelectedShaderTest"));
            Assert.That(sourceFolder, Is.Not.Empty);
            string selectedPath = sourceFolder + "/Selected.shader";
            string otherPath = sourceFolder + "/Other.shader";
            string output = RadialMaterialConverter.GetOmniOutputPath(selectedPath);
            string otherOutput = RadialMaterialConverter.GetOmniOutputPath(otherPath);
            try
            {
                File.WriteAllText(selectedPath, FixedFunctionStencilSource.Replace("Custom/StencilOnly", "Tests/SelectedShader"));
                File.WriteAllText(otherPath, FixedFunctionStencilSource.Replace("Custom/StencilOnly", "Tests/OtherShader"));
                AssetDatabase.ImportAsset(selectedPath, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(otherPath, ImportAssetOptions.ForceSynchronousImport);
                var row = new ShaderEntry { SourcePath = selectedPath, OmniPath = output, Status = ShaderStatus.NotGenerated };

                Assert.That(ShadersTab.TryPrepareShaderAsset(row, out Shader radial, out string reason), Is.True, reason);
                Assert.That(AssetDatabase.GetAssetPath(radial), Is.EqualTo(output));
                Assert.That(AssetDatabase.LoadMainAssetAtPath(output), Is.SameAs(radial));
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(radial), Is.True);
                Assert.That(File.Exists(otherOutput), Is.False, "the unselected Shader must not be generated");

                string guid = AssetDatabase.AssetPathToGUID(output);
                row.Status = ShaderStatus.Generated;
                Assert.That(ShadersTab.TryPrepareShaderAsset(row, out Shader existing, out reason), Is.True, reason);
                Assert.That(existing, Is.SameAs(radial));

                File.AppendAllText(output, "\n// Stale output fixture\n");
                row.Status = ShaderStatus.Stale;
                Assert.That(ShadersTab.TryPrepareShaderAsset(row, out Shader updated, out reason), Is.True, reason);
                Assert.That(AssetDatabase.GetAssetPath(updated), Is.EqualTo(output));
                Assert.That(AssetDatabase.AssetPathToGUID(output), Is.EqualTo(guid));
                Assert.That(OmniShaderGenerator.IsGeneratedShaderStale(selectedPath, out _), Is.False);
            }
            finally
            {
                AssetDatabase.DeleteAsset(sourceFolder);
                AssetDatabase.DeleteAsset(Path.GetDirectoryName(output).Replace('\\', '/'));
            }
        }

        [Test]
        public void IndirectGrass_UsesPhysicalInterpolationAndDepthAfterCoverage()
        {
            const string source = @"struct fragdata { float4 col : SV_Target; };
v2f vert(vertdata v) {
    o.vertex = TransformWorldToHClip(worldPos);
    o.fog = ComputeFogFactor(o.vertex.z);
    return o;
}
fragdata frag(v2f i) {
    clip(tex.a - _AlphaCutoff);
    return fragout;
}";
            string shader = OmniShaderPatcher.ProjectIndirectGrass(source);
            StringAssert.Contains("o.vertex /= omniWeight;", shader);
            StringAssert.Contains("all(isfinite(physicalClip))", shader);
            StringAssert.Contains("all(abs(physicalClip.xyw - o.vertex.xyw) <= clipTolerance)", shader);
            StringAssert.Contains("o.vertex.z * (physicalClip.w / o.vertex.w)", shader);
            StringAssert.Contains("ComputeFogFactor(TransformWorldToHClip(worldPos).z)", shader);
            StringAssert.Contains("float depth : SV_Depth;", shader);
            StringAssert.Contains("OmniIndirectGrassWorldToHClip(i.worldPos, unusedWeight, logicalEye, mappedEye)", shader);
            // ほかの物と前後を比べられるよう、カメラの深度の配分に合わせて書きます。
            StringAssert.Contains("OmniH2EncodeEye(logicalEye, 0.0f, _RadialGlobal_LinearDepthRange)", shader);
            StringAssert.Contains("OmniRadialEncodeCameraDepth(mappedEye, OmniRadialProjectedRawDepth(omniClip), _RadialGlobal_LinearDepthRange)", shader);
            StringAssert.Contains("clip(tex.a - _AlphaCutoff);", shader);
            Assert.Less(shader.IndexOf("clip(tex.a", System.StringComparison.Ordinal),
                shader.IndexOf("fragout.depth =", System.StringComparison.Ordinal));
            StringAssert.DoesNotContain("#pragma", shader);
            StringAssert.DoesNotContain("TEXCOORD", shader);
        }

        [Test]
        public void FixedFunctionFont_PreservesPhysicalUvAndTransparentState()
        {
            const string path = "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Shaders/3DText.shader";
            string source = File.ReadAllText(path);
            var result = new VersionedShaderConverter().Patch(source, path,
                OmniShaderGenerator.GetUniqueShaderName(path), new UnityShaderFileSystem());
            Assert.IsNotNull(result);
            StringAssert.Contains("Blend SrcAlpha OneMinusSrcAlpha", result.Text);
            StringAssert.Contains("ZWrite Off", result.Text);
            StringAssert.Contains("output.depthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS)", result.Text);
            StringAssert.Contains("float weight = output.depthPositionOS.w", result.Text);
            StringAssert.Contains("UNITY_TRANSFER_INSTANCE_ID(input, output)", result.Text);
            StringAssert.Contains("out float outputDepth : SV_Depth", result.Text);
            StringAssert.Contains("outputDepth = OmniRadialResolveFragmentDepth(input.depthPositionOS, input.positionCS.z)", result.Text);
            StringAssert.Contains("float3(input.uv * weight, weight)", result.Text);
            StringAssert.Contains("sampler_MainTex, input.uv.xy / input.uv.z)", result.Text);
            string custom = source.Replace("Cull Back ZWrite Off", "Cull Off ZWrite Off");
            Assert.AreNotEqual(source, custom);
            Assert.AreEqual(custom, OmniFixedFunctionShaderConversion.TranslateKnownUrpFont(custom));
        }

        // Unity Toon の鏡は、画素の深度まで書き換えられる形へ変換する。書き換えられないと、鏡の材質は診断表示になる。
        [Test]
        public void KnownToonMirror_ConvertsWithVerifiedInlineDepth()
        {
            const string path = "Assets/Samples/Mirror.shader";
            var result = new VersionedShaderConverter().Patch(ToonMirrorSource, path,
                OmniShaderGenerator.GetUniqueShaderName(path), new UnityShaderFileSystem());

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Parsed);
            foreach (var diagnostic in result.Diagnostics)
                Assert.IsFalse(diagnostic.IsNoteworthy, diagnostic.ToString());
            StringAssert.Contains("OmniRadialResolveFragmentDepth(input.omniCustomDepthOS", result.Text);
            // 鏡の絵を貼る位置は、元と同じ補間値から求める。画素の位置から求めると、映った物の輪郭がずれる。
            StringAssert.Contains("output.reflectionPosition = vertexPosition.positionNDC;", result.Text);
            Assert.IsFalse(result.Text.Contains("GetNormalizedScreenSpaceUV(input.positionCS)"));
            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateContract(ToonMirrorSource, path, result, out string error), error);
        }

        private const string ToonMirrorSource =
            "Shader \"Hidden/UnityChan/MirrorReflection\"\n" +
            "{\n" +
            "    Properties\n" +
            "    {\n" +
            "        _MainTex (\"Base (RGB)\", 2D) = \"white\" {}\n" +
            "        [HideInInspector] _ReflectionTex (\"\", 2D) = \"white\" {}\n" +
            "    }\n" +
            "    SubShader\n" +
            "    {\n" +
            "        Tags { \"RenderType\"=\"Opaque\" }\n" +
            "        LOD 100\n" +
            "\n" +
            "        Pass {\n" +
            "            CGPROGRAM\n" +
            "            #pragma vertex vert\n" +
            "            #pragma fragment frag\n" +
            "            #include \"UnityCG.cginc\"\n" +
            "            struct v2f\n" +
            "            {\n" +
            "                float2 uv : TEXCOORD0;\n" +
            "                float4 refl : TEXCOORD1;\n" +
            "                float4 pos : SV_POSITION;\n" +
            "            };\n" +
            "            float4 _MainTex_ST;\n" +
            "            v2f vert(float4 pos : POSITION, float2 uv : TEXCOORD0)\n" +
            "            {\n" +
            "                v2f o;\n" +
            "                o.pos = UnityObjectToClipPos (pos);\n" +
            "                o.uv = TRANSFORM_TEX(uv, _MainTex);\n" +
            "                o.refl = ComputeScreenPos (o.pos);\n" +
            "                return o;\n" +
            "            }\n" +
            "            sampler2D _MainTex;\n" +
            "            sampler2D _ReflectionTex;\n" +
            "            fixed4 frag(v2f i) : SV_Target\n" +
            "            {\n" +
            "                fixed4 wcoord = (i.refl.xyzw/i.refl.w);\n" +
            "                fixed4 tex = tex2D(_MainTex, i.uv);\n" +
            "                fixed4 refl = tex2Dproj(_ReflectionTex, UNITY_PROJ_COORD(wcoord));\n" +
            "                return tex * refl;\n" +
            "            }\n" +
            "            ENDCG\n" +
            "        }\n" +
            "    }\n" +
            "}\n";

        [Test]
        public void PerspectiveInterpolation_GpuMatchesPhysicalValueAndGradient()
        {
            string directory = Directory.CreateDirectory("TestResults/PerspectiveWeight").FullName;
            string path = Path.Combine(directory, System.Guid.NewGuid().ToString("N") + ".jsonl");
            Omni.Verification.Editor.PerspectiveWeightProbe.Run(path);
            Assert.AreEqual(5, File.ReadAllLines(path).Length);
        }

        [Test]
        public void FixedFunctionStencilShader_ConvertsWithRadialProgramAndKeepsRenderState()
        {
            // 取り込み試験（URPDemo の TerminalScene）で「non-URP render pipeline」と誤って分類され、その後は「プログラムが無い」
            // として拒否していた Shader です（2026-10-09 のユーザー判断で、変換器が頂点関数を足して変換する）。
            const string path = "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(FixedFunctionStencilSource, path);

            Assert.IsTrue(patched.Parsed);
            Assert.IsTrue(patched.FixedFunction.IsFixedFunction);
            Assert.IsTrue(patched.FixedFunction.IsConvertible, patched.FixedFunction.Reason);
            Assert.AreEqual(1, patched.FixedFunctionConvertedPasses);
            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(
                FixedFunctionStencilSource, path, patched, out string error), error);
            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateContract(
                FixedFunctionStencilSource, path, VersionedShaderConverter.ToContract(patched), out string contractError), contractError);
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateContract(
                FixedFunctionStencilSource, path, null, out _), "結果がない場合は変換前検証を通してはいけません。");

            string output = patched.Text;
            StringAssert.Contains("Shader \"Omni/Radial/SharedAssets/Shaders/HLSL/StencilOnly\"", output);
            // 他の変換済みの Pass と同じ頂点の写像（Scene View の Picking と同じ式）と、同じ深度の契約を持つ頂点・フラグメント関数です。
            StringAssert.Contains("#pragma vertex " + OmniFixedFunctionShaderConversion.VertexFunction, output);
            StringAssert.Contains("#pragma fragment " + OmniFixedFunctionShaderConversion.FragmentFunction, output);
            StringAssert.Contains(
                "OmniRadialCameraRelativeToHClip(OmniRadialObjectToCameraRelative(input.positionOS.xyz))", output);
            StringAssert.Contains(": TransformObjectToHClip(input.positionOS.xyz);", output);
            StringAssert.Contains(
                "OmniRadialResolveFragmentDepth(input.depthPositionOS, input.positionCS.z)", output);
            StringAssert.Contains(
                "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"", output);
            StringAssert.Contains("_RadialGlobal_UseRadialTransform(", output);

            ShaderLabDocument source = Parse(FixedFunctionStencilSource);
            ShaderLabDocument converted = Parse(output);
            SubShaderNode sourceSub = source.Shader.SubShaders[0];
            SubShaderNode convertedSub = converted.Shader.SubShaders[0];
            Assert.AreEqual("True", convertedSub.Tags.Find(OmniShaderPatcher.RadialTagName));
            foreach (KeyValuePair<string, string> tag in sourceSub.Tags.Entries)
            {
                Assert.AreEqual(tag.Value, convertedSub.Tags.Find(tag.Key), "SubShader のタグ " + tag.Key);
            }

            // 元の Pass は同じ番号のまま（Render Objects の上書きは Pass の番号で選ぶ）、選択・Picking のパスは後ろに足します。
            Assert.AreEqual(3, convertedSub.Passes.Count);
            Assert.AreEqual(1, convertedSub.Passes[0].Programs.Count);
            Assert.AreEqual("ScenePickingPass", convertedSub.Passes[1].Name);
            Assert.AreEqual("SceneSelectionPass", convertedSub.Passes[2].Name);

            // 描画の状態（Stencil、ColorMask、ZWrite、LOD）は、SubShader でも Pass でも元と同じ並びのままです。
            CollectionAssert.AreEqual(
                StateTokens(source, sourceSub.OpenBrace, sourceSub.CloseBrace),
                StateTokens(converted, convertedSub.OpenBrace, convertedSub.CloseBrace));
            CollectionAssert.AreEqual(
                StateTokens(source, sourceSub.Passes[0].OpenBrace, sourceSub.Passes[0].CloseBrace),
                StateTokens(converted, convertedSub.Passes[0].OpenBrace, convertedSub.Passes[0].CloseBrace));
            AssertUnityPerMaterialMatchesRadialProperties(output);
        }

        private sealed class RadialOnlyConverter : Omni.VersionedConversion.IVersionedShaderConverter
        {
            public Omni.VersionedConversion.ShaderConversionResult Patch(string source, string sourcePath,
                string uniqueShaderName, Omni.VersionedConversion.IShaderSourceAccess sources) =>
                throw new AssertionException("Standard BRG must not call the Radial converter.");
        }

        [Test]
        public void StandardBrgMask_UsesOnlyTheSelectedConverter()
        {
            const string name = "Hidden/Tests/VersionedMask";
            Assert.IsFalse(OmniShaderGenerator.TryGenerateStandardBrgShader(new RadialOnlyConverter(),
                FixedFunctionStencilSource, name, out var unavailable, out var reason));
            Assert.IsNull(unavailable);
            Assert.IsNotEmpty(reason);
            Assert.IsTrue(OmniShaderGenerator.TryGenerateStandardBrgShader(new VersionedShaderConverter(),
                FixedFunctionStencilSource, name, out var generated, out reason), reason);
            StringAssert.Contains("Shader \"" + name + "\"", generated);
            StringAssert.Contains("DOTS_INSTANCING_ON", generated);
            StringAssert.DoesNotContain("RadialInject", generated);
        }

        [Test]
        public void StandardBrgMask_KeepsPassStateAndUsesStandardProjection()
        {
            const string generatedName = "Hidden/Tests/StandardMask";
            string source = FixedFunctionStencilSource.Replace("Custom/StencilOnly", "Tests/OtherMask")
                .Replace("Pass{}", "Pass{ Name \"Front\" Cull Front } Pass{ Name \"Back\" Cull Back }");
            Assert.IsTrue(OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                source, generatedName, out string output, out string reason), reason);
            Assert.AreEqual(source.Replace("Tests/OtherMask", generatedName),
                Regex.Replace(output, @"\nHLSLPROGRAM[\s\S]*?ENDHLSL\n", ""));
            Assert.AreEqual(2, Regex.Matches(output, "UNITY_SETUP_INSTANCE_ID\\(").Count);
            Assert.AreEqual(2, Regex.Matches(output, "TransformObjectToHClip\\(").Count);
            StringAssert.DoesNotContain("RadialInject", output);
            StringAssert.DoesNotContain("SV_Depth", output);
            Assert.AreEqual(Omni.Editor.Build.OmniBrgOverrideCompatibility.Compatible,
                Omni.Editor.Build.OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    output, false, out reason), reason);
            Assert.AreNotEqual(Omni.Editor.Build.OmniBrgOverrideCompatibility.Compatible,
                Omni.Editor.Build.OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    output, true, out _));
            Assert.IsFalse(OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                output, generatedName + "Again", out var duplicate, out _));
            Assert.IsNull(duplicate);
        }

        [Test]
        public void StandardBrgMask_RejectsUnsafeInputWithoutPartialOutput()
        {
            foreach (string source in new[] { null, "", "Shader", FixedFunctionTexturedSource,
                FixedFunctionStencilSource.Replace("ColorMask 0", "ColorMask RGBA"),
                FixedFunctionStencilSource.Replace("Pass{}", "Pass{} Pass{ ColorMask R }") })
            {
                Assert.IsFalse(OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                    source, "Hidden/Tests/Mask", out var output, out var reason));
                Assert.IsNull(output);
                Assert.IsNotEmpty(reason);
            }
            foreach (string name in new[] { "Custom/StencilOnly", "Bad\"Name", "Bad\nName" })
                Assert.IsFalse(OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(
                    FixedFunctionStencilSource, name, out _, out _));
        }

        [Test]
        public void FixedFunctionStencilShader_ConvertedPassMeetsTheSceneBrgContracts()
        {
            // 上書きの Material（Render Objects）と Scene BRG の sidecar の両方で、同じ生成物から DOTS の経路が作れること。
            const string path = "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
            string output = OmniShaderGenerator.PatchText(FixedFunctionStencilSource, path).Text;

            Assert.AreEqual(
                Omni.Editor.Build.OmniBrgOverrideCompatibility.Compatible,
                Omni.Editor.Build.OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    output, true, out string reason),
                reason);

            // Scene BRG の sidecar の書き換え（RadialSceneBrgEditorIntegration.TryPlanBrgShader と同じ順）を通します。
            string sidecar = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareBrgShaderProgramsForTests(
                Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.RewriteBrgRadialPropertyAccessForTests(
                    Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.StripBrgOnlyRadialMaterialPropertiesForTests(
                        output)));
            int programs = Regex.Matches(sidecar, "HLSLPROGRAM").Count;
            Assert.AreEqual(3, programs, "固定機能の Pass と選択・Picking の2つのパスです。");
            Assert.AreEqual(programs, Regex.Matches(sidecar, "#pragma multi_compile DOTS_INSTANCING_ON").Count);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", sidecar);
            // LabelVisible の宣言は sidecar の書き換えが消せる形で書きます（消せないと cbuffer の中に関数の宣言が残ります）。
            StringAssert.DoesNotContain("_RadialGlobal_LabelVisible", sidecar);
            StringAssert.DoesNotContain("OmniRadialLabelVisibleValue", sidecar);
        }

        [TestCase("Pass-level ColorMask with URP tag",
            "Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n        Pass { ColorMask 0 ZWrite Off }", 1)]
        [TestCase("Render state with properties and LightMode",
            "Cull [_Cull]\n        ZTest [_ZTest]\n        Blend [_Src] [_Dst], One Zero\n        BlendOp Add\n" +
            "        Pass\n        {\n            Name \"Mask\"\n            Tags { \"LightMode\" = \"UniversalForward\" }\n" +
            "            ColorMask 0\n            Offset 0, 0\n            AlphaToMask Off\n            Conservative True\n" +
            "            ZClip False\n            Stencil { Ref [_Ref] Comp Always Pass Replace }\n        }", 1)]
        [TestCase("Blend and BlendOp forms",
            "ColorMask 0\n        Blend Off\n        BlendOp Max\n" +
            "        Pass { Blend One Zero BlendOp Add, Max }\n" +
            "        Pass { Blend 1 One Zero Blend SrcAlpha OneMinusSrcAlpha, One Zero BlendOp 1 Add, Max }", 2)]
        [TestCase("Two passes",
            "ColorMask 0\n        Pass { Stencil { Ref 1 Comp Always Pass Replace } }\n" +
            "        Pass { Stencil { Ref 2 Comp Equal Pass IncrSat } ZWrite On }", 2)]
        public void FixedFunctionRenderStateOnlyShader_IsConverted(string label, string subShaderBody, int passes)
        {
            const string path = "Assets/Tests/FixedFunctionRenderState.shader";
            string source = "Shader \"Tests/FixedFunctionRenderState\"\n{\n    SubShader\n    {\n        " +
                subShaderBody + "\n    }\n}\n";
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(patched.FixedFunction.IsConvertible, label + ": " + patched.FixedFunction.Reason);
            Assert.AreEqual(passes, patched.FixedFunctionConvertedPasses, label);
            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error),
                label + ": " + error);

            // Properties ブロックの無い Shader にも、Radial の契約の Properties を足します。
            ShaderLabDocument converted = Parse(patched.Text);
            Assert.IsNotNull(converted.Shader.Properties, label);
            ShaderLabDocument original = Parse(source);
            for (int pass = 0; pass < passes; pass++)
            {
                PassNode sourcePass = original.Shader.SubShaders[0].Passes[pass];
                PassNode convertedPass = converted.Shader.SubShaders[0].Passes[pass];
                Assert.AreEqual(sourcePass.Name, convertedPass.Name, label);
                Assert.AreEqual(1, convertedPass.Programs.Count, label);
                CollectionAssert.AreEqual(
                    StateTokens(original, sourcePass.OpenBrace, sourcePass.CloseBrace),
                    StateTokens(converted, convertedPass.OpenBrace, convertedPass.CloseBrace),
                    label);
            }

            CollectionAssert.AreEqual(
                StateTokens(original, original.Shader.SubShaders[0].OpenBrace, original.Shader.SubShaders[0].CloseBrace),
                StateTokens(converted, converted.Shader.SubShaders[0].OpenBrace, converted.Shader.SubShaders[0].CloseBrace),
                label);
            AssertUnityPerMaterialMatchesRadialProperties(patched.Text);
        }

        // 期待する語は、理由の文（Editor の言語で訳される）に原文のまま入る、命令・タグ・Pass の名前です。
        [TestCase("SetTexture",
            "ColorMask 0\n        Pass { SetTexture [_MainTex] { combine texture } }", "SetTexture")]
        [TestCase("Lighting",
            "ColorMask 0 Lighting On\n        Pass { }", "Lighting")]
        [TestCase("Writes color",
            "Pass { ZWrite On }", "SubShader#0 Pass#0")]
        [TestCase("ColorMask from a property",
            "Pass { ColorMask [_ColorMask] }", "SubShader#0 Pass#0")]
        [TestCase("ColorMask of another render target",
            "Pass { ColorMask 0 1 }", "SubShader#0 Pass#0")]
        [TestCase("Offset",
            "ColorMask 0\n        Pass { Offset -1, -1 }", "Offset -1, -1")]
        [TestCase("AlphaToMask",
            "ColorMask 0 AlphaToMask On\n        Pass { }", "AlphaToMask On")]
        [TestCase("LightMode",
            "ColorMask 0\n        Pass { Tags { \"LightMode\" = \"ShadowCaster\" } }", "ShadowCaster")]
        [TestCase("Render pipeline",
            "Tags { \"RenderPipeline\" = \"HDRenderPipeline\" }\n        ColorMask 0\n        Pass { }", "HDRenderPipeline")]
        [TestCase("Unknown command",
            "ColorMask 0\n        Pass { ZWrite Off Unknown }", "ZWrite Off Unknown")]
        // 値の数に幅のある命令（Blend／BlendOp）でも、後ろに続く知らない語は値として読まず、拒否する（Fail Closed）。
        [TestCase("Blend followed by an unknown word",
            "ColorMask 0\n        Pass { Blend One Zero Frobnicate }", "Blend One Zero Frobnicate")]
        [TestCase("BlendOp followed by an unknown word",
            "ColorMask 0\n        Pass { BlendOp Add Frobnicate 5 }", "BlendOp Add Frobnicate 5")]
        public void FixedFunctionShaderThatOmniCannotKeep_IsRejectedWithReason(
            string label, string subShaderBody, string expected)
        {
            const string path = "Assets/Tests/FixedFunctionRejected.shader";
            string source = "Shader \"Tests/FixedFunctionRejected\"\n{\n    SubShader\n    {\n        " +
                subShaderBody + "\n    }\n}\n";
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(patched.FixedFunction.IsFixedFunction, label);
            Assert.IsFalse(patched.FixedFunction.IsConvertible, label);
            Assert.AreEqual(0, patched.FixedFunctionConvertedPasses, label);
            StringAssert.DoesNotContain(OmniFixedFunctionShaderConversion.VertexFunction, patched.Text, label);
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error), label);
            StringAssert.Contains(path, error, label);
            StringAssert.Contains("Tests/FixedFunctionRejected", error, label);
            StringAssert.Contains(expected, error, label);
            StringAssert.Contains("OmniRadialShaderSubstitutes", error, label);
            StringAssert.DoesNotContain("non-URP render pipeline", error, label);
            StringAssert.DoesNotContain("Built-in Render Pipeline", error, label);
        }

        [Test]
        public void FixedFunctionCategoryShader_IsRejected()
        {
            // Category は中の SubShader へ描画の状態を渡す古い形で、受け継ぐ状態を確かめられないので変換しません。
            const string path = "Assets/Tests/FixedFunctionCategory.shader";
            const string source = @"Shader ""Tests/FixedFunctionCategory""
{
    Category
    {
        ColorMask 0
        SubShader { Pass { } }
    }
}";
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(patched.FixedFunction.IsFixedFunction);
            Assert.IsFalse(patched.FixedFunction.IsConvertible);
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error));
            StringAssert.Contains("Category", error);
            StringAssert.Contains("OmniRadialShaderSubstitutes", error);
        }

        [Test]
        public void ProgramlessShaderWithUsePass_IsNotClassifiedAsFixedFunction()
        {
            // UsePass は別の Shader の Pass（プログラムを持ち得る）を使うので、固定機能とは言えない。
            const string path = "Assets/Tests/UsePassOnly.shader";
            const string source = @"Shader ""Tests/UsePassOnly""
{
    SubShader
    {
        UsePass ""Tests/Other/MAIN""
        Pass { ColorMask 0 }
    }
}";
            Assert.IsFalse(OmniShaderPipelineValidator.IsFixedFunctionOnly(Parse(source)));
            Assert.IsTrue(OmniShaderPipelineValidator.IsFixedFunctionOnly(Parse(FixedFunctionStencilSource)));
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error));
            StringAssert.DoesNotContain("OmniRadialShaderSubstitutes", error);
        }

        [Test]
        public void FixedFunctionShaderGeneration_ReportsTheCauseInTheMaterialReason()
        {
            // 生成器の戻り値はパスだけなので、以前は切替の理由が「Radial Shader generation failed: パス」だけで、
            // 原因と直し方は Console にしか出なかった。Material の理由（切替の結果、Omni Manager）にも同じ原因を付ける。
            string shaderPath = FixedFunctionTempRoot + "/FixedFunctionTextured.shader";
            AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
            AssetDatabase.CreateFolder("Assets", FixedFunctionTempRoot.Substring("Assets/".Length));
            try
            {
                File.WriteAllText(Path.GetFullPath(shaderPath), FixedFunctionTexturedSource);
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.IsNotNull(shader, shaderPath);

                LogAssert.Expect(LogType.Error, new Regex(
                    @"^\[OmniShaderGen\] .*" + Regex.Escape(shaderPath)));
                string recordedFailure = null;
                void OnFailure(string path, string detail)
                {
                    if (path == shaderPath) recordedFailure = detail;
                }
                string reason;
                RadialMaterialPreparationService.ShaderGenerationFailed += OnFailure;
                try
                {
                    Assert.IsFalse(RadialMaterialPreparationService.TryResolveRadialShader(
                        shader, true, out Shader radial, out _, out reason));
                    Assert.IsNull(radial);
                }
                finally
                {
                    RadialMaterialPreparationService.ShaderGenerationFailed -= OnFailure;
                }
                Assert.IsNotNull(recordedFailure);
                StringAssert.Contains("SetTexture", recordedFailure);
                StringAssert.Contains("Radial Shader generation failed: " + shaderPath, reason);
                StringAssert.Contains("SetTexture", reason);
                StringAssert.Contains("OmniRadialShaderSubstitutes", reason);
                StringAssert.DoesNotContain("\n", reason, "理由は1行に収めます（最初の行だけを出す通知があるため）。");
                Assert.IsFalse(File.Exists(Path.GetFullPath(RadialMaterialConverter.GetOmniOutputPath(shaderPath))),
                    "変換しない Shader の写しを書いてはいけません。");
            }
            finally
            {
                AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
            }
        }

        /// <summary>
        /// 切替と同じ入口（<see cref="RadialMaterialPreparationService.TryResolveRadialShader"/>）で固定機能の StencilOnly を生成し、
        /// 足した Pass が標準と DOTS_INSTANCING_ON の両方の variant で D3D にコンパイルできること、Scene BRG の sidecar の
        /// 書き換えを通した本文も DOTS の variant でコンパイルできることを確かめます。
        /// </summary>
        [Test]
        public void FixedFunctionStencilShaderGeneration_CompilesForStandardDotsAndBrgSidecar()
        {
            string shaderPath = FixedFunctionTempRoot + "/FixedFunctionStencil.shader";
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            string generatedFolder = Path.GetDirectoryName(generatedPath).Replace('\\', '/');
            string sidecarPath = FixedFunctionTempRoot + "/FixedFunctionStencil_BRG.shader";
            AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
            AssetDatabase.DeleteAsset(generatedFolder);
            AssetDatabase.CreateFolder("Assets", FixedFunctionTempRoot.Substring("Assets/".Length));
            try
            {
                // この開発環境には Radial 版に書き換えた同名の Custom/StencilOnly があるので、名前だけ替えて取り込みます。
                File.WriteAllText(Path.GetFullPath(shaderPath), FixedFunctionStencilSource.Replace(
                    "Custom/StencilOnly", "Tests/FixedFunctionStencil"));
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.IsNotNull(shader, shaderPath);

                Assert.IsTrue(RadialMaterialPreparationService.TryResolveRadialShader(
                    shader, true, out Shader radial, out _, out string reason), reason);
                Assert.AreEqual(generatedPath, AssetDatabase.GetAssetPath(radial));
                Assert.IsFalse(ShaderUtil.ShaderHasError(radial), generatedPath);
                Assert.IsTrue(RadialMaterialContract.DeclaresRadialTransform(radial),
                    "Radial 対応（_RadialGlobal_UseRadialTransform の宣言）と判定されません: " + generatedPath);
                AssertPassesCompile(radial, 3, new[] { 0 }, new[] { 1, 2 });

                string originalGuid = AssetDatabase.AssetPathToGUID(generatedPath);
                File.AppendAllText(Path.GetFullPath(generatedPath), "\n// Stale generated output fixture\n");
                Assert.IsTrue(OmniShaderGenerator.IsGeneratedShaderStale(shaderPath, out _));
                Assert.IsTrue(OmniShaderGenerator.TryUpdateGeneratedShader(shaderPath, out string updateError), updateError);
                Assert.AreEqual(originalGuid, AssetDatabase.AssetPathToGUID(generatedPath));
                Assert.IsFalse(OmniShaderGenerator.IsGeneratedShaderStale(shaderPath, out _));

                string sidecarText = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.RenameShaderDeclarationForTests(
                    Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareBrgShaderProgramsForTests(
                        Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.RewriteBrgRadialPropertyAccessForTests(
                            Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                                .StripBrgOnlyRadialMaterialPropertiesForTests(
                                    File.ReadAllText(Path.GetFullPath(generatedPath))))),
                    "Hidden/OmniTests/FixedFunctionStencilBrg");
                File.WriteAllText(Path.GetFullPath(sidecarPath), sidecarText);
                AssetDatabase.ImportAsset(sidecarPath, ImportAssetOptions.ForceSynchronousImport);
                Shader sidecar = AssetDatabase.LoadAssetAtPath<Shader>(sidecarPath);
                Assert.IsNotNull(sidecar, sidecarPath);
                Assert.IsFalse(ShaderUtil.ShaderHasError(sidecar), sidecarPath);
                AssertPassesCompile(sidecar, 3, new int[0], new[] { 0 }, dots: true);
            }
            finally
            {
                AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
                AssetDatabase.DeleteAsset(generatedFolder);
            }
        }

        /// <summary>
        /// URP の SubShader の Pass を D3D でコンパイルします。<paramref name="bothVariants"/> は標準と DOTS_INSTANCING_ON、
        /// <paramref name="singleVariant"/> は標準（<paramref name="dots"/> なら DOTS_INSTANCING_ON）だけです。
        /// </summary>
        private static void AssertPassesCompile(
            Shader shader, int passCount, int[] bothVariants, int[] singleVariant, bool dots = false)
        {
            Assert.IsTrue(OmniUrpSubshader.TryGetIndex(shader, out int subshaderIndex), shader.name);
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(subshaderIndex);
            Assert.AreEqual(passCount, subshader.PassCount, shader.name);
            var plans = new List<KeyValuePair<int, string[]>>();
            foreach (int pass in bothVariants)
            {
                plans.Add(new KeyValuePair<int, string[]>(pass, new string[0]));
                plans.Add(new KeyValuePair<int, string[]>(pass, new[] { "DOTS_INSTANCING_ON" }));
            }

            foreach (int pass in singleVariant)
            {
                plans.Add(new KeyValuePair<int, string[]>(
                    pass, dots ? new[] { "DOTS_INSTANCING_ON" } : new string[0]));
            }

            foreach (KeyValuePair<int, string[]> plan in plans)
            {
                ShaderData.Pass pass = subshader.GetPass(plan.Key);
                foreach (UnityEditor.Rendering.ShaderType stage in new[]
                         {
                             UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment,
                         })
                {
                    ShaderData.VariantCompileInfo info = pass.CompileVariant(
                        stage, plan.Value, UnityEditor.Rendering.ShaderCompilerPlatform.D3D12,
                        BuildTarget.StandaloneWindows64);
                    Assert.IsTrue(info.Success,
                        $"{shader.name} pass={plan.Key} ({pass.Name}) [{string.Join(",", plan.Value)}] {stage}: " +
                        string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message)));
                }
            }
        }

        /// <summary>
        /// 本体（波括弧の間）の描画の状態の並びです。プログラム、Tags のブロック（変換器が OmniRadial のタグを足す）と、
        /// 中の Pass のブロックは除きます。
        /// </summary>
        private static List<string> StateTokens(ShaderLabDocument document, int openBrace, int closeBrace)
        {
            string text = document.Source;
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(text);
            var state = new List<string>();
            int index = tokens.FindIndex(token => token.Span.Start == openBrace) + 1;
            Assert.Greater(index, 0, "本体の開き括弧が見つかりません。");
            while (index < tokens.Count && tokens[index].Span.Start < closeBrace)
            {
                ShaderLabToken token = tokens[index];
                bool skippedBlock = (token.IsWord(text, "Tags") || token.IsWord(text, "Pass")) &&
                    index + 1 < tokens.Count && tokens[index + 1].Kind == ShaderLabTokenKind.BraceOpen;
                if (skippedBlock)
                {
                    int depth = 0;
                    int end = index + 1;
                    for (; end < tokens.Count; end++)
                    {
                        if (tokens[end].Kind == ShaderLabTokenKind.BraceOpen) depth++;
                        else if (tokens[end].Kind == ShaderLabTokenKind.BraceClose && --depth == 0) break;
                    }

                    index = end + 1;
                    continue;
                }

                if (token.Kind != ShaderLabTokenKind.Program)
                {
                    state.Add(token.Span.Of(text));
                }

                index++;
            }

            return state;
        }

        /// <summary>
        /// 足したプログラムの UnityPerMaterial が、変換器が Properties に足した Radial の property と同じ名前・型の組であること
        /// （Properties と cbuffer の食い違いは SRP Batcher と Scene BRG を壊します）。
        /// </summary>
        private static void AssertUnityPerMaterialMatchesRadialProperties(string output)
        {
            var declared = new SortedSet<string>();
            foreach (Match match in Regex.Matches(output, @"(_RadialGlobal_\w+)\(""[^""]*"",\s*(Float|Vector)\)"))
            {
                declared.Add((match.Groups[2].Value == "Vector" ? "float4 " : "float ") + match.Groups[1].Value + ";");
            }

            Match cbuffer = Regex.Match(output, @"CBUFFER_START\(UnityPerMaterial\)(?<body>.*?)CBUFFER_END",
                RegexOptions.Singleline);
            Assert.IsTrue(cbuffer.Success, "UnityPerMaterial がありません。");
            var fields = new SortedSet<string>();
            foreach (string line in cbuffer.Groups["body"].Value.Split('\n'))
            {
                if (line.Trim().Length > 0) fields.Add(line.Trim());
            }

            Assert.AreEqual(OmniShaderPatcher.RadialMaterialPropertyDeclarations().Count, declared.Count, "Radial の契約の Properties の数です。");
            CollectionAssert.AreEqual(declared, fields);
        }

        private static ShaderLabDocument Parse(string source)
        {
            Assert.IsTrue(ShaderLabParser.TryParse(
                source, out ShaderLabDocument document, out string error, out _), error);
            return document;
        }

        [Test]
        public void BrpOnlyShader_IsRejected()
        {
            const string path = "Assets/Tests/LegacyTmp.shader";
            const string source = @"Shader ""Legacy/TextMeshPro""
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error));
            StringAssert.Contains("Built-in Render Pipeline", error);
            StringAssert.Contains(path, error);
        }

        [Test]
        public void UrpShader_IsAccepted()
        {
            const string path = "Assets/Tests/TmpUrp.shader";
            const string source = @"Shader ""Tests/TextMeshPro URP""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass
        {
            HLSLPROGRAM
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error), error);
        }

        [Test]
        public void UrpShaderWithBrpFallback_IsAccepted()
        {
            const string path = "Assets/Tests/UrpWithFallback.shader";
            const string source = @"Shader ""Tests/UrpWithFallback""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass { HLSLPROGRAM ENDHLSL }
    }
    SubShader
    {
        Pass { CGPROGRAM ENDCG }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error), error);
        }

        [Test]
        public void InlineUrpLitWithoutRadialLightingRewrite_IsRejected()
        {
            const string path = "Assets/Tests/InlineUrpLit.shader";
            const string source = @"Shader ""Tests/InlineUrpLit""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass
        {
            Tags { ""LightMode"" = ""UniversalForward"" }
            HLSLPROGRAM
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl""
            half4 frag(InputData inputData, SurfaceData surfaceData) : SV_Target
            {
                return UniversalFragmentPBR(inputData, surfaceData);
            }
            ENDHLSL
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error));
            StringAssert.Contains("URP Lit Shader", error,
                "診断文はEditor言語で翻訳されるため、分類を示す言語共通語で確認します。");
            StringAssert.Contains(path, error);
        }

        [Test]
        public void BatchContainingBrp_IsRejectedBeforeGeneration()
        {
            var sources = new List<OmniShaderPipelineValidator.SourceText>
            {
                new OmniShaderPipelineValidator.SourceText(
                    "Assets/Tests/Allowed.shader",
                    @"Shader ""Tests/Allowed"" { SubShader { Tags { ""RenderPipeline""=""UniversalPipeline"" } Pass { HLSLPROGRAM ENDHLSL } } }"),
                new OmniShaderPipelineValidator.SourceText(
                    "Assets/Tests/Rejected.shader",
                    @"Shader ""Tests/Rejected"" { SubShader { Pass { CGPROGRAM ENDCG } } }")
            };

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateAllText(
                sources, out string report));
            StringAssert.Contains("Assets/Tests/Rejected.shader", report);
            StringAssert.DoesNotContain("Assets/Tests/Allowed.shader\n", report);
        }

        [TestCase("Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph")]
        [TestCase("Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph")]
        public void OfficialTmpUrpShaderGraph_IsAcceptedAndManagerGeneratesRadialCopy(
            string sourcePath)
        {
            string sourceBefore = File.ReadAllText(Path.GetFullPath(sourcePath));
            Assert.IsTrue(
                OmniShaderPipelineValidator.TryValidatePath(sourcePath, out string error),
                error);

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.AreEqual(
                Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath),
                generatedPath);
            Assert.IsTrue(File.Exists(Path.GetFullPath(generatedPath)), generatedPath);

            string generatedFirst = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.Contains("RadialKeepObjectPosition", generatedFirst,
                "Radial頂点ノードが注入されていません");
            StringAssert.Contains("_RadialGlobal_UseRadialTransform", generatedFirst,
                "Radial契約プロパティが注入されていません");
            bool isLitGraph = sourcePath.EndsWith("TMP_SDF-URP Lit.shadergraph", System.StringComparison.OrdinalIgnoreCase);
            if (isLitGraph)
            {
                StringAssert.Contains("RadialGetLogicalViewDirection", generatedFirst,
                    "Lit GraphにLogical視線Custom Functionが注入されていません");
                StringAssert.Contains("RadialPreserveEmission", generatedFirst,
                    "Lit GraphにEmission恒等Custom Functionが注入されていません");
                StringAssert.Contains("VertexDescription.OmniLogicalViewDirection#3", generatedFirst,
                    "Lit GraphにLogical視線CustomInterpolator Blockが注入されていません");
                StringAssert.Contains("customBlockNodeName", generatedFirst,
                    "Lit GraphにLogical視線CustomInterpolator Nodeが注入されていません");
            }
            else
            {
                StringAssert.DoesNotContain("RadialGetLogicalViewDirection", generatedFirst,
                    "Unlit Graphへ不要なLogical視線Custom Functionを注入しました");
                StringAssert.DoesNotContain("RadialPreserveEmission", generatedFirst,
                    "Unlit Graphへ不要なEmission Custom Functionを注入しました");
            }
            Assert.AreEqual(sourceBefore, File.ReadAllText(Path.GetFullPath(sourcePath)),
                "Managerが公式TMP ShaderGraph原本を書き換えました");

            // Generateは生成内容が変わった時点でImportする。ここで同じGraphを
            // 強制再Importせず、生成器の通常経路でShaderとして読めることを検査する。
            Shader generatedShader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.IsNotNull(generatedShader, "生成ShaderGraphをShaderとしてロードできません");
            Assert.IsFalse(ShaderUtil.ShaderHasError(generatedShader),
                "生成ShaderGraphにコンパイルエラーがあります");

            Assert.AreEqual(generatedPath, OmniShaderGenerator.Generate(sourcePath));
            Assert.AreEqual(generatedFirst, File.ReadAllText(Path.GetFullPath(generatedPath)),
                "同じShaderGraphの再生成が冪等ではありません");
        }

        [Test]
        public void MigratedTmpMaterial_KeepsGuidAndUsesOfficialUrpLitGraph()
        {
            const string materialPath =
                "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
                "TMP_SDF_URP_Lit_LiberationSans.mat";
            const string expectedGuid = "96c9bcc553a8422bb0fd8c88d05a2684";
            const string shaderPath =
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";

            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            Assert.IsNotNull(material, materialPath);
            Assert.AreEqual(expectedGuid, AssetDatabase.AssetPathToGUID(materialPath),
                "Scene/Prefab参照を維持する既存Material GUIDが変化しました。");
            Assert.AreEqual(shaderPath, AssetDatabase.GetAssetPath(material.shader),
                "既存TMP Materialが公式URP Lit ShaderGraphを参照していません。");
        }
    }
}
