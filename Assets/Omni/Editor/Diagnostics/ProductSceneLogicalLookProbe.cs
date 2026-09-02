#if UNITY_EDITOR
using System;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>物理入力を介さず、論理Eye固定の回転1回と後続Repaintだけを分離測定します。</summary>
    internal static class ProductSceneLogicalLookProbe
    {
        private const double TimeoutSeconds = 10.0;
        private static bool s_Running;
        private static SceneView s_SceneView;
        private static Action<bool, string> s_Completion;
        private static double s_StartedAt;
        private static LogicalPosition3 s_StartEye;
        private static Quaternion s_StartRotation;
        private static Quaternion s_TargetRotation;
        private static string s_ScenePath;
        private static bool s_Sequence;
        private static int s_AppliedStep;

        internal static void Run(Action<bool, string> completion)
        {
            RunCore(false, completion);
        }

        internal static void RunSequence(Action<bool, string> completion)
        {
            RunCore(true, completion);
        }

        private static void RunCore(bool sequence, Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException("A logical look probe is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (!scene.IsValid() || !scene.isLoaded || scene.isDirty ||
                sceneView == null || sceneView.camera == null || completion == null ||
                !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 eye))
            {
                throw new InvalidOperationException(
                    "A clean active Scene and logical Scene View camera are required.");
            }

            s_Running = true;
            s_SceneView = sceneView;
            s_Completion = completion;
            s_ScenePath = scene.path;
            s_StartEye = eye;
            s_StartRotation = sceneView.rotation;
            s_Sequence = sequence;
            s_AppliedStep = 1;
            s_TargetRotation = ResolveTargetRotation(s_AppliedStep);
            SceneView.duringSceneGui += OnSceneGui;
            EditorApplication.update += Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting += AbortForQuit;
            s_StartedAt = EditorApplication.timeSinceStartup;
            if (!SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, s_StartEye, s_TargetRotation))
            {
                Finish(false, "TryMoveLogicalCamera rejected the diagnostic rotation.");
            }
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (!s_Running || !ReferenceEquals(sceneView, s_SceneView) ||
                Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            double elapsedMilliseconds =
                (EditorApplication.timeSinceStartup - s_StartedAt) * 1000.0;
            float appliedDegrees = Quaternion.Angle(s_StartRotation, sceneView.rotation);
            if (s_Sequence && s_AppliedStep < 3)
            {
                s_AppliedStep++;
                s_TargetRotation = ResolveTargetRotation(s_AppliedStep);
                if (!SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        sceneView, s_StartEye, s_TargetRotation))
                {
                    _ = SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        sceneView, s_StartEye, s_StartRotation);
                    Finish(false, $"Sequence step {s_AppliedStep} was rejected.");
                }
                return;
            }
            bool restored = SceneViewLogicalViewportController.TryMoveLogicalCamera(
                sceneView, s_StartEye, s_StartRotation);
            Finish(
                restored && appliedDegrees >= 0.1f,
                $"scene={s_ScenePath}; logicalLookRepaintMs={elapsedMilliseconds:F3}; " +
                $"appliedDegrees={appliedDegrees:F3}; steps={s_AppliedStep}; restored={restored}");
        }

        private static void Watchdog()
        {
            if (s_Running &&
                EditorApplication.timeSinceStartup - s_StartedAt >= TimeoutSeconds)
            {
                _ = SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    s_SceneView, s_StartEye, s_StartRotation);
                Finish(false, $"Logical look Repaint exceeded {TimeoutSeconds:F0}s: {s_ScenePath}");
            }
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }
            s_Running = false;
            SceneView.duringSceneGui -= OnSceneGui;
            EditorApplication.update -= Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            s_SceneView = null;
            s_ScenePath = null;
            s_Sequence = false;
            s_AppliedStep = 0;
            completion?.Invoke(succeeded, message);
        }

        private static Quaternion ResolveTargetRotation(int step) =>
            Quaternion.AngleAxis(5.0f * step, s_StartRotation * Vector3.up) * s_StartRotation;

        private static void AbortForReload() =>
            Finish(false, "Logical look probe aborted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(false, "Logical look probe aborted because Unity is quitting.");
    }
}
#endif
