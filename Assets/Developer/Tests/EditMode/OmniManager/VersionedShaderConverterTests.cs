using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.VersionedConversion;

namespace Omni.Editor.Manager.Tests
{
    public sealed class VersionedShaderConverterTests
    {
        private sealed class FakeSource : IShaderSourceAccess, IShaderFileSystem
        {
            internal readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Exists(string logicalPath) => logicalPath != null && Files.ContainsKey(logicalPath);
            public string ReadAllText(string logicalPath) =>
                logicalPath != null && Files.TryGetValue(logicalPath, out string text) ? text : null;
            public bool IsEngineInclude(string rawIncludePath) => false;
        }

        [Test]
        public void Adapter_NestedIncludes_PreservesNonemptySidecar()
        {
            const string path = "Packages/com.test.toon/Runtime/Shaders/Toon.shader";
            const string outer = "Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl";
            const string grade = "Packages/com.test.toon/Runtime/Shaders/BuiltIn/Grade.cginc";
            const string own = "Packages/com.test.toon/Runtime/Shaders/BuiltIn/Own.cginc";
            const string source = "Shader \"Nested\" { SubShader { Pass { HLSLPROGRAM\n" +
                "#include \"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl\"\nENDHLSL\n } } }";
            var files = new FakeSource();
            files.Files[outer] = "#include \"BuiltIn/Grade.cginc\"\n#include \"Own.cginc\"\n";
            files.Files[grade] = "// grade\n";
            files.Files[own] = "// own\n";

            OmniShaderPatcher.PatchResult original = OmniShaderPatcher.Patch(
                source, path, "Comparison/Nested", files, RadialPipelineProfile.Universal);
            HlslShaderRelativeIncludeFork.Result nested = HlslShaderRelativeIncludeFork.Apply(original.Text, path, files);
            original.Text = nested.Text;
            original.NestedIncludeSidecars.AddRange(nested.Sidecars);
            ShaderConversionResult result = new VersionedShaderConverter().Patch(source, path, "Comparison/Nested", files);

            Assert.That(original.Parsed, Is.True);
            Assert.That(original.NestedIncludeSidecars.Count, Is.EqualTo(1), "The fixture must produce a sidecar.");
            AssertSameApartFromNotes(original, result);
            Assert.That(result.NestedIncludeSidecars[0].Value, Does.Contain("Added in Omni"),
                "入れ子の写しにも、変更の説明が必要です。");
            Assert.That(result.NestedIncludeSidecars[0].Value, Does.Contain(grade));
            Assert.That(result.NestedIncludeSidecars[0].Value, Does.Contain(own));
        }

        [TestCase(true, TestName = "VersionedShaderConverter_RealUrpLit_PreservesPatchResult")]
        [TestCase(false, TestName = "VersionedShaderConverter_InvalidShader_PreservesPatchFailure")]
        public void AdapterMatchesExistingPatch(bool realUrp)
        {
            string path = realUrp
                ? "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"
                : "Assets/VersionedConverterFixture/Invalid.shader";
            string source = realUrp
                ? File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(path))
                : "Shader \"Invalid\" { SubShader { Pass {";
            OmniShaderPatcher.PatchResult original = OmniShaderGenerator.PatchText(source, path);
            ShaderConversionResult result = OmniShaderGenerator.PatchForGeneration(source, path);

            Assert.That(original, Is.Not.Null);
            Assert.That(result, Is.Not.Null);
            AssertSameApartFromNotes(original, result);
            Assert.That(result.Parsed, Is.EqualTo(original.Parsed));
            Assert.That(result.InjectedCount, Is.EqualTo(original.InjectedCount));
            Assert.That(result.LightingContractFailed, Is.EqualTo(original.LightingContractFailed));
            Assert.That(result.LightingContractFailureReason, Is.EqualTo(original.LightingContractFailureReason));
            Assert.That(result.IsFixedFunction, Is.EqualTo(original.FixedFunction.IsFixedFunction));
            Assert.That(result.FixedFunctionConvertible, Is.EqualTo(original.FixedFunction.IsConvertible));
            Assert.That(result.FixedFunctionReason, Is.EqualTo(original.FixedFunction.Reason));
            Assert.That(result.FixedFunctionConvertedPasses, Is.EqualTo(original.FixedFunctionConvertedPasses));
            Assert.That(result.Diagnostics.Count, Is.EqualTo(original.Diagnostics.Count));
            for (int i = 0; i < original.Diagnostics.Count; i++)
            {
                var expected = original.Diagnostics[i];
                var actual = result.Diagnostics[i];
                Assert.That(actual.SubShaderIndex, Is.EqualTo(expected.SubShaderIndex));
                Assert.That(actual.PassIndex, Is.EqualTo(expected.PassIndex));
                Assert.That(actual.PassLabel, Is.EqualTo(expected.PassLabel));
                Assert.That(actual.LightMode, Is.EqualTo(expected.LightMode));
                Assert.That(actual.Outcome.ToString(), Is.EqualTo(expected.Outcome.ToString()));
                Assert.That(actual.Detail, Is.EqualTo(expected.Detail));
                Assert.That(actual.IsNoteworthy, Is.EqualTo(expected.IsNoteworthy));
                Assert.That(actual.IsError, Is.EqualTo(expected.IsError));
                Assert.That(actual.ToString(), Is.EqualTo(expected.ToString()), "Diagnostic text must survive the version boundary.");
            }
            CollectionAssert.AreEqual(original.UnreachableReferences, result.UnreachableReferences);
            Assert.That(result.Parsed, Is.EqualTo(realUrp));
        }

        /// <summary>
        /// 版別の変換は、配布物に残すため、変えた行に説明のコメントを付けます。
        /// 説明を除けば、本文も入れ子の写しも、直接の変換と同じになること。
        /// </summary>
        private static void AssertSameApartFromNotes(
            OmniShaderPatcher.PatchResult original, ShaderConversionResult result)
        {
            Assert.That(original.Text, Does.Not.Contain("Added in Omni"), "前提: 直接の変換は説明を付けません。");
            Assert.That(result.Text, Does.Contain("Added in Omni"), "変えた行の説明が付いていません。");
            Assert.That(WithoutNotes(result.Text), Is.EqualTo(original.Text));
            Assert.That(result.NestedIncludeSidecars.Count, Is.EqualTo(original.NestedIncludeSidecars.Count));
            for (int i = 0; i < original.NestedIncludeSidecars.Count; i++)
            {
                Assert.That(result.NestedIncludeSidecars[i].Key, Is.EqualTo(original.NestedIncludeSidecars[i].Key));
                Assert.That(WithoutNotes(result.NestedIncludeSidecars[i].Value),
                    Is.EqualTo(original.NestedIncludeSidecars[i].Value));
            }
        }

        /// <summary>説明だけの行を消し、行末の説明を切り取ります。</summary>
        private static string WithoutNotes(string text)
        {
            if (text == null) return null;
            text = Regex.Replace(text,
                @"^[ \t]*//[^\r\n]*\b(?:Added|Removed) in Omni [^\r\n]*(?:\r\n|\n|\z)", string.Empty, RegexOptions.Multiline);
            return Regex.Replace(text, @" // Added in Omni [^\r\n]*", string.Empty);
        }
    }
}
