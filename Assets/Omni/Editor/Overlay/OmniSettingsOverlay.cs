using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Localization;
using Omni;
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
    /// 描画経路・実座標圏（物体）・カリング全オフは以前「Omni Debug」にありましたが、
    /// 診断と設定が混在していたため、対話的コントロールだけをこちらへ移しました。
    /// </para>
    /// </summary>
    public sealed class OmniSettingsOverlay : UnityEditor.Overlays.Overlay
    {
        private const string ModeKey = "Omni.Debug.ProxyMode";
        private const string LimitKey = "Omni.Debug.ProxyLimit";
        private const string DisableCullingKey = "Omni.Debug.DisableCulling";

        /// <summary>全表示トグルのUI要素名です。テストから引くために公開しています。</summary>
        internal const string DisableCullingToggleName = "omni-settings-disable-culling";

        internal const string RenderPathFieldName = "omni-settings-render-path";
        internal const string PhysicalSafetyLimitFieldName = "omni-settings-physical-safety-limit";
        internal const string RadialNearClipFieldName = "omni-settings-radial-near-clip";
        internal const string RadialFarClipFieldName = "omni-settings-radial-far-clip";
        internal const string NearClipWarningLabelName = "omni-settings-near-clip-warning";
        internal const string GridFollowsCameraToggleName = "omni-settings-grid-follows-camera";
        internal const string GridScaleFieldName = "omni-settings-grid-scale";
        internal const string GridXAxisColorFieldName = "omni-settings-grid-x-axis-color";
        internal const string GridYAxisColorFieldName = "omni-settings-grid-y-axis-color";
        internal const string GridZAxisColorFieldName = "omni-settings-grid-z-axis-color";
        internal const string GridXAxisStrengthFieldName = "omni-settings-grid-x-axis-strength";
        internal const string GridYAxisStrengthFieldName = "omni-settings-grid-y-axis-strength";
        internal const string GridZAxisStrengthFieldName = "omni-settings-grid-z-axis-strength";
        internal const string GridShowPlaneXZToggleName = "omni-settings-grid-show-plane-xz";
        internal const string GridShowPlaneXYToggleName = "omni-settings-grid-show-plane-xy";
        internal const string GridShowPlaneYZToggleName = "omni-settings-grid-show-plane-yz";
        internal const string GridResetButtonName = "omni-settings-grid-reset";

        internal const string FlightSpeedBaseFieldName = "omni-settings-nav-flight-speed-base";
        internal const string FlightAutoSpeedSecondsFieldName = "omni-settings-nav-flight-auto-speed-seconds";
        internal const string FlightSpeedStepRatioFieldName = "omni-settings-nav-flight-speed-step-ratio";
        internal const string ApproachShrinkFieldName = "omni-settings-nav-approach-shrink";
        internal const string ApproachMinimumSurfaceDistanceFieldName =
            "omni-settings-nav-approach-minimum-surface-distance";
        internal const string NavigationScrollStepThresholdFieldName = "omni-settings-nav-scroll-step-threshold";
        internal const string NavigationScrollStepMaxPerEventFieldName = "omni-settings-nav-scroll-step-max-per-event";
        internal const string TrackballOrbitToggleName = "omni-settings-nav-trackball-orbit";
        internal const string LookInvertHorizontalToggleName = "omni-settings-nav-look-invert-horizontal";
        internal const string LookInvertVerticalToggleName = "omni-settings-nav-look-invert-vertical";

        /// <summary>
        /// 「接近の縮小率」ドロップダウンのプリセットです。値は「1ノッチで残り距離が縮む先の割合」
        /// （1未満）で、保存値<see cref="OmniEditorSettings.ApproachStepRatio"/>（「何倍にするか」の
        /// 逆数、1を超える）とは<c>ApproachStepRatio = 1.0 / RemainingFraction</c>で変換します。
        /// </summary>
        private static (string Label, float RemainingFraction)[] ApproachShrinkPresets => new[]
        {
            (OmniL10n.Tr("Reduce by 10%"), 0.9f),
            (OmniL10n.Tr("Reduce by 20%"), 0.8f),
            (OmniL10n.Tr("Reduce by 30% (default)"), 0.7f),
            (OmniL10n.Tr("Reduce by 50%"), 0.5f),
            (OmniL10n.Tr("Reduce by 70%"), 0.3f),
        };

        static OmniSettingsOverlay()
        {
            LogicalPhysicalSafety.Mode = (LogicalPhysicalSafetyMode)SessionState.GetInt(
                ModeKey, (int)LogicalPhysicalSafetyMode.Auto);
            LogicalPhysicalSafety.Limit = SessionState.GetFloat(
                LimitKey, LogicalPhysicalSafety.DefaultLimit);
            OmniCullingDebug.DisableCulling = SessionState.GetBool(DisableCullingKey, false);
        }

        /// <inheritdoc />
        public override VisualElement CreatePanelContent()
        {
            if (containerWindow is not SceneView sceneView)
            {
                return new SelectableLabel(OmniL10n.Tr("Omni Settings: Scene View is unavailable."));
            }

            return CreateContent(sceneView, () => sceneView.Repaint());
        }

        internal static VisualElement CreateContent(UnityEngine.Object owner, Action repaint)
        {
            var controller = new OmniSceneOverlayController(owner, repaint);
            OmniViewState state = controller.State;

            var root = new VisualElement { name = "omni-settings-root" };
            root.style.minWidth = 260.0f;
            root.style.paddingTop = 4.0f;
            root.style.paddingRight = 4.0f;
            root.style.paddingBottom = 4.0f;
            root.style.paddingLeft = 4.0f;

            Action refreshRenderPath = BuildRenderPathSection(root);
            Action refreshClipping = BuildClippingPlanesSection(root, state);
            Action refreshGrid = BuildGridSection(root, controller, state);
            Action refreshNavigation = BuildNavigationSection(root);

            void RefreshAll()
            {
                refreshRenderPath();
                refreshClipping();
                refreshGrid();
                refreshNavigation();
            }

            RefreshAll();

            controller.Changed -= RefreshAll;
            controller.Changed += RefreshAll;

            IVisualElementScheduledItem tick = root.schedule.Execute(RefreshAll).Every(250);
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                tick.Pause();
                controller.Changed -= RefreshAll;
            });
            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                controller.Changed -= RefreshAll;
                controller.Changed += RefreshAll;
                tick.Resume();
                RefreshAll();
            });

            return root;
        }

        /// <summary>
        /// 描画経路（Auto/常にプロキシ）・実座標圏（物体）・カリング全オフの3つです。
        /// 以前はOmni Debugにあった対話的コントロールで、値は共通の実行時状態
        /// （<see cref="LogicalPhysicalSafety"/>・<see cref="OmniCullingDebug"/>）を
        /// そのまま読み書きするため、Scene View単位の<see cref="OmniViewState"/>は使いません。
        /// </summary>
        private static Action BuildRenderPathSection(VisualElement root)
        {
            var modeField = new EnumField(OmniL10n.Tr("Render Path"), LogicalPhysicalSafety.Mode)
            {
                name = RenderPathFieldName,
                tooltip = OmniL10n.Tr(
                    "Auto uses the original Renderer only for targets whose full AABB is within the " +
                    "real-space extent (object). Always Proxy uses the bounded-render proxy even " +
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
            if (LogicalScalar.TryFromFloat(LogicalPhysicalSafety.Limit, out LogicalScalar initialLimit))
            {
                limitField.SetLogicalValueWithoutNotify(initialLimit);
            }
            var disableCullingToggle = new Toggle(OmniL10n.Tr("Disable All Culling"))
            {
                name = DisableCullingToggleName,
                value = OmniCullingDebug.DisableCulling,
                tooltip = OmniL10n.Tr(
                    "When ON, forces all Omni-originated culling and hiding to fail open, showing " +
                    "everything.\n" +
                    "This covers shell culling, cullingMatrix, Editor bounds, and compatibility " +
                    "hiding.\n" +
                    "The bounded-render proxy is kept (it is a drawing mechanism, not a hiding " +
                    "mechanism).\n" +
                    "This is session-only. It always resets to OFF when the Editor restarts."),
            };
            var disableCullingWarning = new SelectableLabel(
                OmniL10n.Tr("Culling disabled — not the normal appearance"));
            disableCullingWarning.style.color = new Color(1.0f, 0.55f, 0.2f);
            disableCullingWarning.style.whiteSpace = WhiteSpace.Normal;

            root.Add(modeField);
            root.Add(limitField);
            root.Add(disableCullingToggle);
            root.Add(disableCullingWarning);

            void ApplySettings()
            {
                SessionState.SetInt(ModeKey, (int)LogicalPhysicalSafety.Mode);
                SessionState.SetFloat(LimitKey, LogicalPhysicalSafety.Limit);
                SessionState.SetBool(DisableCullingKey, OmniCullingDebug.DisableCulling);
                RadialGlobalRenderSystem.MarkDirty();
                SceneView.RepaintAll();
            }

            modeField.RegisterValueChangedCallback(change =>
            {
                LogicalPhysicalSafety.Mode = (LogicalPhysicalSafetyMode)change.newValue;
                ApplySettings();
            });
            limitField.LogicalValueChanged += value =>
            {
                if (value.TryToFloat(out float limit))
                {
                    LogicalPhysicalSafety.Limit = limit;
                }
                ApplySettings();
            };
            disableCullingToggle.RegisterValueChangedCallback(change =>
            {
                OmniCullingDebug.DisableCulling = change.newValue;
                ApplySettings();
            });

            void Refresh()
            {
                modeField.SetValueWithoutNotify(LogicalPhysicalSafety.Mode);
                if (LogicalScalar.TryFromFloat(LogicalPhysicalSafety.Limit, out LogicalScalar logicalLimit))
                {
                    limitField.SetLogicalValueWithoutNotify(logicalLimit);
                }
                disableCullingToggle.SetValueWithoutNotify(OmniCullingDebug.DisableCulling);
                disableCullingWarning.style.display = OmniCullingDebug.DisableCulling
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }

            return Refresh;
        }

        /// <summary>
        /// このScene View自身のClipping Planes（論理）です。文言は
        /// <see cref="RadialCameraEditor"/>の同名UIとそのまま共有します（同じ概念に別の
        /// 説明文を書かないため）。自己中心モードでは<see cref="OmniEditorSettings"/>の値を
        /// 直接編集し、基準カメラ(Observer)モードではその参照カメラのRadialCameraが供給する
        /// 値を読み取り専用で表示します。
        /// </summary>
        private static Action BuildClippingPlanesSection(VisualElement root, OmniViewState state)
        {
            var header = new SelectableLabel(OmniL10n.Tr("Clipping Planes (Logical)"))
            {
                tooltip = RadialCameraEditor.k_ClippingPlanes.tooltip,
            };
            header.style.unityFontStyleAndWeight = FontStyle.Bold;

            // Logical距離はdoubleへ落とすと巨大・極小値を保持できないため、
            // 任意精度の10進文字列として編集します。
            var nearField = new OmniScientificLengthField(RadialCameraEditor.k_NearClip.text, false, false)
            {
                name = RadialNearClipFieldName,
                tooltip = RadialCameraEditor.k_NearClip.tooltip,
                isDelayed = true,
            };
            var farField = new OmniScientificLengthField(RadialCameraEditor.k_FarClip.text, false, false)
            {
                name = RadialFarClipFieldName,
                tooltip = RadialCameraEditor.k_FarClip.tooltip,
                isDelayed = true,
            };
            var referenceLabel = new SelectableLabel
            {
                style = { whiteSpace = WhiteSpace.Normal, fontSize = 10.0f },
            };
            var warningLabel = new SelectableLabel { name = NearClipWarningLabelName };
            warningLabel.style.whiteSpace = WhiteSpace.Normal;
            warningLabel.style.color = new Color(1.0f, 0.72f, 0.25f);

            root.Add(header);
            root.Add(nearField);
            root.Add(farField);
            root.Add(referenceLabel);
            root.Add(warningLabel);

            nearField.LogicalValueChanged += value =>
            {
                OmniEditorSettings.instance.RadialLogicalNearClip = value;
                Refresh();
            };
            farField.LogicalValueChanged += value =>
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = value;
                Refresh();
            };

            void Refresh()
            {
                bool isObserverMode = state != null && state.UseGameCameraAsWarpCenter;
                Camera reference = isObserverMode ? LogicalWarpCameraSelection.Resolve(state) : null;
                RadialCamera referenceDriver = null;
                if (reference != null)
                {
                    reference.TryGetComponent(out referenceDriver);
                }

                bool readOnly = isObserverMode;
                nearField.SetEnabled(!readOnly);
                farField.SetEnabled(!readOnly);

                LogicalScalar near;
                LogicalScalar far;
                if (readOnly && referenceDriver != null)
                {
                    near = referenceDriver.EffectiveNearClip;
                    far = referenceDriver.EffectiveFarClip;
                    referenceLabel.text = OmniL10n.Tr(
                        "Supplied by the reference camera '{0}'. To edit it, open that camera's Inspector.",
                        referenceDriver.name);
                }
                else
                {
                    near = OmniEditorSettings.instance.RadialLogicalNearClip;
                    far = OmniEditorSettings.instance.RadialLogicalFarClip;
                    referenceLabel.text = readOnly
                        ? OmniL10n.Tr("No valid RadialCamera was found on the reference camera.")
                        : string.Empty;
                }

                nearField.SetLogicalValueWithoutNotify(near);
                farField.SetLogicalValueWithoutNotify(far);

                if (!readOnly &&
                    !LogicalPrecisionValidation.TryGetPowerOfTwoExponent(
                        near, out _))
                {
                    warningLabel.text = OmniL10n.Tr("⚠ Near is not a power of two");
                    warningLabel.tooltip = OmniL10n.Tr(
                        "Near is not a power of two. Rounding error will enter the View Scale " +
                        "logarithm calculation.");
                    warningLabel.style.display = DisplayStyle.Flex;
                }
                else
                {
                    warningLabel.style.display = DisplayStyle.None;
                }
            }

            return Refresh;
        }

        /// <summary>
        /// 平面の表示・色・強さを含む、標準・対数Scene Viewで共有するグリッド設定11個です。
        /// 以前はOmni Navigatorにありましたが、平行投影でも<c>DrawFixedGrid</c>は走るのに
        /// 操作UIが無いという非対称があったため、独立Overlayへ移して解消しています。
        /// </summary>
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
            var gridShowPlaneYZToggle = new Toggle(OmniL10n.Tr("Show YZ Plane"))
            {
                name = GridShowPlaneYZToggleName,
                value = state.GridShowPlaneYZ,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where X is constant (normal is the X axis). Drawn in the X-axis color.")
            };
            var gridShowPlaneXZToggle = new Toggle(OmniL10n.Tr("Show XZ Plane"))
            {
                name = GridShowPlaneXZToggleName,
                value = state.GridShowPlaneXZ,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where Y is constant (normal is the Y axis). Drawn in the Y-axis color.")
            };
            var gridShowPlaneXYToggle = new Toggle(OmniL10n.Tr("Show XY Plane"))
            {
                name = GridShowPlaneXYToggleName,
                value = state.GridShowPlaneXY,
                tooltip = OmniL10n.Tr(
                    "The grid for the plane where Z is constant (normal is the Z axis). Drawn in the Z-axis color.")
            };
            var gridXAxisColorField = new ColorField(OmniL10n.Tr("YZ Plane Color"))
            {
                name = GridXAxisColorFieldName,
                value = state.GridXAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color for the YZ plane. Its normal is the X axis, so it uses the X-axis color.")
            };
            var gridYAxisColorField = new ColorField(OmniL10n.Tr("XZ Plane Color"))
            {
                name = GridYAxisColorFieldName,
                value = state.GridYAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color for the XZ plane. Its normal is the Y axis, so it uses the Y-axis color.")
            };
            var gridZAxisColorField = new ColorField(OmniL10n.Tr("XY Plane Color"))
            {
                name = GridZAxisColorFieldName,
                value = state.GridZAxisColor,
                showEyeDropper = true,
                tooltip = OmniL10n.Tr(
                    "The grid color for the XY plane. Its normal is the Z axis, so it uses the Z-axis color.")
            };
            var gridXAxisStrengthField = new Slider(OmniL10n.Tr("YZ Plane Strength"), 0.0f, 1.0f)
            {
                name = GridXAxisStrengthFieldName,
                value = state.GridXAxisStrength,
                showInputField = true,
                tooltip = OmniL10n.Tr(
                    "The opacity of the YZ plane's major lines. Minor lines are this multiplied by the minor-line ratio.")
            };
            var gridYAxisStrengthField = new Slider(OmniL10n.Tr("XZ Plane Strength"), 0.0f, 1.0f)
            {
                name = GridYAxisStrengthFieldName,
                value = state.GridYAxisStrength,
                showInputField = true,
                tooltip = OmniL10n.Tr(
                    "The opacity of the XZ plane's major lines. Minor lines are this multiplied by the minor-line ratio.")
            };
            var gridZAxisStrengthField = new Slider(OmniL10n.Tr("XY Plane Strength"), 0.0f, 1.0f)
            {
                name = GridZAxisStrengthFieldName,
                value = state.GridZAxisStrength,
                showInputField = true,
                tooltip = OmniL10n.Tr(
                    "The opacity of the XY plane's major lines. Minor lines are this multiplied by the minor-line ratio.")
            };
            var resetButton = new Button
            {
                name = GridResetButtonName,
                text = OmniL10n.Tr("Reset Grid to Defaults"),
                tooltip = OmniL10n.Tr("Resets the plane visibility, colors, and strengths all to their defaults."),
            };

            root.Add(header);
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
                    gridXAxisStrengthField.SetValueWithoutNotify(state.GridXAxisStrength);
                    gridYAxisStrengthField.SetValueWithoutNotify(state.GridYAxisStrength);
                    gridZAxisStrengthField.SetValueWithoutNotify(state.GridZAxisStrength);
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
            gridXAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridXAxisStrength(change.newValue); }
            });
            gridYAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridYAxisStrength(change.newValue); }
            });
            gridZAxisStrengthField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing) { controller.SetGridZAxisStrength(change.newValue); }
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
                controller.SetGridXAxisStrength(OmniEditorSpatialBoundary.DefaultGridStrength);
                controller.SetGridYAxisStrength(OmniEditorSpatialBoundary.DefaultGridStrength);
                controller.SetGridZAxisStrength(OmniEditorSpatialBoundary.DefaultGridStrength);
                Refresh();
            };

            return Refresh;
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
                    "Flight speed (RMB+WASD) follows the distance to the selected target. " +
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
                approachShrinkLabels.Add(ApproachShrinkPresets[i].Label);
            }

            var approachShrinkField = new DropdownField(OmniL10n.Tr("Approach Shrink Ratio"), approachShrinkLabels, 0)
            {
                name = ApproachShrinkFieldName,
                tooltip = OmniL10n.Tr(
                    "The fraction the remaining distance shrinks to per wheel notch. The default is " +
                    "reduce by 30% (70% remains)."),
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
            flightSpeedBaseField.LogicalValueChanged += value =>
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
            approachMinimumSurfaceDistanceField.LogicalValueChanged += value =>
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
                flightSpeedBaseField.SetLogicalValueWithoutNotify(settings.FlightSpeedBase);
                flightSpeedStepRatioField.SetValueWithoutNotify(settings.FlightSpeedStepRatio);

                approachShrinkField.SetValueWithoutNotify(
                    ResolveApproachShrinkLabel(settings.ApproachStepRatio));
                approachMinimumSurfaceDistanceField.SetLogicalValueWithoutNotify(
                    settings.ApproachMinimumSurfaceDistance);
                scrollThresholdField.SetValueWithoutNotify(settings.NavigationScrollStepThreshold);
                scrollMaxPerEventField.SetValueWithoutNotify(settings.NavigationScrollStepMaxPerEvent);
                lookInvertHorizontalToggle.SetValueWithoutNotify(settings.LookInvertHorizontal);
                lookInvertVerticalToggle.SetValueWithoutNotify(settings.LookInvertVertical);
            }

            return Refresh;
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
            int index = System.Array.FindIndex(ApproachShrinkPresets, preset => preset.Label == label);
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

            return ApproachShrinkPresets[bestIndex].Label;
        }
    }
}
