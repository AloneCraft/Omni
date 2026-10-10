using System.Reflection;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 検証の URP 資産の差し替えが ProjectSettings/QualitySettings.asset に残らないこと
    /// （差し替え中は保存から外し、戻すときに antiAliasing も戻す）を確かめます。
    /// </summary>
    public sealed class OmniPipelineOverrideSaveGuardTests
    {
        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private int m_BaselineCount;
        private RenderPipelineAsset m_PreviousPipeline;
        private int m_PreviousAntiAliasing;

        [SetUp]
        public void SetUp()
        {
            m_BaselineCount = OmniPipelineOverrideRegistry.ActiveCount;
            m_PreviousPipeline = QualitySettings.renderPipeline;
            m_PreviousAntiAliasing = QualitySettings.antiAliasing;
        }

        [TearDown]
        public void TearDown()
        {
            while (OmniVerificationPipelineScope.ActiveCount > 0)
            {
                OmniVerificationPipelineScope.Exit();
            }
            while (OmniPipelineOverrideRegistry.ActiveCount > m_BaselineCount)
            {
                OmniPipelineOverrideRegistry.Release();
            }
            QualitySettings.renderPipeline = m_PreviousPipeline;
            QualitySettings.antiAliasing = m_PreviousAntiAliasing;
        }

        [Test]
        public void Registry_NestedAcquireStaysActiveUntilTheLastRelease()
        {
            Assert.That(m_BaselineCount, Is.EqualTo(0), "他の差し替えが数えられたまま残っています。");
            {
                // 入れ子の差し替えは、最後の Release まで差し替え中のまま
                OmniPipelineOverrideRegistry.Acquire();
                OmniPipelineOverrideRegistry.Acquire();
                Assert.That(OmniPipelineOverrideRegistry.IsActive, Is.True);
                OmniPipelineOverrideRegistry.Release();
                Assert.That(OmniPipelineOverrideRegistry.IsActive, Is.True);
                OmniPipelineOverrideRegistry.Release();
                Assert.That(OmniPipelineOverrideRegistry.IsActive, Is.False);
            }
            {
                // 対応の無い Release で負にならず、次の Acquire をすぐ数える
                OmniPipelineOverrideRegistry.Release();
                Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(0));
                OmniPipelineOverrideRegistry.Acquire();
                Assert.That(OmniPipelineOverrideRegistry.IsActive, Is.True);
                OmniPipelineOverrideRegistry.Release();
            }
        }

        [Test]
        public void FilterSavePaths_ExcludesQualitySettingsOnlyWhileActive()
        {
            Assert.That(m_BaselineCount, Is.EqualTo(0), "他の差し替えが数えられたまま残っています。");
            string[] paths =
            {
                "Assets/A.mat",
                OmniPipelineOverrideSaveGuard.QualitySettingsPath,
                "ProjectSettings/GraphicsSettings.asset",
            };
            {
                // 差し替えていなければそのまま保存する
                Assert.That(OmniPipelineOverrideSaveGuard.FilterSavePaths(paths), Is.SameAs(paths));
            }
            {
                // 差し替え中は QualitySettings.asset だけを保存から外す
                OmniPipelineOverrideRegistry.Acquire();
                Assert.That(
                    OmniPipelineOverrideSaveGuard.FilterSavePaths(paths),
                    Is.EqualTo(new[] { "Assets/A.mat", "ProjectSettings/GraphicsSettings.asset" }));
                string[] others = { "Assets/A.mat", "ProjectSettings/GraphicsSettings.asset" };
                Assert.That(OmniPipelineOverrideSaveGuard.FilterSavePaths(others), Is.SameAs(others));
                OmniPipelineOverrideRegistry.Release();
            }
            {
                // 戻した後は QualitySettings.asset も保存する
                Assert.That(OmniPipelineOverrideSaveGuard.FilterSavePaths(paths), Is.SameAs(paths));
            }
        }

        [Test]
        public void LightingController_OverrideIsCountedOnceAndRestoresAntiAliasing()
        {
            RenderPipelineAsset required = LoadPipelineOtherThanCurrent();
            var owner = new GameObject("Lighting pipeline override");
            owner.SetActive(false);
            try
            {
                LightingVerificationController controller =
                    owner.AddComponent<LightingVerificationController>();
                typeof(LightingVerificationController)
                    .GetField("requiredPipelineAsset", InstanceNonPublic)
                    ?.SetValue(controller, required);

                {
                    // 有効化で差し替え、差し替え中として1回だけ数える
                    owner.SetActive(true);
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(required));
                    Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount + 1));
                    typeof(LightingVerificationController)
                        .GetMethod("OnEnable", InstanceNonPublic)
                        ?.Invoke(controller, null);
                    Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount + 1));
                }
                {
                    // URP が差し替えた資産の MSAA を書き写しても、無効化で元の値へ戻す
                    QualitySettings.antiAliasing = OtherAntiAliasing(m_PreviousAntiAliasing);
                    owner.SetActive(false);
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(m_PreviousPipeline));
                    Assert.That(QualitySettings.antiAliasing, Is.EqualTo(m_PreviousAntiAliasing));
                    Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount));
                }
                {
                    // 対応の無い無効化で他の差し替えの数を減らさない
                    OmniPipelineOverrideRegistry.Acquire();
                    typeof(LightingVerificationController)
                        .GetMethod("OnDisable", InstanceNonPublic)
                        ?.Invoke(controller, null);
                    Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount + 1));
                    OmniPipelineOverrideRegistry.Release();
                }
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PipelineScope_IsCountedWhileEnteredAndRestoresAntiAliasing()
        {
            RenderPipelineAsset pipeline = LoadPipelineOtherThanCurrent();
            {
                // 入れ子の Enter は最初の antiAliasing を控え、最後の Exit で戻す
                OmniVerificationPipelineScope.Enter(pipeline);
                QualitySettings.antiAliasing = OtherAntiAliasing(m_PreviousAntiAliasing);
                OmniVerificationPipelineScope.Enter(pipeline);
                Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount + 2));
                OmniVerificationPipelineScope.Exit();
                Assert.That(OmniPipelineOverrideRegistry.IsActive, Is.True);
                OmniVerificationPipelineScope.Exit();
                Assert.That(QualitySettings.renderPipeline, Is.SameAs(m_PreviousPipeline));
                Assert.That(QualitySettings.antiAliasing, Is.EqualTo(m_PreviousAntiAliasing));
                Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount));
            }
            {
                // 対応の無い Exit は数を減らさない
                OmniPipelineOverrideRegistry.Acquire();
                OmniVerificationPipelineScope.Exit();
                Assert.That(OmniPipelineOverrideRegistry.ActiveCount, Is.EqualTo(m_BaselineCount + 1));
                OmniPipelineOverrideRegistry.Release();
            }
        }

        private static RenderPipelineAsset LoadPipelineOtherThanCurrent()
        {
            foreach (string path in new[]
                     {
                         RenderingRegressionSceneBuilder.VerificationPipelinePath,
                         "Assets/Settings/PC/PC_High.asset",
                     })
            {
                RenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(path);
                if (asset != null && asset != QualitySettings.renderPipeline)
                {
                    return asset;
                }
            }

            Assert.Fail("有効な資産と異なる URP 資産を読み込めません。");
            return null;
        }

        private static int OtherAntiAliasing(int value)
        {
            return value == 2 ? 4 : 2;
        }
    }
}
