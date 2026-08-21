using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationMath"/>の純関数群のテストです。
    /// </summary>
    /// <remarks>
    /// Scene Viewスケール非依存ナビゲーションの中核は、対数空間の平滑化・幾何平均・
    /// 法線による移動成分の分解という3つの計算に集約されています。いずれも
    /// 1e-53〜1e29 という82桁の範囲で破綻しないことが要件なので、通常の値だけでなく
    /// 表現範囲の端でも検証します。
    /// </remarks>
    [TestFixture]
    public class OmniNavigationMathTests
    {
        private const double Tolerance=1e-9;

        [Test]
        public void TryUpdateSmoothedLog()
        {
            {
                //alpha=0では平滑化値が動かない
                double start=System.Math.Log(10.0);
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(start,1000.0,0.0,out double result);

                Assert.That(ok,Is.True);
                Assert.That(result,Is.EqualTo(start).Within(Tolerance));
            }
            {
                //alpha=1では目標値へ即時一致する
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(
                    System.Math.Log(10.0),1000.0,1.0,out double result);

                Assert.That(ok,Is.True);
                Assert.That(result,Is.EqualTo(System.Math.Log(1000.0)).Within(Tolerance));
            }
            {
                //alpha=0.5は対数空間の中点＝幾何平均になる。1から100の中点は10
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(0.0,100.0,0.5,out double result);

                Assert.That(ok,Is.True);
                Assert.That(System.Math.Exp(result),Is.EqualTo(10.0).Within(1e-6));
            }
            {
                //82桁を跨いでも有限に収まる
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(
                    System.Math.Log(1.0e-53),1.0e29,0.5,out double result);

                Assert.That(ok,Is.True);
                Assert.That(double.IsFinite(result),Is.True);
            }
            {
                //Currentが非正なら対数を取れないので拒否し、出力は据え置く
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(1.5,0.0,0.5,out double result);

                Assert.That(ok,Is.False);
                Assert.That(result,Is.EqualTo(1.5).Within(Tolerance));
            }
            {
                //alphaがNaNなら拒否する
                bool ok=OmniNavigationMath.TryUpdateSmoothedLog(
                    1.5,10.0,double.NaN,out double result);

                Assert.That(ok,Is.False);
                Assert.That(result,Is.EqualTo(1.5).Within(Tolerance));
            }
        }

        [Test]
        public void TryResolveSmoothedScale()
        {
            {
                //対数値から実スケールへ戻せる
                bool ok=OmniNavigationMath.TryResolveSmoothedScale(
                    System.Math.Log(1234.5),out double scale);

                Assert.That(ok,Is.True);
                Assert.That(scale,Is.EqualTo(1234.5).Within(1e-6));
            }
            {
                //expが溢れる対数値は拒否する
                bool ok=OmniNavigationMath.TryResolveSmoothedScale(1.0e5,out double scale);

                Assert.That(ok,Is.False);
                Assert.That(scale,Is.EqualTo(0.0));
            }
            {
                //NaNは拒否する
                bool ok=OmniNavigationMath.TryResolveSmoothedScale(double.NaN,out double _);

                Assert.That(ok,Is.False);
            }
        }

        [Test]
        public void TryComputeEscapeScale()
        {
            {
                //桁数上の中間値になる。1e-6と1e6の中間は1
                bool ok=OmniNavigationMath.TryComputeEscapeScale(
                    1.0e-6,1.0e6,out double escapeScale);

                Assert.That(ok,Is.True);
                Assert.That(escapeScale,Is.EqualTo(1.0).Within(1e-6));
            }
            {
                //素直な幾何平均。4と9の中間は6
                bool ok=OmniNavigationMath.TryComputeEscapeScale(4.0,9.0,out double escapeScale);

                Assert.That(ok,Is.True);
                Assert.That(escapeScale,Is.EqualTo(6.0).Within(1e-9));
            }
            {
                //sqrt(c*p)を直接計算すると積が溢れる組でも有限に求まる
                bool ok=OmniNavigationMath.TryComputeEscapeScale(
                    1.0e200,1.0e200,out double escapeScale);

                Assert.That(ok,Is.True);
                Assert.That(escapeScale,Is.EqualTo(1.0e200).Within(1.0e190));
            }
            {
                //0や負数は拒否する
                Assert.That(
                    OmniNavigationMath.TryComputeEscapeScale(0.0,10.0,out double _),Is.False);
                Assert.That(
                    OmniNavigationMath.TryComputeEscapeScale(10.0,-1.0,out double _),Is.False);
                Assert.That(
                    OmniNavigationMath.TryComputeEscapeScale(
                        double.PositiveInfinity,10.0,out double _),Is.False);
            }
        }

        [Test]
        public void ShouldBeginApproach()
        {
            var up=new double3(0.0,1.0,0.0);
            {
                //平滑化スケールが減っていて、かつ法線の内向き成分があるときだけ入る
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(
                        true,new double3(0.0,-1.0,0.0),up,0.1),
                    Is.True);
            }
            {
                //減少していなければ、真正面から突っ込んでいても入らない
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(
                        false,new double3(0.0,-1.0,0.0),up,0.1),
                    Is.False);
            }
            {
                //面に沿った横移動は接近ではない
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(
                        true,new double3(1.0,0.0,0.0),up,0.1),
                    Is.False);
            }
            {
                //外向きの移動は接近ではない
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(true,up,up,0.1),Is.False);
            }
            {
                //しきい値に届かない浅い角度では入らない
                var shallow=new double3(1.0,-0.05,0.0);
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(true,shallow,up,0.5),Is.False);
            }
            {
                //法線が零ベクトル（LogicalTransformの点Anchor）なら法線ベースの判定をしない
                Assert.That(
                    OmniNavigationMath.ShouldBeginApproach(
                        true,new double3(0.0,-1.0,0.0),double3.zero,0.1),
                    Is.False);
            }
        }

        [Test]
        public void ShouldEndApproach()
        {
            {
                //Previous付近まで回復したら解除する
                Assert.That(OmniNavigationMath.ShouldEndApproach(100.0,100.0,0.9),Is.True);
            }
            {
                //しきい値ちょうどでも解除する
                Assert.That(OmniNavigationMath.ShouldEndApproach(90.0,100.0,0.9),Is.True);
            }
            {
                //まだ十分に戻っていなければ解除しない。外向き入力が一瞬入っただけの状態がこれ
                Assert.That(OmniNavigationMath.ShouldEndApproach(50.0,100.0,0.9),Is.False);
            }
            {
                //壊れた値では解除しない（安全側＝接近状態を維持）
                Assert.That(OmniNavigationMath.ShouldEndApproach(0.0,100.0,0.9),Is.False);
                Assert.That(OmniNavigationMath.ShouldEndApproach(100.0,0.0,0.9),Is.False);
                Assert.That(
                    OmniNavigationMath.ShouldEndApproach(double.NaN,100.0,0.9),Is.False);
            }
        }

        [Test]
        public void TryResolveScaledDirection()
        {
            var up=new double3(0.0,1.0,0.0);
            {
                //脱出中でなければ全成分がCurrent基準
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    new double3(0.0,0.0,1.0),up,false,2.0,100.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.z,Is.EqualTo(2.0).Within(Tolerance));
            }
            {
                //真上（法線方向）への移動は全量がEscapeScale
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    up,up,true,1.0e-6,1.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.y,Is.EqualTo(1.0).Within(Tolerance));
            }
            {
                //面に沿う移動はEscapeScaleを使わない
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    new double3(1.0,0.0,0.0),up,true,1.0e-6,1.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.x,Is.EqualTo(1.0e-6).Within(1e-15));
            }
            {
                //面へ近づく成分もEscapeScaleを使わない
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    new double3(0.0,-1.0,0.0),up,true,1.0e-6,1.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.y,Is.EqualTo(-1.0e-6).Within(1e-15));
            }
            {
                //斜め45度では法線成分だけがEscapeScale、接線成分はCurrentのまま
                double component=1.0/System.Math.Sqrt(2.0);
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    new double3(0.0,component,component),up,true,1.0,100.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.y,Is.EqualTo(component*100.0).Within(1e-9));
                Assert.That(scaled.z,Is.EqualTo(component).Within(1e-9));
            }
            {
                //法線を持たない対象では脱出処理を適用せず、全量がCurrent基準になる
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    up,double3.zero,true,3.0,100.0,out double3 scaled);

                Assert.That(ok,Is.True);
                Assert.That(scaled.y,Is.EqualTo(3.0).Within(Tolerance));
            }
            {
                //Currentが非正なら移動量を決められない
                bool ok=OmniNavigationMath.TryResolveScaledDirection(
                    up,up,true,0.0,100.0,out double3 _);

                Assert.That(ok,Is.False);
            }
        }

        [Test]
        public void TryResolveFrameTranslation()
        {
            {
                //Scale × Ratio × Multiplier × dt の段構え
                bool ok=OmniNavigationMath.TryResolveFrameTranslation(
                    new double3(0.0,0.0,10.0),1.0,4.0,1.0,0.5,out double3 translation);

                Assert.That(ok,Is.True);
                Assert.That(translation.z,Is.EqualTo(20.0).Within(Tolerance));
            }
            {
                //Shift加速は独立した倍率として最後に掛かる
                bool ok=OmniNavigationMath.TryResolveFrameTranslation(
                    new double3(0.0,0.0,10.0),1.0,1.0,3.0,1.0,out double3 translation);

                Assert.That(ok,Is.True);
                Assert.That(translation.z,Is.EqualTo(30.0).Within(Tolerance));
            }
            {
                //経過時間が0のフレームでは移動しない
                Assert.That(
                    OmniNavigationMath.TryResolveFrameTranslation(
                        new double3(0.0,0.0,10.0),1.0,1.0,1.0,0.0,out double3 _),
                    Is.False);
            }
            {
                //壊れた倍率では移動しない
                Assert.That(
                    OmniNavigationMath.TryResolveFrameTranslation(
                        new double3(0.0,0.0,10.0),1.0,0.0,1.0,0.5,out double3 _),
                    Is.False);
            }
        }

        [Test]
        public void ResolveSpeedMultiplier()
        {
            {
                //段0は等倍
                Assert.That(
                    OmniNavigationMath.ResolveSpeedMultiplier(0,2.0),
                    Is.EqualTo(1.0).Within(Tolerance));
            }
            {
                //Cを3回で8倍、Zを3回で0.125倍
                Assert.That(
                    OmniNavigationMath.ResolveSpeedMultiplier(3,2.0),
                    Is.EqualTo(8.0).Within(Tolerance));
                Assert.That(
                    OmniNavigationMath.ResolveSpeedMultiplier(-3,2.0),
                    Is.EqualTo(0.125).Within(Tolerance));
            }
            {
                //壊れた比率は既定の2倍へ落とす
                Assert.That(
                    OmniNavigationMath.ResolveSpeedMultiplier(1,0.0),
                    Is.EqualTo(2.0).Within(Tolerance));
                Assert.That(
                    OmniNavigationMath.ResolveSpeedMultiplier(1,double.NaN),
                    Is.EqualTo(2.0).Within(Tolerance));
            }
        }

        [Test]
        public void AdvanceSpeedStep()
        {
            {
                //Cで1段上がり、Zで1段下がる
                Assert.That(OmniNavigationMath.AdvanceSpeedStep(0,true,false,2.0),Is.EqualTo(1));
                Assert.That(OmniNavigationMath.AdvanceSpeedStep(0,false,true,2.0),Is.EqualTo(-1));
            }
            {
                //同時押しと無入力はどちらも据え置き
                Assert.That(OmniNavigationMath.AdvanceSpeedStep(5,true,true,2.0),Is.EqualTo(5));
                Assert.That(OmniNavigationMath.AdvanceSpeedStep(5,false,false,2.0),Is.EqualTo(5));
            }
            {
                //上限・下限は設けないが、倍率が有限かつ正で表せなくなる段では据え置く
                Assert.That(
                    OmniNavigationMath.AdvanceSpeedStep(1023,true,false,2.0),Is.EqualTo(1023));
                Assert.That(
                    OmniNavigationMath.AdvanceSpeedStep(-1074,false,true,2.0),Is.EqualTo(-1074));
            }
            {
                //実用域では素直に進む
                Assert.That(OmniNavigationMath.AdvanceSpeedStep(30,true,false,2.0),Is.EqualTo(31));
            }
        }

        [Test]
        public void ResolveScrollSteps()
        {
            {
                //閾値未満は0段、蓄積値もそのまま
                int steps=OmniNavigationMath.ResolveScrollSteps(2.9,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(0));
                Assert.That(remaining,Is.EqualTo(2.9));
            }
            {
                //閾値をちょうど1回分だけ跨いだら1段、端数は残す
                int steps=OmniNavigationMath.ResolveScrollSteps(4.0,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(1));
                Assert.That(remaining,Is.EqualTo(1.0).Within(1e-9));
            }
            {
                //マイナス方向も対称に扱う
                int steps=OmniNavigationMath.ResolveScrollSteps(-4.0,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(-1));
                Assert.That(remaining,Is.EqualTo(-1.0).Within(1e-9));
            }
            {
                //上限に達しない範囲では、跨いだ回数ぶんそのまま進む
                int steps=OmniNavigationMath.ResolveScrollSteps(7.0,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(2));
                Assert.That(remaining,Is.EqualTo(1.0).Within(1e-9));
            }
            {
                //高速スピンで閾値の何十倍もの蓄積値が来ても、1イベントで進む段数は上限で頭打ち。
                //端数は次のイベントへ持ち越さず0にする（実機で確認済みの暴走の再発防止）。
                int steps=OmniNavigationMath.ResolveScrollSteps(180.0,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(3));
                Assert.That(remaining,Is.EqualTo(0.0));
            }
            {
                //ちょうど上限段数ぶんだけ来た場合も、端数(0)はそのまま
                int steps=OmniNavigationMath.ResolveScrollSteps(9.0,3.0,3,out double remaining);
                Assert.That(steps,Is.EqualTo(3));
                Assert.That(remaining,Is.EqualTo(0.0));
            }
            {
                //非正・非有限の閾値や上限は0段を返し、蓄積値も変えない
                Assert.That(
                    OmniNavigationMath.ResolveScrollSteps(10.0,0.0,3,out double r1),Is.EqualTo(0));
                Assert.That(r1,Is.EqualTo(10.0));
                Assert.That(
                    OmniNavigationMath.ResolveScrollSteps(10.0,3.0,0,out double r2),Is.EqualTo(0));
                Assert.That(r2,Is.EqualTo(10.0));
                Assert.That(
                    OmniNavigationMath.ResolveScrollSteps(
                        double.NaN,3.0,3,out double r3),Is.EqualTo(0));
                Assert.That(r3,Is.EqualTo(double.NaN));
            }
        }

        [Test]
        public void ResolveLocalMoveDirection()
        {
            {
                //Wは前方＝+Z
                double3 direction=OmniNavigationMath.ResolveLocalMoveDirection(
                    true,false,false,false,false,false);

                Assert.That(direction.z,Is.EqualTo(1.0).Within(Tolerance));
                Assert.That(direction.x,Is.EqualTo(0.0).Within(Tolerance));
                Assert.That(direction.y,Is.EqualTo(0.0).Within(Tolerance));
            }
            {
                //Eは上＝+Y、Qは下＝-Y
                Assert.That(
                    OmniNavigationMath.ResolveLocalMoveDirection(
                        false,false,false,false,true,false).y,
                    Is.EqualTo(1.0).Within(Tolerance));
                Assert.That(
                    OmniNavigationMath.ResolveLocalMoveDirection(
                        false,false,false,false,false,true).y,
                    Is.EqualTo(-1.0).Within(Tolerance));
            }
            {
                //斜めは正規化されるので、斜め移動だけ速くならない
                double3 direction=OmniNavigationMath.ResolveLocalMoveDirection(
                    true,false,true,false,false,false);
                double expected=1.0/System.Math.Sqrt(2.0);

                Assert.That(direction.x,Is.EqualTo(expected).Within(Tolerance));
                Assert.That(direction.z,Is.EqualTo(expected).Within(Tolerance));
                Assert.That(math.length(direction),Is.EqualTo(1.0).Within(Tolerance));
            }
            {
                //相反する同時押しは打ち消し合う
                Assert.That(
                    math.lengthsq(
                        OmniNavigationMath.ResolveLocalMoveDirection(
                            true,true,false,false,false,false)),
                    Is.EqualTo(0.0).Within(Tolerance));
                Assert.That(
                    math.lengthsq(
                        OmniNavigationMath.ResolveLocalMoveDirection(
                            true,true,true,true,true,true)),
                    Is.EqualTo(0.0).Within(Tolerance));
            }
            {
                //無入力は零ベクトル
                Assert.That(
                    math.lengthsq(
                        OmniNavigationMath.ResolveLocalMoveDirection(
                            false,false,false,false,false,false)),
                    Is.EqualTo(0.0).Within(Tolerance));
            }
        }

        [Test]
        public void ResolveLookAngles()
        {
            {
                //マウスが動いていなければ角度は変わらない
                OmniNavigationMath.ResolveLookAngles(
                    30.0,10.0,double2.zero,0.15,89.9,out double yaw,out double pitch);

                Assert.That(yaw,Is.EqualTo(30.0).Within(Tolerance));
                Assert.That(pitch,Is.EqualTo(10.0).Within(Tolerance));
            }
            {
                //Yawは[0,360)へ畳まれる
                OmniNavigationMath.ResolveLookAngles(
                    350.0,0.0,new double2(20.0,0.0),1.0,89.9,out double yaw,out double _);

                Assert.That(yaw,Is.EqualTo(10.0).Within(Tolerance));
            }
            {
                //負方向へ回しても畳まれる
                OmniNavigationMath.ResolveLookAngles(
                    5.0,0.0,new double2(-10.0,0.0),1.0,89.9,out double yaw,out double _);

                Assert.That(yaw,Is.EqualTo(355.0).Within(Tolerance));
            }
            {
                //ピッチは可動域でクランプされ、真上・真下を越えない
                OmniNavigationMath.ResolveLookAngles(
                    0.0,80.0,new double2(0.0,100.0),1.0,89.9,out double _,out double pitch);

                Assert.That(pitch,Is.EqualTo(89.9).Within(Tolerance));

                OmniNavigationMath.ResolveLookAngles(
                    0.0,-80.0,new double2(0.0,-100.0),1.0,89.9,out double _,out double lower);

                Assert.That(lower,Is.EqualTo(-89.9).Within(Tolerance));
            }
            {
                //壊れた入力では角度を書き換えない
                OmniNavigationMath.ResolveLookAngles(
                    30.0,10.0,new double2(double.NaN,0.0),1.0,89.9,
                    out double yaw,out double pitch);

                Assert.That(yaw,Is.EqualTo(30.0).Within(Tolerance));
                Assert.That(pitch,Is.EqualTo(10.0).Within(Tolerance));
            }
        }

        [Test]
        public void TryInterpolateLogarithmic()
        {
            {
                //中点は幾何平均。100kmから2mの中点はsqrt(1e5*2)
                bool ok=OmniNavigationMath.TryInterpolateLogarithmic(
                    1.0e5,2.0,0.5,out double result);

                Assert.That(ok,Is.True);
                Assert.That(result,Is.EqualTo(System.Math.Sqrt(2.0e5)).Within(1e-6));
            }
            {
                //端は入力値そのもの
                OmniNavigationMath.TryInterpolateLogarithmic(1.0e5,2.0,0.0,out double atStart);
                OmniNavigationMath.TryInterpolateLogarithmic(1.0e5,2.0,1.0,out double atEnd);

                Assert.That(atStart,Is.EqualTo(1.0e5).Within(1e-6));
                Assert.That(atEnd,Is.EqualTo(2.0).Within(1e-9));
            }
            {
                //範囲外のtはクランプされる
                OmniNavigationMath.TryInterpolateLogarithmic(1.0e5,2.0,-1.0,out double below);
                OmniNavigationMath.TryInterpolateLogarithmic(1.0e5,2.0,5.0,out double above);

                Assert.That(below,Is.EqualTo(1.0e5).Within(1e-6));
                Assert.That(above,Is.EqualTo(2.0).Within(1e-9));
            }
            {
                //非正の端点は対数を取れないので拒否する
                Assert.That(
                    OmniNavigationMath.TryInterpolateLogarithmic(0.0,2.0,0.5,out double _),
                    Is.False);
            }
        }

        [Test]
        public void ResolveDeltaTime()
        {
            {
                //通常の差分はそのまま通す
                Assert.That(
                    OmniNavigationMath.ResolveDeltaTime(10.0,9.9,0.5),
                    Is.EqualTo(0.1).Within(1e-12));
            }
            {
                //Domain Reload明けの巨大な差分は頭打ちにする
                Assert.That(
                    OmniNavigationMath.ResolveDeltaTime(10.0,0.0,0.5),
                    Is.EqualTo(0.5).Within(Tolerance));
            }
            {
                //時刻が巻き戻ったフレームでは移動しない
                Assert.That(
                    OmniNavigationMath.ResolveDeltaTime(9.0,10.0,0.5),
                    Is.EqualTo(0.0).Within(Tolerance));
                Assert.That(
                    OmniNavigationMath.ResolveDeltaTime(10.0,10.0,0.5),
                    Is.EqualTo(0.0).Within(Tolerance));
            }
            {
                //壊れた時刻では移動しない
                Assert.That(
                    OmniNavigationMath.ResolveDeltaTime(double.NaN,10.0,0.5),
                    Is.EqualTo(0.0).Within(Tolerance));
            }
        }

        [Test]
        public void TryResolveApproachRate()
        {
            {
                //目標秒数ちょうどで目標残り距離まで縮む係数になっている
                double anchor=1000.0;
                double targetResidual=1.0;
                double targetSeconds=10.0;
                bool ok=OmniNavigationMath.TryResolveApproachRate(
                    anchor,targetResidual,targetSeconds,out double rate);

                Assert.That(ok,Is.True);
                double remaining=anchor*System.Math.Exp(-rate*targetSeconds);
                Assert.That(remaining,Is.EqualTo(targetResidual).Within(1e-6));
            }

            {
                //開始距離が1000倍違っても、目標秒数はほぼ変わらない
                //（対数の性質上ln(anchor)の増え方が緩やかなため）
                bool okSmall=OmniNavigationMath.TryResolveApproachRate(
                    100.0,1.0,10.0,out double rateSmall);
                bool okLarge=OmniNavigationMath.TryResolveApproachRate(
                    100000.0,1.0,10.0,out double rateLarge);

                Assert.That(okSmall,Is.True);
                Assert.That(okLarge,Is.True);
                //係数自体は違うが、どちらも10秒でtargetResidualへ収束する
                double remainingSmall=100.0*System.Math.Exp(-rateSmall*10.0);
                double remainingLarge=100000.0*System.Math.Exp(-rateLarge*10.0);
                Assert.That(remainingSmall,Is.EqualTo(1.0).Within(1e-6));
                Assert.That(remainingLarge,Is.EqualTo(1.0).Within(1e-6));
            }

            {
                //既に目標残り距離以下まで寄っている場合は失敗し、呼び出し側のフォールバックへ委ねる
                bool ok=OmniNavigationMath.TryResolveApproachRate(
                    1.0,1.0,10.0,out double rate);

                Assert.That(ok,Is.False);
                Assert.That(rate,Is.EqualTo(0.0));
            }

            {
                //目標残り距離より近い
                bool ok=OmniNavigationMath.TryResolveApproachRate(
                    0.5,1.0,10.0,out double _);

                Assert.That(ok,Is.False);
            }

            {
                //非正・非有限の入力は失敗する
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(0.0,1.0,10.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(-100.0,1.0,10.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(100.0,0.0,10.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(100.0,1.0,0.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(
                        double.NaN,1.0,10.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveApproachRate(
                        double.PositiveInfinity,1.0,10.0,out double _),
                    Is.False);
            }
        }

        [Test]
        public void TryResolveRampedSpeed()
        {
            {
                //rampSeconds経過でちょうど目標速度へ到達する
                bool ok=OmniNavigationMath.TryResolveRampedSpeed(
                    1.0,100.0,2.0,2.0,out double rampedSpeed);

                Assert.That(ok,Is.True);
                Assert.That(rampedSpeed,Is.EqualTo(100.0).Within(1e-9));
            }

            {
                //目標が現在値より大きい（加速）・小さい（減速）のどちらも同じ式で扱える
                bool okUp=OmniNavigationMath.TryResolveRampedSpeed(
                    1.0,100.0,10.0,5.0,out double rampedUp);
                bool okDown=OmniNavigationMath.TryResolveRampedSpeed(
                    100.0,1.0,10.0,5.0,out double rampedDown);

                Assert.That(okUp,Is.True);
                Assert.That(okDown,Is.True);
                //半分の時間なので、対数中間（幾何平均）まで進む
                Assert.That(rampedUp,Is.EqualTo(10.0).Within(1e-6));
                Assert.That(rampedDown,Is.EqualTo(10.0).Within(1e-6));
            }

            {
                //現在値と目標値が同じ、または経過時間0では変化しない
                bool okSame=OmniNavigationMath.TryResolveRampedSpeed(
                    5.0,5.0,2.0,1.0,out double rampedSame);
                bool okNoTime=OmniNavigationMath.TryResolveRampedSpeed(
                    5.0,50.0,2.0,0.0,out double rampedNoTime);

                Assert.That(okSame,Is.True);
                Assert.That(rampedSame,Is.EqualTo(5.0).Within(1e-9));
                Assert.That(okNoTime,Is.True);
                Assert.That(rampedNoTime,Is.EqualTo(5.0).Within(1e-9));
            }

            {
                //経過時間がrampSecondsを超えても目標を通り過ぎず、目標値そのものを返す
                bool ok=OmniNavigationMath.TryResolveRampedSpeed(
                    1.0,10.0,2.0,100.0,out double rampedSpeed);

                Assert.That(ok,Is.True);
                Assert.That(rampedSpeed,Is.EqualTo(10.0).Within(1e-9));
            }

            {
                //非正・非有限の入力は失敗し、currentSpeedをそのまま返す
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        0.0,10.0,2.0,1.0,out double rampedZero),
                    Is.False);
                Assert.That(rampedZero,Is.EqualTo(0.0));

                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        -1.0,10.0,2.0,1.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        1.0,0.0,2.0,1.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        1.0,10.0,0.0,1.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        1.0,10.0,2.0,-1.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        double.NaN,10.0,2.0,1.0,out double _),
                    Is.False);
                Assert.That(
                    OmniNavigationMath.TryResolveRampedSpeed(
                        1.0,double.PositiveInfinity,2.0,1.0,out double _),
                    Is.False);
            }
        }
    }
}
