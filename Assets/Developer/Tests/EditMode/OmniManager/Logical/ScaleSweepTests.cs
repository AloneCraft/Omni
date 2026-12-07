using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.ScaleSweep"/> のテストです。
    /// <para>
    /// このクラスが担うのは経過時間を <c>[0,1]</c> の位相へ畳むことだけです
    /// （<see cref="Omni.Logical.ScaleSweep"/> の doc 参照）。実際のスケール値の対数補間は
    /// <see cref="Omni.Logical.Scalar.TryLerpLog2"/> の責務であり、その正しさは
    /// <c>Omni.Core</c> 側のテストが担保します。
    /// </para>
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalScaleSweepTests")]
    public sealed class ScaleSweepTests
    {
        [Test]
        public void NormalizeTime()
        {
            {
                //経過0は0になることのテスト。
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(0.0, 10.0, false, false), Is.EqualTo(0.0));
            }
            {
                //半分経過で0.5になることのテスト（loop/pingPongいずれもfalse）。
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(5.0, 10.0, false, false),
                    Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //終端到達でクランプされ、1を超えないことのテスト（loop/pingPongともにfalse）。
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(10.0, 10.0, false, false), Is.EqualTo(1.0));
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(25.0, 10.0, false, false), Is.EqualTo(1.0));
            }
            {
                //loop=trueは終端で先頭へ戻ることのテスト。
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(12.0, 10.0, true, false),
                    Is.EqualTo(0.2).Within(1e-9));
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(30.0, 10.0, true, false),
                    Is.EqualTo(0.0).Within(1e-9));
            }
            {
                //pingPong=trueは0→1→0…と三角波で往復することのテスト。
                //周期2×duration。前半は昇り、後半は下り。
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(5.0, 10.0, false, true),
                    Is.EqualTo(0.5).Within(1e-9), "前半（昇り）");
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(10.0, 10.0, false, true),
                    Is.EqualTo(1.0).Within(1e-9), "折り返し地点");
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(15.0, 10.0, false, true),
                    Is.EqualTo(0.5).Within(1e-9), "後半（下り）");
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(20.0, 10.0, false, true),
                    Is.EqualTo(0.0).Within(1e-9), "一周後の始点");
            }
            {
                //pingPongがloopより優先されることのテスト。
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(15.0, 10.0, true, true),
                    Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //不正入力（負の経過、0以下のduration、NaN、Infinity）は0を返すことのテスト。
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(-1.0, 10.0, false, false), Is.EqualTo(0.0));
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(5.0, 0.0, false, false), Is.EqualTo(0.0));
                Assert.That(Omni.Logical.ScaleSweep.NormalizeTime(5.0, -10.0, false, false), Is.EqualTo(0.0));
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(double.NaN, 10.0, false, false), Is.EqualTo(0.0));
                Assert.That(
                    Omni.Logical.ScaleSweep.NormalizeTime(5.0, double.PositiveInfinity, false, false),
                    Is.EqualTo(0.0));
            }
        }
    }
}
