using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug=UnityEngine.Debug;
using Object=UnityEngine.Object;

namespace Omni.Galaxy{
    /// <summary>
    /// 明示フラグ付きDevelopment Playerだけで外部OS入力とGPU提示を検証します。
    /// 通常PlayerではGameObject自体を生成しません。
    /// </summary>
    internal sealed class GalaxyPlayerInputAcceptanceRunner:MonoBehaviour{
        private const string EnableArgument="-omni-galaxy-player-input-acceptance";
        private const string OutputArgument="-omni-galaxy-player-input-output";
        private const string TimeoutArgument="-omni-galaxy-player-input-timeout";
        private const float DefaultTimeoutSeconds=30.0f;
        private static readonly UTF8Encoding Utf8NoBom=new UTF8Encoding(false);

        [Serializable]
        private sealed class InputRequest{
            public int schemaVersion=1;
            public string nonce;
            public int revision;
            public int processId;
            public long mainWindowHandle;
            public string inputKind;
            public float normalizedX;
            public float normalizedY;
            public int screenWidth;
            public int screenHeight;
            public string targetBody;
        }

        [Serializable]
        private sealed class AcceptanceResult{
            public int schemaVersion=1;
            public string status;
            public string failure;
            public int processId;
            public long mainWindowHandle;
            public string unityVersion;
            public string graphicsDeviceType;
            public string activeScene;
            public int screenWidth;
            public int screenHeight;
            public string targetIsland;
            public string targetBody;
            public string targetRendererEntityId;
            public bool clickReceived;
            public float clickX;
            public float clickY;
            public bool wheelReceived;
            public float wheelDeltaY;
            public bool focusReceived;
            public string beforeLogicalEye;
            public string afterWheelLogicalEye;
            public string afterFocusLogicalEye;
            public string[] screenshots;
        }

        private enum AcceptanceStage{
            Preparing,
            WaitClick,
            WaitWheel,
            WaitFocus,
            Completing,
            Finished,
        }

        private string m_OutputDirectory;
        private string m_RequestPath;
        private string m_ResultPath;
        private string m_Nonce;
        private float m_TimeoutSeconds;
        private GalaxyDirector m_Director;
        private GalaxyBodyRegistry m_Bodies;
        private LogicalTransform m_CameraLogicalTransform;
        private GalaxyPlayerInputAcceptanceTimeline m_Timeline;
        private AcceptanceStage m_Stage;
        private AcceptanceResult m_Result;
        private bool m_InputApplied;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateFromCommandLine(){
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            string[] arguments=Environment.GetCommandLineArgs();
            if(!ContainsArgument(arguments,EnableArgument)||
               !TryGetArgumentValue(arguments,OutputArgument,out string outputDirectory)){
                return;
            }

            GameObject host=new GameObject("Omni Galaxy Player Input Acceptance");
            Object.DontDestroyOnLoad(host);
            GalaxyPlayerInputAcceptanceRunner runner=
                host.AddComponent<GalaxyPlayerInputAcceptanceRunner>();
            runner.m_OutputDirectory=Path.GetFullPath(outputDirectory);
            runner.m_TimeoutSeconds=DefaultTimeoutSeconds;
            if(TryGetArgumentValue(arguments,TimeoutArgument,out string timeoutText)&&
               float.TryParse(timeoutText,NumberStyles.Float,CultureInfo.InvariantCulture,
                   out float timeout)&&timeout>0.0f){
                runner.m_TimeoutSeconds=timeout;
            }
#endif
        }

        private IEnumerator Start(){
            this.m_Stage=AcceptanceStage.Preparing;
            this.m_Nonce=Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(this.m_OutputDirectory);
            this.m_RequestPath=Path.Combine(this.m_OutputDirectory,"request.json");
            this.m_ResultPath=Path.Combine(this.m_OutputDirectory,"result.json");
            DeleteIfExists(this.m_RequestPath);
            DeleteIfExists(this.m_ResultPath);

            this.m_Result=new AcceptanceResult{
                status="running",
                processId=ResolveProcessId(),
                mainWindowHandle=ResolveMainWindowHandle(),
                unityVersion=Application.unityVersion,
                graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),
                activeScene=SceneManager.GetActiveScene().path,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                screenshots=new[]{
                    "before.png","after-click.png","after-wheel.png","after-focus.png",
                },
            };

            yield return this.WaitForGalaxyDependencies();
            if(!string.IsNullOrEmpty(this.m_Result.failure)){
                this.Finish(false);
                yield break;
            }

            if(!GalaxyPlayerInputAcceptanceContract.TryResolveTimeline(
                   this.m_Director.Show,out this.m_Timeline,out string timelineFailure)){
                this.Fail("timeline: "+timelineFailure);
                this.Finish(false);
                yield break;
            }

            this.m_Result.targetIsland=this.m_Timeline.TargetIsland;
            this.m_Result.targetBody=this.m_Timeline.TargetBody;
            this.ApplyTimelineTime(this.m_Timeline.BeforeTime);
            yield return this.SettleAndCapture("before.png");
            this.m_Result.beforeLogicalEye=this.ReadLogicalEye();

            if(!this.m_Bodies.TryGetBodyRenderer(
                   this.m_Timeline.TargetIsland,this.m_Timeline.TargetBody,
                   out MeshRenderer renderer)||renderer==null||
               !renderer.gameObject.activeInHierarchy){
                this.Fail("Target renderer is unavailable after shot evaluation.");
                this.Finish(false);
                yield break;
            }

            this.m_Result.targetRendererEntityId=renderer.GetEntityId().ToString();
            this.WriteRequest(1,"click");
            this.m_Stage=AcceptanceStage.WaitClick;
            yield return this.WaitForInput();
            if(!this.m_InputApplied){
                this.Fail("Timed out waiting for the external click.");
                this.Finish(false);
                yield break;
            }

            yield return this.SettleAndCapture("after-click.png");
            this.m_InputApplied=false;
            this.WriteRequest(2,"wheel");
            this.m_Stage=AcceptanceStage.WaitWheel;
            yield return this.WaitForInput();
            if(!this.m_InputApplied){
                this.Fail("Timed out waiting for the external wheel input.");
                this.Finish(false);
                yield break;
            }

            yield return this.SettleAndCapture("after-wheel.png");
            this.m_Result.afterWheelLogicalEye=this.ReadLogicalEye();
            this.m_InputApplied=false;
            this.WriteRequest(3,"focus");
            this.m_Stage=AcceptanceStage.WaitFocus;
            yield return this.WaitForInput();
            if(!this.m_InputApplied){
                this.Fail("Timed out waiting for the external F key.");
                this.Finish(false);
                yield break;
            }

            yield return this.SettleAndCapture("after-focus.png");
            this.m_Result.afterFocusLogicalEye=this.ReadLogicalEye();
            if(string.Equals(this.m_Result.beforeLogicalEye,
                    this.m_Result.afterWheelLogicalEye,StringComparison.Ordinal)||
               string.Equals(this.m_Result.afterWheelLogicalEye,
                    this.m_Result.afterFocusLogicalEye,StringComparison.Ordinal)){
                this.Fail("Logical Camera eye did not change after external input.");
                this.Finish(false);
                yield break;
            }

            this.Finish(true);
        }

        private void OnGUI(){
            if(this.m_Result==null||this.m_Stage==AcceptanceStage.Finished){
                return;
            }

            Event input=Event.current;
            if(input!=null){
                if(this.m_Stage==AcceptanceStage.WaitClick&&
                   input.type==EventType.MouseUp&&input.button==0){
                    this.m_Result.clickReceived=true;
                    this.m_Result.clickX=input.mousePosition.x;
                    this.m_Result.clickY=input.mousePosition.y;
                    this.m_InputApplied=true;
                }else if(this.m_Stage==AcceptanceStage.WaitWheel&&
                         input.type==EventType.ScrollWheel&&
                         Mathf.Abs(input.delta.y)>0.0f){
                    this.m_Result.wheelReceived=true;
                    this.m_Result.wheelDeltaY=input.delta.y;
                    this.ApplyTimelineTime(this.m_Timeline.WheelTime);
                    this.m_InputApplied=true;
                }else if(this.m_Stage==AcceptanceStage.WaitFocus&&
                         input.type==EventType.KeyDown&&input.keyCode==KeyCode.F){
                    this.m_Result.focusReceived=true;
                    this.ApplyTimelineTime(this.m_Timeline.FocusTime);
                    this.m_InputApplied=true;
                }
            }

            if(this.m_Result.clickReceived){
                GUI.Box(new Rect(24.0f,24.0f,360.0f,68.0f),
                    "Omni Player Debug Selection\nSelected: "+this.m_Timeline.TargetBody);
            }
        }

        private IEnumerator WaitForGalaxyDependencies(){
            float deadline=Time.realtimeSinceStartup+this.m_TimeoutSeconds;
            while(Time.realtimeSinceStartup<deadline){
                this.m_Director=Object.FindFirstObjectByType<GalaxyDirector>(
                    FindObjectsInactive.Include);
                this.m_Bodies=Object.FindFirstObjectByType<GalaxyBodyRegistry>(
                    FindObjectsInactive.Include);
                Camera camera=Camera.main;
                if(camera==null){
                    camera=Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
                }

                this.m_CameraLogicalTransform=
                    camera!=null?camera.GetComponent<LogicalTransform>():null;
                if(this.m_Director!=null&&this.m_Director.Show!=null&&
                   this.m_Bodies!=null&&camera!=null&&
                   this.m_CameraLogicalTransform!=null){
                    yield break;
                }

                yield return null;
            }

            this.Fail("Galaxy dependencies did not become ready.");
        }

        private IEnumerator WaitForInput(){
            float deadline=Time.realtimeSinceStartup+this.m_TimeoutSeconds;
            while(!this.m_InputApplied&&Time.realtimeSinceStartup<deadline){
                yield return null;
            }
        }

        private IEnumerator SettleAndCapture(string fileName){
            for(int frame=0;frame<4;frame++){
                yield return null;
            }

            yield return new WaitForEndOfFrame();
            int width=Screen.width;
            int height=Screen.height;
            Texture2D texture=new Texture2D(width,height,TextureFormat.RGB24,false,false);
            texture.ReadPixels(new Rect(0.0f,0.0f,width,height),0,0,false);
            texture.Apply(false,false);
            byte[] png=ImageConversion.EncodeToPNG(texture);
            Object.Destroy(texture);
            File.WriteAllBytes(Path.Combine(this.m_OutputDirectory,fileName),png);
        }

        private void ApplyTimelineTime(double time){
            this.m_Director.SeekAndEvaluateForCapture(time);
        }

        private string ReadLogicalEye(){
            if(this.m_CameraLogicalTransform==null||
               !this.m_CameraLogicalTransform.TryGetWorldLogicalTrs(
                   out LogicalPosition3 position,out LogicalQuaternion _,
                   out LogicalVector3 _)){
                return string.Empty;
            }

            return position.ToString();
        }

        private void WriteRequest(int revision,string kind){
            InputRequest request=new InputRequest{
                nonce=this.m_Nonce,
                revision=revision,
                processId=this.m_Result.processId,
                mainWindowHandle=ResolveMainWindowHandle(),
                inputKind=kind,
                normalizedX=0.5f,
                normalizedY=0.5f,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                targetBody=this.m_Timeline.TargetBody,
            };
            WriteJsonAtomic(this.m_RequestPath,JsonUtility.ToJson(request,true));
        }

        private void Fail(string failure){
            if(this.m_Result!=null&&string.IsNullOrEmpty(this.m_Result.failure)){
                this.m_Result.failure=failure;
            }
        }

        private void Finish(bool succeeded){
            this.m_Stage=AcceptanceStage.Completing;
            this.m_Result.status=succeeded?"completed":"failed";
            this.m_Result.mainWindowHandle=ResolveMainWindowHandle();
            WriteJsonAtomic(this.m_ResultPath,JsonUtility.ToJson(this.m_Result,true));
            DeleteIfExists(this.m_RequestPath);
            this.m_Stage=AcceptanceStage.Finished;
            Debug.Log("[Omni] Galaxy Player input acceptance "+this.m_Result.status+
                ": "+this.m_ResultPath);
#if !UNITY_EDITOR
            Application.Quit(succeeded?0:2);
#endif
        }

        private static bool ContainsArgument(string[] arguments,string expected){
            for(int i=0;i<arguments.Length;i++){
                if(string.Equals(arguments[i],expected,StringComparison.OrdinalIgnoreCase)){
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetArgumentValue(
            string[] arguments,string option,out string value){
            for(int i=0;i<arguments.Length-1;i++){
                if(string.Equals(arguments[i],option,StringComparison.OrdinalIgnoreCase)){
                    value=arguments[i+1];
                    return !string.IsNullOrWhiteSpace(value);
                }
            }

            value=null;
            return false;
        }

        private static int ResolveProcessId(){
            try{
                return Process.GetCurrentProcess().Id;
            }catch(Exception){
                return 0;
            }
        }

        private static long ResolveMainWindowHandle(){
            try{
                return Process.GetCurrentProcess().MainWindowHandle.ToInt64();
            }catch(Exception){
                return 0L;
            }
        }

        private static void WriteJsonAtomic(string path,string json){
            string temporary=path+".tmp";
            File.WriteAllText(temporary,json,Utf8NoBom);
            DeleteIfExists(path);
            File.Move(temporary,path);
        }

        private static void DeleteIfExists(string path){
            if(File.Exists(path)){
                File.Delete(path);
            }
        }
    }
}
