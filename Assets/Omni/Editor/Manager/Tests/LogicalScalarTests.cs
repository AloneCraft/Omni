using System;
using NUnit.Framework;
using Omni.Core;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalScalarの新設した厳密な平方根・2の冪シフト（TryDecomposeBasisの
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
                Assert.That(LogicalScalar.TryFromFloat(4f,out LogicalScalar four),Is.True);
                Assert.That(LogicalScalar.TrySqrt(four,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(2f,out LogicalScalar two),Is.True);
                Assert.That(result,Is.EqualTo(two));
            }
            {
                //完全平方数(小数)も厳密に一致する
                Assert.That(LogicalScalar.TryFromFloat(0.25f,out LogicalScalar quarter),Is.True);
                Assert.That(LogicalScalar.TrySqrt(quarter,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(0.5f,out LogicalScalar half),Is.True);
                Assert.That(result,Is.EqualTo(half));
            }
            {
                //完全平方数でない値は、二乗すると量子数個以内で元の値へ戻る
                Assert.That(LogicalScalar.TryFromFloat(2f,out LogicalScalar two),Is.True);
                Assert.That(LogicalScalar.TrySqrt(two,out LogicalScalar sqrtTwo),Is.True);
                Assert.That(LogicalScalar.TryMultiply(sqrtTwo,sqrtTwo,out LogicalScalar squared),Is.True);
                Assert.That(LogicalScalar.TrySubtract(squared,two,out LogicalScalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,2);
            }
            {
                //ゼロは失敗する（sqrt(0)=0を有効値として扱いたい呼び出し元がIsZeroで先に判定する設計）
                Assert.That(LogicalScalar.TrySqrt(LogicalScalar.Zero,out LogicalScalar result),Is.False);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //負の値は失敗する
                Assert.That(LogicalScalar.TryFromFloat(-1f,out LogicalScalar negativeOne),Is.True);
                Assert.That(LogicalScalar.TrySqrt(negativeOne,out LogicalScalar result),Is.False);
            }
        }

        [Test]
        public void TryScaleByPowerOfTwo()
        {
            {
                //正のexponentは厳密な左シフト（丸めゼロ）
                Assert.That(LogicalScalar.TryFromFloat(1.5f,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,3,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(12f,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //負のexponentは厳密な右シフト（割り切れる場合は丸めゼロ）
                Assert.That(LogicalScalar.TryFromFloat(12f,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,-3,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(1.5f,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //exponent=0は値をそのまま返す
                Assert.That(LogicalScalar.TryFromFloat(7.25f,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,0,out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(value));
            }
            {
                //負の値でも符号を保って厳密にシフトする
                Assert.That(LogicalScalar.TryFromFloat(-1.5f,out LogicalScalar value),Is.True);
                Assert.That(LogicalScalar.TryScaleByPowerOfTwo(value,2,out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(-6f,out LogicalScalar expected),Is.True);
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

        [Test]
        public void TryLerpLog2()
        {
            Assert.That(LogicalScalar.TryFromFloat(100f,out LogicalScalar from),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(10000f,out LogicalScalar to),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(0.5f,out LogicalScalar half),Is.True);

            Assert.That(LogicalScalar.TryLerpLog2(
                from,to,LogicalScalar.Zero,out LogicalScalar atStart),Is.True);
            Assert.That(atStart.Raw,Is.EqualTo(from.Raw));
            Assert.That(LogicalScalar.TryLerpLog2(
                from,to,LogicalScalar.One,out LogicalScalar atEnd),Is.True);
            Assert.That(atEnd.Raw,Is.EqualTo(to.Raw));

            Assert.That(LogicalScalar.TryLerpLog2(
                from,to,half,out LogicalScalar midpoint),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(
                1000f,out LogicalScalar expectedMidpoint),Is.True);
            Assert.That(midpoint,Is.EqualTo(expectedMidpoint));

            Assert.That(LogicalScalar.TryLerpLog2(
                to,from,half,out LogicalScalar descendingMidpoint),Is.True);
            Assert.That(descendingMidpoint,Is.EqualTo(expectedMidpoint));

            Assert.That(LogicalScalar.TryFromFloat(16f,out LogicalScalar sixteen),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(256f,out LogicalScalar twoHundredFiftySix),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(0.25f,out LogicalScalar quarter),Is.True);
            Assert.That(LogicalScalar.TryLerpLog2(
                sixteen,twoHundredFiftySix,quarter,out LogicalScalar quarterPoint),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(32f,out LogicalScalar expectedQuarter),Is.True);
            Assert.That(quarterPoint,Is.EqualTo(expectedQuarter));

            Assert.That(LogicalScalar.TryLerpLog2(
                LogicalScalar.Zero,from,half,out LogicalScalar linearFallback),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(50f,out LogicalScalar fifty),Is.True);
            Assert.That(linearFallback,Is.EqualTo(fifty));

            Assert.That(LogicalScalar.TryFromFloat(1.25f,out LogicalScalar outside),Is.True);
            Assert.That(LogicalScalar.TryLerpLog2(from,to,outside,out _),Is.False);
        }

        [Test]
        public void FloatConversion()
        {
            float[] values={
                0f,1.5f,-2.25f,float.Epsilon,-float.Epsilon,
                12345.125f,float.MaxValue,float.MinValue};
            foreach(float value in values)
            {
                Assert.That(LogicalScalar.TryFromFloat(value,out LogicalScalar logical),Is.True);
                Assert.That(logical.TryToFloat(out float roundTrip),Is.True);
                Assert.That(
                    System.BitConverter.SingleToInt32Bits(roundTrip),
                    Is.EqualTo(System.BitConverter.SingleToInt32Bits(value)));
            }

            Assert.That(LogicalScalar.TryFromFloat(-0f,out LogicalScalar negativeZero),Is.True);
            Assert.That(negativeZero,Is.EqualTo(LogicalScalar.Zero));
            Assert.That(LogicalScalar.TryFromFloat(float.NaN,out _),Is.False);
            Assert.That(LogicalScalar.TryFromFloat(float.PositiveInfinity,out _),Is.False);
            Assert.That(LogicalScalar.TryFromFloat(float.NegativeInfinity,out _),Is.False);
        }

        [Test]
        public void InternalDoubleConversion_RoundTripsWithoutManagedAllocation()
        {
            double[] values={1.0,1.5,-2.25,1.0e-20,1.0e20,Math.PI};
            foreach(double value in values)
            {
                Assert.That(LogicalScalar.TryFromDouble(value,out LogicalScalar logical),Is.True);
                Assert.That(logical.TryToDouble(out double roundTrip),Is.True);
                Assert.That(
                    BitConverter.DoubleToInt64Bits(roundTrip),
                    Is.EqualTo(BitConverter.DoubleToInt64Bits(value)));
            }

            Assert.That(LogicalScalar.TryFromDouble(double.NaN,out _),Is.False);
            Assert.That(LogicalScalar.TryFromDouble(double.PositiveInfinity,out _),Is.False);

            LogicalScalar.TryFromDouble(Math.PI,out LogicalScalar warmup);
            warmup.TryToDouble(out _);
            long before=GC.GetAllocatedBytesForCurrentThread();
            bool succeeded=true;
            for(int index=0;index<64;index++)
            {
                succeeded&=LogicalScalar.TryFromDouble(Math.PI+index,out LogicalScalar converted);
                succeeded&=converted.TryToDouble(out _);
            }
            long after=GC.GetAllocatedBytesForCurrentThread();
            Assert.That(succeeded,Is.True);
            Assert.That(after-before,Is.EqualTo(0));
        }

        [Test]
        public void RawFloatEncoder_RoundsBinaryHalfwayToNearestEven()
        {
            int oneRawBit=LogicalScalar.FractionalBits;

            // 1 + 2^-24 は1.0と次のfloatの中間で、下側の仮数が偶数です。
            LogicalScalar lowerTie=FromRawPowerOfTwoSum(oneRawBit,oneRawBit-24);
            AssertFloatBits(lowerTie,0x3f800000);

            // 次とその次のfloatの中間では、上側の仮数が偶数になります。
            LogicalScalar upperTie=FromRawPowerOfTwoSum(
                oneRawBit,oneRawBit-23,oneRawBit-24);
            AssertFloatBits(upperTie,0x3f800002);

            Assert.That(LogicalIntRaw.TryNegate(lowerTie.Raw,out LogicalIntRaw negativeTieRaw),Is.True);
            AssertFloatBits(new LogicalScalar(negativeTieRaw),unchecked((int)0xbf800000u));

            // 2^-150 は最小subnormalの半分なので、偶数のゼロへ丸められます。
            AssertFloatBits(FromRawPowerOfTwoSum(oneRawBit-150),0);
            AssertFloatBits(FromRawPowerOfTwoSum(oneRawBit-149),1);
        }

        [Test]
        public void InvariantDecimalStringRoundTrip()
        {
            Assert.That(LogicalScalar.TryFromFloat(1.5f,out LogicalScalar oneAndHalf),Is.True);
            Assert.That(oneAndHalf.ToString(),Is.EqualTo("1.5"));
            Assert.That(LogicalScalar.TryFromFloat(-2f,out LogicalScalar negativeTwo),Is.True);
            Assert.That(negativeTwo.ToString(),Is.EqualTo("-2"));
            Assert.That(LogicalScalar.Zero.ToString(),Is.EqualTo("0"));

            LogicalScalar oneQuantum=new LogicalScalar(LogicalIntRaw.One);
            Assert.That(LogicalScalar.TryParse(oneQuantum.ToString(),out LogicalScalar quantumRoundTrip),Is.True);
            Assert.That(quantumRoundTrip,Is.EqualTo(oneQuantum));
            Assert.That(LogicalScalar.TryParse(LogicalScalar.MaxValue.ToString(),out LogicalScalar maxRoundTrip),Is.True);
            Assert.That(maxRoundTrip,Is.EqualTo(LogicalScalar.MaxValue));
            Assert.That(LogicalScalar.TryParse(LogicalScalar.MinValue.ToString(),out LogicalScalar minRoundTrip),Is.True);
            Assert.That(minRoundTrip,Is.EqualTo(LogicalScalar.MinValue));

            System.Globalization.CultureInfo previousCulture=
                System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture=
                    System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                Assert.That(oneAndHalf.ToString(),Is.EqualTo("1.5"));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture=previousCulture;
            }
        }

        [Test]
        public void TryParseFixedAndScientificNotation()
        {
            AssertParsedValue("1.5",1.5f);
            AssertParsedValue(".5",0.5f);
            AssertParsedValue("1.",1f);
            AssertParsedValue("1.25e3",1250f);
            AssertParsedValue("2.5E-1",0.25f);
            AssertParsedValue("-4e+2",-400f);

            Assert.That(LogicalScalar.TryParse("1,5",out _),Is.False);
            Assert.That(LogicalScalar.TryParse("NaN",out _),Is.False);
            Assert.That(LogicalScalar.TryParse("1e",out _),Is.False);
            Assert.That(LogicalScalar.TryParse(".",out _),Is.False);
            Assert.That(LogicalScalar.TryParse("1e1000",out _),Is.False);
            Assert.That(LogicalScalar.TryParse("1e-1000",out LogicalScalar tiny),Is.True);
            Assert.That(tiny,Is.EqualTo(LogicalScalar.Zero));

            LogicalScalar fieldValue=LogicalScalarField.FromString("1.5e1");
            Assert.That(LogicalScalar.TryFromFloat(15f,out LogicalScalar fifteen),Is.True);
            Assert.That(fieldValue,Is.EqualTo(fifteen));
        }

        private static LogicalScalar FromRawPowerOfTwoSum(params int[] rawBitPositions)
        {
            LogicalIntRaw raw=LogicalIntRaw.Zero;
            foreach(int rawBitPosition in rawBitPositions)
            {
                Assert.That(
                    LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(
                        rawBitPosition,out LogicalIntRaw term),
                    Is.True);
                Assert.That(LogicalIntRaw.TryAdd(raw,term,out LogicalIntRaw next),Is.True);
                raw=next;
            }

            return new LogicalScalar(raw);
        }

        private static void AssertFloatBits(LogicalScalar value,int expectedBits)
        {
            Assert.That(value.TryToFloat(out float actual),Is.True);
            Assert.That(System.BitConverter.SingleToInt32Bits(actual),Is.EqualTo(expectedBits));
        }

        private static void AssertParsedValue(string text,float expectedValue)
        {
            Assert.That(LogicalScalar.TryParse(text,out LogicalScalar parsed),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(expectedValue,out LogicalScalar expected),Is.True);
            Assert.That(parsed,Is.EqualTo(expected));
        }

        private static void AssertMagnitudeLessThanPowerOfTwoQuanta(
            LogicalScalar value,int exponent)
        {
            LogicalScalar magnitude=value;
            if(value.IsNegative)
            {
                Assert.That(LogicalScalar.TryNegate(value,out magnitude),Is.True);
            }

            LogicalScalar oneQuantum=new LogicalScalar(LogicalIntRaw.One);
            Assert.That(LogicalScalar.TryScaleByPowerOfTwo(
                oneQuantum,exponent,out LogicalScalar tolerance),Is.True);
            Assert.That(magnitude,Is.LessThan(tolerance));
        }
    }
}
