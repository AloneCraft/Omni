using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// EarthToMoon の Timeline と、移動された元 Material に追従する生成物の
    /// AssetDatabase 契約を検証します。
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
        private const string MovedMaterialPath =
            "Assets/Omni/Development/Verification/Fixtures/Geometry/Logical/OriginalTransform/Y軸回転Cube.mat";
        private const string LegacyGeneratedMaterialPath =
            "Assets/Radial/Project/Scenes/LogicalOriginalTransform/Y軸回転Cube.mat";
        private const string PreviousGeneratedMaterialPath =
            "Assets/Radial/Project/Omni/Development/Scenes/Logical/OriginalTransform/Y軸回転Cube.mat";
        private const string BakedLitVerificationMaterialPath =
            "Assets/Omni/Core/Verification/Fixtures/Shaders/Materials/01_BakedLit_Source.mat";
        private const string BakedLitPreparationTempPath =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/BakedLitPreparation.Temp.mat";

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
            Assert.That(
                OmniGeneratedAssetPaths.MaterialMappingPath,
                Is.EqualTo("Assets/Radial/Mappings/MaterialShaderMappings.asset"));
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
        /// 元 Material を移動しても、生成済み Material は source identity で追跡され、
        /// 現行の正規パスへ同じ GUID のまま移行されることを保証します。
        /// </summary>
        [Test]
        public void MovedSourceMaterial_UsesCanonicalGeneratedPathAndPreservesGuid()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(MovedMaterialPath);
            Assert.That(source, Is.Not.Null, MovedMaterialPath);
            string previousGuid = AssetDatabase.LoadAssetAtPath<Material>(PreviousGeneratedMaterialPath) != null
                ? AssetDatabase.AssetPathToGUID(PreviousGeneratedMaterialPath) : string.Empty;

            Assert.That(
                RadialMaterialPreparationService.TryEnsure(
                    source,
                    regenerateShader: false,
                    out _,
                    out _,
                    out string reason),
                Is.True,
                reason);
            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.SaveAssets();

            string generatedPath =
                RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            Material generated = AssetDatabase.LoadAssetAtPath<Material>(generatedPath);

            Assert.That(generated, Is.Not.Null, generatedPath);
            // GUID の値は環境ごとの割当てなので固定値とは比べません。再生成しても同じ GUID を保つことを検査します。
            string guidAfterFirst = AssetDatabase.AssetPathToGUID(generatedPath);
            Assert.That(guidAfterFirst, Is.Not.Null.And.Not.Empty);
            if (!string.IsNullOrEmpty(previousGuid))
                Assert.That(guidAfterFirst, Is.EqualTo(previousGuid));
            Assert.That(
                RadialMaterialPreparationService.TryEnsure(
                    source,
                    regenerateShader: false,
                    out _,
                    out _,
                    out string secondReason),
                Is.True,
                secondReason);
            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.SaveAssets();
            Assert.That(
                AssetDatabase.AssetPathToGUID(generatedPath),
                Is.EqualTo(guidAfterFirst));
            Assert.That(
                AssetDatabase.LoadAssetAtPath<Material>(LegacyGeneratedMaterialPath),
                Is.Null,
                "同じsource identityの旧生成物を残してはいけません。");
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(PreviousGeneratedMaterialPath), Is.Null,
                "Fixtures への移動前の生成物を残してはいけません。");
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

            string manifestPath =
                "Temp/OmniTests/GuidManifest/StandardUrpMaterialPreparation.json";
            string manifestFullPath = Path.GetFullPath(manifestPath);
            if (File.Exists(manifestFullPath))
            {
                File.Delete(manifestFullPath);
            }
            OmniGuidManifest.SetManifestPathForTests(manifestPath);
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

                try
                {
                    AssetDatabase.DeleteAsset(BakedLitPreparationTempPath);
                    OmniGuidManifest.RemoveEntriesForSourcePathPrefix(
                        BakedLitPreparationTempPath);
                    OmniGuidManifest.SaveIfDirty(
                        OmniGuidManifest.SaveIntent.BestEffortMetadata);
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

        /// <summary>
        /// main assetから参照されるサブアセットだけを保持し、過去の生成残骸を除去できることを保証します。
        /// </summary>
        [Test]
        public void ReferencedSubAssetCleaner_RemovesOnlyUnreferencedObjects()
        {
            const string assetPath =
                "Assets/Omni/Development/Tests/EditMode/OmniManager/ReferencedSubAssetCleaner.Temp.mat";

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
