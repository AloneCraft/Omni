using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni.Streaming;
using UnityEngine;

namespace Omni.StreamingInspector.Tests{
    /// <summary>試験台の組み立て(メモリの合成 pack、ディスクキャッシュなし)を、host を手で進めて確かめる。Play なしで動く。</summary>
    public sealed class InspectorSetupTests{
        private GameObject root;
        private InspectorSetup setup;

        [SetUp]
        public void SetUp(){
            this.root=new GameObject("InspectorSetupTests");
            this.root.SetActive(false);
            this.setup=this.root.AddComponent<InspectorSetup>();
            typeof(InspectorSetup).GetField("useDiskCache",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(this.setup,false);
            typeof(InspectorSetup).GetField("maximumLevel",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(this.setup,5);
            this.setup.Initialize();
            // 失敗の再試行を待たずに進める(時計は実時間)。
            this.setup.Options.RetryInitialSeconds=0;
        }

        [TearDown]
        public void TearDown(){
            UnityEngine.Object.DestroyImmediate(this.root);
        }

        private void Settle(int maximumTicks=5000){
            for(int i=0;i<maximumTicks;i++){
                this.setup.Host.Tick(FrameBudget.Unlimited);
                StreamingStats stats=this.setup.Host.GetStats();
                if(i>5&&stats.Pending==0&&stats.InFlightRequests==0&&stats.Failed==0){return;}
            }
            Assert.Fail("the host did not settle: "+this.setup.Host.GetStats().Pending+" pending");
        }

        private void SettleIgnoringFailures(int maximumTicks=5000){
            for(int i=0;i<maximumTicks;i++){
                this.setup.Host.Tick(FrameBudget.Unlimited);
                StreamingStats stats=this.setup.Host.GetStats();
                if(i>5&&stats.Pending==0&&stats.InFlightRequests==0){return;}
            }
            Assert.Fail("the host did not settle");
        }

        private static List<StreamKey> Keys(uint layer,int maximumLevel){
            var keys=new List<StreamKey>();
            for(int level=0;level<=maximumLevel;level++){
                for(uint y=0;y<(1u<<level);y++){for(uint x=0;x<(1u<<level);x++){keys.Add(new StreamKey(layer,SyntheticWorld.Face,level,x,y));}}
            }
            return keys;
        }

        private static void Want(IInterestWriter writer,IEnumerable<StreamKey> keys){
            writer.Begin();
            foreach(StreamKey key in keys){writer.Want(key,1f);}
            writer.End();
        }

        [Test]
        public void TheSyntheticWorldIsServedAndTheHolesAreAbsent(){
            Assert.IsTrue(this.setup.Initialized);
            IInterestWriter writer=this.setup.Host.CreateInterest();
            List<StreamKey> keys=Keys(SyntheticWorld.NormalLayer,4);
            Want(writer,keys);
            this.Settle();
            int resident=0,absent=0;
            foreach(StreamKey key in keys){
                PayloadState state=this.setup.Host.GetState(key);
                if(this.setup.World.IsHole(key.Level,key.X,key.Y)){Assert.AreEqual(PayloadState.Absent,state,"hole "+key);absent++;}
                else{Assert.AreEqual(PayloadState.Resident,state,"tile "+key);resident++;}
            }
            Assert.Greater(absent,0);
            Assert.AreEqual(resident,this.setup.Decoder.LiveCount,"every resident tile holds exactly one live payload");
            Assert.AreEqual(0,this.setup.Decoder.RejectedCount);
            Assert.AreEqual(0,this.setup.Host.GetStats().Failed);
        }

        [Test]
        public void ALayerWithoutACatalogIsUnavailableNotAbsent(){
            IInterestWriter writer=this.setup.Host.CreateInterest();
            Want(writer,Keys(SyntheticWorld.UnregisteredLayer,2));
            for(int i=0;i<20;i++){this.setup.Host.Tick(FrameBudget.Unlimited);}
            StreamingStats stats=this.setup.Host.GetStats();
            Assert.AreEqual(1+4+16,stats.Unavailable);
            Assert.AreEqual(0,stats.Absent);
        }

        [Test]
        public void DamagedDownloadsAreCaughtByTheContentIdCheckAndFetchedAgain(){
            IInterestWriter writer=this.setup.Host.CreateInterest();
            List<StreamKey> keys=Keys(SyntheticWorld.NormalLayer,3);
            this.setup.CorruptNext(3);
            Want(writer,keys);
            this.Settle();
            StreamingStats stats=this.setup.Host.GetStats();
            Assert.AreEqual(this.setup.ContentFaults.Injected,stats.IntegrityFailures,"every damaged download was caught");
            Assert.GreaterOrEqual(this.setup.ContentFaults.Injected,1);
            Assert.AreEqual(0,stats.Failed,"the tiles were fetched again");
            Assert.AreEqual(0,this.setup.Decoder.RejectedCount,"the decoder never saw damaged content");
        }

        [Test]
        public void WithoutVerificationDamagedContentReachesTheDecoderAndTheTileFails(){
            this.setup.SetVerifyIntegrity(false);
            IInterestWriter writer=this.setup.Host.CreateInterest();
            this.setup.CorruptNext(1);
            Want(writer,Keys(SyntheticWorld.NormalLayer,3));
            this.SettleIgnoringFailures();
            Assert.AreEqual(1,this.setup.Decoder.RejectedCount,"the decoder is the last line of defence");
            Assert.AreEqual(1,this.setup.Host.GetStats().Failed,"that tile failed (decoding is not retried)");
            Assert.AreEqual(0,this.setup.Host.GetStats().IntegrityFailures);
        }

        [Test]
        public void UpdatingTheDataSwitchesEveryTileToVersionTwo(){
            IInterestWriter writer=this.setup.Host.CreateInterest();
            List<StreamKey> keys=Keys(SyntheticWorld.NormalLayer,3);
            Want(writer,keys);
            this.Settle();
            Assert.IsTrue(this.setup.UpdateVersion());
            Assert.IsFalse(this.setup.UpdateVersion(),"only one update is available");
            this.Settle();
            int checkedCount=0;
            foreach(StreamKey key in keys){
                if(this.setup.Host.GetState(key)!=PayloadState.Resident){continue;}
                Assert.IsTrue(this.setup.Host.TryAcquire(key,out PayloadLease lease));
                using(lease){Assert.AreEqual(2,((SyntheticPayload)lease.Payload).Version,key.ToString());}
                checkedCount++;
            }
            Assert.Greater(checkedCount,0);
            Assert.AreEqual(checkedCount,this.setup.Decoder.LiveCount,"the version 1 payloads were all released");
        }

        [Test]
        public void ARestartBuildsANewHostAndTellsTheListeners(){
            StreamingHost before=this.setup.Host;
            int rebuilt=0;
            this.setup.Rebuilt+=()=>rebuilt++;
            this.setup.Restart(true);
            Assert.AreNotSame(before,this.setup.Host);
            Assert.AreEqual(1,rebuilt);
            Assert.AreEqual(2,this.setup.Rebuilds);
        }

        [Test]
        public void ConcurrencyAndLimitsCanBeChangedWhileRunning(){
            this.setup.SetConcurrency(3);
            Assert.AreEqual(3,this.setup.Host.Options.MaximumInFlightRequests);
            Assert.IsTrue(this.setup.LimitsRecentlyLowered,"lowering a limit is remembered so the monitor does not report the overshoot");
            this.setup.LimitsRecentlyLowered=false;
            this.setup.SetConcurrency(9);
            Assert.IsFalse(this.setup.LimitsRecentlyLowered,"raising a limit is not a lowering");
            this.setup.SetDecodedBudgetMegabytes(0.5f);
            Assert.AreEqual(512*1024,this.setup.Options.DecodedMemoryBudget);
            this.setup.SetVerifyIntegrity(false);
            Assert.IsFalse(this.setup.Options.VerifyIntegrity);
        }
    }
}
