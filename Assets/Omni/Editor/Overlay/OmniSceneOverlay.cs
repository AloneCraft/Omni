using System;
using System.Collections.Generic;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 各Scene ViewへOmniの簡易操作を追加するUI Toolkit Overlayです。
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
        internal const string GridXToggleName = "omni-grid-x";
        internal const string GridYToggleName = "omni-grid-y";
        internal const string GridZToggleName = "omni-grid-z";
        internal const string GridSpacingBaseFieldName = "omni-grid-spacing-base";
        internal const string StandardDisplayModeFieldName = "omni-standard-display-mode";
        internal const string RadialDisplayModeFieldName = "omni-radial-display-mode";
        internal const string RadialRenderingToggleName = "omni-radial-rendering";
        internal const string WarpPauseToggleName = "omni-warp-pause";
        internal const string ConnectionWireToggleName = "omni-connection-wire";
        internal const string ComparisonUnavailableLabelName = "omni-comparison-unavailable";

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

            var root = new VisualElement
            {
                name = "omni-overlay-root"
            };
            root.style.minWidth = 240.0f;
            root.style.paddingTop = 4.0f;
            root.style.paddingRight = 4.0f;
            root.style.paddingBottom = 4.0f;
            root.style.paddingLeft = 4.0f;

            var phaseLabel = new Label("Omni Scene Controls");
            phaseLabel.style.unityFontStyleAndWeight = FontStyle.Italic;
            phaseLabel.style.marginBottom = 4.0f;
            root.Add(phaseLabel);

            var sceneViewRadialLabel = new Label("Radial")
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 2.0f }
            };

            var warpCameraChoices = new List<string>();
            var warpCameraTargets = new List<Camera>();

            var warpCameraButton = new Button
            {
                name = WarpCameraFieldName,
                tooltip =
                    "何を中心に対数ワープするかを選びます。\n\n" +
                    "シーンビュー(放射) = このScene Viewカメラ自身が中心。\n\n" +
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
            var syncToggle = new Toggle("Sync to Camera")
            {
                name = SyncToggleName,
                value = state.SyncViewToCamera
            };
            var gridXToggle = new Toggle("Grid X")
            {
                name = GridXToggleName,
                value = state.ShowGridX,
                tooltip = "基準カメラのローカルYZ平面に格子点を配置し、各点を±X方向へ貫く" +
                    "長い線（剣山スタイル）を表示します。"
            };
            var gridYToggle = new Toggle("Grid Y")
            {
                name = GridYToggleName,
                value = state.ShowGridY,
                tooltip = "基準カメラのローカルXZ平面に格子点を配置し、各点を±Y方向へ貫く" +
                    "長い線（剣山スタイル）を表示します。"
            };
            var gridZToggle = new Toggle("Grid Z")
            {
                name = GridZToggleName,
                value = state.ShowGridZ,
                tooltip = "基準カメラのローカルXY平面に格子点を配置し、各点を±Z方向へ貫く" +
                    "長い線（剣山スタイル）を表示します。"
            };
            var gridSpacingBaseField = new EnumField("Grid Spacing Base", state.GridSpacingBase)
            {
                name = GridSpacingBaseFieldName,
                tooltip = "Grid X/Y/Zの間隔の基数を選択します（例: 4なら1m,4m,16m...の間隔で段階が" +
                    "大きいほど太い線になります）。"
            };

            // ── Standard / Radial 比較表示 ──
            var standardDisplayModeField = new EnumField("Standard", state.StandardDisplayMode)
            {
                name = StandardDisplayModeFieldName,
                tooltip = "変換前（ワープを一切適用しない位置）の表示方式です。\n" +
                    "None=非表示、Wireframe=ワイヤーフレーム、Shading=シェーディング済みプロキシメッシュ。"
            };
            var radialDisplayModeField = new EnumField("Radial", state.RadialDisplayMode)
            {
                name = RadialDisplayModeFieldName,
                tooltip = "変換後（実際にワープを適用した見た目）の表示方式です。\n" +
                    "None=非表示、Wireframe=ワイヤーフレーム、Shading=シェーディング済みプロキシメッシュ。"
            };
            var connectionWireToggle = new Toggle("Connection Wire")
            {
                name = ConnectionWireToggleName,
                value = state.ConnectionWireEnabled,
                tooltip = "ONで、Standard側とRadial側の頂点同士を接続線で表示します。"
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

                int index = LogicalWarpCameraSelection.FindSelectedIndex(resolved, warpCameraTargets);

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
                    bool useGameCamera = i > 0;
                    Camera target = warpCameraTargets[i];

                    menu.AddItem(
                        new GUIContent(warpCameraChoices[i]),
                        i == selected,
                        () =>
                        {
                            controller.SetWarpCamera(useGameCamera, target);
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
                SetControlVisible(syncToggle, showCameraBasisControls);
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

            var radialRenderingToggle = new Toggle("放射レンダリング")
            {
                name = RadialRenderingToggleName,
                value = state.RadialRenderingEnabled,
                tooltip = "この Scene View が対数ワープの中心を供給するかどうかです。\n" +
                          "OFF にすると、この View では恒等（圧縮なし）で描画されます。"
            };

            // マテリアルを差し替えずにワープだけを止めるスイッチ。
            // Shader.SetGlobal* と共有ランタイムインスタンスは構造的にグローバルなので、
            // ビューごとの一時停止は原理的に作れません。全ビューまとめて止まります。
            var warpPauseToggle = new Toggle("ワープ一時停止（全ビュー）")
            {
                name = WarpPauseToggleName,
                value = OmniWarpKillSwitch.IsPaused,
                tooltip = "マテリアルを差し替えずに、対数ワープだけを恒等へ落とします。\n" +
                          "シーンを変更しないので保存も不要で、Play 中でも効きます。\n" +
                          "Game View も含めて全部止まります。"
            };

            root.Add(sceneViewRadialLabel);
            root.Add(warpPauseToggle);
            root.Add(radialRenderingToggle);
            root.Add(warpCameraRow);
            root.Add(radialStatusLabel);
            root.Add(showRadialDriverToggle);
            root.Add(syncToggle);
            root.Add(gridXToggle);
            root.Add(gridYToggle);
            root.Add(gridZToggle);
            root.Add(gridSpacingBaseField);
            root.Add(standardDisplayModeField);
            root.Add(radialDisplayModeField);
            root.Add(connectionWireToggle);
            root.Add(comparisonUnavailableLabel);

            bool isRefreshing = false;

            void RefreshControls()
            {
                isRefreshing = true;

                try
                {
                    UpdateSceneViewRadialVisibility();
                    syncToggle.SetValueWithoutNotify(state.SyncViewToCamera);
                    gridXToggle.SetValueWithoutNotify(state.ShowGridX);
                    gridYToggle.SetValueWithoutNotify(state.ShowGridY);
                    gridZToggle.SetValueWithoutNotify(state.ShowGridZ);
                    gridSpacingBaseField.SetValueWithoutNotify(state.GridSpacingBase);
                    standardDisplayModeField.SetValueWithoutNotify(state.StandardDisplayMode);
                    radialDisplayModeField.SetValueWithoutNotify(state.RadialDisplayMode);
                    radialRenderingToggle.SetValueWithoutNotify(state.RadialRenderingEnabled);
                    warpPauseToggle.SetValueWithoutNotify(OmniWarpKillSwitch.IsPaused);
                    connectionWireToggle.SetValueWithoutNotify(state.ConnectionWireEnabled);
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
            syncToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetSyncViewToCamera(change.newValue);
                }
            });
            gridXToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetShowGridX(change.newValue);
                }
            });
            gridYToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetShowGridY(change.newValue);
                }
            });
            gridZToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetShowGridZ(change.newValue);
                }
            });
            gridSpacingBaseField.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetGridSpacingBase((OmniGridSpacingBase)change.newValue);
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
            radialRenderingToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    state.RadialRenderingEnabled = change.newValue;
                    SceneView.RepaintAll();
                }
            });
            warpPauseToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    // グローバルなので、他の Scene View のトグル表示も更新させる。
                    OmniWarpKillSwitch.IsPaused = change.newValue;
                }
            });
            connectionWireToggle.RegisterValueChangedCallback(change =>
            {
                if (!isRefreshing)
                {
                    controller.SetConnectionWireEnabled(change.newValue);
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
                    + FormatCurveLine(ScaleSpaceRadialSettings.FromDriver(activeDriver));
            }

            return "中心 = このScene Viewカメラ\n"
                + FormatCurveLine(
                    priority != null &&
                    priority.TryGetComponent(out RadialCamera sceneDriver) &&
                    sceneDriver.enabled
                        ? ScaleSpaceRadialSettings.FromDriver(sceneDriver)
                        : OmniEditorSettings.instance.DefaultRadialSettings);
        }

        /// <summary>
        /// Standard/Radial比較表示（Wireframe/Shading/Connection Wire）が現在描画されない場合に、
        /// その理由を短い文で返します。描画できる状態、またはすべて None で未使用なら空文字です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 判定は比較表示レンダラーの早期returnと同じ条件に揃えています。
        /// <b>Hierarchyの選択は条件に含めません</b> — 比較表示は選択と無関係に
        /// GPU がワープしている全対象を描くためです。選択が要るのは
        /// 「Standard も Radial も None で接続線だけ」という場合に限られます。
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

            // Standard も Radial も None のときだけは、選択中の接続線しか描けません。
            if (!standardActive && !radialActive && Selection.gameObjects.Length == 0)
            {
                return "⚠ Connection Wire だけを表示するには、Hierarchyでオブジェクトを選択してください。";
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

        private static string FormatCurveLine(in ScaleSpaceRadialSettings settings)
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
