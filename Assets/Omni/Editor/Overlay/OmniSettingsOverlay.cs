using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Localization;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// たまにしか触らない設定をまとめたScene View パネルです。
    /// <para>
    /// 常時表示の「Omni Navigator」（座標・角度・Nav状態など操作系）、読み取り専用の
    /// 「Omni Debug」（診断系）とは役割を分け、こちらは対話的なコントロールだけを持ちます。
    /// 描画経路・実座標圏（物体）は以前「Omni Debug」にありましたが、
    /// カリング診断はDebugへ戻し、通常設定だけをこちらへ残します。
    /// </para>
    /// </summary>
    public sealed class OmniSettingsOverlay : UnityEditor.Overlays.Overlay
    {
        private const string ModeKey = "Omni.Debug.ProxyMode";
        private const string LimitKey = "Omni.Debug.ProxyLimit";

        internal const string RenderPathFieldName = "omni-settings-render-path";
        internal const string PhysicalSafetyLimitFieldName = "omni-settings-physical-safety-limit";
        internal const string GridFollowsCameraToggleName = "omni-settings-grid-follows-camera";
        internal const string GridScaleFieldName = "omni-settings-grid-scale";
        internal const string GridXAxisColorFieldName = "omni-settings-grid-x-axis-color";
        internal const string GridYAxisColorFieldName = "omni-settings-grid-y-axis-color";
        internal const string GridZAxisColorFieldName = "omni-settings-grid-z-axis-color";
        internal const string GridShowPlaneXZToggleName = "omni-settings-grid-show-plane-xz";
        internal const string GridShowPlaneXYToggleName = "omni-settings-grid-show-plane-xy";
        internal const string GridShowPlaneYZToggleName = "omni-settings-grid-show-plane-yz";
        internal const string GridResetButtonName = "omni-settings-grid-reset";
        internal const string SafetyBoundaryFacesToggleName =
            "omni-settings-safety-boundary-faces";

        internal const string FlightSpeedBaseFieldName = "omni-settings-nav-flight-speed-base";
        internal const string FlightAutoSpeedSecondsFieldName = "omni-settings-nav-flight-auto-speed-seconds";
        internal const string FlightSpeedStepRatioFieldName = "omni-settings-nav-flight-speed-step-ratio";
        internal const string ApproachShrinkFieldName = "omni-settings-nav-approach-shrink";
        internal const string ApproachMinimumSurfaceDistanceFieldName =
            "omni-settings-nav-approach-minimum-surface-distance";
        internal const string NavigationScrollStepThresholdFieldName = "omni-settings-nav-scroll-step-threshold";
        internal const string NavigationScrollStepMaxPerEventFieldName = "omni-settings-nav-scroll-step-max-per-event";
        internal const string TrackballOrbitToggleName = "omni-settings-nav-trackball-orbit";
        internal const string LookRotationBasisFieldName = "omni-settings-nav-look-rotation-basis";
        internal const string LookInvertHorizontalToggleName = "omni-settings-nav-look-invert-horizontal";
        internal const string LookInvertVerticalToggleName = "omni-settings-nav-look-invert-vertical";

        /// <summary>
        /// 「接近の縮小率」ドロップダウンのプリセットです。値は「1ノッチで残り距離が縮む先の割合」
        /// （1未満）で、保存値<see cref="OmniEditorSettings.ApproachStepRatio"/>（「何倍にするか」の
        /// 逆数、1を超える）とは<c>ApproachStepRatio = 1.0 / RemainingFraction</c>で変換します。
        /// </summary>
        // ロケール切替後も表示を追従させるため、ここには翻訳済み文字列ではなく不変のLabelKeyを保持します。
        private static readonly (string LabelKey, float RemainingFraction)[] ApproachShrinkPresets =
        {
            ("Reduce by 5% (default)", 0.95f),
            ("Reduce by 10%", 0.9f),
            ("Reduce by 20%", 0.8f),
            ("Reduce by 30%", 0.7f),
            ("Reduce by 50%", 0.5f),
            ("Reduce by 70%", 0.3f),
        };

        static OmniSettingsOverlay()
        {
            Omni.Logical.PhysicalSafety.Mode = (Omni.Logical.PhysicalSafetyMode)SessionState.GetInt(
                ModeKey, (int)Omni.Logical.PhysicalSafetyMode.Auto);
            Omni.Logical.PhysicalSafety.Limit = SessionState.GetFloat(
                LimitKey, Omni.Logical.PhysicalSafety.DefaultLimit);
        }

        /// <inheritdoc />
        public override VisualElement CreatePanelContent()
        {
            if (containerWindow is not SceneView sceneView)
            {
                return new SelectableLabel(OmniL10n.Tr("Omni Settings: Scene View is unavailable."));
            }

            return CreateContent(sceneView,() => sceneView.Repaint(),null);
        }

        /// <summary>既存の呼び出し元を壊さない互換オーバーロードです。</summary>
        internal static VisualElement CreateContent(UnityEngine.Object owner,Action repaint)
        {
            return CreateContent(owner,repaint,null);
        }

        /// <summary>
        /// 指定Scene Viewにだけ結び付けた設定コンテンツを生成します。
        /// 親Foldoutは<paramref name="isContentVisible"/>で実表示状態を渡します。
        /// </summary>
        internal static VisualElement CreateContent(
            UnityEngine.Object owner,Action repaint,Func<bool> isContentVisible)
        {
            SceneView targetSceneView=owner as SceneView;
            var controller = new OmniSceneOverlayController(owner, repaint);
            OmniViewState state = controller.State;

            var root = new VisualElement { name = "omni-settings-root" };
            root.style.minWidth = 260.0f;
            root.style.paddingTop = 4.0f;
            root.style.paddingRight = 4.0f;
            root.style.paddingBottom = 4.0f;
            root.style.paddingLeft = 4.0f;

            Action refreshRenderPath = BuildRenderPathSection(root);
            Action refreshSafetyBoundary = BuildSafetyBoundarySection(root, controller, state);
            Action refreshGrid = BuildGridSection(root, controller, state);
            Action refreshNavigation = BuildNavigationSection(root);
            Action refreshEditing = BuildEditingNavigationSection(root, state, targetSceneView);

            void RefreshAll()
            {
                refreshRenderPath();
                refreshSafetyBoundary();
                refreshGrid();
                refreshNavigation();
                refreshEditing();
            }

            var refreshGate=new OmniOverlayRefreshGate(isContentVisible);
            var refreshBinding=new OmniOverlayRefreshBinding(refreshGate,RefreshAll);
            root.userData=refreshBinding;
            bool eventsSubscribed=false;

            void RefreshWhenVisible()
            {
                refreshGate.TryRefresh(RefreshAll);
            }

            void OnControllerChanged()
            {
                RefreshWhenVisible();
            }

            void OnUndoRedoPerformed()
            {
                RefreshWhenVisible();
            }

            void OnObjectChangesPublished(ref ObjectChangeEventStream stream)
            {
                // ObjectChangeの種類はここで絞り込まない。対象Scene Viewの設定表示は、
                // Undo外のInspector変更でも正本に同期する必要があるためです。
                RefreshWhenVisible();
            }

            void OnSceneGui(SceneView sceneView)
            {
                if(sceneView!=targetSceneView||Event.current==null||Event.current.type!=EventType.Repaint)
                {
                    return;
                }

                RefreshWhenVisible();
            }

            void SubscribeEvents()
            {
                if(eventsSubscribed)
                {
                    return;
                }

                controller.Changed+=OnControllerChanged;
                Undo.undoRedoPerformed+=OnUndoRedoPerformed;
                ObjectChangeEvents.changesPublished+=OnObjectChangesPublished;
                if(targetSceneView!=null)
                {
                    SceneView.duringSceneGui+=OnSceneGui;
                }

                eventsSubscribed=true;
            }

            void UnsubscribeEvents()
            {
                if(!eventsSubscribed)
                {
                    return;
                }

                controller.Changed-=OnControllerChanged;
                Undo.undoRedoPerformed-=OnUndoRedoPerformed;
                ObjectChangeEvents.changesPublished-=OnObjectChangesPublished;
                if(targetSceneView!=null)
                {
                    SceneView.duringSceneGui-=OnSceneGui;
                }

                eventsSubscribed=false;
            }

            // コンテンツ生成時の一回だけ、フィールドの初期値を同期します。
            // 以降の待機中に自己駆動の更新要求を発行しません。
            RefreshAll();
            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                refreshGate.Attach();
                SubscribeEvents();
                RefreshWhenVisible();
            });
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                refreshGate.Detach();
                UnsubscribeEvents();
            });

            return root;
        }

        /// <summary>親Foldoutの閉→開遷移を受け、必要なときだけ内容を同期します。</summary>
        internal static void NotifyContentVisibilityChanged(VisualElement content)
        {
            if(content?.userData is OmniOverlayRefreshBinding binding)
            {
                binding.NotifyVisibilityChanged();
            }
        }

        /// <summary>
        /// 描画経路（Auto/Force Proxy）と実座標圏（物体）の設定です。
        /// 値は共通の実行時状態
        /// （<see cref="Omni.Logical.PhysicalSafety"/>）を
        /// そのまま読み書きするため、Scene View単位の<see cref="OmniViewState"/>は使いません。
        /// </summary>
        private static Action BuildRenderPathSection(VisualElement root)
        {
            var modeField = new EnumField(OmniL10n.Tr("Render Path"), Omni.Logical.PhysicalSafety.Mode)
            {
                name = RenderPathFieldName,
                tooltip = OmniL10n.Tr(
                    "Auto uses the original Renderer only for targets whose full AABB is within the " +
                    "real-space extent (object). Force Proxy uses the bounded-render proxy even " +
                    "within the real-space extent (object)."),
            };
            var limitField = new OmniScientificLengthField(OmniL10n.Tr("Real-Space Extent (Object)"), false, false)
            {
                name = PhysicalSafetyLimitFieldName,
                tooltip = OmniL10n.Tr(
                    "The ± threshold for the full AABB, including the mesh asset bounds. There is no " +
                    "hysteresis.\n" +
                    "This is separate from the camera physical pivot limit (real-space extent " +
                    "(viewpoint)) in logarithmic (Radial)/reference-camera mode."),
            };
            if (Omni.Logical.Scalar.TryFromFloat(Omni.Logical.PhysicalSafety.Limit, out Omni.Logical.Scalar initialLimit))
            {
                limitField.SetValueWithoutNotify(initialLimit);
            }

            root.Add(modeField);
            root.Add(limitField);

            void ApplySettings()
            {
                SessionState.SetInt(ModeKey, (int)Omni.Logical.PhysicalSafety.Mode);
                SessionState.SetFloat(LimitKey, Omni.Logical.PhysicalSafety.Limit);
                RadialGlobalRenderSystem.MarkDirty();
                SceneView.RepaintAll();
            }

            modeField.RegisterValueChangedCallback(change =>
            {
                Omni.Logical.PhysicalSafety.Mode = (Omni.Logical.PhysicalSafetyMode)change.newValue;
                ApplySettings();
            });
            limitField.ValueChanged += value =>
            {
                if (value.TryToFloat(out float limit))
                {
                    Omni.Logical.PhysicalSafety.Limit = limit;
                }
                ApplySettings();
            };

            void Refresh()
            {
                modeField.SetValueWithoutNotify(Omni.Logical.PhysicalSafety.Mode);
                if (Omni.Logical.Scalar.TryFromFloat(Omni.Logical.PhysicalSafety.Limit, out Omni.Logical.Scalar logicalLimit))
                {
                    limitField.SetValueWithoutNotify(logicalLimit);
                }

            }

            return Refresh;
        }

        /// <summary>論理Scene Viewの補助的な視点操作を、Clipping設定から分離して構築します。</summary>
        private static Action BuildEditingNavigationSection(
            VisualElement root, OmniViewState state, SceneView targetSceneView)
        {
            var header = new SelectableLabel(OmniL10n.Tr("View Editing"));
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            root.Add(header);
            var editingScale = new SelectableLabel();
            root.Add(editingScale);
            var shortcutNotice = new HelpBox(
                "補助キーは未割当です。Edit > Shortcuts > Omni/Editing で、既存キーと重ならない組合せを設定できます。",
                HelpBoxMessageType.Info);
            root.Add(shortcutNotice);
            var editingActions = new VisualElement { name = "OmniEditingActions" };
            var orbitRow = new VisualElement();
            orbitRow.style.flexDirection = FlexDirection.Row;
            foreach (var entry in new[]
            {
                (action: "OrbitLeft", label: "左15°"), (action: "OrbitRight", label: "右15°"),
                (action: "OrbitUp", label: "上15°"), (action: "OrbitDown", label: "下15°"),
            })
            {
                string action = entry.action;
                var button = new Button(() => SceneViewNavigation.OmniEditingShortcuts.Execute(targetSceneView, action))
                { text = entry.label, name = "Omni" + action, tooltip = "注視点と距離を保って視点を回転します。" };
                button.style.flexGrow = 1;
                orbitRow.Add(button);
            }
            editingActions.Add(orbitRow);
            var distanceRow = new VisualElement();
            distanceRow.style.flexDirection = FlexDirection.Row;
            foreach (var entry in new[] { (action: "Closer", label: "1段近づく"), (action: "Further", label: "1段離れる") })
            {
                string action = entry.action;
                var button = new Button(() => SceneViewNavigation.OmniEditingShortcuts.Execute(targetSceneView, action))
                { text = entry.label, name = "Omni" + action };
                button.style.flexGrow = 1;
                distanceRow.Add(button);
            }
            editingActions.Add(distanceRow);
            root.Add(editingActions);
            var restoreView = new Button(() =>
            {
                Omni.Logical.SceneViewViewportController.RestoreEditingView(targetSceneView);
            }) { text = "フォーカス前の視点へ戻る", name = "OmniRestoreEditingView" };
            root.Add(restoreView);
            void Refresh()
            {
                editingScale.text = "編集尺度: " + OmniLengthFormat.FormatOverlay(Omni.Logical.SceneViewViewportController.GetEditingSize(targetSceneView));
                editingScale.tooltip = "Fでフォーカス。補助ボタンで注視点を保った15°回転と一定倍率の接近ができます。";
                editingActions.SetEnabled(state.IsSelfCenteredRadialSceneViewActive && targetSceneView != null);
                orbitRow.SetEnabled(targetSceneView != null && !targetSceneView.in2DMode && !targetSceneView.isRotationLocked);
                restoreView.SetEnabled(state.IsSelfCenteredRadialSceneViewActive &&
                    Omni.Logical.SceneViewViewportController.CanRestoreEditingView(targetSceneView));
            }

            return Refresh;
        }

        /// <summary>
        /// Scene Viewの有限な安全境界を確認するための補助表示です。塗りつぶし面は視界を大きく
        /// 覆うため既定OFFとし、必要な診断時だけ明示的に表示します。境界線は常に残ります。
        /// </summary>
        private static Action BuildSafetyBoundarySection(
            VisualElement root, OmniSceneOverlayController controller, OmniViewState state)
        {
            var header = new SelectableLabel(OmniL10n.Tr("Safety Boundary"))
                { style = { unityFontStyleAndWeight = FontStyle.Bold } };
            var facesToggle = new Toggle(OmniL10n.Tr("Show Safety Boundary Faces"))
            {
                name = SafetyBoundaryFacesToggleName,
                value = state.ShowSafetyBoundaryFaces,
                tooltip = OmniL10n.Tr(
                    "Shows the translucent X/Y/Z faces of the finite Scene View safety boundary. " +
                    "Leave this OFF for normal editing; the boundary edges remain visible."),
            };

            root.Add(header);
            root.Add(facesToggle);

            bool isRefreshing = false;

            void Refresh()
            {
                isRefreshing = true;
                try
                {
                    facesToggle.SetValueWithoutNotify(state.ShowSafetyBoundaryFaces);
                }
                finally
                {
                    isRefreshing = false;
                }
            }

            facesToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetShowSafetyBoundaryFaces(change.newValue);
                }
            });

            return Refresh;
        }

        /// <summary>
        /// 平面の表示・色を含む、標準・対数Scene Viewで共有するグリッド設定8個です。
        /// 以前はOmni Navigatorにありましたが、平行投影でも<c>DrawFixedGrid</c>は走るのに
        /// 操作UIが無いという非対称があったため、独立Overlayへ移して解消しています。
        /// </summary>
        /// <remarks>
        /// 平面ごとに「軸文字ラベル＋表示トグル＋色」を1行にまとめています。以前は不透明度専用の
        /// Sliderを別行で持っていましたが、隣のColorField自身が既定でアルファスライダー付きの
        /// ため、見えているのに実際には無視される紛らわしい二重コントロールになっていました
        /// （<see cref="OmniViewState.GridXAxisColor"/>のdoc参照）。ColorFieldのアルファを
        /// 唯一の不透明度の正本にすることで解消しています。
        /// </remarks>
        private static Action BuildGridSection(
            VisualElement root, OmniSceneOverlayController controller, OmniViewState state)
        {
            var header = new SelectableLabel(OmniL10n.Tr("Grid"))
                { style = { unityFontStyleAndWeight = FontStyle.Bold } };

            var gridFollowsCameraToggle = new Toggle(OmniL10n.Tr("Grid Follows Camera"))
            {
                name = GridFollowsCameraToggleName,
                value = state.GridFollowsCamera,
                tooltip = OmniL10n.Tr(
                    "When OFF, the grid's three planes are fixed at the origin (X=0/Y=0/Z=0).\n" +
                    "When ON, the three planes snap to the camera position's grid step and follow it.\n" +
                    "The grid stays on screen even far from the origin.")
            };
            int maximumGridScaleExponent = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
            var gridScaleField = new SliderInt(OmniL10n.Tr("Grid Base (10^n m)"), -4, maximumGridScaleExponent)
            {
                name = GridScaleFieldName,
                value = Mathf.Clamp(state.GridScaleExponent, -4, maximumGridScaleExponent),
                showInputField = true,
                tooltip = OmniL10n.Tr(
                    "Specifies the base size of one grid cell as 10 to the n (a lower bound, not an " +
                    "override).\n" +
                    "From here it is thinned out by powers of 10 (10/100/1000x...) according to the " +
                    "apparent on-screen spacing.")
            };
            var gridShowPlaneYZToggle = new Toggle
            {
                name = GridShowPlaneYZToggleName,
                value = state.GridShowPlaneYZ,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where X is constant (normal is the X axis). Drawn in the X-axis color.")
            };
            var gridShowPlaneXZToggle = new Toggle
            {
                name = GridShowPlaneXZToggleName,
                value = state.GridShowPlaneXZ,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where Y is constant (normal is the Y axis). Drawn in the Y-axis color.")
            };
            var gridShowPlaneXYToggle = new Toggle
            {
                name = GridShowPlaneXYToggleName,
                value = state.GridShowPlaneXY,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where Z is constant (normal is the Z axis). Drawn in the Z-axis color.")
            };
            var gridXAxisColorField = new ColorField
            {
                name = GridXAxisColorFieldName,
                value = state.GridXAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color and opacity for the YZ plane (alpha = opacity). Its normal is " +
                    "the X axis, so it uses the X-axis color.")
            };
            var gridYAxisColorField = new ColorField
            {
                name = GridYAxisColorFieldName,
                value = state.GridYAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color and opacity for the XZ plane (alpha = opacity). Its normal is " +
                    "the Y axis, so it uses the Y-axis color.")
            };
            var gridZAxisColorField = new ColorField
            {
                name = GridZAxisColorFieldName,
                value = state.GridZAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color and opacity for the XY plane (alpha = opacity). Its normal is " +
                    "the Z axis, so it uses the Z-axis color.")
            };
            var resetButton = new Button
            {
                name = GridResetButtonName,
                text = OmniL10n.Tr("Reset Grid to Defaults"),
                tooltip = OmniL10n.Tr("Resets the plane visibility and colors to their defaults."),
            };

            root.Add(header);
            root.Add(gridFollowsCameraToggle);
            root.Add(gridScaleField);
            root.Add(BuildGridAxisRow("X", gridShowPlaneYZToggle, gridXAxisColorField));
            root.Add(BuildGridAxisRow("Y", gridShowPlaneXZToggle, gridYAxisColorField));
            root.Add(BuildGridAxisRow("Z", gridShowPlaneXYToggle, gridZAxisColorField));
            root.Add(resetButton);

            bool isRefreshing = false;

            void Refresh()
            {
                isRefreshing = true;
                try
                {
                    gridFollowsCameraToggle.SetValueWithoutNotify(state.GridFollowsCamera);
                    int gridMaximum = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
                    gridScaleField.highValue = gridMaximum;
                    gridScaleField.SetValueWithoutNotify(
                        Mathf.Clamp(state.GridScaleExponent, -4, gridMaximum));
                    gridShowPlaneYZToggle.SetValueWithoutNotify(state.GridShowPlaneYZ);
                    gridShowPlaneXZToggle.SetValueWithoutNotify(state.GridShowPlaneXZ);
                    gridShowPlaneXYToggle.SetValueWithoutNotify(state.GridShowPlaneXY);
                    gridXAxisColorField.SetValueWithoutNotify(state.GridXAxisColor);
                    gridYAxisColorField.SetValueWithoutNotify(state.GridYAxisColor);
                    gridZAxisColorField.SetValueWithoutNotify(state.GridZAxisColor);
                }
                finally
                {
                    isRefreshing = false;
                }
            }

            gridFollowsCameraToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridFollowsCamera(change.newValue); }
            });
            gridScaleField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridScaleExponent(change.newValue); }
            });
            gridShowPlaneYZToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridShowPlaneYZ(change.newValue); }
            });
            gridShowPlaneXZToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridShowPlaneXZ(change.newValue); }
            });
            gridShowPlaneXYToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridShowPlaneXY(change.newValue); }
            });
            gridXAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridXAxisColor(change.newValue); }
            });
            gridYAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridYAxisColor(change.newValue); }
            });
            gridZAxisColorField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridZAxisColor(change.newValue); }
            });
            resetButton.clicked += () =>
            {
                controller.SetGridFollowsCamera(false);
                controller.SetGridShowPlaneYZ(true);
                controller.SetGridShowPlaneXZ(true);
                controller.SetGridShowPlaneXY(true);
                controller.SetGridXAxisColor(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0));
                controller.SetGridYAxisColor(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1));
                controller.SetGridZAxisColor(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2));
                Refresh();
            };

            return Refresh;
        }

        /// <summary>
        /// グリッド平面1軸ぶんの「軸文字ラベル＋表示トグル＋色」を1行にまとめます。
        /// </summary>
        private static VisualElement BuildGridAxisRow(
            string axisLabel, Toggle showToggle, ColorField colorField)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            row.Add(new SelectableLabel(axisLabel) { style = { minWidth = 16.0f } });
            row.Add(showToggle);
            colorField.style.flexGrow = 1.0f;
            row.Add(colorField);
            return row;
        }

        /// <summary>
        /// Scene View独自ナビゲーション（自由飛行・ホイール接近）の速度設定5項目です。
        /// 以前はProject Settingsにありましたが、Overlay再編成の方針（たまにしか触らない設定は
        /// Omni Settingsへ）に合わせてこちらへ移しました。数式・保存値の意味は変えず、
        /// 「接近の縮小率」のみUIをドロップダウンへ変更しています。
        /// </summary>
        private static Action BuildNavigationSection(VisualElement root)
        {
            var header = new SelectableLabel(OmniL10n.Tr("Custom Navigation"))
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold },
            };
            var helpBox = new HelpBox(
                OmniL10n.Tr(
                    "Flight speed (RMB+WASD) follows the distance to the selected target.\n" +
                    "RMB+wheel scales it; the wheel alone approaches the target."),
                HelpBoxMessageType.Info);
            helpBox.tooltip = OmniL10n.Tr(
                "Free flight (RMB+WASD) speed at step 0 is derived automatically from the " +
                "distance to the selected target's surface (or to the pivot if nothing is " +
                "selected), so it scales with the object you are approaching. RMB+wheel adjusts " +
                "an additional multiplier on top of that. The wheel alone (without RMB) " +
                "approaches/retreats from the selected target, proportional to the remaining " +
                "distance to its surface.");

            var flightAutoSpeedSecondsField = new DoubleField(OmniL10n.Tr("Auto Speed Seconds"))
            {
                name = FlightAutoSpeedSecondsFieldName,
                tooltip = OmniL10n.Tr(
                    "Base speed (step 0) is set so the distance to the selected target's surface " +
                    "(or to the pivot) is covered in about this many seconds."),
                isDelayed = true,
            };
            // Logical速度はdoubleへ狭小化せず、任意精度10進文字列として編集します。
            var flightSpeedBaseField = new OmniScientificLengthField(OmniL10n.Tr("Fallback Speed"), false, false, "m/s")
            {
                name = FlightSpeedBaseFieldName,
                tooltip = OmniL10n.Tr(
                    "Used only when the automatic base speed cannot be determined (e.g. inside the " +
                    "target). Rarely relevant in normal use."),
                isDelayed = true,
            };
            var flightSpeedStepRatioField = new FloatField(OmniL10n.Tr("Flight Speed Step Ratio"))
            {
                name = FlightSpeedStepRatioFieldName,
                tooltip = OmniL10n.Tr(
                    "The multiplier per step of RMB+wheel. There is no limit to the number of steps."),
                isDelayed = true,
            };
            var approachShrinkLabels = new List<string>(ApproachShrinkPresets.Length);
            for (int i = 0; i < ApproachShrinkPresets.Length; i++)
            {
                approachShrinkLabels.Add(OmniL10n.Tr(ApproachShrinkPresets[i].LabelKey));
            }

            var approachShrinkField = new DropdownField(OmniL10n.Tr("Approach Shrink Ratio"), approachShrinkLabels, 0)
            {
                name = ApproachShrinkFieldName,
                tooltip = OmniL10n.Tr(
                    "The fraction the remaining distance shrinks to per wheel notch. The default is " +
                    "reduce by 5% (95% remains)."),
            };
            var approachMinimumSurfaceDistanceField = new OmniScientificLengthField(
                OmniL10n.Tr("Approach Minimum Distance"), false, false)
            {
                name = ApproachMinimumSurfaceDistanceFieldName,
                tooltip = OmniL10n.Tr(
                    "The positive Logical lower bound for the remaining surface distance during " +
                    "wheel approach."),
                isDelayed = true,
            };
            var scrollThresholdField = new FloatField(OmniL10n.Tr("Wheel Sensitivity"))
            {
                name = NavigationScrollStepThresholdFieldName,
                tooltip = OmniL10n.Tr(
                    "Advances one step each time the wheel's delta.y crosses this value."),
                isDelayed = true,
            };
            var scrollMaxPerEventField = new IntegerField(OmniL10n.Tr("Max Steps Per Event"))
            {
                name = NavigationScrollStepMaxPerEventFieldName,
                tooltip = OmniL10n.Tr(
                    "Prevents a wildly disproportionate number of steps from advancing in a single " +
                    "frame during a fast wheel spin."),
                isDelayed = true,
            };
            var lookInvertHorizontalToggle = new Toggle(OmniL10n.Tr("Invert Look X"))
            {
                name = LookInvertHorizontalToggleName,
                tooltip = OmniL10n.Tr("Inverts the horizontal direction of the RMB look."),
            };
            var lookInvertVerticalToggle = new Toggle(OmniL10n.Tr("Invert Look Y"))
            {
                name = LookInvertVerticalToggleName,
                tooltip = OmniL10n.Tr("Inverts the vertical direction of the RMB look."),
            };

            foreach (VisualElement numericField in new VisualElement[]
            {
                flightAutoSpeedSecondsField, flightSpeedBaseField, flightSpeedStepRatioField,
                approachMinimumSurfaceDistanceField, scrollThresholdField, scrollMaxPerEventField,
            })
            {
                OmniNumericFieldStyle.RightAlign(numericField);
            }

            root.Add(header);
            root.Add(helpBox);
            root.Add(flightAutoSpeedSecondsField);
            root.Add(flightSpeedBaseField);
            root.Add(flightSpeedStepRatioField);
            root.Add(approachShrinkField);
            root.Add(approachMinimumSurfaceDistanceField);
            root.Add(scrollThresholdField);
            root.Add(scrollMaxPerEventField);
            root.Add(lookInvertHorizontalToggle);
            root.Add(lookInvertVerticalToggle);

            flightAutoSpeedSecondsField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.FlightAutoSpeedSeconds = change.newValue;
                Refresh();
            });
            flightSpeedBaseField.ValueChanged += value =>
            {
                OmniEditorSettings.instance.FlightSpeedBase = value;
                Refresh();
            };
            flightSpeedStepRatioField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.FlightSpeedStepRatio = change.newValue;
                Refresh();
            });
            approachShrinkField.RegisterValueChangedCallback(change =>
            {
                if (TryResolveApproachStepRatioFromLabel(change.newValue, out float ratio))
                {
                    OmniEditorSettings.instance.ApproachStepRatio = ratio;
                }

                Refresh();
            });
            approachMinimumSurfaceDistanceField.ValueChanged += value =>
            {
                OmniEditorSettings.instance.ApproachMinimumSurfaceDistance = value;
                Refresh();
            };
            scrollThresholdField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.NavigationScrollStepThreshold = change.newValue;
                Refresh();
            });
            scrollMaxPerEventField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.NavigationScrollStepMaxPerEvent = change.newValue;
                Refresh();
            });
            lookInvertHorizontalToggle.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.LookInvertHorizontal = change.newValue;
                Refresh();
            });
            lookInvertVerticalToggle.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.LookInvertVertical = change.newValue;
                Refresh();
            });

            void Refresh()
            {
                OmniEditorSettings settings = OmniEditorSettings.instance;
                flightAutoSpeedSecondsField.SetValueWithoutNotify(settings.FlightAutoSpeedSeconds);
                flightSpeedBaseField.SetValueWithoutNotify(settings.FlightSpeedBase);
                flightSpeedStepRatioField.SetValueWithoutNotify(settings.FlightSpeedStepRatio);

                approachShrinkField.SetValueWithoutNotify(
                    ResolveApproachShrinkLabel(settings.ApproachStepRatio));
                approachMinimumSurfaceDistanceField.SetValueWithoutNotify(
                    settings.ApproachMinimumSurfaceDistance);
                scrollThresholdField.SetValueWithoutNotify(settings.NavigationScrollStepThreshold);
                scrollMaxPerEventField.SetValueWithoutNotify(settings.NavigationScrollStepMaxPerEvent);
                lookInvertHorizontalToggle.SetValueWithoutNotify(settings.LookInvertHorizontal);
                lookInvertVerticalToggle.SetValueWithoutNotify(settings.LookInvertVertical);
            }

            return Refresh;
        }

        /// <summary>RMB回転基準のドロップダウン選択肢を、表示順に返します。</summary>
        internal static readonly OmniLookRotationBasis[] LookRotationBasisChoices =
        {
            OmniLookRotationBasis.World,
            OmniLookRotationBasis.View,
            OmniLookRotationBasis.RollLock,
        };

        /// <summary>保存値に対応する、現在のロケールのRMB回転基準ラベルを返します。</summary>
        internal static string ResolveLookRotationBasisLabel(OmniLookRotationBasis basis) =>
            OmniL10n.Tr(basis switch
            {
                OmniLookRotationBasis.View => "View Lock",
                OmniLookRotationBasis.RollLock => "Roll Lock",
                _ => "World Lock",
            });

        /// <summary>現在のロケールの表示ラベルを、保存用のRMB回転基準へ変換します。</summary>
        internal static bool TryResolveLookRotationBasisFromLabel(
            string label,
            out OmniLookRotationBasis basis)
        {
            foreach (OmniLookRotationBasis candidate in LookRotationBasisChoices)
            {
                if (string.Equals(
                        label, ResolveLookRotationBasisLabel(candidate), StringComparison.Ordinal))
                {
                    basis = candidate;
                    return true;
                }
            }

            basis = OmniLookRotationBasis.World;
            return false;
        }

        /// <summary>
        /// ドロップダウンのラベルから、保存すべき<see cref="OmniEditorSettings.ApproachStepRatio"/>
        /// （「1ノッチで残り距離を何倍にするか」の逆数、1を超える）を求めます。
        /// UI Toolkitの変更イベントはPanel未接続のテストでは発火しないため、往復ロジックを
        /// ここへ切り出してリフレクション無しでテストできるようにしています。
        /// </summary>
        internal static bool TryResolveApproachStepRatioFromLabel(string label, out float approachStepRatio)
        {
            approachStepRatio = 0f;
            int index = System.Array.FindIndex(ApproachShrinkPresets, preset => OmniL10n.Tr(preset.LabelKey) == label);
            if (index < 0)
            {
                return false;
            }

            approachStepRatio = 1f / ApproachShrinkPresets[index].RemainingFraction;
            return true;
        }

        /// <summary>
        /// 保存済みの<see cref="OmniEditorSettings.ApproachStepRatio"/>から、最も近いプリセットの
        /// ラベルを求めます（現在値に最も近い選択肢を出す、というProjectSettingsと同種のパターン）。
        /// </summary>
        internal static string ResolveApproachShrinkLabel(float approachStepRatio)
        {
            float remainingFraction = 1f / approachStepRatio;
            int bestIndex = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < ApproachShrinkPresets.Length; i++)
            {
                float diff = Mathf.Abs(ApproachShrinkPresets[i].RemainingFraction - remainingFraction);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIndex = i;
                }
            }

            return OmniL10n.Tr(ApproachShrinkPresets[bestIndex].LabelKey);
        }
    }
}
