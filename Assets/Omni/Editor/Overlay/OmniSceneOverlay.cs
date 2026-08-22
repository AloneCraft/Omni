using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using Unity.Mathematics;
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
    /// <see cref="LogicalLinearReferenceMeshRenderer"/> にあります。ここはその表示モードを
    /// 切り替えるUIだけを持ちます。
    /// </para>
    /// <para>
    /// Float Origin と System B（CPU精度パス）は、このプロジェクトに移植されていない
    /// ランタイム機構（ScaleFloatOrigin, ScaleCamera, ScaleTransform等）に依存するため
    /// 省いています。
    /// </para>
    /// </summary>
    [UnityEditor.Overlays.OverlayAttribute(
        typeof(SceneView),
        "Omni.SceneOverlay",
        "Omni",
        true)]
    public sealed class OmniSceneOverlay : UnityEditor.Overlays.Overlay
    {
        internal const string WarpCameraFieldName = "omni-warp-camera";
        internal const string RadialStatusLabelName = "omni-radial-status";
        internal const string ShowRadialDriverToggleName = "omni-show-radial-driver";
        internal const string SyncToggleName = "omni-sync";
        internal const string StandardDisplayModeFieldName = "omni-standard-display-mode";
        internal const string RadialDisplayModeFieldName = "omni-radial-display-mode";
        internal const string ConnectionWireToggleName = "omni-connection-wire";
        internal const string ComparisonUnavailableLabelName = "omni-comparison-unavailable";
        internal const string OrthoLogGridToggleName = "omni-ortho-log-grid";
        internal const string OrthoLogGridDataTypeFieldName = "omni-ortho-log-grid-data-type";
        internal const string LogicalCoordinateXFieldName = "omni-coordinate-logical-x";
        internal const string LogicalCoordinateYFieldName = "omni-coordinate-logical-y";
        internal const string LogicalCoordinateZFieldName = "omni-coordinate-logical-z";
        internal const string RotationXFieldName = "omni-coordinate-rotation-x";
        internal const string RotationYFieldName = "omni-coordinate-rotation-y";
        internal const string RotationZFieldName = "omni-coordinate-rotation-z";
        internal const string GridFollowsCameraToggleName = "omni-grid-follows-camera";
        internal const string GridScaleFieldName = "omni-grid-scale";
        internal const string GridXAxisColorFieldName = "omni-grid-x-axis-color";
        internal const string GridYAxisColorFieldName = "omni-grid-y-axis-color";
        internal const string GridZAxisColorFieldName = "omni-grid-z-axis-color";
        internal const string GridXAxisStrengthFieldName = "omni-grid-x-axis-strength";
        internal const string GridYAxisStrengthFieldName = "omni-grid-y-axis-strength";
        internal const string GridZAxisStrengthFieldName = "omni-grid-z-axis-strength";
        internal const string GridShowPlaneXZToggleName = "omni-grid-show-plane-xz";
        internal const string GridShowPlaneXYToggleName = "omni-grid-show-plane-xy";
        internal const string GridShowPlaneYZToggleName = "omni-grid-show-plane-yz";
        internal const string PrecisionWarningLabelName = "omni-precision-warning";
        internal const string NavigationStatusLabelName = "omni-navigation-status";

        /// <summary>
        /// ツールバーの "SS" を押した時点で中身を出します（collapsed のピル化を防ぎます）。
        /// </summary>
        public override void OnCreated()
        {
            base.OnCreated();
            collapsed = false;
            displayedChanged += OnDisplayedChanged;
        }

        /// <inheritdoc />
        public override void OnWillBeDestroyed()
        {
            displayedChanged -= OnDisplayedChanged;
            base.OnWillBeDestroyed();
        }

        private void OnDisplayedChanged(bool isDisplayed)
        {
            if (isDisplayed)
            {
                collapsed = false;
            }
        }

        /// <inheritdoc />
        public override VisualElement CreatePanelContent()
        {
            if (containerWindow is not SceneView sceneView)
            {
                return new Label("Omni: Scene View is unavailable.");
            }

            return CreateContent(sceneView, () => sceneView.Repaint());
        }

        internal static VisualElement CreateContent(UnityEngine.Object owner, Action repaint)
        {
            var controller = new OmniSceneOverlayController(owner, repaint);
            OmniViewState state = controller.State;
            var ownerSceneView = owner as SceneView;

            var root = new VisualElement
            {
                name = "omni-overlay-root"
            };
            root.style.minWidth = 240.0f;
            root.style.paddingTop = 4.0f;
            root.style.paddingRight = 4.0f;
            root.style.paddingBottom = 4.0f;
            root.style.paddingLeft = 4.0f;

            if (ownerSceneView != null)
            {
                root.Add(BuildCoordinateContent(ownerSceneView));
            }

            VisualElement perspectiveRoot = BuildPerspectiveContent(
                controller, state, ownerSceneView, out Action refreshPerspective);
            VisualElement orthographicRoot = BuildOrthographicContent(controller, state);

            root.Add(perspectiveRoot);
            root.Add(orthographicRoot);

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
            }

            RefreshProjectionVisibility();
            refreshPerspective();

            // 投影方式（Perspective/Orthographic）の切り替えはControllerのChangedを経由しない
            // 外部要因（Scene ViewツールバーのPersp/Isoボタン等）なので、他の外部状態ポーリングと
            // 同じ定期実行で拾う。
            IVisualElementScheduledItem projectionSyncTick = root.schedule.Execute(() =>
            {
                RefreshProjectionVisibility();
            }).Every(250);

            root.RegisterCallback<DetachFromPanelEvent>(_ => projectionSyncTick.Pause());
            root.RegisterCallback<AttachToPanelEvent>(_ => projectionSyncTick.Resume());

            return root;
        }

        /// <summary>
        /// Omni Logicalの代わりに、現在のScene ViewカメラのUnity・Origin・Logical座標と
        /// 角度を表示します。位置・角度ともX/Y/Z個別のフィールドで直接編集できます。
        /// </summary>
        private static VisualElement BuildCoordinateContent(SceneView sceneView)
        {
            var root = new VisualElement
            {
                name = "omni-coordinate-content",
            };
            root.style.marginBottom = 4.0f;

            var unityLabel = new Label { name = "omni-coordinate-unity" };
            var originLabel = new Label { name = "omni-coordinate-origin" };
            var precisionLabel = new Label { name = PrecisionWarningLabelName };
            precisionLabel.style.whiteSpace = WhiteSpace.Normal;
            precisionLabel.style.color = new Color(1.0f, 0.72f, 0.25f);

            var navigationLabel = new Label { name = NavigationStatusLabelName };
            navigationLabel.style.whiteSpace = WhiteSpace.Normal;

            var positionX = new DoubleField("X") { name = LogicalCoordinateXFieldName };
            var positionY = new DoubleField("Y") { name = LogicalCoordinateYFieldName };
            var positionZ = new DoubleField("Z") { name = LogicalCoordinateZFieldName };
            DoubleField[] positionFields = { positionX, positionY, positionZ };
            string positionTooltip = "Scene ViewカメラのLogical座標です。\n" +
                "値を入力してEnterを押すと、その位置へカメラを移動します。";
            foreach (DoubleField field in positionFields)
            {
                field.isDelayed = true;
                field.tooltip = positionTooltip;
                SetCompactRightAligned(field);
            }

            var rotationX = new FloatField("X") { name = RotationXFieldName };
            var rotationY = new FloatField("Y") { name = RotationYFieldName };
            var rotationZ = new FloatField("Z") { name = RotationZFieldName };
            FloatField[] rotationFields = { rotationX, rotationY, rotationZ };
            string rotationTooltip = "Scene Viewカメラの向き（オイラー角、度）です。\n" +
                "値を入力してEnterを押すと、位置を保ったまま向きを変えます。";
            foreach (FloatField field in rotationFields)
            {
                field.isDelayed = true;
                field.tooltip = rotationTooltip;
                SetCompactRightAligned(field);
            }

            var positionRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            positionRow.Add(new Label("位置") { style = { minWidth = 30.0f } });
            positionRow.Add(positionX);
            positionRow.Add(positionY);
            positionRow.Add(positionZ);

            var rotationRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            rotationRow.Add(new Label("角度") { style = { minWidth = 30.0f } });
            rotationRow.Add(rotationX);
            rotationRow.Add(rotationY);
            rotationRow.Add(rotationZ);

            var logicalHeaderLabel = new Label("Logical:");
            var logicalGroup = new VisualElement();
            logicalGroup.style.marginLeft = 8.0f;
            logicalGroup.Add(positionRow);
            logicalGroup.Add(rotationRow);

            root.Add(unityLabel);
            root.Add(originLabel);
            root.Add(precisionLabel);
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

            void Refresh()
            {
                if (sceneView == null || sceneView.camera == null)
                {
                    return;
                }

                Vector3 unity = sceneView.camera.transform.position;
                double3 origin = LogicalFloatOrigin.Origin;

                // 論理位置は必ず正本（ViewportState.LogicalPivot）から出します。
                // 以前はここで物理カメラのTransformを読んでいましたが、論理位置が安全域の外へ
                // 出ると物理ピボットは原点へピン留めされるため、正本が遥か彼方にあっても
                // 「もっともらしい小さな値」が表示され、利用者が迷子になったことに気付けませんでした
                // （実機で論理2.3e29mに対し物理(1067,334,-586)が表示されていた）。
                double3 logical;
                if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 logicalCamera))
                {
                    logical = new double3(
                        logicalCamera.Value.X.ToDouble(),
                        logicalCamera.Value.Y.ToDouble(),
                        logicalCamera.Value.Z.ToDouble());
                }
                else
                {
                    logical = LogicalFloatOrigin.UnityToLogical(
                        new double3(unity.x, unity.y, unity.z));
                }

                // 安全域外でピン留めされている間、Unity座標は原点近傍の値になり、
                // すぐ下のLogical座標（正本）とかけ離れて見える。これは表示バグではなく
                // 設計どおりの状態（実位置は正本のLogicalが保持し、標準の描画は正しく行えない）
                // だが、注記なしでは矛盾に見えるため、Unity座標の行へ直接明示する。
                bool pinned = !SceneViewLogicalViewportController.IsLogicalPositionRepresentable(sceneView);
                string pinnedNote = pinned ? "  ⚠ ピン留め中（実位置はLogicalを参照）" : string.Empty;
                unityLabel.text = $"Unity: ({unity.x:F2}, {unity.y:F2}, {unity.z:F2}){pinnedNote}";
                originLabel.text = $"Origin: ({origin.x:F2}, {origin.y:F2}, {origin.z:F2})";
                precisionLabel.text = BuildPrecisionWarning(sceneView);
                navigationLabel.text = BuildNavigationStatus(sceneView);

                if (focusedFields.Count == 0)
                {
                    positionX.SetValueWithoutNotify(logical.x);
                    positionY.SetValueWithoutNotify(logical.y);
                    positionZ.SetValueWithoutNotify(logical.z);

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
            EventCallback<ChangeEvent<double>> onPositionChanged = _ =>
            {
                var target = new double3(positionX.value, positionY.value, positionZ.value);
                bool moved = SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, target, sceneView.rotation);
                if (!moved)
                {
                    precisionLabel.text =
                        "⚠ 位置を移動できませんでした（非有限な値、または論理座標の表現範囲を" +
                        "超えています）。";
                    Debug.LogWarning(
                        $"[Omni] TryMoveLogicalCamera に失敗しました。" +
                        $"target=({target.x:G6}, {target.y:G6}, {target.z:G6})");
                }

                EditorApplication.delayCall += Refresh;
            };
            positionX.RegisterValueChangedCallback(onPositionChanged);
            positionY.RegisterValueChangedCallback(onPositionChanged);
            positionZ.RegisterValueChangedCallback(onPositionChanged);

            EventCallback<ChangeEvent<float>> onRotationChanged = _ =>
            {
                var euler = new Vector3(rotationX.value, rotationY.value, rotationZ.value);
                bool moved = false;
                if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 currentPosition))
                {
                    var currentLogical = new double3(
                        currentPosition.Value.X.ToDouble(),
                        currentPosition.Value.Y.ToDouble(),
                        currentPosition.Value.Z.ToDouble());
                    moved = SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        sceneView, currentLogical, Quaternion.Euler(euler));
                }

                if (!moved)
                {
                    precisionLabel.text =
                        "⚠ 向きを変更できませんでした（非有限な値、または論理座標の表現範囲を" +
                        "超えています）。";
                    Debug.LogWarning($"[Omni] 回転変更でTryMoveLogicalCameraに失敗しました。euler={euler}");
                }

                EditorApplication.delayCall += Refresh;
            };
            rotationX.RegisterValueChangedCallback(onRotationChanged);
            rotationY.RegisterValueChangedCallback(onRotationChanged);
            rotationZ.RegisterValueChangedCallback(onRotationChanged);

            Refresh();
            IVisualElementScheduledItem tick = root.schedule.Execute(Refresh).Every(250);
            root.RegisterCallback<DetachFromPanelEvent>(_ => tick.Pause());
            root.RegisterCallback<AttachToPanelEvent>(_ => tick.Resume());
            return root;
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
            field.style.width = 70.0f;

            // 既定のUSSでは unity-base-field__label に約120px前後の最小幅がある。
            // "X"/"Y"/"Z"の1文字ラベルにこの既定値が乗ると、フィールド全体70pxの
            // ほとんどをラベルが占有し、入力欄が実質幅ゼロまで潰れて見えなくなる
            // （実機で確認済みの不具合）。ラベル側の最小幅を明示的に縮める。
            VisualElement label = field.Q(className: "unity-base-field__label");
            if (label != null)
            {
                label.style.minWidth = 14.0f;
            }

            VisualElement input = field.Q(className: "unity-base-text-field__input");
            if (input != null)
            {
                input.style.unityTextAlign = TextAnchor.MiddleRight;
            }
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
        /// <see cref="RadialGlobalRenderSystem.TryGetLogicalViewportVeto"/>が拒否している対象を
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
        private static string BuildPrecisionWarning(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return string.Empty;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            bool wantsLogicalViewport =
                state != null && !sceneView.camera.orthographic &&
                (state.ComparisonMode || state.SceneViewMode == SceneViewWarpMode.Radial);

            if (wantsLogicalViewport &&
                RadialGlobalRenderSystem.TryGetLogicalViewportVeto(out string veto))
            {
                return $"⚠ 高精度ビューポートが無効です（{veto}）。安全域の外は正しく描けません。";
            }

            if (!SceneViewLogicalViewportController.IsLogicalPositionRepresentable(sceneView))
            {
                return "⚠ この位置はfloatで表現できません（安全域の外）。" +
                    "対数(Radial) Scene Viewでのみ正しく表示されます。";
            }

            return string.Empty;
        }

        /// <summary>
        /// 「今何を基準に動いているか読めない」への回答です。ホイール接近の基準
        /// （選択中の対象、または無選択ならpivot）と、RMB+WASDでの飛行速度を1行で示します。
        /// </summary>
        private static string BuildNavigationStatus(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null || sceneView.camera.orthographic)
            {
                return string.Empty;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            double speed = settings.FlightSpeedBase;
            if (state != null)
            {
                speed *= OmniNavigationMath.ResolveSpeedMultiplier(
                    state.FlightSpeedStep, settings.FlightSpeedStepRatio);
            }

            string speedText = OmniLengthFormat.Format(speed, false) + "/s";

            bool hasFocus = OmniApproachDriver.TryResolveApproachFocus(
                Selection.activeGameObject, out LogicalPosition3 focus, out double radius);
            if (!hasFocus ||
                !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 eye) ||
                !LogicalPosition3.TryDifference(focus, eye, out LogicalVector3 toFocus))
            {
                return $"Nav: pivotまで {OmniLengthFormat.Format(sceneView.cameraDistance, false)} ｜ " +
                    $"飛行速度 {speedText}";
            }

            double x = toFocus.X.ToDouble();
            double y = toFocus.Y.ToDouble();
            double z = toFocus.Z.ToDouble();
            double surfaceDistance = Math.Sqrt(x * x + y * y + z * z) - radius;
            string focusName = "pivot";
            if (Selection.activeGameObject != null)
            {
                focusName = Selection.activeGameObject.name;
            }

            return $"Nav: {focusName} 表面まで {OmniLengthFormat.Format(surfaceDistance, false)} ｜ " +
                $"飛行速度 {speedText}";
        }

        /// <summary>
        /// 対数(Radial)から標準(Unity)へ切り替える瞬間、現在位置が標準モードの安全域
        /// （<see cref="OmniEditorSpatialBoundary.FloatLimit"/>、既定10,000m）を超えていれば
        /// 1回だけ確認し、希望すれば論理原点へ戻します。
        /// </summary>
        /// <remarks>
        /// 常時監視してダイアログを出す設計にはしません。<c>duringSceneGui</c>中に
        /// <see cref="EditorUtility.DisplayDialog"/>を呼ぶと毎フレーム発火してEditorが
        /// 操作不能になります。モード切替という明確なユーザー操作の瞬間だけに限定することで、
        /// 1回だけ確実に出せます。
        /// </remarks>
        private static void ConfirmSwitchToStandardMode(SceneView sceneView)
        {
            if (sceneView == null ||
                !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 logicalCamera))
            {
                return;
            }

            double3 logical = new double3(
                logicalCamera.Value.X.ToDouble(),
                logicalCamera.Value.Y.ToDouble(),
                logicalCamera.Value.Z.ToDouble());
            if (!math.all(math.isfinite(logical)) ||
                math.cmax(math.abs(logical)) <= OmniEditorSpatialBoundary.FloatLimit)
            {
                return;
            }

            bool returnToOrigin = EditorUtility.DisplayDialog(
                "標準(Unity) Scene Viewへ切り替え",
                "現在の論理位置は標準モードの安全域（±" +
                $"{OmniEditorSpatialBoundary.FloatLimit:G4}m）を超えています。\n" +
                "このまま切り替えると、物理ピボットが原点へ固定されます。\n\n" +
                "論理原点(0, 0, 0)へ戻りますか？",
                "論理原点へ戻る",
                "このまま切り替える");

            if (returnToOrigin)
            {
                SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, double3.zero, sceneView.rotation);
            }
        }

        /// <summary>
        /// Perspective（Radial）用のコンテンツ一式を構築します。
        /// </summary>
        /// <param name="refresh">
        /// 外部状態の変化を反映してコントロールを再同期する処理。呼び出し側の定期ポーリングから
        /// 呼ばれます。
        /// </param>
        private static VisualElement BuildPerspectiveContent(
            OmniSceneOverlayController controller, OmniViewState state,
            SceneView ownerSceneView, out Action refresh)
        {
            var root = new VisualElement
            {
                name = "omni-perspective-root"
            };

            var warpCameraChoices = new List<string>();
            var warpCameraTargets = new List<Camera>();

            var warpCameraButton = new Button
            {
                name = WarpCameraFieldName,
                tooltip =
                    "何を中心に対数ワープするかを選びます。\n\n" +
                    "シーンビュー(標準) = このScene Viewカメラ自身が中心だが、ワープしない" +
                    "（標準のUnity描画）。\n\n" +
                    "シーンビュー(対数) = このScene Viewカメラ自身が中心で対数ワープする。\n\n" +
                    "カメラ名 = そのカメラを中心にワープ。番号はゲームビューが実際に描画に使う" +
                    "優先順位（depth降順）です。",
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
            var warpCameraLabel = new Label("基準カメラ")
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
            var radialStatusLabel = new Label
            {
                name = RadialStatusLabelName,
                style =
                {
                    whiteSpace = WhiteSpace.Normal,
                    marginTop = 2.0f,
                    marginBottom = 2.0f,
                    paddingLeft = 4.0f,
                    fontSize = 10.0f,
                },
            };
            var showRadialDriverToggle = new Toggle("RadialCamera を表示")
            {
                name = ShowRadialDriverToggleName,
                tooltip = "基準カメラの RadialCamera を、その対象にロックされた " +
                    "Property Editor ウィンドウで開閉します。Hierarchy の選択は変わりません。\n" +
                    "ウィンドウを手で閉じると、このチェックも自動で外れます。",
            };
            var syncButton = new Button
            {
                name = SyncToggleName,
                text = "基準カメラに視点を合わせる",
                tooltip = "Scene Viewの位置・向き・垂直画角を、押した瞬間だけ基準カメラへ\n" +
                    "合わせます。合わせた後は通常どおり手動で操作できます\n" +
                    "（持続的な同期にすると、手動オービットや角度入力欄からの回転設定が\n" +
                    "毎フレーム上書きされて無言で戻ってしまうため、単発の操作にしています）。\n" +
                    "基準カメラが分割画面の一部を使う場合、Scene Viewウィンドウとは\n" +
                    "アスペクト比が異なるため、水平方向の見え方までは一致しません\n" +
                    "（垂直方向が一致します）。基準カメラがOrthographicのときは\n" +
                    "位置と向きだけを合わせ、画角は同期しません。",
            };

            // ── Standard / Radial 比較表示 ──
            var standardDisplayModeField = new EnumField("標準", state.StandardDisplayMode)
            {
                name = StandardDisplayModeFieldName,
                tooltip = "変換前（ワープを一切適用しない位置）の表示方式です。\n" +
                    "None=非表示、Wireframe=ワイヤーフレーム、Shading=シェーディング済みプロキシメッシュ。"
            };
            var radialDisplayModeField = new EnumField("対数", state.RadialDisplayMode)
            {
                name = RadialDisplayModeFieldName,
                tooltip = "変換後（実際にワープを適用した見た目）の表示方式です。\n" +
                    "None=非表示、Wireframe=ワイヤーフレーム、Shading=シェーディング済みプロキシメッシュ。"
            };
            var connectionWireToggle = new Toggle("ワープ接続線")
            {
                name = ConnectionWireToggleName,
                value = state.ConnectionWireEnabled,
                tooltip = "ONで、Standard側とRadial側の頂点同士を接続線で表示します。"
            };
            var gridFollowsCameraToggle = new Toggle("グリッドをカメラ追従")
            {
                name = GridFollowsCameraToggleName,
                value = state.GridFollowsCamera,
                tooltip = "OFFで、格子の3平面を原点(X=0/Y=0/Z=0)に固定します。\n" +
                    "ONで、3平面をカメラ位置の格子刻みへスナップして追従させます。\n" +
                    "原点から遠く離れても画面に格子が残ります。"
            };
            int maximumGridScaleExponent = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
            var gridScaleField = new SliderInt(
                "グリッド基準 (10^n m)",
                -4,
                maximumGridScaleExponent)
            {
                name = GridScaleFieldName,
                value = Mathf.Clamp(state.GridScaleExponent, -4, maximumGridScaleExponent),
                showInputField = true,
                tooltip = "標準・対数で共有する基準の格子間隔です。\n" +
                    "ここから画面上の見かけ間隔に応じて2の冪（1/2/4/8…倍）で間引きます。"
            };
            var gridShowPlaneYZToggle = new Toggle("YZ平面を表示")
            {
                name = GridShowPlaneYZToggleName,
                value = state.GridShowPlaneYZ,
                tooltip = "X=一定の平面（法線がX軸）の格子です。X軸色で描きます。"
            };
            var gridShowPlaneXZToggle = new Toggle("XZ平面を表示")
            {
                name = GridShowPlaneXZToggleName,
                value = state.GridShowPlaneXZ,
                tooltip = "Y=一定の平面（法線がY軸）の格子です。Y軸色で描きます。"
            };
            var gridShowPlaneXYToggle = new Toggle("XY平面を表示")
            {
                name = GridShowPlaneXYToggleName,
                value = state.GridShowPlaneXY,
                tooltip = "Z=一定の平面（法線がZ軸）の格子です。Z軸色で描きます。"
            };
            var gridXAxisColorField = new ColorField("YZ平面グリッド色 (X軸)")
            {
                name = GridXAxisColorFieldName,
                value = state.GridXAxisColor,
                showEyeDropper = true,
                tooltip = "YZ平面の格子色です。平面の法線がX軸なのでX軸色を使います。"
            };
            var gridYAxisColorField = new ColorField("XZ平面グリッド色 (Y軸)")
            {
                name = GridYAxisColorFieldName,
                value = state.GridYAxisColor,
                showEyeDropper = true,
                tooltip = "XZ平面の格子色です。平面の法線がY軸なのでY軸色を使います。"
            };
            var gridZAxisColorField = new ColorField("XY平面グリッド色 (Z軸)")
            {
                name = GridZAxisColorFieldName,
                value = state.GridZAxisColor,
                showEyeDropper = true,
                tooltip = "XY平面の格子色です。平面の法線がZ軸なのでZ軸色を使います。"
            };
            var gridXAxisStrengthField = new Slider("YZ平面グリッド強さ", 0.0f, 1.0f)
            {
                name = GridXAxisStrengthFieldName,
                value = state.GridXAxisStrength,
                showInputField = true,
                tooltip = "YZ平面の主線の不透明度です。補助線はこれに補助線倍率を掛けた値になります。"
            };
            var gridYAxisStrengthField = new Slider("XZ平面グリッド強さ", 0.0f, 1.0f)
            {
                name = GridYAxisStrengthFieldName,
                value = state.GridYAxisStrength,
                showInputField = true,
                tooltip = "XZ平面の主線の不透明度です。補助線はこれに補助線倍率を掛けた値になります。"
            };
            var gridZAxisStrengthField = new Slider("XY平面グリッド強さ", 0.0f, 1.0f)
            {
                name = GridZAxisStrengthFieldName,
                value = state.GridZAxisStrength,
                showInputField = true,
                tooltip = "XY平面の主線の不透明度です。補助線はこれに補助線倍率を掛けた値になります。"
            };
            var comparisonUnavailableLabel = new Label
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

            void RebuildWarpCameraChoicesFor(Camera resolved)
            {
                LogicalWarpCameraSelection.BuildChoices(warpCameraChoices, warpCameraTargets);

                // カメラだけでは0(Unity)/1(Radial)の2つのnullスロットを区別できないため、
                // stateを見るオーバーロードを使う。
                int index = LogicalWarpCameraSelection.FindSelectedIndex(state, warpCameraTargets);

                warpCameraButton.text = index >= 0
                    ? warpCameraChoices[index]
                    : $"{resolved.name}（一覧外）";
            }

            void ShowWarpCameraMenu()
            {
                LogicalWarpCameraSelection.BuildChoices(warpCameraChoices, warpCameraTargets);

                int selected = LogicalWarpCameraSelection.FindSelectedIndex(state, warpCameraTargets);

                var menu = new GenericMenu();
                for (int i = 0; i < warpCameraChoices.Count; i++)
                {
                    bool useGameCamera = i > 1;
                    Camera target = warpCameraTargets[i];
                    SceneViewWarpMode sceneMode = i == 0
                        ? SceneViewWarpMode.Unity
                        : SceneViewWarpMode.Radial;

                    menu.AddItem(
                        new GUIContent(warpCameraChoices[i]),
                        i == selected,
                        () =>
                        {
                            if (i == 0 && !state.UseGameCameraAsWarpCenter &&
                                state.SceneViewMode == SceneViewWarpMode.Radial)
                            {
                                ConfirmSwitchToStandardMode(ownerSceneView);
                            }

                            controller.SetWarpCamera(useGameCamera, target, sceneMode);
                            UpdateSceneViewRadialVisibility();
                        });
                }

                menu.DropDown(warpCameraButton.worldBound);
            }

            void UpdateSceneViewRadialVisibility()
            {
                Camera resolvedWarpCamera = LogicalWarpCameraSelection.Resolve(state);
                RebuildWarpCameraChoicesFor(resolvedWarpCamera);

                radialStatusLabel.text = BuildRadialStatusText(state, resolvedWarpCamera);

                RadialCamera driver = OmniInspectorTargets.ResolveActiveRadialDriver(state);
                showRadialDriverToggle.SetEnabled(driver != null);
                showRadialDriverToggle.SetValueWithoutNotify(
                    OmniInspectorTargets.IsPropertyEditorOpen(driver));

                bool showCameraBasisControls = state.UseGameCameraAsWarpCenter;
                SetControlVisible(showRadialDriverToggle, showCameraBasisControls);
                SetControlVisible(syncButton, showCameraBasisControls);
                SetControlVisible(standardDisplayModeField, showCameraBasisControls);
                SetControlVisible(radialDisplayModeField, showCameraBasisControls);
                SetControlVisible(connectionWireToggle, showCameraBasisControls);

                // 基準カメラを使う設定なのに、有効な RadialCamera を持つカメラが
                // 1台も見つからないときは、比較表示が実際には描かれない（警告文の通り）。
                // 警告だけ出して操作可能なままだと「効いているのか分からない」ため、
                // 描画に反映されない操作自体をできなくする。
                bool cameraAvailable = !showCameraBasisControls || resolvedWarpCamera != null;
                standardDisplayModeField.SetEnabled(cameraAvailable);
                radialDisplayModeField.SetEnabled(cameraAvailable);
                connectionWireToggle.SetEnabled(cameraAvailable);

                string unavailableText = showCameraBasisControls
                    ? BuildComparisonUnavailableText(state)
                    : string.Empty;
                comparisonUnavailableLabel.text = unavailableText;
                comparisonUnavailableLabel.style.display =
                    !string.IsNullOrEmpty(unavailableText) ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateSceneViewRadialVisibility();

            root.Add(warpCameraRow);
            root.Add(radialStatusLabel);
            root.Add(showRadialDriverToggle);
            root.Add(syncButton);
            root.Add(standardDisplayModeField);
            root.Add(radialDisplayModeField);
            root.Add(connectionWireToggle);
            root.Add(gridFollowsCameraToggle);
            root.Add(gridScaleField);
            root.Add(gridShowPlaneYZToggle);
            root.Add(gridShowPlaneXZToggle);
            root.Add(gridShowPlaneXYToggle);
            root.Add(gridXAxisColorField);
            root.Add(gridYAxisColorField);
            root.Add(gridZAxisColorField);
            root.Add(gridXAxisStrengthField);
            root.Add(gridYAxisStrengthField);
            root.Add(gridZAxisStrengthField);
            root.Add(comparisonUnavailableLabel);

            bool isRefreshing = false;

            void RefreshControls()
            {
                isRefreshing = true;

                try
                {
                    UpdateSceneViewRadialVisibility();
                    standardDisplayModeField.SetValueWithoutNotify(state.StandardDisplayMode);
                    radialDisplayModeField.SetValueWithoutNotify(state.RadialDisplayMode);
                    connectionWireToggle.SetValueWithoutNotify(state.ConnectionWireEnabled);
                    gridFollowsCameraToggle.SetValueWithoutNotify(state.GridFollowsCamera);
                    int gridMaximum = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
                    gridScaleField.highValue = gridMaximum;
                    gridScaleField.SetValueWithoutNotify(Mathf.Clamp(state.GridScaleExponent, -4, gridMaximum));
                    gridShowPlaneYZToggle.SetValueWithoutNotify(state.GridShowPlaneYZ);
                    gridShowPlaneXZToggle.SetValueWithoutNotify(state.GridShowPlaneXZ);
                    gridShowPlaneXYToggle.SetValueWithoutNotify(state.GridShowPlaneXY);
                    gridXAxisColorField.SetValueWithoutNotify(state.GridXAxisColor);
                    gridYAxisColorField.SetValueWithoutNotify(state.GridYAxisColor);
                    gridZAxisColorField.SetValueWithoutNotify(state.GridZAxisColor);
                    gridXAxisStrengthField.SetValueWithoutNotify(state.GridXAxisStrength);
                    gridYAxisStrengthField.SetValueWithoutNotify(state.GridYAxisStrength);
                    gridZAxisStrengthField.SetValueWithoutNotify(state.GridZAxisStrength);
                }
                finally
                {
                    isRefreshing = false;
                }
            }

            controller.Changed += RefreshControls;

            warpCameraButton.clicked += ShowWarpCameraMenu;
            showRadialDriverToggle.RegisterValueChangedCallback(change =>
                OmniInspectorTargets.SetPropertyEditorOpen(
                    OmniInspectorTargets.ResolveActiveRadialDriver(state),
                    change.newValue));
            syncButton.clicked += () => controller.RequestViewSync();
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
            gridFollowsCameraToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridFollowsCamera(change.newValue);
                }
            });
            gridScaleField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridScaleExponent(change.newValue);
                }
            });
            gridShowPlaneYZToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridShowPlaneYZ(change.newValue);
                }
            });
            gridShowPlaneXZToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridShowPlaneXZ(change.newValue);
                }
            });
            gridShowPlaneXYToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridShowPlaneXY(change.newValue);
                }
            });
            gridXAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridXAxisColor(change.newValue);
                }
            });
            gridYAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridYAxisColor(change.newValue);
                }
            });
            gridZAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridZAxisColor(change.newValue);
                }
            });
            gridXAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridXAxisStrength(change.newValue);
                }
            });
            gridYAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridYAxisStrength(change.newValue);
                }
            });
            gridZAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridZAxisStrength(change.newValue);
                }
            });

            // RadialCameraの有効/無効、他カメラの追加/削除、OmniManagerの
            // Unity/Radialレンダリング切り替えなど、controller.Changed を経由しない
            // 外部要因での状態変化を拾うための定期ポーリング。「基準カメラ」ボタンの表示や
            // comparisonUnavailableLabel は、明示的なイベント購読の対象がない外部状態にも
            // 依存するため、これが無いと外部で変わった状態にUIが追従できないまま残る。
            IVisualElementScheduledItem externalStateSyncTick = root.schedule.Execute(() =>
            {
                showRadialDriverToggle.SetValueWithoutNotify(
                    OmniInspectorTargets.IsPropertyEditorOpen(
                        OmniInspectorTargets.ResolveActiveRadialDriver()));
                UpdateSceneViewRadialVisibility();
            }).Every(250);

            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                externalStateSyncTick.Pause();
                controller.Changed -= RefreshControls;
                Selection.selectionChanged -= RefreshControls;
            });

            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                controller.Changed -= RefreshControls;
                controller.Changed += RefreshControls;
                // Hierarchy選択はcontroller.Changedと独立に変わるため、比較表示の利用可否
                // ラベル（comparisonUnavailableLabel）を選択変更のたびに更新する。
                Selection.selectionChanged -= RefreshControls;
                Selection.selectionChanged += RefreshControls;
                externalStateSyncTick.Resume();

                RefreshControls();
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

            var logGridToggle = new Toggle("対数グリッド")
            {
                name = OrthoLogGridToggleName,
                value = state.OrthoLogGridEnabled,
                tooltip = "画面中央50%を無歪みの矩形として、その外側を対数圧縮したグリッドを" +
                    "表示します。ONの間、シーン内の全オブジェクトも同じ投影でワープ表示されます。"
            };
            logGridToggle.RegisterValueChangedCallback(change =>
                controller.SetOrthoLogGridEnabled(change.newValue));

            var dataTypeField = new EnumField("データ型", state.OrthoLogGridDataType)
            {
                name = OrthoLogGridDataTypeFieldName,
                tooltip = "画面端が対応するデータ型の最大値・最小値です。\n" +
                    "float = float.MaxValue、Logic = Omni.Core.LogicalScalarの最大値。"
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
        /// 「今このScene Viewが何を中心に、どのカーブで対数レンダリングしているのか」を
        /// 一目で分かる短い文にまとめます。
        /// </summary>
        internal static string BuildRadialStatusText(OmniViewState state, Camera resolved)
        {
            bool useGameCamera = state != null && state.UseGameCameraAsWarpCenter;

            Camera priority = resolved;
            if (priority == null)
            {
                priority = LogicalActiveCameraResolver.Resolve();
            }

            if (useGameCamera)
            {
                if (priority == null)
                {
                    return "中心 = ゲームカメラ\n"
                        + "⚠ 有効な Game カメラが見つかりません（描画は変わりません）";
                }

                bool hasEnabledDriver =
                    priority.TryGetComponent(out RadialCamera activeDriver) &&
                    activeDriver.enabled;
                if (!hasEnabledDriver)
                {
                    return $"中心 = {priority.name}（depth {priority.depth:G4}）\n"
                        + "⚠ RadialCamera がありません（描画は変わりません）";
                }

                return $"中心 = {priority.name}（depth {priority.depth:G4}）\n"
                    + FormatCurveLine(RadialSettings.FromDriver(activeDriver));
            }

            if (state != null && state.SceneViewMode == SceneViewWarpMode.Unity)
            {
                return "中心 = このScene Viewカメラ\n標準描画（ワープなし）";
            }

            return "中心 = このScene Viewカメラ\n"
                + FormatCurveLine(LogicalWarpCameraSelection.ResolveSceneViewCurve(state));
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
        /// <see cref="LogicalLinearReferenceMeshRenderer.StatsValid"/> が真のときだけです。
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

            if (LogicalWarpCameraSelection.Resolve(state) == null)
            {
                return "⚠ 有効な RadialCamera を持つ基準カメラが見つからないため、比較表示は描画されません。";
            }

            if (RadialGlobalRenderSystem.Targets.Count == 0 &&
                RadialGlobalRenderSystem.TerrainTargets.Count == 0)
            {
                return "⚠ このシーンに Radial マテリアルの対象がありません。" +
                    "Omni Manager で放射マテリアルを適用してください。";
            }

            if (LogicalLinearReferenceMeshRenderer.StatsValid &&
                LogicalLinearReferenceMeshRenderer.CandidateCount == 0)
            {
                return "比較対象が画面内にありません（すべて視錐台の外です）。";
            }

            if (LogicalLinearReferenceMeshRenderer.StatsValid &&
                LogicalLinearReferenceMeshRenderer.SkippedCount > 0)
            {
                return $"負荷上限のため {LogicalLinearReferenceMeshRenderer.SkippedCount} 件を描画していません" +
                    "（近いものから順に描いています）。";
            }

            return string.Empty;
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

        private static string FormatCurveLine(in RadialSettings settings)
        {
            string text = $"Curve: {settings.Mode}  S={settings.RadialScale:G6}";
            if (settings.Mode == RadialMode.ThresholdLinearLog)
            {
                text += $"  R={settings.LinearRadius:G6}";
            }

            return text;
        }
    }
}
