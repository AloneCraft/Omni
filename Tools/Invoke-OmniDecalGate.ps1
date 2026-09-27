param(
    [ValidateSet('run-decal-verification-tests', 'run-decal-input-only-tests', 'run-decal-surface-input-sequence', 'run-decal-checker-input-sequence', 'run-decal-preinput-without-demo', 'run-decal-preinput-with-persistent-demo', 'run-decal-preinput-with-legacy-demo', 'run-decal-flooruv-input-sequence', 'run-decal-demo-tests', 'run-legacy-floor-uv-demo-tests', 'run-decal-brg-rebuild-test', 'run-decal-brg-input-diagnostic', 'run-decal-brg-material-repeat-diagnostic', 'run-decal-brg-first-draw-after-import-diagnostic', 'run-decal-brg-checker-single', 'run-decal-brg-checker-single-forwardplus', 'run-decal-brg-checker-two-brg', 'run-decal-brg-checker-after-legacy', 'run-decal-brg-checker-prefix', 'run-decal-brg-checker-build-first', 'run-decal-brg-checker-import-update', 'run-decal-brg-checker-converter-only', 'run-decal-brg-checker-material-only', 'run-decal-brg-checker-import-only', 'run-decal-brg-checker-four-legacy', 'run-decal-brg-frame-diagnostic', 'run-decal-brg-graphics-trace', 'run-decal-brg-frame-debugger-pilot', 'run-shader-pipeline-validator-tests', 'check-generated-shader-errors',
        'capture-terminal-decal-octave-isolation', 'capture-terminal-decal-inputs', 'capture-terminal-lit-floor-calibration',
        'capture-terminal-decal-decomposition', 'capture-terminal-natural-gameview', 'capture-terminal-natural-floor-proof', 'run-logical-projection-regression-test',
        'generate-radial-user-lit-sidecar', 'capture-terminal-natural-shadow-control', 'run-functions-shader-comparison-tests', 'run-decal-brg-depth-priming-diagnostic', 'run-decal-brg-culling-factor-diagnostic', 'run-decal-brg-priming-factor-diagnostic', 'run-decal-brg-azimuth-sweep-diagnostic', 'run-decal-brg-opaque-color-diagnostic')]
    [Parameter(Mandatory = $true)][string]$Command,
    [int]$TimeoutSeconds = 600
)

# 各要求の応答とXMLを固有ディレクトリへ保存し、次のGateによる上書きと古い合否の混同を防ぐ。
$ErrorActionPreference = 'Stop'
$decalRoot = Split-Path -Parent $PSScriptRoot
$decalStarted = [DateTime]::UtcNow
$decalRun = $decalStarted.ToString('yyyyMMdd-HHmmss-fff') + '-' + $Command
$decalOutput = Join-Path $decalRoot ('TestResults\DecalAcceptance\' + $decalRun)
New-Item -ItemType Directory -Path $decalOutput | Out-Null
$decalSources = @(
    'Assets/Omni/Runtime/RadialCamera.cs',
    'Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs',
    'Assets/Development/Tests/EditMode/OmniManager/RadialViewScaleFeedbackTests.cs',
    'Assets/Omni/Editor/Manager/Hlsl/HlslRadialDepthRewrite.cs',
    'Assets/Omni/Editor/Manager/Hlsl/HlslSidecarMaterializer.cs',
    'Assets/Omni/Editor/Manager/Hlsl/HlslRewriteRules.cs',
    'Assets/Omni/Converter/OmniShaderGraphInjector.cs',
    'Assets/Omni/Converter/RadialMaterialPreparationService.cs',
    'Assets/Omni/Converter/RadialMaterialConverter.cs',
    'Assets/Omni/Converter/AssemblyInfo.cs',
    'Assets/Omni/Editor/Manager/OmniShaderGenerator.cs',
    'Assets/Omni/Runtime/Sharders/RadialInject.hlsl',
    'Assets/Omni/Runtime/Sharders/RadialWarpNode.hlsl',
    'Assets/Omni/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl',
    'Assets/Omni/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl',
    'Assets/Omni/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalVerificationSceneTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalLegacyFloorUvDemoTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FloorUvDemoPersistenceTests.cs',
    'Assets/Omni/Verification/Editor/LegacyFloorUvDemoBuilder.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgFrameBoundaryDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgGraphicsStateTraceDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgDepthPrimingDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgOpaqueColorDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/OpaqueColorCaptureObserver.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgFrameDebuggerPilotTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgFirstDrawAfterImportDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgFactorControlDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/DecalBrgAzimuthSweepDiagnosticTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FrameDebuggerSingleCaptureObserver.cs',
    'Assets/Development/Tests/EditMode/OmniManager/ShaderPatcherCorpusTests.cs',
    'Assets/Omni/Verification/Editor/DecalVerificationSceneBuilder.cs',
    'Assets/Omni/Verification/Editor/DecalOctaveDemoWindow.cs',
    'Assets/Omni/Verification/Editor/FunctionsShaderComparisonWindow.cs',
    'Assets/Omni/Verification/Editor/FunctionsShaderComparisonSession.cs',
    'Assets/Omni/Verification/Editor/FunctionsSingleShaderComparisonSession.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FunctionsShaderComparisonSessionTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FunctionsShaderComparisonGpuTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FunctionsSingleShaderComparisonSessionTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FunctionsSingleShaderComparisonGpuTests.cs',
    'Assets/Development/Tests/EditMode/OmniVerification/FunctionsSingleShaderComparisonSceneGpuTests.cs',
    'Assets/Omni/Verification/Runtime/LightingVerificationCaptureService.cs',
    'Assets/Omni/Verification/Runtime/AssemblyInfo.cs',
    'Assets/Development/Tools/Editor/ProjectAutomation/TerminalDecalInputCapture.cs',
    'Assets/Development/Tools/Editor/ProjectAutomation/TerminalGameViewOctaveCapture.cs',
    'Assets/Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs'
)
$decalSources += @(
    'Assets/Omni/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs',
    'Assets/Scenes/Terminal/TerminalScene.unity',
    'Assets/Scenes/Terminal/TerminalScene.unity.meta',
    'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl',
    'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl',
    'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl'
)
foreach ($decalProbeIndex in 0..6) {
    $decalProbe = "Assets/Scenes/Terminal/TerminalScene/ReflectionProbe-$decalProbeIndex.exr"
    $decalSources += $decalProbe, ($decalProbe + '.meta')
}
$decalFingerprint = @{}
foreach ($decalSource in $decalSources) {
    $decalFingerprint[$decalSource] = (Get-FileHash -LiteralPath (Join-Path $decalRoot $decalSource) -Algorithm SHA256).Hash
}
$decalFingerprint | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $decalOutput 'sources.json') -Encoding UTF8
$decalResponse = & (Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1') -Command $Command -TimeoutSeconds $TimeoutSeconds -PassThru
$decalResponse | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $decalOutput 'response.json') -Encoding UTF8
if ($Command.StartsWith('run-')) {
    $decalXml = Join-Path $decalRoot 'Temp\OmniOpenEditorAutomation\TestResults.xml'
    if (-not (Test-Path -LiteralPath $decalXml) -or (Get-Item -LiteralPath $decalXml).LastWriteTimeUtc -lt $decalStarted) {
        throw "Current request has no fresh NUnit XML: $decalOutput"
    }
    Copy-Item -LiteralPath $decalXml -Destination (Join-Path $decalOutput 'results.xml')
    [xml]$decalTests = Get-Content -Raw -Encoding UTF8 -LiteralPath $decalXml
    $decalSuite = $decalTests.DocumentElement
    if ($decalSuite.result -ne 'Passed' -or [int]$decalSuite.failed -ne 0 -or [int]$decalSuite.total -le 0) {
        throw "Gate failed. Saved XML: $decalOutput\results.xml"
    }
    # 全体の緑表示だけでは、フィルターから追加テストが漏れたことを検出できない。
    $decalRequiredMethods = if ($Command -eq 'run-decal-brg-frame-debugger-pilot') {
        @{
            'Omni.Verification.Tests.DecalBrgFrameDebuggerPilotTests.EventLabels_OriginalSurfaceInputs' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-opaque-color-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgOpaqueColorDiagnosticTests.ObservedBefore_OriginalSurfaceInputs' = 1
            'Omni.Verification.Tests.DecalBrgOpaqueColorDiagnosticTests.Control_OriginalSurfaceInputs' = 1
            'Omni.Verification.Tests.DecalBrgOpaqueColorDiagnosticTests.ObservedAfter_OriginalSurfaceInputs' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-culling-factor-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgFactorControlDiagnosticTests.Culling_OverlayOnOffOn' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-priming-factor-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgFactorControlDiagnosticTests.DepthPriming_ForcedDisabledForced' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-azimuth-sweep-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgAzimuthSweepDiagnosticTests.HorizontalRing_12AzimuthsWithZeroAnchors' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-depth-priming-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgDepthPrimingDiagnosticTests.ForcedDisabledRoundTripPreservesFirstColorDraw' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-graphics-trace') {
        @{
            'Omni.Verification.Tests.DecalBrgGraphicsStateTraceDiagnosticTests.ControlBefore_OriginalSurfaceInputs' = 1
            'Omni.Verification.Tests.DecalBrgGraphicsStateTraceDiagnosticTests.Trace_OriginalSurfaceInputs' = 1
            'Omni.Verification.Tests.DecalBrgGraphicsStateTraceDiagnosticTests.ControlAfter_OriginalSurfaceInputs' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-frame-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.NormalMaterial_Sync_ImmediateId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.NormalMaterial_Sync_DeferredId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.NormalMaterial_EditorUpdate_ImmediateId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.NormalMaterial_EditorUpdate_DeferredId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.Projector_Sync_ImmediateId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.Projector_Sync_DeferredId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.Projector_EditorUpdate_ImmediateId' = 1
            'Omni.Verification.Tests.DecalBrgFrameBoundaryDiagnosticTests.Projector_EditorUpdate_DeferredId' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-single') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-single-forwardplus') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-two-brg') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 2
        }
    } elseif ($Command -eq 'run-decal-brg-checker-after-legacy') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 2
        }
    } elseif ($Command -eq 'run-decal-brg-checker-prefix') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 5
        }
    } elseif ($Command -eq 'run-decal-brg-checker-build-first') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-import-update') {
        @{
            'Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerGraphImportThenEditorUpdateThenCapture' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-converter-only') {
        @{
            'Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerGraphConverterOnly' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-material-only') {
        @{
            'Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerMaterialRefreshOnly' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-import-only') {
        @{
            'Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerGraphImportOnly' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-checker-four-legacy') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 5
        }
    } elseif ($Command -eq 'run-decal-brg-input-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgInputIsolationDiagnosticTests.SurfaceInputs_BrgCaptureIsolationDiagnostic' = 4
        }
    } elseif ($Command -eq 'run-decal-brg-first-draw-after-import-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.TmpImport_BrgSingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.TmpImport_BrgStandard' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.TmpImport_LegacySingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.CheckerImport_BrgSingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.CheckerImport_BrgStandard' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.CheckerImport_LegacySingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.NoImport_BrgSingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.NoImport_ProjectorOff_BrgSingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.NoImport_ProjectorOffNoRebuild_BrgSingle' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.NoImport_BrgStandard' = 1
            'Omni.Verification.Tests.DecalBrgFirstDrawAfterImportDiagnosticTests.NoImport_LegacySingle' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-material-repeat-diagnostic') {
        @{
            'Omni.Verification.Tests.DecalBrgMaterialSwitchRepeatDiagnosticTests.AlphaSwitch_FirstSecondAndObservedUpdate_ForwardOriginBrg' = 1
            'Omni.Verification.Tests.DecalBrgMaterialSwitchRepeatDiagnosticTests.LightmapSwitch_FirstSecondAndObservedUpdate_ForwardOriginBrg' = 1
        }
    } elseif ($Command -eq 'run-decal-brg-rebuild-test') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin' = 2
        }
    } elseif ($Command -eq 'run-decal-input-only-tests') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps' = 8
        }
    } elseif ($Command -eq 'run-decal-surface-input-sequence' -or $Command -eq 'run-decal-checker-input-sequence') {
        $decalPredecessor = if ($Command -eq 'run-decal-surface-input-sequence') {
            'SurfaceChecker_RemainsFixedAcrossOctaveSteps'
        } else {
            'Checker_RemainsAttachedWhenOctaveStepChanges'
        }
        @{
            ('Omni.Verification.Tests.DecalVerificationSceneTests.' + $decalPredecessor) = 8
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps' = 8
        }
    } elseif ($Command -eq 'run-decal-preinput-without-demo' -or
        $Command -eq 'run-decal-preinput-with-persistent-demo' -or
        $Command -eq 'run-decal-preinput-with-legacy-demo') {
        $decalRequired = @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 8
            'Omni.Verification.Tests.DecalVerificationSceneTests.Scene_HasOpaquePointFilteredChecker' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin' = 2
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_RemainsFixedAcrossOctaveSteps' = 8
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps' = 8
        }
        if ($Command -eq 'run-decal-preinput-with-persistent-demo') {
            $decalRequired['Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentReferencesSurviveSaveReload'] = 1
            $decalRequired['Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend'] = 1
        }
        if ($Command -eq 'run-decal-preinput-with-legacy-demo') {
            $decalRequired['Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed'] = 1
            $decalRequired['Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation'] = 1
        }
        $decalRequired
    } elseif ($Command -eq 'run-decal-flooruv-input-sequence') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentReferencesSurviveSaveReload' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps' = 8
        }
    } elseif ($Command -eq 'run-decal-verification-tests') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.Scene_HasOpaquePointFilteredChecker' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentReferencesSurviveSaveReload' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_HasOpaqueCoarseColorsAndOriginalGraphConversion' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_RemainsFixed_WithUnconvertedNegativeControl_ForwardPlusBrgTerminal' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin' = 2
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_RemainsFixedAcrossOctaveSteps' = 8
            'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges' = 8
            'Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps' = 8
        }
    } elseif ($Command -eq 'run-legacy-floor-uv-demo-tests') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentReferencesSurviveSaveReload' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed' = 1
        }
    } elseif ($Command -eq 'run-decal-demo-tests') {
        @{
            'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_HasOpaqueCoarseColorsAndOriginalGraphConversion' = 1
            'Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_RemainsFixed_WithUnconvertedNegativeControl_ForwardPlusBrgTerminal' = 1
        }
    } elseif ($Command -eq 'run-functions-shader-comparison-tests') {
        @{
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.StartDoesNotWriteAndRoundTripRestoresExactGlobals' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.UnsupportedOrCompositeFeatureIsRejectedWithoutWrites' = 6
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.ExplicitReadDetectsForeignValuesWithoutWrites' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.FailedOwnedRestoreKeepsRecoveryAndRejectsNewWrites' = 3
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.ForeignChangeAfterPartialRestoreIsNotOverwritten' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonSessionTests.OnlyAnActiveEditModeControllerBlocksTheSession' = 4
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Depth_GlobalWarpRoundTripReachesRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Decal_SingleLitRoundTripPreservesOtherShadersAndRestoresRealDraw' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.ProjectorOffOn_RestoresReferenceAndAssetBytesWithoutChangingShaderAsset' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.ForeignSceneEditIsPreservedAndNeverClearedByRestore' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.ForeignProjectorReferenceIsNotOverwritten' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.DisabledExistingMarkerIsRejectedBeforeAnySlotMutation' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.UnknownSourceShaderIsRejectedAndOnlySelectedMultiSlotsAreCloned' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.ExistingEnabledMarkerIsNeverOwnedOrDestroyed' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.CommonAndSingleSessionsAreMutuallyExclusive' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.FailedRestoreFiltersOnlyOwnedSceneSaveAndRetainsRecovery' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.ExplicitlyRegisteredOwnedWitnessIsRejectedWithoutRegistryMutation' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.SavingCopyRestoresBeforeSerializationAndDoesNotPersistClone' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.BeforePlayLifecycleHookRestoresWithoutEnteringPlayMode' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.SceneDropdownOpenCallbackPreservesSelectedDestinationAcrossRefresh' = 1
            'Omni.Verification.Tests.FunctionsSingleShaderComparisonSessionTests.FailedWindowCloseReopensWithOwnedRecoveryAndCanFinishRestore' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Isolation_GlobalWarpRoundTripReachesRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.IsolationNano_OffMayClipButRoundTripRestoresRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Lighting_GlobalWarpRoundTripReachesRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Depth_IndividualLitShaderRoundTripReachesRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Isolation_IndividualLitShaderRoundTripReachesRealDraw' = 1
            'Omni.Verification.Tests.FunctionsShaderComparisonGpuTests.Lighting_IndividualLitShaderRoundTripReachesRealDraw' = 1
        }
    } elseif ($Command -eq 'run-logical-projection-regression-test') {
        @{
            'Omni.Editor.Manager.Tests.RadialViewScaleFeedbackTests.OctaveRoundTrip_PreservesAuthoredScaleAndConservativeNear' = 1
            'Omni.Editor.Manager.Tests.RadialViewScaleFeedbackTests.InterleavedCameras_PreserveOwnScaleAndReleaseSavedNear' = 1
        }
    } else {
        @{
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphInjector_PreservesAlphaValueAndIsIdempotent' = 1
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphInjector_RejectsUnsupportedAlphaContract' = 4
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphInjector_RejectsBrokenExistingInjection' = 2
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphConverter_FailedReplacementPreservesAssetAndGuid' = 1
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphConverter_RegenerationPreservesMaterialAndPassContract' = 1
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphConverter_UnchangedOutputPreservesFileAndLoadedShader' = 1
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphConverter_PostImportFailureRestoresLoadedMaterial' = 1
            'Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests.DecalGraphConverter_LoggedImportFailureRestoresPreviousAsset' = 1
        }
    }
    $decalCases = @($decalTests.SelectNodes('//test-case'))
    if ($Command -eq 'run-decal-brg-checker-single' -or $Command -eq 'run-decal-brg-checker-single-forwardplus' -or
        $Command -eq 'run-decal-brg-checker-two-brg' -or $Command -eq 'run-decal-brg-checker-after-legacy' -or
        $Command -eq 'run-decal-brg-checker-prefix' -or $Command -eq 'run-decal-brg-checker-build-first' -or
        $Command -eq 'run-decal-brg-checker-converter-only' -or
        $Command -eq 'run-decal-brg-checker-material-only' -or $Command -eq 'run-decal-brg-checker-import-only' -or
        $Command -eq 'run-decal-brg-checker-four-legacy') {
        $decalPrefix = 'Omni.Verification.Tests.DecalVerificationSceneTests.Checker_RemainsAttachedWhenOctaveStepChanges'
        $decalExpected = if ($Command -eq 'run-decal-brg-checker-single') {
            @("$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-single-forwardplus') {
            @("$($decalPrefix)(ForwardPlus,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-two-brg') {
            @("$($decalPrefix)(Forward,False,True)", "$($decalPrefix)(ForwardPlus,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-after-legacy') {
            @("$($decalPrefix)(ForwardPlus,True,False)", "$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-build-first') {
            @('Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings',
                "$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-converter-only') {
            @('Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerGraphConverterOnly',
                "$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-material-only') {
            @('Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerMaterialRefreshOnly',
                "$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-import-only') {
            @('Omni.Verification.Tests.DecalBuildSequenceDiagnosticTests.CheckerGraphImportOnly',
                "$($decalPrefix)(Forward,False,True)")
        } elseif ($Command -eq 'run-decal-brg-checker-four-legacy') {
            @(
                "$($decalPrefix)(Forward,False,False)", "$($decalPrefix)(ForwardPlus,False,False)",
                "$($decalPrefix)(Forward,True,False)", "$($decalPrefix)(ForwardPlus,True,False)",
                "$($decalPrefix)(Forward,False,True)"
            )
        } else {
            @(
                'Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings',
                "$($decalPrefix)(Forward,False,False)", "$($decalPrefix)(ForwardPlus,False,False)",
                "$($decalPrefix)(Forward,True,False)", "$($decalPrefix)(ForwardPlus,True,False)",
                "$($decalPrefix)(Forward,False,True)"
            )
        }
        $decalActual = @($decalCases | ForEach-Object { $_.fullname })
        if (@(Compare-Object -ReferenceObject $decalExpected -DifferenceObject $decalActual).Count -gt 0) {
            throw "Unexpected checker cases. Saved XML: $decalOutput\results.xml"
        }
    }
    foreach ($decalMethod in $decalRequiredMethods.Keys) {
        $decalMatching = @($decalCases | Where-Object {
            $_.fullname -eq $decalMethod -or $_.fullname.StartsWith($decalMethod + '(', [StringComparison]::Ordinal)
        })
        if ($decalMatching.Count -lt $decalRequiredMethods[$decalMethod] -or
            @($decalMatching | Where-Object { $_.result -ne 'Passed' }).Count -gt 0) {
            throw "Required cases missing or not passed: $decalMethod. Saved XML: $decalOutput\results.xml"
        }
    }
}
foreach ($decalSource in $decalSources) {
    if ((Get-FileHash -LiteralPath (Join-Path $decalRoot $decalSource) -Algorithm SHA256).Hash -ne $decalFingerprint[$decalSource]) {
        throw "Source changed during Gate: $decalSource. Evidence: $decalOutput"
    }
}
if (-not $decalResponse.Succeeded) { throw "Gate failed: $($decalResponse.Body). Evidence: $decalOutput" }
"evidence=$decalOutput"
$decalResponse.Body
