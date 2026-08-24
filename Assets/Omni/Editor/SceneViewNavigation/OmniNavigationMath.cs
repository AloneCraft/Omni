using System;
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
        internal const double DefaultSpeedStepRatio=2.0;

        /// <summary>ホイールの段数から速度倍率を求めます。</summary>
        internal static double ResolveSpeedMultiplier(int step,double stepRatio)
        {
            double ratio=stepRatio;
            if(!double.IsFinite(ratio)||ratio<=0.0||ratio==1.0)
            {
                ratio=DefaultSpeedStepRatio;
            }

            return Math.Pow(ratio,step);
        }

        /// <summary>
        /// ホイールの段数を1段だけ進めます。
        /// </summary>
        /// <remarks>
        /// 段数そのものに上限・下限は設けません。倍率が有限かつ正で表せなくなる段でだけ
        /// 据え置きます。1ノッチにつき1段という制約は入力層の責務で、ここでは扱いません。
        /// </remarks>
        internal static int AdvanceSpeedStep(int step,bool faster,bool slower,double stepRatio)
        {
            if(faster==slower)
            {
                return step;
            }

            int candidate=step-1;
            if(faster)
            {
                candidate=step+1;
            }

            double multiplier=ResolveSpeedMultiplier(candidate,stepRatio);
            if(!double.IsFinite(multiplier)||multiplier<=0.0)
            {
                return step;
            }

            return candidate;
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
        /// <c>referenceDistanceMetres / targetSeconds</c>という単純なETA基準です。
        /// 「その距離を継続してだいたい<paramref name="targetSeconds"/>秒で詰められる速さ」を
        /// 基準速度とすることで、対象を選び直すたびにシーンのスケールへ自動で合います
        /// （実機で確認済みの不具合: 固定の基準速度だと、シーン全体を覆うために
        /// ホイールを何十段も回す必要があった）。距離が0または非有限（対象内部、
        /// 未選択で距離が求まらない等）のときは<paramref name="fallbackSpeed"/>
        /// （<see cref="Omni.Editor.State.OmniEditorSettings.FlightSpeedBase"/>）へ倒れます。
        /// RMB+ホイールの段数（<see cref="ResolveSpeedMultiplier"/>）は、この基準速度への
        /// 追加の倍率として引き続き効きます。
        /// </remarks>
        internal static double ResolveAutoFlightSpeed(
            double referenceDistanceMetres, double targetSeconds, double fallbackSpeed)
        {
            if(!double.IsFinite(targetSeconds)||targetSeconds<=0.0)
            {
                return fallbackSpeed;
            }

            double speed=referenceDistanceMetres/targetSeconds;
            if(!double.IsFinite(speed)||speed<=0.0)
            {
                return fallbackSpeed;
            }

            return speed;
        }

        /// <summary>
        /// ホイール接近・後退後の新しい距離を求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>外側（<paramref name="currentDistance"/>が正）</b>:
        /// <c>newDistance = currentDistance × ratio^(-steps)</c>という閉形式です。
        /// <paramref name="steps"/>が正（寄る）なら距離は縮み、負（離れる）なら距離は
        /// 際限なく伸びます。1ノッチで残り距離の何%を詰めるかは<paramref name="ratio"/>
        /// （<c>ratio = 1/(1-削減率)</c>）で決まります。開始距離に関わらず同じノッチ数で
        /// 同じ割合だけ寄れるため、極端なスケール差（対数的に何十桁も離れた対象）でも
        /// 一定のノッチ数で踏破できます。0または負の残り距離は<paramref name="minimum"/>へ
        /// 丸めます（行き過ぎて0や負にならないための床）。
        /// </para>
        /// <para>
        /// <b>内側（<paramref name="currentDistance"/>が0以下）</b>: 対象の内部に
        /// めり込んでいる状態です（自由飛行で巨大な対象を貫通すると起こり得ます、
        /// 実機で確認済み）。外側の式をそのまま使うと、めり込み量の符号・大きさを
        /// 無視して常に<paramref name="minimum"/>付近へ潰れてしまい、ホイールを
        /// どちらへ回しても結果が変わらなくなる不具合になります（実機で確認済み）。
        /// ここでは外側と対称に、<c>depth = -currentDistance</c>（めり込み量）を
        /// 後退方向（<paramref name="steps"/>が負）でのみ同じ<paramref name="ratio"/>で
        /// 縮め、表面へ戻します。近づく方向（<paramref name="steps"/>が0以上）は
        /// これ以上近づく先が無いため無効（<see langword="false"/>を返します）。
        /// <c>depth</c>が<paramref name="minimum"/>以下まで縮んだら表面を通過したと
        /// みなし、外側（<c>+minimum</c>）へ切り替えます。
        /// </para>
        /// </remarks>
        /// <param name="currentDistance">
        /// 現在の表面までの残り距離（論理メートル）。負なら対象の内部にいることを表します。
        /// </param>
        /// <param name="steps">符号付きノッチ数。正で接近、負で後退。</param>
        /// <param name="ratio">1ノッチあたりの距離比率。1より大きい値。</param>
        /// <param name="minimum">残り距離の下限（正）。符号破綻を防ぎます。</param>
        /// <param name="newDistance">求めた新しい残り距離。内側から抜けきっていなければ負です。</param>
        internal static bool TryResolveApproachDistance(
            double currentDistance,int steps,double ratio,double minimum,
            out double newDistance)
        {
            newDistance=0.0;
            if(!double.IsFinite(currentDistance)||!double.IsFinite(ratio)||ratio<=0.0||
                ratio==1.0||!double.IsFinite(minimum)||minimum<=0.0)
            {
                return false;
            }

            if(currentDistance<=0.0)
            {
                if(steps>=0)
                {
                    return false;
                }

                double depth=-currentDistance;
                double newDepth=depth*Math.Pow(ratio,steps);
                if(!double.IsFinite(newDepth))
                {
                    return false;
                }

                newDistance=newDepth>minimum?-newDepth:minimum;
                return true;
            }

            double clampedCurrent=currentDistance;
            if(!(clampedCurrent>minimum))
            {
                clampedCurrent=minimum;
            }

            double candidate=clampedCurrent*Math.Pow(ratio,-steps);
            if(!double.IsFinite(candidate))
            {
                return false;
            }

            if(!(candidate>minimum))
            {
                candidate=minimum;
            }

            newDistance=candidate;
            return true;
        }

        /// <summary>
        /// 望んだ合計距離が<c>cameraDistance</c>の安全上限を超える場合、超過分を分離します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Unityのカメラモデル恒等式<c>eye = pivot - rotation*forward*cameraDistance</c>を
        /// 前提にしています。<c>cameraDistance</c>側には<paramref name="safeCeiling"/>以下だけを
        /// 残し、超過分（<paramref name="pivotExcess"/>）は呼び出し側が<c>LogicalPivot</c>を
        /// 視線後方へ押し出すことで表現してください。こうすると<c>cameraDistance</c>自体は
        /// float精度上安全な範囲に留まったまま、実際の目の位置（論理距離）は上限なく後退できます。
        /// </para>
        /// <para>
        /// <c>SceneViewLogicalViewportController.ClampCameraDistance</c>が毎フレーム
        /// <c>cameraDistance</c>を<paramref name="safeCeiling"/>付近へ強制的に書き戻すため、
        /// この分離を行わずに<c>sceneView.size</c>だけへ反映すると、上限に達した瞬間から
        /// ホイール後退が見た目上まったく効かなくなります（実機で確認済みの不具合）。
        /// </para>
        /// </remarks>
        /// <param name="desiredTotalDistance">中心からの望ましい合計距離（論理メートル、正）。</param>
        /// <param name="safeCeiling"><c>cameraDistance</c>として安全に表現できる上限（正）。</param>
        /// <param name="cappedTotalDistance">
        /// <c>cameraDistance</c>（ひいては<c>sceneView.size</c>）へそのまま反映してよい距離。
        /// </param>
        /// <param name="pivotExcess">
        /// <c>LogicalPivot</c>を視線後方へ押し出すべき残りの距離（0以上）。
        /// </param>
        internal static void ResolveCappedApproachDistance(
            double desiredTotalDistance,double safeCeiling,
            out double cappedTotalDistance,out double pivotExcess)
        {
            cappedTotalDistance=desiredTotalDistance;
            pivotExcess=0.0;

            if(!double.IsFinite(desiredTotalDistance)||!(desiredTotalDistance>0.0)||
                !double.IsFinite(safeCeiling)||!(safeCeiling>0.0)||
                desiredTotalDistance<=safeCeiling)
            {
                return;
            }

            cappedTotalDistance=safeCeiling;
            pivotExcess=desiredTotalDistance-safeCeiling;
        }

        /// <summary>float32の仮数部が刻める段数（<c>2^23</c>）です。ulpは値をこの数で割った値になります。</summary>
        private const double Float32MantissaSteps=8388608.0;

        /// <summary>
        /// 1ノッチの移動量が、そのときの<c>cameraDistance</c>のulpの何倍以上あるべきかです。
        /// </summary>
        /// <remarks>
        /// 256は「1ノッチの移動を約0.4%の誤差で表現できる」ことを意味します。大きくするほど
        /// 移動量の精度は上がりますが、その分<c>cameraDistance</c>（＝オービット半径）が
        /// 小さく抑えられ、至近距離でのオービット中心がよりカメラ寄りになります。
        /// </remarks>
        internal const double PrecisionStepUlpMargin=256.0;

        /// <summary>
        /// 指定した大きさの値をfloat32で表したときの刻み幅（ulp）を返します。
        /// </summary>
        /// <remarks>
        /// float32の仮数は<see cref="Float32MantissaSteps"/>段なので、刻み幅は値の大きさに
        /// 比例します。「この大きさではそもそも何メートル単位でしか表せないのか」を、
        /// 精度を要求する側が知るために使います。非有限・非正の入力では0を返します
        /// （比較の下限として扱えるようにするため）。
        /// </remarks>
        internal static double ResolveFloat32Ulp(double magnitude)
        {
            if(!double.IsFinite(magnitude)||!(magnitude>0.0))
            {
                return 0.0;
            }

            double ulp=magnitude/Float32MantissaSteps;
            if(!double.IsFinite(ulp)||!(ulp>0.0))
            {
                return 0.0;
            }

            return ulp;
        }

        /// <summary>
        /// float32の<c>cameraDistance</c>で1ノッチの移動量を確実に表現できる、
        /// <c>cameraDistance</c>の上限を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>sceneView.size</c>（ひいては<c>cameraDistance</c>）はfloat32なので、値が大きいほど
        /// 刻み幅（ulp）が粗くなります。巨大な対象の表面すれすれにいると「1ノッチの移動量」が
        /// 「そのときのcameraDistanceのulp」を下回り、書き込んでも丸めで完全に消えて
        /// ホイールが効かなくなります（実機で確認済みの不具合。半径131,072mの球の表面1.07mmでは、
        /// 移動量0.46mmに対しulpが15.6mmで34倍粗かった）。
        /// </para>
        /// <para>
        /// float32の相対分解能は<c>2^-23</c>なので<c>ulp(C) ≒ C ÷ 2^23</c>です。移動量が最低
        /// <see cref="PrecisionStepUlpMargin"/>個ぶんのulpになる上限として
        /// <c>C = stepMagnitude × 2^23 ÷ PrecisionStepUlpMargin</c>を返します。呼び出し側は
        /// これと安全上限の小さい方を<see cref="ResolveCappedApproachDistance"/>へ渡し、
        /// 超過分を<c>LogicalPivot</c>（固定小数点、精度無限）へ逃がしてください。
        /// </para>
        /// <para>
        /// <b>この上限は必要なときしか効きません。</b>通常の対象・通常距離では
        /// <paramref name="stepMagnitude"/>が距離に対して十分大きく、返す上限が望んだ距離を
        /// はるかに超えるため、<see cref="ResolveCappedApproachDistance"/>は超過分0を返し、
        /// 従来とまったく同じ経路になります。
        /// </para>
        /// </remarks>
        /// <param name="stepMagnitude">1ノッチで動かしたい距離の絶対値（論理メートル）。</param>
        /// <returns>
        /// <c>cameraDistance</c>の上限。<paramref name="stepMagnitude"/>が0または非有限なら
        /// <see cref="double.PositiveInfinity"/>（＝上限なし）を返します。
        /// </returns>
        internal static double ResolveCameraDistancePrecisionCeiling(double stepMagnitude)
        {
            if(!double.IsFinite(stepMagnitude)||!(stepMagnitude>0.0))
            {
                return double.PositiveInfinity;
            }

            double ceiling=stepMagnitude*Float32MantissaSteps/PrecisionStepUlpMargin;
            if(!double.IsFinite(ceiling)||!(ceiling>0.0))
            {
                return double.PositiveInfinity;
            }

            return ceiling;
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
