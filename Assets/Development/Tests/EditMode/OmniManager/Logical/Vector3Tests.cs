using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalVector3の新設した内積・外積（厳密なGram-Schmidt直交化のビルディングブロック）と、
    /// Unity境界の変換ヘルパー・長さ系演算の回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalVector3Tests")]
    public sealed class Vector3Tests
    {
        [Test]
        public void TryToFloat3()
        {
            Assert.That(Vector(1.5f,-2.25f,3f).TryToFloat3(out float3 result),Is.True);
            Assert.That(result,Is.EqualTo(new float3(1.5f,-2.25f,3f)));
        }

        [Test]
        public void TryFromFloat3()
        {
            {
                //有限値は往復する
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                    new float3(1.5f,-2.25f,3f),out Omni.Logical.Vector3 result),Is.True);
                Assert.That(result,Is.EqualTo(Vector(1.5f,-2.25f,3f)));
            }
            {
                //非有限値は失敗する
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                    new float3(float.NaN,0f,0f),out Omni.Logical.Vector3 _),Is.False);
            }
        }

        [Test]
        public void TryDot()
        {
            {
                //直交する単位ベクトル同士の内積はゼロ
                Assert.That(Omni.Logical.Vector3.TryDot(UnitX(),UnitY(),out Omni.Logical.Scalar result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //同じ単位ベクトル同士の内積は1
                Assert.That(Omni.Logical.Vector3.TryDot(UnitX(),UnitX(),out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(1f,out Omni.Logical.Scalar one),Is.True);
                Assert.That(result,Is.EqualTo(one));
            }
            {
                //成分ごとの積の和になっていることを確認する：(2,3,4)・(5,6,7)=2*5+3*6+4*7=56
                Assert.That(Omni.Logical.Vector3.TryDot(
                    Vector(2f,3f,4f),Vector(5f,6f,7f),out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(56f,out Omni.Logical.Scalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
        }

        [Test]
        public void TryCross()
        {
            {
                //X軸×Y軸=Z軸（符号を取り違えていないことの確認）
                Assert.That(Omni.Logical.Vector3.TryCross(UnitX(),UnitY(),out Omni.Logical.Vector3 result),Is.True);
                Assert.That(result,Is.EqualTo(UnitZ()));
            }
            {
                //Y軸×X軸=-Z軸（反交換律）
                Assert.That(Omni.Logical.Vector3.TryCross(UnitY(),UnitX(),out Omni.Logical.Vector3 result),Is.True);
                Assert.That(Omni.Logical.Vector3.TryNegate(UnitZ(),out Omni.Logical.Vector3 negatedZ),Is.True);
                Assert.That(result,Is.EqualTo(negatedZ));
            }
            {
                //自身との外積はゼロベクトル
                Assert.That(Omni.Logical.Vector3.TryCross(
                    Vector(2f,3f,4f),Vector(2f,3f,4f),out Omni.Logical.Vector3 result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Vector3.Zero));
            }
        }

        [Test]
        public void TrySqrLength()
        {
            //TryDot(value,value)と同じ値になる
            Assert.That(Omni.Logical.Vector3.TrySqrLength(Vector(2f,3f,4f),out Omni.Logical.Scalar result),Is.True);
            Assert.That(Omni.Logical.Vector3.TryDot(
                Vector(2f,3f,4f),Vector(2f,3f,4f),out Omni.Logical.Scalar expected),Is.True);
            Assert.That(result,Is.EqualTo(expected));
        }

        [Test]
        public void TryLength()
        {
            {
                //長さの2乗が4の冪（16）なので厳密に4へ戻る
                Assert.That(Omni.Logical.Vector3.TryLength(Vector(0f,0f,4f),out Omni.Logical.Scalar result),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(4f,out Omni.Logical.Scalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //ゼロベクトルの長さはゼロ（TrySqrtの0除外分岐をここで吸収する）
                Assert.That(Omni.Logical.Vector3.TryLength(Omni.Logical.Vector3.Zero,out Omni.Logical.Scalar result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Scalar.Zero));
            }
            {
                //完全平方数でない場合は、二乗すると量子数個以内で元の値へ戻る
                Assert.That(Omni.Logical.Vector3.TryLength(Vector(1f,1f,1f),out Omni.Logical.Scalar length),Is.True);
                Assert.That(Omni.Logical.Scalar.TryMultiply(length,length,out Omni.Logical.Scalar squared),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(3f,out Omni.Logical.Scalar three),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(squared,three,out Omni.Logical.Scalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,2);
            }
            {
                // 各成分の2乗はScalar範囲外でも、長さ自体が範囲内なら計算できる。
                Omni.Logical.Scalar huge = Parse("1e20");
                var value = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                Assert.That(Omni.Logical.Vector3.TryLength(value, out Omni.Logical.Scalar length), Is.True);
                Assert.That(length, Is.EqualTo(huge));
            }
        }

        [Test]
        public void TryNormalize()
        {
            {
                //軸に沿ったベクトルは厳密に単位ベクトルへ戻る
                Assert.That(Omni.Logical.Vector3.TryNormalize(Vector(0f,0f,4f),out Omni.Logical.Vector3 result),Is.True);
                Assert.That(result,Is.EqualTo(UnitZ()));
            }
            {
                //ゼロベクトルは失敗する
                Assert.That(Omni.Logical.Vector3.TryNormalize(Omni.Logical.Vector3.Zero,out Omni.Logical.Vector3 _),Is.False);
            }
            {
                //一般のベクトルは、正規化後の長さの2乗が1に量子数個以内で一致する
                Assert.That(Omni.Logical.Vector3.TryNormalize(Vector(2f,3f,4f),out Omni.Logical.Vector3 normalized),Is.True);
                Assert.That(Omni.Logical.Vector3.TrySqrLength(normalized,out Omni.Logical.Scalar sqrLength),Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(sqrLength,Omni.Logical.Scalar.One,out Omni.Logical.Scalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,4);
            }
            {
                // 巨大成分の逆数がLogicalの最小量子未満でも、縮小後の比率から正規化できる。
                Omni.Logical.Scalar huge = Parse("1e20");
                var value = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                Assert.That(Omni.Logical.Vector3.TryNormalize(value, out Omni.Logical.Vector3 normalized), Is.True);
                Assert.That(normalized, Is.EqualTo(UnitX()));
            }
        }

        [Test]
        public new void ToString()
        {
            Assert.That(Vector(1.5f,-2f,0f).ToString(),Is.EqualTo("(1.5, -2, 0)"));
        }

        private static Omni.Logical.Vector3 UnitX()=>Vector(1f,0f,0f);
        private static Omni.Logical.Vector3 UnitY()=>Vector(0f,1f,0f);
        private static Omni.Logical.Vector3 UnitZ()=>Vector(0f,0f,1f);

        private static Omni.Logical.Vector3 Vector(float x,float y,float z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(x,out Omni.Logical.Scalar sx),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(y,out Omni.Logical.Scalar sy),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(z,out Omni.Logical.Scalar sz),Is.True);
            return new Omni.Logical.Vector3(sx,sy,sz);
        }

        private static Omni.Logical.Scalar Parse(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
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
