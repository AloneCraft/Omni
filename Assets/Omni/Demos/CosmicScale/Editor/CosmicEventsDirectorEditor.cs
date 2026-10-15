using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicEvents の進行役の Inspector。Edit Mode のアニメーションを止める切替（<see cref="CosmicEditModeAnimation.Enabled"/>）と、
    /// Edit Mode で写す場面のスライダーを出します。切替のメニュー項目は開発プロジェクト（OMNI_DEVELOPMENT）でだけ登録されるので、
    /// 配布先ではこの Inspector から止めます（CosmicScale・CosmicHierarchy の進行役と同じ）。
    /// </summary>
    [CustomEditor(typeof(CosmicEventsDirector))]
    public sealed class CosmicEventsDirectorEditor:UnityEditor.Editor{
        public override void OnInspectorGUI(){
            this.DrawDefaultInspector();
            CosmicEditModeInspector.Draw((MonoBehaviour)this.target,"場面");
        }
    }
}
