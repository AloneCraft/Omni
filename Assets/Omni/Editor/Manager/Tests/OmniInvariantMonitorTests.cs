using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniInvariantMonitor"/>の回帰テストです。
    /// </summary>
    /// <remarks>
    /// この監視機構の存在理由は「RMBドラッグ中だけ症状が出て、マウスを離すと消えて二度と
    /// 再現しない」種類の不具合を捕まえることなので、<b>ラッチが確実に効くこと</b>と、
    /// <b>意図的に緩む区間で誤検出しないこと</b>が最重要の検証対象です。
    /// </remarks>
    [TestFixture]
    public sealed class OmniInvariantMonitorTests
    {
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            // Detailの文言はTr()経由でロケール依存になったため、実行環境のEditor言語に
            // 関わらず結果が安定するよう、テスト中は明示的に英語へ固定します。
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
            OmniInvariantMonitor.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            // 記録は静的なので、次のテストへ持ち越さないよう必ず消します。
            OmniInvariantMonitor.Clear();
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void Record()
        {
            {
                //破れていない結果は何もラッチしないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.PivotMirror, OmniInvariantResult.Pass(), "ctx");

                Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0));
                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.PivotMirror, out OmniInvariantViolation _),
                    Is.False);
            }
            {
                //スキップは破れとして数えないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.PivotMirror, OmniInvariantResult.Skip("飛行中"), "ctx");

                Assert.That(
                    OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0),
                    "意図的に緩む区間（飛行中など）を破れとして数えてはいけません。");
                Assert.That(
                    OmniInvariantMonitor.TryGetLastResult(
                        OmniInvariantId.PivotMirror, out OmniInvariantResult skipped),
                    Is.True);
                Assert.That(skipped.Skipped, Is.True);
                Assert.That(skipped.Ok, Is.True);
            }
            {
                //初回の破れで全状態がラッチされることのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("初回の内訳"), "初回のコンテキスト");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation first),
                    Is.True);
                Assert.That(first.Count, Is.EqualTo(1));
                Assert.That(first.FirstDetail, Is.EqualTo("初回の内訳"));
                Assert.That(first.FirstContext, Is.EqualTo("初回のコンテキスト"));
            }
            {
                //2回目以降は件数だけ増え、初回のスナップショットが上書きされないことのテスト
                //（一瞬だけ出た症状の証拠を、後続フレームで失わないための回帰テスト）
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("2回目の内訳"), "2回目のコンテキスト");
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("3回目の内訳"), "3回目のコンテキスト");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation latched),
                    Is.True);
                Assert.That(latched.Count, Is.EqualTo(3));
                Assert.That(
                    latched.FirstDetail, Is.EqualTo("初回の内訳"),
                    "初回のスナップショットは後続の破れで上書きされてはいけません。");
                Assert.That(latched.FirstContext, Is.EqualTo("初回のコンテキスト"));
            }
            {
                //破れたあとに一度OKになっても、ラッチは消えないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter, OmniInvariantResult.Pass(), "ctx");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation kept),
                    Is.True,
                    "マウスを離して症状が消えても、記録は残らなければ意味がありません。");
                Assert.That(kept.Count, Is.EqualTo(3));
            }
        }

        [Test]
        public void Clear()
        {
            OmniInvariantMonitor.Record(
                OmniInvariantId.CameraDistanceClamped, OmniInvariantResult.Fail("破れ"), "ctx");
            Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(1));

            OmniInvariantMonitor.Clear();

            Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0));
            Assert.That(
                OmniInvariantMonitor.TryGetViolation(
                    OmniInvariantId.CameraDistanceClamped, out OmniInvariantViolation _),
                Is.False);
            Assert.That(
                OmniInvariantMonitor.TryGetLastResult(
                    OmniInvariantId.CameraDistanceClamped, out OmniInvariantResult _),
                Is.False);
        }

        [Test]
        public void EvaluateCullingBoundsFollow()
        {
            {
                //上書きしていないときは、中心がVector3.zeroでも破れとしないことのテスト。
                //TryGetProxyDiagnosticsは上書きなしのとき中心に必ずVector3.zeroを詰めるため、
                //BoundsOverriddenを先に見ないと原点が巨大なズレとして誤検出される。
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    false, Vector3.zero, new Vector3(1.0e7f, 0.0f, 0.0f), "遠方の対象");

                Assert.That(
                    result.Ok, Is.True,
                    "上書きしていないBoundsのVector3.zeroを、巨大なズレとして誤検出してはいけません。");
            }
            {
                //上書き中で中心がカメラに追従していれば破れないことのテスト
                var camera = new Vector3(1000.0f, -2000.0f, 3000.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, camera, camera, "追従できている対象");

                Assert.That(result.Ok, Is.True);
            }
            {
                //2mのヒステリシス相当のズレは許容することのテスト
                var camera = new Vector3(1000.0f, 0.0f, 0.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, camera + new Vector3(2.0f, 0.0f, 0.0f), camera, "ヒステリシス内の対象");

                Assert.That(
                    result.Ok, Is.True,
                    "LogicalRenderProxyRegistryは2m以内ではBoundsを書き直さないため、" +
                    "その範囲のズレは正常です。");
            }
            {
                //実機で観測した規模（1.492E+07m）のズレは破れとして検出することのテスト
                var camera = new Vector3(0.0f, 0.0f, 0.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, new Vector3(1.492e7f, 0.0f, 0.0f), camera, "ズレている対象");

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Skipped, Is.False);
                Assert.That(result.Detail, Does.Contain("ズレている対象"));
            }
        }

        [Test]
        public void EvaluatePivotMirrorValues()
        {
            {
                //一致していれば破れないことのテスト
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    new double3(1234.5, -67.0, 890.0), new Vector3(1234.5f, -67.0f, 890.0f));

                Assert.That(result.Ok, Is.True);
            }
            {
                //ズレていれば破れとして検出することのテスト
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    new double3(1.0e6, 0.0, 0.0), Vector3.zero);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("off by"));
            }
        }

        [Test]
        public void EvaluateCameraDistanceValue()
        {
            {
                //上限内なら破れないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(1000.0f, 250000.0);

                Assert.That(result.Ok, Is.True);
            }
            {
                //実機で観測した規模（9.9e8）は破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(9.9e8f, 250000.0);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("exceeds the limit"));
            }
            {
                //非有限も破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(float.NaN, 250000.0);

                Assert.That(result.Ok, Is.False);
            }
        }

        [Test]
        public void GetDisplayName()
        {
            //全ての不変条件に、enum名そのままではない日本語表示名があることのテスト
            foreach(OmniInvariantId id in
                System.Enum.GetValues(typeof(OmniInvariantId)))
            {
                string name = OmniInvariantMonitor.GetDisplayName(id);

                Assert.That(string.IsNullOrEmpty(name), Is.False);
                Assert.That(
                    name, Is.Not.EqualTo(id.ToString()),
                    $"{id}に日本語の表示名が割り当てられていません。");
            }
        }
    }
}
