using UnityEngine;
using UnityEngine.Playables;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// LunarGate Timeline上で章名と表示区間を保持するクリップです。
    /// 実際の表示状態はEarthToMoonDirectorの現在時刻から復元します。
    /// </summary>
    public sealed class EarthToMoonPresentationPlayableClip : PlayableAsset
    {
        /// <summary>Timeline評価用の状態を持たないPlayableを生成します。</summary>
        /// <param name="graph">LunarGate Timelineを評価するPlayableGraphです。</param>
        /// <param name="owner">Timelineを所有するEarthToMoonのGameObjectです。</param>
        /// <returns>章区間の評価に使用するPlayableです。</returns>
        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            return Playable.Create(graph);
        }
    }
}
