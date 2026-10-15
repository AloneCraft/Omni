using UnityEngine;
using UnityEngine.Playables;

namespace Omni.EarthToMoon{
    /// <summary>Journey/LunarGate Timeline上で章名と表示区間を保持するクリップです。表示状態はEarthToMoonDirectorの現在時刻から復元します。</summary>
    public sealed class EarthToMoonPresentationPlayableClip:PlayableAsset{
        /// <summary>状態を持たないPlayableを生成します。</summary>
        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){return Playable.Create(graph);}
    }
}
