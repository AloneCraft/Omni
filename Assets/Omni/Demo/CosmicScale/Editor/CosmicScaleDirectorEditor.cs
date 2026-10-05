using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale の進行役の Inspector。Edit Mode（Play していないとき）に写す段をスライダーで選べます（2026-10-06 のユーザーの判断。
    /// Scene には保存せず、保存の前に開始位置へ戻す。<see cref="CosmicEditModeAnimation"/>）。
    /// </summary>
    [CustomEditor(typeof(CosmicScaleDirector))]
    public sealed class CosmicScaleDirectorEditor:UnityEditor.Editor{
        public override void OnInspectorGUI(){
            this.DrawDefaultInspector();
            if(EditorApplication.isPlayingOrWillChangePlaymode){return;}
            var director=(CosmicScaleDirector)this.target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Edit Mode の表示（Scene には保存しない）",EditorStyles.boldLabel);
            double u=CosmicEditModeAnimation.EditU(director);
            int index=Mathf.Clamp((int)System.Math.Round(u),0,CosmicCatalog.Count-1);
            EditorGUI.BeginChangeCheck();
            float next=EditorGUILayout.Slider("段 u",(float)u,0f,(float)CosmicShot.MaxU);
            if(EditorGUI.EndChangeCheck()){CosmicEditModeAnimation.SetEditU(director,next);}
            EditorGUILayout.LabelField("主役",CosmicStrings.Name(CosmicCatalog.All[index]));
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("前の段")){CosmicEditModeAnimation.SetEditU(director,System.Math.Ceiling(u-1e-6)-1);}
                if(GUILayout.Button("次の段")){CosmicEditModeAnimation.SetEditU(director,System.Math.Floor(u+1e-6)+1);}
                if(GUILayout.Button("開始位置へ")){CosmicEditModeAnimation.SetEditU(director,director.StartU);}
            }
            bool animate=EditorGUILayout.Toggle("アニメーション",CosmicEditModeAnimation.Enabled);
            if(animate!=CosmicEditModeAnimation.Enabled){CosmicEditModeAnimation.Enabled=animate;}
            EditorGUILayout.HelpBox("Editor が前面にある間だけ、シェーダーの時間を進めて Game View と Scene View を描き直します。",MessageType.None);
        }
    }
}
