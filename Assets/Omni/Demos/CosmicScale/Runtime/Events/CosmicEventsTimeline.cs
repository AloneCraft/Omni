using System;
using System.Collections.Generic;
using Omni.Sequencer.Path;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicEvents の自動再生の台本。始めの静止 → 各場面 → 終わりの静止、を Timeline のクリップに並べ、
    /// 時刻(秒、1周の中) → 再生位置(全体の秒、<see cref="CosmicEventsScript"/> の位置)を求める。
    /// <para>
    /// クリップの並び(開始と長さ)の正本は、Timeline のアセット(<c>Timeline/CosmicEventsAutoplay.playable</c>)。監督クラスが
    /// <see cref="TryUse"/> でアセットの並びを使わせ、以後の時刻 ↔ 位置の対応はその並びから求める。場面のクリップの中は実時間のまま進み
    /// (標準の Animation クリップと同じ。クリップを場面より長くすると最後の姿で止まり、短くするとそこで切れる)、場面の間の隙間は前の場面の終わりのまま。
    /// コードの並び(<see cref="Clips"/>)は、アセットを最初に作るときと、まだアセットを読んでいないとき(テスト)の既定。
    /// 再生位置は時刻だけで決まり、通しで着いても Seek で飛んでも同じになる。
    /// </para>
    /// </summary>
    public static class CosmicEventsTimeline{
        public const string OpeningId="opening",EndingId="ending",ScenePrefix="scene:";
        private static string[] s_SceneIds;
        private static Dictionary<string,int> s_SceneIndex;
        // 今の並び(場面ごとのクリップの開始と長さ、終わりの静止の開始、全体の長さ)。null の間はコードの並び。
        private static double[] s_SceneStart,s_SceneDuration;
        private static double s_EndingStart,s_Duration;

        /// <summary>再生位置 0 から動き始める時刻(最初の場面のクリップの開始)。</summary>
        public static double PlaybackStart{get{EnsureLayout();return s_SceneStart[0];}}
        /// <summary>最後に着く時刻(終わりの静止の始まり)。</summary>
        public static double EndingStart{get{EnsureLayout();return s_EndingStart;}}
        /// <summary>1周の長さ(最後のクリップの終わり)。終わりの静止の後は最初へ戻る。</summary>
        public static double Duration{get{EnsureLayout();return s_Duration;}}

        public static string SceneId(int index){EnsureIds();return s_SceneIds[index];}

        /// <summary>コードの並び(既定)。アセットを最初に作るとき(CosmicScaleTimelineAuthoring)に使う。</summary>
        public static List<LogicalTimelineClipSpec> Clips(){
            double opening=CosmicEventsDirector.OpeningHoldSeconds,ending=opening+CosmicEventsScript.TotalSeconds;
            var clips=new List<LogicalTimelineClipSpec>(CosmicEventsScript.Count+2){new LogicalTimelineClipSpec(OpeningId,0,opening)};
            for(int i=0;i<CosmicEventsScript.Count;i++){
                clips.Add(new LogicalTimelineClipSpec(SceneId(i),opening+CosmicEventsScript.SceneStart(i),CosmicEventsScript.Scenes[i].Seconds));
            }
            clips.Add(new LogicalTimelineClipSpec(EndingId,ending,CosmicEventsDirector.EndingHoldSeconds));
            return clips;
        }

        /// <summary>
        /// アセットから読んだ並び(<see cref="LogicalTimelineDriver.TryReadClips"/>)を使う。始めの静止・全ての場面・終わりの静止がちょうど 1 本ずつ、
        /// 場面が台本の順に並び、終わりの静止が最後の場面の後にあること。外れたら false と理由を返し、今の並びは変えない。
        /// </summary>
        public static bool TryUse(IReadOnlyList<LogicalTimelineClipSpec> clips,out string error){
            if(clips==null){error="The clips are missing.";return false;}
            EnsureIds();
            int count=CosmicEventsScript.Count;
            var start=new double[count];var duration=new double[count];var seen=new bool[count];
            bool opening=false,ending=false;double endingStart=0,end=0;
            foreach(var clip in clips){
                end=Math.Max(end,clip.Start+clip.Duration);
                if(clip.ClipId==OpeningId){if(opening){error="Two opening clips.";return false;}opening=true;continue;}
                if(clip.ClipId==EndingId){if(ending){error="Two ending clips.";return false;}ending=true;endingStart=clip.Start;continue;}
                if(!s_SceneIndex.TryGetValue(clip.ClipId,out int i)){error="Unknown clip: "+clip.ClipId;return false;}
                if(seen[i]){error="Two clips for "+clip.ClipId;return false;}
                seen[i]=true;start[i]=clip.Start;duration[i]=clip.Duration;
            }
            if(!opening||!ending){error="The opening or the ending clip is missing.";return false;}
            for(int i=0;i<count;i++){
                if(!seen[i]){error="The clip "+SceneId(i)+" is missing.";return false;}
                if(i>0&&start[i]<start[i-1]+duration[i-1]-1e-9){error="The clip "+SceneId(i)+" starts before "+SceneId(i-1)+" ends.";return false;}
            }
            if(endingStart<start[count-1]+duration[count-1]-1e-9){error="The ending clip starts before the last scene ends.";return false;}
            s_SceneStart=start;s_SceneDuration=duration;s_EndingStart=endingStart;s_Duration=end;
            error=null;return true;
        }

        /// <summary>Timeline の有効なクリップから再生位置を求める。知らない識別子は false。場面の中は実時間(場面の秒で止まる)。</summary>
        public static bool TryPosition(in LogicalTimelineSample sample,out double position){
            position=0;
            if(sample.ClipId==OpeningId){position=0;return true;}
            if(sample.ClipId==EndingId){position=CosmicEventsScript.TotalSeconds;return true;}
            EnsureIds();
            if(sample.ClipId==null||!s_SceneIndex.TryGetValue(sample.ClipId,out int index))return false;
            position=ScenePosition(index,sample.ClipSeconds);
            return true;
        }

        /// <summary>時刻 → 再生位置(今の並び)。Timeline を通さない同じ式。</summary>
        public static double PositionAtSeconds(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            EnsureLayout();
            if(seconds>=s_EndingStart)return CosmicEventsScript.TotalSeconds;
            for(int i=CosmicEventsScript.Count-1;i>=0;i--){
                if(seconds<s_SceneStart[i])continue;
                return ScenePosition(i,Math.Min(seconds-s_SceneStart[i],s_SceneDuration[i]));
            }
            return 0;
        }

        /// <summary>
        /// 再生位置 → 時刻(今の並び)。位置 0 は動き始める時刻(Seek の後はすぐ進む)、最後は終わりの静止の始まり。始めの静止から再生し直すときは 0 秒へ。
        /// 場面のクリップが場面より短く、位置がクリップの外になるときは、クリップの終わりの直前。
        /// </summary>
        public static double SecondsAt(double position){
            if(!double.IsFinite(position))throw new ArgumentOutOfRangeException(nameof(position));
            EnsureLayout();
            position=Math.Clamp(position,0,CosmicEventsScript.TotalSeconds);
            if(position>=CosmicEventsScript.TotalSeconds)return s_EndingStart;
            int index=CosmicEventsScript.SceneAt(position,out _);
            double local=position-CosmicEventsScript.SceneStart(index);
            return s_SceneStart[index]+Math.Min(local,Math.Max(0,s_SceneDuration[index]-1e-6));
        }

        private static double ScenePosition(int index,double clipSeconds){
            double seconds=CosmicEventsScript.Scenes[index].Seconds;
            return Math.Min(CosmicEventsScript.TotalSeconds,CosmicEventsScript.SceneStart(index)+Math.Clamp(clipSeconds,0,seconds));
        }

        private static void EnsureLayout(){
            if(s_SceneStart!=null)return;
            if(!TryUse(Clips(),out string error))throw new InvalidOperationException("The default CosmicEvents clips are invalid: "+error);
        }

        private static void EnsureIds(){
            int count=CosmicEventsScript.Count;
            if(s_SceneIds!=null&&s_SceneIds.Length==count)return;
            s_SceneIds=new string[count];s_SceneIndex=new Dictionary<string,int>(count,StringComparer.Ordinal);
            for(int i=0;i<count;i++){s_SceneIds[i]=ScenePrefix+CosmicEventsScript.Scenes[i].Id;s_SceneIndex[s_SceneIds[i]]=i;}
        }
    }
}
