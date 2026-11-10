using UnityEngine;

namespace Omni.Sequencer.Path{
    /// <summary>
    /// Timeline のバインド先(UnityEngine.Object が必要)と、MonoBehaviour ではない受け手をつなぐ中継。
    /// 実行時に <see cref="Target"/> を設定する。Scene へ保存しない(受け手は実行時の物のため)。
    /// </summary>
    [AddComponentMenu("")]
    public sealed class LogicalTimelineSinkRelay:MonoBehaviour,ILogicalTimelineSink{
        /// <summary>転送先。null の間は何もしない。</summary>
        public ILogicalTimelineSink Target{get;set;}
        public void Present(in LogicalTimelineSample sample){this.Target?.Present(in sample);}
        public void PresentNone(double sequenceSeconds){this.Target?.PresentNone(sequenceSeconds);}
    }
}
