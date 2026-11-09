using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>完了通知から観測できるready・再試行・隔離・CPU昇格の契約。GPU fenceの実行試験とは別。</summary>
    public sealed class PlanetGpuGenerationLeasesTests{
        private static PlanetGpuGenerationResult Success(in PlanetGpuGenerationLease lease)=>new PlanetGpuGenerationResult{
            Identity=new uint4((uint)lease.Slot,(uint)lease.Version,0,lease.PoolEpoch),Bounds=new Vector4(1,2,3,4),HeightRange=new Vector4(-1,2,lease.Serial&65535u,lease.Serial>>16)};
        [Test]
        public void OnlyOneWriterCanOwnANonReadyNonContactSlot(){
            var leases=new PlanetGpuGenerationLeases(4,9);
            Assert.That(leases.TryBegin(1,7,true,false,out _),Is.False);Assert.That(leases.TryBegin(1,7,false,true,out _),Is.False);
            Assert.That(leases.TryBegin(1,7,false,false,out var first),Is.True);Assert.That(leases.TryBegin(1,7,false,false,out _),Is.False);
            var result=Success(in first);Assert.That(leases.CompleteAfterFence(in first,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.PublishReady));
            Assert.That(leases.InFlightCount,Is.Zero);Assert.That(leases.CompleteAfterFence(in first,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Ignored));
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void InvalidGpuResultReturnsTheCurrentRequestToRetry(int kind){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var first);var result=Success(in first);
            if(kind==0){result.Identity.x=0;}else if(kind==1){result.Identity.y=8;}else if(kind==2){result.Identity.w=10;}else{result.Identity.z=2;}
            Assert.That(leases.CompleteAfterFence(in first,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Retry));Assert.That(leases.InFlightCount,Is.Zero);
            Assert.That(leases.TryBegin(1,7,false,false,out var retry),Is.True);
            Assert.That(leases.CompleteAfterFence(in first,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Ignored));Assert.That(leases.InFlightCount,Is.EqualTo(1));
            result=Success(in retry);Assert.That(leases.CompleteAfterFence(in retry,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.PublishReady));
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void StatusZeroDoesNotPublishInvalidBoundsOrHeightRange(int kind){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var lease);var result=Success(in lease);
            if(kind==0){result.Bounds.x=float.NaN;}else if(kind==1){result.Bounds.w=-1;}else if(kind==2){result.HeightRange.y=float.PositiveInfinity;}else{result.HeightRange.x=3;}
            Assert.That(leases.CompleteAfterFence(in lease,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Retry));
        }
        [TestCase(true)] [TestCase(false)]
        public void ChangedAllocationOrPoolCannotPublishIntoTheNewOwner(bool pool){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var lease);var result=Success(in lease);
            Assert.That(leases.CompleteAfterFence(in lease,in result,pool?7:8,pool?10u:9u,false),Is.EqualTo(PlanetGpuGenerationCompletion.Stale));Assert.That(leases.InFlightCount,Is.Zero);
        }
        [Test]
        public void CancelledSlotRemainsQuarantinedUntilItsFenceCompletes(){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var lease);var result=Success(in lease);
            Assert.That(leases.Cancel(1),Is.True);Assert.That(leases.IsInFlight(1),Is.True);Assert.That(leases.TryBegin(1,8,false,false,out _),Is.False);
            Assert.That(leases.CompleteAfterFence(in lease,in result,8,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Released));Assert.That(leases.TryBegin(1,8,false,false,out _),Is.True);
        }
        [TestCase(true)] [TestCase(false)]
        public void ContactArrivalRequiresCpuPromotionEvenForSuccessfulGpuData(bool latched){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var lease);var result=Success(in lease);
            if(latched){Assert.That(leases.RequireCpu(1),Is.True);}
            Assert.That(leases.CompleteAfterFence(in lease,in result,7,9,!latched),Is.EqualTo(PlanetGpuGenerationCompletion.PromoteCpu));
        }
        [Test]
        public void RetirementKeepsBuffersAliveUntilAllWritersFinishInAnyOrder(){
            var leases=new PlanetGpuGenerationLeases(3,9);var tickets=new PlanetGpuGenerationLease[3];
            for(int i=0;i<3;i++){Assert.That(leases.TryBegin(i,7+i,false,false,out tickets[i]),Is.True);}
            leases.Retire();Assert.That(leases.CanDisposeRetiredBuffers,Is.False);Assert.That(leases.TryBegin(0,12,false,false,out _),Is.False);
            foreach(int i in new[]{2,0,1}){var t=tickets[i];var result=Success(in t);Assert.That(leases.CompleteAfterFence(in t,in result,t.Version,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Released));}
            Assert.That(leases.CanDisposeRetiredBuffers,Is.True);Assert.That(leases.InFlightCount,Is.Zero);
        }
        [Test]
        public void ReadbackFailureRetainsCurrentWorkButCannotReviveAnAbandonedRequest(){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var first);
            Assert.That(leases.FailedAfterFence(in first,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Retry));
            leases.TryBegin(1,7,false,false,out var second);leases.Cancel(1);
            Assert.That(leases.FailedAfterFence(in second,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Released));
            Assert.That(leases.FailedAfterFence(in first,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Ignored));
        }
        [Test]
        public void InvalidInputsNeverAcquireAWriter(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetGpuGenerationLeases(0,1));Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetGpuGenerationLeases(2,0));
            var leases=new PlanetGpuGenerationLeases(2,9);Assert.That(leases.TryBegin(-1,1,false,false,out _),Is.False);Assert.That(leases.TryBegin(2,1,false,false,out _),Is.False);Assert.That(leases.TryBegin(1,0,false,false,out _),Is.False);Assert.That(leases.InFlightCount,Is.Zero);
        }
        [Test]
        public void RetiredResourceCallbackRunsOnceAfterTheLastFence(){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var lease);int releases=0;
            leases.Retire(()=>releases++);Assert.That(releases,Is.Zero);var result=Success(in lease);
            leases.CompleteAfterFence(in lease,in result,7,9,false);Assert.That(releases,Is.EqualTo(1));
            leases.CompleteAfterFence(in lease,in result,7,9,false);Assert.That(releases,Is.EqualTo(1));
        }
        [Test]
        public void EmptyPoolRetirementDoesNotWaitForANonexistentCallback(){
            var leases=new PlanetGpuGenerationLeases(2,9);int releases=0;leases.Retire(()=>releases++);Assert.That(releases,Is.EqualTo(1));
        }
        [Test]
        public void OldResultContentsCannotCompleteANewDispatchWithTheSameAllocation(){
            var leases=new PlanetGpuGenerationLeases(2,9);leases.TryBegin(1,7,false,false,out var first);var old=Success(in first);
            Assert.That(leases.FailedAfterFence(in first,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Retry));
            leases.TryBegin(1,7,false,false,out var retry);
            Assert.That(leases.CompleteAfterFence(in retry,in old,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Retry));
        }
        [Test]
        public void DispatchSerialDoesNotWrapIntoAnOldIdentity(){
            var leases=new PlanetGpuGenerationLeases(2,9);
            typeof(PlanetGpuGenerationLeases).GetField("nextSerial",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(leases,uint.MaxValue-1);
            Assert.That(leases.TryBegin(1,7,false,false,out var last),Is.True);var result=Success(in last);Assert.That(leases.CompleteAfterFence(in last,in result,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.PublishReady));
            Assert.That(leases.TryBegin(1,8,false,false,out _),Is.False);Assert.That(leases.CanStartGeneration,Is.False);
        }
    }
}
