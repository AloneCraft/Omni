using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        report.AppendLine("TOTAL scenes="+scenes.Length+" missingScripts="+missingScripts+
            " missingReferences="+missingReferences+" materialsWithoutShader="+errorMaterials+
            " shaderErrors="+shaderErrors);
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
