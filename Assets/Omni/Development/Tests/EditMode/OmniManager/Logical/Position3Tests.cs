using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalPosition3の新設したUnity境界の変換ヘルパーの回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalPosition3Tests")]
    public sealed class Position3Tests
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
                Assert.That(Omni.Logical.Position3.TryFromFloat3(
                    new float3(1.5f,-2.25f,3f),out Omni.Logical.Position3 result),Is.True);
                Assert.That(result,Is.EqualTo(Position(1.5f,-2.25f,3f)));
            }
            {
                //非有限値は失敗する
                Assert.That(Omni.Logical.Position3.TryFromFloat3(
                    new float3(float.PositiveInfinity,0f,0f),out Omni.Logical.Position3 _),Is.False);
            }
        }

        [Test]
        public void WarmCameraDifferencesDoNotAllocate()
        {
            var eye = Position(1, 2, 3);
            var point = Position(4, 5, 6);
            Assert.That(Omni.Logical.Position3.TryDifference(point, eye, out var warm), Is.True);
            Assert.That(warm.TryToFloat3(out _), Is.True);
            Assert.That(() => System.GC.KeepAlive(new byte[1024]),
                UnityEngine.TestTools.Constraints.Is.AllocatingGCMemory());
            bool valid = true;
            float3 result = default;
            Assert.That(() =>
            {
                for (int i = 0; i < 1024; i++)
                {
                    valid &= Omni.Logical.Position3.TryDifference(point, eye, out var relative)
                        && relative.TryToFloat3(out result);
                }
            }, new NUnit.Framework.Constraints.NotConstraint(UnityEngine.TestTools.Constraints.Is.AllocatingGCMemory()));
            Assert.That(valid, Is.True);
            Assert.That(result, Is.EqualTo(new float3(3, 3, 3)));
        }

        [Test]
        public new void ToString()
        {
            Assert.That(Position(1.5f,-2f,0f).ToString(),Is.EqualTo("(1.5, -2, 0)"));
        }

        private static Omni.Logical.Position3 Position(float x,float y,float z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(x,out Omni.Logical.Scalar sx),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(y,out Omni.Logical.Scalar sy),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(z,out Omni.Logical.Scalar sz),Is.True);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx,sy,sz));
        }
    }
}
