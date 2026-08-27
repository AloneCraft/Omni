#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 現在表示されているScene Viewを画面ピクセルからPNGへ保存する診断用キャプチャです。
    /// Camera.RenderではScene ViewのOnGUI/GPUグリッドが含まれないため、画面読み取りを使います。
    /// </summary>
    [InitializeOnLoad]
    public static class OmniSceneViewCapture
    {
        private const int SettleUpdates = 2;
        private static SceneView s_SceneView;
        private static string s_OutputPath;
        private static Action<bool, string> s_Completion;
        private static int s_RemainingUpdates;
        private static bool s_Running;

        static OmniSceneViewCapture()
        {
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Abort;
            EditorApplication.quitting += Abort;
        }

        /// <summary>Scene Viewの再描画を待ってから画面ピクセルをPNGへ保存します。</summary>
        public static void Begin(string outputPath, Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException("Scene View captureは既に実行中です。");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("No active Scene View. Open one and give it focus once.");
            }

            s_OutputPath = ValidateOutputPath(outputPath);
            s_SceneView = sceneView;
            s_Completion = completion;
            s_RemainingUpdates = SettleUpdates;
            s_Running = true;
            sceneView.Repaint();
        }

        /// <summary>
        /// 2枚のPNGをRGBAの各channel差分2/255超で比較し、差分率を返します。
        /// Scene Viewの固定カメラ画像回帰で、閾値を超える画素を可視化するための診断用APIです。
        /// </summary>
        public static string Compare(string expectedPath, string actualPath)
        {
            string expected = ValidateOutputPath(expectedPath);
            string actual = ValidateOutputPath(actualPath);
            var expectedImage = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            var actualImage = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!ImageConversion.LoadImage(expectedImage, File.ReadAllBytes(expected), false) ||
                    !ImageConversion.LoadImage(actualImage, File.ReadAllBytes(actual), false))
                {
                    throw new InvalidOperationException("PNGの読み込みに失敗しました。");
                }

                if (expectedImage.width != actualImage.width ||
                    expectedImage.height != actualImage.height)
                {
                    return $"Scene View image compare: pass=false, reason=size, expected={expectedImage.width}x{expectedImage.height}, actual={actualImage.width}x{actualImage.height}";
                }

                Color32[] expectedPixels = expectedImage.GetPixels32();
                Color32[] actualPixels = actualImage.GetPixels32();
                int differentPixels = 0;
                for (int i = 0; i < expectedPixels.Length; i++)
                {
                    if (ChannelDifferenceExceedsTolerance(expectedPixels[i], actualPixels[i]))
                    {
                        differentPixels++;
                    }
                }

                double ratio = expectedPixels.Length > 0
                    ? differentPixels / (double)expectedPixels.Length
                    : 0.0;
                bool pass = ratio <= 0.0001;
                var report = new StringBuilder(256);
                report.Append("Scene View image compare: pass=").Append(pass ? "true" : "false");
                report.Append(", expected=").Append(expectedImage.width).Append('x').Append(expectedImage.height);
                report.Append(", differentPixels=").Append(differentPixels);
                report.Append(", totalPixels=").Append(expectedPixels.Length);
                report.Append(", ratio=").Append(ratio.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                report.Append(", channelTolerance=2/255");
                report.Append(", edgeBandOnly=not-evaluated");
                return report.ToString();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(expectedImage);
                UnityEngine.Object.DestroyImmediate(actualImage);
            }
        }

        private static bool ChannelDifferenceExceedsTolerance(Color32 expected, Color32 actual)
        {
            return Math.Abs(expected.r - actual.r) > 2 ||
                Math.Abs(expected.g - actual.g) > 2 ||
                Math.Abs(expected.b - actual.b) > 2 ||
                Math.Abs(expected.a - actual.a) > 2;
        }
        private static void Tick()
        {
            if (!s_Running)
            {
                return;
            }

            try
            {
                if (s_SceneView == null || s_SceneView.camera == null)
                {
                    Finish(false, "Scene View was closed during capture.");
                    return;
                }

                s_SceneView.Repaint();
                if (s_RemainingUpdates > 0)
                {
                    s_RemainingUpdates--;
                    return;
                }

                CaptureScreenPixels(s_SceneView, s_OutputPath);
                Finish(true, $"Scene View capture saved: {s_OutputPath}");
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static void CaptureScreenPixels(SceneView sceneView, string outputPath)
        {
            Rect window = sceneView.position;
            float scale = Mathf.Max(1.0f, EditorGUIUtility.pixelsPerPoint);
            int width = Mathf.Clamp(Mathf.RoundToInt(window.width * scale), 1, 8192);
            int height = Mathf.Clamp(Mathf.RoundToInt(window.height * scale), 1, 8192);
            Vector2 origin = new(window.x * scale, window.y * scale);
            Color[] pixels = InternalEditorUtility.ReadScreenPixel(origin, width, height);
            if (pixels == null || pixels.Length != width * height)
            {
                throw new InvalidOperationException(
                    $"ReadScreenPixel returned {pixels?.Length ?? 0} pixels; expected {width * height}.");
            }

            var image = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
            {
                name = "Omni Scene View Capture",
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                image.SetPixels(pixels);
                image.Apply(false, false);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                File.WriteAllBytes(outputPath, image.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static string ValidateOutputPath(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new ArgumentException("Scene View PNG出力先が空です。", nameof(outputPath));
            }

            string fullPath = Path.GetFullPath(outputPath.Trim());
            if (!Path.IsPathFullyQualified(fullPath) ||
                !string.Equals(Path.GetExtension(fullPath), ".png", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "Scene View PNG出力先には.pngの絶対パスを指定してください。", nameof(outputPath));
            }

            return fullPath;
        }

        private static void Finish(bool succeeded, string message)
        {
            Action<bool, string> completion = s_Completion;
            ClearState();
            completion?.Invoke(succeeded, message);
        }

        private static void Abort()
        {
            if (s_Running)
            {
                ClearState();
            }
        }

        private static void ClearState()
        {
            s_Running = false;
            s_SceneView = null;
            s_OutputPath = null;
            s_Completion = null;
            s_RemainingUpdates = 0;
        }
    }
}
#endif