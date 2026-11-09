using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>転送packetを独立な配列へ適用し、初期化・差分・古い完了通知・再利用の契約を検査する。</summary>
    public sealed class PlanetGpuGeometryJournalTests{
        private static PlanetGpuSlotGeometry Value(uint generation=1,uint epoch=7,float size=1)=>new PlanetGpuSlotGeometry{Bounds=new Vector4(size,2,3,4),Metrics=new Vector4(0,1,0,0),Identity=new uint4(generation,epoch,0,0)};
        [Test] public void WireLayoutAndInitialZeroesCoverEverySlotInOrder(){
            Assert.That(Marshal.SizeOf<PlanetGpuGeometryPatchEntry>(),Is.EqualTo(72));var journal=new PlanetGpuGeometryJournal(13,7);var first=journal.BuildPatch();
            Assert.That(first.Entries.Length,Is.EqualTo(13));for(int i=0;i<13;i++){Assert.That(first.Entries[i].Slot,Is.EqualTo(i));Assert.That(first.Entries[i].Ready,Is.Zero);Assert.That(first.Entries[i].Geometry.Identity.x,Is.Zero);}
            Assert.That(journal.Acknowledge(first),Is.True);Assert.That(journal.BuildPatch().Entries,Is.Empty);
        }
        [Test] public void OldAcknowledgementKeepsChangedSlotsAndClearsUnchangedSlots(){
            var journal=new PlanetGpuGeometryJournal(9,7);var first=journal.BuildPatch();var value=Value();journal.Update(3,in value,0);var pending=journal.BuildPatch();
            value.Bounds.x=9;journal.Update(3,in value,1);var other=Value(2);journal.Update(5,in other,2);
            Assert.That(journal.Acknowledge(first),Is.True);Assert.That(journal.BuildPatch().Entries.Length,Is.EqualTo(2));
            Assert.That(journal.Acknowledge(pending),Is.True);var final=journal.BuildPatch();Assert.That(final.Entries.Length,Is.EqualTo(2));
            Assert.That(final.Entries[0].Slot,Is.EqualTo(3));Assert.That(final.Entries[0].Ready,Is.EqualTo(1));Assert.That(final.Entries[0].Geometry.Bounds.x,Is.EqualTo(9));Assert.That(final.Entries[1].Slot,Is.EqualTo(5));
            journal.Acknowledge(final);Assert.That(journal.BuildPatch().Entries,Is.Empty);
        }
        [Test] public void IdenticalUpdateDoesNotUploadAgainAndForeignAcknowledgementIsRejected(){
            var a=new PlanetGpuGeometryJournal(2,7);var b=new PlanetGpuGeometryJournal(2,7);var value=Value();a.Update(0,in value,1);var sent=a.BuildPatch();
            Assert.That(b.Acknowledge(sent),Is.False);Assert.That(b.BuildPatch().Entries.Length,Is.EqualTo(2));Assert.That(a.Acknowledge(sent),Is.True);a.Update(0,in value,1);Assert.That(a.BuildPatch().Entries,Is.Empty);
        }
        [Test] public void ReusedSlotCannotLoseItsNewGenerationToOldCompletion(){
            var journal=new PlanetGpuGeometryJournal(3,7);journal.Acknowledge(journal.BuildPatch());var old=Value(10);journal.Update(1,in old,10);var sent=journal.BuildPatch();
            journal.Update(1,default,0);var current=Value(11);journal.Update(1,in current,0);journal.Acknowledge(sent);
            var next=journal.BuildPatch();Assert.That(next.Entries.Length,Is.EqualTo(1));Assert.That(next.Entries[0].Geometry.Identity.x,Is.EqualTo(11));Assert.That(next.Entries[0].Ready,Is.Zero);
        }
        [Test] public void InvalidIdentityReadyBoundsAndParentAreRejectedWithoutPublishing(){
            var journal=new PlanetGpuGeometryJournal(3,7);journal.Acknowledge(journal.BuildPatch());
            for(int fault=0;fault<7;fault++){
                var value=Value();uint ready=1;
                switch(fault){case 0:value.Identity.y=8;break;case 1:ready=2;break;case 2:value.Bounds.x=float.NaN;break;case 3:value.Bounds.w=-1;break;case 4:value.Metrics.w=.5f;break;case 5:value.Identity.z=1;value.Identity.w=1;break;case 6:value.Identity.x=0;ready=0;break;}
                Assert.Throws<ArgumentException>(()=>journal.Update(0,in value,ready),"fault "+fault);
            }
            Assert.That(journal.BuildPatch().Entries,Is.Empty);
        }
        [Test] public void RandomChangesAndDelayedAcknowledgementsReconstructTheLatestState(){
            const int capacity=17;var journal=new PlanetGpuGeometryJournal(capacity,7);var random=new System.Random(703);var model=new PlanetGpuSlotGeometry[capacity];var expectedReady=new uint[capacity];var received=new PlanetGpuGeometryPatchEntry[capacity];var sent=new Queue<PlanetGpuGeometryPatch>();
            void Apply(PlanetGpuGeometryPatch patch){foreach(var entry in patch.Entries){received[entry.Slot]=entry;}Assert.That(journal.Acknowledge(patch),Is.True);}
            Apply(journal.BuildPatch());
            for(int i=0;i<1000;i++){
                int slot=random.Next(capacity);var value=random.Next(5)==0?default:Value((uint)i+1,7,random.Next(100));uint ready=value.Identity.x!=0&&random.Next(2)==0?value.Identity.x:0;
                journal.Update(slot,in value,ready);model[slot]=value;expectedReady[slot]=ready;
                if(i%7==0){sent.Enqueue(journal.BuildPatch());}if(sent.Count>3){Apply(sent.Dequeue());}
            }
            while(sent.Count>0){Apply(sent.Dequeue());}Apply(journal.BuildPatch());
            for(int i=0;i<capacity;i++){Assert.That(received[i].Ready,Is.EqualTo(expectedReady[i]));Assert.That(received[i].Geometry.Identity,Is.EqualTo(model[i].Identity));Assert.That(received[i].Geometry.Bounds,Is.EqualTo(model[i].Bounds));}
            Assert.That(journal.BuildPatch().Entries,Is.Empty);
        }
    }
}
