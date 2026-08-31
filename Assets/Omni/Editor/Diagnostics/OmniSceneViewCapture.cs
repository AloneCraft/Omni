#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 対象Scene Viewカメラの実GPUカラー出力をPNGへ保存する診断用キャプチャです。
    /// OS画面座標は使用しないため、別ウィンドウが前面でも誤った画像を成功扱いしません。
    /// </summary>
    [InitializeOnLoad]
    public static class OmniSceneViewCapture
    {
        private const int SettleUpdates = 2;
        private const int GpuReadbackDelayUpdates = 1;
        private const int MaximumRenderCompletionUpdates = 8;

        private static SceneView s_SceneView;
        private static string s_OutputPath;
        private static Action<bool, string> s_Completion;
        private static RenderTexture s_RenderTarget;
        private static int s_RemainingUpdates;
        private static int s_ReadbackDelay;
        private static int s_RenderCompletionUpdates;
        private static bool s_RenderRequested;
        private static bool s_SubmitScheduled;
        private static bool s_FrameRendered;
        private static bool s_Running;
        private static bool s_InsideTick;
        private static Action<bool, string> s_PendingCompletion;
        private static bool s_PendingCompletionSucceeded;
        private static string s_PendingCompletionMessage;

        static OmniSceneViewCapture()
        {
            EditorApplication.update += Tick;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            AssemblyReloadEvents.beforeAssemblyReload += Abort;
            EditorApplication.quitting += Abort;
        }

        /// <summary>Scene Viewの再描画を待ち、対象カメラのGPU出力をPNGへ保存します。</summary>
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
            s_ReadbackDelay = 0;
            s_RenderCompletionUpdates = 0;
            s_RenderRequested = false;
            s_SubmitScheduled = false;
            s_FrameRendered = false;
            s_Running = true;
            EnsureRenderTarget(sceneView.camera);
            sceneView.Repaint();
        }

        /// <summary>完了callbackより先にCapture所有権が解放される契約のテスト境界です。</summary>
        internal static Action<bool, string> ReleaseCompletionForTesting(
            Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "Cannot start a completion contract test while capture is running.");
            }

            s_Running = true;
            s_Completion = completion;
            return ReleaseCompletion();
        }

        internal static bool IsRunningForTesting => s_Running;

        internal static string DescribeStateForTesting() =>
            $"running={s_Running}, insideTick={s_InsideTick}, " +
            $"remaining={s_RemainingUpdates}, readbackDelay={s_ReadbackDelay}, " +
            $"renderCompletionUpdates={s_RenderCompletionUpdates}, " +
            $"renderRequested={s_RenderRequested}, submitScheduled={s_SubmitScheduled}, " +
            $"frameRendered={s_FrameRendered}, pendingCompletion={s_PendingCompletion != null}, " +
            $"sceneView={s_SceneView?.titleContent?.text ?? "<null>"}, " +
            $"camera={s_SceneView?.camera?.GetEntityId() ?? 0}, target={s_OutputPath ?? "<null>"}";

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
                InvokePendingCompletionOutsideCaptureCatch();
                return;
            }

            s_InsideTick = true;
            try
            {
                if (s_SceneView == null || s_SceneView.camera == null)
                {
                    Finish(false, "Scene View was closed during capture.");
                    return;
                }

                EnsureRenderTarget(s_SceneView.camera);
                s_SceneView.Repaint();
                if (s_RemainingUpdates > 0)
                {
                    s_RemainingUpdates--;
                    return;
                }

                if (!s_RenderRequested)
                {
                    if (!s_SubmitScheduled)
                    {
                        s_SubmitScheduled = true;
                        EditorApplication.delayCall -= SubmitPendingRenderRequest;
                        EditorApplication.delayCall += SubmitPendingRenderRequest;
                    }
                    return;
                }

                if (!s_FrameRendered)
                {
                    s_RenderCompletionUpdates++;
                    if (s_RenderCompletionUpdates > MaximumRenderCompletionUpdates)
                    {
                        Finish(
                            false,
                            "URP render request did not complete for the target Scene View camera.");
                    }
                    return;
                }

                if (s_ReadbackDelay > 0)
                {
                    s_ReadbackDelay--;
                    return;
                }

                CaptureGpuPixels(s_RenderTarget, s_OutputPath);
                Finish(true, $"Scene View GPU capture saved: {s_OutputPath}");
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
            finally
            {
                s_InsideTick = false;
                InvokePendingCompletionOutsideCaptureCatch();
            }
        }

        private static void SubmitPendingRenderRequest()
        {
            EditorApplication.delayCall -= SubmitPendingRenderRequest;
            s_SubmitScheduled = false;
            if (!s_Running || s_RenderRequested || s_SceneView == null ||
                s_SceneView.camera == null || s_RenderTarget == null)
            {
                return;
            }

            try
            {
                s_RenderRequested = true;
                SubmitRenderRequest(s_SceneView.camera, s_RenderTarget);
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static void OnEndCameraRendering(
            ScriptableRenderContext context,
            Camera camera)
        {
            if (!s_Running || !s_RenderRequested || s_FrameRendered ||
                s_SceneView == null || camera == null ||
                !ReferenceEquals(camera, s_SceneView.camera) ||
                s_RenderTarget == null)
            {
                return;
            }

            // SubmitRenderRequestで指定した正確なScene Viewカメラの完了だけを受けます。
            s_FrameRendered = true;
            s_ReadbackDelay = GpuReadbackDelayUpdates;
        }

        private static void SubmitRenderRequest(
            Camera camera,
            RenderTexture destination)
        {
            if (camera == null || destination == null || !destination.IsCreated())
            {
                throw new InvalidOperationException("Scene View GPU capture target is unavailable.");
            }

            var request = new UniversalRenderPipeline.SingleCameraRequest
            {
                destination = destination,
            };
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
            {
                throw new InvalidOperationException(
                    "The active render pipeline does not support SingleCameraRequest.");
            }

            // Unity 6の正式SRP経路を通すためbegin/endCameraRenderingとBRG callbackも発火します。
            // Camera.RenderやOS/backbuffer読出しへのfallbackは、偽の成功を作るため行いません。
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                // URPのSingleCameraRequestはdestinationに加え、Camera自身のtargetも
                // 同じRTへ揃える必要があります。同期requestの間だけ設定して即時復元します。
                camera.targetTexture = destination;
                RenderPipeline.SubmitRenderRequest(camera, request);
            }
            finally
            {
                camera.targetTexture = previousTarget;
            }
        }

        private static void EnsureRenderTarget(Camera camera)
        {
            int width = Mathf.Clamp(camera.pixelWidth, 1, 8192);
            int height = Mathf.Clamp(camera.pixelHeight, 1, 8192);
            if (s_RenderTarget != null &&
                s_RenderTarget.width == width &&
                s_RenderTarget.height == height)
            {
                return;
            }

            ReleaseRenderTarget();
            s_RenderTarget = new RenderTexture(
                width,
                height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Default)
            {
                name = nameof(OmniSceneViewCapture),
                hideFlags = HideFlags.HideAndDontSave,
            };
            s_RenderTarget.Create();
            s_RenderRequested = false;
            s_SubmitScheduled = false;
            EditorApplication.delayCall -= SubmitPendingRenderRequest;
            s_FrameRendered = false;
            s_ReadbackDelay = 0;
        }

        private static void CaptureGpuPixels(RenderTexture source, string outputPath)
        {
            if (source == null || !source.IsCreated())
            {
                throw new InvalidOperationException("Scene View GPU capture target is unavailable.");
            }

            var image = new Texture2D(
                source.width,
                source.height,
                TextureFormat.RGBA32,
                false,
                false)
            {
                name = nameof(OmniSceneViewCapture),
                hideFlags = HideFlags.HideAndDontSave,
            };
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = source;
                image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                image.Apply(false, false);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                File.WriteAllBytes(outputPath, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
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
            Action<bool, string> completion = ReleaseCompletion();
            if (completion == null)
            {
                return;
            }

            // Tickのtry/catch内で利用者callbackを実行すると、callback例外をCapture失敗と
            // 誤認して二度目のFinishへ入り、既に解放したcallbackが通知されないまま呼出側が
            // timeoutします。Tick内ならfinallyまで保留し、Capture自身のcatchを抜けてから
            // 同じEditor update内で一度だけ通知します。別delayCallへ預けないため通知を失いません。
            if (s_InsideTick)
            {
                s_PendingCompletion = completion;
                s_PendingCompletionSucceeded = succeeded;
                s_PendingCompletionMessage = message;
                return;
            }

            completion(succeeded, message);
        }

        private static void InvokePendingCompletionOutsideCaptureCatch()
        {
            Action<bool, string> completion = s_PendingCompletion;
            if (completion == null)
            {
                return;
            }

            bool succeeded = s_PendingCompletionSucceeded;
            string message = s_PendingCompletionMessage;
            s_PendingCompletion = null;
            s_PendingCompletionSucceeded = false;
            s_PendingCompletionMessage = null;
            completion(succeeded, message);
        }

        private static Action<bool, string> ReleaseCompletion()
        {
            Action<bool, string> completion = s_Completion;
            ClearState();
            return completion;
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
            s_ReadbackDelay = 0;
            s_RenderCompletionUpdates = 0;
            s_RenderRequested = false;
            s_SubmitScheduled = false;
            s_FrameRendered = false;
            EditorApplication.delayCall -= SubmitPendingRenderRequest;
            ReleaseRenderTarget();
        }

        private static void ReleaseRenderTarget()
        {
            if (s_RenderTarget == null)
            {
                return;
            }

            s_RenderTarget.Release();
            UnityEngine.Object.DestroyImmediate(s_RenderTarget);
            s_RenderTarget = null;
        }
    }
}
#endif
