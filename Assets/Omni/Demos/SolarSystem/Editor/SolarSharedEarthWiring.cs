using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Omni.SolarSystem.Surface;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem.unity の地表リグに、デモ共通の地球(Demos/Shared/Earth)の地域の標高(アルプス)の資産を渡す。
    /// 渡すと、地球の地面の高さが GEBCO08 の格子だけでなく、アルプスの実在の標高(と、格子より短い起伏)になる(<see cref="SolarSharedEarthHeights"/>)。
    /// 入口: 開いている Editor は自動化の命令 wire-solarsystem-earth(Tools/Invoke-OmniOpenEditorCommand.ps1)、batchmode は -executeMethod Omni.SolarSystem.Editor.SolarSharedEarthWiring.WireCommandLine。
    /// (製品の場所なので、検証用のメニューは足さない。OmniEditorPolicyTests.ProductCode_DoesNotRegisterDebugMenus が見張る。)
    /// 保存する Scene は SolarSystem.unity だけで、ほかの Scene は変えない。
    /// </summary>
    public static class SolarSharedEarthWiring{
        public const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        public const string CoarsePath="Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsDem90m.bytes";
        public const string FinePath="Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsDem30m.bytes";
        public const string LakesPath="Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsLakes.bytes";
        public const string RiversPath="Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsRivers.bytes";

        public static void WireCommandLine(){
            try{
                Debug.Log("[SolarSystem] "+Wire());
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static string Wire(){
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                var open=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(open.isDirty){throw new InvalidOperationException("保存していない Scene があるので始めません: "+open.path);}
            }
            var previous=EditorSceneManager.GetSceneManagerSetup();
            try{
                var scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                var surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();
                if(surface==null){throw new InvalidOperationException("SolarSystem.unity に SolarSurfaceController がありません。");}
                surface.ConfigureEarthRegion(Require(CoarsePath),Require(FinePath),Require(LakesPath),Require(RiversPath));
                EditorUtility.SetDirty(surface);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Scene を保存できません: "+ScenePath);}
                return "wired "+ScenePath;
            }finally{
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        private static TextAsset Require(string path){
            var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if(asset==null){throw new InvalidOperationException("資産がありません(Git LFS の取り込みを確かめる): "+path);}
            return asset;
        }
    }
}
