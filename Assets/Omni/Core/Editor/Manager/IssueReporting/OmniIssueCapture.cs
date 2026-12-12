using System;
using System.Linq;
using Omni.Editor.Diagnostics;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>同一の Editor 操作で取得した比較画像と、その撮影条件です。</summary>
    internal sealed class IssueComparison
    {
        internal Camera StandardCamera, OmniCamera;
        internal byte[] Standard, Omni, Difference, Reference;
        internal int Width, Height;
        internal string Method;
        internal long Generation;
        internal bool StandardMayClip;
    }

    internal static class OmniIssueCapture
    {
        // 比較サンプルは任意の上位アセンブリ。Manager は単独でも動きます。
        internal static Func<IssueComparison> ReadPresentedColumns;

        internal static IssueComparison Take(Camera requested)
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new InvalidOperationException(OmniL10n.Tr("Activate URP before capturing comparison images."));
            if (requested == null && ReadPresentedColumns?.Invoke() is IssueComparison displayed)
                return displayed;

            Camera source = requested ?? Selection.activeGameObject?.GetComponent<Camera>() ?? Camera.main;
            if (source == null)
            {
                var cameras = Camera.allCameras.Where(c => c.cameraType == CameraType.Game &&
                    c.TryGetComponent<RadialCamera>(out var r) && r.isActiveAndEnabled).ToArray();
                if (cameras.Length == 1) source = cameras[0];
            }
            if (source == null || !source.TryGetComponent<RadialCamera>(out var radial) || !radial.isActiveAndEnabled)
                throw new InvalidOperationException(OmniL10n.Tr("Select a Game Camera with logarithmic rendering enabled or open a three-camera comparison."));
            if (source.stereoEnabled)
                throw new InvalidOperationException(OmniL10n.Tr("XR views must be captured separately."));
            var additional = source.GetComponent<UniversalAdditionalCameraData>();
            if (additional != null && (additional.renderType != CameraRenderType.Base ||
                additional.cameraStack?.Count > 0))
                throw new InvalidOperationException(OmniL10n.Tr("This comparison cannot capture a composited camera stack."));

            int w = Math.Max(1, source.pixelWidth), h = Math.Max(1, source.pixelHeight);
            float scale = Mathf.Min(1f, 1920f / Mathf.Max(w, h));
            var pair = new IssueComparison { OmniCamera = source, Width = Mathf.Max(1, Mathf.RoundToInt(w * scale)),
                Height = Mathf.Max(1, Mathf.RoundToInt(h * scale)), Method = "SameFrame_StandardProjection_CurrentMaterials",
                StandardMayClip = true };
            var owner = new GameObject("Omni report camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous = RenderTexture.active;
            RenderTexture target = null;
            try
            {
                owner.SetActive(false);
                var standard = owner.AddComponent<Camera>();
                standard.CopyFrom(source);
                standard.enabled = false;
                owner.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                standard.worldToCameraMatrix = source.worldToCameraMatrix;
                standard.projectionMatrix = source.projectionMatrix;
                standard.overrideSceneCullingMask = source.overrideSceneCullingMask;
                if (additional != null)
                    EditorUtility.CopySerialized(additional, owner.AddComponent<UniversalAdditionalCameraData>());
                owner.SetActive(true);
                target = RenderTexture.GetTemporary(pair.Width, pair.Height, 24, RenderTextureFormat.ARGB32);
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(standard, request) || !RenderPipeline.SupportsRenderRequest(source, request))
                    throw new InvalidOperationException(OmniL10n.Tr("This Renderer does not support offscreen capture."));
                RenderPipeline.SubmitRenderRequest(standard, request);
                var left = OmniIssuePixels.Read(target, out pair.Standard);
                RadialViewRegistry.TryGetLatest(source.GetEntityId(), out var before);
                RenderPipeline.SubmitRenderRequest(source, request);
                if (!RadialViewRegistry.TryGetLatest(source.GetEntityId(), out var after) ||
                    !after.IsRadialActive || before.FrameRevision == after.FrameRevision)
                    throw new InvalidOperationException(OmniL10n.Tr("Logarithmic rendering could not be confirmed for the captured frame."));
                var right = OmniIssuePixels.Read(target, out pair.Omni);
                pair.Difference = OmniIssuePixels.EncodeDifference(left, right, pair.Width, pair.Height);
                return pair;
            }
            finally
            {
                RenderTexture.active = previous;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(owner);
            }
        }
    }
}
