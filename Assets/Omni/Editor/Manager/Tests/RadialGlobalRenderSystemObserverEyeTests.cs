using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialGlobalRenderSystem"/>が基準カメラ(Observer)モードで描画カメラ自身の
    /// 「真の」目の位置を解決する経路（<c>TryResolveTrueEyeRenderPosition</c>）の回帰テストです。
    /// </summary>
    /// <remarks>
    /// 回帰対象のバグ: オブジェクトは基準カメラRの論理位置を中心にワープして配置される一方、
    /// Unity標準のworldToCameraMatrixは描画カメラ自身の物理Transformのままだったため、
    /// 物理ピボットがピン留めされた瞬間に食い違い、画面が実際にテレポートして見えていた。
    /// </remarks>
    [TestFixture]
    public sealed class RadialGlobalRenderSystemObserverEyeTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();
        }

        [Test]
        public void TryResolveTrueEyeRenderPosition()
        {
            RadialCamera driver = CreateDriver(new Vector3(100f, 200f, 300f), linearRadius: 10f);

            {
                //Rの近く(線形域)では、素の相対位置をそのまま足したものに近似するテスト
                GameObject eyeObject = CreateEye(new Vector3(105f, 200f, 300f));

                bool ok = RadialGlobalRenderSystem.TryResolveTrueEyeRenderPosition(
                    eyeObject.GetComponent<Camera>(), driver, in SceneViewLogicalRenderContext.None,
                    out Vector3 eyeRenderPosition);

                Assert.That(ok, Is.True);
                Assert.That(eyeRenderPosition.x, Is.EqualTo(105f).Within(0.1f));
                Assert.That(eyeRenderPosition.y, Is.EqualTo(200f).Within(0.1f));
                Assert.That(eyeRenderPosition.z, Is.EqualTo(300f).Within(0.1f));
            }
            {
                //Rから遥か遠く(対数圧縮域、1,000,000mを超える)でも、必ず有限な値を返す
                //テスト(実際のテレポートが起きなくなることの直接の回帰テスト)
                GameObject eyeObject = CreateEye(new Vector3(100f + 5_000_000f, 200f, 300f));

                bool ok = RadialGlobalRenderSystem.TryResolveTrueEyeRenderPosition(
                    eyeObject.GetComponent<Camera>(), driver, in SceneViewLogicalRenderContext.None,
                    out Vector3 eyeRenderPosition);

                Assert.That(ok, Is.True);
                Assert.That(float.IsFinite(eyeRenderPosition.x), Is.True);
                Assert.That(float.IsFinite(eyeRenderPosition.y), Is.True);
                Assert.That(float.IsFinite(eyeRenderPosition.z), Is.True);
                Assert.That(
                    Mathf.Abs(eyeRenderPosition.x - driver.transform.position.x), Is.LessThan(5_000_000f),
                    "対数圧縮域では、素の相対位置(500万m)よりずっと小さい値になるはず");
            }
            {
                //描画カメラ自身がRと同じ位置(Owner/自己中心相当)なら、相対位置0のまま
                //Rの位置がそのまま返るテスト
                GameObject eyeObject = CreateEye(driver.transform.position);

                bool ok = RadialGlobalRenderSystem.TryResolveTrueEyeRenderPosition(
                    eyeObject.GetComponent<Camera>(), driver, in SceneViewLogicalRenderContext.None,
                    out Vector3 eyeRenderPosition);

                Assert.That(ok, Is.True);
                Assert.That(eyeRenderPosition, Is.EqualTo(driver.transform.position));
            }
        }

        private RadialCamera CreateDriver(Vector3 position, float linearRadius)
        {
            var gameObject = new GameObject("Observer Eye Test Driver");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = position;

            gameObject.AddComponent<Camera>();
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = linearRadius;

            return driver;
        }

        private GameObject CreateEye(Vector3 position)
        {
            var gameObject = new GameObject("Observer Eye Test Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = position;
            gameObject.AddComponent<Camera>();
            return gameObject;
        }
    }
}
