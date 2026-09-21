#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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
            public string[] firstMessages = new string[3];
            public string[] firstStacks = new string[3];
            public int[] threadIds = new int[3];
            public string cameraAttribution = "Unattributed; correlate with camera timeline";
            public int Total => frustum + distanceForSort + distanceAlongView;
        }

        private readonly object m_Gate = new();
        private readonly int[] m_Counts = new int[3];
        private readonly string[] m_Messages = new string[3];
        private readonly string[] m_Stacks = new string[3];
        private readonly int[] m_Threads = new int[3];

        internal static int Classify(string message, LogType type)
        {
            if (message == null || (type != LogType.Error && type != LogType.Assert))
                return -1;
            if (message.StartsWith("Screen position out of view frustum", StringComparison.Ordinal))
                return 0;
            if (message.StartsWith("Assertion failed on expression: 'IsFinite(distanceForSort)'",
                    StringComparison.Ordinal))
                return 1;
            if (message.StartsWith("Assertion failed on expression: 'IsFinite(distanceAlongView)'",
                    StringComparison.Ordinal))
                return 2;
            return -1;
        }

        internal void Observe(string message, string stack, LogType type)
        {
            int kind = Classify(message, type);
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
        internal sealed class CameraSample
        {
            public string phase;
            public double time;
            public string cameraId;
            public string viewId;
            public string logicalEye;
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
        private sealed class Report
        {
            public string runId;
            public string unityVersion;
            public string logPath;
            public long logStart;
            public long logEnd;
            public bool succeeded;
            public string result;
            public int droppedCameraSamples;
            public RenderingErrorCapture.Snapshot errors;
            public CameraSample[] cameras;
            public CameraSample[] checkpoints;
        }

        private readonly List<CameraSample> m_Cameras = new();
        private readonly List<CameraSample> m_Checkpoints = new();
        private readonly string m_Directory;
        private readonly string m_LogPath;
        private readonly long m_LogStart;
        private int m_Dropped;
        private bool m_Disposed;
        internal readonly RenderingErrorCapture Errors = new();

        internal SceneViewRenderingEvidence(string directory)
        {
            m_Directory = directory;
            Directory.CreateDirectory(directory);
            m_LogPath = Application.consoleLogPath;
            m_LogStart = LogLength(m_LogPath);
            Application.logMessageReceivedThreaded += Errors.Observe;
            SceneView.beforeSceneGui += BeforeScene;
            SceneView.duringSceneGui += DuringScene;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private void BeforeScene(SceneView view)
        {
            if (Event.current?.type == EventType.Repaint) Sample(view.camera, "beforeSceneGui");
        }
        private void DuringScene(SceneView view)
        {
            if (Event.current?.type == EventType.Repaint) Sample(view.camera, "duringSceneGui");
        }
        private void BeginCamera(ScriptableRenderContext context, Camera camera) =>
            Sample(camera, "beginCameraRendering/after-existing-subscribers");
        private void EndCamera(ScriptableRenderContext context, Camera camera) =>
            Sample(camera, "endCameraRendering");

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
            File.WriteAllText(Path.Combine(m_Directory, "result.json"), JsonUtility.ToJson(new Report
            {
                runId = Path.GetFileName(m_Directory), unityVersion = Application.unityVersion,
                logPath = m_LogPath, logStart = m_LogStart, logEnd = LogLength(m_LogPath),
                succeeded = succeeded, result = result, errors = Errors.Read(),
                cameras = m_Cameras.ToArray(), droppedCameraSamples = m_Dropped,
                checkpoints = m_Checkpoints.ToArray(),
            }, true));
        }

        private static long LogLength(string path) => File.Exists(path) ? new FileInfo(path).Length : -1;
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            Application.logMessageReceivedThreaded -= Errors.Observe;
            SceneView.beforeSceneGui -= BeforeScene;
            SceneView.duringSceneGui -= DuringScene;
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
