using System;
using System.Collections.Generic;
using Omni.Sequencer.Path;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale の自動再生の台本。始めの静止 → 各段 → 終わりの静止、を Timeline のクリップに並べ、時刻(秒) → 再生位置 u を求める。
    /// <para>
    /// クリップの並び(開始と長さ)の正本は、Timeline のアセット(<c>Timeline/CosmicScaleAutoplay.playable</c>)。監督クラスが
    /// <see cref="TryUse"/> でアセットの並びを使わせ、以後の時刻 ↔ u の対応はその並びから求める(クリップを動かす・伸ばすと再生が変わる)。
    /// コードの並び(<see cref="Clips"/>)は、アセットを最初に作るときと、まだアセットを読んでいないとき(テスト)の既定。
    /// 段の中の時刻 → u は区分的に直線で、前のフレームからの積み上げに依存しない(通しで着いても Seek で飛んでも同じ u)。
    /// </para>
    /// </summary>
    public static class CosmicScaleTimeline{
        public const string OpeningId="opening",EndingId="ending",SegmentPrefix="segment:";
        private static string[] s_SegmentIds;
        private static Dictionary<string,int> s_SegmentIndex;
        // 今の並び(段ごとの開始と長さ、終わりの静止の開始、全体の長さ)。null の間はコードの並び。
        private static double[] s_SegmentStart,s_SegmentDuration;
        private static double s_EndingStart,s_Duration;

        /// <summary>段の数(u = 0 から <see cref="CosmicShot.MaxU"/> までの区間の数)。</summary>
        public static int SegmentCount=>(int)Math.Round(CosmicShot.MaxU);
        /// <summary>段 i(u ∈ [i, i+1))の秒数(今の並び)。</summary>
        public static double SegmentDuration(int index){
            if(index<0||index>=SegmentCount)throw new ArgumentOutOfRangeException(nameof(index));
            EnsureLayout();return s_SegmentDuration[index];
        }
        /// <summary>u = 0 から動き始める時刻(最初の段の開始)。</summary>
        public static double PlaybackStart{get{EnsureLayout();return s_SegmentStart[0];}}
        /// <summary>終わりの静止の始まり。</summary>
        public static double EndingStart{get{EnsureLayout();return s_EndingStart;}}
        /// <summary>1周の長さ(最後のクリップの終わり)。終わりの静止の後は最初へ戻る(展示用のループ)。</summary>
        public static double Duration{get{EnsureLayout();return s_Duration;}}

        public static string SegmentId(int index){EnsureIds();return s_SegmentIds[index];}

        /// <summary>コードの並び(既定)。アセットを最初に作るとき(CosmicScaleTimelineAuthoring)に使う。</summary>
        public static List<LogicalTimelineClipSpec> Clips(){
            double opening=CosmicScaleDirector.OpeningHoldSeconds;
            var clips=new List<LogicalTimelineClipSpec>(SegmentCount+2){new LogicalTimelineClipSpec(OpeningId,0,opening)};
            double t=opening;
            for(int i=0;i<SegmentCount;i++){double d=CosmicMoonApproach.SegmentSecondsAt(i);clips.Add(new LogicalTimelineClipSpec(SegmentId(i),t,d));t+=d;}
            clips.Add(new LogicalTimelineClipSpec(EndingId,t,CosmicScaleDirector.EndingHoldSeconds));
            return clips;
        }

        /// <summary>
        /// アセットから読んだ並び(<see cref="LogicalTimelineDriver.TryReadClips"/>)を使う。始めの静止・全ての段・終わりの静止がちょうど 1 本ずつ、
        /// 段が順に並び、終わりの静止が最後の段の後にあること。外れたら false と理由を返し、今の並びは変えない。
        /// </summary>
        public static bool TryUse(IReadOnlyList<LogicalTimelineClipSpec> clips,out string error){
            if(clips==null){error="The clips are missing.";return false;}
            EnsureIds();
            int count=SegmentCount;
            var start=new double[count];var duration=new double[count];var seen=new bool[count];
            bool opening=false,ending=false;double endingStart=0,end=0;
            foreach(var clip in clips){
                end=Math.Max(end,clip.Start+clip.Duration);
                if(clip.ClipId==OpeningId){if(opening){error="Two opening clips.";return false;}opening=true;continue;}
                if(clip.ClipId==EndingId){if(ending){error="Two ending clips.";return false;}ending=true;endingStart=clip.Start;continue;}
                if(!s_SegmentIndex.TryGetValue(clip.ClipId,out int i)){error="Unknown clip: "+clip.ClipId;return false;}
                if(seen[i]){error="Two clips for "+clip.ClipId;return false;}
                seen[i]=true;start[i]=clip.Start;duration[i]=clip.Duration;
            }
            if(!opening||!ending){error="The opening or the ending clip is missing.";return false;}
            for(int i=0;i<count;i++){
                if(!seen[i]){error="The clip "+SegmentId(i)+" is missing.";return false;}
                if(i>0&&start[i]<start[i-1]+duration[i-1]-1e-9){error="The clip "+SegmentId(i)+" starts before "+SegmentId(i-1)+" ends.";return false;}
            }
            if(endingStart<start[count-1]+duration[count-1]-1e-9){error="The ending clip starts before the last segment ends.";return false;}
            s_SegmentStart=start;s_SegmentDuration=duration;s_EndingStart=endingStart;s_Duration=end;
            error=null;return true;
        }

        /// <summary>Timeline のミキサーが渡した有効なクリップから u を求める。知らない識別子は false。段の中は、クリップの長さに対する割合。</summary>
        public static bool TryU(in LogicalTimelineSample sample,out double u){
            u=0;
            if(sample.ClipId==OpeningId){u=0;return true;}
            if(sample.ClipId==EndingId){u=CosmicShot.MaxU;return true;}
            EnsureIds();
            if(sample.ClipId==null||!s_SegmentIndex.TryGetValue(sample.ClipId,out int index))return false;
            double fraction=sample.ClipDuration>0?Math.Clamp(sample.ClipSeconds/sample.ClipDuration,0,1):0;
            u=Math.Min(CosmicShot.MaxU,index+fraction);
            return true;
        }

        /// <summary>時刻(秒、1周の中) → u(今の並び)。段と段の間の隙間は、前の段の終わりのまま。Timeline を通さない同じ式(試験と Edit Mode の確認用)。</summary>
        public static double UAtSeconds(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            EnsureLayout();
            if(seconds<=s_SegmentStart[0])return 0;
            for(int i=0;i<SegmentCount;i++){
                if(seconds<s_SegmentStart[i])return i;
                double local=seconds-s_SegmentStart[i];
                if(local<s_SegmentDuration[i])return i+local/s_SegmentDuration[i];
            }
            return CosmicShot.MaxU;
        }

        /// <summary>
        /// u → 時刻(今の並び)。u = 0 は最初の段の開始(始めの静止は含まない。Seek の後はすぐ進む)、u = MaxU は最後の段の終わり。
        /// 始めの静止から再生し直すときは 0 秒へ Seek する。
        /// </summary>
        public static double SecondsAt(double u){
            if(!double.IsFinite(u))throw new ArgumentOutOfRangeException(nameof(u));
            EnsureLayout();
            u=Math.Clamp(u,0,CosmicShot.MaxU);
            int last=SegmentCount-1;
            int whole=Math.Min((int)Math.Floor(u),last);
            return s_SegmentStart[whole]+(u-whole)*s_SegmentDuration[whole];
        }

        private static void EnsureLayout(){
            if(s_SegmentStart!=null)return;
            if(!TryUse(Clips(),out string error))throw new InvalidOperationException("The default CosmicScale clips are invalid: "+error);
        }

        private static void EnsureIds(){
            int count=SegmentCount;
            if(s_SegmentIds!=null&&s_SegmentIds.Length==count)return;
            s_SegmentIds=new string[count];s_SegmentIndex=new Dictionary<string,int>(count,StringComparer.Ordinal);
            for(int i=0;i<count;i++){s_SegmentIds[i]=SegmentPrefix+i.ToString(System.Globalization.CultureInfo.InvariantCulture);s_SegmentIndex[s_SegmentIds[i]]=i;}
        }
    }
}
