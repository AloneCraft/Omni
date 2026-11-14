using UnityEngine;
using UnityEngine.Playables;

namespace Omni.EarthToMoon{
    /// <summary>
    /// Journey/LunarGate Timeline の字幕の章のクリップ。章番号(<see cref="EarthToMoonRideModel.Titles"/> の添字)を持ち、
    /// クリップの開始と長さがその章の字幕を出す時刻(正本)。HUD は今の時刻の章のクリップから章名と字幕を引く(<see cref="EarthToMoonDirector.TryChapterAt"/>)。
    /// </summary>
    public sealed class EarthToMoonPresentationPlayableClip:PlayableAsset{
        [Tooltip("章番号(本編 0〜10、月側確認区間 8〜10)。章名と字幕はこの番号から実行環境の言語で引く。")]
        [SerializeField]private int m_Chapter=-1;
        /// <summary>章番号。-1 は未設定(字幕を出さない)。</summary>
        public int Chapter{get=>this.m_Chapter;set=>this.m_Chapter=value;}
        /// <summary>状態を持たないPlayableを生成します。</summary>
        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){return Playable.Create(graph);}
    }
}
