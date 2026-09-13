using System;
using NUnit.Framework;
using Omni.Editor.Manager.Tests;

namespace Omni.Logical
{
    /// <summary>
    /// SceneViewViewportControllerの編集ナビゲーション（Overlay「設定」の15°回転・1段接近・
    /// 投影切替・視点復元）が、姿勢を即時に置き換えた成功時に不変条件モニタへ通知する契約を固定します。
    /// </summary>
    /// <remarks>
    /// UB-014: Overlayのボタン操作はScene ViewのIMGUI入力として届かないため、通知が無いと
    /// 正常な15°回転が「Stable without input」の破れとしてConsoleとステータスバーに警告されていた。
    /// </remarks>
    [TestFixture]
    public class SceneViewViewportControllerTests
    {
        private const string NotifyCall = "NotifyEditingViewReplaced(";

        [Test]
        public void TryPlaceEditingView()
        {
            // 共通の配置処理はFも使い得るため、ここでは比較基準を捨てない（Fの収束追跡を消さない）
            string body = Slice(
                ReadSource(),
                "internal static bool TryPlaceEditingView(",
                "internal static bool StepEditingDistance(");
            StringAssert.DoesNotContain(NotifyCall, body);
            StringAssert.DoesNotContain("NotifyCameraDiscontinuity", body);
        }

        [Test]
        public void StepEditingDistance()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool StepEditingDistance(",
                "internal static bool RotateEditingView(");
            {
                // 平行投影（表示範囲の変更）と透視（論理Eyeの移動）の両方の成功経路で通知する
                Assert.That(CountOccurrences(body, NotifyCall), Is.EqualTo(2));
            }
        }

        [Test]
        public void RotateEditingView()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool RotateEditingView(",
                "internal static bool ToggleEditingProjection(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Rotate\")", body);
        }

        [Test]
        public void ToggleEditingProjection()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool ToggleEditingProjection(",
                "private static bool SetEditingProjection(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Projection\")", body);
        }

        [Test]
        public void RestoreEditingView()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool RestoreEditingView(",
                "private static void NotifyEditingViewReplaced(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Restore\")", body);
        }

        [Test]
        public void NotifyEditingViewReplaced()
        {
            string body = Slice(
                ReadSource(),
                "private static void NotifyEditingViewReplaced(",
                "internal static void UpdateAutomaticNear(");
            {
                // 比較基準だけを破棄する通知を使う（違反の記録は残る）
                StringAssert.Contains("OmniInvariantMonitor.NotifyCameraDiscontinuity(", body);
            }
            {
                // F専用の「Focus frame applied」を記録する通知は流用しない
                StringAssert.DoesNotContain("NotifyFocusFrameApplied", body);
            }
        }

        private static string ReadSource()
        {
            return OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.EditingNavigationSource,
                "partial class SceneViewViewportController");
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), startMarker);
            int end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), endMarker);
            return source.Substring(start, end - start);
        }

        private static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int index = source.IndexOf(value, StringComparison.Ordinal);
            while (index >= 0)
            {
                count++;
                index = source.IndexOf(value, index + value.Length, StringComparison.Ordinal);
            }

            return count;
        }
    }
}
