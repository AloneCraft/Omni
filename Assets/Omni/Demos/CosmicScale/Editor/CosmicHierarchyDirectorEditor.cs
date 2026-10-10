using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicHierarchy の進行役の Inspector。Edit Mode（Play していないとき）に写す場面をスライダーで選べます（2026-10-06 のユーザーの指示。
    /// Scene には保存せず、保存の前に開始位置へ戻す。<see cref="CosmicEditModeAnimation"/>）。
    /// </summary>
    [CustomEditor(typeof(CosmicHierarchyDirector))]
    public sealed class CosmicHierarchyDirectorEditor:UnityEditor.Editor{
        public override void OnInspectorGUI(){
            this.DrawDefaultInspector();
            CosmicEditModeInspector.Draw((MonoBehaviour)this.target,"場面");
        }
    }
}
