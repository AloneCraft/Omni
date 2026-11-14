using System;
using System.Collections.Generic;
using Omni.Sequencer.Path;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicHierarchy の自動再生の台本。始めの静止 → 旅(場面を順に) → 終わりの静止 → 突入 → 暗転、を Timeline のクリップに並べ、
    /// 時刻(秒、1周の中) → 再生位置 u・突入の固有時 τ を求める。
    /// <para>
    /// 旅の u は、以前の監督クラスと同じ「速さ(u/秒)を場面の秒数の逆数へ時定数 <see cref="CosmicHierarchyDirector.PaceSmoothingSeconds"/> で寄せる」式を、
    /// 固定の刻み <see cref="StepSeconds"/> で先頭から積んだ表にする。突入の τ も同じく、以前の「実時間 dt ごとに dt/(Rs/c)×再生の速さ」を表にする。
    /// そのため u と τ は時刻だけで決まり、フレーム時間に依存しない(通しで着いても Seek で飛んでも同じ)。
    /// </para>
    /// <para>
    /// クリップの並び(開始と長さ)の正本は、Timeline のアセット(<c>Timeline/CosmicHierarchyAutoplay.playable</c>)。監督クラスが <see cref="TryUse"/> で
    /// アセットの並びを使わせ、以後の時刻 ↔ u・τ の対応はその並びから求める。旅と突入のクリップの中は表の時刻のまま進む
    /// (標準の Animation クリップと同じ。クリップを表より長くすると最後の値で止まり、短くするとそこで切れて次のクリップの値になる)。クリップの間の隙間は前の段階の終わりのまま。
    /// コードの並び(<see cref="Clips"/>)は、アセットを最初に作るときと、まだアセットを読んでいないとき(テスト)の既定。
    /// </para>
    /// <para>
    /// 天体の時刻 T はこの台本に入れない。T は監督クラスが今までどおり毎フレーム積み上げ、Seek でも変えない
    /// (受入の撮影が「T を固定してから Seek する」手順のため。2026-11-11 のユーザー判断)。
    /// </para>
    /// </summary>
    public static class CosmicHierarchyTimeline{
        public const string OpeningId="opening",TravelId="travel",HoldId="hold",PlungeId="plunge",BlackId="black";
        /// <summary>表の刻み(秒)。60fps の 1/4。</summary>
        public const double StepSeconds=1.0/240;
        private static double[] s_TravelU,s_PlungeTau;
        private static double s_TravelSeconds,s_PlungeSeconds;
        // 今の並び(旅・終わりの静止・突入・暗転のクリップの開始と、旅・突入・暗転の長さ、全体の長さ)。s_Layout が false の間はコードの並び。
        private static bool s_Layout;
        private static double s_TravelStart,s_TravelClip,s_HoldStart,s_PlungeStart,s_PlungeClip,s_BlackStart,s_BlackClip,s_Duration;

        /// <summary>旅が u = 0 から動き始める時刻(旅のクリップの開始)。</summary>
        public static double TravelStart{get{EnsureLayout();return s_TravelStart;}}
        /// <summary>表の旅の長さ(u = 0 から MaxU に着くまで)。クリップの長さとは別。</summary>
        public static double TravelSeconds{get{EnsureTables();return s_TravelSeconds;}}
        /// <summary>終わりの静止(最後の場面で止まって突入を待つ)の始まり。</summary>
        public static double HoldStart{get{EnsureLayout();return s_HoldStart;}}
        public static double PlungeStart{get{EnsureLayout();return s_PlungeStart;}}
        /// <summary>表の突入の長さ(τ = 0 から終わりまで)。クリップの長さとは別。</summary>
        public static double PlungeSeconds{get{EnsureTables();return s_PlungeSeconds;}}
        public static double BlackStart{get{EnsureLayout();return s_BlackStart;}}
        /// <summary>1周の長さ(最後のクリップの終わり)。暗転の後は最初へ戻る(次の周回)。</summary>
        public static double Duration{get{EnsureLayout();return s_Duration;}}

        /// <summary>コードの並び(既定)。アセットを最初に作るとき(CosmicScaleTimelineAuthoring)に使う。</summary>
        public static List<LogicalTimelineClipSpec> Clips(){
            double travel=CosmicHierarchyDirector.OpeningHoldSeconds,hold=travel+TravelSeconds,plunge=hold+CosmicHierarchyDirector.EndingHoldSeconds,black=plunge+PlungeSeconds;
            return new List<LogicalTimelineClipSpec>{
                new LogicalTimelineClipSpec(OpeningId,0,travel),
                new LogicalTimelineClipSpec(TravelId,travel,TravelSeconds),
                new LogicalTimelineClipSpec(HoldId,hold,CosmicHierarchyDirector.EndingHoldSeconds),
                new LogicalTimelineClipSpec(PlungeId,plunge,PlungeSeconds),
                new LogicalTimelineClipSpec(BlackId,black,CosmicHierarchyDirector.PlungeBlackSeconds),
            };
        }

        /// <summary>
        /// アセットから読んだ並び(<see cref="LogicalTimelineDriver.TryReadClips"/>)を使う。始めの静止・旅・終わりの静止・突入・暗転がちょうど 1 本ずつ、
        /// この順に並ぶこと。外れたら false と理由を返し、今の並びは変えない。
        /// </summary>
        public static bool TryUse(IReadOnlyList<LogicalTimelineClipSpec> clips,out string error){
            if(clips==null){error="The clips are missing.";return false;}
            string[] order={OpeningId,TravelId,HoldId,PlungeId,BlackId};
            var found=new LogicalTimelineClipSpec?[order.Length];double end=0;
            foreach(var clip in clips){
                int i=Array.IndexOf(order,clip.ClipId);
                if(i<0){error="Unknown clip: "+clip.ClipId;return false;}
                if(found[i].HasValue){error="Two clips for "+clip.ClipId;return false;}
                found[i]=clip;end=Math.Max(end,clip.Start+clip.Duration);
            }
            for(int i=0;i<order.Length;i++){
                if(!found[i].HasValue){error="The clip "+order[i]+" is missing.";return false;}
                if(i>0&&found[i].Value.Start<found[i-1].Value.Start+found[i-1].Value.Duration-1e-9){error="The clip "+order[i]+" starts before "+order[i-1]+" ends.";return false;}
            }
            s_TravelStart=found[1].Value.Start;s_TravelClip=found[1].Value.Duration;s_HoldStart=found[2].Value.Start;
            s_PlungeStart=found[3].Value.Start;s_PlungeClip=found[3].Value.Duration;s_BlackStart=found[4].Value.Start;s_BlackClip=found[4].Value.Duration;
            s_Duration=end;s_Layout=true;
            error=null;return true;
        }

        /// <summary>旅の中の経過秒 → u。</summary>
        public static double TravelU(double seconds){EnsureTables();return Lookup(s_TravelU,seconds,CosmicHierarchyShot.MaxU);}
        /// <summary>突入の中の経過秒 → τ(Rs/c)。</summary>
        public static double PlungeTau(double seconds){EnsureTables();return Lookup(s_PlungeTau,seconds,CosmicPlungeTrajectory.Default.Duration);}

        /// <summary>u → 時刻。u = 0 は旅の始まり(Seek の後はすぐ進む)、u = MaxU は終わりの静止の始まり。始めの静止から再生し直すときは 0 秒へ。</summary>
        public static double SecondsAtU(double u){
            if(!double.IsFinite(u))throw new ArgumentOutOfRangeException(nameof(u));
            EnsureTables();
            EnsureLayout();
            if(u<=0)return s_TravelStart;
            if(u>=CosmicHierarchyShot.MaxU)return s_HoldStart;
            // 旅のクリップが表より短いときは、クリップの終わりの直前まで(その先の u は再生では通らない)。
            return s_TravelStart+Math.Min(Inverse(s_TravelU,u,s_TravelSeconds),Math.Max(0,s_TravelClip-1e-6));
        }
        /// <summary>τ → 時刻(突入の中)。</summary>
        public static double SecondsAtTau(double tau){
            if(!double.IsFinite(tau))throw new ArgumentOutOfRangeException(nameof(tau));
            EnsureTables();
            EnsureLayout();
            if(tau<=0)return s_PlungeStart;
            return s_PlungeStart+Math.Min(Inverse(s_PlungeTau,Math.Min(tau,CosmicPlungeTrajectory.Default.Duration),s_PlungeSeconds),Math.Max(0,s_PlungeClip-1e-6));
        }

        /// <summary>時刻の段階。</summary>
        public enum Phase{Opening,Travel,Hold,Plunge,Black}
        /// <summary>Timeline の有効なクリップから段階を求める。知らない識別子は false。</summary>
        public static bool TryPhase(string clipId,out Phase phase){
            switch(clipId){
                case OpeningId:phase=Phase.Opening;return true;
                case TravelId:phase=Phase.Travel;return true;
                case HoldId:phase=Phase.Hold;return true;
                case PlungeId:phase=Phase.Plunge;return true;
                case BlackId:phase=Phase.Black;return true;
                default:phase=Phase.Opening;return false;
            }
        }

        /// <summary>
        /// 時刻(1周の中) → 段階・u・τ・暗転の経過秒(今の並び)。Timeline を通さない同じ式。
        /// クリップの間の隙間は前の段階の終わりのまま(旅の後は u = 旅のクリップの終わりの値、突入の後は τ = 突入のクリップの終わりの値)。
        /// </summary>
        public static Phase Evaluate(double seconds,out double u,out double tau,out double black){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            EnsureLayout();
            u=0;tau=0;black=0;
            if(seconds<s_TravelStart)return Phase.Opening;
            if(seconds<s_HoldStart){u=TravelU(Math.Min(seconds-s_TravelStart,s_TravelClip));return Phase.Travel;}
            u=CosmicHierarchyShot.MaxU;
            if(seconds<s_PlungeStart)return Phase.Hold;
            if(seconds<s_BlackStart){tau=PlungeTau(Math.Min(seconds-s_PlungeStart,s_PlungeClip));return Phase.Plunge;}
            tau=PlungeTau(s_PlungeClip);black=Math.Min(seconds-s_BlackStart,s_BlackClip);
            return Phase.Black;
        }

        private static double Lookup(double[] table,double seconds,double end){
            if(!(seconds>0))return table[0];
            double index=seconds/StepSeconds;
            if(index>=table.Length-1)return end;
            int i=(int)index;double f=index-i;
            return Math.Min(end,table[i]+(table[i+1]-table[i])*f);
        }
        /// <summary>単調に増える表の逆引き(表の値 → 秒)。</summary>
        private static double Inverse(double[] table,double value,double total){
            int lo=0,hi=table.Length-1;
            if(value>=table[hi])return total;
            while(hi-lo>1){int mid=(lo+hi)>>1;if(table[mid]<=value)lo=mid;else hi=mid;}
            double span=table[hi]-table[lo];
            double f=span>0?(value-table[lo])/span:0;
            return Math.Min(total,(lo+f)*StepSeconds);
        }

        private static void EnsureLayout(){
            if(s_Layout)return;
            if(!TryUse(Clips(),out string error))throw new InvalidOperationException("The default CosmicHierarchy clips are invalid: "+error);
        }

        private static void EnsureTables(){
            if(s_TravelU!=null)return;
            // 旅: 以前の Advance と同じ式。始めの静止の間は速さ 0、その後は場面の秒数の逆数へ時定数で寄せる。
            double h=StepSeconds,blend=1-Math.Exp(-h/CosmicHierarchyDirector.PaceSmoothingSeconds),max=CosmicHierarchyShot.MaxU;
            var travel=new List<double>{0};double u=0,pace=0;
            while(u<max){
                double target=1/CosmicHierarchyShot.SegmentSeconds((int)Math.Floor(u),CosmicHierarchyDirector.SegmentSeconds);
                pace+=(target-pace)*blend;
                double next=u+pace*h;
                if(next>=max){s_TravelSeconds=(travel.Count-1+(max-u)/(next-u))*h;travel.Add(max);break;}
                u=next;travel.Add(u);
                if(travel.Count>50_000_000)throw new InvalidOperationException("CosmicHierarchy travel table does not reach the last scene.");
            }
            // 突入: 以前の AdvancePlunge と同じ式。
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;double duration=trajectory.Duration,rs=CosmicHierarchyDirector.RsOverC;
            var plunge=new List<double>{0};double tau=0;
            while(tau<duration){
                double next=tau+h/rs*CosmicPlungeTrajectory.PlaybackRate(trajectory.At(tau).Radius);
                if(next>=duration){s_PlungeSeconds=(plunge.Count-1+(duration-tau)/(next-tau))*h;plunge.Add(duration);break;}
                tau=next;plunge.Add(tau);
                if(plunge.Count>50_000_000)throw new InvalidOperationException("CosmicHierarchy plunge table does not reach its end.");
            }
            s_PlungeTau=plunge.ToArray();s_TravelU=travel.ToArray();
        }
    }
}
