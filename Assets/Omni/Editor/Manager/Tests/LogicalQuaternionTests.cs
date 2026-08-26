using NUnit.Framework;
using Omni.Core;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalQuaternionの新設したUnity境界の変換ヘルパーの回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalQuaternionTests
    {
        [Test]
        public void Float4Conversion()
        {
            {
                //有限値は往復する
                Assert.That(LogicalQuaternion.TryFromFloat4(
                    0f,0f,0f,1f,out LogicalQuaternion result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalQuaternion.Identity));
                Assert.That(result.TryToFloat4(
                    out float x,out float y,out float z,out float w),Is.True);
                Assert.That(x,Is.EqualTo(0f));
                Assert.That(y,Is.EqualTo(0f));
                Assert.That(z,Is.EqualTo(0f));
                Assert.That(w,Is.EqualTo(1f));
            }
            {
                //非有限値は失敗する
                Assert.That(LogicalQuaternion.TryFromFloat4(
                    float.NaN,0f,0f,1f,out LogicalQuaternion _),Is.False);
            }
        }

        [Test]
        public void ToStringUsesCompleteDecimalComponents()
        {
            Assert.That(LogicalQuaternion.TryFromFloat4(
                0.5f,-0.25f,0f,1f,out LogicalQuaternion value),Is.True);
            Assert.That(value.ToString(),Is.EqualTo("(0.5, -0.25, 0, 1)"));
        }
    }
}
