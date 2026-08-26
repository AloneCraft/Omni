#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Omni.Editor.Performance{
    /// <summary>
    /// Build Settingsを変更せず、GalaxyまたはScaleだけを含むIL2CPP性能計測Playerを生成します。
    /// </summary>
    public static class OmniPerformancePlayerBuilder{
        private const string BenchmarkSceneArgument="-omni-benchmark-scene";
        private const string BuildOutputArgument="-omni-performance-build-output";
        private const string GalaxyScenePath="Assets/Scenes/Galaxy/Galaxy.unity";
        private const string ScaleScenePath="Assets/Scenes/Scale/Scale.unity";

        /// <summary>
        /// Galaxy専用の性能計測PlayerをTemp配下へ生成します。
        /// </summary>
        private static void BuildGalaxyFromMenu(){
            BuildForScene("Galaxy",null);
        }

        /// <summary>
        /// Scale専用の性能計測PlayerをTemp配下へ生成します。
        /// </summary>
        private static void BuildScaleFromMenu(){
            BuildForScene("Scale",null);
        }

        /// <summary>
        /// Unityの-executeMethodから、-omni-benchmark-scene Galaxy|Scaleを受けてPlayerを生成します。
        /// </summary>
        public static void BuildFromCommandLine(){
            string sceneName=ReadCommandLineValue(BenchmarkSceneArgument);
            if(string.IsNullOrWhiteSpace(sceneName)){
                throw new ArgumentException(
                    $"{BenchmarkSceneArgument}にGalaxyまたはScaleを指定してください。");
            }

            string outputDirectory=ReadCommandLineValue(BuildOutputArgument);
            BuildForScene(sceneName,outputDirectory);
        }

        /// <summary>
        /// GalaxyまたはScaleを唯一のBuild SceneとしてPlayerを生成します。
        /// </summary>
        /// <param name="sceneName">GalaxyまたはScale。大小文字は区別しません。</param>
        /// <param name="outputDirectory">出力ディレクトリ。nullならTemp/OmniPerformance/Players。</param>
        /// <returns>生成した実行ファイルの絶対パス。</returns>
        public static string BuildForScene(string sceneName,string outputDirectory){
            string scenePath;
            if(!TryResolveScenePath(sceneName,out scenePath)){
                throw new ArgumentException(
                    $"未知の性能計測シーンです:{sceneName}。GalaxyまたはScaleを指定してください。",
                    nameof(sceneName));
            }

            EnsureIl2CppIsConfigured();
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath)==null){
                throw new FileNotFoundException("性能計測シーンが見つかりません。",scenePath);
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
            BuildReport report=BuildPipeline.BuildPlayer(options);
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(
                    $"性能計測Playerのビルドに失敗しました:{report.summary.result},"+
                    $"errors={report.summary.totalErrors},output={executablePath}");
            }

            Debug.Log($"[Omni] Benchmark Player built:{executablePath}");
            return executablePath;
        }

        /// <summary>
        /// CLIとMenuで共通に使う、性能計測シーン名からアセットパスへの安全な対応表です。
        /// </summary>
        public static bool TryResolveScenePath(string sceneName,out string scenePath){
            if(string.Equals(sceneName,"Galaxy",StringComparison.OrdinalIgnoreCase)){
                scenePath=GalaxyScenePath;
                return true;
            }

            if(string.Equals(sceneName,"Scale",StringComparison.OrdinalIgnoreCase)){
                scenePath=ScaleScenePath;
                return true;
            }

            scenePath=null;
            return false;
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
                    "Windows IL2CPPモジュールがこのUnity Editorに導入されていません。"+
                    "Unity HubまたはUnity CLIからwindows-il2cppを導入してから、同じコマンドを再実行してください。");
            }

            ScriptingImplementation backend=PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone);
            if(backend!=ScriptingImplementation.IL2CPP){
                throw new InvalidOperationException(
                    "性能計測PlayerはIL2CPPを必要とします。Player SettingsのStandalone Scripting Backendを"+
                    "IL2CPPへ変更してから、同じコマンドを再実行してください。既存設定は変更していません。");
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
