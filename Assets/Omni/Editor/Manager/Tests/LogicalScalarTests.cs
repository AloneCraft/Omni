using NUnit.Framework;
using Omni.Core;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalScalarの新設した厳密な平方根・2の冪シフト（TryDecomposeBasisExactの
    /// ビルディングブロック）の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalScalarTests
    {
        [Test]
        public void TrySqrt()
        {
            {
                //完全平方数は厳密に一致する
                Assert.That(LogicalScalar.TryFromDouble(4.0,out LogicalScalar four),Is.True);
                Assert.That(LogicalScalar.TrySqrt(four,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(2.0,out LogicalScalar two),Is.True);
                Assert.That(result,Is.EqualTo(two));
            }
            {
                //完全平方数(小数)も厳密に一致する
                Assert.That(LogicalScalar.TryFromDouble(0.25,out LogicalScalar quarter),Is.True);
                Assert.That(LogicalScalar.TrySqrt(quarter,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(0.5,out LogicalScalar half),Is.True);
                Assert.That(result,Is.EqualTo(half));
            }
            {
                //完全平方数でない値は、二乗すると量子数個以内で元の値へ戻る
                Assert.That(LogicalScalar.TryFromDouble(2.0,out LogicalScalar two),Is.True);
                Assert.That(LogicalScalar.TrySqrt(two,out LogicalScalar sqrtTwo),Is.True);
                Assert.That(LogicalScalar.TryMultiply(sqrtTwo,sqrtTwo,out LogicalScalar squared),Is.True);
                Assert.That(LogicalScalar.TrySubtract(squared,two,out LogicalScalar diff),Is.True);
                LogicalScalar oneQuantum=new LogicalScalar(LogicalIntRaw.One);
                double tolerance=oneQuantum.ToDouble()*4.0;
                Assert.That(System.Math.Abs(diff.ToDouble()),Is.LessThan(tolerance));
            }
            {
                //ゼロは失敗する（sqrt(0)=0を有効値として扱いたい呼び出し元がIsZeroで先に判定する設計）
                Assert.That(LogicalScalar.TrySqrt(LogicalScalar.Zero,out LogicalScalar result),Is.False);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //負の値は失敗する
                Assert.That(LogicalScalar.TryFromDouble(-1.0,out LogicalScalar negativeOne),Is.True);
                Assert.That(LogicalScalar.TrySqrt(negativeOne,out LogicalScalar result),Is.False);
            }
        }

        [Test]
        public void TryScaleByPowerOfTwo()
        {
            {
                //正のexponentは厳密な左シフト（丸めゼロ）
                Assert.That(LogicalScalar.TryFromDouble(1.5,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,3,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(12.0,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //負のexponentは厳密な右シフト（割り切れる場合は丸めゼロ）
                Assert.That(LogicalScalar.TryFromDouble(12.0,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,-3,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(1.5,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //exponent=0は値をそのまま返す
                Assert.That(LogicalScalar.TryFromDouble(7.25,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,0,out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(value));
            }
            {
                //負の値でも符号を保って厳密にシフトする
                Assert.That(LogicalScalar.TryFromDouble(-1.5,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,2,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(-6.0,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //ゼロは常にゼロ
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.Zero,100,out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //表現範囲を超える正方向は失敗する
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.MaxValue,1,out LogicalScalar result),Is.False);
            }
            {
                //分解能未満へ縮小する負方向は、非正規化数と同じ方針でゼロへ丸められる
                LogicalScalar oneQuantum=new LogicalScalar(LogicalIntRaw.One);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(oneQuantum,-10,out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //MinValue（自己反転ビットパターン）を割ってから掛け戻す往復もビット単位で厳密
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.MinValue,-1,out LogicalScalar halved),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(halved,1,out LogicalScalar roundTrip),Is.True);
                Assert.That(roundTrip,Is.EqualTo(LogicalScalar.MinValue));
            }
        }
    }
}
