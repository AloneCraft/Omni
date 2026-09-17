using System;
using System.Collections.Generic;
using System.IO;
using Omni.Editor.Overlay;
using UnityEngine;

namespace Omni.Galaxy.Editor
{
    /// <summary>Galaxy Edit/Play撮影が共有する対象ID maskとCaptionの厳格な証拠です。</summary>
    internal static class GalaxyCaptureGpuEvidence
    {
        private static readonly List<GameObject> Hits = new();

        internal static bool TryCaptureTargetMask(
            Camera camera,
            GameObject target,
            string path,
            out int targetPixelCount,
            out string failure)
        {
            targetPixelCount = 0;
            failure = null;
            if (camera == null || target == null || string.IsNullOrWhiteSpace(path))
            {
                failure = "camera, target, or mask path is unavailable";
                return false;
            }

            OmniSelfCenteredRadialGpuPicker.PickResult result =
                OmniSelfCenteredRadialGpuPicker.TryPickCameraRectDetailed(
                    camera,
                    new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight),
                    Hits);
            if (result.Status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    target, out byte[] mask, out int width, out int height))
            {
                failure = $"target ID mask unavailable: status={result.Status}, " +
                    $"stage={result.FailureStage}, candidates={result.CandidateCount}, " +
                    $"draws={result.DrawCount}, hits={Hits.Count}";
                return false;
            }

            for (int index = 0; index < mask.Length; index++)
            {
                if (mask[index] != 0)
                {
                    targetPixelCount++;
                }
            }
            if (targetPixelCount <= 0)
            {
                failure = "target ID mask contained no target pixel";
                return false;
            }

            var texture = new Texture2D(
                width, height, TextureFormat.RGBA32, false, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                var pixels = new Color32[mask.Length];
                for (int index = 0; index < mask.Length; index++)
                {
                    pixels[index] = mask[index] == 0
                        ? new Color32(0, 0, 0, 255)
                        : new Color32(255, 255, 255, 255);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }

            return true;
        }

        internal static bool TryDescribeCaption(
            GalaxyCaptionController controller,
            in GalaxyShot shot,
            out string evidence,
            out string failure)
        {
            evidence = null;
            failure = null;
            if (controller == null ||
                !controller.TryGetPresentationForDiagnostics(
                    out string title,
                    out string captionMain,
                    out string captionSub,
                    out float titleAlpha,
                    out float captionAlpha))
            {
                failure = "actual Caption presentation is unavailable";
                return false;
            }

            bool expectsTitle = !string.IsNullOrEmpty(shot.TitleText);
            bool expectsCaption = !string.IsNullOrEmpty(shot.CaptionMain) ||
                !string.IsNullOrEmpty(shot.CaptionSub);
            if ((expectsTitle && !string.Equals(title, shot.TitleText, StringComparison.Ordinal)) ||
                (!expectsTitle && titleAlpha > 1.0e-4f) ||
                (expectsCaption &&
                 (!string.Equals(captionMain, shot.CaptionMain ?? string.Empty, StringComparison.Ordinal) ||
                  !string.Equals(captionSub, shot.CaptionSub ?? string.Empty, StringComparison.Ordinal))) ||
                (!expectsCaption && captionAlpha > 1.0e-4f) ||
                titleAlpha < 0.0f || titleAlpha > 1.0f ||
                captionAlpha < 0.0f || captionAlpha > 1.0f)
            {
                failure = $"Caption mismatch: expectedTitle={shot.TitleText}, actualTitle={title}, " +
                    $"expectedMain={shot.CaptionMain}, actualMain={captionMain}, " +
                    $"expectedSub={shot.CaptionSub}, actualSub={captionSub}, " +
                    $"alpha={titleAlpha:G6}/{captionAlpha:G6}";
                return false;
            }

            evidence = $"title={Escape(title)} titleAlpha={titleAlpha:G6} " +
                $"captionMain={Escape(captionMain)} captionSub={Escape(captionSub)} " +
                $"captionAlpha={captionAlpha:G6}";
            return true;
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace(" ", "\\s");
        }
    }
}
