using System;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualGeometry.World;
using LogicalTransform=Omni.Logical.Transform;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 月の接触シーン <c>MoonContactPrecision.unity</c> を作る（<see cref="MoonContactDemo"/>）。
    /// 普通月（CosmicSphere の単一メッシュ球、Omni の BallLit シェーダーの月面）・VG 月 A・VG 月 B（PlanetHeightTerrainSource、高さ一定、Radial の VG シェーダー）・
    /// サッカーボール（ScaleComparison と同じ材質）・camera（RadialCamera、HUD つき）・太陽。配置の初期値（Play の準備でも倍精度で置き直す）を Logical へ書き込んで保存する。
    /// </summary>
    public static class MoonContactSceneBuilder{
        public const string ScenePath=PrecisionSceneKit.Root+"/MoonContactPrecision.unity";
        public const string OrdinaryMaterialPath=PrecisionSceneKit.MaterialsFolder+"/MoonOrdinary.mat";
        public const string VgAMaterialPath=PrecisionSceneKit.MaterialsFolder+"/MoonVgA.mat";
        public const string VgBMaterialPath=PrecisionSceneKit.MaterialsFolder+"/MoonVgB.mat";

        [MenuItem("Window/Omni Development/Virtual Geometry/Build Moon Contact Precision Scene")]
        private static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            BuildScene();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
        }

        /// <summary>batchmode の入口。</summary>
        public static void Run(){
            try{
                BuildScene();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static void BuildScene(){
            ScaleComparisonPipeline.Ensure();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Populate();
            Directory.CreateDirectory(PrecisionSceneKit.Root);
            if(!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),ScenePath)){
                throw new IOException("Could not save scene: "+ScenePath);
            }
        }

        public static MoonContactDemo Populate(){
            Mesh sphere=PrecisionSceneKit.LoadSphereMesh();
            Material ordinaryMaterial=PrecisionSceneKit.EnsureMaterial(OrdinaryMaterialPath,PrecisionSceneKit.BallShaderPath,material=>{
                // CosmicPlanetLit の月面（_CosmicBody.y = 0: Lommel-Seeliger と Lambert の混合）。画像は使わず、_BaseColor の一様な灰色。
                material.SetColor("_BaseColor",new Color(0.62f,0.62f,0.60f,1f));
                material.SetVector("_CosmicBody",new Vector4(0,0,0,0));
                material.SetVector("_CosmicP0",Vector4.zero);material.SetVector("_CosmicP1",Vector4.zero);
                material.SetVector("_CosmicP2",Vector4.zero);material.SetVector("_CosmicP3",Vector4.zero);
            });
            Material vgA=EnsureVgMaterial(VgAMaterialPath,new Color(0.45f,0.58f,0.40f,1f));
            Material vgB=EnsureVgMaterial(VgBMaterialPath,new Color(0.40f,0.46f,0.66f,1f));
            Material ballMaterial=PrecisionSceneKit.EnsureBallMaterial();

            GameObject ordinary=PrecisionSceneKit.AddMeshObject("普通月(CosmicSphere の単一メッシュ球、半径 1737.4 km。極の頂点が接触軸 ±Y を向く)",sphere,ordinaryMaterial);
            GameObject moonA=AddVgMoon("VG 月 A(PlanetHeightTerrainSource、高さ一定の球。普通月と VG 月 B の両方に接する)",vgA);
            GameObject moonB=AddVgMoon("VG 月 B(PlanetHeightTerrainSource、高さ一定の球)",vgB);
            GameObject ball=PrecisionSceneKit.AddMeshObject("サッカーボール(視点の前に置く。半径 0.11 m)",sphere,ballMaterial);

            Camera camera=PrecisionSceneKit.AddCamera("メインカメラ(操作と HUD は MoonContactDemo)");
            var demo=camera.gameObject.AddComponent<MoonContactDemo>();
            demo.OrdinaryMoon=ordinary;demo.VgMoonA=moonA;demo.VgMoonB=moonB;demo.Ball=ball;
            demo.HudComponent=camera.GetComponent<PrecisionHud>();
            PrecisionSceneKit.AddSun();
            BakeInitialPlacement(ordinary,moonA,moonB,ball,camera.GetComponent<LogicalTransform>());
            return demo;
        }

        private static Material EnsureVgMaterial(string path,Color color){
            return PrecisionSceneKit.EnsureMaterial(path,PrecisionSceneKit.VgShaderPath,material=>{
                material.SetColor("_BaseColor",color);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                material.SetVector("_GridAxisU",new Vector4(1,0,0,0));material.SetVector("_GridAxisV",new Vector4(0,0,1,0));
            });
        }

        private static GameObject AddVgMoon(string name,Material material){
            var moon=new GameObject(name);
            moon.SetActive(false);
            moon.AddComponent<LogicalTransform>();
            var source=moon.AddComponent<PlanetHeightTerrainSource>();
            moon.AddComponent<OmniPlanetPlacement>();
            PrecisionSceneKit.ConfigureLayer(source,MoonContactDemo.MaximumLevel,MoonContactDemo.TargetPixels);
            source.Material=material;
            moon.SetActive(true);
            return moon;
        }

        // Edit Mode でも位置が分かるよう、Play の準備（MoonContactDemo.Initialize）と同じ配置を Logical へ書く（普通月を離す距離は Play で解く）。
        private static void BakeInitialPlacement(GameObject ordinary,GameObject moonA,GameObject moonB,GameObject ball,LogicalTransform camera){
            double radius=MoonContactLayout.MoonRadius;
            Place(ordinary,MoonContactLayout.OrdinaryCenter(0),2*radius);
            Place(moonA,MoonContactLayout.VgACenter,1);
            Place(moonB,MoonContactLayout.VgBCenter,1);
            Place(ball,MoonContactLayout.ContactPoint(MoonContactPair.OrdinaryAndVgA),2*MoonContactLayout.BallRadius);
            double3 viewpoint=MoonContactLayout.TeleportCameraPosition(MoonContactPair.OrdinaryAndVgA,MoonContactDemo.DefaultViewDistance);
            DemoLogical.TrySetPosition(camera,viewpoint);
            DemoLogical.TrySetRotation(camera,DemoLogical.LookRotation(DemoLogical.Forward(0,0)));
            camera.SyncUnityTransform();
        }

        private static void Place(GameObject target,double3 position,double scale){
            var logical=target.GetComponent<LogicalTransform>();
            if(!DemoLogical.TrySetPosition(logical,position)||!DemoLogical.TrySetUniformScale(logical,scale)){throw new InvalidOperationException("Logical にできない値です: "+target.name);}
            logical.SyncUnityTransform();
        }
    }
}
