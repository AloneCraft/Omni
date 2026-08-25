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
        public void TryFromDouble4()
        {
            {
                //有限値は往復する
                Assert.That(LogicalQuaternion.TryFromDouble4(
                    0.0,0.0,0.0,1.0,out LogicalQuaternion result),Is.True);
                Assert.That(result,Is.EqualTo(LogicalQuaternion.Identity));
            }
            {
                //非有限値は失敗する
                Assert.That(LogicalQuaternion.TryFromDouble4(
                    double.NaN,0.0,0.0,1.0,out LogicalQuaternion _),Is.False);
            }
        }
    }
}
