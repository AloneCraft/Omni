using System.Collections.Generic;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>接地や親未準備でmorphしないCellと、隣の共有辺の固定契約。</summary>
    public sealed class PlanetMorphCoverageTests{
        private static PlanetCellKey Key(int face,int level,ulong x,ulong y)=>new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));
        private static HashSet<PlanetCellKey> Ancestors(IEnumerable<PlanetCellKey> selected){var result=new HashSet<PlanetCellKey>();foreach(var item in selected){var key=item;while(key.Level>0){key=key.Parent();result.Add(key);}}return result;}
        [Test]
        public void AnUnmorphedSameLevelNeighborKeepsTheWholeSharedEdgeFixed(){
            var own=Key(4,3,3,4);var right=own.Neighbor(1);var selected=new HashSet<PlanetCellKey>();for(ulong y=0;y<8;y++){for(ulong x=0;x<8;x++){selected.Add(Key(4,3,x,y));}}
            var refined=Ancestors(selected);var fixedCells=new HashSet<PlanetCellKey>{right};var empty=new HashSet<PlanetCellKey>();var before=new float[4];var after=new float[4];var errors=new[]{6f,6f,6f,6f};
            PlanetCellMorph.CornerAmounts(in own,errors,4,.1f,key=>PlanetMorphCoverage.Find(key,selected,refined,empty),before);
            PlanetCellMorph.CornerAmounts(in own,errors,4,.1f,key=>PlanetMorphCoverage.Find(key,selected,refined,fixedCells),after);
            Assert.That(before[1],Is.GreaterThan(.5f));Assert.That(before[3],Is.GreaterThan(.5f));Assert.That(after[1],Is.Zero);Assert.That(after[3],Is.Zero);
            for(int t=0;t<=8;t++){Assert.That(PlanetCellMorph.Interpolate(after,8,8,t),Is.Zero,"共有辺全体を固定する");}Assert.That(after[0],Is.GreaterThan(0),"離れた角を一律に無効にしない");
        }
        [Test]
        public void AFixedCoarseAncestorStillReportsItsTrueLevel(){
            var coarse=Key(4,2,2,2);var query=coarse.Child(0);var own=query.Neighbor(0);var selected=new HashSet<PlanetCellKey>{coarse,own};var refined=Ancestors(selected);var fixedCells=new HashSet<PlanetCellKey>{coarse};
            Assert.That(PlanetMorphCoverage.Find(query,selected,refined,fixedCells),Is.EqualTo(2));Assert.That(PlanetMorphCoverage.Find(coarse,selected,refined,fixedCells),Is.EqualTo(3));
            var amounts=new float[4];PlanetCellMorph.CornerAmounts(in own,new[]{6f,6f,6f,6f},4,.1f,key=>PlanetMorphCoverage.Find(key,selected,refined,fixedCells),amounts);Assert.That(amounts[1],Is.EqualTo(1));Assert.That(amounts[3],Is.EqualTo(1));
        }
        [Test]
        public void EmptyFixedSetKeepsTheOriginalRefinedAndAncestorLookup(){
            var root=PlanetCellKey.Root(4);var selected=new HashSet<PlanetCellKey>();for(int c=0;c<4;c++){selected.Add(root.Child(c));}var refined=Ancestors(selected);var empty=new HashSet<PlanetCellKey>();
            Assert.That(PlanetMorphCoverage.Find(root,selected,refined,empty),Is.EqualTo(1));foreach(var key in selected){Assert.That(PlanetMorphCoverage.Find(key,selected,refined,empty),Is.EqualTo(key.Level));Assert.That(PlanetMorphCoverage.Find(key.Child(2),selected,refined,empty),Is.EqualTo(key.Level));}
            Assert.That(PlanetMorphCoverage.Find(PlanetCellKey.Root(0),selected,refined,empty),Is.EqualTo(-1));
        }
    }
}
