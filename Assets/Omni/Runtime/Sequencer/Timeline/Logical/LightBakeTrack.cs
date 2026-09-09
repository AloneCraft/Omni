using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Logical{
    /// <summary>
    /// ベイク済みLogical回転で<see cref="Light"/>を駆動するトラックです。
    /// <para>
    /// 光源の姿勢はカメラの向きから毎フレーム導出していましたが、演出が固定なら
    /// これも時刻の純関数です。焼いてしまえば、カメラのワールド論理姿勢を解決する
    /// 処理そのものが再生時から消えます。
    /// </para>
    /// </summary>
    [TrackClipType(typeof(Omni.Logical.PoseBakeClip))]
    [TrackBindingType(typeof(Light))]
    [TrackColor(0.94f,0.82f,0.36f)]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer.Timeline", sourceAssembly: null, sourceClassName: "LogicalLightBakeTrack")]
    public class LightBakeTrack:TrackAsset{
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

        /// <inheritdoc/>
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){
            foreach(TimelineClip clip in this.GetClips()){
                var asset=clip.asset as Omni.Logical.PoseBakeClip;
                if(asset==null){
                    continue;
                }

                asset.ClipStart=clip.start;
            }

            Playable mixer=this.CreateMixerPlayable(graph,inputCount,out Omni.Logical.BakeMixerBehaviour behaviour);
            if(behaviour!=null){
                behaviour.TrackChannelTargetPath=this.m_ChannelTargetPath;
                if(go!=null){
                    behaviour.Controller=go.GetComponent<Omni.Logical.BakePlaybackController>();
                }
            }

            return mixer;
        }

        /// <summary>
        /// ミキサーのPlayableを作ります。Profilerマーカーを足したい演出は、
        /// これをoverrideして派生ビヘイビアを返します。
        /// </summary>
        /// <param name="graph">再生グラフ。</param>
        /// <param name="inputCount">クリップ数。</param>
        /// <param name="behaviour">生成したミキサーのビヘイビア。</param>
        protected virtual Playable CreateMixerPlayable(
            PlayableGraph graph,int inputCount,out Omni.Logical.BakeMixerBehaviour behaviour){
            ScriptPlayable<Omni.Logical.LightBakeMixerBehaviour> playable=
                ScriptPlayable<Omni.Logical.LightBakeMixerBehaviour>.Create(graph,inputCount);
            behaviour=playable.GetBehaviour();
            return playable;
        }
    }
}
