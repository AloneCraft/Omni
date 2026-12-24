using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Editor.Overlay;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 実 Editor から <see cref="OmniObservationEnvironment"/> を読む薄いアダプターです。
    /// 呼ばれた時点の値を読むだけで、購読・毎フレーム処理・Repaint の要求はしません。
    /// </summary>
    public static class OmniObservationEnvironmentReader
    {
        /// <summary>無題の Scene を表す path です。</summary>
        public const string UntitledScenePath = "<untitled>";

        /// <summary>
        /// 呼ばれた時点の Editor を読みます。<paramref name="includeOcclusion"/> が true のときだけ、
        /// Omni Overlay と Scene View に重なる浮いたウィンドウを読みます（EditorWindow の列挙を伴うため）。
        /// </summary>
        /// <param name="sceneView">遮蔽と Scene View の有無を読む対象です。null を許します。</param>
        /// <param name="includeOcclusion">遮蔽を読む場合は true です。</param>
        public static OmniObservationEnvironment Capture(SceneView sceneView, bool includeOcclusion)
        {
            var loaded = new List<string>();
            var dirty = new List<string>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded)
                {
                    continue;
                }

                string path = DescribeScenePath(scene);
                loaded.Add(path);
                if (scene.isDirty)
                {
                    dirty.Add(path);
                }
            }

            Scene activeScene = SceneManager.GetActiveScene();
            var environment = new OmniObservationEnvironment
            {
                isPlaying = EditorApplication.isPlaying,
                isPlayingOrWillChangePlaymode = EditorApplication.isPlayingOrWillChangePlaymode,
                isCompiling = EditorApplication.isCompiling,
                isUpdating = EditorApplication.isUpdating,
                scriptCompilationFailed = EditorUtility.scriptCompilationFailed,
                testRunActive = false,
                refreshPending = false,
                activeScenePath = activeScene.IsValid()
                    ? DescribeScenePath(activeScene)
                    : string.Empty,
                loadedScenePaths = loaded.ToArray(),
                dirtyScenePaths = dirty.ToArray(),
                foreground = InternalEditorUtility.isApplicationActive
                    ? OmniForegroundState.Foreground
                    : OmniForegroundState.Background,
                foregroundLossCount = OmniExternalInputBridge.ForegroundLossCount,
                hasSceneView = sceneView != null && sceneView.camera != null,
                omniOverlayExpanded = false,
                floatingWindowsOverSceneView = Array.Empty<string>(),
            };
            if (includeOcclusion && sceneView != null)
            {
                environment.omniOverlayExpanded = IsOmniOverlayExpanded(sceneView);
                environment.floatingWindowsOverSceneView = FindFloatingWindowsOver(sceneView);
            }

            return environment;
        }

        /// <summary>
        /// 観測窓の端点を読みます。<paramref name="brgCamera"/> が null なら BRG は読みません。
        /// </summary>
        /// <param name="brgCamera">BRG の culling 順番を読む Camera です。</param>
        /// <param name="observedFrames">呼び出し側が数えた描画回数です。</param>
        public static OmniObservationWindowSample SampleWindow(Camera brgCamera, long observedFrames)
        {
            var sample = new OmniObservationWindowSample
            {
                foregroundLossCount = OmniExternalInputBridge.ForegroundLossCount,
                applicationActive = InternalEditorUtility.isApplicationActive,
                observedFrames = observedFrames,
            };
            if (brgCamera != null)
            {
                sample.hasBrgSample =
                    RadialSceneBatchRendererService.TryGetCameraCullingDiagnosticsForView(
                        RadialBatchViewKey.FromCamera(brgCamera),
                        out sample.brgCullingSequence,
                        out _,
                        out _);
                sample.brgBackendGeneration =
                    RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            }

            return sample;
        }

        /// <summary>
        /// <paramref name="target"/> と画面上で重なる、ドッキングしていない EditorWindow を "Type(rect)" で返します。
        /// </summary>
        internal static string[] FindFloatingWindowsOver(EditorWindow target)
        {
            OmniScreenOccluder[] occluders = FindFloatingWindowOccluders(target);
            var result = new string[occluders.Length];
            for (int index = 0; index < occluders.Length; index++)
            {
                result[index] = occluders[index].name;
            }

            return result;
        }

        /// <summary>
        /// <paramref name="target"/> と画面上で重なる、ドッキングしていない EditorWindow を返します。名前は
        /// "Type(rect)"、矩形は <see cref="EditorWindow.position"/> と同じ画面座標で、端の小数は外側へ丸めます。
        /// </summary>
        internal static OmniScreenOccluder[] FindFloatingWindowOccluders(EditorWindow target)
        {
            if (target == null)
            {
                return Array.Empty<OmniScreenOccluder>();
            }

            var result = new List<OmniScreenOccluder>();
            Rect targetRect = target.position;
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window == null || window == target || window.docked ||
                    !window.position.Overlaps(targetRect))
                {
                    continue;
                }

                Rect position = window.position;
                int xMin = Mathf.FloorToInt(position.xMin);
                int yMin = Mathf.FloorToInt(position.yMin);
                result.Add(new OmniScreenOccluder(
                    window.GetType().Name + position,
                    new RectInt(
                        xMin,
                        yMin,
                        Mathf.CeilToInt(position.xMax) - xMin,
                        Mathf.CeilToInt(position.yMax) - yMin)));
            }

            return result.ToArray();
        }

        /// <summary>浮いたウィンドウの一覧を、失敗文に載せる 1 つの文字列にします。空なら "&lt;none&gt;" です。</summary>
        internal static string DescribeFloatingWindows(string[] windows)
        {
            return windows != null && windows.Length > 0
                ? string.Join(";", windows)
                : "<none>";
        }

        private static bool IsOmniOverlayExpanded(SceneView sceneView)
        {
            if (sceneView.overlayCanvas == null)
            {
                return false;
            }

            foreach (UnityEditor.Overlays.Overlay overlay in sceneView.overlayCanvas.overlays)
            {
                if (overlay != null && overlay.id == OmniSceneOverlay.OverlayId)
                {
                    return overlay.displayed && !overlay.collapsed;
                }
            }

            return false;
        }

        private static string DescribeScenePath(Scene scene)
        {
            return string.IsNullOrEmpty(scene.path) ? UntitledScenePath : scene.path;
        }
    }
}
