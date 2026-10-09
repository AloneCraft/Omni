using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// Edit Mode（Play していないとき）の CosmicScale・CosmicHierarchy の表示とアニメーション（2026-10-06 のユーザーの指示）。
    /// ・Editor が前面にある間だけ（背面では player loop を頼んでも Update が走らない）、毎秒 <see cref="FramesPerSecond"/> 回、開いている Scene の進行役（<see cref="ICosmicEditModeAnimated"/>）の
    ///   シェーダーの時間を進め、player loop を 1 回回して（ExecuteAlways の進行役・俯瞰・HUD・観察 Rig が更新され、Game View が描き直される）、
    ///   Scene View も描き直します。Editor が背面のとき（他のセッションの自動化・撮影の間など）は止めます（共有の Editor を重くしない）。
    /// ・Edit Mode で写す段（Inspector のスライダー、<see cref="SetEditU"/>）は SessionState に Scene のパスと進行役の型ごとに覚え、
    ///   ドメインの再読み込みの後も写し直します（Scene には保存しない）。
    /// ・Scene の保存の前に主カメラを開始位置へ戻して俯瞰も書き直し（Scene に保存する値を Play の開始と同じにする）、保存の後に選んだ段へ戻します。
    /// ・開発プロジェクト（OMNI_DEVELOPMENT）では、メニュー <see cref="MenuPath"/> でアニメーションを止められます（EditorPrefs。止めても 2 分割と HUD は 1 秒に 1 回更新して表示したまま）。配布のデモにはこのメニューを出さず、進行役の Inspector（<see cref="CosmicEditModeInspector"/>）の「アニメーション」で止めます。
    /// </summary>
    [InitializeOnLoad]
    public static class CosmicEditModeAnimation{
        public const double FramesPerSecond=30;
        public const string MenuPath="Window/Omni Development/CosmicScale/Edit Mode Animation";
        private const string EnabledKey="Omni.CosmicScale.EditModeAnimation";
        private const string EditUKeyPrefix="Omni.CosmicScale.EditU:";
        private static readonly List<MonoBehaviour> s_Targets=new List<MonoBehaviour>();
        private static bool s_Collect=true;
        private static double s_Last,s_NextCollect;
        private static int s_Forced,s_Ticks;

        static CosmicEditModeAnimation(){
            EditorApplication.update+=Tick;
            EditorApplication.hierarchyChanged+=()=>s_Collect=true;
            EditorSceneManager.sceneOpened+=(scene,mode)=>s_Collect=true;
            EditorSceneManager.sceneClosed+=scene=>s_Collect=true;
            EditorSceneManager.sceneSaving+=OnSceneSaving;
            EditorSceneManager.sceneSaved+=OnSceneSaved;
            CosmicScaleDirector.EditModeUChosen+=OnEditModeUChosen;
            CosmicEventsDirector.EditModeUChosen+=OnEditModeUChosen;
        }

        /// <summary>Game View の操作（シークバー・俯瞰の画角のスライダー）で選んだ段を覚え、俯瞰を書き直して描き直しを頼みます。</summary>
        private static void OnEditModeUChosen(MonoBehaviour director){
            if(director==null){return;}
            SessionState.SetString(EditUKey(director),((ICosmicEditModeAnimated)director).U.ToString("R",CultureInfo.InvariantCulture));
            Refresh(director);
            SceneView.RepaintAll();
        }

        /// <summary>Edit Mode のアニメーション（既定でオン）。</summary>
        public static bool Enabled{get=>EditorPrefs.GetBool(EnabledKey,true);set=>EditorPrefs.SetBool(EnabledKey,value);}

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。Docs/Verification.md）。
#if OMNI_DEVELOPMENT
        [MenuItem(MenuPath)]
        private static void ToggleEnabled(){Enabled=!Enabled;}

        [MenuItem(MenuPath,true)]
        private static bool ValidateToggleEnabled(){Menu.SetChecked(MenuPath,Enabled);return true;}
#endif

        /// <summary>
        /// Editor が背面でも、次の count 回はアニメーションを進めます（自動化の確認用。edittick:&lt;回数&gt;）。
        /// </summary>
        public static void ForceTicks(int count){s_Forced=Math.Max(0,count);s_Collect=true;s_NextCollect=0;}

        /// <summary>診断（自動化の editstate）: 集めた進行役の数、進めた回数、残りの強制の回数、有効か、Editor が前面か。</summary>
        public static string Describe()=>"targets="+s_Targets.Count+" ticks="+s_Ticks+" forced="+s_Forced+" enabled="+Enabled+" active="+InternalEditorUtility.isApplicationActive;

        private static string EditUKey(MonoBehaviour target)=>EditUKeyPrefix+target.gameObject.scene.path+":"+target.GetType().Name;

        /// <summary>Edit Mode で写す段（覚えていなければ開始位置）。</summary>
        public static double EditU(MonoBehaviour target){
            var animated=(ICosmicEditModeAnimated)target;
            string text=SessionState.GetString(EditUKey(target),"");
            return double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double u)?Math.Clamp(u,0,animated.MaxU):animated.StartU;
        }

        /// <summary>Edit Mode で写す段を変えて覚えます（Scene には保存しない）。</summary>
        public static void SetEditU(MonoBehaviour target,double u){
            var animated=(ICosmicEditModeAnimated)target;
            u=Math.Clamp(u,0,animated.MaxU);
            SessionState.SetString(EditUKey(target),u.ToString("R",CultureInfo.InvariantCulture));
            animated.SetEditModeU(u);
            Refresh(target);
        }

        private static void Tick(){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating){s_Last=0;return;}
            bool forced=s_Forced>0;
            if(!forced&&!InternalEditorUtility.isApplicationActive){s_Last=0;return;}
            double now=EditorApplication.timeSinceStartup;
            // 集め直しは Scene の構成が変わったときだけ、多くても 1 秒に 1 回です。
            if(s_Collect&&now>=s_NextCollect){s_NextCollect=now+1.0;Collect();}
            if(s_Targets.Count==0){return;}
            // アニメーションを止めている間も、表示（2 分割・HUD）は 1 秒に 1 回更新します（時間は進めない）。
            bool animate=forced||Enabled;
            if(s_Last>0&&now-s_Last<(animate?1.0/FramesPerSecond:1.0)){return;}
            double seconds=animate&&s_Last>0?now-s_Last:0;
            s_Last=now;
            bool any=false;
            foreach(MonoBehaviour target in s_Targets){
                if(target==null||!target.isActiveAndEnabled){continue;}
                ((ICosmicEditModeAnimated)target).AdvanceEditModeTime(seconds);
                any=true;
            }
            if(!any){return;}
            if(forced){s_Forced--;}
            s_Ticks++;
            // Editor が背面の間は、player loop を頼んでも Update が走りません（2026-10-06 に確認。Edit Mode の Update の回数が 0 のまま）。
            EditorApplication.QueuePlayerLoopUpdate();
            if(animate){SceneView.RepaintAll();}
        }

        /// <summary>開いている Scene の進行役を集め、覚えている段を写し直します（ドメインの再読み込み・Scene を開いた後）。</summary>
        private static void Collect(){
            s_Collect=false;
            s_Targets.Clear();
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(!scene.isLoaded){continue;}
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)){
                        if(behaviour is not ICosmicEditModeAnimated animated){continue;}
                        s_Targets.Add(behaviour);
                        animated.SetEditModeU(EditU(behaviour));Refresh(behaviour);
                    }
                }
            }
        }

        /// <summary>段を変えた後、同じ物の俯瞰（CosmicScale の CosmicObserverView）を書き直し、player loop を頼みます。</summary>
        private static void Refresh(MonoBehaviour target){
            CosmicObserverView view=target.GetComponent<CosmicObserverView>();
            if(view!=null){view.Refresh();}
            EditorApplication.QueuePlayerLoopUpdate();
        }

        private static IEnumerable<MonoBehaviour> TargetsIn(Scene scene){
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)){
                    if(behaviour is ICosmicEditModeAnimated){yield return behaviour;}
                }
            }
        }

        private static void OnSceneSaving(Scene scene,string path){
            if(EditorApplication.isPlaying){return;}
            foreach(MonoBehaviour target in TargetsIn(scene)){
                ((ICosmicEditModeAnimated)target).RestoreSavedPose();
                CosmicObserverView view=target.GetComponent<CosmicObserverView>();
                if(view!=null){view.Refresh();}
            }
        }

        private static void OnSceneSaved(Scene scene){
            if(EditorApplication.isPlaying){return;}
            foreach(MonoBehaviour target in TargetsIn(scene)){
                ((ICosmicEditModeAnimated)target).SetEditModeU(EditU(target));
                Refresh(target);
            }
        }
    }
}
