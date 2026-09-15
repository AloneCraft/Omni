using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// 統合 Scene の Case/Preset/Clock/Mask を一元管理する UI Toolkit controller です。
    /// 診断 global はコンポーネント無効化時に復元し、他 Scene や通常 Camera へ漏らしません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionRuntimeController : MonoBehaviour
    {
        private static readonly int s_DiagnosticEnabledId =
            Shader.PropertyToID("_OmniRadialDiagnosticEnabled");
        private static readonly int s_DiagnosticMaskId =
            Shader.PropertyToID("_OmniRadialDiagnosticMask");

        [SerializeField] private UIDocument document;
        [SerializeField] private RenderingRegressionExecutionPath executionPath;
        [SerializeField] private RenderingRegressionRenderingPath renderingPath;
        [SerializeField] private RenderingRegressionRenderingMode renderingMode;
        [SerializeField] private RenderingRegressionMaskPreset maskPreset =
            RenderingRegressionMaskPreset.AllEnabled;
        [SerializeField] private RenderingRegressionFeature selectedFeature =
            RenderingRegressionFeature.Geometry;
        [SerializeField] private RenderingRegressionFeature customMask =
            RenderingRegressionFeature.All;
        [SerializeField] private RenderingRegressionFeature supportedFeatures =
            RenderingRegressionSupportPolicy.DynamicDiagnosticFeatures;
        [SerializeField] private RenderingRegressionFeature availableFeatures =
            RenderingRegressionFeature.All;
        [SerializeField] private string selectedCaseId = "DEP-001";
        [SerializeField] private string selectedPresetId = "P-STD";
        [SerializeField] private bool diagnosticsEnabled;
        [SerializeField] private GameObject gameObjectFixtureRoot;
        [SerializeField] private GameObject ecsFixtureRoot;
        [SerializeField] private GameObject vfxFixtureRoot;

        private readonly RenderingRegressionClock m_Clock = new();
        private IReadOnlyList<RenderingRegressionCase> m_Cases;
        private IReadOnlyList<RenderingRegressionPreset> m_Presets;
        private RenderingRegressionMaskResolution m_Resolution;
        private Label m_StateLabel;
        private int m_PreviousEnabled;
        private int m_PreviousMask;
        private bool m_OwnsGlobals;

        public string LastCapturePath { get; private set; }

        public RenderingRegressionClock Clock => m_Clock;
        public string SelectedCaseId => selectedCaseId;
        public string SelectedPresetId => selectedPresetId;
        public RenderingRegressionMaskResolution MaskResolution => m_Resolution;
        public RenderingRegressionExecutionPath ExecutionPath => executionPath;
        public RenderingRegressionRenderingPath RenderingPath => renderingPath;
        public RenderingRegressionRenderingMode RenderingMode => renderingMode;
        public double FixedDeltaSeconds => GetSelectedPreset()?.fixedDeltaSeconds ?? (1d / 60d);

        private void Awake()
        {
            m_Cases = RenderingRegressionDefaults.CreateCases();
            m_Presets = RenderingRegressionDefaults.CreatePresets();
            ValidateSelections();
        }

        private void OnEnable()
        {
            if (m_Cases == null)
            {
                Awake();
            }

            AcquireGlobals();
            ApplyMask();
            ApplyExecutionPath();
            BuildUi();
        }

        private void Update()
        {
            RenderingRegressionPreset preset = GetSelectedPreset();
            if (preset != null && m_Clock.AdvanceFrame(
                    unchecked((ulong)Time.frameCount), preset.fixedDeltaSeconds))
            {
                RefreshStateLabel();
            }
        }

        private void OnDisable()
        {
            RestoreGlobals();
        }

        public bool SelectCase(string caseId)
        {
            RenderingRegressionCase candidate = m_Cases.FirstOrDefault(item => item.id == caseId);
            if (candidate == null)
            {
                return false;
            }

            selectedCaseId = candidate.id;
            if (m_Presets.All(item => item.id != selectedPresetId))
            {
                selectedPresetId = candidate.defaultPresetId;
            }

            ResetTimeline();
            return true;
        }

        public bool SelectPreset(string presetId)
        {
            if (m_Presets.All(item => item.id != presetId))
            {
                return false;
            }

            selectedPresetId = presetId;
            ResetTimeline();
            return true;
        }

        public void SelectExecutionPath(RenderingRegressionExecutionPath path)
        {
            executionPath = path;
            renderingPath = path switch
            {
                RenderingRegressionExecutionPath.EcsOmniBrg =>
                    RenderingRegressionRenderingPath.OmniBrg,
                RenderingRegressionExecutionPath.VfxMonoBehaviour or
                RenderingRegressionExecutionPath.EcsVfxHybrid =>
                    RenderingRegressionRenderingPath.VisualEffectGraph,
                RenderingRegressionExecutionPath.EntitiesGraphics =>
                    RenderingRegressionRenderingPath.EntitiesGraphics,
                _ => RenderingRegressionRenderingPath.MeshRenderer,
            };
            ApplyExecutionPath();
            RefreshStateLabel();
        }

        public void SelectRenderingMode(RenderingRegressionRenderingMode mode)
        {
            renderingMode = mode;
            RefreshStateLabel();
        }

        public void ConfigureExecutionRoots(
            GameObject gameObjectRoot,
            GameObject ecsRoot,
            GameObject vfxRoot)
        {
            gameObjectFixtureRoot = gameObjectRoot;
            ecsFixtureRoot = ecsRoot;
            vfxFixtureRoot = vfxRoot;
            ApplyExecutionPath();
        }

        public void PlayTimeline()
        {
            m_Clock.Play();
            RefreshStateLabel();
        }

        public void PauseTimeline()
        {
            m_Clock.Pause();
            RefreshStateLabel();
        }

        public void ResetTimeline()
        {
            m_Clock.Reset();
            RefreshStateLabel();
        }

        public void StepTimeline()
        {
            RenderingRegressionPreset preset = GetSelectedPreset();
            if (preset != null)
            {
                m_Clock.Step(preset.fixedDeltaSeconds);
            }

            RefreshStateLabel();
        }

        public void ConfigureMask(
            bool enabled,
            RenderingRegressionMaskPreset preset,
            RenderingRegressionFeature selected,
            RenderingRegressionFeature custom)
        {
            diagnosticsEnabled = enabled;
            maskPreset = preset;
            selectedFeature = selected;
            customMask = custom;
            ApplyMask();
            RefreshStateLabel();
        }

        public void SelectAbBaseline()
        {
            ResetTimeline();
            ConfigureMask(true, RenderingRegressionMaskPreset.AllDisabled,
                selectedFeature, customMask);
        }

        public void SelectAbCandidate()
        {
            ResetTimeline();
            ConfigureMask(true, RenderingRegressionMaskPreset.AllEnabled,
                selectedFeature, customMask);
        }

        public string CaptureCurrent()
        {
            string runId = RenderingRegressionResultRecorder.CreateRunId(DateTime.UtcNow);
            RenderingRegressionCase selectedCase =
                m_Cases.FirstOrDefault(item => item.id == selectedCaseId);
            RenderingRegressionStatus status =
                RenderingRegressionSupportPolicy.GetExecutionPathStatus(executionPath, out string reason);
            Camera captureCamera = ResolveCaptureCamera();
            RenderingRegressionRendererModeObservation rendererObservation =
                RenderingRegressionRendererModeValidator.Inspect(captureCamera, renderingMode);
            if (status != RenderingRegressionStatus.Unsupported &&
                rendererObservation.Status == RenderingRegressionStatus.Unsupported)
            {
                status = RenderingRegressionStatus.Unsupported;
                reason = rendererObservation.Reason;
            }
            var run = new RenderingRegressionRun
            {
                environment = RenderingRegressionEnvironment.Capture(runId),
            };
            string imagePath = string.Empty;
            int renderedSamples = 0;
            if (status != RenderingRegressionStatus.Unsupported &&
                TryCaptureLinearFrame(runId, captureCamera,
                    out string capturedPath, out int capturedSamples,
                    out string captureReason))
            {
                imagePath = capturedPath;
                renderedSamples = capturedSamples;
                reason = captureReason;
            }
            else if (status != RenderingRegressionStatus.Unsupported &&
                     string.IsNullOrEmpty(reason))
            {
                reason = "Frame capture was unavailable; automated evaluator has not run.";
            }

            run.results.Add(new RenderingRegressionResult
            {
                caseId = selectedCaseId,
                presetId = selectedPresetId,
                fixtureId = selectedCase?.fixtureId ?? string.Empty,
                trajectoryId = selectedCase?.trajectoryId ?? string.Empty,
                comparison = selectedCase?.comparison ?? RenderingRegressionComparison.Depth,
                comparisonName = (selectedCase?.comparison ?? RenderingRegressionComparison.Depth).ToString(),
                applicablePasses = selectedCase?.applicablePasses ?? Array.Empty<string>(),
                applicableOutputs = selectedCase?.applicableOutputs ?? Array.Empty<string>(),
                executionPath = executionPath,
                executionPathName = executionPath.ToString(),
                renderingPath = renderingPath,
                renderingPathName = renderingPath.ToString(),
                requestedRendererModeName = rendererObservation.RequestedModeName,
                configuredRendererModeName = rendererObservation.ConfiguredModeName,
                actualRendererModeName = rendererObservation.ActualModeName,
                rendererDataName = rendererObservation.RendererDataName,
                rendererModeVerified = rendererObservation.Verified,
                rendererModeReason = rendererObservation.Reason,
                status = status,
                reason = reason,
                requestedMask = m_Resolution.Requested.ToString(),
                effectiveMask = m_Resolution.Effective.ToString(),
                timeSeconds = m_Clock.TimeSeconds,
                stepIndex = m_Clock.StepIndex,
                seed = GetSelectedPreset()?.seed ?? 0,
                renderedSampleCount = renderedSamples,
                imagePath = imagePath,
            });
            LastCapturePath = RenderingRegressionResultRecorder.Save(run);
            RefreshStateLabel();
            return LastCapturePath;
        }

        private bool TryCaptureLinearFrame(
            string runId,
            Camera camera,
            out string imagePath,
            out int renderedSamples,
            out string reason)
        {
            imagePath = string.Empty;
            renderedSamples = 0;
            reason = string.Empty;
            if (camera == null)
            {
                reason = "Capture camera is missing; automated evaluator has not run.";
                return false;
            }

            const int width = 1280;
            const int height = 720;
            RenderTexture target = RenderTexture.GetTemporary(
                width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            var readback = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                readback.Apply(false, false);
                Color32[] pixels = readback.GetPixels32();
                Color32 background = camera.clearFlags == CameraClearFlags.SolidColor
                    ? (Color32)camera.backgroundColor.linear
                    : pixels[0];
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color32 pixel = pixels[index];
                    int difference = Mathf.Abs(pixel.r - background.r) +
                                     Mathf.Abs(pixel.g - background.g) +
                                     Mathf.Abs(pixel.b - background.b);
                    if (difference > 24)
                    {
                        renderedSamples++;
                    }
                }

                string directory = RenderingRegressionResultRecorder.GetRunDirectory(runId);
                Directory.CreateDirectory(directory);
                imagePath = Path.Combine(
                    directory, selectedCaseId + "-" + selectedPresetId + "-linear.png");
                File.WriteAllBytes(imagePath, readback.EncodeToPNG());
                reason = renderedSamples > 0
                    ? "Linear frame and rendered-sample evidence captured; expected-value evaluator has not run."
                    : "Linear frame captured but rendered-sample evidence is zero; expected-value evaluator has not run.";
                return true;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                if (Application.isPlaying)
                {
                    Destroy(readback);
                }
                else
                {
                    DestroyImmediate(readback);
                }
            }
        }

        private static Camera ResolveCaptureCamera()
        {
            Camera camera = Camera.main;
            return camera != null ? camera : FindAnyObjectByType<Camera>();
        }

        private void AcquireGlobals()
        {
            if (m_OwnsGlobals)
            {
                return;
            }

            m_PreviousEnabled = Shader.GetGlobalInteger(s_DiagnosticEnabledId);
            m_PreviousMask = Shader.GetGlobalInteger(s_DiagnosticMaskId);
            m_OwnsGlobals = true;
        }

        private void ApplyMask()
        {
            m_Resolution = RenderingRegressionMaskResolver.Resolve(
                maskPreset, selectedFeature, customMask, supportedFeatures, availableFeatures);
            Shader.SetGlobalInteger(s_DiagnosticEnabledId, diagnosticsEnabled ? 1 : 0);
            Shader.SetGlobalInteger(s_DiagnosticMaskId, (int)m_Resolution.Effective);
        }

        private void RestoreGlobals()
        {
            if (!m_OwnsGlobals)
            {
                return;
            }

            Shader.SetGlobalInteger(s_DiagnosticEnabledId, m_PreviousEnabled);
            Shader.SetGlobalInteger(s_DiagnosticMaskId, m_PreviousMask);
            m_OwnsGlobals = false;
        }

        private void ApplyExecutionPath()
        {
            if (gameObjectFixtureRoot != null)
            {
                gameObjectFixtureRoot.SetActive(
                    executionPath == RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            }
            if (ecsFixtureRoot != null)
            {
                ecsFixtureRoot.SetActive(
                    executionPath == RenderingRegressionExecutionPath.EcsOmniBrg);
            }
            if (vfxFixtureRoot != null)
            {
                vfxFixtureRoot.SetActive(
                    executionPath == RenderingRegressionExecutionPath.VfxMonoBehaviour ||
                    executionPath == RenderingRegressionExecutionPath.EcsVfxHybrid);
            }
        }

        private void BuildUi()
        {
            if (document == null)
            {
                document = GetComponent<UIDocument>();
            }

            VisualElement root = document == null ? null : document.rootVisualElement;
            if (root == null)
            {
                return;
            }

            root.Clear();
            root.style.width = 420f;
            root.style.paddingLeft = 12f;
            root.style.paddingRight = 12f;
            root.style.paddingTop = 8f;
            root.style.paddingBottom = 8f;
            root.style.backgroundColor = new Color(0.04f, 0.05f, 0.07f, 0.92f);

            root.Add(new Label("Omni Rendering Regression"));
            var caseField = new DropdownField(
                "Case", m_Cases.Select(item => item.id).ToList(),
                Math.Max(0, m_Cases.ToList().FindIndex(item => item.id == selectedCaseId)));
            caseField.RegisterValueChangedCallback(evt => SelectCase(evt.newValue));
            root.Add(caseField);

            var presetField = new DropdownField(
                "Preset", m_Presets.Select(item => item.id).ToList(),
                Math.Max(0, m_Presets.ToList().FindIndex(item => item.id == selectedPresetId)));
            presetField.RegisterValueChangedCallback(evt => SelectPreset(evt.newValue));
            root.Add(presetField);

            var executionField = new DropdownField(
                "Execution Path",
                Enum.GetNames(typeof(RenderingRegressionExecutionPath)).ToList(),
                (int)executionPath);
            executionField.RegisterValueChangedCallback(evt =>
            {
                if (Enum.TryParse(evt.newValue, out RenderingRegressionExecutionPath path))
                {
                    SelectExecutionPath(path);
                }
            });
            root.Add(executionField);

            var rendererField = new DropdownField(
                "Renderer Request",
                Enum.GetNames(typeof(RenderingRegressionRenderingMode)).ToList(),
                (int)renderingMode);
            rendererField.RegisterValueChangedCallback(evt =>
            {
                if (Enum.TryParse(evt.newValue, out RenderingRegressionRenderingMode mode))
                {
                    SelectRenderingMode(mode);
                }
            });
            root.Add(rendererField);

            var buttons = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            buttons.Add(new Button(PlayTimeline) { text = "Play" });
            buttons.Add(new Button(PauseTimeline) { text = "Pause" });
            buttons.Add(new Button(ResetTimeline) { text = "Rewind" });
            buttons.Add(new Button(StepTimeline) { text = "Step" });
            buttons.Add(new Button(SelectAbBaseline) { text = "A" });
            buttons.Add(new Button(SelectAbCandidate) { text = "B" });
            buttons.Add(new Button(() => CaptureCurrent()) { text = "Capture" });
            root.Add(buttons);

            var diagnosticToggle = new Toggle("Diagnostic Mask") { value = diagnosticsEnabled };
            diagnosticToggle.RegisterValueChangedCallback(evt =>
                ConfigureMask(evt.newValue, maskPreset, selectedFeature, customMask));
            root.Add(diagnosticToggle);

            m_StateLabel = new Label();
            root.Add(m_StateLabel);
            RefreshStateLabel();
        }

        private void RefreshStateLabel()
        {
            if (m_StateLabel == null)
            {
                return;
            }

            RenderingRegressionRendererModeObservation rendererObservation =
                RenderingRegressionRendererModeValidator.Inspect(
                    ResolveCaptureCamera(), renderingMode);
            m_StateLabel.text =
                $"{selectedCaseId} / {selectedPresetId}\n" +
                $"{executionPath} → {renderingPath}\n" +
                $"Renderer requested={rendererObservation.RequestedModeName} " +
                $"actual={rendererObservation.ActualModeName} " +
                $"verified={rendererObservation.Verified}\n" +
                $"t={m_Clock.TimeSeconds:F3}s step={m_Clock.StepIndex}\n" +
                $"Mask requested={m_Resolution.Requested}\n" +
                $"Mask effective={m_Resolution.Effective}\n" +
                (string.IsNullOrEmpty(m_Resolution.Reason) ? string.Empty : m_Resolution.Reason) +
                (string.IsNullOrEmpty(LastCapturePath) ? string.Empty : "\n" + LastCapturePath);
        }

        private void ValidateSelections()
        {
            RenderingRegressionCase selected = m_Cases.FirstOrDefault(item => item.id == selectedCaseId) ?? m_Cases[0];
            selectedCaseId = selected.id;
            if (m_Presets.All(item => item.id != selectedPresetId))
            {
                selectedPresetId = selected.defaultPresetId;
            }
        }

        private RenderingRegressionPreset GetSelectedPreset() =>
            m_Presets.FirstOrDefault(item => item.id == selectedPresetId);
    }
}
