using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自動で Radial のパッチを当てる「使う VFX」の集合（<see cref="RadialVfxUsage.Collect"/>）と、
    /// Manager の「パッチの無い VFX N 件」の数え方（<see cref="RadialVfxPatchCensus.Summarize"/>）の純関数のテストです。
    /// <para>
    /// IMPORT-SPEED-001（2026-10-09 のユーザー判断の案C）: 以前は待機中にプロジェクトの全ての VFX（Packages のテンプレートを含む）を
    /// 取り込み直していた（URP 3D Sample で 62 件・82 秒）。今は、読み込み済みの Scene と、Build Settings の Radial Scene が参照する
    /// VFX だけを当てる。
    /// </para>
    /// </summary>
    public sealed class RadialVfxUsageTests
    {
        private const string RadialCamera = "Packages/com.omni.rendering/Runtime/RadialCamera.cs";

        [Test]
        public void LoadedScene_ComponentsAndPrefabDependenciesAreUsed()
        {
            var loaded = new[]
            {
                new RadialVfxUsage.LoadedScene(
                    new[] { "Assets/Fx/Component.vfx" },
                    new[]
                    {
                        "Assets/Scenes/Main.unity",
                        "Assets/Prefabs/Spawner.prefab",
                        "Assets/Fx/FromPrefab.vfx",
                        "Assets/Materials/Floor.mat",
                    }),
            };

            List<string> used = RadialVfxUsage.Collect(loaded, null, RadialCamera);

            Assert.That(used, Is.EqualTo(new[] { "Assets/Fx/Component.vfx", "Assets/Fx/FromPrefab.vfx" }));
        }

        /// <summary>読み込み済みの Scene は、RadialCamera が無くても数える（あとで対数へ切り替えられるため）。</summary>
        [Test]
        public void LoadedScene_WithoutRadialCamera_IsStillUsed()
        {
            var loaded = new[]
            {
                new RadialVfxUsage.LoadedScene(Array.Empty<string>(), new[] { "Assets/Fx/Standard.vfx" }),
            };

            Assert.That(RadialVfxUsage.Collect(loaded, null, RadialCamera), Is.EqualTo(new[] { "Assets/Fx/Standard.vfx" }));
        }

        /// <summary>Build の Scene は、有効で RadialCamera を使うものだけ（Player Build の検査 RadialVfxBuildValidator と同じ）。</summary>
        [Test]
        public void BuildScene_OnlyEnabledRadialScenesAreUsed()
        {
            var build = new[]
            {
                new RadialVfxUsage.BuildScene(true, new[] { RadialCamera, "Assets/Fx/RadialBuild.vfx" }),
                new RadialVfxUsage.BuildScene(true, new[] { "Assets/Fx/StandardBuild.vfx" }),
                new RadialVfxUsage.BuildScene(false, new[] { RadialCamera, "Assets/Fx/Disabled.vfx" }),
            };

            List<string> used = RadialVfxUsage.Collect(null, build, RadialCamera);

            Assert.That(used, Is.EqualTo(new[] { "Assets/Fx/RadialBuild.vfx" }));
        }

        /// <summary>
        /// Resources・Addressables・コードからだけ読み込む VFX は、Scene の依存に現れないので入らない（Fail Open。Manager の件数と
        /// 取り込み直しのボタンで扱う）。プロジェクトに VFX があっても、使う Scene が無ければ空。
        /// </summary>
        [Test]
        public void NoScenes_NothingIsUsed()
        {
            Assert.That(RadialVfxUsage.Collect(null, null, RadialCamera), Is.Empty);
            Assert.That(
                RadialVfxUsage.Collect(
                    new[] { new RadialVfxUsage.LoadedScene(null, null) },
                    new[] { new RadialVfxUsage.BuildScene(true, null) },
                    RadialCamera),
                Is.Empty);
        }

        [Test]
        public void Paths_AreNormalizedDistinctAndOrdinalSorted()
        {
            var loaded = new[]
            {
                new RadialVfxUsage.LoadedScene(
                    new[] { "Assets\\Fx\\B.vfx", "Assets/Fx/B.vfx", null, string.Empty },
                    new[] { "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple Loop.vfx", "Assets/Fx/a.VFX" }),
            };
            var build = new[]
            {
                new RadialVfxUsage.BuildScene(true, new[] { RadialCamera.Replace('/', '\\'), "Assets/Fx/B.vfx", "Assets/Fx/C.vfx" }),
            };

            List<string> used = RadialVfxUsage.Collect(loaded, build, RadialCamera);

            Assert.That(used, Is.EqualTo(new[]
            {
                "Assets/Fx/B.vfx",
                "Assets/Fx/C.vfx",
                "Assets/Fx/a.VFX",
                "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple Loop.vfx",
            }));
        }

        /// <summary>Build の Scene の依存を辿り直すかの鍵は、依存の hash と有効な Scene の一覧だけで変わる。</summary>
        [Test]
        public void BuildScenesKey_ChangesWithHashAndEnabledScenesOnly()
        {
            var scenes = new[]
            {
                new KeyValuePair<string, bool>("Assets/Scenes/A.unity", true),
                new KeyValuePair<string, bool>("Assets/Scenes/B.unity", false),
            };
            string key = RadialVfxUsage.BuildScenesKey("hash1", scenes);

            Assert.That(RadialVfxUsage.BuildScenesKey("hash1", scenes), Is.EqualTo(key));
            Assert.That(RadialVfxUsage.BuildScenesKey("hash2", scenes), Is.Not.EqualTo(key));
            Assert.That(
                RadialVfxUsage.BuildScenesKey("hash1", new[]
                {
                    new KeyValuePair<string, bool>("Assets/Scenes/A.unity", true),
                    new KeyValuePair<string, bool>("Assets/Scenes/B.unity", true),
                }),
                Is.Not.EqualTo(key));
            Assert.That(
                RadialVfxUsage.BuildScenesKey("hash1", new[] { new KeyValuePair<string, bool>("Assets/Scenes/A.unity", true) }),
                Is.EqualTo(key), "無効な Scene は鍵に入らない");
        }

        /// <summary>
        /// パッチの無い VFX は、描画シェーダーのどれかに目印が無い資産（判定は RadialVfxBackend.CountPatchedShaders と同じ）。
        /// 描画シェーダーの無い資産（0/0）は数えない。同じパスは1件。
        /// </summary>
        [Test]
        public void Census_CountsAssetsWithAnUnpatchedRenderShader()
        {
            RadialVfxPatchCensus.Result result = RadialVfxPatchCensus.Summarize(
                new[]
                {
                    new RadialVfxPatchCensus.AssetCount("Assets/Fx/Patched.vfx", 2, 2),
                    new RadialVfxPatchCensus.AssetCount("Assets/Fx/Partial.vfx", 2, 1),
                    new RadialVfxPatchCensus.AssetCount("Assets/Fx/NoOutput.vfx", 0, 0),
                    new RadialVfxPatchCensus.AssetCount("Packages/com.unity.visualeffectgraph/Template.vfx", 1, 0),
                    new RadialVfxPatchCensus.AssetCount("Assets/Fx/Partial.vfx", 2, 1),
                },
                hookInstalled: true,
                hookFault: null);

            Assert.That(result.Total, Is.EqualTo(4));
            Assert.That(result.Unpatched, Is.EqualTo(new[]
            {
                "Assets/Fx/Partial.vfx",
                "Packages/com.unity.visualeffectgraph/Template.vfx",
            }));
            Assert.That(result.HookInstalled, Is.True);
        }

        [Test]
        public void Census_Empty()
        {
            RadialVfxPatchCensus.Result result = RadialVfxPatchCensus.Summarize(null, false, "fault");

            Assert.That(result.Total, Is.Zero);
            Assert.That(result.Unpatched, Is.Empty);
            Assert.That(result.HookInstalled, Is.False);
            Assert.That(result.HookFault, Is.EqualTo("fault"));
        }
    }
}
