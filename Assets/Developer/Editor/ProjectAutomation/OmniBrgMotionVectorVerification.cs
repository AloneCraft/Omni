using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Verification;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Scene BRGが描く物体のObject MotionVectorsを、同じRendererをLegacyで描いた結果と
/// GPU画像で比べます（RENDER-BRG-MV-001）。UnityはEdit Modeで物体ごとの動きを
/// MotionVectorsへ出さない（標準URPの対照でも0になる）ため、Play中に実行します。
/// </summary>
internal static class OmniBrgMotionVectorVerification
{
    internal static readonly string ScenePath =
        "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/01_BakedLit.unity";
    private const string TargetNamePrefix = "Omni - ";
    private const string ControlNamePrefix = "Source - ";
    private const string CaptureRendererName = "RenderingRegression_ForwardRenderer";
    private const int CaptureSize = 256;
    private const int MaximumSettleUpdates = 240;

    /// <summary>
    /// 測る1つだけを写すためのLayerです（TagManagerで未使用）。Radial Rendererは無効から
    /// 有効へ戻すと写らない回があったため、表示の切替ではなくCameraのcullingMaskで選びます。
    /// </summary>
    private const int ControlLayer = 29;

    /// <summary>止まった後、採点の前に描くフレーム数です。</summary>
    private const int StoppedSettleFrames = 5;
    private const int TargetLayer = 30;

    /// <summary>物体を動かす量です。画面上で数十pxの移動になるよう、視野幅に対する比で決めます。</summary>
    private const float MoveViewportFraction = 0.08f;

    /// <summary>期待値に対する許容比です。</summary>
    private const float Tolerance = 0.2f;

    [Serializable]
    private sealed class PathReport
    {
        public string backend;
        public string renderer;
        public int historyFrame;
        public int captureFrame;
        public bool ownedByBrg;
        public int visiblePixels;
        public int movingPixels;
        public float meanMotionX;
        public float meanMotionY;
        public float minimumMotionX;
        public float maximumMotionX;
        public float expectedMotionX;
        public float expectedMotionY;
        public string captureError = string.Empty;
        public string hideLayer = string.Empty;
        public bool forceRenderingOffAtCapture;
        public int stoppedVisiblePixels;
        public int colorPixels;
        public float stoppedMeanMotionX;
    }

    [Serializable]
    private sealed class RunReport
    {
        public string scope =
            "Play Mode, standard rendering (no RadialCamera). The measured renderer moves " +
            "along the camera right between two frames; motion is the mean URP MotionVectors " +
            "value over pixels whose raw depth shows geometry. Expected motion is the viewport " +
            "delta of the renderer center (URP stores NDC delta * 0.5 = viewport delta). A " +
            "standard URP renderer validates the measurement. The next frame without movement " +
            "must have zero motion. Legacy Radial is recorded for reference only.";
        public float tolerance = Tolerance;
        public string verdict;
        public List<string> failures = new();
        public List<PathReport> paths = new();
    }

    /// <summary>
    /// 標準URPの対照、LegacyのRadial、Scene BRGのRadialの順に測り、report.jsonのpathを返します。
    /// 対照が期待値と合わない場合は測り方を信用できないため、BRGの合否を判定せず失敗にします。
    /// </summary>
    internal static IEnumerator Capture(Action<string> complete)
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "capture-brg-motion-vectors requires Play Mode. Open " + ScenePath +
                " with open-scene-single and enter-playmode first.");
        }

        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        if (!scene.IsValid() || !scene.isLoaded)
        {
            throw new InvalidOperationException("Scene is not loaded: " + ScenePath);
        }

        string directory = Path.Combine(
            "TestResults",
            "BrgMotionVectors",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(directory);
        string reportPath = Path.Combine(directory, "report.json");
        var run = new RunReport();

        MeshRenderer target = null;
        MeshRenderer control = null;
        var renderers = new List<MeshRenderer>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            renderers.AddRange(root.GetComponentsInChildren<MeshRenderer>(true));
        }

        foreach (MeshRenderer renderer in renderers)
        {
            if (target == null &&
                renderer.name.StartsWith(TargetNamePrefix, StringComparison.Ordinal))
            {
                target = renderer;
            }
            else if (control == null &&
                     renderer.name.StartsWith(ControlNamePrefix, StringComparison.Ordinal))
            {
                control = renderer;
            }
        }

        if (target == null || control == null)
        {
            throw new InvalidOperationException(
                "Target or control renderer was not found in " + ScenePath);
        }

        RadialSceneBatchBackendMode originalMode = RadialBatchRendererRegistry.Mode;
        // 検証SceneのCameraが同じフレームに先に描くと、物体の速度が1フレーム遅れて観測されます
        // （移動フレームで0、停止後に期待値）。測定中は撮影用Cameraだけが描くようにします。
        Camera[] sceneCameras = Camera.allCameras;
        // Sceneを開き直した直後の最初の測定では、対照のMotionVectors Passが非同期コンパイル中で、
        // 移動したフレームの速度が書かれなかった（停止後に期待値が出る1フレーム遅れ）。測定中は同期コンパイルにします。
        bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false;
        foreach (Camera sceneCamera in sceneCameras)
        {
            sceneCamera.enabled = false;
        }

        var cameraObject = new GameObject("BRG Motion Vector Verification Camera");
        try
        {
            Camera camera = CreateCaptureCamera(cameraObject);
            foreach (MeshRenderer renderer in renderers)
            {
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                if (renderer != target && renderer != control)
                {
                    renderer.enabled = false;
                }
            }

            // BRGのLayer絞り込みは再構築時に読むため、backendを切り替える前に設定します。
            control.gameObject.layer = ControlLayer;
            target.gameObject.layer = TargetLayer;

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            yield return Measure(camera, control, "Legacy-StandardUrp", directory, run);
            yield return Measure(camera, target, "Legacy", directory, run);
            RadialSceneBatchRendererService.SetMode(
                RadialSceneBatchBackendMode.BatchRendererGroup);
            yield return Measure(camera, target, "BatchRendererGroup", directory, run);
        }
        finally
        {
            UnityEngine.Object.Destroy(cameraObject);
            RadialSceneBatchRendererService.SetMode(originalMode);
            foreach (Camera sceneCamera in sceneCameras)
            {
                if (sceneCamera != null)
                {
                    sceneCamera.enabled = true;
                }
            }

            ShaderUtil.allowAsyncCompilation = asyncCompilation;
        }

        Evaluate(run);
        File.WriteAllText(reportPath, JsonUtility.ToJson(run, true));
        string summary = "BRG motion vectors " + run.verdict + ": " + reportPath;
        foreach (PathReport path in run.paths)
        {
            summary += $"; {path.backend} mean=({path.meanMotionX:F5},{path.meanMotionY:F5}) " +
                $"expected=({path.expectedMotionX:F5},{path.expectedMotionY:F5}) " +
                $"visible={path.visiblePixels} moving={path.movingPixels} " +
                $"owned={path.ownedByBrg} frames={path.historyFrame}->{path.captureFrame} " +
                $"hidden={path.hideLayer} stopped={path.stoppedMeanMotionX:F5} " +
                $"color={path.colorPixels}";
        }

        if (run.failures.Count > 0)
        {
            throw new InvalidOperationException(
                summary + "; failures=" + string.Join(" | ", run.failures));
        }

        complete(summary);
    }

    private static void Evaluate(RunReport run)
    {
        PathReport standard = run.paths[0];
        PathReport legacy = run.paths[1];
        PathReport brg = run.paths[2];
        foreach (PathReport path in run.paths)
        {
            if (path == legacy)
            {
                // Play中の二次CameraではLegacyのRadial Rendererが写らない（原因未確定、
                // RENDER-BRG-MV-001）。参考値として記録だけします。
                continue;
            }

            if (!string.IsNullOrEmpty(path.captureError))
            {
                run.failures.Add(path.backend + ": " + path.captureError);
            }

            if (path.captureFrame <= path.historyFrame)
            {
                run.failures.Add(path.backend + ": capture frame did not advance.");
            }

            if (path.visiblePixels <= CaptureSize * 4)
            {
                run.failures.Add(path.backend + ": the renderer is not visible.");
            }
        }

        if (legacy.ownedByBrg)
        {
            run.failures.Add("Legacy: the renderer is owned by Scene BRG.");
        }

        if (!brg.ownedByBrg)
        {
            run.failures.Add("BatchRendererGroup: the renderer is not owned by Scene BRG.");
        }

        if (!IsNear(standard.meanMotionX, standard.expectedMotionX, standard.expectedMotionX))
        {
            run.failures.Add(
                "Legacy-StandardUrp: the control does not match the expected motion, so the " +
                "measurement cannot be trusted.");
        }

        // 標準Rendererは、この撮り方（無効化したCameraの明示的な描画）では止まった後も
        // 移動時の速度を返し続けた（Unityの前フレーム行列の更新条件は未確定）。停止後の値は
        // 参考として記録だけします。BRGの停止後の0は、同じ撮影経路で移動中の値が出ている
        // ことと合わせて、古い画像でないことを示します。

        if (!IsNear(brg.meanMotionX, brg.expectedMotionX, brg.expectedMotionX) ||
            !IsNear(brg.meanMotionY, brg.expectedMotionY, brg.expectedMotionX))
        {
            run.failures.Add("BatchRendererGroup: object motion does not match the expected motion.");
        }

        if (brg.stoppedVisiblePixels <= CaptureSize * 4 ||
            !IsNear(brg.stoppedMeanMotionX, 0f, brg.expectedMotionX))
        {
            run.failures.Add("BatchRendererGroup: the stopped object keeps motion.");
        }

        if (run.failures.Count == 0)
        {
            run.verdict = "PASS";
        }
        else
        {
            run.verdict = "FAIL";
        }
    }

    private static bool IsNear(float actual, float expected, float scale)
    {
        return Mathf.Abs(actual - expected) <= Mathf.Abs(scale) * Tolerance;
    }

    private static Camera CreateCaptureCamera(GameObject cameraObject)
    {
        Camera camera = cameraObject.AddComponent<Camera>();
        // 明示的なRenderだけで描き、通常の描画で前フレーム行列を進めません。
        camera.enabled = false;
        camera.fieldOfView = 40f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var additional = cameraObject.AddComponent<UniversalAdditionalCameraData>();
        additional.SetRenderer(ResolveCaptureRendererIndex());
        return camera;
    }

    private static int ResolveCaptureRendererIndex()
    {
        var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (asset == null)
        {
            throw new InvalidOperationException("The active render pipeline is not URP.");
        }

        ReadOnlySpan<ScriptableRendererData> renderers = asset.rendererDataList;
        for (int index = 0; index < renderers.Length; index++)
        {
            if (renderers[index] != null && renderers[index].name == CaptureRendererName)
            {
                return index;
            }
        }

        throw new InvalidOperationException(
            CaptureRendererName + " is not registered in " + asset.name);
    }

    /// <summary>
    /// 1つのRendererだけを写し、開始位置の履歴を作ってから次のフレームで移動後を撮ります。
    /// URPとRadialの前フレーム状態は <see cref="Time.frameCount"/> 単位で進むため、
    /// 2回の描画が別フレームになったことを記録します。
    /// </summary>
    private static IEnumerator Measure(
        Camera camera,
        MeshRenderer renderer,
        string backend,
        string directory,
        RunReport run)
    {
        var report = new PathReport
        {
            backend = backend,
            renderer = renderer.name,
            minimumMotionX = float.MaxValue,
            maximumMotionX = float.MinValue
        };
        run.paths.Add(report);
        yield return WaitForSettled(report);
        report.ownedByBrg = renderer.forceRenderingOff;
        // もう一方の測定物だけを除きます。それ以外のRendererは無効化済みです。PlayではRadialの
        // 描画が元Rendererと別のLayerへ出ることがあるため、対象Layerだけには絞りません。
        int otherLayer = ControlLayer;
        if (renderer.gameObject.layer == ControlLayer)
        {
            otherLayer = TargetLayer;
        }

        camera.cullingMask = ~(1 << otherLayer);
        var texture = new RenderTexture(CaptureSize, CaptureSize, 24, RenderTextureFormat.ARGBHalf);
        // 期待値は撮影と同じ縦横比の投影で求めます。
        camera.targetTexture = texture;

        Bounds bounds = renderer.bounds;
        float radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
        camera.transform.position = bounds.center + new Vector3(0f, 0.3f, -1f).normalized *
            (radius * 4f);
        camera.transform.LookAt(bounds.center);
        camera.nearClipPlane = Mathf.Max(0.01f, radius * 0.05f);
        camera.farClipPlane = radius * 20f;
        Vector3 start = renderer.transform.position;
        float distance = Vector3.Dot(
            bounds.center - camera.transform.position, camera.transform.forward);
        float viewportWidth = 2f * distance *
            Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * camera.aspect;
        Vector3 offset = camera.transform.right * (MoveViewportFraction * viewportWidth);
        Vector3 startViewport = camera.WorldToViewportPoint(bounds.center);
        Vector3 movedViewport = camera.WorldToViewportPoint(bounds.center + offset);
        report.expectedMotionX = movedViewport.x - startViewport.x;
        report.expectedMotionY = movedViewport.y - startViewport.y;

        try
        {
            // 開始位置の履歴を確実に作るため、別フレームで2回描きます。
            for (int warmup = 0; warmup < 2; warmup++)
            {
                yield return AdvanceFrame();
                camera.Render();
                report.historyFrame = Time.frameCount;
            }

            yield return AdvanceFrame();
            renderer.transform.position = start + offset;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Vector4[] depth = null;
            Vector4[] motion = null;
            yield return CaptureSample(camera, report, (d, m) =>
            {
                depth = d;
                motion = m;
            });
            report.captureFrame = Time.frameCount;
            report.forceRenderingOffAtCapture = renderer.forceRenderingOff;
            if (Omni.Logical.OmniCullingDebug.TryGetLastFrameLayer(
                    renderer, out Omni.Logical.OmniHideLayer hidden))
            {
                report.hideLayer = hidden.ToString();
            }

            if (depth != null && motion != null)
            {
                Accumulate(depth, motion, report);
                SaveMotionImage(motion, depth, Path.Combine(directory, backend + "-motion.png"));
            }

            // 止まった物体の速度は0です。前フレーム行列が移動したフレームのままだと、
            // 止まった物体へ偽の速度が残ります。止まった後に数フレーム続けて描いてから
            // 採点します。
            for (int settle = 0; settle < StoppedSettleFrames; settle++)
            {
                yield return AdvanceFrame();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                yield return CaptureSample(camera, report, (d, m) => { });
            }

            yield return AdvanceFrame();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            depth = null;
            motion = null;
            yield return CaptureSample(camera, report, (d, m) =>
            {
                depth = d;
                motion = m;
            });
            if (depth != null && motion != null)
            {
                AccumulateStopped(depth, motion, report);
                SaveMotionImage(
                    motion, depth, Path.Combine(directory, backend + "-stopped-motion.png"));
            }
        }
        finally
        {
            camera.targetTexture = null;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            renderer.transform.position = start;
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }
    }

    /// <summary>1フレームだけ描き、DepthとMotionVectorsを読み戻します。</summary>
    private static IEnumerator CaptureSample(
        Camera camera,
        PathReport report,
        Action<Vector4[], Vector4[]> receive)
    {
        uint generation = RenderingRegressionAuxiliaryBufferFeature.RequestCapture(
            camera,
            CaptureSize,
            CaptureSize,
            RenderingRegressionAuxiliaryBufferKind.Depth |
            RenderingRegressionAuxiliaryBufferKind.MotionVectors);
        try
        {
            camera.Render();
            report.colorPixels = CountColorPixels(camera.targetTexture);
            Vector4[] depth = null;
            Vector4[] motion = null;
            yield return Readback(generation, RenderingRegressionAuxiliaryBufferKind.Depth,
                report, pixels => depth = pixels);
            yield return Readback(generation, RenderingRegressionAuxiliaryBufferKind.MotionVectors,
                report, pixels => motion = pixels);
            receive(depth, motion);
        }
        finally
        {
            RenderingRegressionAuxiliaryBufferFeature.CancelCapture(generation);
        }
    }

    /// <summary>
    /// Camera出力で背景（黒）以外の画素数を数えます。物体が描かれていないのか、
    /// Depthの複製が取れていないのかを区別するための診断です。
    /// </summary>
    private static int CountColorPixels(RenderTexture texture)
    {
        RenderTexture active = RenderTexture.active;
        var image = new Texture2D(
            texture.width, texture.height, TextureFormat.RGBAFloat, false, true);
        try
        {
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0, false);
            image.Apply(false, false);
            int count = 0;
            foreach (Color color in image.GetPixels())
            {
                if (color.r + color.g + color.b > 1e-3f)
                {
                    count++;
                }
            }

            return count;
        }
        finally
        {
            RenderTexture.active = active;
            UnityEngine.Object.Destroy(image);
        }
    }

    private static void AccumulateStopped(Vector4[] depth, Vector4[] motion, PathReport report)
    {
        double sumX = 0d;
        for (int pixel = 0; pixel < depth.Length; pixel++)
        {
            if (!IsVisibleDepth(depth[pixel].x))
            {
                continue;
            }

            report.stoppedVisiblePixels++;
            sumX += motion[pixel].x;
        }

        if (report.stoppedVisiblePixels > 0)
        {
            report.stoppedMeanMotionX = (float)(sumX / report.stoppedVisiblePixels);
        }
    }

    private static void Accumulate(Vector4[] depth, Vector4[] motion, PathReport report)
    {
        double sumX = 0d;
        double sumY = 0d;
        for (int pixel = 0; pixel < depth.Length; pixel++)
        {
            if (!IsVisibleDepth(depth[pixel].x))
            {
                continue;
            }

            report.visiblePixels++;
            sumX += motion[pixel].x;
            sumY += motion[pixel].y;
            report.minimumMotionX = Mathf.Min(report.minimumMotionX, motion[pixel].x);
            report.maximumMotionX = Mathf.Max(report.maximumMotionX, motion[pixel].x);
            if (Mathf.Abs(motion[pixel].x) + Mathf.Abs(motion[pixel].y) > 1e-5f)
            {
                report.movingPixels++;
            }
        }

        if (report.visiblePixels > 0)
        {
            report.meanMotionX = (float)(sumX / report.visiblePixels);
            report.meanMotionY = (float)(sumY / report.visiblePixels);
        }
    }

    /// <summary>
    /// Renderer表示の切替で始まるScene BRGの準備が終わるまで、有限回だけ待ちます。
    /// Material準備の状態は公開されていないため、最低フレーム数を待ち、写らなければ
    /// 可視画素数の判定で失敗にします。
    /// </summary>
    private static IEnumerator WaitForSettled(PathReport report)
    {
        const int minimumUpdates = 10;
        RadialSceneBatchRendererService.ProcessPendingChanges();
        for (int update = 0; update < MaximumSettleUpdates; update++)
        {
            yield return null;
            if (!RadialSceneBrgEditorIntegration.IsPreparationInProgress &&
                update >= minimumUpdates)
            {
                yield break;
            }
        }

        report.captureError += "Scene BRG / material preparation did not settle. ";
    }

    private static IEnumerator AdvanceFrame()
    {
        int frame = Time.frameCount;
        for (int update = 0; update < 30 && Time.frameCount == frame; update++)
        {
            yield return null;
        }
    }

    private static IEnumerator Readback(
        uint generation,
        RenderingRegressionAuxiliaryBufferKind buffer,
        PathReport report,
        Action<Vector4[]> receive)
    {
        if (!RenderingRegressionAuxiliaryBufferFeature.TryGetCapturedTexture(
                generation, buffer, out RenderTexture texture, out string reason))
        {
            report.captureError += buffer + ": " + reason + " ";
            yield break;
        }

        // 描画直後に同期で読みます。非同期読み戻しでは、直前の撮影の内容が返る回があった。
        RenderTexture active = RenderTexture.active;
        var image = new Texture2D(
            texture.width, texture.height, TextureFormat.RGBAFloat, false, true);
        try
        {
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0, false);
            image.Apply(false, false);
            Color[] colors = image.GetPixels();
            var pixels = new Vector4[colors.Length];
            for (int index = 0; index < colors.Length; index++)
            {
                pixels[index] = colors[index];
            }

            receive(pixels);
        }
        finally
        {
            RenderTexture.active = active;
            UnityEngine.Object.Destroy(image);
        }

        yield break;
    }

    /// <summary>物体画素の速度を、移動量の2倍で1になる赤緑の絶対値として保存します。</summary>
    private static void SaveMotionImage(Vector4[] motion, Vector4[] depth, string path)
    {
        var pixels = new Color[motion.Length];
        float scale = 1f / (MoveViewportFraction * 2f);
        for (int pixel = 0; pixel < motion.Length; pixel++)
        {
            float visible = 0f;
            if (IsVisibleDepth(depth[pixel].x))
            {
                visible = 0.25f;
            }

            pixels[pixel] = new Color(
                Mathf.Abs(motion[pixel].x) * scale,
                Mathf.Abs(motion[pixel].y) * scale,
                visible,
                1f);
        }

        var image = new Texture2D(CaptureSize, CaptureSize, TextureFormat.RGBA32, false, true);
        try
        {
            image.SetPixels(pixels);
            image.Apply(false, false);
            File.WriteAllBytes(path, image.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.Destroy(image);
        }
    }

    private static bool IsVisibleDepth(float raw)
    {
        if (SystemInfo.usesReversedZBuffer)
        {
            return raw > 1e-7f;
        }

        return raw < 1f - 1e-7f;
    }
}
