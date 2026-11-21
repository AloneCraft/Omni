using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// Solar System Overlay を、SolarSystem Scene を編集中（Play 中でない間）だけ表示する。
    /// Scene が切り替わったとき、新しい Scene View が現れたときにだけ表示を合わせる。
    /// 利用者が同じ Scene の中で手動で隠した状態は、次の切り替えまで尊重する。
    /// </summary>
    [InitializeOnLoad]
    internal static class SolarCatalogOverlayVisibility{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OverlayId="Omni.SolarCatalog";
        private static readonly HashSet<EntityId> s_KnownViews=new HashSet<EntityId>();
        private static bool s_Pending;

        static SolarCatalogOverlayVisibility(){
            EditorSceneManager.sceneOpened+=(_,_)=>Request();
            EditorSceneManager.sceneClosed+=_=>Request();
            EditorSceneManager.newSceneCreated+=(_,_,_)=>Request();
            EditorSceneManager.activeSceneChangedInEditMode+=(_,_)=>Request();
            EditorApplication.playModeStateChanged+=_=>Request();
            EditorApplication.update+=WatchNewViews;
            Request();
        }

        private static void Request(){
            if(s_Pending)return;
            s_Pending=true;
            // Scene 読み込みの途中ではなく、完了後に 1 回だけ合わせる。
            EditorApplication.delayCall+=()=>{s_Pending=false;ApplyToAll();};
        }

        private static void WatchNewViews(){
            foreach(SceneView view in SceneView.sceneViews){
                if(view==null||!s_KnownViews.Add(view.GetEntityId()))continue;
                Apply(view,IsSolarSystemOpen());
            }
        }

        private static void ApplyToAll(){
            bool open=IsSolarSystemOpen();
            foreach(SceneView view in SceneView.sceneViews){
                if(view==null)continue;
                s_KnownViews.Add(view.GetEntityId());
                Apply(view,open);
            }
        }

        private static void Apply(SceneView view,bool visible){
            if(view.TryGetOverlay(OverlayId,out Overlay overlay)&&overlay.displayed!=visible)overlay.displayed=visible;
        }

        private static bool IsSolarSystemOpen(){
            // カタログは編集中の Scene 専用。Play 中は中身が出ないので隠す。
            if(EditorApplication.isPlayingOrWillChangePlaymode)return false;
            Scene active=SceneManager.GetActiveScene();
            return active.IsValid()&&active.isLoaded&&active.path==ScenePath;
        }
    }
}
