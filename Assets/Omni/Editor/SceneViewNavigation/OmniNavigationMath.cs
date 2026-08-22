using System;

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
        /// ホイール接近・後退後の新しい距離を求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>newDistance = currentDistance × ratio^(-steps)</c>という閉形式です。
        /// <paramref name="steps"/>が正（寄る）なら距離は縮み、負（離れる）なら距離は
        /// 際限なく伸びます。1ノッチで残り距離の何%を詰めるかは<paramref name="ratio"/>
        /// （<c>ratio = 1/(1-削減率)</c>）で決まります。開始距離に関わらず同じノッチ数で
        /// 同じ割合だけ寄れるため、極端なスケール差（対数的に何十桁も離れた対象）でも
        /// 一定のノッチ数で踏破できます。
        /// </para>
        /// <para>
        /// <paramref name="currentDistance"/>は「表面までの残り距離」
        /// （中心距離 − 半径）を渡してください。中心距離をそのまま渡すと寄りすぎて
        /// 対象を貫通します。0または負の残り距離は<paramref name="minimum"/>へ丸めます。
        /// </para>
        /// </remarks>
        /// <param name="currentDistance">現在の表面までの残り距離（論理メートル）。</param>
        /// <param name="steps">符号付きノッチ数。正で接近、負で後退。</param>
        /// <param name="ratio">1ノッチあたりの距離比率。1より大きい値。</param>
        /// <param name="minimum">残り距離の下限（正）。符号破綻を防ぎます。</param>
        /// <param name="newDistance">求めた新しい残り距離。</param>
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
    }
}
