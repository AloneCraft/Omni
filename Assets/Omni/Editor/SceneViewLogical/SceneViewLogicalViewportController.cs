using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// Scene Viewごとの仮想論理ピボットを管理します。
    /// <para>
    /// CameraCombinationVerificationでHierarchyから遠方のLogicalTransformを選択しても、
    /// グローバルFloat Origin・ゲームカメラ・選択状態を変更せずに、同じScene Viewだけを
    /// 論理位置へフォーカスさせるためのEditor専用コントローラーです。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class SceneViewLogicalViewportController
    {
        private sealed class ViewportState
        {
            internal LogicalPosition3 LogicalPivot;
            internal Vector3 LastUnityPivot;
            internal Quaternion Rotation;
            internal float Distance;
            internal bool Initialized;
            internal bool PrecisionGuaranteed;
            internal bool FloatFallbackActive;
            internal GameObject LastFramedTarget;
            internal bool NearFrameApplied;
        }

        private static readonly Dictionary<EntityId, ViewportState> States = new();
        // Unity 6.5では選択アウトライン設定が AnnotationUtility の内部・共有設定です。
        // 公開APIが無いため、存在を確認した場合だけ反射で退避・復元します。
        private static readonly PropertyInfo SelectionOutlineProperty = typeof(SceneView).Assembly
            .GetType("UnityEditor.AnnotationUtility")
            ?.GetProperty("showSelectionOutline", BindingFlags.Static | BindingFlags.NonPublic);
        private static bool s_HierarchyFocusPending;
        private static bool s_SelectionOutlineVisible;
        private static bool s_SelectionOutlineCaptured;
        private static bool s_DefaultTransformToolsHidden;
        private static bool s_DefaultTransformToolsHiddenCaptured;
        private static readonly Dictionary<Camera, float> s_OriginalFarClipPlane = new();
        // RadialGlobalRenderSystem.MaxFarClipPlaneと同じ考え方の安全上限。
        private const float MaxSelectionFarClip = 1_000_000f;
        private const float SelectionFarClipMargin = 1.05f;

        static SceneViewLogicalViewportController()
        {
            SceneView.duringSceneGui += OnSceneGui;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemGui;
            Selection.selectionChanged += RefreshRadialSelectionGuards;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting += Dispose;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>
        /// 描画中のCameraに対応する仮想論理視点を取得します。
        /// </summary>
        internal static SceneViewLogicalRenderContext ResolveRenderContext(Camera camera)
        {
            if (!TryFindSceneView(camera, out SceneView sceneView) ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return SceneViewLogicalRenderContext.None;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            // 標準Scene Viewは保存済みTransformスナップショットをそのまま表示します。
            // 仮想論理ピボットはRadial表示（および比較表示）のカメラ単位データだけです。
            if (viewState == null ||
                (!viewState.ComparisonMode &&
                 viewState.SceneViewMode != SceneViewWarpMode.Radial) ||
                !RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport())
            {
                return SceneViewLogicalRenderContext.None;
            }

            return new SceneViewLogicalRenderContext(
                state.LogicalPivot, sceneView.pivot, viewState.ComparisonMode);
        }

        /// <summary>
        /// 選択中の最初の対象へ、論理Transform原点を優先してフォーカスします。
        /// </summary>
        internal static bool FocusSelection(SceneView sceneView)
        {
            if (sceneView == null || Selection.activeGameObject == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            GameObject selected = Selection.activeGameObject;
            if (selected.TryGetComponent(out LogicalTransform logicalTransform) &&
                logicalTransform.TryGetWorldLogicalExact(
                    out LogicalPosition3 logicalPosition,
                    out LogicalQuaternion _, out LogicalScalar scale))
            {
                state.LogicalPivot = logicalPosition;
                state.PrecisionGuaranteed = true;
                state.FloatFallbackActive = false;

                // Scene Viewの標準FrameSelectedはfloatのRenderer.boundsを使います。
                // 遠方のLogicalTransformではここで再び位置を粗くしないよう、物理ピボットは
                // 安全な原点へ置き、描画は仮想論理ピボットからの相対座標で行います。
                if (UsesVirtualViewport(sceneView))
                {
                    sceneView.pivot = Vector3.zero;
                    state.LastUnityPivot = Vector3.zero;
                    FrameLogicalTransform(sceneView, state, selected, (float)scale.ToDouble());
                }
                else
                {
                    sceneView.pivot = selected.transform.position;
                    state.LastUnityPivot = sceneView.pivot;
                }

                // OriginFocusや描画更新で選択が一時的に外れても、Hierarchyダブルクリックの
                // 対象を維持します。Scene Viewフォーカスは選択解除を伴わない契約です。
                Selection.activeGameObject = selected;
                sceneView.Repaint();
                return true;
            }

            // LogicalTransformを持たない対象も、FrameSelectedの結果を次フレームへ
            // 受け渡せるようにBounds中心を論理ピボットへ取り込みます。仮想Scene Viewは
            // 物理pivotを安全な原点へ戻すため、Unity標準FrameSelectedだけでは次の描画で
            // 論理視点が更新されず、原点へ戻ってしまいます。
            state.PrecisionGuaranteed = false;
            state.FloatFallbackActive = false;
            if (TryResolveFloatFocus(selected, out Vector3 focusUnity, out Bounds bounds, out bool hasBounds) &&
                TryCreatePosition(LogicalFloatOrigin.UnityToLogical(
                    new double3(focusUnity.x, focusUnity.y, focusUnity.z)),
                    out LogicalPosition3 floatLogicalPosition))
            {
                state.LogicalPivot = floatLogicalPosition;
                state.FloatFallbackActive = true;

                // Boundsの大きさに合わせてcameraDistanceを更新します。Rendererがない場合は
                // Unity標準の選択フレームへ委譲し、距離計算だけをUnityに任せます。
                bool framed = hasBounds ? FrameBounds(sceneView, bounds) : sceneView.FrameSelected();
                if (UsesVirtualViewport(sceneView))
                {
                    sceneView.pivot = Vector3.zero;
                    state.LastUnityPivot = Vector3.zero;
                }
                else
                {
                    sceneView.pivot = focusUnity;
                    state.LastUnityPivot = focusUnity;
                }

                Selection.activeGameObject = selected;
                sceneView.Repaint();
                return framed || IsFinite(focusUnity);
            }

            // 座標がNaN/Infinityまたは論理表現範囲外の場合だけ、Unity標準へ戻します。
            return sceneView.FrameSelected();
        }

        /// <summary>指定Scene Viewの精度保証状態を返します。</summary>
        internal static bool IsPrecisionGuaranteed(SceneView sceneView) =>
            TryGetState(sceneView, out ViewportState state) && state.PrecisionGuaranteed;
        /// <summary>
        /// Scene Viewの論理／比較表示中にOrigin Focusを局所Originへ切り替えます。
        /// Radial Scene ViewではHierarchyフォーカス時のグローバルリベースが視点移動を
        /// 相殺するため、比較モードでなくても隔離します。
        /// </summary>
        internal static void SynchronizeComparisonOrigins(bool isolateOrigins)
        {
            if (!isolateOrigins)
            {
                ComparisonLocalOriginRegistry.DeactivateAll();
                return;
            }

            OriginFocus[] focuses = UnityEngine.Object.FindObjectsByType<OriginFocus>(
                FindObjectsInactive.Exclude);
            for (int i = 0; i < focuses.Length; i++)
            {
                ComparisonLocalOriginRegistry.Activate(focuses[i]);
            }
        }

        /// <summary>
        /// 「基準カメラに視点を合わせる」がONの間、Scene Viewの視点を基準カメラへ一致させます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// この処理は以前 <c>OmniSceneViewCameraSyncDriver</c> という別の
        /// <see cref="SceneView.duringSceneGui"/> 購読者が持っていましたが、そちらが
        /// <c>sceneView.pivot</c> へカメラ位置を書く一方で、このクラスが同じフレームに
        /// <c>sceneView.pivot = Vector3.zero</c> で打ち消しており、しかも静的初期化順に
        /// 依存して呼び出し順が不定でした。ピボットの書き手をこのクラス1つへ集約するため、
        /// ロジックをここへ取り込んでいます。
        /// </para>
        /// <para>
        /// 仮想ビューポート中は物理ピボットを原点に据え置いたまま、固定小数点の
        /// <c>LogicalPivot</c> 側へ視点を書きます。物理ピボットを動かすと1e14m級の座標で
        /// float精度が崩れるため、仮想ビューポートの前提そのものを壊してしまいます。
        /// </para>
        /// <para>
        /// <c>LogicalPivot</c> は視点ではなく注視点です
        /// (<see cref="ScaleSpace.Render.SceneViewLogicalRenderContext.TryGetLogicalCameraPosition"/>が
        /// <c>LogicalPivot + (カメラ位置 - 物理ピボット)</c> を返すため)。したがって視点を
        /// 基準カメラへ一致させるには <c>cameraDistance</c> 分だけ前方へ押し戻す必要があります。
        /// </para>
        /// </remarks>
        /// <returns>同期を実行した場合はtrue。呼び出し側はこのフレームのパン差分積算を飛ばします。</returns>
        private static bool TrySyncViewToWarpCamera(
            SceneView sceneView, OmniViewState viewState, ViewportState state, bool useVirtualViewport)
        {
            if (viewState == null || !viewState.SyncViewToCamera)
            {
                return false;
            }

            Camera warpCamera = LogicalWarpCameraSelection.Resolve(viewState);
            if (warpCamera == null)
            {
                return false;
            }

            Transform cameraTransform = warpCamera.transform;
            sceneView.rotation = cameraTransform.rotation;

            // cameraDistanceは画角から導出されるため、ピボット計算より先に画角を合わせます。
            SyncFieldOfView(sceneView, warpCamera);

            Vector3 offset = SceneViewCameraSyncMath.ComputePivotOffset(
                sceneView.rotation, sceneView.cameraDistance);

            if (useVirtualViewport)
            {
                if (TryResolveLogicalPivot(warpCamera, offset, out LogicalPosition3 logicalPivot))
                {
                    state.LogicalPivot = logicalPivot;
                    state.PrecisionGuaranteed = warpCamera.GetComponent<LogicalTransform>() != null;
                    state.FloatFallbackActive = !state.PrecisionGuaranteed;
                }

                sceneView.pivot = Vector3.zero;
                state.LastUnityPivot = Vector3.zero;
            }
            else
            {
                Vector3 pivot = cameraTransform.position + offset;
                sceneView.pivot = pivot;
                state.LastUnityPivot = pivot;
            }

            sceneView.Repaint();
            return true;
        }

        /// <summary>基準カメラのワールド位置を論理座標へ直し、注視点までのオフセットを加えます。</summary>
        private static bool TryResolveLogicalPivot(
            Camera warpCamera, Vector3 pivotOffset, out LogicalPosition3 logicalPivot)
        {
            logicalPivot = LogicalPosition3.Zero;

            // LogicalTransformを持つカメラは固定小数点の値が正本です。floatのTransformを
            // 経由すると、遠方でここだけ精度を落としてしまいます。
            if (warpCamera.TryGetComponent(out LogicalTransform logicalTransform) &&
                logicalTransform.TryGetWorldLogicalExact(
                    out LogicalPosition3 exact, out LogicalQuaternion _, out LogicalScalar _))
            {
                return TryAddUnityDelta(exact, pivotOffset, out logicalPivot);
            }

            Vector3 position = warpCamera.transform.position;
            if (!TryCreatePosition(
                    LogicalFloatOrigin.UnityToLogical(new double3(position.x, position.y, position.z)),
                    out LogicalPosition3 fromFloat))
            {
                return false;
            }

            return TryAddUnityDelta(fromFloat, pivotOffset, out logicalPivot);
        }

        /// <summary>
        /// Scene Viewの垂直画角を基準カメラへ合わせます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>sceneView.camera.fieldOfView</c> へ直接書いてもScene Viewが毎フレーム
        /// <c>cameraSettings</c> から再適用するため保持されません。永続する書き込み先は
        /// <c>cameraSettings.fieldOfView</c> だけです。
        /// </para>
        /// <para>
        /// ただしScene Viewは設定値へアスペクト比補正を挟むため、書いた値がそのまま
        /// カメラの画角になりません。補正はtan空間の一様倍率として振る舞うので、
        /// <see cref="SceneViewCameraSyncMath.TrySolveAspectNeutralFov"/>が現在値1点から
        /// 逆算します。Unityの内部定数へ依存しないための実測方式です。
        /// </para>
        /// <para>
        /// 基準カメラのビューポート矩形(分割画面)とScene Viewウィンドウはアスペクト比が
        /// 異なるため、水平方向の見え方まで一致させることは原理的にできません。
        /// </para>
        /// </remarks>
        private static void SyncFieldOfView(SceneView sceneView, Camera warpCamera)
        {
            if (sceneView.camera == null || sceneView.orthographic ||
                !SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(warpCamera, out float desired))
            {
                return;
            }

            if (!SceneViewCameraSyncMath.TrySolveAspectNeutralFov(
                    desired,
                    sceneView.camera.fieldOfView,
                    sceneView.cameraSettings.fieldOfView,
                    out float setting))
            {
                return;
            }

            // 毎フレームの微小な書き戻しでScene Viewが震えないよう、無視できる差は書きません。
            if (Mathf.Abs(sceneView.cameraSettings.fieldOfView - setting) < FieldOfViewEpsilon)
            {
                return;
            }

            sceneView.cameraSettings.fieldOfView = setting;
        }

        /// <summary>画角の書き戻しを止める閾値(度)です。</summary>
        private const float FieldOfViewEpsilon = 0.01f;

        /// <summary>
        /// Scene Viewの回転から、水平方向の向き（Yaw）だけを残してピッチ・ロールを取り除きます。
        /// </summary>
        /// <remarks>
        /// Yawとロールを分けて抽出するのは一意ではないため、「傾きの無い水平な姿勢に戻す」という
        /// 明確な目標を優先し、ロールも一緒にゼロへ戻します。
        /// </remarks>
        private static void ResetPitchAndRoll(SceneView sceneView)
        {
            float yaw = sceneView.rotation.eulerAngles.y;
            sceneView.rotation = Quaternion.Euler(0f, yaw, 0f);
            sceneView.Repaint();
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);

            // 同期トグルを外した直後は、貼り付いていた傾きが残らないよう1回だけ水平へ戻します。
            if (viewState != null && viewState.PendingLevelReset)
            {
                viewState.PendingLevelReset = false;
                ResetPitchAndRoll(sceneView);
            }

            RefreshRadialSelectionGuards();
            UpdateSelectionFarClip(sceneView);
            // 仮想Scene View中は、通常／Radialを問わずグローバルOriginを動かさない。
            // OriginFocusがグローバルリベースすると、論理ピボットと表示対象の基準が
            // ずれてScene Viewの高精度相対化を相殺してしまうためです。
            SynchronizeComparisonOrigins(UsesVirtualViewport(viewState));

            Event current = Event.current;
            if (current != null && current.type == EventType.KeyDown && current.keyCode == KeyCode.F)
            {
                if (FocusSelection(sceneView))
                {
                    current.Use();
                    return;
                }
            }

            bool useVirtualViewport = UsesVirtualViewport(viewState);

            // 基準カメラ同期は「ユーザー操作ではない視点の移動」です。先に処理して、
            // 下のパン・オービット差分の積み上げからは除外します。
            bool synced = TrySyncViewToWarpCamera(sceneView, viewState, state, useVirtualViewport);

            if (!synced)
            {
                // Unityのパン・オービット・フライ操作で発生したfloat差分だけを固定小数点の
                // 論理ピボットへ積み上げます。Scene Viewの既存ナビゲーション感を保ったまま、
                // 次の高精度描画経路が参照する位置正本を失わないための入口です。
                Vector3 currentPivot = sceneView.pivot;
                Vector3 delta = currentPivot - state.LastUnityPivot;
                if (delta != Vector3.zero &&
                    TryAddUnityDelta(state.LogicalPivot, delta, out LogicalPosition3 moved))
                {
                    state.LogicalPivot = moved;
                }

                if (useVirtualViewport)
                {
                    // UnityのScene Viewカメラは常に安全なローカル原点へ戻す。次の頂点処理は
                    // LogicalPivotからの相対座標を描くため、ここでグローバルTransformを動かさない。
                    sceneView.pivot = Vector3.zero;
                    state.LastUnityPivot = Vector3.zero;
                }
                else
                {
                    state.LastUnityPivot = currentPivot;
                }
            }

            state.Rotation = sceneView.rotation;
            state.Distance = sceneView.cameraDistance;

            if (current != null && current.type == EventType.Repaint && state.FloatFallbackActive)
            {
                DrawPrecisionFallbackStatus();
            }
        }

        /// <summary>
        /// Radial表示で巨大な論理オブジェクトが Unity 標準 Move Tool に渡らないようにします。
        /// </summary>
        /// <remarks>
        /// 標準の TransformManipulator は float の投影値を前提にするため、巨大Sphereでは
        /// NaN の localPosition を書き込もうとします。対数側の操作は
        /// LogicalLinearReferenceMeshRenderer の専用ギズモが引き受けるので、ここでは既定
        /// ツールだけを隠します。選択自体は変更しないため Hierarchy と Inspector は維持されます。
        /// </remarks>
        private static void RefreshRadialSelectionGuards()
        {
            SceneView activeSceneView = SceneView.lastActiveSceneView;
            bool suppressDefaultTransformTools = false;
            bool suppressSelectionOutline = false;

            foreach (SceneView candidate in SceneView.sceneViews)
            {
                if (candidate == null)
                {
                    continue;
                }

                OmniViewState candidateState = OmniViewStateRegistry.GetOrCreate(candidate);
                bool isRadial = IsRadialSceneView(candidate, candidateState);
                suppressSelectionOutline |= isRadial;
                if (candidate == activeSceneView)
                {
                    suppressDefaultTransformTools = ShouldSuppressStandardTransformTools(
                        candidateState.SceneViewMode, Selection.gameObjects);
                }
            }

            SetSelectionOutlineSuppressed(suppressSelectionOutline);
            SetDefaultTransformToolsSuppressed(suppressDefaultTransformTools);
        }

        /// <summary>Radial表示で選択されたLogicalTransformだけは既定Transformツールから除外します。</summary>
        internal static bool ShouldSuppressStandardTransformTools(
            SceneViewWarpMode sceneViewMode, GameObject[] selectedObjects)
        {
            if (selectedObjects == null)
            {
                return false;
            }

            for (int i = 0; i < selectedObjects.Length; i++)
            {
                GameObject selected = selectedObjects[i];
                if (selected != null &&
                    ((sceneViewMode == SceneViewWarpMode.Radial &&
                      selected.GetComponentInParent<LogicalTransform>(true) != null) ||
                     OmniEditorSpatialBoundary.ShouldLockGizmo(selected, sceneViewMode)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsRadialSceneView(SceneView sceneView, OmniViewState viewState)
        {
            return sceneView != null && sceneView.camera != null && !sceneView.camera.orthographic &&
                viewState != null && viewState.SceneViewMode == SceneViewWarpMode.Radial &&
                RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport();
        }

        private static void SetSelectionOutlineSuppressed(bool suppress)
        {
            if (SelectionOutlineProperty == null)
            {
                return;
            }

            if (suppress)
            {
                if (!s_SelectionOutlineCaptured)
                {
                    s_SelectionOutlineVisible = (bool)SelectionOutlineProperty.GetValue(null);
                    s_SelectionOutlineCaptured = true;
                }

                SelectionOutlineProperty.SetValue(null, false);
                return;
            }

            RestoreSelectionOutline();
        }

        private static void RestoreSelectionOutline()
        {
            if (!s_SelectionOutlineCaptured || SelectionOutlineProperty == null)
            {
                return;
            }

            SelectionOutlineProperty.SetValue(null, s_SelectionOutlineVisible);
            s_SelectionOutlineCaptured = false;
        }

        private static void SetDefaultTransformToolsSuppressed(bool suppress)
        {
            if (suppress)
            {
                if (!s_DefaultTransformToolsHiddenCaptured)
                {
                    s_DefaultTransformToolsHidden = Tools.hidden;
                    s_DefaultTransformToolsHiddenCaptured = true;
                }

                Tools.hidden = true;
                return;
            }

            RestoreDefaultTransformTools();
        }

        private static void RestoreRadialSelectionGuards()
        {
            RestoreSelectionOutline();
            RestoreDefaultTransformTools();
            RestoreAllSelectionFarClip();
        }

        /// <summary>
        /// 選択中オブジェクトの実距離がカメラのfar clip planeを超えても、Unity標準の
        /// 選択アウトライン（オレンジ輪郭線）が消えないよう、実距離を包む分だけ
        /// <see cref="Camera.farClipPlane"/>自体（シリアライズされる本来の値）を拡張します。
        /// </summary>
        /// <remarks>
        /// <see cref="ScaleSpace.Render.RadialGlobalRenderSystem"/>のカリング・投影行列上書きは
        /// 意図的に非シリアライズのランタイム専用プロパティ（cullingMatrix/projectionMatrix）
        /// だけを書き換えます。Unity標準の選択アウトラインはこのプロジェクトの描画経路の外側
        /// （Editor内部機構）で動くため、その上書きが届かず、本来のfarClipPlaneと実距離だけで
        /// 生死が決まります。標準・対数どちらのモードでもカメラを引くと選択物体が消えるのは
        /// これが原因で、モードを問わず同じ処理で対処します。
        /// </remarks>
        private static void UpdateSelectionFarClip(SceneView sceneView)
        {
            Camera camera = sceneView.camera;
            if (camera == null || camera.orthographic ||
                !TryComputeSelectionFarDistance(camera, out float neededFar))
            {
                RestoreSelectionFarClip(camera);
                return;
            }

            if (!s_OriginalFarClipPlane.TryGetValue(camera, out float originalFar))
            {
                originalFar = camera.farClipPlane;
                s_OriginalFarClipPlane[camera] = originalFar;
            }

            float newFar = Mathf.Max(originalFar, Mathf.Min(neededFar, MaxSelectionFarClip));
            if (newFar <= originalFar)
            {
                RestoreSelectionFarClip(camera);
                return;
            }

            if (!Mathf.Approximately(camera.farClipPlane, newFar))
            {
                camera.farClipPlane = newFar;
            }
        }

        private static void RestoreSelectionFarClip(Camera camera)
        {
            if (camera == null || !s_OriginalFarClipPlane.TryGetValue(camera, out float originalFar))
            {
                return;
            }

            if (!Mathf.Approximately(camera.farClipPlane, originalFar))
            {
                camera.farClipPlane = originalFar;
            }

            s_OriginalFarClipPlane.Remove(camera);
        }

        private static void RestoreAllSelectionFarClip()
        {
            if (s_OriginalFarClipPlane.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<Camera, float> entry in s_OriginalFarClipPlane)
            {
                if (entry.Key != null && !Mathf.Approximately(entry.Key.farClipPlane, entry.Value))
                {
                    entry.Key.farClipPlane = entry.Value;
                }
            }

            s_OriginalFarClipPlane.Clear();
        }

        /// <summary>選択中の各オブジェクトの実Rendererバウンズ（無ければTransform位置）から、
        /// カメラを覆うのに必要な実距離の最大値を求めます。</summary>
        private static bool TryComputeSelectionFarDistance(Camera camera, out float neededFar)
        {
            neededFar = 0f;
            GameObject[] selected = Selection.gameObjects;
            if (selected == null || selected.Length == 0)
            {
                return false;
            }

            Vector3 cameraPos = camera.transform.position;
            bool found = false;
            float maxDistance = 0f;
            for (int i = 0; i < selected.Length; i++)
            {
                GameObject go = selected[i];
                if (go == null)
                {
                    continue;
                }

                float distance = TryGetRendererBounds(go, out Bounds bounds)
                    ? Vector3.Distance(cameraPos, bounds.center) + bounds.extents.magnitude
                    : Vector3.Distance(cameraPos, go.transform.position);

                if (!float.IsFinite(distance))
                {
                    continue;
                }

                found = true;
                maxDistance = Mathf.Max(maxDistance, distance);
            }

            if (!found)
            {
                return false;
            }

            neededFar = maxDistance * SelectionFarClipMargin;
            return float.IsFinite(neededFar) && neededFar > 0f;
        }

        private static bool TryGetRendererBounds(GameObject go, out Bounds bounds)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
            bounds = default;
            bool has = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || !renderers[i].enabled)
                {
                    continue;
                }

                if (!has)
                {
                    bounds = renderers[i].bounds;
                    has = true;
                }
                else
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            return has;
        }

        private static void RestoreDefaultTransformTools()
        {
            if (!s_DefaultTransformToolsHiddenCaptured)
            {
                return;
            }

            Tools.hidden = s_DefaultTransformToolsHidden;
            s_DefaultTransformToolsHiddenCaptured = false;
        }

        private static void OnHierarchyItemGui(EntityId _, Rect __)
        {
            Event current = Event.current;
            if (current == null || current.type != EventType.MouseDown || current.clickCount != 2 ||
                s_HierarchyFocusPending)
            {
                return;
            }

            s_HierarchyFocusPending = true;
            EditorApplication.delayCall += () =>
            {
                s_HierarchyFocusPending = false;
                FocusSelection(SceneView.lastActiveSceneView);
            };
        }

        private static bool TryGetState(SceneView sceneView, out ViewportState state)
        {
            state = null;
            if (sceneView == null)
            {
                return false;
            }

            EntityId id = sceneView.GetEntityId();
            if (!States.TryGetValue(id, out state))
            {
                state = new ViewportState();
                States[id] = state;
            }

            if (!state.Initialized)
            {
                Vector3 unityPivot = sceneView.pivot;
                double3 logical = LogicalFloatOrigin.UnityToLogical(
                    new double3(unityPivot.x, unityPivot.y, unityPivot.z));
                if (!TryCreatePosition(logical, out state.LogicalPivot))
                {
                    state.LogicalPivot = LogicalPosition3.Zero;
                }

                state.LastUnityPivot = sceneView.pivot;
                state.Rotation = sceneView.rotation;
                state.Distance = sceneView.cameraDistance;
                state.Initialized = true;
            }

            return true;
        }

        private static bool UsesVirtualViewport(SceneView sceneView)
        {
            return sceneView != null &&
                UsesVirtualViewport(OmniViewStateRegistry.GetOrCreate(sceneView));
        }

        private static bool UsesVirtualViewport(OmniViewState viewState)
        {
            return viewState != null &&
                (viewState.ComparisonMode ||
                 viewState.SceneViewMode == SceneViewWarpMode.Radial) &&
                RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport();
        }

        /// <summary>
        /// 非Logical対象のフォーカス位置と描画Boundsを解決します。
        /// Renderer.boundsはワールドfloat座標のため高精度保証外ですが、1e11級の既存検証球を
        /// 原点へ戻さずScene View中央へ移動するためのフォールバックとして使用します。
        /// </summary>
        internal static bool TryResolveFloatFocus(
            GameObject selected, out Vector3 focusUnity, out Bounds bounds, out bool hasBounds)
        {
            focusUnity = Vector3.zero;
            bounds = default;
            hasBounds = false;
            if (selected == null)
            {
                return false;
            }

            Renderer[] renderers = selected.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !IsFinite(renderer.bounds))
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            focusUnity = hasBounds ? bounds.center : selected.transform.position;
            return IsFinite(focusUnity) && (!hasBounds || IsFinite(bounds));
        }

        private const float FarFrameMargin = 1.2f;
        private const float NearFrameMargin = 0.3f;

        /// <summary>
        /// LogicalTransformの直径だけから遠距離/近距離フレームを自前で計算し、
        /// <see cref="SceneView.LookAt(Vector3, Quaternion, float, bool, bool)"/>へ直接渡します。
        /// float Renderer.boundsを前提とする<see cref="FrameBounds"/>/<see cref="SceneView.FrameSelected"/>
        /// には依存しないため、巨大な論理スケールでも精度が崩れません。
        /// 同一対象へのFキー連打だけ遠距離・近距離を交互に切り替えます。
        /// </summary>
        private static bool FrameLogicalTransform(
            SceneView sceneView, ViewportState state, GameObject selected, float diameter)
        {
            if (sceneView == null || !IsFinite(diameter) || diameter <= 0f)
            {
                return false;
            }

            bool sameTarget = state.LastFramedTarget == selected;
            bool useNear = sameTarget && !state.NearFrameApplied;
            float radius = diameter * 0.5f;
            float newSize = radius * (useNear ? NearFrameMargin : FarFrameMargin);

            sceneView.LookAt(Vector3.zero, sceneView.rotation, newSize, sceneView.orthographic, false);

            state.LastFramedTarget = selected;
            state.NearFrameApplied = useNear;
            return true;
        }

        /// <summary>BoundsをUnityのScene Viewへ渡してカメラ距離を更新します。</summary>
        private static bool FrameBounds(SceneView sceneView, Bounds bounds)
        {
            if (sceneView == null || !IsFinite(bounds))
            {
                return false;
            }

            sceneView.Frame(bounds, false);
            return true;
        }

        private static bool IsFinite(Bounds bounds) =>
            IsFinite(bounds.center) && IsFinite(bounds.extents);

        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool TryCreatePosition(double3 value, out LogicalPosition3 position)
        {
            position = LogicalPosition3.Zero;
            if (!LogicalScalar.TryFromDouble(value.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(value.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(value.z, out LogicalScalar z))
            {
                return false;
            }

            position = new LogicalPosition3(new LogicalVector3(x, y, z));
            return true;
        }

        private static bool TryAddUnityDelta(
            in LogicalPosition3 position, Vector3 delta, out LogicalPosition3 result)
        {
            result = LogicalPosition3.Zero;
            if (!LogicalScalar.TryFromDouble(delta.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(delta.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(delta.z, out LogicalScalar z))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(position, new LogicalVector3(x, y, z), out result);
        }

        /// <summary>非Logical対象をfloatフォールバックで表示していることをScene Viewへ通知します。</summary>
        private static void DrawPrecisionFallbackStatus()
        {
            Handles.BeginGUI();
            GUI.Label(
                new Rect(12f, 34f, 360f, 24f),
                "Scene View: floatフォールバック（精度保証外）",
                EditorStyles.helpBox);
            Handles.EndGUI();
        }

        private static bool TryFindSceneView(Camera camera, out SceneView sceneView)
        {
            sceneView = SceneView.currentDrawingSceneView;
            if (sceneView != null && sceneView.camera == camera)
            {
                return true;
            }

            foreach (SceneView candidate in SceneView.sceneViews)
            {
                if (candidate != null && candidate.camera == camera)
                {
                    sceneView = candidate;
                    return true;
                }
            }

            sceneView = null;
            return false;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode || change == PlayModeStateChange.ExitingEditMode)
            {
                RestoreRadialSelectionGuards();
                ComparisonLocalOriginRegistry.DeactivateAll();
                RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            }
        }

        private static void Dispose()
        {
            RestoreRadialSelectionGuards();
            States.Clear();
            ComparisonLocalOriginRegistry.DeactivateAll();
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
        }
    }
}
