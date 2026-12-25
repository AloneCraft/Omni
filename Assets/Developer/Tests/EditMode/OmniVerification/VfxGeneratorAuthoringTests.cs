using System.IO;
using NUnit.Framework;
using Omni.Celestial;
using Omni.Converter;
using Omni.Verification.Editor;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 開発環境の VFX の生成器（回帰の fixture、粒子の降着円盤）を、一時フォルダへ実際に作って取り込み、
    /// 公開プロパティと取り込み時の Radial のパッチを確かめます。コミット済みの生成物には触れません。
    /// </summary>
    public sealed class VfxGeneratorAuthoringTests
    {
        private static readonly string Folder = "Assets/__OmniVfxGeneratorTest";

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void RenderingRegressionFixtures_一時フォルダへ6つ作れて全てパッチが当たる()
        {
            string authored = RenderingRegressionVfxFixtureAuthoring.AuthorAllTo(Folder, keepExistingGuids: false);
            string[] names = authored.Split(new[] { ", " }, System.StringSplitOptions.None);
            Assert.That(names, Has.Length.EqualTo(6));
            foreach (string name in names)
            {
                var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(Folder + "/" + name + ".vfx");
                Assert.That(asset, Is.Not.Null, name);
                AssertPrepared(asset, name);
            }
        }

        [Test]
        public void AccretionDisk_一時フォルダへ作れて公開プロパティとパッチがある()
        {
            VisualEffectAsset asset = AccretionDiskVfxAuthoring.AuthorTo(Folder);
            Assert.That(AssetDatabase.GetAssetPath(asset),
                Is.EqualTo(Folder + "/" + FarLogicalVfxVerificationSceneBuilder.AccretionDiskVfxName + ".vfx"));
            Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + AccretionDiskVfxAuthoring.StreakName + ".png"),
                Is.Not.Null);
            // 駆動部品が使う公開プロパティを全て持ちます。
            VfxGraphAuthoring.RequireExposedProperties(asset,
                (AccretionDiskParticles.ObserverProperty, typeof(Vector3)),
                (AccretionDiskParticles.LensTableProperty, typeof(Texture2D)),
                (AccretionDiskParticles.OpacityProperty, typeof(float)),
                (AccretionDiskParticles.LensProperty, typeof(float)),
                (AccretionDiskParticles.InnerRadiusProperty, typeof(float)),
                (AccretionDiskParticles.OuterRadiusProperty, typeof(float)),
                (AccretionDiskParticles.InnerPeriodProperty, typeof(float)),
                (AccretionDiskParticles.TemperatureProperty, typeof(float)),
                (AccretionDiskParticles.BrightnessProperty, typeof(float)));
            AssertPrepared(asset, "accretion disk");
        }

        /// <summary>出力の Custom HLSL は、光線の表の寸法を表の定数から埋めます（表を変えたら GPU の引き方も追従する）。</summary>
        [Test]
        public void AccretionDisk_レンズのHLSLは光線の表の寸法を使う()
        {
            string code = AccretionDiskVfxAuthoring.LensCode;
            Assert.That(code, Does.Contain("(rs - 1.6) / (14.0 - 1.6)"));
            Assert.That(code, Does.Contain("(row * 63.0 + 0.5) / 64.0"));
            Assert.That(SchwarzschildLensTable.RMin, Is.EqualTo(1.6f));
            Assert.That(SchwarzschildLensTable.RMax, Is.EqualTo(14f));
            Assert.That(SchwarzschildLensTable.Rows, Is.EqualTo(64));
            Assert.That(code, Does.Not.Contain("{"+"0}"));
        }

        private static void AssertPrepared(VisualEffectAsset asset, string label)
        {
            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { AssetDatabase.GetAssetPath(asset) }, out string copyError), Is.True, copyError);
            RadialVfxBackend.CountPreparedShaders(asset, out int renderShaders, out int preparedShaders);
            Assert.That(renderShaders, Is.GreaterThan(0), label + ": 表示用シェーダーがありません。");
            Assert.That(preparedShaders, Is.EqualTo(renderShaders), label + ": 対数用の写しがありません。");
            Assert.That(File.Exists(AssetDatabase.GetAssetPath(asset) + ".meta"), Is.True, label);
        }
    }
}
