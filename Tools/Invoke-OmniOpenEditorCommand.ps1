param(
    # Accept fixed commands plus colon-delimited command arguments.
    # ValidateSet only accepts exact matches, so ValidateScript allows approved prefixes.
    [Parameter(Mandatory = $true)]
    [ValidateScript({
        $fixed = @(
            'refresh',
            'observation-preconditions',
            'pointer-log-start',
            'pointer-log-read',
            'begin-external-edit-batch',
            'diagnostic-force-script-compilation',
            'build-log-depth-verification',
            'build-distance-comparison',
            'build-shader-examples',
            'author-shader-graph-black-hole',
            'build-shader-graph-samples-document',
            'build-terrain-examples',
            'build-terrain-vegetation-example',
            'build-billboard-example',
            'build-particle-examples',
            'build-wireframe-example',
            'build-geometry-examples',
            'build-terrain-sand-examples',
            'rebuild-terrain-sand-fixtures',
            'capture-solar-dust-scale',
            'accretion-disk-state',
            'verification-radial-on',
            'verification-radial-off',
            'rebuild-vfx-unlit-quad-fixture',
            'build-terminal-comparison-examples',
            'vfx-shader-state:Assets/Scenes/Oasis/VFX/VFXGraph/VFXG_TerrainSand.vfx',
            'vfx-shader-state:terrain-sand-sources',
            'vfx-shader-state:terrain-sand-particles',
            'vfx-shader-state:reimport:Assets/Scenes/Oasis/VFX/VFXGraph/VFXG_TerrainSand.vfx',
            'build-comparison-axes',
            'run-comparison-axis-smoke',
            'run-comparison-axis-pairwise',
            'run-comparison-axis-three-way',
            'run-comparison-axis-four-way',
            'build-comparison-axis-apv',
            'run-comparison-axis-apv',
            'run-comparison-axis-apv-placement',
            'run-comparison-axis-shadow-method',
            'run-comparison-axis-motion',
            'run-comparison-axis-apv-motion',
            'run-comparison-axis-decal-motion',
            'run-comparison-axis-shadow-motion',
            'build-vfx-examples',
            'build-decal-examples',
            'build-lighting-examples',
            'build-realtime-lighting-examples',
            'build-lightmap-example',
            'build-reflection-example',
            'capture-distance-comparison',
            'preview-radial-motion-doc',
            'capture-radial-motion-doc',
            'capture-radial-motion-doc-hd',
            'preview-radial-overhead-doc',
            'capture-radial-overhead-doc',
            'capture-comparison-example',
            'capture-comparison-motion-vectors',
            'capture-comparison-gpu-timing',
            'capture-comparison-lighting-controls',
            'migrate-comparison-shared-depth',
            'capture-distance-aligned-sceneview',
            'capture-nested-position-sync',
            'build-long-triangle-depth',
            'build-face-plane-precision-limit',
            'build-terrain-coverage',
            'run-log-depth-tests',
            'run-radial-depth-unification-tests',
            'sync-csharp-project',
            'run-editmode-tests',
            'run-solarsystem-interaction-tests',
            'run-solar-prewarm-tests',
            'run-logical-timeline-tests',
            'run-solar-ring-scene-safe-tests',
            'run-saturn-gas-tests',
            'build-decal-verification',
            'build-decal-fragment-coverage',
            'build-sixway-verification',
            'build-legacy-floor-uv-demo',
            'build-floor-uv-demo-scene',
            'run-legacy-floor-uv-demo-tests',
            'run-decal-verification-tests',
            'run-decal-display-matrix-tests',
            'run-decal-input-only-tests',
            'run-decal-surface-input-sequence',
            'run-decal-checker-input-sequence',
            'run-decal-preinput-without-demo',
            'run-decal-preinput-with-persistent-demo',
            'run-decal-preinput-with-legacy-demo',
            'run-decal-flooruv-input-sequence',
            'run-decal-demo-tests',
            'run-functions-verification-tests',
            'open-decal-octave-demo',
            'run-decal-brg-rebuild-test',
            'run-rendering-regression-contract-tests',
            'run-rendering-regression-smoke',
            'run-rendering-regression-regression',
            'run-rendering-regression-extended',
            'run-rendering-regression-performance',
            'reset-rendering-regression-automation',
            'build-rendering-regression',
            'set-scene-brg-legacy',
            'set-scene-brg-active',
            'build-lighting-verification',
            'build-lighting-shadows',
            'build-lighting-terminal-shadow-isolation',
            'build-lighting-terminal-regression',
            'open-lighting-reflection',
            'open-lighting-shadows',
            'open-lighting-terminal-shadow-isolation',
            'open-lighting-terminal-regression',
            'open-lighting-apv',
            'install-moving-apv-witness',
            'capture-moving-apv-comparison',
            'capture-brg-motion-vectors',
            'project-clean-report',
            'project-clean-execute',
            'open-lighting-lightmap',
            'bake-lighting-apv',
            'bake-lighting-lightmap',
            'lighting-apv-state',
            'lighting-lightmap-state',
            'restore-pc-high-pipeline',
            'run-lighting-verification-tests',
            'capture-terminal-lighting-comparison',
            'capture-terminal-lighting-comparison-prepare-native',
             'capture-terminal-lighting-comparison-finish-brg',
             'capture-terminal-lighting-inputs',
             'install-terminal-light-probe-space',
             'capture-terminal-ssao-comparison',
            'capture-terminal-ssao-comparison-standard',
            'capture-terminal-ssao-comparison-radial-one',
            'capture-terminal-ssao-comparison-legacy',
            'capture-terminal-ssao-comparison-ball-reduction',
            'capture-terminal-reflection-probe-isolation',
            'build-terminal-ball-isolation-scene',
            'capture-lighting-apv',
            'capture-lighting-lightmap',
            'bake-lighting-reflection',
            'capture-lighting-reflection',
            'bake-lighting-verification',
            'build-rendering-regression-windows',
            'probe-shader-variants',
            'report-shader-closure',
            'report-last-build-steps',
            'report-shader-keywords',
            'report-material-keyword-mismatch',
            'repaint-all-views',
            'capture-procedural-tree',
            'build-earthtomoon-windows',
            'build-earthtomoon-windows-baseline',
            'build-solarsystem-windows',
            'build-solarsystem-windows-baseline',
            'build-rendering-regression-webgpu',
            'run-earthtomoon-tests',
            'run-pcgwfc-tests',
            'run-virtual-object-tests',
            'run-virtual-geometry-tests',
            'run-terrain-jobs-regression-tests',
            'run-streaming-tests',
            'run-moon-tests',
            'run-earth-tests',
            'build-earth-scene',
            'run-earth2-tests',
            'build-earth2-scene',
            'build-earth2-windows',
            'author-earth2-vfx',
            'wire-solarsystem-earth',
            'run-parallax-measure-tests',
            'build-parallax-measure-scene',
            'run-overlay-brg-regression-tests',
            'run-comparison-brg-target-tests',
            'verify-comparison-brg',
            'comparison-status',
            'verify-comparison-connection',
            'verify-comparison-matrix',
            'planet-status',
            'planet-pump',
            'picking-diagnostic',
            'build-comparison-scale-scene',
            'verify-demo-cameras-outside',
            'verify-overlay-brg',
            'run-galaxy-acceptance-contract-tests',
            'build-interaction-test-scenes',
            'run-interaction-stage-tests',
            'run-logical-projection-regression-test',
            'run-camera-combination-regression-tests',
            'run-precise-basis-resident-tests',
            'run-brg-material-resolver-test',
            'run-brg-resident-regression-tests',
            'run-tmp-brg-regression-tests',
            'run-shader-pipeline-validator-tests',
            'run-galaxy-interaction-regression-tests',
            'run-scene-brg-editmode-tests',
            'generate-radial-shaders',
            'build-standard-urp-verification',
            'build-dots-radial-sample',
            'validate-dots-radial-sample',
            'open-dots-radial-sample',
            'capture-dots-radial-sample',
            'run-dots-radial-sample-tests',
            'dots-radial-sceneview-reported-pose',
            'dots-radial-runtime-state',
            'dots-radial-outline-on',
            'dots-radial-outline-off',
            'build-dots-radial-comparison',
            'open-dots-radial-comparison',
            'build-functions-verification-list',
            'open-functions-verification',
            'install-verification-scene-controls',
            'verification-fly-camera-state',
            'hub-inspection-state',
            'hub-inspection-1',
            'hub-inspection-2',
            'hub-inspection-3',
            'hub-inspection-4',
            'capture-hub-inspection',
            'focus-verification-game-view',
            'terminal-input-state',
            'terminal-input-trace-reset',
            'terminal-shadow-state',
            'terminal-brg-blocker-state',
            'terminal-shadow-route-data-state',
            'terminal-shadow-ball-buffer-state',
            'terminal-shadow-focus-ball',
            'terminal-shadow-native-proxy-caster-on',
            'terminal-shadow-native-proxy-receiver-on',
            'terminal-shadow-native-proxy-state',
            'capture-lighting-shadows',
            'capture-lighting-terminal-shadow-isolation',
            'capture-lighting-terminal-shadow-multiview',
            'lighting-shadow-standard-only',
            'lighting-shadow-omni-native-only',
            'lighting-shadow-omni-brg-only',
            'lighting-shadow-all-casters',
            'lighting-shadow-brg-residents-off',
            'lighting-shadow-brg-residents-on',
            'capture-lighting-shadow-frame',
            'capture-lighting-shadow-standard-frame',
            'capture-terminal-shadow-verification',
            'capture-terminal-ball-shadow',
            'capture-terminal-ball-shadow-standard-receiver',
            'capture-terminal-ball-shadow-standard-route',
            'capture-terminal-ball-shadow-standard-route-isolated',
            'capture-terminal-shadow-global-bounds-comparison',
            'capture-terminal-shadow-light-view-comparison',
            'capture-terminal-shadow-native-proxy',
            'capture-terminal-shadow-octave-comparison',
            'capture-terminal-decal-octave-isolation',
            'capture-terminal-decal-inputs',
            'capture-terminal-lit-floor-calibration',
            'capture-terminal-decal-decomposition',
            'capture-terminal-natural-gameview',
            'capture-terminal-natural-floor-proof',
            'capture-terminal-natural-shadow-control',
            'capture-terminal-lighting-inputs-current-backend',
            'capture-unsupported-shader-verification',
            'export-omni-package',
            'export-omni-package-signed',
            'export-omni-asset-store-signed',
            'export-omni-asset-store-core-signed',
            'sign-omni-experimental',
            'generate-stale-radial-shaders',
            'generate-radial-lit-sidecar',
            'generate-radial-user-lit-sidecar',
            'capture-radial-shader-goldens',
            'migrate-active-scene-tmp-urp',
            'apply-tmp-diagnostic-unlit',
            'apply-tmp-diagnostic-unlit-source',
            'apply-tmp-diagnostic-lit',
            'generate-scene-brg-sidecars',
            'prepare-loaded-scene-brg-sidecars',
            'diagnostic-disable-mercury-picking',
            'diagnostic-disable-mercury-renderer',
            'diagnostic-disable-mercury-shader-picking',
            'diagnostic-safe-mercury-native-transform',
            'diagnostic-clear-mercury-mesh',
            'diagnostic-use-triangle-mercury-mesh',
            'diagnostic-use-builtin-sphere-mercury-mesh',
            'diagnostic-disable-mercury-colliders',
            'diagnostic-reload-active-scene',
            'diagnostic-exclude-tmp-labels',
            'diagnostic-domain-reload',
            'diagnostic-domain-reload-state',
            'scene-culling-state',
            'scene-culling-on',
            'scene-culling-off',
            'precise-basis-resident-state',
            'precise-basis-resident-on',
            'precise-basis-resident-off',
            'scene-brg-state',
            'scene-brg-preparation-status',
            'scene-brg-failure',
            'play-attach-radial-camera-toggle',
            'play-add-radial-camera',
            'radial-camera-toggle-state',
            'scene-brg-legacy',
            'scene-brg-batch',
            'switch-rendering-standard',
            'switch-rendering-radial',
            'report-vfx-state',
            'switch-project-rendering-standard',
            'switch-project-rendering-radial',
            'generate-radial-vfx',
            'author-rendering-regression-vfx-fixtures',
            'author-solar-motion-blur-graph',
            'capture-shader-graph-samples',
            'generate-rendering-regression-vfx',
            'generate-build-radial-vfx',
            'check-generated-shader-errors',
            'rebuild-camera-combination-spheres',
            'rebake-logical-radial',
            'rebake-garden-radial',
            'bake-oasis-radial',
            'open-galaxy-scene',
            'open-earth-to-moon-scene',
            'open-garden-scene',
            'open-camera-combination-scene',
            'open-rendering-regression',
            'open-rendering-regression-vfx-decal-test',
            'open-rendering-regression-scale-test',
            'open-rendering-regression-buffer-test',
            'open-rendering-regression-ecs-vfx-test',
            'rendering-regression-state',
            'rendering-regression-overview',
            'rendering-regression-case-vfx-012',
            'rendering-regression-renderer-forward',
            'rendering-regression-renderer-forward-plus',
            'rendering-regression-mask-all',
            'rendering-regression-mask-disable-geometry',
            'rendering-regression-vfx-output-on',
            'rendering-regression-vfx-output-off',
            'report-missing-scripts',
            'capture-rendering-regression',
            'rendering-regression-path-gameobject',
            'rendering-regression-path-ecs',
            'rendering-regression-path-vfx',
            'rendering-regression-path-vfx-hybrid',
            'rendering-regression-path-entities-graphics',
            'rendering-regression-play',
            'rendering-regression-pause',
            'rendering-regression-rewind',
            'rendering-regression-step',
            'build-tmp-radial-diagnostic-scenes',
            'build-tmp-radial-single-diagnostic-scene',
            'open-tmp-radial-spheres-500',
            'open-tmp-radial-labels-125',
            'open-tmp-radial-labels-250',
            'open-tmp-radial-labels-500',
            'open-tmp-radial-labels-1000',
            'open-tmp-radial-label-1',
            'open-cockpit-scene',
            'open-ship-setup-scene',
            'open-demo-scene',
            'open-scale-probe-scene',
            'open-logical-original-transform-scene',
            'open-logical-radial-transform-scene',
            'open-logical-transform-scene',
            'open-oasis-scene',
            'open-scale-scene',
            'open-terminal-scene',
            'open-interaction-stage-s00',
            'open-interaction-stage-s01',
            'open-interaction-stage-s02',
            'open-interaction-stage-s03',
            'open-interaction-stage-s04',
            'open-interaction-stage-s05',
            'open-galaxy-stage-s06',
            'open-galaxy-stage-s07',
            'open-galaxy-stage-s08a',
            'open-galaxy-stage-s08b',
            'open-galaxy-stage-s08c',
            'open-galaxy-stage-s08x',
            'open-galaxy-stage-s08y',
            'open-galaxy-stage-s08z',
            'open-galaxy-stage-s08',
            'open-galaxy-stage-s08d',
            'open-galaxy-stage-s08e',
            'open-galaxy-stage-s08f',
            'open-galaxy-stage-s08g',
            'open-galaxy-stage-s08h',
            'open-galaxy-stage-s08j',
            'open-galaxy-stage-s08k',
            'open-galaxy-stage-s08l',
            'open-galaxy-stage-s08m',
            'open-galaxy-stage-s08n',
            'open-galaxy-stage-s08o',
            'open-galaxy-stage-s08p',
            'open-galaxy-stage-s08q',
            'open-galaxy-stage-s08r',
            'open-galaxy-stage-s08s',
            'open-galaxy-stage-s08t',
            'open-galaxy-stage-s08u',
            'open-galaxy-stage-s08v',
            'open-galaxy-stage-s08w',
            'open-galaxy-stage-s08x1',
            'open-galaxy-stage-s08y1',
            'open-galaxy-stage-s08z1',
            'open-galaxy-stage-s09a',
            'open-galaxy-stage-s09b',
            'open-galaxy-stage-s09c',
            'open-galaxy-stage-s09d',
            'open-galaxy-stage-s09',
            'open-galaxy-stage-s10',
            'open-galaxy-stage-s10a',
            'enter-playmode',
            'exit-playmode',
            'repair-terminal-control-panel-brg-exclusions',
            'pause-playmode',
            'resume-playmode',
            'editor-state',
            'save-active-scene-copy',
            'save-active-scene',
            'report-scene-references',
            'report-rendering-switch-state',
            'report-radial-orphan-sweep',
            'discard-active-scene-changes',
            'open-empty-scene',
            'discard-scenes-open-empty',
            'acceptance-state',
            'describe-active-scene-bisection',
            'scene-navigation-state',
            'describe-radial-warp-state',
            'sceneview-radial-explore',
            'sceneview-radial-observe',
            'sceneview-align-source-camera',
            'sceneview-reflection-comparison-overview',
            'sceneview-comparison-wireframe',
            'sceneview-comparison-shading',
            'sceneview-comparison-standard-shading',
            'sceneview-comparison-radial-shading',
            'sceneview-frame-hub-selection',
            'sceneview-radial-clear',
            'grid-submission-state',
            'grid-planes-on',
            'grid-planes-off',
            'sceneview-animation-state',
            'navigator-overlay-on',
            'navigator-overlay-off',
            'clear-console-buffer',
            'console-buffer-state',
            'abort-profiler-capture',
            'galaxy-scale-probe')
        $commandText = [string]$_
        if ($commandText -cmatch '^comparison-set:(?:(?:explore=(?:objective|subjective)|standard=(?:None|Wireframe|Shading)|radial=(?:None|Wireframe|Shading)|connection=(?:true|false)|move=-?[0-9.]+,-?[0-9.]+,-?[0-9.]+|turn=-?[0-9.]+|align=(?:true|false)|fit=(?:true|false)|select=[A-Za-z0-9 _-]{1,64}|follow=(?:true|false));?)+$') {
            return $true
        }
        if ($commandText -cmatch '^vfx-shader-state:(?:reimport:)?Assets/Developer/Verification/Core/Generated/VFX/(?:Modules/)?[A-Za-z0-9_]+\.vfx$') {
            return $true
        }
        $profilerPrefix = 'export-profiler:'
        if ($commandText.StartsWith($profilerPrefix, [System.StringComparison]::Ordinal)) {
            # Preserve the drive separator after the command delimiter.
            $capturePath = $commandText.Substring($profilerPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($capturePath)) {
                throw "export-profiler requires an absolute .data path."
            }

            $isDriveAbsolute = $capturePath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $capturePath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "export-profiler requires an absolute .data path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($capturePath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "export-profiler requires a Unity Profiler .data file."
            }

            if (-not (Test-Path -LiteralPath $capturePath -PathType Leaf)) {
                throw "Profiler capture was not found: $capturePath"
            }

            return $true
        }
        if ($_ -eq 'export-profiler') {
            throw "export-profiler requires an absolute .data path."
        }
        $restoreAcceptanceStatePrefix = if ($commandText.StartsWith('restore-comparison-editor-state:', [StringComparison]::Ordinal)) {
            'restore-comparison-editor-state:'
        } else { 'restore-acceptance-state:' }
        if ($commandText.StartsWith(
                $restoreAcceptanceStatePrefix,
                [System.StringComparison]::Ordinal)) {
            $snapshotPath = $commandText.Substring(
                $restoreAcceptanceStatePrefix.Length).Trim()
            $isDriveAbsolute = $snapshotPath.Length -ge 3 -and
                [char]::IsLetter($snapshotPath[0]) -and
                $snapshotPath[1] -eq ':' -and
                ($snapshotPath[2] -eq '\' -or $snapshotPath[2] -eq '/')
            $isUncAbsolute = $snapshotPath.StartsWith('\\') -or
                $snapshotPath.StartsWith('//')
            if ([string]::IsNullOrWhiteSpace($snapshotPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "restore-acceptance-state requires an absolute JSON snapshot path."
            }

            if (-not [string]::Equals(
                    [System.IO.Path]::GetExtension($snapshotPath),
                    '.json',
                    [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "restore-acceptance-state requires a JSON snapshot path."
            }

            if (-not (Test-Path -LiteralPath $snapshotPath -PathType Leaf)) {
                throw "Acceptance state snapshot was not found: $snapshotPath"
            }

            return $true
        }
        if ($_ -eq 'restore-acceptance-state') {
            throw "restore-acceptance-state requires an absolute JSON snapshot path."
        }
        $restoreNaturalLightPrefix = 'restore-terminal-natural-light-dirty:'
        if ($commandText.StartsWith($restoreNaturalLightPrefix, [System.StringComparison]::Ordinal)) {
            $reportPath = $commandText.Substring($restoreNaturalLightPrefix.Length).Trim()
            if ($reportPath -notmatch '^[A-Za-z]:[\\/]') {
                throw 'Light-dirty recovery requires an absolute report path.'
            }
            $resolvedReport = [System.IO.Path]::GetFullPath($reportPath)
            $proofRoot = [System.IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSScriptRoot) 'TestResults\TerminalNaturalGameView')) + [System.IO.Path]::DirectorySeparatorChar
            if (-not $resolvedReport.StartsWith($proofRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
                -not [string]::Equals([System.IO.Path]::GetFileName($resolvedReport), 'capture-report.json', [System.StringComparison]::OrdinalIgnoreCase) -or
                -not (Test-Path -LiteralPath $resolvedReport -PathType Leaf)) {
                throw 'Light-dirty recovery requires a saved Terminal natural capture report.'
            }
            return $true
        }
        if ($commandText -eq 'restore-terminal-natural-light-dirty') {
            throw 'Light-dirty recovery requires an absolute report path.'
        }
        $captureProfilerPrefix = 'capture-sceneview-profiler:'
        if ($commandText.StartsWith($captureProfilerPrefix, [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring($captureProfilerPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($outputPath)) {
                throw "capture-sceneview-profiler requires an absolute .data output path."
            }

            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview-profiler requires an absolute .data output path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-profiler requires a .data output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview-profiler') {
            throw "capture-sceneview-profiler requires an absolute .data output path."
        }
        $captureProfilerCpuRadialPrefix = 'capture-sceneview-profiler-cpu-radial:'
        if ($commandText.StartsWith(
                $captureProfilerCpuRadialPrefix,
                [System.StringComparison]::Ordinal)) {
            $arguments = $commandText.Substring(
                $captureProfilerCpuRadialPrefix.Length)
            $modeSeparatorIndex = $arguments.IndexOf(':')
            if ($modeSeparatorIndex -le 0 -or
                $modeSeparatorIndex -ge ($arguments.Length - 1)) {
                throw "capture-sceneview-profiler-cpu-radial requires true|false and an absolute .data output path."
            }

            $warpEnabledText = $arguments.Substring(0, $modeSeparatorIndex).Trim()
            $isWarpEnabled = [string]::Equals(
                $warpEnabledText,
                'true',
                [System.StringComparison]::Ordinal)
            $isWarpDisabled = [string]::Equals(
                $warpEnabledText,
                'false',
                [System.StringComparison]::Ordinal)
            if (-not ($isWarpEnabled -or $isWarpDisabled)) {
                throw "capture-sceneview-profiler-cpu-radial requires lowercase true or false."
            }

            $outputPath = $arguments.Substring($modeSeparatorIndex + 1).Trim()
            # Windows PowerShell 5.1 runs on .NET Framework, where
            # Path.IsPathFullyQualified is unavailable. Keep this validation
            # identical to the other profiler commands so the automation entry
            # point works in both Windows PowerShell and PowerShell 7.
            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if ([string]::IsNullOrWhiteSpace($outputPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview-profiler-cpu-radial requires an absolute .data output path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-profiler-cpu-radial requires a .data output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview-profiler-cpu-radial') {
            throw "capture-sceneview-profiler-cpu-radial requires true|false and an absolute .data output path."
        }
        $captureProfilerCpuDiagnosticRadialPrefix = 'capture-sceneview-profiler-cpu-diagnostic-radial:'
        if ($commandText.StartsWith(
                $captureProfilerCpuDiagnosticRadialPrefix,
                [System.StringComparison]::Ordinal)) {
            $arguments = $commandText.Substring(
                $captureProfilerCpuDiagnosticRadialPrefix.Length)
            $modeSeparatorIndex = $arguments.IndexOf(':')
            if ($modeSeparatorIndex -le 0 -or
                $modeSeparatorIndex -ge ($arguments.Length - 1)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-radial requires true|false and an absolute .data output path."
            }

            $warpEnabledText = $arguments.Substring(0, $modeSeparatorIndex).Trim()
            if (-not ([string]::Equals($warpEnabledText, 'true', [System.StringComparison]::Ordinal) -or
                    [string]::Equals($warpEnabledText, 'false', [System.StringComparison]::Ordinal))) {
                throw "capture-sceneview-profiler-cpu-diagnostic-radial requires lowercase true or false."
            }

            $outputPath = $arguments.Substring($modeSeparatorIndex + 1).Trim()
            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if ([string]::IsNullOrWhiteSpace($outputPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-radial requires an absolute .data output path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-radial requires a .data output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview-profiler-cpu-diagnostic-radial') {
             throw "capture-sceneview-profiler-cpu-diagnostic-radial requires true|false and an absolute .data output path."
        }
        $captureTerminalSceneViewProfilerPrefix = 'capture-terminal-sceneview-profiler:'
        if ($commandText.StartsWith(
                $captureTerminalSceneViewProfilerPrefix,
                [System.StringComparison]::Ordinal)) {
            $arguments = $commandText.Substring($captureTerminalSceneViewProfilerPrefix.Length)
            $warpSeparatorIndex = $arguments.IndexOf(':')
            $hoverSeparatorIndex = if ($warpSeparatorIndex -ge 0) {
                $arguments.IndexOf(':', $warpSeparatorIndex + 1)
            } else { -1 }
            if ($warpSeparatorIndex -le 0 -or
                $hoverSeparatorIndex -le ($warpSeparatorIndex + 1) -or
                $hoverSeparatorIndex -ge ($arguments.Length - 1)) {
                throw "capture-terminal-sceneview-profiler requires warp true|false, hover true|false, and an absolute .data output path."
            }

            $warpEnabledText = $arguments.Substring(0, $warpSeparatorIndex).Trim()
            $hoverSuppressedText = $arguments.Substring(
                $warpSeparatorIndex + 1,
                $hoverSeparatorIndex - $warpSeparatorIndex - 1).Trim()
            foreach ($booleanText in @($warpEnabledText, $hoverSuppressedText)) {
                if (-not ([string]::Equals($booleanText, 'true', [System.StringComparison]::Ordinal) -or
                        [string]::Equals($booleanText, 'false', [System.StringComparison]::Ordinal))) {
                    throw "capture-terminal-sceneview-profiler boolean values must be lowercase true or false."
                }
            }

            $outputPath = $arguments.Substring($hoverSeparatorIndex + 1).Trim()
            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if ([string]::IsNullOrWhiteSpace($outputPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-terminal-sceneview-profiler requires an absolute .data output path."
            }
            if (-not [string]::Equals(
                    [System.IO.Path]::GetExtension($outputPath),
                    '.data',
                    [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-terminal-sceneview-profiler requires a .data output path."
            }
            return $true
        }
        if ($_ -eq 'capture-terminal-sceneview-profiler') {
            throw "capture-terminal-sceneview-profiler requires warp true|false, hover true|false, and an absolute .data output path."
        }
        $captureProfilerCpuDiagnosticMotionRadialPrefix = 'capture-sceneview-profiler-cpu-diagnostic-motion-radial:'
        if ($commandText.StartsWith(
                $captureProfilerCpuDiagnosticMotionRadialPrefix,
                [System.StringComparison]::Ordinal)) {
            $arguments = $commandText.Substring(
                $captureProfilerCpuDiagnosticMotionRadialPrefix.Length)
            $modeSeparatorIndex = $arguments.IndexOf(':')
            if ($modeSeparatorIndex -le 0 -or
                $modeSeparatorIndex -ge ($arguments.Length - 1)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-motion-radial requires true|false and an absolute .data output path."
            }

            $warpEnabledText = $arguments.Substring(0, $modeSeparatorIndex).Trim()
            $isWarpEnabled = [string]::Equals(
                $warpEnabledText,
                'true',
                [System.StringComparison]::Ordinal)
            $isWarpDisabled = [string]::Equals(
                $warpEnabledText,
                'false',
                [System.StringComparison]::Ordinal)
            if (-not ($isWarpEnabled -or $isWarpDisabled)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-motion-radial requires lowercase true or false."
            }

            $outputPath = $arguments.Substring($modeSeparatorIndex + 1).Trim()
            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if ([string]::IsNullOrWhiteSpace($outputPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-motion-radial requires an absolute .data output path."
            }

            if (-not [string]::Equals(
                    [System.IO.Path]::GetExtension($outputPath),
                    '.data',
                    [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-profiler-cpu-diagnostic-motion-radial requires a .data output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview-profiler-cpu-diagnostic-motion-radial') {
            throw "capture-sceneview-profiler-cpu-diagnostic-motion-radial requires true|false and an absolute .data output path."
        }
        $captureProfilerCpuPrefix = 'capture-sceneview-profiler-cpu:'
        if ($commandText.StartsWith($captureProfilerCpuPrefix, [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring($captureProfilerCpuPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($outputPath)) {
                throw "capture-sceneview-profiler-cpu requires an absolute .data output path."
            }

            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview-profiler-cpu requires an absolute .data output path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-profiler-cpu requires a .data output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview-profiler-cpu') {
            throw "capture-sceneview-profiler-cpu requires an absolute .data output path."
        }
        $capturePlayBrgPrefix = 'capture-playmode-brg-profiler:'
        if ($commandText.StartsWith('capture-solar-generation-profiler:',[System.StringComparison]::Ordinal)) { return $true }
        if ($commandText.StartsWith($capturePlayBrgPrefix, [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring($capturePlayBrgPrefix.Length).Trim()
            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if ([string]::IsNullOrWhiteSpace($outputPath) -or
                -not ($isDriveAbsolute -or $isUncAbsolute) -or
                -not [string]::Equals(
                    [System.IO.Path]::GetExtension($outputPath),
                    '.data',
                    [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-playmode-brg-profiler requires an absolute .data output path."
            }
            return $true
        }
        if ($_ -eq 'capture-playmode-brg-profiler') {
            throw "capture-playmode-brg-profiler requires an absolute .data output path."
        }
        if ($commandText.StartsWith('capture-gameview-window:', [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring('capture-gameview-window:'.Length).Trim()
            if (-not ($outputPath -match '^[A-Za-z]:[\\/]') -or
                -not [string]::Equals([System.IO.Path]::GetExtension($outputPath), '.png', [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-gameview-window requires an absolute .png output path."
            }

            return $true
        }
        if ($commandText -cmatch '^marquee-diagnose:-?[0-9.]+,-?[0-9.]+,[0-9.]+,[0-9.]+$') {
            return $true
        }
        # Screens for the user documentation (Documentation/). Handled by OmniDocsScreenCapture.cs.
        if ($commandText -cmatch '^docs-(omni-manager:[0-3]:[0-9]{2,4}x[0-9]{2,4}|omni-manager-records:[0-9]{2,4}x[0-9]{2,4}|inspector:[0-9]{2,4}x[0-9]{2,4}|open:[A-Za-z.]{1,128}:[0-9]{2,4}x[0-9]{2,4}|menu:[^|\r\n:]{1,200}|package-manager:[a-z0-9.\-]{1,128}:[0-9]{2,4}x[0-9]{2,4}|project-settings:[A-Za-z0-9/ ]{1,128}:[0-9]{2,4}x[0-9]{2,4}|select:[^|\r\n]{1,260}|expand:[A-Za-z.,]{1,260}|tutorial-place:[1-5]|close:[A-Za-z.]{1,128}|capture:[A-Za-z.]{1,128}:[A-Za-z]:[\\/][^|\r\n]{1,400}\.png)$') {
            return $true
        }
        $captureSceneViewWindowPrefix = 'capture-sceneview-window:'
        if ($commandText.StartsWith($captureSceneViewWindowPrefix, [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring($captureSceneViewWindowPrefix.Length).Trim()
            if (-not ($outputPath -match '^[A-Za-z]:[\\/]') -or
                -not [string]::Equals([System.IO.Path]::GetExtension($outputPath), '.png', [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview-window requires an absolute .png output path."
            }

            return $true
        }
        $captureSceneViewPrefix = 'capture-sceneview:'
        if ($commandText.StartsWith($captureSceneViewPrefix, [System.StringComparison]::Ordinal)) {
            $outputPath = $commandText.Substring($captureSceneViewPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($outputPath)) {
                throw "capture-sceneview requires an absolute .png output path."
            }

            $isDriveAbsolute = $outputPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $outputPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "capture-sceneview requires an absolute .png output path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.png',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "capture-sceneview requires a .png output path."
            }

            return $true
        }
        if ($_ -eq 'capture-sceneview') {
            throw "capture-sceneview requires an absolute .png output path."
        }
        $compareSceneViewPrefix = 'compare-sceneview:'
        if ($commandText.StartsWith($compareSceneViewPrefix, [System.StringComparison]::Ordinal)) {
            $paths = $commandText.Substring($compareSceneViewPrefix.Length).Split('|')
            if ($paths.Count -ne 2) {
                throw "compare-sceneview requires expected.png|actual.png."
            }

            foreach ($pathValue in $paths) {
                $pathValue = $pathValue.Trim()
                $isDriveAbsolute = $pathValue -match '^[A-Za-z]:[\\/]'
                $isUncAbsolute = $pathValue -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
                if (-not ($isDriveAbsolute -or $isUncAbsolute) -or
                    -not [string]::Equals(
                        [System.IO.Path]::GetExtension($pathValue),
                        '.png',
                        [System.StringComparison]::OrdinalIgnoreCase)) {
                    throw "compare-sceneview requires two absolute .png paths."
                }
            }

            return $true
        }
        if ($_ -eq 'compare-sceneview') {
            throw "compare-sceneview requires expected.png|actual.png."
        }
        $performancePrefix = 'build-performance:'
        if ($_.StartsWith($performancePrefix, [System.StringComparison]::Ordinal)) {
            $requestedPerformanceScene =
                $_.Substring($performancePrefix.Length)
            $allowedPerformanceScenes = @(
                'S00', 'S01', 'S02', 'S03', 'S04', 'S05', 'S06', 'S07',
                'S08A', 'S08B', 'S08Y', 'S08Z', 'S08',
                'S09A', 'S09B', 'S09C', 'S09D', 'S09', 'S10', 'S10A',
                'Galaxy', 'Scale', 'Saturn', 'Garden', 'Terminal')
            if ($allowedPerformanceScenes -ccontains $requestedPerformanceScene) {
                return $true
            }

            throw "build-performance requires an allowed interaction stage, Galaxy, Scale, Saturn, Garden, or Terminal."
        }
        if ($_ -eq 'build-performance') {
            throw "build-performance requires an allowed interaction stage, Galaxy, Scale, Saturn, Garden, or Terminal."
        }
        # observation-preconditions:<Assets/...unity|Packages/...unity|require-foreground>[|...]
        $observationPreconditionsPrefix = 'observation-preconditions:'
        if ($commandText.StartsWith(
                $observationPreconditionsPrefix,
                [System.StringComparison]::Ordinal)) {
            $items = $commandText.Substring($observationPreconditionsPrefix.Length).Split('|')
            foreach ($item in $items) {
                $item = $item.Trim()
                $isScenePath = ($item.StartsWith('Assets/', [System.StringComparison]::Ordinal) -or
                    $item.StartsWith('Packages/', [System.StringComparison]::Ordinal)) -and
                    $item.EndsWith('.unity', [System.StringComparison]::Ordinal)
                if (-not $isScenePath -and $item -cne 'require-foreground') {
                    throw "observation-preconditions items must be Scene asset paths (Assets/...unity or Packages/...unity) or require-foreground: '$item'"
                }
            }
            return $true
        }
        # pointer-log-start:<window filter, 1-64 chars, no '|' or control chars>
        # pointer-log-read:<32 lowercase hex session>[|<utc ticks>[|<Kind:arg>[,<Kind:arg>...]]]
        # pointer-log-stop:<32 lowercase hex session>  (a bare pointer-log-stop is not allowed: a stop
        # must name the session it started, so it can never stop another run's session)
        # The checks are case-sensitive (-cnotmatch) and end with \z (not $, which also matches before a
        # trailing newline), so the grammar is the same as the Editor side.
        $pointerLogStartPrefix = 'pointer-log-start:'
        if ($commandText.StartsWith($pointerLogStartPrefix, [System.StringComparison]::Ordinal)) {
            $pointerLogFilter = $commandText.Substring($pointerLogStartPrefix.Length)
            if ($pointerLogFilter -cnotmatch '^[^\x00-\x1F\x7F|]{1,64}\z') {
                throw "pointer-log-start requires a window filter of 1-64 characters without '|' or control characters."
            }
            return $true
        }
        $pointerLogReadPrefix = 'pointer-log-read:'
        if ($commandText.StartsWith($pointerLogReadPrefix, [System.StringComparison]::Ordinal)) {
            $pointerLogReadArgument = $commandText.Substring($pointerLogReadPrefix.Length)
            $pointerLogReadPattern = '^[0-9a-f]{32}(\|[0-9]{1,19}(\|[A-Za-z]+:[A-Za-z0-9-]{1,16}(,[A-Za-z]+:[A-Za-z0-9-]{1,16}){0,7})?)?\z'
            if ($pointerLogReadArgument -cnotmatch $pointerLogReadPattern) {
                throw "pointer-log-read requires <32 hex session>[|<utc ticks>[|<Kind:arg,...>]]."
            }
            return $true
        }
        $pointerLogStopPrefix = 'pointer-log-stop:'
        if ($commandText.StartsWith($pointerLogStopPrefix, [System.StringComparison]::Ordinal)) {
            if ($commandText.Substring($pointerLogStopPrefix.Length) -cnotmatch '^[0-9a-f]{32}\z') {
                throw "pointer-log-stop requires the 32 hex session returned by pointer-log-start."
            }
            return $true
        }
        if ($commandText -eq 'pointer-log-stop') {
            throw "pointer-log-stop requires the 32 hex session returned by pointer-log-start."
        }
        $benchmarkValidationPrefix = 'validate-saturn-benchmark:'
        if ($commandText.StartsWith(
                $benchmarkValidationPrefix,
                [System.StringComparison]::Ordinal)) {
            $manifestPath = $commandText.Substring(
                $benchmarkValidationPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($manifestPath)) {
                throw "validate-saturn-benchmark requires an absolute comparison input manifest path."
            }

            $isDriveAbsolute = $manifestPath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $manifestPath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "validate-saturn-benchmark requires an absolute comparison input manifest path."
            }

            if (-not [string]::Equals(
                    [System.IO.Path]::GetExtension($manifestPath),
                    '.json',
                    [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "validate-saturn-benchmark requires a .json comparison input manifest."
            }

            if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
                throw "Saturn benchmark comparison input manifest was not found: $manifestPath"
            }

            return $true
        }
        if ($commandText -eq 'validate-saturn-benchmark') {
            throw "validate-saturn-benchmark requires an absolute comparison input manifest path."
        }
        $galaxyBenchmarkPrefix = 'validate-galaxy-benchmark:'
        if ($commandText.StartsWith(
                $galaxyBenchmarkPrefix,
                [System.StringComparison]::Ordinal)) {
            $paths = $commandText.Substring($galaxyBenchmarkPrefix.Length).Split('|')
            if ($paths.Count -ne 2) {
                throw "validate-galaxy-benchmark requires baseline.json|candidate.json."
            }

            foreach ($pathValue in $paths) {
                $pathValue = $pathValue.Trim()
                $isDriveAbsolute = $pathValue -match '^[A-Za-z]:[\\/]'
                $isUncAbsolute = $pathValue -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
                if (-not ($isDriveAbsolute -or $isUncAbsolute) -or
                    -not [string]::Equals(
                        [System.IO.Path]::GetExtension($pathValue),
                        '.json',
                        [System.StringComparison]::OrdinalIgnoreCase)) {
                    throw "validate-galaxy-benchmark requires two absolute .json paths."
                }

                if (-not (Test-Path -LiteralPath $pathValue -PathType Leaf)) {
                    throw "Galaxy benchmark comparison JSON was not found: $pathValue"
                }
            }

            return $true
        }
        if ($commandText -eq 'validate-galaxy-benchmark') {
            throw "validate-galaxy-benchmark requires baseline.json|candidate.json."
        }
        $prefixes = @(
            'build-urp-profile-candidate',
            'capture-procedural-tree',
            'verify-sceneview',
            'scene-noise',
            'run-verification-editmode-tests',
            'run-virtual-geometry-tests',
            'capture-long-triangle-depth',
            'capture-face-plane-precision-limit',
            'capture-terrain-coverage',
            'build-basics',
            'build-migration-example',
            'build-shader-graph-example',
            'build-vfx-examples',
            'rebuild-vfx-module-fixture',
            'run-comparison-axis-failures',
            'run-comparison-axis-replay',
            'run-vfx-module-verification',
            'capture-basics',
            'run-moon-tests',
            'run-earth-tests',
            'capture-earth',
            'capture-earth-erosion',
            'capture-earth2',
            'run-earth2-tests',
            'run-demo-tests',
            'run-editmode-tests',
            'run-solarsystem-interaction-tests',
            'capture-game-view',
            'run-verification-tests',
            'update-conversion-guarantees',
            'report-conversion-verdicts',
            'rendering-regression-case',
            'rendering-regression-particles',
            'probe-shader-variants',
            'capture-dots-radial-comparison',
            'open-scene-single',
            'open-scene-additive',
            'set-brg-culling-diagnostic',
            'diagnose-module',
            'brg-resident-buffer',
            'renderer-probes',
            'loaded-scenes',
            'subdivide-floor-planes',
            'mapping-store-drop-externally-reverted',
            'renderer-probes-anchor-self',
            'diagnose-assertions',
            'diagnose-shadow',
            'remove-active-scene-roots',
            'resave-asset',
            'precision-check',
            'parallax-measure')
        $abortActiveTestRequestPrefix = 'abort-active-test-request:'
        if ($commandText.StartsWith(
                $abortActiveTestRequestPrefix,
                [System.StringComparison]::Ordinal)) {
            $abortRequestId = $commandText.Substring(
                $abortActiveTestRequestPrefix.Length)
            if ($abortRequestId -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$') {
                throw "abort-active-test-request requires an exact request ID."
            }

            return $true
        }
        if ($commandText -eq 'abort-active-test-request') {
            throw "abort-active-test-request requires an exact request ID."
        }

        foreach ($batchPrefix in @('end-external-edit-batch:', 'abort-external-edit-batch:')) {
            if ($commandText.StartsWith($batchPrefix, [System.StringComparison]::Ordinal)) {
                $token = $commandText.Substring($batchPrefix.Length)
                if ($token -notmatch '^[0-9a-f]{32}$') {
                    throw "$($batchPrefix.TrimEnd(':')) requires the exact token returned by begin."
                }
                return $true
            }
        }
        if ($commandText -eq 'end-external-edit-batch' -or
            $commandText -eq 'abort-external-edit-batch') {
            throw "$commandText requires the exact token returned by begin."
        }

        if ($fixed -contains $_) { return $true }
        foreach ($prefix in $prefixes) {
            if ($_ -eq $prefix -or $_.StartsWith("${prefix}:")) { return $true }
        }

        throw "Unknown command: $_"
    })]
    [string]$Command,

    [int]$TimeoutSeconds = 180,
    [switch]$PassThru,
    [switch]$OwnResponse
)

# Exit codes: 0 = Passed, 1 = Failed, 2 = Unavailable (the observation itself was invalid).
. (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')

if ($Command -eq 'capture-terminal-lighting-comparison') {
    $steps = @(
        'capture-terminal-lighting-comparison-prepare-native',
        'set-scene-brg-active',
        'capture-terminal-lighting-comparison-finish-brg')
    $stepResults = [System.Collections.Generic.List[object]]::new()
    foreach ($step in $steps) {
        $stepResult = & $PSCommandPath `
            -Command $step `
            -TimeoutSeconds $TimeoutSeconds `
            -PassThru
        $stepResults.Add($stepResult)
        if (-not $stepResult.Succeeded) {
            throw "Terminal lighting comparison step failed: $step`n$($stepResult.Body)"
        }
    }

    $body = ($stepResults | ForEach-Object {
        "[$($_.RequestId)] $($_.Body.Trim())"
    }) -join "`n"
    if ($PassThru) {
        [pscustomobject]@{
            RequestId = $stepResults[$stepResults.Count - 1].RequestId
            Succeeded = $true
            Body = $body
            ElapsedSeconds = [Math]::Round(
                ($stepResults | Measure-Object -Property ElapsedSeconds -Sum).Sum,
                3)
        }
        return
    }

    $body
    return
}
$projectRoot = Split-Path -Parent $PSScriptRoot
$automationDirectory = Join-Path $projectRoot 'Temp\OmniOpenEditorAutomation'
$requestPath = Join-Path $automationDirectory 'request.txt'
$responsePath = Join-Path $automationDirectory 'response.txt'
$requestId = [Guid]::NewGuid().ToString('N')
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

# True while a Unity Editor (not an asset import worker) has this project open. The Editor writes
# Library\EditorInstance.json with its process id; a crashed Editor can leave the file behind, so the
# process is checked too. Without the file, a Unity.exe whose -projectPath is this project counts.
# When the process list cannot be read, the Editor is assumed to be running (the request is then
# handled by the normal accept timeout).
function Test-OmniProjectEditorRunning {
    param([string]$ProjectRoot)
    $instancePath = Join-Path $ProjectRoot 'Library\EditorInstance.json'
    if (Test-Path -LiteralPath $instancePath -PathType Leaf) {
        try {
            $instance = Get-Content -Raw -Encoding UTF8 -LiteralPath $instancePath | ConvertFrom-Json
            $instanceProcess = Get-Process -Id ([int]$instance.process_id) -ErrorAction Stop
            if ($instanceProcess.ProcessName -eq 'Unity') { return $true }
        } catch {
            # A stale or unreadable instance file falls through to the process list.
        }
    }

    $normalizedRoot = [System.IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\', '/').ToLowerInvariant()
    try {
        $candidates = @(Get-CimInstance -ClassName Win32_Process -Filter "Name = 'Unity.exe'" -ErrorAction Stop)
    } catch {
        return $true
    }
    foreach ($candidate in $candidates) {
        $commandLine = [string]$candidate.CommandLine
        if ([string]::IsNullOrEmpty($commandLine) -or $commandLine -match '(?i)AssetImportWorker') { continue }
        $match = [regex]::Match($commandLine, '(?i)-projectpath\s+(?:"([^"]+)"|(\S+))')
        if (-not $match.Success) { continue }
        $candidatePath = if ($match.Groups[1].Success) { $match.Groups[1].Value } else { $match.Groups[2].Value }
        try {
            $candidateRoot = [System.IO.Path]::GetFullPath($candidatePath).TrimEnd('\', '/').ToLowerInvariant()
        } catch {
            continue
        }
        if ($candidateRoot -eq $normalizedRoot) { return $true }
    }
    return $false
}

# Withdraws this request while the Editor has not taken it: the per-request file (protocol v2) still
# exists, or request.txt still holds this request id (single-file protocol).
function Remove-OmniOwnPendingRequest {
    try {
        if ($perRequestFiles) {
            $ownRequestPath = Join-Path $requestsDirectory "$requestId.txt"
            if (Test-Path -LiteralPath $ownRequestPath -PathType Leaf) {
                Remove-Item -LiteralPath $ownRequestPath -Force -ErrorAction Stop
                return $true
            }
            return $false
        }
        if (Test-Path -LiteralPath $requestPath -PathType Leaf) {
            $pendingRequest = [string](Get-Content -Raw -Encoding UTF8 -LiteralPath $requestPath)
            if ($pendingRequest.StartsWith("$requestId|")) {
                Remove-Item -LiteralPath $requestPath -Force -ErrorAction Stop
                return $true
            }
        }
    } catch {
        return $false
    }
    return $false
}

function Write-OmniUnavailableResult {
    param([string]$Reason, [string]$Detail)
    $unavailableBody = "omni-observation-outcome=Unavailable; reasons=$Reason`n$Detail"
    if ($PassThru) {
        return [pscustomobject]@{
            RequestId = $requestId
            Succeeded = $false
            Body = $unavailableBody
            ElapsedSeconds = [Math]::Round($stopwatch.Elapsed.TotalSeconds, 3)
            Outcome = 'Unavailable'
            ExitCode = 2
            Reasons = [string[]]@($Reason)
        }
    }
    "elapsedSeconds=$([Math]::Round($stopwatch.Elapsed.TotalSeconds, 3))"
    $unavailableBody
}

# Without an Editor nothing polls the request: a request written now would wait for the whole timeout
# and then run as a ghost request whenever the Editor starts. Report Unavailable (2) at once instead.
if (-not (Test-OmniProjectEditorRunning -ProjectRoot $projectRoot)) {
    Write-OmniUnavailableResult -Reason 'EditorNotRunning' -Detail (
        "No Unity Editor has this project open ($projectRoot); the request was not written: $Command")
    if ($PassThru) { return }
    exit 2
}

New-Item -ItemType Directory -Force -Path $automationDirectory | Out-Null
# Several sessions can use one Editor. When the Editor writes protocol-v2.txt, each request has its own
# request and response file, so another session cannot overwrite or delete this request's response.
# Otherwise (an Editor without this support) fall back to the single request.txt / response.txt.
$perRequestFiles = Test-Path -LiteralPath (Join-Path $automationDirectory 'protocol-v2.txt')
$requestsDirectory = Join-Path $automationDirectory 'requests'
$requestFinished = $false
try {
    if ($perRequestFiles) {
        $responsesDirectory = Join-Path $automationDirectory 'responses'
        New-Item -ItemType Directory -Force -Path $requestsDirectory, $responsesDirectory | Out-Null
        $responsePath = Join-Path $responsesDirectory "$requestId.txt"
        $temporaryRequest = Join-Path $requestsDirectory "$requestId.tmp"
        Set-Content -LiteralPath $temporaryRequest -Value "$requestId|$Command" -Encoding UTF8
        Move-Item -LiteralPath $temporaryRequest -Destination (Join-Path $requestsDirectory "$requestId.txt") -Force
    } else {
        if (Test-Path -LiteralPath $responsePath) {
            Remove-Item -LiteralPath $responsePath -Force
        }
        Set-Content -LiteralPath $requestPath -Value "$requestId|$Command" -Encoding UTF8
    }

    $editorCheckInterval = [TimeSpan]::FromSeconds(5)
    $nextEditorCheck = [DateTime]::UtcNow.Add($editorCheckInterval)
    $editorExited = $false
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $responsePath) {
            $response = [string](Get-Content -Raw -Encoding UTF8 -LiteralPath $responsePath)
            if ($response.StartsWith("$requestId|")) {
                $requestFinished = $true
                $parsed = ConvertFrom-OmniAutomationResponse -RequestId $requestId -Response $response

                if ($PassThru) {
                    [pscustomobject]@{
                        RequestId = $requestId
                        Succeeded = $parsed.Succeeded
                        Body = $parsed.Body
                        ElapsedSeconds = [Math]::Round($stopwatch.Elapsed.TotalSeconds, 3)
                        Outcome = $parsed.Outcome
                        ExitCode = $parsed.ExitCode
                        Reasons = $parsed.Reasons
                        RawResponse = $response
                        OwnedResponsePath = if ($OwnResponse -and $perRequestFiles -and -not $parsed.ProtocolError) { $responsePath }
                    }
                    return
                }

                if ($perRequestFiles) {
                    Remove-Item -LiteralPath $responsePath -Force -ErrorAction SilentlyContinue
                }
                "elapsedSeconds=$([Math]::Round($stopwatch.Elapsed.TotalSeconds, 3))"
                $response
                if (-not [string]::IsNullOrEmpty($parsed.ProtocolError)) {
                    "observation-protocol-error=$($parsed.ProtocolError)"
                }
                exit $parsed.ExitCode
            }
        }

        if ([DateTime]::UtcNow -ge $nextEditorCheck) {
            $nextEditorCheck = [DateTime]::UtcNow.Add($editorCheckInterval)
            if (-not (Test-OmniProjectEditorRunning -ProjectRoot $projectRoot)) {
                $editorExited = $true
                break
            }
        }

        Start-Sleep -Milliseconds 250
    }

    # Not answered. While this request is still pending, the Editor never took it (it keeps the request
    # while compiling or updating, and nothing reads it after the Editor exits): withdraw it so it does
    # not run later as a ghost request, and report Unavailable (2). A request the Editor took but did
    # not answer stays a failure (1): it can be a product hang or crash, which is not an invalid
    # observation.
    $requestFinished = $true
    if (Remove-OmniOwnPendingRequest) {
        if ($editorExited) {
            Write-OmniUnavailableResult -Reason 'EditorNotRunning' -Detail (
                "The Unity Editor for this project exited before it took the request; " +
                "the request was withdrawn: $Command")
        } else {
            Write-OmniUnavailableResult -Reason 'RequestNotAccepted' -Detail (
                "Unity Editor did not accept the request within $TimeoutSeconds seconds " +
                "(compiling, updating, or not polling); the request was withdrawn: $Command")
        }
        if ($PassThru) { return }
        exit 2
    }

    if ($editorExited) {
        throw "Unity Editor exited after it took the request and before it answered: $Command"
    }
    throw "Unity Editor automation timed out: $Command"
} finally {
    # Ctrl+C or an unexpected error between writing and finishing: do not leave this request behind.
    # (A killed process cannot run this block; Test-OmniProjectEditorRunning above keeps requests from
    # being written while no Editor reads them.)
    if (-not $requestFinished) {
        Remove-OmniOwnPendingRequest | Out-Null
    }
}
