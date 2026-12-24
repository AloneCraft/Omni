using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    // URP Water System 3 の水面は、最初の描画で隠し材質を作る。水面がカメラの描画の始めに描く処理より
    // 後に動くよう、実行順を最後にする。材質はどの水面の物か見分けられないので、全部をまとめて差し替える。
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu(""), DefaultExecutionOrder(32000)]
    public sealed class RadialWaterSurfaceBinding : MonoBehaviour
    {
        const string OriginalShaderName = "Boat Attack/Water";
        static readonly List<RadialWaterSurfaceBinding> s_Installed = new();
        static OmniHiddenMaterialShaders s_Materials;

        [SerializeField] MonoBehaviour water;
        [SerializeField] Material surfaceMaterial;
        IDisposable cameraRegistration;

        public bool IsConfigured => water && surfaceMaterial && surfaceMaterial.shader;

        public void Configure(MonoBehaviour body, Material material)
        {
            if (water == body && surfaceMaterial == material && cameraRegistration != null) return;
            Release();
            water = body;
            surfaceMaterial = material;
            if (isActiveAndEnabled) Install();
        }

        void OnEnable() => Install();
        void OnDisable() => Release();

        void Install()
        {
            if (!IsConfigured || cameraRegistration != null) return;
            cameraRegistration = ExternalDrawPaths.Register(() => water && water.isActiveAndEnabled
                ? ExternalDrawRequirements.CameraPacket : ExternalDrawRequirements.None);
            if (s_Installed.Count == 0)
            {
                RenderPipelineManager.beginCameraRendering += ApplyShaders;
                RenderPipelineManager.endCameraRendering += ApplyShaders;
            }
            s_Installed.Add(this);
        }

        void Release()
        {
            cameraRegistration?.Dispose();
            cameraRegistration = null;
            if (!s_Installed.Remove(this) || s_Installed.Count > 0) return;
            RenderPipelineManager.beginCameraRendering -= ApplyShaders;
            RenderPipelineManager.endCameraRendering -= ApplyShaders;
            s_Materials?.Restore();
            s_Materials = null;
        }

        static void ApplyShaders(ScriptableRenderContext context, Camera camera)
        {
            int active = 0;
            Material surface = null;
            foreach (RadialWaterSurfaceBinding binding in s_Installed)
            {
                if (!binding.IsConfigured || !binding.water.isActiveAndEnabled) continue;
                surface = binding.surfaceMaterial;
                active++;
            }
            if (active == 0) return;

            Shader replacement = surface.shader;
            if (s_Materials == null || !s_Materials.UsesReplacement(replacement))
            {
                s_Materials?.Restore();
                s_Materials = new OmniHiddenMaterialShaders(Shader.Find(OriginalShaderName), replacement);
            }
            s_Materials.Apply(active);
        }
    }
}
