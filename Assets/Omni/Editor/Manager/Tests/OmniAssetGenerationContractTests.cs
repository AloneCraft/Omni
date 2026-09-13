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
            "Assets/Scenes/Demo/Earth to Moon/Scripts/EarthToMoonPresentationPlayableClip.cs";
        private const string TimelinePath =
            "Assets/Scenes/Demo/Earth to Moon/Timeline/LunarGate.playable";
        private const string MovedMaterialPath =
            "Assets/Scenes/Logical/OriginalTransform/Y軸回転Cube.mat";
        private const string LegacyGeneratedMaterialPath =
            "Assets/Omni/Generated/Project/Scenes/LogicalOriginalTransform/Y軸回転Cube.mat";
        private const string ExpectedGeneratedMaterialGuid =
            "e00c792c587b76e448aa30fadcaa9149";

        /// <summary>
        /// Timeline に保存される PlayableAsset は同名の MonoScript を持ち、
        /// LunarGate の7章すべてから参照できることを保証します。
        /// </summary>
        [Test]
        public void EarthToMoonPresentationPlayableClip_HasOwnScriptAssetAndSevenValidTimelineClips()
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

            Assert.That(clipCount, Is.EqualTo(7));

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
            Assert.That(
                AssetDatabase.AssetPathToGUID(generatedPath),
                Is.EqualTo(ExpectedGeneratedMaterialGuid));
            Assert.That(
                AssetDatabase.LoadAssetAtPath<Material>(LegacyGeneratedMaterialPath),
                Is.Null,
                "同じsource identityの旧生成物を残してはいけません。");
        }
    }
}
