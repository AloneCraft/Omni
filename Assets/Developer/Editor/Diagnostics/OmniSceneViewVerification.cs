using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// <b>実際のScene Viewを駆動して</b>ナビゲーションの不変条件を検証します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// EditModeテストでは検証しきれない領域を埋めるためのものです。ヘッドレスに生成した
    /// <see cref="SceneView"/>は<see cref="Omni.Logical.SceneViewViewportController.UsesVirtualViewport(SceneView)"/>
    /// がfalseになり、安全上限が実機の250,000mではなく2,500mになるうえ、
    /// <c>camera.transform.position</c>がUnityの実描画サイクル抜きには更新されません
    /// （本プロジェクトで繰り返し踏んだ制約）。ここでは生きているScene Viewをそのまま使い、
    /// 描画サイクルを回しながら観測します。
    /// </para>
    /// <para>
    /// <b>テレポートの判定は「要求した論理位置」と「読み直した論理位置」の差</b>で行います。
    /// 症状の言葉（飛ぶ・戻る）ではなく、入出力の不一致という検証可能な形へ落としています。
    /// </para>
    /// <para>
    /// 検証の前後でScene Viewの視点は元へ戻します。
    /// </para>
    /// </remarks>
    public static class OmniSceneViewVerification
    {
        /// <summary>
        /// 保存Sceneを変更せず、診断用Scene Viewを決定的な論理Pivotへ初期化します。
        /// </summary>
        public static bool TryConfigureViewForAutomation(
            SceneView sceneView,
            Vector3 logicalCenter,
            float physicalSize,
            Quaternion rotation,
            out string failure)
        {
            failure = string.Empty;
            if (sceneView == null || sceneView.camera == null ||
                !Omni.Logical.Scalar.TryFromFloat(logicalCenter.x, out Omni.Logical.Scalar centerX) ||
                !Omni.Logical.Scalar.TryFromFloat(logicalCenter.y, out Omni.Logical.Scalar centerY) ||
                !Omni.Logical.Scalar.TryFromFloat(logicalCenter.z, out Omni.Logical.Scalar centerZ))
            {
                failure = "Scene View or logical center is invalid.";
                return false;
            }

            Omni.Logical.Position3 logicalPivot = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(centerX, centerY, centerZ));
            sceneView.in2DMode = false;
            sceneView.orthographic = false;
            sceneView.rotation = rotation;
            if (!Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    sceneView, logicalPivot, physicalSize))
            {
                failure = "The logical Scene View controller rejected the requested view.";
                return false;
            }

            // 補間を残すと、最初のGPU captureだけ前Sceneの姿勢になります。
            sceneView.LookAt(
                sceneView.pivot,
                rotation,
                sceneView.size,
                false,
                true);
            return true;
        }

        /// <summary>巨大座標をfloatへ落とさず、Scene ViewのLogical eyeを直接移動します。</summary>
        public static bool TryMoveLogicalCameraForAutomation(
            SceneView sceneView,
            in Omni.Logical.Position3 logicalCameraPosition,
            Quaternion rotation,
            out string failure)
        {
            failure = string.Empty;
            if (sceneView == null || sceneView.camera == null ||
                !Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView,
                    logicalCameraPosition,
                    rotation))
            {
                failure = "The logical Scene View controller rejected the camera position.";
                return false;
            }

            return true;
        }

        public static string DescribeNavigationState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            UnityEngine.Object activeSelection = Selection.activeObject;
            bool selectionTargetResolved =
                OmniApproachDriver.TryResolveNavigationTarget(
                    activeSelection, out OmniNavigationTarget selectionTarget);
            bool selectionAnchorResolved = false;
            OmniNavigationAnchor selectionAnchor = default;
            if (sceneView != null && activeSelection != null)
            {
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
                selectionAnchorResolved = OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                    sceneView,
                    viewState,
                    activeSelection,
                    OmniNavigationAnchorSource.ActiveSelection,
                    out selectionAnchor);
            }
            bool selectionAnchorVisible = selectionAnchorResolved &&
                sceneView?.camera != null &&
                selectionAnchor.GuiPosition.x >= 0.0f &&
                selectionAnchor.GuiPosition.x <= sceneView.camera.pixelWidth &&
                selectionAnchor.GuiPosition.y >= 0.0f &&
                selectionAnchor.GuiPosition.y <= sceneView.camera.pixelHeight &&
                selectionAnchor.MappedDepth > 0.0f;
            (int pose, int mpb, int bounds, int precise) =
                RadialGlobalRenderSystem.LastCameraWork;
            (int mesh, int skinned, int line, int particle, int other) =
                RadialGlobalRenderSystem.PreciseTargetTypeCounts;
            (int drawable, int missingFilter, int missingMesh, int emptyMesh) =
                RadialGlobalRenderSystem.PreciseMeshDrawableCounts;
            (int hidden, int rigid, int forceOff, int disabled, int inactive) =
                RadialGlobalRenderSystem.PreciseTargetStateCounts;
            return
                $"navigatorOverlay={(OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView) ? 1 : 0)}, " +
                $"focusedSceneView={(ReferenceEquals(EditorWindow.focusedWindow, sceneView) ? 1 : 0)}, " +
                $"viewTool={Tools.viewTool}, " +
                $"brgResidents={RadialSceneBatchRendererService.ResidentInstanceCount}, " +
                $"brgOwned={RadialSceneBatchRendererService.OwnedRendererCountForDiagnostics}, " +
                $"brgDriver={(RadialSceneBatchRendererService.DriverPresentForDiagnostics ? 1 : 0)}, " +
                $"brgRebuildPending={(RadialSceneBatchRendererService.RebuildRequestedForDiagnostics ? 1 : 0)}, " +
                $"brgShuttingDown={(RadialSceneBatchRendererService.ShuttingDownForDiagnostics ? 1 : 0)}, " +
                $"brgManifest={(RadialSceneBatchRendererService.EditorManifestPresentForDiagnostics ? 1 : 0)}, " +
                $"warpExcluded={RadialGlobalRenderSystem.WarpExcludedTargetCount}, " +
                $"excludedLegacyOverlap={RadialGlobalRenderSystem.WarpExcludedLegacyOverlapCount}, " +
                $"legacyFast={RadialGlobalRenderSystem.FastUnityTransformTargetCount}, " +
                $"legacyPrecise={RadialGlobalRenderSystem.PreciseTargetCount}, " +
                $"legacyPreciseTmp={RadialGlobalRenderSystem.PreciseTextMeshProTargetCount}, " +
                $"legacyPreciseTypes={mesh}/{skinned}/{line}/{particle}/{other}, " +
                $"legacyPreciseMesh={drawable}/{missingFilter}/{missingMesh}/{emptyMesh}, " +
                $"legacyPreciseState={hidden}/{rigid}/{forceOff}/{disabled}/{inactive}, " +
                $"legacyPreciseBrg={DescribePreciseBrgEligibility()}, " +
                $"legacySharedBounds={RadialGlobalRenderSystem.SharedUnityTransformBoundsTargetCount}, " +
                $"selectionType={(activeSelection != null ? activeSelection.GetType().FullName : "<none>")}, " +
                $"selectionName={(activeSelection != null ? activeSelection.name : "<none>")}, " +
                $"selectionTarget={(selectionTargetResolved ? 1 : 0)}, " +
                $"selectionDiameter={(selectionTargetResolved ? selectionTarget.Diameter.ToString() : "n/a")}, " +
                $"selectionAnchor={(selectionAnchorResolved ? 1 : 0)}, " +
                $"selectionAnchorVisible={(selectionAnchorVisible ? 1 : 0)}, " +
                $"selectionGui={(selectionAnchorResolved ? $"{selectionAnchor.GuiPosition.x:F1}/{selectionAnchor.GuiPosition.y:F1}" : "n/a")}, " +
                $"selectionDepth={(selectionAnchorResolved ? selectionAnchor.MappedDepth.ToString("R", CultureInfo.InvariantCulture) : "n/a")}, " +
                $"cameraPixels={(sceneView?.camera != null ? $"{sceneView.camera.pixelWidth}/{sceneView.camera.pixelHeight}" : "n/a")}, " +
                $"lastCameraWork={pose}/{mpb}/{bounds}/{precise}";
        }

        private static string DescribePreciseBrgEligibility()
        {
            int eligible = 0;
            int explicitlyUnregistered = 0;
            int hidden = 0;
            int invalidScene = 0;
            int preview = 0;
            MeshRenderer[] renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Include);
            foreach (MeshRenderer renderer in renderers)
            {
                if (!RadialGlobalRenderSystem.IsPreciseTarget(renderer))
                {
                    continue;
                }

                if (renderer == null || renderer.gameObject == null ||
                    !renderer.gameObject.scene.IsValid() ||
                    !renderer.gameObject.scene.isLoaded)
                {
                    invalidScene++;
                    continue;
                }

                if (EditorSceneManager.IsPreviewScene(renderer.gameObject.scene))
                {
                    preview++;
                    continue;
                }

                if (RadialBatchRendererRegistry.IsExplicitlyUnregistered(renderer))
                {
                    explicitlyUnregistered++;
                    continue;
                }

                bool hiddenHierarchy = false;
                for (Transform current = renderer.transform;
                     current != null;
                     current = current.parent)
                {
                    HideFlags flags = current.gameObject.hideFlags | current.hideFlags;
                    if ((flags & (HideFlags.DontSaveInEditor |
                                  HideFlags.HideAndDontSave)) == 0)
                    {
                        continue;
                    }

                    hiddenHierarchy = true;
                    break;
                }

                if (hiddenHierarchy)
                {
                    hidden++;
                }
                else
                {
                    eligible++;
                }
            }

            return $"{eligible}/{explicitlyUnregistered}/{hidden}/{invalidScene}/{preview}";
        }

        /// <summary>
        /// 現在のScene Viewカメラについて、レンダーパイプラインが実際に使うのと同じ経路
        /// （<see cref="RadialGlobalRenderSystem.SceneViewDriverProvider"/>）で対数ワープが
        /// 有効かどうかを解決します。Omniオーバーレイの表示/非表示（<c>OverlayHidden</c>）が
        /// 対数レンダリングの有効/無効へ正しく反映されているかを、自動化から確認するためです。
        /// </summary>
        public static string DescribeRadialWarpState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            Func<Camera, RadialWarpSource> provider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            RadialWarpSource source = provider != null
                ? provider(sceneView.camera)
                : default;
            Camera selected = Omni.Logical.WarpCameraSelection.Resolve(state);

            return $"overlayHidden={(state.OverlayHidden ? 1 : 0)}, " +
                $"exploreFromSceneView={(state.ExploreFromSceneView ? 1 : 0)}, " +
                $"sceneViewMode={state.SceneViewMode}, " +
                $"selected={(selected != null ? selected.name : "none")}, " +
                $"hasDriver={(source.HasDriver ? 1 : 0)}, " +
                $"selfCentered={(source.IsSelfCentered ? 1 : 0)}";
        }

        /// <summary>
        /// 現在のScene Viewへ優先順位先頭のRadialCameraを一時選択し、探索/観察を設定します。
        /// 受入自動化専用で、呼び出し側はacceptance-stateを使って元状態へ復元します。
        /// </summary>
        public static string ConfigureRadialModeForVerification(bool exploreFromSceneView)
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            var choices = new List<string>();
            var cameras = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);
            if (cameras.Count < 2 || cameras[1] == null)
            {
                throw new InvalidOperationException(
                    "A selectable RadialCamera is required for Scene View verification.");
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            state.WarpCameraOverride = cameras[1];
            state.ExploreFromSceneView = exploreFromSceneView;
            state.OverlayHidden = false;
            sceneView.Repaint();
            return DescribeRadialWarpState();
        }

        /// <summary>
        /// Overlayの「設定元カメラへ視点を合わせる」と同じ一回限りの要求を、実Scene Viewへ発行します。
        /// GPU画像検証で前Sceneの空の視点を誤って撮影しないための自動化入口です。
        /// </summary>
        public static string RequestViewSyncToRadialSourceForVerification()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state.WarpCameraOverride == null)
            {
                throw new InvalidOperationException(
                    "A RadialCamera source must be selected before synchronizing the Scene View.");
            }

            state.PendingViewSync = true;
            state.OverlayHidden = false;
            sceneView.Repaint();
            return "Scene View source-camera synchronization requested.";
        }

        /// <summary>
        /// ReflectionProbesの設定元Cameraと比較対象を同時に見渡す外部Scene Viewを構成します。
        /// Camera中心と対象中心の間を斜めから見るため、物理位置と対数位置の距離関係を観測できます。
        /// </summary>
        public static string ConfigureReflectionComparisonOverviewForVerification()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.name != "ReflectionProbes")
            {
                throw new InvalidOperationException(
                    "ReflectionProbes must be the active loaded Scene.");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            Vector3 target = new(0f, 1.5f, -3f);
            Vector3 eye = new(18f, 12f, -22f);
            Quaternion rotation = Quaternion.LookRotation((target - eye).normalized, Vector3.up);
            if (!TryConfigureViewForAutomation(
                    sceneView,
                    target,
                    18f,
                    rotation,
                    out string failure))
            {
                throw new InvalidOperationException(failure);
            }

            if (!Omni.Logical.Scalar.TryFromFloat(eye.x, out Omni.Logical.Scalar eyeX) ||
                !Omni.Logical.Scalar.TryFromFloat(eye.y, out Omni.Logical.Scalar eyeY) ||
                !Omni.Logical.Scalar.TryFromFloat(eye.z, out Omni.Logical.Scalar eyeZ))
            {
                throw new InvalidOperationException("ReflectionProbes overview eye is invalid.");
            }

            var logicalEye = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(eyeX, eyeY, eyeZ));
            if (!TryMoveLogicalCameraForAutomation(
                    sceneView,
                    in logicalEye,
                    rotation,
                    out failure))
            {
                throw new InvalidOperationException(failure);
            }

            sceneView.Repaint();
            return "ReflectionProbes comparison overview configured.";
        }

        /// <summary>受入検証で一時選択した設定元を解除します。探索/観察状態は保持します。</summary>
        public static string ClearRadialSourceForVerification()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            state.WarpCameraOverride = null;
            sceneView.Repaint();
            return DescribeRadialWarpState();
        }

        /// <summary>
        /// 直近のScene View Repaintで、グリッドがどの経路で描かれたかを報告します。
        /// </summary>
        /// <remarks>
        /// グリッドにはGPU深度経路とCPUフォールバック経路があり、GPU経路にはさらに
        /// 固定グリッドキャッシュの再生と完全提出があります。画面を見ただけではどれを
        /// 通ったか区別できないため、欠落や二重描画の切り分けにはこの値が必要です。
        /// </remarks>
        public static string DescribeGridSubmissionState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            Omni.Editor.Viewport.OmniEditorSpatialBoundary.GetLastGridSubmissionDiagnosticsForTesting(
                out int lineCount,
                out int quadCount,
                out bool fixedGridCacheHit);
            var result = new StringBuilder(256);
            result.Append("gridLines=").Append(lineCount)
                .Append(", gridQuads=").Append(quadCount)
                .Append(", fixedCacheHit=").Append(fixedGridCacheHit ? 1 : 0)
                .Append(", replayResubmits=")
                .Append(Omni.Editor.Viewport.OmniEditorSpatialBoundary
                    .GridReplayResubmitCountForTesting)
                // labelRects>0 かつ gridQuads=0 は「ラベルは生成されたがGPU経路に乗らず、
                // IMGUIへ縮退した」状態です。キャッシュ再生ではIMGUIを再実行できません。
                .Append(", labelRects=")
                .Append(Omni.Editor.Viewport.OmniEditorSpatialBoundary
                    .LastFrameLabelRectCountForTesting);
            Omni.Editor.Viewport.OmniEditorSpatialBoundary.GetGridFontDiagnosticsForTesting(
                out string gridFontName, out bool hasGridFontTexture, out int gridFontSize,
                out string gridGlyphMetrics);
            result.Append(", gridFont=").Append(gridFontName)
                .Append(", gridFontTexture=").Append(hasGridFontTexture ? 1 : 0)
                .Append(", gridFontSize=").Append(gridFontSize)
                .Append(", gridGlyph=").Append(gridGlyphMetrics);
            if (Omni.Editor.Viewport.OmniGridDepthRenderer.TryGetLastMeshDiagnosticsForTesting(
                    sceneView,
                    out int lineMeshVertices,
                    out int glyphMeshVertices,
                    out bool hasPendingFrame,
                    out bool useDepthOcclusion,
                    out bool lastVisibleDrawn,
                    out bool lastOccludedDrawn,
                    out bool lastImmediateResult))
            {
                result.Append(", gpuState=1")
                    .Append(", lineMeshVertices=").Append(lineMeshVertices)
                    .Append(", glyphMeshVertices=").Append(glyphMeshVertices)
                    .Append(", pending=").Append(hasPendingFrame ? 1 : 0)
                    .Append(", depthOcclusion=").Append(useDepthOcclusion ? 1 : 0)
                    .Append(", visibleDrawn=").Append(lastVisibleDrawn ? 1 : 0)
                    .Append(", occludedDrawn=").Append(lastOccludedDrawn ? 1 : 0)
                    .Append(", immediateResult=").Append(lastImmediateResult ? 1 : 0);
            }
            else
            {
                // GPU側にこのScene Viewの状態が無い＝CPUフォールバック描画か、まだ一度も
                // 提出していない状態です。
                result.Append(", gpuState=0");
            }

            return result.ToString();
        }

        /// <summary>
        /// 安全境界面の切り分け用に、辺の抑止・面の抑止・1面だけの描画を切り替えます。
        /// <c>reset</c>で全て元へ戻します。切り替え後にScene Viewを再描画し、現在の設定を返します。
        /// </summary>
        /// <param name="mode">edges-off、edges-on、faces-off、faces-on、face-next（-1→0→…→5→-1）、reset。</param>
        public static string ConfigureBoundaryDebug(string mode)
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            switch (mode)
            {
                case "edges-off":
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting = true;
                    break;
                case "edges-on":
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting = false;
                    break;
                case "faces-off":
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = true;
                    break;
                case "faces-on":
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = false;
                    break;
                case "face-next":
                {
                    int next = Omni.Editor.Viewport.OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting + 1;
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting =
                        next > 5 ? -1 : next;
                    break;
                }
                case "reset":
                    Omni.Editor.Viewport.OmniEditorSpatialBoundary
                        .ResetBoundaryGpuVerificationOverridesForTesting();
                    break;
                default:
                    throw new ArgumentException("Unknown boundary debug mode: " + mode);
            }

            // 辺・グリッドは固定グリッドのキャッシュ再生の回は再計算されないため、設定を反映させます。
            Omni.Editor.Viewport.OmniEditorSpatialBoundary.InvalidateBoundaryGpuVerificationCacheForTesting();
            SceneView.RepaintAll();
            return "suppressEdges=" +
                (Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryEdgesForTesting ? 1 : 0) +
                ", suppressFaces=" +
                (Omni.Editor.Viewport.OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting ? 1 : 0) +
                ", faceIndex=" +
                Omni.Editor.Viewport.OmniEditorSpatialBoundary.BoundaryFaceIndexForTesting;
        }

        /// <summary>
        /// 直近に辺を描いたRepaintで、12辺ごとの結果（描いた・捨てた理由・画面外の大きさ・最小深度）を報告します。
        /// 固定グリッドのキャッシュ再生の回は辺を再計算しないため、報告は最後に描いた回のものです。
        /// </summary>
        public static string DescribeBoundaryEdgeState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            return Omni.Editor.Viewport.OmniEditorSpatialBoundary.DescribeBoundaryEdgeDiagnostic();
        }

        /// <summary>
        /// 直近のScene View Repaintで安全境界面を描いた条件（far/near、各面の入る側判定、
        /// 各頂点の視点前判定とnear/far内判定）を報告します。
        /// </summary>
        public static string DescribeBoundaryFaceState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            return Omni.Editor.Viewport.OmniEditorSpatialBoundary.DescribeBoundaryFaceDiagnostic(
                sceneView, OmniViewStateRegistry.GetOrCreate(sceneView));
        }

        /// <summary>
        /// Scene Viewの位置・回転・サイズについて、Unity内部のアニメーション値（現在値と目標値）と、
        /// Omniが最後に記録した物理ピボットの基底を並べて報告します。
        /// </summary>
        /// <remarks>
        /// Unityは視点の変化をアニメーション値として保持し、目標値が残っていると入力なしで
        /// pivot／rotation／sizeを動かします。目標値≠現在値のままレイアウトが保存されると、次回起動時に
        /// Omniの基底と食い違い、最初の再構築で差分が拒否されます（UB-008の調査記録）。どの操作が
        /// 目標値を残すかは画面から判別できないため、この値で切り分けます。内部フィールドは公開APIでは
        /// ないのでリフレクションで読み、取得できない値は理由として<c>&lt;unavailable&gt;</c>を返します。
        /// </remarks>
        public static string DescribeSceneViewAnimationState()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            var result = new StringBuilder(512);
            result.Append("pivot=").Append(FormatSceneViewAnimationVector(sceneView.pivot))
                .Append(", rotationEuler=").Append(FormatSceneViewAnimationVector(sceneView.rotation.eulerAngles))
                .Append(", size=").Append(sceneView.size.ToString("G9"))
                .Append(", cameraDistance=").Append(sceneView.cameraDistance.ToString("G9"));
            AppendSceneViewAnimatedValue(result, sceneView, "m_Position", "position");
            AppendSceneViewAnimatedValue(result, sceneView, "m_Rotation", "rotation");
            AppendSceneViewAnimatedValue(result, sceneView, "m_Size", "size");
            // 投影: SceneView の指定（Persp/Iso の表示）と、描画に使うカメラの値、切替のアニメーション（m_Ortho）。
            // Omni の Overlay は camera.orthographic で透視用・平行投影用の欄を切り替えるので、食い違いをここで見ます。
            result.Append(", orthographic=").Append(sceneView.orthographic ? 1 : 0)
                .Append(", cameraOrthographic=").Append(sceneView.camera.orthographic ? 1 : 0)
                .Append(", settingsFieldOfView=").Append(sceneView.cameraSettings.fieldOfView.ToString("G9"))
                .Append(", cameraFieldOfView=").Append(sceneView.camera.fieldOfView.ToString("G9"));
            AppendSceneViewAnimatedValue(result, sceneView, "m_Ortho", "ortho");
            result.Append(", sceneViews=");
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view == null || view.camera == null)
                {
                    continue;
                }

                result.Append(view.camera.GetEntityId().ToString()).Append(':')
                    .Append(view.orthographic ? 1 : 0).Append('/')
                    .Append(view.camera.orthographic ? 1 : 0)
                    .Append(ReferenceEquals(view, sceneView) ? "*" : string.Empty).Append(' ');
            }

            if (Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out var snapshot))
            {
                result.Append(", omniLastUnityPivot=")
                    .Append(FormatSceneViewAnimationVector(snapshot.LastUnityPivot))
                    .Append(", omniPivotWritePath=").Append(snapshot.PivotWritePath)
                    .Append(", omniPivotPinned=").Append(snapshot.PivotPinned ? 1 : 0)
                    .Append(", omniPivotJustReset=").Append(snapshot.PivotJustReset ? 1 : 0)
                    .Append(", pivotMinusOmniBasis=")
                    .Append((sceneView.pivot - snapshot.LastUnityPivot).magnitude.ToString("G9"));
            }
            else
            {
                result.Append(", omniState=<none>");
            }

            return result.ToString();
        }

        private static void AppendSceneViewAnimatedValue(
            StringBuilder result, SceneView sceneView, string fieldName, string label)
        {
            const System.Reflection.BindingFlags instanceFlags =
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic;
            System.Reflection.FieldInfo field = typeof(SceneView).GetField(fieldName, instanceFlags);
            object animated = field != null ? field.GetValue(sceneView) : null;
            if (animated == null)
            {
                result.Append(", ").Append(label).Append("Anim=<unavailable>");
                return;
            }

            Type animatedType = animated.GetType();
            object value = animatedType.GetProperty("value", instanceFlags)?.GetValue(animated);
            object target = animatedType.GetProperty("target", instanceFlags)?.GetValue(animated);
            object isAnimating = animatedType.GetProperty("isAnimating", instanceFlags)?.GetValue(animated);
            result.Append(", ").Append(label).Append("Value=").Append(FormatSceneViewAnimatedObject(value))
                .Append(", ").Append(label).Append("Target=").Append(FormatSceneViewAnimatedObject(target))
                .Append(", ").Append(label).Append("Animating=");
            if (isAnimating is bool animating)
            {
                result.Append(animating ? "1" : "0");
            }
            else
            {
                result.Append("<unavailable>");
            }
        }

        private static string FormatSceneViewAnimatedObject(object value)
        {
            switch (value)
            {
                case null:
                    return "<unavailable>";
                case Vector3 vector:
                    return FormatSceneViewAnimationVector(vector);
                case Quaternion quaternion:
                    return FormatSceneViewAnimationVector(quaternion.eulerAngles);
                case float scalar:
                    return scalar.ToString("G9");
                default:
                    return value.ToString();
            }
        }

        private static string FormatSceneViewAnimationVector(Vector3 value)
        {
            return $"({value.x:G9},{value.y:G9},{value.z:G9})";
        }

        public static string SetNavigatorOverlayVisibleForAutomation(bool visible)
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }

            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, visible);
            sceneView.Repaint();
            return $"navigator overlay visible={visible}";
        }

        /// <summary>
        /// Galaxy受入の復元境界用に、Scene Viewの論理Pivotを固定小数点のまま取得します。
        /// Unityの物理Pivotは遠距離で圧縮されたproxyになり得るため、復元用の正本には使いません。
        /// </summary>
        public static bool TryGetAcceptancePivot(
            SceneView sceneView,
            out Omni.Logical.Position3 logicalPivot)
        {
            logicalPivot = Omni.Logical.Position3.Zero;
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            logicalPivot = snapshot.Pivot;
            return true;
        }

        /// <summary>
        /// Galaxy受入の復元境界用に、保存済み論理Pivotと距離をScene Viewへ戻します。
        /// </summary>
        public static bool TryRestoreAcceptancePivot(
            SceneView sceneView,
            in Omni.Logical.Position3 logicalPivot,
            float physicalSize)
        {
            return Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                sceneView,
                logicalPivot,
                physicalSize);
        }

        /// <summary>性能A/B中だけ3軸グリッド平面を一括で表示・非表示にします。</summary>
        public static string ConfigureGridPlanesForVerification(bool enabled)
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
                throw new InvalidOperationException("An active Scene View is required.");
            OmniViewState state=OmniViewStateRegistry.GetOrCreate(sceneView);
            state.GridShowPlaneYZ=enabled;
            state.GridShowPlaneXZ=enabled;
            state.GridShowPlaneXY=enabled;
            sceneView.Repaint();
            return "gridPlanesEnabled="+(enabled?"1":"0");
        }

        /// <summary>Acceptance state の Scene 復元中は条件付き自動フレームを停止します。</summary>
        public static void BeginAcceptanceSceneStateRestore()
        {
            Omni.Editor.SceneViewNavigation.OmniSceneViewSceneRecovery.BeginExplicitRestore();
        }

        /// <summary>Acceptance state の Scene View 復元完了を現在の Scene 世代へ確定します。</summary>
        public static void CompleteAcceptanceSceneStateRestore()
        {
            Omni.Editor.SceneViewNavigation.OmniSceneViewSceneRecovery.CompleteExplicitRestore();
        }

        /// <summary>1手順ごとに描画サイクルを回すフレーム数です。</summary>
        private const int SettleFrames = 3;

        /// <summary>要求と読み直しの差をテレポートとみなす、要求距離に対する比率です。</summary>
        private const float TeleportRelativeTolerance = 1.0e-3f;

        /// <summary>
        /// F・クリック・ホイールの実入力検証で共有する、遮蔽を避けた初期視線です。
        /// </summary>
        internal static Quaternion DeterministicTargetFocusRotation { get; } =
            Quaternion.LookRotation(new Vector3(0.6f, -0.8f, 0.0f), Vector3.forward);

        private sealed class Step
        {
            internal Action Act;
            internal Action Sample;
        }

        /// <summary>
        /// Trackball検証1件だけが所有する一時Scene状態です。
        /// </summary>
        /// <remarks>
        /// <c>all</c>は複数のBuilderを先にすべて列挙するため、staticな復元先を共有すると
        /// 後のBuilderが前の一時Target・Selection・Observer設定を上書きします。各Builderが
        /// この参照を閉じ込め、実行順に復元することで単独実行と統合実行を同じ状態機械にします。
        /// </remarks>
        private sealed class TrackballFixture
        {
            internal bool HasRestoreObserverMode;
            internal bool RestoreObserverMode;
            internal bool HasRestoreSelection;
            internal GameObject RestoreSelection;
            internal GameObject TempTarget;
        }

        private static readonly List<Step> Steps = new();
        private static readonly StringBuilder Report = new();
        private static Action<bool, string> s_OnComplete;
        private static SceneView s_SceneView;
        private static int s_Index;
        private static int s_Settle;
        private static bool s_Failed;
        private const string ObserverName = nameof(OmniSceneViewVerification);
        // 見出し（AddHeader）で区切った区間の数と、不合格を記録した区間です。区間ごとの合否を Aggregate で合成します。
        private static int s_SectionCount;
        private static readonly HashSet<int> FailedSections = new();
        private static bool s_Running;
        private static Omni.Logical.Position3 s_RestorePosition;
        private static Quaternion s_RestoreRotation;
        private static bool s_HasRestorePosition;

        private static bool s_RestoreNavigatorVisible;
        private static bool s_HasRestoreNavigatorVisible;
        private static float s_RestoreSize;
        private static bool s_HasRestoreSize;

        /// <summary>
        /// 境界GPU検証を、いま読み込まれている Scene のまま実行します。S03 の合成は OS の画面撮影で撮るため、
        /// S03 だけが読み込まれ active であることが観測の前提です（段階受入は S03 を単独で開きます）。前提が
        /// 崩れていれば、Scene を開閉せずに Unavailable で完了します（判定は <see cref="InteractionStageBoundaryGpu"/>）。
        /// 加算ロードはしません。他の Scene が読み込まれたままの撮影は、観測として無効なためです。
        /// </summary>
        private static void RunBoundaryVerificationOnLoadedStage(
            string scenarioId, Action<bool, string> onComplete)
        {
            if (scenarioId == null)
            {
                InteractionStageBoundaryGpu.Run(onComplete);
                return;
            }

            bool completed = false;
            try
            {
                InteractionStageBoundaryGpu.RunScenario(
                    scenarioId,
                    (success, message) =>
                    {
                        completed = true;
                        onComplete?.Invoke(success, message);
                    });
            }
            catch (ArgumentException exception) when (!completed)
            {
                // 存在しないシナリオ名は要求の誤りなので、観測の無効ではなく失敗として返します。
                onComplete?.Invoke(false, exception.ToString());
            }
        }

        /// <summary>検証を開始します。完了時に<paramref name="onComplete"/>を呼びます。</summary>
        public static void Run(string scenario, Action<bool, string> onComplete)
        {
            const string lifecyclePrefix = "SceneViewInputLifecycleProbe.";
            if (scenario != null && scenario.StartsWith(lifecyclePrefix, StringComparison.Ordinal))
            {
                SceneViewInputLifecycleProbe.Run(scenario.Substring(lifecyclePrefix.Length), onComplete);
                return;
            }
            if (scenario == "ProductSceneInteractionSmoke.LifecycleState")
            {
                onComplete(true, ProductSceneInteractionSmoke.DescribeLifecycle());
                return;
            }
            if (string.Equals(
                    scenario, nameof(ProductSceneLookProbe), StringComparison.Ordinal))
            {
                ProductSceneLookProbe.Run(onComplete);
                return;
            }

            if (string.Equals(
                    scenario,
                    nameof(ProductSceneLookProbe) + ".Sequence",
                    StringComparison.Ordinal))
            {
                ProductSceneLookProbe.RunSequence(onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(ProductSceneRepaintProbe), StringComparison.Ordinal))
            {
                ProductSceneRepaintProbe.Run(onComplete);
                return;
            }

            if (string.Equals(scenario, nameof(SceneCameraCullingProbe), StringComparison.Ordinal))
            {
                SceneCameraCullingProbe.Run(onComplete);
                return;
            }
            if (scenario == "ProductSceneInteractionSmoke.StaticHuge" ||
                scenario == "ProductSceneInteractionSmoke.StaticOrigin")
            {
                ProductSceneInteractionSmoke.RunStatic(scenario.EndsWith("StaticHuge", StringComparison.Ordinal), onComplete);
                return;
            }
            const string smokeVariantPrefix = "ProductSceneInteractionSmoke.Variant.";
            if (scenario != null && scenario.StartsWith(smokeVariantPrefix, StringComparison.Ordinal))
            {
                string variant = scenario.Substring(smokeVariantPrefix.Length);
                const string hiddenSuffix = ".HiddenOverlay";
                string baseVariant = variant.EndsWith(hiddenSuffix, StringComparison.Ordinal)
                    ? variant.Substring(0, variant.Length - hiddenSuffix.Length) : variant;
                const string originSuffix = ".AtOrigin";
                if (baseVariant.EndsWith(originSuffix, StringComparison.Ordinal))
                    baseVariant = baseVariant.Substring(0, baseVariant.Length - originSuffix.Length);
                if (baseVariant != "Origin" && baseVariant != "HugeRadial" &&
                    baseVariant != "HugeOrthographic" && baseVariant != "HugeHiddenOverlay" &&
                    !ProductSceneInteractionSmoke.TryGetFlightVariantForTesting(
                        baseVariant, out _, out _, out _, out _) &&
                    baseVariant != "MultipleViews")
                    throw new ArgumentException("Unknown RMB smoke variant: " + variant);
                ProductSceneInteractionSmoke.RunVariant(variant, onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(ProductSceneInteractionSmoke), StringComparison.Ordinal))
            {
                ProductSceneInteractionSmoke.Run(onComplete);
                return;
            }

            if (string.Equals(
                    scenario,
                    nameof(ProductSceneInteractionSmoke) + ".MotionOnly",
                    StringComparison.Ordinal))
            {
                ProductSceneInteractionSmoke.RunMotionOnly(onComplete);
                return;
            }

            if (string.Equals(
                    scenario,
                    nameof(ProductSceneInteractionSmoke) + ".HugeNative",
                    StringComparison.Ordinal))
            {
                ProductSceneInteractionSmoke.RunHugeNative(onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(InteractionStageBoundaryGpu), StringComparison.Ordinal))
            {
                RunBoundaryVerificationOnLoadedStage(null, onComplete);
                return;
            }

            if (string.Equals(
                    scenario,
                    nameof(InteractionStageBoundaryGpu) + ".GalaxyAlignment",
                    StringComparison.Ordinal))
            {
                InteractionStageBoundaryGpu.RunAlignmentOnly(onComplete);
                return;
            }

            // 54キャプチャ全部ではなく、1つのcomposition scenario(例: "Brg.OutsideBehind")
            // だけを実行する原因調査専用の経路。最終受入の代わりにはならない。
            string boundaryScenarioPrefix = nameof(InteractionStageBoundaryGpu) + ".Scenario.";
            if (scenario != null &&
                scenario.StartsWith(boundaryScenarioPrefix, StringComparison.Ordinal))
            {
                RunBoundaryVerificationOnLoadedStage(
                    scenario.Substring(boundaryScenarioPrefix.Length), onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(InteractionStageGizmoGpu), StringComparison.Ordinal))
            {
                InteractionStageGizmoGpu.Run(onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(InteractionStageSpaceLookGpu), StringComparison.Ordinal))
            {
                InteractionStageSpaceLookGpu.Run(onComplete);
                return;
            }

            string spaceLookPrefix = nameof(InteractionStageSpaceLookGpu) + ".";
            if (scenario != null &&
                scenario.StartsWith(spaceLookPrefix, StringComparison.Ordinal))
            {
                InteractionStageSpaceLookGpu.Run(
                    scenario.Substring(spaceLookPrefix.Length),
                    onComplete);
                return;
            }

            if (string.Equals(
                    scenario, nameof(InteractionStageFocusGpu), StringComparison.Ordinal))
            {
                InteractionStageFocusGpu.Run(onComplete);
                return;
            }

            if (string.Equals(
                    scenario, "InteractionStageFocusGpuLegacy", StringComparison.Ordinal))
            {
                InteractionStageFocusGpu.Run(onComplete, allowLegacyForBrgStage: true);
                return;
            }

            if (string.Equals(scenario, nameof(GalaxyWheelGpu), StringComparison.Ordinal))
            {
                GalaxyWheelGpu.Run(onComplete);
                return;
            }

            if (string.Equals(
                    scenario, "GalaxyWheelGpuLegacy", StringComparison.Ordinal))
            {
                GalaxyWheelGpu.Run(onComplete, requireBrgOwnership: false);
                return;
            }

            // 実行中かどうかは「Tickが購読されているか」で判定します。s_OnCompleteだけを見ると、
            // 準備中に例外が出てTickを購読しないまま抜けたときに、以後ずっと「実行中」と
            // report され続けます（実際に踏みました。未知のシナリオ名を投げただけで
            // ハーネスがドメインリロードまで復帰不能になりました）。
            // 観測の前提（実行中でない、Scene View がある）が崩れていれば、例外（Failed と区別できない）ではなく
            // Unavailable の完了を返します。
            if (s_Running)
            {
                CompleteUnavailable(
                    onComplete,
                    "Scene View verification is already running.",
                    OmniObservationReason.ObservationAlreadyRunning);
                return;
            }

            s_OnComplete = null;
            Steps.Clear();

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                CompleteUnavailable(
                    onComplete,
                    "No active Scene View. Open one and give it focus once.",
                    OmniObservationReason.SceneViewUnavailable);
                return;
            }

            s_SceneView = sceneView;
            s_OnComplete = onComplete;
            s_Index = 0;
            s_Settle = 0;
            s_Failed = false;
            s_SectionCount = 0;
            FailedSections.Clear();
            Steps.Clear();
            Report.Clear();

            s_HasRestoreNavigatorVisible = false;

            // sceneView.size（＝cameraDistanceの素）は、これまで退避していませんでした。
            // そのためClampCameraDistanceが効いたシナリオの後、次の実行が別のズーム状態から
            // 始まり、見かけの大きさの測定が比較できなくなります（実測で cameraDistance が
            // 2500 と 250000 の2通りになるのを踏みました）。
            s_RestoreSize = sceneView.size;
            s_HasRestoreSize = true;
            s_HasRestorePosition = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out s_RestorePosition);
            s_RestoreRotation = sceneView.rotation;

            Report.AppendLine(
                $"scenario={scenario} virtualViewport=" +
                $"{(Omni.Logical.SceneViewViewportController.UsesVirtualViewport(sceneView))} " +
                $"limit={(Omni.Logical.SceneViewViewportController.ResolveCameraPivotFloatLimit(sceneView)):G6} " +
                $"cameraDistance={sceneView.cameraDistance:G6} " +
                $"orthographic={sceneView.camera.orthographic} " +
                $"in2D={sceneView.in2DMode}");

            try
            {
                BuildScenario(scenario);
                AppendRestoreStep();
            }
            catch
            {
                // 準備で失敗したらこの実行は無かったことにします。ここで状態を残すと
                // 次以降の要求がすべて「実行中」で弾かれます。
                s_OnComplete = null;
                s_SceneView = null;
                Steps.Clear();
                throw;
            }

            s_Running = true;
            EditorApplication.update += Tick;
        }

        private static void BuildScenario(string scenario)
        {
            switch (scenario)
            {
                case "idle":
                {
                    BuildIdle();
                    break;
                }
                case "far-idle":
                {
                    BuildFarIdle();
                    break;
                }
                case "orbit-boundary":
                {
                    BuildOrbitBoundary();
                    break;
                }
                case "teleport-sweep":
                {
                    BuildTeleportSweep();
                    break;
                }
                case "absorb-cross":
                {
                    BuildAbsorbCross();
                    break;
                }
                case "observer-absorb":
                {
                    BuildObserverAbsorb();
                    break;
                }
                case "trackball-orbit":
                {
                    BuildTrackballOrbit(TrackballOrbitNearDistanceMetres);
                    break;
                }
                case "trackball-boundary":
                {
                    BuildTrackballOrbitBoundary();
                    break;
                }
                case "trackball-reversible-near":
                {
                    BuildTrackballReversibility(TrackballOrbitNearDistanceMetres);
                    break;
                }
                case "trackball-reversible":
                {
                    BuildTrackballReversibility(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                case "trackball-orbit-far":
                {
                    BuildTrackballOrbit(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                case "all":
                {
                    BuildIdle();
                    BuildFarIdle();
                    BuildOrbitBoundary();
                    BuildTeleportSweep();
                    BuildAbsorbCross();
                    BuildObserverAbsorb();
                    BuildTrackballOrbit(TrackballOrbitNearDistanceMetres);
                    BuildTrackballOrbit(ResolveScaledCameraPivotLimit(1.5f));
                    BuildTrackballOrbitBoundary();
                    BuildTrackballReversibility(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                default:
                {
                    throw new InvalidOperationException(
                        $"Unknown scenario '{scenario}'. Use idle | far-idle | orbit-boundary | " +
                        "teleport-sweep | absorb-cross | observer-absorb | trackball-orbit | " +
                        "trackball-orbit-far | trackball-boundary | trackball-reversible | " +
                        "all.");
                }
            }
        }

        /// <summary>
        /// 入力せずに待つだけの区間です。ここで論理カメラ位置が動けば、
        /// 「入力していないのに動く」というRC-1の署名そのものになります。
        /// </summary>
        private static void BuildIdle()
        {
            AddHeader("[idle] 現在位置で静止");
            Steps.Add(new Step { Act = () => OmniInvariantMonitor.Clear() });
            for (int i = 0; i < 8; i++)
            {
                Steps.Add(new Step());
            }

            Steps.Add(new Step { Sample = () => SampleViolations("idle") });
        }

        /// <summary>
        /// floatのulpが約1mになる規模（実機で振動が報告された1.2e7m）で静止します。
        /// 検出器が機能していれば、ここでは<c>InputlessCameraStability</c>が発火するはずです。
        /// </summary>
        private static void BuildFarIdle()
        {
            Omni.Logical.Scalar distance = Omni.Logical.ScalarField.FromString("1.2e7");
            AddHeader($"[far-idle] 原点距離 {distance} m で静止");
            Steps.Add(new Step
            {
                Act = () =>
                {
                    MoveTo(distance);
                    OmniInvariantMonitor.Clear();
                },
            });
            for (int i = 0; i < 8; i++)
            {
                Steps.Add(new Step());
            }

            Steps.Add(new Step { Sample = () => SampleViolations("far-idle") });
        }

        /// <summary>
        /// 表現可否の境界付近で、カメラの向きだけを一周させます。Phase 3で回転依存を
        /// 取り除いたため、<c>PivotWritePath</c>は一度も変化しないはずです。
        /// </summary>
        private static void BuildOrbitBoundary()
        {
            if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryScale(limit, 0.7f, out Omni.Logical.Scalar distance))
            {
                throw new InvalidOperationException("Cannot resolve the logical camera pivot limit.");
            }

            AddHeader($"[orbit-boundary] 原点距離 {distance} m でカメラを一周");

            var paths = new List<string>();
            Steps.Add(new Step { Act = () => MoveTo(distance) });

            for (int degrees = 0; degrees < 360; degrees += 30)
            {
                float yaw = degrees;
                Steps.Add(new Step
                {
                    Act = () => SetRotation(Quaternion.Euler(15.0f, yaw, 0.0f)),
                    Sample = () => paths.Add(DescribePath()),
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new HashSet<string>(paths);
                    Report.AppendLine($"  経路の観測値: {string.Join(", ", paths)}");
                    if (distinct.Count <= 1)
                    {
                        Report.AppendLine("  PASS: カメラの向きを一周しても経路は一定でした。");
                        return;
                    }

                    MarkFailed();
                    Report.AppendLine(
                        $"  FAIL: カメラの向きだけで経路が {distinct.Count} 種類に変化しました " +
                        "（閾値が回転に依存しています）。");
                },
            });
        }

        /// <summary>
        /// 論理距離を段階的に上げながら、要求した位置へ実際に到達できるかを見ます。
        /// </summary>
        /// <remarks>
        /// <b>Phase 5の受け入れテストです。</b>順写像と逆写像が食い違う瞬間に、
        /// 要求した論理位置と読み直した論理位置がずれます。閾値をまたぐ範囲を
        /// 端から端まで掃くことで、そのずれを再現性のある形で捕まえます。
        /// </remarks>
        private static void BuildTeleportSweep()
        {
            if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryScale(limit, 0.4f, out Omni.Logical.Scalar lower) ||
                !TryScale(limit, 1.6f, out Omni.Logical.Scalar upper))
            {
                throw new InvalidOperationException("Cannot resolve the logical teleport sweep range.");
            }

            AddHeader($"[teleport-sweep] 原点距離 {lower} → {upper} m を掃引");

            var jumps = new List<string>();
            var paths = new List<string>();

            for (int i = 0; i <= 20; i++)
            {
                float ratio = 0.4f + (0.06f * i);
                if (!TryScale(limit, ratio, out Omni.Logical.Scalar distance))
                {
                    throw new InvalidOperationException("Cannot construct a logical teleport sweep sample.");
                }

                Steps.Add(new Step
                {
                    Act = () => MoveTo(distance),
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                s_SceneView, out Omni.Logical.Position3 actual) ||
                            !TryMagnitude(actual, out Omni.Logical.Scalar actualDistance) ||
                            !TryAbsoluteDifference(
                                actualDistance, distance, out Omni.Logical.Scalar error) ||
                            !TryScale(
                                distance, TeleportRelativeTolerance,
                                out Omni.Logical.Scalar relativeTolerance))
                        {
                            jumps.Add($"{distance}:論理距離を測定できない");
                            return;
                        }

                        Omni.Logical.Scalar tolerance = relativeTolerance > Omni.Logical.Scalar.One
                            ? relativeTolerance
                            : Omni.Logical.Scalar.One;
                        if (error > tolerance)
                        {
                            jumps.Add(
                                $"要求={distance} 実際={actualDistance} 差={error}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new List<string>();
                    string previous = null;
                    for (int i = 0; i < paths.Count; i++)
                    {
                        if (paths[i] != previous)
                        {
                            distinct.Add($"[{i}]{paths[i]}");
                            previous = paths[i];
                        }
                    }

                    Report.AppendLine($"  経路の遷移: {string.Join(" → ", distinct)}");
                    if (jumps.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: 掃引した全ての距離で、要求した論理位置へ到達しました。");
                        return;
                    }

                    MarkFailed();
                    Report.AppendLine($"  FAIL: 要求と実際が食い違った点が {jumps.Count} 件あります。");
                    for (int i = 0; i < jumps.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {jumps[i]}");
                    }
                },
            });
        }

        /// <summary>
        /// Unityが<c>sceneView.pivot</c>を書いたときの差分吸収を、表現可否の境界を
        /// またぎながら検証します。
        /// </summary>
        /// <remarks>
        /// <b>根本原因RC-2（順写像と逆写像の食い違い）の直接の検証です。</b>
        /// <see cref="BuildTeleportSweep"/>は<c>TryMoveLogicalCamera</c>（順方向）しか
        /// 通らないため、逆方向の<c>AbsorbViewportDelta</c>を一度も動かしません。
        /// ここではUnity純正のPan/オービットが行うのと同じ「pivotを直接動かす」操作を
        /// 模し、その差分が正本へ正しく積まれるかを見ます。
        /// </remarks>
        private static void BuildAbsorbCross()
        {
            const float panStep = 500.0f;
            if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryScale(limit, 0.995f, out Omni.Logical.Scalar start) ||
                !Omni.Logical.Scalar.TryFromFloat(panStep, out Omni.Logical.Scalar logicalPanStep) ||
                !TryScale(logicalPanStep, 0.5f, out Omni.Logical.Scalar tolerance))
            {
                throw new InvalidOperationException("Cannot construct the logical absorb-cross range.");
            }

            AddHeader(
                $"[absorb-cross] 境界({limit} m)をまたぎながら pivot を {panStep} m ずつ動かす");

            var losses = new List<string>();
            var paths = new List<string>();
            Omni.Logical.Scalar before = Omni.Logical.Scalar.Zero;
            bool beforeResolved = false;
            bool restoreObserverMode = false;
            bool hasRestoreObserverMode = false;

            // crossは通常のpivot差分吸収だけを検証する。all実行で先行シナリオの
            // ObserverWarped設定を継承すると、局所域外の500m入力が安全に拒否されて
            // このシナリオの目的と異なるため、ここだけ明示的に隔離する。
            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        losses.Add("absorb-crossのObserver設定を取得できない");
                        return;
                    }

                    restoreObserverMode = state.UseGameCameraAsWarpCenter;
                    hasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = false;
                },
            });

            // 境界の手前から、pan相当の移動を繰り返して境界を越える。
            Steps.Add(new Step { Act = () => MoveTo(start) });

            for (int i = 0; i < 24; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        beforeResolved =
                            Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                s_SceneView, out Omni.Logical.Position3 current) &&
                            TryMagnitude(current, out before);

                        // Unity純正のDoViewTool/Panがやるのと同じ、生のpivot書き込み。
                        // 直接書込みは検証用APIで明示してから行い、setter丸めと混同しない。
                        if (!TryMarkProgrammaticSceneViewPan())
                        {
                            losses.Add("programmatic-pan入力を記録できない");
                            return;
                        }

                        s_SceneView.pivot += new Vector3(panStep, 0.0f, 0.0f);
                    },
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!beforeResolved ||
                            !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                s_SceneView, out Omni.Logical.Position3 actual) ||
                            !TryMagnitude(actual, out Omni.Logical.Scalar actualDistance) ||
                            !Omni.Logical.Scalar.TrySubtract(
                                actualDistance, before, out Omni.Logical.Scalar moved) ||
                            !Omni.Logical.Scalar.TrySubtract(
                                moved, logicalPanStep, out Omni.Logical.Scalar deviation) ||
                            !TryAbsolute(deviation, out Omni.Logical.Scalar error))
                        {
                            losses.Add("論理移動量を測定できない");
                            return;
                        }

                        // 期待は panStep 前後。0なら入力が捨てられ、桁違いなら誤った空間で
                        // 解釈されている（＝テレポート）。
                        if (error > tolerance)
                        {
                            losses.Add(
                                $"経路={paths[paths.Count - 1]} 期待={logicalPanStep} 実際={moved}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new List<string>();
                    string previous = null;
                    for (int i = 0; i < paths.Count; i++)
                    {
                        if (paths[i] != previous)
                        {
                            distinct.Add($"[{i}]{paths[i]}");
                            previous = paths[i];
                        }
                    }

                    Report.AppendLine($"  経路の遷移: {string.Join(" → ", distinct)}");
                    if (losses.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: 境界をまたいでも、pivotの差分が正本へ正しく積まれました。");
                        return;
                    }

                    MarkFailed();
                    Report.AppendLine($"  FAIL: 差分が正しく積まれなかった点が {losses.Count} 件。");
                    for (int i = 0; i < losses.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {losses[i]}");
                    }
                },
            });

            // allシナリオの後続Observer検証へ状態を漏らさず、実行前の設定へ戻す。
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!hasRestoreObserverMode)
                    {
                        return;
                    }

                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        losses.Add("absorb-crossのObserver設定を復元できない");
                        return;
                    }

                    state.UseGameCameraAsWarpCenter = restoreObserverMode;
                    hasRestoreObserverMode = false;
                },
            });
        }

        /// <summary>
        /// Galaxyの遠方Observer proxyへ50mの直接Panを12回与えたとき、局所域外またはfloat32分解能
        /// 不足の差分を論理正本へ吸収せず、canonical proxyへ再同期することを実機で検証します。
        /// </summary>
        /// <remarks>
        /// このシナリオの50mは、Galaxyの基準カメラが数億mのworld proxyにある状態では局所逆
        /// ヤコビアンの適用域を越え、かつfloat32 ULPと同程度になります。したがって局所数値解を
        /// 期待するテストではなく、拒否理由を残したfail-openを合格とします。局所ヤコビアン自体は
        /// <c>SceneViewLogicalRenderContextCacheTests</c>の小さい安全fixtureで独立に検証します。
        /// </remarks>
        private static void BuildObserverAbsorb()
        {
            AddHeader("[observer-absorb] 遠方Observer proxyのunsafe Panを拒否・再同期する");

            const float panStep = 50.0f;
            const int expectedRejectedAttempts = 12;
            var problems = new List<string>();
            var paths = new List<string>();
            var rejectionReasons = new SortedSet<string>();
            var trace = new List<string>();
            bool enabled = false;
            Omni.Logical.Position3 canonicalPivot = Omni.Logical.Position3.Zero;
            int initialRejectedCount = 0;
            int rejectedCountBeforeStep = 0;
            int latestRejectedCount = 0;
            Vector3 beforePhysicalPivot = Vector3.zero;
            Vector3 effectiveMappedDelta = Vector3.zero;
            bool restoreObserverMode = false;
            bool hasRestoreObserverMode = false;

            if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryScale(limit, 1.5f, out Omni.Logical.Scalar start))
            {
                throw new InvalidOperationException("Cannot construct the logical observer range.");
            }

            // ObserverWarpedは素の変換が安全域を超えたときだけ選ばれる。
            Steps.Add(new Step { Act = () => MoveTo(start) });
            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreObserverMode = state.UseGameCameraAsWarpCenter;
                    hasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    enabled = Omni.Logical.WarpCameraSelection.Resolve(state) != null;
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = restoreObserverMode;
                        return;
                    }

                    // PinnedToOriginからの最初のPanを混入させず、ObserverWarpedの基準を明示する。
                    if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 currentCamera) ||
                        !Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, currentCamera, s_SceneView.rotation,
                            preferObserverWarped: true) ||
                        !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                            s_SceneView,
                            out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
                    {
                        problems.Add("ObserverWarpedのcanonical proxy基準を確立できない");
                        enabled = false;
                        state.UseGameCameraAsWarpCenter = restoreObserverMode;
                        return;
                    }

                    canonicalPivot = snapshot.Pivot;
                    initialRejectedCount = snapshot.ObserverWarpedRejectedDeltaCount;
                    latestRejectedCount = initialRejectedCount;
                    if (snapshot.PivotWritePath.ToString() != "ObserverWarped")
                    {
                        problems.Add($"ObserverWarped経路を確立できない: {snapshot.PivotWritePath}");
                    }

                    trace.Add(
                        $"setup camera={currentCamera}; {DescribeObserverInputBoundary()}");
                },
            });

            for (int i = 0; i < expectedRejectedAttempts; i++)
            {
                int stepIndex = i;
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        if (!enabled)
                        {
                            return;
                        }

                        if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                                s_SceneView,
                                out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot beforeSnapshot))
                        {
                            problems.Add($"step={stepIndex} 前状態を取得できない");
                            return;
                        }

                        if (beforeSnapshot.Pivot != canonicalPivot)
                        {
                            problems.Add(
                                $"step={stepIndex} 入力前にLogicalPivotが変化した: " +
                                $"{beforeSnapshot.Pivot} != {canonicalPivot}");
                        }

                        rejectedCountBeforeStep = beforeSnapshot.ObserverWarpedRejectedDeltaCount;
                        beforePhysicalPivot = s_SceneView.pivot;
                        trace.Add(
                            $"step={stepIndex} act-before pivot={beforePhysicalPivot}; " +
                            DescribeObserverInputBoundary());

                        // 診断の直接pivot書込みを、Observer proxyのsetter丸めではない明示的な
                        // 検証入力として記録してから、次Layoutで差分を観測させる。
                        if (!TryMarkProgrammaticSceneViewPan())
                        {
                            problems.Add($"step={stepIndex} programmatic-pan入力を記録できない");
                            return;
                        }

                        s_SceneView.pivot += new Vector3(panStep, 0.0f, 0.0f);
                        effectiveMappedDelta = s_SceneView.pivot - beforePhysicalPivot;
                        if (effectiveMappedDelta == Vector3.zero)
                        {
                            problems.Add($"step={stepIndex} 50m入力がScene Viewへ反映されない");
                        }

                        trace.Add(
                            $"step={stepIndex} act-after mappedΔ={effectiveMappedDelta}; " +
                            DescribeObserverInputBoundary());
                    },
                    Sample = () =>
                    {
                        if (!enabled)
                        {
                            return;
                        }

                        paths.Add(DescribePath());
                        if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                                s_SceneView,
                                out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot afterSnapshot))
                        {
                            problems.Add($"step={stepIndex} 後状態を取得できない");
                            return;
                        }

                        latestRejectedCount = afterSnapshot.ObserverWarpedRejectedDeltaCount;
                        bool logicalCameraResolved =
                            Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                s_SceneView, out Omni.Logical.Position3 logicalCamera);
                        bool finiteProxy =
                            float.IsFinite(afterSnapshot.LastUnityPivot.x) &&
                            float.IsFinite(afterSnapshot.LastUnityPivot.y) &&
                            float.IsFinite(afterSnapshot.LastUnityPivot.z) &&
                            float.IsFinite(s_SceneView.pivot.x) &&
                            float.IsFinite(s_SceneView.pivot.y) &&
                            float.IsFinite(s_SceneView.pivot.z);
                        trace.Add(
                            $"step={stepIndex} sample camera={logicalCamera}, logical={afterSnapshot.Pivot}, " +
                            $"rejected={afterSnapshot.ObserverWarpedRejectedDeltaCount}, " +
                            $"reason={afterSnapshot.LastObserverWarpedDeltaRejection}; " +
                            DescribeObserverInputBoundary());

                        if (afterSnapshot.PivotWritePath.ToString() != "ObserverWarped")
                        {
                            problems.Add(
                                $"step={stepIndex} ObserverWarped経路が外れた: {afterSnapshot.PivotWritePath}");
                        }

                        if (afterSnapshot.ObserverWarpedRejectedDeltaCount <= rejectedCountBeforeStep)
                        {
                            problems.Add(
                                $"step={stepIndex} unsafe入力が拒否されない: " +
                                $"count {rejectedCountBeforeStep}->{afterSnapshot.ObserverWarpedRejectedDeltaCount}, " +
                                $"mappedΔ={effectiveMappedDelta}");
                        }

                        if (afterSnapshot.LastObserverWarpedDeltaRejection.ToString() == "None")
                        {
                            problems.Add($"step={stepIndex} 拒否理由が記録されない");
                        }
                        else
                        {
                            rejectionReasons.Add(afterSnapshot.LastObserverWarpedDeltaRejection.ToString());
                        }

                        if (afterSnapshot.Pivot != canonicalPivot)
                        {
                            problems.Add(
                                $"step={stepIndex} reject後にLogicalPivotが変化した: " +
                                $"{afterSnapshot.Pivot} != {canonicalPivot}");
                        }

                        if (!logicalCameraResolved || !finiteProxy)
                        {
                            problems.Add($"step={stepIndex} reject後に有限な視点を維持できない");
                        }

                        if (afterSnapshot.LastUnityPivot != s_SceneView.pivot)
                        {
                            problems.Add(
                                $"step={stepIndex} canonical proxyへ再同期されない: " +
                                $"last={afterSnapshot.LastUnityPivot}, pivot={s_SceneView.pivot}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine("  SKIP: 有効な基準カメラがシーンに見つかりませんでした。");
                        return;
                    }

                    int rejectedThisScenario = latestRejectedCount - initialRejectedCount;
                    if (rejectedThisScenario < expectedRejectedAttempts)
                    {
                        problems.Add(
                            $"50m入力{expectedRejectedAttempts}回に対し拒否が不足: " +
                            $"{rejectedThisScenario}回");
                    }

                    var distinct = new HashSet<string>(paths);
                    string reasons = rejectionReasons.Count == 0
                        ? "none"
                        : string.Join(", ", rejectionReasons);
                    Report.AppendLine($"  経路: {string.Join(", ", distinct)}");
                    Report.AppendLine(
                        $"  reject: {rejectedThisScenario} 回（理由: {reasons}）。" +
                        "50m入力は局所域外またはproxy float分解能不足として扱います。");
                    if (problems.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: unsafe native差分をLogicalPivotへ1:1で渡さず、" +
                            "正本不変・有限値・canonical proxy再同期を維持しました。");
                        return;
                    }

                    MarkFailed();
                    Report.AppendLine($"  FAIL: unsafe差分のfail-open契約違反が {problems.Count} 件。");
                    for (int i = 0; i < problems.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {problems[i]}");
                    }

                    // 大きいTRACEは失敗時だけ出力し、通常の実機検証ログを圧迫しない。
                    Report.AppendLine("  TRACE:");
                    for (int i = 0; i < trace.Count; i++)
                    {
                        Report.AppendLine($"    {trace[i]}");
                    }
                },
            });
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!hasRestoreObserverMode)
                    {
                        return;
                    }

                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state != null)
                    {
                        state.UseGameCameraAsWarpCenter = restoreObserverMode;
                    }

                    hasRestoreObserverMode = false;
                },
            });
        }
        /// <summary>
        /// Trackball Orbitを線形域で検証するときの開始距離です。
        /// </summary>
        /// <remarks>
        /// 対数カーブの線形域に確実に収まる距離を選びます。ここを前のシナリオ任せにすると
        /// 実行順で結果が変わります（単独実行と all 実行で別の値が出るのを実際に踏みました）。
        /// </remarks>
        private static readonly Omni.Logical.Scalar TrackballOrbitNearDistanceMetres =
            Omni.Logical.ScalarField.FromString("1000");

        private static readonly Omni.Logical.Scalar TrackballTargetOffsetMetres =
            Omni.Logical.ScalarField.FromString("50");

        /// <summary>
        /// 外部Observer Radialで検証対象を画面前方に置くための、写像後の深度です。
        /// </summary>
        /// <remarks>
        /// 論理距離ではありません。非線形写像では「表示上50m前方」と「論理的に50m前方」を
        /// 同時に保証できないため、選択アンカーの可視性を正本としてこちらを使います。
        /// </remarks>
        private const float TrackballTargetMappedDepthMetres = 50.0f;

        // 実際に適用した128bit論理Quaternionの共役を同じcoreへ渡すため、ここはfloat境界の
        // 誤差予算ではなく、固定小数点coreの回帰を捕まえるための1µm floorです。
        private static readonly Omni.Logical.Scalar TrackballReversibilityToleranceMetres =
            Omni.Logical.ScalarField.FromString("1e-6");

        /// <summary>
        /// 合成したマウスイベントをScene Viewへ送り、消費されたかどうかを返します。
        /// </summary>
        /// <remarks>
        /// <c>EditorWindow.SendEvent</c>はそのウィンドウのOnGUIを同期的に1パス走らせるので、
        /// <c>duringSceneGui</c>（＝Omniの入力ハンドラ）まで届きます。これが無いと
        /// Alt+左ドラッグを要する経路を自動検証する手段がありませんでした。
        /// </remarks>
        private static bool SendMouse(
            EventType type, int button, Vector2 position, Vector2 delta, EventModifiers modifiers)
        {
            if (s_SceneView == null)
            {
                return false;
            }

            var synthetic = new Event
            {
                type = type,
                button = button,
                mousePosition = position,
                delta = delta,
                modifiers = modifiers,
            };
            return s_SceneView.SendEvent(synthetic);
        }

        /// <summary>合成イベントがどう扱われたかを1項目にまとめます。</summary>
        private static string DescribeSend(string label, bool used, int hotControlAfter)
        {
            return $"{label}:used={used},hot={hotControlAfter}";
        }

        /// <summary>Scene Viewの3Dビューポート中心のGUI座標を返します。</summary>
        private static Vector2 ViewportCentre()
        {
            if (s_SceneView == null || s_SceneView.camera == null)
            {
                return Vector2.zero;
            }

            return new Vector2(
                s_SceneView.camera.pixelWidth * 0.5f,
                s_SceneView.camera.pixelHeight * 0.5f);
        }

        /// <summary>検証で十分に観測可能な、Scene Viewサイズ比例のオービット入力を返します。</summary>
        private static Vector2 ResolveVerificationOrbitStep(Camera camera)
        {
            if (camera == null)
            {
                return new Vector2(96.0f, 32.0f);
            }

            float shortest = Mathf.Min(camera.pixelWidth, camera.pixelHeight);
            if (!float.IsFinite(shortest) || shortest <= 0.0f)
            {
                return new Vector2(96.0f, 32.0f);
            }

            float horizontal = Mathf.Max(96.0f, shortest * 0.07f);
            return new Vector2(horizontal, horizontal / 3.0f);
        }

        /// <summary>Trackball Orbitドライバの現在の状態を返します。</summary>
        private static string DescribeTrackballPhase()
        {
            if (s_SceneView != null &&
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(s_SceneView, out string diagnostic))
            {
                return diagnostic;
            }

            return "none";
        }

        /// <summary>検証中だけ統一Navigatorを有効にし、最後に元の表示状態へ戻します。</summary>
        private static void EnableNavigatorForVerification()
        {
            if (s_SceneView == null)
            {
                return;
            }

            if (!s_HasRestoreNavigatorVisible)
            {
                s_RestoreNavigatorVisible =
                    OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView);
                s_HasRestoreNavigatorVisible = true;
            }

            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(s_SceneView, true);
        }

        /// <summary>
        /// Trackballが実際に使う対象までの、カメラからの論理距離を返します。
        /// </summary>
        /// <remarks>
        /// 対象の解決はドライバと同じ<c>TryResolveTrackballTarget</c>を使い、
        /// 検証側で別の基準を作らないようにします。
        /// </remarks>
        /// <summary>
        /// カメラ⇔対象の論理距離を観測します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>論理カメラ位置は<c>TryGetTrackballLogicalCameraPosition</c>で取ります。</b>
        /// これは現在の物理状態を直読みして基準カメラ相対に逆写像するので、正本ベースの
        /// <c>TryGetLogicalCameraPosition</c>と違い、まだ差分が吸収されていないフレームでも
        /// 現在の見た目と一致します。
        /// </para>
        /// <para>
        /// <b>単位が混ざっているわけではありません（当初そう診断したが誤りだった）。</b>
        /// 順写像<c>TryResolveObserverModeGizmoPivot</c>は圧縮するのがpivotではなく<b>目</b>で、
        /// <c>pivot = ワープ後の目 − physicalCameraOffset</c>と書きます。したがってUnityの
        /// カメラモデルと噛み合って<c>camera.transform.position − sceneView.pivot</c>は恒等的に
        /// <c>−rotation*forward*cameraDistance</c>になり、pivotの値は式から消えます。
        /// どちらの読み取りも構造的には健全です。
        /// </para>
        /// <para>
        /// <b>実際に測定を壊していたのはタイミングです。</b>観測を<c>Act</c>の内側で同期取得すると、
        /// サンプルの間に描画も<c>camera.transform.position</c>の再同期も走らないため、
        /// 投影行列は前回描画のまま、物理カメラ位置は古いままになります。測定は必ず
        /// <c>Sample</c>で行ってください。
        /// </para>
        /// </remarks>
        private static bool TryResolveOrbitDistance(out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) ||
                !Omni.Logical.SceneViewViewportController.TryResolveTrackballTarget(
                    s_SceneView, in snapshot.FocusPivot,
                    out Omni.Logical.Position3 target,
                    out Vector2 _, out Vector3 _, out TrackballOrbitTargetMode _) ||
                !Omni.Logical.SceneViewViewportController.TryGetTrackballCameraPosition(
                    s_SceneView, out Omni.Logical.Position3 camera) ||
                !Omni.Logical.Position3.TryDifference(camera, target, out Omni.Logical.Vector3 relative))
            {
                return false;
            }

            return Omni.Logical.Vector3.TryLength(relative, out distance);
        }

        /// <summary>
        /// Trackball Orbitを駆動する検証で使う、探針の半径です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// 対象までの論理距離の1/5程度にします。小さすぎると画面上で量子化に潰れ、
        /// 大きすぎると遠近で歪んで「見かけの大きさ」の指標として鈍ります。
        /// </remarks>
        private static readonly Omni.Logical.Scalar OrbitProbeRadiusMetres =
            Omni.Logical.ScalarField.FromString("10");

        /// <summary>
        /// 見かけの大きさを測るときの、細い方の探針半径です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// <b>2つの半径で測って突き合わせるための片割れです。</b>RMS半径の向き不変性は
        /// 正射影に近い前提で成り立ちます。探針半径rが対象までの距離dに対して無視できないと
        /// （<c>OrbitProbeRadiusMetres</c>では r/d = 0.2）、回転で手前と奥の探針が入れ替わるたびに
        /// 遠近法の効果で数%動き、それを距離の変化と見分けられません。r/d = 0.04 の細い探針なら
        /// 遠近法の寄与は0.2%程度に落ちるので、<b>2つの比が一致すれば実際の距離変化、
        /// 食い違えば遠近法の交絡</b>と判定できます。
        /// </remarks>
        private static readonly Omni.Logical.Scalar OrbitProbeRadiusFineMetres =
            Omni.Logical.ScalarField.FromString("2");

        /// <summary>
        /// Trackball Orbitの検証で固定するScene Viewのズーム（<c>sceneView.size</c>）です。
        /// </summary>
        /// <remarks>
        /// 対象を50m前に置くので、それが画面に十分収まる大きさにします。ここを前の実行から
        /// 引き継ぐと<c>cameraDistance</c>が変わり、見かけの大きさの測定が比較できません。
        /// </remarks>
        private const float TrackballOrbitViewSizeMetres = 60.0f;

        /// <summary>
        /// 境界をまたぐシナリオで、ドラッグ開始時に残す境界までの余裕です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// <b>この値は実測で追い込みます。</b>当初はオービットでカメラが50m級動くと見積もって
        /// 20m内側から始めましたが、実測すると余裕は110mのまま、ドラッグ中の変動は約2mでした
        /// （対象の周りを回る動きは、原点から見るとほとんど接線方向で、半径方向の成分は小さい）。
        /// 見積もりではなく、実際の余裕を読んでから位置を補正します。
        /// </remarks>
        private static readonly Omni.Logical.Scalar BoundaryTargetMarginMetres =
            Omni.Logical.ScalarField.FromString("0.5");

        /// <summary>
        /// 見かけの大きさとして意味を持つ最小のピクセル数です。
        /// </summary>
        /// <remarks>
        /// これを下回るなら対象が画面外か投影が退化しています。その状態で比を取っても
        /// 意味が無いので、判定せず失敗させます（「測れていない」を成功と読ませないため）。
        /// </remarks>
        private const float MinimumApparentSizePixels = 4.0f;

        /// <summary>
        /// 論理位置を、実際のRadial GPUと同じcamera-relative画面座標へ写します。
        /// </summary>
        /// <remarks>
        /// GPUは絶対float world座標を経由せず<c>mappedObject - mappedEye</c>を投影します。
        /// 同じ座標系を使わず<see cref="Camera.WorldToScreenPoint"/>へ大座標を渡すと、float ULPで
        /// 数m以下のprobeが同一点へ丸められ、見かけの大きさを0pxと誤測定します。
        /// </remarks>
        private static bool TryProjectPoint(in Omni.Logical.Position3 logical, out Vector2 screen)
        {
            screen = Vector2.zero;
            return s_SceneView != null && s_SceneView.camera != null &&
                Omni.Logical.SceneViewViewportController.TryProjectTrackballPosition(
                    s_SceneView, in logical, out Vector3 _, out screen, out float _);
        }

        /// <summary>論理位置へ論理メートルの差分を足します。</summary>
        private static bool TryOffset(
            in Omni.Logical.Position3 origin, in Omni.Logical.Vector3 delta, out Omni.Logical.Position3 result)
        {
            return Omni.Logical.Position3.TryAdd(origin, delta, out result);
        }

        /// <summary>
        /// 対象の「見かけの大きさ」を、描画結果だけから測ります。
        /// </summary>
        /// <remarks>
        /// <para>
        /// カメラ⇔対象の距離が変われば見かけの大きさは必ず変わります。これはレンダリング結果
        /// だけで決まるので、<b>論理座標の読み取り関数に一切依存しません</b>。読み取りが
        /// 信用できるかどうかを争っている場面で、争いの外側にある基準として使えます。
        /// </para>
        /// <para>
        /// 対象の論理位置を中心に半径<paramref name="radiusMetres"/>の6点(±X/±Y/±Z)を置き、
        /// 画面へ投影した点群の<b>重心まわりRMS半径</b>を返します。
        /// </para>
        /// <para>
        /// <b>最大ペア間距離ではなくRMSを使うのは、向きに厳密に不変だからです。</b>
        /// 八面体の最大ペア間距離は視線が軸方向なら2r、対角方向なら1.633rと、
        /// 向きだけで最大18%変わります。オービットはまさに向きを変える操作なので、
        /// それでは距離の変化と見分けが付きません。一方RMSは、法線nの平面への投影で
        /// <c>Σ|P_proj|² = Σ(r² − (P·n)²) = 6r² − 2r²(nx²+ny²+nz²) = 4r²</c> となり、
        /// nに依存しません（点群の対称性による）。
        /// </para>
        /// <para>
        /// <b>必ずステップの<c>Sample</c>から呼びます。</b><c>Act</c>の内側から呼ぶと、その間に
        /// 描画もカメラTransformの再同期も走らないため投影行列が前回描画のままになり、何度
        /// 呼んでも同じ値が返ります（実際にそれで「画面移動0px」という無意味な観測を得ました）。
        /// </para>
        /// </remarks>
        private static bool TryMeasureApparentSize(
            in Omni.Logical.Position3 target, in Omni.Logical.Scalar radiusMetres,
            out float rmsRadiusPixels, out Vector2 centreScreen)
        {
            rmsRadiusPixels = 0f;
            centreScreen = Vector2.zero;
            if (radiusMetres.IsNegative || radiusMetres.IsZero ||
                !TryProjectPoint(in target, out centreScreen) ||
                !Omni.Logical.Scalar.TryNegate(radiusMetres, out Omni.Logical.Scalar negativeRadius))
            {
                return false;
            }

            var offsets = new Omni.Logical.Vector3[]
            {
                new Omni.Logical.Vector3(radiusMetres, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                new Omni.Logical.Vector3(negativeRadius, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, radiusMetres, Omni.Logical.Scalar.Zero),
                new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, negativeRadius, Omni.Logical.Scalar.Zero),
                new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, radiusMetres),
                new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, negativeRadius),
            };

            var probes = new Vector2[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                if (!TryOffset(in target, in offsets[i], out Omni.Logical.Position3 probe) ||
                    !TryProjectPoint(in probe, out probes[i]))
                {
                    // 1点でも落ちたら推定値を捏造せず失敗させます。
                    return false;
                }
            }

            var centroid = Vector2.zero;
            for (int i = 0; i < probes.Length; i++)
            {
                centroid += probes[i];
            }

            centroid /= probes.Length;

            float sumOfSquares = 0f;
            for (int i = 0; i < probes.Length; i++)
            {
                float dx = probes[i].x - centroid.x;
                float dy = probes[i].y - centroid.y;
                sumOfSquares += (dx * dx) + (dy * dy);
            }

            rmsRadiusPixels = Mathf.Sqrt(sumOfSquares / probes.Length);
            return float.IsFinite(rmsRadiusPixels);
        }

        /// <summary>ドライバが実際にオービットする対象の論理位置を返します。</summary>
        private static bool TryResolveOrbitTarget(out Omni.Logical.Position3 target)
        {
            return TryResolveOrbitTarget(out target, out TrackballOrbitTargetMode _);
        }

        /// <summary>ドライバが解決した対象と、その解決元を返します。</summary>
        private static bool TryResolveOrbitTarget(
            out Omni.Logical.Position3 target, out TrackballOrbitTargetMode mode)
        {
            target = Omni.Logical.Position3.Zero;
            mode = TrackballOrbitTargetMode.PivotFallback;
            return Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) &&
                Omni.Logical.SceneViewViewportController.TryResolveTrackballTarget(
                    s_SceneView, in snapshot.FocusPivot, out target,
                    out Vector2 _, out Vector3 _, out mode);
        }

        /// <summary>
        /// Alt+左ドラッグでTrackball Orbitを実際に駆動し、対象の見かけの大きさから
        /// カメラ⇔対象の距離が保たれるか(I4)と、経路が固定されるか(I5)を観測します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Phase Eの不変条件監査がI4とI5をFAILと判定しましたが、いずれも実機のAlt+ドラッグでしか
        /// 再現できず、当時のハーネスにはマウスイベントを生成する手段がありませんでした。
        /// <b>「実行時に検証する手段がリポジトリに存在しない」こと自体が所見だった</b>ので、
        /// まずその手段を作ってから判定します。
        /// </para>
        /// <para>
        /// <b>ドラッグは1ステップ内で連続して送ります。</b>ステップを分けて間にRepaintを挟むと、
        /// その描画パスで<c>OmniTrackballOrbitDriver</c>の「hotControlを他に奪われたら通常経路へ
        /// 返す」ガードが働いて<c>EndOrbit</c>してしまい、2回目以降のMouseDragがドライバへ
        /// 届きません（実測で確認）。
        /// </para>
        /// <para>
        /// <b>測定は必ずステップの<c>Sample</c>で行います。</b><c>Tick</c>は
        /// <c>Act</c> → <c>Repaint()</c>×3 → <c>Sample</c> の順で回るため、<c>Sample</c>の時点では
        /// 描画とカメラTransformの再同期が済んでいます。以前は<c>Act</c>の内側で観測しており、
        /// 同期送信の間に描画が走らないせいで投影行列も<c>camera.transform.position</c>も
        /// 更新されず、<b>3つの測定値がすべて無意味になっていました</b>
        /// （画面移動が常に0px、論理距離が読み取り関数ごとに桁で食い違う、など）。
        /// </para>
        /// <para>
        /// ドライバが実際に掴んだかどうかを必ず確認します。Unity標準Orbitが処理しただけでも
        /// 「経路は不変・距離も不変」という同じ出力になるため、これが無いと沈黙をPASSと
        /// 読むことになります。
        /// </para>
        /// </remarks>
        private static void BuildTrackballOrbit(in Omni.Logical.Scalar distanceFromZero)
        {
            // 開始位置は毎回決め直し、前のシナリオに依存させません。
            bool far = distanceFromZero > TrackballOrbitNearDistanceMetres;
            Omni.Logical.Scalar start = far ? distanceFromZero : TrackballOrbitNearDistanceMetres;
            AddHeader(
                far
                    ? $"[trackball-orbit-far] 原点距離 {start} m でAlt+左ドラッグを駆動する"
                    : $"[trackball-orbit] 原点距離 {start} m でAlt+左ドラッグを駆動する");

            var paths = new List<string>();
            var phases = new List<string>();
            var sends = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasBefore = false;
            bool hasAfter = false;
            bool hasBeforeProjection = false;
            bool hasAfterProjection = false;
            TrackballOrbitTargetMode beforeTargetMode =
                TrackballOrbitTargetMode.PivotFallback;
            TrackballOrbitTargetMode afterTargetMode =
                TrackballOrbitTargetMode.PivotFallback;
            float beforeSize = 0f;
            float afterSize = 0f;
            float beforeFine = 0f;
            float afterFine = 0f;
            bool hasBeforeFine = false;
            bool hasAfterFine = false;
            Omni.Logical.Scalar beforeDistance = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar afterDistance = Omni.Logical.Scalar.Zero;
            bool hasBeforeDistance = false;
            bool hasAfterDistance = false;
            float beforeCameraDistance = 0f;
            float afterCameraDistance = 0f;
            Vector2 beforeCentre = Vector2.zero;
            Vector2 afterCentre = Vector2.zero;
            Omni.Logical.Position3 target = Omni.Logical.Position3.Zero;
            Quaternion startRotation = Quaternion.identity;
            float rotationDegrees = 0f;
            var fixture = new TrackballFixture();

            Steps.Add(new Step
            {
                Act = () =>
                {
                    // ズームも決め打ちします。cameraDistance が変わると見かけの大きさも
                    // 変わるため、これを前の実行から引き継ぐと測定が交絡します。
                    s_SceneView.size = TrackballOrbitViewSizeMetres;
                    MoveTo(start);
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    // 対象はシーンの中身に依存させない一時オブジェクトです。
                    fixture.RestoreSelection = Selection.activeGameObject;
                    fixture.HasRestoreSelection = true;
                    fixture.TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = fixture.TempTarget.AddComponent<Omni.Logical.Transform>();
                    if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 camera))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetPosition(
                                camera, forward, TrackballTargetOffsetMetres, out Omni.Logical.Vector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = fixture.TempTarget;

                    fixture.RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    fixture.HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    // MoveToの直後は以前のPinnedToOrigin proxyが残り得ます。Observer中心を切り替えた
                    // この時点で同じ論理正本を再コミットし、最初のMouseDownまでに正しいproxyへ揃えます。
                    enabled = Omni.Logical.WarpCameraSelection.Resolve(state) != null &&
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 committedCamera) &&
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, committedCamera, s_SceneView.rotation) &&
                        TryPlaceTrackballFixtureTarget(logical);
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = fixture.RestoreObserverMode;
                    }
                },
                Sample = () =>
                {
                    // 描画後に測ることで、投影行列とカメラTransformを同じフレームへ揃えます。
                    if (!enabled)
                    {
                        return;
                    }

                    startRotation = s_SceneView.rotation;
                    beforeCameraDistance = s_SceneView.cameraDistance;
                    hasBeforeProjection =
                        TryResolveOrbitTarget(out target, out beforeTargetMode) &&
                        TryProjectPoint(target, out beforeCentre);
                    hasBefore = hasBeforeProjection && TryMeasureApparentSize(
                        target, OrbitProbeRadiusMetres,
                        out beforeSize, out Vector2 _);
                    hasBeforeFine = hasBeforeProjection && TryMeasureApparentSize(
                        target, OrbitProbeRadiusFineMetres,
                        out beforeFine, out Vector2 _);
                    hasBeforeDistance = TryResolveOrbitDistance(out beforeDistance);
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    s_SceneView.Focus();
                    Vector2 cursor = ViewportCentre();
                    Vector2 step = ResolveVerificationOrbitStep(s_SceneView.camera);

                    bool downUsed = SendMouse(
                        EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("down", downUsed, GUIUtility.hotControl));
                    RecordOrbitState(paths, phases);

                    for (int i = 0; i < 3; i++)
                    {
                        cursor += step;
                        bool dragUsed = SendMouse(
                            EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                        sends.Add(DescribeSend("drag", dragUsed, GUIUtility.hotControl));
                        RecordOrbitState(paths, phases);
                    }

                    bool upUsed = SendMouse(
                        EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("up", upUsed, GUIUtility.hotControl));
                    RecordOrbitState(paths, phases);

                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    rotationDegrees = Quaternion.Angle(startRotation, s_SceneView.rotation);
                    afterCameraDistance = s_SceneView.cameraDistance;
                    hasAfterProjection =
                        TryResolveOrbitTarget(
                            out Omni.Logical.Position3 afterTarget, out afterTargetMode) &&
                        TryProjectPoint(afterTarget, out afterCentre);
                    hasAfter = hasAfterProjection && TryMeasureApparentSize(
                        afterTarget, OrbitProbeRadiusMetres, out afterSize, out Vector2 _);
                    hasAfterFine = hasAfterProjection && TryMeasureApparentSize(
                        afterTarget, OrbitProbeRadiusFineMetres,
                        out afterFine, out Vector2 _);
                    hasAfterDistance = TryResolveOrbitDistance(out afterDistance);
                },
            });

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  経路: {string.Join(", ", paths)}");
                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");
                    Report.AppendLine($"  合成イベント: {string.Join(" ", sends)}");
                    Report.AppendLine($"  回転量: {rotationDegrees:G4}度");

                    if (!HasTrackballOrbitDriverPhase(phases))
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。" +
                            "この結果はTrackballの検証になっていません。");
                        return;
                    }

                    if (rotationDegrees <= 0.5f)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: 一度も回転していません。オービットの検証になっていません。");
                        return;
                    }

                    if (!hasBeforeProjection || !hasAfterProjection)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: GPU相当のcamera-relative投影で選択対象を測れませんでした。");
                        return;
                    }

                    Report.AppendLine(
                        $"  オービット対象: 前={beforeTargetMode} 後={afterTargetMode}");
                    if (beforeTargetMode != TrackballOrbitTargetMode.ActiveSelection ||
                        afterTargetMode != TrackballOrbitTargetMode.ActiveSelection)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: 明示選択した検証対象ではなく、論理pivotへフォールバックしました。");
                        return;
                    }

                    float screenDrift = (afterCentre - beforeCentre).magnitude;
                    Report.AppendLine($"  対象のGPU相当画面座標のズレ: {screenDrift:G4}px");
                    Report.AppendLine(
                        $"  cameraDistance: 前={beforeCameraDistance:G6} 後={afterCameraDistance:G6}");

                    if (!Mathf.Approximately(beforeCameraDistance, afterCameraDistance))
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: オービット中に cameraDistance が変化しました。");
                        return;
                    }

                    Report.AppendLine(
                        $"  カメラ⇔対象の論理距離: 前={beforeDistance}m 後={afterDistance}m");
                    if (!hasBeforeDistance || !hasAfterDistance ||
                        beforeDistance.IsNegative || beforeDistance.IsZero ||
                        !Omni.Logical.Scalar.TryDivide(
                            afterDistance, beforeDistance, out Omni.Logical.Scalar logicalRatio) ||
                        !logicalRatio.TryToFloat(out float distanceRatio))
                    {
                        MarkFailed();
                        Report.AppendLine("  FAIL: 論理距離を測れませんでした。");
                        return;
                    }

                    Report.AppendLine($"  論理距離の比={distanceRatio:G4}");
                    if (!float.IsFinite(distanceRatio) ||
                        distanceRatio > 1.05f || distanceRatio < 0.95f)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL(I4): オービット中にカメラ⇔対象の論理距離が" +
                            "保存されていません。");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  PASS(I4): カメラ⇔対象の論理距離は保存されました。");
                    }

                    if (hasBefore && hasAfter &&
                        beforeSize >= MinimumApparentSizePixels &&
                        afterSize >= MinimumApparentSizePixels)
                    {
                        float coarseRatio = beforeSize / afterSize;
                        Report.AppendLine(
                            $"  補助RMS半径(r={OrbitProbeRadiusMetres}m): " +
                            $"前={beforeSize:G4}px 後={afterSize:G4}px → 比={coarseRatio:G4}");

                        if (hasBeforeFine && hasAfterFine &&
                            beforeFine >= MinimumApparentSizePixels &&
                            afterFine >= MinimumApparentSizePixels)
                        {
                            float fineRatio = beforeFine / afterFine;
                            float probeGap = Mathf.Abs(coarseRatio - fineRatio);
                            Report.AppendLine(
                                $"  補助RMS半径(r={OrbitProbeRadiusFineMetres}m): " +
                                $"前={beforeFine:G4}px 後={afterFine:G4}px → 比={fineRatio:G4}");
                            Report.AppendLine(
                                $"  補助探針半径による比の差={probeGap:G3}（遠近法の寄与）");
                        }
                        else
                        {
                            Report.AppendLine(
                                "  NOTE: 細い補助探針はサブピクセルのため、論理距離でのみ判定しました。");
                        }
                    }
                    else
                    {
                        Report.AppendLine(
                            "  NOTE: 外部Observerで補助探針がサブピクセルのため、" +
                            "GPU相当投影と論理距離で判定しました。");
                    }

                    bool validProxyHandoff = paths.Count > 0;
                    bool observedObserverWarped = false;
                    foreach (string path in paths)
                    {
                        if (path == "Native")
                        {
                            validProxyHandoff &= !observedObserverWarped;
                        }
                        else if (path == "ObserverWarped")
                        {
                            observedObserverWarped = true;
                        }
                        else
                        {
                            validProxyHandoff = false;
                        }
                    }

                    if (validProxyHandoff)
                    {
                        Report.AppendLine(
                            "  PASS(I5): 物理proxyは同一経路または Native → ObserverWarped の" +
                            "単調handoffで、論理正本を連続に表しました。");
                    }
                    else
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL(I5): 物理proxyがNone/PinnedまたはObserverWarpedからNativeへ" +
                            "戻りました。論理正本の連続性を保証できません。");
                    }
                },
            });
            AppendTrackballFixtureRestoreStep(fixture);
        }
        /// <summary>
        /// 実入力のTrackball Orbitと、その実適用論理Quaternionの厳密逆で開始位置へ戻れるかを検証します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 外部ObserverのRadial表示では、論理正本を守るため画面上のanchor移動を許容します。
        /// そのため同じ画面座標列を逆再生しても、一般には同じ論理操作の逆にはなりません。
        /// 実入力の捕捉・回転・選択anchorは別途このシナリオの往路で確認します。
        /// </para>
        /// <para>
        /// 復路は、Routerがforwardで論理正本へ実際に適用した正規化済み
        /// <see cref="Omni.Logical.Quaternion"/>の共役を、float境界を再通過させず同じController coreへ
        /// 渡します。これにより、固定小数点coreの可逆性だけを測り、Unityのfloat Quaternionを
        /// 独立に再合成した1 ULP級の残差を混ぜません。
        /// </para>
        /// </remarks>
        private static void BuildTrackballReversibility(in Omni.Logical.Scalar distanceFromZero)
        {
            Omni.Logical.Scalar targetDistance = distanceFromZero;
            AddHeader(
                $"[trackball-reversible] 原点距離 {targetDistance} m で往復オービットする");

            var phases = new List<string>();
            var notes = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasStart = false;
            bool hasTarget = false;
            bool hasForwardAppliedRotation = false;
            bool hasExactCoreReverse = false;
            Omni.Logical.Quaternion forwardAppliedRotation = Omni.Logical.Quaternion.Identity;
            Omni.Logical.Position3 target = Omni.Logical.Position3.Zero;
            Omni.Logical.Position3 startCamera = Omni.Logical.Position3.Zero;
            Quaternion startRotationForCheck = Quaternion.identity;
            var fixture = new TrackballFixture();

            Steps.Add(new Step { Act = () => MoveTo(targetDistance) });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    fixture.RestoreSelection = Selection.activeGameObject;
                    fixture.HasRestoreSelection = true;
                    fixture.TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = fixture.TempTarget.AddComponent<Omni.Logical.Transform>();
                    if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 camera))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetPosition(
                                camera, forward, TrackballTargetOffsetMetres, out Omni.Logical.Vector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = fixture.TempTarget;

                    fixture.RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    fixture.HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    // MoveToの直後は以前のPinnedToOrigin proxyが残り得ます。Observer中心を切り替えた
                    // この時点で同じ論理正本を再コミットし、最初のMouseDownまでに正しいproxyへ揃えます。
                    enabled = Omni.Logical.WarpCameraSelection.Resolve(state) != null &&
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 committedCamera) &&
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, committedCamera, s_SceneView.rotation) &&
                        TryPlaceTrackballFixtureTarget(logical);
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = fixture.RestoreObserverMode;
                    }
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    hasStart = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        s_SceneView, out startCamera);
                    Quaternion startRotation = s_SceneView.rotation;
                    startRotationForCheck = startRotation;

                    hasTarget =
                        TryResolveOrbitTarget(
                            out target, out TrackballOrbitTargetMode targetMode) &&
                        targetMode == TrackballOrbitTargetMode.ActiveSelection;

                    var outward = new Vector2(12.0f, 4.0f);
                    DragOrbit(ViewportCentre(), outward, 6, phases);
                    hasForwardAppliedRotation =
                        OmniSceneNavigationGestureRouter.TryGetLastCompletedOrbitRotation(
                            s_SceneView,
                            out forwardAppliedRotation);
                    if (!hasForwardAppliedRotation)
                    {
                        notes.Add("往路で実適用した論理回転差分を取得できませんでした。");
                    }
                    // 「戻れた」のか「そもそも動いていない」のかを区別するため、回転量も見ます。
                    notes.Add(
                        $"往路の回転量={Quaternion.Angle(startRotation, s_SceneView.rotation):G4}度");

                    if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 afterOutward) && hasStart)
                    {
                        if (TrySeparation(startCamera, afterOutward, out Omni.Logical.Scalar outwardDistance))
                        {
                            notes.Add($"往路後の移動量={outwardDistance}m");
                        }
                        else
                        {
                            notes.Add("往路後の移動量=測定不可");
                        }
                    }

                },
            });

            // 往路の実入力は上で検証済みです。外部Observerでは論理正本を守るため画面上の
            // anchor移動を許容するので、「同じ画面座標列の逆再生」は同じ操作の逆ではありません。
            // ここでは往路で実際に使ったControllerの回転差分を、正本に対して厳密に逆適用します。
            // ポインタ⇔Trackballベクトルの逆変換自体は OmniTrackballOrbitMathTests が別途固定します。
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                        return;
                    }

                    hasExactCoreReverse = hasTarget &&
                        hasForwardAppliedRotation &&
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 afterForwardCamera) &&
                        Omni.Logical.Quaternion.TryConjugate(
                            forwardAppliedRotation, out Omni.Logical.Quaternion inverseAppliedRotation) &&
                        Omni.Logical.SceneViewViewportController.TryApplyTrackballOrbitAroundTarget(
                            s_SceneView,
                            TrackballOrbitTargetMode.ActiveSelection,
                            target,
                            afterForwardCamera,
                            inverseAppliedRotation,
                            s_SceneView.cameraDistance,
                            startRotationForCheck);
                    notes.Add(
                        hasExactCoreReverse
                            ? "正本へController回転差分の厳密逆を適用しました。"
                            : "Controller回転差分の厳密逆を適用できませんでした。");

                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");
                    foreach (string note in notes)
                    {
                        Report.AppendLine($"  {note}");
                    }

                    if (!HasTrackballOrbitDriverPhase(phases))
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。");
                        return;
                    }

                    if (!hasExactCoreReverse)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: Controller回転差分の厳密逆を適用できませんでした。");
                        return;
                    }

                    if (notes.Exists(note => note.Contains("往路の回転量=0")))
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: 往路で一度も回転していません。可逆性の検証になっていません。");
                        return;
                    }

                    if (!hasStart ||
                        !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 endCamera) ||
                        !TrySeparation(startCamera, endCamera, out Omni.Logical.Scalar drift))
                    {
                        MarkFailed();
                        Report.AppendLine("  FAIL: 論理カメラ位置を観測できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  往復後の開始位置からのズレ={drift}m");

                    // Quaternionの角度は表示境界なのでfloatです。
                    float netRotation =
                        Quaternion.Angle(startRotationForCheck, s_SceneView.rotation);
                    Report.AppendLine($"  往復後の正味の回転量={netRotation:G4}度");
                    if (netRotation > 0.5f)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: Controller回転差分の厳密逆後も姿勢が開始値へ戻りませんでした。");
                        return;
                    }

                    if (drift > TrackballReversibilityToleranceMetres)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: 往復オービットで開始位置へ戻れませんでした。" +
                            "オービットを繰り返すたびに視点が流されます。");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  PASS: 往復オービットで開始位置へ戻れました。" +
                            "オービット中の論理距離の変化は蓄積しません。");
                    }
                },
            });
            AppendTrackballFixtureRestoreStep(fixture);
        }
        /// <summary>
        /// 指定開始位置からAlt+左ドラッグを1ジェスチャぶん送り、終了位置を返します。
        /// </summary>
        private static Vector2 DragOrbit(
            Vector2 startCursor, Vector2 step, int count, List<string> phases)
        {
            s_SceneView.Focus();
            Vector2 cursor = startCursor;
            SendMouse(EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
            phases.Add(DescribeTrackballPhase());

            for (int i = 0; i < count; i++)
            {
                cursor += step;
                SendMouse(EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                phases.Add(DescribeTrackballPhase());
            }

            SendMouse(EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
            return cursor;
        }


        /// <summary>2つの論理位置の距離をLogicalScalarで返します。</summary>
        private static bool TrySeparation(
            in Omni.Logical.Position3 a, in Omni.Logical.Position3 b, out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Position3.TryDifference(a, b, out Omni.Logical.Vector3 relative) &&
                Omni.Logical.Vector3.TryLength(relative, out distance);
        }

        /// <summary>
        /// 表現可否の境界をまたぐAlt+左ドラッグで、論理Trackballと物理proxy handoffを検証します。
        /// </summary>
        /// <remarks>
        /// Navigatorは各dragで開始eyeと固定targetから論理カメラを直接再構成します。したがって
        /// <see cref="Omni.Logical.SceneViewViewportController.PivotWritePath"/>は操作の順逆写像ではなく、
        /// 同じ正本をScene Viewへ表す物理proxyの選択です。NativeからObserverWarpedへの単調な一回の
        /// handoffは正常系として、論理eyeとtargetの距離が連続であること、Pinned/None/往復遷移が
        /// 出ないことを検証します。
        /// </remarks>
        private static void BuildTrackballOrbitBoundary()
        {
            AddHeader("[trackball-boundary] 表現可否の境界をまたぐ位置でAlt+左ドラッグする");

            var paths = new List<string>();
            var phases = new List<string>();
            var margins = new List<Omni.Logical.Scalar>();
            var orbitDistances = new List<Omni.Logical.Scalar>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasBefore = false;
            bool hasAfter = false;
            float beforeSize = 0f;
            float afterSize = 0f;
            Vector2 beforeCentre = Vector2.zero;
            Vector2 afterCentre = Vector2.zero;
            Omni.Logical.Position3 target = Omni.Logical.Position3.Zero;
            var fixture = new TrackballFixture();

            Steps.Add(new Step
            {
                Act = () =>
                {
                    s_SceneView.size = TrackballOrbitViewSizeMetres;

                    // Scene View側のcameraDistanceだけは物理floatなので、境界でLogicalへ写します。
                    if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                        !Omni.Logical.Scalar.TryFromFloat(
                            s_SceneView.cameraDistance, out Omni.Logical.Scalar cameraDistance) ||
                        !Omni.Logical.Scalar.TrySubtract(limit, cameraDistance, out Omni.Logical.Scalar start) ||
                        start.IsNegative)
                    {
                        throw new InvalidOperationException(
                            "Cannot construct the logical trackball boundary start position.");
                    }

                    MoveTo(start);
                },
            });

            // 余裕を実測して位置を補正します。Logical空間の差分として補正するため、
            // 大きなカメラ座標でもfloatへ戻しません。
            for (int i = 0; i < 2; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        if (!TryResolveBoundaryMargin(out Omni.Logical.Scalar margin) ||
                            !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                s_SceneView, out Omni.Logical.Position3 camera) ||
                            !TryMagnitude(camera, out Omni.Logical.Scalar current) ||
                            !Omni.Logical.Scalar.TrySubtract(
                                margin, BoundaryTargetMarginMetres,
                                out Omni.Logical.Scalar correction) ||
                            !Omni.Logical.Scalar.TryAdd(
                                current, correction, out Omni.Logical.Scalar corrected) ||
                            corrected.IsNegative)
                        {
                            return;
                        }

                        MoveTo(corrected);
                    },
                });
            }

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    fixture.RestoreSelection = Selection.activeGameObject;
                    fixture.HasRestoreSelection = true;
                    fixture.TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = fixture.TempTarget.AddComponent<Omni.Logical.Transform>();
                    if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 camera))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetPosition(
                                camera, forward, TrackballTargetOffsetMetres, out Omni.Logical.Vector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = fixture.TempTarget;

                    fixture.RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    fixture.HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    // MoveToの直後は以前のPinnedToOrigin proxyが残り得ます。Observer中心を切り替えた
                    // この時点で同じ論理正本を再コミットし、最初のMouseDownまでに正しいproxyへ揃えます。
                    enabled = Omni.Logical.WarpCameraSelection.Resolve(state) != null &&
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out Omni.Logical.Position3 committedCamera) &&
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, committedCamera, s_SceneView.rotation) &&
                        TryPlaceTrackballFixtureTarget(logical);
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = fixture.RestoreObserverMode;
                    }
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    if (TryResolveBoundaryMargin(out Omni.Logical.Scalar margin))
                    {
                        margins.Add(margin);
                    }

                    hasBefore = TryResolveOrbitTarget(out target) &&
                        TryMeasureApparentSize(
                            target, OrbitProbeRadiusFineMetres,
                            out beforeSize, out beforeCentre);
                    if (TryResolveOrbitDistance(out Omni.Logical.Scalar distance))
                    {
                        orbitDistances.Add(distance);
                    }
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    s_SceneView.Focus();
                    Vector2 cursor = ViewportCentre();
                    SendMouse(EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    RecordOrbitState(paths, phases);

                    for (int i = 0; i < 10; i++)
                    {
                        var step = new Vector2(24.0f, 8.0f);
                        cursor += step;
                        SendMouse(EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                        RecordOrbitState(paths, phases);
                        if (TryResolveOrbitDistance(out Omni.Logical.Scalar distance))
                        {
                            orbitDistances.Add(distance);
                        }

                        if (TryResolveBoundaryMargin(out Omni.Logical.Scalar margin))
                        {
                            margins.Add(margin);
                        }
                    }

                    SendMouse(EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    RecordOrbitState(paths, phases);
                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    if (TryResolveBoundaryMargin(out Omni.Logical.Scalar margin))
                    {
                        margins.Add(margin);
                    }

                    hasAfter = TryMeasureApparentSize(
                        target, OrbitProbeRadiusFineMetres,
                        out afterSize, out afterCentre);
                    if (TryResolveOrbitDistance(out Omni.Logical.Scalar distance))
                    {
                        orbitDistances.Add(distance);
                    }
                },
            });

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  経路: {string.Join(", ", paths)}");
                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");

                    if (!HasTrackballOrbitDriverPhase(phases))
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。");
                        return;
                    }

                    if (margins.Count < 2)
                    {
                        MarkFailed();
                        Report.AppendLine("  FAIL: 境界までの余裕を観測できませんでした。");
                        return;
                    }

                    Omni.Logical.Scalar minMargin = margins[0];
                    Omni.Logical.Scalar maxMargin = margins[0];
                    for (int i = 1; i < margins.Count; i++)
                    {
                        if (margins[i] < minMargin)
                        {
                            minMargin = margins[i];
                        }

                        if (margins[i] > maxMargin)
                        {
                            maxMargin = margins[i];
                        }
                    }

                    Report.AppendLine(
                        $"  境界までの余裕: 最小={minMargin}m 最大={maxMargin}m " +
                        $"(負なら表現不能側)");

                    // 本当にまたいだかを確認します。またいでいないなら、このシナリオは
                    // I5について何も言えていません。
                    if (minMargin > Omni.Logical.Scalar.Zero || maxMargin < Omni.Logical.Scalar.Zero)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL: ドラッグ中に境界をまたぎませんでした。" +
                            "この結果はI5の検証になっていません（開始位置を調整してください）。");
                        return;
                    }

                    if (hasBefore && hasAfter &&
                        beforeSize >= MinimumApparentSizePixels &&
                        afterSize >= MinimumApparentSizePixels)
                    {
                        float ratio = beforeSize / afterSize;
                        float drift = (afterCentre - beforeCentre).magnitude;
                        Report.AppendLine(
                            $"  見かけの大きさ(RMS半径 r={OrbitProbeRadiusFineMetres}m): " +
                            $"前={beforeSize:G4}px 後={afterSize:G4}px → 比={ratio:G4}");
                        Report.AppendLine($"  対象の画面上のズレ: {drift:G4}px");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  注意: 見かけの大きさを測れませんでした（絵の健全性は未確認）。");
                    }

                    if (orbitDistances.Count < 2 || orbitDistances[0].IsZero ||
                        orbitDistances[0].IsNegative)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL(I5): handoff前後の論理eye⇔target距離を観測できませんでした。");
                        return;
                    }

                    bool distanceContinuous = true;
                    float finalDistanceRatio = 0.0f;
                    for (int i = 0; i < orbitDistances.Count; i++)
                    {
                        Omni.Logical.Scalar distance = orbitDistances[i];
                        if (distance.IsNegative || distance.IsZero ||
                            !Omni.Logical.Scalar.TryDivide(
                                distance, orbitDistances[0], out Omni.Logical.Scalar ratio) ||
                            !ratio.TryToFloat(out float ratioFloat) ||
                            !float.IsFinite(ratioFloat) ||
                            ratioFloat < 0.95f || ratioFloat > 1.05f)
                        {
                            distanceContinuous = false;
                            break;
                        }

                        finalDistanceRatio = ratioFloat;
                    }

                    Report.AppendLine(
                        $"  論理eye⇔target距離: 開始={orbitDistances[0]}m " +
                        $"最終={orbitDistances[orbitDistances.Count - 1]}m 比={finalDistanceRatio:G4}");
                    if (!distanceContinuous)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL(I5): proxy handoff中に論理eye⇔target距離が連続ではありません。");
                        return;
                    }

                    int firstObserverWarped = paths.IndexOf("ObserverWarped");
                    bool validHandoff = firstObserverWarped > 0;
                    for (int i = 0; validHandoff && i < paths.Count; i++)
                    {
                        string expected = i < firstObserverWarped ? "Native" : "ObserverWarped";
                        validHandoff = paths[i] == expected;
                    }

                    if (!validHandoff)
                    {
                        MarkFailed();
                        Report.AppendLine(
                            "  FAIL(I5): 境界handoffが Native→ObserverWarped の単調な一回遷移ではありません。" +
                            "Pinned/None・復帰・複数往復は論理操作とproxyの対応を検証不能にします。");
                        return;
                    }

                    Report.AppendLine(
                        "  PASS(I5): Native→ObserverWarpedの一回handoff中も、" +
                        "論理eye⇔target距離を維持しました。");
                },
            });
            AppendTrackballFixtureRestoreStep(fixture);
        }
        /// <summary>
        /// 表現可否の境界までの余裕を返します（負なら表現不能側）。
        /// </summary>
        /// <remarks>
        /// <c>TryResolveNativeGizmoPivot</c> が使う判定と同じ量
        /// <c>limit − (|LogicalPivot| + cameraDistance)</c> です。
        /// これを見ることで「本当に境界をまたいだのか」を確認できます。
        /// </remarks>
        private static bool TryResolveBoundaryMargin(out Omni.Logical.Scalar margin)
        {
            margin = Omni.Logical.Scalar.Zero;
            if (s_SceneView == null || s_SceneView.camera == null ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) ||
                !TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryMagnitude(snapshot.Pivot, out Omni.Logical.Scalar pivotMagnitude) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    s_SceneView.cameraDistance, out Omni.Logical.Scalar offsetMagnitude) ||
                offsetMagnitude.IsNegative ||
                !Omni.Logical.Scalar.TryAdd(
                    pivotMagnitude, offsetMagnitude, out Omni.Logical.Scalar total))
            {
                return false;
            }

            return Omni.Logical.Scalar.TrySubtract(limit, total, out margin);
        }

        /// <summary>
        /// オービット1手ぶんの、<b>描画に依存しない</b>状態だけを記録します。
        /// </summary>
        /// <remarks>
        /// これは<c>Act</c>の内側から同期的に呼ばれます。<c>PivotWritePath</c>と
        /// <c>TrackballOrbitPhase</c>はどちらもその場の状態なので同期取得で正しく読めますが、
        /// <b>投影やカメラ位置に依存する量をここで測ってはいけません</b>——サンプルの間に描画が
        /// 走らないため、前回描画時の行列とカメラ位置のまま固定された値が返ります。
        /// 距離や画面座標の測定はステップの<c>Sample</c>で行ってください。
        /// </remarks>
        private static void RecordOrbitState(List<string> paths, List<string> phases)
        {
            paths.Add(DescribePath());
            phases.Add(DescribeTrackballPhase());
        }

        /// <summary>
        /// NavigatorのTrackball Orbitドライバが実際に入力を掴んだ診断状態を返します。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniSceneNavigationGestureRouter"/>はNavigator経由の入力を
        /// <c>Navigator: Orbit:</c>接頭辞で記録します。この検証は表示文言ではなく、
        /// ドライバが少なくとも一度は実行されたことだけを確認します。
        /// </remarks>
        private static bool HasTrackballOrbitDriverPhase(List<string> phases)
        {
            if (phases == null)
            {
                return false;
            }

            return phases.Exists(phase =>
                !string.IsNullOrEmpty(phase) &&
                phase.StartsWith("Navigator: Orbit:", StringComparison.Ordinal));
        }

        /// <summary>Trackball fixtureを次の統合サブシナリオの前に完全復元します。</summary>
        private static void AppendTrackballFixtureRestoreStep(TrackballFixture fixture)
        {
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (fixture == null)
                    {
                        return;
                    }

                    if (fixture.HasRestoreObserverMode)
                    {
                        OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                        if (state != null)
                        {
                            state.UseGameCameraAsWarpCenter = fixture.RestoreObserverMode;
                        }

                        fixture.HasRestoreObserverMode = false;
                    }

                    if (fixture.HasRestoreSelection)
                    {
                        Selection.activeGameObject = fixture.RestoreSelection;
                        fixture.HasRestoreSelection = false;
                    }

                    if (fixture.TempTarget != null)
                    {
                        UnityEngine.Object.DestroyImmediate(fixture.TempTarget);
                        fixture.TempTarget = null;
                    }
                },
            });
        }
        private static void AppendRestoreStep()
        {
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (s_HasRestoreNavigatorVisible)
                    {
                        OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                            s_SceneView, s_RestoreNavigatorVisible);
                        s_HasRestoreNavigatorVisible = false;
                    }


                    if (s_HasRestoreSize)
                    {
                        s_SceneView.size = s_RestoreSize;
                        s_HasRestoreSize = false;
                    }


                    if (!s_HasRestorePosition)
                    {
                        return;
                    }

                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        s_SceneView, s_RestorePosition, s_RestoreRotation);
                },
            });
        }

        private static void AddHeader(string text)
        {
            Steps.Add(new Step
            {
                Sample = () =>
                {
                    Report.AppendLine(text);
                    s_SectionCount++;
                },
            });
        }

        // 現在の区間の不合格を記録します。
        private static void MarkFailed()
        {
            s_Failed = true;
            FailedSections.Add(s_SectionCount);
        }

        private static void CompleteUnavailable(
            Action<bool, string> completion,
            string message,
            OmniObservationReason reason)
        {
            OmniObservationReport report = OmniObservationReport.Create(
                ObserverName,
                OmniObservationOutcome.Unavailable,
                new[] { reason },
                message);
            completion?.Invoke(false, report.PrependMarker(message));
        }

        /// <summary>
        /// 区間（見出しで区切ったシナリオ）ごとの合否を独立した観測として <see cref="OmniObservationPreconditions.Aggregate"/>
        /// で合成します。区間の外の打ち切り（Scene View が閉じたなど）は不合格の 1 件として加えます。
        /// </summary>
        internal static OmniObservationOutcome AggregateSections(
            int sectionCount, ICollection<int> failedSections, bool interruptedWithFailure)
        {
            var outcomes = new List<OmniObservationOutcome>();
            if (failedSections != null && failedSections.Contains(0))
            {
                // 最初の見出しより前の手順で記録した不合格です。
                outcomes.Add(OmniObservationOutcome.Failed);
            }
            for (int section = 1; section <= sectionCount; section++)
            {
                outcomes.Add(failedSections != null && failedSections.Contains(section)
                    ? OmniObservationOutcome.Failed
                    : OmniObservationOutcome.Passed);
            }
            if (interruptedWithFailure)
            {
                outcomes.Add(OmniObservationOutcome.Failed);
            }

            // 区間が 1 つも無い実行は、観測した量が 0 の不合格ではないので、打ち切りの有無だけで決めます。
            return outcomes.Count == 0
                ? OmniObservationOutcome.Passed
                : OmniObservationPreconditions.Aggregate(outcomes);
        }

        private static void Tick()
        {
            if (s_SceneView == null)
            {
                Finish(false, "Scene View was closed during verification.");
                return;
            }

            if (s_Index >= Steps.Count)
            {
                Finish(!s_Failed, Report.ToString());
                return;
            }

            Step step = Steps[s_Index];
            if (s_Settle == 0)
            {
                step.Act?.Invoke();
            }

            s_SceneView.Repaint();
            s_Settle++;
            if (s_Settle <= SettleFrames)
            {
                return;
            }

            step.Sample?.Invoke();
            s_Settle = 0;
            s_Index++;
        }

        private static void Finish(bool succeeded, string body)
        {
            EditorApplication.update -= Tick;
            s_Running = false;
            Action<bool, string> callback = s_OnComplete;
            s_OnComplete = null;
            s_SceneView = null;
            Steps.Clear();
            OmniObservationOutcome outcome = AggregateSections(
                s_SectionCount, FailedSections, interruptedWithFailure: !succeeded && !s_Failed);
            OmniObservationReport report = OmniObservationReport.Create(
                ObserverName,
                outcome,
                null,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "sections={0}, failedSections={1}",
                    s_SectionCount,
                    FailedSections.Count));
            callback?.Invoke(report.IsPassed, report.PrependMarker(body));
        }

        /// <summary>
        /// 独立な中心差分ヤコビアン予測と実際のScene View差分との相対誤差許容値です。
        /// </summary>
        /// <remarks>
        /// 中心差分の刻みはObserver相対距離の1e-4であり、Scene Viewのpivot入力もfloatです。
        /// 実測誤差（曲線のfloat量子化とGUIイベント境界）を吸収しつつ、原点中心の取り違え・
        /// 単一倍率による成分混合・指数逆写像の再導入を十分な余裕で検出できる35%に固定します。
        /// </remarks>
        private const float ObserverJacobianRelativeErrorTolerance = 0.35f;

        private static bool TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit)
        {
            limit = Omni.Logical.Scalar.Zero;
            return s_SceneView != null &&
                Omni.Logical.Scalar.TryFromFloat(
                    Omni.Logical.SceneViewViewportController.ResolveCameraPivotFloatLimit(s_SceneView),
                    out limit);
        }

        private static bool TryScale(
            in Omni.Logical.Scalar value, float factor, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return float.IsFinite(factor) &&
                Omni.Logical.Scalar.TryFromFloat(factor, out Omni.Logical.Scalar logicalFactor) &&
                Omni.Logical.Scalar.TryMultiply(value, logicalFactor, out result);
        }

        private static Omni.Logical.Scalar ResolveScaledCameraPivotLimit(float factor)
        {
            if (!TryResolveCameraPivotLimit(out Omni.Logical.Scalar limit) ||
                !TryScale(limit, factor, out Omni.Logical.Scalar result))
            {
                throw new InvalidOperationException(
                    "Cannot resolve a scaled logical camera pivot limit.");
            }

            return result;
        }
        private static bool TryAbsolute(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            if (!value.IsNegative)
            {
                result = value;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(value, out result);
        }

        private static bool TryAbsoluteDifference(
            in Omni.Logical.Scalar left, in Omni.Logical.Scalar right, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TrySubtract(left, right, out Omni.Logical.Scalar difference) &&
                TryAbsolute(difference, out result);
        }
        /// <summary>原点から指定距離だけ+X方向へ論理カメラを移動します。</summary>
        private static void MoveTo(in Omni.Logical.Scalar distance)
        {
            var position = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(distance, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
            Omni.Logical.SceneViewViewportController.TryMoveCamera(
                s_SceneView, position, s_SceneView.rotation);
        }

        private static void SetRotation(Quaternion rotation)
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out Omni.Logical.Position3 current))
            {
                return;
            }

            Omni.Logical.SceneViewViewportController.TryMoveCamera(
                s_SceneView, current, rotation);
        }

        private static string DescribePath()
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return "none";
            }

            return snapshot.PivotWritePath.ToString();
        }

        /// <summary>
        /// 監視器がラッチした不変条件の破れを報告し、<b>シナリオを失敗させます</b>。
        /// </summary>
        /// <remarks>
        /// 以前ここは<see cref="Report"/>へ文字列を足すだけで<c>s_Failed</c>を立てていませんでした。
        /// そのため、判定がこの関数しか無いシナリオ（idle / far-idle）は<b>破れがラッチされていても
        /// 必ずPASSを返していました</b>。「全シナリオPASS」が不変条件の成立を意味しない、という
        /// 検証系そのものの欠陥だったため、破れを検出したら失敗させる形へ直しています。
        /// </remarks>
        private static void SampleViolations(string label)
        {
            int kinds = OmniInvariantMonitor.ViolationKindCount;
            if (kinds <= 0)
            {
                // 「破れなし」だけでは、実際に評価して通ったのか、そもそも評価されなかったのかを
                // 区別できません。監視器はイベント種別や飛行中かどうかでSkipするため、
                // 沈黙は「安全」ではなく「見ていない」を意味しうるからです。実際に評価が
                // 走った件数を併記して、この報告が何を根拠にしているかを読めるようにします。
                int evaluated = 0;
                int skipped = 0;
                var skipReasons = new List<string>();
                foreach (OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
                {
                    if (!OmniInvariantMonitor.TryGetLastResult(id, out OmniInvariantResult result))
                    {
                        continue;
                    }

                    if (result.Skipped)
                    {
                        skipped++;
                        skipReasons.Add($"{OmniInvariantMonitor.GetDisplayName(id)}({result.Detail})");
                        continue;
                    }

                    evaluated++;
                }

                Report.AppendLine(
                    $"  {label}: 不変条件の破れなし（実評価 {evaluated} 件 / スキップ {skipped} 件 / " +
                    $"全 {OmniInvariantMonitor.InvariantCount} 件）");
                if (skipReasons.Count > 0)
                {
                    Report.AppendLine($"    スキップ: {string.Join(", ", skipReasons)}");
                }

                if (evaluated <= 0)
                {
                    // 1件も評価されていないなら、このシナリオは不変条件について何も言えていません。
                    // 「破れなし」を成功として報告するのは誤りなので失敗させます。
                    MarkFailed();
                    Report.AppendLine(
                        "    FAIL: 評価された不変条件が1件もありません。監視器が動いていないか、" +
                        "全条件がスキップされています。このシナリオの結果は根拠になりません。");
                }

                return;
            }

            MarkFailed();
            Report.AppendLine($"  {label}: FAIL 破れ {kinds} 種類");
            foreach (OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
            {
                if (!OmniInvariantMonitor.TryGetViolation(id, out OmniInvariantViolation violation))
                {
                    continue;
                }

                Report.AppendLine(
                    $"    {OmniInvariantMonitor.GetDisplayName(id)} x{violation.Count}: " +
                    violation.FirstDetail.Replace(Environment.NewLine, " ").Replace("\n", " "));
            }
        }

        /// <summary>
        /// 診断が直接書き換えるScene View pivotを、次Layoutで吸収すべき検証入力として記録します。
        /// </summary>
        private static bool TryMarkProgrammaticSceneViewPan()
        {
            return Omni.Logical.SceneViewViewportController.TryMarkProgrammaticViewportManipulation(
                s_SceneView);
        }

        /// <summary>
        /// ObserverWarpedの差分受理境界を、シナリオ失敗時だけ読む診断文字列へ整形します。
        /// </summary>
        private static string DescribeObserverInputBoundary()
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return "snapshot=unavailable";
            }

            return
                $"state={snapshot.Pivot}, last={snapshot.LastUnityPivot}, " +
                $"path={snapshot.PivotWritePath}, basis={snapshot.ObserverWarpedBasisSyncPending}, " +
                $"pending={snapshot.NativeViewportInputPending}, " +
                $"kind={snapshot.NativeViewportInputKindMask}/last={snapshot.LastNativeViewportInputKind}, " +
                $"inputRev={snapshot.NativeViewportInputRevision}/" +
                $"{snapshot.NativeViewportInputSceneGuiEventRevision}, " +
                $"basisAt={snapshot.ObserverWarpedBasisInputRevision}/" +
                $"{snapshot.ObserverWarpedBasisSceneGuiEventRevision}, " +
                $"rejected={snapshot.ObserverWarpedRejectedDeltaCount}, " +
                $"reason={snapshot.LastObserverWarpedDeltaRejection}";
        }

        /// <summary>
        /// 実際のObserver中心・実カメラ位置・圧縮空間の移動方向から、局所逆ヤコビアンの
        /// 論理差分を独立に予測します。
        /// </summary>
        /// <remarks>
        /// 本番の<c>TryResolveObserverModeLogicalDelta</c>は呼びません。RadialSettings.TryMapを
        /// 放射・接線の直交3軸で中心差分し、数値ヤコビアンの逆行列を組み立てます。従って
        /// Observer中心を原点と誤認する回帰や、放射/接線を単一倍率へ潰す回帰を検出できます。
        /// </remarks>
        private static bool TryPredictObserverJacobianDelta(
            SceneView sceneView, in Omni.Logical.Position3 logicalCameraPosition, Vector3 mappedDelta,
            out Omni.Logical.Vector3 predictedDelta)
        {
            predictedDelta = Omni.Logical.Vector3.Zero;
            if (sceneView == null || !float.IsFinite(mappedDelta.x) ||
                !float.IsFinite(mappedDelta.y) || !float.IsFinite(mappedDelta.z))
            {
                return false;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if (state == null ||
                !Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, sceneView, in context, out Omni.Logical.Position3 reference) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalCameraPosition, reference, out Omni.Logical.Vector3 relative) ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar distance) ||
                distance.IsZero || !distance.TryToFloat(out float distanceMetres) ||
                !(distanceMetres > 0.0f) || !float.IsFinite(distanceMetres) ||
                !Omni.Logical.Vector3.TryNormalize(relative, out Omni.Logical.Vector3 logicalRadialDirection) ||
                !logicalRadialDirection.TryToFloat3(out float3 radialDirection) ||
                !math.all(math.isfinite(radialDirection)))
            {
                return false;
            }

            // 曲線がfloatで実装されているため、微分刻みが小さすぎるとmap後の差が丸めで消えます。
            // 一方で距離の1e-4を超えると局所一次近似ではなくなるため、下限1m・上限100kmの
            // 範囲に固定します。GalaxyのObserver相対距離(約3億m)では30kmとなり、両条件を満たします。
            float stepMetres = Mathf.Clamp(distanceMetres * 1.0e-4f, 1.0f, 100000.0f);
            if (!Omni.Logical.Scalar.TryFromFloat(stepMetres, out Omni.Logical.Scalar logicalStep))
            {
                return false;
            }

            float3 tangentSeed = math.abs(radialDirection.y) < 0.9f
                ? new float3(0.0f, 1.0f, 0.0f)
                : new float3(1.0f, 0.0f, 0.0f);
            float3 tangentOne = math.normalize(math.cross(radialDirection, tangentSeed));
            float3 tangentTwo = math.cross(radialDirection, tangentOne);
            if (!math.all(math.isfinite(tangentOne)) || !math.all(math.isfinite(tangentTwo)) ||
                math.lengthsq(tangentOne) <= 0.0f || math.lengthsq(tangentTwo) <= 0.0f)
            {
                return false;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
            if (!TryEstimateObserverJacobianScale(
                    curve, relative, radialDirection, logicalStep, out float radialScale) ||
                !TryEstimateObserverJacobianScale(
                    curve, relative, tangentOne, logicalStep, out float tangentOneScale) ||
                !TryEstimateObserverJacobianScale(
                    curve, relative, tangentTwo, logicalStep, out float tangentTwoScale))
            {
                return false;
            }

            float3 mappedDeltaFloat = new float3(mappedDelta.x, mappedDelta.y, mappedDelta.z);
            float3 predictedFloat = radialDirection *
                                      (math.dot(mappedDeltaFloat, radialDirection) / radialScale) +
                                  tangentOne *
                                      (math.dot(mappedDeltaFloat, tangentOne) / tangentOneScale) +
                                  tangentTwo *
                                      (math.dot(mappedDeltaFloat, tangentTwo) / tangentTwoScale);
            return math.all(math.isfinite(predictedFloat)) &&
                Omni.Logical.Vector3.TryFromFloat3(predictedFloat, out predictedDelta);
        }

        /// <summary>
        /// RadialSettings.TryMapの中心差分で、指定した論理方向の局所ヤコビアン倍率を求めます。
        /// </summary>
        private static bool TryEstimateObserverJacobianScale(
            in RadialSettings curve, in Omni.Logical.Vector3 relative, float3 direction,
            in Omni.Logical.Scalar logicalStep, out float scale)
        {
            scale = 0.0f;
            if (!Omni.Logical.Vector3.TryFromFloat3(direction, out Omni.Logical.Vector3 logicalDirection) ||
                !Omni.Logical.Vector3.TryScale(logicalDirection, logicalStep, out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Vector3.TryAdd(relative, offset, out Omni.Logical.Vector3 plus) ||
                !Omni.Logical.Vector3.TrySubtract(relative, offset, out Omni.Logical.Vector3 minus) ||
                !curve.TryMap(plus, out float3 mappedPlus) ||
                !curve.TryMap(minus, out float3 mappedMinus) ||
                !logicalStep.TryToFloat(out float stepMetres) || !(stepMetres > 0.0f))
            {
                return false;
            }

            float3 derivative = (mappedPlus - mappedMinus) / (2.0f * stepMetres);
            scale = math.dot(derivative, direction);
            return float.IsFinite(scale) && scale > 0.0f;
        }

        /// <summary>
        /// 実測論理差分と数値ヤコビアン予測との差を、予測差分の長さで正規化して返します。
        /// </summary>
        private static bool TryMeasureObserverJacobianError(
            in Omni.Logical.Vector3 actualDelta, in Omni.Logical.Vector3 predictedDelta,
            out float relativeError, out Omni.Logical.Scalar actualLength,
            out Omni.Logical.Scalar predictedLength)
        {
            relativeError = 0.0f;
            actualLength = Omni.Logical.Scalar.Zero;
            predictedLength = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Vector3.TryLength(actualDelta, out actualLength) ||
                !Omni.Logical.Vector3.TryLength(predictedDelta, out predictedLength) ||
                predictedLength.IsZero ||
                !Omni.Logical.Vector3.TrySubtract(
                    actualDelta, predictedDelta, out Omni.Logical.Vector3 errorDelta) ||
                !Omni.Logical.Vector3.TryLength(errorDelta, out Omni.Logical.Scalar errorLength) ||
                !Omni.Logical.Scalar.TryDivide(errorLength, predictedLength, out Omni.Logical.Scalar errorRatio) ||
                !errorRatio.TryToFloat(out relativeError))
            {
                return false;
            }

            return float.IsFinite(relativeError) && relativeError >= 0.0f;
        }
        private static bool TryMagnitude(
            in Omni.Logical.Position3 position,out Omni.Logical.Scalar magnitude)
        {
            return Omni.Logical.Vector3.TryLength(position.Value,out magnitude);
        }



        /// <summary>
        /// Trackball検証対象を、現在のGPU Radial投影でカメラ正面に見える論理位置へ置きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 外部ObserverのRadial表示では、<c>logicalEye + camera.forward * 50m</c> は
        /// 一般に画面前方になりません。GPUは<c>map(object) - map(eye)</c>を投影するためです。
        /// ここも同じmapped空間で正面方向へ進めてから逆写像します。
        /// </para>
        /// <para>
        /// Unity/Orthographicでは従来の論理空間オフセットを使います。fixtureだけの配置処理であり、
        /// Navigator本体のアンカー優先順位やRuntime描画は変更しません。
        /// </para>
        /// </remarks>
        private static bool TryPlaceTrackballFixtureTarget(Omni.Logical.Transform logical)
        {
            if (logical == null || s_SceneView?.camera == null ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out Omni.Logical.Position3 logicalEye))
            {
                return false;
            }

            Vector3 forward = s_SceneView.camera.transform.forward;
            if (!float.IsFinite(forward.x) || !float.IsFinite(forward.y) ||
                !float.IsFinite(forward.z) || forward.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            bool useExternalRadialTarget =
                Omni.Logical.SceneViewViewportController.UsesVirtualViewport(s_SceneView) &&
                state != null &&
                state.UseGameCameraAsWarpCenter &&
                Omni.Logical.WarpCameraSelection.Resolve(state) != null;

            Omni.Logical.Position3 target;
            if (!useExternalRadialTarget)
            {
                if (!TryOffsetPosition(
                        logicalEye, forward, TrackballTargetOffsetMetres,
                        out Omni.Logical.Vector3 directPosition))
                {
                    return false;
                }

                target = new Omni.Logical.Position3(directPosition);
            }
            else
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
                if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state, s_SceneView, in context, out Omni.Logical.Position3 center) ||
                    !Omni.Logical.Position3.TryDifference(
                        logicalEye, center, out Omni.Logical.Vector3 eyeRelative))
                {
                    return false;
                }

                RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
                if (!curve.TryMap(eyeRelative, out float3 mappedEye))
                {
                    return false;
                }

                float3 forwardMapped = math.normalize(new float3(forward.x, forward.y, forward.z));
                float3 mappedTarget = mappedEye +
                    (forwardMapped * TrackballTargetMappedDepthMetres);
                if (!math.all(math.isfinite(mappedTarget)) ||
                    !curve.TryUnmap(mappedTarget, out Omni.Logical.Vector3 targetRelative) ||
                    !Omni.Logical.Position3.TryAdd(center, targetRelative, out target))
                {
                    return false;
                }
            }

            logical.LocalPosition = target.Value;
            logical.SyncUnityTransform();
            return true;
        }

        /// <summary>
        /// 論理位置へ、Unity方向ベクトル(float)をスカラー倍したオフセットを厳密に加算します。
        /// 途中で狭小化しないため、cameraLogicalが安全域外の巨大な値でも
        /// オフセット自体は正しく反映されます。
        /// </summary>
        private static bool TryOffsetPosition(
            in Omni.Logical.Position3 origin, Vector3 direction, in Omni.Logical.Scalar distance,
            out Omni.Logical.Vector3 result)
        {
            result = origin.Value;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(direction.x, direction.y, direction.z),
                    out Omni.Logical.Vector3 logicalDirection) ||
                !Omni.Logical.Vector3.TryScale(logicalDirection, distance, out Omni.Logical.Vector3 offset))
            {
                return false;
            }

            return Omni.Logical.Vector3.TryAdd(origin.Value, offset, out result);
        }
    }
}
