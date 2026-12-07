using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 採点の比較（<see cref="VfxModuleVerification.Compare"/>）の明るさの比が、1 画素の極端な鏡面反射に支配されないこと、
    /// 一方で画面全体の明るさのずれは見逃さないこと。
    /// </summary>
    public sealed class VerificationCompareTests
    {
        private const int Size = 2000;

        private static Color[] Flat(Color color)
        {
            var pixels = new Color[Size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
            return pixels;
        }

        private static VfxModuleVerification.Comparison Compare(Color[] reference, Color[] candidate) =>
            VfxModuleVerification.Compare("test", reference, candidate, minimumAgreement: 0.9f, maximumErrorP95: 0.1f,
                ratioTolerance: 0.07f, minimumForeground: 40);

        [Test]
        public void Ratio_OneExtremeHighlightPixelDoesNotDecideTheRatio()
        {
            Color[] reference = Flat(new Color(0.2f, 0.2f, 0.2f, 1f));
            Color[] candidate = Flat(new Color(0.2f, 0.2f, 0.2f, 1f));
            reference[10] = new Color(554f, 554f, 554f, 1f);
            candidate[10] = new Color(622f, 622f, 622f, 1f);

            VfxModuleVerification.Comparison comparison = Compare(reference, candidate);

            Assert.That(comparison.meanLuminanceRatio, Is.EqualTo(1f).Within(0.001f),
                "1 画素の極端な輝度の違いだけで、比が 1 から外れる");
            Assert.That(comparison.passed, Is.True, comparison.failureReason);
        }

        [Test]
        public void Ratio_ABrightnessShiftOfTheWholeObjectIsStillDetected()
        {
            Color[] reference = Flat(new Color(0.2f, 0.2f, 0.2f, 1f));
            Color[] candidate = Flat(new Color(0.3f, 0.3f, 0.3f, 1f));
            reference[10] = new Color(554f, 554f, 554f, 1f);
            candidate[10] = new Color(554f, 554f, 554f, 1f);

            VfxModuleVerification.Comparison comparison = Compare(reference, candidate);

            Assert.That(comparison.meanLuminanceRatio, Is.EqualTo(1.5f).Within(0.01f));
            Assert.That(comparison.passed, Is.False);
            StringAssert.Contains("明るさが一致しない", comparison.failureReason);
        }

        [Test]
        public void Ratio_DifferencesBelowTheDarkFloorAreNotCounted()
        {
            // ほぼ黒の物体: 平均の輝度 0.0013 と 0.0012 の差（比 0.93）は見えない。
            VfxModuleVerification.Comparison comparison = Compare(Flat(new Color(0.0013f, 0.0013f, 0.0013f, 1f)),
                Flat(new Color(0.0012f, 0.0012f, 0.0012f, 1f)));

            Assert.That(comparison.meanLuminanceRatio, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void Ratio_FewPixelsAreNeverTrimmed()
        {
            // 999 画素以下では 0.1% は 0 画素になる: 小さな物体の明るさの差は、1 画素でも落とさず数える。
            var reference = new Color[500];
            var candidate = new Color[500];
            for (int i = 0; i < reference.Length; i++)
            {
                reference[i] = new Color(0.2f, 0.2f, 0.2f, 1f);
                candidate[i] = new Color(0.2f, 0.2f, 0.2f, 1f);
            }
            candidate[0] = new Color(80f, 80f, 80f, 1f);

            VfxModuleVerification.Comparison comparison = Compare(reference, candidate);

            Assert.That(comparison.meanLuminanceRatio, Is.GreaterThan(1.5f));
            Assert.That(comparison.passed, Is.False);
        }
    }
}
