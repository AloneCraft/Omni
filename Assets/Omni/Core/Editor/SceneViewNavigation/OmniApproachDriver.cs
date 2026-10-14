using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Localization;
using Omni.Editor.State;
using Omni.Editor.Viewport;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Logicalナビゲーションが参照する対象Boundsです。
    /// </summary>
    /// <remarks>
    /// Logicalの最小量子を半径へ変換するとゼロになるため、対象の大きさは全直径で保持します。
    /// SceneView用のfloat proxyや描画済みRenderContextはこの型へ入りません。
    /// </remarks>
    internal readonly struct OmniNavigationTarget
    {
        internal readonly Omni.Logical.Position3 Position;
        internal readonly Omni.Logical.Scalar Diameter;

        internal OmniNavigationTarget(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Scalar diameter)
        {
            Position = position;
            Diameter = diameter;
        }
    }

    /// <summary>Logical接近計算の結果分類です。</summary>
    internal enum OmniApproachResolutionStatus
    {
        /// <summary>指定段数に対応するLogical eyeを解決しました。</summary>
        Resolved,
        /// <summary>対象内部・表面・最小表面距離にあり、これ以上接近できません。</summary>
        BlockedAtApproachLimit,
        /// <summary>Logical座標の表現上限にあり、これ以上離脱できません。</summary>
        BlockedAtRetreatLimit,
        /// <summary>入力またはLogical演算が不正で、位置を解決できません。</summary>
        NumericFailure,
    }

    /// <summary>Logical接近計算が失敗した段階です。</summary>
    internal enum OmniApproachFailureReason
    {
        None,
        InvalidInput,
        ArithmeticOverflow,
        DistanceResolutionFailure,
        InvalidAxis,
        EyeConstructionFailure,
        PresentationCommitFailure,
    }

    /// <summary>Logical eye、接近限界、失敗理由を不可分に返す内部結果です。</summary>
    internal readonly struct OmniApproachResolution
    {
        internal readonly OmniApproachResolutionStatus Status;
        internal readonly OmniApproachFailureReason FailureReason;
        internal readonly Omni.Logical.Position3 Eye;
        internal readonly bool ReachedMinimum;

        internal bool Succeeded =>
            Status != OmniApproachResolutionStatus.NumericFailure;

        internal OmniApproachResolution(
            OmniApproachResolutionStatus status,
            OmniApproachFailureReason failureReason,
            in Omni.Logical.Position3 eye,
            bool reachedMinimum)
        {
            Status = status;
            FailureReason = failureReason;
            Eye = eye;
            ReachedMinimum = reachedMinimum;
        }
    }

    /// <summary>
    /// ホイール単独での、選択対象（またはpivot）への接近・後退を扱います。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>フォーカスはUnityの<see cref="Selection"/>をそのまま使います。</b>画面中央Rayのような
    /// 独自の判定は持ちません（首を振るたびに基準が変わる旧仕様の不満点そのものだったため）。
    /// 選択を変えるまで基準は絶対に変わりません。
    /// </para>
    /// <para>
    /// <b>寄る基準は表面です。</b>中心距離ではなく「中心距離−半径」を縮めるため、
    /// 対象を貫通しません。1ノッチで縮む割合は固定（<see cref="OmniEditorSettings.ApproachStepRatio"/>）
    /// なので、開始距離に関わらず同じノッチ数で同じ割合だけ寄れます。
    /// </para>
    /// <para>
    /// <b>オービット中心を対象へ再センタリングします。</b>
    /// <see cref="Omni.Logical.SceneViewViewportController.TryRecenterPivot"/>が
    /// <c>state.LogicalPivot</c>を対象へ直接書き換え、現在の回転は変えません。Unityのカメラモデル
    /// (<c>eye = pivot - rotation*forward*cameraDistance</c>)により、これだけでカメラは
    /// 「現在向いている方角から見て対象を中心に据えた位置」へ自動的に収まります
    /// （Fキー・Frame Selectedのホイールによる連続版）。
    /// </para>
    /// <para>
    /// <b>無選択時は、cameraDistanceの安全上限に達するまではpivotを動かさず距離だけ変えます。</b>
    /// 再センタリングする対象が無いため、現在の<c>sceneView.cameraDistance</c>をそのまま
    /// 基準距離として使います。
    /// </para>
    /// <para>
    /// <b>対象の内側では、後退だけを距離曲線へ渡し、追加接近は正常な限界として扱います。</b>
    /// この区別により、操作不能な接近を数値投影失敗として警告せず、次の後退を
    /// 最初のノッチから反映できます。
    /// </para>
    /// <para>
    /// <b>後退でcameraDistanceの安全上限を超える場合、超過分をLogicalPivotへ逃がします。</b>
    /// <c>SceneViewLogicalViewportController.ClampCameraDistance</c>が毎フレーム
    /// <c>cameraDistance</c>を上限付近へ強制的に書き戻すため、超過分を<c>sceneView.size</c>へ
    /// そのまま反映すると次フレームで打ち消され、後退が見た目上まったく効かなくなります
    /// （実機で確認済みの不具合）。<see cref="OmniNavigationMath.TryResolveCappedApproachDistance"/>で
    /// 超過分を分離し、視線後方（<c>rotation*Vector3.back</c>）へその分だけ
    /// <c>LogicalPivot</c>を押し出すことで、<c>cameraDistance</c>自体は安全な範囲に
    /// 留めたまま実際の目の位置（論理距離）は上限なく後退できます。
    /// </para>
    /// </remarks>
    internal static class OmniApproachDriver
    {
        private const double WheelApproachHudSeconds = 1.5;
        private static GUIStyle s_WheelApproachHudStyle;

        /// <summary>
        /// ホイール1段の接近量を、計算式と実際の数値つきで返します。
        /// 選択ありは選択対象の表面までの距離の一定割合、未選択はPivotまでの距離の一定割合です
        /// （距離が小さいほど1段の移動量も小さく、離れるほど大きくなります）。
        /// </summary>
        internal static string DescribeWheelApproach(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return string.Empty;
            }

            Omni.Logical.Scalar distance;
            float ratio;
            string kind;
            if (Selection.activeObject != null && TryGetSelectionSurfaceDistance(sceneView, out distance))
            {
                ratio = OmniEditorSettings.instance.ApproachStepRatio;
                kind = OmniL10n.Tr("the distance to the target's surface");
            }
            else if (Selection.activeObject != null && TryGetSelectionCentreDistance(sceneView, out distance))
            {
                // 目が選択対象の外接球の内側にいるときは、中心へ接近します（実際のホイールと同じ）。
                ratio = OmniEditorSettings.instance.ApproachStepRatio;
                kind = OmniL10n.Tr("the distance to the target's center");
            }
            else if (Omni.Logical.Scalar.TryFromFloat(sceneView.cameraDistance, out distance) &&
                distance > Omni.Logical.Scalar.Zero)
            {
                ratio = OmniNavigationMath.StandardWheelApproachStepRatio;
                kind = OmniL10n.Tr("the distance to the pivot");
            }
            else
            {
                return string.Empty;
            }

            float fraction = 1f - 1f / ratio;
            if (!float.IsFinite(fraction) ||
                !Omni.Logical.Scalar.TryFromFloat(fraction, out Omni.Logical.Scalar logicalFraction) ||
                !Omni.Logical.Scalar.TryMultiply(distance, logicalFraction, out Omni.Logical.Scalar step))
            {
                return string.Empty;
            }

            string percent = (fraction * 100f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return OmniL10n.Tr(
                "Wheel 1 step = {0} x {1}% = {2} x {1}% = {3}",
                kind, percent, OmniLengthFormat.FormatWithUnit(distance, "m"),
                OmniLengthFormat.FormatWithUnit(step, "m"));
        }

        /// <summary>選択対象の表面までのLogical距離（目から外接球の表面まで）を求めます。</summary>
        private static bool TryGetSelectionSurfaceDistance(SceneView sceneView, out Omni.Logical.Scalar surfaceDistance)
        {
            surfaceDistance = Omni.Logical.Scalar.Zero;
            return OmniSelectionTargetCache.TryGet(
                    Selection.activeGameObject, out OmniNavigationTarget target) &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye) &&
                Omni.Logical.Position3.TryDifference(
                    target.Position, eye, out Omni.Logical.Vector3 toTarget) &&
                Omni.Logical.Vector3.TryLength(toTarget, out Omni.Logical.Scalar centreDistance) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    centreDistance, 1, out Omni.Logical.Scalar doubledCentre) &&
                Omni.Logical.Scalar.TrySubtract(
                    doubledCentre, target.Diameter, out Omni.Logical.Scalar doubledSurface) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    doubledSurface, -1, out surfaceDistance) &&
                surfaceDistance > Omni.Logical.Scalar.Zero;
        }

        /// <summary>目から選択対象の中心までのLogical距離を求めます。</summary>
        private static bool TryGetSelectionCentreDistance(SceneView sceneView, out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            return OmniSelectionTargetCache.TryGet(
                    Selection.activeGameObject, out OmniNavigationTarget target) &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye) &&
                Omni.Logical.Position3.TryDifference(
                    target.Position, eye, out Omni.Logical.Vector3 toTarget) &&
                Omni.Logical.Vector3.TryLength(toTarget, out distance) &&
                distance > Omni.Logical.Scalar.Zero;
        }

        /// <summary>ホイール接近の直後、1段の接近量と計算式をScene Viewに一定時間表示させます。</summary>
        internal static void ShowWheelApproachHud(SceneView sceneView, OmniViewState viewState)
        {
            viewState.WheelApproachHudUntil =
                EditorApplication.timeSinceStartup + WheelApproachHudSeconds;
            sceneView.Repaint();
        }

        internal static void DrawWheelApproachHud(SceneView sceneView, OmniViewState viewState)
        {
            if (EditorApplication.timeSinceStartup >= viewState.WheelApproachHudUntil)
            {
                return;
            }

            if (s_WheelApproachHudStyle == null)
            {
                s_WheelApproachHudStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 16,
                    wordWrap = true,
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(16, 16, 8, 8),
                };
                s_WheelApproachHudStyle.normal.textColor = Color.white;
            }

            string text = DescribeWheelApproach(sceneView);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Rect view = sceneView.position;
            float width = Mathf.Clamp(view.width * 0.7f, 240f, 760f);
            var content = new GUIContent(text);
            float height = s_WheelApproachHudStyle.CalcHeight(content, width);
            var rect = new Rect((view.width - width) * 0.5f, view.height * 0.62f - height * 0.5f, width, height);

            Handles.BeginGUI();
            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.92f);
            GUI.Box(rect, content, s_WheelApproachHudStyle);
            GUI.backgroundColor = previous;
            Handles.EndGUI();

            // 表示期限が切れるまで再描画し、期限後に確実に消す。
            sceneView.Repaint();
        }

        /// <summary>
        /// このScene Viewのホイール接近・後退を1回ぶん処理します。
        /// </summary>
        /// <remarks>
        /// 平行投影（<see cref="OrthoSceneViewDriver"/>が既にホイールで奥行き移動を担当）と、
        /// 飛行中（<see cref="OmniFreeFlightDriver"/>がホイールで速度段を担当）は対象外です。
        /// </remarks>
        internal static void HandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || sceneView.camera == null ||
                sceneView.camera.orthographic || viewState == null)
            {
                return;
            }

            if (Omni.Logical.SceneViewViewportController.IsNativeFlying(sceneView))
            {
                return;
            }

            Event current = Event.current;
            if (current == null || current.type != EventType.ScrollWheel)
            {
                return;
            }

            if (ResolveNavigationTarget(
                    sceneView, Selection.activeObject, out _) ==
                OmniNavigationSelectionTargetResolution.DeferToUnity)
            {
                return;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            int steps = OmniNavigationMath.ResolveScrollSteps(
                viewState.ApproachScrollAccumulator - current.delta.y,
                settings.NavigationScrollStepThreshold, settings.NavigationScrollStepMaxPerEvent,
                out double remaining);
            viewState.ApproachScrollAccumulator = remaining;

            current.Use();

            if (steps == 0)
            {
                return;
            }

            ApplyApproachStep(sceneView, steps);
        }

        internal static void ApplyApproachStep(SceneView sceneView, int steps)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            bool hasFocus = TryResolveNavigationTarget(
                sceneView, Selection.activeObject, out OmniNavigationTarget target);
            Omni.Logical.Position3 focus = target.Position;
            Omni.Logical.Scalar radius = Omni.Logical.Scalar.Zero;
            if (hasFocus &&
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    target.Diameter, -1, out radius))
            {
                return;
            }

            Omni.Logical.Scalar currentDistance;
            Omni.Logical.Vector3 focusToEye = Omni.Logical.Vector3.Zero;
            bool hasFocusToEye = false;
            if (hasFocus)
            {
                if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 eye) ||
                    !Omni.Logical.Position3.TryDifference(focus, eye, out Omni.Logical.Vector3 toFocus) ||
                    !Omni.Logical.Vector3.TryLength(toFocus, out Omni.Logical.Scalar centreDistance) ||
                    !Omni.Logical.Scalar.TrySubtract(centreDistance, radius, out currentDistance))
                {
                    return;
                }

                hasFocusToEye = centreDistance > Omni.Logical.Scalar.Zero &&
                    Omni.Logical.Vector3.TryNegate(toFocus, out Omni.Logical.Vector3 towardEye) &&
                    Omni.Logical.Vector3.TryNormalize(towardEye, out focusToEye);
            }
            else
            {
                if (!Omni.Logical.Scalar.TryFromFloat(
                        sceneView.cameraDistance, out currentDistance))
                {
                    return;
                }

                radius = Omni.Logical.Scalar.Zero;
            }

            // Inspectorの距離値はLogical正本から直接受け取り、以降もLogical演算に留めます。
            Omni.Logical.Scalar minimum = ResolveMinimumSurfaceDistance(radius, currentDistance);
            if (!(minimum > Omni.Logical.Scalar.Zero) ||
                !OmniNavigationMath.TryResolveApproachDistance(
                    currentDistance, steps, settings.ApproachStepRatio,
                    minimum, out Omni.Logical.Scalar newSurfaceDistance) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    sceneView.cameraDistance, out Omni.Logical.Scalar oldCameraDistance))
            {
                return;
            }

            float oldSize = sceneView.size;
            if (!(oldCameraDistance > Omni.Logical.Scalar.Zero) ||
                !float.IsFinite(oldSize) || !(oldSize > 0f) ||
                !Omni.Logical.Scalar.TryAdd(
                    newSurfaceDistance, radius, out Omni.Logical.Scalar newTotalDistance) ||
                !Omni.Logical.Scalar.TrySubtract(
                    newSurfaceDistance, currentDistance, out Omni.Logical.Scalar stepDelta) ||
                !TryAbsolute(stepDelta, out Omni.Logical.Scalar stepMagnitude))
            {
                return;
            }

            float safeCeilingFloat =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(sceneView);
            if (!Omni.Logical.Scalar.TryFromFloat(
                    safeCeilingFloat, out Omni.Logical.Scalar safeCeiling))
            {
                return;
            }

            Omni.Logical.Scalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            Omni.Logical.Scalar ceiling = safeCeiling < precisionCeiling
                ? safeCeiling
                : precisionCeiling;
            if (!OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out Omni.Logical.Scalar cappedTotalDistance,
                    out Omni.Logical.Scalar pivotExcess) ||
                !Omni.Logical.Scalar.TryDivide(
                    cappedTotalDistance, oldCameraDistance, out Omni.Logical.Scalar logicalScale) ||
                !logicalScale.TryToFloat(out float scale))
            {
                return;
            }

            float newSize = oldSize * scale;
            if (!float.IsFinite(newSize) || !(newSize > 0f))
            {
                return;
            }

            if (hasFocus)
            {
                Omni.Logical.Position3 recenterPivot = focus;
                if (pivotExcess > Omni.Logical.Scalar.Zero)
                {
                    if (!TryResolveViewBackward(
                            sceneView, hasFocusToEye, focusToEye,
                            out Omni.Logical.Vector3 focusViewBackward) ||
                        !TryOffsetPosition(
                            focus, focusViewBackward, pivotExcess, out recenterPivot))
                    {
                        return;
                    }
                }

                if (Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                        sceneView, recenterPivot, newSize))
                {
                    OmniInvariantMonitor.NotifyApproachFrameApplied(
                        sceneView, "legacy wheel");
                }
                return;
            }

            sceneView.size = newSize;
            if (pivotExcess > Omni.Logical.Scalar.Zero &&
                TryResolveViewBackward(
                    sceneView, false, Omni.Logical.Vector3.Zero,
                    out Omni.Logical.Vector3 cameraViewBackward) &&
                Omni.Logical.Vector3.TryScale(
                    cameraViewBackward, pivotExcess, out Omni.Logical.Vector3 logicalDelta))
            {
                Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    sceneView, logicalDelta);
            }

            OmniInvariantMonitor.NotifyApproachFrameApplied(
                sceneView, "legacy wheel");
        }


        /// <summary>
        /// 固定アンカーの画面位置を変えずに、表面距離だけを指数曲線で変更する新しい目の位置を解きます。
        /// </summary>
        /// <remarks>
        /// Pivotをアンカーへ再センタリングしないため、画面中央以外のアンカーもDolly中に同じGUI位置を
        /// 保持できます。呼び出し側は得られた目の位置を<see cref="Omni.Logical.SceneViewViewportController.TryMoveCamera"/>
        /// で一括コミットします。
        /// </remarks>
        internal static bool TryResolveAnchoredApproachEye(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Vector3 fallbackFocusToEye,
            double steps,
            out Omni.Logical.Position3 desiredEye)
        {
            return TryResolveAnchoredApproachEye(
                anchor, startEye, fallbackFocusToEye, steps, out desiredEye, out _);
        }

        /// <summary>
        /// 固定アンカーの画面位置を保ったまま、指定した累積Wheel段数のLogical eyeを解きます。
        /// </summary>
        /// <param name="reachedMinimum">
        /// 倍表面距離がこのアンカーの接近下限へ到達した場合はtrueです。
        /// Routerはこれを曲線探索の終端にだけ使い、最終的な接近限界は生成された
        /// Logical eyeが変化するかどうかで判定します。
        /// </param>
        internal static bool TryResolveAnchoredApproachEye(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Vector3 fallbackFocusToEye,
            double steps,
            out Omni.Logical.Position3 desiredEye,
            out bool reachedMinimum)
        {
            OmniApproachResolution resolution = ResolveAnchoredApproachEye(
                anchor, startEye, fallbackFocusToEye, steps);
            desiredEye = resolution.Eye;
            reachedMinimum = resolution.ReachedMinimum;
            return resolution.Succeeded;
        }

        /// <summary>
        /// 固定アンカーからの接近を、正常な表現限界と数値失敗を区別して解決します。
        /// </summary>
        internal static OmniApproachResolution ResolveAnchoredApproachEye(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Vector3 fallbackFocusToEye,
            double steps)
        {
            if (!double.IsFinite(steps) ||
                steps < int.MinValue ||
                steps > int.MaxValue)
            {
                return Failure(
                    startEye, OmniApproachFailureReason.InvalidInput);
            }

            if (!Omni.Logical.Position3.TryDifference(
                    startEye, anchor.Position, out Omni.Logical.Vector3 focusToEye) ||
                !Omni.Logical.Vector3.TryLength(focusToEye, out Omni.Logical.Scalar centreDistance))
            {
                return Failure(
                    startEye, OmniApproachFailureReason.EyeConstructionFailure);
            }

            // 半径を作らず、2×中心距離−全直径を表面距離の正本とします。
            // 最小Logical量子の直径でも全直径は非ゼロのまま残ります。
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    centreDistance, 1, out Omni.Logical.Scalar doubledCentreDistance) ||
                !Omni.Logical.Scalar.TrySubtract(
                    doubledCentreDistance, anchor.Diameter,
                    out Omni.Logical.Scalar doubledSurfaceDistance))
            {
                return Failure(
                    startEye, OmniApproachFailureReason.ArithmeticOverflow);
            }

            Omni.Logical.Scalar minimum = ResolveMinimumDoubledSurfaceDistance(
                anchor.Diameter, doubledSurfaceDistance);
            float ratio = OmniNavigationMath.ResolveWheelApproachStepRatio(anchor.Source);
            if (!float.IsFinite(ratio) ||
                ratio <= 1f ||
                !(minimum > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryFromFloat(ratio, out _))
            {
                return Failure(
                    startEye, OmniApproachFailureReason.InvalidInput);
            }

            if (doubledSurfaceDistance <= Omni.Logical.Scalar.Zero && steps >= 0d)
            {
                // 対象内部または表面上での追加接近は、投影失敗ではなく正常なno-opです。
                return new OmniApproachResolution(
                    OmniApproachResolutionStatus.BlockedAtApproachLimit,
                    OmniApproachFailureReason.None,
                    startEye,
                    reachedMinimum: true);
            }

            if (!OmniNavigationMath.TryResolveApproachDistance(
                    doubledSurfaceDistance,
                    steps,
                    ratio,
                    minimum,
                    out Omni.Logical.Scalar newDoubledSurfaceDistance))
            {
                return steps < 0d
                    ? new OmniApproachResolution(
                        OmniApproachResolutionStatus.BlockedAtRetreatLimit,
                        OmniApproachFailureReason.None,
                        startEye,
                        reachedMinimum: false)
                    : Failure(
                        startEye,
                        OmniApproachFailureReason.DistanceResolutionFailure);
            }

            if (!Omni.Logical.Scalar.TryAdd(
                    newDoubledSurfaceDistance, anchor.Diameter,
                    out Omni.Logical.Scalar newDoubledCentreDistance))
            {
                return steps < 0d
                    ? new OmniApproachResolution(
                        OmniApproachResolutionStatus.BlockedAtRetreatLimit,
                        OmniApproachFailureReason.None,
                        startEye,
                        reachedMinimum: false)
                    : Failure(
                        startEye, OmniApproachFailureReason.ArithmeticOverflow);
            }

            if (!(newDoubledCentreDistance > Omni.Logical.Scalar.Zero))
            {
                return new OmniApproachResolution(
                    OmniApproachResolutionStatus.BlockedAtApproachLimit,
                    OmniApproachFailureReason.None,
                    startEye,
                    reachedMinimum: true);
            }

            bool reachedMinimum = newDoubledSurfaceDistance == minimum;

            Omni.Logical.Vector3 newFocusToEye;
            if (centreDistance > Omni.Logical.Scalar.Zero)
            {
                // 非ゼロ軸はQuaternionやfloat単位ベクトルへ変換せず、開始時のLogical差分を
                // そのまま一様スケールします。これにより横方向成分の丸めを増幅しません。
                if (!Omni.Logical.Scalar.TryDivide(
                        newDoubledCentreDistance, doubledCentreDistance,
                        out Omni.Logical.Scalar scale) ||
                    !Omni.Logical.Vector3.TryScale(
                        focusToEye, scale, out newFocusToEye))
                {
                    return steps < 0d
                        ? new OmniApproachResolution(
                            OmniApproachResolutionStatus.BlockedAtRetreatLimit,
                            OmniApproachFailureReason.None,
                            startEye,
                            reachedMinimum: false)
                        : Failure(
                            startEye, OmniApproachFailureReason.InvalidAxis);
                }
            }
            else
            {
                if (!Omni.Logical.Vector3.TryNormalize(
                        fallbackFocusToEye, out Omni.Logical.Vector3 direction))
                {
                    return Failure(
                        startEye, OmniApproachFailureReason.InvalidAxis);
                }

                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        newDoubledCentreDistance, -1,
                        out Omni.Logical.Scalar newCentreDistance) ||
                    !Omni.Logical.Vector3.TryScale(
                        direction, newCentreDistance, out newFocusToEye))
                {
                    return steps < 0d
                        ? new OmniApproachResolution(
                            OmniApproachResolutionStatus.BlockedAtRetreatLimit,
                            OmniApproachFailureReason.None,
                            startEye,
                            reachedMinimum: false)
                        : Failure(
                            startEye, OmniApproachFailureReason.InvalidAxis);
                }
            }

            if (!Omni.Logical.Position3.TryAdd(
                    anchor.Position, newFocusToEye,
                    out Omni.Logical.Position3 desiredEye))
            {
                return steps < 0d
                    ? new OmniApproachResolution(
                        OmniApproachResolutionStatus.BlockedAtRetreatLimit,
                        OmniApproachFailureReason.None,
                        startEye,
                        reachedMinimum: false)
                    : Failure(
                        startEye, OmniApproachFailureReason.EyeConstructionFailure);
            }

            return new OmniApproachResolution(
                OmniApproachResolutionStatus.Resolved,
                OmniApproachFailureReason.None,
                desiredEye,
                reachedMinimum);
        }

        private static OmniApproachResolution Failure(
            in Omni.Logical.Position3 eye,
            OmniApproachFailureReason reason)
        {
            return new OmniApproachResolution(
                OmniApproachResolutionStatus.NumericFailure,
                reason,
                eye,
                reachedMinimum: false);
        }

        /// <summary>
        /// 倍距離形式の表面距離に対応する接近限界を返します。
        /// </summary>
        private static Omni.Logical.Scalar ResolveMinimumDoubledSurfaceDistance(
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar doubledSurfaceDistance)
        {
            Omni.Logical.Scalar configured =
                OmniEditorSettings.instance.ApproachMinimumSurfaceDistance;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    configured, 1,
                    out Omni.Logical.Scalar doubledConfigured))
            {
                return configured;
            }
            configured = doubledConfigured;

            Omni.Logical.Scalar scale = diameter;
            if (!(scale > Omni.Logical.Scalar.Zero) &&
                !TryAbsolute(doubledSurfaceDistance, out scale))
            {
                return configured;
            }

            if (!Omni.Logical.Scalar.TryFromFloat(
                    0.01f, out Omni.Logical.Scalar fraction) ||
                !Omni.Logical.Scalar.TryMultiply(
                    scale, fraction, out Omni.Logical.Scalar relative))
            {
                return configured;
            }

            Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                Omni.Logical.Scalar.One,
                -Omni.Logical.Precision.FractionalBits,
                out Omni.Logical.Scalar quantum);
            if (relative < quantum)
            {
                relative = quantum;
            }

            return relative < configured ? relative : configured;
        }

        /// <summary>
        /// 診断・テスト向けに、実際のWheel解決と同じ経路で倍表面距離下限を返します。
        /// </summary>
        internal static bool TryResolveMinimumDoubledSurfaceDistance(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            out Omni.Logical.Scalar minimum)
        {
            minimum = Omni.Logical.Scalar.Zero;
            return
                Omni.Logical.Position3.TryDifference(
                    startEye, anchor.Position, out Omni.Logical.Vector3 focusToEye) &&
                Omni.Logical.Vector3.TryLength(
                    focusToEye, out Omni.Logical.Scalar centreDistance) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    centreDistance, 1, out Omni.Logical.Scalar doubledCentreDistance) &&
                Omni.Logical.Scalar.TrySubtract(
                    doubledCentreDistance,
                    anchor.Diameter,
                    out Omni.Logical.Scalar doubledSurfaceDistance) &&
                TryResolveMinimumDoubledSurfaceDistanceCore(
                    anchor.Diameter,
                    doubledSurfaceDistance,
                    out minimum);
        }

        private static bool TryResolveMinimumDoubledSurfaceDistanceCore(
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar doubledSurfaceDistance,
            out Omni.Logical.Scalar minimum)
        {
            minimum = ResolveMinimumDoubledSurfaceDistance(
                diameter, doubledSurfaceDistance);
            return minimum > Omni.Logical.Scalar.Zero;
        }


        /// <summary>
        /// 対象の半径に応じた接近限界を求め、絶対距離設定による極小域での後退を防ぎます。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveMinimumSurfaceDistance(Omni.Logical.Scalar radius, Omni.Logical.Scalar surfaceDistance)
        {
            Omni.Logical.Scalar configured = OmniEditorSettings.instance.ApproachMinimumSurfaceDistance;
            Omni.Logical.Scalar scale = radius;
            if (!(scale > Omni.Logical.Scalar.Zero) && !TryAbsolute(surfaceDistance, out scale)) return configured;
            // 設定値は上限として使い、極小対象では半径の1%まで下げます。
            // 絶対1µmを強制すると、nm対象への接近が逆向きのジャンプになります。
            if (!Omni.Logical.Scalar.TryFromFloat(0.01f, out var fraction) ||
                !Omni.Logical.Scalar.TryMultiply(scale, fraction, out var relative)) return configured;
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One, -Omni.Logical.Precision.FractionalBits, out var quantum);
            if (relative < quantum) relative = quantum;
            return relative < configured ? relative : configured;
        }

        /// <summary>方向と大きさから論理オフセットを作り、指定した論理位置へ加算します。</summary>
        private static bool TryOffsetPosition(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Vector3 direction,
            in Omni.Logical.Scalar magnitude,
            out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            return Omni.Logical.Vector3.TryScale(
                    direction, magnitude, out Omni.Logical.Vector3 offset) &&
                Omni.Logical.Position3.TryAdd(position, offset, out result);
        }

        /// <summary>
        /// Unity回転からの方向だけをfloat境界で取得し、Logical単位ベクトルへ変換します。
        /// </summary>
        private static bool TryResolveViewBackward(
            SceneView sceneView,
            bool hasFocusToEye,
            in Omni.Logical.Vector3 focusToEye,
            out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            if (hasFocusToEye)
            {
                result = focusToEye;
                return true;
            }

            return Omni.Logical.Vector3.TryFromFloat3(
                    (float3)(sceneView.rotation * Vector3.back),
                    out Omni.Logical.Vector3 logicalBackward) &&
                Omni.Logical.Vector3.TryNormalize(logicalBackward, out result);
        }

        /// <summary>
        /// Unityの選択対象から、接近の基準となる論理位置と論理半径を解決します。
        /// </summary>
        /// <remarks>
        /// GameObjectとComponentは従来のRenderer／Logical.Transform経路を使い、
        /// ScriptableObjectなどは<see cref="OmniNavigationSelectionTargetRegistry"/>へ委譲します。
        /// </remarks>
        internal static bool TryResolveNavigationTarget(
            UnityEngine.Object selected,
            out OmniNavigationTarget target)
        {
            return TryResolveNavigationTarget(null, selected, out target);
        }

        /// <summary>
        /// Scene Viewの表示空間を考慮して、Unityの選択対象から接近対象を解決します。
        /// </summary>
        internal static bool TryResolveNavigationTarget(
            SceneView sceneView,
            UnityEngine.Object selected,
            out OmniNavigationTarget target)
        {
            return ResolveNavigationTarget(sceneView, selected, out target) ==
                OmniNavigationSelectionTargetResolution.Resolved;
        }

        /// <summary>Scene View表示との互換性を含めて選択対象を解決します。</summary>
        internal static OmniNavigationSelectionTargetResolution ResolveNavigationTarget(
            SceneView sceneView,
            UnityEngine.Object selected,
            out OmniNavigationTarget target)
        {
            target = default;
            if (selected == null)
            {
                return OmniNavigationSelectionTargetResolution.NotHandled;
            }

            if (selected is GameObject gameObject)
            {
                return TryResolveNavigationTarget(gameObject, out target)
                    ? OmniNavigationSelectionTargetResolution.Resolved
                    : OmniNavigationSelectionTargetResolution.NotHandled;
            }

            if (selected is Component component)
            {
                return TryResolveNavigationTarget(component.gameObject, out target)
                    ? OmniNavigationSelectionTargetResolution.Resolved
                    : OmniNavigationSelectionTargetResolution.NotHandled;
            }

            return OmniNavigationSelectionTargetRegistry.Resolve(
                sceneView, selected, out target);
        }

        /// <summary>
        /// 選択対象から、接近の基準となる論理位置と論理半径を解決します。
        /// </summary>
        internal static bool TryResolveNavigationTarget(
            GameObject selected,
            out OmniNavigationTarget target)
        {
            target = default;
            if (selected == null)
            {
                return false;
            }

            // 子を含む全Rendererの8頂点をLogical空間で包む。Transform自身のScaleだけを
            // 半径にすると、複数Rendererを持つPrefabでDolly基準が一部の見た目を貫通します。
            // Rendererを持たない対象（実行時生成の地形など）は、INavigationBoundsSourceで大きさを宣言できます。
            // 宣言が無いと、巨大な対象でも位置の1点として扱われ、ホイール接近が遠い点へ向かいます。
            Renderer[] renderers = selected.GetComponentsInChildren<Renderer>(false);
            s_EnvelopeItems.Clear();
            AppendRendererBounds(renderers, s_EnvelopeItems);
            AppendDeclaredBounds(selected, s_EnvelopeItems);
            bool envelopeResolved = TryResolveBoundsEnvelope(
                s_EnvelopeItems, out Omni.Logical.Position3 focus,
                out Omni.Logical.Scalar diameter);
            s_EnvelopeItems.Clear();
            if (envelopeResolved)
            {
                target = new OmniNavigationTarget(focus, diameter);
                return true;
            }

            // Rendererを持たないLogicalTransformは、合成スケールそのものを全直径にします。
            if (selected.TryGetComponent(out Omni.Logical.Transform logicalTransform) &&
                logicalTransform.TryGetWorld(
                    out Omni.Logical.Position3 logicalPosition, out Omni.Logical.Quaternion _,
                    out Omni.Logical.Scalar scale) &&
                TryAbsolute(scale, out Omni.Logical.Scalar absoluteScale))
            {
                target = new OmniNavigationTarget(logicalPosition, absoluteScale);
                return true;
            }


            return false;
        }

        private static readonly List<float3> s_PointerSurfaceVertices = new List<float3>();
        private static readonly List<bool> s_PointerSurfaceValidity = new List<bool>();

        /// <summary>
        /// Logical Eyeからカーソルの向きへ伸ばしたレイが、対象のMesh三角形に最初に当たる点を返します。
        /// </summary>
        /// <remarks>
        /// 頂点はLogical Eyeからのカメラ相対floatで作るため、遠方の対象でも当たった面の精度を落としません。
        /// MeshFilterを持たないRenderer（SkinnedMeshRenderer等）は、GPUで変形した形と一致しないため当てません（UB-049）。
        /// </remarks>
        internal static bool TryResolvePointerSurfacePoint(
            GameObject target,
            in Omni.Logical.Position3 eye,
            Vector3 direction,
            out Omni.Logical.Position3 surfacePoint)
        {
            surfacePoint = eye;
            if (target == null ||
                !float.IsFinite(direction.x) ||
                !float.IsFinite(direction.y) ||
                !float.IsFinite(direction.z) ||
                direction.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            var ray = new Ray(Vector3.zero, direction.normalized);
            float nearest = float.PositiveInfinity;
            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                Renderer renderer = renderers[rendererIndex];
                if (renderer == null ||
                    !renderer.enabled ||
                    !renderer.TryGetComponent(out MeshFilter meshFilter) ||
                    meshFilter.sharedMesh == null ||
                    !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose))
                {
                    continue;
                }

                (Vector3[] vertices, int[] triangles) =
                    Omni.Logical.LinearReferenceMeshRenderer.GetOrCacheMeshData(meshFilter.sharedMesh);
                if (vertices == null ||
                    triangles == null ||
                    !OmniSelectionOutline.TryFillCameraRelativeVertices(
                        in pose, eye, default(RadialSettings), false, vertices,
                        s_PointerSurfaceVertices, s_PointerSurfaceValidity))
                {
                    continue;
                }

                int vertexCount = Mathf.Min(s_PointerSurfaceVertices.Count, s_PointerSurfaceValidity.Count);
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    int ia = triangles[t];
                    int ib = triangles[t + 1];
                    int ic = triangles[t + 2];
                    if (ia < 0 || ib < 0 || ic < 0 ||
                        ia >= vertexCount || ib >= vertexCount || ic >= vertexCount ||
                        !s_PointerSurfaceValidity[ia] ||
                        !s_PointerSurfaceValidity[ib] ||
                        !s_PointerSurfaceValidity[ic])
                    {
                        continue;
                    }

                    if (Omni.Logical.LinearReferenceMeshRenderer.TryIntersectTriangle(
                            ray,
                            (Vector3)s_PointerSurfaceVertices[ia],
                            (Vector3)s_PointerSurfaceVertices[ib],
                            (Vector3)s_PointerSurfaceVertices[ic],
                            out float hitDistance) &&
                        hitDistance < nearest)
                    {
                        nearest = hitDistance;
                    }
                }
            }

            if (!float.IsFinite(nearest) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    (float3)(ray.direction * nearest), out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Position3.TryAdd(eye, offset, out surfacePoint))
            {
                surfacePoint = eye;
                return false;
            }

            return true;
        }

        /// <summary>選択対象の表面へのレイ判定の結果です。</summary>
        internal enum SurfaceHitStatus
        {
            /// <summary>評価できたが当たらない（レイの先に面が無い）。</summary>
            Miss,
            /// <summary>表側の面に当たった。目は対象の外にいる。</summary>
            FrontHit,
            /// <summary>最初に当たった面が裏側。閉じた殻の内側にいる、または開いた面・反転した面の裏側にいる。</summary>
            BackHit,
            /// <summary>頂点数が上限を超えるため判定しなかった。</summary>
            TooComplex,
            /// <summary>評価できなかった（MeshFilterを持たない描画・頂点変換の失敗・描画が無い・方向が不正）。
            /// 「当たらない」と混同しない（呼び出し側は通り抜けを避けるため外接球へ縮退する）。</summary>
            Unavailable,
        }

        /// <summary>毎フレームのレイ判定で扱う頂点数の上限です。超える対象は外接球の判定へ縮退します。</summary>
        internal const int SurfaceHitMaxVertices = 200000;

        /// <summary>
        /// Logical値の方向ベクトルを、長さに依存せず単位方向（float）へ直します。
        /// 長さが1e-30 mでも1e30 mでも同じように扱えます（floatへ直す前にLogicalのまま正規化するため）。
        /// </summary>
        internal static bool TryUnitDirection(in Omni.Logical.Vector3 vector, out Vector3 direction)
        {
            direction = Vector3.zero;
            if (!Omni.Logical.Vector3.TryNormalize(vector, out Omni.Logical.Vector3 unit) ||
                !unit.TryToFloat3(out float3 unitFloat) ||
                !float.IsFinite(unitFloat.x) || !float.IsFinite(unitFloat.y) || !float.IsFinite(unitFloat.z))
            {
                return false;
            }

            direction = new Vector3(unitFloat.x, unitFloat.y, unitFloat.z);
            return direction.sqrMagnitude > 0.25f;
        }

        /// <summary>
        /// Logical Eyeから<paramref name="direction"/>へ伸ばしたレイが、対象のMesh三角形に最初に当たる距離と
        /// その面の法線（表側向きの単位ベクトル）を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 頂点はLogical Eyeからのカメラ相対floatで作るため、遠方の対象でも精度を落としません
        /// （<see cref="TryResolvePointerSurfacePoint"/>と同じ方式）。交差・法線の計算はdoubleで行い、
        /// 平行判定は辺の長さに対する相対値で行うので、1e-9 mの部品でも1e12 mの対象でも同じ挙動です
        /// （絶対しきい値や二乗によるオーバーフローで三角形が捨てられて通り抜けることが無い）。
        /// 三角形の表裏はUnityと同じ時計回りで、負のスケールで巻き順が反転する場合は法線を反転します。
        /// </para>
        /// <para>
        /// 「評価できなかった」は<see cref="SurfaceHitStatus.Unavailable"/>であり、<see cref="SurfaceHitStatus.Miss"/>
        /// ではありません。有効なRendererにMeshFilterが無い（SkinnedMeshRenderer・Sprite・Particle等）、
        /// 頂点変換に失敗した、評価できたRendererが1つも無い場合は<c>Unavailable</c>です。
        /// </para>
        /// </remarks>
        internal static SurfaceHitStatus TryResolveSurfaceHit(
            GameObject target,
            in Omni.Logical.Position3 eye,
            Vector3 direction,
            out float hitDistance,
            out Vector3 hitNormal)
        {
            hitDistance = float.PositiveInfinity;
            hitNormal = Vector3.zero;
            if (target == null)
            {
                return SurfaceHitStatus.Miss;
            }

            double dirLength = System.Math.Sqrt(
                (double)direction.x * direction.x + (double)direction.y * direction.y +
                (double)direction.z * direction.z);
            if (!(dirLength > 0.0) || double.IsInfinity(dirLength) || double.IsNaN(dirLength))
            {
                return SurfaceHitStatus.Unavailable;
            }

            double dx = direction.x / dirLength;
            double dy = direction.y / dirLength;
            double dz = direction.z / dirLength;

            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);
            long totalVertices = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].enabled &&
                    renderers[i].TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
                {
                    totalVertices += filter.sharedMesh.vertexCount;
                    if (totalVertices > SurfaceHitMaxVertices)
                    {
                        return SurfaceHitStatus.TooComplex;
                    }
                }
            }

            int evaluated = 0;
            int unevaluable = 0;
            double nearest = double.PositiveInfinity;
            double nx = 0.0, ny = 0.0, nz = 0.0;
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                Renderer renderer = renderers[rendererIndex];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                if (!renderer.TryGetComponent(out MeshFilter meshFilter) ||
                    meshFilter.sharedMesh == null ||
                    !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose))
                {
                    unevaluable++;
                    continue;
                }

                (Vector3[] vertices, int[] triangles) =
                    Omni.Logical.LinearReferenceMeshRenderer.GetOrCacheMeshData(meshFilter.sharedMesh);
                if (vertices == null ||
                    triangles == null ||
                    !OmniSelectionOutline.TryFillCameraRelativeVertices(
                        in pose, eye, default(RadialSettings), false, vertices,
                        s_PointerSurfaceVertices, s_PointerSurfaceValidity))
                {
                    unevaluable++;
                    continue;
                }

                evaluated++;
                Vector3 scale = renderer.transform.lossyScale;
                bool flipped = scale.x * scale.y * scale.z < 0f;
                int vertexCount = Mathf.Min(s_PointerSurfaceVertices.Count, s_PointerSurfaceValidity.Count);
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    int ia = triangles[t];
                    int ib = triangles[t + 1];
                    int ic = triangles[t + 2];
                    if (ia < 0 || ib < 0 || ic < 0 ||
                        ia >= vertexCount || ib >= vertexCount || ic >= vertexCount ||
                        !s_PointerSurfaceValidity[ia] ||
                        !s_PointerSurfaceValidity[ib] ||
                        !s_PointerSurfaceValidity[ic])
                    {
                        continue;
                    }

                    float3 fa = s_PointerSurfaceVertices[ia];
                    float3 fb = s_PointerSurfaceVertices[ib];
                    float3 fc = s_PointerSurfaceVertices[ic];
                    if (TryIntersectTriangleScaleFree(
                            dx, dy, dz, fa, fb, fc, flipped,
                            out double distance, out double tnx, out double tny, out double tnz) &&
                        distance < nearest)
                    {
                        nearest = distance;
                        nx = tnx;
                        ny = tny;
                        nz = tnz;
                    }
                }
            }

            if (double.IsInfinity(nearest) || nearest > float.MaxValue)
            {
                return unevaluable > 0 || evaluated == 0
                    ? SurfaceHitStatus.Unavailable
                    : SurfaceHitStatus.Miss;
            }

            hitDistance = (float)nearest;
            hitNormal = new Vector3((float)nx, (float)ny, (float)nz);
            return nx * dx + ny * dy + nz * dz > 0.0
                ? SurfaceHitStatus.BackHit
                : SurfaceHitStatus.FrontHit;
        }

        /// <summary>
        /// 原点から単位方向(dx,dy,dz)へのレイと三角形(a,b,c)の交差を、倍精度・スケール非依存で求めます。
        /// 平行判定は辺の長さに対する相対値（|det| &lt;= 1e-9 × |e1||e2|）で、二乗を取らないので
        /// 1e-9 mでも1e12 mでもオーバーフロー／アンダーフローしません。法線は表側向きの単位ベクトルです。
        /// </summary>
        internal static bool TryIntersectTriangleScaleFree(
            double dx, double dy, double dz,
            float3 a, float3 b, float3 c, bool flipped,
            out double distance, out double normalX, out double normalY, out double normalZ)
        {
            distance = 0.0;
            normalX = normalY = normalZ = 0.0;

            double e1x = (double)b.x - a.x, e1y = (double)b.y - a.y, e1z = (double)b.z - a.z;
            double e2x = (double)c.x - a.x, e2y = (double)c.y - a.y, e2z = (double)c.z - a.z;

            // pv = d x e2, det = e1 . pv
            double pvx = dy * e2z - dz * e2y;
            double pvy = dz * e2x - dx * e2z;
            double pvz = dx * e2y - dy * e2x;
            double det = e1x * pvx + e1y * pvy + e1z * pvz;
            double e1Length = System.Math.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z);
            double e2Length = System.Math.Sqrt(e2x * e2x + e2y * e2y + e2z * e2z);
            if (!(e1Length > 0.0) || !(e2Length > 0.0) ||
                !(System.Math.Abs(det) > 1e-9 * e1Length * e2Length))
            {
                return false;
            }

            double inverse = 1.0 / det;
            double tvx = -(double)a.x, tvy = -(double)a.y, tvz = -(double)a.z;
            double u = (tvx * pvx + tvy * pvy + tvz * pvz) * inverse;
            if (u < 0.0 || u > 1.0)
            {
                return false;
            }

            double qvx = tvy * e1z - tvz * e1y;
            double qvy = tvz * e1x - tvx * e1z;
            double qvz = tvx * e1y - tvy * e1x;
            double v = (dx * qvx + dy * qvy + dz * qvz) * inverse;
            if (v < 0.0 || u + v > 1.0)
            {
                return false;
            }

            double t = (e2x * qvx + e2y * qvy + e2z * qvz) * inverse;
            if (!(t > 0.0))
            {
                return false;
            }

            // 表側向きの法線: cross(e1, e2)（Unityの時計回りの表面）。成分の最大値で割ってから正規化する。
            double cx = e1y * e2z - e1z * e2y;
            double cy = e1z * e2x - e1x * e2z;
            double cz = e1x * e2y - e1y * e2x;
            double largest = System.Math.Max(System.Math.Abs(cx), System.Math.Max(System.Math.Abs(cy), System.Math.Abs(cz)));
            if (!(largest > 0.0) || double.IsInfinity(largest))
            {
                return false;
            }

            cx /= largest;
            cy /= largest;
            cz /= largest;
            double length = System.Math.Sqrt(cx * cx + cy * cy + cz * cz);
            double sign = flipped ? -1.0 : 1.0;
            distance = t;
            normalX = sign * cx / length;
            normalY = sign * cy / length;
            normalZ = sign * cz / length;
            return true;
        }

        /// <summary>
        /// 既存の診断・Overlay表示向けに半径を投影します。
        /// </summary>
        /// <remarks>
        /// ナビゲーション入力はこの互換境界を使用せず、必ず
        /// <see cref="TryResolveNavigationTarget"/>の全直径を正本にします。
        /// </remarks>
        internal static bool TryResolveApproachFocus(
            UnityEngine.Object selected,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            return TryResolveApproachFocus(null, selected, out focus, out radius);
        }

        /// <summary>
        /// Scene Viewの表示空間を考慮し、診断・Overlay表示向けに半径を投影します。
        /// </summary>
        internal static bool TryResolveApproachFocus(
            SceneView sceneView,
            UnityEngine.Object selected,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            focus = Omni.Logical.Position3.Zero;
            radius = Omni.Logical.Scalar.Zero;
            if (!TryResolveNavigationTarget(sceneView, selected, out OmniNavigationTarget target) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    target.Diameter, -1, out radius))
            {
                return false;
            }

            focus = target.Position;
            return true;
        }

        /// <summary>
        /// GameObjectを使う既存の診断・テスト向け互換境界です。
        /// </summary>
        /// <summary>
        /// 毎フレーム呼ばれる距離表示向けに、GameObject選択を<see cref="OmniSelectionTargetCache"/>経由で解決します。
        /// それ以外の選択（Entityなど）は従来の解決へ回します。
        /// </summary>
        internal static bool TryResolveApproachFocusCached(
            SceneView sceneView,
            UnityEngine.Object selected,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            GameObject gameObject = selected as GameObject;
            if (gameObject != null &&
                OmniSelectionTargetCache.TryGet(gameObject, out OmniNavigationTarget target) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(target.Diameter, -1, out radius))
            {
                focus = target.Position;
                return true;
            }

            return TryResolveApproachFocus(sceneView, selected, out focus, out radius);
        }

        internal static bool TryResolveApproachFocus(
            GameObject selected,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            return TryResolveApproachFocus(
                (UnityEngine.Object)selected, out focus, out radius);
        }

        private static readonly Renderer[] s_SingleRendererBuffer = new Renderer[1];

        /// <summary>
        /// 1つのRendererの外接球（Logical位置と全直径）を返します。選択が無いときの自由飛行速度の基準距離に使います。
        /// </summary>
        internal static bool TryResolveRendererTarget(
            Renderer renderer,
            out OmniNavigationTarget target)
        {
            target = default;
            if (renderer == null)
            {
                return false;
            }

            s_SingleRendererBuffer[0] = renderer;
            bool resolved = TryResolveRendererEnvelope(
                s_SingleRendererBuffer,
                out Omni.Logical.Position3 focus,
                out Omni.Logical.Scalar diameter);
            s_SingleRendererBuffer[0] = null;
            if (resolved)
            {
                target = new OmniNavigationTarget(focus, diameter);
            }

            return resolved;
        }

        /// <summary>
        /// 各RendererのローカルBoundsの8頂点を世界Logical座標へ変換し、全体を囲む球を返します。
        /// </summary>
        private static bool TryResolveRendererEnvelope(
            Renderer[] renderers,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar diameter)
        {
            s_EnvelopeItems.Clear();
            AppendRendererBounds(renderers, s_EnvelopeItems);
            bool resolved = TryResolveBoundsEnvelope(s_EnvelopeItems, out focus, out diameter);
            s_EnvelopeItems.Clear();
            return resolved;
        }

        private static readonly List<(UnityEngine.Transform Transform, Bounds LocalBounds)> s_EnvelopeItems =
            new List<(UnityEngine.Transform, Bounds)>();
        private static readonly List<Omni.Logical.INavigationBoundsSource> s_BoundsSources =
            new List<Omni.Logical.INavigationBoundsSource>();

        private static void AppendRendererBounds(
            Renderer[] renderers,
            List<(UnityEngine.Transform Transform, Bounds LocalBounds)> items)
        {
            if (renderers == null)
            {
                return;
            }

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];
                if (renderer != null && TryGetAuthoringLocalBounds(renderer, out Bounds localBounds))
                {
                    items.Add((renderer.transform, localBounds));
                }
            }
        }

        /// <summary>
        /// <see cref="Omni.Logical.INavigationBoundsSource"/>を実装するcomponentの宣言Boundsを追加します。
        /// 値はfloatで有限・非負のsizeだけを受け付けます（Rendererの<c>localBounds</c>と同じ検査）。
        /// </summary>
        private static void AppendDeclaredBounds(
            GameObject selected,
            List<(UnityEngine.Transform Transform, Bounds LocalBounds)> items)
        {
            s_BoundsSources.Clear();
            selected.GetComponentsInChildren(false, s_BoundsSources);
            for (int index = 0; index < s_BoundsSources.Count; index++)
            {
                if (s_BoundsSources[index] is Component component && component != null &&
                    s_BoundsSources[index].TryGetNavigationLocalBounds(out Bounds localBounds) &&
                    IsFiniteBounds(localBounds))
                {
                    items.Add((component.transform, localBounds));
                }
            }

            s_BoundsSources.Clear();
        }

        private static bool IsFiniteBounds(Bounds bounds)
        {
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;
            return float.IsFinite(center.x) && float.IsFinite(center.y) && float.IsFinite(center.z) &&
                float.IsFinite(extents.x) && float.IsFinite(extents.y) && float.IsFinite(extents.z) &&
                extents.x >= 0.0f && extents.y >= 0.0f && extents.z >= 0.0f;
        }

        /// <summary>
        /// Transformとそのローカル Bounds の組を世界Logical座標へ変換し、全体を囲む球を返します。
        /// </summary>
        private static bool TryResolveBoundsEnvelope(
            List<(UnityEngine.Transform Transform, Bounds LocalBounds)> items,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar diameter)
        {
            focus = Omni.Logical.Position3.Zero;
            diameter = Omni.Logical.Scalar.Zero;
            bool hasCorner = false;
            Omni.Logical.Scalar minX = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar minY = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar minZ = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxX = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxY = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxZ = Omni.Logical.Scalar.Zero;
            if (items == null)
            {
                return false;
            }

            for (int itemIndex = 0; itemIndex < items.Count; itemIndex++)
            {
                (UnityEngine.Transform itemTransform, Bounds localBounds) = items[itemIndex];
                if (itemTransform == null ||
                    !Omni.Logical.RenderPose.TryResolve(itemTransform, out Omni.Logical.RenderPose pose) ||
                    !pose.TryGetPosition(out Omni.Logical.Position3 position))
                {
                    continue;
                }

                bool hasRendererCorner = false;
                bool rendererIsValid = true;
                Omni.Logical.Scalar rendererMinX = Omni.Logical.Scalar.Zero;
                Omni.Logical.Scalar rendererMinY = Omni.Logical.Scalar.Zero;
                Omni.Logical.Scalar rendererMinZ = Omni.Logical.Scalar.Zero;
                Omni.Logical.Scalar rendererMaxX = Omni.Logical.Scalar.Zero;
                Omni.Logical.Scalar rendererMaxY = Omni.Logical.Scalar.Zero;
                Omni.Logical.Scalar rendererMaxZ = Omni.Logical.Scalar.Zero;
                Vector3 doubledCenter = localBounds.center * 2f;
                Vector3 size = localBounds.size;
                for (int corner = 0; corner < 8; corner++)
                {
                    // 2×world cornerを先に作ります。localBounds.extents（size/2）を
                    // Logical化すると最小量子のscaleではゼロになるためです。
                    Vector3 doubledLocalCorner = doubledCenter + new Vector3(
                        (corner & 1) == 0 ? -size.x : size.x,
                        (corner & 2) == 0 ? -size.y : size.y,
                        (corner & 4) == 0 ? -size.z : size.z);
                    if (!Omni.Logical.Vector3.TryFromFloat3(
                            (float3)doubledLocalCorner,
                            out Omni.Logical.Vector3 logicalDoubledCorner) ||
                        !Omni.Logical.Matrix3x3.TryMultiplyVector(
                            pose.Basis, logicalDoubledCorner,
                            out Omni.Logical.Vector3 doubledWorldOffset) ||
                        !TryScaleVectorByPowerOfTwo(
                            position.Value, 1,
                            out Omni.Logical.Vector3 doubledPosition) ||
                        !Omni.Logical.Vector3.TryAdd(
                            doubledPosition, doubledWorldOffset,
                            out Omni.Logical.Vector3 doubledWorldCorner))
                    {
                        rendererIsValid = false;
                        break;
                    }

                    Omni.Logical.Vector3 value = doubledWorldCorner;
                    if (!hasRendererCorner)
                    {
                        rendererMinX = rendererMaxX = value.X;
                        rendererMinY = rendererMaxY = value.Y;
                        rendererMinZ = rendererMaxZ = value.Z;
                        hasRendererCorner = true;
                        continue;
                    }

                    if (value.X < rendererMinX) rendererMinX = value.X;
                    if (value.Y < rendererMinY) rendererMinY = value.Y;
                    if (value.Z < rendererMinZ) rendererMinZ = value.Z;
                    if (value.X > rendererMaxX) rendererMaxX = value.X;
                    if (value.Y > rendererMaxY) rendererMaxY = value.Y;
                    if (value.Z > rendererMaxZ) rendererMaxZ = value.Z;
                }

                // 1つのRendererの変換に失敗しても、それまでの不完全な頂点を混ぜず、
                // 残りの解決可能な子Rendererだけで親envelopeを作ります。
                if (!rendererIsValid || !hasRendererCorner)
                {
                    continue;
                }

                if (!hasCorner)
                {
                    minX = rendererMinX;
                    minY = rendererMinY;
                    minZ = rendererMinZ;
                    maxX = rendererMaxX;
                    maxY = rendererMaxY;
                    maxZ = rendererMaxZ;
                    hasCorner = true;
                    continue;
                }

                if (rendererMinX < minX) minX = rendererMinX;
                if (rendererMinY < minY) minY = rendererMinY;
                if (rendererMinZ < minZ) minZ = rendererMinZ;
                if (rendererMaxX > maxX) maxX = rendererMaxX;
                if (rendererMaxY > maxY) maxY = rendererMaxY;
                if (rendererMaxZ > maxZ) maxZ = rendererMaxZ;
            }

            if (!hasCorner ||
                !Omni.Logical.Scalar.TryAdd(minX, maxX, out Omni.Logical.Scalar sumX) ||
                !Omni.Logical.Scalar.TryAdd(minY, maxY, out Omni.Logical.Scalar sumY) ||
                !Omni.Logical.Scalar.TryAdd(minZ, maxZ, out Omni.Logical.Scalar sumZ) ||
                // min/maxは2×world座標なので、その中点は(min+max)/4です。
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumX, -2, out Omni.Logical.Scalar centerX) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumY, -2, out Omni.Logical.Scalar centerY) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumZ, -2, out Omni.Logical.Scalar centerZ) ||
                !Omni.Logical.Scalar.TrySubtract(maxX, minX, out Omni.Logical.Scalar width) ||
                !Omni.Logical.Scalar.TrySubtract(maxY, minY, out Omni.Logical.Scalar height) ||
                !Omni.Logical.Scalar.TrySubtract(maxZ, minZ, out Omni.Logical.Scalar depth) ||
                !Omni.Logical.Vector3.TryLength(
                    new Omni.Logical.Vector3(width, height, depth), out Omni.Logical.Scalar diagonal) ||
                // 2×world AABBの対角線/2が、world AABBの全対角線（全直径）です。
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(diagonal, -1, out diameter))
            {
                return false;
            }

            focus = new Omni.Logical.Position3(new Omni.Logical.Vector3(centerX, centerY, centerZ));
            return true;
        }

        /// <summary>
        /// 編集ナビゲーションの正本となるauthoring local Boundsを返します。
        /// Mesh／TMPは既存のMesh側Boundsを使い、それを持たないLegacy TextMesh等は
        /// Radial描画がlocalBoundsへ一時適用する前の値をRegistryから取得します。
        /// </summary>
        internal static bool TryGetAuthoringLocalBounds(Renderer renderer, out Bounds localBounds)
        {
            localBounds = default;
            if (renderer == null)
            {
                return false;
            }

            bool resolved = Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(
                    renderer, out localBounds) ||
                RadialRendererBoundsRegistry.TryGetSharedFailOpenSourceLocalBounds(
                    renderer, out localBounds);
            Vector3 center = localBounds.center;
            Vector3 extents = localBounds.extents;
            return resolved &&
                float.IsFinite(center.x) &&
                float.IsFinite(center.y) &&
                float.IsFinite(center.z) &&
                float.IsFinite(extents.x) &&
                float.IsFinite(extents.y) &&
                float.IsFinite(extents.z) &&
                extents.x >= 0.0f &&
                extents.y >= 0.0f &&
                extents.z >= 0.0f;
        }

        private static bool TryScaleVectorByPowerOfTwo(
            in Omni.Logical.Vector3 value,
            int exponent,
            out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.X, exponent, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Y, exponent, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Z, exponent, out Omni.Logical.Scalar z))
            {
                return false;
            }

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        private static bool TryAbsolute(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Math.TryAbs(value, out result);
        }
    }
}
