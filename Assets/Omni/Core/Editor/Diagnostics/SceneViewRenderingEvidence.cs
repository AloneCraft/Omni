#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>TerminalSceneの描画異常をworker threadも含めて種類別に保持します。</summary>
    internal sealed class RenderingErrorCapture
    {
        [Serializable]
        internal sealed class Snapshot
        {
            public int frustum;
            public int distanceForSort;
            public int distanceAlongView;
            public int destroyedSceneViewCamera;
            public int sceneViewMotionSetInputVector;
            public int otherErrorAssertOrException;
            public string[] firstMessages = new string[6];
            public string[] firstStacks = new string[6];
            public int[] threadIds = new int[6];
            public string cameraAttribution = "Unattributed; correlate with camera timeline";
            public int TargetTotal => frustum + distanceForSort + distanceAlongView;
            public int LifecycleTotal => destroyedSceneViewCamera + sceneViewMotionSetInputVector;
            public int Total => TargetTotal + LifecycleTotal + otherErrorAssertOrException;
        }

        private readonly object m_Gate = new();
        private readonly int[] m_Counts = new int[6];
        private readonly string[] m_Messages = new string[6];
        private readonly string[] m_Stacks = new string[6];
        private readonly int[] m_Threads = new int[6];

        internal static int Classify(string message, LogType type)
        {
            return Classify(message, null, type);
        }

        internal static int Classify(string message, string stack, LogType type)
        {
            if (message == null ||
                (type != LogType.Error && type != LogType.Assert && type != LogType.Exception))
                return -1;
            if ((type == LogType.Error || type == LogType.Assert) &&
                message.StartsWith("Screen position out of view frustum", StringComparison.Ordinal))
                return 0;
            if ((type == LogType.Error || type == LogType.Assert) &&
                message.StartsWith("Assertion failed on expression: 'IsFinite(distanceForSort)'",
                    StringComparison.Ordinal))
                return 1;
            if ((type == LogType.Error || type == LogType.Assert) &&
                message.StartsWith("Assertion failed on expression: 'IsFinite(distanceAlongView)'",
                    StringComparison.Ordinal))
                return 2;
            if (message.StartsWith("MissingReferenceException:", StringComparison.Ordinal) &&
                message.Contains("UnityEngine.Camera", StringComparison.Ordinal))
                return 3;
            if (message.StartsWith("NullReferenceException:", StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(stack) &&
                stack.Contains("UnityEditor.SceneViewMotion.SetInputVector", StringComparison.Ordinal))
                return 4;
            return 5;
        }

        internal void Observe(string message, string stack, LogType type)
        {
            int kind = Classify(message, stack, type);
            if (kind < 0) return;
            lock (m_Gate)
            {
                if (m_Counts[kind]++ == 0)
                {
                    m_Messages[kind] = message;
                    m_Stacks[kind] = stack;
                    m_Threads[kind] = Thread.CurrentThread.ManagedThreadId;
                }
            }
        }

        internal Snapshot Read()
        {
            lock (m_Gate)
            {
                return new Snapshot
                {
                    frustum = m_Counts[0],
                    distanceForSort = m_Counts[1],
                    distanceAlongView = m_Counts[2],
                    destroyedSceneViewCamera = m_Counts[3],
                    sceneViewMotionSetInputVector = m_Counts[4],
                    otherErrorAssertOrException = m_Counts[5],
                    firstMessages = (string[])m_Messages.Clone(),
                    firstStacks = (string[])m_Stacks.Clone(),
                    threadIds = (int[])m_Threads.Clone(),
                };
            }
        }
    }

    /// <summary>実入力runのCamera状態とログ範囲を保存し、描画段階間の不整合を比較します。</summary>
    internal sealed class SceneViewRenderingEvidence : IDisposable
    {
        [Serializable]
        internal sealed class SceneViewSample
        {
            public string phase;
            public double time;
            public string viewId;
            public string cameraId;
            public bool viewAlive;
            public bool cameraAlive;
            public bool hasPanel;
            public bool registered;
            public string title;
            public Rect windowRect;
            public string diagnostic;
        }

        [Serializable]
        internal sealed class CameraSample
        {
            public string phase;
            public double time;
            public string cameraId;
            public string viewId;
            public string logicalEye;
            public string nativeInput;
            public string nativeNavigationInput;
            public Vector3 nativeNavigationDirection;
            public float nativeNavigationSpeed;
            public string pivotWritePath;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 pivot;
            public float cameraDistance;
            public float near;
            public float far;
            public float fov;
            public float aspect;
            public bool orthographic;
            public string projection;
            public string view;
            public string culling;
            public bool matricesFinite;
            public float projectionDeterminant;
            public float cullingDeterminant;
            public Vector4 inverseProjectionFar;
            public Vector4 inverseCullingFar;
        }

        [Serializable]
        internal sealed class Acceptance
        {
            public string inputStartCondition = "NotRun";
            public string inputEvidence = "NotRun";
            public string productInvariant = "NotRun";
            public string restoration = "NotRun";

            /// <summary>観測の結果（Passed／Failed／Unavailable）です。完了するまでは NotRun です。</summary>
            public string outcome = "NotRun";

            /// <summary>観測を無効にした理由（<see cref="OmniObservationReason"/> の名前）です。</summary>
            public string[] reasons = Array.Empty<string>();
        }

        [Serializable]
        internal sealed class NativeMotionSample
        {
            public double time;
            public string viewId;
            public string cameraId;
            public bool timerAdvanced;
            public float deltaTime;
            public Vector3 localVelocity;
            public Vector3 intendedWorldStep;
            public Vector3 beforePivot;
            public Vector3 afterPivot;
            public bool matchesNativeFloatAddition;
        }

        [Serializable]
        private sealed class Report
        {
            public string runId;
            public string unityVersion;
            public string logPath;
            public long logStart;
            public long logEnd;
            public bool succeeded;
            public bool completed;
            public string phase;
            public string gitHead;
            public string[] sourceHashes;
            public string[] finalSourceHashes;
            public Acceptance acceptance;
            public string result;
            public int droppedCameraSamples;
            public RenderingErrorCapture.Snapshot errors;
            public CameraSample[] cameras;
            public CameraSample[] checkpoints;
            public SceneViewSample[] sceneViews;
            public CameraSample[] layouts;
            public string nativeMotionCapability;
            public NativeMotionSample[] nativeMotion;
        }

        private readonly List<CameraSample> m_Cameras = new();
        private readonly List<CameraSample> m_Checkpoints = new();
        private readonly List<SceneViewSample> m_SceneViews = new();
        private readonly List<CameraSample> m_Layouts = new();
        private readonly List<NativeMotionSample> m_NativeMotion = new();
        private readonly Dictionary<SceneView, (Camera camera, Vector3 pivot, Quaternion rotation,
            OmniNativeFlightStepBridge.Sample sample)> m_BeforeNativeMotion = new();
        private readonly Dictionary<SceneView, string> m_KnownViews = new();
        private readonly string m_Directory;
        private readonly string m_LogPath;
        private readonly long m_LogStart;
        private int m_Dropped;
        private bool m_Disposed;
        private readonly string m_GitHead;
        private readonly string[] m_SourceHashes;
        internal readonly RenderingErrorCapture Errors = new();
        internal readonly Acceptance Outcome = new();

        private static readonly string[] SourcePaths =
        {
            OmniProductPaths.Combine("Editor/Diagnostics/ProductSceneInteractionSmoke.cs"),
            OmniProductPaths.Combine("Editor/Diagnostics/SceneViewInputLifecycleProbe.cs"),
            OmniProductPaths.Combine("Editor/Diagnostics/SceneViewRenderingEvidence.cs"),
            OmniProductPaths.Combine("Editor/Diagnostics/OmniExternalInputBridge.cs"),
            OmniProductPaths.Combine("Editor/Viewport/Logical/SceneViewViewportController.cs"),
            OmniProductPaths.Combine("Editor/Viewport/Logical/SceneViewViewportController.NativeFlight.cs"),
            OmniProductPaths.Combine("Editor/SceneViewNavigation/OmniCameraFlyModeContextGuard.cs"),
            OmniProductPaths.Combine("Editor/SceneViewNavigation/OmniNativeFlightStepBridge.cs"),
            OmniProductPaths.Combine("Editor/SceneViewNavigation/OmniSpaceLookDriver.cs"),
            OmniProductPaths.Combine("Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs"),
            "Assets/Omni/Development/Tests/EditMode/OmniManager/SceneViewRotationContractTests.cs",
            "Tools/Invoke-OmniGalaxyExternalInput.ps1",
            "Assets/Omni/Development/Tests/EditMode/OmniManager/OmniSettingsOverlayTests.cs",
            "Assets/Omni/Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs",
        };

        internal SceneViewRenderingEvidence(string directory)
        {
            m_Directory = directory;
            Directory.CreateDirectory(directory);
            m_LogPath = Application.consoleLogPath;
            m_LogStart = LogLength(m_LogPath);
            m_GitHead = ReadGitHead();
            m_SourceHashes = ReadSourceHashes();
            Application.logMessageReceivedThreaded += Errors.Observe;
            SceneView.beforeSceneGui += BeforeScene;
            SceneView.duringSceneGui += DuringScene;
            OmniNativeFlightStepBridge.TrySubscribe(AfterNativeSceneGui);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private void BeforeScene(SceneView view)
        {
            if (view == null) return;
            if (Event.current?.type == EventType.Repaint) Sample(view.camera, "beforeSceneGui");
            if (Event.current?.type == EventType.Layout && view.camera != null && m_Layouts.Count < 1024)
                m_Layouts.Add(Capture(view.camera, "before-Layout"));
        }
        private void DuringScene(SceneView view)
        {
            if (view == null) return;
            if (Event.current?.type == EventType.Repaint) Sample(view.camera, "duringSceneGui");
            if (Event.current?.type == EventType.Layout && view.camera != null && m_Layouts.Count < 1024)
                m_Layouts.Add(Capture(view.camera, "after-Layout"));
            m_BeforeNativeMotion.Remove(view);
            if (Event.current?.type == EventType.Layout && m_NativeMotion.Count < 1024 &&
                OmniNativeFlightStepBridge.TryRead(view, out var sample))
                m_BeforeNativeMotion[view] = (view.camera, view.pivot, view.rotation, sample);
        }
        private void AfterNativeSceneGui(SceneView view)
        {
            if (ReferenceEquals(view, null) || !m_BeforeNativeMotion.Remove(view, out var before) ||
                view == null || view.camera != before.camera || before.camera == null ||
                !OmniNativeFlightStepBridge.TryRead(view, out var after)) return;
            bool advanced = before.sample.TimerStamp != after.TimerStamp &&
                ReferenceEquals(before.sample.Motion, after.Motion);
            Vector3 step = advanced ? before.rotation * (after.LocalVelocity * after.DeltaTime) : Vector3.zero;
            m_NativeMotion.Add(new NativeMotionSample
            {
                time = EditorApplication.timeSinceStartup, viewId = view.GetEntityId().ToString(),
                cameraId = before.camera.GetEntityId().ToString(), timerAdvanced = advanced,
                deltaTime = after.DeltaTime, localVelocity = after.LocalVelocity, intendedWorldStep = step,
                beforePivot = before.pivot, afterPivot = view.pivot,
                matchesNativeFloatAddition = (before.pivot + step).Equals(view.pivot),
            });
        }
        private void BeginCamera(ScriptableRenderContext context, Camera camera) =>
            Sample(camera, "beginCameraRendering/after-existing-subscribers");
        private void EndCamera(ScriptableRenderContext context, Camera camera) =>
            Sample(camera, "endCameraRendering");

        internal void SampleSceneViews(string phase)
        {
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view != null) m_KnownViews[view] = view.GetEntityId().ToString();
                m_SceneViews.Add(CaptureSceneView(view, phase));
            }
            foreach (var known in m_KnownViews)
                if (known.Key == null)
                    m_SceneViews.Add(new SceneViewSample { phase = phase, viewId = known.Value,
                        time = EditorApplication.timeSinceStartup, diagnostic = "owned-or-observed-view-destroyed" });
        }

        internal static SceneViewSample CaptureSceneView(SceneView view, string phase)
        {
            var sample = new SceneViewSample { phase = phase, viewAlive = view != null,
                time = EditorApplication.timeSinceStartup };
            // A destroyed Unity object can still be referenced by an IMGUI delegate.
            // Keep its cached identity even when Unity's overloaded null says it is dead.
            if (!ReferenceEquals(view, null)) sample.viewId = view.GetEntityId().ToString();
            if (view == null)
            {
                sample.diagnostic = "scene-view-destroyed";
                return sample;
            }

            try
            {
                sample.viewId = view.GetEntityId().ToString();
                sample.registered = SceneView.sceneViews.Contains(view);
                sample.title = view.titleContent?.text;
                sample.windowRect = view.position;
                sample.hasPanel = view.rootVisualElement?.panel != null;
                Camera camera = view.camera;
                sample.cameraAlive = camera != null;
                sample.cameraId = camera != null ? camera.GetEntityId().ToString() : "none";
                sample.diagnostic = sample.cameraAlive ? "alive" : "camera-unavailable";
            }
            catch (Exception exception)
            {
                sample.diagnostic = exception.GetType().Name + ": " + exception.Message;
            }
            return sample;
        }

        internal void Sample(Camera camera, string phase)
        {
            if (camera == null) return;
            if (phase == "initial" || phase == "before-input" || phase == "after-settle" || phase == "restored")
                m_Checkpoints.Add(Capture(camera, phase));
            if (m_Cameras.Count >= 512) { m_Dropped++; return; }
            m_Cameras.Add(Capture(camera, phase));
        }

        internal static CameraSample Capture(Camera camera, string phase)
        {
            Matrix4x4 p = camera.projectionMatrix;
            Matrix4x4 v = camera.worldToCameraMatrix;
            Matrix4x4 c = camera.cullingMatrix;
            var sample = new CameraSample
            {
                phase = phase, time = EditorApplication.timeSinceStartup,
                cameraId = camera.GetEntityId().ToString(),
                position = camera.transform.position, rotation = camera.transform.rotation,
                near = camera.nearClipPlane, far = camera.farClipPlane,
                fov = camera.fieldOfView, aspect = camera.aspect, orthographic = camera.orthographic,
                projection = p.ToString("G9"), view = v.ToString("G9"), culling = c.ToString("G9"),
                matricesFinite = IsFinite(p) && IsFinite(v) && IsFinite(c),
                projectionDeterminant = p.determinant, cullingDeterminant = c.determinant,
                inverseProjectionFar = p.inverse * new Vector4(0, 0, 1, 1),
                inverseCullingFar = c.inverse * new Vector4(0, 0, 1, 1),
            };
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView == null || sceneView.camera != camera) continue;
                sample.viewId = sceneView.GetEntityId().ToString();
                sample.pivot = sceneView.pivot;
                sample.cameraDistance = sceneView.cameraDistance;
                sample.nativeInput = Omni.Logical.SceneViewViewportController.DescribeNativeInputForDiagnostics(sceneView);
                sample.nativeNavigationInput = Omni.Editor.SceneViewNavigation.OmniSceneNavigationInputBridge.GetInputState(out var input).ToString();
                sample.nativeNavigationDirection = input.LocalDirection;
                sample.nativeNavigationSpeed = sceneView.cameraSettings.speed;
                if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out var eye))
                    sample.logicalEye = eye.ToString();
                if (Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(sceneView, out var state))
                    sample.pivotWritePath = state.PivotWritePath.ToString();
                break;
            }
            return sample;
        }

        internal static bool IsFinite(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++) if (!float.IsFinite(matrix[i])) return false;
            return true;
        }

        internal void Save(bool succeeded, string result)
        {
            Dispose();
            WriteReport("result.json", true, succeeded, "completed", result);
        }

        internal void Checkpoint(string phase)
        {
            WriteReport("progress.json", false, false, phase, "In progress; not an acceptance result");
        }

        private void WriteReport(string file, bool completed, bool succeeded, string phase, string result)
        {
            File.WriteAllText(Path.Combine(m_Directory, file), JsonUtility.ToJson(new Report
            {
                runId = Path.GetFileName(m_Directory), unityVersion = Application.unityVersion,
                completed = completed, phase = phase, gitHead = m_GitHead, sourceHashes = m_SourceHashes,
                finalSourceHashes = ReadSourceHashes(), acceptance = Outcome,
                logPath = m_LogPath, logStart = m_LogStart, logEnd = LogLength(m_LogPath),
                succeeded = succeeded, result = result, errors = Errors.Read(),
                cameras = m_Cameras.ToArray(), droppedCameraSamples = m_Dropped,
                checkpoints = m_Checkpoints.ToArray(),
                sceneViews = m_SceneViews.ToArray(),
                layouts = m_Layouts.ToArray(),
                nativeMotionCapability = OmniNativeFlightStepBridge.Diagnostic,
                nativeMotion = m_NativeMotion.ToArray(),
            }, true));
        }

        private static string ReadGitHead()
        {
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "git", Arguments = "rev-parse HEAD", UseShellExecute = false,
                    CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                });
                return process != null && process.WaitForExit(2000) && process.ExitCode == 0
                    ? process.StandardOutput.ReadToEnd().Trim() : "Unavailable";
            }
            catch (Exception exception) { return "Unavailable: " + exception.GetType().Name; }
        }

        private static string[] ReadSourceHashes()
        {
            var hashes = new List<string>();
            foreach (string path in SourcePaths)
            {
                using var sha = SHA256.Create();
                using var stream = File.OpenRead(Path.Combine(Application.dataPath, "..", path));
                hashes.Add(path + ":" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""));
            }
            return hashes.ToArray();
        }

        private static long LogLength(string path) => File.Exists(path) ? new FileInfo(path).Length : -1;
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            Application.logMessageReceivedThreaded -= Errors.Observe;
            SceneView.beforeSceneGui -= BeforeScene;
            SceneView.duringSceneGui -= DuringScene;
            OmniNativeFlightStepBridge.Unsubscribe(AfterNativeSceneGui);
            m_BeforeNativeMotion.Clear();
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
        }
    }

    /// <summary>Sceneを描画しないpreview Cameraで位置・投影だけを変え、native culling取得を比較します。</summary>
    internal static class SceneCameraCullingProbe
    {
        [Serializable]
        private sealed class Case
        {
            public string name;
            public SceneViewRenderingEvidence.CameraSample camera;
            public bool returned;
            public bool parametersFinite;
            public Vector3 origin;
            public RenderingErrorCapture.Snapshot errors;
        }
        [Serializable]
        private sealed class Report { public Case[] cases; }

        internal static void Run(Action<bool, string> completion)
        {
            Camera source = SceneView.lastActiveSceneView?.camera;
            if (source == null) throw new InvalidOperationException("An active Scene View is required.");
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "TestResults", "SceneViewCulling", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(directory);
            var cases = new List<Case>();
            Scene preview = EditorSceneManager.NewPreviewScene();
            var go = new GameObject("Omni isolated culling probe") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(go, preview);
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            try
            {
                foreach (Vector3 position in new[] { Vector3.zero,
                    new Vector3(130000000f, -4440000f, 42400000f) })
                foreach (bool reconstructed in new[] { false, true })
                foreach (float far in new[] { source.farClipPlane, 1000000f })
                {
                    camera.CopyFrom(source);
                    camera.enabled = false;
                    camera.transform.SetPositionAndRotation(position, source.transform.rotation);
                    camera.ResetWorldToCameraMatrix();
                    camera.farClipPlane = far;
                    if (reconstructed)
                        camera.projectionMatrix = Matrix4x4.Perspective(
                            camera.fieldOfView, camera.aspect, camera.nearClipPlane, far);
                    camera.ResetCullingMatrix();
                    var capture = new RenderingErrorCapture();
                    var item = new Case
                    {
                        name = (position == Vector3.zero ? "origin" : "huge") +
                            (reconstructed ? "/reconstructed-projection" : "/copied-projection") + "/far=" + far,
                        camera = SceneViewRenderingEvidence.Capture(camera, "before-TryGetCullingParameters"),
                    };
                    Application.logMessageReceivedThreaded += capture.Observe;
                    try
                    {
                        item.returned = camera.TryGetCullingParameters(false, out var parameters);
                        item.origin = parameters.origin;
                        item.parametersFinite = item.returned &&
                            SceneViewRenderingEvidence.IsFinite(parameters.cullingMatrix) &&
                            float.IsFinite(parameters.origin.x) && float.IsFinite(parameters.origin.y) &&
                            float.IsFinite(parameters.origin.z);
                        for (int i = 0; i < parameters.cullingPlaneCount && item.parametersFinite; i++)
                        {
                            Plane plane = parameters.GetCullingPlane(i);
                            item.parametersFinite &= float.IsFinite(plane.distance) &&
                                float.IsFinite(plane.normal.x) && float.IsFinite(plane.normal.y) &&
                                float.IsFinite(plane.normal.z);
                        }
                    }
                    finally { Application.logMessageReceivedThreaded -= capture.Observe; }
                    item.errors = capture.Read();
                    cases.Add(item);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            string path = Path.Combine(directory, "culling-probe.json");
            File.WriteAllText(path, JsonUtility.ToJson(new Report { cases = cases.ToArray() }, true));
            completion(true, "Probe completed (diagnostic, not acceptance): " + path);
        }
    }
}
#endif
