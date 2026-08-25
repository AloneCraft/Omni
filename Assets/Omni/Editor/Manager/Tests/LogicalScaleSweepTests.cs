using System;
using NUnit.Framework;
using Omni;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="LogicalScaleSweep"/> のテストです。
    /// <para>
    /// 固定したいのは、桁を等速で進む（＝ log2 空間で線形補間する）ことと、端点が
    /// 丸め誤差なく設定値そのものになることです。線形補間だと掃引時間のほぼ全部が
    /// 最大スケール付近に費やされ、ナノ側が一瞬で終わってしまいます。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class LogicalScaleSweepTests
    {
        [Test]
        public void NormalizeTime()
        {
            {
                //経過0は0になることのテスト。
                Assert.That(LogicalScaleSweep.NormalizeTime(0.0, 10.0, false, false), Is.EqualTo(0.0));
            }
            {
                //半分経過で0.5になることのテスト（loop/pingPongいずれもfalse）。
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(5.0, 10.0, false, false),
                    Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //終端到達でクランプされ、1を超えないことのテスト（loop/pingPongともにfalse）。
                Assert.That(LogicalScaleSweep.NormalizeTime(10.0, 10.0, false, false), Is.EqualTo(1.0));
                Assert.That(LogicalScaleSweep.NormalizeTime(25.0, 10.0, false, false), Is.EqualTo(1.0));
            }
            {
                //loop=trueは終端で先頭へ戻ることのテスト。
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(12.0, 10.0, true, false),
                    Is.EqualTo(0.2).Within(1e-9));
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(30.0, 10.0, true, false),
                    Is.EqualTo(0.0).Within(1e-9));
            }
            {
                //pingPong=trueは0→1→0…と三角波で往復することのテスト。
                //周期2×duration。前半は昇り、後半は下り。
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(5.0, 10.0, false, true),
                    Is.EqualTo(0.5).Within(1e-9), "前半（昇り）");
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(10.0, 10.0, false, true),
                    Is.EqualTo(1.0).Within(1e-9), "折り返し地点");
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(15.0, 10.0, false, true),
                    Is.EqualTo(0.5).Within(1e-9), "後半（下り）");
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(20.0, 10.0, false, true),
                    Is.EqualTo(0.0).Within(1e-9), "一周後の始点");
            }
            {
                //pingPongがloopより優先されることのテスト。
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(15.0, 10.0, true, true),
                    Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //不正入力（負の経過、0以下のduration、NaN、Infinity）は0を返すことのテスト。
                Assert.That(LogicalScaleSweep.NormalizeTime(-1.0, 10.0, false, false), Is.EqualTo(0.0));
                Assert.That(LogicalScaleSweep.NormalizeTime(5.0, 0.0, false, false), Is.EqualTo(0.0));
                Assert.That(LogicalScaleSweep.NormalizeTime(5.0, -10.0, false, false), Is.EqualTo(0.0));
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(double.NaN, 10.0, false, false), Is.EqualTo(0.0));
                Assert.That(
                    LogicalScaleSweep.NormalizeTime(5.0, double.PositiveInfinity, false, false),
                    Is.EqualTo(0.0));
            }
        }

        [Test]
        public void TryEvaluateLogarithmic()
        {
            {
                //端点がそれぞれstart・endちょうどになることのテスト（丸め誤差を許さない）。
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0e-9, 1.0e7, 0.0, out double atStart),
                    Is.True);
                Assert.That(atStart, Is.EqualTo(1.0e-9));

                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0e-9, 1.0e7, 1.0, out double atEnd),
                    Is.True);
                Assert.That(atEnd, Is.EqualTo(1.0e7));
            }
            {
                //中間点が幾何平均（log空間での中点）になることのテスト。
                //線形補間なら中間点は算術平均(5.0005)になるはずだが、対数補間では sqrt(1*100)=10。
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0, 100.0, 0.5, out double middle),
                    Is.True);
                Assert.That(middle, Is.EqualTo(10.0).Within(1e-9));
            }
            {
                //桁を等速で進むことのテスト。t=0.25刻みでlog2が等差数列になる
                //（＝各区間で「掛かる倍率」が一定）。
                const double start = 1.0e-9;
                const double end = 1.0e7;
                double[] samples = new double[5];
                for (int i = 0; i <= 4; i++)
                {
                    Assert.That(
                        LogicalScaleSweep.TryEvaluateLogarithmic(start, end, i / 4.0, out samples[i]),
                        Is.True);
                }

                double ratio01 = samples[1] / samples[0];
                double ratio12 = samples[2] / samples[1];
                double ratio23 = samples[3] / samples[2];
                double ratio34 = samples[4] / samples[3];
                Assert.That(ratio12, Is.EqualTo(ratio01).Within(ratio01 * 1e-6));
                Assert.That(ratio23, Is.EqualTo(ratio01).Within(ratio01 * 1e-6));
                Assert.That(ratio34, Is.EqualTo(ratio01).Within(ratio01 * 1e-6));
            }
            {
                //単調増加であることのテスト（end > start の場合、t の増加で値も増加する）。
                double previous = double.NegativeInfinity;
                for (int i = 0; i <= 20; i++)
                {
                    Assert.That(
                        LogicalScaleSweep.TryEvaluateLogarithmic(
                            1.0e-9, 1.0e7, i / 20.0, out double value),
                        Is.True);
                    Assert.That(value, Is.GreaterThan(previous), $"i={i}");
                    previous = value;
                }
            }
            {
                //start > end（逆方向の掃引）でも単調減少で成立することのテスト。
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0e7, 1.0e-9, 0.5, out double middle),
                    Is.True);
                Assert.That(middle, Is.EqualTo(Math.Sqrt(1.0e7 * 1.0e-9)).Within(1e-3));
            }
            {
                //実際の使用範囲（Scale.unityの既定値、2^-31 〜 2^26）でも成立することのテスト。
                double start = 1.0 / (1L << 31);
                double end = 1L << 26;
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(start, end, 0.0, out double atStart),
                    Is.True);
                Assert.That(atStart, Is.EqualTo(start));
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(start, end, 1.0, out double atEnd),
                    Is.True);
                Assert.That(atEnd, Is.EqualTo(end));
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(start, end, 0.5, out double mid),
                    Is.True);
                Assert.That(mid, Is.GreaterThan(start));
                Assert.That(mid, Is.LessThan(end));
            }
            {
                //範囲外のtはクランプされることのテスト。
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0, 100.0, -5.0, out double below),
                    Is.True);
                Assert.That(below, Is.EqualTo(1.0));
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0, 100.0, 5.0, out double above),
                    Is.True);
                Assert.That(above, Is.EqualTo(100.0));
            }
            {
                //不正入力（0、負、NaN、Infinity）は失敗することのテスト。
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(0.0, 100.0, 0.5, out _), Is.False);
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(-1.0, 100.0, 0.5, out _), Is.False);
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0, 0.0, 0.5, out _), Is.False);
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(1.0, 100.0, double.NaN, out _), Is.False);
                Assert.That(
                    LogicalScaleSweep.TryEvaluateLogarithmic(
                        double.PositiveInfinity, 100.0, 0.5, out _),
                    Is.False);
            }
        }
    }
}
