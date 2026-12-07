using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuKeyTests{
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(31)]
        [TestCase(32)]
        [TestCase(33)]
        [TestCase(63)]
        [TestCase(64)]
        [TestCase(65)]
        [TestCase(94)]
        [TestCase(95)]
        [TestCase(96)]
        public void WordBoundaryArithmeticMatchesTheExisting96BitCoordinate(int level){
            var last=PlanetCellCoordinate.Last(level);
            for(int face=0;face<6;face++){
                var x=new PlanetCellCoordinate(0xfedcba9876543210UL&last.Low,0x31415926u&last.High);
                var y=new PlanetCellCoordinate(0x87654321fedcba98UL&last.Low,0x27182818u&last.High);
                var original=new PlanetCellKey(face,level,x,y);var key=PlanetGpuKey.FromKey(original);
                Assert.That(key.IsCanonical,Is.True);Assert.That(key.ToKey(),Is.EqualTo(original));Assert.That(key.Contains(key),Is.True);
                if(level>0){Assert.That(key.Parent().ToKey(),Is.EqualTo(original.Parent()));}
                if(level<96){for(int child=0;child<4;child++){
                    var descendant=key.Child(child);
                    Assert.That(descendant.ToKey(),Is.EqualTo(original.Child(child)));Assert.That(descendant.Parent(),Is.EqualTo(key));Assert.That(key.Contains(descendant),Is.True);
                }}
                var root=PlanetGpuKey.FromKey(PlanetCellKey.Root(face));Assert.That(root.Contains(key),Is.True);
                Assert.That(PlanetGpuKey.FromKey(PlanetCellKey.Root((face+1)%6)).Contains(key),Is.False);
                var ancestor=key;
                while(ancestor.Level>0){ancestor=ancestor.Parent();Assert.That(ancestor.Contains(key),Is.True);}
            }
        }

        [Test]
        public void CanonicalValidationRejectsMalformedMetadataAndBitsAboveTheLevel(){
            foreach(var key in new[]{new PlanetGpuKey(0,0,0,0,0,0,7),new PlanetGpuKey(0,0,0,0,0,0,97u<<3),new PlanetGpuKey(0,0,0,0,0,0,1u<<20),new PlanetGpuKey(0,0,0,0,0,0,0,1),new PlanetGpuKey(1,0,0,0,0,0,0),new PlanetGpuKey(0,1,0,0,0,0,32u<<3),new PlanetGpuKey(0,0,1,0,0,0,64u<<3)}){
                Assert.That(key.IsCanonical,Is.False);Assert.Throws<InvalidOperationException>(()=>key.ToKey());Assert.That(key.Contains(key),Is.False);
            }
            var root=PlanetGpuKey.FromKey(PlanetCellKey.Root(0));Assert.Throws<InvalidOperationException>(()=>root.Parent());
            Assert.Throws<ArgumentOutOfRangeException>(()=>root.Child(4));
            var deep=PlanetGpuKey.FromKey(new PlanetCellKey(0,96,PlanetCellCoordinate.Last(96),PlanetCellCoordinate.Zero));
            Assert.Throws<InvalidOperationException>(()=>deep.Child(0));
        }

        [Test]
        public void HashAndStorageLayoutHaveFixedCrossLanguageVectors(){
            Assert.That(Marshal.SizeOf<PlanetGpuKey>(),Is.EqualTo(32));Assert.That(Marshal.OffsetOf<PlanetGpuKey>(nameof(PlanetGpuKey.Meta)).ToInt32(),Is.EqualTo(24));
            Assert.That(Marshal.SizeOf<PlanetGpuResidentEntry>(),Is.EqualTo(48));Assert.That(Marshal.OffsetOf<PlanetGpuResidentEntry>(nameof(PlanetGpuResidentEntry.Slot)).ToInt32(),Is.EqualTo(32));
            Assert.That(PlanetGpuKey.FromKey(PlanetCellKey.Root(0)).Hash32(),Is.EqualTo(0xa05520c7u));
            Assert.That(PlanetGpuKey.FromKey(PlanetCellKey.Root(5)).Hash32(),Is.EqualTo(0xbc1d7770u));
            var deep=new PlanetCellKey(4,94,PlanetCellCoordinate.Last(94),PlanetCellCoordinate.Last(94));
            Assert.That(PlanetGpuKey.FromKey(deep).Hash32(),Is.EqualTo(0x039961ccu));
        }

        [Test]
        public void CollisionsCannotLoseAResidentAndReadinessNeverAliasesAnOldSlotGeneration(){
            var entries=new List<PlanetGpuResidentEntry>();var ready=new uint[160];
            for(int i=0;i<160;i++){
                var cell=new PlanetCellKey(i%6,8,new PlanetCellCoordinate((ulong)i,0),new PlanetCellCoordinate(71,0));
                entries.Add(new PlanetGpuResidentEntry{Key=PlanetGpuKey.FromKey(cell),Slot=(uint)i,Generation=(uint)i+1,Epoch=17,Occupied=1});ready[i]=(uint)i+1;
            }
            var table=new PlanetGpuResidencyTable(entries,256);
            Assert.That(table.MaximumProbeLength,Is.GreaterThan(1));
            for(int i=0;i<entries.Count;i++){
                Assert.That(table.Lookup(entries[i].Key,17,ready,out var found,out int probes),Is.EqualTo(PlanetGpuResidency.Ready));
                Assert.That(found.Slot,Is.EqualTo(i));Assert.That(probes,Is.LessThanOrEqualTo(table.MaximumProbeLength));
            }
            ready[71]=0;Assert.That(table.Lookup(entries[71].Key,17,ready,out _,out _),Is.EqualTo(PlanetGpuResidency.Pending));
            ready[71]=123456;Assert.That(table.Lookup(entries[71].Key,17,ready,out _,out _),Is.EqualTo(PlanetGpuResidency.Pending));
            Assert.That(table.Lookup(entries[72].Key,18,ready,out _,out _),Is.EqualTo(PlanetGpuResidency.Stale));
            Assert.That(table.Lookup(entries[72].Key,17,new uint[2],out _,out _),Is.EqualTo(PlanetGpuResidency.Invalid));
            Assert.That(table.Lookup(PlanetGpuKey.FromKey(PlanetCellKey.Root(0)),17,ready,out _,out _),Is.EqualTo(PlanetGpuResidency.Absent));
            Assert.That(table.Lookup(entries[72].Key,0,ready,out _,out _),Is.EqualTo(PlanetGpuResidency.Invalid));
        }

        [Test]
        public void EmptyAndInvalidSnapshotsHaveExplicitOutcomes(){
            var empty=new PlanetGpuResidencyTable(Array.Empty<PlanetGpuResidentEntry>(),2);
            Assert.That(empty.Lookup(PlanetGpuKey.FromKey(PlanetCellKey.Root(0)),1,Array.Empty<uint>(),out _,out int probes),Is.EqualTo(PlanetGpuResidency.Absent));Assert.That(probes,Is.Zero);
            var e=new PlanetGpuResidentEntry{Key=PlanetGpuKey.FromKey(PlanetCellKey.Root(0)),Slot=0,Generation=1,Epoch=1,Occupied=1};
            Assert.Throws<ArgumentException>(()=>new PlanetGpuResidencyTable(new[]{e,e},4));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetGpuResidencyTable(new[]{e},3));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetGpuResidencyTable(new[]{e},4,100));
            e.Generation=0;Assert.Throws<ArgumentException>(()=>new PlanetGpuResidencyTable(new[]{e},4));
        }
    }
}
