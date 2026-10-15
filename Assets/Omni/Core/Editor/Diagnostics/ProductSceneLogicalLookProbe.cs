#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Omni.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>物理入力を介さず、論理Eye固定の回転1回と後続Repaintだけを分離測定します。</summary>
    internal static class ProductSceneLookProbe
    {
        private const double TimeoutSeconds = 10.0;
        private static bool s_Running;
        private static SceneView s_SceneView;
        private static Action<bool, string> s_Completion;
        private static double s_StartedAt;
        private static Omni.Logical.Position3 s_StartEye;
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
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }

            // 観測の前提が崩れている場合は、例外（Failed と区別できない）ではなく Unavailable の完了を返します。
            var reasons = new List<OmniObservationReason>();
            if (s_Running)
            {
                reasons.Add(OmniObservationReason.ObservationAlreadyRunning);
            }

            Scene scene = SceneManager.GetActiveScene();
            SceneView sceneView = SceneView.lastActiveSceneView;
            Omni.Logical.Position3 eye = default;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                reasons.Add(OmniObservationReason.ExpectedSceneMissing);
            }
            else if (scene.isDirty)
            {
                reasons.Add(OmniObservationReason.DirtySceneLoaded);
            }
            if (sceneView == null || sceneView.camera == null)
            {
                reasons.Add(OmniObservationReason.SceneViewUnavailable);
            }
            if (reasons.Count > 0)
            {
                const string message =
                    "A clean active Scene and a Scene View camera are required, and no other logical " +
                    "look probe may be running.";
                completion(
                    false,
                    OmniObservationReport.Create(
                        nameof(ProductSceneLookProbe),
                        OmniObservationOutcome.Unavailable,
                        reasons,
                        message).PrependMarker(message));
                return;
            }
            // Scene View がある状態で論理の視点を読めないのは、前提の崩れではなく製品の失敗です。
            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out eye))
            {
                completion(false, "The logical eye of the Scene View could not be read.");
                return;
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
            if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView, s_StartEye, s_TargetRotation))
            {
                Finish(false, "TryMoveCamera rejected the diagnostic rotation.");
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
                if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, s_StartEye, s_TargetRotation))
                {
                    _ = Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, s_StartEye, s_StartRotation);
                    Finish(false, $"Sequence step {s_AppliedStep} was rejected.");
                }
                return;
            }
            bool restored = Omni.Logical.SceneViewViewportController.TryMoveCamera(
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
                _ = Omni.Logical.SceneViewViewportController.TryMoveCamera(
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
