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
            public Capture(
                bool succeeded,
                string reason,
                string imagePath,
                Color32[] pixels,
                int samples,
                AuxiliaryEvidence auxiliary = null)
            {
                Succeeded = succeeded;
                Reason = reason ?? string.Empty;
                ImagePath = imagePath ?? string.Empty;
                Pixels = pixels ?? Array.Empty<Color32>();
                RenderedSampleCount = samples;
                Auxiliary = auxiliary ?? new AuxiliaryEvidence();
            }

            public bool Succeeded { get; }
            public string Reason { get; }
            public string ImagePath { get; }
            public Color32[] Pixels { get; }
            public int RenderedSampleCount { get; }
            public AuxiliaryEvidence Auxiliary { get; }
        }

        public sealed class AuxiliaryEvidence
        {
            public RenderingRegressionAuxiliaryBufferKind Requested;
            public bool DepthAvailable;
            public bool NormalsAvailable;
            public bool MotionVectorsAvailable;
            public int DepthSampleCount;
            public int NormalSampleCount;
            public int MotionVectorSampleCount;
            public string DepthImagePath = string.Empty;
            public string NormalImagePath = string.Empty;
            public string MotionVectorImagePath = string.Empty;
            public string Reason = string.Empty;
            [NonSerialized] public Vector4[] DepthPixels = Array.Empty<Vector4>();
            [NonSerialized] public Vector4[] NormalPixels = Array.Empty<Vector4>();
            [NonSerialized] public Vector4[] MotionVectorPixels = Array.Empty<Vector4>();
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
            yield return CaptureLinearFrame(
                camera,
                width,
                height,
                imagePath,
                RenderingRegressionAuxiliaryBufferKind.None,
                callback);
        }

        public static IEnumerator CaptureLinearFrame(
            Camera camera,
            int width,
            int height,
            string imagePath,
            RenderingRegressionAuxiliaryBufferKind auxiliaryBuffers,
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
            uint auxiliaryGeneration = 0U;
            try
            {
                camera.targetTexture = target;
                if (auxiliaryBuffers != RenderingRegressionAuxiliaryBufferKind.None)
                {
                    auxiliaryGeneration =
                        RenderingRegressionAuxiliaryBufferFeature.RequestCapture(
                            camera, width, height, auxiliaryBuffers);
                }

                // Let the pipeline's regular camera submission produce the scoring frame.
                // Calling Camera.Render here would submit the same camera twice in one frame;
                // URP then advances its previous matrices on the first submission and the
                // captured MotionVectors texture incorrectly becomes zero on the second.
                yield return null;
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
                AuxiliaryEvidence auxiliary = new()
                {
                    Requested = auxiliaryBuffers,
                };

                if (auxiliaryGeneration != 0U)
                {
                    yield return CaptureAuxiliaryEvidence(
                        auxiliaryGeneration,
                        auxiliaryBuffers,
                        width,
                        height,
                        imagePath,
                        auxiliary);
                }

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
                    samples,
                    auxiliary));
            }
            finally
            {
                if (auxiliaryGeneration != 0U)
                {
                    RenderingRegressionAuxiliaryBufferFeature.CancelCapture(
                        auxiliaryGeneration);
                }
                camera.targetTexture = previousTarget;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static IEnumerator CaptureAuxiliaryEvidence(
            uint generation,
            RenderingRegressionAuxiliaryBufferKind requested,
            int width,
            int height,
            string colorImagePath,
            AuxiliaryEvidence evidence)
        {
            foreach (RenderingRegressionAuxiliaryBufferKind buffer in new[]
                     {
                         RenderingRegressionAuxiliaryBufferKind.Depth,
                         RenderingRegressionAuxiliaryBufferKind.Normals,
                         RenderingRegressionAuxiliaryBufferKind.MotionVectors,
                     })
            {
                if ((requested & buffer) == 0)
                {
                    continue;
                }
                if (!RenderingRegressionAuxiliaryBufferFeature.TryGetCapturedTexture(
                        generation, buffer, out RenderTexture texture, out string reason))
                {
                    AppendReason(evidence, reason);
                    continue;
                }

                AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(texture, 0);
                while (!request.done)
                {
                    yield return null;
                }
                if (request.hasError)
                {
                    AppendReason(evidence, buffer + " Async GPU readback failed.");
                    continue;
                }

                NativeArray<Vector4> nativePixels = request.GetData<Vector4>();
                Vector4[] pixels = nativePixels.ToArray();
                if (pixels.Length != width * height)
                {
                    AppendReason(evidence, buffer + " readback dimensions are invalid.");
                    continue;
                }

                string suffix = buffer switch
                {
                    RenderingRegressionAuxiliaryBufferKind.Depth => "depth",
                    RenderingRegressionAuxiliaryBufferKind.Normals => "normals",
                    RenderingRegressionAuxiliaryBufferKind.MotionVectors => "motion",
                    _ => "auxiliary",
                };
                string path = Path.Combine(
                    Path.GetDirectoryName(colorImagePath) ?? string.Empty,
                    Path.GetFileNameWithoutExtension(colorImagePath) + "-" + suffix + ".png");
                Color32[] visual = BuildAuxiliaryVisual(
                    pixels, buffer, out int sampleCount);
                SavePng(visual, width, height, path);

                switch (buffer)
                {
                    case RenderingRegressionAuxiliaryBufferKind.Depth:
                        evidence.DepthAvailable = true;
                        evidence.DepthSampleCount = sampleCount;
                        evidence.DepthImagePath = path;
                        evidence.DepthPixels = pixels;
                        break;
                    case RenderingRegressionAuxiliaryBufferKind.Normals:
                        evidence.NormalsAvailable = true;
                        evidence.NormalSampleCount = sampleCount;
                        evidence.NormalImagePath = path;
                        evidence.NormalPixels = pixels;
                        break;
                    case RenderingRegressionAuxiliaryBufferKind.MotionVectors:
                        evidence.MotionVectorsAvailable = true;
                        evidence.MotionVectorSampleCount = sampleCount;
                        evidence.MotionVectorImagePath = path;
                        evidence.MotionVectorPixels = pixels;
                        break;
                }
            }
        }

        private static Color32[] BuildAuxiliaryVisual(
            Vector4[] pixels,
            RenderingRegressionAuxiliaryBufferKind buffer,
            out int sampleCount)
        {
            var visual = new Color32[pixels.Length];
            sampleCount = 0;
            float depthBackground = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            for (int index = 0; index < pixels.Length; index++)
            {
                Vector4 value = pixels[index];
                switch (buffer)
                {
                    case RenderingRegressionAuxiliaryBufferKind.Depth:
                    {
                        float raw = float.IsFinite(value.x) ? value.x : depthBackground;
                        // At astronomical far planes valid reversed-Z depth can be much
                        // smaller than 1e-6. Treat only the exact clear value as background.
                        if (raw != depthBackground)
                        {
                            sampleCount++;
                        }
                        float display = SystemInfo.usesReversedZBuffer ? raw : 1f - raw;
                        byte depth = ToByte(Mathf.Sqrt(Mathf.Clamp01(display)));
                        visual[index] = new Color32(depth, depth, depth, 255);
                        break;
                    }
                    case RenderingRegressionAuxiliaryBufferKind.Normals:
                    {
                        Vector3 normal = new(value.x, value.y, value.z);
                        if (float.IsFinite(normal.x) && float.IsFinite(normal.y) &&
                            float.IsFinite(normal.z) && normal.sqrMagnitude > 1.0e-12f)
                        {
                            sampleCount++;
                        }
                        visual[index] = new Color32(
                            ToByte(value.x * 0.5f + 0.5f),
                            ToByte(value.y * 0.5f + 0.5f),
                            ToByte(value.z * 0.5f + 0.5f),
                            255);
                        break;
                    }
                    case RenderingRegressionAuxiliaryBufferKind.MotionVectors:
                    {
                        if (float.IsFinite(value.x) && float.IsFinite(value.y) &&
                            Mathf.Abs(value.x) + Mathf.Abs(value.y) > 1.0e-6f)
                        {
                            sampleCount++;
                        }
                        visual[index] = new Color32(
                            ToByte(value.x * 8f + 0.5f),
                            ToByte(value.y * 8f + 0.5f),
                            128,
                            255);
                        break;
                    }
                }
            }
            return visual;
        }

        private static byte ToByte(float value) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        private static void AppendReason(AuxiliaryEvidence evidence, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                return;
            }
            evidence.Reason = string.IsNullOrEmpty(evidence.Reason)
                ? reason
                : evidence.Reason + " " + reason;
        }

        private static void SavePng(
            Color32[] pixels,
            int width,
            int height,
            string path)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                byte[] png = texture.EncodeToPNG();
                File.WriteAllBytes(path, png);
                RenderingRegressionBrowserEvidence.Publish(Path.GetFileName(path), png);
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                else UnityEngine.Object.DestroyImmediate(texture);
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
        /// 線形色の対象領域と実URP補助bufferの領域を比較します。色領域から求めた
        /// 輪郭を1 px膨張し、内部のPass不整合とラスタ境界差を別々に返します。
        /// </summary>
        public static bool TryMeasureAuxiliaryCoverageError(
            Color32[] colorPixels,
            Vector4[] auxiliaryPixels,
            int width,
            int height,
            RenderingRegressionAuxiliaryBufferKind buffer,
            out float interiorError,
            out float boundaryError,
            int boundaryWidthPixels = 1,
            int backgroundThreshold = 24)
        {
            interiorError = float.NaN;
            boundaryError = float.NaN;
            if (colorPixels == null || auxiliaryPixels == null ||
                width <= 0 || height <= 0 ||
                colorPixels.Length != width * height ||
                auxiliaryPixels.Length != colorPixels.Length ||
                boundaryWidthPixels < 0 || backgroundThreshold < 0 ||
                buffer is not (RenderingRegressionAuxiliaryBufferKind.Depth or
                    RenderingRegressionAuxiliaryBufferKind.Normals))
            {
                return false;
            }

            Color32 background = colorPixels[0];
            float depthBackground = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            var expected = new bool[colorPixels.Length];
            var observed = new bool[colorPixels.Length];
            bool anyExpected = false;
            for (int index = 0; index < colorPixels.Length; index++)
            {
                expected[index] = IsForeground(
                    colorPixels[index], background, backgroundThreshold);
                anyExpected |= expected[index];
                Vector4 value = auxiliaryPixels[index];
                observed[index] = buffer switch
                {
                    RenderingRegressionAuxiliaryBufferKind.Depth =>
                        float.IsFinite(value.x) && value.x != depthBackground,
                    RenderingRegressionAuxiliaryBufferKind.Normals =>
                        float.IsFinite(value.x) && float.IsFinite(value.y) &&
                        float.IsFinite(value.z) &&
                        new Vector3(value.x, value.y, value.z).sqrMagnitude > 1.0e-12f,
                    _ => false,
                };
            }
            if (!anyExpected)
            {
                return false;
            }

            return TryMeasureCoverageMasks(
                expected, observed, width, height, boundaryWidthPixels,
                out interiorError, out boundaryError);
        }

        /// <summary>Depth領域を基準にDepthNormalsなど別の実buffer領域を照合します。</summary>
        public static bool TryMeasureAuxiliaryCoverageError(
            Vector4[] referencePixels,
            RenderingRegressionAuxiliaryBufferKind referenceBuffer,
            Vector4[] auxiliaryPixels,
            RenderingRegressionAuxiliaryBufferKind auxiliaryBuffer,
            int width,
            int height,
            out float interiorError,
            out float boundaryError,
            int boundaryWidthPixels = 1)
        {
            interiorError = float.NaN;
            boundaryError = float.NaN;
            if (referencePixels == null || auxiliaryPixels == null ||
                width <= 0 || height <= 0 ||
                referencePixels.Length != width * height ||
                auxiliaryPixels.Length != referencePixels.Length ||
                boundaryWidthPixels < 0)
            {
                return false;
            }

            var expected = new bool[referencePixels.Length];
            var observed = new bool[referencePixels.Length];
            bool anyExpected = false;
            for (int index = 0; index < referencePixels.Length; index++)
            {
                expected[index] = IsAuxiliaryForeground(
                    referencePixels[index], referenceBuffer);
                observed[index] = IsAuxiliaryForeground(
                    auxiliaryPixels[index], auxiliaryBuffer);
                anyExpected |= expected[index];
            }
            return anyExpected && TryMeasureCoverageMasks(
                expected, observed, width, height, boundaryWidthPixels,
                out interiorError, out boundaryError);
        }

        private static bool IsAuxiliaryForeground(
            Vector4 value,
            RenderingRegressionAuxiliaryBufferKind buffer)
        {
            return buffer switch
            {
                RenderingRegressionAuxiliaryBufferKind.Depth =>
                    float.IsFinite(value.x) &&
                    value.x != (SystemInfo.usesReversedZBuffer ? 0f : 1f),
                RenderingRegressionAuxiliaryBufferKind.Normals =>
                    float.IsFinite(value.x) && float.IsFinite(value.y) &&
                    float.IsFinite(value.z) &&
                    new Vector3(value.x, value.y, value.z).sqrMagnitude > 1.0e-12f,
                RenderingRegressionAuxiliaryBufferKind.MotionVectors =>
                    float.IsFinite(value.x) && float.IsFinite(value.y) &&
                    Mathf.Abs(value.x) + Mathf.Abs(value.y) > 1.0e-6f,
                _ => false,
            };
        }

        private static bool TryMeasureCoverageMasks(
            bool[] expected,
            bool[] observed,
            int width,
            int height,
            int boundaryWidthPixels,
            out float interiorError,
            out float boundaryError)
        {
            interiorError = float.NaN;
            boundaryError = float.NaN;

            var edge = new bool[expected.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = x + y * width;
                if (!expected[index]) continue;
                for (int offsetY = -1; offsetY <= 1 && !edge[index]; offsetY++)
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    int neighbourX = x + offsetX;
                    int neighbourY = y + offsetY;
                    if (neighbourX < 0 || neighbourX >= width ||
                        neighbourY < 0 || neighbourY >= height ||
                        !expected[neighbourX + neighbourY * width])
                    {
                        edge[index] = true;
                        break;
                    }
                }
            }

            var boundary = new bool[expected.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = x + y * width;
                if (!edge[index]) continue;
                for (int offsetY = -boundaryWidthPixels;
                     offsetY <= boundaryWidthPixels; offsetY++)
                for (int offsetX = -boundaryWidthPixels;
                     offsetX <= boundaryWidthPixels; offsetX++)
                {
                    int targetX = x + offsetX;
                    int targetY = y + offsetY;
                    if (targetX >= 0 && targetX < width &&
                        targetY >= 0 && targetY < height)
                    {
                        boundary[targetX + targetY * width] = true;
                    }
                }
            }

            int interiorUnion = 0;
            int interiorMismatch = 0;
            int boundaryUnion = 0;
            int boundaryMismatch = 0;
            for (int index = 0; index < expected.Length; index++)
            {
                bool union = expected[index] || observed[index];
                if (!union) continue;
                bool mismatch = expected[index] != observed[index];
                if (boundary[index])
                {
                    boundaryUnion++;
                    if (mismatch) boundaryMismatch++;
                }
                else
                {
                    interiorUnion++;
                    if (mismatch) interiorMismatch++;
                }
            }

            interiorError = interiorUnion > 0
                ? interiorMismatch / (float)interiorUnion
                : 0f;
            boundaryError = boundaryUnion > 0
                ? boundaryMismatch / (float)boundaryUnion
                : 0f;
            return true;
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
