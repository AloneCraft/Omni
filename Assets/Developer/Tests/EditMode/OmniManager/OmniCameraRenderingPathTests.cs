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
        public void UsesForwardPerObjectLightsBeforeThePipelineIsCreated()
        {
            // 割り当てた直後の Asset は、URP が Pipeline を作るまで Renderer 配列が1要素のまま。既定の Renderer が
            // 2番目だと URP の scriptableRenderer は配列の外を引く（Play 開始直後の BRG の Tick で起きた例外）。
            var forward = ScriptableObject.CreateInstance<UniversalRendererData>();
            var forwardPlus = ScriptableObject.CreateInstance<UniversalRendererData>();
            var pipeline = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            try
            {
                forward.renderingMode = RenderingMode.Forward;
                forwardPlus.renderingMode = RenderingMode.ForwardPlus;
                var serialized = new SerializedObject(pipeline);
                SerializedProperty list = serialized.FindProperty("m_RendererDataList");
                list.arraySize = 2;
                list.GetArrayElementAtIndex(0).objectReferenceValue = forwardPlus;
                list.GetArrayElementAtIndex(1).objectReferenceValue = forward;
                serialized.FindProperty("m_DefaultRendererIndex").intValue = 1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                QualitySettings.renderPipeline = pipeline;
                Assert.That(pipeline.renderers.Length, Is.LessThan(pipeline.rendererDataList.Length));

                Assert.That(OmniCameraRenderingPath.UsesForwardPerObjectLights(m_CameraObject.GetComponent<Camera>()), Is.True);
            }
            finally
            {
                QualitySettings.renderPipeline = m_Previous;
                Object.DestroyImmediate(pipeline);
                Object.DestroyImmediate(forward);
                Object.DestroyImmediate(forwardPlus);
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

            // Forward+の照明一覧はクラスタで引きますが、影付きライトのcasterは物理Boundsも必要です。
            bool hasShadowedLight=System.Array.Exists(
                Object.FindObjectsByType<Light>(),
                light=>light.enabled&&light.shadows!=LightShadows.None&&
                    (light.type==LightType.Directional||light.type==LightType.Point||light.type==LightType.Spot));
            RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
            cameraData.SetRenderer(4);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false, camera), Is.EqualTo(hasShadowedLight));
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(true, camera), Is.True);
            Assert.That(RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume(false, null), Is.EqualTo(hasShadowedLight));
        }
    }
}
