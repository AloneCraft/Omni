using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    // CQF 0.5.91 recreates its private material with Shader.Find in the Editor. Its render
    // pass holds that same material. Bind after feature creation, before RenderGraph records it.
    internal sealed class OmniVolumetricFogResources : ScriptableRendererFeature
    {
        [SerializeField] internal ScriptableRendererFeature owner;
        [SerializeField] internal Shader original;
        [SerializeField] internal Shader physical;
        private FieldInfo materialField;

        public override void Create()
        {
            materialField = owner == null ? null : owner.GetType().GetField(
                "volumetricFogMaterial", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (owner == null || !owner.isActive || physical == null) return;
            var material = materialField?.GetValue(owner) as Material;
            if (material != null && material.shader == original) material.shader = physical;
        }

        protected override void Dispose(bool disposing)
        {
            var material = owner == null ? null : materialField?.GetValue(owner) as Material;
            if (material != null && original != null && material.shader == physical) material.shader = original;
            base.Dispose(disposing);
        }
    }
}
