using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>同じ描画で得た URP 深度と、CPU が測った光線の交点を比較します。</summary>
    [Serializable]
    internal sealed class ComparisonAxisDepth
    {
        private const double D24Maximum = 16777215.0;
        // D24 の丸めに加え、GPU の float 写像と投影で生じる差を許容します。
        private const double ToleranceInD24Steps = 64;

        [Serializable]
        internal struct Sample
        {
            public int X, Y;
            public double CpuEyeDepth, ExpectedRawDepth, GpuRawDepth, ErrorInD24Steps;
        }

        public string Outcome, Detail;
        public bool ReversedZ, ExpectedClear;
        public double MaximumErrorInD24Steps;
        public Sample[] Samples;

        internal static ComparisonAxisDepth Unavailable(string reason) =>
            new ComparisonAxisDepth { Outcome = "Unavailable", Detail = reason, Samples = Array.Empty<Sample>() };

        internal static ComparisonAxisDepth Measure(Camera camera, Matrix4x4 projection, RenderTexture texture,
            double[] cpuDepth, bool expectClipped)
        {
            int width = texture.width, height = texture.height;
            if (cpuDepth.Length != width * height || projection.m32 == 0f)
                return Unavailable("CPU の画素寸法か、描画時の透視投影が得られませんでした。");
            var readback = AsyncGPUReadback.Request(texture, 0);
            readback.WaitForCompletion();
            if (readback.hasError)
                return Unavailable("URP 深度の GPU 読み戻しに失敗しました。");
            var pixels = readback.GetData<Vector4>();
            if (pixels.Length != cpuDepth.Length)
                return Unavailable("URP 深度の画素寸法が一致しません。");

            bool reversed = SystemInfo.usesReversedZBuffer;
            bool openGlClip = SystemInfo.graphicsDeviceType is GraphicsDeviceType.OpenGLCore or GraphicsDeviceType.OpenGLES3;
            var radial = camera.GetComponent<RadialCamera>();
            double logScale = radial != null ? radial.EffectiveLog2ViewScale : 0;
            double tangent = Math.Tan(camera.fieldOfView * Math.PI / 360.0);
            var samples = new List<Sample>(9);
            var result = new ComparisonAxisDepth { ReversedZ = reversed, ExpectedClear = expectClipped };
            int minX = width, maxX = -1, minY = height, maxY = -1;
            for (int pixel = 0; pixel < cpuDepth.Length; pixel++)
            {
                if (!double.IsFinite(cpuDepth[pixel]) || cpuDepth[pixel] <= 0) continue;
                int x = pixel % width, y = pixel / width;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
            if (maxX < 0) return Unavailable("CPU のメッシュ深度がありません。");
            int centerX = (minX + maxX + 1) / 2, centerY = (minY + maxY + 1) / 2;
            for (int y = Math.Max(0, centerY - 1); y <= Math.Min(height - 1, centerY + 1); y++)
            for (int x = Math.Max(0, centerX - 1); x <= Math.Min(width - 1, centerX + 1); x++)
            {
                int pixel = y * width + x;
                double eye = cpuDepth[pixel];
                if (!double.IsFinite(eye) || eye <= 0) continue;
                // 標準 Near を横切る場合、CPU が見た手前面の背後は測定対象外です。
                if (!expectClipped && radial == null && (eye < camera.nearClipPlane || eye > camera.farClipPlane))
                    continue;

                double expected = reversed ? 0 : 1;
                if (!expectClipped)
                {
                    double projectedEye = eye;
                    if (radial != null)
                    {
                        double rayX = (2.0 * (x + 0.5) - width) * tangent / height;
                        double rayY = (2.0 * (y + 0.5) - height) * tangent / height;
                        double rayLength = Math.Sqrt(1 + rayX * rayX + rayY * rayY);
                        projectedEye = Math.Log(1 + eye * rayLength * Math.Pow(2, logScale), 2) / rayLength;
                    }
                    expected = (-projection.m22 * projectedEye + projection.m23) /
                        (-projection.m32 * projectedEye + projection.m33);
                    if (openGlClip) expected = expected * 0.5 + 0.5;
                    expected = Math.Clamp(expected, 0, 1);
                }

                float gpu = pixels[pixel].x;
                if (!double.IsFinite(expected) || !float.IsFinite(gpu) || gpu < 0 || gpu > 1)
                    return Unavailable("投影から求めた深度か、GPU が返した深度が有効範囲外です。");
                double error = Math.Abs(gpu - expected) * D24Maximum;
                result.MaximumErrorInD24Steps = Math.Max(result.MaximumErrorInD24Steps, error);
                samples.Add(new Sample
                {
                    X = x, Y = y, CpuEyeDepth = eye, ExpectedRawDepth = expected,
                    GpuRawDepth = gpu, ErrorInD24Steps = error
                });
            }
            result.Samples = samples.ToArray();
            result.Outcome = samples.Count == 0 ? "Unavailable" :
                result.MaximumErrorInD24Steps <= ToleranceInD24Steps ? "Passed" : "Failed";
            result.Detail = samples.Count == 0 ? "対象の中心に比較できる CPU のメッシュ深度がありません。" :
                FormattableString.Invariant($"中心{samples.Count}画素の最大誤差 {result.MaximumErrorInD24Steps:F2} D24 段階（許容 {ToleranceInD24Steps}）。");
            return result;
        }
    }
}
