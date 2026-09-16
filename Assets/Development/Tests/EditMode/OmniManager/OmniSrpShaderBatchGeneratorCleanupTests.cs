using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換対象外の手書き helper から過去に誤生成された ShaderLab コピーを、
    /// 元アセットとマテリアル参照の両方で安全に判定する回帰テストです。
    /// </summary>
    [TestFixture]
    public class OmniSrpShaderBatchGeneratorCleanupTests
    {
        private const string TestSourcePath =
            "Assets/Omni/Runtime/Sharders/GeneratedHelperCleanupTestSource.shader";
        private const string TestGeneratedPath =
            "Assets/OmniUserData/Generated/User/Omni/Runtime/Sharders/GeneratedHelperCleanupTestSource.shader";
        private const string TestMaterialPath =
            "Assets/Development/Tests/EditMode/OmniManager/GeneratedHelperCleanupTest.mat";

        /// <summary>
        /// 実在する手書き helper の出力パスだけが、削除候補となる元アセットへ安全に逆引きできます。
        /// </summary>
        [Test]
        public void GeneratedExcludedHelperCopy_RequiresAnExistingSkippedSourceAsset()
        {
            const string generatedPath =
                "Assets/OmniUserData/Generated/User/Omni/Runtime/Sharders/RadialGlobalLit.shader";

            Assert.IsTrue(
                OmniSrpShaderBatchGenerator.TryGetExcludedHelperSourcePath(
                    generatedPath, out string sourcePath));
            Assert.AreEqual("Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader", sourcePath);
            Assert.IsTrue(Converter.RadialMaterialConverter.ShouldSkip(sourcePath));
            Assert.IsNotNull(AssetDatabase.LoadMainAssetAtPath(sourcePath));

            Assert.IsFalse(OmniSrpShaderBatchGenerator.TryGetExcludedHelperSourcePath(
                "Assets/OmniUserData/Generated/User/Omni/Runtime/Sharders/MissingHelper.shader", out _));
            Assert.IsFalse(OmniSrpShaderBatchGenerator.TryGetExcludedHelperSourcePath(
                "Assets/OmniUserData/Generated/User/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader", out _));
        }

        /// <summary>
        /// 生成コピーを材質が参照している場合は、掃除対象から外してコンパイル監査へ残します。
        /// </summary>
        [Test]
        public void GeneratedExcludedHelperCopy_ReferencedByMaterial_IsNotEligibleForCleanup()
        {
            try
            {
                CreateReferencedGeneratedHelperCopy();
                Assert.IsTrue(OmniSrpShaderBatchGenerator.TryGetExcludedHelperSourcePath(
                    TestGeneratedPath, out string sourcePath));
                Assert.AreEqual(TestSourcePath, sourcePath);
                Assert.IsFalse(OmniSrpShaderBatchGenerator.IsUnreferencedGeneratedCopyOfExcludedHelper(
                    TestGeneratedPath));
                CollectionAssert.DoesNotContain(
                    OmniSrpShaderBatchGenerator.CollectUnreferencedGeneratedCopiesOfExcludedHelpers(),
                    TestGeneratedPath);
            }
            finally
            {
                DeleteTestAssets();
            }
        }

        /// <summary>
        /// 材質が生成コピーを直接参照する最小の一時アセット組を作ります。
        /// Galaxy シーンや既存の生成物には触れません。
        /// </summary>
        private static void CreateReferencedGeneratedHelperCopy()
        {
            DeleteTestAssets();

            string sourceFullPath = Path.GetFullPath(TestSourcePath);
            string generatedFullPath = Path.GetFullPath(TestGeneratedPath);
            Directory.CreateDirectory(Path.GetDirectoryName(sourceFullPath));
            Directory.CreateDirectory(Path.GetDirectoryName(generatedFullPath));

            File.WriteAllText(sourceFullPath, BuildShader("Hidden/OmniTests/GeneratedHelperCleanupSource"));
            File.WriteAllText(generatedFullPath, BuildShader("Hidden/OmniTests/GeneratedHelperCleanupGenerated"));
            AssetDatabase.ImportAsset(TestSourcePath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(TestGeneratedPath, ImportAssetOptions.ForceSynchronousImport);

            Shader generatedShader = AssetDatabase.LoadAssetAtPath<Shader>(TestGeneratedPath);
            Assert.IsNotNull(generatedShader, "一時生成コピーをShaderとして読み込めません");

            var material = new Material(generatedShader);
            AssetDatabase.CreateAsset(material, TestMaterialPath);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// テストが作成した一時アセットだけを削除します。
        /// </summary>
        private static void DeleteTestAssets()
        {
            AssetDatabase.DeleteAsset(TestMaterialPath);
            AssetDatabase.DeleteAsset(TestGeneratedPath);
            AssetDatabase.DeleteAsset(TestSourcePath);
        }

        private static string BuildShader(string shaderName)
        {
            return "Shader \"" + shaderName + "\"\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma vertex Vert\n" +
                "            #pragma fragment Frag\n" +
                "            struct Attributes { float4 positionOS : POSITION; };\n" +
                "            struct Varyings { float4 positionCS : SV_POSITION; };\n" +
                "            Varyings Vert(Attributes input) { Varyings output; output.positionCS = input.positionOS; return output; }\n" +
                "            float4 Frag(Varyings input) : SV_Target { return float4(1, 1, 1, 1); }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
        }
    }
}
