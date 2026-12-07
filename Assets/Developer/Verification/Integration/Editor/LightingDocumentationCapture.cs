using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 公開文書（照明の空間をそろえる部品の使い方）に載せる動画と Inspector の画像を撮ります。
    /// 共有の APV と Light Probe の検証 Scene を読むだけで、Scene と資産は保存しません。
    /// </summary>
    public static partial class LightingVerificationSceneBuilder
    {
        private const int DocVideoWidth = 640;
        private const int DocVideoHeight = 360;
        private const int DocVideoFrameRate = 30;
        private const int DocHoldFrames = 30;
        private const int DocMoveFrames = 90;

        /// <summary>検証の比べ撮りと同じ、表示 Root を動かす量です。</summary>
        private static readonly Vector3 DocDisplayRootShift = new Vector3(74f, 364f, -2419f);

        /// <summary>
        /// 表示 Root を動かしながら、APV の部品あり・なしの 2 本の mp4 を書きます。
        /// バッチ実行の入口です。出力先は <c>-docOut &lt;絶対パス&gt;</c> で受け取ります。
        /// </summary>
        public static void CaptureDocumentationVideosBatch()
        {
            int exitCode = 1;
            try
            {
                string output = ReadDocOutArgument();
                Debug.Log("[Omni][DocCapture] " + CaptureDocumentationVideos(output));
                exitCode = 0;
            }
            catch (Exception exception)
            {
                Debug.LogError("[Omni][DocCapture] Video capture failed: " + exception);
            }
            finally
            {
                if (Application.isBatchMode)
                    EditorApplication.Exit(exitCode);
            }
        }

        /// <summary>APV の部品あり・なしの 2 本の mp4 と、最初と最後の静止画を書きます。</summary>
        public static string CaptureDocumentationVideos(string output)
        {
            RequireQuietEditorForDocCapture();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            // Scene を開き直すと、使われなくなった Pipeline 資産は片付けられ、覚えた参照は消えた物になる。
            // そのまま戻すと品質設定に「Pipeline なし」が入るので、パスを覚えて読み直して戻す。
            string previousPipelinePath = AssetDatabase.GetAssetPath(QualitySettings.renderPipeline);
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            Scene scene = default;
            Transform displayRoot = null;
            Vector3 originalLocalPosition = default;
            OmniAdaptiveProbeVolumeSpace space = null;
            bool originalSpaceEnabled = true;
            var summary = new StringBuilder();
            Directory.CreateDirectory(output);
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                PrepareProbePipeline(ApvPipelinePath);
                scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.AdaptiveProbeVolumeScene, OpenSceneMode.Single);
                LightingVerificationController controller = FindDocApvController(scene);
                Renderer witness = controller.StandardWitness;
                if (controller.BakedDataAsset is not ProbeVolumeBakingSet bakingSet ||
                    !bakingSet.HasBakedData())
                {
                    throw new InvalidOperationException("Saved APV cells are required.");
                }

                space = witness.GetComponentInParent<OmniAdaptiveProbeVolumeSpace>();
                if (space == null)
                    throw new InvalidOperationException("The APV witness has no OmniAdaptiveProbeVolumeSpace.");
                displayRoot = space.transform;
                originalLocalPosition = displayRoot.localPosition;
                originalSpaceEnabled = space.enabled;
                Vector3 originOffset = RefreshAndValidateApvSpace(space);
                WarmUpProbeCamera(controller, witness, output, "doc-warmup", true, bakingSet);
                summary.AppendLine("scene=" + LightingVerificationPaths.AdaptiveProbeVolumeScene);
                summary.AppendLine("displayRoot=" + displayRoot.name);
                summary.AppendLine("originWorldOffset=" + originOffset.ToString("R"));
                summary.AppendLine("shift=" + DocDisplayRootShift.ToString("R"));

                RecordDocClip(controller, witness, space, displayRoot, originalLocalPosition,
                    true, Path.Combine(output, "apv-with-space"), summary);
                RecordDocClip(controller, witness, space, displayRoot, originalLocalPosition,
                    false, Path.Combine(output, "apv-without-space"), summary);
                summary.AppendLine("result=passed");
                return "Documentation videos written to " + output;
            }
            catch (Exception exception)
            {
                summary.AppendLine("result=failed");
                summary.AppendLine("failure=" + exception);
                throw;
            }
            finally
            {
                File.WriteAllText(Path.Combine(output, "summary.txt"), summary.ToString(), Encoding.UTF8);
                if (displayRoot != null)
                    displayRoot.localPosition = originalLocalPosition;
                if (space != null)
                {
                    space.enabled = originalSpaceEnabled;
                    if (space.enabled)
                        space.TryRefreshNow(out _);
                }
                if (scene.IsValid() && scene.isLoaded && scene.isDirty)
                    ClearSharedProbeSceneDirtiness(scene);
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                QualitySettings.renderPipeline = string.IsNullOrEmpty(previousPipelinePath)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(previousPipelinePath);
                if (!string.IsNullOrEmpty(previousPipelinePath) && QualitySettings.renderPipeline == null)
                    Debug.LogError("[Omni][DocCapture] Failed to restore the render pipeline: " + previousPipelinePath);
            }
        }

        private static void RecordDocClip(
            LightingVerificationController controller,
            Renderer witness,
            OmniAdaptiveProbeVolumeSpace space,
            Transform displayRoot,
            Vector3 originalLocalPosition,
            bool useSpace,
            string stem,
            StringBuilder summary)
        {
            controller.SelectOmni(false);
            Camera camera = controller.StandardCaptureCamera;
            displayRoot.localPosition = originalLocalPosition;
            space.enabled = true;
            space.TryRefreshNow(out _);
            // 部品なしの動画も、最初は部品ありで APV のデータを読み込ませてから外す。
            space.enabled = useSpace;
            if (useSpace)
                RefreshAndValidateApvSpace(space);

            var attributes = new VideoTrackAttributes
            {
                frameRate = new MediaRational(DocVideoFrameRate),
                width = DocVideoWidth,
                height = DocVideoHeight,
                includeAlpha = false,
                bitRateMode = VideoBitrateMode.Medium
            };
            var target = RenderTexture.GetTemporary(
                DocVideoWidth, DocVideoHeight, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            target.antiAliasing = 1;
            var frame = new Texture2D(DocVideoWidth, DocVideoHeight, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            int totalFrames = DocHoldFrames + DocMoveFrames + DocHoldFrames;
            var centerLuminance = new List<float>(totalFrames);
            try
            {
                camera.targetTexture = target;
                using (var encoder = new MediaEncoder(stem + ".mp4", attributes))
                {
                    for (int index = 0; index < totalFrames; index++)
                    {
                        float t = Mathf.Clamp01((index - DocHoldFrames) / (float)DocMoveFrames);
                        float eased = t * t * (3f - 2f * t);
                        displayRoot.localPosition = originalLocalPosition + DocDisplayRootShift * eased;
                        if (useSpace)
                            RefreshAndValidateApvSpace(space);
                        ProbeReferenceVolume.instance.PerformPendingOperations();
                        camera.Render();
                        RenderTexture.active = target;
                        frame.ReadPixels(new Rect(0, 0, DocVideoWidth, DocVideoHeight), 0, 0);
                        frame.Apply(false);
                        encoder.AddFrame(frame);
                        centerLuminance.Add(MeasureCenterLuminance(frame));
                        if (index == 0)
                            File.WriteAllBytes(stem + "-first.png", frame.EncodeToPNG());
                        if (index == totalFrames - 1)
                            File.WriteAllBytes(stem + "-last.png", frame.EncodeToPNG());
                    }
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(frame);
                displayRoot.localPosition = originalLocalPosition;
                space.enabled = true;
            }

            string name = Path.GetFileName(stem);
            summary.AppendLine($"{name}.frames={totalFrames}");
            summary.AppendLine($"{name}.centerLuminanceFirst={centerLuminance[0]:R}");
            summary.AppendLine($"{name}.centerLuminanceLast={centerLuminance[^1]:R}");
            summary.AppendLine($"{name}.centerLuminanceMin={centerLuminance.Min():R}");
            summary.AppendLine($"{name}.centerLuminanceMax={centerLuminance.Max():R}");
        }

        /// <summary>画面中央 1/4 の平均の明るさです。動画が空でないことの目安にします。</summary>
        private static float MeasureCenterLuminance(Texture2D frame)
        {
            Color32[] pixels = frame.GetPixels32();
            int width = frame.width;
            int height = frame.height;
            double sum = 0.0;
            int count = 0;
            for (int y = height * 3 / 8; y < height * 5 / 8; y++)
            {
                for (int x = width * 3 / 8; x < width * 5 / 8; x++)
                {
                    Color32 c = pixels[y * width + x];
                    sum += (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255.0;
                    count++;
                }
            }
            return count > 0 ? (float)(sum / count) : 0f;
        }

        // ---- Inspector の画像（画面付き Editor だけ） ----

        private static string s_DocInspectorOutput;
        private static int s_DocInspectorStep;
        private static int s_DocInspectorWait;
        private static SceneSetup[] s_DocInspectorPreviousSetup;
        private static GameObject s_DocInspectorTemporary;
        private static readonly StringBuilder s_DocInspectorSummary = new StringBuilder();

        /// <summary>
        /// 画面付き Editor の起動時に <c>-executeMethod</c> で呼び、Inspector の画像を撮ってから Editor を閉じます。
        /// 出力先は <c>-docOut &lt;絶対パス&gt;</c> で受け取ります。Editor の窓は画面の前に出ます。
        /// </summary>
        public static void CaptureDocumentationInspectorAndExit()
        {
            string output = ReadDocOutArgument();
            Directory.CreateDirectory(output);
            // 起動直後のコンパイルなどでスクリプトが読み込み直されると、static の状態と update の登録が消える。
            // 撮影中であることを SessionState に残し、読み込み直しの後は最初からやり直す。
            SessionState.SetString(DocInspectorOutputKey, output);
            SessionState.SetString(DocInspectorDeadlineKey,
                DateTime.UtcNow.AddMinutes(10).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            StartDocInspector();
        }

        private const string DocInspectorOutputKey = "Omni.DocCapture.Inspector.Output";
        private const string DocInspectorDeadlineKey = "Omni.DocCapture.Inspector.DeadlineTicks";

        [InitializeOnLoadMethod]
        private static void ResumeDocInspectorAfterReload()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(DocInspectorOutputKey, string.Empty)))
                EditorApplication.delayCall += StartDocInspector;
        }

        private static void StartDocInspector()
        {
            EditorApplication.update -= DocInspectorTick;
            s_DocInspectorOutput = SessionState.GetString(DocInspectorOutputKey, string.Empty);
            if (string.IsNullOrEmpty(s_DocInspectorOutput))
                return;
            s_DocInspectorStep = 0;
            s_DocInspectorWait = 0;
            s_DocInspectorTemporary = null;
            s_DocInspectorWindow = null;
            s_DocInspectorSummary.AppendLine("start=" + DateTime.Now.ToString("HH:mm:ss"));
            EditorApplication.update += DocInspectorTick;
        }

        private static bool DocInspectorDeadlinePassed()
        {
            return long.TryParse(SessionState.GetString(DocInspectorDeadlineKey, "0"),
                       System.Globalization.NumberStyles.Integer,
                       System.Globalization.CultureInfo.InvariantCulture, out long ticks) &&
                   DateTime.UtcNow.Ticks > ticks;
        }

        private static void DocInspectorTick()
        {
            if (DocInspectorDeadlinePassed())
            {
                s_DocInspectorSummary.AppendLine("failure=deadline of 10 minutes passed at step " + s_DocInspectorStep);
                Debug.LogError("[Omni][DocCapture] Inspector capture did not finish within 10 minutes.");
                FinishDocInspector(1);
                return;
            }

            if (s_DocInspectorWait > 0)
            {
                s_DocInspectorWait--;
                RepaintInspectors();
                return;
            }

            try
            {
                switch (s_DocInspectorStep)
                {
                    case 0:
                        // 窓が後ろにあると Unity は取り込み（isUpdating）を先送りするので、それは待たない。
                        if (EditorApplication.isCompiling)
                            return;
                        // 読み込み直しの前に途中まで進んでいた場合、見本 Scene には一時的な物が残っている。
                        // 保存しない変更なので、印だけ消して開き直す。
                        Scene current = SceneManager.GetActiveScene();
                        if (current.IsValid() && current.isDirty &&
                            current.path == LightingVerificationPaths.AdaptiveProbeVolumeScene)
                            ClearSharedProbeSceneDirtiness(current);
                        RequireQuietEditorForDocCapture();
                        s_DocInspectorPreviousSetup = EditorSceneManager.GetSceneManagerSetup();
                        Scene scene = EditorSceneManager.OpenScene(
                            LightingVerificationPaths.AdaptiveProbeVolumeScene, OpenSceneMode.Single);
                        LightingVerificationController controller = FindDocApvController(scene);
                        OmniAdaptiveProbeVolumeSpace space = controller.StandardWitness
                            .GetComponentInParent<OmniAdaptiveProbeVolumeSpace>();
                        Selection.activeGameObject = space.gameObject;
                        EditorGUIUtility.PingObject(space.gameObject);
                        PrepareInspectorWindow();
                        Advance(90);
                        break;
                    case 1:
                        CaptureInspector("inspector-display-root.png");
                        ClickInspectorButton(OmniLightProbeSpaceValidateButtonName);
                        Advance(60);
                        break;
                    case 2:
                        CaptureInspector("inspector-validate.png");
                        Scene active = SceneManager.GetActiveScene();
                        s_DocInspectorTemporary = new GameObject("Display Root");
                        SceneManager.MoveGameObjectToScene(s_DocInspectorTemporary, active);
                        s_DocInspectorTemporary.AddComponent<OmniLightProbeSpace>();
                        Selection.activeGameObject = s_DocInspectorTemporary;
                        Advance(60);
                        break;
                    case 3:
                        CaptureInspector("inspector-add-light-probe-space.png");
                        ClickInspectorButton(OmniLightProbeSpaceValidateButtonName);
                        Advance(60);
                        break;
                    case 4:
                        CaptureInspector("inspector-add-light-probe-space-validate.png");
                        FinishDocInspector(0);
                        break;
                }
            }
            catch (Exception exception)
            {
                s_DocInspectorSummary.AppendLine("failure=" + exception);
                Debug.LogError("[Omni][DocCapture] Inspector capture failed: " + exception);
                FinishDocInspector(1);
            }
        }

        /// <summary>OmniLightProbeSpaceEditor の Validate ボタンの名前です（Core の Editor と同じ値）。</summary>
        private const string OmniLightProbeSpaceValidateButtonName = "omni-light-probe-space-validate";

        private static void Advance(int waitFrames)
        {
            s_DocInspectorStep++;
            s_DocInspectorWait = waitFrames;
        }

        private static void FinishDocInspector(int exitCode)
        {
            EditorApplication.update -= DocInspectorTick;
            SessionState.EraseString(DocInspectorOutputKey);
            SessionState.EraseString(DocInspectorDeadlineKey);
            try
            {
                if (s_DocInspectorTemporary != null)
                    UnityEngine.Object.DestroyImmediate(s_DocInspectorTemporary);
                Scene active = SceneManager.GetActiveScene();
                if (active.IsValid() && active.isDirty)
                    ClearSharedProbeSceneDirtiness(active);
                if (s_DocInspectorPreviousSetup != null && s_DocInspectorPreviousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(s_DocInspectorPreviousSetup);
            }
            finally
            {
                s_DocInspectorSummary.AppendLine("result=" + (exitCode == 0 ? "passed" : "failed"));
                File.WriteAllText(Path.Combine(s_DocInspectorOutput, "inspector-summary.txt"),
                    s_DocInspectorSummary.ToString(), Encoding.UTF8);
                EditorApplication.Exit(exitCode);
            }
        }

        private static EditorWindow s_DocInspectorWindow;

        /// <summary>撮影専用に、決まった大きさの独立した Inspector の窓を開きます。</summary>
        private static EditorWindow FindInspectorWindow()
        {
            if (s_DocInspectorWindow != null)
                return s_DocInspectorWindow;
            Type inspectorType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            if (inspectorType == null)
                throw new InvalidOperationException("UnityEditor.InspectorWindow was not found.");
            var window = (EditorWindow)ScriptableObject.CreateInstance(inspectorType);
            window.Show();
            window.position = new Rect(80f, 80f, 440f, 760f);
            s_DocInspectorWindow = window;
            return window;
        }

        private static void PrepareInspectorWindow()
        {
            EditorWindow inspector = FindInspectorWindow();
            inspector.Repaint();
        }

        private static void RepaintInspectors()
        {
            if (s_DocInspectorWindow != null)
                s_DocInspectorWindow.Repaint();
        }

        private static void ClickInspectorButton(string buttonName)
        {
            EditorWindow inspector = FindInspectorWindow();
            Button button = inspector.rootVisualElement.Q<Button>(buttonName);
            if (button == null)
                throw new InvalidOperationException("Inspector button was not found: " + buttonName);
            using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = button;
                button.SendEvent(submit);
            }
        }

        /// <summary>
        /// 画面に映っている Inspector の窓を読みます。窓の上に別のアプリの窓があると、それが写るので、
        /// Unity の窓が前にある間だけ使います。
        /// </summary>
        /// <remarks>
        /// 内部の GUIView.GrabPixels を使う撮り方は、Unity 6000.6.8f1 の DirectX 12 で
        /// GfxDeviceD3D12Base::GrabIntoRenderTexture の中で異常終了した（2026-11-17）ので使わない。
        /// </remarks>
        private static void CaptureInspector(string fileName)
        {
            EditorWindow inspector = FindInspectorWindow();
            Rect position = inspector.position;
            float scale = EditorGUIUtility.pixelsPerPoint;
            int width = Mathf.RoundToInt(position.width * scale);
            int height = Mathf.RoundToInt(position.height * scale);
            Color[] pixels = UnityEditorInternal.InternalEditorUtility.ReadScreenPixel(
                position.position * scale, width, height);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                texture.SetPixels(pixels);
                texture.Apply(false);
                File.WriteAllBytes(Path.Combine(s_DocInspectorOutput, fileName), texture.EncodeToPNG());
                s_DocInspectorSummary.AppendLine(
                    $"{fileName}: window={position}, pixelsPerPoint={scale:R}, size={width}x{height}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        // ---- 共通 ----

        private static string ReadDocOutArgument()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, "-docOut");
            if (index < 0 || index + 1 >= arguments.Length || !Path.IsPathRooted(arguments[index + 1]))
                throw new ArgumentException("-docOut <absolute directory> is required.");
            return arguments[index + 1];
        }

        private static void RequireQuietEditorForDocCapture()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || Lightmapping.isRunning ||
                AdaptiveProbeVolumes.isRunning)
            {
                throw new InvalidOperationException(
                    "Stop Play Mode, compilation and lighting bakes before documentation capture.");
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (loaded.IsValid() && loaded.isLoaded && loaded.isDirty)
                    throw new InvalidOperationException("Refusing to replace a dirty Scene: " + loaded.path);
            }
        }

        private static LightingVerificationController FindDocApvController(Scene scene)
        {
            LightingVerificationController[] controllers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                .Where(item => item.Feature == LightingVerificationFeature.AdaptiveProbeVolumes)
                .ToArray();
            if (controllers.Length != 1 || controllers[0].StandardWitness == null ||
                controllers[0].StandardCaptureCamera == null)
            {
                throw new InvalidOperationException(
                    "Expected exactly one APV verification controller with a witness and camera.");
            }
            return controllers[0];
        }
    }
}
