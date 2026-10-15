using NUnit.Framework;

namespace Omni.PlanetSurface.Tests
{
    /// <summary>全球標高の経度wrapと、月着地点の局所優先を検証します。</summary>
    public sealed class EquirectangularHeightSourceTests
    {
        [Test]
        public void GlobalSampler_WrapsLongitudeWithoutSeam()
        {
            float[] global =
            {
                0, 10, 20, 30,
                0, 10, 20, 30
            };
            var source = new EquirectangularHeightSource(
                global, 4, 2, null, 0, 0, 0, 1000, 0);
            double west = source.SampleHeightMeters(-0.000001, -1, 0);
            double east = source.SampleHeightMeters(0.000001, -1, 0);
            Assert.That(west, Is.EqualTo(east).Within(0.001));
        }

        [Test]
        public void RegionalSampler_UsesMeasuredAnchorAtFacilityCenter()
        {
            float[] global = new float[8];
            float[] regional = new float[9];
            for (int index = 0; index < regional.Length; index++)
            {
                regional[index] = 120;
            }
            var source = new EquirectangularHeightSource(
                global, 4, 2, regional, 3, 3, 1, 1737400, -718.487442);
            Assert.That(
                source.SampleHeightMeters(0, 1, 0),
                Is.EqualTo(-718.487442).Within(0.0001));
        }

        [Test]
        public void TileKey_ProducesStableChildren()
        {
            var root = new SurfaceTileKey(3, 0, 0, 0);
            Assert.That(root.Child(1, 0), Is.EqualTo(new SurfaceTileKey(3, 1, 1, 0)));
            Assert.That(root.Child(1, 0).Child(0, 1),
                Is.EqualTo(new SurfaceTileKey(3, 2, 2, 1)));
        }
    }
}
