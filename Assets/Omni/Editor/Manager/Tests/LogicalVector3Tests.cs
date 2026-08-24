using NUnit.Framework;
using Omni.Core;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalVector3の新設した内積・外積（厳密なGram-Schmidt直交化のビルディングブロック）の
    /// 回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalVector3Tests
    {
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
                Assert.That(LogicalScalar.TryFromDouble(1.0,out LogicalScalar one),Is.True);
                Assert.That(result,Is.EqualTo(one));
            }
            {
                //成分ごとの積の和になっていることを確認する：(2,3,4)・(5,6,7)=2*5+3*6+4*7=56
                Assert.That(LogicalVector3.TryDot(
                    Vector(2.0,3.0,4.0),Vector(5.0,6.0,7.0),out LogicalScalar result),Is.True);
                Assert.That(LogicalScalar.TryFromDouble(56.0,out LogicalScalar expected),Is.True);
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
                    Vector(2.0,3.0,4.0),Vector(2.0,3.0,4.0),out LogicalVector3 result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalVector3.Zero));
            }
        }

        private static LogicalVector3 UnitX()=>Vector(1.0,0.0,0.0);
        private static LogicalVector3 UnitY()=>Vector(0.0,1.0,0.0);
        private static LogicalVector3 UnitZ()=>Vector(0.0,0.0,1.0);

        private static LogicalVector3 Vector(double x,double y,double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z,out LogicalScalar sz),Is.True);
            return new LogicalVector3(sx,sy,sz);
        }
    }
}
