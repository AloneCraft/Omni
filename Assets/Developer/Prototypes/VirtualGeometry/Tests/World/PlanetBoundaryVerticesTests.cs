using System;
using System.Collections.Generic;
using NUnit.Framework;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>境界(64 quad の外周 256 点)の頂点を、辞書でなく固定配列で持つ <see cref="PlanetBoundaryVertices"/>。</summary>
    public sealed class PlanetBoundaryVerticesTests{
        private const int Quads=64,Side=65;
        private static VirtualGeometrySharedVertex Vertex(ulong id){
            L.Scalar.TryFromDouble(id,out var x);var position=new L.Vector3(in x,in x,in x);
            return new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(Guid.Parse("938486ec-9bd2-48e7-b4d0-9c1573056c6b"),id),1,in position);
        }
        private static IEnumerable<int> BoundaryIndices(){
            for(int y=0;y<=Quads;y++){int step=y==0||y==Quads?1:Quads;for(int x=0;x<=Quads;x+=step){yield return y*Side+x;}}
        }
        [Test]
        public void EveryBoundaryPointHasItsOwnSlotAndInteriorPointsHaveNone(){
            var slots=new HashSet<int>();int count=0;
            foreach(int index in BoundaryIndices()){int slot=PlanetBoundaryVertices.SlotOf(index);Assert.That(slot,Is.InRange(0,255),"index="+index);Assert.That(slots.Add(slot),Is.True,"slot の重複 index="+index);count++;}
            Assert.That(count,Is.EqualTo(256));Assert.That(slots.Count,Is.EqualTo(256));
            int interior=0;for(int y=1;y<Quads;y++){for(int x=1;x<Quads;x++){Assert.That(PlanetBoundaryVertices.SlotOf(y*Side+x),Is.EqualTo(-1));interior++;}}
            Assert.That(interior,Is.EqualTo(63*63));Assert.That(PlanetBoundaryVertices.SlotOf(-1),Is.EqualTo(-1));Assert.That(PlanetBoundaryVertices.SlotOf(Side*Side),Is.EqualTo(-1));
        }
        [Test]
        public void AddedPointsAreFoundByLocalIndexAndCopiedByVertexId(){
            var boundary=new PlanetBoundaryVertices();
            Assert.That(boundary.Count,Is.Zero);Assert.That(boundary.Contains(0),Is.False);Assert.That(boundary.TryGet(0,out _),Is.False);
            var copied=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertex>();boundary.CopyInto(copied);Assert.That(copied,Is.Empty,"何も足していなければ空");
            ulong next=1;var expected=new Dictionary<int,ulong>();
            foreach(int index in BoundaryIndices()){boundary.Add(index,Vertex(next));expected[index]=next;next++;}
            Assert.That(boundary.Count,Is.EqualTo(256));
            foreach(var pair in expected){Assert.That(boundary.Contains(pair.Key),Is.True);Assert.That(boundary.TryGet(pair.Key,out var found),Is.True);Assert.That(found.Id.Value,Is.EqualTo(pair.Value));}
            boundary.CopyInto(copied);Assert.That(copied.Count,Is.EqualTo(256));
            // 置き換えても件数は増えない。
            boundary.Add(0,Vertex(999));Assert.That(boundary.Count,Is.EqualTo(256));Assert.That(boundary.TryGet(0,out var replaced),Is.True);Assert.That(replaced.Id.Value,Is.EqualTo(999UL));
            Assert.That(boundary.Contains(Side+1),Is.False,"内側の点は持たない");
            Assert.Throws<ArgumentOutOfRangeException>(()=>boundary.Add(Side+1,Vertex(5)));
        }
        [Test]
        public void SharedReferencesAreKeptAndCopiedWithoutCopyingTheVertex(){
            var boundary=new PlanetBoundaryVertices();
            var shared=new VirtualGeometrySharedVertexReference(Vertex(42));
            boundary.Add(0,shared);
            Assert.That(boundary.TryGetShared(0,out var found),Is.True);
            Assert.That(found,Is.SameAs(shared),"渡した入れ物をそのまま持つ");
            Assert.That(boundary.TryGet(0,out var value),Is.True);Assert.That(value.Id.Value,Is.EqualTo(42UL));
            var copied=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexReference>();boundary.CopyInto(copied);
            Assert.That(copied[shared.Value.Id],Is.SameAs(shared),"写す先にも同じ入れ物");
            Assert.That(boundary.TryGetShared(1,out _),Is.False);
            Assert.Throws<ArgumentNullException>(()=>boundary.Add(1,(VirtualGeometrySharedVertexReference)null));
        }
    }
}
