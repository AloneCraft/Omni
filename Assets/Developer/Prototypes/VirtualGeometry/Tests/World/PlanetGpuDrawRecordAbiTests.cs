using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>GPU recordの世代/接地/アンカーの境界を固定し、CPU/HLSL間のstrideずれを検出する。</summary>
    public sealed class PlanetGpuDrawRecordAbiTests{
        [Test] public void RecordInputsKeepTheInteropLayout(){
            Assert.That(Marshal.SizeOf<PlanetGpuDrawAnchor>(),Is.EqualTo(96));Assert.That(Marshal.OffsetOf<PlanetGpuDrawAnchor>(nameof(PlanetGpuDrawAnchor.FromDrawShift)).ToInt32(),Is.EqualTo(64));
            Assert.That(Marshal.OffsetOf<PlanetGpuDrawAnchor>(nameof(PlanetGpuDrawAnchor.Direction)).ToInt32(),Is.EqualTo(80));
            Assert.That(Marshal.SizeOf<PlanetGpuSlotGeometry>(),Is.EqualTo(64));Assert.That(Marshal.OffsetOf<PlanetGpuSlotGeometry>(nameof(PlanetGpuSlotGeometry.Identity)).ToInt32(),Is.EqualTo(48));
            Assert.That(Marshal.SizeOf<PlanetGpuExactOrigin>(),Is.EqualTo(32));Assert.That(Marshal.OffsetOf<PlanetGpuExactOrigin>(nameof(PlanetGpuExactOrigin.Identity)).ToInt32(),Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<PlanetClusterRecord>(),Is.EqualTo(64));Assert.That(Marshal.SizeOf<PlanetGpuFrontierNode>(),Is.EqualTo(48));
        }
    }
}
