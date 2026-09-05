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
        public void TryToFloat3()
        {
            Assert.That(Position(1.5f,-2.25f,3f).TryToFloat3(out float3 result),Is.True);
            Assert.That(result,Is.EqualTo(new float3(1.5f,-2.25f,3f)));
        }

        [Test]
        public void TryFromFloat3()
        {
            {
                //有限値は往復する
                Assert.That(LogicalPosition3.TryFromFloat3(
                    new float3(1.5f,-2.25f,3f),out LogicalPosition3 result),Is.True);
                Assert.That(result,Is.EqualTo(Position(1.5f,-2.25f,3f)));
            }
            {
                //非有限値は失敗する
                Assert.That(LogicalPosition3.TryFromFloat3(
                    new float3(float.PositiveInfinity,0f,0f),out LogicalPosition3 _),Is.False);
            }
        }

        [Test]
        public new void ToString()
        {
            Assert.That(Position(1.5f,-2f,0f).ToString(),Is.EqualTo("(1.5, -2, 0)"));
        }

        private static LogicalPosition3 Position(float x,float y,float z)
        {
            Assert.That(LogicalScalar.TryFromFloat(x,out LogicalScalar sx),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(y,out LogicalScalar sy),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(z,out LogicalScalar sz),Is.True);
            return new LogicalPosition3(new LogicalVector3(sx,sy,sz));
        }
    }
}
