using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>SolarSystemの直近経路が、任意先読みの10%枠に閉じ込められず有限に準備できることを実Layerで検査する。</summary>
    public sealed class PlanetRequiredPredictionTests{
        private GameObject go;
        [TestCase(false)][TestCase(true)]public void BatchedEvictionPreservesGreedyOrderAndExposesParents(bool batched){
            var source=this.Create(128,3);var keys=new List<PlanetCellKey>{PlanetCellKey.Root(0)};
            for(int i=0;i<21;i++)for(int child=0;child<4;child++)keys.Add(keys[i].Child(child));
            foreach(var key in keys)source.Request(in key,100-key.Level);Tick(source);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;var type=typeof(PlanetLayerSource);
            var slots=(Dictionary<PlanetCellKey,int>)type.GetField("slotByKey",flags).GetValue(source);var touched=(int[])type.GetField("touchedFrame",flags).GetValue(source);
            var required=(HashSet<PlanetCellKey>)type.GetField("requiredWanted",flags).GetValue(source);required.Add(keys[keys.Count-1]);
            foreach(var pair in slots)touched[pair.Value]=-1000+pair.Key.Level*10+pair.Value%3;
            type.GetField("flushingRequests",flags).SetValue(source,batched);int parents=0;
            try{for(int step=0;step<60;step++){
                if(step==3)source.Touch(keys[keys.Count-2]);
                int best=-1,oldest=int.MaxValue;PlanetCellKey expected=default;
                foreach(var pair in slots){var key=pair.Key;int slot=pair.Value;if(key.Level==0||touched[slot]>=Time.frameCount||required.Contains(key))continue;bool child=false;for(int i=0;i<4;i++)if(slots.ContainsKey(key.Child(i))){child=true;break;}if(child)continue;
                    if(touched[slot]<oldest||(touched[slot]==oldest&&(best<0||slot<best))){best=slot;oldest=touched[slot];expected=key;}
                }
                Assert.That(best,Is.GreaterThanOrEqualTo(0));Assert.That((bool)type.GetMethod("TryEvict",flags).Invoke(source,null),Is.True);Assert.That(slots.ContainsKey(expected),Is.False,"step "+step+": greedy victim must be identical");if(expected.Level<3)parents++;
                Assert.That(slots.ContainsKey(keys[keys.Count-1]),Is.True);Assert.That(slots.ContainsKey(keys[keys.Count-2]),Is.True);
            }Assert.That(parents,Is.GreaterThan(0),"removing the last child must make its older parent eligible");}
            finally{type.GetField("flushingRequests",flags).SetValue(source,false);}
        }
        private PlanetHeightTerrainSource Create(int capacity=128,int maximumLevel=3){
            this.go=new GameObject("required prediction reservation");this.go.SetActive(false);
            var source=this.go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,capacity);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,128,maximumLevel,1);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;
            source.PredictionEnabled=true;this.go.SetActive(true);Tick(source);return source;
        }
        [TearDown]public void Cleanup(){if(this.go!=null){Object.DestroyImmediate(this.go);}}
        private static PlanetSelectionView View(PlanetHeightTerrainSource source){
            L.Vector3.TryFromFloat3(new Vector3(0,0,200),out var local);
            return new PlanetSelectionView(in local,source.Selector.LogicalRadius,Matrix4x4.identity,new Vector3(0,0,200),1,null,500,.1f,false,false);
        }
        private static void Tick(PlanetHeightTerrainSource source){
            typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        /// <summary>深さを限った先読みは、生成済みの Cell からその段数先までしか選ばず、生成が進むたびに 1 段ずつ降りる。</summary>
        [Test]public void LimitedPredictionStaysWithinLevelsBeyondGenerated(){
            var source=this.Create(512,6);var view=View(source);
            source.Predict(in view);int unlimited=MaximumLevel(source.PredictedSelection);
            source.CancelPrediction();source.PredictionLevelsBeyondGenerated=1;
            int previous=-1;
            for(int step=0;step<8;step++){
                source.Predict(in view);
                foreach(var key in source.PredictedSelection){
                    bool near=key.Level==0||source.IsReady(in key)||source.IsReady(key.Parent());
                    Assert.That(near,Is.True,"step "+step+": "+key+" is more than one level beyond generated cells");
                }
                int deepest=MaximumLevel(source.PredictedSelection);
                if(previous>=0)Assert.That(deepest,Is.LessThanOrEqualTo(previous+1),"step "+step);
                previous=deepest;Tick(source);
            }
            Assert.That(unlimited,Is.GreaterThan(1),"baseline: the unlimited cut must reach deeper than one level");
            Assert.That(previous,Is.EqualTo(unlimited),"limited prediction must still reach the ideal depth after generation");
        }
        private static int MaximumLevel(IReadOnlyList<PlanetCellKey> keys){int level=0;foreach(var key in keys)level=Mathf.Max(level,key.Level);return level;}
        [Test]public void RequiredPathUsesAvailablePoolBeyondTheOptionalTenPercent(){
            var source=this.Create();var view=View(source);
            Assert.That(source.Predict(in view).BudgetLimited,Is.True,"baseline: optional prediction cannot finish this cut within its 10% allowance");
            var first=source.PredictRequired(in view);
            Assert.That(first.AdmissionLimited,Is.False);Assert.That(first.NewSlots,Is.GreaterThan(source.PredictionCapacity));
            var result=first;
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            Assert.That(result.Ready,Is.True);Assert.That(source.RequiredReservationCells,Is.GreaterThan(source.PredictionCapacity));
            Assert.That(source.UsedSlots,Is.LessThanOrEqualTo(source.PoolCapacity));
        }
        [Test]public void VisibleSchedulingRequestsAncestorsBeforeDeepLeavesAndStillCompletesTheSameCut(){
            var source=this.Create();source.VisibleGenerationFirst=true;var view=View(source);var result=source.PredictRequired(in view);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var requests=(Dictionary<PlanetCellKey,float>)typeof(PlanetLayerSource).GetField("requests",flags).GetValue(source);
            Assert.That(result.Ready,Is.False);Assert.That(requests.Count,Is.GreaterThan(0));foreach(var key in requests.Keys)Assert.That(key.Level,Is.LessThanOrEqualTo(1),"deep leaves must wait for their nearest missing ancestors");
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            Assert.That(result.Ready,Is.True);Assert.That(source.RequiredReservationCells,Is.GreaterThan(source.PredictionCapacity));Assert.That(source.FailedCells,Is.Zero);
        }
        [Test]public void ReadyLeavesDoNotHideMissingAncestorsOrSiblingDependencies(){
            var source=this.Create(256);source.SelectedBudgetFraction=.4f;source.VisibleGenerationFirst=true;var view=View(source);source.PredictRequired(in view);Tick(source);source.PredictRequired(in view);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;var requests=(Dictionary<PlanetCellKey,float>)typeof(PlanetLayerSource).GetField("requests",flags).GetValue(source);
            var selected=(HashSet<PlanetCellKey>)typeof(PlanetLayerSource).GetField("requiredSelection",flags).GetValue(source);requests.Clear();foreach(var key in selected)source.Request(in key,1);Tick(source);
            foreach(var key in selected)Assert.That(source.IsReady(in key),Is.True);
            var result=source.PredictRequired(in view);Assert.That(result.Missing,Is.GreaterThan(0),"a ready leaf set may still have missing sibling closure");Assert.That(requests.Count,Is.GreaterThan(0),"the missing closure must still issue work");
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}Assert.That(result.Ready,Is.True);
        }
        [Test]public void PollingAnAdmittedReservationCompletesItsEntireClosureWithoutSelectingANewCut(){
            var source=this.Create();source.VisibleGenerationFirst=true;var view=View(source);var result=source.PredictRequired(in view);
            int generation=source.RequiredReservationGeneration,count=result.Required,closure=result.ClosureRequired;
            var expected=new HashSet<PlanetCellKey>(source.RequiredSelection);
            // pollは予約の完成確認だけ。選択設定を変えても、その予約を別のcutへ勝手に置換しない。
            source.SelectedBudgetFraction=.05f;
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PollRequired(generation);}
            Assert.That(result.Ready,Is.True);Assert.That(result.Required,Is.EqualTo(count));Assert.That(result.ClosureRequired,Is.EqualTo(closure));
            CollectionAssert.AreEquivalent(expected,source.RequiredSelection);Assert.That(source.RequiredReservationGeneration,Is.EqualTo(generation));
            Assert.That(source.PredictRequired(in view).Required,Is.LessThan(count),"movement must revalidate the current selector and view after polling completes");
        }
        [Test]public void PollingCancelledOrRebuiltReservationsCannotAuthorizeMovementOrRequestOldCells(){
            var source=this.Create();var view=View(source);source.PredictRequired(in view);int generation=source.RequiredReservationGeneration;
            source.CancelRequiredPrediction();int slots=source.UsedSlots;
            Assert.That(source.PollRequired(generation).Ready,Is.False);Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(slots));
            source.PredictRequired(in view);generation=source.RequiredReservationGeneration;source.GridQuads=16;
            Assert.That(source.PollRequired(generation).Ready,Is.False);Assert.That(source.RequiredReservationCells,Is.Zero);
        }
        [Test]public void ResidentParentProbeIsReadyWithoutGeneratingTheMissingIdealCut(){
            var source=this.Create();var view=View(source);var ideal=source.PredictRequired(in view);Assert.That(ideal.Ready,Is.False);
            int slots=source.UsedSlots;long evictions=source.Evictions;var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var requests=(Dictionary<PlanetCellKey,float>)typeof(PlanetLayerSource).GetField("requests",flags).GetValue(source);int count=requests.Count;
            var cut=source.ProbeDrawableCut(in view);Assert.That(cut.Ready,Is.True);Assert.That(cut.Drawn,Is.GreaterThan(0));
            Assert.That(source.UsedSlots,Is.EqualTo(slots));Assert.That(source.Evictions,Is.EqualTo(evictions));Assert.That(requests.Count,Is.EqualTo(count));
        }
        [Test]public void ResidentParentProbeWaitsForTheExactContactPath(){
            var source=this.Create(256);var view=View(source);var leaf=PlanetCellKey.Root(4).Child(1).Child(2).Child(3);var point=source.Selector.Frame(in leaf).Origin;
            source.SetContactRegions(new[]{new PlanetContactRegion(in point,.001f,3)},true);
            Assert.That(source.ProbeDrawableCut(in view).Ready,Is.False);Assert.That(source.ContactRegionsReady,Is.False);
            for(int i=0;i<12&&!source.ContactRegionsReady;i++){typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);Tick(source);}
            Assert.That(source.ProbeDrawableCut(in view).Ready,Is.True,"the complete prefetched contact hierarchy must be resident");
            Assert.That(source.TrySampleMeshHeight(in point,3,true,out double height),Is.True,"sample the same resident triangle used for contact");Assert.That(double.IsFinite(height),Is.True);
        }
        [Test]public void AResidentContactLeafCannotHideItsMissingParentAndSiblingCut(){
            var source=this.Create(256);var view=View(source);var leaf=PlanetCellKey.Root(4).Child(1).Child(2).Child(3);source.Request(in leaf,1);Tick(source);Assert.That(source.IsReady(in leaf),Is.True);
            var point=source.Selector.Frame(in leaf).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.001f,3)},false);
            foreach(var contact in PlanetCellLocator.KeysAround(in point,.001f,3,128))source.Request(in contact,1);Tick(source);
            Assert.That(source.ContactRegionsReady,Is.True,"the leaf alone is resident");Assert.That(source.ProbeDrawableCut(in view).Ready,Is.False,"the rendering traversal still needs every ancestor and four siblings");
        }
        [Test]public void ACompletedBudgetedCutIsReadyEvenWhenFinerSelectionWasLimited(){
            var source=this.Create();var view=View(source);var result=source.PredictRequired(in view);
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            Assert.That(result.SelectionLimited,Is.True);Assert.That(result.Missing,Is.Zero);Assert.That(result.BudgetLimited,Is.False);Assert.That(result.Ready,Is.True);
        }
        [Test]public void ImpossibleReservationDoesNotAllocateAPartialSiblingGroup(){
            var source=this.Create(7);var view=View(source);int slots=source.UsedSlots;
            var result=source.PredictRequired(in view);
            Assert.That(result.AdmissionLimited,Is.True);Assert.That(result.ClosureRequired,Is.GreaterThan(source.PoolCapacity));
            Tick(source);Assert.That(source.RequiredReservationCells,Is.Zero);Assert.That(source.UsedSlots,Is.EqualTo(slots));
        }
        [Test]public void RepeatedReservationKeepsItsIdentityAndCancellationPreservesResidentData(){
            var source=this.Create();var view=View(source);var result=source.PredictRequired(in view);
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            int generation=source.RequiredReservationGeneration,slots=source.UsedSlots;
            source.PredictRequired(in view);Assert.That(source.RequiredReservationGeneration,Is.EqualTo(generation));
            source.CancelRequiredPrediction();Assert.That(source.RequiredReservationCells,Is.Zero);Assert.That(source.UsedSlots,Is.EqualTo(slots));
            Assert.That(source.PredictRequired(in view).Ready,Is.True);
        }
        [Test]public void OptionalPredictionCannotEvictARequiredCompletedCut(){
            var source=this.Create();var view=View(source);var result=source.PredictRequired(in view);
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            Assert.That(result.Ready,Is.True);long evictions=source.Evictions;
            for(int step=0;step<4;step++){source.Predict(in view);Tick(source);}
            Assert.That(source.PredictRequired(in view).Ready,Is.True);Assert.That(source.Evictions,Is.EqualTo(evictions));
        }
        [Test]public void RebuildingThePoolInvalidatesThePreviousPathReservation(){
            var source=this.Create();var view=View(source);source.PredictRequired(in view);
            Assert.That(source.RequiredReservationCells,Is.GreaterThan(0));
            source.GridQuads=16;Assert.That(source.RequiredReservationCells,Is.Zero);
            Assert.That(source.PredictRequired(in view).Ready,Is.False,"the old pool must not authorize a path in the new pool");
        }
        [TestCase(false)][TestCase(true)]
        public void ANewOrResumedCameraSelectionIsProtectedBeforeItsFirstFinish(bool resumed){
            var source=this.Create(7);var drawn=PlanetCellKey.Root(4).Child(0);
            source.Request(in drawn,1);Tick(source);Assert.That(source.IsReady(in drawn),Is.True);Assert.That(source.FreeSlots,Is.Zero);
            var cameraObject=new GameObject(resumed?"resumed camera":"new camera");cameraObject.transform.SetParent(this.go.transform);
            var camera=cameraObject.AddComponent<Camera>();
            object set=typeof(PlanetLayerSource).GetField("drawSet",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
            object state=set.GetType().GetMethod("GetState").Invoke(set,new object[]{camera});var stateType=state.GetType();
            ((List<PlanetCellKey>)stateType.GetField("Output").GetValue(state)).Add(drawn);
            // CollectDrawablesは選択cutを公開してからFlushし、最後にFinishする。その途中の寿命境界を再現する。
            // EditMode開始直後のframe=0でも、過去のFinishが新cutを保護しない条件を明示する。
            stateType.GetField("LastFrame").SetValue(state,resumed?Time.frameCount-1000:Mathf.Min(-1,Time.frameCount-10));
            stateType.GetField("SelectionFrame").SetValue(state,Time.frameCount);
            object[] args={0};
            bool allocated=(bool)typeof(PlanetLayerSource).GetMethod("TryAllocateRequired",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,args);
            Assert.That(allocated,Is.False,"the full pool contains only roots and the cut about to be drawn");
            Assert.That(source.IsReady(in drawn),Is.True);Assert.That(source.Evictions,Is.Zero);
        }
        [Test]public void AFullPoolCanAdmitANewPathBeforeGpuRetiresTheObsoleteReservation(){
            var source=this.Create(126);source.ErrorMetric=PlanetErrorMetric.QuadSize;source.SelectedBudgetFraction=.9f;
            var local=L.Vector3.Zero;
            var view=new PlanetSelectionView(in local,source.Selector.LogicalRadius,Matrix4x4.identity,Vector3.zero,1,null,.1f,.1f,true,false);
            var old=source.PredictRequired(in view);
            for(int step=0;step<8&&!old.Ready;step++){Tick(source);old=source.PredictRequired(in view);}
            Assert.That(old.Ready,Is.True);Assert.That(source.RequiredReservationCells,Is.EqualTo(126));Assert.That(source.FreeSlots,Is.Zero);
            // 完成済みの全球L2予約から、一部をL3接地へ進める。新しいcutは全量を収容できるが、空きはまだ無い。
            var contact=PlanetCellKey.Root(4).Child(0).Child(0).Child(0);var point=source.Selector.Frame(in contact).Origin;
            source.SetContactRegions(new[]{new PlanetContactRegion(in point,.00001f,3)});source.SelectedBudgetFraction=.2f;MarkCold(source);
            Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out string reason),Is.True,reason);
            try{
                var required=source.PredictRequired(in view);
                Assert.That(required.NewSlots,Is.GreaterThan(0));Assert.That(required.AdmissionLimited,Is.False,"admission may use capacity that the existing GPU protocol can retire");
                Assert.That(required.Ready,Is.False);Assert.That(source.FreeSlots,Is.Zero,"admission must not free or overwrite GPU resources");
                Tick(source);
                var requests=(Dictionary<PlanetCellKey,float>)typeof(PlanetLayerSource).GetField("requests",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                Assert.That(requests.Count,Is.GreaterThan(0),"GPU retirement wait must preserve the admitted work instead of dropping every request");
                Assert.That(source.TryCreateGpuRetirementBatch(tracker,128,126,out var batch,out reason),Is.True,reason);
                // 既存のfence完了通知を制御するCPU契約試験。実GPU完了の受入とは分ける。
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,RetirementReply(batch,1),false,out int released,out _,out reason),Is.True,reason);
                Assert.That(released,Is.GreaterThanOrEqualTo(required.NewSlots));
                Tick(source);Assert.That(source.PredictRequired(in view).Ready,Is.True,"the new path must converge after the old reservation retires");
            }finally{tracker.DiscardTablesAndCloseAfterGpuFence();}
        }
        [Test]public void GpuTrackingDoesNotTurnImpossibleCapacityIntoAnEndlessTemporaryWait(){
            var source=this.Create(7);var view=View(source);
            Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out string reason),Is.True,reason);
            try{
                var required=source.PredictRequired(in view);
                Assert.That(required.AdmissionLimited,Is.True);Assert.That(required.TemporarilyBlocked,Is.False);
                Assert.That(source.RequiredReservationCells,Is.Zero);
            }finally{tracker.DiscardTablesAndCloseAfterGpuFence();}
        }
        private static void MarkCold(PlanetHeightTerrainSource source){
            var frames=(int[])typeof(PlanetLayerSource).GetField("touchedFrame",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
            for(int i=0;i<frames.Length;i++){frames[i]=-100;}
        }
        private static uint[] RetirementReply(PlanetLayerSource.GpuRetirementBatch batch,uint code,bool cancellation=false){
            var offers=cancellation?batch.Cancellations:batch.BuildOffers();var words=new uint[4+offers.Length*4];
            words[1]=(code==1||code==7)?(uint)offers.Length:0;words[2]=batch.Epoch;words[3]=batch.Serial;
            for(int i=0;i<offers.Length;i++){int offset=4+i*4;words[offset]=offers[i].x;words[offset+1]=offers[i].y;words[offset+2]=batch.Serial;words[offset+3]=code;}
            return words;
        }
        [Test]public void RequiredCellsAreExcludedFromGpuRetirementOffers(){
            var source=this.Create(maximumLevel:1);var view=View(source);var result=source.PredictRequired(in view);
            for(int step=0;step<8&&!result.Ready;step++){Tick(source);result=source.PredictRequired(in view);}
            Assert.That(result.Ready,Is.True);MarkCold(source);
            Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out string reason),Is.True,reason);
            try{Assert.That(source.TryCreateGpuRetirementBatch(tracker,128,128,out _,out _),Is.False,"all non-root residents belong to the required path");}
            finally{tracker.DiscardTablesAndCloseAfterGpuFence();}
        }
        [Test]public void ARequiredReservationCreatedAfterGpuOfferCancelsItsReleaseAtCompletion(){
            var source=this.Create(maximumLevel:1);var key=PlanetCellKey.Root(4).Child(0);source.Request(in key,1);Tick(source);MarkCold(source);
            Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out string reason),Is.True,reason);
            try{
                Assert.That(source.TryCreateGpuRetirementBatch(tracker,128,128,out var batch,out reason),Is.True,reason);Assert.That(batch.Count,Is.EqualTo(1));
                var view=View(source);Assert.That(source.PredictRequired(in view).AdmissionLimited,Is.False);
                // 使用時刻が同じでも、offer後に得た必須予約そのものがfence後の解放を拒否する。
                MarkCold(source);
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,RetirementReply(batch,1),false,out int released,out var cancellations,out reason),Is.True,reason);
                Assert.That(released,Is.Zero);Assert.That(cancellations.Length,Is.EqualTo(1));Assert.That(source.IsReady(in key),Is.True);
                Assert.That(source.CompleteGpuRetirementCancellationAfterFence(batch,RetirementReply(batch,7,true),out reason),Is.True,reason);
            }finally{tracker.DiscardTablesAndCloseAfterGpuFence();}
        }
    }
}
