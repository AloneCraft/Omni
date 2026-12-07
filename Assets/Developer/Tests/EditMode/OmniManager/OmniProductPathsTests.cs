using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 本体の根の解決（<see cref="OmniProductPaths.Decide"/>）。Package Managerが答えられない間（ドメイン再読み込みの直後）に、
    /// 誤って開発プロジェクトの配置（Assets/Omni）へ固定しないこと。固定すると、packageで入れた本体の保証表が
    /// 「Missing OmniConversionGuarantees.json」になった（取り込み試験、VFXのSceneの切替）。
    /// </summary>
    public sealed class OmniProductPathsTests
    {
        private const string Project = "G:/Work/UserProject";

        private static OmniProductPaths.RootResolution Decide(string packageAssetPath, string packageResolvedPath,
            IEnumerable<string> existingFiles, params string[] cachedDirectories)
        {
            var files = new HashSet<string>(existingFiles ?? Array.Empty<string>(), StringComparer.Ordinal);
            return OmniProductPaths.Decide(packageAssetPath, packageResolvedPath, Project,
                path => files.Contains(path),
                (parent, pattern) => parent == Project + "/Library/PackageCache" ? cachedDirectories : Array.Empty<string>());
        }

        [Test]
        public void Decide_PackageManagerAnswerWins()
        {
            string folder = Project + "/Library/PackageCache/com.omni.rendering@abc";
            OmniProductPaths.RootResolution resolution = Decide("Packages/com.omni.rendering",
                folder, new[] { folder + "/package.json" });

            Assert.That(resolution.Definitive, Is.True);
            Assert.That(resolution.Root, Is.EqualTo("Packages/com.omni.rendering"));
            Assert.That(resolution.AbsoluteRoot, Is.EqualTo(Project + "/Library/PackageCache/com.omni.rendering@abc"));
            Assert.That(resolution.Source, Is.EqualTo("PackageManager"));
        }

        /// <summary>
        /// Package Managerが資産パスだけを答えてフォルダを空で返すとき、資産パスから組み立てた絶対パスを確定せず、
        /// 実在するフォルダ（PackageCacheの単一のフォルダ）を探して使う（取り込み試験p3cで、VFXのSceneの切替の後に再現）。
        /// 注意: Editorの実機ではSystem.IOが「プロジェクト/Packages/名前」を仮想パスで解決するので、実体が無くても通る。
        /// </summary>
        [Test]
        public void Decide_PackageManagerWithoutAFolder_UsesTheRealPackageCacheFolder()
        {
            string cache = Project + "/Library/PackageCache/com.omni.rendering@1bde2ef559a3";

            OmniProductPaths.RootResolution resolution = Decide("Packages/com.omni.rendering", null,
                new[] { cache + "/package.json" }, cache);

            Assert.That(resolution.Definitive, Is.True);
            Assert.That(resolution.Root, Is.EqualTo("Packages/com.omni.rendering"));
            Assert.That(resolution.AbsoluteRoot, Is.EqualTo(cache), "実在しない「プロジェクト/Packages/...」にしない");
        }

        [Test]
        public void Decide_PackageManagerFolderNotOnDisk_IsNotTrustedAndNotKept()
        {
            OmniProductPaths.RootResolution resolution = Decide("Packages/com.omni.rendering",
                Project + "/Library/PackageCache/com.omni.rendering@gone", null);

            Assert.That(resolution.Definitive, Is.False, "実在しないフォルダを確定しない");
            Assert.That(resolution.Root, Is.EqualTo("Packages/com.omni.rendering"), "資産パスはPackage Managerの答えが正しい");
        }

        [Test]
        public void Decide_WithoutPackageManager_DevelopmentProjectIsRecognizedByItsFile()
        {
            OmniProductPaths.RootResolution resolution = Decide(null, null,
                new[] { Project + "/Assets/Omni/Core/Runtime/Core/OmniProductPaths.cs" });

            Assert.That(resolution.Definitive, Is.True);
            Assert.That(resolution.Root, Is.EqualTo(OmniProductPaths.DevelopmentRoot));
            Assert.That(resolution.Source, Is.EqualTo("development"));
        }

        [Test]
        public void Decide_WithoutPackageManager_EmbeddedPackageIsFound()
        {
            OmniProductPaths.RootResolution resolution = Decide(null, null,
                new[] { Project + "/Packages/com.omni.rendering/package.json" });

            Assert.That(resolution.Definitive, Is.True);
            Assert.That(resolution.Root, Is.EqualTo("Packages/com.omni.rendering"));
            Assert.That(resolution.AbsoluteRoot, Is.EqualTo(Project + "/Packages/com.omni.rendering"));
        }

        [Test]
        public void Decide_WithoutPackageManager_ASinglePackageCacheFolderIsFound()
        {
            string cache = Project + "/Library/PackageCache/com.omni.rendering@3b5e34d9d587";

            OmniProductPaths.RootResolution resolution = Decide(null, null, new[] { cache + "/package.json" }, cache);

            Assert.That(resolution.Definitive, Is.True);
            Assert.That(resolution.Root, Is.EqualTo("Packages/com.omni.rendering"));
            Assert.That(resolution.AbsoluteRoot, Is.EqualTo(cache));
            Assert.That(resolution.Source, Is.EqualTo("PackageCache"));
        }

        [Test]
        public void Decide_AmbiguousPackageCache_IsNotResolved()
        {
            string first = Project + "/Library/PackageCache/com.omni.rendering@aaa";
            string second = Project + "/Library/PackageCache/com.omni.rendering@bbb";

            OmniProductPaths.RootResolution resolution = Decide(null, null,
                new[] { first + "/package.json", second + "/package.json" }, first, second);

            Assert.That(resolution.Definitive, Is.False, "どちらが現在の本体か分からないので、固定しない");
        }

        [Test]
        public void Decide_NothingFound_IsNotResolvedAndMustNotBeKept()
        {
            OmniProductPaths.RootResolution resolution = Decide(null, null, null);

            Assert.That(resolution.Definitive, Is.False,
                "解決できないとき開発プロジェクトの配置を確定すると、package構成で保証表が読めなくなる");
            Assert.That(resolution.Root, Is.EqualTo(OmniProductPaths.DevelopmentRoot));
            Assert.That(resolution.Source, Is.EqualTo("unresolved"));
        }

        [Test]
        public void Root_InTheDevelopmentProject_IsTheDevelopmentRoot()
        {
            Assert.That(OmniProductPaths.Root, Is.EqualTo(OmniProductPaths.DevelopmentRoot));
            Assert.That(OmniProductPaths.IsPackage, Is.False);
        }
    }
}
