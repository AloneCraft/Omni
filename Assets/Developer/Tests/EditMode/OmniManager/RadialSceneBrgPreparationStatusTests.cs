using System;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni ManagerのScene BRG表示が、成功・準備中・失敗・Legacyで不要を取り違えないことを検証します。
    /// </summary>
    public sealed class RadialSceneBrgPreparationStatusTests
    {
        [Test]
        public void Classify()
        {
            RadialSceneBrgPreparationReport succeeded = CreateReport(null);
            RadialSceneBrgPreparationReport failed = CreateReport(
                new RadialSceneBrgPreparationFailure(
                    RadialSceneBrgPreparationStage.ConvertBrgShader,
                    "Assets/Source.mat",
                    "Omni/Radial/Test",
                    "Assets/Radial.shader",
                    "struct was not found",
                    new[] { "Scene: Renderer" },
                    1));
            {
                //Legacy backendでは、直近の失敗があっても描画上は不要と分類するテスト
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.Legacy, false, failed),
                    Is.EqualTo(RadialSceneBrgReadiness.NotRequiredLegacy));
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.Legacy, true, null),
                    Is.EqualTo(RadialSceneBrgReadiness.NotRequiredLegacy));
            }
            {
                //BRGで予約中・実行中なら、前回の成功や失敗より準備中を優先するテスト
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.BatchRendererGroup, true, failed),
                    Is.EqualTo(RadialSceneBrgReadiness.Preparing));
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.BatchRendererGroup, true, succeeded),
                    Is.EqualTo(RadialSceneBrgReadiness.Preparing));
            }
            {
                //BRGで結果が無ければ未確認、成功なら準備完了、失敗なら失敗と分類するテスト
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.BatchRendererGroup, false, null),
                    Is.EqualTo(RadialSceneBrgReadiness.NotChecked));
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.BatchRendererGroup, false, succeeded),
                    Is.EqualTo(RadialSceneBrgReadiness.Ready));
                Assert.That(
                    RadialSceneBrgPreparationStatus.Classify(
                        RadialSceneBatchBackendMode.BatchRendererGroup, false, failed),
                    Is.EqualTo(RadialSceneBrgReadiness.Failed));
            }
            {
                //失敗内容の1行表現に段階・元Material・変換元Shader・影響数・理由が残るテスト
                string text = failed.Failure.ToString();
                StringAssert.Contains("stage=ConvertBrgShader", text);
                StringAssert.Contains("material=Assets/Source.mat", text);
                StringAssert.Contains("brgBase=Assets/Radial.shader", text);
                StringAssert.Contains("affectedRenderers=1", text);
                StringAssert.Contains("reason=struct was not found", text);
            }
        }

        private static RadialSceneBrgPreparationReport CreateReport(
            RadialSceneBrgPreparationFailure failure)
        {
            return new RadialSceneBrgPreparationReport(
                1,
                DateTime.UtcNow,
                RadialSceneBrgPreparationTrigger.Automatic,
                RadialSceneBrgPreparationScope.LoadedScenes,
                RadialSceneBatchBackendMode.BatchRendererGroup,
                new[] { "Assets/Scene.unity" },
                1,
                0,
                failure);
        }
    }
}
