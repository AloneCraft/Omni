using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>
    /// <see cref="LogicalKeyframeClip"/> を並べるトラック。結び先(<see cref="ILogicalKeyframeSink"/> の MonoBehaviour)へシーケンスの時刻を渡す。
    /// 結び先が <see cref="ILogicalTimelinePreview"/> なら、プレビューで書き換える値を登録してもらう(スクラブの後に元へ戻る)。
    /// </summary>
    [TrackClipType(typeof(LogicalKeyframeClip))]
    [TrackBindingType(typeof(MonoBehaviour))]
    [TrackColor(0.86f,0.62f,0.32f)]
    public class LogicalKeyframeTrack:TrackAsset{
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){
            return ScriptPlayable<LogicalKeyframeMixerBehaviour>.Create(graph,inputCount);
        }

        public override void GatherProperties(PlayableDirector director,IPropertyCollector driver){
            LogicalTimelinePreview.Gather(this,director,driver);
            base.GatherProperties(director,driver);
        }
    }

    /// <summary>有効なクリップがあれば、シーケンスの時刻を受け手へ渡す。</summary>
    public class LogicalKeyframeMixerBehaviour:PlayableBehaviour{
        // 最後に評価した結び先(グラフが壊されたときにプレビューの終わりを知らせる)。
        private object m_Bound;

        public override void OnPlayableDestroy(Playable playable){var bound=this.m_Bound;this.m_Bound=null;LogicalTimelinePreview.End(bound);}

        public override void ProcessFrame(Playable playable,FrameData info,object playerData){
            this.m_Bound=playerData;
            if(!(playerData is ILogicalKeyframeSink sink)){return;}
            double sequence=playable.GetGraph().GetRootPlayable(0).GetTime();
            bool active=false;
            for(int i=0;i<playable.GetInputCount();i++){if(playable.GetInputWeight(i)>0){active=true;break;}}
            if(active){sink.PresentKeyframes(sequence);}else{sink.PresentNoKeyframes(sequence);}
        }
    }

}
