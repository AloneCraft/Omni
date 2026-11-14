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

        /// <summary>
        /// Timeline の時刻 <paramref name="seconds"/> の、チャンネル <paramref name="channelPath"/> の姿勢を、アセットの焼き込みから読む(再生と同じ時刻の対応)。
        /// その時刻に有効な焼き込みのクリップ(最初に見つかったもの)のクリップの中の時刻 = (seconds − start) × timeScale + clipIn で読む。
        /// 有効なクリップが無い・焼き込みが検証を通らない・チャンネルが無いときは false と理由を返す。Play の外(先読み・代わりの姿勢)から使う。
        /// </summary>
        public static bool TrySamplePose(
            TimelineAsset timeline,string channelPath,double seconds,
            string expectedSceneGuid,string expectedSourceGuid,string expectedContentHash,
            out Omni.Logical.Position3 position,out Omni.Logical.Quaternion rotation,out Omni.Logical.PoseBakeRejection rejection){
            position=Omni.Logical.Position3.Zero;rotation=Omni.Logical.Quaternion.Identity;rejection=Omni.Logical.PoseBakeRejection.TimeOutOfRange;
            if(timeline==null){rejection=Omni.Logical.PoseBakeRejection.MissingAsset;return false;}
            foreach(TrackAsset output in timeline.GetOutputTracks()){
                if(!(output is PoseBakeTrack track)){continue;}
                foreach(TimelineClip clip in track.GetClips()){
                    if(!(clip.asset is Omni.Logical.PoseBakeClip asset)||seconds<clip.start||seconds>=clip.end){continue;}
                    Omni.Logical.PoseBake bake=asset.Bake;
                    if(bake==null){rejection=Omni.Logical.PoseBakeRejection.MissingAsset;return false;}
                    if(!bake.TryValidate(expectedSceneGuid,expectedSourceGuid,expectedContentHash,out rejection)){return false;}
                    string path=string.IsNullOrEmpty(channelPath)?asset.ChannelTargetPath:channelPath;
                    if(string.IsNullOrEmpty(path)){path=track.ChannelTargetPath;}
                    if(!bake.TryGetChannel(path,out Omni.Logical.PoseBakeChannel channel)){rejection=Omni.Logical.PoseBakeRejection.ChannelUnavailable;return false;}
                    double local=(seconds-clip.start)*clip.timeScale+clip.clipIn;
                    if(!Omni.Logical.PoseBakeSampler.TryResolveSample(bake,bake.StartTimeSeconds+local,out int index,out int next,out Omni.Logical.Scalar fraction,out rejection)){return false;}
                    if(!Omni.Logical.PoseBakeSampler.TrySamplePosition(channel,index,next,fraction,out position)||
                       !Omni.Logical.PoseBakeSampler.TrySampleRotation(channel,index,next,fraction,out rotation)){rejection=Omni.Logical.PoseBakeRejection.InterpolationFailed;return false;}
                    rejection=Omni.Logical.PoseBakeRejection.None;return true;
                }
            }
            return false;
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
        /// クリップの開始時刻をクリップアセットへ書き戻します(診断用)。
        /// 焼き込みはクリップの中の時刻で読む(標準のクリップと同じ。<see cref="TrySamplePose"/>)ので、再生には使いません。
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
