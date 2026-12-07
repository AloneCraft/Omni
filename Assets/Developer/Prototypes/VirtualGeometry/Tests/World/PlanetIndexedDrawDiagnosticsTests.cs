using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>提出三角形数を旧index容量と取り違えず、壊れた引数を0件の成功にしない。</summary>
    public sealed class PlanetIndexedDrawDiagnosticsTests{
        [TestCase(8,0)] [TestCase(8,3)] [TestCase(16,3)] [TestCase(64,3)]
        public void CountsGridAndDoubleSidedSkirtsWithAnIndependentTriangleFormula(int n,int selected){
            int grid=selected*(n/8)*(n/8),skirts=selected*4*(n/8);
            var words=new uint[]{384,(uint)grid,0,0,0,96,(uint)skirts,0,0,0};
            Assert.That(PlanetIndexedDrawDiagnostics.TryDecode(new PlanetClusterTopology(n),selected,42,words,out var sample),Is.True);
            Assert.That(sample.IsValid,Is.True);Assert.That(sample.Frame,Is.EqualTo(42));Assert.That(sample.SelectedCells,Is.EqualTo(selected));
            Assert.That(sample.GridTriangles,Is.EqualTo((long)selected*n*n*2));
            Assert.That(sample.SkirtTriangles,Is.EqualTo((long)selected*n*4*4));
            Assert.That(sample.SubmittedTriangles,Is.EqualTo((long)selected*(2*n*n+16*n)));
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
        [TestCase(5)] [TestCase(6)] [TestCase(7)] [TestCase(8)] [TestCase(9)]
        public void RejectsEachCorruptArgumentWord(int index){
            var words=new uint[]{384,1,0,0,0,96,4,0,0,0};words[index]++;
            Assert.That(PlanetIndexedDrawDiagnostics.TryDecode(new PlanetClusterTopology(8),1,3,words,out var sample),Is.False);
            Assert.That(sample.IsValid,Is.False);
        }
        [Test]
        public void PartialVisibilityKeepsTheCaptureFrameAndUsesWideTriangleCounts(){
            var words=new uint[]{384,100000000,0,0,0,96,0,0,0,0};
            Assert.That(PlanetIndexedDrawDiagnostics.TryDecode(new PlanetClusterTopology(64),2000000,73,words,out var sample),Is.True);
            Assert.That(sample.SubmittedTriangles,Is.EqualTo(12800000000L));Assert.That(sample.Frame,Is.EqualTo(73));
            Assert.That(PlanetIndexedDrawDiagnostics.TryDecode(new PlanetClusterTopology(8),-1,0,words,out _),Is.False);
            Assert.That(PlanetIndexedDrawDiagnostics.TryDecode(new PlanetClusterTopology(8),0,0,new uint[9],out _),Is.False);
        }
    }
}
