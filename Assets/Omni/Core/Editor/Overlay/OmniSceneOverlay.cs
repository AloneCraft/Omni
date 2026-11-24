using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Localization;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using Unity.Mathematics;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 各Scene ViewへOmniの簡易操作を追加するUI Toolkit Overlayです。
    /// <para>
    /// Scene Viewの投影方式（Perspective / Orthographic）に応じて中身を丸ごと切り替えます。
    /// Perspectiveは既存のRadial（3D放射対数）操作一式、Orthographicは
    /// Editor専用の2D対数グリッド表示（<c>Omni.Editor.SceneViewOrtho.OrthoLogGridRenderer</c>）の
    /// トグルだけです。両者は独立した機能で、パラメータを共有しません。
    /// </para>
    /// <para>
    /// ScaleSpaceプロジェクトの同名オーバーレイを移植したものです。
    /// Standard/Radial比較描画は System A（GPU頂点ワープ）のみ移植済みで、実体は
    /// <see cref="Omni.Logical.LinearReferenceMeshRenderer"/> にあります。ここはその表示モードを
    /// 切り替えるUIだけを持ちます。
    /// </para>
    /// <para>
    /// 座標編集とナビゲーションはLogical座標を正本とし、Unityの単精度値は描画・GUI境界でのみ使います。
    /// </para>
    /// </summary>
    [UnityEditor.Overlays.OverlayAttribute(
        typeof(SceneView),
        OmniSceneOverlay.OverlayId,
        "Omni",
        true)]
    public sealed class OmniSceneOverlay : UnityEditor.Overlays.Overlay
    {
        internal const string OverlayId = "Omni.SceneOverlay";
        internal const string WarpCameraFieldName = "omni-warp-camera";
        internal const string RadialViewpointFieldName = "omni-radial-viewpoint";
        internal const string RadialDetailsName = "omni-radial-details";
        internal const string ShowRadialDriverToggleName = "omni-show-radial-driver";
        internal const string SyncToggleName = "omni-sync";
        internal const string SyncRotationButtonName = "omni-sync-rotation";
        internal const string SyncRowName = "omni-sync-row";
        internal const string FitBothSidesButtonName = "omni-fit-both-sides";
        internal const string StandardDisplayModeFieldName = "omni-standard-display-mode";
        internal const string RadialDisplayModeFieldName = "omni-radial-display-mode";
        internal const string ConnectionWireToggleName = "omni-connection-wire";
        internal const string ComparisonUnavailableLabelName = "omni-comparison-unavailable";
        internal const string OrthoLogGridToggleName = "omni-ortho-log-grid";
        internal const string OrthoLogGridDataTypeFieldName = "omni-ortho-log-grid-data-type";
        internal const string CoordinateXFieldName = "omni-coordinate-logical-x";
        internal const string CoordinateYFieldName = "omni-coordinate-logical-y";
        internal const string CoordinateZFieldName = "omni-coordinate-logical-z";
        internal const string RotationXFieldName = "omni-coordinate-rotation-x";
        internal const string RotationYFieldName = "omni-coordinate-rotation-y";
        internal const string RotationZFieldName = "omni-coordinate-rotation-z";
        internal const string PrecisionWarningLabelName = "omni-precision-warning";
        internal const string PrecisionActionsName = "omni-precision-actions";
        internal const string PrecisionSelectCulpritButtonName = "omni-precision-select-culprit";
        internal const string PrecisionOpenManagerButtonName = "omni-precision-open-manager";
        internal const string NoRadialSceneGuideName = "omni-no-radial-scene-guide";
        internal const string NoRadialSceneOpenManagerButtonName = "omni-no-radial-scene-open-manager";
        internal const string NavigationStatusLabelName = "omni-navigation-status";
        internal const string ManagerToggleName = "omni-manager-visible";
        internal const string ManagerToggleContainerName = "omni-manager-entry";
        private static readonly string OverlayStyleSheetPath = OmniProductPaths.Combine("Editor/Overlay/OmniSceneOverlay.uss");
        internal const string DebugFoldoutName = "omni-debug-foldout";
        internal const string SettingsFoldoutName = "omni-settings-foldout";
        internal const string CompactToggleClassName = "omni-compact-toggle";
        internal const string CompactToggleInputClassName = "omni-compact-toggle-input";
        private static readonly FieldInfo SerializedDisplayedField =
            typeof(UnityEditor.Overlays.Overlay).GetField(
                "m_Displayed",
                BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// 一つのScene Viewにだけ属する、自然なSceneGUI駆動のOverlay更新状態です。
        /// 周期タイマーやRepaint要求は持たず、外部イベントはdirty化だけを行います。
        /// </summary>
        private sealed class RefreshCoordinator
        {
            private readonly SceneView m_SceneView;
            private readonly OmniSceneOverlayController m_Controller;
            private Action m_CoordinateRefresh;
            private Action m_ProjectionRefresh;
            private Action m_ExternalStateRefresh;
            private Action m_ManagerRefresh;
            private SceneViewSnapshot m_LastSnapshot;
            private bool m_HasSnapshot;
            private bool m_IsAttached;
            private bool m_SceneGuiSubscribed;
            private bool m_HasAttachedBefore;
            private bool m_ExternalStateDirty = true;
            private int m_ViewStateRevision;
            private int m_AppliedViewStateRevision;

            internal RefreshCoordinator(
                SceneView sceneView,
                OmniSceneOverlayController controller)
            {
                m_SceneView = sceneView;
                m_Controller = controller;
            }

            internal int CoordinateRefreshCount { get; private set; }

            internal int ProjectionRefreshCount { get; private set; }

            internal int ExternalStateRefreshCount { get; private set; }

            internal void RegisterCoordinateRefresh(Action refresh)
            {
                m_CoordinateRefresh = refresh;
            }

            internal void RegisterProjectionRefresh(Action refresh)
            {
                m_ProjectionRefresh = refresh;
            }

            internal void RegisterExternalStateRefresh(Action refresh)
            {
                m_ExternalStateRefresh = refresh;
            }

            internal void RegisterManagerRefresh(Action refresh)
            {
                m_ManagerRefresh = refresh;
            }

            internal void Initialize()
            {
                ApplyCoordinateRefresh();
                ApplyProjectionRefresh();
                ApplyExternalStateRefresh();

                m_LastSnapshot = SceneViewSnapshot.Capture(m_SceneView);
                m_HasSnapshot = true;
                m_ExternalStateDirty = false;
                m_AppliedViewStateRevision = m_ViewStateRevision;
            }

            internal void Attach()
            {
                if (m_IsAttached)
                {
                    return;
                }

                m_IsAttached = true;
                if (!ReferenceEquals(m_SceneView, null) && m_SceneView != null)
                {
                    SceneView.duringSceneGui += OnDuringSceneGui;
                    m_SceneGuiSubscribed = true;
                }

                m_Controller.Changed += OnControllerChanged;
                Selection.selectionChanged += OnExternalStateChanged;
                Undo.undoRedoPerformed += OnExternalStateChanged;
                ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
                EditorApplication.focusChanged += OnEditorFocusChanged;
                EditorSceneManager.sceneOpened += OnSceneOpened;
                EditorSceneManager.sceneClosed += OnSceneClosed;
                EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
                OmniManagerOverlayBridge.VisibilityChanged += OnManagerVisibilityChanged;
                OmniManagerOverlayBridge.OpenHandlerAvailabilityChanged += OnManagerOpenHandlerAvailabilityChanged;
                RadialGlobalRenderSystem.ViewportVetoInvalidated += OnExternalStateChanged;

                // 再Attach時だけ、Panel外にいた間の外部変更を次の自然なSceneGUIで
                // 一度反映します。Camera/Projectionはsnapshot比較だけで検出できます。
                if (m_HasAttachedBefore)
                {
                    m_ExternalStateDirty = true;
                }

                m_HasAttachedBefore = true;
                m_ManagerRefresh?.Invoke();
            }

            internal void Detach()
            {
                if (!m_IsAttached)
                {
                    return;
                }

                m_IsAttached = false;
                if (m_SceneGuiSubscribed)
                {
                    SceneView.duringSceneGui -= OnDuringSceneGui;
                    m_SceneGuiSubscribed = false;
                }

                m_Controller.Changed -= OnControllerChanged;
                Selection.selectionChanged -= OnExternalStateChanged;
                Undo.undoRedoPerformed -= OnExternalStateChanged;
                ObjectChangeEvents.changesPublished -= OnObjectChangesPublished;
                EditorApplication.focusChanged -= OnEditorFocusChanged;
                EditorSceneManager.sceneOpened -= OnSceneOpened;
                EditorSceneManager.sceneClosed -= OnSceneClosed;
                EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
                OmniManagerOverlayBridge.VisibilityChanged -= OnManagerVisibilityChanged;
                OmniManagerOverlayBridge.OpenHandlerAvailabilityChanged -= OnManagerOpenHandlerAvailabilityChanged;
                RadialGlobalRenderSystem.ViewportVetoInvalidated -= OnExternalStateChanged;
            }

            internal void ProcessNaturalSceneGui(SceneView sceneView)
            {
                if (sceneView == null || sceneView != m_SceneView)
                {
                    return;
                }

                SceneViewSnapshot current = SceneViewSnapshot.Capture(sceneView);
                bool coordinateChanged = !m_HasSnapshot ||
                    !m_LastSnapshot.CoordinateEquals(current);
                bool projectionChanged = !m_HasSnapshot ||
                    !m_LastSnapshot.ProjectionEquals(current);
                bool viewStateChanged =
                    m_AppliedViewStateRevision != m_ViewStateRevision;

                if (coordinateChanged)
                {
                    ApplyCoordinateRefresh();
                }

                if (projectionChanged)
                {
                    ApplyProjectionRefresh();
                }

                if (m_ExternalStateDirty || viewStateChanged)
                {
                    ApplyExternalStateRefresh();
                }

                m_LastSnapshot = current;
                m_HasSnapshot = true;
                m_ExternalStateDirty = false;
                m_AppliedViewStateRevision = m_ViewStateRevision;
            }

            internal void MarkExternalStateDirty()
            {
                m_ExternalStateDirty = true;
                if (m_SceneView == null)
                {
                    ApplyExternalStateRefresh();
                    m_ExternalStateDirty = false;
                    m_AppliedViewStateRevision = m_ViewStateRevision;
                }
            }

            private void OnDuringSceneGui(SceneView sceneView)
            {
                if (Event.current == null || Event.current.type != EventType.Repaint)
                {
                    return;
                }

                ProcessNaturalSceneGui(sceneView);
            }

            private void OnControllerChanged()
            {
                m_ViewStateRevision++;
                MarkExternalStateDirty();
            }

            private void OnExternalStateChanged()
            {
                MarkExternalStateDirty();
            }

            private void OnObjectChangesPublished(ref ObjectChangeEventStream _)
            {
                MarkExternalStateDirty();
            }

            private void OnEditorFocusChanged(bool hasFocus)
            {
                if (hasFocus)
                {
                    MarkExternalStateDirty();
                }
            }

            private void OnSceneOpened(Scene _, OpenSceneMode __)
            {
                MarkExternalStateDirty();
            }

            private void OnSceneClosed(Scene _)
            {
                MarkExternalStateDirty();
            }

            private void OnActiveSceneChanged(Scene _, Scene __)
            {
                MarkExternalStateDirty();
            }

            private void OnManagerVisibilityChanged(bool _)
            {
                m_ManagerRefresh?.Invoke();
            }

            private void OnManagerOpenHandlerAvailabilityChanged()
            {
                m_ManagerRefresh?.Invoke();
            }

            private void ApplyCoordinateRefresh()
            {
                using var refreshScope =
                    OmniPerformanceMarkers.SceneViewOverlayCoordinateRefresh.Auto();
                if (m_CoordinateRefresh == null)
                {
                    return;
                }

                m_CoordinateRefresh();
                CoordinateRefreshCount++;
            }

            private void ApplyProjectionRefresh()
            {
                using var refreshScope =
                    OmniPerformanceMarkers.SceneViewOverlayProjectionRefresh.Auto();
                if (m_ProjectionRefresh == null)
                {
                    return;
                }

                m_ProjectionRefresh();
                ProjectionRefreshCount++;
            }

            private void ApplyExternalStateRefresh()
            {
                using var refreshScope =
                    OmniPerformanceMarkers.SceneViewOverlayExternalRefresh.Auto();
                if (m_ExternalStateRefresh == null)
                {
                    return;
                }

                m_ExternalStateRefresh();
                ExternalStateRefreshCount++;
            }
        }

        /// <summary>
        /// SceneGUI間で比較する非割当snapshotです。座標系と投影系を分離して比較し、
        /// 片方だけの変更で無関係なUIを再構築しません。
        /// </summary>
        private readonly struct SceneViewSnapshot
        {
            private readonly bool m_HasCamera;
            private readonly EntityId m_CameraEntityId;
            private readonly Vector3 m_PhysicalPosition;
            private readonly Quaternion m_PhysicalRotation;
            private readonly Quaternion m_SceneViewRotation;
            private readonly bool m_HasPosition;
            private readonly Omni.Logical.Position3 m_Position;
            private readonly bool m_IsOrthographic;
            private readonly Matrix4x4 m_ProjectionMatrix;
            private readonly string m_NavigationDiagnostic;

            private SceneViewSnapshot(
                bool hasCamera,
                EntityId cameraEntityId,
                Vector3 physicalPosition,
                Quaternion physicalRotation,
                Quaternion sceneViewRotation,
                bool hasPosition,
                Omni.Logical.Position3 logicalPosition,
                bool isOrthographic,
                Matrix4x4 projectionMatrix,
                string navigationDiagnostic)
            {
                m_HasCamera = hasCamera;
                m_CameraEntityId = cameraEntityId;
                m_PhysicalPosition = physicalPosition;
                m_PhysicalRotation = physicalRotation;
                m_SceneViewRotation = sceneViewRotation;
                m_HasPosition = hasPosition;
                m_Position = logicalPosition;
                m_IsOrthographic = isOrthographic;
                m_ProjectionMatrix = projectionMatrix;
                m_NavigationDiagnostic = navigationDiagnostic;
            }

            internal static SceneViewSnapshot Capture(SceneView sceneView)
            {
                if (sceneView == null || sceneView.camera == null)
                {
                    return default;
                }

                Camera camera = sceneView.camera;
                Transform cameraTransform = camera.transform;
                bool hasPosition =
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 logicalPosition);
                // Navigator行は座標の再描画で書くため、視点が動かない操作の終了（MouseUpの"completed"）も
                // ここで変化として拾います（UB-048: 離した後も"dragging"が残っていた）。
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(sceneView, out string navigationDiagnostic);
                return new SceneViewSnapshot(
                    true,
                    camera.GetEntityId(),
                    cameraTransform.position,
                    cameraTransform.rotation,
                    sceneView.rotation,
                    hasPosition,
                    logicalPosition,
                    camera.orthographic,
                    camera.projectionMatrix,
                    navigationDiagnostic);
            }

            internal bool CoordinateEquals(in SceneViewSnapshot other)
            {
                return m_HasCamera == other.m_HasCamera &&
                    m_CameraEntityId == other.m_CameraEntityId &&
                    m_PhysicalPosition.Equals(other.m_PhysicalPosition) &&
                    m_PhysicalRotation.Equals(other.m_PhysicalRotation) &&
                    m_SceneViewRotation.Equals(other.m_SceneViewRotation) &&
                    m_HasPosition == other.m_HasPosition &&
                    (!m_HasPosition || m_Position.Equals(other.m_Position)) &&
                    string.Equals(m_NavigationDiagnostic, other.m_NavigationDiagnostic, StringComparison.Ordinal);
            }

            internal bool ProjectionEquals(in SceneViewSnapshot other)
            {
                return m_HasCamera == other.m_HasCamera &&
                    m_CameraEntityId == other.m_CameraEntityId &&
                    m_IsOrthographic == other.m_IsOrthographic &&
                    m_ProjectionMatrix.Equals(other.m_ProjectionMatrix);
            }
        }

        internal readonly struct RefreshCounts
        {
            internal RefreshCounts(int coordinate, int projection, int externalState)
            {
                Coordinate = coordinate;
                Projection = projection;
                ExternalState = externalState;
            }

            internal int Coordinate { get; }

            internal int Projection { get; }

            internal int ExternalState { get; }
        }

        /// <summary>CreatePanelContentが返した内容です。表示状態の変更をRefreshCoordinatorへ伝えるために保持します。</summary>
        [NonSerialized]
        private VisualElement m_PanelContent;

        [NonSerialized]
        private bool m_StartupRollPending;

        /// <summary>
        /// ツールバーの "SS" を押した時点で中身を出します（collapsed のピル化を防ぎます）。
        /// </summary>
        public override void OnCreated()
        {
            base.OnCreated();
            collapsed = false;
            displayedChanged += OnDisplayedChanged;
            m_StartupRollPending = true;
            EditorApplication.delayCall += ResetRestoredWorldRoll;
            if (containerWindow is SceneView sceneView)
            {
                SynchronizeDisplayState(sceneView, ResolveIntendedDisplay(displayed));
            }
        }

        /// <inheritdoc />
        public override void OnWillBeDestroyed()
        {
            EditorApplication.delayCall -= ResetRestoredWorldRoll;
            m_StartupRollPending = false;
            if (containerWindow is SceneView sceneView)
            {
                // SetNavigatorOverlayVisible(false)は使いません。それはOverlay.displayed=falseを
                // 書き、Unityがウィンドウレイアウトへ永続化するため、次回Editor起動時にオーバーレイが
                // 非表示で復元され、対数レンダリングが気付かれないまま恒久的にOFFへ落ちます
                // （CloseNavigatorGateWithoutPersistingのremarks参照）。破棄時はナビゲーション
                // 操作ゲートを閉じるだけにします。
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(sceneView);
            }

            displayedChanged -= OnDisplayedChanged;
            base.OnWillBeDestroyed();
        }

        /// <summary>レイアウト復元後に、このViewの保存姿勢を一度だけ正規化します。</summary>
        private void ResetRestoredWorldRoll()
        {
            if (!m_StartupRollPending)
            {
                return;
            }

            m_StartupRollPending = false;
            if (containerWindow is SceneView sceneView &&
                ResolveIntendedDisplay(displayed) &&
                OmniEditorSettings.instance.LookRotationBasis == OmniLookRotationBasis.World &&
                !Omni.Logical.SceneViewViewportController.TryResetWorldLookRoll(sceneView))
            {
                Debug.LogWarning("Omni: 復元した Scene View のロールを正規化できませんでした。");
            }
        }

        /// <summary>
        /// オーバーレイの表示/非表示を、論理座標を変えずに対数(Radial)ワープの
        /// 有効/無効へ反映します。
        /// </summary>
        /// <remarks>
        /// 非表示中は<see cref="RadialGlobalEditorDriver.ResolveDriver"/>が
        /// <c>OverlayHidden</c>を最優先で見て恒等（ワープ無し）を返すため、Scene Viewは
        /// 標準Unity描画になります。設定元と<see cref="OmniViewState.ExploreFromSceneView"/>
        /// の状態自体は書き換えないので、
        /// 再表示すると直前の論理座標と対数レンダリング設定へそのまま復帰します。
        /// floatへ有限変換できない論理座標はUnityへ渡さず、直前の有限な物理proxyを保ちます。
        /// </remarks>
        private void OnDisplayedChanged(bool isDisplayed)
        {
            if (containerWindow is SceneView sceneView)
            {
                SynchronizeDisplayState(sceneView, ResolveIntendedDisplay(isDisplayed));
            }
        }

        /// <inheritdoc />
        public override VisualElement CreatePanelContent()
        {
            if (containerWindow is not SceneView sceneView)
            {
                return new SelectableLabel(OmniL10n.Tr("Omni: Scene View is unavailable."));
            }

            // OnCreatedより先にPanel生成が走るUnityバージョンでも、可視状態を必ず同期する。
            SynchronizeDisplayState(sceneView, ResolveIntendedDisplay(displayed));
            m_PanelContent = CreateContent(sceneView, () => sceneView.Repaint());
            return m_PanelContent;
        }

        /// <summary>
        /// Unityの永続表示選択とOmniの操作ゲート・描画状態を、論理座標を変えず同期します。
        /// </summary>
        private void SynchronizeDisplayState(SceneView sceneView, bool isDisplayed)
        {
            if (sceneView == null)
            {
                return;
            }

            // displayedChangedは既にUnity側の表示状態が変わった後に届きます。ここでdisplayedへ
            // 書き戻すと、6.6のm_ForceHiddenをユーザー選択へ逆流させるため、操作ゲートだけを同期します。
            OmniSceneNavigationGestureRouter.SetNavigatorGateVisibleWithoutPersisting(
                sceneView, isDisplayed);
            if (!Omni.Logical.SceneViewViewportController.
                    TrySetOverlayHiddenPreservingCoordinates(sceneView, !isDisplayed))
            {
                OmniViewStateRegistry.GetOrCreate(sceneView).OverlayHidden = !isDisplayed;
                sceneView.Repaint();
            }

            if (isDisplayed)
            {
                collapsed = false;
            }

            MarkPanelExternalStateDirty(sceneView);
        }

        /// <summary>
        /// Unity 6.6では公開displayedが一時的なm_ForceHiddenも含むため、利用可能なら
        /// 永続化対象のm_Displayedをユーザーの表示選択として使います。
        /// </summary>
        private bool ResolveIntendedDisplay(bool publicDisplayed)
        {
            bool hasSerializedDisplayed = false;
            bool serializedDisplayed = false;
            if (SerializedDisplayedField != null)
            {
                try
                {
                    object value = SerializedDisplayedField.GetValue(this);
                    if (value is bool boolValue)
                    {
                        hasSerializedDisplayed = true;
                        serializedDisplayed = boolValue;
                    }
                }
                catch (Exception)
                {
                    // Unity内部契約が変わった場合は公開APIへフォールバックします。
                }
            }

            return ResolveIntendedDisplayForTesting(
                publicDisplayed,
                hasSerializedDisplayed,
                serializedDisplayed);
        }

        /// <summary>Unityの公開表示状態と永続表示選択から、Omniが採用する表示意図を返します。</summary>
        internal static bool ResolveIntendedDisplayForTesting(
            bool publicDisplayed,
            bool hasSerializedDisplayed,
            bool serializedDisplayed)
        {
            return hasSerializedDisplayed ? serializedDisplayed : publicDisplayed;
        }

        /// <summary>
        /// OverlayHiddenなどの変更を表示制御へ反映するため、パネル内容の外部状態をdirtyにします。
        /// </summary>
        /// <remarks>
        /// <see cref="RefreshCoordinator"/>はdirtyのときだけ外部状態に依存する操作可否を
        /// 再計算します。OverlayHiddenは変更通知を持たないため、書き換えた直後に通知します。
        /// </remarks>
        private void MarkPanelExternalStateDirty(SceneView sceneView)
        {
            if (m_PanelContent?.userData is RefreshCoordinator coordinator)
            {
                coordinator.MarkExternalStateDirty();
            }

            sceneView.Repaint();
        }

        internal static VisualElement CreateContent(UnityEngine.Object owner, Action repaint)
        {
            var controller = new OmniSceneOverlayController(owner, repaint);
            OmniViewState state = controller.State;
            var ownerSceneView = owner as SceneView;
            Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state);
            var refreshCoordinator = new RefreshCoordinator(ownerSceneView, controller);

            var root = new VisualElement
            {
                name = "omni-overlay-root"
            };
            StyleSheet styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(OverlayStyleSheetPath);
            if (styleSheet != null)
            {
                root.styleSheets.Add(styleSheet);
            }

            root.AddToClassList("omni-overlay-panel");
            root.style.minWidth = 240.0f;
            root.style.maxWidth = 360.0f;
            root.style.paddingTop = 4.0f;
            root.style.paddingRight = 4.0f;
            root.style.paddingBottom = 4.0f;
            root.style.paddingLeft = 4.0f;

            DropdownField lookRotationBasisField = BuildLookRotationBasisField(ownerSceneView, repaint);
            root.Add(lookRotationBasisField);

            // Debug・Settingsを両方展開すると中身が約30要素を超え、上限が無いとOverlay全体が
            // Scene Viewの3Dビューを覆うまで伸びてしまう（Overlayの矩形はマウスイベントを消費する
            // ため、覆われた範囲は3Dピッキングが効かなくなる。実機で確認済みの不具合）。
            // 以前はDebug側だけが内部に個別のScrollViewを持っていたが、Settings側には無く
            // 非対称だったため、Overlay全体を1つの共通ScrollViewでまとめる。
            var scrollView = new ScrollView(ScrollViewMode.Vertical)
            {
                style = { maxHeight = 560.0f },
            };
            root.Add(scrollView);

            // Toggle以外を操作可能に見せないため、枠は視認性だけを担う非操作要素にします。
            var managerEntry = new VisualElement { name = ManagerToggleContainerName };
            managerEntry.AddToClassList("omni-manager-frame");
            managerEntry.style.width = Length.Percent(100.0f);
            managerEntry.style.marginBottom = 4.0f;
            managerEntry.style.paddingTop = 4.0f;
            managerEntry.style.paddingRight = 6.0f;
            managerEntry.style.paddingBottom = 4.0f;
            managerEntry.style.paddingLeft = 6.0f;
            var managerToggle = new Toggle(OmniL10n.Tr("Omni Manager")) { name = ManagerToggleName, value = OmniManagerOverlayBridge.IsVisible, tooltip = OmniL10n.Tr("Open or close Omni Manager") };
            managerToggle.style.width = Length.Percent(100.0f);
            managerToggle.labelElement.style.unityFontStyleAndWeight = FontStyle.Bold;
            managerEntry.Add(managerToggle);
            managerToggle.RegisterValueChangedCallback(evt => OmniManagerOverlayBridge.SetVisible(evt.newValue));
            scrollView.Add(managerEntry);

            var debugFoldout = new Foldout
            {
                name = DebugFoldoutName,
                text = OmniL10n.Tr("Debug"),
                value = false,
            };
            VisualElement debugContent = OmniDebugOverlay.CreateContent(
                owner, repaint, () => debugFoldout.value);
            debugFoldout.Add(debugContent);
            debugFoldout.RegisterValueChangedCallback(change =>
            {
                if (change.newValue)
                {
                    OmniDebugOverlay.NotifyContentVisibilityChanged(debugContent);
                }
            });

            var settingsFoldout = new Foldout
            {
                name = SettingsFoldoutName,
                text = OmniL10n.Tr("Controls and Display"),
                value = false,
            };
            VisualElement settingsContent = OmniSettingsOverlay.CreateContent(
                owner, repaint, () => settingsFoldout.value);
            settingsFoldout.Add(settingsContent);
            settingsFoldout.RegisterValueChangedCallback(change =>
            {
                if (change.newValue)
                {
                    OmniSettingsOverlay.NotifyContentVisibilityChanged(settingsContent);
                }
            });

            if (ownerSceneView != null)
            {
                VisualElement coordinateRoot = BuildCoordinateContent(
                    ownerSceneView, out Action refreshCoordinate);
                refreshCoordinator.RegisterCoordinateRefresh(refreshCoordinate);
                scrollView.Add(coordinateRoot);
            }

            scrollView.Add(settingsFoldout);
            scrollView.Add(debugFoldout);

            VisualElement perspectiveRoot = BuildPerspectiveContent(
                controller, state, ownerSceneView, out Action refreshPerspective);
            VisualElement orthographicRoot = BuildOrthographicContent(controller, state);

            root.Insert(1, perspectiveRoot);
            root.Insert(2, orthographicRoot);

            bool IsOrthographic()
            {
                return ownerSceneView != null &&
                    ownerSceneView.camera != null &&
                    ownerSceneView.camera.orthographic;
            }

            void RefreshProjectionVisibility()
            {
                bool isOrtho = IsOrthographic();
                perspectiveRoot.style.display = isOrtho ? DisplayStyle.None : DisplayStyle.Flex;
                orthographicRoot.style.display = isOrtho ? DisplayStyle.Flex : DisplayStyle.None;
                lookRotationBasisField.SetEnabled(
                    ownerSceneView == null ||
                    (!ownerSceneView.in2DMode && !ownerSceneView.isRotationLocked));
            }

            void SyncManagerVisibility()
            {
                bool isVisible = OmniManagerOverlayBridge.IsVisible;
                bool isOpenHandlerRegistered = OmniManagerOverlayBridge.IsOpenHandlerRegistered;
                managerToggle.SetEnabled(isOpenHandlerRegistered);
                managerToggle.SetValueWithoutNotify(isVisible);
                managerEntry.EnableInClassList("omni-manager-frame--visible", isVisible);
                managerEntry.EnableInClassList("omni-manager-frame--unavailable", !isOpenHandlerRegistered);
                managerEntry.SetEnabled(isOpenHandlerRegistered);
            }

            refreshCoordinator.RegisterProjectionRefresh(RefreshProjectionVisibility);
            refreshCoordinator.RegisterExternalStateRefresh(refreshPerspective);
            refreshCoordinator.RegisterManagerRefresh(SyncManagerVisibility);
            SyncManagerVisibility();
            refreshCoordinator.Initialize();

            root.userData = refreshCoordinator;
            root.RegisterCallback<AttachToPanelEvent>(_ => refreshCoordinator.Attach());
            root.RegisterCallback<DetachFromPanelEvent>(_ => refreshCoordinator.Detach());

            ApplyCompactToggleStyle(root);

            return root;
        }

        /// <summary>
        /// 通常のチェックボックスだけを四角く強調し、Foldout見出しの内部Toggleは除外します。
        /// </summary>
        /// <remarks>
        /// Foldoutの三角と見出しも内部ではToggleです。unity-toggle__inputを一律18pxにすると
        /// 見出し文字まで切り落とされるため、通常Toggleに専用クラスを付けてUSSを限定します。
        /// </remarks>
        private static void ApplyCompactToggleStyle(VisualElement root)
        {
            root.Query<Toggle>().ForEach(toggle =>
            {
                if (!toggle.ClassListContains("unity-foldout__toggle"))
                {
                    toggle.AddToClassList(CompactToggleClassName);
                    toggle.Q<VisualElement>(className: "unity-toggle__input")?
                        .AddToClassList(CompactToggleInputClassName);
                }
            });
        }

        /// <summary>
        /// ラベル幅をそろえる基準の左端を、候補（優先順）のうち最初に「実際に表示されている」入力部から返します。
        /// 非表示の欄（自身や祖先が display:none）は幅0で、worldBoundの位置も未計算か古いままなので基準にしません。
        /// </summary>
        internal static bool TryResolveAlignmentTargetX(
            IEnumerable<VisualElement> candidates, out float targetX)
        {
            foreach (VisualElement candidate in candidates)
            {
                if (candidate == null || candidate.panel == null)
                {
                    continue;
                }

                if (TryResolveAlignmentTargetX(candidate.worldBound, out targetX))
                {
                    return true;
                }
            }

            targetX = 0.0f;
            return false;
        }

        /// <summary>左端と幅が有効（NaNでなく、幅が正）なら、その左端を基準として返します。</summary>
        internal static bool TryResolveAlignmentTargetX(Rect worldBound, out float targetX)
        {
            targetX = worldBound.x;
            return !float.IsNaN(worldBound.x) && !float.IsNaN(worldBound.width) && worldBound.width > 0.0f;
        }

        /// <summary>常用するRMB回転基準をOverlay最上段へ構築します。</summary>
        private static DropdownField BuildLookRotationBasisField(
            SceneView ownerSceneView,
            Action repaint)
        {
            var labels = new List<string>();
            foreach (OmniLookRotationBasis choice in OmniSettingsOverlay.LookRotationBasisChoices)
            {
                labels.Add(OmniSettingsOverlay.ResolveLookRotationBasisLabel(choice));
            }

            var field = new DropdownField(
                OmniL10n.Tr("RMB Rotation Basis"), labels, 0)
            {
                name = OmniSettingsOverlay.LookRotationBasisFieldName,
                tooltip = OmniL10n.Tr(
                    "World Lock: horizontal look turns around the world Y axis (switching smoothly " +
                    "to the captured camera up axis near a straight up or down view to prevent roll).\n" +
                    "View Lock: horizontal look always turns around the camera up axis captured when " +
                    "RMB is pressed.\n" +
                    "Roll Lock: keeps the roll (tilt from the horizon) captured when RMB is pressed " +
                    "and only changes pitch and yaw."),
            };
            field.AddToClassList("omni-primary-control");
            field.SetValueWithoutNotify(OmniSettingsOverlay.ResolveLookRotationBasisLabel(
                OmniEditorSettings.instance.LookRotationBasis));
            field.RegisterValueChangedCallback(change =>
            {
                if (OmniSettingsOverlay.TryResolveLookRotationBasisFromLabel(
                        change.newValue, out OmniLookRotationBasis basis))
                {
                    OmniEditorSettings.instance.LookRotationBasis = basis;
                    if (basis == OmniLookRotationBasis.World)
                    {
                        // View基準で上下を向いたままWorld基準へ移ると、次のRMB操作が
                        // 傾いた視線から始まり水平移動の向きが分かりにくい。Overlay非表示時と
                        // 同じくLogical eyeを保持したままpivotを再構築し、Worldの水平姿勢へ戻す。
                        Omni.Logical.SceneViewViewportController.
                            TryResetWorldLookPitch(ownerSceneView);
                    }

                    repaint?.Invoke();
                }
            });
            return field;
        }

        internal static RefreshCounts GetRefreshCountsForTests(VisualElement root)
        {
            return root?.userData is RefreshCoordinator coordinator
                ? new RefreshCounts(
                    coordinator.CoordinateRefreshCount,
                    coordinator.ProjectionRefreshCount,
                    coordinator.ExternalStateRefreshCount)
                : default;
        }

        internal static void ProcessNaturalSceneGuiForTests(
            VisualElement root,
            SceneView sceneView)
        {
            if (root?.userData is RefreshCoordinator coordinator)
            {
                coordinator.ProcessNaturalSceneGui(sceneView);
            }
        }

        internal static void MarkExternalStateDirtyForTests(VisualElement root)
        {
            if (root?.userData is RefreshCoordinator coordinator)
            {
                coordinator.MarkExternalStateDirty();
            }
        }

        /// <summary>Panelへ接続せずに、接続時と同じ外部イベント購読を開始します（テスト用）。</summary>
        internal static void AttachForTests(VisualElement root)
        {
            if (root?.userData is RefreshCoordinator coordinator)
            {
                coordinator.Attach();
            }
        }

        /// <summary><see cref="AttachForTests"/>で開始した外部イベント購読を解除します（テスト用）。</summary>
        internal static void DetachForTests(VisualElement root)
        {
            if (root?.userData is RefreshCoordinator coordinator)
            {
                coordinator.Detach();
            }
        }

        /// <summary>
        /// 現在のScene ViewカメラのLogical座標と角度を表示します。
        /// 位置・角度ともX/Y/Z個別のフィールドで直接編集できます。
        /// </summary>
        private static VisualElement BuildCoordinateContent(
            SceneView sceneView,
            out Action refresh)
        {
            var root = new VisualElement
            {
                name = "omni-coordinate-content",
            };
            root.style.marginBottom = 4.0f;

            var precisionLabel = new SelectableLabel { name = PrecisionWarningLabelName };
            precisionLabel.style.whiteSpace = WhiteSpace.Normal;
            precisionLabel.style.color = new Color(1.0f, 0.72f, 0.25f);

            // 警告に対処の導線として「Select Object」を付けます。Omni Managerの切替はOmni Managerのチェックで開きます。
            UnityEngine.Object precisionCulprit = null;
            var precisionActions = new VisualElement
            {
                name = PrecisionActionsName,
                style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginBottom = 2.0f },
            };
            var selectCulpritButton = new Button(() =>
            {
                if (precisionCulprit != null)
                {
                    Selection.activeObject = precisionCulprit;
                    EditorGUIUtility.PingObject(precisionCulprit);
                }
            })
            {
                name = PrecisionSelectCulpritButtonName,
                text = OmniL10n.Tr("Select Object"),
                tooltip = OmniL10n.Tr("Selects the object that uses a standard material."),
            };
            precisionActions.Add(selectCulpritButton);
            precisionActions.Add(CreateOpenManagerButton(PrecisionOpenManagerButtonName));
            precisionActions.style.display = DisplayStyle.None;

            var navigationLabel = new SelectableLabel { name = NavigationStatusLabelName };
            navigationLabel.style.whiteSpace = WhiteSpace.Normal;

            // Logical座標はfloat/doubleへ狭小化せず、全精度の10進文字列で編集します。
            var positionX = new OmniScientificLengthField("X", true, true) { name = CoordinateXFieldName };
            var positionY = new OmniScientificLengthField("Y", true, true) { name = CoordinateYFieldName };
            var positionZ = new OmniScientificLengthField("Z", true, true) { name = CoordinateZFieldName };
            TextField[] positionFields = { positionX, positionY, positionZ };
            string positionTooltip = OmniL10n.Tr(
                "The logical position of the Scene View camera.\n" +
                "Enter a value and press Enter to move the camera to that position.");
            foreach (TextField field in positionFields)
            {
                field.tooltip = positionTooltip;
                SetCompactRightAligned(field);
            }

            // FloatFieldは入力文字列1e39をfloat.MaxValueへ暗黙に飽和させるため、
            // 利用者が入力した値が表現範囲外だったことを確定時には判別できません。
            // DoubleFieldで元の数値範囲を保持し、Quaternionを作る直前にfloat境界を検証します（UB-024）。
            var rotationX = new DoubleField("X") { name = RotationXFieldName };
            var rotationY = new DoubleField("Y") { name = RotationYFieldName };
            var rotationZ = new DoubleField("Z") { name = RotationZFieldName };
            DoubleField[] rotationFields = { rotationX, rotationY, rotationZ };
            string rotationTooltip = OmniL10n.Tr(
                "The absolute world-space orientation of the Scene View camera " +
                "(World Euler angles, in degrees).\n" +
                "RMB navigation uses the rotation basis selected in Omni Settings; " +
                "these fields are not yaw/pitch/roll controls.\n" +
                "Enter a value and press Enter to change the orientation while keeping the position.");
            foreach (DoubleField field in rotationFields)
            {
                field.isDelayed = true;
                field.tooltip = rotationTooltip;
                SetCompactRightAligned(field);
            }

            var positionRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            positionRow.Add(new SelectableLabel(OmniL10n.Tr("Position")) { style = { minWidth = 30.0f } });
            positionRow.Add(positionX);
            positionRow.Add(positionY);
            positionRow.Add(positionZ);

            var rotationRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            rotationRow.Add(new SelectableLabel(OmniL10n.Tr("Angle"))
                { style = { minWidth = 30.0f } });
            rotationRow.Add(rotationX);
            rotationRow.Add(rotationY);
            rotationRow.Add(rotationZ);

            var logicalHeaderLabel = new SelectableLabel(OmniL10n.Tr("Logical:"));
            var logicalGroup = new VisualElement();
            logicalGroup.style.marginLeft = 8.0f;
            logicalGroup.Add(positionRow);
            logicalGroup.Add(rotationRow);

            root.Add(precisionLabel);
            root.Add(precisionActions);
            root.Add(navigationLabel);
            root.Add(logicalHeaderLabel);
            root.Add(logicalGroup);

            // 編集中に定期更新で入力が上書きされると打ち直しになるため、
            // いずれかのフィールドが実際にフォーカスを持っている間は同期を止める。
            // 以前は単一のboolを値変更コールバックが明示的にfalseへ戻す実装だったが、
            // UIElementsのイベント順序（FocusOut(X)→FocusIn(Y)→Blur(X)→ChangeEvent(X)）では
            // Tabで次の欄へ移った直後に必ずfalseへ戻ってしまい、Yがフォーカスを
            // 保持したままでも定期更新に上書きされていた（実機で確認済みの不具合）。
            // 実際にフォーカスを持つフィールドの集合から都度判定する。
            var focusedFields = new HashSet<VisualElement>();
            foreach (VisualElement field in positionFields)
            {
                field.RegisterCallback<FocusInEvent>(_ => focusedFields.Add(field));
                field.RegisterCallback<FocusOutEvent>(_ => focusedFields.Remove(field));
            }

            foreach (VisualElement field in rotationFields)
            {
                field.RegisterCallback<FocusInEvent>(_ => focusedFields.Add(field));
                field.RegisterCallback<FocusOutEvent>(_ => focusedFields.Remove(field));
            }

            // 位置・角度欄の入力を受け付けなかった理由です。Refreshが警告行を作り直しても消えないよう、
            // 次に位置・角度を確定できたとき、または欄の文字を編集し始めたときまで保持します（UB-023）。
            string coordinateInputError = null;

            void UpdatePrecision()
            {
                string warning = BuildPrecisionWarning(
                    sceneView, out bool offerSwitch, out UnityEngine.Object culprit);
                precisionLabel.text = ResolvePrecisionLabel(coordinateInputError, warning);
                precisionCulprit = culprit;
                precisionActions.style.display = offerSwitch ? DisplayStyle.Flex : DisplayStyle.None;
                selectCulpritButton.style.display = culprit != null ? DisplayStyle.Flex : DisplayStyle.None;
            }

            // Refreshはカメラ座標が変わった描画でしか呼ばれないため、視点が止まったまま文字を編集しても
            // 警告行が残らないよう、消したときはここで書き直します（UB-023、実機で確認）。
            void ClearCoordinateInputError()
            {
                if (coordinateInputError == null)
                {
                    return;
                }

                coordinateInputError = null;
                UpdatePrecision();
            }

            void Refresh()
            {
                if (sceneView == null || sceneView.camera == null)
                {
                    return;
                }

                Vector3 unity = sceneView.camera.transform.position;

                // 論理位置は必ず正本（ViewportState.LogicalPivot）から出します。
                // 以前はここで物理カメラのTransformを読んでいましたが、論理位置が安全域の外へ
                // 出ると物理ピボットは原点へピン留めされるため、正本が遥か彼方にあっても
                // 「もっともらしい小さな値」が表示され、利用者が迷子になったことに気付けませんでした
                // （実機で論理2.3e29mに対し物理(1067,334,-586)が表示されていた）。
                Omni.Logical.Position3 logical = Omni.Logical.Position3.Zero;
                if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out logical))
                {
                    Omni.Logical.Position3.TryFromFloat3(
                        new float3(unity.x, unity.y, unity.z), out logical);
                }

                UpdatePrecision();
                navigationLabel.text = BuildNavigationStatus(sceneView);

                if (focusedFields.Count == 0)
                {
                    positionX.SetValueWithoutNotify(logical.Value.X);
                    positionY.SetValueWithoutNotify(logical.Value.Y);
                    positionZ.SetValueWithoutNotify(logical.Value.Z);

                    Vector3 euler = sceneView.rotation.eulerAngles;
                    rotationX.SetValueWithoutNotify(euler.x);
                    rotationY.SetValueWithoutNotify(euler.y);
                    rotationZ.SetValueWithoutNotify(euler.z);
                }
            }

            // 移動・回転の直後は Refresh() を同期的に呼びません。sceneView.pivot へ書き込んでも
            // Unityが実際に sceneView.camera.transform.position を再計算するのはScene Viewの
            // 描画サイクル内であり、このコールバックの中では未反映です。直後に読み直すと
            // 古い座標でフィールドを上書きしてしまい、入力した値が古い値へ戻って見えます
            // （実機で確認済みの不具合）。EditorApplication.delayCallで次のエディタ更新まで
            // 待ってから読み直します。
            EventCallback<ChangeEvent<string>> onPositionChanged = change =>
            {
                bool resolved = TryResolveEditedPosition(
                    change.target, change.newValue, positionX, positionY, positionZ,
                    out Omni.Logical.Position3 target);
                bool moved = resolved &&
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, target, sceneView.rotation);
                if (moved)
                {
                    coordinateInputError = null;
                    NotifyLogicalPoseFieldApplied(sceneView, "Position");
                }
                else
                {
                    coordinateInputError = OmniL10n.Tr(
                        "⚠ Could not move the position (enter a finite Logical decimal or scientific value).");
                    UpdatePrecision();
                    // 解析できなかった入力では移動を試みていないため、移動失敗としては記録しない。
                    if (resolved)
                    {
                        Debug.LogWarning(OmniL10n.Tr(
                            "[Omni] TryMoveCamera failed. target={0}", target));
                    }
                }

                EditorApplication.delayCall += Refresh;
            };
            positionX.RegisterValueChangedCallback(onPositionChanged);
            positionY.RegisterValueChangedCallback(onPositionChanged);
            positionZ.RegisterValueChangedCallback(onPositionChanged);
            // Enterで確定するとUIElementsは欄へフォーカスを入れ直すため、FocusInを契機にすると
            // 保持した直後の入力エラーが消えます（実機の計測で確認）。文字の編集を契機にします。
            foreach (VisualElement field in positionFields)
            {
                field.RegisterCallback<InputEvent>(_ => ClearCoordinateInputError());
            }

            EventCallback<ChangeEvent<double>> onRotationChanged = _ =>
            {
                bool resolved = TryResolveEditedRotation(
                    rotationX.value,
                    rotationY.value,
                    rotationZ.value,
                    out Vector3 euler,
                    out Quaternion rotation);
                bool moved = false;
                if (resolved &&
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 currentPosition))
                {
                    moved = Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, currentPosition, rotation);
                }

                if (moved)
                {
                    coordinateInputError = null;
                    NotifyLogicalPoseFieldApplied(sceneView, "Rotation");
                }
                else
                {
                    coordinateInputError = OmniL10n.Tr(
                        "⚠ Could not change the orientation (enter a finite angle within the " +
                        "floating-point representable range).");
                    UpdatePrecision();
                    // 無効な利用者入力はOverlayで説明し、Consoleを汚さない。
                    // 妥当な回転を作れたのに適用できなかった場合だけ製品異常として記録します。
                    if (resolved)
                    {
                        Debug.LogWarning(OmniL10n.Tr(
                            "[Omni] TryMoveCamera failed while changing rotation. euler={0}", euler));
                    }
                }

                EditorApplication.delayCall += Refresh;
            };
            rotationX.RegisterValueChangedCallback(onRotationChanged);
            rotationY.RegisterValueChangedCallback(onRotationChanged);
            rotationZ.RegisterValueChangedCallback(onRotationChanged);
            foreach (VisualElement field in rotationFields)
            {
                field.RegisterCallback<InputEvent>(_ => ClearCoordinateInputError());
            }

            refresh = Refresh;
            return root;
        }

        /// <summary>
        /// 論理「位置」「角度」欄の入力でカメラ姿勢を置き換えたことを不変条件モニタへ伝えます。
        /// </summary>
        /// <remarks>
        /// Overlay（UIElements）の入力はScene ViewのIMGUI入力として監視に記録されないため、通知しないと
        /// 利用者が指示した視点変更が「Stable without input」の破れとして警告されます（UB-019。UB-014と同種）。
        /// 比較基準だけを破棄し、違反の記録は残します。失敗時は姿勢が変わらないので通知しません。
        /// </remarks>
        private static void NotifyLogicalPoseFieldApplied(SceneView sceneView, string field)
        {
            Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyCameraDiscontinuity(
                sceneView, "overlay logical field: " + field);
        }

        /// <summary>
        /// Overlayの角度入力を、UnityのQuaternionへ安全に変換します。
        /// </summary>
        /// <remarks>
        /// DoubleFieldが保持する元の数値範囲で先に検証します。floatへ変換してから検証すると、
        /// 1e39などがfloat.MaxValueへ飽和し、入力範囲外だった事実を失います（UB-024）。
        /// </remarks>
        internal static bool TryResolveEditedRotation(
            double x,
            double y,
            double z,
            out Vector3 euler,
            out Quaternion rotation)
        {
            euler = default;
            rotation = Quaternion.identity;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) ||
                x < float.MinValue || x > float.MaxValue ||
                y < float.MinValue || y > float.MaxValue ||
                z < float.MinValue || z > float.MaxValue)
            {
                return false;
            }

            euler = new Vector3((float)x, (float)y, (float)z);
            rotation = Quaternion.Euler(euler);
            return float.IsFinite(rotation.x) &&
                float.IsFinite(rotation.y) &&
                float.IsFinite(rotation.z) &&
                float.IsFinite(rotation.w);
        }

        /// <summary>
        /// 位置欄の確定から移動先を組み立てます。編集した欄だけ入力文字列を解析し、
        /// 残り2軸は欄が保持する全精度の論理値を使います。
        /// </summary>
        /// <remarks>
        /// 欄の文字列はフォーカスが無いと3桁の短縮表示へ置き換わるため、3欄の文字列を解析し直すと
        /// 編集していない軸が表示の丸め値へ変わり、カメラが動きます（UB-021）。
        /// </remarks>
        internal static bool TryResolveEditedPosition(
            object editedField,
            string editedText,
            OmniScientificLengthField positionX,
            OmniScientificLengthField positionY,
            OmniScientificLengthField positionZ,
            out Omni.Logical.Position3 position)
        {
            position = Omni.Logical.Position3.Zero;
            if (positionX == null || positionY == null || positionZ == null ||
                !OmniLengthFormat.TryParseOverlay(editedText, true, true, out Omni.Logical.Scalar edited))
            {
                return false;
            }

            Omni.Logical.Scalar x = positionX.Value;
            Omni.Logical.Scalar y = positionY.Value;
            Omni.Logical.Scalar z = positionZ.Value;
            if (ReferenceEquals(editedField, positionX))
            {
                x = edited;
            }
            else if (ReferenceEquals(editedField, positionY))
            {
                y = edited;
            }
            else if (ReferenceEquals(editedField, positionZ))
            {
                z = edited;
            }
            else
            {
                return false;
            }

            position = new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
            return true;
        }

        /// <summary>
        /// 精度警告の行に出す文言を返します。入力を受け付けなかった理由を先に、精度警告を後に並べます。
        /// </summary>
        /// <remarks>
        /// 位置欄の確定後に<c>Refresh</c>が警告行を作り直すため、入力エラーを別に保持して
        /// ここで合成しないと、利用者が読む前に消えます（UB-023）。
        /// </remarks>
        internal static string ResolvePrecisionLabel(string inputError, string precisionWarning)
        {
            if (string.IsNullOrEmpty(inputError))
            {
                return precisionWarning ?? string.Empty;
            }
            else if (string.IsNullOrEmpty(precisionWarning))
            {
                return inputError;
            }
            else
            {
                return inputError + "\n" + precisionWarning;
            }
        }

        /// <summary>
        /// 位置・角度の数値入力欄を、ウィンドウ幅を広げないコンパクトな固定幅にし、
        /// 数値を右詰めで表示します。既定のflexGrowのままだとオーバーレイの幅いっぱいまで
        /// 広がってしまうため、X/Y/Zを横に3つ並べる用途では明示的に詰める必要があります。
        /// </summary>
        private static void SetCompactRightAligned(VisualElement field)
        {
            field.style.flexGrow = 0.0f;
            field.style.flexShrink = 0.0f;
            field.style.width = 84.0f;

            // 既定のUSSでは unity-base-field__label に約120px前後の最小幅がある。
            // "X"/"Y"/"Z"の1文字ラベルにこの既定値が乗ると、フィールド全体84pxの
            // ほとんどをラベルが占有し、入力欄が実質幅ゼロまで潰れて見えなくなる
            // （実機で確認済みの不具合）。ラベル側の最小幅を明示的に縮める。
            VisualElement label = field.Q(className: "unity-base-field__label");
            if (label != null)
            {
                label.style.minWidth = 14.0f;
            }

            OmniNumericFieldStyle.RightAlign(field);
        }

        /// <summary>
        /// 現在の論理位置が「正しく描ける状態か」を1行で返します。問題が無ければ空文字です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 2つの別々の理由を、どちらも利用者の言葉で名指しします。
        /// </para>
        /// <list type="number">
        /// <item><description>
        /// <b>高精度ビューポートが使えない</b> —
        /// <see cref="RadialGlobalRenderSystem.TryGetViewportVeto"/>が拒否している対象を
        /// 名指しします。この状態では安全域の外を正しく描けません。実機では「非Radialマテリアルの
        /// Cube 1個」が原因でしたが、それを突き止めるのにログの実測が必要でした。
        /// 二度と推測させないため、UIが直接名前を出します。
        /// </description></item>
        /// <item><description>
        /// <b>論理位置がfloatで表現できない</b> — 安全域の外にいるという事実そのものです。
        /// 位置は制限しません（そこへ行けること自体は仕様）。ただし対数(Radial) Scene View
        /// 以外では正しく描けないことを明示します。
        /// </description></item>
        /// </list>
        /// </remarks>
        private static string BuildPrecisionWarning(SceneView sceneView) =>
            BuildPrecisionWarning(sceneView, out _, out _);

        /// <summary>
        /// 警告文に加え、利用者が取れる対処（Omni Managerで対数レンダリングへ切り替える、
        /// 原因の物体を選択する）を返します。
        /// </summary>
        /// <param name="offerSwitch">Omni Managerの「対数レンダリング」へ案内すべきときtrue。</param>
        /// <param name="culprit">原因の物体。特定できないときはnull。</param>
        internal static string BuildPrecisionWarning(
            SceneView sceneView, out bool offerSwitch, out UnityEngine.Object culprit)
        {
            offerSwitch = false;
            culprit = null;
            if (sceneView == null || sceneView.camera == null)
            {
                return string.Empty;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            bool wantsViewport =
                state != null && !sceneView.camera.orthographic &&
                state.IsRadialSceneViewActive;

            if (wantsViewport &&
                RadialGlobalRenderSystem.TryGetViewportVeto(
                    out ViewportVetoKind vetoKind, out UnityEngine.Object vetoCulprit))
            {
                // 対処の語はOmni Managerのラジオのラベルと同じ訳を差し込み、画面上で一致させます。
                string logarithmicRendering = OmniL10n.Tr("Logarithmic Rendering");
                switch (vetoKind)
                {
                    case ViewportVetoKind.NoRadialTargets:
                        offerSwitch = true;
                        return OmniL10n.Tr(
                            "⚠ This scene has no objects drawn with logarithmic (Radial) materials, so " +
                            "distant objects cannot be drawn correctly. Switch to \"{0}\" in Omni Manager.",
                            logarithmicRendering);
                    case ViewportVetoKind.StandardMaterial:
                        offerSwitch = true;
                        culprit = vetoCulprit;
                        return OmniL10n.Tr(
                            "⚠ \"{0}\" uses a standard material, so distant objects cannot be drawn " +
                            "correctly. Switch to \"{1}\" in Omni Manager.",
                            vetoCulprit != null ? vetoCulprit.name : "?", logarithmicRendering);
                    default:
                        return OmniL10n.Tr(
                            "⚠ Waiting for the scene to update before the high-precision viewport can be used.");
                }
            }

            if (!Omni.Logical.SceneViewViewportController.IsPositionRepresentable(sceneView))
            {
                return OmniL10n.Tr(
                    "⚠ This position cannot be represented as a float (outside the real-space extent " +
                    "(viewpoint)). It is only rendered correctly in the logarithmic (Radial) Scene View.");
            }

            return string.Empty;
        }

        /// <summary>
        /// 「今何を基準に動いているか読めない」への回答です。ホイール接近の基準
        /// （選択中の対象、または無選択ならpivot）と、RMB+WASDでの飛行速度を1行で示します。
        /// </summary>
        internal static readonly Unity.Profiling.ProfilerMarker NavigationStatusMarker =
            new("Omni.Nav.Status");

        private static string BuildNavigationStatus(SceneView sceneView)
        {
            string status = BuildNavigationStatusCore(sceneView);
            // 何も選んでいないと、飛行は Unity 標準の速度なので、宇宙の大きさでは座標が動かない。理由と対処を足す。
            if (sceneView != null && OmniViewStateRegistry.GetOrCreate(sceneView) is OmniViewState hintState &&
                OmniFreeFlightDriver.TryDescribeSlowFlightHint(sceneView, hintState, out string hint))
            {
                return string.IsNullOrEmpty(status) ? hint : status + "\n" + hint;
            }

            return status;
        }

        private static string BuildNavigationStatusCore(SceneView sceneView)
        {
            using var statusScope = NavigationStatusMarker.Auto();
            if (sceneView == null || sceneView.camera == null)
            {
                return string.Empty;
            }

            if (OmniSceneNavigationGestureRouter.TryGetDiagnostics(
                    sceneView, out string diagnostic))
            {
                return diagnostic;
            }

            if (sceneView.camera.orthographic)
            {
                return OmniL10n.Tr("Navigator: orthographic ready");
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            Omni.Logical.Scalar speed = Omni.Logical.Scalar.Zero;
            if (state != null)
            {
                // 表示だけが目的なので、飛行中（0.1秒）より長い間隔で基準距離を取り直します。
                speed = OmniFreeFlightDriver.ResolveFlightSpeed(sceneView, state, 1.0);
            }
            else if (!Omni.Logical.Scalar.TryFromFloat(10f, out speed))
            {
                return string.Empty;
            }

            string speedText = OmniLengthFormat.FormatOverlay(speed, "m/s");
            if (!Omni.Logical.Scalar.TryFromFloat(
                    sceneView.cameraDistance, out Omni.Logical.Scalar pivotDistance))
            {
                return OmniL10n.Tr("Nav: unavailable ｜ flight speed {0}", speedText);
            }

            bool hasFocus = OmniApproachDriver.TryResolveApproachFocusCached(
                sceneView, Selection.activeObject,
                out Omni.Logical.Position3 focus, out Omni.Logical.Scalar radius);
            if (!hasFocus ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.Position3.TryDifference(focus, eye, out Omni.Logical.Vector3 toFocus) ||
                !Omni.Logical.Vector3.TryLength(toFocus, out Omni.Logical.Scalar focusDistance) ||
                !Omni.Logical.Scalar.TrySubtract(focusDistance, radius, out Omni.Logical.Scalar surfaceDistance))
            {
                return OmniL10n.Tr(
                    "Nav: {0} to pivot ｜ flight speed {1}",
                    OmniLengthFormat.FormatOverlay(pivotDistance), speedText);
            }

            string focusName = Selection.activeObject != null
                ? Selection.activeObject.name
                : "pivot";
            return OmniL10n.Tr(
                "Nav: {0} to {1}'s surface ｜ flight speed {2}",
                OmniLengthFormat.FormatOverlay(surfaceDistance), focusName, speedText);
        }

        /// <summary>
        /// Perspective（Radial）用のコンテンツ一式を構築します。
        /// </summary>
        /// <param name="refresh">
        /// 外部状態の変化を反映してコントロールを再同期する処理。呼び出し側が明示イベントを
        /// dirty化し、対象Scene Viewの次の自然なSceneGUIで一度だけ呼びます。
        /// </param>
        private static VisualElement BuildPerspectiveContent(
            OmniSceneOverlayController controller, OmniViewState state,
            SceneView ownerSceneView, out Action refresh)
        {
            var root = new VisualElement
            {
                name = "omni-perspective-root"
            };
            root.AddToClassList("omni-primary-radial-panel");

            var warpCameraChoices = new List<string>();
            var warpCameraTargets = new List<Camera>();

            var warpCameraButton = new Button
            {
                name = WarpCameraFieldName,
                tooltip = OmniL10n.Tr(
                    "Choose the scene RadialCamera that supplies the compression mode, radius, " +
                    "threshold, logical near/far, and view scale. The selected camera does not need " +
                    "to render a Game View. No camera means standard Scene View rendering."),
                style =
                {
                    unityTextAlign = TextAnchor.MiddleLeft,
                    marginLeft = 3.0f,
                    marginRight = 3.0f,
                },
            };

            var warpCameraRow = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                },
            };
            var warpCameraLabel = new SelectableLabel(OmniL10n.Tr("RadialCamera"))
            {
                style =
                {
                    width = 120.0f,
                    paddingLeft = 3.0f,
                },
            };
            warpCameraButton.style.flexGrow = 1.0f;
            warpCameraRow.Add(warpCameraLabel);
            warpCameraRow.Add(warpCameraButton);
            // 視点の選択肢の並びは OmniViewState.ExploreFromSceneView と次のとおり対応します。
            // 0: 客観（false）= 設定元RadialCameraの位置を圧縮基準に保ち、その圧縮空間をScene Viewから見る。
            // 1: 主観（true） = 設定元RadialCameraの設定をScene Viewへ適用し、Scene View自身を基準に論理空間を見る。
            var viewpointChoices = new List<string>
            {
                OmniL10n.Tr("Objective"),
                OmniL10n.Tr("Subjective"),
            };
            var viewpointField = new DropdownField(
                OmniL10n.Tr("Viewpoint"),
                viewpointChoices,
                state.ExploreFromSceneView ? 1 : 0)
            {
                name = RadialViewpointFieldName,
                tooltip = OmniL10n.Tr(
                    "Objective: keep the selected RadialCamera's position as the compression center " +
                    "and look at the compressed space from this Scene View.\n\n" +
                    "Subjective: apply the selected RadialCamera's settings to this Scene View and " +
                    "look at the logical space from this Scene View itself."),
            };
            var showRadialDriverToggle = new Toggle(OmniL10n.Tr("Source Inspector"))
            {
                name = ShowRadialDriverToggleName,
                tooltip = OmniL10n.Tr(
                    "Opens or closes the reference camera's RadialCamera in a Property Editor " +
                    "window locked to that target. The Hierarchy selection does not change.\n" +
                    "Closing the window by hand also unchecks this automatically."),
            };
            var syncButton = new Toggle(OmniL10n.Tr("Position Sync"))
            {
                name = SyncToggleName,
                value = state.FollowSourceCamera,
                tooltip = OmniL10n.Tr(
                    "While checked, the Scene View's eye position follows the reference camera every " +
                    "frame (also while the camera moves in Play Mode). The orientation is not changed, " +
                    "so you can click the X/Y/Z axes of the view gizmo to see the warp from each " +
                    "direction."),
            };
            var syncRotationButton = new Button(() => controller.RequestRotationSync())
            {
                name = SyncRotationButtonName,
                text = OmniL10n.Tr("Align Rotation"),
                tooltip = OmniL10n.Tr(
                    "Aligns the Scene View's orientation and vertical field of view to the reference " +
                    "camera once, keeping the eye position.\n" +
                    "If the reference camera uses part of a split screen, the aspect ratio differs from " +
                    "the Scene View window, so the horizontal framing will not match exactly " +
                    "(the vertical framing does match). When the reference camera is Orthographic, only " +
                    "the orientation is aligned."),
            };
            // 位置の同期チェックと向きの一回合わせは同じ行に並べます。
            var syncRow = new VisualElement
            {
                name = SyncRowName,
                style = { flexDirection = FlexDirection.Row, alignItems = Align.Center },
            };
            // Toggleは既定の余白と最小高さ(26px)を持ちます。ボタンの既定余白が加わると縦位置が
            // ずれるため、どちらも余白を0にして行の中央へ揃えます。
            syncButton.style.flexGrow = 0.0f;
            syncButton.style.marginTop = 0.0f;
            syncButton.style.marginBottom = 0.0f;
            syncButton.style.alignSelf = Align.Center;
            syncRotationButton.style.marginTop = 0.0f;
            syncRotationButton.style.marginBottom = 0.0f;
            syncRotationButton.style.marginLeft = 8.0f;
            syncRotationButton.style.alignSelf = Align.Center;
            syncRow.style.minHeight = 26.0f;

            // それでも残るずれ(Toggle内部のチェック欄の余白)は、レイアウト確定後にチェック欄の
            // 縦中心へボタンの縦中心を合わせて補正します。差が収まれば再調整は止まります。
            void AlignSyncButtonToCheckmark()
            {
                VisualElement checkmark = syncButton.Q(className: "unity-toggle__checkmark")
                    ?? syncButton.Q(className: "unity-toggle__input");
                if (checkmark == null || syncRotationButton.panel == null ||
                    float.IsNaN(checkmark.worldBound.y) || checkmark.worldBound.height <= 0.0f ||
                    float.IsNaN(syncRotationButton.worldBound.y))
                {
                    return;
                }

                float delta = checkmark.worldBound.center.y - syncRotationButton.worldBound.center.y;
                if (Mathf.Abs(delta) < 0.5f)
                {
                    return;
                }

                float margin = syncRotationButton.resolvedStyle.marginTop + delta;
                syncRotationButton.style.alignSelf = Align.FlexStart;
                syncRotationButton.style.marginTop = Mathf.Max(0.0f, margin);
            }

            syncRotationButton.RegisterCallback<GeometryChangedEvent>(_ => AlignSyncButtonToCheckmark());
            syncButton.RegisterCallback<GeometryChangedEvent>(_ => AlignSyncButtonToCheckmark());
            syncRow.Add(syncButton);
            syncRow.Add(syncRotationButton);

            // ── Standard / Radial 比較表示 ──
            var standardDisplayModeField = new EnumField(OmniL10n.Tr("Before Warp"), state.StandardDisplayMode)
            {
                name = StandardDisplayModeFieldName,
                tooltip = OmniL10n.Tr(
                    "The display mode for the pre-transform position (before any warp is applied).\n" +
                    "None=hidden, Wireframe=wireframe, Shading=shaded proxy mesh.")
            };
            var radialDisplayModeField = new EnumField(OmniL10n.Tr("After Warp"), state.RadialDisplayMode)
            {
                name = RadialDisplayModeFieldName,
                tooltip = OmniL10n.Tr(
                    "The display mode for the post-transform appearance (with the warp actually applied).\n" +
                    "None=hidden, Wireframe=wireframe, Shading=shaded proxy mesh.")
            };
            var fitBothSidesButton = new Button(() => controller.RequestFitBothSides())
            {
                name = FitBothSidesButtonName,
                text = OmniL10n.Tr("Fit Both Sides"),
                tooltip = OmniL10n.Tr(
                    "Moves the Scene View's eye once, keeping its orientation, to a place where both the " +
                    "pre-transform and the post-transform objects are in view. The eye goes straight back " +
                    "from the reference camera, because the post-transform objects shrink toward it as " +
                    "the eye moves away. The selected objects are framed if any, otherwise the nearest ones."),
            };
            fitBothSidesButton.style.marginLeft = 4.0f;
            fitBothSidesButton.style.alignSelf = Align.FlexStart;
            var connectionWireToggle = new Toggle(OmniL10n.Tr("Connect Corresponding Points"))
            {
                name = ConnectionWireToggleName,
                value = state.ConnectionWireEnabled,
                tooltip = OmniL10n.Tr(
                    "When ON, draws connecting lines between corresponding vertices on the Standard " +
                    "and Radial sides.")
            };
            var comparisonUnavailableLabel = new SelectableLabel
            {
                name = ComparisonUnavailableLabelName,
                text = "",
                style =
                {
                    whiteSpace = WhiteSpace.Normal,
                    marginLeft = 4.0f,
                    marginBottom = 2.0f,
                    fontSize = 10.0f,
                    display = DisplayStyle.None,
                },
            };
            // 折り畳まずに展開したまま置きます。標準カメラ（RadialCamera未選択）のときは丸ごと隠します。
            var radialDetails = new VisualElement
            {
                name = RadialDetailsName,
            };

            // RadialCameraが1台も無いSceneは対数では描けず、標準描画で表示します。
            // 上の選択欄だけでは理由と次の手が分からないため、Omni Managerのプロジェクト全体の
            // 対数レンダリングへ案内します（切替そのものはManagerで利用者が選びます）。
            var noRadialSceneGuide = new VisualElement
            {
                name = NoRadialSceneGuideName,
                style = { marginLeft = 3.0f, marginRight = 3.0f, marginBottom = 2.0f },
            };
            var noRadialSceneLabel = new SelectableLabel(OmniL10n.Tr(
                "No RadialCamera in the loaded scenes. The scene is shown with standard rendering."))
            {
                style = { whiteSpace = WhiteSpace.Normal, fontSize = 10.0f },
            };
            noRadialSceneGuide.Add(noRadialSceneLabel);
            noRadialSceneGuide.Add(CreateOpenManagerButton(NoRadialSceneOpenManagerButtonName));
            SetControlVisible(noRadialSceneGuide, false);

            void RebuildWarpCameraChoicesFor(Camera resolved)
            {
                Omni.Logical.WarpCameraSelection.BuildChoices(warpCameraChoices, warpCameraTargets);

                warpCameraButton.text = resolved != null
                    ? resolved.name
                    : Omni.Logical.WarpCameraSelection.NoRadialCameraChoiceLabel;
                warpCameraButton.tooltip = resolved != null
                    ? Omni.Logical.WarpCameraSelection.BuildCameraTooltip(resolved)
                    : OmniL10n.Tr(
                        "Choose the scene RadialCamera that supplies compression settings. " +
                        "No camera means standard Scene View rendering.");
            }

            void ShowWarpCameraMenu()
            {
                Omni.Logical.WarpCameraSelection.BuildChoices(warpCameraChoices, warpCameraTargets);

                int selected = Omni.Logical.WarpCameraSelection.FindSelectedIndex(state, warpCameraTargets);

                var menu = new GenericMenu();
                for (int i = 0; i < warpCameraChoices.Count; i++)
                {
                    Camera target = warpCameraTargets[i];

                    menu.AddItem(
                        new GUIContent(warpCameraChoices[i]),
                        i == selected,
                        () => controller.SetRadialCamera(target));
                }

                menu.DropDown(warpCameraButton.worldBound);
            }

            void UpdateSceneViewRadialVisibility()
            {
                // Overlay生成時に候補が無かった場合は、Scene追加やRadialCamera作成後の
                // 外部状態更新でも初期選択を試します。ユーザーが未選択を含む選択を
                // 一度確定した後はOmniViewState側の完了フラグにより再選択しません。
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state);
                Camera resolvedWarpCamera = Omni.Logical.WarpCameraSelection.Resolve(state);
                RebuildWarpCameraChoicesFor(resolvedWarpCamera);

                RadialCamera driver = OmniInspectorTargets.ResolveActiveRadialDriver(state);
                showRadialDriverToggle.SetEnabled(driver != null);
                showRadialDriverToggle.SetValueWithoutNotify(
                    OmniInspectorTargets.IsPropertyEditorOpen(driver));

                bool cameraAvailable = resolvedWarpCamera != null;
                // 候補は先頭の「未選択」だけ＝RadialCameraが1台も無い。
                SetControlVisible(noRadialSceneGuide, warpCameraTargets.Count <= 1);
                SetControlVisible(radialDetails, cameraAvailable);
                SetControlVisible(standardDisplayModeField,
                    cameraAvailable && !state.ExploreFromSceneView);
                SetControlVisible(radialDisplayModeField,
                    cameraAvailable && !state.ExploreFromSceneView);
                SetControlVisible(connectionWireToggle,
                    cameraAvailable && !state.ExploreFromSceneView);
                SetControlVisible(fitBothSidesButton,
                    cameraAvailable && !state.ExploreFromSceneView);

                // 基準カメラを使う設定なのに、有効な RadialCamera を持つカメラが
                // 1台も見つからないときは、比較表示が実際には描かれない（警告文の通り）。
                // 警告だけ出して操作可能なままだと「効いているのか分からない」ため、
                // 描画に反映されない操作自体をできなくする。
                standardDisplayModeField.SetEnabled(cameraAvailable);
                radialDisplayModeField.SetEnabled(cameraAvailable);
                connectionWireToggle.SetEnabled(cameraAvailable);

                string unavailableText = cameraAvailable && !state.ExploreFromSceneView
                    ? BuildComparisonUnavailableText(state)
                    : string.Empty;
                comparisonUnavailableLabel.text = unavailableText;
                comparisonUnavailableLabel.style.display =
                    !string.IsNullOrEmpty(unavailableText) ? DisplayStyle.Flex : DisplayStyle.None;
            }

            void OnSourceInspectorChanged(UnityEngine.Object target)
            {
                if (target == OmniInspectorTargets.ResolveActiveRadialDriver(state))
                {
                    showRadialDriverToggle.SetValueWithoutNotify(
                        OmniInspectorTargets.IsPropertyEditorOpen(target));
                }
            }

            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                OmniInspectorTargets.PropertyEditorChanged += OnSourceInspectorChanged;
                OnSourceInspectorChanged(OmniInspectorTargets.ResolveActiveRadialDriver(state));
            });
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
                OmniInspectorTargets.PropertyEditorChanged -= OnSourceInspectorChanged);

            root.Add(warpCameraRow);
            root.Add(noRadialSceneGuide);
            // 全行のラベル幅を「最長ラベルの文字幅」へ動的にそろえ、入力部の左端も揃えます。
            // 文字幅が変わる（言語切替など）たびに共通幅を取り直し、残るレイアウト上の
            // 微小なずれ（余白・枠）は、視点ドロップダウンとの左端の差だけラベル幅へ足し引きします。
            VisualElement viewpointInput = viewpointField.Q(className: "unity-base-field__input");
            var alignRows = new List<(VisualElement input, VisualElement label, string text)>
            {
                (viewpointInput, viewpointField.labelElement, viewpointField.label),
                (showRadialDriverToggle.Q(className: "unity-toggle__checkmark") ?? showRadialDriverToggle.Q(className: "unity-toggle__input"), showRadialDriverToggle.labelElement, showRadialDriverToggle.label),
                (syncButton.Q(className: "unity-toggle__checkmark") ?? syncButton.Q(className: "unity-toggle__input"), syncButton.labelElement, syncButton.label),
                (connectionWireToggle.Q(className: "unity-toggle__checkmark") ?? connectionWireToggle.Q(className: "unity-toggle__input"), connectionWireToggle.labelElement, connectionWireToggle.label),
                (standardDisplayModeField.Q(className: "unity-base-field__input"), standardDisplayModeField.labelElement, standardDisplayModeField.label),
                (radialDisplayModeField.Q(className: "unity-base-field__input"), radialDisplayModeField.labelElement, radialDisplayModeField.label),
                (warpCameraButton, warpCameraLabel, OmniL10n.Tr("RadialCamera")),
            };
            float appliedLabelWidth = -1.0f;
            const float LabelPadding = 12.0f;

            void AlignInputsToViewpoint()
            {
                if (viewpointInput == null || viewpointInput.panel == null)
                {
                    return;
                }

                // RMB回転基準は別Rootにあるため、同じPanelから探して同じ表へ加えます。
                var rows = new List<(VisualElement input, VisualElement label, string text)>(alignRows);
                VisualElement lookInput = null;
                if (viewpointInput.panel.visualTree.Q(OmniSettingsOverlay.LookRotationBasisFieldName)
                    is BaseField<string> look)
                {
                    lookInput = look.Q(className: "unity-base-field__input");
                    rows.Add((lookInput, look.labelElement, look.label));
                }

                // 共通幅 = 最長テキスト幅 + 余白。Overlay自体はmaxWidthの範囲で広がります。
                float commonWidth = 0.0f;
                foreach ((VisualElement _, VisualElement label, string text) in rows)
                {
                    commonWidth = Mathf.Max(commonWidth, viewpointField.labelElement.MeasureTextSize(
                        text ?? string.Empty, 0.0f, VisualElement.MeasureMode.Undefined,
                        0.0f, VisualElement.MeasureMode.Undefined).x);
                }

                commonWidth = Mathf.Ceil(commonWidth) + LabelPadding;
                if (!Mathf.Approximately(commonWidth, appliedLabelWidth))
                {
                    appliedLabelWidth = commonWidth;
                    foreach ((VisualElement _, VisualElement label, string _) in rows)
                    {
                        label.style.width = commonWidth;
                        label.style.minWidth = commonWidth;
                        label.style.flexShrink = 0.0f;
                    }

                    // 幅を取り直した直後は再レイアウト後の差分で微調整します。
                    return;
                }

                // 揃える基準は、いま表示されている最初の入力部です（視点 → RMB回転基準 → RadialCamera）。
                // 標準カメラのときは「視点」欄ごと隠れていて、その入力部は幅0・位置は未計算か古いままなので、
                // それを基準にすると表示中の行のラベル幅が0へ潰れる（RMB回転基準・RadialCameraのラベルが消える不具合）。
                if (!TryResolveAlignmentTargetX(
                        new[] { viewpointInput, lookInput, warpCameraButton }, out float targetX))
                {
                    return;
                }

                foreach ((VisualElement input, VisualElement label, string _) in rows)
                {
                    if (input == null || label == null || input.resolvedStyle.display == DisplayStyle.None ||
                        float.IsNaN(input.worldBound.x) || input.worldBound.width <= 0.0f)
                    {
                        continue;
                    }

                    float delta = targetX - input.worldBound.x;
                    if (Mathf.Abs(delta) < 0.5f)
                    {
                        continue;
                    }

                    float width = Mathf.Max(0.0f, label.resolvedStyle.width + delta);
                    label.style.width = width;
                    label.style.minWidth = width;
                    label.style.flexShrink = 0.0f;
                }
            }

            viewpointField.RegisterCallback<GeometryChangedEvent>(_ => AlignInputsToViewpoint());
            foreach ((VisualElement input, VisualElement _, string _) in alignRows)
            {
                input?.RegisterCallback<GeometryChangedEvent>(_ => AlignInputsToViewpoint());
            }
            radialDetails.Add(viewpointField);
            radialDetails.Add(showRadialDriverToggle);
            radialDetails.Add(syncRow);
            radialDetails.Add(standardDisplayModeField);
            radialDetails.Add(radialDisplayModeField);
            radialDetails.Add(connectionWireToggle);
            radialDetails.Add(fitBothSidesButton);
            radialDetails.Add(comparisonUnavailableLabel);
            root.Add(radialDetails);

            bool isRefreshing = false;

            void RefreshControls()
            {
                isRefreshing = true;

                try
                {
                    UpdateSceneViewRadialVisibility();
                    viewpointField.SetValueWithoutNotify(
                        viewpointChoices[state.ExploreFromSceneView ? 1 : 0]);
                    standardDisplayModeField.SetValueWithoutNotify(state.StandardDisplayMode);
                    radialDisplayModeField.SetValueWithoutNotify(state.RadialDisplayMode);
                    connectionWireToggle.SetValueWithoutNotify(state.ConnectionWireEnabled);
                    syncButton.SetValueWithoutNotify(state.FollowSourceCamera);
                }
                finally
                {
                    isRefreshing = false;
                }
            }

            warpCameraButton.clicked += ShowWarpCameraMenu;
            viewpointField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetExploreFromSceneView(
                        viewpointChoices.IndexOf(change.newValue) == 1);
                }
            });
            showRadialDriverToggle.RegisterValueChangedCallback(change =>
            {
                RadialCamera driver = OmniInspectorTargets.ResolveActiveRadialDriver(state);
                OmniInspectorTargets.SetPropertyEditorOpen(driver, change.newValue);
                showRadialDriverToggle.SetValueWithoutNotify(
                    OmniInspectorTargets.IsPropertyEditorOpen(driver));
            });
            syncButton.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetFollowSourceCamera(change.newValue);
                }
            });
            standardDisplayModeField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetStandardDisplayMode((OmniMeshDisplayMode)change.newValue);
                }
            });
            radialDisplayModeField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetRadialDisplayMode((OmniMeshDisplayMode)change.newValue);
                }
            });
            connectionWireToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetConnectionWireEnabled(change.newValue);
                }
            });

            refresh = RefreshControls;
            return root;
        }

        /// <summary>
        /// Orthographic用のコンテンツ一式を構築します。「対数グリッド」トグルのみです。
        /// パラメータ編集UIは持たず、恒等領域（画面中央50%）・圧縮率はカメラの
        /// <c>orthographicSize</c>/<c>aspect</c>から自動導出されます
        /// （<c>Omni.Editor.SceneViewOrtho.OrthoWarpCameraSelection</c>）。
        /// </summary>
        private static VisualElement BuildOrthographicContent(
            OmniSceneOverlayController controller, OmniViewState state)
        {
            var root = new VisualElement
            {
                name = "omni-orthographic-root"
            };

            var logGridToggle = new Toggle(OmniL10n.Tr("Logarithmic Grid"))
            {
                name = OrthoLogGridToggleName,
                value = state.OrthoLogGridEnabled,
                tooltip = OmniL10n.Tr(
                    "Displays a grid where the center 50% of the screen is an undistorted rectangle " +
                    "and the outside is logarithmically compressed. While ON, every object in the " +
                    "scene is also warped with the same projection.")
            };
            logGridToggle.RegisterValueChangedCallback(change =>
                controller.SetOrthoLogGridEnabled(change.newValue));

            var dataTypeField = new EnumField(OmniL10n.Tr("Data Type"), state.OrthoLogGridDataType)
            {
                name = OrthoLogGridDataTypeFieldName,
                tooltip = OmniL10n.Tr(
                    "The minimum/maximum value of the data type the screen edge corresponds to.\n" +
                    "float = float.MaxValue, Logic = the maximum value of Omni.Logical.Scalar.")
            };
            dataTypeField.RegisterValueChangedCallback(change =>
                controller.SetOrthoLogGridDataType((OrthoLogGridDataType)change.newValue));

            root.Add(logGridToggle);
            root.Add(dataTypeField);

            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                logGridToggle.SetValueWithoutNotify(state.OrthoLogGridEnabled);
                dataTypeField.SetValueWithoutNotify(state.OrthoLogGridDataType);
            });

            return root;
        }

        /// <summary>
        /// Standard/Radial比較表示（Wireframe/Shading/Connection Wire）が現在描画されない場合に、
        /// その理由を短い文で返します。描画できる状態、またはすべて None で未使用なら空文字です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 判定は比較表示レンダラーの早期returnと同じ条件に揃えています。
        /// <b>Hierarchyの選択は条件に含めません</b> — Wireframe/Shading/Connection Wireの
        /// いずれも、選択と無関係にGPUがワープしている全対象を描くためです。選択は
        /// 「選択中の輪郭を光らせる」表示にのみ使います。
        /// </para>
        /// <para>
        /// 件数を「0件」と断定するのは
        /// <see cref="Omni.Logical.LinearReferenceMeshRenderer.StatsValid"/> が真のときだけです。
        /// 集計はレンダラーの走査の中でしか代入されないため、早期returnの直後は
        /// 前回の値が残っており、混ぜると「対象が見つかりません」と嘘をつきます。
        /// </para>
        /// </remarks>
        internal static string BuildComparisonUnavailableText(OmniViewState state)
        {
            if (state == null)
            {
                return string.Empty;
            }

            bool standardActive = state.StandardDisplayMode != OmniMeshDisplayMode.None;
            bool radialActive = state.RadialDisplayMode != OmniMeshDisplayMode.None;
            if (!standardActive && !radialActive && !state.ConnectionWireEnabled)
            {
                return string.Empty;
            }

            if (Omni.Logical.WarpCameraSelection.Resolve(state) == null)
            {
                return OmniL10n.Tr(
                    "⚠ Comparison display is not rendered because no reference camera with a valid " +
                    "RadialCamera was found.");
            }

            if (!Omni.Logical.LinearReferenceMeshRenderer.HasEffectiveComparisonTargets())
            {
                return OmniL10n.Tr(
                    "⚠ This scene has no targets with a Radial material. Apply a radial material in " +
                    "Omni Manager.");
            }

            if (Omni.Logical.LinearReferenceMeshRenderer.StatsValid &&
                Omni.Logical.LinearReferenceMeshRenderer.CandidateCount == 0)
            {
                return OmniL10n.Tr("No comparison targets are on screen (all are outside the view frustum).");
            }

            if (Omni.Logical.LinearReferenceMeshRenderer.StatsValid &&
                Omni.Logical.LinearReferenceMeshRenderer.SkippedCount > 0)
            {
                return OmniL10n.Tr(
                    "{0} items are not rendered due to the load limit (drawn nearest-first).",
                    Omni.Logical.LinearReferenceMeshRenderer.SkippedCount);
            }

            return string.Empty;
        }

        /// <summary>
        /// Omni Managerを開き、「プロジェクト全体」と「対数レンダリング」を枠で示すボタンを作ります。
        /// 切替は実行せず、選ぶのは利用者です。
        /// </summary>
        private static Button CreateOpenManagerButton(string name)
        {
            return new Button(() => OmniManagerOverlayBridge.OpenGuide(
                OmniManagerOverlayBridge.GuideProjectLogarithmicRendering))
            {
                name = name,
                text = OmniL10n.Tr("Switch Project to Logarithmic Rendering (Omni Manager)"),
                tooltip = OmniL10n.Tr(
                    "Opens Omni Manager and marks the Project-wide scope and Logarithmic Rendering. " +
                    "Nothing is switched until you choose it there."),
            };
        }

        private static void SetControlVisible(VisualElement element, bool visible)
        {
            if (element == null)
            {
                return;
            }

            element.SetEnabled(visible);
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

    }

    /// <summary>
    /// Scene View の Omni Navigator と Omni Manager ウィンドウの表示状態を仲介します。
    /// アセンブリ循環を避けるため、Manager はウィンドウを登録し、Navigator はこの橋渡しを呼び出します。
    /// </summary>
    public static class OmniManagerOverlayBridge
    {
        private static readonly HashSet<EditorWindow> s_Windows = new HashSet<EditorWindow>();
        private static Action s_ManagerOpenHandler;

        /// <summary>Manager の表示状態が変化したときに通知します。</summary>
        public static event Action<bool> VisibilityChanged;

        /// <summary>登録済みのManager起動処理をテストから確認します。</summary>
        internal static Action ManagerOpenHandlerForTests => s_ManagerOpenHandler;

        internal static event Action OpenHandlerAvailabilityChanged;
        internal static bool IsOpenHandlerRegistered => s_ManagerOpenHandler != null;

        /// <summary>
        /// Omni Manager が少なくとも1つ表示されているかを返します。
        /// </summary>
        public static bool IsVisible
        {
            get
            {
                RemoveDestroyedWindows();
                return s_Windows.Count > 0;
            }
        }

        /// <summary>
        /// 別アセンブリにあるOmni Managerの起動処理を登録します。
        /// </summary>
        /// <param name="openHandler">Omni Managerウィンドウを表示する処理。nullは許可しません。</param>
        internal static void RegisterOpenHandler(Action openHandler)
        {
            if (openHandler == null)
            {
                throw new ArgumentNullException(nameof(openHandler));
            }

            SetOpenHandler(openHandler);
        }

        /// <summary>
        /// 起動処理が未登録の初期化中表示を、Editorテストから再現するための内部入口です。
        /// </summary>
        internal static void SetOpenHandlerForTests(Action openHandler)
        {
            SetOpenHandler(openHandler);
        }

        /// <summary>案内で示す、Omni Managerの「対数レンダリング」ラジオの識別子です。</summary>
        public const string GuideLogarithmicRendering = "logarithmic-rendering";

        /// <summary>
        /// 案内で示す、「プロジェクト全体」の対象範囲と「対数レンダリング」のラジオの識別子です。
        /// 案内を受けたManagerは対象範囲をプロジェクト全体にして、両方を枠で示します。
        /// </summary>
        public const string GuideProjectLogarithmicRendering = "project-logarithmic-rendering";

        private static Action<string> s_GuideHandler;

        /// <summary>
        /// Omni Managerを開いて操作する場所を枠で示す処理を登録します（Managerアセンブリから呼びます）。
        /// </summary>
        public static void RegisterGuideHandler(Action<string> guideHandler)
        {
            s_GuideHandler = guideHandler ?? throw new ArgumentNullException(nameof(guideHandler));
        }

        /// <summary>登録済みの案内処理を差し替えます（テスト用）。戻り値は差し替え前の処理です。</summary>
        internal static Action<string> SetGuideHandlerForTests(Action<string> guideHandler)
        {
            Action<string> previous = s_GuideHandler;
            s_GuideHandler = guideHandler;
            return previous;
        }

        /// <summary>
        /// Omni Managerを開き、<paramref name="target"/>の操作を点滅枠と「ここを選択」で示します。
        /// 案内処理が未登録ならManagerを開くだけにします。
        /// </summary>
        public static void OpenGuide(string target)
        {
            if (s_GuideHandler != null)
            {
                s_GuideHandler(target);
                return;
            }

            SetVisible(true);
        }

        /// <summary>
        /// Omni Manager ウィンドウを表示状態の追跡対象へ登録します。
        /// Omni Manager の OnEnable から呼び出します。
        /// </summary>
        /// <param name="window">登録する Omni Manager の EditorWindow。null は無視します。</param>
        public static void Register(EditorWindow window)
        {
            if (window == null)
            {
                return;
            }

            bool wasVisible = IsVisible;
            s_Windows.Add(window);
            NotifyIfChanged(wasVisible);
        }

        /// <summary>
        /// Omni Manager ウィンドウを表示状態の追跡対象から解除します。
        /// Omni Manager の OnDisable から呼び出します。
        /// </summary>
        /// <param name="window">解除する Omni Manager の EditorWindow。null は無視します。</param>
        public static void Unregister(EditorWindow window)
        {
            if (window == null)
            {
                return;
            }

            bool wasVisible = IsVisible;
            s_Windows.Remove(window);
            NotifyIfChanged(wasVisible);
        }

        /// <summary>
        /// Navigator の Manager トグルから表示・非表示を切り替えます。
        /// 表示時はManagerアセンブリが登録した処理を実行し、非表示時は追跡中の窓を閉じます。
        /// </summary>
        /// <param name="visible">表示する場合は true、閉じる場合は false。</param>
        public static void SetVisible(bool visible)
        {
            if (visible)
            {
                if (IsVisible)
                {
                    return;
                }

                Action openHandler = s_ManagerOpenHandler;
                if (openHandler == null)
                {
                    UnityEngine.Debug.LogError(
                        "Omni Managerの起動処理が登録されていません。");
                    return;
                }

                openHandler();
                return;
            }

            RemoveDestroyedWindows();
            var windows = new List<EditorWindow>(s_Windows);
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] != null)
                {
                    windows[i].Close();
                }
            }
        }

        private static void RemoveDestroyedWindows()
        {
            s_Windows.RemoveWhere(window => window == null);
        }

        private static void SetOpenHandler(Action openHandler)
        {
            bool wasRegistered = s_ManagerOpenHandler != null;
            s_ManagerOpenHandler = openHandler;
            if (wasRegistered != (s_ManagerOpenHandler != null))
            {
                OpenHandlerAvailabilityChanged?.Invoke();
            }
        }

        private static void NotifyIfChanged(bool wasVisible)
        {
            bool isVisible = IsVisible;
            if (wasVisible != isVisible)
            {
                VisibilityChanged?.Invoke(isVisible);
            }
        }
    }
}
