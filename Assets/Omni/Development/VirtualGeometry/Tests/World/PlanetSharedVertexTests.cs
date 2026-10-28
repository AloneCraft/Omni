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
    }
}
