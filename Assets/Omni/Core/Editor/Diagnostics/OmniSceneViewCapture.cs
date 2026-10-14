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

        /// <summary>
        /// 上位Verifierが先に失敗・timeoutした場合、callbackを再入させずcapture所有権を解放します。
        /// </summary>
        internal static void CancelWithoutCallback()
        {
            if (s_Running)
            {
                ClearState();
            }
        }

        internal static string DescribeStateForTesting() =>
            $"running={s_Running}, insideTick={s_InsideTick}, " +
            $"remaining={s_RemainingUpdates}, readbackDelay={s_ReadbackDelay}, " +
            $"renderCompletionUpdates={s_RenderCompletionUpdates}, " +
            $"renderRequested={s_RenderRequested}, " +
            $"frameRendered={s_FrameRendered}, pendingCompletion={s_PendingCompletion != null}, " +
            $"sceneView={s_SceneView?.titleContent?.text ?? "<null>"}, " +
            $"camera={s_SceneView?.camera?.GetEntityId() ?? EntityId.None}, target={s_OutputPath ?? "<null>"}";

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

                return CompareImages(expectedImage, actualImage, null, out _);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(expectedImage);
                UnityEngine.Object.DestroyImmediate(actualImage);
            }
        }

        /// <summary>
        /// <see cref="Compare"/> に、比較の対象を示す mask を加えた比較型の観測です。mask は expected・actual と同じ
        /// 大きさの PNG で、RGB の最大が 128 以上の画素（白）を対象とします。差分率は mask の中の画素だけで数えます
        /// （mask の中の画素数に対する、RGBA のいずれかが 2/255 を超えて違う画素の割合が 0.01% 以下なら合格）。
        /// 前提は比較の参照（expected）だけで判定します。mask が空（<see cref="OmniObservationReason.ForegroundPixelsZero"/>）
        /// か、expected の mask の中がすべて背景色（<see cref="OmniObservationReason.BackgroundOnly"/>）なら、比較する
        /// 対象が無いので計測の合否によらず Unavailable です。背景色は expected の mask の外で最も多い色（mask の外が
        /// 無ければ画像全体で最も多い色）です。actual の mask の中が背景だけになったこと（対象が描画されない）は前提の
        /// 崩れではなく計測の結果なので、差分のとおり Failed になります（補足に actual の背景以外の画素数を載せます）。
        /// </summary>
        /// <param name="expectedPath">期待画像の PNG の絶対パスです。</param>
        /// <param name="actualPath">実際の画像の PNG の絶対パスです。</param>
        /// <param name="targetMaskPath">比較の対象の mask の PNG の絶対パスです。</param>
        /// <returns>本文（detail）に比較の結果を持つ観測の報告です。</returns>
        /// <exception cref="InvalidOperationException">PNG を読めない、または mask の大きさが画像と違う場合。</exception>
        public static OmniObservationReport CompareWithTargetMask(
            string expectedPath, string actualPath, string targetMaskPath)
        {
            const string observer = "compare-sceneview";
            string expected = ValidateOutputPath(expectedPath);
            string actual = ValidateOutputPath(actualPath);
            string mask = ValidateOutputPath(targetMaskPath);
            var expectedImage = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            var actualImage = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            var maskImage = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!ImageConversion.LoadImage(expectedImage, File.ReadAllBytes(expected), false) ||
                    !ImageConversion.LoadImage(actualImage, File.ReadAllBytes(actual), false) ||
                    !ImageConversion.LoadImage(maskImage, File.ReadAllBytes(mask), false))
                {
                    throw new InvalidOperationException("PNGの読み込みに失敗しました。");
                }
                if (maskImage.width != expectedImage.width || maskImage.height != expectedImage.height)
                {
                    throw new InvalidOperationException(
                        $"mask の大きさ {maskImage.width}x{maskImage.height} が expected の " +
                        $"{expectedImage.width}x{expectedImage.height} と違います。");
                }

                byte[] targetMask = BuildTargetMask(maskImage.GetPixels32());
                string comparison = CompareImages(expectedImage, actualImage, targetMask, out bool pass);
                Color32[] expectedPixels = expectedImage.GetPixels32();
                Color32 background = ResolveBackgroundColour(expectedPixels, targetMask);
                OmniObservationReport expectedEvidence = OmniObservationPreconditions.EvaluateImage(
                    observer,
                    OmniObservationPreconditions.MeasureImage(
                        expectedPixels, targetMask, background, BackgroundChannelThreshold),
                    1);
                string actualEvidence = actualImage.width == maskImage.width &&
                    actualImage.height == maskImage.height
                    ? OmniObservationPreconditions.MeasureImage(
                        actualImage.GetPixels32(), targetMask, background, BackgroundChannelThreshold)
                        .nonBackgroundPixels.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "not-measured";
                OmniObservationReport report = OmniObservationPreconditions.Combine(
                    expectedEvidence, pass, comparison);
                if (report.Outcome == OmniObservationOutcome.Unavailable)
                {
                    report.detail = comparison + "; " + report.detail;
                }
                report.detail += string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    ", background={0}:{1}:{2}, actualNonBackgroundInMask={3}",
                    background.r,
                    background.g,
                    background.b,
                    actualEvidence);
                return report;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(expectedImage);
                UnityEngine.Object.DestroyImmediate(actualImage);
                UnityEngine.Object.DestroyImmediate(maskImage);
            }
        }

        // 背景色と RGB のいずれかが比較の許容（2/255）を超えて違う画素を、背景以外と数えます。
        private const int BackgroundChannelThreshold = 3;

        // targetMask が null なら全画素、あれば mask の中の画素だけを数え、その画素数に対する差分率で判定します。
        private static string CompareImages(
            Texture2D expectedImage, Texture2D actualImage, byte[] targetMask, out bool pass)
        {
            if (expectedImage.width != actualImage.width ||
                expectedImage.height != actualImage.height)
            {
                pass = false;
                return $"Scene View image compare: pass=false, reason=size, expected={expectedImage.width}x{expectedImage.height}, actual={actualImage.width}x{actualImage.height}";
            }

            Color32[] expectedPixels = expectedImage.GetPixels32();
            Color32[] actualPixels = actualImage.GetPixels32();
            int differentPixels = 0;
            int comparedPixels = 0;
            for (int i = 0; i < expectedPixels.Length; i++)
            {
                if (targetMask != null && targetMask[i] == 0)
                {
                    continue;
                }

                comparedPixels++;
                if (ChannelDifferenceExceedsTolerance(expectedPixels[i], actualPixels[i]))
                {
                    differentPixels++;
                }
            }

            double ratio = comparedPixels > 0
                ? differentPixels / (double)comparedPixels
                : 0.0;
            pass = ratio <= 0.0001;
            var report = new StringBuilder(256);
            report.Append("Scene View image compare: pass=").Append(pass ? "true" : "false");
            report.Append(", expected=").Append(expectedImage.width).Append('x').Append(expectedImage.height);
            report.Append(", differentPixels=").Append(differentPixels);
            report.Append(targetMask != null ? ", maskPixels=" : ", totalPixels=").Append(comparedPixels);
            report.Append(", ratio=").Append(ratio.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            report.Append(", channelTolerance=2/255");
            report.Append(", edgeBandOnly=not-evaluated");
            return report.ToString();
        }

        private static byte[] BuildTargetMask(Color32[] maskPixels)
        {
            var mask = new byte[maskPixels.Length];
            for (int index = 0; index < maskPixels.Length; index++)
            {
                Color32 pixel = maskPixels[index];
                mask[index] = (byte)(Math.Max(pixel.r, Math.Max(pixel.g, pixel.b)) >= 128 ? 1 : 0);
            }

            return mask;
        }

        /// <summary>mask の外（無ければ画像全体）で最も多い RGB を背景色として返します。</summary>
        internal static Color32 ResolveBackgroundColour(Color32[] pixels, byte[] targetMask)
        {
            System.Collections.Generic.Dictionary<int, int> counts =
                CountColours(pixels, targetMask, includeTargets: false);
            if (counts.Count == 0)
            {
                counts = CountColours(pixels, targetMask, includeTargets: true);
            }

            int bestKey = 0;
            int bestCount = -1;
            foreach (System.Collections.Generic.KeyValuePair<int, int> pair in counts)
            {
                if (pair.Value > bestCount || (pair.Value == bestCount && pair.Key < bestKey))
                {
                    bestKey = pair.Key;
                    bestCount = pair.Value;
                }
            }

            return new Color32((byte)(bestKey >> 16), (byte)(bestKey >> 8), (byte)bestKey, 255);
        }

        private static System.Collections.Generic.Dictionary<int, int> CountColours(
            Color32[] pixels, byte[] targetMask, bool includeTargets)
        {
            var counts = new System.Collections.Generic.Dictionary<int, int>();
            for (int index = 0; index < pixels.Length; index++)
            {
                if (!includeTargets && targetMask != null && targetMask[index] != 0)
                {
                    continue;
                }

                Color32 pixel = pixels[index];
                int key = (pixel.r << 16) | (pixel.g << 8) | pixel.b;
                counts.TryGetValue(key, out int count);
                counts[key] = count + 1;
            }

            return counts;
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
                    // SingleCameraRequestは同期APIです。次のdelayCallへ再延期すると、
                    // Scene View更新が続く環境でcallbackが飢餓し、request未提出のまま
                    // 上位Verifierだけがtimeoutします。同じEditor updateから直接提出します。
                    s_RenderRequested = true;
                    SubmitRenderRequest(s_SceneView.camera, s_RenderTarget);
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
            MarkRenderRequestCompleted();
        }

        private static void MarkRenderRequestCompleted()
        {
            if (!s_Running || !s_RenderRequested || s_FrameRendered)
            {
                return;
            }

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
                // Unity 6のURP render requestは同期処理です。endCameraRenderingが
                // Orthographic Scene Viewで通知されない場合も、正常return時点でRTは完成済みです。
                MarkRenderRequestCompleted();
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
            s_FrameRendered = false;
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
