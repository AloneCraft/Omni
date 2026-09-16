using System;
using NUnit.Framework;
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
            "Assets/Development/Tests/Functions/CameraCombinationVerification/CameraCombinationVerification.unity";
        private const string FallbackFontAssetPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "LiberationSansSDF-Fallback.asset";
        private const string FallbackGeneratedMaterialPath =
            "Assets/OmniUserData/Generated/Project/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/" +
            "FontsAndMaterials/LiberationSansSDF-Fallback_Materials/" +
            "LiberationSans_SDF_Material.mat";
        private const string MainGeneratedMaterialPath =
            "Assets/OmniUserData/Generated/Project/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/" +
            "FontsAndMaterials/LiberationSansSDF_Materials/" +
            "LiberationSans_SDF_Material.mat";
        private const string CameraCubeSourceMaterialPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string CameraCubeGeneratedMaterialPath =
            "Assets/OmniUserData/Generated/Project/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/" +
            "FontsAndMaterials/TMP_SDF_URP_Lit_LiberationSans.mat";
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
                    "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader"),
                Is.True);
            Assert.That(
                OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(
                    "Assets/OmniUserData/Generated/User/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/" +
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
        /// CameraCombinationVerificationのLogical camera表示Cubeが、通常TMP Materialへ
        /// 戻ってRadial表示から消える回帰を防ぎます。
        /// </summary>
        [Test]
        public void CameraCombinationVerification_CameraCubeUsesGeneratedRadialMaterial()
        {
            Scene scene = OpenCameraCombinationScene();
            Material source = AssetDatabase.LoadAssetAtPath<Material>(
                CameraCubeSourceMaterialPath);
            Material generated = AssetDatabase.LoadAssetAtPath<Material>(
                CameraCubeGeneratedMaterialPath);
            Assert.That(source, Is.Not.Null, CameraCubeSourceMaterialPath);
            Assert.That(generated, Is.Not.Null, CameraCubeGeneratedMaterialPath);
            Assert.That(generated.HasProperty(RadialContractProperty), Is.True);

            bool foundGeneratedCameraCube = false;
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
                            material,
                            Is.Not.SameAs(source),
                            renderer.name + " が非Radial TMP Materialを参照しています。");
                        foundGeneratedCameraCube |= material == generated;
                    }
                }
            }

            Assert.That(foundGeneratedCameraCube, Is.True,
                "Camera可視化Cubeに生成済みRadial TMP Materialが割り当てられていません。");
        }

        [Test]
        public void CameraCombinationFallbackGeneratedMaterial_ExposesRadialContract()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                FallbackGeneratedMaterialPath);
            Assert.That(material, Is.Not.Null, FallbackGeneratedMaterialPath);
            Assert.That(material.shader, Is.Not.Null, FallbackGeneratedMaterialPath);
            Assert.That(material.HasProperty(RadialContractProperty), Is.True,
                "旧BRP TMP生成Materialが残るとBRG sidecar準備が停止します。");
            Assert.That(
                AssetDatabase.GetAssetPath(material.shader),
                Does.Not.EndWith("TMP_SDF-Mobile.shader"));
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

            Material radial = AssetDatabase.LoadAssetAtPath<Material>(
                MainGeneratedMaterialPath);
            Assert.That(radial, Is.Not.Null, MainGeneratedMaterialPath);
            Assert.That(radial.HasProperty(RadialContractProperty), Is.True,
                "BRG sidecar preparation requires the generated TMP Material to expose the Radial contract.");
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
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph";

        private static bool OmniTmpMaterialMigrationIsLegacy(string shaderPath) =>
            OmniTmpUrpMaterialMigration.IsLegacyTmpShaderPathForTests(shaderPath);
    }
}
