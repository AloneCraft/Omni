using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>接続済みの比較画面と同じカメラ・深度形式で3列を撮影し、採点に使う画素を返します。</summary>
    internal sealed class ComparisonCapture
    {
        internal int Width => DistanceComparisonPresentation.ColumnWidth;
        internal int Height => DistanceComparisonPresentation.ColumnHeight;
        internal Color32[] Standard { get; private set; }
        internal Color32[] Logarithmic { get; private set; }
        internal Color32[] Reference { get; private set; }
        internal int CpuHits { get; private set; }
        internal string CpuNotes { get; private set; }
        internal (ComparisonImageMetrics.InteriorColor StandardLogarithmic, ComparisonImageMetrics.InteriorColor StandardCpu,
            ComparisonImageMetrics.InteriorColor LogarithmicCpu) InteriorColors { get; private set; }
        internal Color32 Background { get; private set; }
        internal GraphicsFormat DepthFormat { get; private set; }
        // Camera.Render を2回呼ぶ経過時間です。GPU 単独の処理時間や画像の読み戻しは含みません。
        internal double StandardRenderMilliseconds { get; private set; }
        internal double LogarithmicRenderMilliseconds { get; private set; }
        internal double ReferenceRenderMilliseconds { get; private set; }
        internal double CpuTraceMilliseconds { get; private set; }
        internal ComparisonAxisDepth StandardDepth { get; private set; }
        internal ComparisonAxisDepth LogarithmicDepth { get; private set; }

        internal static GraphicsFormat RequireDepthFormat(DistanceComparisonPresentation presentation)
        {
            GraphicsFormat depth = presentation.ComparisonDepthFormat;
            if (!SystemInfo.IsFormatSupported(depth, GraphicsFormatUsage.Render))
                throw new InvalidOperationException("比較の撮影には指定深度形式が必要です: " + depth);
            return depth;
        }

        /// <summary>メインスレッドで3列を描画し、各列と結合画像の PNG を保存します。</summary>
        internal static ComparisonCapture Take(DistanceComparisonPresentation presentation, string directory, bool measureDepth = false)
        {
            var capture = new ComparisonCapture
            {
                DepthFormat = RequireDepthFormat(presentation),
                Background = presentation.StandardCamera.backgroundColor,
            };
            Directory.CreateDirectory(directory);

            var view = presentation.ReferenceView;
            var timer = Stopwatch.StartNew();
            var cpuImage = view.RenderNow(capture.Width, capture.Height, measureDepth);
            capture.CpuHits = cpuImage.HitPixels;
            capture.CpuTraceMilliseconds = timer.Elapsed.TotalMilliseconds;
            capture.CpuNotes = view.LastNotes;
            File.WriteAllText(Path.Combine(directory, "cpu-reference-notes.txt"), capture.CpuNotes);

            capture.Standard = capture.Render(presentation.StandardCamera, Path.Combine(directory, "standard.png"),
                out double standardTime, out var standardDepth, cpuImage.MeshDepth, presentation.Sample.ExpectStandardClipped);
            capture.Logarithmic = capture.Render(presentation.LogarithmicCamera, Path.Combine(directory, "logarithmic.png"),
                out double logarithmicTime, out var logarithmicDepth, cpuImage.MeshDepth);
            capture.Reference = capture.Render(view.GetComponent<Camera>(), Path.Combine(directory, "cpu-reference.png"),
                out double referenceTime, out _);
            capture.StandardDepth = standardDepth;
            capture.LogarithmicDepth = logarithmicDepth;
            capture.StandardRenderMilliseconds = standardTime;
            capture.LogarithmicRenderMilliseconds = logarithmicTime;
            capture.ReferenceRenderMilliseconds = referenceTime;
            capture.SaveStrip(directory);
            capture.SaveDifference(Path.Combine(directory, "difference.png"));
            capture.InteriorColors = ComparisonImageMetrics.WriteReport(directory, capture.Width, capture.Height, capture.Background,
                capture.Standard, capture.Logarithmic, capture.Reference);
            return capture;
        }

        internal static ComparisonCapture TakeWithoutRealtimeShadows(DistanceComparisonPresentation presentation, string directory)
        {
            var standard = presentation.StandardCamera.GetUniversalAdditionalCameraData();
            var logarithmic = presentation.LogarithmicCamera.GetUniversalAdditionalCameraData();
            bool previousStandard = standard.renderShadows;
            bool previousLogarithmic = logarithmic.renderShadows;
            bool previousVirtual = OmniVirtualShadowsFeature.SuppressForComparison;
            try
            {
                standard.renderShadows = false;
                logarithmic.renderShadows = false;
                if (presentation.Sample.VirtualShadows != null) OmniVirtualShadowsFeature.SuppressForComparison = true;
                return Take(presentation, directory);
            }
            finally
            {
                standard.renderShadows = previousStandard;
                logarithmic.renderShadows = previousLogarithmic;
                OmniVirtualShadowsFeature.SuppressForComparison = previousVirtual;
            }
        }

        private Color32[] Render(Camera camera, string path, out double renderMilliseconds,
            out ComparisonAxisDepth depth, double[] cpuDepth = null, bool expectClipped = false)
        {
            RenderTexture target = camera.targetTexture;
            if (target == null || target.width != Width || target.height != Height || target.depthStencilFormat != DepthFormat)
                throw new InvalidOperationException("画面と同じ比較用 RenderTexture がありません: " + camera.name);
            var timer = Stopwatch.StartNew();
            camera.Render();
            depth = null;
            if (cpuDepth == null)
            {
                camera.Render();
                renderMilliseconds = timer.Elapsed.TotalMilliseconds;
            }
            else
            {
                const RenderingRegressionAuxiliaryBufferKind buffer = RenderingRegressionAuxiliaryBufferKind.Depth;
                uint generation = RenderingRegressionAuxiliaryBufferFeature.RequestCapture(camera, Width, Height, buffer);
                Matrix4x4 projection = default;
                var cameraId = camera.GetEntityId();
                bool isRadial = camera.TryGetComponent<RadialCamera>(out _);
                RadialViewRegistry.TryGetLatest(cameraId, out var previousView);
                void RecordProjection(ScriptableRenderContext _, Camera rendering)
                {
                    if (rendering != camera) return;
                    if (!isRadial)
                    {
                        projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
                        return;
                    }
                    // URP の物理投影と Radial shader の深度投影は分かれる場合があります。
                    // Radial は投影を分ける前の写像済み Near/Far をビューへ公開します。
                    if (RadialViewRegistry.TryGetLatest(cameraId, out var view) &&
                        view.FrameRevision != previousView.FrameRevision && view.IsRadialActive && view.IsEyeAtWarpCenter)
                    {
                        var mapped = Matrix4x4.Perspective(camera.fieldOfView, Width / (float)Height,
                            view.RenderNearClip, view.RenderFarClip);
                        projection = GL.GetGPUProjectionMatrix(mapped, true);
                    }
                }
                RenderPipelineManager.beginCameraRendering += RecordProjection;
                try
                {
                    camera.Render();
                    renderMilliseconds = timer.Elapsed.TotalMilliseconds;
                    depth = RenderingRegressionAuxiliaryBufferFeature.TryGetCapturedTexture(generation, buffer, out var texture, out string reason)
                        ? ComparisonAxisDepth.Measure(camera, projection, texture, cpuDepth, expectClipped)
                        : ComparisonAxisDepth.Unavailable(reason);
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= RecordProjection;
                    RenderingRegressionAuxiliaryBufferFeature.CancelCapture(generation);
                }
            }
            Color32[] result = Read(target, out byte[] png);
            File.WriteAllBytes(path, png);
            return result;
        }


        /// <summary>撮影用 RenderTexture の画素を読み、同じ内容の PNG を作成します。</summary>
        internal static Color32[] Read(RenderTexture target, out byte[] png, bool flipVertically = false)
        {
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply(false, false);
                Color32[] colors = pixels.GetPixels32();
                if (flipVertically)
                {
                    for (int y = 0; y < target.height / 2; y++)
                    {
                        int top = y * target.width;
                        int bottom = (target.height - y - 1) * target.width;
                        for (int x = 0; x < target.width; x++)
                            (colors[top + x], colors[bottom + x]) = (colors[bottom + x], colors[top + x]);
                    }
                    pixels.SetPixels32(colors);
                }
                png = pixels.EncodeToPNG();
                return colors;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(pixels);
            }
        }

        private void SaveStrip(string directory) =>
            SaveStrip(Path.Combine(directory, "comparison.png"), new[] { Standard, Logarithmic, Reference });

        /// <summary>RGB 差を4倍して、標準・対数、標準・CPU、対数・CPU の順に保存します。</summary>
        private void SaveDifference(string path)
        {
            Color32[] Difference(Color32[] left, Color32[] right)
            {
                byte Delta(byte a, byte b) => (byte)Math.Min(255, 4 * Math.Abs(a - b));
                var result = new Color32[left.Length];
                for (int i = 0; i < left.Length; i++)
                    result[i] = new Color32(Delta(left[i].r, right[i].r), Delta(left[i].g, right[i].g),
                        Delta(left[i].b, right[i].b), 255);
                return result;
            }
            SaveStrip(path, new[] { Difference(Standard, Logarithmic), Difference(Standard, Reference),
                Difference(Logarithmic, Reference) });
        }

        private void SaveStrip(string path, Color32[][] columns)
        {
            int fullWidth = Width * columns.Length;
            var strip = new Texture2D(fullWidth, Height, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[fullWidth * Height];
                for (int index = 0; index < columns.Length; index++)
                for (int row = 0; row < Height; row++)
                    Array.Copy(columns[index], row * Width, pixels, row * fullWidth + index * Width, Width);
                strip.SetPixels32(pixels);
                strip.Apply(false, false);
                File.WriteAllBytes(path, strip.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(strip);
            }
        }
    }
}
