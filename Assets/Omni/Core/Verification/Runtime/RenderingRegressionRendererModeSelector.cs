using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    /// <summary>要求したForward／Forward+のRendererDataをCameraへ実際に割り当てます。</summary>
    public static class RenderingRegressionRendererModeSelector
    {
        private const string ForwardRendererName = "RenderingRegression_ForwardRenderer";
        private const string ForwardPlusRendererName = "RenderingRegression_ForwardPlusRenderer";

        public static bool TrySelect(
            Camera camera,
            RenderingRegressionRenderingMode requested,
            out string reason)
        {
            reason = string.Empty;
            if (camera == null || UniversalRenderPipeline.asset == null)
            {
                reason = "Camera or active URP asset is missing.";
                return false;
            }

            UniversalAdditionalCameraData cameraData =
                camera.GetUniversalAdditionalCameraData();
            var rendererData = UniversalRenderPipeline.asset.rendererDataList;
            string requiredName = requested == RenderingRegressionRenderingMode.ForwardPlus
                ? ForwardPlusRendererName
                : ForwardRendererName;
            for (int index = 0; index < rendererData.Length; index++)
            {
                if (rendererData[index] is not UniversalRendererData universalData)
                {
                    continue;
                }

                bool matches = requested == RenderingRegressionRenderingMode.ForwardPlus
                    ? universalData.renderingMode == RenderingMode.ForwardPlus
                    : universalData.renderingMode == RenderingMode.Forward;
                if (!matches || universalData.name != requiredName)
                {
                    continue;
                }

                cameraData.SetRenderer(index);
                RenderingRegressionRendererModeObservation observation =
                    RenderingRegressionRendererModeValidator.Inspect(camera, requested);
                if (observation.Verified &&
                    observation.Status != RenderingRegressionStatus.Unsupported)
                {
                    reason = observation.Reason;
                    return true;
                }

                reason = observation.Reason;
                return false;
            }

            reason = requiredName +
                " is not registered with the requested rendering mode in the active URP asset.";
            return false;
        }
    }
}
