using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;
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
        [SerializeField] private RenderingRegressionFixtureDriver fixtureDriver;
        [SerializeField] private Camera captureCamera;

        private readonly RenderingRegressionClock m_Clock = new();
        private IReadOnlyList<RenderingRegressionCase> m_Cases;
        private IReadOnlyList<RenderingRegressionPreset> m_Presets;
        private IReadOnlyList<RenderingRegressionScale> m_Scales;
        private RenderingRegressionExecutionContext m_ExecutionContext;
        private bool m_HasExecutionContext;
        private string m_ContextReason = string.Empty;
        private bool m_CaptureInProgress;
        private int m_ConfiguredInstanceCount = 1;
        private bool m_ParticleCountFromCase;
        private bool m_RendererSelected;
        private string m_RendererSelectionReason = string.Empty;
        private bool m_InstanceConfigurationSucceeded = true;
        private string m_InstanceConfigurationReason = string.Empty;
        private RenderingRegressionMaskResolution m_Resolution;
        private Label m_StateLabel;
        private DropdownField m_CaseField;
        private Label m_ExpectationLabel;
        private SliderInt m_ParticleSlider;
        private DropdownField m_PresetField;
        private DropdownField m_ExecutionField;
        private DropdownField m_RendererField;
        private Toggle m_DiagnosticToggle;
        private object m_ObservedRenderer;
        private VisualElement m_HostSection;
        private int m_PreviousEnabled;
        private int m_PreviousMask;
        private bool m_OwnsGlobals;

        public string LastCapturePath { get; private set; }
        public Color32[] LastCapturePixels { get; private set; } = Array.Empty<Color32>();

        public RenderingRegressionClock Clock => m_Clock;
        public string SelectedCaseId => selectedCaseId;
        public string SelectedPresetId => selectedPresetId;
        public RenderingRegressionMaskResolution MaskResolution => m_Resolution;
        public RenderingRegressionExecutionPath ExecutionPath => executionPath;
        public RenderingRegressionRenderingPath RenderingPath => renderingPath;
        public RenderingRegressionRenderingMode RenderingMode => renderingMode;
        public double FixedDeltaSeconds => GetSelectedPreset()?.fixedDeltaSeconds ?? (1d / 60d);
        public bool HasExecutionContext => m_HasExecutionContext;
        public string ExecutionContextReason => m_ContextReason;
        public bool IsCaptureInProgress => m_CaptureInProgress;
        public Camera CaptureCamera => captureCamera;

        /// <summary>画面の粒子数スライダーの範囲です（bridge自体は1〜100,000を受ける）。</summary>
        public const int ParticleCountMinimum = 1;
        public const int ParticleCountMaximum = 1024;

        /// <summary>選んでいるCaseの「こう見えるはず」（言語に合わせた表示文）。</summary>
        public string SelectedCaseExpectation
        {
            get
            {
                RenderingRegressionCase item = m_Cases?.FirstOrDefault(c => c.id == selectedCaseId);
                return item == null ? string.Empty : OmniVerificationUiText.CaseExpectation(item.expectation);
            }
        }

        /// <summary>選んでいるCaseがVFX Graphの粒子を使う（粒子数を変えられる）か。</summary>
        public bool SelectedCaseUsesParticles => UsesParticles(m_Cases?.FirstOrDefault(c => c.id == selectedCaseId));

        public int ConfiguredParticleCount => m_ConfiguredInstanceCount;

        private static bool UsesParticles(RenderingRegressionCase item) =>
            item != null && item.fixtureId != null &&
            item.fixtureId.StartsWith("VFX_", StringComparison.Ordinal);

        private void Awake()
        {
            EnsureDefinitions();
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
            SelectRenderer();
            ResolveExecutionContext();
            OmniVerificationSceneControls.PanelCreated -= OnScenePanelCreated;
            OmniVerificationSceneControls.PanelCreated += OnScenePanelCreated;
            BuildUi();
        }

        private void Update()
        {
            RenderingRegressionPreset preset = GetSelectedPreset();
            if (preset != null && m_Clock.AdvanceFrame(
                    unchecked((ulong)Time.frameCount), preset.fixedDeltaSeconds))
            {
                fixtureDriver?.ApplyCurrent();
                RefreshStateLabel();
            }
            else if (!ReferenceEquals(ResolveObservedRenderer(), m_ObservedRenderer))
            {
                // Suiteや診断がCameraのRendererを直接替えても、「実際=」を古いまま残さない。
                RefreshStateLabel();
            }
        }

        private void OnDisable()
        {
            OmniVerificationSceneControls.PanelCreated -= OnScenePanelCreated;
            if (m_HostSection != null)
            {
                m_HostSection.RemoveFromHierarchy();
                m_HostSection = null;
            }

            RestoreGlobals();
        }

        public bool SelectCase(string caseId)
        {
            EnsureDefinitions();
            RenderingRegressionCase candidate = m_Cases.FirstOrDefault(item => item.id == caseId);
            if (candidate == null)
            {
                return false;
            }

            selectedCaseId = candidate.id;
            selectedPresetId = candidate.defaultPresetId;

            // 粒子1個は数画素の点にしか見えないので、Caseごとの既定の粒子数にする（Suiteは直後に自分の件数で上書きする）。
            if (UsesParticles(candidate))
            {
                ApplyParticleCount(candidate.defaultParticleCount);
                m_ParticleCountFromCase = true;
            }
            else if (m_ParticleCountFromCase)
            {
                // 粒子のCaseで選んだ件数を、粒子を使わないCaseの結果に残さない。
                ApplyParticleCount(1);
                m_ParticleCountFromCase = false;
            }

            ResetTimeline();
            ResolveExecutionContext();
            SyncUi();
            return true;
        }

        public bool SelectPreset(string presetId)
        {
            EnsureDefinitions();
            if (m_Presets.All(item => item.id != presetId))
            {
                return false;
            }

            selectedPresetId = presetId;
            ResetTimeline();
            ResolveExecutionContext();
            SyncUi();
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
            SyncUi();
        }

        public void SelectRenderingMode(RenderingRegressionRenderingMode mode)
        {
            renderingMode = mode;
            SelectRenderer();
            SyncUi();
        }

        public void ConfigureExecutionRoots(
            GameObject gameObjectRoot,
            GameObject ecsRoot,
            GameObject vfxRoot,
            RenderingRegressionFixtureDriver driver = null)
        {
            gameObjectFixtureRoot = gameObjectRoot;
            ecsFixtureRoot = ecsRoot;
            vfxFixtureRoot = vfxRoot;
            fixtureDriver = driver;
            ApplyExecutionPath();
            ResolveExecutionContext();
        }

        public void ConfigureCaptureCamera(Camera camera)
        {
            captureCamera = camera;
            SelectRenderer();
            RefreshStateLabel();
        }

        // 回帰用 Renderer が有効な URP 資産に無いときは、撮影を Failed ではなく理由付きの Unsupported にする。
        private void SelectRenderer()
        {
            m_RendererSelected = RenderingRegressionRendererModeSelector.TrySelect(
                ResolveCaptureCamera(), renderingMode, out m_RendererSelectionReason);
        }

        public bool TryGetExecutionContext(out RenderingRegressionExecutionContext context)
        {
            context = m_ExecutionContext;
            return m_HasExecutionContext;
        }

        public bool ConfigureInstanceCount(int instanceCount, out string reason)
        {
            GameObject[] roots = executionPath switch
            {
                RenderingRegressionExecutionPath.EcsOmniBrg => new[] { ecsFixtureRoot },
                RenderingRegressionExecutionPath.VfxMonoBehaviour or
                RenderingRegressionExecutionPath.EcsVfxHybrid => new[] { vfxFixtureRoot },
                _ => Array.Empty<GameObject>(),
            };
            return ConfigureInstanceCountOn(roots, instanceCount, out reason);
        }

        /// <summary>
        /// VFX fixtureの粒子数を、実行経路にかかわらず書きます（Caseを選んだ時とスライダー用）。
        /// 反映にはVFXの再初期化が要るので、スライダーは続けて巻き戻します。
        /// </summary>
        public bool SetParticleCount(int count, out string reason)
        {
            int clamped = Mathf.Clamp(count, ParticleCountMinimum, ParticleCountMaximum);
            bool succeeded = ConfigureInstanceCountOn(new[] { vfxFixtureRoot }, clamped, out reason);
            m_ParticleSlider?.SetValueWithoutNotify(clamped);
            return succeeded;
        }

        // VFX fixtureの無いSceneでは何も書かない（件数の記録と設定の成否を、受け手が無いことで汚さない）。
        private void ApplyParticleCount(int count)
        {
            if (vfxFixtureRoot != null)
            {
                SetParticleCount(count, out _);
            }
        }

        private bool ConfigureInstanceCountOn(GameObject[] roots, int instanceCount, out string reason)
        {
            m_ConfiguredInstanceCount = instanceCount;
            reason = string.Empty;
            bool found = false;
            bool succeeded = true;
            foreach (GameObject root in roots)
            {
                if (root == null) continue;
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour is not IRenderingRegressionInstanceCountReceiver receiver)
                    {
                        continue;
                    }
                    found = true;
                    if (!receiver.ConfigureInstanceCount(instanceCount, out string receiverReason))
                    {
                        succeeded = false;
                        reason = string.IsNullOrEmpty(reason)
                            ? receiverReason
                            : reason + "; " + receiverReason;
                    }
                }
            }
            if (!found)
            {
                reason = "The selected execution path has no instance-count receiver.";
                m_InstanceConfigurationSucceeded = instanceCount == 1;
                m_InstanceConfigurationReason = reason;
                return m_InstanceConfigurationSucceeded;
            }
            m_InstanceConfigurationSucceeded = succeeded;
            m_InstanceConfigurationReason = reason;
            return succeeded;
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
            fixtureDriver?.ApplyCurrent();
            RefreshStateLabel();
        }

        public void StepTimeline()
        {
            RenderingRegressionPreset preset = GetSelectedPreset();
            if (preset != null)
            {
                m_Clock.Step(preset.fixedDeltaSeconds);
                fixtureDriver?.ApplyCurrent();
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
            SyncUi();
        }

        public void SelectAbBaseline()
        {
            ResetTimeline();
            ConfigureMask(true, RenderingRegressionMaskPreset.AllEnabled,
                selectedFeature, customMask);
        }

        public void SelectAbCandidate()
        {
            ResetTimeline();
            ConfigureMask(true, RenderingRegressionMaskPreset.DisableOnlySelected,
                selectedFeature, customMask);
        }

        public string CaptureCurrent()
        {
            if (!Application.isPlaying)
            {
                return "Capture requires the asynchronous Editor command or Play Mode runner.";
            }
            if (!m_CaptureInProgress)
            {
                StartCoroutine(CaptureCurrentAsync());
            }
            return "Asynchronous capture scheduled.";
        }

        public IEnumerator CaptureCurrentAsync(Action<string> completion = null)
        {
            if (m_CaptureInProgress)
            {
                completion?.Invoke(string.Empty);
                yield break;
            }
            m_CaptureInProgress = true;
            // 目視検証の配置を回帰の結果として撮らない。
            HubScaleDistanceInspectionController.ReleaseAll();
            string runId = RenderingRegressionResultRecorder.CreateRunId(DateTime.UtcNow);
            var run = new RenderingRegressionRun
            {
                schemaVersion = RenderingRegressionRun.CurrentSchemaVersion,
                suiteName = "Single",
                environment = RenderingRegressionEnvironment.Capture(runId),
            };
            try
            {
                RenderingRegressionResult result = null;
                yield return CaptureResultAsync(runId, value => result = value);
                if (result != null)
                {
                    run.results.Add(result);
                }
                LastCapturePath = RenderingRegressionResultRecorder.Save(run);
                completion?.Invoke(LastCapturePath);
            }
            finally
            {
                m_CaptureInProgress = false;
                RefreshStateLabel();
            }
        }

        public IEnumerator CaptureResultAsync(
            string runId,
            Action<RenderingRegressionResult> completion)
        {
            EnsureDefinitions();
            ResolveExecutionContext();
            // 有効な URP 資産は Play 中に切り替わりうるため、撮影の直前に選び直す。
            SelectRenderer();
            RenderingRegressionCase selectedCase =
                m_Cases.FirstOrDefault(item => item.id == selectedCaseId);
            RenderingRegressionPreset preset = GetSelectedPreset();
            Camera captureCamera = ResolveCaptureCamera();
            RenderingRegressionRendererModeObservation rendererObservation =
                RenderingRegressionRendererModeValidator.Inspect(captureCamera, renderingMode);
            RenderingRegressionStatus support =
                RenderingRegressionSupportPolicy.GetExecutionPathStatus(executionPath, out string reason);
            RenderingRegressionCaptureService.Capture capture = default;
            IRenderingRegressionVfxStateProvider vfxState = vfxFixtureRoot == null
                ? null
                : vfxFixtureRoot.GetComponentsInChildren<MonoBehaviour>(true)
                    .OfType<IRenderingRegressionVfxStateProvider>()
                    .FirstOrDefault();

            if (!m_HasExecutionContext)
            {
                support = RenderingRegressionStatus.Failed;
                reason = m_ContextReason;
            }
            else if (support != RenderingRegressionStatus.Unsupported && !m_RendererSelected)
            {
                support = RenderingRegressionStatus.Unsupported;
                reason = m_RendererSelectionReason;
            }
            else if (support != RenderingRegressionStatus.Unsupported &&
                     !m_InstanceConfigurationSucceeded)
            {
                // 経路そのものが使えない（Entities が無い等）ときは、受け手が無いことを
                // 失敗ではなく Unsupported の理由として残します。
                support = RenderingRegressionStatus.Failed;
                reason = m_InstanceConfigurationReason;
            }
            else if (support != RenderingRegressionStatus.Unsupported &&
                     rendererObservation.Status == RenderingRegressionStatus.Unsupported)
            {
                support = RenderingRegressionStatus.Unsupported;
                reason = rendererObservation.Reason;
            }
            else if (support != RenderingRegressionStatus.Unsupported)
            {
                string directory = RenderingRegressionResultRecorder.GetRunDirectory(runId);
                string fileName = string.Join("-", selectedCaseId, selectedPresetId,
                    renderingMode, executionPath) + "-linear.png";
                RenderingRegressionAuxiliaryBufferKind auxiliaryBuffers =
                    GetAuxiliaryBuffers(selectedCase);
                yield return RenderingRegressionCaptureService.CaptureLinearFrame(
                    captureCamera, 1280, 720, Path.Combine(directory, fileName),
                    auxiliaryBuffers,
                    value => capture = value);
                if (!capture.Succeeded)
                {
                    support = RenderingRegressionStatus.Failed;
                    reason = capture.Reason;
                }
            }

            LastCapturePixels = capture.Pixels ?? Array.Empty<Color32>();

            float screenError = float.NaN;
            float colorError = float.NaN;
            float depthCoverageInteriorError = float.NaN;
            float depthCoverageBoundaryError = float.NaN;
            float normalCoverageInteriorError = float.NaN;
            float normalCoverageBoundaryError = float.NaN;
            bool screenMeasurementAvailable = false;
            bool colorMeasurementAvailable = false;
            bool depthCoverageMeasurementAvailable = false;
            bool normalCoverageMeasurementAvailable = false;
            string comparisonSource = "Independent expected-value measurement unavailable";
            bool softParticleMeasurement = false;
            if (capture.Succeeded && selectedCase != null &&
                string.Equals(selectedCase.id, "SCL-001", StringComparison.Ordinal) &&
                fixtureDriver != null &&
                fixtureDriver.TryGetExpectedScreenWitness(1280, 720, out Vector2 expected) &&
                RenderingRegressionCaptureService.TryFindForegroundComponentCentroid(
                    capture.Pixels, 1280, 720, expected, out Vector2 observed, out _))
            {
                screenError = Vector2.Distance(expected, observed);
                screenMeasurementAvailable = true;
                comparisonSource =
                    "Logical D-normalized fixture witness projected independently from camera FOV";
            }
            else if (capture.Succeeded && selectedCase != null &&
                string.Equals(selectedCase.family, "DEP", StringComparison.Ordinal) &&
                fixtureDriver != null &&
                fixtureDriver.TryGetExpectedDepthOrderingWitness(
                    1280, 720, out Vector2 depthWitness, out bool expectedRed) &&
                RenderingRegressionCaptureService.TryMeasureRedBlueTargetIdError(
                    capture.Pixels, 1280, 720, depthWitness, expectedRed, out colorError))
            {
                colorMeasurementAvailable = true;
                comparisonSource =
                    "Logical ray-plane nearest intersection versus red/blue target ID at witness";
            }
            else if (capture.Succeeded && selectedCase != null &&
                string.Equals(selectedCase.fixtureId, RenderingRegressionSoftParticleFixture.FixtureName,
                    StringComparison.Ordinal) &&
                TryGetSoftParticleExpectation(captureCamera, out float expectedFade))
            {
                float measuredFade = RenderingRegressionSoftParticleFixture.MeasureFade(capture.Pixels);
                colorError = Mathf.Abs(measuredFade - expectedFade);
                colorMeasurementAvailable = true;
                softParticleMeasurement = true;
                comparisonSource = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Soft particle opacity over an opaque receiver at a known depth offset " +
                    "(expected {0:0.000}, measured {1:0.000})",
                    expectedFade,
                    measuredFade);
            }

            float screenTolerance = selectedCase != null && screenMeasurementAvailable
                ? selectedCase.screenPositionTolerancePixels
                : float.NaN;
            float colorTolerance = selectedCase != null && colorMeasurementAvailable
                ? preset?.colorAbsoluteTolerance ?? float.NaN
                : float.NaN;
            // 結果に記録する許容差も、判定に使った値にそろえます。
            float recordedColorTolerance = preset?.colorAbsoluteTolerance ?? float.NaN;
            if (softParticleMeasurement)
            {
                colorTolerance = RenderingRegressionSoftParticleFixture.FadeTolerance;
                recordedColorTolerance = colorTolerance;
            }

            RenderingRegressionCaptureService.AuxiliaryEvidence auxiliary =
                capture.Auxiliary ?? new RenderingRegressionCaptureService.AuxiliaryEvidence();
            bool measuresBufferCoverage = selectedCase != null &&
                (string.Equals(selectedCase.family, "BUF", StringComparison.Ordinal) ||
                 string.Equals(selectedCase.id, "ALP-001", StringComparison.Ordinal));
            if (capture.Succeeded && measuresBufferCoverage && auxiliary.DepthAvailable)
            {
                depthCoverageMeasurementAvailable = RenderingRegressionCaptureService
                    .TryMeasureAuxiliaryCoverageError(
                        capture.Pixels, auxiliary.DepthPixels, 1280, 720,
                        RenderingRegressionAuxiliaryBufferKind.Depth,
                        out depthCoverageInteriorError,
                        out depthCoverageBoundaryError);
            }
            if (capture.Succeeded && measuresBufferCoverage && auxiliary.NormalsAvailable)
            {
                normalCoverageMeasurementAvailable = RenderingRegressionCaptureService
                    .TryMeasureAuxiliaryCoverageError(
                        auxiliary.DepthPixels,
                        RenderingRegressionAuxiliaryBufferKind.Depth,
                        auxiliary.NormalPixels,
                        RenderingRegressionAuxiliaryBufferKind.Normals,
                        1280, 720,
                        out normalCoverageInteriorError,
                        out normalCoverageBoundaryError);
            }
            if (depthCoverageMeasurementAvailable || normalCoverageMeasurementAvailable)
            {
                comparisonSource =
                    "Forward target mask versus URP Depth/DepthNormals outside fixed 1 px boundary band";
            }
            if (support != RenderingRegressionStatus.Unsupported &&
                support != RenderingRegressionStatus.Failed &&
                !TryValidateAuxiliaryAvailability(auxiliary, out string auxiliaryReason))
            {
                support = RenderingRegressionStatus.Failed;
                reason = auxiliaryReason;
            }

            var evaluationInput = new RenderingRegressionEvaluationInput
            {
                RenderedSampleCount = capture.RenderedSampleCount,
                ScreenErrorPixels = screenError,
                ScreenTolerancePixels = screenTolerance,
                ColorAbsoluteError = colorError,
                ColorTolerance = colorTolerance,
                DepthCoverageInteriorError = depthCoverageInteriorError,
                NormalCoverageInteriorError = normalCoverageInteriorError,
                DepthCoverageTolerance = depthCoverageMeasurementAvailable
                    ? 0.001f
                    : float.NaN,
                NormalCoverageTolerance = normalCoverageMeasurementAvailable
                    ? 0.001f
                    : float.NaN,
                RequiresVfxParticles = RenderingRegressionExecutionBackends.RequiresVfxGraph(executionPath),
                AliveVfxParticleCount = vfxState?.AliveParticleCount ?? 0,
            };
            RenderingRegressionEvaluationResult evaluation =
                support == RenderingRegressionStatus.Unsupported ||
                support == RenderingRegressionStatus.Failed
                    ? new RenderingRegressionEvaluationResult(support, reason, 0)
                    : RenderingRegressionEvaluator.Evaluate(evaluationInput);
            completion?.Invoke(new RenderingRegressionResult
            {
                caseId = selectedCaseId,
                presetId = selectedPresetId,
                fixtureId = selectedCase?.fixtureId ?? string.Empty,
                expectation = selectedCase?.expectation ?? string.Empty,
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
                status = evaluation.Status,
                reason = evaluation.Reason,
                requestedMask = m_Resolution.Requested.ToString(),
                effectiveMask = m_Resolution.Effective.ToString(),
                timeSeconds = m_Clock.TimeSeconds,
                stepIndex = m_Clock.StepIndex,
                seed = preset?.seed ?? 0,
                screenErrorPixels = screenError,
                motionErrorPixels = float.NaN,
                normalErrorDegrees = float.NaN,
                relativePositionError = float.NaN,
                colorAbsoluteError = colorError,
                screenMeasurementAvailable = screenMeasurementAvailable,
                colorMeasurementAvailable = colorMeasurementAvailable,
                depthCoverageInteriorError = depthCoverageInteriorError,
                depthCoverageBoundaryError = depthCoverageBoundaryError,
                normalCoverageInteriorError = normalCoverageInteriorError,
                normalCoverageBoundaryError = normalCoverageBoundaryError,
                depthCoverageMeasurementAvailable = depthCoverageMeasurementAvailable,
                normalCoverageMeasurementAvailable = normalCoverageMeasurementAvailable,
                bufferCoverageTolerance = 0.001f,
                screenTolerancePixels = selectedCase?.screenPositionTolerancePixels ?? float.NaN,
                motionTolerancePixels = selectedCase?.motionVectorTolerancePixels ?? float.NaN,
                normalToleranceDegrees = selectedCase?.normalToleranceDegrees ?? float.NaN,
                relativePositionTolerance = selectedCase?.relativePositionTolerance ?? float.NaN,
                colorAbsoluteTolerance = recordedColorTolerance,
                comparisonSource = comparisonSource,
                configuredInstanceCount = m_ConfiguredInstanceCount,
                instanceConfigurationSucceeded = m_InstanceConfigurationSucceeded,
                instanceConfigurationReason = m_InstanceConfigurationReason,
                renderedSampleCount = capture.RenderedSampleCount,
                activeVfxEffectCount = vfxState?.ActiveEffectCount ?? 0,
                aliveVfxParticleCount = vfxState?.AliveParticleCount ?? 0,
                vfxSimulationGeneration = vfxState?.SimulationGeneration ?? 0U,
                vfxLastSimulatedStep = vfxState?.LastSimulatedStep ?? 0U,
                imagePath = capture.ImagePath,
                depthBufferImagePath = auxiliary.DepthImagePath,
                normalBufferImagePath = auxiliary.NormalImagePath,
                motionVectorBufferImagePath = auxiliary.MotionVectorImagePath,
                depthBufferRequested =
                    (auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.Depth) != 0,
                normalBufferRequested =
                    (auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.Normals) != 0,
                motionVectorBufferRequested =
                    (auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.MotionVectors) != 0,
                depthBufferAvailable = auxiliary.DepthAvailable,
                normalBufferAvailable = auxiliary.NormalsAvailable,
                motionVectorBufferAvailable = auxiliary.MotionVectorsAvailable,
                depthBufferSampleCount = auxiliary.DepthSampleCount,
                normalBufferSampleCount = auxiliary.NormalSampleCount,
                motionVectorBufferSampleCount = auxiliary.MotionVectorSampleCount,
                auxiliaryBufferReason = auxiliary.Reason,
            });
        }

        private static bool TryValidateAuxiliaryAvailability(
            RenderingRegressionCaptureService.AuxiliaryEvidence auxiliary,
            out string reason)
        {
            reason = string.Empty;
            if (auxiliary == null)
            {
                reason = "Auxiliary buffer evidence is missing.";
                return false;
            }

            var missing = new List<string>();
            if ((auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.Depth) != 0 &&
                !auxiliary.DepthAvailable)
            {
                missing.Add("Depth");
            }
            if ((auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.Normals) != 0 &&
                !auxiliary.NormalsAvailable)
            {
                missing.Add("Normals");
            }
            if ((auxiliary.Requested & RenderingRegressionAuxiliaryBufferKind.MotionVectors) != 0 &&
                !auxiliary.MotionVectorsAvailable)
            {
                missing.Add("MotionVectors");
            }
            if (missing.Count == 0)
            {
                return true;
            }

            reason = "Required auxiliary buffers are unavailable: " +
                     string.Join(", ", missing) + ". " + auxiliary.Reason;
            return false;
        }

        private static RenderingRegressionAuxiliaryBufferKind GetAuxiliaryBuffers(
            RenderingRegressionCase regressionCase)
        {
            if (regressionCase == null)
            {
                return RenderingRegressionAuxiliaryBufferKind.None;
            }

            RenderingRegressionFeature features = regressionCase.requiredFeatures;
            RenderingRegressionAuxiliaryBufferKind buffers =
                RenderingRegressionAuxiliaryBufferKind.None;
            if ((features & (RenderingRegressionFeature.DepthWrite |
                             RenderingRegressionFeature.DepthReconstruction)) != 0)
            {
                buffers |= RenderingRegressionAuxiliaryBufferKind.Depth;
            }
            if ((features & RenderingRegressionFeature.Normals) != 0)
            {
                buffers |= RenderingRegressionAuxiliaryBufferKind.Normals;
            }
            if ((features & (RenderingRegressionFeature.MotionVectors |
                             RenderingRegressionFeature.VfxMotionVectors)) != 0)
            {
                buffers |= RenderingRegressionAuxiliaryBufferKind.MotionVectors;
            }
            return buffers;
        }

        private Camera ResolveCaptureCamera()
        {
            if (captureCamera != null)
            {
                return captureCamera;
            }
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

        /// <summary>
        /// soft particle fixtureの期待不透明度です。粒子と受け面はどちらもカメラ面に正対するので、深度差は
        /// 受け面のずれ（Effectの前方）をカメラの前方へ射影した長さです。Effectの縮尺は受け面のずれと
        /// 薄める距離（bridgeが同じ縮尺で設定）の両方に掛かるので、比はGraph単位のままです。
        /// </summary>
        private bool TryGetSoftParticleExpectation(Camera camera, out float expected)
        {
            expected = 0f;
            if (camera == null || vfxFixtureRoot == null)
            {
                return false;
            }
            Transform effect = vfxFixtureRoot.transform.Find(RenderingRegressionSoftParticleFixture.FixtureName);
            if (effect == null)
            {
                return false;
            }
            float alignment = Vector3.Dot(camera.transform.forward, effect.forward);
            expected = RenderingRegressionSoftParticleFixture.ExpectedFade(
                RenderingRegressionSoftParticleFixture.ReceiverOffset * alignment,
                RenderingRegressionSoftParticleFixture.FadeDistance);
            return true;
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

            VisualElement ownRoot = document == null ? null : document.rootVisualElement;
            OmniVerificationSceneControls host = OmniVerificationSceneControls.Active;
            VisualElement content;
            if (host != null)
            {
                // 同じSceneの共通操作パネル（左端の1列）へ欄として入れる。1つのパネルなので、
                // ドロップダウンの一覧が別のパネルの下に隠れず、検証の対象も隠さない。
                if (ownRoot != null)
                {
                    ownRoot.Clear();
                    ownRoot.style.display = DisplayStyle.None;
                }

                if (m_HostSection != null)
                {
                    m_HostSection.RemoveFromHierarchy();
                }

                content = host.AddSection();
                m_HostSection = content;
            }
            else
            {
                if (ownRoot == null)
                {
                    return;
                }

                // 共通操作パネルが無いSceneだけ、自前のパネルを左端に置く。
                ownRoot.Clear();
                ownRoot.style.display = DisplayStyle.Flex;
                ownRoot.style.position = Position.Absolute;
                ownRoot.style.left = OmniVerificationUiVisibility.Margin;
                ownRoot.style.right = StyleKeyword.Auto;
                ownRoot.style.top = OmniVerificationUiVisibility.Margin;
                ownRoot.style.bottom = OmniVerificationUiVisibility.Margin;
                ownRoot.style.width = OmniVerificationSceneControls.PanelWidth;
                ownRoot.style.paddingLeft = 10f;
                ownRoot.style.paddingRight = 10f;
                ownRoot.style.paddingTop = 8f;
                ownRoot.style.paddingBottom = 8f;
                ownRoot.style.backgroundColor = OmniVerificationUiText.PanelColor;
                var scroll = new ScrollView(ScrollViewMode.Vertical);
                scroll.style.flexShrink = 1f;
                ownRoot.Add(scroll);
                content = scroll;
            }

            if (content == null)
            {
                return;
            }

            BuildControls(content);
        }

        /// <summary>選択欄・ボタン・状態欄を作るテスト入口です（UIDocumentやPlayを要しない）。</summary>
        internal void BuildControlsForTesting(VisualElement content)
        {
            EnsureDefinitions();
            BuildControls(content);
        }

        private void BuildControls(VisualElement content)
        {
            var title = new Label(OmniVerificationUiText.PanelTitle);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 6f;
            content.Add(title);

            // 値は識別子のまま、表示だけ「識別子 — 題名」にして、何を検証するかを分かるようにする。
            var caseField = new DropdownField(
                OmniVerificationUiText.CaseLabel, m_Cases.Select(item => item.id).ToList(),
                Math.Max(0, m_Cases.ToList().FindIndex(item => item.id == selectedCaseId)));
            caseField.formatListItemCallback = FormatCaseName;
            caseField.formatSelectedValueCallback = FormatCaseName;
            caseField.RegisterValueChangedCallback(evt => SelectCase(evt.newValue));
            OmniVerificationUiText.AttachHelp(caseField, OmniVerificationUiText.CaseHelp);
            content.Add(caseField);
            m_CaseField = caseField;

            // 何を見ればよいかが画面から分かるように、Caseの期待を選択欄の直下に出す。
            m_ExpectationLabel = new Label();
            m_ExpectationLabel.style.whiteSpace = WhiteSpace.Normal;
            m_ExpectationLabel.style.marginBottom = 4f;
            content.Add(m_ExpectationLabel);

            var particleSlider = new SliderInt(
                OmniVerificationUiText.ParticleCountLabel, ParticleCountMinimum, ParticleCountMaximum)
            {
                showInputField = true,
                value = Mathf.Clamp(m_ConfiguredInstanceCount, ParticleCountMinimum, ParticleCountMaximum),
            };
            particleSlider.RegisterValueChangedCallback(evt =>
            {
                SetParticleCount(evt.newValue, out _);
                ResetTimeline();
            });
            OmniVerificationUiText.AttachHelp(particleSlider, OmniVerificationUiText.ParticleCountHelp);
            content.Add(particleSlider);
            m_ParticleSlider = particleSlider;
            RefreshCaseDescription();

            var presetField = new DropdownField(
                OmniVerificationUiText.PresetLabel, m_Presets.Select(item => item.id).ToList(),
                Math.Max(0, m_Presets.ToList().FindIndex(item => item.id == selectedPresetId)));
            presetField.formatListItemCallback = OmniVerificationUiText.PresetName;
            presetField.formatSelectedValueCallback = OmniVerificationUiText.PresetName;
            presetField.RegisterValueChangedCallback(evt => SelectPreset(evt.newValue));
            OmniVerificationUiText.AttachHelp(presetField, OmniVerificationUiText.PresetHelp);
            content.Add(presetField);
            m_PresetField = presetField;

            var executionField = new DropdownField(
                OmniVerificationUiText.ExecutionPathLabel,
                Enum.GetNames(typeof(RenderingRegressionExecutionPath)).ToList(),
                (int)executionPath);
            executionField.formatListItemCallback = OmniVerificationUiText.ExecutionPathName;
            executionField.formatSelectedValueCallback = OmniVerificationUiText.ExecutionPathName;
            executionField.RegisterValueChangedCallback(evt =>
            {
                if (Enum.TryParse(evt.newValue, out RenderingRegressionExecutionPath path))
                {
                    SelectExecutionPath(path);
                }
            });
            OmniVerificationUiText.AttachHelp(executionField, OmniVerificationUiText.ExecutionPathHelp);
            content.Add(executionField);
            m_ExecutionField = executionField;

            var rendererField = new DropdownField(
                OmniVerificationUiText.RendererLabel,
                Enum.GetNames(typeof(RenderingRegressionRenderingMode)).ToList(),
                (int)renderingMode);
            rendererField.formatListItemCallback = OmniVerificationUiText.RendererName;
            rendererField.formatSelectedValueCallback = OmniVerificationUiText.RendererName;
            rendererField.RegisterValueChangedCallback(evt =>
            {
                if (Enum.TryParse(evt.newValue, out RenderingRegressionRenderingMode mode))
                {
                    SelectRenderingMode(mode);
                }
            });
            OmniVerificationUiText.AttachHelp(rendererField, OmniVerificationUiText.RendererHelp);
            content.Add(rendererField);
            m_RendererField = rendererField;

            var buttons = new VisualElement
            {
                style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap },
            };
            AddButton(buttons, "Play", PlayTimeline, OmniVerificationUiText.PlayHelp);
            AddButton(buttons, "Pause", PauseTimeline, OmniVerificationUiText.PlayHelp);
            AddButton(buttons, "Rewind", ResetTimeline, OmniVerificationUiText.PlayHelp);
            AddButton(buttons, "Step", StepTimeline, OmniVerificationUiText.PlayHelp);
            AddButton(buttons, "A", SelectAbBaseline, OmniVerificationUiText.AbHelp);
            AddButton(buttons, "B", SelectAbCandidate, OmniVerificationUiText.AbHelp);
            AddButton(buttons, "Capture", () => CaptureCurrent(), OmniVerificationUiText.CaptureHelp);
            content.Add(buttons);

            var diagnosticToggle = new Toggle(OmniVerificationUiText.DiagnosticMaskLabel) { value = diagnosticsEnabled };
            diagnosticToggle.RegisterValueChangedCallback(evt =>
                ConfigureMask(evt.newValue, maskPreset, selectedFeature, customMask));
            OmniVerificationUiText.AttachHelp(diagnosticToggle, OmniVerificationUiText.DiagnosticMaskHelp);
            content.Add(diagnosticToggle);
            m_DiagnosticToggle = diagnosticToggle;

            m_StateLabel = new Label();
            m_StateLabel.style.marginTop = 4f;
            content.Add(m_StateLabel);
            RefreshStateLabel();

            // 子要素を全部足してから、暗いままの既定テーマの文字色と小さい文字サイズを上書きする。
            OmniVerificationUiText.ApplyReadableTextStyle(content, OmniVerificationUiText.BaseFontSize);
            title.style.fontSize = OmniVerificationUiText.TitleFontSize;
            m_StateLabel.style.color = OmniVerificationUiText.HelpColor;
            m_StateLabel.style.fontSize = OmniVerificationUiText.HelpFontSize;
        }

        private static void AddButton(VisualElement parent, string key, Action clicked, string help)
        {
            var button = new Button(clicked) { text = OmniVerificationUiText.Button(key) };
            OmniVerificationUiText.AttachHelp(button, help);
            parent.Add(button);
        }

        private void OnScenePanelCreated(OmniVerificationSceneControls controls)
        {
            // 共通操作パネルが後から作られた（または作り直された）ときも、その欄へ入れ直す。
            m_HostSection = null;
            BuildUi();
        }

        private string FormatCaseName(string id)
        {
            RenderingRegressionCase item = m_Cases?.FirstOrDefault(c => c.id == id);
            return item == null ? id : id + " — " + OmniVerificationUiText.CaseTitle(item.title);
        }

        /// <summary>
        /// Suite、Editorの自動化、Scene生成がSelect系を呼んだときも、選択欄と状態欄を現在の値へ揃えます。
        /// 欄はUIの操作でしか更新されず、外から変えた後も古いCase・実行経路・Rendererを表示していた。
        /// </summary>
        private void SyncUi()
        {
            m_CaseField?.SetValueWithoutNotify(selectedCaseId);
            RefreshCaseDescription();
            m_PresetField?.SetValueWithoutNotify(selectedPresetId);
            m_ExecutionField?.SetValueWithoutNotify(executionPath.ToString());
            m_RendererField?.SetValueWithoutNotify(renderingMode.ToString());
            m_DiagnosticToggle?.SetValueWithoutNotify(diagnosticsEnabled);
            RefreshStateLabel();
        }

        /// <summary>期待文と粒子数スライダーを、選んでいるCaseに合わせます（粒子を使わないCaseでは粒子数を無効にする）。</summary>
        private void RefreshCaseDescription()
        {
            if (m_ExpectationLabel != null)
            {
                string expectation = SelectedCaseExpectation;
                m_ExpectationLabel.text = string.IsNullOrEmpty(expectation)
                    ? string.Empty
                    : OmniVerificationUiText.ExpectationLabel + ": " + expectation;
                m_ExpectationLabel.style.display = string.IsNullOrEmpty(expectation)
                    ? DisplayStyle.None : DisplayStyle.Flex;
                m_ExpectationLabel.style.color = OmniVerificationUiText.HelpColor;
                m_ExpectationLabel.style.fontSize = OmniVerificationUiText.HelpFontSize;
            }

            if (m_ParticleSlider != null)
            {
                bool particles = SelectedCaseUsesParticles;
                m_ParticleSlider.SetEnabled(particles);
                m_ParticleSlider.SetValueWithoutNotify(
                    Mathf.Clamp(m_ConfiguredInstanceCount, ParticleCountMinimum, ParticleCountMaximum));
            }
        }

        /// <summary>撮影Cameraが今使っているRendererです。表示の更新判定にだけ使います。</summary>
        private object ResolveObservedRenderer()
        {
            Camera camera = ResolveCaptureCamera();
            return camera != null &&
                camera.TryGetComponent(out UniversalAdditionalCameraData cameraData)
                    ? cameraData.scriptableRenderer
                    : null;
        }

        private void RefreshStateLabel()
        {
            if (m_StateLabel == null)
            {
                return;
            }

            m_ObservedRenderer = ResolveObservedRenderer();
            RenderingRegressionRendererModeObservation rendererObservation =
                RenderingRegressionRendererModeValidator.Inspect(
                    ResolveCaptureCamera(), renderingMode);
            bool ja = OmniVerificationUiText.Japanese;
            m_StateLabel.text =
                $"{selectedCaseId} / {selectedPresetId}\n" +
                $"{OmniVerificationUiText.ExecutionPathName(executionPath.ToString())} → {renderingPath}\n" +
                (ja ? "レンダラー: 要求=" : "Renderer requested=") +
                $"{OmniVerificationUiText.RendererName(rendererObservation.RequestedModeName)} " +
                (ja ? "実際=" : "actual=") +
                $"{OmniVerificationUiText.RendererName(rendererObservation.ActualModeName)} " +
                (ja ? "確認済み=" : "verified=") + $"{rendererObservation.Verified}\n" +
                (ja ? $"時刻={m_Clock.TimeSeconds:F3}秒 コマ={m_Clock.StepIndex}\n"
                    : $"t={m_Clock.TimeSeconds:F3}s step={m_Clock.StepIndex}\n") +
                (ja ? "実行条件=" : "Context=") +
                (m_HasExecutionContext ? (ja ? "準備完了" : "Ready") : (ja ? "不正" : "Invalid")) + " " +
                (ja ? "検証物=" : "Fixture=") + (m_HasExecutionContext ? m_ExecutionContext.FixtureId : "-") + "\n" +
                (ja ? "マスク要求=" : "Mask requested=") + $"{m_Resolution.Requested}\n" +
                (ja ? "マスク有効=" : "Mask effective=") + $"{m_Resolution.Effective}\n" +
                (string.IsNullOrEmpty(m_Resolution.Reason) ? string.Empty : m_Resolution.Reason) +
                (string.IsNullOrEmpty(LastCapturePath) ? string.Empty : "\n" + LastCapturePath);
        }

        private void ValidateSelections()
        {
            EnsureDefinitions();
            RenderingRegressionCase selected = m_Cases.FirstOrDefault(item => item.id == selectedCaseId) ?? m_Cases[0];
            selectedCaseId = selected.id;
            if (m_Presets.All(item => item.id != selectedPresetId))
            {
                selectedPresetId = selected.defaultPresetId;
            }
            ResolveExecutionContext();
        }

        private void ResolveExecutionContext()
        {
            EnsureDefinitions();
            RenderingRegressionCase selectedCase =
                m_Cases?.FirstOrDefault(item => item.id == selectedCaseId);
            RenderingRegressionPreset preset = GetSelectedPreset();
            RenderingRegressionScale scale = preset == null
                ? null
                : m_Scales?.FirstOrDefault(item => item.id == preset.scaleId);
            m_HasExecutionContext = RenderingRegressionExecutionContext.TryCreate(
                selectedCase, preset, scale, out m_ExecutionContext, out m_ContextReason);
            fixtureDriver?.ApplyCurrent();
        }

        private RenderingRegressionPreset GetSelectedPreset() =>
            m_Presets?.FirstOrDefault(item => item.id == selectedPresetId);

        private void EnsureDefinitions()
        {
            m_Cases ??= RenderingRegressionDefaults.CreateCases();
            m_Presets ??= RenderingRegressionDefaults.CreatePresets();
            m_Scales ??= RenderingRegressionDefaults.CreateScales();
        }
    }
}
