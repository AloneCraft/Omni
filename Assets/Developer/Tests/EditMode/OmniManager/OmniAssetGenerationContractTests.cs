using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// EarthToMoon の Timeline と、開発用の Material の写しの AssetDatabase 契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniAssetGenerationContractTests
    {
        private const string PresentationClipScriptPath =
            "Assets/Omni/Demos/EarthToMoon/Runtime/Journey/EarthToMoonPresentationPlayableClip.cs";
        private const string TimelinePath =
            "Assets/Omni/Demos/EarthToMoon/Timeline/LunarGate.playable";
        private const string TimelineDefinitionPath =
            "Assets/Omni/Demos/EarthToMoon/Configuration/LunarGate.asset";
        private const string CopyFixtureRoot = "Assets/OmniMaterialCopyFixture";
        private const string BakedLitVerificationMaterialPath =
            "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/01_BakedLit_Source.mat";
        private const string BakedLitPreparationTempPath =
            "Assets/Developer/Tests/EditMode/OmniManager/BakedLitPreparation.Temp.mat";

        /// <summary>
        /// 生成物は購入者のプロジェクトのRadialルート（追跡しない）へ作ります。製品へ同梱するRadial成果物はありません。
        /// </summary>
        [Test]
        public void RadialOutputRoots_AreUserOwned()
        {
            Assert.That(
                OmniGeneratedAssetPaths.UserShaderRoot,
                Is.EqualTo("Assets/Radial/User"));
            Assert.That(
                OmniGeneratedAssetPaths.UserHlslRoot,
                Is.EqualTo("Assets/Radial/Hlsl"));
            Assert.That(
                OmniGeneratedAssetPaths.GeneratedRoot,
                Is.EqualTo("Assets/Radial"));
        }

        /// <summary>
        /// Timeline に保存される PlayableAsset は同名の MonoScript を持ち、
        /// LunarGateの現行Shot定義と同数の章から参照できることを保証します。
        /// </summary>
        [Test]
        public void EarthToMoonPresentationPlayableClip_HasOwnScriptAssetAndMatchesDefinition()
        {
            MonoScript script =
                AssetDatabase.LoadAssetAtPath<MonoScript>(PresentationClipScriptPath);
            Assert.That(script, Is.Not.Null, PresentationClipScriptPath);
            Assert.That(
                script.GetClass()?.FullName,
                Is.EqualTo("Omni.EarthToMoon.EarthToMoonPresentationPlayableClip"));

            int clipCount = 0;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(TimelinePath))
            {
                if (asset == null ||
                    !string.Equals(
                        asset.GetType().FullName,
                        "Omni.EarthToMoon.EarthToMoonPresentationPlayableClip",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                clipCount++;
                var serialized = new SerializedObject(asset);
                SerializedProperty scriptProperty = serialized.FindProperty("m_Script");
                Assert.That(scriptProperty, Is.Not.Null, asset.name);
                Assert.That(
                    scriptProperty.objectReferenceValue,
                    Is.SameAs(script),
                    asset.name);
            }

            UnityEngine.Object definition =
                AssetDatabase.LoadMainAssetAtPath(TimelineDefinitionPath);
            Assert.That(definition, Is.Not.Null, TimelineDefinitionPath);
            using var serializedDefinition = new SerializedObject(definition);
            SerializedProperty shots = serializedDefinition.FindProperty("m_Shots");
            Assert.That(shots, Is.Not.Null, "LunarGate definition must serialize m_Shots.");
            Assert.That(clipCount, Is.EqualTo(shots.arraySize - 1));

            string serializedTimeline = File.ReadAllText(TimelinePath);
            Assert.That(
                serializedTimeline,
                Does.Not.Contain("m_Script: {fileID: 0}"),
                "再生成後のTimelineにscriptlessな旧サブアセットを残してはいけません。");
            Assert.That(
                serializedTimeline,
                Does.Not.Contain("EarthToMoonPresentationClip"),
                "廃止した旧Presentation Clip型をTimelineへ残してはいけません。");
        }

        /// <summary>
        /// 開発用の Material の写しの GUID は、元の Material だけから決まります。元を移動しても、写しを消して作り直しても同じです。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void MaterialCopy_KeepsItsGuidWhenTheSourceMovesAndWhenItIsRecreated(bool embedded)
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            string sourcePath = CopyFixtureRoot + (embedded ? "/Source.asset" : "/Source.mat");
            string movedPath = CopyFixtureRoot + (embedded ? "/Moved/Renamed.asset" : "/Moved/Renamed.mat");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(CopyFixtureRoot));
            AssetDatabase.CreateFolder(CopyFixtureRoot, "Moved");
            try
            {
                var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Source" };
                material.SetColor("_BaseColor", Color.red);
                if (embedded)
                {
                    AssetDatabase.CreateAsset(new Mesh(), sourcePath);
                    AssetDatabase.AddObjectToAsset(material, sourcePath);
                    AssetDatabase.SaveAssets();
                }
                else
                {
                    AssetDatabase.CreateAsset(material, sourcePath);
                }

                string firstPath = EnsureCopy(material, out string guid);
                Assert.That(AssetDatabase.MoveAsset(sourcePath, movedPath), Is.Empty);
                material = Array.Find(AssetDatabase.LoadAllAssetsAtPath(movedPath), asset => asset is Material) as Material;
                string secondPath = EnsureCopy(material, out string movedGuid);
                Assert.That(secondPath, Is.Not.EqualTo(firstPath));
                Assert.That(movedGuid, Is.EqualTo(guid));
                Assert.That(File.Exists(firstPath), Is.False, "前の場所に、同じ元の写しが残りました。");

                Assert.That(AssetDatabase.DeleteAsset(secondPath), Is.True);
                Assert.That(EnsureCopy(material, out string recreatedGuid), Is.EqualTo(secondPath));
                Assert.That(recreatedGuid, Is.EqualTo(guid));
            }
            finally
            {
                AssetDatabase.DeleteAsset("Assets/Radial/Project/" + Path.GetFileName(CopyFixtureRoot));
                AssetDatabase.DeleteAsset(CopyFixtureRoot);
            }

            static string EnsureCopy(Material source, out string guid)
            {
                Assert.That(
                    RadialMaterialPreparationService.TryEnsure(source, regenerateShader: false, out Material copy, out _, out string reason),
                    Is.True, reason);
                string path = AssetDatabase.GetAssetPath(copy);
                Assert.That(path, Is.EqualTo(RadialMaterialConverter.GetOmniMaterialOutputPath(source)));
                Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red));
                Assert.That(copy.name, Is.EqualTo(Path.GetFileNameWithoutExtension(path)));
                guid = AssetDatabase.AssetPathToGUID(path);
                Assert.That(File.ReadAllText(path + ".meta"), Does.Contain(guid));
                return path;
            }
        }

        /// <summary>
        /// 標準URP Materialのsidecar生成では、事前解析で解決した同梱Shaderをそのまま使います。
        /// 旧ユーザー生成パスで再解決すると元Shaderのコピーが残り、Scene BRGの自動準備が失敗します。
        /// </summary>
        [Test]
        public void StandardUrpMaterialPreparation_UsesTheGeneratedShader()
        {
            RadialTestShaders.Load("Shaders/BakedLit.shader");
            Material verificationSource = AssetDatabase.LoadAssetAtPath<Material>(
                BakedLitVerificationMaterialPath);
            Assert.That(verificationSource, Is.Not.Null, BakedLitVerificationMaterialPath);
            Assert.That(verificationSource.shader, Is.Not.Null, BakedLitVerificationMaterialPath);

            string generatedPath = null;
            try
            {
                var source = new Material(verificationSource)
                {
                    name = "BakedLit Preparation Temp",
                };
                AssetDatabase.CreateAsset(source, BakedLitPreparationTempPath);

                Assert.That(
                    OmniShaderCatalogResolver.TryResolve(
                        source.shader, out Shader expectedShader, out string catalogReason),
                    Is.True,
                    catalogReason);

                generatedPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
                Assert.That(
                    RadialMaterialPreparationService.TryEnsure(
                        source,
                        regenerateShader: false,
                        out Material generated,
                        out _,
                        out string preparationReason),
                    Is.True,
                    preparationReason);

                Assert.That(generated, Is.Not.Null);
                Assert.That(generated.shader, Is.SameAs(expectedShader));
                Assert.That(generated.shader.isSupported, Is.True);
                Assert.That(
                    generated.HasProperty("_RadialGlobal_UseRadialTransform"),
                    Is.True);
                Assert.That(AssetDatabase.GetAssetPath(generated), Is.EqualTo(generatedPath));
            }
            finally
            {
                if (!string.IsNullOrEmpty(generatedPath))
                {
                    AssetDatabase.DeleteAsset(generatedPath);
                }

                AssetDatabase.DeleteAsset(BakedLitPreparationTempPath);
            }
        }

        /// <summary>
        /// main assetから参照されるサブアセットだけを保持し、過去の生成残骸を除去できることを保証します。
        /// </summary>
        [Test]
        public void ReferencedSubAssetCleaner_RemovesOnlyUnreferencedObjects()
        {
            const string assetPath =
                "Assets/Developer/Tests/EditMode/OmniManager/ReferencedSubAssetCleaner.Temp.mat";

            try
            {
                Shader shader = Shader.Find("Unlit/Texture") ??
                    Shader.Find("Hidden/InternalErrorShader");
                Assert.That(shader, Is.Not.Null);

                var material = new Material(shader);
                AssetDatabase.CreateAsset(material, assetPath);
                var referenced = new Texture2D(1, 1) { name = "Referenced" };
                var orphan = new Texture2D(1, 1) { name = "Orphan" };
                AssetDatabase.AddObjectToAsset(referenced, material);
                AssetDatabase.AddObjectToAsset(orphan, material);
                material.mainTexture = referenced;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssets();

                Assert.That(
                    ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(material),
                    Is.EqualTo(1));
                AssetDatabase.SaveAssets();

                UnityEngine.Object[] remaining =
                    AssetDatabase.LoadAllAssetsAtPath(assetPath);
                int referencedCount = 0;
                int orphanCount = 0;
                foreach (UnityEngine.Object asset in remaining)
                {
                    if (asset is not Texture2D texture)
                    {
                        continue;
                    }

                    referencedCount += texture.name == "Referenced" ? 1 : 0;
                    orphanCount += texture.name == "Orphan" ? 1 : 0;
                }

                Assert.That(remaining, Does.Contain(material));
                Assert.That(referencedCount, Is.EqualTo(1));
                Assert.That(orphanCount, Is.Zero);
            }
            finally
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
        }
    }
}
