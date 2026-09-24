using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.EarthToMoon2{
    /// <summary>TimelineのScrubで字幕時刻を復元する、EarthToMoon2専用の表示トラックです。</summary>
    [TrackBindingType(typeof(EarthToMoon2Director))]
    [TrackClipType(typeof(EarthToMoon2PresentationPlayableClip))]
    [TrackColor(0.2f,0.8f,0.7f)]
    public sealed class EarthToMoon2PresentationTrack:TrackAsset{
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){return ScriptPlayable<EarthToMoon2PresentationMixer>.Create(graph,inputCount);}
    }
    public sealed class EarthToMoon2PresentationMixer:PlayableBehaviour{}
}
