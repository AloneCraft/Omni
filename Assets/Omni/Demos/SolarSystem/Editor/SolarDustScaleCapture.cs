using System;
using System.Globalization;
using System.IO;
using System.Text;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarDustScale専用Sceneを作り、同じVFXを原点/1e20m、1/1000/1000000倍で固定seed・時刻に撮る。既存Scene構成は終了時に復元する。</summary>
    [InitializeOnLoad]
    public static class SolarDustScaleCapture{
        public const string ScenePath="Assets/Omni/Development/Scenes/SolarDustScale/SolarDustScale.unity";
        private static readonly string[] Scales={"500","500000","500000000"};
        private static SceneSetup[] s_Previous;
        private static bool s_Active,s_Entered,s_Cleaning,s_Simulated;
        private static Camera s_Camera;
        private static L.Transform s_Frame,s_DustPose,s_CameraPose;
        private static SolarDustParticles s_Dust;
        private static RenderTexture s_Target;
        private static Texture2D s_Image;
        private static string s_Output,s_Failure;
        private static int s_Case,s_FrameInCase,s_LastFrame=-1,s_LastStep=-1,s_OldRate,s_Wait;
        private static double s_Start;
        private static readonly StringBuilder s_Csv=new StringBuilder();
        private const string RecoveryKey="SolarDustScale.Recovery",ActivePath="Temp/SolarDustScale/active.json";
        [Serializable]private sealed class SceneRecord{public string path;public bool loaded,active;}
        [Serializable]private sealed class Recovery{public string output;public int oldRate;public SceneRecord[] scenes;}
        static SolarDustScaleCapture(){
            EditorApplication.update+=Update;AssemblyReloadEvents.beforeAssemblyReload+=()=>{if(s_Active)Finish("assembly reload interrupted scale capture");};
            string saved=SessionState.GetString(RecoveryKey,"");
            if(!string.IsNullOrEmpty(saved)){
                var recovery=JsonUtility.FromJson<Recovery>(saved);s_Output=recovery.output;s_OldRate=recovery.oldRate;
                s_Previous=new SceneSetup[recovery.scenes.Length];for(int i=0;i<s_Previous.Length;i++){var r=recovery.scenes[i];s_Previous[i]=new SceneSetup{path=r.path,isLoaded=r.loaded,isActive=r.active};}
                s_Active=true;s_Cleaning=true;s_Failure="assembly reload interrupted scale capture";Time.captureFramerate=s_OldRate;
                if(EditorApplication.isPlayingOrWillChangePlaymode)EditorApplication.isPlaying=false;
            }
        }
        [MenuItem("Window/Omni/SolarSystem/Capture Dust Scale Comparison")]
        public static void CaptureMenu(){Debug.Log(Start("TestResults/SolarSystem/DustScale/"+DateTime.Now.ToString("yyyyMMdd-HHmmss")));}
        /// <summary>呼出しは共有Editorを所有する時だけ。outputは空のTestResults/SolarSystem配下。</summary>
        public static string Start(string output){
            if(s_Active||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling)throw new InvalidOperationException("Editor busy");
            if(File.Exists(ActivePath)||File.Exists("Temp/SolarLive/active.json")||File.Exists("Temp/SolarLive/request.json")||File.Exists("Temp/OmniOpenEditorAutomation/active-test-request.txt")||File.Exists("Temp/OmniOpenEditorAutomation/external-edit-batch.json"))throw new InvalidOperationException("another owned Editor operation is active");
            if(!EditorSettings.enterPlayModeOptionsEnabled||(EditorSettings.enterPlayModeOptions&EnterPlayModeOptions.DisableDomainReload)==0)throw new InvalidOperationException("DisableDomainReload required");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("unsaved scene");
            string root=Path.GetFullPath("TestResults/SolarSystem")+Path.DirectorySeparatorChar;
            s_Output=Path.GetFullPath(output);if(!s_Output.StartsWith(root,StringComparison.OrdinalIgnoreCase)||Directory.Exists(s_Output)&&Directory.GetFileSystemEntries(s_Output).Length>0)throw new InvalidOperationException("output must be empty under TestResults/SolarSystem");
            var asset=AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(SolarMarsDustAuthoring.AssetPath);if(asset==null)throw new InvalidOperationException("Author Mars dust first");
            s_Previous=EditorSceneManager.GetSceneManagerSetup();s_OldRate=Time.captureFramerate;
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var world=new GameObject("LogicalWorld");world.AddComponent<L.Transform>();
            var frame=new GameObject("Dust experiment frame");frame.transform.SetParent(world.transform,false);frame.AddComponent<L.Transform>();
            var dust=new GameObject("Dust - same graph as Mars");dust.transform.SetParent(frame.transform,false);dust.AddComponent<L.Transform>();
            dust.AddComponent<VisualEffect>().visualEffectAsset=asset;
            var camera=new GameObject("Main Camera"){tag="MainCamera"};camera.transform.SetParent(frame.transform,false);camera.AddComponent<L.Transform>();
            var cam=camera.AddComponent<Camera>();cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.025f,.035f,.05f,1);cam.fieldOfView=50;cam.farClipPlane=1000;cam.allowHDR=true;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing=false;
            var radial=camera.AddComponent<RadialCamera>();radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.Scalar.MaxValue;
            dust.AddComponent<SolarDustParticles>().Configure(cam,.035f,new Vector3(.006f,0,.001f));
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){EditorSceneManager.RestoreSceneManagerSetup(s_Previous);throw new IOException("Cannot save dust scale scene");}
            Directory.CreateDirectory(s_Output);s_Case=0;s_FrameInCase=0;s_Active=true;s_Entered=false;s_Cleaning=false;s_Failure=null;s_Camera=null;s_Start=EditorApplication.timeSinceStartup;s_LastFrame=-1;s_LastStep=-1;
            var recovery=new Recovery{output=s_Output,oldRate=s_OldRate,scenes=new SceneRecord[s_Previous.Length]};
            for(int i=0;i<s_Previous.Length;i++){var r=s_Previous[i];recovery.scenes[i]=new SceneRecord{path=r.path,loaded=r.isLoaded,active=r.isActive};}
            string recoveryJson=JsonUtility.ToJson(recovery);SessionState.SetString(RecoveryKey,recoveryJson);Directory.CreateDirectory("Temp/SolarDustScale");File.WriteAllText(ActivePath,recoveryJson);
            s_Csv.Clear();s_Csv.AppendLine("case,scale,origin,capture,simulationSeconds,alive,ready,localX,localY,localZ");
            RenderPipelineManager.endCameraRendering+=Record;Time.captureFramerate=30;EditorApplication.isPlaying=true;
            return "Dust scale capture started: "+s_Output;
        }
        private static void Update(){
            if(!s_Active)return;
            if(s_Cleaning){
                if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
                bool restored=false;
                try{
                    if(s_Target!=null){s_Target.Release();UnityEngine.Object.DestroyImmediate(s_Target);}if(s_Image!=null)UnityEngine.Object.DestroyImmediate(s_Image);
                    bool dirty=false;for(int i=0;i<SceneManager.sceneCount;i++)dirty|=SceneManager.GetSceneAt(i).isDirty;
                    if(!dirty){EditorSceneManager.RestoreSceneManagerSetup(s_Previous);restored=true;}else{s_Failure="unsaved scene prevents restoration";}
                }catch(Exception e){s_Failure=e.ToString();}
                File.WriteAllText(Path.Combine(s_Output,"complete.json"),"{\"success\":"+(s_Failure==null?"true":"false")+",\"sceneRestored\":"+(restored?"true":"false")+",\"cases\":"+s_Case+",\"reason\":\""+(s_Failure??"completed").Replace("\\","/").Replace("\"","'").Replace("\n"," ").Replace("\r"," ")+"\"}");
                SessionState.EraseString(RecoveryKey);
                if(File.Exists(ActivePath)&&JsonUtility.FromJson<Recovery>(File.ReadAllText(ActivePath)).output==s_Output)File.Delete(ActivePath);
                s_Active=false;s_Cleaning=false;return;
            }
            try{
                if(EditorApplication.timeSinceStartup-s_Start>600){Finish("finite timeout");return;}
                if(EditorApplication.isPlaying)s_Entered=true;
                if(s_Entered&&!EditorApplication.isPlaying){Finish("Play stopped");return;}
                if(!EditorApplication.isPlaying)return;
                if(s_Camera==null){
                    s_Camera=Camera.main;s_Dust=UnityEngine.Object.FindAnyObjectByType<SolarDustParticles>();if(s_Camera==null||s_Dust==null)return;
                    s_CameraPose=s_Camera.GetComponent<L.Transform>();s_DustPose=s_Dust.GetComponent<L.Transform>();s_Frame=s_Dust.transform.parent.GetComponent<L.Transform>();
                    s_Target=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32);s_Target.Create();s_Camera.targetTexture=s_Target;
                    s_Image=new Texture2D(1280,720,TextureFormat.RGB24,false);ConfigureCase();
                }
                if(s_FrameInCase>=120){s_Case++;if(s_Case==6){Finish(null);return;}ConfigureCase();}
                if(s_LastStep==Time.frameCount)return;s_LastStep=Time.frameCount;
                if(s_Wait>0){s_Wait--;return;}
                if(s_FrameInCase==0){s_Dust.Effect.Reinit();s_Dust.Apply();s_Dust.Effect.pause=true;s_Dust.Effect.Simulate(1f/30,180);}
                s_Dust.Apply();s_Dust.Effect.Simulate(1f/30,1);s_Simulated=true;
            }catch(Exception e){Debug.LogException(e);Finish(e.ToString());}
        }
        private static void ConfigureCase(){
            s_FrameInCase=0;s_Wait=5;s_Simulated=false;
            L.Scalar.TryParse(s_Case%2==0?"0":"1e20",out L.Scalar origin);L.Scalar.TryParse(Scales[s_Case/2],out L.Scalar scale);
            s_Frame.LocalPosition=new L.Vector3(origin,L.Scalar.Zero,L.Scalar.Zero);s_Frame.SyncUnityTransform();
            s_DustPose.LocalScale=new L.Vector3(scale,scale,scale);s_DustPose.SyncUnityTransform();
            L.Vector3.TryScale(SolarSystemMath.Vector(0,.09,-1.2),scale,out L.Vector3 offset);s_CameraPose.LocalPosition=offset;
            s_CameraPose.LocalRotation=SolarSystemMath.Rotation(Quaternion.LookRotation(new Vector3(0,-.04f,1.2f),Vector3.up));s_CameraPose.SyncUnityTransform();
            s_Dust.Effect.pause=true;s_Dust.Apply();Directory.CreateDirectory(Path.Combine(s_Output,"case-"+s_Case));
        }
        private static void Record(ScriptableRenderContext context,Camera camera){
            // Editor updateの後にPlayerのframeCountが進むため、更新側との番号一致を条件にすると全画像を落とす。
            // 描画完了ごとの重複排除と、実際にシミュレーション済みであることを条件にする。
            if(!s_Active||s_Cleaning||camera!=s_Camera||!s_Simulated||s_Wait>0||s_LastFrame==Time.frameCount||s_FrameInCase>=120)return;
            s_LastFrame=Time.frameCount;
            try{
                var previous=RenderTexture.active;try{RenderTexture.active=s_Target;s_Image.ReadPixels(new Rect(0,0,1280,720),0,0);s_Image.Apply(false);}finally{RenderTexture.active=previous;}
                File.WriteAllBytes(Path.Combine(s_Output,"case-"+s_Case,"frame-"+s_FrameInCase.ToString("000000")+".jpg"),s_Image.EncodeToJPG(96));
                Vector3 o=s_Dust.LocalObserver;
                s_Csv.AppendLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4:R},{5},{6},{7:R},{8:R},{9:R}",s_Case,Scales[s_Case/2],s_Case%2==0?"0":"1e20",s_FrameInCase,6+(s_FrameInCase+1)/30.0,s_Dust.Effect.aliveParticleCount,s_Dust.Ready,o.x,o.y,o.z));
                s_FrameInCase++;
            }catch(Exception e){Finish(e.ToString());}
        }
        private static void Finish(string failure){
            if(!s_Active||s_Cleaning)return;s_Failure=failure;s_Cleaning=true;RenderPipelineManager.endCameraRendering-=Record;
            File.WriteAllText(Path.Combine(s_Output,"motion.csv"),s_Csv.ToString());Time.captureFramerate=s_OldRate;
            if(s_Camera!=null)s_Camera.targetTexture=null;EditorApplication.isPlaying=false;
        }
    }
}
