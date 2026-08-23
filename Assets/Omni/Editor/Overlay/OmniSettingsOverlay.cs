using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// たまにしか触らない設定をまとめたScene View Overlayです。
    /// <para>
    /// 常時表示の「Omni Navigator」（座標・角度・Nav状態など操作系）、読み取り専用の
    /// 「Omni Debug」（診断系）とは役割を分け、こちらは対話的なコントロールだけを持ちます。
    /// 描画経路・実座標圏（物体）・カリング全オフは以前「Omni Debug」にありましたが、
    /// 診断と設定が混在していたため、対話的コントロールだけをこちらへ移しました。
    /// </para>
    /// </summary>
    [UnityEditor.Overlays.OverlayAttribute(
        typeof(SceneView), "Omni.SettingsOverlay", "Omni Settings", false)]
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
        internal const string FlightSpeedStepRatioFieldName = "omni-settings-nav-flight-speed-step-ratio";
        internal const string ApproachShrinkFieldName = "omni-settings-nav-approach-shrink";
        internal const string NavigationScrollStepThresholdFieldName = "omni-settings-nav-scroll-step-threshold";
        internal const string NavigationScrollStepMaxPerEventFieldName = "omni-settings-nav-scroll-step-max-per-event";
        internal const string TrackballOrbitToggleName = "omni-settings-nav-trackball-orbit";

        /// <summary>
        /// 「接近の縮小率」ドロップダウンのプリセットです。値は「1ノッチで残り距離が縮む先の割合」
        /// （1未満）で、保存値<see cref="OmniEditorSettings.ApproachStepRatio"/>（「何倍にするか」の
        /// 逆数、1を超える）とは<c>ApproachStepRatio = 1.0 / RemainingFraction</c>で変換します。
        /// </summary>
        private static readonly (string Label, double RemainingFraction)[] ApproachShrinkPresets =
        {
            ("10%詰める", 0.9),
            ("20%詰める", 0.8),
            ("30%詰める（既定）", 0.7),
            ("50%詰める", 0.5),
            ("70%詰める", 0.3),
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
                return new SelectableLabel("Omni Settings: Scene View is unavailable.");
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
            var modeField = new EnumField("描画経路", LogicalPhysicalSafety.Mode)
            {
                name = RenderPathFieldName,
                tooltip = "Autoは全AABBが実座標圏（物体）内の対象だけ元Rendererを使います。" +
                    "常にプロキシは実座標圏（物体）内も有限描画プロキシを使います。",
            };
            var limitField = new FloatField("実座標圏（物体） (m)")
            {
                name = PhysicalSafetyLimitFieldName,
                value = LogicalPhysicalSafety.Limit,
                tooltip = "MeshアセットBoundsを含む全AABBの±しきい値です。ヒステリシスはありません。\n" +
                    "対数(Radial)/基準カメラモードのカメラ物理ピボット上限（実座標圏（視点））とは別の値です。",
            };
            var disableCullingToggle = new Toggle("カリング全オフ（全表示）")
            {
                name = DisableCullingToggleName,
                value = OmniCullingDebug.DisableCulling,
                tooltip = "ONでOmni由来のカリングと非表示を全てfail-openへ倒し、すべて表示します。\n" +
                    "シェルカリング、cullingMatrix、Editor境界、互換性非表示が対象です。\n" +
                    "有限描画プロキシは維持します（隠す仕組みではなく描く仕組みのため）。\n" +
                    "セッション限定です。Editorを再起動すると必ずOFFへ戻ります。",
            };
            var disableCullingWarning = new SelectableLabel("カリング全オフ中：本来の見え方ではありません");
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
            limitField.RegisterValueChangedCallback(change =>
            {
                LogicalPhysicalSafety.Limit = change.newValue;
                limitField.SetValueWithoutNotify(LogicalPhysicalSafety.Limit);
                ApplySettings();
            });
            disableCullingToggle.RegisterValueChangedCallback(change =>
            {
                OmniCullingDebug.DisableCulling = change.newValue;
                ApplySettings();
            });

            void Refresh()
            {
                modeField.SetValueWithoutNotify(LogicalPhysicalSafety.Mode);
                limitField.SetValueWithoutNotify(LogicalPhysicalSafety.Limit);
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
            var header = new SelectableLabel("Clipping Planes（論理）")
            {
                tooltip = RadialCameraEditor.k_ClippingPlanes.tooltip,
            };
            header.style.unityFontStyleAndWeight = FontStyle.Bold;

            var nearField = new DoubleField(RadialCameraEditor.k_NearClip.text)
            {
                name = RadialNearClipFieldName,
                tooltip = RadialCameraEditor.k_NearClip.tooltip,
                isDelayed = true,
            };
            var farField = new DoubleField(RadialCameraEditor.k_FarClip.text)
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

            nearField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.RadialLogicalNearClip = change.newValue;
                Refresh();
            });
            farField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = change.newValue;
                Refresh();
            });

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

                double near;
                double far;
                if (readOnly && referenceDriver != null)
                {
                    near = referenceDriver.nearClip;
                    far = referenceDriver.farClip;
                    referenceLabel.text =
                        $"基準カメラ「{referenceDriver.name}」が供給しています。" +
                        "編集するにはこのカメラのInspectorを開いてください。";
                }
                else
                {
                    near = OmniEditorSettings.instance.RadialLogicalNearClip;
                    far = OmniEditorSettings.instance.RadialLogicalFarClip;
                    referenceLabel.text = readOnly
                        ? "基準カメラに有効なRadialCameraが見つかりません。"
                        : string.Empty;
                }

                nearField.SetValueWithoutNotify(near);
                farField.SetValueWithoutNotify(far);

                if (!readOnly && !LogicalPrecisionValidation.TryGetExactLog2(near, out double _))
                {
                    warningLabel.text =
                        "⚠ Nearが2の冪ではありません。View Scaleの対数計算に丸め誤差が乗ります。";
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
            var header = new SelectableLabel("グリッド") { style = { unityFontStyleAndWeight = FontStyle.Bold } };

            var gridFollowsCameraToggle = new Toggle("グリッドをカメラ追従")
            {
                name = GridFollowsCameraToggleName,
                value = state.GridFollowsCamera,
                tooltip = "OFFで、格子の3平面を原点(X=0/Y=0/Z=0)に固定します。\n" +
                    "ONで、3平面をカメラ位置の格子刻みへスナップして追従させます。\n" +
                    "原点から遠く離れても画面に格子が残ります。"
            };
            int maximumGridScaleExponent = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
            var gridScaleField = new SliderInt("グリッド基準 (10^n m)", -4, maximumGridScaleExponent)
            {
                name = GridScaleFieldName,
                value = Mathf.Clamp(state.GridScaleExponent, -4, maximumGridScaleExponent),
                showInputField = true,
                tooltip = "格子1マスの基準サイズを10のnで指定します（下限であって上書きではありません）。\n" +
                    "ここから画面上の見かけ間隔に応じて10の冪（10/100/1000…倍）で間引きます。"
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
            var resetButton = new Button
            {
                name = GridResetButtonName,
                text = "グリッドを既定へ戻す",
                tooltip = "平面の表示・色・強さを全て既定値へ戻します。",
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
            var header = new SelectableLabel("Scene View 独自ナビゲーション")
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold },
            };
            var helpBox = new HelpBox(
                "自由飛行(RMB+WASD)の速度は完全手動です。距離や対象には依存しません。" +
                "ホイール単独は選択中の対象（無選択ならpivot）へ、表面までの残り距離に" +
                "比例して接近・後退します。",
                HelpBoxMessageType.Info);

            var flightSpeedBaseField = new DoubleField("基準速度")
            {
                name = FlightSpeedBaseFieldName,
                tooltip = "速度段0のときの自由飛行速度です (m/s)。",
                isDelayed = true,
            };
            var flightSpeedStepRatioField = new DoubleField("飛行速度の段比率")
            {
                name = FlightSpeedStepRatioFieldName,
                tooltip = "RMB+ホイール1段あたりの倍率です。段数に上限はありません。",
                isDelayed = true,
            };
            var approachShrinkLabels = new List<string>(ApproachShrinkPresets.Length);
            for (int i = 0; i < ApproachShrinkPresets.Length; i++)
            {
                approachShrinkLabels.Add(ApproachShrinkPresets[i].Label);
            }

            var approachShrinkField = new DropdownField("接近の縮小率", approachShrinkLabels, 0)
            {
                name = ApproachShrinkFieldName,
                tooltip = "ホイール1ノッチで残り距離が縮む先の割合です。既定は30%詰める（70%残る）。",
            };
            var scrollThresholdField = new DoubleField("ホイール感度")
            {
                name = NavigationScrollStepThresholdFieldName,
                tooltip = "ホイールのdelta.yがこの値を跨ぐたびに1段進みます。",
                isDelayed = true,
            };
            var trackballOrbitToggle = new Toggle("Trackball Orbit")
            {
                name = TrackballOrbitToggleName,
                tooltip = "Alt+左ドラッグをBlender風の完全Trackball Orbitで処理します。",
            };
            var scrollMaxPerEventField = new IntegerField("1回で進む段数の上限")
            {
                name = NavigationScrollStepMaxPerEventFieldName,
                tooltip = "ホイールの高速スピンで1フレームに桁違いの段数が進むのを防ぎます。",
                isDelayed = true,
            };

            root.Add(header);
            root.Add(helpBox);
            root.Add(flightSpeedBaseField);
            root.Add(flightSpeedStepRatioField);
            root.Add(approachShrinkField);
            root.Add(scrollThresholdField);
            root.Add(scrollMaxPerEventField);
            root.Add(trackballOrbitToggle);

            flightSpeedBaseField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.FlightSpeedBase = change.newValue;
                Refresh();
            });
            flightSpeedStepRatioField.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.FlightSpeedStepRatio = change.newValue;
                Refresh();
            });
            approachShrinkField.RegisterValueChangedCallback(change =>
            {
                if (TryResolveApproachStepRatioFromLabel(change.newValue, out double ratio))
                {
                    OmniEditorSettings.instance.ApproachStepRatio = ratio;
                }

                Refresh();
            });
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
            trackballOrbitToggle.RegisterValueChangedCallback(change =>
            {
                OmniEditorSettings.instance.TrackballOrbitEnabled = change.newValue;
                Refresh();
            });

            void Refresh()
            {
                OmniEditorSettings settings = OmniEditorSettings.instance;
                flightSpeedBaseField.SetValueWithoutNotify(settings.FlightSpeedBase);
                flightSpeedStepRatioField.SetValueWithoutNotify(settings.FlightSpeedStepRatio);

                approachShrinkField.SetValueWithoutNotify(
                    ResolveApproachShrinkLabel(settings.ApproachStepRatio));
                scrollThresholdField.SetValueWithoutNotify(settings.NavigationScrollStepThreshold);
                scrollMaxPerEventField.SetValueWithoutNotify(settings.NavigationScrollStepMaxPerEvent);
                trackballOrbitToggle.SetValueWithoutNotify(settings.TrackballOrbitEnabled);
            }

            return Refresh;
        }

        /// <summary>
        /// ドロップダウンのラベルから、保存すべき<see cref="OmniEditorSettings.ApproachStepRatio"/>
        /// （「1ノッチで残り距離を何倍にするか」の逆数、1を超える）を求めます。
        /// UI Toolkitの変更イベントはPanel未接続のテストでは発火しないため、往復ロジックを
        /// ここへ切り出してリフレクション無しでテストできるようにしています。
        /// </summary>
        internal static bool TryResolveApproachStepRatioFromLabel(string label, out double approachStepRatio)
        {
            approachStepRatio = 0.0;
            int index = System.Array.FindIndex(ApproachShrinkPresets, preset => preset.Label == label);
            if (index < 0)
            {
                return false;
            }

            approachStepRatio = 1.0 / ApproachShrinkPresets[index].RemainingFraction;
            return true;
        }

        /// <summary>
        /// 保存済みの<see cref="OmniEditorSettings.ApproachStepRatio"/>から、最も近いプリセットの
        /// ラベルを求めます（現在値に最も近い選択肢を出す、というProjectSettingsと同種のパターン）。
        /// </summary>
        internal static string ResolveApproachShrinkLabel(double approachStepRatio)
        {
            double remainingFraction = 1.0 / approachStepRatio;
            int bestIndex = 0;
            double bestDiff = double.MaxValue;
            for (int i = 0; i < ApproachShrinkPresets.Length; i++)
            {
                double diff = System.Math.Abs(ApproachShrinkPresets[i].RemainingFraction - remainingFraction);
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
