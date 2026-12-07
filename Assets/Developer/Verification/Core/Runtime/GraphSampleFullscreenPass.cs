using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    /// <summary>
    /// 全画面の Shader Graph（Fullscreen）の材質を、指定の Camera の不透明物の後に、色と深度の両方へ全画面の三角形で描きます
    /// （Shader Graph の見本「全画面の深度」。Graph の Depth Write で書いた深度が、普通のメッシュと正しく前後することを見せる）。
    /// URP の Renderer の設定（Renderer Feature）を変えずに、この Scene の Camera にだけ効きます。
    /// RadialCamera が有効な Camera では <see cref="RadialMaterial"/>（利用者の環境で生成した Radial 版。Editor が設定し、保存しない）で描きます。
    /// Radial 版が無いときは描きません（深度バッファは写像後の深度なので、変換前の Graph が書く物理の深度を混ぜない）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class GraphSampleFullscreenPass : MonoBehaviour
    {
        [SerializeField] private Camera m_Camera;
        [SerializeField] private Material m_Material;
        [SerializeField] private bool m_ComparisonCamerasOnly;

        private FullscreenPass m_Pass;
        private Camera m_ComparisonStandard;
        private Camera m_ComparisonRadial;

        public Camera Camera { get => m_Camera; set => m_Camera = value; }
        public Material Material { get => m_Material; set => m_Material = value; }
        /// <summary>RadialCamera が有効な Camera で使う Radial 版の Material（保存しません）。</summary>
        public Material RadialMaterial { get; set; }
        public bool ComparisonCamerasOnly { get => m_ComparisonCamerasOnly; set => m_ComparisonCamerasOnly = value; }

        internal void BindComparison(Camera standard, Camera radial)
        {
            m_ComparisonStandard = standard;
            m_ComparisonRadial = radial;
        }

        private void OnEnable()
        {
            m_Pass ??= new FullscreenPass();
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (m_Material == null || camera == null) return;
            if (m_ComparisonCamerasOnly && camera != m_ComparisonStandard && camera != m_ComparisonRadial) return;
            // 指定の Camera（未設定なら全ての Game の Camera）と、Scene View で描きます。
            bool sceneView = camera.cameraType == CameraType.SceneView;
            if (!sceneView && (camera.cameraType != CameraType.Game || (m_Camera != null && camera != m_Camera))) return;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            ScriptableRenderer renderer = data != null ? data.scriptableRenderer : null;
            if (renderer == null) return;
            bool radial = camera.TryGetComponent(out RadialCamera radialCamera) && radialCamera.isActiveAndEnabled;
            Material material = radial ? RadialMaterial : m_Material;
            if (material == null) return;
            m_Pass.Material = material;
            renderer.EnqueuePass(m_Pass);
        }

        private sealed class FullscreenPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public Material Material;
                public int PassIndex;
            }

            public Material Material;

            public FullscreenPass()
            {
                // 不透明物の後（空の前）。空は深度が空いている画素だけに描くので、ここで書いた深度の所は上書きしません。
                this.renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (Material == null) return;
                // Fullscreen の Graph は「DrawProcedural」（頂点 ID から全画面の三角形を作る）と「Blit」の2つのパスを持ちます。
                int passIndex = Material.FindPass("DrawProcedural");
                if (passIndex < 0) passIndex = 0;
                var resources = frameData.Get<UniversalResourceData>();
                using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("Omni Graph Sample Fullscreen", out PassData data))
                {
                    data.Material = Material;
                    data.PassIndex = passIndex;
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    builder.AllowGlobalStateModification(false);
                    builder.SetRenderFunc((PassData pass, RasterGraphContext context) =>
                        context.cmd.DrawProcedural(Matrix4x4.identity, pass.Material, pass.PassIndex, MeshTopology.Triangles, 3, 1));
                }
            }
        }
    }
}
