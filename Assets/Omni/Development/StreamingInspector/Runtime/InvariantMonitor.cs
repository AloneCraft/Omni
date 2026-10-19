using System;
using System.Collections.Generic;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEngine;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 不変条件(I1 決定性、I2 状態の明示、I3 予算、I4 整合性、中身の寿命)を毎フレーム確かめる。
    /// 判定は <see cref="InvariantCheck"/>(Unity なしで試験済み)。ここは入力を集める: host の統計、取得元の故障の数、展開器の数、
    /// 常駐した中身の再検査(毎フレーム少しずつ全キーを巡る)、Absent の根拠の検査、ピン留めの lease。
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class InvariantMonitor:MonoBehaviour{
        public const int KeysPerFrame=96;

        [SerializeField] private InspectorSetup setup;
        [SerializeField] private InterestDriver driver;

        private readonly List<string> current=new List<string>();
        private readonly Dictionary<string,int> counts=new Dictionary<string,int>();
        private readonly List<string> order=new List<string>();
        private long mismatches,wrongAbsent;
        private ulong cursor;
        private uint scanLayer=SyntheticWorld.NormalLayer;

        public bool Healthy=>this.current.Count==0;
        public IReadOnlyList<string> CurrentViolations=>this.current;
        /// <summary>これまでに出た違反の種類と回数(初めて出た順)。</summary>
        public IReadOnlyList<string> History=>this.order;
        public long ViolatingFrames{get;private set;}
        public long FramesChecked{get;private set;}
        public long PayloadMismatches=>this.mismatches;
        public long WrongAbsent=>this.wrongAbsent;
        public long ResidentChecked{get;private set;}

        public void Configure(InspectorSetup inspectorSetup,InterestDriver interestDriver){this.setup=inspectorSetup;this.driver=interestDriver;}

        public int CountOf(string name)=>this.counts.TryGetValue(name,out int n)?n:0;

        /// <summary>数え直す(違反の履歴・再検査の合計を消す)。</summary>
        public void ResetHistory(){
            this.counts.Clear();this.order.Clear();this.current.Clear();
            this.ViolatingFrames=0;this.FramesChecked=0;this.mismatches=0;this.wrongAbsent=0;this.ResidentChecked=0;
            if(this.driver!=null){this.driver.ResetPinCounters();}
        }

        private void Update(){
            if(this.setup==null||!this.setup.Initialized||this.setup.Host==null){return;}
            StreamingHost host=this.setup.Host;
            this.Scan(host);
            StreamingStats stats=host.GetStats();
            StreamingOptions options=this.setup.Options;
            bool lowered=this.setup.LimitsRecentlyLowered;
            if(lowered&&stats.InFlightRequests<=options.MaximumInFlightRequests&&(options.MaximumInFlightBytes<=0||stats.InFlightBytes<=options.MaximumInFlightBytes)
                &&(options.DecodedMemoryBudget<=0||stats.DecodedBytes<=options.DecodedMemoryBudget)){
                this.setup.LimitsRecentlyLowered=false;lowered=false;
            }
            var input=new InvariantInput{
                Stats=stats,
                MaximumInFlightRequests=options.MaximumInFlightRequests,
                MaximumInFlightBytes=options.MaximumInFlightBytes,
                DecodedMemoryBudget=options.DecodedMemoryBudget,
                VerifyIntegrity=options.VerifyIntegrity,
                LimitsRecentlyLowered=lowered,
                InjectedCorruptions=this.setup.ContentFaults.Injected,
                DecoderRejected=this.setup.Decoder.RejectedCount,
                LivePayloads=this.setup.Decoder.LiveCount,
                LeasesHeld=this.driver!=null?this.driver.PinCount:0,
                PayloadMismatches=this.mismatches,
                LeasedPayloadsDisposed=this.driver!=null?this.driver.PinnedLeasedPayloadsDisposed:0,
                WrongAbsent=this.wrongAbsent,
            };
            this.current.Clear();
            InvariantCheck.Evaluate(in input,this.current);
            this.FramesChecked++;
            if(this.current.Count>0){
                this.ViolatingFrames++;
                for(int i=0;i<this.current.Count;i++){
                    string key=KindOf(this.current[i]);
                    if(!this.counts.ContainsKey(key)){this.counts[key]=0;this.order.Add(this.current[i]);}
                    this.counts[key]++;
                }
            }
        }

        private static string KindOf(string violation){
            int colon=violation.IndexOf(':');
            return colon>0?violation.Substring(0,colon):violation;
        }

        // 毎フレーム KeysPerFrame 個、選んだ層のキーを巡る: 常駐した中身はキーのものか(I1)、Absent に根拠があるか(I2)。
        private void Scan(StreamingHost host){
            uint layer=this.driver!=null?this.driver.Layer:SyntheticWorld.NormalLayer;
            if(layer!=this.scanLayer){this.scanLayer=layer;this.cursor=0;}
            int maximumLevel=this.setup.MaximumLevel;
            ulong total=(ulong)SyntheticWorld.TileCount(maximumLevel);
            SyntheticWorld world=this.setup.World;
            for(int n=0;n<KeysPerFrame;n++){
                ulong id=this.cursor++%total;
                TileId.FromId(id,out int level,out uint x,out uint y);
                var key=new StreamKey(layer,SyntheticWorld.Face,level,x,y);
                if(!host.TryGetInfo(in key,out KeyInfo info)){continue;}
                if(info.State==PayloadState.Resident){
                    if(host.TryAcquire(in key,out PayloadLease lease)){
                        using(lease){
                            this.ResidentChecked++;
                            var payload=lease.Payload as SyntheticPayload;
                            if(payload==null||!SyntheticWorld.TryVerify(payload.Bytes,in key,out _,out _)){this.mismatches++;}
                        }
                    }
                }else if(info.State==PayloadState.Absent){
                    // 通常の層では、穴の中のマスだけが Absent。登録のない層・死んだ層では、Absent は答えられない状態を取り違えたもの。
                    bool justified=layer==SyntheticWorld.NormalLayer&&world.IsHole(level,x,y);
                    if(!justified){this.wrongAbsent++;}
                }
            }
        }
    }
}
