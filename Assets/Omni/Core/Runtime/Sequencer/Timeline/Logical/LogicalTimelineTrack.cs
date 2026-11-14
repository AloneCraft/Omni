using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>
    /// Logical 座標のデモの再生位置を、受け手(<see cref="ILogicalTimelineSink"/> を実装した MonoBehaviour)へ渡すトラック。
    /// <para>
    /// 書き込み先(Logical の Transform、shader の値、場面の有効化)を直接書かない。各デモの今の書き手が、
    /// 受け取った時刻で自分の評価を行って書く。SolarSystem ではカメラ制御の状態(モード・追従・天体固定)が書き手なので、
    /// ここで Transform を書くとクリップの終わりで状態が古い値へ戻る。
    /// </para>
    /// <para>
    /// 時刻は <see cref="LogicalTimelineClock"/> が持ち、<see cref="LogicalTimelineDriver"/> が
    /// <c>PlayableDirector</c>(手動更新)へ渡して評価する。Timeline はクリップを並べる殻として使う。
    /// </para>
    /// </summary>
    [TrackClipType(typeof(LogicalTimelineClip))]
    [TrackBindingType(typeof(MonoBehaviour))]
    [TrackColor(0.36f,0.74f,0.52f)]
    public class LogicalTimelineTrack:TrackAsset{
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){
            // ミキサーはクリップ内の経過時刻しか受け取れないので、シーケンス時刻へ戻すための開始時刻を先に書く。
            foreach(TimelineClip clip in this.GetClips()){
                if(clip.asset is LogicalTimelineClip asset){asset.ClipStart=clip.start;asset.ClipDuration=clip.duration;}
            }
            return ScriptPlayable<LogicalTimelineMixerBehaviour>.Create(graph,inputCount);
        }

        /// <summary>プレビュー(スクラブ)で受け手が書き換える値を登録する。標準のトラックと同じく、プレビューを終えると元の値へ戻る。</summary>
        public override void GatherProperties(PlayableDirector director,IPropertyCollector driver){
            LogicalTimelinePreview.Gather(this,director,driver);
            base.GatherProperties(director,driver);
        }
    }

    /// <summary>
    /// 重みが最大のクリップを1本選び、シーケンス時刻とクリップ内時刻を受け手へ渡す。
    /// 受け手が無い・<see cref="ILogicalTimelineSink"/> を実装しないバインドでは何もしない。
    /// </summary>
    public class LogicalTimelineMixerBehaviour:PlayableBehaviour{
        /// <summary>直近に受け手へ渡したクリップ(診断・テスト用)。無ければ null。</summary>
        public string LastClipId{get;private set;}
        // 最後に評価した結び先(グラフが壊されたときにプレビューの終わりを知らせる)。
        private object m_Bound;

        public override void OnPlayableDestroy(Playable playable){var bound=this.m_Bound;this.m_Bound=null;LogicalTimelinePreview.End(bound);}

        public override void ProcessFrame(Playable playable,FrameData info,object playerData){
            this.m_Bound=playerData;
            var sink=playerData as ILogicalTimelineSink;
            int count=playable.GetInputCount();
            float best=0;LogicalTimelineClipBehaviour chosen=null;double clipSeconds=0;
            for(int i=0;i<count;i++){
                float weight=playable.GetInputWeight(i);
                if(weight<=best)continue;
                var input=playable.GetInput(i);
                if(!input.IsValid())continue;
                var behaviour=((ScriptPlayable<LogicalTimelineClipBehaviour>)input).GetBehaviour();
                if(behaviour==null)continue;
                best=weight;chosen=behaviour;clipSeconds=input.GetTime();
            }
            double sequence=playable.GetGraph().GetRootPlayable(0).GetTime();
            if(chosen==null){this.LastClipId=null;sink?.PresentNone(sequence);return;}
            this.LastClipId=chosen.ClipId;
            sink?.Present(new LogicalTimelineSample(chosen.ClipId,chosen.ClipStart+clipSeconds,clipSeconds,chosen.ClipDuration,best));
        }
    }
}
