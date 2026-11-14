using System.Collections.Generic;
using UnityEngine.Timeline;

namespace Omni.Asteria{
    /// <summary>物語のショットのクリップを並べるトラック。時刻は語りの時計が持ち、監督クラスがアセットのショットの並びを読む(<see cref="TryRead"/>)。</summary>
    [TrackClipType(typeof(AsteriaStoryShotClip))]
    [TrackBindingType(typeof(AsteriaStoryDirector))]
    [TrackColor(0.72f,0.48f,0.86f)]
    public sealed class AsteriaStoryShotTrack:TrackAsset{
        /// <summary>
        /// Timeline のアセットからショットの並びを読む(開始の順。各ショットの複製の開始と終了は、クリップの開始と終わり)。
        /// ショットのトラックがちょうど 1 本・クリップが 1 本以上・Clip In 0 と速さ 1・重ならないこと。外れたら false と理由を返す。
        /// </summary>
        public static bool TryRead(TimelineAsset timeline,out AsteriaStoryShot[] shots,out string error){
            shots=null;
            if(timeline==null){error="The story timeline asset is missing.";return false;}
            AsteriaStoryShotTrack track=null;
            foreach(TrackAsset output in timeline.GetOutputTracks()){
                if(!(output is AsteriaStoryShotTrack t)){continue;}
                if(track!=null){error="The story timeline has two shot tracks.";return false;}
                track=t;
            }
            if(track==null){error="The story timeline has no shot track.";return false;}
            var clips=new List<TimelineClip>(track.GetClips());
            if(clips.Count==0){error="The shot track has no clips.";return false;}
            clips.Sort((a,b)=>a.start.CompareTo(b.start));
            var list=new AsteriaStoryShot[clips.Count];
            for(int i=0;i<clips.Count;i++){
                TimelineClip clip=clips[i];
                if(!(clip.asset is AsteriaStoryShotClip asset)||asset.Shot==null){error="A shot clip has no shot: "+clip.displayName;return false;}
                if(clip.clipIn!=0||clip.timeScale!=1){error="The shot "+clip.displayName+" uses Clip In or speed, which shots do not support.";return false;}
                AsteriaStoryShot shot=asset.Shot.Clone();
                shot.Start=clip.start;shot.End=clip.end;
                list[i]=shot;
            }
            for(int i=1;i<list.Length;i++){
                if(list[i].Start<list[i-1].End-1e-9){error="The shot "+list[i].Name+" starts before "+list[i-1].Name+" ends.";return false;}
            }
            shots=list;error=null;return true;
        }
    }
}
