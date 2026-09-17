using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Omni.Converter;
using Omni.Editor.BatchRendering;

namespace Omni.Verification.Editor
{
    /// <summary>D3D12 WindowsとWebGPU単独Playerを同じ統合Sceneから生成します。</summary>
    public static class RenderingRegressionPlayerBuilder
    {
        private const string StagedScene =
            "Assets/Omni/Verification/Generated/BuildScenes/Omni_RenderingRegression_Autorun.unity";
        private const string VfxManifest =
            "Assets/Omni/Verification/Generated/VFX/RadialVfxManifest.json";
        private static readonly string[] s_VfxAssetPaths =
        {
            "Assets/Omni/Verification/Generated/VFX/VFX_Quad.vfx",
            "Assets/Omni/Verification/Generated/VFX/VFX_Mesh.vfx",
            "Assets/Omni/Verification/Generated/VFX/VFX_Strip.vfx",
            "Assets/Omni/Verification/Generated/VFX/VFX_ShaderGraph.vfx",
            "Assets/Omni/Verification/Generated/VFX/VFX_LitDecal.vfx",
        };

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
            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(
                    BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12 });
                ValidateSingleApi(BuildTarget.StandaloneWindows64, GraphicsDeviceType.Direct3D12);
                string staged = StageAutorunScene(RenderingRegressionSuite.Smoke, true);
                string output = "Build/OmniRenderingRegression/Windows/OmniRenderingRegression.exe";
                Directory.CreateDirectory(Path.GetDirectoryName(output) ?? "Build");
                return Build(staged, output, BuildTarget.StandaloneWindows64,
                    BuildTargetGroup.Standalone, "Windows D3D12");
            }
            finally
            {
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(
                    BuildTarget.StandaloneWindows64, automatic);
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
            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
                PlayerSettings.SetGraphicsAPIs(
                    BuildTarget.WebGL, new[] { GraphicsDeviceType.WebGPU });
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                ValidateSingleApi(BuildTarget.WebGL, GraphicsDeviceType.WebGPU);
                string staged = StageAutorunScene(RenderingRegressionSuite.Smoke, false);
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
                DeleteStagedScene();
            }
        }

        private static string StageAutorunScene(
            RenderingRegressionSuite suite,
            bool quitPlayerOnCompletion)
        {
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
                PrepareGeneratedBackends();
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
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
                    s_VfxAssetPaths, VfxManifest, out string vfxError))
            {
                throw new InvalidOperationException(
                    "Rendering regression VFX preparation failed: " + vfxError);
            }
            RadialVfxSceneState vfxState =
                RadialVfxBackend.ScanAssetPaths(s_VfxAssetPaths, VfxManifest);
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
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = output,
                target = target,
                targetGroup = group,
                options = BuildOptions.Development,
            });
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    label + " build failed: " + report.summary.result);
            }
            return label + " build succeeded: " + report.summary.totalSize + " bytes; " + output;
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
