using System;
using System.IO;
using Omni.SolarSystem;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystem の一時 UI panel を非干渉で撮影する候補。明示コマンドのみで開始する。</summary>
    internal static class SolarUiPanelCaptureCandidate{
        private const string OutputRoot="TestResults/ChatConsolidation/20261026-163640/Execution02/UiPanelCapture/runs";
        private static PanelRenderer s_Document;
        private static PanelSettings s_Original,s_Clone;
        private static RenderTexture s_Rt;
        private static Texture2D s_Pixels;
        private static SolarCatalogRuntimeHost s_Host;
        private static string s_Folder;
        private static double s_Deadline;
        private static Rect s_Previous;
        private static int s_Stable;
        private static bool s_Busy;
        [Serializable] private sealed class Result{
            public string status,reason,scene,png; public int width,height,nonTransparentPixels,queryLength,stableUpdates;
            public bool restored,originalSettingsUnchanged,rootAttached,sceneDirtyBefore,sceneDirtyAfter;
            public float rootX,rootY,rootWidth,rootHeight;
        }
        private static bool s_DirtyBefore;
        private static string s_OriginalJson;
        /// <summary>撮影を開始し、結果 JSON は専用 run ディレクトリへ非同期で出力する。</summary>
        internal static string Start(){
            if(s_Busy)throw new InvalidOperationException("UI capture already running.");
            if(!EditorApplication.isPlaying||SceneManager.GetActiveScene().path!="Assets/Omni/Demos/SolarSystem/SolarSystem.unity"||SceneManager.sceneCount!=1)
                throw new InvalidOperationException("Sole SolarSystem scene in Play mode required.");
            var hud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();
            s_Host=UnityEngine.Object.FindAnyObjectByType<SolarCatalogRuntimeHost>();
            s_Document=hud!=null?hud.GetComponent<PanelRenderer>():null;
            if(s_Document==null||s_Document.panelSettings==null||s_Host==null||s_Host.Root==null||s_Host.Root.panel==null)
                throw new InvalidOperationException("Mounted catalog and attached HUD PanelRenderer required.");
            s_Folder=Path.GetFullPath(Path.Combine(OutputRoot,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")));
            Directory.CreateDirectory(s_Folder);s_DirtyBefore=SceneManager.GetActiveScene().isDirty;
            s_Original=s_Document.panelSettings;s_OriginalJson=EditorJsonUtility.ToJson(s_Original,true);s_Busy=true;
            try{
                s_Rt=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGB32){name="Solar UI temporary capture",hideFlags=HideFlags.HideAndDontSave};
                if(!s_Rt.Create())throw new InvalidOperationException("RenderTexture creation failed.");
                var previous=RenderTexture.active;
                try{RenderTexture.active=s_Rt;GL.Clear(true,true,Color.clear);}finally{RenderTexture.active=previous;}
                s_Clone=UnityEngine.Object.Instantiate(s_Original);s_Clone.name="Solar UI temporary panel settings";s_Clone.hideFlags=HideFlags.HideAndDontSave;s_Clone.targetTexture=s_Rt;
                s_Document.panelSettings=s_Clone;
                s_Deadline=EditorApplication.timeSinceStartup+10;s_Stable=0;s_Previous=default;
                EditorApplication.update+=Tick;AssemblyReloadEvents.beforeAssemblyReload+=Abort;EditorApplication.playModeStateChanged+=PlayChanged;
                EditorApplication.QueuePlayerLoopUpdate();
                return "PENDING\noutput="+s_Folder;
            }catch(Exception e){Finish("Unavailable",e.GetType().Name+": "+e.Message,0);throw;}
        }
        private static void Tick(){
            try{
                if(!EditorApplication.isPlaying||s_Document==null||s_Host==null||s_Document.panelSettings!=s_Clone){Finish("Unavailable","Capture state changed",0);return;}
                if(EditorApplication.timeSinceStartup>=s_Deadline){Finish("Unavailable","Timeout: layout or visible pixels did not settle",0);return;}
                VisualElement root=s_Host.Root;
                if(root==null||root.panel==null){s_Stable=0;EditorApplication.QueuePlayerLoopUpdate();return;}
                Rect r=root.worldBound;
                bool finite=float.IsFinite(r.x)&&float.IsFinite(r.y)&&float.IsFinite(r.width)&&float.IsFinite(r.height)&&r.width>0&&r.height>0;
                s_Stable=finite&&r==s_Previous?s_Stable+1:0;s_Previous=r;
                if(s_Stable<2){EditorApplication.QueuePlayerLoopUpdate();return;}
                if(s_Pixels==null)s_Pixels=new Texture2D(1920,1080,TextureFormat.RGBA32,false);
                var previous=RenderTexture.active;
                try{RenderTexture.active=s_Rt;s_Pixels.ReadPixels(new Rect(0,0,1920,1080),0,0);s_Pixels.Apply();}finally{RenderTexture.active=previous;}
                int opaque=0;foreach(Color32 p in s_Pixels.GetPixels32())if(p.a!=0)opaque++;
                if(opaque==0){EditorApplication.QueuePlayerLoopUpdate();return;}
                File.WriteAllBytes(Path.Combine(s_Folder,"ui.png"),s_Pixels.EncodeToPNG());
                Finish("Passed","",opaque);
            }catch(Exception e){Finish("Unavailable",e.GetType().Name+": "+e.Message,0);}
        }
        private static void PlayChanged(PlayModeStateChange change){if(change!=PlayModeStateChange.EnteredPlayMode)Abort();}
        private static void Abort(){if(s_Busy)Finish("Unavailable","Play mode or assembly state changed",0);}
        private static void Finish(string status,string reason,int opaque){
            if(!s_Busy)return;
            EditorApplication.update-=Tick;AssemblyReloadEvents.beforeAssemblyReload-=Abort;EditorApplication.playModeStateChanged-=PlayChanged;
            var result=new Result{status=status,reason=reason,scene=SceneManager.GetActiveScene().path,width=1920,height=1080,nonTransparentPixels=opaque,
                stableUpdates=s_Stable,sceneDirtyBefore=s_DirtyBefore,queryLength=s_Host!=null&&s_Host.Session!=null?(s_Host.Session.Query?.Length??0):0};
            if(s_Host!=null&&s_Host.Root!=null){var r=s_Host.Root.worldBound;result.rootAttached=s_Host.Root.panel!=null;result.rootX=r.x;result.rootY=r.y;result.rootWidth=r.width;result.rootHeight=r.height;}
            try{
                if(s_Document!=null&&s_Document.panelSettings==s_Clone)s_Document.panelSettings=s_Original;
                result.restored=s_Document!=null&&s_Document.panelSettings==s_Original;
                result.originalSettingsUnchanged=s_Original!=null&&s_OriginalJson==EditorJsonUtility.ToJson(s_Original,true);
            }catch(Exception e){result.status="Unavailable";result.reason+="; restore: "+e.GetType().Name;}
            finally{
                if(s_Pixels!=null)UnityEngine.Object.DestroyImmediate(s_Pixels);
                if(s_Rt!=null){s_Rt.Release();UnityEngine.Object.DestroyImmediate(s_Rt);}
                if(s_Clone!=null)UnityEngine.Object.DestroyImmediate(s_Clone);
                result.sceneDirtyAfter=SceneManager.GetActiveScene().isDirty;
                if(!result.restored||!result.originalSettingsUnchanged)result.status="Unavailable";
                if(result.status=="Passed")result.png=Path.Combine(s_Folder,"ui.png");
                try{File.WriteAllText(Path.Combine(s_Folder,"result.json"),JsonUtility.ToJson(result,true)+Environment.NewLine);}finally{
                    s_Busy=false;s_Document=null;s_Original=null;s_Clone=null;s_Rt=null;s_Pixels=null;s_Host=null;
                }
            }
        }
    }
}
