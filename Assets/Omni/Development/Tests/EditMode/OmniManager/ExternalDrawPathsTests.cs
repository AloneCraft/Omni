using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 外部描画経路の公開入口<see cref="ExternalDrawPaths"/>が、内部のcamera packet要件へ
    /// 正しく写されることを検証します。BRG専用のcamera-relative instance dataを外部経路が
    /// 立てると、Omni自身のBRG sidecarが中心座標の意味を取り違えるため、その漏れを禁じます。
    /// </summary>
    public class ExternalDrawPathsTests
    {
        private Func<bool> m_PreviousCompatibilityProvider;

        [SetUp]
        public void SetUp()
        {
            m_PreviousCompatibilityProvider =
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider;
            RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = () => false;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                m_PreviousCompatibilityProvider;
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void Register_NullProvider_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ExternalDrawPaths.Register(null));
        }

        [Test]
        public void Register_MapsRequirementsWithoutCameraRelativeInstanceData()
        {
            ExternalDrawRequirements current = ExternalDrawRequirements.None;
            IDisposable registration = ExternalDrawPaths.Register(() => current);
            try
            {
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None));

                current = ExternalDrawRequirements.CameraPacket;
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket));

                // Scene Viewの実ジオメトリはCamera別packetを前提にするため、packetも有効にする。
                current = ExternalDrawRequirements.SceneViewContent;
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket |
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.SceneViewViewportContent));

                // 未定義のbitからBRG専用の要件を推論してはいけない。
                current = (ExternalDrawRequirements)0xff;
                Assert.That(
                    Requirements() &
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.CameraRelativeInstanceData,
                    Is.EqualTo(RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None),
                    "外部経路がBRG専用のcamera-relative instance dataを要求しています。");
            }
            finally
            {
                registration.Dispose();
            }
        }

        [Test]
        public void Register_DisposeIsIdempotentAndIndependent()
        {
            IDisposable packet = ExternalDrawPaths.Register(() => ExternalDrawRequirements.CameraPacket);
            IDisposable sceneView = ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);
            try
            {
                packet.Dispose();
                packet.Dispose();
                Assert.That(Requirements(), Is.EqualTo(
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.SceneViewViewportContent),
                    "一方の登録解除が別ownerの登録まで解除しています。");

                sceneView.Dispose();
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None));
            }
            finally
            {
                packet.Dispose();
                sceneView.Dispose();
            }
        }

        [Test]
        public void Register_ThrowingProviderIsRemoved()
        {
            int calls = 0;
            IDisposable registration = ExternalDrawPaths.Register(() =>
            {
                calls++;
                throw new InvalidOperationException("external draw provider failure");
            });
            try
            {
                LogAssert.Expect(LogType.Exception, new Regex("external draw provider failure"));
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None));
                Assert.That(Requirements(), Is.EqualTo(
                    RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None));
                Assert.That(calls, Is.EqualTo(1), "例外を出したproviderが登録に残っています。");
            }
            finally
            {
                registration.Dispose();
            }
        }

        [Test]
        public void Register_OnlySceneViewContentClearsNoTargetsVeto()
        {
            IDisposable packet = null;
            IDisposable sceneView = null;
            try
            {
                packet = ExternalDrawPaths.Register(() => ExternalDrawRequirements.CameraPacket);
                RadialGlobalRenderSystem.MarkDirty();
                Assert.That(RadialGlobalRenderSystem.TryGetViewportVeto(out string _), Is.True,
                    "Game Camera専用の外部drawだけでScene Viewを利用可能にしてはいけません。");

                sceneView = ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);
                RadialGlobalRenderSystem.MarkDirty();
                Assert.That(RadialGlobalRenderSystem.TryGetViewportVeto(out string reason), Is.False,
                    $"Scene Viewへ提出する外部対象が存在するのに拒否されました: {reason}");
            }
            finally
            {
                packet?.Dispose();
                sceneView?.Dispose();
            }
        }

        private static RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements Requirements()
        {
            return RadialGlobalRenderSystem.GetAdditionalSharedCameraPacketTargetRequirements();
        }
    }
}
