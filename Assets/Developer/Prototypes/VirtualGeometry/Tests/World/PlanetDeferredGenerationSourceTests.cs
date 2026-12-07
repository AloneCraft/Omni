using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>実GraphicsBufferを使う生成入口の制御試験。完了通知はCPUが制御し、GPU fence実行とは区別する。</summary>
    public sealed class PlanetDeferredGenerationSourceTests{
        public sealed class ControlledSource:VirtualGeometryClusterSource{
            private struct Pending{public PlanetGpuGenerationLeases Owner;public PlanetGpuGenerationLease Lease;}
            private readonly List<Pending> jobs=new List<Pending>();
            public bool Deferred=true,CpuProtected,ThrowOnce,SkipWrite;
            public int CompletionOnPoll=-1;
            public int Publications;
            public int GenerationCalls;
            public int VersionOverride;
            protected override int GenerationVersion(int slot)=>VersionOverride>0?VersionOverride:base.GenerationVersion(slot);
            protected override VirtualGeometryGridLayout CreateLayout()=>new VirtualGeometryGridLayout(8,8);
            protected override bool RequiresCpuGeneration(int slot)=>CpuProtected;
            protected override void PollDeferredGenerationCompletions(){if(CompletionOnPoll>=0){int index=CompletionOnPoll;CompletionOnPoll=-1;Complete(index);}}
            protected override void GenerateSlots(IReadOnlyList<int> slots){
                GenerationCalls++;
                if(ThrowOnce){ThrowOnce=false;throw new InvalidOperationException("controlled generation failure");}
                foreach(int slot in slots){
                    if(SkipWrite){continue;}
                    if(Deferred&&!CpuProtected&&!CpuPromotionRequired(slot)){
                        Assert.That(TryBeginDeferredGeneration(slot,out var lease),Is.True);jobs.Add(new Pending{Owner=DeferredGenerationLeases,Lease=lease});
                    }else{StoreSlot(slot,new VirtualGeometryPackedVertex[Layout.SlotVertexCount]);}
                }
            }
            protected override void OnDeferredSlotReady(int slot,in PlanetGpuGenerationResult result){Publications++;}
            public int AllocateAndRequest(){Assert.That(TryAllocateSlot(out int slot),Is.True);RequestGeneration(slot);return slot;}
            public bool Allocate(out int slot)=>TryAllocateSlot(out slot);
            public void Release(int slot)=>ReleaseSlot(slot);
            public void Regenerate(int slot)=>RequestRegeneration(slot);
            public void PromoteCpu(int slot)=>RequestCpuGeneration(slot);
            public bool Ready(int slot)=>IsReady(slot);
            public int QueueOnly=>PendingGeneration-(DeferredGenerationLeases?.InFlightCount??0);
            public void Tick()=>typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(this,new object[]{default(ScriptableRenderContext),new List<Camera>()});
            // 制御試験の1ステップとして同期実行する。実frame時間やGPU fenceの測定には使わない。
            public void TickFreshForControlTest(){typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(this,-1);Tick();}
            public void Complete(int index){
                var job=jobs[index];var lease=job.Lease;
                var result=new PlanetGpuGenerationResult{Identity=new uint4((uint)lease.Slot,(uint)lease.Version,0,lease.PoolEpoch),Bounds=new Vector4(0,0,0,1),HeightRange=new Vector4(0,0,lease.Serial&65535u,lease.Serial>>16)};
                CompleteDeferredGeneration(job.Owner,in lease,in result);
            }
            public void CompleteAll(){for(int i=0;i<jobs.Count;i++){Complete(i);}}
            public void Recreate(){OnDisable();OnEnable();}
        }
        private static ControlledSource Create(out GameObject go){
            go=new GameObject("Controlled deferred VG source");go.SetActive(false);var source=go.AddComponent<ControlledSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,2);go.SetActive(true);return source;
        }
        [UnityTest]
        public IEnumerator DeferredSlotsStayUnreadyAndCanCompleteWithAnEmptyRequestQueue(){
            var source=Create(out var go);
            try{
                int slot=source.AllocateAndRequest();source.Tick();Assert.That(source.QueueOnly,Is.Zero);Assert.That(source.PendingGeneration,Is.EqualTo(1));Assert.That(source.Ready(slot),Is.False);
                source.CompletionOnPoll=0;yield return null;source.TickFreshForControlTest();Assert.That(source.PendingGeneration,Is.Zero);Assert.That(source.Ready(slot),Is.True);Assert.That(source.Publications,Is.EqualTo(1));
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator ReleasedSlotsAreNotReusedUntilTheirWriterCompletes(){
            var source=Create(out var go);
            try{
                int first=source.AllocateAndRequest();source.Tick();source.Release(first);Assert.That(source.Allocate(out int second),Is.True);Assert.That(second,Is.Not.EqualTo(first));Assert.That(source.Allocate(out _),Is.False);
                yield return null;source.Complete(0);Assert.That(source.Allocate(out int reused),Is.True);Assert.That(reused,Is.EqualTo(first));Assert.That(source.Ready(reused),Is.False);
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator OldPoolCompletionCannotPublishIntoANewPool(){
            var source=Create(out var go);
            try{
                int first=source.AllocateAndRequest();source.Tick();source.Recreate();int replacement=source.AllocateAndRequest();Assert.That(replacement,Is.EqualTo(first));
                yield return null;source.Complete(0);Assert.That(source.Ready(replacement),Is.False);Assert.That(source.Publications,Is.Zero);
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator GenerationExceptionDoesNotLoseTheRequest(){
            var source=Create(out var go);source.Deferred=false;
            try{
                int slot=source.AllocateAndRequest();source.ThrowOnce=true;LogAssert.Expect(LogType.Exception,new Regex("InvalidOperationException: controlled generation failure"));source.Tick();Assert.That(source.PendingGeneration,Is.EqualTo(1));Assert.That(source.Ready(slot),Is.False);
                yield return null;source.TickFreshForControlTest();Assert.That(source.Ready(slot),Is.True);Assert.That(source.PendingGeneration,Is.Zero);
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator ContactDuringGpuGenerationPublishesOnlyAfterCpuPromotion(){
            var source=Create(out var go);
            try{
                int slot=source.AllocateAndRequest();source.Tick();source.CpuProtected=true;source.Complete(0);Assert.That(source.Ready(slot),Is.False);Assert.That(source.PendingGeneration,Is.EqualTo(1));Assert.That(source.Publications,Is.Zero);
                source.CpuProtected=false;yield return null;source.TickFreshForControlTest();Assert.That(source.Ready(slot),Is.True);Assert.That(source.Publications,Is.Zero);
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]
        public void FailedCpuRegenerationKeepsThePreviouslyReadySurface(){
            var source=Create(out var go);source.Deferred=false;
            try{
                int slot=source.AllocateAndRequest();source.Tick();Assert.That(source.Ready(slot),Is.True);
                source.Regenerate(slot);source.ThrowOnce=true;LogAssert.Expect(LogType.Exception,new Regex("InvalidOperationException: controlled generation failure"));
                source.TickFreshForControlTest();Assert.That(source.Ready(slot),Is.True);Assert.That(source.PendingGeneration,Is.EqualTo(1));
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]
        public void ReturningWithoutUploadOrDispatchCannotPublishAnUninitializedSlot(){
            var source=Create(out var go);source.SkipWrite=true;
            try{
                int slot=source.AllocateAndRequest();LogAssert.Expect(LogType.Error,"generation returned without a CPU upload or GPU lease");source.Tick();
                Assert.That(source.Ready(slot),Is.False);Assert.That(source.PendingGeneration,Is.EqualTo(1));
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator APreviouslyReadyGpuSlotMustBePromotedBeforeItIsCpuReady(){
            var source=Create(out var go);
            try{
                int slot=source.AllocateAndRequest();source.Tick();source.Complete(0);Assert.That(source.Ready(slot),Is.True);Assert.That(source.Publications,Is.EqualTo(1));
                source.PromoteCpu(slot);Assert.That(source.Ready(slot),Is.False);Assert.That(source.PendingGeneration,Is.EqualTo(1));
                yield return null;source.TickFreshForControlTest();Assert.That(source.Ready(slot),Is.True);Assert.That(source.Publications,Is.EqualTo(1));
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]
        public void MultipleRenderContextsInOneFrameDoNotGenerateTwice(){
            var source=Create(out var go);
            try{
                source.AllocateAndRequest();source.Tick();source.AllocateAndRequest();source.Tick();
                Assert.That(source.GenerationCalls,Is.EqualTo(1));Assert.That(source.QueueOnly,Is.EqualTo(1));
                source.TickFreshForControlTest();Assert.That(source.GenerationCalls,Is.EqualTo(2));Assert.That(source.QueueOnly,Is.Zero);
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator InputVersionChangeDuringGenerationRequeuesTheCurrentAllocation(){
            var source=Create(out var go);source.VersionOverride=1;
            try{
                int slot=source.AllocateAndRequest();source.Tick();source.VersionOverride=2;
                source.Complete(0);Assert.That(source.Ready(slot),Is.False);Assert.That(source.PendingGeneration,Is.EqualTo(1));Assert.That(source.Publications,Is.Zero);
                yield return null;source.TickFreshForControlTest();source.Complete(1);
                Assert.That(source.Ready(slot),Is.True);Assert.That(source.PendingGeneration,Is.Zero);Assert.That(source.Publications,Is.EqualTo(1));
            }finally{source.CompleteAll();UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
