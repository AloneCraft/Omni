using System;
using System.Collections.Generic;
using Omni.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Editor{
    /// <summary>既存 SolarCatalog Overlay の表示と読み取り専用状態を確認する固定command入口です。</summary>
    public static class SolarCatalogSceneViewCommands{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OverlayId="Omni.SolarCatalog";

        [Serializable] private sealed class StatusData{
            public string command,scene,error,profile;
            public bool eligible,viewFound,overlayFound,displayed,sessionAvailable,panelRootAvailable,panelAttached;
            public bool canFrame,canApproach,canLand,canCancel,canBack,canForward,moving;
            public bool frameButtonFound,frameButtonEnabled,approachButtonFound,approachButtonEnabled;
            public int matchCount=-1,pageOffset=-1,pageSize=-1,pageItemCount=-1;
            public string matchCountScope="Current profile/query total, not just visible page";
        }

        [MenuItem("Window/Omni/Solar Catalog/Show")]
        private static void MenuShow(){Debug.Log(Show());}

        [MenuItem("Window/Omni/Solar Catalog/Status")]
        private static void MenuStatus(){Debug.Log(Status());}

        public static string Show()=>ExecuteCore("sceneview-catalog-show",true);
        public static string Status()=>ExecuteCore("sceneview-catalog-status",false);

        /// <summary>SolarSystemAutomation から使う固定commandだけを受け付けます。</summary>
        internal static string Execute(string command){
            if(command=="sceneview-catalog-show")return Show();
            if(command=="sceneview-catalog-status")return Status();
            throw new ArgumentException("Unknown Solar catalog Scene View command: "+command,nameof(command));
        }

        private static string ExecuteCore(string command,bool show){
            Scene active=SceneManager.GetActiveScene();
            bool eligible=!EditorApplication.isPlayingOrWillChangePlaymode&&active.IsValid()&&active.isLoaded&&active.path==ScenePath;
            var data=new StatusData{command=command,scene=active.path,eligible=eligible};
            if(!eligible){data.error="SolarSystem の編集 Scene でのみ利用できます。";return JsonUtility.ToJson(data,true);}
            if(!TryFindOverlay(out SceneView view,out SolarCatalogSceneViewHost host,out Overlay overlay)){
                data.error="既存の SolarCatalog Overlay がある Scene View を取得できません。";
                return JsonUtility.ToJson(data,true);
            }

            data.viewFound=view!=null;data.overlayFound=overlay!=null;
            if(show){
                overlay.displayed=true;
                view.Repaint();
            }
            data.displayed=overlay.displayed;

            IExplorationSession session=host.Session;
            VisualElement panelRoot=host.PanelRoot;
            data.sessionAvailable=session!=null;
            data.panelRootAvailable=panelRoot!=null;
            data.panelAttached=panelRoot!=null&&panelRoot.panel!=null;
            if(session!=null){
                data.profile=session.Profile.ToString();
                ExplorationPage page=session.Page;
                if(page!=null){data.matchCount=page.TotalMatches;data.pageOffset=page.Offset;data.pageSize=page.PageSize;data.pageItemCount=page.Items.Count;}
                data.moving=session.Moving;
                data.canFrame=session.CanExecute(ExplorationCommand.Frame);
                data.canApproach=session.CanExecute(ExplorationCommand.Approach);
                data.canLand=session.CanExecute(ExplorationCommand.Land);
                data.canCancel=session.CanExecute(ExplorationCommand.Cancel);
                data.canBack=session.CanExecute(ExplorationCommand.Back);
                data.canForward=session.CanExecute(ExplorationCommand.Forward);
            }
            if(panelRoot!=null){
                Button frame=panelRoot.Q<Button>("catalog-command-frame");
                Button approach=panelRoot.Q<Button>("catalog-command-approach");
                data.frameButtonFound=frame!=null;data.frameButtonEnabled=frame!=null&&frame.enabledInHierarchy;
                data.approachButtonFound=approach!=null;data.approachButtonEnabled=approach!=null&&approach.enabledInHierarchy;
            }
            return JsonUtility.ToJson(data,true);
        }

        private static bool TryFindOverlay(out SceneView selected,out SolarCatalogSceneViewHost host,out Overlay overlay){
            selected=null;host=null;overlay=null;
            var seen=new HashSet<EntityId>();
            SceneView preferred=SceneView.lastActiveSceneView;
            if(preferred!=null&&seen.Add(preferred.GetEntityId())&&TryGet(preferred,out host,out overlay)){selected=preferred;return true;}
            foreach(SceneView view in SceneView.sceneViews){
                if(view==null||!seen.Add(view.GetEntityId())||view==preferred)continue;
                if(TryGet(view,out host,out overlay)){selected=view;return true;}
            }
            return false;
        }

        private static bool TryGet(SceneView view,out SolarCatalogSceneViewHost host,out Overlay overlay){
            host=null;overlay=null;
            if(view==null||!view.TryGetOverlay(OverlayId,out overlay))return false;
            host=overlay as SolarCatalogSceneViewHost;
            return host!=null;
        }
    }
}
