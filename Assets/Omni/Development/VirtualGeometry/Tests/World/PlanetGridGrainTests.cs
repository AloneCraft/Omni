using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    /// <summary>slotの粒度を変えてもpage・bounds・描画容量・CPU生成が同じ配置を使う契約。</summary>
    public sealed class PlanetGridGrainTests{
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void PageAndBoundsUseTheSameCompleteGridAndDoubleSidedSkirts(int n){
            var layout=new VirtualGeometryGridLayout(n,8);var page=PlanarGridPage.Create(layout);int clusters=(n/8)*(n/8)+4*(n/8);
            Assert.That(PlanarGridPage.ClusterCountFor(layout),Is.EqualTo(clusters));Assert.That(page.Vertices.Length,Is.EqualTo((n+1)*(n+5)));Assert.That(page.Clusters.Length,Is.EqualTo(clusters*2));Assert.That(page.Indices.Length,Is.EqualTo(layout.SlotIndexCount*2));
            var actual=new Dictionary<string,int>();var expected=new Dictionary<string,int>();
            void Triangle(Dictionary<string,int> target,uint a,uint b,uint c){string key=a+","+b+","+c;target.TryGetValue(key,out int count);target[key]=count+1;}
            foreach(uint index in page.Indices){Assert.That(index,Is.LessThan(page.Vertices.Length));}
            long total=0;for(int cluster=0;cluster<clusters;cluster++){
                var c=page.Clusters[cluster];total+=c.IndexCount;
                for(uint i=0;i<c.IndexCount;i+=3){uint start=c.FirstIndex+i;Triangle(actual,page.Indices[start],page.Indices[start+1],page.Indices[start+2]);}
            }
            for(int y=0;y<n;y++){for(int x=0;x<n;x++){uint a=(uint)(y*(n+1)+x),b=a+1,c=a+(uint)n+1,d=c+1;Triangle(expected,a,c,b);Triangle(expected,b,c,d);}}
            for(int edge=0;edge<4;edge++){for(int t=0;t<n;t++){
                uint g0=layout.EdgeGrid(edge,t),g1=layout.EdgeGrid(edge,t+1),s0=layout.Skirt(edge,t),s1=layout.Skirt(edge,t+1);
                Triangle(expected,g0,s0,g1);Triangle(expected,g1,s0,s1);Triangle(expected,g0,g1,s0);Triangle(expected,g1,s1,s0);
            }}
            Assert.That(actual,Is.EquivalentTo(expected));Assert.That(total,Is.EqualTo(n*n*6+4*n*12));
            var bounds=new Vector4[clusters];PlanarGridPage.ComputeClusterBounds(page.Vertices,0,bounds,layout);
            for(int cluster=0;cluster<clusters;cluster++){
                var c=page.Clusters[cluster];Vector3 center=bounds[cluster];
                for(uint i=0;i<c.IndexCount;i++){Vector3 p=page.Vertices[page.Indices[c.FirstIndex+i]].Position;Assert.That(Vector3.Distance(p,center),Is.LessThanOrEqualTo(bounds[cluster].w+1e-6f));}
            }
        }
        [Test]
        public void Default64PageRetainsTheCompleteSerializedLegacyFingerprint(){
            byte[] bytes=VirtualGeometryPageCodec.Write(PlanarGridPage.Create());
            using(var sha=SHA256.Create()){
                string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                Assert.That(bytes.Length,Is.EqualTo(380628));Assert.That(hash,Is.EqualTo("0c61b6325ff95e23f88f5f0e33ee60aaf2a854b1d401776b58ba356326fd4099"),"基準はAssetsの旧N64実装を別assemblyで直列化したもの。");
            }
        }
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void VariableGridBudgetNeverLosesTheVgSubpixelCoverageMargin(int n){
            var layout=new VirtualGeometryGridLayout(n,8);
            foreach(int wanted in new[]{16,187,614,2000,10000,100000}){foreach(int contact in new[]{0,76}){foreach(int limit in new[]{16*1024*1024,32*1024*1024,256*1024*1024}){
                int actual=PlanetCellDrawBudget.ClampSelectionBudget(wanted,limit,contact,layout),drawable=PlanetCellDrawBudget.MaximumDrawableCells(limit,layout);
                Assert.That(PlanetCellDrawBudget.MaximumSelectableCells(actual,contact),Is.LessThanOrEqualTo(drawable));
                Assert.That(PlanetCellDrawBudget.RequiredVisibleIndices(actual,contact,layout),Is.LessThanOrEqualTo(limit));
                if(actual<wanted){Assert.That(PlanetCellDrawBudget.MaximumSelectableCells(actual+1,contact),Is.GreaterThan(drawable));}
                if(n==64){Assert.That(actual,Is.EqualTo(PlanetCellDrawBudget.ClampSelectionBudget(wanted,limit,contact)));}
            }}}
        }
        [Test]
        public void EightQuadsAtLevelPlusThreeHasTheSameVertexSpacingAs64(){
            var coarse=new PlanetCellSelector(1737400,0,64,26,2);var fine=new PlanetCellSelector(1737400,0,8,29,2);
            foreach(int level in new[]{0,8,20,26}){Assert.That(fine.QuadArc(level+3),Is.EqualTo(coarse.QuadArc(level)));Assert.That(fine.SkirtDepth(level+3),Is.EqualTo(coarse.SkirtDepth(level)));}
            Assert.That(new PlanetCellMeshBuilder(8).SlotVertexCount,Is.EqualTo(117));Assert.That(new PlanetCellMeshBuilder(64).SlotVertexCount,Is.EqualTo(4485));
        }
        [Test]
        public void WorkerCacheCanAlternateLayerGridSizesWithoutReusingAnInvalidVertexStride(){
            var key=PlanetCellKey.Root(4);LogicalScalar.TryFromFloat(128,out var radius);Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var frame),Is.True);
            foreach(int n in new[]{64,8,16,64,16,8}){
                var builder=PlanetHeightTerrainSource.WorkerBuilderForGrid(n);var output=new VirtualGeometryPackedVertex[(n+1)*(n+5)];
                Assert.That(builder.Build(in frame,128,PlanetZeroHeightProvider.Instance,128*Math.PI*.5/n,2,new Vector4(0,0,1,0),output,0,out _,out _,out _),Is.True);Assert.That(builder.SlotVertexCount,Is.EqualTo(output.Length));
            }
        }
        [Test]
        public void UnsupportedLayoutAndInsufficientStorageAreRejected(){
            Assert.Throws<ArgumentException>(()=>PlanarGridPage.Create(new VirtualGeometryGridLayout(32,8)));
            Assert.Throws<ArgumentException>(()=>PlanarGridPage.Create(new VirtualGeometryGridLayout(16,4)));
            var layout=new VirtualGeometryGridLayout(8,8);
            Assert.Throws<ArgumentException>(()=>PlanarGridPage.ComputeClusterBounds(new VirtualGeometryPackedVertex[116],0,new Vector4[5],layout));
            Assert.Throws<ArgumentException>(()=>PlanarGridPage.ComputeClusterBounds(new VirtualGeometryPackedVertex[117],0,new Vector4[4],layout));
        }
    }
}
