using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// 保存済みEarthToMoon2.unityの配線を読み取り専用で検査します。EarthToMoon2Automationのvalidateコマンドとテストから使います。
    /// 失敗は例外で返し、Sceneを変更・保存しません。
    /// </summary>
    public static class EarthToMoon2Validation{
        /// <summary>Scene内のRendererが参照してよい材質のフォルダ。月面の共有材質（Omni.PlanetSurface）と、EarthToMoon2専用の材質です。</summary>
        private static readonly string[] AllowedMaterialFolders={EarthToMoon2SceneBuilder.PlanetSurfaceFolder+"/Materials/",EarthToMoon2SceneBuilder.Folder+"/Materials/"};

        public static string Run(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoon2SceneBuilder.ScenePath);
            bool opened=!scene.IsValid()||!scene.isLoaded;
            Scene previous=SceneManager.GetActiveScene();
            if(opened){scene=EditorSceneManager.OpenScene(EarthToMoon2SceneBuilder.ScenePath,OpenSceneMode.Additive);}
            try{
                Require(!scene.isDirty,"保存済みSceneを検査してください。");
                return Validate(scene);
            }finally{
                if(opened){
                    if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
                    EditorSceneManager.CloseScene(scene,true);
                }
            }
        }

        /// <summary>読み込み済みSceneを検査し、観測値の一覧を返します。</summary>
        public static string Validate(Scene scene){
            var roots=new Dictionary<string,GameObject>();
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<EarthToMoon2GeneratedRole>();
                if(role!=null){roots[role.Id]=root;}
            }
            foreach(string id in new[]{"LogicalWorld","Sunlight","Demo Director","Demo HUD"}){Require(roots.ContainsKey(id),"ルート役割がありません: "+id);}
            Transform world=roots["LogicalWorld"].transform;
            foreach(string id in new[]{"EarthRoot","EarthGroundFrame","EarthOrbitalDock","MoonL1Dock","EarthCabin","MoonDescentCabin","TransferShip","EarthTether","MoonTether","MoonRoot","MoonSurfaceFrame","Main Camera"}){
                Require(Owned(world,id)!=null,"LogicalWorld配下の役割がありません: "+id);
            }
            var director=roots["Demo Director"].GetComponent<EarthToMoon2Director>();
            Require(director!=null&&director.Definition!=null&&director.Timeline!=null&&director.CameraPose!=null&&director.RenderCamera!=null,"Demo Directorの参照が不足しています。");
            Require(director.CameraPose.transform.parent==world,"カメラはLogicalWorld直下である必要があります。");
            Require(director.MoonSurface!=null&&director.MoonSurface.transform.parent==world,"月面LODとカメラは同じ親空間である必要があります。");
            Require(Math.Abs(director.Definition.Duration-EarthToMoon2RideModel.Duration)<1e-9,"本編の長さが一致しません。");
            Require(director.RenderCamera.GetComponent<RadialCamera>()!=null,"Main CameraにRadialCameraがありません。");
            Require(director.GetComponent<EarthToMoon2RideRig>()!=null&&director.GetComponent<EarthToMoon2PhaseLighting>()!=null,"RideRigまたはPhaseLightingがありません。");
            Require(!RenderSettings.fog,"Radial描画ではUnityフォグを使いません(空気遠近は大気合成パスが担います)。");
            int renderers=0,rigid=0;
            var materials=new HashSet<string>();
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                    renderers++;
                    if(renderer.GetComponent<L.RadialRigidAnchor>()!=null){rigid++;}
                    foreach(Material material in renderer.sharedMaterials){
                        Require(material!=null,"材質が未設定です: "+renderer.name);
                        string path=AssetDatabase.GetAssetPath(material);
                        bool allowed=false;
                        foreach(string folder in AllowedMaterialFolders){if(path.StartsWith(folder,StringComparison.Ordinal)){allowed=true;}}
                        Require(allowed,"許可外の材質です: "+renderer.name+" -> "+path);
                        materials.Add(path);
                    }
                }
            }
            var report=new StringBuilder();
            report.AppendLine("PASS");
            report.AppendLine("renderers="+renderers+"; rigidAnchors="+rigid+"; materials="+materials.Count);
            report.AppendLine("anchorLongitude="+EarthToMoon2RideModel.EarthLongitude+"; chapters="+director.Definition.Shots.Length);
            return report.ToString();
        }

        private static Transform Owned(Transform parent,string id){
            foreach(Transform child in parent){
                var role=child.GetComponent<EarthToMoon2GeneratedRole>();
                if(role!=null&&role.Id==id){return child;}
            }
            return null;
        }
        private static void Require(bool condition,string message){if(!condition){throw new InvalidOperationException("[EarthToMoon2Validation] "+message);}}
    }
}
