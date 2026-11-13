using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 投影比率契約の所有を移す前後で、戻り値とfarのビット表現を維持するcharacterizationです。
    /// 実Cameraの投影・カリングは既存のNearClipCullingTestsとRadialFarClipTestsで確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialProjectionContractTests
    {
        /// <summary>2^20の境界と直後のfloat値について、契約と旧入口の判定を固定します。</summary>
        [TestCase(0x49800000, true)]
        [TestCase(0x49800001, false)]
        public void IsWellConditioned_ThresholdAndNextFloatMatchLegacyEntry(
            int farBits, bool expected)
        {
            // 2^20の直後の表現可能値は2^20+0.125です。閾値やepsilonを実装から参照しません。
            float far = BitConverter.Int32BitsToSingle(farBits);
            Assert.That(RadialProjectionContract.IsWellConditioned(1f, far), Is.EqualTo(expected));
            Assert.That(
                RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(1f, far),
                Is.EqualTo(expected));
        }

        /// <summary>有限入力のfar保持・縮小と、極小nearで除算がoverflowする場合を検証します。</summary>
        [TestCaseSource(nameof(ValidConditionCases))]
        public void TryCondition_ValidInputPreservesExpectedFarBits(
            int nearBits, int initialFarBits, bool initiallySafe, int expectedFarBits)
        {
            float near = BitConverter.Int32BitsToSingle(nearBits);
            float far = BitConverter.Int32BitsToSingle(initialFarBits);

            Assert.That(RadialProjectionContract.IsWellConditioned(near, far), Is.EqualTo(initiallySafe));
            Assert.That(RadialProjectionContract.TryCondition(near, ref far), Is.True);
            Assert.That(BitConverter.SingleToInt32Bits(far), Is.EqualTo(expectedFarBits));
            Assert.That(RadialProjectionContract.IsWellConditioned(near, far), Is.True);
        }

        /// <summary>
        /// 遠い光のためだけの上限(2^22)では、通常の上限(2^20)を越える far を縮めずに残し、2^22 を越える分だけ縮める。
        /// 2^22 より大きい上限は受け付けない(m22 の退化に近づくため)。どの上限でも、far 面の係数 m22 は -1 に丸まらない。
        /// </summary>
        [Test]
        public void TryCondition_LightRatioAllowsFarterFarOnlyUpToTwoToThe22()
        {
            const float near = 0.03f;
            float far = near * 3.5e6f;
            Assert.That(RadialProjectionContract.IsWellConditioned(near, far), Is.False);
            Assert.That(RadialProjectionContract.TryCondition(near, ref far, RadialProjectionContract.MaxSafeLightFarNearRatio), Is.True);
            Assert.That(far, Is.EqualTo(near * 3.5e6f));

            far = near * 1.0e7f;
            Assert.That(RadialProjectionContract.TryCondition(near, ref far, RadialProjectionContract.MaxSafeLightFarNearRatio), Is.True);
            Assert.That(far, Is.EqualTo(near * RadialProjectionContract.MaxSafeLightFarNearRatio));
            float m22 = UnityEngine.Matrix4x4.Perspective(60f, 1f, near, far).m22;
            Assert.That(m22, Is.Not.EqualTo(-1f));

            float tooFar = near * 1.0e7f;
            Assert.That(RadialProjectionContract.TryCondition(near, ref tooFar, RadialProjectionContract.MaxSafeLightFarNearRatio * 2f), Is.False);
            Assert.That(tooFar, Is.EqualTo(near * 1.0e7f));
        }

        /// <summary>非正・非有限入力を拒否し、ref farの符号付きzeroやNaN payloadも変更しません。</summary>
        [Test]
        public void TryCondition_InvalidInputLeavesFarBitsUntouched()
        {
            int[] invalidBits =
            {
                0x00000000,                         // +0
                unchecked((int)0x80000000),          // -0
                unchecked((int)0xbf800000),          // -1
                0x7fc12345,                         // payloadを持つquiet NaN
                0x7f800000,                         // +Infinity
                unchecked((int)0xff800000),          // -Infinity
            };

            foreach (int bits in invalidBits)
            {
                float invalid = BitConverter.Int32BitsToSingle(bits);
                float far = 128f;
                int originalFarBits = BitConverter.SingleToInt32Bits(far);
                Assert.That(RadialProjectionContract.IsWellConditioned(invalid, far), Is.False);
                Assert.That(RadialProjectionContract.TryCondition(invalid, ref far), Is.False);
                Assert.That(
                    BitConverter.SingleToInt32Bits(far), Is.EqualTo(originalFarBits),
                    $"near bits={bits:X8}");

                far = invalid;
                Assert.That(RadialProjectionContract.IsWellConditioned(1f, far), Is.False);
                Assert.That(RadialProjectionContract.TryCondition(1f, ref far), Is.False);
                Assert.That(BitConverter.SingleToInt32Bits(far), Is.EqualTo(bits), $"far bits={bits:X8}");
            }
        }

        /// <summary>farがnear以下の場合は、正の有限値でも入力farをそのまま保持して失敗します。</summary>
        [TestCase(1f, 1f)]
        [TestCase(2f, 1f)]
        public void TryCondition_NonIncreasingClipRangeLeavesFarUntouched(float near, float far)
        {
            int originalFarBits = BitConverter.SingleToInt32Bits(far);
            Assert.That(RadialProjectionContract.IsWellConditioned(near, far), Is.False);
            Assert.That(RadialProjectionContract.TryCondition(near, ref far), Is.False);
            Assert.That(BitConverter.SingleToInt32Bits(far), Is.EqualTo(originalFarBits));
        }

        /// <summary>初期化後の純粋判定・far条件付けがmanaged allocationを追加しないことを確認します。</summary>
        [Test]
        public void ProjectionContract_AfterWarmupAllocatesZeroBytes()
        {
            const int iterations = 4096;
            _ = ExerciseContracts(128);
            _ = GC.GetAllocatedBytesForCurrentThread();

            long before = GC.GetAllocatedBytesForCurrentThread();
            int accepted = ExerciseContracts(iterations);
            long after = GC.GetAllocatedBytesForCurrentThread();

            // 各反復でTryConditionと処理後の判定が成功し、処理前の判定は半数だけ成功します。
            Assert.That(accepted, Is.EqualTo(iterations * 2 + iterations / 2));
            Assert.That(after - before, Is.Zero);
        }

        /// <summary>二進数で厳密に期待値が決まる代表入力だけを列挙します。</summary>
        private static IEnumerable<TestCaseData> ValidConditionCases()
        {
            yield return new TestCaseData(0x3f000000, 0x45800000, true, 0x45800000)
                .SetName("TryCondition_SafeFarRemainsBitIdentical");
            yield return new TestCaseData(0x3f800000, 0x49800000, true, 0x49800000)
                .SetName("TryCondition_ThresholdFarRemainsBitIdentical");
            yield return new TestCaseData(0x3f800000, 0x49800001, false, 0x49800000)
                .SetName("TryCondition_NextFloatAboveThresholdClampsFar");
            yield return new TestCaseData(0x3f800000, 0x7f7fffff, false, 0x49800000)
                .SetName("TryCondition_MaximumFarClampsWithoutChangingNear");
            // 最小subnormalのnear=2^-149。2^20倍したfar=2^-129はraw bits 0x00100000です。
            // 元のfar/nearはfloatでoverflowしますが、条件付け後の比は厳密に2^20です。
            yield return new TestCaseData(0x00000001, 0x7f7fffff, false, 0x00100000)
                .SetName("TryCondition_SubnormalNearAndDivisionOverflowProduceFiniteFar");
            // nearは最大有限floatの厳密な半分。比2は安全で、far+nearの演算には置き換えません。
            yield return new TestCaseData(0x7effffff, 0x7f7fffff, true, 0x7f7fffff)
                .SetName("TryCondition_MaximumFiniteSafeFarRemainsBitIdentical");
        }

        /// <summary>割当計測からNUnit、列挙、文字列生成を除き、成功数で処理結果を観測します。</summary>
        private static int ExerciseContracts(int iterations)
        {
            int accepted = 0;
            for (int index = 0; index < iterations; index++)
            {
                float far = (index & 1) == 0 ? 1024f : 2_097_152f;
                if (RadialProjectionContract.IsWellConditioned(1f, far))
                {
                    accepted++;
                }
                if (RadialProjectionContract.TryCondition(1f, ref far))
                {
                    accepted++;
                }
                if (RadialProjectionContract.IsWellConditioned(1f, far))
                {
                    accepted++;
                }
            }
            return accepted;
        }
    }
}
