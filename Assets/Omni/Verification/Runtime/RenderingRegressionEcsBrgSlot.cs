using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// ECS→Omni BRG 経路の置き場です。Scene には Entities に依存しないこの部品だけを保存し、
    /// 実際の driver は OmniVerification.Ecs が Play 開始時に追加します（Entities が無ければ追加しない）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionEcsBrgSlot : MonoBehaviour
    {
        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private Mesh mesh;
        [SerializeField] private Material material;
        [SerializeField] private Camera[] cameras = Array.Empty<Camera>();

        public RenderingRegressionRuntimeController Controller => controller;
        public Mesh Mesh => mesh;
        public Material Material => material;
        public Camera[] Cameras => cameras;

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            Mesh sourceMesh,
            Material sourceMaterial,
            Camera[] renderCameras)
        {
            controller = runtimeController;
            mesh = sourceMesh;
            material = sourceMaterial;
            cameras = renderCameras ?? Array.Empty<Camera>();
        }

        /// <summary>登録済みなら driver を追加します。未登録（Entities が無い）なら false を返します。</summary>
        public bool TryInstall()
        {
            Action<RenderingRegressionEcsBrgSlot> installer =
                RenderingRegressionExecutionBackends.EcsBrgInstaller;
            if (installer == null)
            {
                return false;
            }

            installer(this);
            return true;
        }

        private void OnEnable()
        {
            TryInstall();
        }
    }
}
