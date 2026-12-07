using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuFrontierTests{
        private const PlanetGpuSplitHint Split=PlanetGpuSplitHint.WantsSplit|PlanetGpuSplitHint.SeamsAllow;
        private sealed class Fixture{
            public readonly List<PlanetGpuResidentEntry> Entries=new List<PlanetGpuResidentEntry>();
            public readonly Dictionary<PlanetGpuKey,PlanetGpuResidentEntry> ByKey=new Dictionary<PlanetGpuKey,PlanetGpuResidentEntry>();
            public readonly List<uint> Ready=new List<uint>();
            public PlanetGpuFrontierNode Add(PlanetGpuKey key,bool ready=true,uint epoch=17){
                if(ByKey.TryGetValue(key,out var previous)){return Node(previous);}
                var entry=new PlanetGpuResidentEntry{Key=key,Slot=(uint)Entries.Count,Generation=(uint)Entries.Count+11,Epoch=epoch,Occupied=1};
                Entries.Add(entry);ByKey.Add(key,entry);Ready.Add(ready?entry.Generation:0);return Node(entry);
            }
            public PlanetGpuResidencyTable Table(){int capacity=2;while(capacity<=Entries.Count*2){capacity*=2;}return new PlanetGpuResidencyTable(Entries,capacity);}
            public static PlanetGpuFrontierNode Node(PlanetGpuResidentEntry e)=>new PlanetGpuFrontierNode{Key=e.Key,Slot=e.Slot,Generation=e.Generation,Anchor=(uint)e.Key.Face};
        }
        private static PlanetGpuSplitHint[] Hints(int count){var result=new PlanetGpuSplitHint[count];for(int i=0;i<count;i++){result[i]=Split;}return result;}
        private static void AddDescendants(Fixture f,PlanetGpuKey key,int depth){f.Add(key);if(depth==0){return;}for(int c=0;c<4;c++){AddDescendants(f,key.Child(c),depth-1);}}
        private static void AssertCompleteSphere(IReadOnlyList<PlanetGpuFrontierNode> nodes){
            // GPUのprefixやContainsを使わず、既存keyと192 bit面積で独立に検査する。
            var area=new BigInteger[6];var keys=new HashSet<PlanetCellKey>();
            foreach(var node in nodes){var key=node.Key.ToKey();Assert.That(keys.Add(key),Is.True);area[key.Face]+=BigInteger.One<<(2*(96-key.Level));}
            foreach(var key in keys){var ancestor=key;while(ancestor.Level>0){ancestor=ancestor.Parent();Assert.That(keys.Contains(ancestor),Is.False,"ancestor overlap");}}
            foreach(var sum in area){Assert.That(sum,Is.EqualTo(BigInteger.One<<192));}
        }
        [Test]
        public void MultipleWavesPreserveCoverageAndAnchorIdentity(){
            var f=new Fixture();var roots=new List<PlanetGpuFrontierNode>();
            for(int face=0;face<6;face++){var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(face));AddDescendants(f,key,3);roots.Add(Fixture.Node(f.ByKey[key]));}
            var table=f.Table();var current=roots.ToArray();int expected=6;
            for(int wave=0;wave<3;wave++){
                var result=PlanetGpuFrontier.Expand(current,Hints(current.Length),table,17,f.Ready.ToArray(),1000,1000,100,6);
                expected*=4;Assert.That(result.CanPublish,Is.True);Assert.That(result.Candidate.Length,Is.EqualTo(expected));Assert.That(result.Requests,Is.Empty);
                AssertCompleteSphere(result.Candidate);
                foreach(var node in result.Candidate){Assert.That(node.Anchor,Is.EqualTo(node.Key.Face));Assert.That(node.Key.Level,Is.EqualTo(wave+1));}
                current=result.Candidate;
            }
        }
        [TestCase(6)] [TestCase(7)] [TestCase(8)] [TestCase(9)] [TestCase(10)] [TestCase(23)] [TestCase(24)]
        public void BudgetAdmitsWholeSiblingSetsInStableInputOrder(int budget){
            var f=new Fixture();var input=new PlanetGpuFrontierNode[6];
            for(int face=0;face<6;face++){var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(face));AddDescendants(f,key,1);input[face]=Fixture.Node(f.ByKey[key]);}
            var result=PlanetGpuFrontier.Expand(input,Hints(6),f.Table(),17,f.Ready.ToArray(),budget,100,100,6);
            int splits=Math.Min(6,(budget-6)/3);Assert.That(result.CanPublish,Is.True);Assert.That(result.AcceptedSplits,Is.EqualTo(splits));
            Assert.That(result.Candidate.Length,Is.EqualTo(6+3*splits));Assert.That(result.Candidate.Length,Is.LessThanOrEqualTo(budget));AssertCompleteSphere(result.Candidate);
            int index=0;for(int face=0;face<6;face++){
                if(face<splits){for(int child=0;child<4;child++){Assert.That(result.Candidate[index++].Key,Is.EqualTo(input[face].Key.Child(child)));}}
                else{Assert.That(result.Candidate[index++].Key,Is.EqualTo(input[face].Key));}
            }
        }
        [Test]
        public void EveryPartialSiblingSetKeepsTheParentAndDoesNotDuplicatePendingRequests(){
            for(int mask=0;mask<16;mask++){
                var f=new Fixture();var input=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(4)));
                for(int c=0;c<4;c++){f.Add(input.Key.Child(c),(mask&(1<<c))!=0);}
                var result=PlanetGpuFrontier.Expand(new[]{input},Hints(1),f.Table(),17,f.Ready.ToArray(),4,4,4,6);
                Assert.That(result.CanPublish,Is.True);Assert.That(result.Candidate.Length,Is.EqualTo(mask==15?4:1));Assert.That(result.RawRequestCount,Is.Zero);
                if(mask!=15){Assert.That(result.Candidate[0].Key,Is.EqualTo(input.Key));}
            }
        }
        [Test]
        public void MissingRequestOverflowIsVisibleWithoutDroppingReadyParents(){
            var f=new Fixture();var input=new PlanetGpuFrontierNode[6];
            for(int face=0;face<6;face++){input[face]=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(face)));}
            var result=PlanetGpuFrontier.Expand(input,Hints(6),f.Table(),17,f.Ready.ToArray(),100,100,2,6);
            Assert.That(result.CanPublish,Is.True);Assert.That(result.Status,Is.EqualTo(PlanetGpuFrontierStatus.RequestOverflow));Assert.That(result.RawRequestCount,Is.EqualTo(6));Assert.That(result.Requests.Length,Is.EqualTo(2));
            AssertCompleteSphere(result.Candidate);
            for(int i=0;i<2;i++){Assert.That(result.Requests[i].Parent,Is.EqualTo(input[i].Key));Assert.That(result.Requests[i].MissingMask,Is.EqualTo(15));Assert.That(result.Requests[i].Epoch,Is.EqualTo(17));}
        }
        [Test]
        public void LockSeamAndMaximumDepthPreventRefinementAndRequests(){
            var f=new Fixture();var input=new PlanetGpuFrontierNode[3];
            for(int face=0;face<3;face++){input[face]=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(face)));}
            var hints=new[]{Split|PlanetGpuSplitHint.Locked,PlanetGpuSplitHint.WantsSplit,PlanetGpuSplitHint.None};
            var result=PlanetGpuFrontier.Expand(input,hints,f.Table(),17,f.Ready.ToArray(),12,12,12,6);
            Assert.That(result.CanPublish,Is.True);Assert.That(result.EligibleSplits,Is.Zero);Assert.That(result.RawRequestCount,Is.Zero);Assert.That(result.Candidate,Is.EqualTo(input));
            result=PlanetGpuFrontier.Expand(input,Hints(3),f.Table(),17,f.Ready.ToArray(),12,12,12,6,0);
            Assert.That(result.Candidate,Is.EqualTo(input));Assert.That(result.RawRequestCount,Is.Zero);
        }
        [Test]
        public void InvalidParentOrCapacityNeverPublishesANewCut(){
            var f=new Fixture();var input=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(0)));var table=f.Table();
            foreach(uint epoch in new[]{0u,18u}){
                var r=PlanetGpuFrontier.Expand(new[]{input},Hints(1),table,epoch,f.Ready.ToArray(),4,4,4,6);
                Assert.That(r.CanPublish,Is.False);Assert.That(r.Status&PlanetGpuFrontierStatus.InvalidParent,Is.Not.Zero);
            }
            var wrong=input;wrong.Generation++;
            Assert.That(PlanetGpuFrontier.Expand(new[]{wrong},Hints(1),table,17,f.Ready.ToArray(),4,4,4,6).CanPublish,Is.False);
            Assert.That(PlanetGpuFrontier.Expand(new[]{input},Hints(1),table,17,new uint[]{0},4,4,4,6).CanPublish,Is.False);
            var tooSmall=PlanetGpuFrontier.Expand(new[]{input},Hints(1),table,17,f.Ready.ToArray(),4,0,4,6);
            Assert.That(tooSmall.CanPublish,Is.False);Assert.That(tooSmall.Status,Is.EqualTo(PlanetGpuFrontierStatus.InvalidCapacity));Assert.That(tooSmall.Candidate,Is.Empty);
        }
        [Test]
        public void InvalidChildIsDiagnosedWhileAReadyParentRemainsPublishable(){
            var f=new Fixture();var parent=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(4)));
            f.Add(parent.Key.Child(0),true,18);f.Add(parent.Key.Child(1));var invalid=f.Add(parent.Key.Child(2));
            // 最後のslotのready配列だけ欠ける。常駐表にはkeyがあるが参照できない。
            var ready=f.Ready.GetRange(0,(int)invalid.Slot).ToArray();
            var r=PlanetGpuFrontier.Expand(new[]{parent},Hints(1),f.Table(),17,ready,4,4,4,6);
            Assert.That(r.CanPublish,Is.True);Assert.That(r.Status,Is.EqualTo(PlanetGpuFrontierStatus.InvalidChild));Assert.That(r.Candidate[0].Key,Is.EqualTo(parent.Key));
            Assert.That(r.Requests[0].MissingMask,Is.EqualTo(9),"stale child 0 and absent child 3; invalid child 2 has separate diagnostic");
        }
        [Test]
        public void GeometryMaximumAndWordBoundariesDoNotAliasKeys(){
            foreach(int level in new[]{31,32,63,64,93}){
                var f=new Fixture();var key=PlanetGpuKey.FromKey(new PlanetCellKey(5,level,PlanetCellCoordinate.Last(level),PlanetCellCoordinate.Last(level)));
                AddDescendants(f,key,1);var input=Fixture.Node(f.ByKey[key]);var r=PlanetGpuFrontier.Expand(new[]{input},Hints(1),f.Table(),17,f.Ready.ToArray(),4,4,0,6);
                Assert.That(r.CanPublish,Is.True);Assert.That(r.Candidate.Length,Is.EqualTo(4));for(int c=0;c<4;c++){Assert.That(r.Candidate[c].Key.ToKey(),Is.EqualTo(key.ToKey().Child(c)));}
                if(level==93){var last=PlanetGpuFrontier.Expand(r.Candidate,Hints(4),f.Table(),17,f.Ready.ToArray(),16,16,4,6);Assert.That(last.Candidate,Is.EqualTo(r.Candidate));Assert.That(last.RawRequestCount,Is.Zero);}
            }
        }
        [Test]
        public void HostRejectsDuplicateAndOverlappingInitialCuts(){
            var f=new Fixture();var root=f.Add(PlanetGpuKey.FromKey(PlanetCellKey.Root(0)));var child=f.Add(root.Key.Child(0));var table=f.Table();
            Assert.Throws<ArgumentException>(()=>PlanetGpuFrontier.Expand(new[]{root,root},Hints(2),table,17,f.Ready.ToArray(),8,8,8,6));
            Assert.Throws<ArgumentException>(()=>PlanetGpuFrontier.Expand(new[]{root,child},Hints(2),table,17,f.Ready.ToArray(),8,8,8,6));
            Assert.That(Marshal.SizeOf<PlanetGpuFrontierNode>(),Is.EqualTo(48));Assert.That(Marshal.SizeOf<PlanetGpuSplitRequest>(),Is.EqualTo(48));
        }
    }
}
