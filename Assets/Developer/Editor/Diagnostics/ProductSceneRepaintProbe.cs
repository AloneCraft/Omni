#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 製品・段階・二分Sceneで、Scene View Repaintを1回だけ要求し、既存の
    /// duringSceneGui購読処理が戻るまでの遅延を測ります。
    /// </summary>
    internal static class ProductSceneRepaintProbe
    {
        private const double TimeoutSeconds = 10.0;
        private static bool s_Running;
        private static SceneView s_SceneView;
        private static Action<bool, string> s_Completion;
        private static double s_StartedAt;
        private static string s_ScenePath;
        private static int s_RendererCount;
        private static int s_CameraCount;

        internal static void Run(Action<bool, string> completion)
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
            if (!scene.IsValid() || !scene.isLoaded)
            {
                reasons.Add(OmniObservationReason.ExpectedSceneMissing);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(scene.path))
                {
                    reasons.Add(OmniObservationReason.UnsupportedScene);
                }
                if (scene.isDirty)
                {
                    reasons.Add(OmniObservationReason.DirtySceneLoaded);
                }
            }
            if (sceneView == null || sceneView.camera == null)
            {
                reasons.Add(OmniObservationReason.SceneViewUnavailable);
            }
            if (reasons.Count > 0)
            {
                const string message =
                    "A clean, saved active Scene and an active Scene View are required, and no other " +
                    "Scene View Repaint probe may be running.";
                completion(
                    false,
                    OmniObservationReport.Create(
                        nameof(ProductSceneRepaintProbe),
                        OmniObservationOutcome.Unavailable,
                        reasons,
                        message).PrependMarker(message));
                return;
            }

            s_Running = true;
            s_SceneView = sceneView;
            s_Completion = completion;
            s_ScenePath = scene.path;
            s_RendererCount = 0;
            s_CameraCount = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
            {
                s_RendererCount += roots[rootIndex].GetComponentsInChildren<Renderer>(true).Length;
                s_CameraCount += roots[rootIndex].GetComponentsInChildren<Camera>(true).Length;
            }

            SceneView.duringSceneGui += OnSceneGui;
            EditorApplication.update += Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting += AbortForQuit;
            s_StartedAt = EditorApplication.timeSinceStartup;
            sceneView.Repaint();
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
            Finish(
                true,
                $"PASS scene={s_ScenePath}; repaintMs={elapsedMilliseconds:F3}; " +
                $"renderers={s_RendererCount}; cameras={s_CameraCount}");
        }

        private static void Watchdog()
        {
            if (s_Running &&
                EditorApplication.timeSinceStartup - s_StartedAt >= TimeoutSeconds)
            {
                Finish(
                    false,
                    $"Scene View Repaint exceeded {TimeoutSeconds:F0}s: " +
                    $"scene={s_ScenePath}; renderers={s_RendererCount}; cameras={s_CameraCount}");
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
            completion?.Invoke(succeeded, message);
        }

        private static void AbortForReload() =>
            Finish(false, "Scene View Repaint probe aborted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(false, "Scene View Repaint probe aborted because Unity is quitting.");
    }
}
#endif
