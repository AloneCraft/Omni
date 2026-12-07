using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalAffineMathの厳密なTRS↔基底変換（TryDecomposeBasis）の回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalAffineMathTests")]
    public sealed class AffineMathTests
    {
        [Test]
        public void TryDecomposeBasis()
        {
            {
                //恒等基底は恒等回転・スケール1へビット単位で戻る
                Assert.That(Omni.Logical.AffineMath.TryCreateBasis(
                    Omni.Logical.Quaternion.Identity,Omni.Logical.Vector3.One,out Omni.Logical.Matrix3x3 basis),Is.True);
                Assert.That(Omni.Logical.AffineMath.TryDecomposeBasis(
                    basis,Omni.Logical.Quaternion.Identity,out Omni.Logical.Quaternion rotation,out Omni.Logical.Vector3 scale),
                    Is.True);
                Assert.That(rotation,Is.EqualTo(Omni.Logical.Quaternion.Identity));
                Assert.That(scale,Is.EqualTo(Omni.Logical.Vector3.One));
            }
            {
                // 180度回転(Z軸)＋非一様Scaleは、基底の全成分が0/±2^kで構成されるため
                // 丸めの余地なく往復がビット単位で一致する。sin45等の無理数を含む一般の
                // 回転角では、独立に丸められた基底列同士の直交性がビット単位までは
                // 保証されないため、ここでは厳密な往復を証明できる角度を選んでいる。
                // Scaleの各成分も2,4,8にしているのは、平方(4,16,64)のrsqrtが
                // 0.5,0.25,0.125という2の冪でちょうど厳密に表現できるため
                // （例えば3の平方9のrsqrt=1/3は2進有限小数で表現できず、TrySqrt(9)は
                // 3.0への丸め込みまでは保証するが常にビット単位一致するとは限らない）。
                Omni.Logical.RotationScalar zero=Omni.Logical.RotationScalar.Zero;
                Omni.Logical.RotationScalar one=Omni.Logical.RotationScalar.One;
                Omni.Logical.Quaternion rotationIn=new Omni.Logical.Quaternion(zero,zero,one,zero);
                Omni.Logical.Vector3 scaleIn=new Omni.Logical.Vector3(MakeScalar("2"),MakeScalar("4"),MakeScalar("8"));

                Assert.That(Omni.Logical.AffineMath.TryCreateBasis(rotationIn,scaleIn,out Omni.Logical.Matrix3x3 basis),Is.True);
                Assert.That(Omni.Logical.AffineMath.TryDecomposeBasis(
                    basis,Omni.Logical.Quaternion.Identity,out Omni.Logical.Quaternion rotationOut,out Omni.Logical.Vector3 scaleOut),
                    Is.True);

                Assert.That(rotationOut,Is.EqualTo(rotationIn));
                Assert.That(scaleOut,Is.EqualTo(scaleIn));
            }
            {
                //非一様かつ負を含むScale（鏡映）でも、Gram-Schmidtの外積が自然に符号を復元する
                //（値の選定理由は前ケースと同じ：平方が2の冪になる値でrsqrtの厳密性を保証する）
                Omni.Logical.Vector3 scaleIn=new Omni.Logical.Vector3(
                    MakeScalar("2"),MakeScalar("4"),NegateScalar(MakeScalar("8")));

                Assert.That(Omni.Logical.AffineMath.TryCreateBasis(
                    Omni.Logical.Quaternion.Identity,scaleIn,out Omni.Logical.Matrix3x3 basis),Is.True);
                Assert.That(Omni.Logical.AffineMath.TryDecomposeBasis(
                    basis,Omni.Logical.Quaternion.Identity,out Omni.Logical.Quaternion rotationOut,out Omni.Logical.Vector3 scaleOut),
                    Is.True);

                Assert.That(rotationOut,Is.EqualTo(Omni.Logical.Quaternion.Identity));
                Assert.That(scaleOut,Is.EqualTo(scaleIn));
            }
            {
                //特異基底（Z列がゼロベクトル）ではfallbackRotationのままscaleだけ求まる
                //（平方が2の冪になる値を使う理由は前ケースと同じ）
                Assert.That(Omni.Logical.AffineMath.TryCreateBasis(
                    Omni.Logical.Quaternion.Identity,
                    new Omni.Logical.Vector3(MakeScalar("2"),MakeScalar("4"),Omni.Logical.Scalar.Zero),
                    out Omni.Logical.Matrix3x3 basis),Is.True);
                Omni.Logical.Quaternion fallback=Omni.Logical.Quaternion.Identity;

                Assert.That(Omni.Logical.AffineMath.TryDecomposeBasis(
                    basis,fallback,out Omni.Logical.Quaternion rotation,out Omni.Logical.Vector3 scale),Is.True);

                Assert.That(rotation,Is.EqualTo(fallback));
                Assert.That(scale.X,Is.EqualTo(MakeScalar("2")));
                Assert.That(scale.Y,Is.EqualTo(MakeScalar("4")));
                Assert.That(scale.Z,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //完全に平行な列（Shearで基底が退化）は一意な回転を復元できず失敗する
                Assert.That(Omni.Logical.AffineMath.TryCreateBasis(
                    Omni.Logical.Quaternion.Identity,Omni.Logical.Vector3.One,out Omni.Logical.Matrix3x3 identityBasis),Is.True);
                var shearedBasis=new Omni.Logical.Matrix3x3(
                    identityBasis.M00,identityBasis.M00,identityBasis.M02,
                    identityBasis.M10,identityBasis.M10,identityBasis.M12,
                    identityBasis.M20,identityBasis.M20,identityBasis.M22);

                Assert.That(Omni.Logical.AffineMath.TryDecomposeBasis(
                    shearedBasis,Omni.Logical.Quaternion.Identity,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 _),
                    Is.False);
            }
        }

        private static Omni.Logical.Scalar MakeScalar(string value)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static Omni.Logical.Scalar NegateScalar(in Omni.Logical.Scalar value)
        {
            Assert.That(Omni.Logical.Scalar.TryNegate(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }
    }
}
