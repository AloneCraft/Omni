using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>不変条件の識別子です。</summary>
    internal enum OmniInvariantId
    {
        /// <summary>素の変換経路のとき、正本と物理ピボットが1:1で一致していること。</summary>
        PivotMirror,

        /// <summary>自己中心モードでは、目の位置がワープ中心と一致していること。</summary>
        EyeEqualsWarpCenter,

        /// <summary>上書き中のカリング用Boundsの中心が、描画カメラへ追従していること。</summary>
        CullingBoundsFollowsCamera,

        /// <summary>純回転（カメラ位置が動かない見回し）で、論理カメラ位置が動かないこと。</summary>
        CameraRotationInvariant,

        /// <summary><c>cameraDistance</c>が表現限界の範囲内にクランプされていること。</summary>
        CameraDistanceClamped,

        /// <summary><c>LogicalTransform</c>がTransformの唯一の書き手であること。</summary>
        ConflictingWriter,

        /// <summary>入力イベントが無いフレームでは、論理カメラ位置と回転が変化しないこと。</summary>
        InputlessCameraStability,

        /// <summary>1フレームの論理カメラ移動量が、旋回半径から導かれる上界を超えないこと。</summary>
        CameraMoveBounded,

        /// <summary>ドラッグ中に物理ピボットの書き込み経路が切り替わらないこと。</summary>
        PivotPathStableDuringDrag,

        /// <summary>実クリックがHit/Miss/Unavailableを区別して選択へ適用されたこと。</summary>
        SelectionClickApplied,

        /// <summary>選択対象の輪郭が境界面より後段へ実際に提示されたこと。</summary>
        SelectionOutlinePresented,

        /// <summary>実F入力から論理フレーミングが適用されたこと。</summary>
        FocusFrameApplied,

        /// <summary>安全域面と安全域線が同じ8隅を共有していること。</summary>
        BoundaryFaceEdgeAligned,

    }

    /// <summary>不変条件を評価した結果です。</summary>
    internal readonly struct OmniInvariantResult
    {
        /// <summary>評価できて、かつ破れていない場合はtrueです。</summary>
        public readonly bool Ok;

        /// <summary>
        /// そのフレームでは評価しなかった場合はtrueです（飛行中・描画前など）。
        /// <see cref="Ok"/>とは独立で、スキップは破れとして数えません。
        /// </summary>
        public readonly bool Skipped;

        /// <summary>スキップ理由、または破れの内訳です。</summary>
        public readonly string Detail;

        private OmniInvariantResult(bool ok, bool skipped, string detail)
        {
            this.Ok = ok;
            this.Skipped = skipped;
            this.Detail = detail;
        }

        /// <summary>破れていない結果を作ります。</summary>
        public static OmniInvariantResult Pass()
        {
            return new OmniInvariantResult(true, false, string.Empty);
        }

        /// <summary>そのフレームは評価しなかったことを表す結果を作ります。</summary>
        public static OmniInvariantResult Skip(string reason)
        {
            return new OmniInvariantResult(true, true, reason);
        }

        /// <summary>破れた結果を作ります。</summary>
        public static OmniInvariantResult Fail(string detail)
        {
            return new OmniInvariantResult(false, false, detail);
        }
    }

    /// <summary>破れを初めて検出したときの状態を丸ごと保存したものです。</summary>
    internal readonly struct OmniInvariantViolation
    {
        /// <summary>これまでに破れを検出した累計回数です。</summary>
        public readonly int Count;

        /// <summary>初めて破れたフレーム番号です。</summary>
        public readonly int FirstFrame;

        /// <summary>初めて破れたときの内訳です。</summary>
        public readonly string FirstDetail;

        /// <summary>初めて破れたときの周辺状態（論理座標・経路・cameraDistance等）です。</summary>
        public readonly string FirstContext;

        internal OmniInvariantViolation(
            int count, int firstFrame, string firstDetail, string firstContext)
        {
            this.Count = count;
            this.FirstFrame = firstFrame;
            this.FirstDetail = firstDetail;
            this.FirstContext = firstContext;
        }

        /// <summary>累計回数だけを1つ進めた同じ記録を返します。</summary>
        internal OmniInvariantViolation Increment()
        {
            return new OmniInvariantViolation(
                this.Count + 1, this.FirstFrame, this.FirstDetail, this.FirstContext);
        }
    }

    /// <summary>Scene Viewカメラの有限収束を所有している操作です。</summary>
    internal enum OmniInvariantCameraConvergenceKind : byte
    {
        None,
        Lifecycle,
        Focus,

        /// <summary>軸ギズモ（Orientation Overlay）のクリックで始まる、Unity標準の姿勢アニメーションです（UB-010）。</summary>
        GizmoAnimation,
    }

    /// <summary>1 Repaintを観測した後の有限収束状態です。</summary>
    internal enum OmniInvariantCameraConvergenceStatus : byte
    {
        Inactive,
        Settling,
        Settled,
        TimedOut,
    }

    /// <summary>
    /// Unity内部で遅延反映されるScene Viewカメラ状態を、無期限に隠さず有限回だけ追跡します。
    /// </summary>
    internal sealed class OmniInvariantCameraConvergenceState
    {
        internal const int MaximumObservedRepaints = 10;
        private const int RequiredConsecutiveStableRepaints = 2;

        // Unity標準のフレーミングの補間は実機で約0.5秒（約37 Repaint）続くため、Focusは経過時間で打ち切ります（UB-041）。
        internal const double FocusMaximumSettlingSeconds = 2.0;

        // 軸ギズモの姿勢アニメーションも実機で約0.5秒のため、Focusと同じく経過時間で打ち切ります（UB-010）。
        internal const double GizmoAnimationMaximumSettlingSeconds = 2.0;

        // 時刻が進まない場合でもFocus／軸ギズモの収束待ちを必ず終わらせる回数の上限です。
        internal const int FocusMaximumObservedRepaints = 600;

        /// <summary>時間で打ち切る種類（Focus、軸ギズモ）の上限秒数です。</summary>
        internal static double MaximumSettlingSecondsFor(OmniInvariantCameraConvergenceKind kind)
        {
            return kind == OmniInvariantCameraConvergenceKind.GizmoAnimation
                ? GizmoAnimationMaximumSettlingSeconds
                : FocusMaximumSettlingSeconds;
        }

        private static bool IsTimeBounded(OmniInvariantCameraConvergenceKind kind)
        {
            return kind == OmniInvariantCameraConvergenceKind.Focus ||
                kind == OmniInvariantCameraConvergenceKind.GizmoAnimation;
        }

        private double m_BeginSeconds;

        internal OmniInvariantCameraConvergenceKind Kind { get; private set; }
        internal OmniInvariantCameraConvergenceKind TimedOutKind { get; private set; }
        internal OmniInvariantCameraConvergenceStatus CurrentStatus { get; private set; }
        internal int ObservedRepaints { get; private set; }
        internal int ConsecutiveStableRepaints { get; private set; }
        internal bool Active => this.Kind != OmniInvariantCameraConvergenceKind.None;

        internal void Begin(OmniInvariantCameraConvergenceKind kind)
        {
            if (kind == OmniInvariantCameraConvergenceKind.None)
            {
                this.Reset();
                return;
            }

            this.Kind = kind;
            this.TimedOutKind = OmniInvariantCameraConvergenceKind.None;
            this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settling;
            this.ObservedRepaints = 0;
            this.ConsecutiveStableRepaints = 0;
        }

        internal void Begin(OmniInvariantCameraConvergenceKind kind, double nowSeconds)
        {
            this.Begin(kind);
            this.m_BeginSeconds = nowSeconds;
        }

        internal void Reset()
        {
            this.Kind = OmniInvariantCameraConvergenceKind.None;
            this.TimedOutKind = OmniInvariantCameraConvergenceKind.None;
            this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Inactive;
            this.ObservedRepaints = 0;
            this.ConsecutiveStableRepaints = 0;
        }

        internal OmniInvariantCameraConvergenceStatus Observe(
            bool hasComparison, bool stable, double nowSeconds)
        {
            if (!IsTimeBounded(this.Kind))
            {
                return this.Observe(hasComparison, stable);
            }

            if (!hasComparison)
            {
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settling;
                return this.CurrentStatus;
            }

            this.ObservedRepaints++;
            if (stable)
            {
                this.ConsecutiveStableRepaints++;
            }
            else
            {
                this.ConsecutiveStableRepaints = 0;
            }

            if (this.ConsecutiveStableRepaints >= RequiredConsecutiveStableRepaints)
            {
                this.Kind = OmniInvariantCameraConvergenceKind.None;
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settled;
                return this.CurrentStatus;
            }

            if (nowSeconds - this.m_BeginSeconds > MaximumSettlingSecondsFor(this.Kind) ||
                this.ObservedRepaints >= FocusMaximumObservedRepaints)
            {
                this.TimedOutKind = this.Kind;
                this.Kind = OmniInvariantCameraConvergenceKind.None;
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.TimedOut;
                return this.CurrentStatus;
            }

            this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settling;
            return this.CurrentStatus;
        }

        internal OmniInvariantCameraConvergenceStatus Observe(
            bool hasComparison, bool stable)
        {
            if (!this.Active)
            {
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Inactive;
                return this.CurrentStatus;
            }

            if (!hasComparison)
            {
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settling;
                return this.CurrentStatus;
            }

            this.ObservedRepaints++;
            this.ConsecutiveStableRepaints = stable
                ? this.ConsecutiveStableRepaints + 1
                : 0;
            if (this.ConsecutiveStableRepaints >= RequiredConsecutiveStableRepaints)
            {
                this.Kind = OmniInvariantCameraConvergenceKind.None;
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settled;
                return this.CurrentStatus;
            }

            if (this.ObservedRepaints >= MaximumObservedRepaints)
            {
                this.TimedOutKind = this.Kind;
                this.Kind = OmniInvariantCameraConvergenceKind.None;
                this.CurrentStatus = OmniInvariantCameraConvergenceStatus.TimedOut;
                return this.CurrentStatus;
            }

            this.CurrentStatus = OmniInvariantCameraConvergenceStatus.Settling;
            return this.CurrentStatus;
        }
    }

    /// <summary>
    /// 1つのScene Viewと1つのactive Scene世代にだけ属する、前フレーム比較状態です。
    /// </summary>
    /// <remarks>
    /// Scene View間で共有すると、検証用Viewと利用者Viewが交互にRepaintしただけで
    /// 別カメラ間の差を移動・回転として誤検出します。入力・F・drag・Pivot経路も
    /// 同じ所有単位にまとめ、比較基準と免除が別Viewへ流出しないようにします。
    /// </remarks>
    internal sealed class OmniInvariantViewFrameState
    {
        internal Quaternion PreviousRotation = Quaternion.identity;
        internal Vector3 PreviousCameraPosition;
        internal Omni.Logical.Position3 PreviousPreciseCameraPosition;
        internal bool HasPreviousFrame;
        internal bool InputSincePreviousFrame;
        internal bool Dragging;
        internal Omni.Logical.SceneViewViewportController.PivotWritePath PreviousPivotWritePath;
        internal bool HasPreviousPivotWritePath;
        internal bool FocusFrameAppliedSincePreviousFrame;
        internal bool ApproachFrameAppliedSincePreviousFrame;
        internal Omni.Logical.Scalar GestureAnchorRadiusSincePreviousFrame;
        internal bool HasGestureAnchorRadiusSincePreviousFrame;
        internal ulong PreviousNativeViewportInputRevision;
        internal bool HasPreviousNativeViewportInputRevision;
        internal float PreviousSceneViewSize;
        internal float PreviousCameraDistance;
        internal readonly OmniInvariantCameraConvergenceState CameraConvergence = new();
        internal ulong SceneHandle;
        internal bool HasSceneContext;

        internal void EnsureSceneContext(ulong sceneHandle)
        {
            if (this.HasSceneContext && this.SceneHandle == sceneHandle)
            {
                return;
            }

            this.SceneHandle = sceneHandle;
            this.HasSceneContext = true;
            this.ResetFrameHistory(beginLifecycleConvergence: true);
        }

        internal void ResetFrameHistory(bool beginLifecycleConvergence)
        {
            this.HasPreviousFrame = false;
            this.HasPreviousPivotWritePath = false;
            this.InputSincePreviousFrame = false;
            this.Dragging = false;
            this.FocusFrameAppliedSincePreviousFrame = false;
            this.ApproachFrameAppliedSincePreviousFrame = false;
            this.HasGestureAnchorRadiusSincePreviousFrame = false;
            this.HasPreviousNativeViewportInputRevision = false;
            if (beginLifecycleConvergence)
            {
                this.CameraConvergence.Begin(
                    OmniInvariantCameraConvergenceKind.Lifecycle);
            }
            else
            {
                this.CameraConvergence.Reset();
            }
        }

        internal void ResetTransientFrameState()
        {
            this.InputSincePreviousFrame = false;
            this.FocusFrameAppliedSincePreviousFrame = false;
            this.ApproachFrameAppliedSincePreviousFrame = false;
            this.HasGestureAnchorRadiusSincePreviousFrame = false;
            this.CameraConvergence.Reset();
        }
    }

    /// <summary>Scene View IDごとの比較状態を、active Scene世代付きで保持します。</summary>
    internal sealed class OmniInvariantViewFrameHistory
    {
        private readonly Dictionary<EntityId, OmniInvariantViewFrameState> m_States = new();

        internal OmniInvariantViewFrameState GetOrCreate(
            EntityId sceneViewId, ulong sceneHandle)
        {
            if (!this.m_States.TryGetValue(sceneViewId, out OmniInvariantViewFrameState state))
            {
                state = new OmniInvariantViewFrameState();
                this.m_States.Add(sceneViewId, state);
            }

            state.EnsureSceneContext(sceneHandle);
            return state;
        }

        internal void Clear()
        {
            this.m_States.Clear();
        }

        internal void ResetTransientFrameState()
        {
            foreach (OmniInvariantViewFrameState state in this.m_States.Values)
            {
                state.ResetTransientFrameState();
            }
        }
    }

    /// <summary>
    /// このプロジェクトで繰り返し発生してきた不具合を、Scene Viewの毎フレーム監視で検出します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>破れた瞬間の状態をラッチして離さないことが、この機構の存在理由です。</b>
    /// Omni Debugオーバーレイは「今このフレームの値」しか表示しないため、
    /// 「RMBドラッグ中だけ症状が出て、マウスを離すと消えて二度と再現しない」種類の不具合を
    /// 原理的に捕まえられませんでした（実機で確認済み）。ここでは種類ごとに
    /// <b>初回のスナップショットと累計回数</b>だけを保持し、オーバーレイから読ませます。
    /// 直近Nフレームの履歴を持たないのは、まず「起きたかどうか」と「そのときの値」が
    /// 分かれば経路を確定できるためです。
    /// </para>
    /// <para>
    /// <b>Consoleへは種類ごとに初回の1件しか出しません。</b>毎フレーム出すとConsoleが埋まり、
    /// 本当に見たいエラーが流れます（実機でテスト由来のエラーが999件積み上がり、
    /// シーンの不具合と誤認した経緯があります）。2回目以降の件数はオーバーレイで読んでください。
    /// </para>
    /// <para>
    /// <b>意図的に不変条件が緩む区間はスキップします。</b>ネイティブ飛行中
    /// （<see cref="Omni.Logical.SceneViewViewportController.IsNativeFlying"/>）は
    /// 物理ピボットの再構築自体を止めてUnity純正のFPS Lookへ委ねる設計なので、
    /// そこで座標の一致を要求すると警告が出っぱなしになります。
    /// </para>
    /// <para>
    /// <see cref="SceneView.duringSceneGui"/>を自前で購読せず
    /// <see cref="OmniEditorSpatialBoundary"/>から呼ばれるのは、静的コンストラクタの
    /// 初期化順に依存して呼び出し順が不定になるのを避けるためです（同ファイルの
    /// <c>OmniSelectionOutline</c>・<c>OrthoLogGridRenderer</c>と同じ判断）。
    /// </para>
    /// </remarks>
    internal static class OmniInvariantMonitor
    {
        /// <summary>
        /// カリング用Boundsの中心がカメラから離れていてよい距離です。
        /// </summary>
        /// <remarks>
        /// <c>LogicalRenderProxyRegistry</c>は2mのヒステリシスを持ち、その範囲内では
        /// Boundsを書き直しません。したがって中心はカメラから最大2m程度は正常に遅れます。
        /// 誤検出を避けるため、その2倍を許容します。
        /// </remarks>
        private const float CullingBoundsFollowToleranceMetres = 4.0f;

        /// <summary>
        /// 純回転の判定で「カメラは動いていない」とみなす移動量です。
        /// </summary>
        private const float StationaryCameraToleranceMetres = 0.001f;

        /// <summary>論理カメラ位置が動いたとみなす距離です。</summary>
        private static readonly Omni.Logical.Scalar CameraDriftToleranceMetres = Omni.Logical.ScalarField.FromString("1");

        /// <summary>正本と物理ピボットが一致しているとみなす距離です。</summary>
        private const float PivotMirrorToleranceMetres = 1.0f;

        /// <summary>
        /// 入力が無いフレームで許容する論理カメラの移動量です。
        /// </summary>
        /// <remarks>
        /// 通常の距離ではfloatのノイズはこれを大きく下回ります。一方、巨大座標
        /// （1.2e7m規模でfloatのulpが約1m）では<b>意図的に発火します</b>。そこで動くこと自体が
        /// 「正本をUnityと共有するfloat変数から差分で再構成している」という設計上の問題の
        /// 現れであり、隠さず検出するのがこの不変条件の目的です。
        /// </remarks>
        private static readonly Omni.Logical.Scalar InputlessDriftToleranceMetres = Omni.Logical.ScalarField.FromString("0.05");

        /// <summary>入力が無いフレームで許容する回転量です。</summary>
        private const float InputlessRotationToleranceDegrees = 0.01f;

        private static readonly Dictionary<OmniInvariantId, OmniInvariantViolation> Violations = new();
        private static readonly Dictionary<OmniInvariantId, OmniInvariantResult> LastResults = new();
        private static readonly HashSet<OmniInvariantId> Logged = new();
        private static readonly Queue<string> PendingViolationLogs = new();
        private static bool s_ViolationLogFlushScheduled;

        // 輪郭は選択中のRepaintごとに提示されます。同じ対象・同じ提示成否を毎回文字列化して
        // Recordすると監視自体がManaged GCを発生させるため、状態遷移時だけ記録します。
        private static GameObject s_LastOutlineTarget;
        private static OutlinePresentationOutcome s_LastOutlineOutcome;
        private static bool s_HasLastOutlinePresentation;

        /// <summary>選択輪郭の描画結果を、破れ判定に必要な3状態へ分けたものです。</summary>
        private enum OutlinePresentationOutcome
        {
            Presented,
            NotProjectable,
            Missing,
        }
        private static int s_SelectionClickAppliedRevision;
        private static int s_FocusFrameAppliedRevision;
        // 既存の値判定テストが、Scene Viewを生成せずF免除の消費契約を確認するための鏡です。
        // 製品評価は必ずViewFrameHistory内のScene View別状態を使います。
        private static bool s_FocusFrameAppliedSincePreviousFrame;
        private static bool s_ApproachFrameAppliedSincePreviousFrame;

        internal static int SelectionClickAppliedRevision => s_SelectionClickAppliedRevision;
        internal static int FocusFrameAppliedRevision => s_FocusFrameAppliedRevision;
        internal static bool FocusFrameMoveExemptionPendingForTesting =>
            s_FocusFrameAppliedSincePreviousFrame;
        internal static bool ApproachFrameMoveExemptionPendingForTesting =>
            s_ApproachFrameAppliedSincePreviousFrame;
        internal static int PendingViolationLogCountForTesting => PendingViolationLogs.Count;

        private static readonly OmniInvariantViewFrameHistory ViewFrameHistory = new();

        static OmniInvariantMonitor()
        {
            AssemblyReloadEvents.beforeAssemblyReload += CancelDeferredViolationLogs;
            EditorApplication.quitting += CancelDeferredViolationLogs;
        }

        /// <summary>不変条件の総数です。</summary>
        internal static int InvariantCount => Enum.GetValues(typeof(OmniInvariantId)).Length;

        /// <summary>
        /// Scene Viewの描画後に1回呼びます。
        /// <see cref="EventType.Repaint"/>以外では何もしません。
        /// </summary>
        internal static void Evaluate(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null || Event.current == null)
            {
                return;
            }

            // 入力の有無はRepaint以外のイベントでしか分からないため、Repaintゲートより手前で
            // 観測します。この関数はduringSceneGuiから全イベント種別で呼ばれます。
            Scene activeScene = SceneManager.GetActiveScene();
            ulong activeSceneHandle = activeScene.IsValid()
                ? activeScene.handle.GetRawData()
                : 0UL;
            OmniInvariantViewFrameState frameState = ViewFrameHistory.GetOrCreate(
                sceneView.GetEntityId(), activeSceneHandle);
            NoteEvent(frameState, Event.current);

            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (viewState == null)
            {
                return;
            }

            bool flying = Omni.Logical.SceneViewViewportController.IsNativeFlying(sceneView);
            bool nativeInputRevisionAdvanced = TryResolveNativeInputRevisionAdvanced(
                sceneView, frameState);
            OmniInvariantCameraConvergenceStatus cameraConvergence =
                ObserveCameraConvergence(
                    sceneView, flying, nativeInputRevisionAdvanced, frameState);
            string context = BuildContext(sceneView, viewState, flying);

            Record(OmniInvariantId.PivotMirror, EvaluatePivotMirror(sceneView), context);
            Record(
                OmniInvariantId.EyeEqualsWarpCenter,
                EvaluateEyeEqualsWarpCenter(sceneView, viewState), context);
            Record(
                OmniInvariantId.CullingBoundsFollowsCamera,
                EvaluateCullingBoundsFollowsCamera(sceneView), context);
            Record(
                OmniInvariantId.CameraRotationInvariant,
                EvaluateCameraRotationInvariant(sceneView, flying, frameState), context);
            Record(
                OmniInvariantId.CameraDistanceClamped,
                EvaluateCameraDistanceClamped(sceneView), context);
            Record(OmniInvariantId.ConflictingWriter, EvaluateConflictingWriter(), context);
            Record(
                OmniInvariantId.InputlessCameraStability,
                EvaluateInputlessCameraStability(
                    sceneView, flying, nativeInputRevisionAdvanced,
                    cameraConvergence, frameState), context);
            Record(
                OmniInvariantId.CameraMoveBounded,
                EvaluateCameraMoveBounded(
                    sceneView, flying, cameraConvergence, frameState), context);
            Record(
                OmniInvariantId.PivotPathStableDuringDrag,
                EvaluatePivotPathStableDuringDrag(sceneView, frameState), context);

            CapturePreviousFrame(sceneView, frameState);
        }

        /// <summary>
        /// 入力イベントの有無とドラッグ状態を観測します。Repaint以外でも呼ばれます。
        /// </summary>
        /// <remarks>
        /// <see cref="EventType.Used"/>も入力として数えます。ナビゲーション駆動が
        /// <c>Event.Use()</c>で消費した後のイベントは、後続の<c>duringSceneGui</c>購読者へは
        /// <c>Used</c>として届くためです。ここで見落とすと「入力が無いのに動いた」という
        /// 誤検出になります。
        /// </remarks>
        private static void NoteEvent(OmniInvariantViewFrameState frameState, Event current)
        {
            switch (current.type)
            {
                case EventType.MouseDown:
                {
                    frameState.InputSincePreviousFrame = true;
                    frameState.Dragging = true;
                    break;
                }
                case EventType.MouseDrag:
                {
                    frameState.InputSincePreviousFrame = true;
                    frameState.Dragging = true;
                    break;
                }
                case EventType.MouseUp:
                {
                    frameState.InputSincePreviousFrame = true;
                    frameState.Dragging = false;
                    break;
                }
                case EventType.ScrollWheel:
                case EventType.KeyDown:
                case EventType.KeyUp:
                case EventType.Used:
                {
                    frameState.InputSincePreviousFrame = true;
                    break;
                }
            }
        }

        /// <summary>直近の評価結果を取得します。</summary>
        internal static bool TryGetLastResult(OmniInvariantId id, out OmniInvariantResult result)
        {
            return LastResults.TryGetValue(id, out result);
        }

        /// <summary>ラッチされている破れの記録を取得します。</summary>
        internal static bool TryGetViolation(OmniInvariantId id, out OmniInvariantViolation violation)
        {
            return Violations.TryGetValue(id, out violation);
        }

        /// <summary>ラッチされている破れの種類数です。</summary>
        internal static int ViolationKindCount => Violations.Count;

        /// <summary>不変条件の表示名です。</summary>
        internal static string GetDisplayName(OmniInvariantId id)
        {
            switch (id)
            {
                case OmniInvariantId.PivotMirror:
                {
                    return OmniL10n.Tr("Coordinate match");
                }
                case OmniInvariantId.EyeEqualsWarpCenter:
                {
                    return OmniL10n.Tr("Eye = warp center");
                }
                case OmniInvariantId.CullingBoundsFollowsCamera:
                {
                    return OmniL10n.Tr("Culling bounds follow");
                }
                case OmniInvariantId.CameraRotationInvariant:
                {
                    return OmniL10n.Tr("Rotation invariant");
                }
                case OmniInvariantId.CameraDistanceClamped:
                {
                    return OmniL10n.Tr("cameraDistance limit");
                }
                case OmniInvariantId.ConflictingWriter:
                {
                    return OmniL10n.Tr("Sole writer");
                }
                case OmniInvariantId.InputlessCameraStability:
                {
                    return OmniL10n.Tr("Stable without input");
                }
                case OmniInvariantId.CameraMoveBounded:
                {
                    return OmniL10n.Tr("Move within bound");
                }
                case OmniInvariantId.PivotPathStableDuringDrag:
                {
                    return OmniL10n.Tr("Path stable while dragging");
                }
                case OmniInvariantId.SelectionClickApplied:
                {
                    return OmniL10n.Tr("Selection click applied");
                }
                case OmniInvariantId.SelectionOutlinePresented:
                {
                    return OmniL10n.Tr("Selection outline presented");
                }
                case OmniInvariantId.FocusFrameApplied:
                {
                    return OmniL10n.Tr("Focus frame applied");
                }
                case OmniInvariantId.BoundaryFaceEdgeAligned:
                {
                    return OmniL10n.Tr("Boundary face/edge aligned");
                }
                default:
                {
                    return id.ToString();
                }
            }
        }

        /// <summary>ラッチした破れと、初回ログの抑制状態を消去します。</summary>
        internal static void Clear()
        {
            Violations.Clear();
            LastResults.Clear();
            Logged.Clear();
            ViewFrameHistory.Clear();
            s_LastOutlineTarget = null;
            s_LastOutlineOutcome = OutlinePresentationOutcome.Presented;
            s_HasLastOutlinePresentation = false;
            s_SelectionClickAppliedRevision = 0;
            s_FocusFrameAppliedRevision = 0;
            s_FocusFrameAppliedSincePreviousFrame = false;
            s_ApproachFrameAppliedSincePreviousFrame = false;
            CancelDeferredViolationLogs();
        }

        /// <summary>
        /// 評価結果を反映します。破れていれば初回だけ全状態をラッチし、以降は件数を進めます。
        /// </summary>
        internal static void Record(OmniInvariantId id, OmniInvariantResult result, string context)
        {
            LastResults[id] = result;
            if (result.Ok)
            {
                return;
            }

            if (Violations.TryGetValue(id, out OmniInvariantViolation existing))
            {
                Violations[id] = existing.Increment();
                return;
            }

            Violations[id] = new OmniInvariantViolation(
                1, Time.renderedFrameCount, result.Detail, context);

            // 種類ごとに初回の1件だけ出します（このクラスのdoc参照）。
            if (OmniEditorSettings.instance.LogInvariantViolations && Logged.Add(id))
            {
                QueueViolationLog(OmniL10n.Tr(
                    "[Omni] Detected an invariant violation \"{0}\".\n  {1}\n  {2}\n" +
                    "  See the \"Invariants\" section of the Omni Debug overlay for the running count.",
                    GetDisplayName(id), result.Detail, context));
            }
        }

        private static void QueueViolationLog(string message)
        {
            PendingViolationLogs.Enqueue(message);
            if (s_ViolationLogFlushScheduled)
            {
                return;
            }

            s_ViolationLogFlushScheduled = true;
            EditorApplication.delayCall += FlushViolationLogs;
        }

        private static void FlushViolationLogs()
        {
            EditorApplication.delayCall -= FlushViolationLogs;
            s_ViolationLogFlushScheduled = false;
            while (PendingViolationLogs.Count > 0)
            {
                Debug.LogWarning(PendingViolationLogs.Dequeue());
            }
        }

        private static void CancelDeferredViolationLogs()
        {
            if (s_ViolationLogFlushScheduled)
            {
                EditorApplication.delayCall -= FlushViolationLogs;
                s_ViolationLogFlushScheduled = false;
            }

            PendingViolationLogs.Clear();
        }

        internal static void CancelDeferredViolationLogsForTesting()
        {
            CancelDeferredViolationLogs();
        }

        /// <summary>実クリックの確定結果をイベント駆動で記録します。</summary>
        internal static void NotifySelectionClickApplied(
            string outcome, string targetName, string failureStage)
        {
            s_SelectionClickAppliedRevision++;
            OmniInvariantResult result = string.Equals(
                    outcome, "Unavailable", StringComparison.Ordinal)
                ? OmniInvariantResult.Skip("Picker unavailable: " + failureStage)
                : OmniInvariantResult.Pass();
            Record(
                OmniInvariantId.SelectionClickApplied,
                result,
                $"outcome={outcome}, target={targetName}, picker={failureStage}");
        }

        /// <summary>輪郭の実描画結果をイベント駆動で記録します。</summary>
        /// <param name="targetProjectable">
        /// 選択対象の頂点が1つでもカメラ前方へ投影できた、または投影前の姿勢解決に失敗した場合はtrueです。
        /// 対象全体がカメラの背後・投影範囲外にあるときはfalseで、輪郭が出ないのが正しいため破れにしません。
        /// </param>
        internal static void NotifySelectionOutlinePresented(
            GameObject selected, int segmentCount, bool highDensity, bool targetProjectable = true,
            string missingReason = null)
        {
            OutlinePresentationOutcome outcome;
            if (segmentCount > 0)
            {
                outcome = OutlinePresentationOutcome.Presented;
            }
            else if (!targetProjectable)
            {
                outcome = OutlinePresentationOutcome.NotProjectable;
            }
            else
            {
                outcome = OutlinePresentationOutcome.Missing;
            }

            if (s_HasLastOutlinePresentation &&
                ReferenceEquals(s_LastOutlineTarget, selected) &&
                s_LastOutlineOutcome == outcome)
            {
                return;
            }

            s_LastOutlineTarget = selected;
            s_LastOutlineOutcome = outcome;
            s_HasLastOutlinePresentation = true;
            OmniInvariantResult result;
            if (outcome == OutlinePresentationOutcome.Presented)
            {
                result = OmniInvariantResult.Pass();
            }
            else if (outcome == OutlinePresentationOutcome.NotProjectable)
            {
                result = OmniInvariantResult.Skip(
                    "The selection is behind the camera or outside the Scene View projection.");
            }
            else
            {
                result = OmniInvariantResult.Fail("No outline segment reached the Scene View.");
            }
            Record(
                OmniInvariantId.SelectionOutlinePresented,
                result,
                $"target={(selected != null ? selected.name : "<null>")}, " +
                $"segments={segmentCount}, highDensity={highDensity}" +
                (string.IsNullOrEmpty(missingReason) ? string.Empty : ", reason=" + missingReason));
        }

        /// <summary>Fフォーカスの適用結果をイベント駆動で記録します。</summary>
        internal static void NotifyFocusFrameApplied(
            SceneView sceneView, UnityEngine.Object selected, bool framed, string detail)
        {
            s_FocusFrameAppliedRevision++;
            s_FocusFrameAppliedSincePreviousFrame |= framed;
            if (sceneView != null)
            {
                Scene activeScene = SceneManager.GetActiveScene();
                ulong activeSceneHandle = activeScene.IsValid()
                    ? activeScene.handle.GetRawData()
                    : 0UL;
                OmniInvariantViewFrameState frameState = ViewFrameHistory.GetOrCreate(
                    sceneView.GetEntityId(), activeSceneHandle);
                frameState.FocusFrameAppliedSincePreviousFrame |= framed;
                if (framed)
                {
                    // LookAt(..., instant:false)のsize→cameraDistance反映は複数Repaintへ
                    // またがります。固定回数を推測せず、同じView内の実収束を有限回だけ追います。
                    frameState.CameraConvergence.Begin(
                        OmniInvariantCameraConvergenceKind.Focus, EditorApplication.timeSinceStartup);
                }
            }
            Record(
                OmniInvariantId.FocusFrameApplied,
                framed ? OmniInvariantResult.Pass() : OmniInvariantResult.Fail(detail),
                $"target={(selected != null ? selected.name : "<null>")}, {detail}");
        }

        /// <summary>診断用に、軸ギズモのクリックを監視へ通知した累計回数を返します（UB-010）。</summary>
        internal static int OrientationGizmoNotifyCount { get; private set; }

        /// <summary>
        /// 軸ギズモ（Orientation Overlay）のクリックを、Unity標準の姿勢アニメーションの開始として
        /// このScene Viewだけの有限収束に記録します（UB-010）。アニメーションは入力イベント無しで
        /// 十数フレーム続くため、回転が止まるまで（上限は時間）「Stable without input」を判定しません。
        /// カメラの挙動は変えません。
        /// </summary>
        internal static void NotifyOrientationGizmoAnimationStarted(SceneView sceneView)
        {
            if (sceneView == null)
            {
                return;
            }

            OrientationGizmoNotifyCount++;

            Scene activeScene = SceneManager.GetActiveScene();
            ulong activeSceneHandle = activeScene.IsValid()
                ? activeScene.handle.GetRawData()
                : 0UL;
            OmniInvariantViewFrameState frameState = ViewFrameHistory.GetOrCreate(
                sceneView.GetEntityId(), activeSceneHandle);
            frameState.CameraConvergence.Begin(
                OmniInvariantCameraConvergenceKind.GizmoAnimation,
                EditorApplication.timeSinceStartup);
        }

        /// <summary>Scene Viewを生成しない値判定テスト向けの互換入口です。</summary>
        internal static void NotifyFocusFrameApplied(
            UnityEngine.Object selected, bool framed, string detail)
        {
            NotifyFocusFrameApplied(null, selected, framed, detail);
        }

        /// <summary>
        /// ホイール／Dollyの論理接近を、このScene Viewだけの意図した長距離移動として記録します。
        /// </summary>
        /// <remarks>
        /// 接近量は対象までの表面距離から決まるため、通常Orbitの「旋回半径の数倍」という上界を
        /// 正当に超えます。免除は次のRepaintで1回だけ消費し、別Viewへは流しません。
        /// </remarks>
        internal static void NotifyApproachFrameApplied(SceneView sceneView, string detail)
        {
            s_ApproachFrameAppliedSincePreviousFrame = true;
            if (sceneView == null)
            {
                return;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            ulong activeSceneHandle = activeScene.IsValid()
                ? activeScene.handle.GetRawData()
                : 0UL;
            OmniInvariantViewFrameState frameState = ViewFrameHistory.GetOrCreate(
                sceneView.GetEntityId(), activeSceneHandle);
            frameState.ApproachFrameAppliedSincePreviousFrame = true;
        }

        /// <summary>
        /// OmniのPan／Orbitジェスチャーが論理Eyeを書き換えたフレームに、アンカーまでの論理距離を記録します。
        /// </summary>
        /// <remarks>
        /// 自己中心Radialでは物理Pivotが視点の直前（cameraDistance）に置かれるため、Pivotまでの距離は
        /// 旋回半径を表しません。ジェスチャーが実際に基準とするアンカーまでの距離を移動上界の半径に使い、
        /// 遠方天体の周りの正当なOrbit／Panを「Move within bound」の破れにしません。
        /// 上界は半径比のままなので、半径の何倍もの跳躍（テレポート）は引き続き検出します。
        /// </remarks>
        internal static void NotifyGestureFrameApplied(
            SceneView sceneView, in Omni.Logical.Scalar anchorRadius)
        {
            if (sceneView == null || anchorRadius.IsNegative)
            {
                return;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            ulong activeSceneHandle = activeScene.IsValid()
                ? activeScene.handle.GetRawData()
                : 0UL;
            OmniInvariantViewFrameState frameState = ViewFrameHistory.GetOrCreate(
                sceneView.GetEntityId(), activeSceneHandle);
            if (!frameState.HasGestureAnchorRadiusSincePreviousFrame ||
                anchorRadius > frameState.GestureAnchorRadiusSincePreviousFrame)
            {
                frameState.GestureAnchorRadiusSincePreviousFrame = anchorRadius;
                frameState.HasGestureAnchorRadiusSincePreviousFrame = true;
            }
        }

        /// <summary>
        /// 移動上界に使う旋回半径を、Pivotまでの距離とOmniジェスチャーのアンカー距離の大きい方で決めます。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveCameraMoveOrbitRadius(
            in Omni.Logical.Scalar measuredPivotRadius, OmniInvariantViewFrameState frameState)
        {
            if (frameState != null &&
                frameState.HasGestureAnchorRadiusSincePreviousFrame &&
                frameState.GestureAnchorRadiusSincePreviousFrame > measuredPivotRadius)
            {
                return frameState.GestureAnchorRadiusSincePreviousFrame;
            }

            return measuredPivotRadius;
        }

        /// <summary>
        /// 検証fixture、Scene復元、Overlayの編集ナビゲーション（15°回転・1段接近・視点復元）、
        /// Overlayの論理「位置」「角度」欄の入力がScene View姿勢を直接置換した境界で、比較基準だけを破棄します。
        /// Overlayのボタン操作や欄への入力はScene ViewのIMGUI入力として届かないため、通知しないと
        /// 利用者が指示した即時の視点変更を「入力なしの移動」と誤判定します。
        /// </summary>
        /// <remarks>
        /// 違反ラッチは消しません。対象Viewの「前フレームとの差」だけを無効化するため、
        /// 他Viewの監視や、次に確立した基準からの実際の無入力移動は引き続き検出されます。
        /// </remarks>
        internal static void NotifyCameraDiscontinuity(SceneView sceneView, string detail)
        {
            if (sceneView == null)
            {
                return;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            ulong activeSceneHandle = activeScene.IsValid()
                ? activeScene.handle.GetRawData()
                : 0UL;
            ViewFrameHistory.GetOrCreate(
                sceneView.GetEntityId(), activeSceneHandle).ResetFrameHistory(
                    beginLifecycleConvergence: false);
        }

        /// <summary>境界面メッシュを再構築したときだけ、辺と同じ8隅かを記録します。</summary>
        internal static void NotifyBoundaryFaceEdgeAlignment(
            Vector3[] faceVertices, float limit)
        {
            float maximumError = 0.0f;
            bool valid = faceVertices != null && faceVertices.Length == 24 &&
                float.IsFinite(limit) && limit > 0.0f;
            if (valid)
            {
                for (int i = 0; i < faceVertices.Length; i++)
                {
                    Vector3 vertex = faceVertices[i];
                    maximumError = Mathf.Max(
                        maximumError,
                        Mathf.Abs(Mathf.Abs(vertex.x) - limit),
                        Mathf.Abs(Mathf.Abs(vertex.y) - limit),
                        Mathf.Abs(Mathf.Abs(vertex.z) - limit));
                }
            }

            valid &= maximumError <= 0.0f;
            Record(
                OmniInvariantId.BoundaryFaceEdgeAligned,
                valid
                    ? OmniInvariantResult.Pass()
                    : OmniInvariantResult.Fail("Boundary face vertices differ from edge corners."),
                $"vertices={faceVertices?.Length ?? 0}, limit={limit:G9}, " +
                $"maximumWorldError={maximumError:G9}m");
        }

        /// <summary>
        /// 物理ピボットが、正本からその経路の順写像で導ける値になっていることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前はここで<c>PivotWritePath != Native</c>を一律スキップしていました。しかし
        /// <b>テレポートが実際に起きるのは ObserverWarped と PinnedToOrigin の領域</b>であり、
        /// 主要な位置検査がちょうどそこで無効化されていました（設計監査のSC-3）。実機でも
        /// 原点距離1.2e7mの<c>far-idle</c>で「座標一致(経路=PinnedToOriginのためスキップ)」が
        /// 観測され、「破れなし」の表示がその領域について何も言えていないことが確認されています。
        /// </para>
        /// <para>
        /// 3経路はいずれも「正本から物理ピボットを作る順写像」そのものなので、経路ごとに
        /// <b>その順写像と突き合わせれば</b>スキップする必要がありません。特例の寄せ集めではなく、
        /// 「物理ピボットは正本の忠実な写像である」という1つの規則を経路ごとに具体化した形です。
        /// <list type="bullet">
        /// <item>Native: <c>pivot == 正本をUnity境界へ変換した値</c></item>
        /// <item>ObserverWarped: <c>pivot == TryResolveObserverModeGizmoPivot(正本)</c></item>
        /// <item>PinnedToOrigin: <c>pivot == Vector3.zero</c></item>
        /// </list>
        /// PinnedToOriginの検査には実績上の価値があります。「ピン留めのつもりなのに pivot が
        /// 原点にない」はUnity純正との綱引きが起きている状態そのもので、Pan入力が永久に
        /// 失われる不具合（コミット9cb90ba）はまさにその状態でした。
        /// </para>
        /// <para>
        /// <b>未吸収の差分があるフレームは除外します。</b><c>sceneView.pivot</c>が
        /// <c>LastUnityPivot</c>と異なるなら、我々が書いたあとUnity側が動かしていて、まだ
        /// <c>AbsorbViewportDelta</c>が整合させていません。その瞬間にこの不変条件の成立を
        /// 期待するのは誤りです。これは監視を甘くするための除外ではなく、
        /// 消費側が見ているのと同じ差分の有無をそのまま条件にしています。
        /// </para>
        /// </remarks>
        private static OmniInvariantResult EvaluatePivotMirror(SceneView sceneView)
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No state"));
            }

            if (sceneView.pivot != snapshot.LastUnityPivot)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Pending unabsorbed pivot delta"));
            }

            Omni.Logical.Position3 expected;
            switch (snapshot.PivotWritePath)
            {
                case Omni.Logical.SceneViewViewportController.PivotWritePath.Native:
                    expected = snapshot.Pivot;
                    break;

                case Omni.Logical.SceneViewViewportController.PivotWritePath.ObserverWarped:
                {
                    OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
                    if (viewState == null ||
                        !Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                            viewState, sceneView,
                            Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera),
                            snapshot.Pivot,
                            Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(sceneView),
                            out Vector3 observerPivot) ||
                        !Omni.Logical.Position3.TryFromFloat3(
                            new float3(observerPivot.x, observerPivot.y, observerPivot.z),
                            out expected))
                    {
                        return OmniInvariantResult.Skip(
                            OmniL10n.Tr("Cannot reproduce the observer-mode forward map"));
                    }

                    break;
                }

                case Omni.Logical.SceneViewViewportController.PivotWritePath.PinnedToOrigin:
                    expected = Omni.Logical.Position3.Zero;
                    break;

                case Omni.Logical.SceneViewViewportController.PivotWritePath.Unrepresentable:
                    // 正本をfloatで表せず直前のproxyを残した状態なので、順写像との一致は期待できません。
                    // 「まだ書いていない」とは別の理由として報告します（UB-017でNoneから分離）。
                    return OmniInvariantResult.Skip(
                        OmniL10n.Tr("The canonical pivot cannot be represented as a float proxy"));

                default:
                    return OmniInvariantResult.Skip(
                        OmniL10n.Tr("The pivot has not been written yet"));
            }

            return EvaluatePivotMirrorValues(expected, sceneView.pivot);
        }

        /// <summary>論理正本と物理pivotの一致を、Logical差分で判定します。</summary>
        internal static OmniInvariantResult EvaluatePivotMirrorValues(
            in Omni.Logical.Position3 logicalPivot, Vector3 pivot)
        {
            if (!Omni.Logical.Position3.TryFromFloat3(
                    new float3(pivot.x, pivot.y, pivot.z), out Omni.Logical.Position3 physicalPivot) ||
                !Omni.Logical.Position3.TryDifference(logicalPivot, physicalPivot, out Omni.Logical.Vector3 difference) ||
                !Omni.Logical.Vector3.TryLength(difference, out Omni.Logical.Scalar distance) ||
                !logicalPivot.TryToFloat3(out float3 physicalExpected))
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Cannot compare the logical pivot at the Unity boundary"));
            }

            Vector3 expected = new Vector3(
                physicalExpected.x, physicalExpected.y, physicalExpected.z);
            float tolerance = Mathf.Max(
                PivotMirrorToleranceMetres,
                ResolveFloat32Ulp(expected.magnitude));
            if (!Omni.Logical.Scalar.TryFromFloat(tolerance, out Omni.Logical.Scalar logicalTolerance))
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Cannot represent the physical pivot tolerance logically"));
            }

            if (distance > logicalTolerance)
            {
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "Source of truth and physical pivot are off by {0}m (tolerance {3:G4}m)\n" +
                    "Logical={1}\npivot={2}",
                    distance, logicalPivot, pivot, tolerance));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// 自己中心モードでは、目の位置がワープ中心と一致していることを確認します。
        /// </summary>
        /// <remarks>
        /// 自己中心モードは「目＝ワープ中心」が定義そのものです。ここがズレると、
        /// 対数ワープが方向を保存しなくなり、画面のシルエットが変形します（実機で確認済み）。
        /// 基準カメラ(Observer)モードでは目とワープ中心が離れているのが正常なので評価しません。
        /// </remarks>
        private static OmniInvariantResult EvaluateEyeEqualsWarpCenter(
            SceneView sceneView, OmniViewState viewState)
        {
            if (viewState.UseGameCameraAsWarpCenter)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Eye != center is normal in reference-camera mode"));
            }

            if (!Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                    sceneView.camera, out Omni.Logical.OmniWarpMode warpMode))
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Not rendered yet"));
            }

            if (warpMode.Identity)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Identity (no warp)"));
            }

            if (!Omni.Logical.OmniCullingDebug.TryGetLastFrameEyeOverride(
                    sceneView.camera, out Omni.Logical.OmniEyeOverride eyeOverride) ||
                !eyeOverride.Applied)
            {
                return OmniInvariantResult.Pass();
            }

            return OmniInvariantResult.Fail(OmniL10n.Tr(
                "Eye override put the eye {0:G4}m from the center\nCenter={1}\nEye={2}",
                eyeOverride.Distance, eyeOverride.WarpCenter, eyeOverride.EyeRenderPosition));
        }

        /// <summary>
        /// 上書き中のカリング用Boundsの中心が、描画カメラへ追従していることを確認します。
        /// </summary>
        /// <remarks>
        /// カメラ追従Boundsは「必ず描画機会を得られるようにする」ためのものなので、
        /// 中心がカメラから離れると、視点の向きだけで対象が錐台の内外を行き来します
        /// （実機で確認済み。0.5度の回転で12個の球が同時に消える不具合）。
        /// <b>上書きしていないときの<c>CullingBoundsCenter</c>は<c>Vector3.zero</c>です</b>
        /// （<c>LogicalRenderProxyRegistry.TryGetProxyDiagnostics</c>）。先に
        /// <c>BoundsOverridden</c>を見ないと、原点がそのまま巨大なズレとして誤検出されます。
        /// </remarks>
        private static OmniInvariantResult EvaluateCullingBoundsFollowsCamera(SceneView sceneView)
        {
            GameObject[] selected = Selection.gameObjects;
            if (selected == null || selected.Length == 0)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Nothing selected"));
            }

            Vector3 cameraPosition = sceneView.camera.transform.position;
            for (int i = 0; i < selected.Length; i++)
            {
                if (selected[i] == null ||
                    !selected[i].TryGetComponent(out Renderer renderer))
                {
                    continue;
                }

                if (!Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(
                        renderer, out Omni.Logical.RenderProxyDiagnostics diagnostics))
                {
                    continue;
                }

                OmniInvariantResult result = EvaluateCullingBoundsFollow(
                    diagnostics.BoundsOverridden, diagnostics.CullingBoundsCenter,
                    cameraPosition, selected[i].name);
                if (!result.Ok)
                {
                    return result;
                }
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// カリング用Boundsの中心がカメラへ追従しているかを、値だけで判定します。
        /// </summary>
        /// <remarks>
        /// <b><paramref name="boundsOverridden"/>がfalseのとき
        /// <paramref name="cullingBoundsCenter"/>は<c>Vector3.zero</c>です</b>
        /// （<c>LogicalRenderProxyRegistry.TryGetProxyDiagnostics</c>の仕様）。
        /// ここを先に見ないと、原点がそのまま巨大なズレとして誤検出されます。
        /// </remarks>
        internal static OmniInvariantResult EvaluateCullingBoundsFollow(
            bool boundsOverridden, Vector3 cullingBoundsCenter, Vector3 cameraPosition,
            string targetName)
        {
            if (!boundsOverridden)
            {
                return OmniInvariantResult.Pass();
            }

            float distance = Vector3.Distance(cullingBoundsCenter, cameraPosition);
            if (!float.IsFinite(distance) || distance > CullingBoundsFollowToleranceMetres)
            {
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "Bounds center of '{0}' is {1:G4}m from the camera\nCenter={2}\nCamera={3}",
                    targetName, distance, cullingBoundsCenter, cameraPosition));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// 純回転（カメラ位置が動かない見回し）で、論理カメラ位置が動かないことを確認します。
        /// </summary>
        /// <remarks>
        /// Unity純正の見回し(FPS Look)はカメラ位置を固定したままpivotを振ります。したがって
        /// 論理カメラ位置は不変でなければなりません。ここが破れると、視点を振っただけで
        /// 正本が実際の移動と無関係な方向へ押し出されます（実機で確認済み）。
        /// オービットはカメラ位置自体が動くため、この条件の対象外です。
        /// </remarks>
        private static OmniInvariantResult EvaluateCameraRotationInvariant(
            SceneView sceneView, bool flying, OmniInvariantViewFrameState frameState)
        {
            if (!frameState.HasPreviousFrame)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No previous frame"));
            }

            Vector3 cameraPosition = sceneView.camera.transform.position;
            if (Vector3.Distance(cameraPosition, frameState.PreviousCameraPosition) >
                StationaryCameraToleranceMetres)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Camera is moving (not a pure rotation)"));
            }

            if (Quaternion.Angle(sceneView.rotation, frameState.PreviousRotation) <= 0.0f)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Not rotating"));
            }

            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 current) ||
                !Omni.Logical.Position3.TryDifference(
                    current, frameState.PreviousPreciseCameraPosition,
                    out Omni.Logical.Vector3 difference))
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Cannot get the logical camera position"));
            }

            if (!Omni.Logical.Vector3.TryLength(difference, out Omni.Logical.Scalar moved))
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Cannot measure the logical camera movement"));
            }

            if (moved > CameraDriftToleranceMetres)
            {
                string suffix = flying
                    ? OmniL10n.Tr("(flying)")
                    : OmniL10n.Tr("(orbit/look-around)");
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "The logical camera position moved {0}m even though the camera position did not {1}",
                    moved, suffix));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// <c>cameraDistance</c>が表現限界の範囲内にクランプされていることを確認します。
        /// </summary>
        /// <remarks>
        /// <c>cameraDistance</c>は論理位置とは無関係なズーム設定由来の値ですが、
        /// 物理ピボットの表現可否判定に直接効きます。青天井に伸びると、論理位置が
        /// どれだけ安全でも表現不能と判定され、原点ピン留めの連鎖に入ります
        /// （実機で9.9e8まで育った記録があります）。
        /// </remarks>
        private static OmniInvariantResult EvaluateCameraDistanceClamped(SceneView sceneView)
        {
            if (!Omni.Logical.SceneViewViewportController.UsesVirtualViewport(sceneView))
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Virtual viewport disabled"));
            }

            float limit =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(sceneView) *
                Omni.Logical.SceneViewViewportController.CameraDistanceLimitTolerance;
            return EvaluateCameraDistanceValue(sceneView.cameraDistance, limit);
        }

        /// <summary><c>cameraDistance</c>が上限内かを値だけで判定します。</summary>
        internal static OmniInvariantResult EvaluateCameraDistanceValue(float distance, float limit)
        {
            if (!float.IsFinite(distance) || distance < 0f ||
                !float.IsFinite(limit) || limit <= 0f || distance > limit)
            {
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "cameraDistance exceeds the limit ({0:G6} > {1:G6})", distance, limit));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// <c>LogicalTransform</c>がTransformの唯一の書き手であることを確認します。
        /// </summary>
        /// <remarks>
        /// 全件走査は毎フレームには重いため、選択中の対象だけを見ます。
        /// 判定そのものは<c>LogicalTransform</c>側のウォッチドッグが既に行っており、
        /// ここはその結果をオーバーレイへ集約するだけです。
        /// </remarks>
        private static OmniInvariantResult EvaluateConflictingWriter()
        {
            GameObject[] selected = Selection.gameObjects;
            if (selected == null || selected.Length == 0)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Nothing selected"));
            }

            for (int i = 0; i < selected.Length; i++)
            {
                if (selected[i] == null ||
                    !selected[i].TryGetComponent(out Omni.Logical.Transform logical))
                {
                    continue;
                }

                if (logical.HasDetectedConflictingWriter)
                {
                    return OmniInvariantResult.Fail(OmniL10n.Tr(
                        "The Transform of '{0}' was written through a path other than SyncUnityTransform",
                        selected[i].name));
                }
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// 入力イベントが無いフレームでは、論理カメラ位置と回転が変化しないことを確認します。
        /// </summary>
        /// <remarks>
        /// 「入力していないのに位置が変わる」「静止しているのに振動する」という症状を直接捉えます。
        /// 自由飛行中はスキップします。WASDの入力は<c>Event</c>として届かず
        /// （<c>SceneNavigationInput</c>経由）、入力が無いように見えてカメラが正当に動くためです。
        /// </remarks>
        private static OmniInvariantResult EvaluateInputlessCameraStability(
            SceneView sceneView, bool flying, bool nativeInputRevisionAdvanced,
            OmniInvariantCameraConvergenceStatus cameraConvergence,
            OmniInvariantViewFrameState frameState)
        {
            if (!frameState.HasPreviousFrame)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No previous frame"));
            }

            if (flying)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Flying (WASD does not arrive as events)"));
            }

            OmniInvariantResult convergenceGate = EvaluateCameraConvergenceGateForTesting(
                cameraConvergence,
                cameraConvergence == OmniInvariantCameraConvergenceStatus.TimedOut
                    ? frameState.CameraConvergence.TimedOutKind
                    : frameState.CameraConvergence.Kind);
            if (!convergenceGate.Ok || convergenceGate.Skipped)
            {
                return convergenceGate;
            }

            if (frameState.FocusFrameAppliedSincePreviousFrame)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional F focus frame movement"));
            }

            if (frameState.ApproachFrameAppliedSincePreviousFrame)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional wheel/dolly approach movement"));
            }

            if (frameState.InputSincePreviousFrame || nativeInputRevisionAdvanced)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("Input arrived this frame"));
            }

            float rotationDelta = Quaternion.Angle(
                sceneView.rotation, frameState.PreviousRotation);

            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 current) ||
                !Omni.Logical.Position3.TryDifference(
                    current, frameState.PreviousPreciseCameraPosition,
                    out Omni.Logical.Vector3 difference) ||
                !Omni.Logical.Vector3.TryLength(difference, out Omni.Logical.Scalar moved))
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Cannot measure the logical camera movement"));
            }

            return EvaluateInputlessStabilityValues(rotationDelta, moved);
        }

        /// <summary>入力が無いフレームの安定性を、値だけで判定します。</summary>
        internal static OmniInvariantResult EvaluateInputlessStabilityValues(
            float rotationDeltaDegrees, in Omni.Logical.Scalar movedMetres)
        {
            if (!float.IsFinite(rotationDeltaDegrees) ||
                rotationDeltaDegrees > InputlessRotationToleranceDegrees)
            {
                return OmniInvariantResult.Fail(
                    OmniL10n.Tr(
                        "Rotation changed by {0:G4}° with no input",
                        rotationDeltaDegrees));
            }

            if (movedMetres.IsNegative || movedMetres > InputlessDriftToleranceMetres)
            {
                return OmniInvariantResult.Fail(
                    OmniL10n.Tr(
                        "Logical camera moved {0}m with no input", movedMetres));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// 1フレームの論理カメラ移動量が、旋回半径から導かれる上界を超えないことを確認します。
        /// </summary>
        /// <remarks>
        /// テレポートを「結果」ではなく「この入力量では起こり得ない変化」として検出するための
        /// 不変条件です。上界を旋回半径（カメラ⇔ピボットの論理距離）との比で取るため、
        /// 絶対スケールに依存せず、どの<c>PivotWritePath</c>でも同じ規則で判定できます。
        /// 自由飛行中はスキップします（速度段に上限が無いのが設計上の仕様のため）。
        /// </remarks>
        private static OmniInvariantResult EvaluateCameraMoveBounded(
            SceneView sceneView, bool flying,
            OmniInvariantCameraConvergenceStatus cameraConvergence,
            OmniInvariantViewFrameState frameState)
        {
            if (!frameState.HasPreviousFrame)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No previous frame"));
            }

            if (flying)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Flying (speed is unbounded by design)"));
            }

            if (cameraConvergence == OmniInvariantCameraConvergenceStatus.Settling)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Scene View camera is settling after an intentional operation"));
            }

            if (frameState.FocusFrameAppliedSincePreviousFrame)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional F focus frame movement"));
            }

            if (frameState.ApproachFrameAppliedSincePreviousFrame)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional wheel/dolly approach movement"));
            }

            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 current) ||
                !Omni.Logical.Position3.TryDifference(
                    current, frameState.PreviousPreciseCameraPosition,
                    out Omni.Logical.Vector3 difference) ||
                !Omni.Logical.Vector3.TryLength(difference, out Omni.Logical.Scalar moved) ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) ||
                !Omni.Logical.Position3.TryDifference(
                    current, snapshot.Pivot, out Omni.Logical.Vector3 toPivot) ||
                !Omni.Logical.Vector3.TryLength(toPivot, out Omni.Logical.Scalar radius) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    sceneView.cameraDistance, out Omni.Logical.Scalar cameraDistance))
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Cannot measure the logical camera movement"));
            }

            return EvaluateCameraMoveBoundedValues(
                frameState.FocusFrameAppliedSincePreviousFrame,
                frameState.ApproachFrameAppliedSincePreviousFrame,
                moved, ResolveCameraMoveOrbitRadius(radius, frameState), cameraDistance);
        }

        /// <summary>
        /// 初期化またはF後にUnityが遅延反映するScene View姿勢を、View単位で有限観測します。
        /// </summary>
        private static OmniInvariantCameraConvergenceStatus ObserveCameraConvergence(
            SceneView sceneView, bool flying, bool nativeInputRevisionAdvanced,
            OmniInvariantViewFrameState frameState)
        {
            OmniInvariantCameraConvergenceState convergence =
                frameState.CameraConvergence;
            if (!convergence.Active)
            {
                return convergence.Observe(false, false);
            }

            // 新しい明示操作が始まったら、古いF/初期化操作はカメラの所有権を失います。
            // F自身の入力revisionは同フレームの通知フラグで区別します。
            if (ShouldCancelCameraConvergenceForTesting(
                    convergence.Kind,
                    frameState.FocusFrameAppliedSincePreviousFrame,
                    frameState.InputSincePreviousFrame,
                    nativeInputRevisionAdvanced,
                    flying,
                    frameState.ApproachFrameAppliedSincePreviousFrame))
            {
                convergence.Reset();
                return OmniInvariantCameraConvergenceStatus.Inactive;
            }

            Omni.Logical.Scalar moved = Omni.Logical.Scalar.Zero;
            bool hasComparison = frameState.HasPreviousFrame &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 current) &&
                Omni.Logical.Position3.TryDifference(
                    current, frameState.PreviousPreciseCameraPosition,
                    out Omni.Logical.Vector3 difference) &&
                Omni.Logical.Vector3.TryLength(difference, out moved);
            if (!hasComparison)
            {
                return convergence.Observe(false, false);
            }

            float rotationDelta = Quaternion.Angle(
                sceneView.rotation, frameState.PreviousRotation);
            bool stable =
                EvaluateInputlessStabilityValues(rotationDelta, moved).Ok &&
                SettledFloatEquals(sceneView.size, frameState.PreviousSceneViewSize) &&
                SettledFloatEquals(
                    sceneView.cameraDistance, frameState.PreviousCameraDistance);
            return convergence.Observe(true, stable, EditorApplication.timeSinceStartup);
        }

        /// <summary>
        /// 遅延反映の所有者より新しいカメラ操作が始まったかを判定します。
        /// </summary>
        internal static bool ShouldCancelCameraConvergenceForTesting(
            OmniInvariantCameraConvergenceKind kind,
            bool focusFrameApplied,
            bool inputSincePreviousFrame,
            bool nativeInputRevisionAdvanced,
            bool flying,
            bool approachFrameApplied)
        {
            if (kind == OmniInvariantCameraConvergenceKind.None)
            {
                return false;
            }

            if (flying || approachFrameApplied)
            {
                return true;
            }

            // F自身のKeyDown/Used/revisionは、同じフレームに記録された適用通知で区別します。
            // それ以外の生Eventは初回revision基準が無くても新しい利用者操作として扱います。
            return !focusFrameApplied &&
                (inputSincePreviousFrame || nativeInputRevisionAdvanced);
        }

        /// <summary>有限収束中だけSkipし、上限へ達したら不変条件違反へ変換します。</summary>
        internal static OmniInvariantResult EvaluateCameraConvergenceGateForTesting(
            OmniInvariantCameraConvergenceStatus status,
            OmniInvariantCameraConvergenceKind kind)
        {
            if (status == OmniInvariantCameraConvergenceStatus.Settling)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr(
                    "Scene View camera is settling after {0}", kind));
            }

            if (status == OmniInvariantCameraConvergenceStatus.TimedOut &&
                (kind == OmniInvariantCameraConvergenceKind.Focus ||
                 kind == OmniInvariantCameraConvergenceKind.GizmoAnimation))
            {
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "Scene View camera did not converge after {0} within {1} seconds",
                    kind, OmniInvariantCameraConvergenceState.MaximumSettlingSecondsFor(kind)));
            }

            if (status == OmniInvariantCameraConvergenceStatus.TimedOut)
            {
                return OmniInvariantResult.Fail(OmniL10n.Tr(
                    "Scene View camera did not converge after {0} within {1} Repaints",
                    kind, OmniInvariantCameraConvergenceState.MaximumObservedRepaints));
            }

            return OmniInvariantResult.Pass();
        }

        private static bool SettledFloatEquals(float current, float previous)
        {
            if (!float.IsFinite(current) || !float.IsFinite(previous))
            {
                return false;
            }

            float magnitude = Mathf.Max(Mathf.Abs(current), Mathf.Abs(previous));
            float tolerance = Mathf.Max(1e-6f, magnitude * 1e-6f);
            return Mathf.Abs(current - previous) <= tolerance;
        }

        /// <summary>
        /// 1フレームの移動量が上界内かを、値だけで判定します。
        /// </summary>
        /// <remarks>
        /// 上界の式は<see cref="Omni.Logical.SceneViewViewportController.TryResolveCameraMoveBoundMetres"/>
        /// と共有します（正当なナビゲーションの1フレームの移動量は、カメラからピボットまでの
        /// 論理距離の数倍を超えないという同じ前提）。同じAbsorbViewportDeltaが検出だけでなく
        /// 実際の棄却にもこの式を使うため、2箇所で式が食い違わないようこちらへ一本化しました。
        /// </remarks>
        internal static OmniInvariantResult EvaluateCameraMoveBoundedValues(
            in Omni.Logical.Scalar movedMetres, in Omni.Logical.Scalar orbitRadiusMetres,
            in Omni.Logical.Scalar cameraDistance)
        {
            return EvaluateCameraMoveBoundedValues(
                false, movedMetres, orbitRadiusMetres, cameraDistance);
        }

        internal static OmniInvariantResult EvaluateCameraMoveBoundedValues(
            bool focusFrameApplied,
            in Omni.Logical.Scalar movedMetres, in Omni.Logical.Scalar orbitRadiusMetres,
            in Omni.Logical.Scalar cameraDistance)
        {
            return EvaluateCameraMoveBoundedValues(
                focusFrameApplied, false, movedMetres, orbitRadiusMetres, cameraDistance);
        }

        internal static OmniInvariantResult EvaluateCameraMoveBoundedValues(
            bool focusFrameApplied, bool approachFrameApplied,
            in Omni.Logical.Scalar movedMetres, in Omni.Logical.Scalar orbitRadiusMetres,
            in Omni.Logical.Scalar cameraDistance)
        {
            if (focusFrameApplied)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional F focus frame movement"));
            }

            if (approachFrameApplied)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Intentional wheel/dolly approach movement"));
            }

            if (movedMetres.IsNegative || orbitRadiusMetres.IsNegative ||
                cameraDistance.IsNegative ||
                !Omni.Logical.SceneViewViewportController.TryResolveCameraMoveBoundMetres(
                    orbitRadiusMetres, cameraDistance, out Omni.Logical.Scalar bound))
            {
                return OmniInvariantResult.Fail(
                    OmniL10n.Tr("Cannot resolve the logical camera movement bound"));
            }

            if (movedMetres > bound)
            {
                return OmniInvariantResult.Fail(
                    OmniL10n.Tr(
                        "Logical camera moved {0}m in one frame (bound {1}m)",
                        movedMetres, bound));
            }

            return OmniInvariantResult.Pass();
        }

        /// <summary>
        /// ドラッグ中に物理ピボットの書き込み経路が切り替わらないことを確認します。
        /// </summary>
        /// <remarks>
        /// <c>PivotWritePath</c>の切り替えは、順写像と逆写像が食い違う瞬間そのものです。
        /// 操作していないときの切り替えは正常な状態遷移なので破れとしません。
        /// ドラッグの最中に切り替わった場合だけ、テレポートの直接の前兆として記録します。
        /// </remarks>
        private static OmniInvariantResult EvaluatePivotPathStableDuringDrag(
            SceneView sceneView, OmniInvariantViewFrameState frameState)
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No state"));
            }

            if (!frameState.HasPreviousPivotWritePath)
            {
                return OmniInvariantResult.Skip(OmniL10n.Tr("No previous frame"));
            }

            bool directGesture =
                OmniSceneNavigationGestureRouter.IsGestureActive(sceneView);
            return EvaluatePivotPathStableValues(
                frameState.Dragging, directGesture,
                frameState.PreviousPivotWritePath, snapshot.PivotWritePath);
        }

        /// <summary>
        /// ドラッグ中の経路安定性を、論理正本の所有者も含めて判定します。
        /// </summary>
        /// <remarks>
        /// Navigatorが正本を直接書く間の経路切替は物理proxyのhandoffであり、
        /// Unity生差分を経路ごとに逆写像する従来のI5対象ではありません。
        /// </remarks>
        internal static OmniInvariantResult EvaluatePivotPathStableValues(
            bool dragging,
            bool directGesture,
            Omni.Logical.SceneViewViewportController.PivotWritePath previous,
            Omni.Logical.SceneViewViewportController.PivotWritePath current)
        {
            if (directGesture)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Direct logical Navigator gesture; proxy handoff is checked by pivot mirror"));
            }

            return EvaluatePivotPathStableValues(dragging, previous, current);
        }

        /// <summary>Unity生差分を吸収するドラッグ中の経路安定性を、値だけで判定します。</summary>
        internal static OmniInvariantResult EvaluatePivotPathStableValues(
            bool dragging,
            Omni.Logical.SceneViewViewportController.PivotWritePath previous,
            Omni.Logical.SceneViewViewportController.PivotWritePath current)
        {
            if (previous == current)
            {
                return OmniInvariantResult.Pass();
            }

            if (previous == Omni.Logical.SceneViewViewportController.PivotWritePath.None)
            {
                // Noneは「リロード後にまだ一度も物理ピボットを書いていない」状態です。そこからの最初の書き込みは
                // 経路の確立であり、2つの経路の間の切替ではありません。ドラッグ中に起きても破れにしません（UB-017）。
                // 表現不能で未確定にした状態はUnrepresentableとして区別されるので、そこからの変化は下で検出を続けます。
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("No pivot write path had been established yet: {0} → {1}", previous, current));
            }

            if (!dragging)
            {
                return OmniInvariantResult.Skip(
                    OmniL10n.Tr("Path changed while idle: {0} → {1}", previous, current));
            }

            return OmniInvariantResult.Fail(
                OmniL10n.Tr(
                    "Path switched mid-drag: {0} → {1}", previous, current));
        }

        /// <summary>破れをラッチするときに一緒に残す周辺状態です。</summary>
        private static string BuildContext(
            SceneView sceneView, OmniViewState viewState, bool flying)
        {
            string logical = OmniL10n.Tr("Failed to get Logical");
            if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 logicalCamera))
            {
                logical = OmniL10n.Tr("Logical={0}", logicalCamera);
            }

            string path = OmniL10n.Tr("Unknown path");
            if (Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                path = OmniL10n.Tr("path={0}", snapshot.PivotWritePath) +
                    (snapshot.PivotPinned ? OmniL10n.Tr("(pinned)") : string.Empty);
            }

            string centre = ResolveWarpCentreLabel(
                viewState.OverlayHidden,
                viewState.IsRadialSceneViewActive,
                viewState.UseGameCameraAsWarpCenter);
            return OmniL10n.Tr(
                "{0}\nUnity={1}\n{2} / {3}\ncameraDistance={4:G4} / flying={5} / frame={6}",
                logical, sceneView.camera.transform.position, path, centre,
                sceneView.cameraDistance, flying, Time.renderedFrameCount);
        }

        /// <summary>
        /// 破れの文脈に付ける、圧縮中心（Scene Viewの描画状態）の表示名を返します。
        /// </summary>
        /// <remarks>
        /// Scene View RadialはRadialCameraを選んだときだけ有効で、未選択・失効・Overlay非表示では
        /// 標準描画へ退避します。探索ON/OFF（<c>UseGameCameraAsWarpCenter</c>）だけで決めると、
        /// 標準描画の間も「自己中心」と表示され、警告を読んだ人が状態を取り違えます（UB-018）。
        /// </remarks>
        internal static string ResolveWarpCentreLabel(
            bool overlayHidden, bool radialActive, bool useGameCameraAsWarpCenter)
        {
            if (overlayHidden)
            {
                return OmniL10n.Tr("Standard rendering (no warp; overlay is hidden)");
            }

            if (!radialActive)
            {
                return OmniL10n.Tr("Standard rendering (no warp)");
            }

            if (useGameCameraAsWarpCenter)
            {
                return OmniL10n.Tr("reference camera");
            }
            else
            {
                return OmniL10n.Tr("self-centered");
            }
        }

        /// <summary>次フレームの比較に使う基準を取り直します。</summary>
        private static void CapturePreviousFrame(
            SceneView sceneView, OmniInvariantViewFrameState frameState)
        {
            frameState.PreviousRotation = sceneView.rotation;
            frameState.PreviousCameraPosition = sceneView.camera.transform.position;
            frameState.PreviousSceneViewSize = sceneView.size;
            frameState.PreviousCameraDistance = sceneView.cameraDistance;
            frameState.HasPreviousFrame =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out frameState.PreviousPreciseCameraPosition);

            frameState.HasPreviousPivotWritePath =
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot);
            if (frameState.HasPreviousPivotWritePath)
            {
                frameState.PreviousPivotWritePath = snapshot.PivotWritePath;
                frameState.PreviousNativeViewportInputRevision =
                    snapshot.NativeViewportInputRevision;
                frameState.HasPreviousNativeViewportInputRevision = true;
            }
            else
            {
                frameState.HasPreviousNativeViewportInputRevision = false;
            }

            // 入力の有無は「前回の評価から今回まで」の区間で見るため、評価し終えた時点で倒します。
            frameState.InputSincePreviousFrame = false;
            frameState.FocusFrameAppliedSincePreviousFrame = false;
            frameState.ApproachFrameAppliedSincePreviousFrame = false;
            frameState.HasGestureAnchorRadiusSincePreviousFrame = false;
            s_FocusFrameAppliedSincePreviousFrame = false;
            s_ApproachFrameAppliedSincePreviousFrame = false;
        }

        internal static void ResetTransientFrameStateForTesting()
        {
            ViewFrameHistory.ResetTransientFrameState();
            s_FocusFrameAppliedSincePreviousFrame = false;
            s_ApproachFrameAppliedSincePreviousFrame = false;
        }

        /// <summary>
        /// GUI Eventが別購読者でUsedへ変わっても、論理ビューポート正本の入力revisionから
        /// 前回Repaint以降の実入力を復元します。
        /// </summary>
        private static bool TryResolveNativeInputRevisionAdvanced(
            SceneView sceneView, OmniInvariantViewFrameState frameState)
        {
            return Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) &&
                HasNativeInputRevisionAdvancedForTesting(
                    frameState.HasPreviousNativeViewportInputRevision,
                    frameState.PreviousNativeViewportInputRevision,
                    snapshot.NativeViewportInputRevision);
        }

        internal static bool HasNativeInputRevisionAdvancedForTesting(
            bool hasPrevious, ulong previous, ulong current)
        {
            return hasPrevious && current != previous;
        }

        /// <summary>Unity境界で使う単精度の刻み幅を返します。</summary>
        private static float ResolveFloat32Ulp(float magnitude)
        {
            if (!float.IsFinite(magnitude) || magnitude <= 0f)
            {
                return 0f;
            }

            int bits = BitConverter.SingleToInt32Bits(magnitude);
            if (bits <= 0 || bits >= 0x7f7fffff)
            {
                return float.MaxValue;
            }

            float next = BitConverter.Int32BitsToSingle(bits + 1);
            float ulp = next - magnitude;
            return float.IsFinite(ulp) && ulp > 0f ? ulp : 0f;
        }
    }
}
