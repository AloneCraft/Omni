using System;
using Unity.Mathematics;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// スケール非依存ナビゲーションの計算だけを取り出した純関数群です。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="UnityEditor.SceneView"/>やイベントへ触れないので、Scene Viewを生成せずに
    /// EditModeテストで全経路を検証できます。<c>SceneViewCameraSyncMath</c>や
    /// <c>OrthoProjectionMath</c>と同じ方針です。
    /// </para>
    /// <para>
    /// <b>すべて<c>double</c>で扱う理由。</b>Navigation Scaleが動く範囲は 1e-53〜1e29 m 程度で、
    /// <c>double</c>の表現範囲に十分収まります。<c>LogicalScalar</c>（384bit固定小数点）は
    /// 位置の積算に必要な精度を担いますが、<c>log</c>/<c>exp</c>/<c>sqrt</c>を持たないため
    /// （あるのは<c>TryReciprocal</c>と<c>TryReciprocalSqrt</c>だけ）、対数空間の平滑化や
    /// 幾何平均にはそのまま使えません。スケール値は<c>double</c>、位置は固定小数点、と
    /// 役割を分けます。
    /// </para>
    /// </remarks>
    internal static class OmniNavigationMath
    {
        /// <summary>倍率が壊れているときに使う既定の1段階比です。</summary>
        internal const double DefaultSpeedStepRatio=2.0;

        /// <summary>ピッチの既定可動域（度）。真上・真下でロールが暴れるのを避けます。</summary>
        internal const double DefaultMaximumPitchDegrees=89.9;

        /// <summary>
        /// Navigation Scaleの対数EMAを1ステップ進めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 線形空間のEMAを使わないのは、扱う範囲が82桁に及ぶためです。1e20と1e-20を
        /// 線形に平均すると、結果は事実上1e20そのものになり、小さい側の情報が消えます。
        /// 対数空間なら「桁数の平均」になり、どの桁でも同じ追従感になります。
        /// </para>
        /// <para>
        /// この値は接近・離脱の判定専用です。通常の移動速度へ直接使いません。
        /// </para>
        /// </remarks>
        /// <param name="smoothedLog">現在の平滑化値（自然対数）。</param>
        /// <param name="current">今フレームのCurrent（論理メートル、正）。</param>
        /// <param name="alpha">補間係数。0で据え置き、1で即時一致。</param>
        /// <param name="result">更新後の平滑化値（自然対数）。</param>
        internal static bool TryUpdateSmoothedLog(
            double smoothedLog,double current,double alpha,out double result)
        {
            result=smoothedLog;
            if(!double.IsFinite(smoothedLog)||!double.IsFinite(current)||current<=0.0||
                !double.IsFinite(alpha))
            {
                return false;
            }

            double clampedAlpha=alpha;
            if(clampedAlpha<0.0)
            {
                clampedAlpha=0.0;
            }
            else if(clampedAlpha>1.0)
            {
                clampedAlpha=1.0;
            }

            double targetLog=Math.Log(current);
            if(!double.IsFinite(targetLog))
            {
                return false;
            }

            double candidate=smoothedLog+(targetLog-smoothedLog)*clampedAlpha;
            if(!double.IsFinite(candidate))
            {
                return false;
            }

            result=candidate;
            return true;
        }

        /// <summary>対数空間の平滑化値を実スケールへ戻します。</summary>
        internal static bool TryResolveSmoothedScale(double smoothedLog,out double scale)
        {
            scale=0.0;
            if(!double.IsFinite(smoothedLog))
            {
                return false;
            }

            double candidate=Math.Exp(smoothedLog);
            if(!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            scale=candidate;
            return true;
        }

        /// <summary>
        /// CurrentとPreviousの桁数上の中間値（EscapeScale）を求めます。
        /// </summary>
        /// <remarks>
        /// 定義は幾何平均 sqrt(Current × Previous) ですが、そのまま掛けると
        /// Current=1e200、Previous=1e200 のような組でオーバーフローします。
        /// 対数空間で (log c + log p) / 2 を取ってから戻すことで、表現範囲の端でも
        /// 破綻しません。
        /// </remarks>
        internal static bool TryComputeEscapeScale(
            double current,double previous,out double escapeScale)
        {
            escapeScale=0.0;
            if(!double.IsFinite(current)||current<=0.0||
                !double.IsFinite(previous)||previous<=0.0)
            {
                return false;
            }

            double meanLog=(Math.Log(current)+Math.Log(previous))*0.5;
            if(!double.IsFinite(meanLog))
            {
                return false;
            }

            double candidate=Math.Exp(meanLog);
            if(!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            escapeScale=candidate;
            return true;
        }

        /// <summary>
        /// Approaching状態へ入るかを判定します。
        /// </summary>
        /// <remarks>
        /// 「平滑化スケールが継続的に減少している」ことと「移動に表面法線の内向き成分がある」
        /// ことの<b>両方</b>が要ります。片方だけでは入りません。面に沿って滑っているだけの
        /// 移動や、単に遠ざかっている最中の一瞬の揺れで状態が切り替わらないようにするためです。
        /// </remarks>
        /// <param name="smoothedDecreasing">平滑化スケールが減少しているか。</param>
        /// <param name="moveDirection">移動方向。正規化されていなくても構いません。</param>
        /// <param name="surfaceNormal">表面の外向き法線。</param>
        /// <param name="threshold">内向き成分のしきい値（0〜1）。</param>
        internal static bool ShouldBeginApproach(
            bool smoothedDecreasing,in double3 moveDirection,in double3 surfaceNormal,
            double threshold)
        {
            if(!smoothedDecreasing)
            {
                return false;
            }

            if(!TryGetCosine(moveDirection,surfaceNormal,out double cosine))
            {
                return false;
            }

            return cosine<-Math.Abs(threshold);
        }

        /// <summary>
        /// Approaching状態を解除するかを判定します。
        /// </summary>
        /// <remarks>
        /// 外向き入力が一瞬発生しただけでは解除しません。平滑化スケールがPrevious付近まで
        /// 十分に回復して初めて解除します。表面すれすれで前後に揺れるたびに基準値が
        /// 入れ替わると、脱出speedの基準そのものが定まらなくなるためです。
        /// </remarks>
        /// <param name="smoothedScale">現在の平滑化スケール。</param>
        /// <param name="previous">接近開始時に固定した基準値。</param>
        /// <param name="releaseRatio">Previousに対する回復率（0〜1）。</param>
        internal static bool ShouldEndApproach(
            double smoothedScale,double previous,double releaseRatio)
        {
            if(!double.IsFinite(smoothedScale)||smoothedScale<=0.0||
                !double.IsFinite(previous)||previous<=0.0||
                !double.IsFinite(releaseRatio)||releaseRatio<=0.0)
            {
                return false;
            }

            return smoothedScale>=previous*releaseRatio;
        }

        /// <summary>
        /// 移動方向を表面法線で分解し、成分ごとに異なるスケールを掛けた方向ベクトルを返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 表面の外向き成分だけEscapeScale、面へ近づく成分と面に沿う成分はCurrentを使います。
        /// これにより「表面すれすれでCurrentが極小になっても、離れる向きにはすぐ戻れる」
        /// 一方で、「表面に沿った微調整は極小スケールのまま」という両立ができます。
        /// </para>
        /// <para>
        /// <b>これは移動量の制限ではありません。</b>面を貫通させないクランプは行いません。
        /// Currentに最小値を設けず、表面へ極端に近づけば極小値まで下がることを許す設計なので、
        /// 貫通を止めるのはこの層の責務ではありません。
        /// </para>
        /// <para>
        /// 戻り値の大きさはスケール（論理メートル）の次元を持ちます。速度倍率と
        /// NavigationSpeedRatioは<see cref="TryResolveFrameTranslation"/>で最後に掛けます。
        /// 倍率をここで混ぜるとCurrentやEscapeScaleの意味が汚れます。
        /// </para>
        /// </remarks>
        /// <param name="moveDirection">正規化済みの移動方向。</param>
        /// <param name="surfaceNormal">表面の外向き法線。長さ0なら法線ベースの分解を行いません。</param>
        /// <param name="escapeActive">脱出処理を適用するか。</param>
        /// <param name="currentScale">通常成分に使うスケール。</param>
        /// <param name="escapeScale">外向き成分に使うスケール。</param>
        /// <param name="scaledDirection">スケールを掛けた方向ベクトル。</param>
        internal static bool TryResolveScaledDirection(
            in double3 moveDirection,in double3 surfaceNormal,bool escapeActive,
            double currentScale,double escapeScale,out double3 scaledDirection)
        {
            scaledDirection=double3.zero;
            if(!IsFinite(moveDirection)||!double.IsFinite(currentScale)||currentScale<=0.0)
            {
                return false;
            }

            if(!escapeActive||!TryNormalize(surfaceNormal,out double3 normal)||
                !double.IsFinite(escapeScale)||escapeScale<=0.0)
            {
                scaledDirection=moveDirection*currentScale;
                return true;
            }

            double outwardAmount=math.dot(moveDirection,normal);
            if(!(outwardAmount>0.0))
            {
                scaledDirection=moveDirection*currentScale;
                return true;
            }

            double3 outward=normal*outwardAmount;
            double3 rest=moveDirection-outward;
            double3 candidate=outward*escapeScale+rest*currentScale;
            if(!IsFinite(candidate))
            {
                return false;
            }

            scaledDirection=candidate;
            return true;
        }

        /// <summary>
        /// 1フレーム分の移動量を求めます。
        /// </summary>
        /// <remarks>
        /// BaseMoveSpeed = NavigationScale × NavigationSpeedRatio、
        /// FinalMoveSpeed = BaseMoveSpeed × SpeedMultiplier という段構えを守ります。
        /// 速度倍率が最後に掛かるので、Current・Previous・SmoothedScale・EscapeScaleの
        /// どれにも倍率が混ざりません。固定のメートル毎秒（最低速度など）は導入しません。
        /// </remarks>
        /// <param name="scaledDirection"><see cref="TryResolveScaledDirection"/>の戻り値。</param>
        /// <param name="speedRatio">NavigationSpeedRatio。</param>
        /// <param name="speedMultiplier">ホイールによる倍率。</param>
        /// <param name="boost">Shift押下中の一時加速倍率。押していないときは1。</param>
        /// <param name="deltaTime">前フレームからの経過秒。</param>
        /// <param name="translation">論理メートル単位の移動量。</param>
        internal static bool TryResolveFrameTranslation(
            in double3 scaledDirection,double speedRatio,double speedMultiplier,double boost,
            double deltaTime,out double3 translation)
        {
            translation=double3.zero;
            if(!IsFinite(scaledDirection)||
                !double.IsFinite(speedRatio)||speedRatio<=0.0||
                !double.IsFinite(speedMultiplier)||speedMultiplier<=0.0||
                !double.IsFinite(boost)||boost<=0.0||
                !double.IsFinite(deltaTime)||deltaTime<=0.0)
            {
                return false;
            }

            double3 candidate=scaledDirection*(speedRatio*speedMultiplier*boost*deltaTime);
            if(!IsFinite(candidate))
            {
                return false;
            }

            translation=candidate;
            return true;
        }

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
        /// なることがあり、上限が無いと段数（ひいては定数速度モードの目標速度）が1フレームで
        /// 桁違いに跳ね上がります。上限に達した場合、端数は次のイベントへ持ち越さず0にします
        /// （持ち越すと「速く回した分だけ後から遅れて反映される」という別の混乱を生むため）。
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
        /// WASD・Q/Eの押下状態から、カメラローカルの正規化された移動方向を求めます。
        /// </summary>
        /// <remarks>
        /// W/S が ±Z、D/A が ±X、E/Q が ±Y です。相反する2キーの同時押しは打ち消し合い、
        /// 何も押していなければ零ベクトルを返します。斜め移動が速くならないよう正規化します。
        /// </remarks>
        internal static double3 ResolveLocalMoveDirection(
            bool forward,bool back,bool right,bool left,bool up,bool down)
        {
            double x=0.0;
            if(right)
            {
                x+=1.0;
            }

            if(left)
            {
                x-=1.0;
            }

            double y=0.0;
            if(up)
            {
                y+=1.0;
            }

            if(down)
            {
                y-=1.0;
            }

            double z=0.0;
            if(forward)
            {
                z+=1.0;
            }

            if(back)
            {
                z-=1.0;
            }

            var direction=new double3(x,y,z);
            if(!TryNormalize(direction,out double3 normalized))
            {
                return double3.zero;
            }

            return normalized;
        }

        /// <summary>
        /// FPS型の視点回転角を更新します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 感度はNavigation Scaleに依存させません。どのスケールでも同じマウス移動量で
        /// 同じ角度だけ回るのが、この機能の「同じ操作感」という目的そのものです。
        /// </para>
        /// <para>
        /// ピッチだけをクランプし、ロールは持ちません。Yaw・Pitchの2値から姿勢を組み直すので、
        /// 累積誤差でロールが混ざることが構造的に起きません。
        /// </para>
        /// <para>
        /// <paramref name="mouseDelta"/>はGUI座標系の差分をそのまま渡してください
        /// （下方向がプラス）。Unityのオイラー角Xも下向きがプラスなので、符号の反転は不要です。
        /// </para>
        /// </remarks>
        internal static void ResolveLookAngles(
            double yaw,double pitch,in double2 mouseDelta,double sensitivity,
            double maximumPitch,out double nextYaw,out double nextPitch)
        {
            nextYaw=yaw;
            nextPitch=pitch;
            if(!double.IsFinite(yaw)||!double.IsFinite(pitch)||
                !double.IsFinite(mouseDelta.x)||!double.IsFinite(mouseDelta.y)||
                !double.IsFinite(sensitivity))
            {
                return;
            }

            double limit=Math.Abs(maximumPitch);
            if(!double.IsFinite(limit)||limit<=0.0)
            {
                limit=DefaultMaximumPitchDegrees;
            }

            double candidateYaw=yaw+mouseDelta.x*sensitivity;
            double candidatePitch=pitch+mouseDelta.y*sensitivity;
            if(!double.IsFinite(candidateYaw)||!double.IsFinite(candidatePitch))
            {
                return;
            }

            // 長時間回し続けても値が発散しないよう[0,360)へ畳みます。
            candidateYaw%=360.0;
            if(candidateYaw<0.0)
            {
                candidateYaw+=360.0;
            }

            if(candidatePitch>limit)
            {
                candidatePitch=limit;
            }
            else if(candidatePitch<-limit)
            {
                candidatePitch=-limit;
            }

            nextYaw=candidateYaw;
            nextPitch=candidatePitch;
        }

        /// <summary>
        /// 2つのスケールの間を対数空間で補間します。
        /// </summary>
        /// <remarks>
        /// 100 km から 2 m へ寄るような極端なスケール差を線形補間すると、体感のほとんどが
        /// 最後の一瞬に集中します。対数空間なら「毎フレーム同じ桁数だけ縮む」動きになります。
        /// </remarks>
        internal static bool TryInterpolateLogarithmic(
            double from,double to,double t,out double result)
        {
            result=from;
            if(!double.IsFinite(from)||from<=0.0||!double.IsFinite(to)||to<=0.0||
                !double.IsFinite(t))
            {
                return false;
            }

            double clamped=t;
            if(clamped<0.0)
            {
                clamped=0.0;
            }
            else if(clamped>1.0)
            {
                clamped=1.0;
            }

            double fromLog=Math.Log(from);
            double toLog=Math.Log(to);
            double candidate=Math.Exp(fromLog+(toLog-fromLog)*clamped);
            if(!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            result=candidate;
            return true;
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
        /// 「接近開始時の距離を目標秒数で目標残り距離まで縮める」速度係数を求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>移動量 = Current × 係数 × 倍率 × dt</c>という既存の式（Currentは残り距離を
        /// 毎フレーム即時反映する）に、固定の<c>NavigationSpeedRatio</c>の代わりにこの係数を
        /// 使うと、<c>残り距離(t) = anchorDistance × exp(-係数×t)</c>という指数減衰になります。
        /// <c>t = targetSeconds</c>で<c>残り距離 = targetResidual</c>ちょうどになるよう、
        /// <c>係数 = ln(anchorDistance / targetResidual) / targetSeconds</c>を解きます。
        /// </para>
        /// <para>
        /// <b>なぜ固定比率では駄目なのか。</b>固定比率だと同じ「1秒で何%縮むか」が
        /// 開始距離によらず一定になるだけで、「何秒で目的の近さまで寄れるか」を利用者が
        /// 予測できません。対数の性質上、開始距離が10mでも1000kmでも
        /// <c>ln(anchorDistance)</c>の増え方はごく緩やかなので、この式なら開始距離が
        /// 大きく違っても体感の到達時間はほぼ一定になります。
        /// </para>
        /// <para>
        /// <c>anchorDistance</c>は呼び出し側が「接近開始時点で1回だけ固定した距離」を渡す
        /// 契約です。毎フレームその場の残り距離を渡すと、係数も毎フレーム変わってしまい
        /// 上記の保証が成立しません。
        /// </para>
        /// </remarks>
        /// <param name="anchorDistance">接近開始時に固定した基準距離（論理メートル、正）。</param>
        /// <param name="targetResidual">目標の残り距離（論理メートル、正）。</param>
        /// <param name="targetSeconds">目標の到達秒数（正）。</param>
        /// <param name="rate">求めた速度係数。失敗時は0。</param>
        internal static bool TryResolveApproachRate(
            double anchorDistance,double targetResidual,double targetSeconds,out double rate)
        {
            rate=0.0;
            if(!double.IsFinite(anchorDistance)||anchorDistance<=0.0||
                !double.IsFinite(targetResidual)||targetResidual<=0.0||
                !double.IsFinite(targetSeconds)||targetSeconds<=0.0)
            {
                return false;
            }

            // 既に目標残り距離以下まで寄っている場合、対数が0以下になり係数が定義できません。
            // 呼び出し側で固定比率へフォールバックしてもらいます。
            if(anchorDistance<=targetResidual)
            {
                return false;
            }

            double candidate=Math.Log(anchorDistance/targetResidual)/targetSeconds;
            if(!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            rate=candidate;
            return true;
        }

        /// <summary>
        /// 現在速度を、対数補間で目標速度へ近づけます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>currentSpeed × (targetSpeed/currentSpeed)^(deltaTime/rampSeconds)</c>という式で、
        /// <c>rampSeconds</c>経過でちょうど目標速度へ到達します。<see cref="TryResolveApproachRate"/>
        /// と同じ「目標秒数で対数補間する」発想ですが、あちらは距離を縮める方向専用（
        /// <c>anchorDistance&gt;targetResidual</c>が前提）なのに対し、こちらは目標が現在値より
        /// 大きい場合（加速）・小さい場合（減速）のどちらも同じ式でそのまま扱えます。
        /// </para>
        /// <para>
        /// <c>deltaTime&gt;=rampSeconds</c>のときは指数部が1以上になり目標を通り過ぎるので、
        /// その場合は目標値そのものを返します。
        /// </para>
        /// </remarks>
        /// <param name="currentSpeed">現在速度（正）。</param>
        /// <param name="targetSpeed">目標速度（正）。</param>
        /// <param name="rampSeconds">目標到達までの秒数（正）。</param>
        /// <param name="deltaTime">経過秒数（0以上）。</param>
        /// <param name="rampedSpeed">求めた速度。失敗時は<paramref name="currentSpeed"/>。</param>
        internal static bool TryResolveRampedSpeed(
            double currentSpeed,double targetSpeed,double rampSeconds,double deltaTime,
            out double rampedSpeed)
        {
            rampedSpeed=currentSpeed;
            if(!double.IsFinite(currentSpeed)||currentSpeed<=0.0||
                !double.IsFinite(targetSpeed)||targetSpeed<=0.0||
                !double.IsFinite(rampSeconds)||rampSeconds<=0.0||
                !double.IsFinite(deltaTime)||deltaTime<0.0)
            {
                return false;
            }

            if(currentSpeed==targetSpeed||deltaTime<=0.0)
            {
                rampedSpeed=currentSpeed;
                return true;
            }

            double t=deltaTime/rampSeconds;
            if(t>=1.0)
            {
                rampedSpeed=targetSpeed;
                return true;
            }

            double candidate=currentSpeed*Math.Pow(targetSpeed/currentSpeed,t);
            if(!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            rampedSpeed=candidate;
            return true;
        }

        /// <summary>2つのベクトルのなす角の余弦を求めます。どちらかが零なら失敗します。</summary>
        private static bool TryGetCosine(in double3 a,in double3 b,out double cosine)
        {
            cosine=0.0;
            if(!TryNormalize(a,out double3 normalizedA)||
                !TryNormalize(b,out double3 normalizedB))
            {
                return false;
            }

            double candidate=math.dot(normalizedA,normalizedB);
            if(!double.IsFinite(candidate))
            {
                return false;
            }

            cosine=candidate;
            return true;
        }

        private static bool TryNormalize(in double3 value,out double3 normalized)
        {
            normalized=double3.zero;
            if(!IsFinite(value))
            {
                return false;
            }

            double lengthSquared=math.dot(value,value);
            if(!(lengthSquared>0.0)||!double.IsFinite(lengthSquared))
            {
                return false;
            }

            double length=Math.Sqrt(lengthSquared);
            if(!double.IsFinite(length)||length<=0.0)
            {
                return false;
            }

            normalized=value/length;
            return true;
        }

        private static bool IsFinite(in double3 value)
        {
            return double.IsFinite(value.x)&&double.IsFinite(value.y)&&
                double.IsFinite(value.z);
        }
    }
}
