using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Omni.Streaming;
using UnityEngine;

namespace Omni.StreamingInspector{
    /// <summary>台本の 1 段階の結果。</summary>
    public sealed class ScenarioStep{
        public string Name;
        public bool Passed;
        public string Detail;
        public double Seconds;
    }

    /// <summary>
    /// ストリーミングの動作を、台本どおりに試験台を操作して確かめる(HUD の「Run scripted check」、batch の PlayCheck、Web の ?inspector-script=1 から動く)。
    /// 段階ごとに条件を作り、落ち着く(Pending 0・転送 0)のを待って、期待を確かめる。不変条件(<see cref="InvariantMonitor"/>)の違反があれば、その段階は失敗。
    /// 段階: 1 コールドスタート → 2 移動と拡大 → 3 遅い回線 → 4 失敗と回復 → 5 破損の注入 → 6 Absent と Unavailable → 7 一括読み込み → 8 ピン留めと予算 → 9 データの更新 → 10 再起動(キャッシュの当たり)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InspectorScenario:MonoBehaviour{
        public const double SettleTimeoutSeconds=60;

        [SerializeField] private InspectorSetup setup;
        [SerializeField] private InterestDriver driver;
        [SerializeField] private InvariantMonitor monitor;

        private readonly List<ScenarioStep> steps=new List<ScenarioStep>();
        private Coroutine running;

        /// <summary>画像を撮ってほしい場面(batch の PlayCheck が撮る)。label は場面の名前。</summary>
        public event Action<string> SnapshotRequested;
        public event Action<ScenarioStep> StepFinished;

        public IReadOnlyList<ScenarioStep> Steps=>this.steps;
        public bool IsRunning=>this.running!=null;
        public bool IsFinished{get;private set;}
        public bool AllPassed{get;private set;}
        public string CurrentStep{get;private set;}=string.Empty;
        /// <summary>段階の途中で観測した事実(report 用)。</summary>
        public readonly List<string> Notes=new List<string>();

        public void Configure(InspectorSetup inspectorSetup,InterestDriver interestDriver,InvariantMonitor invariantMonitor){
            this.setup=inspectorSetup;this.driver=interestDriver;this.monitor=invariantMonitor;
        }

        // ドメインの再読み込みで協調ルーチンは消える(Coroutine の参照だけが残る)ので、有効になるたびに実行中の印を捨てる。
        private void OnEnable(){this.running=null;}

        public void Run(){
            if(this.running!=null){return;}
            this.steps.Clear();this.Notes.Clear();
            this.IsFinished=false;this.AllPassed=false;
            Debug.Log("[InspectorScenario] starting the scripted check");
            this.running=this.StartCoroutine(this.Script());
        }

        public string Report(){
            var text=new StringBuilder();
            for(int i=0;i<this.steps.Count;i++){
                ScenarioStep step=this.steps[i];
                text.Append(step.Passed?"PASS  ":"FAIL  ").Append(step.Name).Append("  (").Append(step.Seconds.ToString("0.0")).Append(" s)\n");
                if(!string.IsNullOrEmpty(step.Detail)){text.Append("      ").Append(step.Detail.Replace("\n","\n      ")).Append('\n');}
            }
            for(int i=0;i<this.Notes.Count;i++){text.Append("note: ").Append(this.Notes[i]).Append('\n');}
            return text.ToString();
        }

        // ---- 台本 ----
        private StreamingHost Host=>this.setup.Host;

        private IEnumerator Script(){
            while(!this.setup.Initialized||this.setup.Host==null){yield return null;}
            Debug.Log("[InspectorScenario] the host is ready");
            this.monitor.ResetHistory();
            this.ResetConditions();
            yield return this.RunStep("1 cold start",this.ColdStart());
            yield return this.RunStep("2 pan and zoom",this.PanAndZoom());
            yield return this.RunStep("3 slow network",this.SlowNetwork());
            yield return this.RunStep("4 failures and recovery",this.FailuresAndRecovery());
            yield return this.RunStep("5 damaged downloads",this.DamagedDownloads());
            yield return this.RunStep("6 absent and unavailable",this.AbsentAndUnavailable());
            yield return this.RunStep("7 preload",this.Preload());
            yield return this.RunStep("8 pin and budget",this.PinAndBudget());
            yield return this.RunStep("9 data update",this.DataUpdate());
            yield return this.RunStep("10 restart and cache hits",this.RestartAndCacheHits());
            this.ResetConditions();
            var final=new ScenarioStep{Name="invariants over the whole run",Seconds=0};
            final.Passed=this.monitor.ViolatingFrames==0;
            final.Detail=final.Passed?this.monitor.FramesChecked+" frames checked, "+this.monitor.ResidentChecked+" resident payloads re-verified":string.Join("\n",this.monitor.History);
            this.steps.Add(final);
            this.AllPassed=true;
            for(int i=0;i<this.steps.Count;i++){if(!this.steps[i].Passed){this.AllPassed=false;}}
            this.CurrentStep="";
            this.IsFinished=true;
            this.running=null;
            Debug.Log("[InspectorResult] "+(this.AllPassed?"ALL PASSED":"SOME FAILED")+"\n"+this.Report());
        }

        private IEnumerator RunStep(string name,IEnumerator body){
            this.CurrentStep=name;
            var step=new ScenarioStep{Name=name,Passed=true};
            double start=Time.realtimeSinceStartupAsDouble;
            long violationsBefore=this.monitor.ViolatingFrames;
            var details=new List<string>();
            // body は途中の期待を this.Expect(...) で記録する。
            this.currentDetails=details;this.currentFailed=false;
            while(true){
                bool moved;
                try{moved=body.MoveNext();}
                catch(Exception error){details.Add("exception: "+error.Message);this.currentFailed=true;break;}
                if(!moved){break;}
                yield return body.Current;
            }
            step.Seconds=Time.realtimeSinceStartupAsDouble-start;
            if(this.monitor.ViolatingFrames>violationsBefore){
                details.Add("invariant violation: "+string.Join("; ",this.monitor.History));
                this.currentFailed=true;
            }
            step.Passed=!this.currentFailed;
            step.Detail=string.Join("\n",details);
            this.steps.Add(step);
            this.currentDetails=null;
            this.StepFinished?.Invoke(step);
            Debug.Log("[InspectorResult] step "+(step.Passed?"PASS":"FAIL")+" "+step.Name+" ("+step.Seconds.ToString("0.0")+" s)"+(step.Passed?"":"\n"+step.Detail));
        }

        private void Snapshot(string label){this.SnapshotRequested?.Invoke(label);}

        private List<string> currentDetails;
        private bool currentFailed;

        private void Expect(bool condition,string description){
            this.currentDetails?.Add((condition?"ok: ":"FAILED: ")+description);
            if(!condition){this.currentFailed=true;}
        }

        private void Note(string text){
            this.Notes.Add(text);
            this.currentDetails?.Add("note: "+text);
        }

        private void ResetConditions(){
            this.setup.SetLatencyMilliseconds(0);this.setup.SetMegabits(0);this.setup.SetFailureRate(0);
            this.setup.SetVerifyIntegrity(true);this.setup.SetMaximumRetries(3);
            this.driver.Layer=SyntheticWorld.NormalLayer;this.driver.Tour=false;this.driver.SecondWriter=false;this.driver.PinVisible=false;
            this.driver.CancelPreload();
        }

        /// <summary>落ち着く(Pending 0 かつ転送 0 が一定フレーム続く)まで待つ。timeout を超えたら false。</summary>
        private IEnumerator WaitSettled(double timeoutSeconds,Action<bool> done){
            double start=Time.realtimeSinceStartupAsDouble;
            int calm=0;
            while(Time.realtimeSinceStartupAsDouble-start<timeoutSeconds){
                StreamingStats stats=this.Host.GetStats();
                // 失敗して再試行を待っているマス(Failed)も、落ち着いたとは言わない。
                calm=stats.Pending==0&&stats.InFlightRequests==0&&stats.Failed==0?calm+1:0;
                if(calm>=20){done(true);yield break;}
                yield return null;
            }
            done(false);
        }

        private IEnumerator Settle(string what,double timeout=SettleTimeoutSeconds){
            bool ok=false;
            yield return this.WaitSettled(timeout,r=>ok=r);
            this.Expect(ok,what+" settled");
        }

        private bool HasResidentAncestor(StreamKey key){
            while(key.TryParent(out StreamKey parent)){
                if(this.Host.GetState(parent)==PayloadState.Resident){return true;}
                key=parent;
            }
            return false;
        }

        private int CountState(PayloadState state,int level,uint x0,uint y0,uint x1,uint y1){
            int n=0;
            for(uint y=y0;y<=y1;y++){for(uint x=x0;x<=x1;x++){
                if(this.Host.GetState(new StreamKey(this.driver.Layer,SyntheticWorld.Face,level,x,y))==state){n++;}
            }}
            return n;
        }

        private int ViewTileCount(out int resident,out int absent){
            int level=this.driver.ViewLevel;
            InterestMath.TileRange(this.driver.Camera,level,0,out uint x0,out uint y0,out uint x1,out uint y1);
            resident=this.CountState(PayloadState.Resident,level,x0,y0,x1,y1);
            absent=this.CountState(PayloadState.Absent,level,x0,y0,x1,y1);
            return (int)((x1-x0+1)*(y1-y0+1));
        }

        // ---- 段階 ----
        private IEnumerator ColdStart(){
            this.driver.SetCamera(0.5,0.5,0);
            yield return this.Settle("whole world");
            StreamingStats stats=this.Host.GetStats();
            int total=this.ViewTileCount(out int resident,out int absent);
            this.Expect(resident+absent==total,"every tile of the view level is Resident or Absent ("+resident+" + "+absent+" of "+total+")");
            this.Expect(stats.Failed==0,"no failed tile (Failed "+stats.Failed+")");
            this.Expect(stats.RequestsCompleted>0,"data came from the source ("+stats.RequestsCompleted+" requests, "+stats.BytesReceived+" bytes)");
        }

        private IEnumerator PanAndZoom(){
            this.driver.SetCamera(0.3,0.6,4);
            yield return this.Settle("zoom 4");
            int total=this.ViewTileCount(out int resident,out int absent);
            this.Expect(resident+absent==total,"view level tiles are all ready at zoom 4 ("+resident+" resident, "+absent+" absent of "+total+")");
            this.driver.SetCamera(0.3,0.6,this.driver.MaximumZoom);
            yield return this.Settle("maximum zoom");
            total=this.ViewTileCount(out resident,out absent);
            this.Expect(resident+absent==total,"view level tiles are all ready at the finest level ("+resident+" resident of "+total+")");
            this.Expect(this.driver.ViewLevel==this.setup.MaximumLevel,"the view level reached the finest level "+this.setup.MaximumLevel);
        }

        private IEnumerator SlowNetwork(){
            this.setup.SetLatencyMilliseconds(150);this.setup.SetMegabits(8);
            // 上限を意図して低くしてから需要をかける(上限より需要が小さいと、上限が守られているかを見分けられない)。
            int originalLimit=this.setup.ConcurrentRequests;
            const int loweredLimit=2;
            this.setup.SetConcurrency(loweredLimit);
            this.driver.SetCamera(0.75,0.25,5);
            int maxInFlight=0;int pendingSeen=0;bool coarseDuringFine=false;bool snapshotTaken=false;
            double start=Time.realtimeSinceStartupAsDouble;
            int calm=0;
            while(Time.realtimeSinceStartupAsDouble-start<SettleTimeoutSeconds){
                StreamingStats stats=this.Host.GetStats();
                maxInFlight=Math.Max(maxInFlight,stats.InFlightRequests);
                pendingSeen=Math.Max(pendingSeen,stats.Pending);
                if(stats.Pending>0){
                    if(pendingSeen==stats.Pending&&stats.InFlightRequests>0&&!snapshotTaken){snapshotTaken=true;this.Snapshot("slow-network-pending");}
                    // 細かいマスが届く前に、粗いマス(祖先)が常駐しているか。
                    int level=this.driver.ViewLevel;
                    InterestMath.TileRange(this.driver.Camera,level,0,out uint x0,out uint y0,out uint x1,out uint y1);
                    for(uint y=y0;y<=y1&&!coarseDuringFine;y++){for(uint x=x0;x<=x1&&!coarseDuringFine;x++){
                        var key=new StreamKey(this.driver.Layer,SyntheticWorld.Face,level,x,y);
                        if(this.Host.GetState(key)==PayloadState.Pending&&this.HasResidentAncestor(key)){coarseDuringFine=true;}
                    }}
                }
                calm=stats.Pending==0&&stats.InFlightRequests==0&&stats.Failed==0?calm+1:0;
                if(calm>=20){break;}
                yield return null;
            }
            this.Expect(calm>=20,"settled over the slow network");
            this.Expect(pendingSeen>0,"tiles were visibly pending while the data arrived (max pending "+pendingSeen+")");
            this.Expect(maxInFlight>0&&maxInFlight<=loweredLimit,"in-flight requests stayed within the lowered limit (max "+maxInFlight+" of "+loweredLimit+")");
            this.Expect(coarseDuringFine,"a coarser ancestor tile was already resident while a tile was pending (something to draw meanwhile)");
            this.setup.SetLatencyMilliseconds(0);this.setup.SetMegabits(0);
            this.setup.SetConcurrency(originalLimit);
        }

        private IEnumerator FailuresAndRecovery(){
            // 一時的な失敗は再試行で治る。
            long failedBefore=this.Host.GetStats().RequestsFailed;
            this.setup.FailNext(4);
            this.driver.SetCamera(0.15,0.8,5);
            yield return this.Settle("after 4 injected failures");
            StreamingStats stats=this.Host.GetStats();
            this.Expect(stats.RequestsFailed-failedBefore>=1,"injected failures were counted ("+(stats.RequestsFailed-failedBefore)+")");
            this.Expect(stats.Failed==0,"retries recovered every tile (Failed "+stats.Failed+")");
            // 常に失敗すると、再試行を使い切って Failed になる。
            this.setup.SetMaximumRetries(1);
            this.setup.SetFailureRate(1.0);
            this.driver.SetCamera(0.85,0.85,5);
            double start=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-start<SettleTimeoutSeconds&&this.Host.GetStats().Failed==0){yield return null;}
            stats=this.Host.GetStats();
            this.Expect(stats.Failed>0,"with every request failing, tiles end up Failed after the retries (Failed "+stats.Failed+")");
            yield return new WaitForSecondsRealtime(0.4f);
            this.Snapshot("failed-tiles");
            // 直したら Invalidate でやり直せる。
            this.setup.SetFailureRate(0);this.setup.SetMaximumRetries(3);
            this.setup.InvalidateAll();
            yield return this.Settle("after the network recovered and everything was invalidated");
            stats=this.Host.GetStats();
            this.Expect(stats.Failed==0,"no failed tile after the recovery (Failed "+stats.Failed+")");
        }

        private IEnumerator DamagedDownloads(){
            this.setup.SetVerifyIntegrity(true);
            long integrityBefore=this.Host.GetStats().IntegrityFailures;
            long injectedBefore=this.setup.ContentFaults.Injected;
            this.setup.CorruptNext(3);
            this.driver.SetCamera(0.62,0.12,5);
            yield return this.Settle("with 3 damaged downloads");
            StreamingStats stats=this.Host.GetStats();
            long injected=this.setup.ContentFaults.Injected-injectedBefore;
            long caught=stats.IntegrityFailures-integrityBefore;
            this.Expect(injected>=1,"damaged downloads were injected ("+injected+")");
            this.Expect(caught==injected,"every damaged download was caught by the content id check ("+caught+" caught of "+injected+")");
            this.Expect(stats.Failed==0,"the damaged tiles were fetched again and are fine (Failed "+stats.Failed+")");
            this.Expect(this.setup.Decoder.RejectedCount==0,"the decoder never saw a damaged content");
        }

        private IEnumerator AbsentAndUnavailable(){
            // 穴(階層 2 の (2,1) とその子孫): カタログが「無い」と答える。
            this.driver.SetCamera(0.5,0.375,2);
            yield return this.Settle("over the edge of the hole");
            int total=this.ViewTileCount(out int resident,out int absent);
            this.Expect(absent>0,"tiles inside the hole are Absent ("+absent+" of "+total+" in view)");
            this.Expect(resident>0,"tiles outside the hole are Resident ("+resident+")");
            this.Expect(this.monitor.WrongAbsent==0,"no tile was reported Absent without a reason");
            yield return new WaitForSecondsRealtime(0.4f);
            this.Snapshot("absent-hole");
            // 登録のない層: 取得手段が無い = Unavailable。
            this.driver.Layer=SyntheticWorld.UnregisteredLayer;
            yield return this.WaitUntil(()=>this.CountState(PayloadState.Unavailable,this.driver.ViewLevel,0,0,(1u<<this.driver.ViewLevel)-1,(1u<<this.driver.ViewLevel)-1)>0,20,"unregistered layer reports Unavailable");
            this.Expect(this.CountState(PayloadState.Absent,this.driver.ViewLevel,0,0,(1u<<this.driver.ViewLevel)-1,(1u<<this.driver.ViewLevel)-1)==0,"an unregistered layer never reports Absent");
            yield return new WaitForSecondsRealtime(0.4f);
            this.Snapshot("unavailable-unregistered-layer");
            // 目録を読めない層: やはり Unavailable(Absent ではない)。
            this.driver.Layer=SyntheticWorld.DeadLayer;
            yield return this.WaitUntil(()=>this.CountState(PayloadState.Unavailable,this.driver.ViewLevel,0,0,(1u<<this.driver.ViewLevel)-1,(1u<<this.driver.ViewLevel)-1)>0,60,"dead layer reports Unavailable");
            this.Expect(this.CountState(PayloadState.Absent,this.driver.ViewLevel,0,0,(1u<<this.driver.ViewLevel)-1,(1u<<this.driver.ViewLevel)-1)==0,"a layer whose catalog cannot be read never reports Absent");
            yield return new WaitForSecondsRealtime(0.4f);
            this.Snapshot("unavailable-dead-layer");
            this.driver.Layer=SyntheticWorld.NormalLayer;
            yield return this.Settle("back on the normal layer");
        }

        private IEnumerator WaitUntil(Func<bool> condition,double timeoutSeconds,string description){
            double start=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-start<timeoutSeconds&&!condition()){yield return null;}
            this.Expect(condition(),description+" (after "+(Time.realtimeSinceStartupAsDouble-start).ToString("0.0")+" s)");
        }

        private IEnumerator Preload(){
            this.driver.SetCamera(0.4,0.4,3);
            int count=this.driver.StartPreload();
            this.Expect(count>0,"a preload region was chosen ("+count+" tiles)");
            yield return this.WaitUntil(()=>this.driver.PreloadProgress>=1f,SettleTimeoutSeconds,"preload completed");
            this.Expect(!this.driver.PreloadHasFailures,"the preload had no failures");
            yield return new WaitForSecondsRealtime(0.4f);
            this.Snapshot("preload-done");
            this.driver.CancelPreload();
        }

        private IEnumerator PinAndBudget(){
            this.driver.SetCamera(0.3,0.3,3);
            yield return this.Settle("before pinning");
            this.driver.PinVisible=true;
            yield return this.WaitUntil(()=>this.driver.PinCount>0,5,"the visible tiles were pinned");
            int pinned=this.driver.PinCount;
            long evictionsBefore=this.Host.GetStats().Evictions;
            this.setup.SetDecodedBudgetMegabytes(0.05f);
            this.driver.SetCamera(0.8,0.8,5);
            yield return this.Settle("under a tiny memory budget");
            this.driver.SetCamera(0.2,0.7,5);
            yield return this.Settle("again under the tiny budget");
            StreamingStats stats=this.Host.GetStats();
            this.Expect(stats.Evictions>evictionsBefore,"tiles were evicted to stay within the budget ("+(stats.Evictions-evictionsBefore)+")");
            this.Snapshot("pinned-under-small-budget");
            this.Expect(this.driver.PinnedLeasedPayloadsDisposed==0,"none of the "+pinned+" pinned tiles was disposed while pinned");
            this.driver.PinVisible=false;
            this.setup.SetDecodedBudgetMegabytes(this.DefaultBudgetMegabytes);
            yield return null;
            this.Expect(this.driver.PinCount==0,"the pins were released");
        }

        private float DefaultBudgetMegabytes=>(float)(StreamingDefaultsBudgetBytes()/1048576.0);

        private long StreamingDefaultsBudgetBytes(){
            // 組み立て時の既定(ストア作成時の host の設定)へ戻す。
            return Omni.Streaming.Unity.StreamingDefaults.Options().DecodedMemoryBudget;
        }

        private IEnumerator DataUpdate(){
            this.driver.SetCamera(0.3,0.3,4);
            yield return this.Settle("before the update");
            bool updated=this.setup.UpdateVersion();
            this.Expect(updated,"the data was updated to version 2");
            yield return this.Settle("after the update");
            int level=this.driver.ViewLevel;
            InterestMath.TileRange(this.driver.Camera,level,0,out uint x0,out uint y0,out uint x1,out uint y1);
            int checkedCount=0,version2=0;
            for(uint y=y0;y<=y1;y++){for(uint x=x0;x<=x1;x++){
                var key=new StreamKey(this.driver.Layer,SyntheticWorld.Face,level,x,y);
                if(this.Host.GetState(key)==PayloadState.Resident&&this.Host.TryAcquire(key,out PayloadLease lease)){
                    using(lease){
                        checkedCount++;
                        if(lease.Payload is SyntheticPayload payload&&payload.Version==2){version2++;}
                    }
                }
            }}
            this.Expect(checkedCount>0&&version2==checkedCount,"every resident tile in view now holds version 2 ("+version2+" of "+checkedCount+")");
        }

        private IEnumerator RestartAndCacheHits(){
            this.driver.SetCamera(0.3,0.3,4);
            yield return this.Settle("before the restart");
            this.setup.Restart(false);
            // host が替わった。同じ場所を見て、キャッシュ(ディスク)から読むはず。
            yield return null;
            this.driver.SetCamera(0.3,0.3,4);
            yield return this.Settle("after the restart");
            StreamingStats stats=this.Host.GetStats();
            if(this.setup.DiskStore!=null){
                this.Expect(stats.StoreHits>0,"after a restart, contents came from the cache (store hits "+stats.StoreHits+")");
                this.Note("after the restart: "+stats.RequestsCompleted+" requests, "+stats.BytesReceived+" bytes downloaded, "+stats.StoreHits+" store hits");
            }else{
                this.Note("no disk cache in this run; cache hits were not checked");
            }
        }
    }
}
