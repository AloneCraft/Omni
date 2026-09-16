using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>Editor、Standalone、WebGPUで共有する非同期GPU Captureです。</summary>
    public static class RenderingRegressionCaptureService
    {
        public readonly struct Capture
        {
            public Capture(bool succeeded, string reason, string imagePath, Color32[] pixels, int samples)
            {
                Succeeded = succeeded;
                Reason = reason ?? string.Empty;
                ImagePath = imagePath ?? string.Empty;
                Pixels = pixels ?? Array.Empty<Color32>();
                RenderedSampleCount = samples;
            }

            public bool Succeeded { get; }
            public string Reason { get; }
            public string ImagePath { get; }
            public Color32[] Pixels { get; }
            public int RenderedSampleCount { get; }
        }

        /// <summary>
        /// 指定Cameraを線形RenderTextureへ描画し、AsyncGPUReadbackで取得します。
        /// callbackは必ず一度呼び、GPU未対応やエラーを成功へ読み替えません。
        /// </summary>
        public static IEnumerator CaptureLinearFrame(
            Camera camera,
            int width,
            int height,
            string imagePath,
            Action<Capture> callback)
        {
            if (camera == null || width <= 0 || height <= 0)
            {
                callback?.Invoke(new Capture(false, "Capture camera or dimensions are invalid.",
                    string.Empty, null, 0));
                yield break;
            }

            RenderTexture target = RenderTexture.GetTemporary(
                width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                AsyncGPUReadbackRequest request =
                    AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32);
                while (!request.done)
                {
                    yield return null;
                }
                if (request.hasError)
                {
                    callback?.Invoke(new Capture(false, "Async GPU readback failed.",
                        string.Empty, null, 0));
                    yield break;
                }

                NativeArray<Color32> nativePixels = request.GetData<Color32>();
                Color32[] pixels = nativePixels.ToArray();
                Color32 background = camera.clearFlags == CameraClearFlags.SolidColor
                    ? (Color32)camera.backgroundColor.linear
                    : pixels.Length > 0 ? pixels[0] : default;
                int samples = CountRenderedSamples(pixels, background);

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                try
                {
                    texture.SetPixels32(pixels);
                    texture.Apply(false, false);
                    string directory = Path.GetDirectoryName(imagePath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }
                    byte[] png = texture.EncodeToPNG();
                    File.WriteAllBytes(imagePath, png);
                    RenderingRegressionBrowserEvidence.Publish(
                        Path.GetFileName(imagePath), png);
                }
                finally
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(texture);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(texture);
                    }
                }

                callback?.Invoke(new Capture(
                    true,
                    samples > 0
                        ? "Linear frame and rendered-sample evidence captured."
                        : "Linear frame captured but rendered-sample evidence is zero.",
                    imagePath,
                    pixels,
                    samples));
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        public static float MeanAbsoluteColorError(Color32[] first, Color32[] second)
        {
            if (first == null || second == null || first.Length == 0 || first.Length != second.Length)
            {
                return float.NaN;
            }
            double sum = 0d;
            for (int index = 0; index < first.Length; index++)
            {
                sum += Math.Abs(first[index].r - second[index].r) / 255d;
                sum += Math.Abs(first[index].g - second[index].g) / 255d;
                sum += Math.Abs(first[index].b - second[index].b) / 255d;
                sum += Math.Abs(first[index].a - second[index].a) / 255d;
            }
            return (float)(sum / (first.Length * 4d));
        }

        /// <summary>
        /// 黒背景から分離できるtarget領域のunionだけでRGB誤差を測ります。
        /// 全画面平均で小さな対象の消失を希釈しません。
        /// </summary>
        public static float MeanAbsoluteForegroundColorError(
            Color32[] first,
            Color32[] second,
            int backgroundThreshold = 24)
        {
            if (first == null || second == null || first.Length == 0 ||
                first.Length != second.Length || backgroundThreshold < 0)
            {
                return float.NaN;
            }

            double sum = 0d;
            int samples = 0;
            for (int index = 0; index < first.Length; index++)
            {
                Color32 a = first[index];
                Color32 b = second[index];
                int firstSignal = a.r + a.g + a.b;
                int secondSignal = b.r + b.g + b.b;
                if (firstSignal <= backgroundThreshold && secondSignal <= backgroundThreshold)
                {
                    continue;
                }
                sum += Math.Abs(a.r - b.r) / 255d;
                sum += Math.Abs(a.g - b.g) / 255d;
                sum += Math.Abs(a.b - b.b) / 255d;
                samples++;
            }
            return samples > 0 ? (float)(sum / (samples * 3d)) : float.NaN;
        }

        /// <summary>
        /// 期待点に最も近い前景の連結成分を取り出し、その重心を返します。
        /// Readback配列と返却座標はともに左下原点です。
        /// </summary>
        public static bool TryFindForegroundComponentCentroid(
            Color32[] pixels,
            int width,
            int height,
            Vector2 expected,
            out Vector2 centroid,
            out int componentSampleCount,
            int backgroundThreshold = 24)
        {
            centroid = default;
            componentSampleCount = 0;
            if (pixels == null || width <= 0 || height <= 0 ||
                pixels.Length != width * height || backgroundThreshold < 0 ||
                !float.IsFinite(expected.x) || !float.IsFinite(expected.y))
            {
                return false;
            }

            Color32 background = pixels[0];
            int seed = -1;
            float nearestDistanceSquared = float.PositiveInfinity;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (!IsForeground(pixels[index], background, backgroundThreshold)) continue;
                int x = index % width;
                int y = index / width;
                float dx = x + 0.5f - expected.x;
                float dy = y + 0.5f - expected.y;
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared >= nearestDistanceSquared) continue;
                nearestDistanceSquared = distanceSquared;
                seed = index;
            }
            if (seed < 0) return false;

            var visited = new bool[pixels.Length];
            var pending = new Queue<int>();
            pending.Enqueue(seed);
            visited[seed] = true;
            double sumX = 0d;
            double sumY = 0d;
            while (pending.Count > 0)
            {
                int index = pending.Dequeue();
                int x = index % width;
                int y = index / width;
                sumX += x + 0.5d;
                sumY += y + 0.5d;
                componentSampleCount++;
                for (int offsetY = -1; offsetY <= 1; offsetY++)
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if ((offsetX == 0 && offsetY == 0) ||
                        x + offsetX < 0 || x + offsetX >= width ||
                        y + offsetY < 0 || y + offsetY >= height)
                    {
                        continue;
                    }
                    int neighbour = index + offsetX + offsetY * width;
                    if (visited[neighbour] ||
                        !IsForeground(pixels[neighbour], background, backgroundThreshold))
                    {
                        continue;
                    }
                    visited[neighbour] = true;
                    pending.Enqueue(neighbour);
                }
            }

            if (componentSampleCount <= 0) return false;
            centroid = new Vector2(
                (float)(sumX / componentSampleCount),
                (float)(sumY / componentSampleCount));
            return true;
        }

        /// <summary>赤／青の検証Materialをtarget IDとして既知画面点の前面IDを採点します。</summary>
        public static bool TryMeasureRedBlueTargetIdError(
            Color32[] pixels,
            int width,
            int height,
            Vector2 witness,
            bool expectedRed,
            out float error)
        {
            error = float.NaN;
            if (pixels == null || pixels.Length != width * height ||
                width <= 0 || height <= 0 ||
                !float.IsFinite(witness.x) || !float.IsFinite(witness.y))
            {
                return false;
            }

            int centerX = Mathf.RoundToInt(witness.x - 0.5f);
            int centerY = Mathf.RoundToInt(witness.y - 0.5f);
            long red = 0L;
            long blue = 0L;
            int samples = 0;
            for (int y = centerY - 1; y <= centerY + 1; y++)
            for (int x = centerX - 1; x <= centerX + 1; x++)
            {
                if (x < 0 || x >= width || y < 0 || y >= height) continue;
                Color32 pixel = pixels[x + y * width];
                if (pixel.r + pixel.g + pixel.b <= 24) continue;
                red += pixel.r;
                blue += pixel.b;
                samples++;
            }
            if (samples == 0) return false;

            bool observedRed = red > blue;
            error = observedRed == expectedRed ? 0f : 1f;
            return true;
        }

        public static string SaveAbsoluteDifference(
            Color32[] first,
            Color32[] second,
            int width,
            int height,
            string imagePath)
        {
            if (first == null || second == null || width <= 0 || height <= 0 ||
                first.Length != second.Length || first.Length != width * height ||
                string.IsNullOrWhiteSpace(imagePath))
            {
                return string.Empty;
            }

            var difference = new Color32[first.Length];
            for (int index = 0; index < first.Length; index++)
            {
                difference[index] = new Color32(
                    (byte)Math.Abs(first[index].r - second[index].r),
                    (byte)Math.Abs(first[index].g - second[index].g),
                    (byte)Math.Abs(first[index].b - second[index].b),
                    255);
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            try
            {
                texture.SetPixels32(difference);
                texture.Apply(false, false);
                string directory = Path.GetDirectoryName(imagePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                byte[] png = texture.EncodeToPNG();
                File.WriteAllBytes(imagePath, png);
                RenderingRegressionBrowserEvidence.Publish(Path.GetFileName(imagePath), png);
                return imagePath;
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                else UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static int CountRenderedSamples(Color32[] pixels, Color32 background)
        {
            int samples = 0;
            for (int index = 0; index < pixels.Length; index++)
            {
                Color32 pixel = pixels[index];
                int difference = Math.Abs(pixel.r - background.r) +
                                 Math.Abs(pixel.g - background.g) +
                                 Math.Abs(pixel.b - background.b);
                if (difference > 24)
                {
                    samples++;
                }
            }
            return samples;
        }

        private static bool IsForeground(
            Color32 pixel,
            Color32 background,
            int threshold) =>
            Math.Abs(pixel.r - background.r) +
            Math.Abs(pixel.g - background.g) +
            Math.Abs(pixel.b - background.b) > threshold;
    }
}
