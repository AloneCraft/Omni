using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalVector3の新設した内積・外積（厳密なGram-Schmidt直交化のビルディングブロック）と、
    /// Unity境界の変換ヘルパー・長さ系演算の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalVector3Tests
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
                Assert.That(LogicalVector3.TryFromFloat3(
                    new float3(1.5f,-2.25f,3f),out LogicalVector3 result),Is.True);
                Assert.That(result,Is.EqualTo(Vector(1.5f,-2.25f,3f)));
            }
            {
                //非有限値は失敗する
                Assert.That(LogicalVector3.TryFromFloat3(
                    new float3(float.NaN,0f,0f),out LogicalVector3 _),Is.False);
            }
        }

        [Test]
        public void TryDot()
        {
            {
                //直交する単位ベクトル同士の内積はゼロ
                Assert.That(LogicalVector3.TryDot(UnitX(),UnitY(),out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //同じ単位ベクトル同士の内積は1
                Assert.That(LogicalVector3.TryDot(UnitX(),UnitX(),out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(1f,out LogicalScalar one),Is.True);
                Assert.That(result,Is.EqualTo(one));
            }
            {
                //成分ごとの積の和になっていることを確認する：(2,3,4)・(5,6,7)=2*5+3*6+4*7=56
                Assert.That(LogicalVector3.TryDot(
                    Vector(2f,3f,4f),Vector(5f,6f,7f),out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(56f,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
        }

        [Test]
        public void TryCross()
        {
            {
                //X軸×Y軸=Z軸（符号を取り違えていないことの確認）
                Assert.That(LogicalVector3.TryCross(UnitX(),UnitY(),out LogicalVector3 result),Is.True);
                Assert.That(result,Is.EqualTo(UnitZ()));
            }
            {
                //Y軸×X軸=-Z軸（反交換律）
                Assert.That(LogicalVector3.TryCross(UnitY(),UnitX(),out LogicalVector3 result),Is.True);
                Assert.That(LogicalVector3.TryNegate(UnitZ(),out LogicalVector3 negatedZ),Is.True);
                Assert.That(result,Is.EqualTo(negatedZ));
            }
            {
                //自身との外積はゼロベクトル
                Assert.That(LogicalVector3.TryCross(
                    Vector(2f,3f,4f),Vector(2f,3f,4f),out LogicalVector3 result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalVector3.Zero));
            }
        }

        [Test]
        public void TrySqrLength()
        {
            //TryDot(value,value)と同じ値になる
            Assert.That(LogicalVector3.TrySqrLength(Vector(2f,3f,4f),out LogicalScalar result),Is.True);
            Assert.That(LogicalVector3.TryDot(
                Vector(2f,3f,4f),Vector(2f,3f,4f),out LogicalScalar expected),Is.True);
            Assert.That(result,Is.EqualTo(expected));
        }

        [Test]
        public void TryLength()
        {
            {
                //長さの2乗が4の冪（16）なので厳密に4へ戻る
                Assert.That(LogicalVector3.TryLength(Vector(0f,0f,4f),out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(4f,out LogicalScalar expected),Is.True);
                Assert.That(result,Is.EqualTo(expected));
            }
            {
                //ゼロベクトルの長さはゼロ（TrySqrtの0除外分岐をここで吸収する）
                Assert.That(LogicalVector3.TryLength(LogicalVector3.Zero,out LogicalScalar result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalScalar.Zero));
            }
            {
                //完全平方数でない場合は、二乗すると量子数個以内で元の値へ戻る
                Assert.That(LogicalVector3.TryLength(Vector(1f,1f,1f),out LogicalScalar length),Is.True);
                Assert.That(LogicalScalar.TryMultiply(length,length,out LogicalScalar squared),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(3f,out LogicalScalar three),Is.True);
                Assert.That(LogicalScalar.TrySubtract(squared,three,out LogicalScalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,2);
            }
        }

        [Test]
        public void TryNormalize()
        {
            {
                //軸に沿ったベクトルは厳密に単位ベクトルへ戻る
                Assert.That(LogicalVector3.TryNormalize(Vector(0f,0f,4f),out LogicalVector3 result),Is.True);
                Assert.That(result,Is.EqualTo(UnitZ()));
            }
            {
                //ゼロベクトルは失敗する
                Assert.That(LogicalVector3.TryNormalize(LogicalVector3.Zero,out LogicalVector3 _),Is.False);
            }
            {
                //一般のベクトルは、正規化後の長さの2乗が1に量子数個以内で一致する
                Assert.That(LogicalVector3.TryNormalize(Vector(2f,3f,4f),out LogicalVector3 normalized),Is.True);
                Assert.That(LogicalVector3.TrySqrLength(normalized,out LogicalScalar sqrLength),Is.True);
                Assert.That(LogicalScalar.TrySubtract(sqrLength,LogicalScalar.One,out LogicalScalar diff),Is.True);
                AssertMagnitudeLessThanPowerOfTwoQuanta(diff,4);
            }
        }

        [Test]
        public new void ToString()
        {
            Assert.That(Vector(1.5f,-2f,0f).ToString(),Is.EqualTo("(1.5, -2, 0)"));
        }

        private static LogicalVector3 UnitX()=>Vector(1f,0f,0f);
        private static LogicalVector3 UnitY()=>Vector(0f,1f,0f);
        private static LogicalVector3 UnitZ()=>Vector(0f,0f,1f);

        private static LogicalVector3 Vector(float x,float y,float z)
        {
            Assert.That(LogicalScalar.TryFromFloat(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(z,out LogicalScalar sz),Is.True);
            return new LogicalVector3(sx,sy,sz);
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
