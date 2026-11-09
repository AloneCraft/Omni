using System;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>接地別枠も含めた単一binding容量と、ShaderのslotレコードABIを検査する。</summary>
    public sealed class PlanetTerrainVertexPoolTests{
        [TestCase(8,56100,1024)] [TestCase(8,69300,8192)] [TestCase(16,69300,8192)]
        public void BindingCapacityIncludesExactContactStorage(int n,int wanted,int exact){
            const long limit=128L*1024*1024;int actual=PlanetTerrainVertexPool.ResolveCapacity(wanted,n,exact,limit);
            long vertices=(n+1L)*(n+5L),bytes=vertices*(12L*actual+32L*Math.Min(actual,exact));
            Assert.That(actual,Is.GreaterThan(0));Assert.That(bytes,Is.LessThanOrEqualTo(limit));
            if(actual<wanted){Assert.That(vertices*(12L*(actual+1)+32L*Math.Min(actual+1,exact)),Is.GreaterThan(limit));}
            if(n==8){Assert.That(actual,Is.EqualTo(wanted));}
        }
        [Test]
        public void StorageAbiAndUnrepresentableBudgetsAreExplicit(){
            Assert.That(Marshal.SizeOf<PlanetTerrainStorageRecord>(),Is.EqualTo(64));
            Assert.That(Marshal.OffsetOf<PlanetTerrainStorageRecord>(nameof(PlanetTerrainStorageRecord.Control)).ToInt32(),Is.EqualTo(48));
            Assert.That(PlanetTerrainVertexPool.ResolveCapacity(100,8,6,0),Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(()=>PlanetTerrainVertexPool.ResolveCapacity(100,64,6,128L*1024*1024));
        }
    }
}
