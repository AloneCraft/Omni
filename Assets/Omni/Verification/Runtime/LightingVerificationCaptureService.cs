using System;
using System.IO;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>トーンマッピング前のHDR Captureと対象マスク、数値評価を保存します。</summary>
    public static class LightingVerificationCaptureService
    {
        private const float MinimumFrontFacingCosine = 0.12f;

        private static readonly Vector3[] SurfaceBarycentrics =
        {
            new(1f / 3f, 1f / 3f, 1f / 3f),
            new(0.50f, 0.25f, 0.25f),
            new(0.25f, 0.50f, 0.25f),
            new(0.25f, 0.25f, 0.50f)
        };

        public sealed class Capture : IDisposable
        {
            public readonly Color[] Pixels;
            public readonly bool[] Mask;
            public readonly int Width;
            public readonly int Height;

            internal Capture(Color[] pixels, bool[] mask, int width, int height)
            {
                Pixels = pixels;
                Mask = mask;
                Width = width;
                Height = height;
            }

            public void Dispose()
            {
            }
        }

        /// <summary>指定カメラをRGBAHalfへ描画し、EXR・閲覧用PNG・IDマスクを保存します。</summary>
        public static Capture CaptureHdr(
            Camera camera,
            Renderer target,
            string outputDirectory,
            string stem,
            int width = 960,
            int height = 540,
            Bounds? physicalBounds = null)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (target == null) throw new ArgumentNullException(nameof(target));
            Directory.CreateDirectory(outputDirectory);

            var renderTexture = new RenderTexture(
                width, height, 24, RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear)
            {
                name = "Lighting Verification HDR"
            };
            Texture2D hdr = null;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                hdr = new Texture2D(
                    width, height, TextureFormat.RGBAHalf, false, true);
                RenderTexture.active = renderTexture;
                hdr.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                hdr.Apply(false, false);

                Color[] pixels = hdr.GetPixels();
                bool[] mask = CreateProjectedSphereMask(
                    camera, physicalBounds ?? target.bounds, width, height);
                File.WriteAllBytes(
                    Path.Combine(outputDirectory, stem + ".exr"),
                    hdr.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                WritePreviewPng(pixels, width, height,
                    Path.Combine(outputDirectory, stem + ".png"));
                WriteMaskPng(mask, width, height,
                    Path.Combine(outputDirectory, stem + "-id.png"));
                return new Capture(pixels, mask, width, height);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (hdr != null)
                    UnityEngine.Object.DestroyImmediate(hdr);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        /// <summary>同じ物理表面を示すマスク内でHDR値を比較します。</summary>
        public static LightingVerificationMetrics Compare(
            Capture reference,
            Capture candidate,
            string runId,
            LightingVerificationFeature feature,
            string rendererMode,
            float octaveStep)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Capture dimensions must match.");

            int length = reference.Pixels.Length;
            var errors = new float[length];
            int count = 0;
            double referenceLuminance = 0d;
            double candidateLuminance = 0d;
            for (int i = 0; i < length; i++)
            {
                if (!reference.Mask[i] || !candidate.Mask[i]) continue;
                Color expected = reference.Pixels[i];
                Color actual = candidate.Pixels[i];
                if (!IsFinite(expected) || !IsFinite(actual)) continue;

                referenceLuminance += Luminance(expected);
                candidateLuminance += Luminance(actual);
                float denominator = Mathf.Max(
                    Mathf.Max(expected.r, Mathf.Max(expected.g, expected.b)), 0.05f);
                errors[count++] = Mathf.Max(
                    Mathf.Abs(actual.r - expected.r),
                    Mathf.Max(Mathf.Abs(actual.g - expected.g),
                        Mathf.Abs(actual.b - expected.b))) / denominator;
            }

            Array.Sort(errors, 0, count);
            float referenceMean = count > 0 ? (float)(referenceLuminance / count) : 0f;
            float candidateMean = count > 0 ? (float)(candidateLuminance / count) : 0f;
            var metrics = new LightingVerificationMetrics
            {
                runId = runId,
                feature = feature.ToString(),
                rendererMode = rendererMode,
                comparisonMode = "SamePixel",
                octaveStep = octaveStep,
                measuredPixelCount = count,
                referenceMeanLuminance = referenceMean,
                candidateMeanLuminance = candidateMean,
                meanLuminanceRatio = referenceMean > 1.0e-6f
                    ? candidateMean / referenceMean
                    : 0f,
                normalizedRgbErrorP95 = count > 0
                    ? errors[Mathf.Clamp(Mathf.CeilToInt(count * 0.95f) - 1, 0, count - 1)]
                    : float.PositiveInfinity
            };
            metrics.Evaluate();
            return metrics;
        }

        /// <summary>
        /// Mesh上の同じ物理表面点を標準CameraとRadial Cameraへ個別に投影し、
        /// 対応する線形HDR値を比較します。
        /// </summary>
        /// <remarks>
        /// 異なる投影の同一画素は異なる物理点を指します。特に球では、その差が法線、
        /// Fresnel、Reflection Probeの参照方向の差として測定値へ混入します。この比較は
        /// 三角形内の同じbarycentric位置を両画像へ投影し、輪郭2pxを除いて評価します。
        /// </remarks>
        public static LightingVerificationMetrics ComparePhysicalSurface(
            Capture reference,
            Camera referenceCamera,
            Capture candidate,
            Camera candidateCamera,
            Renderer physicalTarget,
            string runId,
            LightingVerificationFeature feature,
            string rendererMode,
            float octaveStep)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (referenceCamera == null) throw new ArgumentNullException(nameof(referenceCamera));
            if (candidateCamera == null) throw new ArgumentNullException(nameof(candidateCamera));
            if (physicalTarget == null) throw new ArgumentNullException(nameof(physicalTarget));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
                throw new ArgumentException("Capture dimensions must match.");

            MeshFilter filter = physicalTarget.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                throw new InvalidOperationException(
                    "Physical surface comparison requires a readable MeshFilter mesh.");

            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            int[] triangles = mesh.triangles;
            if (vertices.Length == 0 || triangles.Length < 3)
                throw new InvalidOperationException("Comparison mesh does not contain triangles.");

            var errors = new float[(triangles.Length / 3) * SurfaceBarycentrics.Length];
            int count = 0;
            double referenceLuminance = 0d;
            double candidateLuminance = 0d;
            Matrix4x4 localToWorld = physicalTarget.transform.localToWorldMatrix;
            Matrix4x4 normalToWorld = localToWorld.inverse.transpose;

            for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
            {
                int index0 = triangles[triangle];
                int index1 = triangles[triangle + 1];
                int index2 = triangles[triangle + 2];
                Vector3 local0 = vertices[index0];
                Vector3 local1 = vertices[index1];
                Vector3 local2 = vertices[index2];
                Vector3 faceNormal = Vector3.Cross(local1 - local0, local2 - local0).normalized;
                Vector3 normal0 = normals.Length == vertices.Length ? normals[index0] : faceNormal;
                Vector3 normal1 = normals.Length == vertices.Length ? normals[index1] : faceNormal;
                Vector3 normal2 = normals.Length == vertices.Length ? normals[index2] : faceNormal;

                for (int sampleIndex = 0; sampleIndex < SurfaceBarycentrics.Length; sampleIndex++)
                {
                    Vector3 barycentric = SurfaceBarycentrics[sampleIndex];
                    Vector3 localPoint = local0 * barycentric.x +
                        local1 * barycentric.y + local2 * barycentric.z;
                    Vector3 localNormal = normal0 * barycentric.x +
                        normal1 * barycentric.y + normal2 * barycentric.z;
                    Vector3 worldPoint = localToWorld.MultiplyPoint3x4(localPoint);
                    Vector3 worldNormal = normalToWorld.MultiplyVector(localNormal).normalized;
                    Vector3 toCamera = referenceCamera.transform.position - worldPoint;
                    if (toCamera.sqrMagnitude <= 1.0e-8f ||
                        Vector3.Dot(worldNormal, toCamera.normalized) < MinimumFrontFacingCosine)
                    {
                        continue;
                    }

                    if (!TryProjectPhysicalPoint(referenceCamera, worldPoint, out Vector3 referenceViewport) ||
                        !TryProjectPhysicalPoint(candidateCamera, worldPoint, out Vector3 candidateViewport) ||
                        !TrySampleInterior(reference, referenceViewport, out Color expected) ||
                        !TrySampleInterior(candidate, candidateViewport, out Color actual) ||
                        !IsFinite(expected) || !IsFinite(actual))
                    {
                        continue;
                    }

                    referenceLuminance += Luminance(expected);
                    candidateLuminance += Luminance(actual);
                    float denominator = Mathf.Max(
                        Mathf.Max(expected.r, Mathf.Max(expected.g, expected.b)), 0.05f);
                    errors[count++] = Mathf.Max(
                        Mathf.Abs(actual.r - expected.r),
                        Mathf.Max(Mathf.Abs(actual.g - expected.g),
                            Mathf.Abs(actual.b - expected.b))) / denominator;
                }
            }

            Array.Sort(errors, 0, count);
            float referenceMean = count > 0 ? (float)(referenceLuminance / count) : 0f;
            float candidateMean = count > 0 ? (float)(candidateLuminance / count) : 0f;
            var metrics = new LightingVerificationMetrics
            {
                runId = runId,
                feature = feature.ToString(),
                rendererMode = rendererMode,
                comparisonMode = "PhysicalSurface",
                octaveStep = octaveStep,
                measuredPixelCount = count,
                measuredSurfaceSampleCount = count,
                referenceMeanLuminance = referenceMean,
                candidateMeanLuminance = candidateMean,
                meanLuminanceRatio = referenceMean > 1.0e-6f
                    ? candidateMean / referenceMean
                    : 0f,
                normalizedRgbErrorP95 = count > 0
                    ? errors[Mathf.Clamp(Mathf.CeilToInt(count * 0.95f) - 1, 0, count - 1)]
                    : float.PositiveInfinity
            };
            metrics.Evaluate();
            return metrics;
        }

        public static void WriteMetrics(
            LightingVerificationMetrics metrics,
            string outputDirectory,
            string stem)
        {
            File.WriteAllText(
                Path.Combine(outputDirectory, stem + "-metrics.json"),
                JsonUtility.ToJson(metrics, true));
        }

        private static bool[] CreateProjectedSphereMask(
            Camera camera,
            Bounds bounds,
            int width,
            int height)
        {
            if (!TryProjectPhysicalPoint(camera, bounds.center, out Vector3 center) ||
                !TryProjectPhysicalPoint(
                    camera,
                    bounds.center + camera.transform.right * bounds.extents.magnitude,
                    out Vector3 edgeX) ||
                !TryProjectPhysicalPoint(
                    camera,
                    bounds.center + camera.transform.up * bounds.extents.magnitude,
                    out Vector3 edgeY))
            {
                return new bool[width * height];
            }
            float radius = Mathf.Max(
                Vector2.Distance(new Vector2(center.x, center.y), new Vector2(edgeX.x, edgeX.y)) * width,
                Vector2.Distance(new Vector2(center.x, center.y), new Vector2(edgeY.x, edgeY.y)) * height);
            radius = Mathf.Max(0f, radius - 2f);
            float centerX = center.x * width;
            float centerY = center.y * height;
            float radiusSquared = radius * radius;
            var mask = new bool[width * height];
            if (center.z <= 0f || radius <= 1f) return mask;

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = x + 0.5f - centerX;
                float dy = y + 0.5f - centerY;
                mask[y * width + x] = dx * dx + dy * dy <= radiusSquared;
            }
            return mask;
        }

        internal static bool TryProjectPhysicalPoint(
            Camera camera, Vector3 physicalWorldPoint, out Vector3 viewportPoint)
        {
            viewportPoint = default;
            if (camera == null) return false;

            Vector3 renderWorldPoint = physicalWorldPoint;
            if (camera.TryGetComponent(out Omni.RadialCamera radial))
            {
                Vector3 relative = physicalWorldPoint - camera.transform.position;
                if (!Omni.Logical.Vector3.TryFromFloat3(
                        new float3(relative.x, relative.y, relative.z),
                        out Omni.Logical.Vector3 logicalRelative) ||
                    !Omni.RadialSettings.FromDriver(radial).TryMap(
                        logicalRelative, out float3 mapped))
                {
                    return false;
                }

                renderWorldPoint = camera.transform.position +
                    new Vector3(mapped.x, mapped.y, mapped.z);
            }

            viewportPoint = camera.WorldToViewportPoint(renderWorldPoint);
            return viewportPoint.z > 0f &&
                float.IsFinite(viewportPoint.x) &&
                float.IsFinite(viewportPoint.y) &&
                float.IsFinite(viewportPoint.z);
        }

        private static bool TrySampleInterior(
            Capture capture, Vector3 viewport, out Color value)
        {
            value = default;
            float pixelX = viewport.x * capture.Width - 0.5f;
            float pixelY = viewport.y * capture.Height - 0.5f;
            int x0 = Mathf.FloorToInt(pixelX);
            int y0 = Mathf.FloorToInt(pixelY);
            int nearestX = Mathf.RoundToInt(pixelX);
            int nearestY = Mathf.RoundToInt(pixelY);
            if (x0 < 0 || y0 < 0 || x0 + 1 >= capture.Width || y0 + 1 >= capture.Height ||
                !IsMaskInterior(capture.Mask, capture.Width, capture.Height, nearestX, nearestY, 2))
            {
                return false;
            }

            float tx = pixelX - x0;
            float ty = pixelY - y0;
            Color bottom = Color.Lerp(
                capture.Pixels[y0 * capture.Width + x0],
                capture.Pixels[y0 * capture.Width + x0 + 1], tx);
            Color top = Color.Lerp(
                capture.Pixels[(y0 + 1) * capture.Width + x0],
                capture.Pixels[(y0 + 1) * capture.Width + x0 + 1], tx);
            value = Color.Lerp(bottom, top, ty);
            return true;
        }

        private static bool IsMaskInterior(
            bool[] mask, int width, int height, int x, int y, int margin)
        {
            if (mask == null || mask.Length != width * height ||
                x - margin < 0 || y - margin < 0 ||
                x + margin >= width || y + margin >= height)
            {
                return false;
            }

            for (int offsetY = -margin; offsetY <= margin; offsetY++)
            for (int offsetX = -margin; offsetX <= margin; offsetX++)
            {
                if (!mask[(y + offsetY) * width + x + offsetX]) return false;
            }
            return true;
        }

        private static void WritePreviewPng(
            Color[] hdrPixels, int width, int height, string path)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            var preview = new Color[hdrPixels.Length];
            for (int i = 0; i < hdrPixels.Length; i++)
            {
                Color value = hdrPixels[i];
                preview[i] = new Color(
                    value.r / (1f + Mathf.Max(0f, value.r)),
                    value.g / (1f + Mathf.Max(0f, value.g)),
                    value.b / (1f + Mathf.Max(0f, value.b)),
                    1f);
            }
            texture.SetPixels(preview);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void WriteMaskPng(bool[] mask, int width, int height, string path)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var pixels = new Color[mask.Length];
            for (int i = 0; i < mask.Length; i++)
                pixels[i] = mask[i] ? Color.white : Color.black;
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static float Luminance(Color value) =>
            0.2126f * value.r + 0.7152f * value.g + 0.0722f * value.b;

        private static bool IsFinite(Color value) =>
            float.IsFinite(value.r) && float.IsFinite(value.g) &&
            float.IsFinite(value.b) && float.IsFinite(value.a);
    }
}
