using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.Scalar.TryReciprocalSqrt"/>の反復の打ち切りが、固定回数の反復と
    /// 戻り値・rawのlimbまで一致することの回帰テストです（保存済みの姿勢と正規化の値を変えないため）。
    /// </summary>
    [TestFixture]
    public sealed class ScalarReciprocalSqrtTests
    {
        // Q95.96でIterationCount(200)が返す回数。製品側で回数を変えれば値が変わるので、
        // 参照側では式を写さず数で固定して、その変更もここで検出する。
        private const int FixedIterationCount = 150;

        private const int RandomCaseCount = 3000;

        private static readonly Omni.Logical.Scalar ReferenceHalf = FromDouble(0.5);
        private static readonly Omni.Logical.Scalar ReferenceOneAndHalf = FromDouble(1.5);
        private static readonly Omni.Logical.Scalar Quantum = new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);

        [Test]
        public void MatchesFixedIterationAtBoundaries()
        {
            var inputs = new List<Omni.Logical.Scalar>();

            //極小: 最小の正のrawとその近く
            for (ulong raw = 1UL; raw <= 8UL; raw++)
            {
                inputs.Add(new Omni.Logical.Scalar(new Omni.Logical.IntRaw(raw, 0UL, 0UL)));
            }

            //極大: 最大値とその近く
            inputs.Add(Omni.Logical.Scalar.MaxValue);
            inputs.Add(Subtract(Omni.Logical.Scalar.MaxValue,Quantum));
            inputs.Add(Subtract(Omni.Logical.Scalar.MaxValue,FromDouble(1.0)));

            //2の冪とその前後1ULP（初期近似の指数が切り替わる境界）
            for (int bit = 0; bit <= Omni.Logical.Precision.TotalBits - 2; bit++)
            {
                Assert.That(Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(bit,out Omni.Logical.IntRaw powerRaw),Is.True);
                Omni.Logical.Scalar power = new Omni.Logical.Scalar(powerRaw);
                inputs.Add(power);
                inputs.Add(Subtract(power,Quantum));
                if (Omni.Logical.Scalar.TryAdd(power,Quantum,out Omni.Logical.Scalar above))
                {
                    inputs.Add(above);
                }
            }

            //1付近（Quaternion正規化の主な入力）
            for (int ulps = -32; ulps <= 32; ulps++)
            {
                inputs.Add(AddQuanta(Omni.Logical.Scalar.One,ulps));
            }

            for (int shift = 1; shift <= Omni.Logical.Scalar.FractionalBits; shift++)
            {
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One,-shift,out Omni.Logical.Scalar delta),Is.True);
                inputs.Add(Add(Omni.Logical.Scalar.One,delta));
                inputs.Add(Subtract(Omni.Logical.Scalar.One,delta));
            }

            //0と負は失敗する経路（戻り値とoutの両方を比べる）
            inputs.Add(Omni.Logical.Scalar.Zero);
            inputs.Add(new Omni.Logical.Scalar(Omni.Logical.IntRaw.NegateWrapped(Omni.Logical.IntRaw.One)));
            inputs.Add(FromDouble(-1.0));
            inputs.Add(Omni.Logical.Scalar.MinValue);
            inputs.Add(Add(Omni.Logical.Scalar.MinValue,Quantum));

            AssertAllMatch(inputs,out int successCount,out int failureCount);
            //成功と失敗の両方の経路を通ったことを確かめる（片方だけの一致を合格にしない）
            Assert.That(successCount,Is.GreaterThan(0));
            Assert.That(failureCount,Is.GreaterThan(0));
        }

        [Test]
        public void MatchesFixedIterationAcrossRandomExponents()
        {
            var random = new Random(0x52535154);
            var inputs = new List<Omni.Logical.Scalar>(RandomCaseCount);
            byte[] bytes = new byte[Omni.Logical.Precision.LimbCount * 8];
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < RandomCaseCount; i++)
            {
                //最上位ビットの位置を一様に振り、それより下を乱数で埋める
                int highestBit = random.Next(0,Omni.Logical.Precision.TotalBits - 1);
                random.NextBytes(bytes);
                for (int limbIndex = 0; limbIndex < limbs.Length; limbIndex++)
                {
                    limbs[limbIndex] = BitConverter.ToUInt64(bytes,limbIndex * 8);
                    int lowBit = limbIndex * 64;
                    if (highestBit < lowBit)
                    {
                        limbs[limbIndex] = 0UL;
                    }
                    else if (highestBit < lowBit + 64)
                    {
                        int bitInLimb = highestBit - lowBit;
                        ulong below = bitInLimb == 0 ? 0UL : (ulong.MaxValue >> (64 - bitInLimb));
                        limbs[limbIndex] = (limbs[limbIndex] & below) | (1UL << bitInLimb);
                    }
                }

                inputs.Add(new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs)));
            }

            AssertAllMatch(inputs,out int successCount,out int _);
            Assert.That(successCount,Is.GreaterThan(0));
        }

        [Test]
        public void NormalizeMatchesFixedIteration()
        {
            var quaternions = new List<Omni.Logical.Quaternion>
            {
                Omni.Logical.Quaternion.Identity,
                FromFloat4(0.1f,0.7f,-0.2f,0.6f),
                FromFloat4(-0.3f,0.1f,0.9f,0.2f),
                FromFloat4(0.5f,0.5f,0.5f,0.5f),
                FromFloat4(1.5f,-1.5f,1.25f,0.75f),
                FromFloat4(1e-3f,-2e-3f,5e-4f,1e-3f),
                FromFloat4(0f,0f,0f,0f),
            };
            var random = new Random(0x4e4f524d);
            for (int i = 0; i < 32; i++)
            {
                quaternions.Add(FromFloat4(
                    (float)(random.NextDouble() * 2.0 - 1.0),
                    (float)(random.NextDouble() * 2.0 - 1.0),
                    (float)(random.NextDouble() * 2.0 - 1.0),
                    (float)(random.NextDouble() * 2.0 - 1.0)));
            }

            foreach (Omni.Logical.Quaternion value in quaternions)
            {
                bool expectedOk = TryReferenceNormalize(value,out Omni.Logical.Quaternion expected);
                bool actualOk = Omni.Logical.Quaternion.TryNormalize(value,out Omni.Logical.Quaternion actual);
                Assert.That(actualOk,Is.EqualTo(expectedOk),value.ToString());
                AssertSameRaw(actual.X.Raw,expected.X.Raw,value.ToString());
                AssertSameRaw(actual.Y.Raw,expected.Y.Raw,value.ToString());
                AssertSameRaw(actual.Z.Raw,expected.Z.Raw,value.ToString());
                AssertSameRaw(actual.W.Raw,expected.W.Raw,value.ToString());
            }
        }

        // 打ち切りを入れる前の製品実装（固定回数のNewton-Raphson反復）を、テストから見える演算だけで写したもの。
        private static bool TryReferenceReciprocalSqrt(in Omni.Logical.Scalar value,out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (value.IsZero || value.IsNegative || !Omni.Logical.Scalar.IsDivisionSupported)
            {
                return false;
            }

            int highestBit = Omni.Logical.BitUtility.HighestSetBitPosition(value.Raw);
            int k = Omni.Logical.BitUtility.FloorDivideByTwo(Omni.Logical.Scalar.FractionalBits - highestBit);
            if (!Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(k + Omni.Logical.Scalar.FractionalBits,out Omni.Logical.IntRaw y0Raw))
            {
                return false;
            }

            Omni.Logical.Scalar y = new Omni.Logical.Scalar(y0Raw);
            for (int i = 0; i < FixedIterationCount; i++)
            {
                if (!Omni.Logical.Scalar.TryMultiply(y,y,out Omni.Logical.Scalar ySquared) ||
                    !Omni.Logical.Scalar.TryMultiply(value,ySquared,out Omni.Logical.Scalar valueYSquared) ||
                    !Omni.Logical.Scalar.TryMultiply(ReferenceHalf,valueYSquared,out Omni.Logical.Scalar halfValueYSquared) ||
                    !Omni.Logical.Scalar.TrySubtract(ReferenceOneAndHalf,halfValueYSquared,out Omni.Logical.Scalar factor) ||
                    !Omni.Logical.Scalar.TryMultiply(y,factor,out Omni.Logical.Scalar nextY))
                {
                    return false;
                }

                y = nextY;
            }

            result = y;
            return true;
        }

        private static bool TryReferenceNormalize(in Omni.Logical.Quaternion value,out Omni.Logical.Quaternion result)
        {
            result = Omni.Logical.Quaternion.Identity;
            if (!Omni.Logical.RotationScalar.TrySumOfSquaresToScalar(value.X,value.Y,value.Z,value.W,out Omni.Logical.Scalar sumOfSquares) ||
                !TryReferenceReciprocalSqrt(sumOfSquares,out Omni.Logical.Scalar factor) ||
                !Omni.Logical.RotationScalar.TryMultiplyByScalar(value.X,factor,out Omni.Logical.RotationScalar x) ||
                !Omni.Logical.RotationScalar.TryMultiplyByScalar(value.Y,factor,out Omni.Logical.RotationScalar y) ||
                !Omni.Logical.RotationScalar.TryMultiplyByScalar(value.Z,factor,out Omni.Logical.RotationScalar z) ||
                !Omni.Logical.RotationScalar.TryMultiplyByScalar(value.W,factor,out Omni.Logical.RotationScalar w))
            {
                return false;
            }

            result = new Omni.Logical.Quaternion(x,y,z,w);
            return true;
        }

        private static void AssertAllMatch(List<Omni.Logical.Scalar> inputs,out int successCount,out int failureCount)
        {
            successCount = 0;
            failureCount = 0;
            int mismatchCount = 0;
            string firstMismatch = null;
            foreach (Omni.Logical.Scalar input in inputs)
            {
                bool expectedOk = TryReferenceReciprocalSqrt(input,out Omni.Logical.Scalar expected);
                bool actualOk = Omni.Logical.Scalar.TryReciprocalSqrt(input,out Omni.Logical.Scalar actual);
                if (actualOk != expectedOk || !SameRaw(actual.Raw,expected.Raw))
                {
                    mismatchCount++;
                    firstMismatch ??= "input=" + input + " expected=" + expectedOk + "/" + expected + " actual=" + actualOk + "/" + actual;
                }

                if (expectedOk)
                {
                    successCount++;
                }
                else
                {
                    failureCount++;
                }
            }

            Assert.That(mismatchCount,Is.EqualTo(0),firstMismatch);
        }

        private static bool SameRaw(in Omni.Logical.IntRaw left,in Omni.Logical.IntRaw right)
        {
            for (int limbIndex = 0; limbIndex < Omni.Logical.Precision.LimbCount; limbIndex++)
            {
                if (left.GetLimb(limbIndex) != right.GetLimb(limbIndex))
                {
                    return false;
                }
            }

            return true;
        }

        private static void AssertSameRaw(in Omni.Logical.IntRaw128 actual,in Omni.Logical.IntRaw128 expected,string message)
        {
            for (int limbIndex = 0; limbIndex < Omni.Logical.IntRaw128.LimbCount; limbIndex++)
            {
                Assert.That(actual.GetLimb(limbIndex),Is.EqualTo(expected.GetLimb(limbIndex)),message);
            }
        }

        private static Omni.Logical.Scalar FromDouble(double value)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static Omni.Logical.Quaternion FromFloat4(float x,float y,float z,float w)
        {
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(x,y,z,w,out Omni.Logical.Quaternion result),Is.True);
            return result;
        }

        private static Omni.Logical.Scalar Add(in Omni.Logical.Scalar left,in Omni.Logical.Scalar right)
        {
            Assert.That(Omni.Logical.Scalar.TryAdd(left,right,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static Omni.Logical.Scalar Subtract(in Omni.Logical.Scalar left,in Omni.Logical.Scalar right)
        {
            Assert.That(Omni.Logical.Scalar.TrySubtract(left,right,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static Omni.Logical.Scalar AddQuanta(in Omni.Logical.Scalar value,int quanta)
        {
            Omni.Logical.Scalar result = value;
            for (int i = 0; i < global::System.Math.Abs(quanta); i++)
            {
                result = quanta > 0 ? Add(result,Quantum) : Subtract(result,Quantum);
            }

            return result;
        }
    }
}
