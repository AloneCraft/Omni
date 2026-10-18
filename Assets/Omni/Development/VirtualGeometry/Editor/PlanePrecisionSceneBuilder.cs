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
        /// <summary>左の面の倍率の候補（一辺 = 10 m × N: 1000 km、10,000 km、100,000 km）。倍率ごとに、材質の _ObjectScale を合わせた物体を 1 つ作る。</summary>
        public static readonly double[] LeftScales={1e5,1e6,1e7};
        /// <summary>精度の原因の確認用の、細かく分けた面（一辺 100 quad）を作る倍率。</summary>
        public static readonly double[] FineScales={1e6,1e7};
        public const int FineSubdivisions=100;
        public const string FineMeshPath=PrecisionSceneKit.Root+"/Meshes/PlaneGrid100.asset";
        public static string LeftMaterialPathFor(double scale)=>scale==1e5?LeftMaterialPath:PrecisionSceneKit.MaterialsFolder+"/PlaneLeftScaled"+scale.ToString("0e0",System.Globalization.CultureInfo.InvariantCulture)+".mat";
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
            var leftMaterials=new Material[LeftScales.Length];
            for(int i=0;i<LeftScales.Length;i++){
                double scale=LeftScales[i];
                leftMaterials[i]=PrecisionSceneKit.EnsureMaterial(LeftMaterialPathFor(scale),PrecisionSceneKit.PlainShaderPath,material=>{
                    material.SetColor("_BaseColor",PlanePrecisionDemo.LeftColor);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                    material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                    // 格子の原点は内側の辺の中点（物体座標。N によらない）、倍率は材質に書く（Play で書き換えない）。
                    double3 origin=layout.InnerEdgeInObject(PlaneSide.Left);
                    material.SetVector("_GridOriginOS",new Vector4((float)origin.x,(float)origin.y,(float)origin.z,0));
                    material.SetFloat("_ObjectScale",(float)scale);
                });
            }
            Material right=PrecisionSceneKit.EnsureMaterial(RightMaterialPath,PrecisionSceneKit.VgShaderPath,material=>{
                material.SetColor("_BaseColor",PlanePrecisionDemo.RightColor);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                material.SetVector("_GridAxisU",new Vector4(1,0,0,0));material.SetVector("_GridAxisV",new Vector4(0,0,1,0));
            });
            Material ballMaterial=PrecisionSceneKit.EnsureBallMaterial();

            var leftVariants=new GameObject[LeftScales.Length+FineScales.Length];
            var variantScales=new double[leftVariants.Length];
            var variantSubdivisions=new int[leftVariants.Length];
            for(int i=0;i<LeftScales.Length;i++){
                leftVariants[i]=PrecisionSceneKit.AddMeshObject("左: 単純拡大の面(10 m の Plane を "+LeftScales[i].ToString("0e0",System.Globalization.CultureInfo.InvariantCulture)+" 倍。分割しない。倍率ごとに 1 つ、使うのは 1 つだけ)",plane,leftMaterials[i]);
            }
            for(int i=0;i<LeftScales.Length;i++){variantScales[i]=LeftScales[i];variantSubdivisions[i]=10;}
            Mesh fine=FineMesh(FineSubdivisions);
            for(int j=0;j<FineScales.Length;j++){
                int index=LeftScales.Length+j;
                double scale=FineScales[j];
                variantScales[index]=scale;variantSubdivisions[index]=FineSubdivisions;
                leftVariants[index]=PrecisionSceneKit.AddMeshObject("左: 単純拡大の面・細かい版(10 m の Plane を "+scale.ToString("0e0",System.Globalization.CultureInfo.InvariantCulture)+" 倍、一辺 "+FineSubdivisions+" quad。精度の原因の確認用)",fine,leftMaterials[Array.IndexOf(LeftScales,scale)]);
            }
            GameObject leftFace=leftVariants[0];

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
            demo.LeftFace=leftFace;demo.LeftVariants=leftVariants;demo.LeftVariantScales=variantScales;demo.LeftVariantSubdivisions=variantSubdivisions;demo.RightFace=rightFace;demo.Ball=ball;
            demo.HudComponent=camera.GetComponent<PrecisionHud>();
            PrecisionSceneKit.AddSun();
            BakeInitialPlacement(layout,leftFace,rightFace,ball,camera.GetComponent<LogicalTransform>());
            for(int i=0;i<leftVariants.Length;i++){Place(leftVariants[i],layout.FaceCenter(PlaneSide.Left),variantScales[i]);}
            return demo;
        }

        // 標準の Plane と同じ一辺 10 m（±5）、法線 +Y、n × n の quad の格子。
        private static Mesh FineMesh(int n){
            Mesh existing=AssetDatabase.LoadAssetAtPath<Mesh>(FineMeshPath);
            if(existing!=null){return existing;}
            int side=n+1;
            var vertices=new Vector3[side*side];var normals=new Vector3[side*side];var uvs=new Vector2[side*side];
            for(int z=0;z<side;z++){
                for(int x=0;x<side;x++){
                    vertices[z*side+x]=new Vector3(-PlaneMeters*0.5f+PlaneMeters*x/n,0,-PlaneMeters*0.5f+PlaneMeters*z/n);
                    normals[z*side+x]=Vector3.up;uvs[z*side+x]=new Vector2((float)x/n,(float)z/n);
                }
            }
            var triangles=new int[n*n*6];
            int t=0;
            for(int z=0;z<n;z++){
                for(int x=0;x<n;x++){
                    int a=z*side+x,b=a+1,c=a+side,d=c+1;
                    // 上から見て外向き(+Y)が表になる巻き順（Unity の Plane と同じ向き）。
                    triangles[t++]=a;triangles[t++]=c;triangles[t++]=b;
                    triangles[t++]=b;triangles[t++]=c;triangles[t++]=d;
                }
            }
            var mesh=new Mesh{name="PlaneGrid"+n,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uvs;mesh.triangles=triangles;
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(PlaneMeters,0.001f,PlaneMeters));
            Directory.CreateDirectory(PrecisionSceneKit.Root+"/Meshes");
            AssetDatabase.CreateAsset(mesh,FineMeshPath);
            AssetDatabase.SaveAssets();
            return mesh;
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
