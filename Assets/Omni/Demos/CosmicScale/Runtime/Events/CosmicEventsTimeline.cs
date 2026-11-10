using System;
using System.Collections.Generic;
using Omni.Sequencer.Path;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicEvents の自動再生の台本。始めの静止 → 各場面 → 終わりの静止、を Timeline のクリップに並べ、
    /// 時刻(秒、1周の中) → 再生位置(全体の秒、<see cref="CosmicEventsScript"/> の位置)を求める。
    /// 再生位置は時刻だけで決まり、通しで着いても Seek で飛んでも同じになる。
    /// </summary>
    public static class CosmicEventsTimeline{
        public const string OpeningId="opening",EndingId="ending",ScenePrefix="scene:";
        private static string[] s_SceneIds;
        private static Dictionary<string,int> s_SceneIndex;

        /// <summary>再生位置 0 から動き始める時刻(始めの静止の終わり)。</summary>
        public static double PlaybackStart=>CosmicEventsDirector.OpeningHoldSeconds;
        /// <summary>最後に着く時刻(終わりの静止の始まり)。</summary>
        public static double EndingStart=>PlaybackStart+CosmicEventsScript.TotalSeconds;
        /// <summary>1周の長さ。終わりの静止の後は最初へ戻る。</summary>
        public static double Duration=>EndingStart+CosmicEventsDirector.EndingHoldSeconds;

        public static string SceneId(int index){EnsureIds();return s_SceneIds[index];}

        public static List<LogicalTimelineClipSpec> Clips(){
            var clips=new List<LogicalTimelineClipSpec>(CosmicEventsScript.Count+2){new LogicalTimelineClipSpec(OpeningId,0,PlaybackStart)};
            for(int i=0;i<CosmicEventsScript.Count;i++){
                clips.Add(new LogicalTimelineClipSpec(SceneId(i),PlaybackStart+CosmicEventsScript.SceneStart(i),CosmicEventsScript.Scenes[i].Seconds));
            }
            clips.Add(new LogicalTimelineClipSpec(EndingId,EndingStart,CosmicEventsDirector.EndingHoldSeconds));
            return clips;
        }

        /// <summary>Timeline の有効なクリップから再生位置を求める。知らない識別子は false。</summary>
        public static bool TryPosition(in LogicalTimelineSample sample,out double position){
            position=0;
            if(sample.ClipId==OpeningId){position=0;return true;}
            if(sample.ClipId==EndingId){position=CosmicEventsScript.TotalSeconds;return true;}
            EnsureIds();
            if(sample.ClipId==null||!s_SceneIndex.TryGetValue(sample.ClipId,out int index))return false;
            double seconds=CosmicEventsScript.Scenes[index].Seconds;
            position=Math.Min(CosmicEventsScript.TotalSeconds,CosmicEventsScript.SceneStart(index)+Math.Clamp(sample.ClipSeconds,0,seconds));
            return true;
        }

        /// <summary>時刻 → 再生位置。Timeline を通さない同じ式。</summary>
        public static double PositionAtSeconds(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            return Math.Clamp(seconds-PlaybackStart,0,CosmicEventsScript.TotalSeconds);
        }

        /// <summary>再生位置 → 時刻。位置 0 は動き始める時刻(Seek の後はすぐ進む)、最後は終わりの静止の始まり。始めの静止から再生し直すときは 0 秒へ。</summary>
        public static double SecondsAt(double position){
            if(!double.IsFinite(position))throw new ArgumentOutOfRangeException(nameof(position));
            return PlaybackStart+Math.Clamp(position,0,CosmicEventsScript.TotalSeconds);
        }

        private static void EnsureIds(){
            int count=CosmicEventsScript.Count;
            if(s_SceneIds!=null&&s_SceneIds.Length==count)return;
            s_SceneIds=new string[count];s_SceneIndex=new Dictionary<string,int>(count,StringComparer.Ordinal);
            for(int i=0;i<count;i++){s_SceneIds[i]=ScenePrefix+CosmicEventsScript.Scenes[i].Id;s_SceneIndex[s_SceneIds[i]]=i;}
        }
    }
}
