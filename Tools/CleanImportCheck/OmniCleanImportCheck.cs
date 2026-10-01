using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

// 配布パッケージをクリーンなURPプロジェクトへ入れた後の受入検査（この試験用プロジェクトにだけ置く）。
// Omniの型へは反射で触れ、Omni側のassemblyの成否にこのassemblyが巻き込まれないようにする。
[InitializeOnLoad]
public static class OmniCleanImportCheck{
    private const string PhaseKey="OmniCleanImportCheck.Phase";
    private const string DeadlineKey="OmniCleanImportCheck.Deadline";
    private const string ResultKey="OmniCleanImportCheck.Result";
    private const string HubPath="Assets/Omni/Verification/Hub.unity";
    private static readonly string s_ReportDirectory=Path.GetFullPath("CleanImportReport");
    private static int s_PlayFrames;

    static OmniCleanImportCheck(){
        if(!string.IsNullOrEmpty(SessionState.GetString(PhaseKey,string.Empty))){
            EditorApplication.update+=Poll;
        }
    }

    /// <summary>Assets/Omni配下のScene・Prefab・asset・Material・Shaderの欠落を数える。</summary>
    public static void Scan(){
        Directory.CreateDirectory(s_ReportDirectory);
        var report=new StringBuilder();
        report.AppendLine("assemblies: "+string.Join(",",AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly=>assembly.GetName().Name)
            .Where(name=>name.StartsWith("Omni",StringComparison.Ordinal)||name.StartsWith("Radial",StringComparison.Ordinal))
            .OrderBy(name=>name,StringComparer.Ordinal)));
        int missingScripts=0;
        int missingReferences=0;
        int errorMaterials=0;
        int shaderErrors=0;
        string[] scenes=AssetDatabase.FindAssets("t:Scene",new[]{"Assets/Omni"})
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path=>path,StringComparer.Ordinal).ToArray();
        foreach(string path in scenes){
            Scene scene;
            try{
                scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
            }catch(Exception exception){
                report.AppendLine("OPEN FAILED "+path+": "+exception.Message);
                missingReferences++;
                continue;
            }
            int sceneScripts=0;
            int sceneReferences=0;
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(Transform transform in root.GetComponentsInChildren<Transform>(true)){
                    int count=GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                    if(count>0){
                        sceneScripts+=count;
                        report.AppendLine("  missing script: "+path+" "+Describe(transform));
                    }
                    foreach(Component component in transform.GetComponents<Component>()){
                        if(component!=null){
                            sceneReferences+=CountMissingReferences(component,path+" "+Describe(transform),report);
                        }
                    }
                }
            }
            report.AppendLine("scene "+path+": missingScripts="+sceneScripts+" missingReferences="+sceneReferences);
            missingScripts+=sceneScripts;
            missingReferences+=sceneReferences;
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

        foreach(string path in AssetDatabase.GetAllAssetPaths()
                    .Where(path=>path.StartsWith("Assets/Omni/",StringComparison.Ordinal))
                    .OrderBy(path=>path,StringComparer.Ordinal)){
            if(path.EndsWith(".prefab",StringComparison.Ordinal)){
                GameObject prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if(prefab==null){
                    report.AppendLine("  prefab load failed: "+path);
                    missingReferences++;
                    continue;
                }
                foreach(Transform transform in prefab.GetComponentsInChildren<Transform>(true)){
                    int count=GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject);
                    if(count>0){
                        missingScripts+=count;
                        report.AppendLine("  missing script: "+path+" "+Describe(transform));
                    }
                    foreach(Component component in transform.GetComponents<Component>()){
                        if(component!=null){
                            missingReferences+=CountMissingReferences(component,path+" "+Describe(transform),report);
                        }
                    }
                }
            }else if(path.EndsWith(".asset",StringComparison.Ordinal)){
                Object[] objects=AssetDatabase.LoadAllAssetsAtPath(path);
                int nulls=objects.Count(item=>item==null);
                if(nulls>0){
                    missingScripts+=nulls;
                    report.AppendLine("  missing script in asset: "+path+" x"+nulls);
                }
                foreach(Object item in objects){
                    if(item!=null){
                        missingReferences+=CountMissingReferences(item,path,report);
                    }
                }
            }else if(path.EndsWith(".mat",StringComparison.Ordinal)){
                var material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(material==null||material.shader==null||material.shader.name=="Hidden/InternalErrorShader"){
                    errorMaterials++;
                    report.AppendLine("  material without shader: "+path);
                }else{
                    missingReferences+=CountMissingReferences(material,path,report);
                }
            }
        }
        foreach(string guid in AssetDatabase.FindAssets("t:Shader",new[]{"Assets/Omni"})){
            string path=AssetDatabase.GUIDToAssetPath(guid);
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
            if(shader==null||ShaderUtil.ShaderHasError(shader)){
                shaderErrors++;
                report.AppendLine("  shader error: "+path);
            }
        }
        // Package Managerがエラーとして数えるpackage（起動時の「Packages with Errors」ダイアログの対象）。
        int packageErrors=0;
        foreach(UnityEditor.PackageManager.PackageInfo package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()){
            foreach(UnityEditor.PackageManager.Error error in package.errors){
                packageErrors++;
                report.AppendLine("  package error: "+package.name+"@"+package.version+" "+error.errorCode+" "+error.message);
            }
            if(package.isDeprecated){
                report.AppendLine("  package deprecated: "+package.name+"@"+package.version);
            }
        }
        report.AppendLine("TOTAL scenes="+scenes.Length+" missingScripts="+missingScripts+
            " missingReferences="+missingReferences+" materialsWithoutShader="+errorMaterials+
            " shaderErrors="+shaderErrors+" packageErrors="+packageErrors);
        File.WriteAllText(Path.Combine(s_ReportDirectory,"scan.txt"),report.ToString(),new UTF8Encoding(false));
        Debug.Log("[OmniCleanImportCheck] scan finished");
    }

    /// <summary>購入者と同じくHubを開いてPlayへ入り、SuiteRunner.RunSuite(Smoke)を実行する。-quitなしで呼ぶ。</summary>
    public static void Smoke(){
        Directory.CreateDirectory(s_ReportDirectory);
        if(AssetDatabase.LoadAssetAtPath<SceneAsset>(HubPath)==null){
            Finish(2,"Hub scene is missing");
            return;
        }
        EditorSceneManager.OpenScene(HubPath,OpenSceneMode.Single);
        SessionState.SetString(PhaseKey,"entering");
        SessionState.SetString(DeadlineKey,DateTime.UtcNow.AddMinutes(45).Ticks.ToString());
        SessionState.SetString(ResultKey,string.Empty);
        EditorApplication.update+=Poll;
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// 購入者の手順（Omni ManagerのRadial切替、ShadersタブのCamera MotionVectorsとSSAOの接続、専用URP資産の品質レベル、
    /// Build SettingsへのHubの追加、Scene BRGの準備）で
    /// Hubを含むWindows Playerを作る。無人で走らせるため、Hubの複製でSuiteRunnerの自動実行と終了だけを有効にする。
    /// 出力先は -omniCleanPlayerOutput で渡す。-quitなしで呼ぶ。
    /// </summary>
    public static void BuildHubPlayer(){
        Directory.CreateDirectory(s_ReportDirectory);
        var log=new StringBuilder();
        int code;
        try{
            string output=FindArgument("-omniCleanPlayerOutput")??Path.Combine(s_ReportDirectory,"Player","OmniHub.exe");
            const string staged="Assets/OmniCleanImportCheck/HubPlayer.unity";
            AssetDatabase.DeleteAsset(staged);
            if(!AssetDatabase.CopyAsset(HubPath,staged)){
                throw new InvalidOperationException("Could not copy "+HubPath);
            }
            Scene scene=EditorSceneManager.OpenScene(staged,OpenSceneMode.Single);
            Type runnerType=RequireType("Omni.Verification.RenderingRegressionSuiteRunner");
            Type controllerType=RequireType("Omni.Verification.RenderingRegressionRuntimeController");
            Type suiteType=RequireType("Omni.Verification.RenderingRegressionSuite");
            Component runner=null;
            foreach(GameObject root in scene.GetRootGameObjects()){
                runner=root.GetComponentInChildren(runnerType,true);
                if(runner!=null){
                    break;
                }
            }
            if(runner==null){
                throw new InvalidOperationException("Hub has no SuiteRunner.");
            }
            runnerType.GetMethod("Configure").Invoke(runner,new[]{
                runner.GetComponent(controllerType),Enum.Parse(suiteType,"Smoke"),(object)true,(object)true});
            EditorUtility.SetDirty(runner);
            EditorSceneManager.SaveScene(scene);

            Type switchType=RequireType("Omni.Editor.Manager.RadialRenderingSwitch");
            Type modeType=switchType.GetNestedType("RenderingMode");
            object switched=switchType.GetMethod("TrySwitch",new[]{modeType})
                .Invoke(null,new[]{Enum.Parse(modeType,"Logarithmic")});
            bool switchSucceeded=(bool)switched.GetType().GetProperty("Succeeded").GetValue(switched);
            log.AppendLine("switch to Radial: "+switchSucceeded+" "+switched.GetType().GetProperty("Reason").GetValue(switched));
            if(!switchSucceeded){
                throw new InvalidOperationException("Radial switch failed.");
            }

            Type installer=RequireType("Omni.Editor.Build.OmniUniversalRendererResourceInstaller");
            var installArguments=new object[]{null};
            bool installed=(bool)installer.GetMethod("TryInstall",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,installArguments);
            log.AppendLine("camera motion vectors: "+installed+" "+installArguments[0]);
            if(!installed){
                throw new InvalidOperationException("Camera MotionVectors installation failed.");
            }
            // ShadersタブのSSAO行（テンプレートのPC_RendererはSSAOが有効）。
            Type ssao=RequireType("Omni.Editor.Build.OmniSsaoResourceAdapter");
            var ssaoArguments=new object[]{null};
            bool ssaoInstalled=(bool)ssao.GetMethod("TryInstall",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,ssaoArguments);
            log.AppendLine("ssao: "+ssaoInstalled+" "+ssaoArguments[0]);
            if(!ssaoInstalled){
                throw new InvalidOperationException("SSAO installation failed.");
            }

            // READMEの手順: Hubが再生中に使う専用URP資産を、品質レベルを1つ足して割り当てる。URPはビルド対象の
            // 品質レベルのURP資産だけを見てShader variantを間引くので、これが無いとDecalなどが間引かれる。
            RenderPipelineAsset verificationPipeline=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                "Assets/Omni/Verification/Settings/OmniVerification_URP.asset");
            if(verificationPipeline==null){
                throw new InvalidOperationException("OmniVerification_URP.asset was not found.");
            }
            AddQualityLevel("Omni Verification",verificationPipeline);
            log.AppendLine("quality level added; build pipeline assets: "+DescribeBuildPipelineAssets());
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(staged,true)};

            Type brg=RequireType("Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration");
            brg.GetMethod("GenerateSidecars").Invoke(null,null);
            log.AppendLine("scene brg: "+brg.GetMethod("PrepareLoadedSceneSidecarsForAutomation").Invoke(null,null));
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            BuildReport report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes=new[]{staged},
                locationPathName=output,
                target=BuildTarget.StandaloneWindows64,
                targetGroup=BuildTargetGroup.Standalone,
                options=BuildOptions.None,
            });
            log.AppendLine("build: "+report.summary.result+" errors="+report.summary.totalErrors+
                " size="+report.summary.totalSize+" output="+output);
            if(report.summary.result==BuildResult.Succeeded){
                code=0;
            }else{
                code=10;
            }
        }catch(Exception exception){
            log.AppendLine("FAILED "+exception);
            code=11;
        }
        File.WriteAllText(Path.Combine(s_ReportDirectory,"player-build.txt"),log.ToString(),new UTF8Encoding(false));
        Debug.Log("[OmniCleanImportCheck] player build "+code);
        EditorApplication.Exit(code);
    }

    private static void AddQualityLevel(string name,RenderPipelineAsset pipeline){
        Object manager=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
        var serialized=new SerializedObject(manager);
        SerializedProperty levels=serialized.FindProperty("m_QualitySettings");
        int last=levels.arraySize-1;
        levels.InsertArrayElementAtIndex(last);
        SerializedProperty level=levels.GetArrayElementAtIndex(last+1);
        level.FindPropertyRelative("name").stringValue=name;
        level.FindPropertyRelative("customRenderPipeline").objectReferenceValue=pipeline;
        level.FindPropertyRelative("excludedTargetPlatforms").ClearArray();
        serialized.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
    }

    // URPがShader variantの間引きに使うURP資産の一覧（Core EditorのBuildTargetExtensions.TryGetRenderPipelineAssets）。
    private static string DescribeBuildPipelineAssets(){
        Type extensions=RequireType("UnityEditor.Rendering.BuildTargetExtensions");
        MethodInfo method=extensions.GetMethods(BindingFlags.Static|BindingFlags.Public)
            .First(item=>item.Name=="TryGetRenderPipelineAssets"&&item.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(RenderPipelineAsset));
        var assets=new System.Collections.Generic.List<RenderPipelineAsset>();
        method.Invoke(null,new object[]{EditorUserBuildSettings.activeBuildTarget,assets});
        return string.Join(",",assets.Where(asset=>asset!=null).Select(asset=>asset.name));
    }

    private static string FindArgument(string name){
        string[] arguments=Environment.GetCommandLineArgs();
        for(int index=0;index+1<arguments.Length;index++){
            if(arguments[index]==name){
                return arguments[index+1];
            }
        }
        return null;
    }

    private static Type RequireType(string fullName){
        Type type=FindType(fullName);
        if(type==null){
            throw new InvalidOperationException(fullName+" was not found.");
        }
        return type;
    }

    private static void Poll(){
        string phase=SessionState.GetString(PhaseKey,string.Empty);
        if(string.IsNullOrEmpty(phase)){
            EditorApplication.update-=Poll;
            return;
        }
        if(DateTime.UtcNow.Ticks>long.Parse(SessionState.GetString(DeadlineKey,"0"))){
            Finish(3,"timed out in phase "+phase);
            return;
        }
        Type runnerType=FindType("Omni.Verification.RenderingRegressionSuiteRunner");
        if(phase=="entering"){
            if(!EditorApplication.isPlaying){
                return;
            }
            s_PlayFrames++;
            if(s_PlayFrames<60){
                return;
            }
            Type suiteType=FindType("Omni.Verification.RenderingRegressionSuite");
            if(runnerType==null||suiteType==null){
                Finish(4,"SuiteRunner type was not found");
                return;
            }
            Object runner=Object.FindAnyObjectByType(runnerType,FindObjectsInactive.Include);
            if(runner==null){
                Finish(5,"SuiteRunner was not found in Hub");
                return;
            }
            object smoke=Enum.Parse(suiteType,"Smoke");
            bool started=(bool)runnerType.GetMethod("RunSuite").Invoke(runner,new[]{smoke});
            if(!started){
                Finish(6,"RunSuite(Smoke) returned false");
                return;
            }
            SessionState.SetString(PhaseKey,"running");
            return;
        }
        if(phase=="running"){
            if(!EditorApplication.isPlaying){
                Finish(7,"left Play Mode while the suite was running");
                return;
            }
            Object runner=runnerType!=null?Object.FindAnyObjectByType(runnerType,FindObjectsInactive.Include):null;
            if(runner==null){
                Finish(8,"SuiteRunner was destroyed while running");
                return;
            }
            if((bool)runnerType.GetProperty("IsRunning").GetValue(runner)){
                return;
            }
            SessionState.SetString(ResultKey,(string)runnerType.GetProperty("LastRunPath").GetValue(runner)??string.Empty);
            SessionState.SetString(PhaseKey,"exiting");
            EditorApplication.ExitPlaymode();
            return;
        }
        if(phase=="exiting"){
            if(EditorApplication.isPlayingOrWillChangePlaymode){
                return;
            }
            string result=SessionState.GetString(ResultKey,string.Empty);
            if(File.Exists(result)){
                File.Copy(result,Path.Combine(s_ReportDirectory,"smoke.json"),true);
            }
            if(string.IsNullOrEmpty(result)){
                Finish(9,"suite finished without a result path");
            }else{
                Finish(0,"result="+result);
            }
        }
    }

    private static void Finish(int code,string message){
        SessionState.EraseString(PhaseKey);
        EditorApplication.update-=Poll;
        File.WriteAllText(Path.Combine(s_ReportDirectory,"smoke-status.txt"),code+" "+message,new UTF8Encoding(false));
        Debug.Log("[OmniCleanImportCheck] smoke "+code+" "+message);
        EditorApplication.Exit(code);
    }

    private static Type FindType(string fullName){
        foreach(System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()){
            Type type=assembly.GetType(fullName,false);
            if(type!=null){
                return type;
            }
        }
        return null;
    }

    private static int CountMissingReferences(Object target,string owner,StringBuilder report){
        int missing=0;
        var serialized=new SerializedObject(target);
        SerializedProperty property=serialized.GetIterator();
        while(property.Next(true)){
            if(property.propertyType!=SerializedPropertyType.ObjectReference){
                continue;
            }
            if(property.objectReferenceValue==null&&property.objectReferenceEntityIdValue.IsValid()){
                missing++;
                report.AppendLine("  missing reference: "+owner+" "+target.GetType().Name+"."+property.propertyPath);
            }
        }
        return missing;
    }

    private static string Describe(Transform transform){
        string path=transform.name;
        for(Transform parent=transform.parent;parent!=null;parent=parent.parent){
            path=parent.name+"/"+path;
        }
        return path;
    }
}
