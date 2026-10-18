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
    /// 平面の精度シーン <c>PlanePrecision.unity</c> を作る（<see cref="PlanePrecisionDemo"/>）。
    /// 左 = 単純拡大の面（標準 Plane の mesh を Logical で 10^5 倍、材質は RadialScaledPlane）、右 = VG の面（PlanarTerrainSource、一辺 1000 km）。2 枚は x 軸に沿って
    /// 内側の辺を 1 m あけて並べる。サッカーボール（三人称で操作）・camera（RadialCamera、HUD つき）・太陽を置く。
    /// </summary>
    public static class PlanePrecisionSceneBuilder{
        public const string ScenePath=PrecisionSceneKit.Root+"/PlanePrecision.unity";
        public const string LeftMaterialPath=PrecisionSceneKit.MaterialsFolder+"/PlaneLeftScaled.mat";
        public const string RightMaterialPath=PrecisionSceneKit.MaterialsFolder+"/PlaneRightVg.mat";
        private const float PlaneMeters=10f;

        [MenuItem("Window/Omni Development/Virtual Geometry/Build Plane Precision Scene")]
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
            Populate(PlanePrecisionLayout.Default);
            Directory.CreateDirectory(PrecisionSceneKit.Root);
            if(!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),ScenePath)){
                throw new IOException("Could not save scene: "+ScenePath);
            }
        }

        public static PlanePrecisionDemo Populate(PlanePrecisionLayout layout){
            Mesh plane=PlaneMesh();
            Mesh sphere=PrecisionSceneKit.LoadSphereMesh();
            Material left=PrecisionSceneKit.EnsureMaterial(LeftMaterialPath,PrecisionSceneKit.PlainShaderPath,material=>{
                material.SetColor("_BaseColor",PlanePrecisionDemo.LeftColor);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                // 格子の原点は内側の辺の中点（物体座標。N によらない）、倍率は材質に書く（Play で書き換えない）。
                double3 origin=layout.InnerEdgeInObject(PlaneSide.Left);
                material.SetVector("_GridOriginOS",new Vector4((float)origin.x,(float)origin.y,(float)origin.z,0));
                material.SetFloat("_ObjectScale",(float)layout.ScaleLeft);
            });
            Material right=PrecisionSceneKit.EnsureMaterial(RightMaterialPath,PrecisionSceneKit.VgShaderPath,material=>{
                material.SetColor("_BaseColor",PlanePrecisionDemo.RightColor);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                material.SetVector("_GridAxisU",new Vector4(1,0,0,0));material.SetVector("_GridAxisV",new Vector4(0,0,1,0));
            });
            Material ballMaterial=PrecisionSceneKit.EnsureBallMaterial();

            GameObject leftFace=PrecisionSceneKit.AddMeshObject("左: 単純拡大の面(10 m の Plane を 10^5 倍。分割しない)",plane,left);

            var rightFace=new GameObject("右: VG の面(一辺 1000 km。PlanarTerrainSource)");
            rightFace.SetActive(false);
            rightFace.AddComponent<LogicalTransform>();
            var source=rightFace.AddComponent<PlanarTerrainSource>();
            rightFace.AddComponent<OmniPlanetPlacement>();
            var serialized=new SerializedObject(source);
            serialized.FindProperty("extent").floatValue=(float)layout.FaceSize(PlaneSide.Right);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrecisionSceneKit.ConfigureLayer(source,layout.VgMaximumLevel(PlanetLayerSource.GpuMaximumLevel),ScaleComparisonDemo.VgTargetPixels);
            source.Material=right;
            rightFace.SetActive(true);

            GameObject ball=PrecisionSceneKit.AddMeshObject("サッカーボール(三人称で操作。常に画面の中央。半径 0.11 m)",sphere,ballMaterial);
            Camera camera=PrecisionSceneKit.AddCamera("メインカメラ(三人称。操作と HUD は PlanePrecisionDemo)");
            var demo=camera.gameObject.AddComponent<PlanePrecisionDemo>();
            demo.LeftFace=leftFace;demo.RightFace=rightFace;demo.Ball=ball;
            demo.HudComponent=camera.GetComponent<PrecisionHud>();
            PrecisionSceneKit.AddSun();
            BakeInitialPlacement(layout,leftFace,rightFace,ball,camera.GetComponent<LogicalTransform>());
            return demo;
        }

        private static Mesh PlaneMesh(){
            GameObject temp=GameObject.CreatePrimitive(PrimitiveType.Plane);
            try{
                Mesh mesh=temp.GetComponent<MeshFilter>().sharedMesh;
                Vector3 size=mesh.bounds.size;
                if(Mathf.Abs(size.x-PlaneMeters)>1e-3f||Mathf.Abs(size.z-PlaneMeters)>1e-3f){
                    throw new InvalidOperationException("標準 Plane の一辺が "+PlaneMeters+" m ではありません: "+size);
                }
                return mesh;
            }finally{
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        // Edit Mode でも位置が分かるよう、Play の準備と同じ配置を Logical へ書く。
        private static void BakeInitialPlacement(PlanePrecisionLayout layout,GameObject leftFace,GameObject rightFace,GameObject ball,LogicalTransform camera){
            Place(leftFace,layout.FaceCenter(PlaneSide.Left),layout.ScaleLeft);
            Place(rightFace,layout.FaceCenter(PlaneSide.Right),1);
            double3 ballCenter=new double3(layout.InnerEdgeMidpoint(PlaneSide.Left).x-PlanePrecisionDemo.StartOffsetFromEdge,PlanePrecisionLayout.BallCenterHeight(0),PlanePrecisionDemo.StartZ);
            Place(ball,ballCenter,2*PlanePrecisionLayout.BallRadius);
            DemoLogical.TrySetPosition(camera,PlaneThirdPerson.CameraPosition(ballCenter,0,PlanePrecisionDemo.DefaultPitch,PlanePrecisionDemo.DefaultCameraDistance));
            DemoLogical.TrySetRotation(camera,DemoLogical.LookRotation(DemoLogical.Forward(0,PlanePrecisionDemo.DefaultPitch)));
            camera.SyncUnityTransform();
        }

        private static void Place(GameObject target,double3 position,double scale){
            var logical=target.GetComponent<LogicalTransform>();
            if(!DemoLogical.TrySetPosition(logical,position)||!DemoLogical.TrySetUniformScale(logical,scale)){throw new InvalidOperationException("Logical にできない値です: "+target.name);}
            logical.SyncUnityTransform();
        }
    }
}
