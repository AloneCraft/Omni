using Omni.Editor.Viewport;
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// S03の合成対象を一つずつ分離描画するためのEditor専用Layer契約です。
    /// Scene Builderと実GPU検証が同じ番号を正本として共有します。
    /// </summary>
    public static class InteractionStageBoundaryLayers
    {
        public const int UnityMoon = 30;
        public const int UnityForeground = 29;
        public const int RadialMoon = 28;
        public const int RadialForeground = 27;
        public const int RadialOutside = 26;
    }

    /// <summary>
    /// S03で安全域面の深度合成と安全域線の画面一致を実GPU検証する入口です。
    /// </summary>
    internal static class InteractionStageBoundaryGpu
    {
        internal const int MaximumFaceEdgeDistancePixels = 1;

        private const int SettleUpdates = 6;
        private const int DifferenceThreshold = 4;
        private const int CompositionTolerance = 3;
        private const int MaximumExternalCaptureRetries = 2;
        private const double MaximumAlignmentGeometryChangedRatio = 0.20;
        private const float BoundaryOpacity = 0.25f;
        private const float UnityReferenceNearClip = 1.0f;
        private const double OverallTimeoutSeconds = 300.0;
        private const string RequiredSceneName = "S03_BoundaryComposition";
        private const string GalaxySceneName = "Galaxy";

        private enum DisplayPath
        {
            Unity,
            Legacy,
            Brg,
        }

        private enum CaptureKind
        {
            AlignmentBaseline,
            AlignmentEdges,
            AlignmentFace,
            CompositionBaseline,
            CompositionFace,
            CompositionFaceColour,
        }

        private sealed class CaptureSpec
        {
            internal DisplayPath Path;
            internal CaptureKind Kind;
            internal string Id;
            internal int FaceIndex = -1;
            internal Vector3 Eye;
            internal Quaternion Rotation;
            internal int CullingMask;
            internal string TargetName;
            internal bool ExpectBlend;
            internal bool UseTenKilometerOriginalFar;
            internal string OutputPath;
            internal string RuntimeDiagnostic;
            internal bool CameraMatricesRecorded;
            internal Matrix4x4 WorldToCameraMatrix;
            internal Matrix4x4 ProjectionMatrix;
            internal bool CapturePixelRecorded;
            internal Vector2Int CapturePixelFromTopLeft;
            internal int ExternalCaptureRetryCount;
            internal bool BeginPacketRecorded;
            internal RadialGlobalRenderSystem.SharedCameraPacket BeginPacket;
            internal EntityId BeginPacketCameraId;
            internal float OriginalFarBeforeRender;
        }

        private sealed class ImageData
        {
            internal int Width;
            internal int Height;
            internal Color32[] Pixels;
        }

        private static readonly string[] CompositionScenarioIds =
        {
            "Unity.InsideBehind",
            "Unity.InsideFront",
            "Unity.OutsideBehind",
            "Legacy.InsideBehind",
            "Legacy.InsideFront",
            "Legacy.OutsideBehind",
            "Legacy.InsideBehindOblique",
            "Legacy.InsideFrontOblique",
            "Brg.InsideBehind",
            "Brg.InsideFront",
            "Brg.OutsideBehind",
            "Brg.InsideBehindOblique",
            "Brg.InsideFrontOblique",
        };

        private static readonly List<CaptureSpec> Captures = new();
        private static readonly Dictionary<string, CaptureSpec> CaptureById = new();
        private static readonly Vector3 AlignmentEye = new(30000.0f, 30000.0f, 30000.0f);
        private static readonly Quaternion AlignmentRotation =
            Quaternion.LookRotation(-AlignmentEye.normalized, Vector3.up);

        private static Action<bool, string> s_Completion;
        private static SceneView s_SceneView;
        private static OmniViewState s_ViewState;
        private static int s_CaptureIndex;
        private static int s_RemainingUpdates;
        private static bool s_SpecConfigured;
        private static bool s_CaptureRunning;
        private static bool s_Running;
        private static bool s_AlignmentOnly;
        // 54キャプチャの原因調査専用の絞り込み。nullなら通常のフル受入(54枚)。
        // 非nullなら`CompositionScenarioIds`の1件だけを実行する診断専用モードで、
        // 受入証跡としては使えない(専用サブディレクトリへ出力し、report.txtの
        // 分母もリテラルの/3・/9ではなく明示的に「FILTERED」であることを書く)。
        private static string s_ScenarioFilter;
        private static double s_Deadline;
        private static string s_OutputDirectory;

        private static UnityEngine.Object[] s_RestoreSelection;
        private static Omni.Logical.Position3 s_RestoreEye;
        private static bool s_HasRestoreEye;
        private static Quaternion s_RestoreRotation;
        private static float s_RestoreSize;
        private static bool s_RestoreOrthographic;
        private static bool s_RestoreIn2DMode;
        private static int s_RestoreCullingMask;
        private static int s_RestoreVisibleLayers;
        private static float s_RestoreNearClip;
        private static float s_RestoreFarClip;
        private static bool s_RestoreComparisonMode;
        private static bool s_RestoreUseGameCameraAsWarpCenter;
        private static Camera s_RestoreWarpCameraOverride;
        private static SceneViewWarpMode s_RestoreSceneViewMode;
        private static OmniMeshDisplayMode s_RestoreStandardDisplayMode;
        private static OmniMeshDisplayMode s_RestoreRadialDisplayMode;
        private static bool s_RestoreConnectionWireEnabled;
        private static bool s_RestoreNavigatorVisible;
        private static UnityEditor.Overlays.Overlay s_OmniOverlay;
        private static bool s_RestoreOmniOverlayCollapsed;
        private static bool s_RestoreShowSafetyBoundaryFaces;
        private static bool s_RestoreGridShowPlaneXZ;
        private static bool s_RestoreGridShowPlaneXY;
        private static bool s_RestoreGridShowPlaneYZ;
        private static Color s_RestoreGridXAxisColor;
        private static Color s_RestoreGridYAxisColor;
        private static Color s_RestoreGridZAxisColor;
        private static RadialSceneBatchBackendMode s_RestoreBackendMode;
        private static bool s_RestoreDisableCulling;
        private static Renderer s_DiagnosticUnityMoonRenderer;
        private static string s_LastUnityBeginDiagnostic;
        private static int s_UnityBeginRevision;

        internal static string[] GetCompositionScenarioIdsForTesting()
        {
            return (string[])CompositionScenarioIds.Clone();
        }

        internal static bool IsAlignmentOnlySceneSupportedForTesting(string sceneName)
        {
            return string.Equals(sceneName, GalaxySceneName, StringComparison.Ordinal);
        }

        internal static int GetExpectedCaptureCountForTesting(bool alignmentOnly)
        {
            const int alignmentCapturesPerPath = 8;
            if (alignmentOnly)
            {
                return alignmentCapturesPerPath * 3;
            }

            // 従来46枚に、Legacy/BRGの斜めBehind/Front（各baseline/face）8枚を加えます。
            return 54;
        }

        internal static int ResolveCompositionLayerForTesting(
            bool unityPath, bool moonTarget)
        {
            if (unityPath)
            {
                return moonTarget
                    ? InteractionStageBoundaryLayers.UnityMoon
                    : InteractionStageBoundaryLayers.UnityForeground;
            }

            return moonTarget
                ? InteractionStageBoundaryLayers.RadialMoon
                : InteractionStageBoundaryLayers.RadialForeground;
        }

        internal static bool TryMeasureFaceEdgeDistanceForTesting(
            bool[] faceMask,
            bool[] edgeMask,
            int width,
            int height,
            int maximumDistance,
            out int measuredMaximum,
            out int boundaryPixelCount)
        {
            measuredMaximum = 0;
            boundaryPixelCount = 0;
            if (faceMask == null || edgeMask == null || width < 3 || height < 3 ||
                maximumDistance < 0 || faceMask.Length != width * height ||
                edgeMask.Length != faceMask.Length)
            {
                measuredMaximum = int.MaxValue;
                return false;
            }

            bool[] component = ExtractLargestComponent(faceMask, width, height);
            bool[] exterior = FindExteriorBackground(component, width, height);
            var edgePixels = new List<(int X, int Y)>();
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (edgeMask[(y * width) + x])
                    {
                        edgePixels.Add((x, y));
                    }
                }
            }

            if (edgePixels.Count == 0)
            {
                measuredMaximum = int.MaxValue;
                return false;
            }

            for (int y = 1; y < height - 1; y++)
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int index = (y * width) + x;
                    if (!component[index] ||
                        !exterior[index - 1] && !exterior[index + 1] &&
                        !exterior[index - width] && !exterior[index + width])
                    {
                        continue;
                    }

                    boundaryPixelCount++;
                    int nearest = int.MaxValue;
                    for (int edgeIndex = 0; edgeIndex < edgePixels.Count; edgeIndex++)
                    {
                        (int edgeX, int edgeY) = edgePixels[edgeIndex];
                        int distance = Math.Max(Math.Abs(edgeX - x), Math.Abs(edgeY - y));
                        nearest = Math.Min(nearest, distance);
                        if (nearest == 0)
                        {
                            break;
                        }
                    }

                    measuredMaximum = Math.Max(measuredMaximum, nearest);
                    if (nearest > maximumDistance)
                    {
                        return false;
                    }
                }
            }

            if (boundaryPixelCount == 0)
            {
                measuredMaximum = int.MaxValue;
                return false;
            }

            return measuredMaximum <= maximumDistance;
        }

        private static bool[] ExtractLargestComponent(bool[] mask, int width, int height)
        {
            var visited = new bool[mask.Length];
            var result = new bool[mask.Length];
            var queue = new int[mask.Length];
            var members = new List<int>();
            int largestCount = 0;
            for (int seed = 0; seed < mask.Length; seed++)
            {
                if (!mask[seed] || visited[seed])
                {
                    continue;
                }

                members.Clear();
                int head = 0;
                int tail = 0;
                queue[tail++] = seed;
                visited[seed] = true;
                while (head < tail)
                {
                    int index = queue[head++];
                    members.Add(index);
                    int x = index % width;
                    int y = index / width;
                    EnqueueMaskNeighbour(index - 1, x > 0, mask, visited, queue, ref tail);
                    EnqueueMaskNeighbour(index + 1, x + 1 < width, mask, visited, queue, ref tail);
                    EnqueueMaskNeighbour(index - width, y > 0, mask, visited, queue, ref tail);
                    EnqueueMaskNeighbour(index + width, y + 1 < height, mask, visited, queue, ref tail);
                }

                if (members.Count <= largestCount)
                {
                    continue;
                }

                Array.Clear(result, 0, result.Length);
                for (int member = 0; member < members.Count; member++)
                {
                    result[members[member]] = true;
                }
                largestCount = members.Count;
            }
            return result;
        }

        private static bool[] FindExteriorBackground(bool[] component, int width, int height)
        {
            var exterior = new bool[component.Length];
            var queue = new int[component.Length];
            int head = 0;
            int tail = 0;
            for (int x = 0; x < width; x++)
            {
                EnqueueBackground(x, component, exterior, queue, ref tail);
                EnqueueBackground(((height - 1) * width) + x, component, exterior, queue, ref tail);
            }
            for (int y = 1; y < height - 1; y++)
            {
                EnqueueBackground(y * width, component, exterior, queue, ref tail);
                EnqueueBackground((y * width) + width - 1, component, exterior, queue, ref tail);
            }

            while (head < tail)
            {
                int index = queue[head++];
                int x = index % width;
                int y = index / width;
                if (x > 0)
                {
                    EnqueueBackground(index - 1, component, exterior, queue, ref tail);
                }
                if (x + 1 < width)
                {
                    EnqueueBackground(index + 1, component, exterior, queue, ref tail);
                }
                if (y > 0)
                {
                    EnqueueBackground(index - width, component, exterior, queue, ref tail);
                }
                if (y + 1 < height)
                {
                    EnqueueBackground(index + width, component, exterior, queue, ref tail);
                }
            }
            return exterior;
        }

        private static void EnqueueMaskNeighbour(
            int index,
            bool inBounds,
            bool[] mask,
            bool[] visited,
            int[] queue,
            ref int tail)
        {
            if (!inBounds || !mask[index] || visited[index])
            {
                return;
            }
            visited[index] = true;
            queue[tail++] = index;
        }

        private static void EnqueueBackground(
            int index,
            bool[] component,
            bool[] exterior,
            int[] queue,
            ref int tail)
        {
            if (index < 0 || index >= component.Length || component[index] || exterior[index])
            {
                return;
            }
            exterior[index] = true;
            queue[tail++] = index;
        }

        internal static void Run(Action<bool, string> completion)
        {
            RunCore(alignmentOnly: false, scenarioFilter: null, completion);
        }

        internal static void RunAlignmentOnly(Action<bool, string> completion)
        {
            RunCore(alignmentOnly: true, scenarioFilter: null, completion);
        }

        /// <summary>
        /// 54キャプチャ全部ではなく、`CompositionScenarioIds`のうち1件
        /// (例: "Brg.OutsideBehind")のbaseline/faceだけを実行します。
        /// 原因調査専用の経路であり、最終受入(フル54枚・<see cref="Run"/>)の代わりには
        /// なりません。alignmentキャプチャは撮らず、他の8シナリオも撮りません。
        /// </summary>
        internal static void RunScenario(string scenarioId, Action<bool, string> completion)
        {
            if (string.IsNullOrWhiteSpace(scenarioId) ||
                Array.IndexOf(CompositionScenarioIds, scenarioId) < 0)
            {
                throw new ArgumentException(
                    "Unknown boundary composition scenario: " + scenarioId +
                    ". Expected one of: " + string.Join(", ", CompositionScenarioIds),
                    nameof(scenarioId));
            }

            RunCore(alignmentOnly: false, scenarioFilter: scenarioId, completion);
        }

        private static void RunCore(
            bool alignmentOnly, string scenarioFilter, Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "Interaction Stage boundary GPU verification is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            bool expectedScene = alignmentOnly
                ? IsAlignmentOnlySceneSupportedForTesting(scene.name)
                : string.Equals(scene.name, RequiredSceneName, StringComparison.Ordinal);
            if (!scene.IsValid() || !scene.isLoaded || !expectedScene)
            {
                throw new InvalidOperationException(
                    alignmentOnly
                        ? "Open Galaxy before boundary alignment GPU verification."
                        : "Open S03_BoundaryComposition before boundary GPU verification.");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            OmniViewState viewState = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            if (sceneView?.camera == null || viewState == null)
            {
                throw new InvalidOperationException(
                    "The live Scene View or Omni view state is unavailable.");
            }

            s_Running = true;
            s_AlignmentOnly = alignmentOnly;
            s_ScenarioFilter = scenarioFilter;
            s_Completion = completion;
            s_SceneView = sceneView;
            s_ViewState = viewState;
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            s_OutputDirectory = Path.GetFullPath(Path.Combine(
                "Temp",
                "InteractionStages",
                alignmentOnly
                    ? "GalaxyBoundaryAlignmentGpu"
                    : scenarioFilter != null
                        // フル54枚実行(BoundaryGpu)と成果物を混在させない専用フォルダ。
                        // 受入証跡として誤読されないよう、フォルダ名からも診断専用と分かる。
                        ? Path.Combine(
                            "BoundaryGpuScenarioFilter", SanitizeFileName(scenarioFilter))
                        : "BoundaryGpu"));
            Directory.CreateDirectory(s_OutputDirectory);
            SaveRestoreState();
            BuildCaptures();

            try
            {
                Selection.objects = Array.Empty<UnityEngine.Object>();
                viewState.ComparisonMode = false;
                viewState.UseGameCameraAsWarpCenter = false;
                viewState.WarpCameraOverride = null;
                viewState.ConnectionWireEnabled = false;
                viewState.GridShowPlaneXZ = false;
                viewState.GridShowPlaneXY = false;
                viewState.GridShowPlaneYZ = false;
                viewState.GridXAxisColor = Color.red;
                viewState.GridYAxisColor = Color.green;
                viewState.GridZAxisColor = Color.blue;
                sceneView.in2DMode = false;
                sceneView.orthographic = false;
                sceneView.size = 10.0f;
                // Overlay非表示はUnity標準描画へ戻るため、GPU診断中はOverlayを表示し、
                // 操作ゲートだけを閉じる。CaptureはScene Viewカメラ出力を直接読むので
                // OverlayのVisualElement自体は画像へ入らない。
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, true);
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(sceneView);
                CollapseOmniOverlayForExternalCapture(sceneView);
                OmniEditorSpatialBoundary.ResetBoundaryGpuVerificationOverridesForTesting();

                s_CaptureIndex = 0;
                s_RemainingUpdates = 0;
                s_SpecConfigured = false;
                s_CaptureRunning = false;
                EditorApplication.update += Tick;
                SceneView.beforeSceneGui += OnBeforeSceneGuiDiagnostic;
                RenderPipelineManager.beginCameraRendering += OnBeginCameraRenderingDiagnostic;
                AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
                EditorApplication.quitting += AbortForQuit;
                sceneView.Focus();
                sceneView.Repaint();
            }
            catch (Exception exception)
            {
                Finish(false, "Boundary GPU setup failed: " + exception);
            }
        }

        // Unity経路はOSのscreen captureなので、Scene View内のOmni Overlayも画像へ入ります。展開したままだと
        // 面の一部をPanelが隠し、面の見える縁がPanelの縁になって「辺と一致しない」と誤判定します（UB-056）。
        // 診断中だけ折りたたみ、終了時に元へ戻します。Overlayの表示（displayed）は変えません。
        private static void CollapseOmniOverlayForExternalCapture(SceneView sceneView)
        {
            s_OmniOverlay = null;
            foreach (UnityEditor.Overlays.Overlay overlay in sceneView.overlayCanvas.overlays)
            {
                if (overlay.id == OmniSceneOverlay.OverlayId)
                {
                    s_OmniOverlay = overlay;
                    break;
                }
            }

            if (s_OmniOverlay == null)
            {
                return;
            }

            s_RestoreOmniOverlayCollapsed = s_OmniOverlay.collapsed;
            s_OmniOverlay.collapsed = true;
        }

        // 外部screen captureの画像に写り得る、Scene Viewへ重なる浮いたウィンドウ。測定の失敗が製品の
        // ずれか画像の遮蔽かを、失敗の文面だけで切り分けられるようにします。
        private static string DescribeFloatingWindowsOverSceneView()
        {
            if (s_SceneView == null)
            {
                return "<no-scene-view>";
            }

            var result = new StringBuilder();
            Rect sceneViewRect = s_SceneView.position;
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window == s_SceneView || window.docked || !window.position.Overlaps(sceneViewRect))
                {
                    continue;
                }

                if (result.Length > 0)
                {
                    result.Append(';');
                }
                result.Append(window.GetType().Name).Append(window.position);
            }

            return result.Length > 0 ? result.ToString() : "<none>";
        }

        private static void SaveRestoreState()
        {
            s_RestoreSelection = Selection.objects;
            s_HasRestoreEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out s_RestoreEye);
            s_RestoreRotation = s_SceneView.rotation;
            s_RestoreSize = s_SceneView.size;
            s_RestoreOrthographic = s_SceneView.orthographic;
            s_RestoreIn2DMode = s_SceneView.in2DMode;
            s_RestoreCullingMask = s_SceneView.camera.cullingMask;
            s_RestoreVisibleLayers = Tools.visibleLayers;
            s_RestoreNearClip = s_SceneView.camera.nearClipPlane;
            s_RestoreFarClip = s_SceneView.camera.farClipPlane;
            s_RestoreComparisonMode = s_ViewState.ComparisonMode;
            s_RestoreUseGameCameraAsWarpCenter = s_ViewState.UseGameCameraAsWarpCenter;
            s_RestoreWarpCameraOverride = s_ViewState.WarpCameraOverride;
            s_RestoreSceneViewMode = s_ViewState.SceneViewMode;
            s_RestoreStandardDisplayMode = s_ViewState.StandardDisplayMode;
            s_RestoreRadialDisplayMode = s_ViewState.RadialDisplayMode;
            s_RestoreConnectionWireEnabled = s_ViewState.ConnectionWireEnabled;
            s_RestoreShowSafetyBoundaryFaces = s_ViewState.ShowSafetyBoundaryFaces;
            s_RestoreNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView);
            s_RestoreGridShowPlaneXZ = s_ViewState.GridShowPlaneXZ;
            s_RestoreGridShowPlaneXY = s_ViewState.GridShowPlaneXY;
            s_RestoreGridShowPlaneYZ = s_ViewState.GridShowPlaneYZ;
            s_RestoreGridXAxisColor = s_ViewState.GridXAxisColor;
            s_RestoreGridYAxisColor = s_ViewState.GridYAxisColor;
            s_RestoreGridZAxisColor = s_ViewState.GridZAxisColor;
            s_RestoreBackendMode = RadialBatchRendererRegistry.Mode;
            s_RestoreDisableCulling = Omni.Logical.OmniCullingDebug.DisableCulling;
            GameObject unityMoon = GameObject.Find("UnityMoon");
            s_DiagnosticUnityMoonRenderer = unityMoon != null
                ? unityMoon.GetComponent<Renderer>()
                : null;
        }

        private static void OnBeginCameraRenderingDiagnostic(
            ScriptableRenderContext _, Camera camera)
        {
            if (!s_Running || camera == null || s_SceneView == null ||
                camera != s_SceneView.camera ||
                s_CaptureIndex < 0 || s_CaptureIndex >= Captures.Count)
            {
                return;
            }

            CaptureSpec capture = Captures[s_CaptureIndex];
            // RadialGlobalRenderSystemのbegin callback直後に読むことで、後続Cameraが
            // LastSharedCameraPacketを書き換える前の「このScene View描画に公開された値」を
            // capture単位へ保存します。完了後のlast値だけでは別Cameraとの競合を判定できません。
            capture.BeginPacket = RadialGlobalRenderSystem.LastSharedCameraPacket;
            capture.BeginPacketCameraId = RadialGlobalRenderSystem.LastSharedPacketCameraId;
            capture.BeginPacketRecorded = true;

            if (capture.Path != DisplayPath.Unity)
            {
                return;
            }

            Renderer renderer = s_DiagnosticUnityMoonRenderer;
            camera.nearClipPlane = UnityReferenceNearClip;
            camera.projectionMatrix = Matrix4x4.Perspective(
                camera.fieldOfView,
                camera.aspect,
                UnityReferenceNearClip,
                camera.farClipPlane);
            s_UnityBeginRevision++;
            s_LastUnityBeginDiagnostic = renderer == null
                ? "revision=" + s_UnityBeginRevision + "/renderer=<missing>"
                : "revision=" + s_UnityBeginRevision +
                  "/capture=" + Captures[s_CaptureIndex].Id +
                  "/hidden=" + SceneVisibilityManager.instance.IsHidden(renderer.gameObject) +
                  "/pickingDisabled=" +
                  SceneVisibilityManager.instance.IsPickingDisabled(renderer.gameObject) +
                  "/active=" + renderer.gameObject.activeInHierarchy +
                  "/enabled=" + renderer.enabled +
                  "/forceOff=" + renderer.forceRenderingOff +
                  "/goFlags=" + renderer.gameObject.hideFlags +
                  "/rendererFlags=" + renderer.hideFlags +
                  "/bounds=" + renderer.bounds.ToString("R");
        }

        private static void OnBeforeSceneGuiDiagnostic(SceneView sceneView)
        {
            if (!s_Running ||
                Event.current == null ||
                Event.current.type != EventType.Repaint ||
                sceneView == null ||
                sceneView != s_SceneView ||
                sceneView.camera == null ||
                s_CaptureIndex < 0 ||
                s_CaptureIndex >= Captures.Count)
            {
                return;
            }

            CaptureSpec capture = Captures[s_CaptureIndex];
            if (capture.UseTenKilometerOriginalFar)
            {
                // Scene Viewはサイズに応じてfarを描画直前に再計算します。ConfigureCaptureだけで
                // 10kmを設定しても約22.6kmへ戻ったため、URP beginCameraRenderingの直前に
                // 固定し、この値からRenderSystemが一時拡張する実経路を作ります。
                sceneView.camera.farClipPlane = 10000.0f;
                sceneView.camera.ResetProjectionMatrix();
            }
            capture.OriginalFarBeforeRender = sceneView.camera.farClipPlane;
        }

        private static void BuildCaptures()
        {
            Captures.Clear();
            CaptureById.Clear();
            foreach (DisplayPath path in Enum.GetValues(typeof(DisplayPath)))
            {
                bool unity = path == DisplayPath.Unity;
                // s_ScenarioFilterが立っている間はalignmentキャプチャを一切撮らない。
                // 投影ズレの原因調査(1シナリオのbaseline/faceのみ)にalignmentは無関係で、
                // 24枚分のGUI操作・外部キャプチャを省くことが本フィルタの目的そのもの。
                if (s_ScenarioFilter == null)
                {
                    AddAlignmentCapture(path, CaptureKind.AlignmentBaseline, "baseline", -1);
                    AddAlignmentCapture(path, CaptureKind.AlignmentEdges, "edges", -1);
                    for (int face = 0; face < 6; face++)
                    {
                        AddAlignmentCapture(
                            path, CaptureKind.AlignmentFace, "face-" + face, face);
                    }
                }

                if (s_AlignmentOnly)
                {
                    continue;
                }

                if (ShouldCaptureScenario(path, "InsideBehind") ||
                    ShouldCaptureScenario(path, "InsideFront") ||
                    ShouldCaptureScenario(path, "OutsideBehind") ||
                    ShouldCaptureScenario(path, "InsideBehindOblique") ||
                    ShouldCaptureScenario(path, "InsideFrontOblique"))
                {
                    AddCompositionFaceColourCapture(path);
                }

                if (ShouldCaptureScenario(path, "InsideBehind"))
                {
                    AddCompositionPair(
                        path, "InsideBehind", Vector3.zero, Quaternion.identity,
                        unity ? "UnityMoon" : "Moon", true,
                        useTenKilometerOriginalFar: unity);
                }
                Vector3 foreground = new(-2500.0f, 0.0f, 5000.0f);
                if (ShouldCaptureScenario(path, "InsideFront"))
                {
                    AddCompositionPair(
                        path, "InsideFront", Vector3.zero,
                        Quaternion.LookRotation(foreground.normalized, Vector3.up),
                        unity ? "UnityForegroundProbe" : "ForegroundProbe", false);
                }
                Vector3 outsideEye = new(0.0f, 0.0f, 30000.0f);
                Vector3 outsideDirection = foreground - outsideEye;
                if (ShouldCaptureScenario(path, "OutsideBehind"))
                {
                    AddCompositionPair(
                        path, "OutsideBehind", outsideEye,
                        Quaternion.LookRotation(outsideDirection.normalized, Vector3.up),
                        unity ? "UnityForegroundProbe" : "ForegroundProbe", true);
                }

                // スクリーンショットの再現条件です。Z+面のすぐ内側から斜めにMoonを見ると、
                // CPU写像済み面とfragment再写像面の差が最大化し、旧shaderでは奥のMoonが
                // 半透明面をすり抜けました。Unity pathは非線形差がないためLegacy/BRGだけを追加します。
                if (!unity)
                {
                    Vector3 obliqueBehindEye = new(3000.0f, 1500.0f, 9500.0f);
                    Vector3 moon = new(0.0f, 0.0f, 20000.0f);
                    if (ShouldCaptureScenario(path, "InsideBehindOblique"))
                    {
                        AddCompositionPair(
                            path, "InsideBehindOblique", obliqueBehindEye,
                            Quaternion.LookRotation(
                                (moon - obliqueBehindEye).normalized, Vector3.up),
                            "Moon", true);
                    }

                    // Scene Viewの復元far clip（10 km）内に対象を置きます。Z+境界面より
                    // 手前という前後関係を保ちつつ、横・縦のオフセットで斜めラスタライズを
                    // 引き続き検証します。
                    Vector3 obliqueFrontEye = new(3000.0f, 1500.0f, -3000.0f);
                    if (ShouldCaptureScenario(path, "InsideFrontOblique"))
                    {
                        AddCompositionPair(
                            path, "InsideFrontOblique", obliqueFrontEye,
                            Quaternion.LookRotation(
                                (foreground - obliqueFrontEye).normalized, Vector3.up),
                            "ForegroundProbe", false);
                    }
                }
            }
        }

        /// <summary>s_ScenarioFilterが未設定なら常にtrue。設定時はその1件だけtrue。</summary>
        private static bool ShouldCaptureScenario(DisplayPath path, string placement)
        {
            return s_ScenarioFilter == null ||
                string.Equals(s_ScenarioFilter, path + "." + placement, StringComparison.Ordinal);
        }

        private static void AddCompositionFaceColourCapture(DisplayPath path)
        {
            AddCapture(new CaptureSpec
            {
                Path = path,
                Kind = CaptureKind.CompositionFaceColour,
                Id = path + ".Composition.face-colour",
                FaceIndex = 5,
                Eye = Vector3.zero,
                Rotation = Quaternion.identity,
                CullingMask = 0,
            });
        }

        private static void AddAlignmentCapture(
            DisplayPath path, CaptureKind kind, string suffix, int faceIndex)
        {
            AddCapture(new CaptureSpec
            {
                Path = path,
                Kind = kind,
                Id = path + ".Alignment." + suffix,
                FaceIndex = faceIndex,
                Eye = AlignmentEye,
                Rotation = AlignmentRotation,
                CullingMask = 0,
                // Unity経路は安全域外の斜め視点から三面接合部を描きます。元far=10kmの
                // まま開始し、Providerが集約した実効投影を境界面・線へ渡す実経路を通します。
                UseTenKilometerOriginalFar = path == DisplayPath.Unity,
            });
        }

        private static void AddCompositionPair(
            DisplayPath path,
            string placement,
            Vector3 eye,
            Quaternion rotation,
            string targetName,
            bool expectBlend,
            bool useTenKilometerOriginalFar = false)
        {
            string scenarioId = path + "." + placement;
            AddCapture(new CaptureSpec
            {
                Path = path,
                Kind = CaptureKind.CompositionBaseline,
                Id = scenarioId + ".baseline",
                Eye = eye,
                Rotation = rotation,
                CullingMask = CompositionCullingMask(path, targetName),
                TargetName = targetName,
                ExpectBlend = expectBlend,
                UseTenKilometerOriginalFar = useTenKilometerOriginalFar,
            });
            if (path == DisplayPath.Unity &&
                string.Equals(placement, "InsideBehind", StringComparison.Ordinal))
            {
                AddCapture(new CaptureSpec
                {
                    Path = path,
                    Kind = CaptureKind.CompositionBaseline,
                    Id = scenarioId + ".baseline-repeat",
                    Eye = eye,
                    Rotation = rotation,
                    CullingMask = CompositionCullingMask(path, targetName),
                    TargetName = targetName,
                    ExpectBlend = expectBlend,
                    UseTenKilometerOriginalFar = useTenKilometerOriginalFar,
                });
            }
            AddCapture(new CaptureSpec
            {
                Path = path,
                Kind = CaptureKind.CompositionFace,
                Id = scenarioId + ".face",
                FaceIndex = 5,
                Eye = eye,
                Rotation = rotation,
                CullingMask = CompositionCullingMask(path, targetName),
                TargetName = targetName,
                ExpectBlend = expectBlend,
                UseTenKilometerOriginalFar = useTenKilometerOriginalFar,
            });
        }

        private static void AddCapture(CaptureSpec spec)
        {
            spec.OutputPath = Path.Combine(
                s_OutputDirectory, SanitizeFileName(spec.Id) + ".png");
            Captures.Add(spec);
            CaptureById.Add(spec.Id, spec);
        }

        private static int CompositionCullingMask(DisplayPath path, string targetName)
        {
            bool unityPath = path == DisplayPath.Unity;
            bool moonTarget =
                targetName != null &&
                targetName.EndsWith("Moon", StringComparison.Ordinal);
            return 1 << ResolveCompositionLayerForTesting(unityPath, moonTarget);
        }

        private static string SanitizeFileName(string value)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                value = value.Replace(invalid, '-');
            }
            return value.Replace('.', '-');
        }

        private static void Tick()
        {
            if (!s_Running)
            {
                return;
            }
            if (OmniExternalInputBridge.PumpPendingResponse())
            {
                if (s_Running)
                {
                    s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
                }
                return;
            }
            if (s_CaptureRunning)
            {
                return;
            }

            if (EditorApplication.timeSinceStartup > s_Deadline)
            {
                Finish(
                    false,
                    "Boundary GPU verification timed out. capture=" +
                    s_CaptureIndex + "/" + Captures.Count + ", state=" +
                    "externalPending=" + OmniExternalInputBridge.IsPending);
                return;
            }

            try
            {
                if (s_CaptureIndex >= Captures.Count)
                {
                    AnalyzeAndFinish();
                    return;
                }

                CaptureSpec spec = Captures[s_CaptureIndex];
                if (!s_SpecConfigured)
                {
                    ConfigureCapture(spec);
                    s_SpecConfigured = true;
                    s_RemainingUpdates = SettleUpdates;
                    s_SceneView.Repaint();
                    return;
                }

                if (s_RemainingUpdates > 0)
                {
                    s_RemainingUpdates--;
                    s_SceneView.Repaint();
                    return;
                }

                if (spec.Path == DisplayPath.Brg &&
                    !RadialSceneBatchRendererService.IsActive)
                {
                    Finish(
                        false,
                        "BRG did not become active for " + spec.Id + ": state=" +
                        RadialSceneBatchRendererService.BackendState + ", failure=" +
                        RadialSceneBatchRendererService.LastFailureReason);
                    return;
                }

                s_CaptureRunning = true;
                spec.RuntimeDiagnostic = BuildRuntimeDiagnostic(spec);
                OmniExternalInputBridge.RequestSceneViewCapture(
                    s_SceneView,
                    spec.OutputPath,
                    (succeeded, message) => OnCaptureCompleted(spec, succeeded, message));
                s_SceneView.Repaint();
            }
            catch (Exception exception)
            {
                Finish(false, "Boundary GPU capture failed: " + exception);
            }
        }

        private static void ConfigureCapture(CaptureSpec spec)
        {
            RadialSceneBatchBackendMode backend = spec.Path == DisplayPath.Brg
                ? RadialSceneBatchBackendMode.BatchRendererGroup
                : RadialSceneBatchBackendMode.Legacy;
            if (RadialBatchRendererRegistry.Mode != backend)
            {
                RadialBatchRendererRegistry.Mode = backend;
                RadialSceneBatchRendererService.RequestRebuild();
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();

            bool radial = spec.Path != DisplayPath.Unity;
            // Unity比較経路では、Logical対象を実座標へ写すEditor境界層が安全域外を
            // 意図的に非表示にします。安全域面の前後合成そのものを比較するため、
            // この経路だけ診断用の全表示を使います。Legacy/BRGは性能受入と同じ
            // 通常カリングONに固定し、検証終了時にユーザー状態を必ず復元します。
            Omni.Logical.OmniCullingDebug.DisableCulling = spec.Path == DisplayPath.Unity;
            s_ViewState.ComparisonMode = false;
            s_ViewState.UseGameCameraAsWarpCenter = false;
            s_ViewState.WarpCameraOverride = radial
                ? Omni.Logical.ActiveCameraResolver.Resolve()
                : null;
            if (radial && s_ViewState.WarpCameraOverride == null)
            {
                throw new InvalidOperationException(
                    "The radial fixture has no scene RadialCamera to supply Scene View settings.");
            }
            s_ViewState.SceneViewMode = radial
                ? SceneViewWarpMode.Radial
                : SceneViewWarpMode.Unity;
            s_ViewState.StandardDisplayMode = radial
                ? OmniMeshDisplayMode.None
                : OmniMeshDisplayMode.Shading;
            s_ViewState.RadialDisplayMode = radial
                ? OmniMeshDisplayMode.Shading
                : OmniMeshDisplayMode.None;
            s_ViewState.ConnectionWireEnabled = false;
            // 通常編集では既定OFFですが、この診断は実際の境界面geometry・depth・blendを
            // 検証するため、実行中だけ明示的に有効化し、Finishで元のView状態へ戻します。
            s_ViewState.ShowSafetyBoundaryFaces = true;

            s_SceneView.in2DMode = false;
            s_SceneView.orthographic = false;
            ApplyCaptureLayerMask(s_SceneView.camera, spec.CullingMask);
            s_SceneView.camera.nearClipPlane = radial
                ? s_RestoreNearClip
                : UnityReferenceNearClip;
            // 指定ケースは元far=10kmのまま開始し、安全域Providerによる一時拡張、
            // 実シーン描画、Camera復元、境界面・線描画という不具合の実経路を通します。
            // 他の既存ケースは従来どおり100km以上を維持します。
            s_SceneView.camera.farClipPlane = spec.UseTenKilometerOriginalFar
                ? 10000.0f
                : Mathf.Max(s_RestoreFarClip, 100000.0f);
            if (!TryCreatePosition(spec.Eye, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    s_SceneView, eye, spec.Rotation))
            {
                throw new InvalidOperationException(
                    "Could not configure logical camera for " + spec.Id + ".");
            }

            // SceneView.rotationへの代入だけでは、直前のLookAtアニメーションが次の更新で
            // 再び姿勢を書き戻すことがあります。実GPUの前後画像は同一Camera行列でなければ
            // Alpha Blendの比較にならないため、現在の論理移動後pivotを保ったまま即時確定します。
            s_SceneView.LookAt(
                s_SceneView.pivot,
                spec.Rotation,
                s_SceneView.size,
                false,
                true);

            switch (spec.Kind)
            {
                case CaptureKind.AlignmentBaseline:
                case CaptureKind.CompositionBaseline:
                    OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = true;
                    OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting = true;
                    OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting = -1;
                    break;
                case CaptureKind.AlignmentEdges:
                    OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = true;
                    OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting = false;
                    OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting = -1;
                    break;
                case CaptureKind.AlignmentFace:
                case CaptureKind.CompositionFace:
                case CaptureKind.CompositionFaceColour:
                    OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = false;
                    OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting = true;
                    OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting = spec.FaceIndex;
                    break;
            }

            OmniEditorSpatialBoundary.BoundaryFaceOpacityForTesting =
                spec.Kind == CaptureKind.CompositionFaceColour ? 1.0f : float.NaN;

            OmniEditorSpatialBoundary.InvalidateBoundaryGpuVerificationCacheForTesting();
        }

        private static bool TryCreatePosition(
            Vector3 value, out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(value.x, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryFromFloat(value.y, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryFromFloat(value.z, out Omni.Logical.Scalar z))
            {
                return false;
            }

            result = new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
            return true;
        }

        private static string BuildRuntimeDiagnostic(CaptureSpec spec)
        {
            Camera camera = s_SceneView != null ? s_SceneView.camera : null;
            RadialCamera ownDriver = camera != null
                ? camera.GetComponent<RadialCamera>()
                : null;
            var result = new StringBuilder(512);
            Omni.Logical.SceneViewRenderContext lastContext =
                camera != null
                    ? Omni.Logical.SceneViewViewportController.GetLastRenderedContext(camera)
                    : Omni.Logical.SceneViewRenderContext.None;
            Omni.Logical.SceneViewRenderContext resolvedContext =
                camera != null
                    ? Omni.Logical.SceneViewViewportController.ResolveRenderContext(camera)
                    : Omni.Logical.SceneViewRenderContext.None;
            result.Append("path=").Append(spec.Path)
                .Append(",cameraPos=").Append(camera != null
                    ? camera.transform.position.ToString("R")
                    : "<none>")
                .Append(",cameraRot=").Append(camera != null
                    ? camera.transform.rotation.eulerAngles.ToString("R")
                    : "<none>")
                .Append(",clip=").Append(camera != null
                    ? camera.nearClipPlane.ToString("R", CultureInfo.InvariantCulture) +
                        ".." + camera.farClipPlane.ToString("R", CultureInfo.InvariantCulture)
                    : "<none>")
                .Append(",originalFarBeforeRender=")
                .Append(spec.OriginalFarBeforeRender.ToString(
                    "R", CultureInfo.InvariantCulture))
                .Append(",mask=").Append(camera != null ? camera.cullingMask : 0)
                .Append(",visibleLayers=").Append(Tools.visibleLayers)
                .Append(",disableCulling=").Append(Omni.Logical.OmniCullingDebug.DisableCulling)
                .Append(",ownDriver=")
                .Append(ownDriver != null ? ownDriver.name : "<none>")
                .Append("/").Append(ownDriver != null && ownDriver.enabled)
                .Append(",viewMode=")
                .Append(s_ViewState != null ? s_ViewState.SceneViewMode : 0)
                .Append(",comparison=")
                .Append(s_ViewState != null && s_ViewState.ComparisonMode)
                .Append(",lastContext=")
                .Append(lastContext.IsActive)
                .Append(",resolvedContext=")
                .Append(resolvedContext.IsActive)
                .Append(",backend=").Append(RadialBatchRendererRegistry.Mode)
                .Append(",brgActive=").Append(RadialSceneBatchRendererService.IsActive);
            RadialGlobalRenderSystem.SharedCameraPacket packet =
                RadialGlobalRenderSystem.LastSharedCameraPacket;
            EntityId expectedSceneViewCameraId = camera != null
                ? camera.GetEntityId()
                : EntityId.None;
            RadialGlobalRenderSystem.SharedCameraPacket sceneViewPacket =
                RadialGlobalRenderSystem.LastSharedCameraPacket;
            bool hasSceneViewPacket = false;
            if (camera != null)
            {
                hasSceneViewPacket = RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    expectedSceneViewCameraId, out sceneViewPacket);
            }
            EntityId publishedPacketCameraId =
                RadialGlobalRenderSystem.LastSharedPacketCameraId;
            result.Append(",packetEnabled=").Append(packet.Enabled)
                .Append(",packetState=").Append(packet.State)
                .Append(",packetCurve=").Append(packet.Curve)
                .Append(",packetEyeRelative=").Append(packet.EyeRelative)
                .Append(",packetOriginRelative=").Append(packet.OriginRelative)
                .Append(",packetViewRow0=").Append(packet.ViewRow0)
                .Append(",packetViewRow1=").Append(packet.ViewRow1)
                .Append(",packetViewRow2=").Append(packet.ViewRow2)
                .Append(",packetCameraId=")
                .Append(EntityId.ToULong(publishedPacketCameraId))
                .Append(",expectedSceneViewCameraId=")
                .Append(EntityId.ToULong(expectedSceneViewCameraId))
                .Append(",packetCameraMatchesSceneView=")
                .Append(publishedPacketCameraId == expectedSceneViewCameraId)
                .Append(",sceneViewPacketAvailable=").Append(hasSceneViewPacket);
            if (hasSceneViewPacket)
            {
                result.Append(",sceneViewPacketState=").Append(sceneViewPacket.State)
                    .Append(",sceneViewPacketCurve=").Append(sceneViewPacket.Curve)
                    .Append(",sceneViewPacketEyeRelative=").Append(sceneViewPacket.EyeRelative)
                    .Append(",sceneViewPacketOriginRelative=")
                    .Append(sceneViewPacket.OriginRelative)
                    .Append(",sceneViewPacketViewRow0=").Append(sceneViewPacket.ViewRow0)
                    .Append(",sceneViewPacketViewRow1=").Append(sceneViewPacket.ViewRow1)
                    .Append(",sceneViewPacketViewRow2=").Append(sceneViewPacket.ViewRow2);
            }
            result.Append(",beginPacketRecorded=").Append(spec.BeginPacketRecorded)
                .Append(",beginPacketCameraId=")
                .Append(EntityId.ToULong(spec.BeginPacketCameraId));
            if (spec.BeginPacketRecorded)
            {
                result.Append(",beginPacketState=").Append(spec.BeginPacket.State)
                    .Append(",beginPacketCurve=").Append(spec.BeginPacket.Curve)
                    .Append(",beginPacketEyeRelative=")
                    .Append(spec.BeginPacket.EyeRelative)
                    .Append(",beginPacketOriginRelative=")
                    .Append(spec.BeginPacket.OriginRelative)
                    .Append(",beginPacketViewRow0=")
                    .Append(spec.BeginPacket.ViewRow0)
                    .Append(",beginPacketViewRow1=")
                    .Append(spec.BeginPacket.ViewRow1)
                    .Append(",beginPacketViewRow2=")
                    .Append(spec.BeginPacket.ViewRow2);
            }
            if (!RadialSceneBatchRendererService.IsActive || camera == null)
            {
                // Unity/Legacy経路では意図的にBRGを止めるため、以下のブロックは
                // 意図せず欠落しているのではなく単に対象外であることを明示します。
                result.Append(",brgDiagnostics=<inactive:backend=")
                    .Append(RadialBatchRendererRegistry.Mode)
                    .Append("/camera=")
                    .Append(camera != null)
                    .Append('>');
            }
            else
            {
                RadialBatchViewKey expectedViewKey =
                    new RadialBatchViewKey(expectedSceneViewCameraId);
                bool hasExpectedCulling =
                    RadialSceneBatchRendererService.TryGetCameraCullingDiagnosticsForView(
                        expectedViewKey, out int cullingSequence,
                        out int cullingVisible, out int cullingCommands);
                bool hasExpectedCullingBatch =
                    RadialSceneBatchRendererService.TryGetCameraCullingBatchIdForView(
                        expectedViewKey, out uint cullingBatchId);
                result.Append(",brgExpectedCulling=").Append(hasExpectedCulling)
                    .Append("/sequence:").Append(cullingSequence)
                    .Append("/visible:").Append(cullingVisible)
                    .Append("/commands:").Append(cullingCommands)
                    .Append(",brgLastCullingViewId=")
                    .Append(RadialSceneBatchRendererService.LastCameraViewKeyForDiagnostics.Value)
                    .Append(",brgLastCullingVisible=")
                    .Append(RadialSceneBatchRendererService.LastCameraVisibleCountForDiagnostics)
                    .Append(",brgLastCullingCommands=")
                    .Append(RadialSceneBatchRendererService.LastCameraCommandCountForDiagnostics);
                result.Append(Environment.NewLine)
                    .Append(nameof(hasExpectedCullingBatch)).Append((char)61)
                    .Append(hasExpectedCullingBatch).Append((char)59)
                    .Append(nameof(cullingBatchId)).Append((char)61)
                    .Append(cullingBatchId).Append((char)59)
                    .Append(nameof(RadialSceneBatchRendererService.DefaultCameraBatchIdForDiagnostics))
                    .Append((char)61)
                    .Append(RadialSceneBatchRendererService.DefaultCameraBatchIdForDiagnostics)
                    .Append(",brgFirstBatch=")
                    .Append(RadialSceneBatchRendererService.FirstBatchRegistrationDiagnosticsForBackend)
                    .Append(",brgBatches=")
                    .Append(RadialSceneBatchRendererService.BatchRegistrationDiagnosticsForBackend)
                    .Append(",brgCameraPackets=")
                    .Append(RadialSceneBatchRendererService.CameraPacketDiagnosticsForBackend)
                    .Append(",brgCameraPacketBuffer=");
                // OutsideBehindだけに限定していた読み出しをBrg経路の全compositionキャプチャへ
                // 広げます。InsideBehind/InsideFrontも同じGPUバッファ・同じshaderを使うため、
                // 「どのシナリオだけ実際の値が違うか」を比較できないと差分デバッグになりません。
                bool isBrgCompositionCapture = spec.Path == DisplayPath.Brg &&
                    (spec.Kind == CaptureKind.CompositionBaseline ||
                        spec.Kind == CaptureKind.CompositionFace ||
                        spec.Kind == CaptureKind.CompositionFaceColour);
                if (isBrgCompositionCapture)
                {
                    result.Append(
                        RadialSceneBatchRendererService.CameraPacketBufferDiagnosticsForBackend(
                            expectedViewKey));
                }
                else
                {
                    result.Append("<not-read>");
                }
                result
                    .Append(",brgCommands=")
                    .Append(RadialSceneBatchRendererService.DrawCommandDiagnosticsForBackend(
                        expectedViewKey))
                    .Append(",brgResidentBuffer=");
                if (isBrgCompositionCapture)
                {
                    result.Append(
                        RadialSceneBatchRendererService.ResidentBufferDiagnosticsForBackend(
                            spec.TargetName));
                }
                else
                {
                    result.Append("<not-read>");
                }
                result
                    .Append(",brgResidents=")
                    .Append(RadialSceneBatchRendererService.ResidentDiagnosticsForBackend);
            }
            if (camera != null &&
                Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(camera, out Omni.Logical.OmniWarpMode warpMode))
            {
                result.Append(",lastWarp=")
                    .Append("identity:").Append(warpMode.Identity)
                    .Append("/enabled:").Append(warpMode.WarpEnabled)
                    .Append("/driver:").Append(warpMode.HasDriver)
                    .Append("/ortho:").Append(warpMode.Orthographic);
            }
            else
            {
                result.Append(",lastWarp=<none>");
            }
            result.Append(",beginDiagnostic=")
                .Append(s_LastUnityBeginDiagnostic ?? "<none>");
            OmniEditorSpatialBoundary.GetLastGridSubmissionDiagnosticsForTesting(
                out int gridLines,
                out int gridQuads,
                out bool fixedGridCacheHit);
            result.Append(",gridSubmission=lines:").Append(gridLines)
                .Append("/quads:").Append(gridQuads)
                .Append("/fixedCacheHit:").Append(fixedGridCacheHit);
            if (OmniGridDepthRenderer.TryGetLastMeshDiagnosticsForTesting(
                    s_SceneView,
                    out int lineMeshVertices,
                    out int glyphMeshVertices,
                    out bool hasPendingFrame,
                    out bool useDepthOcclusion,
                    out bool lastVisibleDrawn,
                    out bool lastOccludedDrawn,
                    out bool lastImmediateResult))
            {
                result.Append(",gridMesh=lineVertices:").Append(lineMeshVertices)
                    .Append("/glyphVertices:").Append(glyphMeshVertices)
                    .Append("/pending:").Append(hasPendingFrame)
                    .Append("/depth:").Append(useDepthOcclusion)
                    .Append("/visibleDrawn:").Append(lastVisibleDrawn)
                    .Append("/occludedDrawn:").Append(lastOccludedDrawn)
                    .Append("/result:").Append(lastImmediateResult);
            }
            else
            {
                result.Append(",gridMesh=<none>");
            }
            Omni.Logical.OmniProjectionClip projectionClip=default;
            bool hasProjectionClip =
                camera != null &&
                (Omni.Logical.OmniCullingDebug.TryGetPendingProjectionClip(
                     camera,out projectionClip) ||
                 Omni.Logical.OmniCullingDebug.TryGetLastFrameProjectionClip(
                     camera,out projectionClip));
            if (hasProjectionClip)
            {
                result.Append(",projectionFar=")
                    .Append(projectionClip.InputFar.ToString("R",CultureInfo.InvariantCulture))
                    .Append("->")
                    .Append(projectionClip.AppliedFar.ToString("R",CultureInfo.InvariantCulture))
                    .Append("/needed:")
                    .Append(projectionClip.NeededFar.ToString("R",CultureInfo.InvariantCulture))
                    .Append("/identityBounds:")
                    .Append(projectionClip.IncludedRadialIdentityBounds)
                    .Append("/")
                    .Append(projectionClip.HadRadialIdentityBounds)
                    .Append("/override:")
                    .Append(projectionClip.Overridden);
            }
            else
            {
                result.Append(",projectionFar=<none>");
            }
            if (string.IsNullOrEmpty(spec.TargetName))
            {
                return result.ToString();
            }

            GameObject target = GameObject.Find(spec.TargetName);
            Renderer renderer = target != null ? target.GetComponent<Renderer>() : null;
            result.Append(",target=").Append(target != null ? target.name : "<missing>");
            if (target == null)
            {
                return result.ToString();
            }

            Vector3 viewport = camera != null
                ? camera.WorldToViewportPoint(target.transform.position)
                : default;
            result.Append(",active=").Append(target.activeInHierarchy)
                .Append(",layer=").Append(target.layer)
                .Append(",position=").Append(target.transform.position.ToString("R"))
                .Append(",scale=").Append(target.transform.lossyScale.ToString("R"))
                .Append(",viewport=").Append(viewport.ToString("R"))
                .Append(",sceneHidden=")
                .Append(SceneVisibilityManager.instance.IsHidden(target));
            if (renderer != null)
            {
                result.Append(",rendererEnabled=").Append(renderer.enabled)
                    .Append(",forceOff=").Append(renderer.forceRenderingOff)
                    .Append(",visible=").Append(renderer.isVisible)
                    .Append(",bounds=").Append(renderer.bounds.ToString("R"))
                    .Append(",logicalProxyBounds=")
                    .Append(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                    .Append(",proxySuppresses=")
                    .Append(Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(renderer))
                    .Append(",fastTarget=")
                    .Append(RadialGlobalRenderSystem.IsFastUnityTransformTarget(renderer))
                    .Append(",preciseTarget=")
                    .Append(RadialGlobalRenderSystem.IsPreciseTarget(renderer))
                    .Append(",persistent=")
                    .Append(RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer))
                    .Append(",warpExcluded=")
                    .Append(RadialGlobalRenderSystem.IsWarpExcluded(renderer));
                if (camera != null)
                {
                    float[] layerDistances = camera.layerCullDistances;
                    float layerDistance = target.layer >= 0 && target.layer < layerDistances.Length
                        ? layerDistances[target.layer]
                        : float.NaN;
                    Plane[] projectionPlanes = GeometryUtility.CalculateFrustumPlanes(camera);
                    result.Append(",layerCullDistance=")
                        .Append(layerDistance.ToString("R", CultureInfo.InvariantCulture))
                        .Append(",layerCullSpherical=").Append(camera.layerCullSpherical)
                        .Append(",occlusion=").Append(camera.useOcclusionCulling)
                        .Append(",projectionContains=")
                        .Append(GeometryUtility.TestPlanesAABB(projectionPlanes, renderer.bounds));

                    if (camera.TryGetCullingParameters(out var cullingParameters))
                    {
                        int rejectedPlane = -1;
                        Bounds bounds = renderer.bounds;
                        Vector3 extents = bounds.extents;
                        for (int planeIndex = 0;
                             planeIndex < cullingParameters.cullingPlaneCount;
                             planeIndex++)
                        {
                            Plane plane = cullingParameters.GetCullingPlane(planeIndex);
                            Vector3 normal = plane.normal;
                            float radius = Mathf.Abs(normal.x) * extents.x +
                                Mathf.Abs(normal.y) * extents.y +
                                Mathf.Abs(normal.z) * extents.z;
                            if (plane.GetDistanceToPoint(bounds.center) < -radius)
                            {
                                rejectedPlane = planeIndex;
                                break;
                            }
                        }

                        result.Append(",cullingParameters=")
                            .Append(cullingParameters.cullingPlaneCount)
                            .Append("/reject:").Append(rejectedPlane)
                            .Append("/options:").Append(cullingParameters.cullingOptions);
                    }
                    else
                    {
                        result.Append(",cullingParameters=<unavailable>");
                    }
                }
                if (Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                        renderer, out Omni.Logical.PhysicalSafetyResult safety))
                {
                    result.Append(",lastSafety=")
                        .Append(safety.IsSafe)
                        .Append("/").Append(safety.Reason);
                }
                Material[] materials = renderer.sharedMaterials;
                result.Append(",materials=[");
                for (int index = 0; index < materials.Length; index++)
                {
                    if (index > 0)
                    {
                        result.Append(';');
                    }
                    Material material = materials[index];
                    result.Append(material != null ? material.name : "<null>")
                        .Append('/')
                        .Append(material != null && material.shader != null
                            ? material.shader.name
                            : "<no-shader>")
                        .Append("/radial=")
                        .Append(
                            material != null &&
                            material.HasProperty("_RadialGlobal_UseRadialTransform"));
                }
                result.Append(']');
            }
            return result.ToString();
        }

        private static void OnCaptureCompleted(
            CaptureSpec spec, bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_CaptureRunning = false;
            if (!succeeded || !File.Exists(spec.OutputPath))
            {
                Finish(
                    false,
                    "Boundary GPU capture did not complete for " + spec.Id + ": " + message);
                return;
            }

            if ((spec.Kind == CaptureKind.AlignmentEdges ||
                 spec.Kind == CaptureKind.AlignmentFace) &&
                TryMeasureAlignmentChangedRatio(spec, out double changedRatio) &&
                changedRatio > MaximumAlignmentGeometryChangedRatio)
            {
                if (spec.ExternalCaptureRetryCount >= MaximumExternalCaptureRetries)
                {
                    Finish(
                        false,
                        $"Boundary verification infrastructure capture remained externally " +
                        $"occluded for {spec.Id}: changedRatio={changedRatio:R}, " +
                        $"retries={spec.ExternalCaptureRetryCount}. Product alignment was not evaluated.");
                    return;
                }

                spec.ExternalCaptureRetryCount++;
                s_RemainingUpdates = SettleUpdates;
                s_SceneView?.Focus();
                s_SceneView?.Repaint();
                return;
            }

            // Configure直後ではなく、外部screen captureが完了した時点の描画状態を保存します。
            // Camera callbackがclip/Boundsを変えた実結果を失敗診断へ含めます。
            spec.RuntimeDiagnostic = BuildRuntimeDiagnostic(spec);
            if (!OmniExternalInputBridge.TryGetLastPublishedCapturePixel(
                    out spec.CapturePixelFromTopLeft))
            {
                Finish(false, "Boundary GPU capture pixel was not recorded for " + spec.Id + ".");
                return;
            }
            spec.CapturePixelRecorded = true;
            if (s_SceneView?.camera != null)
            {
                spec.CameraMatricesRecorded = true;
                spec.WorldToCameraMatrix = s_SceneView.camera.worldToCameraMatrix;
                spec.ProjectionMatrix = s_SceneView.camera.projectionMatrix;
            }
            s_CaptureIndex++;
            s_SpecConfigured = false;
            s_RemainingUpdates = 0;
            s_SceneView?.Repaint();
        }

        private static void AnalyzeAndFinish()
        {
            var report = new StringBuilder(2048);
            int alignmentPaths = 0;
            int compositionScenarios = 0;
            int maximumAlignmentDistance = 0;
            int maximumCompositionError = 0;

            // s_ScenarioFilterがある間はalignmentキャプチャそのものを撮っていないため、
            // ここを実行するとGetCaptureが必ず例外になる。フィルタ実行では丸ごとskipする。
            if (s_ScenarioFilter == null)
            {
                foreach (DisplayPath path in Enum.GetValues(typeof(DisplayPath)))
                {
                    ImageData baseline = LoadImage(GetCapture(path + ".Alignment.baseline"));
                    ImageData edges = LoadImage(GetCapture(path + ".Alignment.edges"));
                    ValidateSameSize(baseline, edges, path + " alignment edges");
                    bool[] edgeMask = BuildDifferenceMask(baseline, edges);
                    int pathMaximum = 0;
                    int pathBoundaryPixels = 0;
                    for (int face = 0; face < 6; face++)
                    {
                        ImageData faceImage = LoadImage(GetCapture(
                            path + ".Alignment.face-" + face));
                        ValidateSameSize(baseline, faceImage, path + " face " + face);
                        bool[] faceMask = BuildDifferenceMask(baseline, faceImage);
                        if (!TryMeasureFaceEdgeDistanceForTesting(
                                faceMask,
                                edgeMask,
                                baseline.Width,
                                baseline.Height,
                                MaximumFaceEdgeDistancePixels,
                                out int measured,
                                out int boundaryPixels))
                        {
                            throw new InvalidOperationException(
                                path + " boundary face " + face +
                                " does not coincide with its edge within " +
                                MaximumFaceEdgeDistancePixels + "px: measured=" + measured +
                                ", boundaryPixels=" + boundaryPixels +
                                ", floatingWindowsOverSceneView=" +
                                DescribeFloatingWindowsOverSceneView() +
                                ", edgesRuntime={" +
                                GetCapture(path + ".Alignment.edges").RuntimeDiagnostic +
                                "}, faceRuntime={" + GetCapture(
                                    path + ".Alignment.face-" + face).RuntimeDiagnostic + "}.");
                        }

                        pathMaximum = Math.Max(pathMaximum, measured);
                        pathBoundaryPixels += boundaryPixels;
                    }

                    alignmentPaths++;
                    maximumAlignmentDistance = Math.Max(maximumAlignmentDistance, pathMaximum);
                    report.Append(path).Append(" alignment: PASS, max=")
                        .Append(pathMaximum).Append("px, boundaryPixels=")
                        .Append(pathBoundaryPixels).Append(", edgesRuntime={")
                        .Append(GetCapture(path + ".Alignment.edges").RuntimeDiagnostic)
                        .AppendLine("}");
                }
            }

            if (!s_AlignmentOnly)
            {
                foreach (string scenarioId in CompositionScenarioIds)
                {
                    if (s_ScenarioFilter != null &&
                        !string.Equals(scenarioId, s_ScenarioFilter, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    CaptureSpec baselineSpec = GetCapture(scenarioId + ".baseline");
                    CaptureSpec faceSpec = GetCapture(scenarioId + ".face");
                    ImageData baseline = LoadImage(baselineSpec);
                    ImageData composed = LoadImage(faceSpec);
                    string pathName = scenarioId.Substring(0, scenarioId.IndexOf('.'));
                    ImageData faceColour = LoadImage(GetCapture(
                        pathName + ".Composition.face-colour"));
                    ValidateSameSize(baseline, composed, scenarioId);
                    ValidateSameSize(baseline, faceColour, scenarioId + " face colour");
                    AssertSameCameraMatrices(baselineSpec, faceSpec);
                    Vector2Int baselinePixel = ResolveCaptureTexturePixel(baselineSpec, baseline);
                    Vector2Int facePixel = ResolveCaptureTexturePixel(faceSpec, composed);
                    AssertSameCapturePixel(baselineSpec, baselinePixel, faceSpec, facePixel);
                    if (string.Equals(
                            scenarioId,
                            "Unity.InsideBehind",
                            StringComparison.Ordinal))
                    {
                        CaptureSpec repeatSpec = GetCapture(scenarioId + ".baseline-repeat");
                        ImageData repeat = LoadImage(repeatSpec);
                        ValidateSameSize(baseline, repeat, scenarioId + " baseline repeat");
                        AssertSameCameraMatrices(baselineSpec, repeatSpec);
                        Vector2Int repeatPixel = ResolveCaptureTexturePixel(repeatSpec, repeat);
                        AssertSameCapturePixel(baselineSpec, baselinePixel, repeatSpec, repeatPixel);
                        int stabilityError = MeasureMaximumDifferenceAround(
                            baseline, repeat, baselinePixel);
                        if (stabilityError > CompositionTolerance)
                        {
                            throw new InvalidOperationException(
                                scenarioId + " baseline changed by " + stabilityError +
                                "/255 before the boundary face was enabled.");
                        }
                    }

                    int scenarioError = AnalyzeComposition(
                        scenarioId,
                        baselineSpec.TargetName,
                        baselineSpec.ExpectBlend,
                        baseline,
                        composed,
                        baselinePixel,
                        SampleCaptureTargetColour(
                            faceColour,
                            GetCapture(pathName + ".Composition.face-colour")));
                    compositionScenarios++;
                    maximumCompositionError = Math.Max(maximumCompositionError, scenarioError);
                    report.Append(scenarioId).Append(": PASS, expected=")
                        .Append(baselineSpec.ExpectBlend ? "blend" : "unchanged")
                        .Append(", maxError=").Append(scenarioError)
                        .Append("/255, baselineRuntime={")
                        .Append(baselineSpec.RuntimeDiagnostic)
                        .AppendLine("}");
                }
            }

            int externalCaptureRetries = 0;
            foreach (CaptureSpec capture in Captures)
            {
                externalCaptureRetries += capture.ExternalCaptureRetryCount;
                if (capture.ExternalCaptureRetryCount > 0)
                {
                    report.Append("Verification infrastructure recaptured ")
                        .Append(capture.Id).Append(" after external occlusion: retries=")
                        .Append(capture.ExternalCaptureRetryCount).AppendLine();
                }
            }

            if (s_ScenarioFilter != null)
            {
                // 分母をリテラル/3・/13のままにしないことで、この部分実行のreport.txtが
                // フル54枚受入の代わりに読まれる事故を防ぐ。
                report.Append("Boundary GPU verification (FILTERED, scenario=")
                    .Append(s_ScenarioFilter)
                    .Append("): PASS, NOT S03 acceptance evidence, composition=")
                    .Append(compositionScenarios).Append("/1, maxCompositionError=")
                    .Append(maximumCompositionError).Append("/255, externalCaptureRetries=")
                    .Append(externalCaptureRetries).Append(", captures=")
                    .Append(Captures.Count).Append(", artifacts=")
                    .Append(s_OutputDirectory);
            }
            else
            {
                report.Append("Boundary GPU verification: PASS, alignment=")
                    .Append(alignmentPaths).Append("/3, composition=")
                    .Append(compositionScenarios).Append(s_AlignmentOnly ? "/0" : "/13")
                    .Append(", maxFaceEdgeDistance=")
                    .Append(maximumAlignmentDistance).Append("px, maxCompositionError=")
                    .Append(maximumCompositionError).Append("/255, externalCaptureRetries=")
                    .Append(externalCaptureRetries).Append(", captures=")
                    .Append(Captures.Count).Append(", artifacts=")
                    .Append(s_OutputDirectory);
            }
            string reportText = report.ToString();
            File.WriteAllText(
                Path.Combine(s_OutputDirectory, "report.txt"),
                reportText,
                new UTF8Encoding(false));
            Finish(true, reportText);
        }

        private static int MeasureMaximumDifferenceAround(
            ImageData left, ImageData right, Vector2Int centre)
        {
            int maximum = 0;
            for (int offsetY = -2; offsetY <= 2; offsetY++)
            {
                for (int offsetX = -2; offsetX <= 2; offsetX++)
                {
                    int x = Mathf.Clamp(centre.x + offsetX, 0, left.Width - 1);
                    int y = Mathf.Clamp(centre.y + offsetY, 0, left.Height - 1);
                    int index = (y * left.Width) + x;
                    maximum = Math.Max(
                        maximum,
                        MaximumRgbDifference(left.Pixels[index], right.Pixels[index]));
                }
            }
            return maximum;
        }

        private static void AssertSameCameraMatrices(
            CaptureSpec baseline, CaptureSpec composed)
        {
            if (!baseline.CameraMatricesRecorded || !composed.CameraMatricesRecorded)
            {
                throw new InvalidOperationException(
                    baseline.Id + " camera matrices were not recorded.");
            }

            const float tolerance = 1.0e-6f;
            for (int index = 0; index < 16; index++)
            {
                if (Mathf.Abs(
                        baseline.WorldToCameraMatrix[index] -
                        composed.WorldToCameraMatrix[index]) > tolerance ||
                    Mathf.Abs(
                        baseline.ProjectionMatrix[index] -
                        composed.ProjectionMatrix[index]) > tolerance)
                {
                    throw new InvalidOperationException(
                        baseline.Id + " and " + composed.Id +
                        " were captured with different Camera matrices at element " + index + ".");
                }
            }
        }

        private static Color32 SampleCaptureTargetColour(
            ImageData image, CaptureSpec spec)
        {
            Vector2Int pixel = ResolveCaptureTexturePixel(spec, image);
            return image.Pixels[(pixel.y * image.Width) + pixel.x];
        }

        private static Vector2Int ResolveCaptureTexturePixel(
            CaptureSpec spec, ImageData image)
        {
            if (spec == null || !spec.CapturePixelRecorded || image == null ||
                !TryConvertCapturePixelToTextureForTesting(
                    spec.CapturePixelFromTopLeft,
                    image.Width,
                    image.Height,
                    out Vector2Int texturePixel))
            {
                throw new InvalidOperationException(
                    "Capture target pixel is outside the PNG for " + (spec?.Id ?? "<null>") + ".");
            }

            return texturePixel;
        }

        internal static bool TryConvertCapturePixelToTextureForTesting(
            Vector2Int capturePixelFromTopLeft,
            int width,
            int height,
            out Vector2Int texturePixel)
        {
            texturePixel = default;
            if (width <= 0 || height <= 0 ||
                capturePixelFromTopLeft.x < 0 || capturePixelFromTopLeft.x >= width ||
                capturePixelFromTopLeft.y < 0 || capturePixelFromTopLeft.y >= height)
            {
                return false;
            }

            texturePixel = new Vector2Int(
                capturePixelFromTopLeft.x,
                height - 1 - capturePixelFromTopLeft.y);
            return true;
        }

        private static void AssertSameCapturePixel(
            CaptureSpec leftSpec,
            Vector2Int left,
            CaptureSpec rightSpec,
            Vector2Int right)
        {
            if (left != right)
            {
                throw new InvalidOperationException(
                    leftSpec.Id + " and " + rightSpec.Id +
                    " used different physical capture pixels: " + left + " -> " + right + ".");
            }
        }

        private static CaptureSpec GetCapture(string id)
        {
            if (!CaptureById.TryGetValue(id, out CaptureSpec spec))
            {
                throw new InvalidOperationException("Missing boundary capture spec: " + id);
            }
            return spec;
        }

        private static ImageData LoadImage(CaptureSpec spec)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!File.Exists(spec.OutputPath) ||
                    !ImageConversion.LoadImage(
                        texture, File.ReadAllBytes(spec.OutputPath), false))
                {
                    throw new InvalidOperationException(
                        "Could not load boundary capture: " + spec.OutputPath);
                }

                return new ImageData
                {
                    Width = texture.width,
                    Height = texture.height,
                    Pixels = texture.GetPixels32(),
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void ValidateSameSize(
            ImageData expected, ImageData actual, string scenario)
        {
            if (expected.Width != actual.Width || expected.Height != actual.Height)
            {
                throw new InvalidOperationException(
                    scenario + " capture size changed: " + expected.Width + "x" +
                    expected.Height + " -> " + actual.Width + "x" + actual.Height + ".");
            }
        }

        private static bool[] BuildDifferenceMask(ImageData baseline, ImageData actual)
        {
            var mask = new bool[baseline.Pixels.Length];
            for (int index = 0; index < mask.Length; index++)
            {
                Color32 left = baseline.Pixels[index];
                Color32 right = actual.Pixels[index];
                mask[index] = Math.Abs(left.r - right.r) >= DifferenceThreshold ||
                    Math.Abs(left.g - right.g) >= DifferenceThreshold ||
                    Math.Abs(left.b - right.b) >= DifferenceThreshold;
            }
            return mask;
        }

        private static bool TryMeasureAlignmentChangedRatio(
            CaptureSpec spec,
            out double changedRatio)
        {
            changedRatio = double.NaN;
            CaptureSpec baselineSpec = GetCapture(spec.Path + ".Alignment.baseline");
            ImageData baseline = LoadImage(baselineSpec);
            ImageData actual = LoadImage(spec);
            if (baseline.Width != actual.Width || baseline.Height != actual.Height)
            {
                changedRatio = 1.0;
                return true;
            }

            return TryMeasureChangedPixelRatioForTesting(
                baseline.Pixels,
                actual.Pixels,
                DifferenceThreshold,
                out changedRatio);
        }

        internal static bool TryMeasureChangedPixelRatioForTesting(
            Color32[] baseline,
            Color32[] actual,
            int differenceThreshold,
            out double changedRatio)
        {
            changedRatio = double.NaN;
            if (baseline == null || actual == null || baseline.Length == 0 ||
                baseline.Length != actual.Length || differenceThreshold <= 0)
            {
                return false;
            }

            int changed = 0;
            for (int index = 0; index < baseline.Length; index++)
            {
                Color32 left = baseline[index];
                Color32 right = actual[index];
                if (Math.Abs(left.r - right.r) >= differenceThreshold ||
                    Math.Abs(left.g - right.g) >= differenceThreshold ||
                    Math.Abs(left.b - right.b) >= differenceThreshold)
                {
                    changed++;
                }
            }

            changedRatio = changed / (double)baseline.Length;
            return true;
        }

        private static int AnalyzeComposition(
            string scenario,
            string targetName,
            bool expectBlend,
            ImageData baseline,
            ImageData composed,
            Vector2Int samplePixel,
            Color32 displayedFaceColour)
        {
            int maximumError = 0;
            bool targetSeen = false;
            bool changed = false;
            Color32 worstSource = default;
            Color32 worstActual = default;
            Color32 worstExpected = default;
            for (int offsetY = -2; offsetY <= 2; offsetY++)
            {
                for (int offsetX = -2; offsetX <= 2; offsetX++)
                {
                    int x = Mathf.Clamp(samplePixel.x + offsetX, 0, baseline.Width - 1);
                    int y = Mathf.Clamp(samplePixel.y + offsetY, 0, baseline.Height - 1);
                    int index = (y * baseline.Width) + x;
                    Color32 source = baseline.Pixels[index];
                    Color32 actual = composed.Pixels[index];
                    bool isTargetPixel = IsTargetPixel(targetName, source);
                    targetSeen |= isTargetPixel;
                    if (!isTargetPixel)
                    {
                        // 同じ5x5内でも別の深度にある物体は合成結果が異なります。
                        // 固有色マスクで指定した対象画素だけを比較し、手前の別物体を
                        // 「境界の奥にある対象」と誤認しないようにします。
                        continue;
                    }
                    int rawDifference = MaximumRgbDifference(source, actual);
                    changed |= rawDifference > CompositionTolerance;
                    Color32 expected = expectBlend
                        ? CalculateExpectedBlend(source, displayedFaceColour)
                        : source;
                    int error = MaximumRgbDifference(expected, actual);
                    if (error > maximumError)
                    {
                        maximumError = error;
                        worstSource = source;
                        worstActual = actual;
                        worstExpected = expected;
                    }
                }
            }

            if (!targetSeen)
            {
                throw new InvalidOperationException(
                    scenario + " did not present " + targetName +
                    " at the published Scene View camera-centre pixel " + samplePixel +
                    ". capture=" +
                    (GetCapture(scenario + ".baseline").RuntimeDiagnostic ?? "<none>"));
            }
            if (expectBlend && !changed)
            {
                throw new InvalidOperationException(
                    scenario + " did not blend the boundary face over the target. capture=" +
                    (GetCapture(scenario + ".baseline").RuntimeDiagnostic ?? "<none>"));
            }
            if (maximumError > CompositionTolerance)
            {
                throw new InvalidOperationException(
                    scenario + " alpha composition error exceeds " +
                    CompositionTolerance + "/255: max=" + maximumError + "/255, " +
                    "source=" + FormatColour(worstSource) + ", expected=" +
                    FormatColour(worstExpected) + ", actual=" +
                    FormatColour(worstActual) + ", face=" +
                    FormatColour(displayedFaceColour) + ". capture=" +
                    (GetCapture(scenario + ".baseline").RuntimeDiagnostic ?? "<none>"));
            }
            return maximumError;
        }

        private static string FormatColour(Color32 colour) =>
            colour.r + ":" + colour.g + ":" + colour.b;

        private static bool IsTargetPixel(string targetName, Color32 pixel)
        {
            if (targetName.EndsWith("Moon", StringComparison.Ordinal))
            {
                return pixel.r >= pixel.g + 24 && pixel.b >= pixel.g + 24;
            }
            return pixel.g >= pixel.r + 24 && pixel.g >= pixel.b + 24;
        }

        private static Color32 CalculateExpectedBlend(
            Color32 scenePixel, Color32 displayedFacePixel)
        {
            Color scene = scenePixel;
            Color face = displayedFacePixel;
            // 境界面はScene ViewのシーンRTが表示用へ解決された後、duringSceneGuiで描画されます。
            // したがって外部キャプチャ同士の比較はProjectの作業ColorSpaceではなく、実際に
            // Blend stateが読み書きする表示画素空間で通常Alpha式を評価します。ここで再度
            // linear化すると、既に解決済みの宛先へ二重の色空間変換を適用してしまいます。
            Color result = face * BoundaryOpacity + scene * (1.0f - BoundaryOpacity);
            result.a = 1.0f;
            return result;
        }

        private static int MaximumRgbDifference(Color32 left, Color32 right) =>
            Math.Max(
                Math.Abs(left.r - right.r),
                Math.Max(
                    Math.Abs(left.g - right.g),
                    Math.Abs(left.b - right.b)));

        private static void AbortForReload() =>
            Finish(false, "Boundary GPU verification was interrupted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(false, "Boundary GPU verification was interrupted by Editor shutdown.");

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            EditorApplication.update -= Tick;
            SceneView.beforeSceneGui -= OnBeforeSceneGuiDiagnostic;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRenderingDiagnostic;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniSceneViewCapture.CancelWithoutCallback();
            OmniExternalInputBridge.CancelWithoutCallback();
            try
            {
                OmniEditorSpatialBoundary.ResetBoundaryGpuVerificationOverridesForTesting();
                if (s_ViewState != null)
                {
                    s_ViewState.ComparisonMode = s_RestoreComparisonMode;
                    s_ViewState.UseGameCameraAsWarpCenter =
                        s_RestoreUseGameCameraAsWarpCenter;
                    s_ViewState.WarpCameraOverride = s_RestoreWarpCameraOverride;
                    s_ViewState.SceneViewMode = s_RestoreSceneViewMode;
                    s_ViewState.StandardDisplayMode = s_RestoreStandardDisplayMode;
                    s_ViewState.RadialDisplayMode = s_RestoreRadialDisplayMode;
                    s_ViewState.ConnectionWireEnabled = s_RestoreConnectionWireEnabled;
                    s_ViewState.ShowSafetyBoundaryFaces = s_RestoreShowSafetyBoundaryFaces;
                    s_ViewState.GridShowPlaneXZ = s_RestoreGridShowPlaneXZ;
                    s_ViewState.GridShowPlaneXY = s_RestoreGridShowPlaneXY;
                    s_ViewState.GridShowPlaneYZ = s_RestoreGridShowPlaneYZ;
                    s_ViewState.GridXAxisColor = s_RestoreGridXAxisColor;
                    s_ViewState.GridYAxisColor = s_RestoreGridYAxisColor;
                    s_ViewState.GridZAxisColor = s_RestoreGridZAxisColor;
                }

                RadialBatchRendererRegistry.Mode = s_RestoreBackendMode;
                Omni.Logical.OmniCullingDebug.DisableCulling = s_RestoreDisableCulling;
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                if (s_SceneView != null)
                {
                    s_SceneView.in2DMode = s_RestoreIn2DMode;
                    s_SceneView.orthographic = s_RestoreOrthographic;
                    s_SceneView.size = s_RestoreSize;
                    s_SceneView.camera.cullingMask = s_RestoreCullingMask;
                    s_SceneView.camera.nearClipPlane = s_RestoreNearClip;
                    s_SceneView.camera.farClipPlane = s_RestoreFarClip;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        s_SceneView, s_RestoreNavigatorVisible);
                    if (s_OmniOverlay != null)
                    {
                        s_OmniOverlay.collapsed = s_RestoreOmniOverlayCollapsed;
                    }
                    if (s_HasRestoreEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, s_RestoreEye, s_RestoreRotation);
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreRotation;
                    }
                    s_SceneView.Repaint();
                }
                Tools.visibleLayers = s_RestoreVisibleLayers;
                Selection.objects = s_RestoreSelection ?? Array.Empty<UnityEngine.Object>();
            }
            catch (Exception restoreException)
            {
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                ClearState();
            }

            if (!succeeded)
            {
                // これまでDebug.Logが0件だったため、失敗してもConsole/Editor.logへ何も
                // 残らなかった。例外メッセージ(診断値を含む)を最低1行、必ずConsoleへ出す。
                Debug.LogError("[InteractionStageBoundaryGpu] " + message);
            }

            completion?.Invoke(succeeded, message);
        }

        private static void ClearState()
        {
            s_Completion = null;
            s_SceneView = null;
            s_ViewState = null;
            s_OmniOverlay = null;
            s_RestoreSelection = null;
            s_DiagnosticUnityMoonRenderer = null;
            s_LastUnityBeginDiagnostic = null;
            s_UnityBeginRevision = 0;
            s_CaptureIndex = 0;
            s_RemainingUpdates = 0;
            s_SpecConfigured = false;
            s_CaptureRunning = false;
            s_AlignmentOnly = false;
            s_ScenarioFilter = null;
            s_Deadline = 0.0;
            s_OutputDirectory = null;
            Captures.Clear();
            CaptureById.Clear();
        }

        /// <summary>
        /// Scene ViewのLayer可視性正本と一時Cameraを同じmaskへ揃えます。
        /// Cameraだけの変更は次RepaintでUnityに上書きされるため、必ず両方を更新します。
        /// </summary>
        /// <param name="camera">S03実GPU検証に使うScene View Camera。nullは許可します。</param>
        /// <param name="cullingMask">検証対象だけを含むUnity Layer bit mask。</param>
        internal static void ApplyCaptureLayerMask(Camera camera, int cullingMask)
        {
            Tools.visibleLayers = cullingMask;
            if (camera != null)
            {
                camera.cullingMask = cullingMask;
            }
        }
    }
}
#endif
