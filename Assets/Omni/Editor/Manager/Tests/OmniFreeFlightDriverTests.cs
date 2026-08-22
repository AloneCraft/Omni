using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniFreeFlightDriver"/>の、<see cref="SceneView"/>非依存な純粋部分の回帰テストです。
    /// </summary>
    public sealed class OmniFreeFlightDriverTests
    {
        [Test]
        public void ComputeFlightTranslation()
        {
            {
                //入力ベクトルが零のとき移動量も零になることのテスト
                double3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.zero, Quaternion.identity, 10.0, 0.016);

                Assert.That(result, Is.EqualTo(double3.zero));
            }
            {
                //速度とdtに比例した移動量になることのテスト（回転なし、前方(+Z)入力）
                double3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, 10.0, 0.5);

                Assert.That(result.x, Is.EqualTo(0.0).Within(1e-9));
                Assert.That(result.y, Is.EqualTo(0.0).Within(1e-9));
                Assert.That(result.z, Is.EqualTo(5.0).Within(1e-9));
            }
            {
                //現在の向き(rotation)ぶんだけワールド方向が回ることのテスト
                double3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.Euler(0f, 90f, 0f), 10.0, 1.0);

                Assert.That(result.x, Is.EqualTo(10.0).Within(1e-6));
                Assert.That(result.z, Is.EqualTo(0.0).Within(1e-6));
            }
            {
                //斜め入力は正規化されるため、直進より速くならないことのテスト
                double3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    new Vector3(1f, 0f, 1f), Quaternion.identity, 10.0, 1.0);

                Assert.That(math.length(result), Is.EqualTo(10.0).Within(1e-6));
            }
            {
                //速度が非有限または0以下では移動量が零になることのテスト
                double3 resultNaN = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, double.NaN, 1.0);
                double3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, 0.0, 1.0);

                Assert.That(resultNaN, Is.EqualTo(double3.zero));
                Assert.That(resultZero, Is.EqualTo(double3.zero));
            }
            {
                //経過秒が非有限または0以下では移動量が零になることのテスト
                double3 resultNaN = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, 10.0, double.NaN);
                double3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, 10.0, 0.0);

                Assert.That(resultNaN, Is.EqualTo(double3.zero));
                Assert.That(resultZero, Is.EqualTo(double3.zero));
            }
        }
    }
}
