#if UNITY_EDITOR
using System;
using System.IO;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Performance{
    /// <summary>
    /// Build Settingsを変更せず、許可済み段階Sceneまたは製品Sceneだけを含むIL2CPP性能計測Playerを生成します。
    /// </summary>
    public static class OmniPerformancePlayerBuilder{
        private const string BenchmarkSceneArgument="-omni-benchmark-scene";
        private const string BuildOutputArgument="-omni-performance-build-output";
        private const string InteractionStageSceneRoot=
            "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/";
        private const string GalaxyIntermediateSceneRoot=
            InteractionStageSceneRoot+"GalaxyIntermediate/";
        private static string EarthToMoonScenePath=>OmniProductPaths.DemoPath("EarthToMoon/EarthToMoon.unity");
        private const string ScaleScenePath="Assets/Omni/Development/Scenes/Scale/Scale.unity";
        private const string GardenScenePath="Assets/Scenes/Garden/GardenScene.unity";
        private const string TerminalScenePath="Assets/Scenes/Terminal/TerminalScene.unity";

        /// <summary>
        /// EarthToMoon専用の性能計測PlayerをTemp配下へ生成します。
        /// </summary>
        private static void BuildEarthToMoonFromMenu(){
            BuildForScene("EarthToMoon",null);
        }

        /// <summary>
        /// Scale専用の性能計測PlayerをTemp配下へ生成します。
        /// </summary>
        private static void BuildScaleFromMenu(){
            BuildForScene("Scale",null);
        }

        /// <summary>
        /// Unityの-executeMethodから、許可済み段階Sceneまたは製品Sceneを受けてPlayerを生成します。
        /// </summary>
        public static void BuildFromCommandLine(){
            string sceneName=ReadCommandLineValue(BenchmarkSceneArgument);
            if(string.IsNullOrWhiteSpace(sceneName)){
                throw new ArgumentException(
                    OmniL10n.Tr(
                        "Specify a supported interaction stage, EarthToMoon, Scale, Garden, or Terminal for {0}.",
                        BenchmarkSceneArgument));
            }

            string outputDirectory=ReadCommandLineValue(BuildOutputArgument);
            BuildForScene(sceneName,outputDirectory);
        }

        /// <summary>別Editor起動前にGarden Build用DX12設定を保存します。</summary>
        public static void PrepareGardenDx12FromCommandLine(){
            OmniGardenGraphicsApiBuildTransaction.Prepare();
            Debug.Log("[Omni] Garden DX12 build settings prepared.");
        }

        /// <summary>DX12設定で起動済みのEditorからGardenをBuildし、元設定を復元します。</summary>
        public static void BuildPreparedGardenFromCommandLine(){
            if(!OmniGardenGraphicsApiBuildTransaction.IsCurrentSettingDx12Only()){
                throw new InvalidOperationException(
                    "Garden build process did not start with DX12-only Player settings.");
            }

            string outputDirectory=ReadCommandLineValue(BuildOutputArgument);
            try{
                BuildForScene("Garden",outputDirectory);
            }finally{
                OmniGardenGraphicsApiBuildTransaction.Restore();
            }
        }

        /// <summary>異常終了後に残ったGarden Build用Graphics API退避を復元します。</summary>
        public static void RestoreGardenGraphicsApisFromCommandLine(){
            OmniGardenGraphicsApiBuildTransaction.Restore();
            Debug.Log("[Omni] Garden Graphics API settings restored.");
        }

        /// <summary>
        /// 許可済み段階Sceneまたは製品Sceneを唯一のBuild SceneとしてPlayerを生成します。
        /// </summary>
        /// <param name="sceneName">許可済み段階Sceneまたは製品Scene。大小文字は区別しません。</param>
        /// <param name="outputDirectory">出力ディレクトリ。nullならTemp/OmniPerformance/Players。</param>
        /// <returns>生成した実行ファイルの絶対パス。</returns>
        public static string BuildForScene(string sceneName,string outputDirectory){
            string scenePath;
            if(!TryResolveScenePath(sceneName,out scenePath)){
                throw new ArgumentException(
                    OmniL10n.Tr(
                        "Unknown benchmark scene: {0}. Specify a supported interaction stage, EarthToMoon, Scale, Garden, or Terminal.",
                        sceneName),
                    nameof(sceneName));
            }

            EnsureIl2CppIsConfigured();
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath)==null){
                throw new FileNotFoundException(OmniL10n.Tr("The benchmark scene was not found."),scenePath);
            }

            string fullOutputDirectory=ResolveOutputDirectory(outputDirectory,sceneName);
            Directory.CreateDirectory(fullOutputDirectory);
            string executablePath=Path.Combine(
                fullOutputDirectory,
                "OmniPerformance"+sceneName+".exe");
            BuildPlayerOptions options=new BuildPlayerOptions{
                scenes=new[]{scenePath},
                locationPathName=executablePath,
                target=BuildTarget.StandaloneWindows64,
                targetGroup=BuildTargetGroup.Standalone,
                options=BuildOptions.Development,
            };
            BuildReport report=null;
            Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(options.scenes);
            Action buildAction=()=>report=BuildPipeline.BuildPlayer(options);
            if(RequiresDx12Build(sceneName)){
                ExecuteWithBenchmarkGraphicsApis(
                    ()=>PlayerSettings.GetUseDefaultGraphicsAPIs(
                        BuildTarget.StandaloneWindows64),
                    value=>PlayerSettings.SetUseDefaultGraphicsAPIs(
                        BuildTarget.StandaloneWindows64,
                        value),
                    ()=>PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64),
                    value=>PlayerSettings.SetGraphicsAPIs(
                        BuildTarget.StandaloneWindows64,
                        value),
                    ()=>AssetDatabase.Refresh(
                        ImportAssetOptions.ForceSynchronousImport),
                    buildAction);
            }else{
                buildAction();
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(
                    OmniL10n.Tr(
                        "Failed to build the benchmark Player: {0}, errors={1}, output={2}",
                        report.summary.result, report.summary.totalErrors, executablePath));
            }

            Debug.Log($"[Omni] Benchmark Player built:{executablePath}");
            return executablePath;
        }

        /// <summary>
        /// DX12性能Buildの間だけ設定を固定し、成功・失敗を問わず元設定へ戻します。
        /// </summary>
        internal static void ExecuteWithBenchmarkGraphicsApis(
            Func<bool> getUseDefaultApis,
            Action<bool> setUseDefaultApis,
            Func<GraphicsDeviceType[]> getApis,
            Action<GraphicsDeviceType[]> setApis,
            Action synchronizeSettings,
            Action buildAction){
            if(getUseDefaultApis==null)
                throw new ArgumentNullException(nameof(getUseDefaultApis));
            if(setUseDefaultApis==null)
                throw new ArgumentNullException(nameof(setUseDefaultApis));
            if(getApis==null)throw new ArgumentNullException(nameof(getApis));
            if(setApis==null)throw new ArgumentNullException(nameof(setApis));
            if(synchronizeSettings==null)
                throw new ArgumentNullException(nameof(synchronizeSettings));
            if(buildAction==null)throw new ArgumentNullException(nameof(buildAction));

            bool originalUseDefaultApis=getUseDefaultApis();
            GraphicsDeviceType[] originalApis=
                getApis()??Array.Empty<GraphicsDeviceType>();
            try{
                setUseDefaultApis(false);
                setApis(new[]{GraphicsDeviceType.Direct3D12});
                synchronizeSettings();
                GraphicsDeviceType[] appliedApis=getApis();
                if(getUseDefaultApis() ||
                   appliedApis==null ||
                   appliedApis.Length!=1 ||
                   appliedApis[0]!=GraphicsDeviceType.Direct3D12){
                    throw new InvalidOperationException(
                        "Windows PlayerのGraphics APIをDirect3D12単独へ固定できませんでした。"+
                        " BuildはShader処理へ入る前に中止しました。");
                }

                // UnityのShaderCompilerPlatform.D3DはD3D11/D3D12共通です。
                // Shaderログの`d3d11`表記ではPlayerの実APIを判定しません。
                buildAction();
            }finally{
                setApis(originalApis);
                setUseDefaultApis(originalUseDefaultApis);
                synchronizeSettings();
            }
        }

        private static bool RequiresDx12Build(string sceneName){
            return TryResolveInteractionStageScenePath(sceneName,out _) ||
                   string.Equals(
                       sceneName,
                       "EarthToMoon",
                       StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(
                       sceneName,
                       "Garden",
                       StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(
                       sceneName,
                       "Terminal",
                       StringComparison.OrdinalIgnoreCase);
        }

        internal static bool RequiresDx12BuildForTests(string sceneName) =>
            RequiresDx12Build(sceneName);

        /// <summary>
        /// CLIとMenuで共通に使う、性能計測シーン名からアセットパスへの安全な対応表です。
        /// </summary>
        public static bool TryResolveScenePath(string sceneName,out string scenePath){
            if(TryResolveInteractionStageScenePath(sceneName,out scenePath)){
                return true;
            }

            if(string.Equals(sceneName,"EarthToMoon",StringComparison.OrdinalIgnoreCase)){
                scenePath=EarthToMoonScenePath;
                return true;
            }

            if(string.Equals(sceneName,"Scale",StringComparison.OrdinalIgnoreCase)){
                scenePath=ScaleScenePath;
                return true;
            }
            if(string.Equals(sceneName,"Garden",StringComparison.OrdinalIgnoreCase)){
                scenePath=GardenScenePath;
                return true;
            }
            if(string.Equals(sceneName,"Terminal",StringComparison.OrdinalIgnoreCase)){
                scenePath=TerminalScenePath;
                return true;
            }

            scenePath=null;
            return false;
        }

        /// <summary>
        /// Galaxy条件を半分ずつ絞り込む主系列段階Sceneだけを、短い安定名から解決します。
        /// 追加の詳細分割Sceneは原因区間が確定してから明示的に追加します。
        /// </summary>
        private static bool TryResolveInteractionStageScenePath(
            string sceneName,
            out string scenePath){
            switch(sceneName?.ToUpperInvariant()){
                case "S00":
                    scenePath=InteractionStageSceneRoot+"S00_StandardPrimitive.unity";
                    return true;
                case "S01":
                    scenePath=InteractionStageSceneRoot+"S01_LogicalNear.unity";
                    return true;
                case "S02":
                    scenePath=InteractionStageSceneRoot+"S02_LogicalFarRadial.unity";
                    return true;
                case "S03":
                    scenePath=InteractionStageSceneRoot+"S03_BoundaryComposition.unity";
                    return true;
                case "S04":
                    scenePath=InteractionStageSceneRoot+"S04_CachedPopulation.unity";
                    return true;
                case "S05":
                    scenePath=InteractionStageSceneRoot+"S05_GalaxyRepresentativeBrg.unity";
                    return true;
                case "S06":
                    scenePath=GalaxyIntermediateSceneRoot+"S06_ActualGalaxyAssets.unity";
                    return true;
                case "S07":
                    scenePath=GalaxyIntermediateSceneRoot+"S07_DuplicateNameIslands.unity";
                    return true;
                case "S08A":
                    scenePath=GalaxyIntermediateSceneRoot+"S08A_TransparentRingsOnly.unity";
                    return true;
                case "S08B":
                    scenePath=GalaxyIntermediateSceneRoot+"S08B_AmbientFlatBaseline.unity";
                    return true;
                case "S08Y":
                    scenePath=GalaxyIntermediateSceneRoot+"S08Y_GalaxyKeyLightFlat.unity";
                    return true;
                case "S08Z":
                    scenePath=GalaxyIntermediateSceneRoot+"S08Z_GalaxyKeyLightSkyboxFlat.unity";
                    return true;
                case "S08":
                    scenePath=GalaxyIntermediateSceneRoot+"S08_TransparentRingAndSkybox.unity";
                    return true;
                case "S09A":
                    scenePath=GalaxyIntermediateSceneRoot+"S09A_GalaxyLineupOnly.unity";
                    return true;
                case "S09B":
                    scenePath=GalaxyIntermediateSceneRoot+"S09B_GalaxyAllIslands.unity";
                    return true;
                case "S09C":
                    scenePath=GalaxyIntermediateSceneRoot+"S09C_GalaxyCameraVolume.unity";
                    return true;
                case "S09D":
                    scenePath=GalaxyIntermediateSceneRoot+"S09D_GalaxyCaptionCanvas.unity";
                    return true;
                case "S09":
                    scenePath=GalaxyIntermediateSceneRoot+"S09_GalaxyHierarchyDirectorDisabled.unity";
                    return true;
                case "S10":
                    scenePath=GalaxyIntermediateSceneRoot+"S10_GalaxyCloneDirectorEnabled.unity";
                    return true;
                case "S10A":
                    scenePath=GalaxyIntermediateSceneRoot+
                        "S10A_GalaxyDirectorCaptionNeverActivated.unity";
                    return true;
                default:
                    scenePath=null;
                    return false;
            }
        }

        private static void EnsureIl2CppIsConfigured(){
            string il2CppVariationPath=Path.Combine(
                EditorApplication.applicationContentsPath,
                "PlaybackEngines",
                "windowsstandalonesupport",
                "Variations",
                "il2cpp");
            if(!Directory.Exists(il2CppVariationPath)){
                // Unity 6.5以降ではPlaybackEnginesがEditor/Data配下にあります。
                il2CppVariationPath=Path.Combine(
                    EditorApplication.applicationContentsPath,
                    "Data",
                    "PlaybackEngines",
                    "windowsstandalonesupport",
                    "Variations",
                    "il2cpp");
            }
            if(!Directory.Exists(il2CppVariationPath)){
                throw new InvalidOperationException(
                    OmniL10n.Tr(
                        "The Windows IL2CPP module is not installed on this Unity Editor. Install " +
                        "windows-il2cpp from Unity Hub or the Unity CLI, then re-run the same command."));
            }

            ScriptingImplementation backend=PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone);
            if(backend!=ScriptingImplementation.IL2CPP){
                throw new InvalidOperationException(
                    OmniL10n.Tr(
                        "The benchmark Player requires IL2CPP. Change Player Settings' Standalone " +
                        "Scripting Backend to IL2CPP, then re-run the same command. No existing " +
                        "settings were changed."));
            }
        }

        private static string ResolveOutputDirectory(string outputDirectory,string sceneName){
            if(string.IsNullOrWhiteSpace(outputDirectory)){
                DirectoryInfo projectDirectory=Directory.GetParent(UnityEngine.Application.dataPath);
                string projectRoot;
                if(projectDirectory==null){
                    projectRoot=UnityEngine.Application.dataPath;
                }else{
                    projectRoot=projectDirectory.FullName;
                }

                outputDirectory=Path.Combine(
                    projectRoot,
                    "Temp",
                    "OmniPerformance",
                    "Players",
                    sceneName);
            }

            return Path.GetFullPath(outputDirectory);
        }

        private static string ReadCommandLineValue(string argumentName){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int index=0;index+1<arguments.Length;index++){
                if(string.Equals(arguments[index],argumentName,StringComparison.Ordinal)){
                    return arguments[index+1];
                }
            }

            return null;
        }
    }
}
#endif
