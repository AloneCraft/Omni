using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.Sequencer.Path;

namespace Omni.Moon{
    /// <summary>
    /// 月の周回の台本(<see cref="MoonOrbitTour.Route"/>)を、Logical の Timeline のクリップに並べる。経由点の間の区間が 1 本のクリップで、
    /// 識別子は「leg:番号 区間の始めの経由点の名前」(Timeline ウィンドウにもこの名前で出る)。
    /// <para>
    /// 時刻の正本は台本(経由点の秒)。クリップは区間の並びを見せ、受け手(<see cref="MoonOrbitTour"/>)へ「どの区間の、何秒目か」を渡すだけで、
    /// 姿勢の式(経由点の間のなめらかな内挿、<see cref="MoonTourMath.Evaluate"/>)は持たない。
    /// </para>
    /// </summary>
    public static class MoonTourTimeline{
        public const string LegPrefix="leg:";

        /// <summary>区間の数(経由点の数 − 1)。</summary>
        public static int LegCount=>MoonOrbitTour.Route.Length-1;

        /// <summary>区間 index のクリップの識別子。</summary>
        public static string LegId(int index){
            if(index<0||index>=LegCount)throw new ArgumentOutOfRangeException(nameof(index));
            return LegPrefix+index.ToString(CultureInfo.InvariantCulture)+" "+MoonOrbitTour.Route[index].Name;
        }

        /// <summary>Timeline に並べるクリップ。区間 i は経由点 i の秒から経由点 i+1 の秒まで。</summary>
        public static List<LogicalTimelineClipSpec> Clips(){
            var route=MoonOrbitTour.Route;
            var clips=new List<LogicalTimelineClipSpec>(LegCount);
            for(int i=0;i<LegCount;i++){clips.Add(new LogicalTimelineClipSpec(LegId(i),route[i].Seconds,route[i+1].Seconds-route[i].Seconds));}
            return clips;
        }

        /// <summary>有効なクリップから、経路の始まりからの秒を求める。知らない識別子は false。</summary>
        public static bool TryRouteSeconds(in LogicalTimelineSample sample,out double seconds){
            seconds=0;
            if(!TryLegIndex(sample.ClipId,out int index)){return false;}
            var route=MoonOrbitTour.Route;
            double length=route[index+1].Seconds-route[index].Seconds;
            seconds=route[index].Seconds+Math.Clamp(sample.ClipSeconds,0,length);
            return true;
        }

        /// <summary>識別子から区間の番号を読む。番号と名前の両方が台本と合うときだけ true。</summary>
        public static bool TryLegIndex(string clipId,out int index){
            index=-1;
            if(clipId==null||!clipId.StartsWith(LegPrefix,StringComparison.Ordinal)){return false;}
            int space=clipId.IndexOf(' ',LegPrefix.Length);
            if(space<0||!int.TryParse(clipId.AsSpan(LegPrefix.Length,space-LegPrefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out int parsed)){return false;}
            if(parsed<0||parsed>=LegCount||!string.Equals(clipId,LegId(parsed),StringComparison.Ordinal)){return false;}
            index=parsed;return true;
        }
    }
}
