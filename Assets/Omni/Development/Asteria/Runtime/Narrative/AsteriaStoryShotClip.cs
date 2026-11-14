using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Asteria{
    /// <summary>
    /// 物語のショット 1 本の Timeline のクリップ(標準の Cinemachine のショットのクリップと同じ考え方)。
    /// カメラと注視点の始点・終点、視野角とズーム、主星、向き直り、動く区間、着陸艇の扱いをクリップのアセットに持ち、Inspector で直せる。
    /// クリップの開始と長さがショットの開始と終了(正本)。点を世界の座標へ解く式は <see cref="AsteriaStoryDirector"/>(リグ)が持つ。
    /// </summary>
    public sealed class AsteriaStoryShotClip:PlayableAsset,ITimelineClipAsset{
        [SerializeField]private AsteriaStoryShot m_Shot=new AsteriaStoryShot();
        /// <summary>ショットの値(開始と終了はクリップの置き方から決まるので、ここの値は使わない)。</summary>
        public AsteriaStoryShot Shot{get=>this.m_Shot;set=>this.m_Shot=value;}
        /// <summary>ショットはクリップの中の割合で進むので、Clip In と速さは使わない(読み出しで外す)。</summary>
        public ClipCaps clipCaps=>ClipCaps.None;
        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){return Playable.Create(graph);}
    }
}
