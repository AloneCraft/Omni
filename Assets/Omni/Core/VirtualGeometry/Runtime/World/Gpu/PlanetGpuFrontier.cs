using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VirtualGeometry.World{
    [Flags] public enum PlanetGpuFrontierStatus:uint{
        None=0,InvalidParent=1,InvalidCapacity=2,OutputOverflow=4,RequestOverflow=8,InvalidChild=16,InvalidGeometry=32,InvalidSnapshot=64
    }
    [Flags] public enum PlanetGpuSplitHint:uint{None=0,WantsSplit=1,SeamsAllow=2,Locked=4}
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuFrontierNode{
        public const int Stride=48;
        public PlanetGpuKey Key;
        public uint Slot,Generation,Anchor,Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuSplitRequest{
        public const int Stride=48;
        public PlanetGpuKey Parent;
        public uint MissingMask,Anchor,Epoch,Reserved;
    }
    public sealed class PlanetGpuFrontierResult{
        public readonly PlanetGpuFrontierNode[] Candidate;
        public readonly PlanetGpuSplitRequest[] Requests;
        public readonly PlanetGpuFrontierStatus Status;
        public readonly int EligibleSplits,AcceptedSplits,RawRequestCount;
        public bool CanPublish=>(Status&(PlanetGpuFrontierStatus.InvalidParent|PlanetGpuFrontierStatus.InvalidCapacity|PlanetGpuFrontierStatus.OutputOverflow|PlanetGpuFrontierStatus.InvalidGeometry|PlanetGpuFrontierStatus.InvalidSnapshot))==0;
        internal PlanetGpuFrontierResult(PlanetGpuFrontierNode[] candidate,PlanetGpuSplitRequest[] requests,PlanetGpuFrontierStatus status,int eligible,int accepted,int rawRequests){
            Candidate=candidate;Requests=requests;Status=status;EligibleSplits=eligible;AcceptedSplits=accepted;RawRequestCount=rawRequests;
        }
    }
    /// <summary>分割1回の安定したprefix/scatterのCPU参照。誤差評価・継ぎ目処理・frame controllerは含まない。</summary>
    public static class PlanetGpuFrontier{
        private struct Evaluation{public PlanetGpuFrontierNode[] Children;public uint Requests;}
        public static PlanetGpuFrontierResult Expand(IReadOnlyList<PlanetGpuFrontierNode> input,IReadOnlyList<PlanetGpuSplitHint> hints,
            PlanetGpuResidencyTable table,uint epoch,ReadOnlySpan<uint> ready,int budget,int outputCapacity,int requestCapacity,int anchorCount,int maximumLevel=94){
            if(input==null||hints==null||table==null){throw new ArgumentNullException();}
            if(hints.Count!=input.Count||budget<0||outputCapacity<0||requestCapacity<0||anchorCount<0||maximumLevel<0||maximumLevel>94){throw new ArgumentOutOfRangeException();}
            var status=PlanetGpuFrontierStatus.None;
            int limit=Math.Min(budget,outputCapacity);
            if(input.Count>limit){return Result(Array.Empty<PlanetGpuFrontierNode>(),Array.Empty<PlanetGpuSplitRequest>(),PlanetGpuFrontierStatus.InvalidCapacity,0,0,0);}
            ValidateDisjoint(input); // 初期cutのhost検査。GPUでは分割がこの性質を保存する。
            var evaluations=new Evaluation[input.Count];int eligible=0,rawRequests=0;
            for(int i=0;i<input.Count;i++){
                var node=input[i];var hint=hints[i];
                var parent=table.Lookup(node.Key,epoch,ready,out var entry,out _);
                if(parent!=PlanetGpuResidency.Ready||entry.Slot!=node.Slot||entry.Generation!=node.Generation||node.Reserved!=0||node.Anchor>=(uint)anchorCount||node.Key.Level>94||((uint)hint&~7u)!=0){
                    status|=PlanetGpuFrontierStatus.InvalidParent;continue;
                }
                if((hint&(PlanetGpuSplitHint.WantsSplit|PlanetGpuSplitHint.SeamsAllow))!=(PlanetGpuSplitHint.WantsSplit|PlanetGpuSplitHint.SeamsAllow)||(hint&PlanetGpuSplitHint.Locked)!=0||node.Key.Level>=maximumLevel){continue;}
                var children=new PlanetGpuFrontierNode[4];bool all=true;uint requests=0;
                for(int c=0;c<4;c++){
                    var key=node.Key.Child(c);var state=table.Lookup(key,epoch,ready,out var child,out _);
                    if(state!=PlanetGpuResidency.Ready){all=false;}
                    if(state==PlanetGpuResidency.Absent||state==PlanetGpuResidency.Stale){requests|=1u<<c;}
                    if(state==PlanetGpuResidency.Invalid){status|=PlanetGpuFrontierStatus.InvalidChild;}
                    children[c]=new PlanetGpuFrontierNode{Key=key,Slot=child.Slot,Generation=child.Generation,Anchor=node.Anchor};
                }
                evaluations[i]=new Evaluation{Children=all?children:null,Requests=requests};
                if(all){eligible++;}if(requests!=0){rawRequests++;}
            }
            int accepted=Math.Min(eligible,(limit-input.Count)/3),count=input.Count+3*accepted;
            var candidate=new PlanetGpuFrontierNode[count];var packets=new PlanetGpuSplitRequest[Math.Min(rawRequests,requestCapacity)];
            int splitPrefix=0,write=0,requestPrefix=0;
            for(int i=0;i<input.Count;i++){
                var e=evaluations[i];bool split=e.Children!=null&&splitPrefix<accepted;
                if(e.Children!=null){splitPrefix++;}
                if(split){for(int c=0;c<4;c++){candidate[write++]=e.Children[c];}}
                else{candidate[write++]=input[i];}
                if(e.Requests!=0){
                    if(requestPrefix<packets.Length){packets[requestPrefix]=new PlanetGpuSplitRequest{Parent=input[i].Key,MissingMask=e.Requests,Anchor=input[i].Anchor,Epoch=epoch};}
                    requestPrefix++;
                }
            }
            if(rawRequests>requestCapacity){status|=PlanetGpuFrontierStatus.RequestOverflow;}
            if(write!=count){status|=PlanetGpuFrontierStatus.OutputOverflow;}
            return Result(candidate,packets,status,eligible,accepted,rawRequests);
        }
        private static PlanetGpuFrontierResult Result(PlanetGpuFrontierNode[] candidate,PlanetGpuSplitRequest[] requests,PlanetGpuFrontierStatus status,int eligible,int accepted,int raw)=>
            new PlanetGpuFrontierResult(candidate,requests,status,eligible,accepted,raw);
        private static void ValidateDisjoint(IReadOnlyList<PlanetGpuFrontierNode> input){
            var keys=new HashSet<PlanetGpuKey>();
            for(int i=0;i<input.Count;i++){
                if(!input[i].Key.IsCanonical){continue;} // InvalidParentで公開を拒否する。
                if(!keys.Add(input[i].Key)){throw new ArgumentException("Duplicate cut key.",nameof(input));}
            }
            for(int i=0;i<input.Count;i++){
                var key=input[i].Key;if(!key.IsCanonical){continue;}
                while(key.Level>0){key=key.Parent();if(keys.Contains(key)){throw new ArgumentException("Overlapping ancestor and descendant.",nameof(input));}}
            }
        }
    }
}
