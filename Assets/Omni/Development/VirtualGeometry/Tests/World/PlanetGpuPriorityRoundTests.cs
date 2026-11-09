using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>実mirrorの誤差判定から予算内の交換/要求まで、末尾の高誤差が優先されることを確認する。</summary>
    public sealed class PlanetGpuPriorityRoundTests{
        [UnityTest] public IEnumerator HighestErrorsTakeSplitBudgetAcrossWorkgroups(){yield return Run(2,true);yield return Run(257,true);}
        [UnityTest] public IEnumerator HighestErrorsTakeRequestCapacityAcrossWorkgroups(){yield return Run(2,false);yield return Run(257,false);}
        private static IEnumerator Run(int count,bool childrenReady){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU priority integration unavailable");}
            var selector=new PlanetCellSelector(128,0,8,14,2){TargetPixels=1,ErrorMetric=PlanetErrorMetric.QuadSize};
            LogicalVector3.TryFromFloat3(new float3(0,0,129),out var camera);
            var view=new PlanetSelectionView(in camera,selector.LogicalRadius,Matrix4x4.identity,Vector3.zero,1,null,1000,.01f,false,false,null);
            var nodes=new PlanetGpuFrontierNode[count];var samples=new PlanetGpuSelectionSample[count];
            int splitCapacity=count==2?1:17,requestCapacity=count==2?1:11;
            using(var mirror=new PlanetGpuResidencyMirror(count*5,73)){
                int slot=0;
                for(int i=0;i<count;i++){
                    var key=PlanetGpuKey.FromKey(new PlanetCellKey(0,10,new PlanetCellCoordinate((ulong)i,0),PlanetCellCoordinate.Zero));
                    nodes[i]=new PlanetGpuFrontierNode{Key=key,Slot=(uint)slot,Generation=(uint)slot+1};mirror.Update(slot,key,(uint)slot+1,true);slot++;
                    if(childrenReady){for(int c=0;c<4;c++){mirror.Update(slot,key.Child(c),(uint)slot+1,true);slot++;}}
                    samples[i]=new PlanetGpuSelectionSample{CenterRadius=new Vector4(0,0,10,0),UpQuad=new Vector4(0,0,1,(i+1)*.01f),Control=new uint4(2,0,(uint)i,0)};
                }
                var input=new PlanetGpuSelectionRoundInput(nodes,samples,new PlanetGpuSelectionView(selector,in view),count+3*splitCapacity,count*4,requestCapacity,1,14);
                PlanetGpuSelectionRound result=null;string error=null;bool done=false;
                Assert.That(mirror.TryRefine(input,(round,message)=>{result=round;error=message;done=true;},out string reason),Is.True,reason);
                double deadline=EditorApplication.timeSinceStartup+15;while(!done&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(done,Is.True,"GPU priority round timeout");Assert.That(error,Is.Null);Assert.That(result.CanPublish,Is.True,result.RejectionReason);
                if(childrenReady){
                    Assert.That(result.Frontier.AcceptedSplits,Is.EqualTo(splitCapacity));
                    var keys=new HashSet<PlanetGpuKey>();foreach(var node in result.Frontier.Candidate){keys.Add(node.Key);}
                    for(int i=0;i<count;i++){bool split=i>=count-splitCapacity;Assert.That(keys.Contains(nodes[i].Key.Child(0)),Is.EqualTo(split));Assert.That(keys.Contains(nodes[i].Key),Is.EqualTo(!split));}
                }else{
                    Assert.That(result.Frontier.RawRequestCount,Is.EqualTo(count-1));Assert.That(result.Frontier.Requests.Length,Is.EqualTo(Math.Min(requestCapacity,count-1)));
                    foreach(var request in result.Frontier.Requests){Assert.That(request.Parent.ToKey().X.Low,Is.GreaterThanOrEqualTo((ulong)(count-result.Frontier.Requests.Length)));}
                    Assert.That(result.Frontier.Candidate.Length,Is.EqualTo(count));
                }
            }
        }
    }
}
