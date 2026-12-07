using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using Omni.Editor.Manager;

namespace Omni.Verification.Editor
{
    /// <summary>D3D12 WindowsとWebGPU単独Playerを同じ統合Sceneから生成します。</summary>
    public static class RenderingRegressionPlayerBuilder
    {
        private const string StagedScene =
            "Assets/Developer/Verification/Core/Generated/BuildScenes/Omni_RenderingRegression_Autorun.unity";
        private static readonly string[] s_VfxAssetPaths =
        {
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Quad.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Mesh.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Strip.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_ShaderGraph.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_LitDecal.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_SoftParticle.vfx",
        };

        /// <summary>
        /// falseにすると、Sceneとパイプラインが使わないShaderのvariantを外しません（Shader variantの実測用）。
        /// </summary>
        public static bool StripUnusedShaders { get; set; } = true;

        /// <summary>
        /// null 以外なら、Windows D3D12 の Player をこの exe のパスへ出します（開発用の実測 census が、通常の Player を
        /// 上書きしないために使います）。
        /// </summary>
        internal static string WindowsOutputOverride { get; set; }

        /// <summary>
        /// staged Sceneを作り（Radialへ切り替え、生成物を準備）、そのパスで<paramref name="action"/>を実行して、Sceneを片付けます。
        /// ビルドせずにShaderの依存などを調べるための入口です（開発用の実測コマンドが使います）。
        /// </summary>
        public static T WithStagedScene<T>(Func<string, T> action)
        {
            ValidateBuildCanStart();
            RadialStagedScene radialStage = null;
            try
            {
                string staged = StageAutorunScene(RenderingRegressionSuite.Smoke, true, out radialStage);
                return action(staged);
            }
            finally
            {
                radialStage?.Dispose();
                DeleteStagedScene();
            }
        }

        public static void BuildWindowsD3D12CommandLine() =>
            Debug.Log(BuildWindowsD3D12());

        public static void BuildWebGpuCommandLine() =>
            Debug.Log(BuildWebGpu());

        public static string BuildWindowsD3D12()
        {
            ValidateBuildCanStart();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                throw new InvalidOperationException(
                    "Switch the active target to StandaloneWindows64 before building.");
            }
            bool automatic = PlayerSettings.GetUseDefaultGraphicsAPIs(
                BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(
                BuildTarget.StandaloneWindows64);
            RadialStagedScene radialStage = null;
            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(
                    BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12 });
                ValidateSingleApi(BuildTarget.StandaloneWindows64, GraphicsDeviceType.Direct3D12);
                string staged = StageAutorunScene(RenderingRegressionSuite.Smoke, true, out radialStage);
                string output = WindowsOutputOverride ?? "Build/OmniRenderingRegression/Windows/OmniRenderingRegression.exe";
                Directory.CreateDirectory(Path.GetDirectoryName(output) ?? "Build");
                return Build(staged, output, BuildTarget.StandaloneWindows64,
                    BuildTargetGroup.Standalone, "Windows D3D12");
            }
            finally
            {
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(
                    BuildTarget.StandaloneWindows64, automatic);
                radialStage?.Dispose();
                DeleteStagedScene();
            }
        }

        public static string BuildWebGpu()
        {
            ValidateBuildCanStart();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
            {
                throw new InvalidOperationException(
                    "Switch the active target to WebGL before building WebGPU.");
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
            {
                throw new InvalidOperationException("Web Build Support is unavailable.");
            }
            bool automatic = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression = PlayerSettings.WebGL.compressionFormat;
            RadialStagedScene radialStage = null;
            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.WebGL, new[] { GraphicsDeviceType.WebGPU });
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                ValidateSingleApi(BuildTarget.WebGL, GraphicsDeviceType.WebGPU);
                string staged = StageAutorunScene(RenderingRegressionSuite.Smoke, false, out radialStage);
                string output = "Build/OmniRenderingRegression/WebGPU";
                Directory.CreateDirectory(output);
                return Build(staged, output, BuildTarget.WebGL,
                    BuildTargetGroup.WebGL, "WebGPU only (WebGL2 fallback disabled)");
            }
            finally
            {
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, automatic);
                PlayerSettings.WebGL.compressionFormat = compression;
                radialStage?.Dispose();
                DeleteStagedScene();
            }
        }

        /// <summary>
        /// staged Sceneを開いたままRadialへ切り替えた状態を、ビルドが終わるまで保ちます。
        /// 保存するSceneとMaterialは元の状態（Radialの生成物は追跡しない）なので、Playerに含めるには
        /// Radial版が要ります。統合切替はMaterialのShaderをその場で差し替えるため、Disposeで標準へ戻します。
        /// </summary>
        private sealed class RadialStagedScene : IDisposable
        {
            private const string RadialCameraMotionShaderPath =
                "Assets/Omni/Core/Runtime/Sharders/RadialCameraMotionVectors.shader";
            private readonly Scene m_Scene;
            private Shader m_PreviousCameraMotionVector;
            private bool m_CameraMotionVectorInstalled;
            private bool m_Disposed;

            internal RadialStagedScene(Scene scene)
            {
                this.m_Scene = scene;
            }

            /// <summary>
            /// Radial Cameraを含むSceneのビルド検証は、URPのCamera MotionVectorsがOmni版へ接続されていることを
            /// 要求します。この接続は共有URP設定（Sceneではない）にあり、標準状態では元のShaderなので、
            /// ビルドの間だけ接続してDisposeで元のShaderへ戻します。
            /// </summary>
            internal void InstallRadialCameraMotionVectors()
            {
                if (!GraphicsSettings.TryGetRenderPipelineSettings(
                        out UniversalRendererResources resources) || resources == null)
                {
                    throw new InvalidOperationException("URP UniversalRendererResources is unavailable.");
                }
                Shader radial = AssetDatabase.LoadAssetAtPath<Shader>(RadialCameraMotionShaderPath);
                if (radial == null)
                {
                    throw new InvalidOperationException(
                        "Omni Radial Camera MotionVectors Shader is missing: " + RadialCameraMotionShaderPath);
                }
                if (resources.cameraMotionVector == radial) return;
                this.m_PreviousCameraMotionVector = resources.cameraMotionVector;
                this.m_CameraMotionVectorInstalled = true;
                resources.cameraMotionVector = radial;
                AssetDatabase.SaveAssets();
            }

            public void Dispose()
            {
                if (this.m_Disposed) return;
                this.m_Disposed = true;
                if (this.m_CameraMotionVectorInstalled &&
                    GraphicsSettings.TryGetRenderPipelineSettings(out UniversalRendererResources resources) &&
                    resources != null)
                {
                    resources.cameraMotionVector = this.m_PreviousCameraMotionVector;
                    AssetDatabase.SaveAssets();
                }
                using (RadialSwitchSceneScope.Limit(new[] { this.m_Scene }))
                {
                    RadialRenderingSwitch.RadialRenderingSwitchResult result =
                        RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
                    if (!result.Succeeded)
                    {
                        Debug.LogError("Could not restore Standard rendering after the Player build: " + result.Reason);
                    }
                }
                EditorSceneManager.CloseScene(this.m_Scene, true);
            }
        }

        private static string StageAutorunScene(
            RenderingRegressionSuite suite,
            bool quitPlayerOnCompletion,
            out RadialStagedScene radialStage)
        {
            radialStage = null;
            string directory = Path.GetDirectoryName(StagedScene)?.Replace('\\', '/');
            EnsureFolder(directory);
            AssetDatabase.DeleteAsset(StagedScene);
            if (!AssetDatabase.CopyAsset(RenderingRegressionSceneBuilder.RuntimeScene, StagedScene))
            {
                throw new IOException("Could not stage rendering regression Scene.");
            }
            Scene scene = EditorSceneManager.OpenScene(StagedScene, OpenSceneMode.Additive);
            try
            {
                RenderingRegressionSuiteRunner runner = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    runner = root.GetComponentInChildren<RenderingRegressionSuiteRunner>(true);
                    if (runner != null) break;
                }
                if (runner == null)
                {
                    throw new InvalidOperationException("Staged Scene has no suite runner.");
                }
                RemoveEditorOnlyLegacyFixture(scene);
                runner.Configure(runner.GetComponent<RenderingRegressionRuntimeController>(),
                    suite, autoRun: true, quitWhenComplete: quitPlayerOnCompletion);
                EditorUtility.SetDirty(runner);
                EditorSceneManager.SaveScene(scene);
                // 元のMaterialのままではPlayerでRadialが描かれない（Fail Closed）ので、staged Sceneを切り替えてから保存する。
                using (RadialSwitchSceneScope.Limit(new[] { scene }))
                {
                    RadialRenderingSwitch.RadialRenderingSwitchResult switched =
                        RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                    if (!switched.Succeeded)
                    {
                        throw new InvalidOperationException(
                            "Could not switch the staged Scene to Radial: " + switched.Reason);
                    }
                }
                radialStage = new RadialStagedScene(scene);
                radialStage.InstallRadialCameraMotionVectors();
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();
                PrepareGeneratedBackends();
            }
            catch
            {
                if (radialStage != null)
                {
                    radialStage.Dispose();
                    radialStage = null;
                }
                else
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
                throw;
            }
            return StagedScene;
        }

        /// <summary>
        /// VFX shaderとBRG Material sidecarはBuild Targetを契約に含むため、
        /// staged Sceneを実際に処理する直前に現在のtarget用へ再生成します。
        /// </summary>
        private static void PrepareGeneratedBackends()
        {
            if (!RadialVfxBackend.GenerateForAssetPaths(
                    s_VfxAssetPaths, out string vfxError))
            {
                throw new InvalidOperationException(
                    "Rendering regression VFX preparation failed: " + vfxError);
            }
            RadialVfxSceneState vfxState =
                RadialVfxBackend.ScanAssetPaths(s_VfxAssetPaths);
            if (!vfxState.IsReady || vfxState.RequiredAssets != s_VfxAssetPaths.Length)
            {
                throw new InvalidOperationException(
                    $"Rendering regression VFX preparation incomplete: " +
                    $"state={vfxState.Backend}, ready={vfxState.ReadyAssets}/" +
                    $"{vfxState.RequiredAssets}, stale={vfxState.StaleAssets}, " +
                    $"faulted={vfxState.FaultedAssets}.");
            }

            // Build target changes can invalidate generated BRG shader objects outside the
            // staged Scene too. Rebuild the manifest as one target-consistent set first;
            // then assert that the loaded staged Scene resolves from that set.
            RadialSceneBrgEditorIntegration.GenerateSidecars();
            string sidecarResult =
                RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            AssetDatabase.SaveAssets();
            Debug.Log($"Rendering regression generated backends ready: " +
                      $"VFX={vfxState.ReadyAssets}/{vfxState.RequiredAssets}; " +
                      sidecarResult);
        }

        private static void ValidateBuildCanStart()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException(
                    "Exit Play Mode before building the rendering regression Player.");
            }
        }

        private static void RemoveEditorOnlyLegacyFixture(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (!string.Equals(root.name, "Legacy D01 Verification (inactive)",
                        StringComparison.Ordinal))
                {
                    continue;
                }
                UnityEngine.Object.DestroyImmediate(root);
                return;
            }
        }

        private static string Build(
            string scene,
            string output,
            BuildTarget target,
            BuildTargetGroup group,
            string label)
        {
            BuildReport report;
            OmniBuildShaderScope shaderScope = null;
            try
            {
                if (StripUnusedShaders)
                {
                    shaderScope = OmniBuildShaderScope.Begin(CreateShaderRequest(scene, target));
                }

                OmniRadialBuildPreparation.Prepare(new[] { scene });
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    locationPathName = output,
                    target = target,
                    targetGroup = group,
                    options = BuildOptions.Development,
                });
            }
            finally
            {
                shaderScope?.Dispose();
            }
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    label + " build failed: " + report.summary.result);
            }
            return label + " build succeeded: " + report.summary.totalSize + " bytes; " + output;
        }

        /// <summary>
        /// 残すShaderの計算（OmniBuildShaderScope）へ渡す入力です。staged Sceneの依存、対象ビルドのURP資産、
        /// Shader自身のDependency/UsePass/Fallbackの宣言から、使うShaderを集めます。
        /// 手書きの保持リストは持ちません（実行時にShader.Findするものは OmniRuntimeShaderLookups に宣言します）。
        /// </summary>
        private static OmniBuildShaderRequest CreateShaderRequest(string scene, BuildTarget target)
        {
            // Hidden/ の規則だけで残っていた Shader は、実測（closure-report と、前回ビルドの Hidden/ 109個）で、
            // 理由を持たないのが Editor 専用の2つ（Hidden/Omni/EditorGridDepth、Hidden/VoxelizeShader）だけと確認済み。
            var request = new OmniBuildShaderRequest
            {
                Label = "Rendering regression",
                Target = target,
                StripUnclassifiedHidden = true,
                // 回帰シーンの名前検索は検証ランタイムが所有します。Scene やパイプラインからの明示依存は別途残ります。
                RuntimeLookupAssemblies = new HashSet<string>(StringComparer.Ordinal)
                {
                    typeof(LightingVerificationCaptureService).Assembly.GetName().Name,
                },
                // 回帰の Terrain 固定物は TerrainLayer が無い（層が4以下）ので、5層以上のときだけ使う Add Pass は要らない。
                SkipTerrainAddPassWhenLayersUpToFour = true,
                // 回帰の Terrain 固定物は細部（detail prototype）を持たず、実行時にも足さない。
                SkipTerrainDetailShadersWhenNoDetails = true,
            };
            request.ScenePaths.Add(scene);
            if (target == BuildTarget.WebGL)
            {
                ConfigureTerrainLayerKeywordStripping(request, SceneManager.GetSceneByPath(scene));
            }
            return request;
        }

        private static void ConfigureTerrainLayerKeywordStripping(OmniBuildShaderRequest request, Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            GameObject[] roots = scene.GetRootGameObjects();
            Terrain[] terrains = roots.SelectMany(root => root.GetComponentsInChildren<Terrain>(true)).ToArray();
            if (terrains.Length != 1 ||
                AssetDatabase.GetAssetPath(terrains[0].terrainData) != RenderingRegressionSceneBuilder.TerrainDataPath ||
                terrains[0].terrainData.terrainLayers.Length != 0)
            {
                return;
            }

            // 固定の Terrain は実行時にも層を追加しません。別の Renderer がこの Shader を使う場合は判定を保留します。
            string path = OmniTerrainShaderClosureGenerator.GetOutputPath(OmniTerrainShaderClosureGenerator.TerrainLitSourcePath);
            if (roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .SelectMany(renderer => renderer.sharedMaterials)
                .Any(material => material != null && AssetDatabase.GetAssetPath(material.shader) == path))
            {
                return;
            }

            request.StripKeywordsShaderPath = path;
            request.StripKeywords.Add("_NORMALMAP");
            request.StripKeywords.Add("_MASKMAP");
        }

        private static void ValidateSingleApi(BuildTarget target, GraphicsDeviceType expected)
        {
            GraphicsDeviceType[] applied = PlayerSettings.GetGraphicsAPIs(target);
            if (PlayerSettings.GetUseDefaultGraphicsAPIs(target) ||
                applied.Length != 1 || applied[0] != expected)
            {
                throw new InvalidOperationException(
                    "Could not apply the required single graphics API: " + expected);
            }
        }

        private static void DeleteStagedScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(StagedScene) != null)
            {
                AssetDatabase.DeleteAsset(StagedScene);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
