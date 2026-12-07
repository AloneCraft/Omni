using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>GPUへ適用する差分を独立なDictionaryと配列で照合する。GPU転送・fence自体のテストではない。</summary>
    public sealed class PlanetGpuResidencyBuilderTests{
        private static PlanetGpuKey Key(int i)=>PlanetGpuKey.FromKey(new PlanetCellKey(i%6,16,new PlanetCellCoordinate((ulong)i,0),new PlanetCellCoordinate(91,0)));
        private static PlanetGpuResidentEntry Entry(PlanetGpuKey key,uint slot,uint generation=1)=>new PlanetGpuResidentEntry{Key=key,Slot=slot,Generation=generation,Epoch=17,Occupied=1};
        private static void Apply(PlanetGpuTablePatch patch,PlanetGpuResidentEntry[] shadow){for(int i=0;i<patch.Indices.Length;i++){shadow[patch.Indices[i]]=patch.Entries[i];}}
        private static void Check(PlanetGpuResidencyBuilder builder,Dictionary<PlanetGpuKey,PlanetGpuResidentEntry> reference,PlanetGpuResidentEntry[] shadow){
            var patch=builder.BuildPatch();var scatter=patch.CreateScatterEntries();
            Assert.That(Marshal.SizeOf<PlanetGpuResidentPatchEntry>(),Is.EqualTo(52));Assert.That(Marshal.OffsetOf<PlanetGpuResidentPatchEntry>(nameof(PlanetGpuResidentPatchEntry.Index)).ToInt32(),Is.EqualTo(48));
            for(int i=0;i<scatter.Length;i++){Assert.That(scatter[i].Index,Is.EqualTo(patch.Indices[i]));Assert.That(scatter[i].Entry,Is.EqualTo(patch.Entries[i]));}
            Apply(patch,shadow);Assert.That(builder.Acknowledge(patch),Is.True);Assert.That(builder.Count,Is.EqualTo(reference.Count));
            var seen=new HashSet<PlanetGpuKey>();int mask=shadow.Length-1;
            foreach(var entry in shadow){if(entry.Occupied==0){continue;}Assert.That(entry.Occupied,Is.EqualTo(1));Assert.That(seen.Add(entry.Key),Is.True);Assert.That(reference.ContainsKey(entry.Key),Is.True);Assert.That(entry,Is.EqualTo(reference[entry.Key]));}
            Assert.That(seen.Count,Is.EqualTo(reference.Count));
            foreach(var pair in reference){
                Assert.That(builder.TryGet(pair.Key,out var found),Is.True);Assert.That(found,Is.EqualTo(pair.Value));
                int home=(int)(pair.Key.Hash32()&(uint)mask);bool hit=false;
                for(int probe=0;probe<patch.MaximumProbeLength;probe++){
                    var candidate=shadow[(home+probe)&mask];if(candidate.Occupied==0){break;}if(candidate.Key.Equals(pair.Key)){Assert.That(candidate,Is.EqualTo(pair.Value));hit=true;break;}
                }
                Assert.That(hit,Is.True,"delta-applied GPU-layout lookup lost resident key");
            }
        }
        [Test]
        public void BackshiftDeletionPreservesAHashClusterAcrossTheArrayWrap(){
            var builder=new PlanetGpuResidencyBuilder(16,64,17);var keys=new List<PlanetGpuKey>();
            for(int i=0;keys.Count<8;i++){var key=Key(i);if((key.Hash32()&15u)==15u){keys.Add(key);}}
            var reference=new Dictionary<PlanetGpuKey,PlanetGpuResidentEntry>();var shadow=new PlanetGpuResidentEntry[16];
            for(int i=0;i<keys.Count;i++){var e=Entry(keys[i],(uint)i);Assert.That(builder.Upsert(e),Is.EqualTo(PlanetGpuTableUpdate.Added));reference.Add(keys[i],e);}
            Check(builder,reference,shadow);Assert.That(builder.MaximumProbeLength,Is.EqualTo(8));
            foreach(int index in new[]{0,4,7,2}){Assert.That(builder.Remove(keys[index]),Is.True);reference.Remove(keys[index]);Check(builder,reference,shadow);}
        }
        [Test]
        public void MixedUpdatesAndDeletesMatchADictionaryAndTheAppliedGpuLayout(){
            var builder=new PlanetGpuResidencyBuilder(128,64,17);var reference=new Dictionary<PlanetGpuKey,PlanetGpuResidentEntry>();var shadow=new PlanetGpuResidentEntry[128];var random=new Random(51937);
            for(int step=0;step<2000;step++){
                var key=Key(random.Next(128));
                if(random.Next(3)==0){bool existed=reference.Remove(key);Assert.That(builder.Remove(key),Is.EqualTo(existed));}
                else{
                    var entry=Entry(key,(uint)random.Next(64),(uint)random.Next(1,9));bool exists=reference.TryGetValue(key,out var old),slotInUse=false;
                    foreach(var value in reference.Values){if(value.Slot==entry.Slot&&!value.Key.Equals(key)){slotInUse=true;}}
                    PlanetGpuTableUpdate expected=slotInUse?PlanetGpuTableUpdate.SlotInUse:exists?(old.Slot==entry.Slot&&old.Generation==entry.Generation?PlanetGpuTableUpdate.Unchanged:PlanetGpuTableUpdate.Updated):reference.Count>=64?PlanetGpuTableUpdate.Full:PlanetGpuTableUpdate.Added;
                    Assert.That(builder.Upsert(entry),Is.EqualTo(expected));if(expected==PlanetGpuTableUpdate.Added||expected==PlanetGpuTableUpdate.Updated){reference[key]=entry;}
                }
                if(step%20==0){Check(builder,reference,shadow);}
            }
            Check(builder,reference,shadow);
        }
        [Test]
        public void FullAndAliasedSlotsNeverReplaceExistingResidents(){
            var builder=new PlanetGpuResidencyBuilder(4,4,17);var a=Entry(Key(0),0);var b=Entry(Key(1),1);
            Assert.That(builder.Upsert(a),Is.EqualTo(PlanetGpuTableUpdate.Added));Assert.That(builder.Upsert(b),Is.EqualTo(PlanetGpuTableUpdate.Added));
            Assert.That(builder.Upsert(Entry(Key(2),2)),Is.EqualTo(PlanetGpuTableUpdate.Full));Assert.That(builder.Upsert(Entry(Key(2),0)),Is.EqualTo(PlanetGpuTableUpdate.SlotInUse));
            Assert.That(builder.TryGet(a.Key,out var actual),Is.True);Assert.That(actual,Is.EqualTo(a));Assert.That(builder.Count,Is.EqualTo(2));
            Assert.That(builder.Remove(a.Key),Is.True);Assert.That(builder.Upsert(Entry(Key(2),0,2)),Is.EqualTo(PlanetGpuTableUpdate.Added));Assert.That(builder.TryGet(a.Key,out _),Is.False);
        }
        [Test]
        public void OldAcknowledgementsAndOtherOwnersCannotLoseUnsentChanges(){
            var builder=new PlanetGpuResidencyBuilder(16,8,17);var old=builder.BuildPatch();Assert.That(old.FullUpload,Is.True);Assert.That(old.Entries.Length,Is.EqualTo(16));
            builder.Upsert(Entry(Key(0),0));Assert.That(builder.Acknowledge(old),Is.False);var first=builder.BuildPatch();Assert.That(first.FullUpload,Is.True);Assert.That(builder.Acknowledge(first),Is.True);
            builder.Upsert(Entry(Key(1),1));var sparse=builder.BuildPatch();Assert.That(sparse.FullUpload,Is.False);Assert.That(sparse.Entries.Length,Is.EqualTo(1));Assert.That(builder.Acknowledge(first),Is.False);
            var other=new PlanetGpuResidencyBuilder(16,8,17);Assert.Throws<ArgumentException>(()=>other.Acknowledge(sparse));Assert.That(builder.BuildPatch().Entries.Length,Is.EqualTo(1));
            Assert.That(builder.Acknowledge(sparse),Is.True);Assert.That(builder.BuildPatch().Entries.Length,Is.Zero);
        }
        [Test]
        public void PatchesRetainTheirValuesWhileLaterSlotGenerationsChange(){
            var builder=new PlanetGpuResidencyBuilder(16,8,17);var entry=Entry(Key(0),0);builder.Upsert(entry);var first=builder.BuildPatch();builder.Acknowledge(first);
            entry.Generation=2;builder.Upsert(entry);var second=builder.BuildPatch();entry.Generation=3;builder.Upsert(entry);
            Assert.That(second.Entries[0].Generation,Is.EqualTo(2));Assert.That(builder.TryGet(entry.Key,out var current),Is.True);Assert.That(current.Generation,Is.EqualTo(3));Assert.That(builder.Acknowledge(second),Is.False);
        }
        [Test]
        public void InvalidEntriesAreRejectedBeforeMutatingTheTable(){
            var builder=new PlanetGpuResidencyBuilder(16,8,17);var entry=Entry(Key(0),0);
            foreach(int invalid in new[]{0,1,2,3}){
                var bad=entry;switch(invalid){case 0:bad.Generation=0;break;case 1:bad.Epoch=18;break;case 2:bad.Slot=8;break;default:bad.Occupied=0;break;}
                Assert.Throws<ArgumentException>(()=>builder.Upsert(bad));Assert.That(builder.Count,Is.Zero);
            }
            Assert.That(builder.Remove(entry.Key),Is.False);Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetGpuResidencyBuilder(3,8,17));
        }
    }
}
