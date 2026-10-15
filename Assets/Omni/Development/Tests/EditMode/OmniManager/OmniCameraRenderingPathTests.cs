using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Camera が URP Forward で描くか（Scene BRG の物体に追加ライトが当たらない経路か）の判定を、製品の PC_High で検証します。
    /// </summary>
    public sealed class OmniCameraRenderingPathTests
    {
        private RenderPipelineAsset m_Previous;
        private GameObject m_CameraObject;

        [SetUp]
        public void SetUp()
        {
            m_Previous = QualitySettings.renderPipeline;
            QualitySettings.renderPipeline =
                AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC/PC_High.asset");
            Assert.That(QualitySettings.renderPipeline, Is.Not.Null);
            m_CameraObject = new GameObject("OmniCameraRenderingPathTests", typeof(Camera));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_CameraObject);
            QualitySettings.renderPipeline = m_Previous;
        }

        [Test]
        public void UsesForwardPerObjectLights()
        {
            Camera camera = m_CameraObject.GetComponent<Camera>();
            {
                //Camera の追加データが無ければ既定の Renderer（PC_High_Renderer、Forward+）なので false
                Assert.That(OmniCameraRenderingPath.UsesForwardPerObjectLights(camera), Is.False);
            }
            var cameraData = m_CameraObject.AddComponent<UniversalAdditionalCameraData>();
            {
                //回帰用 Forward Renderer（番号 3）なら true
                cameraData.SetRenderer(3);
                Assert.That(OmniCameraRenderingPath.UsesForwardPerObjectLights(camera), Is.True);
            }
            {
                //回帰用 Forward+ Renderer（番号 4）なら false
                cameraData.SetRenderer(4);
                Assert.That(OmniCameraRenderingPath.UsesForwardPerObjectLights(camera), Is.False);
            }
            {
                //Camera が無ければ false
                Assert.That(OmniCameraRenderingPath.UsesForwardPerObjectLights(null), Is.False);
            }
        }

        [Test]
        public void ForwardCameraIncludesTheUnwarpedCullingVolume()
        {
            Camera camera = m_CameraObject.GetComponent<Camera>();
            var cameraData = m_CameraObject.AddComponent<UniversalAdditionalCameraData>();

            // Forward の物体ごとのライト一覧は Bounds で決まるので、Forward では物理の範囲も含める（RENDER-FWD-LIGHT-001）。
            cameraData.SetRenderer(3);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false, camera), Is.True);

            // Forward+ はクラスタで引くので、ソースの要求だけに従う。
            cameraData.SetRenderer(4);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false, camera), Is.False);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(true, camera), Is.True);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false, null), Is.False);
        }
    }
}
