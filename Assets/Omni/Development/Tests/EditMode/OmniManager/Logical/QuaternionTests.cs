using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalQuaternionの新設したUnity境界の変換ヘルパーの回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalQuaternionTests")]
    public sealed class QuaternionTests
    {
        [Test]
        public void Float4Conversion()
        {
            {
                //有限値は往復する
                Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                    0f,0f,0f,1f,out Omni.Logical.Quaternion result),Is.True);
                Assert.That(result,Is.EqualTo(Omni.Logical.Quaternion.Identity));
                Assert.That(result.TryToFloat4(
                    out float x,out float y,out float z,out float w),Is.True);
                Assert.That(x,Is.EqualTo(0f));
                Assert.That(y,Is.EqualTo(0f));
                Assert.That(z,Is.EqualTo(0f));
                Assert.That(w,Is.EqualTo(1f));
            }
            {
                //非有限値は失敗する
                Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                    float.NaN,0f,0f,1f,out Omni.Logical.Quaternion _),Is.False);
            }
        }

        [Test]
        public void ToStringUsesCompleteDecimalComponents()
        {
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                0.5f,-0.25f,0f,1f,out Omni.Logical.Quaternion value),Is.True);
            Assert.That(value.ToString(),Is.EqualTo("(0.5, -0.25, 0, 1)"));
        }
    }
}
