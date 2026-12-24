using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    // CQF 0.5.91 は Create のたびに隠し材質を作り直し、描画 Pass も同じ材質を持つ。
    // 描画器を作り直すと、この機能の Create も呼ばれるので、次の描画で探し直す。
    internal sealed class OmniVolumetricFogResources : ScriptableRendererFeature
    {
        [SerializeField] internal ScriptableRendererFeature owner;
        [SerializeField] internal Shader original;
        [SerializeField] internal Shader physical;
        private OmniHiddenMaterialShaders materials;

        public override void Create() => materials = new OmniHiddenMaterialShaders(original, physical);

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (owner != null && owner.isActive) materials.Apply(1);
        }

        protected override void Dispose(bool disposing)
        {
            materials?.Restore();
            base.Dispose(disposing);
        }
    }
}
