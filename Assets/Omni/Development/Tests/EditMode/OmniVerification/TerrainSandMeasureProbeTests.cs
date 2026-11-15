using System;
using NUnit.Framework;
using Omni.Verification.Editor;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// TerrainSandMeasureProbe（-batchMode で動く計測）が、撮影の例外や Play 中の停止で終わらなくならないこと。
    /// batch の Editor は起動せず、毎フレームの判断の部分だけを確かめる。
    /// </summary>
    public sealed class TerrainSandMeasureProbeTests
    {
        [Test]
        public void ExceptionInTheFrameStepEndsTheRunWithExitCodeOne()
        {
            string message = null;
            int exitCode = -1;
            int exits = 0;

            TerrainSandMeasureProbe.RunGuarded(
                () => throw new InvalidOperationException("Camera.main is missing"),
                (text, code) =>
                {
                    message = text;
                    exitCode = code;
                    exits++;
                });

            Assert.That(exits, Is.EqualTo(1));
            Assert.That(exitCode, Is.EqualTo(1));
            StringAssert.Contains("Camera.main is missing", message);
        }

        [Test]
        public void NormalFrameStepDoesNotEndTheRun()
        {
            int exits = 0;
            bool ran = false;

            TerrainSandMeasureProbe.RunGuarded(() => ran = true, (text, code) => exits++);

            Assert.That(ran, Is.True);
            Assert.That(exits, Is.Zero);
        }

        [Test]
        public void PlayTimesOutOnlyAfterTheRequestedSecondsAndTheMargin()
        {
            const float start = 100f;
            const float seconds = 10f;
            float limit = start + seconds + TerrainSandMeasureProbe.PlayTimeoutMarginSeconds;

            Assert.That(TerrainSandMeasureProbe.PlayTimedOut(start, start + seconds, seconds), Is.False);
            Assert.That(TerrainSandMeasureProbe.PlayTimedOut(start, limit, seconds), Is.False);
            Assert.That(TerrainSandMeasureProbe.PlayTimedOut(start, limit + 1f, seconds), Is.True);
        }
    }
}
