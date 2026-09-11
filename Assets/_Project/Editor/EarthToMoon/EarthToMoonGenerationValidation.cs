using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Timeline;

namespace Omni.EarthToMoon.Editor{
    /// <summary>2回の再生成で個数・参照・未所有の子が変わらないことを検証します。</summary>
    internal static class EarthToMoonGenerationValidation{
        public static string Run(){
            EarthToMoonAutomation.GetDirector();
            var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            if(!scene.IsValid()||scene.isDirty){throw new InvalidOperationException("保存済みEarthToMoon Sceneが必要です。");}
            var director=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<EarthToMoonDirector>()).Single();
            var camera=director.CameraPose;var cameraId=GlobalObjectId.GetGlobalObjectIdSlow(camera);
            var root=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>()).Single(t=>t.name=="EarthCabin");
            var sentinel=new GameObject("EarthToMoon_HandEditValidation_"+Guid.NewGuid().ToString("N"));sentinel.transform.SetParent(root,false);sentinel.transform.localPosition=new Vector3(1.234f,2.345f,3.456f);
            var report=new StringBuilder();
            try{
                EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
                string before=Snapshot(scene);Vector3 local=sentinel.transform.localPosition;
                for(int pass=0;pass<2;pass++){
                    EarthToMoonJourneyBuilder.Build();string after=Snapshot(scene);
                    if(before!=after||sentinel==null||sentinel.transform.localPosition!=local||!cameraId.Equals(GlobalObjectId.GetGlobalObjectIdSlow(director.CameraPose))){throw new InvalidOperationException("再生成で個数・参照・手編集が変わりました。\nBefore="+before+"\nAfter="+after);}
                    report.AppendLine("PASS regeneration "+(pass+1)+" counts/GUIDs/camera reference/unowned child. "+after);
                }
            }finally{
                if(sentinel!=null){UnityEngine.Object.DestroyImmediate(sentinel);}EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            }
            Directory.CreateDirectory("Logs/EarthToMoon");File.WriteAllText("Logs/EarthToMoon/regeneration-validation.txt",report.ToString());return report.ToString();
        }
        private static string Snapshot(UnityEngine.SceneManagement.Scene scene){
            int objects=scene.GetRootGameObjects().Sum(g=>g.GetComponentsInChildren<Transform>(true).Length),tracks=0,clips=0;
            foreach(string name in new[]{"Journey","LunarGate"}){var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(EarthToMoonBuilder.Folder+"/Timeline/"+name+".playable");foreach(var track in timeline.GetRootTracks()){tracks++;clips+=track.GetClips().Count();}}
            return "objects="+objects+" tracks="+tracks+" clips="+clips+" scene="+AssetDatabase.AssetPathToGUID(EarthToMoonBuilder.ScenePath);
        }
    }
}
