using System;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.VFX;
using VirtualGeometry.World;
using LogicalTransform=Omni.Logical.Transform;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// VO 層の検証 Scene <c>VirtualObjectLadder.unity</c> を作る（<see cref="VirtualObjectLadderDemo"/>）。
    /// Scene に置くのは、camera（RadialCamera、HUD、デモ）・太陽・VG の床（PlanarTerrainSource。VgCell のステーション）・共通の材質の雛形だけ。
    /// 7 つのステーションは、段の表現が関数や供給元を要る（コードから渡す）ので、Play の開始時にデモが作る。
    /// </summary>
    public static class VirtualObjectLadderSceneBuilder{
        public const string ScenePath=PrecisionSceneKit.Root+"/VirtualObjectLadder.unity";
        public const string FlatMaterialPath=PrecisionSceneKit.MaterialsFolder+"/LadderFlat.mat";
        public const string VfxAssetPath="Assets/Omni/Core/Verification/Generated/VFX/Modules/01_UnlitQuad.vfx";
        /// <summary>VG の床の一辺（m）と、細かさの上限の階層。</summary>
        public const float FloorExtent=100f;
        public const double FloorHeight=-1.5;

        [MenuItem("Window/Omni Development/Virtual Geometry/Build Virtual Object Ladder Scene")]
        private static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            BuildScene();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
        }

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

        public static VirtualObjectLadderDemo Populate(){
            Material flat=PrecisionSceneKit.EnsureMaterial(FlatMaterialPath,PrecisionSceneKit.PlainShaderPath,material=>{
                material.SetFloat("_FlatColor",1);material.SetColor("_FlatTint",Color.white);material.SetColor("_BaseColor",Color.white);
            });
            Material floorMaterial=PrecisionSceneKit.EnsureMaterial(PlanePrecisionSceneBuilder.RightMaterialPath,PrecisionSceneKit.VgShaderPath,material=>{
                material.SetColor("_BaseColor",PlanePrecisionDemo.RightColor);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                material.SetVector("_GridAxisU",new Vector4(1,0,0,0));material.SetVector("_GridAxisV",new Vector4(0,0,1,0));
            });
            Mesh sphere=PrecisionSceneKit.LoadSphereMesh();
            VisualEffectAsset vfx=AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(VfxAssetPath);

            var floor=new GameObject("VG の床(VgCell のステーション。描くのは VG 自身)");
            floor.SetActive(false);
            floor.AddComponent<LogicalTransform>();
            var source=floor.AddComponent<PlanarTerrainSource>();
            floor.AddComponent<OmniPlanetPlacement>();
            var serialized=new SerializedObject(source);
            serialized.FindProperty("extent").floatValue=FloorExtent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrecisionSceneKit.ConfigureLayer(source,8,ScaleComparisonDemo.VgTargetPixels);
            source.Material=floorMaterial;
            var floorLogical=floor.GetComponent<LogicalTransform>();
            DemoLogical.TrySetPosition(floorLogical,new double3(0,FloorHeight,0));
            DemoLogical.TrySetUniformScale(floorLogical,1);
            floorLogical.SyncUnityTransform();
            floor.SetActive(true);

            Camera camera=PrecisionSceneKit.AddCamera("メインカメラ(操作と HUD は VirtualObjectLadderDemo)");
            var demo=camera.gameObject.AddComponent<VirtualObjectLadderDemo>();
            demo.FlatTemplate=flat;demo.SphereMesh=sphere;demo.VfxAsset=vfx;demo.VgPlate=source;
            demo.HudComponent=camera.GetComponent<PrecisionHud>();
            PrecisionSceneKit.AddSun();
            var logical=camera.GetComponent<LogicalTransform>();
            DemoLogical.TrySetPosition(logical,VirtualObjectLadderLayout.CameraPosition(3,60));
            DemoLogical.TrySetRotation(logical,UnityEngine.Quaternion.LookRotation(Vector3.forward,Vector3.up));
            logical.SyncUnityTransform();
            return demo;
        }
    }
}
