using Omni.Core;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Logical{
    /// <summary>
    /// ベイク済みLogical姿勢で<see cref="Omni.Logical.Transform"/>を駆動するトラックです。
    /// <para>
    /// Timeline標準のAnimationTrackは使えません。あちらはUnity Transformを直接書くため、
    /// 「LogicalTransformがTransformの唯一の書き手」という不変条件を壊し、
    /// 巨大座標では姿勢がfloatへ丸められて論理値と食い違うためです。
    /// </para>
    /// </summary>
    [TrackClipType(typeof(Omni.Logical.PoseBakeClip))]
    [TrackBindingType(typeof(Omni.Logical.Transform))]
    [TrackColor(0.32f,0.62f,0.86f)]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer.Timeline", sourceAssembly: null, sourceClassName: "LogicalPoseBakeTrack")]
    public class PoseBakeTrack:TrackAsset{
        [SerializeField]private string m_ChannelTargetPath="";

        /// <summary>このトラックが駆動するチャンネル識別子。</summary>
        public string ChannelTargetPath{
            get{
                return this.m_ChannelTargetPath;
            }
            set{
                this.m_ChannelTargetPath=value;
            }
        }

        /// <summary>
        /// プレビュー(スクラブ)で書き換える Logical Transform と、それが書く Unity の Transform を登録します。
        /// 標準の Animation トラックと同じく、プレビューを終えると元の値へ戻り、Scene も「変更あり」になりません。
        /// </summary>
        public override void GatherProperties(PlayableDirector director,IPropertyCollector driver){
            if(director!=null&&director.GetGenericBinding(this) is Omni.Logical.Transform logical){
                Omni.Sequencer.Path.LogicalTimelinePreview.AddLogicalTransform(driver,logical);
            }
            base.GatherProperties(director,driver);
        }

        /// <inheritdoc/>
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){
            this.AssignClipStarts();
            Playable mixer=this.CreateMixerPlayable(graph,inputCount,out Omni.Logical.BakeMixerBehaviour behaviour);
            this.ConfigureMixer(behaviour,go);
            return mixer;
        }

        /// <summary>
        /// ミキサーのPlayableを作ります。Profilerマーカーを足したい演出は、
        /// これをoverrideして派生ビヘイビアを返します。
        /// <para>
        /// ビヘイビアをoutで一緒に返すのは、<c>ScriptPlayable&lt;T&gt;</c>の型引数が
        /// <c>new()</c>制約を要求するため、抽象基底では取り出せないからです。
        /// 生成した側だけが具体型を知っているので、そこで取り出して渡します。
        /// </para>
        /// </summary>
        /// <param name="graph">再生グラフ。</param>
        /// <param name="inputCount">クリップ数。</param>
        /// <param name="behaviour">生成したミキサーのビヘイビア。</param>
        protected virtual Playable CreateMixerPlayable(
            PlayableGraph graph,int inputCount,out Omni.Logical.BakeMixerBehaviour behaviour){
            ScriptPlayable<Omni.Logical.PoseBakeMixerBehaviour> playable=
                ScriptPlayable<Omni.Logical.PoseBakeMixerBehaviour>.Create(graph,inputCount);
            behaviour=playable.GetBehaviour();
            return playable;
        }

        /// <summary>
        /// クリップの開始時刻をクリップアセットへ書き戻します。
        /// <para>
        /// ベイクはシーケンス時刻で索引しますが、クリップのPlayableが返す時刻は
        /// クリップ内での経過時刻です。両者を足し合わせるために開始時刻が要ります。
        /// <c>CreateTrackMixer</c>はクリップのPlayable生成より前に呼ばれるので、
        /// ここで書けばクリップ側の<c>CreatePlayable</c>が読み取れます。
        /// </para>
        /// </summary>
        protected void AssignClipStarts(){
            foreach(TimelineClip clip in this.GetClips()){
                var asset=clip.asset as Omni.Logical.PoseBakeClip;
                if(asset==null){
                    continue;
                }

                asset.ClipStart=clip.start;
            }
        }

        /// <summary>
        /// ミキサーへ、切り替え判定に必要な参照を渡します。
        /// </summary>
        /// <param name="behaviour">生成したミキサーのビヘイビア。</param>
        /// <param name="go"><c>PlayableDirector</c>が付いているGameObject。</param>
        protected void ConfigureMixer(Omni.Logical.BakeMixerBehaviour behaviour,GameObject go){
            if(behaviour==null){
                return;
            }

            behaviour.TrackChannelTargetPath=this.m_ChannelTargetPath;
            if(go!=null){
                behaviour.Controller=go.GetComponent<Omni.Logical.BakePlaybackController>();
            }
        }
    }
}
