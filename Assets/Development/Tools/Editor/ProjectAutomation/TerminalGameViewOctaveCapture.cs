using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Omni;
using Omni.BatchRendering;
using Omni.Verification;
using ViewSnapshot = Omni.Rendering.Radial.ViewSnapshot;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Terminal の現在の MainCamera と元材質を維持し、自然な Game View の .01→1→.01 を保存します。
/// Editor 更新を跨ぐ既存の診断方式に合わせ、UniTask や明示的 RenderRequest は使用しません。
/// </summary>
internal static class TerminalGameViewOctaveCapture
{
    private static CaptureSession active;

    /// <summary>既存の Game View の描画を待ちます。完了通知の bool は撮影の成立であり、模様不変の合否ではありません。</summary>
    /// <param name="completed">成功フラグと結果 JSON パス／失敗理由を受け取る通知。null は受け付けません。</param>
    /// <param name="shadowControl">true の場合は通常3枚の後、全Lightの影なし3枚、元の影設定3枚を追加します。</param>
    /// <param name="floorProof">true の場合は自然Game Viewの3段階を観測pass OFF/ONで撮り、床IDと本描画Depthを照合します。</param>
    internal static void Begin(Action<bool, string> completed, bool shadowControl = false, bool floorProof = false)
    {
        if (completed == null) throw new ArgumentNullException(nameof(completed));
        if (shadowControl && floorProof) throw new ArgumentException("Shadow control and floor proof are separate diagnostics.");
        if (active != null) throw new InvalidOperationException("A natural Game View capture is already running.");
        active = new CaptureSession(completed, shadowControl, floorProof);
        try { active.Start(); }
        catch (Exception exception) { active?.Finish(false, exception.ToString()); }
    }

    /// <summary>
    /// 失敗した影対照が所有してdirty化したLightだけを元のclean状態へ戻します。
    /// 旧Runは元シリアライズJSONのHashを記録していないため、完全同一性は証明せず結果へ明記します。
    /// </summary>
    /// <param name="reportPath">TerminalNaturalGameViewの失敗Runのcapture-report.json。</param>
    /// <returns>実行前後の照合を記録した同Run内のJSONパス。</returns>
    internal static string RestoreOwnedLightDirty(string reportPath)
    {
        if (active != null || EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling || EditorApplication.isUpdating)
            throw new InvalidOperationException("Light dirty recovery requires an idle Edit Mode.");
        string root = Path.GetFullPath(Path.Combine("TestResults", "TerminalNaturalGameView")) +
            Path.DirectorySeparatorChar;
        string absolute = Path.GetFullPath(reportPath ?? string.Empty);
        if (!absolute.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(absolute) != "capture-report.json" || !File.Exists(absolute))
            throw new InvalidOperationException("Light dirty recovery requires an existing TerminalNaturalGameView capture report.");
        Report source = JsonUtility.FromJson<Report>(File.ReadAllText(absolute));
        Scene scene = SceneManager.GetActiveScene();
        Camera camera = Camera.main;
        if (source == null || !source.shadowControl || source.captureSucceeded ||
            source.lightStateRestored || !source.stepRestored || !source.radialSettingsRestored ||
            !source.dirtyPreserved || source.originalSceneDirty || source.originalRadialDirty ||
            scene.path != source.scene || scene.isDirty || SceneManager.sceneCount != 1 ||
            !StageUtility.GetCurrentStageHandle().Equals(StageUtility.GetMainStageHandle()) ||
            camera == null || !camera.TryGetComponent(out RadialCamera radial) ||
            !radial.isActiveAndEnabled || Mathf.Abs(radial.EffectiveLog2ViewScale - source.originalLog2ViewScale) > 1e-4f ||
            EditorUtility.IsDirty(radial) || camera.transform.position != source.cameraPosition ||
            camera.transform.rotation != source.cameraRotation ||
            camera.nearClipPlane != source.originalCameraNear ||
            EntityId.ToULong(camera.GetEntityId()).ToString() != source.cameraEntityId ||
            !RadialSceneBatchRendererService.IsActive ||
            RadialSceneBatchRendererService.ResidentInstanceCount != source.residentCount ||
            source.originalLights == null || source.restoredLights == null ||
            source.originalLights.Length != source.restoredLights.Length ||
            source.originalLights.Length != 138)
            throw new InvalidOperationException("Scene, camera, backend, or failed shadow-run state differs; no Light dirty flags were cleared.");

        Light[] lights = scene.GetRootGameObjects().SelectMany(rootObject =>
            rootObject.GetComponentsInChildren<Light>(true)).ToArray();
        if (lights.Length != source.originalLights.Length)
            throw new InvalidOperationException("The Terminal Light count changed; no dirty flags were cleared.");
        var byId = lights.GroupBy(light => EntityId.ToULong(light.GetEntityId()).ToString())
            .ToDictionary(group => group.Key, group => group.ToArray());
        var owned = new List<Light>(lights.Length);
        var evidence = new List<RecoveredLight>(lights.Length);
        for (int index = 0; index < source.originalLights.Length; index++)
        {
            LightObservation original = source.originalLights[index];
            LightObservation afterRun = source.restoredLights[index];
            if (original == null || afterRun == null || original.dirty || !afterRun.dirty ||
                original.entityId != afterRun.entityId || original.path != afterRun.path ||
                original.originalShadows != afterRun.observedShadows ||
                original.enabled != afterRun.enabled ||
                original.activeInHierarchy != afterRun.activeInHierarchy ||
                !byId.TryGetValue(original.entityId, out Light[] matches) || matches.Length != 1)
                throw new InvalidOperationException("The failed report does not identify only owned Light dirty changes; no flags were cleared.");
            Light light = matches[0];
            if (BuildHierarchyPath(light.transform) != original.path ||
                light.shadows.ToString() != original.originalShadows ||
                light.enabled != original.enabled ||
                light.gameObject.activeInHierarchy != original.activeInHierarchy ||
                !EditorUtility.IsDirty(light))
                throw new InvalidOperationException("A Light changed after the failed run: " + original.path + "; no flags were cleared.");
            owned.Add(light);
            evidence.Add(new RecoveredLight
            {
                path = original.path, entityId = original.entityId,
                serializedSha256Before = HashJson(EditorJsonUtility.ToJson(light)),
                dirtyBefore = true
            });
        }
        // 全対象の照合が終わってから、今回の診断がclean→dirtyにしたLightに限って操作します。
        foreach (Light light in owned) EditorUtility.ClearDirty(light);
        int remaining = 0;
        for (int index = 0; index < owned.Count; index++)
        {
            evidence[index].dirtyAfter = EditorUtility.IsDirty(owned[index]);
            evidence[index].serializedSha256After = HashJson(EditorJsonUtility.ToJson(owned[index]));
            if (evidence[index].dirtyAfter ||
                evidence[index].serializedSha256Before != evidence[index].serializedSha256After)
                remaining++;
        }
        bool restored = remaining == 0 && !scene.isDirty &&
            Mathf.Abs(radial.EffectiveLog2ViewScale - source.originalLog2ViewScale) <= 1e-4f &&
            RadialSceneBatchRendererService.IsActive;
        var result = new LightDirtyRecoveryReport
        {
            sourceReport = absolute, scene = scene.path,
            sourceBackendGeneration = source.backendGeneration,
            currentBackendGeneration = RadialSceneBatchRendererService.BackendGeneration,
            targetCount = owned.Count, remainingDirtyOrSerializedMismatch = remaining,
            restored = restored, lights = evidence.ToArray()
        };
        string output = Path.Combine(Path.GetDirectoryName(absolute) ?? root, "light-dirty-recovery.json");
        File.WriteAllText(output, JsonUtility.ToJson(result, true));
        if (!restored)
            throw new InvalidOperationException("Owned Light dirty recovery did not restore every target; see " + output);
        return output;
    }

    private static string BuildHierarchyPath(Transform transform)
    {
        var names = new List<string>();
        for (Transform current = transform; current != null; current = current.parent) names.Add(current.name);
        names.Reverse();
        return string.Join("/", names);
    }

    private sealed class CaptureSession
    {
        private static readonly float[] Steps = { .01f, 1f, .01f };
        private static readonly string[] Names = { "step-0p01", "step-1", "step-return-0p01" };
        private const double StepTimeoutSeconds = 30;
        private const float FloorDepthTolerance = 1e-5f;
        private const int MinimumFloorPixels = 10000;
        private const byte MaximumColorChannelDifference = 8;
        private const float MaximumMeanColorDifference = 1f / 255f;
        private readonly Action<bool, string> completed;
        private readonly bool shadowControl;
        private readonly bool floorProof;
        private readonly List<LightState> lights = new List<LightState>();
        private readonly List<Color32[]> capturedColors = new List<Color32[]>();
        private readonly Report report = new Report();
        private bool lightsWithoutShadows;
        private LightObservation[] pendingLights;
        private Camera camera;
        private RadialCamera radial;
        private EditorWindow window;
        private Scene scene;
        private Vector3 position;
        private Quaternion rotation;
        private Vector3 scale;
        private float fieldOfView;
        private float nearClip;
        private float farClip;
        private int cullingMask;
        private int targetDisplay;
        private bool radialDirty;
        private bool sceneDirty;
        // 写像の S は 1 に固定です。段（Steps）は S 相当の値で、View Scale M = 1/値 として与えます（曲がり始めの論理距離が同じ）。
        private Omni.Logical.ScalarField originalNear;
        private string originalRadialJson;
        private int backendGeneration;
        private int residents;
        private bool stateSaved;
        private bool finished;
        private int stage;
        private int editorUpdates;
        private int readyAfterUpdate;
        private bool cameraEnded;
        private bool contextEnded;
        private double deadline;
        private ulong revisionBeforeStep;
        private ViewSnapshot pendingView;
        private ViewSnapshot referenceView;
        private bool hasReferenceView;
        private TextureSource pendingTexture;
        private MeshRenderer floorRenderer;
        private LightingVerificationCaptureService.CameraInputCaptureSession depthObserver;
        private int pendingWidth;
        private int pendingHeight;
        private string lastObservation = "No MainCamera rendering event observed.";
        private string outputDirectory;

        internal CaptureSession(Action<bool, string> completed, bool shadowControl, bool floorProof)
        {
            this.completed = completed;
            this.shadowControl = shadowControl;
            this.floorProof = floorProof;
        }

        private float CurrentStep => Steps[floorProof ? stage / 2 : stage % Steps.Length];
        private string CurrentName => floorProof
            ? Names[stage / 2] + (DepthObserved ? "-depth-observed" : "-control")
            : (stage < 3 ? string.Empty : stage < 6 ? "no-shadows-" : "restored-shadows-") + Names[stage % Names.Length];
        private string CurrentPhase => floorProof ? (DepthObserved ? "depth-observed" : "control")
            : stage < 3 ? "original" : stage < 6 ? "no-shadows" : "restored-shadows";
        private bool DepthObserved => floorProof && (stage & 1) != 0;
        private int FrameCount => floorProof ? 6 : shadowControl ? 9 : 3;

        internal void Start()
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || scene.path != "Assets/Scenes/Terminal/TerminalScene.unity" ||
                SceneManager.sceneCount != 1 ||
                !StageUtility.GetCurrentStageHandle().Equals(StageUtility.GetMainStageHandle()))
                throw new InvalidOperationException("Natural capture requires the current TerminalScene alone in the Main Stage, stable Edit Mode.");
            camera = Camera.main;
            if (camera == null || !camera.isActiveAndEnabled || camera.gameObject.scene != scene ||
                camera.targetTexture != null || !camera.TryGetComponent(out radial) || !radial.enabled)
                throw new InvalidOperationException("The actual enabled MainCamera, no explicit targetTexture, and an enabled RadialCamera are required; no camera is created or moved.");
            if (!RadialSceneBatchRendererService.IsActive || RadialSceneBatchRendererService.ResidentInstanceCount <= 0)
                throw new InvalidOperationException("The current Terminal BRG backend must already be active with resident renderers.");
            if (UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings.materialDebugMode != DebugMaterialMode.None)
                throw new InvalidOperationException("Material Debug must already be None; this capture does not change it.");
            Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView", true);
            EditorWindow[] windows = Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>().ToArray();
            if (windows.Length != 1)
                throw new InvalidOperationException("Exactly one existing Game View is required; found " + windows.Length + ".");
            window = windows[0];
            targetDisplay = camera.targetDisplay;
            if (ReadTargetDisplay(window) != targetDisplay)
                throw new InvalidOperationException("The existing Game View target display does not match MainCamera.");
            TextureSource initialTexture = FindUniqueTexture(window);
            if (floorProof)
            {
                MeshRenderer[] candidates = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .Where(renderer => LightPath(renderer.transform) ==
                        "Root/MainRoom/Terminal_MainRoom/Floor Center Ring" &&
                        renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
                if (candidates.Length != 1 || !candidates[0].TryGetComponent(out MeshFilter filter) ||
                    filter.sharedMesh == null)
                    throw new InvalidOperationException("The active Terminal foreground floor mesh is not unique and available.");
                floorRenderer = candidates[0];
            }
            position = camera.transform.position;
            rotation = camera.transform.rotation;
            scale = camera.transform.lossyScale;
            fieldOfView = camera.fieldOfView;
            nearClip = camera.nearClipPlane;
            farClip = camera.farClipPlane;
            cullingMask = camera.cullingMask;
            originalNear = radial.nearClip;
            originalRadialJson = EditorJsonUtility.ToJson(radial);
            radialDirty = EditorUtility.IsDirty(radial);
            sceneDirty = scene.isDirty;
            backendGeneration = RadialSceneBatchRendererService.BackendGeneration;
            residents = RadialSceneBatchRendererService.ResidentInstanceCount;
            if (shadowControl)
            {
                foreach (Light light in SceneLights())
                {
                    lights.Add(new LightState
                    {
                        light = light, shadows = light.shadows, dirty = EditorUtility.IsDirty(light),
                        originalJson = EditorJsonUtility.ToJson(light),
                        expectedJson = EditorJsonUtility.ToJson(light),
                        path = LightPath(light.transform), entityId = EntityId.ToULong(light.GetEntityId()).ToString()
                    });
                }
                if (lights.Count == 0 || !lights.Any(item => item.light.isActiveAndEnabled && item.shadows != LightShadows.None))
                    throw new InvalidOperationException("Shadow control requires at least one originally enabled shadow-casting Light.");
            }
            stateSaved = true;
            outputDirectory = "TestResults/TerminalNaturalGameView/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            Directory.CreateDirectory(outputDirectory);
            report.scene = scene.path;
            report.sceneHandle = scene.handle.GetRawData().ToString();
            report.cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString();
            report.windowEntityId = EntityId.ToULong(window.GetEntityId()).ToString();
            report.originalStep = Mathf.Pow(2f, -radial.EffectiveLog2ViewScale);
            report.originalCameraNear = nearClip;
            report.originalLog2ViewScale = radial.EffectiveLog2ViewScale;
            report.originalSceneDirty = sceneDirty;
            report.originalRadialDirty = radialDirty;
            report.shadowControl = shadowControl;
            report.floorProof = floorProof;
            report.floorRenderer = floorRenderer != null ? LightPath(floorRenderer.transform) : null;
            report.expectedFrameCount = FrameCount;
            report.originalLights = ObserveLights();
            report.backendGeneration = backendGeneration;
            report.residentCount = residents;
            report.initialTexture = DescribeTexture(initialTexture);
            report.cameraPosition = position;
            report.cameraRotation = rotation;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
            RenderPipelineManager.endContextRendering += OnEndContext;
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.quitting += BeforeQuit;
            RequestStep();
        }

        private void RequestStep()
        {
            ValidateUnchangedState();
            // Light設定の切替は撮影済みの次のEditor更新から自然描画へ反映させます。
            // 明示RenderRequestやBRG rebuildは挟まず、次の新しいcamera revisionを待ちます。
            if (shadowControl && (stage == 3 || stage == 6))
            {
                lightsWithoutShadows = stage == 3;
                foreach (LightState item in lights)
                {
                    if (item.light == null) throw new InvalidOperationException("A captured Light was destroyed: " + item.path);
                    item.light.shadows = lightsWithoutShadows ? LightShadows.None : item.shadows;
                    // 一時的なshadow設定自身で付いたdirtyだけを戻し、元dirtyのLightには触れません。
                    if (!item.dirty) EditorUtility.ClearDirty(item.light);
                    item.expectedJson = EditorJsonUtility.ToJson(item.light);
                }
                ValidateLightState();
            }
            revisionBeforeStep = RadialViewRegistry.TryGetLatest(camera.GetEntityId(), out ViewSnapshot previous)
                ? previous.FrameRevision : 0;
            radial.SetViewScale(1f / CurrentStep);
            if (DepthObserved)
            {
                TextureSource source = FindUniqueTexture(window);
                depthObserver = new LightingVerificationCaptureService.CameraInputCaptureSession(
                    camera, source.texture.width, source.texture.height);
            }
            cameraEnded = contextEnded = false;
            deadline = EditorApplication.timeSinceStartup + StepTimeoutSeconds;
            lastObservation = "Waiting for a new natural MainCamera frame at " + CurrentPhase + ", S=" + CurrentStep;
            RequestRepaint();
        }

        private void RequestRepaint()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            if (window != null) window.Repaint();
        }

        private void OnEndCamera(ScriptableRenderContext context, Camera renderedCamera)
        {
            if (finished || renderedCamera != camera) return;
            cameraEnded = contextEnded = false;
            try
            {
                ValidateUnchangedState();
                TextureSource texture = FindUniqueTexture(window);
                if (camera.targetTexture != null && camera.targetTexture != texture.texture)
                    throw new InvalidOperationException("MainCamera rendered into a different explicit targetTexture; not natural Game View evidence.");
                if (!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot snapshot) ||
                    snapshot.CameraInstanceId != camera.GetEntityId() || snapshot.ViewId != camera.GetEntityId() ||
                    snapshot.FrameRevision <= revisionBeforeStep || snapshot.UnityFrameIndex != Time.frameCount ||
                    !snapshot.IsRadialActive || !snapshot.GpuFrame.IsUsable ||
                    Mathf.Abs(snapshot.GpuFrame.Log2ViewScale - Mathf.Log(1f / CurrentStep, 2f)) > 1e-3f ||
                    snapshot.GpuFrame.Mode != 0f)
                {
                    lastObservation = "MainCamera ended without a fresh, matching RadialViewRegistry snapshot.";
                    return;
                }
                if (hasReferenceView && (!snapshot.Eye.Equals(referenceView.Eye) ||
                    !snapshot.WarpCenter.Equals(referenceView.WarpCenter) ||
                    !snapshot.NearClip.Equals(referenceView.NearClip) || !snapshot.FarClip.Equals(referenceView.FarClip) ||
                    snapshot.Frustum.Aspect != referenceView.Frustum.Aspect ||
                    snapshot.Frustum.VerticalFieldOfViewDegrees != referenceView.Frustum.VerticalFieldOfViewDegrees ||
                    !snapshot.Frustum.Forward.Equals(referenceView.Frustum.Forward) ||
                    !snapshot.Frustum.Up.Equals(referenceView.Frustum.Up) ||
                    !snapshot.GpuFrame.ViewRow0.Equals(referenceView.GpuFrame.ViewRow0) ||
                    !snapshot.GpuFrame.ViewRow1.Equals(referenceView.GpuFrame.ViewRow1) ||
                    !snapshot.GpuFrame.ViewRow2.Equals(referenceView.GpuFrame.ViewRow2)))
                    throw new InvalidOperationException("Logical camera pose or input projection changed between captures. Baseline: " +
                        DescribeView(referenceView) + "; observed: " + DescribeView(snapshot));
                // Stepの影響を受ける派生GPU値は固定せず記録する。Camera入力・Logical姿勢の同一性とは分離する。
                if (hasReferenceView && snapshot.GpuFrame.Log2ViewScale != referenceView.GpuFrame.Log2ViewScale)
                    report.derivedGpuViewScaleChanged = true;
                if (DepthObserved && (depthObserver == null || !depthObserver.HasRadialSnapshot ||
                    depthObserver.RadialSnapshot.CameraInstanceId != camera.GetEntityId() ||
                    depthObserver.RadialSnapshot.FrameRevision != snapshot.FrameRevision ||
                    !depthObserver.RadialActive))
                    throw new InvalidOperationException("The natural Game View color frame and the depth observer do not share one Camera packet/revision.");
                pendingView = snapshot;
                pendingLights = ObserveLights();
                pendingTexture = texture;
                pendingWidth = camera.pixelWidth;
                pendingHeight = camera.pixelHeight;
                if (texture.texture.width != pendingWidth || texture.texture.height != pendingHeight)
                    throw new InvalidOperationException("The unique Game View texture dimensions do not match the rendered MainCamera pixel dimensions.");
                if (!hasReferenceView) { referenceView = snapshot; hasReferenceView = true; }
                cameraEnded = true;
                lastObservation = "MainCamera completed; waiting for its render context to complete.";
            }
            catch (Exception exception) { Finish(false, exception.ToString()); }
        }

        private void OnEndContext(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (finished || !cameraEnded || cameras == null || !cameras.Contains(camera)) return;
            contextEnded = true;
            readyAfterUpdate = editorUpdates;
            lastObservation = "Matching MainCamera context completed; waiting for the next Editor update.";
        }

        private void Update()
        {
            if (finished) return;
            editorUpdates++;
            try
            {
                ValidateUnchangedState();
                if (Mathf.Abs(radial.EffectiveLog2ViewScale - Mathf.Log(1f / CurrentStep, 2f)) > 1e-3f)
                    throw new InvalidOperationException("OctaveStep was changed externally during capture.");
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new TimeoutException("Natural Game View capture timed out after 30 seconds at " + CurrentName + ". " + lastObservation);
                if (!contextEnded || editorUpdates <= readyAfterUpdate) { RequestRepaint(); return; }
                TextureSource source = FindUniqueTexture(window);
                if (source.texture != pendingTexture.texture || source.texture.width != pendingWidth || source.texture.height != pendingHeight)
                    throw new InvalidOperationException("Game View RT identity or dimensions changed after the observed render.");
                if (report.frames.Count != 0 && (source.texture.width != report.frames[0].texture.width ||
                    source.texture.height != report.frames[0].texture.height))
                    throw new InvalidOperationException("Game View was resized during the comparison.");
                string imagePath = outputDirectory + "/" + CurrentName + ".png";
                Color32[] colors = SaveTexture(source.texture, imagePath);
                capturedColors.Add(colors);
                FloorProofFrame floor = null;
                if (DepthObserved)
                {
                    depthObserver.CompleteReadback();
                    if (!depthObserver.WasCaptured || depthObserver.DepthPixels == null ||
                        depthObserver.DepthPixels.Length != pendingWidth * pendingHeight ||
                        depthObserver.RadialSnapshot.FrameRevision != pendingView.FrameRevision)
                        throw new InvalidOperationException("The matching natural Game View raw depth was not captured.");
                    floor = CaptureFloorProof(depthObserver.DepthPixels, CurrentName);
                    depthObserver.Dispose();
                    depthObserver = null;
                }
                report.frames.Add(new Frame
                {
                    image = imagePath, step = CurrentStep, appliedGpuScale = Mathf.Pow(2f, -pendingView.GpuFrame.Log2ViewScale),
                    shadowPhase = CurrentPhase, lights = pendingLights,
                    floor = floor,
                    frameRevision = pendingView.FrameRevision.ToString(), unityFrame = pendingView.UnityFrameIndex,
                    log2ViewScale = pendingView.GpuFrame.Log2ViewScale,
                    renderNear = pendingView.RenderNearClip, renderFar = pendingView.RenderFarClip,
                    editorUpdate = editorUpdates, texture = DescribeTexture(source),
                    logicalEye = pendingView.Eye.ToString(), logicalWarpCenter = pendingView.WarpCenter.ToString(),
                    gpuViewRow0 = pendingView.GpuFrame.ViewRow0, gpuViewRow1 = pendingView.GpuFrame.ViewRow1,
                    gpuViewRow2 = pendingView.GpuFrame.ViewRow2, backendGeneration = backendGeneration,
                    contextCompleted = true
                });
                stage++;
                if (stage == FrameCount)
                {
                    if (floorProof) ValidateFloorProof();
                    Finish(true, floorProof
                        ? "Six natural Game View control/observed frames passed the floor ID/depth and color comparison."
                        : shadowControl
                            ? "Nine natural Game View frames captured (original / no shadows / restored shadows); actual floor draw and image comparison require independent review."
                            : "Three natural Game View frames captured; image comparison is a separate acceptance step.");
                }
                else RequestStep();
            }
            catch (Exception exception) { Finish(false, exception.ToString()); }
        }

        // 自然Game Viewの同一revisionで採ったraw depthと、元床meshの独立GPU描画を照合する。
        // IDだけではBRG本描画の存在証拠にならないのでDepthOnlyも同じpacketで描く。
        private FloorProofFrame CaptureFloorProof(Color[] mainDepth, string stem)
        {
            if (floorRenderer == null || !floorRenderer.TryGetComponent(out MeshFilter filter) ||
                filter.sharedMesh == null || depthObserver == null ||
                depthObserver.RadialSnapshot.FrameRevision != pendingView.FrameRevision)
                throw new InvalidOperationException("The foreground floor or same-frame depth packet is unavailable.");
            int width = pendingWidth, height = pendingHeight;
            Material[] materials = floorRenderer.sharedMaterials;
            if (materials.Length == 0 || mainDepth.Length != width * height)
                throw new InvalidOperationException("The natural floor materials or raw depth dimensions are unavailable.");
            using var capture = new LightingVerificationCaptureService.Capture(
                Array.Empty<Color>(), mainDepth, Array.Empty<Color>(), Array.Empty<bool>(),
                width, height, depthObserver.ProjectionMatrix, depthObserver.ViewMatrix,
                depthObserver.CameraPosition, depthObserver.CameraNearClipPlane,
                depthObserver.CameraFarClipPlane, depthObserver.HasRadialSnapshot,
                depthObserver.RadialActive, depthObserver.RadialEyeAtWarpCenter,
                depthObserver.RadialSettings, depthObserver.RadialGpuFrame,
                depthObserver.RadialSnapshot, depthObserver.GpuProjectionMatrix);
            var idTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var floorDepthTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var idReadback = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var floorDepthReadback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            var maskImage = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var command = new CommandBuffer { name = "Terminal natural Game View floor ID and depth proof" };
            RenderTexture previous = RenderTexture.active;
            try
            {
                if (!idTarget.Create() || !floorDepthTarget.Create())
                    throw new InvalidOperationException("The floor proof GPU targets could not be created.");
                command.SetRenderTarget(idTarget);
                command.ClearRenderTarget(true, true, Color.clear);
                using (var draw = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
                {
                    for (int sub = 0; sub < filter.sharedMesh.subMeshCount; sub++)
                    {
                        Material material = materials[Math.Min(sub, materials.Length - 1)];
                        if (material == null || material.shader == null || material.FindPass("ScenePickingPass") < 0 ||
                            material.FindPass("DepthOnly") < 0 || !material.GetShaderPassEnabled("DepthOnly") ||
                            (material.HasProperty("_Surface") && material.GetFloat("_Surface") > .5f))
                            throw new InvalidOperationException("The original floor material lacks opaque Radial ID/DepthOnly passes: submesh " + sub);
                        draw.Draw(floorRenderer, material, sub, material.FindPass("ScenePickingPass"), Vector4.one);
                    }
                }
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = idTarget;
                idReadback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                idReadback.Apply(false, false);
                Color32[] id = idReadback.GetPixels32();
                string idPath = outputDirectory + "/" + stem + "-floor-id.png";
                File.WriteAllBytes(idPath, idReadback.EncodeToPNG());

                command.Clear();
                command.SetRenderTarget(floorDepthTarget);
                command.ClearRenderTarget(true, true, new Color(-1f, -1f, -1f, -1f));
                using (var draw = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
                    for (int sub = 0; sub < filter.sharedMesh.subMeshCount; sub++)
                    {
                        Material material = materials[Math.Min(sub, materials.Length - 1)];
                        draw.Draw(floorRenderer, material, sub, material.FindPass("DepthOnly"));
                    }
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = floorDepthTarget;
                floorDepthReadback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                floorDepthReadback.Apply(false, false);
                Color[] floorDepth = floorDepthReadback.GetPixels();

                int lowerRows = Mathf.FloorToInt(height * .41f);
                int same = 0, flipped = 0, idBottom = 0, floorDepthBottom = 0;
                var sameErrors = new List<float>();
                var flippedErrors = new List<float>();
                var depthSamples = new List<DepthSample>();
                for (int y = 0; y < lowerRows; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (id[index].r < 128) continue;
                    idBottom++;
                    float expected = floorDepth[index].r;
                    if (!IsRawDepth(expected)) continue;
                    floorDepthBottom++;
                    float direct = mainDepth[index].g;
                    float reversed = mainDepth[(height - 1 - y) * width + x].g;
                    if (IsRawDepth(direct))
                    {
                        float error = Mathf.Abs(expected - direct);
                        sameErrors.Add(error);
                        if (error <= FloorDepthTolerance) same++;
                    }
                    if (IsRawDepth(reversed))
                    {
                        float error = Mathf.Abs(expected - reversed);
                        flippedErrors.Add(error);
                        if (error <= FloorDepthTolerance) flipped++;
                    }
                    if (floorDepthBottom % 4096 == 1 && depthSamples.Count < 32)
                        depthSamples.Add(new DepthSample { x = x, y = y, floorDepthOnly = expected,
                            mainDepthDirect = direct, mainDepthFlipped = reversed });
                }
                string diagnosticsPath = outputDirectory + "/" + stem + "-floor-depth-diagnostics.json";
                File.WriteAllText(diagnosticsPath, JsonUtility.ToJson(new DepthDiagnostics
                {
                    cameraFrameRevision = pendingView.FrameRevision.ToString(),
                    observerFrameRevision = depthObserver.RadialSnapshot.FrameRevision.ToString(),
                    cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString(),
                    width = width, height = height, bottomRows = lowerRows,
                    reversedZ = SystemInfo.usesReversedZBuffer,
                    tolerance = FloorDepthTolerance, idBottomPixels = idBottom,
                    depthOnlyBottomPixels = floorDepthBottom,
                    sameY = SummarizeErrors(sameErrors, same),
                    flippedY = SummarizeErrors(flippedErrors, flipped),
                    samples = depthSamples.ToArray()
                }, true));
                bool flipMainDepth;
                if (same >= MinimumFloorPixels && same > flipped * 1.25f) flipMainDepth = false;
                else if (flipped >= MinimumFloorPixels && flipped > same * 1.25f) flipMainDepth = true;
                else throw new InvalidOperationException("The natural floor depth is absent or its Y orientation is ambiguous: same=" +
                    same + ", flipped=" + flipped + ", ID=" + idBottom + ", floorDepth=" + floorDepthBottom);

                var matched = new bool[width * height];
                var errors = new List<float>();
                for (int y = 0; y < lowerRows; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (id[index].r < 128 || !IsRawDepth(floorDepth[index].r)) continue;
                    int mainIndex = (flipMainDepth ? height - 1 - y : y) * width + x;
                    float actual = mainDepth[mainIndex].g;
                    if (!IsRawDepth(actual)) continue;
                    float error = Mathf.Abs(floorDepth[index].r - actual);
                    errors.Add(error);
                    matched[index] = error <= FloorDepthTolerance;
                }
                var mask = new bool[width * height];
                var maskPixels = new Color32[mask.Length];
                int matchedInterior = 0;
                for (int y = 2; y < lowerRows - 2; y++)
                for (int x = 2; x < width - 2; x++)
                {
                    bool interior = true;
                    for (int dy = -2; dy <= 2 && interior; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        if (!matched[(y + dy) * width + x + dx]) { interior = false; break; }
                    int index = y * width + x;
                    mask[index] = interior;
                    if (interior) matchedInterior++;
                    maskPixels[index] = interior ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
                }
                if (matchedInterior < MinimumFloorPixels)
                    throw new InvalidOperationException("The natural Game View has insufficient independently depth-matched foreground floor pixels: " + matchedInterior);
                maskImage.SetPixels32(maskPixels);
                maskImage.Apply(false, false);
                string maskPath = outputDirectory + "/" + stem + "-floor-visible-mask.png";
                File.WriteAllBytes(maskPath, maskImage.EncodeToPNG());
                errors.Sort();
                return new FloorProofFrame
                {
                    idImage = idPath, visibleMaskImage = maskPath,
                    depthDiagnosticsJson = diagnosticsPath,
                    cameraFrameRevision = pendingView.FrameRevision.ToString(),
                    observerFrameRevision = depthObserver.RadialSnapshot.FrameRevision.ToString(),
                    idBottomPixels = idBottom, depthOnlyBottomPixels = floorDepthBottom,
                    directDepthMatches = same, flippedDepthMatches = flipped,
                    mainDepthYFlipped = flipMainDepth, matchedInteriorPixels = matchedInterior,
                    depthErrorP95 = errors.Count == 0 ? float.PositiveInfinity : errors[(int)((errors.Count - 1) * .95f)],
                    depthErrorMaximum = errors.Count == 0 ? float.PositiveInfinity : errors[errors.Count - 1],
                    mask = mask
                };
            }
            finally
            {
                RenderTexture.active = previous;
                command.Dispose();
                idTarget.Release(); floorDepthTarget.Release();
                UnityEngine.Object.DestroyImmediate(idTarget);
                UnityEngine.Object.DestroyImmediate(floorDepthTarget);
                UnityEngine.Object.DestroyImmediate(idReadback);
                UnityEngine.Object.DestroyImmediate(floorDepthReadback);
                UnityEngine.Object.DestroyImmediate(maskImage);
            }
        }

        private static bool IsRawDepth(float value) => float.IsFinite(value) && value >= 0f && value <= 1f;

        private static DepthDistribution SummarizeErrors(List<float> errors, int matches)
        {
            errors.Sort();
            double sum = 0d;
            foreach (float error in errors) sum += error;
            return new DepthDistribution
            {
                validSamples = errors.Count, matchesWithinTolerance = matches,
                meanError = errors.Count > 0 ? (float)(sum / errors.Count) : -1f,
                medianError = errors.Count > 0 ? errors[(errors.Count - 1) / 2] : -1f,
                p95Error = errors.Count > 0 ? errors[(int)((errors.Count - 1) * .95f)] : -1f,
                maximumError = errors.Count > 0 ? errors[errors.Count - 1] : -1f
            };
        }

        private void ValidateFloorProof()
        {
            if (report.frames.Count != 6 || capturedColors.Count != 6 ||
                report.frames[1].floor == null || report.frames[3].floor == null || report.frames[5].floor == null)
                throw new InvalidOperationException("The six natural color/depth control frames are incomplete.");
            bool[] fixedMask = report.frames[1].floor.mask;
            for (int frame = 3; frame <= 5; frame += 2)
            {
                bool[] later = report.frames[frame].floor.mask;
                int lost = 0;
                for (int index = 0; index < fixedMask.Length; index++)
                    if (fixedMask[index] && !later[index]) lost++;
                report.frames[frame].floor.fixedBaselineMissingPixels = lost;
                if (lost != 0) throw new InvalidOperationException("The fixed foreground floor mask lost " + lost +
                    " pixels at " + report.frames[frame].image);
            }
            report.actualFloorDrawVerified = true;
            var failed = new List<string>();
            CompareFloorColors("observer-effect-step-0p01", 0, 1, fixedMask, failed);
            CompareFloorColors("observer-effect-step-1", 2, 3, fixedMask, failed);
            CompareFloorColors("observer-effect-step-return-0p01", 4, 5, fixedMask, failed);
            CompareFloorColors("natural-control-0p01-to-1", 0, 2, fixedMask, failed);
            CompareFloorColors("natural-control-return", 0, 4, fixedMask, failed);
            CompareFloorColors("observed-0p01-to-1", 1, 3, fixedMask, failed);
            CompareFloorColors("observed-return", 1, 5, fixedMask, failed);
            if (failed.Count != 0)
                throw new InvalidOperationException("Natural floor comparisons exceeded the fixed thresholds: " +
                    string.Join("; ", failed));
            report.acceptance = "terminal-natural-floor-draw-and-color-stable";
        }

        private void CompareFloorColors(string name, int firstFrame, int secondFrame, bool[] mask,
            List<string> failed)
        {
            Color32[] first = capturedColors[firstFrame], second = capturedColors[secondFrame];
            if (first.Length != mask.Length || second.Length != mask.Length)
                throw new InvalidOperationException("Natural color and fixed floor mask dimensions differ.");
            var result = new ColorDifference { name = name };
            double sum = 0d;
            for (int index = 0; index < mask.Length; index++)
            {
                if (!mask[index]) continue;
                int red = Math.Abs(first[index].r - second[index].r);
                int green = Math.Abs(first[index].g - second[index].g);
                int blue = Math.Abs(first[index].b - second[index].b);
                int maximum = Math.Max(red, Math.Max(green, blue));
                result.samples++;
                result.maximumChannelDifference = Math.Max(result.maximumChannelDifference, maximum);
                if (maximum > MaximumColorChannelDifference) result.pixelsOverMaximum++;
                sum += red + green + blue;
            }
            result.meanAbsoluteRgbDifference = result.samples > 0
                ? (float)(sum / (result.samples * 3d * 255d)) : float.PositiveInfinity;
            report.floorColorComparisons.Add(result);
            if (result.samples < MinimumFloorPixels || result.pixelsOverMaximum != 0 ||
                result.meanAbsoluteRgbDifference > MaximumMeanColorDifference)
                failed.Add(name +
                    ", samples=" + result.samples + ", over8=" + result.pixelsOverMaximum +
                    ", mean=" + result.meanAbsoluteRgbDifference + ", maxByte=" + result.maximumChannelDifference);
        }

        private void ValidateUnchangedState()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                camera == null || radial == null || window == null || !scene.IsValid() || !scene.isLoaded ||
                SceneManager.GetActiveScene().handle != scene.handle || SceneManager.sceneCount != 1 ||
                Camera.main != camera || !camera.isActiveAndEnabled || !radial.enabled ||
                Resources.FindObjectsOfTypeAll(window.GetType()).Length != 1 ||
                camera.targetDisplay != targetDisplay ||
                UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings.materialDebugMode != DebugMaterialMode.None ||
                ReadTargetDisplay(window) != targetDisplay || !camera.transform.position.Equals(position) ||
                !camera.transform.rotation.Equals(rotation) || !camera.transform.lossyScale.Equals(scale) ||
                camera.fieldOfView != fieldOfView || camera.nearClipPlane != nearClip || camera.farClipPlane != farClip ||
                camera.cullingMask != cullingMask || !RadialSceneBatchRendererService.IsActive ||
                RadialSceneBatchRendererService.BackendGeneration != backendGeneration ||
                RadialSceneBatchRendererService.ResidentInstanceCount != residents)
                throw new InvalidOperationException("Scene, camera pose/settings, Game View display, or BRG generation changed during capture.");
            ValidateLightState();
        }

        /// <summary>元のTerminal SceneのLightだけを保存し、途中の追加・削除も未検証として止めます。</summary>
        private Light[] SceneLights() => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Light>(true)).ToArray();

        private static string LightPath(Transform transform)
        {
            var names = new List<string>();
            for (Transform current = transform; current != null; current = current.parent) names.Add(current.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private void ValidateLightState()
        {
            if (!shadowControl) return;
            Light[] observed = SceneLights();
            if (observed.Length != lights.Count || observed.Any(light => !lights.Any(item => item.light == light)))
                throw new InvalidOperationException("Terminal Light identity/count changed during shadow control.");
            foreach (LightState item in lights)
            {
                LightShadows expected = lightsWithoutShadows ? LightShadows.None : item.shadows;
                if (item.light == null || item.light.shadows != expected || EditorUtility.IsDirty(item.light) != item.dirty ||
                    EditorJsonUtility.ToJson(item.light) != item.expectedJson)
                    throw new InvalidOperationException("Light serialized settings or dirty state changed externally: " + item.path);
            }
        }

        private LightObservation[] ObserveLights() => lights.Select(item => new LightObservation
        {
            path = item.path, entityId = item.entityId, originalShadows = item.shadows.ToString(),
            observedShadows = item.light != null ? item.light.shadows.ToString() : "destroyed",
            enabled = item.light != null && item.light.enabled,
            activeInHierarchy = item.light != null && item.light.gameObject.activeInHierarchy,
            dirty = item.light != null && EditorUtility.IsDirty(item.light),
            serializedSha256 = item.light != null ? HashJson(EditorJsonUtility.ToJson(item.light)) : null
        }).ToArray();

        /// <summary>エラー・Reload退出でも全Lightを試行し、値以外のユーザー変更やdirtyは消しません。</summary>
        private bool RestoreLights(out string failure)
        {
            var errors = new List<string>();
            foreach (LightState item in lights)
            {
                try
                {
                    if (item.light == null) throw new InvalidOperationException("Light was destroyed.");
                    // 他者の変更を見つけたら、そのLightの値もdirtyも触らない。
                    if (EditorJsonUtility.ToJson(item.light) != item.expectedJson ||
                        EditorUtility.IsDirty(item.light) != item.dirty)
                        throw new InvalidOperationException("Light changed externally before restoration; left untouched.");
                    item.light.shadows = item.shadows;
                    if (!item.dirty) EditorUtility.ClearDirty(item.light);
                    if (item.light.shadows != item.shadows || EditorUtility.IsDirty(item.light) != item.dirty ||
                        EditorJsonUtility.ToJson(item.light) != item.originalJson)
                        errors.Add(item.path + ": shadow, serialized settings, or dirty restoration mismatch.");
                }
                catch (Exception exception) { errors.Add(item.path + ": " + exception.Message); }
            }
            lightsWithoutShadows = false;
            report.restoredLights = ObserveLights();
            failure = string.Join("; ", errors);
            return errors.Count == 0;
        }

        private static string DescribeView(ViewSnapshot view) =>
            "eye=" + view.Eye + ", center=" + view.WarpCenter + ", near=" + view.NearClip + ", far=" + view.FarClip +
            ", aspect=" + view.Frustum.Aspect.ToString("R") + ", fov=" + view.Frustum.VerticalFieldOfViewDegrees.ToString("R") +
            ", forward=" + view.Frustum.Forward.ToString("R") + ", up=" + view.Frustum.Up.ToString("R") +
            ", row0=" + view.GpuFrame.ViewRow0.ToString("R") + ", row1=" + view.GpuFrame.ViewRow1.ToString("R") +
            ", row2=" + view.GpuFrame.ViewRow2.ToString("R") + ", log2Scale=" + view.GpuFrame.Log2ViewScale.ToString("R");

        private void BeforeReload() { Finish(false, "Assembly reload interrupted natural capture."); }
        private void BeforeQuit() { Finish(false, "Editor quit interrupted natural capture."); }
        private void OnPlayMode(PlayModeStateChange state) { Finish(false, "Play Mode transition interrupted natural capture: " + state); }

        internal void Finish(bool success, string reason)
        {
            if (finished) return;
            finished = true;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            RenderPipelineManager.endContextRendering -= OnEndContext;
            EditorApplication.update -= Update;
            AssemblyReloadEvents.beforeAssemblyReload -= BeforeReload;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.quitting -= BeforeQuit;
            try { depthObserver?.Dispose(); depthObserver = null; }
            catch (Exception exception) { success = false; reason += " Depth observer disposal failed: " + exception; }
            try
            {
                if (stateSaved)
                {
                    // Lightごとの例外を収集してからRadial設定も復元し、片方の失敗で他方を放置しません。
                    try
                    {
                        report.lightStateRestored = RestoreLights(out string lightFailure);
                        if (!report.lightStateRestored)
                        {
                            success = false;
                            reason += " Light restoration failed: " + lightFailure;
                        }
                    }
                    catch (Exception exception) { success = false; reason += " Light restoration failed: " + exception; }
                    if (radial != null) radial.nearClip = originalNear;
                    report.stepRestored = radial != null && (Omni.Logical.Scalar)radial.nearClip == (Omni.Logical.Scalar)originalNear;
                    report.radialSettingsRestored = radial != null && EditorJsonUtility.ToJson(radial) == originalRadialJson;
                    // SetDirty/Undo/Save を使用しないので、もとの dirty を維持します。
                    // 外部操作で dirty が変わった場合は消去せず失敗を返し、ユーザー変更を保護します。
                    report.dirtyPreserved = scene.IsValid() && scene.isLoaded && scene.isDirty == sceneDirty &&
                        radial != null && EditorUtility.IsDirty(radial) == radialDirty;
                    if (!report.stepRestored || !report.radialSettingsRestored || !report.dirtyPreserved)
                    {
                        success = false;
                        reason += " State restoration validation failed; unrelated dirty changes were not cleared.";
                    }
                    RequestRepaint();
                }
            }
            catch (Exception exception) { success = false; reason += " Restoration failed: " + exception; }
            if (floorProof && !success) report.acceptance = "diagnostic-not-passed";
            report.captureSucceeded = success;
            report.reason = reason;
            string result = reason;
            try
            {
                if (outputDirectory != null)
                {
                    result = outputDirectory + "/capture-report.json";
                    File.WriteAllText(result, JsonUtility.ToJson(report, true));
                }
            }
            catch (Exception exception) { success = false; result = reason + " Report write failed: " + exception; }
            active = null;
            completed(success, result);
        }
    }

    private sealed class LightState
    {
        internal Light light;
        internal LightShadows shadows;
        internal bool dirty;
        internal string originalJson, expectedJson, path, entityId;
    }

    [Serializable] private sealed class LightObservation
    {
        public string path, entityId, originalShadows, observedShadows, serializedSha256;
        public bool enabled, activeInHierarchy, dirty;
    }

    private static string HashJson(string value)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty);
    }

    /// <summary>失敗Runが所有したLight dirty復旧の前後を記録します。</summary>
    [Serializable] private sealed class RecoveredLight
    {
        public string path, entityId, serializedSha256Before, serializedSha256After;
        public bool dirtyBefore, dirtyAfter;
    }

    /// <summary>旧Runに元JSONがない限界を残し、成功を元シリアライズ完全一致と誤認させません。</summary>
    [Serializable] private sealed class LightDirtyRecoveryReport
    {
        public string sourceReport, scene;
        public int sourceBackendGeneration, currentBackendGeneration;
        public int targetCount, remainingDirtyOrSerializedMismatch;
        public bool restored;
        public string limitation = "The older source report did not save each Light's original serialized JSON/hash. Current shadows, identity, enabled/active state, scene state, and owned dirty transition were checked, but full pre-run serialized equality cannot be proved retrospectively.";
        public RecoveredLight[] lights;
    }

    private sealed class TextureSource
    {
        internal RenderTexture texture;
        internal readonly List<string> fields = new List<string>();
    }

    private static TextureSource FindUniqueTexture(EditorWindow window)
    {
        var textures = new Dictionary<ulong, TextureSource>();
        for (Type type = window.GetType(); type != null; type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!typeof(RenderTexture).IsAssignableFrom(field.FieldType) ||
                    !(field.GetValue(window) is RenderTexture texture) || !texture.IsCreated()) continue;
                ulong id = EntityId.ToULong(texture.GetEntityId());
                if (!textures.TryGetValue(id, out TextureSource entry))
                    textures.Add(id, entry = new TextureSource { texture = texture });
                entry.fields.Add(type.FullName + "." + field.Name);
            }
        }
        if (textures.Count != 1)
            throw new InvalidOperationException("Game View created RenderTexture is not unique (" + textures.Count + "): " +
                string.Join("; ", textures.Values.Select(value => string.Join(",", value.fields) + "=" + value.texture.name +
                    " " + value.texture.width + "x" + value.texture.height)));
        TextureSource result = textures.Values.Single();
        if (result.texture.width < 64 || result.texture.height < 64 || result.texture.dimension != TextureDimension.Tex2D)
            throw new InvalidOperationException("Game View RT is not a usable 2D displayed image.");
        return result;
    }

    private static int ReadTargetDisplay(EditorWindow window)
    {
        for (Type type = window.GetType(); type != null; type = type.BaseType)
        {
            PropertyInfo property = type.GetProperty("targetDisplay", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (property != null && property.PropertyType == typeof(int)) return (int)property.GetValue(window);
        }
        throw new InvalidOperationException("Game View targetDisplay property is unavailable; refusing an unverified display association.");
    }

    private static TextureInfo DescribeTexture(TextureSource source) => new TextureInfo
    {
        fields = source.fields.ToArray(), name = source.texture.name,
        entityId = EntityId.ToULong(source.texture.GetEntityId()).ToString(),
        width = source.texture.width, height = source.texture.height,
        graphicsFormat = source.texture.graphicsFormat.ToString(), sRgb = source.texture.sRGB,
        antiAliasing = source.texture.antiAliasing
    };

    private static Color32[] SaveTexture(RenderTexture source, string path)
    {
        RenderTexture previous = RenderTexture.active;
        var image = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = source;
            image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            Color32[] pixels = image.GetPixels32();
            // 既存 OmniSceneBrgVerification.SaveTexture と同じ画像座標規約です。
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                for (int y = 0; y < source.height / 2; y++)
                    for (int x = 0; x < source.width; x++)
                    {
                        int first = y * source.width + x;
                        int last = (source.height - 1 - y) * source.width + x;
                        (pixels[first], pixels[last]) = (pixels[last], pixels[first]);
                    }
                image.SetPixels32(pixels);
            }
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            return pixels;
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(image);
        }
    }

    [Serializable] private sealed class TextureInfo
    {
        public string[] fields;
        public string name, entityId, graphicsFormat;
        public int width, height, antiAliasing;
        public bool sRgb;
    }

    /// <summary>Terminal実床の独立GPU ID/DepthOnlyと自然Game View本描画Depthの一致証拠です。</summary>
    [Serializable] private sealed class FloorProofFrame
    {
        public string idImage, visibleMaskImage, depthDiagnosticsJson, cameraFrameRevision, observerFrameRevision;
        public int idBottomPixels, depthOnlyBottomPixels, directDepthMatches, flippedDepthMatches;
        public int matchedInteriorPixels, fixedBaselineMissingPixels;
        public bool mainDepthYFlipped;
        public float depthErrorP95, depthErrorMaximum;
        internal bool[] mask;
    }

    /// <summary>DepthOnly色値と自然Camera深度の同方向・上下反転双方の誤差分布です。</summary>
    [Serializable] private sealed class DepthDiagnostics
    {
        public string cameraFrameRevision, observerFrameRevision, cameraEntityId;
        public int width, height, bottomRows, idBottomPixels, depthOnlyBottomPixels;
        public bool reversedZ;
        public float tolerance;
        public DepthDistribution sameY, flippedY;
        public DepthSample[] samples;
    }

    /// <summary>量子化や座標向きの不一致を閾値緩和なしで判断するための集計値です。</summary>
    [Serializable] private sealed class DepthDistribution
    {
        public int validSamples, matchesWithinTolerance;
        public float meanError, medianError, p95Error, maximumError;
    }

    /// <summary>代表画素の床DepthOnly値と自然Camera depth値を残します。</summary>
    [Serializable] private sealed class DepthSample
    {
        public int x, y;
        public float floorDepthOnly, mainDepthDirect, mainDepthFlipped;
    }

    /// <summary>固定した床画素で観測passの影響とOctaveStep差を別々に記録します。</summary>
    [Serializable] private sealed class ColorDifference
    {
        public string name;
        public int samples, pixelsOverMaximum, maximumChannelDifference;
        public float meanAbsoluteRgbDifference;
    }

    [Serializable] private sealed class Frame
    {
        public string image, frameRevision, logicalEye, logicalWarpCenter;
        public string shadowPhase;
        public LightObservation[] lights;
        public float step, appliedGpuScale, log2ViewScale, renderNear, renderFar;
        public int unityFrame, editorUpdate, backendGeneration;
        public bool contextCompleted;
        public TextureInfo texture;
        public FloorProofFrame floor;
        public Vector4 gpuViewRow0, gpuViewRow1, gpuViewRow2;
    }

    [Serializable] private sealed class Report
    {
        public string scene, sceneHandle, cameraEntityId, windowEntityId, reason;
        public int backendGeneration, residentCount;
        public float originalStep, originalCameraNear, originalLog2ViewScale;
        public bool originalSceneDirty, originalRadialDirty, stepRestored, radialSettingsRestored, dirtyPreserved, captureSucceeded;
        public bool derivedGpuViewScaleChanged;
        public bool shadowControl, lightStateRestored, floorProof;
        public string floorRenderer;
        public List<ColorDifference> floorColorComparisons = new List<ColorDifference>();
        public int expectedFrameCount;
        public LightObservation[] originalLights, restoredLights;
        public bool actualFloorDrawVerified;
        public string actualDrawRequirement = "Ordinary three-frame capture has no independent ID/depth. In the six-frame floor-proof mode, the same natural MainCamera frame supplies raw depth; the original floor mesh supplies independent GPU ID/DepthOnly, with a fixed eroded mask and OFF/ON observer controls.";
        public string acceptance = "diagnostic-not-passed";
        public string captureRoute = "Existing natural Game View RT; no Camera.Render or SubmitRenderRequest";
        public bool graphicsUvStartsAtTop = SystemInfo.graphicsUVStartsAtTop;
        public Vector3 cameraPosition;
        public Quaternion cameraRotation;
        public TextureInfo initialTexture;
        public List<Frame> frames = new List<Frame>();
    }
}
