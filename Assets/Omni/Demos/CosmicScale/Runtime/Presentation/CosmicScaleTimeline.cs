using System;
using System.Collections.Generic;
using Omni.Sequencer.Path;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale の自動再生の台本。始めの静止 → 各段 → 終わりの静止、を Timeline のクリップに並べ、時刻(秒) → 再生位置 u を求める。
    /// <para>
    /// 段ごとの秒数(<see cref="CosmicMoonApproach.SegmentSecondsAt"/>)は段の中で一定なので、時刻 → u は区分的に直線で、
    /// 前のフレームからの積み上げに依存しない(同じ時刻へ通しで着いても Seek で飛んでも同じ u になる)。
    /// 以前の監督クラスは毎フレーム dt/段の秒数 を足していたため、段の境とフレーム時間でわずかに揺れていた。
    /// </para>
    /// </summary>
    public static class CosmicScaleTimeline{
        public const string OpeningId="opening",EndingId="ending",SegmentPrefix="segment:";
        private static string[] s_SegmentIds;
        private static Dictionary<string,int> s_SegmentIndex;

        /// <summary>段の数(u = 0 から <see cref="CosmicShot.MaxU"/> までの区間の数)。</summary>
        public static int SegmentCount=>(int)Math.Round(CosmicShot.MaxU);
        /// <summary>段 i(u ∈ [i, i+1))の秒数。</summary>
        public static double SegmentDuration(int index){
            if(index<0||index>=SegmentCount)throw new ArgumentOutOfRangeException(nameof(index));
            return CosmicMoonApproach.SegmentSecondsAt(index);
        }
        /// <summary>u = 0 から動き始める時刻(始めの静止の終わり)。</summary>
        public static double PlaybackStart=>CosmicScaleDirector.OpeningHoldSeconds;
        /// <summary>u = MaxU に着く時刻(終わりの静止の始まり)。</summary>
        public static double EndingStart{get{double t=PlaybackStart;for(int i=0;i<SegmentCount;i++)t+=SegmentDuration(i);return t;}}
        /// <summary>1周の長さ。終わりの静止の後は最初へ戻る(展示用のループ)。</summary>
        public static double Duration=>EndingStart+CosmicScaleDirector.EndingHoldSeconds;

        public static string SegmentId(int index){EnsureIds();return s_SegmentIds[index];}

        /// <summary>Timeline に並べるクリップ。</summary>
        public static List<LogicalTimelineClipSpec> Clips(){
            var clips=new List<LogicalTimelineClipSpec>(SegmentCount+2){new LogicalTimelineClipSpec(OpeningId,0,PlaybackStart)};
            double t=PlaybackStart;
            for(int i=0;i<SegmentCount;i++){double d=SegmentDuration(i);clips.Add(new LogicalTimelineClipSpec(SegmentId(i),t,d));t+=d;}
            clips.Add(new LogicalTimelineClipSpec(EndingId,t,CosmicScaleDirector.EndingHoldSeconds));
            return clips;
        }

        /// <summary>Timeline のミキサーが渡した有効なクリップから u を求める。知らない識別子は false。</summary>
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

        /// <summary>時刻(秒、1周の中) → u。Timeline を通さない同じ式(試験と、Timeline が無いときの確認用)。</summary>
        public static double UAtSeconds(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            double t=seconds-PlaybackStart;
            if(t<=0)return 0;
            for(int i=0;i<SegmentCount;i++){double d=SegmentDuration(i);if(t<d)return i+t/d;t-=d;}
            return CosmicShot.MaxU;
        }

        /// <summary>
        /// u → 時刻。u = 0 は動き始める時刻(始めの静止は含まない。Seek の後はすぐ進む)、u = MaxU は終わりの静止の始まり。
        /// 始めの静止から再生し直すときは 0 秒へ Seek する。
        /// </summary>
        public static double SecondsAt(double u){
            if(!double.IsFinite(u))throw new ArgumentOutOfRangeException(nameof(u));
            u=Math.Clamp(u,0,CosmicShot.MaxU);
            double t=PlaybackStart;int whole=(int)Math.Floor(u);
            for(int i=0;i<whole&&i<SegmentCount;i++)t+=SegmentDuration(i);
            if(whole<SegmentCount)t+=(u-whole)*SegmentDuration(whole);
            return t;
        }

        private static void EnsureIds(){
            int count=SegmentCount;
            if(s_SegmentIds!=null&&s_SegmentIds.Length==count)return;
            s_SegmentIds=new string[count];s_SegmentIndex=new Dictionary<string,int>(count,StringComparer.Ordinal);
            for(int i=0;i<count;i++){s_SegmentIds[i]=SegmentPrefix+i.ToString(System.Globalization.CultureInfo.InvariantCulture);s_SegmentIndex[s_SegmentIds[i]]=i;}
        }
    }
}
