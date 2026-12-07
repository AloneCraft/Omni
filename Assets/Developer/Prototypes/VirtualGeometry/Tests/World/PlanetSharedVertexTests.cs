using System;
using System.Collections.Generic;
using NUnit.Framework;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetSharedVertexTests{
        [Test]
        public void AllCubeEdgesAndCornersHaveOneCanonicalIdentityAcrossFaces(){
            var counts=new Dictionary<PlanetSharedVertexKey,int>();
            for(int face=0;face<6;face++){
                var cell=PlanetCellKey.Root(face);
                for(int y=0;y<=8;y++){for(int x=0;x<=8;x++){
                    var key=PlanetSharedVertexKey.Create(in cell,8,x,y);counts.TryGetValue(key,out int count);counts[key]=count+1;
                }}
            }
            Assert.That(counts.Count,Is.EqualTo(386));int corners=0,edges=0;
            foreach(int count in counts.Values){Assert.That(count,Is.InRange(1,3));if(count==3){corners++;}if(count==2){edges++;}}
            Assert.That(corners,Is.EqualTo(8));Assert.That(edges,Is.EqualTo(84));
        }
        [Test]
        public void AdjacentCellsAndDifferentLodsNameTheSameDyadicSample(){
            var root=PlanetCellKey.Root(4);var left=root.Child(0);var right=root.Child(1);
            for(int y=0;y<=8;y++){
                Assert.That(PlanetSharedVertexKey.Create(in left,8,8,y),Is.EqualTo(PlanetSharedVertexKey.Create(in right,8,0,y)));
            }
            Assert.That(PlanetSharedVertexKey.Create(in root,8,5,4),Is.EqualTo(PlanetSharedVertexKey.Create(in right,8,2,8)));
        }
        private static bool Zero(in PlanetSharedVertexKey key,in L.Vector3 direction,out L.Scalar height){height=L.Scalar.Zero;return true;}
        [Test]
        public void LogicalCanonicalCoordinatesAndIdsDoNotDependOnFaceOrRequestOrder(){
            var domain=new Guid("c295fc56-e96b-450a-87e1-1f132241f792");var origin=L.Vector3.Zero;L.Scalar.TryFromDouble(1737400,out var radius);
            var a=new PlanetSharedVertexCatalog(domain,in origin,in radius,32);var b=new PlanetSharedVertexCatalog(domain,in origin,in radius,32);
            var face=PlanetCellKey.Root(0);var key=PlanetSharedVertexKey.Create(in face,8,8,8);
            Assert.That(a.TryCreate(in key,7,Zero,out var first),Is.True);
            // Find the two other faces at this corner, then require exact Logical raw equality.
            int matching=0;
            for(int f=1;f<6;f++){var cell=PlanetCellKey.Root(f);foreach(int x in new[]{0,8}){foreach(int y in new[]{0,8}){
                var other=PlanetSharedVertexKey.Create(in cell,8,x,y);if(!other.Equals(key)){continue;}
                Assert.That(b.TryCreate(in other,7,Zero,out var next),Is.True);Assert.That(first.Id,Is.EqualTo(next.Id));Assert.That(first.Position,Is.EqualTo(next.Position));matching++;
            }}}
            Assert.That(matching,Is.EqualTo(2));
        }
        [Test]
        public void MissingHeightAndCatalogBudgetDoNotCreateFakeVertices(){
            var domain=new Guid("c295fc56-e96b-450a-87e1-1f132241f792");var origin=L.Vector3.Zero;L.Scalar.TryFromDouble(1737400,out var radius);
            var catalog=new PlanetSharedVertexCatalog(domain,in origin,in radius,1);var cell=PlanetCellKey.Root(0);
            var key=PlanetSharedVertexKey.Create(in cell,8,4,4);var other=PlanetSharedVertexKey.Create(in cell,8,5,4);
            bool Pending(in PlanetSharedVertexKey k,in L.Vector3 d,out L.Scalar height){height=L.Scalar.Zero;return false;}
            Assert.That(catalog.TryCreate(in key,1,Pending,out _),Is.False);Assert.That(catalog.TryCreate(in key,1,Zero,out _),Is.True);
            Assert.That(catalog.TryCreate(in other,1,Zero,out _),Is.False);
        }
        /// <summary>以前の ID 計算(MemoryStream へ書いたバイト列の FNV-1a)。新しい割り当てなしの計算が、これと 1 ビットも違わないことの基準。</summary>
        private static ulong LegacyIdentityHash(in PlanetSharedVertexKey key){
            using(var stream=new System.IO.MemoryStream())using(var writer=new System.IO.BinaryWriter(stream)){
                writer.Write(1);writer.Write(key.Shift);
                foreach(var part in new[]{key.X,key.Y,key.Z}){byte[] bytes=part.ToByteArray();writer.Write(bytes.Length);writer.Write(bytes);}
                ulong hash=14695981039346656037UL;foreach(byte value in stream.ToArray()){hash=unchecked((hash^value)*1099511628211UL);}return hash;
            }
        }
        /// <summary>浅い階層から格子の限界(FractionalBits-2)に近い深い階層まで、非自明な座標(0/1 が混ざる)の Cell を面ごとに作る。</summary>
        private static List<PlanetCellKey> SampleCells(){
            var cells=new List<PlanetCellKey>();var wanted=new HashSet<int>{0,1,2,3,5,8,12,16,20,24,32,40,48,56,64,72,80,88};
            for(int face=0;face<6;face++){
                var cell=PlanetCellKey.Root(face);
                for(int level=0;level<=88;level++){
                    if(wanted.Contains(level)){cells.Add(cell);}
                    cell=cell.Child((level*5+face*3+(level>>2))&3);
                }
            }
            return cells;
        }
        private static IEnumerable<(PlanetCellKey cell,int quads,int x,int y)> SampleLattice(){
            foreach(var cell in SampleCells()){
                foreach(int quads in new[]{1,2,8,64,128}){
                    int bits=0;for(int q=quads;q>1;q>>=1){bits++;}
                    if(cell.Level+bits+2>L.Scalar.FractionalBits){continue;}
                    foreach(int x in new[]{0,quads/2,quads,1<=quads?1:0,Math.Max(quads-1,0)}){foreach(int y in new[]{0,quads/2,quads,Math.Max(quads-1,0)}){yield return(cell,quads,x,y);}}
                }
            }
        }
        private static List<PlanetSharedVertexKey> SampleKeys(){
            var keys=new List<PlanetSharedVertexKey>();
            foreach(var sample in SampleLattice()){keys.Add(PlanetSharedVertexKey.Create(in sample.cell,sample.quads,sample.x,sample.y));}
            return keys;
        }
        /// <summary>以前の Create(System.Numerics.BigInteger の演算)。固定長 128 ビットの新しい Create が、これと値を 1 ビットも変えないことの基準。</summary>
        private static (System.Numerics.BigInteger x,System.Numerics.BigInteger y,System.Numerics.BigInteger z,int shift) ReferenceCreate(in PlanetCellKey cell,int quads,int x,int y){
            int bits=0;for(int q=quads;q>1;q>>=1){bits++;}int shift=cell.Level+bits;
            System.Numerics.BigInteger cells=System.Numerics.BigInteger.One<<shift;
            System.Numerics.BigInteger cx=((System.Numerics.BigInteger)cell.X.High<<64)|cell.X.Low,cy=((System.Numerics.BigInteger)cell.Y.High<<64)|cell.Y.Low;
            System.Numerics.BigInteger u=2*(cx*quads+x)-cells,v=2*(cy*quads+y)-cells;
            var normal=CubeSphere.Normal(cell.Face);var axisU=CubeSphere.U(cell.Face);var axisV=CubeSphere.V(cell.Face);
            var px=normal.x*cells+axisU.x*u+axisV.x*v;var py=normal.y*cells+axisU.y*u+axisV.y*v;var pz=normal.z*cells+axisU.z*u+axisV.z*v;
            while(shift>0&&px.IsEven&&py.IsEven&&pz.IsEven){px>>=1;py>>=1;pz>>=1;shift--;}
            return(px,py,pz,shift);
        }
        [Test]
        public void CreateEqualsTheBigIntegerReferenceForEveryFaceAndDepth(){
            int checkedKeys=0;
            foreach(var sample in SampleLattice()){
                var reference=ReferenceCreate(in sample.cell,sample.quads,sample.x,sample.y);var key=PlanetSharedVertexKey.Create(in sample.cell,sample.quads,sample.x,sample.y);
                string where="face="+sample.cell.Face+" level="+sample.cell.Level+" quads="+sample.quads+" x="+sample.x+" y="+sample.y;
                Assert.That(key.Shift,Is.EqualTo(reference.shift),where);Assert.That(key.X,Is.EqualTo(reference.x),where);Assert.That(key.Y,Is.EqualTo(reference.y),where);Assert.That(key.Z,Is.EqualTo(reference.z),where);
                // 2^53 以下の成分は、BigInteger からの変換と同じ double になる(TryCanonical の入力)。
                foreach(var pair in new[]{(key.LatticeX,reference.x),(key.LatticeY,reference.y),(key.LatticeZ,reference.z)}){
                    if(pair.Item1.TryToExactDouble(out double exact)){Assert.That(exact,Is.EqualTo((double)pair.Item2),where);}else{Assert.That(System.Numerics.BigInteger.Abs(pair.Item2),Is.GreaterThan(new System.Numerics.BigInteger(1L<<53)),where);}
                }
                checkedKeys++;
            }
            Assert.That(checkedKeys,Is.GreaterThan(3000));
        }
        [Test]
        public void CreateDoesNotAllocate(){
            var cell=PlanetCellKey.Root(1);for(int i=0;i<24;i++){cell=cell.Child((i*5+3)&3);}
            ulong sink=0;for(int x=0;x<=64;x++){sink^=PlanetSharedVertexKey.Create(in cell,64,x,64-x).IdentityHash();}
            var recorder=AllocationProbe.Start();
            for(int pass=0;pass<4;pass++){for(int x=0;x<=64;x++){sink^=PlanetSharedVertexKey.Create(in cell,64,x,64-x).IdentityHash();}}
            recorder.Stop();long allocations=AllocationProbe.Count(recorder);recorder.Dispose();
            Assert.That(allocations,Is.Zero,"境界キーの作成(Create)で割り当てを出さない(以前は 1 回あたり約 22 回)");GC.KeepAlive(sink);
        }
        [Test]
        public void IdentityHashEqualsTheOriginalByteStreamHashForFaceBoundaryCornerAndDeepKeys(){
            var keys=SampleKeys();var seen=new HashSet<ulong>();
            foreach(var key in keys){Assert.That(key.IdentityHash(),Is.EqualTo(LegacyIdentityHash(in key)),"ID は読み込み直しや要求順で変わってはならない: "+key.Shift);seen.Add(key.IdentityHash());}
            Assert.That(keys.Count,Is.GreaterThan(1000));Assert.That(seen.Count,Is.GreaterThan(500),"別の点が同じ ID に潰れていない");
        }
        [Test]
        public void IdentityHashDoesNotAllocate(){
            var keys=SampleKeys();ulong sink=0;
            foreach(var key in keys){sink^=key.IdentityHash();}
            var recorder=AllocationProbe.Start();
            for(int pass=0;pass<4;pass++){foreach(var key in keys){sink^=key.IdentityHash();}}
            recorder.Stop();long allocations=AllocationProbe.Count(recorder);recorder.Dispose();
            Assert.That(allocations,Is.Zero,"ID の計算で割り当てを出さない");GC.KeepAlive(sink);
        }
    }
}
