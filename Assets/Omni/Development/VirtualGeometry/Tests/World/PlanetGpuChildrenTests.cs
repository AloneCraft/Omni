using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuChildrenTests{
        [Test]
        public void OnlyAllFourReadyChildrenCanReplaceTheirReadyParent(){
            var parent=PlanetGpuKey.FromKey(PlanetCellKey.Root(4));
            var entries=new List<PlanetGpuResidentEntry>{new PlanetGpuResidentEntry{Key=parent,Slot=0,Generation=1,Epoch=23,Occupied=1}};
            for(int child=0;child<4;child++){entries.Add(new PlanetGpuResidentEntry{Key=parent.Child(child),Slot=(uint)child+1,Generation=10u+(uint)child,Epoch=23,Occupied=1});}
            var table=new PlanetGpuResidencyTable(entries,16);
            for(int mask=0;mask<16;mask++){
                var ready=new uint[5];ready[0]=1;for(int child=0;child<4;child++){ready[child+1]=(mask&(1<<child))!=0?10u+(uint)child:0;}
                var result=PlanetGpuChildren.Inspect(table,parent,23,ready);
                Assert.That(result.MissingMask,Is.EqualTo((uint)(15^mask)));Assert.That(result.InvalidMask,Is.Zero);Assert.That(result.RequestMask,Is.Zero,"pending work is not a new absent-key request");
                Assert.That(result.Decide(PlanetGpuResidency.Ready,0,94,true,true),Is.EqualTo(mask==15?PlanetGpuSplitDecision.Refine:PlanetGpuSplitDecision.KeepParent));
                Assert.That(result.Decide(PlanetGpuResidency.Ready,0,94,false,true),Is.EqualTo(PlanetGpuSplitDecision.KeepParent));
                Assert.That(result.Decide(PlanetGpuResidency.Ready,0,94,true,false),Is.EqualTo(PlanetGpuSplitDecision.KeepParent));
                Assert.That(result.Decide(PlanetGpuResidency.Pending,0,94,true,true),Is.EqualTo(PlanetGpuSplitDecision.Unavailable));
            }
        }
        [Test]
        public void AbsentAndStaleKeysAreRequestedButInvalidEntriesAreReportedSeparately(){
            var parent=PlanetGpuKey.FromKey(PlanetCellKey.Root(2));
            var entries=new[]{
                new PlanetGpuResidentEntry{Key=parent.Child(0),Slot=0,Generation=1,Epoch=41,Occupied=1},
                new PlanetGpuResidentEntry{Key=parent.Child(1),Slot=1,Generation=2,Epoch=40,Occupied=1},
                new PlanetGpuResidentEntry{Key=parent.Child(2),Slot=10,Generation=3,Epoch=41,Occupied=1}};
            var result=PlanetGpuChildren.Inspect(new PlanetGpuResidencyTable(entries,8),parent,41,new uint[]{1,2});
            Assert.That(result.MissingMask,Is.EqualTo(14));Assert.That(result.InvalidMask,Is.EqualTo(4));Assert.That(result.RequestMask,Is.EqualTo(10));
            Assert.That(result.Slot0,Is.EqualTo(0));Assert.That(result.Slot1,Is.EqualTo(uint.MaxValue));
            Assert.That(result.Decide(PlanetGpuResidency.Ready,0,94,true,true),Is.EqualTo(PlanetGpuSplitDecision.KeepParent));
        }
        [Test]
        public void MaximumDepthAndMalformedKeysNeverProducePartialChildDraws(){
            var empty=new PlanetGpuResidencyTable(Array.Empty<PlanetGpuResidentEntry>(),2);
            var key=PlanetGpuKey.FromKey(new PlanetCellKey(1,96,PlanetCellCoordinate.Zero,PlanetCellCoordinate.Zero));
            var result=PlanetGpuChildren.Inspect(empty,key,1,Array.Empty<uint>());
            Assert.That(result.MissingMask,Is.EqualTo(15));Assert.That(result.InvalidMask,Is.EqualTo(15));Assert.That(result.RequestMask,Is.Zero);
            Assert.That(result.Decide(PlanetGpuResidency.Ready,94,94,true,true),Is.EqualTo(PlanetGpuSplitDecision.KeepParent));
        }
    }
}
