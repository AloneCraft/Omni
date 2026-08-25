using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalPosition3の新設したUnity境界の変換ヘルパーの回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalPosition3Tests
    {
        [Test]
        public void ToDouble3()
        {
            Assert.That(Position(1.5,-2.25,3.0).ToDouble3(),Is.EqualTo(new double3(1.5,-2.25,3.0)));
        }

        [Test]
        public void TryFromDouble3()
        {
            {
                //有限値は往復する
                Assert.That(LogicalPosition3.TryFromDouble3(
                    new double3(1.5,-2.25,3.0),out LogicalPosition3 result),Is.True);
                Assert.That(result,Is.EqualTo(Position(1.5,-2.25,3.0)));
            }
            {
                //非有限値は失敗する
                Assert.That(LogicalPosition3.TryFromDouble3(
                    new double3(double.PositiveInfinity,0.0,0.0),out LogicalPosition3 _),Is.False);
            }
        }

        [Test]
        public void ToExactString()
        {
            Assert.That(Position(1.5,-2.0,0.0).ToExactString(),Is.EqualTo("(1.5, -2, 0)"));
        }

        private static LogicalPosition3 Position(double x,double y,double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z,out LogicalScalar sz),Is.True);
            return new LogicalPosition3(new LogicalVector3(sx,sy,sz));
        }
    }
}
