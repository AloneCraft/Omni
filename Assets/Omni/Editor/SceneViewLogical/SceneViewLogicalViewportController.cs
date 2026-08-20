using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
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
            internal bool NativeGizmoVisibilityCaptured;
            internal bool NativeGizmosVisible;

            /// <summary>
            /// 直近のGPU描画（<see cref="ResolveRenderContext"/>のGPU描画経路からの呼び出し）で
            /// 実際に使われた視点基準です。<see cref="GetLastRenderedContext"/>参照。
            /// </summary>
            internal SceneViewLogicalRenderContext LastRenderedContext;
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
        /// <remarks>
        /// <b>GPU描画経路（<see cref="RadialGlobalRenderSystem.SceneViewLogicalContextProvider"/>
        /// への登録先）専用です。</b> duringSceneGui側のCPU描画（グリッド・選択輪郭・対数側
        /// Transformギズモ）からは呼ばないでください。<see cref="GetLastRenderedContext"/>を
        /// 使ってください。理由は同メソッドのdocを参照。
        /// </remarks>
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
            if (camera.orthographic || viewState == null ||
                (!viewState.ComparisonMode &&
                 viewState.SceneViewMode != SceneViewWarpMode.Radial) ||
                !RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport())
            {
                return SceneViewLogicalRenderContext.None;
            }

            LogicalPosition3 renderPivot=state.LogicalPivot;
            Vector3 pendingDelta=sceneView.pivot-state.LastUnityPivot;
            if (pendingDelta!=Vector3.zero&&
                TryAddUnityDelta(renderPivot,pendingDelta,out LogicalPosition3 moved))
            {
                renderPivot=moved;
            }

            var context = new SceneViewLogicalRenderContext(
                renderPivot,sceneView.pivot,viewState.ComparisonMode);
            state.LastRenderedContext = context;
            return context;
        }

        /// <summary>
        /// このカメラの直近のGPU描画で実際に使われた視点基準を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="ResolveRenderContext"/>をduringSceneGui側から直接呼ぶと、
        /// <see cref="OnSceneGui"/>がパン差分を<c>state.LogicalPivot</c>へ積算し
        /// <c>sceneView.pivot</c>をリセットした「後」の値を読んでしまう可能性があります。
        /// duringSceneGuiに登録された複数の<c>[InitializeOnLoad]</c>静的クラスの相対的な
        /// 呼び出し順序はC#の静的コンストラクタ初期化順に依存し、コード上保証されていません。
        /// </para>
        /// <para>
        /// GPU描画（<see cref="ResolveRenderContext"/>がGPU描画経路から呼ばれた時点）で
        /// 凍結した値だけを読むことで、この経路依存を構造的に無くします。グリッド・選択輪郭・
        /// 対数側Transformギズモは全てこちらを使ってください。
        /// </para>
        /// </remarks>
        internal static SceneViewLogicalRenderContext GetLastRenderedContext(Camera camera)
        {
            if (!TryFindSceneView(camera, out SceneView sceneView) ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return SceneViewLogicalRenderContext.None;
            }

            return state.LastRenderedContext;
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
                    FrameLogicalTransform(sceneView, state, selected, (float)scale.ToDouble());
                    ApplyLogicalViewportPhysicalState(
                        sceneView,state,GetPhysicalCameraOffset(sceneView));
                }
                else
                {
                    sceneView.pivot = selected.transform.position;
                    state.LastUnityPivot = sceneView.pivot;
                    RestoreNativeGizmos(sceneView,state);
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
                    ApplyLogicalViewportPhysicalState(
                        sceneView,state,GetPhysicalCameraOffset(sceneView));
                }
                else
                {
                    sceneView.pivot = focusUnity;
                    state.LastUnityPivot = focusUnity;
                    RestoreNativeGizmos(sceneView,state);
                }

                Selection.activeGameObject = selected;
                sceneView.Repaint();
                return framed || IsFinite(focusUnity);
            }

            // 座標がNaN/Infinityまたは論理表現範囲外の場合だけ、Unity標準へ戻します。
            return sceneView.FrameSelected();
        }

        /// <summary>
        /// Scene Viewカメラを、指定した論理座標・向きへ移動します（Omniパネルの直接入力用）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b><c>sceneView.pivot</c>を直接計算して書き込んではいけません。</b>仮想ビューポートが
        /// 有効な間、<c>sceneView.pivot</c>は毎フレーム<see cref="ViewportState.LogicalPivot"/>
        /// （固定小数点の正本）から再構築されます（<see cref="ApplyLogicalViewportPhysicalState"/>）。
        /// 正本を経由せず<c>pivot</c>だけを書くと、次フレームの差分吸収
        /// （<c>OnSceneGui</c>内の<c>delta = currentPivot - state.LastUnityPivot</c>）が
        /// <c>cameraDistance</c>分のオフセットまで巻き込んで正本へ誤加算し、
        /// <c>cameraDistance</c>が大きいときに意図と異なる位置へ戻ります（実機で確認済みの不具合）。
        /// <see cref="FocusSelection"/>と同じく、正本を直接上書きしてから
        /// <see cref="ApplyLogicalViewportPhysicalState"/>で再構築させます。
        /// </para>
        /// </remarks>
        internal static bool TryMoveLogicalCamera(
            SceneView sceneView, double3 logicalCameraPosition, Quaternion rotation)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state) ||
                !TryCreatePosition(logicalCameraPosition, out LogicalPosition3 cameraPositionLogical))
            {
                return false;
            }

            Vector3 pivotOffset =
                SceneViewCameraSyncMath.ComputePivotOffset(rotation, sceneView.cameraDistance);
            if (!IsFinite(pivotOffset))
            {
                return false;
            }

            sceneView.rotation = rotation;

            if (UsesVirtualViewport(sceneView))
            {
                if (!TryAddUnityDelta(cameraPositionLogical, pivotOffset, out LogicalPosition3 pivotLogical))
                {
                    return false;
                }

                state.LogicalPivot = pivotLogical;
                state.PrecisionGuaranteed = true;
                state.FloatFallbackActive = false;
                ApplyLogicalViewportPhysicalState(sceneView, state, GetPhysicalCameraOffset(sceneView));
            }
            else
            {
                // 仮想ビューポート無効時はsceneView.pivotが誰にも上書きされないため、直接書いて安全。
                double3 unity = LogicalFloatOrigin.LogicalToUnity(logicalCameraPosition);
                if (!double.IsFinite(unity.x) || !double.IsFinite(unity.y) || !double.IsFinite(unity.z) ||
                    math.abs(unity.x) > float.MaxValue || math.abs(unity.y) > float.MaxValue ||
                    math.abs(unity.z) > float.MaxValue)
                {
                    return false;
                }

                var position = new Vector3((float)unity.x, (float)unity.y, (float)unity.z);
                sceneView.pivot = position + pivotOffset;
                state.LastUnityPivot = sceneView.pivot;
                RestoreNativeGizmos(sceneView, state);
            }

            sceneView.Repaint();
            return true;
        }

        /// <summary>指定Scene Viewの精度保証状態を返します。</summary>
        internal static bool IsPrecisionGuaranteed(SceneView sceneView) =>
            TryGetState(sceneView, out ViewportState state) && state.PrecisionGuaranteed;

        /// <summary>指定Scene Viewの実カメラ位置を固定小数点の論理座標で返します。</summary>
        internal static bool TryGetLogicalCameraPosition(
            SceneView sceneView,
            out LogicalPosition3 logicalCameraPosition)
        {
            logicalCameraPosition = LogicalPosition3.Zero;
            if (sceneView?.camera == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            Vector3 physicalOffset =
                sceneView.camera.transform.position - sceneView.pivot;
            return TryAddUnityDelta(
                state.LogicalPivot, physicalOffset, out logicalCameraPosition);
        }

        /// <summary>
        /// Scene Viewカメラだけを論理差分だけ平行移動します。ゲーム側TransformやOriginは変更しません。
        /// </summary>
        internal static bool TryTranslateLogicalCamera(
            SceneView sceneView,
            double3 logicalDelta)
        {
            if (sceneView == null || !math.all(math.isfinite(logicalDelta)) ||
                !TryGetState(sceneView, out ViewportState state) ||
                !LogicalScalar.TryFromDouble(logicalDelta.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(logicalDelta.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(logicalDelta.z, out LogicalScalar z) ||
                !LogicalPosition3.TryAdd(
                    state.LogicalPivot,
                    new LogicalVector3(x, y, z),
                    out LogicalPosition3 moved))
            {
                return false;
            }

            bool useVirtualViewport = UsesVirtualViewport(sceneView);
            Vector3 physicalDelta = new(
                (float)logicalDelta.x,
                (float)logicalDelta.y,
                (float)logicalDelta.z);
            if (!useVirtualViewport && !IsFinite(physicalDelta))
            {
                return false;
            }

            state.LogicalPivot = moved;
            if (useVirtualViewport)
            {
                ApplyLogicalViewportPhysicalState(
                    sceneView,state,GetPhysicalCameraOffset(sceneView));
            }
            else
            {
                sceneView.pivot += physicalDelta;
                state.LastUnityPivot = sceneView.pivot;
                RestoreNativeGizmos(sceneView,state);
            }

            sceneView.Repaint();
            return true;
        }

        /// <summary>
        /// Fly Navigation専用。論理ピボットの正本へ回転由来・並進由来の差分を加算し、
        /// 物理ピボットを毎回組み直します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="TryTranslateLogicalCamera"/>との違いは書き戻し方式です。あちらの
        /// 非仮想ビューポート分岐は<c>sceneView.pivot += delta</c>という「現在値への加算」で、
        /// 呼び出し側が単発的にOmniパネルへ直接入力する用途（他に誰も同じフレームで
        /// <c>sceneView.pivot</c>を動かさない前提）には正しく機能します。しかしFly Navigation中は
        /// <c>duringSceneGui</c>が呼ばれる時点でUnity標準のFly処理が既に<c>sceneView.pivot</c>を
        /// 動かしており、その値へ単純加算すると「Unity標準の並進ぶんを打ち消す補正」が
        /// 仮想・非仮想で非対称になる不具合を生みます（仮想ビューポートは
        /// <see cref="ApplyLogicalViewportPhysicalState"/>が<c>state.LogicalPivot</c>という
        /// 保存済みの正本から毎回組み直すため、そもそも<c>sceneView.pivot</c>の現在値を
        /// 一切参照しません。Fly中は標準の差分吸収を丸ごとスキップするので
        /// <c>state.LogicalPivot</c>はUnityの並進を一度も吸収しておらず、打ち消すべき対象が
        /// 存在しないのに補正項だけが乗ってしまいます）。
        /// </para>
        /// <para>
        /// このメソッドは常に「正本から組み直す」方式（<see cref="ApplyLogicalViewportPhysicalState"/>）
        /// へ一本化することで、仮想・非仮想を問わず同じ意味論にします。<c>sceneView.pivot</c>の
        /// 現在値は呼び出し前・呼び出し後のいずれでも読みません。
        /// </para>
        /// </remarks>
        /// <param name="rotationOnlyDelta">
        /// 直前フレームからの回転変化だけがピボットへ与えたはずの量（論理メートル）。
        /// Unity標準のFPS Lookをそのまま素通しするための項です。
        /// </param>
        /// <param name="ourTranslation">Navigation Scale基準で計算した独自の並進（論理メートル）。</param>
        internal static bool TryApplyFlightTranslation(
            SceneView sceneView,
            in double3 rotationOnlyDelta,
            in double3 ourTranslation)
        {
            bool logging = OmniEditorSettings.instance.NavigationLogFlightTranslation;
            double3 combined = rotationOnlyDelta + ourTranslation;
            if (sceneView == null || !math.all(math.isfinite(combined)) ||
                !TryGetState(sceneView, out ViewportState state) ||
                !LogicalScalar.TryFromDouble(combined.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(combined.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(combined.z, out LogicalScalar z) ||
                !LogicalPosition3.TryAdd(
                    state.LogicalPivot,
                    new LogicalVector3(x, y, z),
                    out LogicalPosition3 moved))
            {
                if (logging)
                {
                    Debug.Log(
                        $"[Omni] TryApplyFlightTranslation 失敗（前段の関門）: "+
                        $"sceneView={(sceneView!=null)}  combined={math.length(combined):G6}m  "+
                        $"isFinite={math.all(math.isfinite(combined))}");
                }

                return false;
            }

            if (logging)
            {
                double beforeDistance = DistanceFromOrigin(state.LogicalPivot);
                state.LogicalPivot = moved;
                double afterDistance = DistanceFromOrigin(state.LogicalPivot);
                bool resolved = TryResolveNativeGizmoPivot(
                    state.LogicalPivot, GetPhysicalCameraOffset(sceneView), out Vector3 resolvedPivot);
                ApplyLogicalViewportPhysicalState(
                    sceneView, state, GetPhysicalCameraOffset(sceneView));
                Debug.Log(
                    $"[Omni] TryApplyFlightTranslation: combined={math.length(combined):G6}m  "+
                    $"LogicalPivot原点距離 {beforeDistance:G6}m → {afterDistance:G6}m  "+
                    $"TryResolveNativeGizmoPivot={(resolved?$"成功({resolvedPivot})":"失敗（原点ピン留めへ）")}  "+
                    $"sceneView.pivot後={sceneView.pivot}");
            }
            else
            {
                state.LogicalPivot = moved;
                ApplyLogicalViewportPhysicalState(
                    sceneView, state, GetPhysicalCameraOffset(sceneView));
            }

            sceneView.Repaint();
            return true;
        }

        /// <summary>診断ログ用に、論理ピボットのFloat Originからの距離（メートル）を求めます。</summary>
        private static double DistanceFromOrigin(in LogicalPosition3 logicalPivot)
        {
            if (!TryCreatePosition(LogicalFloatOrigin.Origin, out LogicalPosition3 origin) ||
                !LogicalPosition3.TryDifference(logicalPivot, origin, out LogicalVector3 relative))
            {
                return double.NaN;
            }

            double x = relative.X.ToDouble();
            double y = relative.Y.ToDouble();
            double z = relative.Z.ToDouble();
            return Math.Sqrt(x * x + y * y + z * z);
        }

        /// <summary>論理カメラ位置を固定したままFPS型の回転を適用します。</summary>
        internal static bool TrySetRotationKeepingCameraPosition(
            SceneView sceneView,
            Quaternion rotation)
        {
            if (sceneView?.camera == null || !IsFinite(rotation.eulerAngles) ||
                !TryGetState(sceneView, out ViewportState state) ||
                !TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 logicalCameraPosition))
            {
                return false;
            }

            Vector3 physicalCameraPosition = sceneView.camera.transform.position;
            sceneView.rotation = rotation;
            Vector3 pivotOffset = rotation * Vector3.forward * sceneView.cameraDistance;
            if (!TryAddUnityDelta(
                    logicalCameraPosition, pivotOffset, out LogicalPosition3 logicalPivot))
            {
                return false;
            }

            state.LogicalPivot = logicalPivot;
            state.Rotation = rotation;
            if (UsesVirtualViewport(sceneView))
            {
                ApplyLogicalViewportPhysicalState(sceneView,state,-pivotOffset);
            }
            else
            {
                sceneView.pivot = physicalCameraPosition + pivotOffset;
                state.LastUnityPivot = sceneView.pivot;
                RestoreNativeGizmos(sceneView,state);
            }

            sceneView.Repaint();
            return true;
        }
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

                ApplyLogicalViewportPhysicalState(sceneView,state,-offset);
            }
            else
            {
                Vector3 pivot = cameraTransform.position + offset;
                sceneView.pivot = pivot;
                state.LastUnityPivot = pivot;
                RestoreNativeGizmos(sceneView,state);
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
        /// 対数モードでScene View自身が中心のとき、実カメラのNear/Farに使う固定値です。
        /// </summary>
        /// <remarks>
        /// View Scale (M) = Camera.nearClipPlane / RadialCamera.nearClip なので、実カメラの
        /// Near Clipが変わるだけでMが動いてしまいます。Unity Dynamic Clippingに任せると
        /// シーン内容やカメラ距離で毎フレーム変わり得るため、対数モードでは固定値へ揃えて
        /// Mの計算を安定させます。ユーザーが編集したいのは論理側
        /// （<see cref="OmniEditorSettings.RadialLogicalNearClip"/>/
        /// <see cref="OmniEditorSettings.RadialLogicalFarClip"/>）であり、
        /// この実カメラ側の値そのものはOmniオーバーレイに出しません。
        /// </remarks>
        private const float RadialFixedCameraNearClip = 0.01f;

        /// <summary>
        /// 対数モードで実カメラへ固定する Far Clip です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>この値は View Scale (M) に影響しません。</b>M は Near Clip だけで決まるため
        /// （上記参照）、Far は描画範囲の都合だけで選べます。
        /// </para>
        /// <para>
        /// <b>10000 では小さすぎます。</b>対数モードではカメラの実座標が原点から大きく離れ得ます
        /// （ズームアウトで <c>cameraDistance</c> が伸びるため。実測で 68 万）。Far が
        /// カメラと原点の距離より小さいと、Unity ネイティブの Scene View 描画（原点平面に
        /// 描かれるグリッド等）が far 平面より外の点へ到達できず、
        /// <c>Screen position out of view frustum (screen pos 0, 0, 10000)</c> が
        /// 画面左右端ぶん交互に毎フレーム出続けます。1e6 へ引き上げて解消することを実機で確認済み。
        /// </para>
        /// <para>
        /// <b>既知の限界。</b>これは固定値なので、カメラの実距離が 1e6 を超えるほど
        /// ズームアウトすると同じ警告が戻ります。恒久的に無くすには <c>cameraDistance</c> 自体を
        /// 制限する必要があり、それはズーム操作の意味論に踏み込む別の変更になります。
        /// </para>
        /// </remarks>
        private const float RadialFixedCameraFarClip = 1000000f;

        /// <summary>Near/Farの書き戻しを止める閾値です。単位は描画メートル。</summary>
        private const float ClippingPlaneEpsilon = 0.0001f;

        /// <summary>
        /// Scene View自身が中心のとき、実カメラのNear/Farを毎フレーム同期します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="SyncFieldOfView"/>と同じ理由・同じ対策パターンです。
        /// <c>sceneView.camera.nearClipPlane</c>へ直接書いても毎フレーム
        /// <c>cameraSettings</c>から再適用されて保持されないため、永続する書き込み先は
        /// <c>cameraSettings.nearClip</c>/<c>.farClip</c>だけです。
        /// </para>
        /// <para>
        /// <c>cameraSettings.dynamicClip</c>が既定trueのままだと、Unityがシーン内容から
        /// 毎フレームNear/Farを自動算出してこの書き込みを上書きし続けるため、合わせてOFFにします。
        /// </para>
        /// <para>
        /// 「基準カメラに視点を合わせる」トグル（<see cref="TrySyncViewToWarpCamera"/>）とは
        /// 無関係に、Scene Viewを自由に操作しているときも常に効かせます。小さなオブジェクトへ
        /// 近づいて編集する、というこの機能の目的そのものだからです。
        /// </para>
        /// </remarks>
        private static void SyncClippingPlanes(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || sceneView.camera == null || sceneView.orthographic ||
                viewState == null || viewState.UseGameCameraAsWarpCenter)
            {
                return;
            }

            (float near, float far) = viewState.SceneViewMode == SceneViewWarpMode.Unity
                ? (OmniEditorSettings.instance.StandardSceneViewNearClip,
                   OmniEditorSettings.instance.StandardSceneViewFarClip)
                : (RadialFixedCameraNearClip, RadialFixedCameraFarClip);

            if (!(near > 0f) || !(far > near))
            {
                return;
            }

            if (sceneView.cameraSettings.dynamicClip)
            {
                sceneView.cameraSettings.dynamicClip = false;
            }

            if (Mathf.Abs(sceneView.cameraSettings.nearClip - near) >= ClippingPlaneEpsilon)
            {
                sceneView.cameraSettings.nearClip = near;
            }

            if (Mathf.Abs(sceneView.cameraSettings.farClip - far) >= ClippingPlaneEpsilon)
            {
                sceneView.cameraSettings.farClip = far;
            }
        }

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
            SyncClippingPlanes(sceneView, viewState);
            // 仮想Scene View中は、通常／Radialを問わずグローバルOriginを動かさない。
            // OriginFocusがグローバルリベースすると、論理ピボットと表示対象の基準が
            // ずれてScene Viewの高精度相対化を相殺してしまうためです。
            SynchronizeComparisonOrigins(UsesVirtualViewport(sceneView));

            Event current = Event.current;
            if (current != null && current.type == EventType.KeyDown && current.keyCode == KeyCode.F)
            {
                if (FocusSelection(sceneView))
                {
                    current.Use();
                    return;
                }
            }

            bool useVirtualViewport=UsesVirtualViewport(sceneView);
            Vector3 physicalCameraOffset=GetPhysicalCameraOffset(sceneView);

            // 基準カメラ同期は「ユーザー操作ではない視点の移動」です。先に処理して、
            // 下のパン・オービット差分の積み上げからは除外します。
            bool synced = TrySyncViewToWarpCamera(sceneView, viewState, state, useVirtualViewport);

            // スケール非依存ナビゲーション（Fly Navigation）がUnity標準の並進を置き換えて
            // ピボットを書いた場合は、以下の標準差分吸収を二重に適用しないようスキップします。
            // 回転（FPS Look）はUnity標準のまま素通しするため、この判定に関わらず
            // sceneView.rotationは既に正しい値です。
            bool navigating = !synced && OmniNavigationDriver.TryDrive(sceneView, viewState);

            if (!synced && !navigating)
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
                    ApplyLogicalViewportPhysicalState(
                        sceneView,state,physicalCameraOffset);
                }
                else
                {
                    state.LastUnityPivot = currentPivot;
                    RestoreNativeGizmos(sceneView,state);
                }
            }

            state.Rotation = sceneView.rotation;
            state.Distance = sceneView.cameraDistance;

            if (current != null && current.type == EventType.Repaint && state.FloatFallbackActive)
            {
                DrawPrecisionFallbackStatus();
            }
        }

        /// <summary>LogicalPivotをUnity標準Gizmoへ渡せる安全な物理ピボットへ変換します。</summary>
        internal static bool TryResolveNativeGizmoPivot(
            in LogicalPosition3 logicalPivot,Vector3 physicalCameraOffset,out Vector3 unityPivot)
        {
            unityPivot=Vector3.zero;
            if (!IsFinite(physicalCameraOffset)||
                !TryCreatePosition(LogicalFloatOrigin.Origin,out LogicalPosition3 logicalOrigin)||
                !LogicalPosition3.TryDifference(
                    logicalPivot,logicalOrigin,out LogicalVector3 relative))
            {
                return false;
            }

            double x=relative.X.ToDouble();
            double y=relative.Y.ToDouble();
            double z=relative.Z.ToDouble();
            double limit=OmniEditorSpatialBoundary.FloatLimit;
            if (!double.IsFinite(x)||!double.IsFinite(y)||!double.IsFinite(z)||
                Math.Abs(x)>limit||Math.Abs(y)>limit||Math.Abs(z)>limit)
            {
                return false;
            }

            unityPivot=new Vector3((float)x,(float)y,(float)z);
            Vector3 cameraPosition=unityPivot+physicalCameraOffset;
            return IsWithinFloatLimit(cameraPosition);
        }

        private static Vector3 GetPhysicalCameraOffset(SceneView sceneView)
        {
            if (sceneView?.camera==null)
            {
                return Vector3.zero;
            }

            return sceneView.camera.transform.position-sceneView.pivot;
        }

        private static bool IsWithinFloatLimit(Vector3 value)
        {
            float limit=OmniEditorSpatialBoundary.FloatLimit;
            return IsFinite(value)&&Mathf.Abs(value.x)<=limit&&
                Mathf.Abs(value.y)<=limit&&Mathf.Abs(value.z)<=limit;
        }

        private static void ApplyLogicalViewportPhysicalState(
            SceneView sceneView,ViewportState state,Vector3 physicalCameraOffset)
        {
            if (TryResolveNativeGizmoPivot(
                    state.LogicalPivot,physicalCameraOffset,out Vector3 unityPivot))
            {
                sceneView.pivot=unityPivot;
                state.LastUnityPivot=unityPivot;
                RestoreNativeGizmos(sceneView,state);
                return;
            }

            sceneView.pivot=Vector3.zero;
            state.LastUnityPivot=Vector3.zero;
            SuppressNativeGizmos(sceneView,state);
        }

        private static void SuppressNativeGizmos(SceneView sceneView,ViewportState state)
        {
            if (!state.NativeGizmoVisibilityCaptured)
            {
                state.NativeGizmosVisible=sceneView.drawGizmos;
                state.NativeGizmoVisibilityCaptured=true;
            }

            sceneView.drawGizmos=false;
        }

        private static void RestoreNativeGizmos(SceneView sceneView,ViewportState state)
        {
            if (!state.NativeGizmoVisibilityCaptured)
            {
                return;
            }

            sceneView.drawGizmos=state.NativeGizmosVisible;
            state.NativeGizmoVisibilityCaptured=false;
        }

        private static void RestoreAllNativeGizmos()
        {
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView!=null&&TryGetState(sceneView,out ViewportState state))
                {
                    RestoreNativeGizmos(sceneView,state);
                }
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
                suppressSelectionOutline |= ShouldSuppressSelectionOutline(candidate);
                if (candidate == activeSceneView)
                {
                    suppressDefaultTransformTools = ShouldSuppressStandardTransformTools(
                        candidateState.SceneViewMode, Selection.gameObjects);
                    if (UsesVirtualViewport(candidate)&&
                        TryGetState(candidate,out ViewportState state)&&
                        !TryResolveNativeGizmoPivot(
                            state.LogicalPivot,GetPhysicalCameraOffset(candidate),out Vector3 _))
                    {
                        suppressDefaultTransformTools=true;
                    }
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

        /// <summary>
        /// Unity標準の選択アウトライン（オレンジ輪郭）を抑制すべきScene Viewかを返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Perspectiveなら<b>標準・対数を問わず</b>抑制します。輪郭は
        /// <see cref="OmniSelectionOutline"/> が自前で描くようになったため、両方出すと
        /// 二重線になります。
        /// </para>
        /// <para>
        /// 標準モードまで抑制する理由は見た目の統一だけではありません。Unity標準の輪郭は
        /// 実カメラのfar clip planeを超えた対象では消えるため、Omniが扱う距離では
        /// 「近いものにだけ輪郭が出る」という不揃いな状態になります。自前描画は
        /// クリップ面と無関係なので、置き換えれば距離によらず一様になります。
        /// </para>
        /// <para>
            /// Orthographicも同じ論理姿勢の自前輪郭を描くため、Unity標準は抑制します。
        /// </para>
        /// </remarks>
        internal static bool ShouldSuppressSelectionOutline(SceneView sceneView)
        {
            return sceneView != null && ShouldSuppressSelectionOutline(sceneView.camera);
        }

        /// <inheritdoc cref="ShouldSuppressSelectionOutline(SceneView)"/>
        internal static bool ShouldSuppressSelectionOutline(Camera camera)
        {
            return camera != null;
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
            return sceneView!=null&&sceneView.camera!=null&&!sceneView.camera.orthographic&&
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
    /// 巨大RendererのRenderer.boundsはUnity内部のworldAABB生成を起動するため、Mesh Boundsと
    /// 論理描画姿勢から安全な物理Boundsを組み立てられる対象だけを採用します。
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
                if(renderer==null||!TryGetSafePhysicalBounds(renderer,out Bounds rendererBounds))
                {
                    continue;
                }

                if(!hasBounds)
                {
                    bounds=rendererBounds;
                    hasBounds=true;
                }
                else
                {
                    bounds.Encapsulate(rendererBounds);
                }
            }

            if(hasBounds)
            {
                focusUnity=bounds.center;
            }
            else
            {
                focusUnity=selected.transform.position;
            }

            return IsFinite(focusUnity)&&(!hasBounds||IsFinite(bounds));
        }

        private static bool TryGetSafePhysicalBounds(Renderer renderer,out Bounds bounds)
        {
            bounds=default;
            if(!LogicalRenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !LogicalRenderPose.TryResolve(renderer.transform,out LogicalRenderPose pose))
            {
                return false;
            }

            LogicalPhysicalSafetyResult safety=LogicalPhysicalSafety.Evaluate(in pose,in localBounds);
            if(!safety.IsSafe)
            {
                return false;
            }

            double3 center=(safety.Minimum+safety.Maximum)*0.5;
            double3 extents=(safety.Maximum-safety.Minimum)*0.5;
            if(!math.all(math.isfinite(center))||!math.all(math.isfinite(extents))||
                center.x<float.MinValue||center.x>float.MaxValue||
                center.y<float.MinValue||center.y>float.MaxValue||
                center.z<float.MinValue||center.z>float.MaxValue||
                extents.x<float.MinValue||extents.x>float.MaxValue||
                extents.y<float.MinValue||extents.y>float.MaxValue||
                extents.z<float.MinValue||extents.z>float.MaxValue)
            {
                return false;
            }

            bounds=new Bounds(
                new Vector3((float)center.x,(float)center.y,(float)center.z),
                new Vector3((float)(extents.x*2.0),(float)(extents.y*2.0),(float)(extents.z*2.0)));
            return IsFinite(bounds);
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
                RestoreAllNativeGizmos();
                ComparisonLocalOriginRegistry.DeactivateAll();
                RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            }
        }

        private static void Dispose()
        {
            RestoreRadialSelectionGuards();
            RestoreAllNativeGizmos();
            States.Clear();
            ComparisonLocalOriginRegistry.DeactivateAll();
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
        }
    }
}
