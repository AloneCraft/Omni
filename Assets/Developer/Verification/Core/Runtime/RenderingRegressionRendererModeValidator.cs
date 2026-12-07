using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    /// <summary>公開 URP API から識別した RendererData の設定モードです。</summary>
    public enum RenderingRegressionDetectedRendererMode
    {
        Forward = 0,
        ForwardPlus = 1,
        Deferred = 2,
        DeferredPlus = 3,
        Other = 4,
    }

    /// <summary>要求モードと Camera が実際に使用する Renderer の照合結果です。</summary>
    public readonly struct RenderingRegressionRendererModeObservation
    {
        public RenderingRegressionRendererModeObservation(
            RenderingRegressionStatus status,
            string requestedModeName,
            string configuredModeName,
            string actualModeName,
            string rendererDataName,
            bool verified,
            string reason)
        {
            Status = status;
            RequestedModeName = requestedModeName ?? string.Empty;
            ConfiguredModeName = configuredModeName ?? string.Empty;
            ActualModeName = actualModeName ?? string.Empty;
            RendererDataName = rendererDataName ?? string.Empty;
            Verified = verified;
            Reason = reason ?? string.Empty;
        }

        public RenderingRegressionStatus Status { get; }
        public string RequestedModeName { get; }
        public string ConfiguredModeName { get; }
        public string ActualModeName { get; }
        public string RendererDataName { get; }
        public bool Verified { get; }
        public string Reason { get; }
    }

    /// <summary>
    /// Camera の実 Renderer instance を公開 URP API の RendererData に対応付けます。
    /// 共有 Renderer Asset は変更せず、Forward fallback を成功として扱いません。
    /// </summary>
    public static class RenderingRegressionRendererModeValidator
    {
        /// <summary>統合回帰の描画 Camera と要求モードを、現在有効な URP Asset と照合します。</summary>
        public static RenderingRegressionRendererModeObservation Inspect(
            Camera camera,
            RenderingRegressionRenderingMode requestedMode)
        {
            string requestedName = FormatRequestedMode(requestedMode);
            if (camera == null)
            {
                return Unsupported(requestedName, string.Empty, string.Empty,
                    "Capture camera is missing; renderer mode cannot be verified.");
            }

            UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
            if (asset == null)
            {
                return Unsupported(requestedName, string.Empty, string.Empty,
                    "The active Render Pipeline is not URP; renderer mode cannot be verified.");
            }

            ScriptableRenderer activeRenderer = camera.TryGetComponent(
                out UniversalAdditionalCameraData cameraData)
                    ? cameraData.scriptableRenderer
                    : asset.GetRenderer(-1);
            if (activeRenderer == null)
            {
                return Unsupported(requestedName, string.Empty, string.Empty,
                    "The camera has no active ScriptableRenderer.");
            }

            if (activeRenderer is not UniversalRenderer)
            {
                return Unsupported(requestedName, activeRenderer.GetType().Name, string.Empty,
                    "The camera does not use UniversalRenderer; 2D and custom renderers are unsupported.");
            }

            ReadOnlySpan<ScriptableRenderer> renderers = asset.renderers;
            ReadOnlySpan<ScriptableRendererData> rendererData = asset.rendererDataList;
            int count = Math.Min(renderers.Length, rendererData.Length);
            for (int index = 0; index < count; index++)
            {
                if (!ReferenceEquals(renderers[index], activeRenderer))
                {
                    continue;
                }

                if (rendererData[index] is not UniversalRendererData universalData)
                {
                    return Unsupported(requestedName, activeRenderer.GetType().Name,
                        rendererData[index] == null ? string.Empty : rendererData[index].name,
                        "The active UniversalRenderer is not backed by UniversalRendererData.");
                }

                return EvaluateConfiguredMode(
                    requestedMode,
                    MapMode(universalData.renderingMode),
                    universalData.name);
            }

            return Unsupported(requestedName, activeRenderer.GetType().Name, string.Empty,
                "The camera's active renderer could not be matched to the active URP Asset renderer list.");
        }

        /// <summary>
        /// 導入済み URP 17.6 では Forward/Forward+ の actual mode は configured mode と同一です。
        /// Deferred 系だけに runtime fallback があるため、設定を検出した時点で拒否します。
        /// </summary>
        public static RenderingRegressionRendererModeObservation EvaluateConfiguredMode(
            RenderingRegressionRenderingMode requestedMode,
            RenderingRegressionDetectedRendererMode configuredMode,
            string rendererDataName)
        {
            string requestedName = FormatRequestedMode(requestedMode);
            string configuredName = FormatDetectedMode(configuredMode);
            if (configuredMode == RenderingRegressionDetectedRendererMode.Deferred ||
                configuredMode == RenderingRegressionDetectedRendererMode.DeferredPlus)
            {
                return Unsupported(requestedName, configuredName, rendererDataName,
                    configuredName +
                    " is configured and unsupported; a runtime Forward fallback is not accepted.");
            }

            if (configuredMode == RenderingRegressionDetectedRendererMode.Other)
            {
                return Unsupported(requestedName, configuredName, rendererDataName,
                    "The configured renderer mode is unknown and cannot be verified.");
            }

            RenderingRegressionRenderingMode configuredRequest = configuredMode ==
                RenderingRegressionDetectedRendererMode.ForwardPlus
                    ? RenderingRegressionRenderingMode.ForwardPlus
                    : RenderingRegressionRenderingMode.Forward;
            if (configuredRequest != requestedMode)
            {
                return new RenderingRegressionRendererModeObservation(
                    RenderingRegressionStatus.Unsupported,
                    requestedName,
                    configuredName,
                    configuredName,
                    rendererDataName,
                    true,
                    "Requested " + requestedName + " but the camera uses " + configuredName + ".");
            }

            return new RenderingRegressionRendererModeObservation(
                RenderingRegressionStatus.NotRun,
                requestedName,
                configuredName,
                configuredName,
                rendererDataName,
                true,
                "Configured and actual renderer mode verified as " + configuredName + ".");
        }

        private static RenderingRegressionDetectedRendererMode MapMode(RenderingMode mode) =>
            mode switch
            {
                RenderingMode.Forward => RenderingRegressionDetectedRendererMode.Forward,
                RenderingMode.ForwardPlus => RenderingRegressionDetectedRendererMode.ForwardPlus,
                RenderingMode.Deferred => RenderingRegressionDetectedRendererMode.Deferred,
                RenderingMode.DeferredPlus => RenderingRegressionDetectedRendererMode.DeferredPlus,
                _ => RenderingRegressionDetectedRendererMode.Other,
            };

        private static RenderingRegressionRendererModeObservation Unsupported(
            string requestedName,
            string configuredName,
            string rendererDataName,
            string reason) =>
            new(
                RenderingRegressionStatus.Unsupported,
                requestedName,
                configuredName,
                string.Empty,
                rendererDataName,
                false,
                reason);

        private static string FormatRequestedMode(RenderingRegressionRenderingMode mode) =>
            mode == RenderingRegressionRenderingMode.ForwardPlus ? "Forward+" : "Forward";

        private static string FormatDetectedMode(RenderingRegressionDetectedRendererMode mode) =>
            mode switch
            {
                RenderingRegressionDetectedRendererMode.ForwardPlus => "Forward+",
                RenderingRegressionDetectedRendererMode.DeferredPlus => "Deferred+",
                _ => mode.ToString(),
            };
    }
}
