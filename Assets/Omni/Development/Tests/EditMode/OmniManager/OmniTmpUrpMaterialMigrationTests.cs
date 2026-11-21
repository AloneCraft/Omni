using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TMPのURP移行契約を、実際にBRGが停止したCameraCombinationVerificationを
    /// 小さな対象として検証します。全Sceneの再変換はこのテストでは行いません。
    /// </summary>
    [TestFixture]
    public sealed class OmniTmpUrpMaterialMigrationTests
    {
        private const string CameraCombinationScenePath =
            "Assets/Omni/Development/Verification/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
        private const string FallbackFontAssetPath =
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "LiberationSansSDF-Fallback.asset";
        private const string CameraCubeSourceMaterialPath =
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string GenerationTempMaterialPath =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/TmpUrpGeneration.Temp.mat";
        private const string RadialContractProperty =
            "_RadialGlobal_UseRadialTransform";

        private Scene m_OpenedScene;
        private bool m_OwnedScene;

        [TearDown]
        public void TearDown()
        {
            if (m_OwnedScene && m_OpenedScene.IsValid() && m_OpenedScene.isLoaded)
                EditorSceneManager.CloseScene(m_OpenedScene, true);
            m_OpenedScene = default;
            m_OwnedScene = false;
        }

        [Test]
        public void LegacyTmpShaderClassifier_RejectsBrpAndAcceptsBothUrpGraphs()
        {
            Assert.That(
                OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader"),
                Is.True);
            Assert.That(
                OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(
                    "Assets/Radial/User/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/" +
                    "TMP_SDF-Mobile.shader"),
                Is.True);
            Assert.That(
                OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(
                    OmniTmpUrpMaterialMigration.SourceShaderPath),
                Is.False);
            Assert.That(
                OmniTmpMaterialMigrationIsLegacy(
                    OmniTmpMaterialMigrationUnlitPath()),
                Is.False);
        }

        [Test]
        public void OfficialTmpUrpLitAndUnlitGraphs_ArePresent()
        {
            Shader lit = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniTmpUrpMaterialMigration.SourceShaderPath);
            Shader unlit = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniTmpMaterialMigrationUnlitPath());

            Assert.That(lit, Is.Not.Null, OmniTmpUrpMaterialMigration.SourceShaderPath);
            Assert.That(unlit, Is.Not.Null, OmniTmpMaterialMigrationUnlitPath());
            Assert.That(
                AssetDatabase.GetAssetPath(lit),
                Does.EndWith(".shadergraph"));
            Assert.That(
                AssetDatabase.GetAssetPath(unlit),
                Does.EndWith(".shadergraph"));
        }

        [Test]
        public void CameraCombinationVerification_HasNoReferencedLegacyTmpMaterial()
        {
            Scene scene = OpenCameraCombinationScene();
            Assert.That(
                OmniTmpUrpMaterialMigration.CountReferencedLegacyTmpMaterialsForTests(scene),
                Is.EqualTo(0),
                "Scene内の旧BRP TMP参照は、移行コマンド完了後に残ってはいけません。");
        }

        /// <summary>
        /// CameraCombinationVerificationのLogical camera表示Cubeは、保存されたSceneでは元のURP TMP Material
        /// （Authoring正本）を参照します。生成Radial Materialを直接参照させると、BRG Manifestのsource→sidecar
        /// 対応が切れるためです（<see cref="OmniTmpUrpMaterialMigration"/>、f67a887c）。
        /// </summary>
        [Test]
        public void CameraCombinationVerification_CameraCubeKeepsTheUrpSourceMaterial()
        {
            Scene scene = OpenCameraCombinationScene();
            Material source = AssetDatabase.LoadAssetAtPath<Material>(
                CameraCubeSourceMaterialPath);
            Assert.That(source, Is.Not.Null, CameraCubeSourceMaterialPath);

            bool foundSourceCube = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.name != "Cube" ||
                        renderer.GetComponentInParent<Omni.Logical.Transform>() == null)
                    {
                        continue;
                    }

                    foreach (Material material in renderer.sharedMaterials)
                    {
                        Assert.That(
                            AssetDatabase.GetAssetPath(material),
                            Does.Not.StartWith(OmniGeneratedAssetPaths.GeneratedRoot + "/"),
                            renderer.name + " が生成Radial Materialを直接参照しています。保存されるSceneは元のMaterialを参照します。");
                        foundSourceCube |= material == source;
                    }
                }
            }

            Assert.That(foundSourceCube, Is.True,
                "Camera可視化Cubeに元のURP TMP Materialが割り当てられていません。");
        }

        /// <summary>
        /// 生成物（Assets/Radial）は追跡せず、必要なときに作る方針です。保存済みの生成物に頼らず、公式URP TMP Graph
        /// から今のOmniが生成するRadial版が契約を持つことを確かめます。
        /// </summary>
        [Test]
        public void GeneratedRadialMaterial_FromTheOfficialUrpTmpGraph_ExposesRadialContract()
        {
            Shader urpShader = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniTmpUrpMaterialMigration.SourceShaderPath);
            Assert.That(urpShader, Is.Not.Null, OmniTmpUrpMaterialMigration.SourceShaderPath);

            var template = new Material(urpShader);
            try
            {
                AssertGeneratedRadialMaterialExposesContract(
                    template, "official URP TMP Lit graph");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(template);
            }
        }

        [Test]
        public void FallbackFontAssetEmbeddedMaterial_UsesOfficialUrpLitGraph()
        {
            Material embedded = null;
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(
                FallbackFontAssetPath);
            for (int index = 0; index < assets.Length; index++)
            {
                if (assets[index] is Material candidate)
                {
                    embedded = candidate;
                    break;
                }
            }

            Assert.That(embedded, Is.Not.Null, FallbackFontAssetPath);
            Assert.That(
                AssetDatabase.GetAssetPath(embedded.shader),
                Is.EqualTo(OmniTmpUrpMaterialMigration.SourceShaderPath));
        }

        [Test]
        public void MainFontAssetEmbeddedMaterial_UsesOfficialUrpLitGraphAndRadialSidecar()
        {
            Material embedded =
                OmniTmpUrpMaterialMigration.FindMainFontAssetEmbeddedMaterialForTests();
            Assert.That(embedded, Is.Not.Null,
                OmniTmpUrpMaterialMigration.MainFontAssetPath);
            Assert.That(AssetDatabase.GetAssetPath(embedded.shader),
                Is.EqualTo(OmniTmpUrpMaterialMigration.SourceShaderPath));

            // BRG sidecarの準備は、生成されたTMP MaterialがRadial契約を持つことを要求します。
            // 生成物は追跡しないので、埋め込みMaterialの複製から今のOmniが生成して確かめます。
            AssertGeneratedRadialMaterialExposesContract(
                embedded, "main font asset embedded material");
        }

        /// <summary>
        /// <paramref name="template"/> の複製を一時のsourceとして資産化し、Omni版を生成して契約を確かめます。
        /// 生成物と一時sourceは終わりに消し、GUID台帳もテスト専用の場所へ分けます。
        /// </summary>
        private static void AssertGeneratedRadialMaterialExposesContract(Material template, string label)
        {
            string manifestPath = "Temp/OmniTests/GuidManifest/TmpUrpGeneration.json";
            string manifestFullPath = Path.GetFullPath(manifestPath);
            if (File.Exists(manifestFullPath))
            {
                File.Delete(manifestFullPath);
            }

            OmniGuidManifest.SetManifestPathForTests(manifestPath);
            string generatedPath = null;
            try
            {
                var source = new Material(template) { name = "TmpUrpGeneration Temp" };
                AssetDatabase.CreateAsset(source, GenerationTempMaterialPath);
                generatedPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);

                Assert.That(
                    RadialMaterialPreparationService.TryEnsure(
                        source,
                        regenerateShader: false,
                        out Material generated,
                        out _,
                        out string reason),
                    Is.True,
                    label + ": " + reason);
                Assert.That(generated, Is.Not.Null, label);
                Assert.That(generated.shader, Is.Not.Null, label);
                Assert.That(generated.HasProperty(RadialContractProperty), Is.True,
                    label + ": 旧BRP TMP生成Materialが残るとBRG sidecar準備が停止します。");
                Assert.That(
                    AssetDatabase.GetAssetPath(generated.shader),
                    Does.Not.EndWith("TMP_SDF-Mobile.shader"),
                    label);
            }
            finally
            {
                if (!string.IsNullOrEmpty(generatedPath))
                {
                    AssetDatabase.DeleteAsset(generatedPath);
                }

                try
                {
                    AssetDatabase.DeleteAsset(GenerationTempMaterialPath);
                    OmniGuidManifest.RemoveEntriesForSourcePathPrefix(GenerationTempMaterialPath);
                    OmniGuidManifest.SaveIfDirty(OmniGuidManifest.SaveIntent.BestEffortMetadata);
                }
                finally
                {
                    OmniGuidManifest.SetManifestPathForTests(null);
                    if (File.Exists(manifestFullPath))
                    {
                        File.Delete(manifestFullPath);
                    }
                }
            }
        }

        private Scene OpenCameraCombinationScene()
        {
            Scene existing = SceneManager.GetSceneByPath(CameraCombinationScenePath);
            if (existing.IsValid() && existing.isLoaded)
                return existing;

            m_OpenedScene = EditorSceneManager.OpenScene(
                CameraCombinationScenePath,
                OpenSceneMode.Additive);
            m_OwnedScene = true;
            return m_OpenedScene;
        }

        private static string OmniTmpMaterialMigrationUnlitPath() =>
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph";

        private static bool OmniTmpMaterialMigrationIsLegacy(string shaderPath) =>
            OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(shaderPath);
    }
}
