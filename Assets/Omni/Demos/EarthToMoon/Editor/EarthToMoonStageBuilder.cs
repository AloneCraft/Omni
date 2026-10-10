using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// EarthToMoonの表示不具合を層ごとに切り分ける段階Sceneを、本番Scene(EarthToMoon.unity)の生成物の複製から作ります。
    /// E00は地上ステーション(EarthGroundFrame一式)、Radialカメラ(大気合成なし)、太陽だけです。地球表面LOD、大気、HUD、Timeline、月は含めません。
    /// 本番Sceneを変更しないため、読み込んで複製したら閉じます。段階Sceneは製品デモの許可リスト外の試験用fixtureに置きます。
    /// </summary>
    internal static class EarthToMoonStageBuilder{
        internal static readonly string Folder="Assets/Omni/Development/Tests/Fixtures/EarthToMoonStages/Scenes";

        internal static string PathOf(string id){return Folder+"/"+id+".unity";}

        internal static string Build(string id){
            if(id!="E00"){throw new ArgumentException("未知の段階Sceneです: "+id);}
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Playとコンパイルの終了が必要です。");}
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存のSceneがあるため段階Sceneを作りません。");}
            }
            Scene main=EditorSceneManager.OpenScene(EarthToMoonSceneBuilder.ScenePath,OpenSceneMode.Single);
            Scene stage=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            GameObject mainWorld=Root(main,"LogicalWorld");
            var world=new GameObject("LogicalWorld");
            SceneManager.MoveGameObjectToScene(world,stage);
            world.AddComponent<L.Transform>();
            Copy(mainWorld.transform,"EarthGroundFrame",world.transform);
            GameObject camera=Copy(mainWorld.transform,"Main Camera",world.transform);
            foreach(var atmosphere in camera.GetComponents<EarthToMoonAtmosphere>()){UnityEngine.Object.DestroyImmediate(atmosphere);}
            GameObject sun=UnityEngine.Object.Instantiate(Root(main,"Sunlight"));
            sun.name="Sunlight";
            SceneManager.MoveGameObjectToScene(sun,stage);
            // RenderSettingsはSceneごとなので、本番Sceneの値を段階Sceneへ写します。
            SceneManager.SetActiveScene(main);
            bool fog=RenderSettings.fog;var ambientMode=RenderSettings.ambientMode;Color ambient=RenderSettings.ambientLight;Material skybox=RenderSettings.skybox;
            SceneManager.SetActiveScene(stage);
            RenderSettings.fog=fog;RenderSettings.ambientMode=ambientMode;RenderSettings.ambientLight=ambient;RenderSettings.skybox=skybox;
            RenderSettings.sun=sun.GetComponent<Light>();
            Directory.CreateDirectory(Folder);
            if(!EditorSceneManager.SaveScene(stage,PathOf(id))){throw new InvalidOperationException("段階Sceneの保存に失敗しました: "+id);}
            EditorSceneManager.OpenScene(PathOf(id),OpenSceneMode.Single);
            string report=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            return "built "+PathOf(id)+"\n"+report;
        }

        private static GameObject Root(Scene scene,string name){
            foreach(GameObject root in scene.GetRootGameObjects()){
                if(root.name==name){return root;}
            }
            throw new InvalidOperationException("本番Sceneに"+name+"がありません。");
        }

        private static GameObject Copy(Transform parent,string name,Transform destination){
            Transform source=parent.Find(name);
            if(source==null){throw new InvalidOperationException("本番SceneのLogicalWorldに"+name+"がありません。");}
            GameObject copy=UnityEngine.Object.Instantiate(source.gameObject,destination,false);
            copy.name=name;
            return copy;
        }
    }
}
