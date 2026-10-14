using System;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>build した scene の部品。</summary>
    public sealed class ScaleComparisonObjects{
        /// <summary>4 枚の面の物体(<see cref="ScaleComparisonFace"/> の順)。</summary>
        public GameObject[] Faces=new GameObject[ScaleComparisonLayout.FaceCount];
        public PlanarTerrainSource Vg;
        public GameObject Ball;
        public GameObject CameraObject;
        public GameObject Sun;
        public ScaleComparisonDemo Demo;
        public Camera Camera;
        public Material[] FaceMaterials=new Material[ScaleComparisonLayout.FaceCount];
        public Material BallMaterial;
    }

    /// <summary>
    /// 4 枚の平面とサッカーボールの比較デモ scene を作る(<see cref="ScaleComparisonDemo"/>)。角が原点で接し、すべて y=0(配置は <see cref="ScaleComparisonLayout"/>)。
    /// VG の面: <see cref="PlanarTerrainSource"/>(一辺 1000 km、最大階層は Cell が 10 m 以下になる最小の値)。
    /// Standard10Km・Standard100Km・Standard1000Km: 10 m の標準 Plane の mesh を、Logical で N 倍に拡大した 1 つの物体(素の MeshRenderer。分割しない)。
    /// 素の面の材質は <c>Omni/Development/VirtualGeometry/RadialScaledPlane</c>。格子の原点(_GridOriginOS)と倍率(_ObjectScale)は、材質に書く(Play で書き換えない)。
    /// scene を開いている間の URP 資産は <see cref="ScaleComparisonPipeline"/> が用意する。
    /// </summary>
    public static class ScaleComparisonSceneBuilder{
        public const string Root="Assets/Omni/Development/VirtualGeometry/Demo";
        public const string MaterialsFolder=Root+"/Materials";
        public const string ScenePath=Root+"/ScaleComparison.unity";
        private const string ShaderFolder="Assets/Omni/Development/VirtualGeometry/Shaders";
        // 素の面は素の MeshRenderer なので .shader、VG の面は VG の pass が要るので .vgshader。
        private const string PlainShaderPath=ShaderFolder+"/RadialScaledPlane.shader";
        private const string VgShaderPath=ShaderFolder+"/RadialMoonGrid.vgshader";
        // ボールは Omni のサッカーボール(CosmicPlanetLit を元に、点光源・赤道の線を足した BallLit)。球の mesh は Omni のデモのものを使う。
        public const string BallMaterialPath=MaterialsFolder+"/SoccerBall.mat";
        public const string BallShaderPath=Root+"/Shaders/BallLit.shader";
        private const string BallMeshPath="Assets/Omni/Demos/CosmicScale/Meshes/CosmicSphere.asset";
        // 4 枚の面の材質(ScaleComparisonFace の順)。
        private static readonly string[] FaceMaterialPaths={
            MaterialsFolder+"/FaceVg.mat",
            MaterialsFolder+"/FaceStandard10Km.mat",
            MaterialsFolder+"/FaceStandard100Km.mat",
            MaterialsFolder+"/FaceStandard1000Km.mat",
        };
        // 1 枚の一辺(m)。Unity の標準 Plane の mesh は一辺 10 m(±5)。
        private const float PlaneMeters=10f;
        // VG の面の材質の値。
        private const float VgTargetPixels=ScaleComparisonDemo.VgTargetPixels;
        private const int VgPool=4096;
        private const int VgBudget=64;

        [MenuItem("Window/Omni Development/Virtual Geometry/Build Scale Comparison Scene")]
        private static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            BuildScene();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
        }

        /// <summary>batchmode の入口。pipeline、material、scene を作り、終了コードで結果を返す。</summary>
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
            ScaleComparisonObjects objects=Populate(ScaleComparisonLayout.Default);
            // Play 開始と同じ配置(4 枚の面・ボール・camera)を、scene に焼き込む。焼き込まないと、Play を止めた Edit Mode で全部が原点に重なって、何も表示されない。
            // Initialize は、VG の面の Selector が使えるとき(FacesReady)に呼ぶ。
            if(!objects.Demo.FacesReady()){throw new InvalidOperationException("VG の面の準備ができていません(Selector が無い)。配置を焼き込めません。");}
            if(!objects.Demo.Initialize()){throw new InvalidOperationException("ScaleComparisonDemo.Initialize が失敗しました: "+objects.Demo.Failure);}
            Directory.CreateDirectory(Root);
            if(!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),ScenePath)){
                throw new IOException("Could not save scene: "+ScenePath);
            }
        }

        private static Material EnsureMaterial(string path,string shaderPath,Action<Material> configure){
            Directory.CreateDirectory(MaterialsFolder);
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if(shader==null){throw new InvalidOperationException("Shader not found: "+shaderPath);}
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){
                material=new Material(shader);
                AssetDatabase.CreateAsset(material,path);
            }
            material.shader=shader;
            configure(material);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        // 素の面の材質の値: 色、格子(物体空間の原点と倍率)。格子の値は、Omni が Play の準備で材質から Radial 版を作るので、材質に書いておく。
        private static void ConfigurePlainMaterial(Material material,Color color,ScaleComparisonLayout layout,ScaleComparisonFace face,double scale){
            material.SetColor("_BaseColor",color);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
            material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
            double3 corner=layout.CornerInObject(face);
            material.SetVector("_GridOriginOS",new Vector4((float)corner.x,(float)corner.y,(float)corner.z,0));
            material.SetFloat("_ObjectScale",(float)scale);
        }

        // Unity の標準 Plane の mesh(一辺 10 m)。素の面に使う。シーンに置いた後に消すので、一時の物体で取り出す。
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

        // 素の面(Logical の物体。標準 Plane の mesh、材質は RadialScaledPlane)。
        private static GameObject AddPlainFace(string name,Mesh mesh,Material material){
            var owner=new GameObject(name);
            owner.AddComponent<global::Omni.Logical.Transform>();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            MeshRenderer renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            return owner;
        }

        /// <summary>開いている scene に、4 枚の面・ボール・camera・太陽を置く。</summary>
        public static ScaleComparisonObjects Populate(ScaleComparisonLayout layout){
            var result=new ScaleComparisonObjects();
            Mesh plane=PlaneMesh();
            Mesh ballMesh=AssetDatabase.LoadAssetAtPath<Mesh>(BallMeshPath);
            if(ballMesh==null){throw new InvalidOperationException("単位球のメッシュがありません: "+BallMeshPath);}

            // 材質: 4 枚の面(VG は格子の VG 材質、Standard は RadialScaledPlane)。
            for(int f=0;f<ScaleComparisonLayout.FaceCount;f++){
                var face=(ScaleComparisonFace)f;
                Color color=ScaleComparisonDemo.FaceColors[f];
                if(face==ScaleComparisonFace.Vg){
                    result.FaceMaterials[f]=EnsureMaterial(FaceMaterialPaths[f],VgShaderPath,material=>{
                        material.SetColor("_BaseColor",color);material.SetColor("_GridColor",new Color(0.92f,0.9f,0.82f,1));
                        material.SetFloat("_Smoothness",0.05f);material.SetFloat("_FlatColor",0);
                        material.SetVector("_GridAxisU",new Vector4(1,0,0,0));material.SetVector("_GridAxisV",new Vector4(0,0,1,0));
                    });
                }else{
                    double scale=layout.StandardScale(face);
                    result.FaceMaterials[f]=EnsureMaterial(FaceMaterialPaths[f],PlainShaderPath,material=>{
                        ConfigurePlainMaterial(material,color,layout,face,scale);
                    });
                }
            }
            result.BallMaterial=EnsureMaterial(BallMaterialPath,BallShaderPath,material=>{
                // Omni の SoccerBall.mat と同じ値(CosmicBody: 階層の段、種類 2 = サッカーボール、シード)。
                material.SetColor("_BaseColor",Color.white);
                material.SetVector("_CosmicBody",new Vector4(7,2,5,0));
                material.SetVector("_CosmicP0",new Vector4(0.41f,0.67f,0.29f,0.11f));
                material.SetVector("_CosmicP1",new Vector4(0,-1,0,0.4f));
                // 赤道の線(このデモが足したシェーダーの追加): x = 帯の半幅 3.5 mm、yzw = 赤。
                material.SetVector("_CosmicP2",new Vector4(0.0035f,1f,0.08f,0.08f));
                material.SetVector("_CosmicP3",Vector4.zero);
            });

            // VG の面: 一辺 = BaseMeters × ScaleVg(1000 km)。最大階層は、Cell が 10 m 以下になる最小の値。
            GameObject vgFace=new GameObject("VG の面(一辺 1000 km。VG の PlanarTerrainSource。Cell ごとに頂点を持つ)");
            result.Faces[(int)ScaleComparisonFace.Vg]=vgFace;
            vgFace.SetActive(false);
            vgFace.AddComponent<global::Omni.Logical.Transform>();
            result.Vg=vgFace.AddComponent<PlanarTerrainSource>();
            vgFace.AddComponent<OmniPlanetPlacement>();
            ConfigurePlane(result.Vg,(float)layout.FaceSize(ScaleComparisonFace.Vg),layout.VgMaximumLevel);
            result.Vg.Material=result.FaceMaterials[(int)ScaleComparisonFace.Vg];
            vgFace.SetActive(true);

            // Standard10Km・Standard100Km・Standard1000Km: 標準 Plane を N 倍(1 物体。位置と倍率は ScaleComparisonDemo が Logical で置く)。
            result.Faces[(int)ScaleComparisonFace.Standard10Km]=AddPlainFace("Standard10Km(10 m の Plane を 10^3 倍。素の拡大)",plane,result.FaceMaterials[(int)ScaleComparisonFace.Standard10Km]);
            result.Faces[(int)ScaleComparisonFace.Standard100Km]=AddPlainFace("Standard100Km(10 m の Plane を 10^4 倍。素の拡大)",plane,result.FaceMaterials[(int)ScaleComparisonFace.Standard100Km]);
            result.Faces[(int)ScaleComparisonFace.Standard1000Km]=AddPlainFace("Standard1000Km(10 m の Plane を 10^5 倍。素の拡大)",plane,result.FaceMaterials[(int)ScaleComparisonFace.Standard1000Km]);

            // ボール: CosmicSphere(直径 1)を Logical で直径 2·0.11 m に拡大する(ScaleComparisonDemo が設定する)。VG ではなく通常の MeshRenderer。
            result.Ball=new GameObject("サッカーボール(Omni の CosmicScale、半径 0.11 m。赤い線がボールの中心の高さ)");
            result.Ball.AddComponent<global::Omni.Logical.Transform>();
            result.Ball.AddComponent<MeshFilter>().sharedMesh=ballMesh;
            MeshRenderer ballRenderer=result.Ball.AddComponent<MeshRenderer>();
            ballRenderer.sharedMaterial=result.BallMaterial;
            ballRenderer.shadowCastingMode=ShadowCastingMode.Off;
            ballRenderer.receiveShadows=false;
            ballRenderer.lightProbeUsage=LightProbeUsage.Off;
            ballRenderer.reflectionProbeUsage=ReflectionProbeUsage.Off;

            // camera(自由飛行。位置と向きは ScaleComparisonDemo が Logical で決める)
            result.CameraObject=new GameObject("メインカメラ(自由飛行。操作と HUD は ScaleComparisonDemo)");result.CameraObject.tag="MainCamera";
            result.Camera=result.CameraObject.AddComponent<Camera>();
            result.Camera.fieldOfView=50;result.Camera.nearClipPlane=0.3f;result.Camera.farClipPlane=100000;
            result.Camera.clearFlags=CameraClearFlags.SolidColor;result.Camera.backgroundColor=new Color(0.005f,0.005f,0.012f,1);
            result.Camera.allowHDR=false;result.Camera.allowMSAA=false;
            result.CameraObject.AddComponent<global::Omni.Logical.Transform>();
            // 論理 near = Camera の Near ÷ 10 = 0.03 m。
            global::Omni.RadialCamera radial=result.CameraObject.AddComponent<global::Omni.RadialCamera>();
            radial.SetViewScale(10f);
            result.Demo=result.CameraObject.AddComponent<ScaleComparisonDemo>();
            result.Demo.Faces=result.Faces;result.Demo.Ball=result.Ball;

            // 太陽: +x 側の斜め上から。
            result.Sun=new GameObject("太陽(URP の平行光。VG の面だけを照らす。他の面とボールは _CosmicKeyLight)");
            Light sun=result.Sun.AddComponent<Light>();sun.type=LightType.Directional;sun.intensity=1.3f;sun.color=new Color(1f,0.96f,0.9f);sun.shadows=LightShadows.None;
            result.Sun.transform.rotation=Quaternion.LookRotation(new Vector3(-0.7f,-0.55f,-0.25f).normalized,Vector3.up);
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.08f,0.08f,0.1f);
            RenderSettings.skybox=null;
            return result;
        }

        // 一辺 extent の VG の平面の設定(PlanarTerrainSource の SerializedObject)。
        private static void ConfigurePlane(PlanarTerrainSource source,float extent,int maximumLevel){
            var serialized=new SerializedObject(source);
            serialized.FindProperty("extent").floatValue=extent;
            serialized.FindProperty("maximumLevel").intValue=maximumLevel;
            serialized.FindProperty("targetPixels").floatValue=VgTargetPixels;
            serialized.FindProperty("poolCapacity").intValue=VgPool;
            serialized.FindProperty("maximumDrawSlots").intValue=VgPool;
            serialized.FindProperty("generationBudget").intValue=VgBudget;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
