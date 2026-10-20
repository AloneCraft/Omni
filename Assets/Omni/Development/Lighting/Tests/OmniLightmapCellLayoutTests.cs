using NUnit.Framework;

namespace Omni.Development.Lighting.Tests
{
    public sealed class OmniLightmapCellLayoutTests
    {
        [Test]
        public void Offsets_ConcatenateAndStayStable()
        {
            Assert.IsTrue(OmniLightmapCellLayout.TryBuildOffsets(
                new[] { 2, 0, 3 }, out int[] offsets, out int total, out _));
            Assert.AreEqual(new[] { 0, 2, 2 }, offsets);
            Assert.AreEqual(5, total);
            Assert.AreEqual(4, OmniLightmapCellLayout.ToGlobalIndex(offsets, new[] { 2, 0, 3 }, 2, 2));
            Assert.AreEqual(-1, OmniLightmapCellLayout.ToGlobalIndex(offsets, new[] { 2, 0, 3 }, 1, 0));
        }

        [Test]
        public void Offsets_RejectInvalid()
        {
            Assert.IsFalse(OmniLightmapCellLayout.TryBuildOffsets(null, out _, out _, out _));
            Assert.IsFalse(OmniLightmapCellLayout.TryBuildOffsets(new[] { 1, -1 }, out _, out _, out _));
        }

        [Test]
        public void Choose_AppliesHysteresisAndFailsClosed()
        {
            Assert.AreEqual(1, OmniLightmapCellLayout.Choose(new[] { 10.0, 9.0 }, 0, 0.0));
            Assert.AreEqual(0, OmniLightmapCellLayout.Choose(new[] { 10.0, 9.5 }, 0, 1.0));
            Assert.AreEqual(1, OmniLightmapCellLayout.Choose(new[] { 10.0, 5.0 }, 0, 1.0));
            Assert.AreEqual(-1, OmniLightmapCellLayout.Choose(new[] { double.NaN }, -1, 1.0));
        }
    }
}
