using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 切替の進捗表示と所要時間の記録（<see cref="OmniSwitchActivity"/>）の文言と、
    /// 最も外側の Begin / End だけがログを出す契約を固定します。
    /// </summary>
    [TestFixture]
    public sealed class OmniSwitchActivityTests
    {
        [Test]
        public void FormatStageShowsCountsWhenTheTotalIsKnown()
        {
            Assert.That(
                OmniSwitchActivity.FormatStage("Importing assets", 3, 10),
                Is.EqualTo("Importing assets (3 / 10)"));
        }

        [Test]
        public void FormatStageShowsOnlyTheNameWithoutATotal()
        {
            Assert.That(OmniSwitchActivity.FormatStage("Saving Scenes", 0, 0), Is.EqualTo("Saving Scenes"));
        }

        [Test]
        public void FormatTimingsListsStagesInOrderWithRepeatCounts()
        {
            var order = new List<string> { "scan", "import" };
            var milliseconds = new Dictionary<string, long> { { "scan", 1200 }, { "import", 30 } };
            var counts = new Dictionary<string, int> { { "scan", 1 }, { "import", 3 } };

            Assert.That(
                OmniSwitchActivity.FormatTimings("Omni: x", 1500, order, milliseconds, counts),
                Is.EqualTo("[RadialSwitch][timing] Omni: x total=1500ms | scan=1200ms | import=30ms x3"));
        }

        [TestCase(0L, false)]
        [TestCase(OmniSwitchActivity.SlowSwitchMilliseconds, false)]
        [TestCase(OmniSwitchActivity.SlowSwitchMilliseconds + 1, true)]
        public void IsSlowWarnsOnlyAboveTheThreshold(long totalMilliseconds, bool expected)
        {
            Assert.That(OmniSwitchActivity.IsSlow(totalMilliseconds), Is.EqualTo(expected));
        }

        [Test]
        public void MeasureRecordsOnlyBetweenBeginAndEnd()
        {
            // Begin の外では何も記録しない（Measure は null を返し、using は何もしない）。
            using (OmniSwitchActivity.Measure("outside"))
            {
            }

            LogAssert.Expect(LogType.Log, new Regex(@"^\[RadialSwitch\]\[timing\] unit total=\d+ms \| a=\d+ms x2$"));
            OmniSwitchActivity.Begin("unit");
            using (OmniSwitchActivity.Measure("a"))
            {
            }

            using (OmniSwitchActivity.Measure("a"))
            {
            }

            OmniSwitchActivity.End();
        }

        [Test]
        public void NestedBeginReportsOnlyOnTheOutermostEnd()
        {
            LogAssert.Expect(LogType.Log, new Regex(@"^\[RadialSwitch\]\[timing\] outer total=\d+ms \| inner=\d+ms$"));
            OmniSwitchActivity.Begin("outer");
            OmniSwitchActivity.Begin("inner-title");
            using (OmniSwitchActivity.Measure("inner"))
            {
            }

            OmniSwitchActivity.End();
            // 内側の End ではまだログを出さない（出ていれば、ここで想定外のログとして失敗する）。
            LogAssert.NoUnexpectedReceived();
            OmniSwitchActivity.End();
        }
    }
}
