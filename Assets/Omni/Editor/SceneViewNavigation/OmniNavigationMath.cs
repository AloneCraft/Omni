using System;
using Omni.Core;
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
        /// <summary>倍率が壊れているときに使う既定の1段階比です。</summary>
        internal const float DefaultSpeedStepRatio = 2f;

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
        internal static LogicalScalar ResolveAutoFlightSpeed(
            in LogicalScalar referenceDistanceMetres,
            double targetSeconds,
            in LogicalScalar fallbackSpeed)
        {
            if (!(referenceDistanceMetres > LogicalScalar.Zero) ||
                !double.IsFinite(targetSeconds) || !(targetSeconds > 0d) ||
                !LogicalScalar.TryFromFloat((float)targetSeconds, out LogicalScalar logicalSeconds) ||
                !(logicalSeconds > LogicalScalar.Zero) ||
                !LogicalScalar.TryDivide(
                    referenceDistanceMetres, logicalSeconds, out LogicalScalar speed) ||
                !(speed > LogicalScalar.Zero))
            {
                return fallbackSpeed;
            }

            return speed;
        }
        /// <summary>
        /// ホイール接近・後退後の新しい表面距離をLogicalのまま求めます。
        /// </summary>
        /// <param name="currentDistance">現在の表面までの残り距離（論理メートル）。負なら対象内部です。</param>
        /// <param name="steps">符号付きノッチ数。正で接近、負で後退です。</param>
        /// <param name="ratio">Inspectorから入る1ノッチあたりの無次元距離比率です。</param>
        /// <param name="minimum">表面外側として維持する最小の論理距離です。</param>
        /// <param name="newDistance">求めた論理表面距離です。</param>
        internal static bool TryResolveApproachDistance(
            in LogicalScalar currentDistance,
            int steps,
            float ratio,
            in LogicalScalar minimum,
            out LogicalScalar newDistance)
        {
            newDistance = LogicalScalar.Zero;
            if (!float.IsFinite(ratio) || ratio <= 0f || ratio == 1f ||
                !(minimum > LogicalScalar.Zero) ||
                !LogicalScalar.TryFromFloat(ratio, out LogicalScalar logicalRatio))
            {
                return false;
            }

            if (currentDistance <= LogicalScalar.Zero)
            {
                if (steps >= 0 ||
                    !LogicalScalar.TryNegate(currentDistance, out LogicalScalar depth) ||
                    !TryPower(logicalRatio, steps, out LogicalScalar factor) ||
                    !LogicalScalar.TryMultiply(depth, factor, out LogicalScalar newDepth))
                {
                    return false;
                }

                if (newDepth > minimum)
                {
                    return LogicalScalar.TryNegate(newDepth, out newDistance);
                }

                newDistance = minimum;
                return true;
            }

            LogicalScalar clampedCurrent = currentDistance > minimum ? currentDistance : minimum;
            if (!TryPower(logicalRatio, -(long)steps, out LogicalScalar scale) ||
                !LogicalScalar.TryMultiply(clampedCurrent, scale, out LogicalScalar candidate))
            {
                return false;
            }

            newDistance = candidate > minimum ? candidate : minimum;
            return true;
        }
        /// <summary>
        /// 望んだ合計距離が<c>cameraDistance</c>の安全上限を超える場合、超過分をLogicalで分離します。
        /// </summary>
        internal static bool TryResolveCappedApproachDistance(
            in LogicalScalar desiredTotalDistance,
            in LogicalScalar safeCeiling,
            out LogicalScalar cappedTotalDistance,
            out LogicalScalar pivotExcess)
        {
            cappedTotalDistance = desiredTotalDistance;
            pivotExcess = LogicalScalar.Zero;
            if (!(desiredTotalDistance > LogicalScalar.Zero) ||
                !(safeCeiling > LogicalScalar.Zero))
            {
                return false;
            }

            if (desiredTotalDistance <= safeCeiling)
            {
                return true;
            }

            cappedTotalDistance = safeCeiling;
            return LogicalScalar.TrySubtract(
                desiredTotalDistance, safeCeiling, out pivotExcess);
        }

        /// <summary>
        /// float32の<c>cameraDistance</c>で1ノッチの移動量を確実に表現できる上限を、
        /// Logical値として返します。
        /// </summary>
        /// <remarks>
        /// <c>C = stepMagnitude × 2^23 ÷ 2^8 = stepMagnitude × 2^15</c>なので、
        /// 浮動小数演算を使わず2進シフトだけで求められます。上限なしは
        /// <see cref="LogicalScalar.MaxValue"/>で表します。
        /// </remarks>
        internal static LogicalScalar ResolveCameraDistancePrecisionCeiling(
            in LogicalScalar stepMagnitude)
        {
            if (!(stepMagnitude > LogicalScalar.Zero) ||
                !LogicalScalar.TryScaleByPowerOfTwo(
                    stepMagnitude, 15, out LogicalScalar ceiling) ||
                !(ceiling > LogicalScalar.Zero))
            {
                return LogicalScalar.MaxValue;
            }

            return ceiling;
        }

        private static bool TryPower(
            in LogicalScalar value,
            long exponent,
            out LogicalScalar result)
        {
            result = LogicalScalar.One;
            if (!(value > LogicalScalar.Zero))
            {
                return false;
            }

            LogicalScalar factor = value;
            long remaining = exponent;
            if (remaining < 0)
            {
                if (!LogicalScalar.TryDivide(
                        LogicalScalar.One, value, out factor))
                {
                    return false;
                }

                remaining = -remaining;
            }

            while (remaining != 0)
            {
                if ((remaining & 1L) != 0L &&
                    !LogicalScalar.TryMultiply(result, factor, out result))
                {
                    return false;
                }

                remaining >>= 1;
                if (remaining != 0 &&
                    !LogicalScalar.TryMultiply(factor, factor, out factor))
                {
                    return false;
                }
            }

            return true;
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

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
