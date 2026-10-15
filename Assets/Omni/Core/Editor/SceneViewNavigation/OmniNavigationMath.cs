using Omni.Editor.Viewport;
using Omni.Editor.State;
using System;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene View独自ナビゲーションの計算だけを取り出した純関数群です。
    /// </summary>
    /// <remarks>
    /// <see cref="UnityEditor.SceneView"/>やイベントへ触れないので、Scene Viewを生成せずに
    /// EditModeテストで全経路を検証できます。<c>SceneViewCameraSyncMath</c>や
    /// <c>OrthoProjectionMath</c>と同じ方針です。
    /// </remarks>
    internal static class OmniNavigationMath
    {
        /// <summary>見えているオブジェクトの内側に目があるときの基準距離を、その直径に対する比で与えます。</summary>
        internal const float InsideTargetDistanceDiameterRatio = 0.01f;

        /// <summary>
        /// 選択が無いときの自由飛行の基準距離を、表示しているオブジェクト群から求めます。
        /// 各候補の外接球について「目から中心までの距離 − 半径」（表面距離）を求め、
        /// 視錐台の円錐（目の前方向・対角の半視野角、外接球の見かけの半径を加算）に入る候補の最小値を返します。
        /// 見えている候補が無ければ全候補の最小値、候補が無ければfalseです。目が外接球の内側にいる候補は
        /// 直径の<see cref="InsideTargetDistanceDiameterRatio"/>を距離とみなします（速度が0にならないように）。
        /// ただし内側の候補は外接球が実際の表面より大きい（地形に立つと常に内側になる）ため、目の外側にある
        /// 見えている候補が1つでもあればそちらを優先し、内側の候補は外側に見えている候補が無いときだけ使います。
        /// これを怠ると、広い地形の上で最寄りの内側候補（直径の1%＝数m）が基準になり飛行が極端に遅くなります。
        /// </summary>
        /// <param name="halfDiagonalRadians">視錐台の対角の半角（radian）。0以下なら視錐台の判定を行わず全候補を対象にします。</param>
        internal static bool TryResolveVisibleReferenceDistance(
            System.Collections.Generic.IReadOnlyList<OmniNavigationTarget> candidates,
            in Omni.Logical.Position3 eye,
            Vector3 forward,
            float halfDiagonalRadians,
            out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (candidates == null || candidates.Count == 0)
            {
                return false;
            }

            bool useCone = halfDiagonalRadians > 0f &&
                float.IsFinite(halfDiagonalRadians) &&
                forward.sqrMagnitude > 1e-12f;
            Vector3 forwardUnit = useCone ? forward.normalized : Vector3.forward;
            bool hasVisible = false;
            bool hasInside = false;
            bool hasAny = false;
            Omni.Logical.Scalar bestVisible = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar bestInside = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar bestAny = Omni.Logical.Scalar.Zero;
            for (int index = 0; index < candidates.Count; index++)
            {
                OmniNavigationTarget candidate = candidates[index];
                if (!(candidate.Diameter > Omni.Logical.Scalar.Zero) ||
                    !Omni.Logical.Position3.TryDifference(
                        candidate.Position, eye, out Omni.Logical.Vector3 toCentre) ||
                    !Omni.Logical.Vector3.TryLength(toCentre, out Omni.Logical.Scalar centreDistance) ||
                    !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        candidate.Diameter, -1, out Omni.Logical.Scalar radius))
                {
                    continue;
                }

                Omni.Logical.Scalar surface;
                bool inside = !(centreDistance > radius);
                if (inside)
                {
                    if (!Omni.Logical.Scalar.TryFromFloat(
                            InsideTargetDistanceDiameterRatio, out Omni.Logical.Scalar ratio) ||
                        !Omni.Logical.Scalar.TryMultiply(candidate.Diameter, ratio, out surface) ||
                        !(surface > Omni.Logical.Scalar.Zero))
                    {
                        continue;
                    }
                }
                else if (!Omni.Logical.Scalar.TrySubtract(centreDistance, radius, out surface) ||
                         !(surface > Omni.Logical.Scalar.Zero))
                {
                    continue;
                }

                if (inside)
                {
                    if (!hasInside || surface < bestInside)
                    {
                        bestInside = surface;
                        hasInside = true;
                    }

                    continue;
                }

                if (!hasAny || surface < bestAny)
                {
                    bestAny = surface;
                    hasAny = true;
                }

                bool visible = !useCone;
                if (!visible &&
                    Omni.Logical.Vector3.TryNormalize(toCentre, out Omni.Logical.Vector3 unit) &&
                    unit.TryToFloat3(out float3 direction) &&
                    Omni.Logical.Scalar.TryDivide(radius, centreDistance, out Omni.Logical.Scalar sine) &&
                    sine.TryToFloat(out float sineValue))
                {
                    float angularRadius = Mathf.Asin(Mathf.Clamp01(sineValue));
                    float cosine = Vector3.Dot(
                        new Vector3(direction.x, direction.y, direction.z), forwardUnit);
                    float angle = Mathf.Acos(Mathf.Clamp(cosine, -1f, 1f));
                    visible = angle <= halfDiagonalRadians + angularRadius;
                }

                if (visible && (!hasVisible || surface < bestVisible))
                {
                    bestVisible = surface;
                    hasVisible = true;
                }
            }

            if (hasVisible)
            {
                distance = bestVisible;
                return true;
            }

            if (hasInside)
            {
                distance = bestInside;
                return true;
            }

            if (hasAny)
            {
                distance = bestAny;
                return true;
            }

            return false;
        }

        /// <summary>
        /// <see cref="TryResolveVisibleReferenceDistance"/>と同じ結果を、倍精度の近似で候補を絞ってから
        /// 正確なLogical演算で求めます。全候補にLogical演算を掛けると約4,000候補で約90msかかるためです。
        /// </summary>
        /// <remarks>
        /// 各候補の中心・半径は倍精度へ変換済みの値（<paramref name="approximate"/>、候補ごとに
        /// x,y,z,半径の4要素、半径が0以下なら無効）を渡します。近似の誤差を保守的に見積もり、
        /// 正解（可視候補の最小・全候補の最小）になり得る候補だけを残して、残りには従来の
        /// 正確な関数を適用します。近似を使えないとき（変換失敗）は全候補へ従来の関数を適用します。
        /// </remarks>
        internal static bool TryResolveVisibleReferenceDistancePruned(
            System.Collections.Generic.IReadOnlyList<OmniNavigationTarget> candidates,
            System.Collections.Generic.IReadOnlyList<double> approximate,
            in Omni.Logical.Position3 eye,
            Vector3 forward,
            float halfDiagonalRadians,
            System.Collections.Generic.List<OmniNavigationTarget> scratch,
            out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (candidates == null || candidates.Count == 0)
            {
                return false;
            }

            if (approximate == null || approximate.Count < candidates.Count * 4 ||
                !eye.Value.X.TryToDouble(out double ex) ||
                !eye.Value.Y.TryToDouble(out double ey) ||
                !eye.Value.Z.TryToDouble(out double ez))
            {
                return TryResolveVisibleReferenceDistance(
                    candidates, in eye, forward, halfDiagonalRadians, out distance);
            }

            bool useCone = halfDiagonalRadians > 0f &&
                float.IsFinite(halfDiagonalRadians) &&
                forward.sqrMagnitude > 1e-12f;
            Vector3 forwardUnit = useCone ? forward.normalized : Vector3.forward;
            double fx = forwardUnit.x, fy = forwardUnit.y, fz = forwardUnit.z;
            double half = halfDiagonalRadians;
            // 単精度で判定している円錐の境界付近は結果が揺れるため、角度に余裕を持たせます。
            const double AngleMargin = 2e-3;

            double upperVisible = double.PositiveInfinity;
            double upperAny = double.PositiveInfinity;
            bool hasStrictVisible = false;
            int count = candidates.Count;
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    scratch.Clear();
                }

                for (int i = 0; i < count; i++)
                {
                    double radius = approximate[(i * 4) + 3];
                    if (!(radius > 0.0))
                    {
                        // 近似を持たない候補は絞り込めないので、正確な判定へ回します。
                        if (pass == 1)
                        {
                            scratch.Add(candidates[i]);
                        }

                        continue;
                    }

                    double dx = approximate[i * 4] - ex;
                    double dy = approximate[(i * 4) + 1] - ey;
                    double dz = approximate[(i * 4) + 2] - ez;
                    double d = System.Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
                    double magnitude =
                        System.Math.Abs(approximate[i * 4]) + System.Math.Abs(approximate[(i * 4) + 1]) +
                        System.Math.Abs(approximate[(i * 4) + 2]) +
                        System.Math.Abs(ex) + System.Math.Abs(ey) + System.Math.Abs(ez);
                    double error = (1e-14 * (magnitude + radius)) + (1e-9 * d) + 1e-12;
                    double surface = d - radius;
                    double lower = surface - error;
                    double upper = surface + error;

                    // 目が球の内側（または境界付近）にある候補は少数なので、無条件に正確な判定へ回します。
                    bool forced = !(d > radius + error) || !(lower > 0.0);
                    bool strictVisible = false;
                    bool looseVisible = true;
                    if (useCone && !forced)
                    {
                        double cosine = ((dx * fx) + (dy * fy) + (dz * fz)) / d;
                        double angle = System.Math.Acos(System.Math.Max(-1.0, System.Math.Min(1.0, cosine)));
                        double angularRadius = System.Math.Asin(System.Math.Min(1.0, radius / d));
                        strictVisible = angle + AngleMargin <= half + angularRadius - AngleMargin;
                        looseVisible = angle - AngleMargin <= half + angularRadius + AngleMargin;
                    }
                    else if (!useCone)
                    {
                        strictVisible = true;
                    }

                    if (pass == 0)
                    {
                        if (forced)
                        {
                            continue;
                        }

                        upperAny = System.Math.Min(upperAny, upper);
                        if (strictVisible)
                        {
                            hasStrictVisible = true;
                            upperVisible = System.Math.Min(upperVisible, upper);
                        }

                        continue;
                    }

                    bool keep = forced || lower <= upperAny ||
                        (looseVisible && (!hasStrictVisible || lower <= upperVisible));
                    if (keep)
                    {
                        scratch.Add(candidates[i]);
                    }
                }
            }

            if (scratch.Count == 0)
            {
                return false;
            }

            return TryResolveVisibleReferenceDistance(
                scratch, in eye, forward, halfDiagonalRadians, out distance);
        }

        /// <summary>
        /// 基準距離を対数領域で指数平滑します（物の出入りで飛行速度が段差にならないように）。
        /// previousが0以下なら平滑化せずtargetを返します。
        /// </summary>
        internal static float SmoothReferenceDistance(
            float previous, float target, double deltaSeconds, double timeConstantSeconds)
        {
            if (!(target > 0f) || !float.IsFinite(target))
            {
                return previous > 0f ? previous : 0f;
            }

            if (!(previous > 0f) || !float.IsFinite(previous) ||
                !(timeConstantSeconds > 0d) || !double.IsFinite(deltaSeconds) || !(deltaSeconds > 0d))
            {
                return target;
            }

            double blend = 1d - System.Math.Exp(-deltaSeconds / timeConstantSeconds);
            double logValue = System.Math.Log(previous) + ((System.Math.Log(target) - System.Math.Log(previous)) * blend);
            double value = System.Math.Exp(logValue);
            return float.IsFinite((float)value) && value > 0d ? (float)value : target;
        }

        /// <summary>倍率が壊れているときに使う既定の1段階比です。</summary>
        internal const float DefaultSpeedStepRatio = 2f;

        /// <summary>Unity標準RMB Lookと同じ、GUIピクセル当たりの回転感度（radian）です。</summary>
        internal const float LookRadiansPerPixel = 0.003f;

        /// <summary>
        /// World基準の前方がワールドYへ近づいたとき、画面上の左右旋回を保つために
        /// 開始時View Upへ補間し始める平行度です。
        /// </summary>
        private const float WorldYawAxisFallbackStartAlignment = 0.95f;

        /// <summary>World基準のYaw軸を開始時View Upへ完全に切り替える平行度です。</summary>
        private const float WorldYawAxisFallbackFullAlignment = 0.999f;

        /// <summary>ロール固定の見回しで許すピッチの絶対値(度)。極での反転を避けます。</summary>
        private const float RollLockMaxPitchDegrees = 89.9f;

        /// <summary>ドラッグDollyで接近・後退の1段階に対応するGUIピクセル数です。</summary>
        /// <remarks>
        /// 80px の右/下ドラッグは、ホイール1段とまったく同じ距離比になります。
        /// この値は操作契約であり、設定項目にはしません。
        /// </remarks>
        internal const float DollyPixelsPerStep = 80f;

        /// <summary>カーソル下アンカーを調べる9点サンプルの半径（GUIピクセル）です。</summary>
        internal const float PointerPickRadiusPixels = 6f;

        /// <summary>ホイールアンカーを同一バーストとして保持する最大間隔（秒）です。</summary>
        internal const double WheelBurstMaximumIntervalSeconds = 0.25d;

        /// <summary>ホイールアンカーを保持できる最大マウス移動量（GUIピクセル）です。</summary>
        internal const float WheelBurstMaximumPointerDriftPixels = 6f;
        /// <summary>ホイールの段数から、float境界で使う無次元の速度倍率を求めます。</summary>
        internal static float ResolveSpeedMultiplier(int step, float stepRatio)
        {
            float ratio = stepRatio;
            if (!float.IsFinite(ratio) || ratio <= 0f || ratio == 1f)
            {
                ratio = DefaultSpeedStepRatio;
            }

            return Mathf.Pow(ratio, step);
        }

        /// <summary>ホイールの段数を1段だけ進めます。</summary>
        internal static int AdvanceSpeedStep(int step, bool faster, bool slower, float stepRatio)
        {
            if (faster == slower)
            {
                return step;
            }

            int candidate = faster ? step + 1 : step - 1;
            float multiplier = ResolveSpeedMultiplier(candidate, stepRatio);
            return float.IsFinite(multiplier) && multiplier > 0f ? candidate : step;
        }

        /// <summary>
        /// ドラッグの主軸から、接近カーブへ渡す連続段数を求めます。
        /// </summary>
        /// <remarks>
        /// GUI座標の下方向は正なので、右または下へのドラッグは正（接近）、左または上は負（後退）です。
        /// 同じ対角ドラッグに対して二軸を加算しないため、斜め方向だけ不自然に速くなりません。
        /// </remarks>
        internal static bool TryResolveDominantDollySteps(Vector2 dragDelta, out double steps)
        {
            steps = 0d;
            if (!IsFinite(dragDelta))
            {
                return false;
            }

            float dominant = Mathf.Abs(dragDelta.x) >= Mathf.Abs(dragDelta.y)
                ? dragDelta.x
                : dragDelta.y;
            if (!float.IsFinite(dominant) || !(DollyPixelsPerStep > 0f))
            {
                return false;
            }

            steps = dominant / DollyPixelsPerStep;
            return double.IsFinite(steps);
        }

        /// <summary>巨大座標をfloatへ落とさず、開始カメラ平面へパン差分を射影します。</summary>
        internal static bool TryConstrainPanToPlane(
            in Omni.Logical.Position3 start, in Omni.Logical.Position3 candidate,
            Vector3 forward, out Omni.Logical.Position3 result)
        {
            result = start;
            return Omni.Logical.Position3.TryDifference(candidate, start, out Omni.Logical.Vector3 delta) &&
                Omni.Logical.Vector3.TryFromFloat3(new float3(forward.x, forward.y, forward.z), out Omni.Logical.Vector3 normal) &&
                Omni.Logical.Vector3.TryDot(normal, normal, out Omni.Logical.Scalar lengthSquared) &&
                Omni.Logical.Vector3.TryDot(delta, normal, out Omni.Logical.Scalar along) &&
                Omni.Logical.Scalar.TryDivide(along, lengthSquared, out Omni.Logical.Scalar factor) &&
                Omni.Logical.Vector3.TryScale(normal, factor, out Omni.Logical.Vector3 axial) &&
                Omni.Logical.Vector3.TrySubtract(delta, axial, out Omni.Logical.Vector3 planar) &&
                Omni.Logical.Position3.TryAdd(start, planar, out result);
        }

        /// <summary>
        /// MMB Panの開始Eyeと開始点からの総差分から、今回の絶対的な論理Eyeを求めます。
        /// </summary>
        /// <remarks>
        /// 同じドラッグ中のMouseDragは累積値ではなく開始点からの総移動量を渡します。
        /// この境界で開始Eyeを明示することで、イベントが何回に分割されても終点が変わりません。
        /// </remarks>
        internal static bool TryResolveAbsolutePanDestination(
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Vector3 totalDelta,
            out Omni.Logical.Position3 destinationEye)
        {
            return Omni.Logical.Position3.TryAdd(startEye, totalDelta, out destinationEye);
        }

        /// <summary>
        /// 自己中心Radial透視表示で、アンカーを指定GUI位置へ移す論理Eyeを解きます。
        /// </summary>
        /// <remarks>
        /// 自己中心Radialはカメラから対象への方向を保存するため、透視投影のx/z・y/zでは
        /// Radial倍率が相殺されます。開始時の論理奥行きを固定し、横・縦成分だけを解けば、
        /// 対数領域を跨いでもアンカーとカーソルが1:1で移動します。
        /// </remarks>
        internal static bool TryResolveSelfCenteredRadialPerspectivePanDestination(
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Position3 anchor,
            Vector3 cameraRight,
            Vector3 cameraUp,
            Vector3 cameraForward,
            Matrix4x4 projection,
            Vector2 desiredGuiPosition,
            float viewportWidth,
            float viewportHeight,
            out Omni.Logical.Position3 destinationEye)
        {
            destinationEye = startEye;
            if (!IsFinite(cameraRight) || !IsFinite(cameraUp) ||
                !IsFinite(cameraForward) || !IsFinite(desiredGuiPosition) ||
                !float.IsFinite(viewportWidth) || !float.IsFinite(viewportHeight) ||
                !(viewportWidth > 0f) || !(viewportHeight > 0f) ||
                !TryResolvePerspectiveViewRatios(
                    projection,
                    desiredGuiPosition,
                    viewportWidth,
                    viewportHeight,
                    out float horizontalRatio,
                    out float verticalRatio))
            {
                return false;
            }

            Vector3 right = cameraRight.normalized;
            Vector3 up = cameraUp.normalized;
            Vector3 forward = cameraForward.normalized;
            if (!IsFinite(right) || !IsFinite(up) || !IsFinite(forward) ||
                right.sqrMagnitude <= Mathf.Epsilon ||
                up.sqrMagnitude <= Mathf.Epsilon ||
                forward.sqrMagnitude <= Mathf.Epsilon ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(right.x, right.y, right.z), out Omni.Logical.Vector3 logicalRight) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(up.x, up.y, up.z), out Omni.Logical.Vector3 logicalUp) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(forward.x, forward.y, forward.z), out Omni.Logical.Vector3 logicalForward) ||
                !Omni.Logical.Position3.TryDifference(
                    anchor, startEye, out Omni.Logical.Vector3 startRelative) ||
                !Omni.Logical.Vector3.TryDot(
                    startRelative, logicalRight, out Omni.Logical.Scalar startX) ||
                !Omni.Logical.Vector3.TryDot(
                    startRelative, logicalUp, out Omni.Logical.Scalar startY) ||
                !Omni.Logical.Vector3.TryDot(
                    startRelative, logicalForward, out Omni.Logical.Scalar depth) ||
                !(depth > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    horizontalRatio, out Omni.Logical.Scalar logicalHorizontalRatio) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    verticalRatio, out Omni.Logical.Scalar logicalVerticalRatio) ||
                !Omni.Logical.Scalar.TryMultiply(
                    depth, logicalHorizontalRatio, out Omni.Logical.Scalar desiredX) ||
                !Omni.Logical.Scalar.TryMultiply(
                    depth, logicalVerticalRatio, out Omni.Logical.Scalar desiredY) ||
                !Omni.Logical.Scalar.TrySubtract(
                    startX, desiredX, out Omni.Logical.Scalar deltaX) ||
                !Omni.Logical.Scalar.TrySubtract(
                    startY, desiredY, out Omni.Logical.Scalar deltaY) ||
                !Omni.Logical.Vector3.TryScale(
                    logicalRight, deltaX, out Omni.Logical.Vector3 horizontal) ||
                !Omni.Logical.Vector3.TryScale(
                    logicalUp, deltaY, out Omni.Logical.Vector3 vertical) ||
                !Omni.Logical.Vector3.TryAdd(
                    horizontal, vertical, out Omni.Logical.Vector3 translation))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(startEye, translation, out destinationEye);
        }

        /// <summary>開始時の透視投影から、GUI位置のカメラローカルx/z・y/zを求めます。</summary>
        private static bool TryResolvePerspectiveViewRatios(
            Matrix4x4 projection,
            Vector2 guiPosition,
            float viewportWidth,
            float viewportHeight,
            out float horizontalRatio,
            out float verticalRatio)
        {
            horizontalRatio = 0f;
            verticalRatio = 0f;
            float ndcX = ((guiPosition.x / viewportWidth) * 2f) - 1f;
            float ndcY = 1f - ((guiPosition.y / viewportHeight) * 2f);
            Matrix4x4 inverse = projection.inverse;
            Vector4 cameraPoint = inverse * new Vector4(ndcX, ndcY, 0f, 1f);
            if (!float.IsFinite(cameraPoint.x) || !float.IsFinite(cameraPoint.y) ||
                !float.IsFinite(cameraPoint.z) || !float.IsFinite(cameraPoint.w) ||
                Mathf.Abs(cameraPoint.w) <= Mathf.Epsilon)
            {
                return false;
            }

            cameraPoint /= cameraPoint.w;
            float depth = -cameraPoint.z;
            if (!float.IsFinite(depth) || !(depth > Mathf.Epsilon))
            {
                return false;
            }

            horizontalRatio = cameraPoint.x / depth;
            verticalRatio = cameraPoint.y / depth;
            return float.IsFinite(horizontalRatio) && float.IsFinite(verticalRatio);
        }

        /// <summary>
        /// ドラッグ開始時に固定したカメラ基底で、GUI位置からPan用のワールドレイを作ります。
        /// </summary>
        /// <remarks>
        /// Pan中にライブの<see cref="Camera"/>からレイを取り直すと、前フレームで移動した
        /// カメラが次のドラッグ量へ混ざります。開始時の投影だけでレイを解くことで、
        /// MouseDragの分割回数によらない絶対的な移動量を得ます。
        /// </remarks>
        internal static bool TryCreatePanRay(
            Vector2 guiPosition,
            float viewportWidth,
            float viewportHeight,
            Vector3 cameraPosition,
            Vector3 cameraRight,
            Vector3 cameraUp,
            Vector3 cameraForward,
            bool orthographic,
            float orthographicSize,
            float aspect,
            float fieldOfView,
            out Ray ray)
        {
            ray = default;
            if (!IsFinite(guiPosition) ||
                !float.IsFinite(viewportWidth) || !float.IsFinite(viewportHeight) ||
                !(viewportWidth > 0f) || !(viewportHeight > 0f) ||
                !IsFinite(cameraPosition) || !IsFinite(cameraRight) ||
                !IsFinite(cameraUp) || !IsFinite(cameraForward) ||
                !float.IsFinite(aspect) || !(aspect > 0f))
            {
                return false;
            }

            Vector3 right = cameraRight.normalized;
            Vector3 up = cameraUp.normalized;
            Vector3 forward = cameraForward.normalized;
            if (!IsFinite(right) || !IsFinite(up) || !IsFinite(forward) ||
                right.sqrMagnitude <= Mathf.Epsilon ||
                up.sqrMagnitude <= Mathf.Epsilon ||
                forward.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            float normalizedX = ((guiPosition.x / viewportWidth) - 0.5f) * 2f;
            float normalizedY = (0.5f - (guiPosition.y / viewportHeight)) * 2f;
            if (!float.IsFinite(normalizedX) || !float.IsFinite(normalizedY))
            {
                return false;
            }

            if (orthographic)
            {
                if (!float.IsFinite(orthographicSize) || !(orthographicSize > 0f))
                {
                    return false;
                }

                Vector3 origin = cameraPosition +
                    (right * (normalizedX * orthographicSize * aspect)) +
                    (up * (normalizedY * orthographicSize));
                if (!IsFinite(origin))
                {
                    return false;
                }

                ray = new Ray(origin, forward);
                return true;
            }

            if (!float.IsFinite(fieldOfView) || !(fieldOfView > 0f) || !(fieldOfView < 180f))
            {
                return false;
            }

            float tangent = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 direction = (
                (right * (normalizedX * tangent * aspect)) +
                (up * (normalizedY * tangent)) +
                forward).normalized;
            if (!float.IsFinite(tangent) || !IsFinite(direction) ||
                direction.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            ray = new Ray(cameraPosition, direction);
            return true;
        }

        /// <summary>
        /// 外部Observerの透視表示で、カメラを写像空間の画面平面上で総差分だけ動かしたEyeを解きます。
        /// </summary>
        /// <remarks>
        /// 外部Observerでは物体もEyeも基準カメラ<paramref name="center"/>を中心に写像されるため、
        /// カメラ相対の表示位置は <c>map(物体-R) - map(Eye-R)</c> です。表面点の画面位置を保つには
        /// Eyeの写像値を <paramref name="mappedCameraDelta"/> だけ動かせばよく、開始Eyeから
        /// 絶対位置で解くのでMouseDragの分割回数や累積誤差に影響されません。写像の可逆範囲を越える
        /// 総差分は <see cref="TryResolveRadialPanRelative"/> が最後の有効位置で止めます。
        /// </remarks>
        internal static bool TryResolveObserverPanDestination(
            in RadialSettings curve,
            in Omni.Logical.Position3 center,
            in Omni.Logical.Position3 startEye,
            Vector3 mappedCameraDelta,
            out Omni.Logical.Position3 destinationEye)
        {
            destinationEye = startEye;
            return Omni.Logical.Position3.TryDifference(
                       startEye, center, out Omni.Logical.Vector3 eyeRelative) &&
                TryResolveRadialPanRelative(
                    curve, eyeRelative, mappedCameraDelta,
                    out Omni.Logical.Vector3 resolvedEyeRelative) &&
                Omni.Logical.Position3.TryAdd(
                    center, resolvedEyeRelative, out destinationEye);
        }

        /// <summary>
        /// Radial写像後の総差分を、開始時の相対Logical位置から正確に逆写像します。
        /// </summary>
        /// <remarks>
        /// 局所倍率による一次近似では、長いドラッグで誤差が累積します。ここでは
        /// <see cref="RadialSettings.TryMap"/>した開始位置へ総差分を一度だけ加え、
        /// <see cref="RadialSettings.TryUnmap"/>で戻します。写像の可逆範囲を超える場合は
        /// 開始点との線分上で二分探索し、最後に有効だった位置へクランプします。
        /// </remarks>
        internal static bool TryResolveRadialPanRelative(
            in RadialSettings curve,
            in Omni.Logical.Vector3 startRelative,
            Vector3 mappedTotalDelta,
            out Omni.Logical.Vector3 resolvedRelative)
        {
            resolvedRelative = startRelative;
            if (!IsFinite(mappedTotalDelta))
            {
                return false;
            }

            if (mappedTotalDelta == Vector3.zero)
            {
                return true;
            }

            if (!curve.TryMap(startRelative, out float3 startMapped))
            {
                return false;
            }

            float3 delta = new float3(
                mappedTotalDelta.x,
                mappedTotalDelta.y,
                mappedTotalDelta.z);
            float3 desiredMapped = startMapped + delta;
            if (curve.TryUnmap(desiredMapped, out resolvedRelative))
            {
                return true;
            }

            // 有界な描画空間の端を越えた場合でも、前回の有効姿勢へ飛び戻らず、
            // 開始点から到達できる最後の位置で止めます。24回ならGUI上は1px未満です。
            float lower = 0f;
            float upper = 1f;
            Omni.Logical.Vector3 best = startRelative;
            for (int i = 0; i < 24; i++)
            {
                float middle = (lower + upper) * 0.5f;
                float3 candidate = startMapped + (delta * middle);
                if (curve.TryUnmap(candidate, out Omni.Logical.Vector3 unmapped))
                {
                    lower = middle;
                    best = unmapped;
                }
                else
                {
                    upper = middle;
                }
            }

            resolvedRelative = best;
            return true;
        }

        /// <summary>2つのホイール入力が同じアンカーバーストに属するかを判定します。</summary>
        internal static bool IsSameWheelBurst(
            double elapsedSeconds,
            Vector2 previousMousePosition,
            Vector2 currentMousePosition)
        {
            return double.IsFinite(elapsedSeconds) && elapsedSeconds >= 0d &&
                elapsedSeconds <= WheelBurstMaximumIntervalSeconds &&
                IsFinite(previousMousePosition) && IsFinite(currentMousePosition) &&
                Vector2.Distance(previousMousePosition, currentMousePosition) <=
                    WheelBurstMaximumPointerDriftPixels;
        }

        /// <summary>
        /// ホイールの蓄積値から、1回のイベントで進める段数（符号が向き）と、
        /// 消費後の残り蓄積値を求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <paramref name="maxStepsPerEvent"/>で1回のイベントにつき進める段数を打ち切ります。
        /// マウスホイールの高速スピンやOS側のホイール加速で<c>accumulator</c>が閾値の何十倍にも
        /// なることがあり、上限が無いと段数が1フレームで桁違いに跳ね上がります。上限に達した場合、
        /// 端数は次のイベントへ持ち越さず0にします（持ち越すと「速く回した分だけ後から遅れて
        /// 反映される」という別の混乱を生むため）。
        /// </para>
        /// <para>
        /// 段数そのものへの上限ではありません。呼び出し側が繰り返しこの関数を呼べば
        /// （＝ホイールを繰り返し回せば）段数はどこまでも進められます。
        /// </para>
        /// </remarks>
        /// <param name="accumulator">今回のイベント分を加算済みの蓄積値。</param>
        /// <param name="threshold">1段とみなす蓄積量（正）。</param>
        /// <param name="maxStepsPerEvent">1回のイベントで進める段数の上限（正）。</param>
        /// <param name="remainingAccumulator">消費後に残す蓄積値。</param>
        /// <returns>進める段数。正が加速方向、負が減速方向。</returns>
        internal static int ResolveScrollSteps(
            double accumulator,double threshold,int maxStepsPerEvent,
            out double remainingAccumulator)
        {
            remainingAccumulator=accumulator;
            if(!double.IsFinite(accumulator)||!double.IsFinite(threshold)||threshold<=0.0||
                maxStepsPerEvent<=0)
            {
                return 0;
            }

            if(accumulator>=threshold)
            {
                int available=(int)Math.Floor(accumulator/threshold);
                int steps=Math.Min(available,maxStepsPerEvent);
                remainingAccumulator=accumulator-(steps*threshold);
                if(steps>=maxStepsPerEvent)
                {
                    remainingAccumulator=0.0;
                }

                return steps;
            }

            if(accumulator<=-threshold)
            {
                int available=(int)Math.Floor(-accumulator/threshold);
                int steps=Math.Min(available,maxStepsPerEvent);
                remainingAccumulator=accumulator+(steps*threshold);
                if(steps>=maxStepsPerEvent)
                {
                    remainingAccumulator=0.0;
                }

                return -steps;
            }

            return 0;
        }

        /// <summary>
        /// フレーム間の経過秒を、安全な範囲へ丸めて返します。
        /// </summary>
        /// <remarks>
        /// Domain Reload明けやウィンドウ非アクティブからの復帰では、前回時刻からの差が
        /// 数十秒になることがあります。そのまま積分すると1フレームで宇宙の果てまで飛びます。
        /// </remarks>
        internal static double ResolveDeltaTime(double now,double last,double maximum)
        {
            if(!double.IsFinite(now)||!double.IsFinite(last))
            {
                return 0.0;
            }

            double delta=now-last;
            if(!(delta>0.0))
            {
                return 0.0;
            }

            double limit=maximum;
            if(!double.IsFinite(limit)||limit<=0.0)
            {
                return delta;
            }

            if(delta>limit)
            {
                return limit;
            }

            return delta;
        }

        /// <summary>
        /// 選択対象（または基準点）までの距離から、自由飛行の速度段0での基準速度(m/s)を求めます。
        /// </summary>
        /// <remarks>
        /// 距離と速度はLogicalのまま計算し、秒数だけは時刻入力としてdoubleを許容します。
        /// </remarks>
        internal static Omni.Logical.Scalar ResolveAutoFlightSpeed(
            in Omni.Logical.Scalar referenceDistanceMetres,
            double targetSeconds,
            in Omni.Logical.Scalar fallbackSpeed)
        {
            if (!(referenceDistanceMetres > Omni.Logical.Scalar.Zero) ||
                !double.IsFinite(targetSeconds) || !(targetSeconds > 0d) ||
                !Omni.Logical.Scalar.TryFromFloat((float)targetSeconds, out Omni.Logical.Scalar logicalSeconds) ||
                !(logicalSeconds > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryDivide(
                    referenceDistanceMetres, logicalSeconds, out Omni.Logical.Scalar speed) ||
                !(speed > Omni.Logical.Scalar.Zero))
            {
                return fallbackSpeed;
            }

            return speed;
        }
        /// <summary>
        /// Unity標準の飛行速度の基準倍率です。標準は 移動量 = 標準の速度設定 × 9 × 経過秒
        /// （SceneViewMotion.k_FlySpeed、Unity 6000.6.4f1のデコンパイルで確認）。
        /// </summary>
        internal const float StandardFlightSpeedFactor = 9f;

        /// <summary>
        /// Unity標準のホイールズームが、delta.y 1あたりでsizeを変える割合です
        /// （SceneViewMotion.HandleScrollWheel: size += |size| × delta.y × 0.015）。
        /// </summary>
        internal const float StandardWheelSizeFractionPerDelta = 0.015f;

        /// <summary>
        /// 何も選択していないホイール接近（Pivotアンカー）の1段あたりの距離比率です。標準の
        /// 「delta.y 1あたり1.5%」に合わせ、1段=delta.y 1とみなします（1/(1-0.015)）。
        /// </summary>
        internal static readonly float StandardWheelApproachStepRatio =
            1f / (1f - StandardWheelSizeFractionPerDelta);

        /// <summary>
        /// ホイール接近の1段あたりの距離比率を返します。Pivotをアンカーにするとき（何も選択していない
        /// ホイール）はUnity標準の割合、それ以外は設定の「ホイール1ノッチの接近」です。
        /// </summary>
        internal static float ResolveWheelApproachStepRatio(OmniNavigationAnchorSource source)
        {
            return source == OmniNavigationAnchorSource.Pivot
                ? StandardWheelApproachStepRatio
                : OmniEditorSettings.instance.ApproachStepRatio;
        }

        /// <summary>
        /// Unity標準の飛行中ホイールが標準の速度設定(speedNormalized)をdelta.y 1あたり変える量です
        /// （SceneViewMotion.m_FPSScrollWheelMultiplier）。
        /// </summary>
        internal const float StandardFlightWheelSpeedNormalizedPerDelta = 0.01f;

        /// <summary>
        /// 選択対象の外接球の表面距離が、その直径に比べて極端に小さいか（視点が大きな外接球の表面に張り付いて
        /// いるか）を返します。地形のような広い対象では外接球が実際の表面より大きく、選択すると
        /// 基準距離が数mになって飛行が極端に遅くなるため、このときは見えている物の最寄り距離を使います。
        /// 小さな対象へ近づいたときは、見えている物の最寄り距離も同じ表面になるので速度は変わりません。
        /// 閾値は直径の1/128（Logicalのまま2進指数で比較）です。
        /// </summary>
        internal static bool IsSurfaceDistanceNegligibleForDiameter(
            in Omni.Logical.Scalar surfaceDistance, in Omni.Logical.Scalar diameter)
        {
            return Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    surfaceDistance, NegligibleSurfaceDistanceLog2,
                    out Omni.Logical.Scalar scaledDistance) &&
                scaledDistance < diameter;
        }

        private const int NegligibleSurfaceDistanceLog2 = 7;

        /// <summary>
        /// ホイール接近・後退後の新しい表面距離をLogicalのまま求めます。
        /// </summary>
        /// <param name="currentDistance">現在の表面までの残り距離（論理メートル）。負なら対象内部です。</param>
        /// <param name="steps">符号付きノッチ数。正で接近、負で後退です。</param>
        /// <param name="ratio">Inspectorから入る1ノッチあたりの無次元距離比率です。</param>
        /// <param name="minimum">表面外側として維持する最小の論理距離です。</param>
        /// <param name="newDistance">求めた論理表面距離です。</param>
        internal static bool TryResolveApproachDistance(
            in Omni.Logical.Scalar currentDistance,
            int steps,
            float ratio,
            in Omni.Logical.Scalar minimum,
            out Omni.Logical.Scalar newDistance)
        {
            newDistance = Omni.Logical.Scalar.Zero;
            if (!float.IsFinite(ratio) || ratio <= 1f ||
                !(minimum > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryFromFloat(ratio, out Omni.Logical.Scalar logicalRatio))
            {
                return false;
            }

            if (currentDistance <= Omni.Logical.Scalar.Zero)
            {
                if (steps >= 0 ||
                    !Omni.Logical.Scalar.TryNegate(currentDistance, out Omni.Logical.Scalar depth) ||
                    !TryScaleApproachMagnitude(
                        depth, -(long)steps, logicalRatio,
                        out Omni.Logical.Scalar newDepth))
                {
                    return false;
                }

                if (newDepth > minimum)
                {
                    return Omni.Logical.Scalar.TryNegate(newDepth, out newDistance);
                }

                newDistance = minimum;
                return true;
            }

            // 下限より近い位置からでも、ゼロ入力や接近入力で後退させません。
            // 後退は実距離から始め、設定下限への不連続なジャンプを避けます。
            Omni.Logical.Scalar effectiveMinimum = currentDistance < minimum ? currentDistance : minimum;
            if (!TryScaleApproachMagnitude(
                    currentDistance, steps, logicalRatio,
                    out Omni.Logical.Scalar candidate))
            {
                return false;
            }

            newDistance = candidate > effectiveMinimum ? candidate : effectiveMinimum;
            if (steps != 0 && newDistance == currentDistance)
            {
                return TryResolveAdjacentApproachQuantum(
                    currentDistance, steps, effectiveMinimum, out newDistance);
            }

            return true;
        }

        /// <summary>
        /// 指数倍率がLogicalの同一量子へ丸められたとき、入力方向へ最低1量子進めます。
        /// </summary>
        /// <remarks>
        /// これは極小対象専用の係数ではありません。任意の正のLogical距離に対して、
        /// 非ゼロ入力が同じ表現可能値へ丸められる場合にだけ適用する離散操作の契約です。
        /// 接近では下限を越えず、離脱では次の表現可能距離へ進みます。
        /// </remarks>
        private static bool TryResolveAdjacentApproachQuantum(
            in Omni.Logical.Scalar currentDistance,
            int steps,
            in Omni.Logical.Scalar minimum,
            out Omni.Logical.Scalar newDistance)
        {
            newDistance = currentDistance;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    Omni.Logical.Scalar.One,
                    -Omni.Logical.Precision.FractionalBits,
                    out Omni.Logical.Scalar quantum))
            {
                return false;
            }

            if (steps > 0)
            {
                if (currentDistance <= minimum)
                {
                    newDistance = minimum;
                    return true;
                }

                if (!Omni.Logical.Scalar.TrySubtract(
                        currentDistance, quantum, out Omni.Logical.Scalar closer))
                {
                    return false;
                }

                newDistance = closer > minimum ? closer : minimum;
                return true;
            }

            return Omni.Logical.Scalar.TryAdd(
                currentDistance, quantum, out newDistance);
        }

        /// <summary>
        /// ホイールと同じ接近カーブを、連続的な段数で解きます。
        /// </summary>
        /// <remarks>
        /// 整数段では従来実装と同一の固定小数点演算を使います。小数段は隣接する2つの
        /// 整数結果を<see cref="Omni.Logical.Scalar.TryLerpLog2"/>で幾何補間するため、80pxのDollyと
        /// ホイール1段が完全一致し、40pxでも自然に中間距離になります。
        /// </remarks>
        internal static bool TryResolveApproachDistance(
            in Omni.Logical.Scalar currentDistance,
            double steps,
            float ratio,
            in Omni.Logical.Scalar minimum,
            out Omni.Logical.Scalar newDistance)
        {
            newDistance = Omni.Logical.Scalar.Zero;
            if (!double.IsFinite(steps) ||
                steps < int.MinValue || steps > int.MaxValue ||
                !float.IsFinite(ratio) || ratio <= 1f ||
                !(minimum > Omni.Logical.Scalar.Zero))
            {
                return false;
            }

            double lowerAsDouble = Math.Floor(steps);
            int lower = (int)lowerAsDouble;
            double fraction = steps - lowerAsDouble;
            if (fraction <= 0d)
            {
                return TryResolveApproachDistance(
                    currentDistance, lower, ratio, minimum, out newDistance);
            }

            if (lower == int.MaxValue ||
                !TryResolveApproachDistance(
                    currentDistance, lower, ratio, minimum, out Omni.Logical.Scalar from) ||
                !TryResolveApproachDistance(
                    currentDistance, lower + 1, ratio, minimum, out Omni.Logical.Scalar to) ||
                !Omni.Logical.Scalar.TryFromFloat((float)fraction, out Omni.Logical.Scalar t))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryLerpLog2(from, to, t, out newDistance);
        }

        /// <summary>
        /// 正の距離を、正stepでは接近、負stepでは離脱するようLogicalだけで倍率適用します。
        /// </summary>
        /// <remarks>
        /// <c>ratio^-steps</c>を直接計算すると、既定値<c>1/0.95</c>の負指数が
        /// <see cref="Omni.Logical.Math.TryPowInteger"/>で失敗し、接近だけが停止します。
        /// 接近は<c>distance / ratio^steps</c>、離脱は<c>distance * ratio^-steps</c>として
        /// 正指数だけを使い、同じLogical曲線を対称に評価します。
        /// </remarks>
        private static bool TryScaleApproachMagnitude(
            in Omni.Logical.Scalar magnitude,
            long steps,
            in Omni.Logical.Scalar logicalRatio,
            out Omni.Logical.Scalar result)
        {
            result = magnitude;
            if (steps == 0L)
            {
                return true;
            }

            if (steps > 0L)
            {
                if (!TryPower(
                        logicalRatio, steps,
                        out Omni.Logical.Scalar divisor))
                {
                    // ratio>1の正指数が表現範囲を超えた場合、商は1量子未満です。
                    // 呼び出し側がLogical minimumへ丸めるため、0を返して成功とします。
                    result = Omni.Logical.Scalar.Zero;
                    return true;
                }

                return Omni.Logical.Math.TryDivideRounded(
                    magnitude, divisor, out result);
            }

            ulong absolute = (ulong)(-(steps + 1L)) + 1UL;
            if (absolute > long.MaxValue ||
                !TryPower(
                    logicalRatio, (long)absolute,
                    out Omni.Logical.Scalar multiplier))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryMultiply(
                magnitude, multiplier, out result);
        }

        /// <summary>
        /// 望んだ合計距離が<c>cameraDistance</c>の安全上限を超える場合、超過分をLogicalで分離します。
        /// </summary>
        internal static bool TryResolveCappedApproachDistance(
            in Omni.Logical.Scalar desiredTotalDistance,
            in Omni.Logical.Scalar safeCeiling,
            out Omni.Logical.Scalar cappedTotalDistance,
            out Omni.Logical.Scalar pivotExcess)
        {
            cappedTotalDistance = desiredTotalDistance;
            pivotExcess = Omni.Logical.Scalar.Zero;
            if (!(desiredTotalDistance > Omni.Logical.Scalar.Zero) ||
                !(safeCeiling > Omni.Logical.Scalar.Zero))
            {
                return false;
            }

            if (desiredTotalDistance <= safeCeiling)
            {
                return true;
            }

            cappedTotalDistance = safeCeiling;
            return Omni.Logical.Scalar.TrySubtract(
                desiredTotalDistance, safeCeiling, out pivotExcess);
        }

        /// <summary>
        /// float32の<c>cameraDistance</c>で1ノッチの移動量を確実に表現できる上限を、
        /// Logical値として返します。
        /// </summary>
        /// <remarks>
        /// <c>C = stepMagnitude × 2^23 ÷ 2^8 = stepMagnitude × 2^15</c>なので、
        /// 浮動小数演算を使わず2進シフトだけで求められます。上限なしは
        /// <see cref="Omni.Logical.Scalar.MaxValue"/>で表します。
        /// </remarks>
        internal static Omni.Logical.Scalar ResolveCameraDistancePrecisionCeiling(
            in Omni.Logical.Scalar stepMagnitude)
        {
            if (!(stepMagnitude > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    stepMagnitude, 15, out Omni.Logical.Scalar ceiling) ||
                !(ceiling > Omni.Logical.Scalar.Zero))
            {
                return Omni.Logical.Scalar.MaxValue;
            }

            return ceiling;
        }

        private static bool TryPower(
            in Omni.Logical.Scalar value, long exponent, out Omni.Logical.Scalar result)
        {
            // 接近倍率の正数制約はナビゲーション側の契約です。
            result = Omni.Logical.Scalar.Zero;
            return value > Omni.Logical.Scalar.Zero && Omni.Logical.Math.TryPowInteger(value, exponent, out result);
        }
        /// <summary>
        /// Scene ViewのGUI座標を、画面に内接する仮想Trackball上の単位ベクトルへ写像します。
        /// </summary>
        /// <remarks>
        /// 座標は3Dビューポート左上原点のGUI座標です。短辺の半分を半径にするため、
        /// 横長・縦長のScene Viewでも仮想球は真円になります。球の内側は球面、外側は
        /// Shoemake系のhyperbolic sheetへ連続的につなぎます。
        /// </remarks>
        /// <param name="mousePosition">3Dビューポート内のGUI座標（px）。</param>
        /// <param name="viewportWidth">3Dビューポート幅（px）。正である必要があります。</param>
        /// <param name="viewportHeight">3Dビューポート高さ（px）。正である必要があります。</param>
        /// <param name="vector">Trackball上の正規化済みベクトル。</param>
        /// <returns>入力が有限で、ビューポートサイズが有効ならtrue。</returns>
        internal static bool TryProjectTrackballPoint(
            Vector2 mousePosition, float viewportWidth, float viewportHeight, out Vector3 vector)
        {
            return TryProjectTrackballPoint(
                mousePosition, new Vector2(viewportWidth * 0.5f, viewportHeight * 0.5f),
                viewportWidth, viewportHeight, out vector);
        }

        /// <summary>指定したGUI中心を原点とする仮想Trackballへ写像します。</summary>
        internal static bool TryProjectTrackballPoint(
            Vector2 mousePosition, Vector2 center,
            float viewportWidth, float viewportHeight, out Vector3 vector)
        {
            vector = Vector3.forward;
            if (!IsFinite(mousePosition) || !float.IsFinite(viewportWidth) ||
                !float.IsFinite(viewportHeight) || !IsFinite(center) ||
                viewportWidth <= 0.0f || viewportHeight <= 0.0f)
            {
                return false;
            }

            float radius = 0.5f * Mathf.Min(viewportWidth, viewportHeight);
            if (!float.IsFinite(radius) || radius <= 0.0f)
            {
                return false;
            }

            float x = (mousePosition.x - center.x) / radius;
            float y = (center.y - mousePosition.y) / radius;
            float distanceSquared = x * x + y * y;
            if (!float.IsFinite(distanceSquared))
            {
                return false;
            }

            float z;
            if (distanceSquared <= 0.5f)
            {
                z = Mathf.Sqrt(Mathf.Max(0.0f, 1.0f - distanceSquared));
            }
            else
            {
                // 境界(distanceSquared=0.5)で球面側と同じz=1/sqrt(2)になり、
                // 画面端へ出ても回転速度が急変しません。
                z = 0.5f / Mathf.Sqrt(distanceSquared);
            }

            Vector3 projected = new Vector3(x, y, z);
            float magnitude = projected.magnitude;
            if (!float.IsFinite(magnitude) || magnitude <= Mathf.Epsilon)
            {
                return false;
            }

            vector = projected / magnitude;
            return IsFinite(vector);
        }

        /// <summary>
        /// 正規化済みTrackballベクトルを、指定したGUI中心を基準とする元のポインター座標へ戻します。
        /// </summary>
        /// <remarks>
        /// <see cref="TryProjectTrackballPoint(Vector2, Vector2, float, float, out Vector3)"/>の数学的逆変換です。
        /// 外部Observerで投影中心がビューポート外へ移った場合も、同じ中心を渡せば逆方向の
        /// Trackballジェスチャを合成できます。球面領域とhyperbolic sheetの境界は、正規化後の
        /// 横成分二乗が<c>0.5</c>かどうかで一意に選びます。
        /// </remarks>
        /// <param name="vector">正規化済みTrackballベクトル。有限の非零ベクトルは安全のため内部で正規化します。</param>
        /// <param name="center">Trackball中心となる3DビューポートのGUI座標（px）。ビューポート外でも構いません。</param>
        /// <param name="viewportWidth">3Dビューポート幅（px）。正である必要があります。</param>
        /// <param name="viewportHeight">3Dビューポート高さ（px）。正である必要があります。</param>
        /// <param name="mousePosition">復元した3DビューポートのGUI座標（px）。失敗時はzeroです。</param>
        /// <returns>入力・中間値・出力が有限で、上半球のTrackballベクトルを逆変換できた場合はtrue。</returns>
        internal static bool TryUnprojectTrackballPoint(
            Vector3 vector, Vector2 center,
            float viewportWidth, float viewportHeight, out Vector2 mousePosition)
        {
            mousePosition = Vector2.zero;
            if (!IsFinite(vector) || !IsFinite(center) ||
                !float.IsFinite(viewportWidth) || !float.IsFinite(viewportHeight) ||
                viewportWidth <= 0.0f || viewportHeight <= 0.0f)
            {
                return false;
            }

            double magnitudeSquared =
                (double)vector.x * vector.x +
                (double)vector.y * vector.y +
                (double)vector.z * vector.z;
            if (!double.IsFinite(magnitudeSquared) || magnitudeSquared <= 0.0d)
            {
                return false;
            }

            double inverseMagnitude = 1.0d / Math.Sqrt(magnitudeSquared);
            double normalizedX = vector.x * inverseMagnitude;
            double normalizedY = vector.y * inverseMagnitude;
            double normalizedZ = vector.z * inverseMagnitude;
            if (!double.IsFinite(normalizedX) || !double.IsFinite(normalizedY) ||
                !double.IsFinite(normalizedZ) || normalizedZ <= 0.0d)
            {
                return false;
            }

            double transverseSquared = normalizedX * normalizedX + normalizedY * normalizedY;
            if (!double.IsFinite(transverseSquared))
            {
                return false;
            }

            double x;
            double y;
            if (transverseSquared <= 0.5d)
            {
                // 球面領域では投影前ベクトルが既に単位長なので、横成分をそのまま使えます。
                x = normalizedX;
                y = normalizedY;
            }
            else
            {
                // hyperbolic sheetでは |xy| / z = 2 * r^2 です。正規化後の方向から
                // 投影前半径rを復元して、元の横方向へ戻します。
                double transverseMagnitude = Math.Sqrt(transverseSquared);
                double radiusSquared = transverseMagnitude / (2.0d * normalizedZ);
                if (!double.IsFinite(transverseMagnitude) || !double.IsFinite(radiusSquared) ||
                    transverseMagnitude <= 0.0d || radiusSquared <= 0.0d)
                {
                    return false;
                }

                double scale = Math.Sqrt(radiusSquared) / transverseMagnitude;
                x = normalizedX * scale;
                y = normalizedY * scale;
            }

            double radius = 0.5d * Math.Min(viewportWidth, viewportHeight);
            double mouseX = center.x + x * radius;
            double mouseY = center.y - y * radius;
            if (!double.IsFinite(radius) || radius <= 0.0d ||
                !double.IsFinite(mouseX) || !double.IsFinite(mouseY) ||
                mouseX < float.MinValue || mouseX > float.MaxValue ||
                mouseY < float.MinValue || mouseY > float.MaxValue)
            {
                return false;
            }

            mousePosition = new Vector2((float)mouseX, (float)mouseY);
            return IsFinite(mousePosition);
        }

        /// <summary>
        /// 2つのTrackballベクトル間の最短回転を、診断用の軸・角度とともに求めます。
        /// </summary>
        /// <param name="from">ドラッグ開始時の正規化済みTrackballベクトル。</param>
        /// <param name="to">現在位置の正規化済みTrackballベクトル。</param>
        /// <param name="deltaRotation">fromをtoへ運ぶ回転。</param>
        /// <param name="axis">回転軸。回転がない場合はzeroです。</param>
        /// <param name="angleDegrees">回転角（度）。</param>
        /// <returns>両ベクトルが有限かつ非零ならtrue。</returns>
        internal static bool TryBuildTrackballRotation(
            Vector3 from, Vector3 to, out Quaternion deltaRotation,
            out Vector3 axis, out float angleDegrees)
        {
            deltaRotation = Quaternion.identity;
            axis = Vector3.zero;
            angleDegrees = 0.0f;
            float fromMagnitudeSquared = from.sqrMagnitude;
            float toMagnitudeSquared = to.sqrMagnitude;
            if (!IsFinite(from) || !IsFinite(to) ||
                !float.IsFinite(fromMagnitudeSquared) || !float.IsFinite(toMagnitudeSquared) ||
                fromMagnitudeSquared <= Mathf.Epsilon || toMagnitudeSquared <= Mathf.Epsilon)
            {
                return false;
            }

            from.Normalize();
            to.Normalize();
            if (!IsFinite(from) || !IsFinite(to))
            {
                return false;
            }

            float dot = Mathf.Clamp(Vector3.Dot(from, to), -1.0f, 1.0f);
            Vector3 cross = Vector3.Cross(from, to);
            float crossMagnitude = cross.magnitude;

            if (crossMagnitude > 1e-6f)
            {
                axis = cross / crossMagnitude;
                angleDegrees = Mathf.Acos(dot) * Mathf.Rad2Deg;
                deltaRotation = Quaternion.AngleAxis(angleDegrees, axis);
                return true;
            }

            // 同一点では恒等回転、正反対ではfromと直交する決定的な軸を選びます。
            if (dot >= 0.0f)
            {
                return true;
            }

            Vector3 reference = Mathf.Abs(from.x) <= Mathf.Abs(from.y)
                ? (Mathf.Abs(from.x) <= Mathf.Abs(from.z) ? Vector3.right : Vector3.forward)
                : (Mathf.Abs(from.y) <= Mathf.Abs(from.z) ? Vector3.up : Vector3.forward);
            axis = Vector3.Cross(from, reference).normalized;
            angleDegrees = 180.0f;
            deltaRotation = Quaternion.AngleAxis(angleDegrees, axis);
            return true;
        }

        /// <summary>
        /// RMBドラッグ開始姿勢と累積deltaから、選択した基準の見回し姿勢を一意に求めます。
        /// </summary>
        /// <remarks>
        /// Worldでは水平にワールドY、Viewでは開始時カメラのlocal upを使います。
        /// 垂直はどちらも水平回転後のlocal rightを軸にします。毎イベントの姿勢へ差分を
        /// 積まないため、MouseDragの分割数やRepaint回数には依存しません。
        /// </remarks>
        internal static bool TryResolveSpaceLookRotation(
            Quaternion startRotation,
            Vector2 cumulativeDelta,
            OmniLookRotationBasis rotationBasis,
            bool invertHorizontal,
            bool invertVertical,
            out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            if (!IsFinite(startRotation) || !IsFinite(cumulativeDelta))
            {
                return false;
            }

            float magnitudeSquared =
                (startRotation.x * startRotation.x) +
                (startRotation.y * startRotation.y) +
                (startRotation.z * startRotation.z) +
                (startRotation.w * startRotation.w);
            if (!float.IsFinite(magnitudeSquared) || magnitudeSquared <= Mathf.Epsilon)
            {
                return false;
            }

            float inverseMagnitude = 1.0f / Mathf.Sqrt(magnitudeSquared);
            var normalizedStart = new Quaternion(
                startRotation.x * inverseMagnitude,
                startRotation.y * inverseMagnitude,
                startRotation.z * inverseMagnitude,
                startRotation.w * inverseMagnitude);
            Vector2 resolvedDelta = ApplyLookInversion(
                cumulativeDelta, invertHorizontal, invertVertical);
            float yawDegrees = resolvedDelta.x * LookRadiansPerPixel * Mathf.Rad2Deg;
            float pitchDegrees = resolvedDelta.y * LookRadiansPerPixel * Mathf.Rad2Deg;
            if (!float.IsFinite(yawDegrees) || !float.IsFinite(pitchDegrees))
            {
                return false;
            }

            if (rotationBasis != OmniLookRotationBasis.World &&
                rotationBasis != OmniLookRotationBasis.View &&
                rotationBasis != OmniLookRotationBasis.RollLock)
            {
                return false;
            }

            if (rotationBasis == OmniLookRotationBasis.RollLock)
            {
                // 開始姿勢をUnityのEuler(YXZ順: y=ヨー, x=ピッチ, z=ロール)へ分解し、
                // ロール(z)を保ったままヨーとピッチだけを加えます。
                // ピッチは頭上・足元を越えて反転しないよう極の手前で止めます。
                Vector3 startEuler = normalizedStart.eulerAngles;
                float startPitch = Mathf.DeltaAngle(0.0f, startEuler.x);
                float pitch = Mathf.Clamp(
                    startPitch + pitchDegrees, -RollLockMaxPitchDegrees, RollLockMaxPitchDegrees);
                Quaternion locked = Quaternion.Euler(pitch, startEuler.y + yawDegrees, startEuler.z);
                rotation = locked;
                return IsFinite(rotation);
            }

            Vector3 yawAxis;
            if (rotationBasis == OmniLookRotationBasis.World)
            {
                if (!TryResolveWorldYawAxis(normalizedStart, out yawAxis))
                {
                    return false;
                }
            }
            else
            {
                yawAxis = normalizedStart * Vector3.up;
            }

            if (!IsFinite(yawAxis) || yawAxis.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            Quaternion yawed =
                Quaternion.AngleAxis(yawDegrees, yawAxis.normalized) * normalizedStart;
            Vector3 yawedRight = yawed * Vector3.right;
            if (!IsFinite(yawedRight) || yawedRight.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            Quaternion candidate =
                Quaternion.AngleAxis(pitchDegrees, yawedRight.normalized) * yawed;
            float candidateMagnitudeSquared =
                (candidate.x * candidate.x) +
                (candidate.y * candidate.y) +
                (candidate.z * candidate.z) +
                (candidate.w * candidate.w);
            if (!IsFinite(candidate) ||
                !float.IsFinite(candidateMagnitudeSquared) ||
                candidateMagnitudeSquared <= Mathf.Epsilon)
            {
                return false;
            }

            float candidateInverseMagnitude = 1.0f / Mathf.Sqrt(candidateMagnitudeSquared);
            rotation = new Quaternion(
                candidate.x * candidateInverseMagnitude,
                candidate.y * candidateInverseMagnitude,
                candidate.z * candidateInverseMagnitude,
                candidate.w * candidateInverseMagnitude);
            return IsFinite(rotation);
        }

        /// <summary>
        /// World基準の水平ドラッグに使うYaw軸を解決します。通常姿勢ではワールドYを保ち、
        /// 前方とワールドYがほぼ平行になる極付近だけ開始時View Upへ滑らかに補間します。
        /// これにより真上・真下でも左右ドラッグが画面上のYawとして見え、ロール化しません。
        /// </summary>
        private static bool TryResolveWorldYawAxis(
            Quaternion normalizedStart,
            out Vector3 yawAxis)
        {
            yawAxis = Vector3.zero;
            Vector3 startForward = normalizedStart * Vector3.forward;
            Vector3 startUp = normalizedStart * Vector3.up;
            if (!IsFinite(startForward) || !IsFinite(startUp) ||
                startForward.sqrMagnitude <= Mathf.Epsilon ||
                startUp.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            startForward.Normalize();
            startUp.Normalize();
            float alignment = Mathf.Abs(Vector3.Dot(startForward, Vector3.up));
            float blend = Mathf.InverseLerp(
                WorldYawAxisFallbackStartAlignment,
                WorldYawAxisFallbackFullAlignment,
                alignment);
            // 補間境界で角速度が急変しないようsmoothstepを適用します。
            blend = blend * blend * (3.0f - (2.0f * blend));
            yawAxis = Vector3.Slerp(Vector3.up, startUp, blend);
            if (!IsFinite(yawAxis) || yawAxis.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            yawAxis.Normalize();
            return true;
        }

        /// <summary>RMB自由飛行の見回しdeltaへ、設定に応じた軸反転を適用します。</summary>
        internal static Vector2 ApplyLookInversion(
            Vector2 delta, bool invertHorizontal, bool invertVertical)
        {
            float x = delta.x;
            float y = delta.y;
            if (invertHorizontal)
            {
                x = -x;
            }

            if (invertVertical)
            {
                y = -y;
            }

            return new Vector2(x, y);
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Quaternion value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);
    }
}
