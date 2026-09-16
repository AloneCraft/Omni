using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using Omni.Editor.Manager.Radial;

using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 生成元から実行時ShaderまでがOmni Radial名称だけを公開することを検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniRadialNamingContractTests
    {
        private static readonly string LegacyFunctionPrefix = "Scale" + "SpaceRadial";
        private static readonly string LegacyMacroPrefix = "SCALE" + "SPACE_RADIAL";

        [Test]
        public void Patcher_EmitsOmniTagAndNeverEmitsLegacyTag()
        {
            const string path =
                "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            string source = File.ReadAllText(
                Omni.Converter.UnityAssetPathResolver.GetFullPath(path));

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, path);

            Assert.That(result.Parsed, Is.True);
            Assert.That(result.InjectedCount, Is.GreaterThan(0));
            Assert.That(result.Text, Does.Contain("\"OmniRadial\" = \"True\""));
            Assert.That(result.Text, Does.Not.Contain(LegacyFunctionPrefix));
        }

        [TestCase("OmniRadial", "IsRadialMaterial")]
        [TestCase("OmniRadialRigidAnchor", "IsRigidAnchorMaterial")]
        public void RuntimeClassifier_RecognizesCanonicalShaderTag(
            string tagName,
            string classifierName)
        {
            string shaderSource =
                "Shader \"Hidden/Omni/NamingContract/" + tagName + "\"\n" +
                "{\n" +
                "    Properties { _RadialGlobal_UseRadialTransform (\"Use Radial\", Float) = 0 }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"" + tagName + "\" = \"tRuE\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            float4 vert(float4 p : POSITION) : SV_POSITION { return p; }\n" +
                "            float4 frag() : SV_Target { return 1; }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
            Shader shader = ShaderUtil.CreateShaderAsset(shaderSource);
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                MethodInfo classifier = typeof(RadialGlobalRenderSystem).GetMethod(
                    classifierName,
                    BindingFlags.Static | BindingFlags.NonPublic);

                Assert.That(classifier, Is.Not.Null);
                Assert.That(
                    material.GetTag(tagName, searchFallbacks: false, defaultValue: string.Empty),
                    Is.EqualTo("tRuE").IgnoreCase);
                Assert.That(classifier.Invoke(null, new object[] { material }), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(shader);
            }
        }

        [Test]
        public void ActiveShaderContract_HasNoLegacyRadialIdentifiers()
        {
            string[] roots =
            {
                "Assets/Omni",
                "Assets/Omni" + "Verification",
                "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface",
                "Assets/Development/Tests/EditMode/PlanetSurface",
            };
            var failures = new List<string>();
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".cs", ".hlsl", ".shader", ".shadergraph", ".vfx", ".txt", ".json",
            };

            foreach (string file in roots
                         .Where(Directory.Exists)
                         .SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                         .Where(file => extensions.Contains(Path.GetExtension(file))))
            {
                string text = File.ReadAllText(file);
                if (text.Contains(LegacyFunctionPrefix, StringComparison.Ordinal) ||
                    text.Contains(LegacyMacroPrefix, StringComparison.Ordinal))
                {
                    failures.Add(file.Replace('\\', '/'));
                }
            }

            Assert.That(failures, Is.Empty,
                "有効なShader契約に旧Radial識別子が残っています:\n" +
                string.Join("\n", failures));
        }

        [Test]
        public void GeneratedContractMigration_ChangesOnlyCanonicalNamesAndIsIdempotent()
        {
            string source =
                "Tags { \"" + LegacyFunctionPrefix + "\"=\"True\" }\n" +
                "#ifndef " + LegacyMacroPrefix + "_INCLUDED\n" +
                "float3 " + LegacyFunctionPrefix + "Position(float3 value) { return value; }\n" +
                "ZWrite On\n";

            string once = OmniRadialGeneratedContractMigrator.RewriteLegacyContractText(
                source,
                out int firstReplacementCount);
            string twice = OmniRadialGeneratedContractMigrator.RewriteLegacyContractText(
                once,
                out int secondReplacementCount);

            Assert.That(firstReplacementCount, Is.EqualTo(3));
            Assert.That(secondReplacementCount, Is.Zero);
            Assert.That(twice, Is.EqualTo(once));
            Assert.That(once, Does.Contain("\"OmniRadial\"=\"True\""));
            Assert.That(once, Does.Contain("OMNI_RADIAL_INCLUDED"));
            Assert.That(once, Does.Contain("OmniRadialPosition"));
            Assert.That(once, Does.Contain("ZWrite On"));
            Assert.That(once, Does.Not.Contain(LegacyFunctionPrefix));
            Assert.That(once, Does.Not.Contain(LegacyMacroPrefix));
        }

        [Test]
        public void EditorSettings_UsesCanonicalSerializedTypeIdentifier()
        {
            const string path = "ProjectSettings/OmniEditorSettings.asset";
            string text = File.ReadAllText(path);

            Assert.That(
                text,
                Does.Contain(
                    "m_EditorClassIdentifier: Omni.Editor::Omni.Editor.State.OmniEditorSettings"));
            Assert.That(text, Does.Not.Contain("Scale" + "SpaceEditorSettings"));
        }
    }
}
