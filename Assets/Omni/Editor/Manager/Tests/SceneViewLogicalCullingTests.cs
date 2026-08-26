using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialGlobalRenderSystem"/>の論理Scene Viewカリング（非公開の
    /// <c>UpdateLogicalSceneViewCulling</c>）の回帰テストです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 定数速度モード（Hit無し時の飛行）は速度の段数に上限が無いため、論理ピボットが
    /// floatの表現範囲（およそ3.4e38）を超えることがあり得ます。以前はこれを素通りしており、
    /// <c>Matrix4x4.Translate</c>が無限大を含む行列を作り、次の<c>camera.cullingMatrix</c>代入が
    /// 毎フレーム"Assertion failed on expression: 'IsMatrixValid(matrix)'"を吐き続けたうえ、
    /// 代入に失敗した古い（現在位置を含まない）カリング行列が居座って何も描画されなくなって
    /// いました（実機で確認済みの不具合。「速度は変わるが視点の位置は変わらない」）。
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class SceneViewLogicalCullingTests
    {
        private static readonly MethodInfo UpdateLogicalSceneViewCullingMethod =
            typeof(RadialGlobalRenderSystem).GetMethod(
                "UpdateLogicalSceneViewCulling", BindingFlags.NonPublic | BindingFlags.Static);

        private GameObject m_CameraObject;
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
        }

        [TearDown]
        public void TearDown()
        {
            if (m_CameraObject != null)
            {
                Object.DestroyImmediate(m_CameraObject);
            }

            OmniCullingDebug.ResetDefaults();
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void UpdateLogicalSceneViewCulling()
        {
            Assert.That(UpdateLogicalSceneViewCullingMethod, Is.Not.Null);

            m_CameraObject = new GameObject("UpdateLogicalSceneViewCulling Test Camera");
            Camera camera = m_CameraObject.AddComponent<Camera>();

            {
                //論理ピボットがfloatの表現範囲を超えていても、絶対値をfloatへ戻さず
                //camera-relativeな広域錐台を保つことのテスト。
                Assert.That(LogicalScalar.TryParse("1e40", out LogicalScalar hugeX), Is.True);
                var hugePosition = new LogicalPosition3(
                    new LogicalVector3(hugeX, LogicalScalar.Zero, LogicalScalar.Zero));
                var context = new SceneViewLogicalRenderContext(hugePosition, Vector3.zero, false);

                OmniCullingDebug.BeginFrame(100);
                object[] args = { camera, context };
                Assert.DoesNotThrow(() => UpdateLogicalSceneViewCullingMethod.Invoke(null, args));
                OmniCullingDebug.BeginFrame(101);

                Assert.That(
                    OmniCullingDebug.TryGetLastFrameCullingMatrix(
                        camera, out Matrix4x4 recorded, out string source),
                    Is.True);
                Assert.That(
                    source, Is.EqualTo("Logical Scene View wide frustum"),
                    "巨大な論理ピボットでもcamera-relativeな広域錐台を使うはずです。");
                Assert.That(
                    IsFinite(recorded), Is.True,
                    "巨大な論理ピボット用の広域錐台が非有限であってはいけません。");
            }
            {
                //通常範囲の論理ピボットでは、これまでどおり論理Scene View広域錐台を使うことのテスト
                //（fail-openガードが通常経路まで巻き込んでいないことの確認）。
                var normalPosition = new LogicalPosition3(
                    new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.Zero));
                var context = new SceneViewLogicalRenderContext(normalPosition, Vector3.zero, false);

                OmniCullingDebug.BeginFrame(102);
                object[] args = { camera, context };
                Assert.DoesNotThrow(() => UpdateLogicalSceneViewCullingMethod.Invoke(null, args));
                OmniCullingDebug.BeginFrame(103);

                Assert.That(
                    OmniCullingDebug.TryGetLastFrameCullingMatrix(
                        camera, out Matrix4x4 recorded, out string source),
                    Is.True);
                Assert.That(source, Is.EqualTo("Logical Scene View wide frustum"));
                Assert.That(IsFinite(recorded), Is.True);
            }
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(matrix[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
