using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests
{
    /// <summary>Streetの保存済み設定と一時的なFacing診断を、保存・再読込後の外部挙動で区別します。</summary>
    public sealed class AsteriaStreetActorConfigurationTests
    {
        private GameObject source, restored;
        private AsteriaStreetActorAssets assets;
        private string ownedAssetPath, ownedAssetGuid;

        [SetUp]
        public void SetUp()
        {
            ownedAssetPath = ownedAssetGuid = null;
            source = new GameObject("StreetActorConfigurationSource");
            restored = new GameObject("StreetActorConfigurationRestored");
            assets = ScriptableObject.CreateInstance<AsteriaStreetActorAssets>();
            assets.android = new AsteriaStreetActorAssets.Actor();
            assets.mech = new AsteriaStreetActorAssets.Actor();
            // Sceneから参照するSOと同じ永続参照を使います。既存の資産は変更しません。
            ownedAssetPath = "Assets/AsteriaActorConfigurationFixture_" + Guid.NewGuid().ToString("N") + ".asset";
            Assert.That(AssetDatabase.AssetPathToGUID(ownedAssetPath), Is.Empty);
            AssetDatabase.CreateAsset(assets, ownedAssetPath);
            ownedAssetGuid = AssetDatabase.AssetPathToGUID(ownedAssetPath);
            AssetDatabase.SaveAssetIfDirty(assets);
            Assert.That(EditorUtility.IsPersistent(assets), Is.True);
            Assert.That(ownedAssetGuid, Is.Not.Empty);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(source);
            UnityEngine.Object.DestroyImmediate(restored);
            if (!string.IsNullOrEmpty(ownedAssetGuid))
            {
                // 所有pathとGUIDの両方を照合し、別資産へ置き換わっていれば削除しません。
                Assert.That(AssetDatabase.AssetPathToGUID(ownedAssetPath), Is.EqualTo(ownedAssetGuid));
                Assert.That(AssetDatabase.DeleteAsset(ownedAssetPath), Is.True);
            }
            else if (assets != null && !EditorUtility.IsPersistent(assets))
            {
                UnityEngine.Object.DestroyImmediate(assets);
            }
        }

        [Test]
        public void ValidatedEnabledConfigurationSurvivesSerialization()
        {
            AsteriaStreet street = source.AddComponent<AsteriaStreet>();
            street.ConfigureValidatedActors(assets, Quaternion.Euler(0, 37, 0), Quaternion.Euler(0, 83, 0), true);
            AsteriaStreet clone = Restore(street);
            Assert.That(clone.ActorAssets, Is.SameAs(assets));
            Assert.That(clone.ActorFacingValidated, Is.True);
            Assert.That(clone.ActorsEnabled, Is.True);
        }

        [Test]
        public void DiagnosticConfigurationDoesNotPromoteSavedFacing()
        {
            AsteriaStreet street = source.AddComponent<AsteriaStreet>();
            street.SetActorAssets(assets);
            street.ConfigureActors(assets, Quaternion.Euler(0, 37, 0), Quaternion.Euler(0, 83, 0));
            AsteriaStreet clone = Restore(street);
            Assert.That(clone.ActorFacingValidated, Is.False);
            Assert.That(clone.ActorsEnabled, Is.False);
            StringAssert.Contains("diagnosticFacing=False", clone.DescribeActors());
        }

        [Test]
        public void ReconnectingAssetsInvalidatesSavedFacingAndEnableRequest()
        {
            AsteriaStreet street = source.AddComponent<AsteriaStreet>();
            street.ConfigureValidatedActors(assets, Quaternion.identity, Quaternion.identity, true);
            street.SetActorAssets(assets);
            AsteriaStreet clone = Restore(street);
            Assert.That(clone.ActorAssets, Is.SameAs(assets));
            Assert.That(clone.ActorFacingValidated, Is.False);
            Assert.That(clone.ActorsEnabled, Is.False);
        }

        [Test]
        public void InvalidFacingLeavesPreviouslyValidatedConfigurationIntact()
        {
            AsteriaStreet street = source.AddComponent<AsteriaStreet>();
            street.ConfigureValidatedActors(assets, Quaternion.identity, Quaternion.identity, true);
            string before = EditorJsonUtility.ToJson(street);
            Assert.Throws<ArgumentException>(() => street.ConfigureValidatedActors(assets,
                new Quaternion(float.NaN, 0, 0, 1), Quaternion.identity, false));
            Assert.That(EditorJsonUtility.ToJson(street), Is.EqualTo(before));
        }

        private AsteriaStreet Restore(AsteriaStreet street)
        {
            AsteriaStreet clone = restored.AddComponent<AsteriaStreet>();
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(street), clone);
            return clone;
        }
    }
}
