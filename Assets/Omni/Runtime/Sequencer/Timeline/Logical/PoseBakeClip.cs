using System;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Logical{
    /// <summary>
    /// ベイク済みLogical姿勢を1区間ぶん再生するクリップです。
    /// <para>
    /// クリップ自体はサンプルを持たず、シーケンス全体で1つの<see cref="Omni.Logical.PoseBake"/>を
    /// 指します。ショットごとにサンプル列を分割すると、境界でサンプルが二重に必要になり、
    /// クリップを動かすたびにベイク全体を作り直すことになるためです。クリップは
    /// 「シーケンス時刻のこの区間を、このチャンネルで駆動する」ことだけを持ちます。
    /// </para>
    /// </summary>
    [Serializable]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer.Timeline", sourceAssembly: null, sourceClassName: "LogicalPoseBakeClip")]
    public class PoseBakeClip:PlayableAsset,ITimelineClipAsset{
        [SerializeField]private Omni.Logical.PoseBake m_Bake;
        [SerializeField]private string m_ChannelTargetPath="";

        [NonSerialized]private double m_ClipStart;

        /// <summary>参照するベイクアセット。未設定ならリアルタイム経路へ倒れます。</summary>
        public Omni.Logical.PoseBake Bake{
            get{
                return this.m_Bake;
            }
            set{
                this.m_Bake=value;
            }
        }

        /// <summary>駆動対象のチャンネル識別子（"Camera" / "KeyLight" など）。</summary>
        public string ChannelTargetPath{
            get{
                return this.m_ChannelTargetPath;
            }
            set{
                this.m_ChannelTargetPath=value;
            }
        }

        /// <summary>
        /// このクリップがシーケンス上で始まる時刻（秒）。
        /// <see cref="Omni.Logical.PoseBakeTrack.CreateTrackMixer"/> が毎回書き込みます。
        /// クリップをドラッグしただけでベイクが無効にならないよう、シリアライズはしません。
        /// </summary>
        public double ClipStart{
            get{
                return this.m_ClipStart;
            }
            set{
                this.m_ClipStart=value;
            }
        }

        /// <summary>
        /// ブレンドもループも許可しません。ショット境界は「切り替わる」のが正しく、
        /// 2つのショットのカメラ姿勢を混ぜた中間姿勢には意味がないためです。
        /// </summary>
        public ClipCaps clipCaps{
            get{
                return ClipCaps.None;
            }
        }

        /// <inheritdoc/>
        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){
            ScriptPlayable<Omni.Logical.PoseBakeClipBehaviour> playable=
                ScriptPlayable<Omni.Logical.PoseBakeClipBehaviour>.Create(graph);
            Omni.Logical.PoseBakeClipBehaviour behaviour=playable.GetBehaviour();
            behaviour.Bake=this.m_Bake;
            behaviour.ChannelTargetPath=this.m_ChannelTargetPath;
            behaviour.ClipStart=this.m_ClipStart;
            return playable;
        }
    }
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer.Timeline", sourceAssembly: null, sourceClassName: "LogicalPoseBakeClipBehaviour")]

    /// <summary>
    /// クリップ1本ぶんの再生パラメータです。姿勢の適用はミキサー側が行います
    /// （バインド対象はミキサーの<c>playerData</c>にしか来ないため）。
    /// </summary>
    public class PoseBakeClipBehaviour:PlayableBehaviour{
        /// <summary>参照するベイクアセット。</summary>
        public Omni.Logical.PoseBake Bake;

        /// <summary>駆動対象のチャンネル識別子。</summary>
        public string ChannelTargetPath;

        /// <summary>このクリップがシーケンス上で始まる時刻（秒）。</summary>
        public double ClipStart;
    }
}
