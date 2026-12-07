using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 「Forward／Forward+ の照明の経路」の検証 Scene で、2台のCameraへそれぞれ Forward と Forward+ の Renderer を割り当てます。
    /// Play の間だけ働きます（有効な URP 資産は <see cref="OmniVerificationPipelineScope"/> が検証用へ切り替えます）。
    /// Edit Mode の撮影は <c>ForwardLightingPathsVerification</c> が同じ選択を行います。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ForwardLightingPathsController : MonoBehaviour
    {
        [SerializeField] private Camera forwardCamera;
        [SerializeField] private Camera forwardPlusCamera;

        public Camera ForwardCamera => forwardCamera;
        public Camera ForwardPlusCamera => forwardPlusCamera;

        public void Configure(Camera forward, Camera forwardPlus)
        {
            forwardCamera = forward;
            forwardPlusCamera = forwardPlus;
        }

        private void OnEnable()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (!TrySelectRenderers(out string reason))
            {
                Debug.LogWarning("[ForwardLightingPaths] " + reason, this);
            }
        }

        /// <summary>両方のCameraへ要求した Renderer を割り当てます。割り当てられなければ理由を返します。</summary>
        public bool TrySelectRenderers(out string reason)
        {
            reason = string.Empty;
            if (forwardCamera == null || forwardPlusCamera == null)
            {
                reason = "Forward / Forward+ cameras are not assigned.";
                return false;
            }

            if (!RenderingRegressionRendererModeSelector.TrySelect(
                    forwardCamera, RenderingRegressionRenderingMode.Forward, out string forwardReason))
            {
                reason = "Forward camera: " + forwardReason;
                return false;
            }

            if (!RenderingRegressionRendererModeSelector.TrySelect(
                    forwardPlusCamera, RenderingRegressionRenderingMode.ForwardPlus, out string forwardPlusReason))
            {
                reason = "Forward+ camera: " + forwardPlusReason;
                return false;
            }

            return true;
        }
    }
}
