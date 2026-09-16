using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Debug=UnityEngine.Debug;
using Object=UnityEngine.Object;

namespace Omni.Galaxy
{
    /// <summary>
    /// 明示フラグ付きDevelopment Playerで、OSから届いた実Input Systemイベントと
    /// GPU提示結果を観測します。入力による状態変更は共通Runtimeアダプタが所有し、
    /// このRunnerは要求ファイル、証跡、画像の収集だけを行います。
    /// </summary>
    internal sealed class GalaxyPlayerInputAcceptanceRunner:MonoBehaviour
    {
        private const string EnableArgument="-omni-galaxy-player-input-acceptance";
        private const string OutputArgument="-omni-galaxy-player-input-output";
        private const string TimeoutArgument="-omni-galaxy-player-input-timeout";
        private const float DefaultTimeoutSeconds=30.0f;
        private static readonly UTF8Encoding Utf8NoBom=new UTF8Encoding(false);
        private static readonly string[] ScreenshotNames={
            "before.png",
            "after-click.png",
            "after-miss.png",
            "after-wheel-forward.png",
            "after-wheel-reverse.png",
            "after-focus.png",
            "after-rmb.png",
            "after-rmb-w.png",
        };

        [Serializable]
        private sealed class InputRequest
        {
            public int schemaVersion=2;
            public string nonce;
            public int revision;
            public int processId;
            public long mainWindowHandle;
            public string inputKind;
            public float normalizedX;
            public float normalizedY;
            public int screenWidth;
            public int screenHeight;
            public string targetIsland;
            public string targetBody;
        }

        [Serializable]
        private sealed class AcceptanceResult
        {
            public int schemaVersion=2;
            public string status;
            public string failure;
            public int processId;
            public long mainWindowHandle;
            public string unityVersion;
            public string graphicsDeviceType;
            public string qualityName;
            public string activeScene;
            public int screenWidth;
            public int screenHeight;
            public string targetIsland;
            public string targetBody;
            public string targetRendererEntityId;
            public bool clickReceived;
            public bool clickHit;
            public bool missReceived;
            public bool missHit;
            public bool wheelForwardReceived;
            public bool wheelReverseReceived;
            public bool focusReceived;
            public bool rightDragReceived;
            public bool rightDragWReceived;
[global::UnityEngine.Serialization.FormerlySerializedAs("beforeLogicalEye")]
            public string beforeEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterClickLogicalEye")]
            public string afterClickEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterMissLogicalEye")]
            public string afterMissEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterWheelForwardLogicalEye")]
            public string afterWheelForwardEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterWheelReverseLogicalEye")]
            public string afterWheelReverseEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterFocusLogicalEye")]
            public string afterFocusEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterRmbLogicalEye")]
            public string afterRmbEye;
[global::UnityEngine.Serialization.FormerlySerializedAs("afterRmbWLogicalEye")]
            public string afterRmbWEye;
            public OmniGalaxyRuntimeInputEvidence[] inputEvidence;
            public string[] screenshots;
        }

        private enum AcceptanceStage
        {
            Preparing,
            WaitClick,
            WaitMiss,
            WaitWheelForward,
            WaitWheelReverse,
            WaitFocus,
            WaitRightDrag,
            WaitRightDragW,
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
        private Omni.Logical.Transform m_CameraTransform;
        private OmniGalaxyRuntimeInputAdapter m_InputAdapter;
        private GalaxyPlayerInputAcceptanceTimeline m_Timeline;
        private AcceptanceStage m_Stage;
        private AcceptanceResult m_Result;
        private readonly List<OmniGalaxyRuntimeInputEvidence> inputEvidence=
            new List<OmniGalaxyRuntimeInputEvidence>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateFromCommandLine()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            string[] arguments=Environment.GetCommandLineArgs();
            if(!ContainsArgument(arguments,EnableArgument)||
               !TryGetArgumentValue(arguments,OutputArgument,out string outputDirectory))
            {
                return;
            }

            GameObject host=new GameObject(
                "Omni Galaxy Player Input Acceptance");
            Object.DontDestroyOnLoad(host);
            GalaxyPlayerInputAcceptanceRunner runner=
                host.AddComponent<GalaxyPlayerInputAcceptanceRunner>();
            runner.m_OutputDirectory=Path.GetFullPath(outputDirectory);
            runner.m_TimeoutSeconds=DefaultTimeoutSeconds;
            if(TryGetArgumentValue(arguments,TimeoutArgument,out string timeoutText)&&
               float.TryParse(
                   timeoutText,
                   NumberStyles.Float,
                   CultureInfo.InvariantCulture,
                   out float timeout)&&
               timeout>0.0f)
            {
                runner.m_TimeoutSeconds=timeout;
            }
#endif
        }

        private IEnumerator Start()
        {
            this.m_Stage=AcceptanceStage.Preparing;
            this.m_Nonce=Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(this.m_OutputDirectory);
            this.m_RequestPath=Path.Combine(
                this.m_OutputDirectory,
                "request.json");
            this.m_ResultPath=Path.Combine(
                this.m_OutputDirectory,
                "result.json");
            DeleteIfExists(this.m_RequestPath);
            DeleteIfExists(this.m_ResultPath);

            this.m_Result=new AcceptanceResult
            {
                status="running",
                processId=ResolveProcessId(),
                mainWindowHandle=ResolveMainWindowHandle(),
                unityVersion=Application.unityVersion,
                graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),
                qualityName=QualitySettings.names.Length>
                    QualitySettings.GetQualityLevel()
                    ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                    : string.Empty,
                activeScene=SceneManager.GetActiveScene().path,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                screenshots=ScreenshotNames,
            };

            if(SystemInfo.graphicsDeviceType!=
               UnityEngine.Rendering.GraphicsDeviceType.Direct3D12)
            {
                this.Fail(
                    "environment: runtime graphics device is not Direct3D12: "+
                    SystemInfo.graphicsDeviceType);
                this.Finish(false);
                yield break;
            }

            yield return this.WaitForGalaxyDependencies();
            if(!string.IsNullOrEmpty(this.m_Result.failure))
            {
                this.Finish(false);
                yield break;
            }

            if(!GalaxyPlayerInputAcceptanceContract.TryResolveTimeline(
                   this.m_Director.Show,
                   out this.m_Timeline,
                   out string timelineFailure))
            {
                this.Fail("product: timeline: "+timelineFailure);
                this.Finish(false);
                yield break;
            }

            this.m_Result.targetIsland=this.m_Timeline.TargetIsland;
            this.m_Result.targetBody=this.m_Timeline.TargetBody;
            if(!this.m_Bodies.TryGetBodyRenderer(
                   this.m_Timeline.TargetIsland,
                   this.m_Timeline.TargetBody,
                   out MeshRenderer renderer)||
               renderer==null||
               !renderer.gameObject.activeInHierarchy)
            {
                this.Fail(
                    "product: target renderer is not active in the actual Player state.");
                this.Finish(false);
                yield break;
            }

            this.m_Result.targetRendererEntityId=
                renderer.GetEntityId().ToString();
            if(!this.m_InputAdapter.TryGetBodyScreenPoint(
                   this.m_Timeline.TargetIsland,
                   this.m_Timeline.TargetBody,
                   out Vector2 targetScreenPoint))
            {
                this.Fail(
                    "product: target renderer has no finite projected screen point.");
                this.Finish(false);
                yield break;
            }

            this.m_InputAdapter.TryGetMissScreenPoint(
                this.m_Timeline.TargetIsland,
                this.m_Timeline.TargetBody,
                out Vector2 missScreenPoint);

            yield return this.SettleAndCapture("before.png");
            this.m_Result.beforeEye=this.ReadEye();

            yield return this.RequestAndObserve(
                1,
                "click",
                targetScreenPoint,
                "click");
            if(this.m_Result.failure!=null||this.inputEvidence.Count==0)
            {
                this.Finish(false);
                yield break;
            }
            OmniGalaxyRuntimeInputEvidence clickEvidence=
                this.inputEvidence[this.inputEvidence.Count-1];
            this.m_Result.clickReceived=true;
            this.m_Result.clickHit=clickEvidence.hit;
            this.m_Result.afterClickEye=clickEvidence.logicalEye;
            if(!clickEvidence.hit||
               !string.Equals(
                   clickEvidence.selectionId,
                   this.m_Result.targetRendererEntityId,
                   StringComparison.Ordinal)||
               !clickEvidence.outlineVisible)
            {
                this.Fail(
                    "product: actual target click did not select the target and expose its outline.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-click.png");

            yield return this.RequestAndObserve(
                2,
                "miss",
                missScreenPoint,
                "click");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            OmniGalaxyRuntimeInputEvidence missEvidence=
                this.inputEvidence[this.inputEvidence.Count-1];
            this.m_Result.missReceived=true;
            this.m_Result.missHit=missEvidence.hit;
            this.m_Result.afterMissEye=missEvidence.logicalEye;
            if(missEvidence.hit||
               !string.Equals(
                   missEvidence.selectionId,
                   this.m_Result.targetRendererEntityId,
                   StringComparison.Ordinal)||
               !missEvidence.outlineVisible)
            {
                this.Fail(
                    "product: actual miss click changed selection or lost the outline.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-miss.png");

            yield return this.RequestAndObserve(
                3,
                "wheel-forward",
                targetScreenPoint,
                "wheel");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            this.m_Result.wheelForwardReceived=true;
            this.m_Result.afterWheelForwardEye=
                this.inputEvidence[this.inputEvidence.Count-1].logicalEye;
            if(!this.inputEvidence[this.inputEvidence.Count-1].stateChanged)
            {
                this.Fail(
                    "product: forward wheel did not change the logical camera state.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-wheel-forward.png");

            yield return this.RequestAndObserve(
                4,
                "wheel-reverse",
                targetScreenPoint,
                "wheel");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            this.m_Result.wheelReverseReceived=true;
            this.m_Result.afterWheelReverseEye=
                this.inputEvidence[this.inputEvidence.Count-1].logicalEye;
            if(!this.inputEvidence[this.inputEvidence.Count-1].stateChanged)
            {
                this.Fail(
                    "product: reverse wheel did not change the logical camera state.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-wheel-reverse.png");

            yield return this.RequestAndObserve(
                5,
                "focus",
                targetScreenPoint,
                "focus");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            this.m_Result.focusReceived=true;
            this.m_Result.afterFocusEye=
                this.inputEvidence[this.inputEvidence.Count-1].logicalEye;
            if(!this.inputEvidence[this.inputEvidence.Count-1].stateChanged||
               this.inputEvidence[this.inputEvidence.Count-1].cameraDistance<=0.0f)
            {
                this.Fail(
                    "product: F focus did not change the logical camera state.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-focus.png");

            yield return this.RequestAndObserve(
                6,
                "right-drag",
                targetScreenPoint,
                "right-drag");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            this.m_Result.rightDragReceived=true;
            this.m_Result.afterRmbEye=
                this.inputEvidence[this.inputEvidence.Count-1].logicalEye;
            if(!this.inputEvidence[this.inputEvidence.Count-1].stateChanged)
            {
                this.Fail(
                    "product: RMB yaw did not change the logical camera state.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-rmb.png");

            yield return this.RequestAndObserve(
                7,
                "right-drag-w",
                targetScreenPoint,
                "right-drag-w");
            if(this.m_Result.failure!=null)
            {
                this.Finish(false);
                yield break;
            }
            this.m_Result.rightDragWReceived=true;
            this.m_Result.afterRmbWEye=
                this.inputEvidence[this.inputEvidence.Count-1].logicalEye;
            if(!this.inputEvidence[this.inputEvidence.Count-1].stateChanged)
            {
                this.Fail(
                    "product: RMB+W did not change the logical camera state.");
                this.Finish(false);
                yield break;
            }
            yield return this.SettleAndCapture("after-rmb-w.png");

            this.m_Result.inputEvidence=this.inputEvidence.ToArray();
            this.Finish(true);
        }

        private IEnumerator WaitForGalaxyDependencies()
        {
            float deadline=Time.realtimeSinceStartup+this.m_TimeoutSeconds;
            while(Time.realtimeSinceStartup<deadline)
            {
                this.m_Director=Array.Find(
                    Object.FindObjectsByType<GalaxyDirector>(FindObjectsInactive.Include),
                    item=>item.gameObject.scene==this.gameObject.scene);
                this.m_Bodies=Array.Find(
                    Object.FindObjectsByType<GalaxyBodyRegistry>(FindObjectsInactive.Include),
                    item=>item.gameObject.scene==this.gameObject.scene);
                Camera camera=Camera.main;
                if(camera==null)
                {
                    camera=Array.Find(
                        Object.FindObjectsByType<Camera>(FindObjectsInactive.Include),
                        item=>item.gameObject.scene==this.gameObject.scene);
                }

                this.m_CameraTransform=camera!=null
                    ? camera.GetComponent<Omni.Logical.Transform>()
                    : null;
                if(this.m_Director!=null&&
                   this.m_Director.Show!=null&&
                   this.m_Bodies!=null&&
                   camera!=null&&
                   this.m_CameraTransform!=null&&
                   Mouse.current!=null&&
                   Keyboard.current!=null)
                {
                    this.m_InputAdapter=this.gameObject.AddComponent<
                        OmniGalaxyRuntimeInputAdapter>();
                    this.m_InputAdapter.Configure(
                        camera,
                        this.m_Bodies,
                        this.m_CameraTransform,
                        this.m_Director);
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            this.Fail(
                "infrastructure: Galaxy dependencies or Input System devices did not become ready.");
        }

        private IEnumerator RequestAndObserve(
            int revision,
            string requestKind,
            Vector2 screenPoint,
            string expectedEvidenceKind)
        {
            if(this.m_InputAdapter==null)
            {
                this.Fail("infrastructure: runtime input adapter is unavailable.");
                yield break;
            }

            AcceptanceStage stage;
            switch(requestKind)
            {
                case "click":
                    stage=AcceptanceStage.WaitClick;
                    break;
                case "miss":
                    stage=AcceptanceStage.WaitMiss;
                    break;
                case "wheel-forward":
                    stage=AcceptanceStage.WaitWheelForward;
                    break;
                case "wheel-reverse":
                    stage=AcceptanceStage.WaitWheelReverse;
                    break;
                case "focus":
                    stage=AcceptanceStage.WaitFocus;
                    break;
                case "right-drag":
                    stage=AcceptanceStage.WaitRightDrag;
                    break;
                case "right-drag-w":
                    stage=AcceptanceStage.WaitRightDragW;
                    break;
                default:
                    this.Fail("infrastructure: unsupported acceptance request kind.");
                    yield break;
            }

            this.m_Stage=stage;
            int previousInputRevision=this.m_InputAdapter.InputRevision;
            this.WriteRequest(revision,requestKind,screenPoint);
            float deadline=Time.realtimeSinceStartup+this.m_TimeoutSeconds;
            while(Time.realtimeSinceStartup<deadline)
            {
                if(this.m_InputAdapter.InputRevision>previousInputRevision&&
                   this.m_InputAdapter.LatestEvidence!=null&&
                   string.Equals(
                       this.m_InputAdapter.LatestEvidence.inputKind,
                       expectedEvidenceKind,
                       StringComparison.Ordinal))
                {
                    this.inputEvidence.Add(
                        this.m_InputAdapter.LatestEvidence);
                    yield break;
                }

                yield return null;
            }

            this.Fail(
                "infrastructure: timed out waiting for actual "+requestKind+
                " Input System evidence.");
        }

        private IEnumerator SettleAndCapture(string fileName)
        {
            for(int frame=0;frame<4;frame++)
            {
                yield return null;
            }

            yield return new WaitForEndOfFrame();
            int width=Screen.width;
            int height=Screen.height;
            if(width<=0||height<=0)
            {
                this.Fail("infrastructure: Player screen dimensions are invalid.");
                yield break;
            }

            Texture2D texture=new Texture2D(
                width,
                height,
                TextureFormat.RGB24,
                false,
                false);
            try
            {
                texture.ReadPixels(
                    new Rect(0.0f,0.0f,width,height),
                    0,
                    0,
                    false);
                texture.Apply(false,false);
                byte[] png=ImageConversion.EncodeToPNG(texture);
                File.WriteAllBytes(
                    Path.Combine(this.m_OutputDirectory,fileName),
                    png);
            }
            finally
            {
                Object.Destroy(texture);
            }
        }

        private string ReadEye()
        {
            if(this.m_CameraTransform==null||
               !this.m_CameraTransform.TryGetWorldTrs(
                   out Omni.Logical.Position3 position,
                   out Omni.Logical.Quaternion _,
                   out Omni.Logical.Vector3 _))
            {
                return string.Empty;
            }

            return position.ToString();
        }

        private void WriteRequest(
            int revision,
            string inputKind,
            Vector2 screenPoint)
        {
            float normalizedX=Screen.width>0
                ? Mathf.Clamp01(screenPoint.x/Screen.width)
                : 0.5f;
            float normalizedY=Screen.height>0
                ? Mathf.Clamp01(screenPoint.y/Screen.height)
                : 0.5f;
            InputRequest request=new InputRequest
            {
                nonce=this.m_Nonce,
                revision=revision,
                processId=this.m_Result.processId,
                mainWindowHandle=ResolveMainWindowHandle(),
                inputKind=inputKind,
                normalizedX=normalizedX,
                normalizedY=normalizedY,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                targetIsland=this.m_Result.targetIsland,
                targetBody=this.m_Result.targetBody,
            };
            WriteJsonAtomic(
                this.m_RequestPath,
                JsonUtility.ToJson(request,true));
        }

        private void Fail(string failure)
        {
            if(this.m_Result!=null&&string.IsNullOrEmpty(this.m_Result.failure))
            {
                this.m_Result.failure=failure;
            }
        }

        private void Finish(bool succeeded)
        {
            this.m_Stage=AcceptanceStage.Completing;
            if(this.m_Result.inputEvidence==null)
            {
                this.m_Result.inputEvidence=this.inputEvidence.ToArray();
            }
            this.m_Result.status=succeeded?"completed":"failed";
            this.m_Result.mainWindowHandle=ResolveMainWindowHandle();
            WriteJsonAtomic(
                this.m_ResultPath,
                JsonUtility.ToJson(this.m_Result,true));
            DeleteIfExists(this.m_RequestPath);
            this.m_Stage=AcceptanceStage.Finished;
            Debug.Log(
                "[Omni] Galaxy Player input acceptance "+
                this.m_Result.status+": "+this.m_ResultPath);
#if !UNITY_EDITOR
            Application.Quit(succeeded?0:2);
#endif
        }

        private static bool ContainsArgument(
            string[] arguments,
            string expected)
        {
            for(int index=0;index<arguments.Length;index++)
            {
                if(string.Equals(
                       arguments[index],
                       expected,
                       StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetArgumentValue(
            string[] arguments,
            string option,
            out string value)
        {
            for(int index=0;index<arguments.Length-1;index++)
            {
                if(string.Equals(
                       arguments[index],
                       option,
                       StringComparison.OrdinalIgnoreCase))
                {
                    value=arguments[index+1];
                    return !string.IsNullOrWhiteSpace(value);
                }
            }

            value=null;
            return false;
        }

        private static int ResolveProcessId()
        {
            try
            {
                return Process.GetCurrentProcess().Id;
            }
            catch(Exception)
            {
                return 0;
            }
        }

        private static long ResolveMainWindowHandle()
        {
            try
            {
                return Process.GetCurrentProcess().MainWindowHandle.ToInt64();
            }
            catch(Exception)
            {
                return 0L;
            }
        }

        private static void WriteJsonAtomic(
            string path,
            string json)
        {
            string temporary=path+".tmp";
            File.WriteAllText(temporary,json,Utf8NoBom);
            DeleteIfExists(path);
            File.Move(temporary,path);
        }

        private static void DeleteIfExists(string path)
        {
            if(File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
