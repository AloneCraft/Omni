using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification
{
    /// <summary>
    /// 検証Playerで各Sceneの現行状態を基準カメラから撮影し、最後に自動終了します。
    /// コマンドライン引数がない通常再生では何もしません。
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class DepthVerificationPlayerCapture : MonoBehaviour
    {
        private const string OutputArgument = "--omni-verification-output=";
        private const int Width = 640;
        private const int Height = 360;

        [SerializeField] private DepthVerificationController controller;

        /// <summary>Scene生成器が同じSceneのControllerを配線します。</summary>
        public void Configure(DepthVerificationController value)
        {
            controller = value;
        }

        private IEnumerator Start()
        {
            string outputDirectory = GetOutputDirectory();
            if (string.IsNullOrEmpty(outputDirectory) || controller == null ||
                controller.ReferenceCamera == null)
            {
                yield break;
            }

            Directory.CreateDirectory(outputDirectory);
            for (int frame = 0; frame < 4; frame++)
            {
                yield return null;
            }
            controller.ApplyConfiguration();
            yield return new WaitForEndOfFrame();

            string imagePath = Path.Combine(
                outputDirectory,
                controller.SceneId + "-player-reference.png");
            Color32[] pixels = Capture(controller.ReferenceCamera, imagePath);
            int targetPixels = CountNonBackground(
                pixels,
                (Color32)controller.ReferenceCamera.backgroundColor);
            File.AppendAllText(
                Path.Combine(outputDirectory, "player-results.log"),
                controller.SceneId + "; scene=" + SceneManager.GetActiveScene().path +
                "; stage=" + controller.Stage +
                "; curve=" + controller.CurveCondition +
                "; subdivisions=" + controller.Subdivisions +
                "; triangles=" + controller.CountVisibleTriangles() +
                "; targetPixels=" + targetPixels +
                "; image=" + imagePath + Environment.NewLine);

            int next = SceneManager.GetActiveScene().buildIndex + 1;
            if (next < SceneManager.sceneCountInBuildSettings)
            {
                yield return SceneManager.LoadSceneAsync(next, LoadSceneMode.Single);
                yield break;
            }

            File.WriteAllText(
                Path.Combine(outputDirectory, "player-complete.txt"),
                "unityVersion=" + Application.unityVersion + Environment.NewLine +
                "graphicsDevice=" + SystemInfo.graphicsDeviceType + Environment.NewLine +
                "platform=" + Application.platform + Environment.NewLine +
                "completedUtc=" + DateTime.UtcNow.ToString("O") + Environment.NewLine);
            Application.Quit(0);
        }

        private static string GetOutputDirectory()
        {
            foreach (string argument in Environment.GetCommandLineArgs())
            {
                if (argument.StartsWith(OutputArgument, StringComparison.Ordinal))
                {
                    return argument.Substring(OutputArgument.Length).Trim('"');
                }
            }
            return string.Empty;
        }

        private static Color32[] Capture(Camera camera, string path)
        {
            var renderTexture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                texture.Apply(false, false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return texture.GetPixels32();
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                renderTexture.Release();
                Destroy(renderTexture);
                Destroy(texture);
            }
        }

        private static int CountNonBackground(Color32[] pixels, Color32 background)
        {
            int count = 0;
            foreach (Color32 pixel in pixels)
            {
                int difference = Mathf.Abs(pixel.r - background.r) +
                                 Mathf.Abs(pixel.g - background.g) +
                                 Mathf.Abs(pixel.b - background.b);
                if (difference > 24)
                {
                    count++;
                }
            }
            return count;
        }
    }
}