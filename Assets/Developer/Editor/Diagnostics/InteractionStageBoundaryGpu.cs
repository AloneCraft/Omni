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
            // 撮影の直後に記録した、撮影矩形に重なる浮いたウィンドウです（PNG の左上を原点とする画素の矩形）。
            internal OmniScreenOccluder[] Occluders = Array.Empty<OmniScreenOccluder>();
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
        // 外部 capture で Unity を前面にした最初の成功から Finish までの、前面に関する観測窓です。
        private static OmniExternalInputObservationWindow s_ObservationWindow;
        // 観測の途中で assembly の再読み込みが始まり、打ち切った場合に true です。
        private static bool s_InterruptedByAssemblyReload;
        // SaveRestoreState で復元する値を保存した後だけ true です。保存前の Finish は何も戻しません。
        private static bool s_HasRestoreState;
        // 撮影の途中で崩れ、その場で観測を終えた前提の記録です（撮影前に描画や BRG が進まなかった撮影、浮いた
        // ウィンドウで説明できる alignment の不一致）。Finish の前提の報告に入ります。
        private static readonly List<OmniObservationReport> s_RecordedPreconditions = new();
        // 解析中の測定（alignment の面 1 つ、合成の scenario 1 つ）の領域に重なった浮いたウィンドウです。その測定の
        // 途中で終わった（不合格の）観測だけで、前提の報告に入ります。
        private static readonly List<OmniObservationReport> s_MeasurementOcclusions = new();
        // 合格した測定の領域に重なった浮いたウィンドウです。遮られた合格は合格の証拠にならないので、観測が合格で
        // 終わるときだけ前提の報告に入ります。別の測定の不合格の理由にはしません。
        private static readonly List<OmniObservationReport> s_PassedMeasurementOcclusions = new();
        // 観測の前提に使う Editor の環境と観測窓の端点を読む口です。テストだけが偽の値を返す口を渡します。
        private static OmniObservationSampler s_Sampler = OmniObservationSampler.Live;
        // 観測の間の Scene View Camera の描画の開始の回数です。撮影の前に描画が進んだことの前提に使います。
        private static OmniObservationRenderCounter s_RenderCounter;
        // 撮影の設定を終えた時点の描画回数と BRG の culling の値です。
        private static OmniObservationWindowSample s_RenderWindowBegin;
        // 落ち着きの更新を終えても描画が始まっていない撮影で、描画を待つ期限です（Editor の時刻）。
        private static double s_RenderWaitDeadline;
        private const string ObserverName = nameof(InteractionStageBoundaryGpu);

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
            // 観測の前提が崩れている場合は、例外（Failed と区別できない）ではなく Unavailable の完了を返します。
            if (s_Running)
            {
                CompleteUnavailable(
                    completion,
                    "Interaction Stage boundary GPU verification is already running.",
                    OmniObservationReason.ObservationAlreadyRunning);
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            bool expectedScene = alignmentOnly
                ? IsAlignmentOnlySceneSupportedForTesting(scene.name)
                : string.Equals(scene.name, RequiredSceneName, StringComparison.Ordinal);
            if (!scene.IsValid() || !scene.isLoaded || !expectedScene)
            {
                CompleteUnavailable(
                    completion,
                    alignmentOnly
                        ? "Open Galaxy before boundary alignment GPU verification."
                        : "Open S03_BoundaryComposition before boundary GPU verification.",
                    OmniObservationReason.UnsupportedScene);
                return;
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (!alignmentOnly)
            {
                // S03 の合成は OS の screen capture で撮るため、S03 以外の Scene の物体も画像に写ります。
                // S03 だけが読み込まれていることを前提にします（段階受入は S03 を単独で開きます）。
                OmniObservationReport editorPreconditions = OmniObservationPreconditions.Evaluate(
                    ObserverName,
                    OmniObservationEnvironmentReader.Capture(sceneView, includeOcclusion: false),
                    new OmniObservationRequirements
                    {
                        expectedScenePaths = new[]
                        {
                            string.IsNullOrEmpty(scene.path)
                                ? OmniObservationEnvironmentReader.UntitledScenePath
                                : scene.path,
                        },
                        allowPlayMode = false,
                    });
                if (!editorPreconditions.IsPassed)
                {
                    completion?.Invoke(
                        false,
                        editorPreconditions.PrependMarker(
                            "Boundary GPU verification preconditions were not met: " +
                            editorPreconditions.detail));
                    return;
                }
            }

            OmniViewState viewState = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            if (sceneView?.camera == null || viewState == null)
            {
                CompleteUnavailable(
                    completion,
                    "The live Scene View or Omni view state is unavailable.",
                    OmniObservationReason.SceneViewUnavailable);
                return;
            }

            BeginObservation(completion, null, null);
            s_AlignmentOnly = alignmentOnly;
            s_ScenarioFilter = scenarioFilter;
            s_SceneView = sceneView;
            s_ViewState = viewState;
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;

            // BeginObservation の後の例外は、必ず Finish で観測を閉じます（実行中の印と購読を残さないため）。
            try
            {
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
                s_RenderCounter = OmniObservationRenderCounter.Begin(sceneView.camera);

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
                sceneView.Focus();
                sceneView.Repaint();
            }
            // 観測を閉じた後の例外（完了の呼び出しの例外など）は、握りつぶさずに呼び出し元へ伝えます。
            catch (Exception exception) when (s_Running)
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

            return OmniObservationEnvironmentReader.DescribeFloatingWindows(
                OmniObservationEnvironmentReader.FindFloatingWindowsOver(s_SceneView));
        }

        private static void CompleteUnavailable(
            Action<bool, string> completion,
            string message,
            OmniObservationReason reason)
        {
            OmniObservationReport report = OmniObservationReport.Create(
                ObserverName,
                OmniObservationOutcome.Unavailable,
                new[] { reason },
                message);
            completion?.Invoke(false, report.PrependMarker(message));
        }

        /// <summary>
        /// 観測の状態を始めます。<see cref="RunCore"/> と、観測の開始と終了だけを確かめるテストの入口が共有します。
        /// assembly の再読み込みと Editor の終了は、ここから <see cref="Finish"/> までの間に起きれば観測を打ち切ります。
        /// </summary>
        private static void BeginObservation(
            Action<bool, string> completion,
            OmniExternalInputObservationWindow windowOverride,
            OmniObservationSampler samplerOverride)
        {
            s_Running = true;
            s_ObservationWindow?.Close();
            s_RenderCounter?.Close();
            s_RenderCounter = null;
            s_Sampler = samplerOverride ?? OmniObservationSampler.Live;
            // 実行ではブリッジの完了を購読する窓を作ります。テストだけが記録済みの窓を渡せます。
            s_ObservationWindow = windowOverride ?? OmniExternalInputObservationWindow.Begin(s_Sampler);
            s_InterruptedByAssemblyReload = false;
            s_RecordedPreconditions.Clear();
            s_MeasurementOcclusions.Clear();
            s_PassedMeasurementOcclusions.Clear();
            s_Completion = completion;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            EditorApplication.quitting += AbortForQuit;
        }

        /// <summary>
        /// Scene View・撮影・Scene の変更なしに、実行と同じ <see cref="BeginObservation"/> で観測の状態だけを始めます。
        /// <paramref name="window"/> が null なら実行と同じくブリッジを購読する窓を使います。<paramref name="sampler"/>
        /// を渡すと、終了の前提の判定は実 Editor ではなくその値を読みます。終わりは <see cref="FinishForTesting"/>
        /// などの、実行と同じ終了の経路で迎えます。
        /// </summary>
        internal static void BeginObservationOnlyForTesting(
            Action<bool, string> completion,
            OmniExternalInputObservationWindow window = null,
            OmniObservationSampler sampler = null)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "Boundary GPU verification is running; the observation-only test cannot start.");
            }

            BeginObservation(completion, window, sampler);
        }

        internal static void FinishForTesting(bool succeeded, string message) =>
            Finish(succeeded, message);

        /// <summary>
        /// Unity の alignment の edges の撮影の完了を、ブリッジの完了と同じ入口（<see cref="OnCaptureCompleted"/>）へ
        /// 渡します。撮影の一覧は作らないので、成功の完了は baseline の撮影を引けずに完了の処理が例外になります。
        /// </summary>
        internal static void DeliverAlignmentCaptureCompletionForTesting(
            string outputPath, bool succeeded, string message)
        {
            OnCaptureCompleted(
                new CaptureSpec
                {
                    Path = DisplayPath.Unity,
                    Kind = CaptureKind.AlignmentEdges,
                    Id = DisplayPath.Unity + ".Alignment.edges",
                    OutputPath = outputPath,
                },
                succeeded,
                message);
        }

        internal static void AbortForReloadForTesting() => AbortForReload();

        internal static bool IsRunningForTesting => s_Running;

        /// <summary>前面の観測窓が、Unity を前面にして成功した外部要求の完了を受け取って始まっていれば true です。</summary>
        internal static bool IsObservationWindowStartedForTesting =>
            s_ObservationWindow != null && s_ObservationWindow.Started;

        /// <summary>
        /// Finish の時点（Overlay の折りたたみを戻す前）の Editor の状態と遮蔽、前面の観測窓、assembly の再読み込み、
        /// 観測の途中で記録した前提の崩れをまとめた前提の報告です。Omni Overlay の展開は、外部撮影が 1 枚でも成功した
        /// 観測だけで問います（撮影の無い終了、たとえば Overlay を折りたたむ前の setup の例外では、遮蔽は失敗の
        /// 原因になり得ないためです）。測定の領域の遮蔽は、途中で終わった測定のものだけを入れ、合格した測定のものは
        /// 観測が合格で終わるときだけ入れます（遮蔽を、遮られていない別の測定の不合格の理由にしないためです）。
        /// </summary>
        /// <param name="succeeded">計測が合格で終わる場合は true です。</param>
        private static OmniObservationReport EvaluateObservationPreconditions(bool succeeded)
        {
            bool capturedImages = s_ObservationWindow != null &&
                s_ObservationWindow.SucceededCompletionCount > 0;
            // Scene View が無くても、Play・コンパイル・更新は読みます（実行の途中で他の主体が始めた場合を含む）。
            OmniObservationReport environment = OmniObservationPreconditions.Evaluate(
                ObserverName,
                s_Sampler.CaptureEnvironment(s_SceneView, includeOcclusion: true),
                new OmniObservationRequirements
                {
                    allowPlayMode = false,
                    requireNoOcclusion = capturedImages,
                });
            OmniObservationReport window = s_ObservationWindow?.Evaluate(ObserverName);
            OmniObservationReport reload = s_InterruptedByAssemblyReload
                ? OmniObservationReport.Create(
                    ObserverName,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.AssemblyReloadInterrupted },
                    "assembly reload started before the observation finished")
                : null;
            var reports = new List<OmniObservationReport> { environment, window, reload };
            reports.AddRange(s_RecordedPreconditions);
            reports.AddRange(s_MeasurementOcclusions);
            if (succeeded)
            {
                reports.AddRange(s_PassedMeasurementOcclusions);
            }
            return OmniObservationPreconditions.Merge(ObserverName, reports.ToArray());
        }

        /// <summary>
        /// 撮影の設定を終えた時点から撮影を要求する直前までに、Scene View の描画が進んだか（BRG の経路では BRG の
        /// culling も進んだか）を判定します。描画が進まないまま撮った画像は、設定を反映した描画の証拠にならないため、
        /// 前提の崩れとして記録し Unavailable を返します。描画が進んだのに BRG の culling が進まなかった場合は製品の
        /// 失敗の証拠なので、記録せず Failed を返します（呼び出し側が計測の不合格として観測を終えます）。
        /// </summary>
        /// <param name="label">記録の補足の頭に付ける名前です。</param>
        /// <param name="begin">窓の開始の値です。</param>
        /// <param name="end">窓の終了の値です。</param>
        /// <param name="requireBrgAdvance">BRG の culling の前進を問うなら true です。</param>
        /// <param name="detail">Passed 以外のときの補足です。</param>
        internal static OmniObservationOutcome RecordRenderWindow(
            string label,
            in OmniObservationWindowSample begin,
            in OmniObservationWindowSample end,
            bool requireBrgAdvance,
            out string detail)
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateWindow(
                ObserverName,
                begin,
                end,
                new OmniObservationWindowRequirements
                {
                    minimumObservedFrames = 1,
                    requireBrgAdvance = requireBrgAdvance,
                });
            detail = report.IsPassed ? string.Empty : label + ": " + report.detail;
            if (report.Outcome == OmniObservationOutcome.Unavailable)
            {
                s_RecordedPreconditions.Add(OmniObservationReport.Create(
                    ObserverName,
                    OmniObservationOutcome.Unavailable,
                    report.GetReasons(),
                    detail));
            }

            return report.Outcome;
        }

        // 撮影の描画窓の端点を読みます。BRG の経路だけ、Scene View Camera の BRG の culling を読みます。
        private static OmniObservationWindowSample SampleRenderWindow(CaptureSpec spec)
        {
            Camera brgCamera = spec.Path == DisplayPath.Brg ? s_SceneView?.camera : null;
            return s_Sampler.SampleWindow(brgCamera, s_RenderCounter?.Count ?? 0);
        }

        /// <summary>
        /// 解析で測定に使う画素の領域と、その画像を撮った撮影の時点の浮いたウィンドウを照合し、重なれば記録します。
        /// Scene View に重なっていても、測定した画素に重ならないウィンドウは理由にしません。
        /// </summary>
        private static void RecordMeasuredRegionOcclusion(
            string label, RectInt measuredRegion, params CaptureSpec[] specs)
        {
            RecordRegionOcclusion(label, measuredRegion, CollectCaptureOccluders(specs));
        }

        /// <summary>撮影ごとに記録した浮いたウィンドウを、撮影の Id を名前の頭に付けて 1 つの一覧にします。</summary>
        private static List<OmniScreenOccluder> CollectCaptureOccluders(params CaptureSpec[] specs)
        {
            var occluders = new List<OmniScreenOccluder>();
            foreach (CaptureSpec spec in specs)
            {
                if (spec?.Occluders == null)
                {
                    continue;
                }
                foreach (OmniScreenOccluder occluder in spec.Occluders)
                {
                    occluders.Add(new OmniScreenOccluder(spec.Id + ":" + occluder.name, occluder.rect));
                }
            }

            return occluders;
        }

        /// <summary>
        /// 解析の測定（alignment の面 1 つ、合成の scenario 1 つ）を 1 つ行います。<paramref name="recordOcclusion"/> で
        /// 測定の領域の遮蔽を記録してから <paramref name="measure"/> を実行します。<paramref name="measure"/> は不合格を
        /// 例外で返します。例外はそのまま伝わり、この測定の遮蔽は前提の崩れとして <see cref="Finish"/> の報告に入ります。
        /// 例外なく戻った（合格した）測定の遮蔽は、観測が合格で終わるときだけ前提の報告に入り、後の測定の不合格の理由に
        /// はなりません。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// 不合格の測定の後に解析が続いた場合。前の測定の遮蔽を、この失敗の理由にはしません。
        /// </exception>
        private static T Measure<T>(Action recordOcclusion, Func<T> measure)
        {
            if (s_MeasurementOcclusions.Count > 0)
            {
                // 不合格の測定は例外で解析を止めるので、ここに来るのは解析の作りの誤りです。遮蔽で隠さず Failed にします。
                s_MeasurementOcclusions.Clear();
                throw new InvalidOperationException(
                    "A boundary measurement started after a failed measurement without finishing the observation.");
            }

            recordOcclusion();
            T result = measure();
            s_PassedMeasurementOcclusions.AddRange(s_MeasurementOcclusions);
            s_MeasurementOcclusions.Clear();
            return result;
        }

        /// <summary>
        /// alignment の面 1 つを測定します。面の差分 mask の測定領域（最大連結成分の外接矩形に 2 画素を足したもの）と
        /// 撮影の遮蔽物を照合して記録し、面の境界と辺の距離が許容を超えれば例外で不合格を返します（<see cref="Measure"/>）。
        /// 解析はこの測定を撮影の画像から作った mask で呼びます。
        /// </summary>
        /// <param name="label">遮蔽の記録に付ける名前です。</param>
        /// <param name="faceMask">面の差分 mask（テクスチャの下が原点）です。</param>
        /// <param name="edgeMask">辺の差分 mask（テクスチャの下が原点）です。</param>
        /// <param name="width">画像の幅です。</param>
        /// <param name="height">画像の高さです。</param>
        /// <param name="occluders">測定に使った撮影の遮蔽物（PNG の左上原点）です。</param>
        /// <param name="describeFailure">不合格の記述を、測った最大距離と境界の画素数から作ります。</param>
        /// <param name="boundaryPixels">合格した面の境界の画素数です。</param>
        /// <returns>合格した面の境界と辺の最大距離（画素）です。</returns>
        internal static int MeasureAlignmentFace(
            string label,
            bool[] faceMask,
            bool[] edgeMask,
            int width,
            int height,
            IReadOnlyList<OmniScreenOccluder> occluders,
            Func<int, int, string> describeFailure,
            out int boundaryPixels)
        {
            int measuredBoundaryPixels = 0;
            int measured = Measure(
                () => RecordRegionOcclusion(
                    label,
                    ResolveMeasuredFaceRegion(faceMask, width, height, MaximumFaceEdgeDistancePixels + 1),
                    occluders),
                () =>
                {
                    if (!TryMeasureFaceEdgeDistanceForTesting(
                            faceMask,
                            edgeMask,
                            width,
                            height,
                            MaximumFaceEdgeDistancePixels,
                            out int maximum,
                            out measuredBoundaryPixels))
                    {
                        throw new InvalidOperationException(describeFailure(maximum, measuredBoundaryPixels));
                    }

                    return maximum;
                });
            boundaryPixels = measuredBoundaryPixels;
            return measured;
        }

        /// <summary>
        /// 測定に使う画素の領域と遮蔽物（同じ PNG の左上原点の座標）を照合し、重なれば解析中の測定の遮蔽として
        /// 記録します（<see cref="Measure"/>）。
        /// </summary>
        private static void RecordRegionOcclusion(
            string label, RectInt measuredRegion, IReadOnlyList<OmniScreenOccluder> occluders)
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateRegionOcclusion(
                ObserverName, measuredRegion, occluders);
            if (!report.IsPassed)
            {
                s_MeasurementOcclusions.Add(OmniObservationReport.Create(
                    ObserverName,
                    OmniObservationOutcome.Unavailable,
                    report.GetReasons(),
                    label + ": " + report.detail));
            }
        }

        /// <summary>
        /// 撮影の直後に、撮影矩形に重なる浮いたウィンドウを PNG の左上を原点とする画素の矩形で返します。
        /// 遮蔽かどうかは、解析で測定に使う領域が分かってから判定します。
        /// </summary>
        private static OmniScreenOccluder[] RecordCaptureOccluders()
        {
            if (s_SceneView == null ||
                !OmniExternalInputBridge.TryGetLastPublishedCaptureScreenRect(out RectInt captureRect))
            {
                return Array.Empty<OmniScreenOccluder>();
            }

            return ConvertOccludersToCapturePixels(
                OmniObservationEnvironmentReader.FindFloatingWindowOccluders(s_SceneView),
                captureRect);
        }

        /// <summary>
        /// 画面座標の遮蔽物を、撮影矩形の左上を原点とする PNG の画素の矩形へ移し、撮影矩形の外を切り落とします。
        /// 撮影矩形と重ならない遮蔽物は返しません。
        /// </summary>
        internal static OmniScreenOccluder[] ConvertOccludersToCapturePixels(
            IReadOnlyList<OmniScreenOccluder> screenOccluders, RectInt captureScreenRect)
        {
            var result = new List<OmniScreenOccluder>();
            if (screenOccluders == null || captureScreenRect.width <= 0 || captureScreenRect.height <= 0)
            {
                return result.ToArray();
            }

            foreach (OmniScreenOccluder occluder in screenOccluders)
            {
                int xMin = Math.Max(occluder.rect.x - captureScreenRect.x, 0);
                int yMin = Math.Max(occluder.rect.y - captureScreenRect.y, 0);
                int xMax = Math.Min(
                    occluder.rect.x + occluder.rect.width - captureScreenRect.x,
                    captureScreenRect.width);
                int yMax = Math.Min(
                    occluder.rect.y + occluder.rect.height - captureScreenRect.y,
                    captureScreenRect.height);
                if (xMax > xMin && yMax > yMin)
                {
                    result.Add(new OmniScreenOccluder(
                        occluder.name, new RectInt(xMin, yMin, xMax - xMin, yMax - yMin)));
                }
            }

            return result.ToArray();
        }

        /// <summary>
        /// 面の差分 mask（テクスチャの下が原点）の最大連結成分から、測定に使う画素の外接矩形を PNG の左上を
        /// 原点とする座標で返します。遮蔽で成分が欠けた側の境目や、面の近くの辺も重なりとして捕えるため、
        /// <paramref name="margin"/> だけ広げます。成分が空（面が全く写っていない）なら画像全体を返します。
        /// </summary>
        internal static RectInt ResolveMeasuredFaceRegion(
            bool[] faceMask, int width, int height, int margin)
        {
            var whole = new RectInt(0, 0, Math.Max(width, 0), Math.Max(height, 0));
            if (faceMask == null || width <= 0 || height <= 0 || faceMask.Length != width * height)
            {
                return whole;
            }

            return ResolveMaskBoundsFromTopLeft(
                ExtractLargestComponent(faceMask, width, height), width, height, margin);
        }

        /// <summary>
        /// baseline と比べて変化した全画素（テクスチャの下が原点の mask）の外接矩形を、PNG の左上を原点とする
        /// 座標で返します。撮り直しても baseline と大きく違う撮影の失敗文に載せる診断用の領域です（遮蔽の判定は
        /// <see cref="EvaluateAlignmentMismatchOcclusion"/> が画素単位で行います）。変化が無い、または mask が画像と
        /// 合わない場合は画像全体を返します。
        /// </summary>
        internal static RectInt ResolveChangedRegion(bool[] changedMask, int width, int height)
        {
            var whole = new RectInt(0, 0, Math.Max(width, 0), Math.Max(height, 0));
            if (changedMask == null || width <= 0 || height <= 0 ||
                changedMask.Length != width * height)
            {
                return whole;
            }

            return ResolveMaskBoundsFromTopLeft(changedMask, width, height, 0);
        }

        // mask（テクスチャの下が原点）の true の外接矩形を、PNG の左上原点へ移して margin だけ広げます。空なら画像全体です。
        private static RectInt ResolveMaskBoundsFromTopLeft(bool[] mask, int width, int height, int margin)
        {
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!mask[(y * width) + x])
                    {
                        continue;
                    }
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            if (maxX < 0)
            {
                return new RectInt(0, 0, width, height);
            }

            int pad = Math.Max(margin, 0);
            int left = Math.Max(minX - pad, 0);
            int top = Math.Max((height - 1 - maxY) - pad, 0);
            int right = Math.Min(maxX + 1 + pad, width);
            int bottom = Math.Min((height - 1 - minY) + 1 + pad, height);
            return new RectInt(left, top, right - left, bottom - top);
        }

        /// <summary>撮影の目標画素（PNG の左上が原点）を中心に、合成の解析が読む 5x5 の領域を返します。</summary>
        private static RectInt ResolveCompositionSampleRegion(CaptureSpec spec)
        {
            return new RectInt(
                spec.CapturePixelFromTopLeft.x - 2,
                spec.CapturePixelFromTopLeft.y - 2,
                5,
                5);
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
            s_HasRestoreState = true;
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
                    s_RenderWindowBegin = SampleRenderWindow(spec);
                    s_RenderWaitDeadline = 0.0;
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

                // 設定の後に描画が進んでいない画面は、設定を反映した描画の証拠になりません。落ち着きの更新を終えても
                // 描画がまだ始まっていなければ、期限まで描画の開始を待ちます（更新と描画の頻度は同じとは限りません）。
                // 期限を過ぎても描画が無ければ、製品の不合格ではなく観測の前提の崩れとして、撮らずに終えます。描画が
                // 進んだのに BRG の culling が進まなければ、BRG が描画された Scene View を cull しなかった製品の失敗です。
                OmniObservationWindowSample renderWindowEnd = SampleRenderWindow(spec);
                if (OmniObservationPreconditions.ShouldWaitForRender(
                        s_RenderWindowBegin,
                        renderWindowEnd,
                        EditorApplication.timeSinceStartup,
                        ref s_RenderWaitDeadline))
                {
                    s_SceneView.Repaint();
                    return;
                }

                OmniObservationOutcome renderWindow = RecordRenderWindow(
                    spec.Id,
                    s_RenderWindowBegin,
                    renderWindowEnd,
                    spec.Path == DisplayPath.Brg,
                    out string renderWindowDetail);
                if (renderWindow == OmniObservationOutcome.Failed)
                {
                    Finish(
                        false,
                        "The Scene View rendered capture " + spec.Id +
                        " but BRG did not cull it: " + renderWindowDetail);
                    return;
                }
                if (renderWindow != OmniObservationOutcome.Passed)
                {
                    Finish(
                        false,
                        "The Scene View did not render the configured state before capture " +
                        spec.Id + " within " +
                        OmniObservationPreconditions.RenderStartWaitSeconds.ToString(CultureInfo.InvariantCulture) +
                        "s after settling: " + renderWindowDetail);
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
            // 観測を閉じた後の例外（完了の呼び出しの例外など）は、握りつぶさずに Editor の更新へ伝えます。
            catch (Exception exception) when (s_Running)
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
#if !UNITY_6000_7_OR_NEWER
                        .Append(",occlusion=").Append(camera.useOcclusionCulling)
#endif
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

        // ブリッジの完了 callback は Tick の try の外（PumpPendingResponse）から呼ばれます。観測の途中の例外は必ず Finish
        // で観測を閉じます（閉じないと同じ撮影を撮り直し続け、期限も応答のたびに延びます）。観測を閉じた後の例外
        // （完了の呼び出しの例外など）は、握りつぶさずに呼び出し元へ伝えます。
        private static void OnCaptureCompleted(
            CaptureSpec spec, bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            try
            {
                OnCaptureCompletedCore(spec, succeeded, message);
            }
            catch (Exception exception) when (s_Running)
            {
                Finish(false, "Boundary GPU capture completion failed for " + spec.Id + ": " + exception);
            }
        }

        private static void OnCaptureCompletedCore(
            CaptureSpec spec, bool succeeded, string message)
        {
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
                    spec.Occluders = RecordCaptureOccluders();
                    CaptureSpec baselineSpec = GetCapture(spec.Path + ".Alignment.baseline");
                    ImageData baselineImage = LoadImage(baselineSpec);
                    ImageData actualImage = LoadImage(spec);
                    bool sameSize = baselineImage.Width == actualImage.Width &&
                        baselineImage.Height == actualImage.Height;
                    FinishAlignmentCaptureMismatch(
                        spec.Id,
                        changedRatio,
                        spec.ExternalCaptureRetryCount,
                        sameSize ? BuildDifferenceMask(baselineImage, actualImage) : null,
                        actualImage.Width,
                        actualImage.Height,
                        baselineSpec.Occluders,
                        spec.Occluders);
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
            spec.Occluders = RecordCaptureOccluders();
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
                        int measured = MeasureAlignmentFace(
                            path + " face " + face,
                            faceMask,
                            edgeMask,
                            baseline.Width,
                            baseline.Height,
                            CollectCaptureOccluders(
                                GetCapture(path + ".Alignment.baseline"),
                                GetCapture(path + ".Alignment.edges"),
                                GetCapture(path + ".Alignment.face-" + face)),
                            (maximum, pixels) =>
                                path + " boundary face " + face +
                                " does not coincide with its edge within " +
                                MaximumFaceEdgeDistancePixels + "px: measured=" + maximum +
                                ", boundaryPixels=" + pixels +
                                ", floatingWindowsOverSceneView=" +
                                DescribeFloatingWindowsOverSceneView() +
                                ", edgesRuntime={" +
                                GetCapture(path + ".Alignment.edges").RuntimeDiagnostic +
                                "}, faceRuntime={" + GetCapture(
                                    path + ".Alignment.face-" + face).RuntimeDiagnostic + "}.",
                            out int boundaryPixels);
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
                    CaptureSpec faceColourSpec = GetCapture(pathName + ".Composition.face-colour");
                    // 撮影の大きさ・行列・画素の位置の照合は画像の遮蔽で説明できないので、測定の外で先に行います。
                    bool measuresStability = string.Equals(
                        scenarioId,
                        "Unity.InsideBehind",
                        StringComparison.Ordinal);
                    CaptureSpec repeatSpec = null;
                    ImageData repeat = null;
                    if (measuresStability)
                    {
                        repeatSpec = GetCapture(scenarioId + ".baseline-repeat");
                        repeat = LoadImage(repeatSpec);
                        ValidateSameSize(baseline, repeat, scenarioId + " baseline repeat");
                        AssertSameCameraMatrices(baselineSpec, repeatSpec);
                        Vector2Int repeatPixel = ResolveCaptureTexturePixel(repeatSpec, repeat);
                        AssertSameCapturePixel(baselineSpec, baselinePixel, repeatSpec, repeatPixel);
                    }

                    // この scenario の画素の測定です。合格すれば、ここで記録した遮蔽は後の測定の不合格の理由にしません。
                    CaptureSpec repeatRegionSpec = CaptureById.TryGetValue(
                        scenarioId + ".baseline-repeat", out CaptureSpec repeatCapture)
                        ? repeatCapture
                        : null;
                    int scenarioError = Measure(
                        () =>
                        {
                            RecordMeasuredRegionOcclusion(
                                scenarioId,
                                ResolveCompositionSampleRegion(baselineSpec),
                                baselineSpec,
                                faceSpec,
                                repeatRegionSpec);
                            RecordMeasuredRegionOcclusion(
                                scenarioId + " face colour",
                                ResolveCompositionSampleRegion(faceColourSpec),
                                faceColourSpec);
                        },
                        () =>
                        {
                            if (measuresStability)
                            {
                                int stabilityError = MeasureMaximumDifferenceAround(
                                    baseline, repeat, baselinePixel);
                                if (stabilityError > CompositionTolerance)
                                {
                                    throw new InvalidOperationException(
                                        scenarioId + " baseline changed by " + stabilityError +
                                        "/255 before the boundary face was enabled.");
                                }
                            }

                            return AnalyzeComposition(
                                scenarioId,
                                baselineSpec.TargetName,
                                baselineSpec.ExpectBlend,
                                baseline,
                                composed,
                                baselinePixel,
                                SampleCaptureTargetColour(faceColour, faceColourSpec));
                        });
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

        /// <summary>
        /// 撮り直しを尽くしても alignment の撮影が baseline と大きく違った終了です。変化の割合だけでは、画像の遮蔽と
        /// 製品の描画（面が画面を覆う、視点が跳ぶなど）を区別できません。変化が浮いたウィンドウで説明できる場合
        /// （<see cref="EvaluateAlignmentMismatchOcclusion"/>）と、観測窓が前面の喪失や拒否を記録した場合だけ観測が
        /// Unavailable になり、遮蔽の証拠が無ければ製品の不合格（Failed）です。
        /// </summary>
        /// <param name="changedMask">baseline と比べて変化した画素（テクスチャの下が原点）です。画像の大きさが違えば null です。</param>
        /// <param name="baselineOccluders">baseline の撮影の直後に記録した浮いたウィンドウ（PNG の左上が原点）です。</param>
        /// <param name="actualOccluders">この撮影の直後に記録した浮いたウィンドウ（PNG の左上が原点）です。</param>
        internal static void FinishAlignmentCaptureMismatch(
            string captureId,
            double changedRatio,
            int retries,
            bool[] changedMask,
            int width,
            int height,
            IReadOnlyList<OmniScreenOccluder> baselineOccluders,
            IReadOnlyList<OmniScreenOccluder> actualOccluders)
        {
            OmniObservationReport occlusion = EvaluateAlignmentMismatchOcclusion(
                captureId + " changed pixels",
                changedMask,
                width,
                height,
                baselineOccluders,
                actualOccluders,
                MaximumAlignmentGeometryChangedRatio);
            if (!occlusion.IsPassed)
            {
                s_RecordedPreconditions.Add(occlusion);
            }

            RectInt changedRegion = ResolveChangedRegion(changedMask, width, height);
            Finish(
                false,
                $"Boundary alignment capture {captureId} still differed from its baseline after " +
                $"{retries} retries: changedRatio={changedRatio:R}, changedRegion=" +
                $"({changedRegion.x},{changedRegion.y},{changedRegion.width}x{changedRegion.height}), " +
                $"floatingWindowsOverSceneView={DescribeFloatingWindowsOverSceneView()}. " +
                "Without occlusion evidence this is a product failure.");
        }

        /// <summary>
        /// 撮り直しても baseline と大きく違う alignment の撮影について、変化が浮いたウィンドウで説明できるかを判定します。
        /// 説明できるのは、変化した画素がウィンドウ（baseline に無くこの撮影だけに写ったもの、または baseline と両方に
        /// 写るもの）の矩形の中にあり、かつ全ウィンドウの矩形の外だけで数えた変化の割合（外の画素数に対する割合）が
        /// <paramref name="maximumChangedRatio"/> 以下で、矩形の外の変化だけでは不一致にならない場合だけです。
        /// この撮影だけに写った新しいウィンドウがあっても、矩形の外に変化が広がっていれば理由にしません。
        /// 矩形の外にも変化が広がる不合格（面が画面を覆う、視点が跳ぶなど）は、ウィンドウの有無によらず説明できない
        /// ので、Passed（前提は崩れていない）を返し、計測の不合格がそのまま残ります。報告の補足は、変化が新しい
        /// ウィンドウの中にあればそのウィンドウを、無ければ全ウィンドウを挙げます。
        /// </summary>
        /// <param name="label">報告の補足の頭に付ける名前です。</param>
        /// <param name="changedMask">変化した画素（テクスチャの下が原点）です。null や大きさの違いは証拠無しです。</param>
        /// <param name="baselineOccluders">baseline の撮影の時点の浮いたウィンドウ（PNG の左上が原点）です。</param>
        /// <param name="actualOccluders">この撮影の時点の浮いたウィンドウ（PNG の左上が原点）です。</param>
        /// <param name="maximumChangedRatio">不一致と判定する変化の割合の閾値です。</param>
        internal static OmniObservationReport EvaluateAlignmentMismatchOcclusion(
            string label,
            bool[] changedMask,
            int width,
            int height,
            IReadOnlyList<OmniScreenOccluder> baselineOccluders,
            IReadOnlyList<OmniScreenOccluder> actualOccluders,
            double maximumChangedRatio)
        {
            var allOccluders = new List<OmniScreenOccluder>();
            var newOccluders = new List<OmniScreenOccluder>();
            if (baselineOccluders != null)
            {
                allOccluders.AddRange(baselineOccluders);
            }
            if (actualOccluders != null)
            {
                foreach (OmniScreenOccluder occluder in actualOccluders)
                {
                    allOccluders.Add(occluder);
                    if (!ContainsSameOccluder(baselineOccluders, occluder))
                    {
                        newOccluders.Add(occluder);
                    }
                }
            }

            if (changedMask == null || width <= 0 || height <= 0 ||
                changedMask.Length != width * height || allOccluders.Count == 0)
            {
                return OmniObservationReport.Create(
                    ObserverName, OmniObservationOutcome.Passed, null, string.Empty);
            }

            long changedInsideNew = 0;
            long changedInsideAny = 0;
            long changedOutside = 0;
            long outsidePixels = 0;
            for (int y = 0; y < height; y++)
            {
                int topY = height - 1 - y;
                for (int x = 0; x < width; x++)
                {
                    bool insideAny = ContainsPixel(allOccluders, x, topY);
                    bool changed = changedMask[(y * width) + x];
                    if (!insideAny)
                    {
                        outsidePixels++;
                        if (changed)
                        {
                            changedOutside++;
                        }
                        continue;
                    }
                    if (!changed)
                    {
                        continue;
                    }

                    changedInsideAny++;
                    if (ContainsPixel(newOccluders, x, topY))
                    {
                        changedInsideNew++;
                    }
                }
            }

            // 新しいウィンドウがあっても、矩形の外に不一致の大きさの変化が広がっていれば、その変化はウィンドウでは
            // 説明できません（面が画面を覆うなどの製品の不合格と、新しいウィンドウが同時に起きた場合）。
            double outsideRatio = outsidePixels > 0 ? changedOutside / (double)outsidePixels : 0.0;
            bool windowsExplain = changedInsideAny > 0 && outsideRatio <= maximumChangedRatio;
            bool newWindowExplains = windowsExplain && changedInsideNew > 0;
            if (!windowsExplain)
            {
                return OmniObservationReport.Create(
                    ObserverName, OmniObservationOutcome.Passed, null, string.Empty);
            }

            var names = new List<string>();
            foreach (OmniScreenOccluder occluder in newWindowExplains ? newOccluders : allOccluders)
            {
                names.Add(
                    (occluder.name ?? "<unnamed>") +
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "({0},{1},{2}x{3})",
                        occluder.rect.x,
                        occluder.rect.y,
                        occluder.rect.width,
                        occluder.rect.height));
            }

            return OmniObservationReport.Create(
                ObserverName,
                OmniObservationOutcome.Unavailable,
                new[] { OmniObservationReason.OccludedByFloatingWindow },
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: {1}, changedInsideNewWindows={2}, changedInsideWindows={3}, " +
                    "changedOutsideWindows={4}/{5} ({6:R}), occluders={7}",
                    label,
                    newWindowExplains ? "a window appeared only in this capture" : "the windows explain the change",
                    changedInsideNew,
                    changedInsideAny,
                    changedOutside,
                    outsidePixels,
                    outsideRatio,
                    string.Join(";", names)));
        }

        private static bool ContainsSameOccluder(
            IReadOnlyList<OmniScreenOccluder> occluders, OmniScreenOccluder candidate)
        {
            if (occluders == null)
            {
                return false;
            }

            foreach (OmniScreenOccluder occluder in occluders)
            {
                if (string.Equals(occluder.name, candidate.name, StringComparison.Ordinal) &&
                    occluder.rect.Equals(candidate.rect))
                {
                    return true;
                }
            }

            return false;
        }

        // PNG の左上を原点とする画素 (x, topY) が、いずれかの矩形の中にあれば true です。
        private static bool ContainsPixel(List<OmniScreenOccluder> occluders, int x, int topY)
        {
            foreach (OmniScreenOccluder occluder in occluders)
            {
                RectInt rect = occluder.rect;
                if (x >= rect.x && x < rect.x + rect.width && topY >= rect.y && topY < rect.y + rect.height)
                {
                    return true;
                }
            }

            return false;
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

        private static void AbortForReload()
        {
            // 打ち切りは製品の不合格の証拠ではないので、Finish の前提で Unavailable にします。
            if (s_Running)
            {
                s_InterruptedByAssemblyReload = true;
            }
            Finish(false, "Boundary GPU verification was interrupted by assembly reload.");
        }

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
            // Overlay の折りたたみを戻す前に、遮蔽と前面の前提を読みます。評価が例外になっても、購読の解除・
            // 復元・完了の呼び出しは必ず行います（評価できなかった観測は Failed です）。
            OmniObservationReport observationPreconditions = null;
            string preconditionFailure = null;
            try
            {
                observationPreconditions = EvaluateObservationPreconditions(succeeded);
            }
            catch (Exception exception)
            {
                preconditionFailure = exception.ToString();
            }
            finally
            {
                s_ObservationWindow?.Close();
                s_ObservationWindow = null;
                s_RenderCounter?.Close();
                s_RenderCounter = null;
                s_Sampler = OmniObservationSampler.Live;
                s_InterruptedByAssemblyReload = false;
                s_RecordedPreconditions.Clear();
                s_MeasurementOcclusions.Clear();
                s_PassedMeasurementOcclusions.Clear();
            }

            EditorApplication.update -= Tick;
            SceneView.beforeSceneGui -= OnBeforeSceneGuiDiagnostic;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRenderingDiagnostic;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniSceneViewCapture.CancelWithoutCallback();
            OmniExternalInputBridge.CancelWithoutCallback();
            string restoreFailure = null;
            try
            {
                if (s_HasRestoreState)
                {
                    RestoreSavedState();
                }
            }
            catch (Exception restoreException)
            {
                restoreFailure = restoreException.ToString();
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                ClearState();
            }

            // 復元の失敗と前提を評価できなかった終了は、前提が崩れていても Failed です。
            OmniObservationReport observation = OmniObservationPreconditions.Conclude(
                ObserverName, observationPreconditions, preconditionFailure, succeeded, restoreFailure);
            if (preconditionFailure != null)
            {
                message += " Observation preconditions could not be evaluated: " + preconditionFailure;
            }
            if (observation.Outcome == OmniObservationOutcome.Unavailable)
            {
                message += " Observation unavailable: " + observation.detail;
            }
            // 失敗の診断値を最低1行、必ずConsole/Editor.logへ出す。Unavailable は製品の不合格の証拠ではないので、
            // 新しいエラーの確認で製品の失敗と読まれないよう警告で出す。
            if (observation.Outcome == OmniObservationOutcome.Failed)
            {
                Debug.LogError("[InteractionStageBoundaryGpu] " + message);
            }
            else if (observation.Outcome == OmniObservationOutcome.Unavailable)
            {
                Debug.LogWarning("[InteractionStageBoundaryGpu] " + message);
            }

            completion?.Invoke(observation.IsPassed, observation.PrependMarker(message));
        }

        private static void RestoreSavedState()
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
            s_HasRestoreState = false;
            s_Deadline = 0.0;
            s_RenderWaitDeadline = 0.0;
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
