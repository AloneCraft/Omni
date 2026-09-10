using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.EarthToMoon{
    /// <summary>TimelineのScrubで字幕時刻を復元する、EarthToMoon専用の表示トラックです。</summary>
    [TrackBindingType(typeof(EarthToMoonDirector))]
    [TrackClipType(typeof(EarthToMoonPresentationPlayableClip))]
    [TrackColor(0.2f,0.8f,0.7f)]
    public sealed class EarthToMoonPresentationTrack:TrackAsset{
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){return ScriptPlayable<EarthToMoonPresentationMixer>.Create(graph,inputCount);}
    }
    public sealed class EarthToMoonPresentationMixer:PlayableBehaviour{}
}
