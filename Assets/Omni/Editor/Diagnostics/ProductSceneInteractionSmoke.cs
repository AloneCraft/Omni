#if UNITY_EDITOR
using System;
using System.IO;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 製品Sceneを変更せず、実Windows入力によるScene Viewの基本操作とGPU提示を確認します。
    /// </summary>
    internal static class ProductSceneInteractionSmoke
    {
        private const int SettleUpdateCount = 5;
        private static bool s_Running;
        private static SceneView s_SceneView;
        private static Action<bool, string> s_Completion;
        private static string s_ScenePath;
        private static string s_BeforePath;
        private static string s_AfterPath;
        private static int s_RemainingUpdates;
        private static Quaternion s_StartRotation;
        private static Omni.Logical.Position3 s_StartEye;
        private static bool s_HasStartEye;
        private static Quaternion s_RestoreRotation;
        private static Omni.Logical.Position3 s_RestoreEye;
        private static bool s_HasRestoreEye;
        private static float s_RestoreSize;
        private static bool s_RestoreOrthographic;
        private static bool s_RestoreIn2DMode;
        private static bool s_RestoreRotationLocked;
        private static GameObject s_RestoreSelection;
        private static string s_InputEvidence;
        private static bool s_CaptureEvidence;

        internal static void Run(Action<bool, string> completion)
        {
            RunCore(captureEvidence: true, completion);
        }

        internal static void RunMotionOnly(Action<bool, string> completion)
        {
            RunCore(captureEvidence: false, completion);
        }

        private static void RunCore(bool captureEvidence, Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "A product Scene interaction smoke is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrWhiteSpace(scene.path))
            {
                throw new InvalidOperationException("The active product Scene is unavailable.");
            }
            bool productScene =
                scene.path.StartsWith("Assets/Omni/Demo/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Development/Acceptance/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Development/ReferenceScenes/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Development/Tests/Functions/", StringComparison.Ordinal);
            bool interactionStage = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/",
                StringComparison.Ordinal);
            bool cameraCombinationBisection = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/CameraCombinationBisection/",
                StringComparison.Ordinal);
            bool tmpRadialDiagnostic = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/TmpRadialDiagnostics/",
                StringComparison.Ordinal);
            if (!productScene && !interactionStage &&
                !cameraCombinationBisection && !tmpRadialDiagnostic)
            {
                throw new InvalidOperationException(
                    "Interaction smoke only accepts product or staged verification Scenes.");
            }
            if (scene.isDirty)
            {
                throw new InvalidOperationException(
                    "Product Scene smoke refuses an unsaved active Scene.");
            }
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }

            s_Running = true;
            s_SceneView = sceneView;
            s_Completion = completion;
            s_ScenePath = scene.path;
            s_RestoreRotation = sceneView.rotation;
            s_HasRestoreEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out s_RestoreEye);
            s_RestoreSize = sceneView.size;
            s_RestoreOrthographic = sceneView.orthographic;
            s_RestoreIn2DMode = sceneView.in2DMode;
            s_RestoreRotationLocked = sceneView.isRotationLocked;
            s_RestoreSelection = Selection.activeGameObject;
            s_InputEvidence = string.Empty;
            s_CaptureEvidence = captureEvidence;

            // Product Sceneの内容ではなくScene Viewの基本操作を検証するため、現在の
            // ユーザー設定に依存しない透視・回転可能状態へ一時的に揃えます。終了時に
            // 必ず保存値へ復元します。
            sceneView.in2DMode = false;
            sceneView.orthographic = false;
            sceneView.isRotationLocked = false;
            sceneView.Repaint();

            string slug = Path.GetFileNameWithoutExtension(scene.path);
            string outputDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                "TestResults",
                "SceneSweep",
                "Interactions",
                slug));
            Directory.CreateDirectory(outputDirectory);
            s_BeforePath = Path.Combine(outputDirectory, "before.png");
            s_AfterPath = Path.Combine(outputDirectory, "after.png");

            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting += AbortForQuit;
            if (s_CaptureEvidence)
            {
                RequestCapture(s_BeforePath, BeginInput);
            }
            else
            {
                BeginInput();
            }
        }

        internal static bool IsHorizontalLookDominantForTesting(
            Quaternion start,
            Quaternion actual,
            out string diagnostic)
        {
            float rotationDegrees = Quaternion.Angle(start, actual);
            Vector3 actualForward = actual * Vector3.forward;
            float horizontal = Vector3.Dot(actualForward, start * Vector3.right);
            float vertical = Vector3.Dot(actualForward, start * Vector3.up);
            float allowedVertical = Mathf.Max(0.02f, Mathf.Abs(horizontal) * 0.25f);
            bool valid = rotationDegrees >= 0.1f &&
                Mathf.Abs(horizontal) >= 0.01f &&
                Mathf.Abs(vertical) <= allowedVertical;
            diagnostic =
                $"rotation={rotationDegrees:G6}deg, horizontal={horizontal:G6}, " +
                $"vertical={vertical:G6}, allowedVertical={allowedVertical:G6}";
            return valid;
        }

        private static void BeginInput()
        {
            OmniSpaceLookDriver.ResetDiagnosticsForTesting(s_SceneView);
            s_StartRotation = s_SceneView.rotation;
            s_HasStartEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out s_StartEye);

            Camera camera = s_SceneView.camera;
            var start = new Vector2(camera.pixelWidth * 0.68f, camera.pixelHeight * 0.72f);
            var end = start + new Vector2(120.0f, 0.0f);
            string startDiagnostic = "not-checked";
            string endDiagnostic = "not-checked";
            if (!OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, start, out startDiagnostic) ||
                !OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, end, out endDiagnostic))
            {
                Finish(false,
                    $"Scene canvas rejected RMB path. start={startDiagnostic}, " +
                    $"end={endDiagnostic}");
                return;
            }

            OmniExternalInputBridge.RequestRightDrag(
                s_SceneView,
                start,
                end,
                (succeeded, evidence) =>
                {
                    if (!s_Running)
                    {
                        return;
                    }
                    s_InputEvidence = evidence;
                    if (!succeeded)
                    {
                        Finish(false, "External RMB drag failed: " + evidence);
                        return;
                    }

                    s_RemainingUpdates = SettleUpdateCount;
                    EditorApplication.update += SettleAfterInput;
                    s_SceneView.Repaint();
                });
        }

        private static void SettleAfterInput()
        {
            if (!s_Running)
            {
                EditorApplication.update -= SettleAfterInput;
                return;
            }

            s_SceneView.Repaint();
            if (--s_RemainingUpdates > 0)
            {
                return;
            }

            EditorApplication.update -= SettleAfterInput;
            Quaternion actualRotation = s_SceneView.rotation;
            bool horizontal = IsHorizontalLookDominantForTesting(
                s_StartRotation, actualRotation, out string rotationDiagnostic);
            bool hasActualEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out Omni.Logical.Position3 actualEye);
            bool eyeStable = !s_HasStartEye || (hasActualEye && actualEye.Equals(s_StartEye));
            string driverDiagnostic = DescribeSpaceLookDriver();
            if (!horizontal || !eyeStable)
            {
                string failure =
                    $"RMB contract failed: horizontal={horizontal}, eyeStable={eyeStable}, " +
                    $"eyeAvailable={hasActualEye}, {rotationDiagnostic}; " +
                    $"spaceLook={driverDiagnostic}; {s_InputEvidence}";
                if (s_CaptureEvidence)
                {
                    // 操作契約が失敗した場合こそ、実入力後のGPU状態を原因分析へ残します。
                    // capture完了後に復元するため、壊れたカメラ状態を証拠なしで消しません。
                    RequestCapture(
                        s_AfterPath,
                        () => Finish(false,
                            failure + $"; before={s_BeforePath}; after={s_AfterPath}"));
                }
                else
                {
                    Finish(false, failure);
                }
                return;
            }

            string success =
                $"PASS scene={s_ScenePath}; eyeStable={eyeStable}; " +
                $"{rotationDiagnostic}; spaceLook={driverDiagnostic}; {s_InputEvidence}";
            if (!s_CaptureEvidence)
            {
                Finish(true, success + "; capture=skipped-motion-only");
                return;
            }

            RequestCapture(
                s_AfterPath,
                () => Finish(true,
                    success + $"; before={s_BeforePath}; after={s_AfterPath}"));
        }

        private static string DescribeSpaceLookDriver()
        {
            if (!OmniSpaceLookDriver.TryGetLastDiagnostics(
                    s_SceneView,
                    out OmniSpaceLookDriver.SpaceLookDiagnostics diagnostics))
            {
                return "unobserved";
            }

            return
                $"completed={diagnostics.Completed}, " +
                $"delta={diagnostics.CumulativeDelta}, " +
                $"applied={diagnostics.AppliedDragEventCount}, " +
                $"hasRotation={diagnostics.HasLastAppliedRotation}, " +
                $"state={diagnostics.Diagnostic}";
        }

        private static void RequestCapture(string path, Action continuation)
        {
            OmniExternalInputBridge.RequestSceneViewCapture(
                s_SceneView,
                path,
                (succeeded, evidence) =>
                {
                    if (!s_Running)
                    {
                        return;
                    }
                    if (!succeeded || !File.Exists(path) || new FileInfo(path).Length <= 0)
                    {
                        Finish(false,
                            $"Scene View GPU presentation capture failed: {path}; {evidence}");
                        return;
                    }
                    continuation();
                });
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            EditorApplication.update -= SettleAfterInput;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniExternalInputBridge.CancelWithoutCallback();
            try
            {
                if (s_SceneView != null)
                {
                    s_SceneView.in2DMode = s_RestoreIn2DMode;
                    s_SceneView.isRotationLocked = s_RestoreRotationLocked;
                    s_SceneView.orthographic = s_RestoreOrthographic;
                    s_SceneView.size = s_RestoreSize;
                    if (s_HasRestoreEye)
                    {
                        if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                                s_SceneView, s_RestoreEye, s_RestoreRotation))
                        {
                            throw new InvalidOperationException(
                                "Could not restore the logical Scene View camera.");
                        }
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreRotation;
                    }
                    s_SceneView.Repaint();
                }
                Selection.activeGameObject = s_RestoreSelection;
                Scene active = SceneManager.GetActiveScene();
                if (!active.IsValid() || !string.Equals(
                        active.path, s_ScenePath, StringComparison.Ordinal) || active.isDirty)
                {
                    throw new InvalidOperationException(
                        "Product Scene identity or clean state changed during smoke verification.");
                }
            }
            catch (Exception restoreException)
            {
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                s_SceneView = null;
                s_ScenePath = null;
                s_BeforePath = null;
                s_AfterPath = null;
                s_InputEvidence = null;
                s_CaptureEvidence = false;
                completion?.Invoke(succeeded, message);
            }
        }

        private static void AbortForReload() =>
            Finish(false, "Product Scene interaction smoke aborted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(false, "Product Scene interaction smoke aborted because Unity is quitting.");
    }
}
#endif
