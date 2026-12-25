using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 対数用の写しを自動で作る「使う VFX」の集合（<see cref="RadialVfxUsage.Collect"/>）と、写しの無い VFX の数え方
    /// （<see cref="RadialVfxPatchCensus.Summarize"/>）の純関数のテストです。
    /// </summary>
    public sealed class RadialVfxUsageTests
    {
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

            Assert.That(RadialVfxUsage.Collect(loaded),
                Is.EqualTo(new[] { "Assets/Fx/Component.vfx", "Assets/Fx/FromPrefab.vfx" }));
        }

        /// <summary>VisualEffect の無い Scene や、保存していない Scene は、一覧が null か空になる。</summary>
        [Test]
        public void EmptyScenes_UseNothing()
        {
            Assert.That(RadialVfxUsage.Collect(Array.Empty<RadialVfxUsage.LoadedScene>()), Is.Empty);
            Assert.That(RadialVfxUsage.Collect(new[] { new RadialVfxUsage.LoadedScene(null, Array.Empty<string>()) }), Is.Empty);
        }

        [Test]
        public void Paths_AreNormalizedDeduplicatedAndSorted()
        {
            var loaded = new[]
            {
                new RadialVfxUsage.LoadedScene(new[] { "Assets\\Fx\\B.vfx", "Assets/Fx/A.vfx" }, new[] { "Assets/Fx/B.vfx" }),
                new RadialVfxUsage.LoadedScene(new[] { "Assets/Fx/A.vfx" }, new[] { "Assets/Fx/C.VFX" }),
            };

            Assert.That(RadialVfxUsage.Collect(loaded),
                Is.EqualTo(new[] { "Assets/Fx/A.vfx", "Assets/Fx/B.vfx", "Assets/Fx/C.VFX" }));
        }

        [Test]
        public void Census_ListsOnlySourcesWithoutCopy()
        {
            var copied = new HashSet<string>(StringComparer.Ordinal) { "Assets/Fx/Copied.vfx" };
            RadialVfxPatchCensus.Result result = RadialVfxPatchCensus.Summarize(
                new[]
                {
                    "Assets/Fx/Zeta.vfx",
                    "Assets/Fx/Copied.vfx",
                    "Packages/com.example/Alpha.vfx",
                    "Assets/Fx/Zeta.vfx",
                    // 写し自身と、VFX Graph に付いてくるひな型は数えない。
                    "Assets/Radial/Project/Fx/Copied.vfx",
                    "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple.vfx",
                },
                copied.Contains);

            Assert.That(result.Total, Is.EqualTo(3));
            Assert.That(result.WithoutCopy, Is.EqualTo(new[] { "Assets/Fx/Zeta.vfx", "Packages/com.example/Alpha.vfx" }));
        }
    }
}
