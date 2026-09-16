using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 元アセットが削除された生成マテリアル（孤児）の復元
    /// （<see cref="RadialOrphanSourceRestorer"/>）を検証します。
    /// <para>
    /// 孤児はマニフェストにエントリ自体が無いため、<c>Backfill Source Ids</c> の走査
    /// （<see cref="OmniGuidManifest.EnumeratePaths"/> ベース）から漏れます。実測では孤児1件が
    /// シーンの101スロットから参照され、未解決100件として現れました。
    /// </para>
    /// </summary>
    [TestFixture]
    public class RadialOrphanSourceRestorerTests
    {
        [Test]
        public void TryGetRestorableSourcePath()
        {
            {
                //Generated/Project 配下の独立した .mat は復元先を決められるテスト
                Assert.IsTrue(RadialSourceResolver.TryGetRestorableSourcePath(
                    "Assets/OmniUserData/Generated/Project/Scenes/Verify/0,Orange.mat",
                    out string sourcePath, out string reason));
                Assert.That(sourcePath, Is.EqualTo("Assets/Scenes/Verify/0,Orange.mat"));
                Assert.That(reason, Is.Null);
            }
            {
                //Packages 配下は書き込めないため復元対象外のテスト
                Assert.IsFalse(RadialSourceResolver.TryGetRestorableSourcePath(
                    "Assets/OmniUserData/Generated/Packages/com.unity.render-pipelines.universal/Lit.mat",
                    out string sourcePath, out string reason));
                Assert.That(sourcePath, Is.Null);
                Assert.That(reason, Is.Not.Null);
            }
            {
                //コンテナ埋め込み（*_Materials）は独立した .mat として作り直せないテスト
                Assert.IsFalse(RadialSourceResolver.TryGetRestorableSourcePath(
                    "Assets/OmniUserData/Generated/Project/Art/Robot_Materials/Body.mat",
                    out string sourcePath, out string reason));
                Assert.That(sourcePath, Is.Null);
                Assert.That(reason, Is.Not.Null);
            }
            {
                //生成物ではないパスは対象外のテスト
                Assert.IsFalse(RadialSourceResolver.TryGetRestorableSourcePath(
                    "Assets/Scenes/Verify/0,Orange.mat", out string sourcePath, out string reason));
                Assert.That(sourcePath, Is.Null);
                Assert.That(reason, Is.Not.Null);
            }
        }

        [Test]
        public void CollectPlans()
        {
            //プロジェクトの実状態に依存しない不変条件だけを見る。孤児が0件でも通ること
            //（復元を実行した後にテストが壊れないようにするため）。
            List<RadialOrphanSourceRestorer.Plan> plans = RadialOrphanSourceRestorer.CollectPlans();

            foreach (RadialOrphanSourceRestorer.Plan plan in plans)
            {
                Assert.That(plan.GeneratedPath, Is.Not.Null.And.Not.Empty,
                    "孤児のパスが空です。");
                Assert.IsTrue(RadialSourceResolver.IsGeneratedPath(plan.GeneratedPath),
                    $"生成物でないものが孤児として集められています: {plan.GeneratedPath}");

                if (plan.CanRestore)
                {
                    Assert.That(plan.SourcePath, Is.Not.Null.And.Not.Empty,
                        "復元可能なのに復元先がありません。");
                    Assert.That(plan.Blocker, Is.Null);
                }
                else
                {
                    Assert.That(plan.Blocker, Is.Not.Null.And.Not.Empty,
                        "復元できないのに理由がありません。理由が無いと利用者が次の手を選べません。");
                }
            }
        }

        [Test]
        public void HasEntry_IsDistinctFromHasSourceInfo()
        {
            //回帰対象: 孤児（エントリ自体が無い）と「エントリはあるが逆引きが空」を
            //取り違えると、効かないBackfillを案内し続けることになる。
            const string missing = "Assets/OmniUserData/Generated/Project/__NotExisting__/__NoSuchMaterial__.mat";

            Assert.IsFalse(OmniGuidManifest.HasEntry(missing),
                "存在しないパスにエントリがあると報告されています。");
            Assert.IsFalse(OmniGuidManifest.HasSourceInfo(missing),
                "存在しないパスに逆引き情報があると報告されています。");
        }
    }
}
