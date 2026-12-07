using System;
using System.Collections.Generic;
using Omni.Streaming;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 固定長のリングバッファ(時系列のグラフ用)。古い値から順に <see cref="Get"/> で読む。
    /// </summary>
    public sealed class TimeSeries{
        private readonly float[] values;
        private int next;

        public TimeSeries(int capacity){
            if(capacity<1){throw new ArgumentOutOfRangeException(nameof(capacity));}
            this.values=new float[capacity];
        }

        public int Capacity=>this.values.Length;
        public int Count{get;private set;}

        public void Add(float value){
            this.values[this.next]=value;
            this.next=(this.next+1)%this.values.Length;
            if(this.Count<this.values.Length){this.Count++;}
        }

        /// <summary>index 0 が最も古い値。</summary>
        public float Get(int index){
            if(index<0||index>=this.Count){throw new ArgumentOutOfRangeException(nameof(index));}
            int oldest=this.Count<this.values.Length?0:this.next;
            return this.values[(oldest+index)%this.values.Length];
        }

        public float Maximum{get{
            float max=0f;
            for(int i=0;i<this.Count;i++){max=Math.Max(max,this.Get(i));}
            return max;
        }}

        public void Clear(){this.Count=0;this.next=0;}
    }

    /// <summary>不変条件の判定に使う入力(host の統計と、試験台が数えた値)。</summary>
    public struct InvariantInput{
        public StreamingStats Stats;
        public int MaximumInFlightRequests;
        public long MaximumInFlightBytes;
        public long DecodedMemoryBudget;
        public bool VerifyIntegrity;
        /// <summary>上限を実行中に下げた直後で、まだ新しい上限に収まっていない間は true(下げた直後の超過は違反にしない。収まったら false に戻す)。</summary>
        public bool LimitsRecentlyLowered;
        /// <summary>取得元が壊して届けた回数(<see cref="FaultyByteSource.Injected"/>)。</summary>
        public long InjectedCorruptions;
        /// <summary>展開器が拒否した中身の数(<see cref="SyntheticDecoder.RejectedCount"/>)。</summary>
        public long DecoderRejected;
        /// <summary>展開済みで破棄されていない数(<see cref="SyntheticDecoder.LiveCount"/>)。</summary>
        public long LivePayloads;
        /// <summary>試験台が lease を持っているマスの数(ピン留め)。</summary>
        public int LeasesHeld;
        /// <summary>常駐している中身を再検査して合わなかった数(I1)。</summary>
        public long PayloadMismatches;
        /// <summary>lease を持っているのに破棄された中身の数。</summary>
        public long LeasedPayloadsDisposed;
        /// <summary>穴でないのに Absent と答えられたマスの数、または登録のない層で Absent と答えられたマスの数(I2)。</summary>
        public long WrongAbsent;
    }

    public static class InvariantCheck{
        public const string I1="I1 determinism";
        public const string I2="I2 explicit states";
        public const string I3="I3 budgets";
        public const string I4="I4 integrity";
        public const string Leak="payload lifetime";

        /// <summary>違反を violations へ追加する(無ければ何も足さない)。</summary>
        public static void Evaluate(in InvariantInput input,List<string> violations){
            StreamingStats s=input.Stats;
            // I3 予算: 取得中の要求数・バイト・展開メモリ。1 件も進んでいないときは 1 件が上限を超えてよい。
            if(!input.LimitsRecentlyLowered){
            if(s.InFlightRequests>input.MaximumInFlightRequests){violations.Add(I3+": in-flight requests "+s.InFlightRequests+" > "+input.MaximumInFlightRequests);}
            if(input.MaximumInFlightBytes>0&&s.InFlightRequests>1&&s.InFlightBytes>input.MaximumInFlightBytes){violations.Add(I3+": in-flight bytes "+s.InFlightBytes+" > "+input.MaximumInFlightBytes);}
            if(input.DecodedMemoryBudget>0&&s.DecodedBytes>input.DecodedMemoryBudget){violations.Add(I3+": decoded memory "+s.DecodedBytes+" > "+input.DecodedMemoryBudget);}
            }
            // I4 整合性: 壊れた中身は渡さない。照合が効いていれば、壊して届けた数以上の整合性エラーは出ず、展開器まで壊れた中身は届かない。
            if(s.IntegrityFailures>input.InjectedCorruptions){violations.Add(I4+": integrity failures "+s.IntegrityFailures+" > injected "+input.InjectedCorruptions);}
            if(input.VerifyIntegrity&&input.DecoderRejected>0){violations.Add(I4+": the decoder received "+input.DecoderRejected+" corrupted content(s) although verification is on");}
            // I1 決定性: 常駐した中身はキーのもの。
            if(input.PayloadMismatches>0){violations.Add(I1+": "+input.PayloadMismatches+" resident payload(s) do not match their key");}
            // I2 状態の明示: 穴でないマスを Absent と言わない。
            if(input.WrongAbsent>0){violations.Add(I2+": "+input.WrongAbsent+" tile(s) reported Absent that should not be");}
            // 寿命: lease 中の中身は破棄されない。展開済みで破棄されていない数は、常駐 + lease を超えない。
            if(input.LeasedPayloadsDisposed>0){violations.Add(Leak+": "+input.LeasedPayloadsDisposed+" leased payload(s) were disposed");}
            if(input.LivePayloads<s.Resident){violations.Add(Leak+": live payloads "+input.LivePayloads+" < resident "+s.Resident);}
            if(input.LivePayloads-s.Resident>input.LeasesHeld){violations.Add(Leak+": live payloads "+input.LivePayloads+" exceed resident "+s.Resident+" + leases "+input.LeasesHeld+" (a payload leaked)");}
        }
    }
}
