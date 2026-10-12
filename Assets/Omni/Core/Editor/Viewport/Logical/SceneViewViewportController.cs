using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using System.Reflection;
using Omni;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Localization;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Logical
{
    /// <summary>
    /// Scene Viewごとの仮想論理ピボットを管理します。
    /// <para>
    /// CameraCombinationVerificationでHierarchyから遠方のLogicalTransformを選択しても、
    /// グローバル座標原点・ゲームカメラ・選択状態を変更せずに、同じScene Viewだけを
    /// 論理位置へフォーカスさせるためのEditor専用コントローラーです。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static partial class SceneViewViewportController
    {
        /// <summary>
        /// <see cref="ApplyViewportPhysicalState"/>が直前に<c>sceneView.pivot</c>
        /// （<see cref="ViewportState.LastUnityPivot"/>）へ書き込んだ経路です。
        /// </summary>
        /// <remarks>
        /// <see cref="AbsorbViewportDelta"/>が次フレームの生差分をどう解釈すべきかを決めるために
        /// 使います。<see cref="Omni.Logical.OmniCullingDebug.NoteWarpMode"/>と同じ「決めた時点に記録する」
        /// パターンです。<see cref="ApplyViewportPhysicalState"/>の3分岐と、Overlay非表示へ切り替えたときの
        /// 物理ピボットの書き戻し（表現できれば<see cref="Native"/>、表現できなければ<see cref="Unrepresentable"/>）が設定します。
        /// </remarks>
        internal enum PivotWritePath
        {
            /// <summary>まだ一度も<see cref="ApplyViewportPhysicalState"/>が走っていません。</summary>
            None,

            /// <summary>素の変換（1:1恒等写像）で書かれました。</summary>
            Native,

            /// <summary>基準カメラ圧縮（<see cref="TryResolveObserverModeGizmoPivot"/>）で書かれました。</summary>
            ObserverWarped,

            /// <summary>表現不能で原点へピン留めされました。</summary>
            PinnedToOrigin,

            /// <summary>
            /// Overlay非表示（標準描画）へ切り替えたとき、正本がfloat有限範囲を超えてUnity座標へ表現できず、
            /// 直前の有限proxyを残して経路を未確定にしました。
            /// </summary>
            /// <remarks>
            /// 以前は<see cref="None"/>を流用していましたが、<see cref="None"/>（まだ一度も書いていない）と
            /// 区別できず、不変条件監視がリロード直後の最初の書き込みを「ドラッグ中の経路切替」と誤判定しました
            /// （UB-017）。既存値の整数を変えないよう末尾に置きます。
            /// </remarks>
            Unrepresentable,
        }

        /// <summary>Unity標準FPS飛行で保持中の移動キーを表すビットです。</summary>
        [Flags]
        private enum NativeFlightKeyMask
        {
            None = 0,
            Forward = 1 << 0,
            Backward = 1 << 1,
            Left = 1 << 2,
            Right = 1 << 3,
            Down = 1 << 4,
            Up = 1 << 5,
        }

        /// <summary>次Layoutへ持ち越すUnity標準視点入力の発生源です。</summary>
        [Flags]
        private enum NativeViewportInputKind
        {
            None = 0,
            Pointer = 1 << 0,
            FlightKey = 1 << 1,
            Verification = 1 << 2,
            PointerTranslation = 1 << 3,
        }

        /// <summary>
        /// ObserverWarped の圧縮proxy差分を正本へ吸収しなかった理由です。
        /// </summary>
        /// <remarks>
        /// 圧縮空間のnative差分は局所逆ヤコビアンの適用域とfloat32の分解能の両方を満たす
        /// 場合だけ意味を持ちます。拒否は入力を1:1で加算する代替ではなく、正本からproxyを
        /// 再同期するfail-openです。従って理由を記録しないと「入力が無視された」のか
        /// 「数値的に安全ではなかった」のかを診断できません。
        /// </remarks>
        internal enum ObserverWarpedDeltaRejectionReason
        {
            None,
            InvalidInput,
            RadialStepOutsideLocalRegion,
            TangentialStepOutsideLocalRegion,
            ProxyFloatResolutionInsufficient,
            InverseJacobianUnavailable,
        }

        private sealed partial class ViewportState
        {
            /// <summary>
            /// Unityの物理pivotへ対応する論理proxyです。cameraDistanceの超過分を保持できるため、
            /// 選択対象そのものの注視点とは限りません。
            /// </summary>
            internal Omni.Logical.Position3 Pivot;

            /// <summary>
            /// オービット・F・ホイールが共有する意味上の注視点です。
            /// cameraDistanceを物理proxyへ縮めても移動しません。
            /// </summary>
            internal Omni.Logical.Position3 FocusPivot;
            // CameraCombinationVerificationの極小Orbit専用。一時表示Eyeはpivot往復でも再量子化しません。
            internal bool HasOrbitPresentation;
            internal Omni.Logical.Position3 OrbitPresentationEye;
            internal double3 OrbitPresentationResidual;
            internal global::UnityEngine.Quaternion OrbitPresentationRotation;
            internal global::UnityEngine.Vector3 LastUnityPivot;

            /// <summary>
            /// <see cref="LastUnityPivot"/>を書いたときの<c>physicalCameraOffset</c>です。
            /// </summary>
            /// <remarks>
            /// <b>この2つは必ず同時に書きます</b>（<see cref="RecordViewBasis"/>）。片方だけ更新すると、
            /// 次の差分吸収が「pivotの変化」と「オフセットの変化」を分離できなくなります。
            /// Unity純正のFPS Lookはカメラ位置を固定したままpivotを
            /// <c>カメラ位置 + rotation*forward*cameraDistance</c>へ振り回すため、この分離が無いと
            /// 見回しただけの<c>pivot</c>の揺れを実際の移動として吸収してしまいます。
            /// </remarks>
            internal global::UnityEngine.Vector3 LastPhysicalCameraOffset;

            /// <summary>
            /// <see cref="LastUnityPivot"/>を最後に書いた経路です。<see cref="PivotWritePath"/>のdoc参照。
            /// </summary>
            internal PivotWritePath PivotWritePath;

            internal bool Initialized;
            internal bool PrecisionGuaranteed;
            internal bool FloatFallbackActive;
            internal UnityEngine.Object LastFramedTarget;
            internal OmniNavigationSelectionStableIdentity LastFramedStableIdentity;
            internal bool NearFrameApplied;
            internal bool NativeGizmoVisibilityCaptured;
            internal bool NativeGizmosVisible;

            /// <summary>
            /// 直前のフレームで論理ピボットを物理ピボットへ変換できず、
            /// <c>sceneView.pivot</c>を原点へピン留めしたかどうかです。
            /// </summary>
            /// <remarks>
            /// ピン留めすると<see cref="LastUnityPivot"/>も0になりますが、次のフレームでUnityは
            /// <c>sceneView.pivot</c>を0でない値へ書き戻します（FPS Lookはカメラ位置を固定したまま
            /// ピボットを<c>カメラ位置 + rotation*forward*cameraDistance</c>へ動かすため）。
            /// その状態で差分吸収を行うと<c>delta = currentPivot - 0 = currentPivot</c>となり、
            /// <b>差分ではなく絶対座標</b>が正本へ加算されます。<c>cameraDistance</c>が大きいほど
            /// 加算量も大きくなり、回転しているだけで正本が押し出され、ますます表現できなくなって
            /// ピン留めが続くという正のフィードバックになります（実機で確認済みの不具合）。
            /// このフラグが立っている間は差分を採用せず、基準だけ取り直します。
            /// <para>
            /// <b>ネイティブ飛行中（<see cref="IsNativeFlying"/>）は、この再構築自体を
            /// 毎フレーム行いません。</b>飛行中に毎フレーム<c>sceneView.pivot</c>を強制すると、
            /// Unity自身のFPS Look（同じく毎フレームpivotを書き換える）と綱引きになります。
            /// 具体的には、ピン留めのたびに「直後の1フレームだけ破棄」のはずの
            /// <see cref="PivotJustReset"/>が飛行が続く限り毎フレーム再発し続け、
            /// 正本を二度と動かせなくなる永久デッドロックになります（実機で確認済み。詳細は
            /// <see cref="PivotJustReset"/>参照）。飛行中はUnityのfloatピボットを自由に動かせるよう
            /// 委ね、正本への差分吸収（回転オフセット分離込み）だけを続けます。飛行が終わった
            /// フレームで初めて再構築（ピン留め判定含む）が走ります。
            /// </para>
            /// <para>
            /// <b>非仮想ビューポート（<c>useVirtualViewport==false</c>）の分岐でも必ず下ろします。</b>
            /// この分岐は<c>sceneView.pivot</c>を一切書き換えないため、ピン留めという概念自体が
            /// 存在しません。ここで下ろさないと、仮想ビューポートが一時的に無効化された間に
            /// ネイティブ飛行（Unity標準のRMB+WASD）で実際に移動しても、フラグが立ったままの間は
            /// 正本（<see cref="Pivot"/>）が凍結し続け、のちに仮想ビューポートが再び有効化
            /// された瞬間、その古い正本から物理ピボットを再構築して現在位置を上書きします。
            /// 「移動して見えるのに、ある瞬間に開始位置へ戻る」という不具合として実機で確認済みです。
            /// </para>
            /// </remarks>
            internal bool PivotPinned;

            /// <summary>
            /// 直前のフレームで<see cref="ApplyViewportPhysicalState"/>が表現不能と判定し、
            /// <c>sceneView.pivot</c>を原点へピン留めしたばかりかどうかです。
            /// </summary>
            /// <remarks>
            /// <see cref="PivotPinned"/>とは別に持ちます。<see cref="PivotPinned"/>は
            /// 「今まさにピン留め中か」という継続的な状態（ピン留めが続く限りtrueのまま）で、
            /// ギズモ抑止等に使います。一方こちらは「直後の1フレームだけ差分を破棄すべきか」という
            /// 単発の合図です。差分吸収側は読んだら即座にfalseへ消費します。
            /// <para>
            /// <b>この「1回だけ」という前提は、ネイティブ飛行中に再構築自体を止めていることで
            /// 初めて成立します。</b>もし飛行中も毎フレーム<see cref="ApplyViewportPhysicalState"/>を
            /// 呼び続けると、正本が表現不能である限り毎フレームこのフラグが再び立ち、
            /// 「1回だけ破棄」のつもりが「破棄され続ける」に変わって、正本を二度と動かせなくなります
            /// （実機で確認済みの不具合。安全域を一度超えると、引き返す方向へ飛んでもLogicalPivotが
            /// 凍結したままになり、見た目上はUnityのネイティブ飛行がピボットを動かし、この機能が
            /// 毎フレーム0へ強制的に書き戻す綱引きになる）。飛行が終わったフレームで初めて
            /// <see cref="ApplyViewportPhysicalState"/>が呼ばれ、そのときに1回だけ立ち、
            /// 次のフレームで1回だけ消費されます。
            /// </para>
            /// </remarks>
            internal bool PivotJustReset;

            /// <summary>
            /// ObserverWarped の物理proxyを正本から書き直した後、入力を伴わない
            /// <c>sceneView.pivot</c>の変化を基底同期として扱うかどうかです。
            /// </summary>
            /// <remarks>
            /// Unityは遠方のfloat pivotをsetter直後のLayout/Repaintで量子化し直すことがあります。
            /// その差分はユーザーの移動ではないため、深い対数域の逆ヤコビアンへ入れると論理正本が
            /// 桁違いに発散します。実入力を観測したフレームだけこの状態を外し、通常の差分吸収を
            /// 行います。入力なしの間は何回量子化されても基底だけを更新するため、単発のタイミングに
            /// 依存せず、アイドル時に再描画や正本の書き換えを発生させません。
            /// </remarks>
            internal bool ObserverWarpedBasisSyncPending;

            /// <summary>
            /// 局所性またはfloat分解能を満たさず、ObserverWarpedのnative差分をfail-openした回数です。
            /// </summary>
            internal int ObserverWarpedRejectedDeltaCount;

            /// <summary>直近のObserverWarped native差分を拒否した理由です。</summary>
            internal ObserverWarpedDeltaRejectionReason LastObserverWarpedDeltaRejection;

            /// <summary>
            /// 直近のLayout以降に、Unity標準の視点操作を示す入力を受け取ったかどうかです。
            /// </summary>
            /// <remarks>
            /// Scene Viewのpivot反映は入力イベントより後、次のLayoutで観測されるため、ここで
            /// 入力の意味論だけを保持します。<see cref="AbsorbViewportDelta"/>が読んだら消費します。
            /// </remarks>
            internal bool NativeViewportInputPending;

            /// <summary>
            /// Omni自身が物理<c>sceneView.pivot</c>を書き戻している間だけtrueです。
            /// UnityはsetterからScene GUIコールバックを同期発火することがあるため、その再入を
            /// ユーザー操作として正本へ吸収しないために使います。
            /// </summary>
            internal bool ApplyingPhysicalState;

            /// <summary>
            /// <see cref="NativeViewportInputPending"/>の発生源です。InputBridgeがUnity標準のFPS
            /// 並進を抑止した<see cref="OmniFreeFlightDriver.FreeFlightFrameResult.ObserveNative"/>
            /// ではFlightKeyだけを破棄し、MMB/Scroll等の実際に標準pivotを動かせる入力は保持します。
            /// </summary>
            internal NativeViewportInputKind NativeViewportInputKindsPending;
            internal NativeViewportInputKind LastNativeViewportInputKind;

            // Scene View callbackごとの単調revisionです。Observer proxyを書いた前の保留入力と、
            // 同じGUIイベントで開始された実入力を区別するためだけに使います。
            internal ulong SceneGuiEventRevision;
            internal bool IsHandlingSceneGuiCallback;
            internal ulong NativeViewportInputRevision;
            internal ulong NativeViewportInputSceneGuiEventRevision;
            internal ulong ObserverWarpedBasisInputRevision;
            internal ulong ObserverWarpedBasisSceneGuiEventRevision;

            /// <summary>
            /// InputBridgeが利用不能なNativeFallbackでも継続する、実際に押下中のFPS移動キーです。
            /// </summary>
            /// <remarks>
            /// <c>KeyDown</c>は最初のLayoutに一度しか届かないため、これを持たないと保持入力の
            /// 2フレーム目以降をObserver proxyの無入力丸めとして捨ててしまいます。KeyUp、RMB離し、
            /// またはFPSモード解除で必ず下ろします。
            /// </remarks>
            internal NativeFlightKeyMask NativeFlightKeysHeld;

            /// <summary>
            /// 直近のGPU描画（<see cref="ResolveRenderContext"/>のGPU描画経路からの呼び出し）で
            /// 実際に使われた視点基準です。<see cref="GetLastRenderedContext"/>参照。
            /// </summary>
            internal Omni.Logical.SceneViewRenderContext LastRenderedContext;
        }

        private static readonly Dictionary<EntityId, ViewportState> States = new();
        // Unity 6.6では選択アウトライン設定が AnnotationUtility の内部・共有設定です。
        // 公開APIが無いため、存在を確認した場合だけ反射で退避・復元します。
        private static readonly PropertyInfo SelectionOutlineProperty = typeof(SceneView).Assembly
            .GetType("UnityEditor.AnnotationUtility")
            ?.GetProperty("showSelectionOutline", BindingFlags.Static | BindingFlags.NonPublic);
        private static bool s_SelectionOutlineVisible;
        private static bool s_SelectionOutlineCaptured;
        private static bool s_DefaultTransformToolsHidden;
        private static bool s_DefaultTransformToolsHiddenCaptured;
        private static double s_NextViewportReconstructionDiagnosticTime;
        private static string s_LastFocusKeyDiagnostic = "not-observed";

        /// <summary>Unity標準のFrame Selectedが送るコマンド名です（UnityEditor.EventCommandNamesはinternal）。</summary>
        private const string FrameSelectedCommandName = "FrameSelected";
        private static bool s_FocusKeyInvocationActive;
        private static bool s_FocusKeyInvocationResetScheduled;

        /// <summary>Hierarchyの1回の物理ダブルクリックに対応する保留フレーミングです。</summary>
        private sealed class HierarchyFocusGesture
        {
            internal UnityEngine.Object Target;
            internal OmniNavigationSelectionStableIdentity StableIdentity;
            internal SceneView SceneView;
            internal ulong SceneHandle;
            internal bool Completed;
        }

        private static HierarchyFocusGesture s_HierarchyFocusGesture;
        private static bool s_HierarchyFocusFallbackScheduled;
        private static bool s_HierarchyFocusReleaseScheduled;
        private static int s_HierarchyDoubleClickObservedRevision;
        private static readonly HashSet<HierarchyView> NewHierarchyViews = new();
        private static string s_LastHierarchyPointerDiagnostic = "not-observed";

        internal static string LastFocusKeyDiagnostic => s_LastFocusKeyDiagnostic;
        internal static string LastHierarchyPointerDiagnostic => s_LastHierarchyPointerDiagnostic;
        internal static int AttachedHierarchyViewsCount => NewHierarchyViews.Count;
        internal static int HierarchyDoubleClickObservedRevision =>
            s_HierarchyDoubleClickObservedRevision;

        static SceneViewViewportController()
        {
            s_NativeFlightEndSubscribed = OmniNativeFlightStepBridge.TrySubscribe(CompleteNativeFlightStep);
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemGui;
            Selection.selectionChanged += RefreshRadialSelectionGuards;
            Selection.selectionChanged += SynchronizeNewHierarchyWindows;
            EditorApplication.delayCall += SynchronizeNewHierarchyWindows;
            HierarchyWindow.BindView += OnNewHierarchyBindView;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing += OnSceneClosing;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting += Dispose;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>
        /// 視点を動かす入力（MMB/RMB/Alt+LMBのドラッグ、ホイール、F・Frame Selected）かを返します。
        /// Q/W/E/R/Tなどのツール切替キーは視点操作ではないので含めません。
        /// </summary>
        internal static bool IsSourceSyncNavigationInput(Event current)
        {
            switch (current.type)
            {
                case EventType.ScrollWheel:
                    return true;
                case EventType.MouseDown:
                case EventType.MouseDrag:
                case EventType.MouseUp:
                    return current.button == 1 || current.button == 2 || (current.button == 0 && current.alt);
                case EventType.KeyDown:
                    return current.keyCode == KeyCode.F && !current.control && !current.command;
                default:
                    return ShouldHandleFrameSelectedCommandForTesting(current.type, current.commandName);
            }
        }

        private const double SourceSyncLockNoticeSeconds = 3.0;
        private static GUIStyle s_SourceSyncLockNoticeStyle;

        private static void NotifySourceSyncLocked(SceneView sceneView, OmniViewState viewState, Event current)
        {
            // ドラッグ中は通知を延長せず、操作の開始（MouseDown・ホイール・キー・コマンド）だけ通知します。
            if (current.type == EventType.MouseDrag || current.type == EventType.MouseUp)
            {
                return;
            }

            viewState.SourceSyncLockNoticeUntil =
                EditorApplication.timeSinceStartup + SourceSyncLockNoticeSeconds;
            sceneView.Repaint();
        }

        /// <summary>
        /// 視点が固定されて動かせない理由を、Scene Viewの中央へ大きく折り返して表示します
        /// （標準のShowNotificationは小さく1行に収まらないため使いません）。
        /// </summary>
        private static void DrawSourceSyncLockNotice(SceneView sceneView, OmniViewState viewState)
        {
            if (EditorApplication.timeSinceStartup >= viewState.SourceSyncLockNoticeUntil)
            {
                return;
            }

            if (s_SourceSyncLockNoticeStyle == null)
            {
                s_SourceSyncLockNoticeStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 22,
                    wordWrap = true,
                    alignment = TextAnchor.MiddleCenter,
                    richText = false,
                    padding = new RectOffset(24, 24, 18, 18),
                };
                s_SourceSyncLockNoticeStyle.normal.textColor = Color.white;
            }

            Rect view = sceneView.position;
            float width = Mathf.Clamp(view.width * 0.8f, 240f, 900f);
            var content = new GUIContent(OmniViewState.SourceSyncLockedMessage);
            float height = s_SourceSyncLockNoticeStyle.CalcHeight(content, width);
            var rect = new Rect((view.width - width) * 0.5f, (view.height - height) * 0.35f, width, height);

            Handles.BeginGUI();
            var previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.92f);
            GUI.Box(rect, content, s_SourceSyncLockNoticeStyle);
            GUI.backgroundColor = previous;
            Handles.EndGUI();

            // 表示期限が切れるまで再描画し、期限後に確実に消す。
            sceneView.Repaint();
        }

        /// <summary>Unity標準のFrame SelectedがFを消費する前に論理Fを確定します。</summary>
        private static void OnBeforeSceneGui(SceneView sceneView)
        {
            OmniViewState viewState =
                sceneView != null ? OmniViewStateRegistry.GetOrCreate(sceneView) : null;
            // 基準カメラ喪失時は別カメラを自動採用せず、このGUIイベントの
            // すべての処理に先立って未選択へ状態を収束させる。
            // 描画側はこの前のフレームから既にUnity標準表示へ即時退避している。
            WarpCameraSelection.NormalizeInvalidReference(viewState);
            SynchronizeNativeEditingProjection(sceneView);
            Event current = Event.current;
            RecordFocusKeyDiagnostic("beforeSceneGui", sceneView, current);

            // 設定元カメラへ「絶対位置と角度を同期」している間は視点が毎フレーム上書きされるため、
            // 視点操作の入力を受け付けず、動かせない理由を通知します。
            if (sceneView != null && viewState != null && current != null &&
                IsSourceSyncNavigationInput(current) && viewState.IsSourceSyncLocked)
            {
                NotifySourceSyncLocked(sceneView, viewState, current);
                current.Use();
                return;
            }

            // Hierarchy上のF、Edit > Frame Selected、Hierarchyのダブルクリックは、Unity標準の
            // FrameSelectedMenuItem／FrameLastActiveSceneViewからScene Viewへ"FrameSelected"コマンドとして
            // 届きます（Scene Viewにキーボードフォーカスがなくても届く）。標準のCommandsGUIは
            // duringSceneGuiの後でfloat Boundsへフレーミングし、仮想論理視点へ反映されないため、
            // ここで論理Fへ置き換えます。標準描画でもUnity標準のフレーミングは物理pivotを一度に大きく動かし、
            // AbsorbViewportDeltaがその差分を拒否して正本が取り残されるため、同じく論理Fへ置き換えます（UB-044）。
            if (sceneView != null &&
                current != null &&
                ShouldHandleFrameSelectedCommandForTesting(current.type, current.commandName))
            {
                // Hierarchyのダブルクリックは、このコマンドが選択確定前に届く場合や、同じ
                // Editorイベントの入力ラッチに阻まれる場合があります。そのジェスチャーを
                // 先に照合し、成功時だけ完了済みにしてdelayCall側との二重適用を防ぎます。
                if (TryHandleHierarchyFrameSelected(
                        sceneView,
                        Selection.activeObject,
                        () => !IsNativeFlying(sceneView) &&
                            TryBeginFocusKeyInvocationForTesting(),
                        FocusSelection))
                {
                    current.Use();
                    return;
                }

                // F、Hierarchy上のF、メニューなど、Hierarchyダブルクリック以外の既存契約です。
                if (!IsNativeFlying(sceneView) && TryBeginFocusKeyInvocationForTesting())
                {
                    if (FocusSelection(sceneView))
                    {
                        current.Use();
                    }

                    return;
                }
            }
            if (OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting &&
                current != null &&
                current.type != EventType.Layout &&
                current.type != EventType.Repaint &&
                current.type != EventType.MouseMove)
            {
                Debug.Log(
                    "[SceneViewLogicalViewportController][DIAG] beforeSceneGui " +
                    $"type={current.type} rawType={current.rawType} button={current.button} " +
                    $"alt={current.alt} pos={current.mousePosition} " +
                    $"focusedWindow={(EditorWindow.focusedWindow != null ? EditorWindow.focusedWindow.GetType().Name : "<none>")} " +
                    $"hotControl={GUIUtility.hotControl}");
            }

            // Scene切替直後の最初のMouseDownも取り逃さないよう、標準処理前に記録します。
            // ここでEvent.Use()するとUnityはRMB clickと判定してnative popupを開くため、
            // 姿勢の確定・適用はduringSceneGui側で行い、ここではイベントを消費しません。
            if (sceneView != null)
            {
                OmniSpaceLookDriver.ObserveBeforeSceneGui(sceneView, viewState);
                bool handled = OmniSceneNavigationGestureRouter.TryHandleSceneGui(
                    sceneView, viewState, capturePanOnly: true);
                if (!handled &&
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(
                        sceneView, viewState) ==
                        OmniNavigationPanPolicy.CameraRelativeNative &&
                    current != null &&
                    (current.type == EventType.MouseDown ||
                     current.type == EventType.MouseDrag ||
                     current.type == EventType.MouseUp) &&
                    current.button == 2)
                {
                    // Unityが標準Panとして消費する前に入力の意味だけを記録します。
                    // 実際の物理pivot差分は次Layoutで既存proxy吸収経路が同期します。
                    RecordNativeViewportManipulation(sceneView, current);
                }
            }

            if (sceneView == null ||
                !ShouldHandleFocusKeyForTesting(
                    current, EditorGUIUtility.editingTextField, GUIUtility.hotControl) ||
                !ReferenceEquals(EditorWindow.focusedWindow, sceneView) ||
                IsNativeFlying(sceneView) || OmniEditingShortcuts.IsTextInputFocused(sceneView) ||
                !UsesVirtualViewport(sceneView) ||
                !TryBeginFocusKeyInvocationForTesting())
            {
                return;
            }

            if (FocusSelection(sceneView))
            {
                current.Use();
            }
        }

        /// <summary>
        /// Unity 6ではFがScene GUIへ届く前にShortcut Managerで消費されるため、Scene View
        /// コンテキストの正式なShortcut入口から同じ論理フレーミングへ接続します。
        /// </summary>
        [Shortcut("Omni/Frame Logical Selection", typeof(SceneView), KeyCode.F)]
        private static void FrameSelectionShortcut(ShortcutArguments arguments)
        {
            SceneView sceneView = arguments.context as SceneView ?? SceneView.lastActiveSceneView;
            if (sceneView == null ||
                !ReferenceEquals(EditorWindow.focusedWindow, sceneView) ||
                EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0 ||
                IsNativeFlying(sceneView) || OmniEditingShortcuts.IsTextInputFocused(sceneView))
            {
                return;
            }

            // Scene View文脈のこのショートカットは、同じFのUnity標準（全体の
            // Frame Selected in Window under Cursor）より優先されます。標準描画でも論理Fで正本を先に書きます
            // （UB-042: 標準描画でFが効かなかった、UB-044: Unity標準の大きな移動が正本へ入らなかった）。
            if (!TryBeginFocusKeyInvocationForTesting())
            {
                return;
            }

            s_LastFocusKeyDiagnostic =
                $"stage=shortcut, focused=true, " +
                $"keyboard={GUIUtility.keyboardControl}, hot={GUIUtility.hotControl}";
            FocusSelection(sceneView);
        }

        /// <summary>
        /// 描画中のCameraに対応する仮想論理視点を取得します。
        /// </summary>
        /// <remarks>
        /// <b>GPU描画経路（<see cref="RadialGlobalRenderSystem.SceneViewContextProvider"/>
        /// への登録先）専用です。</b> duringSceneGui側のCPU描画（グリッド・選択輪郭・対数側
        /// Transformギズモ）からは呼ばないでください。<see cref="GetLastRenderedContext"/>を
        /// 使ってください。理由は同メソッドのdocを参照。
        /// </remarks>
        internal static Omni.Logical.SceneViewRenderContext ResolveRenderContext(Camera camera)
        {
            if (!TryFindSceneView(camera, out SceneView sceneView) ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return Omni.Logical.SceneViewRenderContext.None;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            // 標準Scene Viewは保存済みTransformスナップショットをそのまま表示します。
            // 仮想論理ピボットはRadial表示（および比較表示）のカメラ単位データだけです。
            if (camera.orthographic || !UsesVirtualViewport(viewState))
            {
                return Omni.Logical.SceneViewRenderContext.None;
            }

            SynchronizeNativeEditingProjection(sceneView);
            Omni.Logical.Position3 renderPivot=state.Pivot;
            global::UnityEngine.Vector3 pendingDelta=sceneView.pivot-state.LastUnityPivot;
            // ObserverWarpedのpending差分は圧縮proxy上の値です。Layoutで安全性を検証して
            // LogicalPivotへコミットするまで、これを1:1の論理メートルとしてGPUへ渡してはいけない。
            // 拒否される50m級入力が一描画だけでも原点基準の50 logical mとして見えると、A→B→Aで
            // 視点状態が混線したように見えるため、Observer経路は常に確定済み正本だけを描画する。
            if (state.PivotWritePath != PivotWritePath.ObserverWarped &&
                pendingDelta!=global::UnityEngine.Vector3.zero &&
                TryAddUnityDelta(renderPivot,pendingDelta,out Omni.Logical.Position3 moved))
            {
                renderPivot=moved;
            }

            if (!TryAddUnityDelta(renderPivot, GetPhysicalCameraOffset(sceneView), out var renderEye))
                return Omni.Logical.SceneViewRenderContext.None;
            double3 presentationResidual = double3.zero;
            if (HasValidOrbitPresentation(sceneView, state))
            {
                renderEye = state.OrbitPresentationEye;
                presentationResidual = state.OrbitPresentationResidual;
            }
            bool comparisonMode =
                viewState.IsRadialSceneViewActive && !viewState.ExploreFromSceneView;
            bool suppressRadialComparisonTargets =
                comparisonMode &&
                viewState.RadialDisplayMode != OmniMeshDisplayMode.Shading;
            var context = new Omni.Logical.SceneViewRenderContext(
                renderPivot,sceneView.pivot,
                comparisonMode,
                renderEye,presentationResidual,
                suppressRadialComparisonTargets);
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
        internal static Omni.Logical.SceneViewRenderContext GetLastRenderedContext(Camera camera)
        {
            if (!TryFindSceneView(camera, out SceneView sceneView) ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return Omni.Logical.SceneViewRenderContext.None;
            }

            return state.LastRenderedContext;
        }

        /// <summary>
        /// 選択中の最初の対象へ、論理Transform原点を優先してフォーカスします。
        /// </summary>
        internal static bool FocusSelection(SceneView sceneView)
        {
            UnityEngine.Object selectedObject = Selection.activeObject;
            if (sceneView != null &&
                (selectedObject is GameObject || selectedObject is Component) &&
                OmniViewStateRegistry.GetOrCreate(sceneView).IsSelfCenteredRadialSceneViewActive)
            {
                return FocusEditingSelection(sceneView);
            }
            if (sceneView == null || selectedObject == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            OmniNavigationSelectionTargetResolution resolution =
                OmniApproachDriver.ResolveNavigationTarget(
                    sceneView, selectedObject, out OmniNavigationTarget navigationTarget);
            if (resolution == OmniNavigationSelectionTargetResolution.Resolved)
            {
                Omni.Logical.Position3 logicalFocus = navigationTarget.Position;
                state.Pivot = logicalFocus;
                state.FocusPivot = logicalFocus;
                state.PrecisionGuaranteed = true;
                state.FloatFallbackActive = false;
                global::UnityEngine.Quaternion rotationBefore = sceneView.rotation;
                bool framed = FrameSelection(
                    sceneView, state, ResolveFocusIdentity(selectedObject),
                    navigationTarget.Diameter);
                CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));

                // LookAtへ現在回転を渡しますが、Unity側の補正で変化しないことも契約として固定します。
                sceneView.rotation = rotationBefore;
                OmniInvariantMonitor.NotifyFocusFrameApplied(
                    sceneView,
                    selectedObject,
                    framed,
                    $"frame={(state.NearFrameApplied ? "near" : "far")}, " +
                    $"size={sceneView.size:G9}, rotationPreserved={sceneView.rotation == rotationBefore}");
                return framed;
            }

            GameObject selected = selectedObject switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (selected == null)
            {
                // resolverが現在の表示空間をUnityへ委譲した場合だけ標準Frame Selectedへ戻します。
                // 未所有のScriptableObjectを物理原点へ誤フレームしません。
                if (resolution != OmniNavigationSelectionTargetResolution.DeferToUnity)
                {
                    return false;
                }

                bool nativeFramed = sceneView.FrameSelected();
                // 標準Frame Selectedは物理pivotを直接動かします。次のLayoutでこの差分を
                // 古い比較基準から再吸収・棄却しないよう、GameObject fallbackと同じく揃えます。
                CaptureViewBasis(sceneView, state);
                return nativeFramed;
            }

            if (selected.TryGetComponent(out Omni.Logical.Transform logicalTransform) &&
                logicalTransform.TryGetWorld(
                    out Omni.Logical.Position3 logicalPosition,
                    out Omni.Logical.Quaternion _, out Omni.Logical.Scalar scale))
            {
                state.Pivot = logicalPosition;
                state.FocusPivot = logicalPosition;
                state.PrecisionGuaranteed = true;
                state.FloatFallbackActive = false;

                // Scene Viewの標準FrameSelectedはfloatのRenderer.boundsを使います。
                // 遠方のLogicalTransformではここで再び位置を粗くしないよう、物理ピボットは
                // 安全な原点へ置き、描画は仮想論理ピボットからの相対座標で行います。
                if (UsesVirtualViewport(sceneView))
                {
                    FrameSelection(
                        sceneView, state, ResolveFocusIdentity(selected),
                        scale);
                }

                // 非仮想でも物理ピボットは正本から導出します（以前は対象のTransform位置を
                // 直接書いていましたが、正本と一致するはずの値なので一本化しました）。
                CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));

                // Scene Viewフォーカスは選択状態へ触れない契約です。
                return true;
            }

            // LogicalTransformを持たない対象も、FrameSelectedの結果を次フレームへ
            // 受け渡せるようにBounds中心を論理ピボットへ取り込みます。仮想Scene Viewは
            // 物理pivotを安全な原点へ戻すため、Unity標準FrameSelectedだけでは次の描画で
            // 論理視点が更新されず、原点へ戻ってしまいます。
            state.PrecisionGuaranteed = false;
            state.FloatFallbackActive = false;
            if (TryResolveFloatFocus(selected, out global::UnityEngine.Vector3 focusUnity, out Bounds bounds, out bool hasBounds) &&
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(focusUnity.x, focusUnity.y, focusUnity.z),
                    out Omni.Logical.Position3 floatPosition))

            {
                state.Pivot = floatPosition;
                state.FocusPivot = floatPosition;
                state.FloatFallbackActive = true;

                // Boundsの大きさに合わせてcameraDistanceを更新します。Rendererがない場合は
                // Unity標準の選択フレームへ委譲し、距離計算だけをUnityに任せます。
                bool framed = hasBounds ? FrameBounds(sceneView, bounds) : sceneView.FrameSelected();

                // 非仮想でも物理ピボットは正本から導出します。ここでの正本は focusUnity を
                // 論理へ写した値なので、以前 pivot へ直接書いていた focusUnity と一致します。
                CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));

                return framed || IsFinite(focusUnity);
            }

            // 座標がNaN/Infinityまたは論理表現範囲外の場合だけ、Unity標準へ戻します。
            // FrameSelectedはpivot・sizeの両方を動かすため、次のOnSceneGuiまで基準が
            // 古いまま残らないようここでも揃えます（CaptureViewBasisのdoc参照。以前は
            // これを行っておらず、飛行中にFキーでフォーカスした直後に正本がテレポートする
            // 不具合があった）。
            bool fallbackFramed = sceneView.FrameSelected();
            CaptureViewBasis(sceneView, state);
            return fallbackFramed;
        }

        internal static bool TryGetFocusFrameStateForTesting(
            SceneView sceneView, out GameObject target, out bool nearFrameApplied)
        {
            target = null;
            nearFrameApplied = false;
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            target = state.LastFramedTarget as GameObject;
            nearFrameApplied = state.NearFrameApplied;
            return true;
        }

        /// <summary>非GameObject選択を含む直近の論理F対象をテストへ返します。</summary>
        internal static bool TryGetFocusFrameSelectionForTesting(
            SceneView sceneView, out UnityEngine.Object target, out bool nearFrameApplied)
        {
            target = null;
            nearFrameApplied = false;
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            target = state.LastFramedTarget;
            nearFrameApplied = state.NearFrameApplied;
            return true;
        }

        /// <summary>
        /// 独立した外部入力シナリオが、前回の途中失敗で残った遠/近サイクルを継承しないための
        /// 検証用初期化です。製品のSelectionやカメラは変更しません。
        /// </summary>
        internal static bool ResetFocusFrameCycleForTesting(SceneView sceneView)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            state.LastFramedTarget = null;
            state.LastFramedStableIdentity = default;
            state.NearFrameApplied = false;
            return true;
        }

        /// <summary>
        /// GPU Pickerが子Rendererを返しても、Fの遠/近状態はAuthoring上の同じ論理対象へ
        /// 結び付けます。Bounds値の一致ではなく最寄りのLogicalTransform所有者を使うため、
        /// 同じ位置・大きさの別オブジェクトを誤って同一視しません。
        /// </summary>
        private static UnityEngine.Object ResolveFocusIdentity(UnityEngine.Object selected)
        {
            if (selected == null)
            {
                return null;
            }

            GameObject gameObject = selected switch
            {
                GameObject selectedGameObject => selectedGameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (gameObject == null)
            {
                return selected;
            }

            Omni.Logical.Transform logicalOwner =
                gameObject.GetComponentInParent<Omni.Logical.Transform>(true);
            return logicalOwner != null ? logicalOwner.gameObject : gameObject;
        }

        /// <summary>
        /// Scene Viewカメラを、指定した論理座標・向きへ移動します（Omniパネルの直接入力用）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b><c>sceneView.pivot</c>を直接計算して書き込んではいけません。</b>仮想ビューポートが
        /// 有効な間、<c>sceneView.pivot</c>は毎フレーム<see cref="ViewportState.Pivot"/>
        /// （固定小数点の正本）から再構築されます（<see cref="ApplyViewportPhysicalState"/>）。
        /// 正本を経由せず<c>pivot</c>だけを書くと、次フレームの差分吸収
        /// （<c>OnSceneGui</c>内の<c>delta = currentPivot - state.LastUnityPivot</c>）が
        /// <c>cameraDistance</c>分のオフセットまで巻き込んで正本へ誤加算し、
        /// <c>cameraDistance</c>が大きいときに意図と異なる位置へ戻ります（実機で確認済みの不具合）。
        /// <see cref="FocusSelection"/>と同じく、正本を直接上書きしてから
        /// <see cref="ApplyViewportPhysicalState"/>で再構築させます。
        /// </para>
        /// </remarks>
        internal static bool TryMoveCamera(
            SceneView sceneView, in Omni.Logical.Position3 logicalCameraPosition, global::UnityEngine.Quaternion rotation)
        {
            return TryMoveCamera(
                sceneView, logicalCameraPosition, rotation, preferObserverWarped: false);
        }

        internal static bool TryMoveCamera(
            SceneView sceneView, in Omni.Logical.Position3 logicalCameraPosition, global::UnityEngine.Quaternion rotation,
            bool preferObserverWarped)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            global::UnityEngine.Vector3 pivotOffset =
                SceneViewCameraSyncMath.ComputePivotOffset(rotation, sceneView.cameraDistance);
            if (!IsFinite(pivotOffset) ||
                !TryAddUnityDelta(logicalCameraPosition, pivotOffset, out Omni.Logical.Position3 pivot))
            {
                return false;
            }

            bool useVirtualViewport = UsesVirtualViewport(sceneView);
            if (!useVirtualViewport)
            {
                // 非仮想ではUnity座標をそのまま物理ピボットへ書くため、floatで表現できない
                // 要求はここで断ります（呼び出し元はfalseを見てユーザーへ理由を出します）。
                // 書き込み自体はCommitCameraStateが正本から導出して行います。
                if (!logicalCameraPosition.TryToFloat3(out float3 unity) ||
                    !math.all(math.isfinite(unity)))
                {
                    return false;
                }
            }

            // ここから先は失敗しない。両分岐で正本(state.LogicalPivot)を必ず更新する。
            // 以前は非仮想分岐だけ正本を更新し忘れており、TryGetLogicalCameraPositionの
            // 読み出しが古い正本を基準にし続けるため、入力した位置がどんな値でも表示へ
            // 一切反映されない（移動前とビット単位で同じ値へ戻る）不具合があった。
            sceneView.rotation = rotation;
            state.Pivot = pivot;

            if (useVirtualViewport)
            {
                state.PrecisionGuaranteed = true;
                state.FloatFallbackActive = false;
            }

            // 非仮想分岐で以前書いていた position + pivotOffset は pivotLogical そのもの
            // （pivotLogical = 論理カメラ位置 + pivotOffset）なので、CommitCameraStateが
            // 正本から導出する値と一致します。基準の取り直し（CaptureViewBasis）も
            // そちらが行うため、ここでは呼びません。
            CommitCameraState(
                sceneView, state, GetPhysicalCameraOffset(sceneView), preferObserverWarped);

            if (OmniEditorSettings.instance.LogViewportReconstruction)
            {
                LogMoveCamera(sceneView, logicalCameraPosition, useVirtualViewport);
            }

            // CommitCameraStateがカメラ状態確定後に1回だけRepaintを要求します。
            // RMB LookはMouseDragごとにこの経路へ入るため、ここで二重要求しないようにします。
            return true;
        }

        /// <summary>
        /// RMB回転基準をWorldへ切り替えたとき、Logical eyeとYawを保ったままPitchを水平へ戻します。
        /// </summary>
        /// <remarks>
        /// <c>sceneView.rotation</c>だけを変更すると、pivot中心のScene Viewでは
        /// <c>cameraDistance</c>分だけeyeが公転します。Overlay非表示時の姿勢正規化と同様に、
        /// 先に固定小数点のeyeを取得し、正規化後の回転に対応するpivotを
        /// <see cref="TryMoveCamera(SceneView, in Position3, global::UnityEngine.Quaternion)"/>で
        /// 再構築します。Euler角のXだけを書き換えず、前方をWorld XZ平面へ射影するため、
        /// Yawを保持しながらPitchとRollを0へ正規化できます。
        /// </remarks>
        internal static bool TryResetWorldLookPitch(SceneView sceneView)
        {
            if (sceneView == null ||
                !TryGetCameraPosition(sceneView, out Omni.Logical.Position3 logicalCameraPosition) ||
                !TryResolveWorldLevelRotation(
                    sceneView.rotation, out global::UnityEngine.Quaternion levelRotation))
            {
                return false;
            }

            return TryMoveCamera(sceneView, logicalCameraPosition, levelRotation);
        }

        /// <summary>
        /// Omniオーバーレイの表示状態を切り替えます。論理視点と
        /// <c>cameraDistance</c>を保ったまま物理状態を再構築します。
        /// </summary>
        /// <param name='sceneView'>表示状態を切り替えるScene View。</param>
        /// <param name='hidden'>
        /// オーバーレイを非表示にしてUnity標準描画へ切り替える場合はtrue。対数描画へ戻す場合はfalse。
        /// </param>
        /// <returns>対象Scene Viewの状態を切り替えられた場合はtrue。</returns>
        /// <remarks>
        /// <para>
        /// オーバーレイ非表示は描画モードの変更ですが、論理座標を変更する操作ではありません。
        /// 安全域外でも原点へ戻したり論理位置をクランプしたりせず、floatへ変換できる範囲は
        /// 精度低下を許容してそのままUnity座標へ写します。float範囲そのものを超える場合は
        /// 直前の有限な物理proxyを残しますが、固定小数点の正本は一切変更しません。
        /// </para>
        /// <para>
        /// 再表示時は同じ正本から対数用の物理proxyを再構築します。これにより、表示切替のたびに
        /// Scene Viewの論理座標が累積移動したり、原点へスナップバックしたりする経路を断ちます。
        /// </para>
        /// </remarks>
        internal static bool TrySetOverlayHiddenPreservingCoordinates(
            SceneView sceneView, bool hidden)
        {
            if (sceneView?.camera == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (viewState == null)
            {
                return false;
            }

            if (viewState.OverlayHidden == hidden)
            {
                return true;
            }

            // 非表示へ切り替える前に、Radial proxyではなく固定小数点の正本から論理eyeを確保します。
            // Unity標準表示ではロールだけをworld-up基準へ正規化するため、回転とpivotを別々に
            // 反映するとcameraDistance分だけeyeが公転します。新しい姿勢に対応するLogicalPivotも
            // 同時に組み直します。
            global::UnityEngine.Quaternion hiddenRotation = sceneView.rotation;
            Omni.Logical.Position3 hiddenPivot = state.Pivot;
            if (hidden)
            {
                if (!TryGetCameraPosition(sceneView, out Omni.Logical.Position3 logicalCameraPosition) ||
                    !TryResolveOverlayHiddenUprightRotation(sceneView.rotation, out hiddenRotation))
                {
                    return false;
                }

                global::UnityEngine.Vector3 hiddenPivotOffset = SceneViewCameraSyncMath.ComputePivotOffset(
                    hiddenRotation, sceneView.cameraDistance);
                if (!IsFinite(hiddenPivotOffset) ||
                    !TryAddUnityDelta(
                        logicalCameraPosition, hiddenPivotOffset, out hiddenPivot))
                {
                    return false;
                }
            }

            // 計算がすべて成功してから表示経路を切り替え、失敗時の部分更新を防ぎます。
            viewState.OverlayHidden = hidden;
            state.LastRenderedContext = Omni.Logical.SceneViewRenderContext.None;

            if (hidden)
            {
                sceneView.rotation = hiddenRotation;
                state.Pivot = hiddenPivot;

                // 標準描画では安全域によるクランプを行いません。遠方でfloat精度が崩れても、
                // ユーザーが指定した論理座標を原点や境界へ移動させないことを優先します。
                if (TryResolveUnityPivotFrom(state.Pivot, out global::UnityEngine.Vector3 unityPivot))
                {
                    sceneView.pivot = unityPivot;
                    state.PivotWritePath = PivotWritePath.Native;
                }
                else
                {
                    // float有限範囲を超える正本はUnity座標へ表現できません。直前の有限proxyを
                    // そのまま残し、経路を未確定にして不変条件監視へ1:1写像だと誤認させません。
                    // 「まだ一度も書いていない」Noneとは別の値にし、監視が両者を区別できるようにします。
                    state.PivotWritePath = PivotWritePath.Unrepresentable;
                }

                state.PivotPinned = false;
                state.PivotJustReset = false;
                state.ObserverWarpedBasisSyncPending = false;
                RestoreNativeGizmos(sceneView, state);
            }
            else
            {
                ApplyViewportPhysicalState(
                    sceneView, state, GetPhysicalCameraOffset(sceneView));
            }

            CaptureViewBasis(sceneView, state);
            RefreshRadialSelectionGuards();
            sceneView.Repaint();
            return true;
        }

        /// <summary>
        /// Unity標準Scene Viewへ戻すとき、視線方向を保ったまま画面のロールだけを取り除きます。
        /// </summary>
        /// <remarks>
        /// Overlay非表示はRadial描画を停止してUnity標準操作へ戻る境界です。ここでEuler角のZだけを
        /// 0へ代入すると、UnityのEuler分解順序により前方まで変わり得ます。forwardを固定し、
        /// world-upをforward平面へ射影してLookRotationを再構築することで、ピッチ・ヨー・
        /// Logical eyeを変えずscreen-upだけを正規化します。真上・真下ではworld-upが退化するため、
        /// world-forward、最後にworld-rightを決定的なフォールバックとして使います。
        /// </remarks>
        private static bool TryResolveOverlayHiddenUprightRotation(
            global::UnityEngine.Quaternion rotation,
            out global::UnityEngine.Quaternion uprightRotation)
        {
            const float MinimumMagnitudeSquared = 1.0e-8f;

            uprightRotation = global::UnityEngine.Quaternion.identity;
            if (!IsFinite(rotation))
            {
                return false;
            }

            float magnitudeSquared =
                (rotation.x * rotation.x) +
                (rotation.y * rotation.y) +
                (rotation.z * rotation.z) +
                (rotation.w * rotation.w);
            if (!IsFinite(magnitudeSquared) || magnitudeSquared <= MinimumMagnitudeSquared)
            {
                return false;
            }

            float inverseMagnitude = 1.0f / Mathf.Sqrt(magnitudeSquared);
            global::UnityEngine.Quaternion normalized = new global::UnityEngine.Quaternion(
                rotation.x * inverseMagnitude,
                rotation.y * inverseMagnitude,
                rotation.z * inverseMagnitude,
                rotation.w * inverseMagnitude);
            global::UnityEngine.Vector3 forward = normalized * global::UnityEngine.Vector3.forward;
            if (!IsFinite(forward) || forward.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                return false;
            }

            forward.Normalize();
            global::UnityEngine.Vector3 standardUp = global::UnityEngine.Vector3.ProjectOnPlane(
                global::UnityEngine.Vector3.up, forward);
            if (!IsFinite(standardUp) || standardUp.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                standardUp = global::UnityEngine.Vector3.ProjectOnPlane(
                    global::UnityEngine.Vector3.forward, forward);
            }

            if (!IsFinite(standardUp) || standardUp.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                standardUp = global::UnityEngine.Vector3.ProjectOnPlane(
                    global::UnityEngine.Vector3.right, forward);
            }

            if (!IsFinite(standardUp) || standardUp.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                return false;
            }

            uprightRotation = global::UnityEngine.Quaternion.LookRotation(
                forward, standardUp.normalized);
            return IsFinite(uprightRotation);
        }

        /// <summary>現在のYawを保ち、World水平面上のPitch 0・Roll 0姿勢を構築します。</summary>
        private static bool TryResolveWorldLevelRotation(
            global::UnityEngine.Quaternion rotation,
            out global::UnityEngine.Quaternion levelRotation)
        {
            const float MinimumMagnitudeSquared = 1.0e-8f;

            levelRotation = global::UnityEngine.Quaternion.identity;
            if (!IsFinite(rotation))
            {
                return false;
            }

            float magnitudeSquared =
                (rotation.x * rotation.x) +
                (rotation.y * rotation.y) +
                (rotation.z * rotation.z) +
                (rotation.w * rotation.w);
            if (!IsFinite(magnitudeSquared) || magnitudeSquared <= MinimumMagnitudeSquared)
            {
                return false;
            }

            float inverseMagnitude = 1.0f / Mathf.Sqrt(magnitudeSquared);
            global::UnityEngine.Quaternion normalized = new global::UnityEngine.Quaternion(
                rotation.x * inverseMagnitude,
                rotation.y * inverseMagnitude,
                rotation.z * inverseMagnitude,
                rotation.w * inverseMagnitude);

            global::UnityEngine.Vector3 horizontalForward =
                global::UnityEngine.Vector3.ProjectOnPlane(
                    normalized * global::UnityEngine.Vector3.forward,
                    global::UnityEngine.Vector3.up);
            if (!IsFinite(horizontalForward) ||
                horizontalForward.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                // 真上・真下ではforwardからYawを得られない。画面rightは水平に残るため、
                // そこから直前の見出し方向を決定的に復元する。
                global::UnityEngine.Vector3 horizontalRight =
                    global::UnityEngine.Vector3.ProjectOnPlane(
                        normalized * global::UnityEngine.Vector3.right,
                        global::UnityEngine.Vector3.up);
                if (!IsFinite(horizontalRight) ||
                    horizontalRight.sqrMagnitude <= MinimumMagnitudeSquared)
                {
                    return false;
                }

                horizontalForward = global::UnityEngine.Vector3.Cross(
                    horizontalRight.normalized,
                    global::UnityEngine.Vector3.up);
            }

            if (!IsFinite(horizontalForward) ||
                horizontalForward.sqrMagnitude <= MinimumMagnitudeSquared)
            {
                return false;
            }

            levelRotation = global::UnityEngine.Quaternion.LookRotation(
                horizontalForward.normalized,
                global::UnityEngine.Vector3.up);
            return IsFinite(levelRotation);
        }

        /// <summary>Overlay非表示用のロール正規化を、Scene Viewを生成せず検証する入口です。</summary>
        internal static bool TryResolveOverlayHiddenUprightRotationForTesting(
            global::UnityEngine.Quaternion rotation,
            out global::UnityEngine.Quaternion uprightRotation) =>
            TryResolveOverlayHiddenUprightRotation(rotation, out uprightRotation);

        /// <summary>World基準切替用の水平化を、Scene Viewを生成せず検証する入口です。</summary>
        internal static bool TryResolveWorldLevelRotationForTesting(
            global::UnityEngine.Quaternion rotation,
            out global::UnityEngine.Quaternion levelRotation) =>
            TryResolveWorldLevelRotation(rotation, out levelRotation);

        /// <summary>
        /// <see cref="OmniEditorSettings.LogViewportReconstruction"/>用の診断ログです。
        /// 要求した論理カメラ位置と、直後に<see cref="TryGetCameraPosition"/>で読み直した
        /// 実際の値を並べます。両者が一致しないなら、読み書きの非対称が再発しています。
        /// </summary>
        private static void LogMoveCamera(
            SceneView sceneView, in Omni.Logical.Position3 requested, bool useVirtualViewport)
        {
            string actualText = OmniL10n.Tr("failed to retrieve");
            if (TryGetCameraPosition(sceneView, out Omni.Logical.Position3 actual))
            {
                actualText = actual.ToString();
            }

            string message = OmniL10n.Tr(
                "[Omni] TryMoveCamera: requested={0}  reread={1}  " +
                "useVirtualViewport={2}  cameraDistance={3:G6}  sceneView.pivot after={4}",
                requested, actualText, useVirtualViewport,
                sceneView.cameraDistance, sceneView.pivot);
            Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
        }

        /// <summary>
        /// 現在の論理位置が、Unity標準のfloat座標として実座標圏（視点）の内側で表現できるかを返します。
        /// </summary>
        /// <remarks>
        /// 仮想ビューポートでは、falseのとき<see cref="ApplyViewportPhysicalState"/>は物理ピボットを原点へ
        /// ピン留めします。仮想ビューポートが有効ならそれで正しく描けますが、無効なら
        /// 「ワールド原点が画面中央へ吸い寄せられ、飛行しても進まない」状態になります。
        /// その事実をUIから読めるようにするための診断用APIです。
        /// <see cref="TryResolveObserverModeGizmoPivot"/>も確認します。基準カメラ(Observer)
        /// モードではこちらが成功する限りピン留めは起きないため、ここで見ないと
        /// 実際には解消したピン留め警告を出し続けてしまいます。
        /// </remarks>
        internal static bool IsPositionRepresentable(SceneView sceneView)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            global::UnityEngine.Vector3 physicalCameraOffset = GetPhysicalCameraOffset(sceneView);
            if (TryResolveObserverModeGizmoPivot(
                    viewState, sceneView, Omni.Logical.SceneViewRenderContext.None,
                    state.Pivot, physicalCameraOffset, out global::UnityEngine.Vector3 _))
            {
                return true;
            }

            if (!UsesVirtualViewport(sceneView))
            {
                // 標準描画は物理ピボットをピン留めしません（TryResolveUnityPivotFrom）。ピン留めの条件
                // 「pivotまでの距離＋カメラ距離」で見ると、カメラが内側でも外と判定するため、Overlayの
                // 「Unity:」行と同じカメラ位置で実座標圏（視点）と比べます（UB-047）。
                return TryGetCameraPosition(sceneView, out Omni.Logical.Position3 cameraPosition) &&
                    Omni.Logical.Vector3.TryLength(cameraPosition.Value, out Omni.Logical.Scalar cameraDistanceFromOrigin) &&
                    Omni.Logical.Scalar.TryFromFloat(
                        ResolveCameraPivotFloatLimit(sceneView), out Omni.Logical.Scalar logicalLimit) &&
                    !(cameraDistanceFromOrigin > logicalLimit);
            }

            return TryResolveNativeGizmoPivot(
                state.Pivot, physicalCameraOffset,
                ResolveCameraPivotFloatLimit(sceneView), out global::UnityEngine.Vector3 _);
        }

        /// <summary>
        /// 不変条件の監視（<c>OmniInvariantMonitor</c>）が読む、<see cref="ViewportState"/>の
        /// 読み取り専用スナップショットです。
        /// </summary>
        /// <remarks>
        /// <see cref="ViewportState"/>自体はprivateなので、監視側が必要とする値だけをここへ写します。
        /// <b><see cref="PivotJustReset"/>は覗き見であって消費ではありません。</b>本体の
        /// <see cref="AbsorbViewportDelta"/>は「読んだら即座にfalseへ消費する」単発の合図として
        /// このフラグを使っているため（同メソッド参照）、監視が先に消費してしまうと
        /// ピン留め直後の差分破棄が効かなくなり、正本へ絶対座標が加算される既知の不具合を
        /// 再発させます。ここでは値を書き換えません。
        /// </remarks>
        internal readonly struct ViewportStateSnapshot
        {
            /// <summary>固定小数点の正本（注視点の論理位置）です。</summary>
            public readonly Omni.Logical.Position3 Pivot;

            /// <summary>cameraDistance proxyから独立した意味上の注視点です。</summary>
            public readonly Omni.Logical.Position3 FocusPivot;

            /// <summary>前フレームに観測した<c>sceneView.pivot</c>です。</summary>
            public readonly global::UnityEngine.Vector3 LastUnityPivot;

            /// <summary>
            /// <see cref="LastUnityPivot"/>と同じ時点に記録した、ピボットから実カメラへの
            /// 正準物理offsetです。
            /// </summary>
            public readonly global::UnityEngine.Vector3 LastPhysicalCameraOffset;

            /// <summary><see cref="LastUnityPivot"/>を最後に書いた経路です。</summary>
            public readonly PivotWritePath PivotWritePath;

            /// <summary>物理ピボットを原点へピン留め中かどうかです。</summary>
            public readonly bool PivotPinned;

            /// <summary>ピン留めした直後の1フレームかどうかです（覗き見、消費しません）。</summary>
            public readonly bool PivotJustReset;

            /// <summary>Observer proxyの無入力基底同期を保持中かどうかです。</summary>
            public readonly bool ObserverWarpedBasisSyncPending;

            /// <summary>次Layoutへ受け渡す入力があるかどうかです。</summary>
            public readonly bool NativeViewportInputPending;

            /// <summary>診断用の保留入力種別ビットです。</summary>
            public readonly int NativeViewportInputKindMask;

            /// <summary>最後に記録した入力種別です。</summary>
            public readonly int LastNativeViewportInputKind;

            /// <summary>入力・proxy書込みの単調revisionです。</summary>
            public readonly ulong NativeViewportInputRevision;
            public readonly ulong NativeViewportInputSceneGuiEventRevision;
            public readonly ulong ObserverWarpedBasisInputRevision;
            public readonly ulong ObserverWarpedBasisSceneGuiEventRevision;

            /// <summary>Observer proxyのunsafe native差分をfail-openした累計回数です。</summary>
            public readonly int ObserverWarpedRejectedDeltaCount;

            /// <summary>直近のObserver proxy差分を拒否した理由です。</summary>
            public readonly ObserverWarpedDeltaRejectionReason LastObserverWarpedDeltaRejection;

            internal ViewportStateSnapshot(
                in Omni.Logical.Position3 logicalPivot, in Omni.Logical.Position3 logicalFocusPivot,
                global::UnityEngine.Vector3 lastUnityPivot,
                global::UnityEngine.Vector3 lastPhysicalCameraOffset, PivotWritePath pivotWritePath,
                bool pivotPinned, bool pivotJustReset, bool observerWarpedBasisSyncPending,
                bool nativeViewportInputPending, int nativeViewportInputKindMask,
                int lastNativeViewportInputKind, ulong nativeViewportInputRevision,
                ulong nativeViewportInputSceneGuiEventRevision,
                ulong observerWarpedBasisInputRevision,
                ulong observerWarpedBasisSceneGuiEventRevision,
                int observerWarpedRejectedDeltaCount,
                ObserverWarpedDeltaRejectionReason lastObserverWarpedDeltaRejection)
            {
                this.Pivot = logicalPivot;
                this.FocusPivot = logicalFocusPivot;
                this.LastUnityPivot = lastUnityPivot;
                this.LastPhysicalCameraOffset = lastPhysicalCameraOffset;
                this.PivotWritePath = pivotWritePath;
                this.PivotPinned = pivotPinned;
                this.PivotJustReset = pivotJustReset;
                this.ObserverWarpedBasisSyncPending = observerWarpedBasisSyncPending;
                this.NativeViewportInputPending = nativeViewportInputPending;
                this.NativeViewportInputKindMask = nativeViewportInputKindMask;
                this.LastNativeViewportInputKind = lastNativeViewportInputKind;
                this.NativeViewportInputRevision = nativeViewportInputRevision;
                this.NativeViewportInputSceneGuiEventRevision =
                    nativeViewportInputSceneGuiEventRevision;
                this.ObserverWarpedBasisInputRevision = observerWarpedBasisInputRevision;
                this.ObserverWarpedBasisSceneGuiEventRevision =
                    observerWarpedBasisSceneGuiEventRevision;
                this.ObserverWarpedRejectedDeltaCount = observerWarpedRejectedDeltaCount;
                this.LastObserverWarpedDeltaRejection = lastObserverWarpedDeltaRejection;
            }
        }

        /// <summary>
        /// 指定Scene Viewの<see cref="ViewportState"/>を読み取り専用で覗きます。
        /// 状態は一切書き換えません（<see cref="ViewportStateSnapshot"/>のdoc参照）。
        /// </summary>
        internal static bool TryGetViewportStateSnapshot(
            SceneView sceneView, out ViewportStateSnapshot snapshot)
        {
            snapshot = default;
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            snapshot = new ViewportStateSnapshot(
                state.Pivot, state.FocusPivot,
                state.LastUnityPivot, state.LastPhysicalCameraOffset,
                state.PivotWritePath, state.PivotPinned, state.PivotJustReset,
                state.ObserverWarpedBasisSyncPending, state.NativeViewportInputPending,
                (int)state.NativeViewportInputKindsPending, (int)state.LastNativeViewportInputKind,
                state.NativeViewportInputRevision, state.NativeViewportInputSceneGuiEventRevision,
                state.ObserverWarpedBasisInputRevision,
                state.ObserverWarpedBasisSceneGuiEventRevision,
                state.ObserverWarpedRejectedDeltaCount,
                state.LastObserverWarpedDeltaRejection);
            return true;
        }

        /// <summary>指定Scene Viewの実カメラ位置を固定小数点の論理座標で返します。</summary>
        internal static bool TryGetCameraPosition(
            SceneView sceneView,
            out Omni.Logical.Position3 logicalCameraPosition)
        {
            logicalCameraPosition = Omni.Logical.Position3.Zero;
            if (sceneView?.camera == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            // Scene View の実カメラ位置は pivot と rotation/cameraDistance から定義されます。
            // ObserverWarped では pivot が基準カメラ付近の圧縮座標にあるため、ここで
            // camera.transform.position - pivot という絶対float座標の差を読むと、描画サイクル
            // との更新順や桁落ちで数千mの偽のoffsetが混入します。その値は深い対数域では
            // 逆ヤコビアンで桁違いの論理移動へ増幅されるため、差分吸収と同じ正準の相対再構成
            // （GetPhysicalCameraOffset）に統一します。無効なScene View値だけ同メソッド内で
            // transform差へ安全にフォールバックします。
            SynchronizeNativeEditingProjection(sceneView);
            if (HasValidOrbitPresentation(sceneView, state))
            {
                logicalCameraPosition = state.OrbitPresentationEye;
                return true;
            }
            global::UnityEngine.Vector3 physicalOffset = GetPhysicalCameraOffset(sceneView);
            return TryAddUnityDelta(
                state.Pivot, physicalOffset, out logicalCameraPosition);
        }

        /// <summary>Orbit開始時の連続相対位置です。ドラッグイベント数による誤差蓄積を防ぎます。</summary>
        internal readonly struct OrbitPresentationState
        {
            internal readonly bool Enabled;
            internal readonly double3 Relative;
            internal readonly double3 Residual;

            internal OrbitPresentationState(double3 relative, double3 residual)
            {
                Enabled = true;
                Relative = relative;
                Residual = residual;
            }
        }

        /// <summary>1論理量子が0.25 GUI px以上となる自己中心透視Orbitだけ、連続相対値を取得します。</summary>
        internal static OrbitPresentationState CaptureOrbitPresentation(
            SceneView sceneView, in Position3 target, in Position3 eye)
        {
            if (sceneView?.camera == null || !TryGetState(sceneView, out ViewportState state) ||
                !UsesOrbitPresentation(sceneView) ||
                !Position3.TryDifference(eye, target, out Omni.Logical.Vector3 relative) ||
                !TryToPresentationVector(relative, out double3 value)) return default;
            double3 residual = HasValidOrbitPresentation(sceneView, state)
                ? state.OrbitPresentationResidual : double3.zero;
            value += residual;
            double radius = math.length(value);
            double focal = sceneView.camera.pixelHeight /
                (2.0 * System.Math.Tan(sceneView.camera.fieldOfView * System.Math.PI / 360.0) *
                 System.Math.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f));
            double quantumPixels = System.Math.Pow(2, -Scalar.FractionalBits) * focal / radius;
            return double.IsFinite(radius) && radius > 0 && double.IsFinite(quantumPixels) &&
                (quantumPixels >= 0.25 || state.HasOrbitPresentation)
                ? new OrbitPresentationState(value, residual) : default;
        }

        private static bool UsesOrbitPresentation(SceneView view) =>
            view?.camera != null && !view.orthographic && !view.camera.orthographic &&
            UsesVirtualViewport(view) &&
            OmniViewStateRegistry.GetOrCreate(view).IsSelfCenteredRadialSceneViewActive;

        private static bool HasValidOrbitPresentation(SceneView view, ViewportState state)
        {
            if (state.HasOrbitPresentation && (!UsesOrbitPresentation(view) ||
                global::UnityEngine.Quaternion.Angle(
                    view.rotation, state.OrbitPresentationRotation) > 0.001f))
            {
                state.HasOrbitPresentation = false;
                state.OrbitPresentationResidual = double3.zero;
            }
            return state.HasOrbitPresentation;
        }

        private static bool TryToPresentationVector(in Omni.Logical.Vector3 value, out double3 result)
        {
            result = default;
            if (!value.X.TryToDouble(out double x) || !value.Y.TryToDouble(out double y) ||
                !value.Z.TryToDouble(out double z)) return false;
            result = new double3(x, y, z);
            return math.all(math.isfinite(result));
        }

        /// <summary>絶対worldをdouble化せず、対象との差だけを回し、最後のLogicalへの丸めの残差を保持します。</summary>
        internal static bool TryResolveOrbitPresentation(in OrbitPresentationState start,
            in Omni.Logical.Quaternion rotation, out Omni.Logical.Vector3 relative, out double3 residual)
        {
            relative = default;
            residual = default;
            if (!start.Enabled || !rotation.TryToFloat4(out float x, out float y, out float z, out float w)) return false;
            double4 q = math.normalize(new double4(x, y, z, w));
            double3 cross = 2.0 * math.cross(q.xyz, start.Relative);
            double3 ideal = start.Relative + q.w * cross + math.cross(q.xyz, cross);
            if (!math.all(math.isfinite(ideal)) || !Scalar.TryFromDouble(ideal.x, out Scalar rx) ||
                !Scalar.TryFromDouble(ideal.y, out Scalar ry) || !Scalar.TryFromDouble(ideal.z, out Scalar rz)) return false;
            relative = new Omni.Logical.Vector3(rx, ry, rz);
            if (!TryToPresentationVector(relative, out double3 rounded)) return false;
            residual = ideal - rounded;
            return math.all(math.isfinite(residual));
        }

        internal static bool TryResolveTrackballTarget(
            SceneView sceneView, in Omni.Logical.Position3 fallback,
            out Omni.Logical.Position3 target, out Vector2 guiPosition,
            out global::UnityEngine.Vector3 physicalPosition, out TrackballOrbitTargetMode mode)
        {
            target = fallback;
            guiPosition = Vector2.zero;
            physicalPosition = global::UnityEngine.Vector3.zero;
            mode = TrackballOrbitTargetMode.PivotFallback;
            if (sceneView?.camera == null)
            {
                return false;
            }

            GameObject selected = Selection.activeGameObject;
            if (selected != null &&
                Omni.Logical.RenderPose.TryResolve(selected.transform, out Omni.Logical.RenderPose pose) &&
                pose.TryGetPosition(out Omni.Logical.Position3 candidate) &&
                TryProjectTrackballPosition(
                    sceneView, in candidate, out global::UnityEngine.Vector3 candidatePhysical,
                    out Vector2 candidateGui, out float _))
            {
                target = candidate;
                guiPosition = candidateGui;
                physicalPosition = candidatePhysical;
                mode = TrackballOrbitTargetMode.ActiveSelection;
                return true;
            }

            guiPosition = new Vector2(sceneView.camera.pixelWidth * 0.5f,
                sceneView.camera.pixelHeight * 0.5f);
            physicalPosition = sceneView.pivot;
            return IsFinite(guiPosition) && IsFinite(physicalPosition);
        }

        /// <summary>
        /// Wheel / Orbit / Dollyが読むLogical eyeです。
        /// </summary>
        /// <remarks>
        /// ViewportStateからのみ再構成し、LastRenderedContext、Radial圧縮済み座標、
        /// Camera.transform.positionは読みません。
        /// </remarks>
        internal static bool TryGetLogicalNavigationEye(
            SceneView sceneView, out Omni.Logical.Position3 logicalCameraPosition)
        {
            return TryGetCameraPosition(sceneView, out logicalCameraPosition);
        }

        /// <summary>診断・投影側の旧名互換です。入力経路では使用しません。</summary>
        internal static bool TryGetTrackballCameraPosition(
            SceneView sceneView, out Omni.Logical.Position3 logicalCameraPosition)
        {
            return TryGetLogicalNavigationEye(sceneView, out logicalCameraPosition);
        }

        /// <summary>
        /// 対象を中心にカメラを回し、結果を正本へ書きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>回転は必ず論理空間（128bit固定小数点）で行います。</b>対象からカメラへの論理ベクトルを
        /// そのまま回して足し戻すので、<b>カメラ⇔対象の論理距離は構成上そのまま保存されます</b>（I4）。
        /// </para>
        /// <para>
        /// 以前はもう一つ、ワープ(圧縮)空間で軌道を組む分岐がありました。そちらは対象を画面上へ
        /// ほぼ完全に張り付かせる代わりに、論理位置が大きくずれます。同一条件のA/B測定
        /// （原点距離1.5e6m、回転12.82度、<c>verify-sceneview:trackball-ab</c>）で
        /// 差がはっきり出ました。
        /// <list type="bullet">
        /// <item>ワープ空間: 画面ズレ0.92px。ただし論理距離が 49.90m → 125.4m（2.5倍）</item>
        /// <item>論理空間: 論理距離 49.90m → 50.15m（0.5%）。ただし画面ズレ130px</item>
        /// </list>
        /// 放射写像は対象周りの回転と可換でないため両立しません。<b>論理空間を採りました。</b>
        /// 位置が2.5倍ずれるのは正本が壊れることであり、以後のナビゲーション・座標表示・保存の
        /// すべてに波及します。画面のずれは見た目の不便にとどまります。加えて、遠方ほど
        /// 固定小数点の厳密さが要る場面で、わざわざfloatのワープ空間へ落とす理由がありません
        /// （原点距離1.5e6m・S=1では、ワープ空間の放射方向は50mを約25段でしか刻めません）。
        /// </para>
        /// <para>
        /// 分岐が無くなったことで、ドラッグ中に<c>PivotWritePath</c>が切り替わっても
        /// 軌道の組み立て方は変わりません。経路の切り替わりが軌道へ波及する経路が消えています。
        /// </para>
        /// </remarks>
        internal static bool TryApplyTrackballOrbitAroundTarget(
            SceneView sceneView, TrackballOrbitTargetMode targetMode,
            in Omni.Logical.Position3 targetPosition,
            in Omni.Logical.Position3 startCameraPosition,
            global::UnityEngine.Quaternion startRotation, float pivotDistance, global::UnityEngine.Quaternion rotation)
        {
            return TryApplyTrackballOrbitAroundTarget(
                sceneView,
                targetMode,
                targetPosition,
                startCameraPosition,
                startRotation,
                pivotDistance,
                rotation,
                out Omni.Logical.Quaternion _);
        }

        /// <summary>
        /// Unity境界の姿勢を高精度の論理回転へ変換してから、対象を中心としたTrackball Orbitを適用します。
        /// </summary>
        /// <param name="appliedRotation">
        /// 実際に論理正本へ適用した正規化済み差分です。逆操作は、この値の共役を
        /// <see cref="TryApplyTrackballOrbitAroundTarget(SceneView, TrackballOrbitTargetMode, in Omni.Logical.Position3, in Omni.Logical.Position3, in Omni.Logical.Quaternion, float, global::UnityEngine.Quaternion)"/>
        /// へ渡します。
        /// </param>
        /// <remarks>
        /// <see cref="global::UnityEngine.Quaternion"/> の乗算と逆算を単精度のまま先に行うと、遠方の論理ベクトルへ
        /// 適用したときに誤差が距離に比例して拡大します。各入力成分はUnity境界としてはfloatでも、
        /// 取り込んだ後の正規化・共役・Hamilton積は <see cref="Omni.Logical.Quaternion"/> で一度だけ行います。
        /// </remarks>
        internal static bool TryApplyTrackballOrbitAroundTarget(
            SceneView sceneView, TrackballOrbitTargetMode targetMode,
            in Omni.Logical.Position3 targetPosition,
            in Omni.Logical.Position3 startCameraPosition,
            global::UnityEngine.Quaternion startRotation, float pivotDistance, global::UnityEngine.Quaternion rotation,
            out Omni.Logical.Quaternion appliedRotation)
        {
            return TryApplyTrackballOrbitAroundTarget(sceneView, targetMode, targetPosition, startCameraPosition,
                startRotation, pivotDistance, rotation, default, out appliedRotation);
        }

        /// <summary>ジェスチャー開始時に固定した残差を使い、毎回同じ開始位置からOrbitを解きます。</summary>
        internal static bool TryApplyTrackballOrbitAroundTarget(
            SceneView sceneView, TrackballOrbitTargetMode targetMode,
            in Omni.Logical.Position3 targetPosition, in Omni.Logical.Position3 startCameraPosition,
            global::UnityEngine.Quaternion startRotation, float pivotDistance, global::UnityEngine.Quaternion rotation,
            in OrbitPresentationState presentation, out Omni.Logical.Quaternion appliedRotation)
        {
            appliedRotation = Omni.Logical.Quaternion.Identity;
            if (!IsFinite(startRotation) ||
                !TryBuildTrackballRotationDelta(
                    startRotation, rotation, out Omni.Logical.Quaternion logicalRotation) ||
                !TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    targetMode,
                    targetPosition,
                    startCameraPosition,
                    logicalRotation,
                    pivotDistance,
                    rotation, presentation))
            {
                return false;
            }

            appliedRotation = logicalRotation;
            return true;
        }

        /// <summary>
        /// 既に正規化済みの論理差分Quaternionを正本へ直接適用します。
        /// </summary>
        /// <remarks>
        /// Unityのfloat境界を再通過させないコアです。通常の入力経路は上のadapterを使い、
        /// 厳密な逆操作はforwardで返された差分の共役をここへ渡します。呼び出し側は
        /// <paramref name="logicalRotation"/>が正規化済みであることを保証します。
        /// </remarks>
        internal static bool TryApplyTrackballOrbitAroundTarget(
            SceneView sceneView, TrackballOrbitTargetMode targetMode,
            in Omni.Logical.Position3 targetPosition,
            in Omni.Logical.Position3 startCameraPosition,
            in Omni.Logical.Quaternion logicalRotation,
            float pivotDistance,
            global::UnityEngine.Quaternion rotation,
            OrbitPresentationState presentation = default)
        {
            if (sceneView?.camera == null || !TryGetState(sceneView, out ViewportState state) ||
                !IsFinite(rotation) || !float.IsFinite(pivotDistance) || pivotDistance < 0.0f)
            {
                return false;
            }

            if (!Omni.Logical.Position3.TryDifference(
                    startCameraPosition, targetPosition,
                    out Omni.Logical.Vector3 logicalRelative) ||
                !Omni.Logical.Quaternion.TryRotate(
                    logicalRotation, logicalRelative, out Omni.Logical.Vector3 rotated) ||
                !Omni.Logical.Position3.TryAdd(
                    targetPosition, rotated, out Omni.Logical.Position3 logicalCameraPosition))
            {
                return false;
            }

            double3 residual = double3.zero;
            Position3 presentationEye = logicalCameraPosition;
            bool hasPresentation = presentation.Enabled && UsesOrbitPresentation(sceneView) &&
                TryResolveOrbitPresentation(presentation, logicalRotation, out var continuousRounded, out residual) &&
                Position3.TryAdd(targetPosition, continuousRounded, out presentationEye);
            if (hasPresentation)
                logicalCameraPosition = presentationEye;

            global::UnityEngine.Vector3 physicalCameraOffset = -SceneViewCameraSyncMath.ComputePivotOffset(
                rotation, pivotDistance);
            if (!IsFinite(physicalCameraOffset) ||
                !TryAddUnityDelta(logicalCameraPosition, -physicalCameraOffset,
                    out Omni.Logical.Position3 logicalPivot))
            {
                return false;
            }

            state.Pivot = logicalPivot;
            state.FocusPivot = targetPosition;
            sceneView.rotation = rotation;
            state.HasOrbitPresentation = hasPresentation;
            state.OrbitPresentationEye = logicalCameraPosition;
            state.OrbitPresentationResidual = hasPresentation ? residual : double3.zero;
            state.OrbitPresentationRotation = rotation;
            // 書き込み経路は表現可否で決まる通常の判定に任せます。軌道は常に論理空間で
            // 組むので、経路が何であれ軌道の計算は変わりません。
            CommitCameraState(sceneView, state, physicalCameraOffset, preserveOrbitPresentation: hasPresentation);

            // Scene Viewはpivot/sizeの書込みを処理する際、同一GUIイベント内で保持していた
            // 回転を再適用することがあります。最後に要求姿勢を再アサートし、記録する基底も
            // その姿勢に揃えないと、入力は取得していてもOrbitが見た目に反映されません。
            sceneView.rotation = rotation;
            CaptureViewBasis(sceneView, state);
            sceneView.Repaint();
            return true;
        }

        /// <summary>
        /// Unity境界の二つの姿勢から、論理空間で回すための差分Quaternionを構成します。
        /// </summary>
        /// <remarks>
        /// 引数をそれぞれ論理精度へ正規化してから共役・Hamilton積を一度だけ行います。
        /// 返却値は正規化済みで、<see cref="Omni.Logical.Quaternion.TryConjugate"/>を取れば
        /// 同じコアへ厳密な逆差分として渡せます。
        /// </remarks>
        internal static bool TryBuildTrackballRotationDelta(
            global::UnityEngine.Quaternion startRotation,
            global::UnityEngine.Quaternion rotation,
            out Omni.Logical.Quaternion logicalRotation)
        {
            logicalRotation = Omni.Logical.Quaternion.Identity;
            if (!IsFinite(startRotation) || !IsFinite(rotation) ||
                !Omni.Logical.Quaternion.TryFromFloat4(
                    startRotation.x, startRotation.y, startRotation.z, startRotation.w,
                    out Omni.Logical.Quaternion rawStart) ||
                !Omni.Logical.Quaternion.TryNormalize(rawStart, out Omni.Logical.Quaternion logicalStart) ||
                !Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    out Omni.Logical.Quaternion rawEnd) ||
                !Omni.Logical.Quaternion.TryNormalize(rawEnd, out Omni.Logical.Quaternion logicalEnd) ||
                !Omni.Logical.Quaternion.TryConjugate(logicalStart, out Omni.Logical.Quaternion inverseStart) ||
                !Omni.Logical.Quaternion.TryMultiply(logicalEnd, inverseStart, out Omni.Logical.Quaternion rawDelta) ||
                !Omni.Logical.Quaternion.TryNormalize(rawDelta, out logicalRotation))
            {
                logicalRotation = Omni.Logical.Quaternion.Identity;
                return false;
            }

            return true;
        }
        internal static bool TryResolveTrackballDisplayPosition(
            SceneView sceneView, in Omni.Logical.Position3 logicalPosition, out global::UnityEngine.Vector3 physicalPosition)
        {
            physicalPosition = global::UnityEngine.Vector3.zero;
            if (sceneView?.camera == null)
            {
                return false;
            }

            if (!UsesVirtualViewport(sceneView))
            {
                if (!logicalPosition.TryToFloat3(out float3 unity) ||
                    !math.all(math.isfinite(unity)))
                {
                    return false;
                }

                physicalPosition = new global::UnityEngine.Vector3(unity.x, unity.y, unity.z);
                return IsFinite(physicalPosition);

            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            Omni.Logical.SceneViewRenderContext context = GetLastRenderedContext(sceneView.camera);
            if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    viewState, sceneView, in context, out Omni.Logical.Position3 center) ||
                !Omni.Logical.Position3.TryDifference(logicalPosition, center, out Omni.Logical.Vector3 radialRelative))
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
            if (!curve.TryMap(radialRelative, out float3 mapped) || !math.all(math.isfinite(mapped)))
            {
                return false;
            }

            Camera reference = Omni.Logical.WarpCameraSelection.Resolve(viewState);
            RadialCamera sceneViewAnchor = RadialGlobalEditorAnchor.Get(sceneView.camera);
            global::UnityEngine.Vector3 warpCenter =
                reference != null && !viewState.ExploreFromSceneView
                ? reference.transform.position
                : sceneViewAnchor != null
                    ? sceneViewAnchor.transform.position
                    : sceneView.camera.transform.position;
            physicalPosition = warpCenter + new global::UnityEngine.Vector3(mapped.x, mapped.y, mapped.z);
            return IsFinite(physicalPosition);
        }

        /// <summary>
        /// Logical位置を、Radial GPUと同じcamera-relative写像でTrackball用GUI座標へ投影します。
        /// </summary>
        /// <remarks>
        /// 絶対float world座標へ復元して<see cref="HandleUtility.WorldToGUIPoint"/>へ渡すと、
        /// 外部Observerの大座標では<see cref="Camera"/>位置のfloat ULPより小さい差分が消えます。
        /// GPUは常に<c>mappedObject - mappedEye</c>を投影するため、ここもその差分を先に作り、
        /// 平行移動を持たないview行列と既存のcamera-relative GUI projectorだけを使います。
        /// </remarks>
        internal static bool TryProjectTrackballPosition(
            SceneView sceneView,
            in Omni.Logical.Position3 logicalPosition,
            out global::UnityEngine.Vector3 displayPosition,
            out Vector2 guiPosition,
            out float mappedDepth)
        {
            displayPosition = global::UnityEngine.Vector3.zero;
            guiPosition = Vector2.zero;
            mappedDepth = 0.0f;
            if (sceneView?.camera == null ||
                !TryResolveTrackballCameraRelativePosition(
                    sceneView, in logicalPosition, out float3 cameraRelative))
            {
                return false;
            }

            Camera camera = sceneView.camera;
            var guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);
            if (!OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, in cameraRelative, out guiPosition, out mappedDepth))
            {
                return false;
            }

            // DisplayPositionは旧Pan互換と診断表示のためだけに残します。GUI投影・可視性判定は
            // 上のcamera-relative値を唯一の正本とし、ここで絶対float差分を読み直しません。
            if (!TryResolveTrackballDisplayPosition(
                    sceneView, in logicalPosition, out displayPosition))
            {
                global::UnityEngine.Vector3 relative = new global::UnityEngine.Vector3(
                    cameraRelative.x, cameraRelative.y, cameraRelative.z);
                displayPosition = camera.transform.position + relative;
            }

            return IsFinite(displayPosition) && IsFinite(guiPosition) &&
                float.IsFinite(mappedDepth) && mappedDepth > 0.0f;
        }

        /// <summary>
        /// Trackball対象を、Radial GPUと同じcamera-relative mapped空間へ変換します。
        /// </summary>
        private static bool TryResolveTrackballCameraRelativePosition(
            SceneView sceneView,
            in Omni.Logical.Position3 logicalPosition,
            out float3 cameraRelative)
        {
            cameraRelative = float3.zero;
            if (sceneView?.camera == null ||
                !TryGetLogicalNavigationEye(
                    sceneView, out Omni.Logical.Position3 logicalEye))
            {
                return false;
            }

            if (!UsesVirtualViewport(sceneView))
            {
                return Omni.Logical.Position3.TryDifference(
                           logicalPosition, logicalEye, out Omni.Logical.Vector3 relative) &&
                    relative.TryToFloat3(out cameraRelative) &&
                    math.all(math.isfinite(cameraRelative));
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            Omni.Logical.SceneViewRenderContext context = GetLastRenderedContext(sceneView.camera);
            if (UsesOrbitPresentation(sceneView) && TryGetState(sceneView, out ViewportState presentationState) &&
                HasValidOrbitPresentation(sceneView, presentationState))
            {
                // 入力投影は最新Eye、描画輪郭は凍結Eyeを使い、それぞれ同じ残差を一度だけ適用します。
                if (!Position3.TryDifference(logicalPosition, logicalEye, out Omni.Logical.Vector3 relative) ||
                    !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(relative, out var m, out float e))
                    return false;
                float3 mantissa = new float3(m.x, m.y, m.z);
                var currentContext = new SceneViewRenderContext(presentationState.Pivot, sceneView.pivot,
                    false, logicalEye, presentationState.OrbitPresentationResidual);
                return currentContext.TrySubtractEyePresentationResidual(ref mantissa, ref e) &&
                    Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState)
                        .TryMapRelativeExponent(mantissa, e, out cameraRelative);
            }
            if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    viewState, sceneView, in context, out Omni.Logical.Position3 center) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalPosition, center, out Omni.Logical.Vector3 objectRelative) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalEye, center, out Omni.Logical.Vector3 eyeRelative))
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
            if (!curve.TryMap(objectRelative, out float3 mappedObject) ||
                !curve.TryMap(eyeRelative, out float3 mappedEye))
            {
                return false;
            }

            cameraRelative = mappedObject - mappedEye;
            return math.all(math.isfinite(cameraRelative));
        }


        /// <summary>
        /// Scene Viewカメラだけを論理差分だけ平行移動します。ゲーム側TransformやOriginは変更しません。
        /// </summary>
        internal static bool TryTranslateCamera(
            SceneView sceneView, in Omni.Logical.Vector3 logicalDelta)
        {
            return TryTranslateCamera(
                sceneView, logicalDelta, preferObserverWarped: false);
        }

        /// <inheritdoc cref="TryTranslateCamera(SceneView, in Omni.Logical.Vector3)"/>
        internal static bool TryTranslateCamera(
            SceneView sceneView, in Omni.Logical.Vector3 logicalDelta, bool preferObserverWarped)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state) ||
                !Omni.Logical.Position3.TryAdd(
                    state.Pivot, logicalDelta, out Omni.Logical.Position3 moved) ||
                !Omni.Logical.Position3.TryAdd(
                    state.FocusPivot, logicalDelta,
                    out Omni.Logical.Position3 movedFocus))
            {
                return false;
            }

            state.Pivot = moved;
            state.FocusPivot = movedFocus;
            CommitCameraState(
                sceneView, state, GetPhysicalCameraOffset(sceneView), preferObserverWarped);
            return true;
        }

        /// <summary>
        /// <see cref="Omni.Editor.SceneViewNavigation.OmniApproachDriver"/>専用です。
        /// 正本(<c>LogicalPivot</c>)を指定した論理位置へ直接置き換え、現在の回転を保ったまま
        /// 距離だけ<paramref name="physicalSize"/>で更新します。
        /// </summary>
        /// <remarks>
        /// <see cref="FocusSelection"/>と同じ2分岐（仮想ビューポート有効/無効）を踏襲します。
        /// 仮想ビューポート中はUnityのカメラモデル<c>eye = pivot - rotation*forward*cameraDistance</c>
        /// により、回転を変えずにpivotを対象へ置くだけで、カメラは自動的に「現在向いている方角から
        /// 見て対象を中心に据えた位置」へ収まります（新しいLookRotation計算は不要）。
        /// </remarks>
        internal static bool TryRecenterPivot(
            SceneView sceneView, in Omni.Logical.Position3 logicalPivot, float physicalSize)
        {
            if (sceneView == null || !float.IsFinite(physicalSize) || physicalSize <= 0f ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            if (UsesVirtualViewport(sceneView))
            {
                sceneView.LookAt(
                    global::UnityEngine.Vector3.zero, sceneView.rotation, physicalSize, sceneView.orthographic, false);
            }
            else
            {
                sceneView.size = physicalSize;
            }

            // LookAt/sizeの直後は、隠しScene Viewを含めてUnity内部のcameraDistanceが安全上限を
            // 一時的に越えていることがあります。ClampCameraDistanceはEyeを保つためPivotを補正する
            // ので、再センタリング先を書いた後に呼ぶと対象からcameraDistance差分だけずれます。
            // 先に物理距離を確定し、その補正結果をこれから指定する正本で上書きします。
            ClampCameraDistance(sceneView);

            // LookAtとClampはScene Viewのコールバックを同期的に発火させることがあるため、両方が
            // 完了した後に正本を書くことで、再センタリング先を厳密に保ちます。
            state.Pivot = logicalPivot;
            state.FocusPivot = logicalPivot;

            // CommitCameraState側にも全経路共通のクランプがありますが、ここでは既に安全域へ
            // 収まっているためno-opになり、物理ピボットの反映と基準の取り直しだけを行います。
            CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));
            return true;
        }

        /// <summary>診断ログ用に、論理ゼロから論理ピボットまでの距離を求めます。</summary>
        private static bool TryGetDistanceFromZero(
            in Omni.Logical.Position3 logicalPivot, out Omni.Logical.Scalar distance)
        {
            return Omni.Logical.Vector3.TryLength(logicalPivot.Value, out distance);
        }

        private static string DescribeDistanceFromZero(in Omni.Logical.Position3 logicalPivot)
        {
            return TryGetDistanceFromZero(logicalPivot, out Omni.Logical.Scalar distance)
                ? distance.ToString()
                : OmniL10n.Tr("failed to retrieve");
        }

        /// <summary>
        /// <see cref="OmniEditorSettings.LogViewportReconstruction"/>用の診断ログです。
        /// 「回転しただけで論理位置が不連続に跳ぶ」不具合の切り分けのため、差分吸収前後の
        /// 論理ピボット原点距離と、その場で試算した<see cref="TryResolveNativeGizmoPivot"/>の
        /// 成否を1行にまとめます。<c>state.LogicalPivot</c>は呼び出し側で既に加算後の値へ
        /// 更新済みの前提です。
        /// </summary>
        private static void LogViewportReconstructionJump(
            SceneView sceneView, ViewportState state, global::UnityEngine.Vector3 delta, global::UnityEngine.Vector3 currentPivot,
            global::UnityEngine.Vector3 physicalCameraOffset, bool useVirtualViewport, string beforeDistance,
            string moveBoundMetres, bool deltaRejected)
        {
            string afterDistance = DescribeDistanceFromZero(state.Pivot);
            bool resolved = TryResolveNativeGizmoPivot(
                state.Pivot, physicalCameraOffset,
                ResolveCameraPivotFloatLimit(sceneView), out global::UnityEngine.Vector3 resolvedPivot);
            string resolvedText;
            if (resolved)
            {
                global::UnityEngine.Vector3 cameraPosition = resolvedPivot + physicalCameraOffset;
                resolvedText = OmniL10n.Tr("succeeded(cameraPosition={0})", cameraPosition);
            }
            else
            {
                resolvedText = OmniL10n.Tr("failed (pinning to origin)");
            }

            string rejectedText = deltaRejected
                ? OmniL10n.Tr("REJECTED (exceeds bound, not applied)")
                : OmniL10n.Tr("applied");

            global::UnityEngine.Vector3 rotationEuler = sceneView.rotation.eulerAngles;
            string message = OmniL10n.Tr(
                "[Omni] Viewport rebuild: |delta|={0:G6}  delta={1}  bound={12}  {13}\n" +
                "  currentPivot={2}  lastUnityPivot={3}\n" +
                "  useVirtualViewport={4}  cameraDistance={5:G6}  rotation={6}\n" +
                "  Pivot distance from origin: before={7}m → after={8}m\n" +
                "  physicalCameraOffset={9}  |offset|={10:G6}\n" +
                "  TryResolveNativeGizmoPivot={11}",
                delta.magnitude, delta, currentPivot, state.LastUnityPivot, useVirtualViewport,
                sceneView.cameraDistance, rotationEuler, beforeDistance, afterDistance,
                physicalCameraOffset, physicalCameraOffset.magnitude, resolvedText,
                moveBoundMetres, rejectedText);

            // 棄却（暴走deltaを防いだ）は、通常のジャンプ診断（Debug.Log、opt-in設定に依存）とは
            // 区別してDebug.LogWarningで出します。opt-inの有無に関わらず常に出す価値がある
            // イベントのため（呼び出し側がlogViewportJumpをdeltaRejectedでORして呼びます）。
            if (deltaRejected)
            {
                Debug.LogFormat(LogType.Warning, LogOption.NoStacktrace, null, "{0}", message);
            }
            else
            {
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
            }
        }

        /// <summary>
        /// 1フレームの論理カメラ移動量の妥当な上界を、旋回半径・cameraDistanceから求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 元は<c>OmniInvariantMonitor.EvaluateCameraMoveBoundedValues</c>が検出専用に
        /// 使っていた式です。テレポートを「結果」ではなく「この入力量では起こり得ない変化」として
        /// 捉えるため、上界を絶対スケールではなく旋回半径（カメラ⇔ピボットの論理距離）との比で
        /// 取ります。<see cref="AbsorbViewportDelta"/>がこの上界を実際の棄却にも使うため、
        /// 検出と棄却で式が食い違わないようこちらへ一本化しました。
        /// </para>
        /// <para>
        /// Omni自身が駆動する自由飛行・Trackball Orbit・ホイール接近はいずれも
        /// <see cref="AbsorbViewportDelta"/>自体を経由しない別経路（正本を直接書き換えてから
        /// 物理ピボットを再構築する）なので、この上界の対象にはなりません（無制限の速度設計を
        /// 妨げません）。ここで棄却されるのは、Unity純正のパン・オービット・フライが
        /// <c>sceneView.pivot</c>へ生成する差分だけです。
        /// </para>
        /// </remarks>
        internal static bool TryResolveCameraMoveBoundMetres(
            in Omni.Logical.Scalar orbitRadiusMetres, in Omni.Logical.Scalar cameraDistance,
            out Omni.Logical.Scalar bound)
        {
            bound = Omni.Logical.Scalar.Zero;
            if (orbitRadiusMetres.IsNegative || cameraDistance.IsNegative ||
                !Omni.Logical.Scalar.TryFromFloat(CameraMoveBoundRatio, out Omni.Logical.Scalar ratio))
            {
                return false;
            }

            Omni.Logical.Scalar scale = CameraMoveBoundFloorMetres;
            if (orbitRadiusMetres > scale)
            {
                scale = orbitRadiusMetres;
            }

            if (cameraDistance > scale)
            {
                scale = cameraDistance;
            }

            return Omni.Logical.Scalar.TryMultiply(scale, ratio, out bound);
        }

        /// <summary><see cref="TryResolveCameraMoveBoundMetres"/>が使う比率です。</summary>
        internal const float CameraMoveBoundRatio = 8f;

        /// <summary>
        /// <see cref="TryResolveCameraMoveBoundMetres"/>の床値(m)です。旋回半径・cameraDistanceが
        /// どちらも小さいときに上界が0近くまで縮まないよう下支えします。
        /// </summary>
        internal static readonly Omni.Logical.Scalar CameraMoveBoundFloorMetres = Omni.Logical.Scalar.One;


        /// <summary>
        /// 「基準カメラに視点を合わせる」ボタンが押された直後の1フレームだけ、
        /// Scene Viewの視点を基準カメラへ一致させます。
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
        /// (<see cref="Omni.Logical.SceneViewRenderContext.TryGetCameraPosition"/>が
        /// <c>LogicalPivot + (カメラ位置 - 物理ピボット)</c> を返すため)。したがって視点を
        /// 基準カメラへ一致させるには <c>cameraDistance</c> 分だけ前方へ押し戻す必要があります。
        /// </para>
        /// <para>
        /// <see cref="OmniViewState.SourceSyncMode"/>が<c>Relative</c>の間は、設定元カメラの移動量だけ視点を動かし、
        /// 向きは変えません（XYZ視点ギズモで向きを変えて変形を見るため）。<c>Absolute</c>の間は毎フレーム
        /// 位置・向き・画角を合わせます。
        /// <see cref="OmniViewState.PendingViewSync"/>は自動化用の一回限りの完全同期です。
        /// </para>
        /// </remarks>
        /// <returns>同期を実行した場合はtrue。呼び出し側はこのフレームのパン差分積算を飛ばします。</returns>
        private static bool TrySyncViewToWarpCamera(
            SceneView sceneView, OmniViewState viewState, ViewportState state, bool useVirtualViewport)
        {
            if (viewState == null ||
                (!viewState.PendingViewSync && viewState.SourceSyncMode == OmniSourceSyncMode.None))
            {
                return false;
            }

            // PendingViewSync（自動化入口）とAbsoluteは位置＋向き＋画角を合わせます。
            // Relativeはここでは扱いません（パンの標準差分を先に吸収する必要があるため、
            // <see cref="TryFollowWarpCameraRelative"/>が差分吸収の後に呼ばれます）。
            bool fullSync = viewState.PendingViewSync ||
                viewState.SourceSyncMode == OmniSourceSyncMode.Absolute;
            if (!fullSync)
            {
                return false;
            }

            // 一回限りの要求は読んだら即座に消費します（PendingLevelResetと同じ形）。
            // 基準カメラが解決できず同期に失敗しても、要求そのものは使い切ったものとして扱います。
            viewState.PendingViewSync = false;

            Camera warpCamera = Omni.Logical.WarpCameraSelection.Resolve(viewState);
            if (warpCamera == null)
            {
                return false;
            }

            Omni.Logical.Position3 previousPivot = state.Pivot;
            sceneView.rotation = warpCamera.transform.rotation;

            // cameraDistanceは画角から導出されるため、ピボット計算より先に画角を合わせます。
            SyncFieldOfView(sceneView, warpCamera);

            global::UnityEngine.Vector3 offset = SceneViewCameraSyncMath.ComputePivotOffset(
                sceneView.rotation, sceneView.cameraDistance);

            // 仮想・非仮想のどちらでも、先に正本を決めてから反映します。以前は非仮想側だけ
            // 「物理ピボットを書いてから逆算で正本を導出する」という逆向きの手順で、
            // 同期した位置が正本へ反映されないままRadialモードへ切り替わると無関係な場所へ
            // 飛ぶ不具合の温床でした。TryResolvePivotは基準カメラがLogicalTransformを
            // 持たない場合もfloat経由で同じ値を返すため、両分岐で共通に使えます。
            if (TryResolvePivot(warpCamera, offset, out Omni.Logical.Position3 logicalPivot))
            {
                state.Pivot = logicalPivot;
                state.FocusPivot = logicalPivot;
                state.PrecisionGuaranteed = warpCamera.GetComponent<Omni.Logical.Transform>() != null;
                state.FloatFallbackActive = !state.PrecisionGuaranteed;
            }

            CommitCameraState(sceneView, state, -offset);

            // 同期はScene ViewのIMGUI入力としては観測されないため、比較基準を更新しないと
            // 正常な同期が Stable without input として記録されます。
            NotifyEditingViewReplaced(sceneView, "Align to Source Camera");

            return true;
        }

        /// <summary>
        /// 設定元カメラが前フレームから動いた分だけ、Scene Viewの位置（正本のピボット）を同じ量だけ動かします。
        /// 向きと画角は変えません。基準位置が無い最初のフレームは、基準を記録するだけで動かしません
        /// （選択した時点の位置関係を保つため）。
        /// </summary>
        /// <remarks>
        /// <see cref="AbsorbViewportDelta"/>の直後に呼びます。先に呼ぶと、Unity標準のMMB Panが動かした
        /// <c>sceneView.pivot</c>の未吸収差分を<see cref="CommitCameraState"/>が上書きして捨ててしまいます。
        /// Routerのジェスチャ中は基準位置を更新せず、設定元カメラの移動量を終了後にまとめて加算します。
        /// </remarks>
        /// <returns>視点を動かした場合はtrue。</returns>
        private static bool TryFollowWarpCameraRelative(
            SceneView sceneView, OmniViewState viewState, ViewportState state)
        {
            if (viewState == null || viewState.SourceSyncMode != OmniSourceSyncMode.Relative ||
                OmniSceneNavigationGestureRouter.IsGestureActive(sceneView))
            {
                return false;
            }

            Camera warpCamera = Omni.Logical.WarpCameraSelection.Resolve(viewState);
            if (warpCamera == null || !TryGetWarpCameraPosition(warpCamera, out Omni.Logical.Position3 current))
            {
                return false;
            }

            Omni.Logical.Position3? last = viewState.LastSyncSourcePosition;
            viewState.LastSyncSourcePosition = current;
            if (!last.HasValue || last.Value.Equals(current))
            {
                return false;
            }

            // 差分も論理座標のまま取り、巨大座標でfloatへ落とさないようにします。
            if (!Omni.Logical.Position3.TryDifference(current, last.Value, out Omni.Logical.Vector3 delta) ||
                !Omni.Logical.Position3.TryAdd(state.Pivot, delta, out Omni.Logical.Position3 movedPivot))
            {
                return false;
            }

            state.Pivot = movedPivot;
            if (Omni.Logical.Position3.TryAdd(state.FocusPivot, delta, out Omni.Logical.Position3 movedFocus))
            {
                state.FocusPivot = movedFocus;
            }

            global::UnityEngine.Vector3 offset = SceneViewCameraSyncMath.ComputePivotOffset(
                sceneView.rotation, sceneView.cameraDistance);
            CommitCameraState(sceneView, state, -offset);
            NotifyEditingViewReplaced(sceneView, "Follow Source Camera");
            return true;
        }

        /// <summary>設定元カメラのワールド位置を論理座標で返します（LogicalTransformがあればそれを正本にします）。</summary>
        private static bool TryGetWarpCameraPosition(Camera warpCamera, out Omni.Logical.Position3 position)
        {
            if (warpCamera.TryGetComponent(out Omni.Logical.Transform logicalTransform) &&
                logicalTransform.TryGetWorld(
                    out position, out Omni.Logical.Quaternion _, out Omni.Logical.Scalar _))
            {
                return true;
            }

            global::UnityEngine.Vector3 unityPosition = warpCamera.transform.position;
            return Omni.Logical.Position3.TryFromFloat3(
                new float3(unityPosition.x, unityPosition.y, unityPosition.z), out position);
        }

        /// <summary>
        /// 明示的に<c>sceneView.pivot</c>を書き換えた直後、次の<see cref="AbsorbViewportDelta"/>が
        /// 正しい基準を見られるよう、<see cref="ViewportState.LastUnityPivot"/>を現在値へ揃えます。
        /// </summary>
        /// <remarks>
        /// 呼び出し元がこの直前に既に<see cref="ViewportState.Pivot"/>（正本）を
        /// 新しい値へ書き換えている前提です。ここで<c>LastUnityPivot</c>を揃えないと、
        /// 次の<c>AbsorbViewportDelta</c>が<c>currentPivot - LastUnityPivot</c>として
        /// 「明示的な書き換え量」をもう一度差分として検出し、正本へ二重に加算してしまいます
        /// （実機で確認済み）。
        /// </remarks>
        private static void CaptureViewBasis(SceneView sceneView, ViewportState state)
        {
            RecordViewBasis(state, sceneView.pivot, GetPhysicalCameraOffset(sceneView));
            CaptureEditingProjectionBasis(sceneView, state);
        }

        /// <summary>
        /// 「最後に書いた物理ピボット」と「そのときのカメラオフセット」を同時に記録します。
        /// </summary>
        /// <remarks>
        /// 片方だけ書ける経路を残さないため、<see cref="ViewportState.LastUnityPivot"/>への
        /// 書き込みは全てここを通します。<see cref="ViewportState.LastPhysicalCameraOffset"/>の
        /// doc参照。
        /// </remarks>
        private static void RecordViewBasis(
            ViewportState state, global::UnityEngine.Vector3 pivot, global::UnityEngine.Vector3 physicalCameraOffset)
        {
            state.LastUnityPivot = pivot;
            state.LastPhysicalCameraOffset = physicalCameraOffset;
        }

        /// <summary>
        /// 正本(<see cref="ViewportState.Pivot"/>)を更新した後の物理状態の反映を、
        /// <b>全ての変更経路で共通の1つの手順</b>にします。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 呼び出し元は「新しい正本を決める」ところまでを行い、その反映はここへ委ねます。
        /// 以前は<see cref="FocusSelection"/>・<see cref="TryMoveCamera"/>・
        /// <see cref="TryTranslateCamera"/>・<see cref="TryRecenterPivot"/>・
        /// <see cref="TryApplyTrackballOrbitAroundTarget"/>がそれぞれ独自にこの手順を実装しており、
        /// <c>ClampCameraDistance</c>・<c>CaptureViewBasis</c>・<c>RestoreNativeGizmos</c>の
        /// どれを呼ぶかが経路ごとに食い違っていました。新しいナビゲーション機能を足すたびに
        /// 手順を思い出す必要があり、<b>同じ種類の不具合を作り込める構造そのもの</b>でした。
        /// </para>
        /// <para>
        /// <b>非仮想ビューポートでも正本から物理ピボットを導出します。</b>以前は経路ごとに
        /// 「対象のTransform位置」「増分の加算」などばらばらの書き方をしていましたが、
        /// いずれも結果は<c>正本 - Origin</c>と一致するはずの値でした。ここで一本化することで、
        /// 「物理ピボットは常に正本の写しである」という不変条件が経路によらず成立します。
        /// </para>
        /// <para>
        /// <b><see cref="ClampCameraDistance"/>を先に呼びます。</b>要求された
        /// <c>cameraDistance</c>が安全域を超えていると、直後の
        /// <see cref="ApplyViewportPhysicalState"/>が失敗して原点へ一瞬ピン留めされます
        /// （<see cref="TryRecenterPivot"/>が個別に対処していた「安全域のテレポート」）。
        /// 次フレームの<c>SyncClippingPlanes</c>でも縮みますが、その1フレームだけ実際に
        /// ピン留めが起きるため、全経路で先に縮めます。
        /// </para>
        /// </remarks>
        private static void CommitCameraState(
            SceneView sceneView, ViewportState state, global::UnityEngine.Vector3 physicalCameraOffset,
            bool preferObserverWarped = false, bool preserveOrbitPresentation = false)
        {
            using var commitScope = OmniPerformanceMarkers.SceneViewNavigationCommit.Auto();
            if (!preserveOrbitPresentation)
            {
                state.HasOrbitPresentation = false;
                state.OrbitPresentationResidual = double3.zero;
            }
            ClampCameraDistance(sceneView);

            // ClampCameraDistance は size を通じて cameraDistance を変更します。呼び出し前に
            // 取得した offset をそのまま使うと、クランプ前だけ安全域外だった場合に
            // TryResolveNativeGizmoPivot が不要に原点ピン留めしてしまいます。ここでは
            // クランプ後の Scene View 状態から必ず再構成します。
            physicalCameraOffset = GetPhysicalCameraOffset(sceneView);

            if (UsesVirtualViewport(sceneView))
            {
                ApplyViewportPhysicalState(
                    sceneView, state, physicalCameraOffset, preferObserverWarped);
            }
            else
            {
                if (TryResolveUnityPivotFrom(state.Pivot, out global::UnityEngine.Vector3 unityPivot))
                {
                    state.PivotWritePath = PivotWritePath.Native;
                    state.PivotPinned = false;
                    state.PivotJustReset = false;
                    WritePhysicalPivot(sceneView, state, unityPivot, physicalCameraOffset);
                }

                RestoreNativeGizmos(sceneView, state);
            }

            CaptureViewBasis(sceneView, state);
            sceneView.Repaint();
        }

        /// <summary>正本をUnity座標へ写します。</summary>
        private static bool TryResolveUnityPivotFrom(
            in Omni.Logical.Position3 logicalPivot, out global::UnityEngine.Vector3 unityPivot)
        {
            unityPivot = global::UnityEngine.Vector3.zero;
            if (!logicalPivot.TryToFloat3(out float3 value))
            {
                return false;
            }

            var candidate = new global::UnityEngine.Vector3(value.x, value.y, value.z);
            if (!IsFinite(candidate))
            {
                return false;
            }

            unityPivot = candidate;
            return true;
        }

        /// <summary>基準カメラのワールド位置を論理座標へ直し、注視点までのオフセットを加えます。</summary>
        private static bool TryResolvePivot(
            Camera warpCamera, global::UnityEngine.Vector3 pivotOffset, out Omni.Logical.Position3 logicalPivot)
        {
            logicalPivot = Omni.Logical.Position3.Zero;

            // LogicalTransformを持つカメラは固定小数点の値が正本です。floatのTransformを
            // 経由すると、遠方でここだけ精度を落としてしまいます。
            if (warpCamera.TryGetComponent(out Omni.Logical.Transform logicalTransform) &&
                logicalTransform.TryGetWorld(
                    out Omni.Logical.Position3 logicalCameraPosition, out Omni.Logical.Quaternion _, out Omni.Logical.Scalar _))
            {
                return TryAddUnityDelta(logicalCameraPosition, pivotOffset, out logicalPivot);
            }

            global::UnityEngine.Vector3 position = warpCamera.transform.position;
            if (!Omni.Logical.Position3.TryFromFloat3(
                    new float3(position.x, position.y, position.z),
                    out Omni.Logical.Position3 fromFloat))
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
        /// <para>
        /// 画角は透視を保つ下限（<see cref="SceneViewCameraSyncMath.MinimumPerspectiveFieldOfView"/>）以上にします。
        /// 基準カメラの望遠（約1°）をそのまま写すと、UnityがScene Viewのカメラを平行投影へ切り替え、Overlayが
        /// 平行投影用の欄を出し、Radialの仮想論理視点も外れて何も写らなくなっていました。
        /// </para>
        /// </remarks>
        private static void SyncFieldOfView(SceneView sceneView, Camera warpCamera)
        {
            if (sceneView.camera == null || sceneView.orthographic ||
                !SceneViewCameraSyncMath.TryResolveReferenceVerticalFov(warpCamera, out float desired))
            {
                return;
            }

            if (!SceneViewCameraSyncMath.TrySolvePerspectiveSetting(
                    desired,
                    sceneView.camera.orthographic,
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
        /// Scene Viewの指定が透視なのに、画角の設定が小さすぎてカメラが平行投影で描かれている状態を、Unityの既定の画角へ戻します。
        /// </summary>
        /// <remarks>
        /// 以前の<see cref="SyncFieldOfView"/>が基準カメラの望遠をそのまま写した設定（例0.52°、0.0077°）はレイアウトに
        /// 保存されて残ります。この状態ではOverlayが平行投影用の欄を出し、透視用の欄（モード切替）が消えるので、
        /// 利用者は画面から戻せません。透視の指定と食い違う平行投影のカメラは利用者が選べる状態ではないため、
        /// 見つけたら既定の画角へ戻し、理由を一度だけ記録します。
        /// </remarks>
        private static void RepairImplicitOrthographicFieldOfView(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null ||
                !SceneViewCameraSyncMath.IsImplicitlyOrthographic(
                    sceneView.orthographic,
                    sceneView.camera.orthographic,
                    sceneView.cameraSettings.fieldOfView))
            {
                return;
            }

            float previous = sceneView.cameraSettings.fieldOfView;
            sceneView.cameraSettings.fieldOfView = SceneViewCameraSyncMath.DefaultPerspectiveFieldOfView;
            Debug.LogWarning(
                "[Omni] Scene Viewの画角の設定（" + previous.ToString("G4") + "°）が小さすぎ、透視の指定のままカメラが平行投影で" +
                "描かれていたため、既定の" + SceneViewCameraSyncMath.DefaultPerspectiveFieldOfView.ToString("G4") + "°へ戻しました。");
        }

        /// <summary>
        /// 対数モードでScene View自身が中心のとき、実カメラのNear/Farに使う固定値です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// View Scale (M) = Camera.nearClipPlane / RadialCamera.nearClip なので、実カメラの
        /// Near Clipが変わるだけでMが動いてしまいます。Unity Dynamic Clippingに任せると
        /// シーン内容やカメラ距離で毎フレーム変わり得るため、対数モードでは固定値へ揃えて
        /// Mの計算を安定させます。ユーザーが編集したいのは論理側
        /// （<see cref="OmniEditorSettings.RadialNearClip"/>/
        /// <see cref="OmniEditorSettings.RadialFarClip"/>）であり、
        /// この実カメラ側の値そのものはOmniオーバーレイに出しません。
        /// </para>
        /// <para>
        /// <b>厳密な2の冪(2^-7)にしています。</b>0.01は2進小数として割り切れず、
        /// <see cref="RadialCamera.EffectiveLog2ViewScale"/>（GPUへ渡すMの対数）の計算に
        /// 丸め誤差を持ち込みます。<see cref="OmniEditorSettings.RadialNearClip"/>の
        /// 既定値は元々<c>LogicalPrecisionValidation.Resolution</c>由来の厳密な2の冪
        /// （分子側）なので、こちら（分母側）も2の冪へ揃えることで、Mの対数を
        /// <c>Omni.Core.LogicalPrecisionValidation.TryGetPowerOfTwoExponent</c>経由で厳密な整数として
        /// 求められます。0.01に近い値としてこれを選びました（0.0078125 = 2^-7）。
        /// </para>
        /// </remarks>
        internal const float RadialFixedCameraNearClip = 0.0078125f;

        /// <summary>
        /// 対数モードで実カメラへ固定する Far Clip です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>この値は View Scale (M) に影響しません。</b>M は Near Clip だけで決まるため
        /// （上記参照）、Far は描画範囲の都合だけで選べます。
        /// </para>
        /// <para>
        /// <b>10000 では小さすぎます。</b>対数モードの物理描画範囲として、過去に
        /// <c>cameraDistance</c> 約68万を観測したため、Radial描画予算は1e6を維持します。
        /// ただし <c>Screen position out of view frustum</c> のscreen zはカメラからの深度であり、
        /// Logical pivotや<c>cameraDistance</c>そのものではありません。
        /// </para>
        /// <para>
        /// 巨大な物理Scene View座標では、投影行列の明示代入によりUnityのcustom projection
        /// 経路で逆変換が退化し、同じnear/farの自動投影では出ないfrustum errorが発生します。
        /// 描画中のclip同期はRadialGlobalRenderSystemが自動投影の所有権を保ったまま行います。
        /// このエラーを理由にFarを増やしたり<c>cameraDistance</c>を制限したりしません。
        /// </para>
        /// </remarks>
        private const float RadialFixedCameraFarClip = 1000000f;

        /// <summary>Near/Farの書き戻しを止める閾値です。単位は描画メートル。</summary>
        private const float ClippingPlaneEpsilon = 0.0001f;

        /// <summary>
        /// <see cref="OmniEditorSettings.LogViewportReconstruction"/>診断ログを出す
        /// <c>delta</c>のノルムの閾値です。通常のオービット・見回しで1フレームに生じる微小な
        /// float差分は無視し、不連続な跳びだけを拾います。
        /// </summary>
        private const float ViewportReconstructionLogThreshold = 1.0f;

        /// <summary>
        /// 巨大な固定小数点値の距離計算・文字列化・Console同期出力を連続フレームで行わないための
        /// 最小間隔です。診断を有効にしてもEditor操作を自己妨害しない頻度へ抑えます。
        /// </summary>
        private const double ViewportReconstructionDiagnosticIntervalSeconds = 1.0;

        /// <summary>
        /// ObserverWarpedの放射方向native差分へ局所逆ヤコビアンを適用できる最大幅です。
        /// </summary>
        /// <remarks>
        /// 対数曲線の放射方向は圧縮座標で曲率を持つため、Sの1/4を超えると一次近似の
        /// 逆写像が「ユーザーの局所操作」ではなく指数的な距離変化を表してしまいます。
        /// </remarks>
        private const float ObserverWarpedMaxRadialStepScale = 0.25f;

        /// <summary>ObserverWarpedの接線方向で、方向変化を局所近似できるmapped半径の比率です。</summary>
        private const float ObserverWarpedMaxTangentialStepRatio = 0.25f;

        /// <summary>
        /// 1回のnative入力を局所逆ヤコビアンへ分割して適用できる最大ステップ数です。
        /// </summary>
        /// <remarks>
        /// S/4を超える実入力を丸ごと拒否すると、保持中のFPS移動キーやフレーム時間によって
        /// 同じ総移動量が受理／拒否へ分かれます。入力確認済みの差分だけを局所安全幅へ分け、
        /// 各段で基準位置を更新します。一方、この上限を超える不連続なproxy跳躍は従来どおり
        /// fail-openし、正本を動かさずcanonical proxyへ戻します。
        /// </remarks>
        private const int ObserverWarpedMaxIntegrationSubsteps = 64;

        /// <summary>proxyのfloat ULPが局所ステップ予算に占めてよい最大比率です。</summary>
        private const float ObserverWarpedMaxUlpOfLocalStep = 0.125f;

        /// <summary>proxyのfloat ULPがmapped半径に占めてよい最大比率です。</summary>
        private const float ObserverWarpedMaxUlpOfMappedRadius = 0.0625f;

        /// <summary>実測deltaがfloat ULPを何個分以上含むときだけnative移動として受理します。</summary>
        private const float ObserverWarpedMinimumMeasuredUlps = 8.0f;

        /// <summary>
        /// <c>cameraDistance</c>の上限を、
        /// <see cref="ResolveCameraPivotFloatLimit"/>に対する比率で定めます。
        /// </summary>
        /// <remarks>
        /// <see cref="TryResolveNativeGizmoPivot"/>は論理ピボットとカメラ位置の両方を同じ限界で
        /// 判定するため、両者の和が限界に収まる余地を残す必要があります。ここをカメラ側へ
        /// 割り当てる取り分とし、残りを論理ピボットが使えるようにします。
        /// </remarks>
        internal const float CameraDistanceLimitRatio = 0.25f;

        /// <summary>
        /// <see cref="ClampCameraDistance"/>が書き戻しを始める、上限に対する許容倍率です。
        /// </summary>
        internal const float CameraDistanceLimitTolerance = 1.01f;

        /// <summary>
        /// <see cref=RadialMode.SmoothLinearLog/>には恒等域が無いため、Unity Scene Viewの
        /// 内部状態を成立させるためだけに残す物理<c>cameraDistance</c>です。
        /// </summary>
        /// <remarks>
        /// この値は論理上の注視距離ではありません。これを超える距離は
        /// <see cref=ViewportState.Pivot/>へ移し、論理Eyeを維持します。
        /// 1mはNear Clipより十分大きく、float32で厳密に表現できる固定proxyです。
        /// </remarks>
        internal const float SmoothLinearLogCameraDistanceProxy = 1.0f;

        /// <summary>UnityのNear面より小さいproxyを避けるための最小値です。</summary>
        internal const float MinimumCameraDistanceProxy =
            RadialFixedCameraNearClip * NearFrameMinimumNearClipClearanceRatio;

        /// <summary>
        /// 回帰検証で、物理<c>cameraDistance</c>に依存せず論理Pivotへ距離を逃がす経路を
        /// 強制するための上限です。NaNは製品既定、正値は既定上限を縮める場合だけ有効です。
        /// </summary>
        internal static float CameraDistanceSafeCeilingOverrideForTesting { get; set; } = float.NaN;

        internal static float ResolveCameraDistanceSafeCeiling(SceneView sceneView)
        {
            float productMaximum =
                ResolveCameraPivotFloatLimit(sceneView) * CameraDistanceLimitRatio;
            if (sceneView != null && !sceneView.orthographic && UsesVirtualViewport(sceneView))
            {
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
                RadialSettings curve =
                    Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
                productMaximum = ResolveRadialCameraDistanceProxyCeiling(
                    in curve, productMaximum);
            }

            float testMaximum = CameraDistanceSafeCeilingOverrideForTesting;
            return float.IsFinite(testMaximum) && testMaximum > 0.0f
                ? Mathf.Min(productMaximum, testMaximum)
                : productMaximum;
        }

        /// <summary>
        /// Radial Scene Viewで<c>cameraDistance</c>へ許す物理proxy範囲を返します。
        /// </summary>
        /// <remarks>
        /// 写像（Smooth Log）には恒等域がないため、固定1mだけをUnityへ委ねます。
        /// floatピボットの安全上限を拡大しません。
        /// </remarks>
        internal static float ResolveRadialCameraDistanceProxyCeiling(
            in RadialSettings curve, float floatSafetyCeiling)
        {
            if (!float.IsFinite(floatSafetyCeiling) || !(floatSafetyCeiling > 0.0f))
            {
                return 0.0f;
            }

            // UnityのNear面より内側へpivotを置かない。
            // 超過分は論理側へ移すため、この床値は論理距離の意味を持ちません。
            float curveCeiling = Mathf.Max(SmoothLinearLogCameraDistanceProxy, MinimumCameraDistanceProxy);
            return Mathf.Min(floatSafetyCeiling, curveCeiling);
        }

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
                viewState == null)
            {
                return;
            }

            // Observer/比較モードは基準カメラのNear/Farを使うため下の同期は行いませんが、
            // Scene View自身のcameraDistanceを青天井にしてよい理由にはなりません。
            bool useVirtualViewport = UsesVirtualViewport(viewState);
            if (useVirtualViewport && !viewState.ExploreFromSceneView)
            {
                ClampCameraDistance(sceneView);
                return;
            }

            (float near, float far) = useVirtualViewport
                ? (RadialFixedCameraNearClip, RadialFixedCameraFarClip)
                : (OmniEditorSettings.instance.StandardSceneViewNearClip,
                   OmniEditorSettings.instance.StandardSceneViewFarClip);

            // カリング全OFFは「全表示」の診断契約です。Unity標準Scene ViewではRadial対応
            // Rendererも実Transformのまま描くため、固定10kmのcameraSettings farを越える対象を
            // GPU投影だけ一時拡張しても、Unityが次のRepaintで10kmへ戻してCPUカリングします。
            // dirty時だけ構築する集合Boundsキャッシュから必要値をO(1)で取得し、診断中だけ
            // cameraSettings正本も同じfarへ揃えます。通常カリングON／Radial／BRG性能経路は不変です。
            if (!useVirtualViewport &&
                Omni.Logical.OmniCullingDebug.DisableCulling &&
                RadialGlobalRenderSystem.TryGetRadialIdentityFarRequirement(
                    sceneView.camera,out float identityFar))
            {
                far=Mathf.Max(far,identityFar);
            }

            if (!(near > 0f) || !(far > near))
            {
                return;
            }

            bool clippingChanged=false;
            if (sceneView.cameraSettings.dynamicClip)
            {
                sceneView.cameraSettings.dynamicClip = false;
                clippingChanged=true;
            }

            if (Mathf.Abs(sceneView.cameraSettings.nearClip - near) >= ClippingPlaneEpsilon)
            {
                sceneView.cameraSettings.nearClip = near;
                clippingChanged=true;
            }

            if (Mathf.Abs(sceneView.cameraSettings.farClip - far) >= ClippingPlaneEpsilon)
            {
                sceneView.cameraSettings.farClip = far;
                clippingChanged=true;
            }

            ClampCameraDistance(sceneView);
            if(clippingChanged)
            {
                sceneView.Repaint();
            }
        }

        /// <summary>
        /// Scene Viewのズーム（<c>cameraDistance</c>）に上限を設けます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>cameraDistance</c>は論理位置とは無関係な、Unityのズーム設定（<c>sceneView.size</c>）
        /// 由来の値ですが、<see cref="TryResolveNativeGizmoPivot"/>の2段目が
        /// <c>unityPivot + physicalCameraOffset</c>（<c>|offset| = cameraDistance</c>）を判定するため、
        /// <b>論理ピボットがどれだけ安全でも、ズームアウトしすぎているだけで表現不能と判定されます。</b>
        /// </para>
        /// <para>
        /// Unity標準のホイール操作はズームへ素通しするため、ホイールを回し続けると
        /// <c>size</c>は乗算で青天井に増え得ます。実機では9.9e8まで育ち、
        /// 表現不能→原点ピン留め→回転で正本が押し出される、という連鎖の引き金になっていました。
        /// </para>
        /// <para>
        /// far clipは<see cref="RadialFixedCameraFarClip"/>で固定されており、それを超える
        /// ズームアウトは元々何も映しません。したがって上限を設けても体感上の損失はありません。
        /// </para>
        /// <para>
        /// <c>cameraDistance</c>は<c>size</c>とfovから導出される読み取り専用値なので、fovの
        /// 内部式を複製せず、現在の比率で<c>size</c>をスケールします。
        /// </para>
        /// </remarks>
        private static void ClampCameraDistance(SceneView sceneView)
        {
            float maximum = ResolveCameraDistanceSafeCeiling(sceneView);
            if (!(maximum > 0f) ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return;
            }

            float distance = sceneView.cameraDistance;
            float size = sceneView.size;
            if (!TryResolveCameraDistanceClamp(
                    distance, size, maximum, sceneView.rotation,
                    out float clamped, out _))
            {
                return;
            }

            if (state.PivotPinned)
            {
                // 原点ピン留め中の物理pivotは正本の1:1写しではありません。そこでEye保存補正を
                // 正本へ適用すると、cameraDistanceの調整だけで論理位置が動いてしまいます。
                // 物理距離だけを安全域へ縮め、正本は不変のままproxyを再構築します。
                WritePhysicalSize(sceneView, state, clamped);
                global::UnityEngine.Vector3 pinnedOffset = GetPhysicalCameraOffset(sceneView);
                if (UsesVirtualViewport(sceneView))
                {
                    ApplyViewportPhysicalState(sceneView, state, pinnedOffset);
                }

                CaptureViewBasis(sceneView, state);
                return;
            }

            if (!TryAddUnityDelta(
                    state.Pivot, GetPhysicalCameraOffset(sceneView), out var logicalEye))
            {
                return;
            }

            WritePhysicalSize(sceneView, state, clamped);
            // floatの「距離差×回転」を足すと相殺誤差が正本へ入ります。
            // 変更前後のoffsetをそれぞれLogicalへ取り込み、同じEyeからproxyだけを組み直します。
            if (!TryAddUnityDelta(logicalEye, -GetPhysicalCameraOffset(sceneView), out var compensatedPivot))
            {
                WritePhysicalSize(sceneView, state, size);
                return;
            }
            state.Pivot = compensatedPivot;

            // size縮小だけではEyeが前へ飛びます。縮めた物理offsetと同じ量を論理Pivotへ
            // 逃がしてから、現在の表示モードに対応する物理proxyを一度だけ再構築します。
            global::UnityEngine.Vector3 physicalCameraOffset = GetPhysicalCameraOffset(sceneView);
            if (UsesVirtualViewport(sceneView))
            {
                ApplyViewportPhysicalState(
                    sceneView, state, physicalCameraOffset);
            }
            else if (TryResolveUnityPivotFrom(
                         state.Pivot, out global::UnityEngine.Vector3 unityPivot))
            {
                state.PivotWritePath = PivotWritePath.Native;
                state.PivotPinned = false;
                state.PivotJustReset = false;
                WritePhysicalPivot(sceneView, state, unityPivot, physicalCameraOffset);
            }

            CaptureViewBasis(sceneView, state);
        }

        private static void WritePhysicalSize(SceneView sceneView, ViewportState state, float size)
        {
            state.ApplyingPhysicalState = true;
            try
            {
                sceneView.size = size;
            }
            finally
            {
                state.ApplyingPhysicalState = false;
            }
        }

        /// <summary>
        /// 物理<c>cameraDistance</c>を縮めても論理Eyeを不変にするsizeとPivot差分を解きます。
        /// </summary>
        internal static bool TryResolveCameraDistanceClamp(
            float distance, float size, float maximum, global::UnityEngine.Quaternion rotation,
            out float clampedSize, out global::UnityEngine.Vector3 logicalPivotDelta)
        {
            clampedSize = size;
            logicalPivotDelta = global::UnityEngine.Vector3.zero;
            if (!float.IsFinite(distance) || !float.IsFinite(size) ||
                !float.IsFinite(maximum) || !IsFinite(rotation) ||
                distance <= 0.0f || size <= 0.0f || maximum <= 0.0f ||
                distance <= maximum * CameraDistanceLimitTolerance)
            {
                return false;
            }

            clampedSize = size * (maximum / distance);
            float excess = distance - maximum;
            logicalPivotDelta = (rotation * global::UnityEngine.Vector3.back) * excess;
            if (!float.IsFinite(clampedSize) || clampedSize <= 0.0f ||
                Mathf.Approximately(clampedSize, size) ||
                !IsFinite(logicalPivotDelta))
            {
                clampedSize = size;
                logicalPivotDelta = global::UnityEngine.Vector3.zero;
                return false;
            }

            return true;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return;
            }

            // sceneView.pivotのsetterはScene GUIを同期的に再入させることがあります。この経路は
            // Omni自身の正本反映でありユーザー入力ではないため、差分吸収を含む処理を行いません。
            if (state.ApplyingPhysicalState)
            {
                return;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            Event current = Event.current;
            RecordFocusKeyDiagnostic("duringSceneGui", sceneView, current);
            if (OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting &&
                current != null &&
                current.type != EventType.Layout &&
                current.type != EventType.Repaint &&
                current.type != EventType.MouseMove)
            {
                Debug.Log(
                    "[SceneViewLogicalViewportController][DIAG] duringSceneGui " +
                    $"type={current.type} rawType={current.rawType} button={current.button} " +
                    $"alt={current.alt} pos={current.mousePosition} " +
                    $"focusedWindow={(EditorWindow.focusedWindow != null ? EditorWindow.focusedWindow.GetType().Name : "<none>")} " +
                    $"hotControl={GUIUtility.hotControl}");
            }
            state.SceneGuiEventRevision++;
            state.IsHandlingSceneGuiCallback = true;
            try
            {
            // Unity標準の視点操作はpivotの書き換えより先にGUIイベントとして届き、差分は次の
            // Layoutで初めて観測できます。ObserverWarpedのproxy量子化と区別するため、意味論だけを
            // stateへ持ち越します。Omni自身が入力を消費した場合は下で消去します。
            RecordNativeViewportManipulation(sceneView, current);

            // MouseDown等のサブイベントのたびにTools.hiddenを再アサートすると、Unity内部の
            // シーンビューのクリック解決（ピッキング）と競合し、選択中の対象とは別の対象を
            // クリックしても選択が切り替わらなくなる（実機で確認済みの不具合）。選択変更自体は
            // Selection.selectionChangedの専用購読が即座に拾うため、ここはLayoutだけに絞っても
            // 反応の遅れは生じない。
            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                RefreshRadialSelectionGuards();
            }

            // CameraSettingsの読み書きとcameraDistanceのクランプはLayoutで一度だけ行います。
            // Repaint/Mousedownごとに同じ値を取得・設定すると、Scene ViewのGUIイベント数に
            // 比例してEditor CPU時間が増え、setter由来の再描画も誘発し得ます。
            if (current == null || current.type == EventType.Layout)
            {
                RepairImplicitOrthographicFieldOfView(sceneView);
                SyncClippingPlanes(sceneView, viewState);
            }
            // Unity 6の標準Frame Selectedは、beforeSceneGuiより前にFをUsedへ変える場合が
            // あります。rawType=KeyDownは残るため、ここで論理フレーミングを最終確定します。
            if (current != null && current.type == EventType.Used &&
                ShouldHandleFocusKeyForTesting(
                    current, EditorGUIUtility.editingTextField, GUIUtility.hotControl) &&
                ReferenceEquals(EditorWindow.focusedWindow, sceneView) &&
                !IsNativeFlying(sceneView) && !OmniEditingShortcuts.IsTextInputFocused(sceneView) &&
                UsesVirtualViewport(sceneView) &&
                TryBeginFocusKeyInvocationForTesting() && FocusSelection(sceneView))
            {
                return;
            }
            bool useVirtualViewport=UsesVirtualViewport(sceneView);
            global::UnityEngine.Vector3 physicalCameraOffset=GetPhysicalCameraOffset(sceneView);

            // 基準カメラ同期は「ユーザー操作ではない視点の移動」です。先に処理して、
            // 下のパン・オービット差分の積み上げからは除外します。
            bool synced = TrySyncViewToWarpCamera(sceneView, viewState, state, useVirtualViewport);

            // 同期要求と開始入力が同じGUIイベントに重なっても、同期後の状態でその入力を
            // ルーターへ渡します。ここでMouseDown/ScrollWheelを捨てると、最初の操作だけが
            // 無反応になり、次の操作で初めて効くためです。
            // Pan / Orbit / Dolly / Wheelは一つのルーターが入力所有権を持つ。ここで
            // 引き取ったフレームはUnity標準pivot差分をLogical正本へ二重吸収しない。
            // RMB LookはUnity標準クラッチを残し、MouseDragの姿勢計算だけを設定済みの
            // World／View回転基準へ置き換えます。適用済み入力をnative pivot差分へ
            // 再吸収しない点は他Routerと同じです。
            bool omniLooking = OmniSpaceLookDriver.TryHandleSceneGui(sceneView, viewState);
            if (omniLooking)
            {
                state.NativeViewportInputPending = false;
                state.NativeViewportInputKindsPending = NativeViewportInputKind.None;
                return;
            }

            bool omniNavigating =
                OmniSceneNavigationGestureRouter.TryHandleSceneGui(sceneView, viewState);
            if (omniNavigating)
            {
                // OmniルーターはLogicalPivotを直接更新済みであり、同じ入力をUnity nativeの
                // pivot差分として次Layoutへ渡すと二重吸収になります。
                state.NativeViewportInputPending = false;
                state.NativeViewportInputKindsPending = NativeViewportInputKind.None;
                return;
            }

            // 自由飛行(RMB+WASD)がこのフレームの並進を正本へ直接書いた場合は、以下の標準の
            // 差分吸収をスキップします。飛行中はAbsorbViewportDelta自体を呼ばないことで、
            // ViewportState.PivotJustResetの唯一の読み手が飛行中は一度も動かなくなり、
            // 「表現不能な間ずっと差分を捨て続けて正本が二度と動かせなくなる」という
            // デッドロックが構造的に起きなくなります（詳細はOmniFreeFlightDriverのdoc参照）。
            bool navigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            if (!navigatorVisible)
            {
                OmniFreeFlightDriver.Cancel(sceneView, viewState);
            }

            OmniFreeFlightDriver.FreeFlightFrameResult freeFlightResult =
                OmniFreeFlightDriver.FreeFlightFrameResult.Inactive;
            bool navigating = false;
            if (!synced && navigatorVisible)
            {
                // TryDriveはFPSモードを検出しても、論理並進を実際に適用したLayoutだけを
                // 「このフレームの正本所有者」として返します。無入力・見回しだけのフレームは
                // Unity標準のpivot差分吸収へ流し、ゼロ移動のCommit/Repaintを発生させません。
                freeFlightResult = OmniFreeFlightDriver.TryDrive(sceneView, viewState);
                navigating = freeFlightResult ==
                    OmniFreeFlightDriver.FreeFlightFrameResult.AppliedTranslation;
            }
            if (navigating)
            {
                // FreeFlightもこのLayoutで正本を直接更新済みです。
                state.NativeViewportInputPending = false;
                state.NativeViewportInputKindsPending = NativeViewportInputKind.None;
            }
            else if (freeFlightResult == OmniFreeFlightDriver.FreeFlightFrameResult.ObserveNative)
            {
                // Bridgeが利用可能ならUnity標準FPSの並進は抑止済みです。KeyDownイベントだけを
                // 「実際にpivotが動いた」と誤認すると、setter由来丸めでObserver基底同期を外して
                // しまいます。MMB/Scrollなど標準pivotを動かし得るPointer入力は残します。
                state.NativeViewportInputKindsPending &= ~NativeViewportInputKind.FlightKey;
                state.NativeViewportInputPending =
                    state.NativeViewportInputKindsPending != NativeViewportInputKind.None;
            }

            bool nativeFlying = IsNativeFlying(sceneView);
            // 保持キーを差分吸収へ渡せるのは、実際にUnity標準FPSへ委譲している場合だけです。
            // BridgeがIdle/ObserveNativeの間はNativeFlySuppressorが標準並進を止めているので、
            // 古いKeyDownを実移動と誤認してObserver proxyの基底同期を解除してはいけません。
            bool nativeFallback =
                freeFlightResult == OmniFreeFlightDriver.FreeFlightFrameResult.NativeFallback ||
                (!navigatorVisible && nativeFlying);
            RefreshHeldNativeFlightInput(sceneView, nativeFlying, nativeFallback);

            // 正本の積算は1フレームに1回だけ行います。duringSceneGuiはLayout/Repaint/
            // MouseDrag/MouseMoveなどで1フレームに3〜5回呼ばれ、以前はそのたびに
            // 「正本→物理ピボット」（ApplyLogicalViewportPhysicalState）と
            // 「物理ピボット→正本」（差分吸収）の往復を繰り返していました。この往復は
            // 厳密な恒等写像ではない（ObserverWarped経路のTryMap/TryUnmapは対数距離
            // 500万m規模で数mの誤差を持ち、物理ピボット自体もfloat）ため、
            // 呼ばれた回数がそのまま誤差の累積回数になっていました。
            //
            // Layoutは毎フレーム必ず来るので入力を取りこぼしません。Layout以降に
            // Unityが動かしたピボットは、次のLayoutでまとめて1回だけ吸収されます。
            // その間の描画も正しく行われます——ResolveRenderContextが
            // 「まだ吸収していない差分」(sceneView.pivot - LastUnityPivot)を自分で
            // 足して描画用の論理ピボットを作るためです。
            if (!synced && !navigating &&
                (current == null || current.type == EventType.Layout))
            {
                AbsorbViewportDelta(
                    sceneView,state,useVirtualViewport,physicalCameraOffset,nativeFlying);
                PrepareNativeFlightStep(sceneView, state);
                TryFollowWarpCameraRelative(sceneView, viewState, state);
            }

            if (current != null && current.type == EventType.Repaint && state.FloatFallbackActive)
            {
                DrawPrecisionFallbackStatus();
            }

            if (current != null && current.type == EventType.Repaint)
            {
                DrawSourceSyncLockNotice(sceneView, viewState);
                OmniFreeFlightDriver.DrawSpeedGauge(sceneView, viewState);
                OmniApproachDriver.DrawWheelApproachHud(sceneView, viewState);
            }
            }
            finally
            {
                state.IsHandlingSceneGuiCallback = false;
            }
        }

        /// <summary>
        /// LogicalPivotをUnity標準Gizmoへ渡せる安全な物理ピボットへ変換します。
        /// </summary>
        /// <remarks>
        /// <paramref name="limit"/>は呼び出し側が<see cref="ResolveCameraPivotFloatLimit"/>で
        /// Scene Viewのモードから解決して渡します。<see cref="OmniEditorSpatialBoundary.FloatLimit"/>
        /// （オブジェクトのfinite proxy切替・境界キューブ・グリッド用）とは意図的に別の値です。
        /// メインのジオメトリ描画は固定小数点の正本から再構成されるためこの限界と無関係ですが、
        /// 剛体アンカー対象とグローバルシェーダー材質は物理ピボットから導出したカメラ位置を
        /// 直接読むため、対数(Radial)モードではより広い範囲まで物理表現を保つ意味があります。
        /// </remarks>
        internal static bool TryResolveNativeGizmoPivot(
            in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalCameraOffset, float limit,
            out global::UnityEngine.Vector3 unityPivot)
        {
            unityPivot = global::UnityEngine.Vector3.zero;
            if (!IsFinite(physicalCameraOffset) || !float.IsFinite(limit) || limit <= 0f ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        physicalCameraOffset.x,
                        physicalCameraOffset.y,
                        physicalCameraOffset.z),
                    out Omni.Logical.Vector3 logicalOffset) ||
                !Omni.Logical.Vector3.TryLength(logicalPivot.Value, out Omni.Logical.Scalar pivotMagnitude) ||
                !Omni.Logical.Vector3.TryLength(logicalOffset, out Omni.Logical.Scalar offsetMagnitude) ||
                !Omni.Logical.Scalar.TryAdd(pivotMagnitude, offsetMagnitude, out Omni.Logical.Scalar requiredMagnitude) ||
                !Omni.Logical.Scalar.TryFromFloat(limit, out Omni.Logical.Scalar logicalLimit) ||
                requiredMagnitude > logicalLimit ||
                !logicalPivot.TryToFloat3(out float3 relative))
            {
                return false;
            }

            unityPivot = new global::UnityEngine.Vector3(relative.x, relative.y, relative.z);
            return true;
        }

        internal static global::UnityEngine.Vector3 GetPhysicalCameraOffset(SceneView sceneView)
        {
            if (sceneView?.camera==null)
            {
                return global::UnityEngine.Vector3.zero;
            }

            // Scene View のカメラ位置は pivot - rotation * forward * cameraDistance です。
            // 絶対float座標の camera.position と pivot を引くと、遠方で桁落ちして
            // cameraDistance の意味を失うため、相対量だけから再構成します。
            float cameraDistance = sceneView.cameraDistance;
            if (float.IsFinite(cameraDistance) && cameraDistance >= 0f &&
                IsFinite(sceneView.rotation))
            {
                global::UnityEngine.Vector3 offset = -SceneViewCameraSyncMath.ComputePivotOffset(
                    sceneView.rotation, cameraDistance);
                if (IsFinite(offset))
                {
                    return offset;
                }
            }

            // Scene View が一時的に無効な距離・回転を返す場合だけ、既存の実カメラ値へ
            // フォールバックします。この値はUnity/GPU境界の診断用途にしか使いません。
            return sceneView.camera.transform.position-sceneView.pivot;
        }

        private static void MarkNativeViewportInput(
            ViewportState state, NativeViewportInputKind kind)
        {
            state.NativeViewportInputKindsPending |= kind;
            state.LastNativeViewportInputKind = kind;
            state.NativeViewportInputPending = true;
            state.NativeViewportInputRevision++;
            state.NativeViewportInputSceneGuiEventRevision = state.SceneGuiEventRevision;
        }

        /// <summary>
        /// Automation／診断が直接書き換えたScene View pivotを、次Layoutで吸収すべき
        /// 明示的なテスト入力として記録します。
        /// </summary>
        /// <remarks>
        /// 本番のGUI入力を偽装せず、<see cref="RecordNativeViewportManipulation"/>と同じ保留入力
        /// 契約へ入れます。Observer proxyのsetter丸めとは区別されるため、検証だけが正本を
        /// 動かす隠れた経路にはなりません。
        /// </remarks>
        internal static bool TryMarkProgrammaticViewportManipulation(SceneView sceneView)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return false;
            }

            MarkNativeViewportInput(state, NativeViewportInputKind.Verification);
            return true;
        }

        /// <summary>
        /// Scene Viewの実入力を、pivot差分が届く次Layoutまで記録します。
        /// </summary>
        /// <remarks>
        /// <see cref="OnSceneGui"/>と、同じイベント意味論を再現するEditor統合テストから呼びます。
        /// これはテスト専用の迂回路ではなく、遠方Observer proxyのsetter由来丸めと、Unity標準の
        /// Pan / Look / Wheel / FPS飛行を区別する入力境界です。
        /// </remarks>
        internal static void RecordNativeViewportManipulation(SceneView sceneView, Event input)
        {
            if (sceneView == null || input == null ||
                !TryGetState(sceneView, out ViewportState state))
            {
                return;
            }

            if (TryGetNativeFlightKeyMask(input.keyCode, out NativeFlightKeyMask flightKey))
            {
                if (Tools.viewTool != ViewTool.FPS)
                {
                    state.NativeFlightKeysHeld = NativeFlightKeyMask.None;
                    state.NativeViewportInputKindsPending &= ~NativeViewportInputKind.FlightKey;
                    state.NativeViewportInputPending =
                        state.NativeViewportInputKindsPending != NativeViewportInputKind.None;
                    return;
                }

                // Unity's shortcut handler can consume the event before duringSceneGui.
                // Recognize the original transition when Unity retains it in rawType.
                // Events consumed before delivery are covered by the native input sample.
                if (input.rawType == EventType.KeyDown)
                {
                    state.NativeFlightKeysHeld |= flightKey;
                    MarkNativeViewportInput(state, NativeViewportInputKind.FlightKey);
                }
                else if (input.rawType == EventType.KeyUp)
                {
                    state.NativeFlightKeysHeld &= ~flightKey;
                }

                return;
            }

            if (input.type == EventType.MouseUp && input.button == 1)
            {
                // RMBを離した時点で、取り逃したKeyUpによる保持入力を持ち越さない。
                state.NativeFlightKeysHeld = NativeFlightKeyMask.None;
                return;
            }

            if (IsNativeViewportManipulationInput(input))
            {
                // RMB 単独は両投影で eye 固定の Look として取り込みます。Unity 正投影側が
                // pivot 中心で再構成した位置も並進にはせず、次 Layout で同じ eye へ戻します。
                // MMB / Alt+LMB / Wheel と移動キーは正当な並進として別に扱います。
                NativeViewportInputKind kind = NativeViewportInputKind.Pointer;
                if (input.type != EventType.MouseDrag || input.button != 1 || input.alt ||
                    sceneView.in2DMode || sceneView.isRotationLocked)
                {
                    kind |= NativeViewportInputKind.PointerTranslation;
                }
                MarkNativeViewportInput(state, kind);
            }

            if (Tools.viewTool != ViewTool.FPS)
            {
                state.NativeFlightKeysHeld = NativeFlightKeyMask.None;
                state.NativeViewportInputKindsPending &= ~NativeViewportInputKind.FlightKey;
                state.NativeViewportInputPending =
                    state.NativeViewportInputKindsPending != NativeViewportInputKind.None;
            }
        }

        /// <summary>
        /// Unity標準FPSへ委譲中の保持キーを、次Layoutの実入力として再通知します。
        /// </summary>
        /// <remarks>
        /// Omniが並進を所有している間は再通知しません。Unity標準飛行へ委譲中は、shortcutに
        /// 消費されGUIへ届かなかったキーもInputBridgeの実移動ベクトルから確認します。
        /// GUIで観測した保持キーも使用します。FPSクラッチだけでは移動とみなしません。
        /// </remarks>
        internal static void RefreshHeldNativeFlightInput(
            SceneView sceneView, bool isNativeFlying, bool isNativeFallback)
        {
            var nativeInput = isNativeFlying && isNativeFallback
                ? OmniSceneNavigationInputBridge.GetInputState(out _)
                : OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle;
            RefreshHeldNativeFlightInput(sceneView, isNativeFlying, isNativeFallback, nativeInput);
        }

        internal static void RefreshHeldNativeFlightInput(
            SceneView sceneView, bool isNativeFlying, bool isNativeFallback,
            OmniSceneNavigationInputBridge.SceneNavigationInputState nativeInput)
        {
            if (sceneView == null || !TryGetState(sceneView, out ViewportState state))
            {
                return;
            }

            if (Tools.viewTool != ViewTool.FPS)
            {
                state.NativeFlightKeysHeld = NativeFlightKeyMask.None;
                state.NativeViewportInputKindsPending &= ~NativeViewportInputKind.FlightKey;
                state.NativeViewportInputPending =
                    state.NativeViewportInputKindsPending != NativeViewportInputKind.None;
                return;
            }

            if (!isNativeFlying || !isNativeFallback) return;

            if (nativeInput == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active ||
                state.NativeFlightKeysHeld != NativeFlightKeyMask.None)
            {
                MarkNativeViewportInput(state, NativeViewportInputKind.FlightKey);
            }
        }

        /// <summary>
        /// Unity native inputが「RMB単独の見回し」だけであり、Logical eyeを厳密に
        /// 維持しなければならないかを返します。
        /// </summary>
        internal static bool ShouldPreserveLogicalEyeForNativeInputForTesting(
            int pendingInputKindMask)
        {
            NativeViewportInputKind kinds = (NativeViewportInputKind)pendingInputKindMask;
            // FPS は RMB Look だけでも有効になるため、並進の証拠には使いません。
            return (kinds & NativeViewportInputKind.Pointer) != 0 &&
                (kinds & (NativeViewportInputKind.PointerTranslation |
                          NativeViewportInputKind.FlightKey |
                          NativeViewportInputKind.Verification)) == NativeViewportInputKind.None;
        }

        private static bool TryPreserveLogicalEyeDuringNativeLook(
            ViewportState state, global::UnityEngine.Vector3 currentPhysicalCameraOffset)
        {
            if (!TryAddUnityDelta(state.Pivot, state.LastPhysicalCameraOffset, out var previousEye) ||
                !TryAddUnityDelta(previousEye, -currentPhysicalCameraOffset, out var nextPivot))
                return false;
            state.Pivot = nextPivot;
            return true;
        }

        internal static string DescribeNativeInputForDiagnostics(SceneView sceneView)
        {
            return TryGetState(sceneView, out var state)
                ? $"pending={state.NativeViewportInputKindsPending}; held={state.NativeFlightKeysHeld}; FPS={Tools.viewTool == ViewTool.FPS}; nativeFlight={state.NativeFlightStepDiagnostic}; integrated={state.NativeFlightIntegratedSteps}"
                : "Unavailable";
        }

        /// <summary>Unity標準の視点移動を発生させ得る入力だけを返します。</summary>
        private static bool IsNativeViewportManipulationInput(Event input)
        {
            switch (input.type)
            {
                case EventType.MouseDrag:
                    // MMB Pan、RMB Look、Alt+LMB Orbit。通常のLMB選択・Transform操作は含めない。
                    return input.button == 1 || input.button == 2 ||
                        (input.button == 0 && input.alt);

                case EventType.ScrollWheel:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>FPS飛行へ対応するキーをビットへ変換します。</summary>
        private static bool TryGetNativeFlightKeyMask(KeyCode keyCode, out NativeFlightKeyMask mask)
        {
            mask = keyCode switch
            {
                KeyCode.W or KeyCode.UpArrow => NativeFlightKeyMask.Forward,
                KeyCode.S or KeyCode.DownArrow => NativeFlightKeyMask.Backward,
                KeyCode.A or KeyCode.LeftArrow => NativeFlightKeyMask.Left,
                KeyCode.D or KeyCode.RightArrow => NativeFlightKeyMask.Right,
                KeyCode.Q => NativeFlightKeyMask.Down,
                KeyCode.E => NativeFlightKeyMask.Up,
                _ => NativeFlightKeyMask.None,
            };
            return mask != NativeFlightKeyMask.None;
        }

        /// <summary>
        /// 物理ピボット・カメラ位置の表現限界を、Scene Viewのモードから解決します。
        /// </summary>
        /// <remarks>
        /// 対数(Radial)モード（<see cref="UsesVirtualViewport(SceneView)"/>が真）は
        /// <see cref="OmniEditorSettings.CameraPivotFloatLimit"/>（既定1,000,000m）、
        /// 標準(Unity)モードは<see cref="OmniEditorSpatialBoundary.FloatLimit"/>（既定10,000m、
        /// オブジェクトの安全域と同じ値）を使います。
        /// </remarks>
        internal static float ResolveCameraPivotFloatLimit(SceneView sceneView)
        {
            return UsesVirtualViewport(sceneView)
                ? (float)OmniEditorSettings.instance.CameraPivotFloatLimit
                : OmniEditorSpatialBoundary.FloatLimit;
        }

        private static void ApplyViewportPhysicalState(
            SceneView sceneView,ViewportState state,global::UnityEngine.Vector3 physicalCameraOffset,
            bool preferObserverWarped = false)
        {
            if (!preferObserverWarped && TryResolveNativeGizmoPivot(
                    state.Pivot,physicalCameraOffset,
                    ResolveCameraPivotFloatLimit(sceneView),out global::UnityEngine.Vector3 unityPivot))
            {
                if (state.HasOrbitPresentation && state.OrbitPresentationEye.TryToFloat3(out float3 eye))
                {
                    double3 pivot = (double3)eye + state.OrbitPresentationResidual -
                        new double3(physicalCameraOffset.x, physicalCameraOffset.y, physicalCameraOffset.z);
                    unityPivot = new global::UnityEngine.Vector3((float)pivot.x, (float)pivot.y, (float)pivot.z);
                }
                state.PivotPinned=false;
                state.PivotJustReset=false;
                state.ObserverWarpedBasisSyncPending=false;
                state.PivotWritePath=PivotWritePath.Native;
                WritePhysicalPivot(sceneView,state,unityPivot,physicalCameraOffset);
                RestoreNativeGizmos(sceneView,state);
                return;
            }

            // 素の変換が失敗した（安全域を超えて表現不能な）ときだけ、基準カメラ(Observer)
            // モードならワープ後の位置を試す。ここを素の変換より先に試すと、通常距離
            // （曲線の線形域を出た直後、既定設定ならわずか10ユニット超）でも毎フレーム
            // Rへ向かって圧縮された位置へ強制的に再構成されてしまい、基準カメラを
            // 切り替えただけで見た目が飛ぶ回帰を起こす（実機で確認済み）。
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (TryResolveObserverModeGizmoPivot(
                    viewState, sceneView, Omni.Logical.SceneViewRenderContext.None,
                    state.Pivot, physicalCameraOffset, out global::UnityEngine.Vector3 observerPivot))
            {
                state.PivotPinned=false;
                state.PivotJustReset=false;
                // setter直後の遠方float丸めはユーザー入力ではない。実入力を受けるまで、
                // 差分はLogicalPivotへ入れず基底だけを同期する。
                state.ObserverWarpedBasisSyncPending=true;
                state.ObserverWarpedBasisInputRevision=state.NativeViewportInputRevision;
                // 同一Scene GUI callback内の開始入力は保持する。一方、Editor update等の外部から
                // proxyを書いた場合は前callbackの保留入力を再利用してはいけないため、同値照合を
                // 意図的に無効なrevisionへ退避する。
                state.ObserverWarpedBasisSceneGuiEventRevision =
                    state.IsHandlingSceneGuiCallback
                        ? state.SceneGuiEventRevision
                        : ulong.MaxValue;
                state.PivotWritePath=PivotWritePath.ObserverWarped;
                WritePhysicalPivot(sceneView,state,observerPivot,physicalCameraOffset);
                RestoreNativeGizmos(sceneView,state);
                return;
            }

            // ピン留めへ「入った瞬間」だけ合図を立てます。ここを無条件にすると、
            // ピン留めが続く限り毎フレーム立て直すことになり、消費側
            // （AbsorbViewportDelta）が毎フレーム差分を捨て続けます。消費側のdocが
            // 「読んだら即座に消費し、次のフレーム以降は通常どおり差分を積み上げます」と
            // 書いている設計意図が、それでは成立しません。実際、ピン留め中はUnity純正の
            // Panが永久に効かなくなっていました（verify-sceneview:absorb-crossで
            // 24回中22回の入力が失われることを自動再現済み）。
            if (!state.PivotPinned)
            {
                state.PivotJustReset=true;
            }

            state.PivotPinned=true;
            state.ObserverWarpedBasisSyncPending=false;
            state.PivotWritePath=PivotWritePath.PinnedToOrigin;
            if (!state.IsHandlingSceneGuiCallback)
            {
                // Editor updateやAPI呼び出しからのピン留めは、過去のGUI入力を次のsetter通知へ
                // 持ち越してはいけません。同じScene GUI callback内の実入力だけは保持します。
                state.NativeViewportInputPending=false;
                state.NativeViewportInputKindsPending=NativeViewportInputKind.None;
            }
            WritePhysicalPivot(
                sceneView,state,global::UnityEngine.Vector3.zero,physicalCameraOffset);
            SuppressNativeGizmos(sceneView,state);
        }

        /// <summary>
        /// 物理pivotの書き戻しと、そのsetter後にUnityが確定した値を使う差分基底の更新を
        /// 不可分に行います。
        /// </summary>
        private static void WritePhysicalPivot(
            SceneView sceneView, ViewportState state,
            global::UnityEngine.Vector3 pivot,
            global::UnityEngine.Vector3 physicalCameraOffset)
        {
            state.ApplyingPhysicalState = true;
            try
            {
                sceneView.pivot = pivot;
            }
            finally
            {
                state.ApplyingPhysicalState = false;
            }

            // setterが内部で量子化した場合も、次の差分は実際に確定した物理値から測ります。
            RecordViewBasis(state, sceneView.pivot, physicalCameraOffset);
        }

        /// <summary>
        /// 基準カメラ(Observer)モードで、Scene Viewカメラ自身の物理ピボットを、
        /// 実描画のオブジェクト配置と同じ規則（基準カメラRからの相対位置を対数ワープで
        /// 圧縮する）で再構成します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 自己中心モードでは、実描画（<see cref="RadialGlobalRenderSystem.TryCreateCameraScopedRadialTransform"/>の
        /// <c>IsSelfCentered</c>分岐）がカメラ自身を中心にワープするため、物理ピボットが
        /// 原点付近へピン留めされても、実描画側の中心（<c>RadialGlobalEditorAnchor</c>、
        /// 毎フレームcamera.transform.positionへ同期）と一致し続け、食い違いません
        /// （既存の<see cref="TryResolveNativeGizmoPivot"/>経路で問題ありません）。
        /// </para>
        /// <para>
        /// しかし基準カメラ(Observer)モードでは、実描画は基準カメラR自身の論理位置を中心に
        /// ワープする一方、Scene Viewカメラ自身の物理ピボットはUnity標準のfloat変換
        /// （<see cref="TryResolveNativeGizmoPivot"/>）のままだと、Rとは無関係に原点へ
        /// ピン留めされ得ます。その瞬間、「コンテンツはRを中心に正しい位置にあるのに、
        /// 目だけが無関係な原点付近へ飛ぶ」という食い違いが生じ、3D画面が実際にテレポート
        /// して見えます（実機で確認済みの不具合）。
        /// </para>
        /// <para>
        /// この関数は、Scene Viewカメラ自身もRを中心とした同じワープ曲線で再構成することで
        /// この食い違いを解消します。<see cref="RadialSettings.TryMap"/>は実距離がどれだけ
        /// 大きくても有界な値を返すため、Rが有限で表現可能な位置にある限りこの経路は
        /// 常に成功し、原点ピン留めが不要になります。Rに近い範囲（曲線の線形域）では
        /// 素の変換とほぼ同じ値になるため、通常距離での見た目には影響しません。
        /// </para>
        /// <para>
        /// <b>圧縮するのはpivot自身ではなく、pivotに<paramref name="physicalCameraOffset"/>を
        /// 加えた「カメラの位置」です。</b>Unity標準の見回し(FPS Look、RMBドラッグ)は
        /// カメラ位置を固定したままpivotを<c>カメラ位置 + rotation*forward*cameraDistance</c>へ
        /// 動かします。もしpivot自身を直接圧縮していると、見回すだけでpivotがこの項の分だけ
        /// 振れ、圧縮後の値も非線形に暴れます（対数圧縮では線形なオフセットになりません。
        /// 実機で確認済み: RMBドラッグしながらWASDすると正本が動かない）。カメラ位置は
        /// 見回し中は不変なので、これを基準に圧縮すれば見回しの影響を受けません。
        /// <c>LogicalPivot</c>自体は「pivotの論理値」という意味を保つため、圧縮の前後で
        /// <paramref name="physicalCameraOffset"/>を加算・減算するだけの単純な変換で
        /// 元の意味へ戻します（<see cref="TryGetCameraPosition"/>が既に
        /// <c>logicalCameraPosition = LogicalPivot + physicalOffset</c>という同じ加算規約を
        /// 使っているのと揃えています）。<see cref="TryReconstructObserverModePivot"/>と
        /// 対になる式です。
        /// </para>
        /// <para>
        /// 探索モードでは設定元カメラが選ばれていても圧縮基準はScene View自身です。
        /// この関数は観察モードでだけ実カメラを圧縮基準として使い、探索時は既存の
        /// <see cref="TryResolveNativeGizmoPivot"/>経路へフォールスルーします。
        /// </para>
        /// </remarks>
        internal static bool TryResolveObserverModeGizmoPivot(
            OmniViewState viewState, SceneView sceneView, in Omni.Logical.SceneViewRenderContext context,
            in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalCameraOffset, out global::UnityEngine.Vector3 unityPivot)
        {
            unityPivot = global::UnityEngine.Vector3.zero;
            if (viewState == null || !viewState.IsRadialSceneViewActive ||
                viewState.ExploreFromSceneView)
            {
                return false;
            }

            Camera referenceCamera = Omni.Logical.WarpCameraSelection.Resolve(viewState);
            if (referenceCamera == null)
            {
                return false;
            }

            if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    viewState, sceneView, in context, out Omni.Logical.Position3 reference) ||
                !TryAddUnityDelta(logicalPivot, physicalCameraOffset, out Omni.Logical.Position3 logicalCameraPosition) ||
                !Omni.Logical.Position3.TryDifference(logicalCameraPosition, reference, out Omni.Logical.Vector3 relative))
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
            if (!curve.TryMap(relative, out float3 mapped))
            {
                return false;
            }

            global::UnityEngine.Vector3 eyePhysical = referenceCamera.transform.position +
                new global::UnityEngine.Vector3(mapped.x, mapped.y, mapped.z);
            unityPivot = eyePhysical - physicalCameraOffset;
            return IsFinite(unityPivot);
        }

        /// <summary>
        /// <see cref="TryResolveObserverModeGizmoPivot"/>の逆写像です。基準カメラ(Observer)モードで
        /// 書き込まれた物理ピボット（対数圧縮後の値）から、論理ピボットを再構成します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>ユーザー操作の差分を吸収する用途で使ってはいけません。</b>ここは
        /// <b>自分が書いた</b>物理ピボットを読み戻すための厳密な逆写像であり、Unity純正の
        /// Panなどが圧縮空間へ足した差分を含む値を入れると、逆写像（指数関数）がその差分ごと
        /// 増幅し、1手ごとに桁が飛びます（実測: S=1のカーブで50mのPanが1.7e21→1.9e36→2.1e51 m）。
        /// 差分の吸収には<see cref="TryResolveObserverModeDelta"/>（向き＋局所倍率）を
        /// 使ってください。現在この関数の呼び出し元は、順写像との対称性を固定する
        /// EditModeテストだけです。
        /// </para>
        /// <para>
        /// <b>差分ではなく、常に<paramref name="physicalPivot"/>1つから丸ごと再構成します。</b>
        /// ObserverWarped経路の物理ピボットはUnity単位の1:1写しではなく、「基準カメラRからの
        /// 相対論理位置を<see cref="RadialSettings.TryMap"/>で対数圧縮した値」です。前フレームからの
        /// 生差分をそのまま論理メートルとして加算すると、Rから遠いほど（曲線の微分が小さいほど）
        /// 加算量が実際の論理移動量よりオーダーで小さくなり、見た目が凍結します
        /// （<see cref="AbsorbViewportDelta"/>のdoc参照、実機で確認済み）。
        /// <see cref="RadialSettings.TryUnmap"/>は<see cref="RadialSettings.TryMap"/>と対称・
        /// Logical正本で往復を検証しているため（<c>LogicalLinearReferenceMeshRenderer</c>のTransform
        /// ギズモ書き戻しと同じ前例）、毎フレーム物理ピボットから丸ごと再導出する方が、
        /// 差分を蓄積するより単純かつ誤差が蓄積しません。
        /// </para>
        /// <para>
        /// <b>逆写像するのは<paramref name="physicalPivot"/>自身ではなく、
        /// <paramref name="physicalCameraOffset"/>を加えた「カメラの位置」です。</b>
        /// Unity標準の見回し(FPS Look)はカメラ位置を固定したままpivotを動かすため、pivot自身を
        /// 直接逆写像すると、見回しただけで結果が暴れます（<see cref="TryResolveObserverModeGizmoPivot"/>の
        /// doc参照。実機で確認済み: RMBドラッグしながらWASDすると正本が動かない、または
        /// 逆写像がオーバーフローして正本が据え置かれたままになる）。カメラ位置
        /// （<c>pivot + physicalCameraOffset</c>）は見回し中は不変なので、これを基準に
        /// 逆写像すれば、Unityの公式な意味論（見回しではカメラ位置が変わらない）どおり
        /// <c>LogicalPivot + physicalCameraOffset</c>（論理カメラ位置）が見回し中不変になります
        /// （<c>LogicalPivot</c>自体は<see cref="AbsorbViewportDelta"/>の素の経路と同じく、
        /// オフセットの変化分だけ動きます。これは仕様であり不具合ではありません）。
        /// </para>
        /// <para>
        /// 基準カメラR自身が毎フレーム動きうるため（<see cref="Omni.Logical.WarpCameraSelection.
        /// TryResolveEffectiveRadialCenter"/>が都度再解決するのと同じ理由）、ここでも常に
        /// <b>現在の</b>Rを使います。前フレームのRをキャッシュしないことで、Rが動いた分も
        /// 自然に正しく反映されます。
        /// </para>
        /// </remarks>
        internal static bool TryReconstructObserverModePivot(
            OmniViewState viewState, SceneView sceneView, in Omni.Logical.SceneViewRenderContext context,
            global::UnityEngine.Vector3 physicalPivot, global::UnityEngine.Vector3 physicalCameraOffset, out Omni.Logical.Position3 logicalPivot)
        {
            logicalPivot = Omni.Logical.Position3.Zero;
            if (viewState == null || !viewState.IsRadialSceneViewActive ||
                viewState.ExploreFromSceneView)
            {
                return false;
            }

            Camera referenceCamera = Omni.Logical.WarpCameraSelection.Resolve(viewState);
            if (referenceCamera == null)
            {
                return false;
            }

            if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    viewState, sceneView, in context, out Omni.Logical.Position3 reference))
            {
                return false;
            }

            global::UnityEngine.Vector3 cameraPosition = physicalPivot + physicalCameraOffset;
            global::UnityEngine.Vector3 mappedFloat = cameraPosition - referenceCamera.transform.position;
            if (!IsFinite(mappedFloat))
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
            if (!curve.TryUnmap(
                    new float3(mappedFloat.x, mappedFloat.y, mappedFloat.z),
                    out Omni.Logical.Vector3 relative) ||
                !Omni.Logical.Position3.TryAdd(
                    reference, relative, out Omni.Logical.Position3 logicalCameraPosition))
            {
                return false;
            }

            return TryAddUnityDelta(logicalCameraPosition, -physicalCameraOffset, out logicalPivot);
        }

        /// <summary>
        /// 圧縮空間(ObserverWarped)での物理ピボットの差分を、局所倍率で割り戻して
        /// 論理空間の移動量へ変換します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>圧縮空間の差分をそのまま逆写像してはいけません。</b>対数ワープの逆写像は
        /// 指数関数なので、圧縮空間での小さな移動が論理空間では桁違いの距離になります。
        /// 実測では<c>S=1</c>のカーブで50mのPanが 1.7e21 → 1.9e36 → 2.1e51 m と
        /// 1手ごとに約10^15倍へ発散しました
        /// （<c>verify-sceneview:observer-absorb</c>で自動再現）。以前この経路は
        /// 物理ピボット全体を<c>TryUnmap</c>で逆写像していたため、Unity純正のPanが
        /// 圧縮空間へ足した生の差分がそのまま指数関数に入っていました。
        /// </para>
        /// <para>
        /// 対処は<see cref="Omni.Logical.LinearReferenceMeshRenderer"/>の対数側ギズモが
        /// 同じ問題に対して既に採っている方法をそのまま使います——移動量の<b>向きだけ</b>を
        /// 論理空間の移動方向として使い、長さはその方向の局所倍率
        /// （放射方向は<c>f'(d)</c>、接線方向は<c>f(d)/d</c>）で割り戻します。
        /// 結果は現在位置での一次近似になり、指数的な増幅が起きません。
        /// </para>
        /// </remarks>
        private static bool TryResolveObserverModeDelta(
            OmniViewState viewState, SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Logical.Position3 currentPivot, global::UnityEngine.Vector3 lastPhysicalCameraOffset,
            global::UnityEngine.Vector3 lastPhysicalCameraPosition, global::UnityEngine.Vector3 currentPhysicalCameraPosition,
            global::UnityEngine.Vector3 mappedDelta, out Omni.Logical.Vector3 logicalDelta,
            out ObserverWarpedDeltaRejectionReason rejectionReason)
        {
            logicalDelta = Omni.Logical.Vector3.Zero;
            rejectionReason = ObserverWarpedDeltaRejectionReason.InvalidInput;
            if (viewState == null || !viewState.IsRadialSceneViewActive ||
                viewState.ExploreFromSceneView ||
                !IsFinite(lastPhysicalCameraOffset) || !IsFinite(lastPhysicalCameraPosition) ||
                !IsFinite(currentPhysicalCameraPosition) || !IsFinite(mappedDelta) ||
                mappedDelta == global::UnityEngine.Vector3.zero ||
                !Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    viewState, sceneView, in context, out Omni.Logical.Position3 reference) ||
                // state.LogicalPivot は注視点です。局所ヤコビアンの基準は必ず、直前に
                // 記録したオフセットを加えた実カメラ位置にする必要があります。現在の
                // オフセットを使うと、同フレームのRMB見回しがカーブ上の別地点として
                // 誤解釈され、Panと見回しを同時に行ったときに数値誤差が増幅します。
                !TryAddUnityDelta(
                    currentPivot, lastPhysicalCameraOffset,
                    out Omni.Logical.Position3 currentCamera) ||
                !Omni.Logical.Position3.TryDifference(
                    currentCamera, reference, out Omni.Logical.Vector3 relative))
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState);
            if (!TryResolveObserverNativeProxySubstepCount(
                    curve, relative, mappedDelta, out int substepCount, out rejectionReason))
            {
                return false;
            }

            // native入力の発生頻度はEditorのLayout間隔に依存します。同じ移動が0.3mずつ
            // 3 Layoutで届く場合と0.9mを1 Layoutで受ける場合を、同じ局所積分へ正規化します。
            // 各区間ではworld proxyの実際のfloat端点を使い、ULP不足を細分化で隠しません。
            Omni.Logical.Vector3 integratedDelta = Omni.Logical.Vector3.Zero;
            Omni.Logical.Vector3 stepRelative = relative;
            global::UnityEngine.Vector3 stepStart = lastPhysicalCameraPosition;
            for (int stepIndex = 0; stepIndex < substepCount; stepIndex++)
            {
                float progress = (stepIndex + 1.0f) / substepCount;
                global::UnityEngine.Vector3 stepEnd = stepIndex == substepCount - 1
                    ? currentPhysicalCameraPosition
                    : global::UnityEngine.Vector3.LerpUnclamped(
                        lastPhysicalCameraPosition, currentPhysicalCameraPosition, progress);
                global::UnityEngine.Vector3 mappedStep = stepEnd - stepStart;

                // nativeのScene View pivotは圧縮空間のproxyです。各局所区間がfloat32分解能を
                // 満たさなければ、入力を粗く丸めて受理せず正本不変でfail-openします。
                if (!TryValidateObserverNativeProxyDelta(
                        curve, stepRelative, mappedStep, stepStart, stepEnd,
                        out rejectionReason) ||
                    !TryResolveObserverInverseJacobian(
                        curve, stepRelative, mappedStep, out Omni.Logical.Vector3 stepDelta) ||
                    !Omni.Logical.Vector3.TryAdd(
                        integratedDelta, stepDelta, out Omni.Logical.Vector3 nextIntegratedDelta) ||
                    !Omni.Logical.Vector3.TryAdd(
                        stepRelative, stepDelta, out Omni.Logical.Vector3 nextStepRelative))
                {
                    if (rejectionReason == ObserverWarpedDeltaRejectionReason.None)
                    {
                        rejectionReason =
                            ObserverWarpedDeltaRejectionReason.InverseJacobianUnavailable;
                    }

                    return false;
                }

                // LogicalVector3.TryAdd は失敗時に out を初期化します。同じ変数を in/out の
                // 両方へ渡すと、その初期化が入力を先に壊し得るため、必ず一時値から確定します。
                integratedDelta = nextIntegratedDelta;
                stepRelative = nextStepRelative;
                stepStart = stepEnd;
            }

            logicalDelta = integratedDelta;
            rejectionReason = ObserverWarpedDeltaRejectionReason.None;
            return true;
        }

        /// <summary>
        /// 入力確認済みのObserver proxy差分を、局所逆ヤコビアンの安全幅へ分割します。
        /// </summary>
        private static bool TryResolveObserverNativeProxySubstepCount(
            in RadialSettings curve, in Omni.Logical.Vector3 relative, global::UnityEngine.Vector3 mappedDelta,
            out int substepCount,
            out ObserverWarpedDeltaRejectionReason rejectionReason)
        {
            substepCount = 0;
            rejectionReason = ObserverWarpedDeltaRejectionReason.InvalidInput;
            if (!IsFinite(mappedDelta) || mappedDelta == global::UnityEngine.Vector3.zero ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar distance) ||
                distance.IsZero ||
                !Omni.Logical.Vector3.TryNormalize(relative, out Omni.Logical.Vector3 logicalDirection) ||
                !logicalDirection.TryToFloat3(out float3 radialDirection) ||
                !math.all(math.isfinite(radialDirection)) ||
                !curve.TryMapDistance(distance, out float mappedRadius) ||
                !(mappedRadius > 0.0f) || !float.IsFinite(mappedRadius) ||
                !(RadialSettings.RadialScale > 0.0f) || !float.IsFinite(RadialSettings.RadialScale))
            {
                return false;
            }

            float3 delta = new float3(mappedDelta.x, mappedDelta.y, mappedDelta.z);
            float length = math.length(delta);
            float projection = math.dot(delta, radialDirection);
            float radial = math.abs(projection);
            float tangent = math.length(delta - radialDirection * projection);
            float radialLimit = RadialSettings.RadialScale * ObserverWarpedMaxRadialStepScale;
            float tangentLimit = mappedRadius * ObserverWarpedMaxTangentialStepRatio;
            if (!(length > 0.0f) || !float.IsFinite(length) ||
                !(radialLimit > 0.0f) || !float.IsFinite(radialLimit) ||
                !(tangentLimit > 0.0f) || !float.IsFinite(tangentLimit))
            {
                return false;
            }

            if (radial > radialLimit * ObserverWarpedMaxIntegrationSubsteps)
            {
                rejectionReason =
                    ObserverWarpedDeltaRejectionReason.RadialStepOutsideLocalRegion;
                return false;
            }

            if (tangent > tangentLimit * ObserverWarpedMaxIntegrationSubsteps)
            {
                rejectionReason =
                    ObserverWarpedDeltaRejectionReason.TangentialStepOutsideLocalRegion;
                return false;
            }

            int radialSteps = radial > 0.0f
                ? Mathf.CeilToInt(radial / radialLimit)
                : 1;
            int tangentialSteps = tangent > 0.0f
                ? Mathf.CeilToInt(tangent / tangentLimit)
                : 1;
            substepCount = Mathf.Max(1, Mathf.Max(radialSteps, tangentialSteps));
            rejectionReason = ObserverWarpedDeltaRejectionReason.None;
            return substepCount <= ObserverWarpedMaxIntegrationSubsteps;
        }

        /// <summary>
        /// 圧縮proxyのnative差分が局所逆ヤコビアンとfloat32分解能の両方を満たすか検証します。
        /// </summary>
        /// <remarks>
        /// 放射方向は曲線Sの1/4、接線方向はmapped半径の1/4以内に限定する。さらにworld
        /// proxyの最大ULPが方向別の局所ステップ予算より粗い場合、値だけでは実入力とsetter
        /// 丸めを区別できないため、入力をclampせずfail-openする。
        /// </remarks>
        private static bool TryValidateObserverNativeProxyDelta(
            in RadialSettings curve, in Omni.Logical.Vector3 relative, global::UnityEngine.Vector3 mappedDelta,
            global::UnityEngine.Vector3 lastPhysicalCameraPosition, global::UnityEngine.Vector3 currentPhysicalCameraPosition,
            out ObserverWarpedDeltaRejectionReason rejectionReason)
        {
            rejectionReason = ObserverWarpedDeltaRejectionReason.InvalidInput;
            if (!IsFinite(mappedDelta) || !IsFinite(lastPhysicalCameraPosition) ||
                !IsFinite(currentPhysicalCameraPosition) ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar distance) || distance.IsZero ||
                !Omni.Logical.Vector3.TryNormalize(relative, out Omni.Logical.Vector3 logicalDirection) ||
                !logicalDirection.TryToFloat3(out float3 radialDirection) ||
                !math.all(math.isfinite(radialDirection)) ||
                !curve.TryMapDistance(distance, out float mappedRadius) ||
                !(mappedRadius > 0.0f) || !float.IsFinite(mappedRadius) ||
                !(RadialSettings.RadialScale > 0.0f) || !float.IsFinite(RadialSettings.RadialScale))
            {
                return false;
            }

            float3 delta = new float3(mappedDelta.x, mappedDelta.y, mappedDelta.z);
            float length = math.length(delta);
            float projection = math.dot(delta, radialDirection);
            float radial = math.abs(projection);
            float tangent = math.length(delta - radialDirection * projection);
            float radialLimit = RadialSettings.RadialScale * ObserverWarpedMaxRadialStepScale;
            float tangentLimit = mappedRadius * ObserverWarpedMaxTangentialStepRatio;
            if (!(length > 0.0f) || !float.IsFinite(length) ||
                !(radialLimit > 0.0f) || !(tangentLimit > 0.0f))
            {
                return false;
            }

            if (radial > radialLimit)
            {
                rejectionReason =
                    ObserverWarpedDeltaRejectionReason.RadialStepOutsideLocalRegion;
                return false;
            }

            if (tangent > tangentLimit)
            {
                rejectionReason =
                    ObserverWarpedDeltaRejectionReason.TangentialStepOutsideLocalRegion;
                return false;
            }

            float localLimit = float.PositiveInfinity;
            if (radial > 0.0f)
            {
                localLimit = radialLimit * length / radial;
            }

            if (tangent > 0.0f)
            {
                localLimit = Mathf.Min(localLimit, tangentLimit * length / tangent);
            }

            if (!(localLimit > 0.0f) || !float.IsFinite(localLimit) ||
                !TryGetMaximumWorldFloatUlp(
                    lastPhysicalCameraPosition, currentPhysicalCameraPosition, out float maximumUlp))
            {
                return false;
            }

            float allowedUlp = Mathf.Min(
                localLimit * ObserverWarpedMaxUlpOfLocalStep,
                mappedRadius * ObserverWarpedMaxUlpOfMappedRadius);
            if (!(allowedUlp > 0.0f) || !float.IsFinite(allowedUlp) ||
                maximumUlp > allowedUlp ||
                length < maximumUlp * ObserverWarpedMinimumMeasuredUlps)
            {
                rejectionReason =
                    ObserverWarpedDeltaRejectionReason.ProxyFloatResolutionInsufficient;
                return false;
            }

            rejectionReason = ObserverWarpedDeltaRejectionReason.None;
            return true;
        }

        /// <summary>2つのworld proxy位置を差し引くときの最大float32 ULPを返します。</summary>
        private static bool TryGetMaximumWorldFloatUlp(
            global::UnityEngine.Vector3 previous, global::UnityEngine.Vector3 current, out float maximumUlp)
        {
            maximumUlp = 0.0f;
            if (!TryGetFloatUlp(previous.x, out float previousX) ||
                !TryGetFloatUlp(previous.y, out float previousY) ||
                !TryGetFloatUlp(previous.z, out float previousZ) ||
                !TryGetFloatUlp(current.x, out float currentX) ||
                !TryGetFloatUlp(current.y, out float currentY) ||
                !TryGetFloatUlp(current.z, out float currentZ))
            {
                return false;
            }

            maximumUlp = Mathf.Max(
                Mathf.Max(previousX, previousY),
                Mathf.Max(previousZ, Mathf.Max(currentX, currentY, currentZ)));
            return maximumUlp > 0.0f && float.IsFinite(maximumUlp);
        }

        /// <summary>指定float値の隣接表現値との距離（ULP）を返します。</summary>
        private static bool TryGetFloatUlp(float value, out float ulp)
        {
            ulp = 0.0f;
            if (!float.IsFinite(value))
            {
                return false;
            }

            int bits = BitConverter.SingleToInt32Bits(Mathf.Abs(value));
            if (bits < 0 || bits >= 0x7f7fffff)
            {
                return false;
            }

            float next = BitConverter.Int32BitsToSingle(bits + 1);
            ulp = next - Mathf.Abs(value);
            return ulp > 0.0f && float.IsFinite(ulp);
        }

        /// <summary>
        /// Observer中心まわりのRadial写像の逆ヤコビアンを、圧縮空間の1フレーム差分へ適用します。
        /// </summary>
        /// <remarks>
        /// Radial写像の微分は放射方向<c>f'(d)</c>と接線方向<c>f(d)/d</c>で異なります。
        /// 以前のように入力方向を保ったまま単一の実効倍率だけで戻すと、Observer中心が
        /// 移動方向と一致しないGalaxy Sceneで成分間が混ざり、論理カメラが期待した曲線から
        /// 外れました。ここでは圧縮差分を放射・接線へ直交分解し、それぞれを対応する
        /// 逆倍率で戻してから固定小数点へ合成します。
        /// </remarks>
        private static bool TryResolveObserverInverseJacobian(
            in RadialSettings curve, in Omni.Logical.Vector3 radialRelative, global::UnityEngine.Vector3 mappedDelta,
            out Omni.Logical.Vector3 logicalDelta)
        {
            logicalDelta = Omni.Logical.Vector3.Zero;
            float3 mappedDeltaFloat = new float3(mappedDelta.x, mappedDelta.y, mappedDelta.z);
            if (!math.all(math.isfinite(mappedDeltaFloat)) ||
                !Omni.Logical.Vector3.TryLength(radialRelative, out Omni.Logical.Scalar distance))
            {
                return false;
            }

            if (distance.IsZero)
            {
                return TryResolveObserverOriginLog2Scale(curve, out float originLog2Scale) &&
                    TryResolveObserverComponent(
                        mappedDeltaFloat, originLog2Scale, out logicalDelta);
            }

            if (!Omni.Logical.Vector3.TryNormalize(radialRelative, out Omni.Logical.Vector3 logicalDirection) ||
                !logicalDirection.TryToFloat3(out float3 radialDirection) ||
                !math.all(math.isfinite(radialDirection)) ||
                !TryResolveObserverLocalLog2Scales(
                    curve, distance, out float radialLog2Scale, out float tangentialLog2Scale))
            {
                return false;
            }

            float3 mappedRadial = radialDirection * math.dot(mappedDeltaFloat, radialDirection);
            float3 mappedTangential = mappedDeltaFloat - mappedRadial;
            return TryResolveObserverComponent(
                       mappedRadial, radialLog2Scale, out Omni.Logical.Vector3 radial) &&
                   TryResolveObserverComponent(
                       mappedTangential, tangentialLog2Scale, out Omni.Logical.Vector3 tangential) &&
                   Omni.Logical.Vector3.TryAdd(radial, tangential, out logicalDelta);
        }

        /// <summary>
        /// Radial曲線の放射・接線成分それぞれのlog2局所倍率を返します。
        /// </summary>
        /// <remarks>
        /// 係数をfloatの実数倍率へ戻さずlog2のまま維持します。Galaxyのような大距離では
        /// 放射倍率がfloat最小値未満になるため、実数化してから除算するとゼロ除算になります。
        /// </remarks>
        private static bool TryResolveObserverLocalLog2Scales(
            in RadialSettings curve, in Omni.Logical.Scalar distance,
            out float radialLog2Scale, out float tangentialLog2Scale)
        {
            const float log2NaturalLogOfTwo = -0.5287664f;

            radialLog2Scale = 0.0f;
            tangentialLog2Scale = 0.0f;
            if (distance.IsZero)
            {
                if (!TryResolveObserverOriginLog2Scale(curve, out float originLog2Scale))
                {
                    return false;
                }

                radialLog2Scale = originLog2Scale;
                tangentialLog2Scale = originLog2Scale;
                return true;
            }

            if (!curve.TryGetLog2Scale(distance, out tangentialLog2Scale) ||
                !curve.TryMapDistance(distance, out float mappedDistance) ||
                !(mappedDistance > 0.0f))
            {
                return false;
            }

            float logicalLog2Distance = Mathf.Log(mappedDistance, 2.0f) - tangentialLog2Scale;
            if (!float.IsFinite(logicalLog2Distance))
            {
                return false;
            }

            // Smooth Log（S = 1）: dF/dd = M / (ln2 · (1 + d·M))。
            float log2CurveInput = logicalLog2Distance + curve.Log2ViewScale;
            radialLog2Scale = curve.Log2ViewScale - log2NaturalLogOfTwo -
                Log2OnePlusPowerOfTwo(log2CurveInput);

            return float.IsFinite(radialLog2Scale) && float.IsFinite(tangentialLog2Scale);
        }

        /// <summary>Radial写像の原点における等方局所倍率をlog2で返します。</summary>
        private static bool TryResolveObserverOriginLog2Scale(
            in RadialSettings curve, out float log2Scale)
        {
            const float log2NaturalLogOfTwo = -0.5287664f;
            // 原点の極限 F'(0) = M / ln2。
            log2Scale = curve.Log2ViewScale - log2NaturalLogOfTwo;

            return float.IsFinite(log2Scale);
        }

        /// <summary>
        /// 圧縮空間の1成分を、指定したlog2局所倍率で固定小数点の論理ベクトルへ戻します。
        /// </summary>
        private static bool TryResolveObserverComponent(
            float3 mappedComponent, float localLog2Scale, out Omni.Logical.Vector3 logicalComponent)
        {
            logicalComponent = Omni.Logical.Vector3.Zero;
            float mappedLength = math.length(mappedComponent);
            if (!(mappedLength > 0.0f))
            {
                return mappedLength == 0.0f;
            }

            float3 direction = mappedComponent / mappedLength;
            float logicalLengthLog2 = Mathf.Log(mappedLength, 2.0f) - localLog2Scale;
            return math.all(math.isfinite(direction)) &&
                float.IsFinite(logicalLengthLog2) &&
                TryCreateObserverPositiveFromLog2(
                    logicalLengthLog2, out Omni.Logical.Scalar logicalLength) &&
                Omni.Logical.Vector3.TryFromFloat3(direction, out Omni.Logical.Vector3 logicalDirection) &&
                Omni.Logical.Vector3.TryScale(logicalDirection, logicalLength, out logicalComponent);
        }

        /// <summary>有限なlog2距離から正の固定小数点スカラーを生成します。</summary>
        private static bool TryCreateObserverPositiveFromLog2(
            float log2Value, out Omni.Logical.Scalar value)
        {
            value = Omni.Logical.Scalar.Zero;
            if (!float.IsFinite(log2Value))
            {
                return false;
            }

            float exponentFloor = Mathf.Floor(log2Value);
            if (exponentFloor < int.MinValue || exponentFloor > int.MaxValue)
            {
                return false;
            }

            float mantissa = Mathf.Pow(2.0f, log2Value - exponentFloor);
            return float.IsFinite(mantissa) && mantissa > 0.0f &&
                Omni.Logical.Scalar.TryFromFloat(mantissa, out Omni.Logical.Scalar logicalMantissa) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    logicalMantissa, (int)exponentFloor, out value) &&
                !value.IsZero;
        }

        /// <summary><c>log2(1 + 2^exponent)</c>をオーバーフローせずに求めます。</summary>
        private static float Log2OnePlusPowerOfTwo(float exponent)
        {
            if (exponent >= 0.0f)
            {
                return exponent + Mathf.Log(1.0f + Mathf.Pow(2.0f, -exponent), 2.0f);
            }

            return Mathf.Log(1.0f + Mathf.Pow(2.0f, exponent), 2.0f);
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
            // AnnotationUtility.showSelectionOutlineは全Scene View共有です。現在のSelectionを
            // 列挙前に一度だけ分類し、各Cameraが別々の所有者判定を書き戻さないようにします。
            bool suppressSelectionOutline =
                OmniSelectionOutline.RefreshOwnershipAndShouldSuppressNativeOutline();

            foreach (SceneView candidate in SceneView.sceneViews)
            {
                if (candidate == null)
                {
                    continue;
                }

                if (candidate == activeSceneView)
                {
                    SceneViewWarpMode effectiveMode = UsesVirtualViewport(candidate)
                        ? SceneViewWarpMode.Radial
                        : SceneViewWarpMode.Unity;
                    suppressDefaultTransformTools = ShouldSuppressStandardTransformTools(
                        effectiveMode, Selection.gameObjects);
                    if (UsesVirtualViewport(candidate) &&
                        TryGetState(candidate, out ViewportState state) &&
                        !TryResolveNativeGizmoPivot(
                            state.Pivot,GetPhysicalCameraOffset(candidate),
                            ResolveCameraPivotFloatLimit(candidate),out global::UnityEngine.Vector3 _))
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
                      selected.GetComponentInParent<Omni.Logical.Transform>(true) != null) ||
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
        /// GameObject／Componentだけの選択を<see cref="OmniSelectionOutline"/>が
        /// 自前描画する場合だけ、投影方式を問わず標準輪郭を抑制します。
        /// </para>
        /// <para>
        /// Entity Proxy、その他の非GameObject、混合選択ではEntities Graphicsなどの
        /// 正規Selection Passを使うため標準輪郭へ戻し、自前輪郭は描きません。
        /// </para>
        /// <para>
        /// ユーザーが標準輪郭を無効化していた場合は、既存の退避・復元処理がその値を維持します。
        /// </para>
        /// </remarks>
        internal static bool ShouldSuppressSelectionOutline(SceneView sceneView)
        {
            return sceneView != null && ShouldSuppressSelectionOutline(sceneView.camera);
        }

        /// <inheritdoc cref="ShouldSuppressSelectionOutline(SceneView)"/>
        internal static bool ShouldSuppressSelectionOutline(Camera camera)
        {
            return camera != null && OmniSelectionOutline.ShouldSuppressNativeOutline;
        }

        internal static bool TryGetSelectionOutlineSettingForTesting(out bool visible)
        {
            visible = false;
            if (SelectionOutlineProperty == null)
            {
                return false;
            }

            visible = (bool)SelectionOutlineProperty.GetValue(null);
            return true;
        }

        internal static bool TrySetSelectionOutlineSettingForTesting(bool visible)
        {
            if (SelectionOutlineProperty == null)
            {
                return false;
            }

            SelectionOutlineProperty.SetValue(null, visible);
            return true;
        }

        internal static void SetSelectionOutlineSuppressedForTesting(bool suppress)
        {
            SetSelectionOutlineSuppressed(suppress);
        }

        internal static void RestoreSelectionOutlineForTesting()
        {
            RestoreSelectionOutline();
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
                global::UnityEngine.Vector3 unityPivot = sceneView.pivot;
                if (!Omni.Logical.Position3.TryFromFloat3(
                        new float3(unityPivot.x, unityPivot.y, unityPivot.z),
                        out state.Pivot))
                {
                    state.Pivot = Omni.Logical.Position3.Zero;
                }
                state.FocusPivot = state.Pivot;


                RecordViewBasis(
                    state, sceneView.pivot, GetPhysicalCameraOffset(sceneView));
                state.Initialized = true;
            }

            return true;
        }


        internal static bool UsesVirtualViewport(SceneView sceneView)
        {
            return sceneView!=null&&sceneView.camera!=null&&!sceneView.camera.orthographic&&
                UsesVirtualViewport(OmniViewStateRegistry.GetOrCreate(sceneView));
        }

        private static bool UsesVirtualViewport(OmniViewState viewState)
        {
            return viewState != null && viewState.IsRadialSceneViewActive &&
                RadialGlobalRenderSystem.SupportsSceneViewViewport();
        }

        /// <summary>
        /// Unity標準のFPS Look（RMBを押しての見回し・WASD飛行）がこのSceneViewで
        /// 今まさに行われているかどうかです。
        /// </summary>
        /// <remarks>
        /// <see cref="ApplyViewportPhysicalState"/>による物理ピボットの再構築
        /// （表現不能ならピン留め）を、飛行中だけ止めるためのゲートです
        /// （<see cref="ViewportState.PivotPinned"/>参照）。飛行中はUnity自身が
        /// <c>sceneView.pivot</c>を毎フレーム書き換え続けるため、こちら側も毎フレーム
        /// 強制すると綱引きになります。ナビゲーション機能が持っていた速度・方向の計算は
        /// 一切含まない、純粋な「今は割り込まない」判定だけです。
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、この判定自体のテストは無く、<see cref="ReconcileVirtualViewport"/>
        /// が<paramref name="sceneView"/>ではなく明示的な<c>bool</c>を受け取る形で切り離してあります。
        /// </remarks>
        internal static bool IsNativeFlying(SceneView sceneView)
        {
            return Tools.viewTool == ViewTool.FPS && SceneView.mouseOverWindow == sceneView;
        }

        /// <summary>
        /// 物理ピボットの再構築が必要なLayoutかを判定します。入力も視点差分もない
        /// アイドルではfalseとなり、setterとRepaintを自己駆動しない契約を純粋関数として固定します。
        /// </summary>
        internal static bool ShouldReconcileVirtualViewport(
            bool useVirtualViewport, bool isNativeFlying, bool hasViewportChange)
        {
            return useVirtualViewport && (isNativeFlying || hasViewportChange);
        }

        /// <summary>
        /// Unityのパン・オービット・フライ操作で発生したfloat差分だけを固定小数点の
        /// 論理ピボットへ積み上げ、必要なら物理ピボットを再構築します。
        /// </summary>
        /// <remarks>
        /// <paramref name="isNativeFlying"/>を明示的な<c>bool</c>として受け取ります
        /// （<see cref="IsNativeFlying"/>を内部で呼ばないのが要点）。
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、この境界で切り離すことで複数フレームにわたる差分蓄積の
        /// 回帰テストが可能になります（<see cref="ResolveCameraPivotFloatLimit"/>が
        /// <c>limit</c>を明示的に受け取るのと同じ理由・同じ形）。
        /// </remarks>
        private static void AbsorbViewportDelta(
            SceneView sceneView,ViewportState state,bool useVirtualViewport,
            global::UnityEngine.Vector3 physicalCameraOffset,bool isNativeFlying)
        {
            global::UnityEngine.Vector3 currentPivot = sceneView.pivot;

            // ObserverWarpedの物理pivotは遠方の圧縮proxyであり、Unityがsetter後に量子化して
            // 書き直すことがあります。この無入力差分を深い対数域の逆ヤコビアンへ渡すと、数十mの
            // 丸めが天文学的なLogicalPivot移動に増幅されます。GUI入力が先に記録されていたときだけ
            // 通常の吸収へ進め、そうでなければ基底を現在の物理値へ同期して正本を不変に保ちます。
            // フラグをアイドル中に保持することで、Unityが複数Layoutにまたがって同期しても安全です。
            bool inputIsNewForObserverProxy =
                state.NativeViewportInputRevision > state.ObserverWarpedBasisInputRevision ||
                state.NativeViewportInputSceneGuiEventRevision ==
                    state.ObserverWarpedBasisSceneGuiEventRevision;
            bool hasActualPhysicalViewportDelta =
                IsFinite(currentPivot) && IsFinite(state.LastUnityPivot) &&
                IsFinite(physicalCameraOffset) && IsFinite(state.LastPhysicalCameraOffset) &&
                (currentPivot != state.LastUnityPivot ||
                 physicalCameraOffset != state.LastPhysicalCameraOffset);
            NativeViewportInputKind pendingInputKinds = state.NativeViewportInputKindsPending;
            // 標準並進を onGUIEnded で独立に積む場合、W保持中のMouseDragも純粋なLookです。
            // ここでfloat pivotの丸めを「キーによる移動」として吸収すると二重加算になります。
            if (OwnsNativeFlightTranslation(sceneView, state))
                pendingInputKinds &= ~NativeViewportInputKind.FlightKey;
            bool hadNativeViewportInput = state.NativeViewportInputPending &&
                (!state.ObserverWarpedBasisSyncPending || inputIsNewForObserverProxy) &&
                hasActualPhysicalViewportDelta;
            bool preserveLogicalEyeForNativeLook = hadNativeViewportInput &&
                ShouldPreserveLogicalEyeForNativeInputForTesting((int)pendingInputKinds);
            state.NativeViewportInputPending = false;
            state.NativeViewportInputKindsPending = NativeViewportInputKind.None;
            if (preserveLogicalEyeForNativeLook &&
                TryPreserveLogicalEyeDuringNativeLook(state, physicalCameraOffset))
            {
                // Unityのfloat pivot差分はRMBだけでも僅かに丸められます。生deltaを正本へ
                // 加算せず、回転前のraw eyeから新しいpivotを構成することで、純回転を
                // 位置変更として吸収しない。
                state.HasOrbitPresentation = false;
                state.OrbitPresentationResidual = double3.zero;
                state.ObserverWarpedBasisSyncPending = false;
                RecordViewBasis(state, currentPivot, physicalCameraOffset);
                return;
            }
            if (HasValidOrbitPresentation(sceneView, state))
            {
                if (!hadNativeViewportInput && !isNativeFlying)
                {
                    // Unityのsetter後の基底同期をユーザー移動として再量子化しません。
                    RecordViewBasis(state, currentPivot, physicalCameraOffset);
                    return;
                }
                state.HasOrbitPresentation = false;
                state.OrbitPresentationResidual = double3.zero;
            }
            if (state.PivotPinned && !hadNativeViewportInput && !isNativeFlying)
            {
                // ピン留め中はUnityがpivot setterの後に複数回、絶対座標を再構成することがあるため、
                // 1回限りのPivotJustResetだけでは不十分です。実入力を伴わない限り正本へ加算せず、
                // 今回もリセット直後として扱います。ここでreturnせず後段のReconcileまで進めることで、
                // 標準モードへ切り替わった場合はPivotPinnedを正しく解除できます。
                state.PivotJustReset = true;
            }

            if (state.ObserverWarpedBasisSyncPending && !hadNativeViewportInput)
            {
                // 受理済み入力でも、Scene View setterが実際にはpivot/offsetを動かさなかったなら
                // 基底同期を外してはいけない。次Layoutで生じるproxy丸めを実移動に誤認すると、
                // 深い対数域の逆ヤコビアンで正本が発散する。
                state.PivotJustReset = false;
                RecordViewBasis(state, currentPivot, physicalCameraOffset);
                return;
            }

            if (hadNativeViewportInput &&
                state.PivotWritePath != PivotWritePath.ObserverWarped)
            {
                state.ObserverWarpedBasisSyncPending = false;
            }

            // 並進とオービットではsceneView.pivotの生の差分を論理ピボットへ積みます。読み出し側
            // （TryGetLogicalCameraPosition等）は常に「LogicalPivot - P」（Pはrotationと
            // cameraDistanceから決まるFPS Lookのオフセット、SceneViewCameraSyncMath.
            // ComputePivotOffset参照）という同じ引き算を行うため、書き込み側もPを引かず
            // 生の差分を積みます。ただし純RMB回転では巨大float pivotの再構成に丸めが
            // 入るため、上の専用分岐で回転前のLogical eyeをrawのまま維持します。
            //
            //   ・並進（カメラが実際に動く）: 論理カメラ位置はその分だけ動く
            //   ・オービット（pivotは固定、カメラだけが周りを回る）: 論理カメラ位置は
            //     カメラの動きに追従する
            //
            // 以前はPをここでも差し引いていたが（rotationOnlyDelta）、飛行中は物理ピボットの
            // 再構築自体を止めているため（ReconcileVirtualViewport参照）差し引いた分が
            // 二度と回収されず、論理カメラ位置がPの変化分だけ乖離し続けた（実機で確認済み。
            // 自己中心モードで目の位置がワープ中心からずれて画面が変形する不具合と、
            // RMBを離した瞬間に視点が飛ぶ不具合の直接の原因だった）。
            //
            // ただしこの「生の差分をそのまま積む」が正しいのは、前フレームの物理ピボットが
            // Unity単位の1:1写し（PivotWritePath.Native）だった場合だけです。ObserverWarped
            // （基準カメラRを中心とした対数圧縮後の値）だった場合は、下のObserverWarped分岐が
            // 別の方法で正本を再構成するため、ここでの加算はスキップされます
            // （TryReconstructObserverModeLogicalPivotのdoc参照）。
            global::UnityEngine.Vector3 delta = currentPivot - state.LastUnityPivot;

            // 直前のフレームで原点へピン留めしたばかりなら、LastUnityPivotは0であって
            // 「前フレームのユーザー操作の結果」ではありません。差分の基準として嘘なので
            // 採用せず、基準だけ取り直します（ViewportState.PivotJustResetのdoc参照）。
            // PivotPinnedではなくPivotJustResetを使うのが要点です。PivotPinnedは表現不能な
            // 間ずっとtrueのままなので、それを条件にすると差分が永久に破棄され続け、
            // 正本を二度と動かせなくなります（実機で確認済み）。読んだら即座に消費し、
            // 次のフレーム以降は通常どおり差分を積み上げます。
            bool justReset = state.PivotJustReset;
            state.PivotJustReset = false;
            if (justReset)
            {
                delta = global::UnityEngine.Vector3.zero;
                RecordViewBasis(state, currentPivot, physicalCameraOffset);
            }

            // ObserverWarped経路で書かれた物理ピボットは対数圧縮後の値であり、Unity単位の
            // 1:1写しではない。生のdeltaをそのまま論理メートルへ加算すると（TryAddUnityDelta）、
            // Rから遠いほど加算量が実際の論理移動量よりオーダーで小さくなり、見た目が凍結する
            // （ネイティブ飛行中に特に深刻。ReconcileVirtualViewportがApplyLogicalViewportPhysicalState
            // 自体を止めるため、飛行が終わるまで経路の再判定が起きず、この不整合がずっと
            // 積み上がり続ける。実機で確認済み: 基準カメラモードでWASD移動しても見た目も
            // 正本もほぼ動かない）。
            //
            // 差分を変換するのではなく、currentPivotそのものをTryResolveObserverModeGizmoPivotの
            // 逆写像で論理ピボットへ丸ごと再構成する。これにより「経路が変わった直後の1フレーム」を
            // 特別扱いする必要が無くなる（差分という概念自体を経由しないため）。基準カメラR自身が
            // 動いた場合も、常に現在のRで再解決するため正しく追従する
            // （TryReconstructObserverModeLogicalPivotのdoc参照）。
            //
            // delta!=Vector3.zeroを条件に含めるのが要点です。RadialSettings.TryMap/TryUnmapの
            // 往復は厳密な恒等写像ではない（対数距離500万m規模で数m単位の誤差が出る、既存の
            // RadialSettingsTests自身の許容誤差d×1e-6もこれを前提にしている）ため、何も
            // 動いていないフレームでも無条件に逆写像→（この直後のApplyLogicalViewportPhysicalStateで）
            // 順写像を繰り返すと、その往復誤差だけでsceneView.pivotがフレームごとにわずかに
            // 異なる値へ書き直され続け、静止中でも視覚的に振動する不具合になります（実機で確認済み。
            // 移動中はこの往復誤差が本来の移動量に重なり「激しい振動」として顕在化していました）。
            bool absorbedAsObserverWarped = false;
            bool observerUnsafeDeltaRejected = false;
            if (useVirtualViewport && !justReset && delta != global::UnityEngine.Vector3.zero &&
                state.PivotWritePath == PivotWritePath.ObserverWarped)
            {
                absorbedAsObserverWarped = true;
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);

                // pivotの生差分には2つの別種の変化が混ざっています。これを分けずに扱うと、
                // どちらかを必ず壊します。
                //
                //   (a) 実際のカメラの移動（Pan等）。圧縮空間の量なので、その地点の局所
                //       <b>逆ヤコビアン</b>で論理メートルへ戻してから積みます。放射方向と
                //       接線方向では倍率が異なるため、単一の実効倍率で長さだけを割り戻しては
                //       いけません。以前はここで物理ピボット全体を
                //       TryUnmapで逆写像しており、逆写像が指数関数であるために生差分がそのまま
                //       指数へ入って1手ごとに桁が飛んでいました（実測: S=1のカーブで50mのPanが
                //       1.7e21 → 1.9e36 → 2.1e51 m。verify-sceneview:observer-absorbで再現）。
                //       割り戻しの形は、同じ問題に対して対数側ギズモが既に採っているものと同一です。
                //
                //   (b) カメラオフセットの変化（見回し）。Unity純正のFPS Lookはカメラ位置を
                //       固定したままpivotを振り回すため、pivotは動いてもカメラは動いていません。
                //       論理カメラ位置は LogicalPivot + physicalCameraOffset として読まれるので
                //       （TryGetLogicalCameraPosition）、これを見回しで不変に保つには、正本を
                //       オフセットの変化分だけ逆向きに1:1で動かす必要があります。ここを局所倍率で
                //       割ると、見回しただけで正本が飛びます。
                //
                // 合成: ΔLogicalPivot = (カメラの圧縮空間移動 × 逆ヤコビアン) − Δオフセット
                global::UnityEngine.Vector3 lastCamera = state.LastUnityPivot + state.LastPhysicalCameraOffset;
                global::UnityEngine.Vector3 cameraDelta = (currentPivot + physicalCameraOffset) - lastCamera;
                global::UnityEngine.Vector3 offsetDelta = physicalCameraOffset - state.LastPhysicalCameraOffset;

                Omni.Logical.Vector3 observerDelta = Omni.Logical.Vector3.Zero;
                ObserverWarpedDeltaRejectionReason rejectionReason =
                    ObserverWarpedDeltaRejectionReason.None;
                bool observerResolved = IsFinite(cameraDelta) && IsFinite(offsetDelta) &&
                    Omni.Logical.Vector3.TryFromFloat3(
                        new float3(-offsetDelta.x, -offsetDelta.y, -offsetDelta.z),
                        out observerDelta);
                if (!observerResolved)
                {
                    rejectionReason = ObserverWarpedDeltaRejectionReason.InvalidInput;
                }
                else if (cameraDelta != global::UnityEngine.Vector3.zero)
                {
                    global::UnityEngine.Vector3 currentCamera = currentPivot + physicalCameraOffset;
                    if (TryResolveObserverModeDelta(
                            viewState, sceneView, Omni.Logical.SceneViewRenderContext.None,
                            state.Pivot, state.LastPhysicalCameraOffset,
                            lastCamera, currentCamera, cameraDelta,
                            out Omni.Logical.Vector3 movementDelta, out rejectionReason) &&
                        Omni.Logical.Vector3.TryAdd(
                            observerDelta, movementDelta, out Omni.Logical.Vector3 combinedDelta))
                    {
                        observerDelta = combinedDelta;
                    }
                    else
                    {
                        observerResolved = false;
                        if (rejectionReason == ObserverWarpedDeltaRejectionReason.None)
                        {
                            rejectionReason =
                                ObserverWarpedDeltaRejectionReason.InverseJacobianUnavailable;
                        }
                    }
                }

                if (observerResolved &&
                    Omni.Logical.Position3.TryAdd(
                        state.Pivot, observerDelta, out Omni.Logical.Position3 observerMoved))
                {
                    state.Pivot = observerMoved;
                    TryTranslateFocus(state, observerDelta);
                    state.LastObserverWarpedDeltaRejection =
                        ObserverWarpedDeltaRejectionReason.None;
                }
                else
                {
                    // 圧縮proxyを安全に解釈できない入力を、raw Unity単位として正本へ積んでは
                    // いけない。正本は不変のまま、下で現在のoffsetを含む順写像から再同期する。
                    observerUnsafeDeltaRejected = true;
                    state.ObserverWarpedRejectedDeltaCount++;
                    state.LastObserverWarpedDeltaRejection = rejectionReason ==
                        ObserverWarpedDeltaRejectionReason.None
                        ? ObserverWarpedDeltaRejectionReason.InverseJacobianUnavailable
                        : rejectionReason;
                }
            }

            if (observerUnsafeDeltaRejected)
            {
                // NativeFallback/FPS中であっても、数値的に意味を持たない圧縮proxy差分を保持すると
                // 次フレームで同じ入力が再び解釈される。現在の論理正本とoffsetから直ちに書き戻し、
                // Apply側が基底同期を再armすることで、表示と正本を同じ状態へ戻す。
                ApplyViewportPhysicalState(sceneView, state, physicalCameraOffset);
                return;
            }
            // 1フレームの移動量に妥当な上限を設けます。Unity純正のパン・オービットが
            // 生成するdeltaは通常この範囲に収まりますが、Native速度の抑止漏れ等でUnity内部の
            // 残留状態が暴走すると、入力が無いフレームでも数百万m規模のdeltaが来ることが
            // 実機で確認されています（OmniFreeFlightDriver参照）。上界は
            // OmniInvariantMonitor.EvaluateCameraMoveBoundedValuesが検出専用に使っているのと
            // 同じ式（TryResolveCameraMoveBoundMetres）を、ここでは実際に棄却するために使います。
            //
            // ObserverWarped分岐は対象外です（上のブロックが既に独自の局所倍率で扱っており、
            // 生のdelta.magnitudeをそのまま論理メートルとして比較する前提がそもそも成立しません）。
            // isNativeFlying中も対象外です。飛行速度には意図的に上限を設けない設計
            // （「速度段階には上限・下限を設けない」）で、1フレームの移動量がcameraDistance比の
            // 定数倍を超えることは正当にあり得ます（NativeFlying_AccumulatesTranslation...の
            // 回帰テストが、飛行中の正当な大きい並進が棄却されないことを検証しています）。
            // このバックストップは、Native速度の抑止漏れという特定の原因（isNativeFlying=falseの
            // 間にUnity純正が生成するdelta）にだけ効けば十分です。
            Omni.Logical.Scalar moveBoundMetres = Omni.Logical.Scalar.Zero;
            bool hasMoveBound =
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        physicalCameraOffset.x,
                        physicalCameraOffset.y,
                        physicalCameraOffset.z),
                    out Omni.Logical.Vector3 logicalCameraOffset) &&
                Omni.Logical.Vector3.TryLength(logicalCameraOffset, out Omni.Logical.Scalar orbitRadiusMetres) &&
                Omni.Logical.Scalar.TryFromFloat(sceneView.cameraDistance, out Omni.Logical.Scalar cameraDistance) &&
                TryResolveCameraMoveBoundMetres(
                    orbitRadiusMetres, cameraDistance, out moveBoundMetres);
            Omni.Logical.Scalar deltaLength = Omni.Logical.Scalar.Zero;
            bool hasDeltaLength = delta != global::UnityEngine.Vector3.zero &&
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(delta.x, delta.y, delta.z), out Omni.Logical.Vector3 logicalDelta) &&
                Omni.Logical.Vector3.TryLength(logicalDelta, out deltaLength);
            bool deltaRejected = !isNativeFlying && !absorbedAsObserverWarped &&
                hasMoveBound && hasDeltaLength && deltaLength > moveBoundMetres;

            bool viewportDiagnosticCandidate = deltaRejected ||
                (OmniEditorSettings.instance.LogViewportReconstruction &&
                 delta.magnitude >= ViewportReconstructionLogThreshold);
            double diagnosticTime = EditorApplication.timeSinceStartup;
            bool logViewportJump = viewportDiagnosticCandidate &&
                diagnosticTime >= s_NextViewportReconstructionDiagnosticTime;
            if (logViewportJump)
            {
                s_NextViewportReconstructionDiagnosticTime =
                    diagnosticTime + ViewportReconstructionDiagnosticIntervalSeconds;
            }
            string beforeDistance = logViewportJump
                ? DescribeDistanceFromZero(state.Pivot)
                : string.Empty;
            string moveBoundText = hasMoveBound
                ? moveBoundMetres.ToString()
                : OmniL10n.Tr("failed to retrieve");

            if (!absorbedAsObserverWarped && delta != global::UnityEngine.Vector3.zero && !deltaRejected &&
                TryAddUnityDelta(state.Pivot, delta, out Omni.Logical.Position3 moved))
            {
                state.Pivot = moved;
                TryTranslateFocus(state, delta);
            }

            if (logViewportJump)
            {
                LogViewportReconstructionJump(
                    sceneView, state, delta, currentPivot, physicalCameraOffset,
                    useVirtualViewport, beforeDistance, moveBoundText, deltaRejected);
            }

            if (useVirtualViewport)
            {
                // 無入力フレームでは物理ピボットの再構築も行いません。ここで同じ値を
                // 毎Layout書き戻すと、Unity側のSceneView setterと再描画要求を誘発し、
                // 「停止後もOmniが自己駆動する」経路が復活します。差分がある場合だけ
                // 正本から再構築し、ネイティブ飛行中は基準の記録だけを許可します。
                bool hasViewportChange = justReset || delta != global::UnityEngine.Vector3.zero;
                if (ShouldReconcileVirtualViewport(
                        useVirtualViewport, isNativeFlying, hasViewportChange))
                {
                    ReconcileVirtualViewport(sceneView,state,physicalCameraOffset,isNativeFlying);
                }
            }
            else
            {
                // 棄却した差分は正本へ入らないため、標準描画でも物理ピボットを正本の写しへ戻します。
                // 動いた物理ピボットを基準に記録するだけでは、正本とUnity位置の食い違いが残ります（UB-044）。
                if (deltaRejected &&
                    TryResolveUnityPivotFrom(state.Pivot, out global::UnityEngine.Vector3 canonicalPivot))
                {
                    state.PivotWritePath = PivotWritePath.Native;
                    WritePhysicalPivot(sceneView, state, canonicalPivot, physicalCameraOffset);
                }
                else
                {
                    RecordViewBasis(state, currentPivot, physicalCameraOffset);
                }

                state.PivotPinned=false;
                RestoreNativeGizmos(sceneView,state);
            }
        }

        /// <summary>
        /// 仮想ビューポートが有効な間の物理ピボット再構築を行います。
        /// </summary>
        /// <remarks>
        /// <paramref name="isNativeFlying"/>を明示的な<c>bool</c>として受け取ります
        /// （<see cref="IsNativeFlying"/>を内部で呼ばないのが要点）。飛行中は
        /// <see cref="ApplyViewportPhysicalState"/>（表現不能ならピン留めして
        /// <c>sceneView.pivot</c>を強制的に0へ書き戻す）自体を止め、Unity自身のfloatピボットを
        /// 自由に動かせるよう委ねます。飛行中も毎フレーム強制すると、「1回だけ破棄」のはずの
        /// <see cref="ViewportState.PivotJustReset"/>が飛行が続く限り再発し続け、正本を二度と
        /// 動かせない永久デッドロックになります（<see cref="ViewportState.PivotPinned"/>参照、
        /// 実機で確認済み）。飛行が終わったフレームで初めて再構築が走ります。
        /// </remarks>
        private static void ReconcileVirtualViewport(
            SceneView sceneView,ViewportState state,global::UnityEngine.Vector3 physicalCameraOffset,bool isNativeFlying)
        {
            if (!isNativeFlying)
            {
                ApplyViewportPhysicalState(sceneView,state,physicalCameraOffset);
            }
            else
            {
                RecordViewBasis(state, sceneView.pivot, physicalCameraOffset);
            }
        }

    /// <summary>
    /// 非Logical対象のフォーカス位置と描画Boundsを解決します。
    /// 巨大RendererのRenderer.boundsはUnity内部のworldAABB生成を起動するため、Mesh Boundsと
    /// 論理描画姿勢から安全な物理Boundsを組み立てられる対象だけを採用します。
    /// </summary>
        internal static bool TryResolveFloatFocus(
            GameObject selected, out global::UnityEngine.Vector3 focusUnity, out Bounds bounds, out bool hasBounds)
        {
            focusUnity = global::UnityEngine.Vector3.zero;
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
            if(!Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !Omni.Logical.RenderPose.TryResolve(renderer.transform,out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            Omni.Logical.PhysicalSafetyResult safety=Omni.Logical.PhysicalSafety.Evaluate(in pose,in localBounds);
            if(!safety.IsSafe)
            {
                return false;
            }

            float3 center = (safety.Minimum + safety.Maximum) * 0.5f;
            float3 extents = (safety.Maximum - safety.Minimum) * 0.5f;
            if (!math.all(math.isfinite(center)) || !math.all(math.isfinite(extents)))
            {
                return false;
            }

            bounds = new Bounds(
                new global::UnityEngine.Vector3(center.x, center.y, center.z),
                new global::UnityEngine.Vector3(extents.x * 2f, extents.y * 2f, extents.z * 2f));
            return IsFinite(bounds);
        }

        private const float FarFrameMargin = 1.2f;
        private const float NearFrameMargin = 0.3f;
        private const float NearFrameMinimumCentreDistanceRatio = 1.1f;
        internal const float NearFrameMinimumNearClipClearanceRatio = 4.0f;

        /// <summary>Hierarchyの対象行で発生した左ボタンの物理ダブルクリックだけを記録します。</summary>
        private static void OnHierarchyItemGui(EntityId entityId, Rect rowRect)
        {
            Event current = Event.current;
            if (current == null ||
                !ShouldRecordHierarchyDoubleClickForTesting(
                    current.type,
                    current.button,
                    current.clickCount))
            {
                return;
            }

            UnityEngine.Object target = EditorUtility.EntityIdToObject(entityId);
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (target == null || sceneView == null)
            {
                return;
            }

            RecordHierarchyDoubleClick(target, sceneView);
        }

        /// <summary>
        /// Unity 6.6のUI Toolkit版Hierarchyへ左ダブルクリック監視を接続します。
        /// 旧IMGUI版は<see cref="OnHierarchyItemGui"/>を引き続き使用します。
        /// </summary>
        private static void SynchronizeNewHierarchyWindows()
        {
            HierarchyWindow[] windows = Resources.FindObjectsOfTypeAll<HierarchyWindow>();
            foreach (HierarchyWindow window in windows)
            {
                AttachNewHierarchyView(window?.View);
            }
        }

        private static void OnNewHierarchyBindView(
            HierarchyWindow window,
            HierarchyView view)
        {
            AttachNewHierarchyView(view);
        }

        private static void AttachNewHierarchyView(HierarchyView view)
        {
            if (view == null || !NewHierarchyViews.Add(view))
            {
                return;
            }

            view.RegisterCallback<PointerDownEvent>(
                OnNewHierarchyPointerDown,
                TrickleDown.TrickleDown);
        }

        private static void OnNewHierarchyPointerDown(PointerDownEvent current)
        {
            s_LastHierarchyPointerDiagnostic = current == null
                ? "null"
                : $"button={current.button}, count={current.clickCount}, " +
                  $"target={current.target?.GetType().Name ?? "<null>"}";
            if (current == null ||
                !ShouldRecordHierarchyDoubleClickForTesting(
                    EventType.MouseDown,
                    current.button,
                    current.clickCount))
            {
                return;
            }

            HierarchyViewItem item = null;
            for (VisualElement element = current.target as VisualElement;
                 element != null;
                 element = element.parent)
            {
                if (element is HierarchyViewItem hierarchyItem)
                {
                    item = hierarchyItem;
                    break;
                }
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            UnityEngine.Object target = Selection.activeObject;
            s_LastHierarchyPointerDiagnostic +=
                $", item={(item != null ? 1 : 0)}, selection={(target != null ? 1 : 0)}, " +
                $"sceneView={(sceneView != null ? 1 : 0)}";
            if (item == null || target == null || sceneView == null)
            {
                return;
            }

            // clickCount==2のPointerDownは同じ行の2回目の押下なので、1回目でUnityの
            // global Selectionは既に確定しています。Hierarchyの入力処理中にnative nodeを
            // 再解決せず、その正本をジェスチャー対象として記録します。
            RecordHierarchyDoubleClick(target, sceneView);
        }

        private static void RecordHierarchyDoubleClick(
            UnityEngine.Object target,
            SceneView sceneView)
        {
            HierarchyFocusGesture pending = s_HierarchyFocusGesture;
            if (pending != null && !pending.Completed &&
                pending.Target == target && pending.SceneView == sceneView)
            {
                return;
            }

            s_HierarchyDoubleClickObservedRevision++;
            BeginHierarchyDoubleClick(target, sceneView, scheduleFallback: true);
        }

        internal static bool ShouldRecordHierarchyDoubleClickForTesting(
            EventType type,
            int button,
            int clickCount)
        {
            return type == EventType.MouseDown &&
                button == 0 &&
                clickCount == 2;
        }

        /// <summary>同じLogical所有者への成功済みフォーカスを遠／近で交互に切り替えます。</summary>
        private static bool ResolveNextFocusFrame(
            ViewportState state,
            UnityEngine.Object focusIdentity)
        {
            if (OmniNavigationSelectionTargetRegistry.TryResolveStableIdentity(
                    focusIdentity, out OmniNavigationSelectionStableIdentity currentIdentity))
            {
                return state.LastFramedStableIdentity.IsValid &&
                       currentIdentity.Equals(state.LastFramedStableIdentity) &&
                       !state.NearFrameApplied;
            }

            return ReferenceEquals(state.LastFramedTarget, focusIdentity) &&
                   !state.NearFrameApplied;
        }

        /// <summary>視点配置が成功した後だけ、Scene View固有のフォーカスサイクルを進めます。</summary>
        private static void CommitFocusFrame(
            ViewportState state,
            UnityEngine.Object focusIdentity,
            bool useNear)
        {
            state.LastFramedTarget = focusIdentity;
            state.LastFramedStableIdentity =
                OmniNavigationSelectionTargetRegistry.TryResolveStableIdentity(
                    focusIdentity, out OmniNavigationSelectionStableIdentity identity)
                    ? identity
                    : default;
            state.NearFrameApplied = useNear;
        }

        private static void BeginHierarchyDoubleClick(
            UnityEngine.Object target,
            SceneView sceneView,
            bool scheduleFallback)
        {
            ResetHierarchyDoubleClick();
            if (target == null || sceneView == null)
            {
                return;
            }

            s_HierarchyFocusGesture = new HierarchyFocusGesture
            {
                Target = target,
                StableIdentity =
                    OmniNavigationSelectionTargetRegistry.TryResolveStableIdentity(
                        target, out OmniNavigationSelectionStableIdentity identity)
                        ? identity
                        : default,
                SceneView = sceneView,
                SceneHandle = GetHierarchyTargetSceneHandle(target),
            };

            if (scheduleFallback)
            {
                s_HierarchyFocusFallbackScheduled = true;
                EditorApplication.delayCall += RunScheduledHierarchyDoubleClickFallback;
            }
        }

        /// <summary>
        /// Hierarchyダブルクリックに対応するFrameSelectedならtrueを返し、このコマンドを所有します。
        /// 選択確定前、または既存入力ラッチが所有中なら処理せず、delayCallへ一度だけ委譲します。
        /// </summary>
        private static bool TryHandleHierarchyFrameSelected(
            SceneView sceneView,
            UnityEngine.Object selection,
            Func<bool> tryBeginInvocation,
            Func<SceneView, bool> focus)
        {
            HierarchyFocusGesture gesture = s_HierarchyFocusGesture;
            if (gesture == null)
            {
                return false;
            }

            if (gesture.SceneView == null || sceneView != gesture.SceneView)
            {
                // 保留中の物理ジェスチャーが別Scene Viewへ漏れた場合、その同じコマンドを
                // 通常のF／メニュー操作として別Viewへ再解釈しません。
                ResetHierarchyDoubleClick();
                return true;
            }

            if (gesture.Completed)
            {
                return true;
            }

            if (!IsHierarchyFocusContextCurrent(gesture, selection, sceneView))
            {
                // 同じScene Viewへ届いたコマンドを別選択へ誤適用しません。選択がまだ
                // 確定していない可能性はdelayCall側で一度だけ再評価します。
                return true;
            }

            if (tryBeginInvocation == null || focus == null || !tryBeginInvocation())
            {
                return true;
            }

            if (focus(sceneView))
            {
                gesture.Completed = true;
            }

            return true;
        }

        /// <summary>
        /// Scene 切替後の条件付き復帰で、選択と回転を変えずに有限な Scene bounds を
        /// Logical pivot の正本へ取り込みます。
        /// </summary>
        internal static bool TryFrameSceneBounds(SceneView sceneView, Bounds bounds)
        {
            if (sceneView == null || !IsFinite(bounds) || bounds.extents.sqrMagnitude <= 0.0f ||
                !TryGetState(sceneView, out ViewportState state) ||
                !Omni.Logical.Position3.TryFromFloat3(
                    new float3(bounds.center.x, bounds.center.y, bounds.center.z),
                    out Omni.Logical.Position3 logicalCenter))
            {
                return false;
            }

            global::UnityEngine.Object[] selection = Selection.objects;
            global::UnityEngine.Quaternion rotation = sceneView.rotation;
            sceneView.Frame(bounds, false);
            sceneView.rotation = rotation;
            state.Pivot = logicalCenter;
            state.FocusPivot = logicalCenter;
            state.PrecisionGuaranteed = false;
            state.FloatFallbackActive = true;
            CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));
            sceneView.rotation = rotation;
            Selection.objects = selection;
            return true;
        }

        private static bool RunHierarchyDoubleClickFallback(
            UnityEngine.Object selection,
            SceneView lastActiveSceneView,
            Func<SceneView, bool> focus)
        {
            HierarchyFocusGesture gesture = s_HierarchyFocusGesture;
            if (gesture == null || gesture.Completed)
            {
                return false;
            }

            if (!IsHierarchyFocusContextCurrent(gesture, selection, lastActiveSceneView) ||
                focus == null)
            {
                ResetHierarchyDoubleClick();
                return false;
            }

            if (!focus(gesture.SceneView))
            {
                ResetHierarchyDoubleClick();
                return false;
            }

            gesture.Completed = true;
            return true;
        }

        private static bool IsHierarchyFocusContextCurrent(
            HierarchyFocusGesture gesture,
            UnityEngine.Object selection,
            SceneView lastActiveSceneView)
        {
            if (gesture == null ||
                gesture.SceneView == null ||
                selection == null ||
                !IsSameHierarchyFocusTarget(gesture, selection) ||
                lastActiveSceneView != gesture.SceneView)
            {
                return false;
            }

            GameObject targetGameObject = gesture.Target switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (targetGameObject != null)
            {
                return targetGameObject.scene.IsValid() &&
                    targetGameObject.scene.isLoaded &&
                    targetGameObject.scene.handle.GetRawData() == gesture.SceneHandle;
            }

            // UnityのHierarchyは同じEntityのProxyを行クリックで作り直せます。
            // 現在のProxyを再解決し、WorldとEntityの生存を確認します。
            return OmniApproachDriver.ResolveNavigationTarget(
                    gesture.SceneView,
                    selection,
                    out OmniNavigationTarget _) !=
                OmniNavigationSelectionTargetResolution.NotHandled;
        }

        private static bool IsSameHierarchyFocusTarget(
            HierarchyFocusGesture gesture,
            UnityEngine.Object selection)
        {
            if (gesture.StableIdentity.IsValid)
            {
                return OmniNavigationSelectionTargetRegistry.TryResolveStableIdentity(
                           selection,
                           out OmniNavigationSelectionStableIdentity currentIdentity) &&
                       currentIdentity.Equals(gesture.StableIdentity);
            }

            // GameObject／ComponentとIdentityを持たない既存Adapterは参照同一性を維持します。
            return gesture.Target != null && selection == gesture.Target;
        }

        /// <summary>GameObjectまたはComponentだけについて、Hierarchy操作開始時のSceneを記録します。</summary>
        private static ulong GetHierarchyTargetSceneHandle(UnityEngine.Object target)
        {
            GameObject targetGameObject = target switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
            return targetGameObject != null && targetGameObject.scene.IsValid()
                ? targetGameObject.scene.handle.GetRawData()
                : 0UL;
        }

        private static void RunScheduledHierarchyDoubleClickFallback()
        {
            EditorApplication.delayCall -= RunScheduledHierarchyDoubleClickFallback;
            s_HierarchyFocusFallbackScheduled = false;

            HierarchyFocusGesture gesture = s_HierarchyFocusGesture;
            if (gesture == null)
            {
                return;
            }

            if (!gesture.Completed)
            {
                s_LastHierarchyPointerDiagnostic +=
                    $", fallback(sameSelection={IsSameHierarchyFocusTarget(gesture, Selection.activeObject)}, " +
                    $"sameView={gesture.SceneView == SceneView.lastActiveSceneView}, " +
                    $"resolution={OmniApproachDriver.ResolveNavigationTarget(gesture.SceneView, Selection.activeObject, out OmniNavigationTarget _)})";
                RunHierarchyDoubleClickFallback(
                    Selection.activeObject,
                    SceneView.lastActiveSceneView,
                    sceneView => !IsNativeFlying(sceneView) && FocusSelection(sceneView));
            }

            // コマンド成功後もこのdelayCallまで完了状態を保持します。フォールバックで
            // 成功した場合は、さらに次のEditor更新まで保持して同一ジェスチャーの遅着
            // コマンドによる二重切替を防ぎます。
            if (s_HierarchyFocusGesture != null && s_HierarchyFocusGesture.Completed)
            {
                s_HierarchyFocusReleaseScheduled = true;
                EditorApplication.delayCall += ReleaseHierarchyDoubleClick;
            }
        }

        private static void ReleaseHierarchyDoubleClick()
        {
            EditorApplication.delayCall -= ReleaseHierarchyDoubleClick;
            s_HierarchyFocusReleaseScheduled = false;
            s_HierarchyFocusGesture = null;
        }

        private static void ResetHierarchyDoubleClick()
        {
            if (s_HierarchyFocusFallbackScheduled)
            {
                EditorApplication.delayCall -= RunScheduledHierarchyDoubleClickFallback;
                s_HierarchyFocusFallbackScheduled = false;
            }

            if (s_HierarchyFocusReleaseScheduled)
            {
                EditorApplication.delayCall -= ReleaseHierarchyDoubleClick;
                s_HierarchyFocusReleaseScheduled = false;
            }

            s_HierarchyFocusGesture = null;
        }

        internal static void BeginHierarchyDoubleClickForTesting(
            UnityEngine.Object target,
            SceneView sceneView)
        {
            BeginHierarchyDoubleClick(target, sceneView, scheduleFallback: false);
        }

        internal static bool TryHandleHierarchyFrameSelectedForTesting(
            SceneView sceneView,
            UnityEngine.Object selection,
            Func<SceneView, bool> focus)
        {
            return TryHandleHierarchyFrameSelectedForTesting(
                sceneView, selection, invocationAccepted: true, focus);
        }

        internal static bool TryHandleHierarchyFrameSelectedForTesting(
            SceneView sceneView,
            UnityEngine.Object selection,
            bool invocationAccepted,
            Func<SceneView, bool> focus)
        {
            return TryHandleHierarchyFrameSelected(
                sceneView, selection, () => invocationAccepted, focus);
        }

        internal static bool RunHierarchyDoubleClickFallbackForTesting(
            UnityEngine.Object selection,
            SceneView lastActiveSceneView,
            Func<SceneView, bool> focus)
        {
            return RunHierarchyDoubleClickFallback(selection, lastActiveSceneView, focus);
        }

        internal static void ResetHierarchyDoubleClickForTesting()
        {
            ResetHierarchyDoubleClick();
        }

        /// <summary>
        /// Scene Viewへ届いた実F入力をOmniが処理してよいかを判定します。
        /// Navigator Overlayの表示状態は入力所有権ではないため参照しません。
        /// </summary>
        /// <summary>
        /// Unity標準の<c>FrameSelected</c>コマンドを論理Fへ置き換えるべきイベントかを返します。
        /// </summary>
        /// <remarks>
        /// ValidateCommandはUnity標準の検証に任せ、実行（ExecuteCommand）だけを引き取ります。
        /// ロック付きの<c>FrameSelectedWithLock</c>は論理側に対応する追従機能がないため対象外です。
        /// </remarks>
        internal static bool ShouldHandleFrameSelectedCommandForTesting(
            EventType type, string commandName)
        {
            return type == EventType.ExecuteCommand && commandName == FrameSelectedCommandName;
        }

        internal static bool ShouldHandleFocusKeyForTesting(
            Event current, bool editingTextField, int hotControl)
        {
            return current != null && ShouldHandleFocusKeyForTesting(
                current.type, current.rawType, current.keyCode, current.modifiers,
                editingTextField, hotControl);
        }

        internal static bool ShouldHandleFocusKeyForTesting(
            EventType type,
            EventType rawType,
            KeyCode keyCode,
            EventModifiers modifiers,
            bool editingTextField,
            int hotControl)
        {
            // Scene Viewの3Dビューポート自身もKeyDown時には非0のkeyboardControlを持ちます。
            // その値を「別GUIが所有」とみなすと正規のFまで拒否するため、実入口では
            // focusedWindowでScene View所有権を確認し、ここでは文字入力とhotControlだけを除外します。
            EventModifiers forbidden =
                EventModifiers.Alt | EventModifiers.Control | EventModifiers.Command;
            return (type == EventType.KeyDown || rawType == EventType.KeyDown) &&
                keyCode == KeyCode.F &&
                (modifiers & forbidden) == 0 &&
                !editingTextField && hotControl == 0;
        }

        /// <summary>
        /// 同じOS KeyDownがbeforeSceneGui・Shortcut・duringSceneGuiへ重複配送されても、
        /// 1回のF操作を1回だけ距離状態へ適用します。delayCallはポーリングではなく、
        /// 現在のEditorイベントが終わった時点でこの単発所有権を解放するためだけに使います。
        /// </summary>
        internal static bool TryBeginFocusKeyInvocationForTesting()
        {
            if (s_FocusKeyInvocationActive)
            {
                return false;
            }

            s_FocusKeyInvocationActive = true;
            if (!s_FocusKeyInvocationResetScheduled)
            {
                s_FocusKeyInvocationResetScheduled = true;
                EditorApplication.delayCall += ResetFocusKeyInvocation;
            }

            return true;
        }

        private static void ResetFocusKeyInvocation()
        {
            EditorApplication.delayCall -= ResetFocusKeyInvocation;
            s_FocusKeyInvocationResetScheduled = false;
            s_FocusKeyInvocationActive = false;
        }

        internal static void ResetFocusKeyInvocationForTesting()
        {
            ResetFocusKeyInvocation();
        }

        private static void RecordFocusKeyDiagnostic(
            string stage, SceneView sceneView, Event current)
        {
            if (current == null ||
                current.keyCode != KeyCode.F ||
                (current.type != EventType.KeyDown &&
                 current.rawType != EventType.KeyDown))
            {
                return;
            }

            s_LastFocusKeyDiagnostic =
                $"stage={stage}, type={current.type}, raw={current.rawType}, key={current.keyCode}, " +
                $"focused={ReferenceEquals(EditorWindow.focusedWindow, sceneView)}, " +
                $"virtual={UsesVirtualViewport(sceneView)}, keyboard={GUIUtility.keyboardControl}, " +
                $"hot={GUIUtility.hotControl}, editing={EditorGUIUtility.editingTextField}";
        }

        /// <summary>
        /// LogicalTransformの直径だけから遠距離/近距離フレームを自前で計算し、
        /// <see cref="SceneView.LookAt(global::UnityEngine.Vector3, global::UnityEngine.Quaternion, float, bool, bool)"/>へ直接渡します。
        /// float Renderer.boundsを前提とする<see cref="FrameBounds"/>/<see cref="SceneView.FrameSelected"/>
        /// には依存しないため、巨大な論理スケールでも精度が崩れません。
        /// 同一対象へのFキー連打でも同じ余白のフレーミングへ収束します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>要求した距離が<c>cameraDistance</c>の安全上限を超える場合、超過分を
        /// <see cref="ViewportState.Pivot"/>へ逃がします。</b>
        /// <see cref="ClampCameraDistance"/>が毎フレーム<c>cameraDistance</c>を
        /// <see cref="ResolveCameraPivotFloatLimit"/>×<see cref="CameraDistanceLimitRatio"/>
        /// （既定250,000m）へ強制的に縮めるため、それを超える<c>newSize</c>をそのまま
        /// <see cref="SceneView.LookAt(global::UnityEngine.Vector3, global::UnityEngine.Quaternion, float, bool, bool)"/>へ渡すと、
        /// クランプ後の距離が対象の半径を下回り<b>カメラが対象の内部へめり込みます</b>
        /// （実機で確認済み。半径262,144mの球で「表面まで-12.1km」＝262,144-250,000と一致）。
        /// </para>
        /// <para>
        /// Unityのカメラモデル<c>eye = pivot - rotation*forward*cameraDistance</c>により、
        /// <c>cameraDistance</c>を安全上限に抑えても<c>pivot</c>側へ超過分を乗せれば
        /// <b>目の実際の位置＝画面上の見え方は変わりません</b>。内部表現だけが
        /// float32の安全域（<c>cameraDistance</c>）と固定小数点（<c>LogicalPivot</c>）へ
        /// 分離されます。<see cref="Omni.Editor.SceneViewNavigation.OmniApproachDriver"/>の
        /// ホイール接近が既に確立している手法をそのまま流用しています。
        /// </para>
        /// </remarks>
        private static bool FrameSelection(
            SceneView sceneView, ViewportState state, UnityEngine.Object focusIdentity,
            in Omni.Logical.Scalar diameter)
        {
            if (sceneView == null || diameter.IsNegative || diameter.IsZero)
            {
                return false;
            }

            // 1回目は対象全体を収め、同じ選択への2回目はUnity標準と同様に近距離へ寄せます。
            // 3回目以降は遠/近を決定的に交互切替します。短辺補正は両状態へ同じ比率で適用します。
            bool useNear = ResolveNextFocusFrame(state, focusIdentity);
            float aspect = sceneView.camera != null ? sceneView.camera.aspect : 1.0f;
            float shortAxisScale = float.IsFinite(aspect) && aspect > 0.0f
                ? Mathf.Min(1.0f, aspect)
                : 1.0f;
            float margin = (useNear ? NearFrameMargin : FarFrameMargin) / shortAxisScale;
            if (!Omni.Logical.Scalar.TryFromFloat(
                    margin * 0.5f, out Omni.Logical.Scalar logicalHalfMargin) ||
                !Omni.Logical.Scalar.TryMultiply(
                    diameter, logicalHalfMargin, out Omni.Logical.Scalar desiredSize))
            {
                return false;
            }

            float newSize = 0f;
            bool resolvedFrameSize = false;
            float oldCameraDistance = sceneView.cameraDistance;
            float oldSize = sceneView.size;
            float safeCeilingFloat = ResolveCameraDistanceSafeCeiling(sceneView);
            if (float.IsFinite(oldCameraDistance) && oldCameraDistance > 0f &&
                float.IsFinite(oldSize) && oldSize > 0f &&
                float.IsFinite(safeCeilingFloat) && safeCeilingFloat > 0f &&
                Omni.Logical.Scalar.TryFromFloat(oldCameraDistance, out Omni.Logical.Scalar logicalCameraDistance) &&
                Omni.Logical.Scalar.TryFromFloat(oldSize, out Omni.Logical.Scalar logicalOldSize) &&
                Omni.Logical.Scalar.TryDivide(
                    logicalCameraDistance, logicalOldSize, out Omni.Logical.Scalar unitsPerSize) &&
                Omni.Logical.Scalar.TryMultiply(
                    desiredSize, unitsPerSize, out Omni.Logical.Scalar desiredTotalDistance) &&
                Omni.Logical.Scalar.TryFromFloat(safeCeilingFloat, out Omni.Logical.Scalar safeCeiling))
            {
                if (useNear &&
                    !TryKeepNearFrameOutsideDiameter(
                        diameter, desiredTotalDistance, out desiredTotalDistance))
                {
                    return false;
                }

                Omni.Logical.Scalar cappedTotalDistance = desiredTotalDistance;
                Omni.Logical.Scalar pivotExcess = Omni.Logical.Scalar.Zero;
                if (desiredTotalDistance > safeCeiling)
                {
                    cappedTotalDistance = safeCeiling;
                    if (UsesVirtualViewport(sceneView))
                    {
                        if (!Omni.Logical.Scalar.TrySubtract(
                                desiredTotalDistance, safeCeiling, out pivotExcess))
                        {
                            return false;
                        }
                    }
                    else if (!TryResolveStandardFrameOutsideExcess(diameter, safeCeiling, out pivotExcess))
                    {
                        return false;
                    }
                }

                if (Omni.Logical.Scalar.TryDivide(
                        cappedTotalDistance, unitsPerSize, out Omni.Logical.Scalar logicalNewSize) &&
                    logicalNewSize.TryToFloat(out float cappedSize) &&
                    float.IsFinite(cappedSize) && cappedSize > 0f)
                {
                    newSize = cappedSize;
                    resolvedFrameSize = true;
                    if (!pivotExcess.IsZero)
                    {
                        global::UnityEngine.Vector3 viewBackward = sceneView.rotation * global::UnityEngine.Vector3.back;
                        if (Omni.Logical.Vector3.TryFromFloat3(
                                new float3(viewBackward.x, viewBackward.y, viewBackward.z),
                                out Omni.Logical.Vector3 logicalViewBackward) &&
                            Omni.Logical.Vector3.TryScale(
                                logicalViewBackward, pivotExcess, out Omni.Logical.Vector3 offset) &&
                            Omni.Logical.Position3.TryAdd(
                                state.Pivot, offset, out Omni.Logical.Position3 offsetPivot))
                        {
                            state.Pivot = offsetPivot;
                        }
                    }
                }
            }

            if (!resolvedFrameSize &&
                (!desiredSize.TryToFloat(out newSize) || !float.IsFinite(newSize) || newSize <= 0f))
            {
                return false;
            }

            if (UsesVirtualViewport(sceneView))
            {
                sceneView.LookAt(global::UnityEngine.Vector3.zero, sceneView.rotation, newSize, sceneView.orthographic, false);
            }
            else
            {
                // 標準描画はpivotを正本から一度に置き（setterが位置の補間を止める）、同じpivotでsizeだけ補間します。
                // pivotを補間させるとAbsorbViewportDeltaが大きな差分を拒否し、正本が取り残されます（UB-044）。
                CommitCameraState(sceneView, state, GetPhysicalCameraOffset(sceneView));
                sceneView.LookAt(sceneView.pivot, sceneView.rotation, newSize, sceneView.orthographic, false);
            }

            CommitFocusFrame(state, focusIdentity, useNear);
            return true;
        }

        // 標準描画は上限を超えても対象の中心を保ち、カメラが対象の内側に入る分だけピボットを後ろへ逃がします（UB-043）。
        internal static bool TryResolveStandardFrameOutsideExcess(
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar safeCeiling,
            out Omni.Logical.Scalar excess)
        {
            excess = Omni.Logical.Scalar.Zero;
            if (diameter.IsNegative || diameter.IsZero ||
                !(safeCeiling > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    diameter, -1, out Omni.Logical.Scalar radius) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    RadialFixedCameraNearClip * NearFrameMinimumNearClipClearanceRatio,
                    out Omni.Logical.Scalar nearClearance) ||
                !Omni.Logical.Scalar.TryAdd(
                    radius, nearClearance, out Omni.Logical.Scalar minimumCentreDistance))
            {
                return false;
            }

            if (minimumCentreDistance > safeCeiling)
            {
                return Omni.Logical.Scalar.TrySubtract(
                    minimumCentreDistance, safeCeiling, out excess);
            }

            return true;
        }

        private static bool TryKeepNearFrameOutsideDiameter(
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar proposedCentreDistance,
            out Omni.Logical.Scalar centreDistance)
        {
            centreDistance = proposedCentreDistance;
            if (diameter.IsNegative || diameter.IsZero ||
                proposedCentreDistance.IsNegative ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    proposedCentreDistance, 1,
                    out Omni.Logical.Scalar doubledCentreDistance) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    NearFrameMinimumCentreDistanceRatio,
                    out Omni.Logical.Scalar centreRatio) ||
                !Omni.Logical.Scalar.TryMultiply(
                    diameter, centreRatio,
                    out Omni.Logical.Scalar doubledRadiusMinimum) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    RadialFixedCameraNearClip *
                    NearFrameMinimumNearClipClearanceRatio,
                    out Omni.Logical.Scalar nearClearance) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    nearClearance, 1,
                    out Omni.Logical.Scalar doubledNearClearance) ||
                !Omni.Logical.Scalar.TryAdd(
                    diameter, doubledNearClearance,
                    out Omni.Logical.Scalar doubledClipMinimum))
            {
                return false;
            }

            if (doubledCentreDistance < doubledRadiusMinimum)
            {
                doubledCentreDistance = doubledRadiusMinimum;
            }
            if (doubledCentreDistance < doubledClipMinimum)
            {
                doubledCentreDistance = doubledClipMinimum;
            }

            return doubledCentreDistance > diameter &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    doubledCentreDistance, -1, out centreDistance);
        }

        /// <summary>
        /// Unity標準相当の2回目Fを近距離へ寄せつつ、カメラ中心を対象内部へ入れません。
        /// 旧来の固定<c>0.3×radius</c>は画角によって中心距離が半径未満になり、巨大球の
        /// 内側へ入るため、半径比とNear Clip由来の両方で最低表面余白を保証します。
        /// </summary>
        internal static bool TryKeepNearFrameOutsideSurface(
            in Omni.Logical.Scalar radius, in Omni.Logical.Scalar proposedCentreDistance,
            out Omni.Logical.Scalar centreDistance)
        {
            centreDistance = proposedCentreDistance;
            if (radius.IsNegative || radius.IsZero || proposedCentreDistance.IsNegative ||
                !Omni.Logical.Scalar.TryFromFloat(
                    NearFrameMinimumCentreDistanceRatio, out Omni.Logical.Scalar centreRatio) ||
                !Omni.Logical.Scalar.TryMultiply(
                    radius, centreRatio, out Omni.Logical.Scalar radiusMinimum) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    RadialFixedCameraNearClip * NearFrameMinimumNearClipClearanceRatio,
                    out Omni.Logical.Scalar nearClearance) ||
                !Omni.Logical.Scalar.TryAdd(
                    radius, nearClearance, out Omni.Logical.Scalar clipMinimum))
            {
                return false;
            }

            if (centreDistance < radiusMinimum)
            {
                centreDistance = radiusMinimum;
            }
            if (centreDistance < clipMinimum)
            {
                centreDistance = clipMinimum;
            }
            return centreDistance > radius;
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

        private static bool IsFinite(global::UnityEngine.Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(global::UnityEngine.Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool TryAddUnityDelta(
            in Omni.Logical.Position3 position, global::UnityEngine.Vector3 delta, out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            return Omni.Logical.Vector3.TryFromFloat3(
                    new float3(delta.x, delta.y, delta.z), out Omni.Logical.Vector3 logicalDelta) &&
                Omni.Logical.Position3.TryAdd(position, logicalDelta, out result);
        }

        private static void TryTranslateFocus(
            ViewportState state, in Omni.Logical.Vector3 logicalDelta)
        {
            if (state != null &&
                Omni.Logical.Position3.TryAdd(
                    state.FocusPivot, logicalDelta,
                    out Omni.Logical.Position3 movedFocus))
            {
                state.FocusPivot = movedFocus;
            }
        }

        private static void TryTranslateFocus(ViewportState state, global::UnityEngine.Vector3 delta)
        {
            if (Omni.Logical.Vector3.TryFromFloat3(
                    new float3(delta.x, delta.y, delta.z),
                    out Omni.Logical.Vector3 logicalDelta))
            {
                TryTranslateFocus(state, logicalDelta);
            }
        }

        /// <summary>非Logical対象をfloatフォールバックで表示していることをScene Viewへ通知します。</summary>
        private static void DrawPrecisionFallbackStatus()
        {
            Handles.BeginGUI();
            GUI.Label(
                new Rect(12f, 34f, 360f, 24f),
                OmniL10n.Tr("Scene View: float fallback (precision not guaranteed)"),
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
                ResetHierarchyDoubleClick();
                RestoreRadialSelectionGuards();
                RestoreAllNativeGizmos();
                RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            }
        }

        private static void OnSceneClosing(
            global::UnityEngine.SceneManagement.Scene scene,
            bool removingScene)
        {
            ResetHierarchyDoubleClick();
            RestoreRadialSelectionGuards();
        }

        private static void Dispose()
        {
            OmniNativeFlightStepBridge.Unsubscribe(CompleteNativeFlightStep);
            s_NativeFlightEndSubscribed = false;
            EditorApplication.delayCall -= SynchronizeNewHierarchyWindows;
            Selection.selectionChanged -= SynchronizeNewHierarchyWindows;
            HierarchyWindow.BindView -= OnNewHierarchyBindView;
            foreach (HierarchyView view in NewHierarchyViews)
            {
                view?.UnregisterCallback<PointerDownEvent>(
                    OnNewHierarchyPointerDown,
                    TrickleDown.TrickleDown);
            }
            NewHierarchyViews.Clear();
            ResetHierarchyDoubleClick();
            ResetFocusKeyInvocation();
            CameraDistanceSafeCeilingOverrideForTesting = float.NaN;
            RestoreRadialSelectionGuards();
            RestoreAllNativeGizmos();
            States.Clear();
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
        }
    }
}
