using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    // 将来のUnity実行用。オフラインではコンパイルのみ。Editor外テストの成功件数へ含めない。
    public sealed class PlanetGpuFrontierGpuTests{
        [TestCase(6,24,6)]
        [TestCase(257,500,257)]
        [TestCase(1025,4099,1025)]
        [TestCase(257,257,2)]
        public void PrefixScatterMatchesCpuAcrossBlocksAndDoesNotOverwriteCanaries(int count,int budget,int requestCapacity){
            var entries=new List<PlanetGpuResidentEntry>();var ready=new List<uint>();var input=new PlanetGpuFrontierNode[count];var hints=new PlanetGpuSplitHint[count];
            for(int i=0;i<count;i++){
                var key=PlanetGpuKey.FromKey(new PlanetCellKey(i%6,10,new PlanetCellCoordinate((ulong)(i/6),0),PlanetCellCoordinate.Zero));
                var parent=Add(entries,ready,key,true);input[i]=new PlanetGpuFrontierNode{Key=key,Slot=parent.Slot,Generation=parent.Generation,Anchor=(uint)(i%6)};
                hints[i]=PlanetGpuSplitHint.WantsSplit|PlanetGpuSplitHint.SeamsAllow;
                if(i%7==0){hints[i]|=PlanetGpuSplitHint.Locked;}
                else if(i%11==0){hints[i]=PlanetGpuSplitHint.WantsSplit;}
                if(i%5!=0){for(int c=0;c<4;c++){Add(entries,ready,key.Child(c),i%3!=0||c!=2);}}
            }
            int capacity=2;while(capacity<=entries.Count*2){capacity*=2;}
            Run(input,hints,new PlanetGpuResidencyTable(entries,capacity),ready.ToArray(),budget,budget,requestCapacity,17);
        }
        [Test]
        public void StalePoolEpochRejectsTheCandidateAndDispatchCountIsZero(){
            var entries=new List<PlanetGpuResidentEntry>();var ready=new List<uint>();var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(0));var parent=Add(entries,ready,key,true);
            Run(new[]{new PlanetGpuFrontierNode{Key=key,Slot=parent.Slot,Generation=parent.Generation}},new[]{PlanetGpuSplitHint.WantsSplit|PlanetGpuSplitHint.SeamsAllow},new PlanetGpuResidencyTable(entries,4),ready.ToArray(),4,4,1,18);
        }
        [Test]
        public void InputLargerThanOutputCapacityDoesNotWriteAnyCandidate(){
            var entries=new List<PlanetGpuResidentEntry>();var ready=new List<uint>();var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(0));var parent=Add(entries,ready,key,true);
            Run(new[]{new PlanetGpuFrontierNode{Key=key,Slot=parent.Slot,Generation=parent.Generation}},new[]{PlanetGpuSplitHint.None},new PlanetGpuResidencyTable(entries,4),ready.ToArray(),4,0,1,17);
        }
        private static PlanetGpuResidentEntry Add(List<PlanetGpuResidentEntry> entries,List<uint> ready,PlanetGpuKey key,bool done){
            var e=new PlanetGpuResidentEntry{Key=key,Slot=(uint)entries.Count,Generation=(uint)entries.Count+11,Epoch=17,Occupied=1};entries.Add(e);ready.Add(done?e.Generation:0);return e;
        }
        private static void Run(PlanetGpuFrontierNode[] input,PlanetGpuSplitHint[] hints,PlanetGpuResidencyTable table,uint[] ready,int budget,int capacity,int requestCapacity,uint epoch){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; frontier GPU unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Resources/VirtualGeometryCompute/VirtualGeometryTerrainSelect.compute");Assert.That(shader,Is.Not.Null);
            var expected=PlanetGpuFrontier.Expand(input,hints,table,epoch,ready,budget,capacity,requestCapacity,6);
            var buffers=new Dictionary<string,GraphicsBuffer>();
            try{
                void Buffer(string name,int count,int stride){buffers.Add(name,new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,count),stride));}
                Buffer("_PlanetResidentTable",table.Entries.Length,48);Buffer("_PlanetReadyGenerations",ready.Length,4);
                Buffer("_PlanetInputCut",input.Length,48);Buffer("_PlanetSplitHints",input.Length,4);Buffer("_PlanetEvaluations",input.Length,48);
                Buffer("_PlanetLocalPrefixes",input.Length,8);Buffer("_PlanetBlockSums",(input.Length+255)/256,8);Buffer("_PlanetBlockOffsets",(input.Length+255)/256,8);
                Buffer("_PlanetOutputCut",capacity+2,48);Buffer("_PlanetRequests",requestCapacity+2,48);Buffer("_PlanetSelectionState",8,4);
                buffers["_PlanetResidentTable"].SetData(table.Entries.ToArray());buffers["_PlanetReadyGenerations"].SetData(ready);
                buffers["_PlanetInputCut"].SetData(input);var hintWords=new uint[hints.Length];for(int i=0;i<hints.Length;i++){hintWords[i]=(uint)hints[i];}buffers["_PlanetSplitHints"].SetData(hintWords);
                var canaryNodes=new PlanetGpuFrontierNode[capacity+2];for(int i=0;i<canaryNodes.Length;i++){canaryNodes[i].Reserved=0xdeadbeef;}
                var canaryRequests=new PlanetGpuSplitRequest[requestCapacity+2];for(int i=0;i<canaryRequests.Length;i++){canaryRequests[i].Reserved=0xfacefeed;}
                buffers["_PlanetOutputCut"].SetData(canaryNodes);buffers["_PlanetRequests"].SetData(canaryRequests);
                shader.SetInt("_PlanetTableCapacity",table.Entries.Length);shader.SetInt("_PlanetMaximumProbe",table.MaximumProbeLength);shader.SetInt("_PlanetReadyCapacity",ready.Length);shader.SetInt("_PlanetPoolEpoch",(int)epoch);
                shader.SetInt("_PlanetInputCount",input.Length);shader.SetInt("_PlanetOutputCapacity",capacity);shader.SetInt("_PlanetLeafBudget",budget);shader.SetInt("_PlanetRequestCapacity",requestCapacity);shader.SetInt("_PlanetAnchorCount",6);shader.SetInt("_PlanetMaximumLevel",94);
                void Dispatch(string name,int groups,params string[] names){int kernel=shader.FindKernel(name);foreach(string resource in names){shader.SetBuffer(kernel,resource,buffers[resource]);}shader.Dispatch(kernel,Math.Max(1,groups),1,1);}
                Dispatch("Reset",1,"_PlanetSelectionState");
                Dispatch("Evaluate",(input.Length+63)/64,"_PlanetResidentTable","_PlanetReadyGenerations","_PlanetInputCut","_PlanetSplitHints","_PlanetEvaluations","_PlanetSelectionState");
                Dispatch("LocalScan",(input.Length+255)/256,"_PlanetEvaluations","_PlanetLocalPrefixes","_PlanetBlockSums");
                Dispatch("BlockScan",1,"_PlanetBlockSums","_PlanetBlockOffsets","_PlanetSelectionState");
                Dispatch("Scatter",(input.Length+63)/64,"_PlanetInputCut","_PlanetEvaluations","_PlanetLocalPrefixes","_PlanetBlockOffsets","_PlanetOutputCut","_PlanetRequests","_PlanetSelectionState");
                Dispatch("Finalize",1,"_PlanetSelectionState");
                var state=new uint[8];buffers["_PlanetSelectionState"].GetData(state);buffers["_PlanetOutputCut"].GetData(canaryNodes);buffers["_PlanetRequests"].GetData(canaryRequests);
                Assert.That(state[0],Is.EqualTo((uint)expected.Status));Assert.That(state[1],Is.EqualTo(expected.EligibleSplits));Assert.That(state[2],Is.EqualTo(expected.AcceptedSplits));Assert.That(state[3],Is.EqualTo(expected.RawRequestCount));Assert.That(state[4],Is.EqualTo(expected.Requests.Length));Assert.That(state[5],Is.EqualTo(expected.Candidate.Length));Assert.That(state[6],Is.EqualTo(expected.CanPublish?1:0));Assert.That(state[7],Is.EqualTo(expected.CanPublish?(expected.Candidate.Length+63)/64:0));
                for(int i=0;i<expected.Candidate.Length;i++){Assert.That(canaryNodes[i],Is.EqualTo(expected.Candidate[i]),"candidate "+i);}
                for(int i=expected.Candidate.Length;i<canaryNodes.Length;i++){Assert.That(canaryNodes[i].Reserved,Is.EqualTo(0xdeadbeefu),"candidate canary "+i);}
                for(int i=0;i<expected.Requests.Length;i++){Assert.That(canaryRequests[i],Is.EqualTo(expected.Requests[i]),"request "+i);}
                for(int i=expected.Requests.Length;i<canaryRequests.Length;i++){Assert.That(canaryRequests[i].Reserved,Is.EqualTo(0xfacefeedu),"request canary "+i);}
            }finally{foreach(var buffer in buffers.Values){buffer.Dispose();}}
        }
    }
}
