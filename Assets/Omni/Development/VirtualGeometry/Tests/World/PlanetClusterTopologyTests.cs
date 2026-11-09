using System;
using System.Collections.Generic;
using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetClusterTopologyTests{
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(64)]
        public void TheBindingBudgetContainsEveryCandidateWithoutDroppingOne(int n){
            const long bytes=128L*1024*1024;
            int clusters=new PlanetClusterTopology(n).ClusterCount;
            int selected=PlanetIndexedBatch.MaximumSelectedCells(n,bytes);
            long bytesPerSelected=Math.Max(clusters*4L,PlanetClusterRecord.Stride);
            Assert.That((long)selected*bytesPerSelected,Is.LessThanOrEqualTo(bytes));
            Assert.That((long)(selected+1)*bytesPerSelected,Is.GreaterThan(bytes));
            Assert.That(PlanetIndexedBatch.MaximumSelectedCells(n,0),Is.Zero);
            Assert.That(PlanetIndexedBatch.MaximumSelectedCells(n,-1),Is.Zero);
            Assert.That(PlanetIndexedBatch.MaximumSelectedCells(n,bytesPerSelected-1),Is.Zero);
            Assert.That(PlanetIndexedBatch.MaximumSelectedCells(n,bytesPerSelected),Is.EqualTo(1));
        }
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void CompactSelectedRecordsKeepTheSparsePoolSlotAndParentReferences(int n){
            var topology=new PlanetClusterTopology(n);int[] slots={4095,0,42};var resident=new PlanetClusterRecord[4096];
            for(int row=0;row<slots.Length;row++){
                resident[slots[row]].OriginPadding=new UnityEngine.Vector4(row+1,row+2,row+3,0);
                resident[slots[row]].MorphInfo=new UnityEngine.Vector4(3200+row,n,topology.SlotVertexCount,row+1);
            }
            var dense=new PlanetClusterRecord[4];dense[3].OriginPadding=UnityEngine.Vector4.one;
            PlanetIndexedBatch.GatherRecords(resident.Length,slots,3,resident,dense,new HashSet<int>());
            for(int row=0;row<slots.Length;row++){
                Assert.That(dense[row],Is.EqualTo(resident[slots[row]]));Assert.That(dense[row].MorphInfo.x,Is.EqualTo(3200+row),"親slotを選択表の行へ変換しない");
            }
            Assert.That(dense[3].OriginPadding,Is.EqualTo(UnityEngine.Vector4.one),"転送対象外の行を変更しない");
        }
        [Test]
        public void CompactGatherRejectsInvalidSelectionsBeforeChangingTheOutput(){
            var records=new PlanetClusterRecord[8];records[1].OriginPadding=UnityEngine.Vector4.one;
            var output=new PlanetClusterRecord[2];output[0].OriginPadding=UnityEngine.Vector4.one*17;var seen=new HashSet<int>();
            foreach(int[] selected in new[]{new[]{1,1},new[]{1,8},new[]{1,-1}}){Assert.Throws<ArgumentException>(()=>PlanetIndexedBatch.GatherRecords(8,selected,2,records,output,seen));Assert.That(output[0].OriginPadding.x,Is.EqualTo(17));}
            PlanetIndexedBatch.GatherRecords(8,Array.Empty<int>(),0,records,output,seen);Assert.That(output[0].OriginPadding.x,Is.EqualTo(17));
        }
        [Test]
        public void DispatchDimensionsCoverAllCandidatesAcrossTheSingleAxisLimit(){
            foreach(int count in new[]{0,1,63,64,65,65535*64,65535*64+1,32*1024*1024,int.MaxValue}){
                PlanetIndexedBatch.CullDispatchGroups(count,out int x,out int y);
                if(count==0){Assert.That(x,Is.Zero);Assert.That(y,Is.Zero);continue;}
                Assert.That(x,Is.InRange(1,65535));Assert.That(y,Is.InRange(1,65535));long width=(long)x*64;
                Assert.That(width*y,Is.GreaterThanOrEqualTo(count));Assert.That((count-1)/width,Is.LessThan(y));Assert.That(width*(y-1),Is.LessThan(count));
            }
            Assert.Throws<ArgumentOutOfRangeException>(()=>PlanetIndexedBatch.CullDispatchGroups(-1,out _,out _));
        }
        [Test]
        public void CellRecordHasTheSameFourFloat4LayoutAsTheShader(){
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<PlanetClusterRecord>(),Is.EqualTo(64));
            Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<PlanetClusterRecord>(nameof(PlanetClusterRecord.OriginPadding)).ToInt32(),Is.EqualTo(0));
            Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<PlanetClusterRecord>(nameof(PlanetClusterRecord.Morph)).ToInt32(),Is.EqualTo(16));
            Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<PlanetClusterRecord>(nameof(PlanetClusterRecord.MorphInfo)).ToInt32(),Is.EqualTo(32));
            Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<PlanetClusterRecord>(nameof(PlanetClusterRecord.MorphOffsetFace)).ToInt32(),Is.EqualTo(48));
        }
        [Test]
        public void SharedIndicesReproduceEveryLegacyPageIndexInOrder(){
            var topology=new PlanetClusterTopology(PlanarGridPage.CellQuads);
            VirtualGeometryPage page=PlanarGridPage.Create();
            ushort[] grid=PlanetClusterTopology.CreateGridIndices(),skirt=PlanetClusterTopology.CreateSkirtIndices();
            for(int cluster=0;cluster<topology.ClusterCount;cluster++){
                var legacy=page.Clusters[cluster];
                ushort[] indices=cluster<topology.GridClusterCount?grid:skirt;
                Assert.That(indices.Length,Is.EqualTo(legacy.IndexCount),"cluster "+cluster);
                for(int i=0;i<indices.Length;i++){
                    Assert.That(topology.SlotVertex(cluster,indices[i]),Is.EqualTo(page.Indices[legacy.FirstIndex+i]),"cluster/index "+cluster+"/"+i);
                }
            }
        }

        // 旧供給元の別の格子構成（skirtを格子へ束ねる）とも、全三角形の向きと重複数を比較する。
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(64)]
        public void TheSameOrientedTriangleMultisetCoversTheWholeCellAndEverySkirt(int n){
            var topology=new PlanetClusterTopology(n);
            var layout=new VirtualGeometryGridLayout(n,8);
            var expected=new List<string>();var actual=new List<string>();
            for(int i=0;i<layout.TemplateIndices.Length;i+=3){
                expected.Add(Triangle(layout.TemplateIndices[i],layout.TemplateIndices[i+1],layout.TemplateIndices[i+2]));
            }
            ushort[] grid=PlanetClusterTopology.CreateGridIndices(),skirt=PlanetClusterTopology.CreateSkirtIndices();
            for(int cluster=0;cluster<topology.ClusterCount;cluster++){
                ushort[] indices=cluster<topology.GridClusterCount?grid:skirt;
                var vertices=new HashSet<uint>();
                for(int i=0;i<indices.Length;i+=3){
                    uint a=topology.SlotVertex(cluster,indices[i]),b=topology.SlotVertex(cluster,indices[i+1]),c=topology.SlotVertex(cluster,indices[i+2]);
                    actual.Add(Triangle(a,b,c));vertices.Add(a);vertices.Add(b);vertices.Add(c);
                    Assert.That(Math.Max(a,Math.Max(b,c)),Is.LessThan((uint)layout.SlotVertexCount));
                }
                Assert.That(vertices.Count,Is.EqualTo(cluster<topology.GridClusterCount?81:18));
            }
            expected.Sort(StringComparer.Ordinal);actual.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(expected,actual);
            Assert.That(actual.Count,Is.EqualTo(n*n*2+4*n*4));
            Assert.That(topology.SlotVertexCount,Is.EqualTo(layout.SlotVertexCount));
        }

        [TestCase(0)]
        [TestCase(-8)]
        [TestCase(7)]
        [TestCase(12)]
        [TestCase(2147483640)]
        public void InvalidAndOverflowingCellSizesAreRejected(int n){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetClusterTopology(n));
        }

        [Test]
        public void AClusterCannotReadAnotherClusterOrAnOutOfRangeLocalVertex(){
            var topology=new PlanetClusterTopology(64);
            Assert.Throws<ArgumentOutOfRangeException>(()=>topology.SlotVertex(-1,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>topology.SlotVertex(topology.ClusterCount,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>topology.SlotVertex(0,81));
            Assert.Throws<ArgumentOutOfRangeException>(()=>topology.SlotVertex(topology.GridClusterCount,18));
            Assert.Throws<ArgumentOutOfRangeException>(()=>topology.SlotVertex(0,uint.MaxValue));
        }

        private static string Triangle(uint a,uint b,uint c){
            // 巡回だけを正規化し、逆向きの三角形を同一視しない。
            if(b<a&&b<c){return b+","+c+","+a;}
            if(c<a&&c<b){return c+","+a+","+b;}
            return a+","+b+","+c;
        }
    }
}
