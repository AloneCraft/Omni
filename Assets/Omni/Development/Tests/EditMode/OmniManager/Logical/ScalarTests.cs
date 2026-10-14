using Omni.Editor.Manager.Tests;
using System;
using NUnit.Framework;
using Omni.Core;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalScalarの新設した厳密な平方根・2の冪シフト（TryDecomposeBasisの
    /// ビルディングブロック）の回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalScalarTests")]
    public sealed class ScalarTests
    {
        [Test]
        public void TrySqrt()
        {
            {
                //完全平方数は厳密に一致する
                Assert.That(Omni.Logical.Scalar.TryFromFloat(4f,out Omni.Logical.Scalar four),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySqrt(four,out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(2f,out Omni.Logical.Scalar two),Is.True);
                Assert.That(result,Is.EqualTo(two));
            }
            {
                //完全平方数(小数)も厳密に一致する
                Assert.That(Omni.Logical.Scalar.TryFromFloat(0.25f,out Omni.Logical.Scalar quarter),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySqrt(quarter,out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(0.5f,out Omni.Logical.Scalar half),Is.True);
                Assert.That(result,Is.EqualTo(half));
            }
            {
                //完全平方数でない値は、二乗すると量子数個以内で元の値へ戻る
                Assert.That(Omni.Logical.Scalar.TryFromFloat(2f,out Omni.Logical.Scalar two),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySqrt(two,out Omni.Logical.Scalar sqrtTwo),Is.True);
                Assert.That(Omni.Logical.Scalar.TryMultiply(sqrtTwo,sqrtTwo,out Omni.Logical.Scalar squared),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(squared,two,out Omni.Logical.Scalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,2);
            }
            {
                //ゼロは失敗する（sqrt(0)=0を有効値として扱いたい呼び出し元がIsZeroで先に判定する設計）
                Assert.That(Omni.Logical.Scalar.TrySqrt(Omni.Logical.Scalar.Zero,out Omni.Logical.Scalar result),Is.False);
                Assert.That(result,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //負の値は失敗する
                Assert.That(Omni.Logical.Scalar.TryFromFloat(-1f,out Omni.Logical.Scalar negativeOne),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySqrt(negativeOne,out Omni.Logical.Scalar result),Is.False);
            }
        }

        [Test]
        public void TryScaleByPowerOfTwo()
        {
            {
                //正のexponentは厳密な左シフト（丸めゼロ）
                Assert.That(Omni.Logical.Scalar.TryFromFloat(1.5f,out Omni.Logical.Scalar value),Is.True);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(value,3,out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(12f,out Omni.Logical.Scalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //負のexponentは厳密な右シフト（割り切れる場合は丸めゼロ）
                Assert.That(Omni.Logical.Scalar.TryFromFloat(12f,out Omni.Logical.Scalar value),Is.True);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(value,-3,out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(1.5f,out Omni.Logical.Scalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //exponent=0は値をそのまま返す
                Assert.That(Omni.Logical.Scalar.TryFromFloat(7.25f,out Omni.Logical.Scalar value),Is.True);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(value,0,out Omni.Logical.Scalar result),Is.True);
                Assert.That(result,Is.EqualTo(value));
            }
            {
                //負の値でも符号を保って厳密にシフトする
                Assert.That(Omni.Logical.Scalar.TryFromFloat(-1.5f,out Omni.Logical.Scalar value),Is.True);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(value,2,out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(-6f,out Omni.Logical.Scalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //ゼロは常にゼロ
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.Zero,100,out Omni.Logical.Scalar result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //表現範囲を超える正方向は失敗する
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.MaxValue,1,out Omni.Logical.Scalar result),Is.False);
            }
            {
                //分解能の半分以下へ縮小する負方向は、最近接偶数丸めでゼロになる
                Omni.Logical.Scalar oneQuantum=new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(oneQuantum,-10,out Omni.Logical.Scalar result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //MinValue（自己反転ビットパターン）を割ってから掛け戻す往復もビット単位で厳密
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.MinValue,-1,out Omni.Logical.Scalar halved),Is.True);
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(halved,1,out Omni.Logical.Scalar roundTrip),Is.True);
                Assert.That(roundTrip,Is.EqualTo(Omni.Logical.Scalar.MinValue));
            }
        }

        [Test]
        public void TryScaleByPowerOfTwo_RoundsToNearestEvenInsteadOfTruncating()
        {
            //負のexponentの端数は最近接偶数へ丸める。ちょうど半量子は偶数側、半量子を超えると1量子になる（ゼロへの切り捨てではない）
            AssertScaledQuanta(3,-1,2);    //1.5 -> 2
            AssertScaledQuanta(1,-1,0);    //0.5 -> 0（偶数）
            AssertScaledQuanta(5,-1,2);    //2.5 -> 2（偶数）
            AssertScaledQuanta(7,-1,4);    //3.5 -> 4（偶数）
            AssertScaledQuanta(3,-2,1);    //0.75 -> 1（ゼロへの切り捨てなら0）
            AssertScaledQuanta(1,-2,0);    //0.25 -> 0
            AssertScaledQuanta(-3,-1,-2);  //-1.5 -> -2
            AssertScaledQuanta(-1,-1,0);   //-0.5 -> 0（偶数）
            AssertScaledQuanta(-3,-2,-1);  //-0.75 -> -1
            //非常に大きな負のexponentは、int.MinValueでなければ成功してゼロになる
            AssertScaledQuanta(123456789,-1000,0);
            AssertScaledQuanta(-123456789,int.MinValue+1,0);
        }

        [Test]
        public void TryScaleByPowerOfTwo_FailsOnlyAtTheDocumentedPositiveEdges()
        {
            //-1量子 * 2^191 はちょうどMinValue（表現可能）だが、2^191を正のRawとして作れないため失敗する（XMLの失敗条件）
            Omni.Logical.Scalar minusOneQuantum=Quanta(-1);
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(minusOneQuantum,191,out Omni.Logical.Scalar atEdge),Is.False);
            Assert.That(atEdge,Is.EqualTo(Omni.Logical.Scalar.Zero));

            //1つ下の190は成功し、結果は -2^190 量子（= MinValueの半分）
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(minusOneQuantum,190,out Omni.Logical.Scalar belowEdge),Is.True);
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(belowEdge,1,out Omni.Logical.Scalar doubledBelowEdge),Is.True);
            Assert.That(doubledBelowEdge,Is.EqualTo(Omni.Logical.Scalar.MinValue));
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.MinValue,-1,out Omni.Logical.Scalar halvedMin),Is.True);
            Assert.That(belowEdge,Is.EqualTo(halvedMin));

            //-2量子 * 2^191 は表現範囲外なので失敗する
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Quanta(-2),191,out Omni.Logical.Scalar _),Is.False);
        }

        [Test]
        public void TryScaleByPowerOfTwo_IntMinValueExponentKeepsTheResultAndAssertsOnlyWhereAssertionsAreEnabled()
        {
            Omni.Logical.Scalar oneQuantum=Quanta(1);
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(oneQuantum,int.MinValue+1,out Omni.Logical.Scalar nearLimit),Is.True);
            Assert.That(nearLimit,Is.EqualTo(Omni.Logical.Scalar.Zero));

            //契約違反（exponent == int.MinValue）でも戻り値は検査の有無で変わらない。XMLのとおりvalueがゼロでなければ失敗してゼロ、ゼロなら成功する。
            //EditorとDevelopment Buildでは、そのうえでアサーションログで知らせる（valueがゼロでも知らせる）
#if UNITY_ASSERTIONS
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Assert,new global::System.Text.RegularExpressions.Regex("TryScaleByPowerOfTwo.*int\\.MinValue"));
#endif
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(oneQuantum,int.MinValue,out Omni.Logical.Scalar failed),Is.False);
            Assert.That(failed,Is.EqualTo(Omni.Logical.Scalar.Zero));
#if UNITY_ASSERTIONS
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Assert,new global::System.Text.RegularExpressions.Regex("TryScaleByPowerOfTwo.*int\\.MinValue"));
#endif
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.Zero,int.MinValue,out Omni.Logical.Scalar zero),Is.True);
            Assert.That(zero,Is.EqualTo(Omni.Logical.Scalar.Zero));
        }

        /// <summary>生の量子数（Raw）がquantaのScalarです。</summary>
        private static Omni.Logical.Scalar Quanta(long quanta)
        {
            ulong extension=quanta<0?ulong.MaxValue:0UL;
            return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(unchecked((ulong)quanta),extension,extension));
        }

        private static void AssertScaledQuanta(long quanta,int exponent,long expectedQuanta)
        {
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Quanta(quanta),exponent,out Omni.Logical.Scalar result),Is.True,
                $"quanta={quanta} exponent={exponent}");
            Assert.That(result,Is.EqualTo(Quanta(expectedQuanta)),$"quanta={quanta} exponent={exponent}");
        }

        [Test]
        public void TryLerpLog2()
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(100f,out Omni.Logical.Scalar from),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(10000f,out Omni.Logical.Scalar to),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(0.5f,out Omni.Logical.Scalar half),Is.True);

            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                from,to,Omni.Logical.Scalar.Zero,out Omni.Logical.Scalar atStart),Is.True);
            Assert.That(atStart.Raw,Is.EqualTo(from.Raw));
            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                from,to,Omni.Logical.Scalar.One,out Omni.Logical.Scalar atEnd),Is.True);
            Assert.That(atEnd.Raw,Is.EqualTo(to.Raw));

            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                from,to,half,out Omni.Logical.Scalar midpoint),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(
                1000f,out Omni.Logical.Scalar expectedMidpoint),Is.True);
            Assert.That(midpoint,Is.EqualTo(expectedMidpoint));

            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                to,from,half,out Omni.Logical.Scalar descendingMidpoint),Is.True);
            Assert.That(descendingMidpoint,Is.EqualTo(expectedMidpoint));

            Assert.That(Omni.Logical.Scalar.TryFromFloat(16f,out Omni.Logical.Scalar sixteen),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(256f,out Omni.Logical.Scalar twoHundredFiftySix),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(0.25f,out Omni.Logical.Scalar quarter),Is.True);
            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                sixteen,twoHundredFiftySix,quarter,out Omni.Logical.Scalar quarterPoint),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(32f,out Omni.Logical.Scalar expectedQuarter),Is.True);
            Assert.That(quarterPoint,Is.EqualTo(expectedQuarter));

            Assert.That(Omni.Logical.Scalar.TryLerpLog2(
                Omni.Logical.Scalar.Zero,from,half,out Omni.Logical.Scalar linearFallback),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(50f,out Omni.Logical.Scalar fifty),Is.True);
            Assert.That(linearFallback,Is.EqualTo(fifty));

            Assert.That(Omni.Logical.Scalar.TryFromFloat(1.25f,out Omni.Logical.Scalar outside),Is.True);
            Assert.That(Omni.Logical.Scalar.TryLerpLog2(from,to,outside,out _),Is.False);
        }

        [Test]
        public void FloatConversion()
        {
            float[] values={
                0f,1.5f,-2.25f,12345.125f};
            foreach(float value in values)
            {
                Assert.That(Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar logical),Is.True);
                Assert.That(logical.TryToFloat(out float roundTrip),Is.True);
                Assert.That(
                    System.BitConverter.SingleToInt32Bits(roundTrip),
                    Is.EqualTo(System.BitConverter.SingleToInt32Bits(value)));
            }

            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.Epsilon,out Omni.Logical.Scalar tiny),Is.True);
            Assert.That(tiny,Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.MaxValue,out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.MinValue,out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(-0f,out Omni.Logical.Scalar negativeZero),Is.True);
            Assert.That(negativeZero,Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.NaN,out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.PositiveInfinity,out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(float.NegativeInfinity,out _),Is.False);
        }

        [Test]
        public void InternalDoubleConversion_RoundTripsWithoutManagedAllocation()
        {
            double[] exactValues={1.0,1.5,-2.25,1.0e20};
            foreach(double value in exactValues)
            {
                Assert.That(Omni.Logical.Scalar.TryFromDouble(value,out Omni.Logical.Scalar logical),Is.True);
                Assert.That(logical.TryToDouble(out double roundTrip),Is.True);
                Assert.That(
                    BitConverter.DoubleToInt64Bits(roundTrip),
                    Is.EqualTo(BitConverter.DoubleToInt64Bits(value)));
            }

            // 最小量子（2^-96 ≈ 1.26e-29）の半分より小さい値は0へ丸まります。
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1.0e-30,out Omni.Logical.Scalar tiny),Is.True);
            Assert.That(tiny,Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(Omni.Logical.Scalar.TryFromDouble(global::System.Math.PI,out Omni.Logical.Scalar pi),Is.True);
            Assert.That(pi.TryToDouble(out double roundedPi),Is.True);
            Assert.That(global::System.Math.Abs(roundedPi-global::System.Math.PI),
                Is.LessThanOrEqualTo(1.0/8589934592.0));

            Assert.That(Omni.Logical.Scalar.TryFromDouble(double.NaN,out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(double.PositiveInfinity,out _),Is.False);

            Omni.Logical.Scalar.TryFromDouble(global::System.Math.PI,out Omni.Logical.Scalar warmup);
            warmup.TryToDouble(out _);
            long before=GC.GetAllocatedBytesForCurrentThread();
            bool succeeded=true;
            for(int index=0;index<64;index++)
            {
                succeeded&=Omni.Logical.Scalar.TryFromDouble(global::System.Math.PI+index,out Omni.Logical.Scalar converted);
                succeeded&=converted.TryToDouble(out _);
            }
            long after=GC.GetAllocatedBytesForCurrentThread();
            Assert.That(succeeded,Is.True);
            Assert.That(after-before,Is.EqualTo(0));
        }

        [Test]
        public void RawFloatEncoder_RoundsBinaryHalfwayToNearestEven()
        {
            int oneRawBit=Omni.Logical.Scalar.FractionalBits;

            // 1 + 2^-24 は1.0と次のfloatの中間で、下側の仮数が偶数です。
            Omni.Logical.Scalar lowerTie=FromRawPowerOfTwoSum(oneRawBit,oneRawBit-24);
            AssertFloatBits(lowerTie,0x3f800000);

            // 次とその次のfloatの中間では、上側の仮数が偶数になります。
            Omni.Logical.Scalar upperTie=FromRawPowerOfTwoSum(
                oneRawBit,oneRawBit-23,oneRawBit-24);
            AssertFloatBits(upperTie,0x3f800002);

            Assert.That(Omni.Logical.IntRaw.TryNegate(lowerTie.Raw,out Omni.Logical.IntRaw negativeTieRaw),Is.True);
            AssertFloatBits(new Omni.Logical.Scalar(negativeTieRaw),unchecked((int)0xbf800000u));

            // Logicalの最小量子（Q95.96の2^-96）はfloatでも厳密に表現できます。
            AssertFloatBits(FromRawPowerOfTwoSum(0),(127-Omni.Logical.Scalar.FractionalBits)<<23);
        }

        [Test]
        public void InvariantDecimalStringRoundTrip()
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1.5f,out Omni.Logical.Scalar oneAndHalf),Is.True);
            Assert.That(oneAndHalf.ToString(),Is.EqualTo("1.5"));
            Assert.That(Omni.Logical.Scalar.TryFromFloat(-2f,out Omni.Logical.Scalar negativeTwo),Is.True);
            Assert.That(negativeTwo.ToString(),Is.EqualTo("-2"));
            Assert.That(Omni.Logical.Scalar.Zero.ToString(),Is.EqualTo("0"));

            Omni.Logical.Scalar oneQuantum=new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);
            Assert.That(Omni.Logical.Scalar.TryParse(oneQuantum.ToString(),out Omni.Logical.Scalar quantumRoundTrip),Is.True);
            Assert.That(quantumRoundTrip,Is.EqualTo(oneQuantum));
            Assert.That(Omni.Logical.Scalar.TryParse(Omni.Logical.Scalar.MaxValue.ToString(),out Omni.Logical.Scalar maxRoundTrip),Is.True);
            Assert.That(maxRoundTrip,Is.EqualTo(Omni.Logical.Scalar.MaxValue));
            Assert.That(Omni.Logical.Scalar.TryParse(Omni.Logical.Scalar.MinValue.ToString(),out Omni.Logical.Scalar minRoundTrip),Is.True);
            Assert.That(minRoundTrip,Is.EqualTo(Omni.Logical.Scalar.MinValue));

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

            Assert.That(Omni.Logical.Scalar.TryParse("1,5",out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryParse("NaN",out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryParse("1e",out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryParse(".",out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryParse("1e1000",out _),Is.False);
            Assert.That(Omni.Logical.Scalar.TryParse("1e-1000",out Omni.Logical.Scalar tiny),Is.True);
            Assert.That(tiny,Is.EqualTo(Omni.Logical.Scalar.Zero));

            Omni.Logical.Scalar fieldValue=Omni.Logical.ScalarField.FromString("1.5e1");
            Assert.That(Omni.Logical.Scalar.TryFromFloat(15f,out Omni.Logical.Scalar fifteen),Is.True);
            Assert.That(fieldValue,Is.EqualTo(fifteen));
        }

        private static Omni.Logical.Scalar FromRawPowerOfTwoSum(params int[] rawBitPositions)
        {
            Omni.Logical.IntRaw raw=Omni.Logical.IntRaw.Zero;
            foreach(int rawBitPosition in rawBitPositions)
            {
                Assert.That(
                    Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(
                        rawBitPosition,out Omni.Logical.IntRaw term),
                    Is.True);
                Assert.That(Omni.Logical.IntRaw.TryAdd(raw,term,out Omni.Logical.IntRaw next),Is.True);
                raw=next;
            }

            return new Omni.Logical.Scalar(raw);
        }

        private static void AssertFloatBits(Omni.Logical.Scalar value,int expectedBits)
        {
            Assert.That(value.TryToFloat(out float actual),Is.True);
            Assert.That(System.BitConverter.SingleToInt32Bits(actual),Is.EqualTo(expectedBits));
        }

        private static void AssertParsedValue(string text,float expectedValue)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar parsed),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(expectedValue,out Omni.Logical.Scalar expected),Is.True);
            Assert.That(parsed,Is.EqualTo(expected));
        }

        private static void AssertMagnitudeLessThanPowerOfTwoQuanta(
            Omni.Logical.Scalar value,int exponent)
        {
            Omni.Logical.Scalar magnitude=value;
            if(value.IsNegative)
            {
                Assert.That(Omni.Logical.Scalar.TryNegate(value,out magnitude),Is.True);
            }

            Omni.Logical.Scalar oneQuantum=new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);
            Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                oneQuantum,exponent,out Omni.Logical.Scalar tolerance),Is.True);
            Assert.That(magnitude,Is.LessThan(tolerance));
        }
    }
}
