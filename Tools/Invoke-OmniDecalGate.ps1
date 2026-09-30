param(
    [ValidateSet('run-decal-verification-tests', 'run-decal-input-only-tests', 'run-decal-surface-input-sequence', 'run-decal-checker-input-sequence', 'run-decal-preinput-without-demo', 'run-decal-preinput-with-persistent-demo', 'run-decal-preinput-with-legacy-demo', 'run-decal-flooruv-input-sequence', 'run-decal-demo-tests', 'run-legacy-floor-uv-demo-tests', 'run-decal-brg-rebuild-test', 'run-shader-pipeline-validator-tests', 'check-generated-shader-errors',
        'capture-terminal-decal-octave-isolation', 'capture-terminal-decal-inputs', 'capture-terminal-lit-floor-calibration',
        'capture-terminal-decal-decomposition', 'capture-terminal-natural-gameview', 'capture-terminal-natural-floor-proof', 'run-logical-projection-regression-test',
        'generate-radial-user-lit-sidecar', 'capture-terminal-natural-shadow-control')]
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
    'Assets/Development/Verification/Editor/LegacyFloorUvDemoBuilder.cs',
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
    'Assets/Development/Verification/Editor/DecalVerificationSceneBuilder.Development.cs',
    'Assets/Development/Verification/Editor/DecalOctaveDemoWindow.cs',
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
    $decalRequiredMethods = if ($Command -eq 'run-decal-brg-rebuild-test') {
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
