using System;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>
    /// 「この区間は、この識別子の評価で再生する」ことだけを持つクリップ。
    /// 中身(経路の式、Cosmic 系の場面の式など)は受け手(<see cref="ILogicalTimelineSink"/>)が識別子から選ぶ。
    /// 経路は開始位置で変わるため焼き込まず、受け手が実行時に時刻→姿勢を求める。
    /// </summary>
    [Serializable]
    public class LogicalTimelineClip:PlayableAsset,ITimelineClipAsset{
        [SerializeField]private string m_ClipId="";
        [NonSerialized]private double m_ClipStart,m_ClipDuration;

        /// <summary>受け手が評価を選ぶ識別子。</summary>
        public string ClipId{get=>this.m_ClipId;set=>this.m_ClipId=value??"";}
        /// <summary>シーケンス上の開始時刻(秒)。トラックがミキサーを作るたびに書く。シリアライズしない。</summary>
        public double ClipStart{get=>this.m_ClipStart;set=>this.m_ClipStart=value;}
        /// <summary>シーケンス上の長さ(秒)。トラックがミキサーを作るたびに書く。</summary>
        public double ClipDuration{get=>this.m_ClipDuration;set=>this.m_ClipDuration=value;}

        /// <summary>
        /// ブレンドしない。2つの評価の出力(カメラ姿勢・shader の値・場面の有効化)を混ぜた中間には意味が無く、
        /// 各デモの見た目を変えないことを優先する。
        /// </summary>
        public ClipCaps clipCaps=>ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){
            var playable=ScriptPlayable<LogicalTimelineClipBehaviour>.Create(graph);
            var behaviour=playable.GetBehaviour();
            behaviour.ClipId=this.m_ClipId;behaviour.ClipStart=this.m_ClipStart;behaviour.ClipDuration=this.m_ClipDuration;
            return playable;
        }
    }

    /// <summary>クリップ1本ぶんの値。適用はミキサーが受け手へ渡す(バインド先はミキサーにしか来ない)。</summary>
    public class LogicalTimelineClipBehaviour:PlayableBehaviour{
        public string ClipId;
        public double ClipStart,ClipDuration;
    }
}
