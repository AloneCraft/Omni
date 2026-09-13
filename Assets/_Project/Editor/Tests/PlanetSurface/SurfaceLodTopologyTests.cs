using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面の面境界と移動時の隣接LOD差を、GPUやカメラから独立して検証します。</summary>
    public sealed class SurfaceLodTopologyTests{
        [Test]
        public void SplitDependency_PreparesCoarseFaceNeighbourBeforeRefining(){
            var topology=new SurfaceLodTopology(512);
            var root=new SurfaceTileKey(0,0,0,0);
            Assert.That(topology.TrySplit(root),Is.True);
            var child=root.Child(0,0);
            Assert.That(topology.TrySplit(child),Is.False,"別面の粗い葉を先に分割する必要があります。");
            var dependency=topology.FirstSplitDependency(child);
            Assert.That(dependency.Level,Is.LessThan(child.Level));
            Assert.That(topology.TrySplit(dependency),Is.True);
        }

        [Test]
        public void RepeatedRefinementAndMerge_PreserveBalanceAcrossAllFaces(){
            var topology=new SurfaceLodTopology(512);
            for(int iteration=0;iteration<120;iteration++){
                int face=iteration%6;
                double a=((iteration*17)%101)/50.0-1;
                double b=((iteration*31)%101)/50.0-1;
                var leaf=topology.FindLeaf(SurfaceGeometry.CubeDirection(face,a,b));
                if(leaf.Level<8){
                    var dependency=topology.FirstSplitDependency(leaf);
                    Assert.That(topology.TrySplit(dependency),Is.True);
                }
                AssertBalanced(topology);
            }
            for(int face=0;face<6;face++){
                topology.TryMerge(new SurfaceTileKey(face,0,0,0));
                AssertBalanced(topology);
            }
        }

        [Test]
        public void PatchCap_CannotBeExceededBySplitting(){
            var topology=new SurfaceLodTopology(8);
            Assert.That(topology.TrySplit(new SurfaceTileKey(0,0,0,0)),Is.False);
            Assert.That(topology.Leaves.Count,Is.EqualTo(6));
        }

        private static void AssertBalanced(SurfaceLodTopology topology){
            foreach(var key in topology.Leaves){
                for(int edge=0;edge<4;edge++){
                    for(int segment=0;segment<4;segment++){
                        var neighbour=topology.Neighbour(key,edge,segment);
                        Assert.That(System.Math.Abs(key.Level-neighbour.Level),Is.LessThanOrEqualTo(1),
                            $"Unbalanced {key} and {neighbour}");
                    }
                }
            }
            Assert.That(topology.Leaves.Count,Is.LessThanOrEqualTo(512));
        }
    }
}
