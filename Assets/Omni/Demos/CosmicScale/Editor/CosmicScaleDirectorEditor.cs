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
            CosmicEditModeInspector.Draw((MonoBehaviour)this.target,"主役");
            if(EditorApplication.isPlayingOrWillChangePlaymode){return;}
            // Game View は Edit Mode ではキーをゲームへ渡さないので、H・F3・L の代わりのボタン（CosmicScaleHud.OnGUI の説明）。
            var director=(CosmicScaleDirector)this.target;
            using(new EditorGUILayout.HorizontalScope()){
                bool hidden=GUILayout.Toggle(director.UiHidden,"UI を隠す（H）","Button");
                bool tech=GUILayout.Toggle(director.TechVisible,"技術情報（F3）","Button");
                bool language=GUILayout.Button("言語（L）");
                if(hidden!=director.UiHidden||tech!=director.TechVisible||language){
                    director.UiHidden=hidden;director.TechVisible=tech;
                    if(language){director.RequestLanguageToggle();}
                    CosmicEditModeAnimation.SetEditU(director,CosmicEditModeAnimation.EditU(director));
                }
            }
        }
    }

    /// <summary>Edit Mode で写す段のスライダー（CosmicScale・CosmicHierarchy の進行役の Inspector で共通）。</summary>
    public static class CosmicEditModeInspector{
        public static void Draw(MonoBehaviour target,string stageLabel){
            if(EditorApplication.isPlayingOrWillChangePlaymode||target is not ICosmicEditModeAnimated animated){return;}
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Edit Mode の表示（Scene には保存しない）",EditorStyles.boldLabel);
            double u=CosmicEditModeAnimation.EditU(target);
            EditorGUI.BeginChangeCheck();
            float next=EditorGUILayout.Slider("段 u",(float)u,0f,(float)animated.MaxU);
            if(EditorGUI.EndChangeCheck()){CosmicEditModeAnimation.SetEditU(target,next);}
            EditorGUILayout.LabelField(stageLabel,animated.EditModeStageName(u));
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("前の段")){CosmicEditModeAnimation.SetEditU(target,System.Math.Ceiling(u-1e-6)-1);}
                if(GUILayout.Button("次の段")){CosmicEditModeAnimation.SetEditU(target,System.Math.Floor(u+1e-6)+1);}
                if(GUILayout.Button("開始位置へ")){CosmicEditModeAnimation.SetEditU(target,animated.StartU);}
            }
            bool animate=EditorGUILayout.Toggle("アニメーション",CosmicEditModeAnimation.Enabled);
            if(animate!=CosmicEditModeAnimation.Enabled){CosmicEditModeAnimation.Enabled=animate;}
            EditorGUILayout.HelpBox("Editor が前面にある間だけ、シェーダーの時間を進めて Game View と Scene View を描き直します。",MessageType.None);
        }
    }
}
