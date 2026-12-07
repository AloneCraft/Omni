using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// ワイヤーフレームの色の意味の試験です。変形前は青、変形後は橙で、選択中でもその系統の色のままにする。
    /// 2026-11-24、選択中の変形前が水色になり、青と水色のどちらが変形前か分からなかった。
    /// </summary>
    public sealed class OmniWireColorTests
    {
        private static readonly Color Standard = new Color(0.3f, 0.6f, 1.0f, 0.8f);
        private static readonly Color Radial = new Color(1.0f, 0.6f, 0.2f, 0.9f);

        [TestCase(0.0f)]
        [TestCase(0.25f)]
        [TestCase(0.5f)]
        [TestCase(1.0f)]
        public void ASelectedWireKeepsItsHueAndOnlyChangesBrightness(float pulse)
        {
            foreach (Color source in new[] { Standard, Radial })
            {
                Color selected = Omni.Logical.LinearReferenceMeshRenderer.ResolveSelectedWireColor(source, pulse);
                Assert.AreEqual(source.a, selected.a, 1.0e-6f, "alpha is kept");
                float factor = selected.r / source.r;
                Assert.AreEqual(source.g * factor, selected.g, 1.0e-5f, "the green share is kept");
                Assert.AreEqual(source.b * factor, selected.b, 1.0e-5f, "the blue share is kept");
                Assert.That(factor, Is.InRange(Omni.Logical.LinearReferenceMeshRenderer.SelectedWireDimFactor - 1.0e-5f, 1.0f + 1.0e-5f));
            }
        }

        [Test]
        public void TheBrightestPointOfTheBlinkIsTheNormalColor()
        {
            Color selected = Omni.Logical.LinearReferenceMeshRenderer.ResolveSelectedWireColor(Standard, 1.0f);
            Assert.AreEqual(Standard.r, selected.r, 1.0e-6f);
            Assert.AreEqual(Standard.g, selected.g, 1.0e-6f);
            Assert.AreEqual(Standard.b, selected.b, 1.0e-6f);
        }

        [Test]
        public void TheTwoSidesStayInDifferentFamilies()
        {
            // 変形前は青が最大、変形後は赤が最大。点滅しても、この順は変わらない。
            for (float pulse = 0.0f; pulse <= 1.0f; pulse += 0.25f)
            {
                Color standard = Omni.Logical.LinearReferenceMeshRenderer.ResolveSelectedWireColor(Standard, pulse);
                Color radial = Omni.Logical.LinearReferenceMeshRenderer.ResolveSelectedWireColor(Radial, pulse);
                Assert.That(standard.b, Is.GreaterThan(standard.r));
                Assert.That(radial.r, Is.GreaterThan(radial.b));
            }
        }
    }
}
